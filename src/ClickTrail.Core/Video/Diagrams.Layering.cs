namespace ClickTrail.Core.Video;

/// <summary>
/// The three stages of the layered layout that decide where boxes go, each from the research on drawing layered graphs
/// (the design notes, docs/uml/layout.md, give the formulas and the papers):
/// <list type="number">
/// <item><see cref="Ranks"/>: which layer each box is in, by the network simplex method, so that the lines are as short
/// as they can be in total (Gansner, Koutsofios, North and Vo, 1993);</item>
/// <item><see cref="Order"/>: the order of the boxes in each layer, so that as few lines cross as can be: sweeps that
/// place each layer by the weighted median of its neighbours (the same paper), an exact one-sided minimum by dynamic
/// programming for small layers, exchanges of neighbours (transposition), and crossings counted with an accumulator
/// tree (Barth, Jünger and Mutzel, 2004);</item>
/// <item><see cref="Positions"/>: where each box goes along its layer, by the network simplex method on the auxiliary
/// graph, so that lines are as straight as can be, long ones most of all (Gansner and others, 1993).</item>
/// </list>
/// </summary>
public static partial class DiagramLayout
{
    /// <summary>
    /// The layer of each box: integer ranks λ that minimise Σ ω(u,v)·(λ(v) − λ(u)) subject to λ(v) − λ(u) ≥ 1 for each
    /// link u → v of the acyclic graph, where ω counts the lines between the two boxes. Each connected part starts at 0.
    /// </summary>
    internal static int[] Ranks(int n, IEnumerable<(int Upper, int Lower)> dag, IReadOnlyDictionary<(int, int), int> weightOf)
    {
        var solver = new NetworkSimplex(n);
        foreach (var (u, v) in dag) solver.Add(u, v, Math.Max(1, weightOf.GetValueOrDefault((u, v))), 1);
        return solver.Solve().Select(r => (int)r).ToArray();
    }

    /// <summary>How many times the lines between each two neighbouring layers cross, all layers together.</summary>
    internal static long Crossings(List<List<int>> layers, List<List<int>> down)
    {
        long total = 0;
        for (int l = 0; l + 1 < layers.Count; l++) total += Crossings(layers[l], layers[l + 1], down);
        return total;
    }

    /// <summary>
    /// Crossings between two neighbouring layers, after Barth, Jünger and Mutzel ("Simple and efficient bilayer cross
    /// counting", 2004): the lines sorted by their place in the upper layer and then in the lower; two lines cross when
    /// their places in the lower layer are the other way round, so the count is the number of inversions in that
    /// sequence, added up in an accumulator tree in O(|E| log |V|).
    /// </summary>
    internal static long Crossings(List<int> upper, List<int> lower, List<List<int>> down)
    {
        if (upper.Count == 0 || lower.Count == 0) return 0;
        var at = new Dictionary<int, int>(lower.Count);
        for (int k = 0; k < lower.Count; k++) at[lower[k]] = k;
        var sequence = new List<int>();
        foreach (int u in upper)
        {
            var mine = new List<int>();
            foreach (int v in down[u]) if (at.TryGetValue(v, out int k)) mine.Add(k);
            mine.Sort();
            sequence.AddRange(mine);
        }
        // The accumulator tree: a complete binary tree over the places of the lower layer, each node the count of
        // lines seen so far that end below it; a new line crosses every line seen before that ends further along.
        int first = 1;
        while (first < lower.Count) first *= 2;
        var tree = new long[2 * first];
        long crossings = 0;
        foreach (int k in sequence)
        {
            int index = k + first;
            tree[index]++;
            while (index > 1)
            {
                if (index % 2 == 0) crossings += tree[index + 1];
                index /= 2;
                tree[index]++;
            }
        }
        return crossings;
    }

