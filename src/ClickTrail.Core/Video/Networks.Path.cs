namespace ClickTrail.Core.Video;

/// <summary>A message on its way: the computers, the message going from one to the next, and under them its headers, opened.</summary>
public sealed partial class NetworkFamily
{
    private const int MostOnTheWay = 7, MostPlaces = 12;

    /// <summary>What is wrong with the places, the links and the message, for both ways of showing it.</summary>
    private static IEnumerable<string> MessageProblems(Network n, NetMap map)
    {
        var m = n.Message!;
        foreach (var problem in map.Problems) yield return problem;
        if (map.Places.Count < 2) { yield return "\"message\" needs places to go between: \"links\": [\"Laptop - Server: 20\"]."; yield break; }
        string names = Quoted(map.Places.Select(p => p.Name));
        if (map.Places.Count > MostPlaces) yield return $"{map.Places.Count} places are too many to be read: use at most {MostPlaces}.";
        if (string.IsNullOrWhiteSpace(m.Text)) yield return "\"message\" needs its \"text\": what it says, such as \"GET /basket\".";
        if (m.Path is not { Count: > 0 })
        {
            foreach (var (name, what) in new[] { (m.From, "from"), (m.To, "to") })
                if (map.Find(name) < 0) yield return name is null ? $"\"message\" needs \"{what}\", one of {names}." : $"\"message\": \"{what}\" is \"{name}\", which is not one of {names}.";
            if (Same(m.From, m.To)) yield return "\"message\" goes from one place to another: \"from\" and \"to\" are the same.";
        }
        else
        {
            foreach (var name in m.Path.Where(p => map.Find(p) < 0)) yield return $"\"path\" names \"{name}\", which is not one of {names}.";
            if (m.Path.Count < 2) yield return "\"path\" is the whole way, from the sender to the receiver.";
            for (int i = 1; i < m.Path.Count; i++)
                if (map.Find(m.Path[i - 1]) is >= 0 and var a && map.Find(m.Path[i]) is >= 0 and var b && map.Delay(a, b) is null) yield return $"\"path\" goes from \"{m.Path[i - 1]}\" to \"{m.Path[i]}\", which are not linked.";
        }
        if (!Same(m.Over, "tcp") && !Same(m.Over, "udp")) yield return $"\"over\" is \"tcp\" or \"udp\", not \"{m.Over}\".";
        if (m.Secure && Same(m.Over, "udp")) yield return "\"secure\" goes with \"over\": \"tcp\".";
        foreach (var (bytes, what) in new[] { (m.Bytes, "bytes"), (m.Answer?.Bytes, "bytes of the answer") })
        {
            if (bytes is < 0 or > 100_000_000) yield return $"\"{what}\" is from 0 to 100000000.";
            else if (bytes > 65507 && Same(m.Over, "udp")) yield return $"one message over UDP holds at most 65507 bytes; {bytes} go over \"tcp\".";
        }
        if (m.Hops is < 1 or > 255) yield return "\"hops\" is from 1 to 255; 64 is usual.";
        if (m.Port is < 1 or > 65535) yield return "\"port\" is from 1 to 65535.";
        if (m.Answer is { } answer)
        {
            if (string.IsNullOrWhiteSpace(answer.Text)) yield return "\"answer\" needs its \"text\": what comes back, such as \"200 OK\".";
            if (answer.Work < 0) yield return "\"work\" is how long the receiver works before it answers, in milliseconds: 0 or more.";
        }
        if (map.Find(m.Path?.FirstOrDefault() ?? m.From) is >= 0 and var from && map.Find(m.Path?.LastOrDefault() ?? m.To) is >= 0 and var to && from != to && map.Problems.Count == 0 && NetworkRoutes.WayOf(map, m) is null && m.Path is not { Count: > 0 })
            yield return $"there is no way from \"{map.Places[from].Name}\" to \"{map.Places[to].Name}\": the \"links\" do not join them.";
    }

    private static readonly IReadOnlyList<NetStep> OpenAndGo = new[] { new NetStep { Open = "true" }, new NetStep { Run = "all" } };

    private static IEnumerable<string> PathProblems(Network n)
    {
        var map = NetworkRoutes.Read(n);
        bool wrong = false;
        foreach (var problem in MessageProblems(n, map)) { wrong = true; yield return problem; }
        if (wrong || NetworkRoutes.WayOf(map, n.Message!) is not { } way) yield break;
        if (way.Count > MostOnTheWay) yield return $"the way goes through {way.Count} places; at most {MostOnTheWay} can be read. Leave some out.";
        var trip = NetworkRoutes.Follow(map, n.Message!, way);
        foreach (var problem in Reaches(n.Steps, trip.Stops.Select(s => map.Places[s.Place].Name).ToList(), 0).Problems) yield return problem;
    }

