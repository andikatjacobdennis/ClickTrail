using ClickTrail.Core.Video;
using Xunit;
using Xunit.Abstractions;
using static ClickTrail.Tests.SolidCharacterDoingTests;

namespace ClickTrail.Tests;

/// <summary>Two characters in contact, measured: their hands meet, their feet stay where they stand, and nobody goes through the other.</summary>
public sealed class SolidCharacterPairTests(ITestOutputHelper told)
{
    /// <summary>The skin of a hand (or of what is given) near a place.</summary>
    private static List<V3> Skin(Played p, string who, string slot, double t, V3 near, double within) => p.Points(who, slot, t).Where(q => (q - near).Length < within).ToList();

    private static V3 Palm(FigureActor a, int side, double t) => a.At(t).Places.Palm(side);

    /// <summary>How far two hands are from touching each other, and how far one is inside the other, where their palms meet.</summary>
    private static (double Off, double Gap, double Inside) Meet(Played p, string one, int hand, string two, int other, double t)
    {
        FigureActor a = p[one], b = p[two];
        V3 x = Palm(a, hand, t), y = Palm(b, other, t), n = (y - x).Unit, middle = (x + y) / 2;
        V3 looks = a.At(t).Places.TurnOf(FigurePose.On(FigureBone.HandL, hand)).Of(new V3(-FigurePose.Sign(hand), 0, 0));
        List<V3> mine = Skin(p, one, "skin", t, middle, 0.022 * a.Tall / 1.73 + 0.012), its = Skin(p, two, "skin", t, middle, 0.022 * b.Tall / 1.73 + 0.012);
        double top = mine.Max(q => (q - middle).Dot(n)), low = its.Min(q => (q - middle).Dot(n));
        return ((y - x - looks * (y - x).Dot(looks)).Length, Math.Max(0, low - top), Math.Max(0, top - low));
    }

    private void Tell(string what, FigureActor a, double from, double to, double slides = 0.01)
    {
        var m = SolidCharacterMoveTests.Measure(a, from, to);
        told.WriteLine($"{what} {a.Name}: slides {m.Slides * 100:0.00} % ({m.Slid}), lowest {m.Lowest * 100:0.00} %, off {m.Off * 100:0.00} %, fastest {m.Fastest:0.0} m/s, jolt {m.Jolt:0.00} ({m.Jolted}); {string.Join("; ", m.Broken)}");
        foreach (string jolt in SolidCharacterMoveTests.Jolts(a, from, to, 1.0 * Math.Sqrt(a.Tall / 1.73), 1 / 60.0)) told.WriteLine("   " + jolt);
        Assert.True(m.Slides < slides, $"{a.Name} slides {m.Slides * 100:0.00} % ({m.Slid})");
        Assert.True(m.Lowest > -0.004, $"{a.Name} sinks {m.Lowest * 100:0.00} %");
        Assert.Empty(m.Broken);
        Assert.True(m.Jolt < 1.4 * Math.Sqrt(a.Tall / 1.73), $"{a.Name} jolts by {m.Jolt:0.00} m/s ({m.Jolted})");
    }

    private static readonly (FigureBone X, FigureBone Y)[] Limbs =
    {
        (FigureBone.ThighL, FigureBone.ShinL), (FigureBone.ThighR, FigureBone.ShinR), (FigureBone.ShinL, FigureBone.FootL), (FigureBone.ShinR, FigureBone.FootR), (FigureBone.FootL, FigureBone.ToesL), (FigureBone.FootR, FigureBone.ToesR),
    };

    /// <summary>How thick the legs are, with what is worn on them, in nine places along each of their bones: measured from how it stands.</summary>
    private static double[][] Thick(Played p, string who, double t)
    {
        var at = p[who].At(t).Places;
        var skin = new[] { "trousers", "shoes" }.SelectMany(slot => p.Points(who, slot, t)).ToList();
        var thick = Limbs.Select(_ => new double[9]).ToArray();
        var many = Limbs.Select(_ => new int[9]).ToArray();
        foreach (V3 q in skin)
        {
            var near = Limbs.Select((l, i) =>
            {
                V3 a = at.Of(l.X), d = at.Of(l.Y) - a;
                double u = (q - a).Dot(d) / d.Dot(d);
                return (i, u, Far: (q - (a + d * Math.Clamp(u, 0, 1))).Length);
            }).MinBy(x => x.Far);
            if (near.u is < 0 or > 1 || near.Far > 0.14) continue;
            int bin = (int)Math.Round(near.u * 8);
            thick[near.i][bin] += near.Far;
            many[near.i][bin]++;
        }
        return thick.Select((l, i) => l.Select((far, k) => many[i][k] == 0 ? 0 : far / many[i][k]).ToArray()).ToArray();
    }

