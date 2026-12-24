namespace ClickTrail.Windows;

/// <summary>
/// How a head is held in a picture. Lengths are counted in the distance between the eyes; x goes to the right, y down and
/// z towards the camera, all from the middle of the head behind the eyes.
/// </summary>
/// <param name="X">Where the middle of the head is, in pixels.</param>
/// <param name="Y">The same, downward.</param>
/// <param name="Size">How many pixels the distance between the eyes would be there.</param>
/// <param name="Tilt">Tilted clockwise, in radians.</param>
/// <param name="Turn">Turned to the right of the picture.</param>
/// <param name="Nod">Nodded down.</param>
internal readonly record struct HeadPose(double X, double Y, double Size, double Tilt, double Turn, double Nod)
{
    /// <summary>Nine numbers that turn a place of the head as it is held: three for x, three for y, three for z.</summary>
    public unsafe void Turned(double* r)
    {
        var (ct, st, cu, su, cn, sn) = (Math.Cos(Tilt), Math.Sin(Tilt), Math.Cos(Turn), Math.Sin(Turn), Math.Cos(Nod), Math.Sin(Nod));
        // First turned about the upright line, then nodded, then tilted.
        Row(r, cu, 0, su); Row(r + 3, -sn * su, cn, sn * cu); Row(r + 6, -cn * su, -sn, cn * cu);
        Tilted(r, ct, st);
    }

    /// <summary>How those numbers change with the tilt, the turn and the nod.</summary>
    public unsafe void Changes(double* tilt, double* turn, double* nod)
    {
        var (ct, st, cu, su, cn, sn) = (Math.Cos(Tilt), Math.Sin(Tilt), Math.Cos(Turn), Math.Sin(Turn), Math.Cos(Nod), Math.Sin(Nod));
        Row(tilt, cu, 0, su); Row(tilt + 3, -sn * su, cn, sn * cu); Row(tilt + 6, 0, 0, 0);
        for (int i = 0; i < 3; i++) { var (a, b) = (tilt[i], tilt[3 + i]); (tilt[i], tilt[3 + i]) = (-st * a - ct * b, ct * a - st * b); }
        Row(turn, -su, 0, cu); Row(turn + 3, -sn * cu, 0, -sn * su); Row(turn + 6, -cn * cu, 0, -cn * su);
        Tilted(turn, ct, st);
        Row(nod, 0, 0, 0); Row(nod + 3, -cn * su, -sn, cn * cu); Row(nod + 6, sn * su, -cn, -sn * cu);
        Tilted(nod, ct, st);
    }

    /// <summary>
    /// The same head, counted from another straight. What was taken for straight at first may be nodded a little for this
    /// person; then a head that turns would seem to tilt as well.
    /// </summary>
    public unsafe HeadPose CountedFrom(double nod)
    {
        double* r = stackalloc double[9];
        Turned(r);
        var (c, s) = (Math.Cos(nod), Math.Sin(nod));
        for (int i = 0; i < 9; i += 3) (r[i + 1], r[i + 2]) = (r[i + 1] * c + r[i + 2] * s, r[i + 2] * c - r[i + 1] * s);
        return this with { Tilt = Math.Atan2(-r[1], r[4]), Turn = Math.Atan2(-r[6], r[8]), Nod = Math.Asin(Math.Clamp(-r[7], -1, 1)) };
    }

    private static unsafe void Row(double* r, double a, double b, double c) => (r[0], r[1], r[2]) = (a, b, c);
    private static unsafe void Tilted(double* r, double c, double s) { for (int i = 0; i < 3; i++) { var (a, b) = (r[i], r[3 + i]); (r[i], r[3 + i]) = (c * a - s * b, s * a + c * b); } }

    /// <summary>Where a place of the head is seen, with the camera so far away.</summary>
    public unsafe (double X, double Y) Seen(double x, double y, double z, double far)
    {
        double* r = stackalloc double[9];
        Turned(r);
        double near = 1 / (1 - (r[6] * x + r[7] * y + r[8] * z) / far);
        return (X + Size * near * (r[0] * x + r[1] * y + r[2] * z), Y + Size * near * (r[3] * x + r[4] * y + r[5] * z));
    }

    public bool Real => double.IsFinite(X + Y + Size + Tilt + Turn + Nod);
}

