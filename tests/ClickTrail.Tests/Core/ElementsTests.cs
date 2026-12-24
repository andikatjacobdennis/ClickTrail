using ClickTrail.Core.Video;
using Xunit;

namespace ClickTrail.Tests.Core;

/// <summary>Things drawn on a scene and how they move: how they are written, when they come, and where they are at each moment.</summary>
public sealed class ElementsTests : IDisposable
{
    private readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    private static VideoComposition Read(string scenes, string more = "") =>
        VideoComposition.FromJson($$"""{ "schema": "clicktrail.video.v1", "canvas": { "resolution": "HD", "fps": 30 }{{more}}, "scenes": [ {{scenes}} ] }""");

    private static ElementPlan Plan(string scene, double spoken = 0)
    {
        var c = Read(scene);
        Assert.Empty(c.Validate());
        return new CompositionTimeline(c, spoken > 0 ? new Dictionary<int, double> { [0] = spoken } : null).Elements(0)!;
    }

    // ------------------------------------------------------------------ easings, paths and formulas

    [Theory]
    [MemberData(nameof(EaseNames))]
    public void Every_easing_starts_where_it_is_and_ends_where_it_goes(string name)
    {
        var e = new Ease { Name = name };
        Assert.Null(e.Problem());
        Assert.Equal(0, e.At(0), 6);
        Assert.Equal(1, e.At(1), 3);
        Assert.All(Enumerable.Range(0, 101), i => Assert.InRange(e.At(i / 100.0), -0.6, 1.8));
    }

    public static TheoryData<string> EaseNames() => new(Ease.Names);

    [Fact]
    public void A_curve_of_your_own_goes_through_the_middle_it_describes()
    {
        var even = new Ease { Curve = new[] { 0.0, 0, 1, 1 } };
        Assert.Equal(0.5, even.At(0.5), 2);
        var late = new Ease { Curve = new[] { 0.9, 0, 1, 0.1 } };
        Assert.InRange(late.At(0.5), 0, 0.2);
        Assert.NotNull(new Ease { Curve = new[] { 1.5, 0, 1, 1 } }.Problem());
        Assert.NotNull(new Ease { Name = "wobbly" }.Problem());
    }

    [Fact]
    public void A_smooth_path_goes_through_every_point_at_a_steady_speed()
    {
        var path = new SmoothPath(new[] { (0.1, 0.5), (0.4, 0.2), (0.6, 0.8), (0.9, 0.5) });
        Assert.Equal((0.1, 0.5), path.At(0));
        Assert.Equal(0.9, path.At(1).X, 6);
        foreach (var p in new[] { (0.4, 0.2), (0.6, 0.8) })
            Assert.Contains(Enumerable.Range(0, 401).Select(i => path.At(i / 400.0)), q => Math.Abs(q.X - p.Item1) < 0.01 && Math.Abs(q.Y - p.Item2) < 0.01);
        var steps = Enumerable.Range(0, 100).Select(i => (A: path.At(i / 100.0), B: path.At((i + 1) / 100.0))).Select(x => Math.Sqrt(Math.Pow(x.B.X - x.A.X, 2) + Math.Pow(x.B.Y - x.A.Y, 2))).ToList();
        Assert.InRange(steps.Max() / steps.Min(), 1, 1.25);
    }

    [Theory]
    [InlineData("1 + 2 * 3", 7)]
    [InlineData("(1 + 2) * -3", -9)]
    [InlineData("sin(0) + max(2, 5) - min(4, 1)", 4)]
    [InlineData("t * 10", 5)]
    [InlineData("a.x + 0.1", 0.35)]
    public void A_formula_is_worked_out(string text, double expected)
    {
        var f = ValueFormula.Read(text, out var problem);
        Assert.Null(problem);
        Assert.Equal(expected, f!.At(n => n switch { "t" => 0.5, "a.x" => 0.25, _ => 0 }), 9);
    }

