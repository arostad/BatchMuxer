using BatchMuxer.Core;
using Xunit;

namespace BatchMuxer.Core.Tests;

public class JobQueueSuccessIconTests
{
    [Theory]
    [InlineData(JobStatus.CompletedOk, 0, 0, true)]
    [InlineData(JobStatus.CompletedWithWarnings, 1, 0, false)]
    [InlineData(JobStatus.Failed, 0, 1, false)]
    [InlineData(JobStatus.Canceled, 0, 0, false)]
    [InlineData(JobStatus.Pending, 0, 0, false)]
    [InlineData(JobStatus.Running, 0, 0, false)]
    [InlineData(JobStatus.CompletedOk, 1, 0, false)]
    [InlineData(JobStatus.CompletedOk, 0, 1, false)]
    public void SuccessIcon_OnlyForCompletedOkWithoutIssues(JobStatus status, int warnings, int errors, bool expected)
    {
        var entry = new JobQueueEntry { Status = status, WarningCount = warnings, ErrorCount = errors };
        Assert.Equal(expected, JobQueueLogic.IsCompletedOk(entry));
    }
}