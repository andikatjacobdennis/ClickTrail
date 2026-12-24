namespace ClickTrail.Core.Video;

/// <summary>A turning as model files keep it (four numbers); two of them can be mixed without a jump.</summary>
public readonly record struct SolidTurn(double X, double Y, double Z, double W)
{
    public static readonly SolidTurn None = new(0, 0, 0, 1);

    /// <summary>Its four numbers. (Made by the compiler it would never end: a turn has turns made from it.)</summary>
    public override string ToString() => FormattableString.Invariant($"({X:0.####}, {Y:0.####}, {Z:0.####}, {W:0.####})");

    public static SolidTurn About(V3 axis, double degrees)
    {
        double a = degrees * Math.PI / 360;
        var n = axis.Unit * Math.Sin(a);
        return new(n.X, n.Y, n.Z, Math.Cos(a));
    }

    public SolidTurn Unit { get { double l = Math.Sqrt(X * X + Y * Y + Z * Z + W * W); return l < 1e-12 ? None : new(X / l, Y / l, Z / l, W / l); } }

    /// <summary>First the other, then this.</summary>
    public SolidTurn After(SolidTurn f) => new(
        W * f.X + X * f.W + Y * f.Z - Z * f.Y, W * f.Y - X * f.Z + Y * f.W + Z * f.X, W * f.Z + X * f.Y - Y * f.X + Z * f.W, W * f.W - X * f.X - Y * f.Y - Z * f.Z);

    /// <summary>What undoes it.</summary>
    public SolidTurn Back => new(-X, -Y, -Z, W);

    /// <summary>Where it takes a place or a direction.</summary>
    public V3 Of(V3 v) { V3 q = new(X, Y, Z), a = q.Cross(v) + v * W; return v + q.Cross(a) * 2; }

    /// <summary>How far it turns, in degrees (0 to 180).</summary>
    public double Degrees { get { var u = Unit; return 2 * Math.Atan2(Math.Sqrt(u.X * u.X + u.Y * u.Y + u.Z * u.Z), Math.Abs(u.W)) * 180 / Math.PI; } }

    /// <summary>The same turning seen in a mirror that swaps left and right.</summary>
    public SolidTurn Mirrored => new(X, -Y, -Z, W);

    /// <summary>The shortest turning that takes one direction to another.</summary>
    public static SolidTurn Between(V3 from, V3 to)
    {
        V3 a = from.Unit, b = to.Unit;
        double dot = a.Dot(b);
        if (dot < -1 + 1e-9) return About(a.Aside, 180);
        var c = a.Cross(b);
        return new SolidTurn(c.X, c.Y, c.Z, 1 + dot).Unit;
    }

    /// <summary>The turning in a placing, without its size and its move.</summary>
    public static SolidTurn Of(Placing p)
    {
        V3 a = p.A.Unit, b = (p.B - a * a.Dot(p.B)).Unit, c = a.Cross(b);
        double trace = a.X + b.Y + c.Z;
        if (trace > 0) { double s = Math.Sqrt(trace + 1) * 2; return new((b.Z - c.Y) / s, (c.X - a.Z) / s, (a.Y - b.X) / s, s / 4); }
        if (a.X > b.Y && a.X > c.Z) { double s = Math.Sqrt(1 + a.X - b.Y - c.Z) * 2; return new(s / 4, (b.X + a.Y) / s, (c.X + a.Z) / s, (b.Z - c.Y) / s); }
        if (b.Y > c.Z) { double s = Math.Sqrt(1 + b.Y - a.X - c.Z) * 2; return new((b.X + a.Y) / s, s / 4, (c.Y + b.Z) / s, (c.X - a.Z) / s); }
        double r = Math.Sqrt(1 + c.Z - a.X - b.Y) * 2;
        return new((c.X + a.Z) / r, (c.Y + b.Z) / r, r / 4, (a.Y - b.X) / r);
    }

    /// <summary>The same turning as a placing.</summary>
    public Placing Placing
    {
        get
        {
            var (x, y, z, w) = Unit;
            return new(new(1 - 2 * (y * y + z * z), 2 * (x * y + z * w), 2 * (x * z - y * w)), new(2 * (x * y - z * w), 1 - 2 * (x * x + z * z), 2 * (y * z + x * w)), new(2 * (x * z + y * w), 2 * (y * z - x * w), 1 - 2 * (x * x + y * y)), V3.Zero);
        }
    }

    /// <summary>Part of the way to another one, the short way round.</summary>
    public SolidTurn To(SolidTurn b, double share)
    {
        var a = Unit;
        b = b.Unit;
        double dot = a.X * b.X + a.Y * b.Y + a.Z * b.Z + a.W * b.W;
        if (dot < 0) (b, dot) = (new(-b.X, -b.Y, -b.Z, -b.W), -dot);
        double p = 1 - share, q = share;
        if (dot < 0.9995) { double angle = Math.Acos(dot), sin = Math.Sin(angle); (p, q) = (Math.Sin((1 - share) * angle) / sin, Math.Sin(share * angle) / sin); }
        return new SolidTurn(a.X * p + b.X * q, a.Y * p + b.Y * q, a.Z * p + b.Z * q, a.W * p + b.W * q).Unit;
    }
}

