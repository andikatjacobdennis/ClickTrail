using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ClickTrail.Core.Video;

/// <summary>The data structures a structure scene shows.</summary>
public enum StructureKind { Array, Stack, Queue, List, Hash, Heap, Tree }

/// <summary>How a hash table settles a collision: a chain of keys in the bucket, or the next free place.</summary>
public enum ProbeKind { Chain, Linear }

/// <summary>Which value a heap keeps at its top.</summary>
public enum HeapOrder { Min, Max }

/// <summary>The sorts an array can run by itself, step by step.</summary>
public enum SortKind { Bubble, Selection, Insertion, Quick }

/// <summary>A value written as text or as a number (5 and "5" are both "5"; a number keeps the digits it was written with).</summary>
public sealed class TextConverter : JsonConverter<string>
{
    public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.TokenType switch
    {
        JsonTokenType.Null => null,
        JsonTokenType.String => reader.GetString(),
        JsonTokenType.Number => Encoding.UTF8.GetString(reader.HasValueSequence ? reader.ValueSequence.ToArray() : reader.ValueSpan.ToArray()),
        JsonTokenType.True => "true",
        JsonTokenType.False => "false",
        _ => throw new JsonException("A value is text or a number."),
    };

    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options) => writer.WriteStringValue(value);
}

/// <summary>A list of values written as text or numbers ([5, 2, "x"]).</summary>
public sealed class TextListConverter : JsonConverter<List<string>>
{
    private static readonly TextConverter One = new();

    public override List<string>? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null) return null;
        if (reader.TokenType != JsonTokenType.StartArray) throw new JsonException("Items are a list: [5, 2, 9].");
        var list = new List<string>();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
            list.Add(One.Read(ref reader, typeof(string), options) ?? "");
        return list;
    }

    public override void Write(Utf8JsonWriter writer, List<string> value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        foreach (var v in value) writer.WriteStringValue(v);
        writer.WriteEndArray();
    }
}

/// <summary>A value put at a place: an array cell set, or an item inserted.</summary>
public sealed class StructureValue
{
    public int Index { get; set; }
    [JsonConverter(typeof(TextConverter))]
    public string Value { get; set; } = "";
}

/// <summary>One step of a structure scene: what changes, and what is marked, as a sentence is said.</summary>
public sealed class StructureStep
{
    /// <summary>When: seconds, or a word of the narration. Without it, step N comes with sentence N + 1.</summary>
    public Moment? At { get; set; }
    /// <summary>Cells compared with each other, or one cell with the value looked for (lit; the count of comparisons goes up).</summary>
    public List<int>? Compare { get; set; }
    /// <summary>Two cells whose values change places, each arcing across.</summary>
    public List<int>? Swap { get; set; }
    /// <summary>Named arrows over cells (i, j, low, high); a name set to null takes its arrow away.</summary>
    public Dictionary<string, int?>? Pointers { get; set; }
    /// <summary>Cells in their final place (drawn as done).</summary>
    public List<int>? Done { get; set; }
    /// <summary>Cells lit until the next step (the one found, the one looked at).</summary>
    public List<int>? Mark { get; set; }
    /// <summary>An array cell given a new value.</summary>
    public StructureValue? Set { get; set; }
    /// <summary>A stack: the value pushed on top. A queue: <see cref="Enqueue"/>.</summary>
    [JsonConverter(typeof(TextConverter))]
    public string? Push { get; set; }
    public bool Pop { get; set; }
    [JsonConverter(typeof(TextConverter))]
    public string? Enqueue { get; set; }
    public bool Dequeue { get; set; }
    /// <summary>An array or linked list: a value put in at an index, the rest moving along.</summary>
    public StructureValue? Insert { get; set; }
    /// <summary>An array or linked list: the item at this index taken out.</summary>
    public int? Delete { get; set; }
    /// <summary>A linked list turned round in place, one arrow at a time.</summary>
    public bool Reverse { get; set; }
    /// <summary>A search tree or hash table: a value added (a tree walks down to its place; a table hashes it to its bucket).</summary>
    [JsonConverter(typeof(TextConverter))]
    public string? Add { get; set; }
    /// <summary>A search tree or hash table: a value looked for, each comparison shown.</summary>
    [JsonConverter(typeof(TextConverter))]
    public string? Find { get; set; }
    /// <summary>A search tree or hash table: a value taken out.</summary>
    [JsonConverter(typeof(TextConverter))]
    public string? Remove { get; set; }
    /// <summary>A heap: its items put in heap order, sifting down from the last parent to the top.</summary>
    public bool Build { get; set; }
    /// <summary>A search tree: turned left at the node with this value (its right child moves up).</summary>
    [JsonConverter(typeof(TextConverter))]
    public string? RotateLeft { get; set; }
    /// <summary>A search tree: turned right at the node with this value (its left child moves up).</summary>
    [JsonConverter(typeof(TextConverter))]
    public string? RotateRight { get; set; }
    /// <summary>Words under the structure while this step shows.</summary>
    public string? Note { get; set; }
}

