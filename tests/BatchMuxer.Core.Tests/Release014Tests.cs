using BatchMuxer.Core;
using Xunit;

namespace BatchMuxer.Core.Tests;

public class Release014Tests
{
    private static MkvTrack Track(int id, string type, string codec, string lang, string? name, bool forced = false, bool hi = false) => new()
    {
        Id = id,
        Type = type,
        Codec = codec,
        Properties = new MkvTrackProperties
        {
            CodecId = codec == "HDMV PGS" ? "S_HDMV/PGS" : codec == "SubRip/SRT" ? "S_TEXT/UTF8" : null,
            Language = lang,
            LanguageIetf = lang,
            TrackName = name,
            ForcedTrack = forced,
            FlagHearingImpaired = hi,
        },
    };

    private static MkvIdentification Source(params MkvTrack[] extra)
    {
        var m = new MkvIdentification { Container = new MkvContainer { Properties = new MkvContainerProperties() } };
        m.Tracks.Add(Track(0, "video", "HEVC/H.265/MPEG-H", "und", null));
        m.Tracks.Add(Track(1, "audio", "DTS-HD Master Audio", "eng", "DTS-HD MA 5.1"));
        m.Tracks.AddRange(extra);
        return m;
    }

    private static MuxRuleConfig RulesWith(params string[] names)
    {
        var c = MuxRuleConfig.CreateDefault();
        foreach (var n in names) c.CustomRules.Add(new CustomTrackRule(n));
        return c;
    }

    [Fact]
    public void FindUnmatchedNamedExtraSubtitles_ListsUniqueNamesWithEpisodeCounts_SkippingRuledAndGeneric()
    {
        var eps = new[]
        {
            Source(Track(2, "subtitles", "SubRip/SRT", "eng", "English | SRT"), Track(3, "subtitles", "SubRip/SRT", "eng", "Notes About Nothing"), Track(4, "subtitles", "HDMV PGS", "eng", "notes about nothing"), Track(5, "subtitles", "SubRip/SRT", "eng", "Trivia")),
            Source(Track(2, "subtitles", "SubRip/SRT", "eng", "English | SRT"), Track(3, "subtitles", "SubRip/SRT", "eng", "Notes About Nothing"), Track(6, "subtitles", "SubRip/SRT", "fre", "Notes FR"), Track(7, "subtitles", "SubRip/SRT", "eng", "Commentary Trivia")),
            Source(Track(2, "subtitles", "SubRip/SRT", "eng", "English (SDH) | SRT"), Track(3, "subtitles", "SubRip/SRT", "eng", "Trivia (Forced)")),
        };

        var found = TrackPlanner.FindUnmatchedNamedExtraSubtitles(eps, MuxRuleConfig.CreateDefault());
        Assert.Equal(new[] { "Notes About Nothing", "Trivia" }, found.Select(f => f.Name).ToArray());
        Assert.Equal(new[] { 2, 1 }, found.Select(f => f.EpisodeCount).ToArray());

        var ruled = TrackPlanner.FindUnmatchedNamedExtraSubtitles(eps, RulesWith("NOTES ABOUT NOTHING"));
        Assert.Equal(new[] { "Trivia" }, ruled.Select(f => f.Name).ToArray());
    }

    [Fact]
    public void Override_ForceKeepsDroppedNamedExtra_KeepsName_SortsAfterSdh_AndRenumbers()
    {
        var src = Source(
            Track(2, "subtitles", "SubRip/SRT", "eng", "English | SRT"),
            Track(3, "subtitles", "SubRip/SRT", "eng", "English (SDH) | SRT"),
            Track(4, "subtitles", "SubRip/SRT", "eng", "Trivia"));

        var plan = TrackPlanner.Plan(src, MuxRuleConfig.CreateDefault(), "in.mkv", null, new Dictionary<int, bool> { [4] = true });
        var trivia = plan.After.Single(t => t.SourceId == 4);
        Assert.Equal("Trivia", trivia.Name);
        Assert.Equal(SubtitleCategory.Custom, trivia.Category);
        Assert.Equal(new[] { 0, 1, 2, 3, 4 }, plan.After.Select(t => t.SourceId).ToArray());
        Assert.Equal(4, trivia.OutputIndex);
        var args = plan.MkvMergeArguments.ToList();
        Assert.Equal("0:0,0:1,0:2,0:3,0:4", args[args.IndexOf("--track-order") + 1]);
    }

