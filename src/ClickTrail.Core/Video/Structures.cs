using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ClickTrail.Core.Video;

/// <summary>The data structures a structure scene shows.</summary>
public enum StructureKind { Array, Stack, Queue, List, Hash, Heap, Tree, Table, Calls, Sets, Map, Graph }

/// <summary>
/// Problems a table or a call tree can work out by itself (lcs, edit, fibonacci, factorial), and walks a graph can make
/// by itself (breadth-first, depth-first, shortest paths, a spanning tree), every step shown.
/// </summary>
public enum SolveKind { Lcs, Edit, Fibonacci, Factorial, Bfs, Dfs, Dijkstra, Prim }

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
/// <summary>A table cell filled in, and the cells its value comes from.</summary>
public sealed class TableFill
{
    public int Row { get; set; }
    public int Column { get; set; }
    [JsonConverter(typeof(TextConverter))]
    public string Value { get; set; } = "";
    /// <summary>The cells the value comes from, each [row, column]: lit, with arrows to the new value.</summary>
    public List<List<int>>? From { get; set; }
}

/// <summary>A key and its value, in a map.</summary>
public sealed class StructurePair
{
    [JsonConverter(typeof(TextConverter))]
    public string Key { get; set; } = "";
    [JsonConverter(typeof(TextConverter))]
    public string Value { get; set; } = "";
}

/// <summary>A named set and what is in it.</summary>
public sealed class StructureSet
{
    public string Name { get; set; } = "";
    [JsonConverter(typeof(TextListConverter))]
    public List<string> Items { get; set; } = new();
}

/// <summary>Reads a table's cells: rows of numbers, words or nulls (empty).</summary>
public sealed class TextGridConverter : JsonConverter<List<List<string?>>>
{
    private static readonly TextConverter One = new();

    public override List<List<string?>>? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartArray) throw new JsonException("\"cells\" is a list of rows.");
        var rows = new List<List<string?>>();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            if (reader.TokenType != JsonTokenType.StartArray) throw new JsonException("each row of \"cells\" is a list.");
            var row = new List<string?>();
            while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                row.Add(reader.TokenType == JsonTokenType.Null ? null : One.Read(ref reader, typeof(string), options));
            rows.Add(row);
        }
        return rows;
    }

    public override void Write(Utf8JsonWriter writer, List<List<string?>> value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        foreach (var row in value)
        {
            writer.WriteStartArray();
            foreach (var cell in row) if (cell is null) writer.WriteNullValue(); else writer.WriteStringValue(cell);
            writer.WriteEndArray();
        }
        writer.WriteEndArray();
    }
}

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
    /// <summary>A table: a cell filled in, the cells it comes from lit.</summary>
    public TableFill? Fill { get; set; }
    /// <summary>A call tree: a call made by the call under way ("fib(3)"), which is then the one under way.</summary>
    public string? Call { get; set; }
    /// <summary>A call tree: the call under way returns this value, which goes up to its caller.</summary>
    [JsonConverter(typeof(TextConverter))]
    public string? Return { get; set; }
    /// <summary>Sets: the region to light, as names joined by | (union), &amp; (both), - (but not) and ^ (one but not both).</summary>
    public string? Light { get; set; }
    /// <summary>A map: a key given a value (a new pair, or a new value for a key there already).</summary>
    public StructurePair? Put { get; set; }
    /// <summary>A map: the value of a key looked up.</summary>
    [JsonConverter(typeof(TextConverter))]
    public string? Get { get; set; }
    /// <summary>A graph: the node visited (it becomes the one under way, and is drawn as visited).</summary>
    public string? Visit { get; set; }
    /// <summary>A graph: an edge looked at ("A-B"), lit for this step.</summary>
    public string? Look { get; set; }
    /// <summary>A graph: an edge taken into the tree being built ("A-B"), drawn green from now on.</summary>
    public string? Take { get; set; }
    /// <summary>A graph: labels on nodes (a distance, a count); an empty label takes one away.</summary>
    [JsonConverter(typeof(TextMapConverter))]
    public Dictionary<string, string>? Labels { get; set; }
    /// <summary>A graph: a way through it, node by node, drawn thick.</summary>
    public List<string>? Path { get; set; }
    /// <summary>Words under the structure while this step shows.</summary>
    public string? Note { get; set; }
    /// <summary>The working to show with a step worked out by ClickTrail (a table solved, a call tree run).</summary>
    [JsonIgnore]
    internal string? Detail { get; set; }
    /// <summary>A call answered from memory.</summary>
    [JsonIgnore]
    internal bool FromMemory { get; set; }
    /// <summary>A graph that solves by itself: an edge taken out of the tree (a shorter way was found).</summary>
    [JsonIgnore]
    internal string? Drop { get; set; }
    /// <summary>A graph that solves by itself: the list beside it, next out first, each entry with its key and words.</summary>
    [JsonIgnore]
    internal List<(string Key, string Text)>? Waiting { get; set; }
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
    /// <summary>A table: the rows' labels down the left.</summary>
    public List<string>? Rows { get; set; }
    /// <summary>A table: the columns' labels along the top.</summary>
    public List<string>? Columns { get; set; }
    /// <summary>A table: its cells at the start, row by row (null for empty).</summary>
    [JsonConverter(typeof(TextGridConverter))]
    public List<List<string?>>? Cells { get; set; }
    /// <summary>A table or call tree: worked out by itself, every step shown, in place of steps.</summary>
    public SolveKind? Solve { get; set; }
    /// <summary>When the solving starts (else with the second sentence).</summary>
    public Moment? SolveAt { get; set; }
    /// <summary>The two texts compared, for "lcs" and "edit".</summary>
    public List<string>? Texts { get; set; }
    /// <summary>The number worked out, for "fibonacci" and "factorial".</summary>
    public int? N { get; set; }
    /// <summary>A call tree for "fibonacci": each answer remembered, so that a call made again returns at once.</summary>
    public bool Memo { get; set; }
    /// <summary>Sets: each set's name and what is in it (two or three sets).</summary>
    public List<StructureSet>? Sets { get; set; }
    /// <summary>A map: its keys and values at the start.</summary>
    public List<StructurePair>? Pairs { get; set; }
    /// <summary>A graph: its edges, "A-B" or "A-B 4" with a weight (its nodes are the items).</summary>
    public List<GraphEdge>? Edges { get; set; }
    /// <summary>A graph: each edge goes one way only, from its first node to its second.</summary>
    public bool Directed { get; set; }
    /// <summary>A graph: where each node goes, as [x, y] shares of the space (0, 0 is the top left); else laid out for you.</summary>
    public Dictionary<string, List<double>>? Positions { get; set; }
    /// <summary>A graph that solves by itself: the node it starts from (else the first).</summary>
    public string? From { get; set; }
    /// <summary>A graph solving "bfs" or "dijkstra": the node to find the way to, drawn thick at the end.</summary>
    public string? To { get; set; }
    public List<StructureStep> Steps { get; set; } = new();
}

