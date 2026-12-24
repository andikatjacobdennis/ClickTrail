using System.Globalization;
using System.Text;

namespace ClickTrail.Core.Video;

public sealed partial class GeometryFamily
{
    private const double NameSize = 34, TextSize = 29;

    /// <summary>How long a thing takes to be drawn; by hand the words beside it are written after it, letter by letter.</summary>
    private static double Takes(GeoItem item, Func<GeoItem, string>? words) => item.Hidden ? 0 : words is null ? Takes(item) : LineSeconds(item) + ByHand.Writing(words(item)) * (words(item).Length > 0 ? 1 : 0) + 0.2;

    /// <summary>How long the line of a thing takes when a hand draws it.</summary>
    private static double LineSeconds(GeoItem item) => item.Shape switch { GeoShape.Point => 0.12, GeoShape.Length or GeoShape.Fact or GeoShape.Light => 0, GeoShape.Angle => 0.4, GeoShape.Ticks or GeoShape.Arrows => 0.45, _ => Takes(item) };

    private static double Takes(GeoItem item) => item.Shape switch
    {
        GeoShape.Point => 0.3,
        GeoShape.Polygon => 0.45 * item.At.Count + 0.2,
        GeoShape.Circle => 1.2,
        GeoShape.Arc => 0.7,
        GeoShape.Segment or GeoShape.Line or GeoShape.Ray => 0.8,
        GeoShape.Light => 0.4,
        _ => 0.55,
    };

    /// <summary>How long a step takes: when it has much to draw, everything in it goes faster.</summary>
    private static (double All, double Faster) StepTakes(IEnumerable<GeoItem> items, Func<GeoItem, string>? words)
    {
        double all = items.Sum(i => Takes(i, words));
        double faster = Math.Min(1, (words is null ? 4.6 : 7.5) / Math.Max(1e-6, all));
        return (all * faster, faster);
    }

    /// <summary>What is written beside a thing.</summary>
    private static string Beside(PlaneGeometry g, GeoItem i, NumberStyle numbers) => i.Shape switch
    {
        GeoShape.Point => i.Text ?? Lowered(i.Name),
        GeoShape.Ticks or GeoShape.Arrows or GeoShape.Light => "",
        GeoShape.Polygon => i.Text ?? "",
        _ when i.Measure != GeoMeasure.None || i.Square => Written(g, i, numbers),
        _ => i.Text ?? i.Name,
    };

    /// <summary>From places on the plane to places on the sheet.</summary>
    private sealed record View(double Scale, double X0, double Y0, double Left, double Top, double Right, double Bottom)
    {
        public (double X, double Y) On(GeoPoint p) => (X0 + p.X * Scale, Y0 - p.Y * Scale);

        /// <summary>The part of a line that is seen: all of it that is on the sheet; of a ray only what lies ahead.</summary>
        public ((double X, double Y) A, (double X, double Y) B)? Cut(GeoPoint a, GeoPoint b, bool ray)
        {
            var (ax, ay) = On(a);
            var (bx, by) = On(b);
            double dx = bx - ax, dy = by - ay, from = ray ? 0 : double.NegativeInfinity, to = double.PositiveInfinity;
            foreach (var (p, q) in new[] { (-dx, ax - Left), (dx, Right - ax), (-dy, ay - Top), (dy, Bottom - ay) })
            {
                if (Math.Abs(p) < 1e-9) { if (q < 0) return null; continue; }
                if (p < 0) from = Math.Max(from, q / p); else to = Math.Min(to, q / p);
            }
            return from < to ? ((ax + dx * from, ay + dy * from), (ax + dx * to, ay + dy * to)) : null;
        }
    }

