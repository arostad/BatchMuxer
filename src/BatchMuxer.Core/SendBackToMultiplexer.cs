using System.Text.Json.Serialization;

namespace BatchMuxer.Core;

/// <summary>
/// What a queued job was started with, captured at enqueue time, so "Send back to Multiplexer" can restore the
/// episode with the same naming, output folder, and per-episode track/chapter/name choices.
/// </summary>
public sealed class QueuedJobSnapshot
{
    public string DroppedRoot { get; set; } = string.Empty;
    public EpisodeSource Source { get; set; } = null!;
    public string OutputPath { get; set; } = string.Empty;
    public string ShowName { get; set; } = string.Empty;
    public int? Year { get; set; }
    public string QualityTag { get; set; } = string.Empty;
    public string? OutputRootOverride { get; set; }
    public MuxRuleConfig? Rules { get; set; }
    public Dictionary<int, bool>? TrackOverrides { get; set; }
    public bool? KeepChaptersOverride { get; set; }
    public Dictionary<int, string>? TrackNameOverrides { get; set; }

    [JsonIgnore]
    public string InputPath => Source?.InputPath ?? string.Empty;
}

public enum SendBackPlacement
{
    /// <summary>Nothing qualifies (no snapshot, or every selected episode is already in the input list).</summary>
    None,

    /// <summary>The input list is empty or holds the same season folder: add the missing episodes.</summary>
    Add,

    /// <summary>The input list holds a different season folder: confirm before replacing it.</summary>
    Replace,
}

/// <summary>Pure rules for the Job Queue "Send back to Multiplexer" command.</summary>
public static class SendBackToMultiplexer
{
    /// <summary>Selected jobs whose snapshot episode is not currently in the Multiplexer input list, one per input file.</summary>
    public static List<QueuedJobSnapshot> Qualifying(IEnumerable<JobQueueEntry> selected, IEnumerable<string> loadedInputPaths)
    {
        ArgumentNullException.ThrowIfNull(selected);
        ArgumentNullException.ThrowIfNull(loadedInputPaths);
        var present = new HashSet<string>(loadedInputPaths.Select(Normalize), StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<QueuedJobSnapshot>();
        foreach (var entry in selected)
        {
            if (entry?.Snapshot is not { Source: not null } snapshot || string.IsNullOrWhiteSpace(snapshot.InputPath))
            {
                continue;
            }

            var key = Normalize(snapshot.InputPath);
            if (!present.Contains(key) && seen.Add(key))
            {
                result.Add(snapshot);
            }
        }

        return result;
    }

    public static SendBackPlacement Placement(IReadOnlyList<QueuedJobSnapshot> qualifying, string? loadedRoot, int loadedCount)
    {
        ArgumentNullException.ThrowIfNull(qualifying);
        if (qualifying.Count == 0)
        {
            return SendBackPlacement.None;
        }

        if (loadedCount == 0 || string.IsNullOrWhiteSpace(loadedRoot) || SamePath(loadedRoot, qualifying[0].DroppedRoot))
        {
            return SendBackPlacement.Add;
        }

        return SendBackPlacement.Replace;
    }

    /// <summary>Qualifying snapshots from the same season folder as the first one (a restore loads one folder).</summary>
    public static List<QueuedJobSnapshot> SameFolder(IReadOnlyList<QueuedJobSnapshot> qualifying) =>
        qualifying.Where(s => SamePath(s.DroppedRoot, qualifying[0].DroppedRoot)).ToList();

    public static bool SamePath(string? a, string? b) =>
        !string.IsNullOrWhiteSpace(a) && !string.IsNullOrWhiteSpace(b)
        && string.Equals(Normalize(a), Normalize(b), StringComparison.OrdinalIgnoreCase);

    private static string Normalize(string path) => path.Trim().TrimEnd('\\', '/');
}