    /// <summary>How near two pairs of legs come to each other, from skin to skin: below 0 they are inside each other.</summary>
    private static (double Room, string Where) Apart(FigureActor a, double[][] wideA, FigureActor b, double[][] wideB, double t)
    {
        FigurePlaces p = a.At(t).Places, q = b.At(t).Places;
        (double Room, string Where) least = (double.MaxValue, "");
        for (int x = 0; x < Limbs.Length; x++)
            for (int y = 0; y < Limbs.Length; y++)
                for (int i = 0; i <= 8; i++)
                    for (int j = 0; j <= 8; j++)
                    {
                        double far = (p.Of(Limbs[x].X).To(p.Of(Limbs[x].Y), i / 8.0) - q.Of(Limbs[y].X).To(q.Of(Limbs[y].Y), j / 8.0)).Length - wideA[x][i] - wideB[y][j];
                        if (far < least.Room) least = (far, $"{Limbs[x].X} ({i}/8, {wideA[x][i] * 100:0.0} cm) - {Limbs[y].X} ({j}/8, {wideB[y][j] * 100:0.0} cm) at {t:0.00}");
                    }
        return least;
    }

    [Theory]
    [InlineData("grown", "grown")]
    [InlineData("grown", "kid")]
    [InlineData("kid", "kid")]
    public void Two_shake_hands(string one, string two)
    {
        var p = Play($$"""{ "characters": { "ann": { "rig": "sample:{{one}}", "at": [-1.4, 0] }, "ben": { "rig": "sample:{{two}}", "at": [0.8, 0.3] } }, "steps": [{ "do": "shake-hands", "target": "ben" }] }""");
        FigureActor a = p["ann"], b = p["ben"];
        var g = Assert.Single(a.Gestures, x => x.Does == "shake hands");
        double there = g.From + g.In / 0.55, leaves = g.To - 0.42 * 0.8, off = 0, gap = 0, inside = 0, high = double.MinValue, low = double.MaxValue;
        for (double t = there; t < leaves - 0.02; t += 0.1)
        {
            var (o, h, i) = Meet(p, "ann", 1, "ben", 1, t);
            (off, gap, inside) = (Math.Max(off, o), Math.Max(gap, h), Math.Max(inside, i));
            (high, low) = (Math.Max(high, Palm(a, 1, t).Z), Math.Min(low, Palm(a, 1, t).Z));
        }
        told.WriteLine($"{one} and {two}: from {there:0.0} to {leaves:0.0}: palms {off * 1000:0.0} mm from their places, gap {gap * 1000:0.0} mm, inside {inside * 1000:0.0} mm; they go {(high - low) * 100:0.0} cm up and down, at {(high + low) / 2:0.00} m");

        Tell("handshake", a, 0.4, leaves + 1.2);
        Tell("handshake", b, 0.4, leaves + 1.2);
        Assert.True(off < 0.003, $"the palms are {off * 1000:0.0} mm from their places");
        Assert.True(gap < 0.004 && inside < 0.0075, $"gap {gap * 1000:0.0} mm, inside {inside * 1000:0.0} mm");
        Assert.True(high - low > 0.02);
    }