/// <summary>A structure scene's structure: what kind, what it starts with, and its steps (or a sort that runs itself).</summary>
public sealed class Structure
{
    public StructureKind Type { get; set; } = StructureKind.Array;
    /// <summary>What it holds at the start: an array's cells, a stack from the bottom, a queue from the front, a list from its head.</summary>
    [JsonConverter(typeof(TextListConverter))]
    public List<string> Items { get; set; } = new();
    /// <summary>The variable's name, written beside it ("numbers").</summary>
    public string? Name { get; set; }
    /// <summary>An array: each cell's index under it (on unless false).</summary>
    public bool Indexes { get; set; } = true;
    /// <summary>An array of numbers: each value drawn as a bar too, so that order shows at a glance.</summary>
    public bool Bars { get; set; }
    /// <summary>An array: sorted by itself, every comparison and swap shown, in place of steps.</summary>
    public SortKind? Sort { get; set; }
    /// <summary>When the sort starts (else with the second sentence).</summary>
    public Moment? SortAt { get; set; }
    /// <summary>Seconds for each comparison of a sort (a swap takes a little longer).</summary>
    public double? Speed { get; set; }
    /// <summary>A hash table: how many buckets (7 when left out).</summary>
    public int? Buckets { get; set; }
    /// <summary>A hash table: chains in each bucket, or linear probing (the next free place).</summary>
    public ProbeKind Probe { get; set; }
    /// <summary>A heap: the smallest value at the top (min) or the largest (max).</summary>
    public HeapOrder Order { get; set; }
    /// <summary>A search tree: kept balanced (an AVL tree), each turn that balances it shown.</summary>
    public bool Balance { get; set; }
    public List<StructureStep> Steps { get; set; } = new();
}

/// <summary>What a step does, as drawn.</summary>
public enum StructureAction { Show, Compare, Swap, Set, Insert, Delete, Push, Pop, Enqueue, Dequeue, Flip, Settle, Link, Hash, Rotate }

/// <summary>An item and the identity it keeps as it moves, so that it can be followed from one place to another.</summary>
public sealed record StructureItem(int Id, string Value);