    private static View Fit(IReadOnlyList<GeoItem> items, double left, double top, double right, double bottom)
    {
        double x0 = double.PositiveInfinity, x1 = double.NegativeInfinity, y0 = x0, y1 = x1;
        void Reach(GeoPoint p) { (x0, x1, y0, y1) = (Math.Min(x0, p.X), Math.Max(x1, p.X), Math.Min(y0, p.Y), Math.Max(y1, p.Y)); }
        foreach (var i in items.Where(i => i.Shape is not (GeoShape.Fact or GeoShape.Light)))
        {
            if (i.Hidden && i.Shape != GeoShape.Point) continue;
            if (i.Shape is GeoShape.Circle or GeoShape.Radius) { Reach(i.At[0] + new GeoPoint(i.Radius, i.Radius)); Reach(i.At[0] - new GeoPoint(i.Radius, i.Radius)); }
            else if (i.Shape == GeoShape.Arc) for (int k = 0; k <= 24; k++) Reach(i.At[0] + GeoPoint.At(i.From + (i.To - i.From) * k / 24) * i.Radius);
            else foreach (var p in i.At) Reach(p);
        }
        double w = x1 - x0, h = y1 - y0, least = Math.Max(1e-6, Math.Max(w, h) * 0.12);
        if (w < least) { x0 -= (least - w) / 2; w = least; }
        if (h < least) { y0 -= (least - h) / 2; h = least; }
        // Room for the names round it; a line that goes on needs a little to go on in.
        double edge = items.Any(i => i is { Hidden: false, Shape: GeoShape.Line or GeoShape.Ray }) ? 86 : 64;
        double scale = Math.Min((right - left - edge * 2) / w, (bottom - top - edge * 2) / h);
        return new View(scale, (left + right) / 2 - (x0 + w / 2) * scale, (top + bottom) / 2 + (y0 + h / 2) * scale, left + 6, top + 6, right - 6, bottom - 6);
    }

    private static string N(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);

