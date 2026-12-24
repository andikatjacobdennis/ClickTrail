using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>The hand on the mouse: the pointer as a person moves it, its clicks, and the drawings it makes.</summary>
public sealed partial class CompositionRenderer
{
    /// <summary>How long the finished picture takes to settle in once the button is let go.</summary>
    private const double SettleSeconds = 0.25;

    /// <summary>The picture after a drawing or a click: the overlay's step's screenshot or its image.</summary>
    private BitmapSource? AfterPicture(Overlay o) =>
        o.Step is { } n && _screenshots.TryGetValue(n, out var path) ? Image(path, fix: _drawingFix) : Image(o.Image, fix: _drawingFix);

    private static RevealKind RevealOf(Overlay draw, BitmapSource? after) =>
        draw.Reveal ?? (after is null ? RevealKind.Ink : RevealKind.Stroke);

    /// <summary>
    /// The picture the screen shows under everything else at <paramref name="local"/>: the scene's picture, or the
    /// picture after the latest click that changed the screen or drawing that is over (and, when
    /// <paramref name="settled"/>, has settled in).
    /// </summary>
    private BitmapSource ScreenNow(HandTrack? hand, BitmapSource image, double local, bool settled = true)
    {
        if (hand is null) return image;
        var shown = image;
        double latest = double.NegativeInfinity;
        foreach (var s in hand.Strokes)
        {
            double at = settled ? s.End + SettleSeconds : s.End;
            if (local >= at && at >= latest && AfterPicture(s.Overlay) is { } after && RevealOf(s.Overlay, after) != RevealKind.Ink)
                (shown, latest) = (after, at);
        }
        foreach (var c in hand.Changes)
            if (local >= c.At && c.At >= latest && AfterPicture(c.Pointer) is { } after)
                (shown, latest) = (after, c.At);
        return shown;
    }

    /// <summary>Draws a screen picture in the screen's place, on the frame's pixel grid when it can be.</summary>
    private void DrawScreenPicture(DrawingContext dc, BitmapSource picture, Rect placed, Rect screen, double scale)
    {
        if (!DrawOnGrid(dc, picture, placed, screen))
            dc.DrawImage(scale > 1.05 ? Enlarged(picture, (int)Math.Min(3, Math.Ceiling(scale))) : picture, placed);
    }