    [Theory]
    [InlineData("1 +")]
    [InlineData("open(1)")]
    [InlineData("2 2")]
    [InlineData("(1")]
    public void A_formula_that_cannot_be_read_says_so(string text)
    {
        Assert.Null(ValueFormula.Read(text, out var problem));
        Assert.False(string.IsNullOrWhiteSpace(problem));
    }

    // ------------------------------------------------------------------ writing and reading

    [Fact]
    public void Elements_are_written_as_they_were_read()
    {
        const string scene = """
            { "kind": "card", "seconds": 4, "elements": [
              { "id": "a", "type": "text", "text": "Hello there", "enter": "rise letters", "moves": [ { "at": "there", "x": 0.7, "ease": "back" }, { "at": 2, "path": [[0.2, 0.2], [0.5, 0.8]], "ease": [0.2, 0, 0, 1] } ] },
              { "type": "badge", "text": "1", "with": "a", "x": 0.1, "lag": 0.1, "origin": "top-left", "drift": { "x": 0.01 }, "follow": [ { "sound": "music", "scale": 0.2 } ], "formulas": { "y": "sin(t)" } },
              { "type": "image", "clip": "c.mp4", "play": { "speed": 0.5, "play": "loop" }, "mask": { "shape": "circle", "soft": 0.2 }, "enter": { "kind": "pop", "seconds": 0.3, "ease": { "settle": 0.6 } } } ],
              "camera": { "push": 0.05, "jolts": [ { "at": 1 } ] }, "markers": [ { "name": "drop", "at": "there" } ], "hitStops": [ { "at": { "marker": "drop", "after": 0.2 } } ],
              "timeCurve": [[0, 0], [2, 1], [4, 4]], "celebrate": "tick" }
            """;
        var once = Read(scene).ToJson();
        var twice = VideoComposition.FromJson(once).ToJson();
        Assert.Equal(once, twice);
        var s = VideoComposition.FromJson(once).Scenes[0];
        Assert.Equal("rise", s.Elements![0].Enter!.Kind);
        Assert.Equal(PieceBy.Letter, s.Elements[0].Enter!.By);
        Assert.Equal(new[] { 0.2, 0, 0, 1 }, s.Elements[0].Moves![1].Ease!.Curve);
        Assert.Equal(0.6, s.Elements[2].Enter!.Ease!.Settle);
        Assert.Equal((0.0, 0.0), (s.Elements[1].Origin!.X, s.Elements[1].Origin!.Y));
    }

    [Theory]
    [InlineData("""{ "type": "text" }""", "text")]
    [InlineData("""{ "type": "badge", "text": "1", "with": "nobody" }""", "nobody")]
    [InlineData("""{ "type": "icon", "icon": "tikc" }""", "tick")]
    [InlineData("""{ "type": "text", "text": "x", "enter": "explode" }""", "explode")]
    [InlineData("""{ "type": "text", "text": "x", "color": "reddish" }""", "color")]
    [InlineData("""{ "type": "shape", "shape": "arrow", "x": 0.1, "y": 0.1 }""", "toX")]
    [InlineData("""{ "type": "counter" }""", "value")]
    [InlineData("""{ "type": "text", "text": "x", "formulas": { "x": "open(3)" } }""", "open")]
    [InlineData("""{ "type": "adjust", "effect": "wibble" }""", "wibble")]
    [InlineData("""{ "type": "bubble", "text": "x", "track": { "on": "film" } }""", "film")]
    [InlineData("""{ "type": "particles", "particles": { "kind": "hail" } }""", "hail")]
    [InlineData("""{ "type": "bodies", "bodies": { "kind": "cats" } }""", "cats")]
    [InlineData("""{ "type": "image", "clip": "c.mp4", "play": { "speed": 0 } }""", "speed")]
    public void What_is_missing_or_unknown_is_said(string element, string mentions)
    {
        var problems = Read($$"""{ "kind": "card", "seconds": 3, "elements": [ {{element}} ] }""").Validate().ToList();
        Assert.Contains(problems, p => p.Contains(mentions, StringComparison.OrdinalIgnoreCase));
    }

    // ------------------------------------------------------------------ when things happen

