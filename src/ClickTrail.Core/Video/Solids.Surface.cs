using System.Globalization;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace ClickTrail.Core.Video;

/// <summary>The graph of a function of two numbers: a surface over the ground.</summary>
public sealed class SolidSurface
{
    /// <summary>The height over x and y: "x^2 - y^2", "sin(x) cos(y)".</summary>
    public string? F { get; set; }
    /// <summary>From where to where: [-2, 2].</summary>
    [JsonConverter(typeof(NumberListConverter))] public List<double>? X { get; set; }
    /// <summary>From where to where along y: [-2, 2]; without it, as x.</summary>
    [JsonConverter(typeof(NumberListConverter))] public List<double>? Y { get; set; }
    /// <summary>The heights that are shown; without it, all that there are.</summary>
    [JsonConverter(typeof(NumberListConverter))] public List<double>? Z { get; set; }
    /// <summary>"height": coloured by how high it is, with a scale beside it (the usual); or one colour.</summary>
    public string? Color { get; set; }
    /// <summary>Thin lines on it along x and y.</summary>
    public bool? Grid { get; set; }
    /// <summary>How see-through it is: 0 (solid) to 0.9.</summary>
    public double? Clear { get; set; }
    /// <summary>What is written over it; without it, the function.</summary>
    public string? Label { get; set; }
}

/// <summary>A function of x and y. It is read by the reader for one letter: the other letter is put in as a number.</summary>
internal sealed partial class SolidFunction
{
    private readonly string _text;
    private readonly Dictionary<double, Formula?> _rows = new();

    private SolidFunction(string text) => _text = text;

    /// <summary>As people write it: "z = x² − y²".</summary>
    public string Written => "z = " + Tidy(_text);

    public static SolidFunction? Read(string? text, out string? problem)
    {
        problem = null;
        if (string.IsNullOrWhiteSpace(text)) { problem = "write the height over x and y in \"f\": \"x^2 - y^2\"."; return null; }
        string plain = Start().Replace(text.Trim(), "");
        // "xy" is x times y.
        plain = Names().Replace(plain, m => m.Value.Length > 1 && m.Value.All(c => c is 'x' or 'y') ? string.Join(" ", m.Value.ToCharArray()) : m.Value);
        var made = new SolidFunction(plain);
        if (Formula.TryParse(made.With('y', 1.25, false), out var read, out var why) && read!.Variable == 'x') return made;
        problem = why is null ? "a surface is a function of x and y: write it with these two letters." : $"\"f\" is \"{text}\": {why.Replace("the letter is x, n or t", "the letters are x and y", StringComparison.Ordinal)}";
        return null;
    }

    [GeneratedRegex(@"^\s*(z|f\s*\(\s*x\s*,\s*y\s*\))\s*=\s*")] private static partial Regex Start();
    [GeneratedRegex("[A-Za-z_][A-Za-z_0-9]*")] private static partial Regex Names();
    [GeneratedRegex(@"\s*([+=])\s*|(?<=[\w)\]²³])\s*-\s*")] private static partial Regex Signs();
    [GeneratedRegex(@"(?<=\d)\s*\*\s*(?=[a-z(])")] private static partial Regex Times();

    /// <summary>The same words with better signs: x² for x^2, − for -, · for *.</summary>
    public static string Tidy(string text)
    {
        string s = Times().Replace(text.Trim(), "").Replace("^2", "²", StringComparison.Ordinal).Replace("^3", "³", StringComparison.Ordinal).Replace("sqrt", "√", StringComparison.Ordinal).Replace("pi", "π", StringComparison.Ordinal);
        s = Regex.Replace(s, @"√\((\w+)\)", "√$1");
        s = Signs().Replace(s, m => m.Groups[1].Success ? $" {m.Groups[1].Value} " : " − ");
        return s.Replace("-", "−", StringComparison.Ordinal).Replace(" * ", " · ", StringComparison.Ordinal).Replace("*", " · ", StringComparison.Ordinal).Trim();
    }

