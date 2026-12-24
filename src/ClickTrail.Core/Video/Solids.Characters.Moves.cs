namespace ClickTrail.Core.Video;

internal sealed partial class FigurePlanner
{
    /// <summary>What a model can do whose joints are not those of a person.</summary>
    private static readonly string[] Loose = { "walk", "run", "turn", "jump", "motion", "pose", "colours", "say", "wait" };

    /// <summary>Whether a character can do that at all; why not is said.</summary>
    private bool Can(FigureRole r, string act, string where)
    {
        var f = r.Actor.Figure;
        if (f.Bones.Beast is not null)
        {
            if (FigureBeast.Acts.Contains(act)) return true;
            Wrong($"{where}{r.Name} cannot do \"{act}\": {f.Why} It can {string.Join(", ", FigureBeast.Acts.SkipLast(1))} and {FigureBeast.Acts[^1]}.");
            return false;
        }
        if (act is "wag" or "lie") { Wrong($"{where}{r.Name} cannot do \"{act}\": that is for a dog (\"rig\": \"sample:dog\")."); return false; }
        if (!f.Own || Loose.Contains(act) || act is "feel" or "blink" or "wink" or "brows" or "mouth" && f.Faces.Shapes.Count > 0 || act == "face" && f.ShapeNames.Any()) return true;
        Wrong($"{where}{r.Name} cannot do \"{act}\": {f.Why} As it is, it can {string.Join(", ", Loose.Take(4))}, take up a \"pose\" of its joints and play its own movements (\"do\": \"motion\").");
        return false;
    }

    // ------------------------------------------------------------------ recorded movements

    /// <summary>The movement a step names, of the character's own file or of the file in the step.</summary>
    private FigureMotion? MotionOf(FigureRole r, SolidStep s, string where)
    {
        var all = FigureMotion.OfFigure(r.Actor.Figure);
        string from = $"the model of {r.Name}";
        if (s.File is { Length: > 0 } file)
        {
            all = FigureMotion.Of(file, out var wrong);
            from = $"\"{Path.GetFileName(file)}\"";
            if (wrong is not null) { Wrong(where + wrong); return null; }
        }
        if (all.Count == 0) { Wrong($"{where}{r.Name} has no movements of its own: name a file with recorded ones: \"file\": \"dance.bvh\" (.bvh, .glb or .gltf), or \"sample:dance\"."); return null; }
        var made = all[0];
        if (s.Motion is { Length: > 0 } name)
        {
            string w = name.Trim();
            var fits = all.Where(m => m.Name.Trim().Equals(w, StringComparison.OrdinalIgnoreCase)).ToList();
            // "Walk" is enough for "Armature|Walk" when only one is called like that.
            if (fits.Count == 0) fits = all.Where(m => m.Name.Contains(w, StringComparison.OrdinalIgnoreCase)).ToList();
            if (fits.Count == 0) { Wrong($"{where}{from} has no movement \"{w}\"{(UnknownNames.Nearest(w, all.Select(m => m.Name)) is { } near ? $" (did you mean \"{near}\"?)" : "")}: it has {SolidStage.Few(all.Select(m => m.Name))}."); return null; }
            made = fits[0];
        }
        else if (all.Count > 1) { Wrong($"{where}{from} has several movements: say which one in \"motion\": {SolidStage.Few(all.Select(m => m.Name))}."); return null; }
        if (made.Seconds < 0.05) { Wrong($"{where}the movement \"{made.Name}\" of {from} has only one frame: nothing moves in it."); return null; }
        return made;
    }

    /// <summary>It takes up a recorded movement from where it stands, and steps out of it at the end.</summary>
    private double Moves(FigureRole r, SolidStep s, int k, double t, string where)
    {
        if (MotionOf(r, s, where) is not { } motion) return t;
        var gait = r.Actor.Gait;
        if (r.Actor.Last.Seat is not null || r.Actor.Last.Stance is { Loose: false }) t = Rises(r, t);
        double pace = Math.Clamp(s.Speed ?? 1, 0.2, 4);
        V3? to = null;
        if (s.To?.Numbers is { } n)
        {
            if (n.Count is not (2 or 3)) { Wrong($"{where}\"to\" is a place on the ground, [x, y], or a name."); return t; }
            to = new(n[0], n[1], 0);
        }
        else if ((s.To?.Words ?? s.Target) is { Length: > 0 } words) { if (Before(r, words, where) is not { } stands) return t; to = stands.At; }

        var here = r.Actor.Last;
        // What begins far from how it stands is gone into slowly, before the movement itself begins.
        bool on = r.Actor.Plays.LastOrDefault() is { } before && before.To >= t - 1e-6;
        double ahead = on || motion.Loose ? 0 : FigureTake.Ahead(motion, gait, r.Actor.Figure.Key, here, Still(r).Pose, pace, s.Mirror), start = t + ahead;
        double? takes = Until(s, start) is { } until ? double.IsInfinity(until) ? null : Math.Max(0.5, until - start) : s.Seconds is { } own ? Math.Max(0.3, own) : null;
        // Another recorded movement of its own that follows at once takes over from this one while it still goes on.
        var next = _stage.Solid.Steps.Skip(k + 1).FirstOrDefault(x => FigureWords.Act(x) is { Length: > 0 } act && act is not ("look" or "say" or "nod" or "shake-head" or "feel" or "blink" or "wink" or "brows" or "wait" or "colours" or "mouth") && Who(x) == r);
        bool joins = next is not null && FigureWords.Act(next) == "motion" && next.At is null && next.Together is not true;
        var take = FigureTake.Of(motion, gait, r.Actor.Figure.Key, here, takes, pace, to, s.Mirror, on, joins);
        if (to is not null && take.Stretched is > 1.6 or < 0.55) Note($"{where}to get there, {r.Name} goes {Solids.Number(take.Stretched, 1)} times as far as was recorded: give the movement {(take.Stretched > 1 ? "more \"seconds\", so that it is repeated" : "fewer \"seconds\"")}, or let {r.Name} stand {(take.Stretched > 1 ? "nearer" : "farther away")}.");
        double end = start + take.Seconds, into = ahead + 0.35;
        for (int a = 0; a < 2; a++) if (r.Holds[a] is null) Ends(r, a, t, into);
        EndsPose(r, t);
        Steps(r, take.Done(r.Actor, t, start));
        if (!motion.Loose) foreach (var stands in take.Stands) foreach (var (at, _, _, _) in stands) if (at > 0.05) Heard(start + at, "step");
        r.Busy(end, "legs");
        return end;
    }

