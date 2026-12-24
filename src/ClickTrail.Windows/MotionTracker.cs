using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>
/// Where something goes in a clip: the part marked in one picture is found again in each picture after it (and before
/// it), by its shape and its colours, near where it was heading. What lies behind it counts less and less as it moves.
/// </summary>
internal static class MotionTracker
{
    /// <summary>Pictures are looked at about this wide: enough to be within a pixel or two of the full one.</summary>
    private const int Across = 480;
    /// <summary>The most of a clip that is followed, in pictures.</summary>
    private const int Most = 5400;
    /// <summary>Under this likeness (1 is the same) it is lost: hidden, or out of the picture.</summary>
    private const double Lost = 0.6;

    /// <summary>The way of one thing: its middle in shares of the clip's picture, for each picture from <see cref="First"/> on.</summary>
    public sealed class Way
    {
        public required int First { get; init; }
        public required float[] X { get; init; }
        public required float[] Y { get; init; }
        /// <summary>Whether it was seen in each picture (where it was not, it stands where it was last).</summary>
        public required bool[] Seen { get; init; }

        public (double X, double Y) At(int number, double between)
        {
            int i = Math.Clamp(number - First, 0, X.Length - 1), j = Math.Min(X.Length - 1, i + 1);
            return (X[i] + (X[j] - X[i]) * between, Y[i] + (Y[j] - Y[i]) * between);
        }
    }

    /// <summary>A picture as it is looked at: its light, and how blue and how red it is (0 for grey).</summary>
    private sealed class Planes
    {
        public readonly byte[] Light;
        public readonly sbyte[] Blue, Red;

        public Planes(byte[] bgr, int w, int h)
        {
            var (light, blue, red) = (new byte[w * h], new sbyte[w * h], new sbyte[w * h]);
            Parallel.For(0, h, y =>
            {
                for (int x = 0, i = y * w * 4, o = y * w; x < w; x++, i += 4, o++)
                {
                    int b = bgr[i], g = bgr[i + 1], r = bgr[i + 2];
                    light[o] = (byte)((r * 77 + g * 150 + b * 29) >> 8);
                    blue[o] = (sbyte)Math.Clamp((b * 128 - r * 43 - g * 85) >> 8, -127, 127);
                    red[o] = (sbyte)Math.Clamp((r * 128 - g * 107 - b * 21) >> 8, -127, 127);
                }
            });
            (Light, Blue, Red) = (light, blue, red);
        }
    }

    /// <summary>Follows <paramref name="t"/> through a clip from one second of it to another; null when there is nothing there to follow.</summary>
    public static Way? Follow(string path, ElementTrack t, double from, double to)
    {
        using var reader = new ClipReader(path, Across);
        int w = reader.Width, h = reader.Height;
        double marked = Math.Max(0, t.At ?? from);
        from = Math.Min(from, marked);
        to = Math.Max(to, marked);
        reader.Seek(from);
        int first = (int)Math.Round(from * reader.Rate), start = (int)Math.Round(marked * reader.Rate), last = Math.Min(first + Most, (int)Math.Round(to * reader.Rate) + 1);
        // The pictures before the marked one are kept to be looked at backward; those after it one at a time.
        var before = new List<(int Number, Planes Picture)>();
        var found = new Dictionary<int, (double X, double Y, bool Seen)>();
        Look? forward = null;
        while (reader.Next() is { } next)
        {
            int number = (int)Math.Round(next.At * reader.Rate);
            if (number > last && forward is not null) break;
            var picture = new Planes(next.Pixels, w, h);
            if (number <= start || before.Count == 0)
            {
                before.Add((number, picture));
                if (before.Count > 600) before.RemoveAt(0);
                continue;
            }
            if (forward is null && (forward = Begin()) is null) return null;
            found[number] = forward.Next(picture, number - forward.Number, number);
        }
        if (forward is null && (before.Count == 0 || Begin() is null)) return null;

        Look? Begin()
        {
            var (number, picture) = before[^1];
            Look? New() => Look.Make(picture, w, h, t.X * w, t.Y * h, t.Size * w, number);
            if (New() is not { } look) return null;
            found[number] = (t.X * w, t.Y * h, true);
            var back = New()!;
            for (int k = before.Count - 2; k >= 0; k--) found[before[k].Number] = back.Next(before[k].Picture, 1, before[k].Number);
            return look;
        }

        int least = found.Keys.Min(), count = found.Keys.Max() - least + 1;
        var (x, y, seen) = (new float[count], new float[count], new bool[count]);
        var place = found[least];
        for (int k = 0; k < count; k++)
        {
            if (found.TryGetValue(least + k, out var p)) place = p;
            (x[k], y[k], seen[k]) = ((float)(place.X / w), (float)(place.Y / h), place.Seen);
        }
        return new Way { First = least, X = Steadied(x), Y = Steadied(y), Seen = seen };
    }

