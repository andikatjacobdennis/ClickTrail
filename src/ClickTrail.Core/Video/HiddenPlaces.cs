using System.Globalization;
using ClickTrail.Core.Model;
using ClickTrail.Core.Privacy;
using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Core.Video;

/// <summary>Something on a recorded screen that should not be seen: what it is, how large, and where it is from its first moment to its last.</summary>
/// <param name="What">What it is, in words ("email address").</param>
/// <param name="Width">How wide it is, in the clip's pixels, with room round it.</param>
/// <param name="Height">How high it is.</param>
/// <param name="Way">Where its top left corner is: [x, y, seconds of the clip], one after another; straight in between.</param>
public sealed record HiddenPlace(string What, double Width, double Height, IReadOnlyList<double[]> Way)
{
    public double From => Way[0][2];
    public double To => Way[^1][2];
}

/// <summary>A place that is to be hidden whatever stands in it: a password box, or an area blacked out in a step's screenshot.</summary>
/// <param name="At">When it is known to be there, in seconds of the clip.</param>
/// <param name="Area">Where, in the clip's pixels.</param>
/// <param name="What">What it is, in words.</param>
/// <param name="MaybeBlack">The clip may show it black already, as it does with the windows of blacked-out programs: then nothing is left to hide.</param>
public sealed record AskedPlace(double At, PixelRect Area, string What, bool MaybeBlack = false);

/// <summary>What is wanted from looking through a clip.</summary>
public sealed record WatchWish
{
    /// <summary>Read the text on the screen and find what should be hidden. Without it, only what changes in the picture is noted (quicker).</summary>
    public bool Hide { get; init; }
    /// <summary>Words of the author's own that are hidden too.</summary>
    public IReadOnlyList<string> Terms { get; init; } = Array.Empty<string>();
    /// <summary>Hide names of accounts too.</summary>
    public bool Accounts { get; init; } = true;
    /// <summary>Places that are hidden whatever stands in them.</summary>
    public IReadOnlyList<AskedPlace> Asked { get; init; } = Array.Empty<AskedPlace>();
    /// <summary>What reads the text; null for the one built into the computer.</summary>
    public ITextRecognizer? Reader { get; init; }
    /// <summary>Only from this second of the clip.</summary>
    public double From { get; init; }
    /// <summary>Only up to this second.</summary>
    public double To { get; init; } = double.MaxValue;
}

/// <summary>What was seen when a clip was looked through once.</summary>
/// <param name="Changes">When and where its picture changed, ten looks a second.</param>
/// <param name="Hidden">Places that should be hidden.</param>
/// <param name="Unread">Moments whose text could not be read, in seconds of the clip.</param>
/// <param name="Read">How many pictures were read.</param>
public sealed record WatchedClip(int Width, int Height, double Seconds, double Rate, IReadOnlyList<PictureChange> Changes, IReadOnlyList<HiddenPlace> Hidden, IReadOnlyList<double> Unread, int Read)
{
    /// <summary>Whether it was looked through for private text: its text was read, at least at some moments.</summary>
    public bool Looked => Read > 0 && Unread.Count < Read;
}

/// <summary>A part of a clip's picture, in shades of grey, whose text is read.</summary>
public sealed record PlaceReading(byte[] Shades, int Width, int Height, PixelRect Area, double At);

/// <summary>Turns colours into shades of grey.</summary>
public static class Shades
{
    /// <summary>The shades of a picture of blue, green, red and one more byte for each pixel.</summary>
    public static byte[] Of(byte[] pixels, int width, int height)
    {
        var values = new byte[width * height];
        for (int i = 0, k = 0; i < values.Length; i++, k += 4) values[i] = (byte)((29 * pixels[k] + 150 * pixels[k + 1] + 77 * pixels[k + 2]) >> 8);
        return values;
    }
}

/// <summary>A picture in shades of grey.</summary>
internal sealed class Shade
{
    public readonly byte[] Values;
    public readonly int Width, Height;
    public Shade(byte[] values, int width, int height) => (Values, Width, Height) = (values, width, height);

