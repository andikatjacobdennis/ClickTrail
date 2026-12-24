using System.Collections.Concurrent;

namespace ClickTrail.Core.Video;

/// <summary>The measures of a figure that is made by code, in metres.</summary>
internal sealed record FigureBuild(string Name)
{
    public double Ankle { get; init; } = 0.085;
    public double Knee { get; init; } = 0.47;
    public double HipJoint { get; init; } = 0.86;
    public double Hips { get; init; } = 0.905;
    public double Waist { get; init; } = 0.995;
    public double Chest { get; init; } = 1.13;
    public double Shoulder { get; init; } = 1.272;
    public double Neck { get; init; } = 1.335;
    public double Head { get; init; } = 1.425;
    /// <summary>The middle of the head, and how large it is (1: 0.28 high).</summary>
    public double Skull { get; init; } = 1.55;
    public double HeadSize { get; init; } = 1.09;
    public double EyeSize { get; init; } = 1;
    public double HipX { get; init; } = 0.086;
    public double ShoulderX { get; init; } = 0.166;
    public double Upper { get; init; } = 0.27;
    public double Fore { get; init; } = 0.245;
    public double HandSize { get; init; } = 1;
    /// <summary>How thick its limbs are, how wide its trunk is and how large its shoes are.</summary>
    public double Limb { get; init; } = 1;
    public double Girth { get; init; } = 1;
    public double Shoe { get; init; } = 1;

    /// <summary>The same build for a body of another height, a little slimmer: where a model's is not known.</summary>
    public FigureBuild Sized(double tall)
    {
        double k = tall / 1.73;
        return this with
        {
            Name = $"{Name} {tall:0.000}", Ankle = Ankle * k, Knee = Knee * k, HipJoint = HipJoint * k, Hips = Hips * k, Waist = Waist * k, Chest = Chest * k, Shoulder = Shoulder * k, Neck = Neck * k, Head = Head * k, Skull = Skull * k,
            HeadSize = HeadSize * k * 0.8, HipX = HipX * k, ShoulderX = ShoulderX * k, Upper = Upper * k, Fore = Fore * k, HandSize = HandSize * k * 0.8, Limb = Limb * k * 0.8, Girth = Girth * k * 0.85, Shoe = Shoe * k * 0.8,
        };
    }

    public static readonly FigureBuild Grown = new("grown");
    public static readonly FigureBuild Kid = new("kid")
    {
        Ankle = 0.066, Knee = 0.305, HipJoint = 0.55, Hips = 0.585, Waist = 0.645, Chest = 0.735, Shoulder = 0.822, Neck = 0.868, Head = 0.932, Skull = 1.052, HeadSize = 1.03, EyeSize = 1.1, HipX = 0.062, ShoulderX = 0.120,
        Upper = 0.18, Fore = 0.165, HandSize = 0.8, Limb = 0.8, Girth = 0.76, Shoe = 0.76,
    };
}

/// <summary>
/// A calm, friendly figure of our own, made by code: clay shapes for its head, clothes and hands, a skeleton in them, and a
/// face with lids, brows, eyes and a mouth that opens. It is made once and then only posed.
/// </summary>
internal static class FigureOwn
{
    public static readonly IReadOnlyList<string> Hairs = new[] { "short", "bob", "curly", "bun", "long", "ponytail", "pigtails", "none" };
    /// <summary>What can have a colour of its own.</summary>
    public static readonly IReadOnlyList<string> Slots = new[] { "skin", "hair", "shirt", "trousers", "shoes", "soles", "eyes" };
    private static readonly ConcurrentDictionary<string, Lazy<SolidFigure>> Made = new(StringComparer.OrdinalIgnoreCase);

    public static SolidFigure Of(FigureBuild b, string hair = "short") => Made.GetOrAdd($"{b.Name} {hair}", _ => new(() => Make(b, hair))).Value;

    /// <summary>A soft step from 0 to 1 round a place.</summary>
    internal static double Step(double at, double half) { double u = Math.Clamp((at + half) / (2 * half), 0, 1); return u * u * (3 - 2 * u); }

    /// <summary>How much of each joint of a chain a place follows: each takes over from the one before round its own place.</summary>
    private static List<(int, double)> Along(V3 p, int before, params (int Joint, V3 At, V3 Way, double Half)[] chain)
    {
        var made = new List<(int, double)>();
        double left = 1;
        int now = before;
        foreach (var (joint, at, way, half) in chain)
        {
            double over = Step((p - at).Dot(way), half);
            made.Add((now, left * (1 - over)));
            (left, now) = (left * over, joint);
        }
        made.Add((now, left));
        return made;
    }

    private static List<(int, double)> Mix(List<(int, double)> a, List<(int, double)> b, double share) =>
        share <= 0 ? a : share >= 1 ? b : a.Select(x => (x.Item1, x.Item2 * (1 - share))).Concat(b.Select(x => (x.Item1, x.Item2 * share))).ToList();

