using System.Runtime.CompilerServices;

namespace ClickTrail.Core.Video;

/// <summary>
/// A fall, worked out from weight: the parts of the body are heavy pieces that hang together at the joints and turn no farther
/// than those let them, a push takes it out of its balance, its arms try to catch it, and it comes to lie where that leads.
/// It is worked out once, in fixed small steps, from how it stood, so that every frame of it is the same however it is reached.
/// </summary>
internal sealed class FigureFall
{
    private const int Rate = 960, Every = 16;
    private const double H = 1.0 / Rate;

    public double From { get; }
    /// <summary>How long it takes until it lies still.</summary>
    public double Seconds { get; }
    /// <summary>When it first touches the ground with more than its feet, from its beginning.</summary>
    public double Hits { get; private set; } = double.NaN;
    /// <summary>Where it sits when it has sat up.</summary>
    public FigureSpot Sits { get; }
    /// <summary>From when on it sits up, and how long that takes.</summary>
    public double Rises { get; set; } = double.PositiveInfinity;
    public double Up => Over * 0.72 + 1.9 * Math.Sqrt(_h);
    /// <summary>From its front it turns over to its side first: how long that takes, and how it lies then.</summary>
    private double Over => _aside_ is null ? 0 : 1.15 * Math.Sqrt(_h);
    private readonly FigurePose? _aside_;
    /// <summary>It goes over into the fall from how it stood: so what it did besides does not break off.</summary>
    public const double In = 0.12;

    private readonly List<FigurePose> _poses = new();
    private readonly FigureGait _g;
    private readonly FigureBones _b;
    private readonly double _k, _h, _ground, _tall;

    public double Share(double t) => t <= From ? 0 : FigureFeet.Soft(t - From, In) * (1 - FigureGesture.Ease5(Math.Clamp((t - Rises - Over * 0.72) / (Up - Over * 0.72), 0, 1)));

    public FigurePose Pose(double t)
    {
        if (_aside_ is not null && t > Rises) return FigurePose.Mixed(_poses[^1], _aside_, FigureGesture.Ease5(Math.Clamp((t - Rises) / Over, 0, 1)));
        double at = Math.Clamp((t - From) * Rate / Every, 0, _poses.Count - 1);
        int k = (int)at;
        return at - k < 1e-6 || k + 1 >= _poses.Count ? _poses[k] : FigurePose.Mixed(_poses[k], _poses[k + 1], at - k);
    }

    // ------------------------------------------------------------------ the pieces

    private sealed class Piece
    {
        public required FigureBone Bone { get; init; }
        /// <summary>One by its weight, and one by how hard it is to turn, about its own directions.</summary>
        public required double Light { get; init; }
        public required V3 Easy { get; init; }
        /// <summary>The middle of its weight, from its joint, in its own directions.</summary>
        public required V3 Middle { get; init; }
        /// <summary>Its outermost points, from the middle of its weight, and how far the farthest is.</summary>
        public required V3[] Hull { get; init; }
        public required double Wide { get; init; }
        public V3 X, V, Spin, WasX;
        public SolidTurn Q, WasQ;
        public V3 Joint => X - Q.Of(Middle);
        public V3 Of(V3 own) => X + Q.Of(own - Middle);
        public V3 Eased(V3 turning) { V3 o = Q.Back.Of(turning); return Q.Of(new V3(o.X * Easy.X, o.Y * Easy.Y, o.Z * Easy.Z)); }
        public void Turn(V3 by) => Q = new SolidTurn(Q.X + 0.5 * (by.X * Q.W + by.Y * Q.Z - by.Z * Q.Y), Q.Y + 0.5 * (by.Y * Q.W + by.Z * Q.X - by.X * Q.Z), Q.Z + 0.5 * (by.Z * Q.W + by.X * Q.Y - by.Y * Q.X), Q.W - 0.5 * (by.X * Q.X + by.Y * Q.Y + by.Z * Q.Z)).Unit;
        /// <summary>A push at a place (from the middle) moves and turns it.</summary>
        public void Push(V3 r, V3 by) { X += by * Light; Turn(Eased(r.Cross(by))); }
        public double Gives(V3 r, V3 along) { V3 c = r.Cross(along); return Light + c.Dot(Eased(c)); }
    }

    /// <summary>How far a joint lets what hangs on it turn: about its right, about the way to its back, about itself; in degrees.</summary>
    private readonly record struct Room(double X0, double X1, double Y0, double Y1, double Z0, double Z1, double Most = 170)
    {
        public Room Mirrored => new(X0, X1, -Y1, -Y0, -Z1, -Z0, Most);
        public SolidTurn Within(SolidTurn turn)
        {
            var (x, y, z) = Split(turn);
            double a = Math.Clamp(x, X0, X1), b = Math.Clamp(y, Y0, Y1), c = Math.Clamp(z, Z0, Z1), far = Math.Sqrt(a * a + b * b);
            if (far > Most) (a, b) = (a * Most / far, b * Most / far);
            return a == x && b == y && c == z ? turn : Joined(a, b, c);
        }
    }

    /// <summary>A turning as people see it: how far the bone swings about its right and about the way to its back, and how far it is turned about itself.</summary>
    private static (double X, double Y, double Z) Split(SolidTurn q)
    {
        q = q.Unit;
        double twist = Math.Atan2(q.Z, q.W);
        var swing = q.After(new SolidTurn(0, 0, -Math.Sin(twist), Math.Cos(twist)));
        if (swing.W < 0) swing = new(-swing.X, -swing.Y, -swing.Z, -swing.W);
        double sin = Math.Sqrt(swing.X * swing.X + swing.Y * swing.Y), angle = 2 * Math.Atan2(sin, swing.W) * 180 / Math.PI, much = sin < 1e-9 ? 0 : angle / sin, about = 2 * twist * 180 / Math.PI;
        return (swing.X * much, swing.Y * much, about > 180 ? about - 360 : about < -180 ? about + 360 : about);
    }

