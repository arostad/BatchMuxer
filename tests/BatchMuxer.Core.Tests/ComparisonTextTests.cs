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
    [InlineData("English", null, "English", "(no track name)")]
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
        var expected = string.IsNullOrEmpty(after) ? "Kept, Removed track name" : string.IsNullOrEmpty(before) ? "Kept, Named track" : "Kept, Renamed track";
        Assert.EndsWith(expected, c.BeforeHeader.Text);
    }

    [Fact]
    public void LanguageAndCombinedChanges_HaveSpecificStatus()
    {
        var before = Track(name: "English", language: "und");
        var after = Track(name: null, language: "eng", isDefault: true);
        var c = Build(before, after);
        Assert.Equal(new[] { "und" }, Highlighted(c.BeforeDetail));
        Assert.Equal(new[] { "eng", "default" }, Highlighted(c.AfterDetail));
        Assert.Equal("Kept, Removed track name, Language tag changed und → eng, Flags changed (+default)", ComparisonText.Status(before, after));
        Assert.Equal("Kept, Language tag changed und → eng", ComparisonText.Status(Track(language: "und"), Track(language: "eng")));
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
        Assert.Contains("Kept, Named track, Language tag changed und → eng", rows[0].BeforeHeader.Text);
        Assert.Equal(new[] { "English (SDH)" }, Highlighted(rows[1].BeforeHeader));
        Assert.Equal(new[] { "SDH" }, Highlighted(rows[1].AfterHeader));
        Assert.Contains("SDH", Highlighted(rows[1].AfterDetail));
        Assert.Empty(rows[2].BeforeHeader.Highlights);
        Assert.Empty(rows[2].BeforeDetail.Highlights);
    }

    [Theory]
    [InlineData("English", null, "Kept, Removed track name")]
    [InlineData("English", "", "Kept, Removed track name")]
    [InlineData(null, "SDH", "Kept, Named track")]
    [InlineData("", "Forced", "Kept, Named track")]
    [InlineData("English (Forced)", "Forced", "Kept, Renamed track")]
    [InlineData("English", "english", "Kept, Renamed track")]
    [InlineData("English", "English", "Kept")]
    [InlineData(null, "", "Kept")]
    [InlineData("", null, "Kept")]
    public void NameStatus_DependsOnWhetherNameWasRemovedAddedOrChanged(string? before, string? after, string expected)
    {
        Assert.Equal(expected, ComparisonText.Status(Track(name: before), Track(name: after)));
    }

    private static string PlannedNameStatus(string? original, bool forced, bool sdh, string? manual, out string? output)
    {
        var source = new MkvIdentification();
        source.Tracks.Add(new MkvTrack
        {
            Id = 0,
            Type = "subtitles",
            Codec = "SubRip/SRT",
            Properties = new MkvTrackProperties
            {
                Language = "eng",
                LanguageIetf = "eng",
                TrackName = original,
                DefaultTrack = false,
                ForcedTrack = forced,
                FlagHearingImpaired = sdh,
            },
        });
        var overrides = manual is null ? null : new Dictionary<int, string> { [0] = manual };
        var plan = TrackPlanner.Plan(source, MuxRuleConfig.CreateDefault(), "in.mkv", "out.mkv", null, null, overrides);
        var row = Assert.Single(ComparisonRows.Build(plan));
        Assert.NotNull(row.After);
        output = row.After.Name;
        return ComparisonText.Status(row.Before, row.After);
    }

    [Theory]
    [InlineData("English", false, false, null, "Removed track name")]
    [InlineData(null, true, false, "Forced", "Named track")]
    [InlineData(null, false, true, "SDH", "Named track")]
    [InlineData("English (Forced)", true, false, "Forced", "Renamed track")]
    [InlineData(null, false, false, null, null)]
    public void AutomaticNameChanges_ShowStatusForPlannedName(string? original, bool forced, bool sdh, string? expectedName, string? expected)
    {
        var status = PlannedNameStatus(original, forced, sdh, null, out var output);
        Assert.Equal(expectedName, string.IsNullOrEmpty(output) ? null : output);
        var parts = status.Split(", ");
        Assert.Equal("Kept", parts[0]);
        Assert.Equal(expected, parts.Skip(1).FirstOrDefault(p => p is "Removed track name" or "Named track" or "Renamed track"));
    }

    [Theory]
    [InlineData("English", "", null, "Removed track name")]
    [InlineData("English", "   ", null, "Removed track name")]
    [InlineData(null, "Dialogue", "Dialogue", "Named track")]
    [InlineData("English", "Dialogue", "Dialogue", "Renamed track")]
    [InlineData("English", "English", "English", null)]
    [InlineData(null, "", null, null)]
    public void ManualRenames_ShowStatusForResultingName(string? original, string manual, string? expectedName, string? expected)
    {
        var status = PlannedNameStatus(original, false, false, manual, out var output);
        Assert.Equal(expectedName, string.IsNullOrEmpty(output) ? null : output);
        if (expected is null)
        {
            Assert.Equal("Kept", status);
        }
        else
        {
            Assert.Equal("Kept, " + expected, status);
        }
    }
}
