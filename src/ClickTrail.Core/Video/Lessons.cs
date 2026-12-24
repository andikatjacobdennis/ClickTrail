using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace ClickTrail.Core.Video;

/// <summary>When something happens in a scene: seconds into it, or when a word (or a few words) of its narration is said.</summary>
[JsonConverter(typeof(MomentConverter))]
public sealed class Moment
{
    public double? Seconds { get; set; }
    /// <summary>A word or short phrase of the scene's narration: the moment it starts to be said.</summary>
    public string? Word { get; set; }
    /// <summary>Which time the word is said, when it is said more than once (1 = the first).</summary>
    public int Occurrence { get; set; } = 1;
    /// <summary>One of the scene's named "markers", instead of a word.</summary>
    public string? Marker { get; set; }
    /// <summary>This many seconds later (below 0: earlier).</summary>
    public double? After { get; set; }
    /// <summary>"beat": moved to the nearest beat of the music.</summary>
    public string? Snap { get; set; }
}

/// <summary>The words heard in a scene with when each is said, and what else moments can be set from: its markers and the beat of its music.</summary>
public sealed class HeardWords : List<TimedWord>
{
    public HeardWords(IEnumerable<TimedWord> words) : base(words) { }
    /// <summary>The scene's markers, in seconds into it.</summary>
    public Dictionary<string, double> Markers { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>A beat of the music, in seconds into the scene, and the time from one to the next.</summary>
    public (double Origin, double Seconds)? Beat { get; set; }
}

/// <summary>
/// A moment is written as seconds (2.5) or as the word that marks it ({ "word": "prints", "occurrence": 2 }), or as one of
/// the scene's markers ({ "marker": "drop" }); "after" adds seconds and "snap": "beat" moves it to the music's nearest beat.
/// </summary>
public sealed class MomentConverter : JsonConverter<Moment>
{
    public override Moment? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.Null:
                return null;
            case JsonTokenType.Number:
                return new Moment { Seconds = reader.GetDouble() };
            case JsonTokenType.String:
                var text = reader.GetString();
                if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var n)) return new Moment { Word = text };
                // "NaN" or "Infinity" would make every later scene start at no time at all.
                return double.IsFinite(n) ? new Moment { Seconds = n } : throw new JsonException("A moment's seconds must be a number.");
            case JsonTokenType.StartObject:
                var m = new Moment();
                while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                {
                    var name = reader.GetString()?.ToLowerInvariant();
                    reader.Read();
                    switch (name)
                    {
                        case "word" when reader.TokenType is JsonTokenType.String or JsonTokenType.Null:
                            m.Word = reader.GetString();
                            break;
                        case "seconds" when reader.TokenType == JsonTokenType.Number:
                            m.Seconds = reader.GetDouble();
                            break;
                        case "occurrence" when reader.TokenType == JsonTokenType.Number:
                            m.Occurrence = reader.GetInt32();
                            break;
                        case "marker" when reader.TokenType is JsonTokenType.String or JsonTokenType.Null:
                            m.Marker = reader.GetString();
                            break;
                        case "snap" when reader.TokenType is JsonTokenType.String or JsonTokenType.Null:
                            m.Snap = reader.GetString()?.ToLowerInvariant();
                            break;
                        case "after" when reader.TokenType == JsonTokenType.Number:
                            m.After = reader.GetDouble();
                            break;
                        case "word" or "seconds" or "occurrence" or "marker" or "snap" or "after":
                            throw new JsonException($"A moment's \"{name}\" has a value of the wrong kind.");
                        default:
                            reader.Skip();
                            break;
                    }
                }
                return m;
            default:
                throw new JsonException("A moment is a number of seconds or { \"word\": \"…\" }.");
        }
    }

    public override void Write(Utf8JsonWriter writer, Moment value, JsonSerializerOptions options)
    {
        if (value.Word is null && value.Marker is null && value.After is null && value.Snap is null)
        {
            writer.WriteNumberValue(value.Seconds ?? 0);
            return;
        }
        writer.WriteStartObject();
        if (value.Word is not null) writer.WriteString("word", value.Word);
        if (value.Marker is not null) writer.WriteString("marker", value.Marker);
        if (value.Occurrence != 1) writer.WriteNumber("occurrence", value.Occurrence);
        if (value.After is { } after) writer.WriteNumber("after", after);
        if (value.Snap is not null) writer.WriteString("snap", value.Snap);
        // The seconds used when the word is not said, kept through copies and saved compositions.
        if (value.Seconds is { } seconds) writer.WriteNumber("seconds", seconds);
        writer.WriteEndObject();
    }
}

/// <summary>
/// A step of a terminal scene (a command and what it printed) or of a memory scene (the stack and heap after a line
/// of code). Without "at", step N comes with the narration's sentence N.
/// </summary>
public sealed partial class SceneStep
{
    /// <summary>Terminal: the command typed after the prompt; none for output alone.</summary>
    public string? Command { get; set; }
    /// <summary>Terminal: the lines the command printed (a list, or one text with line breaks).</summary>
    [System.Text.Json.Serialization.JsonConverter(typeof(LinesConverter))]
    public List<string>? Output { get; set; }
    /// <summary>Terminal: a file holding the lines the command printed (captured from a real run), instead of <see cref="Output"/>.</summary>
    public string? OutputFile { get; set; }
    /// <summary>Memory: the stack's frames after this step; left out, the stack is as the step before left it.</summary>
    public List<MemoryFrame>? Stack { get; set; }
    /// <summary>Memory: the objects on the heap after this step; left out, the heap is as the step before left it.</summary>
    public List<HeapObject>? Heap { get; set; }
    /// <summary>
    /// Memory: static fields after this step. They belong to the type, not to a method, so they outlive every frame and
    /// keep what they point at alive, as stack variables do. Left out, they are as the step before left them.
    /// </summary>
    public List<MemoryCell>? Statics { get; set; }
    /// <summary>Memory: the line of the scene's code (1 = first) this step has just run, marked in the code beside the diagram.</summary>
    public int? CodeLine { get; set; }
    /// <summary>Memory: a few words under the diagram while the step shows ("Boxing: the int is copied to the heap").</summary>
    public string? Note { get; set; }
    /// <summary>When the step comes, instead of with its sentence.</summary>
    public Moment? At { get; set; }

