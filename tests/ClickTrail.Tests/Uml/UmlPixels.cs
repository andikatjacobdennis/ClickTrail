using ClickTrail.Core.Video;

namespace ClickTrail.Tests.Uml;

/// <summary>
/// Checks the frame's pixels against the record of what was drawn, so that a record that says the right thing cannot
/// hide a picture that shows something else:
/// <list type="bullet">
/// <item>marker-fill: inside a filled mark is the line's ink, inside a hollow one the box colour;</item>
/// <item>line-pattern: along a dashed line the ink breaks again and again; along a solid one it does not.</item>
/// </list>
/// Made for the dark page the videos use by default (light ink on a dark ground).
/// </summary>
internal static class UmlPixels
{
    private static double Brightness((byte R, byte G, byte B) c) => (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255;

    public static List<string> Check(DrawnDiagram d)
    {
        var problems = new List<string>();
        foreach (var m in d.Record.Markers)
        {
            if (m.Kind is not (MarkerKind.HollowTriangle or MarkerKind.FilledTriangle or MarkerKind.HollowDiamond or MarkerKind.FilledDiamond)) continue;
            bool triangle = m.Kind is MarkerKind.HollowTriangle or MarkerKind.FilledTriangle;
            double back = m.Length * (triangle ? 0.62 : 0.5);
            var middle = (m.Tip.X - m.Toward.X * back, m.Tip.Y - m.Toward.Y * back);
            // The middle, and two points beside it, so that one stray pixel does not decide.
            var across = (-m.Toward.Y, m.Toward.X);
            double inner = new[] { -1.5, 0, 1.5 }.Select(s => Brightness(d.At(middle.Item1 + across.Item1 * s, middle.Item2 + across.Item2 * s))).Average();
            bool filled = m.Kind is MarkerKind.FilledTriangle or MarkerKind.FilledDiamond;
            if (filled != inner > 0.45) problems.Add($"marker-fill: the {m.Kind} of line {m.Edge} looks {(inner > 0.45 ? "filled" : "hollow")} ({inner:0.00})");
        }
        foreach (var line in d.Record.Lines)
        {
            // Along the longest straight piece, clear of words on it and of the mark at either end (a few pixels in
            // where there is none, clear of the box's edge). A word on a short line leaves little of it to see, so the
            // piece is looked at from end to end, not just in its middle.
            var (a, b) = line.Points.Zip(line.Points.Skip(1)).MaxBy(s => UmlRules.Distance(s.First, s.Second));
            double length = UmlRules.Distance(a, b);
            if (length < 60) continue;
            var marks = d.Record.Markers.Where(m => m.Edge == line.Edge).ToList();
            double Room((double X, double Y) end) => marks.Where(m => UmlRules.Distance(m.Tip, end) < 3).Select(m => m.Length + 4).DefaultIfEmpty(8).Max();
            int breaks = 0, inked = 0, samples = 0;
            bool? before = null;
            for (double t = Room(a) / length; t <= 1 - Room(b) / length; t += 1 / length)
            {
                double x = a.X + (b.X - a.X) * t, y = a.Y + (b.Y - a.Y) * t;
                if (d.Record.Labels.Any(l => x >= l.X - 2 && x <= l.X + l.W + 2 && y >= l.Y - 2 && y <= l.Y + l.H + 2)) { before = null; continue; }
                bool ink = Brightness(d.At(x, y)) > 0.35;
                samples++;
                if (ink) inked++;
                if (before == true && !ink) breaks++;
                before = ink;
            }
            if (samples < 20) continue;
            bool looksDashed = breaks >= 4;
            if (looksDashed != line.Dashed) problems.Add($"line-pattern: line {line.Edge} ({line.From} to {line.To}) looks {(looksDashed ? "dashed" : "solid")}, {breaks} breaks in {samples} points");
        }
        return problems;
    }
}
