using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using DownKyi.Application.Media;
using DownKyi.Core.BiliApi.BiliUtils;
using DownKyi.Presentation;
using DownKyi.Services.Video;
using DownKyi.Services.Watch;

namespace DownKyi.ViewModels;

internal sealed partial class WatchWindowViewModel
{
    private IReadOnlyList<WatchPlaylistEntry> _draftPlaylist = [];
    private IReadOnlyList<WatchPlaylistEntry> _soloPlaylist = [];
    private WatchPlaylistEntry? _soloCurrent;
    private bool _soloAutoplay = true;
    private bool _soloPlaylistUsed;
    private bool _soloFinished;
    private bool _promotingSoloPlaylist;
    private string? _inputOnLeavingPlayer;
    private bool _playlistLoadFailed;
    private BilibiliWebPlaybackSession? _endedPlaylistPlayer;
    private PendingPlaylistWrite? _playlistWrite;

    private bool _homePlaylistOpen;
    public bool HomePlaylistOpen
    {
        get => _homePlaylistOpen;
        private set => SetProperty(ref _homePlaylistOpen, value);
    }

    private bool _dockedPlaylistOpen;
    public bool DockedPlaylistOpen
    {
        get => _dockedPlaylistOpen;
        private set => SetProperty(ref _dockedPlaylistOpen, value);
    }

    private bool _playlistAdding;
    public bool PlaylistAdding
    {
        get => _playlistAdding;
        private set => SetProperty(ref _playlistAdding, value);
    }

    private string _playlistInput = string.Empty;
    public string PlaylistInput
    {
        get => _playlistInput;
        set
        {
            if (!SetProperty(ref _playlistInput, value)) return;
            SetPlaylistChoices([]);
            PlaylistNotice = string.Empty;
        }
    }

    private string _playlistNotice = string.Empty;
    public string PlaylistNotice
    {
        get => _playlistNotice;
        private set
        {
            if (SetProperty(ref _playlistNotice, value)) InvalidatePlaylistOverlay();
        }
    }

    private IReadOnlyList<WatchPlaylistEntry> _playlistChoices = [];
    private IReadOnlyList<WatchPlaylistEntry> _homePreviewChoices = [];
    public IReadOnlyList<WatchPlaylistEntry> PlaylistChoices => _playlistChoices;
    public bool ShowPlaylistChoices => _playlistChoices.Count > 1;
    private WatchPlaylistEntry? _playlistPreview;
    public WatchPlaylistEntry? PlaylistPreview
    {
        get => _playlistPreview;
        set
        {
            if (!SetProperty(ref _playlistPreview, value)) return;
            OnPropertyChanged(nameof(HasPlaylistPreview));
            InvalidatePlaylistOverlay();
        }
    }

    public bool HasPlaylistPreview => PlaylistPreview is not null;
    public string HomePlaylistTitle => _draftPlaylist.Count == 0 ? "片单" : $"片单 {_draftPlaylist.Count}";
    private bool HasRoomSession => _room.RoomCode is not null;
    private bool HasActiveSoloPlaylist => _soloPlaylistUsed && (_roomPage is not null || _soloCurrent is not null);
    private bool ShouldHostCurrentPlaylist(bool usingDraft, string input) => HasActiveSoloPlaylist
        && (usingDraft || input.Length == 0 || string.Equals(input, _inputOnLeavingPlayer, StringComparison.Ordinal)
            || string.Equals(input, _roomParsedInput, StringComparison.Ordinal));
    private bool UseRoomPlaylist => HasRoomSession && !_promotingSoloPlaylist;
    private bool CanEditRoomPlaylist => _room.Connected && _room.IsHost && _lastSnapshot?.Playlist is not null;
    public bool CanEditPlaylist => ShowHome || !HasRoomSession || CanEditRoomPlaylist;
    public bool PlaylistWritable => CanEditPlaylist && _playlistWrite is null && !_promotingSoloPlaylist;
    public bool CanStartDraftPlaylist => _draftPlaylist.Count > 0 && !HasRoomSession;
    public bool CanCreatePlaylistRoom => !HasRoomSession && (HasActiveSoloPlaylist || _draftPlaylist.Count > 0);
    public string CreatePlaylistRoomLabel => HasActiveSoloPlaylist ? "用当前片单建房" : "用片单建房";
    public bool ShowRoomPlaylistControls => !ShowHome;
    public bool CanRecoverPlaylist => ShowRoomPlaylistControls && PlaylistWritable && _playlistLoadFailed;
    public bool CanSkipPlaylistItem => CanRecoverPlaylist && ActivePlaylist.Count > 0;
    public bool PlaylistAutoplay => UseRoomPlaylist ? _lastSnapshot?.Playlist?.Autoplay ?? true : _soloAutoplay;
    public string PlaylistRoleHint => !_room.Connected ? "房间正在重连"
        : _lastSnapshot?.Playlist is null ? "当前房间服务暂不支持片单"
        : "由房主管理";
    private IReadOnlyList<WatchPlaylistEntry> ActivePlaylist => UseRoomPlaylist
        ? _lastSnapshot?.Playlist?.Items ?? [] : _soloPlaylist;
    private IReadOnlyList<WatchPlaylistEntry> VisiblePlaylist => ShowHome ? _draftPlaylist : ActivePlaylist;
    private bool PlaylistFinished => UseRoomPlaylist ? _lastSnapshot?.Playlist?.Finished == true : _soloFinished;
    public string PlaylistEmptyText => !ShowHome && PlaylistFinished ? "片单已播完" : "还没有待播视频";
    private bool UsesPlaylistAutoplay => UseRoomPlaylist
        ? _lastSnapshot?.Playlist is { Revision: > 0 } : _soloPlaylistUsed;
    public WatchPlaylistEntry? PlaylistCurrent => ShowHome ? null
        : UseRoomPlaylist ? _lastSnapshot?.Playlist?.Current ??
            (SameMedia(_roomPage, _lastSnapshot?.Media) ? CurrentPlayerEntry() : null)
        : _soloCurrent ?? CurrentPlayerEntry();
    public bool HasPlaylistCurrent => PlaylistCurrent is not null;
    public string PlaylistCurrentState => _playlistLoadFailed ? "加载失败"
        : PlaylistFinished ? "已播完"
        : UseRoomPlaylist ? _lastSnapshot?.Playing == true ? "播放中" : "当前影片"
        : "当前影片";
    public string PlaylistGroupTitle => ShowHome ? "播放顺序" : "接下来";
    public string PlaylistCountText => $"{VisiblePlaylist.Count} 部";
    public bool PlaylistEmpty => VisiblePlaylist.Count == 0;