/// <summary>
/// A structure at one moment: its items in the order they are drawn (an array's cells, a stack from the bottom, a queue
/// from the front, a list's nodes left to right), named arrows (by place; -1 is null), items done and lit, a list's
/// arrows (item id to item id; -1 is null) and its head, and the counts so far.
/// </summary>
public sealed record StructureState(
    IReadOnlyList<StructureItem> Items,
    IReadOnlyDictionary<string, int> Pointers,
    IReadOnlySet<int> Done,
    IReadOnlySet<int> Lit,
    IReadOnlyDictionary<int, int> Next,
    int Head,
    int Comparisons,
    int Swaps,
    string? Note)
{
    private static readonly IReadOnlyDictionary<int, (int Left, int Right)> NoLinks = new Dictionary<int, (int, int)>();
    private static readonly IReadOnlyDictionary<int, int> NoBuckets = new Dictionary<int, int>();
    private static readonly IReadOnlySet<int> NoneGone = new HashSet<int>();

    /// <summary>A search tree's children (item id to left and right; -1 is none); the root is <see cref="Head"/>.</summary>
    public IReadOnlyDictionary<int, (int Left, int Right)> Links { get; init; } = NoLinks;
    /// <summary>A hash table: each key's bucket (item id to bucket).</summary>
    public IReadOnlyDictionary<int, int> Buckets { get; init; } = NoBuckets;
    /// <summary>A hash table with probing: keys taken out, whose places are marked so that searches go on past them.</summary>
    public IReadOnlySet<int> Gone { get; init; } = NoneGone;
    /// <summary>The working shown above the structure: a hash worked out, or why a walk goes left or right.</summary>
    public string? Detail { get; init; }
    /// <summary>A hash table: the bucket being looked at (-1 for none).</summary>
    public int Slot { get; init; } = -1;

    public int PlaceOf(int id)
    {
        for (int i = 0; i < Items.Count; i++) if (Items[i].Id == id) return i;
        return -1;
    }
}

/// <summary>One change, from the state before to the state after, with the items it moves.</summary>
public sealed record StructureMove(StructureAction Action, StructureState Before, StructureState After, IReadOnlyList<int> Ids, double Start, double Seconds)
{
    public double End => Start + Seconds;
}

/// <summary>A structure scene worked out: its start and every move with its time.</summary>
public sealed record StructurePlan(Structure Structure, StructureState First, IReadOnlyList<StructureMove> Moves)
{
    /// <summary>The move under way (or last made) at <paramref name="local"/>, and how far it has gone (0 to 1); null before the first.</summary>
    public (StructureMove Move, double Progress)? At(double local)
    {
        StructureMove? current = null;
        foreach (var m in Moves)
        {
            if (m.Start > local) break;
            current = m;
        }
        return current is null ? null : (current, Math.Clamp((local - current.Start) / Math.Max(0.01, current.Seconds), 0, 1));
    }

    /// <summary>When the last move ends.</summary>
    public double Last => Moves.Count == 0 ? 0 : Moves[^1].End;

    /// <summary>Whether this structure counts its comparisons (a sort, or steps that compare) and its swaps (when it swaps).</summary>
    public bool Counts => Moves.Any(m => m.Action == StructureAction.Compare);
    public bool CountsSwaps => Moves.Any(m => m.Action == StructureAction.Swap);
}

/// <summary>Checking structure scenes and working out their moves.</summary>
public static partial class Structures
{
    /// <summary>The most items a structure shows: past that, cells get too small to read on a phone.</summary>
    public const int MostItems = 16;
    /// <summary>The longest value a cell holds.</summary>
    public const int LongestValue = 12;

    public const double CompareSeconds = 0.6, SwapSeconds = 0.8, ChangeSeconds = 0.9, FlipSeconds = 0.7, SettleSeconds = 0.9, ShowSeconds = 0.5,
        HashSeconds = 1.4, RotateSeconds = 1.0;

    /// <summary>What is wrong with a structure, for <paramref name="at"/> ("Scene 3").</summary>
    public static IEnumerable<string> Problems(Structure s, string at)
    {
        var problems = new List<string>();
        if (s.Items.Count > MostItems) problems.Add($"{at}: a structure shows up to {MostItems} items: past that the cells are too small to read.");
        if (s.Type == StructureKind.Array && s.Items.Count == 0) problems.Add($"{at}: an array needs \"items\": its cells at the start.");
        foreach (var v in s.Items.Where(v => v.Length > LongestValue).Take(1))
            problems.Add($"{at}: \"{v}\" is too long for a cell (up to {LongestValue} characters).");
        if (s.Sort is not null)
        {
            if (s.Type != StructureKind.Array) problems.Add($"{at}: \"sort\" is for arrays.");
            if (s.Steps.Count > 0) problems.Add($"{at}: an array that sorts by itself takes no \"steps\".");
            if (s.Items.Count < 2) problems.Add($"{at}: a sort needs at least two items.");
        }
        if (s.Speed is { } speed && !(speed >= 0.2 && speed <= 3)) problems.Add($"{at}: \"speed\" is 0.2 to 3 seconds for each comparison.");
        if (s.Bars && s.Items.Any(v => !Number(v, out _))) problems.Add($"{at}: \"bars\" needs every item to be a number.");
        if (s.Bars && s.Type != StructureKind.Array) problems.Add($"{at}: \"bars\" is for arrays.");
        ShapeProblems(s, at, problems);
        if (problems.Count == 0) Expand(s, problems, at);
        return problems;
    }

