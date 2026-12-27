using System.Globalization;
using System.Text.RegularExpressions;

namespace BatchMuxer.Core;

/// <summary>One loaded episode's inputs for quality-tag detection.</summary>
/// <param name="Probe">mkvmerge identification, or null when the file could not be read.</param>
/// <param name="ReleaseName">Release folder or file name.</param>
public readonly record struct QualityTagSource(MkvIdentification? Probe, string ReleaseName);

/// <summary>
/// Works out the output quality tag ("4k", "1080p", ...) from the video track's actual pixel dimensions,
/// falling back to season release names only when the dimensions are missing or unparseable.
/// </summary>
public static partial class QualityTagDetector
{
    [GeneratedRegex(
        @"(?<![A-Za-z0-9])(?:(?<uhd>2160p|4k|uhd)|(?<hd>1080p|1080i|720p)|(?<sd>576p|576i|480p|480i))(?![A-Za-z0-9])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex QualityToken();

    /// <summary>
    /// Maps pixel dimensions ("3840x2160") to a standard tag. Cropped widescreen keeps its class:
    /// 3840x1600 is "4k" and 1920x800 is "1080p". Returns null when missing, unparseable, or smaller than 480 lines.
    /// </summary>
    public static string? FromPixelDimensions(string? pixelDimensions)
    {
        if (string.IsNullOrWhiteSpace(pixelDimensions))
        {
            return null;
        }

        var parts = pixelDimensions.Trim().Split('x', 'X');
        if (parts.Length != 2
            || !int.TryParse(parts[0].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var width)
            || !int.TryParse(parts[1].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var height)
            || width <= 0
            || height <= 0)
        {
            return null;
        }

        if (width >= 3840 || height >= 2160) return "4k";
        if (width >= 1920 || height >= 1080) return "1080p";
        if (width >= 1280 || height >= 720) return "720p";
        if (height >= 576) return "576p";
        if (height >= 480) return "480p";
        return null;
    }

    /// <summary>Tag from the first video track's pixel dimensions, or null when there is no usable video size.</summary>
    public static string? FromProbe(MkvIdentification? probe)
    {
        var video = probe?.Tracks.FirstOrDefault(t => t.IsVideo);
        return FromPixelDimensions(video?.Properties.PixelDimensions);
    }

    /// <summary>
    /// Automatic tag for one episode: its video resolution when known, otherwise the quality named in its
    /// release name, otherwise the quality named in the dropped folder (or its parent).
    /// </summary>
    public static string? AutomaticEpisodeTag(string? droppedRoot, MkvIdentification? probe, string? releaseName) =>
        FromProbe(probe) ?? DetectOne(releaseName) ?? FolderTag(droppedRoot);

    /// <summary>
    /// Tag for the Quality tag box after a season loads: the shared automatic tag when every episode resolves to
    /// the same tag, otherwise null (mixed resolutions, or nothing known), so each episode uses its own tag.
    /// </summary>
    public static string? SharedSeasonTag(string? droppedRoot, IEnumerable<QualityTagSource> episodes)
    {
        ArgumentNullException.ThrowIfNull(episodes);
        var tags = episodes.Select(e => AutomaticEpisodeTag(droppedRoot, e.Probe, e.ReleaseName)).ToList();
        if (tags.Count == 0)
        {
            return FolderTag(droppedRoot);
        }

        return tags.All(t => t is not null) && tags.Distinct(StringComparer.Ordinal).Count() == 1 ? tags[0] : null;
    }

    /// <summary>
    /// Tag written to one episode's output name. A non-blank Quality tag box (auto-filled or typed by the user)
    /// applies to every episode. A blank box means each episode uses its own automatic tag, unless the user
    /// cleared the box, which means no tag.
    /// </summary>
    public static string EffectiveEpisodeTag(
        string? boxTag,
        bool clearedByUser,
        string? droppedRoot,
        MkvIdentification? probe,
        string? releaseName)
    {
        if (!string.IsNullOrWhiteSpace(boxTag))
        {
            return boxTag.Trim();
        }

        return clearedByUser ? string.Empty : AutomaticEpisodeTag(droppedRoot, probe, releaseName) ?? string.Empty;
    }

    /// <summary>
    /// Returns the quality tag when the season is unambiguous: every episode release name that names a quality
    /// agrees on the same tag. When no episode names a quality, the dropped folder (then its parent) is used.
    /// Returns null when nothing names a quality or the episodes disagree. 2160p, 4K, and UHD map to "4k".
    /// </summary>
    public static string? Detect(string? droppedRoot, IEnumerable<string> releaseNames)
    {
        ArgumentNullException.ThrowIfNull(releaseNames);

        var tags = releaseNames.Select(DetectOne).Where(t => t is not null).Distinct(StringComparer.Ordinal).ToList();
        if (tags.Count == 1)
        {
            return tags[0];
        }

        if (tags.Count > 1 || string.IsNullOrWhiteSpace(droppedRoot))
        {
            return null;
        }

        return FolderTag(droppedRoot);
    }

    private static string? FolderTag(string? droppedRoot)
    {
        if (string.IsNullOrWhiteSpace(droppedRoot))
        {
            return null;
        }

        var root = droppedRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return DetectOne(Path.GetFileName(root))
            ?? DetectOne(Path.GetFileName(Path.GetDirectoryName(root) ?? string.Empty));
    }

    /// <summary>Quality tag named in one folder or release name, or null when none (or conflicting ones) appear.</summary>
    public static string? DetectOne(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        var text = name.Replace('_', ' ').Replace('.', ' ');
        string? found = null;
        foreach (Match m in QualityToken().Matches(text))
        {
            var tag = m.Groups["uhd"].Success ? "4k" : m.Value.ToLowerInvariant();
            if (found is not null && !string.Equals(found, tag, StringComparison.Ordinal))
            {
                return null;
            }

            found = tag;
        }

        return found;
    }
}
