using ClickTrail.Core.Model;
using ClickTrail.Core.Video;
using Xunit;
using Xunit.Abstractions;

namespace ClickTrail.Tests;

/// <summary>What the characters of 3D scenes do when a scene tells them, measured: hands and feet that are where they are to be, bodies that keep their balance, faces that go with the voice.</summary>
public sealed class SolidCharacterDoingTests(ITestOutputHelper told)
{
    private sealed class Both(SolidCharactersView people) : SolidView
    {
        private readonly SolidShapesView _shapes = new();
        public override void Build(SolidStage stage) { if (stage.Solid.Shapes.Count > 0) _shapes.Build(stage); people.Build(stage); }
        public override double Takes(SolidStage stage, SolidStep step) => Math.Max(stage.Solid.Shapes.Count > 0 ? _shapes.Takes(stage, step) : 0, people.Takes(stage, step));
        public override void Do(SolidStage stage, SolidStep step, double t, double seconds, Ease ease) { if (stage.Solid.Shapes.Count > 0) _shapes.Do(stage, step, t, seconds, ease); people.Do(stage, step, t, seconds, ease); }
        public override void Finish(SolidStage stage) { if (stage.Solid.Shapes.Count > 0) _shapes.Finish(stage); people.Finish(stage); }
    }

    /// <summary>A scene with its characters, played.</summary>
    internal sealed record Played(SolidStage Stage, FigurePlan Plan, IReadOnlyList<FigureRole> Roles)
    {
        public FigureActor Ann => Roles[0].Actor;
        public FigureActor this[string name] => Roles.Single(r => r.Name == name).Actor;
        public double Step(int k) => Plan.Steps[k];
        public SolidFrame At(double t) => Plan.Sheet.Figures.Single(f => f.World is not null).World!.At(t);
        /// <summary>The points of one of its colours, where they are in the scene.</summary>
        public IEnumerable<V3> Points(string who, string slot, double t)
        {
            var a = this[who];
            var now = a.At(t);
            var joints = a.Bones.Joints(now.Places, now.Moved, now.Turned);
            var meshes = a.Figure.Posed(joints, a.Figure.Faces.Put(now.Face, joints));
            for (int k = 0; k < meshes.Count; k++)
                if (a.Figure.Parts[k].Slot == slot)
                    for (int i = 0; i < meshes[k].Points.Length; i += SolidMesh.Stride) yield return new V3(meshes[k].Points[i], meshes[k].Points[i + 1], meshes[k].Points[i + 2]);
        }
    }

    internal static string Scene(string solid, double seconds = 12) => $$"""{ "kind": "solid", "seconds": {{seconds}}, "solid": {{solid}} }""";

    internal static Played Play(string solid, PlanInput? input = null, double seconds = 12)
    {
        var c = FamilyCheck.Read(Scene(solid, seconds));
        var stage = new SolidStage(c.Scenes[0].Solid!, input ?? PlanInput.Silent, seconds);
        var people = new SolidCharactersView();
        var plan = stage.Run(new Both(people));
        Assert.Empty(stage.Wrong);
        return new(stage, plan, people.Roles);
    }

    /// <summary>Words that are said one after another, each for a while.</summary>
    internal static PlanInput Says(string text, double from = 0.5, double each = 0.4)
    {
        var words = text.Split(' ').Select((w, k) => new TimedWord(w, from + k * each, from + (k + 0.85) * each)).ToList();
        var starts = new List<double> { from };
        for (int k = 0; k + 1 < words.Count; k++) if (words[k].Text[^1] is '.' or '!' or '?') starts.Add(words[k + 1].Start);
        return new PlanInput(words, starts, from);
    }

    /// <summary>Where the middle of its weight is, from the usual shares of a body's parts.</summary>
    private static V3 Weight(FigureMoment now)
    {
        var p = now.Places;
        V3 all = V3.Zero;
        double sum = 0;
        void Add(V3 at, double share) { all += at * share; sum += share; }
        Add(p.On(FigureBone.Head, V3.Up * (now.B.Crown * now.K * 0.45)), 0.081);
        Add(p.Of(FigureBone.Hips).To(p.Chest, 0.5), 0.497);
        for (int s = 0; s < 2; s++)
        {
            V3 J(FigureBone b) => p.Of(FigurePose.On(b, s));
            Add(J(FigureBone.UpperArmL).To(J(FigureBone.ForearmL), 0.44), 0.028); Add(J(FigureBone.ForearmL).To(J(FigureBone.HandL), 0.43), 0.016); Add(p.Palm(s), 0.006);
            Add(J(FigureBone.ThighL).To(J(FigureBone.ShinL), 0.43), 0.1); Add(J(FigureBone.ShinL).To(J(FigureBone.FootL), 0.43), 0.0465); Add(J(FigureBone.FootL).To(J(FigureBone.ToesL), 0.5), 0.0145);
        }
        return all / sum;
    }

