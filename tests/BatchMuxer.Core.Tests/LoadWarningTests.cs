using BatchMuxer.Core;
using Xunit;

namespace BatchMuxer.Core.Tests;

public sealed class LoadWarningTests
{
    private static LanguageCorrection Correction(
        string episode,
        int number,
        string type,
        string? name,
        LanguageEvidenceKind evidence,
        double? share = null,
        string tag = "und",
        string codec = "SubRip/SRT") =>
        new(episode, number - 1, type, name, "", evidence is LanguageEvidenceKind.TextAndName or LanguageEvidenceKind.TextOnly)
        {
            TrackNumber = number,
            Codec = codec,
            LanguageTag = tag,
            Evidence = evidence,
            EnglishShare = share,
            NameSaysEnglish = UndefinedLanguageDetector.NameImpliesEnglish(name),
        };

    [Theory]
    [InlineData(LanguageEvidenceKind.TextAndName, 0.50, 97)]
    [InlineData(LanguageEvidenceKind.TextOnly, 0.25, 90)]
    [InlineData(LanguageEvidenceKind.TextOnly, 0.50, 96)]
    [InlineData(LanguageEvidenceKind.TextOnly, 0.60, 99)]
    [InlineData(LanguageEvidenceKind.TextOnly, 0.95, 99)]
    [InlineData(LanguageEvidenceKind.AudioName, null, 70)]
    [InlineData(LanguageEvidenceKind.ImageName, null, 65)]
    [InlineData(LanguageEvidenceKind.SamplerCapName, null, 60)]
    public void Confidence_Scores_Follow_The_Documented_Rules(LanguageEvidenceKind kind, double? share, int expected) =>
        Assert.Equal(expected, LanguageConfidence.Score(kind, share));

    [Theory]
    [InlineData(97, "High")]
    [InlineData(90, "High")]
    [InlineData(89, "Medium")]
    [InlineData(70, "Medium")]
    [InlineData(60, "Medium")]
    [InlineData(59, "Low")]
    public void Confidence_Levels(int score, string level) => Assert.Equal(level, LanguageConfidence.Level(score));

    [Fact]
    public void Identical_Language_Issues_Are_Grouped_Across_Episodes()
    {
        var sources = new[]
        {
            new LanguageWarningSource(Correction("S03E01", 2, "audio", "English", LanguageEvidenceKind.AudioName, codec: "AAC"), "Set language to English", "S03E01"),
            new LanguageWarningSource(Correction("S03E02", 2, "audio", "English", LanguageEvidenceKind.AudioName, codec: "AAC"), "Set language to English", "S03E02"),
            new LanguageWarningSource(Correction("S03E06", 3, "subtitles", "English [CC]", LanguageEvidenceKind.TextAndName, 0.50), "Set language to English; renamed SDH; hearing-impaired flag on", "S03E06"),
        };

        var report = LoadWarningBuilder.Build("Seinfeld", "1989", 3, 5, sources, [], null, []);
        Assert.Equal(2, report.Count);
        var sub = report.Warnings[0];
        Assert.Equal("S03E06", sub.EpisodeSummary);
        Assert.Equal(97, sub.Confidence);
        Assert.Equal("High", sub.ConfidenceLevel);
        Assert.Contains(sub.Fields, f => f.Label == "Track" && f.Lines[0] == "#3 · Subtitles · SubRip/SRT · name “English [CC]”");
        Assert.Contains(sub.Fields, f => f.Label == "Problem" && f.Lines[0] == "Language tag is undetermined (und)");
        Assert.Contains(sub.Fields, f => f.Label == "Action" && f.Lines[0].Contains("renamed SDH"));
        var evidence = sub.Fields.Single(f => f.Label == "Evidence");
        Assert.True(evidence.Bullets);
        Assert.Equal(2, evidence.Lines.Count);
        Assert.Contains("50% everyday English words", evidence.Lines[1]);
        Assert.Contains("English usually scores 40% or more; other languages under 15%", evidence.Lines[1]);
        Assert.DoesNotContain("typically", evidence.Lines[1]);

        var audio = report.Warnings[1];
        Assert.Equal(["S03E01", "S03E02"], audio.Episodes);
        Assert.Equal("2 episodes", audio.EpisodeSummary);
        Assert.Equal(70, audio.Confidence);
        Assert.Equal("Medium", audio.ConfidenceLevel);
        Assert.Contains("audio has no text to check", audio.BasedOn);
    }

