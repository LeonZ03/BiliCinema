using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using DownKyi.Application.Desktop;
using DownKyi.Application.Diagnostics;
using DownKyi.Application.Downloads;
using DownKyi.Application.Lifetime;
using DownKyi.Core.BiliApi.BiliUtils;
using DownKyi.Core.FFmpeg;
using DownKyi.Core.FileName;
using DownKyi.Core.Settings;
using DownKyi.Domain.Downloads;
using DownKyi.Models;
using DownKyi.Presentation;
using DownKyi.Services.Media;
using DownKyi.Services.Video;
using DownKyi.Services.Watch;
using DownKyi.ViewModels.DownloadManager;
using Microsoft.Extensions.Logging;

namespace DownKyi.Services.Download;

internal sealed record DownloadRepairResult(int Total, int Existing, int Repaired)
{
    public int Remaining => Total - Existing - Repaired;
    public bool Complete => Total > 0 && Remaining == 0;
}

internal interface IDownloadRepairService
{
    Task PickAndRepairAsync(string source);

    Task<DownloadRepairResult> RunAsync(DownloadRepairRequest request, CancellationToken token);
}

internal sealed class DownloadRepairService(
    IContentInfoServiceFactory infoFactory,
    ISettingsStore settings,
    IPhysicalOutputPathResolver physicalPaths,
    DownloadTaskAdmissionService admission,
    DownloadTaskProjectionStore store,
    DownloadListState lists,
    IDownloadManagerCoordinator manager,
    IDownloadRuntimeAvailability runtime,
    FfmpegProcessor ffmpeg,
    ILogger<DownloadRepairService> logger,
    ApplicationCancellation lifetime,
    IFilePickerService picker,
    IUserNotificationService notifications,
    DownloadRepairRequest? command = null) : IDownloadRepairService
{
    private static readonly DownloadContentSelection Content =
        new(Audio: true, Video: true, Danmaku: false, Subtitle: true, Cover: false);
    private int _running;

    public async Task PickAndRepairAsync(string source)
    {
        if (!DownloadRepairRequest.IsVideo(source))
        {
            notifications.Show("补集支持普通视频的全部分 P。");
            return;
        }

        var token = lifetime.ShutdownToken;
        var directory = await picker.SelectFolderAsync(token).ConfigureAwait(true);
        if (string.IsNullOrWhiteSpace(directory))
        {
            return;
        }

        notifications.Show("正在后台核对全部分 P，缺集会加入下载管理。");
        try
        {
            var result = await RunAsync(new DownloadRepairRequest(source, directory), token)
                .ConfigureAwait(true);
            notifications.Show($"共 {result.Total} 个分 P，已有 {result.Existing} 个，补齐 {result.Repaired} 个，未通过 {result.Remaining} 个。");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return;
        }
        catch (Exception error) when (IsRecoverable(error))
        {
            logger.LogWarningMessage($"Download repair stopped; type={error.GetType().Name}.");
            notifications.Show("补集未完成，请检查视频地址、保存目录和下载管理。");
        }
    }

    public async Task<DownloadRepairResult> RunAsync(DownloadRepairRequest request, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(request);
        token.ThrowIfCancellationRequested();
        if (Interlocked.Exchange(ref _running, 1) != 0)
        {
            throw new InvalidOperationException("A download repair is already running.");
        }

        try
        {
            if (!request.VerifyOnly)
            {
                var startup = await runtime.WaitForStartupOutcomeAsync(token).ConfigureAwait(true);
                if (startup.State != DownloadRuntimeStartupState.Ready)
                {
                    throw new DownloadRuntimeUnavailableException();
                }
            }

            await Task.Run(BundledTools.EnsureDownloadTools, token).ConfigureAwait(true);
            var info = await DownloadApiRequest.ReadAsync(() => infoFactory.CreateAsync(
                new ContentDownloadItem(request.Source, DownloadInfoKind.Video, true), token), token)
                .ConfigureAwait(true);
            var video = info.GetVideoView(token);
            var pages = info.GetVideoPages(token);
            if (video == null || pages == null || pages.Count == 0)
            {
                throw new InvalidOperationException("The requested video has no available pages.");
            }

            var section = new VideoSection { VideoPages = pages };
            var history = await store.GetDownloadedAsync(token).ConfigureAwait(true);
            var snapshot = settings.Current;
            var root = Path.GetDirectoryName(physicalPaths.ResolvePhysicalBasePath(
                Path.Combine(request.Directory, "output")))!;
            var physicalRequest = request with { Directory = root };
            var pending = new List<PendingPage>();
            var existing = 0;
            foreach (var page in pages)
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    var stream = await DownloadApiRequest.ReadAsync(
                        () => info.GetVideoStreamAsync(page, token), token).ConfigureAwait(true);
                    VideoPagePlaybackMapper.ApplyPlayUrl(stream, page, snapshot, highestAvailable: true);
                    if (page.VideoQuality.Quality <= 0 || page.MetadataDurationSeconds <= 0)
                    {
                        logger.LogWarningMessage($"Download repair page={page.Order}; reason=metadata-unavailable.");
                        continue;
                    }

                    var item = DownloadTaskDraftFactory.Create(request.Directory, video, section, 1,
                        page, page.VideoQuality, snapshot, Content);
                    var target = item.DownloadBase;
                    target.FilePath = physicalPaths.ResolvePhysicalBasePath(target.FilePath);
                    if (!physicalRequest.ContainsPath(target.FilePath))
                    {
                        throw new IOException("Repair output escaped the selected directory.");
                    }

                    var duration = TimeSpan.FromSeconds(page.MetadataDurationSeconds);
                    var allowShortName = snapshot.Video.FileNameParts.Contains(FileNamePart.Order)
                        && pages.Count(p => string.Equals(p.Name, page.Name, StringComparison.OrdinalIgnoreCase)) == 1;
                    var alternatives = HigherQualityPaths(physicalRequest, video, section, page, snapshot);
                    var status = await InspectAsync(target, duration, allowShortName, history, alternatives, VerifyAsync, token)
                        .ConfigureAwait(true);
                    logger.LogInformationMessage($"Download repair page={page.Order}; status={status}.");
                    if (status == FfmpegMediaVerificationStatus.Valid)
                    {
                        existing++;
                    }
                    else if (!request.VerifyOnly && status is FfmpegMediaVerificationStatus.Missing
                        or FfmpegMediaVerificationStatus.Corrupt)
                    {
                        pending.Add(await QueueAsync(item, duration, token).ConfigureAwait(true));
                    }
                }
                catch (Exception error) when (!token.IsCancellationRequested && IsRecoverable(error))
                {
                    logger.LogWarningMessage($"Download repair page={page.Order}; type={error.GetType().Name}.");
                }
            }

            var repaired = 0;
            foreach (var page in pending)
            {
                await store.WaitForSettlementAsync(page.Id, token).ConfigureAwait(true);
                var status = await VerifyAsync(page.File, page.Duration, token).ConfigureAwait(true);
                logger.LogInformationMessage($"Download repair page={page.Order}; final={status}.");
                if (status == FfmpegMediaVerificationStatus.Valid)
                {
                    repaired++;
                }
            }

            var result = new DownloadRepairResult(pages.Count, existing, repaired);
            logger.LogInformationMessage($"Download repair finished; total={result.Total}; " +
                $"existing={existing}; repaired={repaired}; remaining={result.Remaining}.");
            return result;
        }
        finally
        {
            Volatile.Write(ref _running, 0);
        }
    }

    private async Task<PendingPage> QueueAsync(DownloadingItem draft, TimeSpan duration, CancellationToken token)
    {
        var target = draft.DownloadBase;
        var current = lists.Downloading.FirstOrDefault(item => Matches(item.DownloadBase, target));
        if (current == null)
        {
            // Admission reserves the physical path and chooses a non-overwriting suffix when
            // an invalid original or a surviving sidecar occupies the requested name.
            await admission.AdmitAsync(draft, autoAddNumberSuffix: true, token).ConfigureAwait(true);
        }
        else
        {
            target = current.DownloadBase;
            var id = new DownloadTaskId(target.Id);
            var task = store.GetRequiredSnapshot(id);
            if (task.Phase is DownloadPhase.Failed or DownloadPhase.Paused
                || (task.Phase == DownloadPhase.Queued && command != null))
            {
                if (task.Output.PublishingArtifact != null || task.Plan.RequestedContent.MediaKind == null)
                {
                    throw new InvalidOperationException("The existing task requires publication or format recovery.");
                }

                await manager.ResumeAndEnqueueAsync(id, token).ConfigureAwait(true);
            }
        }

        return new PendingPage(new DownloadTaskId(target.Id), target.Order, target.FilePath + ".mp4", duration);
    }

    internal static bool Matches(DownloadBase candidate, DownloadBase target) =>
        candidate.Cid == target.Cid && candidate.Avid == target.Avid
        && candidate.Resolution.Id == target.Resolution.Id
        && candidate.VideoCodecName == target.VideoCodecName
        && candidate.NeedDownloadContent is { Audio: true, Video: true }
        && IsOutputFor(candidate.FilePath, target.FilePath);

    // A new session can expose fewer streams than the one that originally downloaded the series.
    // Rebuild exact names from the configured template. Never accept a lower quality or a fuzzy title match.
    internal static IEnumerable<string> HigherQualityPaths(
        DownloadRepairRequest request, VideoInfoView video, VideoSection section, VideoPage page,
        ApplicationSettings snapshot)
    {
        if (!snapshot.Video.FileNameParts.Contains(FileNamePart.VideoQuality))
        {
            yield break;
        }

        foreach (var quality in PlaybackQualityCatalog.GetResolutions())
        {
            if (quality.Id <= page.VideoQuality.Quality)
            {
                continue;
            }

            var alternative = new VideoQuality
            {
                QualityFormat = quality.Name,
                SelectedVideoCodec = page.VideoQuality.SelectedVideoCodec
            };
            var path = DownloadTaskDraftFactory.BuildFilePath(request.Directory, video,
                section, 1, page, alternative, snapshot);
            if (request.ContainsPath(path))
            {
                yield return Path.GetFullPath(path);
            }
        }
    }

    internal static async Task<FfmpegMediaVerificationStatus> InspectAsync(
        DownloadBase target, TimeSpan duration, bool allowShortName,
        IReadOnlyList<DownloadedItem> history, IEnumerable<string> alternatives,
        Func<string, TimeSpan, CancellationToken, Task<FfmpegMediaVerificationStatus>> verify,
        CancellationToken token)
    {
        var candidates = new HashSet<string>(DownloadOutputPathResolver.PlatformComparer);
        foreach (var path in alternatives.Prepend(target.FilePath))
        {
            candidates.Add(path + ".mp4");
            if (allowShortName && WithoutOrder(path, target.Order) is { } shortened)
            {
                candidates.Add(shortened + ".mp4");
            }
        }

        foreach (var item in history)
        {
            var record = item.HistoryRecord;
            if (record != null && record.Cid == target.Cid && record.ResolutionId >= target.Resolution.Id
                && record.PublishedArtifacts.TryGetValue("media", out var file)
                && file.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase)
                && candidates.Any(path => IsOutputFor(file[..^4], path[..^4])))
            {
                candidates.Add(file);
            }
        }

        var result = FfmpegMediaVerificationStatus.Missing;
        foreach (var file in candidates)
        {
            token.ThrowIfCancellationRequested();
            var status = await verify(file, duration, token).ConfigureAwait(true);
            if (status == FfmpegMediaVerificationStatus.Valid)
            {
                return status;
            }

            if (status == FfmpegMediaVerificationStatus.Indeterminate
                || (status == FfmpegMediaVerificationStatus.Corrupt && result == FfmpegMediaVerificationStatus.Missing))
            {
                result = status;
            }
        }

        return result;
    }

    internal static bool IsOutputFor(string candidate, string target)
    {
        var comparer = DownloadOutputPathResolver.PlatformComparer;
        return comparer.Equals(candidate, target) ||
            (candidate.Length > target.Length + 2 && comparer.Equals(candidate[..target.Length], target)
            && candidate[target.Length] == '(' && candidate[^1] == ')'
            && candidate.AsSpan(target.Length + 1, candidate.Length - target.Length - 2)
                .IndexOfAnyExceptInRange('0', '9') < 0);
    }

    internal static string? WithoutOrder(string path, int order)
    {
        var name = Path.GetFileName(path);
        var separator = name.IndexOf('-', StringComparison.Ordinal);
        if (separator <= 0 || separator == name.Length - 1
            || !int.TryParse(name.AsSpan(0, separator), System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out var prefix) || prefix != order)
        {
            return null;
        }

        return Path.Combine(Path.GetDirectoryName(path) ?? string.Empty, name[(separator + 1)..]);
    }

    private async Task<FfmpegMediaVerificationStatus> VerifyAsync(string file, TimeSpan duration, CancellationToken token)
    {
        var result = await ffmpeg.VerifyMediaAsync(file, duration, requireAudio: true, requireVideo: true, token)
            .ConfigureAwait(false);
        return result.Status;
    }

    private static bool IsRecoverable(Exception error) =>
        error is IOException or UnauthorizedAccessException or HttpRequestException
            or TimeoutException or InvalidOperationException or ArgumentException
            or OperationCanceledException or Newtonsoft.Json.JsonException or System.Text.Json.JsonException;

    private sealed record PendingPage(DownloadTaskId Id, int Order, string File, TimeSpan Duration);
}
