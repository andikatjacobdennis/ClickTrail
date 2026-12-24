using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ClickTrail.Windows;

/// <summary>
/// Everything a frame's drawing says, written out exactly: every shape, colour, line, glyph, picture, position,
/// transform, opacity and clip. Two frames with equal keys are drawn from the same instructions, so they come out
/// pixel for pixel the same and the second need not be drawn at all. Pictures count as the same only when they are
/// the very same unchangeable (frozen) picture. Anything this cannot describe exactly gives no key, and the frame is
/// drawn as usual.
/// </summary>
internal sealed class DrawingKey : IEquatable<DrawingKey>
{
    private readonly byte[] _bytes;
    private readonly object[] _pictures;

    private readonly Node? _root;

    private DrawingKey(byte[] bytes, object[] pictures, Node? root) => (_bytes, _pictures, _root) = (bytes, pictures, root);

    /// <summary>The key of a drawing, or null when it holds something that cannot be compared exactly.</summary>
    public static DrawingKey? Of(Drawing? drawing)
    {
        if (drawing is null) return null;
        var w = new Writer();
        return w.Drawing(drawing) ? new DrawingKey(w.Bytes(), w.Pictures.ToArray(), w.Root) : null;
    }

    /// <summary>What the key was made from.</summary>
    public Drawing? Drawn => _root?.Drawing;

    /// <summary>One part of a drawing: where it is written in the key, and for a group, the parts it holds.</summary>
    private sealed class Node(Drawing drawing, int start, int firstPicture)
    {
        public readonly Drawing Drawing = drawing;
        public readonly int Start = start, FirstPicture = firstPicture;
        public int End, LastPicture;
        /// <summary>Where a group's own settings (its transform, clip, opacity) end and its parts begin.</summary>
        public int Head, HeadPicture;
        public List<Node>? Children;
    }

    private bool Same(int from, int to, int picture, int pictureEnd, DrawingKey other, int otherFrom, int otherTo, int otherPicture, int otherPictureEnd)
    {
        if (pictureEnd - picture != otherPictureEnd - otherPicture || !_bytes.AsSpan(from, to - from).SequenceEqual(other._bytes.AsSpan(otherFrom, otherTo - otherFrom))) return false;
        for (int i = 0; i < pictureEnd - picture; i++)
            if (!ReferenceEquals(_pictures[picture + i], other._pictures[otherPicture + i])) return false;
        return true;
    }

    private bool Same(Node a, DrawingKey other, Node b) =>
        Same(a.Start, a.End, a.FirstPicture, a.LastPicture, other, b.Start, b.End, b.FirstPicture, b.LastPicture);

    /// <summary>
    /// The places where this drawing and <paramref name="before"/> differ: everything outside them is drawn by the same
    /// instructions, in the same order, in both. Null when they differ as a whole.
    /// </summary>
    public List<Rect>? ChangedSince(DrawingKey before)
    {
        if (_root is not { } now || before._root is not { } then) return null;
        var changed = new List<Rect>();
        return Changed(now, before, then, Matrix.Identity, Rect.Empty, changed) ? changed : null;
    }

    /// <param name="to">From the coordinates of what holds the parts to the frame's.</param>
    /// <param name="within">The clip of the groups around the parts, in the frame's coordinates (empty: none).</param>
    private bool Changed(Node a, DrawingKey other, Node b, Matrix to, Rect within, List<Rect> changed)
    {
        if (Same(a, other, b)) return true;
        if (a.Children is null || b.Children is null
            || !Same(a.Start, a.Head, a.FirstPicture, a.HeadPicture, other, b.Start, b.Head, b.FirstPicture, b.HeadPicture))
            return Add(a) && Add(b);
        // The same group with other parts: those at its start and at its end that are the same stay as they are.
        var group = (DrawingGroup)a.Drawing;
        if (group.ClipGeometry is { } clip)
        {
            var box = Rect.Transform(clip.Bounds, (group.Transform?.Value ?? Matrix.Identity) * to);
            within = within.IsEmpty ? box : Rect.Intersect(within, box);
            if (within.IsEmpty) return true; // nothing of it is seen
        }
        if (group.Transform is { } t) to = t.Value * to;
        var (x, y) = (a.Children, b.Children);
        int start = 0, xEnd = x.Count, yEnd = y.Count;
        while (start < xEnd && start < yEnd && Same(x[start], other, y[start])) start++;
        while (xEnd > start && yEnd > start && Same(x[xEnd - 1], other, y[yEnd - 1])) { xEnd--; yEnd--; }
        if (xEnd - start == yEnd - start)
        {
            for (int i = start; i < xEnd; i++)
                if (!Changed(x[i], other, y[i], to, within, changed)) return false;
            return true;
        }
        for (int i = start; i < xEnd; i++) if (!Add(x[i])) return false;
        for (int i = start; i < yEnd; i++) if (!Add(y[i])) return false;
        return true;

        bool Add(Node part)
        {
            var bounds = part.Drawing.Bounds;
            if (bounds.IsEmpty) return true;
            bounds.Transform(to);
            if (!within.IsEmpty) bounds.Intersect(within);
            if (bounds.IsEmpty) return true;
            if (!double.IsFinite(bounds.X + bounds.Y + bounds.Width + bounds.Height)) return false;
            changed.Add(bounds);
            return true;
        }
    }

