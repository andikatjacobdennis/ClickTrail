using System.Globalization;

namespace ClickTrail.Core.Video;

/// <summary>What a kind of 3D picture (shapes, a surface, a crystal) puts on the stage, and what it does in the steps.</summary>
internal abstract class SolidView
{
    public abstract void Build(SolidStage stage);
    /// <summary>How long what it does in a step takes; 0 when there is nothing for it to do.</summary>
    public virtual double Takes(SolidStage stage, SolidStep step) => 0;
    public virtual void Do(SolidStage stage, SolidStep step, double t, double seconds, Ease ease) { }
    /// <summary>What it adds once every step is known: words that go with a moving part, a scale, a formula.</summary>
    public virtual void Finish(SolidStage stage) { }
}

/// <summary>A label before its place on the sheet is found.</summary>
internal sealed class SolidTag
{
    public required string Name { get; init; }
    public required string Text { get; init; }
    public SolidThing? Thing { get; init; }
    public required Func<double, V3> Place { get; init; }
    public required Func<double, V3> Middle { get; init; }
    public string? Side { get; init; }
    public bool Upon { get; init; }
    public bool Inside { get; init; }
    /// <summary>It belongs to a line from here to there, and stands beside it.</summary>
    public Func<double, (V3 A, V3 B)>? Along { get; init; }
    /// <summary>A name: it stands over the whole of its thing.</summary>
    public bool Over { get; init; }
    public string Ink { get; init; } = "ink";
    public double Size { get; init; } = 30;
    public string Font { get; init; } = "semibold";
    public Func<double, string>? Says { get; init; }
    /// <summary>On a small piece of paper, where what lies behind it is colourful.</summary>
    public bool Paper { get; init; }
    public bool First { get; set; } = true;
    public List<(double At, bool On)> Switches { get; } = new();
    public bool On(double t) { bool on = First; foreach (var (at, now) in Switches) if (at <= t + 1e-9) on = now; return on; }
    public IReadOnlyList<(double From, double To)> Times => Thing is null ? SolidTimes.Of(First, Switches) : SolidTimes.Both(SolidTimes.Of(First, Switches), Thing.Times);
}

/// <summary>A lamp over time.</summary>
internal sealed class SolidLampTrack
{
    public NumberTrack Around { get; } = new(-20);
    public NumberTrack Above { get; } = new(50);
    public NumberTrack Strength { get; } = new(1);
    public NumberTrack Size { get; } = new(1);
    public WordTrack Colour { get; } = new("#FFFFFF");
    /// <summary>
    /// How far the camera has gone round: a lamp goes along with it, as if the things stood on a turning table, so that
    /// they are lit well from every side. One that was put at a place stays there.
    /// </summary>
    public Func<double, double>? Along { get; set; }
    /// <summary>How much of it is seen in shiny things.</summary>
    public double Shine { get; set; } = 1;
    public SolidLamp At(double t, V3 middle) => new(middle + SolidEye.Way(Around.At(t) + (Along?.Invoke(t) ?? 0), Above.At(t)), middle, Colour.At(t), Strength.At(t), Size.At(t), Shine);
}

/// <summary>A 3D scene worked out against its narration: what stands on it, how it moves, where the camera is, and its labels.</summary>
internal sealed class SolidStage
{
    public SolidStage(Solid solid, PlanInput input, double? seconds = null)
    {
        (Solid, Input, Tall) = (solid, input, input.Tall);
        _lasts = Math.Max(seconds ?? 0, input.Words.Count > 0 ? input.Words[^1].End + 1.5 : 0);
        Sheet = Tall ? new FigureSheet(880, 1046) : new FigureSheet(1500, 770);
    }