/// <summary>What a step does, as drawn.</summary>
public enum StructureAction { Show, Compare, Swap, Set, Insert, Delete, Push, Pop, Enqueue, Dequeue, Flip, Settle, Link, Hash, Rotate, Fill, Call, Return, Visit, Look }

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
    private static readonly IReadOnlyDictionary<int, string> NoResults = new Dictionary<int, string>();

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
    /// <summary>A call tree: each call's caller (-1 for the first call); the call under way is <see cref="Head"/>.</summary>
    public IReadOnlyDictionary<int, int> Callers { get; init; } = NoBuckets;
    /// <summary>A call tree: what each finished call returned.</summary>
    public IReadOnlyDictionary<int, string> Results { get; init; } = NoResults;
    /// <summary>A call tree: calls answered from memory, at once.</summary>
    public IReadOnlySet<int> Remembered { get; init; } = NoneGone;
    /// <summary>Sets: the regions lit, one bit for each region (a region is the sets an item is in, as bits).</summary>
    public int Regions { get; init; }
    /// <summary>A map: each pair's key (its value is the item's value).</summary>
    public IReadOnlyDictionary<int, string> Keys { get; init; } = NoResults;
    /// <summary>A graph: the edges looked at in this step (by their place in the edges).</summary>
    public IReadOnlySet<int> Tried { get; init; } = NoneGone;
    /// <summary>A graph: the edges taken into the tree so far.</summary>
    public IReadOnlySet<int> Taken { get; init; } = NoneGone;
    /// <summary>A graph: the edges of the way found, drawn thick.</summary>
    public IReadOnlySet<int> Route { get; init; } = NoneGone;
    /// <summary>A graph: each node's label (a distance, a count).</summary>
    public IReadOnlyDictionary<int, string> Labels { get; init; } = NoResults;
    /// <summary>A graph: the list beside it (a queue from its front, a stack from its bottom, or next out first).</summary>
    public IReadOnlyList<StructureItem> Waiting { get; init; } = Array.Empty<StructureItem>();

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
        TableProblems(s, at, problems);
        GraphProblems(s, at, problems);
        if (problems.Count == 0) Expand(s, problems, at);
        return problems;
    }

    /// <summary>Works out a structure's moves and when each comes: step N with sentence N + 1 (or at its own moment).</summary>
    public static StructurePlan Plan(Structure s, IReadOnlyList<TimedWord> words, IReadOnlyList<double> sentences)
    {
        var (first, steps) = Expand(s, null, "");
        var moves = new List<StructureMove>();
        double previous = 0;
        if (s.Sort is not null || (s.Solve is not null && s.Type is StructureKind.Table or StructureKind.Calls or StructureKind.Graph))
        {
            double each = Math.Clamp(s.Speed ?? (s.Sort is not null ? CompareSeconds : s.Type == StructureKind.Graph ? GraphSeconds : SolveSeconds), 0.2, 3);
            double t = LessonSchedule.Time(s.SortAt ?? s.SolveAt, words) ?? (sentences.Count > 1 ? sentences[1] : 1.0);
            foreach (var step in steps)
                foreach (var (action, before, after, ids) in step.Moves)
                {
                    // The answer at the end of a solve stays long enough to read.
                    double seconds = action switch
                    {
                        StructureAction.Swap => each * 1.3,
                        StructureAction.Show => s.Sort is not null ? each * 0.6 : Math.Max(2.4, each * 2),
                        _ => each,
                    };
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
                double seconds = s.Type is StructureKind.Hash or StructureKind.Heap or StructureKind.Tree or StructureKind.Graph ? Worked(action, s.Speed) : Seconds(action);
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
        public Dictionary<int, int> Callers = new();
        public Dictionary<int, string> Results = new();
        public HashSet<int> Remembered = new();
        public int Regions;
        public Dictionary<int, string> Keys = new();
        public HashSet<int> Tried = new(), Taken = new(), Route = new();
        public Dictionary<int, string> Labels = new();
        public List<StructureItem> Waiting = new();
        public Dictionary<string, int> WaitingIds = new(StringComparer.Ordinal);
        /// <summary>A graph's list beside it: 0 not used yet, 1 a stack, 2 a queue.</summary>
        public int WaitingKind;

        public StructureState Snap() => new(Items.ToList(), new Dictionary<string, int>(Pointers), new HashSet<int>(Done), new HashSet<int>(Lit),
            new Dictionary<int, int>(Next), Head, Comparisons, Swaps, Note)
        {
            Links = new Dictionary<int, (int, int)>(Links), Buckets = new Dictionary<int, int>(Bucket), Gone = new HashSet<int>(Gone), Detail = Detail, Slot = Slot,
            Callers = new Dictionary<int, int>(Callers), Results = new Dictionary<int, string>(Results), Remembered = new HashSet<int>(Remembered),
            Regions = Regions, Keys = new Dictionary<int, string>(Keys),
            Tried = new HashSet<int>(Tried), Taken = new HashSet<int>(Taken), Route = new HashSet<int>(Route),
            Labels = new Dictionary<int, string>(Labels), Waiting = Waiting.ToList(),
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
        var source = s.Sort is { } sort && s.Type == StructureKind.Array && s.Items.Count >= 2 ? Sorted(s.Items, sort)
            : s.Solve is not null && s.Type is StructureKind.Table or StructureKind.Calls ? Solved(s)
            : s.Solve is not null && s.Type == StructureKind.Graph ? GraphSolved(s) : s.Steps;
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
        w.Detail = step.Detail;
        w.Slot = -1;

        // Graphs have changes of their own.
        if (s.Type == StructureKind.Graph)
        {
            GraphStep(s, w, step, before, moves, Problem);
            return;
        }
        if (step.Visit is not null || step.Look is not null || step.Take is not null || step.Labels is not null || step.Path is not null)
            Problem("\"visit\", \"look\", \"take\", \"labels\" and \"path\" are for graphs.");

        // Tables, call trees, sets and maps have changes of their own.
        if (s.Type is StructureKind.Table or StructureKind.Calls or StructureKind.Sets or StructureKind.Map)
        {
            OtherStep(s, w, step, before, moves, Problem);
            return;
        }
        if (step.Fill is not null) Problem("\"fill\" is for tables.");
        if (step.Call is not null || step.Return is not null) Problem("\"call\" and \"return\" are for call trees (\"type\": \"calls\").");
        if (step.Light is not null) Problem("\"light\" is for sets.");
        if (step.Put is not null || step.Get is not null) Problem("\"put\" and \"get\" are for maps.");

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