    [Fact]
    public void Things_come_on_their_words_and_moments_can_hang_on_a_marker()
    {
        var plan = Plan("""
            { "kind": "card", "seconds": 8, "narration": "First the array then the list", "markers": [ { "name": "drop", "at": "list" } ], "elements": [
              { "id": "a", "type": "text", "text": "Array", "at": "array" },
              { "id": "l", "type": "text", "text": "Then", "at": "list" },
              { "id": "b", "type": "text", "text": "List", "at": { "marker": "drop", "after": 0.5 }, "until": 6 },
              { "id": "o", "type": "text", "text": "Before", "at": { "marker": "drop", "after": -0.2 } } ] }
            """, spoken: 3);
        double array = plan.Find("a")!.Start, list = plan.Find("l")!.Start;
        Assert.InRange(array, 0.6, 1.8);
        Assert.InRange(list, array + 0.5, 3.4);
        Assert.Equal(list + 0.5, plan.Find("b")!.Start, 3);
        Assert.Equal(list - 0.2, plan.Find("o")!.Start, 3);
        Assert.Equal(6, plan.Find("b")!.End, 3);
        Assert.True(double.IsPositiveInfinity(plan.Find("a")!.End));
    }

    [Fact]
    public void Moves_run_one_after_another_and_by_adds_to_where_it_is()
    {
        var plan = Plan("""
            { "kind": "card", "seconds": 8, "elements": [ { "id": "a", "type": "badge", "text": "1", "x": 0.2, "y": 0.5, "enter": "none", "moves": [
              { "at": 1, "seconds": 1, "x": 0.6, "ease": "line" }, { "at": 3, "seconds": 1, "x": 0.1, "by": true, "ease": "line" }, { "at": 5, "seconds": 0.5, "x": 0.9, "back": true, "ease": "line" } ] } ] }
            """);
        var m = plan.Find("a")!.Motion;
        Assert.Equal(0.2, m.At(0.5).X, 6);
        Assert.Equal(0.4, m.At(1.5).X, 6);
        Assert.Equal(0.6, m.At(2.5).X, 6);
        Assert.Equal(0.7, m.At(4.5).X, 6);
        Assert.Equal(0.9, m.At(5.5).X, 3);
        Assert.Equal(0.7, m.At(7).X, 6);
    }

    [Fact]
    public void A_spring_goes_past_its_place_and_settles_there()
    {
        var plan = Plan("""{ "kind": "card", "seconds": 6, "elements": [ { "id": "a", "type": "badge", "text": "1", "x": 0.2, "enter": "none", "moves": [ { "at": 1, "x": 0.6, "ease": "spring" } ] } ] }""");
        var m = plan.Find("a")!.Motion;
        Assert.True(Enumerable.Range(0, 100).Max(i => m.At(1 + i / 60.0).X) > 0.605);
        Assert.Equal(0.6, m.At(5).X, 4);
    }

    // ------------------------------------------------------------------ things with weight

    [Theory]
    [InlineData("blocks")]
    [InlineData("balls")]
    [InlineData("mixed")]
    public void Falling_things_come_to_rest_on_the_floor_the_same_way_in_every_run(string kind)
    {
        var settings = new BodySettings { Kind = kind, Count = 12, Floor = 0.86, Bounce = 0.3 };
        BodyWorld New()
        {
            var shapes = Enumerable.Range(0, 12).Select(i => new BodyShape(0.08, 0.08, kind == "balls" || kind == "mixed" && i % 2 == 0)).ToList();
            return new BodyWorld(shapes, shapes.Select((_, i) => (0.6 + 0.05 * (i % 4), -0.1 - 0.02 * i, 0.1 * i, i * 0.09)).ToList(), settings, 0.2, 1.4);
        }
        var (a, b) = (New(), New());
        // Asked for in another order, the answer is the same: drawers work on different frames at once.
        var late = a.At(9);
        _ = b.At(2); _ = b.At(5);
        Assert.Equal(late, b.At(9));
        Assert.Equal(a.At(1.5), b.At(1.5));
        Assert.All(late, p => Assert.InRange(p.Y, 0.2, 0.86 - 0.04 + 0.012));
        Assert.All(late, p => Assert.InRange(p.X, 0.2, 1.4));
        // Nothing is inside another: middles are at least about a side apart.
        for (int i = 0; i < late.Length; i++)
            for (int j = i + 1; j < late.Length; j++)
                Assert.True(Math.Sqrt(Math.Pow(late[i].X - late[j].X, 2) + Math.Pow(late[i].Y - late[j].Y, 2)) > 0.07, $"{i} and {j} are inside each other");
        var after = a.At(9.5);
        Assert.All(Enumerable.Range(0, 12), i => Assert.InRange(Math.Abs(after[i].X - late[i].X) + Math.Abs(after[i].Y - late[i].Y), 0, 0.004));
    }

