namespace ClickTrail.Core.Video;

/// <summary>What a figure is drawn as.</summary>
public enum FigureKind
{
    /// <summary>A shape (<see cref="Figure.Shape"/>) with words, an icon or both in it. Without a fill and an edge: only the words.</summary>
    Box,
    /// <summary>A line of its own (<see cref="Figure.Data"/>, written as SVG paths are) stretched over the figure's place.</summary>
    Path,
    /// <summary>A line from one figure to another, which goes with them as they move.</summary>
    Link,
    /// <summary>A formula in the usual notation.</summary>
    Formula,
    /// <summary>A picture file.</summary>
    Picture,
    /// <summary>A window into a 3D scene (<see cref="Figure.World"/>), painted with light and shadows.</summary>
    Space,
}

/// <summary>How a figure looks at one moment.</summary>
public readonly record struct FigureNow
{
    /// <summary>Its middle and its size on the sheet.</summary>
    public double X { get; init; }
    public double Y { get; init; }
    public double W { get; init; }
    public double H { get; init; }
    public double Opacity { get; init; }
    public double Scale { get; init; }
    public double Turn { get; init; }
    /// <summary>How much of its line is drawn, and how much of its text is typed (0 to 1).</summary>
    public double Drawn { get; init; }
    public double Typed { get; init; }
    /// <summary>A light round it (0 to 1).</summary>
    public double Glow { get; init; }
    public double Thick { get; init; }
    public (string From, string To, double Share) Fill { get; init; }
    public (string From, string To, double Share) Edge { get; init; }
    public (string From, string To, double Share) Ink { get; init; }
    public (string From, string To, double Share) Text { get; init; }

    public bool Seen => Opacity > 0.004 && Scale > 0.001;
}

/// <summary>A number over time: what it is at first, then each change with when it starts, how long it takes and how it moves.</summary>
internal sealed class NumberTrack
{
    private double _first;
    private List<(double At, double Seconds, double Value, Ease Ease)>? _keys;

    public NumberTrack(double first) => _first = first;

    public double First { get => _first; set => _first = value; }
    public double Last => _keys is { Count: > 0 } k ? k[^1].Value : _first;
    public bool Changes => _keys is { Count: > 0 };

    public void Set(double at, double value, double seconds, Ease ease)
    {
        _keys ??= new();
        int k = _keys.Count;
        while (k > 0 && _keys[k - 1].At > at) k--;
        _keys.Insert(k, (at, seconds, value, ease));
    }

    /// <summary>A change that starts before the last one is done carries on from where that one is, so nothing jumps.</summary>
    public double At(double t)
    {
        double v = _first;
        if (_keys is not null)
            foreach (var (at, seconds, value, ease) in _keys)
            {
                if (t < at) break;
                v = seconds <= 0 || t >= at + seconds ? value : v + (value - v) * ease.At((t - at) / seconds);
            }
        return v;
    }

    public IEnumerable<(double From, double To)> Spans => _keys?.Select(k => (k.At, k.At + k.Seconds)) ?? Array.Empty<(double, double)>();

    /// <summary>Each change that makes it more: when, how long it takes, from what to what.</summary>
    public IEnumerable<(double At, double Seconds, double From, double To)> Rises
    {
        get
        {
            double last = _first;
            foreach (var (at, seconds, value, _) in _keys ?? new()) { if (value > last) yield return (at, seconds, last, value); last = value; }
        }
    }
}

/// <summary>A word (a colour's name, a text) over time.</summary>
internal sealed class WordTrack
{
    private string _first;
    private List<(double At, double Seconds, string Value)>? _keys;

    public WordTrack(string first) => _first = first;

    public string First { get => _first; set => _first = value; }
    public string Last => _keys is { Count: > 0 } k ? k[^1].Value : _first;

    public void Set(double at, string value, double seconds)
    {
        _keys ??= new();
        int k = _keys.Count;
        while (k > 0 && _keys[k - 1].At > at) k--;
        _keys.Insert(k, (at, seconds, value));
    }

    public (string From, string To, double Share) At(double t)
    {
        string now = _first;
        if (_keys is not null)
            foreach (var (at, seconds, value) in _keys)
            {
                if (t < at) break;
                if (seconds > 0 && t < at + seconds && value != now && !_keys.Any(k => k.At > at && k.At <= t))
                    return (now, value, (t - at) / seconds);
                now = value;
            }
        return (now, now, 1);
    }

    public IEnumerable<(double From, double To)> Spans => _keys?.Select(k => (k.At, k.At + k.Seconds)) ?? Array.Empty<(double, double)>();
}

/// <summary>
/// One thing drawn on a sheet: a box with words, a line, a link between two others. It is placed by its middle, in the
/// sheet's own units (about a pixel each at full HD), and says when it comes in, moves, changes and leaves. Colours are
/// names (see <see cref="FigureInks"/>) or "#RRGGBB".
/// </summary>
public sealed class Figure
{
    internal Figure(FigureSheet sheet, int id, FigureKind kind) => (Sheet, Id, Kind) = (sheet, id, kind);

    public FigureSheet Sheet { get; }
    public int Id { get; }
    public FigureKind Kind { get; }
    /// <summary>What it stands for ("commit C3"), for the checks and the tests; never drawn.</summary>
    public string Name { get; set; } = "";

    // -------------------------------------------------------------- what does not change

