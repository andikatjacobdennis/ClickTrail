namespace ClickTrail.Core.Video;

/// <summary>
/// How a figure stands at one moment: where its hips are in the scene, and how each bone is turned on the one it hangs on.
/// All zero is a figure that stands upright with hanging arms, its palms at its thighs; that is the same for every figure,
/// however it stood when it was made.
/// </summary>
internal sealed class FigurePose
{
    public const int Bones = (int)FigureBone.ToesR + 1;
    public V3 Hips;
    /// <summary>The turns on the bone before; that of the hips is the turn in the scene.</summary>
    public readonly SolidTurn[] Turns = Enumerable.Repeat(SolidTurn.None, Bones).ToArray();
    /// <summary>How far each forearm is turned about itself, in degrees: 90 has the palm in front, −90 the back of the hand.</summary>
    public readonly double[] Twist = new double[2];
    /// <summary>How far each finger is closed (0 straight, 1 in the palm; a thumb below 0 stands away): five of the left hand, five of the right.</summary>
    public readonly double[] Curl = new double[10];
    /// <summary>How far the fingers of each hand are apart (0 to 1).</summary>
    public readonly double[] Spread = new double[2];

    public SolidTurn this[FigureBone b] { get => Turns[(int)b]; set => Turns[(int)b] = value; }
    /// <summary>The same bone of the other side: 0 is left, 1 right.</summary>
    public static FigureBone On(FigureBone left, int side) => side == 0 ? left : left == FigureBone.EyeL ? FigureBone.EyeR : left + 8;
    /// <summary>1 for what lies on the left, −1 on the right.</summary>
    public static double Sign(int side) => side == 0 ? 1 : -1;

    public FigurePose Copy()
    {
        var made = new FigurePose { Hips = Hips };
        Turns.CopyTo(made.Turns, 0);
        Twist.CopyTo(made.Twist, 0);
        Curl.CopyTo(made.Curl, 0);
        Spread.CopyTo(made.Spread, 0);
        return made;
    }

    /// <summary>Goes part of the way to another pose, with some of its bones.</summary>
    public void Go(FigurePose to, double share, params FigureBone[] bones)
    {
        if (share <= 0) return;
        foreach (var b in bones) this[b] = share >= 1 ? to[b] : this[b].To(to[b], share);
    }

    public static readonly FigureBone[] Trunk = { FigureBone.Spine, FigureBone.Neck, FigureBone.Head };
    public static readonly FigureBone[] ArmL = { FigureBone.ShoulderL, FigureBone.UpperArmL, FigureBone.ForearmL, FigureBone.HandL }, ArmR = ArmL.Select(b => On(b, 1)).ToArray();
    public static readonly FigureBone[] LegL = { FigureBone.ThighL, FigureBone.ShinL, FigureBone.FootL, FigureBone.ToesL }, LegR = LegL.Select(b => On(b, 1)).ToArray();

    /// <summary>One arm goes part of the way to that of another pose, with its hand and fingers.</summary>
    public void GoArm(int side, FigurePose to, double share)
    {
        if (share <= 0) return;
        Go(to, share, side == 0 ? ArmL : ArmR);
        Twist[side] += (to.Twist[side] - Twist[side]) * share;
        Spread[side] += (to.Spread[side] - Spread[side]) * share;
        for (int f = side * 5; f < side * 5 + 5; f++) Curl[f] += (to.Curl[f] - Curl[f]) * share;
    }

    public static FigurePose Mixed(FigurePose a, FigurePose b, double share)
    {
        var made = a.Copy();
        made.Hips = a.Hips.To(b.Hips, share);
        for (int k = 0; k < Bones; k++) made.Turns[k] = share <= 0 ? a.Turns[k] : share >= 1 ? b.Turns[k] : a.Turns[k].To(b.Turns[k], share);
        for (int k = 0; k < 2; k++) (made.Twist[k], made.Spread[k]) = (a.Twist[k] + (b.Twist[k] - a.Twist[k]) * share, a.Spread[k] + (b.Spread[k] - a.Spread[k]) * share);
        for (int k = 0; k < 10; k++) made.Curl[k] = a.Curl[k] + (b.Curl[k] - a.Curl[k]) * share;
        return made;
    }

