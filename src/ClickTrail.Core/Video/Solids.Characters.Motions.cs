using System.Globalization;

namespace ClickTrail.Core.Video;

/// <summary>A recorded movement of a body, told by a skeleton of its own. Every figure can take it up.</summary>
internal sealed class FigureMotion
{
    public required string Name { get; init; }
    public required string Key { get; init; }
    public required double Seconds { get; init; }
    /// <summary>The bones of the one it was recorded with.</summary>
    public required FigureBones Bones { get; init; }
    public required SolidMotion Its { get; init; }

    public Placing[] Joints(double t) => Bones.Skeleton.Pose(Its, t);

    /// <summary>How its whole body goes on at once is what counts, not its limbs: it is not that of a human being.</summary>
    public bool Loose { get; init; }

    private double? _ground;

    /// <summary>How the feet are at a moment, on the one who was recorded: how high the lowest point of each is over the ground, as a share of the legs.</summary>
    internal (double L, double R) Feet(double t)
    {
        if (Loose) return (0, 0);
        var feet = new FigureFeet(Bones, 1);
        (double L, double R) At(double u)
        {
            var p = Bones.Read(Joints(Math.Clamp(u, 0, Seconds)), 1);
            var at = Bones.Place(p, 1);
            double Low(int s)
            {
                V3 f = at.TurnOf(FigurePose.On(FigureBone.FootL, s)).Of(-V3.Away);
                double pitch = Math.Asin(Math.Clamp(-f.Z, -1, 1)) * 180 / Math.PI, toes = Math.Clamp(-FigureBones.Bend(p[FigurePose.On(FigureBone.ToesL, s)], V3.Right), 0, 60);
                return at.Of(FigurePose.On(FigureBone.FootL, s)).Z - feet.Under(pitch, toes);
            }
            return (Low(0), Low(1));
        }
        if (_ground is null)
        {
            int many = Math.Clamp((int)(Seconds * 30), 2, 600);
            var all = Enumerable.Range(0, many + 1).Select(k => At(Seconds * k / many)).Select(x => Math.Min(x.L, x.R)).Order().ToList();
            _ground = all[(int)(all.Count * 0.12)];
        }
        var (l, r) = At(t);
        return ((l - _ground.Value) / Bones.Leg, (r - _ground.Value) / Bones.Leg);
    }

    /// <summary>How fast the fastest of hands, feet and head goes at a moment, in lengths of its legs a second.</summary>
    internal double Fast(double t)
    {
        if (Loose) return 0;
        const double e = 0.12;
        double a = Math.Clamp(t - e / 2, 0, Math.Max(0, Seconds - e)), b = Math.Min(Seconds, a + e);
        if (b - a < 1e-3) return 0;
        FigurePlaces p = Bones.Place(Bones.Read(Joints(a), 1), 1), q = Bones.Place(Bones.Read(Joints(b), 1), 1);
        return new[] { FigureBone.HandL, FigureBone.HandR, FigureBone.FootL, FigureBone.FootR, FigureBone.Head, FigureBone.Hips }.Max(x => (p.Of(x) - q.Of(x)).Length) / (b - a) / Bones.Leg;
    }

    private static readonly Dictionary<string, Lazy<(IReadOnlyList<FigureMotion> Motions, string? Wrong)>> Known = new(StringComparer.Ordinal);

    /// <summary>The movements in a file (.bvh, .glb or .gltf); none, and why, when it has none that a person can take up.</summary>
    public static IReadOnlyList<FigureMotion> Of(string path, out string? wrong)
    {
        if (FigureDances.Is(path))
        {
            wrong = null;
            if (FigureDances.Of(path) is { } own) return new[] { own };
            wrong = $"there is no recorded movement \"{path.Trim()}\"{(UnknownNames.Nearest(path.Trim()[7..], FigureDances.Names) is { } near ? $" (did you mean \"sample:{near}\"?)" : "")}: use {string.Join(" or ", FigureDances.Names.Select(n => $"\"sample:{n}\""))}, or a file (.bvh, .glb, .gltf).";
            return Array.Empty<FigureMotion>();
        }
        string name = Path.GetFileName(path), ending = Path.GetExtension(path).ToLowerInvariant();
        if (ending is not (".bvh" or ".glb" or ".gltf")) { wrong = $"\"{name}\" is no file of movements that is read here: use BVH, GLB or GLTF."; return Array.Empty<FigureMotion>(); }
        if (SolidFiles.Stamp(path) is not { } stamp) { wrong = $"the file of movements was not found: {path}"; return Array.Empty<FigureMotion>(); }
        Lazy<(IReadOnlyList<FigureMotion>, string?)> one;
        lock (Known)
        {
            if (Known.Count > 16) Known.Clear();
            if (!Known.TryGetValue(stamp, out one!)) Known[stamp] = one = new(() => ending == ".bvh" ? BvhFile.Read(path, stamp) : Read(path, stamp));
        }
        (var made, wrong) = one.Value;
        return made;
    }

    private static (IReadOnlyList<FigureMotion>, string?) Read(string path, string stamp)
    {
        string name = Path.GetFileName(path);
        if (FigureRigs.Of(new SolidCharacter { Rig = path }, out var wrong) is not { } figure) return (Array.Empty<FigureMotion>(), wrong);
        if (figure.Motions.Count == 0) return (Array.Empty<FigureMotion>(), $"\"{name}\" has no movements in it.");
        if (figure.Own) return (Array.Empty<FigureMotion>(), $"the movements of \"{name}\" are not those of a person: {figure.Why}");
        return (OfFigure(figure), null);
    }

    /// <summary>The movements that came with a figure.</summary>
    public static IReadOnlyList<FigureMotion> OfFigure(SolidFigure f) => f.Motions.Select((m, k) => new FigureMotion { Name = m.Name, Key = $"{f.Key} motion {k}", Seconds = m.Seconds, Bones = f.Bones, Its = m, Loose = f.Own }).ToList();
}

/// <summary>Reads .bvh files: a skeleton, and how its joints are turned in every frame.</summary>
internal static class BvhFile
{
    private sealed class Node { public required string Name; public required int Parent; public V3 Offset; public List<string> Channels = new(); public int First; }

