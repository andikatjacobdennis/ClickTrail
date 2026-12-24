using System.Globalization;

namespace ClickTrail.Core.Video;

public sealed partial class CacheFamily
{
    private ScenePlan PlanPages(Cache c, PlanInput input)
    {
        var sheet = LanesFamily.Sheet(input);
        bool tall = input.Tall;
        var numbers = input.Numbers;
        double W = sheet.Width, H = sheet.Height, bottom = H - (c.Steps.Any(s => s.Note is { Length: > 0 }) ? 98 : 16);
        var stories = Stories(c);
        var times = LanesFamily.TimesOf(c.Steps, stories.Select(s => s.Story).ToList(), input);
        var pages = PagesOf(c);
        int frames = c.Frames!.Value;
        var sounds = new List<(double, string)>();
        double end = times.End;

        // ---------------------------------------------------------------- what is asked for, the table, memory, the disk
        var title = sheet.Label(4, 20, W * 0.6, stories[0].Story.Title, 30, "ink", "left", "bold");
        title.Name = "title";
        var tape = new Tape(sheet, 50, c.Asks.Select(a => c.Size is null ? a.Trim() : N(Whole(a), numbers)).ToList(), tall);
        double verdictHigh = tall ? 80 : 58, areaTop = 50 + tape.High + 12, countHigh = 96, areaHigh = bottom - areaTop - verdictHigh - (tall ? countHigh : 0);
        double rowHigh = Math.Min(tall ? 62 : 54, (areaHigh - 34) / (pages.Count + 1)), tableWide = tall ? 326 : 440;
        double tableLeft = 4, frameWide = tall ? 200 : 400, frameLeft = tall ? 424 : 620, frameHigh = Math.Min(tall ? 116 : 100, (areaHigh - 34) / frames), diskWide = tall ? 226 : 400, diskLeft = W - diskWide - 4;
        sheet.Label(tableLeft, areaTop + 14, tableWide, "Page table", 24, "soft", "left", "semibold");
        var table = sheet.Table(tableLeft, areaTop + 34, tableWide, new[] { "Page", "Where it is" }, pages.Select(p => (IReadOnlyList<string>)new[] { p, "on the disk" }).ToList(), rowHigh, Math.Min(26, rowHigh * 0.52), new[] { 0.8, 1.3 });
        for (int p = 0; p < pages.Count; p++) { (table.Cells[p][0].Font, table.Cells[p][1].Name, table.Cells[p][1].Ink) = ("semibold", $"page {pages[p]}", "soft"); }
        sheet.Label(frameLeft + frameWide / 2, areaTop + 14, frameWide, "Memory", 24, "soft", "center", "semibold");
        double FrameY(int k) => areaTop + 34 + frameHigh * (k + 0.5);
        var places = new List<Figure>();
        for (int k = 0; k < frames; k++)
        {
            var place = sheet.Box(frameLeft + frameWide / 2, FrameY(k), frameWide, frameHigh - 8, "", "head", "line");
            (place.Dashed, place.Flat, place.Layer, place.Name) = (true, true, -1, $"frame {k}");
            string name = frames > 1 ? $"frame {k}" : "frame";
            sheet.Label(frameLeft - 8, FrameY(k), 110, name, 23, "soft", "right");
            places.Add(place);
        }
        sheet.Label(diskLeft + diskWide / 2, areaTop + 14, diskWide, "Disk", 24, "soft", "center", "semibold");
        int perRow = pages.Count > 4 ? 2 : 1, diskRows = (pages.Count + perRow - 1) / perRow;
        double cellHigh = Math.Min(76, (areaHigh - 34 - 24) / diskRows), diskHigh = cellHigh * diskRows + 24;
        var disk = sheet.Area(diskLeft, areaTop + 34, diskWide, diskHigh, "", "panel", "line");
        (disk.Corner, disk.Layer) = (18, -2);
        (double X, double Y) Home(int p) => (diskLeft + 12 + (diskWide - 24) / perRow * (p % perRow + 0.5), areaTop + 46 + cellHigh * (p / perRow + 0.5));
        for (int p = 0; p < pages.Count; p++)
        {
            var (x, y) = Home(p);
            var home = sheet.Box(x, y, (diskWide - 24) / perRow - 10, cellHigh - 10, pages[p], "head", "none", "soft", Math.Min(26, cellHigh * 0.44));
            (home.Font, home.Name) = ("semibold", $"disk {pages[p]}");
        }
        double verdictY = tall ? bottom - countHigh - verdictHigh / 2 : bottom - verdictHigh / 2;
        var verdict = new LanesFamily.Verdict(sheet, 4, verdictY, tall ? W - 16 : W - 420, 2);
        double countX = tall ? W / 2 - 150 : W - 290, countY = tall ? bottom - 66 : bottom - 58;
        var hits = Counter(sheet, countX, countY, 170, "found", "0", "good");
        var misses = Counter(sheet, countX + (tall ? 300 : 180), countY, 170, "missing", "0", "bad");
        double listX = tall ? 330 : W * 0.62;

        // ---------------------------------------------------------------- every run
        for (int r = 0; r < stories.Count; r++)
        {
            var (story, rule, steps, asked) = stories[r];
            var clock = times.Clocks[r];
            if (double.IsInfinity(clock.Shown)) break;
            if (r > 0)
            {
                title.Say(clock.Shown, story.Title);
                tape.Again(clock.Shown);
                verdict.Clear(times.Clocks[r - 1].Gone);
                hits.Say(clock.Shown, "0");
                misses.Say(clock.Shown, "0");
                for (int p = 0; p < pages.Count; p++) table.Cells[p][1].Say(clock.Shown, "on the disk").Paint(clock.Shown, ink: "soft");
            }
            var inside = new Dictionary<int, Figure>();
            int found = 0, missing = 0;
            string why = CacheRuns.Rules.First(x => x.Id == rule).Why;
            foreach (var s in steps)
            {
                if (clock.Reached <= s.At + 1e-9) break;
                double at = clock.From(s.At) + 0.02, done = clock.T(s.At + 1);
                double takes = Math.Min(double.IsFinite(done) ? done - at : 1.5, 2.6), quick = Math.Min(1, takes / 2.0);
                tape.On(s.At, at);
                var row = table.Rows[s.Key];
                row.Paint(at, fill: s.Hit ? "good-soft" : "bad-soft", seconds: 0.2).Paint(at + takes * 0.86, fill: "none", seconds: 0.2);
                string name = pages[s.Key], address = c.Size is { } size && takes > 0.9 ? $"{N(asked[s.At], numbers)} is page {name}, place {N(asked[s.At] % size, numbers)}. " : "";
                if (s.Hit)
                {
                    inside[s.Key].Paint(at + 0.2 * quick, fill: "good-soft", edge: "good", seconds: 0.2).Pulse(at + 0.2 * quick).Paint(at + takes * 0.86, fill: "accent-soft", edge: "accent", seconds: 0.2);
                    if (takes > 0.9) verdict.Say(at + 0.1, $"{(address.Length > 0 ? address + "It" : $"Page {name}")} is there, in frame {s.Way}{(c.Size is { } big ? $": place {N(s.Way * (double)big + asked[s.At] % big, numbers)} of memory" : "")}.", "good");
                    else verdict.Clear(at + 0.1);
                    found++;
                    hits.Say(at + 0.2 * quick, found.ToString(CultureInfo.InvariantCulture)).Pulse(at + 0.2 * quick);
                    tape.Done(sheet, s.At, at + 0.35 * quick, true, clock.Gone);
                    sounds.Add((at + 0.2 * quick, "tick"));
                    continue;
                }
                missing++;
                misses.Say(at + 0.2 * quick, missing.ToString(CultureInfo.InvariantCulture)).Pulse(at + 0.2 * quick);
                tape.Done(sheet, s.At, at + 0.35 * quick, false, clock.Gone);
                double leaves = at + 0.45 * quick, comes = at + (s.Out >= 0 ? 0.85 : 0.45) * quick;
                if (s.Out >= 0)
                {
                    inside[s.Out].Paint(leaves, fill: "bad-soft", edge: "bad", seconds: 0.15).Hide(leaves + 0.35 * quick, 0.25);
                    table.Cells[s.Out][1].Say(leaves + 0.3 * quick, "on the disk").Paint(leaves + 0.3 * quick, ink: "soft");
                }
                if (takes > 0.9)
                    verdict.Say(at + 0.1, $"{(address.Length > 0 ? address + "It" : $"Page {name}")} is missing{(s.Out < 0 ? " and is brought in." : $". Page {pages[s.Out]} {(rule == "best" && s.Last < 0 ? "is never needed again" : why)}, so it goes.")}", "warn");
                var (hx, hy) = Home(s.Key);
                var page = sheet.Box(hx, hy, Math.Min((diskWide - 24) / perRow - 10, frameWide - 14), Math.Min(cellHigh - 10, frameHigh - 20), pages[s.Key], "accent-soft", "accent", "ink", 30).Show(comes, "none");
                (page.Font, page.Name, page.Layer) = ("bold", $"in memory {pages[s.Key]}", 3);
                page.Move(comes, frameLeft + frameWide / 2, FrameY(s.Way), 0.55 * quick).Resize(comes, frameWide - 14, frameHigh - 20, 0.55 * quick);
                if (double.IsFinite(clock.Gone)) page.Hide(clock.Gone, 0.3);
                inside[s.Key] = page;
                table.Cells[s.Key][1].Say(comes + 0.4 * quick, $"in frame {s.Way}").Paint(comes + 0.4 * quick, ink: "ink");
                sounds.Add((comes, "whoosh"));
            }
            if (double.IsInfinity(clock.Done)) continue;
            double t = clock.Done + 0.25;
            verdict.Say(t, $"{missing} of {steps.Count} were missing.", missing == steps.Count ? "warn" : "good");
            sounds.Add((t, "ding"));
            if (stories.Count > 1)
            {
                // What each rule comes to stays at the top, to be compared.
                double y = 20, wide = (W - listX) / stories.Count;
                var sum = sheet.Label(W - 4 - (stories.Count - 1 - r) * wide, y, wide - 6, $"{Short(rule)}: {missing}", 26, "ink", "right", "bold").Show(t + 0.1, "pop", 0.35);
                (sum.Name, sum.TextSize) = ($"sum {story.Id}", LanesFamily.Fit(sum.Text, 26, wide - 8));
            }
            end = Math.Max(end, t + 0.8);
        }
        LanesFamily.Notes(sheet, c.Steps, times.At);
        return new FigurePlan(sheet) { Steps = times.At, End = Math.Max(end, 1) + 0.3, Sounds = sounds.OrderBy(s => s.Item1).ToList() };

        static string Short(string rule) => rule switch { "first" => "first in", "least" => "least used", _ => "best" };
    }
}
