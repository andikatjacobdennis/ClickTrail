namespace ClickTrail.Core.Video;

/// <summary>Where a foot is: its ankle, which way it points, how it is tipped (toes down is more than 0) and how far its toes are bent up.</summary>
internal readonly record struct FigureStep(V3 Ankle, double Yaw, double Pitch = 0, double Toes = 0)
{
    public SolidTurn Turn => SolidTurn.About(V3.Up, Yaw).After(SolidTurn.About(V3.Right, Pitch));
    public static FigureStep Mixed(FigureStep a, FigureStep b, double s) => new(a.Ankle.To(b.Ankle, s), a.Yaw + (b.Yaw - a.Yaw) * s, a.Pitch + (b.Pitch - a.Pitch) * s, a.Toes + (b.Toes - a.Toes) * s);
}

/// <summary>
/// Hands and feet that go to a place. Directions of a body are given as out (away from its middle), ahead and up, so that one
/// description is good for both sides.
/// </summary>
internal static class FigureReach
{
    /// <summary>A direction of the body, the same for left and right: out, ahead, up.</summary>
    public static V3 Of(int side, V3 outAheadUp) => new(outAheadUp.X * FigurePose.Sign(side), -outAheadUp.Y, outAheadUp.Z);

    /// <summary>How a hand is turned whose fingers point there and whose palm looks there.</summary>
    public static SolidTurn Hand(int side, V3 fingers, V3 palm)
    {
        V3 z = -fingers.Unit, x = palm * -FigurePose.Sign(side);
        x = (x - z * z.Dot(x)).Unit;
        if (x.Length < 0.5) x = z.Aside;
        return SolidTurn.Of(new Placing(x, z.Cross(x), z, V3.Zero));
    }

    /// <summary>The farthest a wrist or an ankle is held from its first joint, as a share of the limb: an elbow or a knee is never quite straight.</summary>
    public const double Straight = 0.9985;

    /// <summary>Bends an arm so that its wrist is at a place.</summary>
    /// <param name="shoulder">Where the arm begins.</param>
    /// <param name="on">How what it hangs on is turned.</param>
    /// <param name="elbow">Which way the elbow points.</param>
    /// <param name="hand">How the hand is turned in the scene; null: in line with the forearm.</param>
    /// <returns>How far the wrist stays away from the place.</returns>
    public static double Arm(FigureBones b, double k, FigurePose pose, int side, V3 shoulder, SolidTurn on, V3 wrist, V3 elbow, SolidTurn? hand)
    {
        double upper = b.Upper * k, fore = b.Fore * k;
        var (first, bend, way, miss) = Two(shoulder, wrist, upper, fore, elbow, 150);
        // The forearm bends to its front.
        V3 e = -way;
        var turned = SolidTurn.Of(new Placing(e.Cross(first), -e, -first, V3.Zero));
        pose[FigurePose.On(FigureBone.UpperArmL, side)] = on.Back.After(turned).Unit;
        var lower = SolidTurn.About(V3.Right, -bend);
        pose[FigurePose.On(FigureBone.ForearmL, side)] = lower;
        if (hand is not { } wanted) return miss;
        var left = turned.After(lower).Back.After(wanted).Unit;
        double sign = FigurePose.Sign(side), twist = FigureBones.Bend(left, V3.Up), held = Held(twist, FigureLimits.Twist, 130);
        var swing = SolidTurn.About(V3.Up, -twist).After(left).Unit;
        if (swing.Degrees is var bends && bends > 120) swing = SolidTurn.None.To(swing, Held(bends, FigureLimits.Wrist, 120) / bends);
        pose.Twist[side] = held * sign;
        pose[FigurePose.On(FigureBone.HandL, side)] = FigureLimits.Within(swing, FigureLimits.Wrist);
        return miss;
    }

    /// <summary>A turn goes no further than it can. What is asked for right behind that comes from both sides at once: there it gives way, so that it never jumps from one end to the other.</summary>
    private static double Held(double turn, double most, double gives) => Math.Sign(turn) * Math.Min(Math.Abs(turn), most) * FigureFeet.Soft(180 - Math.Abs(turn), 180 - gives);

    /// <summary>Bends a leg so that its ankle is at a place.</summary>
    /// <returns>How far the ankle stays away from the place.</returns>
    public static double Leg(FigureBones b, double k, FigurePose pose, int side, V3 joint, SolidTurn hips, FigureStep foot, V3 knee)
    {
        double thigh = b.Thigh * k, shin = b.Shin * k;
        var (first, bend, way, miss) = Two(joint, foot.Ankle, thigh, shin, knee, 155);
        V3 e = -way;
        var turned = SolidTurn.Of(new Placing(first.Cross(e), e, -first, V3.Zero));
        pose[FigurePose.On(FigureBone.ThighL, side)] = hips.Back.After(turned).Unit;
        var lower = SolidTurn.About(V3.Right, bend);
        pose[FigurePose.On(FigureBone.ShinL, side)] = lower;
        pose[FigurePose.On(FigureBone.FootL, side)] = turned.After(lower).Back.After(foot.Turn).Unit;
        pose[FigurePose.On(FigureBone.ToesL, side)] = SolidTurn.About(V3.Right, -foot.Toes);
        return miss;
    }

