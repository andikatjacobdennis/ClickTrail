namespace ClickTrail.Core.Video;

/// <summary>
/// A four-legged animal of our own: a dog. It has a skeleton of its own, so it is posed here and not like a person: its body is
/// carried by its paws, each leg finds its bend from where its paw stands, and its tail and ears swing by their weight.
/// </summary>
internal sealed class FigureBeast
{
    public static readonly IReadOnlyList<string> Slots = new[] { "coat", "ears", "nose", "eyes", "collar", "tongue" };
    /// <summary>What it can do.</summary>
    public static readonly IReadOnlyList<string> Acts = new[] { "walk", "run", "turn", "jump", "sit", "lie", "stand", "look", "wag", "nod", "shake-head", "feel", "say", "mouth", "blink", "wink", "colours", "wait" };
    private static readonly Lazy<SolidFigure> Made = new(Make);
    public static SolidFigure Dog => Made.Value;

    // Where its joints are when it stands, in metres; it looks to −y.
    private static readonly V3 Pelvis = new(0, 0.24, 0.47), Middle = new(0, 0.09, 0.48), Chest = new(0, -0.06, 0.475), Neck1 = new(0, -0.235, 0.53), Neck2 = new(0, -0.315, 0.63), Head = new(0, -0.375, 0.715);
    private static readonly V3 Blade = new(0.060, -0.16, 0.53), Shoulder = new(0.082, -0.25, 0.40), Elbow = new(0.080, -0.165, 0.30), Wrist = new(0.077, -0.18, 0.105), PawF = new(0.076, -0.205, 0.025);
    private static readonly V3 Hip = new(0.072, 0.245, 0.455), Knee = new(0.084, 0.155, 0.30), Hock = new(0.078, 0.315, 0.135), PawH = new(0.076, 0.285, 0.025);
    private static readonly V3[] TailAt = { new(0, 0.335, 0.525), new(0, 0.400, 0.560), new(0, 0.460, 0.608), new(0, 0.510, 0.668), new(0, 0.545, 0.735), new(0, 0.560, 0.800) };
    /// <summary>How far its nose is before its middle, and how high its pads are over the ground.</summary>
    public const double Nose = 0.60, Pad = 0.025;
    private const double Tops = 0.822;

    /// <summary>Where its paws stand beside and behind (or before) its middle: 0 those behind, 1 those in front.</summary>
    public static (double X, double Y) Homes(BeastRest rest, int front) => front == 0 ? (rest == BeastRest.Stands ? 0.076 : 0.096, rest switch { BeastRest.Sits => 0.0, BeastRest.Lies => 0.10, _ => PawH.Y }) : (PawF.X, rest == BeastRest.Lies ? -0.47 : PawF.Y);

    private readonly SolidSkeleton _skeleton;
    private readonly Placing[] _rest;
    private readonly Dictionary<string, int> _number;
    private FigureBeast(SolidSkeleton skeleton, Dictionary<string, int> number) => (_skeleton, _number, _rest) = (skeleton, number, skeleton.Pose());

    /// <summary>Its joints that swing of themselves, and how stiffly each is drawn back.</summary>
    public IReadOnlyList<(int Joint, double Stiff)> Swings => new[] { (_number["tail1"], 1.5), (_number["earL"], 0.8), (_number["earR"], 0.8) };
    public int Of(string joint) => _number[joint];

    // ------------------------------------------------------------------ how it stands and goes

    private static readonly double UpperArm = (Elbow - Shoulder).Length, ForeArm = (Wrist - Elbow).Length, Pastern = (Wrist - PawF).Length, Thigh = (Knee - Hip).Length, Shin = (Hock - Knee).Length, Foot = (Hock - PawH).Length;

    private static SolidTurn Up(double degrees) => SolidTurn.About(V3.Right, -degrees);
    private static double Soft(double u) => FigureFeet.Soft(u, 1);

    /// <summary>Which way it looks, from its own front: aside and up, in degrees.</summary>
    private static (double Aside, double Up) Looks(FigureActor a, double t, V3 eyes, double yaw)
    {
        double aside = 0, up = 0;
        foreach (var (at, takes, place) in a.Looks)
        {
            if (t <= at) break;
            double w = FigureFeet.Soft(t - at, Math.Max(0.35, takes)), x = 0, z = 0;
            if (place is not null)
            {
                V3 to = place(t) - eyes;
                (x, z) = (Math.Clamp(SolidStage.Nearer(0, Math.Atan2(to.X, -to.Y) * 180 / Math.PI - yaw), -95, 95), Math.Clamp(Math.Atan2(to.Z, Math.Sqrt(to.X * to.X + to.Y * to.Y)) * 180 / Math.PI, -40, 45));
            }
            (aside, up) = (aside + (x - aside) * w, up + (z - up) * w);
        }
        return (aside, up);
    }

