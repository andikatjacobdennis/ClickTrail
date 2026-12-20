namespace ClickTrail.Core.Video;

/// <summary>
/// A drawing in layers: the centre of each box, the drawing's size and its lanes, and what a router needs to draw the
/// lines layer by layer: each box's layer, where each layer runs, where a long line passes through the layers between its
/// ends (keyed by its upper and lower box, in the order of the layers), and the lines back up that go round the outside.
/// </summary>
public sealed record LayeredLayout(
    List<(double X, double Y)> Centres, double Width, double Height, List<(double From, double To)> Lanes,
    IReadOnlyList<int> LayerOf, IReadOnlyList<(double From, double To)> Bands,
    IReadOnlyDictionary<(int Upper, int Lower), List<double>> Passes, IReadOnlyList<(int Upper, int Lower)> Loops);

/// <summary>
/// How lines meet a side of a box: spread along it, each in its own place; all at its middle (a dot, a ball); each
/// square to the box at its other end (a fork or a join); or by the corners (the ways out of a decision).
/// </summary>
public enum PortStyle { Spread, Centre, Bar, Corners }

/// <summary>
/// A line to route, from one box to another (their places in the list). Lines of one group (0 or more) that meet the
/// same box share one place on it and one trunk, as a parent's children do; -1 is a group of its own.
/// </summary>
public readonly record struct ChannelLine(int From, int To, int Group = -1);

/// <summary>
/// Right-angled lines for boxes laid out in layers, drawn the way people draw them. Each line meets a box on the side that
/// faces the other end, in a place of its own spread along that side in the order of the other ends (so lines do not
/// cross at the box), and straight when the boxes are level with each other. Between two layers each line that has to
/// step across gets its own track, the tracks ordered so that as few lines cross as can be. A long line runs straight
/// through the layers it passes, and a line back up a long way goes round the outside.
/// </summary>
public sealed class ChannelRouter
{
    private readonly IReadOnlyList<DiagramBox> _boxes;
    private readonly IReadOnlyList<int> _layer;
    private readonly IReadOnlyList<PortStyle> _style;
    private PortStyle StyleOf(int box) => box < _style.Count ? _style[box] : PortStyle.Spread;
    private readonly bool _across;
    private readonly double _spacing, _endRoom, _portGap;

    /// <param name="spacing">The least room between two lines side by side.</param>
    /// <param name="endRoom">The least length of the straight end of a line at a box (room for its arrowhead).</param>
    /// <param name="portGap">
    /// The least room between two places on one side of a box, so that arrowheads side by side stand clear of each
    /// other (at least <paramref name="spacing"/>).
    /// </param>
    public ChannelRouter(IReadOnlyList<DiagramBox> boxes, IReadOnlyList<int> layerOf, IReadOnlyList<PortStyle> styles, bool across,
        double spacing, double endRoom, double portGap = 0)
    {
        _portGap = Math.Max(spacing, portGap);
        _boxes = boxes;
        _layer = layerOf;
        _style = styles;
        _across = across;
        _spacing = spacing;
        _endRoom = endRoom;
    }

    // Along a layer (a) and down through the layers (d): x and y when the layers run down the frame, y and x across it.
    private double ALo(int b) => _across ? _boxes[b].Y : _boxes[b].X;
    private double AHi(int b) => _across ? _boxes[b].Bottom : _boxes[b].Right;
    private double AMid(int b) => (ALo(b) + AHi(b)) / 2;
    private double DLo(int b) => _across ? _boxes[b].X : _boxes[b].Y;
    private double DHi(int b) => _across ? _boxes[b].Right : _boxes[b].Bottom;
    private double DMid(int b) => (DLo(b) + DHi(b)) / 2;
    private (double X, double Y) P(double a, double d) => _across ? (d, a) : (a, d);

    private sealed class Wire
    {
        public int Line, Upper, Lower;
        public bool Reversed;
        public List<double> Passes = new();
        public End Top = null!, Bottom = null!;
    }

    /// <summary>Where a line meets a box: the box, the side (1 faces the next layer, -1 the one before), and its place.</summary>
    private sealed class End
    {
        public Wire Wire = null!;
        public int Box, Side, Group, Vertex;
        public double Toward;
        public Port Port = null!;
    }

    private sealed class Port
    {
        public double Lo, Hi, X;
        public bool Free, Shared;
    }

    private sealed class Piece
    {
        public Wire Wire = null!;
        public int Index;
        public double Up, Low;
        public Port? UpPort, LowPort;
        public double? Track;
    }