    private IReadOnlyList<string>? _lines;
    /// <summary>What a secret's value becomes, for lines that are read from a file.</summary>
    internal Func<string, string>? Hide { get; set; }

    /// <summary>The lines printed: <see cref="Output"/>, or the file's lines (colour codes removed, tabs as spaces, blank lines at the end left off).</summary>
    public IReadOnlyList<string> OutputLines()
    {
        if (_lines is { } known) return known;
        IEnumerable<string> raw = (IEnumerable<string>?)Output ?? (OutputFile is { Length: > 0 } f && File.Exists(f)
            ? (Hide ?? (text => text))(File.ReadAllText(f).Replace("\r\n", "\n")).Split('\n')
            : Array.Empty<string>());
        var lines = raw.Select(l => Ansi.Replace(Overwritten(l ?? ""), "").Replace("\t", "    ").TrimEnd()).ToList();
        while (lines.Count > 0 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
        return _lines = lines;
    }

    /// <summary>
    /// A line a program rewrote with a carriage return (a progress bar): what a console shows at the end, the last
    /// text written over it.
    /// </summary>
    private static string Overwritten(string line)
    {
        if (!line.Contains('\r')) return line;
        var parts = line.Split('\r');
        for (int i = parts.Length - 1; i >= 0; i--)
            if (parts[i].Length > 0) return parts[i];
        return "";
    }

    // Colour and cursor codes, titles and links (ended by a bell or by escape-backslash), and character-set switches.
    private static readonly Regex Ansi = new(@"\x1B\[[0-9;?]*[ -/]*[@-~]|\x1B\][^\x07\x1B]*(?:\x07|\x1B\\)|\x1B[()][0-9A-Za-z]|\x1B[=>]", RegexOptions.Compiled);
}

/// <summary>A frame on the stack: a method's name and its variables.</summary>
public sealed class MemoryFrame
{
    public string Name { get; set; } = "";
    public List<MemoryCell> Variables { get; set; } = new();
}

/// <summary>An object on the heap: its type, its fields, and for a string or a boxed value, its value.</summary>
public sealed class HeapObject
{
    /// <summary>The name references use to point at it ("p1").</summary>
    public string Id { get; set; } = "";
    public string Type { get; set; } = "";
    /// <summary>The value of a string or boxed value ("\"Ann\"", "42").</summary>
    public string? Value { get; set; }
    public List<MemoryCell> Fields { get; set; } = new();
}

/// <summary>A variable or field: a value written in place (a value type), or a reference to a heap object, or "null".</summary>
public sealed class MemoryCell
{
    public string Name { get; set; } = "";
    public string? Type { get; set; }
    public string? Value { get; set; }
    /// <summary>The id of the heap object it refers to, or "null" for a reference to nothing.</summary>
    public string? Ref { get; set; }

    [JsonIgnore] public bool IsNull => string.Equals(Ref, "null", StringComparison.OrdinalIgnoreCase);
    [JsonIgnore] public bool IsReference => Ref is { Length: > 0 };
    /// <summary>What the cell shows, to tell whether it changed: its value, or where it points.</summary>
    [JsonIgnore] public string Shown => IsReference ? "→" + Ref : Value ?? "";
}

/// <summary>A key term of the video, shown in a small label the first time it is said, and listed in the glossary.</summary>
public sealed class KeyTerm
{
    public string Term { get; set; } = "";
    /// <summary>What it means, in a few words.</summary>
    public string Meaning { get; set; } = "";
    /// <summary>How the narration says it, when that is not how it is written ("list of T" for List&lt;T&gt;).</summary>
    public string? Say { get; set; }
}

/// <summary>Terminal and code scenes: lines marked (and brought closer) while the voice explains them.</summary>
public sealed class LineFocus
{
    /// <summary>Terminal scenes: the step (1 = first) whose lines are meant. Not used in code scenes.</summary>
    public int Step { get; set; } = 1;
    /// <summary>
    /// Terminal scenes: which of the step's lines, "2" or "1-3" (0 is the command line); all its output when left out.
    /// Code scenes: which lines of the code, "4" or "4-6" (needed).
    /// </summary>
    public string? Lines { get; set; }
    /// <summary>When it starts; just after the lines appear when left out.</summary>
    public Moment? At { get; set; }
    /// <summary>When it ends (seconds into the scene); at the next focus, or the end of the scene, when left out.</summary>
    public double? End { get; set; }
    /// <summary>Bring the lines closer, so a few lines fill the window (default true).</summary>
    public bool Zoom { get; set; } = true;