    protected override ScenePlan Plan(PlaneGeometry g, Scene s, PlanInput input)
    {
        var items = WorkOf(g).Items;
        var sheet = LanesFamily.Sheet(input);
        bool hand = ByHand.Is(s.Write);
        Func<GeoItem, string>? written = hand ? i => Beside(g, i, input.Numbers) : null;
        // Handwriting runs wider than print.
        double wider = hand ? 1.24 : 1;
        bool tall = input.Tall, noted = g.Steps.Any(x => x.Note is { Length: > 0 });
        double W = sheet.Width, H = sheet.Height, bottom = H - (noted ? 92 : 8), right = W;
        var facts = items.Where(i => i.Shape == GeoShape.Fact).ToList();
        var said = facts.Select(f => Written(g, f, input.Numbers)).ToList();
        double factWide = facts.Count == 0 ? 0 : Math.Min(tall ? W : 470, said.Max(f => FigureKit.WidthOf(f, TextSize)) * wider + 40), factHigh = 58;
        if (facts.Count > 0) { if (tall) bottom -= facts.Count * factHigh + 16; else right -= factWide + 20; }
        var view = Fit(items, 0, 0, right, bottom);

        // ---------------------------------------------------------------- when
        var each = g.Steps.Select((_, k) => StepTakes(items.Where(i => i.Step == k), written)).ToList();
        var at = input.Steps(g.Steps.Select(x => x.At).ToList(), each.Select(e => Math.Max(0.4, e.All) + 0.15).ToList(), 0, 0.5, 0.9);
        double Next(int step) => step + 1 < at.Length ? at[step + 1] : double.PositiveInfinity;

        // ---------------------------------------------------------------- squared paper
        if (g.Grid)
        {
            double unit = 1;
            while (view.Scale * unit < 26) unit *= unit % 3 == 2 ? 2.5 : 2;
            var lines = new StringBuilder();
            double first = Math.Ceiling((view.Left - view.X0) / view.Scale / unit) * unit, low = Math.Ceiling((view.Y0 - view.Bottom) / view.Scale / unit) * unit;
            for (double x = first; view.X0 + x * view.Scale <= view.Right; x += unit) lines.Append(CultureInfo.InvariantCulture, $"M{N(view.X0 + x * view.Scale)},{N(view.Top)} V{N(view.Bottom)} ");
            for (double y = low; view.Y0 - y * view.Scale >= view.Top; y += unit) lines.Append(CultureInfo.InvariantCulture, $"M{N(view.Left)},{N(view.Y0 - y * view.Scale)} H{N(view.Right)} ");
            var paper = sheet.Lines(lines.ToString(), "line", "none", 1);
            (paper.Opacity, paper.Layer, paper.Name) = (0.4, -5, "paper");
        }

        // ---------------------------------------------------------------- the lines first: words then find a place beside all of them
        var spots = new LabelSpots(2, 2, right - 2, bottom - 2);
        var centre = view.On(Middle(items));
        var ways = new Dictionary<GeoItem, IReadOnlyList<(double X, double Y)>>();
        foreach (var i in items.Where(i => !i.Hidden))
        {
            var way = Way(i, view);
            if (way.Count == 0) continue;
            ways[i] = way;
            if (i.Shape is GeoShape.Point) spots.Box(way[0].X, way[0].Y, 16, 16); else spots.Way(way, i.Faint || i.Dashed);
        }
        // The marks on the lines have their places too.
        foreach (var i in items.Where(i => !i.Hidden && i.Shape is GeoShape.Ticks or GeoShape.Arrows))
        {
            var (a, b) = (view.On(i.At[0]), view.On(i.At[1]));
            spots.Box((a.X + b.X) / 2, (a.Y + b.Y) / 2, 20 + Math.Min(4, i.Count) * 8, 24);
        }

        var drawn = new Dictionary<GeoItem, List<Figure>>();
        var clock = (double[])at.Clone();
        int fact = 0;
        var corners = new Dictionary<(double, double), int>();
        double end = 0.6;
        foreach (var i in items)
        {
            double t = clock[i.Step], takes = Takes(i, written) * each[i.Step].Faster, next = Next(i.Step);
            clock[i.Step] += takes;
            if (i.Hidden) continue;
            end = Math.Max(end, t + takes);
            // By hand: first the line, then the words.
            double lined = hand ? LineSeconds(i) * each[i.Step].Faster : takes * 0.95, penned = t + lined + 0.03, writing = Math.Max(0.2, takes - lined - 0.12);
            var made = drawn[i] = new List<Figure>();
            string own = i.Colour ?? (i.Faint ? "soft" : "ink");
            double thick = i.Thick ? 6 : i.Faint ? 2.2 : 3.6;
            // The newest is lit; when the next step comes it is as quiet as the rest.
            void New(Figure f, bool edge = true, bool fill = false, bool ink = false)
            {
                made.Add(f);
                if (i.Colour is not null || double.IsInfinity(next)) { if (i.Colour is null) Accent(f, edge, fill, ink); return; }
                Accent(f, edge, fill, ink);
                f.Paint(next, edge: edge ? own : null, fill: fill ? own : null, ink: ink ? own : null, seconds: 0.35);
            }
            static void Accent(Figure f, bool edge, bool fill, bool ink)
            {
                if (edge) f.Edge = "accent";
                if (fill) f.Fill = "accent";
                if (ink) f.Ink = "accent";
            }
            Figure Line(IReadOnlyList<(double X, double Y)> way, string data, double when, double seconds, double wide)
            {
                double l = way.Min(p => p.X), u = way.Min(p => p.Y), w = Math.Max(1, way.Max(p => p.X) - l), h = Math.Max(1, way.Max(p => p.Y) - u);
                var f = sheet.Path(l + w / 2, u + h / 2, w, h, data.Length > 0 ? data : Data(way, l, u, false), w, h, own, "none", wide);
                (f.Dashed, f.Name) = (i.Dashed, NameOf(i));
                f.Show(when, "draw", seconds);
                return f;
            }
            Figure Words(string text, double x, double y, double w, double size, double when, string font = "semibold")
            {
                var f = sheet.Label(x, y, w, text, size, own, "center", font);
                (f.Layer, f.Name, f.Marks) = (4, NameOf(i) + " words", text.Contains('~'));
                if (hand) f.Show(penned, "type", writing); else f.Show(when, "fade", 0.3);
                return f;
            }
            (double W, double H) Size(string text, double size) => (FigureKit.WidthOf(text.Replace("~", ""), size) * wider + 8, size * 1.24);
            switch (i.Shape)
            {
                case GeoShape.Point:
                {
                    var (x, y) = ways[i][0];
                    var dot = sheet.Box(x, y, 14, 14, "", own, "none");
                    (dot.Shape, dot.Layer, dot.Name) = ("circle", 3, NameOf(i));
                    if (hand) dot.Show(t, "none"); else dot.Show(t, "pop", 0.3);
                    New(dot, edge: false, fill: true);
                    string name = i.Text ?? Lowered(i.Name);
                    if (name.Length == 0) break;
                    var (w, h) = Size(name, NameSize);
                    // Away from the middle of the drawing first, then round the point.
                    double away = Math.Atan2(y - centre.Y, x - centre.X);
                    if (Math.Abs(x - centre.X) + Math.Abs(y - centre.Y) < 3) away = -Math.PI / 4;
                    var places = Enumerable.Range(0, 32).Select(k => (A: away + (k + 1) / 2 * (k % 2 == 0 ? 1 : -1) * Math.PI / 8, R: k < 16 ? 0.0 : 9.0)).Select(p => (x + Math.Cos(p.A) * (13 + p.R + w / 2 * Math.Abs(Math.Cos(p.A)) + 6), y + Math.Sin(p.A) * (13 + p.R + h / 2)));
                    var (lx, ly) = spots.Place(places, w, h, 11);
                    New(Words(name, lx, ly, w, NameSize, t + 0.05), edge: false, ink: true);
                    break;
                }
                case GeoShape.Segment or GeoShape.Line or GeoShape.Ray or GeoShape.Arc:
                {
                    if (!ways.TryGetValue(i, out var way)) break;
                    New(Line(way, "", t, lined, thick));
                    if (i.Text is null && i.Name.Length == 0) break;
                    string name = i.Text ?? i.Name;
                    var (w, h) = Size(name, TextSize);
                    var (lx, ly) = spots.Place(i.Shape == GeoShape.Arc ? Round(way, new[] { 0.5, 0.35, 0.65 }, w, h) : Beside(way[0], way[^1], new[] { 0.94, 0.88, 0.08, 0.14, 0.75, 0.25, 0.5 }, w, h, centre), w, h, 6);
                    New(Words(name, lx, ly, w, TextSize, t + takes * 0.8, "formula"), edge: false, ink: true);
                    break;
                }
                case GeoShape.Polygon:
                {
                    var way = ways[i];
                    double l = way.Min(p => p.X), u = way.Min(p => p.Y);
                    if (i.Filled)
                    {
                        var ground = sheet.Path((l + way.Max(p => p.X)) / 2, (u + way.Max(p => p.Y)) / 2, way.Max(p => p.X) - l, way.Max(p => p.Y) - u, Data(way.SkipLast(1).ToList(), l, u, true), way.Max(p => p.X) - l, way.Max(p => p.Y) - u, "none", (i.Colour ?? "accent") + "-soft", 0);
                        (ground.Layer, ground.Name) = (-3, NameOf(i) + " ground");
                        ground.Show(t + takes * 0.8, "fade", 0.4);
                    }
                    New(Line(way, Data(way.SkipLast(1).ToList(), l, u, true), t, lined, thick));
                    if (i.Text is { Length: > 0 } called)
                    {
                        var (w, h) = Size(called, TextSize);
                        var mid = (X: way.SkipLast(1).Average(p => p.X), Y: way.SkipLast(1).Average(p => p.Y));
                        var (lx, ly) = spots.Place(new[] { mid, (mid.X, mid.Y - 30), (mid.X, mid.Y + 30), (mid.X - 40, mid.Y), (mid.X + 40, mid.Y) }, w, h);
                        New(Words(called, lx, ly, w, TextSize, t + takes), edge: false, ink: true);
                    }
                    break;
                }
                case GeoShape.Circle:
                {
                    var (x, y) = view.On(i.At[0]);
                    double r = i.Radius * view.Scale;
                    // The pen starts at the right and goes round against the clock, as compasses are turned.
                    string data = $"M{N(2 * r)},{N(r)} A{N(r)},{N(r)} 0 0 0 0,{N(r)} A{N(r)},{N(r)} 0 0 0 {N(2 * r)},{N(r)}";
                    if (i.Filled)
                    {
                        var ground = sheet.Box(x, y, 2 * r, 2 * r, "", (i.Colour ?? "accent") + "-soft", "none");
                        (ground.Shape, ground.Layer) = ("circle", -3);
                        ground.Show(t + takes * 0.8, "fade", 0.4);
                    }
                    New(Line(ways[i], data, t, lined, thick));
                    if (i.Text is null && i.Name.Length == 0) break;
                    string name = i.Text ?? i.Name;
                    var (w, h) = Size(name, TextSize);
                    var (lx, ly) = spots.Place(Round(ways[i], new[] { 0.13, 0.37, 0.87, 0.63, 0.2, 0.3, 0.8, 0.7, 0.05, 0.45 }, w, h), w, h, 6);
                    New(Words(name, lx, ly, w, TextSize, t + takes * 0.8, "formula"), edge: false, ink: true);
                    break;
                }
                case GeoShape.Angle:
                {
                    var corner = view.On(i.At[1]);
                    var a = view.On(i.At[0]);
                    var b = view.On(i.At[2]);
                    double one = Far(corner, a), two = Far(corner, b), least = Math.Min(one, two);
                    int before = corners.GetValueOrDefault((Math.Round(corner.X), Math.Round(corner.Y)));
                    corners[(Math.Round(corner.X), Math.Round(corner.Y))] = before + 1;
                    (double X, double Y) u = ((a.X - corner.X) / one, (a.Y - corner.Y) / one), v = ((b.X - corner.X) / two, (b.Y - corner.Y) / two);
                    double wide = GeometryWork.Wide(i.At[0] - i.At[1], i.At[2] - i.At[1]), size;
                    Figure mark;
                    if (i.Square)
                    {
                        size = Math.Min(26, least * 0.35);
                        var way = new[] { (corner.X + u.X * size, corner.Y + u.Y * size), (corner.X + (u.X + v.X) * size, corner.Y + (u.Y + v.Y) * size), (corner.X + v.X * size, corner.Y + v.Y * size) };
                        mark = Line(way, "", t, hand ? lined : takes * 0.8, 3);
                    }
                    else
                    {
                        size = Math.Min((wide < 30 ? 74 : 50) + before * 13, least * 0.5);
                        var way = ArcOf(corner, u, v, size);
                        double l = Math.Min(corner.X, way.Min(p => p.X)), top = Math.Min(corner.Y, way.Min(p => p.Y)), w = Math.Max(1, Math.Max(corner.X, way.Max(p => p.X)) - l), h = Math.Max(1, Math.Max(corner.Y, way.Max(p => p.Y)) - top);
                        // A light tint fills the angle, so that it is clear which side is meant.
                        var ground = sheet.Path(l + w / 2, top + h / 2, w, h, Data(way.Prepend(corner).ToList(), l, top, true), w, h, "none", (i.Colour ?? "accent") + "-soft", 0);
                        (ground.Layer, ground.Name) = (-2, NameOf(i) + " ground");
                        ground.Show(t + takes * 0.5, "fade", 0.3);
                        if (!double.IsInfinity(next) && i.Colour is null) ground.Paint(next, fill: "head", seconds: 0.35);
                        mark = Line(way, "", t, hand ? lined : takes * 0.8, 3);
                    }
                    mark.Layer = 1;
                    New(mark);
                    string text = Written(g, i, input.Numbers);
                    if (text.Length == 0) break;
                    var (lw, lh) = Size(text, TextSize);
                    double bx = u.X + v.X, by = u.Y + v.Y, len = Math.Sqrt(bx * bx + by * by);
                    if (len < 1e-3) (bx, by) = (-u.Y, u.X); else (bx, by) = (bx / len, by / len);
                    double reach = (i.Square ? size * 1.42 : size) + 6 + Math.Abs(bx) * lw / 2 + Math.Abs(by) * lh / 2;
                    // On the line that halves the angle first; then to its sides, when something runs along it.
                    var places = Enumerable.Range(0, 45).Select(k => (Far: k / 5 * 11, Turn: new[] { 0, 0.17, -0.17, 0.3, -0.3 }[k % 5] * wide * Math.PI / 180))
                        .Select(p => (Dx: bx * Math.Cos(p.Turn) - by * Math.Sin(p.Turn), Dy: bx * Math.Sin(p.Turn) + by * Math.Cos(p.Turn), p.Far)).Select(p => (corner.X + p.Dx * (reach + p.Far), corner.Y + p.Dy * (reach + p.Far)));
                    var (lx, ly) = spots.Place(places, lw, lh, 5);
                    New(Words(text, lx, ly, lw, TextSize, t + takes * 0.7), edge: false, ink: true);
                    break;
                }
                case GeoShape.Length:
                {
                    var (a, b) = (view.On(i.At[0]), view.On(i.At[1]));
                    string text = Written(g, i, input.Numbers);
                    var (w, h) = Size(text, TextSize);
                    var (lx, ly) = spots.Place(Beside(a, b, new[] { 0.5, 0.42, 0.58, 0.34, 0.66, 0.25, 0.75, 0.18, 0.82, 0.12, 0.88 }, w, h, centre), w, h, 7);
                    New(Words(text, lx, ly, w, TextSize, t + 0.1), edge: false, ink: true);
                    // The line it is the length of is lit for a moment, if it is there.
                    foreach (var line in items.Where(o => drawn.ContainsKey(o) && o.Shape is GeoShape.Segment && Same(o.At, i.At))) foreach (var f in drawn[line].Take(1)) f.Light(t, t + 1.4);
                    break;
                }
                case GeoShape.Radius:
                {
                    var (x, y) = view.On(i.At[0]);
                    double r = i.Radius * view.Scale;
                    string text = Written(g, i, input.Numbers);
                    var (w, h) = Size(text, TextSize);
                    // The direction in which its words have the most room.
                    var best = new[] { 35, 145, 325, 215, 60, 120, 0, 180, 300, 240 }.Select(d => (D: d, P: Beside((x, y), (x + Math.Cos(d * Math.PI / 180) * r, y - Math.Sin(d * Math.PI / 180) * r), new[] { 0.55, 0.45, 0.65 }, w, h, (x, y + r)).MaxBy(p => Math.Min(9, spots.Room(p.X, p.Y, w, h)))))
                        .MaxBy(c => Math.Min(9, spots.Room(c.P.X, c.P.Y, w, h)));
                    var way = new[] { (x, y), (x + Math.Cos(best.D * Math.PI / 180) * r, y - Math.Sin(best.D * Math.PI / 180) * r) };
                    var line = Line(way, "", t, hand ? lined : takes * 0.7, 3);
                    line.Dashed = true;
                    New(line);
                    spots.Way(way);
                    spots.Box(best.P.X, best.P.Y, w, h);
                    New(Words(text, best.P.X, best.P.Y, w, TextSize, t + takes * 0.6), edge: false, ink: true);
                    break;
                }
                case GeoShape.Ticks or GeoShape.Arrows:
                {
                    var (a, b) = (view.On(i.At[0]), view.On(i.At[1]));
                    double far = Far(a, b), ux = (b.X - a.X) / far, uy = (b.Y - a.Y) / far;
                    var data = new List<(double X, double Y)[]>();
                    for (int k = 0; k < Math.Min(4, i.Count); k++)
                    {
                        double along = far / 2 + (k - (Math.Min(4, i.Count) - 1) / 2.0) * 10, x = a.X + ux * along, y = a.Y + uy * along;
                        data.Add(i.Shape == GeoShape.Ticks ? new[] { (x - uy * 13, y + ux * 13), (x + uy * 13, y - ux * 13) }
                            : new[] { (x - ux * 9 - uy * 11, y - uy * 9 + ux * 11), (x + ux * 5, y + uy * 5), (x - ux * 9 + uy * 11, y - uy * 9 - ux * 11) });
                    }
                    var all = data.SelectMany(d => d).ToList();
                    double l = all.Min(p => p.X), u = all.Min(p => p.Y);
                    var mark = Line(all, string.Concat(data.Select(d => Data(d, l, u, false) + " ")), t, hand ? lined : takes * 0.8, 3.4);
                    mark.Layer = 1;
                    New(mark);
                    break;
                }
                case GeoShape.Fact:
                {
                    double x = tall ? W / 2 : W - factWide / 2 - 4, y = tall ? bottom + 16 + factHigh * (fact + 0.5) : Math.Max(40, bottom / 2 - facts.Count * factHigh / 2) + factHigh * (fact + 0.5);
                    var plate = sheet.Box(x, y, factWide, factHigh - 10, said[fact], "panel", "line", "ink", LanesFamily.Fit(said[fact], TextSize, factWide - 28));
                    (plate.Font, plate.Name) = ("semibold", $"fact {fact + 1}");
                    // On a board it is words alone, without a plate.
                    if (hand) { (plate.Shape, plate.Edge, plate.Fill) = ("none", "none", "none"); plate.Show(penned, "type", writing); New(plate, edge: false, ink: true); fact++; break; }
                    plate.Show(t, "rise", 0.4);
                    New(plate);
                    fact++;
                    break;
                }
                case GeoShape.Light:
                    foreach (var (item, figures) in drawn.Where(d => Lit(i, d.Key)))
                        foreach (var f in figures.Where(f => f.Kind == FigureKind.Path && f.Fill == "none").Take(1))
                        {
                            f.Paint(t, edge: "accent", thick: f.Thick + 2, seconds: 0.25).Light(t, double.IsInfinity(next) ? null : next);
                            if (!double.IsInfinity(next)) f.Paint(next, edge: item.Colour ?? (item.Faint ? "soft" : "ink"), thick: f.Thick, seconds: 0.35);
                        }
                    break;
            }
        }
        if (noted)
        {
            var words = sheet.Label(W / 2, H - 42, W - 60, "", 29, "soft", "center", "regular", 2);
            words.Name = "note";
            for (int k = 0; k < g.Steps.Count; k++) if (g.Steps[k].Note is { } text) words.Say(at[k], text);
        }
        return new FigurePlan(sheet) { Steps = at, End = end + 0.4, Sounds = hand ? ByHand.Sounds(ByHand.Strokes(sheet).Select(x => (x.Start, x.Seconds)), s.Write!) : Array.Empty<(double, string)>() };
    }

