using ClickTrail.Core.Video;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>Services scenes: how a system does after each step and what it costs, where a request spends its time, what is built again after a change, and how many copies a load needs.</summary>
public sealed class ServicesSceneTests
{
    private static string Scene(string part) => $$"""{ "kind": "services", "title": "Services", "services": {{part}} }""";
    private static Services Of(string part) => VideoComposition.FromJson($$"""{ "schema": "clicktrail.video.v1", "scenes": [ {{Scene(part)}} ] }""").Scenes[0].Services!;

    // ------------------------------------------------------------------ one request

    /// <summary>"Web 0-165, Orders 20-155 …; 165": every call with its start and its end, and what the request takes.</summary>
    private static string Spans(string request, params string[] down)
    {
        var run = ServiceRequests.Run(Of($$"""{ "request": {{request}} }""").Request!, down.Contains);
        return string.Join(", ", run.Spans.Select(s => s.Made ? FormattableString.Invariant($"{s.Call.To} {s.Start:0.##}-{s.End:0.##}{(s.Fails ? " error" : "")}") : $"{s.Call.To} never"))
            + FormattableString.Invariant($"; {run.Total:0.##}{(run.Fails ? " error" : "")}");
    }

    private const string Shop = """{ "from": "Phone", "to": "Web", "ms": 20, "after": 10, "calls": [ { "to": "Orders", "ms": 15, "calls": [ { "to": "Database", "ms": 120 } ] }, { "to": "Prices", "ms": 30 } ] }""";

    [Fact]
    public void A_service_waits_for_those_it_calls()
    {
        Assert.Equal("Web 0-165, Orders 20-155, Database 35-155; 165", Spans("""{ "to": "Web", "ms": 20, "after": 10, "calls": [ { "to": "Orders", "ms": 15, "calls": [ { "to": "Database", "ms": 120 } ] } ] }"""));
        // One call after another: Prices starts when Orders has answered.
        Assert.Equal("Web 0-195, Orders 20-155, Database 35-155, Prices 155-185; 195", Spans(Shop));
        // At the same time: the longest counts.
        Assert.Equal("Web 0-65, Orders 10-40, Prices 10-60; 65", Spans("""{ "to": "Web", "ms": 10, "after": 5, "together": true, "calls": [ { "to": "Orders", "ms": 30 }, { "to": "Prices", "ms": 50 } ] }"""));
        // Its own work after the answers counts for those that wait for it too.
        Assert.Equal("Web 0-50, Orders 10-50, Database 15-35; 50", Spans("""{ "to": "Web", "ms": 10, "calls": [ { "to": "Orders", "ms": 5, "after": 15, "calls": [ { "to": "Database", "ms": 20 } ] } ] }"""));
        // One that has no work of its own passes on at once.
        Assert.Equal("Door 0-7, Web 0-7; 7", Spans("""{ "to": "Door", "calls": [ { "to": "Web", "ms": 7 } ] }"""));
    }

    [Fact]
    public void An_error_goes_back_to_everyone_who_waited()
    {
        // No work after an error, and no call that would have come after it.
        Assert.Equal("Web 0-155 error, Orders 20-155 error, Database 35-155 error, Prices never; 155 error", Spans(Shop, "Database"));
        Assert.Equal("Web 0-35 error, Orders 20-35 error, Database never, Prices never; 35 error", Spans(Shop, "Orders"));
        Assert.Equal("Web 0-185 error, Orders 20-155, Database 35-155, Prices 155-185 error; 185 error", Spans(Shop, "Prices"));
        // Calls made at the same time are all waited for.
        Assert.Equal("Web 0-60 error, Orders 10-40 error, Prices 10-60; 60 error", Spans("""{ "to": "Web", "ms": 10, "after": 5, "together": true, "calls": [ { "to": "Orders", "ms": 30 }, { "to": "Prices", "ms": 50 } ] }""", "Orders"));
    }

    [Fact]
    public void The_slowest_is_the_one_that_works_longest_itself()
    {
        var run = ServiceRequests.Run(Of($$"""{ "request": {{Shop}} }""").Request!);
        Assert.Equal(("Database", 120.0), run.Slowest);
        // Two short calls to the same service are counted together: 40 + 40 against 60.
        var twice = ServiceRequests.Run(Of("""{ "request": { "to": "Web", "ms": 60, "calls": [ { "to": "Database", "ms": 40 }, { "to": "Database", "ms": 40 } ] } }""").Request!);
        Assert.Equal(("Database", 80.0), twice.Slowest);
        Assert.Equal(140, twice.Total);
    }

