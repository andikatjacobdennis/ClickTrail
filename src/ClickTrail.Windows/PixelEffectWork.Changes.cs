namespace ClickTrail.Windows;

/// <summary>Changes of scene that bend the picture: a ripple that carries the new scene out from a place, and a page that turns.</summary>
internal static partial class PixelEffectWork
{
    private static double Smooth(double x) { x = Math.Clamp(x, 0, 1); return x * x * (3 - 2 * x); }

    /// <summary>
    /// A ring of waves runs out from a place: outside it is the scene before, inside it the new one, and both are seen bent
    /// through the waves. It starts and ends with each scene exactly as it is.
    /// </summary>
    /// <param name="cx">The place it starts from, in pixels.</param>
    /// <param name="cy">The place it starts from, in pixels.</param>
    public static byte[] Rippled(byte[] a, byte[] b, int w, int h, double cx, double cy, double t)
    {
        const double Behind = 2.4;
        double diagonal = Math.Sqrt((double)w * w + (double)h * h), band = diagonal * 0.1;
        double dx = Math.Max(cx, w - cx), dy = Math.Max(cy, h - cy), far = Math.Sqrt(dx * dx + dy * dy);
        double front = -band + (far + band * (1 + Behind)) * (0.45 * t + 0.55 * Smooth(t)), high = Math.Min(w, h) * 0.02;
        var made = GC.AllocateUninitializedArray<byte>(a.Length);
        Parallel.For(0, h, y =>
        {
            var one = new byte[4];
            var two = new byte[4];
            for (int x = 0, i = y * w * 4; x < w; x++, i += 4)
            {
                double px = x + 0.5 - cx, py = y + 0.5 - cy, r = Math.Sqrt(px * px + py * py), d = (r - front) / band;
                if (d >= 1) { a.AsSpan(i, 4).CopyTo(made.AsSpan(i)); continue; }
                if (d <= -Behind) { b.AsSpan(i, 4).CopyTo(made.AsSpan(i)); continue; }
                double q = d > 0 ? d : d / Behind, soft = (1 - q * q) * (1 - q * q), wave = Math.Sin(d * Math.PI * 2.6) * soft;
                double k = r < 1 ? 0 : wave * high / r, sx = x + px * k, sy = y + py * k;
                int share = (int)(Smooth(0.5 - d / 0.9) * 256 + 0.5);
                // Light catches one side of each wave.
                int light = (int)Math.Round(26 * soft * Math.Max(0, Math.Sin(d * Math.PI * 2.6 + 1.1)));
                Take(a, w, h, sx, sy, one, 0);
                Take(b, w, h, sx, sy, two, 0);
                for (int c = 0; c < 4; c++)
                {
                    int v = one[c] + (((two[c] - one[c]) * share + 128) >> 8);
                    made[i + c] = (byte)(c < 3 ? Math.Min(255, v + light) : v);
                }
            }
        });
        return made;
    }

