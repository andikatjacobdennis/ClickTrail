using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>Where the four corners of a flat surface are in each picture of a clip.</summary>
internal sealed class SurfaceWay
{
    /// <summary>How the surface is known in a picture: found in it, taken along by the camera's movement for a moment, lost, or outside the picture.</summary>
    internal enum State : byte { Lost, Found, Carried, Outside }

    /// <summary>The number of the first picture looked at.</summary>
    public required int First { get; init; }
    /// <summary>For each picture x and y of the four corners, from the upper left one clockwise: from the picture's middle, in widths of the picture.</summary>
    public required float[] Places { get; init; }
    public required State[] How { get; init; }
    /// <summary>The surface's own width for its height.</summary>
    public required double Shape { get; init; }
    /// <summary>How large the area it was followed by is against the marked one: about 1, more when what is round it was needed; 0 when only the camera's movement was left.</summary>
    public required double Held { get; init; }
    /// <summary>The surface's middle colour where it was marked.</summary>
    public required (byte R, byte G, byte B) Ground { get; init; }

    public int Count => How.Length;
    public int Last => First + Count - 1;

    private int Index(int number) => Math.Clamp(number - First, 0, Count - 1);

    public State At(int number) => How[Index(number)];

    public (double X, double Y)[] Corners(int number)
    {
        int o = Index(number) * 8;
        return new (double, double)[] { (Places[o], Places[o + 1]), (Places[o + 2], Places[o + 3]), (Places[o + 4], Places[o + 5]), (Places[o + 6], Places[o + 7]) };
    }

    /// <summary>It fades over this many pictures before it is lost, and after it is found again.</summary>
    internal const int Fades = 5;

    /// <summary>How much of what lies on it is to be seen, 0 to 1.</summary>
    public double Seen(int number)
    {
        int i = Index(number);
        if (How[i] is State.Lost or State.Outside) return 0;
        for (int d = 1; d <= Fades; d++)
            if (i - d >= 0 && How[i - d] == State.Lost || i + d < Count && How[i + d] == State.Lost) return d / (Fades + 1.0);
        return 1;
    }

    private (double Across, double Down)? _largest;
    /// <summary>How long its longest upper or lower side, and its longest left or right one, ever gets, in widths of the picture.</summary>
    public (double Across, double Down) Largest
    {
        get
        {
            if (_largest is { } known) return known;
            double across = 0, down = 0;
            for (int i = 0; i < Count; i++)
            {
                if (How[i] is State.Lost or State.Outside) continue;
                var c = Corners(First + i);
                across = Math.Max(across, Math.Max(Far(c[0], c[1]), Far(c[3], c[2])));
                down = Math.Max(down, Math.Max(Far(c[0], c[3]), Far(c[1], c[2])));
            }
            _largest = (across, down);
            return (across, down);
        }
    }

    private static double Far((double X, double Y) a, (double X, double Y) b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    public byte[] Write()
    {
        using var stream = new MemoryStream();
        using (var w = new BinaryWriter(stream))
        {
            w.Write(Count); w.Write(Shape); w.Write(Held); w.Write(Ground.R); w.Write(Ground.G); w.Write(Ground.B);
            foreach (float v in Places) w.Write(v);
            foreach (var h in How) w.Write((byte)h);
        }
        return stream.ToArray();
    }

    public static SurfaceWay? Read(byte[] bytes, int first)
    {
        const int head = 4 + 8 + 8 + 3;
        if (bytes.Length < head || BitConverter.ToInt32(bytes, 0) is var n && (n < 1 || bytes.Length != head + n * 33L)) return null;
        using var r = new BinaryReader(new MemoryStream(bytes, 4, bytes.Length - 4));
        var (shape, held, ground) = (r.ReadDouble(), r.ReadDouble(), (r.ReadByte(), r.ReadByte(), r.ReadByte()));
        var places = new float[n * 8];
        for (int i = 0; i < places.Length; i++) places[i] = r.ReadSingle();
        return new SurfaceWay { First = first, Shape = shape, Held = held, Ground = ground, Places = places, How = Array.ConvertAll(r.ReadBytes(n), b => (State)b) };
    }
}

/// <summary>
/// Follows a flat surface through a clip. The area marked once is looked for in every picture, always from the marked picture
/// itself (or from one a few steps on, when the surface has become much larger, smaller or more slanted), so nothing adds up
/// and slides away. Where it cannot be found it is lost, and looked for again where the camera's movement would have taken it.
/// </summary>
internal sealed class SurfaceTracker
{
    /// <summary>Goes up whenever the way it is followed changes, so that nothing old is taken for new.</summary>
    private const int Form = 2;
    /// <summary>Pictures are looked at about this wide; wider for something small.</summary>
    private const int Across = 960;
    /// <summary>Backward, this many pictures are read in one go.</summary>
    private const int Run = 96;