    /// <summary>
    /// How far each step lets things go on: the index of the stop that is reached after it. A name is the next stop of that
    /// name after the one before; "all" is the last.
    /// </summary>
    internal static (IReadOnlyList<int> Until, IReadOnlyList<string> Problems) Reaches(IReadOnlyList<NetStep> steps, IReadOnlyList<string> stops, int start)
    {
        var until = new List<int>();
        var problems = new List<string>();
        int now = start;
        for (int k = 0; k < steps.Count; k++)
        {
            if (steps[k].Run is { } run)
            {
                int next = All(run) ? stops.Count - 1 : Enumerable.Range(now + 1, Math.Max(0, stops.Count - now - 1)).FirstOrDefault(i => Same(stops[i], run), -1);
                if (next > now) now = next;
                else if (All(run) || stops.Any(s => Same(s, run))) problems.Add($"step {k + 1}: nothing is left to run to \"{run}\": it was reached before.");
                else problems.Add($"step {k + 1}: \"run\" goes on to one of {Quoted(stops.Distinct(StringComparer.OrdinalIgnoreCase))}, or to the end with \"all\"; \"{run}\" is none of them.");
            }
            until.Add(now);
        }
        return (until, problems);
    }

    private static string? DescribePath(Network n)
    {
        var map = NetworkRoutes.Read(n);
        if (NetworkRoutes.WayOf(map, n.Message!) is not { } way) return null;
        var trip = NetworkRoutes.Follow(map, n.Message!, way);
        var sizes = NetworkSizes.Of(n.Message!);
        var there = trip.Stops.Where(s => !s.Back).ToList();
        string Name(int i) => map.Places[i].Name;
        var between = way.Skip(1).SkipLast(1).Select(Name).ToList();
        string text = $"The message \"{n.Message!.Text}\" goes from {Name(way[0])} to {Name(way[^1])}{(between.Count > 0 ? " through " + Listed(between) : "")}";
        if (trip.Dropped) return text + $". Its hop count is used up at {Name(trip.Stops[^1].Place)}, which throws it away.";
        text += $" and is there after {Ms(there[^1].At, NumberStyle.Plain)}.";
        if (n.Message.Answer is { } answer) text += $" The answer \"{answer.Text}\" is back after {Ms(trip.Total, NumberStyle.Plain)}.";
        if (n.Steps.Count == 0 || n.Steps.Any(s => s.Open is { } o && All(o)))
            text += $" Opened, its headers show how {Bytes(sizes.Data, NumberStyle.Plain)} of data become {Bytes(sizes.Total, NumberStyle.Plain)}{(sizes.Frames > 1 ? $" in {sizes.Frames} packets" : "")}.";
        return text;
    }

    private static readonly Dictionary<string, string> LayerColour = new() { ["link"] = "info", ["network"] = "violet", ["transport"] = "teal", ["encryption"] = "warn", ["application"] = "accent" };

