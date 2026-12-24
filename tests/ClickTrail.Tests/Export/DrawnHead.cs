namespace ClickTrail.Tests.Export;

/// <summary>
/// Heads drawn by the tests, round ones with a nose, ears, hair, lids, lips and a jaw that opens, lit from the side, so that
/// it is known in every picture how each is held and what its face does. They are not people: what works with them is only
/// known to work with them.
/// </summary>
internal sealed record DrawnPerson(string Name)
{
    public (double R, double G, double B) Skin { get; init; } = (222, 172, 142);
    public (double R, double G, double B) Hair { get; init; } = (62, 42, 30);
    public (double R, double G, double B) Iris { get; init; } = (92, 60, 36);
    public bool Bald { get; init; }
    public bool LongHair { get; init; }
    public bool Beard { get; init; }
    public bool Glasses { get; init; }
    /// <summary>Half the width, height and depth of the head, in distances between the eyes.</summary>
    public double Wide { get; init; } = 1.2;
    public double Tall { get; init; } = 1.85;
    public double Deep { get; init; } = 1.5;
    public double Nose { get; init; } = 1;
    public double MouthDown { get; init; } = 1.08;
    /// <summary>How thick the brows are.</summary>
    public double Brows { get; init; } = 0.052;
    /// <summary>Where the light comes from: −1 the left, 1 the right; and how much of it is everywhere.</summary>
    public double LightFrom { get; init; } = -0.55;
    public double Everywhere { get; init; } = 0.5;

    /// <summary>People who look rather different from one another.</summary>
    public static readonly DrawnPerson[] All =
    {
        new("fair, short hair"),
        new("dark skin, very short hair") { Skin = (112, 72, 50), Hair = (22, 18, 16), Iris = (48, 30, 20), Wide = 1.26, Nose = 1.25, LightFrom = 0.5 },
        new("beard and glasses") { Skin = (206, 158, 124), Hair = (40, 30, 24), Beard = true, Glasses = true, Wide = 1.18, Tall = 1.95 },
        new("long hair, light eyes") { Skin = (236, 194, 170), Hair = (176, 132, 74), Iris = (110, 146, 170), LongHair = true, Brows = 0.034, Wide = 1.12, Tall = 1.78, Nose = 0.8, MouthDown = 1.0 },
        new("bald, long face") { Skin = (214, 166, 134), Hair = (120, 108, 98), Bald = true, Wide = 1.1, Tall = 2.0, Deep = 1.6, Nose = 1.3, MouthDown = 1.2, LightFrom = 0.7, Everywhere = 0.4 },
    };
}

/// <summary>How a drawn head is held in a picture, and what its face does.</summary>
/// <param name="X">Where the middle of the head behind the eyes is, in pixels.</param>
/// <param name="Size">Pixels for the distance between the eyes there.</param>
/// <param name="Tilt">In degrees, clockwise in the picture.</param>
/// <param name="Turn">In degrees, to the right of the picture.</param>
/// <param name="Nod">In degrees, down.</param>
/// <param name="Mouth">How high the gap between the lips is, in distances between the eyes.</param>
internal readonly record struct DrawnFace(double X, double Y, double Size, double Tilt = 0, double Turn = 0, double Nod = 0, double EyeL = 1, double EyeR = 1, double BrowL = 0, double BrowR = 0, double Mouth = 0,
    double Gaze = 0);

