namespace ClickTrail.Core.Video;

public sealed partial class StagePlan
{
    /// <summary>
    /// The legs at a moment: where the body is (a share of the width), how far it is pushed down (art units, more than 0
    /// down), its squash, each foot's place from the body (a share of the width) and height off the ground (art
    /// units), the arm swing, the lean, how far the arms go up, and which way it faces.
    /// </summary>
    internal readonly record struct Legs(double X, double Bob, (double X, double Y) Squash, (double Dx, double Up) FootL, (double Dx, double Up) FootR,
        double Swing, double Lean, double ArmsUp, int Facing, bool Moving);

    private static double Smooth(double u) => u <= 0 ? 0 : u >= 1 ? 1 : u * u * (3 - 2 * u);

    /// <summary>Half the width of a sample's head, hair or hat included (0 for the author's own art, whose head is a picture).</summary>
    internal static double HeadHalfWidth(Rig rig)
    {
        int head = rig["head"];
        if (!rig.Sample || head < 0) return 0;
        double most = 0;
        foreach (var shape in rig.Parts[head].Shapes)
        {
            var p = shape.Points;
            if (shape.Kind == RigShapeKind.Ellipse) most = Math.Max(most, p[2]);
            else if (shape.Kind == RigShapeKind.Polygon && p.Length >= 2)
            {
                double lo = double.MaxValue, hi = double.MinValue;
                for (int k = 0; k + 1 < p.Length; k += 2) { lo = Math.Min(lo, p[k]); hi = Math.Max(hi, p[k]); }
                most = Math.Max(most, (hi - lo) / 2);
            }
        }
        return most;
    }

    internal Legs LegsAt(Actor a, double t)
    {
        double x = a.X0, ended = double.NegativeInfinity;
        int facing = Characters.ViewOf(ThetaAt(a, t).Theta).Facing;
        foreach (var tr in a.Travels)
        {
            if (t >= tr.T0 && t < tr.T1) return Walking(a, tr, t);
            if (t >= tr.T1 && tr.T1 > ended) { ended = tr.T1; x = tr.InPlace ? x : tr.X1; }
        }
        foreach (var j in a.Jumps)
        {
            if (t >= j.T0 && t < j.End) return Jumping(a, j, t, facing);
            if (t >= j.End && j.End > ended) { ended = j.End; x = j.X1; }
        }
        // Standing: the last place it went to, whichever came last.
        x = a.X0;
        double latest = double.NegativeInfinity;
        foreach (var tr in a.Travels) if (t >= tr.T1 && tr.T1 > latest && !tr.InPlace) { latest = tr.T1; x = tr.X1; }
        foreach (var j in a.Jumps) if (t >= j.End && j.End > latest) { latest = j.End; x = j.X1; }
        return new Legs(x, 0, (1, 1), (0, 0), (0, 0), 0, 0, 0, facing, false);
    }

    private Legs Walking(Actor a, Travel tr, double t)
    {
        double p = (t - tr.T0) / tr.StepTime;
        int k = Math.Min((int)Math.Floor(p), tr.Swings - 1), n = tr.Swings - 1;
        double u = Math.Clamp(p - k, 0, 1), d = tr.Lead, body, swingDx, plantDx;
        if (tr.InPlace)
        {
            // On the spot: the foot on the ground slides back under the body as if the ground moved.
            body = tr.X0;
            swingDx = (-0.5 + Smooth(u)) * d * tr.Facing;
            plantDx = (0.5 - u) * d * tr.Facing;
        }
        else
        {
            // Each step the back foot goes past the front one; the last brings the feet together.
            double from = k >= 2 ? tr.X0 + (k - 1) * d : tr.X0, to = k < n ? tr.X0 + (k + 1) * d : tr.X1, planted = k == 0 ? tr.X0 : k == n ? tr.X1 : tr.X0 + k * d;
            // The body passes over the planted foot; it speeds up over the first step and slows over the last.
            double uu = k == 0 ? u * u : k == n ? 1 - (1 - u) * (1 - u) : u;
            double foot = from + (to - from) * Smooth(u);
            body = (planted + from + (to - from) * uu) / 2;
            swingDx = foot - body;
            plantDx = planted - body;
        }
        double lift = tr.Lift * Math.Sin(Math.PI * u) * (k == n && !tr.InPlace ? 0.7 : 1);
        bool leftSwings = k % 2 == 0;
        double fade = Math.Min(1, (t - tr.T0) / tr.StepTime) * Math.Min(1, (tr.T1 - t) / tr.StepTime);
        double swing = (tr.Run ? 0.75 : 0.45) * Math.Sin(Math.PI * (k + u) - Math.PI / 2) * fade;
        var swingFoot = (swingDx, lift);
        var plantFoot = (plantDx, 0.0);
        double bob = -tr.Bob * Math.Sin(Math.PI * u);
        return new Legs(body, bob, tr.Run ? (0.98, 1.03) : (1, 1), leftSwings ? swingFoot : plantFoot, leftSwings ? plantFoot : swingFoot,
            swing, (tr.Run ? 0.16 : 0.05) * fade, 0, tr.Facing, true);
    }

