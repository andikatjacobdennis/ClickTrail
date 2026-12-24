namespace ClickTrail.Core.Video;

public sealed partial class LanesFamily
{
    private sealed record ProcessStory(LaneStory Story, LanePlan Plan);

    private static List<LaneJob> Jobs(Lanes l) => l.Processes.Select(p => new LaneJob(p.Name.Trim(), p.Arrives, p.Needs, p.Priority)).ToList();
    private static List<string> RulesOf(Lanes l) => l.Rule.Count == 0 ? new() { "first" } : l.Rule.Select(r => r.Trim().ToLowerInvariant()).ToList();

    private static List<ProcessStory> ProcessStories(Lanes l)
    {
        var jobs = Jobs(l);
        return RulesOf(l).Select(rule =>
        {
            var plan = LaneSchedule.Plan(jobs, rule, l.Slice, l.Cores);
            string title = LaneSchedule.Rules.First(r => r.Id == rule).Name + (rule == "turns" ? $", {Took(l, l.Slice, NumberStyle.Plain)} at a time" : "");
            var story = new LaneStory(rule, title, LaneStory.Through(plan.Total, 9 / plan.Total, Array.Empty<(double, double)>()), Array.Empty<(string, double)>());
            return new ProcessStory(story with { Stops = jobs.Select((j, i) => (j.Name.ToLowerInvariant(), story.PlaceOf(j.Arrives + plan.Around[i]))).ToList() }, plan);
        }).ToList();
    }

