using System.Runtime.InteropServices;
using ClickTrail.Core.Video;
using Windows.Graphics;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using WinRT;

namespace ClickTrail.Windows;

/// <summary>
/// The content of single windows, through the system's own window capture: what lies over a window is not in its picture, and a
/// window behind others is whole. The captures of one recording share a graphics device, which is used by one of them at a time.
/// </summary>
internal sealed unsafe class WindowCaptures : IDisposable
{
    /// <summary>Whether this system can do it. Older ones always put the pointer into the picture: they count as ones that cannot.</summary>
    public static bool Supported
    {
        get
        {
            try { return OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041) && GraphicsCaptureSession.IsSupported(); }
            catch (Exception ex) when (ex is COMException or TypeLoadException or InvalidOperationException) { return false; }
        }
    }

    private readonly Held _device, _context;
    private readonly IDirect3DDevice _shared;
    private readonly object _gate = new();
    private readonly Action<bool>? _asking;
    private readonly double _patience;
    private int _uses = 1;   // this, and each window until the system has let go of it
    private bool _over;

    /// <param name="asking">Told before the system is asked to start (true) or to end (false) a capture. Tests keep it waiting there.</param>
    /// <param name="patience">For how many seconds the start of a capture is waited for.</param>
    public WindowCaptures(Action<bool>? asking = null, double patience = 2)
    {
        (_asking, _patience) = (asking, patience);
        void* device = null, context = null;
        int level = 0xb000, got = 0;
        // The graphics card, or the system's own graphics in software where there is none.
        if (D3D11CreateDevice(null, 1, null, 0x20, &level, 1, 7, &device, &got, &context) < 0)
            Marshal.ThrowExceptionForHR(D3D11CreateDevice(null, 5, null, 0x20, &level, 1, 7, &device, &got, &context));
        (_device, _context) = (new Held(device), new Held(context));
        // The capture works with the same device on threads of its own.
        if (Marshal.QueryInterface((IntPtr)context, new Guid("9B7E4E00-342C-4106-A19F-4F2704F689F0"), out var many) >= 0)
        {
            ((delegate* unmanaged[Stdcall]<void*, int, int>)Slot((void*)many, 5))((void*)many, 1);
            Marshal.Release(many);
        }
        Marshal.ThrowExceptionForHR(Marshal.QueryInterface((IntPtr)device, new Guid("54EC77FA-1377-44E6-8C32-88FD5F44C84C"), out var plain));
        try
        {
            Marshal.ThrowExceptionForHR(CreateDirect3D11DeviceFromDXGIDevice(plain, out var made));
            try { _shared = MarshalInterface<IDirect3DDevice>.FromAbi(made); }
            finally { Marshal.Release(made); }
        }
        finally { Marshal.Release(plain); }
    }

    /// <summary>Starts to capture a window. Its first picture comes a moment later.</summary>
    public Window Open(IntPtr window) => new(this, window);

    public void Dispose()
    {
        if (_over) return;
        _over = true;
        LetGo();
    }

    /// <summary>The graphics are kept until the last window that uses them is closed.</summary>
    private void LetGo()
    {
        if (Interlocked.Decrement(ref _uses) > 0) return;
        _shared.Dispose();
        _context.Dispose();
        _device.Dispose();
    }

    /// <summary>One window's picture: always the latest there is.</summary>
    /// <remarks>
    /// The system captures windows in a program of its own. It mostly starts and ends a capture at once, but when the graphics change
    /// under it (another driver, another source of power) it can take long or never answer. So it is asked on a thread of the window's
    /// own: the video goes on, and ends when it is told to, whatever the system does.
    /// </remarks>
    internal sealed class Window : IDisposable
    {
        private readonly WindowCaptures _all;
        private readonly long _since = TrackClock.Now;
        private readonly ManualResetEventSlim _end = new();
        private volatile bool _started, _failed;
        private SizeInt32 _asked;
        private Held? _copy;
        private int _copyWidth, _copyHeight;
        private bool _over;

        public Window(WindowCaptures all, IntPtr window)
        {
            _all = all;
            Interlocked.Increment(ref all._uses);
            new Thread(() => Capture(window)) { IsBackground = true, Name = "ClickTrail window" }.Start();
        }

        /// <summary>The system will not capture this window, it is gone, or the system had its time and has not answered yet.</summary>
        public bool Failed => _failed || !_started && TrackClock.Seconds(TrackClock.Now - _since) > _all._patience;

        /// <summary>From the start of the capture to its end.</summary>
        private void Capture(IntPtr window)
        {
            GraphicsCaptureItem? shown = null;
            Direct3D11CaptureFramePool? pool = null;
            GraphicsCaptureSession? session = null;
            try
            {
                if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041)) throw new PlatformNotSupportedException();
                _all._asking?.Invoke(true);
                var kind = new Guid("79C3F95B-31F7-4EC2-A464-632EF5D30760");
                var item = GraphicsCaptureItem.As<IGraphicsCaptureItemInterop>().CreateForWindow(window, ref kind);
                try { shown = GraphicsCaptureItem.FromAbi(item); }
                finally { Marshal.Release(item); }
                _asked = new SizeInt32 { Width = Math.Max(1, shown.Size.Width), Height = Math.Max(1, shown.Size.Height) };
                pool = Direct3D11CaptureFramePool.CreateFreeThreaded(_all._shared, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, _asked);
                session = pool.CreateCaptureSession(shown);
                session.IsCursorCaptureEnabled = false;   // drawn by the recorder, or kept apart
                WithoutBorder(session);
                pool.FrameArrived += Arrived;
                session.StartCapture();
                _started = true;
                _end.Wait();
            }
            catch (Exception) { _failed = true; }   // the window is shown as it is on the screen instead
            try
            {
                _all._asking?.Invoke(false);
                if (pool is not null) pool.FrameArrived -= Arrived;
                session?.Dispose();
                pool?.Dispose();
            }
            catch (Exception ex) when (ex is COMException or InvalidOperationException) { /* the system closed it before */ }
            finally { _all.LetGo(); }
            GC.KeepAlive(shown);
        }

        /// <summary>The size of the latest picture; empty before the first one.</summary>
        public int Width { get; private set; }
        public int Height { get; private set; }
        /// <summary>Counts the pictures: the same number, the same picture.</summary>
        public long Number { get; private set; }

        /// <summary>The system marks a captured window with a coloured border; newer systems can leave it out.</summary>
        private static void WithoutBorder(GraphicsCaptureSession session)
        {
            if (Marshal.QueryInterface(((IWinRTObject)session).NativeObject.ThisPtr, new Guid("F2CDD966-22AE-5EA1-9596-3A289344C3BE"), out var third) < 0) return;
            ((delegate* unmanaged[Stdcall]<void*, byte, int>)Slot((void*)third, 7))((void*)third, 0);
            Marshal.Release(third);
        }

        private void Arrived(Direct3D11CaptureFramePool pool, object _)
        {
            lock (_all._gate)
            {
                if (_over) return;
                Direct3D11CaptureFrame? last = null;
                try
                {
                    while (pool.TryGetNextFrame() is { } next) { last?.Dispose(); last = next; }
                    if (last is null) return;
                    var size = last.ContentSize;
                    if (size.Width > 0 && size.Height > 0)
                    {
                        Take(last.Surface, size);
                        if (size.Width == _asked.Width && size.Height == _asked.Height) return;
                        last.Dispose();
                        last = null;
                        pool.Recreate(_all._shared, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, _asked = size);
                    }
                }
                catch (Exception ex) when (ex is COMException or InvalidOperationException or ObjectDisposedException) { /* the graphics were lost or the window went: the last picture stays */ }
                finally { last?.Dispose(); }
            }
        }

        /// <summary>Copies a picture to where the processor can read it, while the graphics still have it.</summary>
        private void Take(IDirect3DSurface surface, SizeInt32 size)
        {
            var kind = new Guid("6F15AAF2-D208-4E89-9AB4-489535D34F9C");
            using var texture = new Held((void*)surface.As<IDirect3DDxgiInterfaceAccess>().GetInterface(ref kind));
            uint* d = stackalloc uint[11];
            ((delegate* unmanaged[Stdcall]<void*, uint*, void>)Slot(texture.P, 10))(texture.P, d);
            var (w, h) = ((int)d[0], (int)d[1]);
            // The window has grown: this picture holds a part of it, and the next one all.
            if (size.Width > w || size.Height > h) { if (Width > 0) return; size = new SizeInt32 { Width = Math.Min(size.Width, w), Height = Math.Min(size.Height, h) }; }
            if (_copy is null || _copyWidth != w || _copyHeight != h)
            {
                _copy?.Dispose();
                _copy = null;
                (d[2], d[3], d[5], d[6], d[7], d[8], d[9], d[10]) = (1, 1, 1, 0, 3, 0, 0x20000, 0);   // for reading only
                void* made = null;
                Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<void*, uint*, void*, void**, int>)Slot(_all._device.P, 5))(_all._device.P, d, null, &made));
                (_copy, _copyWidth, _copyHeight) = (new Held(made), w, h);
            }
            ((delegate* unmanaged[Stdcall]<void*, void*, void*, void>)Slot(_all._context.P, 47))(_all._context.P, _copy.P, texture.P);
            (Width, Height) = (size.Width, size.Height);
            Number++;
        }

        public delegate void Use(byte* pixels, int stride, int width, int height);

        /// <summary>Hands out the latest picture: blue, green, red and how solid it is (the colours already multiplied by that), the top row first.</summary>
        /// <returns>False while there is none.</returns>
        public bool Read(Use use)
        {
            lock (_all._gate)
            {
                if (_copy is null || Width == 0 || _over) return false;
                Mapped map;
                var c = _all._context.P;
                Marshal.ThrowExceptionForHR(((delegate* unmanaged[Stdcall]<void*, void*, uint, uint, uint, Mapped*, int>)Slot(c, 14))(c, _copy.P, 0, 1, 0, &map));
                try { use(map.Data, (int)map.Row, Width, Height); }
                finally { ((delegate* unmanaged[Stdcall]<void*, void*, uint, void>)Slot(c, 15))(c, _copy.P, 0); }
                return true;
            }
        }

        /// <summary>No more pictures from here on. The system is told a moment later, and nobody waits for its answer.</summary>
        public void Dispose()
        {
            lock (_all._gate)
            {
                if (_over) return;
                _over = true;
                _copy?.Dispose();
            }
            _end.Set();
        }
    }

    [StructLayout(LayoutKind.Sequential)] private struct Mapped { public byte* Data; public uint Row, Depth; }

    private static void* Slot(void* thing, int number) => (*(void***)thing)[number];

    [DllImport("d3d11.dll", ExactSpelling = true)]
    private static extern int D3D11CreateDevice(void* adapter, int driver, void* software, uint flags, int* levels, uint levelCount, uint version, void** device, int* level, void** context);
    [DllImport("d3d11.dll", ExactSpelling = true)]
    private static extern int CreateDirect3D11DeviceFromDXGIDevice(IntPtr device, out IntPtr made);

    [ComImport, Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IGraphicsCaptureItemInterop
    {
        IntPtr CreateForWindow(IntPtr window, ref Guid kind);
        IntPtr CreateForMonitor(IntPtr monitor, ref Guid kind);
    }

    [ComImport, Guid("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDirect3DDxgiInterfaceAccess { IntPtr GetInterface(ref Guid kind); }
}