    /// <summary>Left and right are swapped, as in a mirror.</summary>
    public FigurePose Mirrored()
    {
        var made = new FigurePose { Hips = Hips with { X = -Hips.X } };
        foreach (var b in Enum.GetValues<FigureBone>()) made[Other(b)] = this[b].Mirrored;
        for (int s = 0; s < 2; s++)
        {
            (made.Twist[s], made.Spread[s]) = (Twist[1 - s], Spread[1 - s]);
            for (int f = 0; f < 5; f++) made.Curl[s * 5 + f] = Curl[(1 - s) * 5 + f];
        }
        return made;
    }

    public static FigureBone Other(FigureBone b) => b switch { FigureBone.EyeL => FigureBone.EyeR, FigureBone.EyeR => FigureBone.EyeL, >= FigureBone.ShoulderR => b - 8, >= FigureBone.ShoulderL => b + 8, _ => b };
}

/// <summary>A foot as it stands on the ground: measured from the ankle, in the measure of its figure.</summary>
/// <param name="High">How high the ankle is over the sole.</param>
/// <param name="Heel">How far the heel is behind it.</param>
/// <param name="Ball">How far in front of it the ball of the foot is, on which it rolls off.</param>
/// <param name="Tip">How far in front of it the toes end.</param>
/// <param name="Half">Half its width.</param>
internal sealed record FigureFoot(double High, double Heel, double Ball, double Tip, double Half);

/// <summary>A pose worked out: where every moved joint is in the scene and how it is turned from standing upright.</summary>
internal sealed class FigurePlaces
{
    public required FigureBones Bones { get; init; }
    public required double Scale { get; init; }
    public required SolidTurn[] Turns { get; init; }
    public required V3[] Places { get; init; }

    public V3 Of(FigureBone b) => Bones.Number(b) is >= 0 and var k ? Places[k] : V3.Zero;
    public SolidTurn TurnOf(FigureBone b) => Bones.Number(b) is >= 0 and var k ? Turns[k] : SolidTurn.None;
    /// <summary>A place that is fixed to a bone, given from its joint in the figure's upright directions.</summary>
    public V3 On(FigureBone b, V3 from) => Of(b) + TurnOf(b).Of(from);
    /// <summary>The top of the spine, where the arms and the neck begin.</summary>
    public V3 Chest => Places[Bones.ChestAt];
    public SolidTurn ChestTurn => Turns[Bones.ChestAt];
    /// <summary>The middle of a hand's palm.</summary>
    public V3 Palm(int side) => On(FigurePose.On(FigureBone.HandL, side), Bones.PalmAt(side) * Scale);
    public V3 Tip(int side, int finger) => Bones.Tips[side * 5 + finger] is { } t ? Places[t.Mover] + Turns[t.Mover].Of(t.At * Scale) : Palm(side);
}

/// <summary>
/// The bones of one figure: which joint each of them is, how long they are, and how they were turned when the figure was made.
/// It puts a <see cref="FigurePose"/>, which is the same for all figures, onto this one's joints.
/// </summary>
internal sealed partial class FigureBones
{
    /// <summary>A joint that is turned.</summary>
    /// <param name="Rest">Where it was when the figure was made, standing upright on the ground and looking to the front.</param>
    /// <param name="Align">How its bone was turned then, from hanging or standing straight.</param>
    /// <param name="Offset">Where it is on the one before, when that stands straight.</param>
    /// <param name="Share">How much of its bone's turn it takes: a spine shares it out among its joints.</param>
    /// <param name="Twist">How much of the forearm's turn about itself it takes.</param>
    /// <param name="Straight">How far a finger was bent there.</param>
    /// <param name="Fan">How far it pointed to the side of the little finger.</param>
    internal sealed record Mover(int Joint, int Parent, V3 Rest, SolidTurn Align, V3 Offset, FigureBone Bone, double Share = 1, double Twist = 0, int Finger = -1, int Segment = 0, double Straight = 0, double Fan = 0);