    private ScenePlan PlanPath(Network n, PlanInput input)
    {
        var map = NetworkRoutes.Read(n);
        var m = n.Message!;
        var sheet = Sheet(input, map.Places.Count > 4);
        if (NetworkRoutes.WayOf(map, m) is not { } way) return new FigurePlan(sheet);
        var trip = NetworkRoutes.Follow(map, m, way);
        var stops = trip.Stops;
        var steps = n.Steps.Count > 0 ? n.Steps : OpenAndGo;
        var until = Reaches(steps, stops.Select(s => map.Places[s.Place].Name).ToList(), 0).Until;
        bool tall = input.Tall, opens = steps.Any(s => s.Open is { } o && All(o)), noted = Noted(n);
        var numbers = input.Numbers;
        double W = sheet.Width, H = sheet.Height;

        // ---------------------------------------------------------------- where everything stands
        var others = Enumerable.Range(0, map.Places.Count).Where(i => !way.Contains(i)).ToList();
        int per = tall ? 3 : MostOnTheWay, columns = Math.Min(per, way.Count), rows = (way.Count + per - 1) / per;
        double room = (W - 40) / columns, wide = Math.Min(210, room - 84), high = 122, pill = 44, rise = pill / 2 + 12, gap = 128, step = 84;
        double bottom = H - (noted ? 96 : 20), panel = opens ? tall ? 262 + 122 + (NetworkSizes.Of(m).Frames > 1 ? 44 : 0) : 262 : 0;
        double Used() => pill + 24 + high + (rows - 1) * (high + gap) + (others.Count > 0 ? step + high : 0) + 62 + panel;
        // What does not fit moves closer together.
        if (Used() > bottom - 16) { gap = Math.Max(88, gap - (Used() - bottom + 16) / Math.Max(1, rows - 1)); if (Used() > bottom - 16) (high, step) = (108, Math.Max(52, step - (Used() - bottom + 16))); }
        double pitch = high + gap, used = Used(), spare = Math.Max(0, (bottom - 16 - used) / (opens ? 3.2 : 2.2));
        double top = 16 + Math.Min(spare, 90) + pill + 24 + high / 2;
        var spot = new (double X, double Y)[map.Places.Count];
        for (int i = 0; i < way.Count; i++)
        {
            int row = i / per, col = i % per;
            spot[way[i]] = (20 + room * ((row % 2 == 0 ? col : per - 1 - col) + 0.5), top + row * pitch);
        }
        double low = top + (rows - 1) * pitch + high / 2;
        if (others.Count > 0)
        {
            // Those that are not on the way: under it, near those they are linked to, each with room of its own.
            var near = others.ToDictionary(o => o, o => map.Links.Where(l => l.A == o || l.B == o).Select(l => l.Other(o)).Where(way.Contains).Select(i => spot[i].X).DefaultIfEmpty(W / 2).Average());
            var order = others.OrderBy(o => near[o]).ToList();
            double each = Math.Min(room, (W - 40) / order.Count), x = 20 + each / 2;
            var xs = new double[order.Count];
            for (int i = 0; i < order.Count; i++) { xs[i] = Math.Max(near[order[i]], x); x = xs[i] + each; }
            double limit = W - 20 - each / 2;
            for (int i = order.Count - 1; i >= 0; i--) { xs[i] = Math.Min(xs[i], limit); limit = xs[i] - each; }
            for (int i = 0; i < order.Count; i++) spot[order[i]] = (xs[i], low + step + high / 2);
            low += step + high;
            wide = Math.Min(wide, each - 30);
        }

        // ---------------------------------------------------------------- the places and the links
        var first = stops[0].Header;
        string? Address(int i) => map.Places[i].Address?.Trim() ?? (i == way[0] ? first.From : i == way[^1] ? first.To : i == trip.Door ? trip.Outside : null);
        var cards = new Figure[map.Places.Count];
        for (int i = 0; i < map.Places.Count; i++) cards[i] = PathCard(sheet, map.Places[i], map.Look(i), spot[i].X, spot[i].Y, wide, high, Address(i));
        var links = new Dictionary<(int, int), Figure>();
        foreach (var link in map.Links)
        {
            if (links.ContainsKey((link.A, link.B))) continue;
            int a = IndexOf(way, link.A), b = IndexOf(way, link.B);
            bool level = Math.Abs(spot[link.A].Y - spot[link.B].Y) < 1;
            double from = Math.Min(spot[link.A].X, spot[link.B].X), to = Math.Max(spot[link.A].X, spot[link.B].X);
            bool next = a >= 0 && b >= 0 && Math.Abs(a - b) == 1 || level && !Enumerable.Range(0, spot.Length).Any(i => Math.Abs(spot[i].Y - spot[link.A].Y) < 1 && spot[i].X > from + 1 && spot[i].X < to - 1);
            bool down = next && !level;
            var f = sheet.Link(cards[link.A], cards[link.B], level && !next ? "arc" : "straight", "soft", 3, "none");
            (f.Layer, f.Name) = (-1, $"link {map.Places[link.A].Name} {map.Places[link.B].Name}");
            if (level && !next)
            {
                // A short cut past others: under them.
                (f.FromSide, f.ToSide, f.Route, f.Bend) = ("bottom", "bottom", "arc", spot[link.A].X < spot[link.B].X ? -0.24 : 0.24);
            }
            links[(link.A, link.B)] = links[(link.B, link.A)] = f;
            string text = Ms(map.Delay(link.A, link.B) ?? 0, numbers);
            if (level && next) sheet.On(f, text, 22, 0.5, FigureKit.WidthOf(text, 22) + 16, "soft", 20).Name = "delay";
            else
            {
                double near = gap < 100 ? 0.2 : 0.25, share = down ? a < b == (link.A == way[Math.Min(a, b)]) ? near : 1 - near : 0.5;
                var patch = sheet.Box(0, 0, FigureKit.WidthOf(text, 22) + 12, 30, "", "back", "none").Ride(f, 0, 0, share, share);
                (patch.Corner, patch.Layer) = (4, 0);
                var label = sheet.On(f, text, 22, share, FigureKit.WidthOf(text, 22) + 16, "soft");
                (label.Layer, label.Name) = (0, "delay");
            }
        }

        // ---------------------------------------------------------------- when everything happens
        double longest = Math.Max(1e-9, Enumerable.Range(1, stops.Count - 1).Select(i => stops[i].At - stops[i - 1].At).DefaultIfEmpty(1).Max());
        bool Turns(int i) => stops[i].Back && !stops[i - 1].Back;
        double Moves(int i) => Turns(i) ? 0.9 : 0.6 + 0.9 * (stops[i].At - stops[i - 1].At) / longest;
        double Stays(int i) => stops[i].NewLink ? 1.0 : 0.35;
        double Opening(int k) => steps[k].Open is null ? 0 : 0.5 + 0.28 * 5;
        var takes = new double[steps.Count];
        for (int k = 0; k < steps.Count; k++)
        {
            int from = k == 0 ? 0 : until[k - 1];
            takes[k] = 0.4 + Opening(k);
            for (int i = from + 1; i <= until[k]; i++) takes[k] += Moves(i) + (i < until[k] ? Stays(i) : 0.7);
        }
        var at = input.Steps(steps.Select(s => s.At).ToList(), takes, 1, 1.0, 1.0);
        var leaves = new double[stops.Count];
        var there = Enumerable.Repeat(double.PositiveInfinity, stops.Count).ToArray();
        there[0] = 0;
        for (int k = 0; k < steps.Count; k++)
        {
            double t = at[k] + 0.1 + Opening(k);
            for (int i = (k == 0 ? 0 : until[k - 1]) + 1; i <= until[k]; i++) { leaves[i] = t; there[i] = t + Moves(i); t = there[i] + Stays(i); }
        }
        var reached = Enumerable.Range(0, stops.Count).Where(i => double.IsFinite(there[i])).ToList();
        var sounds = new List<(double, string)>();

        // ---------------------------------------------------------------- the message on its way
        double textSize = Math.Min(24, Math.Min(Fit(m.Text, 24, 230), m.Answer is { } reply ? Fit(reply.Text, 24, 230) : 24));
        double Width(string text) => Math.Clamp(FigureKit.WidthOf(text, textSize) + 64, 120, 300);
        double X(int place, string text) => Math.Clamp(spot[place].X, 12 + Width(text) / 2, W - 12 - Width(text) / 2);
        double Y(int place) => spot[place].Y - high / 2 - rise;
        Figure Pill(string text, int place, string colour, string name)
        {
            var p = sheet.Box(X(place, text), Y(place), Width(text), pill, text, colour + "-soft", colour, "ink", textSize);
            (p.Shape, p.Icon, p.IconSize, p.Font, p.Layer, p.Shadow, p.Thick, p.Name) = ("pill", "mail", 26, "semibold", 5, true, 3, name);
            return p;
        }
        var message = Pill(m.Text, way[0], "accent", "message").Show(0.4, "pop");
        var goes = message;
        string said = m.Text;
        double beforeCaption = low + 26 + Math.Min(spare, 40);
        var clockBox = sheet.Icon(W - 172, beforeCaption + 8, 28, "clock", "soft");
        clockBox.Name = "";
        var known = new List<(double, double)> { (0, 0) };
        foreach (int i in reached.Skip(1)) { known.Add((leaves[i], stops[i - 1].At)); known.Add((there[i], stops[i].At)); }
        var clock = sheet.Label(W - 150, beforeCaption + 8, 130, "", 27, "ink", "left", "semibold");
        (clock.Name, clock.Words) = ("clock", Counts(known, numbers));
        var caption = sheet.Label(tall ? 24 : 40, beforeCaption + 8, W - (tall ? 24 : 40) - 200, "", 26, "ink", "left");
        caption.Name = "caption";
        string Name(int i) => map.Places[i].Name;
        if (m.Path is null && map.Links.Count > way.Count - 1)
            caption.Text = $"The fastest way: {Sum(Enumerable.Range(1, way.Count - 1).Select(i => map.Delay(way[i - 1], way[i]) ?? 0), numbers)}";
        cards[way[0]].Light(0.4, reached.Count > 1 ? leaves[1] : null);
        int hop = 0;
        foreach (int i in reached.Skip(1))
        {
            var (stop, before) = (stops[i], stops[i - 1]);
            double go = leaves[i], come = there[i];
            if (Turns(i))
            {
                // The receiver works, then the answer takes the message's place.
                hop = 0;
                said = m.Answer!.Text;
                if (m.Answer.Work > 0) caption.Say(go, $"{Name(stop.Place)} works for {Ms(m.Answer.Work, numbers)}");
                message.Hide(go + 0.2, 0.25);
                goes = Pill(said, stop.Place, "good", "answer").Show(come - 0.35, "pop");
                sounds.Add((come - 0.35, "pop"));
                continue;
            }
            hop++;
            var link = links[(before.Place, stop.Place)];
            link.Paint(go, edge: goes == message ? "accent" : "good", thick: 6, seconds: come - go);
            goes.Move(go, X(stop.Place, said), Y(stop.Place), come - go);
            sounds.Add((go, "whoosh"));
            caption.Say(go, $"{(stop.Back ? "Back, hop" : "Hop")} {hop}: {Name(before.Place)} to {Name(stop.Place)}, {Ms(stop.At - before.At, numbers)}");
            int later = reached.FirstOrDefault(j => j > i && !Turns(j), -1);
            cards[stop.Place].Light(come - 0.1, later > 0 ? leaves[later] : null);
            if (stop.Dropped)
            {
                goes.Paint(come + 0.1, fill: "bad-soft", edge: "bad").Fade(come + 0.7, 0.45);
                sheet.Icon(X(stop.Place, said) + Width(said) / 2 - 4, Y(stop.Place) - pill / 2, 34, "cross", "bad").Show(come + 0.3, "pop").Layer = 6;
                caption.Say(come + 0.2, $"The hop count is used up: {Name(stop.Place)} throws it away");
                sounds.Add((come + 0.1, "hit"));
            }
            else if (stop.Last)
            {
                caption.Say(come + 0.1, m.Answer is null ? $"There after {Sum(Legs(stops, false), numbers)}" : stop.Back ? $"There and back: {Sum(Legs(stops, false).Append(m.Answer.Work).Concat(Legs(stops, true)).Where(d => d > 0), numbers)}" : $"There after {Sum(Legs(stops, false), numbers)}");
                sounds.Add((come, "ding"));
            }
        }

        // ---------------------------------------------------------------- the message opened
        double end = Math.Max(at[^1] + takes[^1], 1.5);
        if (opens)
        {
            double left = tall ? 20 : 40, paneTop = beforeCaption + 44, paneHigh = tall ? 262 : Math.Min(290, bottom - paneTop - 8);
            var shown = Opened(sheet, left, paneTop, tall ? W - 40 : 1110, paneHigh, m, NetworkSizes.Of(m), map, first, numbers, tall);
            Sizes(sheet, shown.Boxes[0], tall ? 20 : 1186, tall ? paneTop + paneHigh + 14 : paneTop + 14, tall ? W - 40 : W - 1186 - 36, NetworkSizes.Of(m), numbers, tall, m, shown, input);
            bool open = false;
            for (int k = 0; k < steps.Count; k++)
            {
                if (steps[k].Open is not { } o || All(o) == open) continue;
                open = All(o);
                for (int j = 0; j < shown.Boxes.Count; j++)
                {
                    // From the outside in, and shut the other way round.
                    if (open) shown.Boxes[j].Fade(at[k] + 0.28 * j, 1, 0.35);
                    else shown.Boxes[j].Fade(at[k] + 0.1 * (shown.Boxes.Count - 1 - j), 0, 0.25);
                }
                if (open) sounds.Add((at[k], "pop"));
            }
            foreach (int i in reached.Skip(1))
            {
                var (stop, header, old) = (stops[i], stops[i].Header, stops[i - 1].Header);
                double t = there[i] + (Turns(i) ? -0.3 : 0.2);
                string part = tall ? "\n" : " ";
                shown.Say("link from", t, "from" + part + Name(header.LinkFrom), "from" + part + Name(old.LinkFrom));
                shown.Say("link to", t, "to" + part + Name(header.LinkTo), "to" + part + Name(old.LinkTo));
                shown.Say("ip from", t, "from" + part + header.From, "from" + part + old.From);
                shown.Say("ip to", t, "to" + part + header.To, "to" + part + old.To);
                shown.Say("port from", t, $"from port {header.FromPort}", $"from port {old.FromPort}");
                shown.Say("port to", t, $"to port {header.ToPort}", $"to port {old.ToPort}");
                if (Turns(i)) shown.Data(t, m.Answer!.Text, NetworkSizes.Of(m, m.Answer), numbers);
                double gone = reached.FirstOrDefault(j => j > i, -1) is > 0 and var after ? leaves[after] : double.PositiveInfinity;
                // One less at every router: the sum is seen while the message is there.
                if (stop.FewerHops)
                {
                    shown.Fields["hops left"].Say(t, $"hops: {old.Hops} \u2212 1 = {header.Hops}").Pulse(t);
                    if (double.IsFinite(gone)) shown.Fields["hops left"].Say(gone, $"hops left: {header.Hops}");
                }
                else shown.Say("hops left", t, $"hops left: {header.Hops}", $"hops left: {old.Hops}");
                void Marked(string tag, bool now)
                {
                    if (!now || !shown.Tags.TryGetValue(tag, out var f)) return;
                    f.Fade(t, 1, 0.2).Pulse(t);
                    if (double.IsFinite(gone)) f.Fade(gone, 0, 0.2);
                }
                Marked("new link", stop.NewLink);
                Marked("new address", stop.NewAddress);
                if (tall && stop.NewAddress)
                {
                    // No room for a mark beside it: the word is said with it.
                    string word = stop.Back ? "to" : "from", address = stop.Back ? header.To : header.From;
                    shown.Fields["ip " + word].Say(t, $"{word}, new\n{address}").Pulse(t);
                    if (double.IsFinite(gone)) shown.Fields["ip " + word].Say(gone, $"{word}\n{address}");
                }
                if (stop.NewLink) sounds.Add((t, "tick"));
            }
        }
        Notes(sheet, n, at);
        return new FigurePlan(sheet) { Steps = at, End = Math.Max(end, sheet.Last) + 0.3, Sounds = sounds.OrderBy(s => s.Item1).ToList() };
    }

