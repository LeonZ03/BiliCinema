using System;
using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;
using DownKyi.Application.Diagnostics;
using DownKyi.Application.Lifetime;
using DownKyi.Core.Storage;
using DownKyi.Services.Watch;
using DownKyi.ViewModels;
using Microsoft.Extensions.Logging;

namespace DownKyi.Views;

internal sealed partial class WatchWindow : Window
{
    private static readonly Action<ILogger, Exception?> ChatOverlayWarning =
        LoggerMessage.Define(LogLevel.Warning, new EventId(1, "RoomChatOverlay"),
            "Room chat overlay could not be refreshed in the player.");

    private const string FullscreenStateScript = """
        (() => {
            if (!window.__biliCinemaEscapeHook) {
                window.__biliCinemaEscapeHook = true;
                window.addEventListener('keydown', event => {
                    if (event.key === 'Escape'
                        && !window.__biliCinemaPlaylistUi?.isOpen()
                        && !window.__biliCinemaChatUi?.host?.classList.contains('bc-open')) {
                        window.__biliCinemaEscapeRequested = true;
                        if (typeof invokeCSharpAction === 'function')
                            invokeCSharpAction(JSON.stringify({ source: 'biliCinemaViewport', type: 'fullscreenChanged' }));
                    }
                }, true);
            }
            const exit = window.__biliCinemaEscapeRequested === true;
            window.__biliCinemaEscapeRequested = false;
            const root = window.__biliCinemaPlayerRoot;
            const chat = window.__biliCinemaChatUi;
            const chatMissing = !chat?.host?.isConnected || !root?.contains(chat.host);
            const playlist = window.__biliCinemaPlaylistUi;
            const playlistMissing = !playlist?.host?.isConnected || !root?.contains(playlist.host);
            return (document.fullscreenElement ? 1 : 0) + (exit ? 2 : 0)
                + (chatMissing ? 4 : 0) + (window.__biliCinemaUpdateViewport ? 0 : 8)
                + (playlistMissing ? 16 : 0);
        })()
        """;
    private const string ToggleDanmakuScript = """
        (() => {
            const control = document.querySelector(
                '.bpx-player-dm-switch, .bpx-player-ctrl-dm, .bilibili-player-video-danmaku-switch');
            if (control) {
                control.click();
                return true;
            }
            return document.body?.dispatchEvent(new KeyboardEvent('keydown', {
                key: 'd', code: 'KeyD', bubbles: true, cancelable: true
            })) ?? false;
        })()
        """;
    private readonly WatchWindowViewModel _viewModel;
    private readonly IApplicationLifecycle _applicationLifecycle;
    private readonly ILogger<WatchWindow> _logger;
    private readonly Grid _watchLayout;
    private readonly Border _sidebar;
    private readonly Border _roomPlayerSurface;
    private readonly NativeWebView _roomBrowser;
    private NativeWebView CurrentBrowser => _roomBrowser;
    private readonly DispatcherTimer _fullscreenTimer;
    private WindowState _previousWindowState;
    private bool _isFullscreen;
    private bool _browserFullscreen;
    private bool _fullscreenFromBrowser;
    private bool _checkingFullscreen;
    private bool _fullscreenCheckPending;
    private bool? _lastViewportFullscreen;
    private bool _chatOverlayErrorLogged;
    private int _lastChatRevision = -1;
    private int _lastChatToastSequence = -1;
    private int _lastHostActionToastSequence = -1;
    private int _lastChatMemberCount = -1;
    private bool _lastChatFullscreen;
    private bool _lastChatInRoom;
    private int _lastPlaylistRevision = -1;
    private bool _lastPlaylistFullscreen;
    private bool _windowClosing;
    private bool _closeConfirmed;
    private bool _closeInProgress;
    private bool _altChatPending;
    private readonly IBrush? _normalBackground;
    private readonly Avalonia.CornerRadius _normalCornerRadius;