    private static SolidFigure Make(FigureBuild b, string hair)
    {
        double h = b.HeadSize, hand = b.HandSize, limb = b.Limb, girth = b.Girth, shoe = b.Shoe;
        var joints = new List<SolidJoint>();
        var places = new List<V3>();
        var number = new Dictionary<string, int>(StringComparer.Ordinal);
        int Joint(string name, string? parent, V3 at)
        {
            int on = parent is null ? -1 : number[parent];
            joints.Add(new SolidJoint(name, on, on < 0 ? at : at - places[on], SolidTurn.None, new(1, 1, 1)));
            places.Add(at);
            return number[name] = joints.Count - 1;
        }
        V3 Skull(double x, double y, double z) => new(x * h, y * h, b.Skull + z * h);
        V3 At(string name) => places[number[name]];

        Joint("hips", null, new(0, 0, b.Hips));
        Joint("spine", "hips", new(0, 0.004 * girth, b.Waist));
        Joint("chest", "spine", new(0, 0.006 * girth, b.Chest));
        Joint("neck", "chest", new(0, 0.014 * girth, b.Neck));
        Joint("head", "neck", new(0, 0.010 * girth, b.Head));
        double eye = 0.0318 * h * b.EyeSize;
        for (int s = 0; s < 2; s++)
        {
            double sign = FigurePose.Sign(s);
            string side = "LR"[s].ToString();
            V3 on = Skull(0.0445 * sign, -0.0812, -0.010);
            foreach (string part in new[] { "eye", "lidUp", "lidLow" }) Joint(part + side, "head", on);
            Joint("brow" + side, "head", Skull(0.045 * sign, -0.095, 0.040));
        }
        // It was made with its arms held off a little, so that they do not grow together with its sides.
        var turned = new[] { SolidTurn.About(V3.Away, -Aside), SolidTurn.About(V3.Away, Aside) };
        // A hand as it hangs, the fingers down and the thumb in front, for the left; the right one is its mirror.
        V3[][] fingers =
        {
            new V3[] { new(-0.010, -0.024, -0.020), new(-0.25, -0.72, -0.65), new(-0.28, -0.52, -0.80), new(-0.30, -0.42, -0.86) },
            new V3[] { new(-0.002, -0.0300, -0.084), new(0, -0.25, -1) }, new V3[] { new(0, -0.0100, -0.089), new(0, -0.075, -1) },
            new V3[] { new(-0.001, 0.0100, -0.086), new(0, 0.105, -1) }, new V3[] { new(-0.003, 0.0290, -0.078), new(0, 0.30, -1) },
        };
        double[][] longs = { new[] { 0.036, 0.029, 0.025 }, new[] { 0.036, 0.023, 0.020 }, new[] { 0.040, 0.026, 0.021 }, new[] { 0.037, 0.024, 0.020 }, new[] { 0.028, 0.018, 0.018 } };
        double[][] thick = { new[] { 0.0148, 0.0126, 0.0118, 0.0104 }, new[] { 0.0102, 0.0098, 0.0094, 0.0088 }, new[] { 0.0103, 0.0099, 0.0095, 0.0089 }, new[] { 0.0101, 0.0097, 0.0093, 0.0087 }, new[] { 0.0094, 0.0089, 0.0085, 0.0080 } };
        var lines = new V3[5][];
        for (int f = 0; f < 5; f++)
        {
            lines[f] = new V3[4];
            lines[f][0] = fingers[f][0];
            for (int k = 0; k < 3; k++) lines[f][k + 1] = lines[f][k] + (f == 0 ? fingers[0][k + 1].Unit : SolidTurn.About(V3.Away, 7 * (k + 1)).Of(fingers[f][1].Unit)) * longs[f][k];
        }
        V3 Mirror(V3 v, int s) => s == 0 ? v : v with { X = -v.X };
        for (int s = 0; s < 2; s++)
        {
            double sign = FigurePose.Sign(s);
            string side = "LR"[s].ToString();
            V3 shoulder = new(b.ShoulderX * sign, 0.006 * girth, b.Shoulder), down = turned[s].Of(-V3.Up), elbow = shoulder + down * b.Upper, wrist = elbow + down * b.Fore;
            Joint("shoulder" + side, "chest", new(0.035 * girth * sign, 0.0, b.Shoulder + 0.012));
            Joint("upperArm" + side, "shoulder" + side, shoulder);
            Joint("forearm" + side, "upperArm" + side, elbow);
            Joint("forearmTurn" + side, "forearm" + side, elbow.To(wrist, 0.5));
            Joint("hand" + side, "forearmTurn" + side, wrist);
            for (int f = 0; f < 5; f++)
                for (int k = 0; k < 4; k++) Joint($"{FigureNames.Fingers[f]}{k + 1}{side}", k == 0 ? "hand" + side : $"{FigureNames.Fingers[f]}{k}{side}", wrist + turned[s].Of(Mirror(lines[f][k], s) * hand));
            Joint("thigh" + side, "hips", new(b.HipX * sign, 0, b.HipJoint));
            Joint("shin" + side, "thigh" + side, new(b.HipX * sign * 1.02, -0.004, b.Knee));
            Joint("foot" + side, "shin" + side, new(b.HipX * sign * 1.04, 0.004, b.Ankle));
            Joint("toes" + side, "foot" + side, new(b.HipX * sign * 1.04, 0.004 - 0.125 * shoe, 0.028 * shoe));
        }
        var skeleton = new SolidSkeleton(joints);
        int J(string name) => number[name];
        double tall = b.Skull + 0.165 * h;

        // ---------------------------------------------------------------- the head
        SolidClay Face()
        {
            var c = new SolidClay().Egg(Skull(0, 0.012, 0.022), new V3(0.112, 0.127, 0.117) * h).Egg(Skull(0, -0.022, -0.060), new V3(0.087, 0.091, 0.083) * h, 0.06 * h);
            c.Ball(Skull(0.045, -0.062, -0.062), 0.044 * h, 0.035 * h).Ball(Skull(-0.045, -0.062, -0.062), 0.044 * h, 0.035 * h).Ball(Skull(0, -0.076, -0.121), 0.026 * h, 0.03 * h);
            c.Limb(Skull(0, -0.104, -0.026), Skull(0, -0.1195, -0.047), 0.007 * h, 0.0138 * h, 0.018 * h);
            return c;
        }
        var face = Face();
        double Front(double x, double z) => (face.Meet(new(x, -0.4 * h, z), V3.Away) ?? new V3(x, 0, z)).Y;
        var skin = new SkinMaker();
        var inner = new SkinMaker();
        var mouth = new FigureMouth(b, Skull, Front);
        var head = Face();
        foreach (double sign in new[] { 1.0, -1 }) head.Egg(Skull(0.111 * sign, 0.014, -0.022), new V3(0.013, 0.024, 0.034) * h, 0.012 * h, SolidTurn.About(V3.Up, -16 * sign));
        head.Limb(new(0, 0.016 * girth, b.Neck - 0.06 * limb), Skull(0, 0.012, -0.075), 0.053 * limb, 0.049 * limb, 0.024 * h);
        var scalp = head.Skin((axis, at) => (axis, (at - (axis == 2 ? b.Skull : 0)) / h) switch
        {
            // Finer where the nose is, coarser under the hair.
            (0, > -0.03 and < 0.03) => 0.0072, (2, > -0.08 and < -0.01) => 0.0076, (1, < -0.10) => 0.0072, (1, > 0.05) => 0.0150, (2, > 0.07) => 0.0140, _ => 0.0110,
        } * h);
        List<(int, double)> OfHead(V3 p) => Along(p, J("chest"), (J("neck"), At("neck"), V3.Up, 0.03 * limb), (J("head"), At("head") + V3.Away * 0.0, V3.Up, 0.034 * h));
        // The lips and what is round the eyes are rings of their own: the face makes room for them, and they are sewn into it.
        var sockets = new[] { new FigureSocket(face, At("eyeL"), eye, h, 1), new FigureSocket(face, At("eyeR"), eye, h, -1) };
        var holes = new[] { scalp.Open(p => mouth.Inside(p, 0.004)), scalp.Open(p => sockets[0].Inside(p, 0.004)), scalp.Open(p => sockets[1].Inside(p, 0.004)) };
        int first = skin.Add(scalp, OfHead);
        for (int k = 0; k < scalp.Points.Count; k++) skin.Shape("open", first + k, mouth.Jaw(scalp.Points[k]));
        var rims = new[] { mouth.Build(skin, inner, J("head"), face.Way), sockets[0].Build(skin, J("head")), sockets[1].Build(skin, J("head")) };
        for (int k = 0; k < holes.Length; k++) if (holes[k].Count > 0) skin.Sew(holes[k].Select(p => first + p).ToList(), rims[k]);

        // ---------------------------------------------------------------- eyes, lids and brows
        var iris = new SkinMaker();
        var locks = new SkinMaker();
        for (int s = 0; s < 2; s++)
        {
            string side = "LR"[s].ToString();
            V3 on = At("eye" + side);
            Eyeball(inner, iris, on, eye, J("eye" + side), J("head"));
            Lid(skin, on, eye * 1.065, eye * 1.0, J("lidUp" + side), 1);
            Lid(skin, on, eye * 1.050, eye * 1.0, J("lidLow" + side), -1);
            Brow(locks, face, Skull, h, FigurePose.Sign(s), J("brow" + side));
        }

        // ---------------------------------------------------------------- hair
        if (hair != "none")
        {
            var c = HairOf(hair, Skull, h);
            locks.Add(c.Skin((_, _) => 0.0105 * h), _ => new[] { (J("head"), 1.0) });
        }

        // ---------------------------------------------------------------- shirt
        double rise = b.Shoulder - b.HipJoint;
        double Z(double share) => b.HipJoint + rise * share;
        var shirt = new SolidClay().Egg(new(0, 0.006 * girth, Z(0.72)), new(0.156 * girth, 0.108 * girth, 0.33 * rise)).Egg(new(0, 0.002, Z(0.37)), new(0.137 * girth, 0.101 * girth, 0.32 * rise), 0.08 * girth)
            .Egg(new(0, 0.004, Z(0.10)), new(0.154 * girth, 0.114 * girth, 0.21 * rise), 0.06 * girth);
        for (int s = 0; s < 2; s++)
        {
            string side = "LR"[s].ToString();
            double sign = FigurePose.Sign(s);
            V3 a = At("upperArm" + side), e = At("forearm" + side), w = At("hand" + side), way = (w - e).Unit;
            shirt.Limb(new(0.040 * girth * sign, 0.012 * girth, b.Neck - 0.016 * limb), a + new V3(-0.012 * sign, 0.002, 0.004) * limb, 0.043 * limb, 0.041 * limb, 0.05 * girth);
            shirt.Limb(a, e, 0.049 * limb, 0.0445 * limb, 0.030 * limb).Limb(e, w - way * 0.045 * limb, 0.0445 * limb, 0.0385 * limb, 0.016 * limb);
        }
        // Up to the neck, and flat there: the collar goes round it.
        V3 collarAt = new(0, 0.013 * girth, b.Neck + 0.010 * limb), collarWay = new V3(0, -0.16, 1).Unit;
        shirt.Limb(new(0, 0.010 * girth, b.Neck - 0.055 * limb), collarAt, 0.060 * limb, 0.055 * limb, 0.034 * girth).Within(p => (p - collarAt).Dot(collarWay) - 0.004 * limb, 0.004 * limb);
        List<(int, double)> OfShirt(V3 p)
        {
            int s = p.X >= 0 ? 0 : 1;
            string side = "LR"[s].ToString();
            V3 a = At("upperArm" + side), e = At("forearm" + side), w = At("hand" + side), way = (e - a).Unit;
            var trunk = Along(p, J("hips"), (J("spine"), At("spine"), V3.Up, 0.075 * rise / 0.44), (J("chest"), At("chest"), V3.Up, 0.08 * rise / 0.44));
            double collar = Step(Math.Abs(p.X) - 0.095 * girth, 0.05 * girth) * Step(p.Z - (b.Chest + 0.06 * rise), 0.10 * rise);
            trunk = Mix(trunk, new() { (J("shoulder" + side), 1) }, collar);
            double along = (p - a).Dot(way), aside = (p - a - way * along).Length;
            // The side of the chest stays where it is when the arm goes up: only what is as near as the arm is thick goes with it.
            double arm = Step(along - 0.004, 0.058 * limb) * (1 - Step(aside - 0.069 * limb, 0.013 * limb));
            var limbs = Along(p, J("upperArm" + side), (J("forearm" + side), e, way, 0.046 * limb), (J("forearmTurn" + side), e.To(w, 0.5), way, b.Fore * 0.42));
            return Mix(trunk, limbs, arm);
        }
        var top = new SkinMaker();
        top.Add(shirt.Skin((axis, at) => 0.0165 * Math.Sqrt(limb)), OfShirt);
        // Its edges are rings of their own: the collar, the cuffs and the hem.
        Band(top, collarAt, collarWay, V3.Right, _ => 0.0585 * limb, 0.0135 * limb, 0.026 * limb, 44, _ => new[] { (J("chest"), 0.75), (J("neck"), 0.25) });
        for (int s = 0; s < 2; s++)
        {
            string side = "LR"[s].ToString();
            V3 w = At("hand" + side), way = (w - At("forearm" + side)).Unit;
            Band(top, w - way * 0.019 * limb, way, V3.Away, _ => 0.0355 * limb, 0.0115 * limb, 0.030 * limb, 32, p => OfShirt(p));
        }

        // ---------------------------------------------------------------- trousers
        var trousers = new SolidClay().Egg(new(0, 0.006 * girth, b.HipJoint + 0.022), new(0.144 * girth, 0.105 * girth, 0.105 * girth));
        for (int s = 0; s < 2; s++)
        {
            string side = "LR"[s].ToString();
            V3 a = At("thigh" + side), k = At("shin" + side), f = At("foot" + side);
            trousers.Limb(a - V3.Up * (0.030 * limb), k, 0.078 * limb, 0.059 * limb, 0.026 * girth).Limb(k, new V3(f.X, f.Y, b.Ankle + 0.030 * limb), 0.059 * limb, 0.0525 * limb, 0.03 * limb);
        }
        trousers.Within(p => b.Ankle * 0.86 - p.Z, 0.008 * limb);
        List<(int, double)> OfTrousers(V3 p)
        {
            List<(int, double)> Leg(string side) => Along(p, J("hips"), (J("thigh" + side), At("thigh" + side) - V3.Up * 0.012, -V3.Up, 0.072 * girth), (J("shin" + side), At("shin" + side), -V3.Up, 0.056 * limb));
            double left = p.Z > b.HipJoint - 0.075 * girth ? Step(p.X, 0.014 * girth) : p.X >= 0 ? 1 : 0;
            return Mix(Leg("R"), Leg("L"), left);
        }
        var legs = new SkinMaker();
        legs.Add(trousers.Skin((_, _) => 0.0165 * Math.Sqrt(limb)), OfTrousers);
        foreach (string side in new[] { "L", "R" }) { V3 f = At("foot" + side); Band(legs, new(f.X, f.Y, b.Ankle * 0.80), V3.Up, V3.Right, _ => 0.0475 * limb, 0.0125 * limb, 0.032 * limb, 36, p => OfTrousers(p)); }
        // The hem of the shirt goes round both, as wide as the wider of them is there.
        V3 hem = new(0, 0.004, Z(0.035));
        double Out(SolidClay of, double a) { V3 way = new(Math.Cos(a), Math.Sin(a), 0); return of.Meet(hem + way * (0.205 * girth), -way) is { } p ? (p - hem).Length : 0; }
        var wide = Enumerable.Range(0, 56).Select(k => Math.Max(Out(shirt, k * Math.PI / 28), Out(trousers, k * Math.PI / 28))).ToArray();
        for (int go = 0; go < 6; go++) wide = wide.Select((v, k) => (wide[(k + 55) % 56] + v * 2 + wide[(k + 1) % 56]) / 4).ToArray();
        Band(top, hem, V3.Up, V3.Right, a => wide[(int)Math.Round(a / Math.PI * 28) % 56] - 0.002 * girth, 0.013 * girth, 0.032 * girth, 56, p => OfShirt(p));

        // ---------------------------------------------------------------- shoes
        var shoes = new SkinMaker();
        var soles = new SkinMaker();
        for (int s = 0; s < 2; s++)
        {
            string side = "LR"[s].ToString();
            V3 f = At("foot" + side);
            double x = f.X, sign = FigurePose.Sign(s);
            V3 P(double dx, double y, double z) => new(x + dx * sign * shoe, f.Y + y * shoe, z * shoe);
            SolidClay Upper(double more) => new SolidClay().Limb(P(0, 0.030, 0.046), P(0.001, -0.030, 0.050), (0.039 + more) * shoe, (0.040 + more) * shoe).Limb(P(0.001, -0.040, 0.044), P(0.004, -0.128, 0.034), (0.040 + more) * shoe, (0.0415 + more) * shoe, 0.03 * shoe)
                .Limb(P(0, 0.012, 0.050), P(0, 0.010, 0.078), (0.037 + more) * shoe, (0.036 + more) * shoe, 0.02 * shoe);
            List<(int, double)> OfShoe(V3 p) => Along(p, J("foot" + side), (J("toes" + side), At("toes" + side), -V3.Away, 0.024 * shoe));
            shoes.Add(Upper(0).Within(p => 0.010 * shoe - p.Z, 0.004 * shoe).Within(p => p.Z - b.Ankle * 1.08, 0.006 * shoe).Skin((_, _) => 0.0115 * shoe), OfShoe);
            soles.Add(Upper(0.0035).Within(p => 0.0005 - p.Z, 0.006 * shoe).Within(p => p.Z - 0.019 * shoe, 0.005 * shoe).Skin((axis, _) => (axis == 2 ? 0.0052 : 0.0125) * shoe), OfShoe);
        }

        // ---------------------------------------------------------------- hands
        var palm = new SolidClay().Egg(new(-0.002, -0.001, -0.050), new(0.0165, 0.040, 0.050)).Limb(new(0, 0, 0.030), new(0, 0, -0.026), 0.0245, 0.0235, 0.018);
        for (int f = 1; f < 5; f++) palm.Limb(new(-0.001, lines[f][0].Y * 0.62, -0.040), lines[f][0], 0.0135, thick[f][0] * 1.02, 0.012);
        palm.Egg(new(-0.009, -0.021, -0.034), new(0.0155, 0.020, 0.026), 0.012);
        for (int f = 0; f < 5; f++) for (int k = 0; k < 3; k++) palm.Limb(lines[f][k], lines[f][k + 1], thick[f][k], thick[f][k + 1], k > 0 ? 0.0015 : f == 0 ? 0.012 : 0.004);
        var bare = palm.Skin((axis, at) => axis == 1 && at > -0.045 || axis == 0 ? 0.0052 : 0.0064);
        // Between two fingers no triangle may join them: each point belongs to the finger it is nearest to.
        List<(int, double)> OfHand(V3 p, string side)
        {
            double best = double.MaxValue;
            int near = 1;
            for (int f = 0; f < 5; f++)
                for (int k = 0; k < 3; k++) { double far = SolidClay.LimbOf(lines[f][k], lines[f][k + 1], thick[f][k], thick[f][k + 1])(p); if (far < best) (best, near) = (far, f); }
            int F(int k) => J($"{FigureNames.Fingers[near]}{k + 1}{side}");
            V3 Way(int k) => (lines[near][k + 1] - lines[near][k]).Unit;
            double half = near == 0 ? 0.014 : 0.0085;
            var made = Along(p, J("hand" + side), (F(0), lines[near][0] + Way(0) * (near == 0 ? 0.004 : 0.003), Way(0), half), (F(1), lines[near][1], (Way(0) + Way(1)).Unit, 0.0075), (F(2), lines[near][2], (Way(1) + Way(2)).Unit, 0.0068));
            // The palm itself stays whole.
            return near == 0 ? Mix(new() { (J("hand" + side), 1) }, made, 1 - Step(best - 0.004, 0.006)) : made;
        }
        for (int s = 0; s < 2; s++)
        {
            int one = s;
            string side = "LR"[s].ToString();
            V3 wrist = At("hand" + side);
            var part = bare;
            if (s == 1) { part = new ClaySurface(); part.Points.AddRange(bare.Points); part.Ways.AddRange(bare.Ways); for (int i = 0; i < bare.Faces.Count; i += 3) part.Faces.AddRange(new[] { bare.Faces[i], bare.Faces[i + 2], bare.Faces[i + 1] }); }
            skin.Add(part, p => OfHand(p, side), null, p => wrist + turned[one].Of(Mirror(p, one) * hand), v => turned[one].Of(Mirror(v, one)));
        }

        string key = $"figure {b.Name}";
        SolidMaterial matte = new("cloth", 0.92), soft = new("plain", 0.6, Coat: 0.05), shiny = new("plastic", 0.25, Coat: 0.5), dull = new("plain", 0.75);
        FigurePart Part(string slot, string name, SkinMaker made, SolidMaterial material) => new(slot, made.Done($"{key} {name}", skeleton, tall), material);
        var parts = new List<FigurePart>
        {
            Part("skin", "skin", skin, soft), Part("own", "inside", inner, shiny), Part("eyes", "iris", iris, shiny), Part("hair", $"hair {hair}", locks, dull),
            Part("shirt", "shirt", top, matte), Part("trousers", "trousers", legs, matte), Part("shoes", "shoes", shoes, soft), Part("soles", "soles", soles, dull),
        };
        var found = FigureNames.Find(skeleton, null, out var wrong);
        if (wrong is not null) throw new InvalidOperationException(wrong);
        var bones = new FigureBones(skeleton, found, (0, tall));
        bones.Measure(new[] { shoes, soles, legs, top }.Select(m => m.Done("", skeleton, tall).Skin!));
        bool grown = b.Name == "grown";
        return new SolidFigure
        {
            Key = $"{key} {hair}", Bones = bones, Parts = parts, Build = b,
            Colours = new Dictionary<string, string>
            {
                ["skin"] = "#F2C9A0", ["hair"] = grown ? "#6B4A2B" : "#3B2A20", ["shirt"] = grown ? "#3E8E7E" : "#E0533D", ["trousers"] = grown ? "#3A3F4B" : "#2E4A7D", ["shoes"] = grown ? "#2B2B2B" : "#3C4A63", ["soles"] = "#EDEBE4", ["eyes"] = "#6A4A30", ["own"] = "#FFFFFF",
            },
            Faces = new FigureFaces
            {
                Joints = number.Where(n => n.Key.StartsWith("lid", StringComparison.Ordinal) || n.Key.StartsWith("brow", StringComparison.Ordinal)).ToDictionary(n => n.Key, n => n.Value), Brow = 0.013 * h,
                Shapes = FigureMouth.Shapes.ToDictionary(n => n, n => (IReadOnlyList<(string, double)>)new[] { (n, 1.0) }),
            },
        };
    }