    private static int IndexOf(IReadOnlyList<int> list, int value) { for (int i = 0; i < list.Count; i++) if (list[i] == value) return i; return -1; }

    private static IEnumerable<double> Legs(IReadOnlyList<NetStop> stops, bool back) =>
        Enumerable.Range(1, stops.Count - 1).Where(i => stops[i].Back == back && stops[i - 1].Back == back).Select(i => stops[i].At - stops[i - 1].At);

    /// <summary>"2 + 8 + 20 = 30 ms"; one alone is only itself.</summary>
    private static string Sum(IEnumerable<double> parts, NumberStyle numbers)
    {
        var list = parts.ToList();
        string One(double v) => Ms(v, numbers)[..^3];
        return list.Count < 2 ? Ms(list.Sum(), numbers) : string.Join(" + ", list.Select(One)) + " = " + Ms(list.Sum(), numbers);
    }

    /// <summary>A computer or device as a card: its picture, its name, its address.</summary>
    private static Figure PathCard(FigureSheet sheet, NetPlace p, NetLook look, double x, double y, double w, double h, string? address)
    {
        var card = sheet.Box(x, y, w, h, "", "panel", "line");
        (card.Corner, card.Shadow, card.Name) = (14, true, "place " + p.Name);
        bool two = Fit(p.Name, 24, w - 16) < 21;
        double picture = address is null && !two ? 52 : two && address is not null || address is not null && h < 116 ? 32 : 42, at = y - h / 2 + 10 + picture / 2;
        Picture(sheet, look, x, at, picture).On(card).Layer = 1;
        double size = two ? 21 : Fit(p.Name, 24, w - 16), tall = size * 1.4 * (two ? 2 : 1), under = at + picture / 2 + 4 + tall / 2;
        var name = sheet.Label(x, under, w - 6, p.Name, size, "ink", "center", "semibold", two ? 2 : 1).On(card);
        (name.Name, name.Layer) = ("name " + p.Name, 1);
        if (address is null) return card;
        var label = sheet.Label(x, y + h / 2 - 17, w - 4, address, Fit(address, 20, w - 8, true), "soft", "center", "code").On(card);
        (label.Name, label.Layer) = ("address " + p.Name, 1);
        return card;
    }

