using System.Diagnostics;
using System.Text;
using BatchMuxer.Core;
using Xunit;

namespace BatchMuxer.Core.Tests;

public sealed class UndefinedLanguageDetectorTests
{
    private static readonly string MkvMerge = MkvMergeLocator.Resolve(null).Path ?? "mkvmerge";

    private const string English =
        "1\n00:00:01,000 --> 00:00:03,000\nI don't know what you want.\n\n" +
        "2\n00:00:04,000 --> 00:00:06,000\n<i>The thing is, I have to go and see them.</i>\n\n" +
        "3\n00:00:07,000 --> 00:00:09,000\n{\\an8}It was not that bad, but they said it was.\n\n" +
        "4\n00:00:10,000 --> 00:00:12,000\nYou know, this is the one that I would have wanted.\n\n" +
        "5\n00:00:13,000 --> 00:00:15,000\nWell, if you think that we can do it, then I will.\n\n";

    private const string French =
        "1\n00:00:01,000 --> 00:00:03,000\nJe ne sais pas ce que vous voulez.\n\n" +
        "2\n00:00:04,000 --> 00:00:06,000\nLa chose est que je dois aller les voir.\n\n" +
        "3\n00:00:07,000 --> 00:00:09,000\nCe n'etait pas si mal, mais ils ont dit que c'etait bien.\n\n" +
        "4\n00:00:10,000 --> 00:00:12,000\nVous savez, c'est celui que j'aurais voulu.\n\n" +
        "5\n00:00:13,000 --> 00:00:15,000\nEh bien, si vous pensez que nous pouvons le faire.\n\n";

    private const string Spanish =
        "1\n00:00:01,000 --> 00:00:03,000\nNo se lo que quieres.\n\n" +
        "2\n00:00:04,000 --> 00:00:06,000\nLa cosa es que tengo que ir a verlos.\n\n" +
        "3\n00:00:07,000 --> 00:00:09,000\nNo fue tan malo, pero dijeron que lo era.\n\n" +
        "4\n00:00:10,000 --> 00:00:12,000\nSabes, este es el que yo habria querido.\n\n" +
        "5\n00:00:13,000 --> 00:00:15,000\nBueno, si crees que podemos hacerlo, entonces lo hare.\n\n";

    [Fact]
    public void EnglishText_IsConfidentlyEnglish()
    {
        var (share, tokens, latin) = UndefinedLanguageDetector.MeasureEnglish(English);
        Assert.True(tokens >= UndefinedLanguageDetector.MinimumTokens, "tokens " + tokens);
        Assert.True(share >= UndefinedLanguageDetector.EnglishThreshold, "share " + share);
        Assert.True(latin >= 0.9);
        Assert.True(UndefinedLanguageDetector.IsConfidentlyEnglish(English));
    }

    [Theory]
    [InlineData(French)]
    [InlineData(Spanish)]
    public void ForeignLatinText_IsNotEnglish(string text)
    {
        var (share, _, _) = UndefinedLanguageDetector.MeasureEnglish(text);
        Assert.True(share < UndefinedLanguageDetector.EnglishThreshold, "share " + share);
        Assert.False(UndefinedLanguageDetector.IsConfidentlyEnglish(text));
    }

    [Fact]
    public void NonLatinText_IsNotEnglish()
    {
        var russian = "1\n00:00:01,000 --> 00:00:03,000\nЯ не знаю, чего ты хочешь.\n\n2\n00:00:04,000 --> 00:00:06,000\nДело в том, что мне нужно их увидеть.\n\n";
        Assert.False(UndefinedLanguageDetector.IsConfidentlyEnglish(russian));
    }

    [Fact]
    public void TooFewTokens_IsNotConfident()
    {
        Assert.False(UndefinedLanguageDetector.IsConfidentlyEnglish("1\n00:00:01,000 --> 00:00:02,000\nThe end.\n"));
    }

