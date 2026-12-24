namespace ClickTrail.Core.Video;

/// <summary>A while a foot stands on the ground.</summary>
/// <param name="At">The ground under its ankle.</param>
/// <param name="In">How it is tipped as it comes down: on its heel (less than 0) or flat.</param>
/// <param name="Out">How far its heel is up as it leaves.</param>
/// <param name="Down">How long it takes to lie flat.</param>
/// <param name="Up">How long before it leaves its heel begins to rise.</param>
internal sealed record FigurePlant(double From, double To, V3 At, double Yaw, double In = 0, double Out = 0, double Down = 0.1, double Up = 0.2);

/// <summary>The feet of a figure in the scene: how they roll over heel and ball, and how they swing from one place to the next.</summary>
internal sealed class FigureFeet
{
    private readonly double _high, _heel, _ball, _tip, _toe;
    /// <summary>Its toes bend; else the whole foot tips over its front.</summary>
    private readonly bool _bends;
    public double High => _high;
    public double Long => _heel + _tip;

    /// <summary>A soft way from 0 to 1, as something goes from 0 to a width.</summary>
    internal static double Soft(double at, double width) { double u = Math.Clamp(at / width, 0, 1); return u * u * (3 - 2 * u); }

    public FigureFeet(FigureBones b, double scale)
    {
        var f = b.Foot;
        (_high, _heel, _tip) = (f.High * scale, f.Heel * scale * 0.9, f.Tip * scale);
        _bends = b.Has(FigureBone.ToesL);
        _ball = _bends ? f.Ball * scale : _tip;
        _toe = _bends ? Math.Clamp(b.Movers[b.Number(FigureBone.ToesL)].Rest.Z * scale, 0, _high) : 0;
    }

    /// <summary>A foot that stands at a place, on its heel (tipped less than 0), flat, or on its ball: the point it rolls over stays where it is.</summary>
    public FigureStep Standing(V3 at, double yaw, double pitch)
    {
        if (!_bends) pitch = Math.Min(pitch, 24);
        V3 over = pitch < 0 ? new V3(0, _heel, -_high) : new V3(0, -_ball, _toe - _high);
        var turned = SolidTurn.About(V3.Up, yaw);
        V3 stays = at + V3.Up * _high + turned.Of(over);
        return new FigureStep(stays - turned.After(SolidTurn.About(V3.Right, pitch)).Of(over), yaw, pitch, _bends ? Math.Max(0, pitch) : 0);
    }

    /// <summary>How far the lowest point of a foot is under its ankle.</summary>
    public double Under(double pitch, double toes)
    {
        double a = pitch * Math.PI / 180, b = (pitch - toes) * Math.PI / 180, sin = Math.Sin(a), cos = Math.Cos(a);
        // Tipped with its toes down, what is in front goes down.
        double heel = _heel * sin - _high * cos, ball = -_ball * sin - _high * cos;
        double tip = -_ball * sin - (_high - _toe) * cos - (_tip - _ball) * Math.Sin(b) - _toe * Math.Cos(b);
        return Math.Max(0, -Math.Min(heel, Math.Min(ball, tip)));
    }

    private static double Pitch(FigurePlant p, double t)
    {
        double down = 1 - FigureFeet.Soft(t - p.From, Math.Max(1e-6, p.Down)), up = double.IsInfinity(p.To) ? 0 : Math.Clamp((t - (p.To - p.Up)) / Math.Max(1e-6, p.Up), 0, 1);
        return p.In * down + p.Out * up * up;
    }

    /// <summary>A foot at a moment, from the times it stands.</summary>
    /// <param name="lift">How high it is lifted on its way, over what it has to be.</param>
    /// <param name="flies">How high the whole body is in the air (a jump), at a moment.</param>
    public FigureStep At(IReadOnlyList<FigurePlant> plants, double t, double lift, Func<double, double>? flies = null)
    {
        int k = 0;
        while (k + 1 < plants.Count && t >= plants[k + 1].From) k++;
        var a = plants[k];
        if (t <= a.To || k + 1 >= plants.Count) return Standing(a.At, a.Yaw, Pitch(a, Math.Max(a.From, Math.Min(t, a.To))));
        var b = plants[k + 1];
        double lasts = b.From - a.To, u = Math.Clamp((t - a.To) / lasts, 0, 1);
        const double e = 1e-4;
        double p0 = Pitch(a, a.To), r0 = Math.Min(105, (p0 - Pitch(a, a.To - e)) / e * lasts), p1 = Pitch(b, b.From);
        FigureStep from = Standing(a.At, a.Yaw, p0), to = Standing(b.At, b.Yaw, p1);
        V3 v0 = (from.Ankle - Standing(a.At, a.Yaw, Pitch(a, a.To - e)).Ankle) * (lasts / e);
        // It goes on as it left, and comes down without speed.
        double h0 = 1 + u * u * (2 * u - 3), h1 = u * u * (3 - 2 * u), h2 = u * (1 - u) * (1 - u);
        V3 at = from.Ankle * h0 + to.Ankle * h1 + v0 * h2;
        double pitch = p0 * h0 + p1 * h1 + r0 * h2, toes = from.Toes * (1 - FigureFeet.Soft(u, 0.45));
        double yaw = a.Yaw + SolidStage.Nearer(0, b.Yaw - a.Yaw) * h1;
        at = at with { Z = at.Z + lift * 16 * u * u * (1 - u) * (1 - u) };
        // It leaves the ground at once, so that its tip does not brush over it, and comes down softly.
        double up = u < 0.5 ? 1 - Math.Pow(1 - 2 * u, 3) : 4 * u * (1 - u);
        double ground = a.At.Z + (b.At.Z - a.At.Z) * FigureFeet.Soft(u, 0.75), least = ground + Under(pitch, toes) + lift * 0.45 * up;
        double over = at.Z - least, soft = 0.12 * _high * 4 * u * (1 - u);
        at = at with { Z = least + (over + Math.Sqrt(over * over + soft * soft)) / 2 };
        if (flies is not null) at = at with { Z = at.Z + flies(t) };
        return new FigureStep(at, yaw, pitch, toes);
    }
}