    /// <summary>
    /// The drawings under way: the finished picture shows through under the pen (or grows with it, or ink is laid
    /// down), and when the button is let go the whole finished picture settles in.
    /// </summary>
    private void DrawStrokes(DrawingContext dc, HandTrack hand, BitmapSource image, Rect placed, Rect screen, double scale, double local)
    {
        // Image pixels to frame pixels.
        var toFrame = new MatrixTransform(scale, 0, 0, scale, placed.X, placed.Y);
        toFrame.Freeze();
        foreach (var s in hand.Strokes)
        {
            if (local < s.Start) break;
            var current = ScreenNow(hand, image, s.Start, settled: false); // what the screen showed as the pen went down
            var o = s.Overlay;
            var after = AfterPicture(o);
            var reveal = RevealOf(o, after);
            double t = Math.Min(local - s.Start, s.Stroke.Seconds);
            if (reveal == RevealKind.Ink)
            {
                // Ink stays: a teacher's mark on the screen.
                var ink = ColourOf(o.Color, Accent);
                var pen = new Pen(new SolidColorBrush(ink), o.Size ?? 6) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
                pen.Freeze();
                dc.PushTransform(toFrame);
                if (ByHand.Is(o.Write))
                {
                    PutMark(dc, o.Write == "pen" ? "plain" : o.Write!, DrawnPath(s.Stroke, t), o.Size ?? 6, ink, 46 * U / scale);
                    if (o.Write == "chalk" && !_poster)
                        DrawFallingDust(dc, x => x >= s.Start && x < s.Start + s.Stroke.Seconds && s.Stroke.At(x - s.Start) is var (dustX, dustY, _) ? new Point(dustX, dustY) : null, local, ink, 46 * U / scale, ByHand.Seed("draw"));
                }
                else dc.DrawGeometry(null, pen, DrawnPath(s.Stroke, t));
                dc.Pop();
                continue;
            }
            if (after is null) continue;
            if (local >= s.End + SettleSeconds) continue; // already the screen's picture (see ScreenNow)
            var changes = Changes(current, after);
            switch (reveal)
            {
                case RevealKind.Stroke:
                {
                    // The finished picture's new pixels, seen through a brush-wide band along the way drawn so far.
                    var brush = new Pen(Brushes.Black, o.Size ?? 36) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
                    var band = DrawnPath(s.Stroke, t).GetWidenedPathGeometry(brush, 0.25, ToleranceType.Absolute);
                    band.Transform = toFrame;
                    dc.PushClip(band);
                    DrawScreenPicture(dc, changes, placed, screen, scale);
                    dc.Pop();
                    break;
                }
                case RevealKind.Stretch:
                {
                    // What changed grows from where the drag began to the pen, as a shape does while it is dragged out.
                    var (tipX, tipY, _) = s.Stroke.At(t);
                    var first = s.Stroke.First;
                    var last = s.Stroke.Last;
                    double margin = (o.Size ?? 12) / 2;
                    double Share(double tip, double from, double to) => Math.Abs(to - from) < 2 ? 1 : (tip - from) / (to - from);
                    double sx = Share(tipX, first.X, last.X), sy = Share(tipY, first.Y, last.Y);
                    var whole = new Rect(new Point(first.X, first.Y), new Point(last.X, last.Y));
                    whole.Inflate(margin, margin);
                    var at = new Point(placed.X + first.X * scale, placed.Y + first.Y * scale);
                    dc.PushTransform(new MatrixTransform(sx, 0, 0, sy, at.X * (1 - sx), at.Y * (1 - sy)));
                    dc.PushClip(new RectangleGeometry(new Rect(placed.X + whole.X * scale, placed.Y + whole.Y * scale, whole.Width * scale, whole.Height * scale)));
                    dc.DrawImage(changes, placed);
                    dc.Pop();
                    dc.Pop();
                    break;
                }
            }
            // The button is let go: the whole finished picture settles in.
            double settle = (local - s.End) / SettleSeconds;
            if (settle > 0)
            {
                dc.PushOpacity(Math.Clamp(settle, 0, 1));
                DrawScreenPicture(dc, after, placed, screen, scale);
                dc.Pop();
            }
        }
    }