    public bool Equals(DrawingKey? other) =>
        other is not null && _bytes.AsSpan().SequenceEqual(other._bytes)
        && _pictures.Length == other._pictures.Length && _pictures.Zip(other._pictures).All(p => ReferenceEquals(p.First, p.Second));

    public override bool Equals(object? obj) => Equals(obj as DrawingKey);

    /// <summary>
    /// The key as a fingerprint that is the same in every run, so a frame can be known again in a later render: the
    /// drawing's instructions, and each picture by what is in it (see <see cref="PictureFingerprint"/>). Null when a
    /// picture cannot be fingerprinted. <paramref name="fresh"/> grows by the bytes of pictures fingerprinted for the
    /// first time.
    /// </summary>
    public byte[]? Fingerprint(ref long fresh)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(_bytes);
        foreach (var p in _pictures)
        {
            if (PictureFingerprint.Of((ImageSource)p, ref fresh) is not { } id) return null;
            hash.AppendData(id);
        }
        return hash.GetHashAndReset();
    }
    public override int GetHashCode() => _bytes.Length;

    private sealed class Writer
    {
        private readonly MemoryStream _stream = new();
        private readonly BinaryWriter _w;
        public readonly List<object> Pictures = new();
        public Node? Root;
        private Node? _holder;
        private int At { get { _w.Flush(); return (int)_stream.Position; } }

        public Writer() => _w = new BinaryWriter(_stream);
        public byte[] Bytes() { _w.Flush(); return _stream.ToArray(); }

        private void Tag(byte t) => _w.Write(t);
        private void D(double v) => _w.Write(v);
        private void P(Point p) { D(p.X); D(p.Y); }
        private void R(Rect r) { _w.Write(r.IsEmpty); if (!r.IsEmpty) { D(r.X); D(r.Y); D(r.Width); D(r.Height); } }
        private void C(Color c) { _w.Write(c.A); _w.Write(c.R); _w.Write(c.G); _w.Write(c.B); }
        private void M(Transform? t)
        {
            _w.Write(t is not null);
            if (t is null) return;
            var m = t.Value;
            D(m.M11); D(m.M12); D(m.M21); D(m.M22); D(m.OffsetX); D(m.OffsetY);
        }

        /// <summary>
        /// What a frozen group says, written once: it cannot change, and a caption or emoji kept from frame to frame
        /// would otherwise be read again on every frame. The same bytes as writing it out in place.
        /// </summary>
        private static readonly ConditionalWeakTable<DrawingGroup, Part> Parts = new();
        private sealed record Part(byte[]? Bytes, object[] Pictures);

        public bool Drawing(Drawing d)
        {
            var (holder, node) = (_holder, new Node(d, At, Pictures.Count));
            if (holder is null) Root = node;
            else (holder.Children ??= new()).Add(node);
            _holder = node;
            bool known = Written(d);
            _holder = holder;
            (node.End, node.LastPicture) = (At, Pictures.Count);
            return known;
        }

        private bool Written(Drawing d)
        {
            switch (d)
            {
                case DrawingGroup g when g.IsFrozen:
                    var part = Parts.GetValue(g, static x =>
                    {
                        var w = new Writer();
                        return w.Group(x) ? new Part(w.Bytes(), w.Pictures.ToArray()) : new Part(null, Array.Empty<object>());
                    });
                    if (part.Bytes is null) return false;
                    _w.Write(part.Bytes);
                    Pictures.AddRange(part.Pictures);
                    return true;
                case DrawingGroup g:
                    return Group(g);
                case GeometryDrawing gd:
                    Tag(2);
                    return Brush(gd.Brush) && Pen(gd.Pen) && Geometry(gd.Geometry);
                case ImageDrawing img:
                    Tag(3);
                    R(img.Rect);
                    return Picture(img.ImageSource);
                case GlyphRunDrawing text:
                    Tag(4);
                    return Brush(text.ForegroundBrush) && Glyphs(text.GlyphRun);
                default:
                    return false; // video, or anything new
            }
        }

        public bool Group(DrawingGroup g)
        {
            Tag(1);
            if (g.BitmapEffect is not null || g.BitmapEffectInput is not null) return false;
            M(g.Transform);
            D(g.Opacity);
            if (!Brush(g.OpacityMask)) return false;
            if (!Geometry(g.ClipGeometry)) return false;
            _w.Write(g.GuidelineSet is not null);
            if (g.GuidelineSet is { } gs)
            {
                _w.Write(gs.GuidelinesX?.Count ?? 0); foreach (var x in gs.GuidelinesX ?? new DoubleCollection()) D(x);
                _w.Write(gs.GuidelinesY?.Count ?? 0); foreach (var y in gs.GuidelinesY ?? new DoubleCollection()) D(y);
            }
            _w.Write((int)RenderOptions.GetBitmapScalingMode(g));
            _w.Write((int)RenderOptions.GetEdgeMode(g));
            _w.Write((int)RenderOptions.GetClearTypeHint(g));
            _w.Write((int)RenderOptions.GetCachingHint(g));
            _w.Write((int)TextOptions.GetTextFormattingMode(g));
            _w.Write((int)TextOptions.GetTextRenderingMode(g));
            _w.Write((int)TextOptions.GetTextHintingMode(g));
            if (_holder is { } node && ReferenceEquals(node.Drawing, g)) (node.Head, node.HeadPicture, node.Children) = (At, Pictures.Count, new());
            _w.Write(g.Children.Count);
            foreach (var child in g.Children)
                if (!Drawing(child)) return false;
            return true;
        }

        private bool Picture(ImageSource? source)
        {
            _w.Write(source is not null);
            if (source is null) return true;
            if (!source.IsFrozen) return false; // a picture that can still change might differ while being the same object
            Pictures.Add(source);
            return true;
        }

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> FontVersions = new();

        /// <summary>The font file's size and when it last changed, so a font updated in place gives frames a new key.</summary>
        private static string FontVersion(Uri font) => FontVersions.GetOrAdd(font.AbsoluteUri, _ =>
        {
            try
            {
                if (!font.IsFile) return "";
                var file = new FileInfo(font.LocalPath);
                return file.Exists ? FormattableString.Invariant($"{file.Length}@{file.LastWriteTimeUtc.Ticks}") : "";
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return ""; }
        });

        private bool Glyphs(GlyphRun? run)
        {
            _w.Write(run is not null);
            if (run is null) return true;
            _w.Write(run.GlyphTypeface.FontUri.AbsoluteUri);
            _w.Write(FontVersion(run.GlyphTypeface.FontUri));
            _w.Write((int)run.GlyphTypeface.StyleSimulations);
            D(run.FontRenderingEmSize);
            D(run.PixelsPerDip);
            P(run.BaselineOrigin);
            _w.Write(run.BidiLevel);
            _w.Write(run.IsSideways);
            _w.Write(run.DeviceFontName ?? "");
            _w.Write(run.GlyphIndices.Count); foreach (var i in run.GlyphIndices) _w.Write(i);
            _w.Write(run.AdvanceWidths.Count); foreach (var a in run.AdvanceWidths) D(a);
            _w.Write(run.GlyphOffsets?.Count ?? -1); foreach (var o in run.GlyphOffsets ?? Array.Empty<Point>()) P(o);
            return true;
        }

        private bool Pen(Pen? pen)
        {
            _w.Write(pen is not null);
            if (pen is null) return true;
            D(pen.Thickness); D(pen.MiterLimit);
            _w.Write((int)pen.StartLineCap); _w.Write((int)pen.EndLineCap); _w.Write((int)pen.DashCap); _w.Write((int)pen.LineJoin);
            _w.Write(pen.DashStyle is not null);
            if (pen.DashStyle is { } dash)
            {
                D(dash.Offset);
                _w.Write(dash.Dashes.Count); foreach (var x in dash.Dashes) D(x);
            }
            return Brush(pen.Brush);
        }

        private void BrushCommon(Brush b) { D(b.Opacity); M(b.Transform); M(b.RelativeTransform); }

        private bool Brush(Brush? brush)
        {
            switch (brush)
            {
                case null:
                    Tag(0);
                    return true;
                case SolidColorBrush s:
                    Tag(1); BrushCommon(s); C(s.Color);
                    return true;
                case GradientBrush gb:
                    Tag(gb is LinearGradientBrush ? (byte)2 : (byte)3);
                    BrushCommon(gb);
                    _w.Write((int)gb.MappingMode); _w.Write((int)gb.SpreadMethod); _w.Write((int)gb.ColorInterpolationMode);
                    _w.Write(gb.GradientStops.Count);
                    foreach (var stop in gb.GradientStops) { C(stop.Color); D(stop.Offset); }
                    if (gb is LinearGradientBrush lg) { P(lg.StartPoint); P(lg.EndPoint); return true; }
                    if (gb is RadialGradientBrush rg) { P(rg.Center); P(rg.GradientOrigin); D(rg.RadiusX); D(rg.RadiusY); return true; }
                    return false;
                case TileBrush tb when tb is ImageBrush or DrawingBrush:
                    Tag(tb is ImageBrush ? (byte)4 : (byte)5);
                    BrushCommon(tb);
                    R(tb.Viewport); R(tb.Viewbox);
                    _w.Write((int)tb.ViewportUnits); _w.Write((int)tb.ViewboxUnits); _w.Write((int)tb.TileMode);
                    _w.Write((int)tb.Stretch); _w.Write((int)tb.AlignmentX); _w.Write((int)tb.AlignmentY);
                    _w.Write((int)RenderOptions.GetBitmapScalingMode(tb)); _w.Write((int)RenderOptions.GetCachingHint(tb));
                    if (tb is ImageBrush ib) return Picture(ib.ImageSource);
                    var inner = ((DrawingBrush)tb).Drawing;
                    _w.Write(inner is not null);
                    if (inner is null) return true;
                    // Part of the brush, not of the picture: it has no place of its own.
                    var (holder, root) = (_holder, Root);
                    _holder = null;
                    bool known = Drawing(inner);
                    (_holder, Root) = (holder, root);
                    return known;
                default:
                    return false; // visual brushes and others
            }
        }

        private bool Geometry(Geometry? g)
        {
            switch (g)
            {
                case null:
                    Tag(0);
                    return true;
                case RectangleGeometry r:
                    Tag(1); M(r.Transform); R(r.Rect); D(r.RadiusX); D(r.RadiusY);
                    return true;
                case EllipseGeometry e:
                    Tag(2); M(e.Transform); P(e.Center); D(e.RadiusX); D(e.RadiusY);
                    return true;
                case LineGeometry l:
                    Tag(3); M(l.Transform); P(l.StartPoint); P(l.EndPoint);
                    return true;
                case GeometryGroup gg:
                    Tag(4); M(gg.Transform); _w.Write((int)gg.FillRule); _w.Write(gg.Children.Count);
                    foreach (var child in gg.Children)
                        if (!Geometry(child)) return false;
                    return true;
                case CombinedGeometry cg:
                    Tag(5); M(cg.Transform); _w.Write((int)cg.GeometryCombineMode);
                    return Geometry(cg.Geometry1) && Geometry(cg.Geometry2);
                case PathGeometry pg:
                    Tag(6);
                    return Path(pg);
                case StreamGeometry sg:
                    Tag(7); M(sg.Transform); _w.Write((int)sg.FillRule);
                    return Path(PathGeometry.CreateFromGeometry(sg));
                default:
                    return false;
            }
        }

        private bool Path(PathGeometry pg)
        {
            M(pg.Transform);
            _w.Write((int)pg.FillRule);
            _w.Write(pg.Figures.Count);
            foreach (var f in pg.Figures)
            {
                P(f.StartPoint); _w.Write(f.IsClosed); _w.Write(f.IsFilled);
                _w.Write(f.Segments.Count);
                foreach (var s in f.Segments)
                {
                    _w.Write(s.IsStroked); _w.Write(s.IsSmoothJoin);
                    switch (s)
                    {
                        case LineSegment l: Tag(1); P(l.Point); break;
                        case PolyLineSegment pl: Tag(2); Points(pl.Points); break;
                        case BezierSegment b: Tag(3); P(b.Point1); P(b.Point2); P(b.Point3); break;
                        case PolyBezierSegment pb: Tag(4); Points(pb.Points); break;
                        case QuadraticBezierSegment q: Tag(5); P(q.Point1); P(q.Point2); break;
                        case PolyQuadraticBezierSegment pq: Tag(6); Points(pq.Points); break;
                        case ArcSegment a:
                            Tag(7); P(a.Point); D(a.Size.Width); D(a.Size.Height); D(a.RotationAngle);
                            _w.Write(a.IsLargeArc); _w.Write((int)a.SweepDirection);
                            break;
                        default: return false;
                    }
                }
            }
            return true;
        }

        private void Points(PointCollection points) { _w.Write(points.Count); foreach (var p in points) P(p); }
    }
}

