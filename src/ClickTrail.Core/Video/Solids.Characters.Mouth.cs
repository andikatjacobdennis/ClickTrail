namespace ClickTrail.Core.Video;

/// <summary>
/// The mouth of our own figure: lips laid onto its face in rings, a dark hollow behind them, teeth and a tongue. What it can
/// do is a list of shapes, each worked out as the place every point goes to.
/// </summary>
internal sealed class FigureMouth(FigureBuild b, Func<double, double, double, V3> at, Func<double, double, double> front)
{
    public static readonly IReadOnlyList<string> Shapes = new[] { "open", "wide", "round", "smile", "sad", "press", "tuck", "tongue" };

    /// <summary>How the lips lie: each from 0 to 1.</summary>
    private readonly record struct Lips(double Open, double Wide, double Round, double Smile, double Sad, double Press, double Tuck)
    {
        public static Lips Of(string shape) => new(shape == "open" ? 1 : 0, shape == "wide" ? 1 : 0, shape == "round" ? 1 : 0, shape == "smile" ? 1 : 0, shape == "sad" ? 1 : 0, shape == "press" ? 1 : 0, shape == "tuck" ? 1 : 0);
    }

    private readonly double _h = b.HeadSize;
    /// <summary>How high the line between the lips is, from the middle of the head.</summary>
    private const double Middle = -0.0885, Half = 0.0265, Aside = 0.047, Over = 0.0185, Under = 0.030, Drop = 0.0135;
    private const int Round = 56;
    private static readonly double[] Rings = { -2, -1, 0, 0.09, 0.20, 0.32, 0.48, 0.66, 0.84, 1 };

    /// <summary>Whether a place of the face makes room for the lips and what is round them: less than 0.</summary>
    /// <param name="more">How much more room is left free, in the head's measure.</param>
    public double Inside(V3 p, double more)
    {
        V3 q = (p - at(0, 0, 0)) / _h;
        if (q.Y > -0.03) return 1;
        double x = q.X / (Aside + more), z = (q.Z - Middle) / ((q.Z >= Middle ? Over : Under) + more);
        return x * x + z * z - 1;
    }

    /// <summary>How far a place of the face goes when the mouth is all open: the chin goes down, and a little back.</summary>
    public V3 Jaw(V3 p)
    {
        V3 q = (p - at(0, 0, 0)) / _h;
        double down = FigureOwn.Step(Middle - 0.017 - q.Z, 0.017), ahead = 1 - FigureOwn.Step(q.Y + 0.035, 0.035), under = 1 - FigureOwn.Step(-0.150 - q.Z, 0.022);
        return new V3(0, 0.0035, -Drop) * (down * ahead * under * _h);
    }

    /// <summary>A point of the lips: from the line between them (0) out to the face (1), or into the mouth (below 0).</summary>
    private V3 Lip(double ring, double angle, Lips l)
    {
        double cos = Math.Cos(angle), sin = Math.Sin(angle), up = sin >= 0 ? 1 : 0;
        double half = Half * (1 + 0.24 * l.Wide - 0.40 * l.Round + 0.13 * l.Smile - 0.05 * l.Sad), x = half * cos, bow = cos * cos, arch = Math.Sqrt(Math.Max(0, 1 - bow));
        double z = Middle + l.Smile * (0.0105 * bow - 0.0030) - l.Sad * (0.0085 * bow - 0.0030) + l.Wide * 0.0015 * bow;
        double lift = 0.0062 * l.Open + 0.0032 * l.Round + 0.0018 * l.Wide + 0.0012 * l.Tuck, fall = 0.0200 * l.Open + 0.0040 * l.Round + 0.0030 * l.Wide - 0.0028 * l.Tuck;
        z += sin >= 0 ? lift * arch : -fall * arch;
        double s = Math.Clamp(ring, 0, 1), ox = Aside * cos, oz = Middle + (sin >= 0 ? Over : Under) * sin;
        // The face round it goes along with the jaw.
        var outer = at(ox, 0, oz);
        outer = new(outer.X, front(outer.X, outer.Z), outer.Z);
        var jaw = Jaw(outer) * l.Open / _h;
        double px = x + (ox - x) * s, pz = z + (oz + jaw.Z - z) * s;
        var q = at(px, 0, pz);
        double y = front(q.X, q.Z - jaw.Z * s * _h);
        // Full lips, pushed forward for an o, drawn in for an m; the lower one goes under the upper teeth for an f.
        double full = s < 0.09 ? 0.0016 + 0.0026 * s / 0.09 : s < 0.32 ? 0.0042 * (0.5 + 0.5 * Math.Cos((s - 0.09) / 0.23 * Math.PI)) : 0, lower = 1 - up;
        double ahead = full * (1 - 0.55 * l.Press) + 0.0085 * l.Round * (1 - s) * (1 - s) - 0.0045 * l.Tuck * lower * arch * (1 - s) * (1 - s);
        y -= ahead * _h;
        y += jaw.Y * s * _h;
        if (ring < 0) (y, q) = (y + (ring < -1.5 ? 0.0145 : 0.0055) * _h, q with { Z = q.Z + (sin >= 0 ? 1 : -1) * arch * (ring < -1.5 ? 0.0028 : 0.0004) * _h });
        return new(q.X, y, q.Z);
    }

