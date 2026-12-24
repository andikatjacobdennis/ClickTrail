using System.Numerics;

namespace ClickTrail.Core.Video;

/// <summary>A round stick that something soft cannot go into: an arm, a leg, one side of the trunk.</summary>
internal readonly record struct SoftLimb(V3 A, V3 B, double Ra, double Rb)
{
    /// <summary>It is outside of what it meets: it presses that to the body, and never holds it up.</summary>
    public bool Outer { get; init; }
    public SoftLimb To(SoftLimb b, double u) => new(A.To(b.A, u), B.To(b.B, u), Ra + (b.Ra - Ra) * u, Rb + (b.Rb - Rb) * u);
}

/// <summary>What something soft meets at a moment.</summary>
/// <param name="Held">Where those of its points are that are held, in their order.</param>
/// <param name="Limbs">The body it hangs on.</param>
/// <param name="Goals">Where its points would be if it were stiff (for what has a shape of its own, as hair and tails have); else null.</param>
/// <param name="Ground">How high the ground is under it.</param>
/// <param name="Boxes">Things that stand near it: a seat.</param>
internal sealed record SoftFrame(V3[] Held, SoftLimb[] Limbs, V3[]? Goals = null, double Ground = double.NegativeInfinity, SoftBox[]? Boxes = null);

/// <summary>A thing that something soft lies on, as the box it fills: its middle, its three ways (each 1 long) and half its size along them.</summary>
internal readonly record struct SoftBox(V3 At, V3 X, V3 Y, V3 Z, V3 Half)
{
    /// <summary>The box round a thing on the stage, in its own measures; null when it has none.</summary>
    public static (V3 Middle, V3 Half)? Round(SolidThing thing)
    {
        double lx = double.MaxValue, ly = lx, lz = lx, hx = double.MinValue, hy = hx, hz = hx;
        foreach (var part in thing.Local(0).Parts)
            for (int k = 0; k < 8; k++)
            {
                V3 p = part.At.Of(new((k & 1) == 0 ? part.Mesh.Low.X : part.Mesh.High.X, (k & 2) == 0 ? part.Mesh.Low.Y : part.Mesh.High.Y, (k & 4) == 0 ? part.Mesh.Low.Z : part.Mesh.High.Z));
                (lx, ly, lz, hx, hy, hz) = (Math.Min(lx, p.X), Math.Min(ly, p.Y), Math.Min(lz, p.Z), Math.Max(hx, p.X), Math.Max(hy, p.Y), Math.Max(hz, p.Z));
            }
        return hx < lx ? null : (new V3(lx + hx, ly + hy, lz + hz) / 2, new V3(hx - lx, hy - ly, hz - lz) / 2);
    }

    /// <summary>It where the thing stands now.</summary>
    public static SoftBox Of((V3 Middle, V3 Half) own, Placing at) => new(at.Of(own.Middle), at.A.Unit, at.B.Unit, at.C.Unit, new(own.Half.X * at.A.Length, own.Half.Y * at.B.Length, own.Half.Z * at.C.Length));

    public V3 In(V3 p) { V3 d = p - At; return new(d.Dot(X), d.Dot(Y), d.Dot(Z)); }
    public bool Holds(V3 p, double more) { V3 q = In(p); return Math.Abs(q.X) < Half.X + more && Math.Abs(q.Y) < Half.Y + more && Math.Abs(q.Z) < Half.Z + more; }
}

/// <summary>
/// Points with a weight that are tied to each other and hang on something that moves: cloth, hair, a tail. They are worked
/// out in fixed steps from the start of the scene on, and how they were every half second is kept. So they are the same at
/// a moment however that moment is reached: one frame after the other, in pieces, or alone.
/// </summary>
internal sealed class SoftPoints
{
    /// <summary>A line between two points that keeps its length.</summary>
    /// <param name="Soft">How much it gives: 0 is a wire.</param>
    /// <param name="Slack">It may become shorter, but not longer.</param>
    internal readonly record struct Tie(int A, int B, double Long, double Soft = 0, bool Slack = false);

