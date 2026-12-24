using System.Globalization;
using System.Text.Json.Serialization;
using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Core.Video;

public sealed partial class Scene
{
    /// <summary>A lanes scene: what happens at the same time, as lanes on a time line: threads, waiting code, processes, a queue, transactions.</summary>
    public Lanes? Lanes { get; set; }
}

public sealed class Lanes
{
    /// <summary>Threads that run at the same time, each with its steps.</summary>
    public List<LaneThread> Threads { get; set; } = new();
    /// <summary>The values the threads share, as they are at the start: "count": 10.</summary>
    public Dictionary<string, double> Values { get; set; } = new();
    /// <summary>true: after what goes wrong the mended threads run too; or the name of the lock they then use.</summary>
    [JsonConverter(typeof(TextConverter))] public string? Fixed { get; set; }

    /// <summary>Code that starts calls and waits for them, line by line.</summary>
    [JsonConverter(typeof(LinesConverter))] public List<string> Code { get; set; } = new();
    /// <summary>The same written another way, to compare how long both take.</summary>
    [JsonConverter(typeof(LinesConverter))] public List<string> Then { get; set; } = new();
    /// <summary>How long each call takes while the code waits or goes on: "GetUser": 3.</summary>
    public Dictionary<string, double> Takes { get; set; } = new();
    /// <summary>How long the code itself works in a call: "Draw": 1.</summary>
    public Dictionary<string, double> Work { get; set; } = new();
    public string? Language { get; set; }

    /// <summary>Processes that take turns on the cores.</summary>
    public List<LaneProcess> Processes { get; set; } = new();
    /// <summary>Whose turn it is: "first", "shortest", "remaining", "turns" or "priority"; several are shown one after another.</summary>
    [JsonConverter(typeof(LinesConverter))] public List<string> Rule { get; set; } = new();
    /// <summary>How long a turn is with "turns".</summary>
    public double Slice { get; set; } = 2;
    public int Cores { get; set; } = 1;

    /// <summary>Producers and consumers with a queue between them.</summary>
    public LaneQueue? Queue { get; set; }
    /// <summary>Transactions of two or three users on the same table.</summary>
    public LaneStore? Transactions { get; set; }

    /// <summary>What the time is counted in: "ms", "s"; plain numbers without it.</summary>
    public string? Unit { get; set; }
    public List<LaneStep> Steps { get; set; } = new();
}

public sealed class LaneThread
{
    public string Name { get; set; } = "";
    /// <summary>What it does, step by step: "read count", "add 1", "write count", "lock key", "unlock key", "work 3", "sleep 2", "wait B".</summary>
    [JsonConverter(typeof(LinesConverter))] public List<string> Does { get; set; } = new();
    /// <summary>When it starts.</summary>
    public double Start { get; set; }
    /// <summary>What it does once it is mended, when that is not to be worked out.</summary>
    [JsonConverter(typeof(LinesConverter))] public List<string>? Fixed { get; set; }
}

public sealed class LaneProcess
{
    public string Name { get; set; } = "";
    /// <summary>When it comes.</summary>
    public double Arrives { get; set; }
    /// <summary>How long it needs a core.</summary>
    public double Needs { get; set; } = 1;
    /// <summary>How important it is: 1 comes first.</summary>
    public int Priority { get; set; } = 1;
}

public sealed class LaneQueue
{
    /// <summary>How many fit in.</summary>
    public int Size { get; set; } = 3;
    public List<LaneWorker> Producers { get; set; } = new();
    public List<LaneWorker> Consumers { get; set; } = new();
}

public sealed class LaneWorker
{
    public string Name { get; set; } = "";
    /// <summary>How long it works on one.</summary>
    public double Every { get; set; } = 1;
    /// <summary>How many a producer makes.</summary>
    public int Items { get; set; } = 5;
    /// <summary>When it starts.</summary>
    public double Start { get; set; }
}

public sealed class LaneStore
{
    /// <summary>The table: each row with its value.</summary>
    public Dictionary<string, double> Rows { get; set; } = new();
    /// <summary>How well the users are kept apart: "read uncommitted", "read committed", "repeatable read", "serializable" (with locks) or "snapshot" (with versions).</summary>
    public string Level { get; set; } = "read committed";
    /// <summary>With "read committed": a read does not wait for a change that is not confirmed, it gets the last confirmed value.</summary>
    public bool Versions { get; set; }
    /// <summary>Who works on it, step by step: "begin", "read Anna", "write Anna - 30", "count", "insert Carl 20", "delete Carl", "pause", "commit", "undo", "fail".</summary>
    public List<LaneThread> Users { get; set; } = new();
}

