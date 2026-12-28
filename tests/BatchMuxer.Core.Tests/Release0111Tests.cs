using BatchMuxer.Core;
using Xunit;

namespace BatchMuxer.Core.Tests;

public class Release0111Tests
{
    private static MkvTrack Track(int id, string type, string codec, string? language, string? name, bool? isDefault = null, bool forced = false) => new()
    {
        Id = id,
        Type = type,
        Codec = codec,
        Properties = new MkvTrackProperties
        {
            Language = language,
            LanguageIetf = language,
            TrackName = name,
            DefaultTrack = isDefault,
            ForcedTrack = forced,
        },
    };

    private static MkvTrack Video(int id, bool? isDefault) => Track(id, "video", "HEVC/H.265/MPEG-H", "eng", null, isDefault);
    private static MkvTrack Audio(int id, bool? isDefault, string? name = null) => Track(id, "audio", "DTS-HD Master Audio", "eng", name, isDefault);
    private static MkvTrack Sub(int id, string? name, bool forced = false, string language = "eng") => Track(id, "subtitles", "SubRip/SRT", language, name, false, forced);

    private static MkvIdentification Source(params MkvTrack[] tracks)
    {
        var m = new MkvIdentification
        {
            Container = new MkvContainer { Properties = new MkvContainerProperties() },
        };
        m.Tracks.AddRange(tracks);
        return m;
    }

    private static EpisodeMuxPlan Plan(MkvIdentification src, IReadOnlyDictionary<int, bool>? keep = null, IReadOnlyDictionary<int, string>? names = null) =>
        TrackPlanner.Plan(src, MuxRuleConfig.CreateDefault(), "in.mkv", "out.mkv", keep, null, names);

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

    [Theory]
    [InlineData("English (Forced)")]
    [InlineData("English-Forced")]
    [InlineData("English (Forced) | SRT")]
    public void NamedForcedEnglishSubtitle_IsRenamedToForced(string name)
    {
        var plan = Plan(Source(Video(0, true), Audio(1, true), Sub(2, name), Sub(3, "English")));
        var forced = Assert.Single(plan.After, t => t.SourceId == 2);
        Assert.Equal(SubtitleCategory.Forced, forced.Category);
        Assert.Equal("Forced", forced.Name);
        Assert.True(forced.Forced);
        Assert.True(forced.Changes.HasFlag(TrackChange.Renamed));
        Assert.True(HasArgPair(plan.MkvMergeArguments, "--track-name", "2:Forced"));
    }

    [Fact]
    public void UnnamedForcedEnglishSubtitle_IsNamedForced()
    {
        var plan = Plan(Source(Video(0, true), Audio(1, true), Sub(2, null, forced: true), Sub(3, "English")));
        var forced = Assert.Single(plan.After, t => t.SourceId == 2);
        Assert.Equal("Forced", forced.Name);
        Assert.True(HasArgPair(plan.MkvMergeArguments, "--track-name", "2:Forced"));
    }

    [Fact]
    public void AfterRename_OverridesForcedNormalization()
    {
        var plan = Plan(
            Source(Video(0, true), Audio(1, true), Sub(2, "English (Forced)"), Sub(3, "English")),
            names: new Dictionary<int, string> { [2] = "Signs & Songs" });
        Assert.Equal("Signs & Songs", Assert.Single(plan.After, t => t.SourceId == 2).Name);
        Assert.True(HasArgPair(plan.MkvMergeArguments, "--track-name", "2:Signs & Songs"));
        Assert.False(HasArgPair(plan.MkvMergeArguments, "--track-name", "2:Forced"));
    }

    [Fact]
    public void VideoMissingDefaultFlag_FirstKeptVideoBecomesDefault()
    {
        var plan = Plan(Source(Video(0, false), Audio(1, true), Sub(2, "English")));
        var video = Assert.Single(plan.After, t => t.SourceId == 0);
        Assert.True(video.Default);
        Assert.True(video.Changes.HasFlag(TrackChange.FlagChanged));
        Assert.Contains("default", video.FlagsText);
        Assert.False(Assert.Single(plan.Before, t => t.SourceId == 0).Default);
        Assert.True(Assert.Single(plan.Before, t => t.SourceId == 0).Changes.HasFlag(TrackChange.FlagChanged));
        Assert.True(HasArgPair(plan.MkvMergeArguments, "--default-track-flag", "0:yes"));
    }

    [Fact]
    public void AudioMissingDefaultFlag_FirstKeptAudioBecomesDefault()
    {
        var plan = Plan(Source(Video(0, true), Audio(1, false), Audio(2, false), Sub(3, "English")));
        Assert.True(Assert.Single(plan.After, t => t.SourceId == 1).Default);
        Assert.False(Assert.Single(plan.After, t => t.SourceId == 2).Default);
        Assert.True(HasArgPair(plan.MkvMergeArguments, "--default-track-flag", "1:yes"));
        Assert.False(HasArgPair(plan.MkvMergeArguments, "--default-track-flag", "2:yes"));
        Assert.False(HasArgPair(plan.MkvMergeArguments, "--default-track-flag", "0:yes"));
    }

    [Fact]
    public void OriginalDefaultAudioDropped_RemainingKeptAudioBecomesDefault()
    {
        var plan = Plan(
            Source(Video(0, true), Audio(1, true, "Commentary"), Audio(2, false), Sub(3, "English")),
            keep: new Dictionary<int, bool> { [1] = false });
        Assert.DoesNotContain(plan.After, t => t.SourceId == 1);
        Assert.Equal(TrackStatus.Dropped, Assert.Single(plan.Before, t => t.SourceId == 1).Status);
        Assert.True(Assert.Single(plan.After, t => t.SourceId == 2).Default);
        Assert.True(HasArgPair(plan.MkvMergeArguments, "--default-track-flag", "2:yes"));
    }

    [Fact]
    public void AlreadyDefaultVideoAndAudio_AreLeftUnchanged()
    {
        var plan = Plan(Source(Video(0, true), Audio(1, false), Audio(2, true), Sub(3, "English")));
        Assert.True(Assert.Single(plan.After, t => t.SourceId == 0).Default);
        Assert.False(Assert.Single(plan.After, t => t.SourceId == 1).Default);
        Assert.True(Assert.Single(plan.After, t => t.SourceId == 2).Default);
        Assert.DoesNotContain("--default-track-flag", plan.MkvMergeArguments);
    }
}
