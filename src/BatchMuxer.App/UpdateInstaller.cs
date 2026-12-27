using System.Diagnostics;
using System.Globalization;
using System.Text;
using BatchMuxer.Core;

namespace BatchMuxer.App;

/// <summary>A downloaded, hash-verified update ready to apply.</summary>
public sealed record StagedUpdate(InstallMode Mode, AppVersion Version, string FilePath, string Sha256);

/// <summary>
/// Downloads the release asset that matches this copy (installer or portable) from GitHub Releases, verifies its SHA-256
/// against the published .sha256 sidecar, then hands off to a helper script that waits for this process to exit,
/// re-verifies the hash, applies the update (with backup/rollback), and relaunches BatchMuxer.
/// </summary>
public static class UpdateInstaller
{
    public const string ErrorFileName = "update-error.txt";

    public static string UpdateDirectory { get; } = Path.Combine(SettingsStore.DirectoryPath, "updates");

    /// <summary>The running exe. Single-file portable copies report their own path here (not the extraction folder).</summary>
    public static string CurrentExePath => Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "BatchMuxer.App.exe");

    public static InstallMode CurrentMode => UpdateRules.DetectInstallMode(CurrentExePath, UpdateRules.ReadUninstallInstallLocation);

    public static string CurrentVersionText
    {
        get
        {
            var asm = typeof(UpdateInstaller).Assembly;
            var info = asm.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
                .OfType<System.Reflection.AssemblyInformationalVersionAttribute>()
                .FirstOrDefault()?.InformationalVersion;
            if (AppVersion.TryParse(info, out var v) && v is not null)
            {
                return v.ToString();
            }

            var file = FileVersionInfo.GetVersionInfo(CurrentExePath).ProductVersion;
            return AppVersion.TryParse(file, out v) && v is not null ? v.ToString() : asm.GetName().Version?.ToString(3) ?? "0.0.0";
        }
    }

    public static async Task<StagedUpdate> DownloadAsync(AppVersion version, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        var mode = CurrentMode;
        var assetName = UpdateRules.AssetName(mode, version);
        Directory.CreateDirectory(UpdateDirectory);
        CleanOldDownloads();

        using var client = new UpdateClient(CurrentVersionText);
        Exception? last = null;
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var pending = Path.Combine(UpdateDirectory, assetName + "." + Guid.NewGuid().ToString("N") + ".exe");
            try
            {
                var sidecar = await client.ReadSmallTextAsync(UpdateRules.ChecksumUrl(mode, version), 1024, cancellationToken).ConfigureAwait(false);
                if (!UpdateRules.TryParseChecksum(sidecar, assetName, out var expected))
                {
                    throw new InvalidOperationException("The update checksum was not readable.");
                }

                await client.DownloadAsync(UpdateRules.AssetUrl(mode, version), pending, progress, cancellationToken).ConfigureAwait(false);
                if (!UpdateRules.FileMatchesHash(pending, expected))
                {
                    TryDelete(pending);
                    last = new InvalidOperationException("The downloaded update failed its integrity check.");
                    continue;
                }

                return new StagedUpdate(mode, version, pending, expected);
            }
            catch (Exception)
            {
                TryDelete(pending);
                throw;
            }
        }

        throw last ?? new InvalidOperationException("The downloaded update failed its integrity check.");
    }

    /// <summary>Starts the helper script. The caller then closes the app so the helper can replace files.</summary>
    public static void LaunchHelper(StagedUpdate staged)
    {
        var exe = Path.GetFullPath(CurrentExePath);
        var exeDir = Path.GetDirectoryName(exe)!;
        if (!UpdateRules.FileMatchesHash(staged.FilePath, staged.Sha256))
        {
            throw new InvalidOperationException("The downloaded update failed its integrity check.");
        }

        var script = Path.Combine(UpdateDirectory, "apply-update-" + Guid.NewGuid().ToString("N") + ".cmd");
        var log = Path.Combine(UpdateDirectory, "update.log");
        var pid = Environment.ProcessId.ToString(CultureInfo.InvariantCulture);
        var sb = new StringBuilder();
        sb.AppendLine("@echo off");
        sb.AppendLine("setlocal EnableExtensions");
        sb.AppendLine($"set \"LOG={log}\"");
        sb.AppendLine($"echo [%date% %time%] applying {staged.Mode} update to {staged.Version}>>\"%LOG%\"");
        sb.AppendLine("rem Wait for BatchMuxer to exit (up to ~2 minutes).");
        sb.AppendLine("set /a TRIES=0");
        sb.AppendLine(":wait");
        sb.AppendLine($"tasklist /FI \"PID eq {pid}\" /NH 2>nul | find \"{pid}\" >nul");
        sb.AppendLine("if errorlevel 1 goto exited");
        sb.AppendLine("set /a TRIES+=1");
        sb.AppendLine("if %TRIES% GEQ 120 goto exited");
        sb.AppendLine("ping -n 2 127.0.0.1 >nul");
        sb.AppendLine("goto wait");
        sb.AppendLine(":exited");
        sb.AppendLine($"call :verify \"{staged.FilePath}\"");
        sb.AppendLine("if errorlevel 1 goto badhash");

        if (staged.Mode == InstallMode.Portable)
        {
            var backup = exe + ".old";
            sb.AppendLine($"if exist \"{backup}\" del /f /q \"{backup}\"");
            sb.AppendLine($"move /y \"{exe}\" \"{backup}\" >nul");
            sb.AppendLine("if errorlevel 1 goto applyfail");
            sb.AppendLine($"copy /y \"{staged.FilePath}\" \"{exe}\" >nul");
            sb.AppendLine("if errorlevel 1 goto rollback");
            sb.AppendLine($"call :verify \"{exe}\"");
            sb.AppendLine("if errorlevel 1 goto rollback");
            sb.AppendLine($"del /f /q \"{backup}\" >nul 2>&1");
            sb.AppendLine($"del /f /q \"{staged.FilePath}\" >nul 2>&1");
            sb.AppendLine($"if exist \"{Path.Combine(exeDir, ErrorFileName)}\" del /f /q \"{Path.Combine(exeDir, ErrorFileName)}\"");
            sb.AppendLine("echo [%date% %time%] portable update applied>>\"%LOG%\"");
            sb.AppendLine($"start \"\" \"{exe}\"");
            sb.AppendLine("goto done");
            sb.AppendLine(":rollback");
            sb.AppendLine($"if exist \"{exe}\" del /f /q \"{exe}\"");
            sb.AppendLine($"move /y \"{backup}\" \"{exe}\" >nul");
            sb.AppendLine(":applyfail");
            sb.AppendLine($"echo Update to {staged.Version} failed: the portable exe could not be replaced. The previous version was kept.>\"{Path.Combine(exeDir, ErrorFileName)}\"");
            sb.AppendLine("echo [%date% %time%] portable update failed; previous exe restored>>\"%LOG%\"");
            sb.AppendLine($"start \"\" \"{exe}\"");
            sb.AppendLine("goto done");
        }
        else
        {
            var backupDir = Path.Combine(UpdateDirectory, "backup");
            sb.AppendLine($"if exist \"{backupDir}\" rmdir /s /q \"{backupDir}\"");
            sb.AppendLine($"mkdir \"{backupDir}\" >nul 2>&1");
            sb.AppendLine($"robocopy \"{exeDir}\" \"{backupDir}\" /E /R:1 /W:1 /NFL /NDL /NJH /NJS /NP >nul");
            sb.AppendLine($"\"{staged.FilePath}\" /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /NORESTARTAPPLICATIONS /SP- /DIR=\"{exeDir}\"");
            sb.AppendLine("set \"RC=%ERRORLEVEL%\"");
            sb.AppendLine("if not \"%RC%\"==\"0\" goto installfail");
            sb.AppendLine($"if not exist \"{exe}\" goto installfail");
            sb.AppendLine($"rmdir /s /q \"{backupDir}\" >nul 2>&1");
            sb.AppendLine($"del /f /q \"{staged.FilePath}\" >nul 2>&1");
            sb.AppendLine($"if exist \"{Path.Combine(exeDir, ErrorFileName)}\" del /f /q \"{Path.Combine(exeDir, ErrorFileName)}\"");
            sb.AppendLine("echo [%date% %time%] installer update applied>>\"%LOG%\"");
            sb.AppendLine($"start \"\" \"{exe}\"");
            sb.AppendLine("goto done");
            sb.AppendLine(":installfail");
            sb.AppendLine("echo [%date% %time%] installer exited with %RC%; rolling back>>\"%LOG%\"");
            sb.AppendLine($"robocopy \"{backupDir}\" \"{exeDir}\" /E /R:1 /W:1 /NFL /NDL /NJH /NJS /NP >nul");
            sb.AppendLine($"echo Update to {staged.Version} failed (installer exit code %RC%). The previous version was restored.>\"{Path.Combine(exeDir, ErrorFileName)}\"");
            sb.AppendLine($"start \"\" \"{exe}\"");
            sb.AppendLine("goto done");
        }

        sb.AppendLine(":badhash");
        sb.AppendLine($"echo Update to {staged.Version} failed: the downloaded update failed its integrity check. Nothing was changed.>\"{Path.Combine(exeDir, ErrorFileName)}\"");
        sb.AppendLine("echo [%date% %time%] staged update failed re-verification>>\"%LOG%\"");
        sb.AppendLine($"start \"\" \"{exe}\"");
        sb.AppendLine(":done");
        sb.AppendLine("del /f /q \"%~f0\" >nul 2>&1");
        sb.AppendLine("exit /b 0");
        sb.AppendLine(":verify");
        sb.AppendLine("set \"ACTUAL=\"");
        sb.AppendLine("for /f \"skip=1 delims=\" %%H in ('certutil -hashfile %1 SHA256') do if not defined ACTUAL set \"ACTUAL=%%H\"");
        sb.AppendLine("set \"ACTUAL=%ACTUAL: =%\"");
        sb.AppendLine($"if /i \"%ACTUAL%\"==\"{staged.Sha256}\" exit /b 0");
        sb.AppendLine("exit /b 1");

        File.WriteAllText(script, sb.ToString(), Encoding.ASCII);
        var start = new ProcessStartInfo("cmd.exe", $"/d /c \"\"{script}\"\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = UpdateDirectory,
        };
        if (Process.Start(start) is null)
        {
            throw new InvalidOperationException("Could not start the update helper.");
        }
    }

    /// <summary>Reads and deletes update-error.txt written by the helper, from the exe folder or the settings folder.</summary>
    public static string? TakeUpdateError()
    {
        foreach (var dir in new[] { Path.GetDirectoryName(Path.GetFullPath(CurrentExePath)), SettingsStore.DirectoryPath })
        {
            if (string.IsNullOrEmpty(dir))
            {
                continue;
            }

            var file = Path.Combine(dir, ErrorFileName);
            try
            {
                if (File.Exists(file))
                {
                    var text = File.ReadAllText(file).Trim();
                    File.Delete(file);
                    if (text.Length > 0)
                    {
                        return text;
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }

        return null;
    }

    private static void CleanOldDownloads()
    {
        try
        {
            foreach (var f in Directory.EnumerateFiles(UpdateDirectory))
            {
                var name = Path.GetFileName(f);
                if (name.Contains(".exe.", StringComparison.OrdinalIgnoreCase) || name.StartsWith("apply-update-", StringComparison.OrdinalIgnoreCase))
                {
                    TryDelete(f);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
