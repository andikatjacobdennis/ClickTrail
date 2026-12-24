using System.Globalization;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>The accent colour of a brand, taken from its logo and made strong enough to be read on the video's background.</summary>
internal static class LogoColour
{
    /// <summary>
    /// The logo's strongest colour; lightened or darkened, its hue kept, until it stands out from <paramref name="background"/>
    /// by at least 3 to 1. Null when the logo has no colour of its own (black, white, grey).
    /// </summary>
    public static (Color Colour, double Contrast, bool Changed)? Find(string path, Color background)
    {
        BitmapSource picture = path.EndsWith(".svg", StringComparison.OrdinalIgnoreCase) ? SvgPicture.Load(path, 220) : Open(path);
        double k = Math.Min(1, 220.0 / Math.Max(picture.PixelWidth, picture.PixelHeight));
        var small = new FormatConvertedBitmap(k < 1 ? new TransformedBitmap(picture, new ScaleTransform(k, k)) : picture, PixelFormats.Bgra32, null, 0);
        var px = new byte[small.PixelWidth * small.PixelHeight * 4];
        small.CopyPixels(px, small.PixelWidth * 4, 0);

        // Each pixel counts by how colourful it is; hues are gathered in 36 groups, and the heaviest with its neighbours wins.
        var weight = new double[36];
        var sum = new (double L, double A, double B)[36];
        for (int i = 0; i < px.Length; i += 4)
        {
            if (px[i + 3] < 128) continue;
            var (l, a, b) = Lab(px[i + 2], px[i + 1], px[i]);
            double strong = Math.Sqrt(a * a + b * b);
            if (strong < 0.05 || l < 0.12) continue;
            int hue = (int)((Math.Atan2(b, a) / (2 * Math.PI) + 1) * 36) % 36;
            weight[hue] += strong;
            sum[hue] = (sum[hue].L + l * strong, sum[hue].A + a * strong, sum[hue].B + b * strong);
        }
        int at = Enumerable.Range(0, 36).MaxBy(h => weight[h] + (weight[(h + 1) % 36] + weight[(h + 35) % 36]) * 0.6);
        double total = weight[at];
        if (total < 0.4) return null;
        var (L, A, B) = (sum[at].L / total, sum[at].A / total, sum[at].B / total);
        var found = Rgb(L, A, B);
        double contrast = LookCheck.Contrast(found, background);
        bool lighter = Lab(background.R, background.G, background.B).L < 0.6, changed = false;
        for (int step = 0; step < 60 && contrast < 3.05; step++)
        {
            L = Math.Clamp(L + (lighter ? 0.012 : -0.012), 0.05, 0.97);
            found = Rgb(L, A, B);
            contrast = LookCheck.Contrast(found, background);
            changed = true;
        }
        return (found, contrast, changed);
    }

    /// <summary>The accent for a composition's logo as "#RRGGBB", and a sentence about it.</summary>
    public static (string? Accent, string Note) For(VideoComposition c)
    {
        if (c.Brand.Logo is not { Length: > 0 } logo) return (null, "The brand has no logo: give \"brand\": { \"logo\": \"logo.png\" } first.");
        if (!File.Exists(logo)) return (null, $"The logo \"{logo}\" was not found.");
        var paper = Colour.Parse(c.Canvas.Background) is { } b ? Color.FromRgb(b.R, b.G, b.B) : Color.FromRgb(0x1E, 0x29, 0x3B);
        try
        {
            if (Find(logo, paper) is not { } f) return (null, "The logo has no colour of its own (only black, white or grey), so the accent stays " + c.Brand.Accent + ".");
            string hex = $"#{f.Colour.R:X2}{f.Colour.G:X2}{f.Colour.B:X2}";
            return (hex, string.Create(CultureInfo.InvariantCulture, $"The accent from the logo is {hex}, {f.Contrast:0.0} to 1 against the background{(f.Changed ? $" (made {(LookCheck.Contrast(paper, Colors.White) > LookCheck.Contrast(paper, Colors.Black) ? "lighter" : "darker")} than in the logo so it can be read)" : "")}."));
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or FileFormatException or UnauthorizedAccessException or System.Xml.XmlException or FormatException or System.Runtime.InteropServices.COMException)
        {
            return (null, $"The logo \"{Path.GetFileName(logo)}\" could not be read ({ex.Message.TrimEnd('.')}).");
        }
    }

    private static BitmapSource Open(string path)
    {
        using var fs = File.OpenRead(path);
        var picture = BitmapDecoder.Create(fs, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
        return picture;
    }

    private static double Linear(byte v) { double s = v / 255.0; return s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4); }

    private static (double L, double A, double B) Lab(byte r8, byte g8, byte b8)
    {
        double r = Linear(r8), g = Linear(g8), b = Linear(b8);
        double l = Math.Cbrt(0.4122214708 * r + 0.5363325363 * g + 0.0514459929 * b), m = Math.Cbrt(0.2119034982 * r + 0.6806995451 * g + 0.1073969566 * b), s = Math.Cbrt(0.0883024619 * r + 0.2817188376 * g + 0.6299787005 * b);
        return (0.2104542553 * l + 0.7936177850 * m - 0.0040720468 * s, 1.9779984951 * l - 2.4285922050 * m + 0.4505937099 * s, 0.0259040371 * l + 0.7827717662 * m - 0.8086757660 * s);
    }

    private static Color Rgb(double L, double A, double B)
    {
        // A lighter or darker form that has no such strong colour is made a little greyer until it can be shown.
        for (double k = 1; ; k -= 0.05)
        {
            double a = A * k, b = B * k;
            double l = Math.Pow(L + 0.3963377774 * a + 0.2158037573 * b, 3), m = Math.Pow(L - 0.1055613458 * a - 0.0638541728 * b, 3), s = Math.Pow(L - 0.0894841775 * a - 1.2914855480 * b, 3);
            double r = 4.0767416621 * l - 3.3077115913 * m + 0.2309699292 * s, g = -1.2684380046 * l + 2.6097574011 * m - 0.3413193965 * s, bl = -0.0041960863 * l - 0.7034186147 * m + 1.7076147010 * s;
            if (k <= 0.05 || Math.Min(r, Math.Min(g, bl)) >= -0.002 && Math.Max(r, Math.Max(g, bl)) <= 1.002) return Color.FromRgb(Byte(r), Byte(g), Byte(bl));
        }
        static byte Byte(double v) { v = Math.Clamp(v, 0, 1); return (byte)Math.Round((v <= 0.0031308 ? v * 12.92 : 1.055 * Math.Pow(v, 1 / 2.4) - 0.055) * 255); }
    }
}