    [Fact]
    public void A_rope_hangs_down_and_is_the_same_each_time_it_is_asked_for()
    {
        var (a, b) = (new RopeWorld(0.5, 0.1, null, 0.5, 0, 1), new RopeWorld(0.5, 0.1, null, 0.5, 0, 1));
        var end = a.At(12);
        _ = b.At(3);
        Assert.Equal(end, b.At(12));
        Assert.Equal((0.5, 0.1), end[0]);
        Assert.InRange(end[^1].Y, 0.55, 0.65);
        Assert.InRange(end[^1].X, 0.45, 0.55);
    }

    [Theory]
    [MemberData(nameof(ParticleKinds))]
    public void Particles_are_the_same_whatever_was_drawn_before(string kind)
    {
        var s = ParticleMotion.Full(new ParticleSettings { Kind = kind });
        var once = ParticleMotion.At(s, 0.7, 1.78, 1);
        _ = ParticleMotion.At(s, 2.5, 1.78, 1);
        Assert.NotEmpty(once);
        Assert.Equal(once, ParticleMotion.At(s, 0.7, 1.78, 1));
        Assert.All(once, p => Assert.True(double.IsFinite(p.X + p.Y + p.Size + p.Turn + p.Opacity) && p.Opacity is >= 0 and <= 1));
        Assert.NotEqual(once, ParticleMotion.At(ParticleMotion.Full(new ParticleSettings { Kind = kind, Seed = 7 }), 0.7, 1.78, 1));
    }

    public static TheoryData<string> ParticleKinds() => new(ParticleSettings.Kinds);

    // ------------------------------------------------------------------ clips

    [Theory]
    // clip: 2 seconds at 30 pictures a second
    [InlineData("once", 1, 0, 0)]
    [InlineData("once", 1, 1, 30)]
    [InlineData("once", 1, 9, 59)]          // past its end: the last picture stays
    [InlineData("once", 2, 0.5, 30)]
    [InlineData("loop", 1, 2.5, 15)]
    [InlineData("reverse", 1, 0, 59)]
    [InlineData("reverse", 1, 1, 29)]
    [InlineData("back-and-forth", 1, 1, 30)]
    [InlineData("back-and-forth", 1, 2, 58)]
    [InlineData("hold", 1, 5, 0)]
    public void The_right_picture_of_a_clip_is_shown(string play, double speed, double age, int picture) =>
        Assert.Equal(picture, new ClipPlay { Play = play, Speed = speed }.At(age, 2, 30).Picture);

    [Fact]
    public void Slowed_down_a_clip_shows_the_moments_between_its_pictures()
    {
        var slow = new ClipPlay { Speed = 0.25, From = 1 };
        Assert.Equal((30, 0), slow.At(0, 2, 30));
        Assert.Equal((30, 0.5), slow.At(2 / 30.0, 2, 30));
        Assert.Equal(0, new ClipPlay { Speed = 0.25, Between = false }.At(2 / 30.0, 2, 30).Between);
        // On twos: every second drawing is held.
        var held = new ClipPlay { Hold = 2 };
        Assert.Equal(held.At(0.00, 2, 24).Picture, held.At(0.05, 2, 24).Picture);
        Assert.NotEqual(held.At(0.00, 2, 24).Picture, held.At(0.09, 2, 24).Picture);
    }