    /// <summary>
    /// The scene before is a page that turns over: it lifts at one side, rolls over a round fold and goes, with its back to
    /// be seen and its shadow on the new scene under it. Every place on it stays where a sheet of paper would have it.
    /// </summary>
    /// <param name="wayX">The way the fold moves, with <paramref name="wayY"/> a direction of length 1.</param>
    /// <param name="wayY">The way the fold moves.</param>
    /// <param name="lean">How far the fold leans as it starts, in degrees, so that a corner lifts first; it stands straight at the end.</param>
    public static byte[] Turned(byte[] a, byte[] b, int w, int h, double wayX, double wayY, double lean, double t)
    {
        double p = 0.2 * t + 0.8 * Smooth(t), turn = lean * (1 - p) * Math.PI / 180;
        (wayX, wayY) = (wayX * Math.Cos(turn) - wayY * Math.Sin(turn), wayX * Math.Sin(turn) + wayY * Math.Cos(turn));
        double x0 = wayX >= 0 ? 0 : w, y0 = wayY >= 0 ? 0 : h, length = Math.Abs(wayX) * w + Math.Abs(wayY) * h;
        // The round of the fold; where it touches the page still lying flat; and shadows that go as the page does.
        double round = Math.Min(length * 0.085, Math.Sqrt((double)w * h) * 0.1), fold = (length + round * 1.7) * p, going = Math.Min(1, (1 - p) * 9);
        // The back of a page: its own colour, lighter, with the picture showing through a little.
        double[] paper = Middle(a);
        for (int c = 0; c < 3; c++) paper[c] += (255 - paper[c]) * 0.2;
        var made = GC.AllocateUninitializedArray<byte>(a.Length);
        Parallel.For(0, h, y =>
        {
            var some = new byte[4];
            Span<double> v = stackalloc double[3];
            for (int x = 0, i = y * w * 4; x < w; x++, i += 4)
            {
                double s = wayX * (x + 0.5 - x0) + wayY * (y + 0.5 - y0), d = fold - s;
                // How far within the page a point of it is (below 0: beside it), when what is seen here was "back" further along.
                double Within(double back) { double u = x + 0.5 + back * wayX, z = y + 0.5 + back * wayY; return Math.Min(Math.Min(u, w - u), Math.Min(z, h - z)); }
                if (d >= round + 1)
                {
                    // The new scene, darker near the page above it.
                    double beside = Math.Max(0, -Within(d - round * Math.PI / 2)), dark = 0.5 * Math.Exp(-(d - round) / (round * 0.75)) * Math.Exp(-beside / (round * 0.6)) * going;
                    int k = (int)Math.Round((1 - dark) * 256);
                    for (int c = 0; c < 3; c++) made[i + c] = (byte)((b[i + c] * k + 128) >> 8);
                    made[i + 3] = b[i + 3];
                    continue;
                }
                if (d <= 0)
                {
                    // Still flat, perhaps with the turned part over it or its shadow on it.
                    double back = d - round * Math.PI + d, inside = Within(back);
                    double cover = Math.Clamp(inside + 0.5, 0, 1), dark = cover >= 1 ? 0 : 0.34 * Math.Exp(Math.Min(0, inside) / (round * 0.42)) * going;
                    for (int c = 0; c < 3; c++) v[c] = a[i + c] * (1 - dark);
                    if (cover > 0) Back(back, 1, cover, v);
                }
                else
                {
                    // On the round of the fold: the new scene, over it the page as it rises, over that its back.
                    double sine = Math.Min(1, d / round), rise = Math.Asin(sine), edge = Math.Clamp(round - d + 1, 0, 1);
                    double beside = Math.Max(0, -Within(d - round * Math.PI / 2)), dark = 0.5 * Math.Exp(-beside / (round * 0.6)) * going;
                    for (int c = 0; c < 3; c++) v[c] = b[i + c] * (1 - dark);
                    double front = d - round * rise, cover = Math.Clamp(Within(front) + 0.5, 0, 1) * edge;
                    if (cover > 0)
                    {
                        Take(a, w, h, x + front * wayX, y + front * wayY, some, 0);
                        double shade = 1 - 0.45 * (1 - Math.Cos(rise));
                        for (int c = 0; c < 3; c++) v[c] += (some[c] * shade - v[c]) * cover;
                    }
                    double over = Math.PI - rise, back = d - round * over;
                    cover = Math.Clamp(Within(back) + 0.5, 0, 1) * edge;
                    if (cover > 0) Back(back, 1 - 0.42 * Math.Pow(1 - Math.Cos(rise), 0.9) + 0.13 * Math.Exp(-Math.Pow((rise - 0.62) / 0.24, 2)), cover, v);
                }
                for (int c = 0; c < 3; c++) made[i + c] = (byte)Math.Clamp(v[c] + 0.5, 0, 255);
                made[i + 3] = 255;

                void Back(double back, double shade, double cover, Span<double> v)
                {
                    Take(a, w, h, x + back * wayX, y + back * wayY, some, 0);
                    for (int c = 0; c < 3; c++) v[c] += ((paper[c] * 0.8 + some[c] * 0.2) * shade - v[c]) * cover;
                }
            }
        });
        return made;
    }

    /// <summary>The middle colour of a picture, from a pixel here and there.</summary>
    private static double[] Middle(byte[] px)
    {
        var sum = new double[3];
        int n = 0;
        for (int i = 0; i + 3 < px.Length; i += 4 * 61, n++) for (int c = 0; c < 3; c++) sum[c] += px[i + c];
        for (int c = 0; c < 3; c++) sum[c] /= Math.Max(1, n);
        return sum;
    }
}