    /// <summary>The way of a surface through the shown part of a clip (seconds of the clip), found once and kept; null when the clip cannot be read.</summary>
    public static SurfaceWay? Of(string path, string stamp, ElementTrack track, double from, double to, (int Width, int Height, double Seconds, double Rate) facts, CancellationToken ct = default)
    {
        if (track.Marked is not { } marked) return null;
        int end = Math.Max(0, (int)Math.Ceiling(facts.Seconds * facts.Rate) - 1);
        int first = Math.Clamp((int)Math.Floor(from * facts.Rate + 1e-4), 0, end), last = Math.Clamp((int)Math.Ceiling(to * facts.Rate - 1e-4), first, end), mark = Math.Clamp((int)Math.Round((track.At ?? from) * facts.Rate), 0, end);
        // In steps of some seconds, so that a scene that gets a little longer or shorter needs nothing new.
        const int step = 64;
        first = Math.Min(first, mark) / step * step;
        last = Math.Min(end, (Math.Max(last, mark) / step + 1) * step);
        string key = string.Create(CultureInfo.InvariantCulture, $"surface|{Form}|{stamp}|{string.Join(";", marked.Select(p => $"{p.X:R},{p.Y:R}"))}|{track.Corners is null}|{mark}|{first}|{last}");
        if (WorkedOut.Find(key) is { } bytes && SurfaceWay.Read(bytes, first) is { } known) return known;
        var moves = ClipMoves.Of(path, stamp, first, last, ct);
        // A small surface is looked at in a larger picture.
        double Side(int a, int b) => Math.Sqrt(Math.Pow((marked[a].X - marked[b].X) * Across, 2) + Math.Pow((marked[a].Y - marked[b].Y) * Across * facts.Height / facts.Width, 2));
        double least = Math.Max(4, Math.Min(Math.Min(Side(0, 1), Side(1, 2)), Math.Min(Side(2, 3), Side(3, 0))));
        int width = (int)Math.Min(facts.Width, Math.Clamp(Across * 110 / least, Across, 1920));
        var one = new SurfaceTracker(path, width, marked, track.Corners is null ? PlaneMoves.Turns : PlaneMoves.Tilts, moves, mark, first, last, facts.Rate);
        var made = one.Follow(ct);
        if (made is not null) WorkedOut.Keep(key, made.Write());
        return made;
    }

    // ------------------------------------------------------------------ what it works with

    private readonly string _path;
    private readonly (double X, double Y)[] _marked;
    private readonly PlaneMoves _how;
    private readonly ClipMoves _moves;
    private readonly int _mark, _first, _last, _width;
    private readonly double _rate;
    private int _w, _h;
    /// <summary>The marked corners in pixels.</summary>
    private (double X, double Y)[] _corners = Array.Empty<(double, double)>();
    private double _held;

    /// <summary>For each picture: from the marked one to it, whether it was found in it, and how much of the surface is inside.</summary>
    private readonly Plane[] _planes;
    private readonly bool[] _found;

    private SurfaceTracker(string path, int width, (double X, double Y)[] marked, PlaneMoves how, ClipMoves moves, int mark, int first, int last, double rate)
    {
        (_path, _width, _marked, _how, _moves, _mark, _first, _last, _rate) = (path, width, marked, how, moves, mark, first, last, rate);
        (_planes, _found) = (new Plane[last - first + 1], new bool[last - first + 1]);
        Array.Fill(_planes, Plane.Same);
    }