    /// <summary>The small jitter of finding it to the nearest pixel is taken out; its real way stays.</summary>
    private static float[] Steadied(float[] v)
    {
        var made = (float[])v.Clone();
        for (int k = 1; k < v.Length - 1; k++) made[k] = (v[k - 1] + 2 * v[k] + v[k + 1]) / 4;
        return made;
    }

    /// <summary>What is looked for, and where it is now.</summary>
    private sealed class Look
    {
        /// <summary>Colour counts for this much more than light: a red ball is a red ball in the shade too.</summary>
        private const float Colour = 1.6f;

        private readonly int _w, _h, _size;
        /// <summary>What it looks like, three values for each pixel: at first, and now.</summary>
        private readonly float[] _first, _now;
        /// <summary>How much each of its pixels counts: the middle most, and those that keep changing (what is behind it) hardly.</summary>
        private readonly float[] _middle, _change, _weight;
        private double _x, _y, _vx, _vy;
        /// <summary>How far the marked place was from the middle of the pixel it was cut out around.</summary>
        private double _besideX, _besideY;
        private int _missing;

        public int Number { get; private set; }

        private Look(int w, int h, int size, float[] look, double x, double y, int number)
        {
            (_w, _h, _size, _first, _now, _x, _y, Number) = (w, h, size, look, (float[])look.Clone(), x, y, number);
            (_middle, _change, _weight) = (new float[size * size], new float[size * size], new float[size * size]);
            for (int j = 0; j < size; j++)
                for (int i = 0; i < size; i++)
                {
                    double r = Math.Sqrt(Math.Pow((i + 0.5) / size - 0.5, 2) + Math.Pow((j + 0.5) / size - 0.5, 2)) * 2;
                    _middle[j * size + i] = (float)Math.Max(0.02, 0.5 + 0.5 * Math.Cos(Math.PI * Math.Min(1, r)));
                }
            // What has a colour of the rim is what lies behind it: it hardly counts, unless nearly everything has.
            var behind = Enumerable.Range(0, size * size).Select(AsRound).ToArray();
            if (_middle.Where((_, k) => !behind[k]).Sum() > 0.04 * _middle.Sum())
                for (int k = 0; k < behind.Length; k++) if (behind[k]) _middle[k] *= 0.05f;
            _middle.CopyTo(_weight, 0);
        }

        /// <summary>Whether a pixel has a colour that is also at the rim of what was marked: what is behind it, more likely than the thing itself.</summary>
        private bool AsRound(int k)
        {
            int step = Math.Max(1, _size / 12);
            for (int m = 0; m < _size; m += step)
                foreach (int rim in new[] { m, (_size - 1) * _size + m, m * _size, m * _size + _size - 1 })
                    if (Math.Abs(_first[3 * k] - _first[3 * rim]) + Math.Abs(_first[3 * k + 1] - _first[3 * rim + 1]) + Math.Abs(_first[3 * k + 2] - _first[3 * rim + 2]) < 18) return true;
            return false;
        }

        public static Look? Make(Planes p, int w, int h, double x, double y, double size, int number)
        {
            int s = Math.Clamp((int)Math.Round(size) | 1, 9, Math.Min(w, h) - 4);
            var look = Cut(p, w, h, s, (int)Math.Round(x), (int)Math.Round(y));
            // A plain area looks the same everywhere near it: there is nothing to follow.
            double spread = 0;
            for (int plane = 0; plane < 3; plane++)
            {
                double mean = 0, square = 0;
                for (int k = plane; k < look.Length; k += 3) { mean += look[k]; square += look[k] * look[k]; }
                mean /= s * s;
                spread += square / (s * s) - mean * mean;
            }
            return Math.Sqrt(spread) < 3.5 ? null : new Look(w, h, s, look, Math.Round(x), Math.Round(y), number) { _besideX = x - Math.Round(x), _besideY = y - Math.Round(y) };
        }

