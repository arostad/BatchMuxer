using BatchMuxer.Core;
using Xunit;

namespace BatchMuxer.Core.Tests;

public class Release012Tests
{
    private sealed record Row(string Name, bool Included);

    private static EpisodeSource Source(int episode, string folder) => new()
    {
        InputPath = Path.Combine("C:\\Season", folder, folder + ".mkv"),
        ReleaseName = folder,
        ParentFolderName = folder,
        Season = 3,
        Episode = episode,
    };

    private static readonly (EpisodeSource Source, bool Included)[] Season =
    [
        (Source(1, "Seinfeld S03E01 The Note UHD BluRay 2160p REMUX-FraMeSToR"), true),
        (Source(2, "Seinfeld S03E02 The Truth UHD BluRay 2160p REMUX-FraMeSToR"), false),
        (Source(3, "Seinfeld S03E03 The Pen UHD BluRay 2160p REMUX-FraMeSToR"), true),
        (Source(4, "Seinfeld S03E04 The Dog UHD BluRay 2160p REMUX-FraMeSToR"), false),
        (Source(5, "Seinfeld S03E05 The Library UHD BluRay 2160p REMUX-FraMeSToR"), true),
    ];

    [Fact]
    public void UncheckedEpisodesAreLeftOutOfTheMuxJobInListOrder()
    {
        var rows = new[] { new Row("a", true), new Row("b", false), new Row("c", true), new Row("d", false) };
        var included = EpisodeInclusion.IncludedInOrder(rows, r => r.Included);
        Assert.Equal(["a", "c"], included.Select(r => r.Name));
    }

    [Fact]
    public void AllCheckedKeepsEveryEpisodeAndNoneCheckedKeepsNone()
    {
        var all = EpisodeInclusion.IncludedInOrder(Season, e => true);
        Assert.Equal(Season.Select(e => e.Source.Episode), all.Select(e => e.Source.Episode));

        var none = EpisodeInclusion.IncludedInOrder(Season, e => false);
        Assert.Empty(none);
    }

    [Fact]
    public void ReleaseInfoListsOnlyCheckedEpisodesInOrder()
    {
        var included = EpisodeInclusion.IncludedInOrder(Season, e => e.Included).Select(e => e.Source);
        var content = ReleaseInfoWriter.BuildContent(included);
        var lines = content.Split("\r\n");

        Assert.Equal(
        [
            "Seinfeld S03E01 The Note UHD BluRay 2160p REMUX-FraMeSToR",
            "Seinfeld S03E03 The Pen UHD BluRay 2160p REMUX-FraMeSToR",
            "Seinfeld S03E05 The Library UHD BluRay 2160p REMUX-FraMeSToR",
        ], lines);
        Assert.DoesNotContain("S03E02", content);
        Assert.DoesNotContain("S03E04", content);
    }
}