/// <summary>A joint of a skeleton: where it is on the one it hangs on.</summary>
/// <param name="Name">Its name in the file.</param>
/// <param name="Parent">The number of the joint it hangs on; −1 for none. It always comes before this one.</param>
/// <param name="Move">How far it is from there.</param>
/// <param name="Turn">How it is turned.</param>
/// <param name="Size">How it is sized, in its three directions.</param>
public sealed record SolidJoint(string Name, int Parent, V3 Move, SolidTurn Turn, V3 Size)
{
    /// <summary>Its placing when the file gives it as a whole; such a joint does not move.</summary>
    public Placing? Fixed { get; init; }

    public static Placing Of(V3 move, SolidTurn turn, V3 size) => (turn.Placing with { At = move }).After(Placing.Sized(size.X, size.Y, size.Z));
}

/// <summary>What of a joint a track of a movement changes.</summary>
public enum SolidTrackKind { Move, Turn, Size }

/// <summary>How a track goes from one value to the next: straight, in steps, or in a smooth curve with a slope at each value.</summary>
public enum SolidTrackWay { Line, Step, Curve }

/// <summary>One joint's move, turning or size over time.</summary>
public sealed class SolidMotionTrack
{
    public required int Joint { get; init; }
    public required SolidTrackKind Kind { get; init; }
    public required SolidTrackWay Way { get; init; }
    /// <summary>The seconds at which its values are given, in order.</summary>
    public required float[] Times { get; init; }
    /// <summary>Three numbers for each time (four for a turning); for a curve three times as many: the slope before, the value, the slope after.</summary>
    public required float[] Values { get; init; }

    private int Wide => Kind == SolidTrackKind.Turn ? 4 : 3;

    /// <summary>The numbers at a moment.</summary>
    public (double A, double B, double C, double D) At(double t)
    {
        int n = Times.Length, wide = Wide, each = Way == SolidTrackWay.Curve ? wide * 3 : wide, shift = Way == SolidTrackWay.Curve ? wide : 0;
        double One(int k, int c, int part = 0) => c < wide && k * each + shift + part * wide + c < Values.Length ? Values[k * each + shift + part * wide + c] : 0;
        (double, double, double, double) Whole(int k) => (One(k, 0), One(k, 1), One(k, 2), One(k, 3));
        if (n == 0) return default;
        if (t <= Times[0]) return Whole(0);
        if (t >= Times[n - 1]) return Whole(n - 1);
        int at = Array.BinarySearch(Times, (float)t);
        if (at < 0) at = ~at - 1;
        at = Math.Clamp(at, 0, n - 2);
        double span = Times[at + 1] - Times[at], s = span <= 0 ? 1 : Math.Clamp((t - Times[at]) / span, 0, 1);
        if (Way == SolidTrackWay.Step) return Whole(s >= 1 ? at + 1 : at);
        if (Way == SolidTrackWay.Curve)
        {
            double s2 = s * s, s3 = s2 * s;
            double Smooth(int c) => (2 * s3 - 3 * s2 + 1) * One(at, c) + (s3 - 2 * s2 + s) * span * One(at, c, 1) + (3 * s2 - 2 * s3) * One(at + 1, c) + (s3 - s2) * span * One(at + 1, c, -1);
            return (Smooth(0), Smooth(1), Smooth(2), Smooth(3));
        }
        if (Kind == SolidTrackKind.Turn)
        {
            var (ax, ay, az, aw) = Whole(at);
            var (bx, by, bz, bw) = Whole(at + 1);
            var q = new SolidTurn(ax, ay, az, aw).To(new(bx, by, bz, bw), s);
            return (q.X, q.Y, q.Z, q.W);
        }
        double Mixed(int c) => One(at, c) + (One(at + 1, c) - One(at, c)) * s;
        return (Mixed(0), Mixed(1), Mixed(2), 0);
    }
}

