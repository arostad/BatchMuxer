using System.Globalization;

namespace BatchMuxer.Core;

public enum LoadWarningKind
{
    UndefinedLanguage,
    MissingEpisodes,
    Chapters,
    DoubleEpisode,
}

/// <summary>One undefined-language correction together with what the planner did to that track.</summary>
public sealed record LanguageWarningSource(
    LanguageCorrection Correction,
    string Action,
    string EpisodeLabel);

/// <summary>One item in the post-load warnings window. Identical issues across episodes are one item.</summary>
public sealed class LoadWarning
{
    public required LoadWarningKind Kind { get; init; }

    /// <summary>Left-list group header, e.g. "Undefined language treated as English".</summary>
    public required string GroupTitle { get; init; }

    /// <summary>Left-list item title.</summary>
    public required string ListTitle { get; init; }

    /// <summary>Left-list item second line.</summary>
    public required string ListSubtitle { get; init; }

    /// <summary>Detail pane heading.</summary>
    public required string DetailTitle { get; init; }

    public required IReadOnlyList<string> Episodes { get; init; }

    /// <summary>Short episode text: "S09E06", "3 episodes", or "All 22 episodes".</summary>
    public required string EpisodeSummary { get; init; }

    /// <summary>Labeled detail rows in display order. Evidence rows are bullets.</summary>
    public required IReadOnlyList<LoadWarningField> Fields { get; init; }

    /// <summary>Rule-based confidence score, only for undefined-language items.</summary>
    public int? Confidence { get; init; }

    public string? ConfidenceLevel => Confidence is int c ? LanguageConfidence.Level(c) : null;

    public string? BasedOn { get; init; }
}

public sealed record LoadWarningField(string Label, IReadOnlyList<string> Lines, bool Bullets = false)
{
    public static LoadWarningField Text(string label, string value) => new(label, [value]);
}

/// <summary>Everything the post-load warnings window shows.</summary>
public sealed class LoadWarningReport
{
    public required string Title { get; init; }
    public required string Subtitle { get; init; }
    public required IReadOnlyList<LoadWarning> Warnings { get; init; }
    public int Count => Warnings.Count;

    public IEnumerable<IGrouping<string, LoadWarning>> Groups => Warnings.GroupBy(w => w.GroupTitle);
}

/// <summary>Builds the single post-load warnings list from the checks that used to show separate popups.</summary>
public static class LoadWarningBuilder
{
    public const string LanguageGroup = "Undefined language treated as English";
    public const string EpisodesGroup = "Episodes";
    public const string ChaptersGroup = "Chapters";
    public const string DoubleEpisodeGroup = "Double episode check";

