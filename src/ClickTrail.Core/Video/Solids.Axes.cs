using System.Globalization;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace ClickTrail.Core.Video;

/// <summary>Axes in space, and what is drawn on them.</summary>
public sealed class SolidAxes
{
    /// <summary>From where to where each axis goes: [-4, 4]; without it, far enough for everything on it.</summary>
    [JsonConverter(typeof(NumberListConverter))] public List<double>? X { get; set; }
    /// <summary>From where to where the y axis goes.</summary>
    [JsonConverter(typeof(NumberListConverter))] public List<double>? Y { get; set; }
    /// <summary>From where to where the z axis goes.</summary>
    [JsonConverter(typeof(NumberListConverter))] public List<double>? Z { get; set; }
    /// <summary>What the axes are called: x, y and z.</summary>
    public List<string> Names { get; set; } = new();
    /// <summary>From one number on them to the next.</summary>
    public double? Every { get; set; }
    /// <summary>Numbers on the axes.</summary>
    public bool? Numbers { get; set; }
    /// <summary>A faint grid on the ground of x and y.</summary>
    public bool? Grid { get; set; }
    /// <summary>Arrows from one place to another.</summary>
    public List<SolidVector> Vectors { get; set; } = new();
    /// <summary>Points at their places.</summary>
    public List<SolidDot> Points { get; set; } = new();
    /// <summary>Straight lines without ends.</summary>
    public List<SolidStraight> Lines { get; set; } = new();
    /// <summary>Flat planes, by their equation or their places.</summary>
    public List<SolidPlane> Planes { get; set; } = new();
}

/// <summary>An arrow: from the point of zeros, or from a place, so many steps along each axis.</summary>
public sealed class SolidVector
{
    /// <summary>Its name, for steps and beside it; without one, a, b and so on.</summary>
    public string? Name { get; set; }
    /// <summary>[2, 1, 3]: so far along x, y and z.</summary>
    [JsonConverter(typeof(NumberListConverter))] public List<double>? To { get; set; }
    /// <summary>Where it begins; without it, at zero.</summary>
    [JsonConverter(typeof(NumberListConverter))] public List<double>? From { get; set; }
    /// <summary>Its colour.</summary>
    public string? Color { get; set; }
    /// <summary>What is written at it instead of its name.</summary>
    public string? Label { get; set; }
    /// <summary>Dashed lines show how far it goes along each axis.</summary>
    public bool Parts { get; set; }
}

/// <summary>A point: [x, y, z]; over a surface, [x, y] is enough.</summary>
public sealed class SolidDot
{
    /// <summary>Its name, for steps and beside it; without one, A, B and so on.</summary>
    public string? Name { get; set; }
    /// <summary>Where it is: [x, y, z]; over a surface, [x, y] is enough.</summary>
    [JsonConverter(typeof(NumberListConverter))] public List<double>? At { get; set; }
    /// <summary>Its colour.</summary>
    public string? Color { get; set; }
    /// <summary>What is written at it; without it, its name and its numbers.</summary>
    public string? Label { get; set; }
    /// <summary>Dashed lines lead down to the ground and on to the axes.</summary>
    public bool Parts { get; set; }
}

/// <summary>A straight line without ends, through two places, or from one along a direction.</summary>
public sealed class SolidStraight
{
    /// <summary>Its name, for steps and beside it; without one, g, h and so on.</summary>
    public string? Name { get; set; }
    /// <summary>A place on it: [x, y, z].</summary>
    [JsonConverter(typeof(NumberListConverter))] public List<double>? From { get; set; }
    /// <summary>Another place on it; or give "along".</summary>
    [JsonConverter(typeof(NumberListConverter))] public List<double>? To { get; set; }
    /// <summary>Its direction, instead of a second place.</summary>
    [JsonConverter(typeof(NumberListConverter))] public List<double>? Along { get; set; }
    /// <summary>Its colour.</summary>
    public string? Color { get; set; }
    /// <summary>What is written at it instead of its name.</summary>
    public string? Label { get; set; }

    internal (V3 At, V3 Along)? Way() => From is { Count: 3 } f && (Along is { Count: 3 } a ? new V3(a[0], a[1], a[2]) : To is { Count: 3 } t ? new V3(t[0] - f[0], t[1] - f[1], t[2] - f[2]) : V3.Zero) is { Length: > 1e-9 } d ? (new(f[0], f[1], f[2]), d) : null;
}

/// <summary>A plane: by its equation, or through a place and square to a direction, or through three places.</summary>
public sealed partial class SolidPlane
{
    /// <summary>Its name, for steps and beside it; without one, E, F and so on.</summary>
    public string? Name { get; set; }
    /// <summary>"x + 2y - z = 4".</summary>
    public string? Is { get; set; }
    /// <summary>A place on it, with "normal".</summary>
    [JsonConverter(typeof(NumberListConverter))] public List<double>? At { get; set; }
    /// <summary>The direction it is square to.</summary>
    [JsonConverter(typeof(NumberListConverter))] public List<double>? Normal { get; set; }
    /// <summary>Three places on it: [[1, 0, 0], [0, 2, 0], [0, 0, 3]].</summary>
    public List<List<double>> Through { get; set; } = new();
    /// <summary>Its colour.</summary>
    public string? Color { get; set; }
    /// <summary>What is written at it; without it, its name and its equation.</summary>
    public string? Label { get; set; }

    [GeneratedRegex(@"\G\s*([+\-−]?)\s*(\d+(?:\.\d+)?(?:\s*/\s*\d+(?:\.\d+)?)?)?\s*[*·]?\s*([xyz])?")] private static partial Regex Term();