    /// <summary>The skin round an eye, in rings from the face down to the lids.</summary>
    private sealed class FigureSocket
    {
        private readonly SolidClay _face;
        private readonly V3 _eye, _hit, _n, _u, _v;
        private readonly double _r, _h;

        public FigureSocket(SolidClay face, V3 eye, double r, double h, double sign)
        {
            (_face, _eye, _r, _h) = (face, eye, r, h);
            _hit = face.Meet(eye with { Y = eye.Y - 0.3 * h }, V3.Away) ?? eye;
            // Half the way the face looks there, half straight ahead.
            _n = (face.Way(_hit) - V3.Away).Unit;
            _u = (V3.Right * sign - _n * (_n.X * sign)).Unit;
            _v = _n.Cross(_u);
            if (_v.Z < 0) _v = -_v;
            // All round, where the ball of the eye goes into the face: further back at the side of the ear than at the nose.
            for (int k = 0; k < Round; k++)
            {
                double low = 40, high = 84;
                for (int go = 0; go < 18; go++) { double mid = (low + high) / 2; if (face.At(On(mid, k, 1.085)) > 0) low = mid; else high = mid; }
                _tilt[k] = low;
            }
            for (int go = 0; go < 5; go++) { var t = (double[])_tilt.Clone(); for (int k = 0; k < Round; k++) _tilt[k] = Math.Max(t[k], (t[(k + 1) % Round] + 2 * t[k] + t[(k + Round - 1) % Round]) / 4); }
        }

