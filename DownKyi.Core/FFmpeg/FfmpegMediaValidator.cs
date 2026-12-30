using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DownKyi.Core.FFmpeg;

public enum FfmpegMediaVerificationStatus
{
    Valid,
    Missing,
    Corrupt,
    Indeterminate
}

public sealed record FfmpegMediaVerificationResult(
    FfmpegMediaVerificationStatus Status,
    TimeSpan? ActualDuration,
    string? FailureReason);

internal sealed record FfmpegMediaValidationResult(
    bool IsValid,
    TimeSpan Duration,
    string? FailureReason)
{
    public static FfmpegMediaValidationResult Failure(string reason)
    {
        return new FfmpegMediaValidationResult(false, TimeSpan.Zero, reason);
    }
}

internal interface IFfmpegMediaValidator
{
    Task<FfmpegMediaValidationResult> ValidateAsync(
        string mediaFile,
        TimeSpan expectedDuration,
        CancellationToken cancellationToken = default);
}

internal sealed class FfmpegMediaValidator : IFfmpegMediaValidator
{
    private static readonly TimeSpan ProcessTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan TailSeekSafetyOffset = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan MinimumDurationTolerance = TimeSpan.FromSeconds(2);
    private const double RelativeDurationTolerance = 0.02;
    private readonly IFfmpegProcessRunner _processRunner;

    public FfmpegMediaValidator(IFfmpegProcessRunner processRunner)
    {
        _processRunner = processRunner ?? throw new ArgumentNullException(nameof(processRunner));
    }

    public async Task<FfmpegMediaValidationResult> ValidateAsync(
        string mediaFile,
        TimeSpan expectedDuration,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mediaFile);
        if (!File.Exists(mediaFile) || new FileInfo(mediaFile).Length == 0)
        {
            return FfmpegMediaValidationResult.Failure("Output file is missing or empty.");
        }

        if (expectedDuration <= TimeSpan.Zero)
        {
            return FfmpegMediaValidationResult.Failure("Expected source duration is missing or invalid.");
        }

        var (document, probeFailure) = await ProbeAsync(mediaFile, cancellationToken)
            .ConfigureAwait(false);
        if (probeFailure != null)
        {
            return FfmpegMediaValidationResult.Failure(probeFailure);
        }

        if (!HasStream(document, "video"))
        {
            return FfmpegMediaValidationResult.Failure("Output has no video stream.");
        }

        if (!double.TryParse(
                document!.Format?.Duration,
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out var durationSeconds) ||
            !double.IsFinite(durationSeconds) ||
            durationSeconds <= 0)
        {
            return FfmpegMediaValidationResult.Failure("Output duration is missing or invalid.");
        }

        var duration = TimeSpan.FromSeconds(durationSeconds);
        foreach (var position in GetSeekPositions(expectedDuration))
        {
            var decode = await _processRunner
                .RunAsync(FfmpegCommandFactory.BuildSeekDecode(mediaFile, position), ProcessTimeout, cancellationToken)
                .ConfigureAwait(false);
            if (!decode.Succeeded || !DecodedAtLeastOneFrame(decode.StandardOutput))
            {
                return FfmpegMediaValidationResult.Failure("Output cannot decode after seeking.");
            }
        }