    [Fact]
    public void Override_ForceDropsKeptTrack_MarksManuallyExcluded_AndRenumbers()
    {
        var src = Source(
            Track(2, "subtitles", "SubRip/SRT", "eng", "English | SRT"),
            Track(3, "subtitles", "SubRip/SRT", "eng", "English (SDH) | SRT"));

        var plan = TrackPlanner.Plan(src, MuxRuleConfig.CreateDefault(), "in.mkv", null, new Dictionary<int, bool> { [2] = false });
        var std = plan.Before.Single(t => t.SourceId == 2);
        Assert.Equal(TrackStatus.Dropped, std.Status);
        Assert.Equal("manually excluded", std.DropReason);
        Assert.Equal(new[] { 0, 1, 3 }, plan.After.Select(t => t.SourceId).ToArray());
        Assert.Equal(new[] { 0, 1, 2 }, plan.After.Select(t => t.OutputIndex).ToArray());
        var args = plan.MkvMergeArguments.ToList();
        Assert.Equal("3", args[args.IndexOf("--subtitle-tracks") + 1]);
    }

    [Fact]
    public void Override_ForceKeepsNonEnglishSubtitle_AndCommentaryAudio()
    {
        var commentary = Track(5, "audio", "AC3", "eng", "Commentary");
        commentary.Properties.FlagCommentary = true;
        var src = Source(Track(2, "subtitles", "SubRip/SRT", "fre", "French | SRT"), commentary);

        var before = TrackPlanner.Plan(src, MuxRuleConfig.CreateDefault(), "in.mkv");
        Assert.Equal(TrackStatus.Dropped, before.Before.Single(t => t.SourceId == 2).Status);
        Assert.Equal(TrackStatus.Dropped, before.Before.Single(t => t.SourceId == 5).Status);

        var plan = TrackPlanner.Plan(src, MuxRuleConfig.CreateDefault(), "in.mkv", null, new Dictionary<int, bool> { [2] = true, [5] = true });
        Assert.Contains(plan.After, t => t.SourceId == 2);
        Assert.Contains(plan.After, t => t.SourceId == 5);
        Assert.Equal(new[] { 0, 1, 5 }, plan.After.Where(t => t.Type != "subtitles").Select(t => t.SourceId).ToArray());
    }

    [Fact]
    public void Override_ForceKeepPgs_IsNotDroppedByPreferSrt()
    {
        var src = Source(
            Track(2, "subtitles", "HDMV PGS", "eng", "English"),
            Track(3, "subtitles", "SubRip/SRT", "eng", "English | SRT"));
        var plan = TrackPlanner.Plan(src, MuxRuleConfig.CreateDefault(), "in.mkv", null, new Dictionary<int, bool> { [2] = true });
        Assert.Equal(TrackStatus.Kept, plan.Before.Single(t => t.SourceId == 2).Status);
        Assert.Contains(plan.After, t => t.SourceId == 3);
    }

    [Fact]
    public void FindMatchingTracks_ByName_IsCaseInsensitiveAndTrimmed_SameTypeOnly()
    {
        var e0 = Source(Track(4, "subtitles", "SubRip/SRT", "eng", "Trivia"));
        var e1 = Source(Track(7, "subtitles", "HDMV PGS", "eng", " trivia "), Track(8, "audio", "AC3", "eng", "Trivia"));
        var e2 = Source(Track(9, "subtitles", "SubRip/SRT", "eng", "Notes"));
        var eps = new MkvIdentification?[] { e0, e1, e2 };

        var matches = TrackPlanner.FindMatchingTracksInOtherEpisodes(eps, 0, e0.Tracks.Single(t => t.Id == 4), MuxRuleConfig.CreateDefault());
        Assert.Equal(new[] { new TrackMatch(1, 7) }, matches.ToArray());
    }

    [Fact]
    public void FindMatchingTracks_Unnamed_UsesTypeLanguageCodecAndSubtitleFlags()
    {
        var e0 = Source(Track(2, "subtitles", "SubRip/SRT", "eng", null));
        var e1 = Source(
            Track(2, "subtitles", "SubRip/SRT", "eng", ""),
            Track(3, "subtitles", "HDMV PGS", "eng", null),
            Track(4, "subtitles", "SubRip/SRT", "fre", null),
            Track(5, "subtitles", "SubRip/SRT", "eng", null, forced: true),
            Track(6, "subtitles", "SubRip/SRT", "eng", "English"));
        var e2 = Source(Track(2, "subtitles", "SubRip/SRT", "eng", null, hi: true));
        var eps = new MkvIdentification?[] { e0, e1, null, e2 };

        var matches = TrackPlanner.FindMatchingTracksInOtherEpisodes(eps, 0, e0.Tracks.Single(t => t.Id == 2), MuxRuleConfig.CreateDefault());
        Assert.Equal(new[] { new TrackMatch(1, 2) }, matches.ToArray());
    }