    public Solid Solid { get; }
    public PlanInput Input { get; }
    public bool Tall { get; }
    public FigureSheet Sheet { get; }
    public List<SolidThing> Things { get; } = new();
    public List<SolidTag> Tags { get; } = new();
    /// <summary>One name for several things ("layer 2", "atoms").</summary>
    public Dictionary<string, List<SolidThing>> Groups { get; } = new(StringComparer.OrdinalIgnoreCase);
    public SolidEye Eye { get; } = new();
    public List<SolidLampTrack> Lamps { get; } = new();
    /// <summary>The names at the edge have their room already: less is left free round it.</summary>
    public bool Slim { get; set; }
    /// <summary>Names that a picture knows itself: the atoms of a molecule.</summary>
    public HashSet<string> Known { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>The room of the words under it.</summary>
    public double NoteRoom => Solid.Steps.Any(s => s.Note is { Length: > 0 }) || _said.Count > 0 ? Tall ? 104 : 66 : 0;
    /// <summary>How the author's numbers become places, when there are axes.</summary>
    public SolidMeasure? Measure { get; set; }
    private V3 At3(IReadOnlyList<double> n) => Measure?.Place(n) ?? new(n[0], n[1], n.Count > 2 ? n[2] : 0);
    /// <summary>What the author wrote that cannot be.</summary>
    public List<string> Wrong { get; } = new();
    public List<string> Notes { get; } = new();
    /// <summary>What is heard: steps, a jump, something that is taken up.</summary>
    public List<(double At, string Sound)> Sounds { get; } = new();
    /// <summary>Room kept free at the edges of the sheet: for a scale, a formula, a note.</summary>
    public double Left { get; set; }
    public double Right { get; set; }
    public double Top { get; set; }
    public double Foot { get; set; }
    /// <summary>The usual view, when the author gives none: from which side, and how high.</summary>
    public (double Around, double Above) View { get; set; } = (28, 20);
    public SolidFloor Floor { get; set; } = SolidFloor.Shadow;
    public double Level { get; set; }
    public double End { get; set; } = 0.8;
    private readonly double _lasts;
    /// <summary>Until when it is looked after: what goes round by itself goes on after the last step.</summary>
    public double Until { get; private set; }
    public IReadOnlyList<double> Times { get; private set; } = Array.Empty<double>();
    public string LabelInk => Solid.Look == SolidLook.Blueprint ? "#FFFFFF" : "ink";
    public string QuietInk => Solid.Look == SolidLook.Blueprint ? "#C9DDF7" : "soft";

    /// <summary>Its edges are a little round, as those of real things are.</summary>
    public bool Soft => Solid.Look is SolidLook.Realistic or SolidLook.Clay;
    public double LinesOf(bool? own) => own ?? Solid.Edges ?? !Soft ? 1 : 0;

    public const double Move = 1.2, CameraMove = 2.0;

    public static string Few(IEnumerable<string> names) { var all = names.Distinct(StringComparer.OrdinalIgnoreCase).ToList(); return string.Join(", ", all.Take(12).Select(n => $"\"{n}\"")) + (all.Count > 12 ? ", …" : ""); }

    /// <summary>The things of a name: one, a group, or all; none (and a problem) when nothing is called so.</summary>
    public IReadOnlyList<SolidThing> Named(string name, string where, bool tags = false)
    {
        if (name.Equals("all", StringComparison.OrdinalIgnoreCase)) return Things.Where(t => t.Quiets && t.Whole is null).ToList();
        var found = Things.Where(t => t.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
        // A shape comes before a part of a model that is called the same.
        if (found.Any(t => t.Whole is null)) found.RemoveAll(t => t.Whole is not null);
        if (found.Count > 0) return found;
        if (Groups.TryGetValue(name.Trim(), out var group)) return group;
        if (tags && Tags.Any(t => t.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase))) return Array.Empty<SolidThing>();
        var known = Things.Select(t => t.Name).Concat(Groups.Keys).Concat(tags ? Tags.Select(t => t.Name) : Array.Empty<string>()).Where(n => n.Length > 0).ToList();
        Wrong.Add($"{where}there is nothing called \"{name}\"{(UnknownNames.Nearest(name, known) is { } near ? $" (did you mean \"{near}\"?)" : known.Count > 0 ? $": use {Few(known)}" : "")}.");
        return Array.Empty<SolidThing>();
    }

    public SolidThing? One(string name, string where) => Named(name, where).FirstOrDefault();

    public IEnumerable<SolidTag> TagsOf(string name) => Tags.Where(t => t.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase) || name.Equals("all", StringComparison.OrdinalIgnoreCase) && t.Thing is null);

    /// <summary>From which side words look: "front right", "top".</summary>
    public static (double Around, double Above)? Side(string words, (double Around, double Above) usual)
    {
        double x = 0, y = 0;
        double? above = null;
        foreach (var w in words.ToLowerInvariant().Split(new[] { ' ', '-', ',' }, StringSplitOptions.RemoveEmptyEntries))
            switch (w)
            {
                case "front": y -= 1; break;
                case "back": case "behind": y += 1; break;
                case "right": x += 1; break;
                case "left": x -= 1; break;
                case "top": case "above": case "high": above = 1; break;
                case "bottom": case "below": case "under": above = -1; break;
                case "low": case "level": above = 0; break;
                case "upper": above = 2; break;
                case "the": case "from": break;
                default: return null;
            }
        bool sided = x != 0 || y != 0;
        double around = !sided ? usual.Around : x == 0 ? y < 0 ? 0 : 180 : y == 0 ? x * 90 : Math.Atan2(x, -y) * 180 / Math.PI;
        return (around, above switch { null => usual.Above, 2 => 42, 1 => sided ? 42 : 88, -1 => sided ? -32 : -80, _ => 5 });
    }

    public static double Nearer(double from, double to) { double d = (to - from) % 360; if (d > 180) d -= 360; if (d < -180) d += 360; return from + d; }

    // ------------------------------------------------------------------ the whole of it

    public FigurePlan Run(SolidView view)
    {
        Floor = Solid.Ground ?? Floor;
        Foot = NoteRoom;
        view.Build(this);
        Lay(view);
        var steps = Solid.Steps;
        // What a step brings in is not there before.
        foreach (var (step, k) in steps.Select((s, k) => (s, k)))
            foreach (var name in step.Show ?? new())
            {
                bool first = !steps.Take(k).Any(p => (p.Show ?? new()).Concat(p.Hide ?? new()).Contains(name, StringComparer.OrdinalIgnoreCase));
                if (!first) continue;
                foreach (var thing in Named(name, $"step {k + 1}: ", tags: true)) if (thing.There) thing.Later();
                foreach (var tag in TagsOf(name)) tag.First = false;
            }
        foreach (var (step, k) in steps.Select((s, k) => (s, k)))
            foreach (var name in step.Build ?? new())
            {
                if (steps.Take(k).Any(p => (p.Show ?? new()).Concat(p.Hide ?? new()).Concat(p.Build ?? new()).Contains(name, StringComparer.OrdinalIgnoreCase))) continue;
                foreach (var thing in Named(name, $"step {k + 1}: ")) if (thing.There && thing.Whole is null) thing.Unbuilt();
            }
        var takes = steps.Select(s => Takes(view, s)).ToList();
        Times = SolidTogether.Times(Input, steps, takes);
        First();
        for (int k = 0; k < steps.Count; k++)
        {
            Do(view, steps[k], k, Times[k], takes[k]);
            End = Math.Max(End, Times[k] + takes[k] + 0.4);
        }
        view.Finish(this);
        bool goes = Eye.Spins || Things.Any(x => x.Spins);
        Until = Math.Min(End + 240, Math.Max(End, !goes ? 0 : _lasts > 0 ? _lasts : End + 10));
        Frame();
        Write();
        return new FigurePlan(Sheet) { Steps = Times, End = End, Notes = Notes, Sounds = Sounds.OrderBy(s => s.At).ToList() };
    }

