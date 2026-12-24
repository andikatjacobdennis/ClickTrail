using System.Globalization;

namespace ClickTrail.Core.Video;

/// <summary>A place or a direction in space: x to the right, y away from the viewer, z up (as in maths books).</summary>
public readonly record struct V3(double X, double Y, double Z)
{
    public static readonly V3 Zero = new(0, 0, 0), Right = new(1, 0, 0), Away = new(0, 1, 0), Up = new(0, 0, 1);

    public static V3 operator +(V3 a, V3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static V3 operator -(V3 a, V3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    public static V3 operator -(V3 a) => new(-a.X, -a.Y, -a.Z);
    public static V3 operator *(V3 a, double k) => new(a.X * k, a.Y * k, a.Z * k);
    public static V3 operator *(double k, V3 a) => a * k;
    public static V3 operator /(V3 a, double k) => new(a.X / k, a.Y / k, a.Z / k);

    public double Dot(V3 b) => X * b.X + Y * b.Y + Z * b.Z;
    public V3 Cross(V3 b) => new(Y * b.Z - Z * b.Y, Z * b.X - X * b.Z, X * b.Y - Y * b.X);
    public double Length => Math.Sqrt(Dot(this));
    /// <summary>The same direction with length 1 (zero stays zero).</summary>
    public V3 Unit { get { double l = Length; return l < 1e-12 ? Zero : this / l; } }
    public V3 To(V3 b, double share) => this + (b - this) * share;
    public double this[int axis] => axis switch { 0 => X, 1 => Y, _ => Z };
    public V3 With(int axis, double value) => axis switch { 0 => this with { X = value }, 1 => this with { Y = value }, _ => this with { Z = value } };

    /// <summary>A direction square to this one.</summary>
    public V3 Aside => (Math.Abs(Z) < 0.9 * Length ? Cross(Up) : Cross(Right)).Unit;

    /// <summary>The angle to another direction, in degrees.</summary>
    public double AngleTo(V3 b) => Math.Atan2(Cross(b).Length, Dot(b)) * 180 / Math.PI;

    /// <summary>Written as people write a point: (2, −1, 0.5).</summary>
    public override string ToString() => $"({Solids.Number(X)}, {Solids.Number(Y)}, {Solids.Number(Z)})";
}

/// <summary>Where a thing stands in space: how it is turned and sized, and where its middle is.</summary>
/// <param name="A">Where its own x direction points (and how long one unit of it is).</param>
/// <param name="B">Its y direction.</param>
/// <param name="C">Its z direction.</param>
/// <param name="At">Its middle.</param>
public readonly record struct Placing(V3 A, V3 B, V3 C, V3 At)
{
    public static readonly Placing Same = new(V3.Right, V3.Away, V3.Up, V3.Zero);

    public V3 Of(V3 p) => A * p.X + B * p.Y + C * p.Z + At;
    public V3 Along(V3 d) => A * d.X + B * d.Y + C * d.Z;
    /// <summary>A surface's direction, which stays square to the surface when the thing is stretched.</summary>
    public V3 Facing(V3 n) => (B.Cross(C) * n.X + C.Cross(A) * n.Y + A.Cross(B) * n.Z).Unit;

    /// <summary>First the other, then this.</summary>
    public Placing After(Placing first) => new(Along(first.A), Along(first.B), Along(first.C), Of(first.At));

    public static Placing Moved(V3 by) => Same with { At = by };
    public static Placing Sized(double x, double y, double z) => new(V3.Right * x, V3.Away * y, V3.Up * z, V3.Zero);

    /// <summary>Turned about a direction through the middle, against the clock when the direction points at the viewer.</summary>
    public static Placing Turned(V3 about, double degrees)
    {
        if (degrees == 0) return Same;
        var n = about.Unit;
        double a = degrees * Math.PI / 180, cos = Math.Cos(a), sin = Math.Sin(a);
        V3 One(V3 p) => p * cos + n.Cross(p) * sin + n * (n.Dot(p) * (1 - cos));
        return new(One(V3.Right), One(V3.Away), One(V3.Up), V3.Zero);
    }

    /// <summary>Turned so that up points this way.</summary>
    public static Placing Pointing(V3 way)
    {
        var up = way.Unit;
        double cos = up.Z;
        if (cos > 1 - 1e-12) return Same;
        if (cos < -1 + 1e-12) return Turned(V3.Right, 180);
        return Turned(V3.Up.Cross(up), V3.Up.AngleTo(up));
    }

    /// <summary>What undoes it.</summary>
    public Placing Back
    {
        get
        {
            V3 bc = B.Cross(C), ca = C.Cross(A), ab = A.Cross(B);
            double d = A.Dot(bc);
            if (Math.Abs(d) < 1e-300) return Same;
            // The rows of what undoes the turning and sizing, as columns.
            var made = new Placing(new V3(bc.X, ca.X, ab.X) / d, new V3(bc.Y, ca.Y, ab.Y) / d, new V3(bc.Z, ca.Z, ab.Z) / d, V3.Zero);
            return made with { At = -made.Along(At) };
        }
    }

    /// <summary>How much larger it makes things, on the whole.</summary>
    public double Size => Math.Cbrt(Math.Abs(A.Dot(B.Cross(C))));
}

/// <summary>A flat face without end: all points p with N · p = D.</summary>
public readonly record struct Flat(V3 N, double D)
{
    public double Over(V3 p) => N.Dot(p) - D;
    public static Flat Through(V3 at, V3 n) => new(n.Unit, n.Unit.Dot(at));

    /// <summary>The line two flat faces share: a point on it and its direction; null when they never meet (or are one).</summary>
    public static (V3 At, V3 Along)? Meet(Flat a, Flat b)
    {
        var along = a.N.Cross(b.N);
        double size = along.Dot(along);
        if (size < 1e-18 * a.N.Dot(a.N) * b.N.Dot(b.N)) return null;
        // The point of the line that is nearest to the origin.
        return ((b.N.Cross(along) * a.D + along.Cross(a.N) * b.D) / size, along);
    }

    /// <summary>Where a line meets it, as a share of the way along; null when it runs beside it.</summary>
    public double? Meet(V3 at, V3 along)
    {
        double d = N.Dot(along);
        return Math.Abs(d) < 1e-12 * N.Length * along.Length ? null : (D - N.Dot(at)) / d;
    }

    /// <summary>The one point three flat faces share, or null.</summary>
    public static V3? Meet(Flat a, Flat b, Flat c)
    {
        double d = a.N.Dot(b.N.Cross(c.N));
        if (Math.Abs(d) < 1e-9 * a.N.Length * b.N.Length * c.N.Length) return null;
        return (b.N.Cross(c.N) * a.D + c.N.Cross(a.N) * b.D + a.N.Cross(b.N) * c.D) / d;
    }
}

/// <summary>
/// What the camera sees at one moment: where it is, what it looks at and how wide its lens is. It says where a place in
/// space is on the picture; the painter draws with the very same numbers, so a label's line ends where it should.
/// </summary>
/// <param name="Eye">Where the camera is.</param>
/// <param name="Target">What is in the middle of the picture.</param>
/// <param name="Lens">The angle it sees over the picture's shorter side, in degrees: small is far and flat, large is close and wide.</param>
/// <param name="Focus">How far away things are sharp.</param>
/// <param name="Blur">How far out of focus things get (0: everything is sharp): the lens' opening, in units of the scene.</param>
public readonly record struct SolidCameraNow(V3 Eye, V3 Target, double Lens, double Focus, double Blur)
{
    public V3 Forward => (Target - Eye).Unit;
    public V3 Across { get { var f = Forward; var r = f.Cross(V3.Up); return r.Length > 1e-6 ? r.Unit : f.Cross(V3.Away * (f.Z < 0 ? 1 : -1)).Unit; } }
    public V3 Rise => Across.Cross(Forward);

    /// <summary>How much a unit at distance 1 takes of half the picture's width and height.</summary>
    public (double X, double Y) Zoom(double aspect)
    {
        double k = 1 / Math.Tan(Math.Clamp(Lens, 1, 150) * Math.PI / 360);
        return aspect >= 1 ? (k / aspect, k) : (k, k * aspect);
    }

    /// <summary>Where a place is on the picture: 0 to 1 across and down, and how far away it is (below 0: behind the camera).</summary>
    public (double X, double Y, double Far) See(V3 p, double aspect)
    {
        var d = p - Eye;
        double far = d.Dot(Forward), z = Math.Max(1e-6, far);
        var (zx, zy) = Zoom(aspect);
        return (0.5 + 0.5 * zx * d.Dot(Across) / z, 0.5 - 0.5 * zy * d.Dot(Rise) / z, far);
    }

    /// <summary>The way from the eye through a point of the picture (0 to 1 across and down).</summary>
    public V3 Ray(double x, double y, double aspect)
    {
        var (zx, zy) = Zoom(aspect);
        return (Forward + Across * ((x * 2 - 1) / zx) + Rise * ((1 - y * 2) / zy)).Unit;
    }

    public SolidCameraNow To(SolidCameraNow b, double share) => new(Eye.To(b.Eye, share), Target.To(b.Target, share), Lens + (b.Lens - Lens) * share, Focus + (b.Focus - Focus) * share, Blur + (b.Blur - Blur) * share);
}

/// <summary>Small sums that every kind of 3D scene needs.</summary>
public static class Solids
{
    /// <summary>A number as it is read best: at most three figures after the point, a real minus sign, no needless zeros.</summary>
    public static string Number(double v, int digits = 3)
    {
        double r = Math.Round(v, digits);
        if (r == 0) return "0";
        string text = Math.Abs(r).ToString("0." + new string('#', digits), CultureInfo.InvariantCulture);
        return r < 0 ? "−" + text : text;
    }

    /// <summary>The ball round a cloud of points: its middle and how far it reaches (never smaller than needed, seldom much larger).</summary>
    public static (V3 Middle, double Reach) Ball(IReadOnlyList<V3> points)
    {
        if (points.Count == 0) return (V3.Zero, 1);
        V3 low = points[0], high = points[0];
        foreach (var p in points)
        {
            low = new(Math.Min(low.X, p.X), Math.Min(low.Y, p.Y), Math.Min(low.Z, p.Z));
            high = new(Math.Max(high.X, p.X), Math.Max(high.Y, p.Y), Math.Max(high.Z, p.Z));
        }
        var middle = (low + high) / 2;
        return (middle, points.Max(p => (p - middle).Length));
    }

    /// <summary>
    /// The places where the numbers from 0 to 1 are shared out evenly in several directions at once: each new one falls into
    /// the largest gap that is left. The same number always gives the same place, so a picture is the same every time.
    /// </summary>
    public static double Even(int number, int direction, int directions)
    {
        double root = 1.5;
        for (int i = 0; i < 40; i++) root = Math.Pow(1 + root, 1.0 / (directions + 1));
        double at = (0.5 + (number + 1) * Math.Pow(1 / root, direction + 1)) % 1;
        return at;
    }
}