    private Legs Jumping(Actor a, Jump j, double t, int facing)
    {
        double H = a.Front.Height, tau = t - j.T0, crouch = 0.09 * H;
        if (tau < 0.2)
        {
            double c = Smooth(tau / 0.2);
            return new Legs(j.X0, crouch * c, (1 + 0.03 * c, 1 - 0.03 * c), (0, 0), (0, 0), 0, 0.06 * c, -0.35 * c, facing, true);
        }
        if (tau < 0.28)
        {
            double c = (tau - 0.2) / 0.08, stretch = 1 + 0.12 * c;
            return new Legs(j.X0, crouch * (1 - c), (1 / Math.Sqrt(stretch), stretch), (0, 0), (0, 0), 0, 0.06 * (1 - c), -0.35 + 1.35 * c, facing, true);
        }
        if (tau < 0.28 + j.Air)
        {
            double u = (tau - 0.28) / j.Air, stretch = 1 + 0.12 * (1 - u) * (1 - u);
            // In the air the feet go up with the body, tucked in a little at the top.
            double lift = 4 * j.Height * u * (1 - u), tuck = 0.06 * H * Math.Sin(Math.PI * u);
            return new Legs(j.X0 + (j.X1 - j.X0) * u, -lift, (1 / Math.Sqrt(stretch), stretch), (0, tuck + lift), (0, tuck + lift), 0, 0,
                1 - 0.6 * u, facing, true);
        }
        double s = tau - 0.28 - j.Air;
        if (s < 0.1)
        {
            double c = Smooth(s / 0.1);
            return new Legs(j.X1, 0.07 * H * c, (1 + 0.08 * c, 1 - 0.1 * c), (0, 0), (0, 0), 0, 0.05 * c, 0.4 * (1 - c), facing, true);
        }
        double settle = s - 0.1, wobble = Math.Exp(-8 * settle) * Math.Cos(12 * settle);
        return new Legs(j.X1, 0.07 * H * wobble, (1 + 0.08 * wobble, 1 - 0.1 * wobble), (0, 0), (0, 0), 0, 0.05 * Math.Max(0, wobble), 0, facing, true);
    }

    /// <summary>The turn of the character at a moment (see <see cref="Characters.ThetaOf"/>), and how much it is squashed across as a drawing is swapped.</summary>
    internal (double Theta, double Squash) ThetaAt(Actor a, double t)
    {
        double theta = a.Theta0, squash = 1;
        foreach (var (at, th) in a.Turns)
        {
            if (at <= t) theta = th;
            double near = Math.Abs(t - at);
            if (near < 0.07) squash = Math.Min(squash, 1 - 0.1 * (1 - near / 0.07));
        }
        return (theta, squash);
    }

    private static double Wrap(double a) => Math.IEEERemainder(a, 2 * Math.PI);

    private static double Mix(double a, double b, double w) => a + Wrap(b - a) * w;

    private static double Track(float[] values, double t)
    {
        if (values.Length == 0) return 0;
        double i = t * 60;
        if (i <= 0) return values[0];
        int k = (int)i;
        if (k >= values.Length - 1) return values[^1];
        return values[k] + (values[k + 1] - values[k]) * (i - k);
    }

    /// <summary>A pose of an arm: raised (0 hanging, π/2 out level, π straight up) and bent at the elbow; or reaching a point (art units); and its hand.</summary>
    /// <summary>An arm: raised and bent by angles, or reaching a point (its elbow down when <paramref name="Front"/>, as a hand comes up to the chin).</summary>
    private readonly record struct ArmPose(double Raise, double Bend, (double X, double Y)? Reach, string Hand, double Wrist = 0, bool Front = false);