    private double Takes(SolidView view, SolidStep s)
    {
        double most = view.Takes(this, s);
        if (s.Move is not null || s.Shift is not null || s.Turn is not null || s.Scale is not null || s.Explode is not null || s.Set is not null) most = Math.Max(most, s.Seconds ?? Move);
        if (s.Build is not null) most = Math.Max(most, s.Seconds ?? BuildSeconds);
        if (s.Camera is { } c && (c.From is not null || c.At is not null || c.Lens is not null || c.Circle is not null || c.Rise is not null || c.Push is not null)) most = Math.Max(most, s.Seconds ?? CameraSeconds(c));
        if (s.Show is not null || s.Paint is not null || s.Hide is not null || s.Lit is not null || s.Light is not null || s.Note is not null) most = Math.Max(most, Math.Min(0.8, s.Seconds ?? 0.8));
        if (s.Send is not null) most = Math.Max(most, s.Seconds ?? 1.4);
        return Math.Max(0.5, most);
    }

    /// <summary>A long way round takes longer, so that it never rushes.</summary>
    private static double CameraSeconds(SolidCamera c) => Math.Max(CameraMove, Math.Abs(c.Circle ?? 0) / 45);

    // ------------------------------------------------------------------ the camera and the light at first

    private double _lens;
    private bool _placed;

    private void First()
    {
        var c = Solid.Camera;
        _lens = Math.Clamp(c?.Lens ?? 18, 3, 120);
        Eye.Lens.First = _lens;
        var side = View;
        if (c?.From?.Words is { Length: > 0 } words)
        {
            if (Side(words, View) is { } given) side = given;
            else Wrong.Add($"\"camera\": \"from\" is a place ([4, -6, 3]) or a side: \"front\", \"front right\", \"top\", \"left low\"; \"{words}\" is neither.");
        }
        (Eye.Around.First, Eye.Above.First) = side;
        if (c?.From?.Numbers is { Count: 3 } n) { _placed = true; _eye = At3(n); }
        if (c?.Spin is { } spin && spin != 0) Eye.Spin(0.6, spin);
        if (c?.Blur is { } blur) Eye.Blur.First = Math.Clamp(blur, 0, 1);

        double from = _placed ? SolidEye.Of(_eye, V3.Zero).Around : side.Around;
        if (Solid.Around is { } around)
        {
            if (SolidSurroundings.Of(around, out var wrong) is { } room) Round = new SolidSurround(room, around.Turn ?? 0, Math.Clamp(around.Strength ?? 1, 0, 4));
            else Wrong.Add(wrong!);
        }
        var lights = new List<SolidLight> { Solid.Light ?? new() };
        lights.AddRange(Solid.Lights.Take(3));
        for (int k = 0; k < lights.Count; k++)
        {
            var lamp = new SolidLampTrack();
            // The first from the upper left, a second one from the right.
            (lamp.Around.First, lamp.Above.First) = (from + (k == 0 ? -52 : k == 1 ? 70 : 160), k == 0 ? 50 : 35);
            var l = lights[k];
            if (l.From is not null && LightSide(l.From, from, k == 0 ? "\"light\"" : "a light in \"lights\"") is { } way) (lamp.Around.First, lamp.Above.First) = way;
            lamp.Strength.First = l.Strength ?? (k == 0 ? 1 : 0.4);
            lamp.Size.First = l.Size ?? 1;
            lamp.Colour.First = l.Color ?? "#FFFFFF";
            if (l.From?.Numbers is null) lamp.Along = t => Eye.Side(t) - Eye.Side(0);
            if (k == 0 && Round is { } all && l.From is null)
            {
                // The main light comes from the brightest place of the surroundings, and stays there. What is not in one place lights from all round.
                var (bright, colour, much) = all.Room.Brightest;
                (lamp.Around.First, lamp.Above.First, _) = SolidEye.Of(Placing.Turned(V3.Up, all.Turn).Along(bright), V3.Zero);
                lamp.Above.First = Math.Clamp(lamp.Above.First, 8, 86);
                (lamp.Along, lamp.Shine) = (null, 0.15);
                lamp.Strength.First = l.Strength ?? Math.Clamp(0.25 + 1.1 * much, 0.25, 1.15) * all.Strength;
                lamp.Size.First = l.Size ?? 1 + 2.2 * (1 - much);
                lamp.Colour.First = l.Color ?? colour;
            }
            Lamps.Add(lamp);
        }
    }

    private V3 _eye;

    private (double, double)? LightSide(SolidPlace place, double from, string who)
    {
        if (place.Numbers is { Count: 3 } n) { var (a, b, _) = SolidEye.Of(new(n[0], n[1], n[2]), V3.Zero); return (a, b); }
        if (place.Words is { } words && Side(words, (-52, 50)) is { } side) return (from + side.Around, side.Above == 88 ? 85 : side.Above);
        Wrong.Add($"{who}: \"from\" is a place ([-3, -4, 6]) or a side: \"left top\", \"right\", \"front\".");
        return null;
    }

    // ------------------------------------------------------------------ one step