/// <summary>The form of a head: an egg. Good enough to tell a turn from a step aside, and the same for everybody.</summary>
internal static class HeadShape
{
    /// <summary>Half its width, height and depth, and how far its middle is below the eyes.</summary>
    public const double A = 1.2, B = 1.9, C = 1.45, Down = 0.3;

    /// <summary>How far in front of the middle a place of the face is.</summary>
    public static double Depth(double x, double y) => C * Math.Sqrt(Math.Max(0.04, 1 - x * x / (A * A) - (y - Down) * (y - Down) / (B * B))) + Nose(x, y);

    /// <summary>How far the nose stands out: from nothing between the eyes to most at its tip.</summary>
    public static double Nose(double x, double y)
    {
        double side = 1 - x * x / (0.27 * 0.27);
        if (side <= 0 || y is < -0.05 or > 0.86) return 0;
        double down = y < 0.6 ? (y + 0.05) / 0.65 : Math.Max(0, 1 - (y - 0.6) / 0.26);
        return 0.34 * side * down * (y < 0.6 ? 0.35 + 0.65 * down : 1);
    }

    /// <summary>True for a place on the face: no hair, no ears.</summary>
    public static bool OnFace(double x, double y, double z) => z > 0.3 && x * x / (1.06 * 1.06) + (y - 0.32) * (y - 0.32) / (1.5 * 1.5) < 1;

    /// <summary>How far away the camera is thought to be, in distances between the eyes: most see a little more than 60 degrees across.</summary>
    public static double Far(double size, int width) => Math.Clamp(width / (1.2 * Math.Max(1, size)), 5, 60);

    /// <summary>The place of the head that is seen at a place of the picture; null beside it.</summary>
    public static unsafe (double X, double Y, double Z)? At(double* r, HeadPose pose, double far, double u, double v)
    {
        double z = C;
        (double X, double Y, double Z)? found = null;
        for (int round = 0; round < 4; round++)
        {
            double near = 1 / (1 - z / far), x = (u - pose.X) / (pose.Size * near), y = (v - pose.Y) / (pose.Size * near);
            // A line straight into the picture, in the head's own directions.
            double ox = r[0] * x + r[3] * y, oy = r[1] * x + r[4] * y - Down, oz = r[2] * x + r[5] * y, dx = r[6], dy = r[7], dz = r[8];
            double a = dx * dx / (A * A) + dy * dy / (B * B) + dz * dz / (C * C), b = ox * dx / (A * A) + oy * dy / (B * B) + oz * dz / (C * C);
            double c = ox * ox / (A * A) + oy * oy / (B * B) + oz * oz / (C * C) - 1, d = b * b - a * c;
            if (d < 0) return null;
            z = (-b + Math.Sqrt(d)) / a;
            var egg = (X: ox + z * dx, Y: oy + z * dy + Down, Z: oz + z * dz);
            // The nose stands out from it, towards the viewer or not.
            if (egg.Z > 0.5)
                for (int i = 0; i < 4; i++)
                {
                    double more = Depth(ox + z * dx, oy + z * dy + Down) - (oz + z * dz);
                    z += more * 0.7 / Math.Max(0.4, dz);
                }
            found = (ox + z * dx, oy + z * dy + Down, oz + z * dz);
        }
        return found;
    }
}

/// <summary>A part of a picture round a head in greys, with smaller copies, all without what changes slowly across them: that is light and shade.</summary>
internal sealed class HeadPicture
{
    internal sealed record Level(float[] Light, float[] Across, float[] Down, int W, int H);