        private const int Round = 40;
        private readonly double[] _tilt = new double[Round];
        private V3 Aside(int k) { double a = k * Math.PI * 2 / Round; return _u * Math.Cos(a) + _v * Math.Sin(a); }
        private V3 On(double tilt, int k, double size) => _eye + (_n * Math.Cos(tilt * Math.PI / 180) + Aside(k) * Math.Sin(tilt * Math.PI / 180)) * (_r * size);

        /// <summary>How far its outer edge is from the middle.</summary>
        private double Wide(double a)
        {
            double at = (a / (Math.PI * 2) % 1 + 1) % 1 * Round;
            int k = (int)at % Round;
            double One(int i) => Math.Max(0.0300 * _h, _r * 1.085 * Math.Sin(_tilt[i % Round] * Math.PI / 180) + 0.0085 * _h);
            return One(k) + (One(k + 1) - One(k)) * (at - Math.Floor(at));
        }

        public double Inside(V3 p, double more)
        {
            V3 q = p - _hit;
            double along = q.Dot(_n), x = q.Dot(_u), y = q.Dot(_v);
            return along < -0.055 * _h ? 1 : Math.Sqrt(x * x + y * y) - Wide(Math.Atan2(y, x)) - more * _h;
        }

        public IReadOnlyList<int> Build(SkinMaker into, int head)
        {
            const int round = Round;
            double[] shares = { 0, 0.16, 0.34, 0.54, 0.76, 1 };
            var follow = new[] { (head, 1.0) };
            var places = new V3[shares.Length + 1, round];
            for (int k = 0; k < round; k++)
            {
                double tilt = _tilt[k] * Math.PI / 180;
                V3 aside = Aside(k), base_ = _hit + aside * Wide(k * Math.PI * 2 / round);
                V3 from = On(_tilt[k], k, 1.085), to = _face.Meet(base_ + _n * (0.05 * _h), -_n) ?? base_, facing = _face.Way(to);
                V3 t0 = aside * Math.Cos(tilt) - _n * Math.Sin(tilt), t1 = (aside - facing * facing.Dot(aside)).Unit;
                // It leaves the ball half along it and half straight: a soft fold.
                t0 = (t0 + t1).Unit;
                double far = (to - from).Length * 0.40;
                V3 p1 = from + t0 * far, p2 = to - t1 * far;
                places[0, k] = On(_tilt[k] + 6, k, 1.01);
                for (int i = 0; i < shares.Length; i++) { double s = shares[i], q = 1 - s; places[i + 1, k] = from * (q * q * q) + p1 * (3 * q * q * s) + p2 * (3 * q * s * s) + to * (s * s * s); }
            }
            var number = new int[shares.Length + 1, round];
            for (int i = 0; i <= shares.Length; i++)
                for (int k = 0; k < round; k++)
                {
                    V3 way = (places[Math.Min(shares.Length, i + 1), k] - places[Math.Max(0, i - 1), k]).Cross(places[i, (k + 1) % round] - places[i, (k + round - 1) % round]).Unit;
                    if (way.Dot(_n) < 0) way = -way;
                    number[i, k] = into.Add(places[i, k], i == shares.Length ? _face.Way(places[i, k]) : way, follow);
                }
            for (int i = 0; i < shares.Length; i++) for (int k = 0; k < round; k++) { int n = (k + 1) % round; into.Quad(number[i, k], number[i, n], number[i + 1, n], number[i + 1, k]); }
            return Enumerable.Range(0, round).Select(k => number[shares.Length, k]).ToList();
        }
    }