    /// <summary>How far the middle of its weight is outside of what its feet stand on, as a share of its height (below 0: inside).</summary>
    private static double Tips(FigureActor a, double t, params int[] feet)
    {
        var now = a.At(t);
        var on = new List<V3>();
        foreach (int s in feet.Length > 0 ? feet : new[] { 0, 1 })
        {
            var turn = now.Places.TurnOf(FigurePose.On(FigureBone.FootL, s));
            V3 ankle = now.Places.Of(FigurePose.On(FigureBone.FootL, s));
            foreach (var (x, y) in new[] { (-0.03, now.B.Foot.Heel), (0.03, now.B.Foot.Heel), (-0.05, -now.B.Foot.Ball), (0.05, -now.B.Foot.Ball), (0, -now.B.Foot.Tip) }) on.Add((ankle + turn.Of(new V3(x, y, 0) * now.K)) with { Z = 0 });
        }
        var hull = FigureWays.Hull(on);
        V3 middle = Weight(now) with { Z = 0 };
        double far = 0.5;
        // How far in or out: tried by its distance to the hull's border.
        double edge = (middle - FigureWays.Edge(hull, middle)).Length;
        far = FigureWays.Inside(hull, middle) ? -edge : edge;
        return far / a.Tall;
    }

    // ------------------------------------------------------------------ hands