    public SolidSkeleton Skeleton { get; }
    public IReadOnlyList<Mover> Movers => _movers;
    private readonly List<Mover> _movers = new();
    private readonly int[] _number = Enumerable.Repeat(-1, FigurePose.Bones).ToArray();
    /// <summary>For every joint of the skeleton the moved one it goes with.</summary>
    private readonly int[] _owner;
    private readonly Placing[] _rest;
    /// <summary>From the model's own directions to a figure that stands upright on the ground and looks to the front.</summary>
    public Placing Stand { get; }
    public int ChestAt { get; private set; }
    /// <summary>The ends of the fingers, on their last joints.</summary>
    public (int Mover, V3 At)?[] Tips { get; } = new (int, V3)?[10];
    public FigureFoot Foot { get; private set; } = new(0.05, 0.03, 0.08, 0.12, 0.03);
    /// <summary>How tall it is.</summary>
    public double Tall { get; }
    /// <summary>Half as wide as its hips are.</summary>
    public double Side { get; private set; }
    /// <summary>The top of its head over the joint of the head.</summary>
    public double Crown { get; private set; }

    public int Number(FigureBone b) => _number[(int)b];
    public bool Has(FigureBone b) => Number(b) >= 0;
    public int OwnerOf(int joint) => _owner[joint];
    public bool Hands => Tips.Any(t => t is not null);

    public double Upper { get; }
    public double Fore { get; }
    public double Thigh { get; }
    public double Shin { get; }
    /// <summary>From the wrist to the middle of the palm.</summary>
    public V3 PalmAt(int side) => new V3(-FigurePose.Sign(side) * 0.012 / 1.7 * Tall, 0, -_palm);
    private readonly double _palm;
    public double HandLong { get; }
    /// <summary>How high the hips are over the ground when it stands with straight legs.</summary>
    public double HipsHigh { get; }
    /// <summary>How far the ankle is under the joint of the hips with a straight leg, and how far that joint is from the hips.</summary>
    public V3 LegAt(int side) => _movers[Number(FigurePose.On(FigureBone.ThighL, side))].Offset;
    public double Leg => Thigh + Shin;

