using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using WinRT.Interop;

namespace BatchMuxer.App;

/// <summary>
/// Standard title bar. On mixed-DPI setups Windows draws a thin strip across the top of a window
/// maximized on the lower-scale monitor. For a standard title bar the fix is only to hide the DWM
/// border while maximized (do not touch WM_NCCALCSIZE, or the caption disappears).
/// </summary>
internal sealed partial class WindowChrome
{
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaBorderColor = 34;
    private const int DwmwaCaptionColor = 35;
    private const int DwmwaTextColor = 36;
    private const uint DwmwaColorNone = 0xFFFFFFFE;
    private const uint DwmwaColorDefault = 0xFFFFFFFF;
    private const uint WmSize = 0x0005;
    private const uint WmDpiChanged = 0x02E0;
    private const int SizeMaximized = 2;
    private const int SizeRestored = 0;
    private static readonly UIntPtr SubclassId = 1;

    private readonly IntPtr _hwnd;
    private readonly AppWindow _appWindow;
    private readonly SubclassProc _proc;
    private bool? _borderHidden;
    private bool? _darkTitleBar;

    private WindowChrome(IntPtr hwnd, AppWindow appWindow)
    {
        _hwnd = hwnd;
        _appWindow = appWindow;
        _proc = SubclassCallback;
    }

    public static WindowChrome Attach(Window window)
    {
        var hwnd = WindowNative.GetWindowHandle(window);
        var appWindow = AppWindow.GetFromWindowId(Win32Interop.GetWindowIdFromWindow(hwnd));
        var chrome = new WindowChrome(hwnd, appWindow);
        SetWindowSubclass(hwnd, chrome._proc, SubclassId, UIntPtr.Zero);
        chrome.Update();
        return chrome;
    }

    public IntPtr Handle => _hwnd;

    public AppWindow Window => _appWindow;

    /// <summary>Makes the standard Win32 title bar dark or light to match the app theme.</summary>
    public void SetTitleBarDark(bool dark)
    {
        if (_darkTitleBar == dark)
        {
            PaintCustomTitle(dark);
            return;
        }

        _darkTitleBar = dark;
        var useDark = dark ? 1 : 0;
        _ = DwmSetWindowAttribute(_hwnd, DwmwaUseImmersiveDarkMode, ref useDark, sizeof(int));
        var barColor = AppAccent.TitleBarColor(dark);
        uint caption = (uint)(barColor.R | (barColor.G << 8) | (barColor.B << 16));
        uint text = dark ? 0x00FFFFFFu : 0x00000000u;
        _ = DwmSetWindowAttribute(_hwnd, DwmwaCaptionColor, ref caption, sizeof(uint));
        _ = DwmSetWindowAttribute(_hwnd, DwmwaTextColor, ref text, sizeof(uint));
        _borderHidden = null;
        Update();

        try
        {
            if (AppWindowTitleBar.IsCustomizationSupported())
            {
                var bar = _appWindow.TitleBar;
                Windows.UI.Color background = barColor;
                Windows.UI.Color foreground = dark ? Colors.White : Colors.Black;
                var hoverChannel = (byte)Math.Max(0, barColor.R - 16);
                Windows.UI.Color hover = dark
                    ? Windows.UI.Color.FromArgb(255, 56, 56, 56)
                    : Windows.UI.Color.FromArgb(255, hoverChannel, hoverChannel, hoverChannel);
                bar.BackgroundColor = background;
                bar.ForegroundColor = foreground;
                bar.InactiveBackgroundColor = background;
                bar.InactiveForegroundColor = foreground;
                bar.ButtonBackgroundColor = background;
                bar.ButtonForegroundColor = foreground;
                bar.ButtonInactiveBackgroundColor = background;
                bar.ButtonInactiveForegroundColor = foreground;
                bar.ButtonHoverBackgroundColor = hover;
                bar.ButtonHoverForegroundColor = foreground;
                bar.ButtonPressedBackgroundColor = hover;
                bar.ButtonPressedForegroundColor = foreground;
            }
        }
        catch (Exception ex) when (ex is NotSupportedException or System.Runtime.InteropServices.COMException or InvalidOperationException)
        {
            // Caption colors are optional; the DWM attribute above already set the dark/light title bar.
        }

        PaintCustomTitle(dark);

        // Repaint the non-client area so the change shows immediately.
        _ = RedrawWindow(_hwnd, IntPtr.Zero, IntPtr.Zero, RdwInvalidate | RdwFrame);
    }

    private void Update()
    {
        var maximized = _appWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Maximized };
        if (_borderHidden == maximized)
        {
            return;
        }

        _borderHidden = maximized;
        var color = maximized ? DwmwaColorNone : DwmwaColorDefault;
        if (!maximized)
        {
            var border = AppAccent.BorderColor(_darkTitleBar == true);
            color = (uint)(border.R | (border.G << 8) | (border.B << 16));
        }
        _ = DwmSetWindowAttribute(_hwnd, DwmwaBorderColor, ref color, sizeof(uint));
    }

    private IntPtr SubclassCallback(IntPtr hWnd, uint msg, UIntPtr wParam, IntPtr lParam, UIntPtr id, UIntPtr refData)
    {
        var result = DefSubclassProc(hWnd, msg, wParam, lParam);
        if (msg == WmSize)
        {
            var kind = (int)wParam.ToUInt64();
            if (kind is SizeMaximized or SizeRestored)
            {
                Update();
            }
        }
        else if (msg == WmDpiChanged)
        {
            _borderHidden = null;
            Update();
        }

        return result;
    }

    private delegate IntPtr SubclassProc(IntPtr hWnd, uint msg, UIntPtr wParam, IntPtr lParam, UIntPtr id, UIntPtr refData);

    [DllImport("comctl32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowSubclass(IntPtr hWnd, SubclassProc callback, UIntPtr id, UIntPtr refData);

    [DllImport("comctl32.dll")]
    private static extern IntPtr DefSubclassProc(IntPtr hWnd, uint msg, UIntPtr wParam, IntPtr lParam);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref uint value, int size);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    private const uint RdwInvalidate = 0x0001;
    private const uint RdwFrame = 0x0400;

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RedrawWindow(IntPtr hwnd, IntPtr updateRect, IntPtr updateRegion, uint flags);
}