    private static SolidTurn Joined(double x, double y, double z)
    {
        double far = Math.Sqrt(x * x + y * y);
        return (far < 1e-9 ? SolidTurn.None : SolidTurn.About(new V3(x, y, 0), far)).After(SolidTurn.About(V3.Up, z));
    }

    private sealed class Link
    {
        public required Piece A { get; init; }
        public required Piece B { get; init; }
        public required V3 OnA { get; init; }
        public required V3 OnB { get; init; }
        public required Room Room { get; init; }
        /// <summary>How it was when the fall began; how it is to be now, and how firmly it is held there.</summary>
        public required SolidTurn First { get; init; }
        /// <summary>How firmly it is held while it stands, and while it falls.</summary>
        public required double Stands { get; init; }
        public required double Falls { get; init; }
        public SolidTurn Goal;
        public double Firm;
    }

    private readonly record struct Rod(int Piece, V3 A, V3 B, double Wide);

    private const int Hips = 0, Chest = 1, Head = 2, Arm = 3, Leg = 9;
    private readonly Piece[] _p = new Piece[15];
    private readonly List<Link> _links = new();
    private readonly List<(Rod A, Rod B, double Room)> _apart = new();
    private readonly List<(Piece P, V3 Own)> _met = new();

    // ------------------------------------------------------------------ the outermost points of its parts

    private static readonly ConditionalWeakTable<SolidFigure, V3[][]> Hulls = new();
    private static readonly V3[] Ways = Enumerable.Range(0, 52).Select(k => { double z = 1 - (2 * k + 1) / 52.0, r = Math.Sqrt(1 - z * z), a = k * 2.399963229728653; return new V3(r * Math.Cos(a), r * Math.Sin(a), z); }).ToArray();

    private static FigureBone Bone(int piece) => piece switch
    {
        Hips => FigureBone.Hips, Chest => FigureBone.Spine, Head => FigureBone.Head,
        < Leg => FigurePose.On(new[] { FigureBone.UpperArmL, FigureBone.ForearmL, FigureBone.HandL }[(piece - Arm) % 3], (piece - Arm) / 3),
        _ => FigurePose.On(new[] { FigureBone.ThighL, FigureBone.ShinL, FigureBone.FootL }[(piece - Leg) % 3], (piece - Leg) / 3),
    };

    /// <summary>For each part of the body the outermost points of all that moves with it, from its joint, in its own directions and in the figure's own size.</summary>
    private static V3[][] HullOf(SolidFigure figure)
    {
        var b = figure.Bones;
        var piece = new int[b.Movers.Count];
        double middle = (b.Movers[b.Number(FigureBone.Hips)].Rest.Z + b.Movers[b.ChestAt].Rest.Z) / 2;
        for (int m = 0; m < piece.Length; m++)
        {
            var bone = b.Movers[m].Bone;
            piece[m] = m == b.ChestAt ? Chest : bone switch
            {
                FigureBone.Hips => Hips, FigureBone.Spine => b.Movers[m].Rest.Z < middle ? Hips : Chest, FigureBone.ShoulderL or FigureBone.ShoulderR => Chest,
                FigureBone.Neck or FigureBone.Head or FigureBone.Jaw or FigureBone.EyeL or FigureBone.EyeR => Head,
                FigureBone.ToesL => Leg + 2, FigureBone.ToesR => Leg + 5, _ => Array.FindIndex(Enumerable.Range(0, 15).Select(Bone).ToArray(), x => x == bone),
            };
        }
        var most = Enumerable.Range(0, 15).Select(_ => Enumerable.Repeat(double.MinValue, Ways.Length).ToArray()).ToArray();
        var best = Enumerable.Range(0, 15).Select(_ => new V3[Ways.Length]).ToArray();
        var rest = b.Skeleton.Pose();
        foreach (var skin in figure.Parts.Select(p => p.Mesh.Skin).OfType<SolidSkin>())
            for (int p = 0; p < skin.Points.Length / SolidMesh.Stride; p++)
            {
                int main = p * 4;
                for (int k = main + 1; k < p * 4 + 4; k++) if (skin.Shares[k] > skin.Shares[main]) main = k;
                int at = skin.Bones[skin.Follows[main]], to = piece[b.OwnerOf(at)];
                if (to < 0) continue;
                var mover = b.Movers[to == Chest ? b.ChestAt : b.Number(Bone(to))];
                V3 q = mover.Align.Back.Of(b.Stand.Of(rest[at].After(skin.Back[skin.Follows[main]]).Of(new(skin.Points[p * SolidMesh.Stride], skin.Points[p * SolidMesh.Stride + 1], skin.Points[p * SolidMesh.Stride + 2]))) - mover.Rest);
                for (int w = 0; w < Ways.Length; w++) if (q.Dot(Ways[w]) is var far && far > most[to][w]) (most[to][w], best[to][w]) = (far, q);
            }
        // A part without a skin of its own still has some thickness.
        double thin = 0.022 * b.Tall, seat = 0.060 * b.Tall;
        // It sits on what is round about the joints of its legs, however those are bent.
        best[Hips] = best[Hips].Concat(new[] { 0, 1 }.SelectMany(s => Ways.Where(w => w.Z < 0.3 && w.Y > -0.35).Select(w => b.LegAt(s) + w * seat))).ToArray();
        for (int k = 0; k < 15; k++) if (most[k][0] == double.MinValue) best[k] = Ways.Select(w => w * thin).ToArray();
        return best.Select(x => x.Distinct().ToArray()).ToArray();
    }

