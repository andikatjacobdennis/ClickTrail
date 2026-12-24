namespace ClickTrail.Core.Video;

/// <summary>What came of pouring colour into a drawing.</summary>
public enum FillFound
{
    /// <summary>The place is inside lines: here is its outline.</summary>
    Area,
    /// <summary>The colour ran to the edge of the paper: there is no line round the place, or one with a gap.</summary>
    ToTheEdge,
    /// <summary>The place is on a line.</summary>
    OnALine,
}

/// <summary>Pours colour into a drawing: finds the area round a place that lines close in, also when they do not quite meet.</summary>
public static class DrawnFill
{
    /// <summary>
    /// The outline of the area round (x, y), as a path that reaches under the lines round it, with holes where something
    /// else stands in it. Null when the place is on a line.
    /// </summary>
    /// <param name="lines">The ways of the pen with the width of each.</param>
    /// <param name="width">The paper's width.</param>
    /// <param name="gap">Gaps in the lines that are no wider than this count as closed.</param>
    public static string? Area(IEnumerable<(IReadOnlyList<PenRun> Runs, double Width)> lines, double width, double height, double x, double y, double gap, out FillFound found)
    {
        found = FillFound.OnALine;
        double cell = Math.Max(width, height) / 800;
        int w = Math.Max(1, (int)Math.Ceiling(width / cell)), h = Math.Max(1, (int)Math.Ceiling(height / cell));
        // How far from the middle of a line each place is a wall, and how wide the line itself is there; 0: no wall.
        var wall = new float[w * h];
        foreach (var (runs, wide) in lines)
            foreach (var run in runs)
            {
                var p = run.Points;
                if (p.Count == 1) Mark(p[0], p[0]);
                for (int i = 1; i < p.Count; i++) Mark(p[i - 1], p[i]);
                if (run.Closed && p.Count > 2) Mark(p[^1], p[0]);

                void Mark(PenPoint a, PenPoint b)
                {
                    int pieces = Math.Max(1, (int)(DrawnLines.Far(a, b) / (cell * 10)));
                    for (int k = 0; k < pieces; k++)
                    {
                        PenPoint from = Between(a, b, k / (double)pieces), to = Between(a, b, (k + 1.0) / pieces);
                        double own = Math.Max(wide * Math.Max(from.Press, to.Press) / 2, cell * 0.75), reach = own + gap / 2;
                        int x0 = Math.Max(0, (int)((Math.Min(from.X, to.X) - reach) / cell)), x1 = Math.Min(w - 1, (int)((Math.Max(from.X, to.X) + reach) / cell));
                        int y0 = Math.Max(0, (int)((Math.Min(from.Y, to.Y) - reach) / cell)), y1 = Math.Min(h - 1, (int)((Math.Max(from.Y, to.Y) + reach) / cell));
                        for (int cy = y0; cy <= y1; cy++)
                            for (int cx = x0; cx <= x1; cx++)
                            {
                                if (DrawnLines.Away(new PenPoint((cx + 0.5) * cell, (cy + 0.5) * cell), from, to) > reach) continue;
                                ref float there = ref wall[cy * w + cx];
                                there = there == 0 ? (float)own : Math.Min(there, (float)own);
                            }
                    }
                }
            }

        // Beside a line the wall is wider than what is seen of it: the nearest free place is meant.
        int sx = Math.Clamp((int)(x / cell), 0, w - 1), sy = Math.Clamp((int)(y / cell), 0, h - 1), near = (int)Math.Ceiling(gap / 2 / cell) + 1, start = -1;
        double nearest = double.MaxValue;
        for (int cy = Math.Max(0, sy - near); cy <= Math.Min(h - 1, sy + near); cy++)
            for (int cx = Math.Max(0, sx - near); cx <= Math.Min(w - 1, sx + near); cx++)
            {
                double d = (cx - sx) * (cx - sx) + (cy - sy) * (cy - sy);
                if (wall[cy * w + cx] == 0 && d < nearest) (nearest, start) = (d, cy * w + cx);
            }
        if (start < 0) return null;

        var inside = new bool[w * h];
        var todo = new Queue<int>();
        inside[start] = true;
        todo.Enqueue(start);
        bool edge = false;
        double thinnest = double.MaxValue;
        while (todo.Count > 0)
        {
            int at = todo.Dequeue(), cx = at % w, cy = at / w;
            edge |= cx == 0 || cy == 0 || cx == w - 1 || cy == h - 1;
            if (cx > 0) Go(at - 1);
            if (cx < w - 1) Go(at + 1);
            if (cy > 0) Go(at - w);
            if (cy < h - 1) Go(at + w);
        }
        void Go(int to)
        {
            if (wall[to] > 0) { thinnest = Math.Min(thinnest, wall[to]); return; }
            if (inside[to]) return;
            inside[to] = true;
            todo.Enqueue(to);
        }
        found = edge ? FillFound.ToTheEdge : FillFound.Area;

        // It goes on to the middle of the thinnest line round it, so no paper shows between the colour and the line.
        if (thinnest < double.MaxValue)
        {
            double far = (thinnest + gap / 2) / cell;
            int r = (int)Math.Ceiling(far);
            var round = new List<(int X, int Y)>();
            for (int dy = -r; dy <= r; dy++) for (int dx = -r; dx <= r; dx++) if (dx * dx + dy * dy <= far * far) round.Add((dx, dy));
            var rim = new List<int>();
            for (int at = 0; at < inside.Length; at++)
            {
                if (!inside[at]) continue;
                int cx = at % w, cy = at / w;
                if (cx > 0 && !inside[at - 1] || cx < w - 1 && !inside[at + 1] || cy > 0 && !inside[at - w] || cy < h - 1 && !inside[at + w]) rim.Add(at);
            }
            foreach (int at in rim)
            {
                int cx = at % w, cy = at / w;
                foreach (var (dx, dy) in round)
                    if (cx + dx >= 0 && cx + dx < w && cy + dy >= 0 && cy + dy < h) inside[(cy + dy) * w + cx + dx] = true;
            }
        }
        var rings = Rings(inside, w, h).Where(r => Math.Abs(Size(r)) > 10).Select(r => (IReadOnlyList<PenPoint>)Thinned(r)
            .Select(p => new PenPoint(Math.Min(width, p.X * cell), Math.Min(height, p.Y * cell))).ToList()).ToList();
        return rings.Count == 0 ? null : DrawnLines.WritePath(rings);
    }