    /// <param name="found">The joints that are its bones (see <see cref="FigureNames.Find"/>).</param>
    /// <param name="low">The lowest and highest point of the model, in its own directions.</param>
    public FigureBones(SolidSkeleton skeleton, IReadOnlyDictionary<string, int> found, (double Low, double High) low)
    {
        // Joints along a forearm that take its turn about itself, so that the skin at the wrist is not wrung.
        var turning = FigureNames.Turning(skeleton);
        Skeleton = skeleton;
        _rest = skeleton.Pose();
        int J(FigureBone b) => found.GetValueOrDefault(FigureNames.Word(b), -1);
        List<int> Up(int joint) { var all = new List<int>(); for (int k = joint; k >= 0; k = skeleton.Joints[k].Parent) all.Add(k); return all; }
        int Shared(params int[] joints) { var sets = joints.Select(Up).ToList(); return sets[0].FirstOrDefault(k => sets.All(s => s.Contains(k)), -1); }
        int hips = J(FigureBone.Hips), thighL = J(FigureBone.ThighL), thighR = J(FigureBone.ThighR), head = J(FigureBone.Head), armL = J(FigureBone.UpperArmL), armR = J(FigureBone.UpperArmR);
        int shared = Shared(thighL, thighR, head);
        if (shared < 0) shared = 0;
        if (hips < 0 || !Up(shared).Contains(hips)) hips = shared;
        int chest = Shared(armL, armR, head);
        if (chest < 0) chest = hips;

        // Upright, on the ground, looking to the front: which way that is, its hips say.
        V3 left = _rest[thighL].At - _rest[thighR].At, front = left.Cross(V3.Up);
        double yaw = Math.Atan2(front.X, -front.Y) * 180 / Math.PI;
        var turned = Placing.Turned(V3.Up, -yaw);
        V3 middle = turned.Of((_rest[thighL].At + _rest[thighR].At) / 2);
        Stand = turned with { At = new(-middle.X, -middle.Y, -low.Low) };
        Tall = Math.Max(1e-6, low.High - low.Low);
        V3 Of(int joint) => Stand.Of(_rest[joint].At);

        _owner = Enumerable.Repeat(-1, skeleton.Joints.Count).ToArray();
        int Add(int joint, int parent, SolidTurn align, FigureBone bone, double share = 1, double twist = 0, int finger = -1, int segment = 0, double straight = 0, double fan = 0)
        {
            V3 at = Of(joint), off = parent < 0 ? V3.Zero : _movers[parent].Align.Back.Of(at - _movers[parent].Rest);
            _movers.Add(new Mover(joint, parent, at, align, off, bone, share, twist, finger, segment, straight, fan));
            _owner[joint] = _movers.Count - 1;
            if (finger < 0) _number[(int)bone] = _movers.Count - 1;
            return _movers.Count - 1;
        }
        int Chain(List<int> joints, int parent, FigureBone bone) { foreach (int j in joints) parent = Add(j, parent, SolidTurn.None, bone, 1.0 / joints.Count); return parent; }
        List<int> Between(int above, int below) { var up = Up(below); int end = up.IndexOf(above); return end < 0 ? new() : up.Take(end).Skip(1).Reverse().ToList(); }

        int root = Add(hips, -1, SolidTurn.None, FigureBone.Hips);
        var spine = chest == hips ? new List<int>() : Between(hips, chest).Append(chest).ToList();
        ChestAt = Chain(spine, root, FigureBone.Spine);
        int neck = Chain(Between(chest, head), ChestAt, FigureBone.Neck);
        int skull = Add(head, neck, SolidTurn.None, FigureBone.Head);
        foreach (var b in new[] { FigureBone.Jaw, FigureBone.EyeL, FigureBone.EyeR }) if (J(b) >= 0 && _owner[J(b)] < 0) Add(J(b), skull, SolidTurn.None, b);
        V3 down = -V3.Up;
        for (int s = 0; s < 2; s++)
        {
            FigureBone B(FigureBone b) => FigurePose.On(b, s);
            double sign = FigurePose.Sign(s);
            int upper = J(B(FigureBone.UpperArmL)), fore = J(B(FigureBone.ForearmL)), hand = J(B(FigureBone.HandL)), collar = J(B(FigureBone.ShoulderL));
            if (collar < 0) collar = Between(chest, upper).LastOrDefault(-1);
            int arm = collar >= 0 && _owner[collar] < 0 ? Add(collar, ChestAt, SolidTurn.None, B(FigureBone.ShoulderL)) : ChestAt;
            var a1 = SolidTurn.Between(down, Of(fore) - Of(upper));
            var a2 = SolidTurn.Between(a1.Of(down), Of(hand) - Of(fore)).After(a1);
            var turns = turning.Where(j => j != fore && Up(j).Contains(fore) && !Up(j).Contains(hand) && _owner[j] < 0).ToList();
            V3 lower = Of(hand) - Of(fore);
            double Along(int j) => Math.Clamp((Of(j) - Of(fore)).Dot(lower) / Math.Max(1e-12, lower.Dot(lower)), 0, 1);
            double most = turns.Count > 0 ? turns.Max(Along) : 0, now = 0.1;
            // The last of them has the whole turn, those before it as much of it as they are on the way there.
            double Turned(int j) => most < 0.05 ? 1 : 0.1 + 0.9 * Along(j) / most;
            arm = Add(upper, arm, a1, B(FigureBone.UpperArmL));
            int elbow = arm = Add(fore, arm, a2, B(FigureBone.ForearmL), 1, turns.Count > 0 ? 0.1 : 0.5);
            var way = Between(fore, hand).Where(turns.Contains).ToList();
            foreach (int j in way) { arm = Add(j, arm, a2, B(FigureBone.ForearmL), 0, Turned(j) - now); now = Turned(j); }
            foreach (int j in turns.Except(way)) Add(j, elbow, a2, B(FigureBone.ForearmL), 0, Turned(j) - 0.1);
            _number[(int)B(FigureBone.ForearmL)] = elbow;
            // Which way the palm looked is told by where the fingers begin.
            int[] roots = FigureNames.Fingers.Select(f => found.GetValueOrDefault(f + "LR"[s], -1)).ToArray();
            var a3 = a2;
            int mid = new[] { roots[2], roots[3], roots[1] }.FirstOrDefault(r => r >= 0, -1);
            if (mid >= 0 && roots[1] >= 0 && Math.Max(roots[4], roots[3]) is >= 0 and var small)
            {
                V3 along = (Of(mid) - Of(hand)).Unit, thumbward = Of(roots[1]) - Of(small);
                thumbward = (thumbward - along * along.Dot(thumbward)).Unit;
                // Hanging, the fingers point down and the thumb is in front.
                a3 = SolidTurn.Of(new Placing(-thumbward.Cross(-along), -thumbward, -along, V3.Zero));
            }
            arm = Add(hand, arm, a3, B(FigureBone.HandL), 1, turns.Count > 0 ? 1 - now : 0.5);
            for (int f = 0; f < 5; f++)
            {
                int joint = roots[f], on = arm, segment = 0;
                if (joint < 0 || _owner[joint] >= 0) continue;
                double before = 0, fan = 0;
                while (joint >= 0 && segment < 4)
                {
                    int next = Enumerable.Range(0, skeleton.Joints.Count).FirstOrDefault(j => skeleton.Joints[j].Parent == joint, -1);
                    V3 along = next >= 0 ? a3.Back.Of(Of(next) - Of(joint)).Unit : V3.Zero;
                    // How far it was bent when it was made: that much less makes it straight.
                    double bent = next >= 0 && f > 0 ? Math.Atan2(-along.X * sign, -along.Z) * 180 / Math.PI : before;
                    if (next >= 0 && f > 0 && segment == 0) fan = Math.Atan2(along.Y, -along.Z) * 180 / Math.PI;
                    on = Add(joint, on, a3, B(FigureBone.HandL), 1, 0, f, segment, f == 0 ? 0 : bent - before, fan);
                    before = bent;
                    if (next < 0) { Tips[s * 5 + f] = (on, (segment > 0 ? _movers[on].Offset * 0.8 : V3.Up * -0.02 * Tall)); break; }
                    if (skeleton.Joints.Count(j => j.Parent == next) == 0 && segment >= 2) { Tips[s * 5 + f] = (on, a3.Back.Of(Of(next) - Of(joint))); _owner[next] = on; break; }
                    (joint, segment) = (next, segment + 1);
                }
            }
            int thigh = J(B(FigureBone.ThighL)), shin = J(B(FigureBone.ShinL)), foot = J(B(FigureBone.FootL)), toes = J(B(FigureBone.ToesL));
            var l1 = SolidTurn.Between(down, Of(shin) - Of(thigh));
            var l2 = SolidTurn.Between(l1.Of(down), Of(foot) - Of(shin)).After(l1);
            V3 ahead = toes >= 0 ? Of(toes) - Of(foot) : -V3.Away;
            var l3 = SolidTurn.About(V3.Up, Math.Atan2(ahead.X, -ahead.Y) * 180 / Math.PI);
            int leg = Add(thigh, root, l1, B(FigureBone.ThighL));
            leg = Add(shin, leg, l2, B(FigureBone.ShinL));
            leg = Add(foot, leg, l3, B(FigureBone.FootL));
            if (toes >= 0 && _owner[toes] < 0) Add(toes, leg, l3, B(FigureBone.ToesL));
        }
        for (int k = 0; k < _owner.Length; k++) if (_owner[k] < 0) _owner[k] = skeleton.Joints[k].Parent is >= 0 and var p ? _owner[p] : 0;
        for (int k = 0; k < _owner.Length; k++) if (_owner[k] < 0) _owner[k] = 0;
        double Long(FigureBone b) => _movers[Number(b)].Offset.Length;
        (Upper, Fore, Thigh, Shin) = (Long(FigureBone.ForearmL), (Of(J(FigureBone.HandL)) - Of(J(FigureBone.ForearmL))).Length, Long(FigureBone.ShinL), Long(FigureBone.FootL));
        HandLong = Tips[2] is { } tip ? (_movers[tip.Mover].Rest + _movers[tip.Mover].Align.Of(tip.At) - Of(J(FigureBone.HandL))).Length : 0.105 * Tall;
        _palm = HandLong * 0.42;
        Crown = Tall - _movers[skull].Rest.Z;
        Side = LegAt(0).X + 0.05 * Tall;
        double ankle = Of(J(FigureBone.FootL)).Z;
        Foot = new(ankle, ankle * 0.7, Has(FigureBone.ToesL) ? -_movers[Number(FigureBone.ToesL)].Offset.Y : 0.08 * Tall, 0.12 * Tall, 0.03 * Tall);
        HipsHigh = -LegAt(0).Z + Leg + ankle;
    }

