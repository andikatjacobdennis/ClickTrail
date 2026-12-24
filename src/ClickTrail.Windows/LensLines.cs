namespace ClickTrail.Windows;

/// <summary>
/// Works out how much a lens bends lines, from places along lines that are straight in truth. The places need not be
/// exact: the edge that runs near them is found in the picture.
/// </summary>
internal static class LensLines
{
    /// <param name="Bend">What to take out.</param>
    /// <param name="Bow">How far the lines are from straight as filmed, in shares of the picture's width; and once put right.</param>
    public readonly record struct Found(double Bend, double Bow, double Left);

    /// <param name="lines">Places from the picture's middle, in widths of the picture.</param>
    /// <param name="picture">The picture the lines are seen in; null when only the places themselves count.</param>
    public static Found Of(IReadOnlyList<IReadOnlyList<(double X, double Y)>> lines, double height, GreyPicture? picture)
    {
        var traced = lines.Select(l => picture is null ? l : Traced(l, picture) ?? l).ToList();
        double Cost(double bend) => traced.Sum(l => Off(l, new Lens(bend), height, robust: true));
        double best = 0, least = double.MaxValue;
        for (int k = -25; k <= 60; k++) if (Cost(k / 100.0) is var c && c < least) (best, least) = (k / 100.0, c);
        double lo = Math.Max(-0.25, best - 0.01), hi = Math.Min(0.6, best + 0.01);
        for (int k = 0; k < 30; k++)
        {
            double a = lo + (hi - lo) * 0.382, b = lo + (hi - lo) * 0.618;
            if (Cost(a) < Cost(b)) hi = b; else lo = a;
        }
        best = Math.Round((lo + hi) / 2, 4);
        double Bow(double bend) => traced.Max(l => Math.Sqrt(Off(l, new Lens(bend), height, robust: false)) * Length(l));
        return new Found(best, Bow(0), Bow(best));
    }

    private static double Length(IReadOnlyList<(double X, double Y)> l) => Math.Sqrt(Math.Pow(l[^1].X - l[0].X, 2) + Math.Pow(l[^1].Y - l[0].Y, 2));

    /// <summary>How far places are from lying on one straight line, squared, in shares of the line's length.</summary>
    private static double Off(IReadOnlyList<(double X, double Y)> line, Lens lens, double height, bool robust)
    {
        var p = line.Select(q => lens.Straightened(q.X, q.Y, height)).ToArray();
        var weight = Enumerable.Repeat(1.0, p.Length).ToArray();
        double found = 0, length = Math.Max(1e-6, Length(p));
        for (int round = 0; round < (robust ? 4 : 1); round++)
        {
            double n = weight.Sum(), mx = 0, my = 0;
            for (int i = 0; i < p.Length; i++) { mx += weight[i] * p[i].X; my += weight[i] * p[i].Y; }
            (mx, my) = (mx / n, my / n);
            double xx = 0, xy = 0, yy = 0;
            for (int i = 0; i < p.Length; i++) { double dx = p[i].X - mx, dy = p[i].Y - my; xx += weight[i] * dx * dx; xy += weight[i] * dx * dy; yy += weight[i] * dy * dy; }
            double turn = 0.5 * Math.Atan2(2 * xy, xx - yy), c = Math.Cos(turn), s = Math.Sin(turn);
            var off = p.Select(q => Math.Abs((q.Y - my) * c - (q.X - mx) * s)).ToArray();
            found = 0;
            if (!robust) { foreach (double o in off) found += o * o; found /= p.Length; break; }
            // A place where something else stands in front of the line has little say.
            const double far = 0.0025;
            for (int i = 0; i < off.Length; i++) { double r = off[i] / far; found += r * r / (1 + r * r) * far * far; weight[i] = 1 / ((1 + r * r) * (1 + r * r)); }
            found /= p.Length;
        }
        return found / (length * length);
    }