    /// <summary>Two bones of a leg from one place to another, bent in a plane: where the joint between them is.</summary>
    /// <param name="bends">1: the joint points behind (an elbow), −1: before (a knee).</param>
    /// <param name="misses">How far the end stays away because the leg is too short.</param>
    private static V3 Bend(V3 from, V3 to, double a, double b, V3 right, double bends, out V3 ends, out double misses)
    {
        V3 d = to - from;
        double far = d.Length, most = (a + b) * 0.9995, least = Math.Abs(a - b) * 1.02 + 1e-6, l = Math.Clamp(far, least, most);
        V3 way = far < 1e-9 ? -V3.Up : d / far;
        misses = Math.Abs(far - l);
        ends = from + way * l;
        V3 about = (right - way * right.Dot(way)).Unit;
        double angle = Math.Acos(Math.Clamp((l * l + a * a - b * b) / (2 * l * a), -1, 1)) * 180 / Math.PI;
        // Hanging down, a turn that goes against the clock about its right side leads behind it.
        return from + SolidTurn.About(about, bends * angle).Of(way) * a;
    }

    /// <summary>Everything about how it stands at a moment, without what swings.</summary>
    /// <param name="looks">It looks at what it is told to; else straight ahead: others look at it, and it may look at them.</param>
    public Placing[] Joints(FigureActor a, double t, bool looks = true) => Joints(a, t, looks, out _);