/// <summary>Where a figure is when it does nothing with its legs.</summary>
/// <param name="At">The ground under its hips.</param>
/// <param name="Seat">How high its hips are when it sits.</param>
/// <param name="Ahead">How far its feet are in front of its hips.</param>
/// <param name="Wide">How far each foot is from the middle, in shares of the usual.</param>
internal sealed record FigureSpot(V3 At, double Yaw, double? Seat = null, double Ahead = 0, double Wide = 1)
{
    /// <summary>Its feet are where a pose or a step onto something put them.</summary>
    public FigureStance? Stance { get; init; }
    /// <summary>How a four-legged animal rests there.</summary>
    public BeastRest Rest { get; init; }
    public V3 Front => new(Math.Sin(Yaw * Math.PI / 180), -Math.Cos(Yaw * Math.PI / 180), 0);
    public V3 Left => new(Math.Cos(Yaw * Math.PI / 180), Math.Sin(Yaw * Math.PI / 180), 0);
}

/// <summary>A stand of its own: where each foot is, and how the body is carried over them.</summary>
internal sealed record FigureStance(FigureStep L, FigureStep R, FigureCarriage Body)
{
    /// <summary>A recorded movement ended like this: it steps out of it, and does not go back to where it stood before.</summary>
    public bool Loose { get; init; }
    /// <summary>How high what the lifted foot stands on is at a place: the foot goes over its edge, there and back.</summary>
    public Func<V3, double>? Over { get; init; }
}

/// <summary>How the body is carried by its legs at a moment.</summary>
internal readonly record struct FigureCarriage(V3 At, double Yaw)
{
    /// <summary>How much lower the hips are than when it stands (as a length).</summary>
    public double Low { get; init; }
    /// <summary>How high the hips are over the ground when they rest on something, and how much of the weight does.</summary>
    public (double High, double Share) Sits { get; init; }
    /// <summary>The hips turned to the left, sunk to the left, and tipped forward.</summary>
    public double HipYaw { get; init; }
    public double List { get; init; }
    public double Tilt { get; init; }
    /// <summary>The spine bent forward, and turned to the left, against the hips.</summary>
    public double Lean { get; init; }
    public double Twist { get; init; }
    /// <summary>How far each arm is forward, and how far the elbows are bent, in degrees.</summary>
    public double ArmL { get; init; }
    public double ArmR { get; init; }
    public double Elbow { get; init; }
    /// <summary>How far it goes, from 0 (it stands) to 1 (it walks or runs): then its weight need not be over its feet.</summary>
    public double Goes { get; init; }
    /// <summary>How far it runs.</summary>
    public double Runs { get; init; }
    /// <summary>How much of its weight each foot bears.</summary>
    public (double L, double R) Bears { get; init; }
    /// <summary>How far each knee points outwards of where it does of itself, in degrees.</summary>
    public (double L, double R) Knees { get; init; }

    public static FigureCarriage Mixed(FigureCarriage a, FigureCarriage b, double s)
    {
        double M(double x, double y) => x + (y - x) * s;
        return new(a.At.To(b.At, s), M(a.Yaw, b.Yaw))
        {
            Low = M(a.Low, b.Low), Sits = (a.Sits.Share == 0 ? b.Sits.High : b.Sits.Share == 0 ? a.Sits.High : M(a.Sits.High, b.Sits.High), M(a.Sits.Share, b.Sits.Share)), HipYaw = M(a.HipYaw, b.HipYaw), List = M(a.List, b.List), Tilt = M(a.Tilt, b.Tilt),
            Lean = M(a.Lean, b.Lean), Twist = M(a.Twist, b.Twist), ArmL = M(a.ArmL, b.ArmL), ArmR = M(a.ArmR, b.ArmR), Elbow = M(a.Elbow, b.Elbow), Goes = M(a.Goes, b.Goes), Runs = M(a.Runs, b.Runs), Bears = (M(a.Bears.L, b.Bears.L), M(a.Bears.R, b.Bears.R)), Knees = (M(a.Knees.L, b.Knees.L), M(a.Knees.R, b.Knees.R)),
        };
    }
}

/// <summary>One thing the legs do, from standing (or sitting) at one place to standing (or sitting) at another.</summary>
internal sealed class FigureLegs
{
    public required string Does { get; init; }
    public required double Start { get; init; }
    public required double End { get; init; }
    public required IReadOnlyList<FigurePlant> FootL { get; init; }
    public required IReadOnlyList<FigurePlant> FootR { get; init; }
    public required Func<double, FigureCarriage> Body { get; init; }
    public required FigureSpot Ends { get; init; }
    /// <summary>Where the feet are, when they do not go from one stand on the ground to the next.</summary>
    public Func<double, (FigureStep L, FigureStep R)>? Feet { get; init; }
    public double Lift { get; init; }
    public Func<double, double>? Flies { get; init; }
    /// <summary>When a foot comes down.</summary>
    /// <summary>What four paws do instead of two feet.</summary>
    public BeastSteps? Paws { get; init; }
    public IEnumerable<double> Falls => FootL.Skip(1).Concat(FootR.Skip(1)).Select(p => p.From).OrderBy(x => x);
}

/// <summary>A way on the ground, by the distance gone on it.</summary>
internal sealed class FigurePath
{
    private readonly List<(double S, V3 At)> _on = new();
    public double Long => _on[^1].S;
    public bool Bent { get; }

    /// <summary>Straight from the first place to the second, or in a soft curve through several.</summary>
    public FigurePath(IReadOnlyList<V3> through)
    {
        var p = through.Select(q => q with { Z = 0 }).ToList();
        Bent = p.Count > 2;
        _on.Add((0, p[0]));
        if (!Bent) { _on.Add((Math.Max(1e-9, (p[^1] - p[0]).Length), p[^1])); return; }
        for (int k = 0; k + 1 < p.Count; k++)
        {
            V3 before = k > 0 ? p[k - 1] : p[0] * 2 - p[1], after = k + 2 < p.Count ? p[k + 2] : p[^1] * 2 - p[^2], a = p[k], b = p[k + 1];
            // A corner is cut in a round way: the curve through the places, with the speed of the shorter side.
            double la = (a - before).Length, lb = (b - a).Length, lc = (after - b).Length;
            V3 va = ((a - before) / Math.Max(1e-9, la) + (b - a) / Math.Max(1e-9, lb)).Unit * Math.Min(la, lb), vb = ((b - a) / Math.Max(1e-9, lb) + (after - b) / Math.Max(1e-9, lc)).Unit * Math.Min(lb, lc);
            int parts = Math.Clamp((int)(lb / 0.02), 8, 400);
            for (int i = 1; i <= parts; i++)
            {
                double u = i / (double)parts, v = 1 - u;
                V3 at = a * (v * v * (1 + 2 * u)) + b * (u * u * (3 - 2 * u)) + va * (u * v * v) - vb * (u * u * v);
                _on.Add((_on[^1].S + (at - _on[^1].At).Length, at));
            }
        }
    }

