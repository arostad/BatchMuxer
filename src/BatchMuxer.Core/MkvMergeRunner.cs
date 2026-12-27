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

    /// <summary>Custom path, then PATH, then the default MKVToolNix install folders. Null if not found.</summary>
    public string? Locate()
    {
        if (!string.IsNullOrWhiteSpace(_customPath) && File.Exists(_customPath))
        {
            return _customPath;
        }

        var pathVar = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (var dir in pathVar.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            try
            {
                var candidate = Path.Combine(dir.Trim('"'), "mkvmerge.exe");
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
            catch (ArgumentException)
            {
                // Invalid PATH entry.
            }
        }

        foreach (var folder in new[]
                 {
                     Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                     Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                 })
        {
            if (string.IsNullOrEmpty(folder))
            {
                continue;
            }

            var candidate = Path.Combine(folder, "MKVToolNix", "mkvmerge.exe");
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    public async Task<MkvIdentification> ProbeAsync(string file, CancellationToken cancellationToken = default)
    {
        var exe = Locate() ?? throw new FileNotFoundException("mkvmerge.exe was not found. Install MKVToolNix or set its path.");
        var (exitCode, stdout, stderr) = await RunAsync(exe, ["-J", file], null, cancellationToken).ConfigureAwait(false);
        if (exitCode >= 2)
        {
            throw new InvalidOperationException($"mkvmerge -J failed ({exitCode}): {stderr}".Trim());
        }

        return MkvIdentification.Parse(stdout);
    }

    /// <summary>Runs mkvmerge. Exit code 0 = ok, 1 = warnings, 2 = error.</summary>
    public async Task<int> RemuxAsync(IReadOnlyList<string> arguments, IProgress<int>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        var exe = Locate() ?? throw new FileNotFoundException("mkvmerge.exe was not found. Install MKVToolNix or set its path.");
        var (exitCode, _, stderr) = await RunAsync(exe, arguments, progress, cancellationToken).ConfigureAwait(false);
        if (exitCode >= 2)
        {
            throw new InvalidOperationException($"mkvmerge failed ({exitCode}): {stderr}".Trim());
        }

        progress?.Report(100);
        return exitCode;
    }

    private static async Task<(int ExitCode, string Stdout, string Stderr)> RunAsync(string exe, IReadOnlyList<string> arguments, IProgress<int>? progress, CancellationToken cancellationToken)
    {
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

        var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);
        var stdout = new StringBuilder();
        while (await process.StandardOutput.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
        {
            if (progress is not null && line.StartsWith("#GUI#progress ", StringComparison.Ordinal))
            {
                var text = line["#GUI#progress ".Length..].TrimEnd('%');
                if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var pct))
                {
                    progress.Report(pct);
                }

                continue;
            }

            stdout.AppendLine(line);
        }

        await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        return (process.ExitCode, stdout.ToString(), await stderrTask.ConfigureAwait(false));
    }
}