    /// <summary>
    /// A box's shape: box (round corners), pill, circle, diamond, hexagon, triangle, cylinder (a database), note (a folded
    /// corner), page, tab (round at the top), cloud, or none (only the words).
    /// </summary>
    public string Shape { get; set; } = "box";
    public double Corner { get; set; } = 10;
    public double TextSize { get; set; } = 26;
    /// <summary>regular, semibold, bold, code, hand or formula (slanted, as letters in maths are).</summary>
    public string Font { get; set; } = "regular";
    /// <summary>left, center or right; and top, middle or bottom.</summary>
    public string Align { get; set; } = "center";
    public string Rise { get; set; } = "middle";
    /// <summary>The room kept free round the words.</summary>
    public double Pad { get; set; } = 12;
    /// <summary>The most lines the words may take; they get smaller until they fit.</summary>
    public int Lines { get; set; } = 1;
    /// <summary>In the words, *these* are in the accent colour, `these` in the code font, ~these~ low and ^these^ high.</summary>
    public bool Marks { get; set; }
    /// <summary>The words are code of this language, in its colours ("" for none).</summary>
    public string? Language { get; set; }
    /// <summary>An icon (see <see cref="Icons.Names"/>) in front of the words, over them ("top") or alone.</summary>
    public string? Icon { get; set; }
    public string IconAt { get; set; } = "left";
    /// <summary>The icon's side, in the sheet's units; about as tall as the words without it.</summary>
    public double IconSize { get; set; }
    public bool Dashed { get; set; }
    /// <summary>Its line ends straight, not round: for parts of a ring that stand end to end.</summary>
    public bool Flat { get; set; }
    public bool Shadow { get; set; }
    /// <summary>What is drawn later is on top.</summary>
    public int Layer { get; set; }
    /// <summary>What is on it is cut off at its edges (a window whose contents scroll).</summary>
    public bool Clips { get; set; }
    /// <summary>A path's line and the size of the grid it is written on; a formula's notation; a picture's file.</summary>
    public string Data { get; set; } = "";
    public double GridW { get; set; } = 24;
    public double GridH { get; set; } = 24;
    /// <summary>A path's line only, or filled too with "fill".</summary>
    public bool Filled { get; set; }
    /// <summary>Its words at each moment, when they are worked out (a clock, a counter).</summary>
    public Func<double, string>? Words { get; set; }
    /// <summary>Where its middle is at each moment, when that is worked out (a label that follows a corner of a turning cube).</summary>
    public Func<double, (double X, double Y)>? Place { get; set; }
    /// <summary>How much of it is seen at each moment besides what is set (a mark on the far side of a ball is faint).</summary>
    public Func<double, double>? Faint { get; set; }
    /// <summary>What a window into a 3D scene shows.</summary>
    public SolidWorld? World { get; set; }

    // -------------------------------------------------------------- a link

    public Figure? From { get; internal set; }
    public Figure? To { get; internal set; }
    /// <summary>straight; elbow (right-angled); curve (leaves and arrives square to the sides); arc (bent by <see cref="Bend"/>).</summary>
    public string Route { get; set; } = "straight";
    /// <summary>An arc's height over its length (above 0: to the left of the way it goes).</summary>
    public double Bend { get; set; } = 0.2;
    /// <summary>arrow, open, triangle (hollow, as for "inherits"), diamond, hollow (a hollow diamond), dot, cross, bar or none.</summary>
    public string Head { get; set; } = "arrow";
    public string Tail { get; set; } = "none";
    /// <summary>The sides it leaves and arrives at (left, right, top, bottom); chosen by where the two are without them.</summary>
    public string? FromSide { get; set; }
    public string? ToSide { get; set; }
    /// <summary>How far along that side (−1 to 1, 0 its middle), so that two links beside each other stay apart.</summary>
    public double FromShift { get; set; }
    public double ToShift { get; set; }
    /// <summary>The space left between a link's end and what it points at.</summary>
    public double Gap { get; set; } = 4;

    // -------------------------------------------------------------- what changes

    internal NumberTrack XTrack { get; } = new(0);
    internal NumberTrack YTrack { get; } = new(0);
    internal NumberTrack WTrack { get; } = new(100);
    internal NumberTrack HTrack { get; } = new(50);
    private readonly NumberTrack _opacity = new(1), _scale = new(1), _turn = new(0), _drawn = new(1), _typed = new(1), _glow = new(0), _thick = new(2), _dx = new(0), _dy = new(0);
    private readonly WordTrack _fill = new("panel"), _edge = new("line"), _ink = new("ink"), _text = new("");
    private List<(double At, double Seconds, double Height)>? _arcs;
    private List<(double At, double Seconds, Figure Link, double From, double To, Ease Ease)>? _rides;
    /// <summary>What it stands on.</summary>
    public Figure? Parent { get; private set; }

    public double X { get => XTrack.First; set => XTrack.First = value; }
    public double Y { get => YTrack.First; set => YTrack.First = value; }
    public double W { get => WTrack.First; set => WTrack.First = value; }
    public double H { get => HTrack.First; set => HTrack.First = value; }
    /// <summary>Where it ends up: for placing the next thing beside it.</summary>
    public double LastX => XTrack.Last;
    public double LastY => YTrack.Last;
    public double LastW => WTrack.Last;
    public double LastH => HTrack.Last;
    public string Fill { get => _fill.First; set => _fill.First = value; }
    public string Edge { get => _edge.First; set => _edge.First = value; }
    public string Ink { get => _ink.First; set => _ink.First = value; }
    public string Text { get => _text.First; set => _text.First = value ?? ""; }
    public string LastText => _text.Last;
    public string LastFill => _fill.Last;
    public double Thick { get => _thick.First; set => _thick.First = value; }
    public double Opacity { get => _opacity.First; set => _opacity.First = value; }
    public double Turn { get => _turn.First; set => _turn.First = value; }

