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
internal sealed class WindowChrome
{
    private const int DwmwaBorderColor = 34;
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

    private void Update()
    {
        var maximized = _appWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Maximized };
        if (_borderHidden == maximized)
        {
            return;
        }

        _borderHidden = maximized;
        var color = maximized ? DwmwaColorNone : DwmwaColorDefault;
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
}
