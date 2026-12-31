namespace BatchMuxer.Core;

/// <summary>Persisted app settings in %LOCALAPPDATA%\BatchMuxer\settings.json.</summary>
public sealed class AppSettings
{
    /// <summary>Schema written by this version. Older files (missing or 0) get the one-time scaffold-default cleanup.</summary>
    public const int CurrentSchema = 1;

    public const int MinConcurrentJobs = 1;
    public const int MaxConcurrentJobsLimit = 4;
    public const int DefaultConcurrentJobs = 3;

    public int Schema { get; set; }

    public MuxRuleConfig Rules { get; set; } = MuxRuleConfig.CreateDefault();

    /// <summary>Optional default base output folder for newly loaded seasons. Null/empty: &lt;parent of season folder&gt;\MUXED.</summary>
    public string? DefaultOutputFolder { get; set; }

    /// <summary>Check for updates when the app starts.</summary>
    public bool CheckForUpdatesAtLaunch { get; set; } = true;

    /// <summary>Local date (yyyy-MM-dd) of the last counted update check. Later checks that local day send count=0.</summary>
    public string? LastCountedUpdateCheckDate { get; set; }

    /// <summary>Warn after loading a folder when episode numbers between E01 and the last episode are missing. Default on.</summary>
    public bool WarnOnMissingEpisodes { get; set; } = true;

    /// <summary>Where each line of Release Info.txt comes from. Default Auto.</summary>
    public ReleaseInfoSource ReleaseInfoSource { get; set; } = ReleaseInfoSource.Auto;

    /// <summary>Replace dots with spaces in Release Info.txt lines that come from an MKV file name. Default on.</summary>
    public bool ReplaceDotsInReleaseInfoFileNames { get; set; } = true;

    /// <summary>Maximum number of mux jobs to run concurrently (1..4). Default is 3.</summary>
    public int MaxConcurrentJobs { get; set; } = DefaultConcurrentJobs;


    /// <summary>Show job timestamps with a 24-hour clock. Default false (12-hour) for new and existing users.</summary>
    public bool Use24HourTime { get; set; }

    /// <summary>Append finished jobs to the mux history log. Default off.</summary>
    public bool MuxHistoryLogEnabled { get; set; }

    /// <summary>Folder for the mux history log. Null means Logs beside the app, or the LocalAppData fallback.</summary>
    public string? MuxHistoryLogFolder { get; set; }

    /// <summary>User-chosen mkvmerge.exe path. Null/empty: auto-detect.</summary>
    public string? MkvMergePathOverride { get; set; }

    public static int ClampConcurrentJobs(int value) => Math.Clamp(value, MinConcurrentJobs, MaxConcurrentJobsLimit);

    /// <summary>
    /// Settings saved by beta.1 contain the scaffold's "Notes About Nothing" custom rule even when the user never
    /// added it. Remove it once; rules the user adds afterwards are kept.
    /// </summary>
    public void UpgradeFromOlderSchema()
    {
        if (Schema >= CurrentSchema)
        {
            return;
        }

        Rules.CustomRules.RemoveAll(r =>
            !r.IsRegex && string.Equals(r.NamePattern.Trim(), "Notes About Nothing", StringComparison.OrdinalIgnoreCase));
        Schema = CurrentSchema;
    }

    /// <summary>Older settings stored the mkvmerge path in Rules.MkvMergePath; move it to <see cref="MkvMergePathOverride"/>.</summary>
    public void NormalizeAfterLoad()
    {
        Rules ??= MuxRuleConfig.CreateDefault();
        // Older settings don't have this value. An explicitly saved blank value means no track name.
        Rules.ForcedSubtitleName ??= "Forced";
        if (string.IsNullOrWhiteSpace(MkvMergePathOverride) && !string.IsNullOrWhiteSpace(Rules.MkvMergePath))
        {
            MkvMergePathOverride = Rules.MkvMergePath.Trim();
        }

        MkvMergePathOverride = Clean(MkvMergePathOverride);
        DefaultOutputFolder = Clean(DefaultOutputFolder);
        MaxConcurrentJobs = ClampConcurrentJobs(MaxConcurrentJobs);
        Rules.MkvMergePath = MkvMergePathOverride;
    }

    /// <summary>Copies the effective mkvmerge override back into Rules so older builds still find it.</summary>
    public void PrepareForSave()
    {
        MkvMergePathOverride = Clean(MkvMergePathOverride);
        DefaultOutputFolder = Clean(DefaultOutputFolder);
        MaxConcurrentJobs = ClampConcurrentJobs(MaxConcurrentJobs);
        Rules.MkvMergePath = MkvMergePathOverride;
    }

    private static string? Clean(string? value)
    {
        var trimmed = value?.Trim().Trim('"');
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }
}


