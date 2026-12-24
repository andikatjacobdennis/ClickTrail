using ClickTrail.Core.Video;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>Cache scenes: the misses of the usual reference strings, where a block may stand, what it costs on average, rows first against columns first; what is wrong is said; and every view is drawn.</summary>
public sealed class CacheSceneTests
{
    private static string Scene(string part) =>
        $$"""{ "kind": "cache", "title": "There or not there", "narration": "Not everything fits in at the same time. We ask for one after another, and see what is there and what has to be brought in. In the end we count how often something was missing.", "cache": {{part}} }""";

    private static readonly int[] Book = { 7, 0, 1, 2, 0, 3, 0, 4, 2, 3, 0, 3, 2, 1, 2, 0, 1, 7, 0, 1 }, Odd = { 1, 2, 3, 4, 1, 2, 5, 1, 2, 3, 4, 5 };

    [Theory]
    // The string every book uses, with three frames.
    [InlineData("first", 3, 15, 10)]
    [InlineData("least", 3, 12, 10)]
    [InlineData("best", 3, 9, 7)]
    // First in, first out is the odd one: with one frame more it misses more often.
    [InlineData("first", 4, 10, 10)]
    [InlineData("least", 4, 8, 8)]
    [InlineData("best", 4, 8, 6)]
    public void Misses_come_out_as_in_the_books(string rule, int frames, int book, int odd)
    {
        // With three frames the second string misses 9, 10 and 7 times, with four 10, 8 and 6 times.
        if (frames == 3 && rule == "first") odd = 9;
        Assert.Equal((book, odd), (CacheRuns.Run(Book, 1, frames, rule).Count(s => !s.Hit), CacheRuns.Run(Odd, 1, frames, rule).Count(s => !s.Hit)));
    }

    private static string Steps(string rule, int frames, params int[] asks) => string.Join(" ", CacheRuns.Run(asks, 1, frames, rule).Select(s => $"{s.Key}{(s.Hit ? "+" : "-")}{(s.Out >= 0 ? $"({s.Out})" : "")}@{s.Way}"));

    [Fact]
    public void The_right_page_goes()
    {
        // 7 came first; then 0 has been there longest, though it was used just now.
        Assert.Equal("7-@0 0-@1 1-@2 2-(7)@0 0+@1 3-(0)@1", Steps("first", 3, 7, 0, 1, 2, 0, 3));
        // 0 was used just now, 1 has not been used since the third.
        Assert.Equal("7-@0 0-@1 1-@2 2-(7)@0 0+@1 3-(1)@2", Steps("least", 3, 7, 0, 1, 2, 0, 3));
        // 7 is needed last of all, then 1, which is never needed again.
        Assert.Equal("7-@0 0-@1 1-@2 2-(7)@0 0+@1 3-(1)@2 0+@1 2+@0", Steps("best", 3, 7, 0, 1, 2, 0, 3, 0, 2));
        Assert.Equal((4, -1), (CacheRuns.Run(new[] { 7, 0, 1, 2, 0, 3, 0 }, 1, 3, "least")[5].Last is var last ? last + 2 : 0, CacheRuns.Run(new[] { 7, 0, 1, 2 }, 1, 3, "best")[3].Last));
    }

    private static string Lines(int lines, int ways, int block, params int[] addresses) =>
        string.Join(" ", CacheRuns.Run(addresses.Select(a => a / block).ToList(), lines / ways, ways, "least").Select(s => $"{s.Key}{(s.Hit ? "+" : "-")}{s.Set},{s.Way}"));

    [Fact]
    public void A_block_stands_where_it_may_and_neighbours_come_along()
    {
        // 0 to 3 are one block: the first is fetched, the others are there. 16 is block 4, which has the same place as block 0.
        Assert.Equal("0-0,0 0+0,0 0+0,0 1-1,0 4-0,0 0-0,0", Lines(4, 1, 4, 0, 1, 3, 4, 16, 0));
        // Two that want the same place throw each other out; with two places for each they live side by side.
        Assert.Equal("0-0,0 4-0,0 0-0,0 4-0,0", Lines(4, 1, 1, 0, 4, 0, 4));
        Assert.Equal("0-0,0 4-0,1 0+0,0 4+0,1", Lines(4, 2, 1, 0, 4, 0, 4));
        // Half of them are fetched: 1 + 0.5 x 100.
        Assert.Equal(51, CacheRuns.Average(CacheRuns.Run(new[] { 0, 4, 0, 4 }, 2, 2, "least"), 1, 100));
    }

