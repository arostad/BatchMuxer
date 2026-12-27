using BatchMuxer.Core;
using Xunit;

namespace BatchMuxer.Core.Tests;

public class PlannerTests
{
    private static string FixturePath(string name) => Path.Combine(AppContext.BaseDirectory, "Fixtures", name);

    private static MkvIdentification Load(string name) => MkvIdentification.Parse(File.ReadAllText(FixturePath(name)));

    /// <summary>Andy's Seinfeld rules: defaults plus the "Notes About Nothing" custom rule he adds for this show.</summary>
    internal static MuxRuleConfig SeinfeldRules()
    {
        var config = MuxRuleConfig.CreateDefault();
        config.CustomRules.Add(new CustomTrackRule("Notes About Nothing"));
        return config;
    }

    private static EpisodeMuxPlan PlanEpisode(string episode, MuxRuleConfig? config = null)
    {
        var before = Load($"{episode}_before.json");
        return TrackPlanner.Plan(before, config ?? SeinfeldRules(), before.FileName ?? episode);
    }

    private static string Describe(PlannedTrack t) =>
        $"{t.Type}|{t.Codec}|{t.Language}|{t.Name ?? ""}|d={(t.Default ? 1 : 0)}|f={(t.Forced ? 1 : 0)}|hi={(t.HearingImpaired ? 1 : 0)}|c={(t.Commentary ? 1 : 0)}|o={(t.Original ? 1 : 0)}";

    private static List<string> DescribeAfterFile(string episode)
    {
        var after = Load($"{episode}_after.json");
        return after.Tracks.Select(t =>
        {
            var p = t.Properties;
            var lang = LanguageCodes.Normalize(p.LanguageIetf ?? p.Language);
            return $"{t.Type}|{t.Codec}|{lang}|{p.TrackName ?? ""}|d={((p.DefaultTrack ?? false) ? 1 : 0)}|f={((p.ForcedTrack ?? false) ? 1 : 0)}|hi={((p.FlagHearingImpaired ?? false) ? 1 : 0)}|c={((p.FlagCommentary ?? false) ? 1 : 0)}|o={((p.FlagOriginal ?? false) ? 1 : 0)}";
        }).ToList();
    }