    /// <summary>One picture: its pixels, or going backward only its greys.</summary>
    private readonly record struct Picture(int Number, byte[] Data, bool Grey);

    /// <summary>A part of a picture in greys, and where it is.</summary>
    private sealed record Part(GreyPicture Grey, int X, int Y);

    /// <summary>A picture the surface is looked for from.</summary>
    /// <param name="From">From the marked picture to this one.</param>
    /// <param name="Area">How large the surface is in it, in pixels.</param>
    private sealed record Key(PlaneMatch Match, int X, int Y, Plane From, double Area, int Number);

    private readonly List<Key> _keys = new();

    // ------------------------------------------------------------------ the whole way

    private SurfaceWay? Follow(CancellationToken ct)
    {
        (byte, byte, byte) ground = default;
        bool any = false;
        // Onward from the marked picture, then back from it.
        using (var ahead = Ahead(Forward(_mark, _last, ct), 6).GetEnumerator())
        {
            if (!ahead.MoveNext()) return null;
            var marked = ahead.Current;
            _corners = _marked.Select(p => (p.X * _w, p.Y * _h)).ToArray();
            ground = Middle(marked.Data);
            _found[_mark - _first] = true;
            Picture? next = ahead.MoveNext() ? ahead.Current : null;
            if (next is null && _mark > _first) next = Backward(_mark - 1, _mark - 1, ct).Select(p => (Picture?)p).FirstOrDefault();
            Hold(marked, next);
            any = next is not null;
            if (next is { } n && n.Number > _mark) Go(Rest(ahead, n), Plane.Same, _mark, false);
        }
        if (_mark > _first && any) Go(Ahead(Backward(_mark - 1, _first, ct), 6), Plane.Same, _mark, false);
        if (_held > 0) Again(ct);
        return Made(ground);

        static IEnumerable<Picture> Rest(IEnumerator<Picture> of, Picture first)
        {
            yield return first;
            while (of.MoveNext()) yield return of.Current;
        }
    }

    /// <summary>
    /// The area the surface is followed by: the marked one with its edge, and where that is too plain, what lies round it as
    /// well. It has to be found again in the picture beside it, where it looks the same.
    /// </summary>
    private void Hold(Picture marked, Picture? next)
    {
        foreach (double grown in new[] { 1.1, 1.6, 2.4, 3.4 })
        {
            _held = grown;
            _keys.Clear();
            if (PartOf(marked, Plane.Same, 0) is not { } part || KeyOf(part, Plane.Same, _mark) is not { } key) continue;
            _keys.Add(key);
            if (next is not { } n) return;
            var guess = Camera(_mark, n.Number);
            if (PartOf(n, guess, 24) is { } other && Find(key, other, guess, _how, false) is var f && f.Like > 0.8 && f.Kept > 0.6) return;
        }
        // Nothing to hold on to: it goes with the camera.
        _held = 0;
        _keys.Clear();
    }

    /// <summary>
    /// Where it comes back into the picture it is found a little late, when enough of it is seen. From there it is followed the
    /// other way, to where it is lost again.
    /// </summary>
    private void Again(CancellationToken ct)
    {
        int count = _last - _first + 1, most = (int)(_rate * 2);
        for (int i = _mark - _first + 1; i < count; i++)
            if (_found[i] && !_found[i - 1])
            {
                int to = i - 1;
                while (to > 0 && !_found[to - 1] && i - to < most) to--;
                Go(Backward(_first + i - 1, _first + to, ct), _planes[i], _first + i, true);
            }
        for (int i = _mark - _first - 1; i >= 0; i--)
            if (_found[i] && !_found[i + 1])
            {
                int to = i + 1;
                while (to < count - 1 && !_found[to + 1] && to - i < most) to++;
                Go(Forward(_first + i + 1, _first + to, ct), _planes[i], _first + i, true);
            }
    }

