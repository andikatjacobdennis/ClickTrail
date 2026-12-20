namespace ClickTrail.Core.Video;

public static partial class Structures
{
    /// <summary>
    /// The number of edges on the shortest path between each pair of nodes (breadth-first search from each node). Nodes
    /// that no path joins are put one more than the longest path apart, so that the parts of a graph sit near each other.
    /// </summary>
    internal static double[,] Hops(int n, List<(int A, int B)> links)
    {
        var next = Enumerable.Range(0, n).Select(_ => new List<int>()).ToArray();
        foreach (var (a, b) in links) { next[a].Add(b); next[b].Add(a); }
        var d = new double[n, n];
        double longest = 1;
        var queue = new Queue<int>();
        for (int s = 0; s < n; s++)
        {
            for (int v = 0; v < n; v++) d[s, v] = double.PositiveInfinity;
            d[s, s] = 0;
            queue.Enqueue(s);
            while (queue.Count > 0)
            {
                int u = queue.Dequeue();
                foreach (int v in next[u])
                    if (double.IsPositiveInfinity(d[s, v])) { d[s, v] = d[s, u] + 1; longest = Math.Max(longest, d[s, v]); queue.Enqueue(v); }
            }
        }
        for (int s = 0; s < n; s++)
            for (int v = 0; v < n; v++)
                if (double.IsPositiveInfinity(d[s, v])) d[s, v] = longest + 1;
        return d;
    }

    /// <summary>
    /// A start from classical scaling (Torgerson, 1952): with D² the squared path lengths and J = I − 11ᵀ/n,
    /// B = −½ J D² J, and the nodes are placed at √λ₁ v₁ and √λ₂ v₂ for the two largest eigenvalues λ and their
    /// eigenvectors v, found by power iteration with deflation. It places the nodes so that, as nearly as a plane allows,
    /// the straight distances are the path lengths.
    /// </summary>
    internal static (double X, double Y)[] Classical(int n, double[,] d)
    {
        var b = new double[n, n];
        var row = new double[n];
        double all = 0;
        for (int i = 0; i < n; i++)
            for (int j = 0; j < n; j++) { row[i] += d[i, j] * d[i, j] / n; all += d[i, j] * d[i, j] / ((double)n * n); }
        for (int i = 0; i < n; i++)
            for (int j = 0; j < n; j++) b[i, j] = -0.5 * (d[i, j] * d[i, j] - row[i] - row[j] + all);
        var axes = new double[2][];
        for (int axis = 0; axis < 2; axis++)
        {
            // A start that no eigenvector is likely to be square to: the first axis grows with the node's number, the
            // second one rises and falls.
            var v = Enumerable.Range(0, n).Select(i => axis == 0 ? i + 1.0 : Math.Cos(2.4 * i) + 0.1).ToArray();
            double value = 0;
            for (int round = 0; round < 300; round++)
            {
                var w = new double[n];
                for (int i = 0; i < n; i++)
                    for (int j = 0; j < n; j++) w[i] += b[i, j] * v[j];
                double length = Math.Sqrt(w.Sum(x => x * x));
                if (length < 1e-12) break;
                value = length;
                for (int i = 0; i < n; i++) v[i] = w[i] / length;
            }
            // Square to the first axis, and its share of B taken away.
            for (int i = 0; i < n; i++)
                for (int j = 0; j < n; j++) b[i, j] -= value * v[i] * v[j];
            axes[axis] = v.Select(x => x * Math.Sqrt(Math.Max(0, value))).ToArray();
        }
        return Enumerable.Range(0, n).Select(i => (axes[0][i], axes[1][i])).ToArray();
    }