    /// <summary>The plane of an equation in which x, y and z stand alone: "2x - y = 3z + 1".</summary>
    internal static (V3 N, double D)? Read(string? text)
    {
        if (text?.Split('=') is not { Length: 2 } sides) return null;
        double[] n = new double[3];
        double d = 0;
        for (int s = 0; s < 2; s++)
        {
            int at = 0;
            string side = sides[s].Trim();
            if (side.Length == 0) return null;
            for (int first = 0; at < side.Length; first++)
            {
                var m = Term().Match(side, at);
                if (!m.Success || m.Length == 0 || !m.Groups[2].Success && !m.Groups[3].Success || first > 0 && m.Groups[1].Length == 0) return null;
                double v = 1;
                if (m.Groups[2].Success)
                {
                    var parts = m.Groups[2].Value.Split('/');
                    v = double.Parse(parts[0], CultureInfo.InvariantCulture) / (parts.Length > 1 ? double.Parse(parts[1], CultureInfo.InvariantCulture) : 1);
                }
                if (m.Groups[1].Value is "-" or "−") v = -v;
                if (s == 1) v = -v;
                if (m.Groups[3].Success) n["xyz".IndexOf(m.Groups[3].Value[0])] += v; else d -= v;
                at = m.Index + m.Length;
                while (at < side.Length && side[at] == ' ') at++;
            }
        }
        V3 normal = new(n[0], n[1], n[2]);
        return normal.Length < 1e-12 ? null : (normal, d);
    }

    /// <summary>Its direction and how far along it lies, as they are given (whole numbers stay whole); null when they do not make a plane.</summary>
    internal (V3 N, double D)? Flat()
    {
        if (Is is { Length: > 0 }) return Read(Is);
        if (Normal is { Count: 3 } n && new V3(n[0], n[1], n[2]) is { Length: > 1e-9 } normal) return (normal, At is { Count: 3 } a ? normal.Dot(new(a[0], a[1], a[2])) : 0);
        if (Through.Count == 3 && Through.All(p => p is { Count: 3 }))
        {
            V3 p = new(Through[0][0], Through[0][1], Through[0][2]), q = new(Through[1][0], Through[1][1], Through[1][2]), r = new(Through[2][0], Through[2][1], Through[2][2]);
            var square = (q - p).Cross(r - p);
            if (square.Length > 1e-9) { square = SolidMeetings.Small(square); return (square, square.Dot(p)); }
        }
        return null;
    }
}

/// <summary>Where planes and lines meet, worked out, and written with numbers as small as they can be.</summary>
internal static class SolidMeetings
{
    /// <summary>The same direction in the smallest whole numbers, when there are some; else with its largest part 1.</summary>
    public static V3 Small(V3 d)
    {
        double most = Math.Max(Math.Abs(d.X), Math.Max(Math.Abs(d.Y), Math.Abs(d.Z)));
        if (most < 1e-12) return d;
        for (int k = 1; k <= 60; k++)
        {
            var s = d * (k / most);
            // The largest part is k then: are the others whole too?
            if (Math.Abs(s.X - Math.Round(s.X)) < 1e-7 && Math.Abs(s.Y - Math.Round(s.Y)) < 1e-7 && Math.Abs(s.Z - Math.Round(s.Z)) < 1e-7) return new(Math.Round(s.X) + 0.0, Math.Round(s.Y) + 0.0, Math.Round(s.Z) + 0.0);
        }
        return d / most;
    }

    /// <summary>A number as it is written by hand: whole, or a fraction with a small denominator, else with two decimals.</summary>
    public static string Number(double v)
    {
        if (Math.Abs(v - Math.Round(v)) < 1e-9) return Solids.Number(Math.Round(v) + 0.0);
        if (Math.Abs(v * 100 - Math.Round(v * 100)) < 1e-7) return Solids.Number(v, 2);
        for (int k = 3; k <= 12; k++) if (Math.Abs(v * k - Math.Round(v * k)) < 1e-9) return Solids.Number(Math.Round(v * k)) + "/" + k;
        return Solids.Number(v, 2);
    }

    public static string Written(V3 p) => $"({Number(p.X)}, {Number(p.Y)}, {Number(p.Z)})";

    /// <summary>The line in both planes: a place on it with plain numbers, and its direction; null when they are parallel.</summary>
    public static (V3 At, V3 Along)? Line((V3 N, double D) a, (V3 N, double D) b)
    {
        var along = a.N.Cross(b.N);
        if (along.Length < 1e-9 * a.N.Length * b.N.Length) return null;
        along = Small(along);
        // Where it goes through one of the three walls: the one with the plainest numbers.
        V3? best = null;
        double least = double.PositiveInfinity;
        for (int k = 0; k < 3; k++)
        {
            if (Math.Abs(along[k]) < 1e-9) continue;
            int i = (k + 1) % 3, j = (k + 2) % 3;
            double det = a.N[i] * b.N[j] - a.N[j] * b.N[i];
            if (Math.Abs(det) < 1e-12) continue;
            var at = V3.Zero.With(i, (a.D * b.N[j] - a.N[j] * b.D) / det).With(j, (a.N[i] * b.D - a.D * b.N[i]) / det);
            double cost = Enumerable.Range(0, 3).Sum(c => (Math.Abs(at[c] - Math.Round(at[c])) < 1e-9 ? 0 : 100) + Math.Abs(at[c]));
            if (cost < least - 1e-9) (best, least) = (at, cost);
        }
        return (best!.Value, along);
    }

    /// <summary>Where a line meets a plane; null when it runs beside it.</summary>
    public static V3? Point((V3 At, V3 Along) line, (V3 N, double D) plane)
    {
        double turn = line.Along.Dot(plane.N);
        return Math.Abs(turn) < 1e-9 * line.Along.Length * plane.N.Length ? null : line.At + line.Along * ((plane.D - line.At.Dot(plane.N)) / turn);
    }

    /// <summary>Where two lines meet; null when they pass each other.</summary>
    public static V3? Point((V3 At, V3 Along) a, (V3 At, V3 Along) b)
    {
        var square = a.Along.Cross(b.Along);
        if (square.Length < 1e-9) return null;
        var between = b.At - a.At;
        if (Math.Abs(between.Dot(square.Unit)) > 1e-7 * Math.Max(1, between.Length)) return null;
        return a.At + a.Along * (between.Cross(b.Along).Dot(square) / square.Dot(square));
    }

