namespace BatchMuxer.Core;

public enum JobStatus
{
    Pending,
    Running,
    CompletedOk,
    CompletedWithWarnings,
    Failed,
    Canceled,
}

public enum SeasonJobEventKind
{
    Started,
    Progress,
    Completed,
}

/// <summary>Per-job lifecycle update emitted while a season batch runs.</summary>
public sealed record SeasonJobEvent(
    int ItemIndex,
    SeasonJobEventKind Kind,
    double Percent,
    JobStatus Status,
    string OutputPath,
    MuxIssue? Issue = null,
    MuxCliLog? CliLog = null);

/// <summary>One entry in the Job Queue table, and the JSON persistence record for warning/error entries.</summary>
public sealed class JobQueueEntry
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public JobStatus Status { get; set; } = JobStatus.Pending;
    public string Description { get; set; } = string.Empty;
    public string Type { get; set; } = "Multiplex job";
    public double Progress { get; set; }
    public DateTimeOffset DateAdded { get; set; }
    public DateTimeOffset? DateStarted { get; set; }
    public DateTimeOffset? DateEnded { get; set; }
    public string OutputPath { get; set; } = string.Empty;
    public string InputPath { get; set; } = string.Empty;
    public string EpisodeLabel { get; set; } = string.Empty;

    /// <summary>Enqueue-time snapshot used by "Send back to Multiplexer". Null for jobs saved by older versions.</summary>
    public QueuedJobSnapshot? Snapshot { get; set; }
    public int WarningCount { get; set; }
    public int ErrorCount { get; set; }
    public string? IssueMessage { get; set; }
    public string? IssueDetails { get; set; }
    public int? ExitCode { get; set; }

    /// <summary>Saved mkvmerge command and CLI output (progress lines removed, capped). Persisted with warning/error jobs.</summary>
    public string? CliLog { get; set; }

    /// <summary>Live capture for a job in this session; preferred over <see cref="CliLog"/> while present.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public MuxCliLog? LiveLog { get; set; }
}

/// <summary>Aggregated counts and progress percentages shown in the pinned bottom status bar.</summary>
public sealed record JobQueueSummary(
    int PendingCount,
    int RunningCount,
    int WarningCount,
    int ErrorCount,
    double ActiveJobsPercent,
    double TotalQueuePercent)
{
    public bool HasWarnings => WarningCount > 0;
    public bool HasErrors => ErrorCount > 0;
    public bool IsRunning => RunningCount > 0;
}

/// <summary>Pure queue state rules: formatting, persistence filtering, and status-bar progress math.</summary>
public static class JobQueueLogic
{
    public static string FormatDescription(string outputPath)
    {
        if (string.IsNullOrWhiteSpace(outputPath))
        {
            return "Multiplexing file";
        }

        var fileName = Path.GetFileName(outputPath);
        var directory = Path.GetDirectoryName(outputPath);
        if (string.IsNullOrEmpty(directory))
        {
            return $"Multiplexing to file \"{fileName}\"";
        }

        return $"Multiplexing to file \"{fileName}\" in directory \"{directory}\"";
    }

    public static string StatusResourceKey(JobStatus status) => status switch
    {
        JobStatus.CompletedOk => "QueueStatusOkBrush",
        JobStatus.CompletedWithWarnings => "QueueStatusWarningBrush",
        JobStatus.Failed => "QueueStatusErrorBrush",
        JobStatus.Canceled => "QueueStatusMutedBrush",
        _ => "QueueStatusPrimaryBrush",
    };

    public static string FormatStatus(JobStatus status) => status switch
    {
        JobStatus.Pending => "Pending",
        JobStatus.Running => "Running",
        JobStatus.CompletedOk => "Completed OK",
        JobStatus.CompletedWithWarnings => "Completed with warnings",
        JobStatus.Failed => "Failed",
        JobStatus.Canceled => "Canceled",
        _ => status.ToString(),
    };

    public static bool HasWarning(JobQueueEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return entry.Status == JobStatus.CompletedWithWarnings || entry.WarningCount > 0;
    }

    public static bool HasError(JobQueueEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return entry.Status == JobStatus.Failed || entry.ErrorCount > 0;
    }

    public static bool IsCompletedOk(JobQueueEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return entry.Status == JobStatus.CompletedOk && !HasWarning(entry) && !HasError(entry);
    }