    /// <summary>
    /// Stress majorization (Gansner, Koren and North, "Graph drawing by stress majorization", 2004), for the energy of
    /// Kamada and Kawai (1989): stress(X) = Σ over pairs i &lt; j of w_ij (‖X_i − X_j‖ − d_ij)², with d_ij the path length
    /// and w_ij = d_ij⁻². Each node in turn moves to the place that most lowers a bound on the stress that touches it at
    /// the present layout:
    /// X_i ← Σ_j w_ij (X_j + d_ij (X_i − X_j) / ‖X_i − X_j‖) / Σ_j w_ij.
    /// The stress never rises from one round to the next, so the rounds stop when it falls by less than a millionth.
    /// </summary>
    internal static (double X, double Y)[] Stressed(int n, double[,] d, (double X, double Y)[] start)
    {
        var p = start.ToArray();
        double Stress()
        {
            double sum = 0;
            for (int i = 0; i < n; i++)
                for (int j = i + 1; j < n; j++)
                {
                    double gap = Math.Sqrt((p[i].X - p[j].X) * (p[i].X - p[j].X) + (p[i].Y - p[j].Y) * (p[i].Y - p[j].Y)) - d[i, j];
                    sum += gap * gap / (d[i, j] * d[i, j]);
                }
            return sum;
        }
        double before = Stress();
        for (int round = 0; round < 500; round++)
        {
            for (int i = 0; i < n; i++)
            {
                double x = 0, y = 0, weight = 0;
                for (int j = 0; j < n; j++)
                {
                    if (j == i) continue;
                    double w = 1 / (d[i, j] * d[i, j]);
                    double dx = p[i].X - p[j].X, dy = p[i].Y - p[j].Y, length = Math.Sqrt(dx * dx + dy * dy);
                    // Two nodes on one spot: they part along a fixed direction of their own.
                    if (length < 1e-9) { dx = Math.Cos(i * 2.4 + j); dy = Math.Sin(i * 2.4 + j); length = 1; }
                    x += w * (p[j].X + d[i, j] * dx / length);
                    y += w * (p[j].Y + d[i, j] * dy / length);
                    weight += w;
                }
                p[i] = (x / weight, y / weight);
            }
            double after = Stress();
            if (before - after < 1e-6 * Math.Max(1e-12, before)) break;
            before = after;
        }
        return p;
    }

    /// <summary>How near, in the drawn space 1.6 by 1, an edge may come to a node it does not touch.</summary>
    private const double Close = 0.1;

    /// <summary>How near two nodes may come before the renderer has to draw them smaller.</summary>
    private const double Apart = 0.2;

    /// <summary>
    /// The square of the cosine of 20°, the least angle between two edges at a node before they seem to run together.
    /// </summary>
    private static readonly double NarrowestCosine2 = Math.Cos(Math.PI / 9) * Math.Cos(Math.PI / 9);

    /// <summary>The cost of two edges at a node closer than 20°: half a crossing.</summary>
    private const double NarrowCost = 5;

    /// <summary>
    /// Whether the directions from <paramref name="at"/> to <paramref name="a"/> and to <paramref name="b"/> are less than
    /// 20° apart: their dot product is positive and its square more than cos² 20° times the product of their squared
    /// lengths, which needs no square root or arc tangent.
    /// </summary>
    private static bool IsNarrow((double X, double Y) at, (double X, double Y) a, (double X, double Y) b)
    {
        double ax = a.X - at.X, ay = a.Y - at.Y, bx = b.X - at.X, by = b.Y - at.Y, dot = ax * bx + ay * by;
        return dot > 0 && dot * dot > NarrowestCosine2 * (ax * ax + ay * ay) * (bx * bx + by * by);
    }

    /// <summary>How many pairs of edges meet at a node at less than 20°.</summary>
    private static int Narrow((double X, double Y)[] p, List<(int A, int B)> links)
    {
        var next = Enumerable.Range(0, p.Length).Select(_ => new List<int>()).ToArray();
        foreach (var (a, b) in links) { next[a].Add(b); next[b].Add(a); }
        int count = 0;
        for (int v = 0; v < p.Length; v++)
            for (int i = 0; i < next[v].Count; i++)
                for (int j = i + 1; j < next[v].Count; j++)
                    if (IsNarrow(p[v], p[next[v][i]], p[next[v][j]])) count++;
        return count;
    }