    [Fact]
    public void The_bars_say_what_each_call_took_and_the_steps_let_it_go_on()
    {
        var plan = FamilyCheck.Plan(Scene($$"""{ "request": {{Shop}}, "steps": [ { "run": "Database" }, { "run": "Orders" }, { "run": "all" } ] }"""));
        double before = plan.Steps[1] - 0.05, between = plan.Steps[2] - 0.05, end = plan.End;
        Assert.Equal(("155 ms", "155 ms", "195 ms"), (FamilyCheck.Says(plan, "clock", before), FamilyCheck.Says(plan, "clock", between), FamilyCheck.Says(plan, "clock", end)));
        // The database has answered; Orders answers in the second step, Prices is called in the third.
        Assert.Contains("time 3", FamilyCheck.Seen(plan, before));
        Assert.DoesNotContain("time 2", FamilyCheck.Seen(plan, before));
        Assert.Contains("time 2", FamilyCheck.Seen(plan, between));
        Assert.DoesNotContain("call 4", FamilyCheck.Seen(plan, between));
        Assert.Equal(("195 ms, 30 ms its own", "135 ms, 15 ms its own", "120 ms", "30 ms"), (FamilyCheck.Says(plan, "time 1", end), FamilyCheck.Says(plan, "time 2", end), FamilyCheck.Says(plan, "time 3", end), FamilyCheck.Says(plan, "time 4", end)));
        Assert.Equal("Database takes the most time: 120 ms of 195 ms", FamilyCheck.Says(plan, "slowest 1", end));
        // Its bar begins after 35 of the 195 ms and is as long as 120 of them.
        FigureNow Bar(string name) => plan.Find(name)!.At(end);
        double unit = plan.Sheet.Figures.Where(f => f.Name == "works 3").Select(f => f.At(end).W).Single() / 120;
        var web = plan.Sheet.Figures.Where(f => f.Name == "works 1").Select(f => f.At(end)).OrderBy(f => f.X).ToList();
        Assert.Equal(20 * unit, web[0].W, 3);
        Assert.Equal(10 * unit, web[1].W, 3);
        double zero = web[0].X - web[0].W / 2;
        Assert.Equal(zero + 35 * unit, Bar("works 3").X - Bar("works 3").W / 2, 3);
        Assert.Equal(zero + 195 * unit, web[1].X + web[1].W / 2, 3);
    }

    [Fact]
    public void Sent_again_the_request_meets_the_services_as_they_are_then()
    {
        var plan = FamilyCheck.Plan(Scene($$"""{ "request": {{Shop}}, "steps": [ { "run": "all" }, { "health": { "Database": "down: disk full" } }, { "run": "all" }, { "health": { "Database": "up" } }, { "run": "all" } ] }"""));
        Assert.Equal("Database takes the most time: 120 ms of 195 ms", FamilyCheck.Says(plan, "slowest 1", plan.Steps[1]));
        Assert.Equal(("disk full", "The request fails after 155 ms"), (FamilyCheck.Says(plan, "health Database", plan.Steps[3] - 0.05), FamilyCheck.Says(plan, "slowest 2", plan.Steps[3])));
        Assert.Contains(plan.Sheet.Figures, f => f.Name == "time 3" && f.At(plan.Steps[3]).Opacity > 0.9 && f.Text == "error after 120 ms");
        Assert.Contains(plan.Sheet.Figures, f => f.Name == "time 2" && f.At(plan.Steps[3]).Opacity > 0.9 && f.Text == "error, 135 ms");
        Assert.Equal("Database takes the most time: 120 ms of 195 ms", FamilyCheck.Says(plan, "slowest 3", plan.End));
        // Only the last run's bars are left.
        Assert.Equal(new[] { "slowest 3" }, FamilyCheck.Seen(plan, plan.End).Where(n => n.StartsWith("slowest")));
    }

    // ------------------------------------------------------------------ the system

    [Fact]
    public void Links_name_their_boxes_and_say_what_they_are_for()
    {
        var net = ServicesFamily.ReadNet(Of("""{ "boxes": [ { "name": "Orders" } ], "links": "Phone -> Web -> Orders: new order\nOrders --> Mail queue\nOrders <-> Orders database: \"saves\"" }"""));
        Assert.Empty(net.Problems);
        Assert.Equal("Orders, Phone, Web, Mail queue, Orders database", string.Join(", ", net.Boxes.Select(b => b.Name)));
        Assert.Equal("Phone>Web, Web>Orders 'new order', Orders-->Mail queue, Orders<>Orders database '\"saves\"'",
            string.Join(", ", net.Links.Select(l => $"{net.Boxes[l.From].Name}{(l.Both ? "<>" : l.Dashed ? "-->" : ">")}{net.Boxes[l.To].Name}{(l.Text is { } t ? $" '{t}'" : "")}")));
        // What a request touches is there with its links, and a link that is written is not made twice.
        var asked = ServicesFamily.ReadNet(Of($$"""{ "links": [ "Web -> Orders: reads" ], "request": {{Shop}} }"""));
        Assert.Equal("Phone>Web, Web>Orders, Orders>Database, Web>Prices", string.Join(", ", asked.Links.Select(l => $"{asked.Boxes[l.From].Name}>{asked.Boxes[l.To].Name}")));
    }