    private string With(char letter, double value, bool rename) => Names().Replace(_text, m =>
        m.Value.Length > 1 ? m.Value : m.Value[0] == letter ? "(" + value.ToString("0.################", CultureInfo.InvariantCulture) + ")" : rename && m.Value is "y" ? "x" : m.Value);

    /// <summary>Its height; NaN where it has none.</summary>
    public double At(double x, double y)
    {
        if (!_rows.TryGetValue(y, out var row))
        {
            if (_rows.Count > 4000) _rows.Clear();
            _rows[y] = row = Formula.TryParse(With('y', y, false), out var f, out _) ? f : null;
        }
        double z = row?.At(x) ?? double.NaN;
        return double.IsFinite(z) ? z : double.NaN;
    }

    /// <summary>With x held at a number, a function of y alone.</summary>
    public Func<double, double> AcrossY(double x)
    {
        var f = Formula.TryParse(With('x', x, true), out var read, out _) ? read : null;
        return y => f?.At(y) is { } z && double.IsFinite(z) ? z : double.NaN;
    }
}

/// <summary>From the author's numbers to places in the scene: how far each axis goes, and how much room one takes.</summary>
internal sealed class SolidMeasure
{
    public required V3 Low { get; init; }
    public required V3 High { get; init; }
    /// <summary>From one number on an axis to the next.</summary>
    public required V3 Step { get; init; }
    /// <summary>How long 1 is along each axis.</summary>
    public required V3 K { get; init; }
    public required V3 Zero { get; init; }
    /// <summary>The axes run along the edges of a box (for a surface); else through the point of zeros.</summary>
    public bool Framed { get; init; }
    public SolidFunction? Over { get; init; }

    public V3 Map(V3 p) => new((p.X - Zero.X) * K.X, (p.Y - Zero.Y) * K.Y, (p.Z - Zero.Z) * K.Z);
    public V3 Along(V3 d) => new(d.X * K.X, d.Y * K.Y, d.Z * K.Z);

    /// <summary>A place from its numbers; from two, the place on the surface over them.</summary>
    public V3? Place(IReadOnlyList<double> n) =>
        n.Count == 3 ? Map(new(n[0], n[1], n[2])) : n.Count == 2 && Over is { } f && f.At(n[0], n[1]) is var z && !double.IsNaN(z) ? Map(new(n[0], n[1], z)) : null;

    public IReadOnlyList<double> Ticks(int axis) => Plots.Ticks(Low[axis], High[axis], Step[axis]);

    /// <summary>How large the longest axis is in the scene.</summary>
    public const double Longest = 4;

    public static SolidMeasure Of(SolidSurface? surface, SolidFunction? f, SolidAxes? axes)
    {
        static (double, double)? Two(List<double>? r) => r is { Count: 2 } && r[1] > r[0] ? (r[0], r[1]) : null;
        if (surface is not null && f is not null)
        {
            var (x0, x1) = Two(surface.X) ?? (-2, 2);
            var (y0, y1) = Two(surface.Y) ?? Two(surface.X) ?? (-2, 2);
            var (z0, z1) = Two(surface.Z) ?? Heights(f, x0, x1, y0, y1);
            double wx = x1 - x0, wy = y1 - y0, wz = z1 - z0, kx = Longest / wx, ky = Longest / wy;
            // As it is, when that looks well; else each axis gets its own scale.
            if (Math.Max(wx, wy) / Math.Min(wx, wy) < 2.6) kx = ky = Longest / Math.Max(wx, wy);
            double kz = kx == ky && wz * kx is > 1.3 and < 3.5 ? kx : 2.6 / wz;
            return new SolidMeasure
            {
                Low = new(x0, y0, z0), High = new(x1, y1, z1), Step = new(Plots.Nice(wx / 4.2), Plots.Nice(wy / 4.2), Plots.Nice(wz / 4)), K = new(kx, ky, kz),
                Zero = new((x0 + x1) / 2, (y0 + y1) / 2, (z0 + z1) / 2), Framed = true, Over = f,
            };
        }
        var (low, high) = Reach(axes ?? new());
        double most = Math.Max(high.X - low.X, Math.Max(high.Y - low.Y, high.Z - low.Z)), k = Longest / most, step = axes?.Every is > 0 and var every ? every : NetworkFamily.NiceTick(most, 6);
        return new SolidMeasure { Low = low, High = high, Step = new(step, step, step), K = new(k, k, k), Zero = V3.Zero };
    }