    [Fact]
    public void Different_Actions_Are_Not_Grouped()
    {
        var sources = new[]
        {
            new LanguageWarningSource(Correction("S03E01", 3, "subtitles", "English [CC]", LanguageEvidenceKind.TextAndName, 0.5), "Set language to English; renamed SDH", "S03E01"),
            new LanguageWarningSource(Correction("S03E02", 3, "subtitles", "English [CC]", LanguageEvidenceKind.TextAndName, 0.5), "Set language to English; dropped", "S03E02"),
        };
        var report = LoadWarningBuilder.Build("Seinfeld", "1989", 3, 2, sources, [], null, []);
        Assert.Equal(2, report.Count);
    }

    [Fact]
    public void Report_Aggregates_All_Warning_Kinds_And_Titles_The_Window()
    {
        var sources = new[]
        {
            new LanguageWarningSource(Correction("S03E06", 3, "subtitles", "English [CC]", LanguageEvidenceKind.TextAndName, 0.5), "Set language to English", "S03E06"),
        };
        var chapters = new SeasonChapterReport(SeasonChapterStatus.AllMissing, 5, ["S03E01", "S03E02", "S03E03", "S03E04", "S03E06"]);
        var report = LoadWarningBuilder.Build("Seinfeld", "1989", 3, 5, sources, ["S03E05"], chapters, []);
        Assert.Equal(3, report.Count);
        Assert.Equal("3 warnings found in Season 03", report.Title);
        Assert.Equal("Seinfeld (1989) · Season 03 · 5 episodes loaded", report.Subtitle);
        Assert.Equal(
            [LoadWarningKind.UndefinedLanguage, LoadWarningKind.MissingEpisodes, LoadWarningKind.Chapters],
            report.Warnings.Select(w => w.Kind));
        var missing = report.Warnings[1];
        Assert.Contains(missing.Fields, f => f.Label == "Missing" && f.Lines.SequenceEqual(new[] { "S03E05" }));
        var ch = report.Warnings[2];
        Assert.Contains(ch.Fields, f => f.Label == "Problem" && f.Lines[0] == "None of the 5 episodes contain chapters");
        Assert.Null(ch.Confidence);
    }

    [Fact]
    public void Chapters_That_Are_Only_Partly_Missing_Are_Not_Listed()
    {
        var chapters = new SeasonChapterReport(SeasonChapterStatus.Inconsistent, 3, ["S03E02"]);
        var report = LoadWarningBuilder.Build(null, null, null, 3, [], [], chapters, []);
        Assert.Equal(0, report.Count);
    }

    [Fact]
    public void Single_Warning_Uses_Singular_Title()
    {
        var report = LoadWarningBuilder.Build("Seinfeld (1989)", "1989", 3, 1, [], ["S03E02"], null, []);
        Assert.Equal("1 warning found in Season 03", report.Title);
        Assert.Equal("Seinfeld (1989) · Season 03 · 1 episode loaded", report.Subtitle);
    }

    [Fact]
    public void Double_Episode_Anomaly_Shows_Expected_Versus_Actual()
    {
        var anomaly = new DoubleEpisodeAnomaly("S03E17&E18", "Seinfeld S03E17-E18", 2, true, false,
            TimeSpan.FromMinutes(23), TimeSpan.FromMinutes(22), 1_000_000_000, 1_000_000_000);
        var report = LoadWarningBuilder.Build("Seinfeld", "1989", 3, 22, [], [], null, [anomaly]);
        var w = Assert.Single(report.Warnings);
        Assert.Equal(LoadWarningKind.DoubleEpisode, w.Kind);
        Assert.Contains(w.Fields, f => f.Label == "Length" && f.Lines[0].Contains("shorter than expected"));
        Assert.Contains(w.Fields, f => f.Label == "Size" && !f.Lines[0].Contains("smaller"));
    }
}
