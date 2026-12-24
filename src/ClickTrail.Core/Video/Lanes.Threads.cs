namespace ClickTrail.Core.Video;

public sealed partial class LanesFamily
{
    /// <summary>One run of the threads: as they are written, or mended.</summary>
    private sealed record ThreadStory(LaneStory Story, ThreadRun Run, IReadOnlyList<(double Start, IReadOnlyList<LaneDo> Steps)> Lanes);

    private const double MostTime = 26;
    private static readonly string[] LockColours = { "orange", "teal", "pink", "c6" };

    private static bool Mends(Lanes l) => l.Fixed is { Length: > 0 } f && !NetworkFamily.No(f) || l.Threads.Any(t => t.Fixed is { Count: > 0 });

    private static IReadOnlyList<(double Start, IReadOnlyList<LaneDo> Steps)> Read(IEnumerable<(double Start, IReadOnlyList<string> Does)> threads) =>
        threads.Select(t => (t.Start, (IReadOnlyList<LaneDo>)t.Does.Select(d => LaneThreads.Read(d).Do!).ToList())).ToList();

    private static List<ThreadStory> ThreadStories(Lanes l, NumberStyle numbers)
    {
        var names = l.Threads.Select(t => t.Name.Trim()).ToList();
        var lanes = Read(l.Threads.Select(t => (t.Start, (IReadOnlyList<string>)t.Does)));
        var stories = new List<ThreadStory>();
        ThreadRun Add(string id, IReadOnlyList<(double Start, IReadOnlyList<LaneDo> Steps)> steps, Func<ThreadRun, string> title)
        {
            var run = LaneThreads.Run(steps, names, l.Values, numbers);
            var holds = new List<(double, double)>();
            foreach (var clash in run.Clashes.Take(2)) holds.Add((clash.At, holds.Count == 0 ? 2.2 : 1.4));
            if (run.Circle is { } circle) holds.Add((circle.At, circle.Waits.Count * 2 * 0.42 + 1.6));
            var beats = LaneStory.Through(run.Total, Math.Clamp(11 / run.Total, 0.5, 1.15), holds);
            var story = new LaneStory(id, title(run), beats, Array.Empty<(string, double)>());
            var stops = run.Clashes.Select(c => ("clash", story.PlaceOf(c.At))).ToList();
            if (run.Circle is { } round) stops.Add(("deadlock", story.PlaceOf(round.At)));
            stops.AddRange(run.Blocks.Where(b => b.Kind is "wait" or "stuck").Select(b => ("wait", story.PlaceOf(b.From))));
            stories.Add(new ThreadStory(story with { Stops = stops }, run, steps));
            return run;
        }
        bool locks = lanes.Any(t => t.Steps.Any(d => d.Act == LaneAct.Lock));
        var first = Add("first", lanes, run => run.Circle is not null ? "Each takes another lock first" : run.Clashes.Count + run.Races.Count > 0 ? "Without a lock" : locks ? "With a lock" : "At the same time");
        if (!Mends(l)) return stories;
        string key = l.Fixed is { Length: > 0 } f && !NetworkFamily.All(f) && !NetworkFamily.Same(f, "yes") && !NetworkFamily.No(f) ? f.Trim() : "key";
        bool own = l.Threads.Any(t => t.Fixed is { Count: > 0 });
        var mended = own ? Read(l.Threads.Select(t => (t.Start, (IReadOnlyList<string>)(t.Fixed is { Count: > 0 } mine ? mine : t.Does)))) : LaneThreads.Mended(lanes, first, key);
        Add("fixed", mended, run => own ? "Mended" : first.Circle is not null ? "All take them in the same order" : $"With a lock: {key}");
        return stories;
    }

