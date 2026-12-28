using System.Globalization;
using System.Text.RegularExpressions;

namespace BatchMuxer.Core;

public enum TrackStatus
{
    Kept,
    Dropped,
}

[Flags]
public enum TrackChange
{
    None = 0,
    Renamed = 1,
    Reordered = 2,
    FlagChanged = 4,
    LanguageChanged = 8,
}

public enum SubtitleCategory
{
    None,
    Forced,
    Standard,
    Sdh,
    Custom,
}

/// <summary>One row in the Before or After pane.</summary>
public sealed class PlannedTrack
{
    public int SourceId { get; init; }
    public string Type { get; init; } = string.Empty;
    public string Codec { get; init; } = string.Empty;
    public string Language { get; init; } = "und";
    public string? Name { get; init; }
    public bool Default { get; init; }
    public bool Forced { get; init; }
    public bool HearingImpaired { get; init; }
    public bool Commentary { get; init; }
    public bool Original { get; init; }
    public int? AudioChannels { get; init; }
    public TrackStatus Status { get; init; }
    public TrackChange Changes { get; init; }
    public SubtitleCategory Category { get; init; }
    public string? DropReason { get; init; }

    /// <summary>Position in the output, or -1 when dropped.</summary>
    public int OutputIndex { get; init; } = -1;

    public string FlagsText
    {
        get
        {
            var flags = new List<string>(5);
            if (Default) flags.Add("default");
            if (Forced) flags.Add("forced");
            if (HearingImpaired) flags.Add("SDH");
            if (Commentary) flags.Add("commentary");
            if (Original) flags.Add("original");
            return string.Join(", ", flags);
        }
    }

    public string StatusText
    {
        get
        {
            if (Status == TrackStatus.Dropped)
            {
                return DropReason is null ? "Dropped" : $"Dropped: {DropReason}";
            }

            if (Changes == TrackChange.None)
            {
                return "Kept";
            }

            var parts = new List<string>(4);
            if (Changes.HasFlag(TrackChange.Renamed)) parts.Add("Renamed");
            if (Changes.HasFlag(TrackChange.Reordered)) parts.Add("Reordered");
            if (Changes.HasFlag(TrackChange.LanguageChanged)) parts.Add("Language");
            if (Changes.HasFlag(TrackChange.FlagChanged)) parts.Add("Flags");
            return "Kept, " + string.Join(", ", parts);
        }
    }
}

public sealed class EpisodeMuxPlan
{
    public required string InputPath { get; init; }
    public string? OutputPath { get; init; }
    public required IReadOnlyList<PlannedTrack> Before { get; init; }
    public required IReadOnlyList<PlannedTrack> After { get; init; }
    public int AttachmentsBefore { get; init; }
    public int AttachmentsAfter { get; init; }
    public int ChapterEntriesBefore { get; init; }
    public bool ChaptersIncluded { get; init; }
    public int GlobalTagGroupsBefore { get; init; }
    public string? TitleBefore { get; init; }
    public bool TitleCleared { get; init; }

    /// <summary>
    /// True when nothing is dropped or reordered and only header fields change, so a header edit
    /// (for example mkvpropedit) could do the job without rewriting the file.
    /// </summary>
    public bool CanUseHeaderEditFastPath { get; init; }

    public required IReadOnlyList<string> MkvMergeArguments { get; init; }
}

public static class TrackPlanner
{
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromSeconds(1);