    /// <summary>Its feet and the width of its hips, measured on the meshes that hang on its joints.</summary>
    public void Measure(IEnumerable<SolidSkin> skins)
    {
        double heel = 0, tip = 0, half = 0, low = double.MaxValue, side = 0;
        int footAt = Number(FigureBone.FootL), toesAt = Number(FigureBone.ToesL);
        V3 ankle = _movers[footAt].Rest;
        var back = _movers[footAt].Align.Back;
        double from = _movers[Number(FigureBone.ThighL)].Rest.Z - 0.06 * Tall, to = _movers[0].Rest.Z + 0.06 * Tall;
        foreach (var skin in skins)
            for (int p = 0; p < skin.Points.Length / SolidMesh.Stride; p++)
            {
                int main = p * 4;
                for (int k = main + 1; k < p * 4 + 4; k++) if (skin.Shares[k] > skin.Shares[main]) main = k;
                int bone = skin.Follows[main], owner = _owner[skin.Bones[bone]];
                V3 at = Stand.Of(_rest[skin.Bones[bone]].After(skin.Back[bone]).Of(new(skin.Points[p * SolidMesh.Stride], skin.Points[p * SolidMesh.Stride + 1], skin.Points[p * SolidMesh.Stride + 2])));
                if (owner == footAt || owner == toesAt && toesAt >= 0)
                {
                    var q = back.Of(at - ankle);
                    (heel, tip, half, low) = (Math.Max(heel, q.Y), Math.Max(tip, -q.Y), Math.Max(half, Math.Abs(q.X)), Math.Min(low, q.Z));
                }
                else if (at.Z > from && at.Z < to && _movers[owner].Bone is FigureBone.Hips or FigureBone.Spine or FigureBone.ThighL or FigureBone.ThighR) side = Math.Max(side, Math.Abs(at.X));
            }
        if (low < double.MaxValue) Foot = Foot with { High = Math.Max(0.005 * Tall, -low), Heel = Math.Max(0.01 * Tall, heel), Tip = Math.Max(0.05 * Tall, tip), Half = half, Ball = Has(FigureBone.ToesL) ? Foot.Ball : tip * 0.68 };
        if (side > 0) Side = side;
    }

