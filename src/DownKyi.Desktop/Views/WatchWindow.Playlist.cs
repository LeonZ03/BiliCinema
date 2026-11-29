using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Avalonia.Input;
using DownKyi.Services.Watch;

namespace DownKyi.Views;

internal sealed partial class WatchWindow
{
    private bool TryDismissDockedPlaylist(KeyEventArgs args)
    {
        if (args.Key != Key.Escape || _isFullscreen) return false;
        if (_viewModel.ShowRoom && _viewModel.DockedPlaylistOpen)
            _viewModel.ToggleDockedPlaylistCommand.Execute(null);
        else if (_viewModel.ShowHome && _viewModel.HomePlaylistOpen)
            _viewModel.ToggleHomePlaylistCommand.Execute(null);
        else return false;
        args.Handled = true;
        return true;
    }

    private async Task RefreshPlaylistOverlayAsync(bool missing)
    {
        if (_windowClosing || !_viewModel.ShowRoom || !_viewModel.PlayerReady) return;
        var fullscreen = _isFullscreen;
        var revision = _viewModel.PlaylistOverlayRevision;
        if (!fullscreen)
        {
            if (!_lastPlaylistFullscreen) return;
            if (await TryInvokePlaylistScriptAsync("window.__biliCinemaPlaylistUi?.hide()").ConfigureAwait(true))
                _lastPlaylistFullscreen = false;
            return;
        }
        if (!missing && _lastPlaylistFullscreen && _lastPlaylistRevision == revision) return;
        if (await TryInvokePlaylistScriptAsync(
                RoomPlaylistOverlayScript.Build(_viewModel.GetPlaylistOverlayState())).ConfigureAwait(true))
        {
            _lastPlaylistFullscreen = true;
            _lastPlaylistRevision = revision;
        }
    }

    private async Task<bool> TryInvokePlaylistScriptAsync(string script)
    {
        try
        {
            await CurrentBrowser.InvokeScript(script).ConfigureAwait(true);
            return true;
        }
        catch (Exception error) when (error is InvalidOperationException or ObjectDisposedException or COMException)
        {
            // The following fullscreen check reapplies the overlay after WebView navigation.
            return false;
        }
    }
}