    /// <summary>It goes where the other goes, grows with it and is seen only while it is; it keeps its own place on it.</summary>
    public Figure On(Figure parent)
    {
        for (var p = parent; p is not null; p = p.Parent) if (p == this) throw new InvalidOperationException("A figure cannot stand on itself.");
        Parent = parent;
        return this;
    }

    /// <summary>
    /// Comes in at <paramref name="at"/>: fade; pop (grows with a small overshoot); rise, drop, left, right (from below,
    /// above, the left, the right); draw (its line draws itself); type (its words are typed); none (at once).
    /// </summary>
    public Figure Show(double at, string how = "fade", double seconds = 0.4)
    {
        if (at <= 0 && how == "none") return this;
        double full = _opacity.First > 0 ? _opacity.First : 1;
        _opacity.First = 0;
        switch (how)
        {
            case "none": _opacity.Set(at, full, 0, Ease.Line); break;
            case "draw":
                _opacity.Set(at, full, 0, Ease.Line);
                _drawn.First = 0;
                _drawn.Set(at, 1, seconds, Ease.Smooth);
                break;
            case "type":
                _opacity.Set(at, full, 0, Ease.Line);
                _typed.First = 0;
                _typed.Set(at, 1, seconds, Ease.Line);
                break;
            default:
                _opacity.Set(at, full, Math.Min(seconds, how == "pop" ? 0.18 : 0.35), Ease.Out);
                if (how == "pop") { _scale.Set(0, 0.72, 0, Ease.Line); _scale.Set(at, 1, seconds, Ease.Back); }
                var (x, y) = how switch { "rise" => (0.0, 26.0), "drop" => (0, -26), "left" => (-46, 0), "right" => (46, 0), _ => (0, 0) };
                if (x != 0) { _dx.Set(0, x, 0, Ease.Line); _dx.Set(at, 0, seconds, Ease.Out); }
                if (y != 0) { _dy.Set(0, y, 0, Ease.Line); _dy.Set(at, 0, seconds, Ease.Out); }
                break;
        }
        return this;
    }

    /// <summary>Leaves at <paramref name="at"/>.</summary>
    public Figure Hide(double at, double seconds = 0.3) { _opacity.Set(at, 0, seconds, Ease.Smooth); return this; }

    /// <summary>Is seen as strongly as this from <paramref name="at"/> on (0.35 steps back; 1 is as usual).</summary>
    public Figure Fade(double at, double opacity, double seconds = 0.4) { _opacity.Set(at, opacity, seconds, Ease.Smooth); return this; }

    /// <param name="arc">How high it goes over the straight way, in the sheet's units (below 0: under it).</param>
    public Figure Move(double at, double? x = null, double? y = null, double seconds = 0.6, double arc = 0, Ease? ease = null)
    {
        if (x is { } nx) XTrack.Set(at, nx, seconds, ease ?? Ease.Smooth);
        if (y is { } ny) YTrack.Set(at, ny, seconds, ease ?? Ease.Smooth);
        if (arc != 0 && seconds > 0) (_arcs ??= new()).Add((at, seconds, arc));
        return this;
    }

    public Figure Resize(double at, double? w = null, double? h = null, double seconds = 0.5)
    {
        if (w is { } nw) WTrack.Set(at, nw, seconds, Ease.Smooth);
        if (h is { } nh) HTrack.Set(at, nh, seconds, Ease.Smooth);
        return this;
    }

    public Figure Grow(double at, double scale, double seconds = 0.4, Ease? ease = null) { _scale.Set(at, scale, seconds, ease ?? Ease.Smooth); return this; }

    public Figure Paint(double at, string? fill = null, string? edge = null, string? ink = null, double? thick = null, double seconds = 0.3)
    {
        if (fill is not null) _fill.Set(at, fill, seconds);
        if (edge is not null) _edge.Set(at, edge, seconds);
        if (ink is not null) _ink.Set(at, ink, seconds);
        if (thick is { } t) _thick.Set(at, t, seconds, Ease.Smooth);
        return this;
    }

    /// <summary>Its words become these.</summary>
    public Figure Say(double at, string text, double seconds = 0.25) { _text.Set(at, text, seconds); return this; }

    /// <summary>Its words are typed letter by letter, from <paramref name="at"/>.</summary>
    public Figure Type(double at, double seconds) { _typed.First = 0; _typed.Set(at, 1, seconds, Ease.Line); return this; }

    public Figure Rotate(double at, double degrees, double seconds = 0.5) { _turn.Set(at, degrees, seconds, Ease.Smooth); return this; }

    /// <summary>How much of its line is drawn from then on.</summary>
    public Figure Draw(double at, double share, double seconds) { _drawn.Set(at, share, seconds, Ease.Smooth); return this; }

    /// <summary>A soft light round it for a while.</summary>
    public Figure Light(double at, double? until = null, double strength = 1)
    {
        _glow.Set(at, strength, 0.3, Ease.Smooth);
        if (until is { } end) _glow.Set(Math.Max(at + 0.3, end), 0, 0.4, Ease.Smooth);
        return this;
    }

