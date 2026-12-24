namespace ClickTrail.Core.Video;

internal sealed partial class FigurePlanner
{
    /// <summary>What was said to be spoken, by whom, from when, until when it was said to go on, and to whom.</summary>
    public List<(FigureRole Who, double At, double? Until, FigureRole? To)> Said { get; } = new();

    /// <summary>A character does what a step tells it, from a moment on; when it is done with it.</summary>
    public double Do(SolidStep s, int k, double t)
    {
        _now = t;
        string act = FigureWords.Act(s), where = $"step {k + 1}: ";
        if (act.Length == 0 || Roles.Count == 0) return t;
        var r = Who(s);
        if (!Can(r, act, where)) return t;
        // Who has fallen gets up first, but for what one can do lying.
        if (r.Actor.Falls.LastOrDefault() is { } lies && double.IsPositiveInfinity(lies.Rises))
        {
            if (act == "sit" && s.Target is null && s.To is null && s.Point is null)
            {
                lies.Rises = After("legs");
                r.Busy(lies.Rises + lies.Up, "legs", "head", FigureRole.Arm(0), FigureRole.Arm(1));
                return lies.Rises + lies.Up;
            }
            if (act is "look" or "nod" or "shake-head" or "reach" or "point" or "wave" or "shrug" or "open" or "beat" or "think" or "thumbs" or "clap" or "pose" or "motion" or "hold" or "put" or "give" or "let-go" or "flap" or "sit" or "shake-hands" or "dance" or "lift")
            {
                int before = r.Actor.Legs.Count;
                double stands = Rises(r, After("legs", "head", FigureRole.Arm(0), FigureRole.Arm(1)));
                if (r.Actor.Legs.Count > before) r.Busy(stands, "legs", "head", FigureRole.Arm(0), FigureRole.Arm(1));
            }
        }
        Settle(r, t, act);
        if (!_dry) foreach (var x in Roles) x.Actor.Forget();
        double After(params string[] parts)
        {
            double free = Math.Max(t, r.Free(parts));
            if (free > t + 1) Note($"{where}{r.Name} is still busy with the step before and begins {Solids.Number(free - t, 1)} s later: give the steps more time.");
            return free;
        }
        switch (act)
        {
            case "walk" or "run":
            {
                double start = After("legs");
                var through = s.Through?.Where(p => p.Count is 2 or 3).Select(p => new V3(p[0], p[1], 0)).ToList() ?? new();
                V3? to = null;
                double? turned = null;
                if (s.To?.Numbers is { } n)
                {
                    if (n.Count is not (2 or 3)) { Wrong($"{where}\"to\" is a place on the ground, [x, y], or a name."); return t; }
                    to = new(n[0], n[1], 0);
                }
                else if ((s.To?.Words ?? s.Target) is { Length: > 0 } words)
                {
                    if (Before(r, words, where) is not { } stands) return t;
                    (to, turned) = (stands.At, stands.Yaw);
                }
                else if (through.Count > 0) { to = through[^1]; through.RemoveAt(through.Count - 1); }
                if (to is not { } goal) { Wrong($"{where}{r.Name} needs a place to {act} \"to\": [2, 0], or the name of a shape or a character."); return t; }
                double? yaw = Facing(s.View, s.Facing, goal, where, r) ?? turned;
                double end = Goes(r, goal, yaw, start, s.Seconds, act == "run", through.Count > 0 ? through : null, where);
                r.Busy(end, "legs");
                return end;
            }
            case "turn":
            {
                double start = After("legs");
                double? yaw = Facing(s.View, s.Facing, r.Actor.Last.At, where, r) ?? (Aim(r, s, where, "eyes") is { } aim ? Yaw((aim.Now - r.Actor.Last.At) with { Z = 0 }) : null);
                if (yaw is not { } to) { Wrong($"{where}say how {r.Name} turns: \"view\": \"front\" (or three-quarter, side, back), \"facing\": \"left\" or \"right\" or a name."); return t; }
                double end = Turns(r, to, start, s.Seconds);
                r.Busy(end, "legs");
                return end;
            }
            case "jump":
            {
                double start = Rises(r, After("legs")), high = Math.Clamp(s.Height ?? 0.16, 0.02, 0.6) * r.Actor.Tall;
                V3? to = s.To?.Numbers is { Count: >= 2 } n ? new V3(n[0], n[1], 0) : null;
                if (to is null && (s.To?.Words ?? s.Target) is { Length: > 0 } words)
                {
                    var (thing, role, _) = Split(words, where);
                    if (thing is not null)
                    {
                        V3 middle = At(thing).Of(thing.Spot("middle", 0) ?? V3.Zero);
                        double top = TopAt(middle);
                        if (top - Level > 0.42 * r.Actor.Tall) { Note($"{where}\"{thing.Name}\" is too high to jump on: {r.Name} jumps in front of it."); to = Before(r, words, where)?.At; }
                        else { _floors.Add((FigureWays.Hull(Points(thing)), top)); to = middle; }
                    }
                    else if (role is not null) to = Before(r, words, where)?.At;
                    if (to is null) return t;
                }
                var here = r.Actor.Last;
                if (to is { } far && ((far - here.At) with { Z = 0 }).Length is var wide)
                {
                    if (wide > 0.15 * r.Actor.Tall && Off(here.Yaw, Yaw(far - here.At)) > 40) { start = Turns(r, Yaw(far - here.At), start, null); here = r.Actor.Last; }
                    if (wide > 0.9 * r.Actor.Tall) Note($"{where}{r.Name} would jump {Solids.Number(wide, 1)} far from standing, which is more than anyone can: let {r.Name} \"run\" nearer first.");
                }
                Steps(r, r.Actor.Gait.Jump(start, here, to, high));
                double end = r.Actor.Legs[^1].End;
                r.Busy(end, "legs");
                return end;
            }
            case "fall": return Falls(r, s, After("legs"), where);
            case "shake-hands": return ShakesHands(r, s, After("legs"), where);
            case "dance": return Dances(r, s, After("legs"), where);
            case "lift": return Lifts(r, s, After("legs"), where);
            case "wag":
            {
                double takes = Math.Max(0.6, s.Seconds ?? 2);
                r.Actor.Wags.Add((t, Until(s, t) ?? t + takes, 1));
                return s.Until is null ? t + takes : t + 0.4;
            }
            case "lie" or "sit" when r.Actor.Bones.Beast is not null:
            {
                var to = act == "sit" ? BeastRest.Sits : BeastRest.Lies;
                double start = After("legs");
                if (s.Target is not null || s.To is not null) Wrong($"{where}{r.Name} sits and lies on the ground where it stands: let it \"walk\" there first, and leave out \"{(s.Target is null ? "to" : "target")}\".");
                if (r.Actor.Last.Rest == to) return start;
                Steps(r, BeastWays.Rests(r.Actor.Gait, start, r.Actor.Last, to, s.Seconds));
                double end = r.Actor.Legs[^1].End;
                r.Busy(end, "legs");
                return end;
            }
            case "sit":
            {
                double end = Sits(r, s, After("legs"), where);
                r.Busy(end, "legs");
                return end;
            }
            case "motion": return Moves(r, s, k, After("legs"), where);
            case "stand":
            {
                double end = Rises(r, After("legs"));
                r.Busy(end, "legs");
                return end;
            }
            case "look":
            {
                var aim = Aim(r, s, where, "eyes");
                for (int i = 0; i < r.Sees.Count; i++) if (r.Sees[i] is { Matters: 1 } old && old.To > t) r.Sees[i] = old with { To = t };
                if (aim is not null) Sees(r, t, Until(s, t) ?? double.PositiveInfinity, 1, aim.At);
                return t + Math.Min(0.5, s.Seconds ?? 0.5);
            }
            case "feel":
            {
                var face = s.Mix is { Count: > 0 } mix ? Characters.MixFaces(mix.Select(p => (Characters.EmotionNamed(p.Key) ?? Emotion.Neutral, p.Value))) : Face.For(Characters.EmotionNamed(s.Feel) ?? Emotion.Neutral);
                double takes = s.Seconds ?? 0.4;
                r.Actor.Feels.Add((t, takes, FigureFace.Of(face)));
                return t + takes;
            }
            case "blink": r.Actor.Winks.Add((t, t + 0.12, 2)); return t + 0.26;
            case "wink": r.Actor.Winks.Add((t, t + 0.3, s.Hand?.Trim().ToLowerInvariant() == "left" ? 0 : 1)); return t + 0.5;
            case "brows":
            {
                double takes = Math.Max(0.5, s.Seconds ?? 1.5);
                var up = s.Brows is { Count: 2 } two ? (two[0], two[1]) : (0.7, 0.7);
                r.Actor.Brows.Add((t, t + takes - 0.3, up.Item1, up.Item2));
                return t + takes;
            }
            case "nod" or "shake-head":
            {
                double start = After("head"), takes = s.Seconds ?? 1.1;
                r.Actor.Sways.Add(act == "nod" ? FigureActs.Nod(start, takes) : FigureActs.Shake(start, takes));
                r.Busy(start + takes, "head");
                return start + takes;
            }
            case "say":
            {
                FigureRole? to = null;
                if (s.Target is { Length: > 0 } whom && (to = Split(whom, where).Role) is null) Wrong($"{where}\"target\" is whom {r.Name} speaks to: the name of another character.");
                Said.Add((r, t, Until(s, t), to == r ? null : to));
                return t + 0.3;
            }
            case "mouth":
            {
                double takes = s.Seconds ?? 0.6;
                r.Actor.Mouths.Add((t, t + takes, FigureFace.Sound(s.Mouth ?? "rest")));
                return t + takes + 0.2;
            }
            case "face":
            {
                double takes = s.Seconds ?? 0.4;
                var own = r.Actor.Figure.ShapeNames.ToList();
                foreach (var (word, much) in s.Shapes ?? new())
                {
                    string w = word.Trim();
                    // The mouth of a sample is mixed from these; a model may call its own shapes like that too, and then those are meant.
                    string? found = own.FirstOrDefault(n => n.Equals(w, StringComparison.OrdinalIgnoreCase)) ?? FigureFace.Shapes.FirstOrDefault(n => n.Equals(w, StringComparison.OrdinalIgnoreCase) && r.Actor.Figure.Faces.Shapes.ContainsKey(n));
                    if (FigureRigs.Sample(r.Is.Rig)) found = FigureFace.Shapes.FirstOrDefault(n => n.Equals(w, StringComparison.OrdinalIgnoreCase));
                    if (found is null)
                    {
                        var known = FigureRigs.Sample(r.Is.Rig) ? FigureFace.Shapes : own.Concat(FigureFace.Shapes.Where(r.Actor.Figure.Faces.Shapes.ContainsKey)).Distinct().ToList();
                        Wrong(known.Count == 0 ? $"{where}the model of {r.Name} has no shapes to change its face with." : $"{where}the face of {r.Name} has no shape \"{word}\"{(UnknownNames.Nearest(w, known) is { } near ? $" (did you mean \"{near}\"?)" : "")}: it has {SolidStage.Few(known)}.");
                        continue;
                    }
                    if (!r.Actor.Shaped.TryGetValue(found, out var all)) r.Actor.Shaped[found] = all = new();
                    all.Add((t, takes, much));
                }
                return t + takes;
            }
            case "colours":
            {
                foreach (var (slot, colour) in s.Colours ?? new()) if (r.Colours.TryGetValue(slot.Trim(), out var track)) track.Set(t, colour, s.Seconds ?? 0.5);
                return t + (s.Seconds ?? 0.5);
            }
            case "wait": return t + (s.Seconds ?? 1);
            case "flap":
            {
                if (!(r.Is.Wears ?? new()).Any(w => w.Trim().Equals("wings", StringComparison.OrdinalIgnoreCase))) { Wrong($"{where}{r.Name} has no wings to beat: write \"wears\": [\"wings\"] for {r.Name}."); return t; }
                double takes = Math.Max(1, s.Seconds ?? 2.6);
                r.Actor.Flaps.Add((t, t + takes));
                for (double beat = t + 0.7; beat < t + takes - 0.3; beat += 1 / 1.45) Heard(beat, "swish");
                return t + takes + 0.6;
            }
            case "reach": return Reaches(r, s, After("legs"), where);
            case "point":
            {
                if (Aim(r, s, where, "chest") is not { } aim) { Wrong($"{where}say what {r.Name} points at: \"target\" (a shape or a character) or \"point\" ([x, y, z])."); return t; }
                int side = Side(r, s.Hand, aim.Now);
                if (Holding(r, side, where, "point")) return t;
                double start = After(FigureRole.Arm(side));
                V3 to = SolidTurn.About(V3.Up, -r.Actor.Last.Yaw).Of(aim.Now - r.Actor.Last.At);
                double aside = Math.Atan2(to.X * FigurePose.Sign(side), -to.Y) * 180 / Math.PI;
                // An arm goes far out to its own side, but not behind the back.
                if (aside is < -35 or > 105 && r.Actor.Last.Seat is null) { start = Turns(r, Yaw(aim.Now - r.Actor.Last.At) - FigurePose.Sign(side) * 30, Math.Max(start, r.Free("legs")), null); r.Busy(start, "legs"); }
                double fade = 0.5, leaves = Until(s, start) ?? start + fade + (s.Seconds ?? 1.2);
                Gesture(r, new FigureGesture { Side = side, Does = "point", From = start, In = fade, To = leaves, Out = 0.55, Arm = (now, u) => FigureActs.Points(now, side, aim.At(u)) }, s.Until is not null);
                Sees(r, start - 0.05, leaves + 0.1, 2, aim.At);
                double end = s.Until is null ? leaves + 0.55 : start + fade;
                r.Busy(end, FigureRole.Arm(side));
                return end;
            }
            case "wave" or "shrug" or "open" or "thumbs" or "think": return Poses(r, act, s, t, s.Until is not null || act == "think", s.Seconds ?? act switch { "wave" => 1.6, "thumbs" => 1.4, _ => 1.2 }, where, After);
            case "beat":
            {
                int side = Side(r, s.Hand, null);
                if (Holding(r, side, where, "do that")) return t;
                double start = After(FigureRole.Arm(side));
                Gesture(r, FigureActs.Beat(side, start + 0.4));
                r.Busy(start + 1, FigureRole.Arm(side));
                return start + 1;
            }
            case "clap":
            {
                if (Holding(r, 0, where, "clap") || Holding(r, 1, where, "clap")) return t;
                double start = After(FigureRole.Arm(0), FigureRole.Arm(1)), takes = Math.Max(1.2, s.Seconds ?? 2);
                foreach (var g in FigureActs.Clap(start, takes, out var claps)) { Gesture(r, g); if (g.Side == 0) foreach (double at in claps) Heard(at, "click"); }
                r.Busy(start + takes, FigureRole.Arm(0), FigureRole.Arm(1));
                return start + takes;
            }
            case "pose":
            {
                string name = (s.Pose ?? "").Trim();
                double fade = s.Seconds ?? 0.5;
                if (name.ToLowerInvariant() is "rest" or "stand") { TurnTo(r, new(), t, fade, double.PositiveInfinity, 0); for (int a = 0; a < 2; a++) if (r.Holds[a] is null && !Fast(r, a)) Ends(r, a, t, fade); EndsPose(r, t); double up = r.Actor.Last.Stance is null ? t : Rises(r, After("legs")); r.Busy(up, "legs"); return Math.Max(t + fade, up); }
                return OwnPose(r, name) is { } own ? Takes(r, own, s, t, fade, where, After) : Poses(r, name.ToLowerInvariant(), s, t, true, fade, where, After);
            }
            case "hold": return Takes(r, s, After("legs"), where);
            case "put": return Puts(r, s, After("legs"), where);
            case "give": return Gives(r, s, After("legs"), where);
            case "let-go":
            {
                for (int a = 0; a < 2; a++) if (r.Holds[a] is null && !(s.Hand?.Trim().ToLowerInvariant() is { } hand && hand != (a == 0 ? "left" : "right") && hand != "both")) Ends(r, a, t, 0.6);
                return t + 0.6;
            }
            default: return t;
        }
    }

