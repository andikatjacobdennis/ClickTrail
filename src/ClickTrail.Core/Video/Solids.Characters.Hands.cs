using System.Runtime.CompilerServices;

namespace ClickTrail.Core.Video;

/// <summary>
/// How a thing is held: with one hand round it, or between two. The hands lie on it from both sides of the body, their fingers
/// closed as far as the thing lets them.
/// </summary>
internal sealed class FigureGrip
{
    private readonly FigureBones _b;
    private readonly double _k, _s;
    public bool Both { get; }
    /// <summary>Half of the thing: across, ahead and up, as the body has it in front of itself.</summary>
    public V3 Half { get; }
    public bool Ball { get; }
    /// <summary>It is round when it is seen from above.</summary>
    public bool Round { get; }
    /// <summary>How the fingers of each hand lie on it.</summary>
    public double[][] Curls { get; } = new double[2][];

    /// <summary>The widest thing one hand goes round, and the widest one two hands carry, for a person of 1.73.</summary>
    public const double One = 0.115, Two = 0.74;

    /// <param name="scale">How many times larger the figure is in the scene than it was made.</param>
    public FigureGrip(FigureBones bones, double scale, V3 half, bool ball, bool round, bool both)
    {
        (_b, _k, Half, Ball, Round, Both) = (bones, scale, half, ball, round, both);
        _s = bones.Tall * scale / 1.73;
        for (int s = 0; s < 2; s++) Curls[s] = Closed(s);
    }

    private static V3 Way(int side, double yaw, double outward, double ahead, double up) => SolidTurn.About(V3.Up, yaw).Of(FigureReach.Of(side, new(outward, ahead, up)));

    /// <summary>Where a wrist is, and how its hand is turned, when it holds the thing whose middle is there.</summary>
    public (V3 Wrist, SolidTurn Hand) On(int side, V3 middle, double yaw)
    {
        V3 W(double o, double a, double u) => Way(side, yaw, o, a, u);
        // A low thing is held at its upper part: the hand must not go into what it stands on.
        double low = 0.047 * _s, up = Both ? Math.Max(-0.42 * Half.Z, low - Half.Z) : Math.Max(0, low - Half.Z), skin = 0.004 * _s;
        var hand = Both ? FigureReach.Hand(side, W(-0.04, 1, -0.10), W(-1, -0.04, 0)) : FigureReach.Hand(side, W(Round || Ball ? -0.30 : 0, 1, 0.02), W(-1, Round || Ball ? -0.30 : 0, 0));
        // A thing with corners is held at its near end: the fingers lie along its side, and the thumb comes behind it.
        V3 palm = middle + W(1, 0, 0) * (Half.X + skin) + W(0, 1, 0) * (Both ? -0.22 * Half.Y : Round || Ball ? 0 : -Math.Max(0, Half.Y - 0.012 * _s)) + V3.Up * up;
        return (palm - hand.Of(_b.PalmAt(side) * _k), hand);
    }

    /// <summary>How far a place is outside of the thing; less than 0: inside.</summary>
    private double Outside(V3 p)
    {
        if (Ball) return p.Length - Half.X;
        if (Round) { double r = Math.Sqrt(p.X * p.X + p.Y * p.Y) - Half.X, z = Math.Abs(p.Z) - Half.Z; return Math.Min(Math.Max(r, z), 0) + Math.Sqrt(Math.Max(r, 0) * Math.Max(r, 0) + Math.Max(z, 0) * Math.Max(z, 0)); }
        double a = Math.Abs(p.X) - Half.X, b = Math.Abs(p.Y) - Half.Y, c = Math.Abs(p.Z) - Half.Z;
        return Math.Min(Math.Max(a, Math.Max(b, c)), 0) + new V3(Math.Max(a, 0), Math.Max(b, 0), Math.Max(c, 0)).Length;
    }

