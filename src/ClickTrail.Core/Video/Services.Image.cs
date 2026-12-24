using System.Globalization;

namespace ClickTrail.Core.Video;

/// <summary>An image built layer by layer from its file, and the containers started from it.</summary>
public sealed partial class ServicesFamily
{
    private const int MostLines = 12, MostLayers = 8, MostContainers = 4;

    /// <summary>The steps as they are played: without any the image is built and every container started.</summary>
    internal static IReadOnlyList<ServiceStep> ImageSteps(ServiceImage image, Services v) =>
        v.Steps.Count > 0 ? v.Steps : image.Containers.Select(c => new ServiceStep { Start = c.Name }).Prepend(new ServiceStep { Build = "all" }).ToList();

    private static IEnumerable<string> ImageProblems(ServiceImage image, Services v)
    {
        foreach (var strange in Strangers(v, "an image", "build", "change", "start", "stop")) yield return strange;
        if (image.Layers.Count == 0) { yield return "the \"image\" needs \"layers\": the lines of the file it is built from ([{ \"text\": \"FROM base:22\", \"size\": 180 }, { \"text\": \"COPY . .\" }])."; yield break; }
        if (string.IsNullOrWhiteSpace(image.Name)) yield return "the \"image\" needs a \"name\" (\"shop:1.0\").";
        if (image.Layers.Any(l => string.IsNullOrWhiteSpace(l.Text))) { yield return "each of the \"layers\" needs its \"text\": the line of the file (\"RUN npm ci\")."; yield break; }
        if (image.Layers.FirstOrDefault(l => !ImageBuilds.Known(l.Text)) is { } odd) yield return $"\"{odd.Text}\" is not a line of a build file: each starts with a word such as {ImageBuilds.Words}.";
        else if (image.Layers.First(l => ImageBuilds.Word(l.Text) != "ARG" || image.Layers.All(x => ImageBuilds.Word(x.Text) == "ARG")) is var first && ImageBuilds.Word(first.Text) != "FROM") yield return "the first line of the image has to be FROM: what it is built on (\"FROM base:22\").";
        if (image.Layers.Count > MostLines) yield return $"the image has {image.Layers.Count} lines, and up to {MostLines} can be read at once.";
        else if (image.Layers.Count(l => ImageBuilds.MakesLayer(l.Text)) > MostLayers) yield return $"the image has more than {MostLayers} layers: put some of its lines together (RUN … && …).";
        foreach (var l in image.Layers)
        {
            if (l.Size is < 0 or double.NaN) yield return $"\"{l.Text}\": \"size\" is in MB, 0 or more.";
            if (l.Seconds is < 0 or double.NaN) yield return $"\"{l.Text}\": \"seconds\" must be 0 or more.";
        }
        if (image.Containers.Any(c => string.IsNullOrWhiteSpace(c.Name))) { yield return "each of the \"containers\" needs a \"name\"."; yield break; }
        if (image.Containers.GroupBy(c => c.Name.Trim(), StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1) is { } twice) yield return $"two containers are named \"{twice.Key}\": give each its own name.";
        if (image.Containers.Count > MostContainers) yield return $"it has {image.Containers.Count} containers, and up to {MostContainers} can be read at once.";
        foreach (var c in image.Containers) if (c.Port is not null && ImageBuilds.Port(c.Port) is null) yield return $"\"{c.Name}\": \"port\" is the port outside and the one inside (\"8080:80\"), not \"{c.Port}\".";
        foreach (var problem in ImageBuilds.Follow(image, ImageSteps(image, v)).Problems) yield return problem;
    }

