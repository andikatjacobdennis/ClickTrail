namespace ClickTrail.Core.Video;

/// <summary>What is laid over the way the body is carried: a nod, a bow, a shrug. In degrees; several are added up.</summary>
internal readonly record struct FigureSway(double Bend = 0, double Side = 0, double Turn = 0, double Nod = 0, double Shake = 0, double Tilt = 0, double CollarL = 0, double CollarR = 0, double Hips = 0, double Low = 0)
{
    public static FigureSway operator +(FigureSway a, FigureSway b) => new(a.Bend + b.Bend, a.Side + b.Side, a.Turn + b.Turn, a.Nod + b.Nod, a.Shake + b.Shake, a.Tilt + b.Tilt, a.CollarL + b.CollarL, a.CollarR + b.CollarR, a.Hips + b.Hips, a.Low + b.Low);
    public static FigureSway operator *(FigureSway a, double k) => new(a.Bend * k, a.Side * k, a.Turn * k, a.Nod * k, a.Shake * k, a.Tilt * k, a.CollarL * k, a.CollarR * k, a.Hips * k, a.Low * k);
}

/// <summary>How the whole body helps a hand to a place: it bends that way, turns, goes down or stands on its toes.</summary>
internal readonly record struct FigureHelp(double Bend, double Toward, double Twist, double Low, double Rise)
{
    public static FigureHelp operator *(FigureHelp a, double k) => a with { Bend = a.Bend * k, Twist = a.Twist * k, Low = a.Low * k, Rise = a.Rise * k };
}

/// <summary>Where an arm is to be: its wrist, which way its elbow points, how the hand is turned and how the fingers are.</summary>
internal sealed class FigureArm
{
    public V3 Wrist { get; init; }
    /// <summary>Which way the elbow points; null: as it falls of itself.</summary>
    public V3? Elbow { get; init; }
    public SolidTurn? Hand { get; init; }
    /// <summary>Thumb, index, middle, ring and little finger.</summary>
    public IReadOnlyList<double> Curl { get; init; } = Loose;
    public double Spread { get; init; } = 0.15;
    /// <summary>An arm told by its joints, in place of all the others.</summary>
    public FigurePose? Joints { get; init; }
    /// <summary>Where the middle of its palm stays, when the hand cannot be turned as it is told: it holds on to something.</summary>
    public V3? Palm { get; init; }
    /// <summary>How far its palm is brought to its place: less than 1 while the hand is still on its way.</summary>
    public double Holds { get; init; } = 1;

    public static readonly double[] Loose = { 0.1, 0.16, 0.2, 0.24, 0.28 }, Flat = { -0.1, 0.02, 0.02, 0.03, 0.05 }, Fist = { 0.75, 0.96, 1, 1, 1 }, Points = { 0.7, 0, 0.92, 0.96, 1 }, Thumb = { -0.75, 0.95, 1, 1, 1 };
}

/// <summary>Something an arm does for a while: it goes there from how it hangs, stays, and goes back.</summary>
internal sealed class FigureGesture
{
    public required int Side { get; init; }
    public required string Does { get; init; }
    /// <summary>When it sets out, and how long it takes to be there.</summary>
    public required double From { get; init; }
    public double In { get; init; } = 0.4;
    /// <summary>When it goes back, and how long that takes.</summary>
    public double To { get; set; } = double.PositiveInfinity;
    public double Out { get; set; } = 0.45;
    public required Func<FigureMoment, double, FigureArm> Arm { get; init; }
    /// <summary>The whole body helps the hand to get there.</summary>
    public bool Helped { get; init; }

    public double Weight(double t)
    {
        double a = Math.Clamp((t - From) / Math.Max(1e-6, In), 0, 1), b = double.IsInfinity(To) ? 0 : Math.Clamp((t - To) / Math.Max(1e-6, Out), 0, 1);
        return Ease5(a) * (1 - Ease5(b));
    }

    /// <summary>It sets out softly and arrives softly, as hands do.</summary>
    internal static double Ease5(double u) => u * u * u * (10 + u * (6 * u - 15));
}

/// <summary>A figure at one moment, all worked out.</summary>
internal sealed class FigureMoment
{
    public required FigureActor Actor { get; init; }
    public required double T { get; init; }
    public required FigureCarriage Carried { get; init; }
    public FigureStep[] Feet { get; } = new FigureStep[2];
    public FigurePose Pose { get; set; } = new();
    public FigurePlaces Places { get; set; } = null!;
    public FigureFace Face { get; set; } = new();
    /// <summary>Where its shoulders are before the body helps a hand: from there a hand sets out, however the body bends then.</summary>
    public V3[] Unbent { get; } = new V3[2];
    /// <summary>How far a hand stays away from where it is to be, as a length.</summary>
    public double[] Missed { get; } = new double[2];
    /// <summary>How far each hand has gone to what it does (1: it is there).</summary>
    public double[] There { get; } = new double[2];
    /// <summary>How movements of its own file have the joints that are no bones, and the shapes of its meshes.</summary>
    public List<(Placing[] Joints, double Share)>? Moved { get; set; }
    public Dictionary<string, double>? Shapes { get; set; }
    /// <summary>Joints of its file that a pose turns besides.</summary>
    public Dictionary<int, SolidTurn>? Turned { get; set; }