    /// <summary>Steps a second, each made of so many small ones, and how many steps lie between two states that are kept.</summary>
    internal const int Rate = 60, Fine = 10, Each = 30;
    private const double Small = 1.0 / (Rate * Fine), Falls = 9.81;

    /// <summary>Where the points are before anything has settled.</summary>
    public required V3[] First { get; init; }
    /// <summary>The numbers of those that are held.</summary>
    public required int[] Holds { get; init; }
    public required Tie[] Ties { get; init; }
    /// <summary>What it meets at a step of the scene (its number at <see cref="Rate"/> a second).</summary>
    public required Func<int, SoftFrame> Meets { get; init; }
    /// <summary>How thick each point is: so far it stays away from the body and the ground.</summary>
    public required double[] Thick { get; init; }
    /// <summary>How strongly each point is drawn to where it would be if it were stiff.</summary>
    public double[]? Pull { get; init; }
    /// <summary>How much of its speed the air takes away in a second.</summary>
    public double Air { get; init; } = 0.9;
    /// <summary>What the air takes away across its surface, when it has one.</summary>
    public double Across { get; init; } = 5;
    /// <summary>Its surface: for each point the way it faces.</summary>
    public Action<V3[], V3[]>? Faces { get; init; }
    /// <summary>How much of a slip along the body is held back.</summary>
    public double Rubs { get; init; } = 0.35;
    /// <summary>How long it hangs still before the scene begins, in seconds.</summary>
    public double Settles { get; init; } = 7;
    /// <summary>How often its threads are gone through in each small step.</summary>
    public int Rounds { get; init; } = 1;

    private sealed record State(int K, V3[] P, V3[] V);

    private readonly object _one = new();
    private readonly List<State> _kept = new();
    private State? _now, _before;
    private (int K, SoftFrame Is)? _met;

    private SoftFrame Met(int k)
    {
        if (_met is { } m && m.K == k) return m.Is;
        var made = Meets(k);
        _met = (k, made);
        return made;
    }

    /// <summary>Where its points are at a moment of the scene.</summary>
    public V3[] At(double t)
    {
        double steps = Math.Max(0, t) * Rate;
        int k = (int)Math.Floor(steps + 1e-7);
        double u = Math.Max(0, steps - k);
        lock (_one)
        {
            var a = Of(k);
            if (u < 1e-6) return a.P;
            var b = Of(k + 1);
            var made = new V3[a.P.Length];
            for (int i = 0; i < made.Length; i++) made[i] = a.P[i].To(b.P[i], u);
            return made;
        }
    }

    private State Of(int k)
    {
        if (_now?.K == k) return _now;
        if (_before?.K == k) return _before;
        if (_kept.Count == 0) _kept.Add(Settled());
        var at = _kept[Math.Min(k / Each, _kept.Count - 1)];
        if (_now is { } now && now.K < k && now.K > at.K) at = now;
        while (at.K < k)
        {
            var next = Step(at, Met(at.K), Met(at.K + 1), at.K + 1, Air);
            if (next.K % Each == 0 && next.K / Each == _kept.Count) _kept.Add(next);
            (_before, _now, at) = (at, next, next);
        }
        return at;
    }

    /// <summary>It hangs on the body as that stands at the start, until it is calm.</summary>
    private State Settled()
    {
        var still = Met(0);
        var at = new State(0, First.ToArray(), new V3[First.Length]);
        int many = (int)(Settles * Rate);
        // Through thick air at first, and at the end as it is in the scene.
        for (int k = 0; k < many; k++) at = Step(at, still, still, 0, Air + 5 * Math.Max(0, 1 - 2.0 * k / Math.Max(1, many)));
        return at with { V = new V3[First.Length] };
    }