    [Theory]
    [InlineData("grown", "0, -0.6, 1.3")]
    [InlineData("grown", "0.35, -0.45, 1.9")]
    [InlineData("grown", "-0.4, -0.4, 0.9")]
    [InlineData("grown", "0.2, -0.45, 0.35")]
    [InlineData("grown", "0.1, -0.4, 0.05")]
    [InlineData("grown", "1.6, -0.9, 1.2")]
    [InlineData("kid", "0.1, -0.4, 0.8")]
    [InlineData("kid", "0.3, -0.3, 1.31")]
    [InlineData("kid", "-0.2, -0.35, 0.1")]
    public void A_finger_touches_the_place_it_is_told_and_the_body_keeps_its_balance(string rig, string at)
    {
        var p = Play($$"""{ "characters": { "ann": { "rig": "sample:{{rig}}" } }, "steps": [{ "do": "reach", "point": [{{at}}] }] }""");
        var a = p.Ann;
        var g = Assert.Single(a.Gestures, x => x.Does == "reach");
        double there = g.From + g.In / 0.55 + 0.1;
        var n = at.Split(',').Select(x => double.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        V3 to = new(n[0], n[1], n[2]);
        double off = p.Points("ann", "skin", there).Min(q => (q - to).Length);
        // From here to there and back it does not tip over, and no joint goes past its limits.
        double tips = double.MinValue;
        for (double t = g.From; t < g.To + g.Out; t += 0.1) if (a.Legs.All(l => t < l.Start || t > l.End)) tips = Math.Max(tips, Tips(a, t));
        var m = SolidCharacterMoveTests.Measure(a, 0.5, g.To + g.Out + 0.5);
        told.WriteLine($"{rig} to {at}: hand {g.Side}, {off * 1000:0.0} mm off, tips {tips * 100:0.0} %, slides {m.Slides * 100:0.00} % ({m.Slid}), lowest {m.Lowest * 100:0.00} %, jolt {m.Jolt:0.00} ({m.Jolted}); {string.Join("; ", m.Broken)}");
        Assert.True(off < 0.012 * a.Tall / 1.73 + 0.003, $"{off * 1000:0.0} mm off");
        Assert.True(tips < 0.005, $"its weight is {tips * 100:0.0} % of its height outside of its feet");
        Assert.True(m.Slides < 0.01 && m.Lowest > -0.004, $"slides {m.Slides * 100:0.00} % ({m.Slid}), lowest {m.Lowest * 100:0.00} %");
        Assert.Empty(m.Broken);
    }

    [Theory]
    [InlineData("out", 1, 0, 0)]
    [InlineData("in", -1, 0, 0)]
    [InlineData("down", 0, 0, -1)]
    [InlineData("up", 0, 0, 1)]
    [InlineData("back", 0, -1, 0)]
    public void An_elbow_points_where_it_is_told(string word, double outward, double ahead, double up)
    {
        var p = Play($$"""{ "characters": { "ann": { } }, "steps": [{ "do": "reach", "point": [0.25, -0.33, 1.3], "hand": "left", "elbow": "{{word}}", "seconds": 2 }, { "at": 8, "do": "reach", "point": [0.25, -0.33, 1.3], "hand": "left", "seconds": 2 }] }""");
        var a = p.Ann;
        V3 Bend(double t)
        {
            var now = a.At(t);
            V3 s = now.Places.Of(FigureBone.UpperArmL), e = now.Places.Of(FigureBone.ForearmL), w = now.Places.Of(FigureBone.HandL), line = (w - s).Unit;
            V3 off = (e - s) - line * (e - s).Dot(line);
            return off;
        }
        double told_ = a.Gestures[0].From + a.Gestures[0].In / 0.55 + 0.5, free = a.Gestures[1].From + a.Gestures[1].In / 0.55 + 0.5;
        V3 way = a.At(told_).Level(0, outward, ahead, up), is_ = Bend(told_), usual = Bend(free);
        told.WriteLine($"{word}: the elbow is {is_.Dot(way):0.000} that way of the line from the shoulder to the hand, of itself {usual.Dot(way):0.000}; {is_}");
        // As far that way as the arm can turn: further than it goes of itself, or there already.
        Assert.True(is_.Dot(way) > usual.Dot(way) + 0.02 || is_.Unit.Dot(way) > 0.7, $"{is_} is not {word}");
        Assert.True(FigureLimits.Broken(a.At(told_).Pose).Count() == 0, string.Join("; ", FigureLimits.Broken(a.At(told_).Pose)));
    }

    [Fact]
    public void A_foot_goes_on_a_box_and_the_knee_points_out()
    {
        const string box = """ "shapes": [{ "shape": "box", "name": "step", "size": [0.7, 0.5, 0.3], "at": [0, -0.75, 0.15] }] """;
        double Knee(string how, out FigureActor a, out double t)
        {
            var p = Play($$"""{ "characters": { "ann": { "at": [0, 0], "view": "front" } }, {{box}}, "steps": [{ "do": "reach", "target": "step", "foot": "right"{{how}}, "until": 7 }] }""");
            a = p.Ann;
            var leg = a.Legs.Last(l => l.End < 7);
            t = leg.End + 0.3;
            var now = a.At(t);
            V3 hip = now.Places.Of(FigureBone.ThighR), knee = now.Places.Of(FigureBone.ShinR), foot = now.Places.Of(FigureBone.FootR), line = (foot - hip).Unit;
            V3 off = (knee - hip) - line * (knee - hip).Dot(line);
            return off.Dot(now.Level(1, 1, 0, 0));
        }
        double usual = Knee("", out var ann, out double at), outward = Knee(""", "knee": "out" """, out var second, out double then), inward = Knee(""", "knee": "in" """, out _, out _);
        var sole = SolidCharacterMoveTests.Sole(ann.At(at), 1);
        double left = SolidCharacterMoveTests.Sole(ann.At(at), 0).Max(q => Math.Abs(q.Z));
        var m = SolidCharacterMoveTests.Measure(second, 0.5, then + 1, q => Math.Abs(q.X) <= 0.35 && q.Y is <= -0.5 and >= -1 ? 0.3 : 0);
        told.WriteLine($"sole at {string.Join(", ", sole.Select(q => $"{q.Z:0.0000}"))}, the other {left:0.0000}; knee {usual:0.000}, out {outward:0.000}, in {inward:0.000}; tips {Tips(ann, at) * 100:0.0} %; slides {m.Slides * 100:0.00} %, lowest {m.Lowest * 100:0.00} %; {string.Join("; ", m.Broken)}");
        Assert.All(sole, q => Assert.InRange(q.Z, 0.296, 0.306));
        Assert.True(left < 0.004, "the other foot stands on the ground");
        Assert.True(outward > usual + 0.06 && inward < usual - 0.02, $"the knee: {usual:0.000}, out {outward:0.000}, in {inward:0.000}");
        Assert.True(Tips(ann, at) < 0.005 && Tips(second, then) < 0.005);
        Assert.True(m.Slides < 0.01 && m.Lowest > -0.004 && m.Broken.Count == 0, $"slides {m.Slides * 100:0.00} % ({m.Slid}), lowest {m.Lowest * 100:0.00} %; {string.Join("; ", m.Broken)}");
    }

    [Theory]
    [InlineData("grown", """{ "shape": "cylinder", "name": "it", "size": [0.035, 0.24], "at": [0.1, -0.5, 1.02] }""")]
    [InlineData("grown", """{ "shape": "sphere", "name": "it", "size": 0.045, "at": [0.1, -0.5, 0.945] }""")]
    [InlineData("grown", """{ "shape": "box", "name": "it", "size": [0.07, 0.12, 0.2], "at": [0.1, -0.5, 1] }""")]
    [InlineData("grown", """{ "shape": "sphere", "name": "it", "size": 0.14, "at": [0, -0.55, 1.04] }""")]
    [InlineData("grown", """{ "shape": "box", "name": "it", "size": [0.4, 0.3, 0.3], "at": [0, -0.6, 1.05] }""")]
    [InlineData("kid", """{ "shape": "cylinder", "name": "it", "size": [0.028, 0.18], "at": [0.1, -0.4, 0.99] }""")]
    [InlineData("kid", """{ "shape": "sphere", "name": "it", "size": 0.11, "at": [0, -0.42, 1.01] }""")]
    public void Fingers_close_round_what_a_hand_holds(string rig, string shape)
    {
        var p = Play($$"""{ "characters": { "ann": { "rig": "sample:{{rig}}", "at": [0, 0] } }, "shapes": [{ "shape": "box", "name": "table", "size": [1.4, 0.5, 0.9], "at": [0, -0.6, 0.45] }, {{shape}}], "steps": [{ "do": "hold", "prop": "it" }] }""");
        var a = p.Ann;
        var thing = p.Stage.Things.Single(x => x.Name == "it");
        double t = a.Gestures.First(g => g.Does == "hold").From + 3.2;
        var hands = a.Gestures.Where(g => g.Does == "hold").Select(g => g.Side).ToList();
        var points = p.Stage.Measures[thing];
        // How far a place is outside of the thing (below 0: inside).
        var local = thing.Local(t).Parts.Single();
        var part = local with { At = thing.At(t).After(local.At) };
        double Out(V3 q)
        {
            V3 at = part.At.Back.Of(q);
            var (low, high) = (part.Mesh.Low, part.Mesh.High);
            V3 half = (high - low) / 2, m = (high + low) / 2, d = at - m;
            double k = part.At.Size;
            if (points.Shape == SolidForm.Sphere) return (d.Length - half.X) * k;
            if (points.Shape == SolidForm.Cylinder) { double r = Math.Sqrt(d.X * d.X + d.Y * d.Y) - half.X, h = Math.Abs(d.Z) - half.Z; return (r > 0 && h > 0 ? Math.Sqrt(r * r + h * h) : Math.Max(r, h)) * k; }
            V3 o = new(Math.Abs(d.X) - half.X, Math.Abs(d.Y) - half.Y, Math.Abs(d.Z) - half.Z);
            double most = Math.Max(o.X, Math.Max(o.Y, o.Z));
            return (most <= 0 ? most : new V3(Math.Max(0, o.X), Math.Max(0, o.Y), Math.Max(0, o.Z)).Length) * k;
        }
        var now = a.At(t);
        double deep = p.Points("ann", "skin", t).Min(Out), tall = a.Tall / 1.73;
        foreach (int side in hands)
        {
            // How near each finger is to it, anywhere from its knuckle to its tip.
            var bone = FigurePose.On(FigureBone.HandL, side);
            var tips = Enumerable.Range(0, 5).Select(f =>
            {
                var chain = a.Bones.Movers.Select((x, k) => (x, k)).Where(x => x.x.Finger == f && x.x.Bone == bone).Select(x => now.Places.Places[x.k]).Append(now.Places.Tip(side, f)).ToList();
                return Enumerable.Range(0, chain.Count - 1).Min(k => Enumerable.Range(1, 6).Min(i => Out(chain[k].To(chain[k + 1], i / 6.0))));
            }).ToList();
            told.WriteLine($"{rig} {points.Shape} hand {side}: tips {string.Join(", ", tips.Select(d => $"{d * 1000:0}"))} mm, palm {Out(now.Places.Palm(side)) * 1000:0} mm; deepest skin {deep * 1000:0.0} mm");
            Assert.True(tips[0] < 0.026 * tall && tips.Count(d => d < 0.020 * tall) >= 4, $"its thumb and its fingers are at the thing: {string.Join(", ", tips.Select(d => $"{d * 1000:0}"))} mm");
        }
        Assert.True(deep > -0.012 * tall, $"the hand is {-deep * 1000:0} mm inside of the thing");
        // The thing goes where the hand goes: it does not slip.
        double slips = 0;
        int s = hands[0];
        V3? first = null;
        for (double u = t; u < t + 3; u += 0.1) { V3 on = thing.At(u).Back.Of(a.At(u).Places.Palm(s)); slips = Math.Max(slips, first is { } f ? (on - f).Length : 0); first ??= on; }
        told.WriteLine($"  slips {slips * 1000:0.00} mm");
        Assert.True(slips < 0.004, $"it slips {slips * 1000:0.0} mm in the hand");
    }

    [Fact]
    public void A_hand_stays_on_a_rail_while_the_body_moves()
    {
        var p = Play("""
            { "characters": { "ann": { "at": [0, 0], "view": "three-quarter" } },
              "shapes": [{ "shape": "cylinder", "name": "rail", "size": [0.022, 2.4], "at": [0, -0.42, 0.98], "turn": [0, 90, 0] }],
              "steps": [{ "do": "hold", "target": "rail", "hand": "right" }, { "do": "turn", "facing": 40 }, { "do": "look", "target": "rail left" }, { "do": "pose", "pose": "bow" }, { "do": "pose", "pose": "stand" }, { "do": "walk", "to": [0.18, 0.02] }] }
            """, null, 20);
        var a = p.Ann;
        var g = a.Gestures.Single(x => x.Does == "hold on");
        double there = g.From + g.In / 0.55 + 0.1, until = Math.Min(p.Plan.End, double.IsInfinity(g.To) ? 1e9 : g.To), slips = 0, moves = 0;
        V3 first = a.At(there).Places.Palm(g.Side), hips = a.At(there).Places.Of(FigureBone.Hips);
        for (double t = there; t < until; t += 1 / 60.0)
        {
            var now = a.At(t);
            slips = Math.Max(slips, (now.Places.Palm(g.Side) - first).Length);
            moves = Math.Max(moves, (now.Places.Of(FigureBone.Hips) - hips).Length);
        }
        var m = SolidCharacterMoveTests.Measure(a, 0.5, p.Plan.End);
        told.WriteLine($"steps {string.Join(", ", p.Plan.Steps.Select(x => $"{x:0.0}"))}, end {p.Plan.End:0.0}; {string.Join(" | ", p.Plan.Notes)}");
        told.WriteLine($"on the rail from {there:0.0} to {until:0.0} s: the hand moves {slips * 1000:0.0} mm, the hips {moves * 100:0.0} cm; tips {Tips(a, p.Step(3) + 1) * 100:0.0} %; {string.Join("; ", m.Broken)}");
        Assert.True(until > p.Step(5) + 0.5 && moves > 0.05, "it moves while it holds on");
        Assert.True(slips < 0.012, $"the hand slides {slips * 1000:0.0} mm");
        Assert.Empty(m.Broken);
    }

    [Fact]
    public void A_bend_is_shared_out_along_the_spine()
    {
        var p = Play("""{ "characters": { "ann": { } }, "steps": [{ "do": "pose", "pose": "bow" }] }""");
        var a = p.Ann;
        var now = a.At(p.Step(0) + 1.5);
        var bends = Enumerable.Range(0, a.Bones.Movers.Count).Where(i => a.Bones.Movers[i].Bone == FigureBone.Spine).Select(i =>
        {
            int up = a.Bones.Movers[i].Parent;
            var turn = now.Places.Turns[up].Back.After(now.Places.Turns[i]);
            return turn.Degrees;
        }).ToList();
        told.WriteLine($"the spine bends by {string.Join(", ", bends.Select(b => $"{b:0.0}"))} degrees; tips {Tips(a, p.Step(0) + 1.5) * 100:0.0} %");
        Assert.True(bends.Count >= 2 && bends.Max() < 0.7 * bends.Sum(), "no joint of the spine takes all of it");
        Assert.True(Tips(a, p.Step(0) + 1.5) < 0.005, "it stays over its feet: the hips go back as the chest goes forward");
    }

    // ------------------------------------------------------------------ on its way

    [Fact]
    public void A_walk_through_places_ends_where_it_is_told_at_the_time_it_is_told()
    {
        var p = Play("""{ "characters": { "ann": { "at": [0, 0] } }, "steps": [{ "do": "walk", "to": [3, 1], "through": [[1, -1.2], [2.2, -0.6]], "facing": "left", "seconds": 5 }] }""");
        var a = p.Ann;
        double end = a.Legs[^1].End, start = p.Step(0);
        V3 at = a.At(end + 0.1).Carried.At;
        double near1 = double.MaxValue, near2 = double.MaxValue, far = 0;
        V3? before = null;
        for (double t = start; t < end; t += 1 / 60.0)
        {
            V3 now = a.At(t).Carried.At with { Z = 0 };
            near1 = Math.Min(near1, (now - new V3(1, -1.2, 0)).Length); near2 = Math.Min(near2, (now - new V3(2.2, -0.6, 0)).Length);
            if (before is { } b) far += (now - b).Length;
            before = now;
        }
        var m = SolidCharacterMoveTests.Measure(a, start - 0.3, end + 0.6);
        // Every stand of a foot: how far one is from the next of the other foot.
        var stands = a.Legs.SelectMany(l => l.FootL.Select(f => (f.From, f.At)).Concat(l.FootR.Select(f => (f.From, f.At)))).Where(f => f.From > start).OrderBy(f => f.From).ToList();
        var steps = stands.Zip(stands.Skip(1), (x, y) => ((x.At - y.At) with { Z = 0 }).Length).ToList();
        told.WriteLine($"ends at {at}, {end - start:0.00} s after it began; passes {near1 * 100:0.0} and {near2 * 100:0.0} cm from the places, {far:0.00} long; {steps.Count + 1} steps, the longest {steps.Max():0.00}; slides {m.Slides * 100:0.00} %, lowest {m.Lowest * 100:0.00} %; {string.Join("; ", m.Broken)} | {string.Join(" | ", p.Plan.Notes)}");
        Assert.True((at with { Z = 0 } - new V3(3, 1, 0)).Length < 0.01 && Math.Abs(SolidStage.Nearer(0, a.Last.Yaw + 90)) < 1, $"{at}, turned {a.Last.Yaw:0}");
        Assert.InRange(end - start, 4.8, 5.3);
        Assert.True(near1 < 0.12 && near2 < 0.12, $"it passes {near1:0.00} and {near2:0.00} from the places");
        Assert.True(steps.Max() < 0.9, "no step is longer than a person's");
        Assert.True(m.Slides < 0.01 && m.Lowest > -0.004 && m.Broken.Count == 0, $"slides {m.Slides * 100:0.00} % ({m.Slid}); {string.Join("; ", m.Broken)}");
    }

    [Fact]
    public void A_nod_and_a_wave_lie_on_top_of_a_walk_and_change_no_step_of_it()
    {
        const string walk = """{ "do": "walk", "to": [2.4, 0], "seconds": 4 }""";
        var plain = Play($$"""{ "characters": { "ann": { "at": [-0.4, 0] } }, "steps": [{{walk}}] }""").Ann;
        var both = Play($$"""{ "characters": { "ann": { "at": [-0.4, 0] } }, "steps": [{{walk}}, { "together": true, "do": "nod", "seconds": 2 }, { "together": true, "do": "wave", "hand": "left", "seconds": 2 }] }""").Ann;
        double feet = 0, head = 0, hand = 0;
        for (double t = 1; t < 5; t += 0.05)
        {
            FigureMoment x = plain.At(t), y = both.At(t);
            for (int s = 0; s < 2; s++) feet = Math.Max(feet, (x.Places.Of(FigurePose.On(FigureBone.FootL, s)) - y.Places.Of(FigurePose.On(FigureBone.FootL, s))).Length);
            head = Math.Max(head, x.Places.TurnOf(FigureBone.Head).Back.After(y.Places.TurnOf(FigureBone.Head)).Degrees);
            hand = Math.Max(hand, (x.Places.Palm(0) - y.Places.Palm(0)).Length);
        }
        told.WriteLine($"feet {feet * 1000:0.00} mm apart, the head {head:0} degrees, the hand {hand:0.00}");
        Assert.True(feet < 0.0005, $"the feet are {feet * 1000:0.0} mm apart");
        Assert.True(head > 8 && hand > 0.5, "it nods and waves while it walks");
    }

    [Fact]
    public void After_a_run_it_comes_to_a_stop_and_stands_still()
    {
        var p = Play("""{ "characters": { "ann": { "at": [-2, 0] } }, "steps": [{ "do": "run", "to": [2.5, 0] }] }""");
        var a = p.Ann;
        double end = a.Legs[^1].End;
        var still = SolidCharacterMoveTests.Measure(a, end + 0.8, end + 2.5);
        var all = SolidCharacterMoveTests.Measure(a, 0.6, end + 0.8);
        told.WriteLine($"it stands {end:0.0} s; then the fastest joint goes {still.Fastest * 100:0.0} cm/s; before {all.Fastest:0.0} m/s, jolt {all.Jolt:0.0} ({all.Jolted}), slides {all.Slides * 100:0.00} %");
        Assert.True(still.Fastest < 0.05, "it stands still but for its breath");
        Assert.True(all.Slides < 0.01 && all.Broken.Count == 0, $"{all.Slides * 100:0.00} % ({all.Slid}); {string.Join("; ", all.Broken)}");
    }

    [Theory]
    [InlineData("grown", "dance")]
    [InlineData("kid", "dance")]
    [InlineData("grown", "stretch")]
    [InlineData("kid", "stretch")]
    public void The_recorded_movements_without_a_file_go_on_both_figures(string rig, string name)
    {
        var p = Play($$"""{ "characters": { "ann": { "rig": "sample:{{rig}}" } }, "steps": [{ "do": "motion", "file": "sample:{{name}}" }] }""", null, 16);
        var a = p.Ann;
        var m = SolidCharacterMoveTests.Measure(a, 0.6, a.Legs[^1].End + 0.5);
        told.WriteLine($"{rig} {name}: {a.Legs[^1].End - p.Step(0):0.0} s; slides {m.Slides * 100:0.00} % ({m.Slid}), lowest {m.Lowest * 100:0.00} %, jolt {m.Jolt:0.0} ({m.Jolted}); {string.Join("; ", m.Broken)} | {string.Join(" | ", p.Plan.Notes)}");
        Assert.True(m.Slides < 0.01 && m.Lowest > -0.004 && m.Broken.Count == 0, $"slides {m.Slides * 100:0.00} % ({m.Slid}), lowest {m.Lowest * 100:0.00} %; {string.Join("; ", m.Broken)}");
        Assert.Empty(p.Plan.Notes);
    }

    // ------------------------------------------------------------------ faces

    [Fact]
    public void The_mouth_goes_with_the_voice()
    {
        var p = Play("""{ "characters": { "ann": { } } }""", Says("Mama loves blue balloons. And you?"));
        var a = p.Ann;
        double Much(string shape, double from, double to) { double most = 0; for (double t = from; t <= to; t += 0.01) most = Math.Max(most, a.At(t).Face.Mouth.GetValueOrDefault(shape)); return most; }
        // "Mama": lips closed, open, closed, open. "loves": the tongue behind the teeth, then the lip under them. "you": round.
        told.WriteLine($"Mama: press {Much("press", 0.45, 0.85):0.00}, open {Much("open", 0.45, 0.85):0.00}; loves: tongue {Much("tongue", 0.85, 1.25):0.00}, tuck {Much("tuck", 0.85, 1.3):0.00}; you: round {Much("round", 2.45, 2.95):0.00}; before {Much("open", 0, 0.3):0.00}, after {Much("open", 3.7, 4.5):0.00}");
        Assert.True(Much("press", 0.45, 0.85) > 0.6 && Much("open", 0.45, 0.85) > 0.4);
        Assert.True(Much("tongue", 0.85, 1.25) > 0.5 && Much("tuck", 0.85, 1.3) > 0.5);
        Assert.True(Much("round", 2.45, 2.95) > 0.4);
        Assert.True(Much("open", 0, 0.3) < 0.01 && Much("open", 3.7, 4.5) < 0.01, "in the silence the mouth is shut");
        // The skin of the mouth really moves, and the lower jaw goes down with it.
        double Low(double t) => p.Points("ann", "skin", t).Where(q => q.Z > a.At(t).Chin.Z - 0.05 * a.Tall && q.Y < a.At(t).Chin.Y + 0.03 * a.Tall).Min(q => q.Z - a.At(t).Eyes.Z);
        double open = Enumerable.Range(0, 40).Select(k => 0.45 + k * 0.01).MaxBy(t => a.At(t).Face.Mouth.GetValueOrDefault("open"));
        told.WriteLine($"the chin at {open:0.00} s: {Low(open) * 1000:0.0} mm, shut {Low(4) * 1000:0.0} mm");
        Assert.True(Low(open) < Low(4) - 0.004, "the chin goes down");
    }

    [Fact]
    public void Who_speaks_is_looked_at_and_only_the_speaker_moves_the_lips()
    {
        var p = Play("""{ "characters": { "ann": { }, "ben": { "hair": "curly" } }, "steps": [{ "at": 0.5, "do": "say", "who": "ann" }, { "at": 2.5, "do": "say", "who": "ben" }] }""", Says("How are you today my friend? Oh I am fine thank you."));
        FigureActor ann = p["ann"], ben = p["ben"];
        double Open(FigureActor a, double from, double to) { double most = 0; for (double t = from; t <= to; t += 0.02) most = Math.Max(most, a.At(t).Face.Mouth.Where(m => m.Key is "open" or "round" or "press" or "wide" or "tuck").Sum(m => m.Value)); return most; }
        told.WriteLine($"ann {Open(ann, 0.6, 2.3):0.00} then {Open(ann, 3, 4.5):0.00}; ben {Open(ben, 0.6, 2.3):0.00} then {Open(ben, 3, 4.5):0.00}");
        Assert.True(Open(ann, 0.6, 2.3) > 0.5 && Open(ben, 3.2, 4.5) > 0.5);
        Assert.True(Open(ann, 3.2, 4.5) < 0.15 && Open(ben, 0.6, 2) < 0.15, "only one speaks at a time");
        Assert.True(Sees(ben, 2, ann.At(2).Eyes) < 4 && Sees(ann, 4, ben.At(4).Eyes) < 4, $"who listens looks at who speaks: {Sees(ben, 2, ann.At(2).Eyes):0.0} and {Sees(ann, 4, ben.At(4).Eyes):0.0} degrees off");
    }

    /// <summary>How far the lines both eyes look along pass by a place, in degrees.</summary>
    private static double Sees(FigureActor a, double t, V3 place)
    {
        var now = a.At(t);
        double off = 0;
        foreach (var eye in new[] { FigureBone.EyeL, FigureBone.EyeR })
        {
            V3 looks = now.Places.TurnOf(eye).Of(-V3.Away).Unit, to = (place - now.Places.Of(eye)).Unit;
            off = Math.Max(off, Math.Acos(Math.Clamp(looks.Dot(to), -1, 1)) * 180 / Math.PI);
        }
        return off;
    }

    [Theory]
    [InlineData("0.5, -1.2, 1.5")]
    [InlineData("-0.9, -0.9, 0.7")]
    [InlineData("0.05, -0.35, 1.35")]
    [InlineData("1.5, -0.6, 2.3")]
    public void Both_eyes_meet_on_what_is_looked_at_and_the_lids_go_along(string at)
    {
        var p = Play($$"""{ "characters": { "ann": { "at": [0, 0] } }, "steps": [{ "do": "look", "point": [{{at}}] }] }""");
        var a = p.Ann;
        var n = at.Split(',').Select(x => double.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        V3 place = new(n[0], n[1], n[2]);
        double t = p.Step(0) + 1.2;
        // Between two blinks.
        while (a.Blink(t) > 0.01) t += 0.05;
        var now = a.At(t);
        var (left, right) = (now.Face.LookL, now.Face.LookR);
        told.WriteLine($"{at}: {Sees(a, t, place):0.00} degrees off; left eye {left.Aside:0.0}, {left.Up:0.0}, right eye {right.Aside:0.0}, {right.Up:0.0}; head turned {now.Pose[FigureBone.Neck].After(now.Pose[FigureBone.Head]).Degrees:0}");
        Assert.True(Sees(a, t, place) < 1.5, $"{Sees(a, t, place):0.0} degrees off");
        // What is near is looked at with both eyes turned in.
        if (place.Y > -0.5) Assert.True(right.Aside - left.Aside > 5, $"the eyes turn to each other: {left.Aside:0.0} and {right.Aside:0.0}");
    }

    [Fact]
    public void A_face_is_changed_by_hand_and_keeps_that_until_it_is_told_again()
    {
        var p = Play("""{ "characters": { "ann": { } }, "steps": [{ "do": "face", "shapes": { "smile": 0.6, "tongue": 0.5, "open": 0.7 } }, { "at": 5, "do": "face", "shapes": { "tongue": 0, "open": 0 } }] }""");
        var a = p.Ann;
        double Of(string shape, double t) => a.At(t).Face.Mouth.GetValueOrDefault(shape);
        told.WriteLine($"at 0.9: open {Of("open", 0.9):0.00}; at 4: open {Of("open", 4):0.00}, tongue {Of("tongue", 4):0.00}, smile {Of("smile", 4):0.00}; at 7: open {Of("open", 7):0.00}, smile {Of("smile", 7):0.00}");
        Assert.Equal(0, Of("open", 0.9), 3);
        Assert.Equal(0.7, Of("open", 4), 3);
        Assert.Equal(0.5, Of("tongue", 4), 3);
        Assert.True(Of("smile", 4) > 0.6 && Of("smile", 7) > 0.6, "a smile that is not given again stays");
        Assert.Equal(0, Of("open", 7), 3);
    }

    [Fact]
    public void A_moment_is_the_same_however_it_is_reached()
    {
        const string scene = """
            { "characters": { "ann": { }, "ben": { "rig": "sample:kid", "at": [1.6, 0] } }, "shapes": [{ "shape": "sphere", "name": "ball", "size": 0.1, "at": [0.6, -0.4, 0.1] }],
              "steps": [{ "do": "hold", "prop": "ball" }, { "do": "give", "prop": "ball", "target": "ben" }, { "who": "ben", "do": "walk", "to": [2.2, -0.6] }] }
            """;
        Played one = Play(scene), two = Play(scene);
        var times = Enumerable.Range(0, 24).Select(k => 0.5 + k * 0.45).ToList();
        string Print(Played p, double t) => string.Join("|", p.Roles.Select(r => { var now = r.Actor.At(t); return string.Join(",", now.Places.Places.Select(q => $"{q.X:0.00000},{q.Y:0.00000},{q.Z:0.00000}")); })) + p.Stage.Things.Single(x => x.Name == "ball").At(t).At;
        var forward = times.Select(t => Print(one, t)).ToList();
        var back = times.AsEnumerable().Reverse().Select(t => Print(two, t)).Reverse().ToList();
        Assert.Equal(forward, back);
    }
}