    [Theory]
    [InlineData("grown", "grown", "")]
    [InlineData("kid", "kid", "")]
    [InlineData("grown", "kid", "")]
    [InlineData("grown", "grown", ", \"seconds\": 14")]
    public void Two_dance_hand_in_hand(string one, string two, string more)
    {
        var p = Play($$"""{ "characters": { "ann": { "rig": "sample:{{one}}", "at": [-1.2, 0] }, "ben": { "rig": "sample:{{two}}", "at": [0.6, 0.2] } }, "steps": [{ "do": "dance", "target": "ben"{{more}} }] }""", null, 22);
        FigureActor a = p["ann"], b = p["ben"];
        var legs = a.Legs.Single(l => l.Does == "dance");
        var held = a.Gestures.Where(x => x.Does == "dance").ToList();
        double there = held.Max(g => g.From + g.In / 0.55), leaves = held.Min(g => g.To) - 0.42 * 0.9, off = 0, gap = 0, inside = 0, back = 0, room = double.MaxValue;
        string near = "";
        bool close = one == two;
        double missed = 0;
        for (double t = there + 0.02; t < leaves - 0.02; t += 0.05) missed = Math.Max(missed, Math.Max(a.At(t).Missed.Max(), b.At(t).Missed.Max()));
        told.WriteLine($"the arms are {missed * 1000:0} mm too short; arm {a.At(5).Arm / a.Tall:0.000}");
        if (!close)
            foreach (int side in new[] { 0, 1 })
            {
                double at = (there + leaves) / 2;
                V3 Looks(FigureActor x, int s) => x.At(at).Places.TurnOf(FigurePose.On(FigureBone.HandL, s)).Of(new V3(-FigurePose.Sign(s), 0, 0));
                V3 Fingers(FigureActor x, int s) => x.At(at).Places.TurnOf(FigurePose.On(FigureBone.HandL, s)).Of(-V3.Up);
                told.WriteLine($"palms look {Looks(a, side)} and {Looks(b, 1 - side)}, fingers {Fingers(a, side)} and {Fingers(b, 1 - side)}, twist {a.At(at).Pose.Twist[side]:0} {b.At(at).Pose.Twist[1 - side]:0}");
            }
        for (double t = there + 0.02; t < leaves - 0.02; t += 0.17)
        {
            foreach (int side in close ? new[] { 0 } : new[] { 0, 1 }) { var (o, h, i) = Meet(p, "ann", side, "ben", 1 - side, t); (off, gap, inside) = (Math.Max(off, o), Math.Max(gap, h), Math.Max(inside, i)); }
            if (close)
            {
                // The skin of the palm lies on the shirt.
                var now = a.At(t);
                V3 palm = now.Places.TurnOf(FigureBone.HandR).Of(V3.Right), on = now.Places.Palm(1) + palm * (FigureSkin.Palm(a.Figure, 1) * a.Scale);
                back = Math.Max(back, p.Points("ben", "shirt", t).Min(q => (q - on).Length));
            }
        }
        double[][] thickA = Thick(p, "ann", 0.02), thickB = Thick(p, "ben", 0.02);
        for (double t = legs.Start - 0.3; t < legs.End + 0.3; t += 0.05) if (Apart(a, thickA, b, thickB, t) is var r && r.Room < room) (room, near) = r;
        double turned = b.Last.Yaw - (a.Last.Yaw + 180);
        told.WriteLine($"{one} and {two} dance {legs.End - legs.Start:0.0} s: palms {off * 1000:0.0} mm from their places, gap {gap * 1000:0.0} mm, inside {inside * 1000:0.0} mm, on the back {back * 1000:0.0} mm; between their legs {room * 100:0.0} cm ({near})");
        Tell("dance", a, 0.4, legs.End + 1.2);
        Tell("dance", b, 0.4, legs.End + 1.2);
        Assert.True(off < 0.007, $"the palms are {off * 1000:0.0} mm from their places");
        Assert.True(gap < 0.004 && inside < 0.0095, $"gap {gap * 1000:0.0} mm, inside {inside * 1000:0.0} mm");
        Assert.True(back < 0.014, $"the hand is {back * 1000:0.0} mm from the back");
        Assert.True(room > -0.01, $"their legs come {room * 100:0.0} cm near to each other: {near}");
        Assert.True(Math.Abs(SolidStage.Nearer(0, turned)) < 1, "they do not face each other at the end");
    }