    public Placing[] Joints(FigureActor a, double t, bool looks, out double[] misses)
    {
        double k = a.Scale;
        var g = a.Gait;
        misses = new double[4];
        var going = a.Going(t);
        var spot = a.SpotAt(t);
        var paws = new BeastPaw[4];
        BeastCarriage c;
        double before = 0, behind = 0;
        if (going?.Paws is { } steps)
        {
            c = steps.Body(t);
            for (int i = 0; i < 4; i++) paws[i] = steps.Paw(i, t);
            // The front turns first, and what is behind follows.
            double lead = 0.11 * Math.Sqrt(k);
            (before, behind) = (SolidStage.Nearer(0, steps.Body(Math.Min(t + lead, going.End)).Yaw - c.Yaw), SolidStage.Nearer(0, steps.Body(Math.Max(t - lead, going.Start)).Yaw - c.Yaw));
        }
        else
        {
            c = new(spot.At, spot.Yaw) { Sits = spot.Rest == BeastRest.Sits ? 1 : 0, Lies = spot.Rest == BeastRest.Lies ? 1 : 0 };
            for (int i = 0; i < 4; i++) paws[i] = new(BeastWays.Home(g, spot, i), spot.Yaw);
        }
        var sway = new FigureSway();
        foreach (var (from, to, way) in a.Sways) if (t > from && t < to) sway += way(t);
        var now = a.At(t);
        double smile = Math.Clamp(now.Face.Mouth.GetValueOrDefault("smile"), 0, 1), sad = Math.Clamp(now.Face.Mouth.GetValueOrDefault("sad"), 0, 1), stand = 1 - c.Sits - c.Lies;

        // ---------------------------------------------------------------- the trunk, over the paws
        double z0 = (paws[0].At.Z + paws[1].At.Z) / 2, z1 = (paws[2].At.Z + paws[3].At.Z) / 2, lifted = c.Goes * (going?.Paws?.Lift ?? 0) * 0.36;
        if (going?.Paws?.Flies is not null) z0 = z1 = c.At.Z + c.Flies; else (z0, z1) = (z0 - lifted, z1 - lifted);
        double round = 2 * Math.PI * c.Round, breath = Math.Sin(2 * Math.PI * 0.31 * t), bob = c.Trots * -0.013 * Math.Cos(2 * round - 2 * Math.PI * 0.46), steps2 = c.Goes * (1 - c.Trots);
        double Mix(double stands, double sits, double lies) => stands * stand + sits * c.Sits + lies * c.Lies;
        double pitch = Mix(0, 55, 7.7) + c.Pitch + Math.Atan2(z1 - z0, 0.49 * k) * 180 / Math.PI * stand;
        SolidTurn all = SolidTurn.About(V3.Up, c.Yaw), chestYaw = SolidTurn.About(V3.Up, c.Yaw + before - 1.6 * steps2 * Math.Cos(round)), hipYaw = SolidTurn.About(V3.Up, c.Yaw + behind + 2.6 * steps2 * -Math.Cos(round));
        V3 aside = all.Of(V3.Right) * (k * 0.008 * steps2 * Math.Cos(round - 2 * Math.PI * 0.455)), at = c.At with { Z = 0 } + aside;
        double y0 = Mix(Pelvis.Y, 0.095, 0.235), y1 = Mix(Chest.Y, -0.075, -0.06), h0 = Mix(Pelvis.Z, 0.151, 0.153) - c.Low * stand + bob, h1 = Mix(Chest.Z, 0.388, 0.192) - c.Low * stand + bob + 0.0016 * breath * (1 - c.Goes);
        // Tipped in a jump, it turns about its middle.
        double tip = 0.15 * Math.Sin(c.Pitch * Math.PI / 180);
        V3 pelvis = at + hipYaw.Of(new V3(0, y0 * k, 0)) + V3.Up * (z0 + (h0 - tip) * k), chest = at + chestYaw.Of(new V3(0, y1 * k, 0)) + V3.Up * (z1 + (h1 + tip) * k);
        double roll = 1.8 * steps2 * Math.Cos(round - 2 * Math.PI * 0.2);
        SolidTurn hips = hipYaw.After(Up(pitch)).After(SolidTurn.About(V3.Away, roll)), ribs = chestYaw.After(Up(pitch - 6 * c.Sits)).After(SolidTurn.About(V3.Away, -0.6 * roll)), waist = hips.To(ribs, 0.5);

        var made = new Placing[_rest.Length];
        void Put(string name, SolidTurn turn, V3 place) => made[_number[name]] = (turn.Placing with { At = place }).After(Placing.Sized(k, k, k));
        Put("hips", hips, pelvis);
        Put("spine", waist, pelvis.To(chest, 0.5) + waist.Of(V3.Up) * (0.0075 * k));
        Put("chest", ribs, chest);

        // ---------------------------------------------------------------- neck and head
        V3 n1 = chest + ribs.Of((Neck1 - Chest) * k);
        double bows = -6 * steps2 - 13 * c.Trots + 2.4 * steps2 * Math.Cos(2 * round - 1.2) - 16 * sad + 1.2 * breath * (1 - c.Goes) - 0.7 * c.Pitch;
        double necks = 0.3 * pitch + bows + 8 * c.Lies, slow = Math.Sin(2 * Math.PI * 0.071 * t + 1.3) * (1 - c.Goes);
        var straight = all.After(Up(necks));
        V3 eyes = n1 + straight.Of((new V3(0, -0.47, 0.765) - Neck1) * k);
        var (side, high) = looks ? Looks(a, t, eyes, c.Yaw) : (0, 0);
        // While it goes it only glances aside.
        (side, high) = (Math.Clamp(side, -95 + 60 * c.Goes, 95 - 60 * c.Goes), Math.Clamp(high, -40 + 15 * c.Goes, 45 - 25 * c.Goes));
        (side, high) = (side + sway.Shake * 1.5 + 2.2 * slow, high - sway.Nod * 1.5 - 0.35 * sway.Bend);
        // While it goes it looks where it goes.
        side += 0.8 * before;
        SolidTurn Neck(double s, double u, double more) => SolidTurn.About(V3.Up, c.Yaw + side * s).After(Up(necks * (1 - more) + high * u));
        SolidTurn t1 = Neck(0.26, 0.18, 0), t2 = Neck(0.56, 0.40, 0.35), head = Neck(1, 1, 1).After(Up(-4 * c.Trots - 9 * sad)).After(SolidTurn.About(V3.Away, sway.Tilt + 0.05 * side + 3 * Math.Sin(2 * Math.PI * 0.053 * t) * (1 - c.Goes)));
        V3 n2 = n1 + t1.Of((Neck2 - Neck1) * k), skull = n2 + t2.Of((Head - Neck2) * k);
        Put("neck1", t1, n1);
        Put("neck2", t2, n2);
        Put("head", head, skull);
        void OnHead(string name, SolidTurn turn) => Put(name, head.After(turn), skull + head.Of((_rest[_number[name]].At - Head) * k));
        double says = Math.Clamp(now.Face.Mouth.GetValueOrDefault("open") + 0.35 * now.Face.Mouth.GetValueOrDefault("round") + 0.25 * now.Face.Mouth.GetValueOrDefault("wide"), 0, 1.2);
        OnHead("jaw", SolidTurn.About(V3.Right, 24 * says + 5 * Math.Max(0, smile - 0.35)));
        foreach (int s in new[] { 0, 1 })
        {
            string one = "LR"[s].ToString();
            double sign = FigurePose.Sign(s);
            // Glad, its ears are a little up; sad or running, they lie back.
            var ear = SolidTurn.About(V3.Right, -18 * c.Trots - 14 * sad + 5 * smile).After(SolidTurn.About(V3.Away, sign * -9 * smile));
            OnHead("ear" + one, ear);
            Put("tip" + one, head.After(ear), skull + head.Of((_rest[_number["ear" + one]].At - Head) * k) + head.After(ear).Of((_rest[_number["tip" + one]].At - _rest[_number["ear" + one]].At) * k));
            OnHead("lidUp" + one, SolidTurn.None);
            OnHead("lidLow" + one, SolidTurn.None);
        }

        // ---------------------------------------------------------------- the tail
        double wags = 0;
        foreach (var (from, to, much) in a.Wags) wags = Math.Max(wags, much * FigureFeet.Soft(t - from, 0.3) * (1 - FigureFeet.Soft(t - to, 0.45)));
        wags = Math.Max(wags, 0.55 * FigureFeet.Soft(smile - 0.42, 0.3));
        var on = hips.After(Up(-(14 * sad + 6 * c.Trots) - 38 * c.Sits * 0.3)).After(SolidTurn.About(V3.Right, 40 * sad));
        V3 tail = pelvis + hips.Of((TailAt[0] - Pelvis) * k);
        for (int i = 0; i < 5; i++)
        {
            double swings = wags * 21 * Math.Sin(2 * Math.PI * 2.3 * t - 0.55 * i) + 5 * steps2 * Math.Sin(round - 0.6 * i) - 0.35 * (before - behind);
            on = on.After(SolidTurn.About(V3.Up, swings * (i == 0 ? 1 : 0.5)));
            Put($"tail{i + 1}", on, tail);
            tail += on.Of((TailAt[i + 1] - TailAt[i]) * k);
        }

        // ---------------------------------------------------------------- the legs
        for (int i = 0; i < 4; i++)
        {
            bool front = i >= 2;
            string one = "LR"[i % 2].ToString();
            double sign = FigurePose.Sign(i % 2), u = paws[i].Swings, lift = u > 0 ? Math.Sin(Math.PI * u) : 0, more = Math.Clamp(paws[i].Far / (0.45 * k), 0.25, 1);
            V3 M(V3 v) => v with { X = v.X * sign };
            var level = front ? chestYaw : hipYaw;
            V3 pad = paws[i].At + V3.Up * (Pad * k), root, start;
            SolidTurn own;
            if (front)
            {
                V3 blade = chest + ribs.Of((M(Blade) - Chest) * k);
                double far = Math.Clamp((level.Back.Of(paws[i].At - blade).Y / k - (PawF.Y - Blade.Y)) / -0.22, -1.2, 1.2) * stand;
                own = level.After(Up(0.2 * pitch + 13 * far + 12 * c.Lies));
                root = blade;
                start = blade + own.Of((M(Shoulder) - M(Blade)) * k);
                Put("blade" + one, own, root);
            }
            else (own, start) = (hips, pelvis + hips.Of((M(Hip) - Pelvis) * k));
            V3 rest = front ? PawF : PawH;
            double off = Math.Clamp((level.Back.Of(paws[i].At - start).Y / k - (front ? PawF.Y - Shoulder.Y : PawH.Y - Hip.Y)) / -0.22, -1.25, 1.25);
            // The lowest bone leans with the way, and folds while the paw is in the air.
            double leans = front ? 17.4 + (off > 0 ? 9 : 26) * off - 62 * lift * lift * more * (1 - 0.35 * u) : 15.3 + (off > 0 ? 12 : 34) * off - 34 * lift * lift * more;
            leans = front ? Mix(leans, 17.4, 80) : Mix(leans, 85, 85);
            if (c.Flies > 0) leans = front ? leans - 24 * Math.Min(1, c.Flies / (0.06 * k)) : leans;
            var facing = SolidTurn.About(V3.Up, paws[i].Yaw);
            double low = front ? Pastern : Foot, a1 = (front ? UpperArm : Thigh) * k, a2 = (front ? ForeArm : Shin) * k;
            V3 Top(double lean) => pad + facing.Of(new V3(0, Math.Sin(lean * Math.PI / 180), Math.Cos(lean * Math.PI / 180))) * (low * k);
            // What is too far for the leg is made up for by the paw: it stands on its toes. In the air it is drawn up.
            double most = (a1 + a2) * 0.997, soft = 0.055 * most, begins = most - soft, longs = (Top(leans) - start).Length;
            if (longs > begins)
            {
                double wanted = begins + soft * (1 - Math.Exp((begins - longs) / soft));
                V3 to = facing.Back.Of(start - pad);
                if (u > 0 && (start - pad).Length - low * k > wanted) { pad += (start - pad).Unit * ((start - pad).Length - low * k - wanted + 1e-6 * k); to = facing.Back.Of(start - pad); }
                double Over(double lean) => (Top(lean) - start).Length - wanted;
                double best = Math.Atan2(to.Y, to.Z) * 180 / Math.PI, x0 = leans, x1 = best;
                for (int n = 0; n < 24; n++) { double mid = (x0 + x1) / 2; if (Over(mid) > 0) x0 = mid; else x1 = mid; }
                leans = x1;
            }
            // Sitting and lying, its knees point a little outwards.
            V3 right = level.After(SolidTurn.About(V3.Up, front ? 0 : sign * (16 * c.Sits + 14 * c.Lies))).Of(V3.Right);
            V3 joint = Bend(start, Top(leans), a1, a2, right, front ? 1 : -1, out var ankle, out misses[i]);
            SolidTurn Along(SolidTurn from, V3 was, V3 way) => from.After(SolidTurn.Between(was.Unit, from.Back.Of(way).Unit));
            var (upper, lower, bone) = front ? ("upper", "fore", "wrist") : ("thigh", "shin", "hock");
            V3 j1 = M(front ? Elbow : Knee), j0 = M(front ? Shoulder : Hip), j2 = M(front ? Wrist : Hock);
            var turned = Along(level, j1 - j0, joint - start);
            Put(upper + one, turned, start);
            var next = Along(level, j2 - j1, ankle - joint);
            Put(lower + one, next, joint);
            var under = Along(facing, M(rest) - j2, pad - ankle);
            Put(bone + one, under, ankle);
            // In the air the paw hangs.
            double hangs = (front ? 52 : 34) * lift * more + (c.Flies > 0 ? 25 * Math.Min(1, c.Flies / (0.06 * k)) : 0);
            Put((front ? "pawF" : "pawH") + one, facing.After(SolidTurn.About(V3.Right, hangs)), pad);
        }
        return made;
    }