    private static IEnumerable<string> ProcessProblems(Lanes l)
    {
        var problems = NameProblems(l.Processes.Select(p => p.Name).ToList(), "processes", 6).ToList();
        foreach (var p in l.Processes)
        {
            if (p.Needs <= 0) problems.Add($"process \"{p.Name}\": \"needs\" says how long it needs a core, and has to be more than 0.");
            if (p.Arrives < 0) problems.Add($"process \"{p.Name}\": \"arrives\" cannot be below 0.");
        }
        if (l.Cores is < 1 or > 4) problems.Add("\"cores\" is 1 to 4.");
        if (l.Slice <= 0) problems.Add("\"slice\" says how long a turn is, and has to be more than 0.");
        var known = LaneSchedule.Rules.Select(r => r.Id).ToList();
        foreach (var rule in l.Rule.Where(r => !known.Contains(r.Trim().ToLowerInvariant())))
            problems.Add($"\"{rule}\" is not a rule: write {string.Join(", ", known.Select(k => $"\"{k}\""))}{(UnknownNames.Nearest(rule, known) is { } near ? $" (did you mean \"{near}\"?)" : "")}.");
        if (l.Rule.Count > 3) problems.Add($"{l.Rule.Count} rules are more than can be compared: show at most 3.");
        if (l.Rule.Select(r => r.Trim().ToLowerInvariant()).Distinct().Count() < l.Rule.Count) problems.Add("a rule stands there twice.");
        if (problems.Count > 0) return problems;
        foreach (var s in ProcessStories(l)) if (s.Plan.Turns.Count > 40) problems.Add($"\"{s.Story.Id}\" makes {s.Plan.Turns.Count} turns, more than can be seen: make \"slice\" longer, or give fewer processes.");
        return problems;
    }

    private static string DescribeProcesses(Lanes l)
    {
        var numbers = NumberStyle.Plain;
        var jobs = Jobs(l);
        return string.Join(" ", ProcessStories(l).Select(s => $"{s.Story.Title}: {Listed(jobs.Select((j, i) => $"{j.Name} waits {Took(l, s.Plan.Waits[i], numbers)}").ToList())}; {Took(l, Math.Round(s.Plan.AverageWait, 2), numbers)} on average."));
    }

    private static readonly string[] JobColours = { "info", "teal", "violet", "orange", "pink", "c6" };

    private ScenePlan PlanProcesses(Lanes l, PlanInput input)
    {
        var sheet = Sheet(input);
        bool tall = input.Tall;
        var numbers = input.Numbers;
        double W = sheet.Width, H = sheet.Height, bottom = H - (Noted(l) ? 98 : 16);
        var stories = ProcessStories(l);
        var times = TimesOf(l, stories.Select(s => s.Story).ToList(), input);
        var jobs = Jobs(l);
        int n = jobs.Count, cores = l.Cores;
        var sounds = new List<(double, string)>();
        double end = times.End;
        string N(double v) => LaneThreads.Number(Math.Round(v, 2), numbers);

        // ---------------------------------------------------------------- the lanes, and the table of what they come to
        bool compared = stories.Count > 1;
        double rowHigh = tall ? 44 : 50, tableHigh = rowHigh * (n + 2), listHigh = compared ? 44 + stories.Count * 42 : 0, titleHigh = 48;
        double tableWide = tall ? W - 8 : 500, chartWide = tall ? W - 8 : W - tableWide - 40;
        double free = tall ? bottom - titleHigh - tableHigh - listHigh - 30 : bottom - titleHigh, chartHigh = Math.Min(free, 76 + (n + cores) * 92.0);
        double shift = Math.Max(0, (free - chartHigh) * 0.4), chartTop = shift + titleHigh;
        double tableLeft = tall ? 4 : chartWide + 36, tableTop = tall ? chartTop + chartHigh + 14 : chartTop + 34;
        var title = sheet.Label(4, shift + 20, tall ? W - 8 : chartWide, stories[0].Story.Title, 30, "ink", "left", "bold");
        title.Name = "title";
        var rows = jobs.Select(j => (IReadOnlyList<string>)new[] { j.Name, "\u2013", "\u2013" }).Append(new[] { "Average", "", "" }).ToList();
        var table = sheet.Table(tableLeft, tableTop, tableWide, new[] { "Process", "Waiting", "Turnaround" }, rows, rowHigh, 25, new[] { 1.2, 1.0, 1.25 });
        for (int i = 0; i < n; i++) { table.Cells[i][0].Font = "semibold"; table.Cells[i][1].Name = $"waiting {jobs[i].Name}"; table.Cells[i][2].Name = $"turnaround {jobs[i].Name}"; }
        foreach (var cell in table.Cells[n]) cell.Font = "bold";
        (table.Cells[n][1].Name, table.Cells[n][2].Name) = ("average waiting", "average turnaround");
        double listTop = table.Bottom + 34;
        var list = compared ? sheet.Label(tableLeft, listTop, tableWide, "Average waiting", 25, "soft", "left", "semibold") : null;
        var averages = new List<(double Wait, double Y)>();

        for (int r = 0; r < stories.Count; r++)
        {
            var (story, plan) = stories[r];
            var clock = times.Clocks[r];
            if (double.IsInfinity(clock.Shown)) break;
            if (r > 0)
            {
                title.Say(clock.Shown, story.Title);
                foreach (var row in table.Cells.Take(n)) { row[1].Say(clock.Shown, "\u2013"); row[2].Say(clock.Shown, "\u2013"); }
                foreach (var cell in table.Cells[n].Skip(1)) cell.Say(clock.Shown, "");
            }
            var names = Enumerable.Range(0, cores).Select(c => cores == 1 ? "Core" : $"Core {c + 1}").Concat(jobs.Select(j => j.Name)).ToList();
            var under = Enumerable.Repeat("", cores).Concat(jobs.Select(j => story.Id == "priority" ? $"needs {N(j.Needs)}, no. {j.Priority}" : j.Arrives > 0 ? $"needs {N(j.Needs)}, at {N(j.Arrives)}" : $"needs {N(j.Needs)}")).ToList();
            var chart = new LaneChart(sheet, clock, 4, chartTop, chartWide, chartHigh, names, plan.Total, numbers, l.Unit, false, under, r == 0 ? "" : story.Id + " ");
            double c0 = 8, c1 = chart.Room - 8;
            foreach (var turn in plan.Turns)
            {
                string colour = JobColours[turn.Job % JobColours.Length];
                chart.Block(new LaneBlock(turn.Core, turn.From, turn.To, "core", ""), c0, c1, jobs[turn.Job].Name, colour + "-soft", colour, "ink", false, 25, 17.5);
                chart.Block(new LaneBlock(cores + turn.Job, turn.From, turn.To, "runs", ""), c0, c1, "runs", colour + "-soft", colour, "ink", false, 22, 17.5);
            }
            for (int i = 0; i < n; i++)
            {
                double from = jobs[i].Arrives;
                foreach (var turn in plan.Turns.Where(t => t.Job == i))
                {
                    if (turn.From > from + 1e-9) chart.Block(new LaneBlock(cores + i, from, turn.From, "waits", ""), c0, c1, $"waits {N(turn.From - from)}", "none", "warn", "ink", true, 22, 17.5);
                    from = turn.To;
                }
                double done = clock.T(jobs[i].Arrives + plan.Around[i]);
                if (double.IsInfinity(done)) continue;
                table.Cells[i][1].Say(done, N(plan.Waits[i])).Pulse(done);
                table.Cells[i][2].Say(done, N(plan.Around[i]));
                sounds.Add((done, "tick"));
            }
            if (double.IsInfinity(clock.Done)) continue;
            double t = clock.Done + 0.35;
            table.Cells[n][1].Say(t, N(plan.AverageWait)).Pulse(t);
            table.Cells[n][2].Say(t, N(plan.AverageAround)).Pulse(t);
            sounds.Add((t, "ding"));
            if (compared)
            {
                if (r == 0) list!.Show(t + 0.1);
                double y = listTop + 40 + r * 42;
                sheet.Label(tableLeft, y, tableWide - 110, story.Title, Fit(story.Title, 24, tableWide - 116), "ink", "left").Show(t + 0.2).Name = $"rule {story.Id}";
                sheet.Label(tableLeft + tableWide - 44, y, 104, N(plan.AverageWait), 30, "ink", "right", "bold").Show(t + 0.2, "pop", 0.35).Name = $"average {story.Id}";
                averages.Add((plan.AverageWait, y));
                // When all are there, the best is marked.
                if (r == stories.Count - 1)
                    foreach (var best in averages.Where(a => a.Wait <= averages.Min(b => b.Wait) + 1e-9)) sheet.Icon(tableLeft + tableWide - 20, best.Y, 28, "tick", "good").Show(t + 0.7, "pop", 0.35).Name = "best";
            }
            end = Math.Max(end, t + 0.8);
        }
        Notes(sheet, l, times.At);
        return new FigurePlan(sheet) { Steps = times.At, End = Math.Max(end, 1) + 0.3, Sounds = sounds.OrderBy(s => s.Item1).ToList() };
    }
}