    public double K => Actor.Scale;
    public FigureBones B => Actor.Bones;
    public double Yaw => Carried.Yaw;
    public double Arm => (B.Upper + B.Fore) * K;
    public V3 Shoulder(int side) => Places.Of(FigurePose.On(FigureBone.UpperArmL, side));
    /// <summary>How that is turned what an arm hangs on.</summary>
    public SolidTurn On(int side) => B.Has(FigurePose.On(FigureBone.ShoulderL, side)) ? Places.TurnOf(FigurePose.On(FigureBone.ShoulderL, side)) : Places.ChestTurn;
    /// <summary>A direction of the chest: out (away from its middle), ahead, up.</summary>
    public V3 Way(int side, double outward, double ahead, double up) => Places.ChestTurn.Of(FigureReach.Of(side, new(outward, ahead, up)));
    /// <summary>A place from the shoulder, in arm's lengths.</summary>
    public V3 From(int side, double outward, double ahead, double up) => Shoulder(side) + Way(side, outward, ahead, up) * Arm;
    /// <summary>The same in the directions of the body as it stands, however its chest is bent.</summary>
    public V3 Level(int side, double outward, double ahead, double up) => SolidTurn.About(V3.Up, Yaw).Of(FigureReach.Of(side, new(outward, ahead, up)));
    public SolidTurn Hand(int side, V3 fingers, V3 palm) => FigureReach.Hand(side, fingers, palm);
    /// <summary>Between its eyes.</summary>
    public V3 Eyes => B.Has(FigureBone.EyeL) && B.Has(FigureBone.EyeR) ? (Places.Of(FigureBone.EyeL) + Places.Of(FigureBone.EyeR)) / 2 : Places.On(FigureBone.Head, new V3(0, -0.3, 0.42) * (B.Crown * K));
    public V3 Chin => Places.On(FigureBone.Head, new V3(0, -0.36, -0.09) * (B.Crown * K));
}

/// <summary>Characters that are on one stage: what one does can depend on where the others are.</summary>
internal sealed class FigureCast
{
    /// <summary>How deep the question is that is worked out now: one asks where another is, who asks where the first one is.</summary>
    public int Deep { get; set; }
}

/// <summary>
/// A character over time. What its legs, arms, head and face do is a list of doings, each with its times; how it is at a
/// moment is worked out from them alone, so that every frame is the same however it is reached.
/// </summary>
internal sealed class FigureActor
{
    public string Name { get; }
    public SolidFigure Figure { get; }
    public FigureBones Bones => Figure.Bones;
    public double Scale { get; }
    public FigureGait Gait { get; }
    public FigureSpot First { get; }
    public double Tall => Bones.Tall * Scale;

    public List<FigureLegs> Legs { get; } = new();
    public FigureSpot Last => Legs.Count > 0 ? Legs[^1].Ends : First;
    public List<FigureGesture> Gestures { get; } = new();
    public List<(double From, double To, Func<double, FigureSway> Is)> Sways { get; } = new();
    /// <summary>What it looks at from when on; null: straight ahead.</summary>
    public List<(double At, double Takes, Func<double, V3>? Place)> Looks { get; } = new();
    public List<(double At, double Takes, FigureFace Face)> Feels { get; } = new();
    /// <summary>A mood that passes: how much of it there is at most.</summary>
    public List<(double From, double To, FigureFace Face, double Much)> Reacts { get; } = new();
    public List<(double At, double To, double Left, double Right)> Brows { get; } = new();
    /// <summary>An eye that is shut for a while: 0 left, 1 right, 2 both.</summary>
    public List<(double At, double To, int Eye)> Winks { get; } = new();
    /// <summary>The shapes of the mouth as it speaks.</summary>
    public List<(double At, string Shape)> Sounds { get; } = new();
    public List<(double At, double To, IReadOnlyDictionary<string, double> Mouth)> Mouths { get; } = new();
    /// <summary>When it speaks: then a smile is smaller.</summary>
    public List<(double From, double To)> Speaks { get; } = new();
    /// <summary>What it carries besides itself: how heavy that is, as a share of its own weight, and where.</summary>
    public List<(double From, double To, Func<double, (double Share, V3 At)> Is)> Loads { get; } = new();
    /// <summary>Its falls: from when on it falls and lies, until it sits up again.</summary>
    public List<FigureFall> Falls { get; } = new();
    /// <summary>When its tail wags, and how much.</summary>
    public List<(double From, double To, double Much)> Wags { get; } = new();
    /// <summary>Where all its joints are at a moment, before what hangs on them swings.</summary>
    public Placing[] Joints(double t)
    {
        if (Bones.Beast is { } beast) return beast.Joints(this, t);
        var now = At(t);
        return Bones.Joints(now.Places, now.Moved, now.Turned);
    }
    /// <summary>Recorded movements that the whole body takes up.</summary>
    public List<FigurePlay> Plays { get; } = new();
    /// <summary>When its wings are open and beat.</summary>
    public List<(double From, double To)> Flaps { get; } = new();
    /// <summary>Shapes of its face that are mixed in by hand, and how much of each from when on.</summary>
    public Dictionary<string, List<(double At, double Takes, double Much)>> Shaped { get; } = new(StringComparer.OrdinalIgnoreCase);

    private static double Much(List<(double At, double Takes, double Much)> all, double t)
    {
        double now = 0;
        foreach (var (at, takes, much) in all) if (t > at) now += (much - now) * FigureFeet.Soft(t - at, Math.Max(1e-6, takes));
        return now;
    }

    /// <summary>Joints of its file that are no bones of a person, and how poses turn them.</summary>
    public Dictionary<int, List<(double At, double Takes, SolidTurn To)>> Turns { get; } = new();

    private readonly double _seed;
    private readonly List<double> _blinks = new();
    private V3? _rests;

    public FigureActor(string name, SolidFigure figure, double scale, FigureSpot first, Func<V3, double>? ground = null)
    {
        (Name, Figure, Scale) = (name, figure, scale);
        Gait = new FigureGait(figure.Bones, scale) { Ground = ground ?? (_ => 0) };
        First = first with { At = first.At with { Z = Gait.Ground(first.At) } };
        // Each breathes and blinks in its own time.
        uint h = 2166136261;
        foreach (char c in name.ToLowerInvariant()) h = (h ^ c) * 16777619;
        _seed = h % 1000 / 1000.0;
        double at = 0.9 + 1.7 * _seed;
        while (at < 900) { _blinks.Add(at); h = h * 1664525 + 1013904223; at += 2.4 + 2.6 * ((h >> 12) % 1000) / 1000.0; }
    }