internal static class DrawnHead
{
    private readonly record struct V(double X, double Y, double Z)
    {
        public static V operator +(V a, V b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static V operator -(V a, V b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static V operator *(V a, double k) => new(a.X * k, a.Y * k, a.Z * k);
        public double Dot(V b) => X * b.X + Y * b.Y + Z * b.Z;
        public double Length => Math.Sqrt(X * X + Y * Y + Z * Z);
        public V Unit => this * (1 / Math.Max(1e-9, Length));
    }

    private static double Egg(V p, V middle, V r)
    {
        double x = (p.X - middle.X) / r.X, y = (p.Y - middle.Y) / r.Y, z = (p.Z - middle.Z) / r.Z, k0 = Math.Sqrt(x * x + y * y + z * z);
        double a = x / r.X, b = y / r.Y, c = z / r.Z, k1 = Math.Sqrt(a * a + b * b + c * c);
        return k1 < 1e-9 ? -Math.Min(r.X, Math.Min(r.Y, r.Z)) : k0 * (k0 - 1) / k1;
    }

    private static double Joined(double a, double b, double k) { double h = Math.Clamp(0.5 + 0.5 * (b - a) / k, 0, 1); return b + (a - b) * h - k * h * (1 - h); }

    /// <summary>How far a place is from the skin, and from the hair.</summary>
    private static (double Skin, double Hair) Far(DrawnPerson who, V p, double jaw)
    {
        double skull = Egg(p, new(0, -0.38, -0.2), new(who.Wide, who.Tall - 0.38, who.Deep));
        double face = Egg(p, new(0, 0.5 + jaw * 0.42, 0.18), new(who.Wide * 0.86, 1.32 * who.Tall / 1.85 + jaw * 0.5, who.Deep - 0.36));
        double skin = Joined(skull, face, 0.35);
        double front = 0.18 + (who.Deep - 0.36);
        skin = Joined(skin, Egg(p, new(0, 0.36, front - 0.02), new(0.11 + 0.03 * who.Nose, 0.42, 0.16 * who.Nose)), 0.12);
        skin = Joined(skin, Egg(p, new(0, 0.6, front + 0.05 * who.Nose), new(0.17 + 0.03 * who.Nose, 0.13, 0.17 * who.Nose)), 0.1);
        // Lips stand out a little.
        skin = Joined(skin, Egg(p, new(0, who.MouthDown + jaw * 0.5, front - 0.18), new(0.34, 0.16 + jaw * 0.5, 0.14)), 0.12);
        double x = Math.Abs(p.X);
        skin = Joined(skin, Egg(new(x, p.Y, p.Z), new(who.Wide + 0.02, 0.22, -0.25), new(0.1, 0.36, 0.22)), 0.06);
        double hair = who.Bald ? 9 : Egg(p, new(0, -0.62, -0.42), new(who.Wide + 0.12, who.Tall - 0.38, who.Deep + 0.12));
        if (who.LongHair) hair = Math.Min(hair, Egg(new(x, p.Y, p.Z), new(who.Wide - 0.02, 0.9, -0.45), new(0.3, 1.9, 0.75)));
        return (skin, hair);
    }

    /// <summary>Where a place of the face (in distances between the eyes) is seen in the picture.</summary>
    public static (double X, double Y) At(int w, DrawnPerson who, DrawnFace f, double x, double y, double focal = 0.87)
    {
        double z = 2.4;
        for (int i = 0; i < 80; i++) { double d = Far(who, new(x, y, z), f.Mouth).Skin; if (d < 0.002) break; z -= d * 0.9; }
        const double degree = Math.PI / 180;
        double far = focal * w / f.Size;
        var (ct, st, cu, su, cn, sn) = (Math.Cos(f.Tilt * degree), Math.Sin(f.Tilt * degree), Math.Cos(f.Turn * degree), Math.Sin(f.Turn * degree), Math.Cos(f.Nod * degree), Math.Sin(f.Nod * degree));
        V a = new(cu * x + su * z, y, -su * x + cu * z), b = new(a.X, cn * a.Y + sn * a.Z, -sn * a.Y + cn * a.Z);
        double near = 1 / (1 - b.Z / far);
        return (f.X + f.Size * near * (ct * b.X - st * b.Y), f.Y + f.Size * near * (st * b.X + ct * b.Y));
    }

    private static double Step(double from, double to, double v) { double t = Math.Clamp((v - from) / (to - from), 0, 1); return t * t * (3 - 2 * t); }

    /// <summary>Draws a head into a picture (blue, green, red and 255 for each pixel).</summary>
    /// <param name="focal">How far the camera sees apart: the picture's width at a distance of one, 0.87 for about 60 degrees across.</param>
    public static void Draw(byte[] px, int w, int h, DrawnPerson who, DrawnFace f, double focal = 0.87)
    {
        const double degree = Math.PI / 180;
        double far = focal * w / f.Size;
        var (ct, st, cu, su, cn, sn) = (Math.Cos(f.Tilt * degree), Math.Sin(f.Tilt * degree), Math.Cos(f.Turn * degree), Math.Sin(f.Turn * degree), Math.Cos(f.Nod * degree), Math.Sin(f.Nod * degree));
        // The head's own directions as seen from the camera: right, down and towards the camera.
        V Turned(V p)
        {
            V a = new(cu * p.X + su * p.Z, p.Y, -su * p.X + cu * p.Z), b = new(a.X, cn * a.Y + sn * a.Z, -sn * a.Y + cn * a.Z);
            return new(ct * b.X - st * b.Y, st * b.X + ct * b.Y, b.Z);
        }
        V right = Turned(new(1, 0, 0)), down = Turned(new(0, 1, 0)), front = Turned(new(0, 0, 1));
        V Own(V p) => new(p.Dot(right), p.Dot(down), p.Dot(front));
        V light = new V(who.LightFrom, -0.5, 0.75).Unit, own = Own(light);
        // The neck and the shoulders stay nearly where they are.
        double nx = f.X * 0.55 + w * 0.5 * 0.45, top = f.Y + f.Size * 1.1, shoulders = f.Y * 0.4 + 0.6 * (h * 0.42) + f.Size * 2.45;
        double chin = f.X - Math.Sin(f.Tilt * degree) * f.Size * 1.1 + Math.Sin(f.Turn * degree) * f.Size * 0.15;
        Parallel.For(0, h, y =>
        {
            for (int x = 0; x < w; x++)
            {
                double u = x + 0.5, v = y + 0.5, edge = 0;
                (double R, double G, double B) c = default;
                if (v > top)
                {
                    double go = Math.Clamp((v - top) / Math.Max(1, shoulders - top), 0, 1), middle = chin + (nx - chin) * go, half = f.Size * (0.72 + 0.12 * go * go);
                    double cover = Math.Clamp(half - Math.Abs(u - middle) + 0.5, 0, 1);
                    if (cover > 0)
                    {
                        double side = (u - middle) / half, lit = who.Everywhere * 0.8 + 0.35 * Math.Clamp(Math.Sqrt(Math.Max(0, 1 - side * side)) * 0.7 + side * who.LightFrom, 0, 1);
                        (c, edge) = ((who.Skin.R * lit, who.Skin.G * lit, who.Skin.B * lit), cover);
                    }
                    double cloth = v - shoulders - Math.Pow(Math.Abs(u - nx) / (f.Size * 2.7), 2) * f.Size * 0.9 + (Math.Abs(u - nx) < f.Size * 0.8 ? -f.Size * 0.3 * (1 - Math.Pow(Math.Abs(u - nx) / (f.Size * 0.8), 2)) : 0);
                    double shirt = Math.Clamp(cloth + 0.5, 0, 1);
                    if (shirt > 0)
                    {
                        double fold = 0.85 + 0.3 * DrawnPictures.Rough(u / f.Size * 1.3, v / f.Size * 0.6, 3);
                        c = (c.R + (58 * fold - c.R) * shirt, c.G + (84 * fold - c.G) * shirt, c.B + (122 * fold - c.B) * shirt);
                        edge = Math.Max(edge, shirt);
                    }
                }
                if (Math.Abs(u - f.X) < f.Size * 2.9 && Math.Abs(v - f.Y) < f.Size * 3.3) Head(u, v, ref c, ref edge);
                if (edge <= 0) continue;
                int o = (y * w + x) * 4;
                px[o] = (byte)Math.Clamp(px[o] + (c.B - px[o]) * edge + 0.5, 0, 255);
                px[o + 1] = (byte)Math.Clamp(px[o + 1] + (c.G - px[o + 1]) * edge + 0.5, 0, 255);
                px[o + 2] = (byte)Math.Clamp(px[o + 2] + (c.R - px[o + 2]) * edge + 0.5, 0, 255);
            }
        });

        void Head(double u, double v, ref (double R, double G, double B) c, ref double edge)
        {
            // From the camera through the pixel, in the head's own directions.
            V eye = Own(new(0, 0, far)), way = Own(new V((u - f.X) / f.Size, (v - f.Y) / f.Size, -far).Unit);
            double t = Math.Max(0, far - 2.6), least = 9;
            bool hit = false, hair = false;
            V p = default;
            for (int i = 0; i < 60; i++)
            {
                p = eye + way * t;
                var (s, k) = Far(who, p, f.Mouth);
                double d = Math.Min(s, k);
                least = Math.Min(least, d);
                if (d < 0.004) { (hit, hair) = (true, k < s); break; }
                t += d * 0.92;
                if (t > far + 2.4) break;
            }
            double cover = hit ? 1 : Math.Clamp(0.6 - least * f.Size, 0, 1);
            if (cover <= 0) return;
            const double e = 0.02;
            double at = Math.Min(Far(who, p, f.Mouth).Skin, Far(who, p, f.Mouth).Hair);
            double Of(V q) { var (s, k) = Far(who, q, f.Mouth); return Math.Min(s, k); }
            V n = new V(Of(p + new V(e, 0, 0)) - at, Of(p + new V(0, e, 0)) - at, Of(p + new V(0, 0, e)) - at).Unit;
            double shine = Math.Max(0, n.Dot(own)), all = who.Everywhere + (1.12 - who.Everywhere) * shine;
            var colour = hair ? Haired(p) : Skinned(p, n, 1.2 / f.Size);
            (double R, double G, double B) made = (colour.R * all, colour.G * all, colour.B * all);
            c = edge > 0 ? (c.R + (made.R - c.R) * cover, c.G + (made.G - c.G) * cover, c.B + (made.B - c.B) * cover) : made;
            edge = Math.Max(edge, cover);
        }

        (double R, double G, double B) Haired(V p)
        {
            double streak = 0.72 + 0.56 * DrawnPictures.Rough(p.X * 16 + p.Z * 9, p.Y * 2.2 + p.Z, 3);
            return (who.Hair.R * streak, who.Hair.G * streak, who.Hair.B * streak);
        }

        (double R, double G, double B) Skinned(V p, V n, double fine)
        {
            double x = p.X, y = p.Y, ax = Math.Abs(x);
            double spots = 0.95 + 0.1 * DrawnPictures.Rough(x * 5 + 31, y * 5 + p.Z * 3 + 17, 4);
            (double R, double G, double B) c = (who.Skin.R * spots, who.Skin.G * spots * 0.995, who.Skin.B * spots * 0.99);
            void Over((double R, double G, double B) with, double much) { if (much > 0) c = (c.R + (with.R - c.R) * much, c.G + (with.G - c.G) * much, c.B + (with.B - c.B) * much); }
            // A shade under how a line is drawn: 1 inside, 0 outside, soft over a pixel.
            double In(double d) => Math.Clamp(0.5 - d / fine, 0, 1);
            if (p.Z < 0.1) return c;
            // Cheeks are a little redder, the sockets of the eyes darker.
            double red = Math.Exp(-(Math.Pow(ax - 0.62, 2) + Math.Pow(y - 0.62, 2)) * 7) * 0.16;
            Over((c.R * 1.02, c.G * 0.82, c.B * 0.8), red * 2);
            Over((c.R * 0.72, c.G * 0.66, c.B * 0.66), Math.Exp(-(Math.Pow((ax - 0.46) / 0.32, 2) + Math.Pow((y + 0.05) / 0.17, 2)) * 1.4) * 0.6);
            // The sides of the nose, and what is under it.
            Over((c.R * 0.7, c.G * 0.62, c.B * 0.6), Math.Exp(-(Math.Pow((ax - 0.21) / 0.07, 2) + Math.Pow((y - 0.6) / 0.12, 2))) * 0.6);
            Over((c.R * 0.3, c.G * 0.22, c.B * 0.2), Math.Exp(-(Math.Pow((ax - 0.1) / 0.055, 2) + Math.Pow((y - 0.71) / 0.03, 2)) * 1.2) * 0.9);
            if (who.Beard)
            {
                double jaw = 1.0 + 0.55 * ax * ax * 0, edgeOf = Math.Min(y - (0.98 - 0.5 * Math.Max(0, ax - 0.35)), 9);
                double much = Step(0, 0.12, edgeOf) * (0.75 + 0.25 * DrawnPictures.Rough(x * 26, y * 22, 2));
                much = Math.Max(much, Step(0.1, 0.02, Math.Abs(y - (who.MouthDown - 0.19))) * Step(0.5, 0.36, ax) * 0.9);
                Over((who.Hair.R * 1.1 * jaw, who.Hair.G * 1.1, who.Hair.B * 1.1), much);
            }

            // Lips and what is between them; the lower one goes down with the jaw.
            double gap = f.Mouth, mw = 0.41 - 0.1 * Math.Min(1, gap * 1.6), my = who.MouthDown;
            double q = ax / mw;
            if (q < 1.15)
            {
                double round = Math.Sqrt(Math.Max(0, 1 - q * q)), line = my + 0.02 * q * q;
                double upTop = line - round * (0.105 - 0.03 * Math.Exp(-ax * ax * 160)), low = line + gap * round, lowEnd = low + round * 0.135;
                Over((176, 92, 88), In(upTop - y) * In(y - lowEnd) * 0.8 * (who.Skin.R > 160 ? 1 : 0.55));
                double inside = In(line - y) * In(y - low);
                if (gap > 0.01)
                {
                    Over((44, 16, 18), inside);
                    Over((226, 220, 208), inside * In(y - (line + Math.Min(0.075, gap * 0.4) * round)) * In(q - 0.82));
                    Over((168, 72, 74), inside * In((low - gap * 0.26 * round) - y) * In(q - 0.7) * (gap > 0.14 ? 1 : 0));
                }
                else Over((92, 40, 38), Math.Exp(-Math.Pow((y - line) / 0.017, 2)) * Step(1.1, 0.95, q) * 0.85);
                Over((c.R * 0.8, c.G * 0.74, c.B * 0.74), Math.Exp(-Math.Pow((y - lowEnd - 0.05) / 0.05, 2)) * Step(0.8, 0.3, q) * 0.5);
            }

            // Eyes: white, iris, pupil, a light in it; lids with lashes, that come down from above.
            foreach (int side in new[] { -1, 1 })
            {
                double open = side < 0 ? f.EyeL : f.EyeR, ex = x - side * 0.5, a = ex * side;   // a: outward
                double qe = ex / 0.235;
                if (Math.Abs(qe) < 1.25 && Math.Abs(y) < 0.4)
                {
                    double arc = Math.Sqrt(Math.Max(0, 1 - qe * qe)), under = 0.062 * arc - 0.012 * a / 0.235, over = under - (0.062 + 0.098) * arc * Math.Min(1.35, open);
                    double ball = In(over - y) * In(y - under) * (open > 0.03 ? 1 : 0);
                    Over((232, 226, 220), ball);
                    double gx = ex - 0.12 * f.Gaze, gy = y + 0.012, r = Math.Sqrt(gx * gx + gy * gy);
                    Over((who.Iris.R * (0.75 + 1.6 * r), who.Iris.G * (0.75 + 1.6 * r), who.Iris.B * (0.75 + 1.6 * r)), ball * In(r - 0.093));
                    Over((26, 20, 18), ball * In(Math.Abs(r - 0.091) - 0.008) * 0.6);
                    Over((14, 12, 12), ball * In(r - 0.04));
                    Over((250, 250, 250), ball * In(Math.Sqrt(Math.Pow(gx + 0.03, 2) + Math.Pow(gy + 0.035, 2)) - 0.017));
                    Over((c.R * 0.6, c.G * 0.55, c.B * 0.55), ball * Math.Exp(-Math.Max(0, y - over) / 0.025) * 0.6);
                    // The edge of the upper lid with its lashes, the fold over it, and a faint lower edge.
                    double lid = open > 0.03 ? over : under;
                    Over((38, 26, 22), Math.Exp(-Math.Pow((y - lid) / (0.018 + 0.006 * Math.Max(0, a / 0.235)), 2)) * Step(1.12, 0.94, Math.Abs(qe)) * 0.9);
                    Over((c.R * 0.66, c.G * 0.6, c.B * 0.58), Math.Exp(-Math.Pow((y - (-0.155 * arc - 0.012)) / 0.014, 2)) * Step(1.1, 0.85, Math.Abs(qe)) * 0.6);
                    Over((c.R * 0.7, c.G * 0.62, c.B * 0.6), Math.Exp(-Math.Pow((y - under) / 0.012, 2)) * Step(1.1, 0.85, Math.Abs(qe)) * 0.5);
                }
                // Brows: higher when raised, drawn down and together when knit.
                double up = side < 0 ? f.BrowL : f.BrowR, bx = (a - 0.02 + (up < 0 ? -0.05 * up : 0)) / 0.34;
                if (Math.Abs(bx) < 1.1)
                {
                    double by = -0.335 - (up > 0 ? 0.14 : 0.08) * up - 0.05 * (1 - bx * bx) + 0.035 * Math.Max(0, bx) * bx, thick = who.Brows * (1 - 0.55 * Math.Max(0, bx)) * Step(1.08, 0.8, Math.Abs(bx));
                    Over((who.Hair.R * 0.8, who.Hair.G * 0.8, who.Hair.B * 0.8), Step(1, 0.5, Math.Abs(y - by) / Math.Max(1e-6, thick)) * (0.75 + 0.25 * DrawnPictures.Rough(x * 34, y * 12, 2)));
                }
                if (who.Glasses)
                {
                    double gx = Math.Abs(ex) - 0.27, gy = Math.Abs(y - 0.03) - 0.17, ring = Math.Sqrt(Math.Pow(Math.Max(0, gx), 2) + Math.Pow(Math.Max(0, gy), 2)) + Math.Min(0, Math.Max(gx, gy)) - 0.09;
                    Over((28, 28, 32), In(Math.Abs(ring) - 0.02));
                    if (side > 0) Over((28, 28, 32), In(Math.Abs(y + 0.03) - 0.018) * In(ax - 0.15));
                    Over((28, 28, 32), In(Math.Abs(y + 0.05) - 0.018) * In(0.85 - ax) * (p.Z > 0 ? 1 : 0));
                }
            }
            return c;
        }
    }

    /// <summary>A room behind somebody who sits in front of the camera: a wall, a shelf and a window, out of focus.</summary>
    public static byte[] Room(int w, int h)
    {
        var px = new byte[w * h * 4];
        Parallel.For(0, h, y =>
        {
            for (int x = 0; x < w; x++)
            {
                double u = (x + 0.5) / w, v = (y + 0.5) / h;
                (double R, double G, double B) c = (168 - 30 * v, 164 - 32 * v, 158 - 30 * v);
                double window = Step(0.72, 0.76, u) * Step(0.98, 0.95, u) * Step(0.08, 0.12, v) * Step(0.6, 0.56, v);
                c = (c.R + (226 - c.R) * window, c.G + (234 - c.G) * window, c.B + (240 - c.B) * window);
                double shelf = Step(0.03, 0.05, u) * Step(0.3, 0.28, u) * Step(0.1, 0.13, v) * Step(0.75, 0.72, v);
                double book = DrawnPictures.Rough(Math.Floor(u * 60) * 3.7, Math.Floor(v * 5) * 9.1, 1), row = v * 5 - Math.Floor(v * 5);
                (double R, double G, double B) b = row > 0.86 ? (112.0, 84.0, 60.0) : (70 + 130 * book, 60 + 90 * (1 - book), 60 + 80 * Math.Abs(0.5 - book));
                c = (c.R + (b.R - c.R) * shelf * 0.8, c.G + (b.G - c.G) * shelf * 0.8, c.B + (b.B - c.B) * shelf * 0.8);
                int o = (y * w + x) * 4;
                (px[o], px[o + 1], px[o + 2], px[o + 3]) = ((byte)Math.Clamp(c.B, 0, 255), (byte)Math.Clamp(c.G, 0, 255), (byte)Math.Clamp(c.R, 0, 255), 255);
            }
        });
        return px;
    }

    /// <summary>
    /// Somebody who speaks for a while: looks about, nods, leans, blinks, raises the brows now and then, and moves the mouth
    /// in the rhythm of speech, with pauses.
    /// </summary>
    /// <param name="lively">How much the head moves: 1 is up to about 25 degrees to the side.</param>
    public static DrawnFace Speaking(double t, int w, int h, double size, double lively = 1)
    {
        double turn = lively * (15 * Math.Sin(t * 1.15 + 0.4) + 9 * Math.Sin(t * 2.3 + 1.9)), nod = lively * (6 * Math.Sin(t * 1.7 + 0.8) + 3.5 * Math.Sin(t * 4.1)), tilt = lively * (7 * Math.Sin(t * 0.9 + 2.2) + 2 * Math.Sin(t * 3.1));
        double x = w * 0.5 + lively * size * (0.55 * Math.Sin(t * 0.8 + 1) + 0.12 * Math.Sin(t * 2.6)), y = h * 0.42 + lively * size * (0.22 * Math.Sin(t * 1.3) + 0.08 * Math.Sin(t * 3.7));
        double eyes = Blink(t), brows = Bump(t, 1.7, 0.9) + Bump(t, 6.2, 1.2) - 0.8 * Bump(t, 4.1, 0.9);
        return new(x, y, size * (1 + lively * 0.05 * Math.Sin(t * 0.7)), tilt, turn, nod, eyes, eyes, brows, brows, Mouth(t), 0.6 * Math.Sin(t * 1.9));
    }

    /// <summary>When the eyes shut: a little after 1, 3.6, 5.2 and 7.9 seconds, and so on.</summary>
    public static double Blink(double t)
    {
        double own = t % 8.5;
        foreach (double at in new[] { 1.0, 3.6, 5.2, 7.9 })
        {
            double d = own - at;
            if (d is >= 0 and < 0.24) return d < 0.07 ? 1 - d / 0.07 : d < 0.13 ? 0 : (d - 0.13) / 0.11;
        }
        return 1;
    }

    /// <summary>How far the mouth is open, in distances between the eyes: speech with pauses.</summary>
    public static double Mouth(double t)
    {
        double own = t % 5;
        if (own is < 0.6 or > 4.1) return 0;
        double said = Math.Sin((own - 0.6) * Math.PI * 2 * 1.9) * 0.5 + Math.Sin((own - 0.6) * Math.PI * 2 * 3.1 + 1) * 0.35;
        return Math.Clamp(said, 0, 1) * 0.42;
    }

    private static double Bump(double t, double at, double over) { double d = (t % 8.5 - at) / over; return d is > 0 and < 1 ? Step(0, 0.25, d) * Step(1, 0.75, d) : 0; }

    /// <summary>A picture of somebody in the room, with the grain of a small camera.</summary>
    public static byte[] Picture(byte[] room, int w, int h, DrawnPerson who, DrawnFace? face, double noise, int seed, double focal = 0.87)
    {
        var px = (byte[])room.Clone();
        if (face is { } f) Draw(px, w, h, who, f, focal);
        return noise > 0 ? PaintOutTests.Grainy(px, noise, seed) : px;
    }
}