    public IReadOnlyList<WatchPlaylistRow> PlaylistRows { get; private set; } = [];
    public int PlaylistOverlayRevision { get; private set; }

    private void RestorePlaylistDraft()
    {
        var saved = _settingsStore.Current.WatchPlaylistDraft;
        if (saved.IsDefaultOrEmpty) return;
        var items = new List<WatchPlaylistEntry>(WatchPlaylistEntry.Capacity);
        foreach (var item in saved)
        {
            if (item is null || WatchPlaylistEntry.FromDraft(item) is not { } entry
                || items.Any(candidate => WatchPlaylistEntry.SameIdentity(candidate.Media, entry.Media))) continue;
            items.Add(entry);
            if (items.Count == WatchPlaylistEntry.Capacity) break;
        }
        _draftPlaylist = items;
        RefreshPlaylist();
    }

    private void SavePlaylistDraft(IReadOnlyList<WatchPlaylistEntry> entries)
    {
        _draftPlaylist = entries;
        _settingsStore.Update(settings => settings with
        {
            WatchPlaylistDraft = entries.Select(entry => entry.ToDraft()).ToImmutableArray()
        });
        RefreshPlaylist();
    }

    private void RefreshPlaylist()
    {
        var entries = VisiblePlaylist;
        PlaylistRows = entries.Select((entry, index) => new WatchPlaylistRow(entry, index,
            !ShowHome && index == 0 ? "下一条" : string.Empty, PlaylistWritable, !ShowHome,
            index + 1 < entries.Count)).ToArray();
        OnPropertyChanged(nameof(PlaylistRows));
        OnPropertyChanged(nameof(HomePlaylistTitle));
        OnPropertyChanged(nameof(CanEditPlaylist));
        OnPropertyChanged(nameof(PlaylistWritable));
        OnPropertyChanged(nameof(PlaylistRoleHint));
        OnPropertyChanged(nameof(CanStartDraftPlaylist));
        OnPropertyChanged(nameof(CanCreatePlaylistRoom));
        OnPropertyChanged(nameof(CreatePlaylistRoomLabel));
        OnPropertyChanged(nameof(ShowRoomPlaylistControls));
        OnPropertyChanged(nameof(PlaylistAutoplay));
        OnPropertyChanged(nameof(CanRecoverPlaylist));
        OnPropertyChanged(nameof(CanSkipPlaylistItem));
        OnPropertyChanged(nameof(PlaylistCurrent));
        OnPropertyChanged(nameof(PlaylistCurrentState));
        OnPropertyChanged(nameof(HasPlaylistCurrent));
        OnPropertyChanged(nameof(PlaylistGroupTitle));
        OnPropertyChanged(nameof(PlaylistCountText));
        OnPropertyChanged(nameof(PlaylistEmpty));
        OnPropertyChanged(nameof(PlaylistEmptyText));
        InvalidatePlaylistOverlay();
    }

    private void InvalidatePlaylistOverlay() => PlaylistOverlayRevision++;

