namespace ClickTrail.Core.Video;

/// <summary>A message going down through the layers of the sender, along the wire, and up through those of the receiver.</summary>
public sealed partial class NetworkFamily
{
    /// <summary>One stop of the message: in which column (computer), at which layer (the wire after the last), and with how many of the headers round it.</summary>
    private sealed record LayerStage(int Column, int Row, string Layer, bool Down, int Wrapped, string Says);

    private static readonly IReadOnlyList<NetStep> DownAndUp = new[] { new NetStep { Run = "wire" }, new NetStep { Run = "all" } };

    private static IEnumerable<string> LayerProblems(Network n)
    {
        var map = NetworkRoutes.Read(n);
        bool wrong = false;
        foreach (var problem in MessageProblems(n, map)) { wrong = true; yield return problem; }
        if (n.Message!.Answer is not null) yield return "with \"layers\" one message is followed: leave out its \"answer\".";
        if (wrong || NetworkRoutes.WayOf(map, n.Message) is not { } way) yield break;
        if (way.Count > 3) { yield return $"with \"layers\" at most one router or switch lies between the two; the way goes through {way.Count - 2}. Leave some out."; yield break; }
        if (n.Message.Hops < 2 && way.Count > 2) yield return "with \"layers\" the message has to arrive: give it more \"hops\".";
        foreach (var problem in Reaches(n.Steps, Stages(map, n.Message, way, false).Select(s => s.Layer).ToList(), 0).Problems) yield return problem;
    }

    /// <summary>The stops in order. A router opens the frame, looks at the address, and wraps the packet in a new frame; a switch passes the frame on.</summary>
    private static IReadOnlyList<LayerStage> Stages(NetMap map, NetMessage m, IReadOnlyList<int> way, bool wide)
    {
        var wraps = NetworkSizes.Of(m).Wraps;
        var trip = NetworkRoutes.Follow(map, m, way);
        var stages = new List<LayerStage>();
        int link = wraps.Count, network = link - 1;
        string Name(int i) => map.Places[i].Name;
        for (int c = 0; c < way.Count; c++)
        {
            var header = trip.Stops[c].Header;
            bool first = c == 0, last = c == way.Count - 1;
            if (first)
            {
                stages.Add(new LayerStage(c, 0, "application", true, 0, ""));
                for (int r = 1; r <= link; r++)
                    stages.Add(new LayerStage(c, r, wraps[r - 1].Id, true, r, wraps[r - 1].Id switch { "encryption" => "locked", "transport" => $"to port {header.ToPort}", "network" => "to " + header.To, _ => "to " + Name(header.LinkTo) }));
            }
            else if (last)
            {
                for (int r = link; r >= 1; r--)
                    stages.Add(new LayerStage(c, r, wraps[r - 1].Id, false, r, wraps[r - 1].Id switch { "encryption" => "unlocked", "transport" => $"for port {header.ToPort}", "network" => $"for me: {header.To}", _ => "for me" }));
                stages.Add(new LayerStage(c, 0, "application", false, 0, ""));
            }
            else if (map.Role(way[c]) == NetRole.Switch) stages.Add(new LayerStage(c, link, "link", true, link, wide ? "to " + Name(header.LinkTo) + ", passed on" : "passed on as it is"));
            else
            {
                stages.Add(new LayerStage(c, link, "link", false, link, "for me"));
                stages.Add(new LayerStage(c, network, "network", false, network, (wide ? "not for me, " : "") + $"hops left: {header.Hops}"));
                stages.Add(new LayerStage(c, link, "link", true, link, "to " + Name(header.LinkTo)));
            }
            if (!last) stages.Add(new LayerStage(c, link + 1, "wire", true, link, ""));
        }
        return stages;
    }

    /// <summary>How many bytes there are with the first so many headers round the data (in the first frame).</summary>
    private static int Wrapped(NetSizes sizes, int headers)
    {
        int bytes = sizes.FirstData;
        for (int i = 0; i < headers; i++) bytes += WrapBytes(sizes, i);
        return bytes;
    }

    private static int WrapBytes(NetSizes sizes, int i) => sizes.Wraps[i].Id switch
    {
        "encryption" => sizes.Frames > 1 ? sizes.Wraps[i].Front : sizes.Wraps[i].Bytes,
        "link" => sizes.Wraps[i].Bytes + sizes.Padding,
        _ => sizes.Wraps[i].Bytes,
    };