    public static (IReadOnlyList<FigureMotion>, string?) Read(string path, string stamp)
    {
        string name = Path.GetFileName(path);
        try
        {
            if (new FileInfo(path).Length > 200L * 1024 * 1024) throw new SolidModelException("it is larger than 200 MB.");
            return (new[] { Read(File.ReadAllText(path), Path.GetFileNameWithoutExtension(path), $"motion {stamp}") }, null);
        }
        catch (SolidModelException ex) { return (Array.Empty<FigureMotion>(), $"\"{name}\" cannot be played: {ex.Message}"); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return (Array.Empty<FigureMotion>(), $"\"{name}\" cannot be opened: {ex.Message}"); }
        catch (Exception ex) when (ex is FormatException or IndexOutOfRangeException or ArgumentException or OverflowException) { return (Array.Empty<FigureMotion>(), $"\"{name}\" cannot be played: it is damaged ({ex.Message.TrimEnd('.')})."); }
    }

    internal static FigureMotion Read(string text, string name, string key)
    {
        int at = 0;
        string? Next()
        {
            while (at < text.Length && char.IsWhiteSpace(text[at])) at++;
            if (at >= text.Length) return null;
            int from = at;
            while (at < text.Length && !char.IsWhiteSpace(text[at])) at++;
            return text[from..at];
        }
        string Word(string what) => Next() ?? throw new SolidModelException($"it ends in the middle of {what}: it is not complete.");
        double Number(string what) => Word(what) is var w && double.TryParse(w.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && double.IsFinite(v) ? v : throw new SolidModelException($"\"{w}\" is no number in {what}: it is damaged.");
        if (!Word("its beginning").Equals("HIERARCHY", StringComparison.OrdinalIgnoreCase)) throw new SolidModelException("it does not begin with HIERARCHY: it is no BVH file.");

        var nodes = new List<Node>();
        var open = new Stack<int>();
        int channels = 0;
        for (; ; )
        {
            string w = Word("its skeleton");
            switch (w.ToUpperInvariant())
            {
                case "ROOT" or "JOINT":
                {
                    var words = new List<string>();
                    for (string x = Word("its skeleton"); x != "{"; x = Word("its skeleton")) words.Add(x);
                    if (nodes.Count > 2000) throw new SolidModelException("its skeleton has more than 2000 joints.");
                    nodes.Add(new Node { Name = string.Join(' ', words), Parent = open.Count > 0 ? open.Peek() : -1 });
                    open.Push(nodes.Count - 1);
                    continue;
                }
                case "END":
                    Word("its skeleton");
                    if (Word("its skeleton") != "{" || open.Count == 0) throw new SolidModelException("the end of a limb is not written as it should be: it is damaged.");
                    nodes.Add(new Node { Name = nodes[open.Peek()].Name + " end", Parent = open.Peek() });
                    open.Push(nodes.Count - 1);
                    continue;
                case "OFFSET":
                {
                    double x = Number("its skeleton"), y = Number("its skeleton"), z = Number("its skeleton");
                    if (open.Count == 0) throw new SolidModelException("a joint has no name: it is damaged.");
                    nodes[open.Peek()].Offset = new(x, y, z);
                    continue;
                }
                case "CHANNELS":
                {
                    int n = (int)Number("its skeleton");
                    if (open.Count == 0 || n is < 0 or > 12) throw new SolidModelException("a joint is not written as it should be: it is damaged.");
                    var node = nodes[open.Peek()];
                    node.First = channels;
                    for (int k = 0; k < n; k++) node.Channels.Add(Word("its skeleton").ToLowerInvariant());
                    channels += n;
                    continue;
                }
                case "}": if (open.Count == 0) throw new SolidModelException("its skeleton has one bracket too many: it is damaged."); open.Pop(); continue;
                case "MOTION": break;
                default: throw new SolidModelException($"\"{w}\" is not known in its skeleton: it is damaged.");
            }
            break;
        }
        if (nodes.Count == 0 || open.Count > 0) throw new SolidModelException("its skeleton is not complete.");
        Word("its frames");
        int frames = (int)Number("its frames");
        Word("its frames"); Word("its frames");
        double each = Number("its frames");
        if (frames < 1 || !(each > 0)) throw new SolidModelException("it has no frames.");
        if (frames > 400_000) throw new SolidModelException("it has more than 400,000 frames: save a shorter piece of it.");
        var values = new float[(long)frames * channels];
        for (int k = 0; k < values.Length; k++) values[k] = (float)Number("its frames");

        var times = new float[frames];
        for (int k = 0; k < frames; k++) times[k] = (float)(k * each);
        var tracks = new List<SolidMotionTrack>();
        for (int j = 0; j < nodes.Count; j++)
        {
            var node = nodes[j];
            var turns = node.Channels.Select((c, k) => (c, k)).Where(c => c.c.EndsWith("rotation", StringComparison.Ordinal)).ToList();
            var moves = node.Channels.Select((c, k) => (c, k)).Where(c => c.c.EndsWith("position", StringComparison.Ordinal)).ToList();
            if (turns.Count > 0)
            {
                var all = new float[frames * 4];
                for (int f = 0; f < frames; f++)
                {
                    // In the order in which they are written.
                    var q = SolidTurn.None;
                    foreach (var (c, k) in turns) q = q.After(SolidTurn.About(c[0] switch { 'x' => new V3(1, 0, 0), 'y' => new V3(0, 1, 0), _ => new V3(0, 0, 1) }, values[f * channels + node.First + k]));
                    q = q.Unit;
                    (all[f * 4], all[f * 4 + 1], all[f * 4 + 2], all[f * 4 + 3]) = ((float)q.X, (float)q.Y, (float)q.Z, (float)q.W);
                }
                tracks.Add(new SolidMotionTrack { Joint = j, Kind = SolidTrackKind.Turn, Way = SolidTrackWay.Line, Times = times, Values = all });
            }
            if (moves.Count == 0) continue;
            var goes = new float[frames * 3];
            for (int f = 0; f < frames; f++)
            {
                var p = new[] { node.Offset.X, node.Offset.Y, node.Offset.Z };
                // The place of the first joint is given as a whole; other joints that move do so from where they hang.
                foreach (var (c, k) in moves) p[c[0] - 'x'] = values[f * channels + node.First + k];
                (goes[f * 3], goes[f * 3 + 1], goes[f * 3 + 2]) = ((float)p[0], (float)p[1], (float)p[2]);
            }
            tracks.Add(new SolidMotionTrack { Joint = j, Kind = SolidTrackKind.Move, Way = SolidTrackWay.Line, Times = times, Values = goes });
        }
        var skeleton = new SolidSkeleton(nodes.Select(n => new SolidJoint(n.Name, n.Parent, n.Offset, SolidTurn.None, new(1, 1, 1))).ToList());
        var found = FigureNames.Find(skeleton, null, out var why);
        if (why is not null) throw new SolidModelException(why);
        // Which way is up in it: the head is over the hips.
        var rest = skeleton.Pose();
        V3 up = rest[found["head"]].At - (rest[found["thighL"]].At + rest[found["thighR"]].At) / 2;
        skeleton.Root = ModelMaker.Turned(Math.Abs(up.Y) >= Math.Abs(up.Z) ? "y" : "z");
        rest = skeleton.Pose();
        double low = rest.Min(p => p.At.Z), high = rest.Max(p => p.At.Z);
        if (!(high - low > 1e-9)) throw new SolidModelException("its skeleton has no height.");
        var bones = new FigureBones(skeleton, found, (low - 0.012 * (high - low), high + 0.01 * (high - low)));
        return new FigureMotion { Name = name, Key = key, Seconds = (frames - 1) * each, Bones = bones, Its = new SolidMotion(name, (frames - 1) * each, tracks) };
    }
}

/// <summary>
/// A recorded movement as one figure does it, from where it stands: put on its own proportions, cleaned of shaking and jumps,
/// held within what joints can do, and with feet that stay where they stand.
/// </summary>
internal sealed partial class FigureTake
{
    private const double Rate = 60;
    private readonly FigurePose[] _poses;
    private readonly FigureStep[][] _feet;
    private readonly V3[][] _knees;
    private readonly (V3 At, double Yaw)[] _roots;
    private readonly Func<double, double> _source;
    /// <summary>What was in full movement when it was recorded begins and ends softly here: how long that takes, how long it is without that, and how much of it is played.</summary>
    private readonly double _in, _out, _paced, _long;

