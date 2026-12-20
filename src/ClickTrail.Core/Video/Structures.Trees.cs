using System.Globalization;

namespace ClickTrail.Core.Video;

/// <summary>
/// Hash tables, heaps and search trees: each change worked out as the small moves a teacher would show, one at a time,
/// with the working written above (a hash worked out, why a walk goes left, why two items swap).
/// </summary>
public static partial class Structures
{
    /// <summary>Buckets a hash table has when it does not say.</summary>
    public const int DefaultBuckets = 7;
    public const int FewestBuckets = 2, MostBuckets = 13;
    /// <summary>The most levels a search tree draws: past that its nodes get too small.</summary>
    public const int DeepestTree = 8;

    private static int BucketsOf(Structure s) => Math.Clamp(s.Buckets ?? DefaultBuckets, FewestBuckets, MostBuckets);

    /// <summary>A comparison in a hash table, heap or tree when "speed" does not say: long enough to read its working.</summary>
    public const double WorkedCompareSeconds = 1.2;

    /// <summary>
    /// How long a move of a hash table, heap or tree takes: each comes with a line of working to read, so they are slower
    /// than an array's. "speed" sets a comparison's seconds, and the rest in step with it.
    /// </summary>
    private static double Worked(StructureAction a, double? speed)
    {
        double scale = Math.Clamp(speed ?? WorkedCompareSeconds, 0.2, 3) / WorkedCompareSeconds;
        double seconds = a switch
        {
            StructureAction.Compare => WorkedCompareSeconds,
            StructureAction.Hash => 1.8,
            StructureAction.Rotate => 1.4,
            StructureAction.Swap => 1.0,
            StructureAction.Show => 1.1,
            _ => 1.2,
        };
        return seconds * scale;
    }

    private static void ShapeProblems(Structure s, string at, List<string> problems)
    {
        bool hash = s.Type == StructureKind.Hash, tree = s.Type == StructureKind.Tree, heap = s.Type == StructureKind.Heap;
        if (s.Buckets is not null && !hash) problems.Add($"{at}: \"buckets\" is for hash tables.");
        if (s.Probe != ProbeKind.Chain && !hash) problems.Add($"{at}: \"probe\" is for hash tables.");
        if (s.Order != HeapOrder.Min && !heap) problems.Add($"{at}: \"order\" is for heaps.");
        if (s.Balance && !tree) problems.Add($"{at}: \"balance\" is for search trees.");
        if (hash && s.Buckets is { } n)
        {
            if (n < FewestBuckets || n > MostBuckets) problems.Add($"{at}: \"buckets\" is {FewestBuckets} to {MostBuckets}.");
        }
        if (hash && s.Probe == ProbeKind.Linear && s.Items.Count > BucketsOf(s))
            problems.Add($"{at}: {s.Items.Count} keys do not fit in {BucketsOf(s)} places.");
        if (hash || tree)
            foreach (var twice in s.Items.GroupBy(v => v, StringComparer.Ordinal).Where(g => g.Count() > 1).Take(1))
                problems.Add(hash ? $"{at}: \"{twice.Key}\" is in the table twice: each key is there once."
                    : $"{at}: \"{twice.Key}\" is in the tree twice: each value is there once.");
        if (tree && s.Items.Count <= MostItems)
        {
            var w = new Work();
            foreach (var v in s.Items.Distinct(StringComparer.Ordinal)) w.Items.Add(new StructureItem(w.NextId++, v));
            Start(s, w);
            int depth = Height(w, w.Head);
            if (depth > DeepestTree) problems.Add($"{at}: the tree is {depth} levels deep, too deep to draw: add the items in another order, or set \"balance\": true.");
        }
    }