    /// <summary>The lowest and the highest height, rounded outwards; where it shoots up without end, only the part that says something.</summary>
    private static (double, double) Heights(SolidFunction f, double x0, double x1, double y0, double y1)
    {
        var all = new List<double>();
        for (int j = 0; j <= 48; j++) for (int i = 0; i <= 48; i++) if (f.At(x0 + (x1 - x0) * i / 48, y0 + (y1 - y0) * j / 48) is var z && !double.IsNaN(z)) all.Add(z);
        if (all.Count == 0) return (-1, 1);
        all.Sort();
        double low = all[0], high = all[^1], a = all[(int)(all.Count * 0.04)], b = all[(int)(all.Count * 0.96)], usual = Math.Max(1e-9, b - a);
        if (high - b > 3 * usual) high = b + usual * 0.5;
        if (a - low > 3 * usual) low = a - usual * 0.5;
        if (high - low < 1e-9) (low, high) = (low - 1, high + 1);
        double step = Plots.Nice((high - low) / 4);
        return (Math.Round(Math.Floor(low / step + 1e-6) * step, 10), Math.Round(Math.Ceiling(high / step - 1e-6) * step, 10));
    }

    /// <summary>How far the axes go when it is not said: a little further than everything that is drawn on them.</summary>
    private static (V3 Low, V3 High) Reach(SolidAxes a)
    {
        var points = new List<V3> { V3.Zero };
        void Add(IReadOnlyList<double>? n) { if (n is { Count: 3 }) points.Add(new(n[0], n[1], n[2])); }
        foreach (var v in a.Vectors) { Add(v.From); if (v.To is { Count: 3 } to) points.Add((v.From is { Count: 3 } f ? new V3(f[0], f[1], f[2]) : V3.Zero) + new V3(to[0], to[1], to[2])); }
        foreach (var p in a.Points) Add(p.At);
        foreach (var l in a.Lines) { Add(l.From); Add(l.To); }
        bool wide = a.Planes.Count > 0 || a.Lines.Any(l => l.Along is not null);
        double most = Math.Max(1, points.Max(p => Math.Max(Math.Abs(p.X), Math.Max(Math.Abs(p.Y), Math.Abs(p.Z)))));
        if (wide) most = Math.Max(most, a.Planes.Select(p => p.Flat() is { } e ? new[] { e.N.X, e.N.Y, e.N.Z }.Where(c => Math.Abs(c) > 1e-9).Select(c => Math.Abs(e.D / c)).DefaultIfEmpty(0).Min() * 1.3 : 0).DefaultIfEmpty(0).Max());
        if (wide) most = Math.Max(most, 3);
        double step = Plots.Nice(most / 4);
        double[] low = new double[3], high = new double[3];
        for (int k = 0; k < 3; k++)
        {
            var given = k == 0 ? a.X : k == 1 ? a.Y : a.Z;
            if (given is { Count: 2 } && given[1] > given[0]) { (low[k], high[k]) = (given[0], given[1]); continue; }
            double lo = points.Min(p => p[k]), hi = points.Max(p => p[k]);
            if (wide) { lo = -most; hi = most; }
            high[k] = Math.Ceiling(Math.Max(hi, most * 0.55) / step + 0.35) * step;
            low[k] = lo < -1e-9 ? Math.Floor(lo / step - 0.35) * step : -step * (most / step > 5 ? 1 : 0.6);
        }
        return (new(low[0], low[1], low[2]), new(high[0], high[1], high[2]));
    }
}