    private static IEnumerable<string> ThreadProblems(Lanes l)
    {
        var names = l.Threads.Select(t => t.Name.Trim()).ToList();
        var problems = NameProblems(names, "threads", 4).ToList();
        if (l.Threads.Count == 1) problems.Add("one thread alone has nobody to clash with: give at least two.");
        if (l.Values.Count > 3) problems.Add($"{l.Values.Count} values are more than can be followed: show at most 3.");
        foreach (var t in l.Threads)
        {
            string at = $"thread \"{t.Name}\": ";
            if (t.Start < 0) problems.Add(at + "\"start\" cannot be below 0.");
            if (t.Does.Count == 0) problems.Add(at + "it needs its steps: \"does\": [\"read count\", \"add 1\", \"write count\"].");
            foreach (var (steps, which) in new[] { (t.Does, ""), (t.Fixed ?? new List<string>(), "mended, ") })
            {
                var held = new List<string>();
                bool has = false;
                for (int i = 0; i < steps.Count; i++)
                {
                    var (done, wrong) = LaneThreads.Read(steps[i]);
                    string where = $"{at}{which}step {i + 1}: ";
                    if (done is null) { problems.Add(where + wrong); continue; }
                    switch (done.Act)
                    {
                        case LaneAct.Read or LaneAct.Write when !l.Values.Keys.Any(v => NetworkFamily.Same(v, done.What)):
                            problems.Add($"{where}\"{done.What}\" is not one of the values: write \"values\": {{ \"{done.What}\": 10 }}{(UnknownNames.Nearest(done.What, l.Values.Keys.ToList()) is { } near ? $" (did you mean \"{near}\"?)" : "")}.");
                            break;
                        case LaneAct.Add or LaneAct.Write when !has:
                            problems.Add($"{where}it has not read anything yet: write \"read {(done.Act == LaneAct.Write ? done.What : l.Values.Keys.FirstOrDefault() ?? "count")}\" before it.");
                            break;
                        case LaneAct.Lock when held.Any(h => NetworkFamily.Same(h, done.What)):
                            problems.Add($"{where}it has \"{done.What}\" already: it would wait for itself.");
                            break;
                        case LaneAct.Unlock when !held.Any(h => NetworkFamily.Same(h, done.What)):
                            problems.Add($"{where}it does not hold \"{done.What}\": write \"lock {done.What}\" before it.");
                            break;
                        case LaneAct.Join when NetworkFamily.Same(done.What, t.Name):
                            problems.Add(where + "it cannot wait for itself.");
                            break;
                        case LaneAct.Join when !names.Any(n => NetworkFamily.Same(n, done.What)):
                            problems.Add($"{where}there is no thread \"{done.What}\" to wait for{(UnknownNames.Nearest(done.What, names) is { } other ? $" (did you mean \"{other}\"?)" : "")}.");
                            break;
                    }
                    if (done.Act == LaneAct.Read) has = true;
                    if (done.Act == LaneAct.Lock) held.Add(done.What);
                    if (done.Act == LaneAct.Unlock) held.RemoveAll(h => NetworkFamily.Same(h, done.What));
                }
                if (held.Count > 0) problems.Add($"{at}{which}it never unlocks \"{held[0]}\", so the others would wait for ever: write \"unlock {held[0]}\".");
            }
        }
        if (problems.Count > 0) return problems;
        var stories = ThreadStories(l, NumberStyle.Plain);
        var keys = Keys(stories);
        if (keys.Count > 3) problems.Add($"{keys.Count} locks are more than can be followed: show at most 3.");
        var run = stories[0].Run;
        if (stories.FirstOrDefault(s => s.Run.Total > MostTime) is { } late) problems.Add($"it takes {LaneThreads.Number(late.Run.Total)} {(late.Story.Id == "fixed" ? "once it is mended" : "in all")}, and more than {LaneThreads.Number(MostTime)} cannot be read: leave steps out or make them shorter.");
        if (Mends(l) && run.Circle is null && run.Clashes.Count + run.Races.Count == 0) problems.Add("nothing goes wrong here, so there is nothing to mend: take \"fixed\" away.");
        if (stories.Count > 1 && stories[1].Run.Circle is not null) problems.Add("mended, they still wait for each other in a circle: let all of them take the locks in the same order.");
        return problems;
    }

