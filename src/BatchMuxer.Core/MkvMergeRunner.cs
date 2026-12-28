using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace BatchMuxer.Core;

public sealed class MkvMergeRunner
{
    private readonly string? _customPath;

    public MkvMergeRunner(string? customPath = null)
    {
        _customPath = customPath;
    }

    /// <summary>Manual override (if it exists), then auto-detection. Null if not found.</summary>
    public string? Locate() => MkvMergeLocator.Resolve(_customPath).Path;

    /// <summary>Full resolution result, including a missing manual override.</summary>
    public MkvMergeLocation LocateDetailed() => MkvMergeLocator.Resolve(_customPath);

    public async Task<MkvIdentification> ProbeAsync(string file, CancellationToken cancellationToken = default)
        => (await ProbeDetailedAsync(file, file, cancellationToken).ConfigureAwait(false)).Identification
           ?? throw new InvalidOperationException("mkvmerge -J failed.");

    /// <summary>
    /// Probes one file and never throws for a bad file: a failed or unreadable probe comes back as an
    /// <see cref="MuxIssue"/> so a season scan can record it and continue with the other episodes.
    /// </summary>
    public async Task<ProbeOutcome> ProbeDetailedAsync(string file, string episodeLabel, CancellationToken cancellationToken = default)
    {
        var exe = Locate() ?? throw new FileNotFoundException("mkvmerge.exe was not found. Install MKVToolNix or set its path.");
        int exitCode;
        string stdout;
        string stderr;
        try
        {
            (exitCode, stdout, stderr) = await RunAsync(exe, ["-J", file], null, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception or UnauthorizedAccessException)
        {
            return new ProbeOutcome(null, null, ProbeFailure(file, episodeLabel, null, "Could not run mkvmerge -J: " + ex.Message, string.Empty));
        }

        return ClassifyProbe(file, episodeLabel, exitCode, stdout, stderr);
    }

    /// <summary>Turns an <c>mkvmerge -J</c> result into a probe outcome. Exit 0 = ok, 1 = warnings, 2 or other = failed.</summary>
    public static ProbeOutcome ClassifyProbe(string file, string episodeLabel, int exitCode, string stdout, string stderr)
    {
        MkvIdentification? id = null;
        string? parseError = null;
        try
        {
            id = MkvIdentification.Parse(stdout);
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidDataException)
        {
            parseError = ex.Message;
        }

        if (exitCode >= 2 || exitCode < 0 || id is null)
        {
            var reason = parseError is not null && exitCode < 2
                ? "mkvmerge -J output could not be read: " + parseError
                : $"mkvmerge could not read this file (exit code {exitCode}).";
            return new ProbeOutcome(null, exitCode, ProbeFailure(file, episodeLabel, exitCode, reason, JoinOutput(stdout, stderr, includeStdout: parseError is null)));
        }

        if (id.Container is { Recognized: false } or { Supported: false })
        {
            return new ProbeOutcome(null, exitCode, ProbeFailure(file, episodeLabel, exitCode, "mkvmerge does not recognize this file as a supported Matroska file.", JoinOutput(stdout, stderr, includeStdout: false)));
        }

        var warnings = id.Warnings.Concat(ExtractLines(stderr, "Warning:")).Where(w => !string.IsNullOrWhiteSpace(w)).Distinct().ToList();
        if (exitCode == 1 || warnings.Count > 0 || id.Errors.Count > 0)
        {
            var lines = warnings.Concat(id.Errors).ToList();
            var issue = new MuxIssue
            {
                Severity = MuxIssueSeverity.Warning,
                Stage = MuxIssueStage.Probe,
                FilePath = file,
                EpisodeLabel = episodeLabel,
                ExitCode = exitCode,
                Message = lines.Count > 0 ? lines[0] : $"mkvmerge -J reported warnings (exit code {exitCode}).",
                Details = lines.Count > 0 ? string.Join("\n", lines) : stderr.Trim(),
            };
            return new ProbeOutcome(id, exitCode, issue);
        }

        return new ProbeOutcome(id, exitCode, null);
    }

    private static MuxIssue ProbeFailure(string file, string episodeLabel, int? exitCode, string message, string details) => new()
    {
        Severity = MuxIssueSeverity.Error,
        Stage = MuxIssueStage.Probe,
        FilePath = file,
        EpisodeLabel = episodeLabel,
        ExitCode = exitCode,
        Message = message,
        Details = details,
    };

    /// <summary>Runs mkvmerge. Exit code 0 = ok, 1 = warnings, 2 = error.</summary>
    public async Task<int> RemuxAsync(IReadOnlyList<string> arguments, IProgress<int>? progress = null, CancellationToken cancellationToken = default)
    {
        var outcome = await RemuxDetailedAsync(arguments, string.Empty, string.Empty, progress, cancellationToken).ConfigureAwait(false);
        if (outcome.Issue is { Severity: MuxIssueSeverity.Error } error)
        {
            throw new InvalidOperationException($"mkvmerge failed ({error.ExitCode}): {error.Details}".Trim());
        }

        return outcome.ExitCode ?? 0;
    }

    /// <summary>Runs one mux and classifies the result: 0 clean, 1 completed with warnings, anything else failed.</summary>
    public Task<RemuxOutcome> RemuxDetailedAsync(IReadOnlyList<string> arguments, string file, string episodeLabel, IProgress<int>? progress = null, CancellationToken cancellationToken = default)
        => RemuxDetailedAsync(arguments, file, episodeLabel, progress, cancellationToken, cliLog: null);

    /// <summary>Runs one mux, optionally recording the command line, CLI output, exit code, and duration into <paramref name="cliLog"/>.</summary>
    public async Task<RemuxOutcome> RemuxDetailedAsync(IReadOnlyList<string> arguments, string file, string episodeLabel, IProgress<int>? progress, CancellationToken cancellationToken, MuxCliLog? cliLog)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        var stopwatch = Stopwatch.StartNew();
        string exe;
        try
        {
            exe = Locate() ?? throw new FileNotFoundException("mkvmerge.exe was not found. Install MKVToolNix or set its path.");
        }
        catch (FileNotFoundException ex)
        {
            cliLog?.AddNote("BatchMuxer: " + ex.Message);
            cliLog?.Finish(null, null);
            throw;
        }

        cliLog?.SetCommand(exe, arguments);
        int exitCode;
        string stdout;
        string stderr;
        try
        {
            (exitCode, stdout, stderr) = await RunAsync(exe, arguments, progress, cancellationToken, cliLog).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            cliLog?.AddNote("BatchMuxer: canceled; the partial output file was deleted.");
            cliLog?.Finish(null, stopwatch.Elapsed);
            return RemuxOutcome.CanceledResult;
        }
        catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception or UnauthorizedAccessException)
        {
            cliLog?.AddNote("BatchMuxer: could not run mkvmerge: " + ex.Message);
            cliLog?.Finish(null, stopwatch.Elapsed);
            return new RemuxOutcome(null, new MuxIssue
            {
                Severity = MuxIssueSeverity.Error,
                Stage = MuxIssueStage.Mux,
                FilePath = file,
                EpisodeLabel = episodeLabel,
                ExitCode = null,
                Message = "Could not run mkvmerge: " + ex.Message,
            });
        }

