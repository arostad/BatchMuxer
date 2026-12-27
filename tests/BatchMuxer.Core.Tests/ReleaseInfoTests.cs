using BatchMuxer.Core;
using Xunit;

namespace BatchMuxer.Core.Tests;

public class ReleaseInfoTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "BatchMuxerTests", Guid.NewGuid().ToString("N"), "Season 03");

    private static readonly string[] Releases =
    [
        "Seinfeld S03E02 The Truth UHD BluRay 2160p DTS-HD MA 5 1 HEVC REMUX-FraMeSToR",
        "Seinfeld S03E04 The Dog UHD BluRay 2160p DTS-HD MA 5 1 HEVC REMUX-FraMeSToR",
        "Seinfeld S03E01 The Note UHD BluRay 2160p DTS-HD MA 5 1 HEVC REMUX-FraMeSToR",
        "Seinfeld S03E03 The Pen UHD BluRay 2160p DTS-HD MA 5 1 HEVC REMUX-FraMeSToR",
    ];

    public ReleaseInfoTests()
    {
        foreach (var r in Releases)
        {
            Directory.CreateDirectory(Path.Combine(_root, r));
            File.WriteAllBytes(Path.Combine(_root, r, r.Replace(' ', '.') + ".mkv"), [0]);
        }

        Directory.CreateDirectory(Path.Combine(_root, "MUXED", "Seinfeld S03E09 Old"));
        File.WriteAllBytes(Path.Combine(_root, "MUXED", "Seinfeld S03E09 Old", "old.mkv"), [0]);
    }

    public void Dispose()
    {
        // The default output goes to the parent of the season folder; that parent is unique to this test.
        var container = Path.GetDirectoryName(_root)!;
        if (Directory.Exists(container))
        {
            Directory.Delete(container, recursive: true);
        }

        GC.SuppressFinalize(this);
    }

    private static OutputNamingConfig Naming() => new() { ShowName = "Seinfeld", Year = 1989, QualityTag = "4k" };

    [Fact]
    public void Scan_FindsReleaseFolders_InEpisodeOrder_AndSkipsMuxed()
    {
        var scan = ReleaseInfoWriter.Scan(_root);
        Assert.Equal(4, scan.Episodes.Count);
        Assert.Equal(new int?[] { 1, 2, 3, 4 }, scan.Episodes.Select(e => e.Episode).ToArray());
        Assert.All(scan.Episodes, e => Assert.Equal(3, e.Season));
        Assert.StartsWith("Seinfeld S03E01", scan.Episodes[0].ReleaseName, StringComparison.Ordinal);
    }

    [Fact]
    public void ReleaseInfo_Content_IsCrlfWithoutTrailingNewline()
    {
        var scan = ReleaseInfoWriter.Scan(_root);
        var content = ReleaseInfoWriter.BuildContent(scan.Episodes);
        var expected = string.Join("\r\n", new[]
        {
            "Seinfeld S03E01 The Note UHD BluRay 2160p DTS-HD MA 5 1 HEVC REMUX-FraMeSToR",
            "Seinfeld S03E02 The Truth UHD BluRay 2160p DTS-HD MA 5 1 HEVC REMUX-FraMeSToR",
            "Seinfeld S03E03 The Pen UHD BluRay 2160p DTS-HD MA 5 1 HEVC REMUX-FraMeSToR",
            "Seinfeld S03E04 The Dog UHD BluRay 2160p DTS-HD MA 5 1 HEVC REMUX-FraMeSToR",
        });
        Assert.Equal(expected, content);
        Assert.False(content.EndsWith('\n'));
    }

    [Fact]
    public void OutputPaths_FollowImdbYearScheme()
    {
        var naming = Naming();
        Assert.Equal(
            Path.Combine(Path.GetDirectoryName(_root)!, "MUXED", "Seinfeld (1989)", "Season 03", "Seinfeld (1989) S03E01 - 4k.mkv"),
            ReleaseInfoWriter.EpisodeOutputPath(_root, naming, 3, 1));
        Assert.Equal(
            Path.Combine(Path.GetDirectoryName(_root)!, "MUXED", "Seinfeld (1989)", "Season 03", "Release Info.txt"),
            ReleaseInfoWriter.ReleaseInfoPath(_root, naming, 3));

        naming.QualityTag = string.Empty;
        Assert.Equal("Seinfeld (1989) S03E01.mkv", naming.EpisodeFileName(3, 1));
    }

    [Fact]
    public async Task Write_CreatesReleaseInfoInSeasonFolder()
    {
        var scan = ReleaseInfoWriter.Scan(_root);
        var path = ReleaseInfoWriter.ReleaseInfoPath(_root, Naming(), 3);
        await ReleaseInfoWriter.WriteAsync(path, scan.Episodes);
        var bytes = await File.ReadAllBytesAsync(path);
        Assert.Equal(ReleaseInfoWriter.BuildContent(scan.Episodes), System.Text.Encoding.UTF8.GetString(bytes));
        Assert.NotEqual(0xEF, bytes[0]);
    }

    [Fact]
    public void MkvMergeRunner_CustomPathMissing_FallsBackWithoutThrowing()
    {
        var runner = new MkvMergeRunner(Path.Combine(_root, "missing", "mkvmerge.exe"));
        var found = runner.Locate();
        Assert.True(found is null || File.Exists(found));
    }
}