    internal void ReportPlaylistNotice(string notice) => PlaylistNotice = notice;

    private void ClosePlaylistForm()
    {
        PlaylistAdding = false;
        PlaylistInput = string.Empty;
        SetPlaylistChoices([]);
        PlaylistNotice = string.Empty;
        InvalidatePlaylistOverlay();
    }

    [RelayCommand]
    private void ToggleHomePlaylist()
    {
        HomePlaylistOpen = !HomePlaylistOpen;
        if (!HomePlaylistOpen) ClosePlaylistForm();
    }

    [RelayCommand]
    private void ToggleDockedPlaylist()
    {
        DockedPlaylistOpen = !DockedPlaylistOpen;
        if (DockedPlaylistOpen) DockedChatOpen = false;
        else ClosePlaylistForm();
    }

    private void ToggleDockedChat()
    {
        if (DockedPlaylistOpen) ToggleDockedPlaylist();
        DockedChatOpen = !DockedChatOpen;
    }

    [RelayCommand]
    private void StartPlaylistAdd()
    {
        if (!PlaylistWritable) return;
        ClosePlaylistForm();
        PlaylistAdding = true;
        InvalidatePlaylistOverlay();
    }

    [RelayCommand]
    private void CancelPlaylistAdd() => ClosePlaylistForm();

    private void SetPlaylistChoices(IReadOnlyList<WatchPlaylistEntry> items)
    {
        _playlistChoices = items;
        PlaylistPreview = items.Count == 1 ? items[0] : null;
        OnPropertyChanged(nameof(PlaylistChoices));
        OnPropertyChanged(nameof(ShowPlaylistChoices));
        InvalidatePlaylistOverlay();
    }

    internal static IReadOnlyList<WatchPlaylistEntry> PlaylistChoicesFor(
        VideoDetailParseResult detail, string input)
    {
        var pages = detail.VideoSections.SelectMany(section => section.VideoPages).Where(IsPlayablePage).ToArray();
        if (ParseEntrance.GetBangumiEpisodeId(input) > 0
            || Uri.TryCreate(input, UriKind.Absolute, out var uri) && ParsePageNumber(uri.Query) > 0)
        {
            pages = SelectPage(pages, input, 0) is { } specific ? [specific] : [];
        }
        return pages.Select(page => PlaylistEntryFor(page, detail.VideoInfoView?.Title, detail.VideoInfoView?.CoverUrl))
            .OfType<WatchPlaylistEntry>().ToArray();
    }

    private static WatchPlaylistEntry? PlaylistEntryFor(VideoPage page, string? title, string? cover)
    {
        var name = string.IsNullOrWhiteSpace(title) ? page.Name
            : string.IsNullOrWhiteSpace(page.Name) || page.Name == title ? title : $"{title} · {page.Name}";
        return WatchPlaylistEntry.Create(MediaIdentityForPage(page), name, page.MetadataDurationSeconds,
            string.IsNullOrWhiteSpace(page.FirstFrame) ? cover : page.FirstFrame);
    }

    private WatchPlaylistEntry? CurrentPlayerEntry() => _roomPage is { } page
        ? PlaylistEntryFor(page, _roomVideoTitle, FilmCover) : null;

    [RelayCommand]
    private async Task ParsePlaylistInputAsync()
    {
        if (!PlaylistWritable || !PlaylistAdding) return;
        var normalized = VideoInputResolver.Normalize(PlaylistInput);
        if (!IsLoggedIn || normalized.Length == 0)
        {
            PlaylistNotice = IsLoggedIn ? "请粘贴 B 站链接、分享文字或 BV 号。" : "请先扫码登录。";
            return;
        }

        var context = (ShowHome, _room.RoomCode, _sectionRevision);
        PlaylistNotice = "正在解析影片…";
        try
        {
            var detail = await _parser.LoadDetailAsync(normalized, refresh: true, _lifetime.Token).ConfigureAwait(true);
            if (context != (ShowHome, _room.RoomCode, _sectionRevision) || !PlaylistAdding
                || !string.Equals(normalized, VideoInputResolver.Normalize(PlaylistInput), StringComparison.Ordinal)) return;
            var items = PlaylistChoicesFor(detail, normalized);
            SetPlaylistChoices(items);
            PlaylistNotice = items.Count switch
            {
                0 => "没有找到可播放的视频。",
                > 1 => "请选择要加入的剧集或分 P。",
                _ => string.Empty
            };
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
            return;
        }
        catch (Exception error) when (IsRoutineError(error))
        {
            if (context == (ShowHome, _room.RoomCode, _sectionRevision) && PlaylistAdding)
                PlaylistNotice = "解析失败，请检查链接、账号和网络。";
        }
    }