    /// <param name="plane">Where it is in the picture before the first of these, and <paramref name="before"/> that picture's number.</param>
    /// <param name="brief">Only until it is lost.</param>
    private void Go(IEnumerable<Picture> pictures, Plane plane, int before, bool brief)
    {
        (double X, double Y) drift = default;
        int missing = 0, quiet = 0;
        bool cut = false;
        (Part Part, Plane Plane, int Number)? good = null;
        foreach (var picture in pictures)
        {
            int n = picture.Number, i = n - _first;
            bool apart = Apart(before, n);
            cut |= apart;
            var camera = apart ? Plane.Same : Camera(before, n);
            var guess = plane.Then(camera).Then(Plane.Moved(drift.X, drift.Y));
            if (!guess.Real) guess = plane;
            if (brief && (missing > 1 || cut)) return;
            if (!brief) _planes[i] = guess;
            before = n;
            if (_held == 0) { (plane, _found[i]) = (guess, !cut); continue; }

            // Lost for some time, it is looked for less often; and not at all while it is outside.
            bool look = missing == 0 || (missing < 2 * _rate || n % 3 == 0) && Inside(guess, 1.7) > 0.02;
            PlaneMatch.Found best = default;
            var at = guess;
            if (look)
            {
                double reach = missing == 0 && !cut ? 0.03 : cut ? 1 : Math.Min(1, 0.05 + 0.06 * missing / _rate);
                if (PartOf(picture, guess, 24 + reach * _w) is { } part)
                {
                    foreach (var key in Nearest(guess, missing == 0 ? 2 : 3))
                    {
                        var f = Find(key, part, guess, _how, missing > 0);
                        var there = Whole(key, part, f.Plane);
                        if (!Good(f, there, guess, missing > 0 || cut, reach) || f.Like * f.Kept <= best.Like * best.Kept) continue;
                        (best, at) = (f, there);
                        if (f.Like > 0.9 && f.Kept > 0.7) break;
                    }
                    // It has changed its look since the picture it is looked for from: from the last good one it is found better.
                    if (good is { } g && quiet <= 0 && best.Like < 0.88 && _keys.All(k => Math.Abs(k.Number - g.Number) > 4) && Inside(g.Plane, 1) > 0.9 && KeyOf(g.Part, g.Plane, g.Number) is { } fresh)
                    {
                        quiet = 8;
                        var f = Find(fresh, part, guess, _how, missing > 0);
                        var there = Whole(fresh, part, f.Plane);
                        if (Good(f, there, guess, missing > 0 || cut, reach) && f.Like * f.Kept > best.Like * best.Kept + 0.02)
                        {
                            (best, at) = (f, there);
                            if (_keys.Count > 14) _keys.RemoveAt(_keys.Count / 2);
                            _keys.Add(fresh);
                        }
                    }
                    if (best.Like > 0.9 && best.Kept > 0.7) good = (part, at, n);
                }
            }
            quiet--;
            if (best.Like > 0)
            {
                var (now, thought) = (Centre(at), Centre(plane.Then(camera)));
                // How much farther than the picture as a whole it goes: something near goes faster than what is far.
                drift = missing == 0 && !apart ? ((drift.X + now.X - thought.X) / 2, (drift.Y + now.Y - thought.Y) / 2) : default;
                double most = 0.03 * _w;
                drift = (Math.Clamp(drift.X, -most, most), Math.Clamp(drift.Y, -most, most));
                (plane, _planes[i], _found[i]) = (at, at, true);
                (missing, cut) = (0, false);
            }
            else
            {
                missing++;
                drift = (drift.X * 0.9, drift.Y * 0.9);
                plane = guess;
            }
        }
    }

    // ------------------------------------------------------------------ one picture

    /// <summary>The keys that show it most like it is now: the oldest that is near enough first, as nothing has added up in it.</summary>
    private IEnumerable<Key> Nearest(Plane now, int most)
    {
        double area = Area(now);
        return _keys.OrderBy(k => Math.Abs(Math.Log(Math.Max(1, area) / Math.Max(1, k.Area))) is var off && off < 0.55 ? 0 : off).ThenBy(k => Math.Abs(k.Number - _mark)).Take(most).ToList();
    }

