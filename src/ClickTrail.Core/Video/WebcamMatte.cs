namespace ClickTrail.Core.Video;

/// <summary>
/// Tells a person from the room behind by comparing each picture with one of the empty room. It needs a camera that stands still and a
/// light that stays: what is different from the empty room is taken to be the person (a chair that was moved too). Soft edges, small
/// specks and holes closed, and a change of the light on the whole picture evened out.
/// </summary>
public sealed class WebcamMatte
{
    private readonly byte[] _room;
    private readonly int _w, _h;
    private readonly byte[] _blurred;

    /// <param name="room">The empty room: four bytes a pixel (blue, green, red, unused).</param>
    public WebcamMatte(byte[] room, int width, int height)
    {
        (_room, _w, _h) = (room, width, height);
        _blurred = Blur(room, width, height, Math.Max(2, width / 28));
    }

    /// <summary>The mean of several pictures of the empty room: less noise than one.</summary>
    public static byte[] Mean(IReadOnlyList<byte[]> pictures)
    {
        var sum = new int[pictures[0].Length];
        foreach (var p in pictures) for (int i = 0; i < sum.Length; i++) sum[i] += p[i];
        var mean = new byte[sum.Length];
        for (int i = 0; i < sum.Length; i++) mean[i] = (byte)((sum[i] + pictures.Count / 2) / pictures.Count);
        return mean;
    }

    /// <summary>How surely each pixel is the person, 0 to 1, from a picture and those just before and after it.</summary>
    public float[] Person(byte[] now, IReadOnlyList<(byte[] Pixels, double Weight)> near)
    {
        int n = _w * _h;
        var sure = new float[n];
        double all = 0;
        foreach (var (pixels, weight) in near)
        {
            var (gb, gg, gr) = Light(pixels);
            all += weight;
            Parallel.For(0, _h, y =>
            {
                for (int i = y * _w, end = i + _w; i < end; i++)
                {
                    int p = i * 4;
                    double b = pixels[p] - _room[p] * gb, g = pixels[p + 1] - _room[p + 1] * gg, r = pixels[p + 2] - _room[p + 2] * gr;
                    // A shadow on the wall is darker all over: a difference of brightness alone counts for less than one of colour.
                    double light = (b + g + r) / 3, colour = Math.Sqrt(((b - light) * (b - light) + (g - light) * (g - light) + (r - light) * (r - light)) / 3);
                    double d = Math.Abs(light) * (light < 0 ? 0.62 : 0.8) + colour * 2.1;
                    sure[i] += (float)(weight * Step(d, 13, 34));
                }
            });
        }
        for (int i = 0; i < n; i++) sure[i] = (float)(sure[i] / Math.Max(1e-9, all));
        // A look at a small area round each pixel takes out specks and closes small holes; large holes inside the person are closed as a whole.
        int near2 = Math.Max(1, _w / 130);
        var calm = Mean(sure, near2);
        for (int i = 0; i < n; i++) calm[i] = (float)Step(calm[i], 0.32, 0.68);
        FillHoles(calm);
        KeepLarge(calm);
        // The edge follows the picture's own edges: within a small window the matte is fitted to its brightness.
        return Guided(now, calm, Math.Max(2, _w / 90), 60);
    }

