using ClickTrail.Core.Video;
using Xunit;
using Xunit.Abstractions;
using static ClickTrail.Tests.SolidCharacterDoingTests;

namespace ClickTrail.Tests;

/// <summary>What hangs on a character and moves of itself: cloth and hair. It is the same however a moment is reached, does not tear, and does not go into the body.</summary>
public sealed class SolidCharacterSoftTests(ITestOutputHelper told)
{
    private static string Going(string rig, string more, string steps) => $$"""{ "characters": { "ann": { "rig": "sample:{{rig}}", {{more}} } }, "steps": [{{steps}}] }""";

    private const string Runs = """{ "do": "run", "to": [3, 0] }, { "do": "turn", "facing": "left" }, { "do": "jump" }, { "do": "wave" }""";

    [Theory]
    [InlineData("grown", "\"wears\": [\"cape\"]", 0.004)]
    [InlineData("kid", "\"wears\": [\"cape\"]", 0.004)]
    [InlineData("grown", "\"wears\": [\"skirt\"]", 0.006)]
    [InlineData("kid", "\"wears\": [\"skirt\"]", 0.006)]
    [InlineData("grown", "\"wears\": [\"scarf\"]", 0.004)]
    [InlineData("grown", "\"hair\": \"ponytail\"", 0.004)]
    [InlineData("kid", "\"hair\": \"pigtails\"", 0.004)]
    [InlineData("grown", "\"wears\": [\"wings\"]", 1)]
    public void It_neither_tears_nor_goes_into_the_body(string rig, string wears, double into)
    {
        var p = Play(Going(rig, wears, Runs), null, 14);
        var a = p.Ann;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        for (int k = 0; k < 780; k++) _ = a.At(k / 60.0);
        double body = watch.Elapsed.TotalSeconds;
        watch.Restart();
        var worn = FigureWear.Of(p.Roles[0].Is, a);
        foreach (var soft in worn.SelectMany(w => w.Soft)) soft.At(13);
        double alone = watch.Elapsed.TotalSeconds;
        double long_ = 0, deep = 0, low = 0, calm = 0, trails = 0, fast = 0, column = 0, many = 0;
        string where = "", torn = "";
        for (double t = 0; t < 13; t += 1 / 30.0)
        {
            var now = a.At(t);
            var limbs = SoftBody.Of(now.Places, a.Figure.Build!);
            if (wears.Contains("skirt")) limbs = SoftBody.Legs(limbs);
            foreach (var soft in worn.SelectMany(w => w.Soft))
            {
                var at = soft.At(t);
                // From the edge that is held down to its end, each line of threads as a whole.
                int across = soft.Holds.Length;
                var threads = soft.Ties.Where(x => x.Soft < 1e-6 && !x.Slack).ToList();
                foreach (var line in threads.Where(x => x.B - x.A == across && across > 2 || across <= 2 && x.B - x.A == 1).GroupBy(x => across > 2 ? x.A % across : 0))
                    column = Math.Max(column, line.Sum(x => (at[x.A] - at[x.B]).Length) / line.Sum(x => x.Long) - 1);
                many = Math.Max(many, threads.Count(x => (at[x.A] - at[x.B]).Length > 1.05 * x.Long) / (double)threads.Count);
                foreach (var tie in soft.Ties.Where(x => x.Soft < 1e-6 && !x.Slack))
                    if (!(soft.Holds.Contains(tie.A) && soft.Holds.Contains(tie.B)) && (at[tie.A] - at[tie.B]).Length / tie.Long - 1 is var more && more > long_) (long_, torn) = (more, $"{tie.A}-{tie.B} at {t:0.00}");
                for (int k = 0; k < at.Length; k++)
                {
                    if (soft.Holds.Contains(k)) continue;
                    low = Math.Min(low, at[k].Z);
                    foreach (var l in limbs)
                    {
                        V3 along = l.B - l.A;
                        double w = Math.Clamp((at[k] - l.A).Dot(along) / Math.Max(1e-12, along.Dot(along)), 0, 1), far = (at[k] - l.A.To(l.B, w)).Length - (l.Ra + (l.Rb - l.Ra) * w);
                        if (-far > deep) (deep, where) = (-far, $"point {k} at {t:0.00}, limb {Array.IndexOf(limbs, l)}");
                    }
                }
                if (t is > 0.2 and < 0.9) calm = Math.Max(calm, at.Zip(soft.At(t - 0.1)).Max(x => (x.First - x.Second).Length / 0.1));
                fast = Math.Max(fast, at.Zip(soft.At(Math.Max(0, t - 1 / 60.0))).Max(x => (x.First - x.Second).Length * 60));
                if (t > p.Step(0) + 0.8 && t < p.Step(1) - 0.8) trails = Math.Max(trails, now.Places.Of(FigureBone.Hips).X - at.Average(x => x.X));
            }
        }
        told.WriteLine($"{rig} {wears}: longer {long_ * 100:0.00} % ({torn}), {many * 100:0.0} % of the threads over 5 %, a line as a whole {column * 100:0.00} %, into the body {deep * 1000:0.0} mm ({where}), lowest {low * 1000:0} mm, at rest {calm * 1000:0} mm/s, trails {trails * 100:0} cm, fastest {fast:0.0} m/s; {alone:0.00} s for 13 s, of it the body {body:0.00}");
        Assert.True(column < 0.03, $"a line of threads is {column * 100:0.0} % too long");
        Assert.True(many < 0.06, $"{many * 100:0.0} % of the threads are more than 5 % too long");
        Assert.True(deep < into, $"{deep * 1000:0.0} mm inside the body: {where}");
        Assert.True(low > -0.0005);
        Assert.True(calm < 0.08, $"it does not hang still: {calm * 1000:0} mm/s");
    }