    /// <summary>The moment of the recording, at its pace, that is shown at a moment.</summary>
    private double Inner(double t)
    {
        t = Math.Clamp(t, 0, Seconds);
        double w = t < _in ? t * t / (2 * _in) : t > Seconds - _out ? _paced - (Seconds - t) * (Seconds - t) / (2 * _out) : t - _in / 2;
        return Math.Clamp(w * _long / _paced, 0, _long);
    }

    private double Outer(double x)
    {
        double w = x * _paced / _long;
        return w < _in / 2 ? Math.Sqrt(2 * _in * Math.Max(0, w)) : w > _paced - _out / 2 ? Seconds - Math.Sqrt(2 * _out * Math.Max(0, _paced - w)) : w + _in / 2;
    }

    /// <summary>When each foot stands: from, until, where, and which way it points.</summary>
    public IReadOnlyList<(double From, double To, V3 At, double Yaw)>[] Stands { get; } = { Array.Empty<(double, double, V3, double)>(), Array.Empty<(double, double, V3, double)>() };
    public double Seconds { get; }
    /// <summary>How far it goes from where it began.</summary>
    public double Far { get; }
    /// <summary>How much longer or shorter its way was made to get to a place (1: as it was recorded).</summary>
    public double Stretched { get; } = 1;
    /// <summary>It went on the spot, and now travels as far as its feet push it.</summary>
    public bool Pushed { get; }
    public FigureMotion Motion { get; }
    /// <summary>Left and right are as they were recorded: then what is no bone goes on with it too.</summary>
    public bool Own { get; }

    private static readonly Dictionary<string, FigureTake> Known = new(StringComparer.Ordinal);

    /// <param name="m">The movement.</param>
    /// <param name="gait">Who does it.</param>
    /// <param name="here">Where it stands before.</param>
    /// <param name="seconds">How long it goes on: longer than it was recorded, it begins again; null: once, as long as it takes.</param>
    /// <param name="pace">How fast it goes (1: as it was recorded).</param>
    /// <param name="to">Where it is to get to.</param>
    /// <param name="mirror">Left and right are swapped.</param>
    /// <param name="on">It comes straight out of another movement, and does not begin softly.</param>
    /// <param name="joins">Another movement takes over at its end, and it does not end softly.</param>
    public static FigureTake Of(FigureMotion m, FigureGait gait, string figure, FigureSpot here, double? seconds = null, double pace = 1, V3? to = null, bool mirror = false, bool on = false, bool joins = false)
    {
        static string Of(V3 v) => FormattableString.Invariant($"{v.X:R},{v.Y:R},{v.Z:R}");
        static string Foot(FigureStep? f) => f is { } s ? $"{Of(s.Ankle)} {s.Yaw:R} {s.Pitch:R} {s.Toes:R}" : "";
        string key = FormattableString.Invariant($"{m.Key}|{figure}|{gait.Scale:R}|{Of(here.At)}|{here.Yaw:R}|{Foot(here.Stance?.L)}|{Foot(here.Stance?.R)}|{seconds:R}|{pace:R}|{(to is { } goal ? Of(goal) : "")}|{mirror}|{on}|{joins}|{gait.Ground(here.At):R}");
        lock (Known) if (Known.TryGetValue(key, out var known)) return known;
        var made = new FigureTake(m, gait, here, seconds, pace, to, mirror, on, joins);
        lock (Known) { if (Known.Count > 24) Known.Clear(); return Known[key] = made; }
    }