    /// <summary>When a recorded movement is over it steps out of it at once; but another one that follows then takes over from where it is.</summary>
    /// <param name="t">When the next thing begins; null: nothing comes any more.</param>
    /// <param name="act">What that is.</param>
    public void Settle(FigureRole r, double? t, string act = "")
    {
        if (r.Actor.Last.Stance is not { Loose: true } || r.Actor.Legs[^1].End is var end && t is { } at && (at < end - 1e-6 || act == "motion" && at < end + 0.05)) return;
        Steps(r, r.Actor.Gait.Settles(end, r.Actor.Last));
        r.Busy(r.Actor.Legs[^1].End, "legs");
    }

    // ------------------------------------------------------------------ joints that are no bones of a person

    /// <summary>The joints of a pose that only this model has, and how they are turned.</summary>
    private static Dictionary<int, SolidTurn> TurnedIn(FigureRole r, Dictionary<string, SolidPlace> bones)
    {
        var made = new Dictionary<int, SolidTurn>();
        var b = r.Actor.Bones;
        foreach (var (word, turn) in bones)
        {
            if (!r.Actor.Figure.Own && FigureNames.Named(word) is not null) continue;
            if (b.Skeleton.Of(word.Trim()) is not (>= 0 and var joint) || turn.Numbers is not { Count: > 0 } n) continue;
            // What hangs is bent forward with its lower end, what stands with its upper one.
            double forward = b.HangsDown(joint) ? -n[0] : n[0];
            made[joint] = SolidTurn.About(V3.Up, n.ElementAtOrDefault(2)).After(SolidTurn.About(V3.Away, b.HangsDown(joint) ? -n.ElementAtOrDefault(1) : n.ElementAtOrDefault(1))).After(SolidTurn.About(V3.Right, forward));
        }
        return made;
    }

