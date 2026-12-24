using System.Globalization;
using System.Text;

namespace ClickTrail.Core.Video;

/// <summary>A place the pen went through on the paper, and how hard it was pressed: 1 is the line's usual width there, 2 twice that.</summary>
public readonly record struct PenPoint(double X, double Y, double Press = 1);

/// <summary>One stroke of the pen without lifting it, in straight pieces so short that it looks curved.</summary>
/// <param name="Closed">Its end is joined to its start.</param>
public sealed record PenRun(IReadOnlyList<PenPoint> Points, bool Closed);

/// <summary>
/// Lines drawn by hand, as text and as ways of the pen: "120 45, 130 50, 142 61" (a third number says how hard the pen is
/// pressed there), or the path of an SVG picture ("M 120 45 L 200 90 Z").
/// </summary>
public static class DrawnLines
{
    /// <summary>The most points one line may have.</summary>
    public const int Most = 5000;
    /// <summary>How far a curve may be from its straight pieces, in units of a paper 1600 wide.</summary>
    private const double Fine = 0.05;

    public static bool IsPath(string line) => line.AsSpan().TrimStart() is { Length: > 0 } text && text[0] is 'M' or 'm';

    /// <summary>The ways of the pen. Null when the text is neither points nor a path; <paramref name="problem"/> says why.</summary>
    public static IReadOnlyList<PenRun>? Read(string? line, bool straight, bool closed, out string? problem)
    {
        problem = null;
        if (string.IsNullOrWhiteSpace(line)) { problem = "it has no \"line\""; return null; }
        if (IsPath(line)) return SvgWay.Read(line, closed, out problem);
        if (Points(line, out problem) is not { } points) return null;
        return new[] { new PenRun(Way(points, straight, closed), closed) };
    }

    /// <summary>The points of a line that is no path, as they are written.</summary>
    public static IReadOnlyList<PenPoint>? Points(string line, out string? problem)
    {
        problem = null;
        var points = new List<PenPoint>();
        foreach (var part in line.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var n = part.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (n.Length is not (2 or 3) || !Number(n[0], out double x) || !Number(n[1], out double y) || !Number(n.Length == 3 ? n[2] : "1", out double press))
            {
                problem = $"\"{(part.Length > 30 ? part[..30] + "…" : part)}\" is not a point: write \"x y\", with a comma between points (\"120 45, 130 50\"), or an SVG path that starts with M";
                return null;
            }
            if (press is < 0 or > 10) { problem = $"\"{part}\": the third number, how hard the pen is pressed, is 0 to 10 (1 is usual)"; return null; }
            points.Add(new PenPoint(x, y, press));
        }
        if (points.Count == 0) { problem = "it has no points"; return null; }
        if (points.Count > Most) { problem = $"it has {points.Count} points; {Most} are the most"; return null; }
        return points;
    }