    private static Placing? Turning(IReadOnlyList<double> by, out V3 about, out double degrees)
    {
        (about, degrees) = (V3.Up, 0);
        if (by.Count == 1) { degrees = by[0]; return null; }
        var axes = Enumerable.Range(0, Math.Min(3, by.Count)).Where(k => by[k] != 0).ToList();
        if (axes.Count == 0) return null;
        if (axes.Count == 1) { (about, degrees) = (V3.Zero.With(axes[0], 1), by[axes[0]]); return null; }
        // Several at once are one turn about a direction in between.
        var r = Turned(by);
        double cos = Math.Clamp((r.A.X + r.B.Y + r.C.Z - 1) / 2, -1, 1);
        degrees = Math.Acos(cos) * 180 / Math.PI;
        about = new V3(r.B.Z - r.C.Y, r.C.X - r.A.Z, r.A.Y - r.B.X);
        if (about.Length < 1e-6) about = new V3(Math.Sqrt(Math.Max(0, (r.A.X + 1) / 2)), Math.Sqrt(Math.Max(0, (r.B.Y + 1) / 2)), Math.Sqrt(Math.Max(0, (r.C.Z + 1) / 2)));
        return r;
    }

    /// <summary>First about x, then y, then z; one number alone is about the upright axis.</summary>
    public static Placing Turned(IReadOnlyList<double> by) =>
        by.Count == 1 ? Placing.Turned(V3.Up, by[0]) : Placing.Turned(V3.Up, by.Count > 2 ? by[2] : 0).After(Placing.Turned(V3.Away, by.Count > 1 ? by[1] : 0)).After(Placing.Turned(V3.Right, by.Count > 0 ? by[0] : 0));

    private double _push = 1;
    private readonly List<(double At, double Seconds, double Push, Ease Ease)> _pushes = new();
    private readonly List<(double At, double Seconds, SolidPlace Place, Ease Ease, string Where)> _looks = new();
    private readonly List<(double At, SolidPlace Place, string Where)> _sharp = new();
    private readonly List<(double At, string Text)> _said = new();

    private void Do(SolidView view, SolidStep s, int k, double t, double takes)
    {
        string where = $"step {k + 1}: ";
        var ease = s.Ease ?? Ease.Smooth;
        double moves = s.Seconds ?? Move;
        // First what the picture itself does: what comes out of that can be lit in the same step.
        view.Do(this, s, t, takes, ease);
        foreach (var name in s.Show ?? new())
        {
            foreach (var thing in Named(name, where, tags: true)) thing.Show(t);
            foreach (var tag in TagsOf(name)) tag.Switches.Add((t + 0.15, true));
        }
        foreach (var name in s.Hide ?? new())
        {
            foreach (var thing in Named(name, where, tags: true)) thing.Hide(t);
            foreach (var tag in TagsOf(name)) tag.Switches.Add((t, false));
        }
        void Each(Dictionary<string, List<double>>? changes, Action<SolidThing, List<double>> one)
        {
            if (changes is null) return;
            foreach (var (name, numbers) in changes) foreach (var thing in Named(name, where)) one(thing, numbers);
        }
        Each(s.Move, (thing, to) =>
        {
            if (to.Count is < 2 or > 3) { Wrong.Add($"{where}\"move\" takes a place: [x, y] on the ground, or [x, y, z]."); return; }
            if (thing.Mapped) { var on = At3(to); to = new() { on.X, on.Y, on.Z }; }
            thing.X.Set(t, to[0], moves, ease);
            thing.Y.Set(t, to[1], moves, ease);
            if (to.Count == 3) thing.Z.Set(t, thing.Stands ? to[2] - Level : to[2], moves, ease);
        });
        Each(s.Shift, (thing, by) =>
        {
            if (thing.Mapped && Measure is { } m) by = by.Select((v, k) => k < 3 ? v * m.K[k] : v).ToList();
            thing.X.Set(t, thing.X.Last + by[0], moves, ease);
            if (by.Count > 1) thing.Y.Set(t, thing.Y.Last + by[1], moves, ease);
            if (by.Count > 2) thing.Z.Set(t, thing.Z.Last + by[2], moves, ease);
        });
        Each(s.Turn, (thing, by) => { Turning(by, out var about, out double degrees); thing.Turn(t, s.Seconds ?? Math.Max(Move, Math.Abs(degrees) / 90), about, degrees, ease); });
        Each(s.Spin, (thing, by) => { Turning(by, out var about, out double degrees); thing.Spin(t, about, degrees); });
        Each(s.Scale, (thing, to) => thing.Size.Set(t, Math.Max(0.001, to[0]), moves, ease));
        Each(s.Explode, (thing, to) =>
        {
            if (thing.Holds is { } whole && whole.Form.Pieces.Count > 1) whole.Apart.Set(t, Math.Clamp(to[0], 0, 5), moves, ease);
            else Wrong.Add($"{where}\"{thing.Name}\" has no parts that could come apart: \"explode\" is for a model with several parts, or for a text.");
        });
        foreach (var name in s.Build ?? new())
            foreach (var thing in Named(name, where))
            {
                if (thing.Whole is { } of) Wrong.Add($"{where}\"{name}\" is a part of \"{of.Name}\": \"build\" builds up all of it: \"{of.Name}\".");
                else thing.Build(t, s.Seconds ?? BuildSeconds, s.Ease ?? Ease.Smooth);
            }
        foreach (var (name, values) in s.Set ?? new())
            foreach (var thing in Named(name, where))
                foreach (var (value, to) in values)
                    if (SetTo(thing, value.Trim(), to, t, moves, ease) is { } odd) Wrong.Add(where + odd);
        foreach (var (name, colour) in s.Paint ?? new())
            foreach (var thing in Named(name, where))
            {
                if (!FigureInks.Has(colour)) { Wrong.Add($"{where}\"{colour}\" is not a colour: write a name (accent, good, bad, c1 to c8) or \"#RRGGBB\"."); break; }
                thing.Colour ??= new WordTrack("own");
                thing.Colour.Set(t, colour, 0.6);
            }
        // Lit for this step only.
        var lit = s.Lit ?? new();
        var those = lit.Where(name => !Known.Contains(name.Trim())).SelectMany(name => Named(name, where, tags: true)).ToHashSet();
        // A model goes with its parts, and each part with its model.
        var wholes = those.Where(x => x.Whole is not null).Select(x => x.Whole!).ToHashSet();
        bool With(SolidThing x) => those.Contains(x) || wholes.Contains(x) || x.Whole is { } whole && those.Contains(whole);
        bool any = those.Count > 0 && Things.Any(x => x.Quiets && !With(x));
        foreach (var thing in Things)
        {
            if (!thing.Quiets && !those.Contains(thing)) continue;
            double light = any && those.Contains(thing) ? 1 : 0, quiet = any && !With(thing) ? 1 : 0;
            if (thing.Lit.Last != light) thing.Lit.Set(t, light, 0.4, Ease.Smooth);
            if (thing.Quiet.Last != quiet) thing.Quiet.Set(t, quiet, 0.4, Ease.Smooth);
        }
        if (s.Camera is { } c) Look(c, s, t, ease, where);
        if (s.Light is { } l && Lamps.Count > 0)
        {
            var lamp = Lamps[0];
            double soft = s.Seconds ?? Move;
            if (l.From is not null && LightSide(l.From, Eye.Around.First, where + "\"light\"") is { } side)
            {
                lamp.Around.Set(t, Nearer(lamp.Around.Last, side.Item1), soft, ease);
                lamp.Above.Set(t, side.Item2, soft, ease);
            }
            if (l.Color is { } colour) { if (FigureInks.Has(colour)) lamp.Colour.Set(t, colour, soft); else Wrong.Add($"{where}\"{colour}\" is not a colour for the light: write a name or \"#RRGGBB\"."); }
            if (l.Strength is { } strong) lamp.Strength.Set(t, Math.Clamp(strong, 0, 4), soft, ease);
            if (l.Size is { } wide) lamp.Size.Set(t, Math.Clamp(wide, 0, 6), soft, ease);
        }
        if (s.Note is { } note) Say(t, note);
    }

