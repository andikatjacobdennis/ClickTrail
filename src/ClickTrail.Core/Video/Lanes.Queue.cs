namespace ClickTrail.Core.Video;

public sealed partial class LanesFamily
{
    private static (LaneStory Story, QueueRun Run) QueueStory(Lanes l)
    {
        var q = l.Queue!;
        var run = LaneQueues.Run(q.Producers.Select(p => new LaneQueues.Maker(p.Start, p.Every, p.Items)).ToList(), q.Consumers.Select(c => new LaneQueues.Taker(c.Start, c.Every)).ToList(), q.Size);
        // The first time someone has to wait for room is worth a look.
        var full = run.Blocks.Where(b => b.Kind == "full").Take(1).Select(b => (b.From, 1.2));
        var story = new LaneStory("all", "A queue between them", LaneStory.Through(run.Total, Math.Clamp(14 / run.Total, 0.02, 1.3), full), Array.Empty<(string, double)>());
        var stops = run.Settled.Where(s => s.Count == q.Size).Select(s => ("full", story.PlaceOf(s.At))).Concat(run.Settled.Where(s => s.Count == 0).Select(s => ("empty", story.PlaceOf(s.At))));
        return (story with { Stops = stops.ToList() }, run);
    }

    private static IEnumerable<string> QueueProblems(Lanes l)
    {
        var q = l.Queue!;
        if (q.Producers.Count == 0) yield return "the queue needs \"producers\": [{ \"name\": \"Baker\", \"every\": 1, \"items\": 6 }].";
        if (q.Consumers.Count == 0) yield return "the queue needs \"consumers\": [{ \"name\": \"Seller\", \"every\": 2 }].";
        if (q.Producers.Count == 0 || q.Consumers.Count == 0) yield break;
        foreach (var problem in NameProblems(q.Producers.Concat(q.Consumers).Select(w => w.Name).ToList(), "producers and consumers", 4)) yield return problem;
        if (q.Size is < 1 or > 8) yield return "\"size\" says how many the queue holds: 1 to 8.";
        foreach (var w in q.Producers.Concat(q.Consumers))
        {
            if (w.Every <= 0) yield return $"\"{w.Name}\": \"every\" says how long it works on one, and has to be more than 0.";
            if (w.Start < 0) yield return $"\"{w.Name}\": \"start\" cannot be below 0.";
        }
        foreach (var w in q.Producers) if (w.Items < 1) yield return $"\"{w.Name}\" has to make at least one.";
        if (q.Producers.Sum(p => p.Items) > 16) yield return $"{q.Producers.Sum(p => p.Items)} items are more than can be followed: show at most 16.";
    }

    private static IReadOnlyList<(string Name, double Sum)> Waited(Lanes l, QueueRun run)
    {
        var names = l.Queue!.Producers.Concat(l.Queue.Consumers).Select(w => w.Name.Trim()).ToList();
        return names.Select((name, i) => (name, run.Blocks.Where(b => b.Lane == i && b.Kind is "full" or "empty").Sum(b => b.To - b.From))).ToList();
    }

    private static string DescribeQueue(Lanes l)
    {
        var (_, run) = QueueStory(l);
        var q = l.Queue!;
        string N(double v) => LaneThreads.Number(v);
        return $"{Listed(q.Producers.Select(p => $"{p.Name.Trim()} makes one every {Took(l, p.Every, NumberStyle.Plain)}").ToList())}; {Listed(q.Consumers.Select(c => $"{c.Name.Trim()} needs {Took(l, c.Every, NumberStyle.Plain)} for one").ToList())}. The queue between them holds {q.Size}, and there are {(run.Most == q.Size ? "as many" : $"at most {run.Most}")} in it. "
            + string.Join(" ", Waited(l, run).Where(w => w.Sum > 1e-9).Select(w => $"{w.Name} waits {N(w.Sum)}{(l.Unit is { Length: > 0 } u ? " " + u : "")} in all, because the queue is {(q.Producers.Any(p => p.Name.Trim() == w.Name) ? "full" : "empty")}."));
    }