    /// <summary>A line as it is reckoned with: how much of what is missing or too much each end takes.</summary>
    private readonly record struct Pulls(int A, int B, float Long, float First, float Second, bool Slack);

    /// <summary>Stiff ones first: only they are gone through more than once.</summary>
    private Pulls[]? _stiff, _give;

    private void Ready()
    {
        if (_stiff is not null) return;
        var held = Holds.ToHashSet();
        double soft = 1 / (Small * Small);
        Pulls[] Of(Func<Tie, bool> which) => Ties.Where(t => which(t) && !(held.Contains(t.A) && held.Contains(t.B))).Select(t =>
        {
            double a = held.Contains(t.A) ? 0 : 1, b = held.Contains(t.B) ? 0 : 1, all = a + b + t.Soft * soft;
            return new Pulls(t.A, t.B, (float)t.Long, (float)(a / all), (float)(b / all), t.Slack);
        }).ToArray();
        _give = Of(t => t.Soft >= 1e-6);
        _stiff = Of(t => t.Soft < 1e-6);
    }

    private static void Pull_(Pulls[] ties, Vector3[] p)
    {
        foreach (ref readonly var tie in ties.AsSpan())
        {
            ref var a = ref p[tie.A];
            ref var b = ref p[tie.B];
            var d = b - a;
            float far = d.Length(), off = far - tie.Long;
            if (tie.Slack && off <= 0 || far < 1e-7f) continue;
            d *= off / far;
            a += d * tie.First;
            b -= d * tie.Second;
        }
    }

    private static Vector3 Of(V3 v) => new((float)v.X, (float)v.Y, (float)v.Z);

    /// <summary>A limb and how it goes on in one step.</summary>
    private readonly record struct Meeting(Vector3 A, Vector3 B, Vector3 GoA, Vector3 GoB, float Ra, float Rb, bool Outer);

    /// <summary>Which way the body is from a place, of the limbs that are not outside.</summary>
    private static Vector3 Inward(Meeting[] limbs, Vector3 p, float at)
    {
        float least = float.MaxValue;
        var to = Vector3.Zero;
        foreach (ref readonly var limb in limbs.AsSpan())
        {
            if (limb.Outer) continue;
            Vector3 start = limb.A + limb.GoA * at, along = limb.B + limb.GoB * at - start, d = p - start;
            float w = Math.Clamp(Vector3.Dot(d, along) / Math.Max(1e-12f, along.LengthSquared()), 0, 1);
            d = along * w - d;
            if (d.Length() - limb.Ra is var far && far < least) (least, to) = (far, d);
        }
        return to;
    }