    [Fact]
    public void ComputeSummary_CanceledBatch_ReflectsCompletedProgress_Not100()
    {
        var all = Enumerable.Range(1, 12).Select(i => new JobQueueEntry { Id = i.ToString(), Status = JobStatus.Canceled }).ToArray();
        var ids = all.Select(e => e.Id).ToHashSet();
        Assert.Equal(0, JobQueueLogic.ComputeSummary(all, ids).TotalQueuePercent);

        var partial = Enumerable.Range(1, 12).Select(i => new JobQueueEntry { Id = i.ToString(), Status = i <= 3 ? JobStatus.CompletedOk : JobStatus.Canceled }).ToArray();
        Assert.Equal(25, JobQueueLogic.ComputeSummary(partial, ids).TotalQueuePercent, 6);

        var done = Enumerable.Range(1, 12).Select(i => new JobQueueEntry { Id = i.ToString(), Status = JobStatus.CompletedOk }).ToArray();
        Assert.Equal(100, JobQueueLogic.ComputeSummary(done, ids).TotalQueuePercent);
    }

    private static string SeasonDir(string root) => Path.Combine(root, "MUXED", "Seinfeld (1989)", "Season 03");

    [Fact]
    public void Cleanup_FreshCancelBeforeAnyFile_RemovesEmptyCreatedTree()
    {
        var root = Directory.CreateTempSubdirectory("bm-clean-");
        try
        {
            var dirs = new CreatedOutputDirectories();
            dirs.EnsureCreated(SeasonDir(root.FullName));
            Assert.True(Directory.Exists(SeasonDir(root.FullName)));
            dirs.PruneEmptyCreated();
            Assert.False(Directory.Exists(Path.Combine(root.FullName, "MUXED")));
            Assert.True(Directory.Exists(root.FullName));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public void Cleanup_PreExistingEmptyMuxed_IsNotDeleted()
    {
        var root = Directory.CreateTempSubdirectory("bm-clean-");
        try
        {
            Directory.CreateDirectory(Path.Combine(root.FullName, "MUXED"));
            var dirs = new CreatedOutputDirectories();
            dirs.EnsureCreated(SeasonDir(root.FullName));
            dirs.PruneEmptyCreated();
            Assert.True(Directory.Exists(Path.Combine(root.FullName, "MUXED")));
            Assert.False(Directory.Exists(Path.Combine(root.FullName, "MUXED", "Seinfeld (1989)")));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public void Cleanup_PreExistingEmptySeason_IsNotDeleted()
    {
        var root = Directory.CreateTempSubdirectory("bm-clean-");
        try
        {
            Directory.CreateDirectory(SeasonDir(root.FullName));
            var dirs = new CreatedOutputDirectories();
            dirs.EnsureCreated(SeasonDir(root.FullName));
            dirs.PruneEmptyCreated();
            Assert.True(Directory.Exists(SeasonDir(root.FullName)));
            Assert.True(Directory.Exists(Path.Combine(root.FullName, "MUXED")));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public void Cleanup_FolderWithAnyFileOrOtherSeason_IsNotDeleted()
    {
        var root = Directory.CreateTempSubdirectory("bm-clean-");
        try
        {
            var dirs = new CreatedOutputDirectories();
            dirs.EnsureCreated(SeasonDir(root.FullName));
            var show = Path.Combine(root.FullName, "MUXED", "Seinfeld (1989)");
            Directory.CreateDirectory(Path.Combine(show, "Season 01"));
            File.WriteAllText(Path.Combine(root.FullName, "MUXED", "notes.txt"), "keep");
            dirs.PruneEmptyCreated();
            Assert.False(Directory.Exists(SeasonDir(root.FullName)));
            Assert.True(Directory.Exists(Path.Combine(show, "Season 01")));
            Assert.True(File.Exists(Path.Combine(root.FullName, "MUXED", "notes.txt")));

            var dirs2 = new CreatedOutputDirectories();
            var root2Season = SeasonDir(root.FullName);
            dirs2.EnsureCreated(root2Season);
            File.WriteAllText(Path.Combine(root2Season, "Release Info.txt"), "x");
            dirs2.PruneEmptyCreated();
            Assert.True(File.Exists(Path.Combine(root2Season, "Release Info.txt")));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task SeasonMuxer_CanceledBeforeStart_DoesNotCreateOrDeleteOutputFolders()
    {
        var dir = Directory.CreateTempSubdirectory("bm-cancel2-");
        try
        {
            var source = new EpisodeSource { InputPath = Path.Combine(dir.FullName, "in.mkv"), ReleaseName = "Seinfeld S03E01", Season = 3, Episode = 1 };
            var rules = MuxRuleConfig.CreateDefault();
            rules.Naming.ShowName = "Seinfeld";
            rules.Naming.Year = 1989;
            rules.Naming.OutputRootOverride = dir.FullName;
            using var cts = new CancellationTokenSource();
            cts.Cancel();
            var result = await new SeasonMuxer(new MkvMergeRunner()).RunAsync(dir.FullName, rules, [new SeasonMuxItem { Source = source, EpisodeLabel = "S03E01", Probe = Source() }], cancellationToken: cts.Token);
            Assert.True(result.Canceled);
            Assert.False(Directory.Exists(Path.Combine(dir.FullName, "MUXED")));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }
}

public class ExistingOutputCheckTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("bm-exist-").FullName;

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
        GC.SuppressFinalize(this);
    }

    private string Season(int season) => Path.Combine(_root, "MUXED", "Seinfeld (1989)", $"Season {season:00}");

    private PlannedEpisodeOutput Plan(int season, int episode, int? end = null, string tag = "4k") =>
        new(Path.Combine(Season(season), $"Seinfeld (1989) {EpisodeNumberParser.Token(season, episode, end)} - {tag}.mkv"), season, episode, end);

    private void Put(int season, string fileName)
    {
        Directory.CreateDirectory(Season(season));
        File.WriteAllBytes(Path.Combine(Season(season), fileName), [0]);
    }

    [Fact]
    public void MissingOrEmptyTargetSeasonFolder_NoWarning()
    {
        Assert.Empty(ExistingOutputCheck.FindConflicts([Plan(3, 1)]));
        Directory.CreateDirectory(Season(3));
        Assert.Empty(ExistingOutputCheck.FindConflicts([Plan(3, 1)]));
    }

    [Fact]
    public void SiblingSeasonWithMkvs_NoWarning()
    {
        Put(2, "Seinfeld (1989) S02E01 - 4k.mkv");
        Put(2, "Seinfeld (1989) S03E01 - 4k.mkv");
        Assert.Empty(ExistingOutputCheck.FindConflicts([Plan(3, 1), Plan(3, 2)]));
    }

    [Fact]
    public void NonOverlappingExistingEpisodes_NoWarning()
    {
        foreach (var e in new[] { 1, 2, 3, 4 }) Put(3, $"Seinfeld (1989) S03E{e:00} - 4k.mkv");
        File.WriteAllText(Path.Combine(Season(3), "Release Info.txt"), "x");
        var planned = Enumerable.Range(5, 8).Select(e => Plan(3, e)).ToArray();
        Assert.Empty(ExistingOutputCheck.FindConflicts(planned));
    }

    [Fact]
    public void ExactSameFileName_Warns()
    {
        Put(3, "Seinfeld (1989) S03E01 - 4k.mkv");
        Put(3, "Seinfeld (1989) S03E09 - 4k.mkv");
        var c = Assert.Single(ExistingOutputCheck.FindConflicts([Plan(3, 1), Plan(3, 2)]));
        Assert.Equal(Season(3), c.SeasonFolder);
        Assert.Equal(2, c.ExistingMkvCount);
        Assert.Equal(["Seinfeld (1989) S03E01 - 4k.mkv"], c.ConflictingFiles.ToArray());
    }

    [Fact]
    public void SameEpisodeDifferentQualityTag_Warns()
    {
        Put(3, "Seinfeld (1989) S03E02 - 1080p.mkv");
        var c = Assert.Single(ExistingOutputCheck.FindConflicts([Plan(3, 2, tag: "4k")]));
        Assert.Equal(["Seinfeld (1989) S03E02 - 1080p.mkv"], c.ConflictingFiles.ToArray());
    }

    [Fact]
    public void DualEpisodeOverlap_Warns()
    {
        Put(3, "Seinfeld (1989) S03E17&E18 - 4k.mkv");
        var single = Assert.Single(ExistingOutputCheck.FindConflicts([Plan(3, 17)]));
        Assert.Single(single.ConflictingFiles);

        File.Delete(Path.Combine(Season(3), "Seinfeld (1989) S03E17&E18 - 4k.mkv"));
        Put(3, "Seinfeld (1989) S03E18 - 1080p.mkv");
        var dual = Assert.Single(ExistingOutputCheck.FindConflicts([Plan(3, 17, 18)]));
        Assert.Equal(["Seinfeld (1989) S03E18 - 1080p.mkv"], dual.ConflictingFiles.ToArray());
    }

    [Fact]
    public void SameEpisodeNumberDifferentSeason_NoWarning()
    {
        Put(3, "Seinfeld (1989) S02E01 - 4k.mkv");
        Assert.Empty(ExistingOutputCheck.FindConflicts([Plan(3, 1)]));
    }

    [Fact]
    public void DialogText_ListsConflicts_CappedAtEight()
    {
        for (var e = 1; e <= 10; e++) Put(3, $"Seinfeld (1989) S03E{e:00} - 1080p.mkv");
        var conflicts = ExistingOutputCheck.FindConflicts(Enumerable.Range(1, 10).Select(e => Plan(3, e)));
        var text = ExistingOutputCheck.BuildDialogText(conflicts);
        Assert.Contains(Season(3), text);
        Assert.Contains("10 .mkv files", text);
        Assert.Contains("S03E08 - 1080p.mkv", text);
        Assert.DoesNotContain("S03E09 - 1080p.mkv", text);
        Assert.Contains("...and 2 more", text);
    }
}

public class MissingEpisodeDetectorTests
{
    private static EpisodeSource Ep(int? season, int? episode, int? end = null, string name = "ep") =>
        new() { InputPath = name + ".mkv", ReleaseName = name, Season = season, Episode = episode, EpisodeEnd = end };

    [Fact]
    public void CompleteSeason_ReportsNothing()
    {
        var eps = Enumerable.Range(1, 5).Select(e => Ep(2, e)).ToArray();
        Assert.Empty(MissingEpisodeDetector.FindMissing(eps));
    }

    [Fact]
    public void MissingFirstEpisode_IsReported()
    {
        var eps = new[] { Ep(2, 2), Ep(2, 3), Ep(2, 4) };
        Assert.Equal(["S02E01"], MissingEpisodeDetector.FindMissing(eps).ToArray());
    }

    [Fact]
    public void MiddleGaps_AreReported()
    {
        var eps = new[] { Ep(2, 1), Ep(2, 2), Ep(2, 4), Ep(2, 6) };
        Assert.Equal(["S02E03", "S02E05"], MissingEpisodeDetector.FindMissing(eps).ToArray());
    }

    [Fact]
    public void DualEpisode_CoversBothNumbers()
    {
        var eps = new[] { Ep(3, 1), Ep(3, 2), Ep(3, 3, 4), Ep(3, 5) };
        Assert.Empty(MissingEpisodeDetector.FindMissing(eps));
    }

    [Fact]
    public void SingleEpisodeE01_ReportsNothing()
    {
        Assert.Empty(MissingEpisodeDetector.FindMissing([Ep(1, 1)]));
    }

    [Fact]
    public void NonEpisodicFiles_AreIgnored()
    {
        var eps = new[] { Ep(null, null, name: "movie"), Ep(null, null, name: "extra") };
        Assert.Empty(MissingEpisodeDetector.FindMissing(eps));
    }

    [Fact]
    public void EpisodesWithoutSeason_UseEpisodeOnlyLabels()
    {
        var eps = new[] { Ep(null, 2), Ep(null, 4) };
        Assert.Equal(["E01", "E03"], MissingEpisodeDetector.FindMissing(eps).ToArray());
    }

    [Fact]
    public void AppSettings_WarnOnMissingEpisodes_DefaultsOn_AndMissingKeyStaysOn()
    {
        Assert.True(new AppSettings().WarnOnMissingEpisodes);
        var loaded = System.Text.Json.JsonSerializer.Deserialize<AppSettings>("{\"CheckForUpdatesAtLaunch\":true}");
        Assert.NotNull(loaded);
        Assert.True(loaded!.WarnOnMissingEpisodes);
    }
}