    /// <summary>The opened message: its boxes from the outside in, the words in them that change, and the marks beside those.</summary>
    private sealed class OpenedMessage
    {
        public List<Figure> Boxes { get; } = new();
        public Dictionary<string, Figure> Fields { get; } = new();
        public Dictionary<string, Figure> Tags { get; } = new();
        public Action<double, string, NetSizes, NumberStyle> Data { get; set; } = (_, _, _, _) => { };

        public void Say(string field, double at, string text, string before)
        {
            if (text != before && Fields.TryGetValue(field, out var f)) f.Say(at, text);
        }
    }

    /// <summary>Nested boxes: the frame, in it the packet, in that the piece of the program's data; each header with its size and what it says.</summary>
    private static OpenedMessage Opened(FigureSheet sheet, double left, double top, double w, double h, NetMessage m, NetSizes sizes, NetMap map, NetHeader header, NumberStyle numbers, bool tall)
    {
        var result = new OpenedMessage();
        var wraps = sizes.Wraps.Reverse().ToList();
        var share = wraps.ToDictionary(x => x.Id, x => x.Id switch { "link" => 1.24, "network" => 1.42, "transport" => 1.06, _ => 0.74 });
        double tail = tall ? 88 : 108, unit = (w - tail - 14 * wraps.Count) / (share.Values.Sum() + 1.15), size = tall ? 21 : 23;
        double x = left, right = left + w, y = top, bottom = top + h;
        Figure? outer = null;
        void Texts(Figure box, double from, double wide, double boxTop, string title, string bytes, string name, params (string Id, string Text)[] fields)
        {
            double at = boxTop + 12 + 17, middle = from + wide / 2, room = wide - 8;
            var head = sheet.Label(middle, at, room, title, Fit(title, 24, room - 6), "ink", "center", "semibold").On(box);
            var many = sheet.Label(middle, at + 32, room, bytes, Fit(bytes, 23, room - 6), "ink", "center").On(box);
            (head.Layer, many.Layer, many.Name) = (2, 2, "bytes " + name);
            at += 32 + 18;
            foreach (var (id, text) in fields)
            {
                int lines = text.Contains('\n') ? 2 : 1;
                double line = size * 1.4 * lines, letters = Fit(text.Split('\n').OrderByDescending(p => p.Length).First(), size, room - 4);
                var f = sheet.Label(middle, at + line / 2, room, text, letters, "ink", "center", "regular", lines).On(box);
                (f.Layer, f.Name) = (2, id);
                result.Fields[id] = f;
                at += line;
            }
        }
        // On an upright picture the boxes are narrow: the word stands over the name.
        string Named(string word, string name) => word + (tall ? "\n" : " ") + name;
        string longest = map.Places.Select(p => p.Name).OrderByDescending(s => s.Length).First();
        foreach (var wrap in wraps)
        {
            double cell = unit * share[wrap.Id];
            string colour = LayerColour[wrap.Id];
            var box = sheet.Area(x, y, right - x, bottom - y, "", colour + "-soft", colour);
            (box.Corner, box.Opacity, box.Name, box.Layer) = (10, 0, "header " + wrap.Id, 1);
            result.Boxes.Add(box);
            outer ??= box;
            string title = wrap.Id switch { "link" => tall ? "Frame" : "Frame (Ethernet)", "network" => "Packet (IP)", "encryption" => "TLS", _ => wrap.Sign };
            string bytes = wrap.Id == "link" ? numbers.Write(wrap.Front, 0) + " bytes" : Bytes(wrap.Id == "encryption" && sizes.Frames > 1 ? wrap.Front : wrap.Bytes, numbers);
            double inner = right - (wrap.Behind > 0 && wrap.Id == "link" ? tail : 14);
            switch (wrap.Id)
            {
                case "link":
                    Texts(box, x, cell, y, title, bytes, wrap.Id, ("link from", Named("from", map.Places[header.LinkFrom].Name)), ("link to", Named("to", map.Places[header.LinkTo].Name)));
                    foreach (var id in new[] { "link from", "link to" }) result.Fields[id].TextSize = Fit((tall ? "" : "from ") + longest, size, cell - 12);
                    result.Tags["new link"] = Tag(sheet, x + cell / 2, bottom - 26, "new").On(box);
                    // Behind the packet: a check, and what fills a short frame up.
                    double mid = (inner + right) / 2;
                    sheet.Label(mid, y + 29, tail - 6, "End", 24, "ink", "center", "semibold").On(box).Layer = 2;
                    var behind = sheet.Label(mid, y + 61, tail - 4, Bytes(wrap.Behind, numbers), Fit(Bytes(wrap.Behind, numbers), 22, tail - 10), "ink").On(box);
                    (behind.Layer, behind.Name) = (2, "bytes end");
                    sheet.Label(mid, y + 95, tail - 4, "a check", Fit("a check", size, tail - 10), "ink").On(box).Layer = 2;
                    if (sizes.Padding > 0)
                    {
                        string empty = $"{numbers.Write(sizes.Padding, 0)} more\nare empty";
                        var filled = sheet.Label(mid, y + 95 + 46, tail - 4, empty, Fit("are empty", size, tail - 8), "ink", "center", "regular", 2).On(box);
                        (filled.Layer, filled.Name) = (2, "padding");
                    }
                    break;
                case "network":
                    Texts(box, x, cell, y, title, bytes, wrap.Id, ("ip from", Named("from", header.From)), ("ip to", Named("to", header.To)), ("hops left", $"hops left: {header.Hops}"));
                    foreach (var id in new[] { "ip from", "ip to" }) result.Fields[id].TextSize = Fit(tall ? "192.168.100.100" : "from 192.168.100.100", size, cell - 8);
                    result.Fields["hops left"].TextSize = Fit("hops: 64 \u2212 1 = 63", size, cell - 10);
                    if (!tall) result.Tags["new address"] = Tag(sheet, x + cell / 2, bottom - 26, "new address", "warn").On(box);
                    break;
                case "transport":
                    Texts(box, x, cell, y, title, bytes, wrap.Id, ("port from", $"from port {header.FromPort}"), ("port to", $"to port {header.ToPort}"));
                    break;
                default:
                    Texts(box, x, cell, y, title, bytes, wrap.Id, ("seal", "encrypted"));
                    break;
            }
            foreach (var f in result.Tags.Values) f.Opacity = 0;
            (x, y, right, bottom) = (x + cell, y + 12, inner, bottom - 12);
        }
        var data = sheet.Area(x, y, right - x, bottom - y, "", "accent-soft", "accent");
        (data.Corner, data.Opacity, data.Name, data.Layer) = (10, 0, "data", 1);
        result.Boxes.Add(data);
        double middle = (x + right) / 2, room = right - x - 10;
        sheet.Label(middle, y + 29, room, "Data", 24, "ink", "center", "semibold").On(data).Layer = 2;
        var count = sheet.Label(middle, y + 61, room, Bytes(sizes.FirstData, numbers), Fit("10,000 bytes", 22, room - 4), "ink").On(data);
        (count.Layer, count.Name) = (2, "bytes data");
        double words = Math.Min(Fit(m.Text, 21, room * 1.7, true), m.Answer is { } a ? Fit(a.Text, 21, room * 1.7, true) : 21);
        var text2 = sheet.Label(middle, y + 61 + 20 + words * 1.4, room, m.Text, Math.Max(18, words), "ink", "center", "code", 2).On(data);
        (text2.Layer, text2.Name) = (2, "text data");
        result.Data = (t, said, next, style) => { text2.Say(t, said); count.Say(t, Bytes(next.FirstData, style)); };
        return result;
    }

