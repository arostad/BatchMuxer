using System.Runtime.InteropServices;
using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;

namespace BatchMuxer.App;

/// <summary>
/// Windows desktop notifications for unpackaged WinUI 3. Tries Windows App SDK app notifications first,
/// then a Shell_NotifyIcon balloon. Never throws.
/// </summary>
internal static class DesktopNotifier
{
    private static bool _registered;
    private static bool _appNotificationsUnavailable;

    /// <summary>Shows a notification and returns which path worked ("appnotification", "balloon", or "none: ...").</summary>
    public static string Show(string title, string body)
    {
        var first = TryAppNotification(title, body);
        if (first is null)
        {
            return "appnotification";
        }

        var second = TryBalloon(title, body);
        return second is null ? "balloon (appnotification failed: " + first + ")" : $"none: {first}; {second}";
    }

    private static string? TryAppNotification(string title, string body)
    {
        if (_appNotificationsUnavailable)
        {
            return "unavailable earlier";
        }

        try
        {
            if (!AppNotificationManager.IsSupported())
            {
                _appNotificationsUnavailable = true;
                return "not supported";
            }

            if (!_registered)
            {
                AppNotificationManager.Default.Register();
                _registered = true;
            }

            var notification = new AppNotificationBuilder()
                .AddText(title)
                .AddText(body)
                .BuildNotification();
            AppNotificationManager.Default.Show(notification);
            return null;
        }
        catch (Exception ex)
        {
            _appNotificationsUnavailable = true;
            return ex.GetType().Name + ": " + ex.Message;
        }
    }

    private static IntPtr _balloonWindow;
    private static uint _balloonId;

    private static string? TryBalloon(string title, string body)
    {
        try
        {
            if (_balloonWindow == IntPtr.Zero)
            {
                _balloonWindow = CreateWindowEx(0, "STATIC", "BatchMuxerNotify", 0, 0, 0, 0, 0, new IntPtr(HwndMessage), IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            }

            var data = new NotifyIconData
            {
                cbSize = (uint)Marshal.SizeOf<NotifyIconData>(),
                hWnd = _balloonWindow,
                uID = 1,
                uFlags = NifInfo | NifIcon | NifTip,
                hIcon = LoadIcon(IntPtr.Zero, new IntPtr(32512)),
                szTip = "BatchMuxer",
                szInfo = Truncate(body, 255),
                szInfoTitle = Truncate(title, 63),
                dwInfoFlags = NiifWarning,
            };

            if (_balloonId != 0)
            {
                Shell_NotifyIcon(NimModify, ref data);
            }

            if (!Shell_NotifyIcon(_balloonId == 0 ? NimAdd : NimModify, ref data))
            {
                if (!Shell_NotifyIcon(NimAdd, ref data))
                {
                    return "Shell_NotifyIcon failed";
                }
            }

            _balloonId = 1;
            return null;
        }
        catch (Exception ex)
        {
            return ex.GetType().Name + ": " + ex.Message;
        }
    }

    private static string Truncate(string text, int max) => text.Length <= max ? text : text[..(max - 1)] + "…";

    private const int HwndMessage = -3;
    private const uint NimAdd = 0;
    private const uint NimModify = 1;
    private const uint NifIcon = 0x2;
    private const uint NifTip = 0x4;
    private const uint NifInfo = 0x10;
    private const uint NiifWarning = 0x2;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;
        public uint dwState;
        public uint dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string szInfo;
        public uint uVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Shell_NotifyIcon(uint message, ref NotifyIconData data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowEx(int exStyle, string className, string windowName, int style, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

    [DllImport("user32.dll")]
    private static extern IntPtr LoadIcon(IntPtr instance, IntPtr iconName);
}
