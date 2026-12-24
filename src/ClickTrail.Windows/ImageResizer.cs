using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Imaging;
using ClickTrail.Export;

namespace ClickTrail.Windows;

/// <summary>
/// Prepares screenshots for exports: shrinks them to a width limit (high-quality scaling) and, when asked, saves them as
/// JPEG (smaller files; transparent parts become white) or WebP (smaller files, every pixel as it was).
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
            if (shrink) picture = Smaller(source, maxWidth);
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

    public bool EncodeWebP(string sourcePng, int maxWidth, string target, CancellationToken ct)
    {
        try
        {
            BitmapSource picture;
            using (var fs = File.OpenRead(sourcePng))
                picture = BitmapDecoder.Create(fs, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad).Frames[0];
            if (maxWidth > 0 && picture.PixelWidth > maxWidth) picture = Smaller(picture, maxWidth);
            if (picture.PixelWidth > WebPWriter.MostSide || picture.PixelHeight > WebPWriter.MostSide) return false;
            if (!picture.Format.Equals(PixelFormats.Bgra32)) picture = new FormatConvertedBitmap(picture, PixelFormats.Bgra32, null, 0);
            var pixels = new uint[picture.PixelWidth * picture.PixelHeight];
            picture.CopyPixels(pixels, picture.PixelWidth * 4, 0);
            File.WriteAllBytes(target, WebPWriter.Write(pixels, picture.PixelWidth, picture.PixelHeight, ct));
            return true;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or FileFormatException or UnauthorizedAccessException
                                       or System.Runtime.InteropServices.COMException)
        {
            return false;
        }
    }

    /// <summary>A picture as a JPEG no wider than <paramref name="maxWidth"/>; null when it cannot be read.</summary>
    internal static byte[]? Jpeg(byte[] picture, int maxWidth, int quality)
    {
        try
        {
            using var from = new MemoryStream(picture);
            BitmapSource source = BitmapDecoder.Create(from, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad).Frames[0];
            if (source.PixelWidth > maxWidth) source = Smaller(source, maxWidth);
            var encoder = new JpegBitmapEncoder { QualityLevel = quality };
            encoder.Frames.Add(BitmapFrame.Create(OnWhite(source)));
            using var output = new MemoryStream();
            encoder.Save(output);
            return output.ToArray();
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or FileFormatException or System.Runtime.InteropServices.COMException) { return null; }
    }

    private static TransformedBitmap Smaller(BitmapSource source, int maxWidth)
    {
        double scale = maxWidth / (double)source.PixelWidth;
        var scaled = new TransformedBitmap(source, new ScaleTransform(scale, scale));
        RenderOptions.SetBitmapScalingMode(scaled, BitmapScalingMode.Fant);
        return scaled;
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