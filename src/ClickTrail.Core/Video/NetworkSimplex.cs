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
    /// <paramref name="start"/> (a warm start) gives ranks to begin from, such as the answer to the same constraints
    /// with other weights: from near the optimum, few exchanges are left to make. Any rank too low to meet the
    /// constraints is raised first, so the start need not be feasible.
    /// </summary>
    public long[] Solve(int maxExchanges = 100_000, IReadOnlyList<long>? start = null)
    {
        Exchanges = 0;
        var rank = new long[_n];
        if (start is not null && start.Count == _n) for (int v = 0; v < _n; v++) rank[v] = start[v];
        // Parallel edges: one edge with the summed weight and the longest length.
        var merged = new Dictionary<(int, int), (long W, long L)>();
        foreach (var (t, h, w, l) in _edges)
            merged[(t, h)] = merged.TryGetValue((t, h), out var m) ? (m.W + w, Math.Max(m.L, l)) : (w, l);
        var edges = merged.Select(kv => (Tail: kv.Key.Item1, Head: kv.Key.Item2, W: kv.Value.W, L: kv.Value.L)).ToArray();
        var incident = Enumerable.Range(0, _n).Select(_ => new List<int>()).ToArray();
        for (int k = 0; k < edges.Length; k++) { incident[edges[k].Tail].Add(k); incident[edges[k].Head].Add(k); }

        // A first feasible ranking: the least ranks, at least the start (0 if none), that meet every constraint, by
        // longest paths (Bellman–Ford, with a queue of the nodes whose rank went up). A node raised more often than
        // there are nodes lies on a cycle that asks for more than it gives back, and then no ranks meet the constraints.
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
        var treeEdge = new bool[edges.Length];
        var treeAt = Enumerable.Range(0, _n).Select(_ => new List<int>()).ToArray();

        // A feasible tree, by merging trees: first each node joins the tight tree found from the first node not yet in
        // one (a walk along edges of no slack). Then, smallest tree first, a tree moves by the least slack of the edges
        // between it and the others, which makes that edge tight, and joins the tree at its other end. The trees that
        // move are never larger than the ones they join, so a node moves at most log₂ n times: O(m log n) in all, where
        // growing one tree and moving it each time takes O(n m). (Gansner, Koutsofios, North and Vo, section 2.3, grow
        // one tree; merging the smallest first is the union by size of Tarjan, 1975.)
        var tree = new int[_n];
        foreach (int v in nodes) tree[v] = -1;
        var members = new List<List<int>?>();
        var reach = new Stack<int>();
        foreach (int s in nodes)
        {
            if (tree[s] >= 0) continue;
            var own = new List<int> { s };
            tree[s] = members.Count;
            reach.Push(s);
            while (reach.Count > 0)
            {
                int u = reach.Pop();
                foreach (int k in incident[u])
                {
                    int w = edges[k].Tail == u ? edges[k].Head : edges[k].Tail;
                    if (tree[w] >= 0 || Slack(k) != 0) continue;
                    tree[w] = tree[s];
                    treeEdge[k] = true;
                    treeAt[u].Add(k);
                    treeAt[w].Add(k);
                    own.Add(w);
                    reach.Push(w);
                }
            }
            members.Add(own);
        }
        var smallest = new PriorityQueue<int, (int Size, int Tree)>();
        for (int t = 0; t < members.Count; t++) smallest.Enqueue(t, (members[t]!.Count, t));
        int trees = members.Count;
        while (trees > 1)
        {
            smallest.TryDequeue(out int t, out var key);
            var own = members[t];
            // A tree already merged, or listed again since at a larger size.
            if (own is null || own.Count != key.Size) continue;
            int best = -1;
            long least = long.MaxValue;
            foreach (int v in own)
                foreach (int k in incident[v])
                {
                    if (tree[edges[k].Tail] == tree[edges[k].Head]) continue;
                    long s = Slack(k);
                    if (s < least || (s == least && k < best)) { least = s; best = k; }
                }
            // The tree is at the tail: it moves forward; at the head: back. No edge it has to another tree has less
            // slack than the one chosen, so every edge stays feasible.
            long delta = tree[edges[best].Tail] == t ? least : -least;
            foreach (int v in own) rank[v] += delta;
            int other = tree[edges[best].Tail] == t ? tree[edges[best].Head] : tree[edges[best].Tail];
            treeEdge[best] = true;
            treeAt[edges[best].Tail].Add(best);
            treeAt[edges[best].Head].Add(best);
            foreach (int v in own) tree[v] = other;
            members[other]!.AddRange(own);
            members[t] = null;
            smallest.Enqueue(other, (members[other]!.Count, other));
            trees--;
        }

        // The tree hangs from the first node: each node's tree edge to its parent (-1 at the top).
        var parentEdge = new int[_n];
        int root = nodes[0];
        var postorder = new List<int>(nodes.Count);
        {
            var walk = new Stack<(int Node, int Index)>();
            parentEdge[root] = -1;
            walk.Push((root, 0));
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
                    walk.Push((w, 0));
                    continue;
                }
                postorder.Add(u);
            }
        }
        int Parent(int v) => edges[parentEdge[v]].Tail == v ? edges[parentEdge[v]].Head : edges[parentEdge[v]].Tail;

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

        // Marks made new for each exchange by a new stamp, so that none has to be cleared: which side's walk reached a
        // node, and which end's climb passed it.
        var reached = new int[_n];
        var passed = new int[_n];
        int stamp = 0;
        var walks = new[] { new Stack<int>(), new Stack<int>() };
        var found = new[] { new List<int>(), new List<int>() };

        // From v up to top, each parent edge's cut value changed by the leaving edge's: up if the climb goes along the
        // edge in the direction given, down if against it.
        void Climb(int v, int top, long value, bool forward)
        {
            while (v != top)
            {
                int k = parentEdge[v];
                bool along = v == edges[k].Tail ? forward : !forward;
                cut[k] += along ? value : -value;
                v = Parent(v);
            }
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
            int tail = edges[leave].Tail, head = edges[leave].Head;
            stamp++;

            // The two sides of the cut, the tail's (0) and the head's (1), walked along the tree a node at a time each in
            // turn until one is done: that one is the smaller, found in at most twice its size.
            int done = -1;
            for (int s = 0; s < 2; s++)
            {
                walks[s].Clear();
                found[s].Clear();
                int from = s == 0 ? tail : head;
                reached[from] = 2 * stamp + s;
                walks[s].Push(from);
            }
            while (done < 0)
                for (int s = 0; s < 2; s++)
                {
                    if (walks[s].Count == 0) { done = s; break; }
                    int u = walks[s].Pop();
                    found[s].Add(u);
                    foreach (int k in treeAt[u])
                    {
                        if (k == leave) continue;
                        int w = edges[k].Tail == u ? edges[k].Head : edges[k].Tail;
                        if (reached[w] == 2 * stamp + s) continue;
                        reached[w] = 2 * stamp + s;
                        walks[s].Push(w);
                    }
                }
            var smaller = found[done];
            int mark = 2 * stamp + done;

            // The entering edge: from the head's side of the cut to the tail's, with the least slack (the lower number
            // on a tie). Every edge across has one end on the smaller side.
            int enter = -1;
            long least = long.MaxValue;
            foreach (int v in smaller)
                foreach (int k in incident[v])
                {
                    if (treeEdge[k]) continue;
                    bool tailOn = reached[edges[k].Tail] == mark, headOn = reached[edges[k].Head] == mark;
                    if (!(done == 0 ? !tailOn && headOn : tailOn && !headOn)) continue;
                    long slack = Slack(k);
                    if (slack < least || (slack == least && k < enter)) { least = slack; enter = k; }
                }
            if (enter < 0) break;
            // The smaller side moves so that the entering edge becomes tight: the tail's side back, or the head's on.
            if (least > 0)
            {
                long delta = done == 0 ? -least : least;
                foreach (int v in smaller) rank[v] += delta;
            }

            // Cut values change only along the tree path the entering edge closes: from each of its ends up to where
            // the two climbs meet, climbed a step each in turn so that neither goes higher than it must.
            int c = edges[enter].Tail, d = edges[enter].Head, meet = -1;
            passed[c] = 2 * stamp;
            passed[d] = 2 * stamp + 1;
            for (int a = c, b = d; meet < 0; )
            {
                if (parentEdge[a] >= 0)
                {
                    a = Parent(a);
                    if (passed[a] == 2 * stamp + 1) { meet = a; break; }
                    passed[a] = 2 * stamp;
                }
                if (parentEdge[b] >= 0)
                {
                    b = Parent(b);
                    if (passed[b] == 2 * stamp) { meet = b; break; }
                    passed[b] = 2 * stamp + 1;
                }
            }
            long value = cut[leave];
            Climb(c, meet, value, true);
            Climb(d, meet, value, false);
            cut[enter] = -value;
            cut[leave] = 0;

            // The part below the leaving edge hangs from the entering edge instead: the parents along the path from
            // the entering edge's end in that part up to the leaving edge turn round.
            int below = parentEdge[tail] == leave ? tail : head;
            int hung = below == tail ? edges[enter].Head : edges[enter].Tail;
            for (int v = hung, edge = enter; ; )
            {
                int next = parentEdge[v];
                int above = edges[next].Tail == v ? edges[next].Head : edges[next].Tail;
                parentEdge[v] = edge;
                if (v == below) break;
                edge = next;
                v = above;
            }
            treeEdge[leave] = false;
            treeAt[tail].Remove(leave);
            treeAt[head].Remove(leave);
            treeEdge[enter] = true;
            treeAt[c].Add(enter);
            treeAt[d].Add(enter);
            Exchanges++;
        }
    }
}