/// <summary>The mesh of a surface, with clean edges where the function ends or leaves the heights that are shown.</summary>
internal static class SolidSurfaces
{
    /// <summary>From low to high: dark blue, green, yellow. Told apart in grey, and by those who see few colours.</summary>
    private static readonly string[] Ramp = { "#443A8F", "#31709E", "#1F9E89", "#79C652", "#F9DC3F" };

    public static string Tone(double share)
    {
        double at = Math.Clamp(share, 0, 1) * (Ramp.Length - 1);
        int k = Math.Min((int)at, Ramp.Length - 2);
        return FigureInks.Mix(Ramp[k], Ramp[k + 1], at - k);
    }

    private readonly record struct One(double X, double Y, double Z, V3 N);

    public static SolidMesh Mesh(SolidFunction f, SolidMeasure m, bool byHeight, bool grid, int parts = 72)
    {
        string key = FormattableString.Invariant($"surface {f.Written} {m.Low}{m.High}{m.K} {byHeight} {grid} {parts}");
        return SolidShapes.Kept(key, _ => Make(f, m, byHeight, grid, parts, key));
    }

    private static SolidMesh Make(SolidFunction f, SolidMeasure m, bool byHeight, bool grid, int parts, string key)
    {
        V3 lo = m.Low, hi = m.High;
        double hx = (hi.X - lo.X) / parts, hy = (hi.Y - lo.Y) / parts;
        One At(double x, double y)
        {
            double z = f.At(x, y);
            if (double.IsNaN(z)) return new(x, y, z, V3.Up);
            // The slope from the values just beside; where there is none on one side, from the other.
            double Slope(double before, double after, double d) => double.IsNaN(before) ? double.IsNaN(after) ? 0 : (after - z) / d : double.IsNaN(after) ? (z - before) / d : (after - before) / (2 * d);
            double dx = hx * 0.05, dy = hy * 0.05, sx = Slope(f.At(x - dx, y), f.At(x + dx, y), dx), sy = Slope(f.At(x, y - dy), f.At(x, y + dy), dy);
            return new(x, y, z, new V3(-sx * m.K.Z / m.K.X, -sy * m.K.Z / m.K.Y, 1).Unit);
        }
        var all = new One[parts + 1, parts + 1];
        for (int j = 0; j <= parts; j++) for (int i = 0; i <= parts; i++) all[i, j] = At(lo.X + hx * i, lo.Y + hy * j);

        var mesh = new MeshMaker();
        int Add(One p)
        {
            double share = (p.Z - lo.Z) / (hi.Z - lo.Z);
            if (byHeight) mesh.Paint(Tone(share)); else mesh.Paint(null);
            return mesh.Point(m.Map(new(p.X, p.Y, p.Z)), p.N, (p.X - lo.X) / (hi.X - lo.X), (p.Y - lo.Y) / (hi.Y - lo.Y));
        }
        var known = new int[parts + 1, parts + 1];
        bool Fits(One p) => !double.IsNaN(p.Z) && p.Z >= lo.Z - 1e-9 && p.Z <= hi.Z + 1e-9;
        // The last place with a height on the way to one without.
        One Last(One with, One without)
        {
            double a = 0, b = 1;
            for (int k = 0; k < 26; k++) { double mid = (a + b) / 2; if (double.IsNaN(f.At(with.X + (without.X - with.X) * mid, with.Y + (without.Y - with.Y) * mid))) b = mid; else a = mid; }
            return At(with.X + (without.X - with.X) * a, with.Y + (without.Y - with.Y) * a);
        }
        static One Mix(One a, One b, double s) => new(a.X + (b.X - a.X) * s, a.Y + (b.Y - a.Y) * s, a.Z + (b.Z - a.Z) * s, (a.N + (b.N - a.N) * s).Unit);
        List<One> Clipped(List<One> way, double level, bool below)
        {
            var made = new List<One>();
            for (int k = 0; k < way.Count; k++)
            {
                One a = way[k], b = way[(k + 1) % way.Count];
                bool ia = below ? a.Z <= level : a.Z >= level, ib = below ? b.Z <= level : b.Z >= level;
                if (ia) made.Add(a);
                if (ia != ib) made.Add(Mix(a, b, (level - a.Z) / (b.Z - a.Z)));
            }
            return made;
        }
        for (int j = 0; j < parts; j++)
            for (int i = 0; i < parts; i++)
            {
                var cell = new[] { (i, j), (i + 1, j), (i + 1, j + 1), (i, j + 1) };
                if (cell.All(c => Fits(all[c.Item1, c.Item2])))
                {
                    int One_((int I, int J) c) { ref int at = ref known[c.I, c.J]; if (at == 0) at = Add(all[c.I, c.J]) + 1; return at - 1; }
                    mesh.Quad(One_(cell[0]), One_(cell[1]), One_(cell[2]), One_(cell[3]));
                    continue;
                }
                foreach (var three in new[] { new[] { cell[0], cell[1], cell[2] }, new[] { cell[0], cell[2], cell[3] } })
                {
                    var way = new List<One>();
                    for (int k = 0; k < 3; k++)
                    {
                        One a = all[three[k].Item1, three[k].Item2], b = all[three[(k + 1) % 3].Item1, three[(k + 1) % 3].Item2];
                        bool ia = !double.IsNaN(a.Z), ib = !double.IsNaN(b.Z);
                        if (ia) way.Add(a);
                        if (ia != ib) way.Add(ia ? Last(a, b) : Last(b, a));
                    }
                    if (way.Count < 3) continue;
                    way = Clipped(Clipped(way, hi.Z, true), lo.Z, false);
                    if (way.Count < 3) continue;
                    var at = way.Select(Add).ToList();
                    for (int k = 2; k < at.Count; k++) mesh.Triangle(at[0], at[k - 1], at[k]);
                }
            }
        // Lines on it: every sixth one, and its own edges.
        for (int k = 0; k <= parts; k += 6)
        {
            bool edge = k == 0 || k == parts;
            if (!grid && !edge) continue;
            foreach (bool along in new[] { true, false })
                foreach (var piece in Pieces(Enumerable.Range(0, parts + 1).Select(n => along ? all[n, k] : all[k, n]).Select(p => (p.X, p.Y, p.Z)).ToList(), lo.Z, hi.Z, (a, b) => { var p = Last(new(a.X, a.Y, a.Z, V3.Up), new(b.X, b.Y, b.Z, V3.Up)); return (p.X, p.Y, p.Z); }))
                    mesh.Edge(piece.Select(m.Map).ToList(), guide: !edge);
        }
        return mesh.Done(key, bent: true, sheet: true);
    }

