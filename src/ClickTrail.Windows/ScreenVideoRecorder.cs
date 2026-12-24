using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using ClickTrail.Core.Model;
using ClickTrail.Core.Recording;
using ClickTrail.Core.Video;
using Windows.Media.Core;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Windows;

/// <summary>
/// Records an area of the screen as an MP4 while steps are recorded. Frames are copied from the screen with GDI,
/// scaled into the chosen size (letterboxed), the pointer drawn in, and handed to the encoder built into Windows as
/// it asks for them, on a fixed frame clock that stops while paused, so the video has no gaps. ClickTrail's own
/// windows set to be left out of capture do not appear. A video of one program is made from its windows alone (see
/// <see cref="ProgramPicture"/>). With the pointer kept apart, it is not drawn, and the video has the size of what is recorded.
/// </summary>
public sealed class ScreenVideoRecorder(IWindowInfoService? windows = null) : IScreenVideoRecorder, IDisposable
{
    private readonly IWindowInfoService _windows = windows ?? new Win32WindowInfoService();
    private readonly object _gate = new();
    private readonly Stopwatch _active = new();
    private readonly ManualResetEventSlim _running = new(true);
    private volatile bool _stopping;
    private Task? _transcode;
    private FileStream? _file;
    private GdiFrameGrabber? _grabber;
    private ProgramPicture? _program;
    private PixelRect _area;
    private int _fps;
    private long _frames;
    private bool _finalSent;
    private TimeSpan _stoppedAt;

    /// <summary>
    /// From Start until StopAsync, even when the encoder has failed on the way: stopping is what lets go of the file
    /// and the screen copy, so it must still be called.
    /// </summary>
    public bool IsRecording => _started;
    private volatile bool _started;
    public double Seconds => _active.Elapsed.TotalSeconds;
    public event EventHandler<Exception>? Failed;
    public IReadOnlyList<string> HiddenPrograms { get; set; } = Array.Empty<string>();

    /// <summary>How a frame is copied from the screen (tests make it fail part way).</summary>
    internal Func<GdiFrameGrabber, byte[]> GrabFrame { get; init; } = g => g.Grab();

    public void Start(string path, PixelRect area, VideoOptions options)
    {
        if (IsRecording) throw new InvalidOperationException(T("A screen video is already being recorded."));
        if (area.IsEmpty) throw new ArgumentException("The area to record is empty.", nameof(area));
        Start(path, options, () =>
        {
            var size = ScreenVideoSize.Of(area.Width, area.Height, options);
            var hidden = HiddenPrograms;
            _grabber = new GdiFrameGrabber(area, size.Width, size.Height, options.Pointer == VideoPointer.InPicture,
                hidden.Count == 0 ? null : () => RecordingScope.Hidden(hidden, area, _windows.VisibleWindows()));
            _area = area;
            return size;
        });
    }

    public bool TryStartProgram(string path, string program, VideoOptions options)
    {
        if (IsRecording) throw new InvalidOperationException(T("A screen video is already being recorded."));
        Start(path, options, () =>
        {
            _program = ProgramOf(program, options);
            return _program.Video;
        });
        return true;
    }

    /// <summary>How a program's windows are found (tests give a window of their own).</summary>
    internal Func<string, VideoOptions, ProgramPicture> ProgramOf { get; init; } = (program, options) => new ProgramPicture(program, options);

    public (int Width, int Height) AreaSize => _program?.Area ?? (_area.Width, _area.Height);
    public string? Notice => _program?.Notice;

    public AreaPlace? PlaceOf(PixelPoint screen)
    {
        if (_program is { } program) return program.PlaceOf(screen);
        var (x, y) = (screen.X - _area.X, screen.Y - _area.Y);
        return _area.IsEmpty ? null : new AreaPlace(x, y, x >= 0 && y >= 0 && x < _area.Width && y < _area.Height);
    }

