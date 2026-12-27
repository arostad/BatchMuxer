using System.Text;
using System.Text.RegularExpressions;

namespace BatchMuxer.Core;

public sealed class EpisodeSource
{
    public required string InputPath { get; init; }

    /// <summary>Release folder name (the episode's subfolder), or the file name without extension when the MKV sits in the dropped root.</summary>
    public required string ReleaseName { get; init; }

    public int? Season { get; init; }
    public int? Episode { get; init; }
}

public sealed class SeasonScan
{
    public required string DroppedRoot { get; init; }
    public required IReadOnlyList<EpisodeSource> Episodes { get; init; }
}

public static partial class ReleaseInfoWriter
{
    public const string FileName = "Release Info.txt";
    public const string MuxedFolderName = "MUXED";

    [GeneratedRegex(@"S(\d{1,2})E(\d{1,3})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex EpisodePattern();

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
        var m = EpisodePattern().Match(releaseName);
        if (!m.Success)
        {
            m = EpisodePattern().Match(Path.GetFileName(mkv));
        }

        return new EpisodeSource
        {
            InputPath = mkv,
            ReleaseName = releaseName,
            Season = m.Success ? int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : null,
            Episode = m.Success ? int.Parse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture) : null,
        };
    }

    /// <summary>One release folder name per line, CRLF, no trailing newline (matches the example file).</summary>
    public static string BuildContent(IEnumerable<EpisodeSource> episodes)
    {
        ArgumentNullException.ThrowIfNull(episodes);
        return string.Join("\r\n", episodes.Select(e => e.ReleaseName));
    }

    public static string SeasonOutputDirectory(string droppedRoot, OutputNamingConfig naming, int season)
    {
        ArgumentNullException.ThrowIfNull(naming);
        return Path.Combine(droppedRoot, MuxedFolderName, naming.ShowFolderName, naming.SeasonFolderName(season));
    }

    public static string EpisodeOutputPath(string droppedRoot, OutputNamingConfig naming, int season, int episode) =>
        Path.Combine(SeasonOutputDirectory(droppedRoot, naming, season), naming.EpisodeFileName(season, episode));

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
