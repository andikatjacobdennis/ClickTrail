using System.Globalization;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>A subject cut out of a picture.</summary>
/// <param name="Picture">Its points, in its own colours.</param>
/// <param name="At">Where it lies in the whole picture, in shares of it.</param>
internal sealed record CutPicture(BitmapSource Picture, Rect At, CutOutFacts Facts)
{
    /// <summary>A small copy of how solid it is, and its size: what it hides is told from it.</summary>
    public required byte[] Cover { get; init; }
    public required int CoverWidth { get; init; }
    public required int CoverHeight { get; init; }
    /// <summary>What it is kept under in the files of what was worked out; null for one that is not.</summary>
    internal string? Key { get; init; }

    /// <summary>How solid it is at a place of the whole picture (in shares of it): 0 to 1.</summary>
    public double Solid(double u, double v)
    {
        double x = (u - At.X) / Math.Max(1e-9, At.Width), y = (v - At.Y) / Math.Max(1e-9, At.Height);
        if (x < 0 || y < 0 || x >= 1 || y >= 1) return 0;
        return Cover[(int)(y * CoverHeight) * CoverWidth + (int)(x * CoverWidth)] / 255.0;
    }
}

/// <summary>Subjects cut out of pictures: each made once, kept while the program runs and in files after that.</summary>
internal static class PictureCuts
{
    /// <summary>Counts up when the way they are cut changes.</summary>
    private const string Version = "subject 1";
    private const int Most = 10;
    private static readonly List<(string Key, Lazy<CutPicture> Made)> Kept = new();
    /// <summary>Cut-outs by their pictures: a drawing holds only the picture.</summary>
    private static readonly ConditionalWeakTable<ImageSource, CutPicture> Known = new();

#pragma warning disable CA2255 // Everything that uses this library needs it, also tests and tools without a start of their own.
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void Start() => CutOuts.Make ??= Facts;

    /// <summary>What a check needs to know of a cut: the picture is read as a video reads it, with its fix.</summary>
    private static CutOutFacts? Facts(string path, PictureSubject subject, PictureFix? fix)
    {
        var card = new VideoComposition { Canvas = new CanvasLayer { Width = 320, Height = 240 }, Scenes = { new Scene { Kind = SceneKind.Card, Title = "-" } } };
        using var renderer = new CompositionRenderer(new CompositionTimeline(card), new Dictionary<int, string>(), new Dictionary<int, ClickTrail.Core.Model.PixelPoint?>());
        return renderer.CutOf(path, subject, fix)?.Facts;
    }

    /// <summary>The cut-out a drawn picture is; null for any other picture.</summary>
    public static CutPicture? Of(ImageSource? picture) => picture is not null && Known.TryGetValue(picture, out var cut) ? cut : null;

    /// <summary>A smaller copy of a cut-out's picture is known as that cut-out, too.</summary>
    public static void Same(ImageSource copy, CutPicture cut) => Known.AddOrUpdate(copy, cut);

    /// <summary>A picture made from a cut-out hides only what its own points hide.</summary>
    public static void Told(BitmapSource picture)
    {
        int w = picture.PixelWidth, h = picture.PixelHeight, cw = Math.Min(w, 256), ch = Math.Max(1, Math.Min(h, (int)Math.Round(h * (double)cw / w)));
        var px = new byte[w * h * 4];
        picture.CopyPixels(px, w * 4, 0);
        var cover = new byte[cw * ch];
        for (int y = 0; y < ch; y++) for (int x = 0; x < cw; x++) cover[y * cw + x] = px[((int)((y + 0.5) * h / ch) * w + (int)((x + 0.5) * w / cw)) * 4 + 3];
        Known.AddOrUpdate(picture, new CutPicture(picture, new Rect(0, 0, 1, 1), NoFacts) { Cover = cover, CoverWidth = cw, CoverHeight = ch });
    }

    /// <summary>Leaves what is kept in memory; for tests of what is kept in files.</summary>
    internal static void Forget() { lock (Kept) Kept.Clear(); }