    /// <summary>The place is black, but for a few pixels (the pointer may be on it).</summary>
    public bool IsBlack(PixelRect place)
    {
        place = place.Intersect(new PixelRect(0, 0, Width, Height));
        int light = 0;
        for (int y = place.Y; y < place.Bottom; y++)
            foreach (byte v in Values.AsSpan(y * Width + place.X, place.Width)) if (v > 14) light++;
        return light <= place.Width * place.Height * 0.03;
    }

    private const int Cell = 16;

    /// <summary>
    /// The box round what differs clearly between two pictures, and how much of the picture that is (0 to 1); null when nothing does.
    /// The small differences that coding a video makes do not count, nor a line one pixel wide.
    /// </summary>
    /// <param name="parts">Filled with each part on its own, when they are apart from each other.</param>
    public static (PixelRect Box, double Share)? Difference(Shade a, Shade b, List<(PixelRect Box, double Share)>? parts = null)
    {
        var found = parts is null ? null : new List<(int Row, int Cell, PixelRect Box)>();
        int cells = (a.Width + Cell - 1) / Cell, changed = 0, all = 0;
        int left = int.MaxValue, top = int.MaxValue, right = -1, bottom = -1;
        Span<int> count = stackalloc int[cells], l = stackalloc int[cells], r = stackalloc int[cells], t = stackalloc int[cells], d = stackalloc int[cells];
        for (int row = 0; row < a.Height; row += Cell)
        {
            count.Clear();
            int end = Math.Min(a.Height, row + Cell);
            for (int y = row; y < end; y++)
            {
                var one = a.Values.AsSpan(y * a.Width, a.Width);
                var two = b.Values.AsSpan(y * a.Width, a.Width);
                if (one.SequenceEqual(two)) continue;
                for (int x = 0; x < one.Length; x++)
                {
                    int by = one[x] - two[x];
                    if (by is < 25 and > -25) continue;
                    int c = x / Cell;
                    if (count[c]++ == 0) (l[c], r[c], t[c], d[c]) = (x, x, y, y);
                    else { if (x < l[c]) l[c] = x; if (x > r[c]) r[c] = x; d[c] = y; }
                }
            }
            for (int c = 0; c < cells; c++)
            {
                all++;
                if (count[c] < 4 || r[c] == l[c] || d[c] == t[c]) continue;
                changed++;
                found?.Add((row / Cell, c, new PixelRect(l[c], t[c], r[c] - l[c] + 1, d[c] - t[c] + 1)));
                left = Math.Min(left, l[c]); right = Math.Max(right, r[c]); top = Math.Min(top, t[c]); bottom = Math.Max(bottom, d[c]);
            }
        }
        if (parts is not null && found is { Count: > 0 }) Apart(found, all, parts);
        return changed == 0 ? null : (new PixelRect(left, top, right - left + 1, bottom - top + 1), changed / (double)all);
    }

    /// <summary>Puts changed cells that lie next to each other (or nearly) together.</summary>
    private static void Apart(List<(int Row, int Cell, PixelRect Box)> found, int all, List<(PixelRect Box, double Share)> parts)
    {
        // Much has changed: what lies where no longer matters.
        if (found.Count > 600) { parts.Add((found.Select(f => f.Box).Aggregate((x, y) => x.Union(y)), found.Count / (double)all)); return; }
        var left = new List<(int Row, int Cell, PixelRect Box)>(found);
        while (left.Count > 0)
        {
            var group = new List<(int Row, int Cell, PixelRect Box)> { left[^1] };
            left.RemoveAt(left.Count - 1);
            for (int i = 0; i < group.Count; i++)
                for (int k = left.Count - 1; k >= 0; k--)
                    if (Math.Abs(left[k].Row - group[i].Row) <= 2 && Math.Abs(left[k].Cell - group[i].Cell) <= 2) { group.Add(left[k]); left.RemoveAt(k); }
            parts.Add((group.Select(f => f.Box).Aggregate((x, y) => x.Union(y)), group.Count / (double)all));
        }
    }
}

/// <summary>
/// Remembers what a place of a picture looks like by pairs of points, a dark and a light one next to each other, and finds it again in another
/// picture: where it was, or moved up, down or sideways, also when only a part of it shows (half typed, half scrolled away).
/// </summary>
internal sealed class PlaceMark
{
    private readonly record struct Pair(short X, short Y, short X2, short Y2, byte A, byte B);
    private readonly Pair[] _own, _near;
    private readonly int _x, _y;