    private static string Size(double mb, NumberStyle? style = null) => mb >= 1000 ? (style ?? NumberStyle.Plain).Write(Math.Round(mb / 1000, 1), 1) + " GB" : (style ?? NumberStyle.Plain).Write(Math.Round(mb, mb < 10 && mb != Math.Round(mb) ? 1 : 0), mb < 10 && mb != Math.Round(mb) ? 1 : 0) + " MB";
    private static string Seconds(double s) => s >= 60 ? $"{Math.Floor(Math.Round(s) / 60):0} min {Math.Round(s) % 60:00} s" : (s < 10 && s != Math.Round(s) ? Math.Round(s, 1).ToString("0.#", CultureInfo.InvariantCulture) : Math.Round(s).ToString("0", CultureInfo.InvariantCulture)) + " s";
    /// <summary>What a layer is called: what it puts in, or its line without the word it starts with.</summary>
    private static string Holds(ImageLayer layer) => layer.Adds is { Length: > 0 } adds ? adds : layer.Text.Trim();

    private static string DescribeImage(ServiceImage image, Services v)
    {
        var layers = image.Layers.Where(l => ImageBuilds.MakesLayer(l.Text)).ToList();
        string said = $"The image {image.Name} is built in {layers.Count} layers: {string.Join(", ", layers.Select(Holds))}.";
        if (layers.Sum(l => l.Size ?? 0) is > 0 and var size) said += $" It is {Size(size)}.";
        foreach (var beat in ImageBuilds.Follow(image, ImageSteps(image, v)).Beats)
        {
            if (beat.Changed >= 0) said += $" The line \"{image.Layers[beat.Changed].Text}\" changes.";
            if (beat.Cached.Count > 0 && beat.Builds.Count > 0) said += $" Only {string.Join(", ", beat.Builds.Where(i => ImageBuilds.MakesLayer(image.Layers[i].Text)).Select(i => Holds(image.Layers[i])))} is built again.";
            if (beat.Start >= 0) said += beat.Clash is { } clash ? $" The container {image.Containers[beat.Start].Name} does not start: {clash}." : $" The container {image.Containers[beat.Start].Name} runs from it{(ImageBuilds.Port(image.Containers[beat.Start].Port) is { } p ? $" on port {p.Out}" : "")}.";
            if (beat.Stop >= 0) said += $" The container {image.Containers[beat.Stop].Name} is stopped.";
        }
        return said;
    }