    /// <summary>Each finger closes until it lies on the thing.</summary>
    private double[] Closed(int side)
    {
        var made = new double[5];
        var table = Fingers(_b, side);
        var (wrist, hand) = On(side, V3.Zero, 0);
        double thick = 0.0088 * _s;
        for (int f = 0; f < 5; f++)
        {
            double Free(int step)
            {
                var chain = table[f][step];
                double least = double.MaxValue;
                for (int k = 0; k + 1 < chain.Count; k++) for (int i = 1; i <= 4; i++) least = Math.Min(least, Outside(wrist + hand.Of(chain[k].To(chain[k + 1], i / 4.0) * _k)) - thick);
                return least;
            }
            int at = 0;
            // The first way it lies free of it, and from there as far as it goes.
            while (at < Steps && table[f].Count > 0 && Free(at) < 0) at++;
            if (table[f].Count == 0 || at == Steps) { made[f] = f == 0 ? -0.4 : 0.03; continue; }
            if (at > 0) { made[f] = Curl(f, 0); continue; }
            while (at < Steps && Free(at + 1) >= 0) at++;
            made[f] = Math.Min(Curl(f, at), f == 0 ? 0.9 : 1);
        }
        return made;
    }

    private const int Steps = 40;
    private static double Curl(int finger, int step) => finger == 0 ? -0.7 + 1.6 * step / Steps : step / (double)Steps;
    private static readonly ConditionalWeakTable<FigureBones, List<List<V3>>[][]> Known = new();

    /// <summary>For each finger where its joints are, seen from the wrist, the more it is closed.</summary>
    private static List<List<V3>>[] Fingers(FigureBones b, int side) => Known.GetValue(b, _ => Enumerable.Range(0, 2).Select(s =>
    {
        var made = Enumerable.Range(0, 5).Select(_ => new List<List<V3>>()).ToArray();
        var bone = FigurePose.On(FigureBone.HandL, s);
        for (int step = 0; step <= Steps; step++)
        {
            var pose = new FigurePose();
            for (int f = 0; f < 5; f++) pose.Curl[s * 5 + f] = Curl(f, step);
            var places = b.Place(pose, 1);
            V3 wrist = places.Of(bone);
            var back = places.TurnOf(bone).Back;
            for (int f = 0; f < 5; f++)
            {
                if (b.Tips[s * 5 + f] is null) continue;
                var chain = b.Movers.Select((m, k) => (m, k)).Where(x => x.m.Finger == f && x.m.Bone == bone).Select(x => back.Of(places.Places[x.k] - wrist)).ToList();
                chain.Add(back.Of(places.Tip(s, f) - wrist));
                made[f].Add(chain);
            }
        }
        return made;
    }).ToArray())[side];
}

/// <summary>Ways of a hand to a place and back.</summary>
internal static class FigureHands
{
    /// <summary>Where a hand is on its way: in front of the body, its elbow bent. From there it goes over the edge of a table, and not through it.</summary>
    public static FigureArm Before(FigureMoment now, int side) => new()
    {
        Wrist = now.Unbent[side] + now.Level(side, 0.10, 0.36, -0.60) * now.Arm, Elbow = now.Level(side, 0.45, -0.8, -0.7),
        Hand = now.Hand(side, now.Level(side, -0.16, 1, 0.05), now.Level(side, -0.8, 0.1, -0.6)), Curl = new[] { -0.15, 0.14, 0.17, 0.2, 0.24 }, Spread = 0.2,
    };