    private PlaneMatch.Found Find(Key key, Part part, Plane guess, PlaneMoves how, bool wide)
    {
        var from = Plane.Moved(key.X, key.Y).Then(key.From.Back()).Then(guess).Then(Plane.Moved(-part.X, -part.Y));
        var found = key.Match.Find(part.Grey, from, how, wide);
        // Nearly all of it outside, too little is left to tell a tilt.
        return how > PlaneMoves.Turns && Seen(found, Whole(key, part, found.Plane)) < 0.012 ? key.Match.Find(part.Grey, from, PlaneMoves.Turns, wide) : found;
    }

    /// <summary>How much of the picture it takes up there (its part that is inside), as a share.</summary>
    private double Seen(PlaneMatch.Found f, Plane at) => f.Inside > 0.5 ? 1 : f.Inside * Area(at) / (_w * (double)_h);

    /// <summary>From the marked picture to this one, from what was found between two parts.</summary>
    private static Plane Whole(Key key, Part part, Plane found) => key.From.Then(Plane.Moved(-key.X, -key.Y)).Then(found).Then(Plane.Moved(part.X, part.Y));

    private bool Good(PlaneMatch.Found f, Plane at, Plane guess, bool again, double reach)
    {
        if (!at.Real || _corners.Any(c => !at.Before(c.X, c.Y))) return false;
        if (again ? f.Like < 0.75 || f.Kept < 0.5 || f.Inside < 0.3 : f.Like < 0.6 || f.Kept < 0.33 || f.Inside < 0.22 && (f.Kept < 0.6 || Seen(f, at) < 0.006) || f.Like * f.Kept < 0.3) return false;
        var c = _corners.Select(p => at.At(p.X, p.Y)).ToArray();
        for (int i = 0; i < 4; i++)
        {
            var (a, b, d) = (c[i], c[(i + 1) % 4], c[(i + 2) % 4]);
            if ((b.X - a.X) * (d.Y - b.Y) - (b.Y - a.Y) * (d.X - b.X) <= 0) return false;
        }
        double grown = Area(at) / Math.Max(1, Area(guess));
        if (again ? grown is < 0.3 or > 3.3 : grown is < 0.6 or > 1.7) return false;
        var (now, thought) = (Centre(at), Centre(guess));
        return Math.Abs(now.X - thought.X) < reach * _w + 12 && Math.Abs(now.Y - thought.Y) < reach * _w + 12;
    }

    private (double X, double Y) Centre(Plane p) => p.At(_corners.Average(c => c.X), _corners.Average(c => c.Y));

    private double Area(Plane p)
    {
        var c = _corners.Select(q => p.At(q.X, q.Y)).ToArray();
        return Math.Abs(Enumerable.Range(0, 4).Sum(i => c[i].X * c[(i + 1) % 4].Y - c[(i + 1) % 4].X * c[i].Y)) / 2;
    }

    /// <summary>The marked corners moved away from their middle.</summary>
    private (double X, double Y)[] Grown(double k)
    {
        double cx = _corners.Average(c => c.X), cy = _corners.Average(c => c.Y);
        return _corners.Select(c => (cx + (c.X - cx) * k, cy + (c.Y - cy) * k)).ToArray();
    }

    /// <summary>The share of the surface (or of a larger area round it) that lies inside a picture.</summary>
    private double Inside(Plane p, double grown)
    {
        var c = Grown(grown);
        int inside = 0;
        const int n = 12;
        for (int j = 0; j < n; j++)
            for (int i = 0; i < n; i++)
            {
                double u = (i + 0.5) / n, v = (j + 0.5) / n;
                double x = (c[0].X * (1 - u) + c[1].X * u) * (1 - v) + (c[3].X * (1 - u) + c[2].X * u) * v, y = (c[0].Y * (1 - u) + c[1].Y * u) * (1 - v) + (c[3].Y * (1 - u) + c[2].Y * u) * v;
                if (!p.Before(x, y)) continue;
                var (a, b) = p.At(x, y);
                if (a >= 0 && b >= 0 && a <= _w && b <= _h) inside++;
            }
        return inside / (double)(n * n);
    }

