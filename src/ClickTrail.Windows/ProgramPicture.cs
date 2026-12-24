using System.Runtime.InteropServices;
using ClickTrail.Core.Model;
using ClickTrail.Core.Video;
using ClickTrail.Windows.Interop;
using static ClickTrail.Windows.Interop.NativeMethods;
using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Windows;

/// <summary>
/// The pictures of a screen video that shows one program: its window that is used, with the menus and dialogs that belong to it,
/// wherever it is and whatever lies over it.
/// </summary>
/// <remarks>
/// A window that is moved is followed. One that changes its size is fitted into the size it had at the start. When another window of
/// the program is used, that one is shown. While the window is minimized, and after it was closed, its last picture stays until
/// the program shows a window again. Where the system cannot capture a window, its place on the screen is recorded instead,
/// with whatever lies over it, and <see cref="Notice"/> says so.
/// </remarks>
internal sealed unsafe class ProgramPicture : IDisposable
{
    private readonly string _program;
    private readonly Func<IReadOnlyList<ProgramWindow>> _windows;
    private readonly bool _pointer, _own;
    private readonly Func<WindowCaptures> _make;
    private readonly Dictionary<IntPtr, WindowCaptures.Window> _open = new();
    private readonly Canvas _frame;
    private readonly (int X, int Y, int Width, int Height) _inFrame;
    private WindowCaptures? _captures;
    private Canvas? _scene;
    private byte[]? _last;
    private List<(IntPtr, long, int, int)> _drawn = new();
    private (IntPtr, int, int) _pointerDrawn;
    private long _again;
    private IntPtr _main;
    private volatile IntPtr[] _shown = Array.Empty<IntPtr>();
    private volatile string? _notice;

    /// <param name="windows">The program's windows from front to back (tests give their own).</param>
    /// <param name="capture">False: as on a system that cannot capture windows.</param>
    /// <param name="captures">How windows are captured (tests give a way that never gets an answer from the system).</param>
    public ProgramPicture(string program, VideoOptions options, Func<IReadOnlyList<ProgramWindow>>? windows = null, bool? capture = null, Func<WindowCaptures>? captures = null)
    {
        _program = program;
        _make = captures ?? (() => new WindowCaptures());
        _windows = windows ?? (() => RunningPrograms.Windows(program));
        _pointer = options.Pointer == VideoPointer.InPicture;
        _own = options.Pointer == VideoPointer.Apart;
        if (capture ?? WindowCaptures.Supported)
        {
            try { _captures = _make(); }
            catch (Exception ex) when (ex is COMException or InvalidCastException or DllNotFoundException) { }
        }
        CanCapture = _captures is not null;
        _main = Main(_windows());
        // Before the program has a window: the size of the screen.
        var first = _main != IntPtr.Zero && RunningPrograms.Bounds(_main) is { IsEmpty: false } b ? (b.Width, b.Height) : (GetSystemMetrics(0), GetSystemMetrics(1));
        var video = ScreenVideoSize.Of(first.Item1, first.Item2, options);
        Area = _own ? first : video;
        _inFrame = ScreenVideoSize.Fit(Area.Width, Area.Height, video.Width, video.Height);
        _frame = new Canvas(video.Width, video.Height, topFirst: false);
    }

    /// <summary>The size of what is recorded, in which places are told.</summary>
    public (int Width, int Height) Area { get; }
    public (int Width, int Height) Video => (_frame.Width, _frame.Height);
    public string? Notice => _notice;
    /// <summary>The system captures windows; false when the screen is copied where the window is.</summary>
    public bool CanCapture { get; }

    /// <summary>The window to show: the one that is used now, else the one shown until now, else the first that stands by itself.</summary>
    private IntPtr Main(IReadOnlyList<ProgramWindow> windows)
    {
        IntPtr MainOf(ProgramWindow w) => windows.Any(o => o.Handle == w.Main) ? w.Main : w.Stands ? w.Handle : IntPtr.Zero;
        var active = GetForegroundWindow();
        foreach (var w in windows) if (w.Handle == active && MainOf(w) is var used && used != IntPtr.Zero) return used;
        if (windows.Any(w => w.Handle == _main)) return _main;
        foreach (bool above in new[] { false, true })   // windows that are kept above all others come last: small tools, mostly
            foreach (var w in windows)
                if (w.Stands && w.Above == above) return MainOf(w);
        return IntPtr.Zero;
    }

