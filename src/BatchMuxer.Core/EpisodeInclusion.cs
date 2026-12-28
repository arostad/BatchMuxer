namespace BatchMuxer.Core;

/// <summary>Filters the Input Episode Files list down to the episodes checked for the current multiplex job.</summary>
public static class EpisodeInclusion
{
    /// <summary>Returns the included episodes in their original list order.</summary>
    public static List<T> IncludedInOrder<T>(IEnumerable<T> episodes, Func<T, bool> isIncluded)
    {
        ArgumentNullException.ThrowIfNull(episodes);
        ArgumentNullException.ThrowIfNull(isIncluded);
        return episodes.Where(isIncluded).ToList();
    }
}