    public GreyPicture Grey { get; }
    public IReadOnlyList<Level> Levels { get; }
    /// <summary>Where the part begins in the picture.</summary>
    public int X { get; }
    public int Y { get; }
    /// <summary>How many times the picture is halved for the first level: a large face says no more in its finest grain.</summary>
    public int Fine { get; }

    /// <summary>How many times a picture with a face so large (the distance between its eyes, in pixels) is halved.</summary>
    public static int FineOf(double size) => size >= 112 ? 2 : size >= 54 ? 1 : 0;

    /// <param name="size">How many pixels the distance between the eyes is.</param>
    public HeadPicture(float[] light, int w, int h, int x, int y, double size, int fine)
    {
        (Grey, X, Y) = (GreyPicture.Of(light, w, h), x, y);
        Fine = Math.Min(fine, Grey.Levels.Count - 1);
        var levels = new List<Level>();
        for (int l = Fine; l < Grey.Levels.Count && (l == Fine || size / (1 << l) >= 7); l++)
        {
            var from = Grey.Levels[l];
            levels.Add(Even(from.Light, from.W, from.H, Math.Max(2, (int)Math.Round(0.3 * size / (1 << l)))));
        }
        Levels = levels;
    }

    private static Level Even(float[] light, int w, int h, int reach)
    {
        // What is usual round each pixel, from running sums, is taken away.
        var sums = new double[(w + 1) * (h + 1)];
        for (int y = 0; y < h; y++)
        {
            double row = 0;
            for (int x = 0; x < w; x++) { row += light[y * w + x]; sums[(y + 1) * (w + 1) + x + 1] = sums[y * (w + 1) + x + 1] + row; }
        }
        var made = new float[light.Length];
        for (int y = 0; y < h; y++)
        {
            int a = Math.Max(0, y - reach), b = Math.Min(h, y + reach + 1);
            for (int x = 0; x < w; x++)
            {
                int c = Math.Max(0, x - reach), d = Math.Min(w, x + reach + 1);
                made[y * w + x] = light[y * w + x] - (float)((sums[b * (w + 1) + d] - sums[a * (w + 1) + d] - sums[b * (w + 1) + c] + sums[a * (w + 1) + c]) / ((b - a) * (d - c)));
            }
        }
        var (across, down) = (new float[made.Length], new float[made.Length]);
        for (int y = 0; y < h; y++)
        {
            int up = Math.Max(0, y - 1) * w, low = Math.Min(h - 1, y + 1) * w, row = y * w;
            for (int x = 0; x < w; x++)
            {
                across[row + x] = (made[row + Math.Min(w - 1, x + 1)] - made[row + Math.Max(0, x - 1)]) * 0.5f;
                down[row + x] = (made[low + x] - made[up + x]) * 0.5f;
            }
        }
        return new Level(made, across, down, w, h);
    }

    /// <summary>The grey at a place of the whole picture.</summary>
    public float At(double x, double y) => GreyPicture.Sample(Grey.Levels[0].Light, Grey.W, Grey.H, x - X, y - Y);
}

/// <summary>
/// A head as it looked in one picture, laid on the form of a head, and found in others: moved, larger or smaller, tilted,
/// turned and nodding, where the pictures agree best. Eyes that shut and a mouth that speaks have little say in it.
/// </summary>
internal sealed class HeadMatch
{
    /// <summary>What was found.</summary>
    /// <param name="Like">How alike the pictures are there: 1 the same, 0 nothing in common.</param>
    /// <param name="Kept">The share of the points that agree.</param>
    /// <param name="Inside">The share of the points that are seen.</param>
    public readonly record struct Found(HeadPose Pose, double Like, double Kept, double Inside);

    private sealed record Points(float[] X, float[] Y, float[] Z, float[] Light, float[] Trust, float[] Says)
    {
        public int Count => X.Length;
    }