    /// <summary>A tree or table built from its items before the scene starts: nothing is shown moving.</summary>
    private static void Start(Structure s, Work w)
    {
        if (s.Type is StructureKind.Table or StructureKind.Sets or StructureKind.Map) StartOther(s, w);
        else if (s.Type == StructureKind.Graph) StartGraph(s, w);
        else if (s.Type == StructureKind.Tree)
        {
            var items = w.Items.ToList();
            w.Items.Clear();
            w.Head = -1;
            foreach (var item in items)
            {
                if (w.Items.Any(x => x.Value == item.Value)) continue;
                Attach(w, item);
                if (s.Balance) Rebalance(w, null);
            }
            Reorder(w);
        }
        else if (s.Type == StructureKind.Hash)
        {
            int n = BucketsOf(s);
            var items = w.Items.ToList();
            w.Items.Clear();
            foreach (var item in items)
            {
                if (w.Items.Any(x => x.Value == item.Value)) continue;
                int b = HashOf(item.Value, n, out _);
                if (s.Probe == ProbeKind.Linear)
                {
                    int tries = 0;
                    while (tries < n && w.Bucket.ContainsValue(b)) { b = (b + 1) % n; tries++; }
                    if (tries == n) continue;
                }
                w.Items.Add(item);
                w.Bucket[item.Id] = b;
            }
        }
        w.Detail = null;
    }

    /// <summary>
    /// A key's bucket, and the working to show: a whole number taken mod the buckets, other keys by adding up their
    /// letter codes first.
    /// </summary>
    public static int HashOf(string key, int buckets, out string working)
    {
        if (long.TryParse(key, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long whole))
        {
            int b = (int)(((whole % buckets) + buckets) % buckets);
            working = string.Create(CultureInfo.InvariantCulture, $"{key} mod {buckets} = {b}");
            return b;
        }
        long sum = 0;
        foreach (char ch in key) sum += ch;
        int bucket = (int)(sum % buckets);
        working = key.Length <= 4
            ? string.Create(CultureInfo.InvariantCulture, $"\"{key}\": {string.Join(" + ", key.Select(ch => ((int)ch).ToString(CultureInfo.InvariantCulture)))} = {sum}, and {sum} mod {buckets} = {bucket}")
            : string.Create(CultureInfo.InvariantCulture, $"\"{key}\": its letter codes add up to {sum}, and {sum} mod {buckets} = {bucket}");
        return bucket;
    }

    /// <summary>A value as it is written in the working: numbers bare, text in quotes.</summary>
    private static string Shown(string v) => Number(v, out _) ? v : $"\"{v}\"";

    /// <summary>How one value stands to another, in words: numbers are smaller or bigger, text comes before or after.</summary>
    private static string Than(string a, string b, bool less) =>
        Number(a, out _) && Number(b, out _) ? (less ? "is smaller than" : "is bigger than") : (less ? "comes before" : "comes after");

    // ------------------------------------------------------------------ one step

