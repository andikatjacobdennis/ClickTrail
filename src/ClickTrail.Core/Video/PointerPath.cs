using System.Globalization;

namespace ClickTrail.Core.Video;

/// <summary>What a recorded pointer looks like when it is drawn.</summary>
public enum PointerSkin { Recorded, Arrow, Hand, Cross, Beam, Pen }

/// <summary>How the pointer of a recorded screen is drawn. Every setting can be left out.</summary>
public sealed class PointerStyle
{
    /// <summary>How large it is: 1 as it is on a screen, up to 6 (1.6 when left out).</summary>
    public double? Size { get; set; }
    /// <summary>What it looks like: "recorded" (what it was at each moment), "arrow", "hand", "cross", "beam" or "pen".</summary>
    public PointerSkin? Look { get; set; }
    /// <summary>Its colour (white when left out). Its edge is dark or light, whichever shows better.</summary>
    public string? Color { get; set; }
    /// <summary>true does not draw the pointer. Presses still show, unless "rings" is off.</summary>
    public bool? Hidden { get; set; }
    /// <summary>The pointer fades away once it has rested for this many seconds, and is back as it moves (left out: it stays).</summary>
    public double? HideAfter { get; set; }
    /// <summary>true hides it while text is typed (the recording's "typing").</summary>
    public bool? HideTyping { get; set; }
    /// <summary>A soft disc behind it: a colour, or "accent" for the brand's.</summary>
    public string? Highlight { get; set; }
    /// <summary>Rings show each press, and a dot shows that a button is held (true when left out).</summary>
    public bool? Rings { get; set; }
    /// <summary>How much its way is smoothed: 0 as it was recorded, to 1 (0.5 when left out). At every press it is exactly where it was.</summary>
    public double? Smooth { get; set; }

    public const double UsualSize = 1.6, UsualSmooth = 0.5;

    /// <summary>A scene's settings over the video's: what neither gives is left out.</summary>
    public static PointerStyle Of(PointerStyle? own, PointerStyle? video) => new()
    {
        Size = own?.Size ?? video?.Size, Look = own?.Look ?? video?.Look, Color = own?.Color ?? video?.Color, Hidden = own?.Hidden ?? video?.Hidden,
        HideAfter = own?.HideAfter ?? video?.HideAfter, HideTyping = own?.HideTyping ?? video?.HideTyping, Highlight = own?.Highlight ?? video?.Highlight,
        Rings = own?.Rings ?? video?.Rings, Smooth = own?.Smooth ?? video?.Smooth,
    };

    internal static IEnumerable<string> Problems(PointerStyle? p)
    {
        if (p is null) yield break;
        if (p.Size is { } size && !(size is >= 0.5 and <= 6)) yield return "\"size\" must be 0.5 to 6 (1 as it is on a screen).";
        if (p.HideAfter is { } after && !(after is >= 0.2 and <= 60)) yield return "\"hideAfter\" must be 0.2 to 60 seconds.";
        if (p.Smooth is { } smooth && !(smooth is >= 0 and <= 1)) yield return "\"smooth\" must be 0 to 1.";
        if (p.Color is { } colour && Colour.Parse(colour) is null) yield return $"\"{colour}\" is not a colour like \"#FFFFFF\".";
        if (p.Highlight is { } disc && !disc.Equals("accent", StringComparison.OrdinalIgnoreCase) && Colour.Parse(disc) is null) yield return "\"highlight\" must be a colour like \"#F5C23D\", or \"accent\".";
    }
}

/// <summary>
/// The way of a recorded pointer, made calm. Two things are done to the recorded way, and nothing else:
/// a rest whose place trembles by a pixel or two becomes one place; and every place is the mean of the places the pointer was at a
/// moment before and a moment after, the nearest counting most. That stretch of time is the same before and after, so the drawn pointer
/// is neither early nor late, and it is never at a place it was not near within <see cref="Reach"/> seconds. Towards a press the stretch
/// shrinks to nothing, so at each press (and as a held button is let go) the pointer is exactly where it was.
/// </summary>
public sealed class PointerPath
{
    /// <summary>Places a second.</summary>
    private const int Rate = 120;
    /// <summary>The longest stretch that is looked at before and after a moment, at smooth 1.</summary>
    public const double MostReach = 0.3;
    /// <summary>How long before and after a press the smoothing fades out and in.</summary>
    private const double Settle = 0.28;