    // ------------------------------------------------------------------ the legs

    public FigureLegs? Going(double t) => Legs.LastOrDefault(l => l.Start <= t) is { } l && t < l.End ? l : null;

    /// <summary>Where it stands at a moment, or where what it is doing began.</summary>
    public FigureSpot SpotAt(double t) => Legs.LastOrDefault(l => l.End <= t) is { } l ? l.Ends : First;

    /// <summary>The place on the ground that goes along with it.</summary>
    public V3 Root(double t) => Carriage(t, new FigureStep[2]).At;

    private FigureCarriage Carriage(double t, FigureStep[] feet)
    {
        if (Going(t) is { Feet: { } own } goes) { (feet[0], feet[1]) = own(t); return goes.Body(t); }
        if (Going(t) is { } legs)
        {
            (feet[0], feet[1]) = (Gait.Feet.At(legs.FootL, t, legs.Lift, legs.Flies), Gait.Feet.At(legs.FootR, t, legs.Lift, legs.Flies));
            return legs.Body(t);
        }
        var spot = SpotAt(t);
        if (spot.Stance is { } stance) { (feet[0], feet[1]) = (stance.L, stance.R); return stance.Body; }
        for (int s = 0; s < 2; s++) { var (at, yaw) = Gait.FootAt(spot, s); feet[s] = Gait.Feet.Standing(at, yaw, 0); }
        return Gait.Rests(spot);
    }

    // ------------------------------------------------------------------ all of it

    /// <summary>Those that are on the stage together.</summary>
    public FigureCast Cast { get; init; } = new();
    private readonly (double T, int Deep, FigureMoment Now)[] _kept = new (double, int, FigureMoment)[12];
    private int _next;

    /// <summary>
    /// How it is at a moment. Two that look at each other need each other for that: the one that is asked in between looks
    /// ahead only, and a third time only the way its body is carried counts.
    /// </summary>
    public FigureMoment At(double t) { lock (Cast) return Kept(t, Math.Min(Cast.Deep, 3)); }

    /// <summary>How its body is carried at a moment, without what its arms and its head do: other things can depend on that.</summary>
    public FigureMoment Plain(double t) { lock (Cast) return Kept(t, 3); }

    private FigureMoment Kept(double t, int deep)
    {
        foreach (var k in _kept) if (k.Now is not null && k.T == t && k.Deep == deep) return k.Now;
        int before = Cast.Deep;
        Cast.Deep = deep + 1;
        try
        {
            var now = Work(t, true, deep);
            _kept[_next] = (t, deep, now);
            _next = (_next + 1) % _kept.Length;
            return now;
        }
        finally { Cast.Deep = before; }
    }

    /// <summary>What was worked out is not true any more: something was added.</summary>
    public void Forget() { lock (Cast) Array.Clear(_kept); }

    /// <summary>How the middle of its weight lies to its feet when it only stands.</summary>
    private V3 Rests
    {
        get
        {
            if (_rests is { } known) return known;
            var plain = new FigureActor("", Figure, Scale, new FigureSpot(V3.Zero, 0)) { _rests = V3.Zero };
            var now = plain.Work(0, false);
            V3 w = FigureReach.Weight(now.Places), feet = (now.Feet[0].Ankle + now.Feet[1].Ankle) / 2;
            return (_rests = new V3(0, w.Y - feet.Y, 0)).Value;
        }
    }

