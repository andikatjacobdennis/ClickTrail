namespace ClickTrail.Core.Video;

/// <summary>Ways on the ground that lead round what stands there.</summary>
internal static class FigureWays
{
    private static double Cross(V3 a, V3 b) => a.X * b.Y - a.Y * b.X;

    /// <summary>The outline of points on the ground, against the clock.</summary>
    public static List<V3> Hull(IEnumerable<V3> points)
    {
        var p = points.Select(q => q with { Z = 0 }).Distinct().OrderBy(q => q.X).ThenBy(q => q.Y).ToList();
        if (p.Count < 3) return p;
        var made = new List<V3>();
        for (int go = 0; go < 2; go++)
        {
            int start = made.Count;
            foreach (var q in go == 0 ? p : Enumerable.Reverse(p))
            {
                while (made.Count >= start + 2 && Cross(made[^1] - made[^2], q - made[^1]) <= 1e-12) made.RemoveAt(made.Count - 1);
                made.Add(q);
            }
            made.RemoveAt(made.Count - 1);
        }
        return made;
    }

    /// <summary>The outline with a border round it.</summary>
    public static List<V3> Wider(IReadOnlyList<V3> hull, double by) =>
        Hull(hull.SelectMany(p => Enumerable.Range(0, 12).Select(k => p + new V3(Math.Cos(k * Math.PI / 6), Math.Sin(k * Math.PI / 6), 0) * by)));

    public static bool Inside(IReadOnlyList<V3> hull, V3 p, double slack = 1e-9)
    {
        if (hull.Count < 3) return false;
        for (int k = 0; k < hull.Count; k++) { V3 a = hull[k], e = (hull[(k + 1) % hull.Count] - a).Unit; if (Cross(e, p with { Z = 0 } - a) < slack) return false; }
        return true;
    }

    /// <summary>The nearest place on an outline.</summary>
    public static V3 Edge(IReadOnlyList<V3> hull, V3 p)
    {
        V3 best = hull[0], from = p with { Z = 0 };
        for (int k = 0; k < hull.Count; k++)
        {
            V3 a = hull[k], d = hull[(k + 1) % hull.Count] - a, at = a + d * Math.Clamp((from - a).Dot(d) / Math.Max(1e-12, d.Dot(d)), 0, 1);
            if ((at - from).Length < (best - from).Length) best = at;
        }
        return best;
    }

    /// <summary>A straight way goes through the inside of an outline.</summary>
    public static bool Crosses(IReadOnlyList<V3> hull, V3 a, V3 b)
    {
        if (hull.Count < 3) return false;
        V3 d = b - a;
        double low = 0, high = 1;
        for (int k = 0; k < hull.Count; k++)
        {
            V3 p = hull[k], e = (hull[(k + 1) % hull.Count] - p).Unit;
            double inside = Cross(e, a - p) - 1e-6, by = Cross(e, d);
            if (Math.Abs(by) < 1e-12) { if (inside <= 0) return false; continue; }
            if (by > 0) low = Math.Max(low, -inside / by); else high = Math.Min(high, -inside / by);
            if (low >= high) return false;
        }
        return (high - low) * d.Length > 1e-4;
    }

    /// <summary>The places to pass on the shortest way round what stands in between; none when the straight way is free.</summary>
    /// <param name="outlines">What stands there.</param>
    /// <param name="wide">How far from it the middle of a body stays.</param>
    public static List<V3> Round(V3 here, V3 there, IEnumerable<IReadOnlyList<V3>> outlines, double wide)
    {
        V3 from = here with { Z = 0 }, to = there with { Z = 0 };
        // Where it stands already, and where it is to stand, may be nearer to a thing than it would pass it.
        var all = new List<List<V3>>();
        foreach (var hull in outlines)
        {
            if (hull.Count < 3) continue;
            double border = wide;
            for (int go = 0; go < 6 && (Inside(Wider(hull, border), from) || Inside(Wider(hull, border), to)); go++) border *= 0.6;
            if (border > wide * 0.05) all.Add(Wider(hull, border));
        }
        bool Free(V3 a, V3 b) => !all.Any(h => Crosses(h, a, b));
        if (Free(from, to)) return new();
        var spots = new List<V3> { from, to };
        spots.AddRange(all.SelectMany(h => Wider(h, wide * 0.02)).Where(p => !all.Any(h => Inside(h, p, 1e-6))));
        var far = Enumerable.Repeat(double.PositiveInfinity, spots.Count).ToArray();
        var before = Enumerable.Repeat(-1, spots.Count).ToArray();
        var done = new bool[spots.Count];
        far[0] = 0;
        for (int go = 0; go < spots.Count; go++)
        {
            int at = -1;
            for (int k = 0; k < spots.Count; k++) if (!done[k] && !double.IsInfinity(far[k]) && (at < 0 || far[k] < far[at])) at = k;
            if (at is < 0 or 1) break;
            done[at] = true;
            for (int k = 0; k < spots.Count; k++)
            {
                // Each corner costs a little: of two ways that are as long, the straighter one is taken.
                double by = far[at] + (spots[k] - spots[at]).Length + 0.03 * wide;
                if (!done[k] && by < far[k] - 1e-9 && Free(spots[at], spots[k])) (far[k], before[k]) = (by, at);
            }
        }
        if (before[1] < 0) return new();
        var way = new List<V3>();
        for (int k = before[1]; k > 0; k = before[k]) way.Insert(0, spots[k]);
        // Corners that lie close together are one bend.
        for (int k = way.Count - 1; k > 0; k--) if ((way[k] - way[k - 1]).Length < wide * 0.7) { way[k - 1] = (way[k] + way[k - 1]) / 2; way.RemoveAt(k); }
        return way;
    }
}