    /// <summary>A picture with its background blurred (the blurred empty room, so that no colour of the person runs into it) or taken out (see-through, colours already multiplied).</summary>
    public byte[] Apply(byte[] now, IReadOnlyList<(byte[] Pixels, double Weight)> near, WebcamBackground background)
    {
        var person = Person(now, near.Count > 0 ? near : new[] { (now, 1.0) });
        var (gb, gg, gr) = Light(now);
        var made = new byte[now.Length];
        Parallel.For(0, _h, y =>
        {
            for (int i = y * _w, end = i + _w; i < end; i++)
            {
                int p = i * 4;
                double a = Math.Clamp(person[i], 0, 1);
                if (background == WebcamBackground.Remove)
                {
                    // At the soft edge the room's colour is taken out of the mixture, so that no light or dark line is left round the person.
                    double keep = Math.Max(a, 0.12);
                    double b = Math.Clamp((now[p] - _room[p] * gb * (1 - a)) / keep, 0, 255), g = Math.Clamp((now[p + 1] - _room[p + 1] * gg * (1 - a)) / keep, 0, 255), r = Math.Clamp((now[p + 2] - _room[p + 2] * gr * (1 - a)) / keep, 0, 255);
                    byte alpha = (byte)Math.Round(a * 255);
                    (made[p], made[p + 1], made[p + 2], made[p + 3]) = ((byte)Math.Min(alpha, Math.Round(b * a)), (byte)Math.Min(alpha, Math.Round(g * a)), (byte)Math.Min(alpha, Math.Round(r * a)), alpha);
                }
                else
                {
                    made[p] = (byte)Math.Clamp(now[p] * a + _blurred[p] * gb * (1 - a), 0, 255);
                    made[p + 1] = (byte)Math.Clamp(now[p + 1] * a + _blurred[p + 1] * gg * (1 - a), 0, 255);
                    made[p + 2] = (byte)Math.Clamp(now[p + 2] * a + _blurred[p + 2] * gr * (1 - a), 0, 255);
                    made[p + 3] = 255;
                }
            }
        });
        return made;
    }

    /// <summary>How much lighter or darker the room is now than in its picture (a cloud, a lamp), for each colour: found where the two still look alike.</summary>
    private (double B, double G, double R) Light(byte[] now)
    {
        Span<double> gain = stackalloc double[3] { 1, 1, 1 };
        for (int round = 0; round < 3; round++)
        {
            double b0 = 0, b1 = 0, g0 = 0, g1 = 0, r0 = 0, r1 = 0;
            double limit = round == 0 ? 60 : 30;
            for (int i = 0; i < now.Length - 3; i += 4 * 5)
            {
                if (_room[i] + _room[i + 1] + _room[i + 2] < 60) continue;
                if (Math.Abs(now[i] - _room[i] * gain[0]) > limit || Math.Abs(now[i + 1] - _room[i + 1] * gain[1]) > limit || Math.Abs(now[i + 2] - _room[i + 2] * gain[2]) > limit) continue;
                (b0, b1, g0, g1, r0, r1) = (b0 + _room[i], b1 + now[i], g0 + _room[i + 1], g1 + now[i + 1], r0 + _room[i + 2], r1 + now[i + 2]);
            }
            if (g0 < 3000) break;
            (gain[0], gain[1], gain[2]) = (Math.Clamp(b1 / Math.Max(1, b0), 0.6, 1.6), Math.Clamp(g1 / g0, 0.6, 1.6), Math.Clamp(r1 / Math.Max(1, r0), 0.6, 1.6));
        }
        return (gain[0], gain[1], gain[2]);
    }

    private static double Step(double v, double from, double to) { double t = Math.Clamp((v - from) / (to - from), 0, 1); return t * t * (3 - 2 * t); }

    /// <summary>The mean over a square round each pixel.</summary>
    private float[] Mean(float[] from, int r)
    {
        var across = new float[from.Length];
        var made = new float[from.Length];
        Parallel.For(0, _h, y =>
        {
            double sum = 0;
            int row = y * _w;
            for (int x = -r; x <= r; x++) sum += from[row + Math.Clamp(x, 0, _w - 1)];
            for (int x = 0; x < _w; x++)
            {
                across[row + x] = (float)(sum / (2 * r + 1));
                sum += from[row + Math.Min(_w - 1, x + r + 1)] - from[row + Math.Max(0, x - r)];
            }
        });
        Parallel.For(0, _w, x =>
        {
            double sum = 0;
            for (int y = -r; y <= r; y++) sum += across[Math.Clamp(y, 0, _h - 1) * _w + x];
            for (int y = 0; y < _h; y++)
            {
                made[y * _w + x] = (float)(sum / (2 * r + 1));
                sum += across[Math.Min(_h - 1, y + r + 1) * _w + x] - across[Math.Max(0, y - r) * _w + x];
            }
        });
        return made;
    }