    /// <param name="trackOverrides">
    /// Optional per-track keep/drop overrides from the Before-pane checkboxes, keyed by source track id.
    /// true forces the track to be kept, false forces it to be dropped ("manually excluded").
    /// </param>
    public static EpisodeMuxPlan Plan(
        MkvIdentification source,
        MuxRuleConfig config,
        string inputPath,
        string? outputPath = null,
        IReadOnlyDictionary<int, bool>? trackOverrides = null,
        bool? keepChaptersOverride = null,
        IReadOnlyDictionary<int, string>? trackNameOverrides = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(config);

        // A hand-edited settings file can hold an invalid regex; fall back to the factory pattern instead of crashing.
        var defaults = MuxRuleConfig.CreateDefault();
        var forced = CompileOrDefault(config.ForcedSubtitleRegex, defaults.ForcedSubtitleRegex);
        var sdh = CompileOrDefault(config.SdhSubtitleRegex, defaults.SdhSubtitleRegex);
        var commentary = new Regex(config.CommentaryNameRegex, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeout);

        var decisions = new Dictionary<int, Decision>();
        var keptAudio = new List<MkvTrack>();
        var keptVideo = new List<MkvTrack>();
        var subs = new List<(MkvTrack Track, SubtitleCategory Category, CustomTrackRule? Rule)>();

        foreach (var track in source.Tracks)
        {
            if (track.IsVideo)
            {
                keptVideo.Add(track);
            }
            else if (track.IsAudio)
            {
                if (config.DropCommentaryTracks && IsCommentary(track, commentary))
                {
                    decisions[track.Id] = Decision.Drop("commentary");
                }
                else
                {
                    keptAudio.Add(track);
                }
            }
            else if (track.IsSubtitle)
            {
                var rule = MatchCustom(track, config);
                if (config.DropCommentaryTracks && rule is null && IsCommentary(track, commentary))
                {
                    decisions[track.Id] = Decision.Drop("commentary");
                    continue;
                }

                if (config.DropNonEnglishSubtitles && rule is null && !config.IsPreferredLanguage(track.Properties.Language, track.Properties.LanguageIetf))
                {
                    decisions[track.Id] = Decision.Drop("non-preferred language");
                    continue;
                }

                var category = Classify(track, rule, forced, sdh);

                // A named English extra (for example "Trivia") is only kept when a custom rule matches it.
                // Otherwise it is dropped and the user is asked whether to add it to Custom track rules.
                if (rule is null && category == SubtitleCategory.Custom)
                {
                    decisions[track.Id] = Decision.Drop(NamedExtraDropReason);
                }

                subs.Add((track, category, rule));
            }
        }

        ApplyTrackOverrides(source, config, trackOverrides, decisions, keptVideo, keptAudio, subs, forced, sdh);

        if (config.PreferSrtOverPgs)
        {
            foreach (var group in subs.GroupBy(s => (s.Category, Key: PreferenceGroupKey(s.Category, s.Rule, s.Track))))
            {
                if (!group.Any(s => IsSrt(s.Track)))
                {
                    continue;
                }

                foreach (var s in group.Where(s => IsPgs(s.Track)))
                {
                    if (!decisions.ContainsKey(s.Track.Id) && !IsForcedKeep(trackOverrides, s.Track.Id))
                    {
                        decisions[s.Track.Id] = Decision.Drop("PGS, SRT available");
                    }
                }
            }
        }

        var keptSubs = subs
            .Where(s => !decisions.ContainsKey(s.Track.Id))
            .OrderBy(s => CategoryOrder(s.Category))
            .ThenBy(s => s.Track.Id)
            .ToList();

        var ordered = new List<MkvTrack>();
        ordered.AddRange(keptVideo);
        ordered.AddRange(keptAudio);
        ordered.AddRange(keptSubs.Select(s => s.Track));

        var firstAudioLanguage = keptAudio.Count > 0
            ? LanguageCodes.Normalize(keptAudio[0].Properties.LanguageIetf ?? keptAudio[0].Properties.Language)
            : "und";
        string? originalLanguage = config.OriginalLanguageMode switch
        {
            OriginalLanguageMode.AutoFromFirstAudio => firstAudioLanguage,
            OriginalLanguageMode.Manual => LanguageCodes.Normalize(config.ManualOriginalLanguage),
            _ => null,
        };

        var categoryById = keptSubs.ToDictionary(s => s.Track.Id, s => s.Category);
        var sourceOrderKept = source.Tracks.Where(t => ordered.Contains(t)).Select(t => t.Id).ToList();

        var after = new List<PlannedTrack>();
        for (var i = 0; i < ordered.Count; i++)
        {
            var t = ordered[i];
            var p = t.Properties;
            var category = categoryById.GetValueOrDefault(t.Id, SubtitleCategory.None);
            var language = LanguageCodes.Normalize(p.LanguageIetf ?? p.Language);
            var name = string.IsNullOrEmpty(p.TrackName) ? null : p.TrackName;
            var forcedFlag = p.ForcedTrack ?? false;
            var hi = p.FlagHearingImpaired ?? false;

            if (t.IsVideo && LanguageCodes.IsUndefined(p.Language) && LanguageCodes.IsUndefined(p.LanguageIetf))
            {
                language = LanguageCodes.Normalize(config.VideoDefaultLanguage);
            }

            if (t.IsSubtitle)
            {
                switch (category)
                {
                    case SubtitleCategory.Forced:
                        forcedFlag = true;
                        // Every kept Forced English subtitle is labeled "Forced", named or not
                        // ("English (Forced)", "Forced English", "English (Forced) | SRT").
                        // An explicit After-side rename is applied afterwards and still wins.
                        name = "Forced";
                        break;
                    case SubtitleCategory.Standard:
                        name = string.IsNullOrWhiteSpace(config.StandardSubtitleName) ? null : config.StandardSubtitleName.Trim();
                        forcedFlag = false;
                        break;
                    case SubtitleCategory.Sdh:
                        name = string.IsNullOrWhiteSpace(config.SdhSubtitleName) ? null : config.SdhSubtitleName.Trim();
                        if (config.SetSdhHearingImpairedFlag)
                        {
                            hi = true;
                        }
                        forcedFlag = false;
                        break;
                    case SubtitleCategory.Custom:
                        break;
                }
            }

            var original = false;
            if (!t.IsVideo && originalLanguage is not null && originalLanguage != "und")
            {
                original = LanguageCodes.SameLanguage(language, originalLanguage);
            }

            var changes = TrackChange.None;
            var sourceName = string.IsNullOrEmpty(p.TrackName) ? null : p.TrackName;
            if (!string.Equals(sourceName, name, StringComparison.Ordinal)) changes |= TrackChange.Renamed;
            if (language != LanguageCodes.Normalize(p.LanguageIetf ?? p.Language)) changes |= TrackChange.LanguageChanged;
            if (forcedFlag != (p.ForcedTrack ?? false) || hi != (p.FlagHearingImpaired ?? false) || original != (p.FlagOriginal ?? false)) changes |= TrackChange.FlagChanged;
            if (sourceOrderKept.IndexOf(t.Id) != i) changes |= TrackChange.Reordered;

            after.Add(new PlannedTrack
            {
                SourceId = t.Id,
                Type = t.Type,
                Codec = t.Codec ?? string.Empty,
                Language = language,
                Name = name,
                Default = p.DefaultTrack ?? false,
                Forced = forcedFlag,
                HearingImpaired = hi,
                Commentary = p.FlagCommentary ?? false,
                Original = original,
                AudioChannels = p.AudioChannels,
                Status = TrackStatus.Kept,
                Changes = changes,
                Category = category,
                OutputIndex = i,
            });
        }

        EnsureDefaultFlags(source, after);

        var before = source.Tracks.Select(t =>
        {
            var p = t.Properties;
            var dropped = decisions.TryGetValue(t.Id, out var d);
            var planned = after.FirstOrDefault(a => a.SourceId == t.Id);
            return new PlannedTrack
            {
                SourceId = t.Id,
                Type = t.Type,
                Codec = t.Codec ?? string.Empty,
                Language = LanguageCodes.Normalize(p.LanguageIetf ?? p.Language),
                Name = string.IsNullOrEmpty(p.TrackName) ? null : p.TrackName,
                Default = p.DefaultTrack ?? false,
                Forced = p.ForcedTrack ?? false,
                HearingImpaired = p.FlagHearingImpaired ?? false,
                Commentary = p.FlagCommentary ?? false,
                Original = p.FlagOriginal ?? false,
                AudioChannels = p.AudioChannels,
                Status = dropped ? TrackStatus.Dropped : TrackStatus.Kept,
                Changes = planned?.Changes ?? TrackChange.None,
                Category = planned?.Category ?? SubtitleCategory.None,
                DropReason = dropped ? d!.Reason : null,
                OutputIndex = planned?.OutputIndex ?? -1,
            };
        }).ToList();

        ApplyTrackNameOverrides(source, after, trackNameOverrides);

        var attachmentsAfter = config.DropAllAttachments ? 0 : source.Attachments.Count;
        var chaptersIncluded = source.ChapterEntries > 0 && (keepChaptersOverride ?? config.IncludeChapters);
        var reordered = after.Any(a => a.Changes.HasFlag(TrackChange.Reordered));
        var fastPath = after.Count == source.Tracks.Count
            && !reordered
            && attachmentsAfter == source.Attachments.Count
            && (chaptersIncluded || source.ChapterEntries == 0);

        return new EpisodeMuxPlan
        {
            InputPath = inputPath,
            OutputPath = outputPath,
            Before = before,
            After = after,
            AttachmentsBefore = source.Attachments.Count,
            AttachmentsAfter = attachmentsAfter,
            ChapterEntriesBefore = source.ChapterEntries,
            ChaptersIncluded = chaptersIncluded,
            GlobalTagGroupsBefore = source.GlobalTags.Count,
            TitleBefore = source.Container?.Properties.Title,
            TitleCleared = config.ClearContainerTitle,
            CanUseHeaderEditFastPath = fastPath,
            MkvMergeArguments = BuildArguments(source, config, after, ordered, inputPath, outputPath, chaptersIncluded),
        };
    }

