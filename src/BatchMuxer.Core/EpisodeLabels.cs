using System.Globalization;

namespace BatchMuxer.Core;

/// <summary>Episode labels for the episode list and the warnings/errors details.</summary>
public static class EpisodeLabels
{
    /// <summary>
    /// "SxxExx" plus the release name, unless the release name already contains that SxxExx token.
    /// Release name alone when season or episode is unknown.
    /// </summary>
    public static string Format(int? season, int? episode, string releaseName, string separator = " ")
    {
        releaseName ??= string.Empty;
        if (season is not int s || episode is not int e)
        {
            return releaseName;
        }

        var token = string.Create(CultureInfo.InvariantCulture, $"S{s:00}E{e:00}");
        return ContainsToken(releaseName, token) ? releaseName : $"{token}{separator}{releaseName}";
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