    /// <summary>The part of a line that lies in a box.</summary>
    public static (V3 A, V3 B)? In(V3 at, V3 along, V3 low, V3 high)
    {
        double from = double.NegativeInfinity, to = double.PositiveInfinity;
        for (int k = 0; k < 3; k++)
        {
            if (Math.Abs(along[k]) < 1e-12) { if (at[k] < low[k] - 1e-9 || at[k] > high[k] + 1e-9) return null; continue; }
            double p = (low[k] - at[k]) / along[k], q = (high[k] - at[k]) / along[k];
            (from, to) = (Math.Max(from, Math.Min(p, q)), Math.Min(to, Math.Max(p, q)));
        }
        return from < to ? (at + along * from, at + along * to) : null;
    }

    /// <summary>The part of a plane that lies in a box: its corners, in order round it.</summary>
    public static IReadOnlyList<V3> In((V3 N, double D) plane, V3 low, V3 high)
    {
        var found = new List<V3>();
        double size = (high - low).Length;
        void Add(V3 p) { if (!found.Any(q => (p - q).Length < size * 1e-7)) found.Add(p); }
        for (int k = 0; k < 3; k++)
            for (int c = 0; c < 4; c++)
            {
                int i = (k + 1) % 3, j = (k + 2) % 3;
                var a = V3.Zero.With(k, low[k]).With(i, (c & 1) == 0 ? low[i] : high[i]).With(j, (c & 2) == 0 ? low[j] : high[j]);
                double turn = plane.N[k];
                if (Math.Abs(turn) < 1e-12) continue;
                double at = (plane.D - plane.N.Dot(a.With(k, 0))) / turn;
                if (at >= low[k] - size * 1e-9 && at <= high[k] + size * 1e-9) Add(a.With(k, at));
            }
        if (found.Count < 3) return Array.Empty<V3>();
        var middle = found.Aggregate(V3.Zero, (s, p) => s + p) / found.Count;
        V3 x = (found[0] - middle).Unit, y = plane.N.Unit.Cross(x);
        return found.OrderBy(p => Math.Atan2((p - middle).Dot(y), (p - middle).Dot(x))).ToList();
    }
}

/// <summary>Axes, and on them a surface, vectors, points, lines and planes.</summary>
internal sealed class SolidAxesView : SolidView
{
    private SolidMeasure _m = null!;
    private readonly Dictionary<string, (V3 N, double D)> _planes = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (V3 At, V3 Along)> _lines = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<char, (NumberTrack At, SolidThing Thing)> _slices = new();
    private int _colours;

    private static V3? Of(IReadOnlyList<double>? n) => n is { Count: 3 } ? new V3(n[0], n[1], n[2]) : null;
    private string Next() => $"c{_colours++ % 8 + 1}";

    public override void Build(SolidStage stage)
    {
        var (surface, axes) = (stage.Solid.Surface, stage.Solid.Axes ?? new());
        var f = surface is null ? null : SolidFunction.Read(surface.F, out _);
        _m = SolidMeasure.Of(surface, f, stage.Solid.Axes);
        stage.Measure = _m;
        if (stage.Solid.Ground is null) stage.Floor = _m.Framed ? SolidFloor.Shadow : SolidFloor.None;
        stage.Level = _m.Map(_m.Low).Z;
        // As it is drawn on paper: x comes towards the viewer, y goes to the right, z up.
        stage.View = _m.Framed ? (122, 26) : Best(axes);
        stage.Slim = true;
        if (_m.Framed) Framed(stage, axes); else Crossed(stage, axes);
        if (surface is not null && f is not null) Surface(stage, surface, f);
        foreach (var (v, k) in axes.Vectors.Select((v, k) => (v, k))) Vector(stage, v, k);
        foreach (var (l, k) in axes.Lines.Select((l, k) => (l, k)))
        {
            if (l.Way() is not { } way) continue;
            string name = l.Name ?? ((char)('g' + k)).ToString();
            _lines[name] = way;
            Straight(stage, name, way, l.Color ?? Next(), l.Label ?? name, 0.017);
        }
        _flats = axes.Planes.Select(p => p.Flat()).Where(p => p is not null).Select(p => p!.Value).ToList();
        foreach (var (p, k) in axes.Planes.Select((p, k) => (p, k)))
        {
            if (p.Flat() is not { } plane) continue;
            string name = p.Name ?? ((char)('E' + k)).ToString();
            _planes[name] = plane;
            Plane(stage, name, plane, p.Color ?? Next(), p.Label ?? (p.Is is { Length: > 0 } text ? $"{name}: {SolidFunction.Tidy(text)}" : name));
        }
        foreach (var (p, k) in axes.Points.Select((p, k) => (p, k))) Dot(stage, p, k);
    }

    /// <summary>From where the arrows are not seen from their ends, nor the planes from their edges.</summary>
    internal static (double Around, double Above) Best(SolidAxes axes)
    {
        const double around = 126, above = 19;
        var ways = axes.Vectors.Select(v => Of(v.To)).Concat(axes.Lines.Select(l => l.Way()?.Along)).Where(v => v is { Length: > 1e-9 }).Select(v => v!.Value.Unit).ToList();
        var flats = axes.Planes.Select(p => p.Flat()).Where(p => p is not null).Select(p => p!.Value.N.Unit).ToList();
        double Cost(double a, double b)
        {
            V3 eye = SolidEye.Way(a, b), across = eye.Cross(V3.Up).Unit, rise = across.Cross(eye);
            double cost = Math.Abs(a - around) / 90 + Math.Abs(b - above) / 45;
            var seen = ways.Select(w => (X: w.Dot(across), Y: w.Dot(rise))).ToList();
            foreach (var (x, y) in seen) cost += 3 * Math.Max(0, 0.62 - Math.Sqrt(x * x + y * y));
            for (int i = 0; i < seen.Count; i++) for (int j = i + 1; j < seen.Count; j++)
            {
                double turn = Math.Abs(Math.Atan2(seen[i].X * seen[j].Y - seen[i].Y * seen[j].X, seen[i].X * seen[j].X + seen[i].Y * seen[j].Y)) * 180 / Math.PI;
                cost += Math.Max(0, 18 - turn) / 18;
            }
            foreach (var n in flats) cost += 3 * Math.Max(0, 0.36 - Math.Abs(n.Dot(eye)));
            return cost;
        }
        return Enumerable.Range(0, 13).SelectMany(i => Enumerable.Range(0, 6).Select(j => (Around: 102 + 4.0 * i, Above: 11 + 4.0 * j))).MinBy(p => Cost(p.Around, p.Above));
    }

