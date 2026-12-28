using BatchMuxer.Core;
using Xunit;

namespace BatchMuxer.Core.Tests;

public class CliLogTests
{
    [Fact]
    public void AddLine_DropsProgressSpam_KeepsTrackAndSummaryLines()
    {
        var log = new MuxCliLog();
        log.SetCommand(@"C:\Program Files\MKVToolNix\mkvmerge.exe", ["--output", @"D:\MUXED\Show (2016)\Show (2016) S01E01.mkv", @"D:\Show\ep1.mkv"]);
        log.AddLine("mkvmerge v89.0 ('And the Melody Still Lingers On') 64-bit");
        log.AddLine("'D:\\Show\\ep1.mkv': Using the demultiplexer for the format 'Matroska'.");
        for (var pct = 0; pct <= 100; pct++)
        {
            log.AddLine($"Progress: {pct}%");
            log.AddLine($"#GUI#progress {pct}%");
        }

        log.AddLine("Progress: 42%\r");
        log.AddText("The file 'out.mkv' has been opened for writing.\r\nProgress: 50%\rMuxing took 3 seconds.\r\n");
        log.Finish(0, TimeSpan.FromSeconds(3.2));

        var body = log.FormatBody();
        Assert.DoesNotContain("Progress:", body);
        Assert.DoesNotContain("#GUI#progress", body);
        Assert.Contains("Command:\n\"C:\\Program Files\\MKVToolNix\\mkvmerge.exe\" --output \"D:\\MUXED\\Show (2016)\\Show (2016) S01E01.mkv\" D:\\Show\\ep1.mkv", body);
        Assert.Contains("Using the demultiplexer", body);
        Assert.Contains("Muxing took 3 seconds.", body);
        Assert.Contains("Exit code: 0", body);
        Assert.Contains("Duration: 3.2 s", body);
    }

    [Fact]
    public void WarningsAndErrors_AreKept()
    {
        var log = new MuxCliLog();
        log.AddLine("Warning: 'x.mkv' track 2: The codec ID 'A_MS/ACM' is unknown.");
        log.AddLine("Error: The file 'y.mkv' could not be opened for reading: open file error.");
        log.Finish(2, TimeSpan.FromMilliseconds(400));

        var body = log.FormatBody();
        Assert.Contains("Warning: 'x.mkv' track 2", body);
        Assert.Contains("Error: The file 'y.mkv' could not be opened", body);
        Assert.Contains("Exit code: 2", body);
        Assert.Equal(2, log.ExitCode);
    }

    [Fact]
    public void Output_IsCappedAt256KB()
    {
        var log = new MuxCliLog();
        var line = new string('x', 1023);
        for (var i = 0; i < 400; i++)
        {
            log.AddLine(line);
        }

        log.Finish(1, null);
        var body = log.FormatBody();
        Assert.Contains("log truncated", body);
        Assert.True(body.Length < MuxCliLog.MaxOutputChars + 512, $"body length {body.Length}");

        var huge = new string('y', MuxCliLog.MaxOutputChars * 2);
        var capped = MuxCliLog.Cap(huge)!;
        Assert.True(capped.Length < MuxCliLog.MaxOutputChars + 64);
        Assert.Contains("log truncated", capped);
        Assert.Equal("short", MuxCliLog.Cap("short"));
    }

    [Fact]
    public void QuoteArgument_FollowsWindowsRules()
    {
        Assert.Equal("--output", MuxCliLog.QuoteArgument("--output"));
        Assert.Equal("\"C:\\My Files\\a.mkv\"", MuxCliLog.QuoteArgument(@"C:\My Files\a.mkv"));
        Assert.Equal("\"\"", MuxCliLog.QuoteArgument(string.Empty));
        Assert.Equal("\"say \\\"hi\\\"\"", MuxCliLog.QuoteArgument("say \"hi\""));
        Assert.Equal("\"C:\\dir with space\\\\\"", MuxCliLog.QuoteArgument(@"C:\dir with space\"));
    }

    [Fact]
    public void FormatJobLog_PendingRunningAndPersisted()
    {
        var pending = new JobQueueEntry { Status = JobStatus.Pending, OutputPath = @"D:\MUXED\a.mkv" };
        var pendingText = JobQueueLogic.FormatJobLog(pending);
        Assert.StartsWith("Status: Pending", pendingText);
        Assert.Contains(@"Output: D:\MUXED\a.mkv", pendingText);
        Assert.Contains("Waiting to start", pendingText);

        var live = new MuxCliLog();
        live.SetCommand("mkvmerge.exe", ["-o", "out.mkv", "in.mkv"]);
        live.AddLine("mkvmerge v89.0");
        var running = new JobQueueEntry { Status = JobStatus.Running, EpisodeLabel = "S01E02", LiveLog = live };
        var runningText = JobQueueLogic.FormatJobLog(running);
        Assert.Contains("Status: Running", runningText);
        Assert.Contains("Episode: S01E02", runningText);
        Assert.Contains("Command:\nmkvmerge.exe -o out.mkv in.mkv", runningText);
        Assert.Contains("mkvmerge v89.0", runningText);

        live.AddLine("Muxing took 1 second.");
        live.Finish(1, TimeSpan.FromSeconds(1.1));
        running.Status = JobStatus.CompletedWithWarnings;
        running.WarningCount = 1;
        var persisted = Assert.Single(JobQueueLogic.FilterForPersistence([running]));
        Assert.Null(persisted.LiveLog);
        Assert.NotNull(persisted.CliLog);
        Assert.Contains("Muxing took 1 second.", persisted.CliLog);
        Assert.Contains("Exit code: 1", persisted.CliLog);

        var reloaded = Assert.Single(JobQueueLogic.NormalizeLoadedEntries([persisted]));
        var reloadedText = JobQueueLogic.FormatJobLog(reloaded);
        Assert.Contains("Status: Completed with warnings", reloadedText);
        Assert.Contains("Muxing took 1 second.", reloadedText);
    }

    [Fact]
    public void FormatJobLog_OldJobWithoutLog_FallsBackToIssueDetails()
    {
        var old = new JobQueueEntry { Status = JobStatus.Failed, IssueMessage = "mkvmerge failed", IssueDetails = "Error: broken", ExitCode = 2 };
        var text = JobQueueLogic.FormatJobLog(old);
        Assert.Contains("Exit code: 2", text);
        Assert.Contains("Error: broken", text);

        var canceled = new JobQueueEntry { Status = JobStatus.Canceled };
        Assert.Contains("Canceled before this job started", JobQueueLogic.FormatJobLog(canceled));
    }
}