    [Theory]
    [InlineData("Orders database", "database")]
    [InlineData("Mail queue", "list")]
    [InlineData("Phone", "phone")]
    [InlineData("Customers", "users")]
    [InlineData("Web", "globe")]
    [InlineData("Files storage", "folder")]
    [InlineData("Payments", "money")]
    [InlineData("Orders", "server")]
    public void Icons_follow_from_names(string name, string icon)
    {
        Assert.Equal(icon, ServicesFamily.IconOf(new ServiceBox { Name = name }));
        Assert.True(Icons.Has(icon));
        Assert.Equal("cloud", ServicesFamily.IconOf(new ServiceBox { Name = name, Icon = "cloud" }));
    }

    [Fact]
    public void Health_copies_and_cost_are_known_after_every_step()
    {
        var v = Of("""
            { "boxes": [ { "name": "Web", "cost": 4000, "copies": 2 }, { "name": "Database", "cost": 2500, "health": "slow" }, { "name": "Cache", "cost": 1200.5 }, { "name": "Phone" } ], "links": [ "Phone -> Web -> Database" ],
              "steps": [ { "add": "Cache" }, { "health": { "Database": "down: disk full" } }, { "copies": { "Web": 5 } }, { "remove": "Cache" } ] }
            """);
        var (states, problems) = ServicesFamily.States(v, ServicesFamily.ReadNet(v));
        Assert.Empty(problems);
        // 2 × 4,000 + 2,500; then the cache; then three more copies; then without the cache.
        Assert.Equal(new[] { 10500, 11700.5, 11700.5, 23700.5, 22500 }, states.Select(s => s.Cost));
        Assert.Equal(new[] { false, true, true, true, false }, states.Select(s => s.There[2]));
        Assert.Equal(new[] { "slow", "slow", "disk full", "disk full", "disk full" }, states.Select(s => s.Health[1]!.Value.Word));
        // Once one box says how it does all of them do, but not the people outside and their phones.
        Assert.Equal(("works", (ServiceHealth?)null), (states[0].Health[0]!.Value.Word, states[0].Health[3]));
        // Nothing is said of it when nobody asks.
        var quiet = Of("""{ "links": [ "Web -> Orders" ] }""");
        Assert.All(ServicesFamily.States(quiet, ServicesFamily.ReadNet(quiet)).States[0].Health, h => Assert.Null(h));
    }

    [Fact]
    public void The_picture_says_it_too()
    {
        var plan = FamilyCheck.Plan(Scene("""
            { "boxes": [ { "name": "Web", "cost": 4000 }, { "name": "Database", "cost": 2500 }, { "name": "Cache", "cost": 1200 } ], "links": [ "Web -> Database", "Web -> Cache: asks first" ], "cost": { "prefix": "₹", "per": "a month" },
              "steps": [ { "copies": { "Web": 3 } }, { "add": "Cache" }, { "health": { "Database": "down: disk full" } }, { "focus": "Cache" } ] }
            """));
        double At(int step) => step < plan.Steps.Count ? plan.Steps[step] - 0.05 : plan.End;
        Assert.Equal(new[] { "₹6,500", "₹14,500", "₹15,700", "₹15,700" }, new[] { 0, 1, 2, 3 }.Select(k => FamilyCheck.Says(plan, "total", At(k))));
        Assert.Equal(("₹12,000", "Web ×3", "A month"), (FamilyCheck.Says(plan, "cost Web", At(1)), FamilyCheck.Says(plan, "cost name Web", At(1)), FamilyCheck.Says(plan, "per", At(1))));
        Assert.DoesNotContain("copies Web", FamilyCheck.Seen(plan, At(0)));
        Assert.Contains("copies Web", FamilyCheck.Seen(plan, At(1)));
        // The cache comes with its line and the words on it.
        foreach (var name in new[] { "box Cache", "cost Cache", "words asks first" }) { Assert.DoesNotContain(name, FamilyCheck.Seen(plan, At(1))); Assert.Contains(name, FamilyCheck.Seen(plan, At(2))); }
        // A dot with a word: works, then down with a reason, and a red edge.
        Assert.Equal(("works", "disk full"), (FamilyCheck.Says(plan, "health Database", At(2)), FamilyCheck.Says(plan, "health Database", At(3))));
        Assert.Equal(("good", "bad"), (plan.Find("dot Database")!.At(At(2)).Fill.To, plan.Find("dot Database")!.At(At(3)).Fill.To));
        Assert.Equal("bad", plan.Find("box Database")!.At(At(3)).Edge.To);
        // The words are about the cache: the others step back.
        Assert.Equal((1.0, 0.35), (plan.Find("box Cache")!.At(plan.End).Opacity, plan.Find("box Web")!.At(plan.End).Opacity));
    }

