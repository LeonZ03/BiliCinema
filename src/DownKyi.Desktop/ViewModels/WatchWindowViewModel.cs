using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Net.WebSockets;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DownKyi.Application.Desktop;
using DownKyi.Application.Media;
using DownKyi.Core.BiliApi.BiliUtils;
using DownKyi.Core.BiliApi.Login;
using DownKyi.Core.Settings;
using DownKyi.Models;
using DownKyi.Presentation;
using DownKyi.Services.Account;
using DownKyi.Services.Video;
using DownKyi.Services.Watch;

namespace DownKyi.ViewModels;

internal sealed partial class WatchWindowViewModel : ObservableObject, IAsyncDisposable
{
    private const string CloudRoomAddress = "wss://bilicinema.leonz03.dpdns.org/v2/ws";
    private readonly ILoginCoordinator _login;
    private readonly ILoginQrCodeRenderer _qrRenderer;
    private readonly IUserSessionCoordinator _session;
    private readonly IClipboardService _clipboard;
    private readonly ISettingsStore _settingsStore;
    private readonly VideoParseCoordinator _parser;
    private readonly MainWindowViewModel _downloadContent;
    private readonly WatchRoomClient _room = new();
    private readonly ObservableCollection<WatchRoomChatMessage> _chatMessages = [];
    private readonly CancellationTokenSource _lifetime = new();
    private readonly SemaphoreSlim _snapshotGate = new(1, 1);
    private readonly SemaphoreSlim _roomOperationGate = new(1, 1);
    private CancellationTokenSource? _roomReconnectCancellation;
    private CancellationTokenSource? _roomSessionCancellation;
    private readonly Task _monitorTask;
    private CancellationTokenSource? _loginCancellation;
    private BilibiliWebPlaybackSession? _roomPlayer;
    private NativeWebView? _roomBrowser;
    private BilibiliWebPlaybackSession? _player => _roomPlayer;
    private VideoPage? _roomPage;
    private VideoPage[] _roomPages = [];
    private string _roomVideoTitle = string.Empty;
    private string? _pendingHostMediaKey;
    private WatchRoomSnapshot? _lastSnapshot;
    private long _lastSnapshotReceivedAtUnixMs;
    private long _lastVersion = -1;
    private long _lastAppliedSyncRevision = -1;
    private double _lastPosition;
    private string? _resumeMediaKey;
    private double _resumeAtSeconds;
    private bool _seekDragging;
    private bool _lastBuffering;
    private bool _guestNeedsAlignment = true;
    private bool _startWhenReady;
    private bool _resumeSoloPlaybackOnRoomReturn;
    private bool _playerLoading;
    private CancellationTokenSource _mediaCancellation = new();
    private CancellationTokenSource? _previewCancellation;
    private int _previewGeneration;
    private string? _previewResolvedInput;
    private Task _playerPreparation = Task.CompletedTask;
    private int _recoveries;
    private bool _disposed;
    private bool _isPreparing;
    public bool IsPreparing
    {
        get => _isPreparing;
        private set { if (SetProperty(ref _isPreparing, value)) OnPropertyChanged(nameof(ShowPreparationProgress)); }
    }
    public bool ShowPreparationProgress => IsPreparing
        || ShowDownload && _downloadToolsPreparation is { IsCompleted: false };
    private readonly Stopwatch _roomCreationClock = new();
    private IDisposable? _roomCreationProgressDismissal;
    private bool _isCreatingRoom;
    private bool _showRoomCreationProgress;
    private int _roomCreationPercentage;
    private string _roomCreationStep = string.Empty;
    private int _roomCreationElapsedSeconds;
    public string VersionDisplay { get; } = $"v{new AppInfo().VersionName}";
    public bool ShowRoomCreationProgress
    {
        get => _showRoomCreationProgress;
        private set => SetProperty(ref _showRoomCreationProgress, value);
    }
    public int RoomCreationPercentage
    {
        get => _roomCreationPercentage;
        private set
        {
            if (SetProperty(ref _roomCreationPercentage, value)) OnPropertyChanged(nameof(RoomCreationSummary));
        }
    }
    public string RoomCreationStep
    {
        get => _roomCreationStep;
        private set => SetProperty(ref _roomCreationStep, value);
    }
    public string RoomCreationSummary => $"创建房间 {RoomCreationPercentage}% · 已用 {_roomCreationElapsedSeconds} 秒";
    private bool _downloadLoaded;
    private Task? _downloadToolsPreparation;
    private AppRoute? _utilityRoute;
    private int _sectionRevision;
    private bool _updateChecked;
    private string _connectAddress = CloudRoomAddress;
    private string? _roomParsedInput;
    private string? _hostInviteUrl;
    private string? _savedRoomNickname;
    private WatchRoomChatMessage? _latestChatToast;
    private long _latestChatToastReceivedAtUnixMs;
    private int _chatRevision;
    private int _chatToastSequence;
    private readonly List<(int Id, string Text, long ReceivedAtUnixMs)> _hostActionNotices = [];
    private int _hostActionToastSequence;
    private long _lastGuestControlWarningAtUnixMs;
    private bool _chatPanelOpen;

    public MainWindowViewModel DownloadContent => _downloadContent;
    private string _selectedSection = "Home";
    public bool ShowHome => _selectedSection == "Home";
    public bool ShowSidebar => !ShowRoom;
    public bool ShowLogin => _selectedSection == "Login";
    public bool ShowRoom => _selectedSection == "Room";
    public bool ShowDownload => _selectedSection == "Download";
    public bool ShowSettings => _selectedSection == "Settings";
    public bool ShowUtility => ShowDownload || ShowSettings;
    public bool ShowPlayer => ShowRoom;

    public IRelayCommand ShowLoginCommand { get; }
    public IAsyncRelayCommand ShowHomeCommand { get; }
    public IAsyncRelayCommand ShowRoomCommand { get; }
    public IAsyncRelayCommand ShowDownloadCommand { get; }
    public IAsyncRelayCommand ShowSettingsCommand { get; }
    public IRelayCommand ClearVideoInputCommand { get; }
    public IRelayCommand ClearInviteCommand { get; }
    public IRelayCommand ToggleDockedChatCommand { get; }
    public IAsyncRelayCommand SendChatCommand { get; }
    public IAsyncRelayCommand CopyUidCommand { get; }
    private bool _dockedChatOpen = true;
    public bool DockedChatOpen { get => _dockedChatOpen; set => SetProperty(ref _dockedChatOpen, value); }
    private string _chatDraft = string.Empty;
    public string ChatDraft { get => _chatDraft; set => SetProperty(ref _chatDraft, value); }
    private string _utilityTitle = "下载";
    public string UtilityTitle { get => _utilityTitle; private set => SetProperty(ref _utilityTitle, value); }
    private string _utilityError = string.Empty;
    public string UtilityError { get => _utilityError; private set => SetProperty(ref _utilityError, value); }
    public bool HasFilm => !string.IsNullOrEmpty(RoomFilmTitle);
    public bool HasPreviewFilm => !string.IsNullOrEmpty(PreviewFilmTitle);
    private string _previewFilmTitle = string.Empty;
    public string PreviewFilmTitle
    {
        get => _previewFilmTitle;
        private set { if (SetProperty(ref _previewFilmTitle, value)) OnPropertyChanged(nameof(HasPreviewFilm)); }
    }
    private string? _previewFilmCover;
    public string? PreviewFilmCover { get => _previewFilmCover; private set => SetProperty(ref _previewFilmCover, value); }
    private string _previewFilmDuration = string.Empty;
    public string PreviewFilmDuration { get => _previewFilmDuration; private set => SetProperty(ref _previewFilmDuration, value); }
    private string _previewStatus = string.Empty;
    public string PreviewStatus { get => _previewStatus; private set => SetProperty(ref _previewStatus, value); }
    public string ViewerTitle => HasFilm ? RoomFilmTitle : "观影房间";
    public string MemberCountDisplay => $"{RoomMemberCount}/5";
    public bool IsHost => _room.Connected && _room.IsHost;
    public bool CanJoinOrCreate => !_room.Connected;
    public string PlaybackSummary => Status;
    private string _accountName = "未登录";
    public string AccountName { get => _accountName; private set => SetProperty(ref _accountName, value); }
    private string _accountUid = string.Empty;
    public string AccountUid { get => _accountUid; private set => SetProperty(ref _accountUid, value); }
    private string? _accountAvatar;
    public string? AccountAvatar { get => _accountAvatar; private set => SetProperty(ref _accountAvatar, value); }
    private string? _filmCover;
    public string? FilmCover { get => _filmCover; private set => SetProperty(ref _filmCover, value); }
    private string _filmDuration = string.Empty;
    public string FilmDuration { get => _filmDuration; private set => SetProperty(ref _filmDuration, value); }

    private string _status = "未登录。请扫码登录。";
    public string Status
    {
        get => _status;
        private set { if (SetProperty(ref _status, value)) OnPropertyChanged(nameof(PlaybackSummary)); }
    }

    private double _playerOpacity;
    public double PlayerOpacity { get => _playerOpacity; private set => SetProperty(ref _playerOpacity, value); }

    private bool _playerReady;
    public bool PlayerReady
    {
        get => _playerReady;
        private set { if (SetProperty(ref _playerReady, value)) OnPropertyChanged(nameof(PlaybackSummary)); }
    }

    private string _loginStatus = "未登录。请扫码登录。";
    public string LoginStatus { get => _loginStatus; private set => SetProperty(ref _loginStatus, value); }

    private bool _isLoggedIn;
    public bool IsLoggedIn { get => _isLoggedIn; private set => SetProperty(ref _isLoggedIn, value); }

    private string _accountStatus = "正在检查登录状态…";
    public string AccountStatus { get => _accountStatus; private set => SetProperty(ref _accountStatus, value); }

    private Bitmap? _loginQrCode;
    private Uri? _loginQrUri;
    public Bitmap? LoginQrCode
    {
        get => _loginQrCode;
        private set
        {
            if (SetProperty(ref _loginQrCode, value))
            {
                OnPropertyChanged(nameof(HasLoginQrCode));
            }
        }
    }
    public bool HasLoginQrCode => LoginQrCode != null;

    private string _roomVideoInput = string.Empty;
    public string RoomVideoInput
    {
        get => _roomVideoInput;
        set
        {
            if (!SetProperty(ref _roomVideoInput, value)) return;
            Interlocked.Increment(ref _previewGeneration);
            Interlocked.Exchange(ref _previewCancellation, null)?.Cancel();
            if (string.Equals(VideoInputResolver.Normalize(value), _previewResolvedInput,
                    StringComparison.Ordinal)) return;
            _previewResolvedInput = null;
            _homePreviewChoices = [];
            PreviewFilmTitle = string.Empty;
            PreviewFilmCover = null;
            PreviewFilmDuration = string.Empty;
            PreviewStatus = string.Empty;
        }
    }

    private string _roomFilmTitle = string.Empty;
    public string RoomFilmTitle
    {
        get => _roomFilmTitle;
        private set
        {
            if (!SetProperty(ref _roomFilmTitle, value)) return;
            OnPropertyChanged(nameof(HasFilm));
            OnPropertyChanged(nameof(ViewerTitle));
        }
    }

    private string _positionText = "00:00:00";
    public string PositionText { get => _positionText; private set => SetProperty(ref _positionText, value); }

    private string _seekSeconds = "0";
    public string SeekSeconds { get => _seekSeconds; set => SetProperty(ref _seekSeconds, value); }

    private double _durationSeconds = 1;
    public double DurationSeconds { get => _durationSeconds; private set => SetProperty(ref _durationSeconds, value); }

    private double _seekPositionSeconds;
    public double SeekPositionSeconds { get => _seekPositionSeconds; set => SetProperty(ref _seekPositionSeconds, value); }

    private string _rateText = "1.0";
    public string RateText { get => _rateText; set => SetProperty(ref _rateText, value); }

    private string _serviceAddress = string.Empty;
    public string ServiceAddress
    {
        get => _serviceAddress;
        set
        {
            if (SetProperty(ref _serviceAddress, value))
            {
                OnPropertyChanged(nameof(ServiceAddressDisplay));
            }
        }
    }
    public string ServiceAddressDisplay => string.IsNullOrWhiteSpace(ServiceAddress)
        ? "暂无房间，待加入或创建"
        : ServiceAddress;