    /// <summary>It grows a little and settles again, to be noticed.</summary>
    public Figure Pulse(double at, double by = 1.09)
    {
        _scale.Set(at, by, 0.16, Ease.Out);
        _scale.Set(at + 0.16, 1, 0.34, Ease.Smooth);
        return this;
    }

    /// <summary>It travels along a link: a message, a packet, a request. Before the first ride it waits at that link's start.</summary>
    public Figure Ride(Figure link, double at, double seconds, bool back = false, Ease? ease = null) => Ride(link, at, seconds, back ? 1 : 0, back ? 0 : 1, ease);

    /// <summary>It travels along a link from one share of its way to another; the same two shares keep it there (a label on a link).</summary>
    public Figure Ride(Figure link, double at, double seconds, double from, double to, Ease? ease = null)
    {
        if (link.Kind != FigureKind.Link) throw new InvalidOperationException("Only links can be travelled along.");
        (_rides ??= new()).Add((at, seconds, link, from, to, ease ?? Ease.Smooth));
        _rides.Sort((a, b) => a.At.CompareTo(b.At));
        return this;
    }

    // -------------------------------------------------------------- one moment

    /// <summary>How it looks at <paramref name="t"/>, on the sheet (what it stands on counted in).</summary>
    public FigureNow At(double t)
    {
        double x = XTrack.At(t), y = YTrack.At(t);
        if (Place is { } where) (x, y) = where(t);
        if (_rides is not null)
        {
            var ride = _rides[0];
            foreach (var r in _rides) if (r.At <= t) ride = r;
            double p = ride.Seconds <= 0 ? 1 : ride.Ease.At(Math.Clamp((t - ride.At) / ride.Seconds, 0, 1));
            var on = Links.Along(ride.Link.Points(t), ride.From + (ride.To - ride.From) * p);
            (x, y) = (on.X + X, on.Y + Y);
        }
        if (_arcs is not null)
            foreach (var (at, seconds, height) in _arcs)
                if (t > at && t < at + seconds) y -= height * Math.Sin(Math.PI * Ease.Smooth.At((t - at) / seconds));
        x += _dx.At(t);
        y += _dy.At(t);
        double scale = _scale.At(t), opacity = _opacity.At(t), turn = _turn.At(t);
        if (Faint is { } much && opacity > 0) opacity *= much(t);
        var text = _text.At(t);
        if (Words is { } worked) { var said = worked(t); text = (said, said, 1); }
        if (Parent is { } on2)
        {
            // It keeps its place on the other: moved with it, and nearer to its middle as that gets smaller.
            var p = on2.At(t);
            double fromX = x - on2.X, fromY = y - on2.Y;
            if (p.Turn != 0)
            {
                double a = p.Turn * Math.PI / 180, cos = Math.Cos(a), sin = Math.Sin(a);
                (fromX, fromY) = (fromX * cos - fromY * sin, fromX * sin + fromY * cos);
            }
            x = p.X + fromX * p.Scale;
            y = p.Y + fromY * p.Scale;
            scale *= p.Scale;
            opacity *= p.Opacity;
            turn += p.Turn;
        }
        return new FigureNow
        {
            X = x, Y = y, W = WTrack.At(t), H = HTrack.At(t), Opacity = Math.Clamp(opacity, 0, 1), Scale = scale, Turn = turn,
            Drawn = Math.Clamp(_drawn.At(t), 0, 1), Typed = Math.Clamp(_typed.At(t), 0, 1), Glow = Math.Clamp(_glow.At(t), 0, 1), Thick = _thick.At(t),
            Fill = _fill.At(t), Edge = _edge.At(t), Ink = _ink.At(t), Text = text,
        };
    }

    /// <summary>A link's way at <paramref name="t"/>, from its start to its end.</summary>
    public IReadOnlyList<(double X, double Y)> Points(double t) => From is null || To is null ? Array.Empty<(double, double)>() : Links.Way(this, t);

    /// <summary>When its line is drawn (Line) and when its words are typed, for a hand that draws and writes them.</summary>
    internal IEnumerable<(double At, double Seconds, bool Line)> Drawings =>
        _drawn.Rises.Where(r => r.Seconds > 0).Select(r => (r.At, r.Seconds, true)).Concat(_typed.Rises.Where(r => r.Seconds > 0).Select(r => (r.At, r.Seconds, false)));

    /// <summary>When it comes in by itself (fades, pops, rises): when, and how long until it stands.</summary>
    internal (double At, double Seconds)? Entrance
    {
        get
        {
            if (_opacity.Rises.FirstOrDefault(r => r.From < 0.02) is not { To: > 0, Seconds: > 0 } come) return null;
            return (come.At, new[] { _opacity, _scale, _dx, _dy }.SelectMany(n => n.Spans).Where(s => Math.Abs(s.From - come.At) < 1e-6).Max(s => s.To) - come.At);
        }
    }

    /// <summary>It has an outline that a hand would draw (words alone have none).</summary>
    internal bool Outlined => Kind != FigureKind.Formula && (Kind != FigureKind.Box || Shape != "none") && Edge != "none" && Thick > 0;

