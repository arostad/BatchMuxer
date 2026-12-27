namespace BatchMuxer.Core;

/// <summary>
/// One row of the aligned Before / After comparison: a source track on the left and, directly across from it,
/// the same track as it will be written (with its new output track number), or nothing when it is dropped.
/// </summary>
public sealed class ComparisonRow
{
    /// <summary>The source track, in source order, numbered with its original track id.</summary>
    public required PlannedTrack Before { get; init; }

    /// <summary>The planned output track, numbered with its new output index; null when the track is dropped.</summary>
    public PlannedTrack? After { get; init; }

    public bool IsDropped => After is null;

    /// <summary>New output track number, or null when dropped.</summary>
    public int? NewTrackNumber => After?.OutputIndex;
}

public static class ComparisonRows
{
    /// <summary>
    /// Builds rows in source (Before) order so every kept track stays directly across from its source row,
    /// even when tracks in the middle are dropped or kept tracks are reordered in the output.
    /// </summary>
    public static IReadOnlyList<ComparisonRow> Build(EpisodeMuxPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var afterBySource = new Dictionary<int, PlannedTrack>();
        foreach (var a in plan.After)
        {
            afterBySource[a.SourceId] = a;
        }

        return plan.Before.Select(b => new ComparisonRow
        {
            Before = b,
            After = b.Status == TrackStatus.Dropped ? null : afterBySource.GetValueOrDefault(b.SourceId),
        }).ToList();
    }
}