    public WatchWindow(
        WatchWindowViewModel viewModel,
        IApplicationLifecycle applicationLifecycle,
        ILogger<WatchWindow> logger)
    {
        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        _applicationLifecycle = applicationLifecycle ?? throw new ArgumentNullException(nameof(applicationLifecycle));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        InitializeComponent();
        DataContext = _viewModel;
        _watchLayout = this.FindControl<Grid>("WatchLayout")
                       ?? throw new InvalidOperationException("观影布局未加载。");
        _sidebar = this.FindControl<Border>("Sidebar")
                   ?? throw new InvalidOperationException("导航栏未加载。");
        _roomPlayerSurface = this.FindControl<Border>("RoomPlayerSurface")
                               ?? throw new InvalidOperationException("房间播放器容器未加载。");
        _roomBrowser = this.FindControl<NativeWebView>("RoomMovieWebView")
                       ?? throw new InvalidOperationException("房间播放器未加载。");
        // Keep the native surface sized by its stable Border instead of a
        // second fixed height. This lets fullscreen expand without changing
        // the surrounding Avalonia layout during WebView navigation.
        _roomBrowser.Height = double.NaN;
        _roomBrowser.IsVisible = false;
        _normalBackground = Background;
        _normalCornerRadius = _roomPlayerSurface.CornerRadius;
        ConfigureBrowser(_roomBrowser, "BiliCinemaOnline");
        _roomBrowser.WebMessageReceived += OnViewportMessageReceived;
        _roomBrowser.NavigationStarted += (_, _) => _lastViewportFullscreen = null;
        _viewModel.AttachBrowser(_roomBrowser);
        _viewModel.PropertyChanged += OnWatchPropertyChanged;
        ApplyViewerLayout();
        _fullscreenTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _fullscreenTimer.Tick += OnFullscreenTimerTick;
        Opened += OnOpened;
        Deactivated += (_, _) => _altChatPending = false;
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (Design.IsDesignMode || _closeConfirmed)
        {
            base.OnClosing(e);
            return;
        }

        e.Cancel = true;
        if (_closeInProgress)
        {
            return;
        }

        _closeInProgress = true;
        _windowClosing = true;
        _fullscreenTimer.Stop();
        _viewModel.PropertyChanged -= OnWatchPropertyChanged;
        ObserveCloseCompletion(CompleteCloseAsync());
    }

    private async Task CompleteCloseAsync()
    {
        try
        {
            try
            {
                await _viewModel.DisposeAsync().ConfigureAwait(true);
            }
            finally
            {
                await _applicationLifecycle.RequestShutdownAsync().ConfigureAwait(true);
            }
        }
        finally
        {
            _closeConfirmed = true;
            _closeInProgress = false;
            Close();
        }
    }

    private void ObserveCloseCompletion(Task closeTask)
    {
        _ = closeTask.ContinueWith(
            completed => _logger.LogErrorMessage(
                "BiliCinema cleanup failed while closing the window.",
                completed.Exception!.GetBaseException()),
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously | TaskContinuationOptions.OnlyOnFaulted,
            TaskScheduler.Default);
    }

    private static void ConfigureBrowser(NativeWebView browser, string profileName)
    {
        browser.EnvironmentRequested += (_, args) =>
        {
            args.EnableDevTools = false;
            if (args is WindowsWebView2EnvironmentRequestedEventArgs windows)
            {
                windows.IsInPrivateModeEnabled = true;
                windows.UserDataFolder = Path.Combine(ApplicationStorage.GetRoot(), "WebView2");
                windows.ProfileName = profileName;
                windows.AdditionalBrowserArguments = "--autoplay-policy=no-user-gesture-required";
            }
        };
        browser.NavigationStarted += (_, args) =>
        {
            var url = args.Request;
            var allowedPlaybackNavigation = IsAllowedPlaybackNavigation(url);
            if (allowedPlaybackNavigation)
            {
                // Native WebView2 surfaces do not reliably honor Avalonia Opacity.
                // Hide the native surface before Bilibili paints its page shell;
                // StartAsync reveals it only after the focused video is ready.
                browser.IsVisible = false;
            }

            if (!allowedPlaybackNavigation)
            {
                args.Cancel = true;
            }
        };
        browser.NewWindowRequested += (_, args) => args.Handled = true;
    }

