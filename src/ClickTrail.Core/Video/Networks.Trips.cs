namespace ClickTrail.Core.Video;

/// <summary>A connection: its messages on a ladder with the round trips added up, or several requests done in different ways on one time line.</summary>
public sealed partial class NetworkFamily
{
    private const int MostAsked = 5, MostOnLadder = 3;

    private static List<(string Text, double Work)> Asked(NetConnection c) =>
        c.Requests.Where(r => !string.IsNullOrWhiteSpace(r)).Select(NetworkRoutes.Timed).Select(t => (t.Text, t.Ms ?? 0)).DefaultIfEmpty(("GET /", 0)).ToList();

    private static bool Compared(NetConnection c) => c.Ways is { Count: > 0 };

    private static IEnumerable<string> ConnectionProblems(Network n)
    {
        var c = n.Connection!;
        if (NetworkRoutes.Between(n, c.From, c.To, c.Delay) is { Problem: { } problem }) yield return "\"connection\": " + problem;
        if (c.Secure is { } secure && !All(secure) && !No(secure) && !Same(secure, "old") && !Same(secure, "yes")) yield return $"\"secure\" is true, false or \"old\" (two round trips), not \"{secure}\".";
        var asked = Asked(c);
        int most = Compared(c) ? MostAsked : MostOnLadder;
        if (asked.Count > most) yield return $"{asked.Count} requests are too many to be read here: use at most {most}{(Compared(c) ? "" : ", or compare \"ways\" [\"kept\", \"together\"]")}.";
        foreach (var (text, _) in asked.Where(a => a.Text.Length > 34)) yield return $"the request \"{text[..24]}…\" is too long to be read: at most 34 characters.";
        foreach (var way in c.Ways ?? new())
            if (!NetworkTrips.Ways.Any(w => Same(w.Id, way))) yield return $"\"ways\" are {Quoted(NetworkTrips.Ways.Select(w => w.Id))}; \"{way}\" is none of them.";
        if (c.Ways is { } ways && ways.Distinct(StringComparer.OrdinalIgnoreCase).Count() < ways.Count) yield return "\"ways\" names one way twice.";
        var stops = Compared(c) ? c.Ways!.ToList() : NetworkTrips.Ladder(1, NetworkTrips.SecureTrips(c.Secure), asked).Select(p => p.Id).ToList();
        foreach (var wrong in Reaches(n.Steps, stops, -1).Problems) yield return wrong;
    }

    private static string? DescribeConnection(Network n)
    {
        var c = n.Connection!;
        if (NetworkRoutes.Between(n, c.From, c.To, c.Delay).Delay is not { } delay) return null;
        var asked = Asked(c);
        int secure = NetworkTrips.SecureTrips(c.Secure);
        string Time(double ms) => Ms(ms, NumberStyle.Plain);
        if (Compared(c))
        {
            var ways = c.Ways!.Where(w => NetworkTrips.Ways.Any(x => Same(x.Id, w))).Select(w => NetworkTrips.Way(w.Trim().ToLowerInvariant(), delay, secure, asked)).ToList();
            return $"{asked.Count} requests with a delay of {Time(delay)} each way. " + string.Join(" ", ways.Select(w => $"{w.Name}: {Time(w.Total)}."));
        }
        var parts = NetworkTrips.Ladder(delay, secure, asked);
        return $"A connection with a delay of {Time(delay)} each way. " + string.Join(" ", parts.Select(p => $"{p.Name}: {(p.RoundTrips == 1 ? "one round trip" : p.RoundTrips + " round trips")}{(p.Work > 0 ? $" and {Time(p.Work)} of work" : "")}, {Time(p.To - p.From)}.")) + $" All in all {Time(parts[^1].To)}.";
    }

    private ScenePlan PlanConnection(Network n, PlanInput input)
    {
        var c = n.Connection!;
        if (NetworkRoutes.Between(n, c.From, c.To, c.Delay).Delay is not { } delay) return new FigurePlan(Sheet(input));
        return Compared(c) ? PlanWays(n, c, delay, input) : PlanLadder(n, c, delay, input);
    }

    /// <summary>The two who talk, at the top of a ladder, with a line down from each.</summary>
    private static (Figure Left, Figure Right) Sides(FigureSheet sheet, string from, string to, double x1, double x2, double top, double bottom)
    {
        Figure One(string name, double x, bool between)
        {
            var place = new NetPlace { Name = name };
            var look = NetworkRoutes.LookOf(place, false);
            Picture(sheet, look, x, 34, 44).Name = "place " + name;
            sheet.Label(x, 74, Math.Min(260, 2 * Math.Min(x, sheet.Width - x) - 8), name, 26, "ink", "center", "semibold").Name = "name " + name;
            var line = sheet.Line(x, top, x, bottom, "soft", 4);
            line.Layer = -1;
            return line;
        }
        return (One(from, x1, false), One(to, x2, false));
    }

    /// <summary>One message on a ladder: a slanting arrow from side to side, with its words in it on the ground they stand on.</summary>
    private static (Figure Arrow, Figure Words) Rung(FigureSheet sheet, double x1, double y1, double x2, double y2, string text, string colour, double size, double share, double at, double seconds, string ground = "back", bool lost = false)
    {
        // What is lost ends on its way, with a cross.
        double part = lost ? 0.55 : 1;
        var arrow = sheet.Link(Point(sheet, x1, y1), Point(sheet, x1 + (x2 - x1) * part, y1 + (y2 - y1) * part), "straight", colour, 4, lost ? "none" : "arrow");
        arrow.Gap = 1;
        arrow.Show(at, "draw", Math.Max(0.2, seconds * part));
        double w = FigureKit.WidthOf(text, size) + 16, x = x1 + (x2 - x1) * share, y = y1 + (y2 - y1) * share, shown = at + Math.Min(0.2, seconds * 0.3);
        var patch = sheet.Box(x, y, w * 0.96, size * 1.16, "", ground, "none").Show(shown, "fade", 0.15);
        (patch.Corner, patch.Layer, patch.Flat) = (4, 1, true);
        var words = sheet.Label(x, y - 1, w, text, size, "ink").Show(shown, "fade", 0.25);
        words.Layer = 2;
        return (arrow, words);
    }

    private static readonly IReadOnlyList<NetStep> RunAll = new[] { new NetStep { Run = "all" } };

    private ScenePlan PlanLadder(Network n, NetConnection c, double delay, PlanInput input)
    {
        var sheet = Sheet(input);
        bool tall = input.Tall;
        var numbers = input.Numbers;
        double W = sheet.Width, H = sheet.Height, bottom = H - (Noted(n) ? 100 : 26) - 58, top = 112;
        var parts = NetworkTrips.Ladder(delay, NetworkTrips.SecureTrips(c.Secure), Asked(c));
        var steps = n.Steps.Count > 0 ? n.Steps : parts.Select(p => new NetStep { Run = p.Id }).ToList();
        var until = Reaches(steps, parts.Select(p => p.Id).ToList(), -1).Until;
        double total = parts[^1].To, x1 = tall ? 320 : 470, x2 = tall ? W - 58 : 1130, unit = (bottom - top) / total;
        double Y(double ms) => top + ms * unit;
        Sides(sheet, c.From ?? "Laptop", c.To ?? "Server", x1, x2, top, bottom);

        // ---------------------------------------------------------------- when everything happens
        double Seconds(TripPart p) => p.RoundTrips * 1.7 + (p.Work > 0 ? 0.6 : 0);
        var takes = steps.Select((_, k) => 0.2 + Enumerable.Range((k == 0 ? -1 : until[k - 1]) + 1, until[k] - (k == 0 ? -1 : until[k - 1])).Sum(i => Seconds(parts[i]) + 0.3)).ToArray();
        var at = input.Steps(steps.Select(s => s.At).ToList(), takes, 1, 1.0, 1.0);
        var known = new List<(double, double)> { (0, 0) };
        var sounds = new List<(double, string)>();
        double end = 1;
        for (int k = 0; k < steps.Count; k++)
        {
            double t = at[k];
            for (int i = (k == 0 ? -1 : until[k - 1]) + 1; i <= until[k]; i++)
            {
                var part = parts[i];
                double seconds = Seconds(part), rate = seconds / (part.To - part.From), start = t, y1 = Y(part.From), y2 = Y(part.To);
                double T(double ms) => start + (ms - part.From) * rate;
                string colour = part.Id switch { "open" => "info", "secure" => "violet", _ => "accent" };
                var band = sheet.Area(12, y1 + 2, W - 24, y2 - y1 - 4, "", colour + "-soft", "none").Show(t, "fade", 0.3);
                (band.Flat, band.Layer, band.Corner, band.Name) = (true, -3, 10, $"part {i + 1}");
                double nameRoom = tall ? 226 : 330, middle = (y1 + y2) / 2, high = y2 - y1;
                bool two = tall && FigureKit.WidthOf(part.Name, 24) > nameRoom && high > 150;
                string trips = part.RoundTrips == 1 ? "1 round trip" : $"{part.RoundTrips} round trips";
                if (part.Work > 0) trips += $" + {Ms(part.Work, numbers)}";
                var name = sheet.Label(28, tall ? middle - (two ? 44 : 34) : middle, nameRoom, part.Name, two ? 25 : Fit(part.Name, tall ? 25 : 28, nameRoom - 4), "ink", "left", "semibold", two ? 2 : 1).Show(t + 0.1);
                name.Name = $"part name {i + 1}";
                var sumOf = sheet.Label(tall ? 28 : 1220, tall ? middle + (two ? 10 : 0) : middle - 20, tall ? nameRoom : 350, trips, Fit(trips, 25, (tall ? nameRoom : 350) - 4), "ink", "left").Show(t + seconds, "fade", 0.3);
                sumOf.Name = $"trips {i + 1}";
                string sum = Ms(part.To - part.From, numbers);
                var ms = sheet.Label(tall ? 28 : 1220, tall ? middle + (two ? 46 : 36) : middle + 18, tall ? nameRoom : 350, sum, 30, "ink", "left", "bold").Show(t + seconds, "pop", 0.3);
                ms.Name = $"sum {i + 1}";
                foreach (var message in part.Messages)
                {
                    double go = T(message.Leaves), come = T(message.Arrives), from = message.Back ? x2 : x1, to = message.Back ? x1 : x2;
                    double size = Fit(message.Text, 25, Math.Abs(x2 - x1) - 60);
                    var (_, words) = Rung(sheet, from, Y(message.Leaves), to, Y(message.Arrives), message.Text, message.Back ? "good" : "accent", size, 0.5, go, come - go, colour + "-soft");
                    words.Name = $"says {message.Text}";
                    sounds.Add((go, "whoosh"));
                }
                if (part.Work > 0)
                {
                    double from = Y(part.From + delay), to = Y(part.From + delay + part.Work);
                    var work = sheet.Area(x2 - 11, from, 22, 2, "", "accent", "none").Show(T(part.From + delay), "none");
                    (work.Corner, work.Name) = (4, $"work {i + 1}");
                    work.Resize(T(part.From + delay), h: to - from, seconds: part.Work * rate).Move(T(part.From + delay), y: (from + to) / 2, seconds: part.Work * rate);
                    if (to - from > 30)
                    {
                        string works = $"works {Ms(part.Work, numbers)}";
                        sheet.Label(x2 - 20, (from + to) / 2, FigureKit.WidthOf(works, 23) + 10, works, 23, "ink", "right").Show(T(part.From + delay) + 0.1).Name = $"works {i + 1}";
                    }
                }
                known.Add((t, part.From));
                known.Add((t + seconds, part.To));
                t += seconds + 0.3;
                end = t;
            }
        }
        double line = bottom + 36, clockX = tall ? 40 : 480;
        sheet.Icon(clockX, line, 32, "clock", "soft");
        var clock = sheet.Label(clockX + 26, line, tall ? 220 : 180, "", 32, "ink", "left", "bold");
        (clock.Name, clock.Words) = ("clock", Counts(known, numbers));
        if (until[^1] == parts.Count - 1)
        {
            string added = parts.Count > 1 ? Sum(parts.Select(p => p.To - p.From), numbers) : Ms(total, numbers);
            var all = sheet.Label(W - 28, line, tall ? 620 : 860, added, Fit(added, 28, tall ? 600 : 850), "ink", "right", "semibold").Show(end, "fade", 0.4);
            all.Name = "all";
            sounds.Add((end, "ding"));
        }
        Notes(sheet, n, at);
        return new FigurePlan(sheet) { Steps = at, End = Math.Max(end + 0.5, sheet.Last) + 0.3, Sounds = sounds.OrderBy(s => s.Item1).ToList() };
    }

    private static readonly IReadOnlyList<(string Part, string Colour, string Word, string Legend)> Stretches = new[]
    {
        ("open", "info", "open", "opens the connection"), ("secure", "violet", "secure", "makes it secure"), ("there", "teal", "there", "on its way, there and back"), ("work", "accent", "works", "the server works"), ("back", "teal", "back", ""),
    };

    private ScenePlan PlanWays(Network n, NetConnection c, double delay, PlanInput input)
    {
        var sheet = Sheet(input);
        bool tall = input.Tall;
        var numbers = input.Numbers;
        double W = sheet.Width, H = sheet.Height, bottom = H - (Noted(n) ? 100 : 26);
        var asked = Asked(c);
        int secure = NetworkTrips.SecureTrips(c.Secure);
        var ways = c.Ways!.Select(w => NetworkTrips.Way(w.Trim().ToLowerInvariant(), delay, secure, asked)).ToList();
        var steps = n.Steps.Count > 0 ? n.Steps : ways.Select(w => new NetStep { Run = w.Id }).ToList();
        var until = Reaches(steps, ways.Select(w => w.Id).ToList(), -1).Until;
        double longest = ways.Max(w => w.Total), rate = 5.0 / longest;

        // ---------------------------------------------------------------- the time line, and what the colours are
        double left = tall ? 250 : 370, right = W - (tall ? 24 : 40), legendHigh = tall ? 82 : 52, top = legendHigh + 14, axis = bottom - 40;
        double X(double ms) => left + (right - left) * ms / longest;
        double lx = tall ? 24 : 40, ly = 28;
        foreach (var (part, colour, _, legend) in Stretches)
        {
            if (legend.Length == 0 || part == "secure" && secure == 0 || part == "work" && asked.All(a => a.Work == 0)) continue;
            double wide = FigureKit.WidthOf(legend, 24) + 46;
            if (lx + wide > W - 10) { lx = tall ? 24 : 40; ly += 38; }
            var chip = sheet.Area(lx, ly - 12, 24, 24, "", colour + "-soft", colour);
            chip.Corner = 5;
            sheet.Label(lx + 34, ly, wide, legend, 24, "ink", "left");
            lx += wide + (tall ? 14 : 34);
        }
        double tick = NiceTick(longest, tall ? 4 : 7);
        var ticks = new List<double>();
        for (double ms = 0; ms <= longest + 1e-6; ms += tick)
        {
            ticks.Add(ms);
            string text = ms == 0 ? "0" : Ms(ms, numbers);
            double wide = FigureKit.WidthOf(text, 21) + 8, x = Math.Min(X(ms), W - wide / 2 - 2);
            sheet.Label(x, axis + 14, wide, text, 22, "soft").Name = "tick";
        }

        // ---------------------------------------------------------------- when each way is played
        var takes = steps.Select((_, k) => 0.2 + Enumerable.Range((k == 0 ? -1 : until[k - 1]) + 1, until[k] - (k == 0 ? -1 : until[k - 1])).Sum(i => ways[i].Total * rate + 0.6)).ToArray();
        var at = input.Steps(steps.Select(s => s.At).ToList(), takes, 1, 1.0, 1.0);
        var sounds = new List<(double, string)>();
        double titleHigh = 42, block = (axis - top - 10) / ways.Count, rowHigh = Math.Min(44, (block - titleHigh - 12) / asked.Count), end = 1;
        double used = ways.Count * (titleHigh + 12 + asked.Count * rowHigh), more = Math.Max(0, (axis - top - 10 - used) / (ways.Count + 0.5));
        double fastest = ways.Min(w => w.Total);
        // The lines of the time axis, only behind the bars: the names of the ways stay clear of them.
        for (int i = 0; i < ways.Count; i++)
        {
            double y = top + 6 + more * 0.4 + i * (titleHigh + 12 + asked.Count * rowHigh + more) + titleHigh;
            foreach (double ms in ticks) sheet.Line(X(ms), y, X(ms), y + asked.Count * rowHigh, "line", 1.5).Layer = -2;
        }
        for (int k = 0; k < steps.Count; k++)
        {
            double t = at[k];
            for (int i = (k == 0 ? -1 : until[k - 1]) + 1; i <= until[k]; i++)
            {
                var way = ways[i];
                double y = top + 6 + more * 0.4 + i * (titleHigh + 12 + asked.Count * rowHigh + more), start = t, done = t + way.Total * rate;
                double T(double ms) => start + ms * rate;
                var title = sheet.Label(tall ? 24 : 40, y + titleHigh / 2, tall ? 560 : 900, way.Name, 27, "ink", "left", "semibold").Show(t - 0.1);
                title.Name = $"way {way.Id}";
                double rowsTop = y + titleHigh;
                for (int r = 0; r < asked.Count; r++)
                {
                    double rowY = rowsTop + (r + 0.5) * rowHigh;
                    var name = sheet.Label(tall ? 24 : 40, rowY, left - (tall ? 34 : 60), asked[r].Text, Fit(asked[r].Text, 23, left - (tall ? 40 : 66), true), "soft", "left", "code").Show(t);
                    name.Name = $"{way.Id} request {r + 1}";
                    foreach (var bar in way.Bars.Where(b => b.Request == r))
                    {
                        var look = Stretches.First(s => s.Part == bar.Part);
                        double x1 = X(bar.From), x2 = X(bar.To) - 1.5, from = T(bar.From), seconds = (bar.To - bar.From) * rate;
                        var f = sheet.Area(x1, rowY - rowHigh / 2 + 4, 2, rowHigh - 8, "", look.Colour + "-soft", look.Colour).Show(from, "none");
                        (f.Corner, f.Name) = (3, $"{way.Id} {bar.Part} {r + 1}");
                        f.Resize(from, w: x2 - x1, seconds: seconds).Move(from, x: (x1 + x2) / 2, seconds: seconds);
                        double size = Math.Min(23, rowHigh * 0.62);
                        if (size >= 18 && x2 - x1 > FigureKit.WidthOf(look.Word, size) + 10)
                        {
                            var word = sheet.Label((x1 + x2) / 2, rowY, x2 - x1, look.Word, size, "ink", "center", "semibold").Show(from + seconds, "fade", 0.2);
                            (word.Layer, word.Name) = (2, "word");
                        }
                    }
                }
                // The moment it is now, moving along; and what it came to.
                var now = sheet.Line(X(0), rowsTop, X(0), rowsTop + asked.Count * rowHigh, "ink", 3).Show(t, "fade", 0.15);
                (now.Layer, now.Name) = (3, "now");
                now.Move(t, x: X(way.Total), seconds: way.Total * rate, ease: Ease.Line).Hide(done + 0.3);
                string said = Ms(way.Total, numbers);
                var total = sheet.Label(right, y + titleHigh / 2, tall ? 300 : 420, said, 31, "ink", "right", "bold").Show(done, "pop", 0.35);
                total.Name = $"total {way.Id}";
                sounds.Add((done, "ding"));
                t = done + 0.6;
                end = t;
                if (i == until[^1] && ways.Count > 1 && Enumerable.Range(0, i + 1).Count(j => ways[j].Total <= fastest + 1e-9) == 1 && i == ways.Count - 1)
                {
                    // All have been shown: which one is the fastest.
                    int best = Enumerable.Range(0, ways.Count).First(j => ways[j].Total <= fastest + 1e-9);
                    double by = top + 6 + more * 0.4 + best * (titleHigh + 12 + asked.Count * rowHigh + more) + titleHigh / 2, x = right - FigureKit.WidthOf(Ms(ways[best].Total, numbers), 31) * 1.1 - 78;
                    var mark = sheet.Box(x, by, 124, 34, "fastest", "good", "none", "on-good", 21).Show(done + 0.4, "pop", 0.35);
                    (mark.Shape, mark.Icon, mark.IconSize, mark.Pad, mark.Name) = ("pill", "tick", 20, 6, "fastest");
                }
            }
        }
        Notes(sheet, n, at);
        return new FigurePlan(sheet) { Steps = at, End = Math.Max(end + 0.4, sheet.Last) + 0.3, Sounds = sounds.OrderBy(s => s.Item1).ToList() };
    }

    /// <summary>1, 2 or 5 times a power of ten, so that there are at most this many steps.</summary>
    internal static double NiceTick(double whole, int most)
    {
        double rough = whole / most, power = Math.Pow(10, Math.Floor(Math.Log10(Math.Max(1e-9, rough))));
        foreach (int m in new[] { 1, 2, 5, 10 }) if (m * power >= rough - 1e-9) return m * power;
        return 10 * power;
    }
}
