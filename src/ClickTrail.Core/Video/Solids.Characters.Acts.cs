namespace ClickTrail.Core.Video;

/// <summary>What a figure can do with its arms and its body: gestures and named poses, each told in the measures of the figure itself.</summary>
internal static class FigureActs
{
    /// <summary>The poses every figure knows by name.</summary>
    public static readonly IReadOnlyList<string> Poses = new[] { "stand", "rest", "hips", "cross", "think", "wave", "point", "open", "shrug", "thumbs", "cheer", "bow", "behind", "sit" };

    private const double Pi2 = 2 * Math.PI;

    /// <summary>How one arm is in a named pose; null when that arm hangs as usual in it.</summary>
    /// <param name="lead">The hand the pose is told for: 0 left, 1 right; the other one only helps.</param>
    /// <param name="moves">How long it is held already: a hand that waves swings.</param>
    public static FigureArm? Pose(string name, FigureMoment now, int side, int lead, double moves = 0)
    {
        bool first = side == lead;
        V3 Out(double o, double a, double u) => now.Way(side, o, a, u);
        switch (name)
        {
            case "hips":
            {
                // The hand lies on the hip bone, the thumb behind.
                V3 hip = now.Places.Of(FigureBone.Hips) + now.Places.TurnOf(FigureBone.Hips).Of(FigureReach.Of(side, new(now.B.Side * now.K * 1.12, 0.012 * now.Actor.Gait.Legs, 0.055 * now.Actor.Gait.Legs)));
                return new FigureArm { Wrist = hip + Out(0.10, -0.045, 0.04) * now.Arm, Elbow = Out(1, -0.42, 0.05), Hand = now.Hand(side, Out(-0.42, 0.72, -0.55), Out(-0.9, -0.25, 0)), Curl = new[] { -0.3, 0.12, 0.14, 0.16, 0.2 }, Spread = 0.3 };
            }
            case "cross":
            {
                // One forearm lies on the other: the leading arm in front.
                double ahead = first ? 0.50 : 0.385, high = first ? -0.47 : -0.545;
                return new FigureArm { Wrist = now.From(side, -0.43, ahead, high), Elbow = Out(0.62, -0.1, -0.9), Hand = now.Hand(side, Out(-1, first ? 0.06 : 0.0, first ? 0.10 : 0.20), Out(0, -1, 0.1)), Curl = new[] { 0.1, 0.22, 0.24, 0.26, 0.3 }, Spread = 0.1 };
            }
            case "think":
            {
                // The chin on a loose fist, and the other arm under that elbow.
                if (first)
                {
                    V3 chin = now.Chin + Out(-0.02, 0.05, -0.05) * now.Arm;
                    var hand = now.Hand(side, Out(-0.35, 0.05, 1), Out(-0.45, -1, 0.1));
                    return new FigureArm { Wrist = chin - hand.Of(-V3.Up) * (now.B.HandLong * now.K * 0.52), Elbow = Out(0.10, 0.35, -1), Hand = hand, Curl = new[] { 0.35, 0.25, 0.72, 0.82, 0.88 }, Spread = 0 };
                }
                return new FigureArm { Wrist = now.From(side, -0.52, 0.41, -0.60), Elbow = Out(0.55, -0.3, -0.9), Hand = now.Hand(side, Out(-1, 0.1, 0.12), Out(0, -0.55, 0.85)), Curl = new[] { 0.1, 0.25, 0.27, 0.3, 0.33 } };
            }
            case "wave":
            {
                if (!first) return null;
                double swing = Math.Sin(Pi2 * 1.75 * moves) * FigureFeet.Soft(moves, 0.3);
                V3 elbow = now.From(side, 0.36, 0.20, -0.30), way = Out(0.20 + 0.36 * swing, 0.18, 1).Unit, wrist = elbow + way * (now.B.Fore * now.K);
                return new FigureArm { Wrist = wrist, Elbow = Out(0.55, 0.0, -1), Hand = now.Hand(side, (way + Out(0.10 * swing, 0.05, 0.4)).Unit, Out(-0.12, 1, -0.05)), Curl = new[] { -0.2, 0.02, 0.0, 0.02, 0.05 }, Spread = 0.7 };
            }
            case "point":
                return first ? Points(now, side, now.Shoulder(side) + now.Level(side, 0.12, 1, 0.02) * (now.Arm * 4)) : null;
            case "open":
                return new FigureArm { Wrist = now.From(side, 0.42, 0.52, -0.50), Elbow = Out(0.45, -0.5, -0.9), Hand = now.Hand(side, Out(0.38, 0.9, 0.02), Out(-0.32, 0.12, 1)), Curl = new[] { -0.3, 0.06, 0.08, 0.1, 0.12 }, Spread = 0.6 };
            case "shrug":
                return new FigureArm { Wrist = now.From(side, 0.50, 0.40, -0.44), Elbow = Out(0.05, -0.4, -1), Hand = now.Hand(side, Out(0.72, 0.62, 0.05), Out(-0.2, 0.05, 1)), Curl = new[] { -0.3, 0.05, 0.06, 0.08, 0.1 }, Spread = 0.8 };
            case "thumbs":
                return first ? new FigureArm { Wrist = now.From(side, 0.0, 0.66, -0.24), Elbow = Out(0.4, -0.3, -1), Hand = now.Hand(side, Out(-0.34, 1, 0.04), Out(-1, -0.34, 0)), Curl = FigureArm.Thumb, Spread = 0 } : null;
            case "cheer":
                return new FigureArm { Wrist = now.From(side, 0.42, 0.10, 0.86), Elbow = Out(1, 0.1, -0.4), Hand = now.Hand(side, Out(0.15, 0.05, 1), Out(-0.3, 1, 0)), Curl = FigureArm.Fist, Spread = 0 };
            case "behind":
                // The hands lie in each other behind the back.
                return new FigureArm { Wrist = now.Places.Of(FigureBone.Hips) + now.Places.TurnOf(FigureBone.Hips).Of(FigureReach.Of(side, new(first ? 0.045 : 0.03, first ? -0.10 : -0.115, first ? 0.05 : 0.03))) * now.Actor.Gait.Legs, Elbow = Out(0.75, -0.8, -0.2), Hand = now.Hand(side, Out(-0.8, -0.1, -0.6), Out(-0.1, first ? 1 : -1, 0)), Curl = new[] { 0.2, 0.4, 0.42, 0.45, 0.5 } };
            default:
                return null;
        }
    }

