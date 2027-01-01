using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using BatchMuxer.Core;

namespace BatchMuxer.App;

/// <summary>
/// Interim update helper (Standards v0.1.74, standards.update-shared-library migration exception):
/// a byte-identical copy of the running exe, started with --apply-update (portable) or
/// --apply-installer-update (installed). Replaces the former .cmd and PowerShell helpers.
/// Arguments, fixed count: pending file name (in the updates folder), target folder, SHA-256, parent PID.
/// </summary>
internal static class UpdateHelper
{
    public const string PortableVerb = "--apply-update";
    public const string InstallerVerb = "--apply-installer-update";
    public const string HelperPrefix = "BatchMuxer-update-helper-";

    public static bool IsHelperInvocation(string[] args) =>
        args.Length > 0 && (args[0] == PortableVerb || args[0] == InstallerVerb);

    public static int Run(string[] args)
    {
        var installer = args[0] == InstallerVerb;
        var log = Path.Combine(UpdateInstaller.UpdateDirectory, "update.log");
        string? targetExe = null;
        string? errorDir = null;
        UpdatingNotice? notice = null;
        try
        {
            if (args.Length != 5)
            {
                throw new InvalidOperationException("The update helper received an unexpected argument count.");
            }

            var pendingName = args[1];
            var folder = args[2];
            var hash = args[3];
            if (!int.TryParse(args[4], NumberStyles.None, CultureInfo.InvariantCulture, out var pid) || pid <= 0)
            {
                throw new InvalidOperationException("The update helper received an invalid process id.");
            }

            if (hash.Length != 64 || !hash.All(Uri.IsHexDigit))
            {
                throw new InvalidOperationException("The update helper received an invalid hash.");
            }

            if (!IsPendingName(pendingName, installer))
            {
                throw new InvalidOperationException("The update helper received an unexpected update file name.");
            }

            var targetFolder = Path.GetFullPath(folder);
            RejectReparse(targetFolder);
            var updateDir = Path.GetFullPath(UpdateInstaller.UpdateDirectory);
            var pending = Path.GetFullPath(Path.Combine(updateDir, pendingName));
            if (!string.Equals(Path.GetDirectoryName(pending), updateDir, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("The update file is outside the updates folder.");
            }

            targetExe = installer
                ? Path.Combine(targetFolder, "BatchMuxer.App.exe")
                : FindPortableTarget(targetFolder, pid);
            errorDir = installer ? targetFolder : Path.GetDirectoryName(targetExe)!;
            if (string.Equals(Path.GetFullPath(targetExe), pending, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("The update target is the downloaded file.");
            }

            Log(log, $"helper started ({(installer ? "installed" : "portable")}) target {targetExe}");
            WaitForExit(pid, TimeSpan.FromMinutes(2));
            notice = UpdatingNotice.Show();

            if (!FileMatchesHash(pending, hash))
            {
                WriteError(errorDir, "Update failed: the downloaded update failed its integrity check. Nothing was changed.");
                Log(log, "staged update failed re-verification");
                Relaunch(targetExe, log);
                return 1;
            }

            if (!SignatureAccepted(pending))
            {
                WriteError(errorDir, "Update failed: the downloaded update is not signed by Andrew Rostad. Nothing was changed.");
                Log(log, "staged update failed signature check");
                Relaunch(targetExe, log);
                return 1;
            }

            var ok = installer
                ? ApplyInstaller(pending, targetFolder, targetExe, hash, log)
                : ApplyPortable(pending, targetExe, hash, log);
            notice.Close();
            notice = null;
            Relaunch(targetExe, log);
            return ok ? 0 : 1;
        }
        catch (Exception ex)
        {
            Log(log, "helper failed: " + ex.Message);
            if (errorDir is not null)
            {
                WriteError(errorDir, "Update failed: " + ex.Message);
            }

            notice?.Close();
            if (targetExe is not null && File.Exists(targetExe))
            {
                Relaunch(targetExe, log);
            }

            return 1;
        }
    }

    private static bool IsPendingName(string name, bool installer)
    {
        if (name.IndexOfAny(['\\', '/', ':']) >= 0 || name.Contains("..", StringComparison.Ordinal))
        {
            return false;
        }

        var prefix = installer ? "BatchMuxer-Installer-v" : "BatchMuxer-Portable.exe.";
        if (!name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || !name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        // <asset>.<32 hex guid>.exe
        var stem = name[..^4];
        var dot = stem.LastIndexOf('.');
        if (dot < 0)
        {
            return false;
        }

        var guid = stem[(dot + 1)..];
        return guid.Length == 32 && guid.All(Uri.IsHexDigit);
    }

    private static string FindPortableTarget(string folder, int pid)
    {
        // The parent process is the portable exe, whatever its file name.
        var fromParent = QueryProcessPath(pid);
        if (fromParent is not null
            && string.Equals(Path.GetDirectoryName(Path.GetFullPath(fromParent)), folder, StringComparison.OrdinalIgnoreCase)
            && !Path.GetFileName(fromParent).StartsWith(HelperPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return Path.GetFullPath(fromParent);
        }

        var candidates = Directory.EnumerateFiles(folder, "*.exe")
            .Where(f => !Path.GetFileName(f).StartsWith(HelperPrefix, StringComparison.OrdinalIgnoreCase)
                && !f.EndsWith(".old", StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (candidates.Count == 1)
        {
            return Path.GetFullPath(candidates[0]);
        }

        var preferred = candidates.FirstOrDefault(f => Path.GetFileName(f).Equals("BatchMuxer-Portable.exe", StringComparison.OrdinalIgnoreCase))
            ?? candidates.FirstOrDefault(f => Path.GetFileName(f).Equals("BatchMuxer.App.exe", StringComparison.OrdinalIgnoreCase));
        if (preferred is not null)
        {
            return Path.GetFullPath(preferred);
        }

        throw new InvalidOperationException("The portable BatchMuxer exe could not be located.");
    }

    private static bool ApplyPortable(string pending, string targetExe, string hash, string log)
    {
        var backup = targetExe + ".old";
        try
        {
            Retry(() =>
            {
                if (File.Exists(backup))
                {
                    File.Delete(backup);
                }
            });
            Retry(() => File.Move(targetExe, backup, overwrite: true));
            try
            {
                Retry(() => File.Copy(pending, targetExe, overwrite: true));
                if (!FileMatchesHash(targetExe, hash) || !SignatureAccepted(targetExe))
                {
                    throw new InvalidOperationException("The replaced portable exe failed verification.");
                }
            }
            catch
            {
                Retry(() =>
                {
                    if (File.Exists(targetExe))
                    {
                        File.Delete(targetExe);
                    }

                    File.Move(backup, targetExe, overwrite: true);
                });
                throw;
            }

            TryDelete(backup);
            TryDelete(pending);
            TryDelete(Path.Combine(Path.GetDirectoryName(targetExe)!, UpdateInstaller.ErrorFileName));
            Log(log, "portable update applied");
            return true;
        }
        catch (Exception ex)
        {
            WriteError(Path.GetDirectoryName(targetExe)!, $"Update failed: the portable exe could not be replaced ({ex.Message}). The previous version was kept.");
            Log(log, "portable update failed; previous exe restored");
            return false;
        }
    }

    private static bool ApplyInstaller(string pending, string installDir, string targetExe, string hash, string log)
    {
        var backupDir = Path.Combine(UpdateInstaller.UpdateDirectory, "backup");
        var exitCode = -1;
        try
        {
            if (Directory.Exists(backupDir))
            {
                Directory.Delete(backupDir, recursive: true);
            }

            CopyDirectory(installDir, backupDir);
            var start = new ProcessStartInfo(pending)
            {
                UseShellExecute = false,
                WorkingDirectory = UpdateInstaller.UpdateDirectory,
            };
            foreach (var arg in new[] { "/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART", "/NORESTARTAPPLICATIONS", "/SP-", "/DIR=" + installDir })
            {
                start.ArgumentList.Add(arg);
            }

            using (var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start the installer."))
            {
                process.WaitForExit();
                exitCode = process.ExitCode;
            }

            if (exitCode != 0 || !File.Exists(targetExe))
            {
                throw new InvalidOperationException("installer exit code " + exitCode.ToString(CultureInfo.InvariantCulture));
            }

            if (!SignatureAccepted(targetExe))
            {
                throw new InvalidOperationException("the installed exe failed the signature check");
            }

            TryDeleteDirectory(backupDir);
            TryDelete(pending);
            TryDelete(Path.Combine(installDir, UpdateInstaller.ErrorFileName));
            Log(log, "installer update applied");
            return true;
        }
        catch (Exception ex)
        {
            Log(log, "installer failed (" + ex.Message + "); rolling back");
            try
            {
                if (Directory.Exists(backupDir))
                {
                    CopyDirectory(backupDir, installDir);
                }
            }
            catch (Exception rex)
            {
                Log(log, "rollback failed: " + rex.Message);
            }

            WriteError(installDir, $"Update failed (installer exit code {exitCode.ToString(CultureInfo.InvariantCulture)}). The previous version was restored.");
            return false;
        }
    }

    private static void Relaunch(string targetExe, string log)
    {
        try
        {
            if (!File.Exists(targetExe) || !SignatureAccepted(targetExe))
            {
                Log(log, "not relaunching: target missing or refused");
                return;
            }

            var start = new ProcessStartInfo(targetExe)
            {
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(targetExe)!,
            };
            Process.Start(start);
            Log(log, "relaunched " + targetExe);
        }
        catch (Exception ex)
        {
            Log(log, "relaunch failed: " + ex.Message);
        }
    }

    /// <summary>Deletes helper copies left by earlier updates. Called on normal app launch.</summary>
    public static void CleanOldHelpers()
    {
        try
        {
            var self = Path.GetFullPath(UpdateInstaller.CurrentExePath);
            var dirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                UpdateInstaller.UpdateDirectory,
                Path.GetDirectoryName(self)!,
            };
            foreach (var dir in dirs)
            {
                if (!Directory.Exists(dir))
                {
                    continue;
                }

                foreach (var file in Directory.EnumerateFiles(dir, HelperPrefix + "*.exe"))
                {
                    if (!string.Equals(Path.GetFullPath(file), self, StringComparison.OrdinalIgnoreCase))
                    {
                        TryDelete(file);
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static void WaitForExit(int pid, TimeSpan timeout)
    {
        try
        {
            using var parent = Process.GetProcessById(pid);
            parent.WaitForExit((int)timeout.TotalMilliseconds);
        }
        catch (ArgumentException)
        {
        }
    }

    private static string? QueryProcessPath(int pid)
    {
        var handle = OpenProcess(0x1000, false, pid);
        if (handle == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            var sb = new StringBuilder(1024);
            var size = sb.Capacity;
            return QueryFullProcessImageName(handle, 0, sb, ref size) ? sb.ToString() : null;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(int access, bool inherit, int pid);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder name, ref int size);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    private static void RejectReparse(string path)
    {
        if (Directory.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
        {
            throw new InvalidOperationException("The update folder is a reparse point.");
        }
    }

    private static bool FileMatchesHash(string path, string expected)
    {
        if (!File.Exists(path))
        {
            return false;
        }

        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return string.Equals(Convert.ToHexStringLower(SHA256.HashData(stream)), expected, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Requires a valid Authenticode signature by Andrew Rostad. Unsigned local test builds (the helper itself
    /// unsigned) accept unsigned files so update tests can run without the signing service.
    /// </summary>
    internal static bool SignatureAccepted(string path)
    {
        var self = Environment.ProcessPath;
        var helperSigned = self is not null && SignatureState(self) != SignatureKind.Unsigned;
        var state = SignatureState(path);
        if (state == SignatureKind.Unsigned && !helperSigned)
        {
            return true;
        }

        return state == SignatureKind.AndrewRostad;
    }

    private enum SignatureKind { Unsigned, AndrewRostad, Other }

    private static SignatureKind SignatureState(string path)
    {
        if (!WinVerifyTrustOk(path))
        {
            try
            {
                using var cert = X509CertificateLoader.LoadCertificateFromFile(path);
                return cert is null ? SignatureKind.Unsigned : SignatureKind.Other;
            }
            catch (CryptographicException)
            {
                return SignatureKind.Unsigned;
            }
        }

        try
        {
            using var cert = new X509Certificate2(X509CertificateLoader.LoadCertificateFromFile(path));
            var name = cert.GetNameInfo(X509NameType.SimpleName, false);
            return string.Equals(name, "Andrew Rostad", StringComparison.Ordinal) ? SignatureKind.AndrewRostad : SignatureKind.Other;
        }
        catch (CryptographicException)
        {
            return SignatureKind.Other;
        }
    }

    private static bool WinVerifyTrustOk(string path)
    {
        var fileInfo = new WINTRUST_FILE_INFO
        {
            cbStruct = (uint)Marshal.SizeOf<WINTRUST_FILE_INFO>(),
            pcwszFilePath = path,
        };
        var pFile = Marshal.AllocHGlobal(Marshal.SizeOf<WINTRUST_FILE_INFO>());
        var pData = IntPtr.Zero;
        try
        {
            Marshal.StructureToPtr(fileInfo, pFile, false);
            var data = new WINTRUST_DATA
            {
                cbStruct = (uint)Marshal.SizeOf<WINTRUST_DATA>(),
                dwUIChoice = 2, // WTD_UI_NONE
                fdwRevocationChecks = 0,
                dwUnionChoice = 1, // WTD_CHOICE_FILE
                pFile = pFile,
                dwStateAction = 1, // WTD_STATEACTION_VERIFY
                dwProvFlags = 0,
            };
            pData = Marshal.AllocHGlobal(Marshal.SizeOf<WINTRUST_DATA>());
            Marshal.StructureToPtr(data, pData, false);
            var action = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
            var result = WinVerifyTrust(IntPtr.Zero, ref action, pData);
            data = Marshal.PtrToStructure<WINTRUST_DATA>(pData);
            data.dwStateAction = 2; // WTD_STATEACTION_CLOSE
            Marshal.StructureToPtr(data, pData, false);
            WinVerifyTrust(IntPtr.Zero, ref action, pData);
            return result == 0;
        }
        finally
        {
            Marshal.FreeHGlobal(pFile);
            if (pData != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(pData);
            }
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WINTRUST_FILE_INFO
    {
        public uint cbStruct;
        public string pcwszFilePath;
        public IntPtr hFile;
        public IntPtr pgKnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WINTRUST_DATA
    {
        public uint cbStruct;
        public IntPtr pPolicyCallbackData;
        public IntPtr pSIPClientData;
        public uint dwUIChoice;
        public uint fdwRevocationChecks;
        public uint dwUnionChoice;
        public IntPtr pFile;
        public uint dwStateAction;
        public IntPtr hWVTStateData;
        public IntPtr pwszURLReference;
        public uint dwProvFlags;
        public uint dwUIContext;
        public IntPtr pSignatureSettings;
    }

    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern int WinVerifyTrust(IntPtr hwnd, ref Guid action, IntPtr data);

    private static void CopyDirectory(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var dir in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
        {
            Directory.CreateDirectory(Path.Combine(destination, Path.GetRelativePath(source, dir)));
        }

        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var dest = Path.Combine(destination, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            Retry(() => File.Copy(file, dest, overwrite: true));
        }
    }

    private static void Retry(Action action)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                action();
                return;
            }
            catch (Exception ex) when (attempt < 10 && ex is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(500);
            }
        }
    }

    private static void WriteError(string dir, string text)
    {
        try
        {
            File.WriteAllText(Path.Combine(dir, UpdateInstaller.ErrorFileName), text);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    internal static void Log(string log, string message)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(log)!);
            File.AppendAllText(log, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}{Environment.NewLine}");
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

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}

/// <summary>Native Win32 "Updating BatchMuxer…" notice, centered on the primary screen.</summary>
internal sealed class UpdatingNotice
{
    private IntPtr _hwnd;
    private Thread? _thread;
    private readonly ManualResetEventSlim _ready = new(false);

    public static UpdatingNotice Show()
    {
        var notice = new UpdatingNotice();
        notice._thread = new Thread(notice.Loop) { IsBackground = true };
        notice._thread.SetApartmentState(ApartmentState.STA);
        notice._thread.Start();
        notice._ready.Wait(TimeSpan.FromSeconds(5));
        return notice;
    }

    public void Close()
    {
        if (_hwnd != IntPtr.Zero)
        {
            PostMessage(_hwnd, 0x0010, IntPtr.Zero, IntPtr.Zero); // WM_CLOSE
        }

        _thread?.Join(TimeSpan.FromSeconds(3));
    }

    private void Loop()
    {
        try
        {
            SetProcessDPIAware();
            var instance = GetModuleHandle(null);
            var cls = new WNDCLASS
            {
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_proc = WndProc),
                hInstance = instance,
                lpszClassName = "BatchMuxerUpdatingNotice",
                hbrBackground = GetSysColorBrush(15),
                hCursor = LoadCursor(IntPtr.Zero, 32512),
            };
            RegisterClass(ref cls);
            var width = 420;
            var height = 130;
            var x = (GetSystemMetrics(0) - width) / 2;
            var y = (GetSystemMetrics(1) - height) / 2;
            _hwnd = CreateWindowEx(0x00000008, cls.lpszClassName, "Updating BatchMuxer", 0x80000000 | 0x10000000,
                x, y, width, height, IntPtr.Zero, IntPtr.Zero, instance, IntPtr.Zero);
            ShowWindow(_hwnd, 5);
            UpdateWindow(_hwnd);
            _ready.Set();
            while (GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
            {
                TranslateMessage(ref msg);
                DispatchMessage(ref msg);
            }
        }
        catch
        {
            _ready.Set();
        }
    }

    private WndProcDelegate? _proc;

    private IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == 0x000F) // WM_PAINT
        {
            var hdc = BeginPaint(hwnd, out var ps);
            GetClientRect(hwnd, out var rect);
            SetBkMode(hdc, 1);
            var title = CreateFont(-28, 0, 0, 0, 600, 0, 0, 0, 1, 0, 0, 5, 0, "Segoe UI");
            var old = SelectObject(hdc, title);
            var titleRect = rect;
            titleRect.Top += 24;
            DrawText(hdc, "Updating BatchMuxer…", -1, ref titleRect, 0x0001 | 0x0020);
            SelectObject(hdc, old);
            DeleteObject(title);
            var body = CreateFont(-16, 0, 0, 0, 400, 0, 0, 0, 1, 0, 0, 5, 0, "Segoe UI");
            old = SelectObject(hdc, body);
            var bodyRect = rect;
            bodyRect.Top += 70;
            DrawText(hdc, "Installing the new version. BatchMuxer will reopen automatically.", -1, ref bodyRect, 0x0001 | 0x0020);
            SelectObject(hdc, old);
            DeleteObject(body);
            EndPaint(hwnd, ref ps);
            return IntPtr.Zero;
        }

        if (msg == 0x0002) // WM_DESTROY
        {
            PostQuitMessage(0);
            return IntPtr.Zero;
        }

        return DefWindowProc(hwnd, msg, wParam, lParam);
    }

    private delegate IntPtr WndProcDelegate(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASS
    {
        public uint style;
        public IntPtr lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public IntPtr hwnd;
        public uint message;
        public IntPtr wParam;
        public IntPtr lParam;
        public uint time;
        public int x;
        public int y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct PAINTSTRUCT
    {
        public IntPtr hdc;
        public bool fErase;
        public RECT rcPaint;
        public bool fRestore;
        public bool fIncUpdate;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)]
        public byte[] rgbReserved;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern ushort RegisterClass(ref WNDCLASS wc);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr CreateWindowEx(int exStyle, string cls, string title, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int cmd);
    [DllImport("user32.dll")] private static extern bool UpdateWindow(IntPtr hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetMessage(out MSG msg, IntPtr hwnd, uint min, uint max);
    [DllImport("user32.dll")] private static extern bool TranslateMessage(ref MSG msg);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr DispatchMessage(ref MSG msg);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr DefWindowProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern void PostQuitMessage(int code);
    [DllImport("user32.dll")] private static extern IntPtr BeginPaint(IntPtr hwnd, out PAINTSTRUCT ps);
    [DllImport("user32.dll")] private static extern bool EndPaint(IntPtr hwnd, ref PAINTSTRUCT ps);
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr hwnd, out RECT rect);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] private static extern bool SetProcessDPIAware();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int DrawText(IntPtr hdc, string text, int count, ref RECT rect, uint format);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr LoadCursor(IntPtr instance, int name);
    [DllImport("user32.dll")] private static extern IntPtr GetSysColorBrush(int index);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? name);
    [DllImport("gdi32.dll")] private static extern int SetBkMode(IntPtr hdc, int mode);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr CreateFont(int h, int w, int esc, int orient, int weight, uint italic, uint underline, uint strike, uint charset, uint outPrec, uint clipPrec, uint quality, uint pitch, string face);
}