    [Fact]
    public void Secrets_of_a_box_are_shown_by_name()
    {
        var plan = FamilyCheck.Plan(Scene("""{ "boxes": [ { "name": "Orders", "settings": { "PORT": 80 }, "secrets": { "DB_PASSWORD": "apple7pie" } } ], "links": [ "Orders -> Database" ], "steps": [ { "focus": "Orders" } ] }"""));
        Assert.Equal(("80", "••••••••"), (FamilyCheck.Says(plan, "setting PORT", 1), FamilyCheck.Says(plan, "secret DB_PASSWORD", 1)));
        Assert.DoesNotContain(plan.Sheet.Figures, f => f.Text.Contains("apple7pie"));
        Assert.Contains(plan.Sheet.Figures, f => f.Text == "DB_PASSWORD");
    }

    // ------------------------------------------------------------------ an image and its containers

    private const string Image = """
        "image": { "name": "shop:1.0", "layers": [ { "text": "FROM base:22", "adds": "System and runtime", "size": 180, "seconds": 20 }, { "text": "WORKDIR /app" },
          { "text": "COPY package.json .", "adds": "List of packages", "size": 1, "seconds": 1 }, { "text": "RUN npm ci", "adds": "Packages", "size": 95, "seconds": 34 },
          { "text": "COPY . .", "adds": "Our code", "size": 4, "seconds": 2 }, { "text": "EXPOSE 80" } ],
          "containers": [ { "name": "web", "port": "8080:80" }, { "name": "web-2", "port": "8080:80" }, { "name": "web-3", "port": "8081:80" } ] }
        """;

    private static IReadOnlyList<ImageBeat> Beats(string steps)
    {
        var v = Of($$"""{ {{Image}}, "steps": {{steps}} }""");
        var (beats, problems) = ImageBuilds.Follow(v.Image!, v.Steps);
        Assert.Empty(problems);
        return beats;
    }

    [Fact]
    public void After_a_change_only_the_layers_from_there_on_are_built_again()
    {
        var beats = Beats("""[ { "build": "all" }, { "change": "COPY . ." }, { "build": "all" }, { "change": "COPY package.json" }, { "build": "RUN npm ci" }, { "build": "all" }, { "build": "all" } ]""");
        string Said(ImageBeat b) => $"{string.Join("", b.Cached)}|{string.Join("", b.Builds)}|{b.Seconds}|{b.Version}";
        Assert.Equal(new[] { "|012345|57|1", "||0|1", "0123|45|2|2", "||0|2", "01|23|35|2", "|45|2|3", "012345||0|3" }, beats.Select(Said));
        // A build that is shown in two steps is one build.
        Assert.Equal(new[] { true, false, true, false, true, false, true }, beats.Select(b => b.New));
        Assert.Equal(new[] { true, false, true, false, false, true, true }, beats.Select(b => b.Ends));
        // A line that only says how it is run counts as a change as well.
        Assert.Equal("01234|5|0|2", Said(Beats("""[ { "build": "all" }, { "change": "EXPOSE" }, { "build": "all" } ]""")[2]));
    }