    private const double BuildSeconds = 2.6;

    /// <summary>What is all round, when the scene names it.</summary>
    public SolidSurround? Round { get; private set; }

    /// <summary>A setting of a thing's surface goes to another value; says what is wrong when it cannot.</summary>
    private static string? SetTo(SolidThing thing, string name, SolidPlace to, double t, double seconds, Ease ease)
    {
        var dresses = thing.Local(t).Parts.Select(p => p.Dress).ToList();
        if (name.ToLowerInvariant() is "glow" or "ripples")
        {
            double most = name.Equals("glow", StringComparison.OrdinalIgnoreCase) ? 5 : 1;
            if (to.Numbers is not { Count: 1 } one || one[0] < 0 || one[0] > most) return $"\"{name.ToLowerInvariant()}\" goes from 0 to {Solids.Number(most)}.";
            Track(name, () => new[] { dresses.Select(d => d is null ? 0 : most > 1 ? d.GlowStrength : d.Ripples).DefaultIfEmpty(0).Max() }).Numbers[0].Set(t, one[0], seconds, ease);
            return null;
        }
        if (dresses.Select(d => d?.Own).FirstOrDefault(o => o is not null) is not { } own) return $"\"{thing.Name}\" has no setting \"{name}\" that can move: it is \"glow\" or \"ripples\", or a value of its \"shader\".";
        if (own.Shader.Problem(name, to) is { } wrong) return wrong;
        var value = own.Shader.Value(name)!;
        var now = own.Values[own.Shader.Values.ToList().IndexOf(value)];
        if (to.Words is { } colour)
        {
            var set = Track(value.Name, () => now.Numbers.ToArray());
            if (set.Colour is null) thing.Sets[value.Name] = set = (set.Numbers, new WordTrack(now.To ?? Hex(now.Numbers)));
            set.Colour!.Set(t, colour, seconds);
            return null;
        }
        var numbers = Track(value.Name, () => now.Numbers.ToArray()).Numbers;
        var goal = ShaderFile.Numbers(value, to);
        for (int k = 0; k < numbers.Length; k++) numbers[k].Set(t, goal[k], seconds, ease);
        return null;

        (NumberTrack[] Numbers, WordTrack? Colour) Track(string called, Func<double[]> first)
        {
            if (!thing.Sets.TryGetValue(called, out var set)) thing.Sets[called] = set = (first().Select(v => new NumberTrack(v)).ToArray(), null);
            return set;
        }
        static string Hex(IReadOnlyList<double> n) { static int B(double v) => (int)Math.Round(Math.Clamp(v, 0, 1) * 255); return n.Count < 3 ? "#FFFFFF" : $"#{B(n[0]):X2}{B(n[1]):X2}{B(n[2]):X2}"; }
    }

    /// <summary>Words under the picture, from then on.</summary>
    public void Say(double t, string text)
    {
        if (_said.Count > 0 && _said[^1].At == t) return;
        if (NoteRoom == 0) Foot += Tall ? 104 : 66;
        _said.Add((t, text));
    }