    /// <param name="picture">Makes what the pictures are taken from, and says how large they are.</param>
    private void Start(string path, VideoOptions options, Func<(int Width, int Height)> picture)
    {
        _fps = options.FramesPerSecond;
        _frames = 0;
        _finalSent = false;
        _stopping = false;
        _running.Set();
        Release();   // anything left from a recording that failed
        // The file first: when it cannot be made, nothing else has been made yet to let go of.
        _file = new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.Read);
        try
        {
            var (width, height) = picture();
            Begin(width, height, options.Quality);
        }
        catch
        {
            Release();
            throw;
        }
        _started = true;
    }

    private void Begin(int width, int height, VideoQuality quality)
    {
        var input = VideoEncodingProperties.CreateUncompressed(MediaEncodingSubtypes.Bgra8, (uint)width, (uint)height);
        input.FrameRate.Numerator = (uint)_fps;
        input.FrameRate.Denominator = 1;
        var source = new MediaStreamSource(new VideoStreamDescriptor(input)) { BufferTime = TimeSpan.Zero, CanSeek = false, IsLive = true };
        source.SampleRequested += OnSampleRequested;

        var profile = MediaEncodingProfile.CreateMp4(VideoEncodingQuality.Auto);
        profile.Audio = null;
        profile.Video.Width = (uint)width;
        profile.Video.Height = (uint)height;
        profile.Video.FrameRate.Numerator = (uint)_fps;
        profile.Video.FrameRate.Denominator = 1;
        profile.Video.Bitrate = (uint)Math.Clamp((long)width * height * _fps * 8 / 100, 1_000_000, 100_000_000);
        // Coded to a quality, as rendered videos are: a still part of the screen stays still, with no shimmer on its edges.
        VideoWriter.ToQuality(profile, quality.Level());

        var output = _file!.AsRandomAccessStream();
        var transcoder = new MediaTranscoder { HardwareAccelerationEnabled = true };
        _active.Restart();
        _transcode = Task.Run(async () =>
        {
            var prepared = await transcoder.PrepareMediaStreamSourceTranscodeAsync(source, output, profile);
            if (!prepared.CanTranscode) throw new InvalidOperationException(T($"The video encoder could not be started ({prepared.FailureReason})."));
            await prepared.TranscodeAsync();
            await output.FlushAsync();
        });
        _transcode.ContinueWith(t => { if (t.Exception?.GetBaseException() is { } ex) Failed?.Invoke(this, ex); },
            TaskContinuationOptions.OnlyOnFaulted);
    }

    /// <summary>Lets go of the file and the screen copy.</summary>
    private void Release()
    {
        _file?.Dispose();
        _file = null;
        lock (_gate)
        {
            _grabber?.Dispose();
            _grabber = null;
            _program?.Dispose();
            _program = null;
        }
    }

    /// <summary>The encoder asks for the next frame: wait for its moment on the active clock, then copy the screen.</summary>
    /// <remarks>
    /// The video follows the active clock: when capturing or encoding falls behind (a busy computer), frames are
    /// skipped rather than played late, so the video always lasts as long as the recording. On stop, one last frame
    /// at the stop moment closes the video at the right length.
    /// </remarks>
    private void OnSampleRequested(MediaStreamSource sender, MediaStreamSourceSampleRequestedEventArgs e)
    {
        var deferral = e.Request.GetDeferral();
        Task.Run(async () =>
        {
            try
            {
                long frameTicks = TimeSpan.TicksPerSecond / _fps;
                long index = _frames;
                var due = TimeSpan.FromTicks(index * frameTicks);
                while (!_stopping && (!_running.IsSet || _active.Elapsed < due))
                {
                    var wait = due - _active.Elapsed;
                    await Task.Delay(_running.IsSet && wait > TimeSpan.Zero ? (wait < TimeSpan.FromMilliseconds(15) ? wait : TimeSpan.FromMilliseconds(15)) : TimeSpan.FromMilliseconds(20));
                }
                if (_stopping)
                {
                    // Close the video at the stop moment with one last frame, then end the stream.
                    var end = TimeSpan.FromTicks(Math.Max(index * frameTicks, _stoppedAt.Ticks - frameTicks));
                    if (_finalSent || _grabber is null && _program is null || end.Ticks < (index - 1) * frameTicks)
                    {
                        e.Request.Sample = null;
                        return;
                    }
                    _finalSent = true;
                    due = end;
                }
                else if (_active.Elapsed - due > TimeSpan.FromTicks(frameTicks * 2))
                {
                    // Behind: jump to the current moment (the frames in between are dropped).
                    index = _active.Elapsed.Ticks / frameTicks;
                    due = TimeSpan.FromTicks(index * frameTicks);
                }
                _frames = index + 1;
                byte[] pixels;
                lock (_gate) pixels = _program?.Grab() ?? GrabFrame(_grabber!);
                var sample = MediaStreamSample.CreateFromBuffer(pixels.AsBuffer(), due);
                sample.Duration = TimeSpan.FromTicks(frameTicks);
                sample.KeyFrame = index % (_fps * 2) == 0;
                e.Request.Sample = sample;
            }
            catch (Exception ex)
            {
                e.Request.Sample = null;
                Failed?.Invoke(this, ex);
            }
            finally
            {
                deferral.Complete();
            }
        });
    }

    public void Pause()
    {
        _active.Stop();
        _running.Reset();
    }

    public void Resume()
    {
        _active.Start();
        _running.Set();
    }

    public async Task<double> StopAsync()
    {
        double seconds = _active.Elapsed.TotalSeconds;
        _stoppedAt = _active.Elapsed;
        _stopping = true;
        _running.Set();
        _active.Stop();
        var transcode = _transcode;
        bool unfinished = false;
        try
        {
            if (transcode is not null) await transcode.ConfigureAwait(false);
        }
        catch (Exception) when (transcode!.IsFaulted)
        {
            // The encoder failed while recording (already said through Failed): the file was never finished and
            // cannot be played, so it is not kept.
            unfinished = true;
        }
        finally
        {
            var path = _file?.Name;
            _transcode = null;
            _started = false;
            Release();
            if (unfinished && path is not null)
                try { File.Delete(path); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return seconds;
    }

    public void Dispose()
    {
        if (IsRecording) StopAsync().GetAwaiter().GetResult();
        Release();
        _running.Dispose();
    }

    /// <summary>Copies an area of the screen into a fixed-size bitmap with GDI (scaled, letterboxed, pointer included).</summary>
    internal sealed class GdiFrameGrabber : IDisposable
    {
        private readonly PixelRect _area;
        private readonly int _width, _height;
        private readonly bool _cursor;
        private readonly IntPtr _memDc, _bitmap, _old, _bits;
        private readonly int _dx, _dy, _dw, _dh;
        private readonly int _bytes;
        private readonly Func<IReadOnlyList<PixelRect>>? _hidden;

        /// <param name="hidden">Says which places of the screen are black right now, in screen pixels.</param>
        public GdiFrameGrabber(PixelRect area, int width, int height, bool cursor, Func<IReadOnlyList<PixelRect>>? hidden = null)
        {
            _hidden = hidden;
            _area = area;
            _width = width;
            _height = height;
            _cursor = cursor;
            (_dx, _dy, _dw, _dh) = ScreenVideoSize.Fit(area.Width, area.Height, width, height);
            var screen = GetDC(IntPtr.Zero);
            try
            {
                _memDc = CreateCompatibleDC(screen);
                // Positive height: rows bottom first, which is also the order the encoder reads raw RGB in.
                var info = new BITMAPINFOHEADER { biSize = 40, biWidth = width, biHeight = height, biPlanes = 1, biBitCount = 32 };
                _bitmap = CreateDIBSection(screen, ref info, 0, out _bits, IntPtr.Zero, 0);
                if (_bitmap == IntPtr.Zero) throw new InvalidOperationException(T("Not enough memory for the video frame."));
                _old = SelectObject(_memDc, _bitmap);
            }
            finally
            {
                ReleaseDC(IntPtr.Zero, screen);
            }
            SetStretchBltMode(_memDc, HALFTONE);
            SetBrushOrgEx(_memDc, 0, 0, IntPtr.Zero);
            _bytes = width * height * 4;
        }

        /// <summary>The places that are black. When that cannot be told, all of the picture is.</summary>
        private IReadOnlyList<PixelRect> HiddenNow()
        {
            try { return _hidden!(); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { return new[] { _area }; }
        }

        private void Cover(IReadOnlyList<PixelRect> places)
        {
            // A smaller picture mixes neighbouring pixels: one more on each side.
            int more = _dw == _area.Width && _dh == _area.Height ? 0 : 1;
            foreach (var place in places)
            {
                var p = RecordingScope.OnPicture(place, _area, _dw, _dh);
                if (!p.IsEmpty) PatBlt(_memDc, _dx + p.X - more, _dy + p.Y - more, p.Width + 2 * more, p.Height + 2 * more, BLACKNESS);
            }
        }

        public byte[] Grab()
        {
            // Asked before and after the copy: a window that moves, opens or closes in between is covered in both places.
            var before = _hidden is null ? null : HiddenNow();
            PatBlt(_memDc, 0, 0, _width, _height, BLACKNESS);
            var screen = GetDC(IntPtr.Zero);
            try
            {
                StretchBlt(_memDc, _dx, _dy, _dw, _dh, screen, _area.X, _area.Y, _area.Width, _area.Height, SRCCOPY | CAPTUREBLT);
            }
            finally
            {
                ReleaseDC(IntPtr.Zero, screen);
            }
            if (before is not null) { Cover(before); Cover(HiddenNow()); }
            if (_cursor) DrawCursor();
            // Straight from the screen's pixels into the frame handed out: one copy, not two.
            var frame = GC.AllocateUninitializedArray<byte>(_bytes);
            Marshal.Copy(_bits, frame, 0, _bytes);
            return frame;
        }

        private void DrawCursor()
        {
            var info = new CURSORINFO { cbSize = Marshal.SizeOf<CURSORINFO>() };
            if (!GetCursorInfo(ref info) || (info.flags & CURSOR_SHOWING) == 0 || info.hCursor == IntPtr.Zero) return;
            if (!GetIconInfo(info.hCursor, out var icon)) return;
            try
            {
                double s = _dw / (double)_area.Width;
                int size = Math.Max(16, (int)Math.Round(32 * s));
                int x = _dx + (int)Math.Round((info.ptScreenPos.X - _area.X - icon.xHotspot) * s);
                int y = _dy + (int)Math.Round((info.ptScreenPos.Y - _area.Y - icon.yHotspot) * s);
                DrawIconEx(_memDc, x, y, info.hCursor, size, size, 0, IntPtr.Zero, DI_NORMAL);
            }
            finally
            {
                if (icon.hbmColor != IntPtr.Zero) DeleteObject(icon.hbmColor);
                if (icon.hbmMask != IntPtr.Zero) DeleteObject(icon.hbmMask);
            }
        }

        public void Dispose()
        {
            SelectObject(_memDc, _old);
            DeleteObject(_bitmap);
            DeleteDC(_memDc);
        }

        private const int HALFTONE = 4, SRCCOPY = 0x00CC0020, CAPTUREBLT = 0x40000000, BLACKNESS = 0x00000042;
        private const int CURSOR_SHOWING = 1, DI_NORMAL = 3;

        [StructLayout(LayoutKind.Sequential)]
        private struct BITMAPINFOHEADER
        {
            public int biSize, biWidth, biHeight;
            public short biPlanes, biBitCount;
            public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int X, Y; }

        [StructLayout(LayoutKind.Sequential)]
        private struct CURSORINFO { public int cbSize; public int flags; public IntPtr hCursor; public POINT ptScreenPos; }

        [StructLayout(LayoutKind.Sequential)]
        private struct ICONINFO { [MarshalAs(UnmanagedType.Bool)] public bool fIcon; public int xHotspot, yHotspot; public IntPtr hbmMask, hbmColor; }

        [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateDIBSection(IntPtr dc, ref BITMAPINFOHEADER info, uint usage, out IntPtr bits, IntPtr section, uint offset);
        [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
        [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll")] private static extern int SetStretchBltMode(IntPtr dc, int mode);
        [DllImport("gdi32.dll")] private static extern bool SetBrushOrgEx(IntPtr dc, int x, int y, IntPtr old);
        [DllImport("gdi32.dll")] private static extern bool PatBlt(IntPtr dc, int x, int y, int w, int h, int rop);
        [DllImport("gdi32.dll")] private static extern bool StretchBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, int sw, int sh, int rop);
        [DllImport("user32.dll")] private static extern bool GetCursorInfo(ref CURSORINFO info);
        [DllImport("user32.dll")] private static extern bool GetIconInfo(IntPtr icon, out ICONINFO info);
        [DllImport("user32.dll")] private static extern bool DrawIconEx(IntPtr dc, int x, int y, IntPtr icon, int w, int h, int step, IntPtr brush, int flags);
    }
}