    internal static bool Number(string text, out double value) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value) && Math.Abs(value) <= 100_000;

    /// <summary>Points as text: tenths are enough on the paper.</summary>
    public static string Write(IReadOnlyList<PenPoint> points)
    {
        var text = new StringBuilder(points.Count * 10);
        foreach (var p in points)
        {
            if (text.Length > 0) text.Append(", ");
            text.Append(Tenth(p.X)).Append(' ').Append(Tenth(p.Y));
            if (Math.Abs(p.Press - 1) >= 0.005) text.Append(' ').Append(Math.Round(p.Press, 2).ToString(CultureInfo.InvariantCulture));
        }
        return text.ToString();
    }

    private static string Tenth(double v) => (Math.Round(v, 1) + 0.0).ToString(CultureInfo.InvariantCulture);

    /// <summary>The path of an area with holes: each way round it is closed.</summary>
    public static string WritePath(IEnumerable<IReadOnlyList<PenPoint>> rings) => WritePath(rings.Select(r => new PenRun(r, true)));

    /// <summary>Several ways of the pen as one path.</summary>
    public static string WritePath(IEnumerable<PenRun> ways)
    {
        var text = new StringBuilder();
        foreach (var way in ways)
        {
            if (text.Length > 0) text.Append(' ');
            for (int i = 0; i < way.Points.Count; i++) text.Append(i == 0 ? "M " : i == 1 ? " L " : " ").Append(Tenth(way.Points[i].X)).Append(' ').Append(Tenth(way.Points[i].Y));
            if (way.Closed) text.Append(" Z");
        }
        return text.ToString();
    }

    /// <summary>The same line somewhere else.</summary>
    public static string Moved(string line, double dx, double dy)
    {
        static PenPoint By(PenPoint p, double x, double y) => p with { X = p.X + x, Y = p.Y + y };
        if (!IsPath(line)) return Points(line, out _) is { } points ? Write(points.Select(p => By(p, dx, dy)).ToList()) : line;
        return Read(line, true, false, out _) is { } ways ? WritePath(ways.Select(w => new PenRun(w.Points.Select(p => By(p, dx, dy)).ToList(), w.Closed))) : line;
    }

    // ------------------------------------------------------------------ the way of the pen

    /// <summary>
    /// The way through some points: a smooth one, except where the pen turned sharply, or straight from each to the next.
    /// </summary>
    public static List<PenPoint> Way(IReadOnlyList<PenPoint> points, bool straight, bool closed)
    {
        var p = new List<PenPoint>(points.Count);
        foreach (var x in points) if (p.Count == 0 || Far(p[^1], x) > 1e-6) p.Add(x);
        if (closed && p.Count > 2 && Far(p[0], p[^1]) <= 1e-6) p.RemoveAt(p.Count - 1);
        if (straight || p.Count < 3) return p;
        int n = p.Count, spans = closed ? n : n - 1;
        // How the pen moves on at each point: along the line between its neighbours; not at all at a corner.
        var going = new (double X, double Y)[n];
        for (int i = 0; i < n; i++)
        {
            if (!closed && (i == 0 || i == n - 1)) continue;
            PenPoint a = p[(i + n - 1) % n], b = p[i], c = p[(i + 1) % n];
            double d1 = Far(a, b), d2 = Far(b, c), cos = ((b.X - a.X) * (c.X - b.X) + (b.Y - a.Y) * (c.Y - b.Y)) / (d1 * d2);
            if (cos < 0.35) continue;                                                   // a turn of 70 degrees or more is a corner
            // Not even points: the nearer one counts for more, so the way does not swing out beside a short piece.
            double t1 = Math.Sqrt(d1), t2 = Math.Sqrt(d2);
            going[i] = (((b.X - a.X) / t1 - (c.X - a.X) / (t1 + t2) + (c.X - b.X) / t2), ((b.Y - a.Y) / t1 - (c.Y - a.Y) / (t1 + t2) + (c.Y - b.Y) / t2));
        }
        var way = new List<PenPoint>(n * 6) { p[0] };
        for (int i = 0; i < spans; i++)
        {
            PenPoint a = p[i], b = p[(i + 1) % n];
            double t = Math.Sqrt(Far(a, b)) / 3;
            // An end, or a corner, goes the way its other side comes from.
            var (from, to) = (going[i], going[(i + 1) % n]);
            var one = from is (0, 0) ? to is (0, 0) ? a : new PenPoint(a.X + (b.X - to.X * t - a.X) / 2, a.Y + (b.Y - to.Y * t - a.Y) / 2) : new PenPoint(a.X + from.X * t, a.Y + from.Y * t);
            var two = to is (0, 0) ? from is (0, 0) ? b : new PenPoint(b.X + (a.X + from.X * t - b.X) / 2, b.Y + (a.Y + from.Y * t - b.Y) / 2) : new PenPoint(b.X - to.X * t, b.Y - to.Y * t);
            Curve(way, a, one, two, b, 0, 1, 0);
        }
        if (closed && way.Count > 1) way.RemoveAt(way.Count - 1);
        return way;
    }

    /// <summary>A curve in straight pieces, as many as it takes to look round.</summary>
    internal static void Curve(List<PenPoint> way, PenPoint a, PenPoint b, PenPoint c, PenPoint d, double from, double to, int depth)
    {
        PenPoint At(double t)
        {
            double u = 1 - t, w0 = u * u * u, w1 = 3 * u * u * t, w2 = 3 * u * t * t, w3 = t * t * t;
            return new PenPoint(a.X * w0 + b.X * w1 + c.X * w2 + d.X * w3, a.Y * w0 + b.Y * w1 + c.Y * w2 + d.Y * w3, a.Press + (d.Press - a.Press) * t);
        }
        PenPoint start = At(from), end = At(to), q1 = At(from + (to - from) * 0.25), q2 = At((from + to) / 2), q3 = At(from + (to - from) * 0.75);
        double off = Math.Max(Away(q2, start, end), Math.Max(Away(q1, start, end), Away(q3, start, end)));
        if (depth < 9 && (off > Fine || depth == 0 && Far(a, d) > 0.5 && Far(a, b) + Far(b, c) + Far(c, d) > Far(a, d) * 1.0001))
        {
            Curve(way, a, b, c, d, from, (from + to) / 2, depth + 1);
            Curve(way, a, b, c, d, (from + to) / 2, to, depth + 1);
            return;
        }
        way.Add(end);
    }

    public static double Far(PenPoint a, PenPoint b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    /// <summary>How far a point is from the straight piece between two others.</summary>
    public static double Away(PenPoint p, PenPoint a, PenPoint b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y, all = dx * dx + dy * dy;
        double t = all <= 0 ? 0 : Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / all, 0, 1), x = a.X + dx * t - p.X, y = a.Y + dy * t - p.Y;
        return Math.Sqrt(x * x + y * y);
    }

    public static double Length(IReadOnlyList<PenPoint> way, bool closed = false)
    {
        double all = 0;
        for (int i = 1; i < way.Count; i++) all += Far(way[i - 1], way[i]);
        return closed && way.Count > 1 ? all + Far(way[^1], way[0]) : all;
    }

    // ------------------------------------------------------------------ a steadier hand

    /// <summary>
    /// What the hand drew, without its trembling: each point becomes the middle of those within <paramref name="reach"/> of
    /// it along the line. Its ends stay where they are, and corners stay corners.
    /// </summary>
    public static List<PenPoint> Steady(IReadOnlyList<PenPoint> drawn, double reach)
    {
        // Points at even steps, so that a slow hand does not count for more.
        double step = Math.Max(0.5, reach / 4);
        var even = Even(drawn, step);
        if (even.Count < 4 || reach <= 0) return even;
        int near = 4;
        var made = new List<PenPoint>(even.Count) { even[0] };
        for (int i = 1; i < even.Count - 1; i++)
        {
            // Not past the ends, and not past a corner: as far to one side as to the other.
            int k = Math.Min(near, Math.Min(i, even.Count - 1 - i));
            for (int j = 1; j <= k; j++) if (Corner(even, i - j) || Corner(even, i + j)) { k = j; break; }
            if (Corner(even, i)) k = 0;
            double x = 0, y = 0, press = 0, all = 0;
            for (int j = -k; j <= k; j++)
            {
                double w = 1 - Math.Abs(j) / (k + 1.0);
                x += even[i + j].X * w; y += even[i + j].Y * w; press += even[i + j].Press * w; all += w;
            }
            made.Add(new PenPoint(x / all, y / all, press / all));
        }
        made.Add(even[^1]);
        return made;

        // The pen turned by more than 75 degrees within a few points.
        static bool Corner(List<PenPoint> p, int i)
        {
            const int Arm = 3;
            if (i < Arm || i > p.Count - 1 - Arm) return false;
            PenPoint a = p[i - Arm], b = p[i], c = p[i + Arm];
            double d = Far(a, b) * Far(b, c);
            return d > 0 && ((b.X - a.X) * (c.X - b.X) + (b.Y - a.Y) * (c.Y - b.Y)) / d < 0.26;
        }
    }

    /// <summary>The same way with a point every <paramref name="step"/>.</summary>
    internal static List<PenPoint> Even(IReadOnlyList<PenPoint> way, double step)
    {
        var made = new List<PenPoint> { way[0] };
        double left = step;
        for (int i = 1; i < way.Count; i++)
        {
            PenPoint a = way[i - 1], b = way[i];
            double d = Far(a, b), at = left;
            for (; at <= d; at += step) { double t = at / d; made.Add(new PenPoint(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, a.Press + (b.Press - a.Press) * t)); }
            left = at - d;
        }
        if (Far(made[^1], way[^1]) > step * 0.35 || made.Count == 1) made.Add(way[^1]); else made[^1] = way[^1];
        return made;
    }

    /// <summary>The points that matter: without the others the line stays within <paramref name="error"/> of what it was.</summary>
    public static List<PenPoint> Thin(IReadOnlyList<PenPoint> way, double error)
    {
        if (way.Count < 3) return way.ToList();
        var keep = new bool[way.Count];
        keep[0] = keep[^1] = true;
        var todo = new Stack<(int From, int To)>();
        todo.Push((0, way.Count - 1));
        while (todo.Count > 0)
        {
            var (from, to) = todo.Pop();
            double worst = 0;
            int at = -1;
            for (int i = from + 1; i < to; i++)
            {
                // How hard the pen is pressed matters as well: a tenth of it is as bad as half a unit beside the line.
                double share = (i - from) / (double)(to - from), press = Math.Abs(way[i].Press - (way[from].Press + (way[to].Press - way[from].Press) * share)) * 5;
                double off = Math.Max(Away(way[i], way[from], way[to]), press);
                if (off > worst) (worst, at) = (off, i);
            }
            if (worst <= error || at < 0) continue;
            keep[at] = true;
            todo.Push((from, at));
            todo.Push((at, to));
        }
        return way.Where((_, i) => keep[i]).ToList();
    }

    // ------------------------------------------------------------------ the eraser

    /// <summary>What is left of a way when a round eraser passes from one place to another. Null when it does not touch it.</summary>
    public static List<List<PenPoint>>? Rub(PenRun run, PenPoint from, PenPoint to, double radius)
    {
        var way = run.Points.ToList();
        if (run.Closed && way.Count > 2) way.Add(way[0]);
        if (way.All(p => Away(p, from, to) > radius) && !Crosses(way, from, to, radius)) return null;
        // Points close enough together that the cut is where the eraser was.
        var fine = Even(way, Math.Clamp(radius / 5, 0.5, 6));
        var pieces = new List<List<PenPoint>>();
        List<PenPoint>? now = null;
        foreach (var p in fine)
        {
            if (Away(p, from, to) <= radius) { now = null; continue; }
            if (now is null) pieces.Add(now = new());
            now.Add(p);
        }
        // A closed way that was cut somewhere else goes on over its old seam.
        if (run.Closed && pieces.Count > 1 && Away(fine[0], from, to) > radius && Away(fine[^1], from, to) > radius)
        {
            pieces[^1].AddRange(pieces[0].Skip(1));
            pieces.RemoveAt(0);
        }
        pieces.RemoveAll(p => p.Count < 2 || Length(p) < 1.5);
        return pieces;
    }

    private static bool Crosses(List<PenPoint> way, PenPoint from, PenPoint to, double radius)
    {
        for (int i = 1; i < way.Count; i++)
        {
            // The nearest the two straight pieces come: at one of their ends, unless they cross.
            if (Away(from, way[i - 1], way[i]) <= radius || Away(to, way[i - 1], way[i]) <= radius) return true;
            double d1 = Side(way[i - 1], way[i], from), d2 = Side(way[i - 1], way[i], to), d3 = Side(from, to, way[i - 1]), d4 = Side(from, to, way[i]);
            if (d1 * d2 < 0 && d3 * d4 < 0) return true;
        }
        return false;
    }

    private static double Side(PenPoint a, PenPoint b, PenPoint p) => (b.X - a.X) * (p.Y - a.Y) - (b.Y - a.Y) * (p.X - a.X);

    /// <summary>Whether a place is inside the ways, seen together (a hole is outside).</summary>
    public static bool Inside(IReadOnlyList<PenRun> runs, double x, double y)
    {
        bool inside = false;
        foreach (var run in runs)
            for (int i = 0, j = run.Points.Count - 1; i < run.Points.Count; j = i++)
            {
                PenPoint a = run.Points[i], b = run.Points[j];
                if (a.Y > y != b.Y > y && x < (b.X - a.X) * (y - a.Y) / (b.Y - a.Y) + a.X) inside = !inside;
            }
        return inside;
    }

    /// <summary>
    /// A line that says nothing about the one it stands for: as many points in the same box, going to and fro. For a problem report.
    /// </summary>
    internal static string Made(string line)
    {
        if (Read(line, true, false, out _) is not { } runs) return "0 0, 1 1";
        var all = runs.SelectMany(r => r.Points).ToList();
        double left = all.Min(p => p.X), right = all.Max(p => p.X), top = all.Min(p => p.Y), bottom = all.Max(p => p.Y);
        int n = Math.Clamp(all.Count, 2, 400);
        return Write(Enumerable.Range(0, n).Select(i => new PenPoint(left + (right - left) * i / (n - 1), i % 2 == 0 ? top : bottom)).ToList());
    }
}

