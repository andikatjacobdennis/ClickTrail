using System.Globalization;

namespace ClickTrail.Core.Video;

public sealed partial class CacheFamily
{
    /// <summary>The addresses a block holds: "16–19", or "7" when it holds one.</summary>
    private static string Holds(int block, int size, int last = int.MaxValue) => size == 1 ? block.ToString(CultureInfo.InvariantCulture) : FormattableString.Invariant($"{block * size}\u2013{Math.Min(last, block * size + size - 1)}");

    private ScenePlan PlanLines(Cache c, PlanInput input)
    {
        var sheet = LanesFamily.Sheet(input);
        bool tall = input.Tall;
        var numbers = input.Numbers;
        double W = sheet.Width, H = sheet.Height, bottom = H - (c.Steps.Any(s => s.Note is { Length: > 0 }) ? 98 : 16);
        var stories = Stories(c);
        var times = LanesFamily.TimesOf(c.Steps, stories.Select(s => s.Story).ToList(), input);
        int sets = c.Lines!.Value / c.Ways, ways = c.Ways, block = c.Block;
        var grid = c.Grid;
        var sounds = new List<(double, string)>();
        double end = times.End;

        // ---------------------------------------------------------------- what is asked for: a row of addresses, or the grid
        var title = sheet.Label(4, 20, tall ? W - 8 : W * 0.55, stories[0].Story.Title, 30, "ink", "left", "bold");
        title.Name = "title";
        double top = 52, sumsHigh = stories.Count > 1 ? 136 : 100, verdictHigh = grid is null ? tall ? 84 : 58 : 0;
        Tape? tape = grid is null ? new Tape(sheet, top, c.Asks.Select(a => N(Whole(a), numbers)).ToList(), tall) : null;
        var cells = new List<Figure>();
        double areaTop = tape is null ? top : top + tape.High + 10, areaBottom = bottom - sumsHigh - verdictHigh, areaHigh = areaBottom - areaTop;
        double gridHigh = 0, gridWide = 0, cellW = 0, cellH = 0;
        if (grid is not null)
        {
            gridWide = tall ? W - 8 : 820;
            gridHigh = tall ? areaHigh * 0.56 : areaHigh - 34;
            (cellW, cellH) = (Math.Min(100, gridWide / grid.Columns), Math.Min(tall ? 64 : 72, (gridHigh - (tall ? 34 : 0)) / grid.Rows));
            double left = tall ? (W - cellW * grid.Columns) / 2 : 4;
            sheet.Label(left, areaTop + 14, 700, $"The grid in memory: {grid.Rows} rows of {grid.Columns} values", LanesFamily.Fit($"The grid in memory: {grid.Rows} rows of {grid.Columns} values", 24, tall ? W - left - 10 : 690), "soft", "left", "semibold");
            for (int i = 0; i < grid.Rows * grid.Columns; i++)
            {
                var cell = sheet.Box(left + cellW * (i % grid.Columns + 0.5), areaTop + 36 + cellH * (i / grid.Columns + 0.5), cellW - 5, cellH - 5, i.ToString(CultureInfo.InvariantCulture), "panel", "line", "soft", Math.Min(26, cellH * 0.42));
                (cell.Name, cell.Corner, cell.Flat, cell.Pad) = ($"cell {i}", 6, true, 3);
                cells.Add(cell);
            }
        }

        // ---------------------------------------------------------------- the cache: a row for each set, a line for each way
        double cacheLeft = tall ? 4 : grid is null ? 620 : 900, cacheTop = tall && grid is not null ? areaTop + 36 + cellH * grid.Rows + 14 : tall ? areaTop + 150 : areaTop, cacheWide = W - cacheLeft - 4;
        double wordsHigh = grid is null ? 0 : tall ? 84 : 120, cacheRoom = areaBottom - cacheTop - wordsHigh;
        // Under a grid on an upright picture there is more room beside each other than below each other.
        int blocks = tall && grid is not null && sets > 4 ? 2 : 1, tallest = (sets + blocks - 1) / blocks;
        double blockWide = cacheWide / blocks, setNames = sets > 1 ? 86 : 4, lineWide = Math.Min(ways == 1 ? 560 : 420, (blockWide - setNames) / ways), lineHigh = Math.Min(tall ? 92 : 82, (cacheRoom - 38) / tallest);
        string about = $"The cache: {c.Lines} line{(c.Lines == 1 ? "" : "s")} of {block}";
        sheet.Label(cacheLeft + setNames, areaTop == cacheTop ? areaTop + 14 : cacheTop + 14, cacheWide - setNames, about, LanesFamily.Fit(about, 24, cacheWide - setNames - 6), "soft", "left", "semibold");
        double LineX(int set, int way) => cacheLeft + set / tallest * blockWide + setNames + lineWide * (way + 0.5);
        double LineY(int set) => cacheTop + 36 + lineHigh * (set % tallest + 0.5);
        for (int s = 0; s < sets; s++)
        {
            if (sets > 1) sheet.Label(LineX(s, 0) - lineWide / 2 - 10, LineY(s), setNames - 8, $"set {s}", LanesFamily.Fit($"set {s}", Math.Min(23, lineHigh * 0.6), setNames - 10), "soft", "right").Name = $"set {s}";
            for (int w = 0; w < ways; w++)
            {
                var place = sheet.Box(LineX(s, w), LineY(s), lineWide - 8, lineHigh - 7, "", "head", "line");
                (place.Dashed, place.Flat, place.Layer, place.Name) = (true, true, -1, $"line {s},{w}");
            }
        }

        // ---------------------------------------------------------------- how the place is found, and what it all comes to
        Figure? asks = null, first = null, second = null;
        if (grid is null)
        {
            double x = tall ? 4 : 4, y = tall ? areaTop : areaTop + 40, wide = tall ? W - 8 : 560;
            asks = sheet.Label(x, y + 22, wide, "", 32, "ink", "left", "bold");
            first = sheet.Label(x, y + 66, wide, "", 26, "ink", "left");
            second = sheet.Label(x, y + 106, wide, "", 26, "ink", "left");
            (asks.Name, first.Name, second.Name) = ("address", "which block", "which set");
        }
        var verdict = grid is null ? new LanesFamily.Verdict(sheet, 4, bottom - sumsHigh - verdictHigh / 2, W - 16, tall ? 2 : 1) : null;
        // What makes the difference between the two ways: how far on in memory the next one is.
        Figure? next = null;
        if (grid is not null)
        {
            next = sheet.Label(cacheLeft + setNames, cacheTop + 36 + lineHigh * tallest + wordsHigh / 2, cacheWide - setNames, "", 27, "ink", "left", "semibold", 2);
            next.Name = "next";
        }
        double sumsY = bottom - 66;
        bool compared = stories.Count > 1;
        double part = compared ? (W - 16) / stories.Count : W - 16;
        for (int r = 0; r < stories.Count; r++)
        {
            var (story, rule, steps, asked) = stories[r];
            var clock = times.Clocks[r];
            if (double.IsInfinity(clock.Shown)) break;
            string tag = r == 0 ? "" : story.Id + " ";
            if (r > 0)
            {
                title.Say(clock.Shown, story.Title);
                tape?.Again(clock.Shown);
                verdict?.Clear(times.Clocks[r - 1].Gone);
                foreach (var cell in cells) cell.Paint(clock.Shown, "panel", "line", "soft", 1.5).Say(clock.Shown, cell.Text);
                foreach (var f in new[] { asks, first, second }) f?.Say(clock.Shown, "");
            }

            // The sums of this run, which stay when the next one comes.
            double sumLeft = 8 + r * part, step = Math.Min(230, part / (compared ? 3 : 4)), name = sumsY;
            var shown = new List<Figure>();
            Figure Sum(int k, string what, string start, string colour) { int before = sheet.Figures.Count; var f = Counter(sheet, sumLeft + step * (k + 0.5) + (compared ? 0 : (W - 16 - step * 4) / 2), name, step - 10, what, start, colour); f.Name = tag + what; shown.AddRange(sheet.Figures.Skip(before)); return f; }
            var hits = Sum(0, "found", "0", "good");
            var misses = Sum(1, "fetched", "0", "bad");
            var average = Sum(2, compared ? "average time" : "time in all", compared ? "" : Took(c, 0, numbers), "ink");
            var mean = compared ? null : Sum(3, "average time", "", "ink");
            if (compared) { var which = sheet.Label(sumLeft + step * 1.5, name - 44, part - 20, story.Title, 23, "soft", "center", "semibold"); which.Name = tag + "which"; shown.Add(which); }
            if (clock.Shown > 0) foreach (var f in shown) f.Show(clock.Shown);
            if (grid is not null) next!.Say(clock.Shown + 0.1, story.Id == "columns" ? $"The next one down is {grid.Columns} further on in memory." : "The next one in the row is right beside it in memory.");

            var inside = new Dictionary<int, Figure>();
            int found = 0, missing = 0;
            double spent = 0;
            foreach (var s in steps)
            {
                if (clock.Reached <= s.At + 1e-9) break;
                double at = clock.From(s.At) + 0.02, done = clock.T(s.At + 1);
                double takes = Math.Min(double.IsFinite(done) ? done - at : 1.5, 3), quick = Math.Min(1, takes / 2.2);
                int address = asked[s.At];
                double looks = grid is null ? at + 0.75 * quick : at + 0.05;
                spent += c.Hit + (s.Hit ? 0 : c.Miss);
                string so = Took(c, spent, numbers);
                if (s.Hit) hits.Say(looks, (++found).ToString(CultureInfo.InvariantCulture), 0.12); else misses.Say(looks, (++missing).ToString(CultureInfo.InvariantCulture), 0.12);
                if (!compared) average.Say(looks, so, 0.12);
                if (grid is null)
                {
                    tape!.On(s.At, at);
                    asks!.Say(at, $"Address {N(address, numbers)}");
                    first!.Say(at + 0.2 * quick, block == 1 ? $"is block {s.Key}" : $"{N(address, numbers)} \u00F7 {block} = block {s.Key}, place {address % block} in it");
                    second!.Say(at + 0.4 * quick, sets == 1 ? "may stand in any line" : $"{s.Key} \u00F7 {sets} sets leaves {s.Set}: set {s.Set}");
                    tape.Done(sheet, s.At, looks + 0.1, s.Hit, clock.Gone);
                    for (int w = 0; w < ways; w++) { var place = sheet.Figures.First(f => f.Name == $"line {s.Set},{w}"); place.Paint(at + 0.4 * quick, edge: "accent", thick: 4, seconds: 0.2).Paint(at + takes * 0.9, edge: "line", thick: 2, seconds: 0.2); }
                }
                else
                {
                    // A cross on what had to be fetched; what came along with it is tinted, and found later.
                    if (!s.Hit)
                    {
                        for (int a = s.Key * block; a < Math.Min(cells.Count, s.Key * block + block); a++) if (a != address && !steps.Take(s.At).Any(x => asked[x.At] == a)) cells[a].Paint(looks + 0.05, fill: "accent-soft", seconds: 0.15);
                        cells[address].Say(looks, $"\u2717 {address}", 0.1);
                    }
                    cells[address].Paint(at, s.Hit ? "good-soft" : "bad-soft", s.Hit ? "good" : "bad", "ink", 3, 0.15);
                }
                if (s.Hit)
                {
                    inside[s.Key].Paint(looks, fill: "good-soft", edge: "good", seconds: 0.12).Paint(at + takes * 0.9, fill: "accent-soft", edge: "accent", seconds: 0.15);
                    if (grid is null) { inside[s.Key].Pulse(looks); verdict!.Say(looks, $"Block {s.Key} is there: it takes {Took(c, c.Hit, numbers)}.", "good"); sounds.Add((looks, "tick")); }
                    continue;
                }
                if (s.Out >= 0)
                {
                    // Its cells are not in the cache any more.
                    inside[s.Out].Hide(looks + 0.05, 0.2 * Math.Max(0.4, quick));
                    if (grid is not null) for (int a = s.Out * block; a < Math.Min(cells.Count, s.Out * block + block); a++) if (!steps.Take(s.At + 1).Any(x => asked[x.At] == a)) cells[a].Paint(looks + 0.05, fill: "panel", seconds: 0.15);
                }
                if (grid is null)
                    verdict!.Say(looks, $"Block {s.Key} is not there{(s.Out >= 0 ? $": it takes the place of block {s.Out}" : "")}. Fetching it takes {Took(c, c.Hit + c.Miss, numbers)}.", "warn");
                string holds = Holds(s.Key, block, grid is null ? int.MaxValue : cells.Count - 1);
                if (grid is null && block > 1) holds = $"block {s.Key}: {holds}";
                var line = sheet.Box(LineX(s.Set, s.Way), LineY(s.Set), lineWide - 14, lineHigh - 13, holds, "accent-soft", "accent", "ink", LanesFamily.Fit(holds, Math.Min(28, lineHigh * 0.42), lineWide - 30)).Show(looks + (s.Out >= 0 ? 0.2 : 0.1) * quick, grid is null ? "right" : "fade", 0.35 * Math.Max(0.35, quick));
                (line.Font, line.Name, line.Layer, line.Pad) = ("semibold", $"{tag}block {s.Key}", 2, 3);
                if (double.IsFinite(clock.Gone)) line.Hide(clock.Gone, 0.3);
                inside[s.Key] = line;
                sounds.Add((looks, grid is null ? "whoosh" : "tick"));
            }
            if (double.IsInfinity(clock.Done)) continue;
            double t = clock.Done + 0.25, each = CacheRuns.Average(steps, c.Hit, c.Miss);
            (mean ?? average).Say(t, Took(c, each, numbers)).Pulse(t, 1.14);
            string sum = $"{N(c.Hit, numbers)} + {missing} of {steps.Count} \u00D7 {N(c.Miss, numbers)} = {Took(c, each, numbers)} on average.";
            verdict?.Say(t, sum, "good");
            next?.Say(t, $"{missing} of {steps.Count} had to be fetched: {sum}");
            sounds.Add((t, "ding"));
            end = Math.Max(end, t + 0.8);
        }
        LanesFamily.Notes(sheet, c.Steps, times.At);
        return new FigurePlan(sheet) { Steps = times.At, End = Math.Max(end, 1) + 0.3, Sounds = sounds.OrderBy(s => s.Item1).ToList() };
    }
}
