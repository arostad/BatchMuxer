using System.Globalization;
using System.Text.RegularExpressions;

namespace BatchMuxer.Core;

/// <summary>Season, first episode, and last episode (when the release is a double/multi episode).</summary>
public readonly record struct EpisodeNumbers(int Season, int Episode, int? EpisodeEnd)
{
    public bool IsDoubleEpisode => EpisodeEnd is int end && end > Episode;

    /// <summary>Number of episodes covered: 1 for a single, 2 for S03E17&amp;E18.</summary>
    public int Span => IsDoubleEpisode ? EpisodeEnd!.Value - Episode + 1 : 1;
}

/// <summary>Parses SxxExx and double-episode tokens (S03E17-E18, S03E17&amp;E18, S03E17-18, S03E17&amp;18, S03E17E18).</summary>
public static partial class EpisodeNumberParser
{
    // Multi-episode continuation. With an explicit E before the second number, spaces around the
    // separator are fine (S03E17-E18, S03E17 - E18, S03E17 & E18, S03E17E18). A bare second number only
    // counts when the separator is tight and the number is not followed by a letter (S03E17-18, S03E17&18):
    // "S02E01 - 4k" and "S01E01 - 2 Fast 2 Furious" use " - " before a quality tag or episode title.
    [GeneratedRegex(
        @"(?<![A-Za-z0-9])S(\d{1,2})[ ._-]?E(\d{1,3})(?:(?:\s*[-–&+]\s*E|\s*E)(?<end>\d{1,3})(?![0-9])|[-–&+](?<end>\d{1,3})(?![0-9A-Za-z]))?",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();

    public static EpisodeNumbers? Parse(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        var m = Pattern().Match(text);
        if (!m.Success)
        {
            return null;
        }

        var season = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
        var episode = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
        int? end = null;
        if (m.Groups["end"].Success)
        {
            var candidate = int.Parse(m.Groups["end"].Value, CultureInfo.InvariantCulture);
            if (candidate > episode)
            {
                end = candidate;
            }
        }

        return new EpisodeNumbers(season, episode, end);
    }

    /// <summary>"S03E01" for a single episode, "S03E17&amp;E18" for a double episode.</summary>
    public static string Token(int season, int episode, int? episodeEnd = null)
    {
        var token = string.Create(CultureInfo.InvariantCulture, $"S{season:00}E{episode:00}");
        return episodeEnd is int end && end > episode
            ? token + string.Create(CultureInfo.InvariantCulture, $"&E{end:00}")
            : token;
    }
}