    [Theory]
    [InlineData(8, 8, 4, 4, 16, 64)]        // one in four row by row; column by column every single one
    [InlineData(4, 8, 4, 4, 8, 32)]
    [InlineData(8, 8, 4, 16, 16, 16)]       // the whole grid fits in: then it does not matter
    [InlineData(8, 8, 1, 4, 64, 64)]        // nothing comes along
    public void Rows_first_is_faster_than_columns_first_when_the_grid_does_not_fit(int rows, int columns, int block, int lines, int byRows, int byColumns)
    {
        int Misses(bool down) => CacheRuns.Run(CacheRuns.Walk(rows, columns, down).Select(a => a / block).ToList(), lines, 1, "least").Count(s => !s.Hit);
        Assert.Equal((byRows, byColumns), (Misses(false), Misses(true)));
        Assert.Equal(rows * columns, CacheRuns.Walk(rows, columns, true).Distinct().Count());
        Assert.Equal(new[] { 0, columns }, CacheRuns.Walk(rows, columns, true).Take(2));
    }

    // ------------------------------------------------------------------ what is wrong is said

    [Theory]
    [InlineData("""{ }""", "it needs \"frames\"")]
    [InlineData("""{ "frames": 3, "lines": 4 }""", "use a scene for each")]
    [InlineData("""{ "frames": 9, "asks": [1] }""", "\"frames\" is 1 to 6")]
    [InlineData("""{ "frames": 3 }""", "say what is asked for")]
    [InlineData("""{ "frames": 3, "asks": [1, 2], "rule": "lest" }""", "did you mean \"least\"")]
    [InlineData("""{ "frames": 3, "asks": [1, 2, 3, 4, 5, 6, 7, 8, 9] }""", "9 different pages")]
    [InlineData("""{ "frames": 3, "size": 4096, "asks": ["here"] }""", "\"here\" is not an address")]
    [InlineData("""{ "frames": 3, "asks": ["code", " "] }""", "one of the \"asks\" is empty")]
    [InlineData("""{ "lines": 4, "asks": [99999999999] }""", "\"99999999999\" is not an address")]
    [InlineData("""{ "lines": 6, "ways": 4, "asks": [1] }""", "shared out evenly")]
    [InlineData("""{ "lines": 16, "asks": [1] }""", "16 sets are more than can be seen")]
    [InlineData("""{ "lines": 4, "asks": [1], "grid": {} }""", "give \"asks\" or a \"grid\"")]
    [InlineData("""{ "lines": 4, "asks": [1], "walk": "rows" }""", "give the \"grid\" too")]
    [InlineData("""{ "lines": 4, "grid": { "rows": 20 }, "walk": "sideways" }""", "2 to 8 rows", "\"sideways\" is not a way through the grid")]
    [InlineData("""{ "lines": 4, "asks": [1], "rule": "first" }""", "nothing for a \"rule\" to choose")]
    [InlineData("""{ "frames": 3, "asks": [1, 2], "steps": [ { "run": "out" }, { "run": 5 }, {} ] }""", "\"out\" is not a moment here", "it is all over at 2, before 5", "step 3 says nothing")]
    public void What_cannot_be_is_said_in_plain_words(string part, params string[] says)
    {
        foreach (string one in says) FamilyCheck.Wrong(Scene(part), one);
    }

    [Theory]
    [InlineData("""{ "frames": 3, "asks": [7, 0, 1, 2, 0, 3], "rule": ["fifo", "lru"] }""",
        "Memory holds 3 pages at once, and 6 are asked for. First in, first out: 5 are missing and are brought in; to make room, page 7 and 0 go. Least recently used: 5 are missing and are brought in; to make room, page 7 and 1 go.")]
    [InlineData("""{ "lines": 4, "grid": { "rows": 8, "columns": 8 }, "walk": ["rows", "columns"], "unit": "ns" }""",
        "A cache with 4 lines of 4 values. A grid of 8 rows and 8 columns is read. Row by row: 16 of 64 are not there and have to be fetched; one takes 26 ns on average. Column by column: 64 of 64 are not there and have to be fetched; one takes 101 ns on average.")]
    public void What_is_shown_is_said_for_those_who_cannot_see_it(string part, string says) =>
        Assert.Equal(says, new CacheFamily().Describe(VideoComposition.FromJson($$"""{ "schema": "clicktrail.video.v1", "scenes": [ {{Scene(part)}} ] }""").Scenes[0]));

    // ------------------------------------------------------------------ what is seen

    private static List<string> Reads(FigurePlan plan, double t) => plan.Sheet.Figures.Where(f => f.At(t).Seen).Select(f => f.At(t).Text.To).Where(x => x.Length > 0).ToList();

    [Fact]
    public void The_page_table_says_where_every_page_is()
    {
        var plan = FamilyCheck.Plan(Scene("""{ "frames": 3, "asks": [7, 0, 1, 2, 0, 3], "rule": "least", "steps": [ { "run": 3 }, { "run": "out" }, { "run": "end" } ] }"""));
        string? Says(string name, double t) => FamilyCheck.Says(plan, name, t);
        double three = plan.Steps[1] - 0.05, four = plan.Steps[2] - 0.05;
        Assert.Equal(("in frame 0", "in frame 2", "on the disk", "3"), (Says("page 7", three), Says("page 1", three), Says("page 2", three), Says("missing", three)));
        Assert.Equal(("on the disk", "in frame 0"), (Says("page 7", four), Says("page 2", four)));
        Assert.Contains("Page 2 is missing. Page 7 has not been used for the longest time, so it goes.", Reads(plan, four));
        Assert.Equal(("1", "5", "in frame 2", "on the disk"), (Says("found", plan.End), Says("missing", plan.End), Says("page 3", plan.End), Says("page 1", plan.End)));
        Assert.Contains("5 of 6 were missing.", Reads(plan, plan.End));

        // An address is taken apart: 8200 is page 2, place 8; in frame 0 that is place 8 of memory.
        var parts = FamilyCheck.Plan(Scene("""{ "frames": 2, "size": 4096, "asks": [8200, 8201, 5000], "steps": [ { "run": 2 }, { "run": 3 } ] }"""));
        Assert.Contains("8,201 is page 2, place 9. It is there, in frame 0: place 9 of memory.", Reads(parts, parts.Steps[1] - 0.05));
    }

