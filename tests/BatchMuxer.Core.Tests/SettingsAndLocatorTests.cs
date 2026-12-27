using System.Text.Json;
using System.Text.Json.Serialization;
using BatchMuxer.Core;
using Xunit;

namespace BatchMuxer.Core.Tests;

public sealed class MkvMergeLocatorTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "bm-locator-" + Guid.NewGuid().ToString("N"));

    public MkvMergeLocatorTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private string MakeExe(string folder)
    {
        var dir = Path.Combine(_root, folder);
        Directory.CreateDirectory(dir);
        var exe = Path.Combine(dir, "mkvmerge.exe");
        File.WriteAllBytes(exe, [0]);
        return exe;
    }

    [Fact]
    public void ManualOverride_Found_WinsOverAutoDetect()
    {
        var manual = MakeExe("manual");
        var auto = MakeExe("auto");
        var result = MkvMergeLocator.Resolve(manual, [auto]);
        Assert.Equal(manual, result.Path);
        Assert.Equal(MkvMergeSource.ManualOverride, result.Source);
        Assert.Equal("Manual override", result.SourceText);
        Assert.Null(result.MissingOverride);
    }

    [Fact]
    public void ManualOverride_Missing_FallsBackToAutoDetect_AndReportsOverride()
    {
        var auto = MakeExe("auto");
        var missing = Path.Combine(_root, "gone", "mkvmerge.exe");
        var result = MkvMergeLocator.Resolve(missing, [auto]);
        Assert.Equal(auto, result.Path);
        Assert.Equal(MkvMergeSource.AutoDetected, result.Source);
        Assert.Equal(missing, result.MissingOverride);
    }

    [Fact]
    public void ManualOverride_Missing_AndNothingAutoDetected_IsNotFound()
    {
        var missing = Path.Combine(_root, "gone", "mkvmerge.exe");
        var result = MkvMergeLocator.Resolve(missing, [Path.Combine(_root, "none", "mkvmerge.exe")]);
        Assert.False(result.Found);
        Assert.Equal(MkvMergeSource.NotFound, result.Source);
        Assert.Equal("Not found", result.SourceText);
        Assert.Equal(missing, result.MissingOverride);
    }

    [Fact]
    public void AutoDetect_UsesFirstExistingCandidate()
    {
        var second = MakeExe("second");
        var third = MakeExe("third");
        var result = MkvMergeLocator.Resolve(null, [Path.Combine(_root, "first", "mkvmerge.exe"), second, third]);
        Assert.Equal(second, result.Path);
        Assert.Equal(MkvMergeSource.AutoDetected, result.Source);
    }

    [Fact]
    public void Reset_ClearsOverride_AndAutoDetects()
    {
        var manual = MakeExe("manual");
        var auto = MakeExe("auto");
        var settings = new AppSettings { MkvMergePathOverride = manual };
        Assert.Equal(MkvMergeSource.ManualOverride, MkvMergeLocator.Resolve(settings.MkvMergePathOverride, [auto]).Source);

        settings.MkvMergePathOverride = null; // Reset to auto-detect
        var result = MkvMergeLocator.Resolve(settings.MkvMergePathOverride, [auto]);
        Assert.Equal(auto, result.Path);
        Assert.Equal(MkvMergeSource.AutoDetected, result.Source);
    }

    [Fact]
    public void QuotedOrBlankOverride_IsHandled()
    {
        var manual = MakeExe("manual");
        Assert.Equal(MkvMergeSource.ManualOverride, MkvMergeLocator.Resolve("\"" + manual + "\"", []).Source);
        Assert.Equal(MkvMergeSource.NotFound, MkvMergeLocator.Resolve("   ", []).Source);
        Assert.Null(MkvMergeLocator.Resolve("   ", []).MissingOverride);
    }

    [Fact]
    public void AutoDetectCandidates_UseStandardLocationsOnly()
    {
        var candidates = MkvMergeLocator.AutoDetectCandidates(
            pathVariable: "C:\\Tools;\"D:\\Bin\"",
            appDirectory: "C:\\Apps\\BatchMuxer",
            programFiles: "C:\\Program Files",
            programFilesX86: "C:\\Program Files (x86)",
            localAppData: "C:\\Users\\u\\AppData\\Local");
        var list = candidates.ToList();

        Assert.Contains("D:\\Bin\\mkvmerge.exe", list);
        Assert.Contains("C:\\Apps\\BatchMuxer\\mkvmerge.exe", list);
        Assert.Contains("C:\\Program Files\\MKVToolNix\\mkvmerge.exe", list);
        Assert.Contains("C:\\Program Files (x86)\\MKVToolNix\\mkvmerge.exe", list);
        Assert.Contains("C:\\Users\\u\\AppData\\Local\\Programs\\MKVToolNix\\mkvmerge.exe", list);
        Assert.DoesNotContain(list, c => c.Contains("dev\\tools", StringComparison.OrdinalIgnoreCase));
    }
}

