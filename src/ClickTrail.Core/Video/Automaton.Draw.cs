namespace ClickTrail.Core.Video;

public sealed partial class AutomatonFamily
{
    protected override ScenePlan Plan(Automaton a, Scene s, PlanInput input)
    {
        var work = new AutomatonWork(a);
        var runs = work.Inputs.Select(work.Run).ToList();
        var sheet = LanesFamily.Sheet(input);
        bool tall = input.Tall, hand = ByHand.Is(s.Write), noted = a.Steps.Any(x => x.Note is { Length: > 0 });
        double W = sheet.Width, H = sheet.Height, listWide = runs.Count > 1 && !tall ? 300 : 0, listHigh = runs.Count > 1 && tall ? 46 * runs.Count + 14 : 0;

        // ---------------------------------------------------------------- the states
        double top = 128 + listHigh, bottom = H - (noted ? 88 : 10) - 66, left = 60, right = W - listWide - 10;
        int across = tall ? 3 : work.States.Count <= 4 ? 4 : work.States.Count <= 8 ? 5 : 6, down = tall ? Math.Clamp((work.States.Count + 1) / 2, 2, 6) : work.States.Count <= 3 ? 1 : work.States.Count <= 8 ? 3 : 4;
        // The way from the start on runs across a wide frame, and down an upright one.
        var cells = tall ? work.Places(down, across) : work.Places(across, down);
        var spot = cells.Select(c => tall ? (C: c.Row, R: c.Column) : (C: c.Column, R: c.Row)).ToArray();
        // Columns and rows nobody stands in take no room.
        int[] cs = spot.Select(p => p.C).Distinct().OrderBy(c => c).ToArray(), rs = spot.Select(p => p.R).Distinct().OrderBy(r => r).ToArray();
        // Few states are drawn large.
        double big = work.States.Count <= 3 ? 1.3 : work.States.Count <= 5 ? 1.15 : 1, name = 27 * big;
        double widest = work.States.Max(n => FigureKit.WidthOf(n, name)) * (hand ? 1.22 : 1), bw = Math.Max(92 * big, widest + 44 * big), bh = widest > 64 * big ? 78 * big : 92 * big;
        double stepX = cs.Length < 2 ? 0 : Math.Min((tall ? 330 : 360) * big, (right - left - bw - 40) / (cs.Length - 1)), stepY = rs.Length < 2 ? 0 : Math.Min(230 * big, (bottom - top - bh - 60) / (rs.Length - 1));
        if (stepX > 0 && bw > stepX - 74) bw = Math.Max(80, stepX - 74);
        double midX = (left + right) / 2, midY = (top + bottom) / 2 + 8;
        var states = new Figure[work.States.Count];
        var inner = new Figure?[work.States.Count];
        double clock = 0.1, one = hand ? 0.62 : 0.06;
        var order = Enumerable.Range(0, states.Length).OrderBy(k => k == work.Start ? 0 : 1).ThenBy(k => cells[k].Column).ThenBy(k => cells[k].Row).ToList();
        foreach (int k in order)
        {
            double x = midX + (Array.IndexOf(cs, spot[k].C) - (cs.Length - 1) / 2.0) * stepX, y = midY + (Array.IndexOf(rs, spot[k].R) - (rs.Length - 1) / 2.0) * stepY;
            var f = states[k] = sheet.Box(x, y, bw, bh, work.States[k], "panel", "line", "ink", LanesFamily.Fit(work.States[k], name, bw - 30));
            (f.Shape, f.Font, f.Name, f.Thick, f.Pad) = (bw > bh + 8 ? "pill" : "circle", "semibold", $"state {work.States[k]}", 3, 8);
            f.Show(clock, "pop", hand ? 0.5 : 0.35);
            clock += one;
            if (!work.Accept.Contains(k)) continue;
            // An accepting state has two rings.
            var ring = inner[k] = sheet.Box(x, y, bw - 14, bh - 14, "", "none", "line");
            (ring.Shape, ring.Thick, ring.Name) = (f.Shape, 2.4, $"ring {work.States[k]}");
            ring.On(f);
            if (hand) { ring.Show(clock, "draw", 0.4); clock += 0.45; }
        }

        // ---------------------------------------------------------------- the ways
        var spots = new LabelSpots(4, 96 + listHigh, right + 6, bottom + 40);
        foreach (var f in states) spots.Box(f.X, f.Y, bw + 4, bh + 4);
        var begin = sheet.Box(states[work.Start].X - (tall ? 0 : bw / 2 + 62), states[work.Start].Y - (tall ? bh / 2 + 54 : 0), 4, 4, "", "none", "none");
        begin.Shape = "none";
        var entry = sheet.Link(begin, states[work.Start], "straight", "soft", 3.4);
        entry.Name = "start";
        entry.Show(clock, "draw", 0.35);
        clock += hand ? 0.4 : 0.05;
        spots.Line(begin.X, begin.Y, states[work.Start].X, states[work.Start].Y);
        var links = new Dictionary<(int From, int To), (Figure Way, Figure Text)>();
        var pairs = work.Moves.Select(m => (m.From, m.To)).Distinct().ToList();
        var shown = new List<((int From, int To) Pair, Figure Way, string Text)>();
        foreach (var pair in pairs)
        {
            var names = work.Moves.Where(m => (m.From, m.To) == pair).SelectMany(m => m.On.Count == 0 ? new[] { "ε" } : m.On).Distinct().ToList();
            string text = string.Join(", ", names.Select(AutomatonWork.Shown));
            bool over = pair.From != pair.To && Enumerable.Range(0, states.Length).Any(k => k != pair.From && k != pair.To
                && AutomatonWork.Over((spot[k].C, spot[k].R), (spot[pair.From].C, spot[pair.From].R), (spot[pair.To].C, spot[pair.To].R)));
            bool back = pair.From != pair.To && pairs.Contains((pair.To, pair.From));
            var way = sheet.Link(states[pair.From], states[pair.To], pair.From == pair.To || !over && !back ? "straight" : "arc", "soft", 3);
            if (way.Route == "arc") way.Bend = over ? 0.62 : 0.24;
            if (pair.From == pair.To) way.FromSide = FreeSide(pair.From, pairs, spot, work.Start, tall);
            way.Name = $"way {work.States[pair.From]} {work.States[pair.To]}";
            way.Layer = -1;
            spots.Way(way.Points(99));
            shown.Add((pair, way, text));
        }
        foreach (var (pair, way, text) in shown)
        {
            double size = LanesFamily.Fit(text, 26 * Math.Min(1.15, big), 170), w = FigureKit.WidthOf(text, size) * (hand ? 1.2 : 1) + 10, h = size * 1.25;
            var (x, y) = spots.Place(Beside(way.Points(99), w, h, pair.From == pair.To), w, h, 8);
            var label = sheet.Label(x, y, w + 8, text, size, "ink", "center", "semibold");
            (label.Name, label.Layer, label.Pad) = ($"on {work.States[pair.From]} {work.States[pair.To]}", 2, 0);
            links[pair] = (way, label);
            way.Show(clock, "draw", hand ? 0.5 : 0.45);
            label.Show(clock + (hand ? 0.52 : 0.2), hand ? "type" : "fade", hand ? 0.25 : 0.3);
            clock += hand ? 0.85 : 0.04;
        }
        double built = clock + (hand ? 0.1 : 0.5);

        // ---------------------------------------------------------------- the inputs
        double cellWide = Math.Min(work.Words ? 170 : 56, (right - left - 130) / Math.Max(1, runs.Max(r => Math.Max(1, r.Input.Count)))), tapeY = 44 + listHigh;
        var tapes = new List<(Figure[] Cells, Figure? Empty)>();
        for (int r = 0; r < runs.Count; r++)
        {
            int n = runs[r].Input.Count;
            var row = new Figure[n];
            double from = (left + right) / 2 - n * cellWide / 2 + cellWide / 2;
            for (int i = 0; i < n; i++)
            {
                row[i] = sheet.Box(from + i * cellWide, tapeY, cellWide - 5, 54, runs[r].Input[i], "panel", "line", "ink", LanesFamily.Fit(runs[r].Input[i], 29, cellWide - 18, true));
                (row[i].Font, row[i].Corner, row[i].Name, row[i].Pad) = ("code", 8, $"input {r + 1} symbol {i + 1}", 3);
                if (r > 0) row[i].Opacity = 0; else row[i].Show(0.1, "fade", 0.3);
            }
            Figure? empty = null;
            if (n == 0)
            {
                empty = sheet.Label((left + right) / 2, tapeY, 300, "(nothing)", 28, "soft");
                empty.Name = $"input {r + 1} symbol 1";
                if (r > 0) empty.Opacity = 0; else empty.Show(0.1, "fade", 0.3);
            }
            tapes.Add((row, empty));
        }
        double CaptionAt(int r) => (left + right) / 2 - Math.Max(runs[r].Input.Count * cellWide, runs[r].Input.Count == 0 ? 130 : 0) / 2 - 62;
        var caption = sheet.Label(CaptionAt(0), tapeY, 100, "input", 25, "soft");
        caption.Name = "caption";
        var marker = sheet.Box(tapes[0].Cells.FirstOrDefault()?.X ?? (left + right) / 2, tapeY + 40, 22, 15, "", "accent", "none");
        (marker.Shape, marker.Name) = ("triangle", "marker");
        marker.Opacity = 1;
        // The list of inputs at the side: what each came to.
        var signs = new (double X, double Y)[runs.Count];
        for (int r = 0; r < runs.Count && runs.Count > 1; r++)
        {
            double y = tall ? 22 + r * 46 : top + 26 + r * 54, x = tall ? W / 2 - 190 : W - listWide + 60;
            string text = Written(work, runs[r].Input);
            var line = sheet.Label(x, y, tall ? 380 : listWide - 70, text.Length == 0 ? "(nothing)" : text, LanesFamily.Fit(text, 27, (tall ? 380 : listWide - 70) - 6, true), "soft", "left", "code");
            line.Name = $"line {r + 1}";
            line.Show(0.1, "fade", 0.3);
            signs[r] = (x - 28, y);
        }

        // ---------------------------------------------------------------- what each step reads
        var acts = new List<(int Step, int Run, int Symbol)>();   // symbol −1: the start of an input; the input's length: what it comes to
        var given = a.Steps.Count > 0 ? a.Steps : Enumerable.Range(0, Math.Max(1, runs[0].Steps.Count)).Select(_ => new AutomatonStep { Run = "next" }).Concat(runs.Skip(1).Select(_ => new AutomatonStep { Run = "end" })).ToList();
        {
            int run = 0, next = 0;
            bool begun = true;
            for (int k = 0; k < given.Count; k++)
            {
                var (many, every) = Asked(given[k].Run) ?? (0, false);
                while (many > 0 && run < runs.Count)
                {
                    if (!begun) { acts.Add((k, run, -1)); begun = true; }
                    int n = runs[run].Steps.Count;
                    for (; many > 0 && next < n; next++) { acts.Add((k, run, next)); if (many != int.MaxValue) many--; }
                    if (next < n) break;
                    acts.Add((k, run, int.MaxValue));
                    (run, next, begun) = (run + 1, 0, false);
                    if (!every) break;
                }
            }
        }
        double Pace(int step) { int n = acts.Count(x => x.Step == step && x.Symbol is >= 0 and < int.MaxValue); return n <= 2 ? 1.35 : n <= 5 ? 0.95 : 0.7; }
        double Takes((int Step, int Run, int Symbol) x) => x.Symbol == -1 ? 0.7 : x.Symbol == int.MaxValue ? 0.7 : Pace(x.Step);
        var at = input.Steps(given.Select(x => x.At).ToList(), Enumerable.Range(0, given.Count).Select(k => Math.Max(0.4, acts.Where(x => x.Step == k).Sum(Takes))).ToList(), 1, built + 0.3, 0.7);
        for (int k = 0; k < at.Length; k++) at[k] = Math.Max(at[k], k == 0 ? built : at[k - 1] + acts.Where(x => x.Step == k - 1).Sum(Takes));

        var now = sheet.Label((left + right) / 2, bottom + 34, right - left, "", 28, "ink");
        now.Name = "now";
        // What an input came to stands in the middle, with its sign before it.
        var verdict = new LanesFamily.Verdict(sheet, left, bottom + 34, right - left, 1);
        var lit = new HashSet<int>();
        void Lit(int k, double t, bool on, string colour = "accent")
        {
            if (on) lit.Add(k); else lit.Remove(k);
            states[k].Paint(t, on ? colour + "-soft" : "panel", on ? colour : "line", thick: on ? 5.5 : 3, seconds: 0.22);
            inner[k]?.Paint(t, edge: on ? colour : "line", seconds: 0.22);
        }
        void Begin(int run, double t)
        {
            foreach (int k in lit.Except(runs[run].First).ToList()) Lit(k, t, false);
            foreach (int k in runs[run].First) Lit(k, t, true);
            foreach (int m in runs[run].Free) Flash(m, t, 0.6);
        }
        void Flash(int move, double t, double seconds)
        {
            var (way, text) = links[(work.Moves[move].From, work.Moves[move].To)];
            way.Paint(t, edge: "accent", thick: 5.5, seconds: 0.15).Paint(t + seconds, edge: "soft", thick: 3, seconds: 0.3);
            text.Paint(t, ink: "accent", seconds: 0.15).Paint(t + seconds, ink: "ink", seconds: 0.3);
        }
        Begin(0, built - 0.3);
        var time = (double[])at.Clone();
        double end = built;
        foreach (var act in acts)
        {
            double t = time[act.Step], takes = Takes(act);
            time[act.Step] += takes;
            end = Math.Max(end, t + takes);
            var run = runs[act.Run];
            if (act.Symbol == -1)
            {
                // The next input: its tape takes the place of the last one, and the machine is back at its start.
                foreach (var f in tapes[act.Run - 1].Cells.Append(tapes[act.Run - 1].Empty).OfType<Figure>()) f.Hide(t, 0.2);
                foreach (var f in tapes[act.Run].Cells.Append(tapes[act.Run].Empty).OfType<Figure>()) f.Fade(t + 0.22, 1, 0.3);
                marker.Move(t + 0.05, tapes[act.Run].Cells.FirstOrDefault()?.X ?? (left + right) / 2, seconds: 0.35);
                caption.Move(t + 0.05, CaptionAt(act.Run), seconds: 0.35);
                verdict.Clear(t + 0.1);
                Begin(act.Run, t + 0.15);
                continue;
            }
            if (act.Symbol == int.MaxValue)
            {
                now.Say(t, "", 0.15);
                string said = run.Accepted ? $"Accepted: {run.Why}" : $"Refused: {run.Why}";
                double long_ = Math.Min(right - left, FigureKit.WidthOf(said, 27) * (hand ? 1.22 : 1.04) + 60), from = Math.Max(10, (left + right) / 2 - long_ / 2);
                verdict = new LanesFamily.Verdict(sheet, from, bottom + 34, Math.Min(right + 30 - from, long_ + 20), 1);
                verdict.Say(t + 0.1, said, run.Accepted ? "good" : "bad");
                foreach (int k in run.Last.Where(k => !run.Accepted || work.Accept.Contains(k))) Lit(k, t + 0.1, true, run.Accepted ? "good" : "bad");
                if (runs.Count > 1) { var sign = sheet.Icon(signs[act.Run].X, signs[act.Run].Y, 32, run.Accepted ? "tick" : "cross", run.Accepted ? "good" : "bad"); sign.Name = $"sign {act.Run + 1}"; sign.Show(t + 0.1, "pop", 0.35); }
                continue;
            }
            var step = run.Steps[act.Symbol];
            var cell = tapes[act.Run].Cells[act.Symbol];
            if (act.Symbol > 0) marker.Move(t, cell.X, seconds: Math.Min(0.3, takes * 0.3));
            cell.Paint(t, "accent-soft", "accent", thick: 3.5, seconds: 0.18).Paint(t + takes, "head", "line", "soft", 2, 0.25);
            string read = work.Words ? step.Symbol : $"\"{step.Symbol}\"";
            now.Say(t, step.After.Count == 0 ? $"{read}: no way from {work.Named(step.Before)}" : work.Single ? step.Before[0] == step.After[0] ? $"{read}: stays in {work.Named(step.After)}" : $"{read}: from {work.Named(step.Before)} to {work.Named(step.After)}" : $"{read}: can be in {work.Named(step.After)}", 0.2);
            double go = t + takes * 0.26, rides = Math.Min(0.62, takes * 0.46), there = go + rides;
            foreach (int m in step.Taken)
            {
                Flash(m, go - 0.08, takes * 0.62);
                var dot = sheet.Box(0, 0, 20, 20, "", "accent", "none");
                (dot.Shape, dot.Layer, dot.Name) = ("circle", 3, "token");
                dot.Ride(links[(work.Moves[m].From, work.Moves[m].To)].Way, go, rides).Show(go, "none");
                dot.Hide(there - 0.05, 0.12);
            }
            if (step.After.Count == 0) { foreach (int k in step.Before) Lit(k, go, true, "bad"); cell.Paint(t + takes * 0.3, "bad-soft", "bad", seconds: 0.2); }
            else
            {
                foreach (int k in step.Before.Except(step.After)) Lit(k, there - 0.05, false);
                foreach (int k in step.After.Except(step.Before)) Lit(k, there - 0.05, true);
            }
        }
        LanesFamily.Notes(sheet, a.Steps.Select(x => new LaneStep { Note = x.Note }).ToList(), at);
        var sounds = new List<(double, string)>();
        if (hand) sounds.AddRange(ByHand.Sounds(ByHand.Strokes(sheet).Where(x => x.Start < built).Select(x => (x.Start, x.Seconds)), s.Write!));
        foreach (var act in acts) if (act.Symbol == int.MaxValue) { int first = acts.FindIndex(x => x == act); double t = at[act.Step] + acts.Take(first).Where(x => x.Step == act.Step).Sum(Takes); sounds.Add((t + 0.1, runs[act.Run].Accepted ? "ding" : "hit")); }
        var lost = work.Lost();
        return new FigurePlan(sheet)
        {
            Steps = at, End = end + 0.5, Sounds = sounds,
            Notes = lost.Count == 0 ? Array.Empty<string>() : new[] { $"{LanesFamily.Listed(lost)} can never be reached from the start \"{work.States[work.Start]}\": is a move missing, or a name written in two ways?" },
        };
    }