    private void Look(SolidCamera c, SolidStep s, double t, Ease ease, string where)
    {
        double takes = s.Seconds ?? CameraSeconds(c);
        if (c.From?.Words is { Length: > 0 } words)
        {
            if (Side(words, View) is { } side)
            {
                Eye.Around.Set(t, Nearer(Eye.Around.Last, side.Around), takes, ease);
                Eye.Above.Set(t, side.Above, takes, ease);
            }
            else Wrong.Add($"{where}\"from\" is a place ([4, -6, 3]) or a side: \"front right\", \"top\"; \"{words}\" is neither.");
        }
        if (c.Circle is { } round) Eye.Around.Set(t, Eye.Around.Last + round, takes, ease);
        if (c.Rise is { } up) Eye.Above.Set(t, Math.Clamp(Eye.Above.Last + up, -88, 88), takes, ease);
        if (c.Lens is { } lens) Eye.Lens.Set(t, Math.Clamp(lens, 3, 120), takes, ease);
        if (c.Blur is { } blur) Eye.Blur.Set(t, Math.Clamp(blur, 0, 1), takes, ease);
        if (c.Spin is { } spin) Eye.Spin(t, spin);
        if (c.At is not null) _looks.Add((t, takes, c.At, ease, where));
        if (c.Focus is not null) _sharp.Add((t, c.Focus, where));
        if (c.From?.Numbers is { Count: 3 } n) _stands.Add((t, takes, At3(n), ease));
        if (c.Push is { } push) _pushes.Add((t, takes, _push = Math.Clamp(push, 0.2, 12), ease));
    }

    private readonly List<(double At, double Seconds, V3 Eye, Ease Ease)> _stands = new();

    // ------------------------------------------------------------------ the picture: everything in it, all the time

    /// <summary>The middle of everything.</summary>
    public V3 Middle => _room.Middle;
    public double Wide => _room.Reach;
    private (V3 Middle, double Reach) _room = (V3.Zero, 1);
    private double _aspect;

    private Func<double, V3>? PlaceOf(SolidPlace place, string where)
    {
        if (place.Numbers is { Count: 3 } n) { V3 at = At3(n); return _ => at; }
        if (place.Words is { Length: > 0 } name && Named(name, where) is { Count: > 0 } things) return t => things.Aggregate(V3.Zero, (sum, x) => sum + MiddleOf(x, t)) / things.Count;
        if (place.Words is null or "") Wrong.Add($"{where}write a place as [x, y, z], or the name of a shape.");
        return null;
    }

    public static V3 MiddleOf(SolidThing thing, double t) => thing.At(t).Of(thing.Spot("middle", t) ?? V3.Zero);

    private void Frame()
    {
        _aspect = Sheet.Width / Sheet.Height;
        var ways = Hulls.Ways;
        // The points that ever stick out furthest, and the same for each moment.
        var most = new (double Far, V3 At)[ways.Length];
        Array.Fill(most, (double.NegativeInfinity, V3.Zero));
        var moments = new List<double>();
        double each = Math.Max(0.25, Until / 240);
        for (double t = 0; t < Until; t += each) moments.Add(t);
        moments.Add(Until);
        var seen = new List<(double T, List<V3> Points)>();
        var still = Things.Where(x => x.Counts && x.Still && x.Times.Count > 0).SelectMany(x => x.Room(End)).ToList();
        void Count(IEnumerable<V3> points) { foreach (var p in points) for (int k = 0; k < ways.Length; k++) if (p.Dot(ways[k]) is var far && far > most[k].Far) most[k] = (far, p); }
        Count(still);
        var alive = Things.Where(x => x.Counts && !x.Still).ToList();
        foreach (double t in moments)
        {
            var points = alive.Where(x => x.On(t)).SelectMany(x => x.Room(t)).ToList();
            Count(points);
            seen.Add((t, points));
        }
        var all = most.Where(m => m.Far > double.NegativeInfinity).Select(m => m.At).Distinct().ToList();
        if (all.Count == 0) all.Add(V3.Zero);
        if (all.Count == 1) all.Add(all[0] + V3.Up * 0.5);
        _room = Solids.Ball(all);
        bool aside = Marked.Any(m => m.Side is not "near" && !(m.Side is null && m.Text.Length <= 5) && !m.Upon);
        double near = Slim ? 14 : Marked.Any(m => !m.Upon) ? Tall ? 54 : 46 : 26, w = Sheet.Width, h = Sheet.Height;
        double left = Left + (aside && !Tall ? SolidLabelling.ColumnWidth(false) + 62 : near + 24), right = Right + (aside && !Tall ? SolidLabelling.ColumnWidth(false) + 62 : near + 24);
        double top = Top + (aside && Tall ? 104 : near), bottom = Foot + (aside && Tall ? 104 : near);
        var room = (left / w, top / h, 1 - right / w, 1 - bottom / h);

        var c = Solid.Camera;
        double lens = _lens;
        V3 target;
        double far;
        if (_placed)
        {
            target = c?.At is { } at && PlaceOf(at, "\"camera\": ") is { } place ? place(0) : _room.Middle;
            (Eye.Around.First, Eye.Above.First, far) = SolidEye.Of(_eye, target);
        }
        else
        {
            (target, far) = SolidEye.Fit(all, Eye.Around.First, Eye.Above.First, lens, _aspect, room);
            if (c?.At is { } at && PlaceOf(at, "\"camera\": ") is { } place) { target = place(0); far = SolidEye.Far_(all, target, Eye.Around.First, Eye.Above.First, lens, _aspect, room); }
            // From every side it ever looks from, as long as it is not to come nearer.
            (Eye.X.First, Eye.Y.First, Eye.Z.First) = (target.X, target.Y, target.Z);
            double ends = _looks.Concat(_pushes.Select(p => (p.At, p.Seconds, new SolidPlace(), p.Ease, ""))).Select(l => l.At).DefaultIfEmpty(double.PositiveInfinity).Min();
            var stillHull = Hull(still);
            foreach (var (t, points) in seen)
            {
                if (t > ends + 1e-9) break;
                var hull = stillHull.Concat(points).ToList();
                if (hull.Count > 0) far = Math.Max(far, SolidEye.Far_(hull, target, Eye.Side(t), Eye.Above.At(t), Eye.Lens.At(t), _aspect, room));
            }
        }
        (Eye.X.First, Eye.Y.First, Eye.Z.First, Eye.Far.First) = (target.X, target.Y, target.Z, far);
        foreach (var (at, seconds, place, ease, where) in _looks)
            if (PlaceOf(place, where) is { } to)
            {
                var p = to(at + seconds);
                Eye.X.Set(at, p.X, seconds, ease);
                Eye.Y.Set(at, p.Y, seconds, ease);
                Eye.Z.Set(at, p.Z, seconds, ease);
            }
        foreach (var (at, seconds, stand, ease) in _stands)
        {
            var (around, above, away) = SolidEye.Of(stand, new(Eye.X.Last, Eye.Y.Last, Eye.Z.Last));
            Eye.Around.Set(at, Nearer(Eye.Around.Last, around), seconds, ease);
            Eye.Above.Set(at, above, seconds, ease);
            Eye.Far.Set(at, away, seconds, ease);
        }
        foreach (var (at, seconds, push, ease) in _pushes) Eye.Far.Set(at, far / push, seconds, ease);
        void Sharp(double at, SolidPlace place, string where)
        {
            if (place.Numbers is { Count: 1 } one) { double away = one[0]; Eye.Focus.Add((at, t => Eye.At(t, false).Eye + Eye.At(t, false).Forward * away)); }
            else if (PlaceOf(place, where) is { } on) Eye.Focus.Add((at, on));
        }
        if (c?.Focus is { } first) Sharp(double.NegativeInfinity, first, "\"camera\": ");
        foreach (var (at, place, where) in _sharp) Sharp(at, place, where);
    }