    public V3 At(double s)
    {
        if (s <= 0) return _on[0].At;
        if (s >= Long) return _on[^1].At;
        int low = 0, high = _on.Count - 1;
        while (high - low > 1) { int mid = (low + high) / 2; if (_on[mid].S <= s) low = mid; else high = mid; }
        return _on[low].At.To(_on[high].At, (s - _on[low].S) / Math.Max(1e-12, _on[high].S - _on[low].S));
    }

    /// <summary>Which way it leads there (0 to the viewer, 90 to the right).</summary>
    public double Yaw(double s)
    {
        double near = Bent ? Math.Min(0.3, Long * 0.2) : Long;
        V3 d = At(Math.Min(Long, s + near)) - At(Math.Max(0, s - near));
        return Math.Atan2(d.X, -d.Y) * 180 / Math.PI;
    }
}

/// <summary>Works out what the legs do: walks and runs that fit their way and their time, turns on the spot, jumps, sitting down and getting up.</summary>
internal sealed class FigureGait
{
    private readonly FigureBones _b;
    private readonly double _k;
    public FigureBones Bones => _b;
    public double Scale => _k;
    public FigureFeet Feet { get; }
    /// <summary>How tall it is in the scene.</summary>
    public double Tall { get; }
    /// <summary>How far each foot is from the middle when it stands.</summary>
    public double Wide { get; }
    /// <summary>How high its hips are when it stands: its knees are never quite straight.</summary>
    public double High { get; }
    /// <summary>How the time of its steps goes with its size: a small one steps faster.</summary>
    public double Pace { get; }
    /// <summary>How far the bottom of a sitting figure is under its hips.</summary>
    public double Bottom => 0.078 * Tall;
    public const double Out = 7;

    /// <summary>The height of the ground at a place, where things lie on which it can step.</summary>
    public Func<V3, double> Ground { get; init; } = _ => 0;

    public FigureGait(FigureBones b, double scale)
    {
        (_b, _k) = (b, scale);
        Feet = new FigureFeet(b, scale);
        Tall = b.Tall * scale;
        Wide = Math.Max(b.LegAt(0).X, 0.045 * b.Tall) * scale * 1.06;
        // The length of the legs tells how fast one walks, not the size of the head.
        double legs = b.Box is null ? b.HipsHigh * scale / 0.53 : Tall;
        Pace = Math.Sqrt(Math.Max(0.05, legs) / 1.7);
        High = b.HipsHigh * scale - (b.Box is null ? 0.0012 * legs : 0);
        Legs = legs;
    }

    /// <summary>How tall a grown person with such legs is: steps are measured by it.</summary>
    public double Legs { get; }
    public double Turning => 0.27 * Pace;

    private static double Smooth(double u) => FigureFeet.Soft(u, 1);

    /// <summary>Where a foot stands when the figure stands (or sits) at a place.</summary>
    public (V3 At, double Yaw) FootAt(FigureSpot spot, int side)
    {
        V3 at = spot.At + spot.Left * (FigurePose.Sign(side) * Wide * spot.Wide) + spot.Front * spot.Ahead;
        return (at with { Z = Ground(at) }, spot.Yaw + FigurePose.Sign(side) * Out);
    }

    private FigurePlant Stays(FigureSpot spot, int side, double until, double heel = 0, double up = 0.2)
    {
        var (at, yaw) = FootAt(spot, side);
        return new FigurePlant(double.NegativeInfinity, until, at, yaw, 0, heel, 0, up);
    }

    private FigurePlant Lands(FigureSpot spot, int side, double from, double tip = 0, double down = 0.1)
    {
        var (at, yaw) = FootAt(spot, side);
        return new FigurePlant(from, double.PositiveInfinity, at, yaw, tip, 0, down);
    }

    // ------------------------------------------------------------------ on the way

    /// <summary>How many steps a way of this length has, and how long each takes.</summary>
    public (int Steps, double Each) Walks(double far, double? seconds)
    {
        double length = 0.385 * Legs, each = 0.55 * Pace;
        int most = Math.Max(1, (int)Math.Ceiling(far / (0.18 * Legs)));
        if (seconds is not { } given) { int n = Math.Max(1, (int)Math.Round(far / length)); return (n, each * Math.Pow(far / n / length, 0.3)); }
        int best = 1;
        double least = double.MaxValue;
        for (int n = 1; n <= most; n++)
        {
            double a = Math.Log(far / n / length), b = Math.Log(given / (n + 1) / each), cost = a * a + b * b;
            if (cost < least) (least, best) = (cost, n);
        }
        return (best, given / (best + 1));
    }

