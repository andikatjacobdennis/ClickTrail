using ClickTrail.Windows;

namespace ClickTrail.Tests.Export;

/// <summary>
/// A flat sign in front of a drawn town, seen by a made-up camera that may stand, walk, turn and tilt. Where the corners of
/// the sign are is known for every picture to the last bit, so what is followed in the clip can be measured against it.
/// </summary>
internal sealed class DrawnSign
{
    /// <summary>Where the camera stands (right, down, forward; the sign is about 3 in front of 0) and how it is turned, in degrees.</summary>
    public readonly record struct Camera(double X = 0, double Y = 0, double Z = 0, double Yaw = 0, double Pitch = 0, double Roll = 0);

    /// <summary>How far the lens draws near: the distance at which a thing one wide fills the picture's width.</summary>
    public const double Lens = 0.92;
    private const double Behind = 9, Scale = 118;
    private static readonly Lazy<DrawnTown> Town = new(() => new DrawnTown());

    private readonly (double X, double Y, double Z)[] _corners;
    private readonly byte[] _face;
    private readonly int _fw, _fh;

    /// <param name="turn">How far the sign is turned away, in degrees, about its upright middle.</param>
    /// <param name="lean">How far it leans back.</param>
    public DrawnSign(double width = 1.6, double height = 1, double turn = 0, double lean = 0, double x = 0, double y = 0, double z = 3, Func<double, double, (double R, double G, double B)>? face = null, int seed = 3)
    {
        double a = turn * Math.PI / 180, b = lean * Math.PI / 180;
        (double, double, double) At(double u, double v)
        {
            double px = u * width / 2, py = v * height / 2, pz = py * Math.Sin(b);
            py *= Math.Cos(b);
            return (x + px * Math.Cos(a) + pz * Math.Sin(a), y + py, z + px * Math.Sin(a) - pz * Math.Cos(a));
        }
        _corners = new[] { At(-1, -1), At(1, -1), At(1, 1), At(-1, 1) };
        (_fw, _fh) = ((int)Math.Round(420 * Math.Sqrt(width / height)), (int)Math.Round(420 * Math.Sqrt(height / width)));
        var random = new DrawnWorld(_fw, _fh, seed, 0.8);
        _face = random.Look(Plane.Same, _fw, _fh);
        for (int j = 0; j < _fh; j++)
            for (int i = 0; i < _fw; i++)
            {
                int o = (j * _fw + i) * 4;
                if (face is not null) { var (r, g, bl) = face((i + 0.5) / _fw, (j + 0.5) / _fh); (_face[o], _face[o + 1], _face[o + 2]) = ((byte)bl, (byte)g, (byte)r); }
                else if (Math.Min(Math.Min(i, _fw - 1 - i), Math.Min(j, _fh - 1 - j)) < 9) (_face[o], _face[o + 1], _face[o + 2]) = (225, 230, 232);
                _face[o + 3] = 255;
            }
    }

    /// <summary>A screen that is switched off: evenly dark, with a light rim.</summary>
    public static (double, double, double) Off(double u, double v) => Math.Min(Math.Min(u, 1 - u), Math.Min(v, 1 - v)) < 0.03 ? (214, 214, 210) : (34, 38, 44);

    private static double[] Turned(Camera c)
    {
        double y = c.Yaw * Math.PI / 180, p = c.Pitch * Math.PI / 180, r = c.Roll * Math.PI / 180;
        var (cy, sy, cp, sp, cr, sr) = (Math.Cos(y), Math.Sin(y), Math.Cos(p), Math.Sin(p), Math.Cos(r), Math.Sin(r));
        // Turned about its upright line, then nodded, then rolled.
        double[] first = { cy, 0, -sy, sp * sy, cp, sp * cy, cp * sy, -sp, cp * cy };
        double[] made = new double[9];
        for (int k = 0; k < 3; k++) (made[k], made[3 + k], made[6 + k]) = (cr * first[k] + sr * first[3 + k], -sr * first[k] + cr * first[3 + k], first[6 + k]);
        return made;
    }

    private static (double X, double Y) Seen(Camera c, double[] m, (double X, double Y, double Z) p, int w, int h)
    {
        double x = p.X - c.X, y = p.Y - c.Y, z = p.Z - c.Z, q = m[6] * x + m[7] * y + m[8] * z;
        return (w / 2.0 + Lens * w * (m[0] * x + m[1] * y + m[2] * z) / q, h / 2.0 + Lens * w * (m[3] * x + m[4] * y + m[5] * z) / q);
    }

    /// <summary>The true corners in a picture, in pixels.</summary>
    public (double X, double Y)[] Corners(Camera c, int w, int h) { var m = Turned(c); return _corners.Select(p => Seen(c, m, p, w, h)).ToArray(); }

    /// <summary>The true corners in shares of the picture, as an author marks them.</summary>
    public string Marked(Camera c, int w = 640, int h = 360) => "[" + string.Join(", ", Corners(c, w, h).Select(p => FormattableString.Invariant($"[{p.X / w:0.#####}, {p.Y / h:0.#####}]"))) + "]";

    /// <summary>What the camera films.</summary>
    /// <param name="before">Something that passes in front, drawn over the picture.</param>
    public byte[] Look(Camera c, int w, int h, double light = 1, double noise = 0, int seed = 0, Action<byte[]>? before = null)
    {
        var m = Turned(c);
        var back = Plane.Of(new[] { (0.0, 0.0), (w, 0.0), (w, (double)h), (0.0, h) }, new[] { Ground(0, 0), Ground(w, 0), Ground(w, h), Ground(0, h) })!.Value;
        var px = Town.Value.World.Look(back, w, h);
        var sign = PerspectiveWarp.Into(_face, _fw, _fh, Corners(c, w, h), w, h);
        for (int o = 0; o < px.Length; o += 4)
        {
            int a = sign[o + 3];
            if (a > 0) for (int k = 0; k < 3; k++) px[o + k] = (byte)Math.Min(255, sign[o + k] + px[o + k] * (255 - a) / 255);
        }
        before?.Invoke(px);
        if (light != 1) for (int o = 0; o < px.Length; o++) if (o % 4 != 3) px[o] = (byte)Math.Min(255, px[o] * light + 0.5);
        return noise > 0 ? PaintOutTests.Grainy(px, noise, seed) : px;

        // Where a place of the picture lies on the town behind.
        (double, double) Ground(double x, double y)
        {
            double a = (x - w / 2.0) / (Lens * w), b = (y - h / 2.0) / (Lens * w);
            double dx = m[0] * a + m[3] * b + m[6], dy = m[1] * a + m[4] * b + m[7], dz = m[2] * a + m[5] * b + m[8], t = (Behind - c.Z) / dz;
            return (DrawnTown.W / 2.0 + (c.X + dx * t) * Scale, DrawnTown.H * 0.575 + (c.Y + dy * t) * Scale);
        }
    }

    /// <summary>A block of one colour over a part of a picture (shares of it), as somebody passing in front.</summary>
    public static Action<byte[]> Passing(int w, int h, double left, double right, double top = 0, double bottom = 1) => px =>
    {
        for (int y = (int)(top * h); y < Math.Min(h, bottom * h); y++)
            for (int x = Math.Max(0, (int)(left * w)); x < Math.Min(w, right * w); x++)
            {
                int o = (y * w + x) * 4;
                double t = 30 * DrawnPictures.Rough(x / 9.0, y / 14.0, 5);
                (px[o], px[o + 1], px[o + 2]) = ((byte)(62 + t), (byte)(48 + t), (byte)(44 + t));
            }
    };
}