    [Theory]
    [InlineData("grown", "cape", 0.44)]
    [InlineData("grown", "skirt", 0.44)]
    [InlineData("kid", "skirt", 0.31)]
    public void It_lies_on_the_seat_it_does_not_go_through_it(string rig, string wears, double high)
    {
        string h = Solids.Number(high, 3), half = Solids.Number(high / 2, 3);
        var p = Play($$"""{ "characters": { "ann": { "rig": "sample:{{rig}}", "at": [-0.4, 0], "wears": ["{{wears}}"] } }, "shapes": [{ "shape": "box", "name": "seat", "size": [0.5, 0.5, {{h}}], "at": [0.7, 0, {{half}}] }], "steps": [{ "do": "sit", "target": "seat" }] }""", null, 12);
        var seat = p.Stage.Things.Single(x => x.Name == "seat");
        var soft = FigureWear.Of(p.Roles[0].Is, p.Ann, new[] { seat })[0].Soft[0];
        double deep = 0, calm = 0, sits = p.Ann.Legs[^1].End + 3.5, ends = sits + 1.5;
        int lies = 0;
        for (double t = 0; t < ends; t += 1 / 30.0)
        {
            var at = soft.At(t);
            foreach (var x in at) { double into = Math.Min(Math.Min(0.25 - Math.Abs(x.X - 0.7), 0.25 - Math.Abs(x.Y)), high - x.Z); deep = Math.Max(deep, into); if (t > ends - 0.1 && into > -0.012) lies++; }
            if (t > sits) calm = Math.Max(calm, at.Zip(soft.At(t - 0.1)).Max(x => (x.First - x.Second).Length / 0.1));
        }

        told.WriteLine($"{rig} {wears}: {deep * 1000:0.0} mm into the seat, {lies} points lie on it, calm to {calm * 1000:0} mm/s");
        Assert.True(deep < 0.002 && calm < 0.12, $"{deep * 1000:0.0} mm into the seat, {calm * 1000:0} mm/s");
        Assert.True(lies > 0, "nothing lies on it");
    }

    [Fact]
    public void Wings_open_beat_and_fold_again()
    {
        var p = Play("""{ "characters": { "ann": { "wears": ["wings"], "view": "front" } }, "steps": [{ "do": "flap", "seconds": 3 }] }""", null, 8);
        var wings = (FigureWings)FigureWear.Of(p.Roles[0].Is, p.Ann)[0];
        double Wide(double t) => wings.Soft[0].At(t)[3].X - wings.Soft[1].At(t)[3].X;
        double from = p.Step(0);
        double folded = Wide(from - 0.1), open = Enumerable.Range(0, 60).Max(k => Wide(from + 1 + k / 30.0)), after = Wide(from + 4.6);
        var ends = Enumerable.Range(0, 60).Select(k => wings.Soft[0].At(from + 1 + k / 30.0)[3].Y).ToList();
        int beats = Enumerable.Range(1, ends.Count - 2).Count(k => ends[k] > ends[k - 1] && ends[k] >= ends[k + 1] && ends[k] > ends.Average());
        told.WriteLine($"folded {folded:0.00} m, open {open:0.00} m, after it {after:0.00} m; {beats} beats in 2 s, {(ends.Max() - ends.Min()) * 100:0} cm to and fro");
        Assert.True(folded < 0.55 && open > 1.25 && Math.Abs(after - folded) < 0.03);
        Assert.InRange(beats, 2, 4);
        Assert.True(ends.Max() - ends.Min() > 0.3);
    }