    /// <summary>Every stretch of time in which something about it changes.</summary>
    internal IEnumerable<(double From, double To)> Spans =>
        new[] { XTrack, YTrack, WTrack, HTrack, _opacity, _scale, _turn, _drawn, _typed, _glow, _thick, _dx, _dy }.SelectMany(n => n.Spans)
            .Concat(new[] { _fill, _edge, _ink, _text }.SelectMany(w => w.Spans))
            .Concat(_rides?.Select(r => (r.At, r.At + r.Seconds)) ?? Array.Empty<(double, double)>());
}

/// <summary>The ways links take from one figure to another.</summary>
internal static class Links
{
    private enum Side { Left, Right, Top, Bottom }

    /// <summary>The corners (or the close-set points of a curve) of a link's way.</summary>
    public static IReadOnlyList<(double X, double Y)> Way(Figure link, double t)
    {
        var a = link.From!.At(t);
        var b = link.To!.At(t);
        double aw = a.W * a.Scale / 2, ah = a.H * a.Scale / 2, bw = b.W * b.Scale / 2, bh = b.H * b.Scale / 2;
        if (link.From == link.To) return Loop(a, aw, ah, link.FromSide);
        if (link.Route is "elbow" or "curve")
        {
            // Out of the side that faces the other, into the side that faces back.
            double dx = b.X - a.X, dy = b.Y - a.Y;
            bool across = Math.Abs(dx) - aw - bw > Math.Abs(dy) - ah - bh;
            var from = SideOf(link.FromSide) ?? (across ? dx >= 0 ? Side.Right : Side.Left : dy >= 0 ? Side.Bottom : Side.Top);
            var to = SideOf(link.ToSide) ?? (across ? dx >= 0 ? Side.Left : Side.Right : dy >= 0 ? Side.Top : Side.Bottom);
            var (sx, sy, sdx, sdy) = Port(a, aw, ah, from, link.FromShift, link.Gap);
            var (ex, ey, edx, edy) = Port(b, bw, bh, to, link.ToShift, link.Gap);
            return link.Route == "elbow" ? Elbow(sx, sy, sdx, sdy, ex, ey, edx, edy) : Curve(sx, sy, sdx, sdy, ex, ey, edx, edy);
        }
        if (link.Route == "arc")
        {
            double dx = b.X - a.X, dy = b.Y - a.Y, long_ = Math.Sqrt(dx * dx + dy * dy);
            if (long_ < 1e-6) return new[] { (a.X, a.Y), (b.X, b.Y) };
            double cx = (a.X + b.X) / 2 + dy / long_ * link.Bend * long_, cy = (a.Y + b.Y) / 2 - dx / long_ * link.Bend * long_;
            var (sx, sy) = Rim(a, aw, ah, link.From.Shape, cx, cy, link.Gap);
            var (ex, ey) = Rim(b, bw, bh, link.To.Shape, cx, cy, link.Gap);
            var points = new List<(double, double)>();
            for (int k = 0; k <= 24; k++)
            {
                double p = k / 24.0, q = 1 - p;
                points.Add((q * q * sx + 2 * q * p * cx + p * p * ex, q * q * sy + 2 * q * p * cy + p * p * ey));
            }
            return points;
        }
        double ax = a.X, ay = a.Y, bx = b.X, by = b.Y;
        // A side that was asked for, or a shift along it: from that place, straight to the other.
        if (SideOf(link.FromSide) is { } sideA) { var p = Port(a, aw, ah, sideA, link.FromShift, link.Gap); (ax, ay) = (p.X, p.Y); }
        if (SideOf(link.ToSide) is { } sideB) { var p = Port(b, bw, bh, sideB, link.ToShift, link.Gap); (bx, by) = (p.X, p.Y); }
        var start = link.FromSide is null ? Rim(a, aw, ah, link.From.Shape, bx, by, link.Gap) : (ax, ay);
        var end = link.ToSide is null ? Rim(b, bw, bh, link.To.Shape, ax, ay, link.Gap) : (bx, by);
        return new[] { start, end };
    }

    private static Side? SideOf(string? name) => name?.ToLowerInvariant() switch
    {
        "left" => Side.Left, "right" => Side.Right, "top" => Side.Top, "bottom" => Side.Bottom, _ => null,
    };

    /// <summary>A place on a side of a box and the way out of it.</summary>
    private static (double X, double Y, double Dx, double Dy) Port(FigureNow f, double w, double h, Side side, double shift, double gap) => side switch
    {
        Side.Left => (f.X - w - gap, f.Y + h * shift, -1, 0),
        Side.Right => (f.X + w + gap, f.Y + h * shift, 1, 0),
        Side.Top => (f.X + w * shift, f.Y - h - gap, 0, -1),
        _ => (f.X + w * shift, f.Y + h + gap, 0, 1),
    };

    /// <summary>Where the straight way from a figure's middle to a point crosses its edge, a little outside it.</summary>
    private static (double X, double Y) Rim(FigureNow f, double w, double h, string shape, double tx, double ty, double gap)
    {
        double dx = tx - f.X, dy = ty - f.Y, far = Math.Sqrt(dx * dx + dy * dy);
        if (far < 1e-6) return (f.X, f.Y);
        double ux = dx / far, uy = dy / far, reach;
        if (shape == "circle") reach = 1 / Math.Sqrt(ux * ux / Math.Max(1e-9, w * w) + uy * uy / Math.Max(1e-9, h * h));
        else if (shape == "diamond") reach = 1 / (Math.Abs(ux) / Math.Max(1e-9, w) + Math.Abs(uy) / Math.Max(1e-9, h));
        else reach = Math.Min(Math.Abs(ux) < 1e-9 ? double.PositiveInfinity : w / Math.Abs(ux), Math.Abs(uy) < 1e-9 ? double.PositiveInfinity : h / Math.Abs(uy));
        reach = Math.Min(reach + gap, far);
        return (f.X + ux * reach, f.Y + uy * reach);
    }

