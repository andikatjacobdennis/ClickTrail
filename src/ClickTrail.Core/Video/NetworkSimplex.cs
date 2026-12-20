namespace ClickTrail.Core.Video;

/// <summary>
/// The network simplex method for the layering problem of layered drawings (Gansner, Koutsofios, North and Vo, "A
/// Technique for Drawing Directed Graphs", 1993): given edges u → v, each with a weight ω ≥ 0 and a least length
/// δ (an integer), find integer ranks λ that
/// <code>
///   minimise   Σ ω(u,v) · (λ(v) − λ(u))
///   subject to λ(v) − λ(u) ≥ δ(u,v)   for every edge
/// </code>
/// This is the dual of a minimum-cost flow problem, so the optimum is reached by moving from one spanning tree of tight
/// edges (λ(v) − λ(u) = δ) to another. Each tree edge has a cut value: the weighted sum of the edges that cross the cut
/// the tree edge makes, counted + when they point the same way across it and − when they point back. A negative cut
/// value means the drawing gets shorter by letting that edge go slack: it leaves the tree, the non-tree edge across
/// the same cut with the least slack enters it, and the ranks of the cut-off part move. When no cut value is negative
/// the ranks are optimal.
///
/// The same solver places boxes along their layers (the "priority" auxiliary graph of the same paper): with a node n_e
/// for each edge e = (u, v) and edges n_e → u, n_e → v of weight Ω(e)·ω(e) and length 0, plus an edge of length ρ(a, b)
/// and weight 0 from each box to its right-hand neighbour, the ranks are x coordinates that minimise
/// Σ Ω(e)·ω(e)·|x(u) − x(v)| with every box at least its separation from the next.
///
/// The constraints may form cycles, as long as no cycle asks for more than it gives back (the lengths round any cycle
/// add up to 0 or less): a value held within a stretch, a − t ≤ x ≤ a + t, is the pair of edges a → x and x → a, each of
/// length −t. The first feasible ranks then come from longest paths by the Bellman–Ford method.
///
/// Deterministic: ties go to the lower edge number, so the same graph always gives the same ranks.
/// </summary>
public sealed class NetworkSimplex
{
    private readonly int _n;
    private readonly List<(int Tail, int Head, long Weight, long Length)> _edges = new();

    public NetworkSimplex(int nodes) => _n = nodes;

    /// <summary>Adds the constraint λ(head) − λ(tail) ≥ <paramref name="length"/>, with the cost <paramref name="weight"/> per unit of λ(head) − λ(tail).</summary>
    public void Add(int tail, int head, long weight, long length)
    {
        if (tail == head || tail < 0 || head < 0 || tail >= _n || head >= _n) throw new ArgumentOutOfRangeException(nameof(tail));
        if (weight < 0) throw new ArgumentOutOfRangeException(nameof(weight));
        _edges.Add((tail, head, weight, length));
    }

    /// <summary>How many tree exchanges the last <see cref="Solve"/> made (for the benchmarks).</summary>
    public int Exchanges { get; private set; }

    /// <summary>
    /// The optimal ranks, each connected part shifted so that its least rank is 0. No cycle of the edges may have lengths that add up to more than 0.
    /// Stops after <paramref name="maxExchanges"/> exchanges (the ranks are then feasible but may not be optimal).
    /// </summary>
    public long[] Solve(int maxExchanges = 100_000)
    {
        Exchanges = 0;
        var rank = new long[_n];
        // Parallel edges: one edge with the summed weight and the longest length.
        var merged = new Dictionary<(int, int), (long W, long L)>();
        foreach (var (t, h, w, l) in _edges)
            merged[(t, h)] = merged.TryGetValue((t, h), out var m) ? (m.W + w, Math.Max(m.L, l)) : (w, l);
        var edges = merged.Select(kv => (Tail: kv.Key.Item1, Head: kv.Key.Item2, W: kv.Value.W, L: kv.Value.L)).ToArray();
        var incident = Enumerable.Range(0, _n).Select(_ => new List<int>()).ToArray();
        for (int k = 0; k < edges.Length; k++) { incident[edges[k].Tail].Add(k); incident[edges[k].Head].Add(k); }

        // A first feasible ranking: the least ranks of at least 0 that meet every constraint, by longest paths
        // (Bellman–Ford, with a queue of the nodes whose rank went up). A node raised more often than there are nodes
        // lies on a cycle that asks for more than it gives back, and then no ranks meet the constraints.
        {
            var queue = new Queue<int>(Enumerable.Range(0, _n));
            var queued = Enumerable.Repeat(true, _n).ToArray();
            var raised = new int[_n];
            while (queue.Count > 0)
            {
                int u = queue.Dequeue();
                queued[u] = false;
                foreach (int k in incident[u])
                {
                    if (edges[k].Tail != u) continue;
                    int v = edges[k].Head;
                    if (rank[u] + edges[k].L <= rank[v]) continue;
                    rank[v] = rank[u] + edges[k].L;
                    if (queued[v]) continue;
                    if (++raised[v] > _n) throw new InvalidOperationException("The constraints cannot all be met: a cycle of them asks for more than it gives back.");
                    queued[v] = true;
                    queue.Enqueue(v);
                }
            }
        }

        // Each connected part on its own.
        var part = new int[_n];
        Array.Fill(part, -1);
        int parts = 0;
        for (int s = 0; s < _n; s++)
        {
            if (part[s] >= 0) continue;
            var stack = new Stack<int>();
            stack.Push(s);
            part[s] = parts;
            while (stack.Count > 0)
            {
                int u = stack.Pop();
                foreach (int k in incident[u])
                {
                    int w = edges[k].Tail == u ? edges[k].Head : edges[k].Tail;
                    if (part[w] < 0) { part[w] = parts; stack.Push(w); }
                }
            }
            parts++;
        }
        for (int p = 0; p < parts; p++)
        {
            var nodes = Enumerable.Range(0, _n).Where(v => part[v] == p).ToList();
            if (nodes.Count > 1) SolvePart(nodes, edges, incident, rank, maxExchanges);
            long least = nodes.Min(v => rank[v]);
            foreach (int v in nodes) rank[v] -= least;
        }
        return rank;
    }