    /// <summary>
    /// Successful (Completed OK) and canceled/unfinished jobs clear on app close.
    /// Only jobs with warnings or errors persist across restarts until manually cleared.
    /// </summary>
    public static bool ShouldPersistOnClose(JobQueueEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return HasWarning(entry) || HasError(entry);
    }

    /// <summary>Returns only the warning/error entries that should be saved to job-queue.json.</summary>
    public static List<JobQueueEntry> FilterForPersistence(IEnumerable<JobQueueEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        return entries
            .Where(e => e is not null && ShouldPersistOnClose(e))
            .Select(CloneNormalized)
            .ToList();
    }

    /// <summary>Sanitizes entries loaded from disk, dropping any non-warning/non-error entries.</summary>
    public static List<JobQueueEntry> NormalizeLoadedEntries(IEnumerable<JobQueueEntry>? entries)
    {
        if (entries is null)
        {
            return [];
        }

        return entries
            .Where(e => e is not null && ShouldPersistOnClose(e))
            .Select(CloneNormalized)
            .ToList();
    }

    public static bool CanClearEntry(JobQueueEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return entry.Status is not (JobStatus.Pending or JobStatus.Running);
    }

    public static (List<T> Removed, int Retained) RemoveSelectedJobs<T>(
        ICollection<T> queue, IEnumerable<T> selected, Func<T, JobQueueEntry> getEntry)
    {
        var removed = new List<T>();
        var retained = 0;
        foreach (var item in selected.Distinct().ToList())
        {
            if (!queue.Contains(item))
            {
                continue;
            }

            if (!CanClearEntry(getEntry(item)))
            {
                retained++;
                continue;
            }

            if (queue.Remove(item))
            {
                removed.Add(item);
            }
        }

        return (removed, retained);
    }

    public static bool IsCompletedOkOrCanceled(JobQueueEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return entry.Status is JobStatus.CompletedOk or JobStatus.Canceled && !ShouldPersistOnClose(entry);
    }

    /// <summary>
    /// Computes status bar counts and the two progress bars:
    /// - <see cref="JobQueueSummary.ActiveJobsPercent"/>: average progress of currently Running jobs (0 when idle).
    /// - <see cref="JobQueueSummary.TotalQueuePercent"/>: overall progress of the active batch (or queue when running/pending; 0 when idle with no active batch).
    /// </summary>
    public static JobQueueSummary ComputeSummary(
        IEnumerable<JobQueueEntry> entries,
        IReadOnlySet<string>? activeBatchIds = null)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var list = entries as IReadOnlyList<JobQueueEntry> ?? entries.ToList();

        var pending = 0;
        var running = 0;
        var warnings = 0;
        var errors = 0;
        double runningSum = 0;

        foreach (var e in list)
        {
            switch (e.Status)
            {
                case JobStatus.Pending:
                    pending++;
                    break;
                case JobStatus.Running:
                    running++;
                    runningSum += Math.Clamp(e.Progress, 0, 100);
                    break;
            }

            if (HasWarning(e))
            {
                warnings++;
            }

            if (HasError(e))
            {
                errors++;
            }
        }

        var activeAvg = running > 0 ? Math.Clamp(runningSum / running, 0, 100) : 0;

        double totalPercent = 0;
        if (activeBatchIds is { Count: > 0 })
        {
            var batchEntries = list.Where(e => activeBatchIds.Contains(e.Id)).ToList();
            if (batchEntries.Count > 0)
            {
                totalPercent = AverageQueueContribution(batchEntries);
            }
        }
        else if (pending > 0 || running > 0)
        {
            totalPercent = AverageQueueContribution(list);
        }