    private FigureMoment Work(double t, bool alive, int deep = 0)
    {
        var feet = new FigureStep[2];
        var c = Carriage(t, feet);
        var now = new FigureMoment { Actor = this, T = t, Carried = c };
        var sway = new FigureSway();
        foreach (var (from, to, way) in Sways) if (t > from && t < to) sway += way(t);
        double still = 1 - c.Goes, sits = c.Sits.Share;
        V3 idle = V3.Zero;
        if (alive)
        {
            double breath = Math.Sin(2 * Math.PI * (0.22 * t + _seed)), slow = Math.Sin(2 * Math.PI * (0.083 * t + 1.7 * _seed));
            sway += new FigureSway(Bend: -0.55 * breath, CollarL: 0.9 * breath, CollarR: 0.9 * breath, Nod: 0.4 * Math.Sin(2 * Math.PI * (0.13 * t + _seed * 3)), Shake: 0.6 * Math.Sin(2 * Math.PI * (0.071 * t + _seed * 5)), Side: -0.5 * slow * still);
            idle = SolidTurn.About(V3.Up, c.Yaw).Of(V3.Right) * (0.0035 * Gait.Legs * slow * still);
        }
        var active = deep > 2 ? new() : Gestures.Where(g => t > g.From && (double.IsInfinity(g.To) || t < g.To + g.Out)).ToList();

        // One recorded movement can go over into the next: they are laid over each other in the order in which they come.
        var plays = Plays.Where(p => t > p.From && t < p.To + p.Out).Select(p => (Is: p, Pose: p.Take.Pose(t - p.Start), Knees: p.Take.Knees(t - p.Start), Share: p.Share(t))).Where(p => p.Share > 0).ToList();
        double played = plays.Count == 0 ? 0 : plays.Max(p => p.Share);
        foreach (var (p, _, _, share) in plays)
            if (p.Take.Own && p.Take.Motion.Bones == Bones)
            {
                (now.Moved ??= new()).Add((p.Take.Joints(t - p.Start), share));
                foreach (var (shape, much) in p.Take.Shapes(t - p.Start)) (now.Shapes ??= new())[shape] = (now.Shapes.GetValueOrDefault(shape)) * (1 - share) + much * share;
            }
        foreach (var (joint, all) in Turns)
        {
            var turn = SolidTurn.None;
            foreach (var (at, takes, to) in all) if (t > at) turn = turn.To(to, FigureFeet.Soft(t - at, Math.Max(1e-6, takes)));
            if (turn.Degrees > 1e-6) (now.Turned ??= new())[joint] = turn;
        }
        now.Face = FaceAt(t);
        foreach (var (name, all) in Shaped)
            if (!FigureFace.Shapes.Contains(name, StringComparer.OrdinalIgnoreCase) && Much(all, t) is not 0 and var more) (now.Shapes ??= new())[name] = now.Shapes.GetValueOrDefault(name) + more;

        V3 shift = V3.Zero;
        int passes = deep > 2 || played >= 1 || Bones.Box is not null ? 1 : still > 0.001 ? active.Any(g => g.Helped) ? 4 : 3 : active.Any(g => g.Helped) ? 2 : 1;
        for (int pass = 0; pass < passes; pass++)
        {
            FigurePose Carried(FigureHelp help)
            {
                var p = Trunk(c, sway, idle + shift, feet, help, now.Feet);
                return p;
            }
            now.Pose = Carried(default);
            now.Places = Bones.Place(now.Pose, Scale);
            for (int s = 0; s < 2; s++) now.Unbent[s] = now.Shoulder(s);
            var hands = new List<(int Side, V3 Wrist, double Share)>();
            foreach (var g in active.Where(g => g.Helped))
                // On its way to and fro the body helps for where the hand is then, and not yet for where it goes.
                if (g.Weight(t) is > 0 and var w && g.Arm(now, t) is { Joints: null } arm) hands.Add((g.Side, FigureHands.Before(now, g.Side).Wrist.To(arm.Wrist, w), w));
            var help = Helps(now, Carried, hands, sits);
            if (help != default) { now.Pose = Carried(help); now.Places = Bones.Place(now.Pose, Scale); }
            foreach (var p in plays) now.Pose = FigurePose.Mixed(now.Pose, p.Pose, p.Share);
            Legs_(now, c, plays.Select(p => (p.Knees, p.Share)));
            now.Places = Bones.Place(now.Pose, Scale);
            Arms(now, c, sway, active, t, help, plays.Select(p => (p.Pose, p.Share)));
            Head(now, sway, deep > 1 ? double.NegativeInfinity : t, plays.Select(p => (p.Pose, p.Share)));
            now.Places = Bones.Place(now.Pose, Scale);
            if (pass + 1 < passes && still > 0.001 && _rests != V3.Zero | alive)
            {
                // Its weight is over its feet: what leans out to one side is held by the hips on the other.
                (double Share, V3 At)? load = null;
                if (deep < 3) foreach (var (from, to, what) in Loads) if (t > from && t < to) load = what(t);
                V3 feetAt = now.Feet[0].Ankle * c.Bears.L + now.Feet[1].Ankle * c.Bears.R, wanted = feetAt + SolidTurn.About(V3.Up, c.Yaw).Of(Rests) + idle, over = wanted - FigureReach.Weight(now.Places, load);
                shift += over with { Z = 0 } * (still * 1.04);
            }
        }
        foreach (var fall in Falls)
            if (fall.Share(t) is > 0 and var much)
            {
                now.Pose = FigurePose.Mixed(now.Pose, fall.Pose(t), much);
                // As it sits up, it lies on the ground with what is lowest of it, and nothing goes through.
                if (t > fall.Rises) fall.Rests(now.Pose, FigureFeet.Soft(much, 0.02) * FigureFeet.Soft(t - fall.Rises, 0.2));
            }
        Figure.Faces.Pose(now.Face, now.Pose);
        now.Places = Bones.Place(now.Pose, Scale);
        return now;
    }

    // ------------------------------------------------------------------ hips and spine

    private static SolidTurn Bent(double by, double toward)
    {
        double a = toward * Math.PI / 180;
        return by == 0 ? SolidTurn.None : SolidTurn.About(new V3(Math.Cos(a), Math.Sin(a), 0), by);
    }

    private FigurePose Trunk(FigureCarriage c, FigureSway sway, V3 shift, FigureStep[] feet, FigureHelp help, FigureStep[] put)
    {
        var p = new FigurePose();
        if (Bones.Box is not null)
        {
            // What is no person goes as a whole: it turns, and hops a little with each step.
            (put[0], put[1]) = (feet[0], feet[1]);
            p[FigureBone.Hips] = SolidTurn.About(V3.Up, c.Yaw);
            p.Hips = c.At with { Z = Gait.High + feet.Average(f => f.Ankle.Z - Gait.Feet.High) };
            return p;
        }
        double sits = c.Sits.Share, down = 1 - sits;
        p[FigureBone.Hips] = SolidTurn.About(V3.Up, c.Yaw + c.HipYaw).After(Bent(help.Bend * 0.38 * down, help.Toward)).After(SolidTurn.About(V3.Away, c.List)).After(SolidTurn.About(V3.Right, c.Tilt + sway.Hips)).Unit;
        p[FigureBone.Spine] = Bent(help.Bend * (0.62 + 0.38 * sits), help.Toward - 0).After(SolidTurn.About(V3.Up, c.Twist + sway.Turn + help.Twist)).After(SolidTurn.About(V3.Away, -0.9 * c.List + sway.Side)).After(SolidTurn.About(V3.Right, c.Lean + sway.Bend)).Unit;
        for (int s = 0; s < 2; s++)
        {
            put[s] = help.Rise > 1e-6 && down > 0.5 && feet[s].Pitch < 1 ? Raised(feet[s], help.Rise) : feet[s];
            if (s == 0 ? sway.CollarL != 0 : sway.CollarR != 0) p[FigurePose.On(FigureBone.ShoulderL, s)] = SolidTurn.About(V3.Away, -FigurePose.Sign(s) * (s == 0 ? sway.CollarL : sway.CollarR));
        }
        p.Hips = Hips(p[FigureBone.Hips], c, c.At + shift, c.Low + help.Low + sway.Low, put);
        return p;
    }