    private static void ShapeStep(Structure s, Work w, StructureStep step, StructureState before,
        List<(StructureAction, StructureState, StructureState, IReadOnlyList<int>)> moves, Action<string> problem)
    {
        var last = before;
        void Emit(StructureAction a, params int[] ids)
        {
            var now = w.Snap();
            moves.Add((a, last, now, ids));
            last = now;
        }

        var named = new List<string>();
        void Name(bool set, string name) { if (set) named.Add(name); }
        Name(step.Compare is not null, "compare"); Name(step.Swap is not null, "swap"); Name(step.Pointers is not null, "pointers");
        Name(step.Done is not null, "done"); Name(step.Mark is not null, "mark"); Name(step.Set is not null, "set");
        Name(step.Push is not null, "push"); Name(step.Pop, "pop"); Name(step.Enqueue is not null, "enqueue"); Name(step.Dequeue, "dequeue");
        Name(step.Insert is not null, "insert"); Name(step.Delete is not null, "delete"); Name(step.Reverse, "reverse");
        Name(step.Add is not null, "add"); Name(step.Find is not null, "find"); Name(step.Remove is not null, "remove");
        Name(step.Build, "build"); Name(step.RotateLeft is not null, "rotateLeft"); Name(step.RotateRight is not null, "rotateRight");
        Name(step.Fill is not null, "fill"); Name(step.Call is not null, "call"); Name(step.Return is not null, "return");
        Name(step.Light is not null, "light"); Name(step.Put is not null, "put"); Name(step.Get is not null, "get");
        var (kind, allowed) = s.Type switch
        {
            StructureKind.Hash => ("hash table", new[] { "add", "find", "remove" }),
            StructureKind.Heap => ("heap", new[] { "push", "pop", "build" }),
            _ => ("search tree", new[] { "add", "find", "remove", "rotateLeft", "rotateRight" }),
        };
        foreach (var n in named.Where(n => !allowed.Contains(n)).Take(1))
            problem(s.Type == StructureKind.Heap
                ? $"\"{n}\" does not go with \"push\", \"pop\" or \"build\": give it a step of its own."
                : $"\"{n}\" is not for a {kind}: its steps are {string.Join(", ", allowed.Select(a => $"\"{a}\""))} and \"note\".");
        int changes = named.Count(allowed.Contains);
        if (changes > 1) problem($"one change at a time: {string.Join(", ", allowed.Select(a => $"\"{a}\""))}.");
        if (named.Count == 0 && step.Note is null) problem($"it does nothing: give it {string.Join(", ", allowed.Select(a => $"\"{a}\""))} or a note.");
        if (changes != 1) { Emit(StructureAction.Show); return; }

        string? Fits(string v)
        {
            if (v.Length > LongestValue) { problem($"\"{v}\" is too long for a cell (up to {LongestValue} characters)."); return null; }
            if (w.Items.Count >= MostItems) { problem($"more than {MostItems} items."); return null; }
            return v;
        }

        switch (s.Type)
        {
            case StructureKind.Heap: HeapStep(s, w, step, Emit, problem, Fits); break;
            case StructureKind.Tree: TreeStep(s, w, step, Emit, problem, Fits); break;
            default: HashStep(s, w, step, Emit, problem, Fits); break;
        }
    }

    // ------------------------------------------------------------------ heaps

    /// <summary>Whether <paramref name="a"/> belongs above <paramref name="b"/> in this heap.</summary>
    private static bool Above(Structure s, string a, string b) => s.Order == HeapOrder.Min ? Order(a, b) < 0 : Order(a, b) > 0;

    /// <summary>Whether the items are in heap order: no child above its parent.</summary>
    public static bool IsHeap(Structure s, IReadOnlyList<StructureItem> items)
    {
        for (int k = 1; k < items.Count; k++) if (Above(s, items[k].Value, items[(k - 1) / 2].Value)) return false;
        return true;
    }

    private static void HeapStep(Structure s, Work w, StructureStep step, Action<StructureAction, int[]> emit, Action<string> problem, Func<string, string?> fits)
    {
        void Emit(StructureAction a, params int[] ids) => emit(a, ids);
        bool min = s.Order == HeapOrder.Min;
        string word = min ? "smaller" : "bigger", most = min ? "smallest" : "largest";
        string notHeap = $"the items are not in {(min ? "min" : "max")}-heap order yet: begin with a step {{ \"build\": true }}, or give them in heap order.";

        void SiftUp(int i)
        {
            while (i > 0)
            {
                int p = (i - 1) / 2;
                var child = w.Items[i];
                var parent = w.Items[p];
                w.Comparisons++;
                bool up = Above(s, child.Value, parent.Value);
                w.Detail = up ? $"{child.Value} is {word} than its parent {parent.Value}: swap them" : $"{child.Value} is not {word} than its parent {parent.Value}: it stays";
                Emit(StructureAction.Compare, parent.Id, child.Id);
                if (!up) return;
                (w.Items[i], w.Items[p]) = (parent, child);
                w.Swaps++;
                Emit(StructureAction.Swap, child.Id, parent.Id);
                i = p;
            }
        }

        void SiftDown(int i)
        {
            while (true)
            {
                int l = 2 * i + 1, r = l + 1, n = w.Items.Count;
                if (l >= n) return;
                int best = r < n && Above(s, w.Items[r].Value, w.Items[l].Value) ? r : l;
                var node = w.Items[i];
                var child = w.Items[best];
                w.Comparisons += r < n ? 2 : 1;
                bool down = Above(s, child.Value, node.Value);
                w.Detail = down ? $"{child.Value} is the {most} of {node.Value} and its children: swap them"
                    : $"{node.Value} is not {(min ? "bigger" : "smaller")} than its children: it stays";
                Emit(StructureAction.Compare, r < n ? new[] { node.Id, w.Items[l].Id, w.Items[r].Id } : new[] { node.Id, child.Id });
                if (!down) return;
                (w.Items[i], w.Items[best]) = (child, node);
                w.Swaps++;
                Emit(StructureAction.Swap, child.Id, node.Id);
                i = best;
            }
        }

        if (step.Push is { } pushed)
        {
            if (!IsHeap(s, w.Items)) { problem(notHeap); return; }
            if (fits(pushed) is null) return;
            var item = new StructureItem(w.NextId++, pushed);
            w.Items.Add(item);
            w.Detail = $"{pushed} goes in at the end";
            Emit(StructureAction.Push, item.Id);
            SiftUp(w.Items.Count - 1);
        }
        else if (step.Pop)
        {
            if (w.Items.Count == 0) { problem("\"pop\" on an empty heap."); return; }
            if (!IsHeap(s, w.Items)) { problem(notHeap); return; }
            var top = w.Items[0];
            var end = w.Items[^1];
            w.Detail = w.Items.Count > 1 ? $"{top.Value} leaves the top, and the last item, {end.Value}, takes its place" : $"{top.Value} leaves the top";
            if (w.Items.Count > 1) w.Items[0] = end;
            w.Items.RemoveAt(w.Items.Count - 1);
            w.Done.Remove(top.Id);
            Emit(StructureAction.Pop, top.Id, end.Id);
            SiftDown(0);
        }
        else
        {
            // Build: each parent sifts down, from the last parent back to the top.
            if (IsHeap(s, w.Items))
            {
                w.Detail = $"the items are in {(min ? "min" : "max")}-heap order already";
                Emit(StructureAction.Show);
                return;
            }
            for (int i = w.Items.Count / 2 - 1; i >= 0; i--) SiftDown(i);
        }
    }

    // ------------------------------------------------------------------ search trees

    private static (int Left, int Right) Kids(Work w, int id) => id >= 0 && w.Links.TryGetValue(id, out var k) ? k : (-1, -1);

    private static string ValueOf(Work w, int id) => w.Items.First(x => x.Id == id).Value;

    /// <summary>A tree's levels below and including <paramref name="id"/>.</summary>
    private static int Height(Work w, int id, int guard = 0) =>
        id < 0 || guard > MostItems * 2 ? 0 : 1 + Math.Max(Height(w, Kids(w, id).Left, guard + 1), Height(w, Kids(w, id).Right, guard + 1));

    /// <summary>How much taller a node's right side is than its left.</summary>
    private static int Lean(Work w, int id) => Height(w, Kids(w, id).Right) - Height(w, Kids(w, id).Left);

    private static Dictionary<int, int> Parents(Work w)
    {
        var parents = new Dictionary<int, int>();
        foreach (var (id, (l, r)) in w.Links)
        {
            if (l >= 0) parents[l] = id;
            if (r >= 0) parents[r] = id;
        }
        return parents;
    }

    /// <summary>A new node put in its place, without showing the walk.</summary>
    private static void Attach(Work w, StructureItem item)
    {
        w.Items.Add(item);
        w.Links[item.Id] = (-1, -1);
        if (w.Head < 0) { w.Head = item.Id; return; }
        int cur = w.Head;
        for (int guard = 0; guard <= MostItems * 2; guard++)
        {
            var (l, r) = Kids(w, cur);
            bool left = Order(item.Value, ValueOf(w, cur)) < 0;
            int next = left ? l : r;
            if (next < 0) { w.Links[cur] = left ? (item.Id, r) : (l, item.Id); return; }
            cur = next;
        }
    }

    /// <summary>A tree's items in order (left to right), which is also where each is drawn across.</summary>
    private static void Reorder(Work w)
    {
        var byId = w.Items.ToDictionary(x => x.Id);
        var order = new List<StructureItem>();
        var seen = new HashSet<int>();
        void Walk(int id)
        {
            if (id < 0 || !byId.ContainsKey(id) || !seen.Add(id)) return;
            var (l, r) = Kids(w, id);
            Walk(l);
            order.Add(byId[id]);
            Walk(r);
        }
        Walk(w.Head);
        w.Items = order;
    }

    /// <summary>Puts <paramref name="now"/> where <paramref name="old"/> hung from its parent (or makes it the root).</summary>
    private static void Replace(Work w, Dictionary<int, int> parents, int old, int now)
    {
        if (!parents.TryGetValue(old, out int p)) { w.Head = now; return; }
        var (l, r) = Kids(w, p);
        w.Links[p] = l == old ? (now, r) : (l, now);
    }

    /// <summary>Turns the tree at <paramref name="x"/>: its right child moves up (left), or its left child (right).</summary>
    private static int Turn(Work w, int x, bool left)
    {
        var parents = Parents(w);
        var (xl, xr) = Kids(w, x);
        int y = left ? xr : xl;
        var (yl, yr) = Kids(w, y);
        if (left) { w.Links[x] = (xl, yl); w.Links[y] = (x, yr); }
        else { w.Links[x] = (yr, xr); w.Links[y] = (yl, x); }
        Replace(w, parents, x, y);
        Reorder(w);
        return y;
    }

    /// <summary>
    /// Keeps a tree balanced (an AVL tree): while some node's sides differ by more than one level, the lowest such node
    /// is turned (twice when its taller child leans the other way), each turn shown when <paramref name="emit"/> is given.
    /// </summary>
    private static void Rebalance(Work w, Action<StructureAction, int[]>? emit)
    {
        for (int guard = 0; guard < MostItems * 4; guard++)
        {
            var parents = Parents(w);
            int Depth(int id) { int d = 0; while (parents.TryGetValue(id, out id) && d <= MostItems) d++; return d; }
            int worst = -1, deepest = -1;
            foreach (var item in w.Items)
                if (Math.Abs(Lean(w, item.Id)) > 1 && Depth(item.Id) > deepest) { worst = item.Id; deepest = Depth(item.Id); }
            if (worst < 0) return;
            int lean = Lean(w, worst);
            var (l, r) = Kids(w, worst);
            string x = ValueOf(w, worst), side = lean > 0 ? "right" : "left", other = lean > 0 ? "left" : "right";
            int child = lean > 0 ? r : l;
            int childLean = Lean(w, child);
            if (lean > 0 ? childLean < 0 : childLean > 0)
            {
                string c = ValueOf(w, child);
                w.Detail = $"the {side} side of {x} is {Math.Abs(lean)} levels taller, and {c} leans {other}: first turn {side} at {c}";
                int up = Turn(w, child, left: lean < 0);
                emit?.Invoke(StructureAction.Rotate, new[] { child, up });
                w.Detail = $"now turn {other} at {x}";
            }
            else w.Detail = $"the {side} side of {x} is {Math.Abs(lean)} levels taller: turn {other} at {x}";
            int top = Turn(w, worst, left: lean > 0);
            emit?.Invoke(StructureAction.Rotate, new[] { worst, top });
        }
    }

    private static void TreeStep(Structure s, Work w, StructureStep step, Action<StructureAction, int[]> emit, Action<string> problem, Func<string, string?> fits)
    {
        void Emit(StructureAction a, params int[] ids) => emit(a, ids);

        // The walk down from the root, each comparison shown: the node found, or -1 with where the walk left the tree.
        int Walk(string v, out int parent, out bool left)
        {
            int cur = w.Head;
            parent = -1;
            left = false;
            for (int guard = 0; cur >= 0 && guard <= MostItems * 2; guard++)
            {
                string here = ValueOf(w, cur);
                int order = Order(v, here);
                w.Comparisons++;
                w.Lit.Clear();
                if (order == 0)
                {
                    w.Lit.Add(cur);
                    w.Detail = $"found {Shown(v)}";
                    Emit(StructureAction.Show, cur);
                    return cur;
                }
                w.Detail = $"{Shown(v)} {Than(v, here, order < 0)} {Shown(here)}: go {(order < 0 ? "left" : "right")}";
                Emit(StructureAction.Compare, cur);
                parent = cur;
                left = order < 0;
                cur = left ? Kids(w, cur).Left : Kids(w, cur).Right;
            }
            return -1;
        }

        if (step.Add is { } added)
        {
            if (w.Items.Any(x => x.Value == added)) { problem($"\"{added}\" is in the tree already."); return; }
            if (fits(added) is null) return;
            Walk(added, out int parent, out bool left);
            var item = new StructureItem(w.NextId++, added);
            w.Items.Add(item);
            w.Links[item.Id] = (-1, -1);
            if (parent < 0) w.Head = item.Id;
            else w.Links[parent] = left ? (item.Id, Kids(w, parent).Right) : (Kids(w, parent).Left, item.Id);
            Reorder(w);
            w.Lit.Clear();
            w.Detail = parent < 0 ? $"{Shown(added)} is the root" : $"{Shown(added)} goes in as the {(left ? "left" : "right")} child of {Shown(ValueOf(w, parent))}";
            Emit(StructureAction.Insert, item.Id);
            if (s.Balance) Rebalance(w, emit);
            int depth = Height(w, w.Head);
            if (depth > DeepestTree) problem($"the tree gets {depth} levels deep, too deep to draw: add the items in another order, or set \"balance\": true.");
        }
        else if (step.Find is { } wanted)
        {
            if (Walk(wanted, out _, out _) < 0)
            {
                w.Lit.Clear();
                w.Detail = $"{Shown(wanted)} is not in the tree";
                Emit(StructureAction.Show);
            }
        }
        else if (step.Remove is { } removed)
        {
            if (!w.Items.Any(x => x.Value == removed)) { problem($"\"{removed}\" is not in the tree, so it cannot be taken out."); return; }
            int node = Walk(removed, out _, out _);
            int target = node;
            var (l, r) = Kids(w, node);
            if (l >= 0 && r >= 0)
            {
                // Two children: the smallest value on its right takes its place, and that node goes instead.
                int cur = r;
                w.Lit.Clear();
                w.Lit.Add(cur);
                w.Detail = $"{Shown(removed)} has two children: find the smallest value on its right";
                Emit(StructureAction.Show, cur);
                for (int guard = 0; Kids(w, cur).Left >= 0 && guard <= MostItems; guard++)
                {
                    cur = Kids(w, cur).Left;
                    w.Lit.Clear();
                    w.Lit.Add(cur);
                    Emit(StructureAction.Show, cur);
                }
                string next = ValueOf(w, cur);
                int at = w.Items.FindIndex(x => x.Id == node);
                w.Items[at] = w.Items[at] with { Value = next };
                w.Lit.Clear();
                w.Detail = $"{Shown(next)} takes the place of {Shown(removed)}";
                Emit(StructureAction.Set, node);
                target = cur;
            }
            var (tl, tr) = Kids(w, target);
            int child = tl >= 0 ? tl : tr;
            Replace(w, Parents(w), target, child);
            w.Links.Remove(target);
            w.Items.RemoveAll(x => x.Id == target);
            w.Done.Remove(target);
            Reorder(w);
            w.Lit.Clear();
            string up = child >= 0 ? ValueOf(w, child) : "";
            w.Detail = target != node
                ? (child >= 0 ? $"its old node goes, and {Shown(up)} moves up" : "its old node goes")
                : child >= 0 ? $"{Shown(removed)} goes, and {Shown(up)} moves up into its place" : $"{Shown(removed)} has no children: it simply goes";
            Emit(StructureAction.Delete, target);
            if (s.Balance) Rebalance(w, emit);
        }
        else
        {
            bool left = step.RotateLeft is not null;
            string v = step.RotateLeft ?? step.RotateRight!;
            int x = w.Items.FindIndex(i => i.Value == v) is var k and >= 0 ? w.Items[k].Id : -1;
            if (x < 0) { problem($"\"{v}\" is not in the tree, so it cannot turn there."); return; }
            int y = left ? Kids(w, x).Right : Kids(w, x).Left;
            if (y < 0) { problem($"the tree cannot turn {(left ? "left" : "right")} at \"{v}\": it has no {(left ? "right" : "left")} child."); return; }
            w.Detail = $"turn {(left ? "left" : "right")} at {Shown(v)}: {Shown(ValueOf(w, y))} moves up";
            Turn(w, x, left);
            Emit(StructureAction.Rotate, x, y);
        }
    }

    // ------------------------------------------------------------------ hash tables

    private static void HashStep(Structure s, Work w, StructureStep step, Action<StructureAction, int[]> emit, Action<string> problem, Func<string, string?> fits)
    {
        void Emit(StructureAction a, params int[] ids) => emit(a, ids);
        int n = BucketsOf(s);
        bool chain = s.Probe == ProbeKind.Chain;
        string key = step.Add ?? step.Find ?? step.Remove!;
        StructureItem? In(int slot) => w.Items.FirstOrDefault(x => w.Bucket.GetValueOrDefault(x.Id, -1) == slot);
        if (step.Add is not null)
        {
            if (w.Items.Any(x => x.Value == key && !w.Gone.Contains(x.Id))) { problem($"\"{key}\" is in the table already."); return; }
            if (fits(key) is null) return;
        }
        else if (step.Remove is not null && !w.Items.Any(x => x.Value == key && !w.Gone.Contains(x.Id)))
        {
            problem($"\"{key}\" is not in the table, so it cannot be taken out.");
            return;
        }

        // The hash worked out, and its bucket lit.
        int home = HashOf(key, n, out string working);
        w.Slot = home;
        w.Detail = working;
        Emit(StructureAction.Hash);

        // Looking: along the bucket's chain, or from place to place until an empty one.
        StructureItem? found = null;
        int free = -1, tomb = -1;
        if (chain)
        {
            foreach (var item in w.Items.Where(x => w.Bucket.GetValueOrDefault(x.Id, -1) == home).ToList())
            {
                w.Comparisons++;
                w.Lit.Clear();
                if (item.Value == key) { found = item; break; }
                w.Detail = $"{working}. {Shown(item.Value)} is not {Shown(key)}";
                Emit(StructureAction.Compare, item.Id);
            }
        }
        else
        {
            int slot = home;
            for (int tries = 0; tries < n; tries++, slot = (slot + 1) % n)
            {
                w.Slot = slot;
                var item = In(slot);
                if (item is null) { free = slot; break; }
                w.Lit.Clear();
                if (w.Gone.Contains(item.Id))
                {
                    if (tomb < 0) tomb = slot;
                    w.Detail = $"place {slot} held a key that was taken out: look on";
                    Emit(StructureAction.Show);
                    continue;
                }
                w.Comparisons++;
                if (item.Value == key) { found = item; break; }
                w.Detail = $"place {slot} holds {Shown(item.Value)}, not {Shown(key)}: try place {(slot + 1) % n}";
                Emit(StructureAction.Compare, item.Id);
            }
        }

        if (step.Add is not null)
        {
            int place = chain ? home : tomb >= 0 ? tomb : free;
            if (place < 0) { problem($"the table is full: \"{key}\" has no place."); return; }
            if (!chain && In(place) is { } old)
            {
                w.Items.Remove(old);
                w.Bucket.Remove(old.Id);
                w.Gone.Remove(old.Id);
            }
            var item = new StructureItem(w.NextId++, key);
            w.Items.Add(item);
            w.Bucket[item.Id] = place;
            w.Slot = place;
            w.Lit.Clear();
            bool crowded = w.Items.Count(x => w.Bucket[x.Id] == home) > 1;
            w.Detail = chain
                ? crowded ? $"bucket {home} holds a key already: {Shown(key)} joins its chain" : $"{Shown(key)} goes in bucket {home}"
                : $"{Shown(key)} goes in place {place}";
            Emit(StructureAction.Insert, item.Id);
            return;
        }
        if (found is null)
        {
            w.Lit.Clear();
            w.Detail = chain ? $"{Shown(key)} is not in bucket {home}, so it is not in the table"
                : $"place {free} is empty, so {Shown(key)} is not in the table";
            Emit(StructureAction.Show);
            return;
        }
        w.Lit.Clear();
        w.Lit.Add(found.Id);
        w.Slot = w.Bucket[found.Id];
        w.Detail = $"found {Shown(key)} in {(chain ? "bucket" : "place")} {w.Bucket[found.Id]}";
        Emit(StructureAction.Show, found.Id);
        if (step.Remove is not null)
        {
            w.Lit.Clear();
            if (chain)
            {
                w.Items.Remove(found);
                w.Bucket.Remove(found.Id);
                w.Detail = $"{Shown(key)} is taken out of bucket {home}";
            }
            else
            {
                w.Gone.Add(found.Id);
                w.Detail = $"{Shown(key)} is taken out, and its place is marked so that searches look on past it";
            }
            Emit(StructureAction.Delete, found.Id);
        }
    }
}
