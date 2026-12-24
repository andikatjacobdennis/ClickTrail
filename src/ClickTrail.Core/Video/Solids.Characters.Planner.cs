namespace ClickTrail.Core.Video;

/// <summary>A character on the stage, and what it is busy with.</summary>
internal sealed class FigureRole
{
    public required string Name { get; init; }
    public required SolidCharacter Is { get; init; }
    public required FigureActor Actor { get; init; }
    public SolidThing? Thing { get; set; }
    public Dictionary<string, WordTrack> Colours { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>What it looks at, from when to when; what matters more goes before what began later.</summary>
    public List<(double From, double To, int Matters, Func<double, V3>? Place)> Sees { get; } = new();
    /// <summary>What each hand holds.</summary>
    public FigureCarry?[] Holds { get; } = new FigureCarry?[2];
    /// <summary>What each arm goes on doing until it does something else.</summary>
    public List<FigureGesture>[] Keeps { get; } = { new(), new() };
    /// <summary>A pose of its whole body that goes on.</summary>
    public (int Sway, double At)? Stays { get; set; }
    /// <summary>What it wears and what moves of itself; made when it is first shown, and again when what it does has changed.</summary>
    public Lazy<IReadOnlyList<FigureWear>>? Worn { get; set; }
    /// <summary>The joints of its model that swing.</summary>
    public Lazy<IReadOnlyList<FigureSwing>>? Swings { get; set; }

    private readonly Dictionary<string, double> _free = new();
    public double Free(params string[] parts) => parts.Max(p => _free.GetValueOrDefault(p));
    public void Busy(double until, params string[] parts) { foreach (var p in parts) _free[p] = Math.Max(_free.GetValueOrDefault(p), until); }
    public static string Arm(int side) => side == 0 ? "left arm" : "right arm";
}

/// <summary>A thing in the hands of a character.</summary>
internal sealed class FigureCarry
{
    public required SolidThing Thing { get; init; }
    public required FigureGrip Grip { get; init; }
    /// <summary>The middle of the thing, in its own measures.</summary>
    public required V3 Middle { get; init; }
    /// <summary>Which way it was turned when it was taken: the thing, the hands on it, and what the thing has to turn to lie straight in front of the body.</summary>
    public required double Turned { get; init; }
    public required double Hands { get; init; }
    public required double Straight { get; init; }
    public List<(int Side, FigureGesture Does)> Arms { get; } = new();
    /// <summary>When the hands open again.</summary>
    public double Opens { get; set; } = double.PositiveInfinity;
    /// <summary>Where it stood.</summary>
    public required Placing Stood { get; init; }
}

/// <summary>What a step is about: a place that is looked at, pointed at or reached.</summary>
internal sealed record FigureAim(V3 Now, Func<double, V3> At, SolidThing? Thing = null, FigureRole? Role = null);

/// <summary>
/// Turns the steps of a scene into what its characters do: ways that fit their steps, hands that take and put down, looks and
/// gestures. It goes through them twice: first to know how long each takes, then with the times the voice gives them.
/// </summary>
internal sealed partial class FigurePlanner
{
    private readonly SolidStage _stage;
    private readonly bool _dry;
    public IReadOnlyList<FigureRole> Roles { get; }
    private readonly Dictionary<SolidThing, FigureProp> _props = new();
    /// <summary>In the first round: where the things have been put by then.</summary>
    private readonly Dictionary<SolidThing, Placing> _where = new();
    private readonly List<(List<V3> Outline, double Top)> _floors;
    private double _now;

    public FigurePlanner(SolidStage stage, IReadOnlyList<FigureRole> roles, List<(List<V3>, double)> floors, bool dry) => (_stage, Roles, _floors, _dry) = (stage, roles, floors, dry);

    private void Wrong(string text) { if (_dry) _stage.Wrong.Add(text); }
    private void Note(string text) { if (!_dry && !_stage.Notes.Contains(text)) _stage.Notes.Add(text); }
    private void Heard(double at, string sound) { if (!_dry) _stage.Sounds.Add((at, sound)); }

    public FigureRole? Named(string? name) => string.IsNullOrWhiteSpace(name) ? null : Roles.FirstOrDefault(r => r.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase));
    public FigureRole Who(SolidStep s) => Named(s.Who) ?? Roles[0];

