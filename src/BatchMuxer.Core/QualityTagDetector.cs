using System.Text.RegularExpressions;

namespace BatchMuxer.Core;

/// <summary>Guesses the output quality tag ("4k", "1080p", ...) from season release names.</summary>
public static partial class QualityTagDetector
{
    [GeneratedRegex(
        @"(?<![A-Za-z0-9])(?:(?<uhd>2160p|4k|uhd)|(?<hd>1080p|1080i|720p)|(?<sd>576p|576i|480p|480i))(?![A-Za-z0-9])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex QualityToken();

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