    private readonly List<Points> _levels = new();
    /// <summary>How the head was held in that picture.</summary>
    public HeadPose From { get; }
    private readonly int _width, _fine;

    private HeadMatch(HeadPose from, int width, int fine) => (From, _width, _fine) = (from, width, fine);

    /// <summary>What to look for, from a picture in which it is known how the head is held; null when there is too little to go by.</summary>
    /// <param name="width">How wide the whole picture is.</param>
    public static unsafe HeadMatch? Of(HeadPicture picture, HeadPose pose, int width, int most = 1400)
    {
        var made = new HeadMatch(pose, width, picture.Fine);
        double* r = stackalloc double[9];
        pose.Turned(r);
        double far = HeadShape.Far(pose.Size, width);
        for (int l = 0; l < picture.Levels.Count; l++)
        {
            var level = picture.Levels[l];
            double k = 1 << (l + picture.Fine);
            int cell = Math.Max(1, (int)Math.Round(Math.Sqrt(Math.PI * 1.06 * 1.5 * pose.Size * pose.Size / (k * k) / most)));
            var best = new Dictionary<int, (int At, float Much, float X, float Y, float Z)>();
            for (int y = 1; y < level.H - 1; y++)
                for (int x = 1; x < level.W - 1; x++)
                {
                    int i = y * level.W + x, field = y / cell * 65536 + x / cell;
                    float much = level.Across[i] * level.Across[i] + level.Down[i] * level.Down[i];
                    if (much < 0.3f || best.TryGetValue(field, out var has) && has.Much >= much) continue;
                    if (HeadShape.At(r, pose, far, (x + 0.5) * k + picture.X, (y + 0.5) * k + picture.Y) is not { } p || !HeadShape.OnFace(p.X, p.Y, p.Z)) continue;
                    best[field] = (i, much, (float)p.X, (float)p.Y, (float)p.Z);
                }
            var chosen = best.Values.OrderBy(b => b.At).ToArray();
            if (chosen.Length < 40) { if (l == 0) return null; break; }
            made._levels.Add(new Points(Array.ConvertAll(chosen, c => c.X), Array.ConvertAll(chosen, c => c.Y), Array.ConvertAll(chosen, c => c.Z), Array.ConvertAll(chosen, c => level.Light[c.At]),
                Array.ConvertAll(chosen, c => 1 / MathF.Sqrt(1 + 0.0225f * c.Much)), Array.ConvertAll(chosen, c => Say(c.X, c.Y) * (c.Much / (1 + 0.0225f * c.Much) + 0.01f))));
        }
        return made;
    }

    /// <summary>How much a place of the face says about how the head is held: eyes blink, and mouth and chin speak.</summary>
    private static float Say(float x, float y) => y > 0.78f ? 0.35f : Math.Abs(Math.Abs(x) - 0.5f) < 0.28f && Math.Abs(y) < 0.16f ? 0.25f : 1;

    /// <summary>Finds the head in another picture, from about how it is held there.</summary>
    /// <param name="from">The largest level that is looked at at first.</param>
    public Found Find(HeadPicture picture, HeadPose guess, int? from = null)
    {
        int start = Math.Min(Math.Min(_levels.Count, picture.Levels.Count) - 1, from ?? int.MaxValue);
        var found = new Found(guess, 0, 0, 0);
        double gain = 1;
        for (int l = start; l >= 0; l--) found = AtLevel(picture, l, found.Pose, l == start, l == 0, ref gain);
        return found;
    }