    private ScenePlan PlanQueue(Lanes l, PlanInput input)
    {
        var sheet = Sheet(input);
        bool tall = input.Tall;
        var numbers = input.Numbers;
        double W = sheet.Width, H = sheet.Height, bottom = H - (Noted(l) ? 98 : 16);
        var (story, run) = QueueStory(l);
        var times = TimesOf(l, new[] { story }, input);
        var clock = times.Clocks[0];
        var q = l.Queue!;
        var makers = q.Producers.Select(p => p.Name.Trim()).ToList();
        var takers = q.Consumers.Select(c => c.Name.Trim()).ToList();
        var names = makers.Concat(takers).ToList();
        var sounds = new List<(double, string)>();
        double end = times.End;

        // ---------------------------------------------------------------- the lanes above, the queue under them
        int stacked = Math.Max(makers.Count, takers.Count);
        double queueHigh = Math.Max(178, stacked * 84), verdictHigh = 60, free = bottom - queueHigh - verdictHigh - 16;
        double chartHigh = tall ? free : Math.Min(free, 76 + names.Count * 104.0), shift = (free - chartHigh) * 0.4;
        var chart = new LaneChart(sheet, clock, 4, shift, W - 8, chartHigh, names, run.Total, numbers, l.Unit, tall);
        double c0 = 8, c1 = chart.Room - 8;
        foreach (var b in run.Blocks)
        {
            bool waits = b.Kind is "full" or "empty";
            chart.Block(b, c0, c1, b.Text, waits ? "none" : b.Kind == "make" ? "info-soft" : "teal-soft", waits ? "warn" : b.Kind == "make" ? "info" : "teal", "ink", waits, tall ? 23 : 25, 17.5);
        }
        double verdictY = shift + chartHigh + verdictHigh / 2 + 4, queueY = shift + chartHigh + verdictHigh + 12 + queueHigh / 2 + 16;
        var verdict = new Verdict(sheet, 8, verdictY, W - 20, 1);

        double side = tall ? 168 : 250, slot = Math.Min(tall ? 92 : 128, (W - 2 * side - 2 * (tall ? 84 : 120)) / q.Size), high = tall ? 84 : 94;
        double queueWide = slot * q.Size, queueLeft = (W - queueWide) / 2;
        double SlotX(int k) => queueLeft + queueWide - slot * (k + 0.5);       // the oldest one stands at the right, next to who takes it
        double little = Math.Min(slot - 20, tall ? 72 : 80), away = little / 2 + 4;
        (double X, double Y) Spot(int lane) => lane < makers.Count ? (queueLeft - (tall ? 44 : 66), queueY + (lane - (makers.Count - 1) / 2.0) * 88) : (queueLeft + queueWide + (tall ? 44 : 66), queueY + (lane - makers.Count - (takers.Count - 1) / 2.0) * 88);
        for (int k = 0; k < q.Size; k++)
        {
            var box = sheet.Box(SlotX(k), queueY, slot - 6, high, "", "head", "line");
            (box.Dashed, box.Flat, box.Layer, box.Name) = (true, true, -1, $"slot {k + 1}");
        }
        for (int i = 0; i < names.Count; i++)
        {
            bool maker = i < makers.Count;
            var (x, y) = Spot(i);
            double wide = side - 10, cx = maker ? x - away - wide / 2 : x + away + wide / 2;
            var who = sheet.Box(cx, y, wide, 64, names[i], "panel", maker ? "info" : "teal", "ink", Fit(names[i], tall ? 25 : 28, wide - 20));
            (who.Font, who.Name) = ("semibold", "who " + names[i]);
        }
        var count = sheet.Label(W / 2, queueY - high / 2 - 26, 300, "", 25, "ink", "center", "semibold");
        count.Name = "count";
        string Says(int k) => k == 0 ? "empty" : k == q.Size ? $"{k} of {q.Size}: full" : $"{k} of {q.Size}";
        count.Say(0, Says(0), 0);

        // ---------------------------------------------------------------- every item on its way
        var items = new Dictionary<int, Figure>();
        // One that has just gone in may have to move up at the same moment: it does so after it, never before.
        var goes = new Dictionary<int, double>();
        void Go(int item, double at, double x, double y)
        {
            at = goes.TryGetValue(item, out double last) ? Math.Max(at, last + 0.06) : at;
            items[item].Move(at, x, y, 0.4);
            goes[item] = at;
        }
        foreach (var m in run.Moves)
        {
            double at = clock.T(m.At);
            if (double.IsInfinity(at)) break;
            var (sx, sy) = Spot(m.Lane);
            if (m.In)
            {
                // It is there as soon as it is made, and goes in as soon as there is room.
                double made = Math.Min(at, clock.T(run.Blocks.First(b => b.Kind == "make" && b.Step == m.Item).To));
                var item = sheet.Box(sx, sy, little, little, m.Item.ToString(System.Globalization.CultureInfo.InvariantCulture), "accent-soft", "accent", "ink", 28).Show(Math.Max(0.01, made), "pop", 0.25);
                (item.Font, item.Name, item.Layer) = ("bold", $"item {m.Item}", 3);
                items[m.Item] = item;
                Go(m.Item, Math.Max(at, made + 0.12), SlotX(m.Then.Count - 1), queueY);
                sounds.Add((at, "pop"));
            }
            else
            {
                var item = items[m.Item];
                Go(m.Item, at + 0.02, sx, sy);
                double used = clock.T(run.Blocks.First(b => b.Kind == "use" && b.Step == m.Item).To);
                if (double.IsFinite(used)) item.Hide(Math.Max(at + 0.45, used - 0.1), 0.25);
                for (int k = 0; k < m.Then.Count; k++) Go(m.Then[k], at + 0.05, SlotX(k), queueY);
            }
            count.Say(at + 0.02, Says(m.Then.Count), 0.15);
        }

        // ---------------------------------------------------------------- who has to wait, and how long in the end
        // It is said once for each of them, for as long as the waiting goes on.
        var told = new HashSet<string>();
        double quiet = double.NegativeInfinity;
        foreach (var b in run.Blocks.Where(b => b.Kind is "full" or "empty").OrderBy(b => b.From))
        {
            double at = clock.T(b.From) + 0.05;
            if (double.IsInfinity(at) || clock.Reached <= b.From + 1e-9 || at < quiet || !told.Add(b.Kind + b.Lane)) continue;
            verdict.Say(at, b.Kind == "full" ? $"The queue is full: {names[b.Lane]} has to wait for room." : $"The queue is empty: {names[b.Lane]} has nothing to do yet.", "warn");
            quiet = Math.Max(at + 1.6, clock.T(b.To) + 0.4);
            if (double.IsFinite(quiet)) verdict.Clear(quiet);
        }
        if (double.IsFinite(clock.Done))
        {
            double t = clock.Done + 0.3;
            var waited = Waited(l, run).Where(w => w.Sum > 1e-9).Select(w => $"{w.Name} waited {Took(l, w.Sum, numbers)}").ToList();
            verdict.Say(t, $"All {run.Moves.Count(m => m.In)} are through. {(waited.Count == 0 ? "Nobody had to wait." : Listed(waited) + ".")}", "good");
            sounds.Add((t, "ding"));
            end = Math.Max(end, t + 0.8);
        }
        Notes(sheet, l, times.At);
        return new FigurePlan(sheet) { Steps = times.At, End = Math.Max(end, 1) + 0.3, Sounds = sounds.OrderBy(s => s.Item1).ToList() };
    }
}