    // ------------------------------------------------------------------ the axes

    private static SolidTag Number(SolidStage stage, string text, Func<double, V3> place, bool name = false) => new()
    {
        Name = "axes", Text = text, Upon = true, Inside = true, Size = name ? 30 : 23, Font = name ? "semibold" : "regular", Ink = name ? stage.LabelInk : stage.QuietInk, Place = place, Middle = place,
    };

    private string Named(SolidAxes a, int k) => k < a.Names.Count ? a.Names[k] : "xyz"[k].ToString();

    /// <summary>Along the edges of the box that lie nearest to the viewer, wherever the camera is.</summary>
    private void Framed(SolidStage stage, SolidAxes axes)
    {
        V3 lo = _m.Map(_m.Low), hi = _m.Map(_m.High);
        double Side(double t) => stage.Eye.Side(t) * Math.PI / 180;
        (double Y, double Out) EdgeX(double t) => Math.Cos(Side(t)) > 0 ? (lo.Y, -1) : (hi.Y, 1);
        (double X, double Out) EdgeY(double t) => Math.Sin(Side(t)) > 0 ? (hi.X, 1) : (lo.X, -1);
        (double X, double Y) EdgeZ(double t) => (Math.Cos(Side(t)) > 0 ? lo.X : hi.X, Math.Sin(Side(t)) > 0 ? lo.Y : hi.Y);
        V3 Left(double t) => new(-Math.Cos(Side(t)), -Math.Sin(Side(t)), 0);
        var xs = _m.Ticks(0).Select(v => _m.Map(new(v, 0, 0)).X).ToList();
        var ys = _m.Ticks(1).Select(v => _m.Map(new(0, v, 0)).Y).ToList();
        var zs = _m.Ticks(2).Select(v => _m.Map(new(0, 0, v)).Z).ToList();
        var still = new List<SolidLine>();
        if (axes.Grid ?? true)
        {
            foreach (double x in xs) still.Add(new SolidLine(new V3[] { new(x, lo.Y, lo.Z), new(x, hi.Y, lo.Z) }, stage.QuietInk, 1.5) { Opacity = 0.42 });
            foreach (double y in ys) still.Add(new SolidLine(new V3[] { new(lo.X, y, lo.Z), new(hi.X, y, lo.Z) }, stage.QuietInk, 1.5) { Opacity = 0.42 });
        }
        still.Add(new SolidLine(new V3[] { new(lo.X, lo.Y, lo.Z), new(hi.X, lo.Y, lo.Z), new(hi.X, hi.Y, lo.Z), new(lo.X, hi.Y, lo.Z) }, stage.QuietInk, 1.8) { Closed = true, Opacity = 0.7 });
        stage.Things.Add(new SolidThing
        {
            Name = "axes", Said = "axes", Quiets = false, Grows = false,
            Reach = _ => new[] { lo, hi }.SelectMany(a => new[] { lo, hi }.SelectMany(b => new[] { new V3(a.X + Math.Sign(a.X) * 0.3, b.Y + Math.Sign(b.Y) * 0.3, lo.Z - 0.25), new V3(a.X, b.Y, hi.Z) })),
            Local = t =>
            {
                var lines = new List<SolidLine>(still);
                void Line(V3 a, V3 b, double wide) => lines.Add(new SolidLine(new[] { a, b }, stage.LabelInk, wide));
                var (y, oy) = EdgeX(t);
                var (x, ox) = EdgeY(t);
                var (zx, zy) = EdgeZ(t);
                var left = Left(t);
                Line(new(lo.X, y, lo.Z), new(hi.X, y, lo.Z), 2.6);
                Line(new(x, lo.Y, lo.Z), new(x, hi.Y, lo.Z), 2.6);
                Line(new(zx, zy, lo.Z), new(zx, zy, hi.Z), 2.6);
                foreach (double v in xs) Line(new(v, y, lo.Z), new(v, y + oy * 0.08, lo.Z), 2.2);
                foreach (double v in ys) Line(new(x, v, lo.Z), new(x + ox * 0.08, v, lo.Z), 2.2);
                foreach (double v in zs) Line(new(zx, zy, v), new V3(zx, zy, v) + left * 0.08, 2.2);
                return new(Array.Empty<SolidPart>(), lines);
            },
        });
        if (axes.Numbers ?? true)
        {
            foreach (double v in _m.Ticks(0)) stage.Tags.Add(Number(stage, Solids.Number(v), t => { var (y, o) = EdgeX(t); return new(_m.Map(new(v, 0, 0)).X, y + o * 0.22, lo.Z - 0.12); }));
            foreach (double v in _m.Ticks(1)) stage.Tags.Add(Number(stage, Solids.Number(v), t => { var (x, o) = EdgeY(t); return new(x + o * 0.22, _m.Map(new(0, v, 0)).Y, lo.Z - 0.12); }));
            foreach (double v in _m.Ticks(2)) stage.Tags.Add(Number(stage, Solids.Number(v), t => { var (x, y) = EdgeZ(t); return new V3(x, y, _m.Map(new(0, 0, v)).Z) + Left(t) * 0.24; }));
        }
        stage.Tags.Add(Number(stage, Named(axes, 0), t => { var (y, o) = EdgeX(t); return new((lo.X + hi.X) / 2, y + o * 0.55, lo.Z - 0.24); }, true));
        stage.Tags.Add(Number(stage, Named(axes, 1), t => { var (x, o) = EdgeY(t); return new(x + o * 0.55, (lo.Y + hi.Y) / 2, lo.Z - 0.24); }, true));
        stage.Tags.Add(Number(stage, Named(axes, 2), t => { var (x, y) = EdgeZ(t); return new V3(x, y, hi.Z + 0.22); }, true));
    }