    private static List<string> Keys(IEnumerable<ThreadStory> stories) =>
        stories.SelectMany(s => s.Lanes.SelectMany(t => t.Steps)).Where(d => d.Act == LaneAct.Lock).Select(d => d.What).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>The order in which every thread takes the locks it takes, when there is one that fits all.</summary>
    private static List<string>? OrderOf(ThreadStory story)
    {
        var keys = Keys(new[] { story });
        var before = new HashSet<(string, string)>();
        foreach (var (_, steps) in story.Lanes)
        {
            var taken = steps.Where(d => d.Act == LaneAct.Lock).Select(d => d.What.ToLowerInvariant()).ToList();
            for (int i = 0; i < taken.Count; i++) for (int j = i + 1; j < taken.Count; j++) before.Add((taken[i], taken[j]));
        }
        return before.Any(p => before.Contains((p.Item2, p.Item1))) ? null : keys.OrderBy(k => keys.Count(o => before.Contains((o.ToLowerInvariant(), k.ToLowerInvariant())))).ToList();
    }

    private static string DescribeThreads(Lanes l)
    {
        var stories = ThreadStories(l, NumberStyle.Plain);
        var names = l.Threads.Select(t => t.Name.Trim()).ToList();
        var expected = LaneThreads.InTurn(stories[0].Lanes, l.Values);
        var says = new List<string> { $"{Listed(names)} run at the same time." };
        foreach (var s in stories)
        {
            string start = s.Story.Id == "fixed" ? "Mended: " : "";
            if (s.Run.Circle is { } circle)
                says.Add($"{start}{string.Join("; ", circle.Waits.Select((w, i) => $"{names[w.Lane]} waits for {w.Lock}, which {names[circle.Waits[(i + 1) % circle.Waits.Count].Lane]} holds"))}. That is a deadlock: none of them can go on.");
            else if (s.Run.Clashes.Count > 0)
            {
                var c = s.Run.Clashes[0];
                double last = s.Run.Last(c.Name), right = expected[c.Name];
                says.Add($"{start}{names[c.Lane]} works with the old {c.Name} of {LaneThreads.Number(c.Read)} and writes over what {names[c.Other]} wrote: {c.Name} is {LaneThreads.Number(last)} in the end{(Math.Abs(last - right) > 1e-9 ? $" and should be {LaneThreads.Number(right)}" : "")}.");
            }
            else
            {
                string done = string.Join(", ", l.Values.Keys.Select(v => $"{v} is {LaneThreads.Number(s.Run.Last(v))} in the end"));
                if (done.Length == 0) done = $"all of them are done after {Took(l, s.Run.Total, NumberStyle.Plain)}";
                says.Add($"{start}{done}{(s.Run.Races.Count > 0 ? ", but nothing guards it, and another time it may go wrong" : "")}.");
            }
        }
        return string.Join(" ", says.Select(x => char.ToUpperInvariant(x[0]) + x[1..]));
    }