    private static List<string> BuildArguments(MkvIdentification source, MuxRuleConfig config, List<PlannedTrack> after, List<MkvTrack> ordered, string inputPath, string? outputPath, bool chaptersIncluded)
    {
        var args = new List<string> { "--gui-mode" };
        if (outputPath is not null)
        {
            args.Add("--output");
            args.Add(outputPath);
        }

        if (config.ClearContainerTitle)
        {
            args.Add("--title");
            args.Add(string.Empty);
        }

        if (config.StripGlobalTags)
        {
            args.Add("--no-global-tags");
            args.Add("--no-track-tags");
        }

        if (config.DropAllAttachments)
        {
            args.Add("--no-attachments");
        }

        // Drop chapters when the global setting (or this episode's override) says so, and always when the file has none.
        if (!chaptersIncluded)
        {
            args.Add("--no-chapters");
        }

        AddSelection(args, "--video-tracks", ordered.Where(t => t.IsVideo), source.Tracks.Any(t => t.IsVideo));
        AddSelection(args, "--audio-tracks", ordered.Where(t => t.IsAudio), source.Tracks.Any(t => t.IsAudio));
        AddSelection(args, "--subtitle-tracks", ordered.Where(t => t.IsSubtitle), source.Tracks.Any(t => t.IsSubtitle));

        if (ordered.Count > 0)
        {
            args.Add("--track-order");
            args.Add(string.Join(",", ordered.Select(t => "0:" + t.Id.ToString(CultureInfo.InvariantCulture))));
        }

        foreach (var a in after)
        {
            var id = a.SourceId.ToString(CultureInfo.InvariantCulture);
            var src = source.Tracks.First(t => t.Id == a.SourceId).Properties;

            if (a.Language != LanguageCodes.Normalize(src.LanguageIetf ?? src.Language) || (a.Type == "video" && LanguageCodes.IsUndefined(src.Language)))
            {
                args.Add("--language");
                args.Add($"{id}:{a.Language}");
            }

            var srcName = string.IsNullOrEmpty(src.TrackName) ? null : src.TrackName;
            if (!string.Equals(srcName, a.Name, StringComparison.Ordinal))
            {
                args.Add("--track-name");
                args.Add($"{id}:{a.Name ?? string.Empty}");
            }

            if (a.Default != (src.DefaultTrack ?? false))
            {
                args.Add("--default-track-flag");
                args.Add($"{id}:{(a.Default ? "yes" : "no")}");
            }

            if (a.Type == "subtitles")
            {
                if (a.Forced != (src.ForcedTrack ?? false))
                {
                    args.Add("--forced-display-flag");
                    args.Add($"{id}:{(a.Forced ? "yes" : "no")}");
                }

                if (a.HearingImpaired != (src.FlagHearingImpaired ?? false))
                {
                    args.Add("--hearing-impaired-flag");
                    args.Add($"{id}:{(a.HearingImpaired ? "yes" : "no")}");
                }
            }

            if (a.Type != "video" || (src.FlagOriginal ?? false))
            {
                args.Add("--original-flag");
                args.Add($"{id}:{(a.Original ? "yes" : "no")}");
            }
        }

        args.Add(inputPath);
        return args;
    }