    private void SolvePart(List<int> nodes, (int Tail, int Head, long W, long L)[] edges, List<int>[] incident, long[] rank, int maxExchanges)
    {
        long Slack(int k) => rank[edges[k].Head] - rank[edges[k].Tail] - edges[k].L;
        var inTree = new bool[_n];
        var treeEdge = new bool[edges.Length];
        var treeAt = Enumerable.Range(0, _n).Select(_ => new List<int>()).ToArray();
        int size = 1;
        inTree[nodes[0]] = true;

        // A feasible tree: grow the tight tree; while it does not reach every node, move it by the least slack of an
        // edge leaving it, so that edge becomes tight and the tree can grow again.
        void Grow()
        {
            var stack = new Stack<int>(nodes.Where(v => inTree[v]));
            while (stack.Count > 0)
            {
                int u = stack.Pop();
                foreach (int k in incident[u])
                {
                    int w = edges[k].Tail == u ? edges[k].Head : edges[k].Tail;
                    if (inTree[w] || Slack(k) != 0) continue;
                    inTree[w] = true;
                    treeEdge[k] = true;
                    treeAt[u].Add(k);
                    treeAt[w].Add(k);
                    size++;
                    stack.Push(w);
                }
            }
        }
        Grow();
        while (size < nodes.Count)
        {
            int best = -1;
            long least = long.MaxValue;
            foreach (int v in nodes)
            {
                if (!inTree[v]) continue;
                foreach (int k in incident[v])
                {
                    if (inTree[edges[k].Tail] == inTree[edges[k].Head]) continue;
                    long s = Slack(k);
                    if (s < least || (s == least && k < best)) { least = s; best = k; }
                }
            }
            // The tree is at the tail: move it forward; at the head: move it back.
            long delta = inTree[edges[best].Tail] ? least : -least;
            foreach (int v in nodes) if (inTree[v]) rank[v] += delta;
            Grow();
        }

        // Postorder numbers: low and lim of each node (the numbers of its subtree run from low to lim), and the tree edge
        // to its parent. Numbering a subtree again keeps its numbers in the same range.
        var low = new int[_n];
        var lim = new int[_n];
        var parentEdge = new int[_n];
        var byNumber = new int[nodes.Count + 1];
        var walk = new Stack<(int Node, int Index)>();
        int Number(int top, int parent, int first, List<int>? order)
        {
            int next = first;
            parentEdge[top] = parent;
            low[top] = next;
            walk.Clear();
            walk.Push((top, 0));
            while (walk.Count > 0)
            {
                var (u, i) = walk.Pop();
                if (i < treeAt[u].Count)
                {
                    walk.Push((u, i + 1));
                    int k = treeAt[u][i];
                    if (k == parentEdge[u]) continue;
                    int w = edges[k].Tail == u ? edges[k].Head : edges[k].Tail;
                    parentEdge[w] = k;
                    low[w] = next;
                    walk.Push((w, 0));
                    continue;
                }
                byNumber[next] = u;
                lim[u] = next++;
                order?.Add(u);
            }
            return next;
        }
        int root = nodes[0];
        var postorder = new List<int>(nodes.Count);
        Number(root, -1, 1, postorder);

        // Cut values from the leaves up. The cut value of a tree edge is the weight of the edges from the side of its
        // tail to the side of its head, less the weight of those the other way (the tree edge itself counted). With F(S)
        // the weight of the edges leaving a set S less the weight of those entering it, F of a subtree is the sum of F
        // over its nodes, so a node's parent edge takes the node's own edges and the cut values of its children's edges.
        var cut = new long[edges.Length];
        foreach (int child in postorder)
        {
            int k = parentEdge[child];
            if (k < 0) continue;
            bool childIsTail = edges[k].Tail == child;
            long value = edges[k].W;
            foreach (int j in incident[child])
            {
                if (j == k) continue;
                bool isOut = edges[j].Tail == child;
                int other = isOut ? edges[j].Head : edges[j].Tail;
                bool pointsToHead = isOut == childIsTail;
                value += pointsToHead ? edges[j].W : -edges[j].W;
                if (treeEdge[j] && parentEdge[other] == j) value += pointsToHead ? -cut[j] : cut[j];
            }
            cut[k] = value;
        }
        bool Under(int v, int top) => low[top] <= lim[v] && lim[v] <= lim[top];

        // The ranks of a subtree moved by delta.
        void Move(int top, long delta)
        {
            var stack = new Stack<int>();
            stack.Push(top);
            while (stack.Count > 0)
            {
                int u = stack.Pop();
                rank[u] += delta;
                foreach (int k in treeAt[u])
                    if (k != parentEdge[u]) stack.Push(edges[k].Tail == u ? edges[k].Head : edges[k].Tail);
            }
        }
        // From v up to the first node whose subtree holds w, each parent edge's cut value changed by the leaving
        // edge's: up if the walk goes along the edge in the direction given, down if against it. Returns that node.
        int Climb(int v, int w, long value, bool forward)
        {
            while (!(low[v] <= lim[w] && lim[w] <= lim[v]))
            {
                int k = parentEdge[v];
                bool along = v == edges[k].Tail ? forward : !forward;
                cut[k] += along ? value : -value;
                v = lim[edges[k].Tail] > lim[edges[k].Head] ? edges[k].Tail : edges[k].Head;
            }
            return v;
        }

        int search = 0;
        while (Exchanges < maxExchanges)
        {
            // The leaving edge: a tree edge with a negative cut value (searched round from where the last search ended).
            int leave = -1;
            for (int t = 0; t < edges.Length; t++)
            {
                int k = (search + t) % edges.Length;
                if (treeEdge[k] && cut[k] < 0) { leave = k; search = k + 1; break; }
            }
            if (leave < 0) break;
            // The entering edge: from the head side of the cut to the tail side, with the least slack.
            int tail = edges[leave].Tail, head = edges[leave].Head;
            bool tailBelow = lim[tail] < lim[head];
            int cutRoot = tailBelow ? tail : head;
            int enter = -1;
            long least = long.MaxValue;
            void Consider(int k)
            {
                if (treeEdge[k]) return;
                bool tailUnder = Under(edges[k].Tail, cutRoot), headUnder = Under(edges[k].Head, cutRoot);
                if (!(tailBelow ? !tailUnder && headUnder : tailUnder && !headUnder)) return;
                long s = Slack(k);
                if (s < least || (s == least && k < enter)) { least = s; enter = k; }
            }
            // The edges across the cut: from the nodes of the part cut off when it is the smaller, else all of them.
            if (2 * (lim[cutRoot] - low[cutRoot] + 1) < nodes.Count)
            {
                for (int number = low[cutRoot]; number <= lim[cutRoot]; number++)
                    foreach (int k in incident[byNumber[number]]) Consider(k);
            }
            else
                for (int k = 0; k < edges.Length; k++) Consider(k);
            if (enter < 0) break;
            // The side cut off moves so that the entering edge becomes tight: the tail side back, or the head side on.
            if (least > 0) Move(cutRoot, tailBelow ? -least : least);
            // Cut values change only along the tree path the entering edge closes; numbers only below where it meets.
            long value = cut[leave];
            int meet = Climb(edges[enter].Tail, edges[enter].Head, value, true);
            Climb(edges[enter].Head, edges[enter].Tail, value, false);
            cut[enter] = -value;
            cut[leave] = 0;
            treeEdge[leave] = false;
            treeAt[tail].Remove(leave);
            treeAt[head].Remove(leave);
            treeEdge[enter] = true;
            treeAt[edges[enter].Tail].Add(enter);
            treeAt[edges[enter].Head].Add(enter);
            Number(meet, parentEdge[meet], low[meet], null);
            Exchanges++;
        }
    }
}