    /// <summary>Which way a character looks at first, when it is said.</summary>
    public double? Faces(FigureRole r, string where) => Facing(r.Is.View, r.Is.Facing, r.Actor.First.At, where, r);

    /// <summary>It holds a shape from the start.</summary>
    public void Holds(int role, string name)
    {
        var r = Roles[role];
        string where = $"character \"{r.Name}\": ";
        if (Split(name, where).Thing is not { } thing) return;
        if (Roles.Any(x => x.Holds.Any(h => h?.Thing == thing))) { Wrong($"{where}\"{thing.Name}\" is held by another character already."); return; }
        if (Carry(r, thing, r.Actor.First.Yaw, null, where) is not { } c) return;
        foreach (int side in c.Grip.Both ? new[] { 0, 1 } : new[] { 1 })
        {
            int hand = side;
            var g = new FigureGesture { Side = hand, Does = "hold", From = -10, In = 0.1, Helped = true, Arm = (now, t) => OnIt(now, c, thing.At(t), hand, 1) };
            c.Arms.Add((hand, g));
            r.Actor.Gestures.Add(g);
            r.Holds[hand] = c;
        }
        PropOf(thing).Go(-10, 0, t => Carried(r.Actor, c, t));
    }

    /// <summary>A hand that holds on to something lets go when the body goes too far away from it.</summary>
    public void LetGo()
    {
        foreach (var (r, side, g, there) in Fixed)
        {
            double until = double.IsInfinity(g.To) ? Math.Max(_stage.End, _stage.Input.Words.Count > 0 ? _stage.Input.Words[^1].End + 2 : 0) + 12 : g.To;
            for (double t = there; t < until; t += 0.05)
            {
                var now = r.Actor.Plain(t);
                if ((g.Arm(now, t).Wrist - now.Shoulder(side)).Length < 1.12 * now.Arm) continue;
                FigureHands.Leave(g, Math.Max(there + 0.2, t - 0.35), 0.6);
                break;
            }
        }
    }

    // ------------------------------------------------------------------ where things are

    private Placing At(SolidThing thing) => _dry ? _where.TryGetValue(thing, out var put) ? put : _where[thing] = thing.At(0) : thing.At(_now);

    /// <summary>The points of a thing that stick out furthest, where it is now.</summary>
    private List<V3> Points(SolidThing thing)
    {
        if (!_dry) return thing.Room(_now).ToList();
        var goes = At(thing).After(thing.At(0).Back);
        return thing.Room(0).Select(goes.Of).ToList();
    }