    private static void AddSelection(List<string> args, string option, IEnumerable<MkvTrack> kept, bool anyInSource)
    {
        if (!anyInSource)
        {
            return;
        }

        var ids = kept.Select(t => t.Id.ToString(CultureInfo.InvariantCulture)).ToList();
        args.Add(option);
        args.Add(ids.Count == 0 ? "!" : string.Join(",", ids));
    }

    private static Regex CompileOrDefault(string? pattern, string fallback)
    {
        const RegexOptions options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        if (!string.IsNullOrWhiteSpace(pattern))
        {
            try
            {
                return new Regex(pattern, options, RegexTimeout);
            }
            catch (ArgumentException)
            {
            }
        }

        return new Regex(fallback, options, RegexTimeout);
    }

    private static bool IsCommentary(MkvTrack track, Regex commentary) =>
        track.Properties.FlagCommentary == true || commentary.IsMatch(track.Properties.TrackName ?? string.Empty);

    private static CustomTrackRule? MatchCustom(MkvTrack track, MuxRuleConfig config)
    {
        var name = track.Properties.TrackName ?? string.Empty;
        foreach (var rule in config.CustomRules)
        {
            if (!rule.Enabled || string.IsNullOrWhiteSpace(rule.NamePattern))
            {
                continue;
            }

            var hit = rule.IsRegex
                ? Regex.IsMatch(name, rule.NamePattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeout)
                : string.Equals(name.Trim(), rule.NamePattern.Trim(), StringComparison.OrdinalIgnoreCase);
            if (hit)
            {
                return rule;
            }
        }

        return null;
    }

