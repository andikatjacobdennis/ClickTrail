using ClickTrail.Core.Video;
using Xunit;
using Xunit.Abstractions;
using static ClickTrail.Tests.SolidCharacterDoingTests;

namespace ClickTrail.Tests;

/// <summary>A fall is worked out from weight: it is no faster than weight allows, nothing goes into the ground or past its joints, it comes to rest, and it gets up again.</summary>
public sealed class SolidCharacterFallTests(ITestOutputHelper told)
{
    /// <summary>The lowest point of the whole figure, and the part it belongs to.</summary>
    private static (double Low, string Part) Lowest(FigureActor a, double t)
    {
        var now = a.At(t);
        var joints = a.Bones.Joints(now.Places, now.Moved, now.Turned);
        var meshes = a.Figure.Posed(joints, a.Figure.Faces.Put(now.Face, joints));
        (double Low, string Part) made = (double.MaxValue, "");
        for (int k = 0; k < meshes.Count; k++)
            for (int i = 2; i < meshes[k].Points.Length; i += SolidMesh.Stride)
                if (meshes[k].Points[i] < made.Low) made = (meshes[k].Points[i], $"{a.Figure.Parts[k].Slot} ({meshes[k].Points[i - 2]:0.00}, {meshes[k].Points[i - 1]:0.00})");
        return made;
    }

    [Theory]
    [InlineData("grown", "front", "")]
    [InlineData("grown", "back", "")]
    [InlineData("grown", "left", "")]
    [InlineData("grown", "right", "")]
    [InlineData("kid", "front", "")]
    [InlineData("kid", "back", "")]
    [InlineData("kid", "left", "")]
    [InlineData("grown", "front", """{ "do": "walk", "to": [1.5, 0] }, """)]
    [InlineData("grown", "back", """{ "do": "turn", "facing": "left" }, """)]
    public void It_falls_by_its_weight_and_gets_up_again(string rig, string to, string first)
    {
        var p = Play($$"""{ "characters": { "ann": { "rig": "sample:{{rig}}", "facing": "right" } }, "steps": [{{first}}{ "do": "fall", "to": "{{to}}" }, { "do": "wait" }, { "do": "stand" }] }""", null, 16);
        var a = p.Ann;
        var fall = Assert.Single(a.Falls);
        double tall = a.Tall, size = tall / 1.73, from = fall.From, still = from + fall.Seconds, up = a.Legs[^1].End;
        var broken = new List<string>();
        double low = double.MaxValue, jolt = 0, later = 0, fast = 0, sinks = 0, rest = 0;
        string under = "", jolted = "", laterAt = "", under2 = "";
        V3[]? was = null, speed = null;
        var heights = new List<double>();
        double most = 0;
        const double each = 1 / 120.0;
        int n = 0;
        for (double t = from - 0.1; t < up + 0.3; t += each, n++)
        {
            var now = a.At(t);
            foreach (string wrong in FigureLimits.Broken(now.Pose, 6)) if (broken.Count < 6) broken.Add($"{t - from:0.00}: {wrong}");
            var places = now.Places.Places;
            double high = FigureReach.Weight(now.Places).Z;
            if (was is not null)
            {
                var v = places.Select((q, i) => (q - was[i]) / each).ToArray();
                for (int i = 0; i < v.Length; i++)
                {
                    fast = Math.Max(fast, v[i].Length);
                    if (t > still - 0.1 && t < fall.Rises) rest = Math.Max(rest, v[i].Length);
                    if (speed is null) continue;
                    double by = (v[i] - speed[i]).Length;
                    if (t < still && by > jolt) (jolt, jolted) = (by, $"{a.Bones.Movers[i].Bone} at {t - from:0.00}");
                    if (t > still && by > later) (later, laterAt) = (by, $"{a.Bones.Movers[i].Bone} at {t - fall.Rises:0.00} of getting up");
                }
                speed = v;
            }
            was = places;
            // How fast its weight goes down more and more, over a tenth of a second.
            heights.Add(high);
            if (n >= 24 && t < from + fall.Hits - 0.02 && t > from + 0.2) most = Math.Max(most, -(heights[n] - 2 * heights[n - 12] + heights[n - 24]) / 0.01);
            if (n % 8 == 0)
            {
                var (at, part) = Lowest(a, t);
                if (t < still + 0.05) { if (at < low) (low, under) = (at, $"{part} at {t - from:0.00}"); }
                else if (at < sinks) (sinks, under2) = (at, $"{part} at {t - fall.Rises:0.00} of getting up");
            }
        }
        var lies = a.At(still);
        double hips = lies.Places.Of(FigureBone.Hips).Z / size, chest = lies.Places.Chest.Z / size, head = lies.Places.On(FigureBone.Head, V3.Up * (0.5 * a.Bones.Crown * a.Scale)).Z / size;
        var m = SolidCharacterMoveTests.Measure(a, fall.Rises + fall.Up, up + 0.4);
        var before = a.At(from - 0.2);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var again = new FigureFall(a.Gait, before, from, SolidTurn.About(V3.Up, before.Yaw).Of(to switch { "front" => -V3.Away, "back" => V3.Away, "left" => V3.Right, _ => -V3.Right }));
        double took = watch.Elapsed.TotalMilliseconds;
        told.WriteLine($"{rig} falls to the {to} ({took:0} ms for {again.Seconds:0.0} s): hits after {fall.Hits:0.00} s, lies after {fall.Seconds:0.00} s; lowest {low / tall * 100:0.00} % ({under}), fastest {fast:0.0} m/s, jolt {jolt:0.00} ({jolted}), weight pulls {most:0.0} m/s²; lies with hips {hips:0.00}, chest {chest:0.00}, head {head:0.00}, at rest {rest * 1000:0} mm/s; "
            + $"sits up in {fall.Up:0.0} s, stands after {up - fall.Rises:0.0} s, lowest {sinks / tall * 100:0.00} % ({under2}), jolt {later:0.00} ({laterAt}), feet slide {m.Slides * 100:0.00} % ({m.Slid}); {string.Join("; ", broken)}");
        Assert.InRange(fall.Hits, 0.4 * Math.Sqrt(size), 1.3 * Math.Sqrt(size));
        Assert.True(low > -0.012 * tall, $"it goes {-low / tall * 100:0.00} % of its height into the ground: {under}");
        Assert.True(sinks > -0.012 * tall, $"it goes {-sinks / tall * 100:0.00} % of its height into the ground: {under2}");
        Assert.True(most < 9.81 * 1.03, $"it falls with {most:0.0} m/s²");
        Assert.True(hips < 0.30 && chest < 0.34 && head < 0.32, $"it does not lie: hips {hips:0.00}, chest {chest:0.00}, head {head:0.00}");
        Assert.True(rest < 0.08, $"it is not at rest: {rest * 1000:0} mm/s");
        Assert.Empty(broken);
        // Its fingers are the fastest of it, as its arms go to catch it.
        Assert.True(later < 6.5, $"it jolts by {later:0.0} m/s as it gets up ({laterAt})");
        Assert.True(fast < 8.5 && jolt < 6.5, $"it whips with {fast:0.0} m/s and jolts by {jolt:0.0} m/s ({jolted})");
        Assert.True(m.Slides < 0.01, $"its feet slide {m.Slides * 100:0.00} % ({m.Slid})");
        Assert.True((a.At(up + 0.3).Places.Of(FigureBone.Hips).Z - a.Gait.High) is > -0.02 and < 0.02, "it does not stand");
    }