    [Fact]
    public void Two_containers_cannot_have_the_same_port_and_an_old_one_keeps_the_old_image()
    {
        var beats = Beats("""[ { "build": "all" }, { "start": "web" }, { "start": "web-2" }, { "start": "web-3" }, { "stop": "web" }, { "start": "web-2" } ]""");
        Assert.Equal(new[] { null, null, "port 8080 is taken", null, null, null }, beats.Select(b => b.Clash));

        var plan = FamilyCheck.Plan(Scene($$"""{ {{Image}}, "steps": [ { "build": "all" }, { "start": "web" }, { "start": "web-2" }, { "change": "COPY . ." }, { "build": "all" }, { "stop": "web" }, { "start": "web" } ] }"""));
        double At(int step) => step < plan.Steps.Count ? plan.Steps[step] - 0.05 : plan.End;
        Assert.Equal(new[] { "running", "running", "running", "runs the old image", "stopped", "running" }, new[] { 2, 3, 4, 5, 6, 7 }.Select(k => FamilyCheck.Says(plan, "state web", At(k))));
        Assert.Equal("port 8080 is taken", FamilyCheck.Says(plan, "state web-2", At(3)));
        // 180 + 1 + 95 + 4 MB, 20 + 1 + 34 + 2 s; the second build only copies the code.
        Assert.Equal(("280 MB", "57 s"), (FamilyCheck.Says(plan, "size", At(1)), FamilyCheck.Says(plan, "build time", At(1))));
        Assert.Equal(("280 MB", "2 s"), (FamilyCheck.Says(plan, "size", At(5)), FamilyCheck.Says(plan, "build time", At(5))));
        // Four layers from the bottom up; what is the same comes from the cache.
        var layers = Enumerable.Range(1, 4).Select(j => plan.Find($"layer {j}")!.At(plan.End)).ToList();
        Assert.Equal(layers.OrderByDescending(l => l.Y), layers);
        Assert.Equal(new[] { "from the cache", "from the cache", "from the cache", "4 MB" }, Enumerable.Range(1, 4).Select(j => FamilyCheck.Says(plan, $"side {j}", At(5))));
        Assert.Equal("has changed", FamilyCheck.Says(plan, "side 4", At(4)));
        Assert.Equal(new[] { "setting 2", "setting 6" }, FamilyCheck.Seen(plan, plan.End).Where(n => n.StartsWith("setting")));
    }

    [Fact]
    public void Without_steps_the_image_is_built_and_every_container_started()
    {
        var plan = FamilyCheck.Plan(Scene("""{ "image": { "name": "shop", "layers": [ { "text": "FROM base:22" }, { "text": "COPY . ." } ], "containers": [ { "name": "web", "port": 80 }, { "name": "worker" } ] } }"""));
        Assert.Equal(3, plan.Steps.Count);
        Assert.Equal(("running", "running", "port 80 → 80"), (FamilyCheck.Says(plan, "state web", plan.End), FamilyCheck.Says(plan, "state worker", plan.End), FamilyCheck.Says(plan, "port web", plan.End)));
        // Nothing is said of sizes and times that are not given.
        Assert.Null(plan.Find("size"));
        Assert.Null(plan.Find("build time"));
    }

    // ------------------------------------------------------------------ copies that follow the load

    private static ServiceScale Scale(string load, string more = "\"each\": 200, \"max\": 5") => Of($$"""{ "scale": { "service": "Web", "load": {{load}}, {{more}} } }""").Scale!;

    [Theory]
    [InlineData(0, 1)]
    [InlineData(100, 1)]
    [InlineData(200, 1)]
    [InlineData(201, 2)]
    [InlineData(480, 3)]
    [InlineData(600, 3)]
    [InlineData(900, 5)]
    [InlineData(1200, 5)]
    public void The_load_says_how_many_copies_it_takes(double load, int copies) => Assert.Equal(copies, ServiceScaling.Copies(Scale("[0, 1]"), load));

    [Fact]
    public void Never_fewer_than_the_least_or_more_than_the_most()
    {
        Assert.Equal((2, 2, 3), (ServiceScaling.Copies(Scale("[0, 1]", "\"each\": 100, \"min\": 2, \"max\": 3"), 50), ServiceScaling.Copies(Scale("[0, 1]", "\"each\": 100, \"min\": 2, \"max\": 3"), 150), ServiceScaling.Copies(Scale("[0, 1]", "\"each\": 100, \"min\": 2, \"max\": 3"), 950)));
        // With 0 as the least nothing runs when nobody asks.
        Assert.Equal((0, 1), (ServiceScaling.Copies(Scale("[0, 1]", "\"each\": 100, \"min\": 0"), 0), ServiceScaling.Copies(Scale("[0, 1]", "\"each\": 100, \"min\": 0"), 1)));
    }

    [Fact]
    public void A_copy_comes_the_moment_the_load_passes_what_the_others_carry()
    {
        static string Said(ServiceScale s) => string.Join(", ", ServiceScaling.Stretches(s).Select(x => FormattableString.Invariant($"{x.From:0.###}-{x.To:0.###}: {x.Copies}")));
        // From 100 to 300 it passes 200 half way; from 300 to 700 it passes 400 after a quarter and 600 after three.
        Assert.Equal("0-0.5: 1, 0.5-1.25: 2, 1.25-1.75: 3, 1.75-2: 4", Said(Scale("[100, 300, 700]")));
        // The same way down again.
        Assert.Equal("0-0.25: 4, 0.25-0.75: 3, 0.75-1.5: 2, 1.5-2: 1", Said(Scale("[700, 300, 100]")));
        // It never gets more than five.
        Assert.Equal("0-1: 5", Said(Scale("[900, 2000]")));
    }