    private FigureTake(FigureMotion m, FigureGait gait, FigureSpot here, double? takes, double pace, V3? to, bool mirror, bool on, bool joins)
    {
        Motion = m;
        Own = !mirror;
        var bones = gait.Bones;
        double scale = gait.Scale, legs = bones.Leg * scale, unit = bones.HipsHigh * scale / m.Bones.HipsHigh, whole = Math.Max(1e-3, m.Seconds);

        // ---- the movement as it was recorded, once or several times one after the other
        double seam = Math.Min(0.25, 0.2 * whole), round = whole - seam;
        _source = t => { double u = t * pace; return u <= whole + 1e-6 ? Math.Min(u, whole) : (u - whole) % round + seam; };

        // ---- how much of it: it begins softly when it is recorded in full movement, and ends where both feet are down
        double Slows(double at) => 0.36 * FigureFeet.Soft(m.Fast(_source(at)) * pace - 0.3, 1.0);
        double most = (takes ?? whole / pace) * 0.4;
        _in = on || m.Loose ? 0 : Math.Min(Slows(0), most);
        _out = joins || m.Loose ? 0 : Math.Min(Slows(takes is { } asked ? Math.Max(0.02, asked - _in / 2) : whole / pace), most);
        _paced = takes is { } given ? Math.Max(0.02, given - (_in + _out) / 2) : whole / pace;
        _long = _paced;
        if (_out > 0.03)
        {
            double best = double.MaxValue, near = Math.Min(0.3, 0.2 * _paced);
            for (double x = _paced - near; x <= _paced + (takes is null ? 0 : near) + 1e-9; x += 1 / Rate)
            {
                var (l, r) = m.Feet(_source(x));
                double costs = Math.Max(0, Math.Max(l, r) - 0.004) / 0.02 + 0.6 * Math.Abs(x - _paced) / 0.3;
                if (costs < best) (best, _long) = (costs, x);
            }
            if (takes is null) _paced = _long;
        }
        Seconds = takes ?? _paced + (_in + _out) / 2;
        double seconds = _long;
        int n = Math.Max(2, (int)Math.Ceiling(seconds * Rate - 1e-6) + 1);
        var raw = new FigurePose[n];
        var begins = Read(0);
        for (int k = 0; k < n; k++)
        {
            double u = Math.Min(k / Rate, seconds) * pace;
            int again = u <= whole + 1e-6 ? 0 : (int)((u - whole) / round) + 1;
            raw[k] = Laid(Read(u - again * round), again);
            // Where one round goes over into the next, both are there for a moment.
            double into = u - (whole - seam) - again * round;
            if (into > 1e-6 && seconds * pace > whole + 1e-6) raw[k] = FigurePose.Mixed(raw[k], Laid(Read(u - (again + 1) * round), again + 1), FigureFeet.Soft(into, seam));
        }
        FigurePose Read(double t) => m.Bones.Read(m.Joints(Math.Clamp(t, 0, whole)), unit) is var read && mirror ? read.Mirrored() : read;
        FigurePose Laid(FigurePose p, int again)
        {
            if (again == 0) return p;
            // It begins again where, and turned as, it was when the round before came to its seam.
            var joins = Read(round);
            double turn = Heading(joins) - Heading(begins);
            var by = SolidTurn.About(V3.Up, turn);
            for (int k = 0; k < again; k++) p = Turned(p, by, begins.Hips with { Z = 0 }, joins.Hips with { Z = 0 });
            return p;
        }

        // ---- cleaned
        Steady(raw);
        double[] heads = Unwound(raw.Select(Heading).ToArray());

        if (m.Loose)
        {
            // Only the way it goes on counts: from where it stands, turned as it stands.
            Lay(raw, heads, here, to, raw[0].Hips with { Z = 0 }, raw[^1].Hips with { Z = 0 }, out double much);
            Stretched = much;
            heads = Unwound(raw.Select(Heading).ToArray());
            _poses = raw;
            _roots = raw.Select((p, k) => ((p.Hips with { Z = 0 }) is var at ? at with { Z = gait.Ground(at) } : V3.Zero, heads[k])).ToArray();
            for (int k = 0; k < n; k++) raw[k].Hips = raw[k].Hips with { Z = raw[k].Hips.Z + _roots[k].At.Z };
            _feet = new[] { 0, 1 }.Select(s => _roots.Select(r => { var (p, yaw) = gait.FootAt(new FigureSpot(r.At, r.Yaw), s); return gait.Feet.Standing(p, yaw, 0); }).ToArray()).ToArray();
            _knees = new[] { new V3[n], new V3[n] };
            Far = (_roots[^1].At - _roots[0].At).Length;
            return;
        }

        // ---- where the feet are, and when they stand: that is told from the one who was recorded, made as large as this one; only there do the feet fit the ground
        var theirs = new FigureFeet(m.Bones, unit);
        var walked = Feet(raw, m.Bones, unit);
        double ground = Ground(walked);
        var stands = new[] { Standing(walked[0], ground), Standing(walked[1], ground) };
        double stood = stands.Sum(s => s.Count(x => x)) / (double)n;
        V3 span(FigurePose[] p) => (p[^1].Hips - p[0].Hips) with { Z = 0 };
        if (stood < 0.45 && span(raw).Length < 0.35 * legs && Pushes(walked, ground) is { } push)
        {
            // It walks on the spot: its feet say how far it would get.
            Pushed = true;
            for (int k = 0; k < n; k++) raw[k].Hips += push[k];
            walked = Feet(raw, m.Bones, unit);
            stands = new[] { Standing(walked[0], ground), Standing(walked[1], ground) };
        }
        var foot = Feet(raw, bones, scale);
        V3 Under(int k) => ((foot[0][k].Ankle + foot[1][k].Ankle) / 2) with { Z = 0 };
        V3 first = stands[0][0] || stands[1][0] ? Under(0) : raw[0].Hips with { Z = 0 }, last = stands[0][^1] || stands[1][^1] ? Under(n - 1) : raw[^1].Hips with { Z = 0 };
        Lay(raw, heads, here, to, first, last, out double stretched);
        Stretched = stretched;
        for (int k = 0; k < n; k++) raw[k].Hips = raw[k].Hips with { Z = raw[k].Hips.Z - ground };
        heads = Unwound(raw.Select(Heading).ToArray());
        foot = Feet(raw, bones, scale);

        // ---- each foot stays where it stands; between two stands what it was moved by goes over from one to the next
        // It comes out of standing: flat, where its feet are.
        double Begun(int k) => FigureFeet.Soft(k / Rate, 0.3);
        _feet = new FigureStep[2][];
        for (int s = 0; s < 2; s++)
        {
            for (int k = 0; k < Math.Min(n, Rate / 2); k++) foot[s][k] = foot[s][k] with { Pitch = foot[s][k].Pitch * Begun(k), Toes = foot[s][k].Toes * Begun(k) };
            var goes = new FigureStep[n];
            var found = new List<(double, double, V3, double)>();
            var by = new (V3 Move, double Yaw)?[n];
            for (int k = 0; k < n;)
            {
                if (!stands[s][k]) { k++; continue; }
                int end = k;
                while (end + 1 < n && stands[s][end + 1]) end++;
                double yaw = 0, all = 0;
                V3 at = V3.Zero;
                for (int i = k; i <= end; i++)
                {
                    double w = 1 + Math.Min(i - k, end - i);
                    var f = foot[s][i];
                    yaw += (foot[s][k].Yaw + SolidStage.Nearer(0, f.Yaw - foot[s][k].Yaw)) * w;
                    V3 over = gait.Feet.Standing(V3.Zero, f.Yaw, Tipped(f.Pitch)).Ankle;
                    at += (f.Ankle - over) * w;
                    all += w;
                }
                (at, yaw) = ((at / all) with { Z = 0 }, yaw / all);
                // The first stand is where the foot is already.
                if (k == 0)
                {
                    if (here.Stance is { } own) { var f = s == 0 ? own.L : own.R; (at, yaw) = (f.Ankle with { Z = 0 }, f.Yaw); }
                    else { var (p, y) = gait.FootAt(here, s); (at, yaw) = (p with { Z = 0 }, y); }
                }
                at = at with { Z = gait.Ground(at) };
                for (int i = k; i <= end; i++)
                {
                    goes[i] = gait.Feet.Standing(at, yaw, Tipped(foot[s][i].Pitch));
                    by[i] = (goes[i].Ankle - foot[s][i].Ankle, SolidStage.Nearer(0, goes[i].Yaw - foot[s][i].Yaw));
                }
                found.Add((Outer(k / Rate), Outer(end / Rate), at, yaw));
                k = end + 1;
            }
            Stands[s] = found;
            V3? leaves = null;
            if (by[0] is null)
            {
                var f = here.Stance is { } own ? s == 0 ? own.L : own.R : gait.Feet.Standing(gait.FootAt(here, s).Item1, gait.FootAt(here, s).Item2, 0);
                by[0] = (f.Ankle - foot[s][0].Ankle, SolidStage.Nearer(0, f.Yaw - foot[s][0].Yaw));
                leaves = f.Ankle;
            }
            for (int k = 0; k < n; k++)
            {
                if (by[k] is not null && k > 0 && stands[s][k]) continue;
                int a = k, b = k;
                while (a > 0 && by[a] is null) a--;
                while (b < n && by[b] is null) b++;
                var (m0, y0) = by[a]!.Value;
                var (m1, y1) = b < n ? by[b]!.Value : (m0 with { Z = gait.Ground(foot[s][n - 1].Ankle) }, y0);
                double u = b == a ? 0 : FigureFeet.Soft(k - a, Math.Min(b, n) - a);
                var f = foot[s][k];
                double toes = Math.Clamp(f.Toes, 0, 60);
                V3 at = f.Ankle + m0.To(m1, u);
                // A foot that was in the air when the recording began is lifted from where it stands before it goes on.
                if (leaves is { } first_ && k < 0.22 * Rate) at = first_.To(at, FigureFeet.Soft(k / Rate, 0.22)) with { Z = at.Z };
                double least = gait.Ground(at) + gait.Feet.Under(f.Pitch, toes) + Clear(s, k);
                if (!stands[s][k]) goes[k] = new FigureStep(at with { Z = Math.Max(at.Z, least) }, f.Yaw + y0 + (y1 - y0) * u, f.Pitch, toes);
            }
            // Where a stand begins and ends the toes and the tip go over softly.
            _feet[s] = Unsteady(goes, stands[s]);
        }

        // ---- the hips stay within reach of both feet
        var low = new double[n];
        for (int k = 0; k < n; k++)
            for (int s = 0; s < 2; s++)
            {
                V3 joint = raw[k][FigureBone.Hips].Of(bones.LegAt(s) * scale) + raw[k].Hips, d = _feet[s][k].Ankle - joint;
                // A leg that is all but straight would jerk at its knee with every small move of the hips.
                double far = legs * 0.99, flat = Math.Sqrt(d.X * d.X + d.Y * d.Y), over = -d.Z - Math.Sqrt(Math.Max(0, far * far - Math.Min(flat, far) * Math.Min(flat, far)));
                low[k] = Math.Max(low[k], Math.Min(over, 0.5 * legs));
            }
        low = Smoothed(Enumerable.Range(0, n).Select(k => Enumerable.Range(Math.Max(0, k - 4), Math.Min(n - 1, k + 4) - Math.Max(0, k - 4) + 1).Max(i => low[i])).ToArray(), 2.2);
        for (int k = 0; k < n; k++) raw[k].Hips = raw[k].Hips with { Z = raw[k].Hips.Z - Math.Max(0, low[k]) };

        // ---- elbows, wrists, spine and neck go only as far as they can
        _knees = new[] { new V3[n], new V3[n] };
        for (int k = 0; k < n; k++)
        {
            var p = raw[k];
            Held(p);
            var at = bones.Place(p, scale);
            for (int s = 0; s < 2; s++)
            {
                V3 J(FigureBone b) => at.Of(FigurePose.On(b, s));
                V3 Bow(FigureBone a, FigureBone b, FigureBone c, V3 usual)
                {
                    V3 from = J(a), mid = J(b), to = J(c), d = (to - from).Unit, way = mid - from;
                    way -= d * d.Dot(way);
                    // A straight limb does not say which way it bends: then its first bone does.
                    double sure = FigureFeet.Soft(way.Length - 0.02 * legs, 0.05 * legs);
                    return way.Unit * sure + usual * (1 - sure);
                }
                V3 elbow = Bow(FigureBone.UpperArmL, FigureBone.ForearmL, FigureBone.HandL, at.TurnOf(FigurePose.On(FigureBone.UpperArmL, s)).Of(V3.Away));
                var collar = bones.Has(FigurePose.On(FigureBone.ShoulderL, s)) ? at.TurnOf(FigurePose.On(FigureBone.ShoulderL, s)) : at.ChestTurn;
                FigureReach.Arm(bones, scale, p, s, J(FigureBone.UpperArmL), collar, J(FigureBone.HandL), elbow, at.TurnOf(FigurePose.On(FigureBone.HandL, s)));
                _knees[s][k] = Bow(FigureBone.ThighL, FigureBone.ShinL, FigureBone.FootL, at.TurnOf(FigurePose.On(FigureBone.ThighL, s)).Of(-V3.Away));
            }
        }
        // An ankle bends only so far: then the heel comes off the ground.
        for (int s = 0; s < 2; s++)
        {
            FigureStep Raised(FigureStep f, double more)
            {
                double pitch = Math.Min(f.Pitch + more, 80);
                return more <= 0 ? f : new FigureStep(f.Ankle + gait.Feet.Standing(V3.Zero, f.Yaw, pitch).Ankle - gait.Feet.Standing(V3.Zero, f.Yaw, f.Pitch).Ankle, f.Yaw, pitch, Math.Max(f.Toes, Math.Min(60, pitch)));
            }
            var more = new double[n];
            for (int k = 0; k < n; k++)
            {
                var p = raw[k].Copy();
                V3 joint = p.Hips + p[FigureBone.Hips].Of(bones.LegAt(s) * scale);
                for (int pass = 0; pass < 5; pass++)
                {
                    FigureReach.Leg(bones, scale, p, s, joint, p[FigureBone.Hips], Raised(_feet[s][k], more[k]), _knees[s][k]);
                    double tip = FigureBones.Bend(p[FigurePose.On(FigureBone.FootL, s)], V3.Right);
                    if (tip > -39) break;
                    more[k] += (-38 - tip) * 1.2;
                }
            }
            if (more.All(x => x <= 0)) continue;
            more = Smoothed(Enumerable.Range(0, n).Select(k => { double most = 0; for (int i = Math.Max(0, k - 5); i <= Math.Min(n - 1, k + 5); i++) most = Math.Max(most, more[i]); return most; }).ToArray(), 2.4);
            for (int k = 0; k < n; k++) _feet[s][k] = Raised(_feet[s][k], more[k] * Begun(k));
        }
        _poses = raw;
        // The place that goes along with it on the ground is under its hips, without their swinging.
        double[] xs = Smoothed(raw.Select(p => p.Hips.X).ToArray(), 0.12 * Rate), ys = Smoothed(raw.Select(p => p.Hips.Y).ToArray(), 0.12 * Rate), turns = Smoothed(heads, 0.12 * Rate);
        _roots = Enumerable.Range(0, n).Select(k => (new V3(xs[k], ys[k], 0) is var at ? at with { Z = gait.Ground(at) } : V3.Zero, turns[k])).ToArray();
        Far = ((last - first) * stretched).Length;

        // ================================================================== helps

        double Tipped(double pitch) => Math.Clamp(pitch, -24, 58);

        // What does not stand is off the ground, however little it was lifted when it was recorded: a foot that goes without being lifted would slide.
        double Clear(int s, int k)
        {
            int a = k, b = k;
            while (a > 0 && !stands[s][a]) a--;
            while (b < n && !stands[s][b]) b++;
            return 0.026 * legs * FigureFeet.Soft(Math.Min(k - a, b < n ? b - k : n) / Rate, 0.065);
        }

        FigureStep[][] Feet(FigurePose[] poses, FigureBones on, double size)
        {
            var made = new[] { new FigureStep[n], new FigureStep[n] };
            for (int k = 0; k < n; k++)
            {
                var at = on.Place(poses[k], size);
                for (int s = 0; s < 2; s++)
                {
                    FigureBone b = FigurePose.On(FigureBone.FootL, s);
                    V3 f = at.TurnOf(b).Of(-V3.Away);
                    double yaw = Math.Abs(f.X) + Math.Abs(f.Y) < 0.15 ? heads[k] : Math.Atan2(f.X, -f.Y) * 180 / Math.PI;
                    made[s][k] = new FigureStep(at.Of(b), k == 0 ? yaw : made[s][k - 1].Yaw + SolidStage.Nearer(0, yaw - made[s][k - 1].Yaw), Math.Asin(Math.Clamp(-f.Z, -1, 1)) * 180 / Math.PI, Math.Max(0, -FigureBones.Bend(poses[k][FigurePose.On(FigureBone.ToesL, s)], V3.Right)));
                }
            }
            return made;
        }

        double Lowest(FigureStep f) => f.Ankle.Z - theirs.Under(f.Pitch, Math.Clamp(f.Toes, 0, 60));

        double Ground(FigureStep[][] f)
        {
            var all = Enumerable.Range(0, n).Select(k => Math.Min(Lowest(f[0][k]), Lowest(f[1][k]))).Order().ToList();
            return all[(int)(all.Count * 0.12)];
        }

        // The slower one of heel and ball: a foot that rolls stands on one of them.
        double[] Speeds(FigureStep[] f)
        {
            V3 Heel(FigureStep x) => x.Ankle + x.Turn.Of(new V3(0, m.Bones.Foot.Heel * unit, -theirs.High));
            V3 Ball(FigureStep x) => x.Ankle + x.Turn.Of(new V3(0, -m.Bones.Foot.Ball * unit, -theirs.High));
            var made = new double[n];
            for (int k = 0; k < n; k++)
            {
                int a = Math.Max(0, k - 2), b = Math.Min(n - 1, k + 2);
                double T = (b - a) / Rate;
                made[k] = Math.Min(((Heel(f[b]) - Heel(f[a])) with { Z = 0 }).Length, ((Ball(f[b]) - Ball(f[a])) with { Z = 0 }).Length) / T;
            }
            return made;
        }

        bool[] Standing(FigureStep[] f, double level)
        {
            var speed = Speeds(f);
            var made = new bool[n];
            bool on = false;
            for (int pass = 0; pass < 2; pass++)
                for (int i = 0; i < n; i++)
                {
                    // Slow enough to begin a stand is slower than what ends one; looked at from both ends.
                    int k = pass == 0 ? i : n - 1 - i;
                    if (i == 0) on = false;
                    double high = Lowest(f[k]) - level;
                    on = high < 0.075 * legs && speed[k] < (on ? 0.62 : 0.30) * legs;
                    made[k] |= on;
                }
            // Gaps and stands of a few hundredths are noise.
            void Short(bool what, int least)
            {
                for (int k = 0; k < n;)
                {
                    int end = k;
                    while (end < n && made[end] == made[k]) end++;
                    if (made[k] == what && end - k < least && k > 0 && end < n) for (int i = k; i < end; i++) made[i] = !what;
                    k = end;
                }
            }
            Short(false, 5);
            Short(true, 6);
            // It comes out of standing: a foot that stands within its first moments has stood from the beginning.
            int begins = Array.IndexOf(made, true);
            if (begins is > 0 and < 14 && Enumerable.Range(0, begins).All(k => Lowest(f[k]) - level < 0.06 * legs)) for (int k = 0; k < begins; k++) made[k] = true;
            return made;
        }

        // How far it would get: against the way the foot goes that is on the ground.
        V3[]? Pushes(FigureStep[][] f, double level)
        {
            var made = new V3[n];
            int on = 0;
            var gone = new V3[n];
            for (int k = 1; k < n; k++)
            {
                double a = Lowest(f[0][k]), b = Lowest(f[1][k]);
                int s = a < b ? 0 : 1;
                if (Math.Min(a, b) - level > 0.05 * legs) { gone[k] = gone[k - 1]; continue; }
                on++;
                gone[k] = -((f[s][k].Ankle - f[s][k - 1].Ankle) with { Z = 0 });
            }
            if (on < n / 2) return null;
            double[] x = Smoothed(gone.Select(g => g.X).ToArray(), 5), y = Smoothed(gone.Select(g => g.Y).ToArray(), 5);
            for (int k = 1; k < n; k++) made[k] = made[k - 1] + new V3(x[k], y[k], 0);
            return made[^1].Length > 0.6 * legs ? made : null;
        }

        FigureStep[] Unsteady(FigureStep[] f, bool[] on)
        {
            // Only between stands: what stands stays.
            double[] pitch = Smoothed(f.Select(x => x.Pitch).ToArray(), 1.6), toes = Smoothed(f.Select(x => x.Toes).ToArray(), 1.6);
            for (int k = 0; k < n; k++)
                if (!on[k])
                {
                    V3 at = f[k].Ankle;
                    double least = gait.Ground(at) + gait.Feet.Under(pitch[k], toes[k]) + Clear(on == stands[0] ? 0 : 1, k);
                    f[k] = f[k] with { Pitch = pitch[k], Toes = toes[k], Ankle = at with { Z = Math.Max(at.Z, least) } };
                }
            return f;
        }
    }

