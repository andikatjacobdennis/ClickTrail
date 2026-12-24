using System.Globalization;

namespace ClickTrail.Core.Video;

/// <summary>A stretch of a lane: what it does from one moment to another.</summary>
internal sealed record LaneBlock(int Lane, double From, double To, string Kind, string Text, int Step = -1);

internal enum LaneAct { Work, Sleep, Read, Add, Write, Lock, Unlock, Join }

/// <summary>One step of a thread: what it does, with what, for how long.</summary>
internal sealed record LaneDo(LaneAct Act, string What, double Takes, double Amount, string? Label);

/// <summary>A lock held by a thread for a while.</summary>
internal sealed record LaneHold(int Lane, string Lock, double From, double To);

/// <summary>Who has a lock from a moment on (-1: nobody), and who waits for it.</summary>
internal sealed record LaneLock(double At, string Lock, int Owner, IReadOnlyList<int> Queue);

/// <summary>A shared value from a moment on.</summary>
internal sealed record LaneValue(double At, string Name, double Value, int By);

/// <summary>A thread writes what it worked out from an old value: what the other wrote in between is lost.</summary>
internal sealed record LaneClash(double At, int Lane, int Other, string Name, double Read, double Wrote, double Over, double OtherAt);

/// <summary>Two threads use the same value, at least one of them writes it, and no lock keeps them apart.</summary>
internal sealed record LaneRace(double At, int Lane, int Other, string Name);

/// <summary>A circle of threads: each waits for a lock that the next one holds.</summary>
internal sealed record LaneCircle(double At, IReadOnlyList<(int Lane, string Lock)> Waits);

internal sealed record ThreadRun(IReadOnlyList<LaneBlock> Blocks, IReadOnlyList<LaneHold> Holds, IReadOnlyList<LaneLock> Locks, IReadOnlyList<LaneValue> Values, IReadOnlyList<LaneClash> Clashes, IReadOnlyList<LaneRace> Races, LaneCircle? Circle, double Total)
{
    public double Last(string name) => Values.Last(v => NetworkFamily.Same(v.Name, name)).Value;
}

/// <summary>Threads that run at the same time: who gets a lock, who waits, which value is written over, and when they wait for each other for ever.</summary>
internal static class LaneThreads
{
    private static readonly string[] Known = { "work 2", "sleep 2", "read count", "add 1", "write count", "lock key", "unlock key", "wait B" };