        if (cancellationToken.IsCancellationRequested)
        {
            DeletePartialOutput(OutputPathFromArguments(arguments));
            cliLog?.AddNote("BatchMuxer: canceled; the partial output file was deleted.");
            cliLog?.Finish(exitCode, stopwatch.Elapsed);
            return RemuxOutcome.CanceledResult;
        }

        cliLog?.Finish(exitCode, stopwatch.Elapsed);
        progress?.Report(100);
        return ClassifyRemux(file, episodeLabel, exitCode, stdout, stderr);
    }

    /// <summary>Turns an mkvmerge mux result into an outcome. Exit 0 = clean, 1 = warnings, 2 or other = failed.</summary>
    public static RemuxOutcome ClassifyRemux(string file, string episodeLabel, int exitCode, string stdout, string stderr)
    {
        if (exitCode == 0)
        {
            return new RemuxOutcome(0, null);
        }

        var failed = exitCode != 1;
        var severity = failed ? MuxIssueSeverity.Error : MuxIssueSeverity.Warning;
        var lines = ExtractLines(stdout + "\n" + stderr, failed ? "Error:" : "Warning:");
        if (lines.Count == 0)
        {
            lines = ExtractLines(stdout + "\n" + stderr, failed ? "Warning:" : "Error:");
        }

        var details = lines.Count > 0 ? string.Join("\n", lines) : JoinOutput(stdout, stderr, includeStdout: true);
        var message = lines.Count > 0
            ? lines[0]
            : failed ? $"mkvmerge failed (exit code {exitCode})." : $"mkvmerge finished with warnings (exit code {exitCode}).";

        return new RemuxOutcome(exitCode, new MuxIssue
        {
            Severity = severity,
            Stage = MuxIssueStage.Mux,
            FilePath = file,
            EpisodeLabel = episodeLabel,
            ExitCode = exitCode,
            Message = message,
            Details = details,
        });
    }

    /// <summary>Lines that start with the given prefix ("Warning:" or "Error:"), prefix removed, in order, without duplicates.</summary>
    public static List<string> ExtractLines(string text, string prefix)
    {
        var result = new List<string>();
        foreach (var raw in (text ?? string.Empty).Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                line = line[prefix.Length..].Trim();
            }
            else if (prefix == "Warning:" && line.StartsWith("#GUI#warning ", StringComparison.Ordinal))
            {
                line = line["#GUI#warning ".Length..].Trim();
            }
            else if (prefix == "Error:" && line.StartsWith("#GUI#error ", StringComparison.Ordinal))
            {
                line = line["#GUI#error ".Length..].Trim();
            }
            else
            {
                continue;
            }

            if (line.Length > 0 && !result.Contains(line))
            {
                result.Add(line);
            }
        }

        return result;
    }

    private static string JoinOutput(string stdout, string stderr, bool includeStdout)
    {
        var parts = new List<string>();
        if (includeStdout && !string.IsNullOrWhiteSpace(stdout) && !stdout.TrimStart().StartsWith('{'))
        {
            parts.Add(stdout.Trim());
        }

        if (!string.IsNullOrWhiteSpace(stderr))
        {
            parts.Add(stderr.Trim());
        }

        return string.Join("\n", parts);
    }

    private static Task<(int ExitCode, string Stdout, string Stderr)> RunAsync(string exe, IReadOnlyList<string> arguments, IProgress<int>? progress, CancellationToken cancellationToken)
        => RunAsync(exe, arguments, progress, cancellationToken, cliLog: null);

    private static async Task<(int ExitCode, string Stdout, string Stderr)> RunAsync(string exe, IReadOnlyList<string> arguments, IProgress<int>? progress, CancellationToken cancellationToken, MuxCliLog? cliLog)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
        };
        foreach (var a in arguments)
        {
            psi.ArgumentList.Add(a);
        }

        using var process = new Process { StartInfo = psi };
        process.Start();

        // Canceling kills mkvmerge (and anything it started), then removes the half-written output file.
        await using var killOnCancel = cancellationToken.Register(() => KillTree(process));

        var stderrTask = process.StandardError.ReadToEndAsync(CancellationToken.None);
        var stdout = new StringBuilder();
        try
        {
            // Plain mkvmerge rewrites "Progress: 42%" with carriage returns, so split on both '\r' and '\n'.
            await foreach (var line in ReadLinesAsync(process.StandardOutput, cancellationToken).ConfigureAwait(false))
            {
                if (MuxProgressMath.TryParseProgressLine(line, out var pct))
                {
                    progress?.Report(pct);
                    continue;
                }

                stdout.AppendLine(line);
                cliLog?.AddLine(line);
            }

            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            KillTree(process);
            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            cliLog?.AddText(await stderrTask.ConfigureAwait(false));
            DeletePartialOutput(OutputPathFromArguments(arguments));
            throw;
        }

        var stderr = await stderrTask.ConfigureAwait(false);
        cliLog?.AddText(stderr);
        return (process.ExitCode, stdout.ToString(), stderr);
    }

    /// <summary>Yields stdout lines terminated by '\n', '\r\n', or a bare '\r'.</summary>
    private static async IAsyncEnumerable<string> ReadLinesAsync(StreamReader reader, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var buffer = new char[1024];
        var line = new StringBuilder();
        while (true)
        {
            var read = await reader.ReadAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            for (var i = 0; i < read; i++)
            {
                var c = buffer[i];
                if (c is '\r' or '\n')
                {
                    if (line.Length > 0)
                    {
                        yield return line.ToString();
                        line.Clear();
                    }
                }
                else
                {
                    line.Append(c);
                }
            }
        }

        if (line.Length > 0)
        {
            yield return line.ToString();
        }
    }

    private static void KillTree(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            // Already exited.
        }
    }

    /// <summary>The --output / -o value in an mkvmerge argument list, or null.</summary>
    public static string? OutputPathFromArguments(IReadOnlyList<string> arguments)
    {
        for (var i = 0; i < arguments.Count - 1; i++)
        {
            if (arguments[i] is "--output" or "-o")
            {
                return arguments[i + 1];
            }
        }

        return null;
    }

    /// <summary>Deletes a canceled mux's partial output, retrying briefly while the killed process releases the file.</summary>
    public static bool DeletePartialOutput(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return true;
        }

        for (var attempt = 0; attempt < 20; attempt++)
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }

                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(100);
            }
        }

        return !File.Exists(path);
    }
}

/// <summary>Result of probing one file. <see cref="Identification"/> is null when the file could not be read.</summary>
public sealed record ProbeOutcome(MkvIdentification? Identification, int? ExitCode, MuxIssue? Issue);

/// <summary>Result of one mux. <see cref="Issue"/> is null only for a clean exit code 0.</summary>
public sealed record RemuxOutcome(int? ExitCode, MuxIssue? Issue)
{
    public bool Completed => !Canceled && (Issue is null || Issue.Severity == MuxIssueSeverity.Warning);

    /// <summary>True when the mux was canceled; the partial output file has been deleted.</summary>
    public bool Canceled { get; init; }

    public static RemuxOutcome CanceledResult { get; } = new(null, null) { Canceled = true };
}