    private readonly float[] _x, _y;
    /// <summary>For each moment: how long the pointer has rested so far, in seconds (0 while it moves).</summary>
    private readonly float[] _rested;

    /// <summary>The longest stretch before and after a moment that its place is made from, in seconds.</summary>
    public double Reach { get; }
    public PointerTrack Track { get; }

    /// <param name="track">The recorded way.</param>
    /// <param name="smooth">0 leaves it as it was recorded, 1 is the calmest.</param>
    public PointerPath(PointerTrack track, double smooth = PointerStyle.UsualSmooth)
    {
        Track = track;
        smooth = Math.Clamp(smooth, 0, 1);
        Reach = smooth * MostReach;
        double end = Math.Max(track.Path.Count > 0 ? track.Path[^1][0] : 0, track.Presses.Count > 0 ? track.Presses.Max(p => p.Until ?? p.At) : 0);
        int n = (int)Math.Min(12L * 3600 * Rate, (long)Math.Ceiling(end * Rate) + 2);
        var (rx, ry) = Straight(track, n);
        double tremble = 2.5 * Math.Max(1, track.Height / 1080.0);
        _rested = Rests(rx, ry, tremble, track.Presses, smooth > 0);
        if (smooth <= 0) { (_x, _y) = (rx, ry); return; }
        (_x, _y) = Smoothed(rx, ry, Reach, Pins(track.Presses), track.Presses);
    }

    /// <summary>The moments at which the place must stay as it was: each press, and each letting go of a button that was held.</summary>
    private static List<double> Pins(IEnumerable<PointerPress> presses) =>
        presses.SelectMany(p => p.Until is { } u && u - p.At > 0.05 ? new[] { p.At, u } : new[] { p.At }).OrderBy(t => t).ToList();

    /// <summary>The recorded way at every step of the grid, through the exact place of each press.</summary>
    private static (float[] X, float[] Y) Straight(PointerTrack track, int n)
    {
        var points = new List<(double At, double X, double Y)>(track.Path.Count + track.Presses.Count);
        int k = 0;
        foreach (var p in track.Path)
        {
            while (k < track.Presses.Count && track.Presses[k].At < p[0] - 0.012) { points.Add((track.Presses[k].At, track.Presses[k].X, track.Presses[k].Y)); k++; }
            // A place taken at the moment of a press gives way to the press's own.
            if (k < track.Presses.Count && Math.Abs(track.Presses[k].At - p[0]) <= 0.012) { points.Add((track.Presses[k].At, track.Presses[k].X, track.Presses[k].Y)); k++; continue; }
            if (points.Count == 0 || p[0] > points[^1].At) points.Add((p[0], p[1], p[2]));
        }
        for (; k < track.Presses.Count; k++) points.Add((track.Presses[k].At, track.Presses[k].X, track.Presses[k].Y));
        points.Sort((a, b) => a.At.CompareTo(b.At));
        var (x, y) = (new float[n], new float[n]);
        if (points.Count == 0) return (x, y);
        int at = 0;
        for (int i = 0; i < n; i++)
        {
            double t = i / (double)Rate;
            while (at + 1 < points.Count && points[at + 1].At <= t) at++;
            var a = points[at];
            if (t <= a.At || at + 1 >= points.Count) { (x[i], y[i]) = ((float)a.X, (float)a.Y); continue; }
            var b = points[at + 1];
            double share = b.At > a.At ? (t - a.At) / (b.At - a.At) : 1;
            (x[i], y[i]) = ((float)(a.X + (b.X - a.X) * share), (float)(a.Y + (b.Y - a.Y) * share));
        }
        return (x, y);
    }