    [Fact]
    public void Joints_of_a_model_swing_and_come_to_rest()
    {
        string folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ClickTrail.Tests", "swings-" + Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(folder);
        try
        {
            string lamp = FigureSamples.Lamp(folder).Replace('\\', '/');
            string With(string more) => $$"""{ "characters": { "bulb": { "rig": "{{lamp}}", "size": 1{{more}} } }, "steps": [{ "do": "jump" }] }""";
            var p = Play(With(", \"swings\": [\"shade\"]"), null, 10);
            var a = p.Roles[0].Actor;
            int shade = a.Bones.Skeleton.Of("shade"), upper = a.Bones.Skeleton.Of("upper");
            var swing = new FigureSwing(a, new FigureTrace(a, null), shade);
            (double Turned, double Moved) Off(double t)
            {
                var now = a.At(t);
                var stiff = a.Bones.Joints(now.Places, now.Moved, now.Turned);
                var loose = stiff.ToArray();
                swing.Put(loose, t, V3.Zero);
                Assert.Equal(stiff[upper], loose[upper]);
                return (stiff[shade].C.AngleTo(loose[shade].C), (stiff[shade].At - loose[shade].At).Length);
            }
            double from = p.Step(0), rest = Off(from - 0.2).Turned, most = Enumerable.Range(0, 60).Max(k => Off(from + k / 30.0).Turned), after = Off(from + 4).Turned;
            told.WriteLine($"at rest {rest:0.0} degrees, at most {most:0.0}, after it {after:0.0}");
            Assert.True(rest < 8 && most > rest + 4 && Math.Abs(after - rest) < 0.5);
            Assert.True(Off(from + 0.5).Moved < 1e-9, "it comes off its joint");
            FamilyCheck.Wrong(Scene(With(", \"swings\": [\"shades\"]")), "did you mean \"shade\"");
            FamilyCheck.Wrong(Scene("""{ "characters": { "ann": { "swings": ["head"] } } }"""), "for the joints of a model");
        }
        finally { System.IO.Directory.Delete(folder, true); }
    }

    [Theory]
    [InlineData("""{ "characters": { "ann": { "wears": ["cap"] } } }""", "did you mean \"cape\"")]
    [InlineData("""{ "characters": { "ann": { "colours": { "cape": "c1" } } } }""", "write \"wears\": [\"cape\"]")]
    [InlineData("""{ "characters": { "ann": { } }, "steps": [{ "do": "flap" }] }""", "has no wings to beat")]
    public void What_is_wrong_with_what_it_wears_is_told(string solid, string says) => FamilyCheck.Wrong(Scene(solid), says);

    [Fact]
    public void It_is_the_same_however_a_moment_is_reached()
    {
        string scene = Going("grown", "\"wears\": [\"cape\", \"skirt\", \"scarf\"], \"hair\": \"ponytail\"", Runs);
        var p = Play(scene, null, 14);
        double[] times = { 0, 0.31, 1.94, 2.5, 4.017, 6.6, 7.25, 9.9 };
        V3[][] All(IReadOnlyList<FigureWear> worn, double t) => worn.SelectMany(w => w.Soft).Select(s => s.At(t)).ToArray();
        var one = FigureWear.Of(p.Roles[0].Is, p.Ann);
        // One frame after the other, as a video is made.
        var inOrder = new Dictionary<double, V3[][]>();
        for (double t = 0; t < 10; t += 1 / 30.0) { foreach (double at in times.Where(x => x >= t && x < t + 1 / 30.0)) inOrder[at] = All(one, at); _ = All(one, t); }
        // Backwards, each for itself, and in another program that has only this one frame to draw.
        var two = FigureWear.Of(p.Roles[0].Is, p.Ann);
        foreach (double t in times.Reverse()) Assert.Equal(inOrder[t].SelectMany(x => x), All(two, t).SelectMany(x => x));
        var other = Play(scene, null, 14);
        Assert.Equal(inOrder[6.6].SelectMany(x => x), All(FigureWear.Of(other.Roles[0].Is, other.Ann), 6.6).SelectMany(x => x));
    }
}