    /// <summary>Works out a structure's moves and when each comes: step N with sentence N + 1 (or at its own moment).</summary>
    public static StructurePlan Plan(Structure s, IReadOnlyList<TimedWord> words, IReadOnlyList<double> sentences)
    {
        var (first, steps) = Expand(s, null, "");
        var moves = new List<StructureMove>();
        double previous = 0;
        if (s.Sort is not null)
        {
            double each = Math.Clamp(s.Speed ?? CompareSeconds, 0.2, 3);
            double t = LessonSchedule.Time(s.SortAt, words) ?? (sentences.Count > 1 ? sentences[1] : 1.0);
            foreach (var step in steps)
                foreach (var (action, before, after, ids) in step.Moves)
                {
                    double seconds = action switch { StructureAction.Swap => each * 1.3, StructureAction.Show => each * 0.6, _ => each };
                    moves.Add(new StructureMove(action, before, after, ids, t, seconds));
                    t += seconds;
                }
            return new StructurePlan(s, first, moves);
        }
        for (int k = 0; k < steps.Count; k++)
        {
            double at = LessonSchedule.Time(s.Steps[k].At, words) ?? (k + 1 < sentences.Count ? sentences[k + 1] : k == 0 ? 1.0 : previous + 1.2);
            at = Math.Max(at, previous);
            foreach (var (action, before, after, ids) in steps[k].Moves)
            {
                double seconds = s.Type is StructureKind.Hash or StructureKind.Heap or StructureKind.Tree ? Worked(action, s.Speed) : Seconds(action);
                moves.Add(new StructureMove(action, before, after, ids, at, seconds));
                at += seconds;
            }
            previous = at;
        }
        return new StructurePlan(s, first, moves);
    }

    private static double Seconds(StructureAction a) => a switch
    {
        StructureAction.Compare => CompareSeconds,
        StructureAction.Swap => SwapSeconds,
        StructureAction.Flip or StructureAction.Link => FlipSeconds,
        StructureAction.Settle => SettleSeconds,
        StructureAction.Hash => HashSeconds,
        StructureAction.Rotate => RotateSeconds,
        StructureAction.Show or StructureAction.Set => ShowSeconds,
        _ => ChangeSeconds,
    };

