namespace BatchMuxer.Core;

/// <summary>
/// Finds episode numbers missing between E01 and the last episode of each season in a loaded folder.
/// Dual/multi episodes (S03E17&amp;E18) cover every number from the first to the last. Files without an episode number are ignored.
/// </summary>
public static class MissingEpisodeDetector
{
    public static IReadOnlyList<string> FindMissing(IEnumerable<EpisodeSource> episodes)
    {
        ArgumentNullException.ThrowIfNull(episodes);
        var missing = new List<string>();
        var groups = episodes
            .Where(e => e.Episode is int)
            .GroupBy(e => e.Season)
            .OrderBy(g => g.Key ?? int.MaxValue);

        foreach (var group in groups)
        {
            var present = new HashSet<int>();
            foreach (var e in group)
            {
                var start = e.Episode!.Value;
                var end = e.EpisodeEnd is int last && last > start ? last : start;
                for (var n = start; n <= end; n++)
                {
                    present.Add(n);
                }
            }

            if (present.Count == 0)
            {
                continue;
            }

            var max = present.Max();
            for (var n = 1; n <= max; n++)
            {
                if (present.Contains(n))
                {
                    continue;
                }

                missing.Add(group.Key is int season
                    ? EpisodeNumberParser.Token(season, n)
                    : $"E{n:00}");
            }
        }

        return missing;
    }

    public static string BuildDialogText(IReadOnlyList<string> missing)
    {
        ArgumentNullException.ThrowIfNull(missing);
        var shown = missing.Take(20).ToList();
        var list = string.Join(", ", shown);
        if (missing.Count > shown.Count)
        {
            list += $", ...and {missing.Count - shown.Count} more";
        }

        var noun = missing.Count == 1 ? "episode is" : "episodes are";
        return $"{missing.Count} {noun} missing between E01 and the last episode:\n\n{list}";
    }
}