    private static ScenePlan PlanImage(ServiceImage image, Services v, PlanInput input)
    {
        int n = image.Layers.Count;
        if (n == 0) return new FigurePlan(new FigureSheet()) { End = 1 };
        var steps = ImageSteps(image, v);
        var beats = ImageBuilds.Follow(image, steps).Beats;
        bool tall = input.Tall, noted = Noted(v);
        var lines = image.Layers.Select(l => (l.Text ?? "").Trim()).ToList();
        var layers = Enumerable.Range(0, n).Where(i => ImageBuilds.MakesLayer(lines[i])).ToList();
        var settings = Enumerable.Range(0, n).Except(layers).ToList();
        bool sized = layers.Any(i => image.Layers[i].Size is not null), timed = image.Layers.Any(l => l.Seconds is not null);
        int containers = image.Containers.Count;

        // Where everything stands: the file, the image that grows from the bottom, the containers.
        double text = 23, codeH = n * text * FigureKit.CodeLine + 42 + 32, head = (sized || timed ? 100 : 62) + (settings.Count > 0 ? 50 : 0), note = noted ? 96 : 16;
        double codeW = (lines.Max(l => l.Length) + 4) * text * FigureKit.CodeLetter + 44, upright = Math.Clamp(codeW + 40, 840, 1000);
        double fileW = tall ? upright - 40 : Math.Clamp(codeW, 380, 640);
        double holds = layers.Select(i => FigureKit.WidthOf(Holds(image.Layers[i]), 24) + (sized ? 190 : 170)).DefaultIfEmpty(0).Max() + 60;
        double stackW = tall ? Math.Clamp(holds, 560, upright - 80) : Math.Clamp(holds, 460, 600), boxW = tall ? (upright - 40 - 28) / 2 : 390, boxH = 140, layerH = tall ? 58 : Math.Clamp((760 - head) / Math.Max(1, layers.Count) - 8, 50, 74);
        double stackH = head + layers.Count * (layerH + 8) + 14, sheetW, sheetH;
        DiagramBox file, stack;
        var places = new List<DiagramBox>();
        if (tall)
        {
            (sheetW, file) = (upright, new DiagramBox(20, 16, fileW, codeH));
            stack = new DiagramBox((sheetW - stackW) / 2, file.Bottom + 34, stackW, stackH);
            double y = stack.Bottom + 74;
            for (int i = 0; i < containers; i++)
            {
                bool alone = containers % 2 == 1 && i == containers - 1;
                places.Add(new DiagramBox(alone ? (sheetW - boxW) / 2 : 20 + i % 2 * (sheetW - 40 - boxW), y + i / 2 * (boxH + 26), boxW, boxH));
            }
            sheetH = (containers > 0 ? places[^1].Bottom : stack.Bottom) + 18 + note;
        }
        else
        {
            double wide = fileW + 60 + stackW + (containers > 0 ? 110 + boxW : 0), high = Math.Max(Math.Max(codeH, stackH), containers * (boxH + 26) - 26);
            sheetW = Math.Max(1240, wide + 40);
            sheetH = Math.Max(high + 36, sheetW * 0.43) + note;
            double x = (sheetW - wide) / 2, mid = (sheetH - note) / 2 + 4;
            file = new DiagramBox(x, mid - codeH / 2, fileW, codeH);
            stack = new DiagramBox(file.Right + 60, mid - stackH / 2, stackW, stackH);
            for (int i = 0; i < containers; i++) places.Add(new DiagramBox(stack.Right + 110, mid - (containers * (boxH + 26) - 26) / 2 + i * (boxH + 26), boxW, boxH));
        }
        var sheet = new FigureSheet(sheetW, sheetH);
        var sounds = new List<(double, string)>();
        var code = sheet.CodeWindow(file.X, file.Y, file.W, file.H, lines, "containerfile", "Build file", text);

        // The image: a frame with its name, its size and the time it took, that fills from the bottom.
        var frame = sheet.Area(stack.X, stack.Y, stack.W, stack.H, "", "none", "soft");
        (frame.Corner, frame.Dashed, frame.Name) = (16, true, "image");
        var name = sheet.Label(stack.X + 20, stack.Y + 32, stack.W - 40, image.Name, 28, "ink", "left", "semibold").On(frame);
        (name.Icon, name.Name) = ("layers", "image name");
        var blocks = new Dictionary<int, (Figure Block, Figure Side, DiagramBox At)>();
        for (int j = 0; j < layers.Count; j++)
        {
            var at0 = new DiagramBox(stack.X + 14, stack.Bottom - 14 - (j + 1) * layerH - j * 8, stack.W - 28, layerH);
            var block = sheet.Area(at0.X, at0.Y, at0.W, at0.H, "", "panel", "line").On(frame);
            (block.Corner, block.Clips, block.Opacity, block.Name) = (8, true, 0, $"layer {j + 1}");
            var says = sheet.Label(at0.X + 16, at0.CY, at0.W - 32 - 158, Holds(image.Layers[layers[j]]), 24, "ink", "left", image.Layers[layers[j]].Adds is { Length: > 0 } ? "semibold" : "code").On(block);
            var side = sheet.Label(at0.Right - 14, at0.CY, 158, "", 22, "ink", "right").On(block);
            (says.Layer, side.Layer, side.Name) = (2, 2, $"side {j + 1}");
            blocks[layers[j]] = (block, side, at0);
        }
        var chips = new Dictionary<int, Figure>();
        for (int j = 0; j < settings.Count; j++)
        {
            string word = ImageBuilds.Word(lines[settings[j]]);
            double each = Math.Min(120, (stack.W - 28) / settings.Count), top = stack.Y + (sized || timed ? 100 : 62) + 14;
            var chip = sheet.Box(stack.X + 14 + each * (j + 0.5), top, each - 8, 36, word, "info-soft", "info", "ink", 20).On(frame);
            (chip.Shape, chip.Font, chip.Pad, chip.Opacity, chip.Name) = ("pill", "code", 6, 0, "setting " + (settings[j] + 1));
            chips[settings[j]] = chip;
        }

        // When everything happens: a build takes longer to watch the longer its layers take, but none is over at once.
        var spans = new List<List<(int Line, double Seconds)>>();
        foreach (var beat in beats)
        {
            var real = beat.Builds.Where(layers.Contains).ToList();
            double sum = real.Sum(i => image.Layers[i].Seconds ?? 0), whole = Math.Clamp(1.1 + real.Count * 0.85, 1.4, 6.5) - real.Count * 0.45;
            spans.Add(beat.Builds.Select(i => (i, layers.Contains(i) ? 0.45 + Math.Max(0, whole) * (sum > 0 ? (image.Layers[i].Seconds ?? 0) / sum : 1.0 / Math.Max(1, real.Count)) : 0.4)).ToList());
        }
        const double cachedEach = 0.24;
        var takes = beats.Select((b, k) => Math.Max(0.6, (b.Changed >= 0 ? 0.7 : 0) + b.Cached.Count * cachedEach + spans[k].Sum(s => s.Seconds) + (b.Builds.Count + b.Cached.Count > 0 ? 0.6 : 0) + (b.Stop >= 0 ? 0.5 : 0) + (b.Start >= 0 ? 1.1 : 0))).ToList();
        var at = input.Steps(steps.Select(s => s.At).ToList(), takes, 1, 0.9, 0.9);
        var clocks = new List<(double From, StoryClock Clock)>();
        var grew = new List<(double At, double Size)>();
        var there = new HashSet<int>();
        var stale = new HashSet<int>();
        var boxes = places.Select((p, i) => new Container(sheet, p, image.Containers[i], layers.Count, frame, tall, i, containers)).ToList();
        var runs = new int[containers];
        string SizeOf(int line) => image.Layers[line].Size is { } mb ? Size(mb, input.Numbers) : "";
        for (int k = 0; k < beats.Count; k++)
        {
            var beat = beats[k];
            double t = at[k];
            double? next = k + 1 < beats.Count ? at[k + 1] : null;
            if (beat.Changed >= 0)
            {
                code.Mark(beat.Changed, beat.Changed, t, next, "warn");
                foreach (int i in layers.Where(i => i >= beat.Changed && there.Contains(i) && stale.Add(i)))
                {
                    var (block, side, _) = blocks[i];
                    // It is empty again: only its edge is left.
                    block.Paint(t + 0.3, fill: "back", edge: "warn", thick: 3);
                    side.Say(t + 0.3, i == beat.Changed ? "has changed" : "out of date");
                }
                sounds.Add((t, "click"));
                t += 0.7;
            }
            if (beat.New) clocks.Add((t, new StoryClock()));
            foreach (int i in beat.Cached)
            {
                code.Mark(i, i, t, t + cachedEach + 0.1, "good");
                if (blocks.TryGetValue(i, out var kept))
                {
                    kept.Side.Say(t, "from the cache");
                    kept.Block.Paint(t, edge: "good", thick: 3);
                    if (next is { } then) { kept.Side.Say(then, SizeOf(i)); kept.Block.Paint(then, edge: "accent", thick: 2); }
                    sounds.Add((t, "tick"));
                }
                t += cachedEach;
            }
            double clock = clocks.Count > 0 ? clocks[^1].Clock.At(1e9) : 0;
            foreach (var (i, seconds) in spans[k])
            {
                code.Mark(i, i, t, t + seconds);
                double real = image.Layers[i].Seconds ?? 0;
                clocks[^1].Clock.Add(t, seconds, clock, clock += real);
                if (blocks.TryGetValue(i, out var made))
                {
                    var (block, side, place) = made;
                    if (there.Add(i)) block.Show(t, "fade", 0.2);
                    else block.Paint(t, fill: "panel", edge: "line", thick: 2);
                    stale.Remove(i);
                    side.Say(t, "");
                    var bar = sheet.Box(place.X - place.W / 2, place.CY, place.W, place.H, "", "accent", "none").On(block);
                    (bar.Corner, bar.Opacity, bar.Layer, bar.Name) = (0, 0.4, 1, "progress " + (layers.IndexOf(i) + 1));
                    bar.Show(t, "none").Move(t, x: place.CX, seconds: seconds, ease: Ease.Line).Hide(t + seconds, 0.3);
                    block.Paint(t + seconds, fill: "accent-soft", edge: "accent");
                    side.Say(t + seconds, SizeOf(i));
                    grew.Add((t + seconds, image.Layers[i].Size ?? 0));
                    sounds.Add((t + seconds, "pop"));
                }
                else if (chips.TryGetValue(i, out var chip) && there.Add(i)) { chip.Show(t, "pop", 0.3); sounds.Add((t, "click")); }
                t += seconds;
            }
            if (beat.Ends)
            {
                frame.Paint(t, edge: "accent", thick: 3).Pulse(t, 1.02);
                sounds.Add((t + 0.1, "ding"));
                // What runs keeps running from the image it was started from.
                for (int i = 0; i < containers; i++) if (runs[i] > 0 && runs[i] < beat.Version) boxes[i].Old(t + 0.3);
            }
            if (beat.Stop >= 0) { boxes[beat.Stop].Stop(t); runs[beat.Stop] = 0; sounds.Add((t, "click")); t += 0.5; }
            if (beat.Start >= 0)
            {
                boxes[beat.Start].Start(t, beat.Clash);
                if (beat.Clash is null) runs[beat.Start] = beat.Version;
                sounds.Add((t, "whoosh"));
                sounds.Add((t + 0.75, beat.Clash is null ? "ding" : "hit"));
            }
        }
        if (sized)
        {
            var size = sheet.Label(stack.X + 20, stack.Y + 74, 220, "", 26, "ink", "left").On(frame);
            size.Name = "size";
            // A layer that is built again takes the place of the one before: the sum counts each once.
            var sums = new List<(double At, double Sum)>();
            var counted = new HashSet<int>();
            double all = 0;
            foreach (var (when, line) in beats.SelectMany((b, k) => spans[k].Where(s => layers.Contains(s.Line)).Select(s => s.Line)).Zip(grew, (line, g) => (g.At, line)))
                if (counted.Add(line)) sums.Add((when, all += image.Layers[line].Size ?? 0));
            size.Words = t =>
            {
                double before = 0, now = 0, share = 1;
                foreach (var (when, sum) in sums) if (t >= when) (before, now, share) = (now, sum, Math.Clamp((t - when) / 0.3, 0, 1));
                return now <= 0 ? "" : Size(share >= 1 ? now : Math.Round(before + (now - before) * share), input.Numbers);
            };
        }
        if (timed)
        {
            var time = sheet.Label(stack.Right - 20, stack.Y + 74, 260, "", 26, "ink", "right").On(frame);
            (time.Icon, time.Name) = ("clock", "build time");
            time.Opacity = 0;
            if (clocks.Count > 0) time.Fade(clocks[0].From, 1, 0.2);
            time.Words = t => input.Numbers.Restyled(Seconds(clocks.LastOrDefault(c => t >= c.From).Clock?.At(t) ?? 0));
        }
        Notes(sheet, v, at);
        return new FigurePlan(sheet) { Steps = at, End = (beats.Count > 0 ? at[^1] + takes[^1] : 1) + 0.4, Sounds = sounds.OrderBy(s => s.Item1).ToList() };
    }

