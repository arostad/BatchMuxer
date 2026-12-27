using BatchMuxer.Core;
using Xunit;

namespace BatchMuxer.Core.Tests;

public class NamedExtraSubtitleTests
{
    private static string FixturePath(string name) => Path.Combine(AppContext.BaseDirectory, "Fixtures", name);

    private static MkvIdentification Load(string name) => MkvIdentification.Parse(File.ReadAllText(FixturePath(name)));

    [Fact]
    public void SeinfeldLayout_NoCustomRules_NotesAboutNothing_KeepsName_AndSortsAfterSdh()
    {
        // Same track layout as Seinfeld S02E01; no entry in Custom track rules.
        var plan = TrackPlanner.Plan(Load("S03E01_before.json"), MuxRuleConfig.CreateDefault(), "S02E01");

        var pgs = plan.Before.Single(t => t.SourceId == 2);
        Assert.Equal(TrackStatus.Dropped, pgs.Status);
        Assert.Equal("PGS, SRT available", pgs.DropReason);

        var sdhPgs = plan.Before.Single(t => t.SourceId == 4);
        Assert.Equal(TrackStatus.Dropped, sdhPgs.Status);
        Assert.Equal("PGS, SRT available", sdhPgs.DropReason);

        var standard = plan.After.Single(t => t.SourceId == 3);
        Assert.Equal(SubtitleCategory.Standard, standard.Category);
        Assert.Null(standard.Name);
        Assert.Equal(2, standard.OutputIndex);

        var sdh = plan.After.Single(t => t.SourceId == 5);
        Assert.Equal(SubtitleCategory.Sdh, sdh.Category);
        Assert.Equal("SDH", sdh.Name);
        Assert.True(sdh.HearingImpaired);
        Assert.Equal(3, sdh.OutputIndex);

        var notes = plan.After.Single(t => t.SourceId == 38);
        Assert.Equal(TrackStatus.Kept, notes.Status);
        Assert.Equal(SubtitleCategory.Custom, notes.Category);
        Assert.Equal("Notes About Nothing", notes.Name);
        Assert.False(notes.Changes.HasFlag(TrackChange.Renamed));
        Assert.Equal(4, notes.OutputIndex);
        Assert.True(notes.Original);

        Assert.Equal(new[] { 0, 1, 3, 5, 38 }, plan.After.Select(t => t.SourceId).ToArray());

        var args = plan.MkvMergeArguments.ToList();
        Assert.DoesNotContain("38:", args);
        Assert.Equal("0:0,0:1,0:3,0:5,0:38", args[args.IndexOf("--track-order") + 1]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("English")]
    [InlineData("Eng")]
    [InlineData("en")]
    [InlineData("English (US)")]
    [InlineData("English (UK)")]
    [InlineData("English (United States)")]
    [InlineData("English (United Kingdom)")]
    [InlineData("English | SRT")]
    [InlineData("English (SRT)")]
    [InlineData("English - SRT")]
    [InlineData("English [SRT]")]
    [InlineData("English SRT")]
    [InlineData("English | PGS")]
    [InlineData("English | HDMV PGS")]
    [InlineData("English (PGS)")]
    [InlineData("English | VobSub")]
    [InlineData("English | ASS")]
    [InlineData("English | UTF-8")]
    [InlineData("English | SubRip")]
    [InlineData("English | SubRip/SRT")]
    [InlineData("English | Full")]
    [InlineData("English (Full)")]
    [InlineData("Full")]
    [InlineData("Full English")]
    [InlineData("Standard")]
    [InlineData("Regular")]
    [InlineData("Default")]
    [InlineData("SRT")]
    [InlineData("PGS")]
    [InlineData("HDMV PGS")]
    [InlineData("SubRip")]
    [InlineData("SubRip/SRT")]
    public void GenericStandardNames_StayStandard_LoseName_AndSortBeforeSdh(string? name)
    {
        var plan = Plan(
            Sub(2, "SubRip/SRT", name),
            Sub(3, "SubRip/SRT", "English (SDH) | SRT"));

        var t = plan.After.Single(x => x.SourceId == 2);
        Assert.Equal(SubtitleCategory.Standard, t.Category);
        Assert.Null(t.Name);
        Assert.Equal(2, t.OutputIndex);
        Assert.Equal(3, plan.After.Single(x => x.SourceId == 3).OutputIndex);
    }

    [Theory]
    [InlineData("Notes About Nothing")]
    [InlineData("Trivia")]
    [InlineData("Pop-Up Facts")]
    [InlineData("Director's Notes")]
    [InlineData("Production Notes")]
    [InlineData("Songs & Lyrics")]
    public void NamedExtras_KeepName_AndSortAfterSdh(string name)
    {
        var plan = Plan(
            Sub(2, "SubRip/SRT", name),
            Sub(3, "SubRip/SRT", "English (SDH) | SRT"),
            Sub(4, "SubRip/SRT", "English | SRT"));

        Assert.Equal(new[] { 4, 3, 2 }, plan.After.Where(t => t.Type == "subtitles").Select(t => t.SourceId).ToArray());
        var t = plan.After.Single(x => x.SourceId == 2);
        Assert.Equal(SubtitleCategory.Custom, t.Category);
        Assert.Equal(name, t.Name);
        Assert.Equal(4, t.OutputIndex);
    }

    [Theory]
    [InlineData("Trivia (Forced)", SubtitleCategory.Forced)]
    [InlineData("[Signs] Songs", SubtitleCategory.Forced)]
    [InlineData("Trivia SDH", SubtitleCategory.Sdh)]
    [InlineData("Trivia (CC)", SubtitleCategory.Sdh)]
    public void ForcedAndSdhRegexes_WinOverNamedExtra(string name, SubtitleCategory expected)
    {
        var plan = Plan(Sub(2, "SubRip/SRT", name));
        Assert.Equal(expected, plan.After.Single(x => x.SourceId == 2).Category);
    }

    [Fact]
    public void NamedExtraPgsOnly_IsNotDropped_WhenGenericStandardSrtExists()
    {
        var plan = Plan(
            Sub(2, "HDMV PGS", "English"),
            Sub(3, "SubRip/SRT", "English | SRT"),
            Sub(4, "HDMV PGS", "Notes About Nothing"));

        var notes = plan.Before.Single(t => t.SourceId == 4);
        Assert.Equal(TrackStatus.Kept, notes.Status);
        Assert.Equal(SubtitleCategory.Custom, notes.Category);
        Assert.Equal("Notes About Nothing", notes.Name);
        Assert.Equal(new[] { 3, 4 }, plan.After.Where(t => t.Type == "subtitles").Select(t => t.SourceId).ToArray());
    }

    [Fact]
    public void SameNamedExtra_PgsAndSrt_DropsPgs_KeepsSrt()
    {
        var plan = Plan(
            Sub(2, "SubRip/SRT", "English | SRT"),
            Sub(3, "HDMV PGS", "Notes About Nothing"),
            Sub(4, "SubRip/SRT", " notes about nothing "));

        Assert.Equal(TrackStatus.Dropped, plan.Before.Single(t => t.SourceId == 3).Status);
        Assert.Equal("PGS, SRT available", plan.Before.Single(t => t.SourceId == 3).DropReason);
        Assert.Equal(new[] { 2, 4 }, plan.After.Where(t => t.Type == "subtitles").Select(t => t.SourceId).ToArray());
    }

    [Fact]
    public void DifferentNamedExtras_DoNotDropEachOthersPgs()
    {
        var plan = Plan(
            Sub(2, "HDMV PGS", "Notes About Nothing"),
            Sub(3, "SubRip/SRT", "Trivia"),
            Sub(4, "SubRip/SRT", "English | SRT"));

        Assert.Equal(TrackStatus.Kept, plan.Before.Single(t => t.SourceId == 2).Status);
        Assert.Equal(new[] { 4, 2, 3 }, plan.After.Where(t => t.Type == "subtitles").Select(t => t.SourceId).ToArray());
    }

    private static MkvTrack Sub(int id, string codec, string? name) => new()
    {
        Id = id,
        Type = "subtitles",
        Codec = codec,
        Properties = new MkvTrackProperties
        {
            CodecId = codec == "HDMV PGS" ? "S_HDMV/PGS" : "S_TEXT/UTF8",
            Language = "eng",
            LanguageIetf = "eng",
            TrackName = name,
            DefaultTrack = false,
            ForcedTrack = false,
        },
    };

    private static EpisodeMuxPlan Plan(params MkvTrack[] subs)
    {
        var m = new MkvIdentification
        {
            Container = new MkvContainer { Properties = new MkvContainerProperties() },
        };
        m.Tracks.Add(new MkvTrack { Id = 0, Type = "video", Codec = "HEVC/H.265/MPEG-H", Properties = new MkvTrackProperties { Language = "und", DefaultTrack = true } });
        m.Tracks.Add(new MkvTrack { Id = 1, Type = "audio", Codec = "DTS-HD Master Audio", Properties = new MkvTrackProperties { Language = "eng", TrackName = "DTS-HD MA 5.1", DefaultTrack = true, AudioChannels = 6 } });
        m.Tracks.AddRange(subs);
        return TrackPlanner.Plan(m, MuxRuleConfig.CreateDefault(), "synthetic.mkv");
    }
}