    private static SubtitleCategory Classify(MkvTrack track, CustomTrackRule? rule, Regex forced, Regex sdh)
    {
        if (rule is not null)
        {
            return SubtitleCategory.Custom;
        }

        var name = track.Properties.TrackName ?? string.Empty;
        if (forced.IsMatch(name))
        {
            return SubtitleCategory.Forced;
        }

        // An unnamed subtitle with the forced flag set is a forced track even though its name says nothing.
        if (string.IsNullOrWhiteSpace(name) && track.Properties.ForcedTrack == true)
        {
            return SubtitleCategory.Forced;
        }

        if (sdh.IsMatch(name) || track.Properties.FlagHearingImpaired == true)
        {
            return SubtitleCategory.Sdh;
        }

        // A named English extra (for example "Notes About Nothing") is treated like a custom track: it keeps
        // its name and sorts after SDH. Without a matching custom rule it is dropped by default.
        return IsGenericStandardSubtitleName(name) ? SubtitleCategory.Standard : SubtitleCategory.Custom;
    }

    /// <summary>
    /// Words that, alone or combined, make up a plain "standard English" subtitle name. Any other word
    /// means the name identifies a distinct extra track.
    /// </summary>
    private static readonly HashSet<string> GenericSubtitleWords = new(StringComparer.Ordinal)
    {
        "english", "eng", "en",
        "us", "uk", "united", "states", "kingdom",
        "srt", "subrip", "pgs", "hdmv", "vobsub", "ass", "ssa", "utf", "8", "text",
        "full", "standard", "regular", "default", "normal", "subtitles", "subtitle", "subs",
    };

