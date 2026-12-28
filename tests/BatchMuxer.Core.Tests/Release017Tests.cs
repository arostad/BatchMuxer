using BatchMuxer.Core;
using Xunit;

namespace BatchMuxer.Core.Tests;

public class Release017Tests
{
    private static MkvTrack Sub(int id, string? name, bool forced = false, bool hi = false, string language = "eng") => new()
    {
        Id = id,
        Type = "subtitles",
        Codec = "SubRip/SRT",
        Properties = new MkvTrackProperties
        {
            CodecId = "S_TEXT/UTF8",
            Language = language,
            LanguageIetf = language,
            TrackName = name,
            ForcedTrack = forced,
            FlagHearingImpaired = hi,
        },
    };

    private static MkvIdentification Source(params MkvTrack[] subs)
    {
        var m = new MkvIdentification
        {
            Container = new MkvContainer { Properties = new MkvContainerProperties() },
        };
        m.Tracks.Add(new MkvTrack { Id = 0, Type = "video", Codec = "HEVC/H.265/MPEG-H", Properties = new MkvTrackProperties { Language = "eng", DefaultTrack = true } });
        m.Tracks.Add(new MkvTrack { Id = 1, Type = "audio", Codec = "DTS-HD Master Audio", Properties = new MkvTrackProperties { Language = "eng", TrackName = "DTS-HD MA 5.1", AudioChannels = 6 } });
        m.Tracks.AddRange(subs);
        return m;
    }

    private static EpisodeMuxPlan Plan(MkvIdentification src, IReadOnlyDictionary<int, string>? names = null) =>
        TrackPlanner.Plan(src, MuxRuleConfig.CreateDefault(), "in.mkv", "out.mkv", null, null, names);

    private static bool HasArgPair(IReadOnlyList<string> args, string option, string value)
    {
        for (var i = 0; i < args.Count - 1; i++)
        {
            if (args[i] == option && args[i + 1] == value)
            {
                return true;
            }
        }

        return false;
    }

    [Fact]
    public void UnnamedHearingImpairedSubtitle_IsSdh_NamedSdh_WithHearingImpairedFlag()
    {
        var plan = Plan(Source(Sub(2, null, hi: true)));
        var sub = Assert.Single(plan.After, t => t.SourceId == 2);
        Assert.Equal(SubtitleCategory.Sdh, sub.Category);
        Assert.Equal("SDH", sub.Name);
        Assert.True(sub.HearingImpaired);
        Assert.False(sub.Forced);
        Assert.True(HasArgPair(plan.MkvMergeArguments, "--track-name", "2:SDH"));
    }

    [Fact]
    public void UnnamedForcedSubtitle_IsForced_NamedForced_WithForcedFlag()
    {
        var plan = Plan(Source(Sub(2, "  ", forced: true), Sub(3, null)));
        var forced = Assert.Single(plan.After, t => t.SourceId == 2);
        Assert.Equal(SubtitleCategory.Forced, forced.Category);
        Assert.Equal("Forced", forced.Name);
        Assert.True(forced.Forced);
        Assert.True(HasArgPair(plan.MkvMergeArguments, "--track-name", "2:Forced"));

        var standard = Assert.Single(plan.After, t => t.SourceId == 3);
        Assert.Equal(SubtitleCategory.Standard, standard.Category);
        Assert.True(string.IsNullOrEmpty(standard.Name));

        var order = plan.After.Where(t => t.Type == "subtitles").Select(t => t.SourceId).ToArray();
        Assert.Equal(new[] { 2, 3 }, order);
    }

    [Fact]
    public void NamedForcedSubtitle_IsRenamedToForced()
    {
        var plan = Plan(Source(Sub(2, "English (Forced)", forced: true)));
        var sub = Assert.Single(plan.After, t => t.SourceId == 2);
        Assert.Equal(SubtitleCategory.Forced, sub.Category);
        Assert.Equal("Forced", sub.Name);
        Assert.True(sub.Forced);
        Assert.True(HasArgPair(plan.MkvMergeArguments, "--track-name", "2:Forced"));
    }

    [Fact]
    public void AfterNameOverride_RenamesKeptTrack_AndWritesTrackNameArgument()
    {
        var src = Source(Sub(2, "English | SRT"));
        var plan = Plan(src, new Dictionary<int, string> { [1] = "Surround", [2] = "English" });
        Assert.Equal("Surround", Assert.Single(plan.After, t => t.SourceId == 1).Name);
        Assert.Equal("English", Assert.Single(plan.After, t => t.SourceId == 2).Name);
        Assert.True(HasArgPair(plan.MkvMergeArguments, "--track-name", "1:Surround"));
        Assert.True(HasArgPair(plan.MkvMergeArguments, "--track-name", "2:English"));
    }

    [Fact]
    public void AfterNameOverride_Blank_ClearsOutputName_AndWritesEmptyTrackNameArgument()
    {
        // Named source: clearing must write an empty --track-name so mkvmerge drops the source name.
        var src = Source(Sub(2, "English (SDH) | SRT"));
        var before = Plan(src);
        Assert.Equal("SDH", Assert.Single(before.After, t => t.SourceId == 2).Name);

        var plan = Plan(src, new Dictionary<int, string> { [2] = "   ", [1] = "" });
        Assert.Null(Assert.Single(plan.After, t => t.SourceId == 2).Name);
        Assert.Null(Assert.Single(plan.After, t => t.SourceId == 1).Name);
        Assert.True(HasArgPair(plan.MkvMergeArguments, "--track-name", "2:"));
        Assert.True(HasArgPair(plan.MkvMergeArguments, "--track-name", "1:"));
        Assert.False(HasArgPair(plan.MkvMergeArguments, "--track-name", "2:SDH"));
    }
}