    /// <summary>What is sent for the data, as one bar to scale, with the share that is data.</summary>
    private static void Sizes(FigureSheet sheet, Figure on, double left, double top, double w, NetSizes sizes, NumberStyle numbers, bool tall, NetMessage m, OpenedMessage opened, PlanInput input)
    {
        string All(NetSizes s) => s.Frames > 1 ? $"{numbers.Write(s.Frames, 0)} frames, {Bytes(s.Total, numbers)}" : $"{Bytes(s.Total, numbers)} are sent";
        string Shares(NetSizes s) => $"{Percent(s.Share, numbers)} of it is data";
        double size = tall ? 27 : 28, y = top + 20;
        var total = sheet.Label(left, y, tall ? w * 0.56 : w, All(sizes), Fit(All(sizes), size, tall ? w * 0.55 : w - 6), "ink", "left", "semibold").On(on);
        (total.Name, total.Layer) = ("total", 2);
        double shareY = tall ? y : y + 104;
        var share = sheet.Label(tall ? left + w : left, shareY, tall ? w * 0.42 : w, Shares(sizes), 25, "ink", tall ? "right" : "left").On(on);
        (share.Name, share.Layer) = ("share", 2);
        // To scale: what the headers take of it, and the data.
        double barY = y + 52, x = left;
        int data = sizes.Data, around = sizes.Total - data;
        var bars = new List<Figure>();
        foreach (var (bytes, colour, name) in new[] { (around, "soft", "headers"), (data, "accent", "data") })
        {
            double wide = Math.Max(3, w * bytes / Math.Max(1.0, sizes.Total));
            var part = sheet.Area(x, barY - 16, Math.Min(wide, left + w - x), 32, "", colour == "accent" ? "accent-soft" : colour, colour == "accent" ? "accent" : "none").On(on);
            (part.Corner, part.Layer, part.Name) = (3, 2, "bar " + name);
            bars.Add(part);
            if (m.Answer is null && wide > FigureKit.WidthOf(name, 22) + 14)
            {
                var word = sheet.Label(x + wide / 2, barY, wide, name, 22, colour == "accent" ? "ink" : "back", "center", "semibold").On(on);
                (word.Layer, word.Name) = (3, "bar word " + name);
            }
            x += wide;
        }
        if (sizes.Frames > 1)
        {
            string each = $"The first one is shown: {Bytes(sizes.First, numbers)}";
            bool halves = !tall && Fit(each, 24, w - 6) < 21;
            if (halves) each = each.Replace(": ", ":\n");
            sheet.Label(left, (tall ? barY + 38 : shareY + 38) + (halves ? 15 : 0), w, each, halves ? 24 : Fit(each, 24, w - 6), "soft", "left", "regular", halves ? 2 : 1).On(on).Layer = 2;
        }
        if (m.Answer is not { } answer) return;
        // The answer has sizes of its own: they take the place of the message's when it starts.
        var next = NetworkSizes.Of(m, answer);
        var before = opened.Data;
        opened.Data = (t, said, s, style) =>
        {
            before(t, said, s, style);
            total.Say(t, All(next));
            share.Say(t, Shares(next));
            double headers = Math.Max(3, w * (next.Total - next.Data) / Math.Max(1.0, next.Total));
            bars[0].Resize(t, w: headers).Move(t, x: left + headers / 2, seconds: 0.5);
            bars[1].Resize(t, w: Math.Max(3, w - headers)).Move(t, x: left + (w + headers) / 2, seconds: 0.5);
        };
    }
}
