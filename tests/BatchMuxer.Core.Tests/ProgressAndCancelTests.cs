using BatchMuxer.Core;
using Xunit;

namespace BatchMuxer.Core.Tests;

public class ProgressAndCancelTests
{
    [Theory]
    [InlineData("#GUI#progress 42%", 42)]
    [InlineData("#GUI#progress 0%", 0)]
    [InlineData("#GUI#progress 100%", 100)]
    [InlineData("Progress: 42%", 42)]
    [InlineData("Progress: 7%", 7)]
    [InlineData("  Progress: 100%  ", 100)]
    public void ProgressLine_ParsesGuiModeAndPlainOutput(string line, int expected)
    {
        Assert.True(MuxProgressMath.TryParseProgressLine(line, out var pct));
        Assert.Equal(expected, pct);
    }

    [Theory]
    [InlineData("#GUI#warning something")]
    [InlineData("The file 'x.mkv' has been opened for writing.")]
    [InlineData("Progress:")]
    [InlineData("")]
    [InlineData(null)]
    public void ProgressLine_IgnoresOtherLines(string? line)
    {
        Assert.False(MuxProgressMath.TryParseProgressLine(line, out _));
    }

    [Theory]
    [InlineData(0, 0, 22, 0)]
    [InlineData(0, 50, 22, 50.0 / 22)]
    [InlineData(2, 42, 22, 242.0 / 22)]
    [InlineData(3, 0, 22, 300.0 / 22)]
    [InlineData(21, 100, 22, 100)]
    [InlineData(22, 0, 22, 100)]
    [InlineData(0, 0, 0, 0)]
    public void OverallPercent_IsSmoothAcrossFiles(int completed, double current, int total, double expected)
    {
        Assert.Equal(expected, MuxProgressMath.OverallPercent(completed, current, total), 6);
    }

    [Fact]
    public void DeletePartialOutput_RemovesUnfinishedFile()
    {
        var dir = Directory.CreateTempSubdirectory("bm-partial-");
        try
        {
            var partial = Path.Combine(dir.FullName, "Seinfeld (1989) S03E01 - 4k.mkv");
            File.WriteAllBytes(partial, new byte[1024]);
            Assert.True(MkvMergeRunner.DeletePartialOutput(partial));
            Assert.False(File.Exists(partial));
            Assert.True(MkvMergeRunner.DeletePartialOutput(partial));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void OutputPathFromArguments_FindsOutput()
    {
        Assert.Equal(@"F:\out\a.mkv", MkvMergeRunner.OutputPathFromArguments(["--gui-mode", "--output", @"F:\out\a.mkv", "in.mkv"]));
        Assert.Null(MkvMergeRunner.OutputPathFromArguments(["--gui-mode", "in.mkv"]));
    }

    [Fact]
    public async Task SeasonMuxer_AlreadyCanceled_ReportsCanceledAndMuxesNothing()
    {
        var dir = Directory.CreateTempSubdirectory("bm-cancel-");
        try
        {
            var updates = new List<MuxProgress>();
            var source = new EpisodeSource { InputPath = Path.Combine(dir.FullName, "in.mkv"), ReleaseName = "Seinfeld S03E01", Season = 3, Episode = 1 };
            var rules = MuxRuleConfig.CreateDefault();
            rules.Naming.ShowName = "Seinfeld";
            rules.Naming.Year = 1989;
            rules.Naming.QualityTag = "4k";
            rules.Naming.OutputRootOverride = dir.FullName;
            using var cts = new CancellationTokenSource();
            cts.Cancel();

            var result = await new SeasonMuxer(new MkvMergeRunner()).RunAsync(
                dir.FullName,
                rules,
                [new SeasonMuxItem { Source = source, EpisodeLabel = "S03E01" }],
                progress: new SyncProgress(updates.Add),
                cancellationToken: cts.Token);

            Assert.True(result.Canceled);
            Assert.Equal(0, result.Done);
            Assert.Empty(result.Issues);
            Assert.Equal(MuxPhase.Canceled, updates[^1].Phase);
            Assert.Empty(Directory.GetFiles(dir.FullName, "*.mkv", SearchOption.AllDirectories));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    private sealed class SyncProgress(Action<MuxProgress> handler) : IProgress<MuxProgress>
    {
        public void Report(MuxProgress value) => handler(value);
    }
}

public class QualityTagPreviewTests
{
    private static readonly string[] SeinfeldS3 =
    [
        "Seinfeld S03E01 The Note UHD BluRay 2160p DTS-HD MA 5 1 HEVC REMUX-FraMeSToR",
        "Seinfeld S03E02 The Truth UHD BluRay 2160p DTS-HD MA 5 1 HEVC REMUX-FraMeSToR",
    ];

    [Fact]
    public void SeasonLoad_DetectedQualityTag_AppearsInAfterPreviewAndOutputName()
    {
        // Fresh launch: quality tag blank. Loading the season auto-fills it from the release names.
        var rules = MuxRuleConfig.CreateDefault();
        rules.Naming.ShowName = "Seinfeld";
        rules.Naming.Year = 1989;
        Assert.Equal(string.Empty, rules.Naming.QualityTag);

        rules.Naming.QualityTag = QualityTagDetector.Detect(@"C:\ScratchDisk", SeinfeldS3) ?? string.Empty;
        Assert.Equal("4k", rules.Naming.QualityTag);

        var source = new EpisodeSource { InputPath = @"C:\ScratchDisk\e01.mkv", ReleaseName = SeinfeldS3[0], Season = 3, Episode = 1 };
        var planned = ReleaseInfoWriter.EpisodeOutputPath(@"C:\ScratchDisk", rules.Naming, 3, 1);
        Assert.Equal("Seinfeld (1989) S03E01 - 4k.mkv", Path.GetFileName(planned));
        Assert.Equal("Seinfeld (1989) S03E01 - 4k.mkv", SeasonMuxer.PlannedOutputName(@"C:\ScratchDisk", rules, source));
    }

    [Theory]
    [InlineData("", "Seinfeld (1989) S03E01.mkv")]
    [InlineData("   ", "Seinfeld (1989) S03E01.mkv")]
    [InlineData("1080p", "Seinfeld (1989) S03E01 - 1080p.mkv")]
    public void QualityTag_IsOmittedOnlyWhenBlank(string tag, string expected)
    {
        var naming = new OutputNamingConfig { ShowName = "Seinfeld", Year = 1989, QualityTag = tag };
        Assert.Equal(expected, naming.EpisodeFileName(3, 1));
    }

    [Fact]
    public void DoubleEpisode_KeepsQualityTag()
    {
        var naming = new OutputNamingConfig { ShowName = "Seinfeld", Year = 1989, QualityTag = "4k" };
        Assert.Equal("Seinfeld (1989) S03E17&E18 - 4k.mkv", naming.EpisodeFileName(3, 17, 18));
    }
}