    [Theory]
    [InlineData("S03E01")]
    [InlineData("S03E02")]
    [InlineData("S03E03")]
    [InlineData("S03E04")]
    public void Plan_MatchesAndysAfterCapture(string episode)
    {
        var plan = PlanEpisode(episode);
        var expected = DescribeAfterFile(episode);

        Assert.Equal(expected, plan.After.Select(Describe).ToList());
        Assert.Equal(5, plan.After.Count);
        Assert.Equal(0, plan.AttachmentsAfter);
        Assert.True(plan.ChaptersIncluded);
        Assert.Equal(4, plan.ChapterEntriesBefore);
        Assert.True(plan.TitleCleared);
        Assert.False(plan.CanUseHeaderEditFastPath);
        Assert.StartsWith(@"C:\Media\Season03\", plan.InputPath, StringComparison.Ordinal);
    }

    [Fact]
    public void Fixtures_AreSanitized()
    {
        foreach (var file in Directory.EnumerateFiles(Path.Combine(AppContext.BaseDirectory, "Fixtures")))
        {
            var text = File.ReadAllText(file);
            Assert.DoesNotContain("Y:", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Example", text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void S03E03_CommentaryShiftsSubtitleIds_ButOutputMatchesOtherEpisodes()
    {
        var e01 = Load("S03E01_before.json");
        var e03 = Load("S03E03_before.json");

        int IdOf(MkvIdentification m, string name) => m.Tracks.Single(t => t.Properties.TrackName == name).Id;
        foreach (var name in new[] { "English | SRT", "English (SDH) | SRT", "Notes About Nothing" })
        {
            Assert.Equal(IdOf(e01, name) + 1, IdOf(e03, name));
        }

        var commentary = e03.Tracks.Single(t => t.IsAudio && t.Properties.FlagCommentary == true);
        Assert.Equal(2, commentary.Id);

        var reference = PlanEpisode("S03E01").After.Select(Describe).ToList();
        foreach (var ep in new[] { "S03E02", "S03E03", "S03E04" })
        {
            Assert.Equal(reference, PlanEpisode(ep).After.Select(Describe).ToList());
        }

        var plan03 = PlanEpisode("S03E03");
        Assert.Equal(TrackStatus.Dropped, plan03.Before.Single(t => t.SourceId == 2).Status);
        Assert.Equal(new[] { 0, 1, 4, 6, 39 }, plan03.After.Select(t => t.SourceId).ToArray());
        Assert.Equal(new[] { 0, 1, 3, 5, 38 }, PlanEpisode("S03E01").After.Select(t => t.SourceId).ToArray());
    }

    [Fact]
    public void Before_MarksDroppedTracksWithReasons()
    {
        var plan = PlanEpisode("S03E01");
        Assert.Equal(39, plan.Before.Count);
        Assert.Equal(34, plan.Before.Count(t => t.Status == TrackStatus.Dropped));
        Assert.Equal("PGS, SRT available", plan.Before.Single(t => t.SourceId == 2).DropReason);
        Assert.Equal("PGS, SRT available", plan.Before.Single(t => t.SourceId == 4).DropReason);
        Assert.Equal("non-preferred language", plan.Before.Single(t => t.SourceId == 6).DropReason);
        Assert.Equal(TrackStatus.Kept, plan.Before.Single(t => t.SourceId == 3).Status);
    }

    [Theory]
    [InlineData("Forced")]
    [InlineData("English (FORCED)")]
    [InlineData("Signs")]
    [InlineData("[Signs]")]
    [InlineData("English-forced")]
    public void ForcedRegex_IsCaseInsensitive(string name)
    {
        var plan = PlanSynthetic(Sub(2, "SubRip/SRT", "eng", name), Sub(3, "SubRip/SRT", "eng", "English | SRT"));
        Assert.Equal(SubtitleCategory.Forced, plan.After.Single(t => t.SourceId == 2).Category);
        Assert.True(plan.After.Single(t => t.SourceId == 2).Forced);
        Assert.Equal(2, plan.After.First(t => t.Type == "subtitles").SourceId);
    }

    [Theory]
    [InlineData("forcedx")]
    [InlineData("Unforced")]
    [InlineData("English forced subs")]
    public void ForcedRegex_RespectsDelimiters_AndSpaceIsNotOne(string name)
    {
        var plan = PlanSynthetic(Sub(2, "SubRip/SRT", "eng", name));
        // Not forced; a non-generic name with no custom rule is a named extra, dropped by default.
        var t = plan.Before.Single(t => t.SourceId == 2);
        Assert.NotEqual(SubtitleCategory.Forced, t.Category);
        Assert.False(t.Forced);
        Assert.Equal(TrackStatus.Dropped, t.Status);
        Assert.Equal(TrackPlanner.NamedExtraDropReason, t.DropReason);
    }

    [Theory]
    [InlineData("SDH")]
    [InlineData("English SDH")]
    [InlineData("English (sdh) | SRT")]
    [InlineData("CC")]
    [InlineData("English.cc")]
    public void SdhRegex_IsCaseInsensitive_AndSpaceIsADelimiter(string name)
    {
        var plan = PlanSynthetic(Sub(2, "SubRip/SRT", "eng", "English | SRT"), Sub(3, "SubRip/SRT", "eng", name));
        var t = plan.After.Single(x => x.SourceId == 3);
        Assert.Equal(SubtitleCategory.Sdh, t.Category);
        Assert.Equal("SDH", t.Name);
        Assert.True(t.HearingImpaired);
    }

    [Fact]
    public void SubtitleOrder_ForcedThenStandardThenSdhThenCustom()
    {
        var plan = PlanSynthetic(
            Sub(2, "SubRip/SRT", "eng", "Notes About Nothing"),
            Sub(3, "SubRip/SRT", "eng", "English (SDH) | SRT"),
            Sub(4, "SubRip/SRT", "eng", "English | SRT"),
            Sub(5, "SubRip/SRT", "eng", "English (Forced)"));

        Assert.Equal(new[] { 5, 4, 3, 2 }, plan.After.Where(t => t.Type == "subtitles").Select(t => t.SourceId).ToArray());
        Assert.Equal(new string?[] { "English (Forced)", null, "SDH", "Notes About Nothing" }, plan.After.Where(t => t.Type == "subtitles").Select(t => t.Name).ToArray());
    }

    [Fact]
    public void Pgs_IsKept_WhenNoSrtOfSameCategoryExists()
    {
        var plan = PlanSynthetic(
            Sub(2, "HDMV PGS", "eng", "English"),
            Sub(3, "HDMV PGS", "eng", "English (SDH)"));

        var subs = plan.After.Where(t => t.Type == "subtitles").ToList();
        Assert.Equal(2, subs.Count);
        Assert.All(subs, s => Assert.Equal("HDMV PGS", s.Codec));
        Assert.Null(subs[0].Name);
        Assert.Equal("SDH", subs[1].Name);
    }

    [Fact]
    public void Pgs_IsPreferred_OnlyWithinItsOwnCategory()
    {
        // Standard SRT exists, SDH exists only as PGS: SDH PGS stays.
        var plan = PlanSynthetic(
            Sub(2, "HDMV PGS", "eng", "English"),
            Sub(3, "SubRip/SRT", "eng", "English | SRT"),
            Sub(4, "HDMV PGS", "eng", "English (SDH)"));

        Assert.Equal(TrackStatus.Dropped, plan.Before.Single(t => t.SourceId == 2).Status);
        Assert.Equal(new[] { 3, 4 }, plan.After.Where(t => t.Type == "subtitles").Select(t => t.SourceId).ToArray());
    }

    [Fact]
    public void NonEnglishSubtitles_AndCommentarySubtitles_AreDropped()
    {
        var commentarySub = Sub(4, "SubRip/SRT", "eng", "Commentary");
        var plan = PlanSynthetic(Sub(2, "SubRip/SRT", "fre", "French | SRT"), Sub(3, "SubRip/SRT", "eng", "English | SRT"), commentarySub);
        Assert.Equal(new[] { 3 }, plan.After.Where(t => t.Type == "subtitles").Select(t => t.SourceId).ToArray());
        Assert.Equal("commentary", plan.Before.Single(t => t.SourceId == 4).DropReason);
    }

    [Fact]
    public void CustomRule_KeepsName_AndIsOptional()
    {
        var withRule = PlanEpisode("S03E01", SeinfeldRules());
        Assert.Equal("Notes About Nothing", withRule.After[^1].Name);
        Assert.Equal(SubtitleCategory.Custom, withRule.After[^1].Category);

        var noRules = new MuxRuleConfig();
        var without = PlanEpisode("S03E01", noRules);
        // Without the custom rule the named extra is dropped by default (the user is asked whether to add a rule).
        var notes = without.Before.Single(t => t.SourceId == 38);
        Assert.Equal(TrackStatus.Dropped, notes.Status);
        Assert.Equal(TrackPlanner.NamedExtraDropReason, notes.DropReason);
        Assert.DoesNotContain(without.After, t => t.SourceId == 38);
    }

    [Fact]
    public void Video_UndLanguage_BecomesEnglish_AndKeepsDefault()
    {
        var video = PlanEpisode("S03E02").After[0];
        Assert.Equal("eng", video.Language);
        Assert.True(video.Default);
        Assert.False(video.Original);
        Assert.True(video.Changes.HasFlag(TrackChange.LanguageChanged));
    }

    [Fact]
    public void OriginalLanguage_Auto_SetsFlagOnKeptAudioAndSubtitlesMatchingFirstAudio()
    {
        var plan = PlanEpisode("S03E03");
        Assert.False(plan.After[0].Original);
        Assert.All(plan.After.Skip(1), t => Assert.True(t.Original));
    }

    [Fact]
    public void OriginalLanguage_Disabled_ClearsFlag()
    {
        var config = MuxRuleConfig.CreateDefault();
        config.OriginalLanguageMode = OriginalLanguageMode.Disabled;
        var plan = PlanEpisode("S03E01", config);
        Assert.All(plan.After, t => Assert.False(t.Original));
        Assert.Contains("--original-flag", plan.MkvMergeArguments);
        Assert.Contains("1:no", plan.MkvMergeArguments);
        Assert.DoesNotContain("1:yes", plan.MkvMergeArguments);
    }

    [Fact]
    public void OriginalLanguage_Manual_UsesChosenLanguage()
    {
        var config = MuxRuleConfig.CreateDefault();
        config.OriginalLanguageMode = OriginalLanguageMode.Manual;
        config.ManualOriginalLanguage = "fre";
        var plan = PlanEpisode("S03E01", config);
        Assert.All(plan.After, t => Assert.False(t.Original));

        config.ManualOriginalLanguage = "en";
        plan = PlanEpisode("S03E01", config);
        Assert.False(plan.After[0].Original);
        Assert.All(plan.After.Skip(1), t => Assert.True(t.Original));
    }

    [Fact]
    public void Arguments_AlwaysStripGlobalTags_AndRespectChaptersToggle()
    {
        var plan = PlanEpisode("S03E01");
        Assert.Contains("--no-global-tags", plan.MkvMergeArguments);
        Assert.DoesNotContain("--no-chapters", plan.MkvMergeArguments);
        Assert.Contains("--no-attachments", plan.MkvMergeArguments);
        Assert.Contains("--title", plan.MkvMergeArguments);

        var config = MuxRuleConfig.CreateDefault();
        config.IncludeChapters = false;
        plan = PlanEpisode("S03E01", config);
        Assert.Contains("--no-chapters", plan.MkvMergeArguments);
        Assert.Contains("--no-global-tags", plan.MkvMergeArguments);
        Assert.False(plan.ChaptersIncluded);
    }

    [Fact]
    public void Arguments_SelectTracksBySourceId_AndOrderThem()
    {
        var args = PlanEpisode("S03E03").MkvMergeArguments.ToList();
        Assert.Equal("4,6,39", args[args.IndexOf("--subtitle-tracks") + 1]);
        Assert.Equal("1", args[args.IndexOf("--audio-tracks") + 1]);
        Assert.Equal("0:0,0:1,0:4,0:6,0:39", args[args.IndexOf("--track-order") + 1]);
        Assert.Contains("4:", args);
        Assert.Contains("6:SDH", args);
    }

    [Fact]
    public void HeaderEditFastPath_WhenNothingDroppedOrReordered()
    {
        var source = Synthetic(Sub(2, "SubRip/SRT", "eng", null));
        source.Container!.Properties.Title = null;
        var plan = TrackPlanner.Plan(source, MuxRuleConfig.CreateDefault(), "in.mkv");
        Assert.True(plan.CanUseHeaderEditFastPath);
    }

    private static MkvTrack Sub(int id, string codec, string language, string? name) => new()
    {
        Id = id,
        Type = "subtitles",
        Codec = codec,
        Properties = new MkvTrackProperties
        {
            CodecId = codec == "HDMV PGS" ? "S_HDMV/PGS" : "S_TEXT/UTF8",
            Language = language,
            LanguageIetf = language,
            TrackName = name,
            DefaultTrack = false,
            ForcedTrack = false,
        },
    };

    private static MkvIdentification Synthetic(params MkvTrack[] subs)
    {
        var m = new MkvIdentification
        {
            Container = new MkvContainer { Properties = new MkvContainerProperties() },
        };
        m.Tracks.Add(new MkvTrack { Id = 0, Type = "video", Codec = "HEVC/H.265/MPEG-H", Properties = new MkvTrackProperties { Language = "und", DefaultTrack = true } });
        m.Tracks.Add(new MkvTrack { Id = 1, Type = "audio", Codec = "DTS-HD Master Audio", Properties = new MkvTrackProperties { Language = "eng", TrackName = "DTS-HD MA 5.1", DefaultTrack = true, AudioChannels = 6 } });
        m.Tracks.AddRange(subs);
        return m;
    }

    private static EpisodeMuxPlan PlanSynthetic(params MkvTrack[] subs) =>
        TrackPlanner.Plan(Synthetic(subs), SeinfeldRules(), @"C:\Media\Season03\synthetic.mkv");
}