    /// <summary>How far its arms were held off its sides when it was made, in degrees.</summary>
    private const double Aside = 36;

    /// <summary>A soft ring round something: a cuff, a collar, a hem.</summary>
    /// <param name="wide">How far it is from the middle, for each angle.</param>
    private static void Band(SkinMaker into, V3 at, V3 axis, V3 across, Func<double, double> wide, double thick, double high, int round, Func<V3, IReadOnlyList<(int Joint, double Share)>> follow)
    {
        V3 z = axis.Unit, x = (across - z * z.Dot(across)).Unit, y = z.Cross(x);
        // A small flat loop with round ends, carried round.
        double r = thick / 2, half = Math.Max(0, high / 2 - r);
        var loop = new List<(double Out, double Up, double Ox, double Oz)>();
        for (int k = 0; k <= 5; k++) { double a = k * Math.PI / 5; loop.Add((Math.Cos(a) * r, half + Math.Sin(a) * r, Math.Cos(a), Math.Sin(a))); }
        for (int k = 0; k <= 5; k++) { double a = Math.PI + k * Math.PI / 5; loop.Add((Math.Cos(a) * r, -half + Math.Sin(a) * r, Math.Cos(a), Math.Sin(a))); }
        V3 On(int k) { double a = k * Math.PI * 2 / round; return at + (x * Math.Cos(a) + y * Math.Sin(a)) * wide(a % (Math.PI * 2)); }
        var number = new int[round, loop.Count];
        for (int k = 0; k < round; k++)
        {
            V3 p = On(k), along = (On((k + 1) % round) - On((k + round - 1) % round)).Unit, outward = along.Cross(z).Unit;
            for (int i = 0; i < loop.Count; i++) { var q = p + outward * loop[i].Out + z * loop[i].Up; number[k, i] = into.Add(q, (outward * loop[i].Ox + z * loop[i].Oz).Unit, follow(q)); }
        }
        for (int k = 0; k < round; k++) for (int i = 0; i < loop.Count; i++) { int n = (k + 1) % round, j = (i + 1) % loop.Count; into.Quad(number[k, i], number[n, i], number[n, j], number[k, j]); }
    }