    private static IReadOnlyList<(double X, double Y)> Elbow(double sx, double sy, double sdx, double sdy, double ex, double ey, double edx, double edy)
    {
        bool outAcross = sdx != 0, inAcross = edx != 0;
        if (outAcross && inAcross)
        {
            if (Math.Abs(sy - ey) < 1.5) return new[] { (sx, sy), (ex, ey) };
            // Facing each other: turn half-way. Otherwise out past both, across and back.
            double mid = sdx != edx && (ex - sx) * sdx > 24 ? (sx + ex) / 2 : sdx > 0 ? Math.Max(sx, ex) + 34 : Math.Min(sx, ex) - 34;
            return new[] { (sx, sy), (mid, sy), (mid, ey), (ex, ey) };
        }
        if (!outAcross && !inAcross)
        {
            if (Math.Abs(sx - ex) < 1.5) return new[] { (sx, sy), (ex, ey) };
            double mid = sdy != edy && (ey - sy) * sdy > 24 ? (sy + ey) / 2 : sdy > 0 ? Math.Max(sy, ey) + 34 : Math.Min(sy, ey) - 34;
            return new[] { (sx, sy), (sx, mid), (ex, mid), (ex, ey) };
        }
        return outAcross ? new[] { (sx, sy), (ex, sy), (ex, ey) } : new[] { (sx, sy), (sx, ey), (ex, ey) };
    }

    private static IReadOnlyList<(double X, double Y)> Curve(double sx, double sy, double sdx, double sdy, double ex, double ey, double edx, double edy)
    {
        double reach = Math.Clamp(Math.Max(Math.Abs(ex - sx), Math.Abs(ey - sy)) * 0.5, 20, 260);
        return Bezier(sx, sy, sx + sdx * reach, sy + sdy * reach, ex + edx * reach, ey + edy * reach, ex, ey);
    }

    private static List<(double X, double Y)> Bezier(double x0, double y0, double x1, double y1, double x2, double y2, double x3, double y3)
    {
        var points = new List<(double, double)>();
        for (int k = 0; k <= 28; k++)
        {
            double p = k / 28.0, q = 1 - p, a = q * q * q, b = 3 * q * q * p, c = 3 * q * p * p, d = p * p * p;
            points.Add((a * x0 + b * x1 + c * x2 + d * x3, a * y0 + b * y1 + c * y2 + d * y3));
        }
        return points;
    }

    /// <summary>From a figure back to itself: a loop over it (or on the side asked for).</summary>
    private static IReadOnlyList<(double X, double Y)> Loop(FigureNow f, double w, double h, string? side)
    {
        double size = Math.Max(46, Math.Min(w, h) * 1.1);
        return SideOf(side) switch
        {
            Side.Bottom => Bezier(f.X - w * 0.35, f.Y + h * 0.94, f.X - size, f.Y + h + size * 1.5, f.X + size, f.Y + h + size * 1.5, f.X + w * 0.35, f.Y + h * 0.94),
            Side.Left => Bezier(f.X - w * 0.94, f.Y - h * 0.35, f.X - w - size * 1.5, f.Y - size, f.X - w - size * 1.5, f.Y + size, f.X - w * 0.94, f.Y + h * 0.35),
            Side.Right => Bezier(f.X + w * 0.94, f.Y - h * 0.35, f.X + w + size * 1.5, f.Y - size, f.X + w + size * 1.5, f.Y + size, f.X + w * 0.94, f.Y + h * 0.35),
            _ => Bezier(f.X - w * 0.35, f.Y - h * 0.94, f.X - size, f.Y - h - size * 1.5, f.X + size, f.Y - h - size * 1.5, f.X + w * 0.35, f.Y - h * 0.94),
        };
    }

    /// <summary>The point a share of the way along.</summary>
    public static (double X, double Y) Along(IReadOnlyList<(double X, double Y)> way, double share)
    {
        if (way.Count == 0) return (0, 0);
        double whole = 0;
        for (int k = 1; k < way.Count; k++) whole += Far(way[k - 1], way[k]);
        double left = whole * Math.Clamp(share, 0, 1);
        for (int k = 1; k < way.Count; k++)
        {
            double one = Far(way[k - 1], way[k]);
            if (left <= one && one > 0) { double p = left / one; return (way[k - 1].X + (way[k].X - way[k - 1].X) * p, way[k - 1].Y + (way[k].Y - way[k - 1].Y) * p); }
            left -= one;
        }
        return way[^1];
    }

    private static double Far((double X, double Y) a, (double X, double Y) b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
}

/// <summary>
/// A drawing board for a lesson: figures in its own units (a sheet 1600 wide is about a unit to a pixel at full HD), fitted
/// into the scene's room when it is drawn. A kind of scene lays its figures out here; how they are painted is the same for all.
/// </summary>
public sealed class FigureSheet
{
    private readonly List<Figure> _figures = new();

    public FigureSheet(double width = 1600, double height = 820) => (Width, Height) = (width, height);

    public double Width { get; set; }
    public double Height { get; set; }
    public IReadOnlyList<Figure> Figures => _figures;