    // ------------------------------------------------------------------ small things

    private static GeoPoint Middle(IReadOnlyList<GeoItem> items)
    {
        var corners = items.Where(i => i.Shape == GeoShape.Polygon).SelectMany(i => i.At).DefaultIfEmpty().ToList();
        var from = corners.Count > 2 ? corners : items.Where(i => i.Shape == GeoShape.Point).Select(i => i.At[0]).DefaultIfEmpty(new GeoPoint(0, 0)).ToList();
        return new GeoPoint(from.Average(p => p.X), from.Average(p => p.Y));
    }

    /// <summary>"P1" is written P₁, "A'" A′.</summary>
    private static string Lowered(string name)
    {
        var made = new StringBuilder();
        foreach (char c in name) made.Append(c is >= '0' and <= '9' ? (char)('₀' + (c - '0')) : c == '\'' ? '′' : c);
        return made.ToString();
    }

    private static string NameOf(GeoItem i) => i.Shape switch
    {
        GeoShape.Point => $"point {i.Name}",
        GeoShape.Angle or GeoShape.Length or GeoShape.Radius or GeoShape.Ticks or GeoShape.Arrows => i.Shape.ToString().ToLowerInvariant() + (i.Text is { Length: > 0 } t ? " " + t : ""),
        _ => i.Name.Length > 0 ? i.Name : $"{i.Shape.ToString().ToLowerInvariant()} {string.Concat(i.Names)}".Trim(),
    };