    /// <summary>Two bones, from a joint to a place: the way the first one goes, how far the second is bent from it, and which way the joint between them points (square to the first).</summary>
    private static (V3 First, double Bend, V3 Way, double Miss) Two(V3 from, V3 to, double a, double b, V3 points, double most)
    {
        V3 d = to - from;
        double far = d.Length, least = Math.Sqrt(Math.Max(0, a * a + b * b + 2 * a * b * Math.Cos(most * Math.PI / 180))), held = Math.Clamp(far, least, (a + b) * Straight);
        V3 n = far < 1e-9 ? -V3.Up : d / far, p = (points - n * n.Dot(points)).Unit;
        if (p.Length < 0.5) p = n.Aside;
        double cos = Math.Clamp((a * a + held * held - b * b) / (2 * a * held), -1, 1), sin = Math.Sqrt(1 - cos * cos);
        V3 first = n * cos + p * sin, way = (p * cos - n * sin).Unit;
        double bend = 180 - Math.Acos(Math.Clamp((a * a + b * b - held * held) / (2 * a * b), -1, 1)) * 180 / Math.PI;
        return (first, bend, way, Math.Abs(far - held));
    }

    /// <summary>Which way an elbow points of itself when the hand is there: back and a little out when it hangs, down when it is held up.</summary>
    public static V3 Elbow(int side, V3 shoulder, V3 wrist, SolidTurn chest)
    {
        V3 d = chest.Back.Of(wrist - shoulder).Unit;
        double sign = FigurePose.Sign(side);
        V3 back = SolidTurn.Between(-V3.Up, d).Of(V3.Away), low = -V3.Up;
        // The higher the hand, the more its weight pulls the elbow down.
        double up = FigureOwn.Step(d.Z + 0.35, 0.55);
        V3 mixed = back * (1 - 0.75 * up) + low * (0.75 * up) + new V3(sign * 0.42, 0, 0);
        return chest.Of(mixed);
    }

    /// <summary>Joints whose places the weight of a body is told from: how much of it hangs between which two, and how far along.</summary>
    private static readonly (FigureBone From, FigureBone To, double Share, double Along)[] Weights =
    {
        (FigureBone.ThighL, FigureBone.ShinL, 0.100, 0.433), (FigureBone.ThighR, FigureBone.ShinR, 0.100, 0.433), (FigureBone.ShinL, FigureBone.FootL, 0.0465, 0.433), (FigureBone.ShinR, FigureBone.FootR, 0.0465, 0.433),
        (FigureBone.UpperArmL, FigureBone.ForearmL, 0.028, 0.436), (FigureBone.UpperArmR, FigureBone.ForearmR, 0.028, 0.436), (FigureBone.ForearmL, FigureBone.HandL, 0.022, 0.6), (FigureBone.ForearmR, FigureBone.HandR, 0.022, 0.6),
        (FigureBone.FootL, FigureBone.FootL, 0.0145, 0), (FigureBone.FootR, FigureBone.FootR, 0.0145, 0),
    };

    /// <summary>The middle of its weight: over this place it stands. (Shares of the body's weight as they are measured on people.)</summary>
    /// <param name="holds">What it carries: how much more that weighs, as a share of its own weight, and where.</param>
    public static V3 Weight(FigurePlaces at, (double Share, V3 At)? holds = null)
    {
        V3 sum = V3.Zero;
        double all = 0;
        void Add(double share, V3 p) { sum += p * share; all += share; }
        foreach (var (from, to, share, along) in Weights) Add(share, at.Of(from).To(at.Of(to), along));
        V3 hips = at.Of(FigureBone.Hips), chest = at.Chest;
        Add(0.142, hips);
        Add(0.355, hips.To(chest, 0.72));
        Add(0.081, at.On(FigureBone.Head, V3.Up * (at.Bones.Crown * 0.45 * at.Scale)));
        if (holds is { } h) Add(h.Share, h.At);
        return sum / all;
    }
}

/// <summary>How far the joints of a person go.</summary>
internal static class FigureLimits
{
    /// <summary>How far a forearm turns about itself to either side of "thumb in front", and how far a wrist bends.</summary>
    public const double Twist = 90, Wrist = 72;

    public static SolidTurn Within(SolidTurn turn, double most) => turn.Degrees is var d && d > most ? SolidTurn.None.To(turn, most / d) : turn;

