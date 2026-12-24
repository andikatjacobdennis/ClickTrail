using System.Globalization;
using System.Windows;
using System.Windows.Media;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>
/// The modern look: glowing and dotted backdrops, titles that arrive word by word, captions that light up each word as
/// it is said, an end screen with room for end-screen links, and the soft blur of a moving pointer.
/// </summary>
public sealed partial class CompositionRenderer
{
    // ------------------------------------------------------------------ backdrops

    /// <summary>Soft glows of the accent colour (and two near it on the colour wheel) over the background.</summary>
    private void DrawMesh(DrawingContext dc)
    {
        var accent = Accent;
        var frame = new Rect(0, 0, _width, _height);
        foreach (var (colour, x, y, rx, ry, strength) in new[]
                 {
                     (accent, 0.10, 0.08, 0.75, 0.95, 0.34),
                     (HueShift(accent, 55), 0.98, 0.98, 0.70, 0.90, 0.26),
                     (HueShift(accent, -40), 0.88, 0.02, 0.45, 0.55, 0.16),
                 })
        {
            byte a = (byte)(255 * strength);
            var glow = new RadialGradientBrush
            {
                Center = new Point(x, y), GradientOrigin = new Point(x, y), RadiusX = rx, RadiusY = ry,
                GradientStops =
                {
                    new GradientStop(Color.FromArgb(a, colour.R, colour.G, colour.B), 0),
                    new GradientStop(Color.FromArgb((byte)(a * 0.42), colour.R, colour.G, colour.B), 0.45),
                    new GradientStop(Color.FromArgb(0, colour.R, colour.G, colour.B), 1),
                },
            };
            glow.Freeze();
            dc.DrawRectangle(glow, null, frame);
        }
    }