    /// <summary>The heel is lifted by standing on the toes.</summary>
    private FigureStep Raised(FigureStep flat, double by)
    {
        double ball = Bones.Foot.Ball * Scale;
        V3 at = flat.Ankle with { Z = flat.Ankle.Z - Gait.Feet.High };
        // Up to about 50 degrees, ever more slowly.
        const double most = 52;
        return Gait.Feet.Standing(at, flat.Yaw, most * (1 - Math.Exp(-by / Math.Max(1e-6, ball) * (180 / Math.PI) / most)));
    }

    /// <summary>How high the hips are: as high as both legs let them be.</summary>
    private V3 Hips(SolidTurn turned, FigureCarriage c, V3 over, double low, FigureStep[] feet)
    {
        double most = Bones.Leg * Scale * FigureReach.Straight, z = over.Z + Gait.High - low, soft = (0.0012 + 0.011 * c.Goes) * Gait.Legs;
        z += Math.Max(0, Math.Min(feet[0].Ankle.Z, feet[1].Ankle.Z) - over.Z - Gait.Feet.High) * (1 - c.Goes) * FigureFeet.Soft(Math.Max(feet[0].Pitch, feet[1].Pitch), 2);
        for (int s = 0; s < 2; s++)
        {
            V3 joint = turned.Of(Bones.LegAt(s) * Scale), d = feet[s].Ankle - (over with { Z = 0 }) - joint;
            double flat = d.X * d.X + d.Y * d.Y, high = feet[s].Ankle.Z + Math.Sqrt(Math.Max(0, most * most - flat)) - joint.Z;
            double gap = z - high;
            z = (z + high - Math.Sqrt(gap * gap + soft * soft)) / 2;
        }
        if (c.Sits.Share > 0) z += (over.Z + c.Sits.High - z) * c.Sits.Share;
        return over with { Z = z };
    }

    private void Legs_(FigureMoment now, FigureCarriage c, IEnumerable<((V3 L, V3 R) Knees, double Share)> plays)
    {
        var hips = now.Pose[FigureBone.Hips];
        for (int s = 0; s < 2; s++)
        {
            V3 joint = now.Pose.Hips + hips.Of(Bones.LegAt(s) * Scale);
            // A knee points where its foot does, and a little where the hips do.
            double yaw = now.Feet[s].Yaw + SolidStage.Nearer(0, c.Yaw - now.Feet[s].Yaw) * 0.45 + FigurePose.Sign(s) * (s == 0 ? c.Knees.L : c.Knees.R);
            V3 ahead = SolidTurn.About(V3.Up, yaw).Of(-V3.Away), d = (now.Feet[s].Ankle - joint).Unit;
            // Where the leg lies level (it sits on the ground), the knee goes up.
            V3 knee = ahead + V3.Up * (1.2 * Math.Max(0, d.Dot(ahead)));
            foreach (var (knees, share) in plays) knee = knee * (1 - share) + (s == 0 ? knees.L : knees.R) * share;
            FigureReach.Leg(Bones, Scale, now.Pose, s, joint, hips, now.Feet[s], knee);
        }
    }

    /// <summary>How the body helps for its wrists to get to their places: only as much as is needed, and for two hands in the middle between them.</summary>
    private FigureHelp Helps(FigureMoment now, Func<FigureHelp, FigurePose> carried, List<(int Side, V3 Wrist, double Share)> hands, double sits)
    {
        // It begins to help before the arm is stretched out, so that it never sets in at once.
        double reach = now.Arm * Reach;
        if (hands.All(h => (h.Wrist - now.Shoulder(h.Side)).Length <= Eases * reach)) return default;
        double all = hands.Sum(h => h.Share), sign = hands.Sum(h => FigurePose.Sign(h.Side) * h.Share) / all;
        V3 wrist = hands.Aggregate(V3.Zero, (sum, h) => sum + h.Wrist * (h.Share / all)), d = SolidTurn.About(V3.Up, -now.Yaw).Of(wrist - now.Places.Of(FigureBone.Hips));
        double tall = Tall, toward = Math.Atan2(d.X, -d.Y) * 180 / Math.PI, high = wrist.Z - now.Carried.At.Z;
        double low = (1 - FigureFeet.Soft(high - 0.10 * tall, 0.42 * tall)) * (1 - sits), ahead = Math.Cos(toward * Math.PI / 180);
        // To what is over its shoulders it stretches: a bend would only take it further away.
        V3 shoulders = hands.Aggregate(V3.Zero, (sum, h) => sum + now.Shoulder(h.Side) * (h.Share / all)), climbs = wrist - shoulders;
        double steep = Math.Atan2(climbs.Z, Math.Sqrt(climbs.X * climbs.X + climbs.Y * climbs.Y)) * 180 / Math.PI, up = Math.Max(FigureFeet.Soft(high - 0.98 * tall, 0.16 * tall), FigureFeet.Soft(steep - 12, 40)) * (1 - sits);
        double bend = (ahead > 0 ? 26 + 46 * ahead : 26 + 8 * ahead) * (1 - 0.88 * up);
        // The shoulder that reaches comes forward.
        double twist = Math.Clamp(toward * 0.3, -24, 24) - sign * 16 * Math.Max(0, ahead);
        var way = new FigureHelp(bend, toward, twist, low * 0.40 * Gait.Legs, up * 0.10 * Gait.Legs);
        double most = 0;
        foreach (var (side, to, share) in hands)
        {
            double Far(double u) => (to - Bones.At(carried(way * u), Scale, FigurePose.On(FigureBone.UpperArmL, side))).Length;
            double wanted = Eased(Far(0), reach);
            double Misses(double u) => Far(u) - wanted;
            if (Misses(0) <= 1e-9 * reach) continue;
            double a = 0, b = Most;
            if (Misses(Most) > 0)
            {
                // Too far even so: as near as it comes, and no further than that.
                double low_ = 0, high_ = Most;
                for (int k = 0; k < 22; k++) { double p = low_ + (high_ - low_) * 0.382, q = low_ + (high_ - low_) * 0.618; if (Misses(p) <= Misses(q)) high_ = q; else low_ = p; }
                b = (low_ + high_) / 2;
            }
            if (Misses(b) <= 0) for (int k = 0; k < 20; k++) { double m = (a + b) / 2; if (Misses(m) > 0) a = m; else b = m; }
            // The nearer it is to all it can do, the less it gives: the arm does the rest.
            most = Math.Max(most, b <= 0.7 ? b : 0.7 + 0.3 * (1 - Math.Exp(-(b - 0.7) / 0.3)));
        }
        return way * most;
    }