    /// <summary>One step as it is written: "work 3", "read count", "add 1", "lock key", "wait B"; words after a colon are shown instead.</summary>
    public static (LaneDo? Do, string? Problem) Read(string text)
    {
        string rest = text.Trim();
        string? label = null;
        if (rest.IndexOf(": ", StringComparison.Ordinal) is > 0 and var colon) (rest, label) = (rest[..colon].Trim(), rest[(colon + 2)..].Trim());
        var parts = rest.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        string verb = parts.Length > 0 ? parts[0].ToLowerInvariant() : "", what = parts.Length > 1 ? parts[1] : "";
        bool number = double.TryParse(what.Replace(" ", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out double n);
        LaneDo? done = verb switch
        {
            "work" when what.Length == 0 => new(LaneAct.Work, "", 1, 0, label),
            "work" when number && n > 0 => new(LaneAct.Work, "", n, 0, label),
            "sleep" or "pause" when what.Length == 0 => new(LaneAct.Sleep, "", 1, 0, label),
            "sleep" or "pause" when number && n > 0 => new(LaneAct.Sleep, "", n, 0, label),
            "add" when number => new(LaneAct.Add, "", 1, n, label),
            "read" when what.Length > 0 => new(LaneAct.Read, what, 1, 0, label),
            "write" when what.Length > 0 => new(LaneAct.Write, what, 1, 0, label),
            "lock" when what.Length > 0 => new(LaneAct.Lock, what, 1, 0, label),
            "unlock" when what.Length > 0 => new(LaneAct.Unlock, what, 1, 0, label),
            "wait" or "join" when what.Length > 0 => new(LaneAct.Join, what.StartsWith("for ", StringComparison.OrdinalIgnoreCase) ? what[4..].Trim() : what, 0, 0, label),
            _ => null,
        };
        return done is null ? (null, $"\"{text}\" is not a step. Steps are written {string.Join(", ", Known.Select(k => $"\"{k}\""))}.") : (done, null);
    }

    public static string Number(double value, NumberStyle? style = null) => (style ?? NumberStyle.Plain).Write(value, Math.Abs(value - Math.Round(value)) < 1e-6 ? 0 : Math.Abs(value * 10 - Math.Round(value * 10)) < 1e-6 ? 1 : 2);

    /// <summary>
    /// Lets them all run. A value is read at the start of a step and written at its end; a lock is free again when the
    /// unlocking is done, and goes to the one who has waited longest. Of what happens at one moment, ends come first.
    /// </summary>
    public static ThreadRun Run(IReadOnlyList<(double Start, IReadOnlyList<LaneDo> Steps)> lanes, IReadOnlyList<string> names, IReadOnlyDictionary<string, double> values, NumberStyle? numbers = null)
    {
        string Number(double value) => LaneThreads.Number(value, numbers);
        int count = lanes.Count, turn = 0;
        var blocks = new List<LaneBlock>();
        var holds = new List<LaneHold>();
        var locks = new List<LaneLock>();
        var written = values.Select(v => new LaneValue(0, v.Key, v.Value, -1)).ToList();
        var clashes = new List<LaneClash>();
        var now = values.ToDictionary(v => v.Key, v => v.Value, StringComparer.OrdinalIgnoreCase);
        var owner = new Dictionary<string, (int Lane, double Since)>(StringComparer.OrdinalIgnoreCase);
        var queue = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
        var (step, own, since, wants) = (new int[count], new double[count], new double[count], new string?[count]);
        var ended = Enumerable.Repeat(double.NaN, count).ToArray();
        var seen = Enumerable.Range(0, count).Select(_ => new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase)).ToArray();
        var events = new PriorityQueue<Action, (double At, int Phase, int Lane, int Turn)>();
        void At(double at, int phase, int lane, Action what) => events.Enqueue(what, (at, phase, lane, turn++));
        List<int> Queue(string key) => queue.TryGetValue(key, out var q) ? q : queue[key] = new();
        void Told(double at, string key) => locks.Add(new LaneLock(at, key, owner.TryGetValue(key, out var o) ? o.Lane : -1, Queue(key).ToList()));

        void Block(int lane, double at, LaneDo d, string kind, string text)
        {
            if (d.Takes > 0) blocks.Add(new LaneBlock(lane, at, at + d.Takes, kind, d.Label ?? text, step[lane]));
            step[lane]++;
            At(at + d.Takes, 1, lane, () => Next(lane, at + d.Takes));
        }

        void Take(int lane, string key, double at)
        {
            if (at > since[lane] + 1e-9 && wants[lane] is not null) blocks.Add(new LaneBlock(lane, since[lane], at, "wait", "waits for " + key, step[lane]));
            wants[lane] = null;
            owner[key] = (lane, at);
            Told(at, key);
            Block(lane, at, lanes[lane].Steps[step[lane]], "lock", "lock " + key);
        }

        void Next(int lane, double at)
        {
            if (step[lane] >= lanes[lane].Steps.Count)
            {
                ended[lane] = at;
                for (int i = 0; i < count; i++)
                    if (wants[i] == "" && NetworkFamily.Same(lanes[i].Steps[step[i]].What, names[lane]))
                    {
                        int waiting = i;
                        blocks.Add(new LaneBlock(i, since[i], at, "wait", "waits for " + names[lane], step[i]));
                        (wants[i], step[i]) = (null, step[i] + 1);
                        At(at, 1, i, () => Next(waiting, at));
                    }
                return;
            }
            var d = lanes[lane].Steps[step[lane]];
            switch (d.Act)
            {
                case LaneAct.Work: Block(lane, at, d, "work", "works"); break;
                case LaneAct.Sleep: Block(lane, at, d, "sleep", "sleeps"); break;
                case LaneAct.Read:
                    own[lane] = now.GetValueOrDefault(d.What);
                    seen[lane][d.What] = at;
                    Block(lane, at, d, "read", "read " + Number(own[lane]));
                    break;
                case LaneAct.Add:
                    own[lane] += d.Amount;
                    Block(lane, at, d, "add", $"{(d.Amount < 0 ? "\u2212" : "+")}{Number(Math.Abs(d.Amount))} = {Number(own[lane])}");
                    break;
                case LaneAct.Write:
                    double value = own[lane], end = at + d.Takes;
                    At(end, 0, lane, () =>
                    {
                        // Built on a value that someone else has changed since: that change is gone.
                        if (seen[lane].TryGetValue(d.What, out double read) && written.LastOrDefault(w => NetworkFamily.Same(w.Name, d.What) && w.By >= 0 && w.By != lane && w.At > read + 1e-9) is { } other)
                            clashes.Add(new LaneClash(end, lane, other.By, other.Name, written.Last(w => NetworkFamily.Same(w.Name, d.What) && w.At <= read + 1e-9).Value, value, now[d.What], other.At));
                        now[d.What] = value;
                        written.Add(new LaneValue(end, d.What, value, lane));
                    });
                    Block(lane, at, d, "write", "write " + Number(value));
                    break;
                case LaneAct.Lock:
                    since[lane] = at;
                    if (!owner.ContainsKey(d.What)) Take(lane, d.What, at);
                    else { wants[lane] = d.What; Queue(d.What).Add(lane); Told(at, d.What); }
                    break;
                case LaneAct.Unlock:
                    At(at + d.Takes, 0, lane, () =>
                    {
                        double free = at + d.Takes;
                        if (!owner.Remove(d.What, out var held)) return;
                        holds.Add(new LaneHold(held.Lane, d.What, held.Since, free));
                        var line = Queue(d.What);
                        if (line.Count == 0) { Told(free, d.What); return; }
                        int first = line[0];
                        line.RemoveAt(0);
                        Take(first, d.What, free);
                    });
                    Block(lane, at, d, "unlock", "unlock " + d.What);
                    break;
                default:
                    int other = Enumerable.Range(0, count).First(i => NetworkFamily.Same(names[i], d.What));
                    since[lane] = at;
                    if (double.IsNaN(ended[other])) wants[lane] = "";
                    else { step[lane]++; At(at, 1, lane, () => Next(lane, at)); }
                    break;
            }
        }

        for (int i = 0; i < count; i++) { int lane = i; At(lanes[i].Start, 1, i, () => Next(lane, lanes[lane].Start)); }
        while (events.TryDequeue(out var what, out _)) what();

        // Whoever still waits now waits for ever. A circle: from one to the one that has what it wants, and round again.
        double total = blocks.Select(b => b.To).DefaultIfEmpty(1).Max();
        LaneCircle? circle = null;
        int For(int lane) => wants[lane] is { } key ? key.Length == 0 ? Enumerable.Range(0, count).First(i => NetworkFamily.Same(names[i], lanes[lane].Steps[step[lane]].What)) : owner[key].Lane : -1;
        for (int i = 0; i < count && circle is null; i++)
        {
            var path = new List<int>();
            for (int at = i; at >= 0 && circle is null; at = For(at))
            {
                int again = path.IndexOf(at);
                if (again >= 0) circle = new LaneCircle(path.Skip(again).Max(l => since[l]), path.Skip(again).Select(l => (l, wants[l]!)).ToList());
                path.Add(at);
            }
        }
        if (wants.Any(w => w is not null))
        {
            total = Math.Max(total, wants.Select((w, i) => w is null ? 0 : since[i]).Max() + 2);
            for (int i = 0; i < count; i++) if (wants[i] is { } key) blocks.Add(new LaneBlock(i, since[i], total, "stuck", "waits for " + (key.Length == 0 ? lanes[i].Steps[step[i]].What : key), step[i]));
            foreach (var (key, held) in owner) holds.Add(new LaneHold(held.Lane, key, held.Since, total));
        }
        else foreach (var (key, held) in owner) holds.Add(new LaneHold(held.Lane, key, held.Since, total));
        return new ThreadRun(blocks.OrderBy(b => b.From).ThenBy(b => b.Lane).ToList(), holds.OrderBy(h => h.From).ToList(), locks, written, clashes, Races(lanes, names, blocks, holds), circle, total);
    }

    /// <summary>
    /// Uses of one value by two threads that nothing keeps apart: they hold no lock in common, and neither has waited for the
    /// other to end. They count also when the times happen to work out well, because another time they may not.
    /// </summary>
    private static List<LaneRace> Races(IReadOnlyList<(double Start, IReadOnlyList<LaneDo> Steps)> lanes, IReadOnlyList<string> names, IReadOnlyList<LaneBlock> blocks, IReadOnlyList<LaneHold> holds)
    {
        var uses = blocks.Where(b => b.Kind is "read" or "write").Select(b => (Block: b, Name: lanes[b.Lane].Steps[b.Step].What,
            Locks: holds.Where(h => h.Lane == b.Lane && h.From <= b.From + 1e-9 && h.To >= b.To - 1e-9).Select(h => h.Lock).ToHashSet(StringComparer.OrdinalIgnoreCase))).OrderBy(u => u.Block.From).ToList();
        // Has this thread, by this step, waited for the end of the other one?
        bool After(int lane, int step, int other, int deep = 0) => deep < lanes.Count && lanes[lane].Steps.Take(step).Any(d => d.Act == LaneAct.Join
            && Enumerable.Range(0, lanes.Count).FirstOrDefault(i => NetworkFamily.Same(names[i], d.What), -1) is >= 0 and var on && (on == other || After(on, lanes[on].Steps.Count, other, deep + 1)));
        var races = new List<LaneRace>();
        for (int j = 0; j < uses.Count; j++)
            for (int i = 0; i < j; i++)
            {
                var (a, b) = (uses[i], uses[j]);
                if (a.Block.Lane == b.Block.Lane || !NetworkFamily.Same(a.Name, b.Name) || a.Block.Kind == "read" && b.Block.Kind == "read" || a.Locks.Overlaps(b.Locks)) continue;
                if (After(b.Block.Lane, b.Block.Step, a.Block.Lane) || After(a.Block.Lane, a.Block.Step, b.Block.Lane)) continue;
                if (!races.Any(r => NetworkFamily.Same(r.Name, a.Name) && (r.Lane, r.Other) is var pair && (pair == (b.Block.Lane, a.Block.Lane) || pair == (a.Block.Lane, b.Block.Lane)))) races.Add(new LaneRace(b.Block.From, b.Block.Lane, a.Block.Lane, a.Name));
            }
        return races.OrderBy(r => r.At).ToList();
    }

    /// <summary>What the values come to when the threads run one after the other, so that none can get in the way of another.</summary>
    public static IReadOnlyDictionary<string, double> InTurn(IReadOnlyList<(double Start, IReadOnlyList<LaneDo> Steps)> lanes, IReadOnlyDictionary<string, double> values)
    {
        var now = values.ToDictionary(v => v.Key, v => v.Value, StringComparer.OrdinalIgnoreCase);
        foreach (var (_, steps) in lanes)
        {
            double own = 0;
            foreach (var d in steps)
                if (d.Act == LaneAct.Read) own = now.GetValueOrDefault(d.What);
                else if (d.Act == LaneAct.Add) own += d.Amount;
                else if (d.Act == LaneAct.Write) now[d.What] = own;
        }
        return now;
    }

    /// <summary>
    /// The same threads, mended. After a circle: every thread takes its locks in one order, the one in which they are first
    /// named. After a clash: a lock is held from the first use of the value to the last.
    /// </summary>
    public static IReadOnlyList<(double Start, IReadOnlyList<LaneDo> Steps)> Mended(IReadOnlyList<(double Start, IReadOnlyList<LaneDo> Steps)> lanes, ThreadRun run, string? key)
    {
        if (run.Circle is not null)
        {
            var order = lanes.SelectMany(l => l.Steps).Where(d => d.Act == LaneAct.Lock).Select(d => d.What.ToLowerInvariant()).Distinct().ToList();
            return lanes.Select(l =>
            {
                var sorted = new Queue<LaneDo>(l.Steps.Where(d => d.Act == LaneAct.Lock).OrderBy(d => order.IndexOf(d.What.ToLowerInvariant())));
                return (l.Start, (IReadOnlyList<LaneDo>)l.Steps.Select(d => d.Act == LaneAct.Lock ? sorted.Dequeue() : d).ToList());
            }).ToList();
        }
        var shared = run.Clashes.Select(c => c.Name.ToLowerInvariant()).Concat(run.Races.Select(r => r.Name.ToLowerInvariant())).ToHashSet();
        string name = key ?? "key";
        return lanes.Select(l =>
        {
            bool Uses(LaneDo d) => d.Act is LaneAct.Read or LaneAct.Write && shared.Contains(d.What.ToLowerInvariant());
            int first = l.Steps.ToList().FindIndex(Uses), last = l.Steps.ToList().FindLastIndex(Uses);
            if (first < 0) return l;
            var steps = l.Steps.ToList();
            steps.Insert(last + 1, new LaneDo(LaneAct.Unlock, name, 1, 0, null));
            steps.Insert(first, new LaneDo(LaneAct.Lock, name, 1, 0, null));
            return (l.Start, (IReadOnlyList<LaneDo>)steps);
        }).ToList();
    }
}
