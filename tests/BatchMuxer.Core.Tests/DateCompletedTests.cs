using System.Text.Json;
using BatchMuxer.Core;
using Xunit;

namespace BatchMuxer.Core.Tests;

public class DateCompletedTests
{
    [Fact]
    public void DateEnded_SurvivesPersistenceRoundTripForWarningAndErrorJobs()
    {
        var ended = new DateTimeOffset(2026, 12, 28, 14, 5, 6, TimeSpan.FromHours(-6));
        var warn = new JobQueueEntry { Id = "w", Status = JobStatus.CompletedWithWarnings, WarningCount = 1, DateEnded = ended };
        var err = new JobQueueEntry { Id = "e", Status = JobStatus.Failed, ErrorCount = 1, DateEnded = ended.AddMinutes(1) };
        var ok = new JobQueueEntry { Id = "ok", Status = JobStatus.CompletedOk, DateEnded = ended };

        var json = JsonSerializer.Serialize(JobQueueLogic.FilterForPersistence([warn, err, ok]));
        var loaded = JobQueueLogic.NormalizeLoadedEntries(JsonSerializer.Deserialize<List<JobQueueEntry>>(json));

        Assert.Equal(2, loaded.Count);
        Assert.Equal(ended, loaded[0].DateEnded);
        Assert.Equal(ended.AddMinutes(1), loaded[1].DateEnded);
    }

    [Fact]
    public void UnfinishedJobs_HaveNoCompletionTime()
    {
        var pending = new JobQueueEntry { Status = JobStatus.Pending };
        var running = new JobQueueEntry { Status = JobStatus.Running, DateStarted = DateTimeOffset.Now };
        Assert.Null(pending.DateEnded);
        Assert.Null(running.DateEnded);
    }
}