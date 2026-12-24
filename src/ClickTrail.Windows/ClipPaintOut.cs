using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>
/// Takes things out of a clip. For each stretch of it one picture of what lies behind the thing is put together: from the
/// moments at which that is seen, and made up from its surroundings where it never is. That picture is then laid over the
/// thing, moved as the camera moves and in the light of the moment, with a soft edge.
/// </summary>
internal sealed class ClipPaintOut
{
    /// <summary>Where a thing is in one picture: its box, in widths of the picture from its corner.</summary>
    public readonly record struct Place(float X, float Y, float W, float H)
    {
        public Place Grown(float by, float more) => new(X - W * by - more, Y - H * by - more, W * (1 + 2 * by) + 2 * more, H * (1 + 2 * by) + 2 * more);
        public (double X, double Y)[] Corners => new (double, double)[] { (X, Y), (X + W, Y), (X + W, Y + H), (X, Y + H) };
    }

    /// <summary>What lies behind a thing for a stretch of the clip, seen from one of its pictures.</summary>
    internal sealed class Behind
    {
        /// <summary>The pictures it is for.</summary>
        public required int From { get; init; }
        public required int Until { get; init; }
        /// <summary>The picture whose view it has.</summary>
        public required int Seen { get; init; }
        /// <summary>Where its corner is in that view, in pixels.</summary>
        public required int Left { get; init; }
        public required int Top { get; init; }
        public required int W { get; init; }
        public required int H { get; init; }
        /// <summary>Blue, green, red and: 255 seen, 254 made up, 0 nothing.</summary>
        public required byte[] Pixels { get; init; }
        /// <summary>The share of what is wanted that is never seen, and so was made up.</summary>
        public required float MadeUp { get; init; }
        /// <summary>About how many moments each pixel was put together from.</summary>
        public required float Moments { get; init; }
        private GreyPicture? _grey;
        public GreyPicture Grey => _grey ??= GreyPicture.Of(Pixels, W, H);
    }

    internal sealed class Thing
    {
        /// <summary>The pictures in which it is painted out.</summary>
        public required int From { get; init; }
        public required int Until { get; init; }
        /// <summary>Its place in each picture that is known, from <see cref="ClipPaintOut.First"/> on.</summary>
        public required Place[] Places { get; init; }
        public required bool[] Found { get; init; }
        /// <summary>False when there was nothing there to follow: it is taken to stand still in what is filmed.</summary>
        public required bool Followed { get; init; }
        public List<Behind> Behinds { get; } = new();
    }

    public required int First { get; init; }
    public required int Width { get; init; }
    public required int Height { get; init; }
    public List<Thing> Things { get; } = new();

    /// <summary>How far beside a thing its picture is not trusted: rims and shadows.</summary>
    private const float Near = 0.10f, More = 0.008f;
    private Place At(Thing t, int number) => t.Places[Math.Clamp(number - First, 0, t.Places.Length - 1)];
    private static Place Painted(Place p) => p.Grown(0.05f, 0.003f);
    private static Place Shunned(Place p) => p.Grown(Near, More);

    // ------------------------------------------------------------------ working it out

