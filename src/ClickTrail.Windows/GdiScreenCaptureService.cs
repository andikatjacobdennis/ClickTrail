using System.Runtime.InteropServices;
using ClickTrail.Core.Imaging;
using ClickTrail.Core.Model;
using ClickTrail.Core.Recording;
using static ClickTrail.Windows.Interop.NativeMethods;

namespace ClickTrail.Windows;

/// <summary>
/// GDI screen capture in physical pixels. The process is per-monitor DPI aware (V2), so monitor rectangles and
/// BitBlt coordinates are physical virtual-desktop pixels, including negative coordinates. Captures are
/// refused (with an explanation) while a secure desktop such as a UAC prompt or the lock screen is active.
/// </summary>
public sealed class GdiScreenCaptureService : IScreenCaptureService
{
    public CaptureResult CaptureMonitorAt(PixelPoint point)
    {
        var monitor = MonitorFromPoint(new POINT { X = point.X, Y = point.Y }, MONITOR_DEFAULTTONEAREST);
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info))
            return CaptureResult.Failed("the display could not be identified");
        var r = info.rcMonitor;
        var result = CaptureRect(new PixelRect(r.Left, r.Top, r.Width, r.Height));
        if (result.Frame is { } f && GetDpiForMonitor(monitor, 0, out var dpi, out _) == 0) f.Scale = dpi / 96.0;
        return result;
    }

    public IReadOnlyList<CaptureResult> CaptureAllMonitors() =>
        DisplayInfo.GetMonitors().Select(m =>
        {
            var r = CaptureRect(m.Bounds);
            if (r.Frame is { } f) f.Scale = m.Scale;
            return r;
        }).ToList();

    public IReadOnlyList<PixelRect> GetMonitorBounds() => DisplayInfo.GetMonitors().Select(m => m.Bounds).ToList();

    public PixelPoint? GetCursorPosition() => DisplayInfo.GetCursorPosition();

    public static bool IsInputDesktopAccessible()
    {
        var desktop = OpenInputDesktop(0, false, DESKTOP_SWITCHDESKTOP);
        if (desktop == IntPtr.Zero) return false;
        CloseDesktop(desktop);
        return true;
    }

    public CaptureResult CaptureRect(PixelRect rect)
    {
        if (rect.IsEmpty) return CaptureResult.Failed("the capture area is empty");
        if (!IsInputDesktopAccessible())
            return CaptureResult.Failed("a secure desktop (for example a User Account Control prompt or the lock screen) was active");

        IntPtr screen = IntPtr.Zero, memory = IntPtr.Zero, bitmap = IntPtr.Zero, old = IntPtr.Zero;
        try
        {
            screen = GetDC(IntPtr.Zero);
            if (screen == IntPtr.Zero) return CaptureResult.Failed("the screen device context is unavailable");
            memory = CreateCompatibleDC(screen);
            var header = new BITMAPINFOHEADER
            {
                biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                biWidth = rect.Width,
                biHeight = -rect.Height, // top-down
                biPlanes = 1,
                biBitCount = 32,
            };
            bitmap = CreateDIBSection(screen, ref header, 0, out var bits, IntPtr.Zero, 0);
            if (bitmap == IntPtr.Zero || bits == IntPtr.Zero)
                return CaptureResult.Failed("not enough memory to capture the screen");
            old = SelectObject(memory, bitmap);
            if (!BitBlt(memory, 0, 0, rect.Width, rect.Height, screen, rect.X, rect.Y, SRCCOPY | CAPTUREBLT))
                return CaptureResult.Failed($"the screen could not be read (system error {Marshal.GetLastWin32Error()})");

            var frame = CapturedFrame.Allocate(rect);
            Marshal.Copy(bits, frame.Pixels, 0, frame.Stride * frame.Height);
            return new CaptureResult(frame, null);
        }
        finally
        {
            if (old != IntPtr.Zero) SelectObject(memory, old);
            if (bitmap != IntPtr.Zero) DeleteObject(bitmap);
            if (memory != IntPtr.Zero) DeleteDC(memory);
            if (screen != IntPtr.Zero) ReleaseDC(IntPtr.Zero, screen);
        }
    }
}