    /// <summary>
    /// The routes, by the place of each line in <paramref name="lines"/>: points from the first box to the second. A line
    /// this cannot route (its boxes in one layer, say) is left out, for another router.
    /// </summary>
    /// <param name="passes">Where each long line passes through the layers between its ends, along the layers.</param>
    /// <param name="movePasses">
    /// Whether a long line may move where it passes through the layers, to run straight into the place kept for it on its
    /// lower box (for layers read from where the boxes are; a laid-out drawing has its passes placed already).
    /// </param>
    public Dictionary<int, List<(double X, double Y)>> Route(IReadOnlyList<ChannelLine> lines, IReadOnlyDictionary<(int Upper, int Lower), List<double>> passes,
        bool movePasses = false)
    {
        var routes = new Dictionary<int, List<(double X, double Y)>>();
        int n = _boxes.Count;
        if (n == 0 || _layer.Count != n) return routes;
        int layers = _layer.Max() + 1;
        var bandLo = Enumerable.Repeat(double.PositiveInfinity, layers).ToArray();
        var bandHi = Enumerable.Repeat(double.NegativeInfinity, layers).ToArray();
        for (int b = 0; b < n; b++)
        {
            bandLo[_layer[b]] = Math.Min(bandLo[_layer[b]], DLo(b));
            bandHi[_layer[b]] = Math.Max(bandHi[_layer[b]], DHi(b));
        }

        var wires = new List<Wire>();
        var loops = new List<Wire>();
        for (int i = 0; i < lines.Count; i++)
        {
            var (f, t, _) = lines[i];
            if (f == t || f < 0 || t < 0 || f >= n || t >= n || _layer[f] == _layer[t]) continue;
            bool reversed = _layer[f] > _layer[t];
            var w = new Wire { Line = i, Upper = reversed ? t : f, Lower = reversed ? f : t, Reversed = reversed };
            if (passes.TryGetValue((w.Upper, w.Lower), out var through)) w.Passes = through.ToList();
            else if (_layer[w.Lower] - _layer[w.Upper] > 1)
            {
                loops.Add(w);
                continue;
            }
            if (w.Passes.Count != _layer[w.Lower] - _layer[w.Upper] - 1) continue;
            wires.Add(w);
        }
        // Lines that pass through the same places run side by side.
        foreach (var g in wires.Where(w => w.Passes.Count > 0).GroupBy(w => (w.Upper, w.Lower)))
        {
            var list = g.OrderBy(w => w.Line).ToList();
            for (int j = 0; j < list.Count; j++)
            {
                double shift = (j - (list.Count - 1) / 2.0) * _spacing;
                list[j].Passes = list[j].Passes.Select(p => p + shift).ToList();
            }
        }

        // Each line's ends: on the side of each box that faces the other.
        var sides = new Dictionary<(int Box, int Side), List<End>>();
        void Add(End e)
        {
            if (!sides.TryGetValue((e.Box, e.Side), out var list)) sides[(e.Box, e.Side)] = list = new List<End>();
            list.Add(e);
        }
        foreach (var w in wires)
        {
            int group = lines[w.Line].Group;
            w.Top = new End { Wire = w, Box = w.Upper, Side = 1, Group = group, Toward = w.Passes.Count > 0 ? w.Passes[0] : AMid(w.Lower) };
            w.Bottom = new End { Wire = w, Box = w.Lower, Side = -1, Group = group, Toward = w.Passes.Count > 0 ? w.Passes[^1] : AMid(w.Upper) };
            Add(w.Top);
            Add(w.Bottom);
        }

        // The places on each side: spread in the order of the other ends, so that lines do not cross at the box.
        var corners = new List<(int Box, int Side, List<End> Ends)>();
        // Each side's spread: the stretch the places share, and the wider stretch a straight line may use (nearer the corners).
        var spread = new List<(double Lo, double Hi, double OuterLo, double OuterHi, List<(Port Port, List<End> Ends, double Even)> Places)>();
        foreach (var ((box, side), ends) in sides.OrderBy(x => x.Key.Box).ThenBy(x => x.Key.Side))
        {
            var style = _style.Count > box ? _style[box] : PortStyle.Spread;
            double lo = ALo(box), hi = AHi(box), margin = Math.Min(_spacing, (hi - lo) * 0.2);
            if (style == PortStyle.Corners && ends.Count is >= 2 and <= 3) corners.Add((box, side, ends));
            if (style is PortStyle.Centre or PortStyle.Corners)
            {
                var middle = new Port { Lo = AMid(box), Hi = AMid(box), X = AMid(box), Shared = ends.Count > 1 };
                foreach (var e in ends) e.Port = middle;
                continue;
            }
            if (style == PortStyle.Bar)
            {
                foreach (var e in ends)
                    e.Port = new Port { Lo = lo + margin, Hi = hi - margin, X = Math.Clamp(e.Toward, lo + margin, Math.Max(lo + margin, hi - margin)) };
                continue;
            }
            var places = ends.GroupBy(e => e.Group >= 0 ? e.Group : -1 - e.Wire.Line)
                .Select(g => g.ToList())
                .OrderBy(g => g.Average(e => e.Toward)).ThenBy(g => g.Min(e => e.Wire.Line)).ToList();
            double from = lo + margin, length = Math.Max(0, hi - lo - 2 * margin);
            var kept = new List<(Port Port, List<End> Ends, double Even)>();
            double keep = Math.Min(_spacing * 0.4, (hi - lo) * 0.1);
            spread.Add((from, from + length, lo + keep, hi - keep, kept));
            for (int k = 0; k < places.Count; k++)
            {
                double slotLo = from + length * k / places.Count, slotHi = from + length * (k + 1) / places.Count;
                var port = new Port
                {
                    Lo = slotLo + (k > 0 ? _portGap / 2 : 0),
                    Hi = slotHi - (k < places.Count - 1 ? _portGap / 2 : 0),
                    X = (slotLo + slotHi) / 2,
                    Free = places[k].Count == 1,
                    Shared = places[k].Count > 1,
                };
                if (port.Hi < port.Lo) port.Lo = port.Hi = port.X;
                foreach (var e in places[k]) e.Port = port;
                kept.Add((port, places[k], port.X));
            }
        }

        // A long line that steps from side to side as it passes the layers runs at one place through all of them, where it
        // can: between the same boxes and the same other lines as before in each layer, so that no crossing is added.
        foreach (var w in wires.Where(w => w.Passes.Count > 0).OrderByDescending(w => w.Passes.Count).ThenBy(w => w.Line))
        {
            int first = _layer[w.Upper] + 1;
            double common0 = double.NegativeInfinity, common1 = double.PositiveInfinity;
            for (int j = 0; j < w.Passes.Count; j++)
            {
                int layer = first + j;
                double x = w.Passes[j], l = double.NegativeInfinity, h = double.PositiveInfinity;
                for (int b = 0; b < n; b++)
                {
                    if (_layer[b] != layer) continue;
                    if (AHi(b) <= x) l = Math.Max(l, AHi(b) + _spacing);
                    else if (ALo(b) >= x) h = Math.Min(h, ALo(b) - _spacing);
                    else l = h = x;
                }
                foreach (var o in wires)
                {
                    if (o == w || o.Passes.Count == 0 || layer <= _layer[o.Upper] || layer >= _layer[o.Lower]) continue;
                    double ox = o.Passes[layer - _layer[o.Upper] - 1];
                    if (ox < x || ox == x && o.Line < w.Line) l = Math.Max(l, ox + _spacing);
                    else h = Math.Min(h, ox - _spacing);
                }
                common0 = Math.Max(common0, Math.Min(l, x));
                common1 = Math.Min(common1, Math.Max(h, x));
            }
            if (common0 > common1 + 1e-6) continue;
            // Within that stretch: where both boxes can take the line straight, if they overlap along the layers; else
            // nearest to where the line passed. Not for a decision, which may take the line by a corner: there it must
            // pass beyond the corner, where the layout put it.
            var sorted = w.Passes.OrderBy(x => x).ToList();
            double target = sorted[sorted.Count / 2];
            double both0 = Math.Max(ALo(w.Upper), ALo(w.Lower)), both1 = Math.Min(AHi(w.Upper), AHi(w.Lower));
            bool decision = StyleOf(w.Upper) == PortStyle.Corners || StyleOf(w.Lower) == PortStyle.Corners;
            if (both0 <= both1 && !decision) target = Math.Clamp(target, both0 + _spacing / 2, Math.Max(both0 + _spacing / 2, both1 - _spacing / 2));
            double at = Math.Clamp(target, common0, common1);
            w.Passes = w.Passes.Select(_ => at).ToList();
        }

        // A decision's ways out (or in) by its corners: the one under it from its point, the others from the corners
        // nearest their other ends, if nothing in its layer is in the way.
        double Next(End e) => e.Side > 0
            ? (e.Wire.Passes.Count > 0 ? e.Wire.Passes[0] : e.Wire.Bottom.Port.X)
            : (e.Wire.Passes.Count > 0 ? e.Wire.Passes[^1] : e.Wire.Top.Port.X);
        foreach (var (box, side, ends) in corners)
        {
            var sorted = ends.OrderBy(Next).ThenBy(e => e.Wire.Line).ToList();
            double lo = ALo(box), hi = AHi(box);
            var vertex = new int[sorted.Count];
            // Out of a corner only with room for a straight run as long as an arrowhead before the line turns: the other
            // end beyond that run, or able to take the line there (its box reaching past it).
            bool Under(double x) => x >= lo + _spacing && x <= hi - _spacing;
            double? Reach(End e, int dir)
            {
                double want = dir > 0 ? hi + _endRoom : lo - _endRoom, x = Next(e);
                if (dir > 0 ? x > want : x < want) return x;
                // A long line: out of the corner as far as an arrowhead, then round to where it passes the next layer.
                if (e.Wire.Passes.Count > 0) return want;
                var other = (e.Side > 0 ? e.Wire.Bottom : e.Wire.Top).Port;
                if (!other.Free || other.Shared || (dir > 0 ? other.Hi < want : other.Lo > want)) return null;
                return want;
            }
            var reach = new double?[sorted.Count];
            // The line flowing on through the decision (in at the top, out at the bottom) keeps its point; a line back
            // up the drawing takes the corner on its side.
            var flowing = sorted.Where(e => !e.Wire.Reversed).ToList();
            if (sorted.Count == 2 && flowing.Count == 1)
            {
                int main = sorted.IndexOf(flowing[0]), back = 1 - main;
                reach[back] = Reach(sorted[back], back > main ? 1 : -1);
            }
            else if (sorted.Count == 2)
            {
                double a = Next(sorted[0]), b = Next(sorted[1]);
                if (Under(a)) reach[1] = Reach(sorted[1], 1);
                else if (Under(b)) reach[0] = Reach(sorted[0], -1);
                else
                {
                    reach[0] = Reach(sorted[0], -1);
                    reach[1] = Reach(sorted[1], 1);
                }
            }
            else
            {
                reach[0] = Reach(sorted[0], -1);
                reach[2] = Reach(sorted[2], 1);
            }
            for (int k = 0; k < sorted.Count; k++) vertex[k] = reach[k] is null ? 0 : k == 0 ? -1 : 1;
            var middle = new Port { Lo = AMid(box), Hi = AMid(box), X = AMid(box) };
            int atMiddle = 0;
            for (int k = 0; k < sorted.Count; k++)
            {
                var e = sorted[k];
                double x = reach[k] ?? Next(e);
                if (vertex[k] != 0 && !InTheWay(box, vertex[k] < 0 ? x : hi, vertex[k] < 0 ? lo : x, e.Wire))
                {
                    e.Vertex = vertex[k];
                    e.Port = new Port { Lo = x, Hi = x, X = x };
                    var other = e.Side > 0 ? e.Wire.Bottom : e.Wire.Top;
                    if (e.Wire.Passes.Count == 0)
                    {
                        // The other end takes the line where the run from the corner ends.
                        other.Port.X = x;
                        other.Port.Free = false;
                    }
                    continue;
                }
                e.Vertex = 0;
                e.Port = middle;
                atMiddle++;
            }
            middle.Shared = atMiddle > 1;
        }

        // A long line passing through layers read from the boxes: moved to run straight into its place on the lower box,
        // where nothing else in those layers is in the way.
        if (movePasses)
            foreach (var w in wires.Where(w => w.Passes.Count > 0 && w.Bottom.Vertex == 0).OrderBy(w => w.Line))
            {
                double x = w.Bottom.Port.X;
                bool Room(int layer) =>
                    !Enumerable.Range(0, n).Any(b => _layer[b] == layer && x > ALo(b) - _spacing / 2 && x < AHi(b) + _spacing / 2)
                    && !wires.Any(o => o != w && o.Passes.Count > 0 && layer > _layer[o.Upper] && layer < _layer[o.Lower]
                        && Math.Abs(o.Passes[layer - _layer[o.Upper] - 1] - x) < _spacing);
                if (Enumerable.Range(_layer[w.Upper] + 1, w.Passes.Count).All(Room)) w.Passes = w.Passes.Select(_ => x).ToList();
            }

        // Where each place may slide: the k-th of n places on a side from the side's start plus k times the room kept
        // between places, to its end less n - 1 - k times it; a place at the middle of a box, or a point a long line passes
        // through, stays where it is; a place on a bar may go anywhere along it.
        var slide = new Dictionary<Port, (double Lo, double Hi)>();
        foreach (var (lo, hi, outerLo, outerHi, places) in spread)
        {
            int count = places.Count;
            double room = count > 1 ? Math.Min(_portGap, (hi - lo) / (count - 1)) : 0;
            for (int k = 0; k < count; k++)
                slide[places[k].Port] = (outerLo + k * room, Math.Max(outerLo + k * room, outerHi - (count - 1 - k) * room));
        }
        (double Lo, double Hi) SlideOf(End e)
        {
            if (e.Wire.Passes.Count > 0)
            {
                double x = e.Side > 0 ? e.Wire.Passes[0] : e.Wire.Passes[^1];
                return (x, x);
            }
            var port = (e.Side > 0 ? e.Wire.Bottom : e.Wire.Top).Port;
            if (slide.TryGetValue(port, out var range)) return port.Shared ? (port.X, port.X) : range;
            return port.Lo < port.Hi && !port.Shared && StyleOf(e.Side > 0 ? e.Wire.Lower : e.Wire.Upper) == PortStyle.Bar ? (port.Lo, port.Hi) : (port.X, port.X);
        }

        // Each place on a side slides to sit straight across from the other end of its line, when the two can face each
        // other: both to the middle of the stretch where their slides overlap. The others keep their even spread. The
        // order and the room between them are kept (least squares, the straight ones weighted most), and the sides are
        // visited in turn a few times so that the two ends of a line meet.
        for (int round = 0; round < 3; round++)
            foreach (var (lo, hi, outerLo, outerHi, places) in spread)
            {
                int count = places.Count;
                double room = count > 1 ? Math.Min(_portGap, (hi - lo) / (count - 1)) : 0;
                var wanted = new double[count];
                var weight = new double[count];
                for (int k = 0; k < count; k++)
                {
                    var (port, ends, even) = places[k];
                    double other = double.NaN;
                    if (ends.Count == 1)
                    {
                        var (myLo, myHi) = slide[port];
                        var (theirLo, theirHi) = SlideOf(ends[0]);
                        double from = Math.Max(myLo, theirLo), to = Math.Min(myHi, theirHi);
                        // Straight across when the two can face each other, even near a corner: better than a small jog.
                        if (from <= to + 1e-6) other = (from + to) / 2;
                    }
                    bool level = !double.IsNaN(other);
                    wanted[k] = (level ? other : even) - k * room;
                    // A place that can face its other end gets its way over any number that only keep an even spread
                    // (pooled with one, it would stop a pixel or two short, and the line would show a slip).
                    weight[k] = level ? 1_000_000 : 1;
                }
                var fit = DiagramLayout.Increasing(wanted, weight);
                for (int k = 0; k < count; k++)
                {
                    var port = places[k].Port;
                    port.X = Math.Clamp(fit[k] + k * room, outerLo + k * room, Math.Max(outerLo + k * room, outerHi - (count - 1 - k) * room));
                    port.Lo = Math.Min(port.Lo, port.X);
                    port.Hi = Math.Max(port.Hi, port.X);
                }
            }

        // Straight where the two ends can be level: a free end moves within its place to meet the other.
        foreach (var w in wires.OrderBy(w => w.Top.Port.Free && w.Bottom.Port.Free ? 1 : 0).ThenBy(w => w.Line))
        {
            if (w.Passes.Count > 0)
            {
                Snap(w.Top.Port, w.Passes[0]);
                Snap(w.Bottom.Port, w.Passes[^1]);
                continue;
            }
            var (a, b) = (w.Top.Port, w.Bottom.Port);
            if (a.Free && b.Free)
            {
                double lo = Math.Max(a.Lo, b.Lo), hi = Math.Min(a.Hi, b.Hi);
                if (lo <= hi + 1e-6)
                {
                    a.X = b.X = Math.Clamp((a.X + b.X) / 2, lo, Math.Max(lo, hi));
                    a.Free = b.Free = false;
                }
            }
            else if (a.Free) Snap(a, b.X);
            else if (b.Free) Snap(b, a.X);
        }

        // A jog smaller than half the room kept between places reads as a slip of the pen, not a step: one end moves to
        // meet the other, where that keeps it on its side, clear of the corners, on the same side of every other place
        // and at least half a spacing from it.
        var sideOf = new Dictionary<Port, (double Lo, double Hi, List<Port> Ports)>();
        foreach (var (_, _, outerLo, outerHi, places) in spread)
        {
            var ports = places.Select(p => p.Port).ToList();
            foreach (var p in ports) sideOf[p] = (outerLo, outerHi, ports);
        }
        bool Meet(Port p, double x)
        {
            if (p.Shared || !sideOf.TryGetValue(p, out var side) || x < side.Lo - 1e-6 || x > side.Hi + 1e-6) return false;
            foreach (var q in side.Ports)
                if (q != p && (Math.Sign(q.X - p.X) != Math.Sign(q.X - x) || Math.Abs(q.X - x) < _spacing / 2)) return false;
            p.X = x;
            return true;
        }
        bool Small(double a, double b) => Math.Abs(a - b) > 1e-6 && Math.Abs(a - b) < _portGap / 2;
        foreach (var w in wires.OrderBy(w => w.Line))
        {
            var (a, b) = (w.Top.Port, w.Bottom.Port);
            if (w.Passes.Count > 0)
            {
                // A long line's ends move to where it passes the layers next to them.
                if (Small(a.X, w.Passes[0])) Meet(a, w.Passes[0]);
                if (Small(b.X, w.Passes[^1])) Meet(b, w.Passes[^1]);
                continue;
            }
            if (!Small(a.X, b.X)) continue;
            if (!Meet(b, a.X)) Meet(a, b.X);
        }

        // Between each two layers: the parts of the lines that step across, each on a track of its own.
        var pieces = new List<Piece>[Math.Max(0, layers - 1)];
        for (int c = 0; c < pieces.Length; c++) pieces[c] = new List<Piece>();
        var pieceOf = new Dictionary<(Wire, int), Piece>();
        foreach (var w in wires)
        {
            var xs = new List<double> { w.Top.Port.X };
            xs.AddRange(w.Passes);
            xs.Add(w.Bottom.Port.X);
            for (int i = 0; i + 1 < xs.Count; i++)
            {
                var p = new Piece
                {
                    Wire = w, Index = i, Up = xs[i], Low = xs[i + 1],
                    UpPort = i == 0 && w.Top.Port.Shared ? w.Top.Port : null,
                    LowPort = i == xs.Count - 2 && w.Bottom.Port.Shared ? w.Bottom.Port : null,
                };
                pieces[_layer[w.Upper] + i].Add(p);
                pieceOf[(w, i)] = p;
            }
        }
        for (int c = 0; c < pieces.Length; c++) Tracks(pieces[c], bandHi[c], bandLo[c + 1]);

        foreach (var w in wires)
        {
            var points = new List<(double A, double D)>();
            if (w.Top.Vertex != 0)
            {
                points.Add((w.Top.Vertex < 0 ? ALo(w.Upper) : AHi(w.Upper), DMid(w.Upper)));
                points.Add((w.Top.Port.X, DMid(w.Upper)));
            }
            else points.Add((w.Top.Port.X, DHi(w.Upper)));
            for (int i = 0; i <= w.Passes.Count; i++)
            {
                var p = pieceOf[(w, i)];
                if (p.Track is not { } y) continue;
                points.Add((p.Up, y));
                points.Add((p.Low, y));
            }
            if (w.Bottom.Vertex != 0)
            {
                points.Add((w.Bottom.Port.X, DMid(w.Lower)));
                points.Add((w.Bottom.Vertex < 0 ? ALo(w.Lower) : AHi(w.Lower), DMid(w.Lower)));
            }
            else points.Add((w.Bottom.Port.X, DLo(w.Lower)));
            var route = DiagramRouter.Simplify(points.Select(p => P(p.A, p.D)).ToList());
            if (w.Reversed) route.Reverse();
            if (Clear(route, w.Upper, w.Lower)) routes[w.Line] = route;
        }

        Loops(loops, wires, routes);
        return routes;
    }