    /// <summary>
    /// Finds where the pointer rests (it stays within a few pixels for a fifth of a second or more) and makes each rest one place: the
    /// place of the press made in it, else the middle of where it trembled. Gives how long it has rested at each moment.
    /// </summary>
    private static float[] Rests(float[] x, float[] y, double within, IReadOnlyList<PointerPress> presses, bool still)
    {
        int n = x.Length, least = Rate / 5;
        var rested = new float[n];
        for (int i = 0; i < n;)
        {
            float left = x[i], right = x[i], top = y[i], bottom = y[i];
            int j = i + 1;
            for (; j < n; j++)
            {
                float l = Math.Min(left, x[j]), r = Math.Max(right, x[j]), t = Math.Min(top, y[j]), b = Math.Max(bottom, y[j]);
                if (r - l > within || b - t > within) break;
                (left, right, top, bottom) = (l, r, t, b);
            }
            if (j - i < least) { i++; continue; }
            double from = i / (double)Rate, to = (j - 1) / (double)Rate;
            var here = presses.Where(p => p.At >= from - 1e-6 && p.At <= to + 1e-6).ToList();
            if (still)
            {
                (float X, float Y) at = here.Count > 0 ? ((float)here[0].X, (float)here[0].Y) : ((left + right) / 2, (top + bottom) / 2);
                int next = 1;
                for (int k = i; k < j; k++)
                {
                    // Between two presses in one rest it goes over from the one's place to the other's halfway.
                    while (next < here.Count && k / (double)Rate >= (here[next - 1].At + here[next].At) / 2) { at = ((float)here[next].X, (float)here[next].Y); next++; }
                    (x[k], y[k]) = at;
                }
            }
            for (int k = i; k < j; k++) rested[k] = (k - i) / (float)Rate;
            i = j;
        }
        return rested;
    }

    /// <summary>Every place as the mean of those around it, over a stretch that shrinks to nothing at each pin.</summary>
    private static (float[] X, float[] Y) Smoothed(float[] rx, float[] ry, double reach, List<double> pins, IReadOnlyList<PointerPress> presses)
    {
        int n = rx.Length, most = (int)Math.Round(reach * Rate);
        var (x, y) = (new float[n], new float[n]);
        // The weights for each width of the stretch, worked out once.
        var weights = new float[most + 1][];
        for (int r = 0; r <= most; r++)
        {
            weights[r] = new float[r + 1];
            double sigma = Math.Max(0.35, r / 2.5);
            for (int d = 0; d <= r; d++) weights[r][d] = (float)Math.Exp(-d * d / (2 * sigma * sigma));
        }
        int pin = 0, held = 0;
        for (int i = 0; i < n; i++)
        {
            double t = i / (double)Rate;
            while (pin + 1 < pins.Count && Math.Abs(pins[pin + 1] - t) <= Math.Abs(pins[pin] - t)) pin++;
            double near = pins.Count == 0 ? 1 : Math.Clamp((Math.Abs(pins[pin] - t) - 1.0 / Rate) / Settle, 0, 1);
            near = near * near * (3 - 2 * near);
            // While a button is held, what is dragged or drawn has to stay close to the hand's own way.
            while (held < presses.Count && (presses[held].Until ?? presses[held].At) < t) held++;
            if (held < presses.Count && presses[held].At <= t) near *= 0.4;
            int r = (int)Math.Round(most * near);
            if (r == 0) { (x[i], y[i]) = (rx[i], ry[i]); continue; }
            var w = weights[r];
            double sx = rx[i] * w[0], sy = ry[i] * w[0], sum = w[0];
            for (int d = 1; d <= r; d++)
            {
                int a = Math.Max(0, i - d), b = Math.Min(n - 1, i + d);
                sx += w[d] * (rx[a] + rx[b]);
                sy += w[d] * (ry[a] + ry[b]);
                sum += 2 * w[d];
            }
            (x[i], y[i]) = ((float)(sx / sum), (float)(sy / sum));
        }
        return (x, y);
    }