    /// <summary>A line over the ground in the pieces that are seen: without the stretches that have no height or lie above or below what is shown.</summary>
    public static List<List<V3>> Pieces(List<(double X, double Y, double Z)> line, double low, double high, Func<(double X, double Y, double Z), (double X, double Y, double Z), (double X, double Y, double Z)>? last = null)
    {
        var made = new List<List<V3>>();
        List<V3>? now = null;
        void Point((double X, double Y, double Z) p) { if (now is null) made.Add(now = new()); now.Add(new(p.X, p.Y, p.Z)); }
        for (int k = 0; k + 1 < line.Count; k++)
        {
            var (a, b) = (line[k], line[k + 1]);
            bool na = double.IsNaN(a.Z), nb = double.IsNaN(b.Z);
            if (na && nb) { now = null; continue; }
            if (na != nb)
            {
                if (last is null) { now = null; continue; }
                var end = last(na ? b : a, na ? a : b);
                if (na) { a = end; now = null; } else b = end;
            }
            // The share of this stretch that lies between the two heights.
            double from = 0, to = 1, d = b.Z - a.Z;
            if (Math.Abs(d) < 1e-300) { if (a.Z < low || a.Z > high) { now = null; continue; } }
            else { double p = (low - a.Z) / d, q = (high - a.Z) / d; (from, to) = (Math.Max(from, Math.Min(p, q)), Math.Min(to, Math.Max(p, q))); }
            if (from >= to) { now = null; continue; }
            (double, double, double) On(double s) => (a.X + (b.X - a.X) * s, a.Y + (b.Y - a.Y) * s, a.Z + d * s);
            if (from > 0) now = null;
            if (now is null) Point(On(from));
            Point(On(to));
            if (to < 1 || nb) now = null;
        }
        return made.Where(p => p.Count > 1).ToList();
    }

