using System.Windows.Media;
using System.Windows.Media.Imaging;
using StepsRecorder.Core.Editing;
using StepsRecorder.Core.Imaging;
using StepsRecorder.Core.Model;
using StepsRecorder.Core.Recording;

namespace StepsRecorder.Windows;

/// <summary>PNG encoding and decoding through WIC (thread-agnostic; safe on worker threads). Output is deterministic for equal pixels.</summary>
public sealed class WicPngEncoder : IImageEncoder, IImageDecoder
{
    public void EncodePng(CapturedFrame frame, Stream destination)
    {
        var source = BitmapSource.Create(frame.Width, frame.Height, 96, 96, PixelFormats.Bgr32, null,
            frame.Pixels, frame.Stride);
        source.Freeze();
        var encoder = new PngBitmapEncoder { Interlace = PngInterlaceOption.Off };
        encoder.Frames.Add(BitmapFrame.Create(source));
        encoder.Save(destination);
    }

    public CapturedFrame DecodePng(Stream source)
    {
        var decoded = BitmapDecoder.Create(source, BitmapCreateOptions.IgnoreColorProfile | BitmapCreateOptions.IgnoreImageCache,
            BitmapCacheOption.OnLoad).Frames[0];
        BitmapSource bgr = decoded.Format == PixelFormats.Bgr32 ? decoded : new FormatConvertedBitmap(decoded, PixelFormats.Bgr32, null, 0);
        var frame = CapturedFrame.Allocate(new PixelRect(0, 0, bgr.PixelWidth, bgr.PixelHeight));
        bgr.CopyPixels(frame.Pixels, frame.Stride, 0);
        return frame;
    }
}