    /// <summary>The first and last line meant, or null when <see cref="Lines"/> cannot be read.</summary>
    public (int From, int To)? Range(int outputLines)
    {
        if (string.IsNullOrWhiteSpace(Lines)) return (outputLines > 0 ? 1 : 0, Math.Max(0, outputLines));
        var ends = Lines.Split('-', 2, StringSplitOptions.TrimEntries);
        if (!int.TryParse(ends[0], NumberStyles.None, CultureInfo.InvariantCulture, out var a)) return null;
        int b = a;
        if (ends.Length > 1 && !int.TryParse(ends[1], NumberStyles.None, CultureInfo.InvariantCulture, out b)) return null;
        return b < a ? null : (a, b);
    }
}

public enum DiffKind { Same, Removed, Added }

public readonly record struct DiffLine(string Text, DiffKind Kind);

/// <summary>
/// The lines of code before and after a change, in order: lines kept, lines taken out and lines put in (taken-out
/// lines before the lines that replace them), found by the longest run of lines the two share.
/// </summary>
public static class CodeDiff
{
    /// <summary>Seconds the taken-out lines take to be marked, then how long they stay marked before closing up.</summary>
    public const double MarkSeconds = 0.5, HoldSeconds = 0.9, CloseSeconds = 0.5, GrowSeconds = 0.25;

    public static IReadOnlyList<DiffLine> Of(IReadOnlyList<string> before, IReadOnlyList<string> after)
    {
        int n = before.Count, m = after.Count;
        // Long files with little in common: no line-by-line match (it would take too long); the whole is replaced.
        if ((long)n * m > 4_000_000)
            return before.Select(l => new DiffLine(l, DiffKind.Removed)).Concat(after.Select(l => new DiffLine(l, DiffKind.Added))).ToList();
        var common = new int[n + 1, m + 1];
        for (int i = n - 1; i >= 0; i--)
            for (int j = m - 1; j >= 0; j--)
                common[i, j] = string.Equals(before[i].TrimEnd(), after[j].TrimEnd(), StringComparison.Ordinal)
                    ? common[i + 1, j + 1] + 1
                    : Math.Max(common[i + 1, j], common[i, j + 1]);
        var lines = new List<DiffLine>();
        int x = 0, y = 0;
        while (x < n || y < m)
        {
            if (x < n && y < m && string.Equals(before[x].TrimEnd(), after[y].TrimEnd(), StringComparison.Ordinal))
            {
                lines.Add(new DiffLine(after[y], DiffKind.Same));
                x++;
                y++;
            }
            else if (x < n && (y >= m || common[x + 1, y] >= common[x, y + 1])) lines.Add(new DiffLine(before[x++], DiffKind.Removed));
            else lines.Add(new DiffLine(after[y++], DiffKind.Added));
        }
        return lines;
    }

    /// <summary>
    /// When each part of the change happens, from <paramref name="at"/>: the taken-out lines are marked, then close up;
    /// then the lines put in open one after another and are typed in.
    /// </summary>
    public static DiffPlan Plan(IReadOnlyList<DiffLine> lines, double at)
    {
        bool removes = lines.Any(l => l.Kind == DiffKind.Removed);
        double close = at + (removes ? MarkSeconds + HoldSeconds : 0);
        double t = close + (removes ? CloseSeconds : 0);
        var grow = new double[lines.Count];
        var typed = new double[lines.Count];
        for (int i = 0; i < lines.Count; i++)
        {
            if (lines[i].Kind != DiffKind.Added) continue;
            grow[i] = t;
            typed[i] = t + GrowSeconds + Math.Clamp(lines[i].Text.Trim().Length * 0.045, 0.2, 1.4);
            t = typed[i] + 0.1;
        }
        return new DiffPlan(lines, at, close, grow, typed, t);
    }
}

/// <param name="Grow">When each line put in opens (0 for others).</param>
/// <param name="Typed">When each line put in is typed in full.</param>
public sealed record DiffPlan(IReadOnlyList<DiffLine> Lines, double ChangeAt, double CloseAt, double[] Grow, double[] Typed, double End);

/// <summary>
/// A line of a terminal: a prompt with the command typed after it, or a line of output. <see cref="Appear"/> is when it
/// shows (a prompt shows when the console is ready), <see cref="TypeStart"/> to <see cref="TypeEnd"/> when its command is typed.
/// </summary>
/// <param name="Step">The step it belongs to (0 = first); -1 for the prompt left waiting at the end.</param>
/// <param name="Line">0 for the command line, 1 and on for the lines printed.</param>
public sealed partial record TerminalRow(string Prompt, string Text, int Step, int Line, double Appear, double TypeStart, double TypeEnd);

/// <summary>A focus on lines of a terminal, as times: rows <see cref="From"/> to <see cref="To"/> (indexes in the rows).</summary>
public sealed record FocusSpan(int From, int To, double Start, double End, bool Zoom);

/// <summary>When a named part of a formula is shown (null: from its line's start) and lit or circled.</summary>
public sealed record PartTimes(string Name, double? Show, double? Mark, double? MarkEnd, bool Circle);

/// <summary>
/// When the parts of a terminal, memory or code-change scene happen, worked out from its narration: each step with
/// its sentence (or its own moment), a command typed and its output printed, the code changed.
/// </summary>
public sealed partial class LessonSchedule
{
    public const double KeySeconds = 0.055;
    private LessonSchedule(IReadOnlyList<double> steps, IReadOnlyList<TerminalRow> rows, IReadOnlyList<FocusSpan> focus, DiffPlan? diff,
        IReadOnlyList<double> keys, double end)
    {
        Steps = steps;
        Rows = rows;
        Focus = focus;
        Diff = diff;
        Keys = keys;
        End = end;
    }