    /// <summary>How much of it has to show for it to be there at all.</summary>
    private const double Some = 0.25;

    public PlaceMark(Shade picture, PixelRect area)
    {
        (_x, _y) = (area.X, area.Y);
        _own = Pairs(picture, area, 260, area);
        // What stands round it moves with it, and tells where it went when little of itself shows.
        _near = Pairs(picture, new PixelRect(area.X - 80, area.Y - Math.Max(50, area.Height), area.Width + 160, area.Height + 2 * Math.Max(50, area.Height)), 420, area);
    }

    /// <summary>True when there is nothing at the place to know it by (an empty area of one colour).</summary>
    public bool Blank => _own.Length < 6;

    private static Pair[] Pairs(Shade p, PixelRect area, int most, PixelRect origin)
    {
        int left = Math.Max(0, area.X), top = Math.Max(0, area.Y), right = Math.Min(p.Width - 3, area.Right), bottom = Math.Min(p.Height - 3, area.Bottom);
        var found = new List<(Pair Pair, int Contrast)>();
        for (int y = top; y < bottom; y++)
            for (int x = left; x < right; x++)
            {
                int here = p.Values[y * p.Width + x], beside = p.Values[y * p.Width + x + 2], below = p.Values[(y + 2) * p.Width + x];
                bool across = Math.Abs(here - beside) >= Math.Abs(here - below);
                int by = across ? Math.Abs(here - beside) : Math.Abs(here - below);
                if (by < 40) continue;
                found.Add((new Pair((short)(x - origin.X), (short)(y - origin.Y), (short)(x - origin.X + (across ? 2 : 0)), (short)(y - origin.Y + (across ? 0 : 2)), (byte)here, (byte)(across ? beside : below)), by));
            }
        // Evenly from all of the place, in a mixed order, so that the first few tell nearly as much as all of them.
        var some = found.Count <= most ? found : Enumerable.Range(0, most).Select(i => found[(int)((long)i * found.Count / most)]).ToList();
        uint seed = 7;
        return some.Select(f => (f.Pair, Key: seed = seed * 1664525 + 1013904223)).OrderBy(f => f.Key).Select(f => f.Pair).ToArray();
    }

    /// <summary>
    /// How much of the place is seen at another, 0 to 1. Each pair of points may differ less (or more) than it did, as long as most pairs do so alike: a window that is darkened
    /// or fades in shows the same thing.
    /// </summary>
    private static double Share(Pair[] pairs, Shade p, int x, int y, int most = int.MaxValue)
    {
        int n = Math.Min(pairs.Length, most);
        if (n == 0) return 0;
        Span<int> alike = stackalloc int[24];
        alike.Clear();
        for (int i = 0; i < n; i++)
        {
            var q = pairs[i];
            int ax = x + q.X, ay = y + q.Y, bx = x + q.X2, by = y + q.Y2;
            if ((uint)ax >= (uint)p.Width || (uint)ay >= (uint)p.Height || (uint)bx >= (uint)p.Width || (uint)by >= (uint)p.Height) continue;
            int now = p.Values[by * p.Width + bx] - p.Values[ay * p.Width + ax];
            int tenths = now * 10 / (q.B - q.A);
            if (tenths is >= 2 and < 22) alike[tenths]++;
        }
        int same = 0;
        for (int k = 2; k < 22; k++) same = Math.Max(same, alike[k - 1] + alike[k] + alike[k + 1]);
        return same / (double)n;
    }