    /// <summary>
    /// The order of the boxes in each layer, starting from <paramref name="start"/> and keeping lanes in order: from the
    /// first order and from its mirror image, sweeps down and up the layers place each layer against the one before it
    /// (<see cref="OneSided"/>), then neighbours are exchanged where that takes crossings away (<see cref="Transpose"/>);
    /// the order with the fewest crossings is kept, the first found when two tie.
    /// </summary>
    internal static List<List<int>> Order(List<List<int>> start, List<List<int>> up, List<List<int>> down, List<int> laneOf)
    {
        static List<List<int>> Copy(List<List<int>> l) => l.Select(r => r.ToList()).ToList();
        var best = Copy(start);
        long fewest = Crossings(best, down);
        var mirror = start.Select(r => Enumerable.Reverse(r).OrderBy(v => laneOf[v]).ToList()).ToList();
        foreach (var initial in new[] { start, mirror })
        {
            if (fewest == 0) break;
            var layers = Copy(initial);
            int stale = 0;
            for (int sweep = 0; sweep < 24 && fewest > 0 && stale < 4; sweep++)
            {
                bool goingDown = sweep % 2 == 0;
                for (int step = 1; step < layers.Count; step++)
                {
                    int l = goingDown ? step : layers.Count - 1 - step;
                    layers[l] = OneSided(layers[l], layers[goingDown ? l - 1 : l + 1], goingDown ? up : down, laneOf);
                }
                Transpose(layers, up, down, laneOf);
                long c = Crossings(layers, down);
                if (c < fewest) { fewest = c; best = Copy(layers); stale = 0; }
                else stale++;
            }
        }
        return best;
    }

    /// <summary>
    /// One layer placed against a fixed neighbouring layer, lane by lane. With c(a, b) the crossings between the lines of
    /// a and of b when a is before b, the order is the one that minimises Σ c(a, b) over the pairs it puts a before b:
    /// found exactly for up to 10 boxes, by dynamic programming over subsets S of the boxes,
    /// <code>  f(S) = min over v in S of  f(S − {v}) + Σ c(u, v) for u in S − {v}  </code>
    /// (v is the last of S), ties going to the order nearest the median order; for more boxes, by the weighted median of
    /// each box's neighbours (a box with none keeps its place).
    /// </summary>
    internal static List<int> OneSided(List<int> row, List<int> fixedRow, List<List<int>> near, List<int> laneOf)
    {
        var place = new Dictionary<int, int>(fixedRow.Count);
        for (int k = 0; k < fixedRow.Count; k++) place[fixedRow[k]] = k;
        var result = new List<int>(row.Count);
        int i = 0;
        while (i < row.Count)
        {
            int j = i;
            while (j < row.Count && laneOf[row[j]] == laneOf[row[i]]) j++;
            var group = row.GetRange(i, j - i);
            var neighbours = group.Select(v => near[v].Where(place.ContainsKey).Select(x => place[x]).OrderBy(x => x).ToArray()).ToArray();
            // The weighted median of the neighbours' places (Gansner and others): the middle one, or for an even count
            // the two middle ones weighted by how spread out the places on each side are.
            double Median(int[] p, int current)
            {
                if (p.Length == 0) return -1;
                int m = p.Length / 2;
                if (p.Length % 2 == 1) return p[m];
                if (p.Length == 2) return (p[0] + p[1]) / 2.0;
                double left = p[m - 1] - p[0], right = p[^1] - p[m];
                return left + right == 0 ? (p[m - 1] + p[m]) / 2.0 : (p[m - 1] * right + p[m] * left) / (left + right);
            }
            var median = group.Select((v, k) => Median(neighbours[k], k)).ToArray();
            // Boxes with no neighbours keep their places; the others are sorted by median into the places left.
            var movable = Enumerable.Range(0, group.Count).Where(k => median[k] >= 0).OrderBy(k => median[k]).ThenBy(k => k).ToList();
            var byMedian = new int[group.Count];
            int next = 0;
            for (int k = 0; k < group.Count; k++) byMedian[k] = median[k] < 0 ? k : movable[next++];
            if (group.Count <= 10 && movable.Count > 1)
            {
                int count = group.Count;
                // c[a, b]: crossings between a's lines and b's lines when a is before b.
                var c = new long[count, count];
                for (int a = 0; a < count; a++)
                    for (int b = 0; b < count; b++)
                    {
                        if (a == b) continue;
                        long sum = 0;
                        foreach (int x in neighbours[a]) foreach (int y in neighbours[b]) if (x > y) sum++;
                        c[a, b] = sum;
                    }
                var rankInMedian = new int[count];
                for (int k = 0; k < count; k++) rankInMedian[byMedian[k]] = k;
                int full = (1 << count) - 1;
                var cost = new (long Crossings, long Moved)[full + 1];
                var last = new int[full + 1];
                for (int s = 1; s <= full; s++)
                {
                    cost[s] = (long.MaxValue, long.MaxValue);
                    for (int v = 0; v < count; v++)
                    {
                        if ((s & (1 << v)) == 0) continue;
                        int rest = s & ~(1 << v);
                        long cross = cost[rest].Crossings, moved = cost[rest].Moved;
                        // v after every box of rest: its crossings with them, and how many of them come after v in the
                        // median order (how far the order strays from it).
                        for (int u = 0; u < count; u++)
                            if ((rest & (1 << u)) != 0) { cross += c[u, v]; if (rankInMedian[u] > rankInMedian[v]) moved++; }
                        if (cross < cost[s].Crossings || (cross == cost[s].Crossings && moved < cost[s].Moved)) { cost[s] = (cross, moved); last[s] = v; }
                    }
                }
                var order = new int[count];
                for (int s = full, k = count - 1; s != 0; k--) { order[k] = last[s]; s &= ~(1 << last[s]); }
                result.AddRange(order.Select(k => group[k]));
            }
            else result.AddRange(byMedian.Select(k => group[k]));
            i = j;
        }
        return result;
    }

