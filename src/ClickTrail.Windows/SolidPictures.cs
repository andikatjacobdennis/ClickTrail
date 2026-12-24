using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>Pictures on 3D shapes, pictures of surroundings, and the outlines of letters: what 3D scenes need from the system.</summary>
internal static class SolidPictures
{
    /// <summary>The longest side a picture on a shape is kept with: more is not seen in a video.</summary>
    private const int Most = 4096;

    /// <summary>Tells the 3D scenes how pictures are read, how letters look and how shaders are tried out.</summary>
#pragma warning disable CA2255 // Everything that uses this library needs it, also tests and tools without a start of their own.
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void Start()
    {
        SolidSurroundings.Decode ??= Light;
        SolidLetters.Outlines ??= Letters;
        ShaderFile.Trial ??= OwnShaders.Trial;
        ShaderFile.Takes ??= OwnShaders.Takes;
        Core.Privacy.AccountNames.FullName ??= AccountFullName.Get;
    }

    /// <summary>The points of a picture, four bytes each (blue, green, red, how solid it is); null when it cannot be read.</summary>
    public static (int W, int H, byte[] Points)? Read(SolidPicture picture) => Read(picture, Most);

    private static (int W, int H, byte[] Points)? Read(SolidPicture picture, int most)
    {
        try { return Points(picture.Bytes(), most); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or FileFormatException or ArgumentException or OverflowException or System.Runtime.InteropServices.COMException) { return null; }
    }

    private static (int W, int H, byte[] Points) Points(byte[] bytes, int most)
    {
        using var stream = new MemoryStream(bytes);
        BitmapSource p = BitmapDecoder.Create(stream, BitmapCreateOptions.IgnoreColorProfile | BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
        if (p.Format != PixelFormats.Bgra32) p = new FormatConvertedBitmap(p, PixelFormats.Bgra32, null, 0);
        double small = Math.Min(1, most / (double)Math.Max(p.PixelWidth, p.PixelHeight));
        if (small < 1) p = new FormatConvertedBitmap(new TransformedBitmap(p, new ScaleTransform(small, small)), PixelFormats.Bgra32, null, 0);
        var points = new byte[p.PixelWidth * p.PixelHeight * 4];
        p.CopyPixels(points, p.PixelWidth * 4, 0);
        return (p.PixelWidth, p.PixelHeight, points);
    }

    /// <summary>An ordinary picture as light.</summary>
    private static (int Width, int Height, float[] Light)? Light(byte[] bytes)
    {
        try
        {
            var (w, h, points) = Points(bytes, 2048);
            var light = new float[w * h * 3];
            for (int k = 0, o = 0; o < light.Length; k += 4, o += 3) (light[o], light[o + 1], light[o + 2]) = (Lit[points[k + 2]], Lit[points[k + 1]], Lit[points[k]]);
            return (w, h, light);
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or FileFormatException or ArgumentException or OverflowException or System.Runtime.InteropServices.COMException) { return null; }
    }

    private static readonly float[] Lit = Enumerable.Range(0, 256).Select(v => { double c = v / 255.0; return (float)(c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4)); }).ToArray();
    private static readonly Dictionary<string, (float R, float G, float B)> Means = new();

    /// <summary>One colour for a surface that has more than one: for the plain drawing, which knows no pictures.</summary>
    public static (float R, float G, float B) Plainly(SolidDress d, SolidColours look, (float R, float G, float B) own)
    {
        (float R, float G, float B) Of(string name) => name == "own" ? own : look.Linear(name);
        static (float R, float G, float B) Mixed((float R, float G, float B) a, (float R, float G, float B) b, float s) => (a.R + (b.R - a.R) * s, a.G + (b.G - a.G) * s, a.B + (b.B - a.B) * s);
        var made = own;
        if (d.Picture is { } picture)
        {
            (float R, float G, float B) mean;
            lock (Means)
                if (!Means.TryGetValue(picture.Key, out mean))
                {
                    mean = (1, 1, 1);
                    if (Read(picture, 64) is { } p)
                    {
                        double r = 0, g = 0, b = 0, all = 1e-9;
                        for (int k = 0; k < p.Points.Length; k += 4) { double s = p.Points[k + 3] / 255.0; r += Lit[p.Points[k + 2]] * s; g += Lit[p.Points[k + 1]] * s; b += Lit[p.Points[k]] * s; all += s; }
                        mean = ((float)(r / all), (float)(g / all), (float)(b / all));
                    }
                    Means[picture.Key] = mean;
                }
            var a = Of(d.ColorA);
            made = (mean.R * a.R, mean.G * a.G, mean.B * a.B);
        }
        else if (d.Pattern > 0) made = Mixed(Of(d.ColorA), Of(d.ColorB), d.Pattern switch { 1 => 0.45f, 2 => 0.18f, 6 => 0.16f, 7 => 0.13f, _ => 0.5f });
        return d.Painted > 0 ? Mixed(made, own, (float)d.Painted) : made;
    }

