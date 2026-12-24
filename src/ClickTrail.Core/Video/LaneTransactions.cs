using System.Globalization;
using System.Text.RegularExpressions;

namespace ClickTrail.Core.Video;

internal enum TransactionAct { Begin, Read, Write, Count, Insert, Delete, Commit, Undo, Fail, Pause }

/// <summary>One step of a transaction. A write sets a value ("write Anna = 70") or changes the one that was read ("write Anna - 30").</summary>
internal sealed record TransactionDo(TransactionAct Act, string Row, double? Value, double Change, double Takes);

/// <summary>What is wrong with what someone sees or does: "dirty", "changed", "phantom" or "lost", with words for it.</summary>
internal sealed record TransactionFault(double At, int Lane, string Kind, string Row, string Says, int Block);

/// <summary>The table from a moment on: what is there for good, and what someone has changed but not yet confirmed.</summary>
internal sealed record TransactionTable(double At, IReadOnlyDictionary<string, double> Rows, IReadOnlyDictionary<string, (double? Value, int By)> Open);

/// <summary>How a transaction ends: "commit", "undo" (by itself), "fail", or "refused" by the database, with the reason.</summary>
internal sealed record TransactionEnd(int Lane, double Begins, double Ends, string How, string? Why);

internal sealed record TransactionRun(IReadOnlyList<LaneBlock> Blocks, IReadOnlyList<TransactionFault> Faults, IReadOnlyList<TransactionTable> Tables, IReadOnlyList<TransactionEnd> Ends, double Total);

/// <summary>
/// Transactions of several users at the same time, at one of the usual levels of isolation. What each of them reads, who has
/// to wait, and what is undone follows from the locks (or the kept versions) of that level.
/// </summary>
internal static partial class LaneTransactions
{
    public static readonly IReadOnlyList<string> Levels = new[] { "read uncommitted", "read committed", "repeatable read", "serializable", "snapshot" };

