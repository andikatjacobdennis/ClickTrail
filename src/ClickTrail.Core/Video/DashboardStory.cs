using System.Globalization;

namespace ClickTrail.Core.Video;

/// <summary>What a line does at its limit: where it is over it, at which values the alert comes, and at which it is over again.</summary>
/// <param name="Over">The stretches beyond the limit, as places along the labels (2.6: between the third and the fourth), found on the straight way from one value to the next.</param>
/// <param name="Alerts">The values the alert comes at (counted from 0), and where the first value within the limit follows it; null when none does.</param>
internal sealed record LimitStory(IReadOnlyList<(double From, double To)> Over, IReadOnlyList<(int At, int? Ends)> Alerts);

/// <summary>An alert as it comes in the story: during which step (-1: at the start), on which chart, at which label, with which value, and when it is over again.</summary>
internal sealed record DashboardAlarm(int Step, int Chart, int At, double Value, int? Ends);

/// <summary>A dashboard after a step: each tile's number and what it is compared with, each chart's values, and how far each line has got.</summary>
internal sealed record DashboardState(IReadOnlyList<(double Value, double? Before)> Tiles, IReadOnlyList<IReadOnlyList<double>> Charts, IReadOnlyList<int> Reached);

/// <summary>A dashboard's story: how it stands at the start and after each step, and the alerts that come.</summary>
internal sealed record DashboardStory(IReadOnlyList<DashboardState> States, IReadOnlyList<DashboardAlarm> Alarms, IReadOnlyList<string> Problems)
{
    public static bool Beyond(DashboardChart c, double value) => c.Limit is { } limit && (c.Below ? value < limit - 1e-9 : value > limit + 1e-9);

    /// <summary>Where a line passes its limit and when the alert comes: at the first value beyond it, or after as many in a row as the alert waits for.</summary>
    public static LimitStory AtLimit(DashboardChart c)
    {
        var over = new List<(double From, double To)>();
        var alerts = new List<(int, int?)>();
        if (c.Limit is not { } limit) return new LimitStory(over, alerts);
        int row = 0, wait = Math.Max(1, c.Alert?.After ?? 1);
        double? from = null;
        int? open = null;
        for (int i = 0; i < c.Values.Count; i++)
        {
            bool beyond = Beyond(c, c.Values[i]);
            double Crossing() => i - 1 + (limit - c.Values[i - 1]) / (c.Values[i] - c.Values[i - 1]);
            if (beyond && from is null) from = i == 0 ? 0 : Crossing();
            if (!beyond && from is { } start) { over.Add((start, Crossing())); from = null; }
            row = beyond ? row + 1 : 0;
            if (row == wait) open = i;
            if (!beyond && open is { } at) { alerts.Add((at, i)); open = null; }
        }
        if (from is { } last) over.Add((last, c.Values.Count - 1));
        if (open is { } still) alerts.Add((still, null));
        return new LimitStory(over, alerts);
    }

    /// <summary>The place of a label: its own words first; else "highest", "lowest" or "last" of what is shown; -1 when there is none.</summary>
    public static int PlaceOf(DashboardChart c, string? label, IReadOnlyList<double> values, int reached)
    {
        if (string.IsNullOrWhiteSpace(label)) return -1;
        int own = c.Labels.FindIndex(l => Same(l, label));
        if (own >= 0) return own;
        var seen = values.Take(Math.Min(values.Count, reached + 1)).ToList();
        if (seen.Count == 0) return -1;
        return label.Trim().ToLowerInvariant() switch { "highest" => seen.IndexOf(seen.Max()), "lowest" => seen.IndexOf(seen.Min()), "last" => seen.Count - 1, _ => -1 };
    }

