using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace BatchMuxer.Core;

/// <summary>What led BatchMuxer to treat an undefined-language track as English.</summary>
public enum LanguageEvidenceKind
{
    /// <summary>Subtitle text check passed and the track name says English.</summary>
    TextAndName,

    /// <summary>Subtitle text check passed; the track name does not say English.</summary>
    TextOnly,

    /// <summary>Audio with no text to check; the track name says English.</summary>
    AudioName,

    /// <summary>Image subtitle (PGS/VobSub) with no text to check; the track name says English.</summary>
    ImageName,

    /// <summary>Text subtitle: the sampler hit its read cap before enough text, so the track name was used.</summary>
    SamplerCapName,
}

/// <summary>One track whose undefined language was treated as English, for the season warnings.</summary>
public sealed record LanguageCorrection(string EpisodeLabel, int TrackId, string TrackType, string? TrackName, string Note, bool VerifiedFromText)
{
    /// <summary>Matroska track number shown to the user (#2), not the mkvmerge id.</summary>
    public int TrackNumber { get; init; }

    public string? Codec { get; init; }

    /// <summary>The stored language tag: "und", "zxx", or empty when missing.</summary>
    public string LanguageTag { get; init; } = "und";

    public LanguageEvidenceKind Evidence { get; init; }

    /// <summary>Share of sampled words that are common English words, when the text check ran.</summary>
    public double? EnglishShare { get; init; }

    public bool NameSaysEnglish { get; init; }
}

/// <summary>
/// Rule-based confidence for treating an undefined-language track as English. These are fixed scores chosen
/// from how strong the evidence is; they are not statistical probabilities.
/// <list type="bullet">
/// <item>Text check passed and the track name says English: 97.</item>
/// <item>Text check passed, no English name hint: 90 at the 25% threshold, rising linearly to 99 at 60% everyday
/// English words and capped at 99 (English subtitles typically score 40–60%).</item>
/// <item>Audio, name only (audio has no text to check): 70.</item>
/// <item>Image subtitle, name only: 65.</item>
/// <item>Text subtitle where the sampler hit its read cap and fell back to the name: 60.</item>
/// </list>
/// Levels: High 90 or more, Medium 60–89, Low below 60.
/// </summary>
public static class LanguageConfidence
{
    public const int TextAndNameScore = 97;
    public const int TextOnlyBaseScore = 90;
    public const int TextOnlyMaxScore = 99;
    public const int AudioNameScore = 70;
    public const int ImageNameScore = 65;
    public const int SamplerCapNameScore = 60;

    /// <summary>Everyday-English-word share at which the text-only score reaches its cap.</summary>
    public const double TextOnlyCapShare = 0.60;

    public static int Score(LanguageEvidenceKind kind, double? englishShare) => kind switch
    {
        LanguageEvidenceKind.TextAndName => TextAndNameScore,
        LanguageEvidenceKind.TextOnly => TextOnlyScore(englishShare ?? UndefinedLanguageDetector.EnglishThreshold),
        LanguageEvidenceKind.AudioName => AudioNameScore,
        LanguageEvidenceKind.ImageName => ImageNameScore,
        _ => SamplerCapNameScore,
    };

    public static int TextOnlyScore(double share)
    {
        var threshold = UndefinedLanguageDetector.EnglishThreshold;
        if (share <= threshold)
        {
            return TextOnlyBaseScore;
        }

        var fraction = Math.Min(1.0, (share - threshold) / (TextOnlyCapShare - threshold));
        return Math.Min(TextOnlyMaxScore, TextOnlyBaseScore + (int)Math.Round(fraction * (TextOnlyMaxScore - TextOnlyBaseScore), MidpointRounding.AwayFromZero));
    }

    public static string Level(int score) => score >= 90 ? "High" : score >= 60 ? "Medium" : "Low";

    public static string BasedOn(LanguageEvidenceKind kind) => kind switch
    {
        LanguageEvidenceKind.TextAndName => "Based on: subtitle text check passed and the track name says English",
        LanguageEvidenceKind.TextOnly => "Based on: subtitle text check passed; the track name does not say English",
        LanguageEvidenceKind.AudioName => "Based on: track name only; audio has no text to check",
        LanguageEvidenceKind.ImageName => "Based on: track name only; image subtitles have no text to check",
        _ => "Based on: track name only; not enough subtitle text could be read to check",
    };
}

/// <summary>
/// Treats undefined-language tracks as English when there is evidence:
/// text subtitles whose sampled text is confidently English, and image subtitles or audio whose track name says English.
/// </summary>
public static class UndefinedLanguageDetector
{
    /// <summary>Minimum share of sampled word tokens that are common English words.</summary>
    public const double EnglishThreshold = 0.25;