    /// <summary>The first round goes on with what a step does to the shapes themselves.</summary>
    public void Moved(SolidStep s)
    {
        void Each(Dictionary<string, List<double>>? all, Action<SolidThing, List<double>> one) { foreach (var (name, by) in all ?? new()) foreach (var thing in _stage.Things.Where(x => x.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase) && _stage.Measures.ContainsKey(x))) one(thing, by); }
        Each(s.Move, (thing, to) => { if (to.Count > 1) { var at = At(thing); _where[thing] = at with { At = new(to[0], to[1], to.Count > 2 ? to[2] : at.At.Z) }; } });
        Each(s.Shift, (thing, by) => { var at = At(thing); _where[thing] = at with { At = at.At + new V3(by.ElementAtOrDefault(0), by.ElementAtOrDefault(1), by.ElementAtOrDefault(2)) }; });
        Each(s.Turn, (thing, by) => { var at = At(thing); _where[thing] = (SolidStage.Turned(by).After(at with { At = V3.Zero })) with { At = at.At }; });
    }

    private double Level => _stage.Level;

    /// <summary>The shapes that stand in the way of a body: not what one steps over or walks under, and not what someone carries.</summary>
    private IEnumerable<List<V3>> Outlines(FigureRole who)
    {
        double tall = who.Actor.Tall;
        foreach (var thing in _stage.Measures.Keys)
        {
            if (Roles.Any(r => r.Holds.Any(h => h?.Thing == thing)) || !_dry && !thing.On(_now)) continue;
            var points = Points(thing);
            if (points.Count == 0 || points.Max(p => p.Z) < Level + 0.12 * tall || points.Min(p => p.Z) > Level + 0.97 * tall) continue;
            yield return FigureWays.Hull(points);
        }
        foreach (var other in Roles)
            if (other != who) yield return FigureWays.Wider(new[] { other.Actor.Last.At }, 0.10 * other.Actor.Tall);
    }

    /// <summary>Where a straight line first meets a thing.</summary>
    private double? Meets(SolidThing thing, V3 here, V3 way)
    {
        var at = At(thing);
        double? best = null;
        foreach (var p in thing.Local(_dry ? 0 : _now).Parts)
        {
            var back = at.After(p.At).Back;
            if (p.Mesh.Hit(back.Of(here), back.Along(way)) is { } far && !(far >= best)) best = far;
        }
        return best;
    }

    /// <summary>The height of what lies highest at a place.</summary>
    private double TopAt(V3 at, SolidThing? but = null)
    {
        const double high = 1000;
        double top = Level;
        foreach (var thing in _stage.Measures.Keys)
            if (thing != but && Meets(thing, at with { Z = high }, -V3.Up) is { } far) top = Math.Max(top, high - far);
        return top;
    }

    private static double Yaw(V3 way) => Math.Atan2(way.X, -way.Y) * 180 / Math.PI;
    private static double Off(double a, double b) => Math.Abs(SolidStage.Nearer(0, b - a));

    /// <summary>How a character stands or sits where it is by now.</summary>
    private FigureMoment Still(FigureRole r)
    {
        var spot = r.Actor.Last;
        if (_still.TryGetValue(r, out var known) && known.Spot == spot) return known.Now;
        var now = new FigureActor(r.Name, r.Actor.Figure, r.Actor.Scale, spot, r.Actor.Gait.Ground).Plain(0);
        _still[r] = (spot, now);
        return now;
    }
    private readonly Dictionary<FigureRole, (FigureSpot Spot, FigureMoment Now)> _still = new();

    // ------------------------------------------------------------------ what a step is about

    /// <summary>The name at the start of some words, and the words after it: "table top left".</summary>
    private (SolidThing? Thing, FigureRole? Role, string On) Split(string words, string where)
    {
        string w = words.Trim();
        bool Starts(string name) => w.StartsWith(name, StringComparison.OrdinalIgnoreCase) && (w.Length == name.Length || w[name.Length] is ' ' or ',');
        var role = Roles.Where(r => Starts(r.Name)).MaxBy(r => r.Name.Length);
        var thing = _stage.Things.Where(x => x.Whole is null && !Roles.Any(r => r.Thing == x) && x.Name.Length > 0 && Starts(x.Name)).MaxBy(x => x.Name.Length);
        if (thing is null && role is null)
            thing = _stage.Groups.Where(g => Starts(g.Key) && g.Value.Count > 0).Select(g => g.Value[0]).FirstOrDefault(x => !Roles.Any(r => r.Thing == x));
        if (thing is null && role is null)
        {
            var known = Roles.Select(r => r.Name).Concat(_stage.Measures.Keys.Select(x => x.Name)).ToList();
            Wrong($"{where}there is nothing called \"{w}\"{(UnknownNames.Nearest(w, known) is { } near ? $" (did you mean \"{near}\"?)" : $": use {SolidStage.Few(known)}")}.");
            return default;
        }
        if (role is not null && (thing is null || role.Name.Length >= thing.Name.Length)) return (null, role, w[role.Name.Length..].Trim(' ', ','));
        return (thing, null, w[thing!.Name.Length..].Trim(' ', ','));
    }

    /// <summary>What a step looks at, points at or reaches for: its "target" or its "point".</summary>
    /// <param name="usual">Where on a character, when that is not said.</param>
    private FigureAim? Aim(FigureRole who, SolidStep s, string where, string usual, bool surface = false)
    {
        if (s.Point is { } p)
        {
            if (p.Count is not (2 or 3)) { Wrong($"{where}\"point\" is a place: [x, y, z], or [x, y] on the ground."); return null; }
            V3 at = new(p[0], p[1], p.Count > 2 ? p[2] : Level);
            return new(at, _ => at);
        }
        if (string.IsNullOrWhiteSpace(s.Target)) return null;
        var (thing, role, rest) = Split(s.Target, where);
        if (role is not null)
        {
            if (role == who && rest.Length == 0) { Wrong($"{where}{who.Name} is itself the \"target\": name someone else, a shape, or a part of its body (\"{who.Name} left hand\")."); return null; }
            string on = rest.Length > 0 ? rest : usual;
            if (FigureWords.Unknown(on) is { } odd) { Wrong($"{where}\"{odd}\" is no place on a character: use {SolidStage.Few(FigureWords.Places)}."); return null; }
            return new(FigureWords.Place(Still(role), on)!.Value, t => FigureWords.Place(role.Actor.At(t), on)!.Value, null, role);
        }
        if (thing is null) return null;
        if (rest.Length > 0 && SolidSpots.Unknown(rest) is { } no) { Wrong($"{where}\"{no}\" is no place on a shape: use {SolidStage.Few(SolidSpots.Words)}."); return null; }
        var stands = At(thing);
        V3 own = thing.Spot(rest.Length > 0 ? rest : "middle", _dry ? 0 : _now) ?? V3.Zero;
        if (surface && rest.Length == 0)
        {
            // A hand meets the side that is turned to it.
            V3 eye = Still(who).Shoulder(1).To(Still(who).Shoulder(0), 0.5), way = stands.Of(own) - eye;
            if (Meets(thing, eye, way) is { } far) own = stands.Back.Of(eye + way * far);
        }
        return new(stands.Of(own), t => thing.At(t).Of(own), thing);
    }

    /// <summary>Which way it looks at the end, as a turn (0: to the viewer, 90: to the right); null when nothing is said.</summary>
    private double? Facing(string? view, SolidPlace? facing, V3 here, string where, FigureRole? who = null)
    {
        double? sign = null;
        if (facing?.Numbers is { Count: 1 } one) return one[0];
        if (facing?.Numbers is { } n)
        {
            if (n.Count is 2 or 3) return Yaw(new V3(n[0], n[1], 0) - here with { Z = 0 });
            Wrong($"{where}\"facing\" is \"left\", \"right\", degrees (90 looks to the right), a place [x, y], or a name.");
        }
        if (facing?.Words is { } words)
        {
            string w = words.Trim().ToLowerInvariant();
            if (w is "left" or "right") sign = w == "left" ? -1 : 1;
            else if (w is "front" or "viewer" or "camera") return 0;
            else if (w is "back" or "away") return 180;
            else
            {
                var (thing, role, _) = Split(words, where);
                if (role is not null && role != who) return Yaw((role.Actor.Last.At - here) with { Z = 0 });
                if (thing is not null) return Yaw((At(thing).Of(thing.Spot("middle", 0) ?? V3.Zero) - here) with { Z = 0 });
                return null;
            }
        }
        if (view is null && sign is null) return null;
        return (view?.Trim().ToLowerInvariant() ?? "side") switch { "front" => 0, "back" => 180, "three-quarter" => 45 * (sign ?? 1), _ => 90 * (sign ?? 1) };
    }

    /// <summary>Which hand does it: the one that is named, else the free one that is nearer.</summary>
    private int Side(FigureRole r, string? hand, V3? at)
    {
        if (hand?.Trim().ToLowerInvariant() is "left") return 0;
        if (hand?.Trim().ToLowerInvariant() is "right") return 1;
        double aside = at is { } p ? SolidTurn.About(V3.Up, -r.Actor.Last.Yaw).Of(p - r.Actor.Last.At).X : 0;
        int side = aside > 0.06 * r.Actor.Tall ? 0 : 1;
        return r.Holds[side] is null || r.Holds[1 - side] is not null ? side : 1 - side;
    }

    /// <summary>A hand that holds something does nothing else: then a note says so.</summary>
    private bool Holding(FigureRole r, int side, string where, string what)
    {
        if (r.Holds[side] is not { } h) return false;
        Note($"{where}{r.Name} holds \"{h.Thing.Name}\" in {(h.Grip.Both ? "both hands" : side == 0 ? "the left hand" : "the right hand")} and cannot {what} with it: let it \"put\" that down first{(h.Grip.Both ? "" : ", or give the other \"hand\"")}.");
        return true;
    }

    // ------------------------------------------------------------------ legs

    private void Steps(FigureRole r, FigureLegs legs)
    {
        r.Actor.Legs.Add(legs);
        if (legs.Feet is not null) return;
        if (legs.Does == "jump") { Heard(legs.FootL[0].To, "jump"); Heard(legs.FootL[^1].From, "land"); return; }
        foreach (double at in legs.Falls) Heard(at, "step");
    }

    private double Rises(FigureRole r, double t)
    {
        var here = r.Actor.Last;
        if (here.Seat is null && here.Stance is null) return t;
        // From lying it sits up first.
        if (r.Actor.Falls.LastOrDefault() is { } fall && double.IsPositiveInfinity(fall.Rises)) { fall.Rises = t; t += 0.94 * fall.Up; }
        Steps(r, here.Seat is not null ? r.Actor.Gait.Rise(t, here, null) : here.Stance!.Loose ? r.Actor.Gait.Settles(t, here) : r.Actor.Gait.Stands(t, here, null, null));
        return r.Actor.Legs[^1].End;
    }

    private static readonly IReadOnlyList<string> Sides = new[] { "front", "back", "left", "right" };

    /// <summary>It loses its balance and falls: how, its weight tells.</summary>
    private double Falls(FigureRole r, SolidStep s, double t, string where)
    {
        string way = (s.To?.Words ?? "front").Trim().ToLowerInvariant();
        if (!Sides.Contains(way) || s.To?.Numbers is not null) { Wrong($"{where}\"to\" is the side {r.Name} falls to: front, back, left or right."); return t; }
        t = Rises(r, t);
        for (int a = 0; a < 2; a++) { if (Holding(r, a, where, "fall")) return t; Ends(r, a, t, 0.12); }
        EndsPose(r, t);
        var here = r.Actor.Last;
        V3 to = way switch { "back" => -here.Front, "left" => here.Left, "right" => -here.Left, _ => here.Front };
        var fall = new FigureFall(r.Actor.Gait, Still(r), t, to);
        r.Actor.Falls.Add(fall);
        var gait = r.Actor.Gait;
        double begins = t + FigureFall.In, end = t + fall.Seconds;
        var ends = fall.Sits;
        var feet = Enumerable.Range(0, 2).Select(side => { var (at, yaw) = gait.FootAt(ends, side); return gait.Feet.Standing(at, yaw, 0); }).ToArray();
        FigurePlant[] Stays(int side) => new[] { new FigurePlant(double.NegativeInfinity, double.PositiveInfinity, feet[side].Ankle, feet[side].Yaw) };
        Steps(r, new FigureLegs { Does = "fall", Start = begins, End = end, FootL = Stays(0), FootR = Stays(1), Ends = ends, Feet = _ => (feet[0], feet[1]), Body = u => gait.Rests(ends) with { At = fall.Root(u) } });
        Heard(t + fall.Hits, "hit");
        r.Actor.Reacts.Add((t + 0.03, t + Math.Min(1.3, fall.Seconds), FigureFace.Of(Face.For(Emotion.Surprised)), 0.9));
        r.Busy(end, "legs", "head", FigureRole.Arm(0), FigureRole.Arm(1));
        // What lies there it falls through: it is told.
        var hull = Outlines(r).ToList();
        foreach (double u in new[] { 0.4, 0.7, 1.0 })
        {
            var p = gait.Bones.Place(fall.Pose(t + u * fall.Seconds), gait.Scale);
            if (new[] { FigureBone.Head, FigureBone.Hips, FigureBone.ShinL, FigureBone.HandL, FigureBone.HandR }.Any(b => hull.Any(h => FigureWays.Inside(h, p.Of(b), 0)))) { Note($"{where}{r.Name} falls onto something that stands there, and goes through it: let {r.Name} fall to another side, or farther away."); break; }
        }
        return end;
    }

    private double Turns(FigureRole r, double yaw, double t, double? seconds)
    {
        t = Rises(r, t);
        if (Off(r.Actor.Last.Yaw, yaw) < 3) return t;
        Steps(r, r.Actor.Gait.Turn(t, r.Actor.Last, yaw, seconds));
        return r.Actor.Legs[^1].End;
    }

    /// <summary>It walks or runs to a place, round what stands in between.</summary>
    private double Goes(FigureRole r, V3 to, double? facing, double t, double? seconds, bool run, IReadOnlyList<V3>? through, string where)
    {
        double began = t;
        t = Rises(r, t);
        var gait = r.Actor.Gait;
        var here = r.Actor.Last;
        V3 way = (to - here.At) with { Z = 0 };
        if (way.Length < 0.05 * gait.Legs && through is not { Count: > 0 }) return facing is { } only ? Turns(r, only, t, seconds) : t;
        var places = through?.ToList() ?? FigureWays.Round(here.At, to, Outlines(r), 0.155 * r.Actor.Tall);
        places.Add(to);
        var path = new FigurePath(places.Prepend(here.At).ToList());
        // What lies behind it, it turns to first; the rest it turns while it goes.
        double first = SolidStage.Nearer(here.Yaw, path.Yaw(0)), off = first - here.Yaw;
        if (Math.Abs(off) > 56) { t = Turns(r, first - Math.Sign(off) * 16, t, null); here = r.Actor.Last; }
        double last = path.Yaw(path.Long);
        double? ends = facing, then = null;
        if (facing is { } f && SolidStage.Nearer(0, f - last) is var turn && Math.Abs(turn) > 60) (ends, then) = (last + Math.Sign(turn) * 45, f);
        double? takes = null;
        if (seconds is { } all)
        {
            takes = Math.Max(0.35 * all, all - (t - began) - (then is null ? 0 : 2 * gait.Turning * Math.Ceiling((Off(last, then.Value) - 45) / 58)));
            if (gait.Bones.Beast is not null)
            {
                double fast = path.Long / takes.Value / Math.Sqrt(gait.Scale), most = run ? 3.4 : 1.7;
                if (fast > most) Note($"{where}{r.Name} would {(run ? "run" : "walk")} {Solids.Number(path.Long, 1)} in {Solids.Number(takes.Value, 1)} s, which is too fast for a dog of this size: {(run ? "" : "write \"do\": \"run\", or ")}give it {Solids.Number(Math.Ceiling(10 * path.Long / (0.9 * most * Math.Sqrt(gait.Scale))) / 10, 1)} s.");
                Steps(r, run ? gait.Run(t, here, places, ends, takes) : gait.Walk(t, here, places, ends, takes));
                t = r.Actor.Legs[^1].End;
                return then is { } more ? Turns(r, more, t, null) : t;
            }
            var (n, each) = run ? gait.Runs(path.Long, takes) : gait.Walks(path.Long, takes);
            double length = path.Long / (run ? Math.Max(1, n - 1.2) : n);
            if (!run && (length > 0.60 * gait.Legs || each < 0.33 * gait.Pace)) Note($"{where}{r.Name} would walk {Solids.Number(path.Long, 1)} in {Solids.Number(takes.Value, 1)} s, which is too fast for a walk: write \"do\": \"run\", or give it {Solids.Number(Math.Ceiling(path.Long / (0.62 * gait.Legs / gait.Pace) * 2) / 2, 1)} \"seconds\".");
            if (run && (length > 1.15 * gait.Legs || each < 0.21 * gait.Pace)) Note($"{where}{r.Name} would run {Solids.Number(path.Long, 1)} in {Solids.Number(takes.Value, 1)} s, which is faster than anyone can: give it more \"seconds\".");
        }
        Steps(r, run ? gait.Run(t, here, places, ends, takes) : gait.Walk(t, here, places, ends, takes));
        t = r.Actor.Legs[^1].End;
        return then is { } rest ? Turns(r, rest, t, null) : t;
    }

    /// <summary>The place on the ground it can stand at, so that something is that far in front of it.</summary>
    private V3 Beside(FigureRole r, V3 at, double best, double most, V3 side)
    {
        double tall = r.Actor.Tall, cheapest = double.MaxValue;
        var outlines = Outlines(r).Select(h => FigureWays.Wider(h, 0.085 * tall)).ToList();
        V3 here = r.Actor.Last.At with { Z = 0 }, flat = at with { Z = 0 }, way = (side with { Z = 0 }).Unit, found = flat + way * best;
        if (way.Length < 0.5) way = -V3.Away;
        // The viewer is to see what is done: nobody stands before another one, and rather beside a thing than in front of it.
        double Hides(V3 p, V3 d) => 0.34 * tall * Math.Pow(Math.Max(0, -d.Y), 2) + Roles.Where(x => x != r).Sum(x =>
        {
            V3 apart = (p - x.Actor.Last.At) with { Z = 0 };
            return Math.Max(0, 0.30 * tall - Math.Abs(apart.X)) * 1.1 + Math.Max(0, 0.36 * tall - apart.Length) * 1.6;
        });
        for (int k = 0; k < 24; k++)
        {
            double turned = (k + 1) / 2 * 15 * (k % 2 == 0 ? 1 : -1);
            V3 d = SolidTurn.About(V3.Up, turned).Of(way);
            for (double far = best; far < most + 0.6 * tall; far += 0.015 * tall)
            {
                V3 p = flat + d * far;
                if (outlines.Any(h => FigureWays.Inside(h, p))) continue;
                double cost = (far - best) * (far > most ? 6 : 1.2) + 0.25 * (p - here).Length + Math.Abs(turned) / 180 * 0.35 * tall + Hides(p, d);
                if (cost < cheapest) (cheapest, found) = (cost, p);
                break;
            }
        }
        return found;
    }

    /// <summary>How far in front of the body a hand is at ease at a height, and how far it gets there when the body leans a little.</summary>
    private static (double Best, double Most) Ease(FigureMoment still, double high)
    {
        double arm = still.Arm + still.B.HandLong * still.K * 0.45, tall = still.Actor.Tall, d = high - still.Shoulder(0).Z, at = arm * 0.84, far = arm * 0.98;
        double best = Math.Abs(d) < at ? Math.Sqrt(at * at - d * d) : 0, most = Math.Abs(d) < far ? Math.Sqrt(far * far - d * d) + 0.07 * tall : 0;
        return (Math.Max(0.23 * tall, best), Math.Max(0.31 * tall, most));
    }

    /// <summary>It goes to where its hand gets to a place, and turns to it; when it is near enough, it stays.</summary>
    private double Near(FigureRole r, V3 at, double t, string where, V3? side = null)
    {
        if (r.Actor.Last.Seat is not null) return t;
        var still = Still(r);
        var spot = r.Actor.Last;
        V3 d = (at - spot.At) with { Z = 0 };
        var (best, most) = Ease(still, at.Z);
        double turned = d.Length < 1e-6 ? 0 : Off(spot.Yaw, Yaw(d));
        if (d.Length <= most && d.Length > 0.12 * r.Actor.Tall && turned <= 50) return t;
        if (d.Length <= most && d.Length > 0.20 * r.Actor.Tall) return Turns(r, Yaw(d), t, null);
        V3 goal = Beside(r, at, best, most, side ?? spot.At - at);
        return Goes(r, goal, Yaw((at - goal) with { Z = 0 }), t, null, false, null, where);
    }

    // ------------------------------------------------------------------ arms

    /// <summary>What an arm has been doing until now comes to its end while it begins something else.</summary>
    private static void Ends(FigureRole r, int side, double at, double takes = 0.45)
    {
        foreach (var g in r.Keeps[side]) if (double.IsInfinity(g.To)) (g.To, g.Out) = (at + 0.1, Math.Max(0.3, takes));
        r.Keeps[side].Clear();
    }

    /// <summary>A hand that holds on to something stays there: a pose that has nothing for it does not take it away.</summary>
    private static bool Fast(FigureRole r, int side) => r.Keeps[side].Any(g => g.Does == "hold on" && double.IsInfinity(g.To));

    private static void EndsPose(FigureRole r, double at)
    {
        if (r.Stays is not { } stays) return;
        var (begins, _, sway) = r.Actor.Sways[stays.Sway];
        const double back = 0.5;
        r.Actor.Sways[stays.Sway] = (begins, at + back, t => sway(t) * (1 - FigureFeet.Soft(t - at, back)));
        r.Stays = null;
    }

    private void Gesture(FigureRole r, FigureGesture g, bool keeps = false)
    {
        Ends(r, g.Side, g.From, g.In);
        if (keeps) r.Keeps[g.Side].Add(g);
        r.Actor.Gestures.Add(g);
    }

    /// <summary>It looks at something for a while.</summary>
    private static void Sees(FigureRole r, double at, double until, int matters, Func<double, V3>? place) { if (until > at) r.Sees.Add((at, until, matters, place)); }

    /// <summary>Until when something is held that is held "until" a word.</summary>
    private double? Until(SolidStep s, double t) => s.Until is null ? null : _dry ? double.PositiveInfinity : Characters.EndOf(s.Until, _stage.Input.Words) is { } end ? Math.Max(end, t + 0.4) : null;

    /// <summary>How far a hand stays away from where it is to be: said when that is seen.</summary>
    private void Reached(FigureRole r, int side, double at, string where, string what)
    {
        if (_dry) return;
        r.Actor.Forget();
        double miss = r.Actor.At(at).Missed[side], tall = r.Actor.Tall;
        if (miss > 0.012 * tall) Note($"{where}{r.Name}'s {(side == 0 ? "left" : "right")} hand stays {Solids.Number(miss, 2)} away from {what}: put that nearer or lower{(r.Actor.Last.Seat is null ? "" : $", or let {r.Name} \"stand\" first")}.");
        r.Actor.Forget();
    }
}
