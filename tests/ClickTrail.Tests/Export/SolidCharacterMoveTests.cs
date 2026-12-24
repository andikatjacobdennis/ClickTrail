using ClickTrail.Core.Video;
using Xunit;
using Xunit.Abstractions;

namespace ClickTrail.Tests;

/// <summary>How the figures of 3D scenes move, measured: feet that do not slide, joints that keep to their limits, nothing that sinks into the ground.</summary>
public class SolidCharacterMoveTests(ITestOutputHelper told)
{
    internal static FigureActor Actor(FigureBuild? build = null, double yaw = 0, double scale = 1, V3? at = null, Func<V3, double>? ground = null) =>
        new("ann", FigureOwn.Of(build ?? FigureBuild.Grown), scale, new FigureSpot(at ?? V3.Zero, yaw), ground);

    /// <summary>What was measured while a figure moved.</summary>
    internal sealed class Measured
    {
        /// <summary>How far a point of a sole went on the ground while it touched it, the farthest, as a share of the figure's height.</summary>
        public double Slides;
        public string Slid = "";
        public double Lowest = double.MaxValue;
        public List<string> Broken { get; } = new();
        /// <summary>The farthest any joint went from one frame to the next, and how much its speed changed, in metres and seconds.</summary>
        public double Fastest, Jolt;
        public string Jolted = "";
        /// <summary>How far an ankle is from where it is to be.</summary>
        public double Off;
    }

    /// <summary>The points of a sole: heel, ball and tip, where they are in the scene.</summary>
    internal static V3[] Sole(FigureMoment now, int side)
    {
        var b = now.B;
        double k = now.K, toe = b.Movers[b.Number(FigureBone.ToesL)].Rest.Z;
        FigureBone foot = FigurePose.On(FigureBone.FootL, side), toes = FigurePose.On(FigureBone.ToesL, side);
        return new[] { now.Places.On(foot, new V3(0, b.Foot.Heel * 0.9, -b.Foot.High) * k), now.Places.On(toes, new V3(0, 0, -toe) * k), now.Places.On(toes, new V3(0, b.Foot.Ball - b.Foot.Tip, -toe) * k) };
    }

    internal static Measured Measure(FigureActor a, double from, double to, Func<V3, double>? ground = null, double each = 1 / 120.0)
    {
        var made = new Measured();
        ground ??= _ => 0;
        var begun = new Dictionary<(int, int), V3>();
        V3[]? before = null, speed = null;
        for (double t = from; t <= to; t += each)
        {
            var now = a.At(t);
            foreach (var wrong in FigureLimits.Broken(now.Pose)) if (made.Broken.Count < 12) made.Broken.Add($"{t:0.00}: {wrong}");
            for (int s = 0; s < 2; s++)
            {
                made.Off = Math.Max(made.Off, (now.Places.Of(FigurePose.On(FigureBone.FootL, s)) - now.Feet[s].Ankle).Length / a.Tall);
                var sole = Sole(now, s);
                for (int k = 0; k < sole.Length; k++)
                {
                    double over = sole[k].Z - ground(sole[k]);
                    made.Lowest = Math.Min(made.Lowest, over / a.Tall);
                    if (over > 0.0015 * a.Tall) { begun.Remove((s, k)); continue; }
                    if (!begun.TryGetValue((s, k), out var first)) begun[(s, k)] = sole[k];
                    else if (((sole[k] - first) with { Z = 0 }).Length / a.Tall is var slides && slides > made.Slides) (made.Slides, made.Slid) = (slides, $"{(s == 0 ? "left" : "right")} {new[] { "heel", "ball", "tip" }[k]} at {t:0.00}");
                }
            }
            var places = now.Places.Places;
            if (before is not null)
            {
                var v = places.Select((p, i) => (p - before[i]) / each).ToArray();
                for (int i = 0; i < v.Length; i++)
                {
                    made.Fastest = Math.Max(made.Fastest, v[i].Length);
                    if (speed is not null && (v[i] - speed[i]).Length is var jolt && jolt > made.Jolt) (made.Jolt, made.Jolted) = (jolt, $"{a.Bones.Movers[i].Bone} at {t:0.00}");
                }
                speed = v;
            }
            before = places;
        }
        return made;
    }