    /// <summary>A place of its body, by a word.</summary>
    public V3? Place(FigureActor a, double t, string words)
    {
        var j = Joints(a, t, false);
        double k = a.Scale;
        V3 On(string joint, V3 rest) => j[_number[joint]].Of(rest - _rest[_number[joint]].At);
        string w = FigureWords.Tidy(words);
        string side = w.StartsWith("right", StringComparison.Ordinal) ? "R" : "L";
        V3 S(V3 v) => side == "R" ? v with { X = -v.X } : v;
        return w switch
        {
            "" or "top" or "over" => On("head", new(0, -0.40, Tops)),
            "head" or "face" => On("head", new(0, -0.43, 0.745)),
            "eyes" => On("head", new(0, -0.48, 0.765)),
            "mouth" or "chin" => On("head", new(0, -0.57, 0.69)),
            "neck" => On("neck1", new(0, -0.29, 0.62)),
            "chest" or "front" => On("chest", new(0, -0.27, 0.44)),
            "back" => On("spine", new(0, 0.08, 0.60)),
            "hips" => On("hips", new(0, 0.26, 0.56)),
            "middle" => On("spine", new(0, 0.06, 0.48)),
            "bottom" or "feet" => a.Root(t),
            "left hand" or "right hand" => On("pawF" + side, S(PawF)),
            "left foot" or "right foot" => On("pawH" + side, S(PawH)),
            "left elbow" or "right elbow" => On("fore" + side, S(Elbow)),
            "left knee" or "right knee" => On("shin" + side, S(Knee)),
            "left shoulder" or "right shoulder" or "left" or "right" => On("blade" + side, S(new(0.10, -0.18, 0.50))),
            _ => null,
        };
    }