    // ------------------------------------------------------------------ helps that need nothing of it

    /// <summary>Which way a body looks, from how its hips are turned.</summary>
    private static double Heading(FigurePose p)
    {
        V3 f = p[FigureBone.Hips].Of(-V3.Away), up = p[FigureBone.Hips].Of(V3.Up);
        // Bent far over, the way its back leans counts too.
        V3 way = (f + up * Math.Max(0, -f.Z)) with { Z = 0 };
        return Math.Atan2(way.X, -way.Y) * 180 / Math.PI;
    }

    private static double[] Unwound(double[] a) { for (int k = 1; k < a.Length; k++) a[k] = a[k - 1] + SolidStage.Nearer(0, a[k] - a[k - 1]); return a; }

    /// <summary>A pose turned about one place on the ground that is moved to another.</summary>
    private static FigurePose Turned(FigurePose p, SolidTurn by, V3 about, V3 to)
    {
        var made = p.Copy();
        made[FigureBone.Hips] = by.After(p[FigureBone.Hips]).Unit;
        made.Hips = to + by.Of(p.Hips - about);
        return made;
    }

    /// <summary>Lays the whole movement so that it begins where the figure stands, turned as it stands; and ends at a place, when one is given.</summary>
    private static void Lay(FigurePose[] all, double[] heads, FigureSpot here, V3? to, V3 first, V3 last, out double much)
    {
        int some = Math.Min(all.Length, 6);
        double turn = here.Yaw - heads.Take(some).Average();
        much = 1;
        V3 go = last - first;
        if (to is { } goal && ((goal - here.At) with { Z = 0 }) is var wanted && go.Length > 0.05 && wanted.Length > 0.02)
        {
            much = wanted.Length / go.Length;
            turn = SolidStage.Nearer(turn, (Math.Atan2(wanted.X, -wanted.Y) - Math.Atan2(go.X, -go.Y)) * 180 / Math.PI);
        }
        var by = SolidTurn.About(V3.Up, turn);
        double k = much;
        V3 at = here.At with { Z = 0 };
        for (int i = 0; i < all.Length; i++)
        {
            V3 p = all[i].Hips, flat = by.Of((p - first) with { Z = 0 });
            all[i][FigureBone.Hips] = by.After(all[i][FigureBone.Hips]).Unit;
            all[i].Hips = at + along(flat) + V3.Up * p.Z;
        }
        V3 along(V3 v)
        {
            if (k == 1) return v;
            // Only the way it goes is made longer or shorter; to the sides it swings as it did.
            V3 d = by.Of(go).Unit;
            return v + d * (d.Dot(v) * (k - 1));
        }
    }

