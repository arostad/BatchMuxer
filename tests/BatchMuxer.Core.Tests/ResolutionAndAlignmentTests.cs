using BatchMuxer.Core;
using Xunit;

namespace BatchMuxer.Core.Tests;

public class ResolutionTagTests
{
    private static string FixturePath(string name) => Path.Combine(AppContext.BaseDirectory, "Fixtures", name);

    private static MkvIdentification Load(string name) => MkvIdentification.Parse(File.ReadAllText(FixturePath(name)));

    private static MkvIdentification ProbeWithSize(string? pixelDimensions)
    {
        var probe = new MkvIdentification();
        probe.Tracks.Add(new MkvTrack { Id = 0, Type = "video", Properties = new MkvTrackProperties { PixelDimensions = pixelDimensions } });
        return probe;
    }

    [Theory]
    [InlineData("3840x2160", "4k")]
    [InlineData("3840x1600", "4k")]
    [InlineData("4096x2160", "4k")]
    [InlineData("1920x1080", "1080p")]
    [InlineData("1920x800", "1080p")]
    [InlineData("1440x1080", "1080p")]
    [InlineData("1280x720", "720p")]
    [InlineData("1280x536", "720p")]
    [InlineData("720x576", "576p")]
    [InlineData("720x480", "480p")]
    [InlineData(" 1920X1080 ", "1080p")]
    [InlineData("640x360", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    [InlineData("1920", null)]
    [InlineData("axb", null)]
    [InlineData("0x1080", null)]
    public void PixelDimensions_MapToResolutionTag(string? dimensions, string? expected)
    {
        Assert.Equal(expected, QualityTagDetector.FromPixelDimensions(dimensions));
    }

    [Fact]
    public void SeinfeldS3Fixture_VideoIs3840x2160_TagIs4k()
    {
        Assert.Equal("4k", QualityTagDetector.FromProbe(Load("S03E01_before.json")));
    }

    [Fact]
    public void VideoResolution_WinsOverReleaseName()
    {
        // Release name says 1080p, but the video is really 4K: the tag must match the file.
        var tag = QualityTagDetector.AutomaticEpisodeTag(@"C:\Media\Show", ProbeWithSize("3840x2160"), "Show S01E01 1080p BluRay");
        Assert.Equal("4k", tag);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("unknown")]
    public void MissingDimensions_FallBackToReleaseThenFolderName(string? dimensions)
    {
        Assert.Equal("1080p", QualityTagDetector.AutomaticEpisodeTag(@"C:\Media\Show 4k", ProbeWithSize(dimensions), "Show S01E01 1080p"));
        Assert.Equal("4k", QualityTagDetector.AutomaticEpisodeTag(@"C:\Media\Show 4k", ProbeWithSize(dimensions), "Show S01E01"));
        Assert.Null(QualityTagDetector.AutomaticEpisodeTag(@"C:\Media\Show", ProbeWithSize(dimensions), "Show S01E01"));
    }

    [Fact]
    public void SharedSeason_FillsBoxOnlyWhenEveryEpisodeAgrees()
    {
        QualityTagSource[] uniform =
        [
            new(ProbeWithSize("3840x2160"), "E01"),
            new(ProbeWithSize("3840x1600"), "E02"),
        ];
        Assert.Equal("4k", QualityTagDetector.SharedSeasonTag(@"C:\Media\Show", uniform));

        QualityTagSource[] mixed =
        [
            new(ProbeWithSize("3840x2160"), "E01"),
            new(ProbeWithSize("1920x1080"), "E02"),
        ];
        Assert.Null(QualityTagDetector.SharedSeasonTag(@"C:\Media\Show 4k", mixed));
    }

    [Fact]
    public void MixedSeason_WithoutOverride_EachEpisodeUsesItsOwnResolution()
    {
        // Blank box left by auto-detection on a mixed season.
        Assert.Equal("4k", QualityTagDetector.EffectiveEpisodeTag(string.Empty, clearedByUser: false, @"C:\Media\Show", ProbeWithSize("3840x2160"), "E01"));
        Assert.Equal("1080p", QualityTagDetector.EffectiveEpisodeTag(string.Empty, clearedByUser: false, @"C:\Media\Show", ProbeWithSize("1920x800"), "E02"));
    }

    [Fact]
    public void ManualOverride_AppliesToEveryEpisode()
    {
        Assert.Equal("Remux", QualityTagDetector.EffectiveEpisodeTag(" Remux ", clearedByUser: false, @"C:\Media\Show", ProbeWithSize("3840x2160"), "E01"));
        Assert.Equal("720p", QualityTagDetector.EffectiveEpisodeTag("720p", clearedByUser: false, @"C:\Media\Show", ProbeWithSize("1920x1080"), "E02"));
    }

    [Fact]
    public void BoxClearedByUser_MeansNoTag()
    {
        Assert.Equal(string.Empty, QualityTagDetector.EffectiveEpisodeTag(string.Empty, clearedByUser: true, @"C:\Media\Show 4k", ProbeWithSize("3840x2160"), "E01 4k"));
    }

    [Fact]
    public void PerEpisodeTag_IsUsedInOutputPathAndPreviewName()
    {
        var rules = MuxRuleConfig.CreateDefault();
        rules.Naming.ShowName = "Seinfeld";
        rules.Naming.Year = 1989;
        rules.Naming.QualityTag = string.Empty;
        var source = new EpisodeSource { InputPath = @"C:\Media\E02\e02.mkv", ReleaseName = "E02", Season = 3, Episode = 2 };

        var path = ReleaseInfoWriter.EpisodeOutputPath(@"C:\Media", rules.Naming, 3, 2, null, "1080p");
        Assert.Equal("Seinfeld (1989) S03E02 - 1080p.mkv", Path.GetFileName(path));
        Assert.Equal("Seinfeld (1989) S03E02 - 1080p.mkv", SeasonMuxer.PlannedOutputName(@"C:\Media", rules, source, "1080p"));

        Assert.Equal("Seinfeld (1989) S03E02.mkv", Path.GetFileName(ReleaseInfoWriter.EpisodeOutputPath(@"C:\Media", rules.Naming, 3, 2, null, string.Empty)));

        rules.Naming.QualityTag = "4k";
        Assert.Equal("Seinfeld (1989) S03E02 - 4k.mkv", Path.GetFileName(ReleaseInfoWriter.EpisodeOutputPath(@"C:\Media", rules.Naming, 3, 2)));
    }
}

public class ComparisonRowTests
{
    private static string FixturePath(string name) => Path.Combine(AppContext.BaseDirectory, "Fixtures", name);

    private static MkvIdentification Load(string name) => MkvIdentification.Parse(File.ReadAllText(FixturePath(name)));

    private static MuxRuleConfig SeinfeldRules()
    {
        var config = MuxRuleConfig.CreateDefault();
        config.CustomRules.Add(new CustomTrackRule("Notes About Nothing"));
        return config;
    }

    [Theory]
    [InlineData("S03E01")]
    [InlineData("S03E02")]
    [InlineData("S03E03")]
    [InlineData("S03E04")]
    public void Rows_FollowBeforeOrder_AndKeptTracksSitAcrossFromTheirSource(string episode)
    {
        var before = Load($"{episode}_before.json");
        var plan = TrackPlanner.Plan(before, SeinfeldRules(), episode);
        var rows = ComparisonRows.Build(plan);

        Assert.Equal(plan.Before.Select(t => t.SourceId), rows.Select(r => r.Before.SourceId));
        Assert.Equal(before.Tracks.Select(t => t.Id), rows.Select(r => r.Before.SourceId));

        foreach (var row in rows)
        {
            if (row.Before.Status == TrackStatus.Dropped)
            {
                Assert.True(row.IsDropped);
                Assert.Null(row.NewTrackNumber);
            }
            else
            {
                Assert.NotNull(row.After);
                Assert.Equal(row.Before.SourceId, row.After!.SourceId);
            }
        }

        // New numbers are sequential 0..N-1 in final output order.
        var numbers = rows.Where(r => !r.IsDropped).Select(r => r.NewTrackNumber!.Value).OrderBy(n => n).ToList();
        Assert.Equal(Enumerable.Range(0, plan.After.Count), numbers);
    }

    [Fact]
    public void SeinfeldS3E01_NotesAboutNothing_SourceTrack38_BecomesOutputTrack4()
    {
        var plan = TrackPlanner.Plan(Load("S03E01_before.json"), SeinfeldRules(), "S03E01");
        var rows = ComparisonRows.Build(plan);

        var kept = rows.Where(r => !r.IsDropped).Select(r => (r.Before.SourceId, New: r.NewTrackNumber!.Value)).ToList();
        Assert.Equal([(0, 0), (1, 1), (3, 2), (5, 3), (38, 4)], kept);

        // Tracks dropped in the middle keep their row, with an empty After slot.
        Assert.True(rows.Single(r => r.Before.SourceId == 2).IsDropped);
        Assert.True(rows.Single(r => r.Before.SourceId == 4).IsDropped);
        Assert.All(rows.Where(r => r.Before.SourceId is >= 6 and <= 37), r => Assert.True(r.IsDropped));
    }

    [Fact]
    public void ReorderedSubtitles_KeepTheirBeforeRow_ButShowNewOutputNumber()
    {
        // Source order: video, audio, SDH SRT, standard SRT, forced SRT. Output order: video, audio, forced, standard, SDH.
        var probe = new MkvIdentification();
        probe.Tracks.Add(new MkvTrack { Id = 0, Type = "video" });
        probe.Tracks.Add(new MkvTrack { Id = 1, Type = "audio", Properties = new MkvTrackProperties { Language = "eng" } });
        probe.Tracks.Add(new MkvTrack { Id = 2, Type = "subtitles", Codec = "SubRip/SRT", Properties = new MkvTrackProperties { Language = "eng", TrackName = "English SDH", CodecId = "S_TEXT/UTF8" } });
        probe.Tracks.Add(new MkvTrack { Id = 3, Type = "subtitles", Codec = "SubRip/SRT", Properties = new MkvTrackProperties { Language = "fre", TrackName = "French", CodecId = "S_TEXT/UTF8" } });
        probe.Tracks.Add(new MkvTrack { Id = 4, Type = "subtitles", Codec = "SubRip/SRT", Properties = new MkvTrackProperties { Language = "eng", CodecId = "S_TEXT/UTF8" } });
        probe.Tracks.Add(new MkvTrack { Id = 5, Type = "subtitles", Codec = "SubRip/SRT", Properties = new MkvTrackProperties { Language = "eng", TrackName = "Forced", CodecId = "S_TEXT/UTF8" } });

        var rows = ComparisonRows.Build(TrackPlanner.Plan(probe, MuxRuleConfig.CreateDefault(), "x.mkv"));

        Assert.Equal([0, 1, 2, 3, 4, 5], rows.Select(r => r.Before.SourceId));
        Assert.Equal(4, rows[2].NewTrackNumber); // SDH stays on its row, numbered as the last output track
        Assert.True(rows[3].IsDropped);          // French dropped, row kept as an empty slot
        Assert.Equal(3, rows[4].NewTrackNumber); // standard English
        Assert.Equal(2, rows[5].NewTrackNumber); // forced English
        Assert.Equal(0, rows[0].NewTrackNumber);
        Assert.Equal(1, rows[1].NewTrackNumber);
    }
}
