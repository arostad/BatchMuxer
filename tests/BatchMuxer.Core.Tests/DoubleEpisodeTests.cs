using BatchMuxer.Core;
using Xunit;

namespace BatchMuxer.Core.Tests;

public class ScratchDiskTitleTests
{
    [Fact]
    public void GenericDroppedFolder_UsesReleaseNameTitle()
    {
        var releases = new[]
        {
            "Seinfeld S03E01 The Note UHD BluRay 2160p DTS-HD MA 5 1 HEVC REMUX-FraMeSToR",
            "Seinfeld S03E17-E18 The Boyfriend UHD BluRay 2160p DTS-HD MA 5 1 HEVC REMUX-FraMeSToR",
        };
        var detected = ShowTitleDetector.Detect(@"C:\ScratchDisk", releases);
        Assert.Equal("Seinfeld", detected?.Title);
    }

    [Fact]
    public void DroppedFolderTitle_WinsWhenReleasesHaveNoTitle()
    {
        var detected = ShowTitleDetector.Detect(@"D:\TV\Battlestar Galactica Season 1", ["S01E01 Something", "S01E02 Else"]);
        Assert.Equal("Battlestar Galactica", detected?.Title);
    }
}

public class DoubleEpisodeTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "BatchMuxerDoubleTests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }

        GC.SuppressFinalize(this);
    }

    private static OutputNamingConfig Naming() => new() { ShowName = "Seinfeld", Year = 1989, QualityTag = "4k" };

    [Theory]
    [InlineData("Seinfeld S03E17-E18 The Boyfriend UHD BluRay 2160p DTS-HD MA 5 1 HEVC REMUX-FraMeSToR")]
    [InlineData("Seinfeld S03E17&E18 The Boyfriend")]
    [InlineData("Seinfeld S03E17-18 The Boyfriend")]
    [InlineData("Seinfeld S03E17&18 The Boyfriend")]
    [InlineData("Seinfeld S03E17E18 The Boyfriend")]
    [InlineData("Seinfeld.S03E17-E18.The.Boyfriend.UHD.BluRay.2160p.HEVC.REMUX-FraMeSToR.mkv")]
    [InlineData("seinfeld s03e17-e18 the boyfriend")]
    [InlineData("Seinfeld S03E17 - E18 The Boyfriend")]
    [InlineData("Seinfeld S03E17 & E18 The Boyfriend")]
    public void Parse_DoubleEpisodeTokens(string name)
    {
        var n = EpisodeNumberParser.Parse(name);
        Assert.NotNull(n);
        Assert.Equal(3, n.Value.Season);
        Assert.Equal(17, n.Value.Episode);
        Assert.Equal(18, n.Value.EpisodeEnd);
        Assert.True(n.Value.IsDoubleEpisode);
        Assert.Equal(2, n.Value.Span);
    }

    [Theory]
    [InlineData("Seinfeld S03E01 The Note UHD BluRay 2160p DTS-HD MA 5 1 HEVC REMUX-FraMeSToR", 3, 1)]
    [InlineData("Seinfeld.S03E09.The.Nose.Job.1080p", 3, 9)]
    [InlineData("Show S01E02-E01 weird", 1, 2)]
    public void Parse_SingleEpisodes_HaveNoEpisodeEnd(string name, int season, int episode)
    {
        var n = EpisodeNumberParser.Parse(name);
        Assert.NotNull(n);
        Assert.Equal(season, n.Value.Season);
        Assert.Equal(episode, n.Value.Episode);
        Assert.Null(n.Value.EpisodeEnd);
        Assert.False(n.Value.IsDoubleEpisode);
    }

    [Fact]
    public void Parse_ThreePartEpisode_KeepsEnd()
    {
        var n = EpisodeNumberParser.Parse("Show S02E05-E07");
        Assert.Equal(7, n!.Value.EpisodeEnd);
        Assert.Equal(3, n.Value.Span);
    }

    [Fact]
    public void Parse_NoEpisodeToken_ReturnsNull()
    {
        Assert.Null(EpisodeNumberParser.Parse("ScratchDisk"));
    }

    [Fact]
    public void Scan_ReadsDoubleEpisode_AndSortsNaturally()
    {
        foreach (var r in new[]
                 {
                     "Seinfeld S03E19 The Limo",
                     "Seinfeld S03E17-E18 The Boyfriend UHD BluRay 2160p DTS-HD MA 5 1 HEVC REMUX-FraMeSToR",
                     "Seinfeld S03E16 The Fix-Up",
                 })
        {
            Directory.CreateDirectory(Path.Combine(_root, r));
            File.WriteAllBytes(Path.Combine(_root, r, "episode.mkv"), [0]);
        }

        var scan = ReleaseInfoWriter.Scan(_root);
        Assert.Equal(new int?[] { 16, 17, 19 }, scan.Episodes.Select(e => e.Episode).ToArray());
        var dbl = scan.Episodes[1];
        Assert.Equal(18, dbl.EpisodeEnd);
        Assert.True(dbl.IsDoubleEpisode);
        Assert.False(scan.Episodes[0].IsDoubleEpisode);
    }

    [Fact]
    public void Scan_FallsBackToFileName_ForDoubleEpisode()
    {
        var dir = Path.Combine(_root, "Boyfriend release");
        Directory.CreateDirectory(dir);
        File.WriteAllBytes(Path.Combine(dir, "Seinfeld.S03E17&E18.The.Boyfriend.mkv"), [0]);
        var scan = ReleaseInfoWriter.Scan(_root);
        Assert.Equal(17, scan.Episodes[0].Episode);
        Assert.Equal(18, scan.Episodes[0].EpisodeEnd);
    }

    [Fact]
    public void OutputFileName_DoubleEpisode_UsesAmpersandE()
    {
        var naming = Naming();
        Assert.Equal("Seinfeld (1989) S03E17&E18 - 4k.mkv", naming.EpisodeFileName(3, 17, 18));
        Assert.Equal("Seinfeld (1989) S03E01 - 4k.mkv", naming.EpisodeFileName(3, 1));
        Assert.Equal("Seinfeld (1989) S03E01 - 4k.mkv", naming.EpisodeFileName(3, 1, 1));
        Assert.Equal(
            Path.Combine(_root, "MUXED", "Seinfeld (1989)", "Season 03", "Seinfeld (1989) S03E17&E18 - 4k.mkv"),
            ReleaseInfoWriter.EpisodeOutputPath(_root, naming, 3, 17, 18));
    }

    [Theory]
    [InlineData("Seinfeld S03E17-E18 The Boyfriend")]
    [InlineData("Seinfeld S03E17&E18 The Boyfriend")]
    [InlineData("Seinfeld.S03E17-18.The.Boyfriend")]
    [InlineData("Seinfeld S03E17E18 The Boyfriend")]
    public void Label_DoubleEpisode_IsNotDuplicated_WhenReleaseAlreadyHasIt(string release)
    {
        Assert.Equal(release, EpisodeLabels.Format(3, 17, 18, release));
        Assert.Equal(release, EpisodeLabels.Format(3, 17, 18, release, "  "));
    }

    [Fact]
    public void Label_DoubleEpisode_IsPrefixed_WhenReleaseLacksIt()
    {
        Assert.Equal("S03E17&E18 The Boyfriend", EpisodeLabels.Format(3, 17, 18, "The Boyfriend"));
        Assert.Equal("S03E17&E18  The Boyfriend", EpisodeLabels.Format(3, 17, 18, "The Boyfriend", "  "));
        Assert.Equal("S03E17 The Boyfriend", EpisodeLabels.Format(3, 17, (int?)null, "The Boyfriend"));
    }

    private static EpisodeMeasurement Single(int ep, double minutes, double gb) =>
        new(3, ep, null, $"S03E{ep:00}", TimeSpan.FromMinutes(minutes), (long)(gb * 1024 * 1024 * 1024));

    private static EpisodeMeasurement Double(int ep, int end, double minutes, double gb) =>
        new(3, ep, end, $"S03E{ep:00}-E{end:00}", TimeSpan.FromMinutes(minutes), (long)(gb * 1024 * 1024 * 1024));

    [Fact]
    public void Validator_NormalDoubleEpisode_Passes()
    {
        var eps = new[] { Single(1, 23, 10.1), Single(2, 22.5, 10.1), Single(3, 23.2, 10.2), Double(17, 18, 45, 20.9) };
        Assert.Empty(DoubleEpisodeValidator.FindAnomalies(eps));
    }

    [Theory]
    [InlineData(23, 20.0)] // duration ~1.0x
    [InlineData(34, 20.0)] // duration ~1.5x
    [InlineData(45, 10.5)] // size ~1.0x
    [InlineData(45, 15.0)] // size ~1.5x
    public void Validator_ShortOrSmallDoubleEpisode_FlagsAnomaly(double minutes, double gb)
    {
        var eps = new[] { Single(1, 23, 10.1), Single(2, 22.5, 10.1), Single(3, 23.2, 10.2), Double(17, 18, minutes, gb) };
        var anomalies = DoubleEpisodeValidator.FindAnomalies(eps);
        var a = Assert.Single(anomalies);
        Assert.Equal("S03E17&E18", a.EpisodeToken);
        var text = DoubleEpisodeValidator.BuildDialogText(anomalies);
        Assert.Contains("double episode was detected (S03E17&E18)", text, StringComparison.Ordinal);
        Assert.Contains("doesn't look typical for a double episode", text, StringComparison.Ordinal);
        Assert.Contains("typical single", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Validator_JustAboveThreshold_Passes()
    {
        // 1.7x is above 1.65x.
        var eps = new[] { Single(1, 20, 10), Single(2, 20, 10), Double(5, 6, 34, 17) };
        Assert.Empty(DoubleEpisodeValidator.FindAnomalies(eps));
    }

    [Fact]
    public void Validator_NoSingleEpisodeBaseline_DoesNotFlag()
    {
        var eps = new[] { Double(17, 18, 23, 10) };
        Assert.Empty(DoubleEpisodeValidator.FindAnomalies(eps));
    }

    [Fact]
    public void Validator_ThreePartEpisode_ScalesThreshold()
    {
        // 2.4x is fine for a double but short for a 3-part (threshold 2.65x).
        var ok = new[] { Single(1, 20, 10), Double(5, 6, 48, 24) };
        Assert.Empty(DoubleEpisodeValidator.FindAnomalies(ok));
        var bad = new[] { Single(1, 20, 10), Double(5, 7, 48, 24) };
        Assert.Single(DoubleEpisodeValidator.FindAnomalies(bad));
        // ~3x passes for a 3-part.
        var good = new[] { Single(1, 20, 10), Double(5, 7, 60, 30) };
        Assert.Empty(DoubleEpisodeValidator.FindAnomalies(good));
    }

    [Fact]
    public void Validator_MissingDuration_UsesSizeOnly()
    {
        var eps = new[]
        {
            new EpisodeMeasurement(3, 1, null, "a", null, 10L * 1024 * 1024 * 1024),
            new EpisodeMeasurement(3, 17, 18, "b", null, 10L * 1024 * 1024 * 1024),
        };
        var a = Assert.Single(DoubleEpisodeValidator.FindAnomalies(eps));
        Assert.True(a.SizeTooSmall);
        Assert.False(a.DurationTooShort);
    }

    [Fact]
    public void OutputFolder_Default_IsSeasonMuxed()
    {
        var naming = Naming();
        Assert.Equal(
            Path.Combine(_root, "MUXED", "Seinfeld (1989)", "Season 03"),
            ReleaseInfoWriter.SeasonOutputDirectory(_root, naming, 3));
        naming.OutputRootOverride = "   ";
        Assert.Equal(Path.Combine(_root, "MUXED"), ReleaseInfoWriter.MuxedRoot(_root, naming));
    }

    [Fact]
    public void OutputFolder_Override_PutsMuxedUnderOverride()
    {
        var naming = Naming();
        naming.OutputRootOverride = Path.Combine(_root, "Out");
        Assert.Equal(
            Path.Combine(_root, "Out", "MUXED", "Seinfeld (1989)", "Season 03", "Seinfeld (1989) S03E17&E18 - 4k.mkv"),
            ReleaseInfoWriter.EpisodeOutputPath(_root, naming, 3, 17, 18));
        Assert.Equal(
            Path.Combine(_root, "Out", "MUXED", "Seinfeld (1989)", "Season 03", "Release Info.txt"),
            ReleaseInfoWriter.ReleaseInfoPath(_root, naming, 3));
    }

    [Fact]
    public void OutputFolder_OverrideEndingInMuxed_IsNotDoubled()
    {
        var naming = Naming();
        naming.OutputRootOverride = Path.Combine(_root, "Out", "MUXED") + Path.DirectorySeparatorChar;
        Assert.Equal(Path.Combine(_root, "Out", "MUXED"), ReleaseInfoWriter.MuxedRoot(_root, naming));
        naming.OutputRootOverride = Path.Combine(_root, "Out", "muxed");
        Assert.Equal(Path.Combine(_root, "Out", "muxed"), ReleaseInfoWriter.MuxedRoot(_root, naming));
    }
}