    /// <summary>Takes out single jumps and the shaking of a recording: more, the more it shakes.</summary>
    private static void Steady(FigurePose[] all)
    {
        int n = all.Length;
        if (n < 5) return;
        for (int b = 0; b < FigurePose.Bones; b++)
        {
            var q = all.Select(p => p.Turns[b]).ToArray();
            for (int k = 1; k < n; k++) if (q[k].X * q[k - 1].X + q[k].Y * q[k - 1].Y + q[k].Z * q[k - 1].Z + q[k].W * q[k - 1].W < 0) q[k] = new(-q[k].X, -q[k].Y, -q[k].Z, -q[k].W);
            double Far(SolidTurn x, SolidTurn y) => x.Back.After(y).Degrees;
            // One that is far from both neighbours, which are near each other, was lost for a moment.
            for (int wide = 1; wide <= 3; wide++)
                for (int k = wide; k + wide < n; k++)
                    if (Far(q[k - wide], q[k + wide]) is var near && near < 12 * wide && Math.Min(Far(q[k], q[k - wide]), Far(q[k], q[k + wide])) > near + 14) q[k] = q[k - wide].To(q[k + wide], 0.5);
            double shakes = 0;
            for (int k = 2; k < n; k++) { var mid = q[k - 2].To(q[k], 0.5); shakes += Far(mid, q[k - 1]); }
            shakes /= n - 2;
            double soft = Math.Clamp(shakes * 4, 0.6, 3.6);
            double[] x = Smoothed(q.Select(t => t.X).ToArray(), soft), y = Smoothed(q.Select(t => t.Y).ToArray(), soft), z = Smoothed(q.Select(t => t.Z).ToArray(), soft), w = Smoothed(q.Select(t => t.W).ToArray(), soft);
            for (int k = 0; k < n; k++) all[k].Turns[b] = new SolidTurn(x[k], y[k], z[k], w[k]).Unit;
        }
        double[] Path(Func<V3, double> of)
        {
            var v = all.Select(p => of(p.Hips)).ToArray();
            for (int k = 1; k + 1 < n; k++) if (Math.Abs(v[k] - (v[k - 1] + v[k + 1]) / 2) > 0.05 + 2 * Math.Abs(v[k + 1] - v[k - 1])) v[k] = (v[k - 1] + v[k + 1]) / 2;
            return Smoothed(v, 1.4);
        }
        double[] hx = Path(p => p.X), hy = Path(p => p.Y), hz = Path(p => p.Z);
        for (int k = 0; k < n; k++) all[k].Hips = new(hx[k], hy[k], hz[k]);
        for (int f = 0; f < 10; f++) { var c = Smoothed(all.Select(p => p.Curl[f]).ToArray(), 2); for (int k = 0; k < n; k++) all[k].Curl[f] = c[k]; }
        for (int s = 0; s < 2; s++) { var c = Smoothed(all.Select(p => p.Twist[s]).ToArray(), 1.4); for (int k = 0; k < n; k++) all[k].Twist[s] = c[k]; }
    }