        private static float[] Cut(Planes p, int w, int h, int s, int x, int y)
        {
            var look = new float[s * s * 3];
            for (int j = 0, k = 0; j < s; j++)
                for (int i = 0; i < s; i++)
                {
                    int o = Math.Clamp(y - s / 2 + j, 0, h - 1) * w + Math.Clamp(x - s / 2 + i, 0, w - 1);
                    look[k++] = p.Light[o]; look[k++] = p.Blue[o] * Colour; look[k++] = p.Red[o] * Colour;
                }
            return look;
        }

        public (double X, double Y, bool Seen) Next(Planes p, int steps, int number)
        {
            Number = number;
            double px = _x + _vx * Math.Min(steps, 3), py = _y + _vy * Math.Min(steps, 3);
            int reach = Math.Max(12, _size / 2) + (int)Math.Min(60, Math.Sqrt(_vx * _vx + _vy * _vy) * 0.6) + Math.Min(40, _missing * 4);
            var (bx, by, score) = Search(p, px, py, reach, 2);
            // Not there: it turned, sped up or came back from behind something. A wider look, then the whole picture now and then.
            if (score < 0.72 && Search(p, px, py, reach * 3, 3) is var wide && wide.Score > score + 0.03) (bx, by, score) = wide;
            if (score < Lost && _missing > 0 && _missing % 5 == 0 && Search(p, _w / 2.0, _h / 2.0, Math.Max(_w, _h), 4) is var whole && whole.Score > 0.8) (bx, by, score) = whole;
            if (score < Lost)
            {
                _missing++;
                (_vx, _vy) = (_vx * 0.6, _vy * 0.6);
                return (_x + _besideX, _y + _besideY, false);
            }
            (_vx, _vy) = _missing > 0 ? (0, 0) : (_vx * 0.4 + (bx - _x) / Math.Max(1, steps) * 0.6, _vy * 0.4 + (by - _y) / Math.Max(1, steps) * 0.6);
            _missing = 0;
            // Placed by how it looked when it was marked, as long as it still looks like that: its middle never creeps away.
            if (Search(p, bx, by, Math.Max(3, _size / 8), 1, first: true) is var exact && exact.Score > Math.Max(0.7, score - 0.12)) (bx, by) = (exact.X, exact.Y);
            (_x, _y) = (bx, by);
            // What stays the same while it moves is the thing itself; what changes is what lies behind it.
            var seen = Cut(p, _w, _h, _size, (int)Math.Round(bx), (int)Math.Round(by));
            for (int k = 0; k < _weight.Length; k++)
            {
                float off = Math.Abs(seen[3 * k] - _now[3 * k]) + Math.Abs(seen[3 * k + 1] - _now[3 * k + 1]) + Math.Abs(seen[3 * k + 2] - _now[3 * k + 2]);
                _change[k] = _change[k] * 0.9f + Math.Min(120, off) * 0.1f;
                _weight[k] = _middle[k] / (1 + _change[k] * _change[k] / 60);
                // It may slowly turn or grow: what is looked for follows, but never far from how it was marked.
                float learn = score > 0.8 ? 0.05f : 0;
                for (int c = 3 * k; c < 3 * k + 3; c++) _now[c] = _now[c] * (1 - learn * 1.3f) + seen[c] * learn + _first[c] * learn * 0.3f;
            }
            return (_x + _besideX, _y + _besideY, true);
        }