    private ScenePlan PlanThreads(Lanes l, PlanInput input)
    {
        var sheet = Sheet(input);
        bool tall = input.Tall;
        var numbers = input.Numbers;
        double W = sheet.Width, H = sheet.Height, bottom = H - (Noted(l) ? 98 : 16);
        var stories = ThreadStories(l, numbers);
        var times = TimesOf(l, stories.Select(s => s.Story).ToList(), input);
        var names = l.Threads.Select(t => t.Name.Trim()).ToList();
        var keys = Keys(stories);
        var values = l.Values.Keys.ToList();
        var expected = LaneThreads.InTurn(stories[0].Lanes, l.Values);
        string N(double v) => LaneThreads.Number(v, numbers);
        string Lock(string key) => LockColours[Math.Max(0, keys.FindIndex(k => NetworkFamily.Same(k, key))) % LockColours.Length];
        var sounds = new List<(double, string)>();
        double end = times.End;

        // ---------------------------------------------------------------- what stands where
        bool ring = stories.Any(s => s.Run.Circle is not null);
        var copies = values.Count == 0 ? new List<int>() : Enumerable.Range(0, names.Count).Where(i => stories.Any(s => s.Lanes[i].Steps.Any(d => d.Act == LaneAct.Read))).ToList();
        int cards = values.Count + copies.Count + keys.Count, across = tall ? ring ? Math.Min(3, cards) : cards <= 4 ? 2 : 3 : ring ? cards > 2 ? 2 : 1 : Math.Min(7, cards);
        int rows = (cards + across - 1) / Math.Max(1, across);
        double ringHigh = !ring ? 0 : names.Count > 2 && !tall ? 226 : tall ? 270 : 276, cardHigh = tall ? 116 : ring ? Math.Min(118, (ringHigh - 12 * (rows - 1)) / rows) : 142, cardsHigh = rows * cardHigh + (rows - 1) * 12;
        double stateHigh = tall ? cardsHigh + (ring ? ringHigh + 8 : 0) : Math.Max(cardsHigh, ringHigh), verdictHigh = tall ? 78 : 56, titleHigh = 46;
        double free = bottom - titleHigh - verdictHigh - stateHigh - 10, chartHigh = tall ? free : Math.Min(free, 76 + names.Count * 124.0);
        double top = Math.Max(0, (free - chartHigh) * 0.4), chartTop = top + titleHigh, verdictY = chartTop + chartHigh + verdictHigh / 2 + 2, stateTop = chartTop + chartHigh + verdictHigh + 6;

        var title = sheet.Label(8, top + 20, W - 16, stories[0].Story.Title, 30, "ink", "left", "bold");
        title.Name = "title";
        var verdict = new Verdict(sheet, 8, verdictY, W - 20, tall ? 2 : 1);

        // ---------------------------------------------------------------- the cards that say who has what
        double cardsWide = tall ? W - 16 : ring ? across == 1 ? 420 : 620 : W - 16, cardWide = Math.Min(tall ? 460 : ring ? 420 : 330, (cardsWide - 14 * (across - 1)) / across);
        double cardsLeft = ring && !tall ? 8 : (W - across * cardWide - (across - 1) * 14) / 2;
        int placed = 0;
        (Figure Card, Figure Big, Figure Small) Card(string name, string text, string big, string icon, string colour, bool code)
        {
            double x = cardsLeft + placed % across * (cardWide + 14), y = stateTop + placed / across * (cardHigh + 12);
            placed++;
            var card = sheet.Area(x, y, cardWide, cardHigh, "", "panel", colour);
            (card.Corner, card.Name, card.Flat) = (12, "card " + name, true);
            double third = cardHigh / 3.35;
            sheet.Icon(x + 26, y + third * 0.62, 24, icon, colour == "line" ? "soft" : colour).On(card);
            sheet.Label(x + 46, y + third * 0.62, cardWide - 56, text, Fit(text, 24, cardWide - 62), "soft", "left", "semibold").On(card);
            var value = sheet.Label(x + cardWide / 2, y + third * 1.72, cardWide - 20, big, code ? 40 : 28, "ink", "center", code ? "code" : "semibold").On(card);
            value.Name = name;
            var small = sheet.Label(x + cardWide / 2, y + third * 2.82, cardWide - 16, "", 21, "ink").On(card);
            small.Name = name + " more";
            return (card, value, small);
        }
        var shared = values.Select(v => Card("value " + v, v, N(l.Values[v]), "database", "violet", true)).ToList();
        var mine = copies.Select(i => Card("copy " + names[i], names[i] + (NetworkFamily.Same(names[i][^1..], "s") ? "' copy" : "'s copy"), "\u2013", "processor", "line", true)).ToList();
        var locked = keys.Select(k => Card("lock " + k, "Lock " + k, "free", "lock", Lock(k), false)).ToList();
        // A lock that is only there once things are mended comes with them.
        for (int k = 0; k < keys.Count; k++)
            if (!Keys(stories.Take(1)).Any(x => NetworkFamily.Same(x, keys[k])))
                if (stories.Count > 1 && double.IsFinite(times.Clocks[1].Shown)) locked[k].Card.Show(times.Clocks[1].Shown + 0.3, "pop", 0.4); else locked[k].Card.Opacity = 0;

        // ---------------------------------------------------------------- every run
        for (int r = 0; r < stories.Count; r++)
        {
            var (story, run, lanes) = stories[r];
            var clock = times.Clocks[r];
            if (double.IsInfinity(clock.Shown)) break;
            if (r > 0)
            {
                title.Say(clock.Shown, story.Title);
                verdict.Clear(times.Clocks[r - 1].Gone);
                for (int i = 0; i < shared.Count; i++) { shared[i].Big.Say(clock.Shown, N(l.Values[values[i]])); shared[i].Card.Paint(clock.Shown, edge: "violet", thick: 2); shared[i].Small.Say(clock.Shown, ""); }
                foreach (var c in mine) c.Big.Say(clock.Shown, "\u2013");
                foreach (var k in locked) { k.Big.Say(clock.Shown, "free"); k.Small.Say(clock.Shown, ""); }
            }
            var chart = new LaneChart(sheet, clock, 8, chartTop, W - 16, chartHigh, names, run.Total, numbers, l.Unit, tall, null, r == 0 ? "" : "fixed ");
            // Under the bars there is a line for every lock a thread holds at the same time.
            var slots = new Dictionary<LaneHold, int>();
            foreach (var h in run.Holds) slots[h] = Enumerable.Range(0, 4).First(k => !slots.Any(o => o.Value == k && o.Key.Lane == h.Lane && o.Key.From < h.To - 1e-9 && o.Key.To > h.From + 1e-9));
            int lines = slots.Count == 0 ? 0 : slots.Values.Max() + 1;
            double c0 = 8, c1 = chart.Room - 8 - 12 * lines;
            var drawn = new Dictionary<LaneBlock, Figure>();
            foreach (var b in run.Blocks)
            {
                var step = b.Step >= 0 && b.Step < lanes[b.Lane].Steps.Count ? lanes[b.Lane].Steps[b.Step] : null;
                string colour = step is not null && b.Kind is "lock" or "unlock" ? Lock(step!.What) : b.Kind switch { "read" => "info", "write" => "violet", "add" => "teal", "wait" => "warn", "stuck" => "bad", _ => "line" };
                bool dashed = b.Kind is "wait" or "stuck" or "sleep";
                var (bar, _) = chart.Block(b, c0, c1, b.Text, dashed ? "none" : b.Kind == "work" ? "panel" : colour + "-soft", colour, "ink", dashed, tall ? 26 : 28);
                if (bar is null) continue;
                drawn[b] = bar;
                if (b.Kind == "lock") sounds.Add((clock.T(b.From), "tick"));
            }
            foreach (var hold in run.Holds)
            {
                double at = c1 + 3 + 12 * slots[hold];
                if (chart.Bar(hold.Lane, hold.From, hold.To, at, at + 8, Lock(hold.Lock), "none", $"holds {hold.Lock} {hold.Lane + 1}", 0, 2) is { } band) band.Corner = 4;
            }

            // What the cards say while it goes on.
            foreach (var v in run.Values.Where(v => v.By >= 0))
            {
                int i = values.FindIndex(x => NetworkFamily.Same(x, v.Name));
                double at = clock.T(v.At);
                if (double.IsInfinity(at)) continue;
                shared[i].Big.Say(at, N(v.Value)).Pulse(at, 1.12);
            }
            var has = new double[names.Count];
            foreach (var b in run.Blocks.Where(b => b.Kind is "read" or "add"))
            {
                double at = clock.T(b.From);
                int i = copies.IndexOf(b.Lane);
                if (i < 0 || double.IsInfinity(at) || clock.Reached <= b.From + 1e-9) continue;
                has[b.Lane] = b.Kind == "read" ? run.Values.Last(v => NetworkFamily.Same(v.Name, lanes[b.Lane].Steps[b.Step].What) && v.At <= b.From + 1e-9).Value : has[b.Lane] + lanes[b.Lane].Steps[b.Step].Amount;
                mine[i].Big.Say(at + 0.25, N(has[b.Lane])).Pulse(at + 0.25);
            }
            foreach (var group in run.Locks.GroupBy(e => (Key: e.Lock.ToLowerInvariant(), At: Math.Round(e.At, 6))))
            {
                var e = group.Last();
                double at = clock.T(e.At);
                if (double.IsInfinity(at)) continue;
                var card = locked[keys.FindIndex(k => NetworkFamily.Same(k, e.Lock))];
                string holds = e.Owner < 0 ? "free" : "held by " + names[e.Owner], waits = e.Queue.Count == 0 ? "" : (e.Queue.Count > 1 ? "wait: " : "waits: ") + string.Join(", ", e.Queue.Select(i => names[i]));
                card.Big.Say(at + 0.02, holds);
                card.Small.Say(at + 0.02, waits);
            }

            // ------------------------------------------------------------ what goes wrong, or right
            string span = Took(l, run.Total, numbers);
            foreach (var clash in run.Clashes.Take(2))
            {
                double at = clock.T(clash.At);
                if (double.IsInfinity(at)) continue;
                var late = drawn.FirstOrDefault(d => d.Key.Lane == clash.Lane && d.Key.Kind == "write" && Math.Abs(d.Key.To - clash.At) < 1e-6);
                var lost = drawn.LastOrDefault(d => d.Key.Lane == clash.Other && d.Key.Kind == "write" && Math.Abs(d.Key.To - clash.OtherAt) < 1e-6);
                late.Value?.Paint(at, "bad-soft", "bad", thick: 4).Light(at, at + 2);
                if (lost.Value is not null)
                {
                    lost.Value.Paint(at + 0.3, "bad-soft", "bad", thick: 4);
                    var p = chart.Place(clash.Other, clash.OtherAt - 0.5, clash.OtherAt, c0, c1);
                    double x = tall ? p.X + p.W / 2 - 22 : p.X + p.W / 2 - 22, y = tall ? p.Y : p.Y - p.H / 2 + 20;
                    (sheet.Icon(x, y, 30, "cross", "bad").Show(at + 0.4, "pop", 0.3).On(chart.Frame)).Layer = 5;
                }
                var card = shared[values.FindIndex(v => NetworkFamily.Same(v, clash.Name))];
                card.Card.Paint(at, edge: "bad", thick: 4);
                verdict.Say(at + 0.1, $"{names[clash.Lane]} worked with the old {N(clash.Read)}: the {N(clash.Over)} that {names[clash.Other]} wrote is gone.", "bad");
                sounds.Add((at, "hit"));
            }
            if (run.Circle is { } circle && clock.T(circle.At) is var closed && double.IsFinite(closed))
            {
                double rx = tall ? 320 : 330, ry = ringHigh / 2 - 34, cx = tall ? W / 2 : (cardsLeft + across * (cardWide + 14) + W) / 2 + 10, cy = tall ? stateTop + cardsHigh + 8 + ringHigh / 2 : stateTop + ringHigh / 2;
                Ring(sheet, circle, names, Lock, cx, cy, rx, ry, closed + 0.2, clock.Gone);
                verdict.Say(closed + circle.Waits.Count * 2 * 0.42 + 0.3, circle.Waits.Count == 2 ? "Each waits for what the other one holds: neither can go on." : "Each waits for what the next one holds: none of them can go on.", "bad");
                sounds.Add((closed + circle.Waits.Count * 2 * 0.42, "hit"));
            }
            if (double.IsFinite(clock.Done))
            {
                double done = clock.Done + 0.2;
                var wrong = values.Where(v => Math.Abs(run.Last(v) - expected[v]) > 1e-9).ToList();
                if (run.Circle is null)
                {
                    if (wrong.Count > 0)
                    {
                        foreach (var v in wrong) { var card = shared[values.IndexOf(v)]; card.Small.Say(done, $"should be {N(expected[v])}"); card.Card.Paint(done, edge: "bad", thick: 4); }
                        verdict.Say(done, $"{wrong[0]} is {N(run.Last(wrong[0]))} in the end. One after the other it would be {N(expected[wrong[0]])}.", "bad");
                    }
                    else if (run.Races.Count > 0) verdict.Say(done, $"Nothing guards {run.Races[0].Name}. This time it went well.", "warn");
                    else if (values.Count > 0 && run.Values.Any(v => v.By >= 0)) verdict.Say(done, $"{string.Join(", ", values.Select(v => $"{v} is {N(run.Last(v))}"))}: no change is lost.", "good");
                    else verdict.Say(done, r > 0 && stories[0].Run.Circle is not null ? $"Nobody waits in a circle: all of them are done after {span}." : $"All of them are done after {span}.", "good");
                    if (wrong.Count == 0 && run.Races.Count == 0) sounds.Add((done, "ding"));
                    end = Math.Max(end, done + 0.8);
                }
            }
            if (r > 0 && stories[0].Run.Circle is not null && OrderOf(stories[r]) is { Count: > 1 } order)
            {
                // The one order, where the circle was.
                double cx = tall ? W / 2 : (cardsLeft + across * (cardWide + 14) + W) / 2 + 10, cy = tall ? stateTop + cardsHigh + 8 + ringHigh / 2 : stateTop + ringHigh / 2, t = clock.Shown + 0.5, wide = 170, gap = 70;
                sheet.Label(cx, cy - 62, 560, "Everyone takes them in this order", 26, "ink", "center", "semibold").Show(t).Name = "order";
                Figure? last = null;
                for (int i = 0; i < order.Count; i++)
                {
                    var pill = sheet.Box(cx + (i - (order.Count - 1) / 2.0) * (wide + gap), cy + 14, wide, 62, $"{i + 1}.  {order[i]}", Lock(order[i]) + "-soft", Lock(order[i]), "ink", 28).Show(t + 0.3 + i * 0.35, "pop", 0.35);
                    (pill.Icon, pill.IconSize, pill.Name, pill.Font) = ("lock", 26, $"order {i + 1}", "semibold");
                    if (last is not null) sheet.Link(last, pill, "straight", "soft", 4).Show(t + 0.3 + i * 0.35, "draw", 0.3);
                    last = pill;
                }
            }
        }
        Notes(sheet, l, times.At);
        return new FigurePlan(sheet) { Steps = times.At, End = Math.Max(end, 1) + 0.3, Sounds = sounds.Where(s => double.IsFinite(s.Item1)).OrderBy(s => s.Item1).ToList() };
    }

