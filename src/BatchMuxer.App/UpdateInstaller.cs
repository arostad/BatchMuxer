using System.Diagnostics;
using System.Globalization;
using System.Text;
using BatchMuxer.Core;

namespace BatchMuxer.App;

/// <summary>A downloaded, hash-verified update ready to apply.</summary>
public sealed record StagedUpdate(InstallMode Mode, AppVersion Version, string FilePath, string Sha256);

/// <summary>
/// Downloads the release asset that matches this copy (installer or portable) from GitHub Releases, verifies its SHA-256
/// against the published .sha256 sidecar, then hands off to a signed self-copy helper that waits for this process to exit,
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

    /// <summary>
    /// Copies the running exe byte for byte to a uniquely named helper and starts it with
    /// --apply-update (portable) or --apply-installer-update (installed). The caller then closes the app.
    /// </summary>
    public static void LaunchHelper(StagedUpdate staged)
    {
        var exe = Path.GetFullPath(CurrentExePath);
        var exeDir = Path.GetDirectoryName(exe)!;
        if (!UpdateRules.FileMatchesHash(staged.FilePath, staged.Sha256))
        {
            throw new InvalidOperationException("The downloaded update failed its integrity check.");
        }

        var pendingName = Path.GetFileName(staged.FilePath);
        // Portable single-file copies can run the helper from the per-user updates folder.
        // Installed copies are folder publishes, so the helper needs the app DLLs beside it.
        // Put that copy in its own folder under updates, not in the install folder, because the
        // installer cannot replace files while the helper is running from the install folder.
        var helperName = UpdateHelper.HelperPrefix + Guid.NewGuid().ToString("N") + ".exe";
        string helper;
        if (staged.Mode == InstallMode.Installed)
        {
            var helperDir = Path.Combine(UpdateDirectory, "helper-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(helperDir);
            foreach (var file in Directory.EnumerateFiles(exeDir))
            {
                var name = Path.GetFileName(file);
                if (name.StartsWith(UpdateHelper.HelperPrefix, StringComparison.OrdinalIgnoreCase) || name.StartsWith("unins", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                File.Copy(file, Path.Combine(helperDir, name), overwrite: false);
            }

            helper = Path.Combine(helperDir, helperName);
            File.Move(Path.Combine(helperDir, Path.GetFileName(exe)), helper);
        }
        else
        {
            Directory.CreateDirectory(UpdateDirectory);
            helper = Path.Combine(UpdateDirectory, helperName);
            File.Copy(exe, helper, overwrite: false);
        }
        var verb = staged.Mode == InstallMode.Installed ? UpdateHelper.InstallerVerb : UpdateHelper.PortableVerb;
        var start = new ProcessStartInfo(helper)
        {
            UseShellExecute = false,
            WorkingDirectory = exeDir,
        };
        start.ArgumentList.Add(verb);
        start.ArgumentList.Add(pendingName);
        start.ArgumentList.Add(exeDir);
        start.ArgumentList.Add(staged.Sha256);
        start.ArgumentList.Add(Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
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