    private string _inviteText = string.Empty;
    public string InviteText { get => _inviteText; set => SetProperty(ref _inviteText, value); }

    private string _roomState = "未加入房间";
    public string RoomState { get => _roomState; private set => SetProperty(ref _roomState, value); }

    private int _roomMemberCount;
    public string RoomParticipantText => _roomMemberCount > 0
        ? $"当前房间人数：{_roomMemberCount} 人"
        : "尚未创建房间 · 可单人播放";
    public bool IsInRoom => _room.Connected;
    public string RoomRoleText => _room.IsHost ? "房主" : "访客";

    private string _roomNicknameInput = string.Empty;
    public string RoomNicknameInput { get => _roomNicknameInput; set => SetProperty(ref _roomNicknameInput, value); }

    private string _roomNicknameStatus = "我的昵称仅用于聊天，不公开 B 站账号信息。";
    public string RoomNicknameStatus
    {
        get => _roomNicknameStatus;
        private set => SetProperty(ref _roomNicknameStatus, value);
    }

    public IReadOnlyList<WatchRoomChatMessage> ChatMessages => _chatMessages;
    public WatchRoomChatMessage? LatestChatToast => _latestChatToast;
    public int ChatRevision => _chatRevision;
    public int ChatToastSequence => _chatToastSequence;
    public int ChatToastRemainingMilliseconds => _latestChatToast == null ? 0 :
        (int)Math.Clamp(5000 - (DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
            - _latestChatToastReceivedAtUnixMs), 0, 5000);
    public int HostActionToastSequence => _hostActionToastSequence;
    public IReadOnlyList<WatchRoomActionNotice> HostActionNotices
    {
        get
        {
            var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            return _hostActionNotices.Select(notice => new WatchRoomActionNotice(
                    notice.Id, notice.Text,
                    (int)Math.Clamp(1000 - (now - notice.ReceivedAtUnixMs), 0, 1000)))
                .Where(notice => notice.RemainingMilliseconds > 0).ToArray();
        }
    }
    public int RoomMemberCount => _roomMemberCount;
    public string? RoomMemberId => _room.MemberId;
    public bool ChatPanelOpen => _chatPanelOpen;

    private string _syncStatus = string.Empty;
    public string SyncStatus { get => _syncStatus; private set => SetProperty(ref _syncStatus, value); }

    public bool CanControl => !_promotingSoloPlaylist && (!_room.Connected || _room.IsHost);

    public IAsyncRelayCommand LoginCommand { get; }
    public IAsyncRelayCommand CopyLoginQrCommand { get; }
    public IAsyncRelayCommand LogoutCommand { get; }
    public IAsyncRelayCommand ParseCommand { get; }
    public IAsyncRelayCommand PreviewVideoInputCommand { get; }
    public IAsyncRelayCommand SeekCommand { get; }
    public IAsyncRelayCommand RateCommand { get; }
    public IAsyncRelayCommand CreateRoomCommand { get; }
    public IAsyncRelayCommand JoinRoomCommand { get; }
    public IAsyncRelayCommand CopyInviteCommand { get; }
    public IAsyncRelayCommand LeaveRoomCommand { get; }
    public IAsyncRelayCommand EndRoomCommand { get; }
    public IAsyncRelayCommand SyncPlaybackCommand { get; }
    public IRelayCommand SaveRoomNicknameCommand { get; }

    public WatchWindowViewModel(
        ILoginCoordinator login,
        ILoginQrCodeRenderer qrRenderer,
        IUserSessionCoordinator session,
        IClipboardService clipboard,
        ISettingsStore settingsStore,
        VideoParseCoordinator parser,
        MainWindowViewModel downloadContent)
    {
        _login = login;
        _qrRenderer = qrRenderer;
        _session = session;
        _clipboard = clipboard;
        _settingsStore = settingsStore;
        _savedRoomNickname = settingsStore.Current.RoomNickname;
        RoomNicknameInput = _savedRoomNickname;
        if (!string.IsNullOrEmpty(_savedRoomNickname))
        {
            RoomNicknameStatus = $"已使用上次昵称：{_savedRoomNickname}";
        }
        _parser = parser;
        _downloadContent = downloadContent;
        _room.SnapshotReceived += OnSnapshotReceived;
        _room.ChatReceived += OnRoomChatReceived;
        _room.HostActionReceived += OnRoomHostActionReceived;
        _room.Disconnected += OnRoomDisconnected;
        _room.Closed += OnRoomClosed;
        _room.PlaylistRejected += OnPlaylistRejected;
        ShowLoginCommand = new RelayCommand(() => SelectSection("Login"));
        ShowHomeCommand = new AsyncRelayCommand(() => RunControlSafelyAsync(() => SelectPlaybackSectionAsync("Home")),
            AsyncRelayCommandOptions.AllowConcurrentExecutions);
        ShowRoomCommand = new AsyncRelayCommand(() => RunControlSafelyAsync(() =>
            SelectPlaybackSectionAsync(HasFilm || IsInRoom ? "Room" : "Home")), AsyncRelayCommandOptions.AllowConcurrentExecutions);
        ShowDownloadCommand = new AsyncRelayCommand(() => OpenUtilityAsync(AppRoute.Index, "下载"),
            AsyncRelayCommandOptions.AllowConcurrentExecutions);
        ShowSettingsCommand = new AsyncRelayCommand(() => OpenUtilityAsync(AppRoute.Settings, "设置"),
            AsyncRelayCommandOptions.AllowConcurrentExecutions);
        ClearVideoInputCommand = new RelayCommand(() => RoomVideoInput = string.Empty);
        ClearInviteCommand = new RelayCommand(() => InviteText = string.Empty);
        ToggleDockedChatCommand = new RelayCommand(ToggleDockedChat);
        SendChatCommand = new AsyncRelayCommand(async () =>
        {
            var draft = ChatDraft;
            if (await SendRoomChatSafelyAsync(draft).ConfigureAwait(true) && ChatDraft == draft)
                ChatDraft = string.Empty;
        });
        CopyUidCommand = new AsyncRelayCommand(() => RunControlSafelyAsync(
            () => _clipboard.SetTextAsync(AccountUid, _lifetime.Token)));
        LoginCommand = new AsyncRelayCommand(StartLoginAsync);
        CopyLoginQrCommand = new AsyncRelayCommand(CopyLoginQrAsync);
        LogoutCommand = new AsyncRelayCommand(LogoutAsync);
        ParseCommand = new AsyncRelayCommand(() => RunControlSafelyAsync(ParseAsync));
        PreviewVideoInputCommand = new AsyncRelayCommand(PreviewVideoInputAsync,
            AsyncRelayCommandOptions.AllowConcurrentExecutions);
        SeekCommand = new AsyncRelayCommand(() => RunControlSafelyAsync(SeekAsync));
        RateCommand = new AsyncRelayCommand(() => RunControlSafelyAsync(SetRateAsync));
        CreateRoomCommand = new AsyncRelayCommand(() => RunRoomOperationAsync(() => CreateRoomAsync(), creating: true));
        JoinRoomCommand = new AsyncRelayCommand(() => RunRoomOperationAsync(JoinRoomAsync));
        CopyInviteCommand = new AsyncRelayCommand(CopyInviteAsync);
        LeaveRoomCommand = new AsyncRelayCommand(() => RunRoomOperationAsync(LeaveRoomAsync));
        EndRoomCommand = new AsyncRelayCommand(() => ValidateEndRoomAuthority()
            ? RunRoomOperationAsync(EndRoomAsync) : Task.CompletedTask);
        SyncPlaybackCommand = new AsyncRelayCommand(() => RunControlSafelyAsync(SynchronizePlaybackAsync));
        SaveRoomNicknameCommand = new RelayCommand(SaveRoomNickname);
        RestorePlaylistDraft();
        _monitorTask = MonitorPlaybackAsync(_lifetime.Token);
    }

    public async Task InitializeAsync()
    {
        IsPreparing = true;
        try
        {
            var snapshot = await _session.RefreshAsync(_lifetime.Token).ConfigureAwait(true);
            IsLoggedIn = snapshot.UserInfo?.IsLogin == true;
            AccountName = IsLoggedIn ? snapshot.UserInfo!.Name : "未登录";
            AccountUid = IsLoggedIn ? snapshot.UserInfo!.Mid.ToString(CultureInfo.InvariantCulture) : string.Empty;
            AccountAvatar = IsLoggedIn ? snapshot.UserInfo!.Face : null;
            AccountStatus = IsLoggedIn
                ? (snapshot.UserInfo!.VipStatus == 1 ? "已登录 · 大会员" : "已登录")
                : "未登录";
            LoginStatus = IsLoggedIn ? string.Empty : "请用哔哩哔哩 App 扫码登录。";
            if (_player == null)
            {
                Status = IsLoggedIn ? "粘贴链接开始播放。" : "请先登录账号。";
            }
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
            return;
        }
        catch (Exception error) when (IsRoutineError(error))
        {
            AccountStatus = "登录状态检查失败";
            LoginStatus = "登录状态检查失败，请检查网络后重试扫码。";
            if (_player == null)
            {
                Status = "登录状态检查失败，请检查网络后重试。";
            }
        }
        finally
        {
            IsPreparing = false;
        }
        if (!_updateChecked && !_lifetime.IsCancellationRequested)
        {
            _updateChecked = true;
            await _downloadContent.CheckForUpdatesAsync().ConfigureAwait(true);
        }
    }

    public void AttachBrowser(NativeWebView roomBrowser)
    {
        _roomBrowser = roomBrowser;
        roomBrowser.WebMessageReceived += OnWebMessageReceived;
    }

    internal void ReportInteractionError(string message) => Status = message;

    private void SelectSection(string section)
    {
        if (_selectedSection != section)
        {
            if (ShowRoom) _inputOnLeavingPlayer = VideoInputResolver.Normalize(RoomVideoInput);
            HomePlaylistOpen = false;
            DockedPlaylistOpen = false;
            ClosePlaylistForm();
        }
        _sectionRevision++;
        _selectedSection = section;
        OnPropertyChanged(nameof(ShowHome));
        OnPropertyChanged(nameof(ShowSidebar));
        OnPropertyChanged(nameof(ShowLogin));
        OnPropertyChanged(nameof(ShowRoom));
        OnPropertyChanged(nameof(ShowDownload));
        OnPropertyChanged(nameof(ShowSettings));
        OnPropertyChanged(nameof(ShowUtility));
        OnPropertyChanged(nameof(ShowPlayer));
        OnPropertyChanged(nameof(ShowPreparationProgress));
        RefreshPlaylist();
    }

    private async Task SelectPlaybackSectionAsync(string section)
    {
        var pauseRoom = section == "Home" && ShowRoom && _room.Connected && _room.IsHost;
        var player = _roomPlayer;
        var rememberSoloPlayback = section != "Room" && ShowRoom && !_room.Connected
            && player != null && !_playerLoading;
        SelectSection(section);
        var revision = _sectionRevision;
        if (rememberSoloPlayback)
        {
            var wasPlaying = !await player!.GetPausedAsync(_lifetime.Token).ConfigureAwait(true);
            if (revision != _sectionRevision) return;
            _resumeSoloPlaybackOnRoomReturn = wasPlaying;
        }
        if (pauseRoom) _startWhenReady = false;
        var roomPause = pauseRoom ? SendHostControlAsync(new { type = "pause" })
            : Task.CompletedTask;
        try
        {
            if (!ShowRoom && player != null && !_playerLoading)
                await player.SetLocalPlaybackSuppressedAsync(true, _lifetime.Token).ConfigureAwait(true);
        }
        finally { await roomPause.ConfigureAwait(true); }
        // Preparation already applies the latest visible section when it completes.
        // Navigation must not await a hidden WebView's readiness or hold its button disabled.
        if (revision != _sectionRevision || _playerLoading) return;
        player = _roomPlayer;
        if (player == null) return;
        await player.SetLocalPlaybackSuppressedAsync(!ShowRoom, _lifetime.Token).ConfigureAwait(true);
        if (revision != _sectionRevision) return;
        if (ShowRoom && _room.Connected)
            await CorrectLatestPlaybackAsync(_lifetime.Token, forceSync: true).ConfigureAwait(true);
        else if (ShowRoom && _resumeSoloPlaybackOnRoomReturn)
        {
            _resumeSoloPlaybackOnRoomReturn = false;
            await player.SetPausedAsync(false, _lifetime.Token).ConfigureAwait(true);
        }
    }

