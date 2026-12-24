namespace ClickTrail.Core.Video;

public sealed partial class LanesFamily
{
    /// <summary>What each level does, in a few words, and what can still go wrong there.</summary>
    internal static readonly IReadOnlyList<(string Level, string Name, string Does, string Versions, bool Dirty, bool Changed, bool Phantom, bool Lost)> TransactionLevels = new[]
    {
        ("read uncommitted", "Read uncommitted", "A read sees changes that are not confirmed yet.", "", true, true, true, true),
        ("read committed", "Read committed", "A read sees only what is confirmed, and waits for it.", "A read sees the last confirmed value, and never waits.", false, true, true, true),
        ("repeatable read", "Repeatable read", "What has been read stays locked until the end.", "", false, false, true, false),
        ("serializable", "Serializable", "As if one came after the other: new rows wait too.", "", false, false, false, false),
        ("snapshot", "Snapshot", "Everyone sees the table as it was when they began.", "", false, false, false, false),
    };

    private static string LevelOf(LaneStore t) => t.Level.Trim().ToLowerInvariant().Replace('-', ' ').Replace('_', ' ');

    private static (LaneStory Story, TransactionRun Run) TransactionStory(Lanes l, NumberStyle numbers)
    {
        var t = l.Transactions!;
        var run = LaneTransactions.Run(t.Users.Select(u => (u.Start, (IReadOnlyList<TransactionDo>)u.Does.Select(d => LaneTransactions.Read(d).Do!).ToList())).ToList(), t.Users.Select(u => u.Name.Trim()).ToList(), t.Rows, LevelOf(t), t.Versions, numbers);
        double End(TransactionFault f) => run.Blocks.First(b => b.Lane == f.Lane && Math.Abs(b.From - f.At) < 1e-9 && b.Kind is "read" or "write").To;
        var holds = run.Faults.Select(f => (End(f), 1.9)).Concat(run.Ends.Where(e => e.How == "refused").Select(e => (e.Ends, 1.6))).GroupBy(h => h.Item1).Select(g => g.First()).ToList();
        string name = TransactionLevels.First(x => x.Level == LevelOf(t)).Name;
        var story = new LaneStory("all", name, LaneStory.Through(run.Total, Math.Clamp(14 / run.Total, 0.55, 1.25), holds), Array.Empty<(string, double)>());
        var stops = run.Faults.Select(f => (f.Kind, story.PlaceOf(End(f)))).Concat(run.Ends.Select(e => (e.How is "commit" or "refused" ? e.How : "undo", story.PlaceOf(e.Ends)))).Concat(run.Blocks.Where(b => b.Kind == "wait").Select(b => ("wait", story.PlaceOf(b.From))));
        return (story with { Stops = stops.ToList() }, run);
    }