    // ------------------------------------------------------------------ the fall

    private readonly V3 _way, _front, _left;
    private readonly double _ahead, _aside;
    private double _down, _calm;

    /// <param name="way">Which way it falls: a direction along the ground.</param>
    public FigureFall(FigureGait gait, FigureMoment stands, double from, V3 way)
    {
        (_g, _b, _k, From) = (gait, gait.Bones, gait.Scale, from);
        _h = gait.Legs / 1.73;
        _tall = _b.Tall * _k;
        _ground = gait.Ground(stands.Carried.At);
        _way = (way with { Z = 0 }).Unit;
        (_front, _left) = (SolidTurn.About(V3.Up, stands.Yaw).Of(-V3.Away), SolidTurn.About(V3.Up, stands.Yaw).Of(V3.Right));
        (_ahead, _aside) = (_way.Dot(_front), _way.Dot(_left));
        var at = stands.Places;
        var hulls = Hulls.GetValue(stands.Actor.Figure, HullOf);
        // Shares of the weight as they are measured on people; hands and forearms a little heavier, so that they bear the rest.
        double[] weighs = { 0.242, 0.225, 0.081, 0.030, 0.021, 0.014, 0.030, 0.021, 0.014, 0.100, 0.0465, 0.0145, 0.100, 0.0465, 0.0145 };
        double Along(int k) => k switch { Arm or Arm + 3 => 0.436 * _b.Upper, Arm + 1 or Arm + 4 => 0.43 * _b.Fore, Leg or Leg + 3 => 0.433 * _b.Thigh, Leg + 1 or Leg + 4 => 0.433 * _b.Shin, _ => 0 };
        for (int k = 0; k < 15; k++)
        {
            var hull = hulls[k].Select(p => p * _k).ToArray();
            V3 low = new(hull.Min(p => p.X), hull.Min(p => p.Y), hull.Min(p => p.Z)), high = new(hull.Max(p => p.X), hull.Max(p => p.Y), hull.Max(p => p.Z)), size = high - low;
            V3 middle = Along(k) is > 0 and var a ? new V3(0, 0, -a * _k) : (low + high) / 2;
            if (k < 3) middle = middle with { X = 0 };
            double ix = size.Y * size.Y + size.Z * size.Z, iy = size.X * size.X + size.Z * size.Z, iz = size.X * size.X + size.Y * size.Y, least = 0.35 * Math.Max(ix, Math.Max(iy, iz)), m = weighs[k] / 12;
            var turn = k == Chest ? at.ChestTurn : at.TurnOf(Bone(k));
            V3 joint = k == Chest ? at.Chest : at.Of(Bone(k));
            _p[k] = new Piece
            {
                Bone = Bone(k), Light = 1 / weighs[k], Easy = new(1 / (m * Math.Max(ix, least)), 1 / (m * Math.Max(iy, least)), 1 / (m * Math.Max(iz, least))), Middle = middle,
                Hull = hull.Select(p => p - middle).ToArray(), Wide = hull.Max(p => (p - middle).Length), Q = turn, X = joint + turn.Of(middle),
            };
        }
        // ---------------------------------------------------------------- the joints
        void Join(int a, int b, V3 where, Room room, double firm, double falls)
        {
            Piece x = _p[a], y = _p[b];
            var first = x.Q.Back.After(y.Q).Unit;
            _links.Add(new Link { A = x, B = y, OnA = x.Q.Back.Of(where - x.X), OnB = y.Q.Back.Of(where - y.X), Room = room, First = first, Goal = first, Stands = firm, Falls = falls });
        }
        Join(Hips, Chest, (at.Of(FigureBone.Hips) + at.Chest) / 2, new(-20, 58, -28, 28, -34, 34), 1.5, 0.30);
        V3 skull = at.Of(FigureBone.Head);
        Join(Chest, Head, (skull + (_b.Has(FigureBone.Neck) ? at.Of(FigureBone.Neck) : skull)) / 2, new(-46, 46, -32, 32, -62, 62, 70), 0.5, 0.20);
        for (int s = 0; s < 2; s++)
        {
            Room Own(Room r) => s == 0 ? r : r.Mirrored;
            int arm = Arm + 3 * s, leg = Leg + 3 * s;
            Join(Chest, arm, at.Of(Bone(arm)), Own(new(-165, 52, -125, 34, -88, 88, 165)), 0.15, 0.10);
            Join(arm, arm + 1, at.Of(Bone(arm + 1)), new(-138, -2, 0, 0, 0, 0), 0.10, 0.06);
            Join(arm + 1, arm + 2, at.Of(Bone(arm + 2)), new(-66, 66, -66, 66, -84, 84, 66), 0.05, 0.010);
            Join(Hips, leg, at.Of(Bone(leg)), Own(new(-112, 16, -42, 16, -32, 32)), 1.0, 0.10);
            Join(leg, leg + 1, at.Of(Bone(leg + 1)), new(2, 138, 0, 0, 0, 0), 1.0, 0.06);
            Join(leg + 1, leg + 2, at.Of(Bone(leg + 2)), new(-28, 42, -10, 10, -12, 12), 0.6, 0.04);
        }
        // ---------------------------------------------------------------- what does not go through each other
        double h = _h;
        Rod Limb(int k, double from_, double to, double wide) => new(k, new V3(0, 0, -from_), new V3(0, 0, -to), wide * h);
        var rods = new Rod[15];
        rods[Hips] = new(Hips, new V3(-0.06, 0, 0) * h, new V3(0.06, 0, 0) * h, 0.085 * h);
        rods[Chest] = new(Chest, new V3(-0.07, 0, -0.03) * h, new V3(0.07, 0, -0.03) * h, 0.085 * h);
        rods[Head] = new(Head, new V3(0, -0.01 * h, 0.36 * _b.Crown * _k), new V3(0, -0.01 * h, 0.55 * _b.Crown * _k), 0.32 * _b.Crown * _k);
        for (int s = 0; s < 2; s++)
        {
            int arm = Arm + 3 * s, leg = Leg + 3 * s;
            rods[arm] = Limb(arm, 0.4 * _b.Upper * _k, _b.Upper * _k, 0.040);
            rods[arm + 1] = Limb(arm + 1, 0, _b.Fore * _k, 0.034);
            rods[arm + 2] = Limb(arm + 2, 0.02 * h, 0.10 * h, 0.028);
            rods[leg] = Limb(leg, 0.35 * _b.Thigh * _k, _b.Thigh * _k, 0.056);
            rods[leg + 1] = Limb(leg + 1, 0.04 * h, _b.Shin * _k, 0.044);
            rods[leg + 2] = new(leg + 2, new V3(0, 0.02 * h, -0.05 * h), new V3(0, -0.11 * h, -0.055 * h), 0.032 * h);
        }
        void Apart(int a, int b)
        {
            Rod x = rods[a], y = rods[b];
            V3 p = _p[a].Of(x.A), q = _p[b].Of(y.A), d = _p[a].Of(x.B) - p, e = _p[b].Of(y.B) - q;
            var (u, v) = Nearest(p, d, q, e);
            _apart.Add((x, y, Math.Min(x.Wide + y.Wide, (p + d * u - q - e * v).Length)));
        }
        for (int s = 0; s < 2; s++)
        {
            int arm = Arm + 3 * s, leg = Leg + 3 * s, other = Leg + 3 * (1 - s), away = Arm + 3 * (1 - s);
            foreach (int k in new[] { Hips, Chest, Head, leg, other }) { Apart(arm + 1, k); Apart(arm + 2, k); }
            Apart(leg, other + 1); Apart(leg + 1, other + 2); Apart(arm + 2, away + 1); Apart(arm, Head);
        }
        Apart(Leg, Leg + 3); Apart(Leg + 1, Leg + 4); Apart(Leg + 2, Leg + 5); Apart(Arm + 1, Arm + 4); Apart(Arm + 2, Arm + 5);

        // ---------------------------------------------------------------- it falls
        var sinks = new List<double>();
        void Keep() { var pose = Fit(); sinks.Add(Math.Max(0, Sinks(_b.Place(pose, _k)))); _poses.Add(pose); }
        Keep();
        int n = 0;
        for (; n < 5 * Rate && _calm < 0.2 && _down < 1.7; n++) { Step(n * H, 1); if ((n + 1) % Every == 0) Keep(); }
        // What is still in it at the end runs out softly.
        for (int k = 0, many = Rate * 3 / 10 / Every * Every; k < many; k++) { Step((n + k) * H, 1 - (k + 1.0) / many); if ((k + 1) % Every == 0) Keep(); }
        // The parts bend a little otherwise than the pieces: what would be in the ground is lifted, softly before and after.
        const int about = 7;
        double[] lifts = sinks.Select((_, k) => Enumerable.Range(Math.Max(0, k - about), Math.Min(sinks.Count - 1, k + about) - Math.Max(0, k - about) + 1).Max(j => sinks[j])).ToArray();
        for (int k = 0; k < lifts.Length; k++)
        {
            double sum = 0, all = 0;
            for (int j = -about; j <= about; j++) { double w = 1 + Math.Cos(Math.PI * j / (about + 1)); sum += w * lifts[Math.Clamp(k + j, 0, lifts.Length - 1)]; all += w; }
            _poses[k].Hips += V3.Up * (sum / all);
        }
        Seconds = (double)(_poses.Count - 1) * Every / Rate;
        if (double.IsNaN(Hits)) Hits = Seconds * 0.6;
        var last = _poses[^1];
        if (last[FigureBone.Hips].Of(-V3.Away).Z < 0.4) _aside_ = Aside(last);
        Sits = Sit(_aside_ ?? last);
    }