    internal static bool IsAllowedPlaybackNavigation(Uri? url)
    {
        if (url == null)
        {
            return false;
        }

        if (url.AbsoluteUri.Equals("about:blank", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return url.Scheme == Uri.UriSchemeHttps
            && url.Host.Equals("www.bilibili.com", StringComparison.OrdinalIgnoreCase)
            && ((url.AbsolutePath.StartsWith("/bangumi/play/ep", StringComparison.Ordinal)
                    && long.TryParse(url.AbsolutePath.AsSpan("/bangumi/play/ep".Length), out var episodeId)
                    && episodeId > 0)
                || IsVideoPlaybackPath(url.AbsolutePath));
    }

    internal static bool IsVideoPlaybackPath(string path)
    {
        const string prefix = "/video/";
        if (!path.StartsWith(prefix, StringComparison.Ordinal)) return false;
        var id = path.AsSpan(prefix.Length).TrimEnd('/');
        if (id.Length == 12 && id.StartsWith("BV", StringComparison.Ordinal))
        {
            foreach (var character in id[2..])
            {
                if (!char.IsAsciiLetterOrDigit(character)) return false;
            }
            return true;
        }
        return id.Length > 2 && id[0] == 'a' && id[1] == 'v'
            && long.TryParse(id[2..], out var avid) && avid > 0;
    }

    protected override async void OnKeyDown(KeyEventArgs args)
    {
        if (IsChatAltKey(args))
        {
            // Toggle after release so key repeat and Alt+another key never flip the panel.
            _altChatPending = true;
            args.Handled = true;
            return;
        }
        _altChatPending = false;
        if (TryDismissDockedPlaylist(args)) return;
        if (!_isFullscreen && _viewModel.ShowRoom && _viewModel.DockedChatOpen
            && args.Key == Key.Escape)
        {
            _viewModel.DockedChatOpen = false;
            args.Handled = true;
            return;
        }
        var shortcutAvailable = _viewModel.ShowRoom && _viewModel.PlayerReady
            && args.KeyModifiers == KeyModifiers.None
            && FocusManager?.GetFocusedElement() is not TextBox
            && !_viewModel.ChatPanelOpen;
        if (shortcutAvailable && args.Key == Key.D)
        {
            args.Handled = true;
            try
            {
                await CurrentBrowser.InvokeScript(ToggleDanmakuScript).ConfigureAwait(true);
            }
            catch (Exception error) when (error is InvalidOperationException
                or ObjectDisposedException or System.Runtime.InteropServices.COMException)
            {
                // The player may be navigating while the shortcut is pressed.
            }
            return;
        }

        if (!_viewModel.ChatPanelOpen && ((_isFullscreen && args.Key == Key.Escape)
            || (_viewModel.ShowRoom && _viewModel.PlayerReady && args.Key == Key.F11))
            || (shortcutAvailable && args.Key == Key.F))
        {
            var exitBrowserFullscreen = _isFullscreen && _browserFullscreen;
            ToggleFullscreen();
            _fullscreenFromBrowser = false;
            args.Handled = true;
            await RefreshPlayerViewportAsync().ConfigureAwait(true);
            if (exitBrowserFullscreen)
            {
                try
                {
                    await CurrentBrowser.InvokeScript("document.exitFullscreen?.()").ConfigureAwait(true);
                }
                catch (Exception error) when (error is InvalidOperationException
                    or ObjectDisposedException or System.Runtime.InteropServices.COMException)
                {
                    // The page may already have left fullscreen.
                }
            }
        }

        base.OnKeyDown(args);
    }

    private bool IsChatAltKey(KeyEventArgs args) => _viewModel.ShowRoom && _viewModel.IsInRoom
        && args.Key is Key.LeftAlt or Key.RightAlt
        && (args.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Shift | KeyModifiers.Meta)) == 0;

    protected override async void OnKeyUp(KeyEventArgs args)
    {
        if (_altChatPending && args.Key is Key.LeftAlt or Key.RightAlt)
        {
            _altChatPending = false;
            args.Handled = true;
            if (!_viewModel.ShowRoom || !_viewModel.IsInRoom) return;
            if (!_isFullscreen)
            {
                _viewModel.ToggleDockedChatCommand.Execute(null);
            }
            else
            {
                try
                {
                    await CurrentBrowser.InvokeScript("window.__biliCinemaChatUi?.togglePanel?.()")
                        .ConfigureAwait(true);
                }
                catch (Exception error) when (error is InvalidOperationException
                    or ObjectDisposedException or System.Runtime.InteropServices.COMException)
                {
                    // Navigation can replace the old chat overlay before key delivery.
                }
            }
            return;
        }
        base.OnKeyUp(args);
    }

    private async void OnFullscreenTimerTick(object? sender, EventArgs args)
    {
        if (_checkingFullscreen || _windowClosing)
        {
            return;
        }

        _checkingFullscreen = true;
        var chatMissing = false;
        var viewportMissing = false;
        var playlistMissing = false;
        try
        {
            var result = await CurrentBrowser.InvokeScript(FullscreenStateScript).ConfigureAwait(true);
            if (_windowClosing)
            {
                return;
            }

            var state = int.TryParse(result?.Trim('"'), out var parsed) ? parsed : 0;
            chatMissing = (state & 4) != 0;
            viewportMissing = (state & 8) != 0;
            playlistMissing = (state & 16) != 0;
            var wantsFullscreen = (state & 1) != 0;
            if ((state & 2) != 0 && _isFullscreen)
            {
                _browserFullscreen = wantsFullscreen;
                _fullscreenFromBrowser = false;
                ToggleFullscreen();
                if (wantsFullscreen)
                {
                    await CurrentBrowser.InvokeScript("document.exitFullscreen?.()").ConfigureAwait(true);
                }
                return;
            }

            if (wantsFullscreen == _browserFullscreen)
            {
                return;
            }

            _browserFullscreen = wantsFullscreen;
            if (wantsFullscreen && !_isFullscreen)
            {
                ToggleFullscreen();
                _fullscreenFromBrowser = true;
            }
            else if (!wantsFullscreen && _fullscreenFromBrowser)
            {
                if (_isFullscreen)
                {
                    ToggleFullscreen();
                }
                _fullscreenFromBrowser = false;
            }
        }
        catch (Exception error) when (error is InvalidOperationException
            or ObjectDisposedException or System.Runtime.InteropServices.COMException)
        {
            // Navigating the player replaces its JavaScript context.
        }
        finally
        {
            try
            {
                await RefreshPlayerViewportAsync(viewportMissing).ConfigureAwait(true);
                await RefreshChatOverlayAsync(chatMissing).ConfigureAwait(true);
                await RefreshPlaylistOverlayAsync(playlistMissing).ConfigureAwait(true);
            }
            finally
            {
                _checkingFullscreen = false;
                if (_fullscreenCheckPending && !_windowClosing)
                {
                    _fullscreenCheckPending = false;
                    Dispatcher.UIThread.Post(() => OnFullscreenTimerTick(this, EventArgs.Empty));
                }
            }
        }
    }

    private void OnViewportMessageReceived(object? sender, WebMessageReceivedEventArgs args)
    {
        if (_windowClosing || !IsFullscreenNotification(args.Body)) return;
        // The browser notifies immediately. The timer remains a fallback and
        // maintains chat overlays, rather than imposing up to 500 ms of lag.
        if (_checkingFullscreen)
        {
            _fullscreenCheckPending = true;
            return;
        }
        OnFullscreenTimerTick(this, EventArgs.Empty);
    }

    internal static bool IsFullscreenNotification(string? message)
    {
        try
        {
            using var document = JsonDocument.Parse(message ?? string.Empty);
            var root = document.RootElement;
            return root.ValueKind == JsonValueKind.Object
                && root.TryGetProperty("source", out var source)
                && source.ValueKind == JsonValueKind.String
                && source.GetString() == "biliCinemaViewport"
                && root.TryGetProperty("type", out var type)
                && type.ValueKind == JsonValueKind.String
                && type.GetString() == "fullscreenChanged";
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private async Task RefreshPlayerViewportAsync(bool missing = false)
    {
        if (_windowClosing || !_viewModel.ShowRoom
            || !missing && _lastViewportFullscreen == _isFullscreen) return;
        try
        {
            var fullscreen = _isFullscreen;
            await CurrentBrowser.InvokeScript(
                BilibiliWebPlaybackSession.BuildViewportScript(fullscreen)).ConfigureAwait(true);
            _lastViewportFullscreen = fullscreen;
        }
        catch (Exception error) when (error is InvalidOperationException
            or ObjectDisposedException or System.Runtime.InteropServices.COMException)
        {
            // Navigation replaces the document; the next layout tick reapplies its mode.
        }
    }

    private async Task RefreshChatOverlayAsync(bool chatMissing)
    {
        var inRoom = _viewModel.IsInRoom;
        var chatRevision = _viewModel.ChatRevision;
        var toastSequence = _viewModel.ChatToastSequence;
        var actionSequence = _viewModel.HostActionToastSequence;
        var memberCount = _viewModel.RoomMemberCount;
        if (_windowClosing || !_viewModel.ShowRoom || !_viewModel.PlayerReady
            || !chatMissing && chatRevision == _lastChatRevision
                && toastSequence == _lastChatToastSequence
                && actionSequence == _lastHostActionToastSequence
                && memberCount == _lastChatMemberCount
                && _isFullscreen == _lastChatFullscreen
                && inRoom == _lastChatInRoom)
        {
            return;
        }

        try
        {
            await CurrentBrowser.InvokeScript(RoomChatOverlayScript.Build(
                _viewModel.ChatMessages,
                _viewModel.LatestChatToast,
                _viewModel.RoomMemberId,
                _isFullscreen,
                inRoom,
                memberCount,
                chatRevision,
                toastSequence,
                _viewModel.ChatToastRemainingMilliseconds,
                _viewModel.HostActionNotices,
                actionSequence, dockedChat: !_isFullscreen)).ConfigureAwait(true);
            _lastChatRevision = chatRevision;
            _lastChatToastSequence = toastSequence;
            _lastHostActionToastSequence = actionSequence;
            _lastChatMemberCount = memberCount;
            _lastChatFullscreen = _isFullscreen;
            _lastChatInRoom = inRoom;
        }
        catch (Exception error) when (error is InvalidOperationException
            or ObjectDisposedException or System.Runtime.InteropServices.COMException)
        {
            if (!_windowClosing && !_chatOverlayErrorLogged)
            {
                _chatOverlayErrorLogged = true;
                ChatOverlayWarning(_logger, null);
            }
        }
    }

    private void ToggleFullscreen()
    {
        if (_isFullscreen)
        {
            WindowState = _previousWindowState;
            _isFullscreen = false;
        }
        else
        {
            _previousWindowState = WindowState;
            _isFullscreen = true;
            WindowState = WindowState.FullScreen;
        }
        ApplyViewerLayout();
    }

    private void ApplyViewerLayout()
    {
        Background = _viewModel.ShowRoom ? Brushes.Black : _normalBackground;
        _sidebar.SetCurrentValue(IsVisibleProperty, !_isFullscreen && _viewModel.ShowSidebar);
        _watchLayout.RowDefinitions = new RowDefinitions(_isFullscreen ? "0,*,0" : "Auto,*,Auto");
        _roomPlayerSurface.CornerRadius = _isFullscreen ? new CornerRadius(0) : _normalCornerRadius;
        _roomPlayerSurface.Margin = _isFullscreen ? new Thickness(0) : new Thickness(12, 0, 12, 0);
        this.FindControl<Grid>("ViewerHeader")!.IsVisible = !_isFullscreen;
        this.FindControl<StackPanel>("PlaybackToolbar")!.IsVisible = !_isFullscreen;
        this.FindControl<Border>("DockedChat")!.IsVisible = !_isFullscreen
            && _viewModel.ShowRoom && _viewModel.IsInRoom && _viewModel.DockedChatOpen
            && !_viewModel.DockedPlaylistOpen;
        this.FindControl<ThemeVariantScope>("DockedPlaylist")!.IsVisible = !_isFullscreen
            && _viewModel.ShowRoom && _viewModel.DockedPlaylistOpen;
    }

    private void OnWatchPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(WatchWindowViewModel.ShowRoom)
            or nameof(WatchWindowViewModel.IsInRoom) or nameof(WatchWindowViewModel.DockedChatOpen)
            or nameof(WatchWindowViewModel.DockedPlaylistOpen))
            ApplyViewerLayout();
        if (args.PropertyName == nameof(WatchWindowViewModel.DockedChatOpen)
            && !_isFullscreen && _viewModel.ShowRoom && _viewModel.IsInRoom && _viewModel.DockedChatOpen)
            Dispatcher.UIThread.Post(() => this.FindControl<TextBox>("ChatInput")?.Focus());
        if (args.PropertyName == nameof(WatchWindowViewModel.ChatRevision))
            Dispatcher.UIThread.Post(() => this.FindControl<ScrollViewer>("ChatScroll")?.ScrollToEnd());
    }

    private async void OnPasteVideoClick(object? sender, RoutedEventArgs args)
        => await PasteInputAsync(invite: false).ConfigureAwait(true);

    private async void OnPasteInviteClick(object? sender, RoutedEventArgs args)
        => await PasteInputAsync(invite: true).ConfigureAwait(true);

    private async void OnVideoInputLostFocus(object? sender, RoutedEventArgs args)
        => await PreviewHomeVideoAsync().ConfigureAwait(true);

    private async Task PreviewHomeVideoAsync()
    {
        if (_viewModel.ShowHome && _viewModel.PreviewVideoInputCommand.CanExecute(null))
            await _viewModel.PreviewVideoInputCommand.ExecuteAsync(null).ConfigureAwait(true);
    }

    private async Task PasteInputAsync(bool invite)
    {
        try
        {
            var text = Clipboard == null ? null : await Clipboard.TryGetTextAsync().ConfigureAwait(true);
            if (text == null) return;
            if (invite) _viewModel.InviteText = text.Trim();
            else
            {
                _viewModel.RoomVideoInput = text.Trim();
                await PreviewHomeVideoAsync().ConfigureAwait(true);
            }
        }
        catch (Exception error) when (error is InvalidOperationException
            or NotSupportedException or System.Runtime.InteropServices.COMException)
        {
            _viewModel.ReportInteractionError("无法读取剪贴板，请手动粘贴。");
        }
    }

    private void OnDismissFlyoutClick(object? sender, RoutedEventArgs args)
        => this.FindControl<Button>("ChangeMovieButton")?.Flyout?.Hide();

    private async void OnOpened(object? sender, EventArgs args)
    {
        Opened -= OnOpened;
        _fullscreenTimer.Start();
        await _viewModel.InitializeAsync().ConfigureAwait(true);
    }
}
