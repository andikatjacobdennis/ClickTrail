using static ClickTrail.Windows.Interop.NativeMethods;

namespace ClickTrail.Windows;

/// <summary>Window settings for the live click overlay.</summary>
public static class OverlayInterop
{
    private const int GWL_EXSTYLE = -20;
    private const long WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_LAYERED = 0x80000, WS_EX_NOACTIVATE = 0x08000000;
    private const uint WDA_EXCLUDEFROMCAPTURE = 0x11;

    /// <summary>
    /// Makes a window click-through and non-activating: input passes to the window below, it never takes focus,
    /// it is skipped by WindowFromPoint/UI Automation hit testing (disabled + transparent), and it has no taskbar
    /// or Alt+Tab entry.
    /// </summary>
    public static void MakeClickThrough(IntPtr hwnd)
    {
        long ex = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
        ex |= WS_EX_TRANSPARENT | WS_EX_LAYERED | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW;
        SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr(ex));
        EnableWindow(hwnd, false);
    }

    public static bool IsClickThrough(IntPtr hwnd)
    {
        long ex = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
        return (ex & (WS_EX_TRANSPARENT | WS_EX_NOACTIVATE)) == (WS_EX_TRANSPARENT | WS_EX_NOACTIVATE);
    }

    /// <summary>
    /// Excludes the window from screen capture (Windows 10 version 2004 and later), so live effects can never
    /// appear in recorded screenshots. Returns false when the system does not support it.
    /// </summary>
    public static bool ExcludeFromCapture(IntPtr hwnd) => SetWindowDisplayAffinity(hwnd, WDA_EXCLUDEFROMCAPTURE);

    /// <summary>Makes a window capturable again (undoes <see cref="ExcludeFromCapture"/>).</summary>
    public static bool IncludeInCapture(IntPtr hwnd) => SetWindowDisplayAffinity(hwnd, 0);

    public static double GetScale(IntPtr hwnd)
    {
        uint dpi = GetDpiForWindow(hwnd);
        return dpi == 0 ? 1.0 : dpi / 96.0;
    }
}