    /// <summary>How a bone is turned, told as people say it: forward, out (or to its left), and about itself.</summary>
    public static (double Forward, double Aside, double Twist) Told(SolidTurn turn, FigureBone bone)
    {
        bool hangs = bone is not (FigureBone.Hips or FigureBone.Spine or FigureBone.Neck or FigureBone.Head);
        double twist = FigureBones.Bend(turn, V3.Up), sign = bone >= FigureBone.ShoulderR ? -1 : 1;
        // Where the bone points once what it is turned about itself is taken off.
        V3 d = turn.Of(hangs ? -V3.Up : V3.Up);
        return hangs ? (Math.Atan2(-d.Y, -d.Z) * 180 / Math.PI, Math.Asin(Math.Clamp(d.X * sign, -1, 1)) * 180 / Math.PI, twist) : (Math.Atan2(-d.Y, d.Z) * 180 / Math.PI, Math.Asin(Math.Clamp(d.X, -1, 1)) * 180 / Math.PI, twist);
    }

    /// <summary>A bone turned forward, out (or to its left) and about itself.</summary>
    public static SolidTurn Turned(FigureBone bone, double forward, double aside, double twist)
    {
        double sign = bone >= FigureBone.ShoulderR ? -1 : 1;
        bool hangs = bone is not (FigureBone.Hips or FigureBone.Spine or FigureBone.Neck or FigureBone.Head or FigureBone.Jaw);
        // An elbow bends to the front, a knee to the back; toes and foot go up with "forward".
        double x = bone switch { FigureBone.ShinL or FigureBone.ShinR => forward, _ => hangs ? -forward : forward };
        return SolidTurn.About(V3.Away, hangs ? -aside * sign : aside).After(SolidTurn.About(V3.Right, x)).After(SolidTurn.About(V3.Up, hangs ? twist * sign : twist));
    }

    /// <summary>What goes further in a pose than a person can; empty when all is well.</summary>
    /// <param name="slack">How many degrees more are let through.</param>
    public static IEnumerable<string> Broken(FigurePose p, double slack = 0.5)
    {
        foreach (var (bone, least, most) in new (FigureBone, double, double)[] { (FigureBone.ForearmL, 0, 152), (FigureBone.ForearmR, 0, 152) })
            if (-FigureBones.Bend(p[bone], V3.Right) is var bend && (bend < least - slack || bend > most + slack || Off(p[bone], V3.Right) > slack)) yield return $"{FigureNames.Word(bone)} bends {bend:0} degrees";
        foreach (var bone in new[] { FigureBone.ShinL, FigureBone.ShinR })
            if (FigureBones.Bend(p[bone], V3.Right) is var bend && (bend < -slack || bend > 156 + slack || Off(p[bone], V3.Right) > slack)) yield return $"{FigureNames.Word(bone)} bends {bend:0} degrees";
        for (int s = 0; s < 2; s++)
        {
            if (Math.Abs(p.Twist[s]) > Twist + slack) yield return $"the {(s == 0 ? "left" : "right")} forearm is turned {p.Twist[s]:0} degrees";
            if (p[FigurePose.On(FigureBone.HandL, s)].Degrees is var wrist && wrist > Wrist + slack) yield return $"the {(s == 0 ? "left" : "right")} wrist bends {wrist:0} degrees";
            var foot = p[FigurePose.On(FigureBone.FootL, s)];
            double tip = FigureBones.Bend(foot, V3.Right);
            if (tip < -42 - slack || tip > 62 + slack) yield return $"the {(s == 0 ? "left" : "right")} ankle bends {tip:0} degrees";
            var thigh = Told(p[FigurePose.On(FigureBone.ThighL, s)], FigurePose.On(FigureBone.ThighL, s));
            if (thigh.Forward is > 130 or < -38 || thigh.Aside is > 60 or < -38) yield return $"the {(s == 0 ? "left" : "right")} thigh goes {thigh.Forward:0} degrees forward and {thigh.Aside:0} out";
            V3 arm = p[FigurePose.On(FigureBone.UpperArmL, s)].Of(-V3.Up);
            // An arm goes everywhere but far behind the back and far across the chest.
            if (arm.Y > 0.93 || arm.X * FigurePose.Sign(s) < -0.88) yield return $"the {(s == 0 ? "left" : "right")} upper arm goes too far {(arm.Y > 0.93 ? "back" : "across")}";
        }
        var spine = Told(p[FigureBone.Spine], FigureBone.Spine);
        if (spine.Forward > 82 || spine.Forward < -34 || Math.Abs(spine.Aside) > 40 || Math.Abs(spine.Twist) > 50) yield return $"the spine bends {spine.Forward:0} degrees forward and {spine.Aside:0} aside, and turns {spine.Twist:0}";
        var neck = p[FigureBone.Neck].After(p[FigureBone.Head]);
        if (neck.Degrees > 88 + slack) yield return $"the neck turns {neck.Degrees:0} degrees";
    }

    /// <summary>How far a turning is from being about one direction alone.</summary>
    private static double Off(SolidTurn t, V3 about) => SolidTurn.About(about, -FigureBones.Bend(t, about)).After(t).Degrees;
}