    /// <summary>Whether a route keeps out of every box but its own two (else it is left for another router).</summary>
    private bool Clear(List<(double X, double Y)> route, int a, int b)
    {
        for (int i = 1; i < route.Count; i++)
        {
            double x0 = Math.Min(route[i - 1].X, route[i].X), x1 = Math.Max(route[i - 1].X, route[i].X);
            double y0 = Math.Min(route[i - 1].Y, route[i].Y), y1 = Math.Max(route[i - 1].Y, route[i].Y);
            for (int k = 0; k < _boxes.Count; k++)
            {
                if (k == a || k == b) continue;
                var box = _boxes[k];
                if (x1 > box.X + 1 && x0 < box.Right - 1 && y1 > box.Y + 1 && y0 < box.Bottom - 1) return false;
            }
        }
        return true;
    }

    /// <summary>
    /// Layers read from where the boxes already are (boxes in zones, or some placed by hand): boxes whose spans down
    /// through the layers overlap are one layer. A long line passes through the layers between its ends where there is
    /// room, as near as can be to the middle of its lower box, so that it runs straight down into it.
    /// </summary>
    public static (List<int> LayerOf, Dictionary<(int Upper, int Lower), List<double>> Passes) Derive(
        IReadOnlyList<DiagramBox> boxes, IReadOnlyList<ChannelLine> lines, bool across, double spacing)
    {
        int n = boxes.Count;
        double ALo(int b) => across ? boxes[b].Y : boxes[b].X;
        double AHi(int b) => across ? boxes[b].Bottom : boxes[b].Right;
        double DLo(int b) => across ? boxes[b].X : boxes[b].Y;
        double DHi(int b) => across ? boxes[b].Right : boxes[b].Bottom;
        var layerOf = new List<int>(new int[n]);
        int layer = -1;
        double reach = double.NegativeInfinity;
        foreach (int b in Enumerable.Range(0, n).OrderBy(DLo).ThenBy(b => b))
        {
            if (DLo(b) >= reach - 0.5) layer++;
            layerOf[b] = layer;
            reach = Math.Max(reach, DHi(b));
        }
        var passes = new Dictionary<(int Upper, int Lower), List<double>>();
        var taken = new Dictionary<int, List<(double Lo, double Hi)>>();
        for (int b = 0; b < n; b++)
        {
            if (!taken.TryGetValue(layerOf[b], out var list)) taken[layerOf[b]] = list = new();
            list.Add((ALo(b) - spacing, AHi(b) + spacing));
        }
        var pairs = lines.Where(l => l.From != l.To && l.From >= 0 && l.To >= 0 && l.From < n && l.To < n && Math.Abs(layerOf[l.From] - layerOf[l.To]) > 1)
            .Select(l => layerOf[l.From] < layerOf[l.To] ? (l.From, l.To) : (l.To, l.From)).Distinct()
            .OrderBy(p => (ALo(p.Item2) + AHi(p.Item2)) / 2).ThenBy(p => p.Item1).ToList();
        // One place for all the layers a line passes through, so that it runs straight down through them: free in every
        // one of them, as near as can be to the middle of its lower box, and on the side of its upper box when two places
        // are as near (so that lines into one box do not cross on the way).
        foreach (var (upper, lower) in pairs)
        {
            double wanted = (ALo(lower) + AHi(lower)) / 2, from = (ALo(upper) + AHi(upper)) / 2;
            var layersBetween = Enumerable.Range(layerOf[upper] + 1, layerOf[lower] - layerOf[upper] - 1).ToList();
            var blocked = layersBetween.SelectMany(l => taken[l]).ToList();
            bool Free(double p) => !blocked.Any(x => p > x.Lo + 1e-6 && p < x.Hi - 1e-6);
            double at = Free(wanted) ? wanted
                : blocked.SelectMany(x => new[] { x.Lo, x.Hi }).Where(Free)
                    .OrderBy(p => Math.Round(Math.Abs(p - wanted), 3)).ThenBy(p => Math.Abs(p - from)).DefaultIfEmpty(wanted).First();
            foreach (int l in layersBetween) taken[l].Add((at - spacing, at + spacing));
            passes[(upper, lower)] = layersBetween.Select(_ => at).ToList();
        }
        return (layerOf, passes);
    }