    public static bool Same(string? a, string? b) => a is not null && b is not null && string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>The dashboard at the start and after each step.</summary>
    public static DashboardStory Follow(Dashboard v)
    {
        var problems = new List<string>();
        int ChartOf(string? name) => v.Charts.FindIndex(c => Same(c.Name, name));
        int TileOf(string? name) => v.Tiles.FindIndex(t => Same(t.Name, name));
        string Known() => string.Join(", ", v.Tiles.Select(t => t.Name).Concat(v.Charts.Select(c => c.Name)).Where(n => n.Length > 0).Select(n => $"\"{n}\""));

        var charts = v.Charts.Select(c => c.Values.ToList()).ToList();
        var reached = new int[v.Charts.Count];
        for (int c = 0; c < v.Charts.Count; c++)
        {
            var chart = v.Charts[c];
            int last = Math.Max(0, chart.Values.Count - 1);
            reached[c] = last;
            if (chart.Type != DashboardChartKind.Line) continue;
            bool goesOn = v.Steps.Any(s => s.Run is { } run && (All(run) || chart.Labels.Any(l => Same(l, run))));
            if (chart.Until is { } until)
            {
                int to = PlaceOf(chart, until, chart.Values, last);
                if (to < 0) problems.Add($"\"until\" of \"{chart.Name}\" is \"{until}\", which is not one of its \"labels\".");
                else reached[c] = to;
                if (to >= 0 && to < last && !goesOn) problems.Add($"\"{chart.Name}\" stops at \"{until}\" and no step lets it go on: {{ \"run\": \"all\" }} does.");
            }
            else if (goesOn) reached[c] = 0;
        }
        (double Value, double? Before) First(DashboardTile t)
        {
            int of = ChartOf(t.Of);
            if (of >= 0) return (charts[of].ElementAtOrDefault(reached[of]), t.Before ?? (charts[of].Count > 0 ? charts[of][0] : null));
            var values = t.Values ?? new();
            return (t.Value ?? values.LastOrDefault(), t.Before ?? (values.Count > 1 ? values[^2] : null));
        }
        var tiles = v.Tiles.Select(First).ToList();

        DashboardState Now() => new(tiles.ToList(), charts.Select(c => (IReadOnlyList<double>)c.ToList()).ToList(), reached.ToArray());
        var states = new List<DashboardState> { Now() };
        for (int k = 0; k < v.Steps.Count; k++)
        {
            var s = v.Steps[k];
            string at = $"step {k + 1}";
            if (s.Run is { } run)
            {
                bool found = false, moved = false;
                for (int c = 0; c < v.Charts.Count; c++)
                {
                    if (v.Charts[c].Type != DashboardChartKind.Line) continue;
                    int to = All(run) ? v.Charts[c].Values.Count - 1 : v.Charts[c].Labels.FindIndex(l => Same(l, run));
                    if (to < 0) continue;
                    found = true;
                    if (to > reached[c]) (reached[c], moved) = (to, true);
                }
                if (!v.Charts.Any(c => c.Type == DashboardChartKind.Line)) problems.Add($"{at} runs \"{run}\", and there is no line chart to go on.");
                else if (!found) problems.Add($"{at} runs \"{run}\", which is not a label of a line chart; \"all\" goes to the end.");
                else if (!moved) problems.Add($"{at} runs \"{run}\", which the lines have reached by then: the steps go forward.");
            }
            foreach (var (name, given) in s.Set ?? new())
            {
                int tile = TileOf(name), chart = ChartOf(name);
                if (tile >= 0)
                {
                    if (v.Tiles[tile].Of is not null) problems.Add($"{at} sets \"{name}\", which follows \"{v.Tiles[tile].Of}\": \"run\" lets it go on.");
                    else if (given.Count != 1 || !given.TryGetValue("", out double now)) problems.Add($"{at} sets \"{name}\", a tile: give it one number (\"{name}\": 120).");
                    else if (!double.IsFinite(now)) problems.Add($"{at} sets \"{name}\" to something that is not a number.");
                    // Compared with a fixed number, or else with the number before.
                    else tiles[tile] = (now, v.Tiles[tile].Before ?? tiles[tile].Value);
                }
                else if (chart < 0) problems.Add($"{at} sets \"{name}\", which is not on the dashboard ({Known()}).");
                else if (v.Charts[chart].Type == DashboardChartKind.Line) problems.Add($"{at} sets \"{name}\", a line: give it all its \"values\", and let it go on with \"run\".");
                else
                    foreach (var (label, value) in given)
                    {
                        int place = v.Charts[chart].Labels.FindIndex(l => Same(l, label));
                        if (label.Length == 0) problems.Add($"{at} sets \"{name}\", a chart: say which values ({{ \"{v.Charts[chart].Labels.FirstOrDefault() ?? "Pune"}\": 120 }}).");
                        else if (place < 0 || place >= charts[chart].Count) problems.Add($"{at} sets \"{label}\" of \"{name}\", which is not one of its \"labels\".");
                        else if (!double.IsFinite(value) || value < 0) problems.Add($"{at} sets \"{label}\" of \"{name}\" to a number below 0, which cannot be drawn.");
                        else charts[chart][place] = value;
                    }
            }
            for (int t = 0; t < tiles.Count; t++)
                if (ChartOf(v.Tiles[t].Of) is >= 0 and var of) tiles[t] = (charts[of].ElementAtOrDefault(reached[of]), tiles[t].Before);
            foreach (var (name, label) in s.Mark ?? new())
            {
                int chart = ChartOf(name);
                if (chart < 0) problems.Add(TileOf(name) >= 0 ? $"{at} marks \"{name}\", a tile: \"focus\": \"{name}\" calls it out." : $"{at} marks a value of \"{name}\", which is not a chart of the dashboard ({Known()}).");
                else
                {
                    int place = PlaceOf(v.Charts[chart], label, charts[chart], reached[chart]);
                    if (place < 0) problems.Add($"{at} marks \"{label}\", which is not one of the \"labels\" of \"{name}\" (nor \"highest\", \"lowest\" or \"last\").");
                    else if (place > reached[chart]) problems.Add($"{at} marks \"{label}\", which the line \"{name}\" has not reached by then: \"run\" goes first.");
                }
            }
            foreach (var name in s.Focus ?? new())
                if (TileOf(name) < 0 && ChartOf(name) < 0) problems.Add($"{at} is about \"{name}\", which is not on the dashboard ({Known()}).");
            if (s.Run is null && s.Note is null && s.Set is not { Count: > 0 } && s.Mark is not { Count: > 0 } && s.Focus is not { Count: > 0 }) problems.Add($"{at} says nothing: give it \"run\", \"set\", \"mark\", \"focus\" or a \"note\".");
            states.Add(Now());
        }

        // The alerts: a line's when it gets to the value, a bar chart's when a step (or the start) puts a bar over the limit.
        var alarms = new List<DashboardAlarm>();
        for (int c = 0; c < v.Charts.Count; c++)
        {
            var chart = v.Charts[c];
            if (chart.Limit is null) continue;
            if (chart.Type == DashboardChartKind.Line)
            {
                foreach (var (i, ends) in AtLimit(chart).Alerts)
                {
                    int step = states.FindIndex(s => s.Reached[c] >= i) - 1;
                    if (step >= -1) alarms.Add(new DashboardAlarm(step, c, i, chart.Values[i], ends is { } e && e <= reached[c] ? ends : null));
                }
            }
            else if (chart.Type == DashboardChartKind.Bar)
            {
                bool before = false;
                for (int k = 0; k < states.Count; k++)
                {
                    var values = states[k].Charts[c];
                    int worst = -1;
                    for (int i = 0; i < values.Count; i++) if (Beyond(chart, values[i]) && (worst < 0 || (chart.Below ? values[i] < values[worst] : values[i] > values[worst]))) worst = i;
                    if (worst >= 0 && !before) alarms.Add(new DashboardAlarm(k - 1, c, worst, values[worst], null));
                    if (worst < 0 && before) alarms[^1] = alarms[^1] with { Ends = k - 1 };
                    before = worst >= 0;
                }
            }
        }
        return new DashboardStory(states, alarms.OrderBy(a => a.Step).ThenBy(a => a.At).ToList(), problems);
    }