/// <summary>One thing that happens.</summary>
public sealed class LaneStep
{
    public Moment? At { get; set; }
    /// <summary>How far the time goes: a time, "end", "next" (the next version or rule), or a moment by its name ("clash", "deadlock", "full", "line 2").</summary>
    [JsonConverter(typeof(TextConverter))] public string? Run { get; set; }
    public string? Note { get; set; }
}

/// <summary>A stretch of the video in which the time of the lanes goes from one value to another, or stands still.</summary>
internal sealed record LaneBeat(double From, double To, double Seconds, int Line = -1);

/// <summary>One run of the lanes: its stretches, and the moments a step can name (how many stretches are done by then).</summary>
internal sealed record LaneStory(string Id, string Title, IReadOnlyList<LaneBeat> Beats, IReadOnlyList<(string Word, double Place)> Stops)
{
    public double Total => Beats.Count == 0 ? 0 : Beats[^1].To;

    /// <summary>How many stretches are done when the time is this; what happens at that moment belongs to it.</summary>
    public double PlaceOf(double value)
    {
        double place = 0;
        for (int i = 0; i < Beats.Count; i++)
        {
            var b = Beats[i];
            if (b.To <= value + 1e-9) { place = i + 1; continue; }
            if (b.From < value - 1e-9) place = i + (value - b.From) / (b.To - b.From);
            break;
        }
        return place;
    }

    public double Seconds(double from, double to) => Enumerable.Range(0, Beats.Count).Sum(i => Beats[i].Seconds * Math.Max(0, Math.Min(to, i + 1) - Math.Max(from, i)));

    /// <summary>From 0 to the end at one speed, with a rest at the moments that are to be looked at.</summary>
    public static List<LaneBeat> Through(double total, double rate, IEnumerable<(double At, double Hold)> holds)
    {
        var beats = new List<LaneBeat>();
        double now = 0;
        foreach (var (at, hold) in holds.OrderBy(h => h.At))
        {
            if (at > now + 1e-9) { beats.Add(new LaneBeat(now, at, (at - now) * rate)); now = at; }
            beats.Add(new LaneBeat(now, now, hold));
        }
        if (total > now + 1e-9) beats.Add(new LaneBeat(now, total, (total - now) * rate));
        return beats;
    }
}

/// <summary>A step's piece of a run, in stretches.</summary>
internal sealed record LaneSpan(int Step, int Run, double From, double To);

/// <summary>When, on the video's time, the time of a run gets where.</summary>
internal sealed class LaneClock
{
    private readonly List<(double T0, double T1, double V0, double V1, int Line)> _parts = new();
    /// <summary>When the run is first seen, and when it makes room for the next one.</summary>
    public double Shown { get; set; } = double.PositiveInfinity;
    public double Gone { get; set; } = double.PositiveInfinity;
    /// <summary>When it has come to its end; never, when the steps stop before.</summary>
    public double Done { get; set; } = double.PositiveInfinity;
    public IReadOnlyList<(double T0, double T1, double V0, double V1, int Line)> Parts => _parts;
    public double Reached => _parts.Count == 0 ? -1 : _parts[^1].V1;

    public void Add(double t0, double t1, double v0, double v1, int line) => _parts.Add((t0, t1, v0, v1, line));

    /// <summary>When the time gets to this value for the first time.</summary>
    public double T(double value)
    {
        foreach (var p in _parts)
        {
            if (value <= p.V0 + 1e-9) return p.T0;
            if (value <= p.V1 + 1e-9) return p.T0 + (value - p.V0) / (p.V1 - p.V0) * (p.T1 - p.T0);
        }
        return double.PositiveInfinity;
    }

    /// <summary>When what begins at this value begins: after the rest, when a step ends right before it.</summary>
    public double From(double value)
    {
        foreach (var p in _parts)
            if (value < p.V1 - 1e-9) return value <= p.V0 ? p.T0 : p.T0 + (value - p.V0) / (p.V1 - p.V0) * (p.T1 - p.T0);
        return double.PositiveInfinity;
    }

