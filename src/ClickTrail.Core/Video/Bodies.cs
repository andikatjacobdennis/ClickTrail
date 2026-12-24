namespace ClickTrail.Core.Video;

/// <summary>Things that fall, bounce, roll and stack by their weight, worked out once: the same on every render.</summary>
public sealed class BodySettings
{
    /// <summary>"letters" (of "text"), "blocks", "balls" or "mixed".</summary>
    public string Kind { get; set; } = "blocks";
    public string? Text { get; set; }
    /// <summary>How many blocks or balls (12 without one).</summary>
    public int? Count { get; set; }
    /// <summary>How well they bounce (0 to 1).</summary>
    public double Bounce { get; set; } = 0.3;
    /// <summary>How rough they are (0 slides, 1 grips).</summary>
    public double Grip { get; set; } = 0.5;
    /// <summary>What pulls them down, in frame heights a second, each second (2.2 looks natural).</summary>
    public double Pull { get; set; } = 2.2;
    /// <summary>Where the ground is, as a share of the frame's height.</summary>
    public double Floor { get; set; } = 0.86;
    /// <summary>They stay between the element's sides.</summary>
    public bool Walls { get; set; } = true;
    /// <summary>The time from one falling to the next.</summary>
    public double Delay { get; set; } = 0.09;
    /// <summary>How long they are watched before the scene may end (3 without one).</summary>
    public double? Seconds { get; set; }
    public List<string>? Colors { get; set; }
    public int Seed { get; set; } = 1;

    public static readonly IReadOnlyList<string> Kinds = new[] { "letters", "blocks", "balls", "mixed" };

    internal IEnumerable<string> Problems()
    {
        if (!Kinds.Contains(Kind, StringComparer.OrdinalIgnoreCase)) yield return $"bodies are {string.Join(", ", Kinds)}, not \"{Kind}\".";
        if (Kind.Equals("letters", StringComparison.OrdinalIgnoreCase) && string.IsNullOrWhiteSpace(Text)) yield return "falling letters need \"text\".";
        if (Text is { Length: > 40 }) yield return "falling letters: \"text\" must be up to 40 letters.";
        if (Count is < 1 or > 60) yield return "bodies: \"count\" must be 1 to 60.";
        if (Bounce is < 0 or > 1 || Grip is < 0 or > 1) yield return "bodies: \"bounce\" and \"grip\" must be 0 to 1.";
        if (Pull is < 0.05 or > 20) yield return "bodies: \"pull\" must be 0.05 to 20.";
        if (Delay is < 0 or > 5 || Seconds is <= 0 or > 60) yield return "bodies: \"delay\" must be 0 to 5 seconds, \"seconds\" up to 60.";
        foreach (var c in Colors ?? new()) if (Colour.Parse(c) is null) yield return $"bodies: \"{c}\" is not a colour like \"#F5C23D\".";
    }
}

/// <summary>One body's shape: its size in frame heights, and whether it is a ball.</summary>
public readonly record struct BodyShape(double Width, double Height, bool Ball);

/// <summary>Where a body is at a moment: its middle in frame heights from the frame's left top, and its turn in radians.</summary>
public readonly record struct BodyPlace(double X, double Y, double Turn);

/// <summary>
/// A small world of boxes and balls under gravity: contacts found by the axis of least overlap, pushed apart by impulses
/// with friction, in 240 steps a second. Plain arithmetic in a fixed order, so every run comes out the same.
/// </summary>
public sealed class BodyWorld
{
    private const int StepsASecond = 240, KeptASecond = 60, Rounds = 10;
    private const double Slop = 0.0006;

    private sealed class Body
    {
        public double X, Y, A, Vx, Vy, W, HalfW, HalfH, InvMass, InvTurn, From;
        public bool Ball, Fixed, Touching;
        public readonly (double X, double Y)[] Corners = new (double, double)[4];
        public readonly (double X, double Y)[] Normals = new (double, double)[4];

        public void Place()
        {
            if (Ball) return;
            double c = Math.Cos(A), s = Math.Sin(A);
            Corner(0, -HalfW, -HalfH); Corner(1, HalfW, -HalfH); Corner(2, HalfW, HalfH); Corner(3, -HalfW, HalfH);
            Normals[0] = (s, -c); Normals[1] = (c, s); Normals[2] = (-s, c); Normals[3] = (-c, -s);
            void Corner(int i, double x, double y) => Corners[i] = (X + x * c - y * s, Y + x * s + y * c);
        }
    }