    [Fact]
    public void A_clip_brings_its_own_sound_at_its_speed_and_strength()
    {
        const int rate = 24_000;
        var own = Enumerable.Range(0, rate * 2).Select(i => (float)(0.5 * Math.Sin(2 * Math.PI * 440 * i / rate))).ToArray();
        Assert.Null(new ClipPlay { Play = "reverse" }.Sound(own, rate, 2));      // backward it would make no sense
        var played = new ClipPlay().Sound(own, rate, 1.5)!;
        Assert.InRange(played.Length, rate * 1.4, rate * 1.6);
        Assert.InRange(played.Skip(rate / 4).Take(rate).Max(), 0.45, 0.55);
        Assert.InRange(played[0], -0.01, 0.01);                                  // no click where it starts
        var looped = new ClipPlay { Play = "loop" }.Sound(own, rate, 5)!;
        Assert.InRange(looped.Length, rate * 4.9, rate * 5.1);
        Assert.True(looped.Skip(rate * 4).Take(rate / 2).Max() > 0.4);
        // At half the speed it lasts twice as long and sounds an octave lower.
        var slow = new ClipPlay { Speed = 0.5 }.Sound(own, rate, 9)!;
        Assert.InRange(slow.Length, rate * 3.9, rate * 4.1);
        int Crossings(float[] v) => v.Skip(rate / 2).Take(rate).Zip(v.Skip(rate / 2 + 1).Take(rate)).Count(p => p.First < 0 && p.Second >= 0);
        Assert.InRange(Crossings(slow), 215, 225);
        Assert.InRange(Crossings(played.Concat(new float[rate]).ToArray()), 435, 445);
    }

    // ------------------------------------------------------------------ time, hit-stops and blocks

    [Fact]
    public void A_time_curve_can_hold_the_action_and_go_back()
    {
        var c = Read("""{ "kind": "card", "title": "One", "seconds": 6, "timeCurve": [[0, 0], [2, 2], [3, 2], [5, 0.5]] }""");
        Assert.Empty(c.Validate());
        var t = new CompositionTimeline(c);
        Assert.Equal(0, t.ActionTime(0, 0), 3);
        Assert.Equal(2, t.ActionTime(0, 2.5), 3);
        Assert.Equal(0.5, t.ActionTime(0, 5), 3);
        Assert.InRange(t.ActionTime(0, 4), 0.6, 1.9);
        // What happens at 1 second of the action is seen the first time it is passed.
        double seen = t.SeenTime(0, 1);
        Assert.InRange(seen, 0.7, 1.3);
        Assert.Equal(1, t.ActionTime(0, seen), 1);
        Assert.Contains(Read("""{ "kind": "card", "title": "One", "seconds": 6, "timeCurve": [[0, 0], [2, 2]], "freezes": [ { "at": 1, "seconds": 1 } ] }""").Validate(), p => p.Contains("timeCurve"));
        Assert.Contains(Read("""{ "kind": "card", "title": "One", "seconds": 6, "timeCurve": [[0, 0], [2, 2], [1, 3]] }""").Validate(), p => p.Contains("timeCurve"));
    }

    [Fact]
    public void A_hit_stop_holds_the_picture_and_then_catches_up()
    {
        var hits = new[] { (At: 2.0, Seconds: 0.2) };
        Assert.Equal(1.9, HitStops.Held(hits, 1.9), 6);
        Assert.Equal(2, HitStops.Held(hits, 2.1), 6);
        Assert.InRange(HitStops.Held(hits, 2.3), 2.05, 2.25);
        Assert.Equal(3, HitStops.Held(hits, 3), 6);                              // nothing after it is late
        double before = 0;
        for (double x = 0; x < 4; x += 0.01) { double at = HitStops.Held(hits, x); Assert.True(at >= before - 1e-9); before = at; }
        var many = string.Join(",", Enumerable.Range(1, 6).Select(i => $$"""{ "at": {{i}} }"""));
        Assert.Contains(Read($$"""{ "kind": "card", "title": "One", "seconds": 9, "hitStops": [ {{many}} ] }""").Validate(), p => p.Contains("hit-stop"));
    }