    [Fact]
    public void One_lifts_the_other_and_sets_it_down_where_it_stood()
    {
        var p = Play("""{ "characters": { "ann": { "at": [-1.2, 0] }, "ben": { "rig": "sample:kid", "at": [0.4, 0.2] } }, "steps": [{ "do": "lift", "target": "ben" }] }""");
        FigureActor a = p["ann"], b = p["ben"];
        var legs = b.Legs.Single(l => l.Does == "lifted");
        double off = 0, on = 0, tips = double.MinValue, highest = 0, still = b.At(legs.Start - 0.01).Eyes.Z;
        for (double t = legs.Start; t <= legs.End; t += 0.1)
        {
            var now = a.At(t);
            for (int s = 0; s < 2; s++)
            {
                off = Math.Max(off, now.Missed[s]);
                V3 palm = now.Places.TurnOf(FigurePose.On(FigureBone.HandL, s)).Of(new V3(-FigurePose.Sign(s), 0, 0)), skin = now.Places.Palm(s) + palm * (FigureSkin.Palm(a.Figure, s) * a.Scale);
                on = Math.Max(on, p.Points("ben", "shirt", t).Min(q => (q - skin).Length));
            }
            highest = Math.Max(highest, b.At(t).Eyes.Z);
            // Both together are over the feet of the one who lifts.
            var load = a.Loads.Single().Is(t);
            V3 w = FigureReach.Weight(now.Places, (load.Share * 2, load.At)) with { Z = 0 };
            var feet = new List<V3>();
            for (int s = 0; s < 2; s++)
            {
                var turn = now.Places.TurnOf(FigurePose.On(FigureBone.FootL, s));
                foreach (var (x, y) in new[] { (-0.03, now.B.Foot.Heel), (0.03, now.B.Foot.Heel), (-0.05, -now.B.Foot.Ball), (0.05, -now.B.Foot.Ball), (0, -now.B.Foot.Tip) }) feet.Add((now.Places.Of(FigurePose.On(FigureBone.FootL, s)) + turn.Of(new V3(x, y, 0) * now.K)) with { Z = 0 });
            }
            var hull = FigureWays.Hull(feet);
            double edge = (w - FigureWays.Edge(hull, w)).Length;
            tips = Math.Max(tips, FigureWays.Inside(hull, w) ? -edge : edge);
        }

        told.WriteLine($"lifted {(highest - still) * 100:0} cm: hands {off * 1000:0.0} mm from their places, {on * 1000:0.0} mm from the ribs; the weight of both {-tips * 100:0.0} cm inside the feet");
        Tell("lift", a, 0.4, legs.End + 1.5);
        V3 before = b.At(legs.Start - 0.01).Feet[0].Ankle, after = b.At(legs.End + 0.01).Feet[0].Ankle;
        double low = double.MaxValue;
        for (double t = legs.Start; t < legs.End; t += 1 / 60.0) for (int s = 0; s < 2; s++) low = Math.Min(low, SolidCharacterMoveTests.Sole(b.At(t), s).Min(q => q.Z));
        var m = SolidCharacterMoveTests.Measure(b, legs.Start - 0.5, legs.End + 1.2);
        told.WriteLine($"the child: lowest {low * 1000:0.0} mm, back within {(before - after).Length * 1000:0.0} mm, jolt {m.Jolt:0.00} ({m.Jolted}), slides {m.Slides * 100:0.00} %; {string.Join("; ", m.Broken)}");
        Assert.True(highest - still > 0.3 && off < 0.004 && on < 0.015, $"lifted {(highest - still) * 100:0} cm, hands {off * 1000:0.0} mm off, {on * 1000:0.0} mm from the ribs");
        Assert.True(tips < 0, $"they tip over: {tips * 100:0.0} cm");
        Assert.True((before - after).Length < 1e-6 && low > -0.005, $"lowest {low * 1000:0.0} mm");
        Assert.Empty(m.Broken);
        Assert.True(m.Slides < 0.01 && m.Jolt < 0.5, $"slides {m.Slides * 100:0.00} % ({m.Slid}), jolts {m.Jolt:0.00} ({m.Jolted})");
    }

    [Theory]
    [InlineData("""{ "do": "shake-hands" }""", "\"target\"")]
    [InlineData("""{ "do": "dance", "target": "box" }""", "is not one")]
    [InlineData("""{ "do": "dance", "target": "ann" }""", "another character")]
    [InlineData("""{ "do": "lift", "target": "ben" }""", "too tall")]
    [InlineData("""{ "do": "shake-hands", "target": "rex" }""", "is none")]
    [InlineData("""{ "who": "rex", "do": "dance", "target": "ann" }""", "cannot do")]

    public void What_is_wrong_with_two_is_told(string step, string says) => FamilyCheck.Wrong(Scene($$"""{ "characters": { "ann": { }, "ben": { "at": [1, 0] }, "rex": { "rig": "sample:dog", "at": [2, 0] } }, "shapes": [{ "name": "box", "shape": "box", "size": 0.4, "at": [-1, 0, 0.2] }, { "name": "cup", "shape": "cylinder", "size": [0.04, 0.1], "at": [-0.4, -0.2, 0.05] }], "steps": [{{step}}] }"""), says);
}
