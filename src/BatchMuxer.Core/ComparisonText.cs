using System.Globalization;
using System.Text;

namespace BatchMuxer.Core;

public readonly record struct HighlightRange(int Start, int Length);

public sealed record ComparisonLine(string Text, IReadOnlyList<HighlightRange> Highlights)
{
    public static ComparisonLine Plain(string text) => new(text, []);
}

public sealed record ComparisonText(
    ComparisonLine BeforeHeader,
    ComparisonLine BeforeDetail,
    ComparisonLine AfterHeader,
    ComparisonLine AfterDetail)
{
    public static ComparisonText Build(ComparisonRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        var before = row.Before;
        if (row.After is not { } after)
        {
            return new ComparisonText(
                ComparisonLine.Plain(Header(before, before.SourceId, null, (before.DropReason is null ? "Dropped" : $"Dropped: {before.DropReason}")).Build()),
                ComparisonLine.Plain(Detail(before, null).Build()),
                ComparisonLine.Plain("—"),
                ComparisonLine.Plain("Dropped"));
        }

        return new ComparisonText(
            Header(before, before.SourceId, after, Status(before, after)).ToLine(),
            Detail(before, after).ToLine(),
            Header(after, after.OutputIndex, before, null).ToLine(),
            Detail(after, before).ToLine());
    }

    /// <summary>Short description of the changes between a kept source track and its output.</summary>
    public static string Status(PlannedTrack before, PlannedTrack after)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        var parts = new List<string>(4);
        if (!string.Equals(Name(before), Name(after), StringComparison.Ordinal))
        {
            parts.Add(Name(after).Length == 0 ? "Removed track name" : Name(before).Length == 0 ? "Named track" : "Renamed track");
        }

        if (after.Changes.HasFlag(TrackChange.Reordered))
        {
            parts.Add(before.SourceId != after.OutputIndex
                ? $"Reordered [{before.SourceId}] → [{after.OutputIndex}]"
                : "Order changed");
        }

        if (!string.Equals(before.Language, after.Language, StringComparison.Ordinal))
        {
            parts.Add($"Language tag changed {before.Language} → {after.Language}");
            if (!string.IsNullOrWhiteSpace(after.LanguageNote))
            {
                parts[^1] += $" ({after.LanguageNote})";
            }
        }

        var flags = new List<string>();
        var oldFlags = Flags(before);
        var newFlags = Flags(after);
        for (var i = 0; i < oldFlags.Length; i++)
        {
            if (oldFlags[i].On != newFlags[i].On)
            {
                flags.Add((newFlags[i].On ? "+" : "-") + oldFlags[i].Label);
            }
        }

        if (flags.Count > 0)
        {
            parts.Add("Flags changed (" + string.Join(", ", flags) + ")");
        }

        return parts.Count == 0 ? "Kept" : "Kept, " + string.Join(", ", parts);
    }

    private static string Name(PlannedTrack t) => t.Name ?? string.Empty;

    private static (string Label, bool On)[] Flags(PlannedTrack t) =>
    [
        ("default", t.Default),
        ("forced", t.Forced),
        ("SDH", t.HearingImpaired),
        ("commentary", t.Commentary),
        ("original", t.Original),
    ];

    // Track numbers shift whenever an earlier track is dropped, so they are not highlighted.
    private static LineBuilder Header(PlannedTrack t, int id, PlannedTrack? other, string? status)
    {
        var b = new LineBuilder();
        b.Add($"[{id}] ");
        b.Add(t.Type, other is not null && !string.Equals(t.Type, other.Type, StringComparison.Ordinal));
        b.Add("  ");
        var name = Name(t);
        var changed = other is not null && !string.Equals(name, Name(other), StringComparison.Ordinal);
        // An empty source name has nothing to highlight when the output adds a name.
        var addedName = status is not null && name.Length == 0;
        b.Add(name.Length == 0 ? "(no track name)" : name, changed && !addedName);
        if (status is not null)
        {
            b.Add($"  —  {status}");
        }

        return b;
    }

    private static LineBuilder Detail(PlannedTrack t, PlannedTrack? other)
    {
        var b = new LineBuilder();
        b.Add(t.Codec, other is not null && !string.Equals(t.Codec, other.Codec, StringComparison.Ordinal));
        b.Add(", ");
        b.Add(t.Language, other is not null && !string.Equals(t.Language, other.Language, StringComparison.Ordinal));
        if (t.AudioChannels is int ch)
        {
            b.Add(", ");
            b.Add(ch.ToString(CultureInfo.InvariantCulture) + " ch", other is not null && t.AudioChannels != other.AudioChannels);
        }

        var flags = Flags(t);
        var otherFlags = other is null ? null : Flags(other);
        var first = true;
        for (var i = 0; i < flags.Length; i++)
        {
            if (!flags[i].On)
            {
                continue;
            }

            b.Add(first ? "  [" : ", ");
            first = false;
            b.Add(flags[i].Label, otherFlags is not null && !otherFlags[i].On);
        }

        if (!first)
        {
            b.Add("]");
        }

        return b;
    }

    private sealed class LineBuilder
    {
        private readonly StringBuilder _text = new();
        private readonly List<HighlightRange> _highlights = [];

        public void Add(string text, bool highlight = false)
        {
            if (highlight && text.Length > 0)
            {
                _highlights.Add(new HighlightRange(_text.Length, text.Length));
            }

            _text.Append(text);
        }

        public string Build() => _text.ToString();

        public ComparisonLine ToLine() => new(_text.ToString(), _highlights.ToArray());
    }
}