    [Fact]
    public void The_line_under_the_chart_works_it_out()
    {
        const string part = """{ "scale": { "service": "Web", "load": [ 120, 640, 1150, 180 ], "labels": [ "08:00", "10:00", "14:00", "22:00" ], "each": 200, "max": 5, "unit": "requests a second" }, "steps": [ { "run": "10:00" }, { "run": "14:00" }, { "run": "all" } ] }""";
        var plan = FamilyCheck.Plan(Scene(part));
        double At(int step) => step < plan.Steps.Count ? plan.Steps[step] - 0.05 : plan.End;
        Assert.Equal(new[] { "120 requests a second ÷ 200 = 0.6, so 1 copy", "640 requests a second ÷ 200 = 3.2, so 4 copies", "1,150 requests a second ÷ 200 = 5.8, but 5 copies at most", "180 requests a second ÷ 200 = 0.9, so 1 copy" },
            new[] { 0, 1, 2, 3 }.Select(k => FamilyCheck.Says(plan, "sum", At(k))));
        Assert.Equal(new[] { 1, 4, 5, 1 }, new[] { 0, 1, 2, 3 }.Select(k => FamilyCheck.Seen(plan, At(k)).Count(n => n.StartsWith("copy ") && !n.StartsWith("copy name"))));
        // 640 shared by four is 160 of 200; 1,150 shared by five is 230.
        Assert.Equal(("80% full", "115% full"), (FamilyCheck.Says(plan, "share 1", At(1)), FamilyCheck.Says(plan, "share 5", At(2))));
        // The meter is as full as it says: at the end 180 of 200.
        var full = plan.Find("full 1")!;
        double right = plan.Find("copy 1")!.At(plan.End).X + full.W / 2;
        Assert.Equal(0.9, 1 - (right - (full.At(plan.End).X + full.W / 2)) / full.W, 3);
    }

    // ------------------------------------------------------------------ what is wrong, and what is said

    [Theory]
    [InlineData("""{ }""", "needs \"boxes\" or \"links\"")]
    [InlineData("""{ "links": [ "Web -> Orders" ], "scale": { "service": "Web", "load": [ 1, 2 ], "each": 1 } }""", "one at a time")]
    [InlineData("""{ "boxes": [ { "text": "x" } ] }""", "every box needs a \"name\"")]
    [InlineData("""{ "boxes": [ { "name": "Web" }, { "name": "web" } ] }""", "two boxes are named")]
    [InlineData("""{ "boxes": [ { "name": "Web", "icon": "databse" } ] }""", "did you mean \"database\"")]
    [InlineData("""{ "links": [ "Web, Orders" ] }""", "is written \"Web -> Orders\"")]
    [InlineData("""{ "links": [ "Web -> Web" ] }""", "cannot be linked to itself")]
    [InlineData("""{ "links": [ "Web -> Orders" ], "steps": [ { "health": { "Order": "down" } } ] }""", "names \"Order\", which is not a box")]
    [InlineData("""{ "links": [ "Web -> Orders" ], "steps": [ { "health": { "Orders": "broken" } } ] }""", "\"broken\" is not how a box can do")]
    [InlineData("""{ "links": [ "Web -> Orders" ], "steps": [ { "remove": "Orders" }, { "remove": "Orders" } ] }""", "which is not there")]
    [InlineData("""{ "links": [ "Web -> Orders" ], "steps": [ { "run": "all" } ] }""", "there is no \"request\" to follow")]
    [InlineData("""{ "links": [ "Web -> Orders" ], "steps": [ { "build": "all" } ] }""", "does not go with boxes")]
    [InlineData("""{ "links": [ "Web -> Orders" ], "steps": [ { } ] }""", "says nothing")]
    [InlineData("""{ "boxes": [ { "name": "Web" } ], "cost": { "prefix": "₹" } }""", "no box has one")]
    [InlineData("""{ "boxes": [ { "name": "Web", "secrets": { "PIN": "q7" } } ] }""", "fewer than 4 letters")]
    [InlineData("""{ "request": { "to": "Web", "calls": [ { "ms": 4 } ] } }""", "every call of the \"request\" needs \"to\"")]
    [InlineData("""{ "request": { "to": "Web" } }""", "needs times")]
    [InlineData("""{ "request": { "to": "Web", "ms": 5 }, "steps": [ { "run": "Orders" } ] }""", "which the request does not call")]