    /// <summary>It walks a way: heel first, over the ball, one foot after the other, from standing to standing.</summary>
    public FigureLegs Walk(double start, FigureSpot here, IReadOnlyList<V3> to, double? facing, double? seconds)
    {
        if (_b.Beast is not null) return BeastWays.Go(this, false, start, here, to, facing, seconds);
        var path = new FigurePath(to.Prepend(here.At).ToList());
        double far = path.Long;
        var (n, each) = Walks(far, seconds);
        double step = far / n, end = start + (n + 1) * each, share = Math.Clamp(step / (0.385 * Legs), 0.25, 1.3);
        double yaw0 = here.Yaw, yaw1 = facing ?? path.Yaw(far);
        yaw1 = SolidStage.Nearer(path.Yaw(far), yaw1);
        // The first steps turn it into its way, the last ones out of it.
        double Yaw(double s)
        {
            double on = path.Yaw(s), first = SolidStage.Nearer(on, yaw0) - on, last = SolidStage.Nearer(on, yaw1) - on;
            return on + first * (1 - FigureFeet.Soft(s, Math.Min(far * 0.6, 1.4 * step))) + last * FigureFeet.Soft(s - (far - Math.Min(far * 0.6, 1.1 * step)), Math.Min(far * 0.6, 1.1 * step));
        }
        double Gone(double t)
        {
            double u = Math.Clamp((t - start) / each, 0, n + 1), v = n + 1 - u;
            return u < 1 ? step * (u * u * u - u * u * u * u / 2) : v < 1 ? far - step * (v * v * v - v * v * v * v / 2) : step * (u - 0.5);
        }
        V3 On(double s, double aside) { double y = Yaw(s) * Math.PI / 180; V3 at = path.At(s) + new V3(Math.Cos(y), Math.Sin(y), 0) * aside; return at with { Z = Ground(at) }; }
        var ends = new FigureSpot(path.At(far) with { Z = Ground(path.At(far)) }, yaw1);
        // The foot on the side it turns to goes first.
        int lead = SolidStage.Nearer(0, path.Yaw(0) - yaw0) > 25 ? 0 : 1;
        const double stands = 0.17;
        double tip = -17 * share, heel = 46 * Math.Min(1.05, share), narrow = 0.62;
        var feet = new List<FigurePlant>[2] { new(), new() };
        feet[lead].Add(Stays(here, lead, start + 0.24 * each, 24 * share, 0.24 * each));
        feet[1 - lead].Add(Stays(here, 1 - lead, start + (1 + stands) * each, heel, 0.62 * each));
        for (int k = 1; k <= n; k++)
        {
            int side = k % 2 == 1 ? lead : 1 - lead;
            double lands = start + k * each;
            if (k == n) { feet[side].Add(Lands(ends, side, lands, tip * 0.7, 0.2 * each)); break; }
            double s = k * step;
            // The step before the last is left for a short way: its heel is not so high.
            feet[side].Add(new FigurePlant(lands, lands + (1 + stands) * each, On(s, FigurePose.Sign(side) * Wide * narrow), Yaw(s) + FigurePose.Sign(side) * Out * 0.7, tip, k == n - 1 ? heel * 0.75 : heel, 0.2 * each, 0.62 * each));
        }
        feet[n % 2 == 1 ? 1 - lead : lead].Add(Lands(ends, n % 2 == 1 ? 1 - lead : lead, end - 0.04 * each, -3 * share, 0.12 * each));
        double q = lead == 1 ? 1 : -1;
        FigureCarriage Body(double t)
        {
            double u = Math.Clamp((t - start) / each, 0, n + 1), goes = Smooth(u / 0.8) * Smooth((n + 1 - u) / 0.8), c = Math.Cos(Math.PI * u) * goes * q, w = Math.Sin(Math.PI * u) * goes * q, s = Gone(t), yaw = Yaw(s);
            V3 at = path.At(s) + new V3(Math.Cos(yaw * Math.PI / 180), Math.Sin(yaw * Math.PI / 180), 0) * (0.013 * Legs * w);
            return new FigureCarriage(at with { Z = Height(u) }, yaw)
            {
                HipYaw = -5.5 * share * c, List = -2.6 * share * w, Lean = 2.5 * goes * share, Twist = 9.5 * share * c, ArmL = -19 * share * c, ArmR = 19 * share * c, Elbow = 9 * goes * share, Goes = goes, Low = 0.006 * Legs * goes * share,
                Bears = (0.5, 0.5),
            };
        }
        // Over each foot the body is as high as that foot stands.
        double Height(double u)
        {
            double At(int k) => k <= 0 ? here.At.Z : k >= n ? ends.At.Z : feet[k % 2 == 1 ? lead : 1 - lead].First(p => Math.Abs(p.From - (start + k * each)) < 1e-6).At.Z;
            double v = u - 0.5;
            int low = (int)Math.Floor(v);
            return At(low) + (At(low + 1) - At(low)) * Smooth(v - low);
        }
        return new FigureLegs { Does = "walk", Start = start, End = end, FootL = feet[0], FootR = feet[1], Body = Body, Ends = ends, Lift = 0.014 * Legs * Math.Min(1, 0.4 + share * 0.6) };
    }

    public (int Steps, double Each) Runs(double far, double? seconds)
    {
        double length = 0.62 * Legs, each = 0.345 * Pace;
        if (seconds is not { } given) { int n = Math.Max(2, (int)Math.Round(far / length + 1.2)); return (n, each); }
        int best = 2;
        double least = double.MaxValue;
        for (int n = 2; n <= Math.Max(3, far / (0.25 * Legs) + 2); n++)
        {
            double a = Math.Log(far / Math.Max(0.6, n - 1.2) / length), b = Math.Log(given / (n + 1.4) / each), cost = 0.7 * a * a + b * b;
            if (cost < least) (least, best) = (cost, n);
        }
        return (best, given / (best + 1.4));
    }