    /// <summary>The next picture: blue, green, red and one more byte for each dot, the bottom row first.</summary>
    public byte[] Grab()
    {
        var windows = _windows();
        var main = Main(windows);
        var parts = new List<(ProgramWindow Window, WindowCaptures.Window? Picture)>();
        if (main != IntPtr.Zero)
        {
            _main = main;
            int at = 0;
            while (windows[at].Handle != main) at++;
            var place = windows[at].Bounds;
            parts.Add((windows[at], Captured(main)));
            // Its dialogs and menus, from back to front.
            if (_captures is not null)
                for (int k = at - 1; k >= 0; k--)
                    if (windows[k].Main == main || !windows[k].Stands && Meet(windows[k].Bounds, place)) parts.Add((windows[k], Captured(windows[k].Handle)));
        }
        foreach (var gone in _open.Keys.Where(h => !parts.Any(p => p.Window.Handle == h) && (parts.Count > 0 || !IsWindow(h))).ToList())
        {
            _open[gone].Dispose();
            _open.Remove(gone);
        }
        _shown = parts.Select(p => p.Window.Handle).ToArray();
        Say(parts.Count > 0, parts.Count > 0 && parts[0].Picture is null);
        bool changed;
        try { changed = Compose(parts); }
        catch (Exception ex) when (ex is COMException or InvalidOperationException) { changed = false; Reset(); }
        var pointer = _pointer ? Pointer() : default;
        if (_last is not null && !changed && pointer == _pointerDrawn) return _last;
        _pointerDrawn = pointer;

        PatBlt(_frame.Dc, 0, 0, _frame.Width, _frame.Height, 0x42);   // black
        if (_scene is not null)
        {
            var (x, y, w, h) = InFrame(_scene.Width, _scene.Height);
            StretchBlt(_frame.Dc, x, y, w, h, _scene.Dc, 0, 0, _scene.Width, _scene.Height, 0x00CC0020);
            if (pointer.Item1 != IntPtr.Zero) ScreenPointer.Draw(_frame.Dc, pointer.Item1, pointer.Item2, pointer.Item3, w / (double)_scene.Width);
        }
        GdiFlush();
        return _last = _frame.Bytes();
    }

    /// <summary>A window's own content. Null where the system cannot capture it, or does not answer.</summary>
    private WindowCaptures.Window? Captured(IntPtr window)
    {
        if (_captures is null) return null;
        if (!_open.TryGetValue(window, out var picture)) _open[window] = picture = _captures.Open(window);
        return picture.Failed ? null : picture;
    }

    /// <summary>The graphics were lost (a new driver, a computer that slept): everything is made anew, at most once in two seconds.</summary>
    private void Reset()
    {
        if (TrackClock.Seconds(TrackClock.Now - _again) < 2) return;
        _again = TrackClock.Now;
        foreach (var w in _open.Values) w.Dispose();
        _open.Clear();
        _captures?.Dispose();
        try { _captures = _make(); }
        catch (Exception ex) when (ex is COMException or InvalidCastException) { _captures = null; }
    }

    /// <summary>Puts the window and what belongs to it together, in its own size. Returns whether that is another picture than the last one.</summary>
    private bool Compose(List<(ProgramWindow Window, WindowCaptures.Window? Picture)> parts)
    {
        if (parts.Count == 0) return false;
        var (first, picture) = parts[0];
        if (picture is null)
        {
            Scene(first.Bounds.Width, first.Bounds.Height);
            var screen = GetDC(IntPtr.Zero);
            try { BitBlt(_scene!.Dc, 0, 0, _scene.Width, _scene.Height, screen, first.Bounds.X, first.Bounds.Y, 0x40CC0020u); }
            finally { ReleaseDC(IntPtr.Zero, screen); }
            GdiFlush();
            return true;
        }
        if (picture.Width == 0) return false;   // the first picture is on its way
        var now = parts.Select(p => (p.Window.Handle, p.Picture?.Number ?? 0, p.Window.Bounds.X - first.Bounds.X, p.Window.Bounds.Y - first.Bounds.Y)).ToList();
        if (_scene is not null && now.SequenceEqual(_drawn)) return false;
        picture.Read((pixels, stride, width, height) =>
        {
            Scene(width, height);
            for (int y = 0; y < height; y++) Buffer.MemoryCopy(pixels + (long)y * stride, _scene!.Row(y), width * 4L, width * 4L);
        });
        for (int k = 1; k < parts.Count; k++)
        {
            var (_, _, x, y) = now[k];
            parts[k].Picture?.Read((pixels, stride, width, height) => _scene!.Lay(pixels, stride, width, height, x, y));
        }
        _drawn = now;
        return true;
    }

