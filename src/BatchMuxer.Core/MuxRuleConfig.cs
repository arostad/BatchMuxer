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

    public bool DropNonEnglishSubtitles { get; set; } = true;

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

    /// <summary>Global tags are never included. Always true.</summary>
    public bool StripGlobalTags => true;

    public bool ClearContainerTitle { get; set; } = true;

    public OutputNamingConfig Naming { get; set; } = new();

    /// <summary>Optional explicit mkvmerge.exe path.</summary>
    public string? MkvMergePath { get; set; }

    public ThemePreference Theme { get; set; } = ThemePreference.System;

    /// <summary>Fresh-install defaults: no show name, year, quality tag, or custom track rules.</summary>
    public static MuxRuleConfig CreateDefault() => new();
}
