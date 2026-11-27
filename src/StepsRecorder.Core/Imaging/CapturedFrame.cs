using System.Buffers;
using StepsRecorder.Core.Model;

namespace StepsRecorder.Core.Imaging;

/// <summary>
/// A 32-bit BGRA screen capture held in a pooled buffer. <see cref="Bounds"/> is the captured area in physical
/// virtual-desktop pixels; image pixel (0,0) corresponds to <c>Bounds.X, Bounds.Y</c>.
/// Dispose promptly: frames are large and are returned to the shared pool.
/// </summary>
public sealed class CapturedFrame : IDisposable
{
    private byte[]? _pixels;
    private Action? _onDispose;

    public CapturedFrame(PixelRect bounds, int width, int height, int stride, byte[] pooledPixels, Action? onDispose = null)
    {
        Bounds = bounds;
        Width = width;
        Height = height;
        Stride = stride;
        _pixels = pooledPixels;
        _onDispose = onDispose;
    }

    public static CapturedFrame Allocate(PixelRect bounds)
    {
        int stride = bounds.Width * 4;
        var buffer = ArrayPool<byte>.Shared.Rent(stride * bounds.Height);
        return new CapturedFrame(bounds, bounds.Width, bounds.Height, stride, buffer);
    }

    public PixelRect Bounds { get; }
    public int Width { get; }
    public int Height { get; }
    public int Stride { get; }
    /// <summary>Physical pixels per device-independent unit on the captured monitor (DPI / 96). Used to size annotations.</summary>
    public double Scale { get; set; } = 1.0;
    public byte[] Pixels => _pixels ?? throw new ObjectDisposedException(nameof(CapturedFrame));
    public bool IsDisposed => _pixels is null;

    /// <summary>Registers a callback run once when the frame is disposed (used for in-flight accounting).</summary>
    public void OnDispose(Action action) => _onDispose += action;

    /// <summary>Copies a sub-rectangle (in image coordinates) into a new frame.</summary>
    public CapturedFrame Crop(PixelRect imageRect)
    {
        var r = imageRect.Intersect(new PixelRect(0, 0, Width, Height));
        if (r.IsEmpty) throw new ArgumentException("Crop rectangle is outside the frame.", nameof(imageRect));
        var result = Allocate(new PixelRect(Bounds.X + r.X, Bounds.Y + r.Y, r.Width, r.Height));
        result.Scale = Scale;
        for (int y = 0; y < r.Height; y++)
            Buffer.BlockCopy(Pixels, (r.Y + y) * Stride + r.X * 4, result.Pixels, y * result.Stride, r.Width * 4);
        return result;
    }

    public void Dispose()
    {
        var p = Interlocked.Exchange(ref _pixels, null);
        if (p is null) return;
        ArrayPool<byte>.Shared.Return(p);
        Interlocked.Exchange(ref _onDispose, null)?.Invoke();
    }
}