    private void Scene(int width, int height)
    {
        if (_scene is { } s && s.Width == width && s.Height == height) return;
        _scene?.Dispose();
        _scene = null;
        _scene = new Canvas(width, height, topFirst: true);
    }

    /// <summary>
    /// Where a window of this size is in the area: in the middle, as large as the area allows. In a video of the window's own size it
    /// is never drawn larger than it is, which would only blur it.
    /// </summary>
    private (double X, double Y, double Scale) InArea(int width, int height)
    {
        double scale = Math.Min(Area.Width / (double)width, Area.Height / (double)height);
        if (_own) scale = Math.Min(1, scale);
        double x = (Area.Width - width * scale) / 2, y = (Area.Height - height * scale) / 2;
        return scale == 1 ? (Math.Floor(x), Math.Floor(y), 1) : (x, y, scale);
    }

    private (int X, int Y, int Width, int Height) InFrame(int width, int height)
    {
        var (x, y, scale) = InArea(width, height);
        double sx = _inFrame.Width / (double)Area.Width, sy = _inFrame.Height / (double)Area.Height;
        return ((int)Math.Round(_inFrame.X + x * sx), (int)Math.Round(_inFrame.Y + y * sy), Math.Max(1, (int)Math.Round(width * scale * sx)), Math.Max(1, (int)Math.Round(height * scale * sy)));
    }

    /// <summary>Where a place of the screen is in the area. Can be asked from any thread, and after the recording ended.</summary>
    public AreaPlace? PlaceOf(PixelPoint screen)
    {
        var main = _main;
        if (main == IntPtr.Zero || IsIconic(main) || RunningPrograms.Bounds(main) is not { IsEmpty: false } b) return null;
        var (x, y, scale) = InArea(b.Width, b.Height);
        bool inside = screen.X >= b.X && screen.Y >= b.Y && screen.X < b.X + b.Width && screen.Y < b.Y + b.Height;
        return new(x + (screen.X - b.X) * scale, y + (screen.Y - b.Y) * scale, inside && Seen(screen));
    }

    /// <summary>What the pointer is on is one of the windows in the picture, and not another program's that lies over them.</summary>
    private bool Seen(PixelPoint screen)
    {
        var top = GetAncestor(WindowFromPoint(new POINT { X = screen.X, Y = screen.Y }), 2);
        return Array.IndexOf(_shown, top) >= 0;
    }

    private (IntPtr, int, int) Pointer()
    {
        if (!ScreenPointer.Where(out var handle, out int px, out int py) || PlaceOf(new PixelPoint(px, py)) is not { Seen: true } p) return default;
        return (handle, (int)Math.Round(_inFrame.X + p.X * _inFrame.Width / Area.Width), (int)Math.Round(_inFrame.Y + p.Y * _inFrame.Height / Area.Height));
    }

    private void Say(bool there, bool copied)
    {
        _notice = there ? !copied ? null : T("This system cannot record a window by itself: what lies over it is in the video too.")
            : _main == IntPtr.Zero ? T($"Waiting for a window of {_program}. Until it opens, the video is black.")
            : IsWindow(_main) ? T("The recorded window is minimized. The video shows its last picture.")
            : T($"The recorded window was closed. The video shows its last picture until {_program} opens another one.");
    }

    private static bool Meet(PixelRect a, PixelRect b) => a.X < b.X + b.Width && b.X < a.X + a.Width && a.Y < b.Y + b.Height && b.Y < a.Y + a.Height;

    public void Dispose()
    {
        foreach (var w in _open.Values) w.Dispose();
        _open.Clear();
        _captures?.Dispose();
        _captures = null;
        _scene?.Dispose();
        _frame.Dispose();
    }

    /// <summary>A picture in memory that the system can draw into.</summary>
    private sealed class Canvas : IDisposable
    {
        private readonly IntPtr _bitmap, _old, _bits;