    private string Write(string name, string json)
    {
        var path = Path.Combine(_dir.Path, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, json);
        return path;
    }

    [Fact]
    public void A_shared_block_puts_its_scenes_in_the_place_that_uses_it()
    {
        Write("parts/intro.json", """
            { "schema": "clicktrail.video.v1", "terms": [ { "term": "Heap", "meaning": "a place" } ], "voice": { "pronounce": { "GC": "gee see" } }, "scenes": [
              { "kind": "card", "title": "Hello", "chapter": "Start" }, { "kind": "image", "image": "pic.png" }, { "kind": "card", "title": "Rules", "chapter": "Rules" } ] }
            """);
        var file = Write("video.json", """
            { "schema": "clicktrail.video.v1", "scenes": [ { "use": "parts/intro.json", "part": "1-2", "chapter": "Welcome", "transition": "slide" }, { "kind": "card", "title": "Own" }, { "use": "parts/intro.json", "part": "Rules" } ] }
            """);
        var c = VideoComposition.FromFile(file);
        Assert.Equal(new[] { "Hello", null, "Own", "Rules" }, c.Scenes.Select(s => s.Title));
        Assert.Equal("Welcome", c.Scenes[0].Chapter);
        Assert.Equal(TransitionKind.Slide, c.Scenes[0].Transition);
        Assert.Equal(Path.Combine(_dir.Path, "parts", "pic.png"), c.Scenes[1].Image);   // found beside the block, not beside the video
        Assert.Equal("Heap", Assert.Single(c.Terms!).Term);
        Assert.Equal("gee see", c.Voice.Pronounce!["GC"]);
        // Given as text there is no folder: a block needs its full path.
        Assert.Contains(VideoComposition.FromText("""{ "schema": "clicktrail.video.v1", "scenes": [ { "use": "parts/intro.json" } ] }""").Validate(), p => p.Contains("parts/intro.json"));
        var whole = System.Text.Json.JsonSerializer.Serialize(Path.Combine(_dir.Path, "parts", "intro.json"));
        Assert.Equal(3, VideoComposition.FromText($$"""{ "schema": "clicktrail.video.v1", "scenes": [ { "use": {{whole}} } ] }""").Scenes.Count);
    }

    [Fact]
    public void A_block_that_uses_itself_or_is_not_there_is_said()
    {
        var a = Write("a.json", """{ "schema": "clicktrail.video.v1", "scenes": [ { "use": "b.json" } ] }""");
        Write("b.json", """{ "schema": "clicktrail.video.v1", "scenes": [ { "use": "a.json" } ] }""");
        Assert.Contains("itself", Assert.Throws<InvalidDataException>(() => VideoComposition.FromFile(a)).Message);
        var c = Write("c.json", """{ "schema": "clicktrail.video.v1", "scenes": [ { "use": "none.json" } ] }""");
        Assert.Contains("not found", Assert.Throws<InvalidDataException>(() => VideoComposition.FromFile(c)).Message);
    }

    // ------------------------------------------------------------------ celebrations, styles, shots

    [Fact]
    public void A_celebration_comes_when_the_tests_have_passed_or_where_it_is_set()
    {
        var c = Read("""
            { "kind": "terminal", "steps": [ { "command": "dotnet test", "output": [ "Passed! 12 of 12" ] } ], "seconds": 9, "celebrate": "tick" },
            { "kind": "card", "title": "Well done", "seconds": 5, "celebrate": "sparkles", "celebrateAt": 2 },
            { "kind": "card", "title": "Plain", "seconds": 5 }
            """);
        Assert.Empty(c.Validate());
        var t = new CompositionTimeline(c);
        Assert.InRange(t.Celebration(0)!.Value, 0.5, 8);
        Assert.Equal(2, t.Celebration(1)!.Value, 3);
        Assert.Null(t.Celebration(2));
        Assert.Contains(Read("""{ "kind": "card", "title": "x", "celebrate": "fireworks" }""").Validate(), p => p.Contains("fireworks"));
    }

