namespace BatchMuxer.Core;

public enum SeasonChapterStatus
{
    /// <summary>No readable episodes, or every readable episode has chapters.</summary>
    AllPresent,

    /// <summary>Some readable episodes have chapters and some do not.</summary>
    Inconsistent,

    /// <summary>No readable episode has chapters.</summary>
    AllMissing,
}

/// <summary>Chapter presence across the readable episodes of a loaded season.</summary>
public sealed record SeasonChapterReport(SeasonChapterStatus Status, int TotalEpisodes, IReadOnlyList<string> MissingEpisodes)
{
    public int WithChapters => TotalEpisodes - MissingEpisodes.Count;

    /// <summary>Dialog text for the inconsistent case, e.g. "3 of 22 episodes have no chapters: S01E02, S01E05, S01E09".</summary>
    public string BuildInconsistentText(int maxListed = 10)
    {
        var shown = MissingEpisodes.Take(maxListed).ToList();
        var list = string.Join(", ", shown);
        if (MissingEpisodes.Count > shown.Count)
        {
            list += $", and {MissingEpisodes.Count - shown.Count} more";
        }

        var verb = MissingEpisodes.Count == 1 ? "has" : "have";
        return $"{MissingEpisodes.Count} of {TotalEpisodes} episodes {verb} no chapters: {list}"
            + "\n\nChapters are not consistent across this season. Drop chapters from every episode so they all match, or keep chapters where they are present?";
    }
}

/// <summary>Classifies whether chapters are present in all, some, or none of a season's episodes.</summary>
public static class SeasonChapterCheck
{
    public static SeasonChapterReport Classify(IEnumerable<(string Label, int ChapterEntries)> episodes)
    {
        ArgumentNullException.ThrowIfNull(episodes);
        var list = episodes.ToList();
        var missing = list.Where(e => e.ChapterEntries <= 0).Select(e => e.Label).ToList();
        var status = list.Count == 0 || missing.Count == 0
            ? SeasonChapterStatus.AllPresent
            : missing.Count == list.Count
                ? SeasonChapterStatus.AllMissing
                : SeasonChapterStatus.Inconsistent;
        return new SeasonChapterReport(status, list.Count, missing);
    }
}