    /// <summary>The lines along which the surface is that high, joined into long ones.</summary>
    public static List<(List<V3> Points, bool Closed)> Level(SolidFunction f, SolidMeasure m, double z, int parts = 96)
    {
        double X(int i) => m.Low.X + (m.High.X - m.Low.X) * i / parts;
        double Y(int j) => m.Low.Y + (m.High.Y - m.Low.Y) * j / parts;
        var v = new double[parts + 1, parts + 1];
        for (int j = 0; j <= parts; j++) for (int i = 0; i <= parts; i++) { double h = f.At(X(i), Y(j)) - z; v[i, j] = h == 0 ? 1e-12 : h; }
        // Each place where it passes the height on a side of a cell has its own number; every cell joins two of them.
        var at = new Dictionary<(int, int, bool), V3>();
        var next = new Dictionary<(int, int, bool), List<(int, int, bool)>>();
        (int, int, bool)? Side(int i, int j, bool across)
        {
            double a = v[i, j], b = across ? v[i + 1, j] : v[i, j + 1];
            if (double.IsNaN(a) || double.IsNaN(b) || a > 0 == b > 0) return null;
            // Nearer than a straight line would be: halved a few times with the function itself.
            double lo = 0, hi = 1;
            for (int k = 0; k < 18; k++) { double mid = (lo + hi) / 2, h = f.At(X(i) + (across ? (X(i + 1) - X(i)) * mid : 0), Y(j) + (across ? 0 : (Y(j + 1) - Y(j)) * mid)) - z; if (h > 0 == a > 0) lo = mid; else hi = mid; }
            at[(i, j, across)] = new(X(i) + (across ? (X(i + 1) - X(i)) * lo : 0), Y(j) + (across ? 0 : (Y(j + 1) - Y(j)) * lo), z);
            return (i, j, across);
        }
        void Join((int, int, bool) a, (int, int, bool) b)
        {
            foreach (var (p, q) in new[] { (a, b), (b, a) }) { if (!next.TryGetValue(p, out var list)) next[p] = list = new(); list.Add(q); }
        }
        for (int j = 0; j < parts; j++)
            for (int i = 0; i < parts; i++)
            {
                var sides = new[] { Side(i, j, true), Side(i + 1, j, false), Side(i, j + 1, true), Side(i, j, false) }.Where(s => s is not null).Select(s => s!.Value).ToList();
                if (sides.Count == 2) Join(sides[0], sides[1]);
                else if (sides.Count == 4)
                {
                    // Two lines in one cell: which ones belong together is seen at its middle.
                    bool up = (v[i, j] + v[i + 1, j] + v[i + 1, j + 1] + v[i, j + 1]) / 4 > 0 == v[i, j] > 0;
                    if (up) { Join(sides[0], sides[1]); Join(sides[2], sides[3]); } else { Join(sides[0], sides[3]); Join(sides[1], sides[2]); }
                }
            }
        var made = new List<(List<V3>, bool)>();
        var done = new HashSet<(int, int, bool)>();
        foreach (var start in next.Keys.OrderBy(k => next[k].Count).ThenBy(k => k))
        {
            if (!done.Add(start)) continue;
            var line = new List<V3> { m.Map(at[start]) };
            var now = start;
            bool closed = false;
            while (true)
            {
                var on = next[now].Where(n => !done.Contains(n)).Cast<(int, int, bool)?>().FirstOrDefault();
                if (on is not { } to) { closed = line.Count > 2 && next[now].Contains(start); break; }
                done.Add(to);
                line.Add(m.Map(at[to]));
                now = to;
            }
            if (line.Count > 1) made.Add((line, closed));
        }
        return made;
    }
}