    /// <summary>
    /// Fewer crossings by moving one node at a time (vertex movement, after Radermacher, Reichard, Rutter and Wagner,
    /// "Geometric heuristics for rectilinear crossing minimization", 2018), with an energy in the manner of Davidson and
    /// Harel ("Drawing graphs nicely using simulated annealing", 1996). In the drawn space, a node whose edges cross
    /// others, pass close to a node or meet another at a narrow angle tries every point of a 33 × 21 grid, and goes to
    /// the one with the least energy if that is less than where it is:
    /// E(v) = 10 × (crossings of its edges) + 15 × (near passes of its edges and of itself)
    ///        + 5 × (pairs of edges at less than 20° at v or at the other ends of its edges)
    ///        + Σ_j (‖q − X_j‖ − L d_vj)² / (L d_vj)²,
    /// with L the mean length of an edge and d the path lengths. An edge passing over a node misleads more than a
    /// crossing, so it costs more. Two edges at a narrow angle can still be followed to their ends, so they cost half a
    /// crossing: at the same cost as a crossing, the 35 graphs of the tests kept 21 crossings instead of 13. The last
    /// sum, the node's own stress, keeps the edges even among points that cross alike. A point closer than
    /// <see cref="Apart"/> to another node is not taken. The rounds stop when no node moves, or after six.
    /// </summary>
    private static (double X, double Y)[] Untangled((double X, double Y)[] start, List<(int A, int B)> links, double[,] hops)
    {
        var p = start.ToArray();
        int n = p.Length;
        var own = Enumerable.Range(0, n).Select(_ => new List<int>()).ToArray();
        for (int k = 0; k < links.Count; k++) { own[links[k].A].Add(k); own[links[k].B].Add(k); }
        static double Side((double X, double Y) a, (double X, double Y) b, (double X, double Y) c) => (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
        // Two pieces whose boxes do not meet cannot cross: that test is cheap and turns most pairs away.
        static bool Cross((double X, double Y) a, (double X, double Y) b, (double X, double Y) c, (double X, double Y) d) =>
            Math.Max(a.X, b.X) >= Math.Min(c.X, d.X) && Math.Max(c.X, d.X) >= Math.Min(a.X, b.X) &&
            Math.Max(a.Y, b.Y) >= Math.Min(c.Y, d.Y) && Math.Max(c.Y, d.Y) >= Math.Min(a.Y, b.Y) &&
            Side(a, b, c) * Side(a, b, d) < 0 && Side(c, d, a) * Side(c, d, b) < 0;
        static double Off((double X, double Y) q, (double X, double Y) a, (double X, double Y) b)
        {
            double ex = b.X - a.X, ey = b.Y - a.Y, l2 = ex * ex + ey * ey;
            double t = l2 < 1e-12 ? 0 : Math.Clamp(((q.X - a.X) * ex + (q.Y - a.Y) * ey) / l2, 0, 1);
            double dx = a.X + t * ex - q.X, dy = a.Y + t * ey - q.Y;
            return Math.Sqrt(dx * dx + dy * dy);
        }
        static double Length((double X, double Y) a, (double X, double Y) b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
        double unit = links.Count == 0 ? 1 : links.Average(l => Length(p[l.A], p[l.B]));
        var next = Enumerable.Range(0, n).Select(_ => new List<int>()).ToArray();
        foreach (var (a, b) in links) { next[a].Add(b); next[b].Add(a); }
        // The crossings, near passes and narrow angles that node v makes at q; once they reach the limit, the count
        // stops.
        double Tangle(int v, (double X, double Y) q, double limit)
        {
            double cost = 0;
            // Its own edges, at v and at each other end.
            for (int i = 0; i < next[v].Count; i++)
            {
                int u = next[v][i];
                for (int j = i + 1; j < next[v].Count; j++)
                    if (IsNarrow(q, p[u], p[next[v][j]])) cost += NarrowCost;
                foreach (int w in next[u])
                    if (w != v && IsNarrow(p[u], q, p[w])) cost += NarrowCost;
            }
            if (cost >= limit) return cost;
            foreach (int k in own[v])
            {
                int u = links[k].A == v ? links[k].B : links[k].A;
                for (int f = 0; f < links.Count; f++)
                {
                    var (a, b) = links[f];
                    if (a == v || b == v || a == u || b == u) continue;
                    if (Cross(q, p[u], p[a], p[b])) cost += 10;
                }
                for (int w = 0; w < n; w++)
                    if (w != v && w != u && Off(p[w], q, p[u]) < Close) cost += 15;
                if (cost >= limit) return cost;
            }
            for (int f = 0; f < links.Count; f++)
            {
                var (a, b) = links[f];
                if (a != v && b != v && Off(q, p[a], p[b]) < Close) cost += 15;
            }
            return cost;
        }
        double Strain(int v, (double X, double Y) q)
        {
            double sum = 0;
            for (int j = 0; j < n; j++)
            {
                if (j == v) continue;
                double want = unit * hops[v, j], gap = Length(q, p[j]) - want;
                sum += gap * gap / (want * want);
            }
            return sum;
        }
        for (int round = 0; round < 6; round++)
        {
            bool moved = false;
            for (int v = 0; v < n; v++)
            {
                if (own[v].Count == 0) continue;
                double tangled = Tangle(v, p[v], double.PositiveInfinity);
                if (tangled == 0) continue;
                double now = tangled + Strain(v, p[v]);
                var best = p[v];
                double least = now;
                void Try(double x, double y)
                {
                    if (x < -1e-9 || x > 1.6 + 1e-9 || y < -1e-9 || y > 1 + 1e-9) return;
                    var q = (X: x, Y: y);
                    for (int w = 0; w < n; w++)
                        if (w != v && Length(q, p[w]) < Apart) return;
                    // The stress first: the tangle only adds to it, so a point already past the best needs no count.
                    double strain = Strain(v, q);
                    if (strain >= least - 1e-9) return;
                    double energy = strain + Tangle(v, q, least - 1e-9 - strain);
                    if (energy < least - 1e-9) { least = energy; best = q; }
                }
                for (int gx = 0; gx <= 32; gx++)
                    for (int gy = 0; gy <= 20; gy++) Try(gx / 20.0, gy / 20.0);
                if (least < now - 1e-9) { p[v] = best; moved = true; }
            }
            if (!moved) break;
        }
        return p;
    }

    /// <summary>The layout turned so that its long direction is across, as the frame is wider than high.</summary>
    private static (double X, double Y)[] Upright((double X, double Y)[] p)
    {
        double mx = p.Average(q => q.X), my = p.Average(q => q.Y);
        double sxx = p.Sum(q => (q.X - mx) * (q.X - mx)), syy = p.Sum(q => (q.Y - my) * (q.Y - my)), sxy = p.Sum(q => (q.X - mx) * (q.Y - my));
        double angle = 0.5 * Math.Atan2(2 * sxy, sxx - syy), c = Math.Cos(-angle), s = Math.Sin(-angle);
        return p.Select(q => ((q.X - mx) * c - (q.Y - my) * s, (q.X - mx) * s + (q.Y - my) * c)).ToArray();
    }

    /// <summary>The layout stretched, as the renderer draws it, to fill a space 1.6 across and 1 high.</summary>
    private static (double X, double Y)[] Fitted((double X, double Y)[] p)
    {
        double minX = p.Min(q => q.X), maxX = p.Max(q => q.X), minY = p.Min(q => q.Y), maxY = p.Max(q => q.Y);
        static double Share(double v, double lo, double hi) => hi - lo < 1e-6 ? 0.5 : (v - lo) / (hi - lo);
        return p.Select(q => (1.6 * Share(q.X, minX, maxX), Share(q.Y, minY, maxY))).ToArray();
    }
}
