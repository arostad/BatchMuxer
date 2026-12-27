using System.Text;

namespace BatchMuxer.Core;

public sealed class EpisodeSource
{
    public required string InputPath { get; init; }

    /// <summary>Release folder name (the episode's subfolder), or the file name without extension when the MKV sits in the dropped root.</summary>
    public required string ReleaseName { get; init; }

    public int? Season { get; init; }
    public int? Episode { get; init; }

    /// <summary>Last episode number when this file is a double/multi episode (S03E17-E18 -> 18); otherwise null.</summary>
    public int? EpisodeEnd { get; init; }

    public bool IsDoubleEpisode => Episode is int e && EpisodeEnd is int end && end > e;
}

public sealed class SeasonScan
{
    public required string DroppedRoot { get; init; }
    public required IReadOnlyList<EpisodeSource> Episodes { get; init; }
}

public static class ReleaseInfoWriter
{
    public const string FileName = "Release Info.txt";
    public const string MuxedFolderName = "MUXED";

    /// <summary>
    /// Finds episodes under a dropped season folder. Uses release subfolders that contain an MKV;
    /// if there are none, uses MKV files directly in the root. The MUXED folder is skipped.
    /// </summary>
    public static SeasonScan Scan(string droppedRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(droppedRoot);
        var root = Path.GetFullPath(droppedRoot);
        var episodes = new List<EpisodeSource>();

        foreach (var dir in Directory.EnumerateDirectories(root).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
        {
            var name = Path.GetFileName(dir);
            if (string.Equals(name, MuxedFolderName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var mkv = PickMkv(dir);
            if (mkv is not null)
            {
                episodes.Add(MakeEpisode(mkv, name));
            }
        }

        if (episodes.Count == 0)
        {
            foreach (var mkv in Directory.EnumerateFiles(root, "*.mkv"))
            {
                episodes.Add(MakeEpisode(mkv, Path.GetFileNameWithoutExtension(mkv)));
            }
        }

        var sorted = episodes
            .OrderBy(e => e.Season ?? int.MaxValue)
            .ThenBy(e => e.Episode ?? int.MaxValue)
            .ThenBy(e => e.EpisodeEnd ?? e.Episode ?? int.MaxValue)
            .ThenBy(e => e.ReleaseName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new SeasonScan { DroppedRoot = root, Episodes = sorted };
    }

    private static string? PickMkv(string dir) =>
        Directory.EnumerateFiles(dir, "*.mkv")
            .OrderByDescending(f => new FileInfo(f).Length)
            .FirstOrDefault();

    private static EpisodeSource MakeEpisode(string mkv, string releaseName)
    {
        var n = EpisodeNumberParser.Parse(releaseName) ?? EpisodeNumberParser.Parse(Path.GetFileName(mkv));

        return new EpisodeSource
        {
            InputPath = mkv,
            ReleaseName = releaseName,
            Season = n?.Season,
            Episode = n?.Episode,
            EpisodeEnd = n?.EpisodeEnd,
        };
    }

    /// <summary>One release folder name per line, CRLF, no trailing newline (matches the example file).</summary>
    public static string BuildContent(IEnumerable<EpisodeSource> episodes)
    {
        ArgumentNullException.ThrowIfNull(episodes);
        return string.Join("\r\n", episodes.Select(e => e.ReleaseName));
    }

    /// <summary>
    /// The MUXED folder: &lt;parent of the dropped season folder&gt;\MUXED (one level back, e.g. Y:\S02 -> Y:\MUXED),
    /// or &lt;dropped season folder&gt;\MUXED when the season folder has no parent (a drive root such as Y:\).
    /// With an output folder set: &lt;OutputRootOverride&gt;\MUXED. An override that already ends in MUXED is used as-is (never MUXED\MUXED).
    /// </summary>
    public static string MuxedRoot(string droppedRoot, OutputNamingConfig naming)
    {
        ArgumentNullException.ThrowIfNull(naming);
        var over = naming.OutputRootOverride?.Trim().Trim('"');
        if (string.IsNullOrWhiteSpace(over))
        {
            return Path.Combine(DefaultMuxedBase(droppedRoot), MuxedFolderName);
        }

        var trimmed = over.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (trimmed.Length == 0 || trimmed.EndsWith(':'))
        {
            // Drive root such as "F:\".
            trimmed = over;
        }

        return string.Equals(Path.GetFileName(trimmed), MuxedFolderName, StringComparison.OrdinalIgnoreCase)
            ? trimmed
            : Path.Combine(trimmed, MuxedFolderName);
    }

    /// <summary>Parent of the season folder, or the season folder itself when it is a drive root or has no parent.</summary>
    public static string DefaultMuxedBase(string droppedRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(droppedRoot);
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(droppedRoot));
        var parent = Path.GetDirectoryName(full);
        return string.IsNullOrEmpty(parent) ? full : parent;
    }

    public static string SeasonOutputDirectory(string droppedRoot, OutputNamingConfig naming, int season)
    {
        ArgumentNullException.ThrowIfNull(naming);
        return Path.Combine(MuxedRoot(droppedRoot, naming), naming.ShowFolderName, naming.SeasonFolderName(season));
    }

    public static string EpisodeOutputPath(string droppedRoot, OutputNamingConfig naming, int season, int episode, int? episodeEnd = null) =>
        EpisodeOutputPath(droppedRoot, naming, season, episode, episodeEnd, null);

    /// <summary>Output path using <paramref name="qualityTag"/> for this episode; null uses the naming config's tag.</summary>
    public static string EpisodeOutputPath(string droppedRoot, OutputNamingConfig naming, int season, int episode, int? episodeEnd, string? qualityTag) =>
        Path.Combine(
            SeasonOutputDirectory(droppedRoot, naming, season),
            qualityTag is null
                ? naming.EpisodeFileName(season, episode, episodeEnd)
                : naming.EpisodeFileName(season, episode, episodeEnd, qualityTag));

    public static string ReleaseInfoPath(string droppedRoot, OutputNamingConfig naming, int season) =>
        Path.Combine(SeasonOutputDirectory(droppedRoot, naming, season), FileName);

    public static async Task WriteAsync(string path, IEnumerable<EpisodeSource> episodes, CancellationToken cancellationToken = default)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        await File.WriteAllTextAsync(path, BuildContent(episodes), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), cancellationToken).ConfigureAwait(false);
    }
}
