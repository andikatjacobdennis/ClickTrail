using ClickTrail.Core.Video;

namespace ClickTrail.Tests.Uml;

/// <summary>
/// How readable a drawn diagram is, in numbers: how many times lines cross, how many bends they have, how long they are
/// (in units of the average box size, so that diagrams drawn at different scales compare), how much of the frame the
/// drawing fills, and how many notation problems the rules find.
/// </summary>
internal static class UmlQuality
{
    public sealed record Measures(int Crossings, int Bends, double Length, double Fill, int Problems);

    public static Measures Of(DrawnDiagram d)
    {
        var lines = d.Record.Lines.Select(l => Simplified(l.Points)).ToList();
        int crossings = 0;
        for (int i = 0; i < lines.Count; i++)
            for (int j = i + 1; j < lines.Count; j++)
                foreach (var a in Segments(lines[i]))
                    foreach (var b in Segments(lines[j]))
                        if (Cross(a, b)) crossings++;
        int bends = lines.Sum(l => Math.Max(0, l.Count - 2));
        double size = d.Record.Shapes.Count == 0 ? 1 : d.Record.Shapes.Average(s => (s.W + s.H) / 2);
        double length = lines.Sum(l => Segments(l).Sum(s => UmlRules.Distance(s.A, s.B))) / Math.Max(1, size);
        var xs = d.Record.Shapes.SelectMany(s => new[] { s.X, s.X + s.W }).Concat(lines.SelectMany(l => l.Select(p => p.X))).ToList();
        var ys = d.Record.Shapes.SelectMany(s => new[] { s.Y, s.Y + s.H }).Concat(lines.SelectMany(l => l.Select(p => p.Y))).ToList();
        double fill = xs.Count == 0 ? 0 : (xs.Max() - xs.Min()) * (ys.Max() - ys.Min()) / (d.Width * (double)d.Height);
        return new Measures(crossings, bends, length, fill, UmlRules.Check(d).Count);
    }

    /// <summary>The points of a line with points in a straight run between two others taken out.</summary>
    public static List<(double X, double Y)> Simplified(IReadOnlyList<(double X, double Y)> points)
    {
        var p = new List<(double X, double Y)>();
        foreach (var q in points)
        {
            if (p.Count > 0 && UmlRules.Distance(p[^1], q) < 0.5) continue;
            if (p.Count >= 2)
            {
                var (a, b) = (p[^2], p[^1]);
                double cross = (b.X - a.X) * (q.Y - a.Y) - (b.Y - a.Y) * (q.X - a.X);
                if (Math.Abs(cross) < 0.5 * Math.Max(1, UmlRules.Distance(a, q))) { p[^1] = q; continue; }
            }
            p.Add(q);
        }
        return p;
    }

    private static IEnumerable<((double X, double Y) A, (double X, double Y) B)> Segments(List<(double X, double Y)> l) => l.Zip(l.Skip(1));

    /// <summary>Whether two straight pieces cross properly (each passes through the other, not just touching at an end or running along it).</summary>
    private static bool Cross(((double X, double Y) A, (double X, double Y) B) s, ((double X, double Y) A, (double X, double Y) B) t)
    {
        static double O((double X, double Y) a, (double X, double Y) b, (double X, double Y) c) => (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
        double o1 = O(s.A, s.B, t.A), o2 = O(s.A, s.B, t.B), o3 = O(t.A, t.B, s.A), o4 = O(t.A, t.B, s.B);
        const double e = 1e-6;
        return (o1 > e && o2 < -e || o1 < -e && o2 > e) && (o3 > e && o4 < -e || o3 < -e && o4 > e);
    }

    /// <summary>
    /// A layered graph made at random but always the same for the same seed (a linear congruential sequence): each box
    /// after the first has one or two boxes before it leading to it, and about one link in five more leads back up.
    /// </summary>
    public static List<string> RandomGraph(int boxes, int seed)
    {
        ulong state = (ulong)seed * 6364136223846793005UL + 1442695040888963407UL;
        int Next(int below)
        {
            state = state * 6364136223846793005UL + 1442695040888963407UL;
            return (int)((state >> 33) % (ulong)below);
        }
        var text = new List<string>();
        for (int i = 1; i < boxes; i++)
        {
            int parents = 1 + Next(2);
            var from = new HashSet<int>();
            for (int k = 0; k < parents; k++) from.Add(Math.Max(0, i - 1 - Next(Math.Min(i, 6))));
            foreach (int f in from.Order()) text.Add($"B{f} -> B{i}");
            if (i > 3 && Next(5) == 0) text.Add($"B{i} -> B{i - 2 - Next(Math.Min(i - 2, 4))}");
        }
        return text;
    }

    /// <summary>
    /// A diagram of <paramref name="parts"/> random layered graphs of <paramref name="boxes"/> boxes each, not joined to
    /// one another (a part of one box is a box on its own, such as a class with no relationships).
    /// </summary>
    public static List<string> RandomParts(int parts, int boxes, int seed)
    {
        var text = new List<string>();
        for (int p = 0; p < parts; p++)
        {
            string prefix = ((char)('A' + p)).ToString();
            if (boxes == 1) text.Add($"{prefix}0");
            else text.AddRange(RandomGraph(boxes, seed * 31 + p).Select(t => t.Replace("B", prefix)));
        }
        return text;
    }
}