    /// <summary>The side of a lying body that is nearer to the viewer.</summary>
    private static V3 Side(FigurePose lies)
    {
        V3 head = lies[FigureBone.Hips].Of(V3.Up) with { Z = 0 }, side = head.Unit.Cross(V3.Up);
        return side.Dot(-V3.Away + V3.Right * 0.1) < 0 ? -side : side;
    }

    /// <summary>It lies on its side, the knees drawn up and the hands in front of it: from there it can sit up.</summary>
    private FigurePose Aside(FigurePose last)
    {
        // Who lies on its side already stays on it.
        V3 front = last[FigureBone.Hips].Of(-V3.Away), head = (last[FigureBone.Hips].Of(V3.Up) with { Z = 0 }).Unit, lies = head.Cross(V3.Up);
        V3 side = Math.Abs(front.Z) < 0.5 ? lies * Math.Sign(lies.Dot(front)) : Side(last);
        var pose = new FigurePose();
        pose[FigureBone.Hips] = SolidTurn.Of(new Placing((-side).Cross(head), -side, head, V3.Zero));
        // It rolls over: its middle goes on by as much as its side is long.
        pose.Hips = last.Hips - side * (0.17 * _h * Math.Clamp(-front.Z, 0, 1));
        pose[FigureBone.Spine] = Joined(14, 0, 0);
        pose[FigureBone.Head] = Joined(8, 0, 0);
        for (int s = 0; s < 2; s++)
        {
            FigureBone B(FigureBone b) => FigurePose.On(b, s);
            double sign = FigurePose.Sign(s);
            // The arm it rolls over is stretched out past its head, so that it does not come under the chest.
            bool under = front.Z < -0.5 && pose[FigureBone.Hips].Of(V3.Right).Z * sign < 0;
            pose[B(FigureBone.UpperArmL)] = Joined(under ? -138 : -58, (under ? -12 : -6) * sign, 0);
            pose[B(FigureBone.ForearmL)] = Joined(under ? -30 : -72, 0, 0);
            pose[B(FigureBone.ThighL)] = Joined(-58, -4 * sign, 0);
            pose[B(FigureBone.ShinL)] = Joined(80, 0, 0);
            pose[B(FigureBone.FootL)] = Joined(12, 0, 0);
            for (int finger = 0; finger < 5; finger++) pose.Curl[s * 5 + finger] = FigureArm.Loose[finger];
        }
        return pose;
    }