    public double V(double t)
    {
        double value = 0;
        foreach (var p in _parts)
        {
            if (t < p.T0) return value;
            if (t < p.T1) return p.V0 + (p.V1 - p.V0) * (t - p.T0) / (p.T1 - p.T0);
            value = p.V1;
        }
        return value;
    }
}

/// <summary>Lanes scenes: what happens at the same time, worked out step by step from what each one does.</summary>
public sealed partial class LanesFamily : SceneFamily<Lanes>
{
    public override SceneKind Kind => SceneKind.Lanes;
    public override string Summary => N("what happens at the same time, as lanes on a time line: threads that clash or wait for each other for ever and their fix, code that waits, processes taking turns on the cores, a queue between producer and consumer, transactions of two users");
    public override string Example => """{ "values": { "count": 10 }, "threads": [{ "name": "A", "does": ["read count", "add 1", "write count"] }, { "name": "B", "does": ["read count", "add 1", "write count"] }], "fixed": true }""";
    public override string Guide => """
        lanes { … } shows one of five things on a time line. You say what each one does; who waits, what is read and what comes out is worked out. "unit": "ms" says what the time is counted in.
        1. Threads: lanes { values { "count": 10 }, threads [{ name: "A", does ["read count", "add 1", "write count"], start: 0 }, …], fixed: true }. Steps: "read x", "add 1", "write x",
        "lock key", "unlock key", "work 3", "sleep 2", "wait B" (until B ends); each takes 1 unless a number says more. A change that is written over is found, and so are threads that
        wait for each other in a circle (a deadlock: "lock A" then "lock B" in one, "lock B" then "lock A" in the other). fixed: true then runs them mended; or give each its own "fixed" steps.
        2. Code that waits: lanes { code ["var user = await GetUser();", …], then [the same written another way], takes { "GetUser": 3, "GetOrders": 2 }, work { "Draw": 1 }, language: "csharp" }.
        Only code from top to bottom. A call without await is started and goes on; await waits for it.
        3. Processes: lanes { processes [{ name: "P1", arrives: 0, needs: 24, priority: 1 }], rule: "turns" (first, shortest, remaining, turns, priority; or several), slice: 4, cores: 1 }.
        4. A queue: lanes { queue { size: 3, producers [{ name: "Baker", every: 1, items: 6 }], consumers [{ name: "Seller", every: 2 }] } }.
        5. Transactions: lanes { transactions { rows { "Anna": 100, "Ben": 50 }, level: "read committed", users [{ name: "Ann", does ["begin", "write Anna - 30", "write Ben + 30", "commit"] },
        { name: "Bob", start: 1, does ["begin", "read Anna", "commit"] }] } }. Levels: read uncommitted, read committed, repeatable read, serializable, snapshot.
        steps [{ run: "clash", note }, { run: "end" }, { run: "next" }]: run goes on to a time, the end, the next version or rule, or a moment: clash, deadlock, full, empty, "line 2", a process's name.
        """;

    protected override Lanes? In(Scene s) => s.Lanes;

    protected override IEnumerable<string?> Words(Lanes l) =>
        l.Steps.Select(s => s.Note).Concat(l.Threads.Select(t => t.Name)).Concat(l.Processes.Select(p => p.Name))
            .Concat(l.Queue?.Producers.Concat(l.Queue.Consumers).Select(w => w.Name) ?? Array.Empty<string?>()).Concat(l.Transactions?.Users.Select(u => u.Name) ?? Array.Empty<string?>());

