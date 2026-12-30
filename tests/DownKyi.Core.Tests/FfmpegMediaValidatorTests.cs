using System.Globalization;
using DownKyi.Core.FFmpeg;

namespace DownKyi.Core.Tests;

public sealed class FfmpegMediaValidatorTests : IDisposable
{
    private readonly string _mediaFile = Path.Combine(Path.GetTempPath(), $"downkyi-probe-{Guid.NewGuid():N}.mp4");

    public FfmpegMediaValidatorTests()
    {
        File.WriteAllBytes(_mediaFile, [1, 2, 3]);
    }

    [Fact]
    public async Task ValidateAcceptsVideoWithMatchingDurationAndDecodableSeeks()
    {
        var runner = new ProbeProcessRunner("""
            {"streams":[{"codec_type":"video"}],"format":{"duration":"20.0"}}
            """);
        var validator = new FfmpegMediaValidator(runner);

        var result = await validator.ValidateAsync(
            _mediaFile,
            TimeSpan.FromSeconds(20),
            TestContext.Current.CancellationToken);

        Assert.True(result.IsValid);
        Assert.Equal(
            [TimeSpan.Zero, TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(19)],
            runner.SeekPositions);
    }

    [Fact]
    public async Task ValidateRejectsTruncatedOutputAtExpectedTailCheckpoint()
    {
        var runner = new ProbeProcessRunner("""
            {"streams":[{"codec_type":"video"}],"format":{"duration":"960.0"}}
            """, decodableThrough: TimeSpan.FromSeconds(960));
        var validator = new FfmpegMediaValidator(runner);

        var result = await validator.ValidateAsync(
            _mediaFile,
            TimeSpan.FromSeconds(1000),
            TestContext.Current.CancellationToken);

        Assert.False(result.IsValid);
        Assert.Equal(
            [TimeSpan.Zero, TimeSpan.FromSeconds(500), TimeSpan.FromSeconds(999)],
            runner.SeekPositions);
    }

    [Fact]
    public async Task ValidateRejectsOutputWithoutVideoStream()
    {
        var runner = new ProbeProcessRunner("""
            {"streams":[{"codec_type":"audio"}],"format":{"duration":"20.0"}}
            """);
        var validator = new FfmpegMediaValidator(runner);

        var result = await validator.ValidateAsync(
            _mediaFile,
            TimeSpan.FromSeconds(20),
            TestContext.Current.CancellationToken);

        Assert.False(result.IsValid);
        Assert.Empty(runner.SeekPositions);
    }

    [Fact]
    public async Task ValidateRejectsSeekThatDecodesNoFrames()
    {
        var runner = new ProbeProcessRunner("""
            {"streams":[{"codec_type":"video"}],"format":{"duration":"20.0"}}
            """, decodedFrames: 0);
        var validator = new FfmpegMediaValidator(runner);

        var result = await validator.ValidateAsync(
            _mediaFile,
            TimeSpan.FromSeconds(20),
            TestContext.Current.CancellationToken);

        Assert.False(result.IsValid);
        Assert.Single(runner.SeekPositions);
    }

    [Theory]
    [InlineData(true, true, false, true, false)]
    [InlineData(true, true, true, true, true)]
    [InlineData(false, true, false, true, true)]
    [InlineData(true, false, true, false, true)]
    public async Task RequiredStreamValidationMatchesRequestedShape(
        bool requireAudio,
        bool requireVideo,
        bool canDecodeAudio,
        bool canDecodeVideo,
        bool expected)
    {
        var runner = new RequiredStreamProcessRunner(canDecodeAudio, canDecodeVideo);
        var validator = new FfmpegMediaValidator(runner);

        var result = await validator.ValidateRequiredStreamsAsync(
            _mediaFile,
            requireAudio,
            requireVideo,
            TestContext.Current.CancellationToken);

        Assert.Equal(expected, result);
        var expectedOperations = new List<string>();
        if (requireAudio)
        {
            expectedOperations.Add("decode-required-audio");
        }

        if (requireVideo && (!requireAudio || canDecodeAudio))
        {
            expectedOperations.Add("decode-required-video");
        }

        Assert.Equal(expectedOperations, runner.Operations);
    }