    public static LoadWarningReport Build(
        string? show,
        string? year,
        int? season,
        int episodeCount,
        IReadOnlyList<LanguageWarningSource> language,
        IReadOnlyList<string> missingEpisodes,
        SeasonChapterReport? chaptersAllMissing,
        IReadOnlyList<DoubleEpisodeAnomaly> doubleEpisodes)
    {
        var warnings = new List<LoadWarning>();
        warnings.AddRange(LanguageWarnings(language));

        if (missingEpisodes.Count > 0)
        {
            var noun = missingEpisodes.Count == 1 ? "episode is" : "episodes are";
            warnings.Add(new LoadWarning
            {
                Kind = LoadWarningKind.MissingEpisodes,
                GroupTitle = EpisodesGroup,
                ListTitle = "Missing episodes",
                ListSubtitle = string.Join(", ", missingEpisodes.Take(4)) + (missingEpisodes.Count > 4 ? ", …" : string.Empty),
                DetailTitle = "Missing episodes",
                Episodes = missingEpisodes,
                EpisodeSummary = $"{missingEpisodes.Count} missing",
                Fields =
                [
                    LoadWarningField.Text("Problem", $"{missingEpisodes.Count} {noun} missing between E01 and the last episode"),
                    new LoadWarningField("Missing", missingEpisodes),
                    LoadWarningField.Text("Action", "Nothing changed; check the folder if these episodes should be here"),
                ],
            });
        }

        if (doubleEpisodes.Count > 0)
        {
            foreach (var a in doubleEpisodes)
            {
                var kind = a.Span > 2 ? $"{a.Span}-part episode" : "double episode";
                var fields = new List<LoadWarningField>
                {
                    LoadWarningField.Text("Episode(s)", a.EpisodeToken),
                    LoadWarningField.Text("Problem", $"Detected as a {kind}, but its length or file size doesn't look typical for a {kind}"),
                };
                if (a.Duration is { } d && a.MedianSingleDuration is { } md)
                {
                    fields.Add(LoadWarningField.Text("Length", $"{DoubleEpisodeValidator.FormatDuration(d)} vs typical single {DoubleEpisodeValidator.FormatDuration(md)} ({Ratio(d.TotalSeconds, md.TotalSeconds)}){(a.DurationTooShort ? " — shorter than expected" : string.Empty)}"));
                }

                if (a.SizeBytes is long s && a.MedianSingleSize is long ms)
                {
                    fields.Add(LoadWarningField.Text("Size", $"{DoubleEpisodeValidator.FormatSize(s)} vs typical single {DoubleEpisodeValidator.FormatSize(ms)} ({Ratio(s, ms)}){(a.SizeTooSmall ? " — smaller than expected" : string.Empty)}"));
                }

                if (!string.Equals(a.Label, a.EpisodeToken, StringComparison.Ordinal))
                {
                    fields.Add(LoadWarningField.Text("File", a.Label));
                }

                fields.Add(LoadWarningField.Text("Action", "Nothing changed; check the file before muxing"));
                warnings.Add(new LoadWarning
                {
                    Kind = LoadWarningKind.DoubleEpisode,
                    GroupTitle = DoubleEpisodeGroup,
                    ListTitle = $"{(a.Span > 2 ? "Multi-part" : "Double")} episode looks short",
                    ListSubtitle = a.EpisodeToken,
                    DetailTitle = $"{(a.Span > 2 ? "Multi-part" : "Double")} episode looks short",
                    Episodes = [a.EpisodeToken],
                    EpisodeSummary = a.EpisodeToken,
                    Fields = fields,
                });
            }
        }

        if (chaptersAllMissing is { Status: SeasonChapterStatus.AllMissing } ch)
        {
            var n = ch.TotalEpisodes;
            warnings.Add(new LoadWarning
            {
                Kind = LoadWarningKind.Chapters,
                GroupTitle = ChaptersGroup,
                ListTitle = "No chapters found",
                ListSubtitle = n == 1 ? "The loaded episode" : $"All {n} episodes",
                DetailTitle = "No chapters found",
                Episodes = [],
                EpisodeSummary = n == 1 ? "The loaded episode" : $"All {n} episodes",
                Fields =
                [
                    LoadWarningField.Text("Episode(s)", n == 1 ? "The loaded episode" : $"All {n} episodes"),
                    LoadWarningField.Text("Problem", n == 1 ? "The loaded episode contains no chapters" : $"None of the {n} episodes contain chapters"),
                    LoadWarningField.Text("Action", "Nothing changed; output files will have no chapters"),
                ],
            });
        }

        var count = warnings.Count;
        var seasonText = season is int sn ? $"Season {sn:00}" : "this folder";
        var title = $"{count} {(count == 1 ? "warning" : "warnings")} found in {seasonText}";
        var showText = string.IsNullOrWhiteSpace(show) ? null : show.Trim();
        if (showText is not null && !string.IsNullOrWhiteSpace(year) && !showText.Contains($"({year.Trim()})", StringComparison.Ordinal))
        {
            showText += $" ({year.Trim()})";
        }

        var parts = new List<string>();
        if (showText is not null)
        {
            parts.Add(showText);
        }

        if (season is int s2)
        {
            parts.Add($"Season {s2:00}");
        }

        parts.Add($"{episodeCount} {(episodeCount == 1 ? "episode" : "episodes")} loaded");
        return new LoadWarningReport { Title = title, Subtitle = string.Join(" · ", parts), Warnings = warnings };
    }

