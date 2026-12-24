using System.Globalization;
using System.Text;

namespace ClickTrail.Core.Video;

/// <summary>How many copies of a service its load needs, at any moment between the values that are given.</summary>
internal static class ServiceScaling
{
    /// <summary>As many as it takes, but never fewer than the least or more than the most that are allowed.</summary>
    public static int Copies(ServiceScale s, double load) => (int)Math.Clamp(Math.Ceiling(load / s.Each - 1e-9), s.Min, Math.Max(s.Min, s.Max));

    /// <summary>The load at a moment: value 0, 1, 2 … and straight between them.</summary>
    public static double Load(ServiceScale s, double at)
    {
        int i = Math.Clamp((int)Math.Floor(at), 0, s.Load.Count - 1), next = Math.Min(i + 1, s.Load.Count - 1);
        return s.Load[i] + (s.Load[next] - s.Load[i]) * Math.Clamp(at - i, 0, 1);
    }

    /// <summary>The stretches with the same number of copies, in order: from when, until when, how many.</summary>
    public static IReadOnlyList<(double From, double To, int Copies)> Stretches(ServiceScale s)
    {
        // A copy comes the moment the load passes what the others can carry, and goes when they can carry it without it.
        var cuts = new SortedSet<double>(Enumerable.Range(0, s.Load.Count).Select(i => (double)i));
        for (int i = 0; i + 1 < s.Load.Count; i++)
            for (int c = 1; c <= s.Max; c++)
            {
                double line = c * s.Each, a = s.Load[i], b = s.Load[i + 1];
                if (a != b && (line - a) / (b - a) is > 0 and < 1 and var share) cuts.Add(i + share);
            }
        var points = cuts.ToList();
        var made = new List<(double From, double To, int Copies)>();
        for (int k = 0; k + 1 < points.Count; k++)
        {
            int copies = Copies(s, Load(s, (points[k] + points[k + 1]) / 2));
            if (made.Count > 0 && made[^1].Copies == copies) made[^1] = made[^1] with { To = points[k + 1] };
            else made.Add((points[k], points[k + 1], copies));
        }
        return made;
    }
}

/// <summary>Copies of a service that come and go with its load: the load on a chart, the copies under it.</summary>
public sealed partial class ServicesFamily
{
    private const int MostCopies = 10;

    private static IReadOnlyList<ServiceStep> ScaleSteps(Services v) => v.Steps.Count > 0 ? v.Steps : new[] { new ServiceStep { Run = "all" } };

    /// <summary>The moment a step goes to: a label, the number of a value (from 1), or the end; −1 when there is none.</summary>
    internal static int MomentOf(ServiceScale s, string run)
    {
        if (All(run)) return s.Load.Count - 1;
        int label = s.Labels?.FindIndex(l => Same(l, run)) ?? -1;
        if (label >= 0) return Math.Min(label, s.Load.Count - 1);
        return s.Labels is null && int.TryParse(run, NumberStyles.Integer, CultureInfo.InvariantCulture, out int number) && number >= 1 && number <= s.Load.Count ? number - 1 : -1;
    }