    /// <summary>It runs a way: both feet are off the ground between two steps.</summary>
    public FigureLegs Run(double start, FigureSpot here, IReadOnlyList<V3> to, double? facing, double? seconds)
    {
        if (_b.Beast is not null) return BeastWays.Go(this, true, start, here, to, facing, seconds);
        var path = new FigurePath(to.Prepend(here.At).ToList());
        double far = path.Long;
        var (n, each) = Runs(far, seconds);
        double whole = (n + 1.4) * each, end = start + whole;
        // It gathers speed for two steps, and slows down in the last two and a half.
        double up = Math.Min(2 * each, whole * 0.4), slow = Math.Min(2.6 * each, whole * 0.5), speed = far / (whole - (up + slow) / 2);
        double Fast(double t) => Smooth((t - start) / up) * Smooth((end - t) / slow);
        double Part(double u) => u <= 0 ? 0 : u >= 1 ? u - 0.5 : u * u * u - u * u * u * u / 2;
        double Gone(double t)
        {
            double a = Math.Clamp(t - start, 0, whole), left = whole - a;
            return left < slow ? far - speed * slow * Part(left / slow) : speed * up * Part(a / up);
        }
        double yaw0 = here.Yaw, yaw1 = SolidStage.Nearer(path.Yaw(far), facing ?? path.Yaw(far));
        double Yaw(double s)
        {
            double on = path.Yaw(s), first = SolidStage.Nearer(on, yaw0) - on, last = SolidStage.Nearer(on, yaw1) - on, near = Math.Min(far * 0.5, 0.7 * Legs);
            return on + first * (1 - FigureFeet.Soft(s, near)) + last * FigureFeet.Soft(s - (far - near), near);
        }
        V3 On(double s, double aside) { double y = Yaw(s) * Math.PI / 180; V3 at = path.At(s) + new V3(Math.Cos(y), Math.Sin(y), 0) * aside; return at with { Z = Ground(at) }; }
        var ends = new FigureSpot(path.At(far) with { Z = Ground(path.At(far)) }, yaw1);
        int lead = SolidStage.Nearer(0, path.Yaw(0) - yaw0) > 25 ? 0 : 1;
        var feet = new List<FigurePlant>[2] { new(), new() };
        double Lasts(double t) => each * (1.14 - 0.52 * Fast(t));
        feet[lead].Add(Stays(here, lead, start + 0.22 * each, 24, 0.22 * each));
        feet[1 - lead].Add(Stays(here, 1 - lead, start + 1.02 * each, 42, 0.6 * each));
        for (int k = 1; k <= n; k++)
        {
            int side = k % 2 == 1 ? lead : 1 - lead;
            double lands = start + k * each, fast = Fast(lands + 0.3 * each);
            if (k == n) { feet[side].Add(Lands(ends, side, lands, -6, 0.2 * each)); break; }
            double lasts = Lasts(lands + 0.3 * each), s = Gone(lands + lasts / 2) + 0.03 * Legs * fast;
            feet[side].Add(new FigurePlant(lands, lands + lasts, On(s, FigurePose.Sign(side) * Wide * 0.45), Yaw(s) + FigurePose.Sign(side) * 3, -7, 32 + 14 * fast, 0.2 * each, 0.42 * each));
        }
        int other = n % 2 == 1 ? 1 - lead : lead;
        feet[other].Add(Lands(ends, other, start + (n + 1) * each, -3, 0.15 * each));
        double q = lead == 1 ? 1 : -1;
        FigureCarriage Body(double t)
        {
            double u = Math.Clamp((t - start) / each, 0, n + 1.4), goes = Smooth(u / 0.9) * Smooth((n + 1.4 - u) / 1.1), fast = Fast(t), c = Math.Cos(Math.PI * (u - 0.05)) * goes * q, w = Math.Sin(Math.PI * (u - 0.05)) * goes * q, s = Gone(t), yaw = Yaw(s);
            V3 at = path.At(s) + new V3(Math.Cos(yaw * Math.PI / 180), Math.Sin(yaw * Math.PI / 180), 0) * (0.006 * Legs * w);
            return new FigureCarriage(at with { Z = Ground(at) }, yaw)
            {
                // Lowest while a foot stands, highest in the air: as high as gravity lets it in that time.
                Low = Legs * (0.022 * goes + 0.018 * fast * Math.Cos(2 * Math.PI * (u - 0.31))), HipYaw = -7 * c, List = -2 * w, Lean = 9 * fast + 3 * goes - 6 * goes * (1 - fast) * (u > n / 2.0 ? 1 : 0) * Smooth((u - n / 2.0) / 1.0),
                Twist = 15 * c, ArmL = -36 * c + 6 * goes, ArmR = 36 * c + 6 * goes, Elbow = 74 * goes, Goes = goes, Runs = goes, Bears = (0.5, 0.5),
            };
        }
        return new FigureLegs { Does = "run", Start = start, End = end, FootL = feet[0], FootR = feet[1], Body = Body, Ends = ends, Lift = 0.05 * Legs };
    }

    // ------------------------------------------------------------------ on the spot

    /// <summary>It turns where it stands, foot by foot.</summary>
    /// <param name="to">Where it stands when it has turned, when that is a step away: before a chair one turns and steps back to it.</param>
    public FigureLegs Turn(double start, FigureSpot here, double yaw, double? seconds, V3? to = null)
    {
        if (_b.Beast is not null) return BeastWays.Turn(this, start, here, yaw, seconds);
        double by = SolidStage.Nearer(0, yaw - here.Yaw);
        V3 steps = to is { } place ? (place - here.At) with { Z = 0 } : V3.Zero;
        int parts = Math.Max(steps.Length > 0.12 * Legs ? 2 : 1, (int)Math.Ceiling(Math.Abs(by) / 58 - 1e-6)), lead = by >= 0 ? 0 : 1;
        double each = seconds is { } given ? given / (2 * parts + 0.3) : Turning * Math.Clamp(0.75 + Math.Abs(by) / parts / 150, 0.8, 1.15), end = start + (2 * parts + 0.3) * each;
        // First it turns, then it steps.
        double Gone(double share) => FigureFeet.Soft(share - 0.25, 0.75);
        var ends = here with { Yaw = here.Yaw + by, At = here.At + steps };
        var feet = new List<FigurePlant>[2] { new(), new() };
        FigureSpot Part(int k) => here with { Yaw = here.Yaw + by * k / parts, At = here.At + steps * Gone(k / (double)parts) };
        double heel = 12 + 7 * Math.Min(1, Math.Abs(by) / parts / 50);
        feet[lead].Add(Stays(here, lead, start + 0.34 * each, 0.6 * heel, 0.34 * each));
        feet[1 - lead].Add(Stays(here, 1 - lead, start + 1.16 * each, heel, 0.5 * each));
        for (int k = 1; k <= parts; k++)
            foreach (int side in new[] { lead, 1 - lead })
            {
                double lands = start + (2 * k - (side == lead ? 1 : 0)) * each;
                var plant = Lands(Part(k), side, lands, -4, 0.25 * each);
                feet[side].Add(k == parts ? plant : plant with { To = lands + 1.16 * each, Out = heel, Up = 0.5 * each });
            }
        FigureCarriage Body(double t)
        {
            double u = Math.Clamp((t - start) / each, 0, 2 * parts + 0.3), goes = Smooth(u / 0.7) * Smooth((2 * parts + 0.3 - u) / 0.7), w = Math.Sin(Math.PI * u) * goes * (lead == 1 ? 1 : -1);
            double share = Math.Clamp(u / (2 * parts), 0, 1), turned = here.Yaw + by * (Smooth(share) * 0.45 + share * 0.55);
            double y = turned * Math.PI / 180;
            return new FigureCarriage(here.At + steps * Gone(share) + new V3(Math.Cos(y), Math.Sin(y), 0) * (0.013 * Legs * w), turned) { List = -1.6 * w, Goes = goes, Low = 0.004 * Legs * goes, Bears = (0.5, 0.5) };
        }
        return new FigureLegs { Does = "turn", Start = start, End = end, FootL = feet[0], FootR = feet[1], Body = Body, Ends = ends, Lift = 0.02 * Legs };
    }

    /// <summary>How long one is in the air who jumps that high.</summary>
    public static double Air(double high) => 2 * Math.Sqrt(2 * high / 9.81);