    /// <summary>When each step starts (seconds into the scene); for a maths scene, when each line appears.</summary>
    public IReadOnlyList<double> Steps { get; }
    /// <summary>Maths scenes: when each named part is shown and lit (seconds into the scene).</summary>
    public IReadOnlyList<PartTimes> Parts { get; private init; } = Array.Empty<PartTimes>();
    /// <summary>
    /// Maths scenes: when the duster wipes the board (it takes <see cref="CompositionTimeline.WipeSeconds"/>) and the
    /// lines it wipes (from 0), or null for all the working written before it.
    /// </summary>
    public IReadOnlyList<(double At, int[]? Lines)> Wipes { get; private init; } = Array.Empty<(double, int[]?)>();
    /// <summary>Chart scenes: when the chart builds in, when each value is called out, and when its trend line is drawn.</summary>
    public ChartTimes? Chart { get; private init; }
    /// <summary>A structure scene's moves and their times.</summary>
    public StructurePlan? Structure { get; private init; }
    /// <summary>A plot scene's ranges and steps, with their times.</summary>
    public PlotPlan? Plot { get; private init; }
    /// <summary>A diagram scene: when each box and arrow is drawn, and whether the pen draws them.</summary>
    public DiagramTimes? Diagram { get; private init; }
    /// <summary>A game scene: every sprite's place and move at each moment, the pickups taken, the score and the sounds.</summary>
    public GamePlan? Game { get; private init; }
    /// <summary>A stage scene's characters worked out.</summary>
    public StagePlan? Stage { get; private init; }
    /// <summary>A layers scene: when it lifts apart, points out each layer and comes back together.</summary>
    public LayerTimes? Layers { get; private init; }
    /// <summary>A flow scene: every item's journey through the stations, and the bottleneck once it shows.</summary>
    public FlowPlan? Flow { get; private init; }
    /// <summary>A scene of one of the <see cref="SceneFamilies"/>, worked out.</summary>
    public ScenePlan? Family { get; private init; }
    /// <summary>Maths scenes written symbol by symbol: when each line's writing starts and how long it takes.</summary>
    public IReadOnlyList<(double Start, double Length)> Writing { get; private init; } = Array.Empty<(double, double)>();
    public IReadOnlyList<TerminalRow> Rows { get; }
    public IReadOnlyList<FocusSpan> Focus { get; }
    public DiffPlan? Diff { get; }
    /// <summary>The space bar and Enter in what is typed.</summary>
    public IReadOnlyList<(double At, KeyKind Kind)> OtherKeys { get; init; } = Array.Empty<(double, KeyKind)>();
    /// <summary>When keys are heard: commands and code being typed.</summary>
    public IReadOnlyList<double> Keys { get; }
    /// <summary>When the last of it has happened.</summary>
    public double End { get; }

    /// <summary>The step showing at <paramref name="local"/> (0 before the second), for a memory scene.</summary>
    public int StepAt(double local)
    {
        int k = 0;
        for (int i = 1; i < Steps.Count; i++) if (local >= Steps[i]) k = i;
        return k;
    }