    /// <summary>Through the point of zeros, with arrow heads.</summary>
    private void Crossed(SolidStage stage, SolidAxes axes)
    {
        V3 lo = _m.Map(_m.Low), hi = _m.Map(_m.High);
        V3 Left(double t) { double a = stage.Eye.Side(t) * Math.PI / 180; return new(-Math.Cos(a), -Math.Sin(a), 0); }
        var parts = new List<SolidPart>();
        var lines = new List<SolidLine>();
        for (int k = 0; k < 3; k++)
        {
            V3 a = V3.Zero.With(k, lo[k]), b = V3.Zero.With(k, hi[k] + 0.12);
            lines.Add(new SolidLine(new[] { a, b }, stage.LabelInk, 2.8));
            parts.Add(SolidShapesView.Tip(b + V3.Zero.With(k, 0.1), V3.Zero.With(k, 1), 0.17) with { Color = (stage.LabelInk, stage.LabelInk, 1), Lines = 0, Plain = true, Casts = false });
            if (axes.Numbers == false) continue;
            int axis = k;
            foreach (double v in _m.Ticks(k))
            {
                if (v == 0) continue;
                V3 at = V3.Zero.With(k, v * _m.K[k]), across = k == 2 ? V3.Right : V3.Up;
                lines.Add(new SolidLine(k == 2 ? new[] { at - new V3(0.045, 0.045, 0), at + new V3(0.045, 0.045, 0) } : new[] { at - across * 0.05, at + across * 0.05 }, stage.LabelInk, 2.2));
                stage.Tags.Add(Number(stage, Solids.Number(v), t => at + (axis == 2 ? Left(t) * 0.2 : V3.Up * -0.18)));
            }
        }
        if (axes.Grid ?? true)
            for (int k = 0; k < 2; k++)
                foreach (double v in _m.Ticks(k))
                    if (v != 0) lines.Add(new SolidLine(new[] { V3.Zero.With(k, v * _m.K[k]).With(1 - k, lo[1 - k]), V3.Zero.With(k, v * _m.K[k]).With(1 - k, hi[1 - k]) }, stage.QuietInk, 1.4) { Opacity = 0.32 });
        var local = new SolidLocal(parts, lines);
        stage.Things.Add(new SolidThing { Name = "axes", Said = "axes", Quiets = false, Grows = false, Local = _ => local, Reach = _ => new[] { lo - new V3(0.1, 0.1, 0.15), hi + new V3(0.55, 0.55, 0.6) }.SelectMany(a => new[] { V3.Zero.With(0, a.X), V3.Zero.With(1, a.Y), V3.Zero.With(2, a.Z) }).Concat(axes.Grid ?? true ? new V3[] { new(lo.X, lo.Y, 0), new(hi.X, lo.Y, 0), new(hi.X, hi.Y, 0), new(lo.X, hi.Y, 0) } : Array.Empty<V3>()) });
        for (int k = 0; k < 3; k++) { V3 end = V3.Zero.With(k, hi[k] + 0.42); stage.Tags.Add(Number(stage, Named(axes, k), _ => end, true)); }
    }

    // ------------------------------------------------------------------ what stands on them

    private void Surface(SolidStage stage, SolidSurface s, SolidFunction f)
    {
        bool byHeight = s.Color is null || s.Color.Equals("height", StringComparison.OrdinalIgnoreCase);
        var mesh = SolidSurfaces.Mesh(f, _m, byHeight, s.Grid ?? true);
        string colour = byHeight ? "#33507A" : s.Color!;
        var part = new SolidPart(mesh, Placing.Same) { Color = ("own", "own", 1), Material = SolidMaterial.Plain with { Rough = 0.7, Coat = 0.05 }, Opacity = 1 - Math.Clamp(s.Clear ?? 0, 0, 0.9), Lines = stage.LinesOf(null) };
        V3 lo = _m.Map(_m.Low), hi = _m.Map(_m.High);
        stage.Things.Add(new SolidThing { Name = "surface", Said = "surface", Grows = false, Colour = new WordTrack(colour), Local = _ => new(new[] { part }, Array.Empty<SolidLine>()), Reach = _ => new[] { lo, hi }, Spot = (_, _) => V3.Zero });
        string words = s.Label ?? f.Written;
        var sheet = stage.Sheet;
        if (words.Length > 0)
        {
            stage.Top += 54;
            var label = sheet.Label(sheet.Width / 2, 30, sheet.Width - 40, words, 34, stage.LabelInk, "center", "semibold");
            (label.Name, label.Layer) = ("function", 6);
        }
        if (!byHeight) return;
        // The scale: which colour is which height.
        stage.Right += stage.Tall ? 74 : 110;
        double x = sheet.Width - (stage.Tall ? 74 : 92), wide = 24, high = sheet.Height * (stage.Tall ? 0.34 : 0.5), top = stage.Tall ? sheet.Height * 0.30 : (sheet.Height - high) / 2 + 10;
        const int bands = 40;
        for (int k = 0; k < bands; k++)
        {
            double share = (k + 0.5) / bands;
            var band = sheet.Box(x, top + high * (1 - share), wide, high / bands + 0.8, "", SolidSurfaces.Tone(share), "none");
            (band.Corner, band.Name, band.Layer) = (0, "scale", 2);
        }
        var frame = sheet.Box(x, top + high / 2, wide, high, "", "none", stage.QuietInk);
        (frame.Corner, frame.Thick, frame.Name, frame.Layer) = (0, 1.6, "scale", 3);
        foreach (double v in _m.Ticks(2))
        {
            double y = top + high * (1 - (v - _m.Low.Z) / (_m.High.Z - _m.Low.Z));
            var number = sheet.Label(x + wide / 2 + 10, y, 60, Solids.Number(v), 22, stage.QuietInk, "left");
            (number.Name, number.Layer) = ("scale", 3);
        }
    }

