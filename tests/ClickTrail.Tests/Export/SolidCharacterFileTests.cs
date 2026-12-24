using System.IO;
using ClickTrail.Core.Video;
using Xunit;
using Xunit.Abstractions;

namespace ClickTrail.Tests;

/// <summary>Characters from model files, and recorded movements put on other bodies: measured against the figures they were made from.</summary>
public class SolidCharacterFileTests(ITestOutputHelper told) : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "ct-figures-" + Guid.NewGuid().ToString("N")[..8]);
    public void Dispose() { try { Directory.Delete(_folder, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }

    private static SolidFigure Figure(string file, Dictionary<string, string>? joints = null) => FigureRigs.Of(new SolidCharacter { Rig = file, Joints = joints }, out var wrong) ?? throw new InvalidOperationException(wrong);

    /// <summary>An actor that does a recorded movement from a second on, as a scene lets it.</summary>
    internal static (FigureActor Actor, FigureTake Take, double End) Plays(SolidFigure figure, FigureMotion m, double? seconds = null, double pace = 1, V3? to = null, double yaw = 0, double scale = 1, bool mirror = false)
    {
        var a = new FigureActor("ann", figure, scale, new FigureSpot(V3.Zero, yaw));
        const double from = 1;
        double start = from + FigureTake.Ahead(m, a.Gait, figure.Key, a.First, a.At(from).Pose, pace, mirror);
        var take = FigureTake.Of(m, a.Gait, figure.Key, a.First, seconds, pace, to, mirror);
        a.Legs.Add(take.Done(a, from, start));
        if (a.Last.Stance is not null) a.Legs.Add(a.Gait.Settles(a.Legs[^1].End, a.Last));
        a.Forget();
        return (a, take, a.Legs[^1].End);
    }

    private void Tell(string what, SolidCharacterMoveTests.Measured m) => told.WriteLine($"{what}: slides {m.Slides * 100:0.00} % ({m.Slid}), lowest {m.Lowest * 100:0.00} %, off {m.Off * 100:0.00} %, fastest {m.Fastest:0.0} m/s, jolt {m.Jolt:0.00} m/s ({m.Jolted}); {string.Join("; ", m.Broken)}");

    [Fact]
    public void Joints_are_told_from_their_names_in_every_usual_spelling()
    {
        var b = FigureOwn.Of(FigureBuild.Kid).Bones;
        var own = FigureNames.Find(b.Skeleton, null, out _);
        foreach (var style in FigureSamples.Styles)
        {
            var names = FigureSamples.Names(b, style);
            var other = new SolidSkeleton(b.Skeleton.Joints.Select((j, k) => j with { Name = names[k] }).ToList());
            var found = FigureNames.Find(other, null, out var wrong);
            Assert.True(wrong is null, $"{style}: {wrong}");
            foreach (var (bone, joint) in own) Assert.True(found.GetValueOrDefault(bone, -1) == joint, $"{style}: {bone} is {(found.TryGetValue(bone, out int at) ? names[at] : "not found")}, not {names[joint]}");
        }
    }

    [Theory]
    [InlineData("words", 1)]
    [InlineData("dots", 100)]
    [InlineData("lines", 1)]
    [InlineData("camel", 1)]
    public void A_person_from_a_file_takes_up_poses_like_the_one_it_was_made_from(string style, double measure)
    {
        var own = FigureOwn.Of(FigureSamples.Long);
        var read = Figure(FigureSamples.Person(_folder, style + ".glb", style, FigureSamples.Long, measure));
        Assert.False(read.Own);
        Assert.Equal(own.Bones.Tall, read.Bones.Tall, 2);
        Assert.Equal(own.Bones.HipsHigh, read.Bones.HipsHigh, 2);
        Assert.Equal(own.Bones.Foot.Tip, read.Bones.Foot.Tip, 2);
        Assert.Equal("shirt", read.Wears);
        Assert.Equal(new[] { "blinkL", "blinkR", "open", "press", "round", "sad", "smile", "tongue", "tuck", "wide" }, read.Faces.Shapes.Keys.Order(StringComparer.Ordinal));
        var dance = FigureSamples.Dance(FigureSamples.Long);
        double most = 0, skin = 0;
        int near = 0, all = 0;
        foreach (double t in new[] { 0, 1.3, 2.2, 3.1 })
        {
            var pose = dance.Pose(t);
            FigurePlaces p = own.Bones.Place(pose, 1), q = read.Bones.Place(pose, 1);
            foreach (var bone in Enum.GetValues<FigureBone>()) if (own.Bones.Has(bone) && read.Bones.Has(bone)) most = Math.Max(most, (p.Of(bone) - q.Of(bone)).Length);
            for (int s = 0; s < 2; s++) for (int f = 0; f < 5; f++) most = Math.Max(most, (p.Tip(s, f) - q.Tip(s, f)).Length * 0.4);
            var a = own.Posed(own.Bones.Joints(p));
            var b = read.Posed(read.Bones.Joints(q));
            Assert.Equal(a.Count, b.Count);
            for (int k = 0; k < a.Count; k++)
                for (int i = 0; i < a[k].Points.Length; i += SolidMesh.Stride * 7)
                {
                    var (x, y) = (a[k].Points, b[k].Points);
                    double off = new V3(x[i] - y[i], x[i + 1] - y[i + 1], x[i + 2] - y[i + 2]).Length;
                    skin = Math.Max(skin, off);
                    all++;
                    if (off < 0.004) near++;
                }
        }
        told.WriteLine($"{style}: joints up to {most * 1000:0.0} mm off, points {skin * 1000:0.0} mm, {near * 100.0 / all:0.0} % of them less than 4 mm");
        Assert.True(most < 0.001, $"a joint is {most * 1000:0.0} mm off");
        // It was written with its arms stretched out, and skins of files bend in the usual way, which makes elbows and armpits a little thinner; its lids are open.
        Assert.True(skin < 0.025, $"a point is {skin * 1000:0.0} mm off");
        Assert.True(near > 0.93 * all, $"only {near} of {all} points are where they were");
    }

    [Fact]
    public void Movements_in_a_file_are_read_by_every_figure()
    {
        var walk = FigureSamples.Walk(FigureSamples.Long, 4, onTheSpot: true);
        string file = FigureSamples.Person(_folder, "moves.glb", "words", FigureSamples.Long, 1, new Dictionary<string, FigureSamples.Recorded> { ["Walk"] = walk, ["Dance"] = FigureSamples.Dance(FigureSamples.Long), ["Pick up"] = FigureSamples.Bends(FigureSamples.Long) });
        var motions = FigureMotion.Of(file, out var wrong);
        Assert.Null(wrong);
        Assert.Equal(new[] { "Walk", "Dance", "Pick up" }, motions.Select(m => m.Name));
        foreach (var figure in new[] { Figure(file), FigureOwn.Of(FigureBuild.Grown), FigureOwn.Of(FigureBuild.Kid) })
            foreach (var motion in motions)
            {
                var (a, take, end) = Plays(figure, motion);
                var m = SolidCharacterMoveTests.Measure(a, 0.5, end + 0.8);
                Tell($"{figure.Key[..Math.Min(18, figure.Key.Length)]} {motion.Name}, {take.Far:0.00} m", m);
                Assert.True(m.Slides < 0.01, $"{motion.Name} slides {m.Slides:P2}");
                Assert.True(m.Lowest > -0.004, $"{motion.Name} sinks {m.Lowest:P2}");
                Assert.Empty(m.Broken);
            }
    }

    [Fact]
    public void A_recorded_movement_is_cleaned_and_its_feet_stay()
    {
        foreach (var (what, moves, style) in new[] { ("dance", FigureSamples.Dance(FigureSamples.Long), "words"), ("walk", FigureSamples.Walk(FigureSamples.Long, 3), "lines"), ("pick up", FigureSamples.Bends(FigureSamples.Long), "camel") })
        {
            var clean = FigureMotion.Of(FigureSamples.Bvh(_folder, what + " clean.bvh", FigureSamples.Long, moves, null, style), out var w1);
            var rough = FigureMotion.Of(FigureSamples.Bvh(_folder, what + " rough.bvh", FigureSamples.Long, moves, new(1.2, 40, 0.03), style), out var w2);
            Assert.Null(w1); Assert.Null(w2);
            foreach (var figure in new[] { FigureOwn.Of(FigureBuild.Grown), FigureOwn.Of(FigureBuild.Kid) })
            {
                var (a, take, end) = Plays(figure, clean[0]);
                var m = SolidCharacterMoveTests.Measure(a, 0.5, end + 0.8);
                Tell($"{what} clean on {figure.Bones.Tall:0.00}, {take.Far:0.00} m", m);
                var (b, take2, end2) = Plays(figure, rough[0]);
                var n = SolidCharacterMoveTests.Measure(b, 0.5, end2 + 0.8);
                Tell($"{what} rough on {figure.Bones.Tall:0.00}, {take2.Far:0.00} m", n);
                double Jerks(Func<double, FigurePlaces> at, double from, double to)
                {
                    double most = 0;
                    for (double t = from; t < to; t += 1 / 60.0)
                    {
                        FigurePlaces p = at(t - 1 / 60.0), q = at(t), r = at(t + 1 / 60.0);
                        foreach (var bone in new[] { FigureBone.ShinL, FigureBone.ShinR, FigureBone.HandL, FigureBone.HandR }) most = Math.Max(most, (p.Of(bone) + r.Of(bone) - q.Of(bone) * 2).Length * 60);
                    }
                    return most / a.Bones.Leg;
                }
                var source = FigureOwn.Of(FigureSamples.Long).Bones;
                told.WriteLine($"   most sudden change, in legs a second: recorded {Jerks(t => source.Place(moves.Pose(t), a.Bones.Leg / source.Leg), 0.05, moves.Seconds - 0.05):0.00}, clean {Jerks(t => a.At(t).Places, 0.6, end + 0.7):0.00}, rough {Jerks(t => b.At(t).Places, 0.6, end2 + 0.7):0.00}");
                double off = 0, far = 0;
                int count = 0;
                for (double t = 1.6; t < end - 1; t += 0.05, count++)
                {
                    FigurePlaces p = a.At(t).Places, q = b.At(t).Places;
                    double most = new[] { FigureBone.HandL, FigureBone.HandR, FigureBone.Head, FigureBone.FootL, FigureBone.FootR }.Max(x => ((p.Of(x) - p.Of(FigureBone.Hips)) - (q.Of(x) - q.Of(FigureBone.Hips))).Length);
                    off += most; far = Math.Max(far, most);
                }
                told.WriteLine($"   the rough one is {off / count * 100:0.0} cm off, at most {far * 100:0.0} cm");
                foreach (var x in new[] { m, n })
                {
                    Assert.True(x.Slides < 0.01, $"{what} slides {x.Slides:P2}");
                    Assert.True(x.Lowest > -0.004, $"{what} sinks {x.Lowest:P2}");
                    Assert.Empty(x.Broken);
                }
            }
        }
    }
}