    [RelayCommand]
    private async Task AddHomePreviewToPlaylistAsync()
    {
        if (!ShowHome || _homePreviewChoices.Count == 0) return;
        if (_homePreviewChoices.Count == 1)
        {
            if (await AddPlaylistEntryAsync(_homePreviewChoices[0]).ConfigureAwait(true))
                PreviewStatus = "已加入片单";
            else PreviewStatus = PlaylistNotice;
            return;
        }

        HomePlaylistOpen = true;
        StartPlaylistAdd();
        PlaylistInput = RoomVideoInput;
        SetPlaylistChoices(_homePreviewChoices);
        PlaylistNotice = "请选择要加入的剧集或分 P。";
    }

    [RelayCommand]
    private async Task AddPlaylistPreviewAsync()
    {
        if (PlaylistPreview is { } item && await AddPlaylistEntryAsync(item).ConfigureAwait(true))
        {
            PlaylistInput = string.Empty;
            PlaylistNotice = "已加入片单";
        }
    }

    private async Task<bool> AddPlaylistEntryAsync(WatchPlaylistEntry item)
    {
        if (!PlaylistWritable) return false;
        var entries = VisiblePlaylist;
        if (entries.Count >= WatchPlaylistEntry.Capacity)
        {
            PlaylistNotice = $"片单最多可排 {WatchPlaylistEntry.Capacity} 部待播视频。";
            return false;
        }
        var current = !ShowHome ? _lastSnapshot?.Media ?? PlaylistCurrent?.Media : null;
        if (current is not null && WatchPlaylistEntry.SameIdentity(current, item.Media)
            || entries.Any(entry => WatchPlaylistEntry.SameIdentity(entry.Media, item.Media)))
        {
            PlaylistNotice = "这个视频已在片单中。";
            return false;
        }
        return await SetVisiblePlaylistAsync([.. entries, item]).ConfigureAwait(true);
    }

    [RelayCommand]
    private Task RemovePlaylistItemAsync(WatchPlaylistRow? row)
        => ChangePlaylistOrderAsync(row, 0);

    [RelayCommand]
    private Task MovePlaylistItemUpAsync(WatchPlaylistRow? row)
        => ChangePlaylistOrderAsync(row, -1);

    [RelayCommand]
    private Task MovePlaylistItemDownAsync(WatchPlaylistRow? row)
        => ChangePlaylistOrderAsync(row, 1);

    private async Task ChangePlaylistOrderAsync(WatchPlaylistRow? row, int offset)
    {
        if (!PlaylistWritable || row is null || !PlaylistRows.Contains(row)) return;
        var entries = VisiblePlaylist.ToList();
        var target = row.Index + offset;
        if (target < 0 || target >= entries.Count) return;
        if (offset == 0) entries.RemoveAt(row.Index);
        else (entries[row.Index], entries[target]) = (entries[target], entries[row.Index]);
        await SetVisiblePlaylistAsync(entries).ConfigureAwait(true);
    }

    private async Task<bool> SetVisiblePlaylistAsync(IReadOnlyList<WatchPlaylistEntry> entries)
    {
        if (ShowHome) SavePlaylistDraft(entries);
        else if (HasRoomSession)
        {
            if (!CanEditRoomPlaylist || _lastSnapshot?.Playlist is not { } roomList) return false;
            return await SendPlaylistChangeAsync(new
            {
                type = "playlistSet",
                revision = roomList.Revision,
                items = entries,
                autoplay = roomList.Autoplay
            }, roomList.Revision).ConfigureAwait(true);
        }
        else
        {
            _soloPlaylist = entries;
            _soloPlaylistUsed = true;
            RefreshPlaylist();
        }
        return true;
    }

    [RelayCommand]
    private async Task TogglePlaylistAutoplayAsync()
    {
        if (!PlaylistWritable || ShowHome) return;
        if (HasRoomSession)
        {
            if (_lastSnapshot?.Playlist is not { } list) return;
            await SendPlaylistChangeAsync(new
            {
                type = "playlistSet",
                revision = list.Revision,
                items = list.Items,
                autoplay = !list.Autoplay
            }, list.Revision).ConfigureAwait(true);
        }
        else
        {
            _soloAutoplay = !_soloAutoplay;
            _soloPlaylistUsed = true;
            RefreshPlaylist();
        }
    }

    [RelayCommand]
    private Task PlayPlaylistItemAsync(WatchPlaylistRow? row)
        => row is not null && PlaylistRows.Contains(row) ? SelectPlaylistItemAsync(row.Index) : Task.CompletedTask;

