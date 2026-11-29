using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Serialization;
using DownKyi.Core.Settings;

namespace DownKyi.Services.Watch;

internal sealed record WatchRoomPlaylist
{
    public long Revision { get; init; }
    public bool Autoplay { get; init; } = true;
    public IReadOnlyList<WatchPlaylistEntry> Items { get; init; } = [];
    public WatchPlaylistEntry? Current { get; init; }
    public bool Finished { get; init; }
}

internal sealed record WatchPlaylistEntry(
    WatchRoomMedia Media, string Title,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? DurationSeconds = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Cover = null)
{
    public const int Capacity = 20;
    private const long MaxSafeIdentifier = 9_007_199_254_740_991;

    [JsonIgnore]
    public string DurationLabel => DurationSeconds is > 0 and <= 86400
        ? TimeSpan.FromSeconds(DurationSeconds.Value).ToString(
            DurationSeconds.Value >= 3600 ? @"h\:mm\:ss" : @"mm\:ss", CultureInfo.InvariantCulture)
        : string.Empty;

    public static bool SameIdentity(WatchRoomMedia left, WatchRoomMedia right)
    {
        if (left.EpisodeId > 0 || right.EpisodeId > 0) return left.EpisodeId > 0 && left.EpisodeId == right.EpisodeId;
        if (left.Cid > 0 || right.Cid > 0) return left.Cid > 0 && left.Cid == right.Cid;
        if (left.Bvid is not null || right.Bvid is not null) return left.Bvid is not null && left.Bvid == right.Bvid;
        return left.Aid > 0 && left.Aid == right.Aid;
    }

    public static WatchPlaylistEntry? Create(WatchRoomMedia media, string? title, double? seconds, string? cover)
    {
        var bvid = media.Bvid;
        if (bvid is null || bvid.Length != 12 || !bvid.StartsWith("BV", StringComparison.Ordinal)
            || !bvid.All(char.IsAsciiLetterOrDigit)) bvid = null;
        var normalized = new WatchRoomMedia
        {
            EpisodeId = SafeIdentifier(media.EpisodeId),
            Aid = SafeIdentifier(media.Aid),
            Bvid = bvid,
            Cid = SafeIdentifier(media.Cid)
        };
        if (normalized.EpisodeId <= 0 && normalized.Aid <= 0 && normalized.Bvid is null) return null;
        var name = new string((title ?? string.Empty).Where(character => !char.IsControl(character)).ToArray()).Trim();
        if (name.Length == 0) name = "未命名视频";
        if (name.Length > 80) name = name[..(char.IsHighSurrogate(name[79]) ? 79 : 80)];
        return new WatchPlaylistEntry(normalized, name, seconds is > 0 and <= 86400 ? seconds : null,
            NormalizeCover(cover));
    }

    private static long SafeIdentifier(long value) => value is > 0 and <= MaxSafeIdentifier ? value : 0;

    private static string? NormalizeCover(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        if (value.StartsWith("//", StringComparison.Ordinal)) value = $"https:{value}";
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps
            || !uri.IsDefaultPort || uri.UserInfo.Length != 0
            || !(uri.Host.EndsWith(".hdslb.com", StringComparison.Ordinal)
                || uri.Host.EndsWith(".biliimg.com", StringComparison.Ordinal))
            || uri.AbsolutePath.Length <= 1) return null;
        var result = $"https://{uri.IdnHost}{uri.AbsolutePath}";
        return result.Length <= 192 && result.All(char.IsAscii) ? result : null;
    }

    public static WatchPlaylistEntry? FromDraft(WatchPlaylistDraftItem item)
        => Create(new WatchRoomMedia { EpisodeId = item.EpisodeId, Aid = item.Aid, Bvid = item.Bvid, Cid = item.Cid },
            item.Title, item.DurationSeconds, item.Cover);

    public WatchPlaylistDraftItem ToDraft() => new(Media.EpisodeId, Media.Aid, Media.Bvid, Media.Cid,
        Title, DurationSeconds, Cover);
}