    /// <summary>The part of a picture that the surface is thought to be in, with room round it; null when too little of it is inside.</summary>
    private Part? PartOf(Picture picture, Plane guess, double room)
    {
        var c = Grown(_held).Where(p => guess.Before(p.X, p.Y)).Select(p => guess.At(p.X, p.Y)).ToArray();
        if (c.Length < 4) return null;
        room += 8 + 0.06 * Math.Max(c.Max(p => p.X) - c.Min(p => p.X), c.Max(p => p.Y) - c.Min(p => p.Y));
        int x0 = (int)Math.Clamp(Math.Floor(c.Min(p => p.X) - room), 0, _w), y0 = (int)Math.Clamp(Math.Floor(c.Min(p => p.Y) - room), 0, _h);
        int x1 = (int)Math.Clamp(Math.Ceiling(c.Max(p => p.X) + room), 0, _w), y1 = (int)Math.Clamp(Math.Ceiling(c.Max(p => p.Y) + room), 0, _h);
        if (x1 - x0 < 16 || y1 - y0 < 16) return null;
        int w = x1 - x0, h = y1 - y0;
        var light = new float[w * h];
        var from = picture.Data;
        for (int y = 0; y < h; y++)
        {
            int o = (y0 + y) * _w + x0, row = y * w;
            if (picture.Grey) for (int x = 0; x < w; x++) light[row + x] = from[o + x];
            else for (int x = 0, q = o * 4; x < w; x++, q += 4) light[row + x] = from[q] * 0.114f + from[q + 1] * 0.587f + from[q + 2] * 0.299f;
        }
        return new Part(GreyPicture.Of(light, w, h), x0, y0);
    }

    private Key? KeyOf(Part part, Plane at, int number)
    {
        var c = Grown(_held).Select(p => at.At(p.X, p.Y)).Select(p => (X: p.X - part.X, Y: p.Y - part.Y)).ToArray();
        bool Within(double x, double y)
        {
            for (int i = 0; i < 4; i++) { var (a, b) = (c[i], c[(i + 1) % 4]); if ((b.X - a.X) * (y - a.Y) - (b.Y - a.Y) * (x - a.X) < 0) return false; }
            return true;
        }
        return PlaneMatch.Of(part.Grey, Within, 3500) is { } match ? new Key(match, part.X, part.Y, at, Area(at), number) : null;
    }

    // ------------------------------------------------------------------ the camera

    private Plane Camera(int from, int to) => _moves.Between(from, to).In(_w, _h);

    /// <summary>True when another shot starts between two pictures.</summary>
    private bool Apart(int a, int b)
    {
        for (int i = Math.Min(a, b) + 1; i <= Math.Max(a, b); i++) if (_moves.Cut[Math.Clamp(i - _moves.First, 0, _moves.Count - 1)]) return true;
        return false;
    }

    // ------------------------------------------------------------------ what comes of it

