using System.Globalization;
using System.Text.RegularExpressions;

namespace BatchMuxer.Core;

/// <summary>Show title and optional year guessed from a dropped folder or release names.</summary>
public sealed record DetectedShowTitle(string Title, int? Year);

/// <summary>Guesses the show title (and any year written in the name) from folder and release names.</summary>
public static partial class ShowTitleDetector
{
    [GeneratedRegex(@"[Ss]\d{1,2}[Ee]\d{1,3}", RegexOptions.CultureInvariant)]
    private static partial Regex EpisodeToken();

    [GeneratedRegex(@"(?<![A-Za-z0-9])(?:season|series|s)\s*\.?\s*\d{1,2}(?![0-9Ee])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SeasonToken();

    [GeneratedRegex(@"[\(\[]\s*((?:19|20)\d{2})(?:\s*[-–]\s*(?:(?:19|20)\d{2})?)?\s*[\)\]]", RegexOptions.CultureInvariant)]
    private static partial Regex BracketYear();

    [GeneratedRegex(@"(?<![\d])((?:19|20)\d{2})(?![\d])", RegexOptions.CultureInvariant)]
    private static partial Regex BareYear();

    [GeneratedRegex(@"[\(\[][^\)\]]*[\)\]]", RegexOptions.CultureInvariant)]
    private static partial Regex BracketGroup();

    [GeneratedRegex(
        @"(?<![A-Za-z0-9])(?:\d{3,4}p|4k|uhd|hdr10?|dv|sdr|bluray|blu-ray|bdrip|brrip|web-?dl|webrip|web|hdtv|dvdrip|remux|x264|x265|h\.?264|h\.?265|hevc|avc|aac|ac3|eac3|dts(?:-hd)?|truehd|atmos|ddp?\d?(?:\.\d)?|complete|proper|repack)(?![A-Za-z0-9])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ReleaseTag();

    /// <summary>
    /// Picks the show title from the dropped folder name, then its parent folder (when the dropped folder is just
    /// "Season 03"), then the episode release names. Returns null when no title can be guessed.
    /// </summary>
    public static DetectedShowTitle? Detect(string droppedRoot, IEnumerable<string> releaseNames)
    {
        ArgumentNullException.ThrowIfNull(releaseNames);
        var root = (droppedRoot ?? string.Empty).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var folder = Path.GetFileName(root);
        var parent = Path.GetFileName(Path.GetDirectoryName(root) ?? string.Empty);

        var fromFolder = Parse(folder);
        var names = releaseNames.ToList();
        if (fromFolder is not null)
        {
            // A generic container folder (e.g. "ScratchDisk") is not the show: when the episode release names
            // agree on a different title and none of them mentions the folder title, trust the release names.
            // Only release names that start with the show title ("Seinfeld S03E01 ...") count; "S01E01 Something"
            // names the episode, not the show.
            var releaseTitle = MajorityReleaseTitle(names.Where(TitleComesBeforeEpisodeToken));
            if (releaseTitle is not null
                && !SameTitle(releaseTitle.Title, fromFolder.Title)
                && !names.Any(n => ImdbYearLookup.NormalizeTitle(n).Contains(ImdbYearLookup.NormalizeTitle(fromFolder.Title), StringComparison.Ordinal)))
            {
                return new DetectedShowTitle(releaseTitle.Title, fromFolder.Year ?? releaseTitle.Year);
            }

            return fromFolder;
        }

        var fromParent = Parse(parent);
        if (fromParent is not null)
        {
            return fromParent;
        }

        var fromReleases = MajorityReleaseTitle(names);
        if (fromReleases is null)
        {
            return null;
        }

        return new DetectedShowTitle(fromReleases.Title, fromReleases.Year ?? fromFolder?.Year ?? fromParent?.Year);
    }

    private static DetectedShowTitle? MajorityReleaseTitle(IEnumerable<string> releaseNames)
    {
        var guesses = releaseNames.Select(Parse).Where(g => g is not null).Select(g => g!).ToList();
        if (guesses.Count == 0)
        {
            return null;
        }

        var best = guesses
            .GroupBy(g => ImdbYearLookup.NormalizeTitle(g.Title), StringComparer.Ordinal)
            .OrderByDescending(g => g.Count())
            .First();
        return new DetectedShowTitle(best.First().Title, best.Select(g => g.Year).FirstOrDefault(y => y is not null));
    }

    private static bool TitleComesBeforeEpisodeToken(string name)
    {
        var text = (name ?? string.Empty).Replace('_', ' ').Replace('.', ' ').TrimStart();
        var ep = EpisodeToken().Match(text);
        return ep.Success && ep.Index > 0 && HasLetters(CleanTitle(text[..ep.Index]));
    }

    private static bool SameTitle(string a, string b) =>
        string.Equals(ImdbYearLookup.NormalizeTitle(a), ImdbYearLookup.NormalizeTitle(b), StringComparison.Ordinal);

    /// <summary>Parses one folder or release name. Null when nothing title-like remains.</summary>
    public static DetectedShowTitle? Parse(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        var text = name.Replace('_', ' ');
        if (!text.Contains(' ', StringComparison.Ordinal) && text.Contains('.', StringComparison.Ordinal))
        {
            text = text.Replace('.', ' ');
        }

        int? year = null;
        var bracket = BracketYear().Match(text);
        if (bracket.Success)
        {
            year = int.Parse(bracket.Groups[1].Value, CultureInfo.InvariantCulture);
        }

        // "S03E01 Title" -> drop the leading episode token; "Show S03E01 Title" -> keep the part before it.
        var ep = EpisodeToken().Match(text);
        if (ep.Success)
        {
            var before = text[..ep.Index];
            if (HasLetters(CleanTitle(before)))
            {
                text = before;
            }
            else
            {
                var rest = text[(ep.Index + ep.Length)..];
                var next = EpisodeToken().Match(rest);
                text = next.Success && HasLetters(CleanTitle(rest[..next.Index])) ? rest[..next.Index] : rest;
            }
        }

        var season = SeasonToken().Match(text);
        if (season.Success)
        {
            var before = text[..season.Index];
            text = HasLetters(CleanTitle(before)) ? before : text[(season.Index + season.Length)..];
        }

        if (year is null)
        {
            var bare = BareYear().Match(text);
            if (bare.Success && bare.Index > 0)
            {
                year = int.Parse(bare.Groups[1].Value, CultureInfo.InvariantCulture);
                text = text.Remove(bare.Index, bare.Length);
            }
        }

        var title = CleanTitle(text);
        return HasLetters(title) ? new DetectedShowTitle(title, year) : null;
    }

    private static string CleanTitle(string text)
    {
        var t = BracketGroup().Replace(text, " ");
        t = ReleaseTag().Replace(t, " ");
        t = t.Replace('.', ' ');
        t = Regex.Replace(t, @"\s+", " ").Trim();
        return t.Trim(' ', '-', '–', ',', ';', ':');
    }

    private static bool HasLetters(string text) => text.Any(char.IsLetter);
}
