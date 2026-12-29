using BatchMuxer.Core;
using Xunit;

namespace BatchMuxer.Core.Tests;

public class MuxHistoryAndTimeFormatTests
{
    // Displayed timestamps use the local time zone, so define the fixture as a local wall-clock time.
    private static readonly DateTimeOffset When = LocalTime(2026, 12, 28, 19, 6, 6);

    private static DateTimeOffset LocalTime(int year, int month, int day, int hour, int minute, int second)
    {
        var local = new DateTime(year, month, day, hour, minute, second, DateTimeKind.Unspecified);
        return new DateTimeOffset(local, TimeZoneInfo.Local.GetUtcOffset(local));
    }

    [Fact]
    public void TimeFormat_DefaultsTo12Hour_AndFormatsBothWays()
    {
        var settings = new AppSettings();
        Assert.False(settings.Use24HourTime);
        Assert.False(settings.MuxHistoryLogEnabled);

        var twelve = JobTimeFormat.Format(When, use24Hour: false);
        var twentyFour = JobTimeFormat.Format(When, use24Hour: true);
        Assert.EndsWith("7:06:06 PM", twelve);
        Assert.Contains("19:06:06", twentyFour);
        Assert.DoesNotContain("PM", twentyFour);
        Assert.StartsWith("2026-12-28", twelve);
    }

    [Fact]
    public void JobLog_IncludesTimestampsInChosenFormat()
    {
        var entry = new JobQueueEntry
        {
            Status = JobStatus.CompletedOk,
            DateAdded = When,
            DateStarted = When,
            DateEnded = When.AddMinutes(2),
            OutputPath = @"F:\out.mkv",
        };

        var twelve = JobQueueLogic.FormatJobLog(entry, use24Hour: false);
        var twentyFour = JobQueueLogic.FormatJobLog(entry, use24Hour: true);
        Assert.Contains("Date added: " + JobTimeFormat.Format(When, false), twelve);
        Assert.Contains("Date completed: " + JobTimeFormat.Format(When.AddMinutes(2), false), twelve);
        Assert.Contains("7:06:06 PM", twelve);
        Assert.Contains("Date added: " + JobTimeFormat.Format(When, true), twentyFour);
        Assert.DoesNotContain("PM", twentyFour);
    }

    [Fact]
    public void HistoryLog_DefaultOff_WritesNothing()
    {
        var dir = Path.Combine(Path.GetTempPath(), "BatchMuxerHistoryTests", Guid.NewGuid().ToString("N"));
        try
        {
            var entry = new JobQueueEntry { Status = JobStatus.CompletedOk, DateEnded = When, InputPath = "in.mkv", OutputPath = "out.mkv" };
            Assert.False(MuxHistoryLog.TryAppend(false, dir, entry, false));
            Assert.False(Directory.Exists(dir));
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, true);
            }
        }
    }

    [Fact]
    public void HistoryLog_AppendsOneLineForOk_AndIndentedDetailsForWarnings()
    {
        var dir = Path.Combine(Path.GetTempPath(), "BatchMuxerHistoryTests", Guid.NewGuid().ToString("N"));
        try
        {
            var ok = new JobQueueEntry
            {
                Status = JobStatus.CompletedOk,
                DateEnded = When,
                InputPath = @"C:\in\e01.mkv",
                OutputPath = @"F:\out\e01.mkv",
                IssueMessage = "should not appear",
            };
            Assert.True(MuxHistoryLog.TryAppend(true, dir, ok, false));

            var warn = new JobQueueEntry
            {
                Status = JobStatus.CompletedWithWarnings,
                DateEnded = When,
                InputPath = @"C:\in\e02.mkv",
                OutputPath = @"F:\out\e02.mkv",
                CliLog = "Command:\nmkvmerge\n\nOutput:\nWarning: cue duration missing\nProgress stuff\n",
            };
            Assert.True(MuxHistoryLog.TryAppend(true, dir, warn, true));

            var failed = new JobQueueEntry
            {
                Status = JobStatus.Failed,
                DateEnded = When,
                InputPath = @"C:\in\e03.mkv",
                OutputPath = @"F:\out\e03.mkv",
                IssueMessage = "mkvmerge exited with code 2: disk full",
                CliLog = "Error: Could not write output file\n",
            };
            Assert.True(MuxHistoryLog.TryAppend(true, dir, failed, false));

            var lines = File.ReadAllLines(Path.Combine(dir, MuxHistoryLog.FileName));
            Assert.Equal(6, lines.Length);
            Assert.Contains(" | OK | C:\\in\\e01.mkv | F:\\out\\e01.mkv", lines[0]);
            Assert.Contains("7:06:06 PM", lines[0]);
            Assert.DoesNotContain("should not appear", string.Join("\n", lines));
            Assert.Contains(" | warnings | ", lines[1]);
            Assert.Contains("19:06:06", lines[1]);
            Assert.Equal("    Warning: cue duration missing", lines[2]);
            Assert.Contains(" | failed | ", lines[3]);
            Assert.Equal("    Error: Could not write output file", lines[4]);
            Assert.Equal("    mkvmerge exited with code 2: disk full", lines[5]);
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, true);
            }
        }
    }

    [Fact]
    public void HistoryFolder_UsesAppLogsWhenWritable_OtherwiseFallback()
    {
        var app = @"C:\Apps\BatchMuxer";
        var local = @"C:\Users\admin\AppData\Local";
        Assert.Equal(Path.Combine(app, "Logs"), MuxHistoryLog.ResolveDirectory(null, app, local, _ => true));
        Assert.Equal(Path.Combine(local, "BatchMuxer", "Logs"), MuxHistoryLog.ResolveDirectory(null, app, local, _ => false));
        Assert.Equal(@"D:\Logs", MuxHistoryLog.ResolveDirectory(@"D:\Logs", app, local, _ => false));
    }
}