    private SurfaceWay Made((byte, byte, byte) ground)
    {
        int count = _last - _first + 1;
        var how = new SurfaceWay.State[count];
        var places = new (double X, double Y)[count][];
        var inside = new double[count];
        for (int i = 0; i < count; i++)
        {
            places[i] = _corners.Select(c => _planes[i].At(c.X, c.Y)).ToArray();
            inside[i] = Inside(_planes[i], 1);
            how[i] = !_found[i] ? SurfaceWay.State.Lost : inside[i] <= 0 ? SurfaceWay.State.Outside : SurfaceWay.State.Found;
        }
        int near = Math.Max(2, (int)(_rate * 0.35)), edge = (int)Math.Round(_rate);
        for (int a = 0; a < count; a++)
        {
            if (_found[a]) continue;
            int b = a;
            while (b + 1 < count && !_found[b + 1]) b++;
            // From which side it was carried here: away from the marked picture.
            bool forward = _first + a > _mark;
            int found = forward ? b + 1 : a - 1;
            bool again = found >= 0 && found < count;
            // Where it was found again, it was a little beside where the camera's movement had taken it.
            var off = new (double X, double Y)[4];
            if (again)
            {
                int side = forward ? b : a;
                var carried = Apart(_first + side, _first + found) ? Plane.Same : Camera(_first + side, _first + found);
                for (int k = 0; k < 4; k++) { var (x, y) = carried.At(places[side][k].X, places[side][k].Y); off[k] = (places[found][k].X - x, places[found][k].Y - y); }
            }
            bool brief = again && b - a + 1 <= near && !Apart(_first + Math.Max(0, a - 1), _first + Math.Min(count - 1, b + 1));
            for (int i = a; i <= b; i++)
            {
                int since = forward ? i - a : b - i, until = again ? forward ? b - i : i - a : int.MaxValue;
                if (brief) { double k = (since + 1.0) / (b - a + 2); Move(i, k); how[i] = SurfaceWay.State.Carried; continue; }
                if (again && until < edge) { Move(i, 1); inside[i] = Share(places[i]); }
                if (inside[i] <= 0) how[i] = SurfaceWay.State.Outside;
            }
            if (!brief)
            {
                // At the picture's edge too little of it is left to be found, but the camera's movement still tells where it is.
                for (int i = forward ? a : b, n = 0; i >= a && i <= b && n < edge && inside[i] < 0.42 && !Apart(_first + Math.Max(0, i - 1), _first + i); i += forward ? 1 : -1, n++) if (inside[i] > 0) how[i] = SurfaceWay.State.Carried;
                if (again) for (int i = forward ? b : a, n = 0; i >= a && i <= b && n < edge && inside[i] < 0.42 && !Apart(_first + i, _first + Math.Min(count - 1, i + 1)); i += forward ? -1 : 1, n++) if (inside[i] > 0) how[i] = SurfaceWay.State.Carried;
            }
            a = b;

            void Move(int i, double k) { for (int c = 0; c < 4; c++) places[i][c] = (places[i][c].X + off[c].X * k, places[i][c].Y + off[c].Y * k); }
        }
        var flat = new float[count * 8];
        for (int i = 0; i < count; i++)
            for (int k = 0; k < 4; k++) (flat[i * 8 + k * 2], flat[i * 8 + k * 2 + 1]) = ((float)((places[i][k].X - _w / 2.0) / _w), (float)((places[i][k].Y - _h / 2.0) / _w));
        return new SurfaceWay { First = _first, Places = flat, How = how, Shape = _how == PlaneMoves.Turns ? Side(0, 1) / Math.Max(1e-6, Side(1, 2)) : ShapeOf(_corners, _w, _h), Held = _held, Ground = ground };

        double Side(int a, int b) => Math.Sqrt(Math.Pow(_corners[a].X - _corners[b].X, 2) + Math.Pow(_corners[a].Y - _corners[b].Y, 2));
        double Share((double X, double Y)[] c) => Plane.Of(_corners, c) is { } p ? Inside(p, 1) : 0;
    }

    /// <summary>
    /// How wide a flat rectangle is for its height, from its four corners in a picture. How strongly its sides run together
    /// tells how it is turned to the camera, and with it how much of its width or height is foreshortened.
    /// </summary>
    internal static double ShapeOf(IReadOnlyList<(double X, double Y)> corners, int w, int h)
    {
        // From the middle of the picture, in widths.
        var c = corners.Select(p => (X: (p.X - w / 2.0) / w, Y: (p.Y - h / 2.0) / w)).ToArray();
        if (Plane.Of(new[] { (0.0, 0.0), (1.0, 0.0), (1.0, 1.0), (0.0, 1.0) }, c) is not { } m) return 1;
        // Across and down on the surface stand square to each other: that tells how far the camera's lens draws near.
        double bend = m.G * m.H, far = Math.Abs(bend) > 0.004 ? -(m.A * m.B + m.D * m.E) / bend : 0;
        double lens = far is > 0.2 and < 16 ? far : 0.9 * 0.9;
        double Long(double x, double y, double z) => Math.Sqrt((x * x + y * y) / lens + z * z);
        return Math.Clamp(Long(m.A, m.D, m.G) / Math.Max(1e-9, Long(m.B, m.E, m.H)), 0.02, 50);
    }