public sealed class AppSettingsPersistenceTests
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };

    [Fact]
    public void NewSettings_HaveExpectedDefaults()
    {
        var s = new AppSettings();
        Assert.True(s.CheckForUpdatesAtLaunch);
        Assert.Null(s.DefaultOutputFolder);
        Assert.Null(s.MkvMergePathOverride);
        var d = MuxRuleConfig.CreateDefault();
        Assert.Equal("eng", d.PreferredLanguages);
        Assert.True(d.DropNonEnglishSubtitles);
        Assert.True(d.StripGlobalTags);
        Assert.Equal(string.Empty, d.StandardSubtitleName);
        Assert.Equal("SDH", d.SdhSubtitleName);
        Assert.True(d.SetSdhHearingImpairedFlag);
        Assert.Equal(@"(^|[[\](){}.+=#-])(forced|signs)([[\](){}.+=#-]|$)", d.ForcedSubtitleRegex);
        Assert.Equal(@"(^|[[\](){} .+=#-])(cc|sdh)([[\](){} .+=#-]|$)", d.SdhSubtitleRegex);
    }

    [Fact]
    public void RoundTrip_PreservesNewSettingsAndRules()
    {
        var s = new AppSettings
        {
            Schema = 1,
            DefaultOutputFolder = @"F:\BatchMuxerTest",
            CheckForUpdatesAtLaunch = false,
            MkvMergePathOverride = @"C:\Tools\MKVToolNix\mkvmerge.exe",
        };
        s.Rules.PreferredLanguages = "eng, fre";
        s.Rules.DropCommentaryTracks = false;
        s.Rules.StripGlobalTags = false;
        s.Rules.StandardSubtitleName = "Full";
        s.Rules.SdhSubtitleName = "CC";
        s.Rules.SetSdhHearingImpairedFlag = false;
        s.Rules.IncludeChapters = false;
        s.Rules.Theme = ThemePreference.Dark;
        s.PrepareForSave();

        var json = JsonSerializer.Serialize(s, Options);
        Assert.Contains("\"MkvMergePathOverride\"", json);
        Assert.Contains("\"DefaultOutputFolder\"", json);
        Assert.Contains("\"CheckForUpdatesAtLaunch\"", json);

        var loaded = JsonSerializer.Deserialize<AppSettings>(json, Options)!;
        loaded.NormalizeAfterLoad();
        Assert.Equal(@"F:\BatchMuxerTest", loaded.DefaultOutputFolder);
        Assert.False(loaded.CheckForUpdatesAtLaunch);
        Assert.Equal(@"C:\Tools\MKVToolNix\mkvmerge.exe", loaded.MkvMergePathOverride);
        Assert.Equal(@"C:\Tools\MKVToolNix\mkvmerge.exe", loaded.Rules.MkvMergePath);
        Assert.Equal("eng, fre", loaded.Rules.PreferredLanguages);
        Assert.False(loaded.Rules.DropCommentaryTracks);
        Assert.False(loaded.Rules.StripGlobalTags);
        Assert.Equal("Full", loaded.Rules.StandardSubtitleName);
        Assert.Equal("CC", loaded.Rules.SdhSubtitleName);
        Assert.False(loaded.Rules.SetSdhHearingImpairedFlag);
        Assert.False(loaded.Rules.IncludeChapters);
        Assert.Equal(ThemePreference.Dark, loaded.Rules.Theme);
    }

    [Fact]
    public void OlderSettings_MigrateMkvMergePath_AndDefaultUpdatesOn()
    {
        const string old = """
            {
              "Schema": 1,
              "Rules": {
                "DropNonEnglishSubtitles": true,
                "StripGlobalTags": true,
                "MkvMergePath": "C:\\Tools\\MKVToolNix\\mkvmerge.exe",
                "Theme": "Dark"
              }
            }
            """;
        var loaded = JsonSerializer.Deserialize<AppSettings>(old, Options)!;
        loaded.UpgradeFromOlderSchema();
        loaded.NormalizeAfterLoad();
        Assert.Equal(@"C:\Tools\MKVToolNix\mkvmerge.exe", loaded.MkvMergePathOverride);
        Assert.True(loaded.CheckForUpdatesAtLaunch);
        Assert.Null(loaded.DefaultOutputFolder);
        Assert.True(loaded.Rules.StripGlobalTags);
        Assert.Equal("eng", loaded.Rules.PreferredLanguages);
    }

    [Fact]
    public void ResetRulesToDefaults_RestoresFactoryRules_KeepsCustomRulesAndTheme()
    {
        var r = MuxRuleConfig.CreateDefault();
        r.CustomRules.Add(new CustomTrackRule("Notes About Nothing"));
        r.Theme = ThemePreference.Light;
        r.PreferredLanguages = "ger";
        r.DropAllAttachments = false;
        r.SdhSubtitleName = "CC";
        r.ForcedSubtitleRegex = "forced";
        r.OriginalLanguageMode = OriginalLanguageMode.Disabled;

        r.ResetRulesToDefaults();

        var d = MuxRuleConfig.CreateDefault();
        Assert.Equal(d.PreferredLanguages, r.PreferredLanguages);
        Assert.Equal(d.DropAllAttachments, r.DropAllAttachments);
        Assert.Equal(d.SdhSubtitleName, r.SdhSubtitleName);
        Assert.Equal(d.ForcedSubtitleRegex, r.ForcedSubtitleRegex);
        Assert.Equal(d.OriginalLanguageMode, r.OriginalLanguageMode);
        Assert.Single(r.CustomRules);
        Assert.Equal(ThemePreference.Light, r.Theme);
    }

    [Fact]
    public void ValidateRegexes_ReportsInvalidPattern()
    {
        var r = MuxRuleConfig.CreateDefault();
        Assert.Null(r.ValidateRegexes());
        r.SdhSubtitleRegex = "(cc|sdh";
        Assert.Contains("SDH / CC", r.ValidateRegexes());
        r.SdhSubtitleRegex = "";
        Assert.Contains("empty", r.ValidateRegexes());
    }

    [Fact]
    public void PreferredLanguages_MatchConfiguredCodes()
    {
        var r = MuxRuleConfig.CreateDefault();
        Assert.True(r.IsPreferredLanguage("en"));
        Assert.True(r.IsPreferredLanguage("eng"));
        Assert.False(r.IsPreferredLanguage("fre"));
        r.PreferredLanguages = "fre, de";
        Assert.True(r.IsPreferredLanguage("fra"));
        Assert.True(r.IsPreferredLanguage("ger"));
        Assert.False(r.IsPreferredLanguage("eng"));
        r.PreferredLanguages = "all";
        Assert.True(r.IsPreferredLanguage("jpn"));
    }
}