    protected override IEnumerable<string> Problems(Lanes l, Scene s)
    {
        int views = new[] { l.Threads.Count > 0, l.Code.Count > 0, l.Processes.Count > 0, l.Queue is not null, l.Transactions is not null }.Count(x => x);
        if (views != 1)
        {
            yield return views == 0
                ? "\"lanes\": it needs \"threads\", \"code\", \"processes\", a \"queue\" or \"transactions\"."
                : "\"lanes\": it shows one thing at a time (\"threads\", \"code\", \"processes\", \"queue\" or \"transactions\"): use a scene for each.";
            yield break;
        }
        if ((l.Values.Count > 0 || l.Fixed is not null) && l.Threads.Count == 0) yield return $"\"lanes\": \"{(l.Values.Count > 0 ? "values" : "fixed")}\" goes with \"threads\".";
        if ((l.Then.Count > 0 || l.Takes.Count > 0 || l.Work.Count > 0) && l.Code.Count == 0) yield return $"\"lanes\": \"{(l.Then.Count > 0 ? "then" : l.Takes.Count > 0 ? "takes" : "work")}\" goes with \"code\".";
        if (l.Rule.Count > 0 && l.Processes.Count == 0) yield return "\"lanes\": \"rule\" goes with \"processes\".";
        var found = (l.Threads.Count > 0 ? ThreadProblems(l) : l.Code.Count > 0 ? TaskProblems(l) : l.Processes.Count > 0 ? ProcessProblems(l) : l.Queue is not null ? QueueProblems(l) : TransactionProblems(l)).ToList();
        foreach (var problem in found) yield return "\"lanes\": " + problem;
        if (found.Count > 0) yield break;
        foreach (var problem in Cut(l.Steps, Stories(l)).Problems) yield return "\"lanes\": " + problem;
    }

    private static IReadOnlyList<LaneStory> Stories(Lanes l) =>
        l.Threads.Count > 0 ? ThreadStories(l, NumberStyle.Plain).Select(s => s.Story).ToList() : l.Code.Count > 0 ? TaskStories(l).Select(s => s.Story).ToList()
        : l.Processes.Count > 0 ? ProcessStories(l).Select(s => s.Story).ToList() : new[] { l.Queue is not null ? QueueStory(l).Story : TransactionStory(l, NumberStyle.Plain).Story };

    protected override ScenePlan Plan(Lanes l, Scene s, PlanInput input) =>
        l.Threads.Count > 0 ? PlanThreads(l, input) : l.Code.Count > 0 ? PlanTasks(l, input) : l.Processes.Count > 0 ? PlanProcesses(l, input) : l.Queue is not null ? PlanQueue(l, input) : PlanTransactions(l, input);

    protected override string? Describe(Lanes l, Scene s) =>
        l.Threads.Count > 0 ? DescribeThreads(l) : l.Code.Count > 0 ? DescribeTasks(l) : l.Processes.Count > 0 ? DescribeProcesses(l) : l.Queue is not null ? DescribeQueue(l) : l.Transactions is not null ? DescribeTransactions(l) : null;

    // ------------------------------------------------------------------ steps and runs