    /// <summary>A faint grid of dots, darker towards the edges so the middle draws the eye.</summary>
    private void DrawDots(DrawingContext dc)
    {
        bool light = CardText is SolidColorBrush { Color.R: < 0x80 };
        double step = Math.Round(30 * U);
        var dot = new GeometryDrawing(new SolidColorBrush(light ? Color.FromArgb(0x22, 0, 0, 0) : Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF)), null,
            new EllipseGeometry(new Point(step / 2, step / 2), 1.4 * U, 1.4 * U));
        var tile = new DrawingBrush(new DrawingGroup { Children = { new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, step, step))), dot } })
        {
            TileMode = TileMode.Tile, Viewport = new Rect(_drift % step, _drift / 2 % step, step, step), ViewportUnits = BrushMappingMode.Absolute, Stretch = Stretch.None,
        };
        tile.Freeze();
        dc.DrawRectangle(tile, null, new Rect(0, 0, _width, _height));
        var vignette = new RadialGradientBrush(Color.FromArgb(0, 0, 0, 0), Color.FromArgb(light ? (byte)0x28 : (byte)0x70, 0, 0, 0)) { RadiusX = 0.75, RadiusY = 0.75 };
        vignette.Freeze();
        dc.DrawRectangle(vignette, null, new Rect(0, 0, _width, _height));
    }

    /// <summary>
    /// A studio stage: a faint grid of lines, a soft pool of light above the middle, and edges a little darker so the
    /// eye goes to the middle. Strongest on a saturated background colour.
    /// </summary>
    private void DrawStage(DrawingContext dc)
    {
        bool light = CardText is SolidColorBrush { Color.R: < 0x80 };
        var frame = new Rect(0, 0, _width, _height);
        double step = Math.Round(64 * U), width = Math.Max(1, Math.Round(1.2 * U));
        var pen = new Pen(new SolidColorBrush(light ? Color.FromArgb(0x18, 0, 0, 0) : Color.FromArgb(0x1E, 0xFF, 0xFF, 0xFF)), width);
        var cell = new DrawingGroup
        {
            Children =
            {
                new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, step, step))),
                new GeometryDrawing(null, pen, new LineGeometry(new Point(0, width / 2), new Point(step, width / 2))),
                new GeometryDrawing(null, pen, new LineGeometry(new Point(width / 2, 0), new Point(width / 2, step))),
            },
        };
        var tile = new DrawingBrush(cell)
        {
            TileMode = TileMode.Tile, Viewport = new Rect(_drift % step, _drift / 2 % step, step, step), ViewportUnits = BrushMappingMode.Absolute,
            Viewbox = new Rect(0, 0, step, step), ViewboxUnits = BrushMappingMode.Absolute, Stretch = Stretch.None,
        };
        tile.Freeze();
        dc.DrawRectangle(tile, null, frame);
        var pool = new RadialGradientBrush
        {
            Center = new Point(0.5, 0.3), GradientOrigin = new Point(0.5, 0.3), RadiusX = 0.65, RadiusY = 0.8,
            GradientStops =
            {
                new GradientStop(Color.FromArgb(light ? (byte)0x55 : (byte)0x34, 0xFF, 0xFF, 0xFF), 0),
                new GradientStop(Color.FromArgb(light ? (byte)0x18 : (byte)0x10, 0xFF, 0xFF, 0xFF), 0.5),
                new GradientStop(Color.FromArgb(0, 0xFF, 0xFF, 0xFF), 1),
            },
        };
        pool.Freeze();
        dc.DrawRectangle(pool, null, frame);
        var edges = new RadialGradientBrush(Color.FromArgb(0, 0, 0, 0), Color.FromArgb(light ? (byte)0x22 : (byte)0x5A, 0, 0, 0)) { RadiusX = 0.85, RadiusY = 0.85 };
        edges.Freeze();
        dc.DrawRectangle(edges, null, frame);
    }

    /// <summary>The colour turned <paramref name="degrees"/> round the colour wheel, as light and as strong as before.</summary>
    internal static Color HueShift(Color c, double degrees)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), l = (max + min) / 2, d = max - min;
        if (d < 1e-6) return c;
        double s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
        double h = max == r ? (g - b) / d + (g < b ? 6 : 0) : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
        h = ((h * 60 + degrees) % 360 + 360) % 360 / 360;
        double q = l < 0.5 ? l * (1 + s) : l + s - l * s, p = 2 * l - q;
        double Channel(double t)
        {
            t = (t % 1 + 1) % 1;
            return t < 1 / 6.0 ? p + (q - p) * 6 * t : t < 0.5 ? q : t < 2 / 3.0 ? p + (q - p) * (2 / 3.0 - t) * 6 : p;
        }
        return Color.FromArgb(c.A, (byte)Math.Round(Channel(h + 1 / 3.0) * 255), (byte)Math.Round(Channel(h) * 255), (byte)Math.Round(Channel(h - 1 / 3.0) * 255));
    }

    // ------------------------------------------------------------------ marked titles

    /// <summary>The slanted serif an accent word is drawn in (the first of these the computer has).</summary>
    private static readonly FontFamily AccentFamily = new("Georgia, Cambria, Times New Roman");

    /// <summary>
    /// The text with its accent marks applied (see <see cref="TitleMarks"/>): the slanted serif in <paramref name="accent"/>.
    /// <paramref name="offset"/> is where the text starts in the title the marks were found in (a single word of it, say);
    /// marks past its end are left out. Highlighted stretches keep their look: their stroke is drawn behind them.
    /// </summary>
    private static FormattedText Marked(FormattedText t, IReadOnlyList<TitleMarks.Span> marks, Brush accent, int offset = 0)
    {
        foreach (var s in marks)
        {
            int a = Math.Max(0, s.Start - offset), b = Math.Min(t.Text.Length, s.Start + s.Length - offset);
            if (b <= a || s.Highlight) continue;
            t.SetFontFamily(AccentFamily, a, b - a);
            t.SetFontStyle(FontStyles.Italic, a, b - a);
            t.SetFontWeight(FontWeights.Medium, a, b - a);
            t.SetForegroundBrush(accent, a, b - a);
            InkFormulae(t, accent, a, b - a);
        }
        return t;
    }

    /// <summary>
    /// Highlighter strokes behind the highlighted stretches of <paramref name="t"/> drawn at <paramref name="origin"/>: a
    /// band over the lower half of each line, wiping in from the left as <paramref name="p"/> goes from 0 to 1. Draw them
    /// before the text, so the letters stay on top.
    /// </summary>
    private void DrawHighlights(DrawingContext dc, FormattedText t, Point origin, IReadOnlyList<TitleMarks.Span> marks, double p)
    {
        if (p <= 0) return;
        foreach (var s in marks)
        {
            if (!s.Highlight) continue;
            int a = Math.Max(0, s.Start), b = Math.Min(t.Text.Length, s.Start + s.Length);
            // Word by word: the text engine joins a stretch that wraps into one outline, so its lines can't be told apart.
            var parts = new List<Rect>();
            for (int i = a; i < b;)
            {
                if (t.Text[i] == ' ') { i++; continue; }
                int end = i;
                while (end < b && t.Text[end] != ' ') end++;
                if (t.BuildHighlightGeometry(origin, i, end - i) is { } word) parts.Add(word.Bounds);
                i = end;
            }
            foreach (var line in Lines(parts))
                DrawBand(dc, line, p);
        }
    }

    /// <summary>Rectangles on the same line made into one, so a band is drawn once for each line.</summary>
    private static List<Rect> Lines(IEnumerable<Rect> parts)
    {
        var lines = new List<Rect>();
        foreach (var r in parts.Where(r => !r.IsEmpty).OrderBy(r => r.Y))
        {
            int i = lines.FindIndex(l => Math.Min(l.Bottom, r.Bottom) - Math.Max(l.Top, r.Top) > Math.Min(l.Height, r.Height) / 2);
            if (i < 0) lines.Add(r);
            else lines[i] = Rect.Union(lines[i], r);
        }
        return lines;
    }

    /// <summary>
    /// A highlighter stroke under the line of text in <paramref name="line"/>: a band over the lower half of the letters,
    /// <paramref name="p"/> of the way across from the left.
    /// </summary>
    private void DrawBand(DrawingContext dc, Rect line, double p)
    {
        var colour = Accent;
        var brush = new SolidColorBrush(Color.FromArgb(0x78, colour.R, colour.G, colour.B));
        double pad = line.Height * 0.08;
        var band = new Rect(line.X - pad, line.Y + line.Height * 0.48, (line.Width + 2 * pad) * p, line.Height * 0.42);
        if (band.Width > 0) dc.DrawRoundedRectangle(brush, null, band, band.Height * 0.25, band.Height * 0.25);
    }

    /// <summary>How far a title's highlighter strokes have wiped in: after its words have arrived.</summary>
    private double HighlightIn(double local, int words) =>
        _poster ? 1 : VideoPlan.Ease(Math.Clamp((local - 0.35 - 0.075 * words) / 0.45, 0, 1));

    // ------------------------------------------------------------------ words that arrive one by one

    /// <summary>
    /// Words laid out in lines no wider than <paramref name="maxWidth"/> (at most <paramref name="maxLines"/> lines); a
    /// word in <paramref name="breaks"/> (by its place) starts a new line, as the line break written before it asks.
    /// </summary>
    private static List<(FormattedText Word, double X, int Line)> LayOut(IEnumerable<FormattedText> words, double space, double maxWidth, int maxLines,
        out List<double> lineWidths, IReadOnlySet<int>? breaks = null)
    {
        var placed = new List<(FormattedText, double, int)>();
        lineWidths = new List<double> { 0 };
        int index = -1;
        foreach (var w in words)
        {
            index++;
            double x = lineWidths[^1] == 0 ? 0 : lineWidths[^1] + space;
            if (lineWidths[^1] > 0 && (x + w.Width > maxWidth || breaks?.Contains(index) == true))
            {
                if (lineWidths.Count == maxLines) break;
                lineWidths.Add(0);
                x = 0;
            }
            placed.Add((w, x, lineWidths.Count - 1));
            lineWidths[^1] = x + w.Width;
        }
        return placed;
    }

    /// <summary>
    /// A title whose words rise one after another into place from behind the line they sit on, starting
    /// <paramref name="t"/> seconds ago (none shown before). Returns the height used.
    /// </summary>
    private double DrawRisingWords(DrawingContext dc, string text, double size, Brush brush, Typeface face, double maxWidth, bool centred, double left, double top, double t, int maxLines = 3,
        IReadOnlyList<TitleMarks.Span>? marks = null, Brush? accent = null)
    {
        // Each word knows where it starts in the title, for its marks, and whether a line break comes before it.
        var starts = new List<int>();
        var breaks = new HashSet<int>();
        bool broken = false;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '\n') broken = true;
            if (char.IsWhiteSpace(text[i]) || i > 0 && !char.IsWhiteSpace(text[i - 1])) continue;
            if (broken) breaks.Add(starts.Count);
            broken = false;
            starts.Add(i);
        }
        marks ??= Array.Empty<TitleMarks.Span>();
        var words = text.Split(new[] { ' ', '\n', '\r', '\t' }, StringSplitOptions.RemoveEmptyEntries)
            .Select((w, i) => Marked(Text(w, size, brush, face, 100_000, 1), marks, accent ?? brush, starts[i])).ToList();
        if (words.Count == 0) return 0;
        double stroke = HighlightIn(t + 0.15, words.Count);
        // Lines are as tall as the plain letters, and every word sits on their baseline (an accent word's serif has a
        // different height above it).
        var plain = Text("x", size, brush, face, 100_000, 1);
        double space = size * 0.27, lineHeight = plain.Height;
        double Drop(FormattedText w) => plain.Baseline - w.Baseline;
        var placed = LayOut(words, space, maxWidth, maxLines, out var widths, breaks);
        double LineLeft(int line) => centred ? left + (maxWidth - widths[line]) / 2 : left;
        // Highlighter strokes: one band for each marked stretch on each line, under the words where they end up.
        if (stroke > 0)
            foreach (var s in marks.Where(m => m.Highlight))
            {
                var parts = new List<Rect>();
                for (int i = 0; i < placed.Count; i++)
                {
                    var (word, x, line) = placed[i];
                    int a = Math.Max(0, s.Start - starts[i]), b = Math.Min(word.Text.Length, s.Start + s.Length - starts[i]);
                    if (b <= a) continue;
                    double y = top + line * lineHeight;
                    if (word.BuildHighlightGeometry(new Point(LineLeft(line) + x, y + Drop(word)), a, b - a) is { } area)
                        parts.Add(new Rect(area.Bounds.X, y, area.Bounds.Width, lineHeight));
                }
                foreach (var band in Lines(parts)) DrawBand(dc, band, stroke);
            }
        for (int i = 0; i < placed.Count; i++)
        {
            var (word, x, line) = placed[i];
            double p = _poster ? 1 : VideoPlan.Ease(Math.Clamp((t - 0.075 * i) / 0.5, 0, 1));
            if (p <= 0) continue;
            double lineLeft = LineLeft(line);
            double y = top + line * lineHeight;
            dc.PushClip(new RectangleGeometry(new Rect(lineLeft + x - size * 0.2, y - size * 0.1, word.Width + size * 0.4, lineHeight + size * 0.2)));
            dc.PushOpacity(p);
            Put(dc, word, new Point(lineLeft + x, y + Drop(word) + (1 - p) * lineHeight * 0.75));
            dc.Pop();
            dc.Pop();
        }
        return widths.Count * lineHeight;
    }

    // ------------------------------------------------------------------ the end screen

    /// <summary>
    /// Where a video site puts its links over an end screen: a video, a round subscribe button and another video, in a
    /// picture of a size.
    /// </summary>
    private static Rect[] EndScreenPlaces(double width, double height)
    {
        double slotW = width * 0.30, slotH = slotW * 9 / 16, round = width * 0.13, gap = width * 0.05, left = width * 0.085, rowY = height * 0.58 - slotH / 2;
        return new[]
        {
            new Rect(left, rowY, slotW, slotH),
            new Rect(left + slotW + gap, rowY + (slotH - round) / 2, round, round),
            new Rect(left + slotW + round + gap * 2, rowY, slotW, slotH),
        };
    }

    /// <summary>The places a site's links will cover while a scene shows, in pixels of the frame; none for other scenes.</summary>
    internal IReadOnlyList<Rect> LinkPlaces(int scene)
    {
        if (Vertical || C.Scenes[scene] is not { Kind: SceneKind.Card, Layout: CardLayout.EndScreen }) return Array.Empty<Rect>();
        double k = (double)_place.Width / _width;
        return EndScreenPlaces(_width, _height).Select(r => new Rect(_place.X + r.X * k, _place.Y + r.Y * k, r.Width * k, r.Height * k)).ToList();
    }

    /// <summary>
    /// The closing card made for a video site's end screen: the title at the top, then two video-sized frames and a round
    /// one between them where the end-screen links go, each labelled underneath (the card's points, or plain defaults).
    /// </summary>
    private void DrawEndScreen(DrawingContext dc, Scene s, double local)
    {
        double In(double delay) => _poster ? 1 : VideoPlan.Ease(Math.Clamp((local - delay) / 0.6, 0, 1));
        double left = _width * 0.085, y = _height * 0.1;
        var text = CardText;
        bool light = text is SolidColorBrush { Color.R: < 0x80 };
        if (s.Subtitle is { Length: > 0 } sub)
        {
            var eyebrow = Text(sub, 30 * U, AccentOn(4.5), SemiBold, _width * 0.83, 1);   // small: it needs 4.5 : 1
            dc.PushOpacity(In(0));
            Put(dc, eyebrow, new Point(left, y + (1 - In(0)) * 14 * U));
            dc.Pop();
            y += eyebrow.Height + 8 * U;
        }
        var (plain, marks) = MarkedTitle(s.Title);
        var accentInk = new SolidColorBrush(Accent);
        var face = TitleFillOf(s) is null ? Bold : HeavyFace;
        var title = Marked(Text(plain, 64 * U, text, face, _width * 0.83, 1), marks, accentInk);
        bool words = C.Canvas.CardAnimation == CardAnimation.Words || s.Animation == CardAnimation.Words;
        double titleTop = y + (words ? 0 : (1 - In(0.05)) * 20 * U);
        var ink = FillTitle(s, title, new Point(left, titleTop), 64 * U, local, title, marks, accentInk) ?? text;
        if (words) DrawRisingWords(dc, plain, 64 * U, ink, face, _width * 0.83, false, left, y, local - 0.1, 1, marks, accentInk);
        else
        {
            dc.PushOpacity(In(0.05));
            Put(dc, title, new Point(left, titleTop));
            dc.Pop();
        }

        var places = EndScreenPlaces(_width, _height);
        double slotH = places[0].Height, gap = places[1].X - places[0].Right;
        double rowY = places[0].Y;
        var labels = new[] { "Watch next", "Subscribe", "More videos" };
        for (int i = 0; i < 3 && i < s.Points.Count; i++) labels[i] = s.Points[i].Text;
        var fill = new SolidColorBrush(light ? Color.FromArgb(0x10, 0, 0, 0) : Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF));
        var edge = new Pen(new SolidColorBrush(light ? Color.FromArgb(0x40, 0, 0, 0) : Color.FromArgb(0x48, 0xFF, 0xFF, 0xFF)), 2 * U);
        var mark = new SolidColorBrush(light ? Color.FromArgb(0x38, 0, 0, 0) : Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF));
        var accent = Accent;
        for (int i = 0; i < 3; i++)
        {
            double p = In(0.35 + 0.15 * i);
            bool video = i != 1;
            double x = places[i].X, w = places[i].Width, h = places[i].Height;
            double top = places[i].Y + (1 - p) * 30 * U;
            dc.PushOpacity(p);
            if (video)
            {
                var box = new Rect(x, top, w, h);
                dc.DrawRoundedRectangle(fill, edge, box, 18 * U, 18 * U);
                // A play mark says "a video goes here".
                double r = h * 0.12;
                var play = new StreamGeometry();
                using (var g = play.Open())
                {
                    g.BeginFigure(new Point(box.X + w / 2 - r * 0.6, box.Y + h / 2 - r), true, true);
                    g.LineTo(new Point(box.X + w / 2 + r, box.Y + h / 2), true, true);
                    g.LineTo(new Point(box.X + w / 2 - r * 0.6, box.Y + h / 2 + r), true, true);
                }
                dc.DrawGeometry(mark, null, play);
            }
            else
            {
                var centre = new Point(x + w / 2, top + h / 2);
                dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(0x38, accent.R, accent.G, accent.B)), new Pen(new SolidColorBrush(accent), 3 * U), centre, w / 2, h / 2);
            }
            var label = Text(labels[i], 30 * U, text, SemiBold, w + gap, 1);
            dc.PushOpacity(0.85);
            Put(dc, label, new Point(x + (w - label.Width) / 2, rowY + slotH + 22 * U + (1 - p) * 30 * U));
            dc.Pop();
            dc.Pop();
        }
    }

    // ------------------------------------------------------------------ a moving hand's blur

    /// <summary>
    /// The blur of a moving pointer: fainter copies of it along the way it went in the last half frame (as a camera's
    /// shutter sees a moving hand), drawn only when it moved far enough in that time for a blur to show.
    /// </summary>
    private void DrawHandBlur(DrawingContext dc, HandTrack hand, HandState now, double local, Func<double, double, Point> map)
    {
        double shutter = 0.5 / Math.Max(1, C.Canvas.Fps) * _actionRate;
        if (shutter <= 0 || hand.At(local - shutter) is not { } then) return;
        double distance = (map(now.X, now.Y) - map(then.X, then.Y)).Length;
        if (distance < 6 * U) return;
        int copies = (int)Math.Clamp(Math.Ceiling(distance / (5 * U)), 2, 10);
        double strength = Math.Min(0.3, 1.2 / copies);
        for (int k = copies; k >= 1; k--)
        {
            if (hand.At(local - shutter * k / copies) is not { } s) continue;
            DrawHand(dc, s with { Opacity = s.Opacity * strength * (1 - 0.5 * k / copies) }, map(s.X, s.Y));
        }
    }
}