        return new JobQueueSummary(pending, running, warnings, errors, activeAvg, totalPercent);
    }

    private static double AverageQueueContribution(IReadOnlyList<JobQueueEntry> entries)
    {
        if (entries.Count == 0)
        {
            return 0;
        }

        double sum = 0;
        foreach (var e in entries)
        {
            sum += e.Status switch
            {
                JobStatus.Pending => 0,
                JobStatus.Running => Math.Clamp(e.Progress, 0, 100),
                // A canceled job did not finish, so it contributes nothing (a canceled batch is not 100%).
                JobStatus.Canceled => 0,
                _ => 100,
            };
        }

        return Math.Clamp(sum / entries.Count, 0, 100);
    }

    private static JobQueueEntry CloneNormalized(JobQueueEntry e) => new()
    {
        Id = string.IsNullOrWhiteSpace(e.Id) ? Guid.NewGuid().ToString("N") : e.Id,
        Status = e.Status,
        Description = string.IsNullOrWhiteSpace(e.Description) ? FormatDescription(e.OutputPath) : e.Description,
        Type = string.IsNullOrWhiteSpace(e.Type) ? "Multiplex job" : e.Type,
        Progress = Math.Clamp(e.Progress, 0, 100),
        DateAdded = e.DateAdded,
        DateStarted = e.DateStarted,
        DateEnded = e.DateEnded,
        OutputPath = e.OutputPath ?? string.Empty,
        InputPath = e.InputPath ?? string.Empty,
        EpisodeLabel = e.EpisodeLabel ?? string.Empty,
        Snapshot = e.Snapshot,
        WarningCount = Math.Max(0, e.WarningCount > 0 ? e.WarningCount : e.Status == JobStatus.CompletedWithWarnings ? 1 : 0),
        ErrorCount = Math.Max(0, e.ErrorCount > 0 ? e.ErrorCount : e.Status == JobStatus.Failed ? 1 : 0),
        IssueMessage = e.IssueMessage,
        IssueDetails = e.IssueDetails,
        ExitCode = e.ExitCode,
        CliLog = MuxCliLog.Cap(e.LiveLog is { } live ? live.FormatBody() : e.CliLog),
    };

    /// <summary>Full text shown by the Job Queue "View Log" popup (and copied by Copy Log) for one job.</summary>
    public static string FormatJobLog(JobQueueEntry entry, bool use24Hour = false)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var sb = new System.Text.StringBuilder();
        sb.Append("Status: ").Append(FormatStatus(entry.Status)).Append('\n');
        if (!string.IsNullOrWhiteSpace(entry.EpisodeLabel))
        {
            sb.Append("Episode: ").Append(entry.EpisodeLabel).Append('\n');
        }

        if (!string.IsNullOrWhiteSpace(entry.InputPath))
        {
            sb.Append("Input: ").Append(entry.InputPath).Append('\n');
        }

        if (!string.IsNullOrWhiteSpace(entry.OutputPath))
        {
            sb.Append("Output: ").Append(entry.OutputPath).Append('\n');
        }

        var exitCode = entry.LiveLog?.ExitCode ?? entry.ExitCode;
        if (exitCode is int code)
        {
            sb.Append("Exit code: ").Append(code.ToString(System.Globalization.CultureInfo.InvariantCulture)).Append('\n');
        }

        if (entry.LiveLog?.Duration is { } duration)
        {
            sb.Append("Duration: ").Append(MuxCliLog.FormatDuration(duration)).Append('\n');
        }

        if (entry.DateAdded != default)
        {
            sb.Append("Date added: ").Append(JobTimeFormat.Format(entry.DateAdded, use24Hour)).Append('\n');
        }

        if (entry.DateStarted is { } started)
        {
            sb.Append("Date started: ").Append(JobTimeFormat.Format(started, use24Hour)).Append('\n');
        }

        if (entry.DateEnded is { } ended && entry.Status is not (JobStatus.Pending or JobStatus.Running))
        {
            sb.Append("Date completed: ").Append(JobTimeFormat.Format(ended, use24Hour)).Append('\n');
        }
        sb.Append('\n');
        var body = entry.LiveLog?.FormatBody() ?? entry.CliLog;
        if (!string.IsNullOrWhiteSpace(body))
        {
            sb.Append(body.TrimEnd()).Append('\n');
        }
        else if (entry.Status == JobStatus.Pending)
        {
            sb.Append("Waiting to start…\n");
        }
        else if (entry.Status == JobStatus.Running)
        {
            sb.Append("Running; no CLI output captured yet.\n");
        }
        else
        {
            var details = string.IsNullOrWhiteSpace(entry.IssueDetails) ? entry.IssueMessage : entry.IssueDetails;
            sb.Append(string.IsNullOrWhiteSpace(details)
                ? entry.Status == JobStatus.Canceled ? "Canceled before this job started; mkvmerge was not run.\n" : "No CLI output was captured for this job.\n"
                : details.TrimEnd() + "\n");
        }

        return sb.ToString();
    }
}
