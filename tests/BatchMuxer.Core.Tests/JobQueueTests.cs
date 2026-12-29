using BatchMuxer.Core;
using Xunit;

namespace BatchMuxer.Core.Tests;

public class JobQueueTests
{
    [Fact]
    public void FormatDescription_IncludesFileNameAndDirectory()
    {
        var desc = JobQueueLogic.FormatDescription(@"Y:\S03\MUXED\Seinfeld (1989)\Season 03\Seinfeld (1989) S03E01.mkv");
        Assert.Equal(
            @"Multiplexing to file ""Seinfeld (1989) S03E01.mkv"" in directory ""Y:\S03\MUXED\Seinfeld (1989)\Season 03""",
            desc);
    }

    [Fact]
    public void FormatDescription_HandlesFileNameOnlyAndEmpty()
    {
        Assert.Equal(@"Multiplexing to file ""ep1.mkv""", JobQueueLogic.FormatDescription("ep1.mkv"));
        Assert.Equal("Multiplexing file", JobQueueLogic.FormatDescription(""));
    }

    [Theory]
    [InlineData(JobStatus.Pending, "Pending")]
    [InlineData(JobStatus.Running, "Running")]
    [InlineData(JobStatus.CompletedOk, "Completed OK")]
    [InlineData(JobStatus.CompletedWithWarnings, "Completed with warnings")]
    [InlineData(JobStatus.Failed, "Failed")]
    [InlineData(JobStatus.Canceled, "Canceled")]
    public void FormatStatus_MatchesExpectedLabels(JobStatus status, string expected)
    {
        Assert.Equal(expected, JobQueueLogic.FormatStatus(status));
    }

    [Fact]
    public void FilterForPersistence_DropsCompletedOkAndCanceled_KeepsWarningsAndErrors()
    {
        var entries = new[]
        {
            new JobQueueEntry { Id = "ok", Status = JobStatus.CompletedOk, Progress = 100, OutputPath = @"C:\out\ep1.mkv" },
            new JobQueueEntry { Id = "warn", Status = JobStatus.CompletedWithWarnings, Progress = 100, WarningCount = 1, OutputPath = @"C:\out\ep2.mkv", IssueMessage = "Subtitle overlap" },
            new JobQueueEntry { Id = "err", Status = JobStatus.Failed, Progress = 100, ErrorCount = 1, OutputPath = @"C:\out\ep3.mkv", IssueMessage = "mkvmerge exited with code 2" },
            new JobQueueEntry { Id = "cancel", Status = JobStatus.Canceled, Progress = 42, OutputPath = @"C:\out\ep4.mkv" },
            new JobQueueEntry { Id = "pending", Status = JobStatus.Pending, Progress = 0, OutputPath = @"C:\out\ep5.mkv" },
            new JobQueueEntry { Id = "running", Status = JobStatus.Running, Progress = 50, OutputPath = @"C:\out\ep6.mkv" },
        };

        var persisted = JobQueueLogic.FilterForPersistence(entries);

        Assert.Equal(2, persisted.Count);
        Assert.Equal("warn", persisted[0].Id);
        Assert.Equal("err", persisted[1].Id);
        Assert.Equal(1, persisted[0].WarningCount);
        Assert.Equal(1, persisted[1].ErrorCount);
    }

    [Fact]
    public void NormalizeLoadedEntries_DropsStaleCompletedOkAndClampsProgress()
    {
        var loaded = new[]
        {
            new JobQueueEntry { Id = "ok", Status = JobStatus.CompletedOk, Progress = 100 },
            new JobQueueEntry { Id = "warn", Status = JobStatus.CompletedWithWarnings, Progress = 150, OutputPath = @"C:\out\ep2.mkv" },
            new JobQueueEntry { Id = "err", Status = JobStatus.Failed, Progress = -10, OutputPath = @"C:\out\ep3.mkv" },
        };

        var normalized = JobQueueLogic.NormalizeLoadedEntries(loaded);

        Assert.Equal(2, normalized.Count);
        Assert.Equal(100, normalized[0].Progress);
        Assert.Equal(1, normalized[0].WarningCount);
        Assert.Contains("ep2.mkv", normalized[0].Description);
        Assert.Equal(0, normalized[1].Progress);
        Assert.Equal(1, normalized[1].ErrorCount);
    }

    [Fact]
    public void ComputeSummary_CalculatesActiveAverageAndTotalQueuePercent()
    {
        var entries = new[]
        {
            new JobQueueEntry { Id = "1", Status = JobStatus.CompletedOk, Progress = 100 },
            new JobQueueEntry { Id = "2", Status = JobStatus.Running, Progress = 88 },
            new JobQueueEntry { Id = "3", Status = JobStatus.Running, Progress = 84 },
            new JobQueueEntry { Id = "4", Status = JobStatus.Pending, Progress = 0 },
            new JobQueueEntry { Id = "old-warn", Status = JobStatus.CompletedWithWarnings, Progress = 100, WarningCount = 1 },
            new JobQueueEntry { Id = "old-err", Status = JobStatus.Failed, Progress = 100, ErrorCount = 1 },
        };
        var batch = new HashSet<string> { "1", "2", "3", "4" };

        var summary = JobQueueLogic.ComputeSummary(entries, batch);

        Assert.Equal(1, summary.PendingCount);
        Assert.Equal(2, summary.RunningCount);
        Assert.Equal(1, summary.WarningCount);
        Assert.Equal(1, summary.ErrorCount);
        Assert.True(summary.HasWarnings);
        Assert.True(summary.HasErrors);
        Assert.True(summary.IsRunning);
        Assert.Equal(86.0, summary.ActiveJobsPercent, 4);
        Assert.Equal((100.0 + 88.0 + 84.0 + 0.0) / 4.0, summary.TotalQueuePercent, 4);
    }

