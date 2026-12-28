using BatchMuxer.Core;
using Xunit;

namespace BatchMuxer.Core.Tests;

public class Release016Tests
{
    private static MkvIdentification Load(string name) =>
        MkvIdentification.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name)));

    [Fact]
    public void Chapters_ParseEntryCounts()
    {
        Assert.Equal(36, MkvIdentification.Parse("""{ "chapters": [ { "num_entries": 36 } ], "tracks": [] }""").ChapterEntries);
        Assert.Equal(9, MkvIdentification.Parse("""{ "chapters": [ { "num_entries": 4 }, { "num_entries": 5 } ], "tracks": [] }""").ChapterEntries);
        Assert.Equal(0, MkvIdentification.Parse("""{ "chapters": [], "tracks": [] }""").ChapterEntries);
        Assert.Equal(0, MkvIdentification.Parse("""{ "tracks": [] }""").ChapterEntries);
    }

    [Theory]
    [InlineData(true, false, true)]   // global on, override drop -> --no-chapters
    [InlineData(false, true, false)]  // global off, override keep -> no --no-chapters
    [InlineData(true, null, false)]
    [InlineData(false, null, true)]
    public void ChaptersOverride_ControlsNoChaptersArgument(bool globalInclude, bool? over, bool expectNoChapters)
    {
        var src = Load("S03E01_before.json");
        Assert.True(src.ChapterEntries > 0);
        var config = MuxRuleConfig.CreateDefault();
        config.IncludeChapters = globalInclude;
        var plan = TrackPlanner.Plan(src, config, "in.mkv", null, null, over);
        Assert.Equal(expectNoChapters, plan.MkvMergeArguments.Contains("--no-chapters"));
        Assert.Equal(!expectNoChapters, plan.ChaptersIncluded);
    }

    [Fact]
    public void ChaptersOverride_KeepOnFileWithoutChapters_StillDrops()
    {
        var src = MkvIdentification.Parse("""{ "chapters": [], "tracks": [] }""");
        var plan = TrackPlanner.Plan(src, MuxRuleConfig.CreateDefault(), "in.mkv", null, null, true);
        Assert.False(plan.ChaptersIncluded);
        Assert.Contains("--no-chapters", plan.MkvMergeArguments);
    }

    [Fact]
    public void SeasonChapters_Classifies()
    {
        var all = SeasonChapterCheck.Classify([("S01E01", 5), ("S01E02", 3)]);
        Assert.Equal(SeasonChapterStatus.AllPresent, all.Status);

        var mixed = SeasonChapterCheck.Classify([("S01E01", 5), ("S01E02", 0), ("S01E03", 3), ("S01E04", 0)]);
        Assert.Equal(SeasonChapterStatus.Inconsistent, mixed.Status);
        Assert.Equal(4, mixed.TotalEpisodes);
        Assert.Equal(2, mixed.WithChapters);
        Assert.Equal(["S01E02", "S01E04"], mixed.MissingEpisodes);
        Assert.StartsWith("2 of 4 episodes have no chapters: S01E02, S01E04", mixed.BuildInconsistentText());

        var none = SeasonChapterCheck.Classify([("S01E01", 0), ("S01E02", 0)]);
        Assert.Equal(SeasonChapterStatus.AllMissing, none.Status);

        Assert.Equal(SeasonChapterStatus.AllPresent, SeasonChapterCheck.Classify([]).Status);
    }

    [Fact]
    public void SeasonChapters_CapsLongMissingList()
    {
        var eps = new List<(string, int)> { ("S01E01", 4) };
        for (var i = 2; i <= 14; i++)
        {
            eps.Add(($"S01E{i:00}", 0));
        }

        var report = SeasonChapterCheck.Classify(eps);
        Assert.Contains("and 3 more", report.BuildInconsistentText());
    }

    [Theory]
    [InlineData("mkvmerge v103.0 ('The Darkness') 64-bit", 103, 0)]
    [InlineData("mkvmerge v97.0 ('You Don't Have A Clue') 64-bit", 97, 0)]
    public void MkvToolNix_ParsesInstalledVersion(string output, int major, int minor)
    {
        var v = MkvToolNixUpdateChecker.ParseInstalledVersion(output);
        Assert.NotNull(v);
        Assert.Equal(major, v!.Major);
        Assert.Equal(minor, v.Minor);
    }

    [Fact]
    public void MkvToolNix_ParsesLatestReleaseXml()
    {
        const string xml = """
            <?xml version="1.0" encoding="utf-8"?>
            <mkvtoolnix-releases><latest-source><source-code-url>https://mkvtoolnix.download/sources/mkvtoolnix-103.0.tar.xz</source-code-url><url>https://mkvtoolnix.download/downloads.html</url><version>103.0</version></latest-source><latest-windows-pre><version></version></latest-windows-pre></mkvtoolnix-releases>
            """;
        var v = MkvToolNixUpdateChecker.ParseLatestReleaseXml(xml);
        Assert.NotNull(v);
        Assert.Equal("103.0", MkvToolNixUpdateChecker.Format(v!));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("<mkvtoolnix-releases><latest-source>")]
    [InlineData("<html><body>nope</body></html>")]
    [InlineData("<mkvtoolnix-releases><latest-source><version>abc</version></latest-source></mkvtoolnix-releases>")]
    public void MkvToolNix_MalformedXml_ReturnsNull(string? xml)
    {
        Assert.Null(MkvToolNixUpdateChecker.ParseLatestReleaseXml(xml));
    }

    [Theory]
    [InlineData("103.0", "104.0", MkvToolNixUpdateStatus.Outdated)]
    [InlineData("104.0", "104.0", MkvToolNixUpdateStatus.UpToDate)]
    [InlineData("105.0", "104.0", MkvToolNixUpdateStatus.UpToDate)]
    public void MkvToolNix_ComparesVersions(string installed, string latest, MkvToolNixUpdateStatus expected)
    {
        Assert.Equal(expected, MkvToolNixUpdateChecker.Compare(Version.Parse(installed), Version.Parse(latest)));
    }

    [Fact]
    public void MkvToolNix_UnknownWhenMissing()
    {
        Assert.Equal(MkvToolNixUpdateStatus.Unknown, MkvToolNixUpdateChecker.Compare(null, new Version(104, 0)));
        Assert.Equal(MkvToolNixUpdateStatus.Unknown, MkvToolNixUpdateChecker.Compare(new Version(104, 0), null));
        Assert.Null(MkvToolNixUpdateChecker.ParseInstalledVersion("no version here"));
    }
}