        public Canvas(int width, int height, bool topFirst)
        {
            (Width, Height) = (width, height);
            Dc = CreateCompatibleDC(IntPtr.Zero);
            var info = new BITMAPINFOHEADER { biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(), biWidth = width, biHeight = topFirst ? -height : height, biPlanes = 1, biBitCount = 32 };
            _bitmap = CreateDIBSection(IntPtr.Zero, ref info, 0, out _bits, IntPtr.Zero, 0);
            if (_bitmap == IntPtr.Zero) { DeleteDC(Dc); throw new InvalidOperationException(T("Not enough memory for the video frame.")); }
            _old = SelectObject(Dc, _bitmap);
            SetStretchBltMode(Dc, 4);
            SetBrushOrgEx(Dc, 0, 0, IntPtr.Zero);
        }

        public IntPtr Dc { get; }
        public int Width { get; }
        public int Height { get; }
        public byte* Row(int y) => (byte*)_bits + (long)y * Width * 4;

        public byte[] Bytes()
        {
            var all = GC.AllocateUninitializedArray<byte>(Width * Height * 4);
            Marshal.Copy(_bits, all, 0, all.Length);
            return all;
        }

        /// <summary>Lays a picture over this one (whose top row is first), with its see-through parts.</summary>
        public void Lay(byte* pixels, int stride, int width, int height, int atX, int atY)
        {
            int x0 = Math.Max(0, -atX), x1 = Math.Min(width, Width - atX);
            for (int y = Math.Max(0, -atY); y < Math.Min(height, Height - atY); y++)
            {
                byte* from = pixels + (long)y * stride, to = Row(atY + y) + atX * 4L;
                for (int x = x0; x < x1; x++)
                {
                    int solid = from[x * 4 + 3];
                    if (solid == 255) { ((uint*)to)[x] = ((uint*)from)[x]; continue; }
                    if (solid == 0) continue;
                    for (int c = 0; c < 3; c++) to[x * 4 + c] = (byte)Math.Min(255, from[x * 4 + c] + (to[x * 4 + c] * (255 - solid) + 127) / 255);
                }
            }
        }

        public void Dispose()
        {
            SelectObject(Dc, _old);
            DeleteObject(_bitmap);
            DeleteDC(Dc);
        }
    }

    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("gdi32.dll")] private static extern int SetStretchBltMode(IntPtr dc, int mode);
    [DllImport("gdi32.dll")] private static extern bool SetBrushOrgEx(IntPtr dc, int x, int y, IntPtr old);
    [DllImport("gdi32.dll")] private static extern bool PatBlt(IntPtr dc, int x, int y, int w, int h, int rop);
    [DllImport("gdi32.dll")] private static extern bool StretchBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, int sw, int sh, int rop);
    [DllImport("gdi32.dll")] private static extern bool GdiFlush();
}

/// <summary>The system's pointer, drawn into a picture.</summary>
internal static class ScreenPointer
{
    /// <summary>Which pointer is shown, and where on the screen. False while it is hidden.</summary>
    public static bool Where(out IntPtr handle, out int x, out int y)
    {
        var info = new CursorInfo { Size = Marshal.SizeOf<CursorInfo>() };
        bool there = GetCursorInfo(ref info) && (info.Flags & 1) != 0 && info.Handle != IntPtr.Zero;
        (handle, x, y) = there ? (info.Handle, info.X, info.Y) : default;
        return there;
    }

    /// <summary>Draws it with its tip at a place of the picture.</summary>
    public static void Draw(IntPtr dc, IntPtr handle, int x, int y, double scale)
    {
        if (!GetIconInfo(handle, out var icon)) return;
        int size = Math.Max(16, (int)Math.Round(32 * scale));
        DrawIconEx(dc, x - (int)Math.Round(icon.X * scale), y - (int)Math.Round(icon.Y * scale), handle, size, size, 0, IntPtr.Zero, 3);
        if (icon.Colour != IntPtr.Zero) DeleteObject(icon.Colour);
        if (icon.Mask != IntPtr.Zero) DeleteObject(icon.Mask);
    }

    [StructLayout(LayoutKind.Sequential)] private struct CursorInfo { public int Size, Flags; public IntPtr Handle; public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct IconInfo { public int IsIcon, X, Y; public IntPtr Mask, Colour; }
    [DllImport("user32.dll")] private static extern bool GetCursorInfo(ref CursorInfo info);
    [DllImport("user32.dll")] private static extern bool GetIconInfo(IntPtr icon, out IconInfo info);
    [DllImport("user32.dll")] private static extern bool DrawIconEx(IntPtr dc, int x, int y, IntPtr icon, int w, int h, int step, IntPtr brush, int flags);
}