    /// <summary>An arm part of the way from one doing to another, straight through the air.</summary>
    public static FigureArm Mixed(FigureMoment now, int side, FigureArm a, FigureArm b, double share)
    {
        if (share <= 0) return a;
        if (share >= 1) return b;
        V3 Elbow(FigureArm x) => (x.Elbow ?? FigureReach.Elbow(side, now.Shoulder(side), x.Wrist, now.Places.ChestTurn)).Unit;
        V3 wrist = a.Wrist.To(b.Wrist, share);
        SolidTurn? hand = a.Hand is { } p && b.Hand is { } q ? p.To(q, share) : b.Hand ?? a.Hand;
        double holds = (a.Palm is null ? 0 : a.Holds * (1 - share)) + (b.Palm is null ? 0 : b.Holds * share);
        return new FigureArm
        {
            // What holds on to something with its palm does so bit by bit.
            Palm = holds > 0 && hand is { } turned ? wrist + turned.Of(now.B.PalmAt(side) * now.K) : null, Holds = holds,
            Wrist = wrist, Elbow = Elbow(a).To(Elbow(b), share), Hand = hand,
            Curl = a.Curl.Zip(b.Curl, (x, y) => x + (y - x) * share).ToArray(), Spread = a.Spread + (b.Spread - a.Spread) * share,
        };
    }

    /// <summary>A hand goes to a place, stays there, and comes back.</summary>
    /// <param name="there">When it is there.</param>
    /// <param name="leaves">When it sets out to come back.</param>
    /// <param name="wide">How far out the hand is before it is there: it comes to a thing from its side.</param>
    public static FigureGesture Goes(int side, string does, double from, double there, double leaves, double back, Func<FigureMoment, double, FigureArm> at, bool helped = true, double wide = 0)
    {
        double near = there - from;
        FigureGesture made = null!;
        return made = new FigureGesture
        {
            Side = side, Does = does, From = from, In = 0.55 * near, To = leaves + 0.42 * back, Out = 0.58 * back, Helped = helped,
            Arm = (now, t) =>
            {
                double goes = made.Out / 0.58, left = made.To - 0.42 * goes;
                var goal = at(now, t);
                double share = FigureGesture.Ease5(Math.Clamp((t - from - 0.2 * near) / (0.8 * near), 0, 1)) * (double.IsInfinity(left) ? 1 : 1 - FigureFeet.Soft(t - left, 0.7 * goes));
                if (share >= 1) return goal;
                var before = Before(now, side);
                if (wide > 0) before = new FigureArm { Wrist = before.Wrist + now.Level(side, wide, 0, 0), Elbow = before.Elbow, Hand = before.Hand, Curl = before.Curl, Spread = before.Spread };
                return Mixed(now, side, before, goal, share);
            },
        };
    }

    /// <summary>From then on the hand goes back.</summary>
    public static void Leave(FigureGesture g, double at, double back) => (g.To, g.Out) = (at + 0.42 * back, 0.58 * back);
}

/// <summary>Where a thing is that hands take, carry and put down: it goes softly from one of its places to the next.</summary>
internal sealed class FigureProp
{
    public SolidThing Thing { get; }
    private readonly List<(double From, double Takes, Func<double, Placing> Place, double Arc)> _ways = new();

    public FigureProp(SolidThing thing) { Thing = thing; thing.Carried = At; }

    /// <summary>From then on it is on its way to another place, and there it stays.</summary>
    /// <param name="arc">How much higher it goes in between.</param>
    public void Go(double from, double takes, Func<double, Placing> place, double arc = 0)
    {
        int k = _ways.Count;
        while (k > 0 && _ways[k - 1].From > from) k--;
        _ways.Insert(k, (from, takes, place, arc));
    }

    public Placing? At(double t)
    {
        int k = _ways.FindLastIndex(w => w.From <= t);
        return k < 0 ? null : Of(k, t);
    }

    private Placing Of(int k, double t)
    {
        if (k < 0) return Thing.Own(t);
        var (from, takes, place, arc) = _ways[k];
        double share = takes <= 0 ? 1 : FigureGesture.Ease5(Math.Clamp((t - from) / takes, 0, 1));
        if (share >= 1) return place(t);
        Placing a = Of(k - 1, t), b = place(t);
        double size = a.Size + (b.Size - a.Size) * share;
        var turned = SolidTurn.Of(a).To(SolidTurn.Of(b), share).Placing;
        return new Placing(turned.A * size, turned.B * size, turned.C * size, a.At.To(b.At, share) + V3.Up * (arc * 4 * share * (1 - share)));
    }
}