    private State Step(State was, SoftFrame a, SoftFrame b, int number, double airs)
    {
        Ready();
        int many = was.P.Length;
        const float small = (float)Small, falls = (float)(Falls * Small);
        float air = (float)airs, across = (float)(1 - 1 / (1 + Across * Small)), rubs = (float)Rubs;
        // It is reckoned from a place near it, so that the numbers stay small wherever it is.
        V3 from = a.Held[0];
        var p = new Vector3[many];
        var v = new Vector3[many];
        var q = new Vector3[many];
        for (int i = 0; i < many; i++) { p[i] = Of(was.P[i] - from); v[i] = Of(was.V[i]); }
        var free = new bool[many];
        Array.Fill(free, true);
        foreach (int i in Holds) free[i] = false;
        Vector3[]? ways = null;
        if (Faces is not null) { var facing = new V3[many]; Faces(was.P, facing); ways = facing.Select(Of).ToArray(); }
        var limbs = new Meeting[a.Limbs.Length];
        for (int l = 0; l < limbs.Length; l++) limbs[l] = new(Of(a.Limbs[l].A - from), Of(a.Limbs[l].B - from), Of((b.Limbs[l].A - a.Limbs[l].A) * Rate), Of((b.Limbs[l].B - a.Limbs[l].B) * Rate), (float)a.Limbs[l].Ra, (float)a.Limbs[l].Rb, a.Limbs[l].Outer);
        // Which limbs each point can meet in this step at all.
        var near = new List<(int Point, int Limb)>();
        for (int l = 0; l < limbs.Length; l++)
        {
            var limb = limbs[l];
            Vector3 along = limb.B - limb.A, middle = (limb.A + limb.B) / 2;
            float fast = Math.Max(limb.GoA.Length(), limb.GoB.Length()), wide = along.Length() / 2 + Math.Max(limb.Ra, limb.Rb), ll = Math.Max(1e-12f, along.LengthSquared());
            for (int i = 0; i < many; i++)
            {
                if (!free[i]) continue;
                float room = 0.012f + (v[i].Length() + fast + 0.3f) / Rate + (float)Thick[i];
                var d = p[i] - middle;
                if (d.LengthSquared() > (wide + room) * (wide + room)) continue;
                float w = Math.Clamp(Vector3.Dot(p[i] - limb.A, along) / ll, 0, 1);
                if ((p[i] - limb.A - along * w).Length() < limb.Ra + (limb.Rb - limb.Ra) * w + room) near.Add((i, l));
            }
        }
        // The things it can lie on.
        var on = new List<(int Point, int Box)>();
        var boxes = b.Boxes ?? Array.Empty<SoftBox>();
        for (int l = 0; l < boxes.Length; l++) for (int i = 0; i < many; i++) if (free[i] && boxes[l].Holds(was.P[i], 0.03 + was.V[i].Length / Rate + Thick[i])) on.Add((i, l));
        var held0 = a.Held.Select(h => Of(h - from)).ToArray();
        var held1 = b.Held.Select(h => Of(h - from)).ToArray();
        Vector3[]? goals = null, moves = null;
        if (Pull is not null && a.Goals is not null && b.Goals is not null) { goals = a.Goals.Select(g => Of(g - from)).ToArray(); moves = a.Goals.Zip(b.Goals, (x, y) => Of((y - x) * Rate)).ToArray(); }
        var metWay = new Vector3[many];
        var metGoes = new Vector3[many];
        var pinched = new bool[many];
        float ground0 = (float)Math.Max(-1e6, a.Ground - from.Z), ground1 = (float)Math.Max(-1e6, b.Ground - from.Z);
        for (int s = 0; s < Fine; s++)
        {
            float u = (s + 1f) / Fine, at = u / Rate;
            for (int i = 0; i < many; i++)
            {
                q[i] = p[i];
                if (!free[i]) continue;
                var go = v[i];
                go.Z -= falls;
                if (goals is not null && Pull![i] > 0)
                {
                    // It is drawn back to its shape like by a spring that does not swing for long.
                    float pull = (float)Pull[i], calm = 0.55f * MathF.Sqrt(pull);
                    go = (go + ((goals[i] + moves![i] * at - p[i]) * pull + moves[i] * calm) * small) / (1 + calm * small);
                }
                // What hardly moves comes to rest: threads rub on each other.
                go /= 1 + (air + 14 / (1 + go.LengthSquared() / 0.0016f)) * small;
                if (ways is not null) go -= ways[i] * (Vector3.Dot(go, ways[i]) * across);
                float fast = go.LengthSquared();
                if (fast > 225) go *= 15 / MathF.Sqrt(fast);
                p[i] += go * small;
            }
            for (int h = 0; h < Holds.Length; h++) p[Holds[h]] = Vector3.Lerp(held0[h], held1[h], u);
            Pull_(_give!, p);
            for (int round = 0; round < Rounds; round++) Pull_(_stiff!, p);
            Array.Clear(metWay);
            Array.Clear(pinched);
            foreach (var (i, l) in near)
            {
                ref readonly var limb = ref limbs[l];
                Vector3 start = limb.A + limb.GoA * at, along = limb.B + limb.GoB * at - start, d = p[i] - start;
                float ll = along.LengthSquared(), w = ll < 1e-12f ? 0 : Math.Clamp(Vector3.Dot(d, along) / ll, 0, 1), r = limb.Ra + (limb.Rb - limb.Ra) * w + (float)Thick[i];
                d -= along * w;
                float square = d.LengthSquared();
                if (square >= r * r) continue;
                float far = MathF.Sqrt(square);
                Vector3 way = far > 1e-7f ? d / far : Vector3.UnitY, taken = Vector3.Lerp(limb.GoA, limb.GoB, w);
                if (limb.Outer && Vector3.Dot(way, Inward(limbs, p[i], at)) < 0) continue;
                p[i] += way * (r - far);
                // It is taken along by what it lies on.
                var slip = p[i] - q[i] - taken * small;
                slip -= way * Vector3.Dot(slip, way);
                p[i] -= slip * rubs;
                pinched[i] |= Vector3.Dot(metWay[i], way) < -0.3f && taken.LengthSquared() < 0.05f && metGoes[i].LengthSquared() < 0.05f;
                (metWay[i], metGoes[i]) = (way, taken);
            }
            foreach (var (i, l) in on)
            {
                ref readonly var box = ref boxes[l];
                var d = p[i] - Of(box.At - from);
                Vector3 x = Of(box.X), y = Of(box.Y), z = Of(box.Z), half = Of(box.Half) + new Vector3((float)Thick[i]);
                float px = Vector3.Dot(d, x), py = Vector3.Dot(d, y), pz = Vector3.Dot(d, z), ox = half.X - MathF.Abs(px), oy = half.Y - MathF.Abs(py), oz = half.Z - MathF.Abs(pz);
                if (ox <= 0 || oy <= 0 || oz <= 0) continue;
                // Out where it is nearest.
                Vector3 way = oz <= ox && oz <= oy ? z * MathF.Sign(pz == 0 ? 1 : pz) : ox <= oy ? x * MathF.Sign(px == 0 ? 1 : px) : y * MathF.Sign(py == 0 ? 1 : py);
                p[i] += way * Math.Min(oz, Math.Min(ox, oy));
                var slip = p[i] - q[i];
                slip -= way * Vector3.Dot(slip, way);
                p[i] -= slip * 0.45f;
                pinched[i] |= Vector3.Dot(metWay[i], way) < -0.3f && metGoes[i].LengthSquared() < 0.05f;
                (metWay[i], metGoes[i]) = (way, Vector3.Zero);
            }
            float ground = ground0 + (ground1 - ground0) * u;
            for (int i = 0; i < many; i++)
            {
                if (free[i] && p[i].Z < ground + (float)Thick[i])
                {
                    var slip = p[i] - q[i];
                    slip.Z = 0;
                    p[i].Z = ground + (float)Thick[i];
                    p[i] -= slip * 0.6f;
                    (metWay[i], metGoes[i]) = (Vector3.UnitZ, Vector3.Zero);
                }
                // What two sides that are at rest hold between them (a hand on a thigh, a thigh on a seat) stays where it is held.
                if (pinched[i] && free[i]) p[i] = q[i] + metGoes[i] * small;
                v[i] = (p[i] - q[i]) / small;
                // What is pushed out does not jump off.
                if (free[i] && metWay[i] != Vector3.Zero && Vector3.Dot(v[i] - metGoes[i], metWay[i]) is > 0 and var off) v[i] -= metWay[i] * off;
            }
        }
        return new State(number, p.Select(x => from + new V3(x.X, x.Y, x.Z)).ToArray(), v.Select(x => new V3(x.X, x.Y, x.Z)).ToArray());
    }
}