    /// <summary>A soft shadow hides nothing.</summary>
    public static void HidesNothing(BitmapSource picture) =>
        Known.AddOrUpdate(picture, new CutPicture(picture, new Rect(0, 0, 1, 1), NoFacts) { Cover = new byte[1], CoverWidth = 1, CoverHeight = 1 });

    private static readonly CutOutFacts NoFacts = new(0, Array.Empty<double>(), 0, 0);

    /// <param name="name">What the picture is: its file, when that last changed, and its fix.</param>
    /// <param name="mask">The mask's picture, when the subject has one.</param>
    public static CutPicture Of(BitmapSource picture, string name, PictureSubject s, string? maskName, Func<BitmapSource?> mask)
    {
        string key = $"{Version}|{name}|{picture.PixelWidth}x{picture.PixelHeight}|{maskName}|{s.Signature}";
        Lazy<CutPicture> made;
        lock (Kept)
        {
            int at = Kept.FindIndex(k => k.Key == key);
            if (at >= 0) made = Kept[at].Made;
            else made = new Lazy<CutPicture>(() => Make(picture, key, s, mask));
            if (at >= 0) Kept.RemoveAt(at);
            Kept.Insert(0, (key, made));
            if (Kept.Count > Most) Kept.RemoveAt(Most);
        }
        return made.Value;
    }

    private static CutPicture Make(BitmapSource picture, string key, PictureSubject s, Func<BitmapSource?> mask)
    {
        BitmapSource source = picture.Format == PixelFormats.Bgra32 ? picture : new FormatConvertedBitmap(picture, PixelFormats.Bgra32, null, 0);
        // More than a video shows is not worth cutting: twelve million points are enough for the largest frame.
        double small = Math.Min(1, Math.Sqrt(12e6 / ((double)source.PixelWidth * source.PixelHeight)));
        if (small < 1) source = new FormatConvertedBitmap(new TransformedBitmap(source, new ScaleTransform(small, small)), PixelFormats.Bgra32, null, 0);
        int w = source.PixelWidth, h = source.PixelHeight;
        var px = GC.AllocateUninitializedArray<byte>(w * h * 4);
        source.CopyPixels(px, w * 4, 0);
        CutOut? cut = WorkedOut.Find(key) is { } kept ? Read(kept, px, w, h) : null;
        if (cut is null)
        {
            cut = s.Box is not null ? SubjectCutter.Cut(px, w, h, s) : SubjectCutter.Masked(px, w, h, Shape(mask(), w, h), s);
            WorkedOut.Keep(key, Write(cut));
        }
        return Drawn(cut, key);
    }

    private static CutPicture Drawn(CutOut cut, string key)
    {
        var p = cut.Points;
        var premultiplied = GC.AllocateUninitializedArray<byte>(p.Length);
        for (int i = 0; i < p.Length; i += 4)
        {
            int a = p[i + 3];
            premultiplied[i] = (byte)((p[i] * a + 127) / 255);
            premultiplied[i + 1] = (byte)((p[i + 1] * a + 127) / 255);
            premultiplied[i + 2] = (byte)((p[i + 2] * a + 127) / 255);
            premultiplied[i + 3] = (byte)a;
        }
        var picture = BitmapSource.Create(cut.W, cut.H, 96, 96, PixelFormats.Pbgra32, null, premultiplied, cut.W * 4);
        picture.Freeze();
        int cw = Math.Min(cut.W, 256), ch = Math.Max(1, Math.Min(cut.H, (int)Math.Round(cut.H * (double)cw / cut.W)));
        var cover = new byte[cw * ch];
        for (int y = 0; y < ch; y++)
            for (int x = 0; x < cw; x++) cover[y * cw + x] = p[((int)((y + 0.5) * cut.H / ch) * cut.W + (int)((x + 0.5) * cut.W / cw)) * 4 + 3];
        var made = new CutPicture(PictureFingerprint.Named(picture, "cut|" + key), new Rect(cut.X / (double)cut.Width, cut.Y / (double)cut.Height, cut.W / (double)cut.Width, cut.H / (double)cut.Height), cut.Facts)
        {
            Cover = cover, CoverWidth = cw, CoverHeight = ch, Key = key,
        };
        Known.AddOrUpdate(made.Picture, made);
        return made;
    }