    /// <summary>Where a joint suddenly goes another way: told with what the hips, the feet and the knees do there.</summary>
    internal static IEnumerable<string> Jolts(FigureActor a, double from, double to, double least, double each = 1 / 120.0)
    {
        V3[]? before = null, speed = null;
        for (double t = from; t <= to; t += each)
        {
            var now = a.At(t);
            var places = now.Places.Places;
            var v = before is null ? null : places.Select((p, i) => (p - before[i]) / each).ToArray();
            if (v is not null && speed is not null)
            {
                var worst = Enumerable.Range(0, v.Length).MaxBy(i => (v[i] - speed[i]).Length);
                if ((v[worst] - speed[worst]).Length > least)
                {
                    string Leg(int s) { V3 j = now.Places.Of(FigurePose.On(FigureBone.ThighL, s)), f = now.Places.Of(FigurePose.On(FigureBone.FootL, s)); return $"{(f - j).Length / (a.Bones.Leg * a.Scale):0.0000} of its length, foot {now.Feet[s].Ankle} {now.Feet[s].Pitch:0.0}"; }
                    yield return $"{t:0.000} {a.Bones.Movers[worst].Bone} {speed[worst]} -> {v[worst]}; left {Leg(0)}; right {Leg(1)}; hips {now.Pose.Hips}";
                }
            }
            (before, speed) = (places, v);
        }
    }

    private void Tell(string what, Measured m) => told.WriteLine($"{what}: slides {m.Slides * 100:0.00} %, lowest {m.Lowest * 100:0.00} %, off {m.Off * 100:0.00} %, fastest {m.Fastest:0.0} m/s, jolt {m.Jolt:0.00} m/s ({m.Jolted}); {string.Join("; ", m.Broken)}");

    [Theory]
    [InlineData("grown", 2.6, null)]
    [InlineData("grown", 0.5, null)]
    [InlineData("grown", 4.0, 5.0)]
    [InlineData("kid", 2.0, null)]
    public void A_walk_does_not_slide(string build, double far, double? seconds)
    {
        var a = Actor(build == "kid" ? FigureBuild.Kid : FigureBuild.Grown, 90);
        a.Legs.Add(a.Gait.Walk(0.5, a.First, new[] { new V3(far, 0, 0) }, null, seconds));
        var m = Measure(a, 0, a.Legs[0].End + 0.5);
        Tell($"{build} walks {far} m in {a.Legs[0].End - 0.5:0.0} s with {a.Gait.Walks(far, seconds).Steps} steps", m);
        Assert.True(m.Slides < 0.01, $"slides {m.Slides:P2}");
        Assert.True(m.Lowest > -0.002, $"sinks {m.Lowest:P2}");
        Assert.Empty(m.Broken);
        Assert.True((a.At(a.Legs[0].End + 0.2).Carried.At - new V3(far, 0, 0)).Length < 1e-6);
        if (seconds is { } s) Assert.Equal(s, a.Legs[0].End - 0.5, 6);
    }

