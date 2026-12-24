using ClickTrail.Core.Video;
using Xunit;
using Xunit.Abstractions;
using static ClickTrail.Tests.SolidCharacterDoingTests;

namespace ClickTrail.Tests;

/// <summary>A dog walks, trots, turns, jumps, sits and lies: no paw slides, no leg is too short, nothing goes into the ground.</summary>
public sealed class SolidCharacterBeastTests(ITestOutputHelper told)
{
    private static readonly string[] Paws = { "pawHL", "pawHR", "pawFL", "pawFR" };

    [Theory]
    [InlineData("walks a way", """{ "do": "walk", "to": [3, 0] }""", 1)]
    [InlineData("walks round a corner", """{ "do": "walk", "through": [[1.5, 0]], "to": [1.5, -1.6], "facing": "left" }""", 1)]
    [InlineData("goes one step", """{ "do": "walk", "to": [0.4, 0] }""", 1)]
    [InlineData("runs", """{ "do": "run", "to": [5, 0] }""", 1)]
    [InlineData("a small one runs", """{ "do": "run", "to": [2.5, 0] }""", 0.35)]
    [InlineData("a slow walk", """{ "do": "walk", "to": [2, 0], "seconds": 5 }""", 1)]
    [InlineData("turns round", """{ "do": "turn", "facing": "right" }, { "do": "turn", "facing": "left" }""", 1)]
    [InlineData("jumps", """{ "do": "jump" }, { "do": "jump", "to": [1.0, 0], "height": 0.3 }""", 1)]
    [InlineData("sits and gets up", """{ "do": "sit" }, { "do": "wait" }, { "do": "stand" }""", 1)]
    [InlineData("lies down and gets up", """{ "do": "lie" }, { "do": "wait" }, { "do": "stand" }""", 1)]
    [InlineData("sits, then lies", """{ "do": "sit" }, { "do": "lie" }, { "do": "wag" }, { "do": "walk", "to": [1, 0] }""", 1)]
    public void Its_paws_stand_where_they_are_put(string what, string steps, double size)
    {
        var p = Play($$"""{ "characters": { "rex": { "rig": "sample:dog", "size": {{Solids.Number(0.822 * size, 4)}}, "facing": "right" } }, "steps": [{{steps}}] }""", null, 14);
        Assert.Empty(p.Stage.Wrong);
        var a = p.Roles[0].Actor;
        var beast = a.Bones.Beast!;
        double slides = 0, misses = 0, fast = 0, low = double.MaxValue, bends = double.MaxValue, jolt = 0;
        string worst = "", quick = "", under = "";
        Placing[]? was = null, wasBefore = null;
        var stood = new V3?[4];
        double end = a.Legs[^1].End + 0.5;
        const double step = 1 / 120.0;
        for (int n = 0; n * step < end; n++)
        {
            double t = n * step;
            var joints = beast.Joints(a, t, true, out var missed);
            for (int i = 0; i < 4; i++)
            {
                V3 at = joints[beast.Of(Paws[i])].At;
                bool stands = a.Going(t)?.Paws is not { } goes || goes.Paw(i, t).Swings == 0;
                if (stands) { stood[i] ??= at; if (((at - stood[i]!.Value) with { Z = 0 }).Length is var far && far > slides) (slides, worst) = (far, $"{Paws[i]} at {t:0.00}"); }
                else stood[i] = null;
                if (missed[i] > misses) misses = missed[i];
            }
            if (was is not null && wasBefore is not null)
                foreach (string name in new[] { "head", "chest", "hips", "foreL", "wristL", "shinL", "hockL", "foreR", "wristR", "shinR", "hockR" })
                {
                    int j = beast.Of(name);
                    double v = (joints[j].At - was[j].At).Length / step, w = ((joints[j].At - was[j].At) - (was[j].At - wasBefore[j].At)).Length / step;
                    if (v > fast) (fast, quick) = (v, $"{name} at {t:0.00}");
                    jolt = Math.Max(jolt, w);
                }
            foreach (var (from, mid, to) in new[] { ("upperL", "foreL", "wristL"), ("thighL", "shinL", "hockL"), ("upperR", "foreR", "wristR"), ("thighR", "shinR", "hockR") })
            {
                V3 x = joints[beast.Of(from)].At - joints[beast.Of(mid)].At, y = joints[beast.Of(to)].At - joints[beast.Of(mid)].At;
                bends = Math.Min(bends, Math.Acos(Math.Clamp(x.Unit.Dot(y.Unit), -1, 1)) * 180 / Math.PI);
            }
            if (n % 12 == 0)
                foreach (var mesh in a.Figure.Posed(joints))
                    for (int q = 2; q < mesh.Points.Length; q += SolidMesh.Stride) if (mesh.Points[q] < low) (low, under) = (mesh.Points[q], $"{mesh.Key.Split(' ')[2]} at {t:0.00} ({mesh.Points[q - 2]:0.00} {mesh.Points[q - 1]:0.00})");
            (wasBefore, was) = (was, joints);
        }
        double tall = a.Tall;
        told.WriteLine($"{what}: slides {slides / tall * 100:0.00} % ({worst}), a leg misses {misses * 1000 / size:0.0} mm, lowest {low / tall * 100:0.00} % ({under}), fastest {fast / size:0.0} m/s ({quick}), jolt {jolt / size:0.00} m/s, sharpest bend {bends:0} degrees; {end:0.0} s, {a.Figure.Parts.Sum(x => x.Mesh.Faces.Length / 3)} triangles");
        Assert.True(slides < 0.005 * tall, $"a paw slides {slides / tall * 100:0.00} %");
        Assert.True(misses < 0.004 * size, $"a leg is {misses * 1000:0.0} mm too short");
        Assert.True(low > -0.012 * tall, $"it goes {-low / tall * 100:0.00} % into the ground");
        Assert.True(jolt < 3.6 * Math.Sqrt(size), $"it jolts by {jolt:0.00} m/s");
    }
}