    /// <summary>The points a thing goes through on the sheet; nothing for what is only words.</summary>
    private static IReadOnlyList<(double X, double Y)> Way(GeoItem i, View view)
    {
        switch (i.Shape)
        {
            case GeoShape.Point: return new[] { view.On(i.At[0]) };
            case GeoShape.Segment: return new[] { view.On(i.At[0]), view.On(i.At[1]) };
            case GeoShape.Line or GeoShape.Ray:
                if (view.Cut(i.At[0], i.At[1], i.Shape == GeoShape.Ray) is not { } seen) return Array.Empty<(double, double)>();
                return new[] { seen.A, seen.B };
            case GeoShape.Polygon: return i.At.Append(i.At[0]).Select(view.On).ToList();
            case GeoShape.Circle or GeoShape.Arc:
            {
                double from = i.Shape == GeoShape.Arc ? i.From : 0, to = i.Shape == GeoShape.Arc ? i.To : 360;
                int parts = Math.Max(8, (int)Math.Ceiling((to - from) / 5));
                return Enumerable.Range(0, parts + 1).Select(k => view.On(i.At[0] + GeoPoint.At(from + (to - from) * k / parts) * i.Radius)).ToList();
            }
            default: return Array.Empty<(double, double)>();
        }
    }

    private static string Data(IReadOnlyList<(double X, double Y)> way, double left, double top, bool closed)
    {
        var made = new StringBuilder();
        foreach (var (x, y) in way) made.Append(made.Length == 0 ? "M" : " L").Append(N(x - left)).Append(',').Append(N(y - top));
        return closed ? made.Append(" Z").ToString() : made.ToString();
    }