    public static ClipPaintOut? Of(ClipFrames clips, ClipRepairer.Work work, int width, CancellationToken ct = default)
    {
        if (work.Repair.Remove is not { Count: > 0 } things) return null;
        var facts = work.Facts;
        int height = Math.Max(2, (int)Math.Round(width * (double)facts.Height / facts.Width / 2) * 2);
        string asked = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(System.Text.Json.JsonSerializer.Serialize(things, VideoComposition.Json))));
        string key = string.Create(CultureInfo.InvariantCulture, $"behind|11|{work.Stamp}|{asked}|{work.First}|{work.Last}|{width}");
        if (WorkedOut.Find(key) is { } bytes && Read(bytes) is { } known && known.Width == width) return known;

        using var own = new ClipFrames();
        // The size as it is read may differ by a pixel from what was reckoned.
        if (own.Get(work.Shot.Path, work.First, width) is not { } one) return null;
        (width, height) = (one.PixelWidth, one.PixelHeight);
        var moves = work.Moves;
        var made = new ClipPaintOut { First = moves.First, Width = width, Height = height };
        foreach (var t in things.Where(t => t.Box is { Length: 4 })) made.Things.Add(made.Follow(clips, work, t));
        foreach (var t in made.Things) made.LookBehind(own, work, t, ct);
        if (one.PixelWidth == width) WorkedOut.Keep(key, made.Write());
        return made;
    }

    /// <summary>Where a thing is in every picture.</summary>
    private Thing Follow(ClipFrames clips, ClipRepairer.Work work, RemovedThing t)
    {
        var (moves, rate) = (work.Moves, work.Facts.Rate);
        int count = moves.Count, last = First + count - 1;
        float shape = (float)work.Height;
        int Number(double seconds) => Math.Clamp((int)Math.Round(seconds * rate), First, last);
        Place Said(double[] b) => new((float)b[0], (float)b[1] * shape, (float)b[2], (float)b[3] * shape);
        // Along with the camera from one picture to another: its middle moves, its size grows with the view.
        Place Carried(Place p, int from, int to)
        {
            var s = moves.Between(from, to);
            double k = s.Scale;
            var (x, y) = s.At(p.X + p.W / 2 - 0.5, p.Y + p.H / 2 - shape / 2);
            return new((float)(x + 0.5 - p.W * k / 2), (float)(y + shape / 2 - p.H * k / 2), (float)(p.W * k), (float)(p.H * k));
        }
        static Place Between(Place a, Place b, double s) => new((float)(a.X + (b.X - a.X) * s), (float)(a.Y + (b.Y - a.Y) * s), (float)(a.W + (b.W - a.W) * s), (float)(a.H + (b.H - a.H) * s));

        var places = new Place[count];
        var found = Enumerable.Repeat(true, count).ToArray();
        bool followed = true;
        int start = Number(t.At ?? t.From ?? work.Shot.From);
        var said = new List<(int At, Place Place)> { (start, Said(t.Box!)) };
        foreach (var a in t.Also ?? new()) if (a.Box is { Length: 4 } b) said.Add((Number(a.At), Said(b)));
        said.Sort((a, b) => a.At.CompareTo(b.At));
        if (!t.Follow) Array.Fill(places, said[0].Place);
        else if (said.Count > 1)
            for (int i = 0; i < count; i++)
            {
                int n = First + i, k = said.FindIndex(s => s.At >= n);
                places[i] = k == 0 ? Carried(said[0].Place, said[0].At, n) : k < 0 ? Carried(said[^1].Place, said[^1].At, n)
                    : Between(Carried(said[k - 1].Place, said[k - 1].At, n), Carried(said[k].Place, said[k].At, n), (n - said[k - 1].At) / (double)Math.Max(1, said[k].At - said[k - 1].At));
            }
        else
        {
            var box = said[0].Place;
            var (way, asideX, asideY) = Way(box);
            followed = way is not null;
            for (int i = 0; i < count; i++) places[i] = Carried(box, start, First + i);
            if (way is not null)
            {
                // Where it is not seen it goes on from where it was seen last, as the camera moves.
                for (int step = 1; step >= -1; step -= 2)
                {
                    var (seen, at) = (box, start);
                    for (int n = start; n >= First && n <= last; n += step)
                    {
                        int own = Math.Clamp(n - way.First, 0, way.X.Length - 1);
                        if (n - way.First >= 0 && n - way.First < way.X.Length && way.Seen[own])
                        {
                            double k = moves.Between(start, n).Scale;
                            (seen, at) = (new((float)(way.X[own] - asideX * k - box.W * k / 2), (float)(way.Y[own] * shape - asideY * k - box.H * k / 2), (float)(box.W * k), (float)(box.H * k)), n);
                            (places[n - First], found[n - First]) = (seen, true);
                        }
                        else (places[n - First], found[n - First]) = (Carried(seen, at, n), n == start);
                    }
                }
                // From picture to picture it may be a little off: its way is evened out.
                for (int c = 0; c < 2; c++)
                {
                    var smooth = ClipMoves.Smooth(places.Select(p => (double)(c == 0 ? p.X : p.Y)).ToArray(), 1.2, moves.Cut);
                    for (int i = 0; i < count; i++) places[i] = c == 0 ? places[i] with { X = (float)smooth[i] } : places[i] with { Y = (float)smooth[i] };
                }
            }
        }
        return new Thing
        {
            From = Math.Max(work.First, t.From is { } f ? (int)Math.Floor(f * rate) : work.First), Until = Math.Min(work.Last, t.Until is { } u ? (int)Math.Ceiling(u * rate) : work.Last),
            Places = places, Found = found, Followed = followed,
        };

        // A long box (a sign on its post, somebody standing) is mostly what is behind it. So it is followed in several squares,
        // and the one that goes its own way, not the camera's, is the thing. Also how far that square is from the box's middle.
        (MotionTracker.Way? Way, double X, double Y) Way(Place box)
        {
            float side = Math.Min(box.W, box.H), length = Math.Max(box.W, box.H);
            int parts = Math.Clamp((int)Math.Round(length / Math.Max(0.02f, side)), 1, 5);
            var all = new (MotionTracker.Way? Way, double X, double Y, double Seen, double Own)[parts];
            Parallel.For(0, parts, new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 4) }, j =>
            {
                double aside = ((j + 0.5) / parts - 0.5) * length, dx = box.W > box.H ? aside : 0, dy = box.W > box.H ? 0 : aside, x = box.X + box.W / 2 + dx, y = box.Y + box.H / 2 + dy;
                if (x is < 0 or > 1 || y < 0 || y > shape) return;
                var track = new ElementTrack { X = x, Y = y / shape, Size = Math.Clamp(side, 0.02, 0.4), At = start / rate };
                MotionTracker.Way? way;
                try { way = parts == 1 ? clips.Way(work.Shot.Path, track, First / rate, last / rate) : MotionTracker.Follow(work.Shot.Path, track, First / rate, last / rate); }
                catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException) { return; }
                if (way is null) return;
                double seen = 0, own = 0;
                for (int i = 0; i < way.X.Length; i++)
                {
                    if (!way.Seen[i]) continue;
                    var (u, v) = moves.Between(start, way.First + i).At(x - 0.5, y - shape / 2);
                    double ex = way.X[i] - u - 0.5, ey = way.Y[i] * shape - v - shape / 2;
                    seen++; own += ex * ex + ey * ey;
                }
                all[j] = (way, dx, dy, seen / way.X.Length, Math.Sqrt(own / Math.Max(1, seen)));
            });
            double Agree(int j) => Enumerable.Range(0, parts).Count(k => k != j && all[k].Way is { } o && all[j].Way is { } w && Math.Abs(all[k].Own - all[j].Own) < 0.25 * all[j].Own + 0.002 && o.X.Length == w.X.Length);
            int best = Enumerable.Range(0, parts).MaxBy(j => all[j].Way is null ? -1 : all[j].Seen * (0.3 + Math.Min(1, all[j].Own / 0.01)) * (1 + 0.3 * Math.Min(2, Agree(j))));
            return (all[best].Way, all[best].X, all[best].Y);
        }
    }

    /// <summary>True when any of the things stands at a place of a picture (in pixels), or too near to it.</summary>
    private bool Shuns(int number, double x0, double y0, double x1, double y1)
    {
        foreach (var t in Things)
        {
            if (number < t.From || number > t.Until) continue;
            var p = Shunned(At(t, number));
            if (x1 > p.X * Width && x0 < (p.X + p.W) * Width && y1 > p.Y * Width && y0 < (p.Y + p.H) * Width) return true;
        }
        return false;
    }

    private void LookBehind(ClipFrames own, ClipRepairer.Work work, Thing t, CancellationToken ct)
    {
        var moves = work.Moves;
        for (int from = t.From; from <= t.Until;)
        {
            // As long as the view stays much the same, one picture does for all.
            int until = from;
            double left = double.MaxValue, top = double.MaxValue, right = double.MinValue, bottom = double.MinValue;
            while (until <= t.Until)
            {
                if (until > from && moves.Cut[Math.Clamp(until - moves.First, 0, moves.Count - 1)]) break;
                var s = moves.Between(from, until);
                if (s.Scale is < 0.78 or > 1.28 || Math.Abs(s.Angle) > 0.17) break;
                var (l, u, r, d) = (left, top, right, bottom);
                foreach (var (x, y) in Seen(At(t, until), moves.Between(until, from))) (l, u, r, d) = (Math.Min(l, x), Math.Min(u, y), Math.Max(r, x), Math.Max(d, y));
                if (until > from + 10 && (r - l > 1.8 * Width || (r - l) * (d - u) > 1.2 * Width * Height)) break;
                (left, top, right, bottom) = (l, u, r, d);
                until++;
            }
            until--;
            t.Behinds.Add(Together(own, work, t, from, until, ct));
            from = until + 1;
        }
    }

    /// <summary>The corners of what is painted, in pixels of another picture.</summary>
    private (double X, double Y)[] Seen(Place place, Shift to)
    {
        var plane = to.In(Width, Height);
        return Painted(place).Corners.Select(c => plane.At(Math.Clamp(c.X * Width, 0, Width), Math.Clamp(c.Y * Width, 0, Height))).ToArray();
    }

    /// <summary>How many pictures two stretches share: one goes over into the other.</summary>
    private const int Shared = 6;

    private Behind Together(ClipFrames own, ClipRepairer.Work work, Thing t, int from, int until, CancellationToken ct)
    {
        var (moves, path, rate) = (work.Moves, work.Shot.Path, work.Facts.Rate);
        int seen = (from + until) / 2, last = First + moves.Count - 1;
        // All places where the thing is, in the view of the middle picture; and room round them to see what belongs there.
        var boxes = Enumerable.Range(from, until - from + 1).Select(n => Seen(At(t, n), moves.Between(n, seen))).Select(c => (L: c.Min(p => p.X) - 2, T: c.Min(p => p.Y) - 2, R: c.Max(p => p.X) + 2, B: c.Max(p => p.Y) + 2)).ToList();
        double thick = Math.Max(boxes.Max(b => b.R - b.L), boxes.Max(b => b.B - b.T)), room = Math.Clamp(1.2 * thick, 0.12 * Width, 0.4 * Width);
        int left = (int)Math.Floor(boxes.Min(b => b.L) - room), top = (int)Math.Floor(boxes.Min(b => b.T) - room), right = (int)Math.Ceiling(boxes.Max(b => b.R) + room), bottom = (int)Math.Ceiling(boxes.Max(b => b.B) + room);
        // Never further than the pictures themselves go.
        var edges = new[] { from, seen, until }.SelectMany(n => { var p = moves.Between(n, seen).In(Width, Height); return new[] { p.At(0, 0), p.At(Width, 0), p.At(0, Height), p.At(Width, Height) }; }).ToList();
        (left, top) = (Math.Max(left, (int)Math.Floor(edges.Min(e => e.X) + 0.4)), Math.Max(top, (int)Math.Floor(edges.Min(e => e.Y) + 0.4)));
        (right, bottom) = (Math.Max(left + 16, Math.Min(right, (int)Math.Ceiling(edges.Max(e => e.X) - 0.4))), Math.Max(top + 16, Math.Min(bottom, (int)Math.Ceiling(edges.Max(e => e.Y) - 0.4))));
        int w = right - left, h = bottom - top;
        int cell = Math.Clamp((int)Math.Sqrt(w * (double)h / 6000), 4, 16);
        // What is shown, and with it the rim round it that is not trusted either: what is made up has to join what is known.
        var (wanted, open) = (new bool[w * h], new bool[w * h]);
        foreach (var b in boxes)
        {
            Set(wanted, b.L, b.T, b.R, b.B);
            double rimX = Near * (b.R - b.L) + More * Width + cell + 2, rimY = Near * (b.B - b.T) + More * Width + cell + 2;
            Set(open, b.L - rimX, b.T - rimY, b.R + rimX, b.B + rimY);
        }
        void Set(bool[] mask, double l, double t, double r, double b)
        {
            for (int y = Math.Max(0, (int)t - top); y < Math.Min(h, (int)Math.Ceiling(b) - top); y++)
                if (Math.Max(0, (int)l - left) is var x && Math.Min(w, (int)Math.Ceiling(r) - left) is var end && end > x) mask.AsSpan(y * w + x, end - x).Fill(true);
        }

        // Which moments are looked at: those that show most of what is still missing, the nearest first.
        int cw = (w + cell - 1) / cell, ch = (h + cell - 1) / cell, slots = w * (long)h > 1_500_000 ? 3 : 5;
        int reach = (int)(rate * 10), a = Math.Max(First, from - reach), z = Math.Min(last, until + reach);
        for (int n = from; n > a; n--) if (moves.Cut[n - First]) { a = n; break; }
        for (int n = until + 1; n <= z; n++) if (moves.Cut[n - First]) { z = n - 1; break; }
        int every = Math.Max(1, (z - a) / 160);
        var moments = Enumerable.Range(0, (z - a) / every + 1).Select(i => a + i * every).Append(seen).Distinct().Order().ToArray();
        var free = new bool[moments.Length][];
        Parallel.For(0, moments.Length, k =>
        {
            var plane = moves.Between(seen, moments[k]).In(Width, Height);
            var own_ = new bool[cw * ch];
            for (int j = 0; j < ch; j++)
                for (int i = 0; i < cw; i++)
                {
                    double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
                    for (int c = 0; c < 4; c++)
                    {
                        var (x, y) = plane.At(left + Math.Min(w, (i + (c & 1)) * cell), top + Math.Min(h, (j + (c >> 1)) * cell));
                        (x0, y0, x1, y1) = (Math.Min(x0, x), Math.Min(y0, y), Math.Max(x1, x), Math.Max(y1, y));
                    }
                    own_[j * cw + i] = x0 > -0.7 && y0 > -0.7 && x1 < Width + 0.7 && y1 < Height + 0.7 && !Shuns(moments[k], x0, y0, x1, y1);
                }
            free[k] = own_;
        });
        var need = new float[cw * ch];
        var needed = new bool[cw * ch];
        for (int i = 0; i < wanted.Length; i++) if (wanted[i]) needed[i / w / cell * cw + i % w / cell] = true;
        for (int i = 0; i < need.Length; i++) need[i] = needed[i] ? slots : 1;
        var taken = new List<int>();
        var uses = new List<bool[]>();
        while (taken.Count < 24)
        {
            var (best, most) = (-1, 0.0);
            for (int k = 0; k < moments.Length; k++)
            {
                if (taken.Any(o => Math.Abs(moments[o] - moments[k]) < Math.Max(2, every))) continue;
                double worth = 0;
                var f = free[k];
                for (int i = 0; i < need.Length; i++) if (f[i] && need[i] > 0) worth += needed[i] ? need[i] : 0.05;
                worth /= 1 + Math.Abs(moments[k] - seen) / (rate * 4);
                if (k == Array.IndexOf(moments, seen)) worth = Math.Max(worth, 0.02);
                if (worth > most) (best, most) = (k, worth);
            }
            if (best < 0) break;
            taken.Add(best);
            var use = new bool[cw * ch];
            for (int i = 0; i < need.Length; i++) if (free[best][i] && need[i] > 0) { use[i] = true; need[i]--; }
            uses.Add(use);
        }

        // Laid over the middle picture, moment after moment.
        var samples = new byte[slots * (long)w * h * 4 is var size && size > int.MaxValue ? 0 : (int)size];
        var have = new byte[w * h];
        byte[]? middle = Pixels(own, path, seen);
        PlaneMatch? match = null;
        int by = Math.Max(1, (Width + 999) / 1000);
        if (middle is not null)
            match = PlaneMatch.Of(Smaller(middle, Width, Height, by), (x, y) => { x *= by; y *= by; return x > left && y > top && x < right && y < bottom && !Shuns(seen, x - 2, y - 2, x + 2, y + 2); }, 3000);
        foreach (int o in Enumerable.Range(0, taken.Count).OrderBy(o => moments[taken[o]]))
        {
            ct.ThrowIfCancellationRequested();
            int number = moments[taken[o]];
            var use = uses[o];
            if (Pixels(own, path, number) is not { } px || !use.Contains(true)) continue;
            var guess = moves.Between(seen, number).In(Width, Height);
            var plane = guess;
            if (number != seen && match is not null)
            {
                var f = match.Find(Smaller(px, Width, Height, by), guess.Scaled(1.0 / by), PlaneMoves.Turns);
                var fine = f.Plane.Scaled(by);
                if (f.Like > 0.8 && f.Kept > 0.4 && Corners(guess, fine, left, top, right, bottom) < 0.03 * Width) plane = fine;
            }
            var light = number == seen || middle is null ? new[] { 1.0, 1, 1 } : LightOf(middle, px, plane, seen, number, left, top, right, bottom);
            Parallel.For(0, h, y =>
            {
                for (int x = 0; x < w; x++)
                {
                    int i = y * w + x;
                    if (!use[y / cell * cw + x / cell] || have[i] >= slots) continue;
                    var (u, v) = plane.At(left + x + 0.5, top + y + 0.5);
                    uint c = ClipPixels.Taken(px, Width, Height, u, v);
                    int s = (have[i]++ * w * h + i) * 4;
                    for (int k = 0; k < 3; k++) samples[s + k] = (byte)Math.Clamp((c >> (8 * k) & 255) * light[k] + 0.5, 0, 255);
                }
            });
        }

        // Just beside the thing the middle picture itself is the best there is.
        if (middle is not null)
        {
            var stands = Things.Where(o => seen >= o.From && seen <= o.Until).Select(o => Painted(At(o, seen))).Select(p => (L: p.X * Width - 3, T: p.Y * Width - 3, R: (p.X + p.W) * Width + 3, B: (p.Y + p.H) * Width + 3)).ToArray();
            for (int y = Math.Max(0, -top); y < h && y + top < Height; y++)
                for (int x = Math.Max(0, -left); x < w && x + left < Width; x++)
                {
                    int i = y * w + x, px = x + left, py = y + top;
                    if (have[i] > 0 || stands.Any(s => px >= s.L && px < s.R && py >= s.T && py < s.B)) continue;
                    have[i] = 1;
                    for (int k = 0; k < 3; k++) samples[i * 4 + k] = middle[(py * Width + px) * 4 + k];
                }
        }

        // What most moments agree on.
        var made = new byte[w * h * 4];
        double moment = 0;
        Parallel.For(0, h, y =>
        {
            for (int x = 0; x < w; x++)
            {
                int i = y * w + x, n = have[i];
                if (n == 0) continue;
                int best = 0;
                if (n > 2)
                {
                    int least = int.MaxValue;
                    for (int p = 0; p < n; p++)
                    {
                        int sum = 0;
                        for (int q = 0; q < n; q++) for (int c = 0; c < 3; c++) sum += Math.Abs(samples[(p * w * h + i) * 4 + c] - samples[(q * w * h + i) * 4 + c]);
                        if (sum < least) (best, least) = (p, sum);
                    }
                }
                int count = 0, b = 0, g = 0, r = 0;
                for (int p = 0; p < n; p++)
                {
                    int s = (p * w * h + i) * 4, m = (best * w * h + i) * 4;
                    if (n > 1 && Math.Abs(samples[s] - samples[m]) + Math.Abs(samples[s + 1] - samples[m + 1]) + Math.Abs(samples[s + 2] - samples[m + 2]) > 60) continue;
                    count++; b += samples[s]; g += samples[s + 1]; r += samples[s + 2];
                }
                (made[i * 4], made[i * 4 + 1], made[i * 4 + 2], made[i * 4 + 3]) = ((byte)((b + count / 2) / count), (byte)((g + count / 2) / count), (byte)((r + count / 2) / count), 255);
            }
        });
        long all = 0, missing = 0;
        var (hole, known) = (new bool[w * h], new bool[w * h]);
        for (int i = 0; i < wanted.Length; i++)
        {
            if (wanted[i]) { all++; moment += have[i]; }
            if (have[i] > 0) known[i] = true;
            else if (open[i]) { hole[i] = true; if (wanted[i]) missing++; }
        }
        // Beside what is known its edge goes on, but not into the hole.
        for (int i = 0; i < hole.Length; i++) if (hole[i]) made[i * 4 + 3] = 2;
        Spill(made, w, h, 8);
        for (int i = 0; i < hole.Length; i++) if (!hole[i] && made[i * 4 + 3] == 1) known[i] = true;
        if (missing > 0)
        {
            var filled = PatchFill.Fill(made, w, h, hole, known, ct);
            for (int i = 0; i < hole.Length; i++) if (hole[i]) (made[i * 4], made[i * 4 + 1], made[i * 4 + 2]) = (filled[i * 4], filled[i * 4 + 1], filled[i * 4 + 2]);
        }
        for (int i = 0; i < hole.Length; i++) made[i * 4 + 3] = (byte)(hole[i] ? 254 : have[i] > 0 ? 255 : 0);
        return new Behind { From = from, Until = until, Seen = seen, Left = left, Top = top, W = w, H = h, Pixels = made, MadeUp = all == 0 ? 0 : missing / (float)all, Moments = all == missing ? 1 : (float)(moment / (all - missing)) };
    }

    private static double Corners(Plane a, Plane b, double left, double top, double right, double bottom) =>
        new[] { (left, top), (right, top), (left, bottom), (right, bottom) }.Max(c => { var (x, y) = a.At(c.Item1, c.Item2); var (u, v) = b.At(c.Item1, c.Item2); return Math.Max(Math.Abs(x - u), Math.Abs(y - v)); });

    private byte[]? Pixels(ClipFrames clips, string path, int number)
    {
        if (clips.Get(path, number, Width) is not { } p || p.PixelWidth != Width || p.PixelHeight != Height) return null;
        var px = new byte[Width * Height * 4];
        p.CopyPixels(px, Width * 4, 0);
        return px;
    }

    /// <summary>A picture in greys, a whole number of times smaller.</summary>
    private static GreyPicture Smaller(byte[] px, int w, int h, int by)
    {
        if (by <= 1) return GreyPicture.Of(px, w, h);
        int sw = w / by, sh = h / by;
        var light = new float[sw * sh];
        Parallel.For(0, sh, y =>
        {
            for (int x = 0; x < sw; x++)
            {
                int b = 0, g = 0, r = 0;
                for (int dy = 0; dy < by; dy++) for (int o = ((y * by + dy) * w + x * by) * 4, e = o + by * 4; o < e; o += 4) { b += px[o]; g += px[o + 1]; r += px[o + 2]; }
                light[y * sw + x] = (b * 0.114f + g * 0.587f + r * 0.299f) / (by * by);
            }
        });
        return GreyPicture.Of(light, sw, sh);
    }

    /// <summary>What blue, green and red of one picture are multiplied by to be in the light of another.</summary>
    private double[] LightOf(byte[] a, byte[] b, Plane plane, int first, int second, int left, int top, int right, int bottom)
    {
        var found = new[] { new List<double>(), new List<double>(), new List<double>() };
        for (int j = 0; j < 36; j++)
            for (int i = 0; i < 48; i++)
            {
                double x = left + (i + 0.5) * (right - left) / 48, y = top + (j + 0.5) * (bottom - top) / 36;
                var (u, v) = plane.At(x, y);
                if (x < 2 || y < 2 || x > Width - 2 || y > Height - 2 || u < 2 || v < 2 || u > Width - 2 || v > Height - 2 || Shuns(first, x - 2, y - 2, x + 2, y + 2) || Shuns(second, u - 2, v - 2, u + 2, v + 2)) continue;
                uint p = ClipPixels.Taken(a, Width, Height, x, y), q = ClipPixels.Taken(b, Width, Height, u, v);
                for (int c = 0; c < 3; c++) if ((p >> (8 * c) & 255) is > 10 and < 246 and var s && (q >> (8 * c) & 255) is > 10 and < 246 and var t) found[c].Add(Math.Log((s + 3.0) / (t + 3.0)));
            }
        return found.Select(f => { if (f.Count < 30) return 1.0; f.Sort(); return Math.Exp(Math.Clamp(f[f.Count / 2], -0.6, 0.6)); }).ToArray();
    }

    /// <summary>The colours at the rim of what is known are carried on a little, so that nothing dark comes in from beside it.</summary>
    private static void Spill(byte[] px, int w, int h, int by)
    {
        for (int round = 0; round < by; round++)
        {
            var add = new List<(int At, int From)>();
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int i = y * w + x;
                    if (px[i * 4 + 3] != 0) continue;
                    int from = x > 0 && Some(i - 1) ? i - 1 : x < w - 1 && Some(i + 1) ? i + 1 : y > 0 && Some(i - w) ? i - w : y < h - 1 && Some(i + w) ? i + w : -1;
                    if (from >= 0) add.Add((i, from));
                }
            foreach (var (at, from) in add) { for (int c = 0; c < 3; c++) px[at * 4 + c] = px[from * 4 + c]; px[at * 4 + 3] = 1; }
        }
        bool Some(int i) => px[i * 4 + 3] is not (0 or 2);
    }

    // ------------------------------------------------------------------ painting

    /// <summary>Paints the things out of a picture.</summary>
    /// <param name="grain">The clip's grain, when it is left in it: what is laid over gets the same.</param>
    public void Paint(byte[] px, int number, ClipMoves moves, ClipClean.Grain? grain)
    {
        foreach (var t in Things)
        {
            if (number < t.From || number > t.Until) continue;
            int at = t.Behinds.FindIndex(b => number >= b.From && number <= b.Until);
            if (at < 0) continue;
            var one = t.Behinds[at];
            var (other, share) = ((Behind?)null, 0.0);
            // Where two stretches meet, one goes over into the other.
            if (at > 0 && number - one.From < Shared && !moves.Cut[Math.Clamp(one.From - moves.First, 0, moves.Count - 1)]) (other, share) = (t.Behinds[at - 1], 0.5 * (1 - (number - one.From + 0.5) / Shared));
            else if (at < t.Behinds.Count - 1 && one.Until - number < Shared && !moves.Cut[Math.Clamp(one.Until + 1 - moves.First, 0, moves.Count - 1)]) (other, share) = (t.Behinds[at + 1], 0.5 * (1 - (one.Until - number + 0.5) / Shared));
            Paint(px, number, moves, grain, At(t, number), one, other, share);
        }
    }

    private void Paint(byte[] px, int number, ClipMoves moves, ClipClean.Grain? grain, Place place, Behind one, Behind? other, double share)
    {
        var box = Painted(place);
        double soft = Math.Max(2, 0.004 * Width), l = box.X * Width, t = box.Y * Width, r = (box.X + box.W) * Width, b = (box.Y + box.H) * Width;
        int x0 = Math.Max(0, (int)(l - soft)), y0 = Math.Max(0, (int)(t - soft)), x1 = Math.Min(Width, (int)Math.Ceiling(r + soft)), y1 = Math.Min(Height, (int)Math.Ceiling(b + soft));
        if (x1 <= x0 || y1 <= y0) return;
        // What is round it: there both are seen, and there they have to agree.
        int ring = (int)Math.Clamp(0.5 * Math.Min(r - l, b - t), 0.012 * Width, 0.07 * Width), rim = (int)Math.Ceiling(Math.Max(Near * (r - l), Near * (b - t)) + More * Width);
        int cx0 = Math.Max(0, x0 - rim - ring), cy0 = Math.Max(0, y0 - rim - ring), cx1 = Math.Min(Width, x1 + rim + ring), cy1 = Math.Min(Height, y1 + rim + ring), cw = cx1 - cx0, ch = cy1 - cy0;
        var crop = new float[cw * ch];
        for (int y = 0; y < ch; y++)
            for (int x = 0, o = ((cy0 + y) * Width + cx0) * 4; x < cw; x++, o += 4) crop[y * cw + x] = px[o] * 0.114f + px[o + 1] * 0.587f + px[o + 2] * 0.299f;
        var match = cw < 16 || ch < 16 ? null : PlaneMatch.Of(GreyPicture.Of(crop, cw, ch), (x, y) => !Shuns(number, cx0 + x, cy0 + y, cx0 + x, cy0 + y), 1600);

        (Plane Plane, float[] Light, int Across, int Rows) Laid(Behind h)
        {
            var guess = moves.Between(number, h.Seen).In(Width, Height).Then(Plane.Moved(-h.Left, -h.Top));
            var plane = guess;
            if (match is not null)
            {
                var f = match.Find(h.Grey, Plane.Moved(cx0, cy0).Then(guess), PlaneMoves.Turns, from: 2);
                var fine = Plane.Moved(-cx0, -cy0).Then(f.Plane);
                if (f.Like > 0.75 && f.Kept > 0.35 && Corners(guess, fine, x0, y0, x1, y1) < 0.02 * Width) plane = fine;
            }
            return (plane, Shades(px, number, h, plane, x0, y0, x1, y1, ring, out int across, out int rows), across, rows);
        }
        var first = Laid(one);
        var second = other is null ? default : Laid(other);
        double round = 0.18 * Math.Min(r - l, b - t), mx = (l + r) / 2, my = (t + b) / 2, hx = (r - l) / 2 - round, hy = (b - t) / 2 - round;
        double lack = grain is null ? 0 : Math.Sqrt(1 - 1 / Math.Max(1.2, one.Moments));
        Parallel.For(y0, y1, y =>
        {
            Span<double> c = stackalloc double[3], d = stackalloc double[3];
            for (int x = x0; x < x1; x++)
            {
                double dx = Math.Max(0, Math.Abs(x + 0.5 - mx) - hx), dy = Math.Max(0, Math.Abs(y + 0.5 - my) - hy), beside = Math.Sqrt(dx * dx + dy * dy) - round;
                double cover = Math.Clamp(1 - beside / soft, 0, 1);
                if (cover <= 0) continue;
                cover = cover * cover * (3 - 2 * cover);
                bool has = Colour(one, first, x, y, c);
                if (other is not null && Colour(other, second, x, y, d))
                {
                    double k = has ? share : 1;
                    for (int i = 0; i < 3; i++) c[i] += (d[i] - c[i]) * k;
                    has = true;
                }
                if (!has) continue;
                int o = (y * Width + x) * 4;
                double noise = 0;
                if (lack > 0)
                {
                    double light = c[0] * 0.114 + c[1] * 0.587 + c[2] * 0.299;
                    noise = grain!.At(light) * lack * Grain(x, y, number);
                    if (grain.At(light) < 1.5) noise = 0;
                }
                for (int i = 0; i < 3; i++) px[o + i] = (byte)Math.Clamp(px[o + i] + (c[i] + noise - px[o + i]) * cover + 0.5, 0, 255);
            }
        });

        bool Colour(Behind h, (Plane Plane, float[] Light, int Across, int Rows) laid, int x, int y, Span<double> to)
        {
            var (u, v) = laid.Plane.At(x + 0.5, y + 0.5);
            if (u < 0 || v < 0 || u >= h.W || v >= h.H || h.Pixels[((int)v * h.W + (int)u) * 4 + 3] == 0) return false;
            uint c = ClipPixels.Taken(h.Pixels, h.W, h.H, u, v);
            double gx = (x - x0) / (double)Field, gy = (y - y0) / (double)Field;
            int ix = Math.Min(laid.Across - 2, (int)gx), iy = Math.Min(laid.Rows - 2, (int)gy), i = (iy * laid.Across + ix) * 3, n = laid.Across * 3;
            double fx = gx - ix, fy = gy - iy;
            for (int k = 0; k < 3; k++)
                to[k] = (c >> (8 * k) & 255) + (laid.Light[i + k] * (1 - fx) + laid.Light[i + 3 + k] * fx) * (1 - fy) + (laid.Light[i + n + k] * (1 - fx) + laid.Light[i + n + 3 + k] * fx) * fy;
            return true;
        }
    }

    /// <summary>The light is reckoned at every so many pixels.</summary>
    private const int Field = 8;

    /// <summary>
    /// How much lighter or darker the moment is than what is laid over it: measured all round the place and spread inwards.
    /// </summary>
    private float[] Shades(byte[] px, int number, Behind h, Plane plane, int x0, int y0, int x1, int y1, int ring, out int across, out int rows)
    {
        (across, rows) = ((x1 - x0) / Field + 2, (y1 - y0) / Field + 2);
        var points = new List<(double X, double Y, double B, double G, double R)>();
        double rimX = 0.055 * (x1 - x0) + 0.006 * Width, rimY = 0.055 * (y1 - y0) + 0.006 * Width, l = x0 - rimX, t = y0 - rimY, r = x1 + rimX, b = y1 + rimY;
        int deep = Math.Clamp(ring / 2, 4, 12);
        void Side(double ax, double ay, double bx, double by, double nx, double ny)
        {
            double length = Math.Max(Math.Abs(bx - ax), Math.Abs(by - ay));
            int parts = Math.Clamp((int)(length / 14), 3, 40);
            for (int i = 0; i < parts; i++)
            {
                var off = new[] { new List<double>(), new List<double>(), new List<double>() };
                for (int a = 0; a < 6; a++)
                    for (int d = 0; d < deep; d += 2)
                    {
                        double s = (i + (a + 0.5) / 6) / parts, x = ax + (bx - ax) * s + nx * d, y = ay + (by - ay) * s + ny * d;
                        if (x < 1 || y < 1 || x >= Width - 1 || y >= Height - 1 || Shuns(number, x, y, x, y)) continue;
                        var (u, v) = plane.At(x, y);
                        if (u < 1 || v < 1 || u >= h.W - 1 || v >= h.H - 1 || h.Pixels[((int)v * h.W + (int)u) * 4 + 3] == 0) continue;
                        uint p = ClipPixels.Taken(px, Width, Height, x, y), q = ClipPixels.Taken(h.Pixels, h.W, h.H, u, v);
                        for (int c = 0; c < 3; c++) off[c].Add((double)(p >> (8 * c) & 255) - (q >> (8 * c) & 255));
                    }
                if (off[0].Count < 6) continue;
                foreach (var o in off) o.Sort();
                double m = (i + 0.5) / parts;
                points.Add((ax + (bx - ax) * m, ay + (by - ay) * m, Middle(off[0]), Middle(off[1]), Middle(off[2])));
            }
        }
        Side(l, t, r, t, 0, -1);
        Side(r, t, r, b, 1, 0);
        Side(r, b, l, b, 0, 1);
        Side(l, b, l, t, -1, 0);
        var made = new float[across * rows * 3];
        if (points.Count == 0) return made;
        for (int j = 0; j < rows; j++)
            for (int i = 0; i < across; i++)
            {
                double x = x0 + i * Field, y = y0 + j * Field, all = 0, sb = 0, sg = 0, sr = 0;
                foreach (var p in points)
                {
                    double d2 = (p.X - x) * (p.X - x) + (p.Y - y) * (p.Y - y) + 60, k = 1 / (d2 * Math.Sqrt(d2));
                    all += k; sb += k * p.B; sg += k * p.G; sr += k * p.R;
                }
                int o = (j * across + i) * 3;
                (made[o], made[o + 1], made[o + 2]) = ((float)(sb / all), (float)(sg / all), (float)(sr / all));
            }
        return made;

        // The mean of the middle half: a few that belong to something else do not count.
        static double Middle(List<double> v) { int q = v.Count / 4; double s = 0; for (int i = q; i < v.Count - q; i++) s += v[i]; return s / (v.Count - 2 * q); }
    }

    /// <summary>Grain as a camera has it: about 1 strong, different in every picture, and the same each time the picture is made.</summary>
    private static double Grain(int x, int y, int number)
    {
        double sum = 0;
        for (int k = 0; k < 4; k++)
        {
            uint n = (uint)((x + (k & 1)) * 374761393 + (y + (k >> 1)) * 668265263 + number * 1274126177);
            n = (n ^ n >> 13) * 1274126177u; n ^= n >> 16;
            sum += (n & 0xFFFF) / 65536.0 + (n >> 16) / 65536.0 - 1;
        }
        // Four of a spread of 0.408 each.
        return sum / 0.816;
    }

    // ------------------------------------------------------------------ keeping it

    private byte[] Write()
    {
        using var stream = new MemoryStream();
        using (var w = new BinaryWriter(new DeflateStream(stream, CompressionLevel.Fastest)))
        {
            w.Write(First); w.Write(Width); w.Write(Height); w.Write(Things.Count);
            foreach (var t in Things)
            {
                w.Write(t.From); w.Write(t.Until); w.Write(t.Followed); w.Write(t.Places.Length);
                w.Write(MemoryMarshal.AsBytes<Place>(t.Places));
                w.Write(MemoryMarshal.AsBytes<bool>(t.Found));
                w.Write(t.Behinds.Count);
                foreach (var b in t.Behinds)
                {
                    foreach (int v in new[] { b.From, b.Until, b.Seen, b.Left, b.Top, b.W, b.H }) w.Write(v);
                    w.Write(b.MadeUp); w.Write(b.Moments);
                    w.Write(b.Pixels);
                }
            }
        }
        return stream.ToArray();
    }

    private static ClipPaintOut? Read(byte[] bytes)
    {
        try
        {
            using var r = new BinaryReader(new DeflateStream(new MemoryStream(bytes), CompressionMode.Decompress));
            var made = new ClipPaintOut { First = r.ReadInt32(), Width = r.ReadInt32(), Height = r.ReadInt32() };
            for (int i = r.ReadInt32(); i > 0; i--)
            {
                var (from, until, followed) = (r.ReadInt32(), r.ReadInt32(), r.ReadBoolean());
                var (places, found) = (new Place[r.ReadInt32()], Array.Empty<bool>());
                found = new bool[places.Length];
                r.BaseStream.ReadExactly(MemoryMarshal.AsBytes(places.AsSpan()));
                r.BaseStream.ReadExactly(MemoryMarshal.AsBytes(found.AsSpan()));
                var t = new Thing { From = from, Until = until, Followed = followed, Places = places, Found = found };
                for (int k = r.ReadInt32(); k > 0; k--)
                {
                    var n = Enumerable.Range(0, 7).Select(_ => r.ReadInt32()).ToArray();
                    var (up, moments, px) = (r.ReadSingle(), r.ReadSingle(), new byte[n[5] * n[6] * 4]);
                    r.BaseStream.ReadExactly(px);
                    t.Behinds.Add(new Behind { From = n[0], Until = n[1], Seen = n[2], Left = n[3], Top = n[4], W = n[5], H = n[6], MadeUp = up, Moments = moments, Pixels = px });
                }
                made.Things.Add(t);
            }
            return made;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or OverflowException or OutOfMemoryException) { return null; }
    }
}