    /// <summary>What the rest of the body does in a named pose.</summary>
    public static FigureSway Body(string name, int lead) => name switch
    {
        "bow" => new FigureSway(Bend: 32, Hips: 26, Nod: 14),
        "cheer" => new FigureSway(Bend: -7, Nod: -8, CollarL: 12, CollarR: 12),
        "shrug" => new FigureSway(CollarL: 12, CollarR: 12, Tilt: lead == 0 ? 7 : -7),
        "think" => new FigureSway(Bend: 2, Nod: 5, Tilt: lead == 0 ? 5 : -5),
        "hips" => new FigureSway(Bend: -2),
        "wave" => new FigureSway(Side: lead == 0 ? -2 : 2, Tilt: lead == 0 ? -4 : 4),
        "behind" => new FigureSway(Bend: -3),
        _ => new FigureSway(),
    };

    /// <summary>The arm is held out at a place: the finger lies on the line from the shoulder to it.</summary>
    public static FigureArm Points(FigureMoment now, int side, V3 at)
    {
        V3 shoulder = now.Shoulder(side), way = (at - shoulder).Unit;
        if (way.Length < 0.5) way = now.Level(side, 0, 1, 0);
        double far = (at - shoulder).Length, tip = now.B.HandLong * now.K;
        // A near thing is not touched, only shown: the finger stops before it.
        double reach = Math.Clamp(far - tip * 1.35, now.Arm * 0.42, now.Arm * 0.955);
        V3 palm = -V3.Up + now.Level(side, -0.55, 0, 0);
        return new FigureArm { Wrist = shoulder + way * reach, Hand = now.Hand(side, way, palm - way * way.Dot(palm)), Curl = FigureArm.Points, Spread = 0 };
    }

    /// <summary>The finger touches a place.</summary>
    public static FigureArm Touches(FigureMoment now, int side, V3 at)
    {
        V3 shoulder = now.Shoulder(side), way = (at - shoulder).Unit, ahead = now.Level(side, 0, 1, 0);
        if (way.Length < 0.5) way = ahead;
        // Low things are touched from above, things at the height of the chest from the front.
        V3 fingers = (way + ahead * 0.35 * (1 - Math.Abs(way.Z))).Unit, palm = -V3.Up + ahead * (0.8 * fingers.Z) + now.Level(side, -0.3, 0, 0);
        var hand = now.Hand(side, fingers, palm - fingers * fingers.Dot(palm));
        // Where the tip of the pointing finger is on the hand.
        double tip = now.B.HandLong * now.K;
        return new FigureArm { Wrist = at - hand.Of(FigureReach.Of(side, new(0, 0.16, -0.965)) * tip), Hand = hand, Curl = new[] { 0.45, 0.02, 0.5, 0.62, 0.7 }, Spread = 0 };
    }

    // ------------------------------------------------------------------ gestures: poses that come and go