    [Fact]
    public async Task VerifyChecksDurationAndSparseSamplesForEveryRequiredStream()
    {
        var runner = new VerificationProcessRunner(
            """{"streams":[{"codec_type":"video"},{"codec_type":"audio"}],"format":{"duration":"100.5"}}""");
        var validator = new FfmpegMediaValidator(runner);

        var result = await validator.VerifyAsync(
            _mediaFile,
            TimeSpan.FromSeconds(100),
            requireAudio: true,
            requireVideo: true,
            TestContext.Current.CancellationToken);

        Assert.Equal(FfmpegMediaVerificationStatus.Valid, result.Status);
        Assert.Equal(TimeSpan.FromSeconds(100.5), result.ActualDuration);
        Assert.Equal(7, runner.Operations.Count);
        Assert.Equal(3, runner.Operations.Count(operation => operation == "verify-audio-sample"));
        Assert.Equal(3, runner.Operations.Count(operation => operation == "verify-video-sample"));
        Assert.Contains(TimeSpan.FromSeconds(99.5), runner.SamplePositions);
    }

    [Fact]
    public async Task VerifyClassifiesMissingRequiredStreamAndDurationMismatchAsCorrupt()
    {
        var missingStreamRunner = new VerificationProcessRunner(
            """{"streams":[{"codec_type":"video"}],"format":{"duration":"100"}}""");
        var missingStream = await new FfmpegMediaValidator(missingStreamRunner).VerifyAsync(
            _mediaFile, TimeSpan.FromSeconds(100), true, true,
            TestContext.Current.CancellationToken);
        Assert.Equal(FfmpegMediaVerificationStatus.Corrupt, missingStream.Status);
        Assert.Single(missingStreamRunner.Operations);

        var durationRunner = new VerificationProcessRunner(
            """{"streams":[{"codec_type":"video"}],"format":{"duration":"90"}}""");
        var durationMismatch = await new FfmpegMediaValidator(durationRunner).VerifyAsync(
            _mediaFile, TimeSpan.FromSeconds(100), false, true,
            TestContext.Current.CancellationToken);
        Assert.Equal(FfmpegMediaVerificationStatus.Corrupt, durationMismatch.Status);
        Assert.Single(durationRunner.Operations);
    }

    [Fact]
    public async Task VerifyClassifiesUnavailableOrTimedOutToolsAsIndeterminate()
    {
        var unavailableRunner = new VerificationProcessRunner(string.Empty)
        {
            ProbeResult = new FfmpegProcessResult(false, -1, string.Empty, "", false, ProcessStarted: false)
        };
        var unavailable = await new FfmpegMediaValidator(unavailableRunner).VerifyAsync(
            _mediaFile, TimeSpan.FromSeconds(10), false, true,
            TestContext.Current.CancellationToken);
        Assert.Equal(FfmpegMediaVerificationStatus.Indeterminate, unavailable.Status);

        var timeoutRunner = new VerificationProcessRunner(string.Empty)
        {
            ProbeResult = FfmpegProcessResult.Timeout(string.Empty, string.Empty)
        };
        var timeout = await new FfmpegMediaValidator(timeoutRunner).VerifyAsync(
            _mediaFile, TimeSpan.FromSeconds(10), false, true,
            TestContext.Current.CancellationToken);
        Assert.Equal(FfmpegMediaVerificationStatus.Indeterminate, timeout.Status);
    }

    [Fact]
    public async Task VerifyReturnsMissingWithoutStartingProbe()
    {
        var runner = new VerificationProcessRunner(string.Empty);
        var result = await new FfmpegMediaValidator(runner).VerifyAsync(
            Path.Combine(Path.GetTempPath(), $"downkyi-missing-{Guid.NewGuid():N}.mp4"),
            TimeSpan.FromSeconds(10), false, true,
            TestContext.Current.CancellationToken);

        Assert.Equal(FfmpegMediaVerificationStatus.Missing, result.Status);
        Assert.Empty(runner.Operations);
    }