    /// <summary>
    /// Neighbours in a layer exchanged wherever that alone takes crossings away, counting the lines to the layers above
    /// and below (the transposition of Gansner and others), over and over until no exchange helps.
    /// </summary>
    internal static void Transpose(List<List<int>> layers, List<List<int>> up, List<List<int>> down, List<int> laneOf)
    {
        var place = new Dictionary<int, int>();
        foreach (var row in layers) for (int k = 0; k < row.Count; k++) place[row[k]] = k;
        // Crossings between the lines of a and of b with one neighbouring layer when a is just before b.
        long Pair(int a, int b, List<List<int>> near)
        {
            long sum = 0;
            foreach (int x in near[a]) foreach (int y in near[b]) if (place[x] > place[y]) sum++;
            return sum;
        }
        for (int round = 0; round < 24; round++)
        {
            bool better = false;
            foreach (var row in layers)
                for (int k = 0; k + 1 < row.Count; k++)
                {
                    int a = row[k], b = row[k + 1];
                    if (laneOf[a] != laneOf[b]) continue;
                    long now = Pair(a, b, up) + Pair(a, b, down), swapped = Pair(b, a, up) + Pair(b, a, down);
                    if (swapped >= now) continue;
                    (row[k], row[k + 1]) = (b, a);
                    place[a] = k + 1;
                    place[b] = k;
                    better = true;
                }
            if (!better) break;
        }
    }