    /// <summary>A free place moves to <paramref name="x"/> if that is within it, so that its line runs straight.</summary>
    private static void Snap(Port port, double x)
    {
        if (!port.Free || x < port.Lo - 1e-6 || x > port.Hi + 1e-6) return;
        port.X = x;
        port.Free = false;
    }

    /// <summary>Whether a line along a box's layer between two places would meet another box or long line in that layer.</summary>
    private bool InTheWay(int box, double from, double to, Wire self)
    {
        double lo = Math.Min(from, to) - _spacing / 2, hi = Math.Max(from, to) + _spacing / 2;
        for (int b = 0; b < _boxes.Count; b++)
            if (b != box && _layer[b] == _layer[box] && ALo(b) < hi && AHi(b) > lo) return true;
        return false;
    }

    /// <summary>
    /// Tracks for the parts of lines between two layers. Parts that share a place on a box share a track (a trunk). Where
    /// two parts overlap along the layers, the one that comes down where the other goes on down goes above it, else the
    /// one whose lines would cross the other's fewer times; then each part takes the first track below every
    /// overlapping part above it, and the tracks are spread across the gap.
    /// </summary>
    private void Tracks(List<Piece> pieces, double top, double bottom)
    {
        int count = pieces.Count;
        if (count == 0) return;
        var parent = Enumerable.Range(0, count).ToArray();
        int Find(int i) => parent[i] == i ? i : parent[i] = Find(parent[i]);
        for (int i = 0; i < count; i++)
            for (int j = i + 1; j < count; j++)
            {
                bool shared = pieces[i].UpPort is { } u && ReferenceEquals(u, pieces[j].UpPort)
                    || pieces[i].LowPort is { } l && ReferenceEquals(l, pieces[j].LowPort);
                if (shared) parent[Find(i)] = Find(j);
            }
        var parts = Enumerable.Range(0, count).GroupBy(Find).Select(g => g.Select(i => pieces[i]).ToList())
            .Select(members => (Members: members,
                Ups: members.Select(p => p.Up).Distinct().ToList(),
                Lows: members.Select(p => p.Low).Distinct().ToList(),
                Lo: members.Min(p => Math.Min(p.Up, p.Low)),
                Hi: members.Max(p => Math.Max(p.Up, p.Low))))
            .Where(x => x.Hi - x.Lo > 0.01)
            .OrderBy(x => x.Lo).ThenBy(x => x.Members.Min(p => p.Wire.Line)).ToList();
        int k = parts.Count;
        if (k == 0) return;
        bool Inside(double x, int i) => x > parts[i].Lo + 0.01 && x < parts[i].Hi - 0.01;
        bool Overlap(int i, int j) => parts[i].Lo < parts[j].Hi + _spacing / 2 && parts[j].Lo < parts[i].Hi + _spacing / 2;
        // How many times lines cross if i is above j; and, counted far above any crossing, how many times i would go down
        // where j comes down from above, so that the two would run on top of each other between their tracks (the
        // vertical constraints of channel routing: a line down from above at an x takes its track above one that goes
        // on down at that x).
        int Cost(int i, int j) => parts[j].Ups.Count(x => Inside(x, i)) + parts[i].Lows.Count(x => Inside(x, j))
            + 100 * parts[i].Lows.Count(x => parts[j].Ups.Any(y => Math.Abs(x - y) < _spacing / 2));
        var left = new List<int>(Enumerable.Range(0, k));
        var order = new List<int>();
        while (left.Count > 0)
        {
            int pick = left.FirstOrDefault(i => !left.Any(j => j != i && Overlap(i, j) && Cost(j, i) < Cost(i, j)), -1);
            if (pick < 0)
                pick = left.OrderBy(i => left.Where(j => j != i && Overlap(i, j)).Sum(j => Cost(i, j) - Cost(j, i))).First();
            order.Add(pick);
            left.Remove(pick);
        }
        var track = new int[k];
        for (int a = 0; a < order.Count; a++)
        {
            int i = order[a];
            for (int b = 0; b < a; b++) if (Overlap(i, order[b])) track[i] = Math.Max(track[i], track[order[b]] + 1);
        }
        int tracks = track.Max() + 1;
        double room = bottom - top;
        double first = top + Math.Min(_endRoom, room / 2), last = bottom - Math.Min(_endRoom, room / 2);
        // Evenly across the gap; or, when that would leave too short an end at a box, evenly from the first to the last.
        double Even(int t) => top + room * (t + 1) / (tracks + 1);
        bool fits = last <= first || Even(0) >= first - 1e-6 && Even(tracks - 1) <= last + 1e-6;
        for (int i = 0; i < k; i++)
        {
            double y = fits ? Even(track[i]) : tracks == 1 ? (first + last) / 2 : first + (last - first) * track[i] / (tracks - 1);
            foreach (var p in parts[i].Members) p.Track = y;
        }
    }