    [Fact]
    public async Task VerifyPropagatesCancellation()
    {
        using var cancellation = new CancellationTokenSource();
        var runner = new VerificationProcessRunner(string.Empty)
        {
            OnRun = _ => cancellation.Cancel()
        };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new FfmpegMediaValidator(runner).VerifyAsync(
                _mediaFile, TimeSpan.FromSeconds(10), false, true, cancellation.Token));
    }

    public void Dispose()
    {
        File.Delete(_mediaFile);
        GC.SuppressFinalize(this);
    }

    private sealed class ProbeProcessRunner : IFfmpegProcessRunner
    {
        private readonly string _probeJson;
        private readonly int _decodedFrames;
        private readonly TimeSpan? _decodableThrough;

        public ProbeProcessRunner(
            string probeJson,
            int decodedFrames = 1,
            TimeSpan? decodableThrough = null)
        {
            _probeJson = probeJson;
            _decodedFrames = decodedFrames;
            _decodableThrough = decodableThrough;
        }

        public List<TimeSpan> SeekPositions { get; } = [];

        public Task<FfmpegProcessResult> RunAsync(
            FfmpegCommand command,
            TimeSpan timeout,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (command.Operation == "probe-media")
            {
                return Task.FromResult(new FfmpegProcessResult(true, 0, _probeJson, string.Empty, false));
            }

            var seekIndex = command.Arguments.ToList().IndexOf("-ss");
            Assert.True(seekIndex >= 0);
            var seekPosition = TimeSpan.FromSeconds(double.Parse(
                command.Arguments[seekIndex + 1],
                CultureInfo.InvariantCulture));
            SeekPositions.Add(seekPosition);
            var decodedFrames = _decodableThrough is null || seekPosition <= _decodableThrough
                ? _decodedFrames
                : 0;
            return Task.FromResult(new FfmpegProcessResult(
                true,
                0,
                $"frame={decodedFrames}",
                string.Empty,
                false));
        }
    }

    private sealed class RequiredStreamProcessRunner(
        bool canDecodeAudio,
        bool canDecodeVideo) : IFfmpegProcessRunner
    {
        public List<string> Operations { get; } = [];

        public Task<FfmpegProcessResult> RunAsync(
            FfmpegCommand command,
            TimeSpan timeout,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Operations.Add(command.Operation);
            var canDecode = command.Operation switch
            {
                "decode-required-audio" => canDecodeAudio,
                "decode-required-video" => canDecodeVideo,
                _ => throw new InvalidOperationException($"Unexpected operation: {command.Operation}")
            };
            return Task.FromResult(new FfmpegProcessResult(
                true,
                0,
                $"out_time_us={(canDecode ? 23_220 : 0)}",
                string.Empty,
                false));
        }
    }

    private sealed class VerificationProcessRunner(string probeJson) : IFfmpegProcessRunner
    {
        public List<string> Operations { get; } = [];

        public List<TimeSpan> SamplePositions { get; } = [];

        public FfmpegProcessResult? ProbeResult { get; init; }

        public Action<CancellationToken>? OnRun { get; init; }

        public Task<FfmpegProcessResult> RunAsync(
            FfmpegCommand command,
            TimeSpan timeout,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Operations.Add(command.Operation);
            OnRun?.Invoke(cancellationToken);
            if (command.Operation == "probe-media")
            {
                return Task.FromResult(ProbeResult ??
                    new FfmpegProcessResult(true, 0, probeJson, string.Empty, false));
            }

            var seekIndex = command.Arguments.ToList().IndexOf("-ss");
            Assert.True(seekIndex >= 0);
            SamplePositions.Add(TimeSpan.FromSeconds(double.Parse(
                command.Arguments[seekIndex + 1], CultureInfo.InvariantCulture)));
            return Task.FromResult(new FfmpegProcessResult(
                true, 0, "out_time_us=1000000", string.Empty, false));
        }
    }
}