    /// <summary>Where the place is in another picture; null when it is not there.</summary>
    /// <param name="next">The other picture.</param>
    /// <param name="last">Where it was in the picture just before or after.</param>
    /// <param name="speed">How far it moved last.</param>
    public (int X, int Y)? Find(Shade next, (int X, int Y) last, (int X, int Y) speed)
    {
        double here = Share(_own, next, last.X, last.Y);
        if (here >= 0.97) return last;
        var best = (X: last.X, Y: last.Y);
        double most = 0.5 * here + 0.5 * Share(_near, next, last.X, last.Y);
        // A slow move is a pixel or two: upright strokes hardly tell it, so the best of the near places counts.
        for (int by = 1; by <= 3; by++) { Try(last.X, last.Y - by); Try(last.X, last.Y + by); Try(last.X - by, last.Y); Try(last.X + by, last.Y); }
        if (most >= 0.85) return best;
        void Try(int x, int y)
        {
            if (0.5 * Share(_own, next, x, y, 24) + 0.5 * Share(_near, next, x, y, 32) < 0.3) return;
            double all = 0.5 * Share(_own, next, x, y) + 0.5 * Share(_near, next, x, y);
            if (all > most + 0.02) (most, best) = (all, (x, y));
        }
        if (speed != (0, 0)) Try(last.X + speed.X, last.Y + speed.Y);
        if (most < 0.8)
            for (int by = 4; by < next.Height && most < 0.9; by++) { Try(last.X, last.Y - by); Try(last.X, last.Y + by); }
        if (most < 0.55)
            for (int by = 4; by < next.Width && most < 0.9; by++) { Try(last.X - by, last.Y); Try(last.X + by, last.Y); }
        if (best != last && most >= 0.5 && Share(_own, next, best.X, best.Y) >= Some) return best;
        return here >= Some ? last : null;
    }
}

/// <summary>
/// Looks through the pictures of a clip in order: notes what changes, reads the text where it changed, finds what should be hidden by the same rules
/// as in screenshots, and follows each place from picture to picture for as long as it is seen.
/// </summary>
public sealed class PlaceFinder
{
    private sealed class Followed
    {
        public required string What;
        public int Width, Height;
        public required PlaceMark Mark;
        public required List<(int Number, int X, int Y)> Way;
        public (int X, int Y) Speed;
        public bool Gone;
        /// <summary>It is hidden where it is and stays for as long as the picture there does (nothing at the place to know it by).</summary>
        public bool Blank;
    }

    private readonly int _width, _height;
    private readonly double _rate;
    private readonly Func<PlaceReading, CancellationToken, Task<IReadOnlyList<OcrLine>?>>? _read;
    private readonly IReadOnlyList<string> _terms;
    private readonly bool _accounts;
    private readonly List<AskedPlace> _asked;
    private readonly List<Followed> _places = new();
    private readonly List<(Shade Picture, int From, int To)> _before = new();
    private long _kept;
    private readonly List<PictureChange> _changes = new();
    private readonly List<double> _unread = new();
    private Shade? _last, _look;
    private double _lookAt = double.MinValue, _changedAt = double.MinValue, _readAt = double.MinValue;
    private PixelRect _dirty;
    private int _reads;

    /// <summary>How much earlier a cover starts and how much longer it stays than what it hides, in seconds.</summary>
    public const double Margin = 0.25;
    private const double Looks = 0.1;
    /// <summary>The text is read this long after the picture came to rest, and at least this often while it goes on changing.</summary>
    private const double Rest = 0.12, Often = 0.4;
    private const long MostKept = 260L * 1024 * 1024;

    /// <param name="read">Reads the text of a part of a picture (places in the whole picture's pixels); null when it cannot be read. Null here to note changes only.</param>
    public PlaceFinder(int width, int height, double rate, Func<PlaceReading, CancellationToken, Task<IReadOnlyList<OcrLine>?>>? read = null, IReadOnlyList<string>? terms = null, IEnumerable<AskedPlace>? asked = null, bool accounts = true)
    {
        (_width, _height, _rate, _read, _terms, _accounts) = (width, height, rate, read, terms ?? Array.Empty<string>(), accounts);
        _asked = (asked ?? Array.Empty<AskedPlace>()).OrderBy(a => a.At).ToList();
    }

    public IReadOnlyList<PictureChange> Changes => _changes;
    public IReadOnlyList<double> Unread => _unread;
    public int Reads => _reads;

