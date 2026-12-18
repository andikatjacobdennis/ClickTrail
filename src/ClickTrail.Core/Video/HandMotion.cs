namespace ClickTrail.Core.Video;

/// <summary>A point on a hand's way, in pixels; <see cref="T"/> is when the hand is there (seconds from the start).</summary>
public readonly record struct HandPoint(double X, double Y, double T);

/// <summary>
/// How a person's hand moves a mouse, used for the pointer in videos and when an assistant operates the computer.
/// <para>A reach to a target follows a gentle arc, not a ruler-straight line. It speeds up and slows down smoothly
/// (the bell-shaped speed measured in real hand movements, with the slowing-down a little longer than the speeding
/// up), takes longer the further it goes (about the logarithm of the distance, as Fitts's law says), and a long reach
/// lands a little past the target and comes back to it, the way a hand corrects.</para>
/// <para>A drawn stroke goes at a calm, even pace that eases in and out and slows down at sharp corners; a stroke
/// that was recorded keeps the rhythm it was drawn with.</para>
/// Everything comes from the points themselves, so the same move always looks the same.
/// </summary>
public static class HandMotion
{
    /// <summary>A teacher's unhurried reach: how long a hand takes to cover <paramref name="distance"/> pixels on a screen <paramref name="screenWidth"/> wide.</summary>
    public static double ReachSeconds(double distance, double screenWidth)
    {
        if (distance < 1) return 0;
        double share = distance / Math.Max(320, screenWidth);
        return Math.Min(1.3, 0.28 + 0.12 * Math.Log2(1 + share * 60));
    }

    /// <summary>How fast a calm hand draws: a quarter of the screen's width each second.</summary>
    public static double DrawingSpeed(double screenWidth) => 0.25 * Math.Max(320, screenWidth);

    /// <summary>
    /// The bell-shaped speed of a reach: the share of the way covered after <paramref name="share"/> of the time. It
    /// starts and stops with no jolt (minimum jerk), and reaches its top speed a little before half time.
    /// </summary>
    public static double Bell(double share)
    {
        double t = Math.Pow(Math.Clamp(share, 0, 1), 0.85);
        return t * t * t * (10 - 15 * t + 6 * t * t);
    }

    /// <summary>A number from 0 to 1 that depends only on the values given.</summary>
    internal static double Noise(params double[] values)
    {
        ulong h = 1469598103934665603;
        foreach (var v in values)
        {
            h ^= (ulong)(long)Math.Round(v * 4);
            h *= 1099511628211;
        }
        h ^= h >> 29;
        h *= 0xBF58476D1CE4E5B9;
        h ^= h >> 32;
        return (h % 100_000) / 100_000.0;
    }

    /// <summary>
    /// A curve through <paramref name="points"/> (centripetal Catmull–Rom), each gap filled with points a few pixels
    /// apart: a few corner points become a smooth shape, the way a hand draws it. Times, when given, are spread along.
    /// </summary>
    public static List<HandPoint> Smooth(IReadOnlyList<HandPoint> points)
    {
        if (points.Count < 3) return points.ToList();
        var result = new List<HandPoint> { points[0] };
        for (int i = 0; i < points.Count - 1; i++)
        {
            var p0 = points[Math.Max(0, i - 1)];
            var p1 = points[i];
            var p2 = points[i + 1];
            var p3 = points[Math.Min(points.Count - 1, i + 2)];
            double length = Distance(p1, p2);
            int pieces = (int)Math.Clamp(Math.Ceiling(length / 5), 1, 40);
            for (int k = 1; k <= pieces; k++)
            {
                double u = k / (double)pieces;
                var (x, y) = CatmullRom(p0, p1, p2, p3, u);
                result.Add(new HandPoint(x, y, p1.T + (p2.T - p1.T) * u));
            }
        }
        return result;
    }

    private static (double X, double Y) CatmullRom(HandPoint p0, HandPoint p1, HandPoint p2, HandPoint p3, double u)
    {
        // Centripetal knots (alpha 0.5): no loops or cusps where the points are unevenly spaced.
        static double Knot(double t, HandPoint a, HandPoint b) => t + Math.Max(1e-3, Math.Sqrt(Distance(a, b)));
        double t0 = 0, t1 = Knot(t0, p0, p1), t2 = Knot(t1, p1, p2), t3 = Knot(t2, p2, p3);
        double t = t1 + (t2 - t1) * u;
        static (double, double) Mix(HandPoint a, HandPoint b, double ta, double tb, double t) =>
            ((tb - t) / (tb - ta) * a.X + (t - ta) / (tb - ta) * b.X, (tb - t) / (tb - ta) * a.Y + (t - ta) / (tb - ta) * b.Y);
        static (double, double) Mix2((double X, double Y) a, (double X, double Y) b, double ta, double tb, double t) =>
            ((tb - t) / (tb - ta) * a.X + (t - ta) / (tb - ta) * b.X, (tb - t) / (tb - ta) * a.Y + (t - ta) / (tb - ta) * b.Y);
        var a1 = Mix(p0, p1, t0, t1, t);
        var a2 = Mix(p1, p2, t1, t2, t);
        var a3 = Mix(p2, p3, t2, t3, t);
        var b1 = Mix2(a1, a2, t0, t2, t);
        var b2 = Mix2(a2, a3, t1, t3, t);
        return Mix2(b1, b2, t1, t2, t);
    }

