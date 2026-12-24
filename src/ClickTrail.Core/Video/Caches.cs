using System.Globalization;
using System.Text.Json.Serialization;

namespace ClickTrail.Core.Video;

public sealed partial class Scene
{
    /// <summary>A cache scene: memory pages that are brought in when they are missing, or a cache with its hits and misses and what they cost.</summary>
    public Cache? Cache { get; set; }
}

public sealed class Cache
{
    /// <summary>How many pages memory holds at once: a scene about memory pages.</summary>
    public int? Frames { get; set; }
    /// <summary>How many lines the cache has: a scene about a cache.</summary>
    public int? Lines { get; set; }
    /// <summary>In how many lines a block may stand; 1: each block has one place.</summary>
    public int Ways { get; set; } = 1;
    /// <summary>How many values a line holds.</summary>
    public int Block { get; set; } = 4;
    /// <summary>What is asked for, one after another: pages by number or name; with "lines" or "size" addresses.</summary>
    [JsonConverter(typeof(TextListConverter))] public List<string> Asks { get; set; } = new();
    /// <summary>How big a page is, when "asks" are addresses.</summary>
    public int? Size { get; set; }
    /// <summary>A grid of values, read cell by cell through the cache.</summary>
    public CacheGrid? Grid { get; set; }
    /// <summary>How the grid is read: "rows", "columns", or both one after the other.</summary>
    [JsonConverter(typeof(LinesConverter))] public List<string> Walk { get; set; } = new();
    /// <summary>What goes when it is full: "first" (first in, first out), "least" (least recently used), "best" (the best possible); several are shown one after another.</summary>
    [JsonConverter(typeof(LinesConverter))] public List<string> Rule { get; set; } = new();
    /// <summary>How long one takes that is there.</summary>
    public double Hit { get; set; } = 1;
    /// <summary>How much longer one takes that has to be fetched.</summary>
    public double Miss { get; set; } = 100;
    /// <summary>"ns": what the time is counted in.</summary>
    public string? Unit { get; set; }
    public List<LaneStep> Steps { get; set; } = new();
}

public sealed class CacheGrid
{
    public int Rows { get; set; } = 4;
    public int Columns { get; set; } = 8;
}

/// <summary>Cache scenes: what is there, what is missing, what has to go for it, and what that costs.</summary>
public sealed partial class CacheFamily : SceneFamily<Cache>
{
    public override SceneKind Kind => SceneKind.Cache;
    public override string Summary => Text.AppWords.N("a store that holds only so much: memory pages with the page table, brought in when they are missing, or a cache with its lines, its hits and misses and the time they cost");
    public override string Example => """{ "frames": 3, "asks": [7, 0, 1, 2, 0, 3, 0, 4], "rule": "least" }""";
    public override string Guide => """
        cache { … } shows memory pages or a cache. Hits, misses, what goes and what it costs are worked out.
        1. Memory pages: cache { frames: 3, asks [7, 0, 1, 2, 0, 3, 0, 4], rule: "least" }. rule: "first" (first in, first out), "least" (least recently used), "best" (the one needed
        last goes); several rules are shown one after another and compared: rule ["first", "least"]. With size: 4096 the asks are addresses, and each is taken apart into page and place.
        2. A cache: cache { lines: 4, ways: 1, block: 4, asks [0, 1, 4, 16, 0], hit: 1, miss: 100, unit: "ns" }. asks are addresses, counted in values; block is how many values a line
        holds; ways: in how many lines a block may stand. miss is how much longer one takes that is not there. The average time is worked out.
        3. Rows first against columns first: cache { lines: 4, block: 4, grid { rows: 8, columns: 8 }, walk ["rows", "columns"] } reads a grid cell by cell in both ways.
        steps [{ run: 3, note }, { run: "miss" }, { run: "end" }, { run: "next" }]: run goes on until so many are asked for, to the next "hit", "miss" or "out" (one has to go), the end, or the
        next rule or walk.
        """;

    protected override Cache? In(Scene s) => s.Cache;
    protected override IEnumerable<string?> Words(Cache c) => c.Steps.Select(s => s.Note);

    /// <summary>One run: by one rule, or one way through the grid.</summary>
    private sealed record CacheStory(LaneStory Story, string Rule, IReadOnlyList<CacheStep> Steps, IReadOnlyList<int> Addresses);