    private const double Most = 1.6;

    /// <summary>How far an arm is stretched at most while the body helps it, and from where on the body does.</summary>
    private const double Reach = 0.975, Eases = 0.86;

    /// <summary>How far away a hand is from its shoulder once the body has helped: never more than its reach.</summary>
    private static double Eased(double far, double reach) => far <= Eases * reach ? far : reach * (Eases + (1 - Eases) * (1 - Math.Exp(-(far / reach - Eases) / (1 - Eases))));

    // ------------------------------------------------------------------ arms

    private void Arms(FigureMoment now, FigureCarriage c, FigureSway sway, List<FigureGesture> active, double t, FigureHelp help, IEnumerable<(FigurePose Pose, double Share)> plays)
    {
        double leans = c.Tilt + c.Lean + sway.Bend + sway.Hips + help.Bend * Math.Cos(help.Toward * Math.PI / 180);
        for (int s = 0; s < 2; s++)
        {
            FigureBone upper = FigurePose.On(FigureBone.UpperArmL, s), fore = FigurePose.On(FigureBone.ForearmL, s);
            double swings = s == 0 ? c.ArmL : c.ArmR, forward = 3 + swings + 0.85 * leans, outward = 7 + 0.05 * Math.Abs(swings) + 5 * c.Runs;
            now.Pose[upper] = FigureLimits.Turned(upper, forward, outward, 6);
            // The arm in front is bent more than the one behind.
            now.Pose[fore] = SolidTurn.About(V3.Right, -(13 + c.Elbow + 0.28 * Math.Max(0, swings)));
            now.Pose.Twist[s] = -14 + 14 * c.Runs;
            now.Pose.Spread[s] = 0.1;
            for (int f = 0; f < 5; f++) now.Pose.Curl[s * 5 + f] = FigureArm.Loose[f] + c.Runs * (FigureArm.Fist[f] * 0.75 - FigureArm.Loose[f]);
            if (c.Sits.Share > 0.01) Put(now, s, Lap(now, s), c.Sits.Share * FigureFeet.Soft(c.Sits.Share, 1));
            foreach (var (pose, share) in plays) now.Pose.GoArm(s, pose, share);
        }
        foreach (var g in active)
        {
            double w = g.Weight(t);
            if (w <= 0) continue;
            now.Missed[g.Side] = Put(now, g.Side, g.Arm(now, t), w);
            now.There[g.Side] = w;
        }
    }

    /// <summary>Its hand rests on its thigh.</summary>
    private static FigureArm Lap(FigureMoment now, int side)
    {
        V3 hip = now.Places.Of(FigurePose.On(FigureBone.ThighL, side)), knee = now.Places.Of(FigurePose.On(FigureBone.ShinL, side)), along = (knee - hip).Unit, up = (V3.Up - along * along.Z).Unit;
        if (up.Length < 0.5) up = now.Level(side, 0, 1, 0);
        V3 fingers = (along + now.Level(side, -0.18, 0, 0) - up * 0.10).Unit, wrist = hip.To(knee, 0.58) + up * (0.054 * now.Actor.Gait.Legs) + now.Level(side, 0.012, 0, 0) * now.Actor.Gait.Legs;
        return new FigureArm { Wrist = wrist, Elbow = now.Level(side, 0.8, -0.8, 0), Hand = now.Hand(side, fingers, -up), Curl = new[] { 0.05, 0.12, 0.13, 0.15, 0.18 }, Spread = 0.1 };
    }