/// <summary>Reads the path of an SVG picture ("M 10 10 C …") into ways of the pen.</summary>
internal static class SvgWay
{
    public static IReadOnlyList<PenRun>? Read(string text, bool closed, out string? problem)
    {
        problem = null;
        var runs = new List<PenRun>();
        List<PenPoint>? run = null;
        double x = 0, y = 0, startX = 0, startY = 0, turnX = 0, turnY = 0;
        char last = ' ', now = ' ';
        int at = 0;

        void Space() { while (at < text.Length && (char.IsWhiteSpace(text[at]) || text[at] == ',')) at++; }
        bool More() { Space(); return at < text.Length && (char.IsAsciiDigit(text[at]) || text[at] is '-' or '+' or '.'); }
        double Next()
        {
            Space();
            int from = at;
            if (at < text.Length && text[at] is '-' or '+') at++;
            bool dot = false;
            while (at < text.Length)
            {
                char c = text[at];
                if (char.IsAsciiDigit(c)) { at++; continue; }
                if (c == '.' && !dot) { dot = true; at++; continue; }
                if (c is 'e' or 'E' && at > from) { at++; if (at < text.Length && text[at] is '-' or '+') at++; dot = true; continue; }
                break;
            }
            return DrawnLines.Number(text[from..at], out double v) ? v : throw new FormatException($"a number is missing after \"{text[Math.Max(0, from - 12)..Math.Min(text.Length, from + 1)].Trim()}\"");
        }
        double Flag()
        {
            // The two switches of an arc may stand without anything between them ("0 01 20 20").
            Space();
            return at < text.Length && text[at] is '0' or '1' ? text[at++] - '0' : throw new FormatException("an arc's switches are 0 or 1");
        }
        List<PenPoint> Pen() => run ??= new() { new PenPoint(x, y) };
        void End(bool close)
        {
            if (run is { Count: > 0 }) runs.Add(new PenRun(run, close));
            run = null;
        }
        void Bend(double x1, double y1, double x2, double y2, double x3, double y3)
        {
            DrawnLines.Curve(Pen(), new PenPoint(x, y), new PenPoint(x1, y1), new PenPoint(x2, y2), new PenPoint(x3, y3), 0, 1, 0);
            (turnX, turnY, x, y) = (x2, y2, x3, y3);
        }

        try
        {
            while (true)
            {
                Space();
                if (at >= text.Length) break;
                if (char.IsAsciiLetter(text[at])) now = text[at++];
                else if (now is ' ' or 'Z' or 'z') throw new FormatException($"\"{text[at]}\" stands where a letter (M, L, C …) belongs");
                bool from = char.IsAsciiLetterLower(now);
                double dx = from ? x : 0, dy = from ? y : 0;
                switch (char.ToUpperInvariant(now))
                {
                    case 'M':
                        End(closed);
                        (x, y) = (Next() + dx, Next() + dy);
                        (startX, startY) = (x, y);
                        Pen();
                        now = from ? 'l' : 'L';                                          // more numbers after it are lines
                        last = 'M';
                        continue;
                    case 'L': { var pen = Pen(); (x, y) = (Next() + dx, Next() + dy); pen.Add(new PenPoint(x, y)); break; }
                    case 'H': { var pen = Pen(); x = Next() + dx; pen.Add(new PenPoint(x, y)); break; }
                    case 'V': { var pen = Pen(); y = Next() + dy; pen.Add(new PenPoint(x, y)); break; }
                    case 'C': Bend(Next() + dx, Next() + dy, Next() + dx, Next() + dy, Next() + dx, Next() + dy); break;
                    case 'S':
                    {
                        var (ax, ay) = last is 'C' or 'S' ? (2 * x - turnX, 2 * y - turnY) : (x, y);
                        Bend(ax, ay, Next() + dx, Next() + dy, Next() + dx, Next() + dy);
                        break;
                    }
                    case 'Q' or 'T':
                    {
                        double qx, qy;
                        if (char.ToUpperInvariant(now) == 'Q') (qx, qy) = (Next() + dx, Next() + dy);
                        else (qx, qy) = last is 'Q' or 'T' ? (2 * x - turnX, 2 * y - turnY) : (x, y);
                        double ex = Next() + dx, ey = Next() + dy;
                        Bend(x + (qx - x) * 2 / 3, y + (qy - y) * 2 / 3, ex + (qx - ex) * 2 / 3, ey + (qy - ey) * 2 / 3, ex, ey);
                        (turnX, turnY) = (qx, qy);
                        break;
                    }
                    case 'A':
                    {
                        double rx = Math.Abs(Next()), ry = Math.Abs(Next()), turn = Next(), large = Flag(), sweep = Flag(), ex = Next() + dx, ey = Next() + dy;
                        Arc(Pen(), x, y, rx, ry, turn, large > 0, sweep > 0, ex, ey);
                        (x, y) = (ex, ey);
                        break;
                    }
                    case 'Z':
                        End(true);
                        (x, y) = (startX, startY);
                        break;
                    default: throw new FormatException($"\"{now}\" is not a letter of a path");
                }
                last = char.ToUpperInvariant(now);
                if (run is { Count: > 200_000 }) throw new FormatException("it is too long");
                if (last != 'Z' && !More() && at < text.Length && !char.IsAsciiLetter(text[at])) throw new FormatException($"\"{text[at]}\" does not belong in a path");
            }
            End(closed);
        }
        catch (FormatException ex) { problem = $"its path could not be read: {ex.Message}"; return null; }
        runs.RemoveAll(r => r.Points.Count == 0);
        if (runs.Count == 0) { problem = "its path has no points"; return null; }
        return runs;
    }