    /// <summary>
    /// Lines back up past a layer or more: out of the side of the lower box at the edge of the layers, round the outside
    /// of everything between, and into the side of the upper box. Each further out than any it goes round.
    /// </summary>
    private void Loops(List<Wire> loops, List<Wire> wires, Dictionary<int, List<(double X, double Y)>> routes)
    {
        if (loops.Count == 0) return;
        var along = new List<(int Layer, double Lo, double Hi)>();
        for (int b = 0; b < _boxes.Count; b++) along.Add((_layer[b], ALo(b), AHi(b)));
        foreach (var w in wires)
            for (int j = 0; j < w.Passes.Count; j++) along.Add((_layer[w.Upper] + 1 + j, w.Passes[j], w.Passes[j]));
        double gap = Math.Max(_endRoom, 2 * _spacing);
        var placed = new List<(int Side, int Top, int Bottom, double Outer)>();
        var stubs = new Dictionary<(int Box, int Side), List<Wire>>();
        var chosen = new List<(Wire Wire, int Side, double Outer)>();
        foreach (var w in loops.OrderBy(w => _layer[w.Lower] - _layer[w.Upper]).ThenBy(w => w.Line))
        {
            int top = _layer[w.Upper], bottom = _layer[w.Lower];
            bool First(int box) => along.Where(x => x.Layer == _layer[box]).All(x => x.Lo >= ALo(box) - 1e-6);
            bool Last(int box) => along.Where(x => x.Layer == _layer[box]).All(x => x.Hi <= AHi(box) + 1e-6);
            var span = along.Where(x => x.Layer >= top && x.Layer <= bottom).ToList();
            double low = span.Min(x => x.Lo) - gap, high = span.Max(x => x.Hi) + gap;
            foreach (var p in placed.Where(p => p.Top <= bottom && p.Bottom >= top))
            {
                if (p.Side < 0) low = Math.Min(low, p.Outer - _spacing);
                else high = Math.Max(high, p.Outer + _spacing);
            }
            bool canLow = First(w.Upper) && First(w.Lower), canHigh = Last(w.Upper) && Last(w.Lower);
            if (!canLow && !canHigh) continue;
            double viaLow = ALo(w.Upper) - low + ALo(w.Lower) - low, viaHigh = high - AHi(w.Upper) + high - AHi(w.Lower);
            int side = !canLow ? 1 : !canHigh ? -1 : viaHigh < viaLow - 1e-6 ? 1 : -1;
            double outer = side < 0 ? low : high;
            placed.Add((side, top, bottom, outer));
            chosen.Add((w, side, outer));
            foreach (int box in new[] { w.Upper, w.Lower })
            {
                if (!stubs.TryGetValue((box, side), out var list)) stubs[(box, side)] = list = new List<Wire>();
                list.Add(w);
            }
        }
        double Stub(int box, int side, Wire w)
        {
            var list = stubs[(box, side)];
            int at = list.IndexOf(w);
            double room = Math.Min(_portGap, (DHi(box) - DLo(box)) / (list.Count + 1));
            return DMid(box) + (at - (list.Count - 1) / 2.0) * room;
        }
        foreach (var (w, side, outer) in chosen)
        {
            double edgeUpper = side < 0 ? ALo(w.Upper) : AHi(w.Upper), edgeLower = side < 0 ? ALo(w.Lower) : AHi(w.Lower);
            double dUpper = Stub(w.Upper, side, w), dLower = Stub(w.Lower, side, w);
            var route = new List<(double X, double Y)>
            {
                P(edgeUpper, dUpper), P(outer, dUpper), P(outer, dLower), P(edgeLower, dLower),
            };
            if (w.Reversed) route.Reverse();
            if (Clear(route, w.Upper, w.Lower)) routes[w.Line] = route;
        }
    }
}