    /// <summary>How a character is at a moment.</summary>
    public StagePose Pose(int index, double t)
    {
        var a = Actors[index];
        var (theta, turnSquash) = ThetaAt(a, t);
        var (view, viewFacing) = Characters.ViewOf(theta);
        var rig = a.Rigs.GetValueOrDefault(view) ?? a.Front;
        var legs = LegsAt(a, t);
        int facing = view is "front" or "back" ? 1 : viewFacing;
        bool sideways = view is "side" or "three-quarter";
        var angles = new double[rig.Parts.Count];
        double H = rig.Height, units = Aspect * H / a.Spec.Size;
        var move = (0.0, legs.Bob);
        int root = rig.Root;
        var anchor = (rig.Parts[root].Pivot.X, rig.Ground);
        double phase = index * 1.7;

        // Torso and head: a lean as it walks and as it settles, breathing, and the head kept nearly level.
        double lean = legs.Lean + Track(a.Lean, t);
        int torso = rig["torso"], head = rig["head"];
        double breathe = 0.012 * Math.Sin(2 * Math.PI * 0.22 * t + phase);
        if (torso >= 0) angles[torso] = (sideways ? lean : lean * 0.25) + breathe;
        double headTurn = 0.015 * Math.Sin(2 * Math.PI * 0.17 * t + phase + 1) - (sideways ? lean * 0.5 : 0);
        // Speaking, the head nods a little with the words, as people do: it comes in and goes out with the line.
        double speaking = 0;
        foreach (var s in a.Speaking) speaking = Math.Max(speaking, Math.Clamp((t - s.T0) / 0.3, 0, 1) * Math.Clamp((s.T1 - t) / 0.3, 0, 1));
        headTurn += 0.03 * speaking * Math.Sin(2 * Math.PI * 1.4 * t + phase);

        // A held pose of the character's own (or a gesture's other parts), blended in.
        var arms = ArmsAt(a, t);

        // Reaching low: the knees bend (and, seen from the side, the body leans in) until the shoulder is near enough.
        double crouch = 0;
        foreach (var (doing, weight, s) in new[] { (arms.L, arms.WL, "L"), (arms.R, arms.WR, "R") })
            if (doing?.Reach is { } goal && rig["upperArm" + s] is var up && up >= 0)
            {
                var shoulder = rig.Parts[up].Pivot;
                double arm = (rig.Length("upperArm" + s, "forearm" + s) + rig.Length("forearm" + s, "hand" + s)) * 0.95;
                double across = goal.X - shoulder.X, below = goal.Y - (shoulder.Y + move.Item2);
                double can = Math.Sqrt(Math.Max(0, arm * arm - across * across));
                if (below > can) crouch = Math.Max(crouch, Math.Min(below - can, (sideways ? 0.32 : 0.16) * H) * weight);
            }
        move = (move.Item1, move.Item2 + crouch);
        if (torso >= 0 && sideways) angles[torso] += 0.45 * crouch / (0.32 * H);
        if (arms.Angles is { } own)
            foreach (var (part, angle) in own.Angles)
                if (part < angles.Length && !IsArm(rig, part)) angles[part] = Mix(angles[part], angle, own.Weight);

        // Looking: the eyes go to the thing looked at; seen from the side, the head tips up or down towards it.
        var gaze = GazeAt(a, index, t);
        double pitch = sideways ? Math.Clamp(Math.Atan2(gaze.Dy, Math.Max(0.05, Math.Abs(gaze.Dx))) * 0.45, -0.3, 0.3) * gaze.Weight : 0;
        headTurn += pitch + (view == "front" ? 0.06 * gaze.G.X : 0);
        foreach (var (t0, shake) in a.Nods)
        {
            double u = (t - t0) / 0.7;
            if (u is < 0 or > 1) continue;
            headTurn += shake ? 0.08 * Math.Sin(2 * Math.PI * u * 2.5) * (1 - u) : 0.14 * Math.Sin(2 * Math.PI * u * 2) * (1 - u) * (sideways ? 1 : 0.6);
            if (shake) gaze = gaze with { G = (Math.Clamp(gaze.G.X + 0.7 * Math.Sin(2 * Math.PI * u * 2.5) * (1 - u), -1, 1), gaze.G.Y) };
        }
        if (arms.Shrug > 0) headTurn += 0.1 * arms.Shrug;
        if (head >= 0) angles[head] += headTurn;

        // Legs: the feet go where they are planted (or lifted), the knees bend forward to reach them.
        if (rig.Has("thighL", "shinL", "footL", "thighR", "shinR", "footR"))
        {
            // Feet far apart: the body comes down until both legs reach, so a planted foot stays on the floor.
            double drop = 0;
            foreach (var (s, foot) in new[] { ("L", legs.FootL), ("R", legs.FootR) })
            {
                var hip = rig.Parts[rig["thigh" + s]].Pivot;
                var ankle = rig.Parts[rig["foot" + s]].Pivot;
                double leg = rig.Length("thigh" + s, "shin" + s) + rig.Length("shin" + s, "foot" + s);
                double across = ankle.X + foot.Dx * units * facing - hip.X - move.Item1, below = ankle.Y - foot.Up - hip.Y - move.Item2;
                double can = Math.Sqrt(Math.Max(0, leg * leg - across * across));
                if (below > can) drop = Math.Max(drop, below - can);
            }
            move = (move.Item1, move.Item2 + drop);
            foreach (var (s, foot) in new[] { ("L", legs.FootL), ("R", legs.FootR) })
            {
                int thigh = rig["thigh" + s], shin = rig["shin" + s], ft = rig["foot" + s];
                var hip = (rig.Parts[thigh].Pivot.X + move.Item1, rig.Parts[thigh].Pivot.Y + move.Item2);
                var ankle = rig.Parts[ft].Pivot;
                var target = (ankle.X + foot.Dx * units * facing, ankle.Y - foot.Up);
                double l1 = rig.Length("thigh" + s, "shin" + s), l2 = rig.Length("shin" + s, "foot" + s);
                var bend = sideways ? (1.0, 0.0) : (Math.Sign(ankle.X - anchor.Item1 + 1e-9), 0.2);
                var reach = RigBones.Reach(hip, l1, l2, target, bend);
                double dir1 = Math.Atan2(rig.Parts[shin].Pivot.Y - rig.Parts[thigh].Pivot.Y, rig.Parts[shin].Pivot.X - rig.Parts[thigh].Pivot.X);
                double dir2 = Math.Atan2(ankle.Y - rig.Parts[shin].Pivot.Y, ankle.X - rig.Parts[shin].Pivot.X);
                double hips = rig.WorldTurn(rig.Parts[thigh].Parent, angles);
                angles[thigh] = Wrap(reach.Upper - hips - dir1);
                angles[shin] = Wrap(reach.Lower - hips - angles[thigh] - dir2);
                angles[ft] = Wrap(-(hips + angles[thigh] + angles[shin]) - (foot.Up > 0.5 && sideways ? 0.25 * Math.Min(1, foot.Up / (0.05 * H)) : 0));
            }
        }

        // Arms: hanging (swinging as it walks, up as it jumps), or doing what their step says, blended in and out.
        var drawings = new Dictionary<int, string>();
        var inFront = new List<int>();
        if (rig.Has("upperArmL", "forearmL", "handL", "upperArmR", "forearmR", "handR"))
        {
            var placed = rig.Place(angles, move);
            foreach (var s in new[] { "L", "R" })
            {
                int upper = rig["upperArm" + s], fore = rig["forearm" + s], hand = rig["hand" + s];
                double sign = sideways ? -1 : (s == "L" ? 1 : -1);
                double swing = s == "L" ? -legs.Swing : legs.Swing;
                // Hanging (and brought forward as the knees bend, so a hand never goes into the floor).
                double low = crouch / (0.32 * H);
                var rest = new ArmPose(0.07 + (sideways ? swing : 0) + legs.ArmsUp * 2.3 + low * 0.9, 0.12 + (sideways ? Math.Max(0, swing) * 0.4 : 0) + legs.ArmsUp * 0.2 + low * 0.9, null, "open");
                var (pose, weight) = s == "L" ? (arms.L, arms.WL) : (arms.R, arms.WR);
                var shoulder = placed[upper].Apply(rig.Parts[upper].Pivot.X, rig.Parts[upper].Pivot.Y);
                double parent = rig.WorldTurn(rig.Parts[upper].Parent, angles);
                double dirU = Math.Atan2(rig.Parts[fore].Pivot.Y - rig.Parts[upper].Pivot.Y, rig.Parts[fore].Pivot.X - rig.Parts[upper].Pivot.X);
                double dirF = Math.Atan2(rig.Parts[hand].Pivot.Y - rig.Parts[fore].Pivot.Y, rig.Parts[hand].Pivot.X - rig.Parts[fore].Pivot.X);
                (double U, double F) Angles(ArmPose p)
                {
                    if (p.Reach is { } goal)
                    {
                        double l1 = rig.Length("upperArm" + s, "forearm" + s), l2 = rig.Length("forearm" + s, "hand" + s) + 0.03 * H;
                        double outward = Math.Sign(shoulder.Item1 - anchor.Item1 + (s == "L" ? -1e-6 : 1e-6));
                        var bend = p.Front ? (sideways ? 0.3 : outward * 0.3, 1.0) : sideways ? (-1.0, 0.6) : (outward, 0.4);
                        var r = RigBones.Reach(shoulder, l1, l2, goal, bend);
                        double u = Wrap(r.Upper - parent - dirU);
                        return (u, Wrap(r.Lower - parent - u - dirF));
                    }
                    return (Wrap(sign * p.Raise), Wrap(sign * p.Bend));
                }
                var (ru, rf) = Angles(rest);
                double au = ru, af = rf;
                if (pose is { } doing && weight > 0)
                {
                    var (gu, gf) = Angles(doing);
                    au = Mix(ru, gu, weight);
                    af = Mix(rf, gf, weight);
                    if (weight > 0.5 && doing.Hand != "open") drawings[hand] = doing.Hand;
                    if (weight > 0.3 && doing.Front) { inFront.Add(fore); inFront.Add(hand); }
                    angles[hand] = doing.Wrist * weight * sign;
                }
                if (arms.Angles is { } held)
                {
                    if (held.Angles.TryGetValue(upper, out var hu)) au = Mix(au, hu, held.Weight);
                    if (held.Angles.TryGetValue(fore, out var hf)) af = Mix(af, hf, held.Weight);
                    if (held.Angles.TryGetValue(hand, out var hh)) angles[hand] = Mix(angles[hand], hh, held.Weight);
                }
                angles[upper] = au;
                angles[fore] = af;
            }
            foreach (var (prop, _) in PropTimes)
            {
                var (holder, which) = PropAt(prop, t);
                if (holder == index && rig["hand" + which] is var h && h >= 0) drawings[h] = "fist";
            }
        }

        // Soft parts swing after the body.
        foreach (var (name, track) in a.Soft)
            if (rig[name] is var part && part >= 0) angles[part] += Track(track, t);

        // Drawings swapped by name (and the author's drawing for this view, when it has one), and parts moved in front or behind.
        var layers = new Dictionary<int, double>();
        foreach (var part in inFront) layers[part] = 10;      // a hand at the chin is in front of the face
        foreach (var (at, partName, drawing, layer) in a.Swaps)
        {
            if (at > t || rig[partName] is var part && part < 0) continue;
            if (drawing is not null) drawings[part] = drawing;
            if (layer is not null) layers[part] = layer == "front" ? 10 : -10;
        }
        if (!rig.Sample)
            for (int p = 0; p < rig.Parts.Count; p++)
                if (!drawings.ContainsKey(p) && rig.Parts[p].ImageSwaps.ContainsKey(view)) drawings[p] = view;

        var face = FaceAt(a, t);
        if (arms.Shrug > 0) face = face with { BrowY = face.BrowY + 0.5 * arms.Shrug };
        var (eyeL, eyeR) = EyesAt(a, t);
        var (browL, browR) = BrowsAt(a, t);
        var (mouth, talking) = MouthAt(a, t);
        return new StagePose
        {
            Rig = rig, X = legs.X, Facing = facing, Squash = (legs.Squash.X * turnSquash, legs.Squash.Y), Move = move, Angles = angles, Anchor = anchor,
            Size = a.Spec.Size, Drawings = drawings, Layers = layers, Face = face, EyeL = eyeL, EyeR = eyeR, BrowL = browL, BrowR = browR,
            Gaze = gaze.G, Mouth = mouth, Talking = talking, Colours = ColoursAt(a, rig, t),
        };
    }

