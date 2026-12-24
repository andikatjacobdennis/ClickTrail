using System.Text.Json;
using ClickTrail.Core.Video;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>Dashboard scenes: how much a number has changed, where a line passes its limit and when the alert comes, the parts of a whole, and what stands on the screen after each step.</summary>
public sealed class DashboardSceneTests
{
    private static string Scene(string part) => $$"""{ "kind": "dashboard", "title": "Dashboard", "dashboard": {{part}} }""";
    private static Dashboard Of(string part) => VideoComposition.FromJson($$"""{ "schema": "clicktrail.video.v1", "scenes": [ {{Scene(part)}} ] }""").Scenes[0].Dashboard!;

    // ------------------------------------------------------------------ a limit and its alert

    /// <summary>"3.6-5.571; 4 until 6": where the line is beyond its limit, then at which values the alert comes and where it is over.</summary>
    private static string AtLimit(string values, string more)
    {
        int n = values.Split(',').Length;
        var chart = Of($$"""{ "charts": [ { "name": "Time", "labels": [{{string.Join(", ", Enumerable.Range(1, n).Select(i => $"\"{i}\""))}}], "values": [{{values}}], {{more}} } ] }""").Charts[0];
        var story = DashboardStory.AtLimit(chart);
        return string.Join(", ", story.Over.Select(o => FormattableString.Invariant($"{o.From:0.###}-{o.To:0.###}"))) + "; " + string.Join(", ", story.Alerts.Select(a => a.At + (a.Ends is { } e ? $" until {e}" : "")));
    }

    [Theory]
    // From 240 to 340 it passes 300 after 60 of 100, from 420 to 210 after 120 of 210.
    [InlineData("120, 135, 180, 240, 340, 420, 210", "\"limit\": 300", "3.6-5.571; 4 until 6")]
    // The alert waits for two values in a row: 340 and 420.
    [InlineData("120, 135, 180, 240, 340, 420, 210", "\"limit\": 300, \"alert\": { \"text\": \"x\", \"after\": 2 }", "3.6-5.571; 5 until 6")]
    [InlineData("120, 135, 180, 240, 340, 420, 210", "\"limit\": 300, \"alert\": { \"text\": \"x\", \"after\": 3 }", "3.6-5.571; ")]
    // At the limit is not beyond it.
    [InlineData("100, 300, 300, 200", "\"limit\": 300", "; ")]
    // It stays beyond it to the end, and is beyond it from the start.
    [InlineData("100, 500", "\"limit\": 300", "0.5-1; 1")]
    [InlineData("500, 100", "\"limit\": 300", "0-0.5; 0 until 1")]
    // Twice.
    [InlineData("0, 400, 0, 400, 400", "\"limit\": 300", "0.75-1.25, 2.75-4; 1 until 2, 3")]
    [InlineData("0, 400, 0, 400, 400", "\"limit\": 300, \"alert\": { \"text\": \"x\", \"after\": 2 }", "0.75-1.25, 2.75-4; 4")]
    // The least a value should be: from 41 to 24 it passes 25 after 16 of 17.
    [InlineData("62, 55, 41, 24, 17, 9", "\"limit\": 25, \"below\": true, \"alert\": { \"text\": \"x\", \"after\": 2 }", "2.941-5; 4")]
    [InlineData("-4, 6", "\"limit\": 0", "0.4-1; 1")]
    public void The_place_where_a_limit_is_passed_is_worked_out(string values, string more, string says) => Assert.Equal(says, AtLimit(values, more));

    // ------------------------------------------------------------------ numbers

    [Theory]
    [InlineData(1284, 1140, null, 1, "12.6%")]
    [InlineData(1140, 1284, null, -1, "11.2%")]
    [InlineData(482500, 455000, null, 1, "6%")]
    [InlineData(300, 100, null, 1, "200%")]
    [InlineData(1000, 96, null, 1, "942%")]
    [InlineData(5, 5, null, 0, "")]
    // Of a percentage the difference in points: 2.4% is not a third more than 1.8%, it is 0.6 points more.
    [InlineData(2.4, 1.8, "%", 1, "0.6 points")]
    [InlineData(98, 99, " %", -1, "1 point")]
    // From nothing there is no per cent.
    [InlineData(12, 0, null, 1, "12")]
    [InlineData(-50, -100, null, 1, "50%")]
    [InlineData(100001, 100000, null, 1, "less than 0.1%")]
    public void A_change_is_said_in_per_cent_of_what_it_was(double now, double before, string? suffix, int way, string by)
    {
        Assert.Equal((way, by), DashboardStory.Change(now, before, suffix, x => NumberStyle.Plain.Write(x, 0), NumberStyle.Plain));
    }

