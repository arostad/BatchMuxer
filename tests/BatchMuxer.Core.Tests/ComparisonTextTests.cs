using BatchMuxer.Core;
using Xunit;

namespace BatchMuxer.Core.Tests;

public class ComparisonTextTests
{
    private static string[] Highlighted(ComparisonLine line) =>
        line.Highlights.Select(h => line.Text.Substring(h.Start, h.Length)).ToArray();

    private static PlannedTrack Track(string? name = "English", string language = "eng", bool isDefault = false,
        bool forced = false, bool sdh = false, bool original = false, bool commentary = false, TrackChange changes = TrackChange.None,
        int output = 0) => new()
    {
        SourceId = 0,
        OutputIndex = output,
        Type = "subtitles",
        Codec = "SubRip/SRT",
        Name = name,
        Language = language,
        Default = isDefault,
        Forced = forced,
        HearingImpaired = sdh,
        Original = original,
        Commentary = commentary,
        Changes = changes,
        Status = TrackStatus.Kept,
    };

    private static ComparisonText Build(PlannedTrack before, PlannedTrack? after) =>
        ComparisonText.Build(new ComparisonRow { Before = before, After = after });

    [Fact]
    public void UnchangedTrack_HasNoHighlights()
    {
        var t = Track(isDefault: true, original: true);
        var c = Build(t, t);
        Assert.Empty(c.BeforeHeader.Highlights);
        Assert.Empty(c.BeforeDetail.Highlights);
        Assert.Empty(c.AfterHeader.Highlights);
        Assert.Empty(c.AfterDetail.Highlights);
        Assert.Equal("[0] subtitles  English  —  Kept", c.BeforeHeader.Text);
    }

    [Theory]
    [InlineData("English (Forced)", "Forced", "English (Forced)", "Forced")]
    [InlineData("English", null, "English", "(no name)")]
    [InlineData(null, "Forced", null, "Forced")]
    [InlineData("", "Forced", null, "Forced")]
    [InlineData("English", "english", "English", "english")]
    public void NameChanges_HighlightOnlyTheChangedNames(string? before, string? after, string? oldHighlight, string newHighlight)
    {
        var c = Build(Track(name: before), Track(name: after));
        Assert.Equal(oldHighlight is null ? Array.Empty<string>() : new[] { oldHighlight }, Highlighted(c.BeforeHeader));
        Assert.Equal(new[] { newHighlight }, Highlighted(c.AfterHeader));
        Assert.Empty(c.BeforeDetail.Highlights);
        Assert.Empty(c.AfterDetail.Highlights);
        Assert.EndsWith("Kept, Renamed", c.BeforeHeader.Text);
    }

    [Fact]
    public void LanguageAndCombinedChanges_HaveSpecificStatus()
    {
        var before = Track(name: "English", language: "und");
        var after = Track(name: null, language: "eng", isDefault: true);
        var c = Build(before, after);
        Assert.Equal(new[] { "und" }, Highlighted(c.BeforeDetail));
        Assert.Equal(new[] { "eng", "default" }, Highlighted(c.AfterDetail));
        Assert.Equal("Kept, Renamed, Language changed und → eng, Flags changed (+default)", ComparisonText.Status(before, after));
        Assert.Equal("Kept, Language changed und → eng", ComparisonText.Status(Track(language: "und"), Track(language: "eng")));
    }

    [Fact]
    public void IndividualFlags_AreHighlightedOnTheSideWhereTheyAppear()
    {
        var before = Track(isDefault: true, forced: true, original: true);
        var after = Track(isDefault: true, sdh: true, original: true, commentary: true);
        var c = Build(before, after);
        Assert.Equal(new[] { "forced" }, Highlighted(c.BeforeDetail));
        Assert.Equal(new[] { "SDH", "commentary" }, Highlighted(c.AfterDetail));
        Assert.Equal("Kept, Flags changed (-forced, +SDH, +commentary)", ComparisonText.Status(before, after));
        Assert.Empty(c.BeforeHeader.Highlights);
    }

    [Fact]
    public void DroppedTrack_HasNoHighlights()
    {
        var c = Build(Track(language: "ara"), null);
        Assert.Empty(c.BeforeHeader.Highlights);
        Assert.Empty(c.BeforeDetail.Highlights);
        Assert.Empty(c.AfterHeader.Highlights);
        Assert.Empty(c.AfterDetail.Highlights);
        Assert.Equal("Dropped", c.AfterDetail.Text);
    }

    [Fact]
    public void ReorderedTrack_DescribesOutputPosition()
    {
        var before = Track();
        var after = Track(changes: TrackChange.Reordered, output: 2);
        var c = Build(before, after);
        Assert.Equal("Kept, Reordered [0] → [2]", ComparisonText.Status(before, after));
        Assert.Empty(c.BeforeHeader.Highlights);
        Assert.Empty(c.AfterHeader.Highlights);
    }

    [Fact]
    public void OtherDisplayedFields_AreCompared()
    {
        var before = new PlannedTrack { Type = "audio", Codec = "AAC", Language = "eng", AudioChannels = 2 };
        var after = new PlannedTrack { Type = "audio", Codec = "AC-3", Language = "eng", AudioChannels = 6 };
        var c = Build(before, after);
        Assert.Equal(new[] { "AAC", "2 ch" }, Highlighted(c.BeforeDetail));
        Assert.Equal(new[] { "AC-3", "6 ch" }, Highlighted(c.AfterDetail));
    }

    [Fact]
    public void PlannedSeason_HighlightsRuleChangesAndManualRenames()
    {
        var source = new MkvIdentification();
        source.Tracks.Add(new MkvTrack
        {
            Id = 0,
            Type = "video",
            Codec = "HEVC",
            Properties = new MkvTrackProperties { Language = "und", LanguageIetf = "und", DefaultTrack = true },
        });
        source.Tracks.Add(new MkvTrack
        {
            Id = 1,
            Type = "subtitles",
            Codec = "SubRip/SRT",
            Properties = new MkvTrackProperties { Language = "eng", LanguageIetf = "eng", TrackName = "English (SDH)", DefaultTrack = false },
        });
        source.Tracks.Add(new MkvTrack
        {
            Id = 2,
            Type = "subtitles",
            Codec = "SubRip/SRT",
            Properties = new MkvTrackProperties { Language = "ara", LanguageIetf = "ara", TrackName = "Arabic", DefaultTrack = false },
        });

        var plan = TrackPlanner.Plan(source, MuxRuleConfig.CreateDefault(), "in.mkv", "out.mkv",
            null, null, new Dictionary<int, string> { [0] = "Main video" });
        var rows = ComparisonRows.Build(plan).Select(ComparisonText.Build).ToArray();

        Assert.Empty(rows[0].BeforeHeader.Highlights);
        Assert.Equal(new[] { "Main video" }, Highlighted(rows[0].AfterHeader));
        Assert.Contains("Kept, Renamed, Language changed und → eng", rows[0].BeforeHeader.Text);
        Assert.Equal(new[] { "English (SDH)" }, Highlighted(rows[1].BeforeHeader));
        Assert.Equal(new[] { "SDH" }, Highlighted(rows[1].AfterHeader));
        Assert.Contains("SDH", Highlighted(rows[1].AfterDetail));
        Assert.Empty(rows[2].BeforeHeader.Highlights);
        Assert.Empty(rows[2].BeforeDetail.Highlights);
    }
}
