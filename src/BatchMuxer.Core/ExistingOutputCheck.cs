namespace BatchMuxer.Core;

/// <summary>One planned output file for the pre-mux overlap check.</summary>
public sealed record PlannedEpisodeOutput(string OutputPath, int Season, int Episode, int? EpisodeEnd);

/// <summary>Existing .mkv files in one target season folder that overlap episodes about to be muxed.</summary>
public sealed record SeasonOutputConflict(string SeasonFolder, IReadOnlyList<string> ExistingFiles, IReadOnlyList<string> ConflictingFiles)
{
    public int ExistingMkvCount => ExistingFiles.Count;
}

/// <summary>
/// Before a mux run starts, finds existing .mkv files in the specific target season output folder(s) that cover the
/// same season and episode(s) as a planned output (including dual-episode overlap such as E17 vs E17&amp;E18), or have the
/// exact planned file name. Existing episodes that do not overlap, and sibling season folders, never count.
/// </summary>
public static class ExistingOutputCheck
{
    public static IReadOnlyList<SeasonOutputConflict> FindConflicts(IEnumerable<PlannedEpisodeOutput> planned)
    {
        ArgumentNullException.ThrowIfNull(planned);
        var conflicts = new List<SeasonOutputConflict>();

        foreach (var group in planned
            .Where(p => !string.IsNullOrWhiteSpace(p.OutputPath) && Path.GetDirectoryName(p.OutputPath) is not null)
            .GroupBy(p => Path.GetFullPath(Path.GetDirectoryName(p.OutputPath)!), StringComparer.OrdinalIgnoreCase))
        {
            var folder = group.Key;
            if (!Directory.Exists(folder))
            {
                continue;
            }

            var existing = Directory.EnumerateFiles(folder, "*.mkv", SearchOption.TopDirectoryOnly)
                .Select(Path.GetFileName)
                .Where(n => n is not null)
                .Select(n => n!)
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (existing.Count == 0)
            {
                continue;
            }

            var plannedList = group.ToList();
            var hits = existing.Where(name => plannedList.Any(p => Overlaps(name, p))).ToList();
            if (hits.Count > 0)
            {
                conflicts.Add(new SeasonOutputConflict(folder, existing, hits));
            }
        }

        return conflicts;
    }

    private static bool Overlaps(string existingName, PlannedEpisodeOutput planned)
    {
        if (string.Equals(existingName, Path.GetFileName(planned.OutputPath), StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (EpisodeNumberParser.Parse(existingName) is not { } n || n.Season != planned.Season)
        {
            return false;
        }

        var existingEnd = n.EpisodeEnd is int ee && ee > n.Episode ? ee : n.Episode;
        var plannedEnd = planned.EpisodeEnd is int pe && pe > planned.Episode ? pe : planned.Episode;
        return n.Episode <= plannedEnd && planned.Episode <= existingEnd;
    }

    /// <summary>Dialog text listing the target folder(s), existing count, and conflicting files (first 8, then "...and N more").</summary>
    public static string BuildDialogText(IReadOnlyList<SeasonOutputConflict> conflicts, int cap = 8)
    {
        ArgumentNullException.ThrowIfNull(conflicts);
        var parts = new List<string>();
        foreach (var c in conflicts)
        {
            var lines = c.ConflictingFiles.Take(cap).Select(f => "  " + f).ToList();
            if (c.ConflictingFiles.Count > cap)
            {
                lines.Add($"  ...and {c.ConflictingFiles.Count - cap} more");
            }

            parts.Add(
                $"The output folder already exists:\n{c.SeasonFolder}\n\n" +
                $"It contains {c.ExistingMkvCount} .mkv file{(c.ExistingMkvCount == 1 ? "" : "s")}. " +
                $"{c.ConflictingFiles.Count} of them {(c.ConflictingFiles.Count == 1 ? "covers" : "cover")} the same episode{(c.ConflictingFiles.Count == 1 ? "" : "s")} as files about to be muxed and may be overwritten:\n" +
                string.Join("\n", lines));
        }

        parts.Add("Continue and mux anyway?");
        return string.Join("\n\n", parts);
    }
}
