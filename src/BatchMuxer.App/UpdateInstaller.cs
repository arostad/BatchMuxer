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
        var noticeId = Guid.NewGuid().ToString("N");
        var noticeScript = Path.Combine(UpdateDirectory, "update-notice-" + noticeId + ".ps1");
        var noticeStop = Path.Combine(UpdateDirectory, "update-notice-" + noticeId + ".stop");
        File.WriteAllText(noticeScript, NoticeScript, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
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
        // Show a small "Updating BatchMuxer..." notice while the app is closed and the new version is swapped in.
        sb.AppendLine($"del /f /q \"{noticeStop}\" >nul 2>&1");
        sb.AppendLine($"start \"\" /b powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{noticeScript}\" -StopFile \"{noticeStop}\"");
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
            sb.AppendLine($"echo stop>\"{noticeStop}\"");
            sb.AppendLine($"start \"\" \"{exe}\"");
            sb.AppendLine("goto done");
            sb.AppendLine(":rollback");
            sb.AppendLine($"if exist \"{exe}\" del /f /q \"{exe}\"");
            sb.AppendLine($"move /y \"{backup}\" \"{exe}\" >nul");
            sb.AppendLine(":applyfail");
            sb.AppendLine($"echo Update to {staged.Version} failed: the portable exe could not be replaced. The previous version was kept.>\"{Path.Combine(exeDir, ErrorFileName)}\"");
            sb.AppendLine("echo [%date% %time%] portable update failed; previous exe restored>>\"%LOG%\"");
            sb.AppendLine($"echo stop>\"{noticeStop}\"");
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
            sb.AppendLine($"echo stop>\"{noticeStop}\"");
            sb.AppendLine($"start \"\" \"{exe}\"");
            sb.AppendLine("goto done");
            sb.AppendLine(":installfail");
            sb.AppendLine("echo [%date% %time%] installer exited with %RC%; rolling back>>\"%LOG%\"");
            sb.AppendLine($"robocopy \"{backupDir}\" \"{exeDir}\" /E /R:1 /W:1 /NFL /NDL /NJH /NJS /NP >nul");
            sb.AppendLine($"echo Update to {staged.Version} failed (installer exit code %RC%). The previous version was restored.>\"{Path.Combine(exeDir, ErrorFileName)}\"");
            sb.AppendLine($"echo stop>\"{noticeStop}\"");
            sb.AppendLine($"start \"\" \"{exe}\"");
            sb.AppendLine("goto done");
        }

        sb.AppendLine(":badhash");
        sb.AppendLine($"echo Update to {staged.Version} failed: the downloaded update failed its integrity check. Nothing was changed.>\"{Path.Combine(exeDir, ErrorFileName)}\"");
        sb.AppendLine("echo [%date% %time%] staged update failed re-verification>>\"%LOG%\"");
        sb.AppendLine($"start \"\" \"{exe}\"");
        sb.AppendLine(":done");
        sb.AppendLine($"echo stop>\"{noticeStop}\"");
        sb.AppendLine($"del /f /q \"{noticeScript}\" >nul 2>&1");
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

    /// <summary>
    /// PowerShell + WinForms notice shown while BatchMuxer is closed and the update is applied. It closes when the
    /// helper writes the stop file (before relaunching), or on its own after 10 minutes. No binaries are dropped.
    /// </summary>
    internal const string NoticeScript = """
        param([string]$StopFile)
        $ErrorActionPreference = 'SilentlyContinue'
        Add-Type -AssemblyName System.Windows.Forms, System.Drawing
        try {
            Add-Type -Namespace BatchMuxerNotice -Name Dpi -MemberDefinition '[DllImport("user32.dll")] public static extern bool SetProcessDPIAware();'
            [BatchMuxerNotice.Dpi]::SetProcessDPIAware() | Out-Null
        } catch {}
        try {
            Add-Type -Namespace BatchMuxerNotice -Name Z -MemberDefinition '[DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);'
        } catch {}

        $light = $false
        try {
            $light = (Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize').AppsUseLightTheme -eq 1
        } catch {}

        $form = New-Object System.Windows.Forms.Form
        $form.FormBorderStyle = 'None'
        $form.StartPosition = 'Manual'
        $form.AutoScaleMode = 'Dpi'
        $form.ShowInTaskbar = $true
        $form.TopMost = $true
        $form.Text = 'Updating BatchMuxer'
        if ($light) {
            $form.BackColor = [System.Drawing.Color]::FromArgb(249, 249, 249)
            $titleColor = [System.Drawing.Color]::FromArgb(26, 26, 26)
            $bodyColor = [System.Drawing.Color]::FromArgb(80, 80, 80)
            $border = [System.Drawing.Color]::FromArgb(210, 210, 210)
        } else {
            $form.BackColor = [System.Drawing.Color]::FromArgb(39, 39, 39)
            $titleColor = [System.Drawing.Color]::White
            $bodyColor = [System.Drawing.Color]::FromArgb(190, 190, 190)
            $border = [System.Drawing.Color]::FromArgb(70, 70, 70)
        }
        $form.Add_Paint({
            param($sender, $e)
            $pen = New-Object System.Drawing.Pen $border
            $e.Graphics.DrawRectangle($pen, 0, 0, $sender.ClientSize.Width - 1, $sender.ClientSize.Height - 1)
            $pen.Dispose()
        })

        $layout = New-Object System.Windows.Forms.TableLayoutPanel
        $layout.Dock = 'Fill'
        $layout.Padding = New-Object System.Windows.Forms.Padding 28, 22, 28, 22
        $layout.ColumnCount = 1
        $layout.RowCount = 3
        [void]$layout.ColumnStyles.Add((New-Object System.Windows.Forms.ColumnStyle 'Percent', 100))
        [void]$layout.RowStyles.Add((New-Object System.Windows.Forms.RowStyle 'AutoSize'))
        [void]$layout.RowStyles.Add((New-Object System.Windows.Forms.RowStyle 'AutoSize'))
        [void]$layout.RowStyles.Add((New-Object System.Windows.Forms.RowStyle 'AutoSize'))

        $bar = New-Object System.Windows.Forms.ProgressBar
        $bar.Style = 'Marquee'
        $bar.MarqueeAnimationSpeed = 30
        $bar.Dock = 'Top'
        $bar.Height = 6
        $bar.Margin = New-Object System.Windows.Forms.Padding 0, 0, 0, 12

        $title = New-Object System.Windows.Forms.Label
        $title.Text = 'Updating BatchMuxer...'
        $title.Font = New-Object System.Drawing.Font 'Segoe UI', 14
        $title.ForeColor = $titleColor
        $title.AutoSize = $true
        $title.Margin = New-Object System.Windows.Forms.Padding 0, 0, 0, 6

        $body = New-Object System.Windows.Forms.Label
        $body.Text = 'Installing the new version. BatchMuxer will reopen automatically.'
        $body.Font = New-Object System.Drawing.Font 'Segoe UI', 9.5
        $body.ForeColor = $bodyColor
        $body.AutoSize = $true
        $body.Margin = New-Object System.Windows.Forms.Padding 2, 0, 0, 0

        $layout.Controls.Add($bar, 0, 0)
        $layout.Controls.Add($title, 0, 1)
        $layout.Controls.Add($body, 0, 2)
        $form.Controls.Add($layout)

        # Measure the text directly (DPI-scaled fonts) so nothing is clipped, then center on the primary working area.
        $titleSize = [System.Windows.Forms.TextRenderer]::MeasureText($title.Text, $title.Font)
        $bodySize = [System.Windows.Forms.TextRenderer]::MeasureText($body.Text, $body.Font)
        $scale = $form.DeviceDpi / 96.0
        $padX = [int](32 * $scale)
        $padY = [int](22 * $scale)
        $barH = [int](6 * $scale)
        $gap1 = [int](14 * $scale)
        $gap2 = [int](6 * $scale)
        $contentW = [Math]::Max($titleSize.Width, $bodySize.Width)
        $form.ClientSize = New-Object System.Drawing.Size ([int]($contentW + 2 * $padX)), ([int](2 * $padY + $barH + $gap1 + $titleSize.Height + $gap2 + $bodySize.Height))
        $bar.Height = $barH
        $bar.Margin = New-Object System.Windows.Forms.Padding 0, 0, 0, $gap1
        $title.Margin = New-Object System.Windows.Forms.Padding 0, 0, 0, $gap2
        $layout.Padding = New-Object System.Windows.Forms.Padding $padX, $padY, $padX, $padY
        $area = [System.Windows.Forms.Screen]::PrimaryScreen.WorkingArea
        $form.Location = New-Object System.Drawing.Point ([int]($area.Left + ($area.Width - $form.Width) / 2)), ([int]($area.Top + ($area.Height - $form.Height) / 2))

        $started = Get-Date
        $timer = New-Object System.Windows.Forms.Timer
        $timer.Interval = 300
        $timer.Add_Tick({
            $script:tickCount++
            if ($script:tickCount % 3 -eq 0) { [BatchMuxerNotice.Z]::SetWindowPos($form.Handle, [IntPtr](-1), 0, 0, 0, 0, 0x0013) | Out-Null }
            if (($StopFile -and (Test-Path -LiteralPath $StopFile)) -or ((Get-Date) - $started).TotalMinutes -ge 10) {
                $timer.Stop()
                $form.Close()
            }
        })
        $form.Add_Shown({
            # Keep the notice above other windows while BatchMuxer is closed and being replaced.
            [BatchMuxerNotice.Z]::SetWindowPos($form.Handle, [IntPtr](-1), 0, 0, 0, 0, 0x0013) | Out-Null
            $script:ticks = 0
            $timer.Start()
        })
        [System.Windows.Forms.Application]::Run($form)
        if ($StopFile) { Remove-Item -LiteralPath $StopFile -Force }
        """;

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