    /// <summary>Puts the mouth into the meshes; the points of its outer edge, to be sewn into the face.</summary>
    /// <param name="facing">Which way the face looks at a place.</param>
    public IReadOnlyList<int> Build(SkinMaker skin, SkinMaker inner, int head, Func<V3, V3> facing)
    {
        static V3 Linear(string hex) { var (r, g, c) = FigureInks.Parts(hex); return new(Looks.ToLinear(r / 255.0), Looks.ToLinear(g / 255.0), Looks.ToLinear(c / 255.0)); }
        var follow = new[] { (head, 1.0) };
        V3 red = Linear("#B4483F"), line = Linear("#6E2A28");
        var number = new int[Rings.Length, Round];
        var places = new V3[Rings.Length, Round];
        double Angle(int k) => (k + 0.0) / Round * Math.PI * 2;
        for (int i = 0; i < Rings.Length; i++) for (int k = 0; k < Round; k++) places[i, k] = Lip(Rings[i], Angle(k), default);
        for (int i = 0; i < Rings.Length; i++)
            for (int k = 0; k < Round; k++)
            {
                // The way it faces: from its neighbours; at its outer edge it is the face itself.
                V3 a = places[Math.Max(0, i - 1), k], c = places[Math.Min(Rings.Length - 1, i + 1), k], d = places[i, (k + 1) % Round], e = places[i, (k + Round - 1) % Round];
                V3 way = (c - a).Cross(d - e).Unit;
                if (way.Y > 0) way = -way;
                if (way.Length < 0.5) way = -V3.Away;
                if (Rings[i] <= 0) way = (new V3(0, -1, 0) + (Math.Sin(Angle(k)) >= 0 ? -V3.Up : V3.Up) * (Rings[i] < 0 ? 1.2 : 0.55)).Unit;
                else if (Rings[i] > 0.4) way = facing(places[i, k]);
                (V3, double)? own = Rings[i] switch { < 0 => (line, 0.9), 0 => (line, 0.72), <= 0.1 => (red, 0.5), <= 0.21 => (red, 0.42), <= 0.33 => (red, 0.10), _ => null };
                number[i, k] = skin.Add(places[i, k], way, follow, own);
            }
        for (int i = 0; i + 1 < Rings.Length; i++)
            for (int k = 0; k < Round; k++) { int n = (k + 1) % Round; skin.Quad(number[i, k], number[i, n], number[i + 1, n], number[i + 1, k]); }
        foreach (string shape in Shapes.Take(7))
        {
            var l = Lips.Of(shape);
            for (int i = 0; i < Rings.Length; i++) for (int k = 0; k < Round; k++) skin.Shape(shape, number[i, k], Lip(Rings[i], Angle(k), l) - places[i, k]);
        }

        // ---------------------------------------------------------------- the hollow
        double y = front(0, at(0, 0, Middle).Z);
        V3 In(double x, double back, double z) => new(x * _h, y + back * _h, at(0, 0, Middle + z).Z);
        // It begins at the inner edge of the lips and goes with them, so that there is no gap to look through.
        const int deep = 7;
        var hollow = new int[deep + 1, Round];
        for (int i = 0; i <= deep; i++)
            for (int k = 0; k < Round; k++)
            {
                double a = Angle(k), u = Math.Max(0, i - 1) / (deep - 1.0) * Math.PI / 2, wide = Math.Cos(u) + 0.02;
                V3 p = i == 0 ? places[0, k] : In(0.034 * wide * Math.Cos(a), 0.0165 + 0.026 * Math.Sin(u), -0.0055 + 0.0165 * wide * Math.Sin(a));
                hollow[i, k] = inner.Add(p, new V3(-Math.Cos(a) * wide, -Math.Sin(u) - 0.4, -Math.Sin(a) * wide).Unit, follow, (Linear(i == 0 ? "#6E2A28" : i < 3 ? "#7C3234" : "#4A181C"), 1));
                if (i == 0) foreach (string shape in Shapes.Take(7)) inner.Shape(shape, hollow[i, k], Lip(Rings[0], Angle(k), Lips.Of(shape)) - p);
                // The lower half goes down with the jaw; at the very back all of it goes half as far, so that it stays closed there.
                else inner.Shape("open", hollow[i, k], new V3(0, 0, -Drop * 0.95 * _h) * (FigureOwn.Step(-Math.Sin(a), 0.7) + (0.5 - FigureOwn.Step(-Math.Sin(a), 0.7)) * Math.Pow((i - 1.0) / (deep - 1), 2)));
            }
        int throat = inner.Add(In(0, 0.0430, -0.0055), -V3.Away, follow, (Linear("#4A181C"), 1));
        inner.Shape("open", throat, new V3(0, 0, -Drop * 0.95 * 0.5 * _h));
        for (int k = 0; k < Round; k++) inner.Triangle(hollow[deep, k], hollow[deep, (k + 1) % Round], throat);
        for (int i = 0; i < deep; i++) for (int k = 0; k < Round; k++) { int n = (k + 1) % Round; inner.Quad(hollow[i, k], hollow[i, n], hollow[i + 1, n], hollow[i + 1, k]); }

        // ---------------------------------------------------------------- teeth: two rows, each a rounded band
        foreach (bool upper in new[] { true, false })
        {
            double low = upper ? 0.0004 : -0.0145, high = upper ? 0.0135 : -0.0048, wide = upper ? 0.0205 : 0.0175;
            const int across = 14, tall = 4;
            var row = new int[tall + 1, across + 1];
            for (int i = 0; i <= tall; i++)
                for (int k = 0; k <= across; k++)
                {
                    double u = -1 + 2.0 * k / across, v = i / (double)tall, x = wide * u;
                    // Their free edge is round, and the band is bent like the jaw.
                    double free = upper ? 1 - v : v, back = 0.0078 + 0.0135 * u * u + 0.0016 * free * free;
                    double z = low + (high - low) * v + (upper ? 1 : -1) * 0.0030 * u * u * free;
                    row[i, k] = inner.Add(In(x, back, z), new V3(u * 0.62, -1, (upper ? -0.35 : 0.35) * free).Unit, follow, (Linear("#FFFDF6"), 1));
                    if (!upper) inner.Shape("open", row[i, k], new V3(0, 0.0015, -0.0172) * _h);
                }
            for (int i = 0; i < tall; i++) for (int k = 0; k < across; k++) inner.Quad(row[i, k], row[i, k + 1], row[i + 1, k + 1], row[i + 1, k]);
        }

        // ---------------------------------------------------------------- the tongue
        var clay = new SolidClay().Egg(In(0, 0.0245, -0.0125), new V3(0.0150, 0.0150, 0.0052) * _h).Limb(In(0, 0.030, -0.0135), In(0, 0.0155, -0.0105), 0.0060 * _h, 0.0046 * _h, 0.004 * _h);
        var tongue = clay.Skin((_, _) => 0.0034 * _h);
        int first = inner.Add(tongue, _ => follow, (_, _) => (Linear("#D9706C"), 1));
        for (int k = 0; k < tongue.Points.Count; k++)
        {
            double tip = 1 - FigureOwn.Step((tongue.Points[k].Y - y) / _h - 0.019, 0.007);
            inner.Shape("open", first + k, new V3(0, 0, -0.0125 * _h));
            inner.Shape("tongue", first + k, new V3(0, -0.001, 0.0130) * (tip * _h));
        }
        return Enumerable.Range(0, Round).Select(k => number[Rings.Length - 1, k]).ToList();
    }
}