    private void NotifyRoomMembershipChanged()
    {
        OnPropertyChanged(nameof(IsInRoom));
        OnPropertyChanged(nameof(IsHost));
        OnPropertyChanged(nameof(CanJoinOrCreate));
        OnPropertyChanged(nameof(PlaybackSummary));
        RefreshPlaylist();
    }

    private async Task OpenUtilityAsync(AppRoute route, string title)
    {
        UtilityTitle = title;
        UtilityError = string.Empty;
        SelectSection(route == AppRoute.Settings ? "Settings" : "Download");
        var revision = _sectionRevision;
        try
        {
            if (route != AppRoute.Settings)
            {
                if (_downloadToolsPreparation is null or { IsFaulted: true } or { IsCanceled: true })
                    _downloadToolsPreparation = Task.Run(BundledTools.EnsureDownloadTools, _lifetime.Token);
                OnPropertyChanged(nameof(ShowPreparationProgress));
                await _downloadToolsPreparation.ConfigureAwait(true);
            }
            if (revision != _sectionRevision || _lifetime.IsCancellationRequested) return;
            if (!_downloadLoaded)
            {
                _downloadContent.LoadedCommand?.Execute(null);
                _downloadLoaded = true;
                _utilityRoute = AppRoute.Index;
            }
            if (_utilityRoute != route)
            {
                _downloadContent.OpenPage(route);
                _utilityRoute = route;
            }
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
            return;
        }
        catch (Exception error) when (IsRoutineError(error))
        {
            if (revision == _sectionRevision)
                UtilityError = "页面准备失败，请检查本机存储空间后重试。";
        }
        finally
        {
            OnPropertyChanged(nameof(ShowPreparationProgress));
        }
    }

