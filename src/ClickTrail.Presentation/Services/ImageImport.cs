using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Imaging;
using ClickTrail.Core.Model;

namespace ClickTrail.Presentation.Services;

/// <summary>
/// Turns a picture file or a clipboard image into a screenshot frame. Pictures come from outside the app, so size
/// limits are checked before decoding the pixels, and anything that is not a readable image is refused.
/// </summary>
public static class ImageImport
{
    public const long MaxFileBytes = 64L * 1024 * 1024;
    public const int MaxSide = 16_384;
    public const long MaxPixels = 120_000_000;
    public const string OpenFilter = "Pictures (*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff)|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff";

    public static CapturedFrame FromFile(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists) throw new FileNotFoundException("The picture no longer exists.", path);
        if (info.Length > MaxFileBytes) throw new InvalidDataException("The picture is larger than 64 MB.");
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        BitmapDecoder decoder;
        try
        {
            decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
        }
        catch (Exception ex) when (ex is NotSupportedException or FileFormatException or System.Runtime.InteropServices.COMException or ArgumentException)
        {
            throw new InvalidDataException("This file is not a picture ClickTrail can read.", ex);
        }
        if (decoder.Frames.Count == 0) throw new InvalidDataException("The picture is empty.");
        return FromBitmap(decoder.Frames[0]);
    }

    /// <summary>Copies any bitmap into an opaque BGRA frame (transparent areas become white, as on a page).</summary>
    public static CapturedFrame FromBitmap(BitmapSource bitmap)
    {
        int w = bitmap.PixelWidth, h = bitmap.PixelHeight;
        if (w < 1 || h < 1) throw new InvalidDataException("The picture is empty.");
        if (w > MaxSide || h > MaxSide || (long)w * h > MaxPixels) throw new InvalidDataException("The picture is too large.");
        BitmapSource bgra = bitmap.Format == PixelFormats.Bgra32 ? bitmap : new FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0);
        var frame = CapturedFrame.Allocate(new PixelRect(0, 0, w, h));
        try
        {
            bgra.CopyPixels(new System.Windows.Int32Rect(0, 0, w, h), frame.Pixels, frame.Stride, 0);
            var px = frame.Pixels;
            for (int y = 0; y < h; y++)
            for (int i = y * frame.Stride, end = i + w * 4; i < end; i += 4)
            {
                int a = px[i + 3];
                if (a == 255) continue;
                int inv = 255 - a;
                px[i] = (byte)((px[i] * a + 255 * inv) / 255);
                px[i + 1] = (byte)((px[i + 1] * a + 255 * inv) / 255);
                px[i + 2] = (byte)((px[i + 2] * a + 255 * inv) / 255);
                px[i + 3] = 255;
            }
            return frame;
        }
        catch
        {
            frame.Dispose();
            throw;
        }
    }
}