    /// <summary>
    /// Which piece of which run each step shows. Without "run" each step shows a whole run, and the last one all that are
    /// left. A time or a moment is looked for in the run that is on; once that is at its end, in the next.
    /// </summary>
    internal static (List<LaneSpan> Spans, List<string> Problems) Cut(IReadOnlyList<LaneStep> steps, IReadOnlyList<LaneStory> runs)
    {
        var spans = new List<LaneSpan>();
        var problems = new List<string>();
        if (steps.All(s => s.Run is null))
        {
            int count = Math.Max(1, steps.Count);
            for (int k = 0; k < count && k < runs.Count; k++)
                for (int r = k; r < (k == count - 1 ? runs.Count : k + 1); r++) spans.Add(new LaneSpan(k, r, 0, runs[r].Beats.Count));
            for (int k = 0; k < steps.Count; k++) if (steps[k].Note is null) problems.Add($"step {k + 1} says nothing: give it \"run\" or a \"note\".");
            return (spans, problems);
        }
        int run = 0;
        double place = 0;
        for (int k = 0; k < steps.Count; k++)
        {
            string at = $"step {k + 1}: ";
            if (steps[k].Run?.Trim() is not { Length: > 0 } to) { if (steps[k].Note is null) problems.Add($"step {k + 1} says nothing: give it \"run\" or a \"note\"."); continue; }
            void Go(int r, double until) { spans.Add(new LaneSpan(k, r, r == run ? place : 0, until)); (run, place) = (r, until); }
            bool done = place >= runs[run].Beats.Count - 1e-9;
            string word = to.ToLowerInvariant();
            if (word is "end" or "all" or "true")
            {
                if (word == "all") { Go(run, runs[run].Beats.Count); while (run < runs.Count - 1) Go(run + 1, runs[run + 1].Beats.Count); }
                else if (done && run < runs.Count - 1) Go(run + 1, runs[run + 1].Beats.Count);
                else Go(run, runs[run].Beats.Count);
                continue;
            }
            if (word == "next")
            {
                if (run == runs.Count - 1) problems.Add($"{at}there is nothing after \"{runs[run].Title}\" to run next.");
                else Go(run + 1, runs[run + 1].Beats.Count);
                continue;
            }
            if (runs.ToList().FindIndex(r => r.Id == word) is >= 0 and var named)
            {
                if (named < run || named == run && done) problems.Add($"{at}\"{to}\" has run already.");
                else Go(named, runs[named].Beats.Count);
                continue;
            }
            // In the run that is on; when it is at its end, in the next one.
            if (double.TryParse(to, NumberStyles.Float, CultureInfo.InvariantCulture, out double value))
            {
                int r = done && run < runs.Count - 1 ? run + 1 : run;
                double p = runs[r].PlaceOf(value);
                if (value > runs[r].Total + 1e-9) problems.Add($"{at}it is all over at {LaneThreads.Number(runs[r].Total)}, before {to}.");
                else if (r == run && p < place - 1e-9) problems.Add($"{at}{to} is over already: the time only goes on.");
                else Go(r, p);
                continue;
            }
            bool found = false;
            for (int r = run; r < runs.Count && !found; r++)
            {
                double from = r == run ? place : 0;
                var stop = runs[r].Stops.Where(s => NetworkFamily.Same(s.Word, to) && s.Place > from + 1e-9).OrderBy(s => s.Place).FirstOrDefault();
                if (stop.Word is null) { if (!done) break; continue; }
                Go(r, stop.Place);
                found = true;
            }
            if (found) continue;
            var known = runs.SelectMany(r => r.Stops.Select(s => s.Word)).Concat(runs.Skip(1).Select(r => r.Id)).Distinct().ToList();
            bool later = known.Any(w => NetworkFamily.Same(w, to));
            problems.Add(later ? $"{at}there is no \"{to}\" from here on." : $"{at}\"{to}\" is not a moment here: write a time, \"end\", \"next\"{(known.Count > 0 ? " or " + string.Join(", ", known.Select(w => $"\"{w}\"")) : "")}{UnknownNames.Nearest(to, known) switch { { } near => $" (did you mean \"{near}\"?)", _ => "" }}.");
        }
        return (spans, problems);
    }

    /// <summary>When every step starts, and the clock of every run.</summary>
    internal sealed record Times(double[] At, LaneClock[] Clocks, double End);

    /// <param name="replaced">The next run takes the place of the one before it; else they stay beside each other.</param>
    private static Times TimesOf(Lanes l, IReadOnlyList<LaneStory> runs, PlanInput input, bool replaced = true) => TimesOf(l.Steps, runs, input, replaced);

    internal static Times TimesOf(IReadOnlyList<LaneStep> given, IReadOnlyList<LaneStory> runs, PlanInput input, bool replaced = true)
    {
        const double Change = 0.9;
        var steps = given.Count > 0 ? given : runs.Select(_ => new LaneStep()).ToList();
        var spans = Cut(given.Count > 0 ? given : steps.Select(_ => new LaneStep { Note = "" }).ToList(), runs).Spans;
        bool New(LaneSpan s) => s.Run > 0 && s.From == 0;
        // What a step comes to is there to be read for a moment before the next one goes on.
        const double Rest = 0.7;
        var needs = steps.Select((_, k) => spans.Where(s => s.Step == k).Sum(s => runs[s.Run].Seconds(s.From, s.To) + (New(s) ? Change : 0))).ToArray();
        var at = input.Steps(steps.Select(s => s.At).ToList(), needs.Select(n => n + Rest).ToList(), 1, 1.0, 0.6);
        var clocks = runs.Select(_ => new LaneClock()).ToArray();
        clocks[0].Shown = 0;
        double end = 1;
        for (int k = 0; k < steps.Count; k++)
        {
            // While there is more to say than to show, the time goes a little slower.
            double room = k + 1 < at.Length ? at[k + 1] - at[k] - Rest : needs[k], slower = Math.Clamp(room / Math.Max(0.1, needs[k]), 1, 1.45), t = at[k];
            foreach (var span in spans.Where(s => s.Step == k))
            {
                var clock = clocks[span.Run];
                if (New(span))
                {
                    if (replaced) clocks[span.Run - 1].Gone = t;
                    clock.Shown = t + (replaced ? 0.25 : 0);
                    t += Change;
                }
                var beats = runs[span.Run].Beats;
                for (int i = (int)Math.Floor(span.From); i < beats.Count && i < span.To - 1e-9; i++)
                {
                    double a = Math.Max(0, span.From - i), b = Math.Min(1, span.To - i), seconds = beats[i].Seconds * (b - a) * slower;
                    if (seconds <= 0) continue;
                    clock.Add(t, t + seconds, beats[i].From + (beats[i].To - beats[i].From) * a, beats[i].From + (beats[i].To - beats[i].From) * b, beats[i].Line);
                    t += seconds;
                }
                if (span.To >= beats.Count - 1e-9) clock.Done = t;
            }
            end = Math.Max(end, t);
        }
        return new Times(at, clocks, end);
    }

    // ------------------------------------------------------------------ small things all views use

    internal static FigureSheet Sheet(PlanInput input) => input.Tall ? new FigureSheet(880, 1046) : new FigureSheet(1480, 760);
    private static bool Noted(Lanes l) => l.Steps.Any(s => s.Note is { Length: > 0 });
    internal static string Listed(IReadOnlyList<string> names) => names.Count switch { 0 => "", 1 => names[0], _ => string.Join(", ", names.SkipLast(1)) + " and " + names[^1] };
    internal static double Fit(string text, double size, double room, bool code = false) => Math.Min(size, room / Math.Max(1, FigureKit.WidthOf(text, 1, code)));
    private static string Took(Lanes l, double value, NumberStyle numbers) => LaneThreads.Number(value, numbers) + (l.Unit is { Length: > 0 } unit ? " " + unit : "");

    private static void Notes(FigureSheet sheet, Lanes l, double[] at) => Notes(sheet, l.Steps, at);

    /// <summary>A few words at the bottom of the sheet that change with the steps.</summary>
    internal static void Notes(FigureSheet sheet, IReadOnlyList<LaneStep> steps, double[] at)
    {
        if (!steps.Any(s => s.Note is { Length: > 0 })) return;
        var words = sheet.Label(sheet.Width / 2, sheet.Height - 44, sheet.Width - 60, "", 29, "soft", "center", "regular", 2);
        words.Name = "note";
        for (int k = 0; k < steps.Count && k < at.Length; k++) if (steps[k].Note is { } text) words.Say(at[k], text);
    }

    /// <summary>Names that are given twice, are missing, or are too many.</summary>
    private static IEnumerable<string> NameProblems(IReadOnlyList<string> names, string what, int most)
    {
        if (names.Any(string.IsNullOrWhiteSpace)) yield return $"every one of the {what} needs a \"name\".";
        foreach (var twice in names.Where(n => !string.IsNullOrWhiteSpace(n)).GroupBy(n => n.Trim(), StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1)) yield return $"two of the {what} have the name \"{twice.Key}\".";
        if (names.Count > most) yield return $"{names.Count} {what} are more than can be followed: show at most {most}.";
    }

    /// <summary>One line that says what has just come out, with its sign: a tick, a cross or a warning.</summary>
    internal sealed class Verdict
    {
        private readonly FigureSheet _sheet;
        private readonly double _left, _y, _room;
        private readonly int _lines;
        private Figure? _last;
        private Figure? _sign;
        public Verdict(FigureSheet sheet, double left, double y, double room, int lines) => (_sheet, _left, _y, _room, _lines) = (sheet, left, y, room, lines);

        public void Say(double at, string text, string colour)
        {
            if (double.IsInfinity(at)) return;
            Clear(at);
            string icon = colour switch { "good" => "tick", "bad" => "cross", _ => "warning" };
            _sign = _sheet.Icon(_left + 18, _y, 34, icon, colour).Show(at, "pop", 0.35);
            double size = _lines > 1 ? Math.Min(27, Fit(text, 27, (_room - 50) * 1.85)) : Fit(text, 27, _room - 50);
            _last = _sheet.Label(_left + 46, _y, _room - 46, text, size, "ink", "left", "semibold", _lines).Show(at, "fade", 0.35);
            _last.Name = "verdict";
        }

        public void Clear(double at)
        {
            if (double.IsInfinity(at)) return;
            _last?.Hide(at - 0.05, 0.2);
            _sign?.Hide(at - 0.05, 0.2);
            (_last, _sign) = (null, null);
        }
    }
}