    /// <summary>The circle of a deadlock: who waits for which lock, who holds it, and so on, round to the first.</summary>
    private static void Ring(FigureSheet sheet, LaneCircle circle, IReadOnlyList<string> names, Func<string, string> colour, double cx, double cy, double rx, double ry, double at, double gone)
    {
        int n = circle.Waits.Count * 2;
        const double Each = 0.42;
        (double X, double Y) Spot(int i) { double a = Math.PI + 2 * Math.PI * i / n; return (cx + rx * Math.Cos(a), cy + ry * Math.Sin(a)); }
        var nodes = new List<Figure>();
        for (int i = 0; i < n; i++)
        {
            var (lane, key) = circle.Waits[i / 2];
            bool thread = i % 2 == 0;
            string text = thread ? names[lane] : key, c = thread ? "ink" : colour(key);
            double size = 25, wide = Math.Clamp(FigureKit.WidthOf(text, size) + (thread ? 44 : 84), 120, 250);
            var node = sheet.Box(Spot(i).X, Spot(i).Y, wide, 56, text, thread ? "panel" : c + "-soft", thread ? "soft" : c, "ink", size).Show(at + i * Each, "pop", 0.35);
            (node.Shape, node.Font, node.Name, node.Layer) = (thread ? "box" : "pill", "semibold", $"ring {text}", 2);
            if (!thread) (node.Icon, node.IconSize) = ("lock", 26);
            nodes.Add(node);
        }
        for (int i = 0; i < n; i++)
        {
            bool waits = i % 2 == 0;
            var link = sheet.Link(nodes[i], nodes[(i + 1) % n], "straight", waits ? "bad" : colour(circle.Waits[i / 2].Lock), 4).Show(at + (i + 0.6) * Each, "draw", 0.35);
            link.Dashed = waits;
            var word = sheet.On(link, waits ? "waits for" : "held by", 21, 0.5, 120).Show(at + (i + 0.8) * Each, "fade", 0.25);
            if (double.IsFinite(gone)) { link.Hide(gone, 0.3); word.Hide(gone, 0.3); }
        }
        if (double.IsFinite(gone)) foreach (var node in nodes) node.Hide(gone, 0.3);
    }
}