    /// <summary>Leaves out points closer than <paramref name="spacing"/> pixels to the one kept before (the last point is always kept).</summary>
    public static List<HandPoint> Thin(IReadOnlyList<HandPoint> points, double spacing)
    {
        var kept = new List<HandPoint>();
        foreach (var p in points)
            if (kept.Count == 0 || Distance(kept[^1], p) >= spacing) kept.Add(p);
        if (points.Count > 1 && kept[^1] != points[^1])
        {
            if (kept.Count > 1 && Distance(kept[^1], points[^1]) < spacing / 2) kept[^1] = points[^1];
            else kept.Add(points[^1]);
        }
        return kept;
    }

    internal static double Distance(HandPoint a, HandPoint b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
}

/// <summary>A hand reaching from one point to another (see <see cref="HandMotion"/>).</summary>
public sealed class Reach
{
    private readonly double _x0, _y0, _cx, _cy, _ox, _oy;
    private readonly double _primary; // share of the time spent on the main movement; the rest corrects the overshoot

    /// <param name="screenWidth">The width of the screen the move happens on, in the same pixels: it sets the pace.</param>
    /// <param name="seconds">How long the reach takes; null for a person's natural time for that distance.</param>
    public Reach(double fromX, double fromY, double toX, double toY, double screenWidth, double? seconds = null)
    {
        (_x0, _y0, ToX, ToY) = (fromX, fromY, toX, toY);
        double dx = toX - fromX, dy = toY - fromY, d = Math.Sqrt(dx * dx + dy * dy);
        Seconds = seconds is { } s ? Math.Max(0, s) : HandMotion.ReachSeconds(d, screenWidth);
        if (d < 1)
        {
            (_cx, _cy, _ox, _oy, _primary) = (toX, toY, toX, toY, 1);
            return;
        }
        double ux = dx / d, uy = dy / d, nx = -uy, ny = ux;
        double r1 = HandMotion.Noise(fromX, fromY, toX, toY), r2 = HandMotion.Noise(toX, toY, fromX, fromY, 7);
        // The arc: bowed 4 to 9% of the distance to one side.
        double side = r1 < 0.5 ? -1 : 1;
        double bow = d * (0.04 + 0.05 * (r1 < 0.5 ? r1 * 2 : r1 * 2 - 1)) * side;
        // A long reach lands a little past the target (and a touch to the side) and corrects in the last fifth.
        double width = Math.Max(320, screenWidth);
        double over = d > width * 0.12 && Seconds >= 0.45 ? Math.Min(0.025 * d, 0.012 * width) : 0;
        _ox = toX + ux * over + nx * over * (r2 - 0.5) * 0.6;
        _oy = toY + uy * over + ny * over * (r2 - 0.5) * 0.6;
        _primary = over > 0 ? 0.8 : 1;
        // A quadratic curve's middle is half-way to its control point: the control point sits at twice the bow.
        _cx = (fromX + _ox) / 2 + nx * bow * 2;
        _cy = (fromY + _oy) / 2 + ny * bow * 2;
    }

    public double FromX => _x0;
    public double FromY => _y0;
    public double ToX { get; }
    public double ToY { get; }
    public double Seconds { get; }

    /// <summary>Where the hand is <paramref name="t"/> seconds after the reach starts (at the target from <see cref="Seconds"/> on).</summary>
    public (double X, double Y) At(double t)
    {
        if (Seconds <= 0 || t >= Seconds) return (ToX, ToY);
        if (t <= 0) return (_x0, _y0);
        double share = t / Seconds;
        if (share <= _primary)
        {
            double s = HandMotion.Bell(share / _primary), m = 1 - s;
            return (m * m * _x0 + 2 * m * s * _cx + s * s * _ox, m * m * _y0 + 2 * m * s * _cy + s * s * _oy);
        }
        double c = HandMotion.Bell((share - _primary) / (1 - _primary));
        return (_ox + (ToX - _ox) * c, _oy + (ToY - _oy) * c);
    }
}

/// <summary>A stroke drawn with the button held: where the hand is at each moment (see <see cref="HandMotion"/>).</summary>
public sealed class Stroke
{
    private readonly HandPoint[] _points;