    private static IEnumerable<string> TransactionProblems(Lanes l)
    {
        var t = l.Transactions!;
        var problems = new List<string>();
        if (t.Rows.Count == 0) problems.Add("the transactions need a table: \"rows\": { \"Anna\": 100, \"Ben\": 50 }.");
        if (t.Rows.Count > 4) problems.Add($"{t.Rows.Count} rows are more than can be followed: show at most 4.");
        var known = LaneTransactions.Levels;
        if (!known.Contains(LevelOf(t))) problems.Add($"\"{t.Level}\" is not a level: write {string.Join(", ", known.Select(k => $"\"{k}\""))}{(UnknownNames.Nearest(t.Level, known) is { } near ? $" (did you mean \"{near}\"?)" : "")}.");
        else if (t.Versions && LevelOf(t) != "read committed") problems.Add("\"versions\" goes with the level \"read committed\"; for a whole picture of the table use the level \"snapshot\".");
        if (t.Users.Count == 0) problems.Add("the transactions need \"users\": [{ \"name\": \"Ann\", \"does\": [\"begin\", \"write Anna - 30\", \"commit\"] }].");
        problems.AddRange(NameProblems(t.Users.Select(u => u.Name).ToList(), "users", 3));
        var added = new HashSet<string>(t.Rows.Keys, StringComparer.OrdinalIgnoreCase);
        foreach (var d in t.Users.SelectMany(u => u.Does).Select(d => LaneTransactions.Read(d).Do)) if (d?.Act == TransactionAct.Insert) added.Add(d.Row);
        foreach (var u in t.Users)
        {
            string at = $"user \"{u.Name}\": ";
            if (u.Start < 0) problems.Add(at + "\"start\" cannot be below 0.");
            var steps = u.Does.Select(LaneTransactions.Read).ToList();
            for (int i = 0; i < steps.Count; i++)
            {
                if (steps[i].Do is not { } d) { problems.Add($"{at}step {i + 1}: {steps[i].Problem}"); continue; }
                if (d.Act is TransactionAct.Read or TransactionAct.Write or TransactionAct.Delete && !added.Contains(d.Row))
                    problems.Add($"{at}step {i + 1}: there is no row \"{d.Row}\"{(UnknownNames.Nearest(d.Row, added.ToList()) is { } row ? $" (did you mean \"{row}\"?)" : "")}: write it in \"rows\".");
                if (d.Act == TransactionAct.Insert && t.Rows.Keys.Any(r => NetworkFamily.Same(r, d.Row))) problems.Add($"{at}step {i + 1}: \"{d.Row}\" is in the table already: change it with \"write {d.Row} = {LaneThreads.Number(d.Value ?? 0)}\".");
            }
            if (steps.Any(s => s.Do is null)) continue;
            var acts = steps.Select(s => s.Do!.Act).Where(a => a != TransactionAct.Pause).ToList();
            bool Ends(TransactionAct a) => a is TransactionAct.Commit or TransactionAct.Undo or TransactionAct.Fail;
            if (acts.Count == 0 || acts[0] != TransactionAct.Begin) problems.Add(at + "a transaction starts with \"begin\".");
            else if (!Ends(acts[^1])) problems.Add(at + "a transaction ends with \"commit\", \"undo\" or \"fail\".");
            else if (acts.Count(a => a == TransactionAct.Begin) > 1 || acts.Count(Ends) > 1) problems.Add(at + "only one transaction for each user: \"begin\" once, and one end.");
        }
        if (added.Count > 5) problems.Add($"{added.Count} rows are more than can be followed: show at most 5.");
        if (problems.Count > 0) return problems;
        var total = TransactionStory(l, NumberStyle.Plain).Run.Total;
        if (total > 20) problems.Add($"all of it takes {LaneThreads.Number(total)} steps of time, more than can be read (20): leave steps out.");
        return problems;
    }

    /// <summary>One sentence for everything that is worth one, with its colour: what goes wrong, who is undone, who waits, what is there in the end.</summary>
    private static List<(double At, string Text, string Colour, int Weight)> Sayings(Lanes l, TransactionRun run, NumberStyle numbers)
    {
        var names = l.Transactions!.Users.Select(u => u.Name.Trim()).ToList();
        var says = new List<(double, string, string, int)>();
        LaneBlock Of(TransactionFault f) => run.Blocks.First(b => b.Lane == f.Lane && Math.Abs(b.From - f.At) < 1e-9 && b.Kind is "read" or "write");
        foreach (var f in run.Faults)
        {
            var b = Of(f);
            string got = b.Text.Split(' ')[^1], who = names[f.Lane];
            says.Add((f.At + 0.5, f.Kind switch
            {
                "dirty" => $"A dirty read: {who} sees {got}, but {f.Says}.",
                "changed" => $"The read has changed: {who} now sees {got}, and {f.Says}.",
                "phantom" => $"A phantom: {who} counts {got}, and {f.Says}.",
                _ => $"A lost update: {who} {f.Says}.",
            }, "bad", 3));
        }
        foreach (var e in run.Ends)
        {
            string who = names[e.Lane];
            if (e.How == "commit") says.Add((e.Ends, run.Blocks.Any(b => b.Lane == e.Lane && b.Kind == "write") ? $"{who} commits: all of it is in the table now." : $"{who} is done.", "good", run.Blocks.Any(b => b.Lane == e.Lane && b.Kind == "write") ? 1 : 0));
            else says.Add((e.How == "refused" ? e.Ends - 1 : e.Ends, e.How switch { "refused" => $"{who} is undone, all of it: {e.Why}.", "fail" => $"{who} fails halfway: all of it is undone.", _ => $"{who} takes it back: all of it is undone." }, "warn", 2));
        }
        foreach (var b in run.Blocks.Where(b => b.Kind == "wait")) says.Add((b.From, $"{names[b.Lane]} has to wait{(names.Count == 2 ? $" for {names[1 - b.Lane]}" : "")}.", "warn", 1));
        // What says less makes room for what says more at about the same time.
        return says.OrderBy(s => s.Item1).Where(s => !says.Any(o => o.Item4 > s.Item4 && Math.Abs(o.Item1 - s.Item1) < 1.3)).ToList();
    }

    private static string DescribeTransactions(Lanes l)
    {
        var (_, run) = TransactionStory(l, NumberStyle.Plain);
        var t = l.Transactions!;
        var level = TransactionLevels.First(x => x.Level == LevelOf(t));
        var says = Sayings(l, run, NumberStyle.Plain).Where(s => s.Weight > 0).Select(s => s.Text).Distinct();
        return $"{Listed(t.Users.Select(u => u.Name.Trim()).ToList())} work{(t.Users.Count == 1 ? "s" : "")} on the same table, at the level {level.Name.ToLowerInvariant()}. {string.Join(" ", says)} In the end the table holds {Listed(run.Tables[^1].Rows.Select(r => $"{r.Key} {LaneThreads.Number(r.Value)}").ToList())}.";
    }

    private ScenePlan PlanTransactions(Lanes l, PlanInput input)
    {
        var sheet = Sheet(input);
        bool tall = input.Tall;
        var numbers = input.Numbers;
        double W = sheet.Width, H = sheet.Height, bottom = H - (Noted(l) ? 98 : 16);
        var (story, run) = TransactionStory(l, numbers);
        var times = TimesOf(l, new[] { story }, input);
        var clock = times.Clocks[0];
        var t = l.Transactions!;
        var level = TransactionLevels.First(x => x.Level == LevelOf(t));
        var names = t.Users.Select(u => u.Name.Trim()).ToList();
        string N(double v) => LaneThreads.Number(v, numbers);
        var sounds = new List<(double, string)>();
        double end = times.End;

        // ---------------------------------------------------------------- the level, the lanes, the table
        var rows = run.Tables.SelectMany(x => x.Rows.Keys.Concat(x.Open.Keys)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        double rowHigh = tall ? 46 : 48, tableHigh = rowHigh * (rows.Count + 1), cardHigh = 176, verdictHigh = tall ? 78 : 56, titleHigh = 48;
        double stateHigh = tall ? tableHigh : Math.Max(tableHigh, cardHigh), free = bottom - titleHigh - verdictHigh - stateHigh - 14;
        double chartHigh = tall ? free : Math.Min(free, 76 + names.Count * 128.0), shift = (free - chartHigh) * 0.4;
        var title = sheet.Label(4, shift + 20, tall ? W - 8 : 460, level.Name, 30, "ink", "left", "bold");
        title.Name = "title";
        string does = t.Versions ? level.Versions : level.Does;
        if (!tall) sheet.Label(FigureKit.WidthOf(level.Name, 32) + 30, shift + 22, 1000, does, 25, "soft", "left").Name = "does";
        var chart = new LaneChart(sheet, clock, 4, shift + titleHigh, W - 8, chartHigh, names, run.Total, numbers, null, tall);
        double c0 = 13, c1 = chart.Room - 13;
        var blocks = new Dictionary<LaneBlock, (Figure? Bar, Figure? Words)>();
        foreach (var b in run.Blocks)
        {
            string colour = b.Kind switch { "read" => "info", "write" => "violet", "wait" => "warn", "commit" => "good", "undo" or "fail" or "refused" => "bad", _ => "line" };
            string text = b.Kind == "read" && b.Text.Contains(':') ? "read " + b.Text : b.Kind == "write" && b.Text.Contains('=') ? "write " + b.Text : b.Text;
            blocks[b] = chart.Block(b, c0, c1, text, b.Kind == "wait" ? "none" : b.Kind == "begin" ? "panel" : colour + "-soft", colour, "ink", b.Kind == "wait", tall ? 23 : 25);
        }
        foreach (var e in run.Ends)
        {
            // The box round a transaction: all of it, or nothing.
            var box = chart.Bar(e.Lane, e.Begins, e.Ends, 4, chart.Room - 4, "none", "soft", $"box {names[e.Lane]}", 3, -1);
            double at = clock.T(e.Ends);
            if (box is null) continue;
            box.Layer = -1;
            if (double.IsInfinity(at)) continue;
            bool kept = e.How == "commit";
            box.Paint(at, edge: kept ? "good" : "bad", thick: 5);
            sounds.Add((at, kept ? "ding" : "hit"));
            var p = chart.Place(e.Lane, e.Ends - 1, e.Ends, c0, c1);
            var sign = sheet.Icon(tall ? p.X + p.W / 2 - 20 : p.X + p.W / 2 - 16, tall ? p.Y : p.Y - p.H / 2 + 16, 24, kept ? "tick" : "cross", kept ? "good" : "bad").Show(at, "pop", 0.35);
            sign.On(chart.Frame).Layer = 5;
            if (!kept) foreach (var (b, (bar, words)) in blocks.Where(x => x.Key.Lane == e.Lane && x.Key.To <= e.Ends - 1 + 1e-9)) { bar?.Fade(at, 0.3); words?.Fade(at, 0.45); }
        }
        foreach (var f in run.Faults)
        {
            var found = blocks.FirstOrDefault(x => x.Key.Lane == f.Lane && Math.Abs(x.Key.From - f.At) < 1e-9 && x.Key.Kind is "read" or "write");
            double at = clock.T(f.At + 0.5);
            if (found.Value.Bar is not { } bar || double.IsInfinity(at)) continue;
            bar.Paint(at, "bad-soft", "bad", thick: 4).Light(at, at + 2);
            sounds.Add((at, "hit"));
        }

        // ---------------------------------------------------------------- the table, for good and not yet
        double stateTop = shift + titleHigh + chartHigh + verdictHigh + 8, tableWide = tall ? W - 8 : 860;
        var first = run.Tables[0];
        var table = sheet.Table(4, stateTop, tableWide, new[] { "Row", "In the table", "Not confirmed yet" }, rows.Select(r => (IReadOnlyList<string>)new[] { r, first.Rows.TryGetValue(r, out double v) ? N(v) : "", "" }).ToList(), rowHigh, 25, new[] { 1.0, 1.0, 1.4 });
        for (int i = 0; i < rows.Count; i++)
        {
            string row = rows[i];
            (table.Cells[i][0].Font, table.Cells[i][1].Font, table.Cells[i][1].Name, table.Cells[i][2].Name) = ("semibold", "code", $"row {row}", $"open {row}");
            table.Cells[i][2].Ink = "warn";
            bool there = first.Rows.ContainsKey(row);
            if (!there) table.Rows[i].Opacity = 0;
            (string good, string open) = (first.Rows.TryGetValue(row, out double g) ? N(g) : "", "");
            foreach (var now in run.Tables.Skip(1).GroupBy(x => Math.Round(x.At, 6)).Select(x => x.Last()))
            {
                double at = clock.T(now.At);
                if (double.IsInfinity(at)) break;
                string kept = now.Rows.TryGetValue(row, out double value) ? N(value) : "", waits = now.Open.TryGetValue(row, out var o) ? $"{(o.Value is { } x ? N(x) : "deleted")} ({names[o.By]})" : "";
                bool here = kept.Length + waits.Length > 0;
                if (here != there) { table.Rows[i].Fade(at, here ? 1 : 0); there = here; }
                if (kept != good) table.Cells[i][1].Say(at, kept).Pulse(at, 1.12);
                if (waits != open) table.Cells[i][2].Say(at, waits);
                (good, open) = (kept, waits);
            }
        }
        if (!tall)
        {
            double x = tableWide + 46;
            sheet.Label(x, stateTop + 22, W - x, "What can go wrong at this level", 24, "soft", "left", "semibold");
            var can = new[] { ("dirty reads", level.Dirty), ("reads that change", level.Changed), ("phantoms", level.Phantom), ("lost updates", level.Lost) };
            for (int i = 0; i < can.Length; i++)
            {
                double each = Math.Min(330, (W - x) / 2), cx = x + i % 2 * each, cy = stateTop + 72 + i / 2 * 48;
                sheet.Icon(cx + 14, cy, 28, can[i].Item2 ? "cross" : "tick", can[i].Item2 ? "bad" : "good");
                sheet.Label(cx + 40, cy, each - 42, can[i].Item2 ? can[i].Item1 : "no " + can[i].Item1, Fit("no reads that change", 25, each - 48), "ink", "left").Name = "can " + can[i].Item1;
            }
        }

        // ---------------------------------------------------------------- what has just happened
        var verdict = new Verdict(sheet, 4, shift + titleHigh + chartHigh + verdictHigh / 2 + 4, W - 16, tall ? 2 : 1);
        double said = double.NegativeInfinity;
        foreach (var (at, text, colour, _) in Sayings(l, run, numbers))
        {
            double when = clock.T(at);
            if (double.IsInfinity(when) || when < said + 0.3) continue;
            verdict.Say(when + 0.05, text, colour);
            said = when;
        }
        if (double.IsFinite(clock.Done)) end = Math.Max(end, clock.Done + 0.8);
        Notes(sheet, l, times.At);
        return new FigurePlan(sheet) { Steps = times.At, End = Math.Max(end, 1) + 0.3, Sounds = sounds.OrderBy(s => s.Item1).ToList() };
    }
}
