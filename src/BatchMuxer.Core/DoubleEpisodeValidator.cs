using System.Globalization;

namespace BatchMuxer.Core;

/// <summary>One loaded episode with the measurements used by the double-episode sanity check.</summary>
public sealed record EpisodeMeasurement(
    int? Season,
    int? Episode,
    int? EpisodeEnd,
    string Label,
    TimeSpan? Duration,
    long? SizeBytes)
{
    public bool IsDoubleEpisode => Episode is int e && EpisodeEnd is int end && end > e;

    /// <summary>Episodes covered by this file: 2 for S03E17&amp;E18.</summary>
    public int Span => IsDoubleEpisode ? EpisodeEnd!.Value - Episode!.Value + 1 : 1;

    /// <summary>"S03E17&amp;E18" when the numbers are known, otherwise the release label.</summary>
    public string EpisodeToken => Season is int s && Episode is int e ? EpisodeNumberParser.Token(s, e, EpisodeEnd) : Label;
}

/// <summary>A detected double episode whose length or size looks like a single episode.</summary>
public sealed record DoubleEpisodeAnomaly(
    string EpisodeToken,
    string Label,
    int Span,
    bool DurationTooShort,
    bool SizeTooSmall,
    TimeSpan? Duration,
    TimeSpan? MedianSingleDuration,
    long? SizeBytes,
    long? MedianSingleSize)
{
    public string Message => DoubleEpisodeValidator.Describe(this);
}

/// <summary>
/// Flags double episodes that are not close to twice a typical single episode of the same season,
/// which usually means the file was mislabeled or is only one half of the double episode.
/// </summary>
public static class DoubleEpisodeValidator
{
    /// <summary>A double episode should be at least (2 - 0.35) = 1.65x a typical single; each extra part adds 1.</summary>
    public const double Slack = 0.35;

    public static double ThresholdFactor(int span) => Math.Max(1, span) - Slack;

    public static IReadOnlyList<DoubleEpisodeAnomaly> FindAnomalies(IEnumerable<EpisodeMeasurement> episodes)
    {
        ArgumentNullException.ThrowIfNull(episodes);
        var all = episodes.ToList();
        var anomalies = new List<DoubleEpisodeAnomaly>();

        foreach (var seasonGroup in all.GroupBy(e => e.Season))
        {
            var singles = seasonGroup.Where(e => !e.IsDoubleEpisode && e.Episode is not null).ToList();
            var medianDuration = Median(singles.Where(e => e.Duration is { } d && d > TimeSpan.Zero).Select(e => e.Duration!.Value.TotalSeconds));
            var medianSize = Median(singles.Where(e => e.SizeBytes is > 0).Select(e => (double)e.SizeBytes!.Value));

            foreach (var dbl in seasonGroup.Where(e => e.IsDoubleEpisode))
            {
                var factor = ThresholdFactor(dbl.Span);
                var durationShort = medianDuration is double md && dbl.Duration is { } d && d > TimeSpan.Zero
                    && d.TotalSeconds < factor * md;
                var sizeSmall = medianSize is double ms && dbl.SizeBytes is > 0
                    && dbl.SizeBytes.Value < factor * ms;
                if (!durationShort && !sizeSmall)
                {
                    continue;
                }

                anomalies.Add(new DoubleEpisodeAnomaly(
                    dbl.EpisodeToken,
                    dbl.Label,
                    dbl.Span,
                    durationShort,
                    sizeSmall,
                    dbl.Duration,
                    medianDuration is double m1 ? TimeSpan.FromSeconds(m1) : null,
                    dbl.SizeBytes,
                    medianSize is double m2 ? (long)Math.Round(m2) : null));
            }
        }

        return anomalies;
    }

    /// <summary>Dialog text listing every anomalous double episode with its duration/size comparison.</summary>
    public static string BuildDialogText(IReadOnlyList<DoubleEpisodeAnomaly> anomalies)
    {
        ArgumentNullException.ThrowIfNull(anomalies);
        var lines = new List<string>();
        foreach (var a in anomalies)
        {
            var kind = a.Span > 2 ? $"{a.Span}-part episode" : "double episode";
            lines.Add($"A {kind} was detected ({a.EpisodeToken}), but its length or file size doesn't look typical for a {kind}.");
            if (a.Duration is { } d && a.MedianSingleDuration is { } md)
            {
                lines.Add($"Length: {FormatDuration(d)} vs typical single {FormatDuration(md)} ({Ratio(d.TotalSeconds, md.TotalSeconds)}){(a.DurationTooShort ? "  - shorter than expected" : string.Empty)}");
            }

            if (a.SizeBytes is long s && a.MedianSingleSize is long ms)
            {
                lines.Add($"Size: {FormatSize(s)} vs typical single {FormatSize(ms)} ({Ratio(s, ms)}){(a.SizeTooSmall ? "  - smaller than expected" : string.Empty)}");
            }

            if (!string.Equals(a.Label, a.EpisodeToken, StringComparison.Ordinal))
            {
                lines.Add(a.Label);
            }

            lines.Add(string.Empty);
        }

        lines.Add("Check the file before muxing.");
        return string.Join("\n", lines).TrimEnd();
    }

    internal static string Describe(DoubleEpisodeAnomaly a) => BuildDialogText([a]);

    public static string FormatDuration(TimeSpan d)
    {
        var totalMinutes = (int)Math.Round(d.TotalMinutes);
        if (d.TotalHours >= 1)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{(int)d.TotalHours}h {d.Minutes:00}m");
        }

        return string.Create(CultureInfo.InvariantCulture, $"{totalMinutes}m");
    }

    public static string FormatSize(long bytes)
    {
        const double gb = 1024.0 * 1024 * 1024;
        return bytes >= gb
            ? string.Create(CultureInfo.InvariantCulture, $"{bytes / gb:0.0} GB")
            : string.Create(CultureInfo.InvariantCulture, $"{bytes / (1024.0 * 1024):0} MB");
    }

    private static string Ratio(double value, double baseline) =>
        baseline > 0 ? string.Create(CultureInfo.InvariantCulture, $"{value / baseline:0.00}x") : "n/a";

    private static double? Median(IEnumerable<double> values)
    {
        var sorted = values.Order().ToList();
        if (sorted.Count == 0)
        {
            return null;
        }

        var mid = sorted.Count / 2;
        return sorted.Count % 2 == 1 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2.0;
    }
}