    private unsafe Found AtLevel(HeadPicture picture, int l, HeadPose pose, bool first, bool last, ref double gain)
    {
        var (to, p, k) = (picture.Levels[l], _levels[l], 1.0 / (1 << (l + _fine)));
        const int all = 7, fields = 512;
        int n = p.Count;
        var off = new float[n];
        double* m = stackalloc double[all * all], b = stackalloc double[all], j = stackalloc double[all], step = stackalloc double[all];
        double* r = stackalloc double[9], rt = stackalloc double[9], ru = stackalloc double[9], rn = stackalloc double[9];
        float* spread = stackalloc float[fields];
        double damp = 1e-3, scale = 0, cost = double.MaxValue, far = HeadShape.Far(pose.Size, _width);
        var (was, wasGain) = (pose, gain);
        int rounds = last ? 12 : 9, refused = 0, inside = 0;
        for (int round = 0; ; round++)
        {
            pose.Turned(r);
            inside = 0;
            for (int i = 0; i < n; i++)
            {
                off[i] = float.NaN;
                double x = p.X[i], y = p.Y[i], z = p.Z[i];
                // Places at the side of the head that turn away from the camera are not seen.
                double nx = x / (HeadShape.A * HeadShape.A), ny = (y - HeadShape.Down) / (HeadShape.B * HeadShape.B), nz = z / (HeadShape.C * HeadShape.C);
                if (r[6] * nx + r[7] * ny + r[8] * nz < 0.22 * Math.Sqrt(nx * nx + ny * ny + nz * nz)) continue;
                double near = pose.Size / (1 - (r[6] * x + r[7] * y + r[8] * z) / far);
                double u = (pose.X + near * (r[0] * x + r[1] * y + r[2] * z) - picture.X) * k, v = (pose.Y + near * (r[3] * x + r[4] * y + r[5] * z) - picture.Y) * k;
                if (!(u >= 0.5 && v >= 0.5 && u <= to.W - 0.5 && v <= to.H - 0.5)) continue;
                off[i] = (float)(GreyPicture.Sample(to.Light, to.W, to.H, u, v) - gain * p.Light[i]) * p.Trust[i];
                inside++;
            }
            bool enough = inside >= Math.Max(24, n / 5);
            if (round == 0 && !enough) return new Found(pose, 0, 0, inside / (double)n);
            if (round > 0 && (!enough || Cost(off, p.Says, scale) > cost * 1.0003))
            {
                (pose, gain) = (was, wasGain);
                if (++refused > 4) { rounds = round; cost = double.MaxValue; continue; }
                damp *= 12;
                PlaneMatch.Solve(m, b, all, damp, step);
                if (!Step(step, 0, ref pose, ref gain)) { rounds = round; cost = double.MaxValue; }
                continue;
            }
            double fresh = Math.Max(0.5, Usual(off, p.Says, spread) * 1.4826) * (first && round < 2 ? 4 : 2.4);
            scale = round == 0 ? fresh : Math.Min(scale, fresh);
            (cost, was, wasGain, refused) = (Cost(off, p.Says, scale), pose, gain, 0);
            damp = Math.Max(1e-5, damp / 4);
            if (round >= rounds) break;

            for (int i = 0; i < all * all; i++) m[i] = 0;
            for (int i = 0; i < all; i++) b[i] = 0;
            pose.Changes(rt, ru, rn);
            double fine = 1 / (scale * scale);
            for (int i = 0; i < n; i++)
            {
                float e = off[i];
                if (float.IsNaN(e)) continue;
                double weight = 1 / (1 + e * (double)e * fine);
                weight *= weight * Say(p.X[i], p.Y[i]);
                if (weight < 1e-3) continue;
                double x = p.X[i], y = p.Y[i], z = p.Z[i], q = 1 / (1 - (r[6] * x + r[7] * y + r[8] * z) / far), sx = r[0] * x + r[1] * y + r[2] * z, sy = r[3] * x + r[4] * y + r[5] * z;
                double u = (pose.X + pose.Size * q * sx - picture.X) * k, v = (pose.Y + pose.Size * q * sy - picture.Y) * k, trust = p.Trust[i] * k * pose.Size;
                double gx = GreyPicture.Sample(to.Across, to.W, to.H, u, v) * trust, gy = GreyPicture.Sample(to.Down, to.W, to.H, u, v) * trust;
                j[0] = gx; j[1] = gy; j[2] = q * (gx * sx + gy * sy);
                j[3] = Turning(rt); j[4] = Turning(ru); j[5] = Turning(rn);
                j[6] = -p.Light[i] * p.Trust[i];
                for (int row = 0; row < all; row++)
                {
                    double wr = weight * j[row];
                    b[row] -= wr * e;
                    for (int c = row; c < all; c++) m[row * all + c] += wr * j[c];
                }

                double Turning(double* d)
                {
                    double dq = q * q * (d[6] * x + d[7] * y + d[8] * z) / far;
                    return gx * (q * (d[0] * x + d[1] * y + d[2] * z) + dq * sx) + gy * (q * (d[3] * x + d[4] * y + d[5] * z) + dq * sy);
                }
            }
            for (int row = 0; row < all; row++) for (int c = 0; c < row; c++) m[row * all + c] = m[c * all + row];
            PlaneMatch.Solve(m, b, all, damp, step);
            if (!Step(step, last ? 0.0003 : 0.002, ref pose, ref gain)) break;
        }

        double count = 0, a2 = 0, b2 = 0, ab = 0, kept = 0, weights = 0, near2 = Math.Max(4, scale * 1.2);
        for (int i = 0; i < n; i++)
        {
            float e = off[i];
            if (float.IsNaN(e)) continue;
            double w = Say(p.X[i], p.Y[i]);
            weights += w;
            if (Math.Abs(e) < near2) kept += w;
            double t = p.Light[i], v = gain * t + Math.Clamp(e, -3 * near2, 3 * near2) / p.Trust[i];
            count++; a2 += w * t * t; b2 += w * v * v; ab += w * t * v;
        }
        return new Found(pose, a2 > 1e-6 && b2 > 1e-6 ? ab / Math.Sqrt(a2 * b2) : 0, kept / Math.Max(1e-9, weights), inside / (double)n);

        static double Cost(float[] off, float[] says, double scale)
        {
            double sum = 0, all = 0, fine = 1 / (scale * scale);
            for (int i = 0; i < off.Length; i++)
            {
                if (float.IsNaN(off[i])) continue;
                double e = off[i] * (double)off[i] * fine;
                sum += says[i] * e / (1 + e);
                all += says[i];
            }
            return sum / Math.Max(1e-9, all);
        }

        static double Usual(float[] off, float[] says, float* spread)
        {
            for (int i = 0; i < fields; i++) spread[i] = 0;
            double all = 0, sum = 0;
            for (int i = 0; i < off.Length; i++) if (!float.IsNaN(off[i])) { spread[(int)Math.Min(fields - 1, Math.Abs(off[i]) * 16)] += says[i]; all += says[i]; }
            int at = 0;
            while (at < fields - 1 && (sum += spread[at]) < all / 2) at++;
            return (at + 0.5) / 16;
        }
    }

    /// <summary>Makes a step; false when it was smaller than what matters, or makes no sense.</summary>
    private static unsafe bool Step(double* s, double matters, ref HeadPose pose, ref double gain)
    {
        double most = 0;
        for (int i = 0; i < 7; i++) if (!double.IsFinite(s[i])) return false;
        for (int i = 0; i < 6; i++) most = Math.Max(most, Math.Abs(s[i]));
        double hold = most > 0.35 ? 0.35 / most : 1;
        var next = new HeadPose(pose.X + s[0] * hold * pose.Size, pose.Y + s[1] * hold * pose.Size, pose.Size * Math.Exp(s[2] * hold), pose.Tilt + s[3] * hold,
            Math.Clamp(pose.Turn + s[4] * hold, -1.2, 1.2), Math.Clamp(pose.Nod + s[5] * hold, -1, 1));
        if (!next.Real) return false;
        (pose, gain) = (next, Math.Clamp(gain + s[6] * hold, 0.3, 3));
        return most > matters;
    }
}