    private static bool IsArm(Rig rig, int part) => rig.Parts[part].Name is var n &&
        (n.StartsWith("upperArm", StringComparison.OrdinalIgnoreCase) || n.StartsWith("forearm", StringComparison.OrdinalIgnoreCase) || n.StartsWith("hand", StringComparison.OrdinalIgnoreCase));

    private sealed record HeldAngles(Dictionary<int, double> Angles, double Weight);

    private readonly record struct ArmState(ArmPose? L, double WL, ArmPose? R, double WR, HeldAngles? Angles, double Shrug);

    /// <summary>What the arms are doing at a moment, each with how far it is blended in.</summary>
    private ArmState ArmsAt(Actor a, double t)
    {
        ArmPose? l = null, r = null;
        double wl = 0, wr = 0, shrug = 0;
        HeldAngles? held = null;
        var rig = a.Front;
        foreach (bool left in new[] { true, false })
        {
            // The last thing this arm started doing; a held pose stays until the next.
            ArmAction? doing = null;
            foreach (var m in a.Arms)
                if ((left ? m.Left : m.Right) && m.T0 <= t) doing = m;
            if (doing is null) continue;
            double since = t - doing.T0, length = doing.T1 - doing.T0;
            double fadeIn = doing.Kind is "reach" or "give" or "shake" ? 0.45 : doing.Kind == "beat" ? 0.18 : 0.25;
            double w = Smooth(since / fadeIn);
            if (!doing.Hold) w *= Smooth((doing.T1 - t) / 0.3);
            if (!doing.Hold && t >= doing.T1) w = 0;
            if (w <= 0) continue;
            var pose = PoseOf(a, doing, left, since, length, t);
            if (doing.Kind == "angles" && doing.Angles is { } angles) { held = new HeldAngles(angles, w); continue; }
            if (doing.Kind == "shrug") shrug = Math.Max(shrug, w);
            if (pose is null) continue;
            if (left) { l = pose; wl = w; } else { r = pose; wr = w; }
        }
        return new ArmState(l, wl, r, wr, held, shrug);
    }

