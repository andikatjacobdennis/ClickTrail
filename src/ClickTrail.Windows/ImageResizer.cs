using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClickTrail.Export;

namespace ClickTrail.Windows;

/// <summary>
/// Prepares screenshots for exports: shrinks them to a width limit (high-quality scaling) and, when asked, saves them as
/// JPEG (smaller files; transparent parts become white).
/// </summary>
public sealed class ImageResizer : IImageResizer
{
    public bool Resize(string sourcePng, int maxWidth, string targetPng) => maxWidth > 0 && Encode(sourcePng, maxWidth, 0, targetPng);

    public bool Encode(string sourcePng, int maxWidth, int jpegQuality, string target)
    {
        try
        {
            BitmapSource source;
            using (var fs = File.OpenRead(sourcePng))
                source = BitmapDecoder.Create(fs, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad).Frames[0];
            bool shrink = maxWidth > 0 && source.PixelWidth > maxWidth;
            if (!shrink && jpegQuality <= 0) return false;
            BitmapSource picture = source;
            if (shrink)
            {
                double scale = maxWidth / (double)source.PixelWidth;
                var scaled = new TransformedBitmap(source, new ScaleTransform(scale, scale));
                RenderOptions.SetBitmapScalingMode(scaled, BitmapScalingMode.Fant);
                picture = scaled;
            }
            BitmapEncoder encoder;
            if (jpegQuality > 0)
            {
                encoder = new JpegBitmapEncoder { QualityLevel = Math.Clamp(jpegQuality, 1, 100) };
                picture = OnWhite(picture);
            }
            else
            {
                encoder = new PngBitmapEncoder();
            }
            encoder.Frames.Add(BitmapFrame.Create(picture));
            using var output = File.Create(target);
            encoder.Save(output);
            return true;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or FileFormatException or UnauthorizedAccessException
                                       or System.Runtime.InteropServices.COMException)
        {
            return false;
        }
    }

    /// <summary>
    /// The picture blended onto white, without an alpha channel (JPEG has none). Plain pixel arithmetic, so it runs on
    /// any thread (exports run in the background).
    /// </summary>
    private static BitmapSource OnWhite(BitmapSource picture)
    {
        if (!picture.Format.Equals(PixelFormats.Bgra32) && !picture.Format.Equals(PixelFormats.Pbgra32) && !picture.Format.Equals(PixelFormats.Prgba64)
            && !picture.Format.Equals(PixelFormats.Rgba64) && !picture.Format.Equals(PixelFormats.Rgba128Float) && !picture.Format.Equals(PixelFormats.Prgba128Float))
            return new FormatConvertedBitmap(picture, PixelFormats.Bgr24, null, 0);
        int w = picture.PixelWidth, h = picture.PixelHeight;
        var bgra = new FormatConvertedBitmap(picture, PixelFormats.Bgra32, null, 0);
        var px = new byte[w * h * 4];
        bgra.CopyPixels(px, w * 4, 0);
        var rgb = new byte[w * h * 3];
        for (int s = 0, d = 0; s < px.Length; s += 4, d += 3)
        {
            int a = px[s + 3], white = 255 * (255 - a);
            rgb[d] = (byte)((px[s] * a + white + 127) / 255);
            rgb[d + 1] = (byte)((px[s + 1] * a + white + 127) / 255);
            rgb[d + 2] = (byte)((px[s + 2] * a + white + 127) / 255);
        }
        return BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr24, null, rgb, w * 3);
    }
}