    private static List<V3> Hull(List<V3> points)
    {
        if (points.Count < 80) return points;
        return Hulls.Ways.Select(w => points.MaxBy(p => p.Dot(w))).Distinct().ToList();
    }

    private IReadOnlyList<SolidMark> Marked => _marks ??= Tags.Select(g => new SolidMark
    {
        Name = g.Name, Text = g.Text, Place = g.Place, Middle = g.Middle, Side = g.Side, Upon = g.Upon, Inside = g.Inside, Paper = g.Paper, Ink = g.Ink, Size = g.Size, Font = g.Font, Says = g.Says, Shown = g.Times, Over = g.Over, Along = g.Along,
        Body = g.Thing is { } thing && !g.Inside ? t => thing.Room(t).ToList() : null,
    }).Where(m => m.Shown.Count > 0 && m.Text.Length > 0).ToList();
    private IReadOnlyList<SolidMark>? _marks;

    // ------------------------------------------------------------------ the figures

    private void Write()
    {
        var ground = Floor == SolidFloor.None ? null : new SolidGround(Level, new V3(_room.Middle.X, _room.Middle.Y, Level), _room.Reach * (Floor == SolidFloor.Grid ? 3.2 : 2.9), 1,
            Floor == SolidFloor.Mirror ? 0.42 : 0, Floor == SolidFloor.Grid ? Plots.Nice(_room.Reach / 2.5) : 0);
        // Shadows fall on the ground a little outside of the shapes too.
        var room = (_room.Middle, Math.Max(1e-3, _room.Reach * 1.06));
        IReadOnlyList<SolidPart> Parts(double t) { var parts = new List<SolidPart>(); var lines = new List<SolidLine>(); foreach (var x in Things) x.Stand(t, parts, lines); return parts; }
        const double open = 1 / 120.0;
        var world = new SolidWorld(t =>
        {
            var parts = new List<SolidPart>();
            var lines = new List<SolidLine>();
            foreach (var x in Things) x.Add(t, parts, lines);
            var camera = CameraAt(t);
            SolidCameraNow a = CameraAt(t - open), b = CameraAt(t + open);
            // A camera that moves quickly blurs what it sees a little, as a real one does.
            double moved = Math.Abs(a.See(camera.Target, _aspect).X - b.See(camera.Target, _aspect).X) * 1600 + (b.Eye - a.Eye).Length / Math.Max(0.01, camera.Focus) * 1600;
            return new SolidFrame
            {
                Look = Solid.Look, Camera = camera, Shutter = moved > 3 ? (a, b) : null, Lamps = Lamps.Select(l => l.At(t, _room.Middle)).ToList(),
                Ground = ground, Parts = parts, Lines = lines, Room = room, Around = Round, Glow = Solid.Glow ?? (parts.Any(p => p.Dress is { } d && (d.GlowStrength > 0 || d.GlowPicture is not null || d.Scan is not null)) ? 1 : 0),
            };
        });
        if (Solid.Look == SolidLook.Blueprint)
        {
            var paper = Sheet.Box(Sheet.Width / 2, Sheet.Height / 2, Sheet.Width, Sheet.Height, "", "#1B4B8A", "none");
            (paper.Layer, paper.Corner, paper.Name) = (-3, 18, "paper");
        }
        var space = Sheet.Space(Sheet.Width / 2, Sheet.Height / 2, Sheet.Width, Sheet.Height, world);
        space.Name = "space";
        IReadOnlyList<SolidLine> Lines(double t) { var parts = new List<SolidPart>(); var lines = new List<SolidLine>(); foreach (var x in Things) x.Stand(t, parts, lines); lines.AddRange(parts.Where(p => p.Lines > 0.05 && p.Mesh.Edges.Count < 200).SelectMany(p => p.Mesh.Edges.Where(e => !e.Guide).Select(e => new SolidLine(e.Points.Select(p.At.Of).ToList(), "ink") { Closed = e.Closed }))); return lines; }
        var labels = new SolidLabelling(Sheet, CameraAt, Parts, Until, Tall, Foot) { Lines = Lines };
        labels.Lay(Marked);
        Notes.AddRange(labels.Notes);
        if (_said.Count > 0)
        {
            var note = Sheet.Label(Sheet.Width / 2, Sheet.Height - NoteRoom / 2 - 2, Sheet.Width - 60, "", 31, QuietInk, "center", "regular", Tall ? 2 : 1);
            (note.Name, note.Layer) = ("note", 7);
            // A camera that comes near may bring things under it: then it stands on a piece of paper.
            if (_pushes.Any(p => p.Push > 1)) (note.Shape, note.Fill, note.Pad) = ("snug", Solid.Look == SolidLook.Blueprint ? "#1B4B8A" : "back", 16);
            foreach (var (at, text) in _said) note.Say(at, text);
        }
    }