    /// <summary>Minimum sampled word tokens before a text check can be confident.</summary>
    public const int MinimumTokens = 20;

    private const int SampleBytes = 64 * 1024;

    private static readonly HashSet<string> EnglishWords = new(StringComparer.Ordinal)
    {
        "the", "be", "to", "of", "and", "a", "in", "that", "have", "i", "it", "for", "not", "on", "with", "he", "as",
        "you", "do", "at", "this", "but", "his", "by", "from", "they", "we", "say", "her", "she", "or", "an", "will",
        "my", "one", "all", "would", "there", "their", "what", "so", "up", "out", "if", "about", "who", "get", "which",
        "go", "me", "when", "make", "can", "like", "time", "no", "just", "him", "know", "take", "people", "into", "year",
        "your", "good", "some", "could", "them", "see", "other", "than", "then", "now", "look", "only", "come", "its",
        "over", "think", "also", "back", "after", "use", "two", "how", "our", "work", "first", "well", "way", "even",
        "new", "want", "because", "any", "these", "give", "day", "most", "us", "is", "are", "was", "were", "been",
        "has", "had", "did", "does", "am", "said", "got", "don't", "i'm", "it's", "that's", "yeah", "oh", "okay",
    };

    private static readonly Regex EnglishName = new(
        @"(^|[^A-Za-z])(english|eng)([^A-Za-z]|$)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));

    private static readonly Regex Tags = new(@"\{\\[^}]*\}|<[^>]+>", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    private static readonly Regex Timing = new(@"\d{1,2}:\d{2}:\d{2}[,.]\d{3}\s*-->\s*\d{1,2}:\d{2}:\d{2}[,.]\d{3}.*", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
    private static readonly Regex Words = new(@"[a-zA-Z']+", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));


    public static bool NameImpliesEnglish(string? name) =>
        !string.IsNullOrWhiteSpace(name) && EnglishName.IsMatch(name);

    public static bool IsTextSubtitle(MkvTrack track)
    {
        var id = track.Properties.CodecId ?? string.Empty;
        return track.IsSubtitle && (id.StartsWith("S_TEXT/", StringComparison.OrdinalIgnoreCase)
            || (track.Codec?.Contains("SubRip", StringComparison.OrdinalIgnoreCase) ?? false)
            || (track.Codec?.Contains("ASS", StringComparison.OrdinalIgnoreCase) ?? false)
            || (track.Codec?.Contains("SSA", StringComparison.OrdinalIgnoreCase) ?? false)
            || (track.Codec?.Contains("WebVTT", StringComparison.OrdinalIgnoreCase) ?? false));
    }

    public static bool IsImageSubtitle(MkvTrack track)
    {
        var id = track.Properties.CodecId ?? string.Empty;
        return track.IsSubtitle && (id.Contains("PGS", StringComparison.OrdinalIgnoreCase)
            || id.Contains("VOBSUB", StringComparison.OrdinalIgnoreCase)
            || (track.Codec?.Contains("PGS", StringComparison.OrdinalIgnoreCase) ?? false)
            || (track.Codec?.Contains("VobSub", StringComparison.OrdinalIgnoreCase) ?? false));
    }

    private static bool Undefined(MkvTrack t) =>
        LanguageCodes.IsUndefined(t.Properties.Language) && LanguageCodes.IsUndefined(t.Properties.LanguageIetf ?? t.Properties.Language);

    private static string TagOf(MkvTrack t)
    {
        var tag = t.Properties.LanguageIetf ?? t.Properties.Language;
        return string.IsNullOrWhiteSpace(tag) ? string.Empty : tag.Trim().ToLowerInvariant();
    }

    private static LanguageCorrection Make(string episodeLabel, MkvTrack track, string type, string note, bool verified, LanguageEvidenceKind evidence, double? share) =>
        new(episodeLabel, track.Id, type, track.Properties.TrackName, note, verified)
        {
            TrackNumber = TrackNumberOf(track),
            Codec = track.Codec,
            LanguageTag = TagOf(track),
            Evidence = evidence,
            EnglishShare = share,
            NameSaysEnglish = NameImpliesEnglish(track.Properties.TrackName),
        };

    /// <summary>Share of word tokens that are common English words, and the token count. Tags and timestamps are ignored.</summary>
    public static (double Share, int Tokens, double LatinShare) MeasureEnglish(string text)
    {
        text = Tags.Replace(text, " ");
        text = Timing.Replace(text, " ");
        var letters = 0;
        var latin = 0;
        foreach (var c in text)
        {
            if (char.IsLetter(c))
            {
                letters++;
                if (c < 0x250)
                {
                    latin++;
                }
            }
        }

        var tokens = Words.Matches(text).Select(m => m.Value.Trim('\'')).Where(t => t.Length > 0).ToList();
        var hits = tokens.Count(t => EnglishWords.Contains(t.ToLowerInvariant()));
        return (tokens.Count == 0 ? 0 : (double)hits / tokens.Count, tokens.Count, letters == 0 ? 0 : (double)latin / letters);
    }

    public static bool IsConfidentlyEnglish(string text)
    {
        var (share, tokens, latinShare) = MeasureEnglish(text);
        return tokens >= MinimumTokens && latinShare >= 0.8 && share >= EnglishThreshold;
    }

    /// <summary>Detects English on undefined-language tracks of one probed file. Safe to call from a background thread.</summary>
    public static async Task<List<LanguageCorrection>> ApplyAsync(MkvIdentification probe, string inputPath, string episodeLabel, string? mkvmergePath, CancellationToken cancellationToken = default)
    {
        var corrections = new List<LanguageCorrection>();
        if (probe is null)
        {
            return corrections;
        }

        foreach (var track in probe.Tracks)
        {
            if (!Undefined(track))
            {
                continue;
            }

            if (track.IsAudio && NameImpliesEnglish(track.Properties.TrackName))
            {
                track.InferredLanguage = "eng";
                track.LanguageInferenceNote = "guessed from track name, check after muxing";
                corrections.Add(Make(episodeLabel, track, "audio", track.LanguageInferenceNote, false, LanguageEvidenceKind.AudioName, null));
            }
            else if (IsImageSubtitle(track) && NameImpliesEnglish(track.Properties.TrackName))
            {
                track.InferredLanguage = "eng";
                track.LanguageInferenceNote = "guessed from track name, check after muxing";
                corrections.Add(Make(episodeLabel, track, "subtitles", track.LanguageInferenceNote, false, LanguageEvidenceKind.ImageName, null));
            }
        }

        var textTracks = probe.Tracks.Where(t => IsTextSubtitle(t) && Undefined(t)).ToList();
        if (textTracks.Count == 0)
        {
            return corrections;
        }

        var numbers = textTracks.Select(TrackNumberOf).Distinct().ToList();
        var sample = await Task.Run(() => SampleCached(inputPath, numbers, cancellationToken), cancellationToken).ConfigureAwait(false);
        foreach (var track in textTracks)
        {
            sample.TextByTrackNumber.TryGetValue(TrackNumberOf(track), out var text);
            var (share, tokens, latinShare) = MeasureEnglish(text ?? string.Empty);
            if (tokens >= MinimumTokens && latinShare >= 0.8 && share >= EnglishThreshold)
            {
                var pct = (int)Math.Round(share * 100, MidpointRounding.AwayFromZero);
                track.InferredLanguage = "eng";
                track.LanguageInferenceNote = $"text check: English ({pct.ToString(CultureInfo.InvariantCulture)}% everyday English words; other languages score under 15%)";
                var evidence = NameImpliesEnglish(track.Properties.TrackName) ? LanguageEvidenceKind.TextAndName : LanguageEvidenceKind.TextOnly;
                corrections.Add(Make(episodeLabel, track, "subtitles", track.LanguageInferenceNote, true, evidence, share));
            }
            else if (tokens < MinimumTokens && sample.HitByteCap && NameImpliesEnglish(track.Properties.TrackName))
            {
                track.InferredLanguage = "eng";
                track.LanguageInferenceNote = "guessed from track name, check after muxing";
                corrections.Add(Make(episodeLabel, track, "subtitles", track.LanguageInferenceNote, false, LanguageEvidenceKind.SamplerCapName, null));
            }
        }

        return corrections;
    }

    private static int TrackNumberOf(MkvTrack track) => track.Properties.Number ?? (track.Id + 1);

    private static MatroskaSubtitleSampler.SampleResult SampleCached(string inputPath, List<int> trackNumbers, CancellationToken cancellationToken)
    {
        var info = new FileInfo(inputPath);
        var stamp = info.Exists ? $"{info.Length}:{info.LastWriteTimeUtc.Ticks}" : "";
        var key = $"{inputPath}|{stamp}|{string.Join(',', trackNumbers.Order())}";
        if (SampleCache.TryGetValue(key, out var cached))
        {
            return cached;
        }

        var sample = MatroskaSubtitleSampler.Sample(inputPath, trackNumbers, cancellationToken: cancellationToken);
        SampleCache[key] = sample;
        return sample;
    }

    private static readonly ConcurrentDictionary<string, MatroskaSubtitleSampler.SampleResult> SampleCache = new(StringComparer.OrdinalIgnoreCase);
}