    /// <summary>A value read as a number, when it is one.</summary>
    public static bool Number(string v, out double n) => double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out n) && double.IsFinite(n);

    /// <summary>Which of two values comes first: as numbers when both are, else as text.</summary>
    public static int Order(string a, string b) =>
        Number(a, out var x) && Number(b, out var y) ? x.CompareTo(y) : string.CompareOrdinal(a, b);

    // ------------------------------------------------------------------ working out the moves

    private sealed class Work
    {
        public List<StructureItem> Items = new();
        public Dictionary<string, int> Pointers = new(StringComparer.Ordinal);
        public HashSet<int> Done = new(), Lit = new();
        public Dictionary<int, int> Next = new();
        public int Head = -1, Comparisons, Swaps, NextId;
        public string? Note;

        public Dictionary<int, (int Left, int Right)> Links = new();
        public Dictionary<int, int> Bucket = new();
        public HashSet<int> Gone = new();
        public string? Detail;
        public int Slot = -1;

        public StructureState Snap() => new(Items.ToList(), new Dictionary<string, int>(Pointers), new HashSet<int>(Done), new HashSet<int>(Lit),
            new Dictionary<int, int>(Next), Head, Comparisons, Swaps, Note)
        {
            Links = new Dictionary<int, (int, int)>(Links), Buckets = new Dictionary<int, int>(Bucket), Gone = new HashSet<int>(Gone), Detail = Detail, Slot = Slot,
        };

        /// <summary>A list's nodes from its head, following the arrows.</summary>
        public List<int> Chain()
        {
            var chain = new List<int>();
            var seen = new HashSet<int>();
            for (int id = Head; id >= 0 && seen.Add(id); id = Next.GetValueOrDefault(id, -1)) chain.Add(id);
            return chain;
        }
    }

    private sealed record Expanded(List<(StructureAction Action, StructureState Before, StructureState After, IReadOnlyList<int> Ids)> Moves);

    /// <summary>Runs a structure's steps (or its sort) from its items, noting what cannot be done.</summary>
    private static (StructureState First, List<Expanded> Steps) Expand(Structure s, List<string>? problems, string at)
    {
        var w = new Work();
        foreach (var v in s.Items) w.Items.Add(new StructureItem(w.NextId++, v));
        if (s.Type == StructureKind.List)
        {
            for (int i = 0; i < w.Items.Count; i++) w.Next[w.Items[i].Id] = i + 1 < w.Items.Count ? w.Items[i + 1].Id : -1;
            w.Head = w.Items.Count > 0 ? w.Items[0].Id : -1;
        }
        Start(s, w);
        var first = w.Snap();
        var steps = new List<Expanded>();
        var source = s.Sort is { } sort && s.Type == StructureKind.Array && s.Items.Count >= 2 ? Sorted(s.Items, sort) : s.Steps;
        for (int k = 0; k < source.Count; k++)
        {
            var moves = new List<(StructureAction, StructureState, StructureState, IReadOnlyList<int>)>();
            Step(s, w, source[k], k + 1, moves, problems, at);
            steps.Add(new Expanded(moves));
        }
        return (first, steps);
    }

    private static void Step(Structure s, Work w, StructureStep step, int number, List<(StructureAction, StructureState, StructureState, IReadOnlyList<int>)> moves,
        List<string>? problems, string at)
    {
        string where = $"{at}: step {number}";
        void Problem(string text) => problems?.Add($"{where}: {text}");
        bool In(int i) => i >= 0 && i < w.Items.Count;
        int count = w.Items.Count;
        var before = w.Snap();
        w.Lit.Clear();
        w.Note = step.Note;
        w.Detail = null;
        w.Slot = -1;

        // Hash tables, heaps and search trees have changes of their own.
        bool shaped = step.Add is not null || step.Find is not null || step.Remove is not null || step.Build || step.RotateLeft is not null || step.RotateRight is not null;
        if (s.Type is StructureKind.Hash or StructureKind.Tree || (s.Type == StructureKind.Heap && (shaped || step.Push is not null || step.Pop)))
        {
            ShapeStep(s, w, step, before, moves, Problem);
            return;
        }
        if (step.Add is not null || step.Find is not null || step.Remove is not null) Problem("\"add\", \"find\" and \"remove\" are for search trees and hash tables.");
        if (step.Build) Problem("\"build\" is for heaps.");
        if (step.RotateLeft is not null || step.RotateRight is not null) Problem("\"rotateLeft\" and \"rotateRight\" are for search trees.");

        // What it changes: one change at most.
        int changes = new[] { step.Swap is not null, step.Set is not null, step.Push is not null, step.Pop, step.Enqueue is not null, step.Dequeue,
            step.Insert is not null, step.Delete is not null, step.Reverse }.Count(x => x);
        if (changes > 1) Problem("one change at a time: a swap, set, push, pop, enqueue, dequeue, insert, delete or reverse.");
        if (changes == 0 && step.Compare is null && step.Pointers is null && step.Done is null && step.Mark is null && step.Note is null)
            Problem("it does nothing: give it compare, swap, pointers, done, mark, a change or a note.");

        // Places are checked against the structure as it is when the step comes.
        void Places(List<int>? list, string name, int least = 0)
        {
            if (list is null) return;
            if (list.Count < least) Problem($"\"{name}\" needs {least} places.");
            foreach (var i in list.Where(i => !In(i)).Take(1)) Problem($"\"{name}\" names place {i}, but there are places 0 to {count - 1}.");
        }
        Places(step.Compare, "compare", 1);
        Places(step.Done, "done");
        Places(step.Mark, "mark");
        if (step.Swap is { } sw && sw.Count != 2) Problem("\"swap\" names two places.");
        else Places(step.Swap, "swap");
        if (step.Pointers is { } pointers)
            foreach (var (name, place) in pointers)
                if (place is { } p && (p < -1 || p > count)) Problem($"the pointer \"{name}\" is at {p}, but the places are 0 to {count - 1} (or {count}, just past the end, or null).");
        bool kind(StructureKind k, string what) { if (s.Type == k) return true; Problem($"\"{what}\" is for {k.ToString().ToLowerInvariant()}s."); return false; }

        // Marks first: they show with the change.
        foreach (var i in (step.Mark ?? new()).Where(In)) w.Lit.Add(w.Items[i].Id);
        var compared = (step.Compare ?? new()).Where(In).Select(i => w.Items[i].Id).ToList();
        if (compared.Count >= 1) w.Comparisons++;
        if (step.Pointers is { } ps)
            foreach (var (name, place) in ps)
                if (place is null) w.Pointers.Remove(name);
                else if (place >= -1 && place <= count) w.Pointers[name] = place.Value;

        var action = compared.Count >= 1 ? StructureAction.Compare : StructureAction.Show;
        IReadOnlyList<int> ids = compared;
        if (step.Swap is { Count: 2 } pair && In(pair[0]) && In(pair[1]))
        {
            if (s.Type is StructureKind.Stack or StructureKind.Queue) Problem("a stack or queue does not swap.");
            (w.Items[pair[0]], w.Items[pair[1]]) = (w.Items[pair[1]], w.Items[pair[0]]);
            if (s.Type == StructureKind.List) Relink(w);
            w.Swaps++;
            action = StructureAction.Swap;
            ids = new[] { w.Items[pair[0]].Id, w.Items[pair[1]].Id };
        }
        else if (step.Set is { } set)
        {
            if (!In(set.Index)) Problem($"\"set\" names place {set.Index}, but there are places 0 to {count - 1}.");
            else if (set.Value.Length > LongestValue) Problem($"\"{set.Value}\" is too long for a cell.");
            else
            {
                var old = w.Items[set.Index];
                w.Items[set.Index] = old with { Value = set.Value };
                action = StructureAction.Set;
                ids = new[] { old.Id };
            }
        }
        else if (step.Push is { } pushed && kind(StructureKind.Stack, "push"))
            ids = Add(w, false, w.Items.Count, pushed, StructureAction.Push, ref action, Problem);
        else if (step.Pop && kind(StructureKind.Stack, "pop"))
        {
            if (count == 0) Problem("\"pop\" on an empty stack.");
            else ids = Remove(w, false, count - 1, StructureAction.Pop, ref action);
        }
        else if (step.Enqueue is { } queued && kind(StructureKind.Queue, "enqueue"))
            ids = Add(w, false, w.Items.Count, queued, StructureAction.Enqueue, ref action, Problem);
        else if (step.Dequeue && kind(StructureKind.Queue, "dequeue"))
        {
            if (count == 0) Problem("\"dequeue\" on an empty queue.");
            else ids = Remove(w, false, 0, StructureAction.Dequeue, ref action);
        }
        else if (step.Insert is { } insert)
        {
            if (s.Type is not (StructureKind.Array or StructureKind.List)) Problem("\"insert\" is for arrays and lists: a stack pushes, a queue enqueues.");
            else if (insert.Index < 0 || insert.Index > count) Problem($"\"insert\" at {insert.Index}, but an item goes in at 0 to {count}.");
            else if (s.Type == StructureKind.List)
            {
                // One arrow at a time: the new node comes in pointing at the node that will follow it (the one before
                // still points past it), then the arrow before it turns to it.
                if (w.Items.Count >= MostItems) { Problem($"more than {MostItems} items."); return; }
                if (insert.Value.Length > LongestValue) { Problem($"\"{insert.Value}\" is too long for a cell."); return; }
                int following = insert.Index < w.Items.Count ? w.Items[insert.Index].Id : -1;
                var item = new StructureItem(w.NextId++, insert.Value);
                w.Items.Insert(insert.Index, item);
                w.Next[item.Id] = following;
                var comes = w.Snap();
                moves.Add((StructureAction.Insert, before, comes, new[] { item.Id }));
                if (insert.Index == 0) w.Head = item.Id;
                else w.Next[w.Items[insert.Index - 1].Id] = item.Id;
                Mark(w, step);
                moves.Add((StructureAction.Link, comes, w.Snap(), new[] { item.Id }));
                return;
            }
            else ids = Add(w, false, insert.Index, insert.Value, StructureAction.Insert, ref action, Problem);
        }
        else if (step.Delete is { } delete)
        {
            if (s.Type is not (StructureKind.Array or StructureKind.List)) Problem("\"delete\" is for arrays and lists: a stack pops, a queue dequeues.");
            else if (!In(delete)) Problem($"\"delete\" names place {delete}, but there are places 0 to {count - 1}.");
            else if (s.Type == StructureKind.List)
            {
                // One arrow at a time: the arrow before the node turns past it, then the node goes and the rest close up.
                var node = w.Items[delete];
                int following = w.Next.GetValueOrDefault(node.Id, -1);
                if (delete == 0) w.Head = following;
                else w.Next[w.Items[delete - 1].Id] = following;
                var skipped = w.Snap();
                moves.Add((StructureAction.Link, before, skipped, new[] { node.Id }));
                w.Items.RemoveAt(delete);
                w.Next.Remove(node.Id);
                w.Done.Remove(node.Id);
                Mark(w, step);
                moves.Add((StructureAction.Delete, skipped, w.Snap(), new[] { node.Id }));
                return;
            }
            else ids = Remove(w, false, delete, StructureAction.Delete, ref action);
        }
        else if (step.Reverse && kind(StructureKind.List, "reverse"))
        {
            // One arrow at a time: prev and curr walk along, each node's arrow turned to point back; then the nodes settle
            // into their new order, the head at the left again.
            var chain = w.Chain();
            for (int t = 0; t < chain.Count; t++)
            {
                var flipBefore = moves.Count == 0 ? before : w.Snap();
                w.Pointers["curr"] = w.PlaceOf(chain[t]);
                w.Pointers["prev"] = t == 0 ? -1 : w.PlaceOf(chain[t - 1]);
                w.Next[chain[t]] = t == 0 ? -1 : chain[t - 1];
                moves.Add((StructureAction.Flip, flipBefore, w.Snap(), new[] { chain[t] }));
            }
            var settleBefore = w.Snap();
            w.Head = chain.Count > 0 ? chain[^1] : -1;
            w.Pointers.Remove("curr");
            w.Pointers.Remove("prev");
            w.Items = Enumerable.Reverse(chain).Select(id => w.Items.First(x => x.Id == id)).ToList();
            moves.Add((StructureAction.Settle, settleBefore, w.Snap(), chain));
            Mark(w, step);
            return;
        }
        Mark(w, step);
        moves.Add((action, before, w.Snap(), ids));
    }

    private static void Mark(Work w, StructureStep step)
    {
        foreach (var i in step.Done ?? new()) if (i >= 0 && i < w.Items.Count) w.Done.Add(w.Items[i].Id);
    }

    private static int PlaceOf(this Work w, int id) => w.Items.FindIndex(x => x.Id == id);

    private static IReadOnlyList<int> Add(Work w, bool list, int place, string value, StructureAction kind, ref StructureAction action, Action<string> problem)
    {
        if (w.Items.Count >= MostItems) { problem($"more than {MostItems} items."); return Array.Empty<int>(); }
        if (value.Length > LongestValue) { problem($"\"{value}\" is too long for a cell."); return Array.Empty<int>(); }
        var item = new StructureItem(w.NextId++, value);
        w.Items.Insert(place, item);
        if (list) Relink(w);
        action = kind;
        return new[] { item.Id };
    }

    private static IReadOnlyList<int> Remove(Work w, bool list, int place, StructureAction kind, ref StructureAction action)
    {
        var item = w.Items[place];
        w.Items.RemoveAt(place);
        w.Done.Remove(item.Id);
        if (list) { w.Next.Remove(item.Id); Relink(w); }
        action = kind;
        return new[] { item.Id };
    }

    /// <summary>A list's arrows following its drawn order again, after an item came in or went.</summary>
    private static void Relink(Work w)
    {
        w.Next.Clear();
        for (int i = 0; i < w.Items.Count; i++) w.Next[w.Items[i].Id] = i + 1 < w.Items.Count ? w.Items[i + 1].Id : -1;
        w.Head = w.Items.Count > 0 ? w.Items[0].Id : -1;
    }

    // ------------------------------------------------------------------ sorts

    /// <summary>The steps of a sort: every comparison, every swap, and each item marked done once it is in its place.</summary>
    public static List<StructureStep> Sorted(IReadOnlyList<string> items, SortKind sort)
    {
        var a = items.ToList();
        var steps = new List<StructureStep>();
        void Compare(int x, int y, Dictionary<string, int?> pointers) => steps.Add(new StructureStep { Compare = new() { x, y }, Pointers = pointers });
        void Swap(int x, int y) { steps.Add(new StructureStep { Swap = new() { x, y } }); (a[x], a[y]) = (a[y], a[x]); }
        void Done(params int[] places) => steps.Add(new StructureStep { Done = places.ToList() });
        int n = a.Count;
        switch (sort)
        {
            case SortKind.Bubble:
                for (int pass = 0; pass < n - 1; pass++)
                {
                    bool swapped = false;
                    for (int j = 0; j < n - 1 - pass; j++)
                    {
                        Compare(j, j + 1, new() { ["j"] = j });
                        if (Order(a[j], a[j + 1]) > 0) { Swap(j, j + 1); swapped = true; }
                    }
                    if (!swapped) { Done(Enumerable.Range(0, n - pass).ToArray()); break; }
                    Done(n - 1 - pass);
                    if (pass == n - 2) Done(0);
                }
                break;
            case SortKind.Selection:
                for (int i = 0; i < n - 1; i++)
                {
                    int least = i;
                    for (int j = i + 1; j < n; j++)
                    {
                        Compare(least, j, new() { ["i"] = i, ["min"] = least, ["j"] = j });
                        if (Order(a[j], a[least]) < 0) least = j;
                    }
                    if (least != i) Swap(i, least);
                    Done(i);
                }
                Done(n - 1);
                break;
            case SortKind.Insertion:
                for (int i = 1; i < n; i++)
                    for (int j = i; j > 0; j--)
                    {
                        Compare(j - 1, j, new() { ["i"] = i, ["j"] = j });
                        if (Order(a[j - 1], a[j]) <= 0) break;
                        Swap(j - 1, j);
                    }
                Done(Enumerable.Range(0, n).ToArray());
                break;
            case SortKind.Quick:
                void Quick(int lo, int hi)
                {
                    if (lo > hi) return;
                    if (lo == hi) { Done(lo); return; }
                    int i = lo;
                    for (int j = lo; j < hi; j++)
                    {
                        Compare(j, hi, new() { ["pivot"] = hi, ["i"] = i, ["j"] = j });
                        if (Order(a[j], a[hi]) < 0)
                        {
                            if (i != j) Swap(i, j);
                            i++;
                        }
                    }
                    if (i != hi) Swap(i, hi);
                    Done(i);
                    Quick(lo, i - 1);
                    Quick(i + 1, hi);
                }
                Quick(0, n - 1);
                break;
        }
        // The arrows go once it is sorted.
        steps.Add(new StructureStep { Pointers = new() { ["i"] = null, ["j"] = null, ["min"] = null, ["pivot"] = null } });
        return steps;
    }
}