    /// <summary>An arm goes a part of its way to where it is to be; how far its wrist stays away from there.</summary>
    private double Put(FigureMoment now, int side, FigureArm arm, double share)
    {
        double missed = 0;
        var goal = arm.Joints;
        if (goal is null)
        {
            goal = new FigurePose();
            FigureBone collar = FigurePose.On(FigureBone.ShoulderL, side), upper = FigurePose.On(FigureBone.UpperArmL, side);
            V3 shoulder = now.Shoulder(side);
            SolidTurn on = now.On(side), lifted = now.Pose[collar];
            V3 wrist = arm.Wrist;
            if (share < 1 && (wrist - shoulder).Length is > 1e-6 and var far) wrist = shoulder + (wrist - shoulder) * ((Eased(far, Reach * now.Arm) * (1 - share) + far * share) / far);
            missed = FigureReach.Arm(Bones, Scale, goal, side, shoulder, on, wrist, arm.Elbow ?? FigureReach.Elbow(side, shoulder, wrist, now.Places.ChestTurn), arm.Hand);
            if (arm.Palm is { } palm)
            {
                V3 told = wrist;
                for (int k = 0; k < 4; k++)
                {
                    var hand = on.After(goal[upper]).After(goal[FigurePose.On(FigureBone.ForearmL, side)]).After(SolidTurn.About(V3.Up, FigurePose.Sign(side) * goal.Twist[side])).After(goal[FigurePose.On(FigureBone.HandL, side)]);
                    V3 off = palm - (wrist + hand.Of(Bones.PalmAt(side) * Scale));
                    if (off.Length < 1e-4 * Tall) break;
                    wrist += off;
                    missed = FigureReach.Arm(Bones, Scale, goal, side, shoulder, on, wrist, arm.Elbow ?? FigureReach.Elbow(side, shoulder, wrist, now.Places.ChestTurn), arm.Hand);
                }
                if (arm.Holds < 1)
                {
                    wrist = told.To(wrist, arm.Holds);
                    missed = FigureReach.Arm(Bones, Scale, goal, side, shoulder, on, wrist, arm.Elbow ?? FigureReach.Elbow(side, shoulder, wrist, now.Places.ChestTurn), arm.Hand);
                }
            }
            if (Bones.Has(collar))
            {
                // Over the height of the shoulder the collar bone takes a part of the way, as it does in people.
                V3 way = now.Places.ChestTurn.Back.Of(on.After(goal[upper]).Of(-V3.Up));
                double high = Math.Acos(Math.Clamp(-way.Z, -1, 1)) * 180 / Math.PI, lifts = 0.27 * Math.Max(0, high - 48) * FigureFeet.Soft(high - 48, 30), ahead = 9 * Math.Clamp(-way.Y - 0.4, 0, 0.6) - 14 * Math.Clamp(way.Y - 0.2, 0, 0.6);
                if (lifts > 0.01 || Math.Abs(ahead) > 0.01)
                {
                    lifted = SolidTurn.About(V3.Up, -FigurePose.Sign(side) * ahead).After(SolidTurn.About(V3.Away, -FigurePose.Sign(side) * lifts)).After(lifted).Unit;
                    V3 at = now.Places.Of(collar);
                    on = now.Places.ChestTurn.After(lifted).Unit;
                    shoulder = at + on.Of(Bones.Movers[Bones.Number(upper)].Offset * Scale);
                    missed = FigureReach.Arm(Bones, Scale, goal, side, shoulder, on, wrist, arm.Elbow ?? FigureReach.Elbow(side, shoulder, wrist, now.Places.ChestTurn), arm.Hand);
                }
            }
            goal[collar] = lifted;
            goal.Spread[side] = arm.Spread;
            for (int f = 0; f < 5; f++) goal.Curl[side * 5 + f] = arm.Curl[f];
        }
        now.Pose.GoArm(side, goal, share);
        return missed;
    }

    // ------------------------------------------------------------------ head and eyes

    private static V3 Turned(V3 a, V3 b, double share)
    {
        if (share <= 0) return a;
        if (share >= 1) return b;
        double far = a.Length + (b.Length - a.Length) * share;
        return SolidTurn.None.To(SolidTurn.Between(a, b), share).Of(a.Unit) * far;
    }

    /// <summary>
    /// How much of its side counts of the way to what is looked at. Behind itself it cannot look, and what is right over the head
    /// or under the chin has no side: there the head stays straight, so that it never jumps from one side to the other.
    /// </summary>
    private static double Sided(V3 d)
    {
        double behind = Math.Abs(Math.Atan2(d.X, -d.Y)) * 180 / Math.PI;
        return (behind <= 90 ? 1 : 1 - (behind - 90) / 90) * FigureFeet.Soft(Math.Sqrt(d.X * d.X + d.Y * d.Y), 0.5);
    }

    private void Head(FigureMoment now, FigureSway sway, double t, IEnumerable<(FigurePose Pose, double Share)> plays)
    {
        V3 eyes = now.Eyes, ahead = now.Level(0, 0, 1, 0) * (Tall * 6), head = ahead, sees = ahead;
        double looks = 0;
        foreach (var (at, takes, place) in Looks)
        {
            if (t < at) break;
            V3 to = place is null ? ahead : place(t) - eyes;
            // The eyes are there first, the head comes after them.
            head = Turned(head, to, FigureFeet.Soft(t - at, takes));
            sees = Turned(sees, to, FigureFeet.Soft(t - at, takes * 0.45));
            looks += ((place is null ? 0 : 1) - looks) * FigureFeet.Soft(t - at, takes);
        }
        var chest = now.Places.ChestTurn;
        V3 d = chest.Back.Of(head).Unit;
        double yaw = Math.Atan2(d.X, -d.Y) * 180 / Math.PI, up = Math.Asin(Math.Clamp(d.Z, -1, 1)) * 180 / Math.PI;
        yaw = Math.Clamp(yaw * 0.78, -66, 66) * Sided(d);
        up = Math.Clamp(up * 0.8, -46, 40);
        var whole = SolidTurn.About(V3.Up, yaw + sway.Shake).After(SolidTurn.About(V3.Right, -up + sway.Nod)).After(SolidTurn.About(V3.Away, sway.Tilt));
        now.Pose[FigureBone.Neck] = SolidTurn.None.To(whole, 0.42);
        now.Pose[FigureBone.Head] = now.Pose[FigureBone.Neck].Back.After(whole).Unit;
        // In a recorded movement the head does what it did there, but for what it is told to look at; a nod comes on top.
        var nods = SolidTurn.About(V3.Up, sway.Shake).After(SolidTurn.About(V3.Right, sway.Nod)).After(SolidTurn.About(V3.Away, sway.Tilt));
        double its = 0;
        foreach (var (pose, taken) in plays)
        {
            double much = taken * (1 - looks);
            now.Pose[FigureBone.Neck] = now.Pose[FigureBone.Neck].To(pose[FigureBone.Neck], much);
            now.Pose[FigureBone.Head] = now.Pose[FigureBone.Head].To(pose[FigureBone.Head].After(nods), much);
            its += (1 - its) * much;
        }
        // What the head leaves over, the eyes do: both look at the same point.
        var turned = chest.After(now.Pose[FigureBone.Neck]).After(now.Pose[FigureBone.Head]);
        V3 seen = eyes + sees;
        (double, double) Eye(FigureBone eye)
        {
            // From where the eye is once the head has turned: to what is near that makes a difference.
            V3 from = Bones.Has(eye) ? Bones.At(now.Pose, Scale, eye) : eyes, e = turned.Back.Of(seen - from).Unit;
            double aside = Math.Atan2(e.X, -e.Y) * 180 / Math.PI, high = Math.Asin(Math.Clamp(e.Z, -1, 1)) * 180 / Math.PI;
            return (Math.Clamp(aside, -FigureFaces.Aside, FigureFaces.Aside) * Sided(e) * (1 - its), Math.Clamp(high, -FigureFaces.Upward, FigureFaces.Upward) * (1 - its));
        }
        (now.Face.LookL, now.Face.LookR) = (Eye(FigureBone.EyeL), Eye(FigureBone.EyeR));
    }