    /// <summary>What it does with its joints: it stands, tries to catch itself, and gives way when it lies.</summary>
    private void Act(double t)
    {
        double u = t / Math.Sqrt(_h), catches = FigureFeet.Soft(u - 0.10, 0.34), lies = FigureFeet.Soft(_down, 0.55), turns = FigureFeet.Soft(u - 0.25, 0.45);
        bool front = _ahead > 0.4, back = _ahead < -0.4;
        void Hold(int link, double lyingFirm, SolidTurn falling, SolidTurn lying)
        {
            var l = _links[link];
            l.Goal = l.First.To(l.Room.Within(falling), catches).To(lying, lies);
            double firm = l.Stands * Math.Pow(l.Falls / l.Stands, FigureFeet.Soft(u - 0.02, 0.30));
            l.Firm = firm + (lyingFirm - firm) * lies;
        }
        double lean = Math.Sign(_aside);
        Hold(0, 0.05, front ? Joined(2, 0, 0) : back ? Joined(40, 0, 0) : Joined(14, -14 * lean, 0), front ? Joined(-4, 0, 0) : back ? Joined(2, 0, 0) : Joined(12, 0, 0));
        // Lying on its front the head is turned aside; falling back the chin is drawn in.
        double side = (_front.Cross(V3.Up)).Dot(V3.Away) > 0 ? 1 : -1;
        Hold(1, 0.05, front ? Joined(-30, 0, 38 * side * turns) : back ? Joined(40, 0, 0) : Joined(6, -26 * lean, 0), front ? Joined(-10, 0, 60 * side) : back ? Joined(-4, 0, 0) : Joined(4, 6 * lean, 0));
        for (int s = 0; s < 2; s++)
        {
            double sign = FigurePose.Sign(s), own = Math.Max(0, _aside * sign), across = Math.Max(0, -_aside * sign);
            int arm = 2 + 6 * s, leg = 5 + 6 * s;
            var (thigh, outward, knee) = front ? (16.0, 5.0, 30.0) : back ? (80.0, 7.0, 92.0) : (42.0, 5.0, 58.0);
            var (thigh2, outward2, knee2) = front ? (-2.0, 10.0, 8.0) : back ? (10.0, 11.0, 18.0) : (36.0 - 14 * own, 4.0, 52.0 - 10 * own);
            Hold(leg, 0.02, Joined(-thigh, -outward * sign, 0), Joined(-thigh2, -outward2 * sign, 0));
            Hold(leg + 1, 0.012, Joined(knee, 0, 0), Joined(knee2, 0, 0));
            Hold(leg + 2, 0.02, Joined(front ? 26 : 6, 0, 0), Joined(front ? 40 : 24, 0, 0));
            // The arms go to where the ground comes, to catch it.
            Piece upper = _p[Arm + 3 * s], fore = _p[Arm + 3 * s + 1], hand = _p[Arm + 3 * s + 2], chest = _p[Chest];
            V3 goes = front ? _front * 0.35 + _left * (0.09 * sign) - V3.Up * 0.24 : back ? -_front * 0.18 + _left * (0.26 * sign) - V3.Up * 0.34 : _left * (sign * (0.36 * own + 0.10)) + _front * (0.18 + 0.20 * across) - V3.Up * (0.27 + 0.05 * across);
            V3 shoulder = upper.Joint, wrist = shoulder + goes * _h;
            var pose = _arms;
            FigureReach.Arm(_b, _k, pose, s, shoulder, chest.Q, wrist, FigureReach.Elbow(s, shoulder, wrist, chest.Q).Unit + _left * (sign * (front ? 0.2 : 0.45)), null);
            var (a, e) = (pose[FigurePose.On(FigureBone.UpperArmL, s)], pose[FigurePose.On(FigureBone.ForearmL, s)]);
            // Near the ground the palm is flat over it.
            V3 fingers = (fore.Q.Of(-V3.Up) with { Z = 0 }) + _way * 0.4 + _left * (sign * 0.15);
            double near = 1 - FigureFeet.Soft(hand.X.Z - _ground - 0.10 * _h, 0.40 * _h);
            var flat = _links[arm + 2].First.To(_links[arm + 2].Room.Within(fore.Q.Back.After(FigureReach.Hand(s, fingers.Unit, -V3.Up)).Unit), near);
            Hold(arm, 0.004, a, chest.Q.Back.After(upper.Q).Unit);
            Hold(arm + 1, 0.004, e, upper.Q.Back.After(fore.Q).Unit);
            Hold(arm + 2, 0.006, flat, flat);
        }
    }
    private readonly FigurePose _arms = new();

