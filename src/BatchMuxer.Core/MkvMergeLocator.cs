using System.Diagnostics;

namespace BatchMuxer.Core;

public enum MkvMergeSource
{
    NotFound,
    ManualOverride,
    AutoDetected,
}

/// <summary>Where mkvmerge.exe was found, and whether a saved manual override pointed at a missing file.</summary>
public sealed record MkvMergeLocation(string? Path, MkvMergeSource Source, string? MissingOverride)
{
    public bool Found => Path is not null;

    public string SourceText => Source switch
    {
        MkvMergeSource.ManualOverride => "Manual override",
        MkvMergeSource.AutoDetected => "Auto-detected",
        _ => "Not found",
    };
}

/// <summary>
/// Finds mkvmerge.exe: the user's manual override first, then PATH, the app folder, and the standard
/// MKVToolNix install folders (Program Files, Program Files (x86), per-user LocalAppData\Programs).
/// </summary>
public static class MkvMergeLocator
{
    public const string ExeName = "mkvmerge.exe";

    /// <summary>Standard auto-detect candidates, in search order. Never includes machine-specific dev folders.</summary>
    public static IReadOnlyList<string> AutoDetectCandidates(
        string? pathVariable = null,
        string? appDirectory = null,
        string? programFiles = null,
        string? programFilesX86 = null,
        string? localAppData = null)
    {
        pathVariable ??= Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        appDirectory ??= AppContext.BaseDirectory;
        programFiles ??= Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        programFilesX86 ??= Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        localAppData ??= Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        var candidates = new List<string>();
        void Add(string? candidate)
        {
            if (!string.IsNullOrWhiteSpace(candidate) && !candidates.Contains(candidate, StringComparer.OrdinalIgnoreCase))
            {
                candidates.Add(candidate);
            }
        }

        foreach (var dir in pathVariable.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            try
            {
                Add(Path.Combine(dir.Trim('"'), ExeName));
            }
            catch (ArgumentException)
            {
                // Invalid PATH entry.
            }
        }

        if (!string.IsNullOrEmpty(appDirectory))
        {
            Add(Path.Combine(appDirectory, ExeName));
            Add(Path.Combine(appDirectory, "MKVToolNix", ExeName));
        }

        foreach (var folder in new[] { programFiles, programFilesX86 })
        {
            if (!string.IsNullOrEmpty(folder))
            {
                Add(Path.Combine(folder, "MKVToolNix", ExeName));
            }
        }

        if (!string.IsNullOrEmpty(localAppData))
        {
            Add(Path.Combine(localAppData, "Programs", "MKVToolNix", ExeName));
        }

        return candidates;
    }

    /// <summary>
    /// Resolves mkvmerge.exe. A manual override that exists wins. A manual override that is set but missing is
    /// reported in <see cref="MkvMergeLocation.MissingOverride"/> and auto-detection is used instead.
    /// </summary>
    public static MkvMergeLocation Resolve(string? manualOverride, IReadOnlyList<string>? autoCandidates = null, Func<string, bool>? fileExists = null)
    {
        fileExists ??= File.Exists;
        autoCandidates ??= AutoDetectCandidates();

        string? missingOverride = null;
        var over = manualOverride?.Trim().Trim('"');
        if (!string.IsNullOrEmpty(over))
        {
            if (SafeExists(over, fileExists))
            {
                return new MkvMergeLocation(over, MkvMergeSource.ManualOverride, null);
            }

            missingOverride = over;
        }

        foreach (var candidate in autoCandidates)
        {
            if (SafeExists(candidate, fileExists))
            {
                return new MkvMergeLocation(candidate, MkvMergeSource.AutoDetected, missingOverride);
            }
        }

        return new MkvMergeLocation(null, MkvMergeSource.NotFound, missingOverride);
    }

    private static bool SafeExists(string path, Func<string, bool> fileExists)
    {
        try
        {
            return fileExists(path);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return false;
        }
    }

    /// <summary>Runs <c>mkvmerge --version</c> and returns its first line, e.g. "mkvmerge v104.0 ('Chimera') 64-bit". Null on failure.</summary>
    public static async Task<string?> ReadVersionAsync(string exePath, CancellationToken cancellationToken = default)
    {
        try
        {
            var psi = new ProcessStartInfo(exePath, "--version")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            using var process = Process.Start(psi);
            if (process is null)
            {
                return null;
            }

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            var output = await process.StandardOutput.ReadToEndAsync(timeout.Token).ConfigureAwait(false);
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            var line = output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
            return string.IsNullOrWhiteSpace(line) ? null : line;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException or OperationCanceledException)
        {
            return null;
        }
    }
}