    // ------------------------------------------------------------------ the face

    /// <summary>How far the lids are closed by blinking.</summary>
    public double Blink(double t)
    {
        double most = 0;
        void Shut(double at) { double a = t - at; if (a > 0 && a < 0.24) most = Math.Max(most, a < 0.08 ? FigureFeet.Soft(a, 0.08) : a < 0.11 ? 1 : 1 - FigureFeet.Soft(a - 0.11, 0.13)); }
        int low = 0, high = _blinks.Count;
        while (low < high) { int mid = (low + high) / 2; if (_blinks[mid] < t - 0.3) low = mid + 1; else high = mid; }
        if (low < _blinks.Count) Shut(_blinks[low]);
        return most;
    }

    private FigureFace FaceAt(double t)
    {
        var made = new FigureFace();
        IReadOnlyDictionary<string, double> mouth = new Dictionary<string, double> { ["smile"] = 0.32 };
        void Goes(FigureFace face, double w)
        {
            (made.BrowL, made.BrowR, made.BrowTilt) = (made.BrowL + (face.BrowL - made.BrowL) * w, made.BrowR + (face.BrowR - made.BrowR) * w, made.BrowTilt + (face.BrowTilt - made.BrowTilt) * w);
            (made.EyeL, made.EyeR) = (made.EyeL + (face.EyeL - made.EyeL) * w, made.EyeR + (face.EyeR - made.EyeR) * w);
            mouth = FigureFace.Mixed(mouth, face.Mouth, w);
        }
        foreach (var (at, takes, face) in Feels)
        {
            if (t < at) break;
            Goes(face, FigureFeet.Soft(t - at, Math.Max(1e-6, takes)));
        }
        foreach (var (at, to, face, much) in Reacts)
            if (much * FigureFeet.Soft(t - at, 0.25) * (1 - FigureFeet.Soft(t - to, 0.4)) is > 0 and var some) Goes(face, some);
        foreach (var (at, to, left, right) in Brows)
        {
            double w = FigureFeet.Soft(t - at, 0.2) * (1 - FigureFeet.Soft(t - to, 0.3));
            if (w > 0) (made.BrowL, made.BrowR) = (made.BrowL + (left - made.BrowL) * w, made.BrowR + (right - made.BrowR) * w);
        }
        // While it speaks, the voice moves the mouth and a smile only colours it.
        double speaks = 0;
        foreach (var (from, to) in Speaks) speaks = Math.Max(speaks, FigureFeet.Soft(t - from + 0.12, 0.15) * (1 - FigureFeet.Soft(t - to, 0.3)));
        if (speaks > 0)
        {
            IReadOnlyDictionary<string, double> said = new Dictionary<string, double>();
            // The lips are ready a little before the sound.
            const double early = 0.05, soft = 0.085;
            int k = Sounds.FindLastIndex(x => x.At - early <= t);
            for (int i = Math.Max(0, k - 5); i <= k; i++) said = FigureFace.Mixed(said, FigureFace.Sound(Sounds[i].Shape), i == Math.Max(0, k - 5) ? 1 : FigureFeet.Soft(t - Sounds[i].At + early, soft));
            var feels = mouth.ToDictionary(m => m.Key, m => m.Value * (1 - speaks) + m.Value * speaks * (m.Key is "smile" or "sad" ? 0.55 : 0.1));
            mouth = FigureFace.Mixed(feels, new Dictionary<string, double>(), 0);
            foreach (var (name, much) in said) ((Dictionary<string, double>)mouth)[name] = Math.Min(1, mouth.GetValueOrDefault(name) + much * speaks);
        }
        foreach (var (at, to, shape) in Mouths)
        {
            double w = FigureFeet.Soft(t - at, 0.12) * (1 - FigureFeet.Soft(t - to, 0.2));
            if (w > 0) mouth = FigureFace.Mixed(mouth, shape, w);
        }
        foreach (var (name, much) in mouth) made.Mouth[name] = much;
        foreach (var (name, all) in Shaped)
            if (FigureFace.Shapes.Contains(name, StringComparer.OrdinalIgnoreCase) && Much(all, t) is not 0 and var more) made.Mouth[name] = Math.Clamp(made.Mouth.GetValueOrDefault(name) + more, 0, 1);
        double shut = Blink(t);
        (made.EyeL, made.EyeR) = (made.EyeL * (1 - shut), made.EyeR * (1 - shut));
        foreach (var (at, to, eye) in Winks)
        {
            double w = FigureFeet.Soft(t - at, 0.1) * (1 - FigureFeet.Soft(t - to, 0.14));
            if (eye != 1) made.EyeL *= 1 - w;
            if (eye != 0) made.EyeR *= 1 - w;
            if (eye < 2 && w > 0) { made.Mouth["smile"] = Math.Min(1, made.Mouth.GetValueOrDefault("smile") + 0.25 * w); if (eye == 0) made.BrowL -= 0.35 * w; else made.BrowR -= 0.35 * w; }
        }
        return made;
    }
}

/// <summary>A recorded movement that the whole body takes up for a while.</summary>
internal sealed class FigurePlay
{
    public required FigureTake Take { get; init; }
    /// <summary>When it begins to take it up, when the movement itself begins, and when it ends.</summary>
    public required double From { get; init; }
    public required double Start { get; init; }
    public required double To { get; init; }
    public required double In { get; init; }
    public double Out { get; init; } = 0.55;

    /// <summary>How far it has taken it up.</summary>
    public double Share(double t) => FigureFeet.Soft(t - From, In) * (1 - FigureFeet.Soft(t - To, Out));
}