    [GeneratedRegex(@"^(?:write|set)\s+(?<row>.+?)\s*(?:(?<sign>[=+\-\u2212])\s*(?<n>\d+(?:\.\d+)?))$", RegexOptions.IgnoreCase)]
    private static partial Regex Writes();
    [GeneratedRegex(@"^insert\s+(?<row>.+?)\s*(?:=\s*)?(?<n>-?\d+(?:\.\d+)?)$", RegexOptions.IgnoreCase)]
    private static partial Regex Inserts();
    [GeneratedRegex(@"^(?<verb>read|delete)\s+(?<row>.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex Reads();
    [GeneratedRegex(@"^(?:pause|sleep|work)(?:\s+(?<n>\d+(?:\.\d+)?))?$", RegexOptions.IgnoreCase)]
    private static partial Regex Pauses();

    public static (TransactionDo? Do, string? Problem) Read(string text)
    {
        string t = text.Trim();
        double N(Match m) => double.Parse(m.Groups["n"].Value, CultureInfo.InvariantCulture);
        if (t.Length == 0) return (new TransactionDo(TransactionAct.Pause, "", null, 0, 1), null);
        if (Writes().Match(t) is { Success: true } w)
            return (w.Groups["sign"].Value == "=" ? new TransactionDo(TransactionAct.Write, w.Groups["row"].Value, N(w), 0, 1) : new TransactionDo(TransactionAct.Write, w.Groups["row"].Value, null, w.Groups["sign"].Value == "+" ? N(w) : -N(w), 1), null);
        if (Inserts().Match(t) is { Success: true } i) return (new TransactionDo(TransactionAct.Insert, i.Groups["row"].Value.Trim(), N(i), 0, 1), null);
        if (Reads().Match(t) is { Success: true } r) return (new TransactionDo(NetworkFamily.Same(r.Groups["verb"].Value, "read") ? TransactionAct.Read : TransactionAct.Delete, r.Groups["row"].Value.Trim(), null, 0, 1), null);
        if (Pauses().Match(t) is { Success: true } p) return (new TransactionDo(TransactionAct.Pause, "", null, 0, p.Groups["n"].Success ? N(p) : 1), null);
        return t.ToLowerInvariant() switch
        {
            "begin" => (new TransactionDo(TransactionAct.Begin, "", null, 0, 1), null), "count" => (new TransactionDo(TransactionAct.Count, "", null, 0, 1), null),
            "commit" => (new TransactionDo(TransactionAct.Commit, "", null, 0, 1), null), "undo" or "rollback" => (new TransactionDo(TransactionAct.Undo, "", null, 0, 1), null),
            "fail" => (new TransactionDo(TransactionAct.Fail, "", null, 0, 1), null),
            _ => (null, $"\"{text}\" is not a step. Steps are written \"begin\", \"read Anna\", \"write Anna - 30\", \"write Anna = 70\", \"count\", \"insert Carl 20\", \"delete Carl\", \"pause\", \"commit\", \"undo\" or \"fail\"."),
        };
    }

    private sealed class User
    {
        public int Step;
        public double Begins = double.NaN, Since = double.NaN;
        public bool Ended, Blocked;
        public Dictionary<string, double?> Mine { get; } = new(StringComparer.OrdinalIgnoreCase);
        /// <summary>What it has read: the value, the version it had, and when.</summary>
        public Dictionary<string, (double Value, int Version)> Seen { get; } = new(StringComparer.OrdinalIgnoreCase);
        public int? Counted;
        public Dictionary<string, (double Value, int Version)>? Picture;
    }

    /// <param name="versions">A read does not wait for one who is changing the row: it gets the last value that was confirmed.</param>
    public static TransactionRun Run(IReadOnlyList<(double Start, IReadOnlyList<TransactionDo> Steps)> users, IReadOnlyList<string> names, IReadOnlyDictionary<string, double> rows, string level, bool versions = false, NumberStyle? numbers = null)
    {
        int count = users.Count, turn = 0;
        bool dirty = level == "read uncommitted", keeps = level is "repeatable read" or "serializable", whole = level == "serializable", picture = level == "snapshot";
        // The table as it is for good: each row's value and the number of its version.
        var good = rows.ToDictionary(r => r.Key, r => (Value: r.Value, Version: 0), StringComparer.OrdinalIgnoreCase);
        var spelled = rows.Keys.ToDictionary(k => k, k => k, StringComparer.OrdinalIgnoreCase);
        var version = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var writer = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var readers = new Dictionary<string, HashSet<int>>(StringComparer.OrdinalIgnoreCase);
        var counters = new HashSet<int>();
        var state = Enumerable.Range(0, count).Select(_ => new User()).ToArray();
        var blocks = new List<LaneBlock>();
        var faults = new List<TransactionFault>();
        var tables = new List<TransactionTable>();
        var ends = new List<TransactionEnd>();
        var events = new PriorityQueue<Action, (double At, int Phase, int Lane, int Turn)>();
        void At(double at, int phase, int lane, Action what) => events.Enqueue(what, (at, phase, lane, turn++));
        string N(double v) => LaneThreads.Number(v, numbers);
        string Row(string row) => spelled.GetValueOrDefault(row, row);

        void Told(double at) => tables.Add(new TransactionTable(at, good.ToDictionary(g => Row(g.Key), g => g.Value.Value),
            writer.Where(w => state[w.Value].Mine.ContainsKey(w.Key)).ToDictionary(w => Row(w.Key), w => (state[w.Value].Mine[w.Key], w.Value))));

        // Who stands in the way of this step, by the rules of the level.
        IEnumerable<int> InTheWay(int me, TransactionDo d)
        {
            if (d.Act == TransactionAct.Read && !dirty && !picture && !versions && writer.TryGetValue(d.Row, out int by) && by != me) yield return by;
            if (d.Act == TransactionAct.Count && !dirty && !picture && !versions)
                foreach (int other in writer.Values.Where(w => w != me).Distinct()) yield return other;
            if (d.Act is TransactionAct.Write or TransactionAct.Insert or TransactionAct.Delete)
            {
                if (writer.TryGetValue(d.Row, out int holder) && holder != me) yield return holder;
                if (readers.TryGetValue(d.Row, out var held)) foreach (int r in held.Where(r => r != me)) yield return r;
                if (whole) foreach (int c in counters.Where(c => c != me)) yield return c;
            }
        }

        void Block(int me, double at, TransactionDo d, string kind, string text)
        {
            blocks.Add(new LaneBlock(me, at, at + d.Takes, kind, text, state[me].Step));
            state[me].Step++;
            At(at + d.Takes, 1, me, () => Next(me, at + d.Takes));
        }

        void End(int me, double at, string how, string? why)
        {
            var user = state[me];
            if (how == "commit")
                foreach (var (row, value) in user.Mine)
                {
                    version[row] = version.GetValueOrDefault(row) + 1;
                    if (value is { } v) good[row] = (v, version[row]); else good.Remove(row);
                }
            user.Mine.Clear();
            user.Ended = true;
            foreach (var row in writer.Where(w => w.Value == me).Select(w => w.Key).ToList()) writer.Remove(row);
            foreach (var held in readers.Values) held.Remove(me);
            counters.Remove(me);
            ends.Add(new TransactionEnd(me, user.Begins, at, how, why));
            Told(at);
            // Those who waited try again, the one who has waited longest first.
            foreach (int other in Enumerable.Range(0, count).Where(i => state[i].Blocked).OrderBy(i => state[i].Since).ToList()) Try(other, at);
        }

        bool Circle(int me, TransactionDo d)
        {
            var seen = new HashSet<int>();
            bool Reaches(int from, TransactionDo step) => InTheWay(from, step).Any(o => o == me || seen.Add(o) && state[o].Blocked && Reaches(o, users[o].Steps[state[o].Step]));
            return Reaches(me, d);
        }

        void Refuse(int me, double at, string why)
        {
            blocks.Add(new LaneBlock(me, at, at + 1, "refused", "undone", state[me].Step));
            state[me].Step = users[me].Steps.Count;
            At(at + 1, 0, me, () => End(me, at + 1, "refused", why));
        }

        void Try(int me, double at)
        {
            var user = state[me];
            var d = users[me].Steps[user.Step];
            var against = InTheWay(me, d).Distinct().ToList();
            if (against.Count > 0)
            {
                if (user.Blocked) return;
                (user.Blocked, user.Since) = (true, at);
                if (!Circle(me, d)) return;
                // Each waits for the other: the database undoes the one that closed the circle.
                user.Blocked = false;
                Refuse(me, at, "each waited for the other");
                return;
            }
            if (user.Blocked)
            {
                user.Blocked = false;
                if (at > user.Since + 1e-9) blocks.Add(new LaneBlock(me, user.Since, at, "wait", "waits", user.Step));
            }
            Do(me, d, at);
        }

        void Next(int me, double at)
        {
            var user = state[me];
            if (user.Ended || user.Step >= users[me].Steps.Count) return;
            var d = users[me].Steps[user.Step];
            if (d.Act == TransactionAct.Pause) { user.Step++; At(at + d.Takes, 1, me, () => Next(me, at + d.Takes)); return; }
            if (double.IsNaN(user.Begins)) user.Begins = at;
            if (picture && d.Act != TransactionAct.Begin) user.Picture ??= new(good, StringComparer.OrdinalIgnoreCase);
            Try(me, at);
        }

        void Fault(int me, double at, string kind, string row, string says) => faults.Add(new TransactionFault(at, me, kind, row, says, blocks.Count));

        void Do(int me, TransactionDo d, double at)
        {
            var user = state[me];
            switch (d.Act)
            {
                case TransactionAct.Begin: Block(me, at, d, "begin", "begin"); break;
                case TransactionAct.Read:
                {
                    double? value;
                    int seenVersion = version.GetValueOrDefault(d.Row);
                    if (user.Mine.TryGetValue(d.Row, out var mine)) value = mine;
                    else if (dirty && writer.TryGetValue(d.Row, out int by))
                    {
                        value = state[by].Mine.TryGetValue(d.Row, out var open) ? open : good.TryGetValue(d.Row, out var g0) ? g0.Value : null;
                        Fault(me, at, "dirty", Row(d.Row), $"{names[by]} has not confirmed this yet");
                        seenVersion++;
                    }
                    else if (picture) { value = user.Picture!.TryGetValue(d.Row, out var p) ? p.Value : null; seenVersion = user.Picture.TryGetValue(d.Row, out var q) ? q.Version : 0; }
                    else value = good.TryGetValue(d.Row, out var g) ? g.Value : null;
                    if (!user.Mine.ContainsKey(d.Row) && user.Seen.TryGetValue(d.Row, out var before) && value is { } now && Math.Abs(before.Value - now) > 1e-9)
                        Fault(me, at, "changed", Row(d.Row), $"it was {N(before.Value)} a moment ago");
                    if (value is { } v && !user.Mine.ContainsKey(d.Row)) user.Seen[d.Row] = (v, seenVersion);
                    if (keeps) (readers.TryGetValue(d.Row, out var held) ? held : readers[d.Row] = new()).Add(me);
                    Block(me, at, d, "read", value is { } r ? $"{Row(d.Row)}: {N(r)}" : $"{Row(d.Row)}: none");
                    break;
                }
                case TransactionAct.Count:
                {
                    var there = (picture ? user.Picture!.Keys : (IEnumerable<string>)good.Keys).ToHashSet(StringComparer.OrdinalIgnoreCase);
                    foreach (var (row, value) in user.Mine) if (value is null) there.Remove(row); else there.Add(row);
                    if (dirty) foreach (var (row, by) in writer.Where(w => w.Value != me)) if (state[by].Mine.TryGetValue(row, out var open)) if (open is null) there.Remove(row); else there.Add(row);
                    if (user.Counted is { } was && was != there.Count) Fault(me, at, "phantom", "", $"there were {was} a moment ago");
                    user.Counted = there.Count;
                    if (whole) counters.Add(me);
                    Block(me, at, d, "read", $"counts {there.Count}");
                    break;
                }
                case TransactionAct.Write:
                case TransactionAct.Insert:
                case TransactionAct.Delete:
                {
                    spelled.TryAdd(d.Row, d.Row);
                    int newest = version.GetValueOrDefault(d.Row);
                    if (picture && newest > (user.Picture!.TryGetValue(d.Row, out var p) ? p.Version : 0)) { Refuse(me, at, $"{Row(d.Row)} was changed since it began"); break; }
                    bool built = false;
                    double from = user.Mine.TryGetValue(d.Row, out var mine) && mine is { } m ? m : user.Seen.TryGetValue(d.Row, out var seen) ? seen.Value : good.TryGetValue(d.Row, out var g) ? g.Value : 0;
                    if (d.Act == TransactionAct.Write && d.Value is null && !user.Mine.ContainsKey(d.Row) && user.Seen.TryGetValue(d.Row, out var old)) built = newest > old.Version;
                    double? value = d.Act == TransactionAct.Delete ? null : d.Value ?? from + d.Change;
                    writer[d.Row] = me;
                    if (built) Fault(me, at, "lost", Row(d.Row), $"built on {N(from)}, but it is {(good.TryGetValue(d.Row, out var there) ? N(there.Value) : "gone")} by now");
                    At(at + d.Takes, 0, me, () => { if (!user.Ended) { user.Mine[d.Row] = value; Told(at + d.Takes); } });
                    Block(me, at, d, "write", d.Act switch { TransactionAct.Delete => $"deletes {Row(d.Row)}", TransactionAct.Insert => $"adds {Row(d.Row)}: {N(value!.Value)}", _ => $"{Row(d.Row)} = {N(value!.Value)}" });
                    break;
                }
                default:
                    string how = d.Act switch { TransactionAct.Commit => "commit", TransactionAct.Undo => "undo", _ => "fail" };
                    At(at + d.Takes, 0, me, () => End(me, at + d.Takes, how, null));
                    Block(me, at, d, how, how == "commit" ? "commit" : how == "undo" ? "undo" : "fails");
                    break;
            }
        }

        Told(0);
        for (int i = 0; i < count; i++) { int me = i; At(users[i].Start, 1, i, () => Next(me, users[me].Start)); }
        while (events.TryDequeue(out var what, out _)) what();
        double total = blocks.Select(b => b.To).DefaultIfEmpty(1).Max();
        return new TransactionRun(blocks.OrderBy(b => b.From).ThenBy(b => b.Lane).ToList(), faults, tables, ends, total);
    }
}