    private static double Far((double X, double Y) a, (double X, double Y) b) => Math.Max(1e-6, Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y)));

    private static bool Same(IReadOnlyList<GeoPoint> a, IReadOnlyList<GeoPoint> b) =>
        (a[0] - b[0]).Length < 1e-9 && (a[1] - b[1]).Length < 1e-9 || (a[0] - b[1]).Length < 1e-9 && (a[1] - b[0]).Length < 1e-9;

    /// <summary>From one arm of an angle to the other, the short way round.</summary>
    private static List<(double X, double Y)> ArcOf((double X, double Y) corner, (double X, double Y) u, (double X, double Y) v, double size)
    {
        double from = Math.Atan2(u.Y, u.X), turn = Math.Atan2(u.X * v.Y - u.Y * v.X, u.X * v.X + u.Y * v.Y);
        return Enumerable.Range(0, 25).Select(k => (corner.X + Math.Cos(from + turn * k / 24) * size, corner.Y + Math.Sin(from + turn * k / 24) * size)).ToList();
    }

    /// <summary>Places for words beside a line, away from the middle of the drawing first.</summary>
    private static IEnumerable<(double X, double Y)> Beside((double X, double Y) a, (double X, double Y) b, double[] shares, double w, double h, (double X, double Y) from)
    {
        double far = Far(a, b), nx = -(b.Y - a.Y) / far, ny = (b.X - a.X) / far, off = Math.Abs(nx) * w / 2 + Math.Abs(ny) * h / 2 + 8;
        double side = (a.X + b.X) / 2 * nx + (a.Y + b.Y) / 2 * ny - from.X * nx - from.Y * ny;
        double way = side >= -1e-6 ? 1 : -1;
        foreach (double more in new[] { 0.0, 8.0 })
            foreach (double share in shares)
                foreach (double turn in new[] { way, -way })
                    yield return (a.X + (b.X - a.X) * share + nx * (off + more) * turn, a.Y + (b.Y - a.Y) * share + ny * (off + more) * turn);
    }

    /// <summary>Places for words outside a round line.</summary>
    private static IEnumerable<(double X, double Y)> Round(IReadOnlyList<(double X, double Y)> way, double[] shares, double w, double h)
    {
        foreach (int turn in new[] { 1, -1 })
            foreach (double share in shares)
            {
                int k = Math.Clamp((int)(share * (way.Count - 1)), 0, way.Count - 2);
                double far = Far(way[k], way[k + 1]), nx = -(way[k + 1].Y - way[k].Y) / far, ny = (way[k + 1].X - way[k].X) / far, off = Math.Abs(nx) * w / 2 + Math.Abs(ny) * h / 2 + 7;
                yield return (way[k].X + nx * off * turn, way[k].Y + ny * off * turn);
            }
    }
}
