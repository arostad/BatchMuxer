namespace BatchMuxer.Core;

public enum OriginalLanguageMode
{
    /// <summary>Do not set the original-language flag; clear it on output tracks.</summary>
    Disabled,

    /// <summary>Original language is the language of the first kept audio track.</summary>
    AutoFromFirstAudio,

    /// <summary>Original language is <see cref="MuxRuleConfig.ManualOriginalLanguage"/>.</summary>
    Manual,
}

public enum ThemePreference
{
    System,
    Light,
    Dark,
}

/// <summary>A user rule that keeps a non-standard track by name and preserves its name.</summary>
public sealed class CustomTrackRule
{
    public CustomTrackRule()
    {
    }

    public CustomTrackRule(string namePattern, bool isRegex = false)
    {
        NamePattern = namePattern;
        IsRegex = isRegex;
    }

    /// <summary>Exact track name (case-insensitive) unless <see cref="IsRegex"/> is true.</summary>
    public string NamePattern { get; set; } = string.Empty;

    public bool IsRegex { get; set; }

    public bool Enabled { get; set; } = true;
}

public sealed class OutputNamingConfig
{
    public string ShowName { get; set; } = string.Empty;

    /// <summary>IMDb year, e.g. 1989.</summary>
    public int? Year { get; set; }

    /// <summary>Optional trailing tag, e.g. "4k".</summary>
    public string QualityTag { get; set; } = string.Empty;

    /// <summary>
    /// Optional output folder. Null/empty: output goes to &lt;season folder&gt;\MUXED\...; otherwise &lt;this folder&gt;\MUXED\...
    /// (or straight into this folder when it already ends in MUXED).
    /// </summary>
    public string? OutputRootOverride { get; set; }

    public string ShowFolderName => Year is int y ? $"{ShowName} ({y})" : ShowName;

    public string SeasonFolderName(int season) => $"Season {season:00}";

    /// <summary>"Seinfeld (1989) S03E01 - 4k.mkv", or "Seinfeld (1989) S03E17&amp;E18 - 4k.mkv" for a double episode.</summary>
    public string EpisodeFileName(int season, int episode, int? episodeEnd = null) =>
        EpisodeFileName(season, episode, episodeEnd, QualityTag);

    /// <summary>Episode file name with an explicit quality tag for this episode (blank: no tag).</summary>
    public string EpisodeFileName(int season, int episode, int? episodeEnd, string? qualityTag)
    {
        var tag = string.IsNullOrWhiteSpace(qualityTag) ? string.Empty : $" - {qualityTag.Trim()}";
        return $"{ShowFolderName} {EpisodeNumberParser.Token(season, episode, episodeEnd)}{tag}.mkv";
    }
}

public sealed class MuxRuleConfig
{
    /// <summary>Language written to video tracks whose language is und/zxx/missing.</summary>
    public string VideoDefaultLanguage { get; set; } = "eng";

    /// <summary>Drop subtitle tracks whose language is not in <see cref="PreferredLanguages"/>. (Kept name for older settings files.)</summary>
    public bool DropNonEnglishSubtitles { get; set; } = true;

    /// <summary>
    /// Languages to keep for subtitles, comma/space separated ISO 639 codes (e.g. "eng" or "eng, fre").
    /// "all" or "*" keeps every language.
    /// </summary>
    public string PreferredLanguages { get; set; } = "eng";