    private void Step(double t, double keeps)
    {
        if ((int)Math.Round(t * Rate) % 4 == 0) Act(t);
        double u = t / Math.Sqrt(_h), push = u < 0.36 ? 1 - Math.Cos(2 * Math.PI * u / 0.36) : 0, lies = FigureFeet.Soft(_down, 0.55);
        double air = 1 - (0.15 + 3.5 * lies + 6 * FigureFeet.Soft(_down - 0.7, 0.6)) * H, joints = Math.Min(0.5, (double.IsNaN(Hits) ? 10 : 34) / Math.Sqrt(_h) * H);
        foreach (var p in _p)
        {
            (p.WasX, p.WasQ) = (p.X, p.Q);
            p.V += _way * (push * 3.2 * Math.Pow(Math.Clamp((p.X.Z - _ground) / (1.3 * _h), 0, 1.4), 1.5) * H) - V3.Up * (9.81 * H);
            p.X += p.V * H;
            p.Turn(p.Spin * H);
        }
        double unit = 9.81 * _tall * H * H;
        foreach (var l in _links)
        {
            Piece a = l.A, b = l.B;
            var now = a.Q.Back.After(b.Q);
            if (l.Firm > 0) Turn(a, b, now, l.Goal, 1 / (l.Firm * unit));
            now = a.Q.Back.After(b.Q);
            var held = l.Room.Within(now);
            if (held != now) Turn(a, b, now, held, 0);
            V3 r = a.Q.Of(l.OnA), s = b.Q.Of(l.OnB), off = a.X + r - b.X - s;
            double far = off.Length;
            if (far < 1e-12) continue;
            V3 n = off / far, by = n * (far / (a.Gives(r, n) + b.Gives(s, n)));
            a.Push(r, -by);
            b.Push(s, by);
        }
        foreach (var (x, y, room) in _apart)
        {
            Piece a = _p[x.Piece], b = _p[y.Piece];
            if ((a.X - b.X).Length > a.Wide + b.Wide + room) continue;
            V3 p = a.Of(x.A), q = b.Of(y.A), d = a.Of(x.B) - p, e = b.Of(y.B) - q;
            var (v, w) = Nearest(p, d, q, e);
            V3 on = p + d * v, at = q + e * w, off = on - at;
            double far = off.Length;
            if (far >= room || far < 1e-9) continue;
            V3 n = off / far, r = on - n * x.Wide - a.X, s = at + n * y.Wide - b.X, by = n * ((room - far) / (a.Gives(r, n) + b.Gives(s, n)));
            a.Push(r, by);
            b.Push(s, -by);
        }
        _met.Clear();
        foreach (var p in _p)
        {
            if (p.X.Z - p.Wide > _ground) continue;
            bool foot = p.Bone is FigureBone.FootL or FigureBone.FootR;
            foreach (V3 own in p.Hull)
            {
                V3 r = p.Q.Of(own);
                double deep = _ground - p.X.Z - r.Z;
                if (deep <= 0) continue;
                double push_ = deep / p.Gives(r, V3.Up);
                p.Push(r, V3.Up * push_);
                r = p.Q.Of(own);
                V3 slips = (p.X + r - p.WasX - p.WasQ.Of(own)) with { Z = 0 };
                double far = slips.Length;
                if (far > 1e-12) { V3 n = slips / far; p.Push(r, n * -Math.Min(far / p.Gives(r, n), (foot ? 0.9 : 0.6) * push_)); }
                _met.Add((p, own));
            }
        }
        foreach (var p in _p)
        {
            p.V = (p.X - p.WasX) / H;
            var d = p.Q.After(p.WasQ.Back);
            p.Spin = new V3(d.X, d.Y, d.Z) * ((d.W < 0 ? -2 : 2) / H);
        }
        // It does not bounce.
        foreach (var (p, own) in _met)
        {
            V3 r = p.Q.Of(own), v = p.V + p.Spin.Cross(r);
            if (v.Z <= 0) continue;
            V3 by = V3.Up * (-v.Z / p.Gives(r, V3.Up));
            p.V += by * p.Light;
            p.Spin += p.Eased(r.Cross(by));
        }
        foreach (var l in _links)
        {
            V3 d = l.B.Spin - l.A.Spin;
            double far = d.Length;
            if (far < 1e-9) continue;
            // No joint of a person turns faster than this.
            double most = 10 / Math.Sqrt(_h), less = Math.Max(far * joints, far - most);
            V3 n = d / far, by = n * (less / (n.Dot(l.A.Eased(n)) + n.Dot(l.B.Eased(n))));
            l.A.Spin += l.A.Eased(by);
            l.B.Spin -= l.B.Eased(by);
        }
        double fastest = 0;
        foreach (var p in _p) { p.V *= air * keeps; p.Spin *= air * keeps; fastest = Math.Max(fastest, p.V.Length + 0.15 * _h * p.Spin.Length); }
        if (_met.Any(m => m.P.Bone is FigureBone.Hips or FigureBone.Spine)) _down = Math.Max(_down, 1e-6);
        if (_down > 0) _down += H / Math.Sqrt(_h);
        if (double.IsNaN(Hits) && _met.Any(m => m.P.Bone is not (FigureBone.FootL or FigureBone.FootR))) Hits = t;
        _calm = _down > 0.55 && fastest < 0.06 * Math.Sqrt(_h) ? _calm + H : 0;
    }

