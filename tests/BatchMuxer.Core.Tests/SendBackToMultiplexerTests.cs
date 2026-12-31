using BatchMuxer.Core;
using Xunit;

namespace BatchMuxer.Core.Tests;

public sealed class SendBackToMultiplexerTests
{
    private static JobQueueEntry Job(string root, string file, bool snapshot = true) => new()
    {
        InputPath = Path.Combine(root, file, file + ".mkv"),
        Snapshot = snapshot
            ? new QueuedJobSnapshot
            {
                DroppedRoot = root,
                Source = new EpisodeSource { InputPath = Path.Combine(root, file, file + ".mkv"), ReleaseName = file },
                ShowName = "Show",
            }
            : null,
    };

    [Fact]
    public void GrayedOut_WhenEverySelectedEpisodeIsStillLoaded()
    {
        var a = Job(@"D:\Show\S01", "E01");
        var b = Job(@"D:\Show\S01", "E02");
        var loaded = new[] { a.InputPath, b.InputPath.ToUpperInvariant() };
        var q = SendBackToMultiplexer.Qualifying([a, b], loaded);
        Assert.Empty(q);
        Assert.Equal(SendBackPlacement.None, SendBackToMultiplexer.Placement(q, @"D:\Show\S01", 2));
    }

    [Fact]
    public void Enabled_WhenEpisodeWasClearedOrRemoved()
    {
        var a = Job(@"D:\Show\S01", "E01");
        var b = Job(@"D:\Show\S01", "E02");
        var q = SendBackToMultiplexer.Qualifying([a, b], []);
        Assert.Equal(2, q.Count);
        Assert.Equal(SendBackPlacement.Add, SendBackToMultiplexer.Placement(q, null, 0));

        // Multi-select: only the ones missing from the list qualify.
        var partial = SendBackToMultiplexer.Qualifying([a, b], [a.InputPath]);
        Assert.Single(partial);
        Assert.Equal(b.InputPath, partial[0].InputPath);
        Assert.Equal(SendBackPlacement.Add, SendBackToMultiplexer.Placement(partial, @"d:\show\s01\", 1));
    }

    [Fact]
    public void Replace_WhenMultiplexerHoldsAnotherSeason()
    {
        var a = Job(@"D:\Show\S01", "E01");
        var q = SendBackToMultiplexer.Qualifying([a], [@"D:\Show\S02\E01\E01.mkv"]);
        Assert.Equal(SendBackPlacement.Replace, SendBackToMultiplexer.Placement(q, @"D:\Show\S02", 1));
    }

    [Fact]
    public void JobsWithoutSnapshot_AndDuplicateSelections_DoNotQualifyTwice()
    {
        var legacy = Job(@"D:\Show\S01", "E01", snapshot: false);
        var a = Job(@"D:\Show\S01", "E02");
        var dup = Job(@"D:\Show\S01", "E02");
        var other = Job(@"D:\Show\S02", "E01");
        Assert.Empty(SendBackToMultiplexer.Qualifying([legacy], []));
        var q = SendBackToMultiplexer.Qualifying([a, dup, other], []);
        Assert.Equal(2, q.Count);
        Assert.Single(SendBackToMultiplexer.SameFolder(q));
    }

    [Fact]
    public void Snapshot_SurvivesQueuePersistenceRoundTrip()
    {
        var job = Job(@"D:\Show\S01", "E01");
        job.Status = JobStatus.Failed;
        job.ErrorCount = 1;
        job.Snapshot!.TrackOverrides = new Dictionary<int, bool> { [3] = true };
        job.Snapshot.KeepChaptersOverride = false;
        job.Snapshot.TrackNameOverrides = new Dictionary<int, string> { [1] = "Commentary" };
        job.Snapshot.Rules = MuxRuleConfig.CreateDefault();
        job.Snapshot.Rules.Naming.ShowName = "Show";
        var saved = JobQueueLogic.FilterForPersistence([job]);
        var json = System.Text.Json.JsonSerializer.Serialize(saved);
        var loaded = JobQueueLogic.NormalizeLoadedEntries(System.Text.Json.JsonSerializer.Deserialize<List<JobQueueEntry>>(json));
        var snap = Assert.Single(loaded).Snapshot;
        Assert.NotNull(snap);
        Assert.Equal(job.InputPath, snap!.InputPath);
        Assert.True(snap.TrackOverrides![3]);
        Assert.False(snap.KeepChaptersOverride);
        Assert.Equal("Commentary", snap.TrackNameOverrides![1]);
        Assert.Equal("Show", snap.Rules!.Naming.ShowName);
    }

    [Fact]
    public void ClonedRules_AreIndependentOfTheLiveConfig()
    {
        var live = MuxRuleConfig.CreateDefault();
        live.Naming.ShowName = "Show";
        live.CustomRules.Add(new CustomTrackRule("Notes About Nothing"));
        var copy = live.Clone();
        live.Naming.ShowName = string.Empty;
        live.CustomRules.Clear();
        live.CustomRules.Add(new CustomTrackRule("Other"));
        live.IncludeChapters = false;
        Assert.Equal("Show", copy.Naming.ShowName);
        Assert.Single(copy.CustomRules);
        Assert.Equal("Notes About Nothing", copy.CustomRules[0].NamePattern);
        Assert.True(copy.IncludeChapters);
    }
}

