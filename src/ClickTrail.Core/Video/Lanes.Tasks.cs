using System.Text.RegularExpressions;

namespace ClickTrail.Core.Video;

public sealed partial class LanesFamily
{
    /// <summary>One way to write the code, and what comes of it.</summary>
    private sealed record TaskStory(LaneStory Story, AsyncRun Run, IReadOnlyList<string> Code);

    private static List<TaskStory> TaskStories(Lanes l)
    {
        var versions = new List<IReadOnlyList<string>> { l.Code };
        if (l.Then.Count > 0) versions.Add(l.Then);
        var runs = versions.Select(v => LaneAsyncs.Follow(v, l.Takes, l.Work, l.Language).Run).ToList();
        double rate = 6.5 / Math.Max(1e-9, runs.Max(r => r.Total));
        var stories = new List<TaskStory>();
        for (int k = 0; k < runs.Count; k++)
        {
            var run = runs[k];
            var beats = new List<LaneBeat>();
            var stops = new List<(string, double)>();
            double now = 0;
            foreach (var (at, line) in run.Lines)
            {
                beats.Add(new LaneBeat(now, now, 0.6, line));
                var goes = run.Waits.Where(w => w.Line == line).Select(w => (w.From, w.To, Waits: true)).Concat(run.Work.Where(w => w.Line == line).Select(w => (w.From, w.To, Waits: false))).OrderBy(w => w.From).ToList();
                foreach (var (from, to, waits) in goes)
                {
                    if (waits) stops.Add(("wait", beats.Count));
                    beats.Add(new LaneBeat(from, to, (to - from) * rate, line));
                    now = to;
                }
                stops.Add(($"line {line + 1}", beats.Count));
            }
            if (run.Total > now + 1e-9) beats.Add(new LaneBeat(now, run.Total, (run.Total - now) * rate));
            bool together = run.Calls.Any(a => run.Calls.Any(b => !ReferenceEquals(a, b) && b.From < a.To - 1e-9 && b.To > a.From + 1e-9));
            string title = run.Calls.Count < 2 ? "The code waits" : together ? "At the same time" : "One after another";
            if (k > 0 && title == stories[0].Story.Title) title += ", written another way";
            stories.Add(new TaskStory(new LaneStory(k == 0 ? "code" : "then", title, beats, stops), run, versions[k]));
        }
        return stories;
    }

    private static IEnumerable<string> TaskProblems(Lanes l)
    {
        int most = l.Then.Count > 0 ? 8 : 12;
        foreach (var (code, name) in new[] { (l.Code, "code"), (l.Then, "then") })
        {
            if (code.Count > most) yield return $"\"{name}\" has {code.Count} lines: at most {most} can be read beside the lanes.";
            for (int i = 0; i < code.Count; i++) if (code[i].Length > 60) yield return $"\"{name}\", line {i + 1} has {code[i].Length} letters: write it in at most 60, or on two lines.";
        }
        if (l.Takes.Count == 0) { yield return "say how long each call takes: \"takes\": { \"GetUser\": 3 }."; yield break; }
        foreach (var (name, value) in l.Takes.Concat(l.Work)) if (value <= 0) yield return $"\"{name}\" has to take more than 0.";
        foreach (var name in l.Takes.Keys.Concat(l.Work.Keys).Where(n => !Regex.IsMatch(n, @"^\w+$"))) yield return $"\"{name}\" is not the name of a call: write it as in the code, without brackets.";
        foreach (var name in l.Takes.Keys.Where(l.Work.ContainsKey)) yield return $"\"{name}\" is in \"takes\" and in \"work\": it is either waited for or done by the code itself.";
        foreach (var (code, name) in new[] { (l.Code, "code"), (l.Then, "then") })
        {
            if (code.Count == 0) continue;
            var (run, problems) = LaneAsyncs.Follow(code, l.Takes, l.Work, l.Language);
            foreach (var problem in problems) yield return $"\"{name}\": {problem}";
            if (problems.Count > 0) continue;
            if (run.Waits.Count == 0) yield return $"\"{name}\" never waits: write \"await\" where it waits for a call.";
            if (run.Calls.Count > 5) yield return $"\"{name}\" starts {run.Calls.Count} calls: show at most 5.";
        }
    }