    /// <summary>A schedule for scenes that need one (terminal and memory scenes, code with a "before"); null for others.</summary>
    /// <param name="words">The narration's words, with when each is said (seconds into the scene).</param>
    /// <param name="voice">When the voice starts (seconds into the scene).</param>
    /// <param name="previous">The scene before, which a diagram can follow on from.</param>
    public static LessonSchedule? For(Scene s, IReadOnlyList<TimedWord> words, double voice, Scene? previous = null, double aspect = 16.0 / 9, NumberStyle? numbers = null)
    {
        var sentences = SentenceStarts(words);
        if (SceneFamilies.Of(s.Kind) is { } family)
        {
            if (family.Part(s) is null) return null;
            var plan = family.Plan(s, new PlanInput(words, sentences, voice, previous, aspect) { Numbers = numbers ?? NumberStyle.Plain });
            return new LessonSchedule(plan.Steps, Array.Empty<TerminalRow>(), Array.Empty<FocusSpan>(), null, plan.Keys, plan.End) { Family = plan, OtherKeys = plan.OtherKeys };
        }
        switch (s.Kind)
        {
            case SceneKind.Terminal:
                return Terminal(s, words, sentences);
            case SceneKind.Structure when s.Structure is { } structure:
            {
                var plan = Structures.Plan(structure, words, sentences);
                return new LessonSchedule(plan.Moves.Select(m => m.Start).ToList(), Array.Empty<TerminalRow>(), Array.Empty<FocusSpan>(), null,
                    Array.Empty<double>(), plan.Last + 1.2) { Structure = plan };
            }
            case SceneKind.Diagram:
            {
                var times = Diagrams.Times(s, words, previous);
                return new LessonSchedule(Array.Empty<double>(), Array.Empty<TerminalRow>(), Array.Empty<FocusSpan>(), null, Array.Empty<double>(), times.End)
                {
                    Diagram = times,
                    HandSounds = ByHand.Is(s.Write) && times.Pen
                        ? ByHand.Sounds(times.Nodes.Select(t => (t, Diagrams.BoxSeconds)).Concat(times.Edges.Concat(times.Rows).Select(t => (t, Diagrams.ArrowSeconds))).Where(t => t.Item1 >= 0), s.Write!)
                        : Array.Empty<(double, string)>(),
                };
            }
            case SceneKind.Flow when s.Flow is { } flow:
            {
                var plan = Flows.Plan(flow, words);
                return new LessonSchedule(plan.Bottlenecks.Select(b => b.From).ToList(), Array.Empty<TerminalRow>(), Array.Empty<FocusSpan>(), null, Array.Empty<double>(), plan.End)
                    { Flow = plan };
            }
            case SceneKind.Layers when s.Layers is { } stack:
            {
                var times = Layered.Plan(stack, words);
                return new LessonSchedule(times.Shown, Array.Empty<TerminalRow>(), Array.Empty<FocusSpan>(), null, Array.Empty<double>(), times.End)
                    { Layers = times };
            }
            case SceneKind.Stage when s.Stage is { } stage:
            {
                var plan = Characters.Plan(stage, words, aspect);
                return new LessonSchedule(plan.StepTimes.Select(x => x.Start).ToList(), Array.Empty<TerminalRow>(),
                    Array.Empty<FocusSpan>(), null, Array.Empty<double>(), plan.Last) { Stage = plan };
            }
            case SceneKind.Game when s.Game is { } game:
            {
                var plan = Games.Plan(game, words);
                return new LessonSchedule(plan.StepTimes.Where(x => !double.IsNaN(x.Start)).Select(x => x.Start).ToList(), Array.Empty<TerminalRow>(),
                    Array.Empty<FocusSpan>(), null, Array.Empty<double>(), plan.Last) { Game = plan };
            }
            case SceneKind.Plot when s.Plot is { } plotted:
            {
                var plan = Plots.Plan(plotted, words, sentences);
                return new LessonSchedule(plan.Items.Select(i => i.Start).ToList(), Array.Empty<TerminalRow>(), Array.Empty<FocusSpan>(), null,
                    Array.Empty<double>(), plan.Last + 1.2) { Plot = plan };
            }
            case SceneKind.Chart when s.Chart is { } chart:
            {
                var times = Charts.Times(chart, words, sentences, voice);
                return new LessonSchedule(Array.Empty<double>(), Array.Empty<TerminalRow>(), Array.Empty<FocusSpan>(), null, Array.Empty<double>(),
                    Charts.Last(times) + 1.2) { Chart = times };
            }
            case SceneKind.Math when s.Math is { Count: > 0 } formulae:
            {
                // Line N comes with sentence N, as memory steps do; named parts at their words. No line is written while
                // the duster is on the board.
                var wipes = (s.Wipes ?? new List<BoardWipe>())
                    .Select(w => (At: Time(w.At, words), Lines: w.Lines?.Select(n => n - 1).ToArray()))
                    .Where(w => w.At is not null).Select(w => (At: w.At!.Value, w.Lines)).OrderBy(w => w.At).ToList();
                var lines = new List<double>();
                for (int k = 0; k < formulae.Count; k++)
                {
                    double? own = Time(formulae[k].At, words);
                    double at = own ?? (k == 0 ? 0 : k < sentences.Count ? sentences[k] : lines[^1] + 2.5);
                    if (k > 0) at = Math.Max(at, lines[^1] + 0.6);
                    foreach (var w in wipes)
                        if (at >= w.At - 0.05 && at < w.At + CompositionTimeline.WipeSeconds + 0.2) at = w.At + CompositionTimeline.WipeSeconds + 0.2;
                    lines.Add(at);
                }
                var parts = (s.Parts ?? new List<MathPart>()).Select(p =>
                {
                    double? mark = Time(p.Mark, words);
                    return new PartTimes(p.Name, Time(p.Show, words), mark, Time(p.MarkEnd, words) ?? (mark is { } m ? m + 2.5 : null), p.Circle);
                }).ToList();
                // Written symbol by symbol: typed quickly, or more slowly by hand; each line done before the next starts.
                var writing = new List<(double Start, double Length)>();
                var noted = new Dictionary<int, (double Start, double Length)>();
                var counts = new List<int>();
                var keys = new List<double>();
                if (s.Write is { } how)
                {
                    double each = how == "type" ? 0.07 : 0.16;
                    for (int k = 0; k < formulae.Count; k++)
                    {
                        int marks = MathNotation.Problem(formulae[k].Tex) is null ? MathNotation.Marks(MathNotation.Parse(formulae[k].Tex)) : 1;
                        double start = lines[k] + 0.1;
                        double room = k + 1 < formulae.Count ? lines[k + 1] - 0.3 - start : double.PositiveInfinity;
                        // A note beside the line is written once the line is done, before the next one begins.
                        double after = Boards.NoteSeconds(s, formulae[k]), share = after <= 0 ? 1 : Math.Min(1, room / (Math.Max(1, marks) * each + after));
                        double length = Math.Max(0.4, Math.Min(Math.Max(1, marks) * each * share, room));
                        writing.Add((start, length));
                        counts.Add(marks);
                        if (after > 0) noted[k] = (start + length + 0.1 * share, Math.Max(0.15, (after - 0.1) * share));
                        if (how == "type")
                            for (int i = 0; i < marks; i++) keys.Add(start + i * length / Math.Max(1, marks));
                    }
                }
                double last = Math.Max(lines[^1], parts.Select(p => Math.Max(p.Show ?? 0, p.MarkEnd ?? 0)).DefaultIfEmpty(0).Max());
                if (writing.Count > 0) last = Math.Max(last, writing[^1].Start + writing[^1].Length);
                if (noted.Count > 0) last = Math.Max(last, noted.Values.Max(n => n.Start + n.Length));
                if (wipes.Count > 0) last = Math.Max(last, wipes[^1].At + CompositionTimeline.WipeSeconds);
                return new LessonSchedule(lines, Array.Empty<TerminalRow>(), Array.Empty<FocusSpan>(), null, keys, last + 1.2)
                {
                    Parts = parts, Writing = writing, Wipes = wipes, NoteWriting = noted,
                    HandSounds = Boards.Sounds(s, writing.Select((w, k) => (w.Start, w.Length, counts[k])).ToList(), noted.Select(n => (n.Value.Start, n.Value.Length, formulae[n.Key].Note!))),
                };
            }
            case SceneKind.Memory:
            {
                var steps = new List<double>();
                for (int k = 0; k < s.Steps.Count; k++)
                {
                    double? own = Time(s.Steps[k].At, words);
                    double at = own ?? (k == 0 ? 0 : k < sentences.Count ? sentences[k] : steps[^1] + 2.5);
                    if (k > 0) at = Math.Max(at, steps[^1] + 0.6);
                    steps.Add(at);
                }
                return new LessonSchedule(steps, Array.Empty<TerminalRow>(), Array.Empty<FocusSpan>(), null, Array.Empty<double>(),
                    steps.Count == 0 ? 0 : steps[^1] + 1.2 + (s.FadeUnused ? MemoryLife.MarkSeconds : 0));
            }
            case SceneKind.Code when s.Focus.Count > 0 && s.Before is null:
            {
                // Lines of the code marked, and brought closer, one span after another. Without "at", focus N comes with
                // sentence N + 1 (the first sentence shows the whole code), or 2.5 s after the one before.
                int count = CompositionTimeline.CodeLines(s).Length;
                var focus = new List<(int From, int To, double Start, double? End, bool Zoom)>();
                for (int k = 0; k < s.Focus.Count; k++)
                {
                    var f = s.Focus[k];
                    if (string.IsNullOrWhiteSpace(f.Lines) || f.Range(count) is not var (from, to) || from < 1 || to > count) continue;
                    double start = Time(f.At, words)
                        ?? (k + 1 < sentences.Count ? sentences[k + 1] : focus.Count > 0 ? focus[^1].Start + 2.5 : Math.Max(0.6, voice + 1.5));
                    focus.Add((from - 1, to - 1, start, f.End, f.Zoom));
                }
                focus.Sort((a, b) => a.Start.CompareTo(b.Start));
                var spans = focus.Select((f, i) => new FocusSpan(f.From, f.To, f.Start,
                    f.End ?? (i + 1 < focus.Count ? focus[i + 1].Start : double.PositiveInfinity), f.Zoom)).ToList();
                double last = spans.Select(f => double.IsPositiveInfinity(f.End) ? f.Start + 2 : f.End).DefaultIfEmpty(0).Max();
                return new LessonSchedule(Array.Empty<double>(), Array.Empty<TerminalRow>(), spans, null, Array.Empty<double>(), last);
            }
            case SceneKind.Code when s.Before is { } before:
            {
                // Spot the bug: the change waits until the viewer has had time to think, after the words.
                double? thought = s.Bug ? (words.Count > 0 ? words[^1].End + 0.3 : Math.Max(0, voice)) + CompositionTimeline.ThinkingSeconds(s) : null;
                double at = Time(s.ChangeAt, words) ?? thought
                            ?? (sentences.Count >= 2 ? sentences[1]
                                : words.Count > 0 ? voice + 0.4 * (words[^1].End - voice)
                                : 1.5);
                var lines = CodeDiff.Of(Split(before), CompositionTimeline.CodeLines(s));
                var plan = CodeDiff.Plan(lines, at);
                var keys = new List<double>();
                var others = new List<(double, KeyKind)>();
                if (s.TypingSound)
                    for (int i = 0; i < lines.Count; i++)
                        if (lines[i].Kind == DiffKind.Added)
                        {
                            AddKeys(keys, lines[i].Text, plan.Grow[i] + CodeDiff.GrowSeconds, plan.Typed[i]);
                            AddOtherKeys(others, lines[i].Text, plan.Grow[i] + CodeDiff.GrowSeconds, plan.Typed[i], plan.Typed[i] + 0.05);
                        }
                return new LessonSchedule(Array.Empty<double>(), Array.Empty<TerminalRow>(), Array.Empty<FocusSpan>(), plan, keys, plan.End) { OtherKeys = others };
            }
            default:
                return null;
        }
    }

