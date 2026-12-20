using System.Windows.Media;
using ClickTrail.Core.Model;
using ClickTrail.Core.Video;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>Flow scenes: items through a line of stations, the queue in front of the slowest, and the bottleneck it gives away.</summary>
public sealed class FlowTests
{
    private static readonly TimedWord[] None = Array.Empty<TimedWord>();

    /// <summary>A new item every 2 s; a quick step (1 s), then a slow one (3 s).</summary>
    private static Flow Line(int items = 10, double slow = 3) => new()
    {
        Items = items,
        Stations =
        {
            new FlowStation { Name = "Orders", Every = 2 },
            new FlowStation { Name = "Payment", Seconds = 1 },
            new FlowStation { Name = "Packing", Seconds = slow },
        },
    };

    [Fact]
    public void Items_queue_in_front_of_the_slow_step_which_is_found_once_three_wait()
    {
        var plan = Flows.Plan(Line(), None);
        Assert.Equal(10, plan.Items.Count);
        for (int i = 0; i < 10; i++)
        {
            var it = plan.Items[i];
            Assert.Equal(FlowPlan.FirstAt + 2 * i, it.Made, 6);
            // The quick step is free each time one comes: in a second after it is made, out a second later.
            Assert.Equal(it.Made + FlowPlan.Travel, it.Start[1], 6);
            Assert.Equal(it.Start[1] + 1, it.Finish[1], 6);
            // The slow step takes them one after another, 3 s apart, first come first served.
            Assert.Equal(3.6 + 3 * i, it.Start[2], 6);
            Assert.Equal(it.Start[2] + 3, it.Finish[2], 6);
            Assert.Equal(it.Finish[2] + FlowPlan.Travel, it.Done, 6);
        }
        // At item 8's coming (3.6 + 14 s) items 6, 7 and 8 wait: the queue gives the slow step away.
        var b = Assert.Single(plan.Bottlenecks);
        Assert.Equal(2, b.Station);
        Assert.Equal(17.6, b.From, 6);
        Assert.Equal(3, plan.Waiting(2, 17.7));
        Assert.Equal(1, plan.Busy(2, 17.7));
        Assert.Equal(-1, plan.BottleneckAt(17.5).Station);
        Assert.Equal((2, 1.0), plan.BottleneckAt(18.2));
        Assert.Equal(plan.Items[^1].Done + 1, plan.End, 6);
        // How many each gets through a minute: 30 come in, the quick step 60, the slow one 20.
        Assert.Equal((30.0, 60.0, 20.0), (plan.Capacity(0, 5), plan.Capacity(1, 5), plan.Capacity(2, 5)));
        Assert.Equal("a minute", plan.Per.Name);
        // Off the end of the line they come at the slow step's pace.
        Assert.Null(plan.Rate(5));
        Assert.InRange(plan.Rate(32)!.Value, 18, 22);
        Assert.Equal(plan.Items.Count(i => i.Done <= 20), plan.Done(20));
    }

    [Fact]
    public void Another_worker_at_a_word_drains_the_queue_and_ends_the_bottleneck()
    {
        var flow = Line(items: 16);
        flow.Changes.Add(new FlowChange { At = new Moment { Seconds = 20 }, Station = "packing", Workers = 2 });
        var plan = Flows.Plan(flow, None);
        Assert.Equal((2, 3.0), plan.SettingAt(2, 20));
        Assert.Equal((1, 3.0), plan.SettingAt(2, 19.9));
        // The second worker takes the next waiting item the moment it comes.
        var taken = Assert.Single(plan.Items, i => Math.Abs(i.Start[2] - 20) < 1e-6);
        Assert.Equal(1, taken.Worker[2]);
        var b = Assert.Single(plan.Bottlenecks);
        Assert.Equal(20, b.To, 6);
        Assert.True(plan.Waiting(2, 19.9) >= 3);
        Assert.True(plan.Waiting(2, 30) <= 1);
        Assert.Equal(-1, plan.BottleneckAt(21).Station);
        // Two at once: 40 a minute, more than come in.
        Assert.Equal(40, plan.Capacity(2, 25), 6);
    }

    [Fact]
    public void When_every_step_keeps_up_nothing_waits_and_none_is_the_bottleneck()
    {
        var plan = Flows.Plan(Line(slow: 1.5), None);
        Assert.Empty(plan.Bottlenecks);
        for (double t = 0; t < plan.End; t += 0.25) Assert.True(plan.Waiting(2, t) == 0, $"at {t} s");
    }

    [Fact]
    public void The_clock_names_the_rates_and_the_items_fill_the_narration()
    {
        var flow = Line();
        flow.Clock = "minute";
        var plan = Flows.Plan(flow, None);
        Assert.Equal("an hour", plan.Per.Name);
        Assert.Equal(20, plan.Capacity(2, 5), 6);
        flow.Clock = "hour";
        plan = Flows.Plan(flow, None);
        Assert.Equal("a day", plan.Per.Name);
        Assert.Equal(8, plan.Capacity(2, 5), 6);

        // Without a count: 16, or as many as come in until 3 s before the narration ends (0.6 s, then every 2 s, to 17 s).
        flow.Items = null;
        Assert.Equal(16, Flows.Plan(flow, None).Items.Count);
        var words = Enumerable.Range(0, 40).Select(i => new TimedWord("word", 0.5 * i, 0.5 * i + 0.4)).ToList();
        Assert.Equal(9, Flows.Plan(flow, words).Items.Count);
        Assert.True(Flows.Plan(flow, words).End >= words[^1].End);
    }