    private async Task SelectPlaylistItemAsync(int index)
    {
        if (!PlaylistWritable || ShowHome || index < 0 || index >= ActivePlaylist.Count) return;
        if (HasRoomSession)
        {
            if (_lastSnapshot is not { Playlist: { } list } snapshot) return;
            await SendPlaylistChangeAsync(new
            {
                type = "playlistPlay",
                revision = list.Revision,
                mediaRevision = snapshot.MediaRevision,
                index
            }, list.Revision).ConfigureAwait(true);
        }
        else
        {
            var entry = _soloPlaylist[index];
            _soloPlaylist = _soloPlaylist.Where((_, position) => position != index).ToArray();
            await PlayLocalPlaylistEntryAsync(entry).ConfigureAwait(true);
        }
    }

    [RelayCommand]
    private Task RetryPlaylistItemAsync() => CanRecoverPlaylist
        ? RunControlSafelyAsync(ReloadPlaylistItemAsync) : Task.CompletedTask;

    [RelayCommand]
    private Task SkipPlaylistItemAsync() => CanSkipPlaylistItem
        ? RunControlSafelyAsync(() => SelectPlaylistItemAsync(0)) : Task.CompletedTask;

    private Task ReloadPlaylistItemAsync()
    {
        if (HasRoomSession && _lastSnapshot is { } snapshot)
            return ApplySnapshotAsync(snapshot, retryMedia: true);
        return _soloCurrent is { } current ? PlayLocalPlaylistEntryAsync(current) : Task.CompletedTask;
    }

    [RelayCommand]
    private Task PlayDraftPlaylistAsync() => RunControlSafelyAsync(async () =>
    {
        if (!CanStartDraftPlaylist) return;
        if (!IsLoggedIn) { PlaylistNotice = "请先扫码登录。"; return; }
        var draft = _draftPlaylist;
        SelectSection("Room");
        _soloPlaylist = draft.Skip(1).ToArray();
        _soloAutoplay = true;
        DockedPlaylistOpen = true;
        await PlayLocalPlaylistEntryAsync(draft[0]).ConfigureAwait(true);
    });

    [RelayCommand]
    private Task CreateRoomWithPlaylistAsync() => RunRoomOperationAsync(() =>
    {
        if (!CanCreatePlaylistRoom) return Task.CompletedTask;
        if (!IsLoggedIn) { PlaylistNotice = "请先扫码登录。"; return Task.CompletedTask; }
        return CreateRoomAsync(_draftPlaylist);
    }, creating: true);

    private async Task HostCurrentPlaylistAsync()
    {
        if (_roomPage is not { } page || _roomPlayer is not { } player || !PlayerReady || _playerLoading)
        {
            RoomState = "请等当前影片加载完成后再建房。";
            PlaylistNotice = RoomState;
            return;
        }

        var resumeHiddenPlayback = !ShowRoom && _resumeSoloPlaybackOnRoomReturn;
        _promotingSoloPlaylist = true;
        OnPropertyChanged(nameof(CanControl));
        SelectSection("Room");
        DockedChatOpen = false;
        DockedPlaylistOpen = true;
        _hostInviteUrl = null;
        ReportRoomCreationProgress(new(5, "保留当前影片与片单"));
        string? failure = null;
        try
        {
            await BeginRoomSessionAsync().ConfigureAwait(true);
            var welcome = await ConnectHostedRoomAsync().ConfigureAwait(true);
            await ApplySnapshotAsync(welcome).ConfigureAwait(true);
            var confirmed = await PublishCurrentPlaylistAsync(page, player, welcome, resumeHiddenPlayback)
                .ConfigureAwait(true);
            await ApplySnapshotAsync(confirmed).ConfigureAwait(true);
            if (!_room.Connected) throw new InvalidOperationException("房间连接已断开。");
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
            return;
        }
        catch (Exception error) when (IsRoutineError(error))
        {
            await LeaveRoomAsync(keepSoloPlaylist: true).ConfigureAwait(true);
            failure = error is InvalidOperationException ? $"{error.Message} 当前影片与片单已保留。"
                : "创建房间失败，当前影片与片单已保留。";
        }
        finally
        {
            _promotingSoloPlaylist = false;
            OnPropertyChanged(nameof(CanControl));
            RefreshPlaylist();
        }

        if (failure is null)
        {
            ClearLocalPlaylist();
            _endedPlaylistPlayer = null;
            _playlistLoadFailed = false;
            _resumeSoloPlaybackOnRoomReturn = false;
            EnableHostInvitation("房间已创建，可邀请最多 4 位好友加入。");
            ReportRoomCreationProgress(new(100, "房间已创建，可以复制邀请"));
        }
        else
        {
            RoomState = failure;
            PlaylistNotice = failure;
        }

        if (ShowRoom) await SelectPlaybackSectionAsync("Room").ConfigureAwait(true);
    }