    [Theory]
    [InlineData("520, 430, 210, 124", "41, 33, 16, 10")]   // 40.50, 33.49, 16.36, 9.66: 98 are given, and two are left for Cash and Card
    [InlineData("1, 1, 1", "34, 33, 33")]
    [InlineData("55, 25, 15, 5", "55, 25, 15, 5")]
    [InlineData("1, 0, 3", "25, 0, 75")]
    [InlineData("1, 1, 1, 1, 1, 1", "17, 17, 17, 17, 16, 16")]
    public void Shares_are_a_hundred_together(string values, string shares)
    {
        var made = DashboardStory.Shares(values.Split(',').Select(x => double.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToList());
        Assert.Equal(shares, string.Join(", ", made));
        Assert.Equal(100, made.Sum());
    }

    [Fact]
    public void Numbers_have_as_many_places_as_they_need()
    {
        Assert.Equal((0, 1, 2, 2), (DashboardStory.Places(new[] { 1.0, 20 }), DashboardStory.Places(new[] { 1, 4.6 }), DashboardStory.Places(new[] { 0.25 }), DashboardStory.Places(new[] { 1 / 3.0 })));
        Assert.Equal(3, DashboardStory.Places(new[] { 0.025, 0.05 }, 4));
    }

    // ------------------------------------------------------------------ the dashboard after each step

    private const string Shop = """
        "tiles": [ { "name": "Orders", "values": [980, 1140, 1284] }, { "name": "Sales", "value": 500, "before": 400 }, { "name": "Now", "of": "Answer time" } ],
        "charts": [ { "name": "Answer time", "labels": ["08:00", "10:00", "12:00", "14:00"], "values": [120, 180, 340, 210], "suffix": " ms", "limit": 300, "alert": { "text": "Answers take too long" } },
          { "type": "bar", "name": "Cities", "labels": ["Pune", "Delhi"], "values": [42, 31] }, { "type": "ring", "name": "Paid by", "labels": ["Card", "Cash"], "values": [60, 40] } ]
        """;

    [Fact]
    public void Every_step_says_what_it_changes_and_nothing_else_changes()
    {
        var story = DashboardStory.Follow(Of($$"""
            { {{Shop}}, "steps": [ { "run": "10:00" }, { "set": { "Orders": 1310, "Sales": 550 } }, { "run": "all" }, { "set": { "Cities": { "Delhi": 50 }, "Paid by": { "Cash": 90, "Card": 10 }, "Orders": 1300 } } ] }
            """));
        Assert.Empty(story.Problems);
        Assert.Equal(new[] { 0, 1, 1, 3, 3 }, story.States.Select(s => s.Reached[0]));
        // Compared with the number before it, or always with the one that is given.
        Assert.Equal(new (double, double?)[] { (1284, 1140), (1284, 1140), (1310, 1284), (1310, 1284), (1300, 1310) }, story.States.Select(s => s.Tiles[0]));
        Assert.Equal(new (double, double?)[] { (500, 400), (500, 400), (550, 400), (550, 400), (550, 400) }, story.States.Select(s => s.Tiles[1]));
        // The one that follows the line shows where it is, compared with where it began.
        Assert.Equal(new (double, double?)[] { (120, 120), (180, 120), (180, 120), (210, 120), (210, 120) }, story.States.Select(s => s.Tiles[2]));
        Assert.Equal(new[] { "42 31", "42 31", "42 31", "42 31", "42 50" }, story.States.Select(s => string.Join(" ", s.Charts[1])));
        Assert.Equal("10 90", string.Join(" ", story.States[^1].Charts[2]));
        // The alert comes in the third step, at 12:00, and is over at 14:00.
        Assert.Equal(new DashboardAlarm(2, 0, 2, 340, 3), Assert.Single(story.Alarms));
    }

    [Fact]
    public void A_line_starts_where_the_steps_need_it()
    {
        int First(string more, string steps) => DashboardStory.Follow(Of($$"""{ "charts": [ { "name": "A", "labels": ["1", "2", "3"], "values": [1, 2, 3]{{more}} } ], "steps": {{steps}} }""")).States[0].Reached[0];
        Assert.Equal((2, 0, 1), (First("", "[ { \"mark\": { \"A\": \"2\" } } ]"), First("", "[ { \"run\": \"all\" } ]"), First(", \"until\": \"2\"", "[ { \"run\": \"3\" } ]")));
    }

    [Fact]
    public void Bars_raise_an_alert_when_a_step_puts_one_over_the_limit()
    {
        var story = DashboardStory.Follow(Of("""
            { "charts": [ { "type": "bar", "name": "Errors", "labels": ["Orders", "Payments", "Mail"], "values": [3, 6, 4], "limit": 10, "alert": { "text": "It fails" } } ],
              "steps": [ { "set": { "Errors": { "Payments": 14, "Mail": 12 } } }, { "set": { "Errors": { "Payments": 5 } } }, { "set": { "Errors": { "Mail": 10 } } } ] }
            """));
        // The worst one is named; it is over when none is over the limit (10 is not over 10).
        Assert.Equal(new DashboardAlarm(0, 0, 1, 14, 2), Assert.Single(story.Alarms));
    }

    [Fact]
    public void Highest_lowest_and_last_are_those_that_are_shown()
    {
        var chart = Of("""{ "charts": [ { "name": "A", "labels": ["a", "b", "c", "d"], "values": [3, 1, 7, 9] } ] }""").Charts[0];
        string At(int reached) => string.Join(" ", new[] { "highest", "lowest", "last", "b", "x" }.Select(l => DashboardStory.PlaceOf(chart, l, chart.Values, reached)));
        Assert.Equal(("3 1 3 1 -1", "0 0 0 1 -1", "2 1 2 1 -1"), (At(3), At(0), At(2)));
        // A label of that name is meant first.
        chart.Labels[0] = "last";
        Assert.Equal(0, DashboardStory.PlaceOf(chart, "last", chart.Values, 3));
    }

    // ------------------------------------------------------------------ what is drawn

    [Fact]
    public void The_picture_says_the_same()
    {
        var plan = FamilyCheck.Plan(Scene($$"""{ {{Shop}}, "steps": [ { "run": "10:00" }, { "run": "12:00" }, { "run": "all" }, { "set": { "Orders": 1310 } } ] }"""));
        double At(int step) => step < plan.Steps.Count ? plan.Steps[step] - 0.05 : plan.End;
        Assert.Equal(new[] { "120 ms", "180 ms", "340 ms", "210 ms" }, new[] { 0, 1, 2, 3 }.Select(k => FamilyCheck.Says(plan, "now Answer time", At(k))));
        Assert.Equal(new[] { "120 ms", "180 ms", "340 ms", "210 ms" }, new[] { 0, 1, 2, 3 }.Select(k => FamilyCheck.Says(plan, "value Now", At(k))));
        Assert.Equal(new[] { "", "50% since 08:00", "183% since 08:00", "75% since 08:00" }, new[] { 0, 1, 2, 3 }.Select(k => FamilyCheck.Says(plan, "change Now", At(k))));
        Assert.Equal(("12.6%", "2%", "25%"), (FamilyCheck.Says(plan, "change Orders", At(0)), FamilyCheck.Says(plan, "change Orders", At(4)), FamilyCheck.Says(plan, "change Sales", At(0))));
        Assert.Equal(("1,284", "1,310"), (FamilyCheck.Says(plan, "value Orders", At(3)), FamilyCheck.Says(plan, "value Orders", At(4))));
        // The sign beside the number is there while the last value is over the limit, the alert from then on.
        Assert.Equal(new[] { false, false, true, false }, new[] { 0, 1, 2, 3 }.Select(k => FamilyCheck.Seen(plan, At(k)).Contains("warning Answer time")));
        Assert.Equal(new[] { false, false, true, true }, new[] { 0, 1, 2, 3 }.Select(k => FamilyCheck.Seen(plan, At(k)).Contains("alert Answer time")));
        Assert.Equal(("12:00: 340 ms, over the limit of 300 ms", "Back to normal, 14:00: 210 ms"), (FamilyCheck.Says(plan, "alert why Answer time", At(2)).Replace("Answer time, ", ""), FamilyCheck.Says(plan, "alert why Answer time", At(3))));
        Assert.Equal(("bad", "good"), (plan.Find("alert Answer time")!.At(At(2)).Edge.To, plan.Find("alert Answer time")!.At(At(3)).Edge.To));
        // The ring on the line stands where it passes 300: three quarters of the way from 10:00 to 12:00.
        var chart = plan.Sheet.Figures.Single(f => f.Name == "passed Answer time 1");
        double X(string label) => plan.Sheet.Figures.Single(f => f.Text == label && f.Align == "center").X;
        Assert.Equal(0.75, (chart.X - X("10:00")) / (X("12:00") - X("10:00")), 2);
        Assert.InRange(plan.Find("limit Answer time")!.Y - chart.Y, -0.6, 0.6);
        // Nothing is shown of what is still to come: the cover begins under the dot, where the line has got to.
        var cover = plan.Find("cover Answer time")!;
        var dot = plan.Find("dot Answer time")!;
        foreach (int k in new[] { 0, 1, 2, 3 }) Assert.InRange(cover.At(At(k)).X - cover.W / 2 - dot.At(At(k)).X, 0, dot.W / 2);
    }

    [Fact]
    public void Bars_and_rings_are_as_long_as_their_numbers()
    {
        var plan = FamilyCheck.Plan(Scene("""
            { "charts": [ { "type": "bar", "name": "Cities", "labels": ["Pune", "Delhi", "Kochi"], "values": [400, 100, 200] }, { "type": "ring", "name": "Paid by", "labels": ["Card", "Phone", "Cash"], "values": [50, 25, 25] } ],
              "steps": [ { "set": { "Cities": { "Delhi": 300 } } }, { "set": { "Paid by": { "Cash": 125 } } }, { "mark": { "Paid by": "Cash" } }, { "mark": { "Cities": "highest" } } ] }
            """));
        double At(int step) => step < plan.Steps.Count ? plan.Steps[step] - 0.05 : plan.End;
        // 8 units of each bar are hidden at its start.
        double Long(string city, int step) => plan.Find($"bar Cities/{city}")!.At(At(step)).W - 8;
        Assert.Equal(Long("Pune", 0) / 4, Long("Delhi", 0), 3);
        Assert.Equal(Long("Pune", 0) * 3 / 4, Long("Delhi", 1), 3);
        var ends = new[] { "Pune", "Delhi", "Kochi" }.Select(c => plan.Find($"bar Cities/{c}")!.At(At(1)) is var n ? n.X - n.W / 2 : 0).ToList();
        Assert.All(ends, x => Assert.Equal(ends[0], x, 3));
        Assert.Equal(("100", "300"), (FamilyCheck.Says(plan, "number Cities/Delhi", At(0)), FamilyCheck.Says(plan, "number Cities/Delhi", At(1))));
        // A quarter of the ring each, from the half on: a gap is taken from every part.
        FigureNow Part(string name, int step) => plan.Find($"part Paid by/{name}")!.At(At(step));
        double gap = 0.5 - Part("Card", 0).Drawn;
        Assert.InRange(gap, 0.001, 0.02);
        Assert.Equal((0.25 - gap, 0.25 - gap), (Math.Round(Part("Phone", 0).Drawn, 6), Math.Round(Part("Cash", 0).Drawn, 6)), Near);
        Assert.Equal((180 + gap * 180, 270 + gap * 180), (Part("Phone", 0).Turn, Part("Cash", 0).Turn), Near);
        // With 125 in cash: 50, 25 and 125 of 200.
        Assert.Equal((0.25 - gap, 0.625 - gap), (Part("Card", 2).Drawn, Part("Cash", 2).Drawn), Near);
        Assert.Equal(135 + gap * 180, Part("Cash", 2).Turn, 3);
        // 25, 12.5 and 62.5: the one that is left over goes to the first of the two that lost a half.
        Assert.Equal(("25%", "13%", "62%"), (FamilyCheck.Says(plan, "share Paid by/Card", At(2)), FamilyCheck.Says(plan, "share Paid by/Phone", At(2)), FamilyCheck.Says(plan, "share Paid by/Cash", At(2))));
        Assert.Equal(("100", "200"), (FamilyCheck.Says(plan, "whole Paid by", At(0)), FamilyCheck.Says(plan, "whole Paid by", At(2))));
        // What is called out stays bright until the next step, and is said in the middle.
        Assert.Equal((1.0, 0.3), (Part("Cash", 3).Opacity, Part("Card", 3).Opacity));
        Assert.Equal(("62%", 1.0), (FamilyCheck.Says(plan, "mark Paid by 3", At(3)), Part("Card", 4).Opacity));
        Assert.Equal((1.0, 0.35), (plan.Find("bar Cities/Pune")!.At(At(4)).Opacity, plan.Find("bar Cities/Delhi")!.At(At(4)).Opacity));
    }

    private static readonly IEqualityComparer<(double, double)> Near = EqualityComparer<(double, double)>.Create((a, b) => Math.Abs(a.Item1 - b.Item1) < 1e-3 && Math.Abs(a.Item2 - b.Item2) < 1e-3, _ => 0);

    [Fact]
    public void The_lines_stand_for_a_moment_when_an_alert_comes()
    {
        string Story(string alert) => Scene($$"""{ "charts": [ { "name": "A", "labels": ["1", "2", "3", "4", "5"], "values": [1, 1, 9, 9, 9], "limit": 5{{alert}} } ], "steps": [ { "run": "all" }, { "note": "Then" } ] }""");
        var (quiet, loud) = (FamilyCheck.Plan(Story("")), FamilyCheck.Plan(Story(", \"alert\": { \"text\": \"Too many\" }")));
        Assert.Equal(1.5, (loud.Steps[1] - loud.Steps[0]) - (quiet.Steps[1] - quiet.Steps[0]), 3);
        double comes = loud.Sounds.Single(s => s.Sound == "ding").At;
        Assert.Equal("9", FamilyCheck.Says(loud, "now A", comes));
        Assert.Equal(loud.Find("dot A")!.At(comes).X, loud.Find("dot A")!.At(comes + 1.2).X, 3);
        Assert.Contains("alert A", FamilyCheck.Seen(loud, comes + 0.6));
    }

    [Fact]
    public void Everything_has_a_place_of_its_own_in_every_arrangement()
    {
        foreach (bool tall in new[] { false, true })
            for (int tiles = 0; tiles <= 6; tiles++)
                for (int charts = 0; charts <= 4; charts++)
                {
                    if (tiles + charts == 0) continue;
                    var v = new Dashboard();
                    for (int i = 0; i < tiles; i++) v.Tiles.Add(new DashboardTile { Name = $"T{i}", Value = 1 });
                    for (int i = 0; i < charts; i++) v.Charts.Add(new DashboardChart { Name = $"C{i}", Type = (DashboardChartKind)(i % 3), Labels = { "a", "b" }, Values = { 1, 2 }, Limit = i < 2 ? 1 : null, Alert = i < 2 ? new DashboardAlert { Text = "x" } : null });
                    var grid = DashboardFamily.Grid.Of(v, tall, false);
                    var all = grid.Tiles.Concat(grid.Charts).Concat(grid.Alerts).ToList();
                    Assert.Equal((tiles, charts, Math.Min(2, charts)), (grid.Tiles.Count, grid.Charts.Count, grid.Alerts.Count));
                    foreach (var p in all) Assert.True(p.Left >= 19.9 && p.Top >= 19.9 && p.Right <= grid.W - 19.9 && p.Bottom <= grid.H - 19.9 && p.W > 200 && p.H > 90, $"{tiles} tiles, {charts} charts, {(tall ? "upright" : "wide")}: {p}");
                    for (int a = 0; a < all.Count; a++)
                        for (int b = a + 1; b < all.Count; b++)
                            Assert.False(all[a].Left < all[b].Right - 0.1 && all[b].Left < all[a].Right - 0.1 && all[a].Top < all[b].Bottom - 0.1 && all[b].Top < all[a].Bottom - 0.1, $"{tiles} tiles, {charts} charts: {all[a]} and {all[b]}");
                }
    }

    // ------------------------------------------------------------------ reading, problems, words

    [Fact]
    public void New_numbers_are_read_and_written_back()
    {
        const string set = """{"Orders":1310,"Cities":{"Pune":320,"Delhi":12.5}}""";
        var c = VideoComposition.FromJson($$"""{ "schema": "clicktrail.video.v1", "scenes": [ {{Scene($$"""{ {{Shop}}, "steps": [ { "set": {{set}} } ] }""")}} ] }""");
        Assert.Empty(c.Unknown);
        Assert.Empty(c.Validate());
        Assert.Contains(set, JsonSerializer.Serialize(JsonDocument.Parse(c.ToJson()).RootElement));
        Assert.ThrowsAny<Exception>(() => Of("""{ "tiles": [ { "name": "A", "value": 1 } ], "steps": [ { "set": { "A": "many" } } ] }"""));
    }

    [Theory]
    [InlineData("""{ }""", "needs \"tiles\"")]
    [InlineData("""{ "tiles": [ { "value": 4 } ] }""", "every tile and every chart needs a \"name\"")]
    [InlineData("""{ "tiles": [ { "name": "A" } ] }""", "needs one of \"value\"")]
    [InlineData("""{ "tiles": [ { "name": "A", "value": 4, "values": [ 3, 4 ] } ] }""", "needs one of \"value\"")]
    [InlineData("""{ "tiles": [ { "name": "A", "values": [ 3 ] } ] }""", "two or more numbers")]
    [InlineData("""{ "tiles": [ { "name": "A", "of": "B" } ] }""", "not a line chart of this dashboard")]
    [InlineData("""{ "tiles": [ { "name": "A", "value": 4 }, { "name": "a", "value": 5 } ] }""", "two things are named")]
    [InlineData("""{ "charts": [ { "name": "A", "labels": [ "a" ], "values": [ 1, 2 ] } ] }""", "1 label for 2 values")]
    [InlineData("""{ "charts": [ { "name": "A" } ] }""", "needs \"labels\" and \"values\"")]
    [InlineData("""{ "charts": [ { "name": "A", "labels": [ "a", "a" ], "values": [ 1, 2 ] } ] }""", "twice")]
    [InlineData("""{ "charts": [ { "type": "ring", "name": "A", "labels": [ "a", "b" ], "values": [ 0, 0 ] } ] }""", "only zeros")]
    [InlineData("""{ "charts": [ { "type": "bar", "name": "A", "labels": [ "a", "b" ], "values": [ -1, 2 ] } ] }""", "below 0")]
    [InlineData("""{ "charts": [ { "type": "ring", "name": "A", "labels": [ "a", "b" ], "values": [ 1, 2 ], "limit": 3 } ] }""", "a ring, which has no \"limit\"")]
    [InlineData("""{ "charts": [ { "name": "A", "labels": [ "a", "b" ], "values": [ 1, 2 ], "alert": { "text": "x" } } ] }""", "needs its \"limit\"")]
    [InlineData("""{ "charts": [ { "name": "A", "labels": [ "a", "b" ], "values": [ 1, 2 ], "limit": 5, "alert": { "text": "x" } } ] }""", "never comes: its highest value is 2, and the limit 5")]
    [InlineData("""{ "charts": [ { "name": "A", "labels": [ "a", "b", "c" ], "values": [ 1, 9, 1 ], "limit": 5, "alert": { "text": "x", "after": 2 } } ] }""", "it waits for 2 values in a row")]
    [InlineData("""{ "charts": [ { "name": "A", "labels": [ "a", "b", "c" ], "values": [ 1, 2, 9 ], "limit": 5, "alert": { "text": "x" } } ], "steps": [ { "run": "b" } ] }""", "would have to go on to \"c\"")]
    [InlineData("""{ "charts": [ { "type": "bar", "name": "A", "labels": [ "a" ], "values": [ 1 ], "limit": 5, "alert": { "text": "x" } } ] }""", "no bar goes over the limit of 5")]
    [InlineData("""{ "charts": [ { "name": "A", "labels": [ "a", "b" ], "values": [ 1, 2 ] } ], "steps": [ { "run": "c" } ] }""", "not a label of a line chart")]
    [InlineData("""{ "charts": [ { "name": "A", "labels": [ "a", "b" ], "values": [ 1, 2 ] } ], "steps": [ { "run": "b" }, { "run": "a" } ] }""", "have reached by then")]
    [InlineData("""{ "tiles": [ { "name": "A", "value": 1 } ], "steps": [ { "run": "all" } ] }""", "there is no line chart to go on")]
    [InlineData("""{ "charts": [ { "name": "A", "labels": [ "a", "b" ], "values": [ 1, 2 ], "until": "a" } ], "steps": [ { "note": "x" } ] }""", "no step lets it go on")]
    [InlineData("""{ "charts": [ { "name": "A", "labels": [ "a", "b" ], "values": [ 1, 2 ] } ], "steps": [ { "set": { "A": { "a": 4 } } } ] }""", "a line: give it all its \"values\"")]
    [InlineData("""{ "tiles": [ { "name": "A", "value": 1 } ], "steps": [ { "set": { "B": 4 } } ] }""", "\"B\", which is not on the dashboard (\"A\")")]
    [InlineData("""{ "tiles": [ { "name": "A", "value": 1 } ], "steps": [ { "set": { "A": { "x": 4 } } } ] }""", "a tile: give it one number")]
    [InlineData("""{ "charts": [ { "type": "bar", "name": "A", "labels": [ "a" ], "values": [ 1 ] } ], "steps": [ { "set": { "A": 4 } } ] }""", "say which values")]
    [InlineData("""{ "charts": [ { "type": "bar", "name": "A", "labels": [ "a" ], "values": [ 1 ] } ], "steps": [ { "set": { "A": { "b": 4 } } } ] }""", "not one of its \"labels\"")]
    [InlineData("""{ "tiles": [ { "name": "A", "value": 1 } ], "steps": [ { "mark": { "A": "last" } } ] }""", "\"focus\": \"A\" calls it out")]
    [InlineData("""{ "charts": [ { "name": "A", "labels": [ "a", "b" ], "values": [ 1, 2 ] } ], "steps": [ { "mark": { "A": "b" } }, { "run": "b" } ] }""", "has not reached by then")]
    [InlineData("""{ "charts": [ { "name": "A", "labels": [ "a", "b" ], "values": [ 1, 2 ] } ], "steps": [ { "mark": { "A": "most" } } ] }""", "nor \"highest\", \"lowest\" or \"last\"")]
    [InlineData("""{ "tiles": [ { "name": "A", "value": 1 } ], "steps": [ { "focus": "B" } ] }""", "is about \"B\"")]
    [InlineData("""{ "tiles": [ { "name": "A", "value": 1 } ], "steps": [ { } ] }""", "says nothing")]
    public void Problems_say_what_to_write(string part, string says) => FamilyCheck.Wrong(Scene(part), says);

    [Fact]
    public void It_is_told_to_those_who_cannot_see_it()
    {
        var s = VideoComposition.FromJson($$"""{ "schema": "clicktrail.video.v1", "scenes": [ {{Scene($$"""{ {{Shop}}, "steps": [ { "run": "all" }, { "set": { "Orders": 1310 } } ] }""")}} ] }""").Scenes[0];
        Assert.Equal("Orders: 1,284, up 12.6%, then 1,310. Sales: 500, up 25%. Answer time from 08:00 to 14:00: between 120 ms and 340 ms. 12:00: 340 ms, over the limit of 300 ms, and an alert comes: Answers take too long. Cities: Pune 42, Delhi 31. Paid by: Card 60%, Cash 40%.",
            SceneFamilies.Of(s.Kind)!.Describe(s));
    }

    [Fact]
    public async Task Every_view_is_drawn_so_that_it_can_be_read()
    {
        var views = new[]
        {
            Scene($$"""{ {{Shop}}, "steps": [ { "run": "10:00", "note": "All is well" }, { "run": "all" }, { "mark": { "Answer time": "highest" } }, { "mark": { "Cities": "Pune", "Paid by": "Card" } }, { "focus": "Orders" }, { "set": { "Orders": 1310, "Paid by": { "Cash": 80 } } } ] }"""),
            Scene("""{ "tiles": [ { "name": "Visitors today", "values": [810, 905, 870, 990, 1240], "since": "yesterday" } ], "charts": [ { "name": "Visitors", "labels": ["Mon", "Tue", "Wed", "Thu", "Fri"], "values": [810, 905, 870, 990, 1240] } ], "steps": [ { "mark": { "Visitors": "last" } } ] }"""),
            Scene("""{ "tiles": [ { "name": "Free now", "of": "Free disk space" }, { "name": "Files written", "values": [12, 14, 13, 18, 24], "suffix": " GB", "good": "neither", "since": "last week" } ], "charts": [ { "name": "Free disk space", "labels": ["Mon", "Tue", "Wed", "Thu", "Fri", "Sat"], "values": [62, 55, 41, 24, 17, 9], "suffix": "%", "limit": 25, "below": true, "limitName": "At least", "alert": { "text": "The disk is almost full", "after": 2 } } ], "steps": [ { "run": "Wed" }, { "run": "all", "note": "Two values in a row are too low" } ] }"""),
            Scene("""{ "charts": [ { "type": "bar", "name": "Errors an hour", "labels": ["Orders", "Payments", "Search", "Sign-in", "Mail"], "values": [3, 6, 2, 1, 4], "limit": 10, "alert": { "text": "Payments fail", "to": "Payments team" } } ], "steps": [ { "set": { "Errors an hour": { "Payments": 14 } }, "note": "The card reader does not answer" }, { "mark": { "Errors an hour": "highest" } }, { "set": { "Errors an hour": { "Payments": 5 } } } ] }"""),
            Scene("""{ "charts": [ { "name": "Visitors", "labels": ["Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun"], "values": [810, 905, 870, 990, 1240, 1310, 1190] }, { "type": "ring", "name": "Came from", "labels": ["Search", "Links", "Mail", "Other"], "values": [55, 25, 15, 5], "suffix": "%" }, { "type": "bar", "name": "Read most", "labels": ["Prices", "Help", "News"], "values": [900, 640, 210] }, { "name": "Sign-ups", "labels": ["Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun"], "values": [12, 9, 14, 11, 22, 25, 18] } ], "steps": [ { "mark": { "Came from": "Search" } }, { "focus": ["Read most"] } ] }"""),
            Scene("""{ "tiles": [ { "name": "Orders", "value": 1284, "before": 1140 }, { "name": "Sales", "value": 482500, "before": 495000, "prefix": "₹" }, { "name": "Returns", "value": 12, "before": 12 }, { "name": "Rating", "value": 4.6, "before": 4.4 }, { "name": "New customers", "values": [31, 28, 44, 40, 52] }, { "name": "Waiting", "value": 7 } ], "steps": [ { "set": { "Waiting": 11, "Returns": 13 } }, { "focus": "Rating" } ] }"""),
            Scene("""{ "charts": [ { "type": "ring", "name": "Paid by", "labels": ["Card", "Phone", "Bank transfer", "Cash", "Voucher", "Points"], "values": [520, 430, 210, 124, 60, 31] } ], "steps": [ { "mark": { "Paid by": "Bank transfer" } }, { "set": { "Paid by": { "Cash": 400 } } } ] }"""),
            Scene("""{ "charts": [ { "name": "Orders", "labels": ["8", "9", "10", "11", "12"], "values": [10, 30, 60, 70, 20], "limit": 50, "alert": { "text": "Many orders" } }, { "name": "Waiting", "labels": ["8", "9", "10", "11", "12"], "values": [1, 2, 6, 9, 3], "limit": 5, "alert": { "text": "People wait", "to": "the shop" } } ], "steps": [ { "run": "10" }, { "run": "all" } ] }"""),
        };
        await FamilyCheck.AllAsync(views, uprightToo: true);
    }
}