    private Figure New(FigureKind kind) { var f = new Figure(this, _figures.Count, kind); _figures.Add(f); return f; }

    /// <summary>A box by its middle and size, with words in it.</summary>
    public Figure Box(double x, double y, double w, double h, string text = "", string fill = "panel", string edge = "line", string ink = "ink", double size = 26)
    {
        var f = New(FigureKind.Box);
        (f.X, f.Y, f.W, f.H, f.Text, f.Fill, f.Edge, f.Ink, f.TextSize) = (x, y, w, h, text, fill, edge, ink, size);
        return f;
    }

    /// <summary>A box by its left, top, width and height.</summary>
    public Figure Area(double left, double top, double w, double h, string text = "", string fill = "panel", string edge = "line", string ink = "ink", double size = 26) =>
        Box(left + w / 2, top + h / 2, w, h, text, fill, edge, ink, size);

    /// <summary>Only words, in a place that wide. With "left" and "right", <paramref name="x"/> is that side of them.</summary>
    public Figure Label(double x, double y, double w, string text, double size = 26, string ink = "ink", string align = "center", string font = "regular", int lines = 1)
    {
        double h = size * 1.4 * lines, middle = align == "left" ? x + w / 2 : align == "right" ? x - w / 2 : x;
        var f = Box(middle, y, w, h, text, "none", "none", ink, size);
        (f.Shape, f.Align, f.Font, f.Lines, f.Pad) = ("none", align, font, lines, 0);
        return f;
    }

    /// <summary>A line of code from its left end, in the language's colours.</summary>
    public Figure Code(double left, double y, double w, string text, string? language, double size = 24)
    {
        var f = Label(left, y, w, text, size, "ink", "left", "code");
        f.H = size * 1.5; // letters of a code font stand taller in their line
        f.Language = language ?? "";
        return f;
    }

    public Figure Icon(double x, double y, double side, string name, string ink = "ink")
    {
        var f = Box(x, y, side, side, "", "none", "none", ink);
        (f.Shape, f.Icon, f.IconAt, f.IconSize) = ("none", name, "only", side);
        return f;
    }

    /// <summary>A path written on a grid of its own, stretched over the place given.</summary>
    public Figure Path(double x, double y, double w, double h, string data, double gridW, double gridH, string edge = "ink", string fill = "none", double thick = 3)
    {
        var f = New(FigureKind.Path);
        (f.X, f.Y, f.W, f.H, f.Data, f.GridW, f.GridH, f.Edge, f.Fill, f.Thick, f.Filled) = (x, y, w, h, data, gridW, gridH, edge, fill, thick, fill != "none");
        return f;
    }

    /// <summary>A path in the sheet's own units, as it stands.</summary>
    public Figure Lines(string data, string edge = "ink", string fill = "none", double thick = 3) => Path(Width / 2, Height / 2, Width, Height, data, Width, Height, edge, fill, thick);

    /// <summary>A straight line between two points.</summary>
    public Figure Line(double x1, double y1, double x2, double y2, string edge = "line", double thick = 2)
    {
        // Its place is its own box, so that it can be moved and grow; a line straight across or down keeps a little of the other side.
        double left = Math.Min(x1, x2), top = Math.Min(y1, y2), w = Math.Max(1, Math.Abs(x2 - x1)), h = Math.Max(1, Math.Abs(y2 - y1));
        return Path(left + w / 2, top + h / 2, w, h, FormattableString.Invariant($"M{x1 - left:0.###},{y1 - top:0.###} L{x2 - left:0.###},{y2 - top:0.###}"), w, h, edge, "none", thick);
    }

    public Figure Link(Figure from, Figure to, string route = "straight", string edge = "soft", double thick = 3, string head = "arrow")
    {
        var f = New(FigureKind.Link);
        (f.From, f.To, f.Route, f.Edge, f.Thick, f.Head, f.Fill) = (from, to, route, edge, thick, head, "none");
        return f;
    }

    /// <summary>Words that stay on a link, on a small plate so the line does not run through them.</summary>
    public Figure On(Figure link, string text, double size = 21, double share = 0.5, double w = 220, string ink = "ink", double up = 0)
    {
        var f = Box(0, -up, w, size * 1.8, text, "back", "none", ink, size);
        (f.Shape, f.Corner, f.Pad, f.Layer) = ("snug", 6, 7, link.Layer + 1);
        return f.Ride(link, 0, 0, share, share);
    }

    public Figure Formula(double x, double y, double w, double h, string tex, double size = 34, string ink = "ink")
    {
        var f = New(FigureKind.Formula);
        (f.X, f.Y, f.W, f.H, f.Data, f.TextSize, f.Ink, f.Fill, f.Edge) = (x, y, w, h, tex, size, ink, "none", "none");
        return f;
    }

    public Figure Picture(double x, double y, double w, double h, string file)
    {
        var f = New(FigureKind.Picture);
        (f.X, f.Y, f.W, f.H, f.Data, f.Fill, f.Edge) = (x, y, w, h, file, "none", "none");
        return f;
    }

    /// <summary>A window into a 3D scene, under everything else on the sheet.</summary>
    public Figure Space(double x, double y, double w, double h, SolidWorld world)
    {
        var f = New(FigureKind.Space);
        (f.X, f.Y, f.W, f.H, f.World, f.Fill, f.Edge, f.Layer) = (x, y, w, h, world, "none", "none", -1);
        return f;
    }