    // ------------------------------------------------------------------ letters

    /// <summary>The outlines of words. Letters that are joined or change with their neighbours stay together as one word.</summary>
    private static IReadOnlyList<LetterForm>? Letters(string text, string font)
    {
        const double Em = 100;
        var family = font.Length == 0 ? new FontFamily("Segoe UI") : FontFor(font);
        if (family is null) return null;
        var face = new Typeface(family, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
        double capital = face.TryGetGlyphTypeface(out var glyphs) && glyphs.CapsHeight > 0.2 ? glyphs.CapsHeight : 0.7;
        var made = new List<LetterForm>();
        int word = 0, line = 0;
        foreach (var row in text.ReplaceLineEndings("\n").Split('\n'))
        {
            if (row.Trim().Length > 0)
            {
                FormattedText Of(string s) => new(s, CultureInfo.GetCultureInfo("en-US"), Joined(s) == 2 ? FlowDirection.RightToLeft : FlowDirection.LeftToRight, face, Em, Brushes.Black, 1);
                var whole = Of(row);
                double middle = whole.WidthIncludingTrailingWhitespace / 2;
                bool space = false;
                for (int at = 0; at < row.Length;)
                {
                    if (char.IsWhiteSpace(row[at])) { if (!space && made.Count > 0) word++; space = true; at++; continue; }
                    space = false;
                    int end = at + StringInfo.GetNextTextElementLength(row, at);
                    // Joined writing: up to the next space.
                    if (Joined(row[at..end]) > 0) while (end < row.Length && !char.IsWhiteSpace(row[end])) end++;
                    var where = whole.BuildHighlightGeometry(new Point(0, 0), at, end - at)?.Bounds ?? Rect.Empty;
                    var one = Of(row[at..end]);
                    double x = where.IsEmpty ? 0 : where.Left;
                    if (one.FlowDirection == FlowDirection.RightToLeft && !where.IsEmpty) x = where.Right;
                    var rings = Rings(one.BuildGeometry(new Point(0, 0)), x - middle, one.Baseline, capital * Em, line * 1.62);
                    if (rings.Count > 0) made.Add(new LetterForm(row[at..end], word, line, rings));
                    at = end;
                }
            }
            line++;
            word++;
        }
        return made;
    }

    /// <summary>0: each letter stands by itself; 1: letters join, or change with their neighbours; 2: and go from right to left.</summary>
    private static int Joined(string text)
    {
        foreach (var r in text.EnumerateRunes())
        {
            if (ClickTrail.Core.Text.Scripts.IsRightToLeft(r.Value)) return 2;
            if (ClickTrail.Core.Text.Scripts.Changes(r.Value)) return 1;
        }
        return 0;
    }

    private static List<IReadOnlyList<(double X, double Y)>> Rings(Geometry letter, double x, double baseline, double high, double down)
    {
        var made = new List<IReadOnlyList<(double X, double Y)>>();
        // Strokes that lie over each other become one outline.
        var flat = letter.GetOutlinedPathGeometry(0.02, ToleranceType.Absolute).GetFlattenedPathGeometry(0.12, ToleranceType.Absolute);
        foreach (var f in flat.Figures)
        {
            var ring = new List<(double X, double Y)>();
            void Add(Point p) => ring.Add(((p.X + x) / high, (baseline - p.Y) / high - down));
            Add(f.StartPoint);
            foreach (var s in f.Segments)
                if (s is LineSegment l) Add(l.Point);
                else if (s is PolyLineSegment many) foreach (var p in many.Points) Add(p);
            if (ring.Count > 2) made.Add(ring);
        }
        return made;
    }

    /// <summary>A font by its name or its file; null when it is not on this computer.</summary>
    private static FontFamily? FontFor(string font)
    {
        try
        {
            if (File.Exists(font)) return Fonts.GetFontFamilies(new Uri(Path.GetFullPath(font))).FirstOrDefault();
            return Fonts.SystemFontFamilies.FirstOrDefault(f => f.Source.Equals(font, StringComparison.OrdinalIgnoreCase) || f.FamilyNames.Values.Contains(font, StringComparer.OrdinalIgnoreCase));
        }
        catch (Exception ex) when (ex is IOException or UriFormatException or ArgumentException or NotSupportedException) { return null; }
    }
}
