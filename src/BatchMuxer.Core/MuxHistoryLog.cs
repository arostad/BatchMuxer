using System.Globalization;
using System.Text;

namespace BatchMuxer.Core;

/// <summary>Formats job timestamps for the Job Queue columns, the Job Log dialog, and the mux history log.</summary>
public static class JobTimeFormat
{
    public const string TwelveHourPattern = "yyyy-MM-dd h:mm:ss tt";
    public const string TwentyFourHourPattern = "yyyy-MM-dd HH:mm:ss";

    public static string Format(DateTimeOffset value, bool use24Hour) =>
        value.ToLocalTime().ToString(use24Hour ? TwentyFourHourPattern : TwelveHourPattern, CultureInfo.InvariantCulture);
}

/// <summary>
/// Optional plain-text mux history across sessions. One line per finished job; jobs with warnings, errors,
/// or failures get their mkvmerge messages and failure reason indented underneath. Nothing is written while disabled.
/// </summary>
public static class MuxHistoryLog
{
    public const string FileName = "mux-history.txt";
    private const string Indent = "    ";

    public static string ResultWord(JobStatus status) => status switch
    {
        JobStatus.CompletedOk => "OK",
        JobStatus.CompletedWithWarnings => "warnings",
        JobStatus.Failed => "failed",
        JobStatus.Canceled => "canceled",
        _ => status.ToString(),
    };

    /// <summary>The app's own folder (installed or portable exe folder) plus Logs.</summary>
    public static string DefaultDirectory(string appDirectory) => Path.Combine(appDirectory, "Logs");

    public static string FallbackDirectory(string localAppData) => Path.Combine(localAppData, "BatchMuxer", "Logs");

    /// <summary>
    /// Picks the folder the history log goes in: the user's folder if set, otherwise Logs beside the app,
    /// otherwise %LOCALAPPDATA%\BatchMuxer\Logs when the app folder is not writable.
    /// </summary>
    public static string ResolveDirectory(string? configured, string appDirectory, string localAppData, Func<string, bool>? isWritable = null)
    {
        isWritable ??= IsWritableDirectory;
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return configured.Trim().Trim('"');
        }

        var preferred = DefaultDirectory(appDirectory);
        return isWritable(preferred) ? preferred : FallbackDirectory(localAppData);
    }

    public static bool IsWritableDirectory(string directory)
    {
        // Probing must not leave a new folder behind while history logging is off.
        var existed = Directory.Exists(directory);
        try
        {
            Directory.CreateDirectory(directory);
            var probe = Path.Combine(directory, ".batchmuxer-write-test-" + Guid.NewGuid().ToString("N"));
            using (File.Create(probe, 1, FileOptions.DeleteOnClose))
            {
            }

            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException or System.Security.SecurityException)
        {
            return false;
        }
        finally
        {
            try
            {
                if (!existed && Directory.Exists(directory) && !Directory.EnumerateFileSystemEntries(directory).Any())
                {
                    Directory.Delete(directory);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    /// <summary>Builds the text appended for one finished job, ending with a newline.</summary>
    public static string FormatEntry(JobQueueEntry entry, bool use24Hour)
    {
        var when = entry.DateEnded ?? entry.DateStarted ?? entry.DateAdded;
        var sb = new StringBuilder();
        sb.Append(JobTimeFormat.Format(when, use24Hour))
            .Append(" | ").Append(ResultWord(entry.Status))
            .Append(" | ").Append(entry.InputPath)
            .Append(" | ").Append(entry.OutputPath)
            .Append('\n');

        if (entry.Status is JobStatus.CompletedWithWarnings or JobStatus.Failed or JobStatus.Canceled)
        {
            foreach (var line in DetailLines(entry))
            {
                sb.Append(Indent).Append(line).Append('\n');
            }
        }

        return sb.ToString();
    }

    private static IEnumerable<string> DetailLines(JobQueueEntry entry)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var body = entry.LiveLog?.FormatBody() ?? entry.CliLog ?? string.Empty;
        foreach (var raw in body.Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith("Warning:", StringComparison.OrdinalIgnoreCase)
                || line.StartsWith("Error:", StringComparison.OrdinalIgnoreCase)
                || line.StartsWith("'Warning:", StringComparison.OrdinalIgnoreCase))
            {
                if (seen.Add(line))
                {
                    yield return line;
                }
            }
        }

        var reason = string.IsNullOrWhiteSpace(entry.IssueDetails) ? entry.IssueMessage : entry.IssueDetails;
        if (!string.IsNullOrWhiteSpace(reason))
        {
            foreach (var raw in reason.Replace("\r\n", "\n").Split('\n'))
            {
                var line = raw.Trim();
                if (line.Length > 0 && seen.Add(line))
                {
                    yield return line;
                }
            }
        }
        else if (entry.Status == JobStatus.Canceled && seen.Count == 0)
        {
            yield return "Canceled.";
        }
    }

    /// <summary>Appends one finished job when <paramref name="enabled"/> is true. Returns false when disabled or on I/O failure.</summary>
    public static bool TryAppend(bool enabled, string directory, JobQueueEntry entry, bool use24Hour)
    {
        if (!enabled || entry.Status is JobStatus.Pending or JobStatus.Running)
        {
            return false;
        }

        try
        {
            Directory.CreateDirectory(directory);
            File.AppendAllText(Path.Combine(directory, FileName), FormatEntry(entry, use24Hour), new UTF8Encoding(false));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return false;
        }
    }
}