    /// <summary>The side of a state where the fewest ways go: its own loop is drawn there.</summary>
    private static string FreeSide(int state, List<(int From, int To)> pairs, (int C, int R)[] spot, int start, bool tall)
    {
        var busy = new Dictionary<string, double> { ["top"] = 0, ["bottom"] = 0.1, ["right"] = 0.6, ["left"] = 0.7 };
        if (state == start) busy[tall ? "top" : "left"] += 3;
        foreach (var (f, t) in pairs)
        {
            int other = f == state ? t : t == state ? f : state;
            if (other == state) continue;
            double dx = spot[other].C - spot[state].C, dy = spot[other].R - spot[state].R, far = Math.Sqrt(dx * dx + dy * dy);
            busy["top"] += Math.Max(0, -dy / far);
            busy["bottom"] += Math.Max(0, dy / far);
            busy["left"] += Math.Max(0, -dx / far);
            busy["right"] += Math.Max(0, dx / far);
        }
        return busy.MinBy(b => b.Value).Key;
    }

    /// <summary>Places for the words of a way, beside its middle first; a loop has them at its far end.</summary>
    private static IEnumerable<(double X, double Y)> Beside(IReadOnlyList<(double X, double Y)> way, double w, double h, bool loop)
    {
        double cx = (way[0].X + way[^1].X) / 2, cy = (way[0].Y + way[^1].Y) / 2;
        foreach (double more in new[] { 0.0, 7.0, 16.0 })
            foreach (double share in loop ? new[] { 0.5, 0.35, 0.65 } : new[] { 0.5, 0.42, 0.58, 0.34, 0.66, 0.26, 0.74 })
            {
                var (x, y) = Links.Along(way, share);
                var (ax, ay) = Links.Along(way, share - 0.03);
                var (bx, by) = Links.Along(way, share + 0.03);
                double far = Math.Max(1e-6, Math.Sqrt((bx - ax) * (bx - ax) + (by - ay) * (by - ay))), nx = -(by - ay) / far, ny = (bx - ax) / far;
                double off = Math.Abs(nx) * w / 2 + Math.Abs(ny) * h / 2 + 5 + more;
                // Outside the bow first (a straight way has its words above it).
                double side = (x - cx) * nx + (y - cy) * ny, turn = Math.Abs(side) > 1 ? Math.Sign(side) : ny < -1e-6 || Math.Abs(ny) <= 1e-6 && nx > 0 ? 1 : -1;
                yield return (x + nx * off * turn, y + ny * off * turn);
                if (!loop) yield return (x - nx * off * turn, y - ny * off * turn);
            }
    }
}