    /// <summary>Background that is shut in by the person and small (under a hundredth of the picture) is the person too: a shirt the colour of the wall.</summary>
    private void FillHoles(float[] sure) => Areas(sure, v => v < 0.5f, (cells, touches) => { if (!touches && cells.Count < _w * _h / 60) foreach (int i in cells) sure[i] = 1; });

    /// <summary>Only what is large enough to be a person, or part of one, stays.</summary>
    private void KeepLarge(float[] sure) => Areas(sure, v => v >= 0.5f, (cells, _) => { if (cells.Count < _w * _h / 220) foreach (int i in cells) sure[i] = 0; });

    private void Areas(float[] sure, Func<float, bool> of, Action<List<int>, bool> then)
    {
        var seen = new bool[sure.Length];
        var queue = new Queue<int>();
        for (int s = 0; s < sure.Length; s++)
        {
            if (seen[s] || !of(sure[s])) continue;
            var cells = new List<int>();
            bool touches = false;
            seen[s] = true;
            queue.Enqueue(s);
            while (queue.TryDequeue(out int i))
            {
                cells.Add(i);
                int x = i % _w, y = i / _w;
                if (x == 0 || y == 0 || x == _w - 1 || y == _h - 1) touches = true;
                if (x > 0) Look(i - 1);
                if (x < _w - 1) Look(i + 1);
                if (y > 0) Look(i - _w);
                if (y < _h - 1) Look(i + _w);
            }
            then(cells, touches);
            void Look(int j) { if (!seen[j] && of(sure[j])) { seen[j] = true; queue.Enqueue(j); } }
        }
    }

    /// <summary>Fits a matte to a picture's brightness in a small window round each pixel, so that its soft edge lies where the picture's edge is.</summary>
    private float[] Guided(byte[] now, float[] p, int r, double eps)
    {
        int n = p.Length;
        var i = new float[n];
        for (int k = 0; k < n; k++) i[k] = now[k * 4] * 0.114f + now[k * 4 + 1] * 0.587f + now[k * 4 + 2] * 0.299f;
        float[] Times(float[] a, float[] b) { var c = new float[n]; for (int k = 0; k < n; k++) c[k] = a[k] * b[k]; return c; }
        var (mi, mp, mii, mip) = (Mean(i, r), Mean(p, r), Mean(Times(i, i), r), Mean(Times(i, p), r));
        var (a, b) = (new float[n], new float[n]);
        for (int k = 0; k < n; k++)
        {
            double var = mii[k] - mi[k] * mi[k], cov = mip[k] - mi[k] * mp[k], ak = cov / (var + eps);
            (a[k], b[k]) = ((float)ak, (float)(mp[k] - ak * mi[k]));
        }
        var (ma, mb) = (Mean(a, r), Mean(b, r));
        var made = new float[n];
        for (int k = 0; k < n; k++) made[k] = (float)Step(ma[k] * i[k] + mb[k], 0.08, 0.92);
        return made;
    }

    private static byte[] Blur(byte[] from, int w, int h, int r)
    {
        var made = (byte[])from.Clone();
        for (int round = 0; round < 3; round++)
        {
            var across = new byte[made.Length];
            var source = made;
            Parallel.For(0, h, y => { for (int c = 0; c < 3; c++) Row(source, across, y * w * 4 + c, 4, w, r); });
            var down = new byte[made.Length];
            Parallel.For(0, w, x => { for (int c = 0; c < 3; c++) Row(across, down, x * 4 + c, w * 4, h, r); });
            made = down;
        }
        return made;
        static void Row(byte[] a, byte[] b, int start, int step, int n, int r)
        {
            int sum = 0, all = 2 * r + 1;
            for (int k = -r; k <= r; k++) sum += a[start + Math.Clamp(k, 0, n - 1) * step];
            for (int k = 0; k < n; k++)
            {
                b[start + k * step] = (byte)((sum + all / 2) / all);
                sum += a[start + Math.Min(n - 1, k + r + 1) * step] - a[start + Math.Max(0, k - r) * step];
            }
        }
    }
}