    /// <summary>Each number becomes the middle of those near it; the ends stay where they are.</summary>
    internal static double[] Smoothed(double[] v, double soft)
    {
        int n = v.Length, wide = Math.Min(n - 1, (int)Math.Ceiling(soft * 3));
        if (wide < 1 || soft <= 0.01) return v;
        var share = Enumerable.Range(0, wide + 1).Select(k => Math.Exp(-k * k / (2 * soft * soft))).ToArray();
        var made = new double[n];
        for (int k = 0; k < n; k++)
        {
            // Beyond an end it goes on as it came, turned round: so the ends themselves do not move.
            double sum = 0, all = 0;
            for (int d = -wide; d <= wide; d++)
            {
                int i = k + d;
                double at = i < 0 ? 2 * v[0] - v[Math.Min(n - 1, -i)] : i >= n ? 2 * v[n - 1] - v[Math.Max(0, 2 * (n - 1) - i)] : v[i];
                sum += at * share[Math.Abs(d)];
                all += share[Math.Abs(d)];
            }
            made[k] = sum / all;
        }
        return made;
    }

    /// <summary>The trunk and the neck as far as they go.</summary>
    private static void Held(FigurePose p)
    {
        var (f, a, t) = FigureLimits.Told(p[FigureBone.Spine], FigureBone.Spine);
        if (f is > 80 or < -32 || Math.Abs(a) > 38 || Math.Abs(t) > 48) p[FigureBone.Spine] = FigureLimits.Turned(FigureBone.Spine, Math.Clamp(f, -32, 80), Math.Clamp(a, -38, 38), Math.Clamp(t, -48, 48));
        double neck = p[FigureBone.Neck].After(p[FigureBone.Head]).Degrees;
        if (neck > 86) for (int k = 0; k < 2; k++) { var b = k == 0 ? FigureBone.Neck : FigureBone.Head; p[b] = SolidTurn.None.To(p[b], 86 / neck * 0.98); }
    }

