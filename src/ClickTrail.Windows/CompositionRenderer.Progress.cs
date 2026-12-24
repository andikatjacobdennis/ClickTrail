using System.Globalization;
using System.Windows;
using System.Windows.Media;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>How far the video is: the bar, the bar in chapters and the ring; and the card that opens a chapter.</summary>
public sealed partial class CompositionRenderer
{
    /// <summary>
    /// The bar along the bottom. Its end moves a whole pixel at a time: in a longer video it moves less than a pixel from
    /// frame to frame, which nobody can see, and which made every frame of a still picture differ from the one before.
    /// It is empty while the video opens and full while it closes.
    /// </summary>
    private void DrawProgress(DrawingContext dc, double time)
    {
        double bar = 6 * U, y = _height - bar;
        var rest = new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF));
        var done = new SolidColorBrush(Accent);
        double share = _timeline.Progress(time);
        // The chapters show while the lesson itself runs: the opening and the closing are those of every video that shares them.
        var chapters = C.Canvas.Progress == ProgressStyle.Chapters && !OpeningOrClosing(_timeline.At(time).Scene) ? _timeline.ChapterList() : Array.Empty<(double, double, string)>();
        if (chapters.Count < 2)
        {
            dc.DrawRectangle(rest, null, new Rect(0, y, _width, bar));
            if (Math.Round(_width * share) is > 0 and var full) dc.DrawRectangle(done, null, new Rect(0, y, full, bar));
            return;
        }
        // One piece for each chapter, with a small gap between them.
        double gap = Math.Min(5 * U, _width / (double)chapters.Count * 0.2);
        for (int i = 0; i < chapters.Count; i++)
        {
            double from = _timeline.Progress(chapters[i].Start), to = i + 1 < chapters.Count ? _timeline.Progress(chapters[i + 1].Start) : 1;
            double left = _width * from + (i == 0 ? 0 : gap / 2), right = _width * to - (i == chapters.Count - 1 ? 0 : gap / 2);
            if (right <= left) continue;
            dc.DrawRectangle(rest, null, new Rect(left, y, right - left, bar));
            double at = Math.Clamp((share - from) / Math.Max(1e-6, to - from), 0, 1);
            if (Math.Round((right - left) * at) is > 0 and var full) dc.DrawRectangle(done, null, new Rect(left, y, Math.Min(full, right - left), bar));
        }
    }

    /// <summary>A ring that is full when the video ends, starting at the top.</summary>
    private void DrawProgressRing(DrawingContext dc, Point middle, double radius, double time)
    {
        // Its end moves half a pixel at a time, for the same reason as the bar's.
        double steps = Math.Max(1, Math.Ceiling(4 * Math.PI * radius)), share = Math.Round(_timeline.Progress(time) * steps) / steps, thick = radius * 0.34;
        dc.DrawEllipse(null, new Pen(new SolidColorBrush(Color.FromArgb(0x50, 0xFF, 0xFF, 0xFF)), thick), middle, radius, radius);
        if (share <= 0) return;
        var pen = new Pen(new SolidColorBrush(Accent), thick) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        if (share >= 0.9995) { dc.DrawEllipse(null, pen, middle, radius, radius); return; }
        double turn = share * 2 * Math.PI;
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(new Point(middle.X, middle.Y - radius), false, false);
            c.ArcTo(new Point(middle.X + radius * Math.Sin(turn), middle.Y - radius * Math.Cos(turn)), new Size(radius, radius), 0, turn > Math.PI, SweepDirection.Clockwise, true, false);
        }
        g.Freeze();
        dc.DrawGeometry(null, pen, g);
    }

    /// <summary>"3 of 7", or "3 / 7" in a video of another language.</summary>
    private string PlaceOf(int number, int count) =>
        C.Language is { Length: > 0 } l && !l.StartsWith("en", StringComparison.OrdinalIgnoreCase) ? $"{number} / {count}" : $"{number} of {count}";

    /// <summary>
    /// The card that opens a chapter: its number, large, beside its name; its place in the video, and one mark for each
    /// chapter with those done and this one lit.
    /// </summary>
    private void DrawChapterCard(DrawingContext dc, int index, Scene s, double local)
    {
        var at = _timeline.ChapterAt(_timeline.Starts[index] + Math.Min(0.01, _timeline.Lengths[index] / 2));
        int number = at?.Number ?? 1, count = Math.Max(at?.Count ?? 1, number);
        double Come(double from, double takes = 0.6) => _poster ? 1 : VideoPlan.Ease(Math.Clamp((local - from) / takes, 0, 1));
        var accent = new SolidColorBrush(Accent);
        bool narrow = Shape != VideoShape.Wide;
        double middle = (SafeTop + SafeBottom) / 2, left = _width * 0.09;
        var figure = Text(number.ToString(CultureInfo.InvariantCulture), (narrow ? 260 : 360) * U, accent, Bold, 100_000, 1);
        // The digits themselves, without the room above and below them.
        var shape = figure.BuildGeometry(new Point(0, 0));
        var ink = shape.Bounds;
        double textLeft = narrow ? left : left + ink.Width + 90 * U, width = _width - textLeft - _width * 0.08;
        var (plain, marks) = MarkedTitle(string.IsNullOrWhiteSpace(s.Title) ? at?.Label : s.Title);
        var place = Text(PlaceOf(number, count), 32 * U, AccentOn(4.5), SemiBold, width, 1);
        var title = Marked(Text(plain.Length > 0 ? plain : " ", 72 * U, CardText, TitleFillOf(s) is null ? Bold : HeavyFace, width, 3), marks, accent);
        var under = s.Subtitle is { Length: > 0 } sub ? Text(TitleWords(sub), 34 * U, CardText, SemiBold, width, 2) : null;
        double dots = count is > 1 and <= 24 ? 44 * U : 0, gap = 18 * U;
        double tall = place.Height + gap + title.Height + (under is null ? 0 : gap + under.Height) + dots;
        double y = narrow ? middle - (tall + ink.Height + 50 * U) / 2 + ink.Height + 50 * U : middle - tall / 2;

        double p = Come(0);
        var to = new Point(left - ink.X, (narrow ? y - 50 * U - ink.Height : middle - ink.Height / 2) - ink.Y);
        dc.PushOpacity(p);
        dc.PushTransform(new TranslateTransform((1 - p) * -60 * U, 0));
        dc.PushTransform(new TranslateTransform(to.X, to.Y));
        dc.DrawGeometry(accent, null, shape);
        dc.Pop();
        dc.Pop();
        dc.Pop();
        if (!narrow)
        {
            double line = Come(0.15) * Math.Max(tall, ink.Height);
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0x55, Accent.R, Accent.G, Accent.B)), null, new Rect(textLeft - 48 * U, middle - line / 2, 4 * U, line), 2 * U, 2 * U);
        }
        void Rise(double from, Action draw)
        {
            double k = Come(from);
            dc.PushOpacity(k);
            dc.PushTransform(new TranslateTransform(0, (1 - k) * 26 * U));
            draw();
            dc.Pop();
            dc.Pop();
        }
        double row = y;
        Rise(0.2, () => Put(dc, place, new Point(textLeft, row)));
        row += place.Height + gap;
        FillTitle(s, title, new Point(textLeft, row), 72 * U, local, title, marks, accent);
        DrawTitleLight(dc, s, title, new Point(textLeft, row), local - 0.75);
        Rise(0.3, () => { DrawHighlights(dc, title, new Point(textLeft, row), marks, HighlightIn(local - 0.3, 3)); Put(dc, title, new Point(textLeft, row)); });
        DrawTitleSweep(dc, s, title, new Point(textLeft, row), local - 0.75);
        row += title.Height;
        if (under is not null)
        {
            row += gap;
            Rise(0.45, () => Put(dc, under, new Point(textLeft, row)));
            row += under.Height;
        }
        if (dots <= 0) return;
        double each = Math.Min(44 * U, (width - 10 * U * (count - 1)) / count);
        for (int i = 0; i < count; i++)
        {
            double k = Come(0.5 + i * 0.04, 0.3);
            var mark = new Rect(textLeft + i * (each + 10 * U), row + dots - 8 * U, each * k, 8 * U);
            dc.DrawRoundedRectangle(i < number ? accent : new SolidColorBrush(Color.FromArgb(0x50, 0x94, 0xA3, 0xB8)), null, mark, 4 * U, 4 * U);
        }
    }

    // ------------------------------------------------------------------ titles

    /// <summary>The ink of a card's title: the plain ink, or the video's two colours from one end of the words to the other.</summary>
    private Brush TitleInk(Scene s, Brush plain, double left, double width)
    {
        if ((s.TitleColors ?? C.Canvas.TitleColors) is not { Count: 2 } two) return plain;
        var brush = new LinearGradientBrush(ColourOf(two[0], Colors.White), ColourOf(two[1], Colors.White), new Point(left, 0), new Point(left + Math.Max(1, width), 0)) { MappingMode = BrushMappingMode.Absolute };
        brush.Freeze();
        return brush;
    }

    /// <summary>A band of light over the letters of a title, <paramref name="t"/> seconds after it landed.</summary>
    private void DrawTitleSweep(DrawingContext dc, Scene s, FormattedText title, Point at, double t)
    {
        double p = t / 0.95;
        if (_poster || p is <= 0 or >= 1 || !(s.TitleSweep ?? C.Canvas.TitleSweep)) return;
        var letters = title.BuildGeometry(at);
        DrawLight(dc, letters, letters.Bounds, p);
    }

    /// <summary>A band of light at <paramref name="p"/> (0 to 1) of its way over a shape.</summary>
    private static void DrawLight(DrawingContext dc, Geometry shape, Rect r, double p)
    {
        if (r.IsEmpty) return;
        double band = Math.Max(r.Height * 1.2, r.Width * 0.18), x = r.X - band * 1.5 + (r.Width + band * 3) * VideoPlan.Ease(p);
        var light = new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute, StartPoint = new Point(x - band / 2, 0), EndPoint = new Point(x + band / 2, band * 0.35) };
        light.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 0));
        light.GradientStops.Add(new GradientStop(Color.FromArgb(0xE6, 255, 255, 255), 0.5));
        light.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 1));
        dc.DrawGeometry(light, null, shape);
    }
}