    [Theory]
    [InlineData("English [CC]", true)]
    [InlineData("English", true)]
    [InlineData("Eng", true)]
    [InlineData("SDH English", true)]
    [InlineData("English Commentary", true)]
    [InlineData("Strength", false)]
    [InlineData("French", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void NameImpliesEnglish_UsesWordBoundaries(string? name, bool expected) =>
        Assert.Equal(expected, UndefinedLanguageDetector.NameImpliesEnglish(name));

    [Fact]
    public void InferredEnglishSrt_NamedCc_IsKeptAsSdh_AndPgsIsDropped()
    {
        var srt = Sub(2, "SubRip/SRT", "S_TEXT/UTF8", "und", null);
        srt.InferredLanguage = "eng";
        srt.LanguageInferenceNote = "text check: 58% common English words";
        var pgs = Sub(3, "HDMV PGS", "S_HDMV/PGS", "eng", null);
        var plan = TrackPlanner.Plan(Source(srt, pgs), MuxRuleConfig.CreateDefault(), "synthetic.mkv");

        var after = plan.After.Single(t => t.SourceId == 2);
        Assert.Equal("eng", after.Language);
        Assert.True(string.IsNullOrEmpty(after.Name));
        Assert.False(after.HearingImpaired);
        Assert.Contains("text check", after.LanguageNote);
        Assert.DoesNotContain(plan.After, t => t.SourceId == 3);
        var status = ComparisonText.Status(plan.Before.Single(t => t.SourceId == 2), after);
        Assert.Contains("Language tag changed und", status);
        Assert.Contains("text check", status);
    }

    [Fact]
    public void InferredEnglishSrt_NamedCc_IsKeptAsSdh()
    {
        var srt = Sub(2, "SubRip/SRT", "S_TEXT/UTF8", "und", "English [CC]");
        srt.InferredLanguage = "eng";
        srt.LanguageInferenceNote = "text check: 58% common English words";
        var plan = TrackPlanner.Plan(Source(srt), MuxRuleConfig.CreateDefault(), "synthetic.mkv");
        var after = plan.After.Single(t => t.SourceId == 2);
        Assert.Equal("eng", after.Language);
        Assert.Equal("SDH", after.Name);
        Assert.True(after.HearingImpaired);
    }
    [Fact]
    public void UndSrt_WithoutInference_IsStillDropped()
    {
        var srt = Sub(2, "SubRip/SRT", "S_TEXT/UTF8", "und", "English [CC]");
        var plan = TrackPlanner.Plan(Source(srt), MuxRuleConfig.CreateDefault(), "synthetic.mkv");
        Assert.DoesNotContain(plan.After, t => t.SourceId == 2);
        Assert.Equal("non-preferred language", plan.Before.Single(t => t.SourceId == 2).DropReason);
    }

    [Fact]
    public void UndAudio_NamedEnglish_BecomesEng_ButCommentaryIsStillDropped()
    {
        var audio = new MkvTrack
        {
            Id = 1,
            Type = "audio",
            Codec = "AAC",
            Properties = new MkvTrackProperties { Language = "und", TrackName = "English", DefaultTrack = true, AudioChannels = 2 },
        };
        audio.InferredLanguage = "eng";
        audio.LanguageInferenceNote = "guessed from track name, check after muxing";
        var commentary = new MkvTrack
        {
            Id = 4,
            Type = "audio",
            Codec = "AAC",
            Properties = new MkvTrackProperties { Language = "und", TrackName = "English Commentary", AudioChannels = 2 },
        };
        commentary.InferredLanguage = "eng";
        var source = Source();
        source.Tracks.RemoveAll(t => t.Type == "audio");
        source.Tracks.Add(audio);
        source.Tracks.Add(commentary);

        var plan = TrackPlanner.Plan(source, MuxRuleConfig.CreateDefault(), "synthetic.mkv");
        var kept = plan.After.Single(t => t.SourceId == 1);
        Assert.Equal("eng", kept.Language);
        Assert.Contains("guessed from track name", kept.LanguageNote);
        Assert.DoesNotContain(plan.After, t => t.SourceId == 4);
        Assert.Equal("commentary", plan.Before.Single(t => t.SourceId == 4).DropReason);
        Assert.Contains(plan.MkvMergeArguments, a => a == "1:eng");
    }

    [Fact]
    public async Task ApplyAsync_DetectsEnglishText_AndNameHints_OnRealFile()
    {
        var dir = Path.Combine(Path.GetTempPath(), "BatchMuxerLangTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var eng = Path.Combine(dir, "eng.srt");
            var fre = Path.Combine(dir, "fre.srt");
            File.WriteAllText(eng, English, new UTF8Encoding(false));
            File.WriteAllText(fre, French, new UTF8Encoding(false));
            var video = Path.Combine(dir, "base.mkv");
            Run("ffmpeg", "-hide_banner", "-loglevel", "error", "-y", "-f", "lavfi", "-i", "testsrc=size=160x120:rate=5", "-f", "lavfi", "-i", "sine=frequency=440", "-t", "2", "-c:v", "libx264", "-preset", "ultrafast", "-c:a", "aac", video);
            var mkv = Path.Combine(dir, "test.mkv");
            Run(MkvMerge, "-o", mkv, "--language", "1:und", "--track-name", "1:English", video, "--language", "0:und", "--track-name", "0:English [CC]", eng, "--language", "0:und", "--track-name", "0:French", fre);
            Assert.True(File.Exists(mkv));

            var probe = (await new MkvMergeRunner(MkvMerge).ProbeDetailedAsync(mkv, "E01")).Identification;
            Assert.NotNull(probe);
            var corrections = await UndefinedLanguageDetector.ApplyAsync(probe!, mkv, "S01E01", MkvMerge);
            var again = await UndefinedLanguageDetector.ApplyAsync(probe!, mkv, "S01E01", MkvMerge);

            var audio = probe!.Tracks.Single(t => t.IsAudio);
            Assert.Equal("eng", audio.InferredLanguage);
            var subs = probe.Tracks.Where(t => t.IsSubtitle).OrderBy(t => t.Id).ToList();
            Assert.Equal("eng", subs[0].InferredLanguage);
            Assert.Null(subs[1].InferredLanguage);
            Assert.Contains(corrections, c => c.VerifiedFromText && c.TrackName == "English [CC]");
            Assert.Contains(corrections, c => !c.VerifiedFromText && c.TrackType == "audio");
            Assert.Equal(corrections.Count, again.Count);

            var plan = TrackPlanner.Plan(probe, MuxRuleConfig.CreateDefault(), mkv);
            var keptSub = plan.After.Single(t => t.SourceId == subs[0].Id);
            Assert.Equal("SDH", keptSub.Name);
            Assert.True(keptSub.HearingImpaired);
            Assert.Equal("eng", keptSub.Language);
            Assert.DoesNotContain(plan.After, t => t.SourceId == subs[1].Id);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (IOException) { }
        }
    }

    private static void Run(string exe, params string[] args)
    {
        var psi = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        p.StandardOutput.ReadToEnd();
        p.StandardError.ReadToEnd();
        p.WaitForExit();
    }

    private static MkvTrack Sub(int id, string codec, string codecId, string language, string? name) => new()
    {
        Id = id,
        Type = "subtitles",
        Codec = codec,
        Properties = new MkvTrackProperties { CodecId = codecId, Language = language, LanguageIetf = language, TrackName = name },
    };

    private static MkvIdentification Source(params MkvTrack[] subs)
    {
        var m = new MkvIdentification { Container = new MkvContainer { Properties = new MkvContainerProperties() } };
        m.Tracks.Add(new MkvTrack { Id = 0, Type = "video", Codec = "HEVC/H.265/MPEG-H", Properties = new MkvTrackProperties { Language = "und", DefaultTrack = true } });
        m.Tracks.Add(new MkvTrack { Id = 1, Type = "audio", Codec = "DTS-HD Master Audio", Properties = new MkvTrackProperties { Language = "eng", TrackName = "DTS-HD MA 5.1", DefaultTrack = true, AudioChannels = 6 } });
        m.Tracks.AddRange(subs);
        return m;
    }
    [Theory]
    [InlineData("zlib")]
    [InlineData("none")]
    public void Sampler_ReadsCompressedAndUncompressedSrt(string compression)
    {
        var dir = Path.Combine(Path.GetTempPath(), "BatchMuxerLangTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var eng = Path.Combine(dir, "eng.srt");
            File.WriteAllText(eng, English, new UTF8Encoding(false));
            var video = Path.Combine(dir, "base.mkv");
            Run("ffmpeg", "-hide_banner", "-loglevel", "error", "-y", "-f", "lavfi", "-i", "testsrc=size=160x120:rate=5", "-f", "lavfi", "-i", "sine=frequency=440", "-t", "2", "-c:v", "libx264", "-preset", "ultrafast", "-c:a", "aac", video);
            var mkv = Path.Combine(dir, "test.mkv");
            Run(MkvMerge, "-o", mkv, video, "--compression", "0:" + compression, "--language", "0:und", "--track-name", "0:English [CC]", eng);
            Assert.True(File.Exists(mkv));

            var sample = MatroskaSubtitleSampler.Sample(mkv, [3]);
            Assert.True(sample.TextByTrackNumber.TryGetValue(3, out var text), "track 3 missing");
            Assert.Contains("I don't know what you want", text);
            Assert.True(UndefinedLanguageDetector.IsConfidentlyEnglish(text!), text);
            Assert.True(sample.BytesRead < 8 * 1024 * 1024, "read " + sample.BytesRead);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (IOException) { }
        }
    }
}