    /// <summary>
    /// Where each box goes along its layer: the integer places x that
    /// <code>
    ///   minimise   Σ over lines e = (u, v) of  Ω(e) · ( a·|x(v) − x(u)| + β(e)·d(x(v) − x(u), Z(e)) )
    ///            + Σ over boxes b with two or more boxes on a side of  Ψ·|x(b) − x(m(b))|
    ///   subject to x(b) − x(a) ≥ ρ(a, b)   for neighbours a, b in a layer (a first)
    ///              x(t) − x(f) ≥ δ         for the lines by a decision's corners (<see cref="Zones"/>)
    /// </code>
    /// where ρ is half of each width plus the gap, and Ω is 1 between two boxes, 2 between a box and a point of a long line
    /// and 8 between two points of a long line, so that long lines run straightest (Gansner, Koutsofios, North and Vo,
    /// 1993). The first term keeps boxes over each other; the second counts how far a line is from being straight:
    /// Z(e) is the stretch of x(v) − x(u) over which the line can be drawn straight, and d the distance to it. The third
    /// draws a box towards the middle one m(b) of the boxes on its side (<see cref="Middles"/>), so that the drawing is
    /// balanced where the lines alone would leave it anywhere.
    ///
    /// A line does not have to meet a box at its middle: the router gives each line its own place along the side, in the
    /// order of the other ends, and slides it to face the other end (the place a line meets a box treated as part of the
    /// layout, after the port-constrained layouts of Schulze, Spönemann and von Hanxleden, 2014). So Z(e) comes from the
    /// two places: the k-th of n places on a side may sit anywhere from the side's start plus k gaps between places to
    /// its end less n − 1 − k gaps (<see cref="Zones"/>).
    ///
    /// A bend counts once however long its jog, so the bend terms are weighted again round by round, β(e) = B·s/(j(e) + s)
    /// with j(e) the jog left by the last round (iteratively reweighted ℓ1 minimisation, Candès, Wakin and Boyd, 2008, which
    /// tends towards the fewest lines that jog): a line that has to bend anyway stops pulling boxes off lines that can be
    /// straight.
    ///
    /// Solved by the network simplex method on the auxiliary graph: for each line a node n_e with edges n_e → u and
    /// n_e → v (weight a·Ω, length 0), so that at the optimum x(u) + x(v) − 2·x(n_e) = |x(u) − x(v)|; and a port p_e held
    /// in x(u) + Z(e) (the edges u → p_e of length min Z and p_e → u of length −max Z) with a node m_e and edges
    /// m_e → p_e and m_e → v (weight β·Ω); for each middle pair a node c with edges c → b and c → m(b) (weight Ψ). If the
    /// corner constraints cannot all be met together, they are dropped and left to the costs. In swim lanes, each lane
    /// is held between two more variables, its edges: every box at least half its width and half the gap inside them,
    /// the lane at least as wide as its name asks, and its width counted in the cost so that lanes stay narrow.
    /// </summary>
    internal static (double[] Pos, List<(double From, double To)> LaneBounds) Positions(List<List<int>> layers, int boxes, List<List<int>> up,
        List<List<int>> down, List<int> laneOf, int laneCount, Func<int, int, double> separation, List<double> span, double gap, bool lanes,
        IReadOnlyList<double>? laneSpans, Func<int, PortStyle> style, IReadOnlySet<(int, int)> turned)
    {
        int total = laneOf.Count;
        var hard = new List<(int From, int To, long Length)>();
        var lines = Zones(layers, boxes, up, down, span, gap, style, turned, hard);
        var middles = Middles(layers, boxes, up, down);
        int boundaries = lanes ? laneCount + 1 : 0;
        // A line straight only when its ends are level (Z = [0, 0]) needs no port: its jog is its length.
        var portOf = new int[lines.Count];
        int firstLine = total, firstPort = total + lines.Count, ports = 0;
        for (int k = 0; k < lines.Count; k++) portOf[k] = lines[k].Lo == 0 && lines[k].Hi == 0 ? -1 : firstPort + 2 * ports++;
        int firstMiddle = firstPort + 2 * ports, firstBoundary = firstMiddle + middles.Count;
        static long Up(double x) => (long)Math.Ceiling(x - 1e-9);
        var bend = lines.Select(l => BendWeight * l.Weight).ToArray();
        long[] x = Array.Empty<long>();
        for (int round = 0; round <= Reweightings; round++)
        {
            var solver = new NetworkSimplex(firstBoundary + boundaries);
            foreach (var row in layers)
                for (int k = 1; k < row.Count; k++) solver.Add(row[k - 1], row[k], 0, Up(separation(row[k - 1], row[k])));
            foreach (var (from, to, length) in hard) solver.Add(from, to, 0, length);
            for (int k = 0; k < lines.Count; k++)
            {
                var (u, v, weight, lo, hi) = lines[k];
                int port = portOf[k];
                long level = port < 0 ? bend[k] : 0;
                solver.Add(firstLine + k, u, StraightWeight * weight + level, 0);
                solver.Add(firstLine + k, v, StraightWeight * weight + level, 0);
                if (port < 0) continue;
                solver.Add(u, port, 0, (long)lo);
                solver.Add(port, u, 0, -(long)hi);
                solver.Add(port + 1, port, bend[k], 0);
                solver.Add(port + 1, v, bend[k], 0);
            }
            for (int k = 0; k < middles.Count; k++)
            {
                solver.Add(firstMiddle + k, middles[k].Box, Centring, 0);
                solver.Add(firstMiddle + k, middles[k].Middle, Centring, 0);
            }
            if (lanes)
            {
                for (int v = 0; v < total; v++)
                {
                    long half = Up(span[v] / 2 + gap / 2);
                    solver.Add(firstBoundary + laneOf[v], v, 0, half);
                    solver.Add(v, firstBoundary + laneOf[v] + 1, 0, half);
                }
                for (int lane = 0; lane < laneCount; lane++)
                {
                    double least = laneSpans is not null && lane < laneSpans.Count ? laneSpans[lane] : 0;
                    solver.Add(firstBoundary + lane, firstBoundary + lane + 1, StraightWeight, Up(Math.Max(least, gap)));
                }
            }
            // Each round after the first starts from the last answer: the constraints are the same, only the weights
            // changed, so few exchanges are left to make.
            try { x = solver.Solve(start: x.Length > 0 ? x : null); }
            catch (InvalidOperationException) when (hard.Count > 0)
            {
                // The lines by corners ask for more than the layers can give together: they are left to the costs.
                hard.Clear();
                round--;
                continue;
            }
            if (round == Reweightings) break;
            double scale = gap * BendScale;
            for (int k = 0; k < lines.Count; k++)
            {
                long d = x[lines[k].V] - x[lines[k].U];
                double jog = d < lines[k].Lo ? lines[k].Lo - d : d > lines[k].Hi ? d - lines[k].Hi : 0;
                bend[k] = (long)Math.Round(BendWeight * lines[k].Weight * scale / (jog + scale));
            }
        }
        var pos = new double[total];
        var bounds = new List<(double From, double To)>();
        double origin = lanes ? x[firstBoundary] : 0;
        for (int v = 0; v < total; v++) pos[v] = x[v] - origin;
        if (lanes)
            for (int lane = 0; lane < laneCount; lane++) bounds.Add((x[firstBoundary + lane] - origin, x[firstBoundary + lane + 1] - origin));
        Balance(layers, lines, bend, middles, hard, laneOf, separation, span, gap, lanes ? bounds : null, pos);
        if (!lanes) return (pos, bounds);
        // Each lane's boxes in its middle: moved together by half the difference between the room left on each side.
        for (int lane = 0; lane < laneCount; lane++)
        {
            var members = Enumerable.Range(0, total).Where(v => laneOf[v] == lane).ToList();
            if (members.Count == 0) continue;
            double left = members.Min(v => pos[v] - span[v] / 2) - bounds[lane].From, right = bounds[lane].To - members.Max(v => pos[v] + span[v] / 2);
            double shift = (right - left) / 2;
            foreach (int v in members) pos[v] += shift;
        }
        return (pos, bounds);
    }