    // ------------------------------------------------------------------ hair

    private static SolidClay HairOf(string hair, Func<double, double, double, V3> at, double h)
    {
        // A cap over the skull, from the forehead down to the nape.
        Func<V3, double> Behind(double front, double nape) => p =>
        {
            var q = (p - at(0, 0, 0)) / h;
            // Through the hairline in front and the nape behind.
            double slope = (front - nape) / 0.235, z = q.Z - (front - (q.Y + 0.11) * slope);
            return -z / Math.Sqrt(1 + slope * slope) * h;
        };
        var c = new SolidClay().Egg(at(0, 0.020, 0.036), new V3(0.1235, 0.139, 0.122) * h);
        switch (hair)
        {
            case "bob":
                c.Within(Behind(0.066, -0.115), 0.018 * h);
                foreach (double s in new[] { 1.0, -1 }) c.Limb(at(0.098 * s, 0.020, 0.03), at(0.100 * s, 0.006, -0.112), 0.034 * h, 0.030 * h, 0.03 * h);
                c.Limb(at(0, 0.090, 0.03), at(0, 0.082, -0.105), 0.062 * h, 0.052 * h, 0.05 * h).Limb(at(0.06, 0.08, -0.02), at(0.066, 0.062, -0.112), 0.04 * h, 0.036 * h, 0.04 * h).Limb(at(-0.06, 0.08, -0.02), at(-0.066, 0.062, -0.112), 0.04 * h, 0.036 * h, 0.04 * h);
                c.Limb(at(-0.075, -0.088, 0.072), at(0.055, -0.103, 0.094), 0.017 * h, 0.022 * h, 0.03 * h);
                break;
            case "long":
                c.Within(Behind(0.068, -0.12), 0.018 * h);
                foreach (double s in new[] { 1.0, -1 }) c.Limb(at(0.096 * s, 0.022, 0.03), at(0.092 * s, 0.046, -0.20), 0.033 * h, 0.022 * h, 0.03 * h);
                c.Limb(at(0, 0.092, 0.03), at(0, 0.100, -0.245), 0.062 * h, 0.036 * h, 0.05 * h).Limb(at(0.05, 0.085, -0.02), at(0.055, 0.090, -0.235), 0.045 * h, 0.03 * h, 0.05 * h).Limb(at(-0.05, 0.085, -0.02), at(-0.055, 0.090, -0.235), 0.045 * h, 0.03 * h, 0.05 * h);
                c.Limb(at(-0.07, -0.090, 0.074), at(0.05, -0.103, 0.097), 0.016 * h, 0.021 * h, 0.03 * h);
                break;
            case "curly":
                c.Within(Behind(0.072, -0.075), 0.015 * h);
                for (int k = 0; k < 46; k++)
                {
                    double z = 1 - (k + 0.5) / 46 * 1.35, r = Math.Sqrt(Math.Max(0, 1 - z * z)), a = k * 2.399963;
                    V3 q = new(r * Math.Cos(a) * 0.119, 0.022 + r * Math.Sin(a) * 0.135, 0.036 + z * 0.120);
                    if (Behind(0.080, -0.072)(at(q.X, q.Y, q.Z)) < 0) c.Ball(at(q.X, q.Y, q.Z), (0.030 + 0.006 * Math.Sin(k * 2.7)) * h, 0.010 * h);
                }
                break;
            case "bun":
                c.Within(Behind(0.074, -0.085), 0.014 * h).Ball(at(0, 0.112, 0.126), 0.050 * h, 0.022 * h);
                break;
            // Combed back; the tail itself is no part of the head, it swings.
            case "ponytail":
                c.Within(Behind(0.074, -0.080), 0.014 * h).Limb(at(0, 0.100, 0.065), at(0, 0.150, 0.076), 0.036 * h, 0.020 * h, 0.030 * h);
                break;
            case "pigtails":
                c.Within(Behind(0.072, -0.100), 0.014 * h);
                foreach (double s in new[] { 1.0, -1 }) c.Limb(at(0.095 * s, 0.040, 0.015), at(0.136 * s, 0.047, 0.013), 0.034 * h, 0.018 * h, 0.028 * h);
                c.Limb(at(-0.075, -0.088, 0.072), at(0.055, -0.103, 0.094), 0.015 * h, 0.019 * h, 0.03 * h);
                break;
            default:
                c.Within(Behind(0.076, -0.082), 0.016 * h);
                // More on top, and a soft wave from the parting over the forehead.
                c.Egg(at(0.004, -0.004, 0.096), new V3(0.092, 0.104, 0.062) * h, 0.045 * h);
                c.Limb(at(-0.052, -0.086, 0.104), at(0.030, -0.104, 0.098), 0.026 * h, 0.022 * h, 0.030 * h).Limb(at(0.030, -0.104, 0.098), at(0.088, -0.068, 0.062), 0.022 * h, 0.012 * h, 0.022 * h);
                foreach (double s in new[] { 1.0, -1 }) c.Limb(at(0.109 * s, -0.010, 0.02), at(0.1105 * s, -0.016, -0.016), 0.012 * h, 0.008 * h, 0.014 * h);
                break;
        }
        return c;
    }