    // ------------------------------------------------------------------ how it is made

    private static SolidFigure Make()
    {
        var joints = new List<SolidJoint>();
        var places = new List<V3>();
        var number = new Dictionary<string, int>(StringComparer.Ordinal);
        void Joint(string name, string? parent, V3 at)
        {
            int on = parent is null ? -1 : number[parent];
            joints.Add(new SolidJoint(name, on, on < 0 ? at : at - places[on], SolidTurn.None, new(1, 1, 1)));
            places.Add(at);
            number[name] = joints.Count - 1;
        }
        V3 M(V3 v, int s) => s == 0 ? v : v with { X = -v.X };
        V3 eye = new(0.0385, -0.4745, 0.7640);
        const double ball = 0.0135;
        Joint("hips", null, Pelvis);
        Joint("spine", "hips", Middle);
        Joint("chest", "spine", Chest);
        Joint("neck1", "chest", Neck1);
        Joint("neck2", "neck1", Neck2);
        Joint("head", "neck2", Head);
        Joint("jaw", "head", new(0, -0.440, 0.692));
        for (int s = 0; s < 2; s++)
        {
            string one = "LR"[s].ToString();
            Joint("ear" + one, "head", M(new(0.056, -0.388, 0.794), s));
            Joint("tip" + one, "ear" + one, M(new(0.084, -0.396, 0.745), s));
            Joint("lidUp" + one, "head", M(eye, s));
            Joint("lidLow" + one, "head", M(eye, s));
        }
        for (int i = 0; i < 5; i++) Joint($"tail{i + 1}", i == 0 ? "hips" : $"tail{i}", TailAt[i]);
        for (int s = 0; s < 2; s++)
        {
            string one = "LR"[s].ToString();
            Joint("blade" + one, "chest", M(Blade, s));
            Joint("upper" + one, "blade" + one, M(Shoulder, s));
            Joint("fore" + one, "upper" + one, M(Elbow, s));
            Joint("wrist" + one, "fore" + one, M(Wrist, s));
            Joint("pawF" + one, "wrist" + one, M(PawF, s));
            Joint("thigh" + one, "hips", M(Hip, s));
            Joint("shin" + one, "thigh" + one, M(Knee, s));
            Joint("hock" + one, "shin" + one, M(Hock, s));
            Joint("pawH" + one, "hock" + one, M(PawH, s));
        }
        var skeleton = new SolidSkeleton(joints);
        int J(string name) => number[name];

        // ---------------------------------------------------------------- the coat, in one piece
        var clay = new SolidClay().Egg(new(0, -0.095, 0.468), new(0.104, 0.195, 0.146)).Egg(new(0, 0.085, 0.490), new(0.086, 0.20, 0.108), 0.09).Egg(new(0, 0.250, 0.478), new(0.094, 0.122, 0.118), 0.08)
            .Limb(new(0, -0.180, 0.530), new(0, -0.362, 0.700), 0.090, 0.063, 0.07).Egg(new(0, -0.415, 0.748), new(0.074, 0.084, 0.068), 0.035).Limb(new(0, -0.462, 0.724), new(0, -0.566, 0.713), 0.046, 0.0335, 0.032)
            .Limb(new(0, -0.545, 0.722), new(0, -0.583, 0.7165), 0.026, 0.0245, 0.012);
        for (int s = 0; s < 2; s++)
        {
            clay.Egg(M(new(0.066, -0.200, 0.455), s), new(0.046, 0.074, 0.110), 0.05).Limb(M(Shoulder, s), M(Elbow, s), 0.050, 0.036, 0.04).Limb(M(Elbow, s), M(Wrist, s), 0.0335, 0.0225, 0.022).Limb(M(Wrist, s), M(PawF + new V3(0, 0.002, 0.006), s), 0.0225, 0.0235, 0.016)
                .Egg(M(new(0.076, -0.221, 0.0255), s), new(0.0335, 0.046, 0.0265), 0.016);
            clay.Egg(M(new(0.066, 0.222, 0.400), s), new(0.050, 0.092, 0.122), 0.05).Limb(M(Hip, s), M(Knee, s), 0.070, 0.047, 0.04).Limb(M(Knee, s), M(Hock, s), 0.043, 0.0205, 0.024).Limb(M(Hock, s), M(PawH + new V3(0, 0.002, 0.006), s), 0.0210, 0.0225, 0.014)
                .Egg(M(new(0.076, 0.268, 0.0255), s), new(0.0325, 0.046, 0.0265), 0.016);
        }
        double[] thick = { 0.029, 0.024, 0.0215, 0.019, 0.0165, 0.0115 };
        for (int i = 0; i < 5; i++) clay.Limb(TailAt[i] - (i == 0 ? new V3(0, 0.05, 0.02) : V3.Zero), TailAt[i + 1], thick[i], thick[i + 1], i == 0 ? 0.03 : 0.008);
        // Its paws are flat below.
        clay.Within(p => -p.Z, 0.004);
        var skin = clay.Skin((axis, at) => (axis, at) switch { (0, _) => 0.0112, (1, < -0.36) => 0.0098, (1, > 0.33) => 0.0125, (1, _) => 0.0155, (2, < 0.14) => 0.0105, (2, > 0.66) => 0.0096, _ => 0.0155 });

        (int Joint, V3 A, V3 B, double R)[] bones = new (string Name, V3 A, V3 B, double R)[]
        {
            ("hips", new(0, 0.31, 0.475), new(0, 0.175, 0.475), 0.105), ("spine", new(0, 0.165, 0.48), new(0, 0.015, 0.48), 0.10), ("chest", new(0, 0.005, 0.475), new(0, -0.20, 0.475), 0.115),
            ("neck1", Neck1, Neck2, 0.075), ("neck2", Neck2, Head, 0.066), ("head", new(0, -0.39, 0.735), new(0, -0.575, 0.715), 0.055),
        }.Concat(Enumerable.Range(0, 5).Select(i => ($"tail{i + 1}", TailAt[i], TailAt[i + 1], 0.02))).Concat(Enumerable.Range(0, 2).SelectMany(s =>
        {
            string one = "LR"[s].ToString();
            return new (string, V3, V3, double)[]
            {
                ("blade" + one, M(Blade, s), M(Shoulder, s), 0.045), ("upper" + one, M(Shoulder, s), M(Elbow, s), 0.040), ("fore" + one, M(Elbow, s), M(Wrist, s), 0.028), ("wrist" + one, M(Wrist, s), M(PawF, s), 0.022), ("pawF" + one, M(PawF, s), M(PawF + new V3(0, -0.035, 0), s), 0.026),
                ("thigh" + one, M(Hip, s), M(Knee, s), 0.060), ("shin" + one, M(Knee, s), M(Hock, s), 0.032), ("hock" + one, M(Hock, s), M(PawH, s), 0.021), ("pawH" + one, M(PawH, s), M(PawH + new V3(0, -0.035, 0), s), 0.026),
            };
        })).Select(b => (J(b.Item1), b.Item2, b.Item3, b.Item4)).ToArray();
        // A place goes with the bones it is near to, the more the nearer.
        List<(int, double)> Follow(V3 p) => bones.Select(b =>
        {
            V3 d = b.B - b.A;
            double w = Math.Clamp((p - b.A).Dot(d) / Math.Max(1e-12, d.Dot(d)), 0, 1), far = Math.Max(0, (p - b.A - d * w).Length - 0.6 * b.R) + 0.007;
            return (b.Joint, 1 / (far * far * far * far * far));
        }).ToList();
        double Step(double at, double half) => FigureOwn.Step(at, half);
        // White are its muzzle, its throat, its paws and the tip of its tail.
        double White(V3 p) => Math.Max(Math.Max(Step(-0.505 - p.Y - 0.9 * Math.Max(0, p.Z - 0.735), 0.012), Step(0.095 - p.Z, 0.012)), Math.Max(p.Y > 0.4 ? Step((p - TailAt[5]).Length * -1 + 0.075, 0.012) : 0, p.Z > 0.33 ? Step(1 - (new V3(p.X / 0.062, (p.Y + 0.285) / 0.105, (p.Z - 0.455) / 0.135)).Length, 0.12) : 0));
        SkinMaker coat = new(), ears = new(), nose = new(), eyes = new(), collar = new(), tongue = new();
        // One skin: what is white has its own piece of it, so that it can have its own colour, and the edge between them is soft.
        V3 whites = FigureOwn.Linear("#F6EFE3");
        coat.Add(skin, Follow, (p, _) => White(p) is > 0.002 and var w ? (whites, w) : null);

        var jaw = new SolidClay().Limb(new(0, -0.440, 0.690), new(0, -0.553, 0.6835), 0.0305, 0.0215).Within(p => p.Z - 0.6965, 0.006);
        coat.Add(jaw.Skin((_, _) => 0.0078), _ => new[] { (J("jaw"), 1.0) }, (p, _) => (whites, Step(-0.500 - p.Y, 0.014)));
        tongue.Add(new SolidClay().Egg(new(0, -0.517, 0.6965), new(0.0165, 0.052, 0.0052)).Skin((axis, _) => axis == 2 ? 0.0036 : 0.0085), _ => new[] { (J("jaw"), 1.0) });
        nose.Add(new SolidClay().Egg(new(0, -0.6035, 0.7265), new(0.0195, 0.0145, 0.0140)).Skin((_, _) => 0.0042), _ => new[] { (J("head"), 1.0) });
        for (int s = 0; s < 2; s++)
        {
            string one = "LR"[s].ToString();
            V3 on = M(eye, s);
            eyes.Add(new SolidClay().Ball(on, ball).Skin((_, _) => 0.0038), _ => new[] { (J("head"), 1.0) });
            FigureOwn.Lid(coat, on, ball * 1.09, ball, J("lidUp" + one), 1, true);
            FigureOwn.Lid(coat, on, ball * 1.07, ball, J("lidLow" + one), -1, true);
            // An ear hangs from the top of the head, is wide in the middle and round at its end.
            double lean = 27 * FigurePose.Sign(s);
            var flap = new SolidClay().Egg(M(new(0.0795, -0.394, 0.752), s), new(0.0085, 0.034, 0.056), 0, SolidTurn.About(V3.Away, -lean)).Limb(M(new(0.050, -0.386, 0.798), s), M(new(0.066, -0.390, 0.788), s), 0.013, 0.011, 0.016);
            V3 first = places[J("ear" + one)], tip = places[J("tip" + one)];
            ears.Add(flap.Skin((_, _) => 0.0074), p => { double w = Step(first.Z - 0.032 - p.Z, 0.018); return new[] { (J("ear" + one), 1 - w), (J("tip" + one), w) }; });
        }
        V3 axis_ = (Neck2 - Neck1).Unit;
        collar.Add(new SolidClay().Ring(new(0, -0.262, 0.602), axis_, (0.0815, 0.0815), 0.0105).Ball(new V3(0, -0.262, 0.602) + axis_.Cross(V3.Right).Unit * -0.0985, 0.0130, 0.004).Skin((_, _) => 0.0074), p => new[] { (J("neck1"), 0.8), (J("neck2"), 0.2) });

        const string key = "figure dog";
        SolidMaterial soft = new("plain", 0.85), wet = new("plastic", 0.22, Coat: 0.6), dull = new("plain", 0.9);
        FigurePart Part(string slot, string name, SkinMaker of, SolidMaterial material) => new(slot, of.Done($"{key} {name}", skeleton, Tops), material);
        var bodies = FigureBones.Loose(skeleton, J("hips"), new(-0.12, -0.62, 0), new(0.12, 0.58, Tops));
        bodies.Beast = new FigureBeast(skeleton, number);
        return new SolidFigure
        {
            Key = key, Bones = bodies, Own = true, Wears = "collar",
            Why = "a dog has no hands and no face like a person.",
            Parts = new[] { Part("coat", "coat", coat, soft), Part("ears", "ears", ears, dull), Part("nose", "nose", nose, wet), Part("eyes", "eyes", eyes, wet), Part("collar", "collar", collar, soft), Part("tongue", "tongue", tongue, wet) },
            Colours = new Dictionary<string, string> { ["coat"] = "#C68A4E", ["ears"] = "#8A5630", ["nose"] = "#2B2320", ["eyes"] = "#2A1A12", ["collar"] = "#C8403A", ["tongue"] = "#DC7C82" },
            Faces = new FigureFaces { Open = (-52, 40), Joints = number.Where(n => n.Key.StartsWith("lid", StringComparison.Ordinal)).ToDictionary(n => n.Key, n => n.Value) },
        };
    }
}