/// <summary>
/// A picture's fingerprint: a hash of its size, pixel format and every pixel (a drawn picture by its drawing). Worked
/// out once for each picture, however many frames show it.
/// </summary>
internal static class PictureFingerprint
{
    private static readonly ConditionalWeakTable<ImageSource, byte[]> Known = new();

    /// <summary>
    /// A tiny picture standing in for one whose fingerprint is known without making it: its fingerprint is that of
    /// <paramref name="madeFrom"/>, a full description of everything the real picture is made from.
    /// </summary>
    public static BitmapSource StandIn(string madeFrom)
    {
        var stand = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Pbgra32, null, new byte[4], 4);
        stand.Freeze();
        Known.AddOrUpdate(stand, SHA256.HashData(System.Text.Encoding.UTF8.GetBytes("stand-in|" + madeFrom)));
        return stand;
    }

    /// <summary>Gives a real picture the fingerprint its stand-in has, so it is known the same whichever a frame was described with.</summary>
    public static void NameAs(BitmapSource picture, string madeFrom) =>
        Known.AddOrUpdate(picture, SHA256.HashData(System.Text.Encoding.UTF8.GetBytes("stand-in|" + madeFrom)));

    /// <summary>
    /// The picture known by what it is made from; a copy of it when it is already known as something else (a clip's last
    /// picture, asked for by a later number).
    /// </summary>
    public static BitmapSource Named(BitmapSource picture, string madeFrom)
    {
        var name = SHA256.HashData(System.Text.Encoding.UTF8.GetBytes("stand-in|" + madeFrom));
        var has = Known.GetValue(picture, _ => name);
        if (has.AsSpan().SequenceEqual(name)) return picture;
        var copy = new WriteableBitmap(picture);
        copy.Freeze();
        Known.AddOrUpdate(copy, name);
        return copy;
    }

    /// <summary>A picture's fingerprint in letters when it is already known; null otherwise.</summary>
    public static string? NameOf(ImageSource source) => Known.TryGetValue(source, out var known) ? Convert.ToHexString(known) : null;

    public static byte[]? Of(ImageSource source, ref long fresh)
    {
        if (Known.TryGetValue(source, out var known)) return known;
        byte[]? id;
        switch (source)
        {
            case BitmapSource bitmap:
            {
                int stride = (bitmap.PixelWidth * bitmap.Format.BitsPerPixel + 7) / 8;
                var pixels = GC.AllocateUninitializedArray<byte>(stride * bitmap.PixelHeight);
                bitmap.CopyPixels(pixels, stride, 0);
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                hash.AppendData(System.Text.Encoding.UTF8.GetBytes(FormattableString.Invariant(
                    $"bitmap {bitmap.PixelWidth}x{bitmap.PixelHeight} {bitmap.Format} {bitmap.DpiX} {bitmap.DpiY} ")));
                if (bitmap.Palette is { } palette)
                    foreach (var c in palette.Colors) hash.AppendData(new[] { c.A, c.R, c.G, c.B });
                hash.AppendData(pixels);
                id = hash.GetHashAndReset();
                fresh += pixels.Length;
                break;
            }
            case DrawingImage drawn when DrawingKey.Of(drawn.Drawing) is { } key && key.Fingerprint(ref fresh) is { } inner:
                id = SHA256.HashData(inner.Concat("drawing"u8.ToArray()).ToArray());
                break;
            default:
                return null;
        }
        Known.AddOrUpdate(source, id);
        return id;
    }
}
