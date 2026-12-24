using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>
/// Draws a 3D picture plainly, with the program's own sums: every shape in the right place, lighter where it faces the lamp,
/// with its edges, but without shadows, mirrors and grain. Only used where no graphics can be used at all, so that the
/// scene is still there.
/// </summary>
internal static class SolidPlain
{
    private const int Fine = 2;

    public static byte[] Picture(SolidFrame f, int width, int height, FigureInks inks, double unit, SolidWindow? window = null)
    {
        var place = window ?? new SolidWindow(0, 0, width, height);
        var (sx, sy, ox, oy) = place.Into(width, height);
        int w = width * Fine, h = height * Fine;
        var look = SolidColours.Of(f.Look, inks);
        var colour = new float[w * h * 4];
        var depth = new float[w * h];
        Array.Fill(depth, float.PositiveInfinity);
        var c = f.Camera;
        V3 forward = c.Forward, across = c.Across, rise = c.Rise;
        var (zx, zy) = c.Zoom(place.W / place.H);
        (zx, zy) = (zx * sx, zy * sy);
        double near = Math.Max(0.02, (c.Target - c.Eye).Length * 0.03);
        (double X, double Y, double Z) See(V3 p) { var d = p - c.Eye; double z = d.Dot(forward); return ((0.5 + 0.5 * (zx * d.Dot(across) / z + ox)) * w, (0.5 - 0.5 * (zy * d.Dot(rise) / z + oy)) * h, z); }

        void Put(int at, float z, (float R, float G, float B) k, float solid, bool hides)
        {
            float rest = 1 - solid;
            colour[at * 4] = k.R * solid + colour[at * 4] * rest;
            colour[at * 4 + 1] = k.G * solid + colour[at * 4 + 1] * rest;
            colour[at * 4 + 2] = k.B * solid + colour[at * 4 + 2] * rest;
            colour[at * 4 + 3] = solid + colour[at * 4 + 3] * rest;
            if (hides) depth[at] = z;
        }

        if (f.Parts.Any(p => p.Dress?.Own is not null)) OwnShaders.LeftOut();
        var lamps = f.Lamps.Select(l => (Way: (l.From - l.At).Unit, Colour: look.Linear(l.Color), l.Strength)).ToList();
        foreach (var p in f.Parts.Where(p => p.Opacity > 0.01).OrderBy(p => Solid(p) < 0.99).ThenByDescending(p => (p.At.At - c.Eye).Length))
        {
            var own = f.Look == SolidLook.Clay ? (0.78f, 0.73f, 0.66f) : f.Look is SolidLook.Blueprint or SolidLook.Sketch ? look.Paper : p.Dress is { } dress ? SolidPictures.Plainly(dress, look, look.Linear(p.Color)) : look.Linear(p.Color);
            float solid = (float)Solid(p);
            double top = p.Dress?.Scan?.Level ?? double.MaxValue, glow = Math.Min(1, p.Dress?.GlowStrength ?? 0);
            var mesh = p.Mesh;
            int n = mesh.PointCount;
            var at = new (double X, double Y, double Z)[n];
            var high = new double[n];
            var light = new (float R, float G, float B)[n];
            for (int k = 0; k < n; k++)
            {
                var q = p.At.Of(mesh.Place(k));
                at[k] = See(q);
                high[k] = q.Z;
                var facing = p.At.Facing(mesh.Faces3(k));
                if (facing.Dot(c.Eye - q) < 0) facing = -facing;
                double r = 0.42 + 0.1 * facing.Z, g = r, b = r;
                foreach (var (way, lit, strong) in lamps) { double l = Math.Max(0, facing.Dot(way)) * 0.72 * strong; r += lit.R * l; g += lit.G * l; b += lit.B * l; }
                if (p.Plain) r = g = b = 1;
                (r, g, b) = (r + (1.25 - r) * glow, g + (1.25 - g) * glow, b + (1.25 - b) * glow);
                (r, g, b) = (r + (1 - r) * p.Even, g + (1 - g) * p.Even, b + (1 - b) * p.Even);
                int o = k * SolidMesh.Stride + 8;
                float share = mesh.Points[o + 3];
                light[k] = ((float)(r * (own.Item1 + (mesh.Points[o] - own.Item1) * share)), (float)(g * (own.Item2 + (mesh.Points[o + 1] - own.Item2) * share)), (float)(b * (own.Item3 + (mesh.Points[o + 2] - own.Item3) * share)));
            }
            for (int i = 0; i < mesh.Faces.Length; i += 3)
            {
                int ia = mesh.Faces[i], ib = mesh.Faces[i + 1], ic = mesh.Faces[i + 2];
                var (a, b, e) = (at[ia], at[ib], at[ic]);
                if (a.Z < near || b.Z < near || e.Z < near) continue;
                double area = (b.X - a.X) * (e.Y - a.Y) - (e.X - a.X) * (b.Y - a.Y);
                if (Math.Abs(area) < 1e-9) continue;
                int x0 = Math.Max(0, (int)Math.Floor(Math.Min(a.X, Math.Min(b.X, e.X)))), x1 = Math.Min(w - 1, (int)Math.Ceiling(Math.Max(a.X, Math.Max(b.X, e.X))));
                int y0 = Math.Max(0, (int)Math.Floor(Math.Min(a.Y, Math.Min(b.Y, e.Y)))), y1 = Math.Min(h - 1, (int)Math.Ceiling(Math.Max(a.Y, Math.Max(b.Y, e.Y))));
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                    {
                        double px = x + 0.5, py = y + 0.5;
                        double u = ((b.X - px) * (e.Y - py) - (e.X - px) * (b.Y - py)) / area, v = ((e.X - px) * (a.Y - py) - (a.X - px) * (e.Y - py)) / area, s = 1 - u - v;
                        if (u < 0 || v < 0 || s < 0 || high[ia] * u + high[ib] * v + high[ic] * s > top) continue;
                        float z = (float)(1 / (u / a.Z + v / b.Z + s / e.Z));
                        int o = y * w + x;
                        if (z >= depth[o]) continue;
                        var (la, lb, le) = (light[ia], light[ib], light[ic]);
                        Put(o, z, ((float)(la.R * u + lb.R * v + le.R * s), (float)(la.G * u + lb.G * v + le.G * s), (float)(la.B * u + lb.B * v + le.B * s)), solid, solid > 0.98f);
                    }
            }
        }

        // Lines: small dots set close together.
        var strokes = SolidStrokes.Of(f, look, (int)place.H, (int)place.W, unit);
        for (int i = 0; i < strokes.Count; i += 16)
        {
            V3 from = new(strokes[i], strokes[i + 1], strokes[i + 2]), to = new(strokes[i + 4], strokes[i + 5], strokes[i + 6]);
            double wide = strokes[i + 3] * unit * Fine / 2, dash = strokes[i + 7];
            var (a, b) = (See(from), See(to));
            if (a.Z < near || b.Z < near) continue;
            double far = Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
            if (far > 4 * (w + h)) continue;
            int steps = Math.Max(1, (int)Math.Ceiling(far / Math.Max(0.5, wide * 0.7)));
            for (int k = 0; k <= steps; k++)
            {
                double s = k / (double)steps, along = strokes[i + 12] + (strokes[i + 13] - strokes[i + 12]) * s, x = a.X + (b.X - a.X) * s, y = a.Y + (b.Y - a.Y) * s;
                double z = 1 / ((1 - s) / a.Z + s / b.Z) * 0.994;
                bool gap = along / Math.Abs(dash) % 1 > 0.56;
                for (int yy = (int)Math.Floor(y - wide); yy <= y + wide; yy++)
                    for (int xx = (int)Math.Floor(x - wide); xx <= x + wide; xx++)
                    {
                        if (xx < 0 || yy < 0 || xx >= w || yy >= h || (xx + 0.5 - x) * (xx + 0.5 - x) + (yy + 0.5 - y) * (yy + 0.5 - y) > wide * wide) continue;
                        int o = yy * w + xx;
                        bool behind = z > depth[o];
                        double strong = behind ? strokes[i + 14] * strokes[i + 11] : strokes[i + 11];
                        if (strong < 0.02 || gap && (behind || dash > 0)) continue;
                        float solid = (float)Math.Min(1, strong);
                        // The dots lie over each other, so a weak line is mixed only up to its own strength.
                        if (colour[o * 4 + 3] >= 1 || solid >= 1) { var k3 = (strokes[i + 8], strokes[i + 9], strokes[i + 10]); if (Math.Abs(colour[o * 4] - k3.Item1) > 0.002 || solid >= 1) Put(o, 0, k3, solid * 0.6f + 0.4f * (solid >= 1 ? 1 : 0), false); }
                        else Put(o, 0, (strokes[i + 8], strokes[i + 9], strokes[i + 10]), solid, false);
                    }
            }
        }

        var made = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                double r = 0, g = 0, b = 0, s = 0;
                for (int k = 0; k < Fine * Fine; k++)
                {
                    int o = ((y * Fine + k / Fine) * w + x * Fine + k % Fine) * 4;
                    r += colour[o]; g += colour[o + 1]; b += colour[o + 2]; s += colour[o + 3];
                }
                if (s <= 0) continue;
                byte One(double v) => (byte)Math.Round(Encoded(Math.Min(1, v / s)) * (s / (Fine * Fine)) * 255);
                int at = (y * width + x) * 4;
                (made[at], made[at + 1], made[at + 2], made[at + 3]) = (One(b), One(g), One(r), (byte)Math.Round(s / (Fine * Fine) * 255));
            }
        return made;

        static double Encoded(double c) => c <= 0.0031308 ? c * 12.92 : 1.055 * Math.Pow(c, 1 / 2.4) - 0.055;
        static double Solid(SolidPart p) => p.Material.Glass > 0.02 || p.Material.Name == "hologram" ? p.Opacity * 0.4 : p.Opacity;
    }
}