    // ------------------------------------------------------------------ a pose on these joints

    private static readonly double[] Closing = { 72, 96, 62, 20 }, Gripping = { 26, 42, 58, 20 };

    /// <summary>How a joint is turned on the one before, in a pose.</summary>
    private SolidTurn Local(FigurePose p, Mover m)
    {
        int side = m.Bone >= FigureBone.ShoulderR ? 1 : 0;
        double sign = FigurePose.Sign(side);
        if (m.Finger < 0)
        {
            var own = m.Share switch { >= 1 => p[m.Bone], <= 0 => SolidTurn.None, _ => SolidTurn.None.To(p[m.Bone], m.Share) };
            if (m.Twist <= 0) return own;
            var about = SolidTurn.About(V3.Up, p.Twist[side] * m.Twist * sign);
            return m.Bone is FigureBone.HandL or FigureBone.HandR ? about.After(own) : own.After(about);
        }
        double closed = p.Curl[side * 5 + m.Finger];
        if (m.Finger == 0)
        {
            V3 along = new V3(-0.25 * sign, -0.72, -0.65).Unit, toward = new(-0.75 * sign, 0.6, -0.1);
            return SolidTurn.About(along.Cross(toward), closed * Gripping[m.Segment]);
        }
        var bend = SolidTurn.About(V3.Away, sign * (Math.Max(0, closed) * Closing[m.Segment] - m.Straight));
        // Fingers that hang are nearly side by side, however they were held when the figure was made.
        return SolidTurn.About(V3.Right, m.Segment > 0 ? m.Fan : (m.Finger - 2.2) * (2.2 + 9 * p.Spread[side])).After(bend).After(SolidTurn.About(V3.Right, -m.Fan));
    }