    /// <summary>It bends its knees, jumps, and lands softly: here, or on another place.</summary>
    public FigureLegs Jump(double start, FigureSpot here, V3? to, double high)
    {
        if (_b.Beast is not null) return BeastWays.Jump(this, start, here, to, high);
        V3 lands = to is { } p ? p with { Z = Ground(p) } : here.At;
        double rise = Math.Max(0, lands.Z - here.At.Z), fall = Math.Max(0, here.At.Z - lands.Z), top = high + rise;
        // Up to the highest point, and down from there to where it lands.
        double going = Math.Sqrt(2 * top / 9.81), coming = Math.Sqrt(2 * (high + fall) / 9.81), air = going + coming;
        double crouch = 0.42 * Pace, push = 0.2 * Pace, leaves = start + crouch + push, down = leaves + air, end = down + 0.62 * Pace;
        double yaw = to is { } q && (q - here.At) with { Z = 0 } is var way && way.Length > 0.3 * Legs ? SolidStage.Nearer(here.Yaw, Math.Atan2(way.X, -way.Y) * 180 / Math.PI) : here.Yaw;
        if (Math.Abs(yaw - here.Yaw) > 50) yaw = here.Yaw;
        var ends = here with { At = lands, Yaw = yaw };
        double Flies(double t) { double a = Math.Clamp(t - leaves, 0, air), b = a - going; return top - 9.81 * b * b / 2 - (lands.Z - here.At.Z) * Smooth(a / air); }
        // As it leaves, its heels are up and its legs are long; it lands on its balls with bent knees.
        FigurePlant[] Foot(int side) => new[] { Stays(here, side, leaves, 48, push * 0.9), Lands(ends, side, down, 24, 0.14 * Pace) };
        double deep = 0.105 * Legs * Math.Clamp(0.6 + high / Legs * 2, 0.6, 1.25);
        FigureCarriage Body(double t)
        {
            double share = Math.Clamp((t - leaves) / air, 0, 1), a = t - start;
            double low = a < crouch ? deep * Smooth(a / crouch) : t < leaves ? deep * (1 - Math.Pow((a - crouch) / push, 1.6)) - 0.055 * Legs * Math.Pow((a - crouch) / push, 1.6)
                : t < down ? -0.055 * Legs + 0.075 * Legs * Smooth(share) : 0.02 * Legs + (deep * 0.95 - 0.02 * Legs) * Smooth((t - down) / (0.2 * Pace)) - deep * 0.95 * Smooth((t - down - 0.2 * Pace) / (0.42 * Pace));
            double back = Smooth(a / crouch) * (1 - Smooth((a - crouch) / (push + air * 0.4))), forth = Smooth((a - crouch) / (push + air * 0.25)) * (1 - Smooth((t - leaves - air * 0.5) / (air * 0.5 + 0.5 * Pace))), bent = Math.Max(0, low) / deep;
            V3 at = here.At.To(lands, share);
            return new FigureCarriage(at with { Z = here.At.Z + (lands.Z - here.At.Z) * Smooth(share) + (t > leaves && t < down ? Flies(t) : 0) }, here.Yaw + (yaw - here.Yaw) * Smooth(share))
            {
                Low = low, Tilt = 16 * bent, Lean = 20 * bent, ArmL = -42 * back + 62 * forth, ArmR = -42 * back + 62 * forth, Elbow = 26 * Math.Max(back, forth), Goes = FigureFeet.Soft(t - (leaves - push), push) * (1 - FigureFeet.Soft(t - down, 0.3 * Pace)), Bears = (0.5, 0.5),
            };
        }
        return new FigureLegs { Does = "jump", Start = start, End = end, FootL = Foot(0), FootR = Foot(1), Body = Body, Ends = ends, Flies = t => t > leaves && t < down ? Flies(t) : 0 };
    }

    /// <summary>How far in front of the hips the feet are when it sits that high: its knees are bent a little more than square.</summary>
    public double Before(double hips)
    {
        // On the ground it stretches them more: its knees would come up to its chin.
        double a = _b.Thigh * _k, b = _b.Shin * _k, bent = 98 + 20 * (1 - FigureFeet.Soft(hips - Bottom, 0.22 * Legs)), reach = Math.Sqrt(a * a + b * b - 2 * a * b * Math.Cos(bent * Math.PI / 180)), under = Math.Max(0, hips + _b.LegAt(0).Z * _k - Feet.High);
        return Math.Sqrt(Math.Max(0.04 * reach * reach, reach * reach - under * under));
    }

    /// <summary>It sits down behind itself: it bends forward, goes down with its weight over its feet, and leans back.</summary>
    /// <param name="seat">How high what it sits on is.</param>
    public FigureLegs Sit(double start, FigureSpot here, double seat, double? seconds)
    {
        double hips = seat + Bottom, ahead = Before(hips), takes = seconds ?? 1.35 * Pace;
        V3 at = here.At - here.Front * ahead;
        var ends = here with { At = at, Seat = hips, Ahead = ahead };
        return Seated("sit", start, start + takes, here, ends, u => u, ends);
    }

    /// <summary>It gets up from where it sits.</summary>
    public FigureLegs Rise(double start, FigureSpot here, double? seconds)
    {
        if (_b.Beast is not null) return BeastWays.Rests(this, start, here, BeastRest.Stands, seconds);
        double takes = seconds ?? 1.25 * Pace;
        var stands = here with { At = here.At + here.Front * here.Ahead, Seat = null, Ahead = 0 };
        stands = stands with { At = stands.At with { Z = Ground(stands.At) } };
        return Seated("stand", start, start + takes, stands, here, u => 1 - u, stands);
    }

    private FigureLegs Seated(string does, double start, double end, FigureSpot up, FigureSpot down, Func<double, double> way, FigureSpot ends)
    {
        // Low down, the hips fold already: there it bends its back more than its hips.
        double high = down.Seat!.Value, folds = Math.Clamp((high - up.At.Z - Bottom) / (0.24 * Legs), 0.15, 1);
        FigureCarriage Body(double t)
        {
            double u = way(Math.Clamp((t - start) / (end - start), 0, 1)), sinks = Smooth(Math.Clamp((u - 0.08) / 0.8, 0, 1)), bends = Math.Sin(Math.PI * Math.Clamp(u, 0, 1));
            return new FigureCarriage(up.At.To(down.At, Smooth(Math.Clamp(u / 0.85, 0, 1))) with { Z = up.At.Z }, up.Yaw)
            {
                Sits = (high - up.At.Z, sinks), Tilt = 26 * bends * bends * folds, Lean = (22 + 14 * (1 - folds)) * bends * bends + 3 * Smooth(u), ArmL = 26 * bends, ArmR = 26 * bends, Elbow = 14 * bends, Goes = Smooth(u / 0.3), Bears = (0.5, 0.5),
            };
        }
        FigurePlant[] Foot(int side) => new[] { Stays(up, side, double.PositiveInfinity) };
        return new FigureLegs { Does = does, Start = start, End = end, FootL = Foot(0), FootR = Foot(1), Body = Body, Ends = ends };
    }