        return new FfmpegMediaValidationResult(true, duration, null);
    }

    public async Task<bool> ValidateRequiredStreamsAsync(
        string mediaFile,
        bool requireAudio,
        bool requireVideo,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mediaFile);
        if (!File.Exists(mediaFile) || new FileInfo(mediaFile).Length == 0)
        {
            return false;
        }

        if (requireAudio && !await CanDecodeRequiredStreamAsync(
                mediaFile,
                FfmpegMediaStreamKind.Audio,
                cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        return !requireVideo || await CanDecodeRequiredStreamAsync(
                mediaFile,
                FfmpegMediaStreamKind.Video,
                cancellationToken).ConfigureAwait(false);
    }

    public async Task<FfmpegMediaVerificationResult> VerifyAsync(
        string mediaFile,
        TimeSpan expectedDuration,
        bool requireAudio,
        bool requireVideo,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mediaFile);
        cancellationToken.ThrowIfCancellationRequested();
        if (expectedDuration <= TimeSpan.Zero)
        {
            return Result(FfmpegMediaVerificationStatus.Indeterminate, null,
                "Expected duration is missing or invalid.");
        }

        var fileState = CheckReadableFile(mediaFile, out var fileFailure);
        if (fileState == FfmpegMediaVerificationStatus.Missing)
        {
            return Result(fileState, null, fileFailure);
        }

        if (fileState == FfmpegMediaVerificationStatus.Indeterminate)
        {
            return Result(fileState, null, fileFailure);
        }

        var probe = await _processRunner
            .RunAsync(FfmpegCommandFactory.BuildProbe(mediaFile), ProcessTimeout, cancellationToken)
            .ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        if (!probe.Succeeded)
        {
            return ClassifyProcessFailure(probe, "ffprobe could not inspect the media file.");
        }

        FfprobeDocument? document;
        try
        {
            document = JsonSerializer.Deserialize(
                probe.StandardOutput,
                FfprobeJsonContext.Default.FfprobeDocument);
        }
        catch (JsonException)
        {
            return Result(FfmpegMediaVerificationStatus.Corrupt, null,
                "ffprobe returned malformed media metadata.");
        }

        if (document == null)
        {
            return Result(FfmpegMediaVerificationStatus.Corrupt, null,
                "ffprobe returned no media metadata.");
        }

        if ((requireAudio && !HasStream(document, "audio"))
            || (requireVideo && !HasStream(document, "video")))
        {
            return Result(FfmpegMediaVerificationStatus.Corrupt, null,
                "A required media stream is missing.");
        }

        if (!double.TryParse(document.Format?.Duration, NumberStyles.Float,
                CultureInfo.InvariantCulture, out var seconds)
            || !double.IsFinite(seconds) || seconds <= 0
            || seconds > TimeSpan.MaxValue.TotalSeconds)
        {
            return Result(FfmpegMediaVerificationStatus.Corrupt, null,
                "Media duration is missing or invalid.");
        }

        var actualDuration = TimeSpan.FromSeconds(seconds);
        var tolerance = TimeSpan.FromTicks(Math.Max(
            MinimumDurationTolerance.Ticks,
            (long)(expectedDuration.Ticks * RelativeDurationTolerance)));
        if ((actualDuration - expectedDuration).Duration() > tolerance)
        {
            return Result(FfmpegMediaVerificationStatus.Corrupt, actualDuration,
                "Media duration differs from the expected duration.");
        }

        var samplePositions = GetSeekPositions(actualDuration).Distinct().ToArray();
        foreach (var stream in GetRequiredStreams(requireAudio, requireVideo))
        {
            foreach (var position in samplePositions)
            {
                var decoded = await _processRunner.RunAsync(
                    FfmpegCommandFactory.BuildSampleDecode(mediaFile, stream, position),
                    ProcessTimeout,
                    cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                if (!decoded.Succeeded)
                {
                    return ClassifyProcessFailure(decoded,
                        $"The {stream} stream could not be sampled.", actualDuration);
                }

                if (!DecodedPositiveDuration(decoded.StandardOutput))
                {
                    return Result(FfmpegMediaVerificationStatus.Corrupt, actualDuration,
                        $"The {stream} stream has no decodable sample.");
                }
            }
        }

        return Result(FfmpegMediaVerificationStatus.Valid, actualDuration, null);
    }

    private static FfmpegMediaVerificationStatus CheckReadableFile(
        string mediaFile,
        out string failureReason)
    {
        try
        {
            using var stream = new FileStream(mediaFile, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length == 0)
            {
                failureReason = "Media file is empty.";
                return FfmpegMediaVerificationStatus.Corrupt;
            }

            failureReason = string.Empty;
            return FfmpegMediaVerificationStatus.Valid;
        }
        catch (FileNotFoundException)
        {
            failureReason = "Media file is missing.";
            return FfmpegMediaVerificationStatus.Missing;
        }
        catch (DirectoryNotFoundException)
        {
            failureReason = "Media file is missing.";
            return FfmpegMediaVerificationStatus.Missing;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
            or ArgumentException or NotSupportedException)
        {
            failureReason = "Media file cannot be read for verification.";
            return FfmpegMediaVerificationStatus.Indeterminate;
        }
    }

    private static FfmpegMediaVerificationResult ClassifyProcessFailure(
        FfmpegProcessResult process,
        string reason,
        TimeSpan? actualDuration = null)
    {
        if (!process.ProcessStarted || process.TimedOut || LooksLikeAccessFailure(process.StandardError))
        {
            return Result(FfmpegMediaVerificationStatus.Indeterminate, actualDuration, reason);
        }

        return Result(FfmpegMediaVerificationStatus.Corrupt, actualDuration, reason);
    }

    private static bool LooksLikeAccessFailure(string error) =>
        error.Contains("permission denied", StringComparison.OrdinalIgnoreCase)
        || error.Contains("access is denied", StringComparison.OrdinalIgnoreCase)
        || error.Contains("sharing violation", StringComparison.OrdinalIgnoreCase)
        || error.Contains("resource temporarily unavailable", StringComparison.OrdinalIgnoreCase);

    private static IEnumerable<FfmpegMediaStreamKind> GetRequiredStreams(
        bool requireAudio,
        bool requireVideo)
    {
        if (requireVideo)
        {
            yield return FfmpegMediaStreamKind.Video;
        }

        if (requireAudio)
        {
            yield return FfmpegMediaStreamKind.Audio;
        }
    }

    private static FfmpegMediaVerificationResult Result(
        FfmpegMediaVerificationStatus status,
        TimeSpan? actualDuration,
        string? reason) => new(status, actualDuration, reason);

    internal static IReadOnlyList<TimeSpan> GetSeekPositions(TimeSpan expectedDuration)
    {
        var middle = TimeSpan.FromTicks(expectedDuration.Ticks / 2);
        var tail = expectedDuration > TailSeekSafetyOffset
            ? expectedDuration - TailSeekSafetyOffset
            : TimeSpan.Zero;
        return [TimeSpan.Zero, middle, tail];
    }

    private static bool DecodedAtLeastOneFrame(string progressOutput)
    {
        foreach (var line in progressOutput.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (line.StartsWith("frame=", StringComparison.Ordinal) &&
                int.TryParse(line.AsSpan("frame=".Length), NumberStyles.Integer, CultureInfo.InvariantCulture, out var frames) &&
                frames > 0)
            {
                return true;
            }
        }

        return false;
    }

    private async Task<bool> CanDecodeRequiredStreamAsync(
        string mediaFile,
        FfmpegMediaStreamKind streamKind,
        CancellationToken cancellationToken)
    {
        var decode = await _processRunner
            .RunAsync(
                FfmpegCommandFactory.BuildRequiredStreamDecode(mediaFile, streamKind),
                ProcessTimeout,
                cancellationToken)
            .ConfigureAwait(false);
        return decode.Succeeded && DecodedPositiveDuration(decode.StandardOutput);
    }

    private static bool DecodedPositiveDuration(string progressOutput)
    {
        foreach (var line in progressOutput.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (line.StartsWith("out_time_us=", StringComparison.Ordinal) &&
                long.TryParse(
                    line.AsSpan("out_time_us=".Length),
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out var microseconds) &&
                microseconds > 0)
            {
                return true;
            }
        }

        return false;
    }

    private async Task<(FfprobeDocument? Document, string? FailureReason)> ProbeAsync(
        string mediaFile,
        CancellationToken cancellationToken)
    {
        var probe = await _processRunner
            .RunAsync(FfmpegCommandFactory.BuildProbe(mediaFile), ProcessTimeout, cancellationToken)
            .ConfigureAwait(false);
        if (!probe.Succeeded)
        {
            return (null, "ffprobe could not read the output.");
        }

        try
        {
            return (
                JsonSerializer.Deserialize(
                    probe.StandardOutput,
                    FfprobeJsonContext.Default.FfprobeDocument),
                null);
        }
        catch (JsonException)
        {
            return (null, "ffprobe returned malformed JSON.");
        }
    }

    private static bool HasStream(FfprobeDocument? document, string codecType) =>
        document?.Streams?.Any(stream => string.Equals(
            stream.CodecType,
            codecType,
            StringComparison.OrdinalIgnoreCase)) == true;
}

internal sealed class FfprobeDocument
{
    [JsonPropertyName("streams")]
    public IReadOnlyList<FfprobeStream>? Streams { get; init; }

    [JsonPropertyName("format")]
    public FfprobeFormat? Format { get; init; }
}

internal sealed class FfprobeStream
{
    [JsonPropertyName("codec_type")]
    public string? CodecType { get; init; }
}

internal sealed class FfprobeFormat
{
    [JsonPropertyName("duration")]
    public string? Duration { get; init; }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.Unspecified)]
[JsonSerializable(typeof(FfprobeDocument))]
internal sealed partial class FfprobeJsonContext : JsonSerializerContext;