    private void Vector(SolidStage stage, SolidVector v, int k)
    {
        if (Of(v.To) is not { } to) return;
        V3 from = Of(v.From) ?? V3.Zero, d = _m.Along(to), start = _m.Map(from);
        string name = v.Name ?? ((char)('a' + k)).ToString();
        double far = d.Length, head = Math.Min(0.24, far * 0.4), r = 0.028;
        if (far < 1e-9) return;
        var parts = new[] { SolidShapesView.Stick(V3.Zero, d - d.Unit * head * 0.9, r) with { Color = ("own", "own", 1), Lines = 0 }, SolidShapesView.Tip(d, d, head) with { Color = ("own", "own", 1), Lines = 0 } };
        var lines = v.Parts ? Down(start + d, start).Select(l => l with { Points = l.Points.Select(p => p - start).ToList() }).ToList() : new List<SolidLine>();
        var thing = new SolidThing { Name = name, Said = "vector", Mapped = true, Colour = new WordTrack(v.Color ?? Next()), Local = _ => new(parts, lines), Spot = (words, _) => words.Contains("middle", StringComparison.OrdinalIgnoreCase) ? d / 2 : words.Contains("bottom", StringComparison.OrdinalIgnoreCase) || words.Contains("base", StringComparison.OrdinalIgnoreCase) ? V3.Zero : d };
        (thing.X.First, thing.Y.First, thing.Z.First) = (start.X, start.Y, start.Z);
        stage.Things.Add(thing);
        string words = v.Label ?? name;
        if (words.Length == 0) return;
        // Beside its head, on the side away from where it comes from.
        stage.Tags.Add(new SolidTag { Name = name, Text = words, Thing = thing, Side = "near", Inside = true, Ink = stage.LabelInk, Size = 32, Place = t => thing.At(t).Of(d), Middle = t => thing.At(t).Of(d * 0.7) });
    }

    /// <summary>Dashed: down to the ground of x and y, and on to the axes.</summary>
    private static List<SolidLine> Down(V3 p, V3 start)
    {
        var made = new List<SolidLine>();
        void Line(V3 a, V3 b) { if ((a - b).Length > 1e-6) made.Add(new SolidLine(new[] { a, b }, "soft", 2.4) { Dashed = true }); }
        V3 foot = p with { Z = start.Z };
        Line(p, foot);
        Line(foot, start with { X = p.X });
        Line(foot, start with { Y = p.Y });
        return made;
    }

    private void Dot(SolidStage stage, SolidDot p, int k)
    {
        if (p.At is not { Count: 2 or 3 } n || _m.Place(n) is not { } at) return;
        string name = p.Name ?? ((char)('A' + k)).ToString();
        double z = n.Count == 3 ? n[2] : _m.Over!.At(n[0], n[1]);
        var parts = new[] { new SolidPart(SolidShapes.Ball(48), Placing.Sized(0.075, 0.075, 0.075)) { Color = ("own", "own", 1), Lines = 0 } };
        V3 zero = _m.Framed ? at with { Z = _m.Map(_m.Low).Z } : V3.Zero;
        var lines = p.Parts ? Down(at, zero).Select(l => l with { Points = l.Points.Select(q => q - at).ToList() }).ToList() : new List<SolidLine>();
        var thing = new SolidThing { Name = name, Said = "point", Mapped = true, Colour = new WordTrack(p.Color ?? "accent"), Local = _ => new(parts, lines) };
        (thing.X.First, thing.Y.First, thing.Z.First) = (at.X, at.Y, at.Z);
        stage.Things.Add(thing);
        string words = p.Label ?? $"{name} {SolidMeetings.Written(new(n[0], n[1], Math.Round(z, 4)))}";
        if (words.Length > 0) stage.Tags.Add(new SolidTag { Name = name, Text = words, Thing = thing, Side = "near", Inside = true, Paper = _m.Framed, Ink = stage.LabelInk, Size = 28, Place = t => thing.At(t).At, Middle = t => _m.Framed ? thing.At(t).At - V3.Up : V3.Zero });
    }

    private SolidThing? Straight(SolidStage stage, string name, (V3 At, V3 Along) way, string colour, string words, double r, bool result = false)
    {
        if (SolidMeetings.In(way.At, way.Along, _m.Low, _m.High) is not { } seen) return null;
        V3 a = _m.Map(seen.A), b = _m.Map(seen.B);
        var parts = new[] { SolidShapesView.Stick(a, b, r) with { Color = ("own", "own", 1), Lines = 0 } };
        var thing = new SolidThing { Name = name, Said = "line", Grows = false, Colour = new WordTrack(colour), Local = _ => new(parts, Array.Empty<SolidLine>()), Spot = (_, _) => a.To(b, 0.5) };
        stage.Things.Add(thing);
        V3 end = result ? a.To(b, a.Z > b.Z ? 0.3 : 0.7) : a.Z > b.Z ? a : b;
        if (words.Length > 0) stage.Tags.Add(new SolidTag { Name = name, Text = words, Thing = thing, Side = words.Length <= 5 ? "near" : null, Inside = true, Ink = stage.LabelInk, Size = result ? 28 : 32, Place = _ => end, Middle = _ => a.To(b, 0.5) });
        return thing;
    }

    /// <summary>All the planes of the scene.</summary>
    private List<(V3 N, double D)> _flats = new();