    private async Task<WatchRoomSnapshot> PublishCurrentPlaylistAsync(VideoPage page,
        BilibiliWebPlaybackSession player, WatchRoomSnapshot welcome, bool resumeHiddenPlayback)
    {
        if (welcome.Playlist is not { } playlist) throw new InvalidOperationException("当前房间服务暂不支持片单。");
        ReportRoomCreationProgress(new(85, "同步接下来要播放的影片"));
        if (!await SendPlaylistChangeAsync(new
        {
            type = "playlistSet",
            revision = playlist.Revision,
            items = _soloPlaylist,
            autoplay = _soloAutoplay
        }, playlist.Revision).ConfigureAwait(true))
        {
            _lifetime.Token.ThrowIfCancellationRequested();
            throw new InvalidOperationException("房间未确认片单，请检查网络后重试。");
        }

        ReportRoomCreationProgress(new(95, "同步当前影片与播放进度"));
        var buffering = await player.GetBufferingAsync(_lifetime.Token).ConfigureAwait(true);
        var state = await player.GetPlaybackStateAsync(_lifetime.Token).ConfigureAwait(true);
        if (!ReferenceEquals(player, _roomPlayer) || !ReferenceEquals(page, _roomPage))
            throw new InvalidOperationException("当前影片正在切换，请稍后重试。");
        _lastBuffering = buffering;
        return await _room.PublishExistingPlaybackAsync(MediaForPage(page),
            state with { Playing = ShowRoom && (state.Playing || resumeHiddenPlayback) }, buffering,
            welcome.SyncRevision, _lifetime.Token).ConfigureAwait(true);
    }

    private async Task StartRoomPlaylistAsync(WatchRoomSnapshot snapshot, IReadOnlyList<WatchPlaylistEntry> items)
    {
        if (snapshot.Playlist is not { } playlist)
        {
            await ReturnToDraftAfterFailedStartAsync("当前房间服务暂不支持片单，本机草稿已保留。").ConfigureAwait(true);
            return;
        }
        await ApplySnapshotAsync(snapshot).ConfigureAwait(true);
        DockedChatOpen = false;
        DockedPlaylistOpen = true;
        ReportRoomCreationProgress(new(95, "正在同步片单"));
        if (await SendPlaylistChangeAsync(new
        {
            type = "playlistSet",
            revision = playlist.Revision,
            items,
            autoplay = true,
            start = true
        }, playlist.Revision).ConfigureAwait(true))
        {
            RoomState = "房间已创建，可邀请最多 4 位好友加入。";
            ReportRoomCreationProgress(new(100, "房间已创建，可以复制邀请"));
        }
        else if (!_disposed && _lastSnapshot?.Media is null)
        {
            var notice = string.IsNullOrWhiteSpace(PlaylistNotice) ? "房间片单未能启动，本机草稿已保留。" : PlaylistNotice;
            await ReturnToDraftAfterFailedStartAsync(notice).ConfigureAwait(true);
        }
    }

    private async Task ReturnToDraftAfterFailedStartAsync(string notice)
    {
        await LeaveRoomAsync().ConfigureAwait(true);
        SelectSection("Home");
        HomePlaylistOpen = true;
        PlaylistNotice = notice;
        RoomState = notice;
    }

    private async Task PlayLocalPlaylistEntryAsync(WatchPlaylistEntry entry)
    {
        _soloPlaylistUsed = true;
        _soloCurrent = entry;
        _soloFinished = false;
        _playlistLoadFailed = false;
        var token = await BeginMediaChangeAsync().ConfigureAwait(true);
        var url = MediaUrl(entry.Media);
        await ParseInputAsync(url, token, entry.Media.Cid).ConfigureAwait(true);
        token.ThrowIfCancellationRequested();
        if (SameMedia(_roomPage, entry.Media))
            await StartPlaybackAsync(startPaused: false, token, initialPosition: 0).ConfigureAwait(true);
        token.ThrowIfCancellationRequested();
        UpdatePlaylistLoadResult(PlayerReady);
    }

    private void UpdatePlaylistLoadResult(bool ready)
    {
        var failed = !ready && (HasRoomSession ? _lastSnapshot?.Playlist?.Current is not null : _soloCurrent is not null);
        if (_playlistLoadFailed == failed) return;
        _playlistLoadFailed = failed;
        if (failed) PlaylistNotice = CanEditPlaylist ? "当前视频加载失败，可重试或跳过。"
            : "当前视频加载失败，可使用播放器的重新同步重试。";
        else PlaylistNotice = string.Empty;
        RefreshPlaylist();
    }

    private void SelectSoloMedia(VideoPage page, bool startFromHome)
    {
        if (HasRoomSession) return;
        var media = MediaIdentityForPage(page);
        var selected = _soloPlaylist.FirstOrDefault(entry => WatchPlaylistEntry.SameIdentity(media, entry.Media));
        _soloCurrent = startFromHome ? null : selected;
        _soloFinished = false;
        _playlistLoadFailed = false;
        if (startFromHome) ClearLocalPlaylist();
        else if (selected is not null) _soloPlaylist = _soloPlaylist.Where(entry => entry != selected).ToArray();
        RefreshPlaylist();
    }