    internal static bool IsGenericStandardSubtitleName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return true;
        }

        var chars = name.ToLowerInvariant().Select(ch => char.IsLetterOrDigit(ch) ? ch : ' ').ToArray();
        var words = new string(chars).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return words.All(GenericSubtitleWords.Contains);
    }

    /// <summary>
    /// Prefer-SRT grouping: Forced, Standard and SDH group by category. Custom tracks group by their
    /// custom rule pattern, or by normalized track name for automatically detected named extras, so a
    /// named extra is only replaced by an SRT of the same name.
    /// </summary>
    private static string PreferenceGroupKey(SubtitleCategory category, CustomTrackRule? rule, MkvTrack track)
    {
        if (category != SubtitleCategory.Custom)
        {
            return string.Empty;
        }

        var key = rule is not null ? rule.NamePattern : track.Properties.TrackName;
        return key?.Trim().ToLowerInvariant() ?? string.Empty;
    }

    private static int CategoryOrder(SubtitleCategory c) => c switch
    {
        SubtitleCategory.Forced => 0,
        SubtitleCategory.Standard => 1,
        SubtitleCategory.Sdh => 2,
        SubtitleCategory.Custom => 3,
        _ => 4,
    };

    private static bool IsSrt(MkvTrack t) =>
        string.Equals(t.Properties.CodecId, "S_TEXT/UTF8", StringComparison.OrdinalIgnoreCase)
        || (t.Codec?.Contains("SubRip", StringComparison.OrdinalIgnoreCase) ?? false);

    private static bool IsPgs(MkvTrack t) =>
        string.Equals(t.Properties.CodecId, "S_HDMV/PGS", StringComparison.OrdinalIgnoreCase)
        || (t.Codec?.Contains("PGS", StringComparison.OrdinalIgnoreCase) ?? false);

    private sealed record Decision(string Reason)
    {
        public static Decision Drop(string reason) => new(reason);
    }
    public const string NamedExtraDropReason = "named extra subtitle (not in custom rules)";
    public const string ManualDropReason = "manually excluded";



    /// <summary>
    /// When no kept video track is default, the first kept video track becomes default.
    /// Same for kept audio. An existing kept default is left alone. Subtitle defaults are not changed.
    /// </summary>
    private static void EnsureDefaultFlags(MkvIdentification source, List<PlannedTrack> after)
    {
        EnsureDefaultForType(source, after, "video");
        EnsureDefaultForType(source, after, "audio");
    }

    private static void EnsureDefaultForType(MkvIdentification source, List<PlannedTrack> after, string type)
    {
        var kept = after
            .Where(a => a.Type == type && a.Status == TrackStatus.Kept)
            .OrderBy(a => a.OutputIndex)
            .ToList();
        if (kept.Count == 0 || kept.Any(a => a.Default))
        {
            return;
        }

        var target = kept[0];
        var index = after.IndexOf(target);
        var srcDefault = source.Tracks.First(t => t.Id == target.SourceId).Properties.DefaultTrack ?? false;
        var changes = target.Changes;
        if (!srcDefault)
        {
            changes |= TrackChange.FlagChanged;
        }

        after[index] = new PlannedTrack
        {
            SourceId = target.SourceId,
            Type = target.Type,
            Codec = target.Codec,
            Language = target.Language,
            Name = target.Name,
            Default = true,
            Forced = target.Forced,
            HearingImpaired = target.HearingImpaired,
            Commentary = target.Commentary,
            Original = target.Original,
            AudioChannels = target.AudioChannels,
            Status = target.Status,
            Changes = changes,
            Category = target.Category,
            DropReason = target.DropReason,
            OutputIndex = target.OutputIndex,
        };
    }

    /// <summary>
    /// After-pane renames, keyed by source track id. A blank value clears the output track name.
    /// Applied after the rule-based names so a manual rename wins.
    /// </summary>
    private static void ApplyTrackNameOverrides(
        MkvIdentification source,
        List<PlannedTrack> after,
        IReadOnlyDictionary<int, string>? overrides)
    {
        if (overrides is null || overrides.Count == 0)
        {
            return;
        }

        for (var i = 0; i < after.Count; i++)
        {
            var a = after[i];
            if (!overrides.TryGetValue(a.SourceId, out var requested))
            {
                continue;
            }

            var newName = string.IsNullOrWhiteSpace(requested) ? null : requested.Trim();
            var src = source.Tracks.First(t => t.Id == a.SourceId).Properties;
            var sourceName = string.IsNullOrEmpty(src.TrackName) ? null : src.TrackName;
            var changes = a.Changes;
            if (!string.Equals(sourceName, newName, StringComparison.Ordinal))
            {
                changes |= TrackChange.Renamed;
            }
            else
            {
                changes &= ~TrackChange.Renamed;
            }

            after[i] = new PlannedTrack
            {
                SourceId = a.SourceId,
                Type = a.Type,
                Codec = a.Codec,
                Language = a.Language,
                Name = newName,
                Default = a.Default,
                Forced = a.Forced,
                HearingImpaired = a.HearingImpaired,
                Commentary = a.Commentary,
                Original = a.Original,
                AudioChannels = a.AudioChannels,
                Status = a.Status,
                Changes = changes,
                Category = a.Category,
                DropReason = a.DropReason,
                OutputIndex = a.OutputIndex,
            };
        }
    }

    private static bool IsForcedKeep(IReadOnlyDictionary<int, bool>? overrides, int id) =>
        overrides is not null && overrides.TryGetValue(id, out var keep) && keep;

    private static void ApplyTrackOverrides(
        MkvIdentification source,
        MuxRuleConfig config,
        IReadOnlyDictionary<int, bool>? overrides,
        Dictionary<int, Decision> decisions,
        List<MkvTrack> keptVideo,
        List<MkvTrack> keptAudio,
        List<(MkvTrack Track, SubtitleCategory Category, CustomTrackRule? Rule)> subs,
        Regex forced,
        Regex sdh)
    {
        if (overrides is null || overrides.Count == 0)
        {
            return;
        }

        foreach (var track in source.Tracks)
        {
            if (!overrides.TryGetValue(track.Id, out var keep))
            {
                continue;
            }

            if (!keep)
            {
                decisions[track.Id] = Decision.Drop(ManualDropReason);
                keptVideo.Remove(track);
                keptAudio.Remove(track);
                continue;
            }

            decisions.Remove(track.Id);
            if (track.IsVideo && !keptVideo.Contains(track))
            {
                keptVideo.Add(track);
            }
            else if (track.IsAudio && !keptAudio.Contains(track))
            {
                keptAudio.Add(track);
            }
            else if (track.IsSubtitle && subs.All(s => s.Track.Id != track.Id))
            {
                // Dropped early (non-preferred language or commentary): keep it in its natural category.
                var rule = MatchCustom(track, config);
                var category = Classify(track, rule, forced, sdh);
                subs.Add((track, category, rule));
            }
        }

        keptVideo.Sort((a, b) => a.Id.CompareTo(b.Id));
        keptAudio.Sort((a, b) => source.Tracks.IndexOf(a).CompareTo(source.Tracks.IndexOf(b)));
    }

    /// <summary>A named English extra subtitle: preferred language, not commentary, not forced/SDH, non-generic name, no custom rule.</summary>
    private static bool IsUnmatchedNamedExtra(MkvTrack track, MuxRuleConfig config, Regex forced, Regex sdh, Regex commentary)
    {
        if (!track.IsSubtitle || MatchCustom(track, config) is not null)
        {
            return false;
        }

        if (config.DropCommentaryTracks && IsCommentary(track, commentary))
        {
            return false;
        }

        if (config.DropNonEnglishSubtitles && !config.IsPreferredLanguage(track.Properties.Language, track.Properties.LanguageIetf))
        {
            return false;
        }

        return Classify(track, null, forced, sdh) == SubtitleCategory.Custom;
    }

    private static (Regex Forced, Regex Sdh, Regex Commentary) CompileClassifiers(MuxRuleConfig config)
    {
        var defaults = MuxRuleConfig.CreateDefault();
        return (
            CompileOrDefault(config.ForcedSubtitleRegex, defaults.ForcedSubtitleRegex),
            CompileOrDefault(config.SdhSubtitleRegex, defaults.SdhSubtitleRegex),
            new Regex(config.CommentaryNameRegex, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeout));
    }

    /// <summary>
    /// Unique non-generic named English subtitle track names across the loaded episodes that no custom rule matches,
    /// with the number of episodes containing each name.
    /// </summary>
    public static IReadOnlyList<NamedExtraSubtitle> FindUnmatchedNamedExtraSubtitles(IEnumerable<MkvIdentification> sources, MuxRuleConfig config)
    {
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(config);
        var (forced, sdh, commentary) = CompileClassifiers(config);

        var order = new List<string>();
        var display = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var episodes = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        foreach (var source in sources)
        {
            if (source is null)
            {
                continue;
            }

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var track in source.Tracks)
            {
                if (!IsUnmatchedNamedExtra(track, config, forced, sdh, commentary))
                {
                    continue;
                }

                var name = track.Properties.TrackName!.Trim();
                if (!seen.Add(name))
                {
                    continue;
                }

                if (!display.ContainsKey(name))
                {
                    display[name] = name;
                    order.Add(name);
                    episodes[name] = 0;
                }

                episodes[name]++;
            }
        }

        return order.Select(k => new NamedExtraSubtitle(display[k], episodes[k])).ToList();
    }

    /// <summary>
    /// Tracks in the other loaded episodes that match <paramref name="track"/>:
    /// with a track name, same type and case-insensitive trimmed name; without a name, same type, normalized language
    /// and codec (plus the same forced/SDH classification for subtitles).
    /// </summary>
    public static IReadOnlyList<TrackMatch> FindMatchingTracksInOtherEpisodes(
        IReadOnlyList<MkvIdentification?> episodes,
        int episodeIndex,
        MkvTrack track,
        MuxRuleConfig config)
    {
        ArgumentNullException.ThrowIfNull(episodes);
        ArgumentNullException.ThrowIfNull(track);
        ArgumentNullException.ThrowIfNull(config);
        var (forced, sdh, _) = CompileClassifiers(config);
        var matches = new List<TrackMatch>();

        for (var i = 0; i < episodes.Count; i++)
        {
            if (i == episodeIndex || episodes[i] is not { } other)
            {
                continue;
            }

            foreach (var candidate in other.Tracks)
            {
                if (TracksMatch(track, candidate, forced, sdh))
                {
                    matches.Add(new TrackMatch(i, candidate.Id));
                }
            }
        }

        return matches;
    }

    private static bool TracksMatch(MkvTrack a, MkvTrack b, Regex forced, Regex sdh)
    {
        if (!string.Equals(a.Type, b.Type, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var nameA = a.Properties.TrackName?.Trim() ?? string.Empty;
        var nameB = b.Properties.TrackName?.Trim() ?? string.Empty;
        if (nameA.Length > 0)
        {
            return string.Equals(nameA, nameB, StringComparison.OrdinalIgnoreCase);
        }

        if (nameB.Length > 0)
        {
            return false;
        }

        if (LanguageCodes.Normalize(a.Properties.LanguageIetf ?? a.Properties.Language) != LanguageCodes.Normalize(b.Properties.LanguageIetf ?? b.Properties.Language))
        {
            return false;
        }

        if (!string.Equals(a.Codec ?? string.Empty, b.Codec ?? string.Empty, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (a.IsSubtitle)
        {
            return SubtitleFlags(a, forced, sdh) == SubtitleFlags(b, forced, sdh);
        }

        return true;
    }

    private static (bool Forced, bool Sdh) SubtitleFlags(MkvTrack t, Regex forced, Regex sdh)
    {
        var name = t.Properties.TrackName ?? string.Empty;
        var isForced = t.Properties.ForcedTrack == true || forced.IsMatch(name);
        var isSdh = !isForced && (sdh.IsMatch(name) || t.Properties.FlagHearingImpaired == true);
        return (isForced, isSdh);
    }
}

/// <summary>A named English extra subtitle found in loaded episodes, and how many episodes contain it.</summary>
public sealed record NamedExtraSubtitle(string Name, int EpisodeCount);

/// <summary>A track in another loaded episode (index into the episode list) that matches a toggled track.</summary>
public sealed record TrackMatch(int EpisodeIndex, int SourceId);