    [Fact]
    public void Flows_are_checked()
    {
        Assert.Contains(Flows.Problems(new Flow()), p => p.Contains("needs \"stations\""));
        var f = new Flow
        {
            Items = 500, Clock = "week", Colour = "orange-ish",
            Stations =
            {
                new FlowStation { Name = "In", Seconds = 2 },
                new FlowStation { Name = "Cut", Every = 3, Workers = 9 },
                new FlowStation { Name = "cut", Seconds = 1 },
                new FlowStation { Seconds = 1, Colour = "nope" },
            },
            Changes =
            {
                new FlowChange { Station = "Paint", Workers = 2, At = new Moment { Seconds = 3 } },
                new FlowChange { Station = "Cut", At = new Moment { Seconds = 3 } },
                new FlowChange { Station = "In", Workers = 2 },
            },
        };
        var problems = Flows.Problems(f).ToList();
        Assert.Contains(problems, p => p.Contains("station 1 (\"In\") is where items come from: \"every\" is the seconds between them"));
        Assert.Contains(problems, p => p.Contains("station 1 (\"In\") is where items come from: it takes \"every\", not \"seconds\""));
        Assert.Contains(problems, p => p.Contains("station 2 (\"Cut\") needs \"seconds\""));
        Assert.Contains(problems, p => p.Contains("station 2 (\"Cut\"): only the first station takes \"every\""));
        Assert.Contains(problems, p => p.Contains("station 2 (\"Cut\"): \"workers\" is 1 to 6"));
        Assert.Contains(problems, p => p.Contains("two stations are called \"cut\""));
        Assert.Contains(problems, p => p.Contains("station 4 needs a \"name\""));
        Assert.Contains(problems, p => p.Contains("\"nope\" is not a colour"));
        Assert.Contains(problems, p => p.Contains("\"items\" is 1 to 200"));
        Assert.Contains(problems, p => p.Contains("\"clock\" is what one second of the video stands for"));
        Assert.Contains(problems, p => p.Contains("\"orange-ish\" is not a colour"));
        Assert.Contains(problems, p => p.Contains("change 1: \"station\" names one of the stations (In, Cut, cut, )"));
        Assert.Contains(problems, p => p.Contains("change 2 changes nothing"));
        Assert.Contains(problems, p => p.Contains("change 3 needs \"at\""));
        Assert.Contains(problems, p => p.Contains("change 3: the first station changes only \"every\""));
        Assert.Empty(Flows.Problems(Line()));
    }

    private const string Json = """
        { "title": "Flow", "canvas": { "resolution": "HD", "fps": 15, "progressBar": false, "captions": false, "background": "#F3EFE7", "background2": "#E4DED2" },
          "scenes": [ { "kind": "flow", "title": "Where do the orders pile up?", "seconds": 24, "flow": {
            "unit": "orders", "clock": "minute", "items": 10,
            "stations": [ { "name": "Orders", "every": 2 }, { "name": "Payment", "seconds": 1 }, { "name": "Packing", "seconds": 3 } ],
            "changes": [ { "at": 22, "station": "Packing", "workers": 2 } ] } } ] }
        """;

    [Fact]
    public void A_flow_is_written_in_the_composition_checked_and_drawn()
    {
        var c = VideoComposition.FromJson(Json);
        Assert.Empty(c.Validate());
        var again = VideoComposition.FromJson(c.ToJson());
        Assert.Equal(3, again.Scenes[0].Flow!.Stations.Count);
        Assert.Equal(2, again.Scenes[0].Flow!.Changes[0].Workers);
        var empty = VideoComposition.FromJson(Json);
        empty.Scenes[0].Flow = null;
        Assert.Contains(empty.Validate(), p => p.Contains("a flow scene needs \"flow\""));
        var wrong = VideoComposition.FromJson(Json.Replace("\"kind\": \"flow\"", "\"kind\": \"card\""));
        Assert.Contains(wrong.Validate(), p => p.Contains("\"flow\" belongs to flow scenes"));

        var texts = new List<string>();
        int shapes = 0;
        var thread = new Thread(() =>
        {
            var t = new CompositionTimeline(c);
            Assert.NotNull(t.Lesson(0)?.Flow);
            using var r = new CompositionRenderer(t, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>()) { KeepDrawing = true, ReuseRepeats = false, GridPictures = false };
            // While the queue gives Packing away (from 17.6 s): its mark, and the card naming it.
            r.Render(t.Starts[0] + 18.2);
            void Walk(Drawing d)
            {
                if (d is DrawingGroup g) foreach (var child in g.Children) Walk(child);
                else if (d is GeometryDrawing) shapes++;
                else if (d is GlyphRunDrawing { GlyphRun.Characters: { } chars }) texts.Add(new string(chars.ToArray()));
            }
            Walk(r.LastDrawing!);
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        var all = string.Join(" | ", texts);
        foreach (var words in new[] { "Orders", "Payment", "Packing", "20 orders an hour", "30 orders an hour", "Orders done", "Slowest step: Packing" })
            Assert.Contains(words, all);
        Assert.Contains("Bottleneck · 3 waiting", all);
        Assert.True(shapes > 60, $"the floor, belts, machines, items and tags ({shapes} shapes)");
    }

    [Fact]
    public void Station_names_are_read_by_the_spelling_check()
    {
        var c = VideoComposition.FromJson(Json);
        c.Scenes[0].Flow!.Stations[2].Name = "Pack-ing";
        c.Scenes.Add(new Scene { Kind = SceneKind.Card, Title = "Packing is slow", Seconds = 3 });
        Assert.Contains(ContentChecks.Spellings(c), n => n.Text.Contains("\"Pack-ing\" (scene 1)"));
    }
}