    private static string? DescribeLayers(Network n)
    {
        var map = NetworkRoutes.Read(n);
        if (NetworkRoutes.WayOf(map, n.Message!) is not { } way) return null;
        var sizes = NetworkSizes.Of(n.Message!);
        string Name(int i) => map.Places[i].Name;
        var grows = Enumerable.Range(1, sizes.Wraps.Count).Select(i => $"{NumberStyle.Plain.Write(Wrapped(sizes, i), 0)} with {(sizes.Wraps[i - 1].Id == "link" ? "the frame" : sizes.Wraps[i - 1].Sign)}").ToList();
        return $"{Name(way[0])} wraps the message \"{n.Message!.Text}\" on its way down through the layers: {Bytes(sizes.FirstData, NumberStyle.Plain)} become {Listed(grows)}. "
            + (way.Count > 2 ? map.Role(way[1]) == NetRole.Router ? $"{Name(way[1])} opens the frame, reads the address and puts a new frame round the packet. " : $"{Name(way[1])} passes the frame on as it is. " : "")
            + $"{Name(way[^1])} takes the headers off again on the way up.";
    }

    private ScenePlan PlanLayers(Network n, PlanInput input)
    {
        var map = NetworkRoutes.Read(n);
        var m = n.Message!;
        var sheet = Sheet(input, m.Secure || NetworkRoutes.WayOf(map, m) is { Count: > 2 });
        if (NetworkRoutes.WayOf(map, m) is not { } way || way.Count > 3) return new FigurePlan(sheet);
        bool tall = input.Tall;
        var numbers = input.Numbers;
        var sizes = NetworkSizes.Of(m);
        var stages = Stages(map, m, way, !tall);
        var steps = n.Steps.Count > 0 ? n.Steps : DownAndUp;
        var until = Reaches(steps, stages.Select(s => s.Layer).ToList(), 0).Until;
        int link = sizes.Wraps.Count, rows = link + 1;
        double W = sheet.Width, H = sheet.Height, bottom = H - (Noted(n) ? 98 : 24);

        // ---------------------------------------------------------------- the grid: a row for each layer, a column for each computer
        double names = tall ? 178 : 250, top = tall ? 112 : 92, wireHigh = tall ? 84 : 58, rowHigh = (bottom - wireHigh - top) / rows, gap = 10;
        double wide = (W - 20 - names - gap * (way.Count - 1) - 10) / way.Count, wireY = bottom - wireHigh / 2;
        double Left(int c) => names + c * (wide + gap);
        double RowY(int r) => top + (r + 0.5) * rowHigh;
        for (int r = 0; r < rows; r++)
        {
            var band = sheet.Area(12, top + r * rowHigh + 4, W - 24, rowHigh - 8, "", "panel", "none");
            (band.Corner, band.Flat, band.Layer, band.Name) = (12, true, -3, "layer " + (r == 0 ? "application" : sizes.Wraps[r - 1].Id));
            string name = r == 0 ? "Application" : sizes.Wraps[r - 1].Name, does = r == 0 ? "what the program says" : sizes.Wraps[r - 1].Does;
            if (r > 0 && sizes.Wraps[r - 1].Id is "transport" or "network") name += $" ({(r > 0 ? sizes.Wraps[r - 1].Sign : "")})";
            double nameSize = Fit("Transport (TCP)", tall ? 22 : 26, names - 34), linesHigh = 22 * 1.4 * (tall ? 3 : 2);
            sheet.Label(26, RowY(r) - linesHigh / 2 - 2, names - 24, name, nameSize, "ink", "left", "semibold").Layer = -1;
            var says = sheet.Label(26, RowY(r) + 19, names - 30, does, tall ? 21 : 23, "soft", "left", "regular", tall ? 3 : 2);
            (says.Layer, says.Rise) = (-1, "top");
            (says.H, says.Y) = (linesHigh, RowY(r) + 18 + (tall ? 6 : 2));
        }
        double head = tall ? 52 : 46;
        for (int c = 0; c < way.Count; c++)
        {
            var place = map.Places[way[c]];
            string does = c == 0 ? "wraps it" : c == way.Count - 1 ? "unwraps it" : map.Role(way[c]) == NetRole.Router ? "a new frame" : "passes it on";
            double size = Fit(place.Name, 27, wide - 78), text = Math.Max(FigureKit.WidthOf(place.Name, size), FigureKit.WidthOf(does, 23) + 30), x = Left(c) + (wide - text - 62) / 2;
            Picture(sheet, map.Look(way[c]), x + 24, head, 48).Name = "place " + place.Name;
            sheet.Label(x + 62, head - 16, text + 14, place.Name, size, "ink", "left", "semibold").Name = "name " + place.Name;
            if (c == 0 || c == way.Count - 1) sheet.Icon(x + 73, head + 19, 24, c == 0 ? "arrow-down" : "arrow-up", "accent");
            sheet.Label(x + 62 + (c == 0 || c == way.Count - 1 ? 28 : 0), head + 19, text, does, 23, "soft", "left");
        }
        var wire = sheet.Line(Left(0) + wide / 2, wireY, Left(way.Count - 1) + wide / 2, wireY, "line", 6);
        (wire.Layer, wire.Name) = (-2, "wire");
        sheet.Label(26, wireY, names - 24, "The wire", tall ? 22 : 26, "ink", "left", "semibold");

        // ---------------------------------------------------------------- when everything happens
        double Takes(int i) => stages[i].Layer == "wire" ? 1.9 : 1.35;
        var takes = new double[steps.Count];
        for (int k = 0; k < steps.Count; k++) takes[k] = 0.3 + Enumerable.Range((k == 0 ? 0 : until[k - 1]) + 1, until[k] - (k == 0 ? 0 : until[k - 1])).Sum(Takes);
        var at = input.Steps(steps.Select(s => s.At).ToList(), takes, 1, 1.4, 1.0);
        var starts = Enumerable.Repeat(double.PositiveInfinity, stages.Count).ToArray();
        starts[0] = 0.3;
        for (int k = 0; k < steps.Count; k++)
        {
            double t = at[k] + 0.1;
            for (int i = (k == 0 ? 0 : until[k - 1]) + 1; i <= until[k]; i++) { starts[i] = t; t += Takes(i); }
        }
        var sounds = new List<(double, string)>();

        // ---------------------------------------------------------------- the message at every stop
        double end = tall ? way.Count > 2 ? 20 : 38 : 50, headWide = Math.Min(tall ? 66 : 92, (wide - end - 24 - Math.Max(84, wide * 0.3)) / link), boxHigh = Math.Min(tall ? 62 : 52, rowHigh - (tall ? 100 : 70));
        double dataWide = Math.Min(tall ? 200 : 240, wide - end - 24 - headWide * link);
        double dataLeft(int c) => Left(c) + wide - 12 - end - 4 - dataWide;
        double high = tall ? 22 : 24, small = 21, dataSize = Math.Min(22, Fit(boxHigh > 66 ? m.Text.Split(' ').OrderByDescending(w => w.Length).First() : m.Text, 22, dataWide - 12, true));
        // Where the box is too small for what it says, it only says that it is the data.
        bool holds = dataSize >= 18 && (boxHigh <= 66 || FigureKit.WidthOf(m.Text, dataSize, true) < (dataWide - 12) * 1.7);
        if (!holds) dataSize = 22;
        Figure? Header(int c, int i, double y)
        {
            var wrap = sizes.Wraps[i];
            string sign = wrap.Id == "link" && headWide < 58 ? "Eth" : wrap.Sign;
            var box = sheet.Box(dataLeft(c) - headWide * (i + 0.5), y, headWide - 3, boxHigh, sign, LayerColour[wrap.Id] + "-soft", LayerColour[wrap.Id], "ink", Fit(sign, high, headWide - 9));
            (box.Pad, box.Corner, box.Font, box.Layer, box.Name) = (1, 6, "semibold", 2, $"head {wrap.Id}");
            return box;
        }
        var groups = new Dictionary<int, List<Figure>>();
        for (int i = 0; i < stages.Count; i++)
        {
            var stage = stages[i];
            double t = starts[i];
            if (!double.IsFinite(t)) break;
            int c = stage.Column;
            if (stage.Layer == "wire")
            {
                // The frame travels along the wire as one piece.
                string text = Bytes(sizes.First, numbers);
                double pill = FigureKit.WidthOf(text, 23) + 40;
                var frame = sheet.Box(Left(c) + wide / 2, RowY(rows - 1), pill, 44, text, "accent-soft", "accent", "ink", 23);
                (frame.Shape, frame.Font, frame.Layer, frame.Thick, frame.Name) = ("pill", "semibold", 5, 3, $"frame {c + 1}");
                frame.Show(t, "pop", 0.3).Move(t + 0.2, y: wireY, seconds: 0.35).Move(t + 0.6, x: Left(c + 1) + wide / 2, seconds: 1.0).Hide(t + 1.75, 0.2);
                wire.Paint(t + 0.6, edge: "accent", seconds: 0.4).Paint(t + 1.7, edge: "line", seconds: 0.4);
                sounds.Add((t + 0.6, "whoosh"));
                Quiet(i);
                continue;
            }
            double shift = tall ? 16 : 3, y = RowY(stage.Row) + shift, before = i > 0 && stages[i - 1].Layer != "wire" ? RowY(stages[i - 1].Row) + shift : y;
            var group = new List<Figure>();
            var data = sheet.Box(dataLeft(c) + dataWide / 2, before, dataWide - 3, boxHigh, holds ? m.Text : "data", "accent-soft", "accent", "ink", dataSize);
            (data.Font, data.Pad, data.Corner, data.Layer, data.Name, data.Lines) = (holds ? "code" : "semibold", 3, 6, 2, "data", boxHigh > 66 ? 2 : 1);
            group.Add(data);
            for (int j = 0; j < stage.Wrapped; j++) group.Add(Header(c, j, before)!);
            Figure? tail = null;
            if (stage.Wrapped == link)
            {
                tail = sheet.Box(dataLeft(c) + dataWide + end / 2 + 1, before, end - 2, boxHigh, end > 34 ? "end" : "", "info-soft", "info", "ink", Fit("end", 21, end - 8));
                (tail.Pad, tail.Corner, tail.Font, tail.Layer, tail.Name) = (1, 6, "semibold", 2, "tail");
                group.Add(tail);
            }
            // What is new here comes in when the rest is in its place; what came from the layer before moves over from there.
            bool moves = Math.Abs(before - y) > 1;
            var fresh = stage.Down && moves ? group.Where(f => f == tail || f.Name == "head " + stage.Layer).ToList() : new List<Figure>();
            foreach (var f in group)
            {
                if (fresh.Contains(f)) { f.Y = y; f.Show(t + 0.5, f == tail ? "right" : "left", 0.35); }
                else if (moves) f.Show(t, "none").Move(t, y: y, seconds: 0.5);
                else f.Show(t, i == 0 ? "pop" : "fade", 0.3);
            }
            if (i > 0 && moves) sounds.Add((t + 0.5, fresh.Count > 0 ? "tick" : "whoosh"));
            double told = t + (moves ? 0.65 : 0.25);
            // How big each piece is, what the header says, and the size of it all.
            foreach (var f in group)
            {
                int bytes = f == data ? sizes.FirstData : f == tail ? sizes.Wraps[^1].Behind + sizes.Padding : f.Name == "head link" ? sizes.Wraps[^1].Front : WrapBytes(sizes, sizes.Wraps.ToList().FindIndex(w => "head " + w.Id == f.Name));
                string text = numbers.Write(bytes, 0);
                var count = sheet.Label(f.X, y + boxHigh / 2 + 16, Math.Max(f.W + 2, 24), text, Fit(text, small, Math.Max(f.W, 22)), "soft").Show(told, "fade", 0.25);
                (count.Layer, count.Name) = (1, "count");
                f.Name = $"{f.Name} {i + 1}";
                groups.TryAdd(i, new());
                groups[i].AddRange(new[] { f, count });
            }
            string whole = Bytes(Wrapped(sizes, stage.Wrapped), numbers);
            double lineY = y - boxHigh / 2 - 19, wholeWide = FigureKit.WidthOf(whole, high) + 10;
            var total = sheet.Label(Left(c) + wide - 12, lineY, wholeWide + 8, whole, high, "ink", "right", "semibold").Show(told, "fade", 0.25);
            (total.Layer, total.Name) = (1, $"total {i + 1}");
            groups[i].Add(total);
            string said = stage.Says.Length == 0 && !holds ? m.Text : stage.Says;
            if (said.Length > 0)
            {
                double room = tall ? wide - 16 : wide - 24 - wholeWide;
                var says = sheet.Label(Left(c) + (tall ? 8 : 12), tall ? lineY - 31 : lineY, room, said, Fit(said, 21, room - 6), "ink", "left").Show(told, "fade", 0.25);
                (says.Layer, says.Name) = (1, $"says {i + 1}");
                groups[i].Add(says);
            }
            Quiet(i);
        }

        // What the message has left behind steps back; at a router the first look at the frame makes room for the second.
        void Quiet(int i)
        {
            for (int j = i - 1; j >= 0; j--)
            {
                if (!groups.TryGetValue(j, out var old)) continue;
                bool again = stages[i].Column == stages[j].Column && stages[i].Row == stages[j].Row;
                if (again) foreach (var f in old) f.Hide(starts[i] + 0.1, 0.25);
                else if (j == i - 1) foreach (var f in old) f.Fade(starts[i] + 0.45, 0.42);
            }
        }

        Notes(sheet, n, at);
        double done = Math.Max(at[^1] + takes[^1], 1.8);
        // At the end the whole way is seen again.
        if (until[^1] == stages.Count - 1)
            foreach (var (j, list) in groups)
                if (!stages.Skip(j + 1).Any(s => s.Column == stages[j].Column && s.Row == stages[j].Row)) foreach (var f in list) f.Fade(done, 1, 0.5);
        return new FigurePlan(sheet) { Steps = at, End = Math.Max(done + 0.5, sheet.Last) + 0.3, Sounds = sounds.OrderBy(s => s.Item1).ToList() };
    }
}