    /// <summary>Where all its joints are in a pose.</summary>
    /// <param name="scale">How many times larger it is in the scene than it was made.</param>
    public FigurePlaces Place(FigurePose p, double scale)
    {
        var turns = new SolidTurn[_movers.Count];
        var places = new V3[_movers.Count];
        for (int k = 0; k < turns.Length; k++)
        {
            var m = _movers[k];
            var local = Local(p, m);
            if (m.Parent < 0) (turns[k], places[k]) = (local, p.Hips);
            else (turns[k], places[k]) = (turns[m.Parent].After(local).Unit, places[m.Parent] + turns[m.Parent].Of(m.Offset * scale));
        }
        return new FigurePlaces { Bones = this, Scale = scale, Turns = turns, Places = places };
    }

    /// <summary>Where one of its joints is in a pose, without working out all the others.</summary>
    public V3 At(FigurePose p, double scale, FigureBone bone)
    {
        int k = Number(bone);
        if (k < 0) return p.Hips;
        Span<int> way = stackalloc int[24];
        int n = 0;
        for (int m = k; m >= 0 && n < way.Length; m = _movers[m].Parent) way[n++] = m;
        var turn = SolidTurn.None;
        V3 at = p.Hips;
        for (int i = n - 1; i >= 0; i--)
        {
            var m = _movers[way[i]];
            if (m.Parent >= 0) at += turn.Of(m.Offset * scale);
            turn = turn.After(Local(p, m)).Unit;
        }
        return at;
    }

    /// <summary>The placing of every joint of the skeleton, for its meshes (see <see cref="SolidMesh.Posed"/>).</summary>
    /// <param name="moved">How movements of its own file have its joints at this moment, and how much of each there is: those that are no bones of a figure (a cape, a tail) go on with them.</param>
    /// <param name="turned">Joints that are turned besides, as told of the figure when it stands upright and looks to the front.</param>
    public Placing[] Joints(FigurePlaces at, IReadOnlyList<(Placing[] Joints, double Share)>? moved = null, IReadOnlyDictionary<int, SolidTurn>? turned = null)
    {
        double k = at.Scale;
        var own = new Placing[_movers.Count];
        for (int m = 0; m < own.Length; m++)
        {
            var turn = at.Turns[m].After(_movers[m].Align.Back).Placing;
            own[m] = (turn with { At = at.Places[m] }).After(Placing.Moved(_movers[m].Rest * -k)).After(Placing.Sized(k, k, k)).After(Stand);
        }
        var made = new Placing[_rest.Length];
        for (int j = 0; j < made.Length; j++)
        {
            int o = _owner[j], on = _movers[o].Joint;
            made[j] = own[o].After(_rest[j]);
            if (moved is null || on == j || on < 0) continue;
            var hangs = _rest[on].Back.After(_rest[j]);
            foreach (var (joints, share) in moved) hangs = Between(hangs, joints[on].Back.After(joints[j]), share);
            made[j] = own[o].After(_rest[on]).After(hangs);
        }
        if (turned is null) return made;
        var stand = SolidTurn.Of(Stand);
        // Each joint comes after the one it hangs on: so what hangs on a turned one goes along, and is then turned itself.
        foreach (var (j, turn) in turned.OrderBy(x => x.Key))
        {
            var now = SolidTurn.Of(made[j]).After(SolidTurn.Of(_rest[j]).Back);
            var by = now.After(stand.Back).After(turn).After(stand).After(now.Back).Unit;
            V3 about = made[j].At;
            var goes = by.Placing with { At = about - by.Of(about) };
            for (int i = j; i < made.Length; i++) if (_owner[i] == _owner[j] && Hangs(i, j)) made[i] = goes.After(made[i]);
        }
        return made;
    }

    /// <summary>What hangs on a joint is under it.</summary>
    public bool HangsDown(int joint)
    {
        var ends = Enumerable.Range(0, _rest.Length).Where(j => Skeleton.Joints[j].Parent == joint).ToList();
        V3 at = Stand.Of(_rest[joint].At), way = ends.Count > 0 ? ends.Select(j => Stand.Of(_rest[j].At)).Aggregate((a, b) => a + b) / ends.Count - at : Skeleton.Joints[joint].Parent is >= 0 and var on ? at - Stand.Of(_rest[on].At) : V3.Zero;
        return way.Length > 1e-9 && way.Unit.Z < -0.5;
    }