    private struct Contact
    {
        public Body A, B;
        public double X, Y, Nx, Ny, Depth, Push, Side, MassN, MassT, Bounce;
    }

    private readonly List<Body> _bodies = new();
    private readonly List<BodyPlace[]> _kept = new();
    private readonly double _pull, _bounce, _grip;
    private readonly List<Contact> _contacts = new();
    private long _step;
    private int _still;
    private bool _settled;

    /// <param name="left">The walls, in frame heights (ignored without walls).</param>
    public BodyWorld(IReadOnlyList<BodyShape> shapes, IReadOnlyList<(double X, double Y, double Turn, double From)> starts, BodySettings s, double left, double right)
    {
        (_pull, _bounce, _grip) = (s.Pull, Math.Clamp(s.Bounce, 0, 1) * 0.9, 0.15 + 0.85 * Math.Clamp(s.Grip, 0, 1));
        for (int i = 0; i < shapes.Count; i++)
        {
            var (w, h, ball) = shapes[i];
            double mass = ball ? Math.PI * w * w / 4 : w * h, inertia = ball ? mass * w * w / 8 : mass * (w * w + h * h) / 12;
            _bodies.Add(new Body { X = starts[i].X, Y = starts[i].Y, A = starts[i].Turn, From = starts[i].From, HalfW = w / 2, HalfH = h / 2, Ball = ball, InvMass = 1 / Math.Max(1e-9, mass), InvTurn = 1 / Math.Max(1e-12, inertia) });
        }
        Wall((left + right) / 2, s.Floor + 1, right - left + 40, 2);
        if (s.Walls) { Wall(left - 1, s.Floor - 4, 2, 12); Wall(right + 1, s.Floor - 4, 2, 12); }
        foreach (var b in _bodies) b.Place();
        Keep();
        void Wall(double x, double y, double w, double h) => _bodies.Add(new Body { X = x, Y = y, HalfW = w / 2, HalfH = h / 2, Fixed = true });
    }

    /// <summary>When everything has come to rest (null while it moves).</summary>
    public double? Settled => _settled ? (_kept.Count - 1) / (double)KeptASecond : null;

    /// <summary>Every body's place at <paramref name="t"/>.</summary>
    public BodyPlace[] At(double t)
    {
        double at = Math.Max(0, t) * KeptASecond;
        int i = (int)Math.Min(int.MaxValue - 2, Math.Floor(at));
        while (_kept.Count <= i + 1 && !_settled && _kept.Count < 60 * KeptASecond) Run();
        if (i + 1 >= _kept.Count) return _kept[^1];
        double k = at - i;
        var (a, b) = (_kept[i], _kept[i + 1]);
        return a.Select((p, n) => new BodyPlace(p.X + (b[n].X - p.X) * k, p.Y + (b[n].Y - p.Y) * k, p.Turn + (b[n].Turn - p.Turn) * k)).ToArray();
    }

    private void Keep() => _kept.Add(_bodies.Where(b => !b.Fixed).Select(b => new BodyPlace(b.X, b.Y, b.A)).ToArray());

    private void Run()
    {
        for (int k = 0; k < StepsASecond / KeptASecond; k++) Step(1.0 / StepsASecond);
        bool still = _bodies.All(b => b.Fixed || _step / (double)StepsASecond > b.From + 0.2 && b.Vx * b.Vx + b.Vy * b.Vy < 4e-5 && Math.Abs(b.W) < 0.03);
        _still = still ? _still + 1 : 0;
        if (_still > KeptASecond / 3) _settled = true;
        else Keep();
    }

