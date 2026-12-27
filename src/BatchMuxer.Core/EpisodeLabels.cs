using System.Globalization;
using System.Text.RegularExpressions;

namespace BatchMuxer.Core;

/// <summary>Episode labels for the episode list and the warnings/errors details.</summary>
public static partial class EpisodeLabels
{
    /// <summary>
    /// "SxxExx" plus the release name, unless the release name already contains that SxxExx token.
    /// Release name alone when season or episode is unknown.
    /// </summary>
    public static string Format(int? season, int? episode, string releaseName, string separator = " ") =>
        Format(season, episode, null, releaseName, separator);

    /// <summary>
    /// "SxxExx" (or "SxxExx&amp;Exx" for a double episode) plus the release name, unless the release name already
    /// contains that episode token in any of its spellings (S03E17-E18, S03E17&amp;E18, S03E17-18, S03E17E18, ...).
    /// </summary>
    public static string Format(int? season, int? episode, int? episodeEnd, string releaseName, string separator = " ")
    {
        releaseName ??= string.Empty;
        if (season is not int s || episode is not int e)
        {
            return releaseName;
        }

        var token = EpisodeNumberParser.Token(s, e, episodeEnd);
        var present = episodeEnd is int end && end > e
            ? DoubleTokenPattern(s, e, end).IsMatch(releaseName)
            : ContainsToken(releaseName, token);
        return present ? releaseName : $"{token}{separator}{releaseName}";
    }

    private static Regex DoubleTokenPattern(int season, int episode, int end)
    {
        var pattern = string.Create(
            CultureInfo.InvariantCulture,
            $@"(?<![A-Za-z0-9])S0*{season}[ ._-]?E0*{episode}(?:\s*[-–&+]\s*E?|\s*E)0*{end}(?![0-9])");
        return new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    }

    private static bool ContainsToken(string text, string token)
    {
        var index = 0;
        while ((index = text.IndexOf(token, index, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            var end = index + token.Length;
            var beforeOk = index == 0 || !char.IsLetterOrDigit(text[index - 1]);
            var afterOk = end >= text.Length || !char.IsLetterOrDigit(text[end]);
            if (beforeOk && afterOk)
            {
                return true;
            }

            index++;
        }

        return false;
    }
}
