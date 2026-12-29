using System.Text.Json;
using BatchMuxer.Core;
using Xunit;

namespace BatchMuxer.Core.Tests;

public class ForcedSubtitleNameTests
{
    private static EpisodeMuxPlan Plan(string? forcedName, string? sourceName, bool forced = false, IReadOnlyDictionary<int, string>? names = null)
    {
        var source = new MkvIdentification { Container = new MkvContainer { Properties = new MkvContainerProperties() } };
        source.Tracks.Add(new MkvTrack { Id = 0, Type = "video", Codec = "HEVC/H.265", Properties = new MkvTrackProperties { Language = "eng", DefaultTrack = true } });
        source.Tracks.Add(new MkvTrack { Id = 1, Type = "subtitles", Codec = "SubRip/SRT", Properties = new MkvTrackProperties { Language = "eng", TrackName = sourceName, ForcedTrack = forced } });
        source.Tracks.Add(new MkvTrack { Id = 2, Type = "subtitles", Codec = "SubRip/SRT", Properties = new MkvTrackProperties { Language = "eng", TrackName = "English" } });
        source.Tracks.Add(new MkvTrack { Id = 3, Type = "subtitles", Codec = "SubRip/SRT", Properties = new MkvTrackProperties { Language = "eng", TrackName = "English (SDH)" } });
        var rules = MuxRuleConfig.CreateDefault();
        if (forcedName is not null)
        {
            rules.ForcedSubtitleName = forcedName;
        }

        return TrackPlanner.Plan(source, rules, "in.mkv", "out.mkv", null, null, names);
    }

    [Theory]
    [InlineData(null, "English (Forced)", false, "Forced")]
    [InlineData(null, null, true, "Forced")]
    [InlineData("  Signs & Songs  ", "English (Forced)", false, "Signs & Songs")]
    [InlineData("Signs & Songs", null, true, "Signs & Songs")]
    [InlineData("", "English (Forced)", false, null)]
    [InlineData("   ", null, true, null)]
    public void ForcedSubtitles_UseConfiguredName(string? setting, string? sourceName, bool forcedFlag, string? expected)
    {
        var plan = Plan(setting, sourceName, forcedFlag);
        var forced = Assert.Single(plan.After, t => t.SourceId == 1);
        Assert.Equal(SubtitleCategory.Forced, forced.Category);
        Assert.True(forced.Forced);
        Assert.Equal(expected, forced.Name);
        Assert.Null(Assert.Single(plan.After, t => t.SourceId == 2).Name);
        Assert.Equal("SDH", Assert.Single(plan.After, t => t.SourceId == 3).Name);

        var args = plan.MkvMergeArguments.ToList();
        var nameArgs = args.Select((v, i) => (v, i))
            .Where(x => x.v == "--track-name" && x.i + 1 < args.Count && args[x.i + 1].StartsWith("1:"))
            .Select(x => args[x.i + 1])
            .ToArray();
        string[] expectedArgs = (sourceName ?? string.Empty) == (expected ?? string.Empty)
            ? []
            : ["1:" + (expected ?? string.Empty)];
        Assert.Equal(expectedArgs, nameArgs);
    }

    [Fact]
    public void ManualRename_StillOverridesCustomForcedName()
    {
        var plan = Plan("Signs", "English (Forced)", names: new Dictionary<int, string> { [1] = "Manual" });
        Assert.Equal("Manual", Assert.Single(plan.After, t => t.SourceId == 1).Name);
    }

    [Theory]
    [InlineData("{\"Schema\":1,\"Rules\":{\"StandardSubtitleName\":\"Full\"}}", "Forced")]
    [InlineData("{\"Schema\":1,\"Rules\":{\"ForcedSubtitleName\":null}}", "Forced")]
    [InlineData("{\"Schema\":1,\"Rules\":{\"ForcedSubtitleName\":\"Signs\"}}", "Signs")]
    [InlineData("{\"Schema\":1,\"Rules\":{\"ForcedSubtitleName\":\"\"}}", "")]
    public void Load_DefaultsMissingForcedName_AndPreservesSavedValue(string json, string expected)
    {
        var loaded = JsonSerializer.Deserialize<AppSettings>(json)!;
        loaded.UpgradeFromOlderSchema();
        loaded.NormalizeAfterLoad();
        loaded.PrepareForSave();
        Assert.Equal(expected, loaded.Rules.ForcedSubtitleName);

        var again = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(loaded))!;
        again.NormalizeAfterLoad();
        Assert.Equal(expected, again.Rules.ForcedSubtitleName);
    }

    [Fact]
    public void Reset_RestoresDefaultForcedName()
    {
        var rules = MuxRuleConfig.CreateDefault();
        Assert.Equal("Forced", rules.ForcedSubtitleName);
        rules.ForcedSubtitleName = "";
        rules.ResetRulesToDefaults();
        Assert.Equal("Forced", rules.ForcedSubtitleName);
    }
}