    /// <summary>A container: a box that runs from the image, with the port it is reached by.</summary>
    private sealed class Container
    {
        private readonly FigureSheet _sheet;
        private readonly Figure _box, _dot, _word, _way;
        private readonly Figure? _port;
        private readonly double _dotX, _dotY;
        private bool _shown;
        private Figure? _sign;

        public Container(FigureSheet sheet, DiagramBox at, ServiceContainer container, int layers, Figure image, bool tall, int place, int count)
        {
            _sheet = sheet;
            _box = sheet.Area(at.X, at.Y, at.W, at.H, "", "panel", "line");
            (_box.Corner, _box.Shadow, _box.Opacity, _box.Name) = (14, true, 0, "container " + container.Name);
            // The same layers as the image: it runs from them.
            double each = Math.Min(12, (at.H - 40) / layers);
            for (int j = 0; j < layers; j++) sheet.Area(at.X + 20, at.CY + layers * each / 2 - (j + 1) * each + 2, 46, each - 4, "", "accent", "none").On(_box).Corner = 2;
            bool port = ImageBuilds.Port(container.Port) is not null;
            double left = at.X + 86, top = at.CY - (port ? 38 : 20);
            var title = sheet.Label(left, top, at.W - 100, container.Name, 26, "ink", "left", "semibold").On(_box);
            title.Name = "container name " + container.Name;
            (_dotX, _dotY) = (left + 11, top + 38);
            _dot = sheet.Box(_dotX, _dotY, 23, 23, "", "good", "none").On(_box);
            (_dot.Shape, _dot.Name) = ("circle", "dot " + container.Name);
            _word = sheet.Label(left + 32, _dotY, at.W - 86 - 44, "", 23, "soft", "left", "semibold").On(_box);
            _word.Name = "state " + container.Name;
            if (ImageBuilds.Port(container.Port) is { } p)
            {
                _port = sheet.Label(left, top + 76, at.W - 100, $"port {p.Out} → {p.In}", 22, "ink", "left").On(_box);
                (_port.Icon, _port.Name) = ("plug", "port " + container.Name);
            }
            _way = sheet.Link(image, _box, "curve", "accent", 3);
            (_way.FromSide, _way.ToSide, _way.Layer) = tall ? ("bottom", "top", -1) : ("right", "left", -1);
            if (tall) _way.FromShift = count == 1 ? 0 : place % 2 == 0 ? count % 2 == 1 && place == count - 1 ? 0 : -0.5 : 0.5;
            else _way.FromShift = count == 1 ? 0 : ((place + 0.5) / count - 0.5) * 1.2;
            _way.Name = "way " + container.Name;
        }