    /// <summary>Turns two pieces against each other, so that the second is on the first as told; the softer it is held, the less.</summary>
    private static void Turn(Piece a, Piece b, SolidTurn now, SolidTurn goal, double soft)
    {
        var d = a.Q.After(goal.After(now.Back)).After(a.Q.Back);
        if (d.W < 0) d = new(-d.X, -d.Y, -d.Z, -d.W);
        double sin = Math.Sqrt(d.X * d.X + d.Y * d.Y + d.Z * d.Z);
        if (sin < 1e-9) return;
        double angle = 2 * Math.Atan2(sin, d.W);
        V3 n = new V3(d.X, d.Y, d.Z) / sin, by = n * (angle / (n.Dot(a.Eased(n)) + n.Dot(b.Eased(n)) + soft));
        a.Turn(-a.Eased(by));
        b.Turn(b.Eased(by));
    }

    /// <summary>Where two straight pieces are nearest to each other, as shares of their lengths.</summary>
    private static (double U, double V) Nearest(V3 p, V3 d, V3 q, V3 e)
    {
        V3 r = p - q;
        double a = Math.Max(1e-12, d.Dot(d)), c = Math.Max(1e-12, e.Dot(e)), f = e.Dot(r), g = d.Dot(r), b = d.Dot(e), below = a * c - b * b;
        double u = below > 1e-12 ? Math.Clamp((b * f - g * c) / below, 0, 1) : 0, v = (b * u + f) / c;
        if (v < 0) (u, v) = (Math.Clamp(-g / a, 0, 1), 0); else if (v > 1) (u, v) = (Math.Clamp((b - g) / a, 0, 1), 1);
        return (u, v);
    }

    // ------------------------------------------------------------------ the pieces as a pose

    private FigurePose Fit()
    {
        var pose = new FigurePose();
        SolidTurn On(int a, int b) => _p[a].Q.Back.After(_p[b].Q).Unit;
        pose[FigureBone.Hips] = _p[Hips].Q;
        pose.Hips = _p[Hips].Joint;
        pose[FigureBone.Spine] = On(Hips, Chest);
        var bent = On(Chest, Head);
        pose[FigureBone.Neck] = _b.Has(FigureBone.Neck) ? SolidTurn.None.To(bent, 0.45) : SolidTurn.None;
        pose[FigureBone.Head] = pose[FigureBone.Neck].Back.After(bent).Unit;
        for (int s = 0; s < 2; s++)
        {
            int arm = Arm + 3 * s, leg = Leg + 3 * s;
            FigureBone B(FigureBone b) => FigurePose.On(b, s);
            pose[B(FigureBone.UpperArmL)] = On(Chest, arm);
            pose[B(FigureBone.ForearmL)] = SolidTurn.About(V3.Right, Math.Clamp(FigureBones.Bend(On(arm, arm + 1), V3.Right), -150, 0));
            var hand = On(arm + 1, arm + 2);
            double twist = Math.Clamp(FigureBones.Bend(hand, V3.Up), -FigureLimits.Twist, FigureLimits.Twist);
            pose.Twist[s] = twist * FigurePose.Sign(s);
            pose[B(FigureBone.HandL)] = FigureLimits.Within(SolidTurn.About(V3.Up, -twist).After(hand).Unit, FigureLimits.Wrist);
            pose[B(FigureBone.ThighL)] = On(Hips, leg);
            pose[B(FigureBone.ShinL)] = SolidTurn.About(V3.Right, Math.Clamp(FigureBones.Bend(On(leg, leg + 1), V3.Right), 0, 150));
            pose[B(FigureBone.FootL)] = On(leg + 1, leg + 2);
            pose[B(FigureBone.ToesL)] = SolidTurn.None;
            // Near the ground the fingers are spread and flat.
            double lies = 1 - FigureFeet.Soft(_p[arm + 2].X.Z - _ground - 0.03 * _h, 0.12 * _h);
            for (int finger = 0; finger < 5; finger++) pose.Curl[s * 5 + finger] = FigureArm.Loose[finger] * (1 - 0.8 * lies);
            pose.Spread[s] = 0.15 + 0.35 * lies;
        }
        return pose;
    }

    /// <summary>Where and which way it sits when it sits up from how it lies: from the back to its feet, from a side as it looks, from the front over the side that is nearer to the viewer.</summary>
    private FigureSpot Sit(FigurePose last)
    {
        var hips = last[FigureBone.Hips];
        V3 front = hips.Of(-V3.Away), head = hips.Of(V3.Up) with { Z = 0 }, side = Side(last);
        V3 looks = (front with { Z = 0 }) * 1.8 - head.Unit * Math.Max(0, front.Z) + side * Math.Max(0, -front.Z);
        if (looks.Length < 0.05) looks = side;
        double yaw = Math.Atan2(looks.X, -looks.Y) * 180 / Math.PI, seat = _ground + _g.Bottom;
        return new FigureSpot(last.Hips with { Z = _ground }, yaw) { Seat = seat, Ahead = _g.Before(seat) };
    }

    /// <summary>The place on the ground under its hips, which goes along with it.</summary>
    public V3 Root(double t) => Pose(t).Hips with { Z = _ground };