    private static List<string> RulesOf(Cache c) => c.Rule.Count == 0 ? new() { c.Frames is null ? "least" : "first" } : c.Rule.Select(CacheRuns.RuleOf).ToList();
    private static List<string> WalksOf(Cache c) => c.Walk.Count == 0 ? new() { "rows" } : c.Walk.Select(w => w.Trim().ToLowerInvariant()).ToList();
    private static int Whole(string text) => int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) && n >= 0 ? n : -1;
    private static string N(double value, NumberStyle numbers) => LaneThreads.Number(Math.Round(value, 2), numbers);
    private static string Took(Cache c, double value, NumberStyle numbers) => N(value, numbers) + (c.Unit is { Length: > 0 } unit ? " " + unit : "");

    /// <summary>The pages that are asked for, in order of their numbers (or as they come, when they have names).</summary>
    private static List<string> PagesOf(Cache c)
    {
        var all = c.Asks.Select(a => c.Size is { } size ? (Whole(a) / size).ToString(CultureInfo.InvariantCulture) : a.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return all.All(a => Whole(a) >= 0) ? all.OrderBy(Whole).ToList() : all;
    }

    private static List<CacheStory> Stories(Cache c)
    {
        var made = new List<CacheStory>();
        if (c.Frames is { } frames)
        {
            var pages = PagesOf(c);
            var keys = c.Asks.Select(a => pages.FindIndex(p => NetworkFamily.Same(p, c.Size is { } size ? (Whole(a) / size).ToString(CultureInfo.InvariantCulture) : a))).ToList();
            foreach (var rule in RulesOf(c)) Add(rule, CacheRuns.Rules.First(r => r.Id == rule).Name, rule, CacheRuns.Run(keys, 1, frames, rule), c.Asks.Select(Whole).ToList(), 1.1, 2.3, 24);
            return made;
        }
        int sets = c.Lines!.Value / c.Ways;
        if (c.Grid is { } grid)
        {
            string rule = RulesOf(c)[0];
            foreach (var walk in WalksOf(c))
            {
                var cells = CacheRuns.Walk(grid.Rows, grid.Columns, walk == "columns");
                Add(walk, walk == "columns" ? "Column by column" : "Row by row", rule, CacheRuns.Run(cells.Select(a => a / c.Block).ToList(), sets, c.Ways, rule), cells, 0.34, 0.6, 15);
            }
            return made;
        }
        var addresses = c.Asks.Select(Whole).ToList();
        var rules = RulesOf(c);
        foreach (var rule in rules)
        {
            string places = c.Ways == 1 ? "Each block has one place" : sets == 1 ? "A block may stand in any line" : $"Each block has {c.Ways} places";
            Add(rule, rules.Count > 1 ? CacheRuns.Rules.First(r => r.Id == rule).Name : places, rule, CacheRuns.Run(addresses.Select(a => a / c.Block).ToList(), sets, c.Ways, rule), addresses, 1.5, 2.6, 26);
        }
        return made;

        // Each one asked for takes its time; when there are many of them, all go faster.
        void Add(string id, string title, string rule, IReadOnlyList<CacheStep> steps, IReadOnlyList<int> asked, double hit, double miss, double most)
        {
            double all = steps.Sum(s => s.Hit ? hit : miss), faster = Math.Min(1, most / all);
            var beats = steps.Select(s => new LaneBeat(s.At, s.At + 1, (s.Hit ? hit : miss) * faster)).ToList();
            var stops = steps.SelectMany(s => (s.Out >= 0 ? new[] { "miss", "out" } : new[] { s.Hit ? "hit" : "miss" }).Select(w => (w, s.At + 1.0))).ToList();
            made.Add(new CacheStory(new LaneStory(id, title, beats, stops), rule, steps, asked));
        }
    }

    protected override IEnumerable<string> Problems(Cache c, Scene s)
    {
        var found = Wrong(c).ToList();
        if (found.Count == 0) found.AddRange(LanesFamily.Cut(c.Steps, Stories(c).Select(x => x.Story).ToList()).Problems);
        return found.Select(f => "\"cache\": " + f);
    }

    private static IEnumerable<string> Wrong(Cache c)
    {
        if (c.Frames is null == c.Lines is null)
        {
            yield return c.Frames is null ? "it needs \"frames\" (how many pages memory holds) or \"lines\" (how many lines the cache has)." : "\"frames\" is for memory pages and \"lines\" for a cache: use a scene for each.";
            yield break;
        }
        bool pages = c.Frames is not null;
        if (c.Frames is < 1 or > 6) yield return "\"frames\" is 1 to 6.";
        if (c.Lines is < 1 or > 16) yield return "\"lines\" is 1 to 16.";
        if (c.Lines is { } lines && (c.Ways < 1 || c.Ways > 4 || lines % c.Ways != 0)) yield return $"\"ways\" is 1 to 4, and the {lines} lines have to be shared out evenly.";
        else if (c.Lines is { } many && many / c.Ways > 8) yield return $"{many / c.Ways} sets are more than can be seen: give fewer \"lines\" or more \"ways\" (at most 8 sets).";
        if (c.Block is < 1 or > 16) yield return "\"block\" says how many values a line holds: 1 to 16.";
        if (c.Hit < 0 || c.Miss <= 0) yield return "\"hit\" and \"miss\" are times: \"miss\" has to be more than 0.";
        if (c.Grid is not null && (pages || c.Asks.Count > 0)) { yield return pages ? "\"grid\" goes with \"lines\"." : "give \"asks\" or a \"grid\", not both."; yield break; }
        if (c.Walk.Count > 0 && c.Grid is null) yield return "\"walk\" says how a \"grid\" is read: give the \"grid\" too.";
        if (c.Size is not null && !pages) yield return "\"size\" is the size of a memory page: it goes with \"frames\".";
        if (c.Size is <= 0) { yield return "\"size\" has to be more than 0: 4096."; yield break; }
        if (c.Grid is null && c.Asks.Count == 0) { yield return $"say what is asked for: \"asks\": [{(pages ? "7, 0, 1, 2, 0, 3" : "0, 1, 4, 16, 0")}]."; yield break; }
        if (c.Grid is { } g && (g.Rows is < 2 or > 8 || g.Columns is < 2 or > 10)) yield return "the \"grid\" has 2 to 8 rows and 2 to 10 columns.";
        if (c.Asks.Count > 24) yield return $"{c.Asks.Count} \"asks\" are more than can be followed: show at most 24.";
        if (c.Asks.Any(string.IsNullOrWhiteSpace)) { yield return "one of the \"asks\" is empty: write what is asked for."; yield break; }
        if (!pages || c.Size is not null) foreach (var wrong in c.Asks.Where(a => Whole(a) < 0).Distinct()) yield return $"\"{wrong}\" is not an address: write whole numbers from 0 to {int.MaxValue}.";
        if (pages && c.Asks.All(a => c.Size is null || Whole(a) >= 0) && PagesOf(c).Count is > 8 and var count) yield return $"{count} different pages are more than can be seen: ask for at most 8.";
        foreach (var rule in c.Rule.Where(r => !CacheRuns.Rules.Any(k => k.Id == CacheRuns.RuleOf(r))))
            yield return $"\"{rule}\" is not a rule: write {string.Join(", ", CacheRuns.Rules.Select(k => $"\"{k.Id}\""))}{(UnknownNames.Nearest(rule, CacheRuns.Rules.Select(k => k.Id).ToList()) is { } near ? $" (did you mean \"{near}\"?)" : "")}.";
        foreach (var walk in c.Walk.Where(w => w.Trim().ToLowerInvariant() is not ("rows" or "columns"))) yield return $"\"{walk}\" is not a way through the grid: write \"rows\" or \"columns\".";
        if (c.Rule.Select(CacheRuns.RuleOf).Distinct().Count() < c.Rule.Count || c.Walk.Select(w => w.Trim().ToLowerInvariant()).Distinct().Count() < c.Walk.Count) yield return "the same stands there twice.";
        if (c.Rule.Count > 1 && c.Grid is not null) yield return "with a \"grid\" the ways through it are compared: give one \"rule\".";
        if (c.Rule.Count > 0 && c.Lines is not null && c.Ways == 1) yield return "with \"ways\": 1 each block has one place, so there is nothing for a \"rule\" to choose.";
    }

    protected override string? Describe(Cache c, Scene s)
    {
        var numbers = NumberStyle.Plain;
        var stories = Stories(c);
        if (c.Frames is { } frames)
        {
            var pages = PagesOf(c);
            return $"Memory holds {frames} page{(frames == 1 ? "" : "s")} at once, and {c.Asks.Count} are asked for. " + string.Join(" ", stories.Select(r =>
                $"{r.Story.Title}: {r.Steps.Count(x => !x.Hit)} are missing and are brought in{(r.Steps.Any(x => x.Out >= 0) ? $"; to make room, page {LanesFamily.Listed(r.Steps.Where(x => x.Out >= 0).Select(x => pages[x.Out]).ToList())} go{(r.Steps.Count(x => x.Out >= 0) == 1 ? "es" : "")}" : "")}."));
        }
        return $"A cache with {c.Lines} line{(c.Lines == 1 ? "" : "s")} of {c.Block} value{(c.Block == 1 ? "" : "s")}. " + (c.Grid is { } g ? $"A grid of {g.Rows} rows and {g.Columns} columns is read. " : "")
            + string.Join(" ", stories.Select(r => $"{r.Story.Title}: {r.Steps.Count(x => !x.Hit)} of {r.Steps.Count} are not there and have to be fetched; one takes {Took(c, CacheRuns.Average(r.Steps, c.Hit, c.Miss), numbers)} on average."));
    }

    protected override ScenePlan Plan(Cache c, Scene s, PlanInput input) => c.Frames is not null ? PlanPages(c, input) : PlanLines(c, input);

    // ------------------------------------------------------------------ what both views use

    /// <summary>What is asked for, in a row (two when upright): what comes, the one that is on, and whether each was there.</summary>
    private sealed class Tape
    {
        public List<Figure> Boxes { get; } = new();
        private readonly List<Figure> _signs = new();
        public double High { get; }

        public Tape(FigureSheet sheet, double top, IReadOnlyList<string> asks, bool tall)
        {
            double wide = sheet.Width - 8;
            int across = tall && asks.Count > 12 ? (asks.Count + 1) / 2 : asks.Count;
            double each = Math.Min(asks.Max(a => a.Length) > 4 ? 124 : 84, wide / across), side = Math.Min(62, each - 6), left = (sheet.Width - each * across) / 2;
            High = (asks.Count + across - 1) / across * (side * 0.92 + 42);
            for (int i = 0; i < asks.Count; i++)
            {
                double x = left + (i % across + 0.5) * each, y = top + side * 0.46 + i / across * (side * 0.92 + 42);
                var box = sheet.Box(x, y, each - 8, side * 0.92, asks[i], "panel", "line", "soft", Math.Min(28, LanesFamily.Fit(asks[i], 28, each - 18)));
                (box.Font, box.Name, box.Pad) = ("semibold", $"ask {i + 1}", 3);
                Boxes.Add(box);
                _signs.Add(sheet.Box(x, y + side * 0.46 + 18, 30, 30, "", "none", "none"));
            }
        }

        public void On(int i, double at) => Boxes[i].Paint(at, "accent-soft", "accent", "ink", 5, 0.2);

        public void Done(FigureSheet sheet, int i, double at, bool hit, double gone)
        {
            Boxes[i].Paint(at, hit ? "good-soft" : "bad-soft", hit ? "good" : "bad", "ink", 2, 0.25);
            var sign = sheet.Icon(_signs[i].X, _signs[i].Y, 24, hit ? "tick" : "cross", hit ? "good" : "bad").Show(at, "pop", 0.25);
            sign.Name = $"{(hit ? "hit" : "miss")} {i + 1}";
            if (double.IsFinite(gone)) sign.Hide(gone, 0.25);
        }

        /// <summary>As it was before the first one, for the next run.</summary>
        public void Again(double at) { foreach (var b in Boxes) b.Paint(at, "panel", "line", "soft", 2); }
    }

    /// <summary>One number with its name under it, that counts while things go on.</summary>
    private static Figure Counter(FigureSheet sheet, double x, double y, double w, string name, string first, string colour = "ink")
    {
        var value = sheet.Label(x, y, w, first, 40, colour, "center", "bold");
        value.Name = name;
        sheet.Label(x, y + 38, w, name, LanesFamily.Fit(name, 24, w - 4), "soft", "center");
        return value;
    }
}