    private void Plane(SolidStage stage, string name, (V3 N, double D) plane, string colour, string words)
    {
        var corners = SolidMeetings.In(plane, _m.Low, _m.High).Select(_m.Map).ToList();
        if (corners.Count < 3) { stage.Wrong.Add($"the plane \"{name}\" does not go through the part of the axes that is shown: give \"x\", \"y\" and \"z\" more room."); return; }
        var mesh = SolidShapes.Sheet("flat " + string.Join(" ", corners.Select(c => FormattableString.Invariant($"{c.X:R},{c.Y:R},{c.Z:R}"))), corners);
        var part = new SolidPart(mesh, Placing.Same) { Color = ("own", "own", 1), Opacity = 0.42, Casts = false };
        var middle = corners.Aggregate(V3.Zero, (s, c) => s + c) / corners.Count;
        var thing = new SolidThing { Name = name, Said = "plane", Grows = false, Colour = new WordTrack(colour), Local = _ => new(new[] { part }, Array.Empty<SolidLine>()), Spot = (_, _) => middle };
        stage.Things.Add(thing);
        if (words.Length == 0) return;
        // Where no other plane lies over it or behind it, so that it is clear which one is meant; at the highest such corner, a little inside.
        double inside = words.Length <= 5 ? 0 : 0.12;
        V3 eye = SolidEye.Way(stage.View.Around, stage.View.Above), across = eye.Cross(V3.Up).Unit, rise = across.Cross(eye);
        var others = _flats.Where(p => p != plane).Select(p => SolidMeetings.In(p, _m.Low, _m.High).Select(_m.Map).Select(c => (X: c.Dot(across), Y: c.Dot(rise))).ToList()).ToList();
        bool Alone(V3 at)
        {
            double x = at.Dot(across), y = at.Dot(rise);
            return !others.Any(o => { var turns = o.Select((a, k) => (A: a, B: o[(k + 1) % o.Count])).Select(e => Math.Sign((e.B.X - e.A.X) * (y - e.A.Y) - (e.B.Y - e.A.Y) * (x - e.A.X))).Where(s => s != 0).Distinct().ToList(); return turns.Count < 2; });
        }
        var top = corners.Concat(corners.Select((c, k) => c.To(corners[(k + 1) % corners.Count], 0.5)))
            .MaxBy(c => (Alone(c.To(middle, Math.Max(inside, 0.04))) ? 100 : 0) + c.Dot(rise));
        stage.Tags.Add(new SolidTag { Name = name, Text = words, Thing = thing, Side = words.Length <= 5 ? "near" : null, Inside = true, Ink = stage.LabelInk, Size = words.Length <= 5 ? 32 : 28, Place = _ => top.To(middle, inside), Middle = _ => middle });
    }

    // ------------------------------------------------------------------ steps

    public override double Takes(SolidStage stage, SolidStep step) => step.Slice is not null || step.Meet is not null ? step.Seconds ?? 1.6 : 0;

    public override void Do(SolidStage stage, SolidStep step, double t, double seconds, Ease ease)
    {
        string where = $"step {stage.Times.ToList().IndexOf(t) + 1}: ";
        foreach (var (name, at) in step.Slice ?? new()) Slice(stage, name.Trim().ToLowerInvariant(), at.FirstOrDefault(), t, step.Seconds ?? 1.6, ease, where);
        if (step.Meet is { Count: > 0 } meet) Meet(stage, meet, t, where, step.Note);
    }

    private void Slice(SolidStage stage, string name, double at, double t, double seconds, Ease ease, string where)
    {
        if (_m.Over is not { } f) { stage.Wrong.Add($"{where}\"slice\" cuts through a \"surface\", and there is none."); return; }
        int axis = name.Length == 1 ? "xyz".IndexOf(name[0]) : -1;
        if (axis < 0) { stage.Wrong.Add($"{where}\"slice\" is at x, y or z: {{ \"x\": 1 }}; \"{name}\" is none of them."); return; }
        if (at < _m.Low[axis] - 1e-9 || at > _m.High[axis] + 1e-9) { stage.Wrong.Add($"{where}{name} goes from {Solids.Number(_m.Low[axis])} to {Solids.Number(_m.High[axis])}: a slice at {Solids.Number(at)} is not in the picture."); return; }
        if (_slices.TryGetValue(name[0], out var known))
        {
            known.At.Set(t, at, seconds, ease);
            if (!known.Thing.On(t)) known.Thing.Show(t);
            return;
        }
        var track = new NumberTrack(at);
        V3 lo = _m.Low, hi = _m.High;
        double Round(double v) => Math.Round(v, 6);
        SolidLocal Local(double now)
        {
            double v = Round(track.At(now));
            var corners = axis == 0 ? new V3[] { new(v, lo.Y, lo.Z), new(v, hi.Y, lo.Z), new(v, hi.Y, hi.Z), new(v, lo.Y, hi.Z) }
                : axis == 1 ? new V3[] { new(lo.X, v, lo.Z), new(hi.X, v, lo.Z), new(hi.X, v, hi.Z), new(lo.X, v, hi.Z) } : new V3[] { new(lo.X, lo.Y, v), new(hi.X, lo.Y, v), new(hi.X, hi.Y, v), new(lo.X, hi.Y, v) };
            var placed = corners.Select(_m.Map).ToList();
            V3 middle = (placed[0] + placed[2]) / 2;
            double w = (placed[1] - placed[0]).Length, h = (placed[3] - placed[0]).Length;
            // One flat piece for every place: it is only moved.
            var part = new SolidPart(SolidShapes.Plane(w, h), new Placing((placed[1] - placed[0]).Unit, (placed[3] - placed[0]).Unit, (placed[1] - placed[0]).Unit.Cross((placed[3] - placed[0]).Unit), middle)) { Color = ("own", "own", 1), Opacity = 0.3, Casts = false };
            var lines = new List<SolidLine>();
            if (axis == 2)
                foreach (var (points, closed) in SolidSurfaces.Level(f, _m, v)) lines.Add(new SolidLine(points, "accent", 6.5) { Closed = closed, Hidden = true });
            else
            {
                var across = axis == 0 ? f.AcrossY(v) : null;
                var line = Enumerable.Range(0, 161).Select(k => axis == 0 ? (v, lo.Y + (hi.Y - lo.Y) * k / 160, 0.0) : (lo.X + (hi.X - lo.X) * k / 160, v, 0.0)).Select(p => (p.Item1, p.Item2, across?.Invoke(p.Item2) ?? f.At(p.Item1, p.Item2))).ToList();
                foreach (var piece in SolidSurfaces.Pieces(line, lo.Z, hi.Z)) lines.Add(new SolidLine(piece.Select(_m.Map).ToList(), "accent", 6.5) { Hidden = true });
            }
            return new(new[] { part }, lines);
        }
        var thing = new SolidThing { Name = "slice " + name, Said = "slice", Grows = false, Alive = true, Colour = new WordTrack("accent"), Local = Local, Reach = _ => new[] { _m.Map(lo), _m.Map(hi) } };
        thing.Later();
        thing.Show(t);
        stage.Things.Add(thing);
        if (!stage.Groups.TryGetValue("slice", out var all)) stage.Groups["slice"] = all = new();
        all.Add(thing);
        _slices[name[0]] = (track, thing);
        V3 Corner(double now)
        {
            double v = track.At(now), a = stage.Eye.Side(now) * Math.PI / 180;
            // The upper corner of it that lies furthest to the right.
            bool x = Math.Cos(a) > 0, y = Math.Sin(a) > 0;
            return _m.Map(axis == 0 ? new(v, y ? hi.Y : lo.Y, hi.Z) : axis == 1 ? new(x ? hi.X : lo.X, v, hi.Z) : new(x ? hi.X : lo.X, y ? hi.Y : lo.Y, v));
        }
        stage.Tags.Add(new SolidTag { Name = "slice " + name, Text = $"{name} = {Solids.Number(at)}", Thing = thing, Side = "near", Inside = true, Paper = true, Ink = stage.LabelInk, Says = now => $"{name} = {Solids.Number(Math.Round(track.At(now), 2))}", Place = Corner, Middle = now => { var c = Corner(now); return axis == 2 ? c with { X = 0, Y = 0 } : c - V3.Up; } });
    }

