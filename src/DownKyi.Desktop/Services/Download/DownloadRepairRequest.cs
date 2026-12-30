using System;
using System.IO;
using DownKyi.Core.BiliApi.BiliUtils;
using DownKyi.Domain.Downloads;

namespace DownKyi.Services.Download;

internal sealed record DownloadRepairRequest(string Source, string Directory, bool VerifyOnly = false)
{
    internal const string Command = "--repair-download";

    public static DownloadRepairRequest? Parse(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        if (args is not [Command, var source, "--output", var directory, ..]
            || (args.Length != 4 && args is not [_, _, _, _, "--verify-only"])
            || !IsVideo(source) || !Path.IsPathFullyQualified(directory))
        {
            return null;
        }

        return new DownloadRepairRequest(source, directory, args.Length == 5);
    }

    public static bool IsVideo(string source) =>
        ParseEntrance.GetBvId(source).Length > 0 || ParseEntrance.GetAvId(source) > 0;

    public bool Includes(DownloadTask task)
    {
        var media = task.Metadata.Media;
        var bvid = ParseEntrance.GetBvId(Source);
        return (bvid.Length > 0
                ? string.Equals(bvid, media.Bvid, StringComparison.Ordinal)
                : ParseEntrance.GetAvId(Source) == media.Avid)
            && ContainsPath(task.Output.BasePath);
    }

    public bool ContainsPath(string path)
    {
        var relative = Path.GetRelativePath(Directory, path);
        return !Path.IsPathRooted(relative) && relative is not (".." or ".")
            && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }
}