    /// <summary>The edge that runs near the places: found at many places along a bow through them. Null when there is none to see.</summary>
    private static List<(double X, double Y)>? Traced(IReadOnlyList<(double X, double Y)> line, GreyPicture picture)
    {
        var level = picture.Levels[0];
        int w = level.W, h = level.H;
        var (a, b) = (line[0], line[^1]);
        double length = Length(line), tx = (b.X - a.X) / length, ty = (b.Y - a.Y) / length;
        // The bow: how far each place is beside the straight way from the first to the last.
        double top = 0, all = 0;
        foreach (var p in line)
        {
            double t = ((p.X - a.X) * tx + (p.Y - a.Y) * ty) / length, beside = (p.Y - a.Y) * tx - (p.X - a.X) * ty, k = t * (1 - t);
            top += k * beside; all += k * k;
        }
        double bow = all > 1e-9 ? top / all : 0;
        const int parts = 64;
        // How steep the light is across the line, at each place along it and each distance beside it.
        int reach = Math.Max(4, (int)Math.Round(0.014 * w)), wide = 2 * reach + 1;
        var steep = new double[parts + 1, wide];
        var places = new (double X, double Y, double Gx, double Gy)[parts + 1];
        for (int i = 0; i <= parts; i++)
        {
            double t = i / (double)parts, beside = bow * t * (1 - t), slope = bow * (1 - 2 * t) / length;
            double cx = a.X + (b.X - a.X) * t - ty * beside, cy = a.Y + (b.Y - a.Y) * t + tx * beside;
            double gx = tx - ty * slope, gy = ty + tx * slope, g = Math.Sqrt(gx * gx + gy * gy);
            (gx, gy) = (gx / g, gy / g);
            double px = cx * w + w / 2.0, py = cy * w + h / 2.0;
            places[i] = (px, py, gx, gy);
            for (int s = 0; s < wide; s++)
            {
                double o = s - reach, v = 0;
                for (int k = -3; k <= 3; k++) v += Light(px - gy * (o + 1) + gx * k * 1.5, py + gx * (o + 1) + gy * k * 1.5) - Light(px - gy * (o - 1) + gx * k * 1.5, py + gx * (o - 1) + gy * k * 1.5);
                steep[i, s] = Math.Abs(v / 7);
            }
        }
        // The one way along the line that is steepest all in all and does not jump to an edge beside it.
        var best = new double[wide];
        var from = new sbyte[parts + 1, wide];
        double Worth(int i, int s) => Math.Min(40, steep[i, s]) * (1 - 0.3 * Math.Abs(s - reach) / reach);
        for (int s = 0; s < wide; s++) best[s] = Worth(0, s);
        for (int i = 1; i <= parts; i++)
        {
            var next = new double[wide];
            for (int s = 0; s < wide; s++)
            {
                double most = double.MinValue;
                for (int d = -2; d <= 2; d++)
                    if (s + d >= 0 && s + d < wide && best[s + d] - 5 * d * d is var v && v > most) (most, from[i, s]) = (v, (sbyte)d);
                next[s] = most + Worth(i, s);
            }
            best = next;
        }
        int at = Array.IndexOf(best, best.Max());
        var found = new List<(double X, double Y)>();
        for (int i = parts; i >= 0; at += from[i, at], i--)
        {
            if (steep[i, at] < 3) continue;
            double between = at > 0 && at < wide - 1 && 2 * steep[i, at] - steep[i, at - 1] - steep[i, at + 1] is > 1e-6 and var bend ? Math.Clamp((steep[i, at + 1] - steep[i, at - 1]) / (2 * bend), -0.5, 0.5) : 0;
            double off = at + between - reach;
            var (px, py, gx, gy) = places[i];
            found.Add(((px - gy * off - w / 2.0) / w, (py + gx * off - h / 2.0) / w));
        }
        found.Reverse();
        return found.Count > parts / 2 ? found : null;

        double Light(double x, double y) => GreyPicture.Sample(level.Light, w, h, x, y);
    }
}
