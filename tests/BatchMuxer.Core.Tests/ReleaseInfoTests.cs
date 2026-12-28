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

    private const string FlatStem = "Harry.Potter.S01E01.Sorcerers.Stone.2160p.UHD.BluRay.DDP5.1.H.265-FLUX";
    private const string FlatStemSpaces = "Harry Potter S01E01 Sorcerers Stone 2160p UHD BluRay DDP5 1 H 265-FLUX";

    private string MakeFlatDrop(string folderName)
    {
        var dir = Path.Combine(Path.GetDirectoryName(_root)!, folderName);
        Directory.CreateDirectory(dir);
        File.WriteAllBytes(Path.Combine(dir, FlatStem + ".mkv"), [0]);
        return dir;
    }

    [Fact]
    public void ReleaseInfo_Nested_AutoAndParentFolder_UseSubfolderName_FileNameUsesStem()
    {
        var scan = ReleaseInfoWriter.Scan(_root);
        var first = scan.Episodes[0];
        Assert.False(first.IsFlat);
        var folder = "Seinfeld S03E01 The Note UHD BluRay 2160p DTS-HD MA 5 1 HEVC REMUX-FraMeSToR";
        var stem = folder.Replace(' ', '.');

        Assert.Equal(folder, ReleaseInfoWriter.ResolveReleaseInfoName(first, ReleaseInfoSource.Auto, replaceDotsInFileNames: true));
        Assert.Equal(folder, ReleaseInfoWriter.ResolveReleaseInfoName(first, ReleaseInfoSource.Auto, replaceDotsInFileNames: false));
        Assert.Equal(folder, ReleaseInfoWriter.ResolveReleaseInfoName(first, ReleaseInfoSource.ParentFolder, replaceDotsInFileNames: true));
        Assert.Equal(folder, ReleaseInfoWriter.ResolveReleaseInfoName(first, ReleaseInfoSource.ParentFolder, replaceDotsInFileNames: false));
        Assert.Equal(stem.Replace('.', ' '), ReleaseInfoWriter.ResolveReleaseInfoName(first, ReleaseInfoSource.FileName, replaceDotsInFileNames: true));
        Assert.Equal(stem, ReleaseInfoWriter.ResolveReleaseInfoName(first, ReleaseInfoSource.FileName, replaceDotsInFileNames: false));
    }

    [Fact]
    public void ReleaseInfo_Nested_DefaultContent_Unchanged()
    {
        var scan = ReleaseInfoWriter.Scan(_root);
        Assert.Equal(
            ReleaseInfoWriter.BuildContent(scan.Episodes, ReleaseInfoSource.Auto, replaceDotsInFileNames: true),
            ReleaseInfoWriter.BuildContent(scan.Episodes));
        Assert.All(ReleaseInfoWriter.BuildContent(scan.Episodes).Split("\r\n"), line => Assert.DoesNotContain('.', line));
    }

    [Fact]
    public void ReleaseInfo_Flat_Auto_UsesFileName_AndReplacesDotsByDefault()
    {
        var dir = MakeFlatDrop("Harry Potter Movies");
        var scan = ReleaseInfoWriter.Scan(dir);
        var ep = Assert.Single(scan.Episodes);
        Assert.True(ep.IsFlat);
        Assert.Equal(FlatStem, ep.ReleaseName);

        Assert.Equal(FlatStemSpaces, ReleaseInfoWriter.BuildContent(scan.Episodes));
        Assert.Equal(FlatStemSpaces, ReleaseInfoWriter.ResolveReleaseInfoName(ep, ReleaseInfoSource.Auto, replaceDotsInFileNames: true));
        Assert.Equal(FlatStem, ReleaseInfoWriter.ResolveReleaseInfoName(ep, ReleaseInfoSource.Auto, replaceDotsInFileNames: false));
    }

    [Fact]
    public void ReleaseInfo_Flat_ParentFolder_UsesEnclosingFolderName_WithoutTouchingDots()
    {
        var dir = MakeFlatDrop("Harry.Potter.S01");
        var ep = Assert.Single(ReleaseInfoWriter.Scan(dir).Episodes);
        Assert.Equal("Harry.Potter.S01", ReleaseInfoWriter.ResolveReleaseInfoName(ep, ReleaseInfoSource.ParentFolder, replaceDotsInFileNames: true));
        Assert.Equal("Harry.Potter.S01", ReleaseInfoWriter.ResolveReleaseInfoName(ep, ReleaseInfoSource.ParentFolder, replaceDotsInFileNames: false));
    }

    [Fact]
    public void ReleaseInfo_Flat_FileName_ReplacesDotsOnlyWhenEnabled()
    {
        var dir = MakeFlatDrop("Harry Potter Movies");
        var scan = ReleaseInfoWriter.Scan(dir);
        Assert.Equal(FlatStemSpaces, ReleaseInfoWriter.BuildContent(scan.Episodes, ReleaseInfoSource.FileName, replaceDotsInFileNames: true));
        Assert.Equal(FlatStem, ReleaseInfoWriter.BuildContent(scan.Episodes, ReleaseInfoSource.FileName, replaceDotsInFileNames: false));
        var line = ReleaseInfoWriter.BuildContent(scan.Episodes, ReleaseInfoSource.FileName, replaceDotsInFileNames: true);
        Assert.Contains("H 265-FLUX", line, StringComparison.Ordinal);
        Assert.Contains("DDP5 1", line, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReleaseInfo_Write_HonorsSettings()
    {
        var dir = MakeFlatDrop("Harry Potter Movies");
        var scan = ReleaseInfoWriter.Scan(dir);
        var path = Path.Combine(dir, "out", ReleaseInfoWriter.FileName);
        await ReleaseInfoWriter.WriteAsync(path, scan.Episodes, ReleaseInfoSource.FileName, replaceDotsInFileNames: false);
        Assert.Equal(FlatStem, await File.ReadAllTextAsync(path));
        await ReleaseInfoWriter.WriteAsync(path, scan.Episodes, ReleaseInfoSource.Auto, replaceDotsInFileNames: true);
        Assert.Equal(FlatStemSpaces, await File.ReadAllTextAsync(path));
    }

    [Fact]
    public void AppSettings_ReleaseInfo_Defaults_AndOlderSettingsWithoutKeysGetDefaults()
    {
        var fresh = new AppSettings();
        Assert.Equal(ReleaseInfoSource.Auto, fresh.ReleaseInfoSource);
        Assert.True(fresh.ReplaceDotsInReleaseInfoFileNames);

        var options = new System.Text.Json.JsonSerializerOptions { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };
        var older = System.Text.Json.JsonSerializer.Deserialize<AppSettings>("{\"Schema\":1,\"CheckForUpdatesAtLaunch\":true,\"WarnOnMissingEpisodes\":false}", options)!;
        Assert.Equal(ReleaseInfoSource.Auto, older.ReleaseInfoSource);
        Assert.True(older.ReplaceDotsInReleaseInfoFileNames);
        Assert.False(older.WarnOnMissingEpisodes);

        var saved = new AppSettings { ReleaseInfoSource = ReleaseInfoSource.ParentFolder, ReplaceDotsInReleaseInfoFileNames = false };
        var json = System.Text.Json.JsonSerializer.Serialize(saved, options);
        Assert.Contains("\"ParentFolder\"", json, StringComparison.Ordinal);
        var loaded = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(json, options)!;
        Assert.Equal(ReleaseInfoSource.ParentFolder, loaded.ReleaseInfoSource);
        Assert.False(loaded.ReplaceDotsInReleaseInfoFileNames);
    }

    [Fact]
    public void MkvMergeRunner_CustomPathMissing_FallsBackWithoutThrowing()
    {
        var runner = new MkvMergeRunner(Path.Combine(_root, "missing", "mkvmerge.exe"));
        var found = runner.Locate();
        Assert.True(found is null || File.Exists(found));
    }
}