    // ------------------------------------------------------------------ eyes

    internal static V3 Linear(string hex) { var (r, g, b) = FigureInks.Parts(hex); return new(Looks.ToLinear(r / 255.0), Looks.ToLinear(g / 255.0), Looks.ToLinear(b / 255.0)); }

    private static void Eyeball(SkinMaker white, SkinMaker iris, V3 on, double r, int joint, int head)
    {
        var follow = new[] { (joint, 1.0) };
        const int round = 28;
        // Rings round the way it looks, −y; each piece with a colour of its own.
        void Rings(SkinMaker into, double[] angles, string? hex, double more)
        {
            int[][] rows = angles.Select(a => Enumerable.Range(0, round).Select(k =>
            {
                double b = k * Math.PI * 2 / round, sin = Math.Sin(a * Math.PI / 180);
                V3 way = new(sin * Math.Cos(b), -Math.Cos(a * Math.PI / 180), sin * Math.Sin(b));
                return into.Add(on + way * (r * more), way, follow, hex is null ? null : (Linear(hex), 1));
            }).ToArray()).ToArray();
            for (int i = 0; i + 1 < rows.Length; i++)
                for (int k = 0; k < round; k++)
                {
                    int a = rows[i][k], b = rows[i][(k + 1) % round], c = rows[i + 1][(k + 1) % round], d = rows[i + 1][k];
                    into.Quad(a, b, c, d);
                }
        }
        Rings(white, new double[] { 22.6, 36, 52, 70, 88, 106, 124 }, "#FBFAF7", 1);
        Rings(iris, new double[] { 11.5, 15, 19, 23 }, null, 1.001);
        Rings(white, new double[] { 0.5, 6, 11.9 }, "#17131A", 1.002);
        // A small light in it, which stays where the lamp is however the eye turns.
        var still = new[] { (head, 1.0) };
        V3 spot = new V3(-0.19, -1, 0.21).Unit, x = spot.Aside, y = spot.Cross(x);
        int middle = white.Add(on + spot * (r * 1.022), spot, still, (Linear("#FFFFFF"), 1));
        int[] rim = Enumerable.Range(0, 12).Select(k => { double a = k * Math.PI / 6; return white.Add(on + (spot + x * (Math.Cos(a) * 0.085) + y * (Math.Sin(a) * 0.085)).Unit * (r * 1.021), spot, still, (Linear("#FFFFFF"), 1)); }).ToArray();
        for (int k = 0; k < 12; k++) white.Triangle(middle, rim[k], rim[(k + 1) % 12]);
    }

