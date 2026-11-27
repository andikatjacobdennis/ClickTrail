using StepsRecorder.Core.Model;
using static StepsRecorder.Windows.Interop.NativeMethods;

namespace StepsRecorder.Windows;

public sealed record MonitorInfo(PixelRect Bounds, PixelRect WorkArea, int Dpi, bool IsPrimary)
{
    public double Scale => Dpi / 96.0;
}

/// <summary>Monitor layout and window placement in physical pixels (never cached: layouts change at runtime).</summary>
public static class DisplayInfo
{
    public static IReadOnlyList<MonitorInfo> GetMonitors()
    {
        var list = new List<MonitorInfo>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr h, IntPtr hdc, ref RECT r, IntPtr d) =>
        {
            var info = new MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<MONITORINFO>() };
            if (GetMonitorInfo(h, ref info))
            {
                uint dpi = 96;
                if (GetDpiForMonitor(h, 0, out var dx, out _) == 0) dpi = dx;
                list.Add(new MonitorInfo(
                    new PixelRect(info.rcMonitor.Left, info.rcMonitor.Top, info.rcMonitor.Width, info.rcMonitor.Height),
                    new PixelRect(info.rcWork.Left, info.rcWork.Top, info.rcWork.Width, info.rcWork.Height),
                    (int)dpi,
                    (info.dwFlags & 1) != 0));
            }
            return true;
        }, IntPtr.Zero);
        return list;
    }

    public static PixelPoint GetCursorPosition() =>
        GetCursorPos(out var p) ? new PixelPoint(p.X, p.Y) : default;

    /// <summary>Moves and sizes a window using physical pixels (avoids DIP rounding across mixed-DPI monitors).</summary>
    public static bool PlaceWindow(IntPtr hwnd, PixelRect bounds) =>
        SetWindowPos(hwnd, IntPtr.Zero, bounds.X, bounds.Y, bounds.Width, bounds.Height, SWP_NOZORDER | SWP_NOACTIVATE);

    public static PixelRect? GetWindowBounds(IntPtr hwnd) =>
        GetWindowRect(hwnd, out var r) ? new PixelRect(r.Left, r.Top, r.Width, r.Height) : null;
}