    private FigureStance Plain(FigureSpot at)
    {
        FigureStep Foot(int side) { var (p, yaw) = FootAt(at, side); return Feet.Standing(p, yaw, 0); }
        return at.Stance ?? new(Foot(0), Foot(1), Rests(at));
    }

    /// <summary>From standing into a stand of its own, or back: the weight goes over the foot that stays, then the other one is lifted.</summary>
    public FigureLegs Stands(double start, FigureSpot here, FigureStance? to, double? seconds)
    {
        var ends = here with { Stance = to };
        FigureStance a = Plain(here), b = Plain(ends);
        double takes = seconds ?? 0.95 * Pace, end = start + takes, lift = 0.05 * Legs;
        bool down = to is null;
        // Over an edge a foot goes up first and then ahead, and back the same way: as much as it takes to stay clear of it.
        double late = 0;
        if ((to ?? here.Stance)?.Over is { } over)
        {
            bool Hits(FigureStep p, FigureStep q)
            {
                for (int k = 1; k < 24; k++)
                {
                    var f = Goes(p, q, k / 24.0);
                    var turned = SolidTurn.About(V3.Up, f.Yaw).After(SolidTurn.About(V3.Right, f.Pitch));
                    foreach (double y in new[] { _b.Foot.Heel, -_b.Foot.Ball, -_b.Foot.Tip })
                        foreach (double x in new[] { -0.03 * _b.Tall, 0.03 * _b.Tall })
                            if (f.Ankle + turned.Of(new V3(x, y, -_b.Foot.High) * _k) is var on && on.Z < over(on) - 0.001 * Legs) return true;
                }
                return false;
            }
            while (late < 0.55 && (Hits(a.L, b.L) || Hits(a.R, b.R))) late += 0.05;
            if (seconds is null) end = start + (takes *= 1 + 0.6 * late);
        }
        // A foot that is lifted waits until it bears nothing; when it comes back, it bears again as it stands.
        double Foot(double t) => Math.Clamp((t - start - (down ? 0 : 0.28 * takes)) / (0.72 * takes), 0, 1);
        double Body(double t) => FigureFeet.Soft(t - start - (down ? 0.2 * takes : 0), 0.8 * takes);
        FigureStep Goes(FigureStep p, FigureStep q, double w)
        {
            if ((p.Ankle - q.Ankle).Length < 1e-6 && p.Pitch == q.Pitch) return q;
            double first = FigureGesture.Ease5(Math.Min(1, w / (1 - late))), then = FigureGesture.Ease5(Math.Max(0, (w - late) / (1 - late))), u = FigureGesture.Ease5(w);
            bool rises = q.Ankle.Z > p.Ankle.Z;
            var now = FigureStep.Mixed(p, q with { Yaw = p.Yaw + SolidStage.Nearer(0, q.Yaw - p.Yaw) }, rises ? then : first);
            double under = Ground(now.Ankle) + Feet.Under(now.Pitch, now.Toes);
            V3 at = now.Ankle with { Z = p.Ankle.Z + (q.Ankle.Z - p.Ankle.Z) * (rises ? first : then) + lift * 4 * u * (1 - u) };
            return now with { Ankle = at with { Z = Math.Max(at.Z, under) } };
        }
        return new FigureLegs
        {
            Does = down ? "back" : "stance", Start = start, End = end, FootL = Array.Empty<FigurePlant>(), FootR = Array.Empty<FigurePlant>(), Ends = ends,
            Feet = t => (Goes(a.L, b.L, Foot(t)), Goes(a.R, b.R, Foot(t))), Body = t => FigureCarriage.Mixed(a.Body, b.Body, Body(t)),
        };
    }

    /// <summary>Out of the stand a recorded movement ended in: one foot stays where it is, the other steps beside it.</summary>
    public FigureLegs Settles(double start, FigureSpot here)
    {
        var from = here.Stance!;
        var feet = new[] { from.L, from.R };
        double Up_(FigureStep f) => f.Ankle.Z - Feet.Under(f.Pitch, f.Toes) - Ground(f.Ankle);
        // Where it stands when that foot stays: turned as the foot is, or as far as its body is turned.
        FigureSpot Beside(int side)
        {
            var f = feet[side];
            double yaw = here.Yaw + Math.Clamp(SolidStage.Nearer(0, f.Yaw - FigurePose.Sign(side) * Out - here.Yaw), -40, 40);
            var spot = new FigureSpot(V3.Zero, yaw);
            V3 on = Flat(f), at = (on - spot.Left * (FigurePose.Sign(side) * Wide)) with { Z = 0 };
            return spot with { At = at with { Z = Ground(at) } };
        }
        V3 Flat(FigureStep f) => (f.Ankle - Feet.Standing(V3.Zero, f.Yaw, Math.Min(f.Pitch, 60)).Ankle) with { Z = 0 };
        // The one that stands stays; of two that stand, the one beside which the other has less far to go.
        double Costs(int side) => 12 * Math.Max(0, Up_(feet[side]) - 0.01 * Legs) + ((FootAt(Beside(side), 1 - side).At - Flat(feet[1 - side])) with { Z = 0 }).Length + 0.002 * Legs * Math.Abs(SolidStage.Nearer(0, Beside(side).Yaw - here.Yaw));
        int stays = Costs(0) <= Costs(1) ? 0 : 1;
        var ends = Beside(stays);
        FigureStep Goal(int side) { var (at, yaw) = FootAt(ends, side); return Feet.Standing(at, yaw, 0); }
        FigureStep a = feet[1 - stays], b = Goal(1 - stays), rest = feet[stays], down = Goal(stays);
        double far = ((a.Ankle - b.Ankle) with { Z = 0 }).Length, takes = (0.42 + 0.5 * Math.Min(1, far / (0.4 * Legs))) * Pace, end = start + takes + 0.15 * Pace, lift = Math.Min(0.05 * Legs, 0.02 * Legs + 0.12 * far) * FigureFeet.Soft(far, 0.02 * Legs);
        V3 on = Flat(rest);
        double turns = SolidStage.Nearer(0, down.Yaw - rest.Yaw), first = Math.Min(rest.Pitch, 60);
        FigureStep Stays_(double u) => Feet.Standing(on with { Z = Ground(on) }, rest.Yaw + turns * u, first * (1 - u));
        FigureStep Goes(double u)
        {
            var now = FigureStep.Mixed(a, b with { Yaw = a.Yaw + SolidStage.Nearer(0, b.Yaw - a.Yaw) }, u);
            V3 at = now.Ankle + V3.Up * (lift * 4 * u * (1 - u));
            return now with { Ankle = at with { Z = Math.Max(at.Z, Ground(at) + Feet.Under(now.Pitch, now.Toes)) } };
        }
        (FigureStep, FigureStep) At(double t)
        {
            double u = FigureGesture.Ease5(Math.Clamp((t - start) / takes, 0, 1));
            FigureStep s = Stays_(FigureFeet.Soft(t - start, takes)), g = Goes(u);
            return stays == 0 ? (s, g) : (g, s);
        }
        FigureCarriage c = from.Body, d = Rests(ends);
        d = d with { Yaw = c.Yaw + SolidStage.Nearer(0, d.Yaw - c.Yaw) };
        return new FigureLegs { Does = "back", Start = start, End = end, FootL = Array.Empty<FigurePlant>(), FootR = Array.Empty<FigurePlant>(), Ends = ends, Feet = At, Body = t => FigureCarriage.Mixed(c, d, FigureFeet.Soft(t - start, end - start)) };
    }