    private static string DescribeTasks(Lanes l)
    {
        var numbers = NumberStyle.Plain;
        return string.Join(" ", TaskStories(l).Select(s =>
        {
            var waits = s.Run.Waits.Select(w => w.Line + 1).Distinct().ToList();
            return $"{s.Story.Title}: {Listed(s.Run.Calls.Select(c => $"{c.Name} takes {Took(l, c.To - c.From, numbers)}").ToList())}; the code waits in line{(waits.Count > 1 ? "s" : "")} {Listed(waits.Select(w => w.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToList())}, and all of it takes {Took(l, s.Run.Total, numbers)}.";
        }));
    }

    private static readonly string[] CallColours = { "info", "teal", "violet", "orange", "pink" };

    private ScenePlan PlanTasks(Lanes l, PlanInput input)
    {
        var sheet = Sheet(input);
        bool tall = input.Tall;
        var numbers = input.Numbers;
        double W = sheet.Width, H = sheet.Height, bottom = H - (Noted(l) ? 98 : 16);
        var stories = TaskStories(l);
        var times = TimesOf(l, stories.Select(s => s.Story).ToList(), input, replaced: false);
        double longest = stories.Max(s => s.Run.Total), between = tall ? 26 : 30, each = (bottom - between * (stories.Count - 1)) / stories.Count;
        var sounds = new List<(double, string)>();
        double end = times.End;
        var calls = l.Takes.Keys.ToList();
        int lines = stories.Max(s => s.Code.Count), letters = stories.Max(s => s.Code.Max(c => c.Length)) + 10, lanes = stories.Max(s => s.Run.Calls.Count) + 1;
        double codeWide = tall ? W - 8 : 700, codeHigh = Math.Min(tall ? each * 0.44 : each - 48, lines * (tall ? 24 : 27) * FigureKit.CodeLine + 30);
        double chartLeft = tall ? 4 : codeWide + 34, chartHigh = tall ? each - 44 - codeHigh - 10 : Math.Min(each - 46, 76 + lanes * 74.0);
        double used = tall ? each : 48 + Math.Max(codeHigh, chartHigh), shift = Math.Max(0, (each - used) * 0.4);

        for (int k = 0; k < stories.Count; k++)
        {
            var (story, run, code) = stories[k];
            var clock = times.Clocks[k];
            if (double.IsInfinity(clock.Shown)) break;
            double top = k * (each + between) + shift, shown = clock.Shown;
            string tag = k == 0 ? "" : "then ";
            void Come(Figure f) { if (shown > 0) f.Show(shown, "fade", 0.5); }

            // ------------------------------------------------------------ the code
            var title = sheet.Label(4, top + 18, W * 0.62, story.Title, 30, "ink", "left", "bold");
            title.Name = tag + "title";
            Come(title);
            var panel = sheet.CodeWindow(4, top + 46, codeWide, codeHigh, code, l.Language ?? "csharp", null, tall ? 24 : 27, true, lines, letters);
            panel.Window.Name = tag + "window";
            Come(panel.Window);
            for (int i = 0; i < clock.Parts.Count; i++)
            {
                var p = clock.Parts[i];
                if (p.Line < 0) continue;
                bool waits = p.V1 > p.V0 && run.Waits.Any(w => w.Line == p.Line && w.From < p.V1 - 1e-9 && w.To > p.V0 + 1e-9);
                panel.Mark(p.Line, p.Line, p.T0, p.T1 - 0.05, waits ? "warn" : "accent");
            }
            foreach (var group in run.Waits.GroupBy(w => w.Line))
            {
                double at = clock.Parts.Where(p => p.Line == group.Key && p.V1 > p.V0).Select(p => p.T0).DefaultIfEmpty(double.PositiveInfinity).First();
                if (double.IsInfinity(at)) continue;
                string says = "waits " + Took(l, group.Sum(w => w.To - w.From), numbers);
                double size = Math.Min(20, panel.LineHeight * 0.6), wide = FigureKit.WidthOf(says, size) + 28;
                var pill = sheet.Box(panel.Window.X + codeWide / 2 - 12 - wide / 2, panel.Y(group.Key), wide, Math.Min(32, panel.LineHeight - 4), says, "warn", "none", "on-warn", size).On(panel.Window);
                (pill.Shape, pill.Pad, pill.Font, pill.Layer, pill.Name) = ("pill", 2, "semibold", 4, $"{tag}waits {group.Key + 1}");
                pill.Show(at + 0.1, "pop", 0.3);
            }

            // ------------------------------------------------------------ the lanes
            double chartTop = tall ? top + 46 + codeHigh + 8 : top + 40;
            var many = run.Calls.GroupBy(c => c.Name).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
            var seen = new Dictionary<string, int>();
            var names = new List<string> { "the code" };
            foreach (var c in run.Calls) names.Add(many.Contains(c.Name) ? $"{c.Name} {seen[c.Name] = seen.GetValueOrDefault(c.Name) + 1}" : c.Name);
            var chart = new LaneChart(sheet, clock, chartLeft, chartTop, W - chartLeft - 4, Math.Min(chartHigh, 76 + names.Count * 74.0), names, longest, numbers, l.Unit, tag: tag);
            double c0 = 7, c1 = chart.Room - 7;
            foreach (var w in run.Waits) chart.Block(new LaneBlock(0, w.From, w.To, "wait", ""), c0, c1, "waits", "none", "warn", "ink", true, 24, 17.5);
            foreach (var w in run.Work) chart.Block(new LaneBlock(0, w.From, w.To, "work", ""), c0, c1, w.Name, "panel", "line", "ink", false, 24, 17.5);
            for (int i = 0; i < run.Calls.Count; i++)
            {
                var c = run.Calls[i];
                string colour = CallColours[calls.IndexOf(c.Name) % CallColours.Length];
                double starts = clock.Parts.Where(p => p.Line == c.Line).Select(p => p.T0).DefaultIfEmpty(double.PositiveInfinity).First();
                starts = Math.Max(starts, clock.T(c.From));
                if (double.IsInfinity(starts)) continue;
                // It has started, even while the time stands still for the next line.
                var p0 = chart.Place(i + 1, c.From, c.From, c0, c1);
                var dot = sheet.Box(p0.X + 7, p0.Y, 14, 14, "", colour, "none").On(chart.Frame);
                (dot.Shape, dot.Layer, dot.Name) = ("circle", 1, $"{tag}starts {names[i + 1]}");
                dot.Show(starts + 0.25, "pop", 0.3);
                chart.Block(new LaneBlock(i + 1, c.From, c.To, "call", ""), c0, c1, Took(l, c.To - c.From, numbers), colour + "-soft", colour, "ink", false, 24, 17.5);
                sounds.Add((starts + 0.25, "tick"));
            }

            // ------------------------------------------------------------ how long it took
            if (double.IsFinite(clock.Done))
            {
                double less = stories[0].Run.Total - run.Total;
                string sum = Took(l, run.Total, numbers) + (k == 0 ? "" : Math.Abs(less) < 1e-9 ? ", just as long" : less > 0 ? $", {Took(l, less, numbers)} less" : $", {Took(l, -less, numbers)} more");
                var all = sheet.Label(W - 24, top + 18, W * 0.36, sum, 32, k > 0 && less > 1e-9 ? "good" : "ink", "right", "bold").Show(clock.Done + 0.1, "pop", 0.4);
                all.Name = tag + "sum";
                sounds.Add((clock.Done + 0.1, "ding"));
                end = Math.Max(end, clock.Done + 0.8);
            }
            if (k > 0)
            {
                // The first way steps back while the second one runs, and is there again to compare them.
                foreach (var f in sheet.Figures.Where(f => f.Name is "window" or "chart" or "title" or "sum").ToList())
                {
                    f.Fade(shown, 0.6, 0.4);
                    if (double.IsFinite(clock.Done)) f.Fade(clock.Done + 0.2, 1, 0.4);
                }
            }
        }
        Notes(sheet, l, times.At);
        return new FigurePlan(sheet) { Steps = times.At, End = Math.Max(end, 1) + 0.3, Sounds = sounds.OrderBy(s => s.Item1).ToList() };
    }
}