    [Fact]
    public void Who_has_fallen_gets_up_before_it_does_something_else_or_sits_up()
    {
        var p = Play("""{ "characters": { "ann": { } }, "steps": [{ "do": "fall" }, { "do": "wave" }] }""", null, 14);
        var fall = Assert.Single(p.Ann.Falls);
        var wave = Assert.Single(p.Ann.Gestures, g => g.Does == "wave");
        Assert.True(fall.Rises >= fall.From + fall.Seconds - 1e-6 && wave.From >= p.Ann.Legs[^1].End - 1e-6, $"it waves at {wave.From:0.00} and stands at {p.Ann.Legs[^1].End:0.00}");

        p = Play("""{ "characters": { "ann": { } }, "steps": [{ "do": "fall", "to": "back" }, { "do": "sit" }, { "do": "wave" }] }""", null, 14);
        fall = Assert.Single(p.Ann.Falls);
        double sits = fall.Rises + fall.Up + 0.2;
        Assert.InRange(p.Ann.At(sits).Places.Of(FigureBone.Hips).Z, p.Ann.Gait.Bottom - 0.02, p.Ann.Gait.Bottom + 0.02);
        Assert.InRange(p.Ann.At(sits).Places.TurnOf(FigureBone.Hips).Of(V3.Up).Z, 0.85, 1);
        Assert.True(p.Ann.Gestures.Single(g => g.Does == "wave").From >= fall.Rises + fall.Up - 1e-6);
    }

    [Theory]
    [InlineData("""{ "do": "fall", "to": [1, 0] }""", "front, back, left or right")]
    [InlineData("""{ "do": "fall", "to": "up" }""", "front, back, left or right")]
    public void What_is_wrong_with_a_fall_is_told(string step, string says) =>
        FamilyCheck.Wrong(Scene($$"""{ "characters": { "ann": { } }, "steps": [{{step}}] }"""), says);

    [Fact]
    public void A_fall_is_the_same_however_a_moment_is_reached()
    {
        const string solid = """{ "characters": { "ann": { "wears": ["skirt"] } }, "steps": [{ "do": "fall", "to": "left" }, { "do": "wait" }, { "do": "stand" }] }""";
        Played one = Play(solid, null, 9), other = Play(solid, null, 9);
        double[] times = { 0.7, 1.1, 1.6, 2.4, 3.8, 5.2 };
        foreach (double t in times.Reverse()) other.At(t);
        foreach (double t in times)
            Assert.Equal(one.At(t).Parts.Select(x => x.Mesh.Key), other.At(t).Parts.Select(x => x.Mesh.Key));
    }
}