    // ------------------------------------------------------------------ to a thing, and on it

    /// <summary>Where one stands before a shape or another character, and which way it looks there.</summary>
    private (V3 At, double Yaw)? Before(FigureRole r, string words, string where)
    {
        var (thing, role, on) = Split(words, where);
        if (thing is null && role is null) return null;
        V3 here = r.Actor.Last.At, side = V3.Zero;
        foreach (var w in on.ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)) side += w switch { "left" => -V3.Right, "right" => V3.Right, "front" => -V3.Away, "back" or "behind" => V3.Away, _ => V3.Zero };
        double tall = r.Actor.Tall;
        if (role is not null)
        {
            if (role == r) { Wrong($"{where}{r.Name} cannot go to itself: name another character, a shape or a place."); return null; }
            V3 other = role.Actor.Last.At;
            // A dog is longer than it is wide: its nose is not to be in what it goes to.
            double apart = r.Actor.Bones.Beast is null && role.Actor.Bones.Beast is null ? 0.29 * (tall + role.Actor.Tall) : Ahead(r) + Ahead(role);
            V3 at = Beside(r, other, apart, apart * 1.3, side == V3.Zero ? here - other : side);
            return (at, Yaw((other - at) with { Z = 0 }));
        }
        var hull = FigureWays.Hull(Points(thing!));
        V3 middle = hull.Aggregate(V3.Zero, (sum, p) => sum + p) / Math.Max(1, hull.Count);
        V3 way = ((side == V3.Zero ? here - middle : side) with { Z = 0 }).Unit;
        if (way.Length < 0.5) way = -V3.Away;
        double edge = hull.Count == 0 ? 0 : hull.Max(p => (p - middle).Dot(way));
        V3 goal = r.Actor.Bones.Beast is not null ? Beside(r, middle, edge + Ahead(r), edge + Ahead(r) + 0.2 * tall, way) : Beside(r, middle, Math.Max(edge + 0.17 * tall, 0.26 * tall), edge + 0.4 * tall, way);
        return (goal, Yaw((middle - goal) with { Z = 0 }));
    }

    /// <summary>How much room one needs before its middle.</summary>
    private static double Ahead(FigureRole r) => r.Actor.Bones.Beast is null ? 0.17 * r.Actor.Tall : (FigureBeast.Nose + 0.05) * r.Actor.Scale;

    /// <summary>It goes to what it is to sit on, turns its back to it and sits down.</summary>
    private double Sits(FigureRole r, SolidStep s, double t, string where)
    {
        if (r.Actor.Last.Seat is not null && string.IsNullOrWhiteSpace(s.Target)) return t;
        t = Rises(r, t);
        var gait = r.Actor.Gait;
        SolidThing? seat = null;
        if ((s.Target ?? s.To?.Words) is { Length: > 0 } words)
        {
            (seat, var role, _) = Split(words, where);
            if (role is not null) Wrong($"{where}{r.Name} cannot sit on {role.Name}: \"target\" is a shape to sit on.");
            if (seat is null) return t;
        }
        double high = Level;
        if (seat is not null)
        {
            var points = Points(seat);
            var hull = FigureWays.Hull(points);
            var at = At(seat);
            V3 middle = hull.Aggregate(V3.Zero, (sum, p) => sum + p) / Math.Max(1, hull.Count), to = ((r.Actor.Last.At - middle) with { Z = 0 }).Unit;
            if (to.Length < 0.5) to = -V3.Away;
            // A chair from a file has its front; a box is sat on from the side that is nearer.
            var form = _stage.Measures[seat].Shape;
            V3 front = form == SolidForm.Model ? (-at.B with { Z = 0 }).Unit : form is SolidForm.Cylinder or SolidForm.Disk or SolidForm.Cone or SolidForm.Sphere or SolidForm.HalfBall ? to
                : new[] { at.A, -at.A, at.B, -at.B }.Select(d => (d with { Z = 0 }).Unit).Where(d => d.Length > 0.5).DefaultIfEmpty(to).MaxBy(d => d.Dot(to));
            double edge = hull.Max(p => (p - middle).Dot(front));
            high = TopAt(middle + front * (edge - Math.Min(0.14 * gait.Legs, edge * 0.8)));
            if (high - Level > 0.44 * gait.Legs) { Wrong($"{where}\"{seat.Name}\" is {Solids.Number(high - Level, 2)} high, too high for {r.Name} to sit on: up to {Solids.Number(0.44 * gait.Legs, 2)} is well (a chair is {Solids.Number(0.27 * gait.Legs, 2)})."); return t; }
            if (high - Level < 0.02) { Wrong($"{where}there is nothing of \"{seat.Name}\" to sit on."); return t; }
            // It comes near, turns its back to it, and steps back until the seat is behind its legs.
            V3 stand = middle + front * (edge + 0.062 * gait.Legs), near = stand + front * (0.20 * gait.Legs);
            var here = r.Actor.Last;
            if ((here.At - stand) with { Z = 0 } is var off && (off.Length > 0.03 * gait.Legs || Off(here.Yaw, Yaw(front)) > 3))
            {
                if (((here.At - near) with { Z = 0 }).Length > 0.12 * gait.Legs) t = Goes(r, near, null, t, null, false, null, where);
                Steps(r, gait.Turn(t, r.Actor.Last, Yaw(front), null, stand));
                t = r.Actor.Legs[^1].End;
            }
        }
        Steps(r, gait.Sit(t, r.Actor.Last, high, s.Seconds));
        return r.Actor.Legs[^1].End;
    }

    // ------------------------------------------------------------------ poses

    /// <summary>A named pose of arms and body: for a while, or until something else is done with the arms.</summary>
    private double Poses(FigureRole r, string name, SolidStep s, double t, bool keeps, double takes, string where, Func<string[], double> after)
    {
        if (!FigureActs.Poses.Contains(name) || name == "sit") { Wrong($"{where}{r.Name} has no pose \"{s.Pose}\": use {SolidStage.Few(FigureActs.Poses.Where(p => p != "sit").Concat(r.Is.Poses?.Keys ?? Enumerable.Empty<string>()))}, or write one of its own in \"poses\"."); return t; }
        int lead = Side(r, s.Hand, null);
        if (s.Mirror) lead = 1 - lead;
        bool one = name is "wave" or "point" or "thumbs";
        var sides = one ? new[] { lead } : new[] { 0, 1 };
        if (sides.All(a => r.Holds[a] is not null)) { Holding(r, lead, where, "do that"); return t; }
        double start = after(sides.Where(a => r.Holds[a] is null).Select(FigureRole.Arm).ToArray()), fade = keeps ? Math.Max(0.25, s.Do?.Trim().ToLowerInvariant() == "pose" ? takes : 0.55) : 0.45, back = 0.5;
        double leaves = keeps ? Until(s, start) ?? double.PositiveInfinity : start + Math.Max(0.6, takes);
        // An arm that the new pose has nothing for comes down.
        if (keeps && !one) for (int a = 0; a < 2; a++) if (r.Holds[a] is null && !Fast(r, a)) Ends(r, a, start, fade);
        foreach (var g in FigureActs.Held(name, lead, start, leaves, fade, back)) if (r.Holds[g.Side] is null) Gesture(r, g, keeps);
        if (FigureActs.Body(name, lead) is var body && body != new FigureSway())
        {
            if (keeps) EndsPose(r, start);
            r.Actor.Sways.Add(FigureActs.Swayed(body, start, leaves, fade, back));
            if (double.IsInfinity(leaves)) r.Stays = (r.Actor.Sways.Count - 1, start);
        }
        double end = keeps ? start + fade : leaves + back;
        foreach (int a in sides) r.Busy(end, FigureRole.Arm(a));
        return end;
    }

    /// <summary>A pose the author gave it by its bones; null when it has none of that name.</summary>
    private (FigurePose Pose, HashSet<FigureBone> Given, Dictionary<int, SolidTurn> Turned)? OwnPose(FigureRole r, string name)
    {
        if (r.Is.Poses?.FirstOrDefault(p => p.Key.Trim().Equals(name, StringComparison.OrdinalIgnoreCase)).Value is not { } bones) return null;
        var pose = new FigurePose();
        var given = new HashSet<FigureBone>();
        foreach (var (word, turn) in bones)
        {
            if (r.Actor.Figure.Own || FigureNames.Named(word) is not { } bone || turn.Numbers is not { Count: > 0 } n) continue;
            (double forward, double aside, double about) = (n[0], n.ElementAtOrDefault(1), n.ElementAtOrDefault(2));
            // Told of the forearm: how far it is bent. Its turn about itself turns the hand too.
            int side = bone >= FigureBone.ShoulderR ? 1 : 0;
            if (bone is FigureBone.ForearmL or FigureBone.ForearmR) { pose.Twist[side] = Math.Clamp(about, -FigureLimits.Twist, FigureLimits.Twist); pose[bone] = SolidTurn.About(V3.Right, -Math.Clamp(forward, 0, 150)); }
            else pose[bone] = FigureLimits.Turned(bone, forward, aside, about);
            given.Add(bone);
        }
        foreach (int side in new[] { 0, 1 }) for (int f = 0; f < 5; f++) pose.Curl[side * 5 + f] = FigureArm.Loose[f];
        return (pose, given, TurnedIn(r, bones));
    }

    private double Takes(FigureRole r, (FigurePose Pose, HashSet<FigureBone> Given, Dictionary<int, SolidTurn> Turned) own, SolidStep s, double t, double fade, string where, Func<string[], double> after)
    {
        var (pose, given, turned) = own;
        if (turned.Count > 0 && given.Count == 0)
        {
            TurnTo(r, turned, t, fade, Until(s, t) ?? double.PositiveInfinity, 0.5);
            return t + fade;
        }
        if (s.Mirror) (pose, given) = (pose.Mirrored(), given.Select(FigurePose.Other).ToHashSet());
        double start = after(new[] { FigureRole.Arm(0), FigureRole.Arm(1) }), leaves = Until(s, start) ?? double.PositiveInfinity;
        TurnTo(r, turned, start, fade, leaves, 0.5);
        for (int a = 0; a < 2; a++)
        {
            int side = a;
            if (!(side == 0 ? FigurePose.ArmL : FigurePose.ArmR).Any(given.Contains) || Holding(r, side, where, "take up that pose")) continue;
            Gesture(r, new FigureGesture { Side = side, Does = "pose", From = start, In = fade, To = leaves, Out = 0.5, Arm = (_, _) => new FigureArm { Joints = pose } }, true);
            r.Busy(start + fade, FigureRole.Arm(side));
        }
        (double F, double A, double T) Told(FigureBone b) => given.Contains(b) ? FigureLimits.Told(pose[b], b) : default;
        var (spine, neck, head, hips) = (Told(FigureBone.Spine), Told(FigureBone.Neck), Told(FigureBone.Head), Told(FigureBone.Hips));
        var body = new FigureSway(Bend: spine.F, Side: spine.A, Turn: spine.T, Nod: neck.F + head.F, Shake: neck.T + head.T, Tilt: neck.A + head.A, Hips: hips.F);
        if (body != new FigureSway())
        {
            EndsPose(r, start);
            r.Actor.Sways.Add(FigureActs.Swayed(body, start, leaves, fade));
            if (double.IsInfinity(leaves)) r.Stays = (r.Actor.Sways.Count - 1, start);
        }
        double end = start + fade;
        if (given.Any(b => FigurePose.LegL.Contains(b) || FigurePose.LegR.Contains(b)) && r.Actor.Last.Seat is null)
        {
            double begins = Rises(r, Math.Max(start, r.Free("legs")));
            Steps(r, r.Actor.Gait.Stands(begins, r.Actor.Last, r.Actor.Gait.Posed(r.Actor.Last, pose), Math.Max(0.7, fade)));
            end = Math.Max(end, r.Actor.Legs[^1].End);
            r.Busy(end, "legs");
        }
        return end;
    }

    // ------------------------------------------------------------------ hands and feet that reach

    private double Reaches(FigureRole r, SolidStep s, double t, string where)
    {
        if (Aim(r, s, where, "shoulder", surface: true) is not { } aim) { if (s.Target is null && s.Point is null) Wrong($"{where}say what {r.Name} reaches: \"target\" (a shape or a character) or \"point\" ([x, y, z])."); return t; }
        double tall = r.Actor.Tall;
        if (s.Foot is { } word)
        {
            int leg = word.Trim().ToLowerInvariant() == "left" ? 0 : 1;
            t = Rises(r, t);
            double low = aim.Now.Z - Level;
            if (low > 0.5 * r.Actor.Gait.Legs) { Wrong($"{where}the place is {Solids.Number(low, 2)} high, too high for a foot of {r.Name}: up to {Solids.Number(0.5 * r.Actor.Gait.Legs, 2)} is well."); return t; }
            // The foot stands on what is flat, and touches the rest with its toes.
            bool sole = aim.Thing is not null && Math.Abs(TopAt(aim.Now) - aim.Now.Z) < 0.01 * tall || low < 0.01 * tall;
            double far = Math.Max(0.17 * tall, 0.30 * tall - 0.2 * low);
            V3 d = (aim.Now - r.Actor.Last.At) with { Z = 0 };
            if (d.Length > far * 1.25 || d.Length < 0.10 * tall || Off(r.Actor.Last.Yaw, Yaw(d)) > 35)
            {
                V3 goal = Beside(r, aim.Now, far, far * 1.2, r.Actor.Last.At - aim.Now);
                double looks = Yaw((aim.Now - goal) with { Z = 0 });
                // The leg that is lifted stands before the place, not the middle of the body.
                goal += SolidTurn.About(V3.Up, looks).Of(V3.Right) * (-FigurePose.Sign(leg) * r.Actor.Gait.Wide);
                t = Goes(r, goal, looks, t, null, false, null, where);
            }
            var here = r.Actor.Last;
            var foot = r.Actor.Gait.Touches(aim.Now, here.Yaw + FigurePose.Sign(leg) * 5, sole);
            var lifted = r.Actor.Gait.Lifted(here, leg, foot);
            double points_ = s.Knee is { } knee ? Knees.GetValueOrDefault(knee.Trim().ToLowerInvariant()) : 0;
            Func<V3, double>? over = null;
            if (aim.Thing is { } step && low > 0.02 * tall)
            {
                var edge = FigureWays.Hull(Points(step));
                double top = Points(step).Max(p => p.Z);
                over = p => FigureWays.Inside(edge, p, -0.008 * tall) ? top : double.NegativeInfinity;
            }
            Steps(r, r.Actor.Gait.Stands(t, here, lifted with { Over = sole ? over : null, Body = lifted.Body with { Knees = leg == 0 ? (points_, 0) : (0, points_) } }, null));
            double there = r.Actor.Legs[^1].End;
            Sees(r, t - 0.2, there + 0.4, 2, aim.At);
            if (s.Until is null) { Steps(r, r.Actor.Gait.Stands(there + (s.Seconds ?? 0.8), r.Actor.Last, null, null)); there = r.Actor.Legs[^1].End; }
            r.Busy(there, "legs");
            return there;
        }
        t = Near(r, aim.Now, t, where);
        r.Busy(t, "legs");
        int side = Side(r, s.Hand, aim.Now);
        if (Holding(r, side, where, "reach for something")) return t;
        t = Math.Max(t, r.Free(FigureRole.Arm(side)));
        // What is near is reached sooner than what lies on the ground.
        double takes = 0.75 + 0.35 * (1 - FigureFeet.Soft(aim.Now.Z - Level - 0.15 * tall, 0.35 * tall)), at = t + takes, leaves = Until(s, t) ?? at + (s.Seconds ?? 0.8), back = 0.8;
        if (s.Until is not null) leaves = Math.Max(leaves, at);
        V3? points = s.Elbow is { } elbow ? Elbow(elbow) : null;
        Gesture(r, FigureHands.Goes(side, "reach", t, at, leaves, back, (now, u) => Bent(now, FigureActs.Touches(now, side, aim.At(u)))), s.Until is not null);
        Sees(r, t - 0.15, leaves + 0.1, 2, aim.At);
        Reached(r, side, at, where, aim.Thing is { } thing ? $"\"{thing.Name}\"" : aim.Role is { } who ? who.Name : "that place");
        double end = s.Until is null ? leaves + back : at;
        r.Busy(end, FigureRole.Arm(side));
        return end;

        FigureArm Bent(FigureMoment now, FigureArm arm) => points is { } p ? new FigureArm { Wrist = arm.Wrist, Hand = arm.Hand, Curl = arm.Curl, Spread = arm.Spread, Elbow = now.Level(side, p.X, p.Y, p.Z) } : arm;
    }

    /// <summary>How far outwards a knee is turned, by a word.</summary>
    internal static readonly IReadOnlyDictionary<string, double> Knees = new Dictionary<string, double> { ["out"] = 42, ["in"] = -22, ["front"] = 0 };

    /// <summary>Which way an elbow or a knee points, by a word: out, ahead and up.</summary>
    internal static V3? Elbow(string? word) => word?.Trim().ToLowerInvariant() switch { "out" => new V3(1, -0.1, -0.2), "in" => new V3(-0.8, 0, -0.8), "down" => new V3(0.05, -0.1, -1), "up" => new V3(0.35, 0, 1), "back" => new V3(0.15, -1, -0.2), _ => null };

    // ------------------------------------------------------------------ things in its hands

    private FigureProp PropOf(SolidThing thing) => _props.TryGetValue(thing, out var known) ? known : _props[thing] = new FigureProp(thing);

    private static double TurnOf(Placing p)
    {
        // The axis of the thing that lies most level tells which way it is turned.
        V3 a = new[] { p.A.Unit, p.B.Unit, p.C.Unit }.MaxBy(x => Math.Sqrt(x.X * x.X + x.Y * x.Y));
        return Math.Atan2(a.Y, a.X) * 180 / Math.PI;
    }

    private static double Axis(Placing p, Placing first)
    {
        V3 a = new[] { V3.Right, V3.Away, V3.Up }.MaxBy(x => first.Along(x) is var y ? Math.Sqrt(y.X * y.X + y.Y * y.Y) / Math.Max(1e-12, y.Length) : 0), was = first.Along(a), now = p.Along(a);
        return SolidStage.Nearer(0, (Math.Atan2(now.Y, now.X) - Math.Atan2(was.Y, was.X)) * 180 / Math.PI);
    }

    /// <summary>The thing a step names in "prop", or the one it holds.</summary>
    private SolidThing? PropNamed(FigureRole r, SolidStep s, string where, string what, bool held)
    {
        if (s.Prop is { Length: > 0 } name)
        {
            var (thing, role, _) = Split(name, where);
            if (role is not null) Wrong($"{where}\"prop\" is a shape that is held; {role.Name} is a character.");
            if (thing is not null && held && !r.Holds.Any(h => h?.Thing == thing)) { Wrong($"{where}{r.Name} does not hold \"{thing.Name}\" and cannot {what} it: let {r.Name} \"hold\" it first."); return null; }
            return thing;
        }
        if (held && r.Holds.FirstOrDefault(h => h is not null) is { } carry) return carry.Thing;
        Wrong(held ? $"{where}{r.Name} holds nothing to {what}: a step with \"do\": \"hold\" and \"prop\" comes first." : $"{where}\"hold\" needs \"prop\": the name of a shape to take, or \"target\": what the hand holds on to.");
        return null;
    }

    /// <summary>How a thing lies to a body that is turned like this: its middle, half of it in the directions of the body, and how it is held.</summary>
    private FigureCarry? Carry(FigureRole r, SolidThing thing, double yaw, string? hand, string where)
    {
        var at = At(thing);
        var points = Points(thing);
        var form = _stage.Measures.TryGetValue(thing, out var shape) ? shape.Shape : SolidForm.Box;
        double s = r.Actor.Tall / 1.73, straight = 0;
        bool ball = form == SolidForm.Sphere, upright = Math.Abs(at.C.Unit.Z) > 0.98, round = upright && form is SolidForm.Cylinder or SolidForm.Disk or SolidForm.Cone or SolidForm.Tube or SolidForm.HalfBall;
        if (!ball && !round)
        {
            // Its nearest side is turned to the body.
            straight = SolidStage.Nearer(0, TurnOf(at) - yaw);
            straight -= Math.Round(straight / 90) * 90;
        }
        var turned = SolidTurn.About(V3.Up, yaw + straight);
        V3 a = turned.Of(V3.Right), b = turned.Of(-V3.Away);
        double X(Func<V3, double> of, bool most) => most ? points.Max(of) : points.Min(of);
        double a0 = X(p => p.Dot(a), false), a1 = X(p => p.Dot(a), true), b0 = X(p => p.Dot(b), false), b1 = X(p => p.Dot(b), true), z0 = X(p => p.Z, false), z1 = X(p => p.Z, true);
        V3 middle = a * ((a0 + a1) / 2) + b * ((b0 + b1) / 2) + V3.Up * ((z0 + z1) / 2), half = new((a1 - a0) / 2, (b1 - b0) / 2, (z1 - z0) / 2);
        // The points that stick out furthest lie a little inside of what is round.
        if (ball || round) half = half with { X = Math.Max(half.X, half.Y), Y = Math.Max(half.X, half.Y) };
        bool both = hand?.Trim().ToLowerInvariant() == "both" || 2 * half.X > FigureGrip.One * s;
        if (2 * half.X > FigureGrip.Two * s || 2 * half.Z > 0.9 * s || 2 * half.Y > 0.7 * s)
        {
            Wrong($"{where}\"{thing.Name}\" is {Solids.Number(2 * half.X, 2)} wide and {Solids.Number(2 * half.Z, 2)} high, too large for {r.Name} to carry: one hand holds what is up to {Solids.Number(FigureGrip.One * s, 2)} wide, two hands up to {Solids.Number(FigureGrip.Two * s, 2)}. Give it a smaller \"size\".");
            return null;
        }
        return new FigureCarry { Thing = thing, Grip = new FigureGrip(r.Actor.Bones, r.Actor.Scale, half, ball, round, both), Middle = at.Back.Of(middle), Turned = yaw, Hands = yaw + straight, Straight = straight, Stood = at };
    }

    /// <summary>Where a hand is that holds the thing, wherever that is now.</summary>
    private static FigureArm OnIt(FigureMoment now, FigureCarry c, Placing at, int side, double closes)
    {
        closes *= 1 - FigureFeet.Soft(now.T - c.Opens, 0.28);
        var (wrist, hand) = c.Grip.On(side, at.Of(c.Middle), c.Hands + Axis(at, c.Stood));
        // The hand opens before it comes, and closes on the thing.
        wrist += now.Level(side, 1, 0, 0) * (0.05 * now.Arm * (1 - closes));
        double[] open = { -0.5, 0.05, 0.06, 0.08, 0.10 };
        return new FigureArm { Wrist = wrist, Hand = hand, Elbow = now.Level(side, c.Grip.Both ? 0.75 : 0.45, -0.35, -0.9), Curl = c.Grip.Curls[side].Zip(open, (x, o) => o + (x - o) * closes).ToArray(), Spread = 0.12 };
    }

    /// <summary>Where a thing is that is carried: in front of the body, upright, as it was taken.</summary>
    private static Placing Carried(FigureActor who, FigureCarry c, double t)
    {
        var now = who.Plain(t);
        double tall = who.Tall, arm = now.Arm;
        V3 half = c.Grip.Half, middle;
        if (c.Grip.Both)
        {
            double ahead = 0.082 * tall + half.Y, up = Math.Min(-0.60 * arm, -(half.Z + 0.02 * tall));
            // As low as the arms let it be.
            for (; up < -0.15 * arm; up += 0.03 * arm)
            {
                V3 to = new(half.X - now.B.Movers[now.B.Number(FigureBone.UpperArmL)].Rest.X * now.K, ahead - 0.22 * half.Y - 0.42 * now.B.HandLong * now.K, up - 0.3 * half.Z);
                if (to.Length < 0.93 * arm) break;
            }
            middle = (now.Shoulder(0) + now.Shoulder(1)) / 2 + now.Level(0, 0, ahead, up);
        }
        else { int side = c.Arms[0].Side; middle = now.Shoulder(side) + now.Level(side, -0.14, 0.66, -0.50) * arm; }
        var turned = SolidTurn.About(V3.Up, now.Yaw - c.Turned - c.Straight).After(SolidTurn.Of(c.Stood)).Placing;
        double k = c.Thing.Own(t).Size;
        turned = new Placing(turned.A * k, turned.B * k, turned.C * k, V3.Zero);
        return turned with { At = middle - turned.Along(c.Middle) };
    }

    private static double Low(double high, double tall) => 1 - FigureFeet.Soft(high - 0.15 * tall, 0.35 * tall);

    /// <summary>It takes a thing and holds it in front of itself; or its hand holds on to something that stays.</summary>
    private double Takes(FigureRole r, SolidStep s, double t, string where)
    {
        if (string.IsNullOrWhiteSpace(s.Prop) && (s.Target is not null || s.Point is not null)) return HoldsOn(r, s, t, where);
        if (PropNamed(r, s, where, "hold", false) is not { } thing) return t;
        if (Roles.FirstOrDefault(x => x.Holds.Any(h => h?.Thing == thing)) is { } has)
        {
            if (has != r) Wrong($"{where}{has.Name} holds \"{thing.Name}\": let {has.Name} \"give\" it to {r.Name} (\"do\": \"give\", \"target\": \"{r.Name}\").");
            return t;
        }
        var points = Points(thing);
        V3 middle = (points.Aggregate((a, b) => new(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Min(a.Z, b.Z))) + points.Aggregate((a, b) => new(Math.Max(a.X, b.X), Math.Max(a.Y, b.Y), Math.Max(a.Z, b.Z)))) / 2;
        t = Near(r, middle, t, where);
        r.Busy(t, "legs");
        if (Carry(r, thing, r.Actor.Last.Yaw, s.Hand, where) is not { } c) return t;
        int side = Side(r, s.Hand, middle);
        var sides = c.Grip.Both ? new[] { 0, 1 } : new[] { side };
        foreach (int a in sides) if (r.Holds[a] is { } other) { Wrong($"{where}{r.Name} already holds \"{other.Thing.Name}\": let {r.Name} \"put\" that down first."); return t; }
        t = Math.Max(t, r.Free(sides.Select(FigureRole.Arm).ToArray()));
        double low = Low(middle.Z - Level, r.Actor.Tall), there = t + 0.8 + 0.35 * low, taken = there + 0.15, lifts = 0.8 + 0.4 * low;
        foreach (int a in sides)
        {
            int hand = a;
            var g = FigureHands.Goes(hand, "hold", t, there, double.PositiveInfinity, 0.7, (now, u) => OnIt(now, c, thing.At(u), hand, FigureFeet.Soft(u - there + 0.12, 0.25)), true, c.Grip.Both ? Math.Max(0.06, c.Grip.Half.X - 0.12 * r.Actor.Tall) : 0.03 * r.Actor.Tall);
            c.Arms.Add((hand, g));
            Gesture(r, g);
            r.Holds[hand] = c;
        }
        PropOf(thing).Go(taken, lifts, u => Carried(r.Actor, c, u), 0.012 * r.Actor.Tall);
        Sees(r, t - 0.15, taken + 0.35, 2, u => thing.At(u).Of(c.Middle));
        Reached(r, sides[0], taken, where, $"\"{thing.Name}\"");
        Heard(taken, "pickup");
        double end = taken + lifts;
        r.Busy(end, sides.Select(FigureRole.Arm).Append("legs").ToArray());
        return end;
    }

    /// <summary>A hand holds on to a place of something that stays where it is, whatever the body does.</summary>
    private double HoldsOn(FigureRole r, SolidStep s, double t, string where)
    {
        if (Aim(r, s, where, "shoulder", surface: true) is not { } aim) return t;
        t = Near(r, aim.Now, t, where);
        r.Busy(t, "legs");
        int side = Side(r, s.Hand, aim.Now);
        if (Holding(r, side, where, "hold on to something")) return t;
        t = Math.Max(t, r.Free(FigureRole.Arm(side)));
        // A rail is thin: the hand closes round it. On anything else it lies flat.
        double tall = r.Actor.Tall, s_ = tall / 1.73, there = t + 0.8;
        V3 along = V3.Zero, on = aim.Now;
        double thick = 0;
        if (aim.Thing is { } thing && Points(thing) is { Count: > 2 } points)
        {
            V3 middle = points.Aggregate(V3.Zero, (sum, p) => sum + p) / points.Count, longest = points.MaxBy(p => (p - middle).Length) - middle;
            V3 axis = longest.Unit;
            double off = points.Max(p => { V3 d = p - middle; return (d - axis * d.Dot(axis)).Length; });
            // Its middle line, from the points that stick out furthest.
            if (longest.Length > 5 * off && off < 0.06 * s_) (along, thick, on) = (axis, off, middle + axis * (aim.Now - middle).Dot(axis));
        }
        double yaw = r.Actor.Last.Yaw;
        V3 W(double o, double a, double u) => SolidTurn.About(V3.Up, yaw).Of(FigureReach.Of(side, new(o, a, u)));
        V3 fingers, palm;
        if (thick > 0)
        {
            // Over a rail that lies, round a pole that stands: the palm on the side of the body.
            V3 from = Math.Abs(along.Z) > 0.7 ? W(0.55, -0.85, 0) : W(0, -0.35, 1);
            palm = -(from - along * from.Dot(along)).Unit;
            fingers = along.Cross(palm).Unit;
            if (fingers.Dot(W(-0.2, 1, 0)) < 0) fingers = -fingers;
        }
        else
        {
            V3 shoulder = Still(r).Shoulder(side), way = (on - shoulder).Unit;
            bool top = aim.Thing is not null && TopAt(on) - on.Z < 0.01 * s_;
            palm = top ? -V3.Up : way with { Z = 0 };
            fingers = top ? W(-0.15, 1, 0) : V3.Up * 0.9 + W(0, 0.1, 0);
        }
        var hand = FigureReach.Hand(side, fingers, palm);
        V3 flat = (hand.Of(new V3(-FigurePose.Sign(side), 0, 0))).Unit, wrist = on - flat * (thick + 0.004 * s_) - hand.Of(r.Actor.Bones.PalmAt(side) * r.Actor.Scale);
        double[] closed = thick > 0 ? FigureArm.Fist.Select((c, f) => f == 0 ? 0.55 : Math.Clamp(c - thick / (0.05 * s_) * 0.55, 0.2, 0.9)).ToArray() : FigureArm.Flat, open = FigureArm.Flat;
        V3 inside = hand.Of(r.Actor.Bones.PalmAt(side) * r.Actor.Scale), stays = aim.Thing is { } of ? At(of).Back.Of(wrist) : wrist;
        var g = FigureHands.Goes(side, "hold on", t, there, Until(s, t) ?? double.PositiveInfinity, 0.7, (_, u) => new FigureArm
        {
            Wrist = aim.Thing is { } x ? x.At(u).Of(stays) : wrist, Palm = u < there - 0.05 ? null : (aim.Thing is { } y ? y.At(u).Of(stays) : wrist) + inside, Hand = hand, Spread = 0.15, Curl = closed.Zip(open, (c, o) => o + (c - o) * FigureFeet.Soft(u - there + 0.15, 0.3)).ToArray(),
        });
        Gesture(r, g, true);
        Fixed.Add((r, side, g, there));
        Sees(r, t - 0.15, there + 0.3, 2, aim.At);
        Reached(r, side, there, where, aim.Thing is { } name ? $"\"{name.Name}\"" : "that place");
        r.Busy(there + 0.15, FigureRole.Arm(side));
        return there + 0.15;
    }

    /// <summary>Hands that hold on to something: they let go when the body goes too far away.</summary>
    public List<(FigureRole Who, int Side, FigureGesture Does, double There)> Fixed { get; } = new();

    /// <summary>It puts down what it holds: on something, at a place, or back where that was.</summary>
    private double Puts(FigureRole r, SolidStep s, double t, string where)
    {
        if (PropNamed(r, s, where, "put", true) is not { } thing) return t;
        var c = r.Holds.First(h => h?.Thing == thing)!;
        V3 half = c.Grip.Half, down;
        var place = s.To ?? (s.Target is { } target ? new SolidPlace { Words = target } : null);
        if (place?.Numbers is { } n && n.Count is 2 or 3) down = new(n[0], n[1], n.Count > 2 ? n[2] : TopAt(new(n[0], n[1], 0), thing));
        else if (s.Point is { Count: 2 or 3 } p) down = new(p[0], p[1], p.Count > 2 ? p[2] : TopAt(new(p[0], p[1], 0), thing));
        else if (place?.Words is { Length: > 0 } words)
        {
            if (words.Trim().ToLowerInvariant() is "ground" or "floor")
            {
                V3 before = r.Actor.Last.At + r.Actor.Last.Front * (0.30 * r.Actor.Tall + half.Y);
                down = before with { Z = TopAt(before, thing) };
            }
            else
            {
                var (on, role, rest) = Split(words, where);
                if (role is not null) { Wrong($"{where}{r.Name} cannot put it on {role.Name}: \"give\" it to {role.Name}."); return t; }
                if (on is null) return t;
                if (OnTop(r, on, thing, rest, half) is not { } free) { Wrong($"{where}there is no room for \"{thing.Name}\" on \"{on.Name}\"."); return t; }
                down = free;
            }
        }
        else down = c.Stood.Of(c.Middle) - V3.Up * half.Z;
        V3 middle = down + V3.Up * half.Z;
        t = Near(r, middle, t, where);
        t = Math.Max(t, r.Free(c.Arms.Select(a => FigureRole.Arm(a.Side)).ToArray()));
        double yaw = r.Actor.Last.Yaw, low = Low(middle.Z - Level, r.Actor.Tall), takes = 0.9 + 0.35 * low, lies = t + takes, opens = lies + 0.12, back = 0.75;
        var turned = SolidTurn.About(V3.Up, yaw - c.Turned - c.Straight).After(SolidTurn.Of(c.Stood)).Placing;
        Placing Rests(double u) { double k = thing.Own(u).Size; var q = new Placing(turned.A * k, turned.B * k, turned.C * k, V3.Zero); return q with { At = middle - q.Along(c.Middle) }; }
        PropOf(thing).Go(t, takes, Rests, 0.03 * r.Actor.Tall);
        _where[thing] = Rests(0);
        // It stays where it was put, and the hand opens and goes.
        c.Opens = opens;
        foreach (var (side, g) in c.Arms) { FigureHands.Leave(g, opens + 0.12, back); r.Holds[side] = null; }
        Sees(r, t, opens + 0.1, 2, u => thing.At(u).Of(c.Middle));
        Heard(lies, "tick");
        double end = opens + 0.1 + back;
        r.Busy(end, c.Arms.Select(a => FigureRole.Arm(a.Side)).Append("legs").ToArray());
        return end;
    }


    /// <summary>A free place on top of a thing, as near to who puts something there as it is handy.</summary>
    private V3? OnTop(FigureRole r, SolidThing on, SolidThing what, string words, V3 half)
    {
        var points = Points(on);
        double high = points.Max(p => p.Z);
        var hull = FigureWays.Hull(points);
        double border = Math.Max(half.X, half.Y) * 0.95 + 0.01;
        V3 middle = hull.Aggregate(V3.Zero, (sum, p) => sum + p) / hull.Count, here = r.Actor.Last.At with { Z = 0 };
        V3 wanted = middle;
        if (words.Length > 0 && on.Spot(words.Contains("top", StringComparison.OrdinalIgnoreCase) ? words : "top " + words, _dry ? 0 : _now) is { } spot) wanted = At(on).Of(spot) with { Z = 0 };
        else if (FigureWays.Edge(hull, here) is var edge && (middle - edge).Length > 0.16 * r.Actor.Tall + half.Y) wanted = edge + (middle - edge).Unit * (0.10 * r.Actor.Tall + half.Y);
        var others = _stage.Measures.Keys.Where(x => x != on && x != what && !Roles.Any(o => o.Holds.Any(h => h?.Thing == x))).Select(Points).Where(p => p.Count > 0 && p.Min(q => q.Z) < high + 2 * half.Z && p.Max(q => q.Z) > high + 0.005).Select(p => FigureWays.Wider(FigureWays.Hull(p), border)).ToList();
        for (int ring = 0; ring < 16; ring++)
            for (int k = 0; k < (ring == 0 ? 1 : 12); k++)
            {
                V3 at = wanted + new V3(Math.Cos(k * Math.PI / 6), Math.Sin(k * Math.PI / 6), 0) * (ring * 0.03 * r.Actor.Tall);
                if (!FigureWays.Inside(hull, at, Math.Min(border * 0.9, (middle - FigureWays.Edge(hull, middle)).Length * 0.8)) || others.Any(o => FigureWays.Inside(o, at))) continue;
                double top = TopAt(at, what);
                if (top > high + 0.01) continue;
                return at with { Z = top };
            }
        return null;
    }

    /// <summary>It hands what it holds to another one: they go together, and the thing passes from hand to hand.</summary>
    private double Gives(FigureRole r, SolidStep s, double t, string where)
    {
        if (PropNamed(r, s, where, "give", true) is not { } thing) return t;
        var c = r.Holds.First(h => h?.Thing == thing)!;
        if (s.Target is not { Length: > 0 } to || Split(to, where).Role is not { } other || other == r) { Wrong($"{where}say whom {r.Name} gives \"{thing.Name}\" to: \"target\", the name of another character."); return t; }
        t = Math.Max(t, Math.Max(other.Free("legs"), r.Free(c.Arms.Select(a => FigureRole.Arm(a.Side)).ToArray())));
        double tall = (r.Actor.Tall + other.Actor.Tall) / 2, apart = 0.40 * tall + c.Grip.Half.Y;
        V3 d = (other.Actor.Last.At - r.Actor.Last.At) with { Z = 0 };
        double end = t;
        if (d.Length > apart * 1.18 || d.Length < apart * 0.8)
        {
            if (r.Actor.Last.Seat is null)
            {
                V3 goal = Beside(r, other.Actor.Last.At, apart, apart * 1.15, -d);
                end = Goes(r, goal, Yaw((other.Actor.Last.At - goal) with { Z = 0 }), t, null, false, null, where);
            }
        }
        d = (other.Actor.Last.At - r.Actor.Last.At) with { Z = 0 };
        if (Off(r.Actor.Last.Yaw, Yaw(d)) > 18 && r.Actor.Last.Seat is null) end = Turns(r, Yaw(d), end, null);
        double ready = t;
        if (Off(other.Actor.Last.Yaw, Yaw(-d)) > 18 && other.Actor.Last.Seat is null) ready = Turns(other, Yaw(-d), Math.Max(t, end - 0.6), null);
        t = Math.Max(end, ready);
        r.Busy(t, "legs"); other.Busy(t, "legs");
        // Between the two, at the height of their elbows.
        FigureMoment a = Still(r), b = Still(other);
        double high = (a.Shoulder(0).Z - 0.56 * a.Arm + b.Shoulder(0).Z - 0.56 * b.Arm) / 2, share = a.Arm / (a.Arm + b.Arm);
        V3 meets = (r.Actor.Last.At.To(other.Actor.Last.At, share)) with { Z = high };
        double brings = 0.9, gives = t + brings + 0.25, takes = 0.9, back = 0.75;
        int hand = other.Holds[1] is null ? 1 : 0;
        var held = c.Grip.Both ? new[] { 0, 1 } : new[] { hand };
        if (held.Any(x => other.Holds[x] is not null)) { Wrong($"{where}{other.Name} has no hand free for \"{thing.Name}\": let {other.Name} \"put\" down what it holds first."); return t; }
        // How it lies in the other's hands is known where it is given.
        var turned = SolidTurn.About(V3.Up, r.Actor.Last.Yaw - c.Turned - c.Straight).After(SolidTurn.Of(c.Stood)).Placing;
        Placing Meets(double u) { double k = thing.Own(u).Size; var q = new Placing(turned.A * k, turned.B * k, turned.C * k, V3.Zero); return q with { At = meets - q.Along(c.Middle) }; }
        var next = new FigureCarry { Thing = thing, Grip = new FigureGrip(other.Actor.Bones, other.Actor.Scale, c.Grip.Half, c.Grip.Ball, c.Grip.Round, c.Grip.Both), Middle = c.Middle, Turned = other.Actor.Last.Yaw, Hands = other.Actor.Last.Yaw, Straight = 0, Stood = Meets(0) };
        PropOf(thing).Go(t, brings, Meets, 0.01 * tall);
        PropOf(thing).Go(gives + 0.15, takes, u => Carried(other.Actor, next, u), 0.01 * tall);
        foreach (int x in held)
        {
            int side = x;
            double comes = t + 0.2, there = gives - 0.1;
            var g = FigureHands.Goes(side, "hold", comes, there, double.PositiveInfinity, 0.7, (now, u) => OnIt(now, next, thing.At(u), side, FigureFeet.Soft(u - there + 0.12, 0.25)), true, c.Grip.Both ? Math.Max(0.06, c.Grip.Half.X - 0.12 * tall) : 0.03 * tall);
            next.Arms.Add((side, g));
            Gesture(other, g);
            other.Holds[side] = next;
        }
        foreach (var (side, g) in c.Arms) { FigureHands.Leave(g, gives + 0.12, back); r.Holds[side] = null; }
        c.Opens = gives + 0.02;
        Sees(r, t, gives + 0.1, 2, u => thing.At(u).Of(c.Middle));
        Sees(other, t, gives + 0.5, 2, u => thing.At(u).Of(c.Middle));
        Sees(r, gives + 0.1, gives + 1.1, 2, u => other.Actor.At(u).Eyes);
        Heard(gives, "pickup");
        double done = gives + 0.15 + takes;
        r.Busy(done, c.Arms.Select(x => FigureRole.Arm(x.Side)).Append("legs").ToArray());
        other.Busy(done, held.Select(FigureRole.Arm).Append("legs").ToArray());
        return done;
    }
}