    /// <summary>A pose of the arms that comes and goes.</summary>
    public static IEnumerable<FigureGesture> Held(string pose, int lead, double at, double to, double fade = 0.45, double back = 0.5)
    {
        for (int s = 0; s < 2; s++)
        {
            int side = s;
            if (pose is "wave" or "point" or "thumbs" && side != lead) continue;
            if (pose is "stand" or "rest" or "bow" or "sit") continue;
            yield return new FigureGesture { Side = side, Does = pose, From = at, In = fade, To = to, Out = back, Arm = (now, t) => Pose(pose, now, side, lead, t - at - fade * 0.6) ?? new FigureArm { Joints = now.Pose } };
        }
    }

    /// <summary>What goes with it: comes and goes in the same time.</summary>
    public static (double From, double To, Func<double, FigureSway> Is) Swayed(FigureSway most, double at, double to, double fade = 0.45, double back = 0.5) =>
        (at, double.IsInfinity(to) ? double.PositiveInfinity : to + back, t => most * (FigureFeet.Soft(t - at, fade) * (double.IsInfinity(to) ? 1 : 1 - FigureFeet.Soft(t - to, back))));

    /// <summary>It nods: down, up, and once more, smaller.</summary>
    public static (double From, double To, Func<double, FigureSway> Is) Nod(double at, double seconds, double much = 1)
    {
        double Is(double t)
        {
            double u = (t - at) / seconds;
            return u is <= 0 or >= 1 ? 0 : Math.Sin(Math.PI * u) * (0.5 - 0.5 * Math.Cos(Pi2 * 2 * u)) * 1.35;
        }
        return (at, at + seconds, t => new FigureSway(Nod: 15 * much * Is(t), Bend: 1.6 * much * Is(t)));
    }

    /// <summary>It shakes its head: to one side, to the other, and back.</summary>
    public static (double From, double To, Func<double, FigureSway> Is) Shake(double at, double seconds, double much = 1) =>
        (at, at + seconds, t => { double u = Math.Clamp((t - at) / seconds, 0, 1); return new FigureSway(Shake: 21 * much * Math.Sin(Math.PI * u) * Math.Sin(Pi2 * 2 * u)); });

    /// <summary>The forearm falls on a word: up before it, down on it.</summary>
    public static FigureGesture Beat(int side, double word, double much = 1)
    {
        double from = word - 0.38, lands = 0.40;
        return new FigureGesture
        {
            Side = side, Does = "beat", From = from, In = 0.34, To = word + 0.16, Out = 0.55,
            Arm = (now, t) =>
            {
                double a = t - from, high = a < lands ? FigureFeet.Soft(a, 0.24) - FigureFeet.Soft(a - 0.24, lands - 0.24) : 0;
                return new FigureArm { Wrist = now.From(side, 0.03, 0.56 + 0.03 * high, -0.56 + 0.13 * high * much), Elbow = now.Way(side, 0.4, -0.5, -1), Hand = now.Hand(side, now.Way(side, -0.22, 1, -0.12 + 0.3 * high), now.Way(side, -0.75, 0.05, 0.62)), Curl = new[] { -0.1, 0.14, 0.18, 0.22, 0.28 }, Spread = 0.3 };
            },
        };
    }

    /// <summary>The hands meet in front of the chest, again and again.</summary>
    /// <param name="claps">When they meet.</param>
    public static IEnumerable<FigureGesture> Clap(double at, double seconds, out List<double> claps)
    {
        double fade = 0.35, back = 0.45, each = 0.30;
        int count = Math.Max(2, (int)Math.Round((seconds - fade - back) / each));
        var meets = Enumerable.Range(0, count).Select(k => at + fade + each * (k + 0.5)).ToList();
        claps = meets;
        double end = meets[^1] + 0.12;
        return Enumerable.Range(0, 2).Select(side => new FigureGesture
        {
            Side = side, Does = "clap", From = at, In = fade, To = end, Out = back,
            Arm = (now, t) =>
            {
                // How far the hands are apart: nothing at each clap.
                double near = meets.Min(m => Math.Abs(t - m)), open = t > meets[^1] ? FigureFeet.Soft(t - meets[^1], 0.2) * 0.5 : Math.Pow(Math.Sin(Math.PI * Math.Min(0.5, near / each)), 1.2);
                V3 middle = (now.Shoulder(0) + now.Shoulder(1)) / 2 + (now.Way(0, 0, 0.60, -0.42) * now.Arm), aside = now.Way(side, 1, 0, 0);
                // One hand lies a little across the other.
                var hand = now.Hand(side, now.Way(side, -0.10, 0.86, side == 0 ? 0.62 : 0.5), now.Way(side, -1, 0, 0));
                V3 palm = middle + aside * (now.K * 0.0135 * now.B.Tall / 1.7 + 0.24 * now.Arm * open);
                return new FigureArm { Wrist = palm - hand.Of(now.B.PalmAt(side) * now.K), Elbow = now.Way(side, 0.75, -0.3, -0.9), Hand = hand, Curl = FigureArm.Flat, Spread = 0.15 };
            },
        }).ToList();
    }
}