        /// <summary>The place near (x, y) that looks most like it: first every few pixels, then each, then between them.</summary>
        private (double X, double Y, double Score) Search(Planes p, double x, double y, int reach, int step, bool first = false)
        {
            int half = _size / 2, cx = (int)Math.Round(x), cy = (int)Math.Round(y);
            int x0 = Math.Max(half, cx - reach), x1 = Math.Min(_w - 1 - half, cx + reach), y0 = Math.Max(half, cy - reach), y1 = Math.Min(_h - 1 - half, cy + reach);
            if (x1 < x0 || y1 < y0) return (x, y, -1);
            var coarse = new Shape(this, Math.Max(1, _size / 14), first);
            var rows = new (int X, int Y, double Score)[(y1 - y0) / step + 1];
            Parallel.For(0, rows.Length, r =>
            {
                var top = (X: x0, Y: y0 + r * step, Score: -2.0);
                for (int i = x0; i <= x1; i += step)
                {
                    double s = coarse.Like(p, _w, i, top.Y);
                    if (s > top.Score) top = (i, top.Y, s);
                }
                rows[r] = top;
            });
            var best = rows.MaxBy(r => r.Score);
            var fine = new Shape(this, 1, first);
            var near = (best.X, best.Y, Score: -2.0);
            for (int j = Math.Max(half, best.Y - step); j <= Math.Min(_h - 1 - half, best.Y + step); j++)
                for (int i = Math.Max(half, best.X - step); i <= Math.Min(_w - 1 - half, best.X + step); i++)
                {
                    double s = fine.Like(p, _w, i, j);
                    if (s > near.Score) near = (i, j, s);
                }
            // Between the pixels: the top of the curve through the likeness either side.
            double Between(double a, double b, double c) => Math.Abs(a - 2 * b + c) < 1e-9 ? 0 : Math.Clamp(0.5 * (a - c) / (a - 2 * b + c), -0.5, 0.5);
            double dx = near.X > half && near.X < _w - 1 - half ? Between(fine.Like(p, _w, near.X - 1, near.Y), near.Score, fine.Like(p, _w, near.X + 1, near.Y)) : 0;
            double dy = near.Y > half && near.Y < _h - 1 - half ? Between(fine.Like(p, _w, near.X, near.Y - 1), near.Score, fine.Like(p, _w, near.X, near.Y + 1)) : 0;
            return (near.X + dx, near.Y + dy, near.Score);
        }

        /// <summary>What is looked for, at every few pixels, ready to be compared.</summary>
        private sealed class Shape
        {
            private readonly int _n, _skip, _half;
            private readonly float[] _v, _w;
            private readonly double _norm, _total;

            public Shape(Look look, int skip, bool first)
            {
                var from1 = first ? look._first : look._now;
                (_skip, _half, _n) = (skip, look._size / 2, (look._size + skip - 1) / skip);
                (_v, _w) = (new float[_n * _n * 3], new float[_n * _n]);
                double mean = 0;
                for (int j = 0, k = 0; j < _n; j++)
                    for (int i = 0; i < _n; i++, k++)
                    {
                        int from = j * skip * look._size + i * skip;
                        _w[k] = look._weight[from];
                        for (int c = 0; c < 3; c++) _v[3 * k + c] = from1[3 * from + c];
                        _total += _w[k];
                        mean += _w[k] * _v[3 * k];
                    }
                mean /= Math.Max(1e-9, _total);
                double sum = 0;
                for (int k = 0; k < _w.Length; k++)
                {
                    _v[3 * k] -= (float)mean;
                    sum += _w[k] * (_v[3 * k] * _v[3 * k] + _v[3 * k + 1] * _v[3 * k + 1] + _v[3 * k + 2] * _v[3 * k + 2]);
                }
                _norm = Math.Sqrt(sum);
            }

            /// <summary>How alike the picture is there, from -1 to 1: its shape whatever the light, and its colours as they are.</summary>
            public double Like(Planes p, int width, int cx, int cy)
            {
                double dot = 0, sum = 0, square = 0;
                for (int j = 0, k = 0; j < _n; j++)
                {
                    int o = (cy - _half + j * _skip) * width + cx - _half;
                    for (int i = 0; i < _n; i++, k++, o += _skip)
                    {
                        float w = _w[k], l = p.Light[o], b = p.Blue[o] * Colour, r = p.Red[o] * Colour;
                        dot += w * (_v[3 * k] * l + _v[3 * k + 1] * b + _v[3 * k + 2] * r);
                        sum += w * l;
                        square += w * (l * l + b * b + r * r);
                    }
                }
                double spread = square - sum * sum / Math.Max(1e-9, _total);
                return spread < 1e-3 ? -1 : dot / (_norm * Math.Sqrt(spread) + 1e-9);
            }
        }
    }
}