    public SolidCameraNow CameraAt(double t)
    {
        var now = Eye.At(t);
        return now with { Blur = now.Blur * _room.Reach * 0.11 };
    }

    // ------------------------------------------------------------------ labels and links as they are written

    private void Lay(SolidView view)
    {
        _ = view;
        foreach (var (label, k) in Solid.Labels.Select((l, k) => (l, k)))
        {
            string where = $"label {k + 1}{(label.Text is { Length: > 0 } text ? $" (\"{text}\")" : "")}: ";
            string ink = label.Color ?? LabelInk;
            if (label.On?.Numbers is { Count: 2 or 3 } n)
            {
                if (n.Count == 2 && Measure?.Place(n) is null) { Wrong.Add($"{where}\"on\" is a place, [x, y, z], or the name of a shape; [x, y] is enough only on a surface, where it has a height."); continue; }
                V3 at = At3(n);
                Tags.Add(new SolidTag { Name = label.Name ?? label.Text ?? "", Text = label.Text ?? "", Place = _ => at, Middle = _ => _room.Middle, Side = label.Side, Ink = ink });
                continue;
            }
            var thing = label.On?.Words is { Length: > 0 } on ? One(on, where) : Things.FirstOrDefault(x => x.Quiets);
            if (thing is null) continue;
            if (label.Of is { Length: > 0 } of)
            {
                if (Measures.TryGetValue(thing, out var shape) && SolidMeasures.Of(shape, of) is { } measured)
                {
                    string words = label.Text ?? $"{of.ToLowerInvariant()} {Solids.Number(measured.Long, 2)}";
                    // A round shape looks the same from all sides: the lines that measure it stay at the side of the picture, where they are seen best.
                    bool round = shape.Shape is SolidForm.Cylinder or SolidForm.Disk or SolidForm.Cone or SolidForm.Tube or SolidForm.Sphere or SolidForm.HalfBall or SolidForm.Torus, within = measured.Lines[0].Hidden;
                    Placing Goes(double t)
                    {
                        var at = thing.At(t);
                        double side = Eye.Side(t) * Math.PI / 180;
                        V3 right = new(Math.Cos(side), Math.Sin(side), 0);
                        return Placing.Turned(V3.Up, Math.Atan2(right.Dot(at.B.Unit), right.Dot(at.A.Unit)) * 180 / Math.PI - (within ? 14 : 0));
                    }
                    Placing Where(double t) => round ? thing.At(t).After(Goes(t)) : thing.At(t);
                    var tag = new SolidTag { Name = label.Name ?? words, Text = words, Thing = thing, Place = t => Where(t).Of(measured.At), Middle = t => measured.Away is { } away ? Where(t).Of(measured.At - away) : thing.At(t).At, Side = label.Side ?? (words.Length <= 5 || !measured.Lines[0].Hidden ? "near" : null), Ink = ink, Inside = true, Along = t => { var at = Where(t); return (at.Of(measured.Lines[0].Points[0]), at.Of(measured.Lines[0].Points[^1])); } };
                    Tags.Add(tag);
                    foreach (var line in measured.Lines) thing.Extras.Add((line with { Color = label.Color ?? LabelInk }, t => SolidTimes.Seen(tag.Times, t), round ? Goes : null));
                }
                else Wrong.Add($"{where}a {(Measures.TryGetValue(thing, out var known) ? SolidForms.Called(known.Shape) : "part like this")} has no \"{of}\" to measure{(known is not null ? $": use {Few(SolidMeasures.Names(known))}" : "")}.");
                continue;
            }
            string place = label.Place ?? "top";
            if ((thing.NoPlace is { } own ? own(place) : SolidSpots.Unknown(place)) is { } odd) { Wrong.Add($"{where}\"{odd}\" is no place on {(thing.NoPlace is null ? "a shape" : "a character")}: use {Few(thing.NoPlace is null ? SolidSpots.Words : FigureWords.Places)}."); continue; }
            Tags.Add(new SolidTag
            {
                Name = label.Name ?? label.Text ?? "", Text = label.Text ?? "", Thing = thing, Ink = ink, Side = label.Side, Inside = place.Contains("middle", StringComparison.OrdinalIgnoreCase),
                Place = t => thing.At(t).Of(thing.Spot(place, t) ?? V3.Zero), Middle = t => thing.At(t).At,
            });
        }
    }

    /// <summary>The shapes behind the things, for lines that measure them.</summary>
    public Dictionary<SolidThing, SolidShape> Measures { get; } = new();
}