    [Fact]
    public void ComputeSummary_PersistedWarningsAndErrors_IdleAtStartup_ShowsZeroProgressAndBlinkingFlags()
    {
        var persisted = new[]
        {
            new JobQueueEntry { Id = "w1", Status = JobStatus.CompletedWithWarnings, Progress = 100, WarningCount = 1 },
            new JobQueueEntry { Id = "e1", Status = JobStatus.Failed, Progress = 100, ErrorCount = 1 },
        };

        var summary = JobQueueLogic.ComputeSummary(persisted);

        Assert.Equal(0, summary.PendingCount);
        Assert.Equal(0, summary.RunningCount);
        Assert.Equal(1, summary.WarningCount);
        Assert.Equal(1, summary.ErrorCount);
        Assert.True(summary.HasWarnings);
        Assert.True(summary.HasErrors);
        Assert.False(summary.IsRunning);
        Assert.Equal(0, summary.ActiveJobsPercent);
        Assert.Equal(0, summary.TotalQueuePercent);
    }

    [Fact]
    public void RemoveSelectedJobs_RemovesSelectedFinishedJobsAndKeepsActiveJobs()
    {
        var warning = new JobQueueEntry { Status = JobStatus.CompletedWithWarnings };
        var failed = new JobQueueEntry { Status = JobStatus.Failed };
        var running = new JobQueueEntry { Status = JobStatus.Running };
        var pending = new JobQueueEntry { Status = JobStatus.Pending };
        var unselected = new JobQueueEntry { Status = JobStatus.Failed };
        var queue = new System.Collections.ObjectModel.ObservableCollection<JobQueueEntry> { warning, failed, running, pending, unselected };

        var result = JobQueueLogic.RemoveSelectedJobs(queue, new[] { warning, failed, running, pending, warning }, e => e);

        Assert.Equal(new[] { warning, failed }, result.Removed);
        Assert.Equal(2, result.Retained);
        Assert.Equal(new[] { running, pending, unselected }, queue);
    }

    [Fact]
    public void RemoveSelectedJobs_OnlyActiveJobsLeavesQueueUnchanged()
    {
        var running = new JobQueueEntry { Status = JobStatus.Running };
        var queue = new List<JobQueueEntry> { running };
        var missing = new JobQueueEntry { Status = JobStatus.Failed };

        var result = JobQueueLogic.RemoveSelectedJobs(queue, new[] { running, missing }, e => e);

        Assert.Empty(result.Removed);
        Assert.Equal(1, result.Retained);
        Assert.Same(running, Assert.Single(queue));
    }

    [Fact]
    public void CanClearEntry_PreventsClearingActiveJobs()
    {
        Assert.False(JobQueueLogic.CanClearEntry(new JobQueueEntry { Status = JobStatus.Pending }));
        Assert.False(JobQueueLogic.CanClearEntry(new JobQueueEntry { Status = JobStatus.Running }));
        Assert.True(JobQueueLogic.CanClearEntry(new JobQueueEntry { Status = JobStatus.CompletedOk }));
        Assert.True(JobQueueLogic.CanClearEntry(new JobQueueEntry { Status = JobStatus.CompletedWithWarnings }));
        Assert.True(JobQueueLogic.CanClearEntry(new JobQueueEntry { Status = JobStatus.Failed }));
        Assert.True(JobQueueLogic.CanClearEntry(new JobQueueEntry { Status = JobStatus.Canceled }));
    }

    [Fact]
    public void AppSettings_DefaultsMaxConcurrentJobsToThree()
    {
        Assert.Equal(3, new AppSettings().MaxConcurrentJobs);
        var loaded = System.Text.Json.JsonSerializer.Deserialize<AppSettings>("{}")!;
        loaded.NormalizeAfterLoad();
        Assert.Equal(3, loaded.MaxConcurrentJobs);
    }

    [Theory]
    [InlineData(-5, 1)]
    [InlineData(0, 1)]
    [InlineData(1, 1)]
    [InlineData(3, 3)]
    [InlineData(4, 4)]
    [InlineData(99, 4)]
    public void AppSettings_ClampsMaxConcurrentJobs(int raw, int expected)
    {
        Assert.Equal(expected, AppSettings.ClampConcurrentJobs(raw));

        var settings = new AppSettings { MaxConcurrentJobs = raw };
        settings.NormalizeAfterLoad();
        Assert.Equal(expected, settings.MaxConcurrentJobs);

        settings.MaxConcurrentJobs = raw;
        settings.PrepareForSave();
        Assert.Equal(expected, settings.MaxConcurrentJobs);
    }

}