    /// <summary>The way the pen has gone in its first <paramref name="t"/> seconds, in image pixels.</summary>
    private static StreamGeometry DrawnPath(Stroke stroke, double t)
    {
        var (x, y, passed) = stroke.At(t);
        var pts = stroke.Points;
        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            g.BeginFigure(new Point(pts[0].X, pts[0].Y), false, false);
            var last = pts[0];
            for (int i = 1; i < Math.Min(passed, pts.Count); i++)
            {
                g.LineTo(new Point(pts[i].X, pts[i].Y), true, true);
                last = pts[i];
            }
            // The line on to the pen; where the pen has only just gone down, a dot (a line too short to see).
            bool still = Math.Abs(x - last.X) + Math.Abs(y - last.Y) < 0.01;
            g.LineTo(new Point(still ? x + 0.01 : x, y), true, true);
        }
        geometry.Freeze();
        return geometry;
    }

    /// <summary>The last few pictures of what a drawing changed, most recent first.</summary>
    private readonly List<(BitmapSource Before, BitmapSource After, BitmapSource Changes)> _changes = new();

    /// <summary>
    /// The pixels of <paramref name="after"/> that differ from <paramref name="before"/> (and the pixel around each, for
    /// soft edges), everything else see-through: what the drawing added, to show through under the pen.
    /// </summary>
    internal BitmapSource Changes(BitmapSource before, BitmapSource after)
    {
        int found = _changes.FindIndex(c => ReferenceEquals(c.Before, before) && ReferenceEquals(c.After, after));
        if (found >= 0) return _changes[found].Changes;
        int w = before.PixelWidth, h = before.PixelHeight;
        static int[] Pixels(BitmapSource b, int w, int h)
        {
            BitmapSource src = b.PixelWidth == w && b.PixelHeight == h ? b
                : new TransformedBitmap(b, new ScaleTransform(w / (double)b.PixelWidth, h / (double)b.PixelHeight));
            if (src.Format != PixelFormats.Pbgra32) src = new FormatConvertedBitmap(src, PixelFormats.Pbgra32, null, 0);
            var px = new int[w * h];
            src.CopyPixels(px, w * 4, 0);
            return px;
        }
        var a = Pixels(before, w, h);
        var b = Pixels(after, w, h);
        var changed = new bool[w * h];
        for (int i = 0; i < a.Length; i++)
        {
            int p = a[i], q = b[i];
            int d = Math.Max(Math.Max(Math.Abs((p & 0xFF) - (q & 0xFF)), Math.Abs((p >> 8 & 0xFF) - (q >> 8 & 0xFF))),
                Math.Max(Math.Abs((p >> 16 & 0xFF) - (q >> 16 & 0xFF)), Math.Abs((p >> 24 & 0xFF) - (q >> 24 & 0xFF))));
            changed[i] = d > 16;
        }
        var output = new int[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                bool near = false;
                for (int dy = -1; dy <= 1 && !near; dy++)
                    for (int dx = -1; dx <= 1 && !near; dx++)
                    {
                        int nx = x + dx, ny = y + dy;
                        near = nx >= 0 && ny >= 0 && nx < w && ny < h && changed[ny * w + nx];
                    }
                if (near) output[y * w + x] = b[y * w + x];
            }
        var picture = BitmapSource.Create(w, h, before.DpiX, before.DpiY, PixelFormats.Pbgra32, null, output, w * 4);
        picture.Freeze();
        _changes.Insert(0, (before, after, picture));
        if (_changes.Count > 3) _changes.RemoveAt(3);
        return picture;
    }

    /// <summary>The ripple of each click the hand makes (inside the screen, under the pointer).</summary>
    private void DrawHandClicks(DrawingContext dc, HandTrack hand, Func<double, double, Point> map, double local)
    {
        foreach (var c in hand.Clicks)
        {
            double r = (local - c.At) / 0.9;
            if (r is <= 0 or >= 1) continue;
            var accent = Accent;
            var at = map(c.X, c.Y);
            dc.DrawEllipse(null, new Pen(new SolidColorBrush(Color.FromArgb((byte)(230 * (1 - r)), accent.R, accent.G, accent.B)), 6 * U), at, (14 + 70 * r) * U, (14 + 70 * r) * U);
            dc.DrawEllipse(new SolidColorBrush(Color.FromArgb((byte)(170 * (1 - r)), accent.R, accent.G, accent.B)), null, at, 11 * U, 11 * U);
        }
    }

    /// <summary>The pointer where the hand has it, in the look it has, a little smaller while the button is down.</summary>
    private void DrawHand(DrawingContext dc, HandState state, Point at)
    {
        double scale = 1 - 0.12 * state.Press;
        dc.PushOpacity(state.Opacity);
        switch (state.Cursor)
        {
            case CursorShape.Cross: DrawCross(dc, at, scale); break;
            case CursorShape.Pen: DrawPen(dc, at, scale); break;
            case CursorShape.Beam: DrawBeam(dc, at, scale); break;
            default: DrawPointer(dc, at, scale); break;
        }
        dc.Pop();
    }

    private static readonly Brush CursorInk = Frozen(new SolidColorBrush(Color.FromRgb(0x11, 0x11, 0x11)));
    private static readonly Brush CursorShadow = Frozen(new SolidColorBrush(Color.FromArgb(0x50, 0, 0, 0)));
    private static Brush Frozen(Brush b) { b.Freeze(); return b; }

    /// <summary>A thin cross for precise work (drawing, selecting), white edged so it shows on any colour.</summary>
    private void DrawCross(DrawingContext dc, Point at, double scale)
    {
        double r = 13 * U * scale, gap = 3 * U * scale;
        var lines = new StreamGeometry();
        using (var g = lines.Open())
        {
            g.BeginFigure(new Point(at.X - r, at.Y), false, false); g.LineTo(new Point(at.X - gap, at.Y), true, false);
            g.BeginFigure(new Point(at.X + gap, at.Y), false, false); g.LineTo(new Point(at.X + r, at.Y), true, false);
            g.BeginFigure(new Point(at.X, at.Y - r), false, false); g.LineTo(new Point(at.X, at.Y - gap), true, false);
            g.BeginFigure(new Point(at.X, at.Y + gap), false, false); g.LineTo(new Point(at.X, at.Y + r), true, false);
        }
        dc.DrawGeometry(null, new Pen(Brushes.White, 4.5 * U) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, lines);
        dc.DrawGeometry(null, new Pen(CursorInk, 2 * U), lines);
    }

    /// <summary>A pencil, its point on the spot being drawn.</summary>
    private void DrawPen(DrawingContext dc, Point at, double scale)
    {
        double k = 1.5 * U * scale;
        // Drawn pointing down and to the left, along a 45° line up from the point.
        Point P(double along, double side) => new(at.X + (along + side) * k * 0.7071, at.Y + (-along + side) * k * 0.7071);
        var body = new StreamGeometry();
        using (var g = body.Open())
        {
            g.BeginFigure(P(0, 0), true, true);
            g.LineTo(P(7, -3.2), true, true);
            g.LineTo(P(27, -3.2), true, true);
            g.LineTo(P(27, 3.2), true, true);
            g.LineTo(P(7, 3.2), true, true);
        }
        var shadow = body.Clone();
        shadow.Transform = new TranslateTransform(2 * U, 3 * U);
        dc.DrawGeometry(CursorShadow, null, shadow);
        dc.DrawGeometry(Brushes.White, new Pen(CursorInk, 1.6 * U) { LineJoin = PenLineJoin.Round }, body);
        var tip = new StreamGeometry();
        using (var g = tip.Open())
        {
            g.BeginFigure(P(0, 0), true, true);
            g.LineTo(P(3, -1.4), true, true);
            g.LineTo(P(3, 1.4), true, true);
        }
        dc.DrawGeometry(CursorInk, null, tip);
        dc.DrawLine(new Pen(CursorInk, 1.4 * U), P(7, -3.2), P(7, 3.2));
    }

    /// <summary>The text bar (an I-beam), centred on the spot.</summary>
    private void DrawBeam(DrawingContext dc, Point at, double scale)
    {
        double h = 12 * U * scale, w = 4 * U * scale;
        var beam = new StreamGeometry();
        using (var g = beam.Open())
        {
            g.BeginFigure(new Point(at.X - w, at.Y - h), false, false); g.LineTo(new Point(at.X + w, at.Y - h), true, false);
            g.BeginFigure(new Point(at.X, at.Y - h), false, false); g.LineTo(new Point(at.X, at.Y + h), true, false);
            g.BeginFigure(new Point(at.X - w, at.Y + h), false, false); g.LineTo(new Point(at.X + w, at.Y + h), true, false);
        }
        dc.DrawGeometry(null, new Pen(Brushes.White, 4.5 * U) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, beam);
        dc.DrawGeometry(null, new Pen(CursorInk, 2 * U), beam);
    }
}