    [InlineData("""{ "request": { "to": "Web", "ms": 5, "after": 1, "calls": [ { "to": "Orders", "ms": 1 }, { "to": "Prices", "ms": 1 } ] }, "steps": [ { "run": "Prices" }, { "run": "Orders" } ] }""", "has already answered by then")]
    [InlineData("""{ "request": { "to": "Web", "ms": 5 }, "steps": [ { "focus": "Web" } ] }""", "is never sent")]
    [InlineData("""{ "image": { "name": "shop" } }""", "needs \"layers\"")]
    [InlineData("""{ "image": { "name": "shop", "layers": [ { "text": "COPY . ." } ] } }""", "has to be FROM")]
    [InlineData("""{ "image": { "name": "shop", "layers": [ { "text": "FROM a" }, { "text": "INSTALL b" } ] } }""", "is not a line of a build file")]
    [InlineData("""{ "image": { "name": "shop", "layers": [ { "text": "FROM a" } ], "containers": [ { "name": "web", "port": "80:x" } ] } }""", "\"port\" is the port outside and the one inside")]
    [InlineData("""{ "image": { "name": "shop", "layers": [ { "text": "FROM a" } ], "containers": [ { "name": "web" } ] }, "steps": [ { "start": "web" } ] }""", "before the image is built")]
    [InlineData("""{ "image": { "name": "shop", "layers": [ { "text": "FROM a" }, { "text": "COPY a b" }, { "text": "COPY a c" } ] }, "steps": [ { "build": "COPY a" } ] }""", "several lines start so")]
    [InlineData("""{ "image": { "name": "shop", "layers": [ { "text": "FROM a" } ] }, "steps": [ { "build": "all" }, { "change": "COPY" } ] }""", "is not a line of the image")]
    [InlineData("""{ "image": { "name": "shop", "layers": [ { "text": "FROM a" } ] }, "steps": [ { "build": "all" }, { "stop": "web" } ] }""", "not one of the \"containers\"")]
    [InlineData("""{ "scale": { "service": "Web", "load": [ 5 ], "each": 1 } }""", "two or more numbers")]
    [InlineData("""{ "scale": { "service": "Web", "load": [ 5, 6 ] } }""", "how much of the load one copy can carry")]
    [InlineData("""{ "scale": { "service": "Web", "load": [ 5, 60 ], "each": 2, "max": 40 } }""", "up to 10 can be drawn")]
    [InlineData("""{ "scale": { "service": "Web", "load": [ 5, 6 ], "each": 2, "labels": [ "a" ] } }""", "give one for each")]
    [InlineData("""{ "scale": { "service": "Web", "load": [ 5, 6, 7 ], "each": 2, "labels": [ "a", "b", "c" ] }, "steps": [ { "run": "c" }, { "run": "b" } ] }""", "has passed by then")]
    [InlineData("""{ "scale": { "service": "Web", "load": [ 5, 6 ], "each": 2, "min": 4, "max": 2 } }""", "the fewest and the most copies")]
    public void Problems_say_what_to_write(string part, string says) => FamilyCheck.Wrong(Scene(part), says);

    [Fact]
    public void What_is_right_has_no_problems()
    {
        // The first service answers last, so the request is over; "Orders" then belongs to the next one.
        Assert.Empty(FamilyCheck.Problems(Scene("""{ "request": { "to": "Web", "ms": 5, "calls": [ { "to": "Orders", "ms": 1 } ] }, "steps": [ { "run": "Web" }, { "run": "Orders" }, { "run": "all" } ] }""")));
        // A container whose port is free again may start; a file may begin with what it is given.
        Assert.Empty(FamilyCheck.Problems(Scene("""{ "image": { "name": "shop", "layers": [ { "text": "ARG VERSION=22" }, { "text": "FROM base:${VERSION}" } ], "containers": [ { "name": "a", "port": "80" }, { "name": "b", "port": "80:3000" } ] }, "steps": [ { "build": "all" }, { "start": "a" }, { "stop": "a", "start": "b" } ] }""")));
        Assert.Empty(FamilyCheck.Problems(Scene("""{ "scale": { "service": "Web", "load": [ 5, 6, 7 ], "each": 2 }, "steps": [ { "run": 2 }, { "note": "Half way" }, { "run": 3 } ] }""")));
    }