    [Fact]
    public void Celebrating_all_the_time_is_noted()
    {
        var c = Read(string.Join(",", Enumerable.Range(0, 6).Select(i => $$"""{ "kind": "card", "title": "Part {{i}}", "seconds": 5, "celebrate": "tick" }""")));
        Assert.Contains(ContentChecks.Busy(new CompositionTimeline(c)), n => n.Text.Contains("6 scenes"));
        Assert.DoesNotContain(ContentChecks.Busy(new CompositionTimeline(Read("""{ "kind": "card", "title": "x", "seconds": 5, "celebrate": "tick" }"""))), n => n.Text.Contains("celebrat"));
    }

    [Theory]
    [InlineData("calm", TransitionKind.Fade, false)]
    [InlineData("lively", TransitionKind.Slide, true)]
    [InlineData("plain", TransitionKind.Cut, false)]
    public void A_style_sets_what_the_video_does_not_say_itself(string style, TransitionKind change, bool effects)
    {
        var c = VideoComposition.FromJson($$"""
            { "schema": "clicktrail.video.v1", "style": "{{style}}", "canvas": { "transitionSeconds": 0.77 }, "scenes": [ { "kind": "card", "title": "One" }, { "kind": "card", "title": "Two" }, { "kind": "card", "title": "Three", "transition": "zoom" } ] }
            """);
        Assert.Equal(0.77, c.Canvas.TransitionSeconds);                          // what the video says wins
        Assert.Equal(change, c.Scenes[1].Transition);
        Assert.Equal(TransitionKind.Zoom, c.Scenes[2].Transition);
        Assert.Equal(effects, c.Voice.Effects);
        Assert.Empty(c.Unknown);
    }

    [Fact]
    public void An_unknown_style_names_the_ones_there_are()
    {
        var ex = Assert.Throws<InvalidDataException>(() => VideoComposition.FromJson("""{ "schema": "clicktrail.video.v1", "style": "wild", "scenes": [ { "kind": "card", "title": "x" } ] }"""));
        Assert.Contains("lively", ex.Message);
    }

    [Theory]
    [InlineData("""{ "name": "title-reveal", "title": "Hello" }""")]
    [InlineData("""{ "name": "feature-list", "title": "What you get", "items": [ "One", "Two" ] }""")]
    [InlineData("""{ "name": "big-number", "value": 42, "title": "answers" }""")]
    [InlineData("""{ "name": "quote", "title": "Keep it simple", "subtitle": "a teacher" }""")]
    [InlineData("""{ "name": "versus", "labels": [ "A", "B" ], "items": [ "x" ], "items2": [ "y" ] }""")]
    [InlineData("""{ "name": "checklist", "items": [ "One", "Two" ] }""")]
    [InlineData("""{ "name": "steps", "items": [ "One", "Two", "Three" ] }""")]
    [InlineData("""{ "name": "before-after", "image": "a.png", "image2": "b.png" }""")]
    public void Every_ready_made_shot_makes_elements_that_are_in_order(string shot)
    {
        var c = Read($$"""{ "kind": "card", "seconds": 6, "shot": {{shot}} }""");
        Assert.Empty(c.Validate());
        Assert.NotEmpty(Elements.Of(c.Scenes[0]));
        Assert.NotNull(Elements.Plan(c.Scenes[0], Array.Empty<TimedWord>(), 16 / 9.0));
    }

    [Fact]
    public void A_shot_without_what_it_needs_is_noted_not_a_crash()
    {
        foreach (var name in Shots.Names)
            Assert.NotEmpty(Read($$"""{ "kind": "card", "seconds": 6, "shot": { "name": "{{name}}" } }""").Validate());
        Assert.Contains(Read("""{ "kind": "card", "seconds": 6, "shot": { "name": "car-chase" } }""").Validate(), p => p.Contains("car-chase"));
    }

    // ------------------------------------------------------------------ pictures set straight, changes, effects, icons

