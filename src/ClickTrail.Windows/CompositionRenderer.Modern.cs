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
            TileMode = TileMode.Tile, Viewport = new Rect(0, 0, step, step), ViewportUnits = BrushMappingMode.Absolute, Stretch = Stretch.None,
        };
        tile.Freeze();
        dc.DrawRectangle(tile, null, new Rect(0, 0, _width, _height));
        var vignette = new RadialGradientBrush(Color.FromArgb(0, 0, 0, 0), Color.FromArgb(light ? (byte)0x28 : (byte)0x70, 0, 0, 0)) { RadiusX = 0.75, RadiusY = 0.75 };
        vignette.Freeze();
        dc.DrawRectangle(vignette, null, new Rect(0, 0, _width, _height));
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

    // ------------------------------------------------------------------ words that arrive one by one

    /// <summary>Words laid out in lines no wider than <paramref name="maxWidth"/> (at most <paramref name="maxLines"/> lines).</summary>
    private static List<(FormattedText Word, double X, int Line)> LayOut(IEnumerable<FormattedText> words, double space, double maxWidth, int maxLines,
        out List<double> lineWidths)
    {
        var placed = new List<(FormattedText, double, int)>();
        lineWidths = new List<double> { 0 };
        foreach (var w in words)
        {
            double x = lineWidths[^1] == 0 ? 0 : lineWidths[^1] + space;
            if (lineWidths[^1] > 0 && x + w.Width > maxWidth)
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
    private double DrawRisingWords(DrawingContext dc, string text, double size, Brush brush, Typeface face, double maxWidth, bool centred, double left, double top, double t, int maxLines = 3)
    {
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => Text(w, size, brush, face, 100_000, 1)).ToList();
        if (words.Count == 0) return 0;
        double space = size * 0.27, lineHeight = words[0].Height;
        var placed = LayOut(words, space, maxWidth, maxLines, out var widths);
        for (int i = 0; i < placed.Count; i++)
        {
            var (word, x, line) = placed[i];
            double p = _poster ? 1 : VideoPlan.Ease(Math.Clamp((t - 0.075 * i) / 0.5, 0, 1));
            if (p <= 0) continue;
            double lineLeft = centred ? left + (maxWidth - widths[line]) / 2 : left;
            double y = top + line * lineHeight;
            dc.PushClip(new RectangleGeometry(new Rect(lineLeft + x - size * 0.2, y - size * 0.1, word.Width + size * 0.4, lineHeight + size * 0.2)));
            dc.PushOpacity(p);
            dc.DrawText(word, new Point(lineLeft + x, y + (1 - p) * lineHeight * 0.75));
            dc.Pop();
            dc.Pop();
        }
        return widths.Count * lineHeight;
    }

    // ------------------------------------------------------------------ the end screen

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
            var eyebrow = Text(sub, 30 * U, new SolidColorBrush(Accent), SemiBold, _width * 0.83, 1);
            dc.PushOpacity(In(0));
            dc.DrawText(eyebrow, new Point(left, y + (1 - In(0)) * 14 * U));
            dc.Pop();
            y += eyebrow.Height + 8 * U;
        }
        if (C.Canvas.CardAnimation == CardAnimation.Words || s.Animation == CardAnimation.Words)
            DrawRisingWords(dc, s.Title ?? "", 64 * U, text, Bold, _width * 0.83, false, left, y, local - 0.1, 1);
        else
        {
            dc.PushOpacity(In(0.05));
            dc.DrawText(Text(s.Title ?? "", 64 * U, text, Bold, _width * 0.83, 1), new Point(left, y + (1 - In(0.05)) * 20 * U));
            dc.Pop();
        }

        double slotW = _width * 0.30, slotH = slotW * 9 / 16, round = _width * 0.13, gap = _width * 0.05;
        double rowY = _height * 0.58 - slotH / 2;
        var labels = new[] { "Watch next", "Subscribe", "More videos" };
        for (int i = 0; i < 3 && i < s.Points.Count; i++) labels[i] = s.Points[i].Text;
        var fill = new SolidColorBrush(light ? Color.FromArgb(0x10, 0, 0, 0) : Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF));
        var edge = new Pen(new SolidColorBrush(light ? Color.FromArgb(0x40, 0, 0, 0) : Color.FromArgb(0x48, 0xFF, 0xFF, 0xFF)), 2 * U);
        var mark = new SolidColorBrush(light ? Color.FromArgb(0x38, 0, 0, 0) : Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF));
        var accent = Accent;
        double x = left;
        for (int i = 0; i < 3; i++)
        {
            double p = In(0.35 + 0.15 * i);
            bool video = i != 1;
            double w = video ? slotW : round, h = video ? slotH : round;
            double top = rowY + (slotH - h) / 2 + (1 - p) * 30 * U;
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
            dc.DrawText(label, new Point(x + (w - label.Width) / 2, rowY + slotH + 22 * U + (1 - p) * 30 * U));
            dc.Pop();
            dc.Pop();
            x += w + gap;
        }
    }

    // ------------------------------------------------------------------ captions a word at a time

    /// <summary>
    /// The words being said, a few at a time in bold on a dark band: the word being said now on an accent-coloured
    /// pill that swells a little as it starts, the words still to come a little dimmer.
    /// </summary>
    private void DrawWordCaption(DrawingContext dc, (IReadOnlyList<TimedWord> Words, int Spoken, double SpokenFor) caption, (double Left, double Right)? presenter)
    {
        double padX = 24 * U, padY = 12 * U, size = 42 * U * CaptionScale;
        double left = 26 * U, right = SafeRight - 26 * U;
        if (C.Brand.Watermark is { Length: > 0 } mark && WatermarkCorner is Corner.BottomLeft or Corner.BottomRight)
        {
            double mw = Text(mark, 24 * U, Brushes.White, SemiBold, _width * 0.4, 1).Width + 30 * U;
            if (WatermarkCorner == Corner.BottomRight) right -= mw; else left += mw;
        }
        if (presenter is { } span)
        {
            if ((span.Left + span.Right) / 2 < _width / 2) left = Math.Max(left, span.Right + 16 * U);
            else right = Math.Min(right, span.Left - 16 * U);
        }
        var face = C.Canvas.ReadableFont ? new Typeface(new FontFamily("Verdana"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal) : Bold;
        var white = new SolidColorBrush(Color.FromRgb(0xFA, 0xF7, 0xEE));
        var onAccent = ContrastOn(Accent);
        var words = caption.Words.Select((w, i) => Text(w.Text, size, i == caption.Spoken ? onAccent : white, face, 100_000, 1)).ToList();
        double space = size * 0.4;                                        // room for the pill without touching its neighbours
        double widest = Math.Max(_width * 0.3, Math.Min(_width * (Shape == VideoShape.Wide ? 0.7 : 0.84), right - left - padX * 2));
        var placed = LayOut(words, space, widest, 2, out var widths);
        double lineHeight = words[0].Height, blockWidth = widths.Max(), blockHeight = widths.Count * lineHeight;
        double w = blockWidth + padX * 2, h = blockHeight + padY * 2;
        double bx = Math.Max(left, Math.Min((_width - w) / 2, right - w));
        var box = new Rect(bx, SafeBottom - h - 26 * U, w, h);
        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0xC8, 0x10, 0x13, 0x1C)), null, box, 14 * U, 14 * U);
        var pill = new SolidColorBrush(Accent);
        for (int i = 0; i < placed.Count; i++)
        {
            var (word, x, line) = placed[i];
            var at = new Point(box.X + padX + (blockWidth - widths[line]) / 2 + x, box.Y + padY + line * lineHeight);
            if (i == caption.Spoken)
            {
                double swell = 1 + 0.07 * Math.Sin(Math.PI * Math.Clamp(caption.SpokenFor / 0.2, 0, 1));
                var r = new Rect(at.X - 6 * U, at.Y + lineHeight * 0.06, word.Width + 12 * U, lineHeight * 0.92);
                dc.PushTransform(new ScaleTransform(swell, swell, r.X + r.Width / 2, r.Y + r.Height / 2));
                dc.DrawRoundedRectangle(pill, null, r, 10 * U, 10 * U);
                dc.DrawText(word, at);
                dc.Pop();
            }
            else
            {
                if (i > caption.Spoken) dc.PushOpacity(0.72);
                dc.DrawText(word, at);
                if (i > caption.Spoken) dc.Pop();
            }
        }
    }

    // ------------------------------------------------------------------ a moving hand's blur

    /// <summary>
    /// The blur of a moving pointer: fainter copies of it along the way it went in the last half frame (as a camera's
    /// shutter sees a moving hand), drawn only when it moved far enough in that time for a blur to show.
    /// </summary>
    private void DrawHandBlur(DrawingContext dc, HandTrack hand, HandState now, double local, Func<double, double, Point> map)
    {
        double shutter = 0.5 / Math.Max(1, C.Canvas.Fps);
        if (hand.At(local - shutter) is not { } then) return;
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