    /// <summary>A joint is another one, or hangs on it.</summary>
    private bool Hangs(int joint, int on) { for (int k = joint; k >= on; k = Skeleton.Joints[k].Parent) if (k == on) return true; return false; }

    private static Placing Between(Placing a, Placing b, double share)
    {
        if (share <= 0) return a;
        if (share >= 1) return b;
        var turn = SolidTurn.Of(a).To(SolidTurn.Of(b), share).Placing;
        double L(V3 x, V3 y) => x.Length + (y.Length - x.Length) * share;
        return new Placing(turn.A * L(a.A, b.A), turn.B * L(a.B, b.B), turn.C * L(a.C, b.C), a.At.To(b.At, share));
    }

    /// <summary>The pose a movement of the file has at a moment, as one that every figure can take up.</summary>
    /// <param name="joints">Where the joints are in it (see <see cref="SolidSkeleton.Pose"/>).</param>
    /// <param name="scale">The size of the figure that takes it up.</param>
    public FigurePose Read(Placing[] joints, double scale)
    {
        var pose = new FigurePose();
        var stand = SolidTurn.Of(Stand);
        var turns = new SolidTurn[_movers.Count];
        for (int k = 0; k < turns.Length; k++)
        {
            var m = _movers[k];
            if (m.Joint < 0) { turns[k] = m.Parent < 0 ? SolidTurn.None : turns[m.Parent]; continue; }
            // How far it is turned from when it was made, and from standing upright.
            turns[k] = stand.After(SolidTurn.Of(joints[m.Joint])).After(SolidTurn.Of(_rest[m.Joint]).Back).After(stand.Back).After(m.Align).Unit;
            var local = m.Parent < 0 ? turns[k] : turns[m.Parent].Back.After(turns[k]).Unit;
            int side = m.Bone >= FigureBone.ShoulderR ? 1 : 0;
            double sign = FigurePose.Sign(side);
            if (m.Finger >= 0)
            {
                double at = m.Finger == 0 ? m.Segment == 1 ? local.Degrees / Gripping[1] : 0 : m.Segment == 1 ? (Bend(local, V3.Away) * sign + m.Straight) / Closing[1] : 0;
                if (m.Segment == 1) pose.Curl[side * 5 + m.Finger] = Math.Clamp(at, 0, 1);
                continue;
            }
            if (m.Share < 1 && m.Share > 0) pose[m.Bone] = pose[m.Bone].After(local).Unit;
            else if (m.Share > 0) pose[m.Bone] = local;
        }
        pose.Hips = Stand.Of(joints[_movers[0].Joint].At) * scale;
        for (int s = 0; s < 2; s++)
        {
            // What the forearm and the hand are turned about themselves is one turn, shared out between them.
            FigureBone fore = FigurePose.On(FigureBone.ForearmL, s), hand = FigurePose.On(FigureBone.HandL, s);
            if (Number(fore) is >= 0 and var e && Number(hand) is >= 0 and var h && _movers[h].Joint >= 0) pose[hand] = turns[e].Back.After(turns[h]).Unit;
            double a = Bend(pose[fore], V3.Up), b = Bend(pose[hand], V3.Up);
            pose[fore] = pose[fore].After(SolidTurn.About(V3.Up, -a)).Unit;
            pose[hand] = SolidTurn.About(V3.Up, -b).After(pose[hand]).Unit;
            pose.Twist[s] = (a + b) * FigurePose.Sign(s);
        }
        return pose;
    }

    /// <summary>How far a turning goes about one direction, in degrees.</summary>
    internal static double Bend(SolidTurn t, V3 about)
    {
        double along = t.X * about.X + t.Y * about.Y + t.Z * about.Z, a = 2 * Math.Atan2(along, t.W) * 180 / Math.PI;
        return a > 180 ? a - 360 : a < -180 ? a + 360 : a;
    }
}