    /// <summary>The next picture of the clip in shades of grey (see <see cref="Shades"/>) and its number.</summary>
    public async Task AddAsync(byte[] shades, int number, CancellationToken ct = default)
    {
        double at = number / _rate;
        var now = new Shade(shades, _width, _height);
        bool first = _last is null;
        var moved = first ? null : Shade.Difference(_last!, now);
        if (moved is null && !first && _read is not null) now = _last!;   // the same picture: one is kept for both

        // What changed since the look before, ten times a second.
        if (_look is null) (_look, _lookAt) = (now, at);
        else if (at - _lookAt >= Looks - 0.25 / _rate)
        {
            var parts = new List<(PixelRect Box, double Share)>();
            Shade.Difference(_look, now, parts);
            foreach (var (box, share) in parts) _changes.Add(new PictureChange(at, share, new ViewRect(box.X / (double)_width, box.Y / (double)_height, box.Width / (double)_width, box.Height / (double)_height)));
            (_look, _lookAt) = (now, at);
        }
        _last = now;
        if (_read is null) return;

        if (first) { _dirty = new PixelRect(0, 0, _width, _height); _changedAt = double.MinValue; }
        else if (moved is var (where, _))
        {
            _dirty = _dirty.IsEmpty ? where : _dirty.Union(where);
            _changedAt = at;
        }
        foreach (var p in _places) if (!p.Gone) Go(p, now, number, moved is not null);
        while (_asked.Count > 0 && _asked[0].At <= at + 0.5 / _rate)
        {
            if (!_asked[0].MaybeBlack || !now.IsBlack(_asked[0].Area)) Start(_asked[0].Area, _asked[0].What, now, number);
            _asked.RemoveAt(0);
        }
        if (!_dirty.IsEmpty && (at - _changedAt >= Rest || at - _readAt >= Often))
        {
            // Whole lines are read: what was typed last may only mean something with what stands before it.
            int room = 24;
            var strip = new PixelRect(0, Math.Max(0, _dirty.Y - room), _width, 0);
            strip = strip with { Height = Math.Min(_height, _dirty.Bottom + room) - strip.Y };
            (_dirty, _readAt) = (default, at);
            ct.ThrowIfCancellationRequested();
            _reads++;
            if (await _read(new PlaceReading(shades, _width, _height, strip, at), ct).ConfigureAwait(false) is not { } lines) _unread.Add(Math.Round(at, 2));
            else
                foreach (var (kind, area, _) in PrivacyScanner.FindInLines(lines, _terms, _accounts))
                    Start(area, SensitiveText.Describe(kind), now, number);
        }
        if (_before.Count > 0 && ReferenceEquals(_before[^1].Picture, now)) _before[^1] = (now, _before[^1].From, number);
        else
        {
            _before.Add((now, number, number));
            _kept += now.Values.Length;
            while (_kept > MostKept && _before.Count > 2) { _kept -= _before[0].Picture.Values.Length; _before.RemoveAt(0); }
        }
    }

    private static void Go(Followed p, Shade now, int number, bool changed)
    {
        var (_, x, y) = p.Way[^1];
        var at = !changed ? (x, y) : p.Blank ? (x, y) : p.Mark.Find(now, (x, y), p.Speed);
        if (at is not { } found) { p.Gone = true; return; }
        p.Speed = (found.X - x, found.Y - y);
        p.Way.Add((number, found.X, found.Y));
    }

    private void Start(PixelRect area, string what, Shade now, int number)
    {
        // Room round it: what is read hugs the letters.
        int pad = Math.Max(3, area.Height / 8);
        int left = Math.Max(0, area.X - pad), top = Math.Max(0, area.Y - pad);
        area = new PixelRect(left, top, Math.Min(_width, area.Right + pad) - left, Math.Min(_height, area.Bottom + pad) - top);
        if (area.Width < 4 || area.Height < 4) return;
        foreach (var p in _places)
        {
            if (p.Gone) continue;
            var (_, x, y) = p.Way[^1];
            // It is hidden already, by a place that is as large.
            if (area.X >= x - 6 && area.Y >= y - 6 && area.Right <= x + p.Width + 6 && area.Bottom <= y + p.Height + 6) return;
        }
        var mark = new PlaceMark(now, area);
        var way = new List<(int, int, int)> { (number, area.X, area.Y) };
        var place = new Followed { What = what, Width = area.Width, Height = area.Height, Mark = mark, Way = way, Blank = mark.Blank };
        if (!mark.Blank)
        {
            // Back through the pictures before, to where it was first seen.
            (int X, int Y) last = (area.X, area.Y), speed = (0, 0);
            var earlier = new List<(int, int, int)>();
            for (int k = _before.Count - 1; k >= 0; k--)
            {
                var (picture, from, to) = _before[k];
                if (ReferenceEquals(picture, now)) { for (int n = to; n >= from; n--) earlier.Add((n, last.X, last.Y)); continue; }
                if (mark.Find(picture, last, speed) is not { } found) break;
                (speed, last) = ((found.X - last.X, found.Y - last.Y), found);
                for (int n = to; n >= from; n--) earlier.Add((n, last.X, last.Y));
            }
            earlier.Reverse();
            way.InsertRange(0, earlier.Where(e => e.Item1 < number));
        }
        _places.Add(place);
    }