/// <summary>A person's body as something soft feels it: round sticks for trunk, limbs, neck and head.</summary>
internal static class SoftBody
{
    /// <param name="p">Where its bones are.</param>
    /// <param name="b">How it was built.</param>
    public static SoftLimb[] Of(FigurePlaces p, FigureBuild b)
    {
        double k = p.Scale, g = b.Girth * k, l = b.Limb * k, h = b.HeadSize * k, rise = (b.Shoulder - b.HipJoint) * k;
        V3 hips = new(0, 0, b.Hips), chest = new(0, 0.006 * b.Girth, b.Chest), neck = new(0, 0.014 * b.Girth, b.Neck), head = new(0, 0.010 * b.Girth, b.Head);
        V3 Hips(V3 at) => p.On(FigureBone.Hips, (at - hips) * k);
        V3 Chest(V3 at) => p.Chest + p.ChestTurn.Of((at - chest) * k);
        V3 Head(double x, double y, double z) => p.On(FigureBone.Head, new V3(x * b.HeadSize - head.X, y * b.HeadSize - head.Y, b.Skull + z * b.HeadSize - head.Z) * k);
        var made = new List<SoftLimb>();
        foreach (double s in new[] { 1.0, -1 })
            made.Add(new(Hips(new(0.047 * b.Girth * s, 0.004, b.HipJoint + 0.02)), Chest(new(0.049 * b.Girth * s, 0.006 * b.Girth, b.HipJoint + 0.80 * rise / k)), 0.109 * g, 0.108 * g));
        for (int i = 0; i < 2; i++)
        {
            V3 J(FigureBone bone) => p.Of(FigurePose.On(bone, i));
            double s = FigurePose.Sign(i);
            V3 shoulder = J(FigureBone.UpperArmL), elbow = J(FigureBone.ForearmL), wrist = J(FigureBone.HandL), hip = J(FigureBone.ThighL), knee = J(FigureBone.ShinL), ankle = J(FigureBone.FootL);
            made.Add(new(Chest(new(0.040 * b.Girth * s, 0.012 * b.Girth, b.Neck - 0.016 * b.Limb)), shoulder, 0.043 * l, 0.045 * l));
            made.Add(new(shoulder, elbow, 0.050 * l, 0.045 * l));
            made.Add(new(elbow, wrist, 0.045 * l, 0.036 * l));
            made.Add(new(wrist, wrist.To(p.Palm(i), 1.7), 0.030 * b.HandSize * k, 0.034 * b.HandSize * k));
            made.Add(new(hip, knee, 0.080 * l, 0.060 * l));
            made.Add(new(knee, ankle, 0.060 * l, 0.053 * l));
            made.Add(new(ankle, p.On(FigurePose.On(FigureBone.FootL, i), new V3(0, -p.Bones.Foot.Ball, 0.03 - b.Ankle) * k), 0.045 * b.Shoe * k, 0.040 * b.Shoe * k));
        }
        made.Add(new(Chest(neck - V3.Up * 0.05), p.Of(FigureBone.Head), 0.056 * l, 0.054 * l));
        made.Add(new(Head(0, -0.004, -0.035), Head(0, 0.020, 0.030), 0.108 * h, 0.121 * h));
        return made.ToArray();
    }

    /// <summary>The body as a skirt feels it: trunk, hands, and both legs with what lies between them, so that no cloth is caught there.</summary>
    public static SoftLimb[] Legs(SoftLimb[] of)
    {
        const int left = 2, each = 7, thigh = 4;
        var made = new List<SoftLimb> { of[0], of[1] };
        for (int s = 0; s < 2; s++)
            foreach (int arm in new[] { 2, 3 }) { var l = of[left + s * each + arm]; made.Add(l with { Ra = l.Ra * 0.7, Rb = l.Rb * 0.7, Outer = true }); }
        for (int part = thigh; part < thigh + 2; part++)
            foreach (double u in new[] { 0.25, 0.5, 0.75, 0, 1 }) made.Add(of[left + part].To(of[left + each + part], u));
        return made.ToArray();
    }
}