    /// <summary>Part of an ellipse, as SVG describes it: from where the pen is, with two half-axes, to an end.</summary>
    private static void Arc(List<PenPoint> way, double x1, double y1, double rx, double ry, double turn, bool large, bool sweep, double x2, double y2)
    {
        if (rx < 1e-9 || ry < 1e-9) { way.Add(new PenPoint(x2, y2)); return; }
        double phi = turn * Math.PI / 180, cos = Math.Cos(phi), sin = Math.Sin(phi), hx = (x1 - x2) / 2, hy = (y1 - y2) / 2;
        double ax = cos * hx + sin * hy, ay = -sin * hx + cos * hy, big = ax * ax / (rx * rx) + ay * ay / (ry * ry);
        if (big > 1) { double k = Math.Sqrt(big); rx *= k; ry *= k; }
        double below = rx * rx * ay * ay + ry * ry * ax * ax;
        double f = below <= 0 ? 0 : Math.Sqrt(Math.Max(0, (rx * rx * ry * ry - below) / below)) * (large == sweep ? -1 : 1);
        double cx1 = f * rx * ay / ry, cy1 = -f * ry * ax / rx, cx = cos * cx1 - sin * cy1 + (x1 + x2) / 2, cy = sin * cx1 + cos * cy1 + (y1 + y2) / 2;
        double from = Math.Atan2((ay - cy1) / ry, (ax - cx1) / rx), to = Math.Atan2((-ay - cy1) / ry, (-ax - cx1) / rx), by = to - from;
        if (sweep && by < 0) by += 2 * Math.PI;
        if (!sweep && by > 0) by -= 2 * Math.PI;
        // As many pieces as keep it round.
        double r = Math.Max(rx, ry), one = 2 * Math.Acos(Math.Clamp(1 - 0.05 / Math.Max(0.05, r), 0.5, 1));
        int n = Math.Clamp((int)Math.Ceiling(Math.Abs(by) / Math.Max(1e-3, one)), 1, 2000);
        for (int i = 1; i <= n; i++)
        {
            double t = from + by * i / n;
            way.Add(i == n ? new PenPoint(x2, y2) : new PenPoint(cx + rx * Math.Cos(t) * cos - ry * Math.Sin(t) * sin, cy + rx * Math.Cos(t) * sin + ry * Math.Sin(t) * cos));
        }
    }
}