    private static LessonSchedule Terminal(Scene s, IReadOnlyList<TimedWord> words, IReadOnlyList<double> sentences)
    {
        string prompt = s.Prompt ?? "> ";
        if (prompt.Length > 0 && !char.IsWhiteSpace(prompt[^1])) prompt += " ";
        var rows = new List<TerminalRow>();
        var steps = new List<double>();
        var keys = new List<double>();
        var others = new List<(double, KeyKind)>();
        var folding = new Folding(rows);
        double ready = 0;   // when the console is ready for the next command
        for (int k = 0; k < s.Steps.Count; k++)
        {
            var step = s.Steps[k];
            double start = Time(step.At, words) ?? (k < sentences.Count ? sentences[k] : k == 0 ? 0.5 : ready + 0.8);
            start = Math.Max(start, k == 0 ? 0 : ready + 0.3);
            steps.Add(start);
            if (step.Filter is { } filter)
            {
                ready = folding.Type(filter, start);
                if (s.TypingSound && folding.Open) AddKeys(keys, filter, folding.Filters[^1].TypeStart, folding.Filters[^1].TypeEnd);
                continue;
            }
            // The next command takes a filter away: all the lines are back before it is typed.
            if (!string.IsNullOrEmpty(step.Command)) start = folding.Close(start);
            double printFrom = start;
            if (!string.IsNullOrEmpty(step.Command))
            {
                // Typed at a steady pace, then a moment for the key that runs it.
                double typeEnd = start + Math.Clamp(step.Command.Length * KeySeconds, 0.35, 2.8);
                rows.Add(new TerminalRow(prompt, step.Command, k, 0, Math.Min(ready, start), start, typeEnd));
                printFrom = typeEnd + 0.3;
                if (s.TypingSound)
                {
                    AddKeys(keys, step.Command, start, typeEnd);
                    AddOtherKeys(others, step.Command, start, typeEnd, typeEnd + 0.2);
                }
            }
            // The output comes in a few lines at a time, as a program prints, in at most 2 seconds.
            var output = step.OutputLines();
            int groups = (output.Count + 2) / 3;
            double gap = groups <= 1 ? 0 : Math.Min(0.15, 2.0 / groups);
            ready = output.Count > 0 ? folding.Print(step, k, output, j => printFrom + j / 3 * gap) : printFrom;
        }
        // The prompt waits for the next command at the end, as a real console does (not while its lines are filtered).
        if (s.Steps.Count > 0 && !folding.Open) rows.Add(new TerminalRow(prompt.TrimEnd() + " ", "", -1, 0, ready + 0.3, ready + 0.3, ready + 0.3));
        for (int i = 0; i < rows.Count; i++) rows[i] = rows[i] with { TypeStart = Math.Max(rows[i].TypeStart, rows[i].Appear), TypeEnd = Math.Max(rows[i].TypeEnd, rows[i].Appear) };

        // Focus: on lines of a step, from just after they appear (or its own moment).
        var focus = new List<(int From, int To, double Start, double? End, bool Zoom)>();
        foreach (var f in s.Focus)
        {
            int step = f.Step - 1;
            if (step < 0 || step >= s.Steps.Count) continue;
            var lines = rows.Select((r, i) => (r, i)).Where(x => x.r.Step == step).ToList();
            int printed = s.Steps[step].OutputLines().Count;
            if (f.Range(printed) is not var (from, to)) continue;
            var chosen = lines.Where(x => x.r.Line >= from && x.r.Line <= to).ToList();
            if (chosen.Count == 0) continue;
            double start = Time(f.At, words) ?? Math.Max(chosen.Max(x => x.r.Line == 0 ? x.r.TypeEnd : x.r.Appear) + 0.3, 0);
            // On an output that folds to the lines that matter, once it has.
            if (f.At is null && lines.Select(x => x.r).FirstOrDefault(r => r.Stands > 0)?.Changes is { Count: > 1 } folds) start = Math.Max(start, folds[1].At + FoldSeconds + 0.2);
            focus.Add((chosen[0].i, chosen[^1].i, start, f.End, f.Zoom));
        }
        focus.Sort((a, b) => a.Start.CompareTo(b.Start));
        // Without its own end, a focus lasts until the next focus or the next command, whichever comes first.
        double NextCommand(double at) => steps.Where(x => x > at + 0.05).DefaultIfEmpty(double.PositiveInfinity).Min();
        var spans = focus.Select((f, i) => new FocusSpan(f.From, f.To, f.Start,
            f.End ?? Math.Min(i + 1 < focus.Count ? focus[i + 1].Start : double.PositiveInfinity, NextCommand(f.Start)), f.Zoom)).ToList();
        double end = rows.Count == 0 ? 0 : rows.Max(r => Math.Max(r.Appear, r.TypeEnd));
        foreach (var f in spans) end = Math.Max(end, double.IsPositiveInfinity(f.End) ? f.Start + 1.5 : f.End);
        if (folding.Open) end = Math.Max(end, ready + 0.6);
        return new LessonSchedule(steps, rows, spans, null, keys, end) { OtherKeys = others, Filters = folding.Filters };
    }