    /// <summary>A lid: a piece of a ball round the eye, whose edge lies level in front when its joint is not turned.</summary>
    /// <param name="up">1 for the upper, −1 for the lower one.</param>
    /// <param name="plain">It has no rim of bare skin.</param>
    internal static void Lid(SkinMaker skin, V3 on, double r, double eye, int joint, double up, bool plain = false)
    {
        var follow = new[] { (joint, 1.0) };
        const int across = 18, high = 11;
        var rows = new int[high + 2, across + 1];
        for (int i = 0; i <= high + 1; i++)
            for (int k = 0; k <= across; k++)
            {
                double b = (-86 + 172.0 * k / across) * Math.PI / 180, a = i <= 1 ? 0 : (i - 1) * 112.0 / high * Math.PI / 180, size = i == 0 ? eye * 1.004 : r;
                V3 way = new(Math.Sin(b), -Math.Cos(b) * Math.Cos(a), Math.Cos(b) * Math.Sin(a) * up);
                // Its edge is as thick as the skin is, and dark where the lashes are.
                rows[i, k] = skin.Add(on + way * size, i == 0 ? new V3(0, -0.4, -up).Unit : way, follow, up > 0 && i <= 1 ? (Linear("#2A1C18"), plain ? 0.75 : 0.9) : i <= 1 && !plain ? (Linear("#8A5A48"), 0.35) : null);
            }
        for (int i = 0; i <= high; i++)
            for (int k = 0; k < across; k++)
                if (up > 0) skin.Quad(rows[i, k], rows[i, k + 1], rows[i + 1, k + 1], rows[i + 1, k]); else skin.Quad(rows[i, k], rows[i + 1, k], rows[i + 1, k + 1], rows[i, k + 1]);
    }

    private static void Brow(SkinMaker into, SolidClay face, Func<double, double, double, V3> at, double h, double sign, int joint)
    {
        // A soft bar that follows the forehead, thicker towards the nose, round at both ends.
        const int long_ = 22, round = 10;
        var follow = new[] { (joint, 1.0) };
        V3 On(double u)
        {
            var p = at((0.0195 + 0.048 * u) * sign, -0.4, 0.0405 + 0.0088 * Math.Sin(u * Math.PI * 0.82) - 0.0050 * u);
            return face.Meet(p, V3.Away) ?? p;
        }
        var number = new int[long_ + 1, round];
        for (int i = 0; i <= long_; i++)
        {
            double u = i / (double)long_, end = Math.Sqrt(Math.Max(0, 1 - Math.Pow(Math.Max(0, Math.Max(1 - u / 0.10, 1 - (1 - u) / 0.22)), 2))), half = (0.0062 - 0.0026 * u) * h * Math.Max(0.02, end);
            V3 p = On(u), along = ((On(Math.Min(1, u + 0.02)) - On(Math.Max(0, u - 0.02))) * sign).Unit, ahead = (face.Way(p) - along * along.Dot(face.Way(p))).Unit, up = ahead.Cross(along);
            for (int k = 0; k < round; k++)
            {
                double a = k * Math.PI * 2 / round;
                number[i, k] = into.Add(p + up * (Math.Sin(a) * half) + ahead * (Math.Cos(a) * half * 0.62 + 0.0006 * h), (up * (Math.Sin(a) * 0.62) + ahead * Math.Cos(a)).Unit, follow);
            }
        }
        for (int i = 0; i < long_; i++) for (int k = 0; k < round; k++) { int n = (k + 1) % round; if (sign > 0) into.Quad(number[i, k], number[i + 1, k], number[i + 1, n], number[i, n]); else into.Quad(number[i, k], number[i, n], number[i + 1, n], number[i + 1, k]); }
    }
}
