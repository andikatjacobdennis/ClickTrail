using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClickTrail.Export;

namespace ClickTrail.Windows;

/// <summary>Shrinks PNG screenshots for exports with a width limit (high-quality scaling, PNG again).</summary>
public sealed class ImageResizer : IImageResizer
{
    public bool Resize(string sourcePng, int maxWidth, string targetPng)
    {
        try
        {
            BitmapSource source;
            using (var fs = File.OpenRead(sourcePng))
                source = BitmapDecoder.Create(fs, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad).Frames[0];
            if (source.PixelWidth <= maxWidth) return false;
            double scale = maxWidth / (double)source.PixelWidth;
            var scaled = new TransformedBitmap(source, new ScaleTransform(scale, scale));
            RenderOptions.SetBitmapScalingMode(scaled, BitmapScalingMode.Fant);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(scaled));
            using var output = File.Create(targetPng);
            encoder.Save(output);
            return true;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or FileFormatException or UnauthorizedAccessException
                                       or System.Runtime.InteropServices.COMException)
        {
            return false;
        }
    }
}