    /// <summary>The space bar between the words of what is typed, and Enter at <paramref name="enter"/>.</summary>
    private static void AddOtherKeys(List<(double, KeyKind)> keys, string text, double from, double to, double enter)
    {
        for (int c = 1; c < text.Length; c++)
            if (text[c] == ' ' && !char.IsWhiteSpace(text[c - 1]) && text[..c].Any(ch => !char.IsWhiteSpace(ch))) keys.Add((from + (c + 1.0) / text.Length * (to - from), KeyKind.Space));
        keys.Add((enter, KeyKind.Enter));
    }

    /// <summary>A key heard for each letter typed (not spaces), at most about fourteen a second.</summary>
    private static void AddKeys(List<double> keys, string text, double from, double to)
    {
        double last = keys.Count > 0 ? keys[^1] : double.MinValue;
        for (int c = 0; c < text.Length; c++)
        {
            if (char.IsWhiteSpace(text[c])) continue;
            double at = from + (c + 1.0) / text.Length * (to - from);
            if (at - last < 0.07) continue;
            keys.Add(at);
            last = at;
        }
    }

    private static string[] Split(string code) => code.Replace("\r\n", "\n").Replace("\t", "    ").Split('\n');

    /// <summary>When a moment is: its seconds, or when its word is said (null when it names neither, or the word is not said).</summary>
    public static double? Time(Moment? at, IReadOnlyList<TimedWord> words)
    {
        if (at is null) return null;
        var heard = words as HeardWords;
        double? when = at.Marker is { Length: > 0 } marker && heard is not null && heard.Markers.TryGetValue(marker.Trim(), out double marked) ? marked
            : at.Word is { Length: > 0 } word ? WordTime(words, word, at.Occurrence) ?? at.Seconds : at.Seconds;
        if (when is not { } t) return null;
        t = Math.Max(0, t + (at.After ?? 0));
        if (at.Snap == "beat" && heard?.Beat is { Seconds: > 0.05 } beat)
            t = Math.Max(0, beat.Origin + Math.Round((t - beat.Origin) / beat.Seconds) * beat.Seconds);
        return t;
    }