    /// <summary>A mask's shape at the size of the picture: its own clearness when it has clear parts, else how light it is.</summary>
    private static byte[] Shape(BitmapSource? mask, int w, int h)
    {
        var shape = new byte[w * h];
        if (mask is null) return shape;
        BitmapSource sized = new FormatConvertedBitmap(mask, PixelFormats.Pbgra32, null, 0);
        if (sized.PixelWidth != w || sized.PixelHeight != h) sized = new TransformedBitmap(sized, new ScaleTransform(w / (double)sized.PixelWidth, h / (double)sized.PixelHeight));
        int mw = sized.PixelWidth, mh = sized.PixelHeight;
        var px = new byte[mw * mh * 4];
        sized.CopyPixels(px, mw * 4, 0);
        int clear = 0;
        for (int i = 3; i < px.Length; i += 4) if (px[i] < 128) clear++;
        bool cut = clear * 200L > px.Length / 4;
        for (int y = 0; y < Math.Min(h, mh); y++)
            for (int x = 0; x < Math.Min(w, mw); x++)
            {
                int i = (y * mw + x) * 4;
                shape[y * w + x] = cut ? px[i + 3] : (byte)((px[i] * 29 + px[i + 1] * 150 + px[i + 2] * 77) >> 8);
            }
        return shape;
    }

    // ------------------------------------------------------------------ the file: how solid each point is, and the colours of the edge

    private static byte[] Write(CutOut cut)
    {
        using var file = new MemoryStream();
        using (var packed = new BrotliStream(file, CompressionLevel.Fastest))
        using (var w = new BinaryWriter(packed))
        {
            foreach (int v in new[] { cut.Width, cut.Height, cut.X, cut.Y, cut.W, cut.H, cut.Facts.Sides.Count }) w.Write(v);
            foreach (double v in cut.Facts.Sides) w.Write(v);
            foreach (double v in new[] { cut.Facts.Share, cut.Facts.Alike, cut.Facts.Loose }) w.Write(v);
            var solid = new byte[cut.W * cut.H];
            for (int i = 0; i < solid.Length; i++) solid[i] = cut.Points[i * 4 + 3];
            w.Write(solid);
            for (int i = 0; i < solid.Length; i++) if (solid[i] is > 0 and < 255) w.Write(cut.Points, i * 4, 3);
        }
        return file.ToArray();
    }

    private static CutOut? Read(byte[] file, byte[] px, int w, int h)
    {
        try
        {
            using var r = new BinaryReader(new BrotliStream(new MemoryStream(file), CompressionMode.Decompress));
            int width = r.ReadInt32(), height = r.ReadInt32(), x = r.ReadInt32(), y = r.ReadInt32(), cw = r.ReadInt32(), ch = r.ReadInt32(), sides = r.ReadInt32();
            if (width != w || height != h || x < 0 || y < 0 || cw < 1 || ch < 1 || x + cw > w || y + ch > h || sides is < 0 or > 4) return null;
            var along = new double[sides];
            for (int i = 0; i < sides; i++) along[i] = r.ReadDouble();
            var facts = new CutOutFacts(r.ReadDouble(), along, r.ReadDouble(), r.ReadDouble());
            var solid = r.ReadBytes(cw * ch);
            if (solid.Length != cw * ch) return null;
            int soft = solid.Count(v => v is > 0 and < 255), at = 0;
            var edge = r.ReadBytes(soft * 3);
            if (edge.Length != soft * 3) return null;
            var points = new byte[cw * ch * 4];
            for (int i = 0; i < solid.Length; i++)
            {
                if (solid[i] == 0) continue;
                if (solid[i] < 255) { Buffer.BlockCopy(edge, at, points, i * 4, 3); at += 3; }
                else Buffer.BlockCopy(px, ((y + i / cw) * w + x + i % cw) * 4, points, i * 4, 3);
                points[i * 4 + 3] = solid[i];
            }
            return new CutOut(w, h, x, y, cw, ch, points, facts);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException) { return null; }
    }
}