        private void State(double at, string word, string ink, string icon)
        {
            _sign?.Hide(at, 0.1);
            _sign = _sheet.Icon(_dotX, _dotY, 15, icon, "on-" + ink).On(_box);
            _sign.Layer = 3;
            _sign.Show(at, "pop", 0.25);
            _dot.Paint(at, fill: ink, seconds: 0.15);
            _word.Say(at, word).Paint(at, ink: ink is "good" or "soft" ? "soft" : "ink", seconds: 0.15);
        }

        public void Start(double at, string? clash)
        {
            if (!_shown) { _way.Show(at, "draw", 0.4); _box.Show(at + 0.3, "pop", 0.4); _shown = true; }
            else { _way.Fade(at, 1); _box.Fade(at + 0.1, 1); }
            State(at + 0.3, "starts", "info", "refresh");
            if (clash is null) State(at + 0.8, "running", "good", "play");
            else State(at + 0.8, clash, "bad", "cross");
            _box.Paint(at + 0.8, edge: clash is null ? "good" : "bad", thick: 3);
            _port?.Fade(at + 0.3, 1);
        }

        public void Stop(double at)
        {
            State(at, "stopped", "soft", "stop");
            _box.Paint(at, edge: "line", thick: 2).Fade(at + 0.1, 0.6);
            _way.Fade(at, 0.25);
            _port?.Fade(at, 0.4);
        }

        public void Old(double at)
        {
            State(at, "runs the old image", "warn", "warning");
            _box.Paint(at, edge: "warn", thick: 3);
        }
    }
}