    /// <summary>How far inside its straight stretch a line is kept, in gaps, so that no straight line runs along the corner of a box.</summary>
    internal const double ZoneMargin = 0.15;
    /// <summary>The weight of a line's length across the layers (a in <see cref="Positions"/>).</summary>
    internal const long StraightWeight = 1;
    /// <summary>The weight of a jog at first (B in <see cref="Positions"/>), against 1 for length.</summary>
    internal const long BendWeight = 4;
    /// <summary>How strongly a box with several boxes on one side is drawn to sit over the middle one (Ψ in <see cref="Positions"/>).</summary>
    internal const long Centring = 1;
    /// <summary>How many times the jogs are weighted again.</summary>
    internal const int Reweightings = 2;
    /// <summary>The jog, in gaps, at which a line's bend weight halves (s in <see cref="Positions"/>).</summary>
    internal const double BendScale = 0.5;
    /// <summary>How far inside a side a line's place keeps from the side's ends, and how far apart two places stay, in gaps between boxes: as the router keeps them (the renderer gives it 22 and 40 for a gap of 70).</summary>
    internal const double RouterSpacing = 22.0 / 70, RouterPortGap = 40.0 / 70;
    /// <summary>How far a line runs straight out of a corner before it turns, in gaps (room for an arrowhead, as the router keeps it).</summary>
    internal const double RouterEndRoom = 30.0 / 70;
    /// <summary>No limit, for a stretch open at one end.</summary>
    private const long Open = 1_000_000_000;