    /// <summary>How a foot is that touches a place: with its sole on it, or with its toes at it.</summary>
    public FigureStep Touches(V3 at, double yaw, bool sole)
    {
        if (sole) return new FigureStep(at + V3.Up * Feet.High, yaw);
        const double pitch = 12;
        var turned = SolidTurn.About(V3.Up, yaw).After(SolidTurn.About(V3.Right, pitch));
        V3 ankle = at - turned.Of(new V3(0, -_b.Foot.Tip * _k, -Feet.High * 0.62));
        return new FigureStep(ankle with { Z = Math.Max(ankle.Z, Ground(at) + Feet.Under(pitch, 0)) }, yaw, pitch);
    }

    /// <summary>One foot goes to a place and stays there, the other bears the body.</summary>
    public FigureStance Lifted(FigureSpot here, int side, FigureStep foot, double leans = 0)
    {
        var stands = Plain(here with { Stance = null });
        double high = Math.Clamp((foot.Ankle.Z - here.At.Z - Feet.High) / (0.45 * Legs), 0, 1);
        var body = new FigureCarriage(here.At + here.Left * (-FigurePose.Sign(side) * Wide * 0.9), here.Yaw) { Bears = side == 0 ? (0, 1) : (1, 0), Low = 0.012 * Legs, List = FigurePose.Sign(side) * -2.5 * high, Tilt = -4 * high, Lean = -5 * high + leans, ArmL = side == 0 ? -6 : 8, ArmR = side == 0 ? 8 : -6 };
        return side == 0 ? new(foot, stands.R, body) : new(stands.L, foot, body);
    }

    /// <summary>The stand of a pose that bends its legs: the foot that is lower stays where it stands.</summary>
    public FigureStance Posed(FigureSpot here, FigurePose pose)
    {
        var turned = SolidTurn.About(V3.Up, here.Yaw);
        var stands = Plain(here with { Stance = null });
        var ankles = new V3[2];
        var feet = new (double Yaw, double Pitch, double Toes)[2];
        for (int s = 0; s < 2; s++)
        {
            var thigh = turned.After(pose[FigurePose.On(FigureBone.ThighL, s)]);
            var shin = thigh.After(pose[FigurePose.On(FigureBone.ShinL, s)]);
            var foot = shin.After(pose[FigurePose.On(FigureBone.FootL, s)]);
            ankles[s] = turned.Of(_b.LegAt(s) * _k) + thigh.Of(-V3.Up * (_b.Thigh * _k)) + shin.Of(-V3.Up * (_b.Shin * _k));
            V3 ahead = foot.Of(-V3.Away);
            feet[s] = (Math.Atan2(ahead.X, -ahead.Y) * 180 / Math.PI, Math.Clamp(-Math.Asin(Math.Clamp(ahead.Z, -1, 1)) * 180 / Math.PI, -40, 70), 0);
        }
        double Under_(int s) => ankles[s].Z - Feet.Under(feet[s].Pitch, 0);
        int down = Under_(0) <= Under_(1) ? 0 : 1;
        // Nearly as low as the other: it stands on both.
        bool both = Math.Abs(Under_(0) - Under_(1)) < 0.03 * Legs;
        V3 foot0 = down == 0 ? stands.L.Ankle : stands.R.Ankle, hips = foot0 - ankles[down] with { Z = 0 };
        double high = Ground(foot0) + Feet.High - ankles[down].Z;
        FigureStep Foot(int s)
        {
            V3 at = hips with { Z = high } + ankles[s];
            if (s == down || both) { V3 on = at with { Z = Ground(at) }; return new FigureStep(on + V3.Up * Feet.High, feet[s].Yaw); }
            return new FigureStep(at with { Z = Math.Max(at.Z, Ground(at) + Feet.Under(feet[s].Pitch, 0)) }, feet[s].Yaw, feet[s].Pitch);
        }
        return new(Foot(0), Foot(1), new FigureCarriage(hips with { Z = here.At.Z }, here.Yaw) { Low = Math.Max(0, here.At.Z + High - high), Bears = both ? (0.5, 0.5) : down == 0 ? (1, 0) : (0, 1) });
    }

    /// <summary>How its body is carried when it only stands or sits there.</summary>
    public FigureCarriage Rests(FigureSpot at) => at.Stance is { } own ? own.Body : new(at.At, at.Yaw) { Sits = ((at.Seat ?? 0) - at.At.Z, at.Seat is null ? 0 : 1), Lean = at.Seat is null ? 0 : 3, Goes = at.Seat is null ? 0 : 1, Bears = (0.5, 0.5) };
}