    /// <summary>The places found, each with its way and a little time before and after it.</summary>
    public IReadOnlyList<HiddenPlace> Finish()
    {
        // A place that lies in another one for all of its time is hidden with it.
        bool Within(Followed a, Followed b)
        {
            if (ReferenceEquals(a, b) || a.Way[0].Number < b.Way[0].Number || a.Way[^1].Number > b.Way[^1].Number) return false;
            int k = 0;
            foreach (var (n, x, y) in a.Way)
            {
                while (k + 1 < b.Way.Count && b.Way[k + 1].Number <= n) k++;
                var (_, bx, by) = b.Way[k];
                if (x < bx - 3 || y < by - 3 || x + a.Width > bx + b.Width + 3 || y + a.Height > by + b.Height + 3) return false;
            }
            return a.Width * a.Height < b.Width * b.Height || _places.IndexOf(a) > _places.IndexOf(b);
        }
        var left = _places.Where(a => !_places.Any(b => Within(a, b))).OrderBy(p => p.Way[0].Number).ToList();
        // One that is lost for a moment (a window opens, a picture fades) and seen again in the same place is one.
        for (int i = 0; i < left.Count; i++)
            for (int k = i + 1; k < left.Count; k++)
            {
                var (a, b) = (left[i], left[k]);
                if (a.What != b.What || Math.Abs(a.Width - b.Width) > 14 || Math.Abs(a.Height - b.Height) > 14 || b.Way[0].Number > a.Way[^1].Number + (0.7 * _rate)) continue;
                int at = a.Way.FindLastIndex(w => w.Number <= b.Way[0].Number);
                if (at < 0 || Math.Abs(a.Way[at].X - b.Way[0].X) > 8 || Math.Abs(a.Way[at].Y - b.Way[0].Y) > 8) continue;
                (a.Width, a.Height) = (Math.Max(a.Width, b.Width), Math.Max(a.Height, b.Height));
                a.Way.AddRange(b.Way.Where(w => w.Number > a.Way[^1].Number));
                left.RemoveAt(k--);
            }
        return left.Select(p =>
        {
            var way = Simple(p.Way.Select(w => new[] { w.X, w.Y, w.Number / _rate }).ToList());
            way.Insert(0, new[] { way[0][0], way[0][1], Math.Max(0, way[0][2] - Margin) });
            way.Add(new[] { way[^1][0], way[^1][1], way[^1][2] + 1 / _rate + Margin });
            foreach (var w in way) w[2] = Math.Round(w[2], 3);
            return new HiddenPlace(p.What, p.Width, p.Height, way);
        }).OrderBy(p => p.From).ToList();
    }