    private void Step(double dt)
    {
        double now = _step++ / (double)StepsASecond;
        foreach (var b in _bodies)
        {
            if (b.Fixed || now < b.From) continue;
            b.Vy += _pull * dt;
            // A little air, and rolling that dies away.
            b.Vx *= 1 - 0.05 * dt; b.Vy *= 1 - 0.05 * dt; b.W *= 1 - 0.6 * dt;
        }
        _contacts.Clear();
        foreach (var b in _bodies) b.Touching = false;
        for (int i = 0; i < _bodies.Count; i++)
            for (int j = i + 1; j < _bodies.Count; j++)
            {
                var (a, b) = (_bodies[i], _bodies[j]);
                if (a.Fixed && b.Fixed || !a.Fixed && now < a.From || !b.Fixed && now < b.From) continue;
                Touch(a, b);
            }
        var all = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_contacts);
        foreach (ref var c in all)
        {
            var (a, b) = (c.A, c.B);
            double rax = c.X - a.X, ray = c.Y - a.Y, rbx = c.X - b.X, rby = c.Y - b.Y;
            double ran = rax * c.Ny - ray * c.Nx, rbn = rbx * c.Ny - rby * c.Nx, rat = rax * c.Nx + ray * c.Ny, rbt = rbx * c.Nx + rby * c.Ny;
            c.MassN = 1 / (a.InvMass + b.InvMass + ran * ran * a.InvTurn + rbn * rbn * b.InvTurn);
            c.MassT = 1 / (a.InvMass + b.InvMass + rat * rat * a.InvTurn + rbt * rbt * b.InvTurn);
            double coming = Speed(c, c.Nx, c.Ny);
            c.Bounce = coming < -0.12 ? -coming * _bounce : 0;
        }
        for (int round = 0; round < Rounds; round++)
            foreach (ref var c in all)
            {
                double push = c.MassN * (-Speed(c, c.Nx, c.Ny) + Math.Max(c.Bounce, 0.18 / dt * Math.Max(0, c.Depth - Slop) * 0.6));
                double before = c.Push;
                c.Push = Math.Max(0, before + push);
                Apply(c, c.Nx * (c.Push - before), c.Ny * (c.Push - before));
                double tx = -c.Ny, ty = c.Nx, side = -c.MassT * Speed(c, tx, ty), most = _grip * c.Push, was = c.Side;
                c.Side = Math.Clamp(was + side, -most, most);
                Apply(c, tx * (c.Side - was), ty * (c.Side - was));
            }
        foreach (var b in _bodies)
        {
            if (b.Fixed || now < b.From) continue;
            // A ball that rolls is slowed by what it rolls on, and stops: it does not creep on for ever.
            if (b.Ball && b.Touching)
            {
                double slow = 1 - (b.Vx * b.Vx + b.Vy * b.Vy < 0.0036 ? 5 : 0.9) * dt;
                b.Vx *= slow; b.W *= slow;
            }
            b.X += b.Vx * dt; b.Y += b.Vy * dt; b.A += b.W * dt;
            b.Place();
        }
    }

    private static double Speed(in Contact c, double nx, double ny)
    {
        double rax = c.X - c.A.X, ray = c.Y - c.A.Y, rbx = c.X - c.B.X, rby = c.Y - c.B.Y;
        return (c.B.Vx - c.B.W * rby - c.A.Vx + c.A.W * ray) * nx + (c.B.Vy + c.B.W * rbx - c.A.Vy - c.A.W * rax) * ny;
    }

    private static void Apply(in Contact c, double px, double py)
    {
        var (a, b) = (c.A, c.B);
        a.Vx -= px * a.InvMass; a.Vy -= py * a.InvMass; a.W -= ((c.X - a.X) * py - (c.Y - a.Y) * px) * a.InvTurn;
        b.Vx += px * b.InvMass; b.Vy += py * b.InvMass; b.W += ((c.X - b.X) * py - (c.Y - b.Y) * px) * b.InvTurn;
    }

    private void Touch(Body a, Body b)
    {
        double reach = Math.Sqrt(a.HalfW * a.HalfW + a.HalfH * a.HalfH) + Math.Sqrt(b.HalfW * b.HalfW + b.HalfH * b.HalfH);
        double dx = b.X - a.X, dy = b.Y - a.Y;
        if (dx * dx + dy * dy > reach * reach) return;
        if (a.Ball && b.Ball)
        {
            double d = Math.Sqrt(dx * dx + dy * dy), r = a.HalfW + b.HalfW;
            if (d >= r) return;
            var (nx, ny) = d > 1e-9 ? (dx / d, dy / d) : (0.0, 1.0);
            Add(a, b, a.X + nx * a.HalfW, a.Y + ny * a.HalfW, nx, ny, r - d);
        }
        else if (a.Ball) BallBox(a, b, flip: true);
        else if (b.Ball) BallBox(b, a, flip: false);
        else BoxBox(a, b);
    }

    private void Add(Body a, Body b, double x, double y, double nx, double ny, double depth)
    {
        a.Touching = b.Touching = true;
        _contacts.Add(new Contact { A = a, B = b, X = x, Y = y, Nx = nx, Ny = ny, Depth = depth });
    }

    /// <param name="flip">The contact goes from the ball to the box.</param>
    private void BallBox(Body ball, Body box, bool flip)
    {
        double c = Math.Cos(box.A), s = Math.Sin(box.A), dx = ball.X - box.X, dy = ball.Y - box.Y;
        double x = dx * c + dy * s, y = -dx * s + dy * c, r = ball.HalfW;
        double qx = Math.Clamp(x, -box.HalfW, box.HalfW), qy = Math.Clamp(y, -box.HalfH, box.HalfH), nx, ny, depth;
        if (qx == x && qy == y)
        {
            // Its middle is inside: out by the nearest side.
            double ex = box.HalfW - Math.Abs(x), ey = box.HalfH - Math.Abs(y);
            if (ex < ey) { nx = Math.Sign(x) is 0 ? 1 : Math.Sign(x); ny = 0; depth = ex + r; }
            else { nx = 0; ny = Math.Sign(y) is 0 ? -1 : Math.Sign(y); depth = ey + r; }
        }
        else
        {
            double ox = x - qx, oy = y - qy, d = Math.Sqrt(ox * ox + oy * oy);
            if (d >= r) return;
            (nx, ny, depth) = (ox / d, oy / d, r - d);
        }
        double wx = nx * c - ny * s, wy = nx * s + ny * c;   // from the box to the ball
        double px = ball.X - wx * r, py = ball.Y - wy * r;
        if (flip) Add(ball, box, px, py, -wx, -wy, depth); else Add(box, ball, px, py, wx, wy, depth);
    }

    private void BoxBox(Body a, Body b)
    {
        var (ia, sa) = Best(a, b);
        if (sa >= 0) return;
        var (ib, sb) = Best(b, a);
        if (sb >= 0) return;
        // The face the other lies against: the one with less overlap (the first when they are nearly the same, so it does not flip).
        bool first = sa >= sb - 1e-5;
        var (face, other, i) = first ? (a, b, ia) : (b, a, ib);
        var n = face.Normals[i];
        int k = 0;
        double least = double.MaxValue;
        for (int m = 0; m < 4; m++)
        {
            double d = other.Normals[m].X * n.X + other.Normals[m].Y * n.Y;
            if (d < least) { least = d; k = m; }
        }
        var (p0, p1) = (other.Corners[k], other.Corners[(k + 1) % 4]);
        var (f0, f1) = (face.Corners[i], face.Corners[(i + 1) % 4]);
        double tx = f1.X - f0.X, ty = f1.Y - f0.Y, len = Math.Sqrt(tx * tx + ty * ty);
        tx /= len; ty /= len;
        if (!Clip(ref p0, ref p1, tx, ty, f0.X * tx + f0.Y * ty) || !Clip(ref p1, ref p0, -tx, -ty, -(f1.X * tx + f1.Y * ty))) return;
        foreach (var p in new[] { p0, p1 })
        {
            double depth = -((p.X - f0.X) * n.X + (p.Y - f0.Y) * n.Y);
            if (depth < 0) continue;
            if (first) Add(a, b, p.X, p.Y, n.X, n.Y, depth); else Add(a, b, p.X, p.Y, -n.X, -n.Y, depth);
        }

        static (int, double) Best(Body x, Body y)
        {
            int at = 0;
            double most = double.MinValue;
            for (int i = 0; i < 4; i++)
            {
                var (n, v) = (x.Normals[i], x.Corners[i]);
                double least = double.MaxValue;
                foreach (var q in y.Corners) least = Math.Min(least, (q.X - v.X) * n.X + (q.Y - v.Y) * n.Y);
                if (least > most) (most, at) = (least, i);
            }
            return (at, most);
        }

        // Keeps the part of the edge past the limit along the direction; false when none is left.
        static bool Clip(ref (double X, double Y) p, ref (double X, double Y) q, double dx, double dy, double limit)
        {
            double a = p.X * dx + p.Y * dy - limit, b = q.X * dx + q.Y * dy - limit;
            if (a < 0 && b < 0) return false;
            if (a < 0) { double t = a / (a - b); p = (p.X + (q.X - p.X) * t, p.Y + (q.Y - p.Y) * t); }
            else if (b < 0) { double t = b / (b - a); q = (q.X + (p.X - q.X) * t, q.Y + (p.Y - q.Y) * t); }
            return true;
        }
    }
}