    private void ClearLocalPlaylist()
    {
        _soloPlaylist = [];
        _soloCurrent = null;
        _soloAutoplay = true;
        _soloPlaylistUsed = false;
        _soloFinished = false;
    }

    private async Task<bool> SendPlaylistChangeAsync(object message, long revision)
    {
        if (!_room.Connected || !_room.IsHost || _playlistWrite is not null) return false;
        var pending = new PendingPlaylistWrite(revision,
            new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously));
        _playlistWrite = pending;
        RefreshPlaylist();
        try
        {
            await _room.SendAsync(message, _lifetime.Token).ConfigureAwait(true);
            return await pending.Completion.Task.WaitAsync(TimeSpan.FromSeconds(10), _lifetime.Token)
                .ConfigureAwait(true);
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
            return false;
        }
        catch (Exception error) when (error is TimeoutException || IsRoutineError(error))
        {
            PlaylistNotice = "未收到房间的片单确认，请检查网络后重试。";
            return false;
        }
        finally
        {
            if (ReferenceEquals(_playlistWrite, pending)) FinishPlaylistWrite(false);
        }
    }

    private void FinishPlaylistWrite(bool accepted)
    {
        var pending = _playlistWrite;
        if (pending is null) return;
        _playlistWrite = null;
        pending.Completion.SetResult(accepted);
        RefreshPlaylist();
    }

    private void OnPlaylistRejected(string code)
    {
        var connection = _room.ConnectionCancellation;
        Dispatcher.UIThread.Post(() =>
        {
            if (_playlistWrite is null || _disposed || connection.IsCancellationRequested) return;
            PlaylistNotice = code switch
            {
                "playlist_duplicate" => "这个视频已在片单中。",
                "playlist_conflict" or "media_changed" => "房间片单已更新，请重新选择。",
                _ => "房间未接受这次片单操作。"
            };
            FinishPlaylistWrite(false);
        });
    }

    private void ApplyPlaylistState(WatchRoomSnapshot? before, WatchRoomSnapshot snapshot)
    {
        var beforePlaylist = before?.Playlist;
        var playlist = snapshot.Playlist;
        if (_playlistWrite is { } pending && playlist?.Revision > pending.Revision)
            FinishPlaylistWrite(true);
        if (_promotingSoloPlaylist) return;
        if (before?.MediaRevision != snapshot.MediaRevision)
        {
            _playlistLoadFailed = false;
            _endedPlaylistPlayer = null;
            if (playlist?.Current is not null) PlaylistNotice = string.Empty;
        }
        if (beforePlaylist?.Revision != playlist?.Revision
            || beforePlaylist?.Finished != playlist?.Finished || before?.Playing != snapshot.Playing
            || before?.MediaRevision != snapshot.MediaRevision) RefreshPlaylist();
        if (beforePlaylist?.Finished != true && playlist is { Finished: true } finished)
            Status = finished.Items.Count == 0 ? "片单已播完。" : "当前视频已播完。";
    }

    private async Task<bool> HandlePlaylistEndAsync(BilibiliWebPlaybackSession player, CancellationToken token)
    {
        await player.SetPlaylistAutoplayOwnerAsync(UsesPlaylistAutoplay, token).ConfigureAwait(true);
        if (!ShowRoom || !UsesPlaylistAutoplay || !await player.GetEndedAsync(token).ConfigureAwait(true)) return false;
        if (_promotingSoloPlaylist || !ReferenceEquals(player, _roomPlayer)
            || ReferenceEquals(player, _endedPlaylistPlayer)) return true;
        if (HasRoomSession)
        {
            if (_playlistWrite is not null) return true;
            if (CanEditRoomPlaylist && _lastSnapshot is { } snapshot && SameMedia(_roomPage, snapshot.Media))
            {
                await _room.SendAsync(new { type = "playlistEnded", mediaRevision = snapshot.MediaRevision }, token)
                    .ConfigureAwait(true);
                _endedPlaylistPlayer = player;
            }
        }
        else if (_soloAutoplay && _soloPlaylist.Count > 0)
        {
            _endedPlaylistPlayer = player;
            await SelectPlaylistItemAsync(0).ConfigureAwait(true);
        }
        else
        {
            _endedPlaylistPlayer = player;
            _soloFinished = true;
            Status = _soloPlaylist.Count == 0 ? "片单已播完。" : "当前视频已播完。";
            RefreshPlaylist();
        }
        return true;
    }

    private void NotePlaylistPlaybackResumed(BilibiliWebPlaybackSession player)
    {
        if (!ReferenceEquals(player, _endedPlaylistPlayer)) return;
        _endedPlaylistPlayer = null;
        if (!HasRoomSession && _soloFinished)
        {
            _soloFinished = false;
            RefreshPlaylist();
        }
    }

    private long? PlaylistMediaRevision(VideoPage? page) =>
        _lastSnapshot is { Playlist: not null } snapshot && SameMedia(page, snapshot.Media)
            ? snapshot.MediaRevision : null;

    private static bool IsQueueSelection(WatchRoomMedia media, WatchRoomSnapshot snapshot) =>
        snapshot.Playlist?.Current is { } current && WatchPlaylistEntry.SameIdentity(media, current.Media);

    private sealed record PendingPlaylistWrite(long Revision, TaskCompletionSource<bool> Completion);

    private Task SendReadinessAsync(string type, bool value, long? revision, CancellationToken token)
    {
        var message = new Dictionary<string, object> { ["type"] = type, [type] = value };
        if (revision.HasValue) message["mediaRevision"] = revision.Value;
        return _room.SendAsync(message, token);
    }

    internal WatchPlaylistOverlayState GetPlaylistOverlayState() => new(
        PlaylistOverlayRevision, PlaylistCurrent, PlaylistCurrentState, PlaylistRows, PlaylistAutoplay,
        CanEditPlaylist, PlaylistWritable, PlaylistRoleHint, PlaylistEmptyText, PlaylistNotice,
        CanRecoverPlaylist, CanSkipPlaylistItem, PlaylistAdding, PlaylistInput, PlaylistChoices,
        PlaylistPreview is { } preview ? _playlistChoices.ToList().IndexOf(preview) : -1);

    private void HandlePlaylistOverlayMessage(JsonElement message, string? action)
    {
        if (!ShowRoom || !PlayerReady || _disposed) return;
        switch (action)
        {
            case "add": StartPlaylistAdd(); break;
            case "cancel": CancelPlaylistAdd(); break;
            case "clear": PlaylistInput = string.Empty; break;
            case "parse": ParsePlaylistOverlayInput(message); break;
            case "choose": SelectPlaylistOverlayPreview(message); break;
            case "confirm": AddPlaylistPreviewCommand.Execute(null); break;
            case "autoplay": TogglePlaylistAutoplayCommand.Execute(null); break;
            case "retry": RetryPlaylistItemCommand.Execute(null); break;
            case "skip": SkipPlaylistItemCommand.Execute(null); break;
            default: HandlePlaylistOverlayRow(message, action); break;
        }
    }

    private void ParsePlaylistOverlayInput(JsonElement message)
    {
        if (!PlaylistAdding || !PlaylistWritable || !message.TryGetProperty("input", out var input)
            || input.ValueKind != JsonValueKind.String || input.GetString() is not { Length: <= 4096 } text) return;
        PlaylistInput = text;
        ParsePlaylistInputCommand.Execute(null);
    }

    private void SelectPlaylistOverlayPreview(JsonElement message)
    {
        if (!PlaylistAdding || !PlaylistWritable || !TryGetPlaylistIndex(message, out var index)
            || index < 0 || index >= PlaylistChoices.Count) return;
        PlaylistPreview = PlaylistChoices[index];
    }

    private void HandlePlaylistOverlayRow(JsonElement message, string? action)
    {
        if (!PlaylistWritable || !TryGetPlaylistIndex(message, out var index)
            || index < 0 || index >= PlaylistRows.Count
            || !message.TryGetProperty("revision", out var revision) || revision.ValueKind != JsonValueKind.Number
            || !revision.TryGetInt32(out var current) || current != PlaylistOverlayRevision) return;
        var row = PlaylistRows[index];
        switch (action)
        {
            case "play": PlayPlaylistItemCommand.Execute(row); break;
            case "remove": RemovePlaylistItemCommand.Execute(row); break;
            case "up": MovePlaylistItemUpCommand.Execute(row); break;
            case "down": MovePlaylistItemDownCommand.Execute(row); break;
        }
    }

    private static bool TryGetPlaylistIndex(JsonElement message, out int index)
    {
        index = -1;
        return message.TryGetProperty("index", out var element) && element.ValueKind == JsonValueKind.Number
            && element.TryGetInt32(out index);
    }
}

internal sealed record WatchPlaylistRow(WatchPlaylistEntry Entry, int Index, string NextLabel,
    bool CanEdit, bool CanPlay, bool CanMoveDown)
{
    public bool CanMoveUp => Index > 0;
    public bool IsNext => NextLabel.Length > 0;
}

internal sealed record WatchPlaylistOverlayState(int Revision, WatchPlaylistEntry? Current, string CurrentState,
    IReadOnlyList<WatchPlaylistRow> Rows, bool Autoplay, bool CanEdit, bool Writable, string RoleHint, string EmptyText,
    string Notice, bool CanRetry, bool CanSkip, bool Adding, string Input, IReadOnlyList<WatchPlaylistEntry> Choices,
    int SelectedIndex);