    /// <summary>
    /// Each line between neighbouring layers (two between the same places as one of twice the weight), with Ω times the
    /// count and its straight stretch Z = [Lo, Hi] for x(v) − x(u): the line is straight when its place on u's lower side
    /// and its place on v's upper side can face each other. On a side spread with n places, the k-th may slide from
    /// start + k·g to end − (n − 1 − k)·g, where start and end keep a little in from the corners and g is the room kept
    /// between places; parallel lines take neighbouring places and all of them must face. A bar takes a line anywhere
    /// along it; a dot or a ball only at its middle; a point of a long line is where it is.
    ///
    /// A decision takes lines at its point or by its corners, as the router draws them: of three on a side the outer
    /// two by the corners; of two, a line back up the drawing by the corner on its side and the other at the point, or
    /// when both flow on, the first at the point and the second by the right corner. A line out of a corner turns once
    /// at least; it turns only once when its other end lies beyond the corner by an arrowhead's room, so its stretch is
    /// open on that side.
    ///
    /// The router takes a line by a corner only where the run out of it, level with the decision, meets no other box in
    /// the decision's layer; else by the point, where it would run along the line already there. So for each line by a
    /// corner two constraints x(t) − x(f) ≥ δ are added to <paramref name="hard"/>: its other end's place beyond the
    /// corner by an arrowhead's room, and the nearest box on that side of the decision beyond that place by a spacing.
    /// </summary>
    private static List<(int U, int V, long Weight, long Lo, long Hi)> Zones(List<List<int>> layers, int boxes, List<List<int>> up,
        List<List<int>> down, List<double> span, double gap, Func<int, PortStyle> style, IReadOnlySet<(int, int)> turned,
        List<(int From, int To, long Length)> hard)
    {
        double endRoom = gap * RouterEndRoom;
        static long Up(double x) => (long)Math.Ceiling(x - 1e-9);
        // Where a line meets a decision's side: -1 the left corner, 1 the right corner, 0 the point.
        int Role(int b, List<(int Other, bool Back)> ends, int k)
        {
            if (b >= boxes || style(b) != PortStyle.Corners) return 0;
            int n = ends.Count;
            if (n == 3) return k - 1;
            if (n != 2) return 0;
            int backs = ends.Count(e => e.Back);
            if (backs == 1) return ends[k].Back ? (k == 0 ? -1 : 1) : 0;
            return k == 0 ? 0 : 1;
        }
        var place = new Dictionary<int, int>();
        var layerOf = new Dictionary<int, int>();
        for (int l = 0; l < layers.Count; l++)
            for (int k = 0; k < layers[l].Count; k++) (place[layers[l][k]], layerOf[layers[l][k]]) = (k, l);
        double spacing = gap * RouterSpacing, portGap = Math.Max(spacing, gap * RouterPortGap);
        // A line by decision d's corner on this side, to o (whose places relative to its middle are range).
        void Hold(int d, int o, int side, (double From, double To) range)
        {
            if (side < 0) hard.Add((o, d, Up(span[d] / 2 + endRoom + range.From)));
            else hard.Add((d, o, Up(span[d] / 2 + endRoom - range.To)));
            var row = layers[layerOf[d]];
            for (int j = place[d] + side; j >= 0 && j < row.Count; j += side)
            {
                int a = row[j];
                if (a >= boxes) continue;
                double need = span[a] / 2 + spacing;
                if (side < 0) hard.Add((a, o, Up(need - range.To)));
                else hard.Add((o, a, Up(need + range.From)));
                break;
            }
        }
        // Where the k-th of n places on box b's side may sit, from its middle.
        (double From, double To) Range(int b, int k, int n)
        {
            if (b >= boxes) return (0, 0);
            double half = span[b] / 2;
            switch (style(b))
            {
                case PortStyle.Centre:
                case PortStyle.Corners:
                    return (0, 0);
                case PortStyle.Bar:
                    double margin = Math.Min(spacing, span[b] * 0.2);
                    return (-half + margin, half - margin);
            }
            double keep = Math.Min(spacing * 0.4, span[b] * 0.1), inner = Math.Min(spacing, span[b] * 0.2);
            double room = n > 1 ? Math.Min(portGap, (span[b] - 2 * inner) / (n - 1)) : 0;
            double from = -half + keep + k * room, to = half - keep - (n - 1 - k) * room;
            if (from > to) from = to = -half + inner + (span[b] - 2 * inner) * (k + 0.5) / n;
            return (from, to);
        }
        var lines = new List<(int U, int V, long Weight, long Lo, long Hi)>();
        for (int u = 0; u < down.Count; u++)
        {
            var below = down[u].OrderBy(v => place[v]).ToList();
            var outs = below.Select(v => (v, turned.Contains((u, v)))).ToList();
            foreach (var g in down[u].GroupBy(v => v).OrderBy(g => place[g.Key]))
            {
                int v = g.Key, count = g.Count();
                int omega = u < boxes && v < boxes ? 1 : u < boxes || v < boxes ? 2 : 8;
                int k = below.IndexOf(v);
                var above = up[v].OrderBy(w => place[w]).ToList();
                var ins = above.Select(w => (w, turned.Contains((w, v)))).ToList();
                int j = above.IndexOf(u);
                double lo = double.NegativeInfinity, hi = double.PositiveInfinity;
                foreach (int i in count > 1 ? new[] { 0, count - 1 } : new[] { 0 })
                {
                    var a = Range(u, k + i, below.Count);
                    var b = Range(v, j + i, above.Count);
                    int fromCorner = Role(u, outs, k + i), intoCorner = fromCorner != 0 ? 0 : Role(v, ins, j + i);
                    if (fromCorner != 0) Hold(u, v, fromCorner, b);
                    else if (intoCorner != 0) Hold(v, u, intoCorner, a);
                    // Out of a corner of u: v's place beyond it; into a corner of v: u's place beyond it.
                    if (fromCorner < 0) hi = Math.Min(hi, -span[u] / 2 - endRoom - b.From);
                    else if (fromCorner > 0) lo = Math.Max(lo, span[u] / 2 + endRoom - b.To);
                    else if (intoCorner < 0) lo = Math.Max(lo, span[v] / 2 + endRoom + a.From);
                    else if (intoCorner > 0) hi = Math.Min(hi, a.To - span[v] / 2 - endRoom);
                    else
                    {
                        lo = Math.Max(lo, a.From - b.To);
                        hi = Math.Min(hi, a.To - b.From);
                    }
                }
                // Not right at the edge: the two places overlap by a margin, so that no line runs along a corner.
                if (!double.IsNegativeInfinity(lo) && !double.IsPositiveInfinity(hi) && hi - lo > 2 * gap * ZoneMargin) { lo += gap * ZoneMargin; hi -= gap * ZoneMargin; }
                long l = double.IsNegativeInfinity(lo) ? -Open : (long)Math.Ceiling(lo - 1e-9);
                long h = double.IsPositiveInfinity(hi) ? Open : (long)Math.Floor(hi + 1e-9);
                if (l > h) l = h = (long)Math.Round((lo + hi) / 2);
                lines.Add((u, v, omega * count, l, h));
            }
        }
        return lines;
    }