/// <summary>A rope: points held to their distances, pulled down and blown about, one or both ends held. In frame heights.</summary>
public sealed class RopeWorld
{
    private const int StepsASecond = 240, KeptASecond = 60, Rounds = 24;
    private readonly (double X, double Y)[] _now, _before;
    private readonly List<(double X, double Y)[]> _kept = new();
    private readonly double _piece, _wind;
    private readonly bool _bothHeld;
    private readonly int _seed;
    private long _step;

    /// <param name="to">Where the far end is held; null when it hangs free.</param>
    /// <param name="length">How long it is; hanging between two ends it is at least as long as they are apart.</param>
    public RopeWorld(double x, double y, (double X, double Y)? to, double length, double wind, int seed, int points = 22, double lean = 0.35)
    {
        (_wind, _seed, _bothHeld) = (wind, seed, to is not null);
        if (to is { } end) length = Math.Max(length, Math.Sqrt(Math.Pow(end.X - x, 2) + Math.Pow(end.Y - y, 2)) * 1.002);
        _piece = length / (points - 1);
        _now = new (double, double)[points];
        for (int i = 0; i < points; i++)
        {
            double k = i / (points - 1.0);
            // It starts to one side, so that it swings as it comes in; between two ends, straight.
            _now[i] = to is { } far ? (x + (far.X - x) * k, y + (far.Y - y) * k) : (x + Math.Sin(lean) * length * k, y + Math.Cos(lean) * length * k);
        }
        _before = _now.ToArray();
        _kept.Add(_now.ToArray());
    }