    /// <summary>When <paramref name="phrase"/> starts to be said the <paramref name="occurrence"/>th time, or null if it is not said.</summary>
    public static double? WordTime(IReadOnlyList<TimedWord> words, string phrase, int occurrence = 1)
    {
        var wanted = phrase.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(Plain).Where(w => w.Length > 0).ToArray();
        if (wanted.Length == 0) return null;
        int seen = 0;
        for (int i = 0; i + wanted.Length <= words.Count; i++)
        {
            bool match = true;
            for (int k = 0; k < wanted.Length && match; k++) match = Plain(words[i + k].Text) == wanted[k];
            if (match && ++seen >= Math.Max(1, occurrence)) return words[i].Start;
        }
        return null;
    }

    /// <summary>When each sentence of the narration starts to be said.</summary>
    public static IReadOnlyList<double> SentenceStarts(IReadOnlyList<TimedWord> words)
    {
        var starts = new List<double>();
        bool next = true;
        foreach (var w in words)
        {
            if (next) starts.Add(w.Start);
            var t = w.Text.TrimEnd('"', '\'', ')', ']', '”', '’', '»');
            next = t.EndsWith('.') || t.EndsWith('!') || t.EndsWith('?');
        }
        return starts;
    }

    /// <summary>A word as it is compared: small letters, without the punctuation around it.</summary>
    internal static string Plain(string word) => Bare(word).ToLowerInvariant();

    /// <summary>A word without the punctuation around it.</summary>
    internal static string Bare(string word) =>
        word.Trim().Trim('.', ',', '!', '?', ';', ':', '"', '\'', '(', ')', '[', ']', '“', '”', '‘', '’', '«', '»', '…');
}

/// <summary>A memory diagram's state at a step: the stack and heap as they stand, carried on from the steps before.</summary>
public sealed record MemoryState(IReadOnlyList<MemoryFrame> Stack, IReadOnlyList<HeapObject> Heap)
{
    /// <summary>The static fields: drawn apart from the stack, at the top of its column.</summary>
    public IReadOnlyList<MemoryCell> Statics { get; init; } = Array.Empty<MemoryCell>();

    /// <summary>The state after each step of a memory scene: a step that leaves out the stack or heap keeps it as it was.</summary>
    public static IReadOnlyList<MemoryState> Of(Scene s)
    {
        var states = new List<MemoryState>();
        IReadOnlyList<MemoryFrame> stack = Array.Empty<MemoryFrame>();
        IReadOnlyList<HeapObject> heap = Array.Empty<HeapObject>();
        IReadOnlyList<MemoryCell> statics = Array.Empty<MemoryCell>();
        foreach (var step in s.Steps)
        {
            stack = step.Stack ?? stack;
            heap = step.Heap ?? heap;
            statics = step.Statics ?? statics;
            states.Add(new MemoryState(stack, heap) { Statics = statics });
        }
        return s.FadeUnused ? MemoryLife.LetGo(states) : states;
    }

    /// <summary>The ids of every heap object in any step, in the order they first appear (each keeps its place).</summary>
    public static IReadOnlyList<string> Places(IReadOnlyList<MemoryState> states) =>
        states.SelectMany(x => x.Heap).Select(o => o.Id).Distinct(StringComparer.Ordinal).ToList();
}

/// <summary>
/// The key terms of a video and when each is first said: the label shows then, for a moment. Terms are found in the
/// narration as they are written, or as <see cref="KeyTerm.Say"/> says them.
/// </summary>
public static class KeyTerms
{
    /// <summary>The shortest time a label shows: enough for a term and a meaning of a few words.</summary>
    public const double ShowSeconds = 2.5;
    /// <summary>The longest: a meaning of 80 characters (about fourteen words).</summary>
    public const double LongestSeconds = 5;

    /// <summary>
    /// How long a term's label shows: a second to notice it, then time to read its words at about three and a half a
    /// second (2.5 s for a term and a few words, up to 5 s for the longest meaning).
    /// </summary>
    public static double Seconds(KeyTerm term)
    {
        int words = $"{term.Term} {term.Meaning}".Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
        return Math.Clamp(1 + words / 3.5, ShowSeconds, LongestSeconds);
    }

    /// <summary>The glossary for the description: each term and what it means, in the order they are first said.</summary>
    public static string Glossary(IEnumerable<(KeyTerm Term, double? At)> terms)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var (term, at) in terms.OrderBy(x => x.At ?? double.MaxValue))
            sb.Append(term.Term).Append(" — ").Append(term.Meaning).Append('\n');
        return sb.ToString();
    }
}