    [Fact]
    public void It_is_told_to_those_who_cannot_see_it()
    {
        string Told(string part) { var s = VideoComposition.FromJson($$"""{ "schema": "clicktrail.video.v1", "scenes": [ {{Scene(part)}} ] }""").Scenes[0]; return SceneFamilies.Of(s.Kind)!.Describe(s)!; }
        Assert.Equal("The parts of a system: Phone, Web, Database. Phone calls Web. Web calls Database. Database: disk full. Database works again.",
            Told("""{ "links": [ "Phone -> Web -> Database" ], "steps": [ { "health": { "Database": "down: disk full" } }, { "health": { "Database": "up" } } ] }"""));
        Assert.Contains("A request takes 195 ms; Database takes the most of it, 120 ms.", Told($$"""{ "request": {{Shop}} }"""));
        Assert.Contains("is built in 4 layers: System and runtime, List of packages, Packages, Our code. It is 280 MB.", Told($$"""{ {{Image}} }"""));
        Assert.Contains("The container web-2 does not start: port 8080 is taken.", Told($$"""{ {{Image}} }"""));
        Assert.Equal("Copies of Web come and go with its load; one can carry 200 requests. 08:00: 120 requests, 1 copy. 12:00: 900 requests, 5 copies. 20:00: 150 requests, 1 copy.",
            Told("""{ "scale": { "service": "Web", "load": [ 120, 900, 150 ], "labels": [ "08:00", "12:00", "20:00" ], "each": 200, "unit": "requests" } }"""));
    }

    [Fact]
    public async Task Every_view_is_drawn_so_that_it_can_be_read() => await FamilyCheck.AllAsync(new[]
    {
        Scene("""
            { "boxes": [ { "name": "Phone" }, { "name": "Web", "text": "pages and login" }, { "name": "Orders", "text": "takes orders" }, { "name": "Payments", "text": "charges cards" }, { "name": "Orders database" }, { "name": "Mail queue" }, { "name": "Mail sender" } ],
              "links": [ "Phone -> Web", "Web -> Orders: new order", "Orders -> Payments: charge", "Orders -> Orders database: save", "Orders --> Mail queue", "Mail queue --> Mail sender" ],
              "steps": [ { "health": { "Payments": "slow: answers in 4 s" } }, { "health": { "Payments": "down: no answer" } }, { "focus": "Mail queue\nMail sender", "note": "The mail goes on" }, { "health": { "Payments": "up" } } ] }
            """),
        Scene($$"""{ "request": {{Shop}}, "steps": [ { "run": "Database" }, { "health": { "Prices": "down" }, "run": "all" }, { "run": "all", "note": "Sent again" } ] }"""),
        Scene("""{ "request": { "to": "Gateway", "ms": 5, "after": 5, "together": true, "calls": [ { "to": "Basket", "ms": 40 }, { "to": "Prices", "ms": 60, "calls": [ { "to": "Stock", "ms": 25 } ] }, { "to": "Reviews", "ms": 90 } ] } }"""),
        Scene("""
            { "boxes": [ { "name": "Web", "cost": 4000, "copies": 2, "text": "small server" }, { "name": "Orders", "cost": 4000 }, { "name": "Database", "cost": 9500 }, { "name": "Cache", "cost": 2500 } ], "links": [ "Web -> Orders", "Orders -> Database", "Orders -> Cache", "Web -> Database" ],
              "cost": { "prefix": "₹", "per": "a month" }, "steps": [ { "copies": { "Web": 4 } }, { "add": "Cache", "note": "A cache takes work off the database" }, { "remove": "Orders" } ] }
            """),
        Scene("""{ "boxes": [ { "name": "Orders", "text": "takes orders", "settings": { "PORT": "8080", "DB_HOST": "db.local" }, "secrets": [ "DB_PASSWORD", "MAIL_KEY" ] }, { "name": "Secret store", "icon": "lock" } ], "links": [ "Secret store -> Orders: at the start", "Orders <-> Database" ], "steps": [ { "focus": "Orders" } ] }"""),
        Scene($$"""{ {{Image}}, "steps": [ { "build": "all" }, { "start": "web" }, { "start": "web-2" }, { "change": "COPY . ." }, { "build": "all", "note": "Only the last layer is built again" }, { "stop": "web" } ] }"""),
        Scene("""{ "scale": { "service": "Web", "load": [ 120, 250, 640, 900, 1150, 700, 180 ], "labels": [ "06:00", "08:00", "10:00", "12:00", "14:00", "18:00", "22:00" ], "each": 200, "max": 5, "unit": "requests a second" }, "steps": [ { "run": "12:00", "note": "The morning brings more people" }, { "run": "all" } ] }"""),
        Scene("""{ "scale": { "service": "Orders", "load": [ 1.5, 9.5, 3 ], "each": 1, "min": 2 } }"""),
    }, uprightToo: true);
}