    /// <summary>One that gets up lies on the ground with its trunk, and none of its limbs goes through the ground.</summary>
    public void Rests(FigurePose pose, double much)
    {
        if (much <= 0) return;
        // On its way from lying to sitting no leg goes further across the other than it can, and no arm across the chest.
        for (int s = 0; s < 2; s++)
            foreach (var (bone, eases, most) in new[] { (FigureBone.ThighL, 26.0, 35.0), (FigureBone.UpperArmL, 42.0, 56.0) })
            {
                FigureBone it = FigurePose.On(bone, s);
                V3 d = pose[it].Of(-V3.Up);
                double sign = FigurePose.Sign(s), across = -Math.Asin(Math.Clamp(d.X * sign, -1, 1)) * 180 / Math.PI;
                if (across < eases) continue;
                double held = (eases + (most - eases) * (1 - Math.Exp((eases - across) / (most - eases)))) * Math.PI / 180, flat = Math.Sqrt(d.Y * d.Y + d.Z * d.Z);
                if (flat > 1e-6) pose[it] = SolidTurn.Between(d, new V3(-sign * Math.Sin(held), d.Y / flat * Math.Cos(held), d.Z / flat * Math.Cos(held))).After(pose[it]).Unit;
            }
        var laid = _b.Place(pose, _k);
        pose.Hips += V3.Up * (Math.Max(Sinks(laid, Hips, 3), Math.Max(Seat(laid, Leg), Seat(laid, Leg + 3))) * much);
        var p = _b.Place(pose, _k);
        for (int s = 0; s < 2; s++)
        {
            int arm = Arm + 3 * s, leg = Leg + 3 * s;
            V3 shoulder = p.Of(Bone(arm)), elbow = p.Of(Bone(arm + 1)), wrist = p.Of(Bone(arm + 2));
            double deep = Math.Max(0, Sinks(p, arm + 1, 2)) * much, low = Math.Max(0, _ground + 0.046 * _h - elbow.Z) * much, near = (1 - FigureFeet.Soft(wrist.Z + deep - _ground - 0.03 * _h, 0.12 * _h)) * much;
            if (deep > 0 || low > 0 || near > 0)
            {
                var hand = p.TurnOf(Bone(arm + 2));
                V3 fingers = hand.Of(-V3.Up) with { Z = 0 }, to = wrist + V3.Up * deep;
                // The hand lies on its palm or on its back, whichever is nearer; one that stands on its edge stays so.
                double looks = hand.Of(new V3(-FigurePose.Sign(s), 0, 0)).Z, turns = near * FigureFeet.Soft(fingers.Length - 0.1, 0.5) * FigureFeet.Soft(Math.Abs(looks) - 0.1, 0.5);
                var flat = turns <= 0 ? hand : hand.To(FigureReach.Hand(s, fingers.Unit, V3.Up * Math.Sign(looks)), turns);
                // The elbow keeps the side to which it bends: a straight arm would let it change over all at once.
                V3 points = p.TurnOf(Bone(arm)).Of(V3.Away) + V3.Up * (low * 8 / _h);
                var on = _b.Has(FigurePose.On(FigureBone.ShoulderL, s)) ? p.TurnOf(FigurePose.On(FigureBone.ShoulderL, s)) : p.ChestTurn;
                for (int k = 0; k < 4; k++)
                {
                    FigureReach.Arm(_b, _k, pose, s, shoulder, on, to, points, flat);
                    if (Sinks(_b.Place(pose, _k), arm + 1, 2) is var still && still < 1e-4 * _h) break;
                    else to += V3.Up * (still * much);
                }
            }
            V3 hip = p.Of(Bone(leg)), knee = p.Of(Bone(leg + 1)), ankle = p.Of(Bone(leg + 2));
            double thick = 0.072 * _h;
            (deep, low) = (Math.Max(0, Sinks(p, leg + 1, 2)) * much, Math.Max(0, _ground + thick - knee.Z) * much);
            if (deep > 0 || low > 0)
            {
                var foot = pose[Bone(leg + 2)];
                V3 to = ankle + V3.Up * deep, points = p.TurnOf(Bone(leg)).Of(-V3.Away);
                double goal = knee.Z + low;
                for (int k = 0; k < 5; k++)
                {
                    FigureReach.Leg(_b, _k, pose, s, hip, p.TurnOf(FigureBone.Hips), new FigureStep(to, 0), points);
                    if (goal - _b.Place(pose, _k).Of(Bone(leg + 1)).Z is var still && still < 1e-4 * _h) break;
                    else (to, points) = (to + V3.Up * (0.6 * still), points + V3.Up * (4 * still / _h));
                }

                pose[Bone(leg + 2)] = foot;
            }
        }
    }

    /// <summary>How deep a thigh is in the ground: one that lies level carries the body with all of itself, one that points down only with its upper end.</summary>
    private double Seat(FigurePlaces p, int leg)
    {
        V3 joint = p.Of(Bone(leg));
        var turn = p.TurnOf(Bone(leg));
        double low = double.MaxValue, end = double.MaxValue, half = -0.5 * _b.Thigh * _k, level = FigureFeet.Soft(0.55 - Math.Abs(turn.Of(V3.Up).Z), 0.35);
        foreach (V3 own in _p[leg].Hull)
        {
            double at = (joint + turn.Of(own + _p[leg].Middle)).Z;
            if (own.Z + _p[leg].Middle.Z > half) low = Math.Min(low, at);
            else end = Math.Min(end, at);
        }
        return Math.Max(_ground - low, Math.Max(0, _ground - end) * level);
    }

    /// <summary>How deep the deepest point of its body, or of some parts of it, is in the ground (below 0: how far it is over it).</summary>
    public double Sinks(FigurePlaces p, int first = 0, int many = 15)
    {
        double low = double.MaxValue;
        for (int k = first; k < first + many; k++)
        {
            V3 joint = k == Chest ? p.Chest : p.Of(Bone(k));
            var turn = k == Chest ? p.ChestTurn : p.TurnOf(Bone(k));
            foreach (V3 own in _p[k].Hull) low = Math.Min(low, (joint + turn.Of(own + _p[k].Middle)).Z);
        }
        return _ground - low;
    }
}