    private static IEnumerable<string> ScaleProblems(ServiceScale s, Services v)
    {
        foreach (var strange in Strangers(v, "\"scale\"", "run")) yield return strange;
        if (string.IsNullOrWhiteSpace(s.Service)) yield return "\"scale\" needs \"service\": the name of what is copied (\"Web\").";
        if (s.Load.Count < 2) { yield return "\"scale\" needs \"load\": two or more numbers, one for each moment ([120, 480, 900])."; yield break; }
        if (s.Load.Count > 24) yield return $"\"load\" has {s.Load.Count} values, and up to 24 can be read at once.";
        if (s.Load.Any(l => l < 0 || !double.IsFinite(l))) { yield return "every value of \"load\" must be 0 or more."; yield break; }
        if (!(s.Each > 0) || !double.IsFinite(s.Each)) { yield return "\"scale\" needs \"each\": how much of the load one copy can carry (200)."; yield break; }
        if (s.Labels is { } labels && labels.Count != s.Load.Count) yield return $"\"labels\" has {labels.Count} words for {s.Load.Count} values of \"load\": give one for each.";
        if (s.Min < 0 || s.Max < 1 || s.Min > s.Max) { yield return "\"min\" and \"max\" are the fewest and the most copies: \"min\": 1, \"max\": 5."; yield break; }
        int most = ServiceScaling.Stretches(s).Max(x => x.Copies);
        if (most > MostCopies) yield return $"the load needs {most} copies, and up to {MostCopies} can be drawn: let one carry more (\"each\"), or set \"max\".";
        int at = 0;
        for (int k = 0; k < v.Steps.Count; k++)
        {
            if (v.Steps[k].Run is not { } run) continue;
            int to = MomentOf(s, run);
            if (to < 0) yield return $"step {k + 1} runs \"{run}\", which is not {(s.Labels is null ? $"the number of a value (1 to {s.Load.Count}) or \"all\"" : $"one of the \"labels\" or \"all\"")}.";
            else if (to <= at) yield return $"step {k + 1} runs \"{run}\", which has passed by then: the steps go forward.";
            else at = to;
        }
        if (v.Steps.Count > 0 && v.Steps.All(x => x.Run is null)) yield return "no step lets the load go on: { \"run\": \"all\" } does.";
    }

    private static string DescribeScale(ServiceScale s, Services v)
    {
        string unit = s.Unit is { Length: > 0 } u ? " " + u : "";
        string said = $"Copies of {s.Service} come and go with its load; one can carry {Number(s.Each)}{unit}.";
        int before = -1;
        for (int i = 0; i < s.Load.Count; i++)
        {
            int copies = ServiceScaling.Copies(s, s.Load[i]);
            if (copies == before) continue;
            said += $" {(s.Labels is { } l && i < l.Count ? l[i] : $"Moment {i + 1}")}: {Number(s.Load[i])}{unit}, {copies} {(copies == 1 ? "copy" : "copies")}{(s.Load[i] > copies * s.Each + 1e-9 ? ", which is not enough" : "")}.";
            before = copies;
        }
        return said;
    }

    private static ScenePlan PlanScale(ServiceScale s, Services v, PlanInput input)
    {
        if (s.Load.Count < 2 || !(s.Each > 0) || s.Min < 0 || s.Max < Math.Max(1, s.Min)) return new FigurePlan(new FigureSheet()) { End = 1 };
        var steps = ScaleSteps(v);
        var stretches = ServiceScaling.Stretches(s);
        int most = Math.Min(MostCopies, stretches.Max(x => x.Copies)), last = s.Load.Count - 1;
        bool tall = input.Tall, noted = Noted(v);
        var style = input.Numbers;
        string unit = s.Unit is { Length: > 0 } u ? " " + u : "";
        int decimals = s.Load.Append(s.Each).Any(l => Math.Abs(l - Math.Round(l)) > 1e-9) ? 1 : 0;
        string Num(double x) => style.Write(Math.Round(x, decimals), decimals);

        // The chart on top, one line that says how many copies follow from the load, and the copies under it.
        double w = tall ? 880 : 1560, chartH = tall ? 520 : 380, note = noted ? 96 : 14;
        int columns = tall ? Math.Min(5, most) : most, rows = (most + columns - 1) / columns;
        double boxW = Math.Min(tall ? 178 : 196, (w - 40 + 14) / columns - 14), boxH = 158;
        double sumY = 20 + chartH + 40, copiesY = sumY + 44;
        var sheet = new FigureSheet(w, copiesY + rows * (boxH + 18) + note);
        var sounds = new List<(double, string)>();
        var panel = sheet.Area(20, 20, w - 40, chartH, "", "panel", "line");
        (panel.Corner, panel.Name) = (14, "chart");
        double top = Math.Max(s.Load.Max(), stretches.Max(x => x.Copies) * s.Each);
        var (_, high, step) = Charts.Axis(0, top, true, 4);
        double digits = Enumerable.Range(0, 5).Max(i => FigureKit.WidthOf(Num(high * i / 4), 23)), x0 = 20 + 24 + digits + 14, x1 = w - 20 - 34, y0 = 20 + chartH - 56, y1 = 20 + 74;
        double X(double at) => x0 + at / last * (x1 - x0);
        double Y(double value) => y0 - value / high * (y0 - y1);

        // What is behind the moment that is shown: the load, and what the copies can carry as steps over it.
        var glass = sheet.Area(x0, y1 - 14, x1 - x0, y0 - y1 + 14, "", "none", "none").On(panel);
        (glass.Corner, glass.Clips) = (0, true);
        string D(IEnumerable<(double X, double Y)> points, bool close = false)
        {
            var d = new StringBuilder();
            foreach (var (px, py) in points) d.Append(CultureInfo.InvariantCulture, $"{(d.Length == 0 ? 'M' : 'L')}{px:0.##},{py:0.##} ");
            return close ? d.Append('Z').ToString() : d.ToString().TrimEnd();
        }
        var way = Enumerable.Range(0, last + 1).Select(i => (X(i), Y(s.Load[i]))).ToList();
        var area = sheet.Lines(D(way.Prepend((X(0), y0)).Append((X(last), y0)), true), "none", "accent").On(glass);
        area.Opacity = 0.2;
        var ceiling = stretches.SelectMany(p => new[] { (X(p.From), Y(p.Copies * s.Each)), (X(p.To), Y(p.Copies * s.Each)) }).ToList();
        // Where even the most copies cannot carry it, the part over their line is marked.
        var over = new List<(double From, double To)>();
        double limit = Math.Max(s.Min, s.Max) * s.Each;
        for (int i = 0; i < last; i++)
        {
            double a = s.Load[i], b = s.Load[i + 1];
            if (Math.Max(a, b) <= limit + 1e-9) continue;
            double from = a > limit ? i : i + (limit - a) / (b - a), to = b > limit ? i + 1 : i + (limit - a) / (b - a);
            sheet.Lines(D(new[] { (X(from), Y(limit)), (X(from), Y(ServiceScaling.Load(s, from))), (X(to), Y(ServiceScaling.Load(s, to))), (X(to), Y(limit)) }, true), "none", "bad").On(glass).Opacity = 0.5;
            if (over.Count > 0 && Math.Abs(over[^1].To - from) < 1e-9) over[^1] = (over[^1].From, to); else over.Add((from, to));
        }
        sheet.Lines(D(ceiling), "good", "none", 4).On(glass).Name = "carries";
        sheet.Lines(D(way), "accent", "none", 5).On(glass).Name = "load";
        // A cover over what is still to come slides away to the right, with a line for "now" at its edge.
        double wide = x1 - x0 + 8;
        var cover = sheet.Box(x0 + wide / 2, (y0 + y1) / 2 - 7, wide, y0 - y1 + 30, "", "panel", "none").On(glass);
        (cover.Corner, cover.Layer, cover.Name) = (0, 1, "cover");
        for (double value = 0; value <= high + 1e-9; value += step)
        {
            var line = sheet.Line(x0, Y(value), x1, Y(value), "line", 1.5).On(panel);
            (line.Layer, line.Opacity) = (2, value == 0 ? 1 : 0.55);
            sheet.Label(x0 - 12, Y(value), digits + 14, Num(value), 23, "soft", "right").On(panel).Layer = 2;
        }
        if (s.Labels is { Count: > 0 } labels)
        {
            double longest = labels.Max(l => FigureKit.WidthOf(l, 23)) + 24;
            int each = Math.Max(1, (int)Math.Ceiling(longest / ((x1 - x0) / last)));
            for (int i = 0; i <= last && i < labels.Count; i += each)
            {
                double half = longest / 2, x = Math.Clamp(X(i), x0 - 30 + half / 2, x1 + 30 - half);
                sheet.Label(x, y0 + 29, longest, labels[i], 23, "soft").On(panel).Layer = 2;
            }
        }
        double lx = x0;
        foreach (var (words, ink) in new[] { ("Load" + (s.Unit is { Length: > 0 } ? $" ({s.Unit})" : ""), "accent"), ("What the copies can carry", "good") })
        {
            sheet.Line(lx, 20 + 34, lx + 34, 20 + 34, ink, 5).On(panel);
            double ww = FigureKit.WidthOf(words, 24) * 1.04;
            sheet.Label(lx + 44, 20 + 34, ww, words, 24, "ink", "left").On(panel);
            lx += 44 + ww + 36;
        }

        // When everything happens: the chart goes on at one speed.
        double pace = Math.Clamp(9.0 / last, 0.7, 2.2);
        var from0 = new double[steps.Count];
        var to0 = new double[steps.Count];
        double now = 0;
        for (int k = 0; k < steps.Count; k++)
        {
            from0[k] = now;
            if (steps[k].Run is { } run && MomentOf(s, run) is >= 0 and var goes && goes > now) now = goes;
            to0[k] = now;
        }
        var takes = steps.Select((_, k) => to0[k] > from0[k] ? (to0[k] - from0[k]) * pace + 0.8 : 0.6).ToList();
        var at = input.Steps(steps.Select(x => x.At).ToList(), takes, 1, 1.0, 0.9);
        var clock = new StoryClock();
        for (int k = 0; k < steps.Count; k++) if (to0[k] > from0[k]) clock.Add(at[k] + 0.2, (to0[k] - from0[k]) * pace, from0[k], to0[k]);
        double end = steps.Count > 0 ? at[^1] + takes[^1] : 1;
        foreach (var (t, seconds, share) in clock.Between(0, last)) cover.Move(t, x: x0 + wide / 2 + share * (x1 - x0), seconds: seconds, ease: Ease.Line);
        var edge = sheet.Line(x0, y1 - 14, x0, y0, "ink", 2.5).On(cover);
        (edge.Layer, edge.Name) = (3, "now");
        var dot = sheet.Box(X(0), Y(s.Load[0]), 20, 20, "", "accent", "back").On(panel);
        (dot.Shape, dot.Layer, dot.Thick, dot.Name) = ("circle", 4, 3, "dot");
        for (int i = 0; i < last; i++)
            foreach (var (t, seconds, share) in clock.Between(i, i + 1)) dot.Move(t, x: X(i + share), y: Y(ServiceScaling.Load(s, i + share)), seconds: seconds, ease: Ease.Line);

        // What follows from the load, in one line.
        double LoadAt(double t) => ServiceScaling.Load(s, clock.At(t));
        int CopiesAt(double t)
        {
            double c = clock.At(t);
            // At the very moment of a change the new number counts.
            foreach (var p in stretches) if (c < p.To - 1e-9) return p.Copies;
            return ServiceScaling.Copies(s, s.Load[last]);
        }
        string Many(int c) => c == 1 ? "1 copy" : $"{c} copies";
        var sum = sheet.Label(w / 2, sumY, w - 60, "", 30, "ink", "center", "semibold");
        sum.Name = "sum";
        sum.Words = t =>
        {
            double load = LoadAt(t);
            int copies = CopiesAt(t);
            string divided = $"{Num(load)}{(tall ? "" : unit)} ÷ {Num(s.Each)} = {style.Write(Math.Round(load / s.Each, 1), 1)}";
            return copies * s.Each < load - 1e-9 ? $"{divided}, but {Many(copies)} at most" : Math.Ceiling(load / s.Each - 1e-9) < copies ? $"{divided}, but {Many(copies)} at least" : $"{divided}, so {Many(copies)}";
        };

        // The copies: each comes and goes on its own place, and shows how full it is.
        double first = (w - (columns * (boxW + 14) - 14)) / 2;
        for (int c = 0; c < most; c++)
        {
            double cx = first + c % columns * (boxW + 14) + boxW / 2, cy = copiesY + c / columns * (boxH + 18) + boxH / 2;
            // A place for each copy that will ever run, so that nothing moves when one comes or goes.
            var free = sheet.Box(cx, cy, boxW - 4, boxH - 4, "", "none", "soft");
            (free.Corner, free.Dashed, free.Opacity, free.Layer) = (13, true, 0.45, -1);
            var box = sheet.Box(cx, cy, boxW, boxH, "", "panel", "line");
            (box.Corner, box.Shadow, box.Name) = (14, true, $"copy {c + 1}");
            sheet.Icon(cx, cy - 46, 40, "server", "accent").On(box);
            var title = sheet.Label(cx, cy - 6, boxW - 16, $"{s.Service} {c + 1}", 25, "ink", "center", "semibold").On(box);
            title.Name = $"copy name {c + 1}";
            var tube = sheet.Box(cx, cy + 28, boxW - 36, 18, "", "back", "line").On(box);
            (tube.Corner, tube.Clips) = (9, true);
            var full = sheet.Box(cx - (boxW - 36), cy + 28, boxW - 36, 18, "", "accent", "none").On(tube);
            (full.Corner, full.Name) = (0, $"full {c + 1}");
            double Full(double load, int copies) => copies <= 0 ? 0 : Math.Min(1, load / (copies * s.Each));
            double At(double share) => cx - (boxW - 36) * (1 - share);
            var says = sheet.Label(cx, cy + 58, boxW - 20, "", 23, "ink").On(box);
            says.Name = $"share {c + 1}";
            int index = c;
            says.Words = t => CopiesAt(t) is var many && many > index ? $"{Math.Round(LoadAt(t) / (many * s.Each) * 100):0}% full" : "";
            bool there = stretches[0].Copies > c, shown = there;
            if (!there) box.Opacity = 0;
            else full.X = At(Full(s.Load[0], stretches[0].Copies));
            for (int k = 0; k < stretches.Count; k++)
            {
                var (from, to, copies) = stretches[k];
                double? t0 = k == 0 ? null : clock.Starts(from) ?? clock.Ends(from);
                bool here = copies > c;
                if (k > 0 && t0 is { } changes && here != there)
                {
                    if (here) { if (shown) box.Fade(changes, 1, 0.3).Pulse(changes, 1.06); else { box.Show(changes, "pop", 0.4); shown = true; } }
                    else box.Hide(changes, 0.4);
                    sounds.Add((changes, here ? "pop" : "tick"));
                    there = here;
                }
                if (!here) continue;
                // Between two changes the meter follows the load at one speed; after a change it settles first.
                for (int i = (int)Math.Floor(from); i <= last && i < to; i++)
                {
                    double a = Math.Max(from, i), b = Math.Min(to, i + 1);
                    if (b - a < 1e-9) continue;
                    foreach (var (t, seconds, share) in clock.Between(a, b))
                    {
                        double load = ServiceScaling.Load(s, a + (b - a) * share), settle = k > 0 && a == from ? Math.Min(0.25, seconds * 0.5) : 0;
                        if (settle > 0) full.Move(t, x: At(Full(ServiceScaling.Load(s, a + (b - a) * share * settle / seconds), copies)), seconds: settle);
                        full.Move(t + settle, x: At(Full(load, copies)), seconds: seconds - settle, ease: Ease.Line);
                    }
                }
            }
            foreach (var (from, to) in over)
            {
                if ((clock.Starts(from) ?? clock.Ends(from)) is not { } starts) continue;
                full.Paint(starts, fill: "bad");
                box.Paint(starts, edge: "bad", thick: 3);
                if (clock.Ends(to) is { } ends && to < last - 1e-9) { full.Paint(ends, fill: "accent"); box.Paint(ends, edge: "line", thick: 2); }
            }
        }
        foreach (var (from, to) in over)
        {
            if ((clock.Starts(from) ?? clock.Ends(from)) is not { } starts) continue;
            sum.Paint(starts, ink: "bad");
            if (clock.Ends(to) is { } ends && to < last - 1e-9) sum.Paint(ends, ink: "ink");
            sounds.Add((starts, "hit"));
        }
        Notes(sheet, v, at);
        return new FigurePlan(sheet) { Steps = at, End = end + 0.4, Sounds = sounds.DistinctBy(x => x).OrderBy(x => x.Item1).ToList() };
    }
}
