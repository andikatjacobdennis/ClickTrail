using System.Windows;
using System.Windows.Media;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>Pictures for the page of checks: one element alone, and the way a moving one takes, frame by frame.</summary>
public sealed partial class CompositionRenderer
{
    /// <summary>For the checks: only this element of a scene is drawn, on squares that show where it is clear.</summary>
    internal (int Scene, int Element)? Alone { get; set; }
    /// <summary>For the checks: the way this element takes is drawn over its scene.</summary>
    internal (int Scene, int Element)? WayOf { get; set; }

    private bool OnlyOne(int index) => Alone is { } a && a.Scene == index;

    private void DrawSquares(DrawingContext dc)
    {
        double q = 40 * U;
        dc.DrawRectangle(Fill(Color.FromRgb(0x2B, 0x33, 0x40)), null, new Rect(0, 0, _width, _height));
        for (int y = 0; y * q < _height; y++)
            for (int x = y % 2; x * q < _width; x += 2) dc.DrawRectangle(Fill(Color.FromRgb(0x36, 0x40, 0x4F)), null, new Rect(x * q, y * q, q, q));
    }

    /// <summary>The way an element takes: a dot for each frame, larger each tenth, from where it starts (green) to where it ends (red).</summary>
    private void DrawWay(DrawingContext dc, SceneNow now)
    {
        if (WayOf is not { } w || w.Scene != now.Index || w.Element >= now.Plan.Items.Count) return;
        var p = now.Plan.Items[w.Element];
        double from = p.Start, to = Math.Min(double.IsInfinity(p.End) ? now.Length : p.End, Math.Max(p.Motion.End, p.Start + 0.1)), step = 1.0 / C.Canvas.Fps;
        if (p.Element.With is not null || p.Element.Track is not null || p.Element.Formulas is not null) to = double.IsInfinity(p.End) ? now.Length : p.End;
        int count = Math.Min(2400, (int)Math.Round((to - from) / step));
        Point At(double t) { if (LiesOn(p.Element)) return MiddleOnSurface(now, p, t) ?? new Point(-_width, -_height); var s = StateOf(now, p, t); return new Point(s.X * _width, s.Y * _height); }
        var line = new StreamGeometry();
        using (var g = line.Open())
        {
            g.BeginFigure(At(from), false, false);
            for (int k = 1; k <= count; k++) g.LineTo(At(from + k * step), true, true);
        }
        // Seen small on the page: the marks are as large as the picture is narrow.
        double big = Math.Clamp(1920.0 / CheckStill, 1, 6) * U;
        dc.DrawGeometry(null, new Pen(new SolidColorBrush(Color.FromArgb(0x90, 0, 0, 0)), 3.4 * big), line);
        dc.DrawGeometry(null, new Pen(Brushes.White, 1 * big), line);
        for (int k = 0; k <= count; k++)
        {
            double share = count == 0 ? 0 : k / (double)count, r = (k % 10 == 0 ? 3.6 : 1.7) * big;
            var colour = Color.FromRgb((byte)(0x4A + (0xF8 - 0x4A) * share), (byte)(0xDE + (0x71 - 0xDE) * share), (byte)(0x80 + (0x71 - 0x80) * share));
            dc.DrawEllipse(new SolidColorBrush(colour), new Pen(Brushes.Black, 0.5 * big), At(from + k * step), r, r);
        }
    }

    /// <summary>About how wide the pictures of the checks are shown, in pixels.</summary>
    private const double CheckStill = 480;

    /// <summary>What an element is called in the checks: its id, its words or its kind.</summary>
    internal static string NameOf(Element e) =>
        e.Id ?? (e.Text is { Length: > 0 } text ? "\"" + (text.Length > 28 ? text[..27] + "…" : text) + "\"" : e.Icon ?? e.Type.ToString().ToLowerInvariant());
}
