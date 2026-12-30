using DownKyi.Application.Downloads;
using DownKyi.Core.FFmpeg;
using DownKyi.Domain.Downloads;
using DownKyi.Models;
using DownKyi.Services.Download;
using DownKyi.ViewModels.DownloadManager;

namespace DownKyi.Tests;

public sealed class DownloadRepairTests
{
    [Fact]
    public void CommandRequiresAnExplicitOutputAndAcceptsTheEntireVideoFromAPageLink()
    {
        var root = Path.GetTempPath();
        const string input = "https://www.bilibili.com/video/BV17x411w7KC/?p=13&";
        Assert.Null(DownloadRepairRequest.Parse(["--repair-download", input, "--output", "relative"]));
        Assert.Null(DownloadRepairRequest.Parse(["--repair-download", "bad-input", "--output", root]));
        Assert.Null(DownloadRepairRequest.Parse(["--repair-download", input, "--output", root, "--unexpected"]));
        var request = DownloadRepairRequest.Parse(["--repair-download", input, "--output", root, "--verify-only"]);
        Assert.NotNull(request);
        Assert.True(request.VerifyOnly);
        Assert.Equal(input, request.Source);
        Assert.True(request.ContainsPath(Path.Combine(root, "series", "episode")));
    }

    [Theory]
    [InlineData("2-01 title", 2, "01 title")]
    [InlineData("002-01 title", 2, "01 title")]
    [InlineData("02 title", 2, null)]
    [InlineData("3-01 title", 2, null)]
    [InlineData("2-", 2, null)]
    public void OnlyTheMatchingOrderPrefixCanBeOmitted(string input, int order, string? expected)
    {
        Assert.Equal(expected, DownloadRepairService.WithoutOrder(input, order));
    }

    [Fact]
    public async Task StaleHistoryCannotHideAMissingEpisodeAndAnUnnumberedCopyMustPassVerification()
    {
        var target = Target();
        var history = History(target, target.FilePath + ".mp4");
        var present = false;
        var calls = new List<string>();
        Task<FfmpegMediaVerificationStatus> Verify(string path, TimeSpan duration, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Assert.Equal(TimeSpan.FromSeconds(80), duration);
            calls.Add(path);
            return Task.FromResult(present && path == "01 title.mp4"
                ? FfmpegMediaVerificationStatus.Valid : FfmpegMediaVerificationStatus.Missing);
        }

        var token = TestContext.Current.CancellationToken;
        var missing = await DownloadRepairService.InspectAsync(target, TimeSpan.FromSeconds(80),
            true, [history], [], Verify, token);
        Assert.Equal(FfmpegMediaVerificationStatus.Missing, missing);
        Assert.Equal(["2-01 title.mp4", "01 title.mp4"], calls);

        present = true;
        var valid = await DownloadRepairService.InspectAsync(target, TimeSpan.FromSeconds(80),
            true, [history], [], Verify, token);
        Assert.Equal(FfmpegMediaVerificationStatus.Valid, valid);
        var ambiguous = await DownloadRepairService.InspectAsync(target, TimeSpan.FromSeconds(80),
            false, [history], [], Verify, token);
        Assert.Equal(FfmpegMediaVerificationStatus.Missing, ambiguous);
    }

    [Fact]
    public async Task APreviouslyDownloadedHigherQualityCopyCountsWhenCurrentAccessIsLimited()
    {
        var item = Target();
        item.FilePath = "2-01 title-480P-AVC";
        var result = await DownloadRepairService.InspectAsync(
            item, TimeSpan.FromSeconds(80), true, [], ["2-01 title-1080P-AVC"],
            (file, _, _) => Task.FromResult(file == "01 title-1080P-AVC.mp4"
                ? FfmpegMediaVerificationStatus.Valid : FfmpegMediaVerificationStatus.Missing),
            TestContext.Current.CancellationToken);
        Assert.Equal(FfmpegMediaVerificationStatus.Valid, result);
    }

    [Fact]
    public async Task RepairFindsANonOverwritingReplacementButDoesNotTrustUnrelatedPaths()
    {
        var target = Target();
        var unrelated = History(target, "2-01 title(copy).mp4");
        var repaired = History(target, "2-01 title(1).mp4");
        var calls = new List<string>();
        Task<FfmpegMediaVerificationStatus> Verify(string path, TimeSpan duration, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            calls.Add(path);
            return Task.FromResult(path == "2-01 title.mp4"
                ? FfmpegMediaVerificationStatus.Corrupt : FfmpegMediaVerificationStatus.Valid);
        }

        var result = await DownloadRepairService.InspectAsync(target, TimeSpan.FromSeconds(80),
            false, [unrelated, repaired], [], Verify, TestContext.Current.CancellationToken);
        Assert.Equal(FfmpegMediaVerificationStatus.Valid, result);
        Assert.Equal(["2-01 title.mp4", "2-01 title(1).mp4"], calls);
    }

    [Fact]
    public void ResumeRequiresTheSameEpisodeDirectoryAndMediaSelection()
    {
        var target = Target();
        var candidate = Target();
        candidate.FilePath += "(1)";
        Assert.True(DownloadRepairService.Matches(candidate, target));
        candidate.Cid++;
        Assert.False(DownloadRepairService.Matches(candidate, target));
        candidate.Cid--;
        candidate.NeedDownloadContent = DownloadContentSelection.None;
        Assert.False(DownloadRepairService.Matches(candidate, target));
        candidate.NeedDownloadContent = DownloadContentSelection.All;
        candidate.FilePath = Path.Combine("elsewhere", target.FilePath);
        Assert.False(DownloadRepairService.Matches(candidate, target));
    }

    [Fact]
    public async Task ReadRetriesTheInternalTimeoutButRespectsUserCancellation()
    {
        var count = 0;
        var result = await DownloadApiRequest.ReadAsync(() => ++count == 1
            ? Task.FromException<int>(new TaskCanceledException()) : Task.FromResult(7),
            TestContext.Current.CancellationToken);
        Assert.Equal(7, result);
        Assert.Equal(2, count);
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            DownloadApiRequest.ReadAsync(() => Task.FromResult(++count), cancellation.Token));
        Assert.Equal(2, count);
    }

    private static DownloadBase Target() => new()
    {
        FilePath = "2-01 title",
        Avid = 10,
        Cid = 12,
        Order = 2,
        Resolution = new() { Id = 112, Name = "1080P" }
    };

    private static DownloadedItem History(DownloadBase item, string path) => new()
    {
        HistoryRecord = new DownloadHistoryRecord(
            new DownloadTaskId("completed"), item.Cid, 0, item.Order, "series", "episode", "80s", "AVC",
            item.Resolution.Id, "1080P", "AAC", null, new Dictionary<string, string> { ["media"] = path },
            1, "finished", null)
    };
}