    private ArmPose? PoseOf(Actor a, ArmAction m, bool left, double since, double length, double t)
    {
        var rig = a.Front;
        int index = Actors.IndexOf(a);
        double H = rig.Height;
        (double X, double Y)? ToArt((double X, double Y)? share)
        {
            if (share is not { } p) return null;
            var pose = Pose0(index, t);
            return pose.InArt(p.X, p.Y, Aspect, Stage.Floor);
        }
        double s = left ? -1 : 1;
        double chestY = rig.Parts[rig["upperArmL"]].Pivot.Y + 0.08 * H, hipY = rig.Parts[rig.Root].Pivot.Y;
        double torsoW = Math.Abs(rig.Parts[rig["upperArmL"]].Pivot.X - rig.Parts[rig["upperArmR"]].Pivot.X) / 2 + 0.01 * H;
        switch (m.Kind)
        {
            case "wave":
            {
                // The hand waves beside the head: with a head wide for the arm (a caricature), the arm is raised less
                // high and more out to the side, so the hand is not hidden behind the head.
                double arm = rig.Length("upperArmL", "forearmL") + rig.Length("forearmL", "handL");
                double wide = HeadHalfWidth(rig) / Math.Max(1e-6, arm);
                if (wide > 0.7 && Pose0(index, t).Rig is { View: "side" or "three-quarter" } turned)
                {
                    // Turned, such a head fills all the arm can reach above the shoulder: the hand is held out in front
                    // at the chin, waving up and down, drawn in front of the head.
                    var shoulder = turned.Parts[turned[left ? "upperArmL" : "upperArmR"]].Pivot;
                    double wag = 0.03 * H * Math.Sin(2 * Math.PI * 3.2 * since) * Smooth(since / 0.3);
                    return new ArmPose(0, 0, (shoulder.X + arm * 1.2, shoulder.Y - 0.09 * H + wag), "open", Front: true);
                }
                double extra = Math.Max(0, wide - 0.7), up = 2.55 - extra * 1.6;
                double bend = 0.35 - extra * 0.7, swing = 0.45 - extra * 0.35;
                return new ArmPose(up, bend + swing * Math.Sin(2 * Math.PI * 3.2 * since) * Smooth(since / 0.3), null, "open");
            }
            case "point" when ToArt(m.Point) is { } goal:
            {
                var shoulder = rig.Parts[rig[left ? "upperArmL" : "upperArmR"]].Pivot;
                double dx = goal.X - shoulder.X, dy = goal.Y - shoulder.Y, d = Math.Max(1e-6, Math.Sqrt(dx * dx + dy * dy));
                double reach = (rig.Length("upperArmL", "forearmL") + rig.Length("forearmL", "handL")) * 0.98;
                return new ArmPose(0, 0, (shoulder.X + dx / d * reach, shoulder.Y + dy / d * reach), "point");
            }
            case "point":
                return new ArmPose(1.5, 0.05, null, "point");
            case "shrug":
                return new ArmPose(0.45, 1.55, null, "open");
            case "open":
                return new ArmPose(0.8, 0.45, null, "open");
            case "beat":
            {
                double apex = m.Apex, k = since - apex;
                double bend = k < 0 ? 1.25 - 0.1 * Smooth((since) / Math.Max(0.01, apex)) : 1.15 - 0.4 * Math.Exp(-k * 9) * Math.Sin(Math.Min(Math.PI, k * 14) + 0.6);
                return new ArmPose(0.35, k < 0 ? bend : 0.75 + 0.4 * Smooth(k / 0.3), null, "open");
            }
            case "thumbs":
                return new ArmPose(0.5, 1.6, null, "thumb");
            case "think" when left == false || !m.Right:
            {
                var mouth = Place0(index, t, rig["head"], rig.MouthAt);
                return new ArmPose(0, 0, (mouth.X + 0.01 * H * (left ? -1 : 1), mouth.Y + 0.06 * H), "fist", Front: true);
            }
            case "think":
                return null;
            case "clap":
            {
                double gap = 0.02 * H + 0.06 * H * Math.Abs(Math.Cos(Math.PI * Math.Max(0, since - 0.17) / 0.32));
                return new ArmPose(0, 0, (s * gap, chestY + 0.03 * H), "open");
            }
            case "hips":
                return new ArmPose(0, 0, (s * (torsoW + 0.01 * H), hipY - 0.03 * H), "fist");
            case "cross":
                return new ArmPose(0, 0, (-s * torsoW * 0.7, chestY + 0.07 * H), "fist");
            case "rest":
                return new ArmPose(0.07, 0.12, null, "open");
            case "reach" when ToArt(m.Point) is { } goal:
            {
                // Picking something up holds the hand there a moment; reaching holds until the step's time is over.
                return new ArmPose(0, 0, goal, "open");
            }
            case "give" or "shake" when ToArt(m.Point) is { } goal:
            {
                double shake = m.Kind == "shake" && since is > 0.45 and < 1.35 ? 0.025 * H * Math.Sin(2 * Math.PI * (since - 0.45) / 0.3) : 0;
                return new ArmPose(0, 0, (goal.X, goal.Y + shake), "open");
            }
            default:
                return null;
        }
    }