/// <summary>A movement that comes with a model ("walk"): what its joints do over time.</summary>
public sealed record SolidMotion(string Name, double Seconds, IReadOnlyList<SolidMotionTrack> Tracks)
{
    /// <summary>How much of which shapes its meshes take up over time: a face that speaks.</summary>
    public IReadOnlyList<SolidShapeTrack> Shapes { get; init; } = Array.Empty<SolidShapeTrack>();
}

/// <summary>How much of some shapes is mixed in over time.</summary>
/// <param name="Names">The shapes (see <see cref="SolidTarget"/>).</param>
/// <param name="Usual">How much of each is there when nothing moves.</param>
/// <param name="Times">The seconds at which the shares are given, in order.</param>
/// <param name="Shares">For each time one number for every shape.</param>
/// <param name="Steps">They change at once, not little by little.</param>
public sealed record SolidShapeTrack(IReadOnlyList<string> Names, IReadOnlyList<double> Usual, float[] Times, float[] Shares, bool Steps)
{
    /// <summary>How much more of each shape there is at a moment than usual.</summary>
    public IEnumerable<(string Name, double More)> At(double t)
    {
        int n = Times.Length, wide = Names.Count;
        if (n == 0) yield break;
        int at = Array.BinarySearch(Times, (float)t);
        if (at < 0) at = ~at - 1;
        int a = Math.Clamp(at, 0, n - 1), b = Math.Min(a + 1, n - 1);
        double span = Times[b] - Times[a], s = Steps || span <= 0 ? 0 : Math.Clamp((t - Times[a]) / span, 0, 1);
        for (int k = 0; k < wide; k++) yield return (Names[k], Shares[a * wide + k] + (Shares[b * wide + k] - Shares[a * wide + k]) * s - Usual[k]);
    }
}

/// <summary>
/// The joints a model hangs on. <see cref="Pose"/> says where each of them is at a moment of a movement, or when some are
/// turned by hand; <see cref="SolidMesh.Posed"/> bends the meshes to that.
/// </summary>
public sealed class SolidSkeleton
{
    public SolidSkeleton(IReadOnlyList<SolidJoint> joints) => Joints = joints;

    /// <summary>The joints, each after the one it hangs on.</summary>
    public IReadOnlyList<SolidJoint> Joints { get; }
    /// <summary>From the file's directions and measures to the model's: z up, round its middle.</summary>
    public Placing Root { get; internal set; } = Placing.Same;

    /// <summary>The number of a joint by its name; −1 when there is none.</summary>
    public int Of(string name) => Joints.ToList().FindIndex(j => j.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Where every joint is in the model.</summary>
    /// <param name="motion">A movement of the file; null: as it stands when nothing moves.</param>
    /// <param name="t">The moment of it, in seconds.</param>
    /// <param name="also">Joints that are moved or turned besides, by their names, each in its own directions.</param>
    public Placing[] Pose(SolidMotion? motion = null, double t = 0, IReadOnlyDictionary<string, Placing>? also = null)
    {
        var own = Joints.Select(j => (j.Move, j.Turn, j.Size)).ToArray();
        foreach (var track in motion?.Tracks ?? Array.Empty<SolidMotionTrack>())
        {
            var (a, b, c, d) = track.At(t);
            ref var one = ref own[track.Joint];
            if (track.Kind == SolidTrackKind.Move) one.Move = new(a, b, c);
            else if (track.Kind == SolidTrackKind.Size) one.Size = new(a, b, c);
            else one.Turn = new(a, b, c, d);
        }
        var made = new Placing[Joints.Count];
        for (int k = 0; k < made.Length; k++)
        {
            var j = Joints[k];
            var place = j.Fixed ?? SolidJoint.Of(own[k].Move, own[k].Turn, own[k].Size);
            if (also is not null && also.TryGetValue(j.Name, out var more)) place = place.After(more);
            made[k] = (j.Parent < 0 ? Root : made[j.Parent]).After(place);
        }
        return made;
    }
}
