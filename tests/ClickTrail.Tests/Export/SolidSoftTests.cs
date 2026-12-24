using ClickTrail.Core.Video;
using Xunit;
using Xunit.Abstractions;
using static ClickTrail.Tests.SolidCharacterDoingTests;

namespace ClickTrail.Tests;

/// <summary>Shapes that give like jelly: what they do is measured on what is drawn.</summary>
public sealed class SolidSoftTests(ITestOutputHelper told)
{
    private static string N(double x) => x.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);

    private static List<V3> Drawn(SolidThing thing, double t)
    {
        var at = thing.At(t);
        return thing.Local(t).Parts.SelectMany(p => { var whole = at.After(p.At); return Enumerable.Range(0, p.Mesh.PointCount).Select(k => whole.Of(p.Mesh.Place(k))); }).ToList();
    }

    private static double Room(SolidThing thing, double t)
    {
        double all = 0;
        var at = thing.At(t);
        foreach (var p in thing.Local(t).Parts)
        {
            var whole = at.After(p.At);
            for (int i = 0; i < p.Mesh.Faces.Length; i += 3) { V3 a = whole.Of(p.Mesh.Place(p.Mesh.Faces[i])), b = whole.Of(p.Mesh.Place(p.Mesh.Faces[i + 1])), c = whole.Of(p.Mesh.Place(p.Mesh.Faces[i + 2])); all += a.Dot(b.Cross(c)) / 6; }
        }
        return all;
    }

    private static SolidThing Jelly(string shape, string steps, double seconds = 8, string more = "") => Play($$"""{ "shapes": [{ {{shape}}, "name": "jelly" }{{more}}], "steps": [{{steps}}] }""", null, seconds).Stage.Things.Single(x => x.Name == "jelly");

    [Theory]
    [InlineData("\"shape\": \"cube\", \"size\": 1", 1, 1, 0.09)]
    [InlineData("\"shape\": \"cube\", \"size\": 1", 1, 0.5, 0.05)]
    [InlineData("\"shape\": \"cube\", \"size\": 0.2", 0.2, 0.5, 0.05)]
    [InlineData("\"shape\": \"cube\", \"size\": 2", 2, 0.2, 0.03)]
    [InlineData("\"shape\": \"sphere\", \"size\": 0.5", 1, 0.7, 0.2)]
    [InlineData("\"shape\": \"cylinder\", \"size\": [0.4, 1]", 1, 0.6, 0.08)]
    public void It_swings_on_when_it_stops_and_comes_to_rest(string shape, double high, double soft, double sags)
    {
        double far = 2 * high;
        var thing = Jelly($"{shape}, \"soft\": {N(soft)}, \"at\": [{N(-far / 2)}, 0]", $$"""{ "at": 1, "move": { "jelly": [{{N(far / 2)}}, 0] }, "seconds": 0.7 }""");
        double stiff = Room(Jelly($"{shape}, \"at\": [0, 0]", ""), 0), lowest = 0, slips = 0, room = 0, fastest = 0;
        double rest = Drawn(thing, 0.5).Max(p => p.Z);
        double Lean(double t) { var all = Drawn(thing, t); double top = all.Max(p => p.Z); return all.Where(p => p.Z > top - 0.08 * high).Average(p => p.X) - thing.At(t).At.X; }
        for (double t = 0; t < 7; t += 1 / 30.0)
        {
            var all = Drawn(thing, t);
            lowest = Math.Min(lowest, all.Min(p => p.Z));
            var foot = all.Where(p => p.Z < 0.02 * high).ToList();
            slips = Math.Max(slips, foot.Count == 0 ? 9 : Math.Abs((foot.Min(p => p.X) + foot.Max(p => p.X)) / 2 - thing.At(t).At.X));
            room = Math.Max(room, Math.Abs(Room(thing, t) / stiff - 1));
        }
        var leans = Enumerable.Range(0, 300).Select(k => (T: 1.0 + k / 60.0, X: Lean(1.0 + k / 60.0))).ToList();
        double back = leans.Min(l => l.X), on = leans.Where(l => l.T > 1.35).Max(l => l.X), after = leans.Where(l => l.T > 5).Max(l => Math.Abs(l.X));
        var turns = leans.Where((l, k) => l.T > 1.75 && k > 0 && leans[k - 1].X < 0 != l.X < 0 && Math.Abs(l.X) < 1).Select(l => l.T).ToList();
        double beats = turns.Count > 2 ? (turns.Count - 1) / 2.0 / (turns[^1] - turns[0]) : 0;
        fastest = Drawn(thing, 6.9).Zip(Drawn(thing, 6.8)).Max(x => (x.First - x.Second).Length) / 0.1;
        told.WriteLine($"{shape} soft {soft}: rests {(1 - rest / high) * 100:0.0} % lower, top {-back / high * 100:0} % behind, then {on / high * 100:0} % ahead, swings {beats:0.0} times a second ({turns.Count} turns), after 3.3 s {after / high * 100:0.0} %, room {room * 100:0.0} % off, lowest {lowest / high * 100:0.00} %, foot {slips / high * 100:0.0} % off, at rest {fastest * 1000:0} mm/s");
        Assert.InRange(1 - rest / high, 0.002, sags);
        Assert.True(back < -0.03 * high && on > 0.02 * high);
        Assert.True(lowest > -0.0005 * high && slips < (shape.Contains("sphere") ? 0.16 : soft > 0.9 ? 0.1 : 0.03) * high && room < 0.03 && after < 0.015 * high && fastest < 0.03 * high);
    }

    [Theory]
    [InlineData("\"shape\": \"sphere\", \"size\": 0.5", 0.7, 1.0)]
    [InlineData("\"shape\": \"cube\", \"size\": 0.8", 0.4, 0.8)]
    public void It_flattens_where_it_lands_and_springs_back(string shape, double soft, double high)
    {
        var thing = Jelly($"{shape}, \"soft\": {N(soft)}, \"at\": [0, 0, {N(high / 2 + 1.2)}]", """{ "at": 1, "shift": { "jelly": [0, 0, -1.2] }, "ease": "in", "seconds": 0.5 }""");
        double lowest = 0, flat = 9, hops = 0, room = 0, stiff = Room(Jelly($"{shape}, \"at\": [0, 0]", ""), 0);
        for (double t = 0; t < 7; t += 1 / 60.0)
        {
            var all = Drawn(thing, t);
            double foot = all.Min(p => p.Z), tall = all.Max(p => p.Z) - foot;
            lowest = Math.Min(lowest, foot);
            room = Math.Max(room, Math.Abs(Room(thing, t) / stiff - 1));
            if (t > 1.45) flat = Math.Min(flat, tall);
            if (t > 1.6) hops = Math.Max(hops, foot);
        }
        double wide = Drawn(thing, 0.5).Max(p => p.X) * 2, before = Drawn(thing, 0.5) is var f ? f.Max(p => p.Z) - f.Min(p => p.Z) : 0;
        told.WriteLine($"{shape} soft {soft}: in the air {before / high:0.000} high and {wide / high:0.000} wide, lands with {(1 - flat / high) * 100:0} % less height, hops {hops * 100:0.0} cm, room {room * 100:0.0} % off, lowest {lowest * 1000:0.0} mm");
        Assert.True(Math.Abs(before / high - 1) < 0.01 && flat < 0.88 * high && flat > 0.45 * high && lowest > -0.0005 && room < 0.05);
    }

    [Fact]
    public void It_comes_in_and_grows_without_a_jolt()
    {
        var thing = Jelly("\"shape\": \"cube\", \"size\": 1, \"soft\": 0.8, \"at\": [0, 0]", """{ "at": 1, "show": "jelly" }, { "at": 3, "scale": { "jelly": 1.5 } }""", 7);
        double wide = 0, lowest = 0, fastest = 0;
        List<V3>? before = null;
        for (double t = 1.05; t < 6; t += 1 / 30.0)
        {
            var all = Drawn(thing, t);
            double size = thing.At(t).A.Length;
            wide = Math.Max(wide, Math.Max(all.Max(p => p.X) - all.Min(p => p.X), all.Max(p => p.Z) - all.Min(p => p.Z)) / size);
            lowest = Math.Min(lowest, all.Min(p => p.Z));
            if (before is not null) fastest = Math.Max(fastest, all.Zip(before).Max(x => (x.First - x.Second).Length) * 30);
            before = all;
        }
        told.WriteLine($"at most {wide:0.00} of its size, lowest {lowest * 1000:0.0} mm, fastest {fastest:0.0} units a second, at the end {before!.Max(p => p.Z):0.00} high");
        Assert.True(wide < 1.25 && lowest > -0.0005 && fastest < 6 && Math.Abs(before!.Max(p => p.Z) - 1.5) < 0.12);
    }

    [Fact]
    public void A_moment_is_the_same_however_it_is_reached()
    {
        SolidThing New() => Jelly("\"shape\": \"cube\", \"size\": 1, \"soft\": 0.8, \"at\": [-1, 0]", """{ "at": 1, "move": { "jelly": [1, 0] } }""");
        string Key(SolidThing x, double t) => string.Join("|", x.Local(t).Parts.Select(p => p.Mesh.Key));
        SolidThing one = New(), other = New();
        var times = Enumerable.Range(0, 60).Select(k => k * 0.07).ToList();
        var first = times.Select(t => Key(one, t)).ToList();
        var last = times.AsEnumerable().Reverse().Select(t => Key(other, t)).Reverse().ToList();
        Assert.Equal(first, last);
        Assert.True(first.Distinct().Count() > 20);
    }

    [Theory]
    [InlineData("""{ "shapes": [{ "shape": "cube", "soft": 3 }] }""", "from 0 (stiff) to 1 (like jelly)")]
    [InlineData("""{ "shapes": [{ "shape": "arrow", "soft": 0.5 }] }""", "arrow cannot be soft")]
    [InlineData("""{ "shapes": [{ "shape": "sphere", "soft": 0.5, "cut": "quarter" }] }""", "leave out \"cut\"")]
    [InlineData("""{ "shapes": [{ "shape": "cube", "name": "a", "soft": 0.5 }], "steps": [{ "unfold": "a" }] }""", "leave out \"unfold\"")]
    public void What_cannot_be_soft_is_told(string solid, string says) => FamilyCheck.Wrong(Scene(solid), says);

    [Fact]
    public async Task Soft_shapes_are_drawn_as_they_are_described() => await FamilyCheck.AllAsync(new[]
    {
        Scene("""{ "shapes": [{ "shape": "cube", "name": "jelly", "size": 1, "soft": 0.8, "at": [-1, 0], "label": "Jelly" }, { "shape": "sphere", "name": "ball", "size": 0.4, "soft": 0.6, "at": [1, 0, 1.6] }], "steps": [{ "move": { "jelly": [-0.4, 0] } }, { "shift": { "ball": [0, 0, -1.2] }, "ease": "in", "seconds": 0.5 }] }""", 7),
        Scene("""{ "characters": { "ann": { } }, "shapes": [{ "shape": "box", "name": "stool", "size": [0.4, 0.3, 0.4], "at": [0, -0.45, 0.2] }, { "shape": "sphere", "name": "ball", "size": 0.12, "soft": 0.6, "texture": "checks", "at": [0, -0.42, 0.52] }], "steps": [{ "do": "hold", "prop": "ball" }, { "do": "put", "prop": "ball", "to": "stool" }] }""", 11),
        Scene("""{ "look": "drawing", "shapes": [{ "shape": "cylinder", "name": "pudding", "size": [0.5, 0.7], "soft": 0.7 }, { "shape": "torus", "soft": 0.4 }], "steps": [{ "turn": { "pudding": 90 }, "seconds": 0.6 }] }""", 6),
    }, uprightToo: true);
}