    /// <param name="points">The way the hand goes, in pixels; with times (seconds), the stroke keeps that rhythm.</param>
    /// <param name="smooth">Draw a smooth curve through the points instead of straight lines between them.</param>
    /// <param name="timed">The points carry the times they were drawn at.</param>
    /// <param name="seconds">How long the stroke takes; null for its recorded time or a calm hand's.</param>
    public Stroke(IReadOnlyList<HandPoint> points, bool smooth, bool timed, double? seconds, double screenWidth)
    {
        if (points.Count == 0) throw new ArgumentException("A stroke needs at least one point.", nameof(points));
        var list = smooth ? HandMotion.Smooth(timed ? points : points.Select(p => p with { T = 0 }).ToList()) : points.ToList();
        if (timed && list.Count > 1 && list[^1].T > list[0].T)
        {
            double t0 = list[0].T, last = 0;
            for (int i = 0; i < list.Count; i++)
            {
                last = Math.Max(last, list[i].T - t0); // never backwards
                list[i] = list[i] with { T = last };
            }
        }
        else
        {
            list = Paced(list, HandMotion.DrawingSpeed(screenWidth));
        }
        if (seconds is { } want && list[^1].T > 0)
        {
            double k = Math.Max(0, want) / list[^1].T;
            for (int i = 0; i < list.Count; i++) list[i] = list[i] with { T = list[i].T * k };
        }
        _points = list.ToArray();
        Seconds = _points[^1].T;
    }

    /// <summary>The points the hand passes, with their times.</summary>
    public IReadOnlyList<HandPoint> Points => _points;
    public double Seconds { get; }
    public HandPoint First => _points[0];
    public HandPoint Last => _points[^1];

    /// <summary>
    /// Times for an untimed path: an even pace that slows down at corners (the sharper, the slower), easing in at
    /// the start and out at the end.
    /// </summary>
    private static List<HandPoint> Paced(List<HandPoint> corners, double speed)
    {
        // Points every few pixels along each straight part, so the pace can change along it too (a line drawn from
        // two points still eases in and out).
        var path = new List<HandPoint> { corners[0] };
        for (int i = 1; i < corners.Count; i++)
        {
            var a = corners[i - 1];
            var b = corners[i];
            int pieces = (int)Math.Clamp(Math.Ceiling(HandMotion.Distance(a, b) / 8), 1, 2000);
            for (int k = 1; k <= pieces; k++)
                path.Add(new HandPoint(a.X + (b.X - a.X) * k / pieces, a.Y + (b.Y - a.Y) * k / pieces, 0));
        }
        var effort = new double[path.Count];
        for (int i = 1; i < path.Count; i++)
        {
            double cost = HandMotion.Distance(path[i - 1], path[i]) / speed;
            if (i < path.Count - 1)
            {
                double ax = path[i].X - path[i - 1].X, ay = path[i].Y - path[i - 1].Y, bx = path[i + 1].X - path[i].X, by = path[i + 1].Y - path[i].Y;
                double la = Math.Sqrt(ax * ax + ay * ay), lb = Math.Sqrt(bx * bx + by * by);
                if (la > 0 && lb > 0)
                {
                    double turn = Math.Acos(Math.Clamp((ax * bx + ay * by) / (la * lb), -1, 1)) / Math.PI; // 0 straight on, 1 back
                    cost += 0.14 * Math.Pow(turn, 1.6);
                }
            }
            effort[i] = effort[i - 1] + cost;
        }
        double total = effort[^1];
        if (total <= 0) return path.Select(p => p with { T = 0 }).ToList();
        // Eased ends: the clock runs a little longer than the even pace, and the hand speeds up and slows down
        // over the first and last moments (a trapezoid of speed).
        double ramp = Math.Min(0.18, total / 4), seconds = total + ramp;
        var timed = new List<HandPoint>(path.Count);
        for (int i = 0; i < path.Count; i++) timed.Add(path[i] with { T = TimeForShare(effort[i] / total, seconds, ramp) });
        return timed;
    }

    /// <summary>When a trapezoid speed profile (ramps of <paramref name="ramp"/> s) has covered <paramref name="share"/> of the way.</summary>
    internal static double TimeForShare(double share, double seconds, double ramp)
    {
        if (ramp <= 0) return share * seconds;
        double v = 1 / (seconds - ramp);           // top speed, in shares a second
        double rampShare = v * ramp / 2;           // the way covered while speeding up (and while slowing down)
        if (share <= rampShare) return Math.Sqrt(2 * ramp * share / v);
        if (share >= 1 - rampShare) return seconds - Math.Sqrt(2 * ramp * (1 - share) / v);
        return ramp + (share - rampShare) / v;
    }

    /// <summary>Where the pen is <paramref name="t"/> seconds into the stroke, and how many of the points it has passed.</summary>
    public (double X, double Y, int Passed) At(double t)
    {
        if (t <= 0 || _points.Length == 1) return (_points[0].X, _points[0].Y, t <= 0 ? 0 : _points.Length);
        if (t >= Seconds) return (_points[^1].X, _points[^1].Y, _points.Length);
        int lo = 0, hi = _points.Length - 1;
        while (hi - lo > 1)
        {
            int mid = (lo + hi) / 2;
            if (_points[mid].T <= t) lo = mid; else hi = mid;
        }
        var a = _points[lo];
        var b = _points[hi];
        double u = b.T > a.T ? (t - a.T) / (b.T - a.T) : 1;
        return (a.X + (b.X - a.X) * u, a.Y + (b.Y - a.Y) * u, lo + 1);
    }
}