    /// <summary>Where the pointer is drawn at a moment of the recording; null when nothing was recorded.</summary>
    public (double X, double Y)? At(double seconds)
    {
        if (Track.Path.Count == 0 && Track.Presses.Count == 0) return null;
        // Within a press's own moment the grid's step must not matter: the place is the press's.
        double p = Math.Clamp(seconds * Rate, 0, _x.Length - 1);
        int i = (int)p;
        if (i + 1 >= _x.Length) return (_x[i], _y[i]);
        double share = p - i;
        return (_x[i] + (_x[i + 1] - _x[i]) * share, _y[i] + (_y[i + 1] - _y[i]) * share);
    }

    /// <summary>How long the pointer has rested at a moment (0 while it moves).</summary>
    public double RestedAt(double seconds) => _rested.Length == 0 ? 0
        : _rested[Math.Clamp((int)(seconds * Rate), 0, _rested.Length - 1)] + Math.Max(0, seconds - (_rested.Length - 1) / (double)Rate);

    /// <summary>
    /// How much of the pointer shows at a moment, 0 to 1: it fades once it has rested for <paramref name="after"/> seconds, and is back a
    /// little before it moves or presses.
    /// </summary>
    public double Shown(double seconds, double? after, bool typing, IReadOnlyList<double[]>? typed)
    {
        double show = 1;
        if (after is { } rest)
        {
            show = 1 - Math.Clamp((RestedAt(seconds) - rest) / 0.35, 0, 1);
            if (show < 1)
            {
                // It comes back just before it is needed: it moves on, or presses.
                double back = 0;
                for (int k = 1; k <= 6 && back == 0; k++) if (RestedAt(seconds + k * 0.05) < rest * 0.5 && RestedAt(seconds + k * 0.05) < RestedAt(seconds)) back = 1 - (k - 1) / 6.0;
                foreach (var p in Track.Presses)
                {
                    if (p.At > seconds + 0.3) break;
                    if (seconds < (p.Until ?? p.At) + 0.6) back = Math.Max(back, seconds >= p.At ? 1 : 1 - (p.At - seconds) / 0.3);
                }
                show = Math.Max(show, back);
            }
        }
        if (typing)
            foreach (var t in typed ?? Array.Empty<double[]>())
                if (seconds > t[0] - 0.1 && seconds < t[1] + 0.1) show = Math.Min(show, Math.Max(1 - (seconds - t[0] + 0.1) / 0.3, 1 - (t[1] + 0.1 - seconds) / 0.3));
        return Math.Clamp(show, 0, 1);
    }

    /// <summary>
    /// The places the pointer stops at between two moments, each with when it sets off for it: each press, and each rest of
    /// 0.4 seconds or more. A picture that follows the pointer moves from one to the next.
    /// </summary>
    public IReadOnlyList<(double SetsOff, double Arrives, double X, double Y)> Stops(double from, double to)
    {
        var stops = new List<(double, double, double, double)>();
        if (_x.Length == 0) return stops;
        int i = (int)Math.Clamp(from * Rate, 0, _x.Length - 1), end = (int)Math.Clamp(to * Rate, 0, _x.Length - 1), left = i;
        for (; i <= end; i++)
        {
            if (_rested[i] < 0.4f - 0.5f / Rate || i > 0 && _rested[i - 1] >= 0.4f - 0.5f / Rate && i != (int)Math.Clamp(from * Rate, 0, _x.Length - 1)) continue;
            int began = Math.Max(0, i - (int)(_rested[i] * Rate));
            stops.Add((left / (double)Rate, Math.Max(from, began / (double)Rate), _x[i], _y[i]));
            int k = i;
            while (k + 1 < _rested.Length && _rested[k + 1] > _rested[k]) k++;
            left = k;
            i = k;
        }
        foreach (var p in Track.Presses.Where(p => p.At >= from && p.At <= to))
            if (!stops.Any(s => Math.Abs(s.Item3 - p.X) < 8 && Math.Abs(s.Item4 - p.Y) < 8 && s.Item2 <= p.At + 0.1))
                stops.Add((Math.Max(from, p.At - 0.6), p.At, p.X, p.Y));
        return stops.OrderBy(s => s.Item1).ToList();
    }

    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{_x.Length / (double)Rate:0.0} s, reach {Reach:0.00} s");
}
