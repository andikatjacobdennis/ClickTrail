using System.Windows;
using System.Windows.Media;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>
/// Small additions to code and memory scenes: the soft light around marked lines, the rule over a wrong and a right way,
/// and objects that nothing points to any more.
/// </summary>
public sealed partial class CompositionRenderer
{
    /// <summary>
    /// The marked lines of a code window as boxes, one for each run of lines marked alike, with how strongly each is
    /// marked: where the soft light goes. None when it is not asked for.
    /// </summary>
    private List<(Rect Box, double Share)> LitLines(Scene s, IReadOnlyList<FocusSpan> spans, double[] shares, int count, Rect panel, double top, double size, double lineHeight)
    {
        var found = new List<(Rect, double)>();
        if (!(s.CodeGlow ?? C.Canvas.CodeGlow)) return found;
        double Mark(int line)
        {
            double mark = s.HighlightLines is { } marked && marked.Contains(line + 1) ? 1 : 0;
            for (int j = 0; j < spans.Count; j++)
                if (line >= spans[j].From && line <= spans[j].To) mark = Math.Max(mark, shares[j]);
            return mark;
        }
        for (int from = 0, to; from < count; from = to)
        {
            double mark = Mark(from);
            for (to = from + 1; to < count && Math.Abs(Mark(to) - mark) < 0.001;) to++;
            if (mark > 0.001) found.Add((new Rect(panel.X, top + from * lineHeight - size * 0.15, panel.Width, (to - from) * lineHeight), mark));
        }
        return found;
    }

    /// <summary>
    /// The light of marked lines: strongest at their edge, gone about a line and a half away. It is drawn behind the
    /// window, where it shows past the window's sides, and in the window, under the text. Weaker than the tint of the
    /// lines themselves, so the code beside them reads as before.
    /// </summary>
    private static void DrawLineLight(DrawingContext dc, List<(Rect Box, double Share)> lit, double lineHeight, bool plain, bool inside)
    {
        var colour = !plain ? Color.FromRgb(0xFB, 0xBF, 0x24) : inside ? Color.FromRgb(0xFF, 0xF1, 0xB8) : Color.FromRgb(0xFF, 0xDD, 0x7A);
        double most = inside ? plain ? 0x9A : 0x15 : 0x48;
        foreach (var (box, share) in lit) DrawSoftEdge(dc, box, lineHeight * 1.6, colour, most * share, sides: !inside);
    }

    /// <summary>A light that starts at the edges of a box and fades away from them; without its sides, only above and under it.</summary>
    private static void DrawSoftEdge(DrawingContext dc, Rect box, double reach, Color colour, double most, bool sides)
    {
        // It falls quickly at first and then slowly, as light does; straight, its end would show as a line.
        var stops = new GradientStopCollection(Enumerable.Range(0, 9).Select(i => i / 8.0)
            .Select(x => new GradientStop(Color.FromArgb((byte)Math.Round(most * (1 - x) * (1 - x)), colour.R, colour.G, colour.B), x)));
        stops.Freeze();
        Brush Fading(double x1, double y1, double x2, double y2) => Frozen(new LinearGradientBrush(stops, new Point(x1, y1), new Point(x2, y2)));
        dc.DrawRectangle(Fading(0, 1, 0, 0), null, new Rect(box.X, box.Y - reach, box.Width, reach));
        dc.DrawRectangle(Fading(0, 0, 0, 1), null, new Rect(box.X, box.Bottom, box.Width, reach));
        if (!sides) return;
        dc.DrawRectangle(Fading(1, 0, 0, 0), null, new Rect(box.X - reach, box.Y, reach, box.Height));
        dc.DrawRectangle(Fading(0, 0, 1, 0), null, new Rect(box.Right, box.Y, reach, box.Height));
        foreach (var (x, y) in new[] { (1.0, 1.0), (0.0, 1.0), (1.0, 0.0), (0.0, 0.0) })
        {
            var corner = Frozen(new RadialGradientBrush(stops) { Center = new Point(x, y), GradientOrigin = new Point(x, y), RadiusX = 1, RadiusY = 1 });
            dc.DrawRectangle(corner, null, new Rect(x > 0 ? box.X - reach : box.Right, y > 0 ? box.Y - reach : box.Bottom, reach, reach));
        }
    }

    // ------------------------------------------------------------------ a design rule over two windows

    /// <summary>The rule a wrong-and-right scene shows, laid out as a heading; null when it has none.</summary>
    private FormattedText? RuleHeading(Scene s, double width)
    {
        if (string.IsNullOrWhiteSpace(s.Rule)) return null;
        string words = TitleWords(s.Rule.Trim());
        // As large as a heading is, or a little smaller when it would be cut off (a long rule in an upright frame).
        foreach (var (size, lines) in new[] { (40.0, 2), (35.0, 3), (30.0, 9) })
        {
            var t = Text(words, size * U, CardText, Bold, width, lines);
            if (Text(words, size * U, CardText, Bold, width, 9).Height > t.Height + 1) continue;
            t.TextAlignment = TextAlignment.Center;
            return t;
        }
        return null;
    }

    /// <summary>What is left of a scene's room under its rule.</summary>
    private Rect UnderRule(Scene s, Rect area)
    {
        if (RuleHeading(s, area.Width) is not { } t) return area;
        double head = t.Height + 28 * U;
        return new Rect(area.X, area.Y + head, area.Width, Math.Max(1, area.Height - head));
    }

    private void DrawRule(DrawingContext dc, int index, Scene s, double local)
    {
        var area = LessonArea(index);
        if (RuleHeading(s, area.Width) is not { } t) return;
        double a = _poster ? 1 : VideoPlan.Ease(Math.Clamp((local + 0.1) / 0.5, 0, 1));
        dc.PushOpacity(a);
        Put(dc, t, new Point(area.X, area.Y + (1 - a) * 10 * U));
        dc.Pop();
    }

    // ------------------------------------------------------------------ objects nothing uses any more

    private const string UnusedWord = "unused";

    /// <summary>The word in the corner of an object that nothing points to, before it fades.</summary>
    private static void DrawUnused(DrawingContext dc, Rect box, double rowH, double font)
    {
        var t = Text(UnusedWord, font * 0.85, Frozen(new SolidColorBrush(Color.FromRgb(0xFB, 0xBF, 0x24))), SemiBold, box.Width, 1);
        Put(dc, t, new Point(box.Right - t.Width - font * 0.56, box.Y + (rowH - t.Height) / 2));
    }

    /// <summary>What an object nobody uses still points to: its arrows fade with it.</summary>
    private void DrawArrowsOfUnused(DrawingContext dc, IEnumerable<HeapObject> unused, Dictionary<string, Rect> cellAt, Dictionary<string, Rect> objectAt, double appear, double rowH, double z)
    {
        if (appear <= 0) return;
        dc.PushOpacity(appear);
        foreach (var o in unused)
            foreach (var (cell, key) in Named(o.Fields, "h:" + o.Id + "."))
            {
                if (!cell.IsReference || cell.IsNull || !cellAt.TryGetValue(key, out var from) || !objectAt.TryGetValue(cell.Ref!, out var to)) continue;
                var (dot, exit, c1, c2, end) = ReferenceRoute(from, objectAt[o.Id], to, rowH, 50 * U * z);
                DrawReference(dc, dot, exit, c1, c2, end, 1, false, z);
            }
        dc.Pop();
    }
}