    /// <summary>When the last change of any figure is done.</summary>
    public double Last => _figures.SelectMany(f => f.Spans).Select(s => s.To).DefaultIfEmpty(0).Max();

    /// <summary>The changes of all figures as stretches of time, joined where they touch.</summary>
    public IReadOnlyList<(double From, double To)> Busy
    {
        get
        {
            var made = new List<(double From, double To)>();
            foreach (var (from, to) in _figures.SelectMany(f => f.Spans).Where(s => s.To > 0).OrderBy(s => s.From))
                if (made.Count > 0 && from <= made[^1].To + 0.05) made[^1] = (made[^1].From, Math.Max(made[^1].To, to));
                else made.Add((from, to));
            return made;
        }
    }
}

/// <summary>A scene drawn as figures on a sheet.</summary>
public sealed class FigurePlan : ScenePlan
{
    public FigurePlan(FigureSheet sheet) => Sheet = sheet;

    public FigureSheet Sheet { get; }
    /// <summary>The moment that shows it best (its end without one).</summary>
    public double? Best { get; init; }
    public override double Poster => Best ?? Math.Max(End, Sheet.Last) + 0.01;

    /// <summary>The figure of that name.</summary>
    public Figure? Find(string name) => Sheet.Figures.FirstOrDefault(f => f.Name == name);
}

/// <summary>
/// The colours figures name, on a light or a dark background. Each stands with a sign or words of its own wherever it says
/// something ("good" with a tick), so nothing is told by colour alone.
/// </summary>
public sealed record FigureInks(string Back, string Accent, bool Light)
{
    public static readonly IReadOnlyList<string> Names = new[]
    {
        "ink", "soft", "line", "panel", "head", "window", "back", "accent", "good", "bad", "warn", "info", "teal", "violet", "pink", "orange",
        "c1", "c2", "c3", "c4", "c5", "c6", "c7", "c8",
    };

    /// <summary>The colours that take "-soft" (a panel tinted with it) and "on-" (words that read on it).</summary>
    public string Hex(string name)
    {
        if (name.StartsWith('#')) return name;
        if (name.EndsWith("-soft", StringComparison.Ordinal)) return Mix(Back, Hex(name[..^5]), Light ? 0.16 : 0.26);
        if (name.StartsWith("on-", StringComparison.Ordinal)) return Reads(Hex(name[3..]));
        return name switch
        {
            "ink" => Light ? "#0F172A" : "#F1F5F9",
            "soft" => Light ? "#475569" : "#A3B1C4",
            "line" => Light ? "#94A3B8" : "#5B6B82",
            "panel" => Light ? Mix(Back, "#FFFFFF", 0.75) : Mix(Back, "#FFFFFF", 0.07),
            "head" => Light ? Mix(Back, "#0F172A", 0.09) : Mix(Back, "#FFFFFF", 0.15),
            "window" => "#0F172A",
            "back" => Back,
            "accent" => Light && Contrast(Accent, Back) < 3 ? Mix(Accent, "#000000", 0.4) : Accent,
            "good" => Light ? "#15803D" : "#4ADE80",
            "bad" => Light ? "#B91C1C" : "#FA8080",
            "warn" => Light ? "#B45309" : "#FBBF24",
            "info" => Light ? "#1D4ED8" : "#60A5FA",
            "teal" => Light ? "#0F766E" : "#2DD4BF",
            "violet" => Light ? "#6D28D9" : "#A78BFA",
            "pink" => Light ? "#BE185D" : "#F472B6",
            "orange" => Light ? "#C2410C" : "#FB923C",
            ['c', >= '1' and <= '8'] => (Light ? Charts.LightPalette : Charts.Palette)[name[1] - '1'],
            _ => Light ? "#0F172A" : "#F1F5F9",
        };
    }

    public static bool Has(string name) =>
        name == "none" || name.StartsWith('#') && Colour.Parse(name) is not null || Names.Contains(name)
        || name.EndsWith("-soft", StringComparison.Ordinal) && Names.Contains(name[..^5]) || name.StartsWith("on-", StringComparison.Ordinal) && Names.Contains(name[3..]);

    /// <summary>White or near-black: the one that reads better on it.</summary>
    public static string Reads(string on) => Contrast(on, "#FFFFFF") >= Contrast(on, "#0B1220") ? "#FFFFFF" : "#0B1220";

    public static (int R, int G, int B) Parts(string hex) => Colour.Parse(hex) is var (_, r, g, b) ? (r, g, b) : (0, 0, 0);

    public static string Mix(string a, string b, double share)
    {
        var (r1, g1, b1) = Parts(a);
        var (r2, g2, b2) = Parts(b);
        int M(int x, int y) => (int)Math.Round(x + (y - x) * Math.Clamp(share, 0, 1));
        return $"#{M(r1, r2):X2}{M(g1, g2):X2}{M(b1, b2):X2}";
    }

    /// <summary>How well two colours stand apart (1 to 21), as the web's rules for readable text count it.</summary>
    public static double Contrast(string a, string b)
    {
        static double Light(string hex)
        {
            var (r, g, b) = Parts(hex);
            return 0.2126 * Looks.ToLinear(r / 255.0) + 0.7152 * Looks.ToLinear(g / 255.0) + 0.0722 * Looks.ToLinear(b / 255.0);
        }
        double x = Light(a), y = Light(b);
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }
}