    private void OnWebMessageReceived(object? sender, WebMessageReceivedEventArgs args)
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            using var message = JsonDocument.Parse(args.Body ?? string.Empty);
            var root = message.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("source", out var source)
                || source.ValueKind != JsonValueKind.String
                || !root.TryGetProperty("type", out var type)
                || type.ValueKind != JsonValueKind.String)
            {
                return;
            }

            if (source.GetString() == "biliCinemaPlaylist")
            {
                HandlePlaylistOverlayMessage(root, type.GetString());
                return;
            }
            if (!_room.Connected) return;

            if (source.GetString() == "biliCinemaChat")
            {
                HandleChatWebMessage(root, type.GetString());
                return;
            }

            if (source.GetString() != "biliCinemaPlayer" || _roomPlayer == null || _playerLoading
                || _promotingSoloPlaylist || !ShowRoom)
            {
                return;
            }

            var command = CreateHostControl(root, type.GetString());
            if (command != null)
            {
                if (_room.IsHost)
                {
                    if (type.GetString() == "pause") _startWhenReady = false;
                    _ = RunControlSafelyAsync(() => SendHostControlAsync(command));
                }
                else
                {
                    var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                    if (now - _lastGuestControlWarningAtUnixMs >= 3000)
                    {
                        _lastGuestControlWarningAtUnixMs = now;
                        AddHostActionNotice("当前由房主控制播放，可在聊天中提出调整请求");
                    }
                }
            }
        }
        catch (JsonException)
        {
            // Ignore unrelated messages from the Bilibili page.
        }
    }

    private void HandleChatWebMessage(JsonElement root, string? type)
    {
        if (type == "toggleDockedPanel")
        {
            if (ShowRoom && IsInRoom) ToggleDockedChatCommand.Execute(null);
            return;
        }
        if (type == "panelState" && root.TryGetProperty("open", out var open)
            && open.ValueKind is JsonValueKind.True or JsonValueKind.False)
        {
            _chatPanelOpen = open.GetBoolean();
            return;
        }

        if (type == "send" && root.TryGetProperty("text", out var chatText)
            && chatText.ValueKind == JsonValueKind.String
            && chatText.GetString() is { } text)
        {
            _ = SendRoomChatSafelyAsync(text);
        }
    }

    private static object? CreateHostControl(JsonElement root, string? type)
        => type switch
        {
            "play" => new { type = "play" },
            "pause" => new { type = "pause" },
            "seeked" when root.TryGetProperty("position", out var position)
                          && position.ValueKind == JsonValueKind.Number
                          && position.TryGetDouble(out var seconds)
                          && double.IsFinite(seconds) && seconds is >= 0 and <= 86400
                => new { type = "seek", positionSeconds = seconds },
            "ratechange" when root.TryGetProperty("rate", out var rate)
                              && rate.ValueKind == JsonValueKind.Number
                              && rate.TryGetDouble(out var speed)
                              && double.IsFinite(speed) && speed is >= 0.25 and <= 3
                => new { type = "rate", rate = speed },
            _ => null
        };

    private void SaveRoomNickname()
    {
        var nickname = RoomNicknameInput.Trim();
        if (nickname.Length is < 1 or > 24 || nickname.Any(char.IsControl))
        {
            RoomNicknameStatus = "昵称请输入 1–24 个可见字符。";
            return;
        }

        _savedRoomNickname = nickname;
        _settingsStore.Update(settings => settings with { RoomNickname = nickname });
        RoomNicknameInput = nickname;
        RoomNicknameStatus = $"已保存我的昵称：{nickname}";
    }

    private async Task<bool> SendRoomChatSafelyAsync(string text)
    {
        if (!_room.Connected || string.IsNullOrWhiteSpace(text)
            || text.Length > 500 || text.Any(character => char.IsControl(character) && character != '\n'))
        {
            return false;
        }

        try
        {
            await _room.SendAsync(new
            {
                type = "chat",
                nickname = string.IsNullOrWhiteSpace(_savedRoomNickname)
                    ? (_room.IsHost ? "房主" : "访客") : _savedRoomNickname,
                text = text.Trim()
            }, _lifetime.Token).ConfigureAwait(true);
            return true;
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
            // Closing the watch window cancels an in-flight chat send.
        }
        catch (Exception error) when (IsRoutineError(error))
        {
            RoomState = "消息发送失败，请检查房间连接。";
        }
        return false;
    }

    private void OnRoomChatReceived(WatchRoomChatMessage message)
    {
        var roomCode = _room.RoomCode;
        Dispatcher.UIThread.Post(() =>
        {
            if (_disposed || !_room.Connected || roomCode != _room.RoomCode)
            {
                return;
            }

            _chatMessages.Add(message with
            {
                IsSelf = string.Equals(message.MemberId, _room.MemberId, StringComparison.Ordinal)
            });
            if (_chatMessages.Count > 80)
            {
                _chatMessages.RemoveAt(0);
            }
            _chatRevision++;
            OnPropertyChanged(nameof(ChatRevision));
            if (message.MemberId != _room.MemberId)
            {
                _latestChatToast = message;
                _latestChatToastReceivedAtUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                _chatToastSequence++;
            }
        });
    }

    private void OnRoomHostActionReceived(WatchRoomHostAction action)
    {
        var roomCode = _room.RoomCode;
        Dispatcher.UIThread.Post(() =>
        {
            if (_disposed || !_room.Connected || _room.IsHost || roomCode != _room.RoomCode)
            {
                return;
            }
            var text = action.Action switch
            {
                "select" => "房主切换了视频",
                "play" => "房主开始播放",
                "pause" => "房主暂停了播放",
                "seek" when action.PositionSeconds is >= 0 =>
                    $"房主跳转到 {TimeSpan.FromSeconds(action.PositionSeconds.Value):hh\\:mm\\:ss}",
                "rate" when action.Rate is > 0 => $"房主调整为 {action.Rate:0.##} 倍速",
                _ => null
            };
            if (text != null)
            {
                AddHostActionNotice(text);
            }
        });
    }

    private void AddHostActionNotice(string text)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        _hostActionNotices.RemoveAll(notice => now - notice.ReceivedAtUnixMs >= 1000);
        _hostActionToastSequence++;
        _hostActionNotices.Add((_hostActionToastSequence, text, now));
        if (_hostActionNotices.Count > 6) _hostActionNotices.RemoveAt(0);
    }

    private void ClearRoomChat()
    {
        _chatPanelOpen = false;
        ChatDraft = string.Empty;
        _pendingHostMediaKey = null;
        _chatMessages.Clear();
        _latestChatToast = null;
        _hostActionNotices.Clear();
        _latestChatToastReceivedAtUnixMs = 0;
        _chatRevision++;
        OnPropertyChanged(nameof(ChatRevision));
        _chatToastSequence++;
        _hostActionToastSequence++;
    }

    private async Task StartLoginAsync()
    {
        if (_loginCancellation != null)
        {
            await _loginCancellation.CancelAsync().ConfigureAwait(true);
        }
        _loginCancellation?.Dispose();
        _loginCancellation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        var cancellationToken = _loginCancellation.Token;
        try
        {
            LoginQrCode?.Dispose();
            LoginQrCode = null;
            _loginQrUri = null;
            LoginStatus = "正在生成登录二维码…";
            var loginUrl = await _login.RequestLoginUrlAsync(cancellationToken).ConfigureAwait(true);
            if (loginUrl?.Code != 0 || loginUrl.Data?.QrCodeAddress == null
                || loginUrl.Data.QrcodeKey == null)
            {
                LoginStatus = "二维码生成失败，请重试。";
                return;
            }

            var uri = new Uri(loginUrl.Data.QrCodeAddress, UriKind.Absolute);
            LoginQrCode?.Dispose();
            LoginQrCode = _qrRenderer.Render(uri);
            _loginQrUri = uri;
            LoginStatus = "请用哔哩哔哩 App 扫码并确认；也可复制二维码图片私下发送。";
            while (!cancellationToken.IsCancellationRequested)
            {
                await Task.Delay(1000, cancellationToken).ConfigureAwait(true);
                var result = await _login.GetLoginStatusAsync(
                    loginUrl.Data.QrcodeKey, cancellationToken).ConfigureAwait(true);
                var data = result?.Status.Data;
                if (data == null || data.Code is 86101 or 86090)
                {
                    continue;
                }

                if (data.Code == 86038)
                {
                    LoginStatus = "二维码已过期，请重新获取。";
                    LoginQrCode?.Dispose();
                    LoginQrCode = null;
                    _loginQrUri = null;
                    return;
                }

                if (data.Code == 0)
                {
                    var redirect = new Uri(data.RedirectAddress, UriKind.Absolute);
                    if (!await _login.SaveLoginCookiesAsync(result!, redirect, cancellationToken)
                            .ConfigureAwait(true))
                    {
                        LoginStatus = "登录验证失败，请重新扫码。";
                        return;
                    }

                    await InitializeAsync().ConfigureAwait(true);
                    LoginQrCode?.Dispose();
                    LoginQrCode = null;
                    _loginQrUri = null;
                    if (_lastSnapshot != null && _room.Connected)
                    {
                        _lastVersion = -1;
                        await ApplySnapshotAsync(_lastSnapshot).ConfigureAwait(true);
                    }
                    return;
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return;
        }
        catch (Exception error) when (IsRoutineError(error))
        {
            LoginStatus = LoginFailureMessage.FromException(error);
        }
    }

    private async Task CopyLoginQrAsync()
    {
        if (LoginQrCode == null || _loginQrUri == null)
        {
            LoginStatus = "请先获取有效的登录二维码。";
            return;
        }

        try
        {
            var image = LoginQrShareImageRenderer.Render(_loginQrUri);
            await _clipboard.SetPngImageAsync(image, _lifetime.Token).ConfigureAwait(true);
            LoginStatus = "登录分享卡片已复制到剪贴板。";
        }
        catch (Exception error) when (IsRoutineError(error))
        {
            LoginStatus = "复制二维码失败，请重试。";
        }
    }

    private async Task LogoutAsync()
    {
        await LeaveRoomAsync().ConfigureAwait(true);
        StopPlayback();
        var browserCookiesCleared = true;
        try
        {
            await BilibiliWebPlaybackSession.ClearBilibiliCookiesAsync(_roomBrowser).ConfigureAwait(true);
        }
        catch (Exception error) when (IsRoutineError(error))
        {
            browserCookiesCleared = false;
        }
        if (_loginCancellation != null)
        {
            await _loginCancellation.CancelAsync().ConfigureAwait(true);
        }
        IsLoggedIn = false;
        AccountName = "未登录";
        AccountUid = string.Empty;
        AccountAvatar = null;
        AccountStatus = "未登录 B 站账号";
        if (!LoginHelper.DeleteLoginInfoCookies())
        {
            LoginStatus = "本机登录信息清理失败，请检查数据目录权限。";
            return;
        }

        await InitializeAsync().ConfigureAwait(true);
        LoginStatus = browserCookiesCleared
            ? "已退出本机 B 站账号。"
            : "已删除本机登录信息；请关闭观影窗口以结束网页会话。";
    }

    private async Task ParseAsync()
    {
        if (_room.Connected && !_room.IsHost)
        {
            Status = "房间内由房主选择影片。";
            return;
        }

        var input = VideoInputResolver.Normalize(RoomVideoInput);
        if (input.Length == 0)
        {
            Status = "请输入视频链接或 BV 号。";
            return;
        }
        var startFromHome = ShowHome;
        SelectSection("Room");
        var mediaToken = await BeginMediaChangeAsync().ConfigureAwait(true);
        await ParseInputAsync(input, mediaToken)
            .ConfigureAwait(true);
        if (!IsLoggedIn || _roomPage == null || _roomParsedInput != input)
        {
            return;
        }

        if (_room.IsHost)
        {
            _pendingHostMediaKey = MediaKey(_roomPage);
            await SendHostControlAsync(new
            {
                type = "select",
                media = MediaForPage(_roomPage)
            }).ConfigureAwait(true);
        }
        else SelectSoloMedia(_roomPage, startFromHome);

        if (mediaToken.IsCancellationRequested) return;
        await StartPlaybackAsync(startPaused: true, mediaToken).ConfigureAwait(true);
    }

    private async Task PreviewVideoInputAsync()
    {
        var input = VideoInputResolver.Normalize(RoomVideoInput);
        var generation = Interlocked.Increment(ref _previewGeneration);
        var request = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        var previous = Interlocked.Exchange(ref _previewCancellation, request);
        try
        {
            if (previous != null) await previous.CancelAsync().ConfigureAwait(true);
            await ResolvePreviewAsync(input, generation, request.Token).ConfigureAwait(true);
        }
        finally
        {
            Interlocked.CompareExchange(ref _previewCancellation, null, request);
            request.Dispose();
        }
    }

    private async Task ResolvePreviewAsync(string input, int generation, CancellationToken cancellationToken)
    {
        if (string.Equals(input, _previewResolvedInput, StringComparison.Ordinal)) return;
        PreviewFilmTitle = string.Empty;
        _homePreviewChoices = [];
        PreviewFilmCover = null;
        PreviewFilmDuration = string.Empty;
        if (input.Length == 0)
        {
            PreviewStatus = string.Empty;
            return;
        }
        if (!IsLoggedIn)
        {
            PreviewStatus = "请先扫码登录。";
            return;
        }

        PreviewStatus = "正在解析影片…";
        try
        {
            var detail = await _parser.LoadDetailAsync(input, refresh: true, cancellationToken)
                .ConfigureAwait(true);
            if (cancellationToken.IsCancellationRequested || generation != _previewGeneration
                || !string.Equals(input, VideoInputResolver.Normalize(RoomVideoInput), StringComparison.Ordinal))
                return;
            var page = SelectPage(detail.VideoSections.SelectMany(section => section.VideoPages).ToArray(),
                input, selectedCid: 0);
            if (page == null || !IsPlayablePage(page))
            {
                PreviewStatus = "没有找到可播放的影片，请检查链接。";
                return;
            }
            PreviewFilmTitle = $"{detail.VideoInfoView?.Title ?? string.Empty} · {page.Name}";
            PreviewFilmCover = detail.VideoInfoView?.CoverUrl;
            PreviewFilmDuration = page.Duration;
            _homePreviewChoices = PlaylistChoicesFor(detail, input);
            PreviewStatus = "影片已解析";
            _previewResolvedInput = input;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return;
        }
        catch (Exception error) when (IsRoutineError(error))
        {
            if (generation == _previewGeneration)
                PreviewStatus = "解析失败。请检查链接、账号及网络。";
        }
    }

    private async Task<CancellationToken> BeginMediaChangeAsync()
    {
        var previous = _mediaCancellation;
        _mediaCancellation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        var token = _mediaCancellation.Token;
        try
        {
            await previous.CancelAsync().ConfigureAwait(true);
            // The old preparation owns the same native browser. Let its cancellation
            // and disposal finish before a new selection can navigate that browser.
            await _playerPreparation.ConfigureAwait(true);
        }
        finally { previous.Dispose(); }
        token.ThrowIfCancellationRequested();
        StopPlayback();
        _roomPage = null;
        _roomPages = [];
        _roomParsedInput = null;
        _roomVideoTitle = string.Empty;
        _resumeMediaKey = null;
        _resumeAtSeconds = 0;
        RoomFilmTitle = string.Empty;
        FilmCover = null;
        FilmDuration = string.Empty;
        DurationSeconds = 1;
        SeekPositionSeconds = 0;
        RefreshPlaylist();
        return token;
    }

    private async Task ParseInputAsync(string input, CancellationToken cancellationToken, long selectedCid = 0)
    {
        using var parsing = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken,
            _mediaCancellation.Token);
        cancellationToken = parsing.Token;
        input = VideoInputResolver.Normalize(input);
        if (!IsLoggedIn)
        {
            Status = "请先扫码登录。";
            return;
        }

        if (string.IsNullOrWhiteSpace(input))
        {
            Status = "请输入影片链接。";
            return;
        }

        try
        {
            Status = "正在解析影片…";
            var detail = await _parser.LoadDetailAsync(input.Trim(), refresh: true, cancellationToken)
                .ConfigureAwait(true);
            cancellationToken.ThrowIfCancellationRequested();
            var pages = detail.VideoSections.SelectMany(section => section.VideoPages).ToArray();
            var page = SelectPage(pages, input, selectedCid);
            if (page == null)
            {
                Status = "没有找到该视频页面，请检查链接和分 P 编号。";
                return;
            }
            if (!IsPlayablePage(page))
            {
                Status = "没有找到可播放的 B 站视频页面。";
                return;
            }

            StopPlayback();
            if (_resumeMediaKey != MediaKey(page))
            {
                _resumeMediaKey = null;
                _resumeAtSeconds = 0;
            }
            _roomPage = page;
            _roomPages = pages;
            _roomVideoTitle = detail.VideoInfoView?.Title ?? string.Empty;
            _roomParsedInput = input.Trim();
            RoomFilmTitle = $"{_roomVideoTitle} · {page.Name}";
            FilmCover = detail.VideoInfoView?.CoverUrl;
            FilmDuration = page.Duration;
            if (_room.Connected && !_room.IsHost)
            {
                RoomVideoInput = input.Trim();
            }
            DurationSeconds = 1;
            SeekPositionSeconds = 0;
            Status = "影片已解析，正在准备画面…";
            RefreshPlaylist();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return;
        }
        catch (Exception error) when (IsRoutineError(error))
        {
            Status = "解析失败。请确认账号仍有效、影片可访问及网络连接。";
        }
    }

    internal static VideoPage? SelectPage(VideoPage[] pages, string input, long selectedCid)
    {
        var episodeId = ParseEntrance.GetBangumiEpisodeId(input);
        var bvid = ParseEntrance.GetBvId(input);
        var avid = ParseEntrance.GetAvId(input);
        var requestedPage = Uri.TryCreate(input, UriKind.Absolute, out var inputUri)
            ? ParsePageNumber(inputUri.Query) : 0;
        if (episodeId > 0) return pages.FirstOrDefault(candidate => candidate.EpisodeId == episodeId);
        if (selectedCid > 0) return pages.FirstOrDefault(candidate => candidate.Cid == selectedCid);
        if (!string.IsNullOrEmpty(bvid))
        {
            return pages.FirstOrDefault(candidate => candidate.Bvid == bvid
                && (requestedPage == 0 || candidate.Page == requestedPage));
        }
        if (avid > 0)
        {
            return pages.FirstOrDefault(candidate => candidate.Avid == avid
                && (requestedPage == 0 || candidate.Page == requestedPage));
        }
        return pages.Length > 0 ? pages[0] : null;
    }

    internal static VideoPage? SelectPlayerPage(
        VideoPage[] pages, Uri uri, long cid = 0, VideoPage? current = null)
    {
        if (!IsTrustedPlayerUri(uri)) return null;
        var selectedByUri = IsPlayerPageUri(uri)
            ? SelectPage(pages, uri.AbsoluteUri, 0) : null;
        var routeHasPart = ParsePageNumber(uri.Query) > 0;
        if (cid > 0 && (selectedByUri == null
                || uri.AbsolutePath.StartsWith("/video/", StringComparison.Ordinal) && !routeHasPart
                || current != null && MediaKey(selectedByUri) == MediaKey(current)))
        {
            return pages.FirstOrDefault(page => page.Cid == cid) ?? selectedByUri;
        }
        return selectedByUri;
    }

    private async Task<bool> RefreshPlayerSelectionAsync(
        BilibiliWebPlaybackSession player, CancellationToken cancellationToken)
    {
        using var refreshing = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken,
            _mediaCancellation.Token);
        cancellationToken = refreshing.Token;
        var current = _roomPage;
        if (current == null || !ReferenceEquals(player, _player)) return false;

        var identity = await player.GetPageIdentityAsync(cancellationToken).ConfigureAwait(true);
        if (!OwnsPlayerSelection(player)) return false;
        var uri = identity.PageUri;
        if (uri == null) return false;
        var selected = SelectPlayerPage(_roomPages, uri, identity.Cid, current);
        if (_room.Connected && !_room.IsHost)
        {
            if (!IsTrustedPlayerUri(uri) || selected == null && !IsPlayerPageUri(uri)
                || selected != null
                && MediaKey(selected) == MediaKey(current)) return false;
            // A guest can change Bilibili's local player page, but room media belongs
            // to the host. Restore the current selection instead of drifting silently.
            StopPlayback();
            await StartPlaybackAsync(true, cancellationToken).ConfigureAwait(true);
            return true;
        }

        var resolvedPages = _roomPages;
        var resolvedTitle = _roomVideoTitle;
        if (selected == null)
        {
            if (!IsPlayerPageUri(uri)) return false;
            var detail = await _parser.LoadDetailAsync(uri.AbsoluteUri, refresh: true, cancellationToken)
                .ConfigureAwait(true);
            cancellationToken.ThrowIfCancellationRequested();
            var pages = detail.VideoSections.SelectMany(section => section.VideoPages).ToArray();
            selected = SelectPlayerPage(pages, uri, identity.Cid, current);
            if (selected == null || !IsPlayablePage(selected)) return false;
            resolvedPages = pages;
            resolvedTitle = detail.VideoInfoView?.Title ?? string.Empty;
        }

        if (!OwnsPlayerSelection(player) || MediaKey(selected) == MediaKey(current))
            return false;
        var wasPlaying = _lastSnapshot?.Playing == true
            || HostPlaybackIntent(_startWhenReady,
                !await player.GetPausedAsync(cancellationToken).ConfigureAwait(true), _lastSnapshot);
        StopPlayback();
        _roomPages = resolvedPages;
        _roomVideoTitle = resolvedTitle;
        _roomPage = selected;
        RoomFilmTitle = $"{_roomVideoTitle} · {selected.Name}";
        var selectedUrl = BilibiliWebPlaybackSession.BuildPlayerUri(selected).AbsoluteUri;
        RoomVideoInput = selectedUrl;
        _roomParsedInput = selectedUrl;
        if (_room.IsHost)
        {
            _pendingHostMediaKey = MediaKey(selected);
            try
            {
                await _room.SendAsync(new { type = "select", media = MediaForPage(selected) },
                    cancellationToken).ConfigureAwait(true);
                await StartPlaybackAsync(true, cancellationToken).ConfigureAwait(true);
                if (wasPlaying)
                {
                    await _room.SendAsync(new { type = "play" }, cancellationToken).ConfigureAwait(true);
                }
            }
            catch
            {
                _pendingHostMediaKey = null;
                throw;
            }
        }
        else
        {
            SelectSoloMedia(selected, startFromHome: false);
            await StartPlaybackAsync(!wasPlaying, cancellationToken).ConfigureAwait(true);
        }
        return true;
    }

    private bool OwnsPlayerSelection(BilibiliWebPlaybackSession player) =>
        !_promotingSoloPlaylist && ReferenceEquals(player, _player);

    private static bool IsTrustedPlayerUri(Uri uri)
        => uri.Scheme == Uri.UriSchemeHttps
            && uri.Host.Equals("www.bilibili.com", StringComparison.OrdinalIgnoreCase)
            && (uri.AbsolutePath.StartsWith("/bangumi/play/", StringComparison.Ordinal)
                || uri.AbsolutePath.StartsWith("/video/", StringComparison.Ordinal));

    private static bool IsPlayerPageUri(Uri uri)
        => IsTrustedPlayerUri(uri)
            && (uri.AbsolutePath.StartsWith("/bangumi/play/ep", StringComparison.Ordinal)
                && ParseEntrance.GetBangumiEpisodeId(uri.AbsoluteUri) > 0
                || uri.AbsolutePath.StartsWith("/video/", StringComparison.Ordinal)
                    && (!string.IsNullOrEmpty(ParseEntrance.GetBvId(uri.AbsoluteUri))
                        || ParseEntrance.GetAvId(uri.AbsoluteUri) > 0));

    private static bool IsPlayablePage(VideoPage page)
        => page.EpisodeId > 0 || page.Cid > 0
            && (!string.IsNullOrEmpty(page.Bvid) || page.Avid > 0);

    private static int ParsePageNumber(string query)
    {
        foreach (var part in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part.StartsWith("p=", StringComparison.OrdinalIgnoreCase)
                && int.TryParse(part.AsSpan(2), NumberStyles.None, CultureInfo.InvariantCulture, out var page)
                && page > 0)
            {
                return page;
            }
        }
        return 0;
    }

    private static string MediaKey(VideoPage page) => page.EpisodeId > 0
        ? $"ep:{page.EpisodeId}"
        : $"video:{page.Bvid}:{page.Avid}:{page.Cid}";

    private static bool SameMedia(VideoPage? page, WatchRoomMedia? media)
        => page != null && media != null
            && (media.EpisodeId > 0
                ? page.EpisodeId == media.EpisodeId
                : page.Cid > 0 && page.Cid == media.Cid
                    && (string.IsNullOrEmpty(media.Bvid) || page.Bvid == media.Bvid)
                    && (media.Aid <= 0 || page.Avid == media.Aid));

    private static WatchRoomMedia MediaIdentityForPage(VideoPage page) => new()
    {
        EpisodeId = Math.Max(0, page.EpisodeId),
        Aid = Math.Max(0, page.Avid),
        Cid = Math.Max(0, page.Cid),
        Bvid = string.IsNullOrEmpty(page.Bvid) ? null : page.Bvid
    };

    private static WatchRoomMedia MediaForPage(VideoPage page) => MediaIdentityForPage(page);

    private static string MediaUrl(WatchRoomMedia media)
        => media.EpisodeId > 0
            ? $"https://www.bilibili.com/bangumi/play/ep{media.EpisodeId}"
            : !string.IsNullOrEmpty(media.Bvid)
                ? $"https://www.bilibili.com/video/{media.Bvid}"
                : $"https://www.bilibili.com/video/av{media.Aid}";

    private async Task StartPlaybackAsync(bool startPaused, CancellationToken cancellationToken,
        double? initialPosition = null)
    {
        if (_playerLoading)
        {
            await _playerPreparation.WaitAsync(cancellationToken).ConfigureAwait(true);
            return;
        }

        _playerPreparation = PreparePlaybackAsync(startPaused, initialPosition, cancellationToken);
        await _playerPreparation.ConfigureAwait(true);
    }

    private async Task PreparePlaybackAsync(bool startPaused, double? initialPosition,
        CancellationToken cancellationToken)
    {
        using var preparing = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken,
            _mediaCancellation.Token);
        cancellationToken = preparing.Token;

        var page = _roomPage;
        var browser = _roomBrowser;
        if (page == null || browser == null)
        {
            Status = "请先解析影片，并等待网页播放器准备好。";
            return;
        }

        try
        {
            _playerLoading = true;
            if (_room.Connected)
            {
                await SendReadinessAsync("ready", false, PlaylistMediaRevision(page), cancellationToken)
                    .ConfigureAwait(true);
            }
            StopPlayback();
            Status = "正在打开 B 站网页播放器…";
            var player = await BilibiliWebPlaybackSession.StartAsync(browser, page,
                startPaused || initialPosition.HasValue, cancellationToken).ConfigureAwait(true);
            _roomPlayer = player;
            await player.SetPlaylistAutoplayOwnerAsync(UsesPlaylistAutoplay, cancellationToken).ConfigureAwait(true);
            if (!ShowRoom)
                await player.SetLocalPlaybackSuppressedAsync(true, cancellationToken).ConfigureAwait(true);
            if (initialPosition is { } position)
            {
                await player.SeekAsync(position, cancellationToken).ConfigureAwait(true);
                if (!startPaused && ShowRoom)
                    await player.SetPausedAsync(false, cancellationToken).ConfigureAwait(true);
            }
            else if (_resumeMediaKey == MediaKey(page) && _resumeAtSeconds > 0)
            {
                await player.SeekAsync(_resumeAtSeconds, cancellationToken).ConfigureAwait(true);
                _resumeMediaKey = null;
                _resumeAtSeconds = 0;
            }
            PlayerReady = true;
            PlayerOpacity = 1;
            Status = startPaused ? "已就绪" : "正在播放";
            _recoveries = 0;
            await AnnouncePlayerReadyAsync(player, cancellationToken, publishHostPlayback: !initialPosition.HasValue)
                .ConfigureAwait(true);
            await player.SetLocalPlaybackSuppressedAsync(!ShowRoom, cancellationToken)
                .ConfigureAwait(true);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // A new media selection owns the browser and its user-facing status.
        }
        catch (Exception error) when (IsRoutineError(error))
        {
            Status = error is InvalidOperationException ? error.Message : "网页播放失败，请检查网络和登录状态。";
        }
        finally
        {
            _playerLoading = false;
        }
    }

    private async Task AnnouncePlayerReadyAsync(BilibiliWebPlaybackSession player,
        CancellationToken cancellationToken, bool publishHostPlayback = true)
    {
        if (!_room.Connected || !ReferenceEquals(player, _roomPlayer)
            || !_room.IsHost && !SameMedia(_roomPage, _lastSnapshot?.Media)) return;
        _lastBuffering = await player.GetBufferingAsync(cancellationToken).ConfigureAwait(true);
        var revision = PlaylistMediaRevision(_roomPage);
        await SendReadinessAsync("buffering", _lastBuffering, revision, cancellationToken)
            .ConfigureAwait(true);
        if (_room.IsHost && ShowRoom)
        {
            if (publishHostPlayback)
                await PublishHostPlaybackAsync(player, cancellationToken).ConfigureAwait(true);
            _startWhenReady = false;
        }
        await SendReadinessAsync("ready", true, revision, cancellationToken).ConfigureAwait(true);
    }

    private async Task PublishHostPlaybackAsync(BilibiliWebPlaybackSession player,
        CancellationToken cancellationToken)
    {
        var page = _roomPage;
        if (!_room.Connected || !_room.IsHost || page == null) return;
        var state = await player.GetPlaybackStateAsync(cancellationToken).ConfigureAwait(true);
        if (!ReferenceEquals(player, _roomPlayer) || !ReferenceEquals(page, _roomPage)) return;
        await _room.SendAsync(new
        {
            type = "sync",
            media = MediaForPage(page),
            positionSeconds = state.PositionSeconds,
            rate = state.Rate,
            playing = HostPlaybackIntent(_startWhenReady, state.Playing, _lastSnapshot)
        }, cancellationToken).ConfigureAwait(true);
    }

    internal static bool HostPlaybackIntent(bool startWhenReady, bool playerPlaying, WatchRoomSnapshot? snapshot)
        => startWhenReady || playerPlaying
           || snapshot is { WaitingForReady: true, Host.Online: true };

    private async Task SynchronizePlaybackAsync()
    {
        if (_room.Connected && !_room.IsHost && _lastSnapshot is { } snapshot)
        {
            // Retry the room's selection, including a failed initial parse. A stale
            // local player must never be repaired or reported as synchronized.
            await ApplySnapshotAsync(snapshot, retryMedia: true).ConfigureAwait(true);
            return;
        }
        var player = _roomPlayer;
        if (player == null || _playerLoading)
        {
            Status = _playerLoading ? "播放器正在准备，请稍候再检查。" : "请先解析视频，再检查播放器。";
            return;
        }
        Status = "正在检查播放器…";
        var surfaceReady = await player.CheckAndRepairSurfaceAsync(_lifetime.Token).ConfigureAwait(true);
        if (!ReferenceEquals(player, _roomPlayer) || _playerLoading) return;
        if (surfaceReady)
        {
            PlayerReady = true;
            PlayerOpacity = 1;
        }
        if (!_room.Connected)
        {
            Status = surfaceReady ? "播放器检查完成。" : "播放器操作栏尚未恢复，请稍后重试或重新解析视频。";
            return;
        }
        if (_room.IsHost)
        {
            await PublishHostPlaybackAsync(player, _lifetime.Token).ConfigureAwait(true);
            Status = surfaceReady ? "播放器检查完成，已将当前播放状态发送到房间。"
                : "已同步房间进度；播放器操作栏尚未恢复，请稍后重试。";
        }
        else
        {
            await CorrectLatestPlaybackAsync(_lifetime.Token, forceSync: true).ConfigureAwait(true);
            Status = surfaceReady ? "播放器检查完成，已与房主播放进度同步。"
                : "已与房主同步；播放器操作栏尚未恢复，请稍后重试。";
        }
    }

    private async Task SeekAsync()
    {
        if (!double.TryParse(SeekSeconds, NumberStyles.Float, CultureInfo.InvariantCulture,
                out var seconds) || !double.IsFinite(seconds) || seconds < 0)
        {
            Status = "请输入有效的跳转秒数。";
            return;
        }

        if (_room.Connected)
        {
            await SendHostControlAsync(new { type = "seek", positionSeconds = seconds })
                .ConfigureAwait(true);
        }
        else if (_player != null)
        {
            await _player.SeekAsync(seconds, _lifetime.Token).ConfigureAwait(true);
        }
    }

    public void BeginSeekDrag() => _seekDragging = true;

    public async Task EndSeekDragAsync()
    {
        _seekDragging = false;
        SeekSeconds = SeekPositionSeconds.ToString("0.###", CultureInfo.InvariantCulture);
        await RunControlSafelyAsync(SeekAsync).ConfigureAwait(true);
    }

    private async Task SetRateAsync()
    {
        if (!double.TryParse(RateText, NumberStyles.Float, CultureInfo.InvariantCulture,
                out var rate) || !double.IsFinite(rate) || rate is < 0.5 or > 2)
        {
            Status = "倍速范围为 0.5–2.0。";
            return;
        }

        if (_room.Connected)
        {
            await SendHostControlAsync(new { type = "rate", rate }).ConfigureAwait(true);
        }
        else if (_player != null)
        {
            await _player.SetSpeedAsync(rate, _lifetime.Token).ConfigureAwait(true);
        }
    }

    private async Task SendHostControlAsync(object message)
    {
        if (_promotingSoloPlaylist) return;
        if (!_room.IsHost)
        {
            Status = "仅房主可调整播放；可在聊天中提出请求。";
            return;
        }

        try
        {
            await _room.SendAsync(message, _lifetime.Token).ConfigureAwait(true);
        }
        catch (Exception error) when (IsRoutineError(error))
        {
            RoomState = "房间连接中断，正在重连。";
        }
    }

    private async Task RunControlSafelyAsync(Func<Task> action)
    {
        try
        {
            await action().ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            // Superseded selections and shutdown are cancellation, not playback errors.
        }
        catch (Exception error) when (IsRoutineError(error))
        {
            Status = error is InvalidOperationException
                ? error.Message
                : "播放控制失败，请检查播放器或房间连接。";
        }
    }

    private void ReportRoomCreationProgress(RoomCreationProgress progress)
    {
        if (!_isCreatingRoom || _disposed) return;
        RoomCreationPercentage = Math.Max(RoomCreationPercentage, Math.Clamp(progress.Percentage, 0, 100));
        RoomCreationStep = progress.Step;
    }

    private async Task RunRoomOperationAsync(Func<Task> action, bool creating = false)
    {
        if (_disposed) return;
        if (creating)
        {
            if (_isCreatingRoom) return;
            if (_room.Connected)
            {
                RoomState = "已经在房间内；请先结束或离开当前房间。";
                return;
            }
            _roomCreationProgressDismissal?.Dispose();
            _roomCreationProgressDismissal = null;
            _isCreatingRoom = true;
            _roomCreationClock.Restart();
            _roomCreationElapsedSeconds = 0;
            RoomCreationPercentage = 0;
            RoomCreationStep = "等待前一次房间操作完成";
            ShowRoomCreationProgress = true;
            IsPreparing = true;
        }
        try
        {
            if (_roomReconnectCancellation is { } reconnect)
                await reconnect.CancelAsync().ConfigureAwait(true);
            await _roomOperationGate.WaitAsync(_lifetime.Token).ConfigureAwait(true);
            try
            {
                if (!_disposed) await action().ConfigureAwait(true);
            }
            finally { _roomOperationGate.Release(); }
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
            // Closing the application cancels pending room operations.
        }
        catch (Exception error) when (IsRoutineError(error))
        {
            RoomState = error is InvalidOperationException or TimeoutException
                ? error.Message : "房间操作失败，请稍后重试。";
        }
        finally
        {
            if (creating)
            {
                _roomCreationClock.Stop();
                _roomCreationElapsedSeconds = (int)_roomCreationClock.Elapsed.TotalSeconds;
                if (RoomCreationPercentage < 100) RoomCreationStep = $"未完成：{RoomState}";
                _isCreatingRoom = false;
                IsPreparing = false;
                OnPropertyChanged(nameof(RoomCreationSummary));
                if (!_disposed && RoomCreationPercentage == 100)
                {
                    _roomCreationProgressDismissal = DispatcherTimer.RunOnce(() =>
                    {
                        _roomCreationProgressDismissal = null;
                        ShowRoomCreationProgress = false;
                    }, TimeSpan.FromSeconds(3));
                }
            }
        }
    }

    private async Task BeginRoomSessionAsync()
    {
        var previous = _roomSessionCancellation;
        _roomSessionCancellation = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        if (previous != null)
        {
            await previous.CancelAsync().ConfigureAwait(true);
            previous.Dispose();
        }
        // Snapshot versions belong to one room. A newly joined room can begin
        // below the version of the room whose connection was lost.
        _lastSnapshot = null;
        _lastVersion = -1;
        _lastAppliedSyncRevision = -1;
        _pendingHostMediaKey = null;
        _startWhenReady = false;
    }

    private async Task CreateRoomAsync(IReadOnlyList<WatchPlaylistEntry>? playlist = null)
    {
        if (HasRoomSession)
        {
            RoomState = "已经在房间内；请先结束或离开当前房间。";
            return;
        }

        var input = playlist is null && !ShowRoom ? VideoInputResolver.Normalize(RoomVideoInput) : string.Empty;
        if (ShouldHostCurrentPlaylist(playlist is not null, input))
        {
            await HostCurrentPlaylistAsync().ConfigureAwait(true);
            return;
        }

        await BeginRoomSessionAsync().ConfigureAwait(true);
        SelectSection("Room");
        _hostInviteUrl = null;
        ReportRoomCreationProgress(new(5, "准备影片与房间状态"));
        if (playlist is not null) await BeginMediaChangeAsync().ConfigureAwait(true);
        if (input.Length > 0 && !string.Equals(_roomParsedInput, input, StringComparison.Ordinal))
        {
            var mediaToken = await BeginMediaChangeAsync().ConfigureAwait(true);
            await ParseInputAsync(input, mediaToken).ConfigureAwait(true);
        }
        if (input.Length > 0 && (_roomPage == null
            || !string.Equals(_roomParsedInput, input, StringComparison.Ordinal)))
        {
            Status = "请先在观影房间页面解析影片链接。";
            return;
        }

        try
        {
            var selectedPage = _roomPage;
            var resumePosition = selectedPage == null || _player == null
                ? 0
                : await _player.GetPositionAsync(_lifetime.Token).ConfigureAwait(true);
            var resumePlaying = selectedPage != null && (_player == null
                || !await _player.GetPausedAsync(_lifetime.Token).ConfigureAwait(true));
            var snapshot = await ConnectHostedRoomAsync().ConfigureAwait(true);
            ClearLocalPlaylist();
            _startWhenReady = resumePlaying;
            EnableHostInvitation(selectedPage == null && playlist is null
                ? "空房间已创建，等待房主选择影片。"
                : "房间已创建，可邀请最多 4 位好友加入。");
            if (playlist is not null)
            {
                await StartRoomPlaylistAsync(snapshot, playlist).ConfigureAwait(true);
                return;
            }
            if (selectedPage != null)
            {
                ReportRoomCreationProgress(new(95, "同步影片与播放状态"));
                await _room.SendAsync(new
                {
                    type = "select",
                    media = MediaForPage(selectedPage)
                }, _lifetime.Token).ConfigureAwait(true);
                if (resumePosition > 0)
                {
                    _resumeMediaKey = MediaKey(selectedPage);
                    _resumeAtSeconds = resumePosition;
                    await _room.SendAsync(new { type = "seek", positionSeconds = resumePosition },
                        _lifetime.Token).ConfigureAwait(true);
                }

                await StartPlaybackAsync(true, _lifetime.Token).ConfigureAwait(true);
            }
            await ApplySnapshotAsync(snapshot).ConfigureAwait(true);
            ReportRoomCreationProgress(new(100, "房间已创建，可以复制邀请"));
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
            return;
        }
        catch (Exception error) when (IsRoutineError(error))
        {
            if (!_room.Connected)
            {
                await LeaveRoomAsync().ConfigureAwait(true);
            }
            RoomState = error is InvalidOperationException
                ? error.Message
                : "创建房间失败，请检查服务地址和网络。";
        }
        finally
        {
            IsPreparing = false;
        }
    }

    private async Task<WatchRoomSnapshot> ConnectHostedRoomAsync()
    {
        ReportRoomCreationProgress(new(20, "连接云端房间服务"));
        _connectAddress = CloudRoomAddress;
        ReportRoomCreationProgress(new(35, "创建云端房间"));
        var snapshot = await _room.ConnectAsync(_connectAddress, create: true, null,
            _lifetime.Token).ConfigureAwait(true);
        ClearRoomChat();
        UpdateRoomMemberCount(snapshot);
        RoomState = "云端房间已创建，正在准备邀请…";
        ReportRoomCreationProgress(new(70, "云端房间已创建"));
        ServiceAddress = CloudRoomAddress;
        return snapshot;
    }

    private void EnableHostInvitation(string status)
    {
        _hostInviteUrl = $"{CloudRoomAddress}?room={Uri.EscapeDataString(_room.RoomCode!)}";
        InviteText = string.Empty;
        RoomState = status;
        OnPropertyChanged(nameof(CanControl));
        NotifyRoomMembershipChanged();
        OnPropertyChanged(nameof(RoomRoleText));
    }

    private async Task JoinRoomAsync()
    {
        try
        {
            if (_room.Connected)
            {
                RoomState = "已经在房间内；无需再次加入。";
                return;
            }

            await BeginRoomSessionAsync().ConfigureAwait(true);
            var (address, code) = ParseInvite(InviteText, ServiceAddress);
            ServiceAddress = Uri.TryCreate(address, UriKind.Absolute, out var parsedAddress)
                ? parsedAddress.GetLeftPart(UriPartial.Path)
                : address;
            _connectAddress = address;
            RoomState = "正在加入房间…";
            var snapshot = await _room.ConnectAsync(address, create: false, code,
                _lifetime.Token).ConfigureAwait(true);
            ClearRoomChat();
            SelectSection("Room");
            _lastVersion = -1;
            UpdateRoomMemberCount(snapshot);
            OnPropertyChanged(nameof(CanControl));
            NotifyRoomMembershipChanged();
            OnPropertyChanged(nameof(RoomRoleText));
            await ApplySnapshotAsync(snapshot).ConfigureAwait(true);
        }
        catch (Exception error) when (IsRoutineError(error))
        {
            if (!_room.Connected)
            {
                if (_roomSessionCancellation is { } session)
                    await session.CancelAsync().ConfigureAwait(true);
                ResetRoomState();
            }
            RoomState = error is InvalidOperationException
                ? error.Message : "加入失败，请检查邀请和服务连接。";
        }
    }

    private static (string Address, string Code) ParseInvite(string invite, string defaultAddress)
    {
        if (Uri.TryCreate(invite, UriKind.Absolute, out var uri))
        {
            var queryRoom = uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
                .Select(part => part.Split('=', 2))
                .FirstOrDefault(part => part.Length == 2 && string.Equals(part[0], "room", StringComparison.OrdinalIgnoreCase));
            if (queryRoom is { Length: 2 })
            {
                return (uri.GetLeftPart(UriPartial.Path) + $"?room={Uri.EscapeDataString(Uri.UnescapeDataString(queryRoom[1]))}",
                    Uri.UnescapeDataString(queryRoom[1]));
            }

            if (uri.Fragment.StartsWith("#room=", StringComparison.Ordinal))
            {
                var code = Uri.UnescapeDataString(uri.Fragment[6..]);
                return (uri.GetLeftPart(UriPartial.Path) + $"?room={Uri.EscapeDataString(code)}", code);
            }
        }

        return (string.IsNullOrWhiteSpace(defaultAddress) ? CloudRoomAddress : defaultAddress,
            invite.Trim());
    }

    private async Task CopyInviteAsync()
    {
        if (_room.IsHost && _hostInviteUrl is { } inviteUrl)
        {
            await _clipboard.SetTextAsync(inviteUrl, _lifetime.Token).ConfigureAwait(true);
            RoomState = "邀请已复制，可发给好友。";
        }
        else
        {
            RoomState = "请先创建房间，再复制邀请。";
        }
    }

    private Task LeaveRoomAsync() => LeaveRoomAsync(keepSoloPlaylist: false);

    private async Task LeaveRoomAsync(bool keepSoloPlaylist)
    {
        if (_roomSessionCancellation is { } session)
            await session.CancelAsync().ConfigureAwait(true);
        if (_room.Connected)
        {
            try
            {
                if (_room.IsHost) await _room.CloseRoomAsync(_lifetime.Token).ConfigureAwait(true);
                else await _room.SendAsync(new { type = "leave" }, _lifetime.Token).ConfigureAwait(true);
            }
            catch (Exception error) when (IsRoutineError(error))
            {
                // The local room is still released.
            }
        }

        await _room.LeaveAsync().ConfigureAwait(true);
        ResetRoomState(keepSoloPlaylist);
    }

    private void ResetRoomState(bool keepSoloPlaylist = false)
    {
        if (!_isCreatingRoom) ShowRoomCreationProgress = false;
        ClearRoomChat();
        ServiceAddress = string.Empty;
        _connectAddress = string.Empty;
        _lastSnapshot = null;
        _lastVersion = -1;
        _lastAppliedSyncRevision = -1;
        _pendingHostMediaKey = null;
        _startWhenReady = false;
        FinishPlaylistWrite(false);
        if (!keepSoloPlaylist)
        {
            _playlistLoadFailed = false;
            _endedPlaylistPlayer = null;
            ClearLocalPlaylist();
        }
        _hostInviteUrl = null;
        SyncStatus = string.Empty;
        RoomState = "未加入房间，可继续单人播放。";
        _roomMemberCount = 0;
        OnPropertyChanged(nameof(RoomParticipantText));
        OnPropertyChanged(nameof(MemberCountDisplay));
        OnPropertyChanged(nameof(CanControl));
        NotifyRoomMembershipChanged();
        OnPropertyChanged(nameof(RoomRoleText));
    }

    private bool ValidateEndRoomAuthority()
    {
        if (_room.IsHost) return true;
        RoomState = _room.Connected ? "只有房主可以结束房间，你可以选择“离开房间”。" : "尚未加入房间。";
        return false;
    }

    private async Task EndRoomAsync()
    {
        // Recheck after the operation gate in case membership changed while waiting.
        if (!ValidateEndRoomAuthority()) return;
        await LeaveRoomAsync().ConfigureAwait(true);
        RoomState = "房间已结束，可继续单人播放。";
    }

    private void OnSnapshotReceived(WatchRoomSnapshot snapshot)
    {
        var token = _roomSessionCancellation?.Token ?? _lifetime.Token;
        var connectionToken = _room.ConnectionCancellation;
        Dispatcher.UIThread.Post(() =>
        {
            if (!token.IsCancellationRequested && !connectionToken.IsCancellationRequested && !_disposed)
                _ = ApplySnapshotSafelyAsync(snapshot, token, connectionToken);
        });
    }

    private async Task ApplySnapshotSafelyAsync(WatchRoomSnapshot snapshot, CancellationToken cancellationToken,
        CancellationToken connectionToken)
    {
        try
        {
            await ApplySnapshotAsync(snapshot, cancellationToken, connectionToken).ConfigureAwait(true);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested
            || connectionToken.IsCancellationRequested)
        {
            return;
        }
        catch (Exception error) when (IsRoutineError(error))
        {
            Status = "房间同步失败，请检查本机媒体与网络。";
        }
    }

    private async Task ApplySnapshotAsync(WatchRoomSnapshot snapshot, CancellationToken? sessionToken = null,
        CancellationToken? connectionToken = null, bool retryMedia = false)
    {
        using var applying = CancellationTokenSource.CreateLinkedTokenSource(
            sessionToken ?? _roomSessionCancellation?.Token ?? _lifetime.Token,
            connectionToken ?? _room.ConnectionCancellation);
        var cancellationToken = applying.Token;
        await _snapshotGate.WaitAsync(cancellationToken).ConfigureAwait(true);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!_room.Connected) return;
            if (snapshot.Version < (_lastSnapshot?.Version ?? -1)
                || !retryMedia && snapshot.Version <= _lastVersion)
            {
                return;
            }

            var before = _lastSnapshot;
            _lastSnapshot = snapshot;
            ApplyPlaylistState(before, snapshot);
            _lastSnapshotReceivedAtUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            UpdateRoomMemberCount(snapshot);
            RoomState = DescribeRoom(snapshot, _room.Connected);
            if (_promotingSoloPlaylist)
            {
                _lastVersion = snapshot.Version;
                return;
            }
            if (snapshot.Media is not { } media)
            {
                if (!_room.IsHost && (_roomPage != null || _playerLoading || ParseCommand.IsRunning))
                    await BeginMediaChangeAsync().ConfigureAwait(true);
                if (!_room.IsHost) RoomVideoInput = string.Empty;
                _lastVersion = snapshot.Version;
                return;
            }

            if (_room.IsHost && _pendingHostMediaKey != null)
            {
                if (!SameMedia(_roomPage, media)) return;
                _pendingHostMediaKey = null;
            }

            if (_playlistLoadFailed && !retryMedia && IsQueueSelection(media, snapshot))
            {
                _lastVersion = snapshot.Version;
                return;
            }

            if (!await EnsureSnapshotPlayerAsync(media, snapshot, cancellationToken).ConfigureAwait(true))
            {
                UpdatePlaylistLoadResult(false);
                return;
            }
            UpdatePlaylistLoadResult(true);

            cancellationToken.ThrowIfCancellationRequested();
            _lastVersion = snapshot.Version;
            await CorrectPlaybackAsync(snapshot, cancellationToken, forceSync: retryMedia).ConfigureAwait(true);
        }
        finally
        {
            _snapshotGate.Release();
        }
    }

    private static string DescribeRoom(WatchRoomSnapshot snapshot, bool connected)
    {
        if (!connected) return "重连中";
        if (snapshot.Host?.Online != true) return "房主离线，等待重连";
        if (snapshot.Media is null) return "等待房主选择影片";
        if (!snapshot.Guests.Any(guest => guest.Online))
        {
            return snapshot.Playing ? "房间内仅你一人，正在播放" : "房间内仅你一人";
        }
        if (snapshot.WaitingForReady) return "等待房主缓冲就绪";
        if (snapshot.Host.Buffering) return "房主正在缓冲，等待恢复";
        if (snapshot.Guests.Any(guest => guest.Online && (!guest.Ready || guest.Buffering)))
            return snapshot.Playing ? "房主播放中，部分访客正在准备或缓冲" : "部分访客正在准备或缓冲";
        return "成员在线，已同步";
    }

    private async Task<bool> EnsureSnapshotPlayerAsync(WatchRoomMedia media, WatchRoomSnapshot snapshot,
        CancellationToken cancellationToken)
    {
        if (!SameMedia(_roomPage, media))
        {
            await BeginMediaChangeAsync().ConfigureAwait(true);
            if (!_room.IsHost) RoomVideoInput = MediaUrl(media);
            await ParseInputAsync(MediaUrl(media), cancellationToken, media.Cid).ConfigureAwait(true);
            cancellationToken.ThrowIfCancellationRequested();
            if (!SameMedia(_roomPage, media))
            {
                RoomState = "房间影片加载失败，可点击同步按钮重试。";
                return false;
            }
        }

        // Do not consume a room selection merely because a solo preparation was
        // already running. Await it, then reconcile this accepted snapshot.
        await _playerPreparation.WaitAsync(cancellationToken).ConfigureAwait(true);

        if (_player == null || !PlayerReady)
        {
            var initialPosition = IsQueueSelection(media, snapshot) ? snapshot.PositionSeconds : (double?)null;
            await StartPlaybackAsync(true, cancellationToken, initialPosition).ConfigureAwait(true);
        }
        else if (snapshot.FindMember(_room.MemberId)?.Ready != true)
        {
            await SendReadinessAsync("ready", true, PlaylistMediaRevision(_roomPage), cancellationToken)
                .ConfigureAwait(true);
        }
        return PlayerReady && _player != null;
    }

    private async Task CorrectPlaybackAsync(WatchRoomSnapshot snapshot, CancellationToken cancellationToken,
        bool forceSync = false)
    {
        var player = _roomPlayer;
        if (_promotingSoloPlaylist || player == null || _playerLoading || !SameMedia(_roomPage, snapshot.Media))
        {
            return;
        }

        var expected = snapshot.PositionSeconds;
        if (snapshot.Playing && !snapshot.WaitingForReady)
        {
            var localNow = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var elapsedMilliseconds = _room.HasClockEstimate
                ? localNow + _room.ClockOffsetMilliseconds - snapshot.ServerTimeUnixMs
                : localNow - _lastSnapshotReceivedAtUnixMs;
            expected += Math.Max(0, elapsedMilliseconds) / 1000.0 * snapshot.Rate;
        }

        var actual = await player.GetPositionAsync(cancellationToken).ConfigureAwait(true);
        cancellationToken.ThrowIfCancellationRequested();
        var drift = expected - actual;
        SyncStatus = $"影片时间差 {Math.Abs(drift):0.00} 秒 · 往返延迟 {_room.RoundTripMilliseconds:0} 毫秒";
        var currentRate = await player.GetSpeedAsync(cancellationToken).ConfigureAwait(true);
        var localMember = snapshot.FindMember(_room.MemberId);
        var localAvailable = _room.IsHost || (localMember is { Ready: true, Buffering: false } && !_lastBuffering);
        if (!localAvailable) _guestNeedsAlignment = true;
        var correction = CreatePlaybackCorrection(_room.IsHost, snapshot, drift, currentRate,
            forceSync || snapshot.SyncRevision > _lastAppliedSyncRevision || _guestNeedsAlignment,
            localAvailable, ShowRoom);
        if (correction.Seek)
        {
            await player.SeekAsync(expected, cancellationToken).ConfigureAwait(true);
        }

        if (correction.SetRate)
        {
            await player.SetSpeedAsync(correction.TargetRate, cancellationToken).ConfigureAwait(true);
        }

        if (await player.GetPausedAsync(cancellationToken).ConfigureAwait(true) != correction.ShouldPause)
        {
            await player.SetPausedAsync(correction.ShouldPause, cancellationToken).ConfigureAwait(true);
        }
        _lastAppliedSyncRevision = snapshot.SyncRevision;
        if (localAvailable) _guestNeedsAlignment = false;
    }

    internal static PlaybackCorrection CreatePlaybackCorrection(
        bool isHost,
        WatchRoomSnapshot snapshot,
        double drift,
        double currentRate,
        bool forceSync = false,
        bool localAvailable = true,
        bool roomVisible = true)
    {
        var shouldPause = !snapshot.Playing || snapshot.WaitingForReady
            || snapshot.Host?.Online != true || !localAvailable || !roomVisible;
        var targetRate = snapshot.Rate;
        if (!isHost && !forceSync && !shouldPause && Math.Abs(drift) is > 0.45 and <= 1.5)
        {
            // A small rate adjustment avoids repeatedly jumping a few frames for guests.
            targetRate = Math.Clamp(snapshot.Rate + drift * 0.08,
                snapshot.Rate * 0.96, snapshot.Rate * 1.04);
        }

        return new PlaybackCorrection(
            Seek: !isHost && localAvailable && (forceSync || Math.Abs(drift) > 1.5),
            SetRate: !isHost && (forceSync || Math.Abs(currentRate - targetRate) > 0.015),
            TargetRate: targetRate,
            ShouldPause: shouldPause);
    }

    internal readonly record struct PlaybackCorrection(bool Seek, bool SetRate, double TargetRate,
        bool ShouldPause);

    internal static bool UsesAutomaticRoomAddress(string? address, string? tunnelAddress)
        => string.IsNullOrWhiteSpace(address)
           || address == "ws://127.0.0.1:5077/ws"
           || address == tunnelAddress;

    private void OnRoomDisconnected()
    {
        var token = _roomSessionCancellation?.Token ?? _lifetime.Token;
        var connectionToken = _room.ConnectionCancellation;
        Dispatcher.UIThread.Post(() =>
        {
            if (token.IsCancellationRequested || connectionToken.IsCancellationRequested
                || _disposed || _room.Connected || _promotingSoloPlaylist) return;
            _pendingHostMediaKey = null;
            FinishPlaylistWrite(false);
            _endedPlaylistPlayer = null;
            _roomMemberCount = 0;
            OnPropertyChanged(nameof(RoomParticipantText));
            OnPropertyChanged(nameof(MemberCountDisplay));
            NotifyRoomMembershipChanged();
            OnPropertyChanged(nameof(CanControl));
            _ = ReconnectSafelyAsync();
        });
    }

    private void OnRoomClosed()
    {
        var token = _roomSessionCancellation?.Token ?? _lifetime.Token;
        var connectionToken = _room.ConnectionCancellation;
        Dispatcher.UIThread.Post(() =>
        {
            if (token.IsCancellationRequested || connectionToken.IsCancellationRequested || _disposed) return;
            _ = RunRoomOperationAsync(async () =>
            {
                if (token.IsCancellationRequested || connectionToken.IsCancellationRequested) return;
                await LeaveRoomAsync().ConfigureAwait(true);
                RoomState = "房间已结束，可继续单人播放。";
            });
        });
    }

    private void UpdateRoomMemberCount(WatchRoomSnapshot snapshot)
    {
        var count = snapshot.MemberCount > 0
            ? snapshot.MemberCount
            : (snapshot.Host?.Online == true ? 1 : 0)
              + snapshot.Guests.Count(guest => guest.Online);
        if (_roomMemberCount != count)
        {
            _roomMemberCount = count;
            OnPropertyChanged(nameof(RoomParticipantText));
            OnPropertyChanged(nameof(MemberCountDisplay));
        }
    }

    private async Task ReconnectSafelyAsync()
    {
        var code = _room.RoomCode;
        if (code == null || _lifetime.IsCancellationRequested || _roomReconnectCancellation != null)
        {
            return;
        }

        using var reconnect = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token,
            _roomSessionCancellation?.Token ?? _lifetime.Token);
        _roomReconnectCancellation = reconnect;
        try
        {
            await _roomOperationGate.WaitAsync(reconnect.Token).ConfigureAwait(true);
            try
            {
                if (_room.Connected) return;
                RoomState = "房间断线，正在重连…";
                if (_roomPlayer != null)
                {
                    await _roomPlayer.SetPausedAsync(true, reconnect.Token).ConfigureAwait(true);
                }

                for (var attempt = 1; attempt <= 3; attempt++)
                {
                    try
                    {
                        await Task.Delay(TimeSpan.FromSeconds(attempt), reconnect.Token).ConfigureAwait(true);
                        var snapshot = await _room.ConnectAsync(_connectAddress, create: false, code,
                            reconnect.Token)
                            .ConfigureAwait(true);
                        _lastVersion = -1;
                        NotifyRoomMembershipChanged();
                        OnPropertyChanged(nameof(RoomRoleText));
                        OnPropertyChanged(nameof(CanControl));
                        await ApplySnapshotAsync(snapshot, reconnect.Token).ConfigureAwait(true);
                        return;
                    }
                    catch (Exception error) when (IsRoutineError(error))
                    {
                        continue;
                    }
                }

                RoomState = "重连失败；可重新粘贴邀请加入。";
            }
            finally { _roomOperationGate.Release(); }
        }
        catch (OperationCanceledException) when (reconnect.IsCancellationRequested)
        {
            return;
        }
        catch (Exception error) when (IsRoutineError(error))
        {
            RoomState = "重连失败；请检查网络后重新加入。";
        }
        finally { _roomReconnectCancellation = null; }
    }

    private async Task MonitorPlaybackAsync(CancellationToken cancellationToken)
    {
        try
        {
            var ticks = 0;
            while (!cancellationToken.IsCancellationRequested)
            {
                await Task.Delay(1000, cancellationToken).ConfigureAwait(true);
                if (_isCreatingRoom)
                {
                    _roomCreationElapsedSeconds = (int)_roomCreationClock.Elapsed.TotalSeconds;
                    OnPropertyChanged(nameof(RoomCreationSummary));
                }
                var player = _player;
                if (player == null || _playerLoading || _promotingSoloPlaylist)
                {
                    continue;
                }

                if (player.HasExited)
                {
                    if (DurationSeconds > 1 && _lastPosition >= DurationSeconds - 3)
                    {
                        Status = "播放完成。";
                        StopPlayback();
                    }
                    else
                    {
                        await RecoverPlaybackAsync(cancellationToken).ConfigureAwait(true);
                    }

                    continue;
                }

                var mediaToken = _mediaCancellation.Token;
                try
                {
                    await player.MaintainSurfaceAsync(cancellationToken).ConfigureAwait(true);
                    if (await HandlePlaylistEndAsync(player, mediaToken).ConfigureAwait(true))
                    {
                        if (++ticks % 30 == 0 && _room.Connected)
                            await _room.PingAsync(cancellationToken).ConfigureAwait(true);
                        continue;
                    }
                    NotePlaylistPlaybackResumed(player);
                    if (await RefreshPlayerSelectionAsync(player, cancellationToken)
                        .ConfigureAwait(true))
                    {
                        continue;
                    }
                    _lastPosition = await player.GetPositionAsync(cancellationToken).ConfigureAwait(true);
                    var duration = await player.GetDurationAsync(cancellationToken).ConfigureAwait(true);
                    if (duration > 1)
                    {
                        DurationSeconds = duration;
                    }
                    PositionText = TimeSpan.FromSeconds(_lastPosition).ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture);
                    if (!_seekDragging)
                    {
                        SeekPositionSeconds = Math.Clamp(_lastPosition, 0, DurationSeconds);
                    }
                    var buffering = await player.GetBufferingAsync(cancellationToken).ConfigureAwait(true);
                    if (buffering != _lastBuffering)
                    {
                        _lastBuffering = buffering;
                        if (buffering) _guestNeedsAlignment = true;
                        Status = buffering ? "播放器正在缓冲音视频…" : "音视频缓冲完成。";
                        if (_room.Connected)
                        {
                            await SendReadinessAsync("buffering", buffering, PlaylistMediaRevision(_roomPage), cancellationToken)
                                .ConfigureAwait(true);
                        }
                    }

                    if (_lastSnapshot != null && _room.Connected)
                    {
                        await CorrectLatestPlaybackAsync(cancellationToken).ConfigureAwait(true);
                    }

                    if (++ticks % 30 == 0 && _room.Connected)
                    {
                        await _room.PingAsync(cancellationToken).ConfigureAwait(true);
                    }
                }
                catch (OperationCanceledException) when (mediaToken.IsCancellationRequested
                    && !cancellationToken.IsCancellationRequested)
                {
                    // A new selection owns status; its cancellation is not a network failure.
                }
                catch (Exception error) when (IsRoutineError(error))
                {
                    Status = "媒体连接不稳定，正在检查播放状态。";
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return;
        }
        catch (Exception error) when (IsRoutineError(error))
        {
            Status = "播放器状态监控已停止，请重新打开观影模式。";
        }
    }

    private async Task CorrectLatestPlaybackAsync(CancellationToken cancellationToken, bool forceSync = false)
    {
        using var correction = CancellationTokenSource.CreateLinkedTokenSource(
            _roomSessionCancellation?.Token ?? cancellationToken, _room.ConnectionCancellation);
        var roomToken = correction.Token;
        try
        {
            await _snapshotGate.WaitAsync(roomToken).ConfigureAwait(true);
            try
            {
                if (_lastSnapshot is { } snapshot && _room.Connected
                    && (_pendingHostMediaKey == null || SameMedia(_roomPage, snapshot.Media)))
                {
                    await CorrectPlaybackAsync(snapshot, roomToken, forceSync).ConfigureAwait(true);
                }
            }
            finally { _snapshotGate.Release(); }
        }
        catch (OperationCanceledException) when (roomToken.IsCancellationRequested
            && !cancellationToken.IsCancellationRequested)
        {
            // Ending a room cancels correction without stopping the single-player monitor.
        }
    }

    private async Task RecoverPlaybackAsync(CancellationToken cancellationToken)
    {
        _playerPreparation = RecoverPlayerAsync(cancellationToken);
        await _playerPreparation.ConfigureAwait(true);
        if (_lastSnapshot != null && _room.Connected && _player != null)
            await CorrectLatestPlaybackAsync(cancellationToken).ConfigureAwait(true);
    }

    private async Task RecoverPlayerAsync(CancellationToken cancellationToken)
    {
        using var recovery = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken,
            _mediaCancellation.Token);
        cancellationToken = recovery.Token;
        var page = _roomPage;
        var browser = _roomBrowser;
        if (page == null)
        {
            StopPlayback();
            return;
        }

        try
        {
            if (_recoveries >= 2)
            {
                if (_room.Connected)
                    await SendReadinessAsync("ready", false, PlaylistMediaRevision(page), cancellationToken)
                        .ConfigureAwait(true);
                Status = "播放已结束，或网页播放器恢复失败。可重新播放。";
                StopPlayback();
                UpdatePlaylistLoadResult(false);
                return;
            }
            _recoveries++;
            Status = "网页播放器连接中断，正在重新打开并恢复进度…";
            _playerLoading = true;
            if (_room.Connected)
            {
                if (_room.IsHost)
                {
                    _startWhenReady = _lastSnapshot?.Playing == true
                        || HostPlaybackIntent(_startWhenReady, false, _lastSnapshot);
                }
                await SendReadinessAsync("ready", false, PlaylistMediaRevision(page), cancellationToken)
                    .ConfigureAwait(true);
            }
            if (browser == null)
            {
                throw new InvalidOperationException("网页播放器不可用。");
            }
            StopPlayback();
            var player = await BilibiliWebPlaybackSession.StartAsync(browser, page,
                startPaused: true, cancellationToken).ConfigureAwait(true);
            _roomPlayer = player;
            await player.SetPlaylistAutoplayOwnerAsync(UsesPlaylistAutoplay, cancellationToken).ConfigureAwait(true);
            if (!ShowRoom)
                await player.SetLocalPlaybackSuppressedAsync(true, cancellationToken).ConfigureAwait(true);
            if (!_room.Connected || _room.IsHost)
            {
                await player.SeekAsync(_lastPosition, cancellationToken).ConfigureAwait(true);
            }
            await AnnouncePlayerReadyAsync(player, cancellationToken).ConfigureAwait(true);
            await player.SetLocalPlaybackSuppressedAsync(!ShowRoom, cancellationToken)
                .ConfigureAwait(true);
            _playerLoading = false;
            if (!_room.Connected && ShowRoom)
            {
                await player.SetPausedAsync(false, cancellationToken).ConfigureAwait(true);
            }

            PlayerReady = true;
            PlayerOpacity = 1;
            Status = "已恢复播放。";
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // A superseding selection must not restore this media's resume state.
        }
        catch (Exception error) when (IsRoutineError(error))
        {
            _resumeMediaKey = MediaKey(page);
            _resumeAtSeconds = _lastPosition;
            Status = "网页播放器恢复失败；若登录已过期，请重新扫码后继续。";
            UpdatePlaylistLoadResult(false);
        }
        finally
        {
            _playerLoading = false;
        }
    }

    private void StopPlayback()
    {
        _chatPanelOpen = false;
        PlayerReady = false;
        PlayerOpacity = 0;
        _roomPlayer?.Dispose();
        _roomPlayer = null;
        _lastBuffering = false;
        _guestNeedsAlignment = true;
        _lastAppliedSyncRevision = -1;
    }

    private static bool IsRoutineError(Exception error)
    {
        return error is InvalidOperationException or ArgumentException or FormatException or TimeoutException
            or NotSupportedException or OperationCanceledException
            or System.IO.IOException or UnauthorizedAccessException
            or System.Security.Cryptography.CryptographicException
            or System.Net.Http.HttpRequestException
            or WebSocketException or System.ComponentModel.Win32Exception
            or Newtonsoft.Json.JsonException or System.Text.Json.JsonException
            or System.Runtime.InteropServices.COMException or ObjectDisposedException;
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _roomCreationProgressDismissal?.Dispose();
        _roomCreationProgressDismissal = null;
        try
        {
            await _lifetime.CancelAsync().ConfigureAwait(true);
            await _mediaCancellation.CancelAsync().ConfigureAwait(true);
            await _playerPreparation.ConfigureAwait(true);
            await _monitorTask.ConfigureAwait(true);
            if (_loginCancellation != null)
            {
                await _loginCancellation.CancelAsync().ConfigureAwait(true);
            }
        }
        finally
        {
            await _roomOperationGate.WaitAsync().ConfigureAwait(true);
            _roomReconnectCancellation?.Dispose();
            _roomReconnectCancellation = null;
            _loginCancellation?.Dispose();
            _room.SnapshotReceived -= OnSnapshotReceived;
            _room.ChatReceived -= OnRoomChatReceived;
            _room.HostActionReceived -= OnRoomHostActionReceived;
            _room.Disconnected -= OnRoomDisconnected;
            _room.Closed -= OnRoomClosed;
            _room.PlaylistRejected -= OnPlaylistRejected;
            try
            {
                await _room.DisposeAsync().ConfigureAwait(true);
            }
            finally
            {
                if (_roomBrowser != null)
                {
                    _roomBrowser.WebMessageReceived -= OnWebMessageReceived;
                }
                StopPlayback();
                LoginQrCode?.Dispose();
                LoginQrCode = null;
                _loginQrUri = null;
                _snapshotGate.Dispose();
                _roomSessionCancellation?.Dispose();
                _roomSessionCancellation = null;
                _roomOperationGate.Dispose();
                _lifetime.Dispose();
                _mediaCancellation.Dispose();
            }
        }
    }
}
