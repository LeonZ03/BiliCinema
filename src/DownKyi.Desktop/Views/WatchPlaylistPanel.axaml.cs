using System;
using System.Windows.Input;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using DownKyi.ViewModels;

namespace DownKyi.Views;

internal sealed partial class WatchPlaylistPanel : UserControl
{
    public WatchPlaylistPanel() => InitializeComponent();

    private void OnClearLinkClick(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WatchWindowViewModel viewModel) return;
        viewModel.PlaylistInput = string.Empty;
        PlaylistLink.Focus();
    }

    private async void OnPasteLinkClick(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WatchWindowViewModel viewModel
            || TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard) return;
        try
        {
            if (await clipboard.TryGetTextAsync().ConfigureAwait(true) is { } text)
                viewModel.PlaylistInput = text.Trim();
            PlaylistLink.Focus();
        }
        catch (Exception error) when (error is InvalidOperationException or NotSupportedException
            or System.Runtime.InteropServices.COMException)
        {
            viewModel.ReportPlaylistNotice("无法读取剪贴板，请手动粘贴。");
        }
    }

    private void OnItemOptionsClick(object? sender, RoutedEventArgs args)
    {
        if (sender is not Button { DataContext: WatchPlaylistRow row } button
            || DataContext is not WatchWindowViewModel viewModel || !row.CanEdit) return;
        var menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedRight };
        if (row.CanPlay) menu.Items.Add(MenuItem("立即播放", viewModel.PlayPlaylistItemCommand, row));
        menu.Items.Add(MenuItem("上移", viewModel.MovePlaylistItemUpCommand, row, row.CanMoveUp));
        menu.Items.Add(MenuItem("下移", viewModel.MovePlaylistItemDownCommand, row, row.CanMoveDown));
        menu.Items.Add(MenuItem("移出片单", viewModel.RemovePlaylistItemCommand, row));
        menu.ShowAt(button);
    }

    private static MenuItem MenuItem(string label, ICommand command, WatchPlaylistRow row, bool enabled = true)
        => new() { Header = label, Command = command, CommandParameter = row, IsEnabled = enabled };
}