    private static PenPoint Between(PenPoint a, PenPoint b, double t) => new(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, a.Press + (b.Press - a.Press) * t);

    private static double Size(List<PenPoint> ring)
    {
        double all = 0;
        for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++) all += ring[j].X * ring[i].Y - ring[i].X * ring[j].Y;
        return all / 2;
    }

    /// <summary>The ring without the points it does not need. It has no ends, so it is parted at the two places farthest from each other.</summary>
    private static List<PenPoint> Thinned(List<PenPoint> ring)
    {
        int far = Enumerable.Range(0, ring.Count).MaxBy(i => DrawnLines.Far(ring[0], ring[i]));
        var one = DrawnLines.Thin(ring.GetRange(0, far + 1), 0.7);
        var two = DrawnLines.Thin(ring.GetRange(far, ring.Count - far).Append(ring[0]).ToList(), 0.7);
        return one.Concat(two.Skip(1).SkipLast(1)).ToList();
    }

    /// <summary>The edges between what is inside and what is not, joined to rings; on the paper's edge they lie on it.</summary>
    private static List<List<PenPoint>> Rings(bool[] inside, int w, int h)
    {
        bool In(int x, int y) => x >= 0 && y >= 0 && x < w && y < h && inside[y * w + x];
        // Each edge goes from corner to corner with the inside at its right hand.
        var next = new Dictionary<(int X, int Y), List<(int X, int Y)>>();
        void Edge(int x1, int y1, int x2, int y2)
        {
            if (!next.TryGetValue((x1, y1), out var to)) next[(x1, y1)] = to = new(1);
            to.Add((x2, y2));
        }
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                if (!inside[y * w + x]) continue;
                if (!In(x, y - 1)) Edge(x, y, x + 1, y);
                if (!In(x + 1, y)) Edge(x + 1, y, x + 1, y + 1);
                if (!In(x, y + 1)) Edge(x + 1, y + 1, x, y + 1);
                if (!In(x - 1, y)) Edge(x, y + 1, x, y);
            }
        var rings = new List<List<PenPoint>>();
        while (next.Count > 0)
        {
            var first = next.Keys.First();
            var (at, from) = (first, (X: first.X, Y: first.Y));
            var ring = new List<PenPoint>();
            var before = (X: 0, Y: 0);
            do
            {
                var ways = next[at];
                // Where two rings touch at a corner, each keeps to its own side.
                int pick = ways.Count == 1 ? 0 : Math.Max(0, ways.FindIndex(t => (t.X - at.X, t.Y - at.Y) == (-before.Y, before.X)));
                var to = ways[pick];
                ways.RemoveAt(pick);
                if (ways.Count == 0) next.Remove(at);
                // The middles of the edges make a smoother way than their corners; on the paper's edge the corners count.
                bool rim = at.X == 0 && to.X == 0 || at.Y == 0 && to.Y == 0 || at.X == w && to.X == w || at.Y == h && to.Y == h;
                if (rim) { ring.Add(new PenPoint(at.X, at.Y)); ring.Add(new PenPoint(to.X, to.Y)); }
                else ring.Add(new PenPoint((at.X + to.X) / 2.0, (at.Y + to.Y) / 2.0));
                before = (to.X - at.X, to.Y - at.Y);
                at = to;
            }
            while (at != from && next.ContainsKey(at));
            if (ring.Count > 3) rings.Add(ring);
        }
        return rings;
    }
}