    [Fact]
    public void A_tilted_photo_is_cut_so_no_empty_corner_shows()
    {
        var (corners, w, h) = new PictureFix { Straighten = 5 }.Squared(1200, 800)!.Value;
        Assert.Equal(4, corners.Length);
        Assert.All(corners, p => { Assert.InRange(p.X, -0.5, 1200.5); Assert.InRange(p.Y, -0.5, 800.5); });
        Assert.InRange(w * (double)h / (1200 * 800), 0.7, 0.98);
        Assert.Null(new PictureFix().Squared(1200, 800));
        var page = new PictureFix { Corners = new() { new[] { 100.0, 80 }, new[] { 900.0, 120 }, new[] { 880.0, 700 }, new[] { 120.0, 660 } } }.Squared(1000, 800)!.Value;
        Assert.InRange(page.Width, 760, 802);
        Assert.InRange(page.Height, 578, 582);
    }

    [Theory]
    [MemberData(nameof(ChangeShapes))]
    public void Every_shape_of_a_scene_change_covers_the_whole_frame_once(string shape)
    {
        var field = SceneChanges.Field(shape, SceneChanges.Way("left", TransitionKind.SoftWipe), 64, 36);
        Assert.Equal(64 * 36, field.Length);
        Assert.All(field, v => Assert.InRange(v, -0.001, 1.001));
        Assert.InRange(field.Min(), -0.001, 0.12);
        Assert.InRange(field.Max(), 0.85, 1.001);
    }

    public static TheoryData<string> ChangeShapes() => new(SceneChanges.Shapes);

    [Fact]
    public void Every_effect_has_a_usual_value_for_each_setting_and_every_icon_a_path()
    {
        foreach (var e in PixelEffects.All)
            foreach (var s in e.Settings) Assert.Equal(s.Usual, PixelEffects.Setting(e.Name, null, s.Name));
        Assert.True(Icons.Names.Count >= 60);
        Assert.All(Icons.Names, n => Assert.False(string.IsNullOrWhiteSpace(Icons.Path(n))));
        Assert.Equal("warning", Icons.Near("warnign"));
    }

    [Fact]
    public void One_value_of_a_composition_is_changed_in_its_text_and_the_rest_stays_as_written()
    {
        const string json = "{\n  // my note\n  \"brand\": { \"name\": \"Me\", \"accent\": \"#111111\" },\n  \"scenes\": [ ]\n}\n";
        Assert.Equal(json.Replace("#111111", "#22AA55"), JsonTextEdit.Set(json, "brand", "accent", "#22AA55"));
        var added = JsonTextEdit.Set("{\n  \"brand\": { \"name\": \"Me\" }\n}", "brand", "accent", "#22AA55");
        Assert.Equal("#22AA55", System.Text.Json.Nodes.JsonNode.Parse(added)!["brand"]!["accent"]!.GetValue<string>());
        var made = JsonTextEdit.Set("{\n  \"scenes\": [ ]\n}", "brand", "accent", "#22AA55");
        Assert.Equal("#22AA55", System.Text.Json.Nodes.JsonNode.Parse(made)!["brand"]!["accent"]!.GetValue<string>());
    }

    // ------------------------------------------------------------------ what counts as something happening

    [Fact]
    public void A_playing_clip_or_a_moving_thing_keeps_a_scene_alive()
    {
        VideoComposition With(string element) => Read($$"""{ "kind": "card", "seconds": 20, "elements": [ {{element}} ] }""");
        bool Still(VideoComposition c) => Pacing.Check(new CompositionTimeline(c)).Any(p => p.Kind == "still");
        Assert.True(Still(With("""{ "type": "image", "image": "a.png" }""")), string.Join("\n", Pacing.Check(new CompositionTimeline(With("""{ "type": "image", "image": "a.png" }"""))).Select(p => p.Text)));
        Assert.False(Still(With("""{ "type": "image", "clip": "a.mp4" }""")));
        Assert.False(Still(With("""{ "type": "particles", "particles": { "kind": "snow" } }""")));
    }
}