    // ------------------------------------------------------------------ at a moment

    private (int A, int B, double S) At(double t) { double i = Math.Clamp(Inner(t) * Rate, 0, _poses.Length - 1); int a = Math.Min((int)i, _poses.Length - 2); return (a, a + 1, i - a); }

    public FigurePose Pose(double t) { var (a, b, s) = At(t); return FigurePose.Mixed(_poses[a], _poses[b], s); }
    public (FigureStep L, FigureStep R) Feet(double t) { var (a, b, s) = At(t); return (FigureStep.Mixed(_feet[0][a], _feet[0][b], s), FigureStep.Mixed(_feet[1][a], _feet[1][b], s)); }
    public (V3 L, V3 R) Knees(double t) { var (a, b, s) = At(t); return (_knees[0][a].To(_knees[0][b], s), _knees[1][a].To(_knees[1][b], s)); }
    public (V3 At, double Yaw) Root(double t) { var (a, b, s) = At(t); return (_roots[a].At.To(_roots[b].At, s), _roots[a].Yaw + (_roots[b].Yaw - _roots[a].Yaw) * s); }
    /// <summary>The joints of its own skeleton at a moment: what is no bone of a figure goes on with them.</summary>
    public Placing[] Joints(double t) => Motion.Joints(_source(Inner(t)));
    public Dictionary<string, double> Shapes(double t)
    {
        var made = new Dictionary<string, double>(StringComparer.Ordinal);
        double u = _source(Inner(t));
        foreach (var track in Motion.Its.Shapes) foreach (var (name, more) in track.At(u)) made[name] = more;
        return made;
    }
}