    public static bool All(string? text) => Same(text, "all") || Same(text, "true");

    // ------------------------------------------------------------------ numbers

    /// <summary>How many places after the point the numbers need, up to <paramref name="most"/>.</summary>
    public static int Places(IEnumerable<double> values, int most = 2)
    {
        var all = values.ToList();
        for (int d = 0; d < most; d++)
        {
            double by = Math.Pow(10, d);
            if (all.All(x => Math.Abs(x * by - Math.Round(x * by)) < 1e-6 * Math.Max(1, Math.Abs(x)))) return d;
        }
        return most;
    }

    /// <summary>How a number has changed: 1 up, -1 down, 0 not; and by how much, in per cent of what it was (of a percentage: in points; from 0: as a number).</summary>
    public static (int Way, string By) Change(double now, double before, string? suffix, Func<double, string> write, NumberStyle style)
    {
        double by = now - before;
        if (Math.Abs(by) < 1e-9) return (0, "");
        int way = Math.Sign(by);
        double size = Math.Abs(by);
        if (suffix?.Contains('%') == true)
        {
            string points = style.Write(size, Places(new[] { Math.Round(size, 2) }));
            return (way, points == "1" ? "1 point" : points + " points");
        }
        if (Math.Abs(before) < 1e-9) return (way, write(size));
        double part = size / Math.Abs(before) * 100, round = Math.Round(part, part >= 100 ? 0 : 1);
        return (way, round == 0 ? "less than 0.1%".Replace(".", style.Decimal) : style.Write(round, Places(new[] { round }, 1)) + "%");
    }

    /// <summary>Each part's share of the whole in full per cent, rounded so that together they are 100.</summary>
    public static int[] Shares(IReadOnlyList<double> values)
    {
        double sum = values.Sum();
        if (!(sum > 0)) return new int[values.Count];
        var exact = values.Select(x => x / sum * 100).ToList();
        var made = exact.Select(x => (int)Math.Floor(x + 1e-9)).ToArray();
        // What is left over goes to those that lost the most.
        foreach (int i in Enumerable.Range(0, values.Count).OrderByDescending(i => exact[i] - made[i]).ThenBy(i => i).Take(Math.Clamp(100 - made.Sum(), 0, values.Count))) made[i]++;
        return made;
    }
}