    [Theory]
    [InlineData("grown", 5.0, null)]
    [InlineData("grown", 9.0, 2.6)]
    [InlineData("grown", 1.5, null)]
    [InlineData("kid", 4.0, null)]
    public void A_run_leaves_the_ground_and_does_not_slide(string build, double far, double? seconds)
    {
        var a = Actor(build == "kid" ? FigureBuild.Kid : FigureBuild.Grown, 90);
        a.Legs.Add(a.Gait.Run(0.5, a.First, new[] { new V3(far, 0, 0) }, null, seconds));
        var m = Measure(a, 0, a.Legs[0].End + 0.5);
        Tell($"{build} runs {far} m in {a.Legs[0].End - 0.5:0.0} s with {a.Gait.Runs(far, seconds).Steps} steps", m);
        int air = 0;
        for (double t = 0.5; t < a.Legs[0].End; t += 0.01) { var now = a.At(t); if (Sole(now, 0).Concat(Sole(now, 1)).All(p => p.Z > 0.004)) air++; }
        told.WriteLine($"in the air {air / 100.0:0.00} s");
        Assert.True(m.Slides < 0.01, $"slides {m.Slides:P2}");
        Assert.True(m.Lowest > -0.003, $"sinks {m.Lowest:P2}");
        Assert.Empty(m.Broken);
        if (far > 3) Assert.True(air > 10);
    }

    [Theory]
    [InlineData(90)]
    [InlineData(-45)]
    [InlineData(180)]
    public void A_turn_goes_foot_by_foot(double by)
    {
        var a = Actor();
        a.Legs.Add(a.Gait.Turn(0.5, a.First, by, null));
        var m = Measure(a, 0, a.Legs[0].End + 0.5);
        Tell($"turns {by} in {a.Legs[0].End - 0.5:0.0} s", m);
        Assert.True(m.Slides < 0.01, $"slides {m.Slides:P2}");
        Assert.True(m.Lowest > -0.002);
        Assert.Empty(m.Broken);
        Assert.Equal(0, SolidStage.Nearer(0, a.At(a.Legs[0].End + 0.3).Yaw - by), 6);
    }

    [Theory]
    [InlineData(0.3, 0)]
    [InlineData(0.15, 0.8)]
    public void A_jump_is_as_long_in_the_air_as_gravity_lets_it(double high, double far)
    {
        var a = Actor(yaw: 90);
        a.Legs.Add(a.Gait.Jump(0.5, a.First, far > 0 ? new V3(far, 0, 0) : null, high));
        var m = Measure(a, 0, a.Legs[0].End + 0.5);
        Tell($"jumps {high} m high and {far} m far in {a.Legs[0].End - 0.5:0.0} s", m);
        double first = -1, last = -1, top = 0, stands = a.At(0).Places.Of(FigureBone.Hips).Z;
        for (double t = 0.5; t < a.Legs[0].End; t += 0.002) { var now = a.At(t); double low = Sole(now, 0).Concat(Sole(now, 1)).Min(p => p.Z); if (low > 0.002) { if (first < 0) first = t; last = t; } top = Math.Max(top, low); }
        told.WriteLine($"in the air {last - first:0.000} s, by gravity {FigureGait.Air(high):0.000} s, its soles at most {top:0.000} m up");
        Assert.InRange(last - first, FigureGait.Air(high) - 0.03, FigureGait.Air(high) + 0.03);
        Assert.True(m.Slides < 0.01, $"slides {m.Slides:P2}");
        Assert.True(m.Lowest > -0.002);
        Assert.Empty(m.Broken);
        _ = stands;
    }

    [Theory]
    [InlineData(0.45)]
    [InlineData(0.62)]
    [InlineData(0.0)]
    public void It_sits_down_and_gets_up(double seat)
    {
        var a = Actor(yaw: 90);
        a.Legs.Add(a.Gait.Sit(0.5, a.First, seat, null));
        a.Legs.Add(a.Gait.Rise(a.Legs[0].End + 0.8, a.Last, null));
        var m = Measure(a, 0, a.Legs[1].End + 0.5);
        Tell($"sits on {seat} m", m);
        Assert.True(m.Slides < 0.01, $"slides {m.Slides:P2}");
        Assert.Empty(m.Broken);
        Assert.Equal(seat + a.Gait.Bottom, a.At(a.Legs[0].End + 0.4).Places.Of(FigureBone.Hips).Z, 3);
        Assert.True((a.Last.At - a.First.At).Length < 1e-9);
    }
}