    /// <summary>True when the subtitle language is one of <see cref="PreferredLanguages"/> (or all languages are kept).</summary>
    public bool IsPreferredLanguage(string? language, string? languageIetf = null)
    {
        var preferred = (PreferredLanguages ?? string.Empty)
            .Split([',', ';', ' ', '	'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (preferred.Length == 0 || preferred.Any(p => p is "*" || p.Equals("all", StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        var code = LanguageCodes.Normalize(!string.IsNullOrWhiteSpace(languageIetf) ? languageIetf : language);
        return preferred.Any(p => LanguageCodes.Normalize(p) == code);
    }

    /// <summary>Drop audio and subtitle tracks with the commentary flag or a commentary name.</summary>
    public bool DropCommentaryTracks { get; set; } = true;

    public bool DropAllAttachments { get; set; } = true;

    /// <summary>Drop HDMV PGS when an SRT exists in the same subtitle category (forced / standard / SDH / custom).</summary>
    public bool PreferSrtOverPgs { get; set; } = true;

    // Applied even if a matching UI option is unchecked.
    public string ForcedSubtitleRegex { get; set; } = @"(^|[[\](){}.+=#-])(forced|signs)([[\](){}.+=#-]|$)";

    public string SdhSubtitleRegex { get; set; } = @"(^|[[\](){} .+=#-])(cc|sdh)([[\](){} .+=#-]|$)";

    public string CommentaryNameRegex { get; set; } = @"(^|[^a-z])commentary([^a-z]|$)";

    public List<CustomTrackRule> CustomRules { get; set; } = [];

    public OriginalLanguageMode OriginalLanguageMode { get; set; } = OriginalLanguageMode.AutoFromFirstAudio;

    public string ManualOriginalLanguage { get; set; } = "eng";

    public bool IncludeChapters { get; set; } = true;

    /// <summary>Strip global (container) tags and track tags. Default true.</summary>
    public bool StripGlobalTags { get; set; } = true;

    public bool ClearContainerTitle { get; set; } = true;

    /// <summary>Name written to Forced subtitle tracks. Blank: no track name.</summary>
    public string ForcedSubtitleName { get; set; } = "Forced";

    /// <summary>Name written to standard (non-forced, non-SDH) subtitle tracks. Blank: no track name.</summary>
    public string StandardSubtitleName { get; set; } = string.Empty;

    /// <summary>Name written to SDH subtitle tracks.</summary>
    public string SdhSubtitleName { get; set; } = "SDH";

    /// <summary>Set the hearing-impaired flag on SDH subtitle tracks.</summary>
    public bool SetSdhHearingImpairedFlag { get; set; } = true;

    /// <summary>Returns an error message for the first invalid subtitle regex, or null when both are valid.</summary>
    public string? ValidateRegexes()
        => ValidateRegex(ForcedSubtitleRegex, "Forced / Signs") ?? ValidateRegex(SdhSubtitleRegex, "SDH / CC");

    public static string? ValidateRegex(string? pattern, string label)
    {
        if (string.IsNullOrWhiteSpace(pattern))
        {
            return $"{label} regex is empty.";
        }

        try
        {
            _ = new System.Text.RegularExpressions.Regex(pattern, System.Text.RegularExpressions.RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1));
            return null;
        }
        catch (ArgumentException ex)
        {
            return $"{label} regex is not valid: {ex.Message}";
        }
    }

    /// <summary>Restores the factory track rules, keeping custom track rules, naming, mkvmerge path, and theme.</summary>
    public void ResetRulesToDefaults()
    {
        var d = CreateDefault();
        VideoDefaultLanguage = d.VideoDefaultLanguage;
        DropNonEnglishSubtitles = d.DropNonEnglishSubtitles;
        PreferredLanguages = d.PreferredLanguages;
        DropCommentaryTracks = d.DropCommentaryTracks;
        DropAllAttachments = d.DropAllAttachments;
        PreferSrtOverPgs = d.PreferSrtOverPgs;
        ForcedSubtitleRegex = d.ForcedSubtitleRegex;
        SdhSubtitleRegex = d.SdhSubtitleRegex;
        CommentaryNameRegex = d.CommentaryNameRegex;
        OriginalLanguageMode = d.OriginalLanguageMode;
        ManualOriginalLanguage = d.ManualOriginalLanguage;
        IncludeChapters = d.IncludeChapters;
        StripGlobalTags = d.StripGlobalTags;
        ClearContainerTitle = d.ClearContainerTitle;
        ForcedSubtitleName = d.ForcedSubtitleName;
        StandardSubtitleName = d.StandardSubtitleName;
        SdhSubtitleName = d.SdhSubtitleName;
        SetSdhHearingImpairedFlag = d.SetSdhHearingImpairedFlag;
    }

    /// <summary>
    /// Independent copy of every rule and naming value, so a queued batch keeps the settings it was started with
    /// even if the main screen is cleared or settings are edited while jobs are still pending.
    /// </summary>
    public MuxRuleConfig Clone() => new()
    {
        VideoDefaultLanguage = VideoDefaultLanguage,
        DropNonEnglishSubtitles = DropNonEnglishSubtitles,
        PreferredLanguages = PreferredLanguages,
        DropCommentaryTracks = DropCommentaryTracks,
        DropAllAttachments = DropAllAttachments,
        PreferSrtOverPgs = PreferSrtOverPgs,
        ForcedSubtitleRegex = ForcedSubtitleRegex,
        SdhSubtitleRegex = SdhSubtitleRegex,
        CommentaryNameRegex = CommentaryNameRegex,
        CustomRules = CustomRules.Select(c => new CustomTrackRule(c.NamePattern, c.IsRegex) { Enabled = c.Enabled }).ToList(),
        OriginalLanguageMode = OriginalLanguageMode,
        ManualOriginalLanguage = ManualOriginalLanguage,
        IncludeChapters = IncludeChapters,
        StripGlobalTags = StripGlobalTags,
        ClearContainerTitle = ClearContainerTitle,
        ForcedSubtitleName = ForcedSubtitleName,
        StandardSubtitleName = StandardSubtitleName,
        SdhSubtitleName = SdhSubtitleName,
        SetSdhHearingImpairedFlag = SetSdhHearingImpairedFlag,
        Naming = new OutputNamingConfig
        {
            ShowName = Naming.ShowName,
            Year = Naming.Year,
            QualityTag = Naming.QualityTag,
            OutputRootOverride = Naming.OutputRootOverride,
        },
        MkvMergePath = MkvMergePath,
        Theme = Theme,
    };
    public OutputNamingConfig Naming { get; set; } = new();

    /// <summary>Optional explicit mkvmerge.exe path.</summary>
    public string? MkvMergePath { get; set; }

    public ThemePreference Theme { get; set; } = ThemePreference.System;

    /// <summary>Fresh-install defaults: no show name, year, quality tag, or custom track rules.</summary>
    public static MuxRuleConfig CreateDefault() => new();
}