    [Fact]
    public void What_the_cache_costs_is_added_up()
    {
        var plan = FamilyCheck.Plan(Scene("""{ "lines": 4, "asks": [0, 1, 4, 16, 17], "hit": 1, "miss": 100, "unit": "ns", "steps": [ { "run": 4 }, { "run": "end" } ] }"""));
        double four = plan.Steps[1] - 0.05;
        Assert.Equal(("Address 16", "16 \u00F7 4 = block 4, place 0 in it", "4 \u00F7 4 sets leaves 0: set 0"), (FamilyCheck.Says(plan, "address", four), FamilyCheck.Says(plan, "which block", four), FamilyCheck.Says(plan, "which set", four)));
        Assert.Contains("Block 4 is not there: it takes the place of block 0. Fetching it takes 101 ns.", Reads(plan, four));
        // 101 + 1 + 101 + 101 + 1, over five.
        Assert.Equal(("2", "3", "305 ns", "61 ns"), (FamilyCheck.Says(plan, "found", plan.End), FamilyCheck.Says(plan, "fetched", plan.End), FamilyCheck.Says(plan, "time in all", plan.End), FamilyCheck.Says(plan, "average time", plan.End)));

        var grid = FamilyCheck.Plan(Scene("""{ "lines": 4, "grid": { "rows": 4, "columns": 8 }, "walk": ["rows", "columns"], "unit": "ns" }"""));
        Assert.Equal(("8", "26 ns", "32", "101 ns"), (FamilyCheck.Says(grid, "fetched", grid.End), FamilyCheck.Says(grid, "average time", grid.End), FamilyCheck.Says(grid, "columns fetched", grid.End), FamilyCheck.Says(grid, "columns average time", grid.End)));
    }

    // ------------------------------------------------------------------ drawn

    [Fact]
    public Task Memory_pages_are_drawn_well() => FamilyCheck.AllAsync(new[]
    {
        Scene("""{ "frames": 3, "asks": [7, 0, 1, 2, 0, 3, 0, 4], "rule": "least", "steps": [ { "run": 3, "note": "Memory is empty: every page is missing at first." }, { "run": "out", "note": "Now one has to go." }, { "run": "end" } ] }"""),
        Scene("""{ "frames": 3, "asks": [7, 0, 1, 2, 0, 3, 0, 4, 2, 3, 0, 3, 2, 1, 2, 0, 1, 7, 0, 1], "rule": ["first", "least", "best"] }"""),
        Scene("""{ "frames": 2, "size": 4096, "asks": [100, 4100, 8200, 300, 4099], "rule": "first" }"""),
        Scene("""{ "frames": 6, "asks": ["code", "data", "heap", "stack", "code", "text", "map", "log", "code"] }"""),
        Scene("""{ "frames": 1, "asks": [5, 5] }"""),
    }, uprightToo: true);

    [Fact]
    public Task Caches_are_drawn_well() => FamilyCheck.AllAsync(new[]
    {
        Scene("""{ "lines": 4, "asks": [0, 1, 4, 16, 0, 17], "unit": "ns", "steps": [ { "run": 3, "note": "The neighbours come along." }, { "run": "end" } ] }"""),
        Scene("""{ "lines": 8, "ways": 2, "block": 2, "asks": [0, 8, 1, 16, 9, 24, 3, 0], "rule": ["least", "first"], "hit": 2, "miss": 50 }"""),
        Scene("""{ "lines": 4, "grid": { "rows": 8, "columns": 8 }, "walk": ["rows", "columns"], "unit": "ns" }"""),
        Scene("""{ "lines": 8, "block": 4, "grid": { "rows": 6, "columns": 10 }, "walk": "columns" }"""),
        Scene("""{ "lines": 4, "ways": 4, "block": 1, "asks": [1, 2, 3, 4, 1, 5, 2, 6, 1, 3, 1, 2] }"""),
        Scene("""{ "lines": 1, "block": 1, "asks": [1000000, 1000000] }"""),
        Scene("""{ "lines": 16, "ways": 2, "block": 8, "grid": { "rows": 8, "columns": 10 }, "walk": ["columns", "rows"], "steps": [ { "run": 20 }, { "run": "next" } ] }"""),
    }, uprightToo: true);
}