    private void Meet(SolidStage stage, List<string> names, double t, string where, string? note)
    {
        var all = new List<(string Name, (V3 N, double D)? Plane, (V3 At, V3 Along)? Line)>();
        foreach (var name in names)
        {
            string plain = name.Trim();
            if (_planes.TryGetValue(plain, out var p)) all.Add((plain, p, null));
            else if (_lines.TryGetValue(plain, out var l)) all.Add((plain, null, l));
            else { stage.Wrong.Add($"{where}\"meet\" takes planes and lines; there is none called \"{plain}\"{(_planes.Count + _lines.Count > 0 ? $": use {SolidStage.Few(_planes.Keys.Concat(_lines.Keys))}" : "")}."); return; }
        }
        if (all.Count is < 2 or > 3) { stage.Wrong.Add($"{where}\"meet\" takes two or three names: [\"E\", \"F\"]."); return; }
        string who = string.Join(", ", all.Take(all.Count - 1).Select(a => a.Name)) + " and " + all[^1].Name;
        // First two of them, then what they have in common with the third.
        (V3 At, V3 Along)? line = null;
        V3? point = null;
        string? never = null;
        if (all[0].Plane is { } e && all[1].Plane is { } g) { line = SolidMeetings.Line(e, g); if (line is null) never = "are parallel: they never meet"; }
        else if ((all[0].Plane ?? all[1].Plane) is { } flat && (all[0].Line ?? all[1].Line) is { } way) { point = SolidMeetings.Point(way, flat); if (point is null) never = "never meet: the line runs beside the plane"; }
        else if (all[0].Line is { } m && all[1].Line is { } n) { point = SolidMeetings.Point(m, n); if (point is null) never = m.Along.Cross(n.Along).Length < 1e-9 ? "are parallel: they never meet" : "pass each other: they never meet"; }
        if (all.Count == 3 && never is null)
        {
            var last = all[2];
            if (line is { } cut) { point = last.Plane is { } third ? SolidMeetings.Point(cut, third) : last.Line is { } other ? SolidMeetings.Point(cut, other) : null; line = null; if (point is null) never = "have no point in common"; }
            else if (point is { } at && !(last.Plane is { } third2 ? Math.Abs(at.Dot(third2.N) - third2.D) < 1e-7 : last.Line is { } other2 && (at - other2.At).Cross(other2.Along.Unit).Length < 1e-7)) (point, never) = (null, "have no point in common");
        }
        if (never is not null) { stage.Say(t, note is null ? $"{who} {never}." : $"{note}"); return; }
        SolidThing? made;
        string called = $"{who}";
        if (line is { } l2) made = Straight(stage, called, l2, "accent", $"{SolidMeetings.Written(l2.At)} + t {SolidMeetings.Written(l2.Along)}", 0.034, result: true);
        else
        {
            V3 at = _m.Map(point!.Value);
            var parts = new[] { new SolidPart(SolidShapes.Ball(48), Placing.Sized(0.095, 0.095, 0.095)) { Color = ("own", "own", 1), Lines = 0 } };
            made = new SolidThing { Name = called, Said = "point", Mapped = true, Colour = new WordTrack("accent"), Local = _ => new(parts, Array.Empty<SolidLine>()) };
            (made.X.First, made.Y.First, made.Z.First) = (at.X, at.Y, at.Z);
            stage.Things.Add(made);
            stage.Tags.Add(new SolidTag { Name = called, Text = SolidMeetings.Written(point.Value), Thing = made, Side = null, Inside = true, Ink = stage.LabelInk, Size = 30, Place = _ => at, Middle = _ => V3.Zero });
        }
        if (made is null) { stage.Wrong.Add($"{where}{who} meet outside of the picture: give the axes more room."); return; }
        made.Later();
        made.Show(t);
        stage.Groups["meet"] = new() { made };
    }
}
