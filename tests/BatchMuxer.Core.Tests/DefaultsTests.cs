using BatchMuxer.Core;
using Xunit;

namespace BatchMuxer.Core.Tests;

public class DefaultsTests
{
    [Fact]
    public void FreshDefaults_HaveNoShowYearQualityTagOrCustomRules()
    {
        foreach (var config in new[] { MuxRuleConfig.CreateDefault(), new MuxRuleConfig() })
        {
            Assert.Equal(string.Empty, config.Naming.ShowName);
            Assert.Null(config.Naming.Year);
            Assert.Equal(string.Empty, config.Naming.QualityTag);
            Assert.Empty(config.CustomRules);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void BlankQualityTag_LeavesNoDanglingSeparator(string tag)
    {
        var naming = new OutputNamingConfig { ShowName = "Seinfeld", Year = 1989, QualityTag = tag };
        Assert.Equal("Seinfeld (1989) S03E01.mkv", naming.EpisodeFileName(3, 1));
        Assert.Equal("Seinfeld (1989) S03E17&E18.mkv", naming.EpisodeFileName(3, 17, 18));
    }

    [Fact]
    public void FreshNaming_WithoutYearOrTag_IsJustTheShowAndEpisode()
    {
        var naming = MuxRuleConfig.CreateDefault().Naming;
        naming.ShowName = "Seinfeld";
        Assert.Equal("Seinfeld S03E01.mkv", naming.EpisodeFileName(3, 1));
    }

    [Theory]
    [InlineData("Seinfeld S03E01 The Note UHD BluRay 2160p DTS-HD MA 5 1 HEVC REMUX-FraMeSToR", "4k")]
    [InlineData("Seinfeld.S03E01.The.Note.UHD.BluRay.2160p.HEVC-GROUP", "4k")]
    [InlineData("Show S01E01 4K HDR", "4k")]
    [InlineData("Show S01E01 1080p BluRay", "1080p")]
    [InlineData("Show S01E01 720p WEB-DL", "720p")]
    [InlineData("Show S01E01 DVDRip", null)]
    [InlineData("Show S01E01 2160p downscaled 1080p", null)]
    public void QualityTag_DetectOne(string name, string? expected)
    {
        Assert.Equal(expected, QualityTagDetector.DetectOne(name));
    }

    [Fact]
    public void QualityTag_SeasonOf2160pUhdEpisodes_Is4k()
    {
        var names = new[]
        {
            "Seinfeld S03E01 The Note UHD BluRay 2160p DTS-HD MA 5 1 HEVC REMUX-FraMeSToR",
            "Seinfeld S03E02 The Truth 4K",
            "Seinfeld S03E03 The Pen UHD BluRay REMUX",
            "Seinfeld S03E04 The Dog",
        };
        Assert.Equal("4k", QualityTagDetector.Detect(@"C:\ScratchDisk\Seinfeld Season 3", names));
    }

    [Fact]
    public void QualityTag_MixedSeason_IsNotGuessed()
    {
        var names = new[] { "Show S01E01 2160p", "Show S01E02 1080p" };
        Assert.Null(QualityTagDetector.Detect(@"C:\Media\Show 2160p", names));
    }

    [Fact]
    public void QualityTag_FallsBackToFolderName_WhenEpisodesNameNoQuality()
    {
        var names = new[] { "Show S01E01", "Show S01E02" };
        Assert.Equal("4k", QualityTagDetector.Detect(@"C:\Media\Show Season 1 UHD", names));
        Assert.Equal("1080p", QualityTagDetector.Detect(@"C:\Media\Show 1080p\Season 1", names));
        Assert.Null(QualityTagDetector.Detect(@"C:\Media\Show\Season 1", names));
    }

    [Fact]
    public void AutoDetected4k_ProducesAndysExpectedName()
    {
        var naming = MuxRuleConfig.CreateDefault().Naming;
        naming.ShowName = "Seinfeld";
        naming.Year = 1989;
        naming.QualityTag = QualityTagDetector.Detect(
            @"C:\ScratchDisk",
            ["Seinfeld S03E01 The Note UHD BluRay 2160p DTS-HD MA 5 1 HEVC REMUX-FraMeSToR"])!;
        Assert.Equal("Seinfeld (1989) S03E01 - 4k.mkv", naming.EpisodeFileName(3, 1));
    }
}
