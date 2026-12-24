using System.Runtime.InteropServices;
using ClickTrail.Core.Model;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>Where the pointer is, how it looks and which buttons are held, from the system. It only looks: nothing is hooked or changed.</summary>
public sealed class PointerReader : IPointerReader, IDisposable
{
    /// <summary>The system's own pointers, by the numbers they are loaded with. A program's own pointer counts as an arrow.</summary>
    private static readonly (int Number, PointerShape Shape)[] Known =
    {
        (32512, PointerShape.Arrow), (32649, PointerShape.Hand), (32513, PointerShape.Beam), (32515, PointerShape.Cross), (32644, PointerShape.SizeWide), (32645, PointerShape.SizeTall),
        (32642, PointerShape.SizeFalling), (32643, PointerShape.SizeRising), (32646, PointerShape.Move), (32514, PointerShape.Wait), (32650, PointerShape.Busy), (32648, PointerShape.Forbidden),
        (32651, PointerShape.Help), (32631, PointerShape.Pen), (32516, PointerShape.Up),
    };

    private readonly Dictionary<IntPtr, PointerShape> _shapes = new();
    private readonly IntPtr _timer = CreateWaitableTimerExW(IntPtr.Zero, IntPtr.Zero, 2, 0x1F0003);   // exact to about half a millisecond; none on older systems

    public PointerReader()
    {
        foreach (var (number, shape) in Known)
            if (LoadCursorW(IntPtr.Zero, (IntPtr)number) is var handle && handle != IntPtr.Zero) _shapes.TryAdd(handle, shape);
    }

    public PointerReading? Read()
    {
        var info = new CursorInfo { Size = Marshal.SizeOf<CursorInfo>() };
        if (!GetCursorInfo(ref info)) return null;
        // The buttons as the hand has them; for a left-handed mouse the two are changed round, as they are for programs.
        bool Down(int key) => (GetAsyncKeyState(key) & 0x8000) != 0;
        bool changed = GetSystemMetrics(23) != 0, first = Down(1), second = Down(2);
        return new(new PixelPoint(info.X, info.Y), (info.Flags & 1) == 0 || info.Handle == IntPtr.Zero ? PointerShape.Hidden : ShapeOf(info.Handle),
            changed ? second : first, changed ? first : second, Down(4));
    }

    internal PointerShape ShapeOf(IntPtr handle) => _shapes.GetValueOrDefault(handle, PointerShape.Arrow);
    internal static IntPtr HandleOf(int number) => LoadCursorW(IntPtr.Zero, (IntPtr)number);

    public void WaitUntil(long ticks)
    {
        double left = TrackClock.Seconds(ticks - TrackClock.Now);
        if (left <= 0) return;
        long due = -(long)(left * 1e7);   // below 0: from now on
        if (_timer != IntPtr.Zero && SetWaitableTimer(_timer, ref due, 0, IntPtr.Zero, IntPtr.Zero, false)) WaitForSingleObject(_timer, 1000);
        else Thread.Sleep(Math.Max(1, (int)(left * 1000)));
    }

    public void Dispose() { if (_timer != IntPtr.Zero) CloseHandle(_timer); }

    [StructLayout(LayoutKind.Sequential)] private struct CursorInfo { public int Size, Flags; public IntPtr Handle; public int X, Y; }
    [DllImport("user32.dll")] private static extern bool GetCursorInfo(ref CursorInfo info);
    [DllImport("user32.dll")] private static extern IntPtr LoadCursorW(IntPtr module, IntPtr number);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int what);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr CreateWaitableTimerExW(IntPtr security, IntPtr name, uint flags, uint access);
    [DllImport("kernel32.dll")] private static extern bool SetWaitableTimer(IntPtr timer, ref long due, int period, IntPtr done, IntPtr with, bool wake);
    [DllImport("kernel32.dll")] private static extern uint WaitForSingleObject(IntPtr handle, uint most);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
}