    /// <summary>A way with only the points it needs: every other lies within a pixel of the straight line between them.</summary>
    internal static List<double[]> Simple(IReadOnlyList<double[]> way)
    {
        if (way.Count <= 2) return way.Select(w => (double[])w.Clone()).ToList();
        var keep = new bool[way.Count];
        keep[0] = keep[^1] = true;
        var open = new Stack<(int, int)>();
        open.Push((0, way.Count - 1));
        while (open.Count > 0)
        {
            var (a, b) = open.Pop();
            double far = 0.75;
            int at = -1;
            for (int i = a + 1; i < b; i++)
            {
                double share = (way[i][2] - way[a][2]) / Math.Max(1e-9, way[b][2] - way[a][2]);
                double off = Math.Max(Math.Abs(way[a][0] + (way[b][0] - way[a][0]) * share - way[i][0]), Math.Abs(way[a][1] + (way[b][1] - way[a][1]) * share - way[i][1]));
                if (off > far) (far, at) = (off, i);
            }
            if (at < 0) continue;
            keep[at] = true;
            open.Push((a, at));
            open.Push((at, b));
        }
        return way.Where((_, i) => keep[i]).Select(w => (double[])w.Clone()).ToList();
    }
}

/// <summary>Finds the areas that were blacked out in a screenshot.</summary>
public static class BlackAreas
{
    /// <summary>The largest solid black boxes of a picture, at most <paramref name="most"/>, in its own pixels.</summary>
    public static IReadOnlyList<PixelRect> Find(byte[] pixels, int width, int height, int most)
    {
        var black = new bool[width * height];
        for (int i = 0, k = 0; i < black.Length; i++, k += 4) black[i] = pixels[k] == 0 && pixels[k + 1] == 0 && pixels[k + 2] == 0;
        var found = new List<PixelRect>();
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                if (!black[y * width + x]) continue;
                int right = x;
                while (right < width && black[y * width + right]) right++;
                int bottom = y + 1;
                bool Row(int at) { for (int i = x; i < right; i++) if (!black[at * width + i]) return false; return true; }
                while (bottom < height && Row(bottom)) bottom++;
                for (int v = y; v < bottom; v++) Array.Clear(black, v * width + x, right - x);
                if (right - x >= 12 && bottom - y >= 8) found.Add(new PixelRect(x, y, right - x, bottom - y));
                x = right;
            }
        return found.OrderByDescending(r => (long)r.Width * r.Height).Take(most).ToList();
    }
}

/// <summary>Turns places of a recording into covers on the scenes that show it.</summary>
public static class HiddenCovers
{
    /// <summary>The covers for a stretch of a recording, on the clock of the scene that shows it.</summary>
    public static IEnumerable<Overlay> For(IEnumerable<HiddenPlace> places, double from, double to, bool blur = false)
    {
        foreach (var p in places)
        {
            if (p.To <= from || p.From >= to) continue;
            var way = new List<double[]> { At(p.Way, Math.Max(from, p.From)) };
            way.AddRange(p.Way.Where(w => w[2] > way[0][2] + 1e-4 && w[2] < Math.Min(to, p.To) - 1e-4));
            way.Add(At(p.Way, Math.Min(to, p.To)));
            way = way.Select(w => new[] { Math.Round(w[0], 1), Math.Round(w[1], 1), Math.Round(w[2] - from, 3) }).ToList();
            bool still = way.All(w => Math.Abs(w[0] - way[0][0]) < 0.6 && Math.Abs(w[1] - way[0][1]) < 0.6);
            yield return new Overlay
            {
                Type = blur ? OverlayType.Blur : OverlayType.Cover, X = way[0][0], Y = way[0][1], Width = p.Width, Height = p.Height,
                Start = Math.Max(0, way[0][2]), End = p.To >= to - 1e-3 ? null : way[^1][2], Points = still ? null : way,
            };
        }
    }

    private static double[] At(IReadOnlyList<double[]> way, double at)
    {
        int k = 1;
        while (k < way.Count - 1 && way[k][2] < at) k++;
        var (a, b) = (way[k - 1], way[k]);
        double share = b[2] > a[2] ? Math.Clamp((at - a[2]) / (b[2] - a[2]), 0, 1) : 1;
        return new[] { a[0] + (b[0] - a[0]) * share, a[1] + (b[1] - a[1]) * share, at };
    }

    /// <summary>What was found, in words: how many of each kind.</summary>
    public static string Told(IReadOnlyCollection<HiddenPlace> places) => string.Join(", ", places.GroupBy(p => p.What).OrderByDescending(g => g.Count())
        .Select(g => g.Count() == 1 ? T(g.Key) : g.Count().ToString(CultureInfo.InvariantCulture) + " × " + T(g.Key)));
}