    public (double X, double Y)[] At(double t)
    {
        int i = (int)Math.Round(Math.Clamp(t, 0, 600) * KeptASecond);
        while (_kept.Count <= i)
        {
            for (int k = 0; k < StepsASecond / KeptASecond; k++) Step(1.0 / StepsASecond);
            _kept.Add(_now.ToArray());
        }
        return _kept[i];
    }

    private void Step(double dt)
    {
        double time = _step++ / (double)StepsASecond;
        for (int i = 1; i < _now.Length; i++)
        {
            if (_bothHeld && i == _now.Length - 1) continue;
            var (p, b) = (_now[i], _before[i]);
            double blow = _wind * (0.35 + 0.65 * Motion.Wander(time * 0.7 + i * 0.03, _seed));
            _before[i] = p;
            _now[i] = (p.X + (p.X - b.X) * 0.9985 + blow * dt * dt, p.Y + (p.Y - b.Y) * 0.9985 + 2.2 * dt * dt);
        }
        for (int round = 0; round < Rounds; round++)
            for (int i = 0; i + 1 < _now.Length; i++)
            {
                var (p, q) = (_now[i], _now[i + 1]);
                double dx = q.X - p.X, dy = q.Y - p.Y, d = Math.Sqrt(dx * dx + dy * dy);
                if (d < 1e-12) continue;
                double off = (d - _piece) / d;
                bool held = i == 0, end = _bothHeld && i + 1 == _now.Length - 1;
                double a = held ? 0 : end ? 1 : 0.5, b = end ? 0 : held ? 1 : 0.5;
                _now[i] = (p.X + dx * off * a, p.Y + dy * off * a);
                _now[i + 1] = (q.X - dx * off * b, q.Y - dy * off * b);
            }
    }
}

/// <summary>Cloth held along one side in the wind: waves that grow away from the held side.</summary>
public static class FlagMotion
{
    /// <summary>How far a point of the cloth is from its flat place, in shares of the cloth's height, and how lit it is (-1 to 1).</summary>
    /// <param name="u">From the held side (0) to the free one (1).</param>
    public static (double X, double Y, double Light) At(double u, double v, double t, double wind)
    {
        double strong = 0.35 + 0.65 * Math.Clamp(wind, 0, 3) / 1.5, fast = 1.2 + 2.2 * Math.Clamp(wind, 0, 3);
        double phase = 2 * Math.PI * (u * 1.35 - v * 0.12) - t * fast * 2, second = 2 * Math.PI * (u * 2.7 + v * 0.3) - t * fast * 3.1;
        double grow = Math.Pow(u, 0.8) * strong;
        double y = grow * (0.075 * Math.Sin(phase) + 0.022 * Math.Sin(second)) + 0.10 * u * u * (1 - Math.Min(1, wind));
        double x = -grow * 0.03 * (1 - Math.Cos(phase));
        return (x, y, grow * (0.8 * Math.Cos(phase) + 0.35 * Math.Cos(second)));
    }
}
