using System.Windows;
using System.Windows.Media;
using ClickTrail.Core.Model;
using ClickTrail.Core.Video;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>
/// What code, memory and layers scenes can do besides: a soft light around marked lines, a design rule over a wrong and
/// a right way, objects that go when nothing points to them, and a request that goes down through the layers.
/// </summary>
public sealed class SceneAdditionsTests
{
    private static T Sta<T>(Func<T> work)
    {
        T result = default!;
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try { result = work(); }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error is not null) throw error;
        return result;
    }

    private static VideoComposition Read(string scene, string canvas = "", int width = 960, int height = 540, string more = "")
    {
        var c = VideoComposition.FromJson($$"""{ "schema": "clicktrail.video.v1", {{more}} "canvas": { "width": {{width}}, "height": {{height}}, "fps": 15, "progressBar": false, "captions": false{{canvas}} }, "scenes": [ {{scene}} ] }""");
        Assert.Empty(c.Unknown);
        Assert.Empty(c.Validate());
        Assert.Equal(c.ToJson(), VideoComposition.FromJson(c.ToJson()).ToJson());
        return c;
    }

    /// <summary>The words drawn at some moments of the first scene, with where each stands and how clearly it is seen.</summary>
    private static List<List<(string Text, Rect Box, double Seen)>> Words(VideoComposition c, Func<CompositionTimeline, double[]> at, double? spoken = null) => Sta(() =>
    {
        var t = spoken is { } s ? new CompositionTimeline(c, new Dictionary<int, double> { [0] = s }) : new CompositionTimeline(c);
        using var r = new CompositionRenderer(t, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>()) { KeepDrawing = true, ReuseRepeats = false, GridPictures = false };
        return at(t).Select(moment =>
        {
            r.Render(t.Starts[0] + moment);
            var found = new List<(string, Rect, double)>();
            void Walk(Drawing d, Matrix place, double seen)
            {
                if (d is DrawingGroup g)
                {
                    var inner = g.Transform is { } move ? move.Value * place : place;
                    foreach (var child in g.Children) Walk(child, inner, seen * g.Opacity);
                }
                else if (d is GlyphRunDrawing { GlyphRun.Characters: { } chars } run) found.Add((new string(chars.ToArray()), Rect.Transform(run.Bounds, place), seen));
            }
            Walk(r.LastDrawing!, Matrix.Identity, 1);
            return found;
        }).ToList();
    });

    private static string All(IEnumerable<(string Text, Rect Box, double Seen)> words) => string.Join(" ", words.Where(w => w.Seen > 0.5).Select(w => w.Text.Trim()));

    // ------------------------------------------------------------------ 283: a soft light around marked lines

    private static string Coded(string more = "") => $$"""
        { "kind": "code", "title": "Sums.cs", "language": "csharp", "transition": "cut", "seconds": 6, "code": "int a = 1;\nint b = 2;\nint c = 3;\nint d = 4;\nint e = 5;\nint f = 6;\nint g = 7;\nint h = 8;",
          "focus": [ { "lines": "1-2", "at": 0.8, "zoom": false }, { "lines": "7-8", "at": 3, "zoom": false } ]{{more}} }
        """;

    /// <summary>The pixels that are lighter in a frame than in another of the same moment: how many, and how far down they are on average (0 to 1).</summary>
    private static (int Count, double Down) Lighter(byte[] with, byte[] without, int width)
    {
        int n = 0;
        double rows = 0;
        for (int i = 0; i < with.Length; i += 4)
            if (with[i + 2] - without[i + 2] > 5) { n++; rows += i / 4 / width; }
        return (n, n == 0 ? 0 : rows / n / (with.Length / 4.0 / width));
    }

    private static byte[][] Frames(VideoComposition c, params double[] at) => Sta(() =>
    {
        var t = new CompositionTimeline(c);
        using var r = new CompositionRenderer(t, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>()) { ReuseRepeats = false, GridPictures = false };
        return at.Select(x => (byte[])r.Render(t.Starts[0] + x).Clone()).ToArray();
    });

    [Fact]
    public void Marked_lines_have_a_soft_light_only_when_it_is_asked_for_and_it_goes_where_they_are()
    {
        var plain = Frames(Read(Coded()), 2, 5);
        var lit = Frames(Read(Coded(), ", \"codeGlow\": true"), 2, 5);
        var (count, down) = Lighter(lit[0], plain[0], 960);
        var (later, further) = Lighter(lit[1], plain[1], 960);
        Assert.True(count > 1500 && later > 1500, $"{count} and {later} pixels are lighter");
        Assert.True(down < 0.5 && further > 0.5, $"first at {down:0.00} of the height, then at {further:0.00}");
        // The scene says it for itself, both ways.
        Assert.Equal(lit[0], Frames(Read(Coded(", \"codeGlow\": true")), 2)[0]);
        Assert.Equal(plain[0], Frames(Read(Coded(", \"codeGlow\": false"), ", \"codeGlow\": true"), 2)[0]);
        // Before a line is marked there is nothing to light.
        Assert.Equal(Frames(Read(Coded()), 0.4)[0], Frames(Read(Coded(), ", \"codeGlow\": true"), 0.4)[0]);
    }

    [Fact]
    public void The_lively_style_brings_the_light_and_other_scenes_have_none()
    {
        Assert.True(Read(Coded(), more: "\"style\": \"lively\",").Canvas.CodeGlow);
        Assert.False(Read(Coded(), more: "\"style\": \"calm\",").Canvas.CodeGlow);
        Assert.False(Read(Coded(), ", \"codeGlow\": false", more: "\"style\": \"lively\",").Canvas.CodeGlow);
        FamilyCheck.Wrong("""{ "kind": "card", "title": "Hello", "codeGlow": true }""", "\"codeGlow\" goes on a code scene");
    }

    // ------------------------------------------------------------------ 437: a design rule over the wrong and the right way

    private static string Ruled(string rule) => $$"""
        { "kind": "code", "title": "Report.cs", "language": "csharp", "transition": "cut", "seconds": 5, "rule": "{{rule}}",
          "wrong": "class Report\n{\n    void Write() { }\n    void Send() { }\n}", "code": "class Report\n{\n    void Write() { }\n}\nclass Sender { }" }
        """;

    [Theory]
    [InlineData("A class has one job", 960, 540)]
    [InlineData("A class has one job", 540, 960)]
    [InlineData("Code that is used should not have to change when a new way of paying comes in beside all of the older ones", 960, 540)]
    [InlineData("Code that is used should not have to change when a new way of paying comes in beside all of the older ones", 540, 960)]
    public void A_rule_stands_over_the_wrong_and_the_right_way_and_is_never_cut(string rule, int width, int height)
    {
        Assert.True(rule.Length <= 110);
        var words = Words(Read(Ruled(rule), width: width, height: height), _ => new[] { 4.0 })[0];
        string all = All(words);
        int found = 0;
        foreach (var word in rule.Split(' ')) { int at = all.IndexOf(word, found, StringComparison.Ordinal); Assert.True(at >= 0, $"\"{word}\" is not in: {all}"); found = at + word.Length; }
        // Its lines are the first that are drawn, and everything else is under them.
        double bottom = 0;
        int k = 0;
        for (string left = string.Concat(rule.Where(c => c != ' ')); left.Length > 0; k++)
        {
            string piece = string.Concat(words[k].Text.Where(c => c != ' '));
            Assert.StartsWith(piece, left, StringComparison.Ordinal);
            left = left[piece.Length..];
            bottom = Math.Max(bottom, words[k].Box.Bottom);
        }
        Assert.Contains("class", string.Concat(words.Skip(k).Select(w => w.Text)));
        Assert.All(words.Skip(k), w => Assert.True(w.Box.Top > bottom, $"\"{w.Text}\" is at {w.Box.Top:0}, the rule ends at {bottom:0}"));
        Assert.All(words, w => Assert.True(w.Box.Left >= 0 && w.Box.Right <= width && w.Box.Bottom <= height, $"\"{w.Text}\" is outside the frame"));
    }

    [Fact]
    public void A_rule_needs_a_wrong_way_and_is_short_and_goes_on_the_cheat_sheet_in_the_search_and_in_the_spelling()
    {
        FamilyCheck.Wrong("""{ "kind": "code", "title": "A.cs", "code": "int a;", "rule": "One job" }""", "\"rule\" goes on a code scene with \"wrong\"");
        FamilyCheck.Wrong("""{ "kind": "card", "title": "Hello", "rule": "One job" }""", "\"rule\" goes on a code scene with \"wrong\"");
        FamilyCheck.Wrong(Ruled(new string('a', 111)), "110 characters at most");

        var c = Read(Ruled("A class has one job.") + ", { \"kind\": \"card\", \"title\": \"Data-base\" }, { \"kind\": \"card\", \"title\": \"My database\" }");
        var code = Handouts.CheatSheet(c).Single(s => s.Heading == "Code").Items;
        Assert.Equal(new[] { "A class has one job: avoid this", "A class has one job: do this" }, code.Select(i => i.Label));

        c.Scenes[0].Rule = "A Data-base has one job";
        c.Scenes[1].Title = "Hello";
        Assert.Contains(ContentChecks.Spellings(c), n => n.Text.Contains("\"Data-base\" (scene 1)") && n.Text.Contains("\"database\" (scene 3)"));

        using var folder = new TempDir();
        File.WriteAllText(Path.Combine(folder.Path, "rule.json"), c.ToJson());
        var hit = Assert.Single(VideoSearch.Find("one job", new[] { folder.Path }));
        Assert.Equal(("rule", 1), (hit.What, hit.Scene));
    }

    // ------------------------------------------------------------------ 441: objects that nothing points to any more

    private static MemoryCell To(string name, string? id) => new() { Name = name, Ref = id ?? "null" };
    private static HeapObject Node(string id, string? next = null) => new() { Id = id, Type = "Node", Fields = { new MemoryCell { Name = "Value", Value = "1" }, To("Next", next) } };
    private static List<MemoryFrame> Frame(string name, params MemoryCell[] variables) => new() { new MemoryFrame { Name = name, Variables = variables.ToList() } };
    private static string[] Left(Scene s) => MemoryState.Of(s).Select(x => string.Join(" ", x.Heap.Select(o => o.Id))).ToArray();
    private static Scene Memory(params SceneStep[] steps) => new() { Kind = SceneKind.Memory, Title = "Memory", FadeUnused = true, Seconds = 6, Steps = steps.ToList() };

    [Fact]
    public void An_object_is_in_use_while_a_variable_or_an_object_in_use_points_to_it()
    {
        // a -> b -> c, d <-> e (a ring), f alone.
        var heap = new List<HeapObject> { Node("a", "b"), Node("b", "c"), Node("c"), Node("d", "e"), Node("e", "d"), Node("f") };
        static string Sorted(IEnumerable<string> ids) => string.Join(" ", ids.Order(StringComparer.Ordinal));
        Assert.Equal("a b c", Sorted(MemoryLife.Used(new[] { To("first", "a") }, heap)));
        Assert.Equal("b c", Sorted(MemoryLife.Used(new[] { To("second", "b"), To("none", null) }, heap)));
        Assert.Equal("d e f", Sorted(MemoryLife.Used(new[] { To("ring", "e"), To("other", "f"), new MemoryCell { Name = "n", Value = "a" } }, heap)));
        Assert.Empty(MemoryLife.Used(Array.Empty<MemoryCell>(), heap));
        // A name of nothing on the heap is no use to anybody.
        Assert.Empty(MemoryLife.Used(new[] { To("gone", "z") }, heap));
    }

    [Fact]
    public void An_object_goes_with_the_last_reference_to_it_and_takes_what_only_it_held()
    {
        // first -> a -> b; last -> b. first is let go, and then last.
        var s = Memory(
            new SceneStep { Stack = Frame("Main", To("first", "a"), To("last", "b")), Heap = new() { Node("a", "b"), Node("b") } },
            new SceneStep { Stack = Frame("Main", To("first", null), To("last", "b")) },
            new SceneStep { Stack = Frame("Main", To("first", null), To("last", null)) });
        Assert.Equal(new[] { "a b", "b", "" }, Left(s));
        // The same without "last": both go at once.
        s.Steps[0].Stack = Frame("Main", To("first", "a"));
        s.Steps[1].Stack = Frame("Main", To("first", null));
        s.Steps[2].Stack = null;
        Assert.Equal(new[] { "a b", "", "" }, Left(s));
        // Not asked for, everything stays until a step leaves it out.
        s.FadeUnused = false;
        Assert.Equal(new[] { "a b", "a b", "a b" }, Left(s));
    }

    [Fact]
    public void A_method_that_returns_lets_go_of_its_objects_a_ring_does_not_keep_itself_and_a_static_field_does()
    {
        // Two objects that point to each other, held only by a method's variable.
        var ring = Memory(
            new SceneStep { Stack = new() { new MemoryFrame { Name = "Main" }, new MemoryFrame { Name = "Work", Variables = { To("pair", "a") } } }, Heap = new() { Node("a", "b"), Node("b", "a") } },
            new SceneStep { Stack = Frame("Main") });
        Assert.Equal(new[] { "a b", "" }, Left(ring));
        // A static field keeps one of them, and so both.
        ring.Steps[0].Statics = new() { To("kept", "b") };
        Assert.Equal(new[] { "a b", "a b" }, Left(ring));
        // Until it is emptied.
        ring.Steps.Add(new SceneStep { Statics = new() { To("kept", null) } });
        Assert.Equal(new[] { "a b", "a b", "" }, Left(ring));
    }

    [Fact]
    public void A_new_object_is_seen_in_its_own_step_and_one_that_is_gone_stays_gone()
    {
        // new Node(); with nothing to hold it: seen in step 1, gone in step 2. A step that lists it again does not bring it back.
        var s = Memory(
            new SceneStep { Stack = Frame("Main"), Heap = new() { Node("a") } },
            new SceneStep { Note = "It is not needed" },
            new SceneStep { Heap = new() { Node("a"), Node("b") } });
        Assert.Equal(new[] { "a", "", "b" }, Left(s));
        // What a new object points to is in use as long as it is.
        s.Steps[0].Heap = new() { Node("a", "c"), Node("c") };
        Assert.Equal(new[] { "a c", "", "b" }, Left(s));

        // Pointing at what is gone is a mistake, and the author is told when it went.
        s.Steps[2].Stack = Frame("Main", To("again", "a"));
        var problems = new VideoComposition { Scenes = { s } }.Validate().ToList();
        Assert.Contains("Scene 1: step 3: \"again\" refers to \"a\", which is not on the heap in this step: nothing pointed to it in step 2, so it is gone (\"fadeUnused\"). Keep a reference to it, or make a new object.", problems);
        s.FadeUnused = false;
        Assert.Empty(new VideoComposition { Scenes = { s } }.Validate());
        FamilyCheck.Wrong("""{ "kind": "card", "title": "Hello", "fadeUnused": true }""", "\"fadeUnused\" goes on a memory scene");
    }

    [Fact]
    public void An_unused_object_is_marked_and_then_fades_and_there_is_time_for_it()
    {
        const string scene = """
            { "kind": "memory", "title": "Let it go", "transition": "cut", "seconds": 2, "fadeUnused": true, "steps": [
              { "at": 0.5, "stack": [ { "name": "Main", "variables": [ { "name": "box", "ref": "b1" } ] } ], "heap": [ { "id": "b1", "type": "Box", "fields": [ { "name": "Size", "value": "77" } ] } ] },
              { "at": 2, "stack": [ { "name": "Main", "variables": [ { "name": "box", "ref": "null" } ] } ] } ] }
            """;
        var c = Read(scene);
        var timeline = new CompositionTimeline(c);
        double gone = timeline.Lesson(0)!.Steps[1];
        Assert.Equal(2, gone, 3);
        Assert.True(timeline.Lengths[0] >= gone + MemoryLife.MarkSeconds + MemoryLife.FadeSeconds, $"the scene is {timeline.Lengths[0]:0.0} s long");
        var seen = Words(c, _ => new[] { 1.5, gone + 0.6, gone + MemoryLife.MarkSeconds - 0.1, gone + MemoryLife.MarkSeconds + MemoryLife.FadeSeconds + 0.1 }).Select(All).ToArray();
        Assert.DoesNotContain("unused", seen[0]);
        foreach (int k in new[] { 1, 2 }) { Assert.Contains("unused", seen[k]); Assert.Contains("77", seen[k]); }
        Assert.DoesNotContain("unused", seen[3]);
        Assert.DoesNotContain("77", seen[3]);
        // Without being asked, it stays as it was.
        var kept = Words(Read(scene.Replace("\"fadeUnused\": true, ", "")), _ => new[] { gone + 0.6, gone + 1.1 }).Select(All).ToArray();
        Assert.All(kept, w => { Assert.Contains("77", w); Assert.DoesNotContain("unused", w); });
        // When the next step comes soon, it is marked for less, so that it is gone by then.
        Assert.Equal(1.3, MemoryLife.Marked(new[] { 1.0, 5.0 }, 0), 6);
        Assert.Equal(0.8, MemoryLife.Marked(new[] { 1.0, 2.5 }, 0), 6);
        Assert.Equal(0, MemoryLife.Marked(new[] { 1.0, 1.4 }, 0), 6);
    }

    // ------------------------------------------------------------------ 443: a request down through the layers and its answer up

    private static LayerStack App(string? to = null, params string[] names) => new()
    {
        Items = (names.Length > 0 ? names : new[] { "Screens", "Logic", "Data" }).Select(n => new StackLayer { Name = n }).ToList(),
        Request = new LayerRequest { Text = "Show my orders", Answer = "3 orders", To = to },
    };

    private static string Way(LayerTimes t) => string.Join(" ", t.Request!.Stops.Select(x => (x.Layer < 0 ? "top" : (x.Layer + 1).ToString(System.Globalization.CultureInfo.InvariantCulture)) + (x.Answer ? "^" : "v")));

    [Fact]
    public void A_request_stops_at_every_layer_down_to_the_one_that_answers_and_comes_back_the_same_way()
    {
        var t = Layered.Plan(App(), Array.Empty<TimedWord>());
        Assert.Equal("topv 1v 2v 3v 3^ 2^ 1^ top^", Way(t));
        // It sets off when every layer has been pointed out, and the scene waits for its answer.
        Assert.True(t.Request!.Start >= t.Shown[^1] + LayerTimes.ShowSeconds);
        Assert.True(t.End >= t.Request.Done);
        for (int k = 1; k < t.Request.Stops.Count; k++) Assert.True(t.Request.Stops[k].From >= t.Request.Stops[k - 1].To - 1e-9, $"stop {k + 1}");

        // A layer in the middle can answer (a cache): those under it are not asked.
        Assert.Equal("topv 1v 2v 2^ 1^ top^", Way(Layered.Plan(App(" logic "), Array.Empty<TimedWord>())));
        Assert.Equal("topv 1v 1^ top^", Way(Layered.Plan(App(null, "Only"), Array.Empty<TimedWord>())));
        // Nine layers do not take three times as long as three.
        double three = LayerRequestTimes.Seconds(App()), nine = LayerRequestTimes.Seconds(App(null, Enumerable.Range(1, 9).Select(k => $"L{k}").ToArray()));
        Assert.True(nine < three * 1.8, $"{three:0.0} s and {nine:0.0} s");
        Assert.Null(Layered.Plan(new LayerStack { Items = App().Items }, Array.Empty<TimedWord>()).Request);
    }

    [Fact]
    public void It_is_where_its_stops_say_and_the_layer_it_is_at_is_lit()
    {
        var t = Layered.Plan(App(), Array.Empty<TimedWord>());
        var r = t.Request!;
        Assert.Equal(0, r.At(r.Start - 0.01).Shown);
        Assert.Equal((-1.0, 1.0), r.At(r.Start + 0.5));
        foreach (var stop in r.Stops.Where(x => x.Layer >= 0))
        {
            double middle = (stop.From + stop.To) / 2;
            Assert.Equal(stop.Layer, r.At(middle).Place, 6);
            Assert.Equal((stop.Layer, 1.0), (t.Lit(middle).Layer, Math.Round(t.Lit(middle).Amount, 6)));
        }
        // Between two layers it is on its way, and neither is lit.
        double between = (r.Stops[1].To + r.Stops[2].From) / 2;
        Assert.InRange(r.At(between).Place, 0.3, 0.7);
        Assert.Equal(-1, t.Lit(between).Layer);
        // The last layer stays lit from the question to the answer.
        Assert.Equal((2, 1.0), (t.Lit(r.Turns).Layer, Math.Round(t.Lit(r.Turns).Amount, 6)));
        Assert.Equal((-1.0, 1.0), r.At(t.End));
        Assert.Equal(-1, t.Lit(t.End).Layer);
    }

    [Fact]
    public void It_goes_and_comes_back_at_the_words_that_say_so_and_the_stack_closes_after_it()
    {
        var words = new List<TimedWord>();
        double start = 0.5;
        foreach (var w in "Here are three layers one under the other as you can see and now a person asks for the orders which takes some time and then the answer comes up at last and it closes".Split(' ')) { words.Add(new TimedWord(w, start, start + 0.3)); start += 0.4; }
        double At(string word) => LessonSchedule.WordTime(words, word)!.Value;
        var stack = App();
        stack.Request!.At = new Moment { Word = "asks" };
        stack.Request.Back = new Moment { Word = "answer" };
        stack.Together = new Moment { Word = "closes" };
        var t = Layered.Plan(stack, words);
        // The layers are pointed out before it goes.
        Assert.True(t.Shown[^1] + LayerTimes.ShowSeconds <= At("asks"), $"the last is shown at {t.Shown[^1]:0.0}, it asks at {At("asks"):0.0}");
        Assert.Equal(At("asks"), t.Request!.Start, 6);
        // The answer sets off up as the word is said.
        Assert.Equal(At("answer"), t.Request.Stops.First(x => x.Answer).To, 6);
        Assert.True(t.Together >= t.Request.Done && t.Together >= At("closes"));
        Assert.True(t.End >= t.Together + LayerTimes.LiftSeconds);
        // Said right after the question, the answer comes as soon as it can: the way down takes half its time, no less.
        double usual = Layered.Plan(App(), Array.Empty<TimedWord>()).Request!.Stops is var s ? s.First(x => x.Answer).To - s[0].From : 0;
        stack.Request.Back = new Moment { Word = "orders" };
        var hurried = Layered.Plan(stack, words).Request!;
        Assert.Equal(usual / 2, hurried.Stops.First(x => x.Answer).To - hurried.Start, 6);
        // Without a moment of its own it is done about when the narration is.
        stack.Request.At = stack.Request.Back = stack.Together = null;
        Assert.InRange(Layered.Plan(stack, words).Request!.Done, words[^1].End - 1.5, words[^1].End + 1.5);
    }

    [Fact]
    public void A_request_is_checked_and_its_words_are_read_for_spelling()
    {
        static string Layers(string request) => $$"""{ "kind": "layers", "title": "App", "layers": { "items": [ { "name": "Screens" }, { "name": "Cache" }, { "name": "Data" } ], "request": {{request}} } }""";
        FamilyCheck.Wrong(Layers("""{ "answer": "3 orders" }"""), "\"request\" needs a \"text\"");
        FamilyCheck.Wrong(Layers("""{ "text": "Show my orders" }"""), "\"request\" needs an \"answer\"");
        FamilyCheck.Wrong(Layers("""{ "text": "Show me every single order of all the years", "answer": "3 orders" }"""), "its \"text\" is up to 36 characters");
        FamilyCheck.Wrong(Layers("""{ "text": "Show my orders", "answer": "3 orders", "to": "Cach" }"""), "there is no layer \"Cach\" to answer it; did you mean \"Cache\"?");
        FamilyCheck.Wrong(Layers("""{ "text": "Show my orders", "answer": "3 orders", "to": "Kitchen" }"""), "\"to\" is one of \"Screens\", \"Cache\", \"Data\"");
        FamilyCheck.Wrong(Layers("""{ "text": "Show my orders", "answer": "3 orders", "at": -2 }"""), "the request's \"at\"");
        Assert.Empty(FamilyCheck.Problems(Layers("""{ "text": "Show my orders", "answer": "3 orders", "to": "cache", "at": 9, "back": 14 }""")));

        var c = Read(Layers("""{ "text": "Read the Data-base", "answer": "3 orders" }""") + ", { \"kind\": \"card\", \"title\": \"My database\" }");
        Assert.Contains(ContentChecks.Spellings(c), n => n.Text.Contains("\"Data-base\" (scene 1)") && n.Text.Contains("\"database\" (scene 2)"));
    }

    [Theory]
    [InlineData(960, 540, "right")]
    [InlineData(960, 540, "left")]
    [InlineData(540, 540, "right")]
    [InlineData(540, 676, "right")]
    [InlineData(540, 960, "left")]
    public void It_is_seen_going_down_and_its_answer_coming_up_beside_the_names(int width, int height, string side)
    {
        var c = Read($$"""
            { "kind": "layers", "title": "The layers of a program", "transition": "cut", "seconds": 4, "layers": { "side": "{{side}}", "shape": [1.6, 1],
              "items": [ { "name": "Screens", "note": "What people see" }, { "name": "Logic", "note": "The rules" }, { "name": "Data", "note": "What is kept" } ],
              "request": { "text": "Show my orders", "answer": "Three orders" } } }
            """, width: width, height: height);
        LayerRequestTimes way = null!;
        double end = 0;
        var seen = Words(c, t =>
        {
            way = t.Lesson(0)!.Layers!.Request!;
            end = t.Lengths[0];
            return way.Stops.Select(x => x.Layer < 0 && x.Answer ? way.Done - 0.1 : Math.Min((x.From + x.To) / 2 + (x.Layer == 2 && x.Answer ? 0.3 : 0), x.To - 0.01)).ToArray();
        });
        Assert.True(end >= way.Done, $"the scene is {end:0.0} s long, the answer is back at {way.Done:0.0} s");
        // "Show my orders" may stand on two lines: its first word is enough to know where it is.
        static double? Row(List<(string Text, Rect Box, double Seen)> words, string start) =>
            words.Where(w => w.Seen > 0.5 && w.Text.StartsWith(start, StringComparison.Ordinal)).Select(w => (double?)w.Box.Top).FirstOrDefault();
        bool above = height > width;
        for (int k = 0; k < way.Stops.Count; k++)
        {
            bool asks = Row(seen[k], "Show") is not null, answers = Row(seen[k], "Three") is not null;
            // Above the stack the question stays, and the answer is written under it at the end; beside it, one or the other.
            Assert.True(above ? asks && answers == (k == way.Stops.Count - 1) : asks != answers && answers == way.Stops[k].Answer, $"stop {k + 1}: {All(seen[k])}");
        }
        if (!above)
        {
            var rows = seen.Select((w, k) => Row(w, way.Stops[k].Answer ? "Three" : "Show")!.Value).ToArray();
            Assert.True(rows[0] < rows[1] && rows[1] < rows[2] && rows[2] < rows[3], "it goes down: " + string.Join(" ", rows.Select(r => $"{r:0}")));
            Assert.True(rows[4] > rows[5] && rows[5] > rows[6] && rows[6] > rows[7], "it comes up: " + string.Join(" ", rows.Select(r => $"{r:0}")));
        }
        // Nothing is over anything else, and nothing is outside the frame.
        for (int k = 0; k < seen.Count; k++)
        {
            var words = seen[k].Where(w => w.Seen > 0.5 && w.Text.Trim().Length > 0 && !w.Box.IsEmpty).ToList();
            var sign = words.Where(w => w.Text.StartsWith("Show", StringComparison.Ordinal) || w.Text.StartsWith("Three", StringComparison.Ordinal)).ToList();
            Assert.All(sign, w => Assert.True(w.Box.Left >= 0 && w.Box.Right <= width && w.Box.Top >= 0 && w.Box.Bottom <= height, $"\"{w.Text}\" is outside the frame"));
            foreach (var one in sign)
                foreach (var other in words.Where(w => w != one))
                    Assert.False(one.Box.IntersectsWith(other.Box), $"stop {k + 1}: \"{one.Text}\" is over \"{other.Text}\"");
        }
    }
}