    /// <summary>These joints turn that way, and the others go back to how they were made.</summary>
    private static void TurnTo(FigureRole r, Dictionary<int, SolidTurn> to, double at, double takes, double until, double back)
    {
        foreach (int joint in r.Actor.Turns.Keys.Union(to.Keys).ToList())
        {
            if (!r.Actor.Turns.TryGetValue(joint, out var all)) r.Actor.Turns[joint] = all = new();
            all.Add((at, takes, to.GetValueOrDefault(joint, SolidTurn.None)));
            if (!double.IsInfinity(until) && to.ContainsKey(joint)) all.Add((until, back, SolidTurn.None));
        }
    }
}

internal sealed partial class FigureTake
{
    /// <summary>What begins far from how it stands is gone into slowly, before the movement itself begins: how long that takes.</summary>
    /// <param name="now">How it stands before.</param>
    public static double Ahead(FigureMotion m, FigureGait gait, string figure, FigureSpot here, FigurePose now, double pace, bool mirror)
    {
        var first = Of(m, gait, figure, here, null, pace, null, mirror).Pose(0);
        double far = new[] { FigureBone.Spine, FigureBone.ThighL, FigureBone.ThighR, FigureBone.ShinL, FigureBone.ShinR, FigureBone.UpperArmL, FigureBone.UpperArmR }.Max(b => now[b].Back.After(first[b]).Degrees), low = Math.Abs(now.Hips.Z - first.Hips.Z) / gait.Legs * 200;
        return 0.7 * FigureFeet.Soft(Math.Max(far, low) - 25, 80);
    }

    /// <summary>Lets a figure do it: it goes into it from where it stands. What its legs do meanwhile is given back, for its way.</summary>
    /// <param name="from">When it begins to go into it.</param>
    /// <param name="start">When the movement itself begins.</param>
    public FigureLegs Done(FigureActor who, double from, double start)
    {
        double end = start + Seconds, into = start - from + 0.35;
        FigureSpot here = who.Last, ends = Ends(who.Gait);
        who.Plays.Add(new FigurePlay { Take = this, From = from, Start = start, To = end, In = into, Out = 0.55 + Down(who.Gait) * 1.2 });
        FigureCarriage Body(double u)
        {
            var (at, yaw) = Root(u - start);
            double w = FigureFeet.Soft(u - from, into);
            return new FigureCarriage(here.At.To(at, w).To(ends.At, FigureFeet.Soft(u - end + 0.3, 0.3)), here.Yaw + (yaw - here.Yaw) * w) { Goes = w, Bears = (0.5, 0.5) };
        }
        return new FigureLegs { Does = "motion", Start = from, End = end, FootL = Array.Empty<FigurePlant>(), FootR = Array.Empty<FigurePlant>(), Feet = u => Feet(u - start), Body = Body, Ends = ends };
    }

    /// <summary>How low its hips are at the end: 0 as when it stands, 1 on the ground.</summary>
    public double Down(FigureGait gait) => Math.Clamp(1 - (Pose(Seconds).Hips.Z - gait.Ground(_roots[^1].At)) / gait.High, 0, 1) is var d && d > 0.12 ? d : 0;

    /// <summary>How it stands when the movement is over.</summary>
    public FigureSpot Ends(FigureGait gait)
    {
        var (l, r) = Feet(Seconds);
        var (at, yaw) = Root(Seconds);
        if (Motion.Loose) return new FigureSpot(at, yaw);
        bool On(FigureStep f) => f.Ankle.Z - gait.Feet.Under(f.Pitch, f.Toes) - gait.Ground(f.Ankle) < 0.02 * gait.Legs;
        V3 middle = On(l) == On(r) ? (l.Ankle + r.Ankle) / 2 : On(l) ? l.Ankle : r.Ankle;
        middle = middle with { Z = gait.Ground(middle) };
        return new FigureSpot(middle, yaw) { Stance = new FigureStance(l, r, new FigureCarriage(middle, yaw) { Bears = On(l) == On(r) ? (0.5, 0.5) : On(l) ? (1, 0) : (0, 1) }) { Loose = true } };
    }
}