    /// <summary>The middle colour of the surface where it is marked.</summary>
    private (byte R, byte G, byte B) Middle(byte[] px)
    {
        double r = 0, g = 0, b = 0;
        int n = 0;
        for (int j = 0; j < 40; j++)
            for (int i = 0; i < 40; i++)
            {
                double u = (i + 0.5) / 40, v = (j + 0.5) / 40;
                int x = (int)((_corners[0].X * (1 - u) + _corners[1].X * u) * (1 - v) + (_corners[3].X * (1 - u) + _corners[2].X * u) * v), y = (int)((_corners[0].Y * (1 - u) + _corners[1].Y * u) * (1 - v) + (_corners[3].Y * (1 - u) + _corners[2].Y * u) * v);
                if (x < 0 || y < 0 || x >= _w || y >= _h) continue;
                int o = (y * _w + x) * 4;
                b += px[o]; g += px[o + 1]; r += px[o + 2]; n++;
            }
        return n == 0 ? ((byte)128, (byte)128, (byte)128) : ((byte)Math.Round(r / n), (byte)Math.Round(g / n), (byte)Math.Round(b / n));
    }

    // ------------------------------------------------------------------ pictures

    /// <summary>The pictures from one number to another; where one is missing, the one before it is still shown.</summary>
    private IEnumerable<Picture> Forward(int from, int to, CancellationToken ct)
    {
        using var reader = new ClipReader(_path, _width);
        (_w, _h) = (reader.Width, reader.Height);
        reader.Seek(Math.Max(0, from - 0.5) / reader.Rate);
        byte[]? shown = null;
        int next = from;
        while (reader.Next() is { } read)
        {
            ct.ThrowIfCancellationRequested();
            int number = (int)Math.Round(read.At * reader.Rate);
            if (number > from) for (; next < number && next <= to; next++) yield return new Picture(next, shown ?? read.Pixels, false);
            if (next > to) yield break;
            shown = read.Pixels;
        }
        if (shown is not null) for (; next <= to; next++) yield return new Picture(next, shown, false);
    }

    /// <summary>The pictures from one number back to an earlier one, read in runs; only their greys are kept.</summary>
    private IEnumerable<Picture> Backward(int from, int to, CancellationToken ct)
    {
        for (int end = from; end >= to; end -= Run)
        {
            var run = new List<Picture>();
            foreach (var p in Forward(Math.Max(to, end - Run + 1), end, ct))
            {
                var grey = new byte[_w * _h];
                for (int i = 0, o = 0; i < grey.Length; i++, o += 4) grey[i] = (byte)(p.Data[o] * 0.114f + p.Data[o + 1] * 0.587f + p.Data[o + 2] * 0.299f + 0.5f);
                run.Add(new Picture(p.Number, grey, true));
            }
            for (int i = run.Count - 1; i >= 0; i--) yield return run[i];
        }
    }

    /// <summary>The next ones are read while the one before is worked on.</summary>
    private static IEnumerable<T> Ahead<T>(IEnumerable<T> of, int most)
    {
        using var queue = new BlockingCollection<T>(most);
        using var stop = new CancellationTokenSource();
        var token = stop.Token;
        var work = Task.Run(() =>
        {
            try { foreach (var one in of) queue.Add(one, token); }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            finally { queue.CompleteAdding(); }
        });
        bool whole = false;
        try
        {
            foreach (var one in queue.GetConsumingEnumerable()) yield return one;
            whole = true;
        }
        finally
        {
            stop.Cancel();
            if (!whole) work.Wait();
        }
        work.GetAwaiter().GetResult();
    }
}
