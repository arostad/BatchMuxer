using System.Diagnostics;
using BatchMuxer.Core;
using Xunit;

namespace BatchMuxer.Core.Tests;

/// <summary>Queued jobs still pending when the main screen is cleared must keep their enqueue-time output path and plan.</summary>
public sealed class QueuedJobSnapshotTests
{
    private static readonly string MkvMerge = MkvMergeLocator.Resolve(null).Path ?? "mkvmerge";

    private static void MakeTinyMkv(string path)
    {
        var psi = new ProcessStartInfo("ffmpeg") { UseShellExecute = false, CreateNoWindow = true };
        foreach (var a in new[] { "-hide_banner", "-loglevel", "error", "-y", "-f", "lavfi", "-i", "testsrc=size=320x240:rate=24", "-f", "lavfi", "-i", "sine=frequency=440", "-t", "2", "-c:v", "libx264", "-preset", "ultrafast", "-c:a", "aac", path })
        {
            psi.ArgumentList.Add(a);
        }

        using var ff = Process.Start(psi)!;
        ff.WaitForExit();
        Assert.True(File.Exists(path), "ffmpeg did not create " + path);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PendingJobs_KeepEnqueueTimeOutput_WhenNamingChangesMidRun(bool loadOtherShow)
    {
        var root = Path.Combine(Path.GetTempPath(), "BatchMuxerSnapshotTests", "unit-" + Guid.NewGuid().ToString("N"));
        var season = Path.Combine(root, "Season A");
        try
        {
            for (var ep = 1; ep <= 4; ep++)
            {
                var dir = Path.Combine(season, $"Show.S01E{ep:00}.1080p.WEB-DL-GRP");
                Directory.CreateDirectory(dir);
                MakeTinyMkv(Path.Combine(dir, "base.mkv"));
            }

            var scan = ReleaseInfoWriter.Scan(season);
            var runner = new MkvMergeRunner(MkvMerge);
            var items = new List<SeasonMuxItem>();
            foreach (var s in scan.Episodes)
            {
                items.Add(new SeasonMuxItem { Source = s, EpisodeLabel = s.ReleaseName, Probe = await runner.ProbeAsync(s.InputPath), QualityTagOverride = "1080p" });
            }

            var rules = MuxRuleConfig.CreateDefault();
            rules.Naming.ShowName = "Modern Family";
            rules.Naming.Year = 2009;
            rules.Naming.QualityTag = "1080p";

            var expected = items.Select(i => ReleaseInfoWriter.EpisodeOutputPath(scan.DroppedRoot, rules.Naming, i.Source.Season!.Value, i.Source.Episode!.Value, i.Source.EpisodeEnd, i.QualityTagOverride)).ToList();

            var started = new Dictionary<int, string>();
            var completed = new Dictionary<int, string>();
            void OnEvent(SeasonJobEvent ev)
            {
                if (ev.Kind == SeasonJobEventKind.Started)
                {
                    started[ev.ItemIndex] = ev.OutputPath;
                    if (ev.ItemIndex == 0)
                    {
                        if (loadOtherShow)
                        {
                            // Another season loaded after the clear.
                            rules.Naming.ShowName = "Seinfeld";
                            rules.Naming.Year = 1989;
                            rules.Naming.QualityTag = "4k";
                        }
                        else
                        {
                            // What ClearEpisodes_Click does to the shared Rules.Naming while later jobs are still pending.
                            rules.Naming.ShowName = string.Empty;
                            rules.Naming.Year = null;
                            rules.Naming.QualityTag = string.Empty;
                            rules.Naming.OutputRootOverride = null;
                        }
                    }
                }
                else if (ev.Kind == SeasonJobEventKind.Completed)
                {
                    completed[ev.ItemIndex] = ev.OutputPath;
                }
            }

            var result = await new SeasonMuxer(runner).RunAsync(scan.DroppedRoot, rules, items, null, null, 1, OnEvent, CancellationToken.None);
            Assert.Equal(4, result.Done);

            var report = string.Join("\n", Enumerable.Range(0, 4).Select(i => $"{i}: started={started.GetValueOrDefault(i)} completed={completed.GetValueOrDefault(i)}"));
            var files = string.Join("\n", Directory.GetFiles(root, "*", SearchOption.AllDirectories).Where(f => !f.Contains("Season A")));
            for (var i = 0; i < 4; i++)
            {
                Assert.True(string.Equals(expected[i], completed[i], StringComparison.OrdinalIgnoreCase), $"job {i} output changed.\n{report}\nfiles:\n{files}");
                Assert.True(string.Equals(expected[i], started[i], StringComparison.OrdinalIgnoreCase), $"job {i} start description changed.\n{report}");
                Assert.True(File.Exists(expected[i]), $"missing {expected[i]}\n{report}\nfiles:\n{files}");
            }

            Assert.True(File.Exists(Path.Combine(root, "MUXED", "Modern Family (2009)", "Season 01", "Release Info.txt")), "Release Info.txt not in the season output folder\nfiles:\n" + files);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, true);
            }
        }
    }
}