    /// <summary>
    /// The optimum of <see cref="Positions"/> is seldom the only one: a box whose lines pull it equally both ways costs
    /// the same anywhere between them. Each box is moved to the middle of the interval where the cost of its own lines,
    /// c(x) = Σ Ω·(a·|x − x(o)| + β·d(x, x(o) ± Z)), is least (found from the slopes of c between its corners), as far as
    /// its neighbours in the layer (and its lane) leave room, or as near to that interval as the room lets it. Such a move
    /// changes no other line's cost and does not raise its own, so the total never rises, and the drawing comes out
    /// balanced: a parent between its two children, not over one of them.
    /// </summary>
    private static void Balance(List<List<int>> layers, List<(int U, int V, long Weight, long Lo, long Hi)> lines, long[] bend,
        List<(int Box, int Middle)> middles, List<(int From, int To, long Length)> hard, List<int> laneOf,
        Func<int, int, double> separation, List<double> span, double gap, List<(double From, double To)>? laneBounds, double[] pos)
    {
        int total = pos.Length;
        // The constraints across the layers (lines by a decision's corners) bound a box's room as its neighbours do; a box
        // held by one is never pushed along.
        var held = Enumerable.Range(0, total).Select(_ => new List<(int Other, double Least, double Most)>()).ToArray();
        foreach (var (from, to, length) in hard)
        {
            held[to].Add((from, length, double.PositiveInfinity));
            held[from].Add((to, double.NegativeInfinity, -length));
        }
        // For each box, each line as (the other end, Ω, β, the straight stretch for this box's place relative to the other end).
        var links = Enumerable.Range(0, total).Select(_ => new List<(int Other, long Weight, long Bend, double From, double To)>()).ToArray();
        for (int k = 0; k < lines.Count; k++)
        {
            var (u, v, w, lo, hi) = lines[k];
            links[u].Add((v, w, bend[k], -hi, -lo));
            links[v].Add((u, w, bend[k], lo, hi));
        }
        foreach (var (box, middle) in middles) links[box].Add((middle, Centring, 0, 0, 0));
        bool Anchored(int b) => links[b].Count > 0 || held[b].Count > 0;
        for (int round = 0; round < 8; round++)
        {
            bool moved = false;
            var order = round % 2 == 0 ? layers : Enumerable.Reverse(layers).ToList();
            foreach (var row in order)
                for (int k = 0; k < row.Count; k++)
                {
                    int v = row[k];
                    var mine = links[v];
                    if (mine.Count == 0) continue;
                    // The least of c: the slope just right of a corner b is what the terms rising there and beyond add,
                    // less what the terms still falling take away; just left of it, likewise.
                    var corners = mine.SelectMany(l => new[] { pos[l.Other] + l.From, pos[l.Other], pos[l.Other] + l.To }).Order().ToList();
                    double SlopeRight(double b) => mine.Sum(l => l.Weight * StraightWeight * (pos[l.Other] <= b + 1e-9 ? 1 : -1)
                        + l.Bend * (pos[l.Other] + l.To <= b + 1e-9 ? 1 : pos[l.Other] + l.From > b + 1e-9 ? -1 : 0));
                    double SlopeLeft(double b) => mine.Sum(l => l.Weight * StraightWeight * (pos[l.Other] < b - 1e-9 ? 1 : -1)
                        + l.Bend * (pos[l.Other] + l.To < b - 1e-9 ? 1 : pos[l.Other] + l.From >= b - 1e-9 ? -1 : 0));
                    double lo = corners.First(b => SlopeRight(b) >= 0), hi = corners.Last(b => SlopeLeft(b) <= 0);
                    // The room the neighbours in the layer leave, and the lane. Boxes with no lines on the way are pushed
                    // along in front of it, so the room reaches past them to the next box with lines (or their lanes).
                    double least = LaneFrom(v), most = LaneTo(v), need = 0;
                    foreach (var (other, after, before) in held[v])
                    {
                        least = Math.Max(least, pos[other] + after);
                        most = Math.Min(most, pos[other] + before);
                    }
                    for (int j = k - 1, next = v; j >= 0; next = row[j], j--)
                    {
                        need += separation(row[j], next);
                        if (Anchored(row[j])) { least = Math.Max(least, pos[row[j]] + need); break; }
                        least = Math.Max(least, LaneFrom(row[j]) + need);
                    }
                    need = 0;
                    for (int j = k + 1, before = v; j < row.Count; before = row[j], j++)
                    {
                        need += separation(before, row[j]);
                        if (Anchored(row[j])) { most = Math.Min(most, pos[row[j]] - need); break; }
                        most = Math.Min(most, LaneTo(row[j]) - need);
                    }
                    if (least > most + 1e-6) continue;
                    most = Math.Max(most, least);
                    // Within the least, as far as the room goes, the place where fewest lines jog, nearest the middle
                    // of it (the cost is the same all along it, but a jog counts once however small, and a small one
                    // looks like a slip); else the end of the room nearest the least.
                    double from = Math.Max(lo, least), to = Math.Min(hi, most), target;
                    if (from > to) target = hi < least ? least : most;
                    else
                    {
                        double middle = (from + to) / 2;
                        int Jogs(double x) => mine.Count(l => l.Bend > 0 && (x < pos[l.Other] + l.From - 0.5 || x > pos[l.Other] + l.To + 0.5));
                        target = corners.Where(c => c >= from - 1e-9 && c <= to + 1e-9).Append(middle)
                            .OrderBy(Jogs).ThenBy(c => Math.Abs(c - middle)).ThenBy(c => c).First();
                    }
                    if (Math.Abs(target - pos[v]) <= 1e-6) continue;
                    pos[v] = target;
                    moved = true;
                    for (int j = k + 1; j < row.Count && !Anchored(row[j]); j++) pos[row[j]] = Math.Max(pos[row[j]], pos[row[j - 1]] + separation(row[j - 1], row[j]));
                    for (int j = k - 1; j >= 0 && !Anchored(row[j]); j--) pos[row[j]] = Math.Min(pos[row[j]], pos[row[j + 1]] - separation(row[j], row[j + 1]));
                }
            if (!moved) break;
        }

        double LaneFrom(int v) => laneBounds is null ? double.NegativeInfinity : laneBounds[laneOf[v]].From + span[v] / 2 + gap / 2;
        double LaneTo(int v) => laneBounds is null ? double.PositiveInfinity : laneBounds[laneOf[v]].To - span[v] / 2 - gap / 2;
    }

    /// <summary>
    /// For each box with two or more boxes on one side (not counting points of long lines), the middle one of them in
    /// layer order, or the two middle ones when they are even in number: a parent is drawn to sit over the middle of its
    /// children, and a child under the middle of its parents, so that the drawing looks balanced.
    /// </summary>
    private static List<(int Box, int Middle)> Middles(List<List<int>> layers, int boxes, List<List<int>> up, List<List<int>> down)
    {
        var place = new Dictionary<int, int>();
        foreach (var row in layers) for (int k = 0; k < row.Count; k++) place[row[k]] = k;
        var middles = new List<(int Box, int Middle)>();
        for (int b = 0; b < boxes; b++)
            foreach (var side in new[] { down[b], up[b] })
            {
                var near = side.Where(v => v < boxes).Distinct().OrderBy(v => place[v]).ToList();
                if (near.Count < 2) continue;
                middles.Add((b, near[(near.Count - 1) / 2]));
                if (near.Count % 2 == 0) middles.Add((b, near[near.Count / 2]));
            }
        return middles;
    }
}
