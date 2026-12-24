namespace ClickTrail.Core.Video;

/// <summary>Characters on the stage of a 3D scene: they stand among the shapes, and the steps tell them what to do.</summary>
internal sealed partial class SolidCharactersView : SolidView
{
    private readonly List<FigureRole> _roles = new();
    private readonly List<(List<V3> Outline, double Top)> _floors = new();
    private readonly Dictionary<SolidStep, (int K, double Takes)> _steps = new(ReferenceEqualityComparer.Instance);
    private readonly List<(SolidThing Part, FigureRole Of)> _parts = new();
    private FigurePlanner _planner = null!;
    /// <summary>The characters, as they are on the stage.</summary>
    public IReadOnlyList<FigureRole> Roles => _roles;

    public override void Build(SolidStage stage)
    {
        var all = stage.Solid.Characters;
        var figures = new List<(string Name, SolidCharacter Is, SolidFigure Figure, double Scale)>();
        foreach (var (name, c) in all)
        {
            if (FigureRigs.Of(c, out var wrong) is not { } figure) { stage.Wrong.Add($"character \"{name}\": {wrong}"); continue; }
            foreach (var slot in (c.Colours ?? new()).Keys)
                if (!figure.Colours.ContainsKey(slot.Trim()) && !(c.Wears ?? new()).Any(w => w.Trim().Equals(slot.Trim(), StringComparison.OrdinalIgnoreCase))) stage.Wrong.Add($"character \"{name}\": it has no colour \"{slot}\": use {SolidStage.Few(figure.Colours.Keys.Where(k => k != "own").Concat(c.Wears ?? new()))}.");
            foreach (var note in figure.Notes) stage.Notes.Add($"The model of {name.Trim()}: {note}");
            foreach (var joint in FigureRigs.Sample(c.Rig) ? new() : c.Swings ?? new())
                if (figure.Bones.Skeleton.Of(joint.Trim()) is var number && (number < 0 || figure.Bones.Skeleton.Joints[number].Parent < 0))
                {
                    var known = figure.Bones.Skeleton.Joints.Where(j => j.Parent >= 0).Select(j => j.Name).ToList();
                    stage.Wrong.Add($"character \"{name}\": {(number < 0 ? $"\"swings\": the model has no joint \"{joint}\"{(UnknownNames.Nearest(joint, known) is { } near ? $" (did you mean \"{near}\"?)" : "")}" : $"\"{joint}\" is the first joint of the model: all of it would swing. Name one that hangs on another")}: it has {SolidStage.Few(known)}.");
                }
            if (!FigureRigs.Sample(c.Rig))
                foreach (var (pose, bones) in c.Poses ?? new())
                    foreach (var word in bones.Keys)
                        if ((figure.Own || FigureNames.Named(word) is null) && figure.Bones.Skeleton.Of(word.Trim()) < 0)
                        {
                            var known = (figure.Own ? Array.Empty<string>() : FigureNames.Words).Concat(figure.Bones.Skeleton.Joints.Select(j => j.Name)).ToList();
                            stage.Wrong.Add($"character \"{name}\": the pose \"{pose}\" has no bone or joint \"{word}\"{(UnknownNames.Nearest(word, known) is { } near ? $" (did you mean \"{near}\"?)" : "")}: the model has {SolidStage.Few(figure.Bones.Skeleton.Joints.Select(j => j.Name))}.");
                        }
            figures.Add((name.Trim(), c, figure, (c.Size ?? FigureRigs.Usual(figure)) / figure.Bones.Tall));
        }
        if (figures.Count == 0) return;
        stage.View = (12, 6);
        // Low, flat shapes are ground to walk on.
        double least = figures.Min(f => f.Figure.Bones.Tall * f.Scale);
        foreach (var thing in stage.Measures.Keys.Where(x => x.Still))
            if (thing.Room(0).ToList() is { Count: > 2 } points && points.Max(p => p.Z) is var top && top < stage.Level + 0.11 * least && points.Max(p => p.X) - points.Min(p => p.X) > 0.3 * least && points.Max(p => p.Y) - points.Min(p => p.Y) > 0.3 * least)
                _floors.Add((FigureWays.Hull(points), top));
        double Ground(V3 p) { double high = stage.Level; foreach (var (outline, top) in _floors) if (top > high && FigureWays.Inside(outline, p, -0.01)) high = top; return high; }

        var places = Row(stage, figures.Select(f => (f.Is, f.Figure.Bones.Tall * f.Scale)).ToList());
        var cast = new FigureCast();
        FigureRole Role(int i, double yaw)
        {
            var (name, c, figure, scale) = figures[i];
            return new FigureRole { Name = name, Is = c, Actor = new FigureActor(name, figure, scale, new FigureSpot(places[i], yaw), Ground) { Cast = cast } };
        }
        for (int i = 0; i < figures.Count; i++)
        {
            var (name, c, figure, _) = figures[i];
            // Two that stand beside each other are turned a little to each other.
            double usual = figures.Count == 2 && c.View is null && c.Facing is null ? places[i].X <= places[1 - i].X ? 38 : -38 : 0;
            var role = Role(i, usual);
            foreach (var (slot, colour) in figure.Colours.Concat(FigureWear.Kinds.Where(w => (c.Wears ?? new()).Any(x => x.Trim().Equals(w.Key, StringComparison.OrdinalIgnoreCase)))))
                role.Colours[slot] = new WordTrack(c.Colours?.FirstOrDefault(x => x.Key.Trim().Equals(slot, StringComparison.OrdinalIgnoreCase)).Value ?? colour);
            _roles.Add(role);
        }
        // Which way each looks may depend on where the others are.
        var first = new FigurePlanner(stage, _roles, _floors, true);
        for (int i = 0; i < _roles.Count; i++)
        {
            var r = _roles[i];
            if (first.Faces(r, $"character \"{r.Name}\": ") is not { } yaw) continue;
            var turned = Role(i, yaw);
            foreach (var (slot, track) in r.Colours) turned.Colours[slot] = track;
            _roles[i] = turned;
        }
        for (int i = 0; i < _roles.Count; i++) Stand(stage, _roles[i]);
        _planner = new FigurePlanner(stage, _roles, _floors, false);

        // The first round: how long each step takes.
        var dry = new FigurePlanner(stage, _roles.Select((r, i) => new FigureRole { Name = r.Name, Is = r.Is, Thing = r.Thing, Actor = new FigureActor(r.Name, r.Actor.Figure, r.Actor.Scale, r.Actor.First, Ground) { Cast = new FigureCast() } }).ToList(), _floors, true);
        double t = 1, began = 1, ends = 1;
        foreach (var (role, k) in _roles.Select((r, k) => (r, k))) if (role.Is.Holding is { Length: > 0 } held) dry.Holds(k, held);
        for (int k = 0; k < stage.Solid.Steps.Count; k++)
        {
            var s = stage.Solid.Steps[k];
            if (k > 0 && !s.Together) began = ends;
            t = dry.Do(s, k, began);
            _steps[s] = (k, t - began);
            ends = Math.Max(ends, t);
            dry.Moved(s);
        }
        foreach (var (role, k) in _roles.Select((r, k) => (r, k))) if (role.Is.Holding is { Length: > 0 } held) _planner.Holds(k, held);
        foreach (var r in _roles) r.Actor.Feels.Add((-1, 0.01, FigureFace.Of(Face.For(Characters.EmotionNamed(r.Is.Feel) ?? Emotion.Neutral))));
    }

    public override double Takes(SolidStage stage, SolidStep step) => _steps.TryGetValue(step, out var known) ? known.Takes : 0;

    public override void Do(SolidStage stage, SolidStep step, double t, double seconds, Ease ease)
    {
        if (_roles.Count == 0 || !_steps.TryGetValue(step, out var known)) return;
        double end = _planner.Do(step, known.K, t);
        stage.End = Math.Max(stage.End, end + 0.5);
    }

    public override void Finish(SolidStage stage)
    {
        if (_roles.Count == 0) return;
        foreach (var r in _roles) { _planner.Settle(r, null); r.Actor.Forget(); }
        _planner.LetGo();
        Talk(stage);
        // What stands about, for cloth to lie on; not what is carried, and not what is flat on the ground.
        var around = stage.Things.Where(x => x is { Alive: false, Whole: null, Carried: null, Counts: true }).ToList();
        foreach (var r in _roles) { Looks(r); r.Actor.Forget(); r.Worn = new(() => FigureWear.Of(r.Is, r.Actor, around)); r.Swings = new(() => Swinging(r)); }
        // A part of a character comes and goes with it.
        foreach (var (part, r) in _parts)
        {
            var whole = r.Thing!;
            if (!whole.There) part.Later();
            foreach (var (from, to) in whole.Times) { part.Show(from); if (!double.IsInfinity(to)) part.Hide(to); }
        }
    }

    /// <summary>Of all it could look at, at each moment the one thing that counts most.</summary>
    private static void Looks(FigureRole r)
    {
        var times = r.Sees.SelectMany(s => new[] { s.From, s.To }).Where(t => !double.IsInfinity(t)).Distinct().Order().ToList();
        Func<double, V3>? now = null;
        foreach (double t in times)
        {
            var best = r.Sees.Where(s => s.From <= t + 1e-9 && s.To > t + 1e-9).OrderBy(s => s.Matters).ThenBy(s => s.From).LastOrDefault();
            if (best.Place == now) continue;
            now = best.Place;
            r.Actor.Looks.Add((t, 0.55, now));
        }
    }

    // ------------------------------------------------------------------ where they stand

    /// <summary>Beside the shapes, or side by side, when the author does not say where.</summary>
    private static List<V3> Row(SolidStage stage, IReadOnlyList<(SolidCharacter Is, double Tall)> all)
    {
        var made = all.Select(c => c.Is.At is { Count: 2 or 3 } p ? new V3(p[0], p[1], 0) : V3.Zero).ToList();
        var free = Enumerable.Range(0, all.Count).Where(i => all[i].Is.At is not { Count: 2 or 3 }).ToList();
        if (free.Count == 0) return made;
        var taken = stage.Measures.Keys.Where(x => x.Times.Count > 0).SelectMany(x => x.Room(0)).Concat(Enumerable.Range(0, all.Count).Except(free).Select(i => made[i])).ToList();
        if (taken.Count == 0)
        {
            double gap = 0.62 * free.Average(i => all[i].Tall), x = -gap * (free.Count - 1) / 2;
            foreach (int i in free) { made[i] = new(x, 0, 0); x += gap; }
            return made;
        }
        // The first on the left of what is there, the second on the right, and so on.
        double left = taken.Min(p => p.X), right = taken.Max(p => p.X), front = Math.Min(0, taken.Min(p => p.Y) * 0.35);
        foreach (var (i, n) in free.Select((i, n) => (i, n)))
        {
            double room = 0.36 * all[i].Tall;
            if (n % 2 == 0) { made[i] = new(left - room, front, 0); left -= room * 1.7; }
            else { made[i] = new(right + room, front, 0); right += room * 1.7; }
        }
        return made;
    }

    // ------------------------------------------------------------------ how they are drawn

    private static readonly (string Name, double Room)[] Named = { ("head", 0.085), ("left hand", 0.05), ("right hand", 0.05), ("left foot", 0.06), ("right foot", 0.06) };

    private void Stand(SolidStage stage, FigureRole r)
    {
        var a = r.Actor;
        double lines = stage.LinesOf(null);
        var thing = r.Thing = new SolidThing
        {
            Name = r.Name, Said = "character", Alive = true, Lives = true, Grows = false, Level = stage.Level, NoPlace = FigureWords.Unknown,
            Placed = t => Placing.Moved(a.Root(t)), Local = t => Local(r, t, lines), Reach = t => Room(a, t), Rough = t => Rough(a, t),
            Spot = (words, t) => FigureWords.Place(a.At(t), words) is { } p ? p - a.Root(t) : null, Colour = r.Colours.GetValueOrDefault(a.Figure.Wears),
        };
        stage.Things.Add(thing);
        foreach (var (name, room) in Named)
        {
            string on = name;
            double wide = room * a.Tall;
            var part = new SolidThing
            {
                Name = $"{r.Name} {on}", Said = on, Whole = thing, Alive = true, Grows = false, Counts = false, Quiets = false, NoPlace = _ => null,
                Placed = t => Placing.Moved(FigureWords.Place(a.At(t), on)!.Value), Local = _ => SolidLocal.Nothing, Reach = _ => Round.Select(d => d * wide), Spot = (words, _) => Aside(words) * wide,
            };
            stage.Things.Add(part);
            _parts.Add((part, r));
        }
        if (r.Is.Label is not { Length: > 0 } label) return;
        if (!label.Equals(r.Name, StringComparison.OrdinalIgnoreCase)) stage.Groups.TryAdd(label, new() { thing });
        stage.Tags.Add(new SolidTag { Name = label, Text = label, Thing = thing, Side = "near", Over = true, Ink = stage.LabelInk, Place = t => FigureWords.Place(a.At(t), "top")!.Value, Middle = t => thing.At(t).At });
    }

    private static readonly V3[] Round = { V3.Right, -V3.Right, V3.Away, -V3.Away, V3.Up, -V3.Up };

    private static V3 Aside(string words)
    {
        V3 way = V3.Zero;
        foreach (var w in words.ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)) way += w switch { "top" => V3.Up, "bottom" => -V3.Up, "left" => -V3.Right, "right" => V3.Right, "front" => -V3.Away, "back" => V3.Away, _ => V3.Zero };
        return way == V3.Zero ? V3.Zero : way.Unit;
    }

    private static IReadOnlyList<FigureSwing> Swinging(FigureRole r)
    {
        if (r.Actor.Bones.Beast is { } beast) { var own = new FigureTrace(r.Actor, null); return beast.Swings.Select(s => new FigureSwing(r.Actor, own, s.Joint, s.Stiff)).ToList(); }
        var names = FigureRigs.Sample(r.Is.Rig) ? new() : r.Is.Swings ?? new();
        if (names.Count == 0) return Array.Empty<FigureSwing>();
        // A person's hair does not go into their back; of what is no person nothing is known.
        var trace = new FigureTrace(r.Actor, r.Actor.Figure.Own ? null : FigureBuild.Grown.Sized(r.Actor.Bones.Tall));
        return names.Select(n => r.Actor.Bones.Skeleton.Of(n.Trim())).Where(j => j > 0).Distinct().Select(j => new FigureSwing(r.Actor, trace, j)).ToList();
    }

    private static SolidLocal Local(FigureRole r, double t, double lines)
    {
        var a = r.Actor;
        var now = a.At(t);
        V3 root = now.Carried.At;
        var joints = a.Joints(t);
        foreach (var swing in r.Swings?.Value ?? Array.Empty<FigureSwing>()) swing.Put(joints, t, V3.Zero);
        for (int j = 0; j < joints.Length; j++) joints[j] = joints[j] with { At = joints[j].At - root };
        var shapes = a.Figure.Faces.Put(now.Face, joints);
        foreach (var (shape, much) in now.Shapes ?? new()) shapes[shape] = Math.Clamp(shapes.GetValueOrDefault(shape) + much, -1, 1.5);
        var meshes = a.Figure.Posed(joints, shapes);
        var parts = new List<SolidPart>(meshes.Count);
        for (int k = 0; k < meshes.Count; k++)
        {
            var part = a.Figure.Parts[k];
            // The shirt takes the colour the scene paints the character. What is given a colour shows that, and no picture.
            bool wears = part.Slot.Equals(a.Figure.Wears, StringComparison.OrdinalIgnoreCase), known = r.Colours.TryGetValue(part.Slot, out var track);
            string usual = a.Figure.Colours.GetValueOrDefault(part.Slot) ?? part.Slot;
            var colour = wears ? ("own", "own", 1.0) : known ? track!.At(t) : (usual, usual, 1.0);
            bool painted = known && part.Dress is not null && (wears ? track!.First != usual : colour != (usual, usual, 1.0));
            parts.Add(new SolidPart(meshes[k], Placing.Same) { Color = colour, Material = part.Material, Even = part.Even, Dress = painted ? part.Painted : part.Dress, Opacity = part.Opacity, Casts = part.Casts, Lines = part.Outlined ? lines : 0, Outer = a.Figure.Own ? 0 : 0.013 * a.Tall });
        }
        foreach (var worn in r.Worn?.Value ?? Array.Empty<FigureWear>())
            foreach (var (slot, mesh, material) in worn.Parts(t, root))
                parts.Add(new SolidPart(mesh, Placing.Same) { Color = r.Colours.TryGetValue(slot, out var track) && slot != a.Figure.Wears ? track.At(t) : ("own", "own", 1.0), Material = material, Lines = lines, Outer = 0.013 * a.Tall });
        return new SolidLocal(parts, Array.Empty<SolidLine>());
    }

    private static readonly (FigureBone Bone, double Wide)[] Ends =
    {
        (FigureBone.Hips, 0.10), (FigureBone.UpperArmL, 0.05), (FigureBone.UpperArmR, 0.05), (FigureBone.ForearmL, 0.035), (FigureBone.ForearmR, 0.035), (FigureBone.HandL, 0.10), (FigureBone.HandR, 0.10),
        (FigureBone.ShinL, 0.045), (FigureBone.ShinR, 0.045), (FigureBone.FootL, 0.085), (FigureBone.FootR, 0.085),
    };

    /// <summary>The room it takes up, from its joints: round the place it stands on.</summary>
    private static IEnumerable<V3> Room(FigureActor a, double t)
    {
        var now = a.At(t);
        V3 root = now.Carried.At;
        if (a.Bones.Box is { } box)
        {
            var turn = now.Places.TurnOf(FigureBone.Hips);
            for (int k = 0; k < 8; k++) yield return now.Places.Of(FigureBone.Hips) + turn.Of((new V3((k & 1) == 0 ? box.Low.X : box.High.X, (k & 2) == 0 ? box.Low.Y : box.High.Y, (k & 4) == 0 ? box.Low.Z : box.High.Z) - a.Bones.Movers[0].Rest) * a.Scale) - root;
            yield break;
        }
        foreach (var (bone, wide) in Ends)
        {
            V3 at = now.Places.Of(bone) - root;
            foreach (var d in Round) { V3 p = at + d * (wide * a.Tall); yield return p.Z + root.Z < a.Gait.Ground(p + root) ? p with { Z = a.Gait.Ground(p + root) - root.Z } : p; }
        }
        V3 head = FigureWords.Place(now, "head")!.Value - root;
        double crown = now.B.Crown * now.K * 0.58;
        foreach (var d in Hulls.Ways.Where((_, k) => k % 5 == 0).Concat(Round)) yield return head + d * crown;
    }

    /// <summary>A few simple shapes in its place: labels are laid beside them.</summary>
    private static IReadOnlyList<SolidPart> Rough(FigureActor a, double t)
    {
        var p = a.At(t).Places;
        double s = a.Tall;
        var made = new List<SolidPart>();
        if (a.Bones.Box is { } box)
        {
            var turn = p.TurnOf(FigureBone.Hips);
            V3 size = (box.High - box.Low) * a.Scale, middle = p.Of(FigureBone.Hips) + turn.Of(((box.Low + box.High) / 2 - a.Bones.Movers[0].Rest) * a.Scale);
            made.Add(new SolidPart(SolidShapes.Ball(24), (turn.Placing with { At = middle }).After(Placing.Sized(size.X / 2, size.Y / 2, size.Z / 2))) { Lines = 0 });
            return made;
        }
        void Ball(V3 at, double x, double z) => made.Add(new SolidPart(SolidShapes.Ball(24), Placing.Sized(x, x, z) with { At = at }) { Lines = 0 });
        void Bone(V3 b, V3 e, double wide) { if ((e - b).Length > 1e-6) made.Add(new SolidPart(SolidShapes.Stick(12), (Placing.Pointing(e - b) with { At = b }).After(Placing.Sized(wide, wide, (e - b).Length))) { Lines = 0 }); }
        V3 head = p.On(FigureBone.Head, V3.Up * (p.Bones.Crown * p.Scale * 0.45));
        Ball(head, p.Bones.Crown * p.Scale * 0.5, p.Bones.Crown * p.Scale * 0.6);
        Bone(p.Of(FigureBone.Hips) - V3.Up * (0.04 * s), p.Chest, 0.085 * s);
        for (int i = 0; i < 2; i++)
        {
            V3 J(FigureBone b) => p.Of(FigurePose.On(b, i));
            Bone(J(FigureBone.UpperArmL), J(FigureBone.ForearmL), 0.032 * s);
            Bone(J(FigureBone.ForearmL), p.Palm(i), 0.028 * s);
            Bone(J(FigureBone.ThighL), J(FigureBone.ShinL), 0.045 * s);
            Bone(J(FigureBone.ShinL), J(FigureBone.FootL), 0.035 * s);
            Ball(J(FigureBone.FootL), 0.05 * s, 0.035 * s);
        }
        return made;
    }
}