    /// <summary>The pose without arms or face, for finding where things are (in the art's units) without going round in circles.</summary>
    private StagePose Pose0(int index, double t)
    {
        var a = Actors[index];
        var (theta, turn) = ThetaAt(a, t);
        var (view, viewFacing) = Characters.ViewOf(theta);
        var rig = a.Rigs.GetValueOrDefault(view) ?? a.Front;
        var legs = LegsAt(a, t);
        return new StagePose
        {
            Rig = rig, X = legs.X, Facing = view is "front" or "back" ? 1 : viewFacing, Squash = (legs.Squash.X * turn, legs.Squash.Y),
            Move = (0, legs.Bob), Angles = new double[rig.Parts.Count], Anchor = (rig.Parts[rig.Root].Pivot.X, rig.Ground), Size = a.Spec.Size,
        };
    }

    private (double X, double Y) Place0(int index, double t, int part, (double X, double Y) point)
    {
        var pose = Pose0(index, t);
        if (part < 0 || part >= pose.Rig.Parts.Count) return point;
        return pose.Rig.Place(pose.Angles, pose.Move)[part].Apply(point.X, point.Y);
    }

    private readonly record struct Gaze((double X, double Y) G, double Dx, double Dy, double Weight);

    /// <summary>Where a character looks: what it was last told to look at, or whoever is speaking to it, else at the viewer.</summary>
    private Gaze GazeAt(Actor a, int index, double t)
    {
        (double At, string? Target, (double X, double Y)? Point)? best = null;
        foreach (var (at, until, target, point) in a.Looks)
            if (at <= t && t < until && (best is null || at >= best.Value.At)) best = (at, target, point);
        if (best is not { } look) return new Gaze((0, 0), 0, 0, 0);
        (double X, double Y)? spot = look.Point;
        if (spot is null && look.Target is { } name)
        {
            int other = Actors.FindIndex(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (other == index) return new Gaze((0, 0), 0, 0, 0);
            if (other >= 0) spot = (LegsAt(Actors[other], t).X, Stage.Floor - Actors[other].Spec.Size * 0.82);
            else if (Stage.Props?.GetValueOrDefault(name) is { } prop)
            {
                var (holder, _) = PropAt(name, t);
                spot = holder >= 0 ? (LegsAt(Actors[holder], t).X, Stage.Floor - Actors[holder].Spec.Size * 0.45)
                    : prop.At is { Count: 2 } at ? (at[0], at[1]) : null;
            }
        }
        if (spot is not { } p) return new Gaze((0, 0), 0, 0, 0);
        double hx = LegsAt(a, t).X, hy = Stage.Floor - a.Spec.Size * 0.82;
        double dx = (p.X - hx) * Aspect, dy = p.Y - hy, d = Math.Sqrt(dx * dx + dy * dy);
        if (d < 1e-6) return new Gaze((0, 0), 0, 0, 0);
        double w = Smooth((t - look.At) / 0.3), reach = Math.Min(1, d / 0.08);
        return new Gaze((dx / d * reach * w, dy / d * reach * w), dx, dy, w);
    }

    private Face FaceAt(Actor a, double t)
    {
        var face = a.Feels.Count > 0 ? a.Feels[0].Face : Face.For(Emotion.Neutral);
        for (int i = 1; i < a.Feels.Count; i++)
        {
            if (a.Feels[i].At > t) break;
            face = Characters.Blend(face, a.Feels[i].Face, Smooth((t - a.Feels[i].At) / 0.35));
        }
        foreach (var (t0, t1, react, weight) in a.Reacts)
        {
            if (t < t0 || t > t1) continue;
            double w = weight * Smooth((t - t0) / 0.15) * Smooth((t1 - t) / 0.25);
            face = Characters.Blend(face, react, w);
        }
        return face;
    }

    private static (double L, double R) EyesAt(Actor a, double t)
    {
        double open = 1;
        foreach (var b in a.Blinks)
        {
            double k = Math.Abs(t - b - 0.08) / 0.08;
            if (k < 1) open = Math.Min(open, k);
        }
        double l = open, r = open;
        foreach (var (t0, t1, left) in a.Winks)
        {
            if (t < t0 || t > t1) continue;
            double shut = 1 - Smooth((t - t0) / 0.06) * Smooth((t1 - t) / 0.08);
            if (left) l = Math.Min(l, shut); else r = Math.Min(r, shut);
        }
        return (l, r);
    }

    private static (double L, double R) BrowsAt(Actor a, double t)
    {
        double l = 0, r = 0;
        foreach (var (t0, t1, bl, br) in a.Brows)
        {
            if (t < t0 || t > t1) continue;
            double w = Smooth((t - t0) / 0.15) * Smooth((t1 - t) / 0.2);
            l += bl * w;
            r += br * w;
        }
        return (Math.Clamp(l, -1, 1), Math.Clamp(r, -1, 1));
    }

    private static (string Shape, bool Talking) MouthAt(Actor a, double t)
    {
        foreach (var (t0, t1, shape) in a.MouthBy)
            if (t >= t0 && t < t1) return (shape, shape != "rest");
        if (!a.Speaking.Any(s => t >= s.T0 && t < s.T1 + 0.1)) return ("rest", false);
        string current = "rest";
        foreach (var (at, shape) in a.Shapes)
        {
            if (at > t) break;
            current = shape;
        }
        return (current, current != "rest");
    }

    private static IReadOnlyDictionary<string, (byte R, byte G, byte B)> ColoursAt(Actor a, Rig rig, double t)
    {
        var colours = new Dictionary<string, (byte R, byte G, byte B)>(StringComparer.OrdinalIgnoreCase);
        foreach (var (slot, hex) in rig.Colours)
            if (Characters.Hex(hex) is { } rgb) colours[slot] = rgb;
        foreach (var (at, slot, colour) in a.Colours)
        {
            if (at > t) break;
            double w = at < 0 ? 1 : Smooth((t - at) / 0.4);
            var from = colours.GetValueOrDefault(slot, colour);
            colours[slot] = ((byte)Math.Round(from.R + (colour.R - from.R) * w), (byte)Math.Round(from.G + (colour.G - from.G) * w), (byte)Math.Round(from.B + (colour.B - from.B) * w));
        }
        return colours;
    }
}