    private static IEnumerable<LoadWarning> LanguageWarnings(IReadOnlyList<LanguageWarningSource> language)
    {
        var groups = language
            .GroupBy(x => string.Join("|",
                x.Correction.TrackNumber,
                x.Correction.TrackType,
                x.Correction.Codec ?? "",
                x.Correction.TrackName ?? "",
                x.Correction.LanguageTag,
                x.Correction.Evidence,
                x.Action))
            .Select(g => g.ToList())
            .OrderBy(g => g[0].Correction.Evidence is LanguageEvidenceKind.TextAndName or LanguageEvidenceKind.TextOnly ? 0 : 1)
            .ThenBy(g => g[0].Correction.TrackNumber);

        foreach (var g in groups)
        {
            var c = g[0].Correction;
            var episodes = g.Select(x => x.EpisodeLabel).Distinct().ToList();
            var score = LanguageConfidence.Score(c.Evidence, c.EnglishShare);
            var typeLabel = c.TrackType.Equals("audio", StringComparison.OrdinalIgnoreCase) ? "Audio" : "Subtitles";
            var name = string.IsNullOrWhiteSpace(c.TrackName) ? "(no track name)" : $"name “{c.TrackName}”";
            var codec = string.IsNullOrWhiteSpace(c.Codec) ? "" : $" · {c.Codec}";
            var track = $"#{c.TrackNumber} · {typeLabel}{codec} · {name}";
            var problem = c.LanguageTag switch
            {
                "und" => "Language tag is undetermined (und)",
                "zxx" => "Language tag is “zxx” (no linguistic content)",
                "" => "Language tag is missing",
                var other => $"Language tag is undefined ({other})",
            };

            var evidence = new List<string>();
            if (c.NameSaysEnglish)
            {
                evidence.Add($"Track name says English (“{c.TrackName}”)");
            }

            switch (c.Evidence)
            {
                case LanguageEvidenceKind.TextAndName:
                case LanguageEvidenceKind.TextOnly:
                    var pct = (int)Math.Round((c.EnglishShare ?? 0) * 100, MidpointRounding.AwayFromZero);
                    evidence.Add($"Subtitle text check: {pct.ToString(CultureInfo.InvariantCulture)}% everyday English words (English usually scores 40% or more; other languages under 15%)");
                    break;
                case LanguageEvidenceKind.AudioName:
                    evidence.Add("No text to check — name only (audio)");
                    break;
                case LanguageEvidenceKind.ImageName:
                    evidence.Add("No text to check — name only (image subtitle)");
                    break;
                default:
                    evidence.Add("Not enough subtitle text could be read to check — name only");
                    break;
            }

            var textBased = c.Evidence is LanguageEvidenceKind.TextAndName or LanguageEvidenceKind.TextOnly;
            var title = textBased
                ? "Subtitle language set to English"
                : typeLabel == "Audio" ? "Audio language guessed from name" : "Subtitle language guessed from name";

            var episodeSummary = episodes.Count == 1 ? episodes[0] : $"{episodes.Count} episodes";
            yield return new LoadWarning
            {
                Kind = LoadWarningKind.UndefinedLanguage,
                GroupTitle = LanguageGroup,
                ListTitle = title,
                ListSubtitle = $"{episodeSummary} · #{c.TrackNumber} · {c.Codec ?? typeLabel}",
                DetailTitle = title,
                Episodes = episodes,
                EpisodeSummary = episodeSummary,
                Confidence = score,
                BasedOn = LanguageConfidence.BasedOn(c.Evidence),
                Fields =
                [
                    LoadWarningField.Text("Track", track),
                    LoadWarningField.Text("Problem", problem),
                    LoadWarningField.Text("Action", g[0].Action),
                    new LoadWarningField("Evidence", evidence, Bullets: true),
                ],
            };
        }
    }

    private static string Ratio(double value, double baseline) =>
        baseline > 0 ? string.Create(CultureInfo.InvariantCulture, $"{value / baseline:0.00}x") : "n/a";
}
