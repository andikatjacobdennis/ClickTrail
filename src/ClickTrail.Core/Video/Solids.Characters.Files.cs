namespace ClickTrail.Core.Video;

/// <summary>Finds the figure a character is: one of our own, or one from a model file with its skeleton and skin.</summary>
internal static class FigureRigs
{
    private static readonly Dictionary<string, Lazy<(SolidFigure? Figure, string? Wrong)>> Known = new(StringComparer.Ordinal);
    private static readonly LinkedList<string> Order = new();

    public static bool Sample(string? rig) => rig is null || rig.Trim().StartsWith("sample:", StringComparison.OrdinalIgnoreCase);

    /// <summary>The figure of a character; null, with what is wrong, when there is none.</summary>
    public static SolidFigure? Of(SolidCharacter c, out string? wrong)
    {
        wrong = null;
        string rig = (c.Rig ?? "sample:grown").Trim();
        if (Sample(rig))
        {
            string name = rig[7..].Trim().ToLowerInvariant(), hair = (c.Hair ?? "").Trim().ToLowerInvariant();
            if (name == "dog") return FigureBeast.Dog;
            if (hair.Length > 0 && !FigureOwn.Hairs.Contains(hair)) { wrong = $"\"hair\" is {string.Join(", ", FigureOwn.Hairs.SkipLast(1))} or {FigureOwn.Hairs[^1]}; \"{c.Hair}\" is none of them."; return null; }
            if (name is "grown" or "kid") return FigureOwn.Of(name == "kid" ? FigureBuild.Kid : FigureBuild.Grown, hair.Length > 0 ? hair : "short");
            wrong = $"\"rig\" is {string.Join(" or ", FigureWords.Rigs.Select(r => $"\"{r}\""))}, or a model with a skeleton (.glb, .gltf); \"{c.Rig}\" is none of them.";
            return null;
        }
        string named = Path.GetFileName(rig);
        if (Path.GetExtension(rig).ToLowerInvariant() is not (".glb" or ".gltf")) { wrong = $"\"{named}\" cannot be a character: a model that brings its skeleton and its skin is a .glb or a .gltf file. (Without a file it is {string.Join(" or ", FigureWords.Rigs.Select(r => $"\"{r}\""))}.)"; return null; }
        if (SolidFiles.Stamp(rig) is not { } stamp) { wrong = $"the model file was not found: {rig}"; return null; }
        string key = $"{Path.GetFullPath(rig)}|{stamp}|{string.Join(",", (c.Joints ?? new()).OrderBy(j => j.Key, StringComparer.Ordinal).Select(j => $"{j.Key}={j.Value}"))}";
        Lazy<(SolidFigure?, string?)> one;
        lock (Known)
            if (!Known.TryGetValue(key, out one!))
            {
                Known[key] = one = new(() => Read(rig, stamp, c.Joints));
                Order.AddLast(key);
                if (Order.Count > 8) { Known.Remove(Order.First!.Value); Order.RemoveFirst(); }
            }
        (var figure, wrong) = one.Value;
        return figure;
    }

    private static readonly string[] Worn = { "shirt", "top", "sweater", "jacket", "coat", "dress", "suit", "outfit", "cloth", "body" };

    private static (SolidFigure?, string?) Read(string path, string stamp, IReadOnlyDictionary<string, string>? joints)
    {
        string name = Path.GetFileName(path);
        if (SolidModels.Open(path, null, out var wrong) is not { } model) return (null, wrong);
        var skins = model.Parts.SelectMany(p => p.Pieces).Select(p => p.Mesh.Skin).OfType<SolidSkin>().ToList();
        if (model.Skeleton is not { } skeleton || skins.Count == 0)
            return (null, $"\"{name}\" has no skeleton, so it cannot be posed. Show it as a shape ({{ \"shape\": \"model\", \"file\": \"{name}\" }}), or save it again with its skeleton and skin.");
        foreach (var (bone, joint) in joints ?? new Dictionary<string, string>())
            if (skeleton.Of(joint) < 0)
            {
                var names = skeleton.Joints.Select(j => j.Name).Where(n => n.Trim().Length > 0).Distinct().ToList();
                return (null, $"\"joints\": \"{name}\" has no joint \"{joint}\" for \"{bone}\"{(UnknownNames.Nearest(joint, names) is { } near ? $" (did you mean \"{near}\"?)" : "")}: it has {string.Join(", ", names.Take(12))}{(names.Count > 12 ? $" and {names.Count - 12} more" : "")}.");
            }
        var found = FigureNames.Find(skeleton, joints, out var why);
        FigureBones bones;
        if (why is null)
        {
            bones = new FigureBones(skeleton, found, (model.Low.Z, model.High.Z));
            bones.Measure(skins);
        }
        else bones = FigureBones.Loose(skeleton, Trunk(skeleton, skins, model.Motions), model.Low, model.High);

        var parts = new List<FigurePart>();
        var colours = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        SolidShape plain = new() { Shape = SolidForm.Model }, painted = new() { Shape = SolidForm.Model, Color = "own" };
        foreach (var part in model.Parts)
            foreach (var piece in part.Pieces)
            {
                string slot = piece.Material.Name.Trim() is { Length: > 0 } own ? own : part.Name;
                var drawn = SolidWholes.PartOf(plain, piece, 1, 1);
                parts.Add(new FigurePart(slot, piece.Mesh, drawn.Material) { Dress = drawn.Dress, Painted = SolidWholes.PartOf(painted, piece, 1, 1).Dress, Even = drawn.Even, Opacity = drawn.Opacity });
                colours.TryAdd(slot, drawn.Color.To);
            }
        string wears = Worn.Select(w => colours.Keys.FirstOrDefault(k => k.Contains(w, StringComparison.OrdinalIgnoreCase))).FirstOrDefault(k => k is not null) ?? parts.MaxBy(p => p.Mesh.Faces.Length)!.Slot;
        return (new SolidFigure
        {
            Key = $"figure {stamp}", Bones = bones, Parts = parts, Motions = model.Motions, Colours = colours, Wears = wears, Own = why is not null, Why = why,
            Faces = FigureFaces.Named(skins.SelectMany(s => s.Shapes).Select(s => s.Name).Distinct()), Notes = model.Notes.Where(n => n != GltfFile.ShapesLeft).ToList(),
        }, null);
    }

    /// <summary>The joint all others that count hang on: what goes along when the whole figure goes.</summary>
    private static int Trunk(SolidSkeleton s, List<SolidSkin> skins, IReadOnlyList<SolidMotion> motions)
    {
        var used = skins.Where(x => x.Bones.Count > 1).SelectMany(x => x.Bones).Distinct().ToList();
        if (used.Count == 0) used = skins.SelectMany(x => x.Bones).Concat(motions.SelectMany(m => m.Tracks).Select(t => t.Joint)).Distinct().ToList();
        List<int> Up(int joint) { var all = new List<int>(); for (int k = joint; k >= 0; k = s.Joints[k].Parent) all.Add(k); return all; }
        var shared = used.Select(Up).Aggregate((a, b) => a.Where(b.Contains).ToList());
        return shared.Count > 0 ? shared[0] : 0;
    }

    /// <summary>How tall it is when no size is given.</summary>
    public static double Usual(SolidFigure f) => f.Bones.Beast is not null ? f.Bones.Tall : f.Bones.Tall is var t && (f.Own ? t is > 0.08 and < 6 : t is > 0.4 and < 2.6) ? t : f.Own ? 1 : 1.7;
}

internal sealed partial class FigureBones
{
    /// <summary>
    /// A skeleton that is not that of a human being, as one that goes about all the same: all its joints go along with its
    /// trunk, and the bones that carry it are only thought of. So it stands, walks, turns and plays its own movements.
    /// </summary>
    public static FigureBones Loose(SolidSkeleton skeleton, int trunk, V3 low, V3 high) => new(skeleton, trunk, low, high);

    /// <summary>The four-legged animal of our own that these bones belong to.</summary>
    public FigureBeast? Beast { get; set; }

    /// <summary>The room of a model that is no person, standing on the ground.</summary>
    public (V3 Low, V3 High)? Box { get; private init; }

    private FigureBones(SolidSkeleton skeleton, int trunk, V3 low, V3 high)
    {
        Skeleton = skeleton;
        _rest = skeleton.Pose();
        Stand = Placing.Moved(new(-(low.X + high.X) / 2, -(low.Y + high.Y) / 2, -low.Z));
        double t = Tall = Math.Max(1e-6, high.Z - low.Z);
        Box = (Stand.Of(low), Stand.Of(high));
        _owner = new int[skeleton.Joints.Count];
        int Add(FigureBone bone, int parent, V3 at, int joint = -1)
        {
            _movers.Add(new Mover(joint, parent, at, SolidTurn.None, parent < 0 ? V3.Zero : at - _movers[parent].Rest, bone));
            return _number[(int)bone] = _movers.Count - 1;
        }
        // Its trunk is where its own joint is; what is thought of hangs on that as in a person of its height.
        V3 on = Stand.Of(_rest[trunk].At);
        V3 P(double x, double y, double z) => new(x * t, y * t, z * t);
        int hips = Add(FigureBone.Hips, -1, on, trunk);
        int spine = ChestAt = Add(FigureBone.Spine, hips, P(0, 0, 0.6));
        Add(FigureBone.Head, Add(FigureBone.Neck, spine, P(0, 0, 0.77)), P(0, 0, 0.82));
        for (int s = 0; s < 2; s++)
        {
            double x = FigurePose.Sign(s);
            Add(FigurePose.On(FigureBone.HandL, s), Add(FigurePose.On(FigureBone.ForearmL, s), Add(FigurePose.On(FigureBone.UpperArmL, s), spine, P(0.096 * x, 0, 0.735)), P(0.096 * x, 0, 0.58)), P(0.096 * x, 0, 0.44));
            Add(FigurePose.On(FigureBone.FootL, s), Add(FigurePose.On(FigureBone.ShinL, s), Add(FigurePose.On(FigureBone.ThighL, s), hips, P(0.05 * x, 0, 0.497)), P(0.05 * x, 0, 0.272)), P(0.05 * x, 0, 0.049));
        }
        (Upper, Fore, Thigh, Shin, HandLong) = (0.155 * t, 0.14 * t, 0.225 * t, 0.223 * t, 0.105 * t);
        _palm = HandLong * 0.42;
        (Crown, Side, HipsHigh) = (0.18 * t, 0.08 * t, -LegAt(0).Z + Leg + 0.049 * t);
        Foot = new(0.049 * t, 0.04 * t, 0.08 * t, 0.1 * t, 0.03 * t);
    }
}

internal sealed partial class FigureFaces
{
    /// <summary>What the shapes of faces are called in files, for what a face does here: each line is tried from the left.</summary>
    private static readonly (string Does, string[] Ways)[] Files =
    {
        ("open", new[] { "jawopen", "mouthopen", "aa", "a", "ah", "openmouth", "open" }), ("wide", new[] { "mouthstretchleft mouthstretchright", "mouthstretchl mouthstretchr", "mouthstretch", "ee", "e", "ih", "i", "eh", "mouthwide", "wide" }),
        ("round", new[] { "mouthpucker", "mouthfunnel", "ou", "u", "oh", "o", "oo", "mouthround", "pucker" }), ("smile", new[] { "mouthsmileleft mouthsmileright", "mouthsmilel mouthsmiler", "mouthsmile", "smile", "happy", "joy", "fun", "mouthup" }),
        ("sad", new[] { "mouthfrownleft mouthfrownright", "mouthfrownl mouthfrownr", "mouthfrown", "frown", "sad", "sorrow", "mouthdown" }), ("press", new[] { "mouthpressleft mouthpressright", "mouthpressl mouthpressr", "pp", "mbp", "mouthclose", "mouthpress" }),
        ("tuck", new[] { "ff", "fv", "mouthrolllower" }), ("tongue", new[] { "tongueout", "th", "dd", "nn", "tongue" }),
        ("blinkL", new[] { "eyeblinkleft", "blinkleft", "blinkl", "eyeclosel", "winkleft", "eyesclosedl", "blink", "eyeclose", "eyesclosed", "eyeblink" }), ("blinkR", new[] { "eyeblinkright", "blinkright", "blinkr", "eyecloser", "winkright", "eyesclosedr", "blink", "eyeclose", "eyesclosed", "eyeblink" }),
        ("wideL", new[] { "eyewideleft", "eyewidel", "eyewide" }), ("wideR", new[] { "eyewideright", "eyewider", "eyewide" }),
        ("browUpL", new[] { "browouterupleft browinnerup", "browouterupl browinnerup", "browupleft", "browupl", "browup", "browsup", "surprised" }), ("browUpR", new[] { "browouterupright browinnerup", "browouterupr browinnerup", "browupright", "browupr", "browup", "browsup", "surprised" }),
        ("browDownL", new[] { "browdownleft", "browdownl", "browdown", "browsdown", "angry" }), ("browDownR", new[] { "browdownright", "browdownr", "browdown", "browsdown", "angry" }),
        ("browSadL", new[] { "browinnerup", "browsad" }), ("browSadR", new[] { "browinnerup", "browsad" }),
    };
    private static readonly string[] Before = { "blendshape", "viseme", "vrcv", "vrc", "fclmth", "fcleye", "fclbrw", "fclall", "expression", "morph", "face", "head", "exp", "bs", "v" };

    /// <summary>The name of a shape without what programs write before it and between its words.</summary>
    private static string Bare(string name)
    {
        string bare = string.Concat(name[(name.LastIndexOfAny(new[] { '.', ':' }) + 1)..].Where(char.IsLetterOrDigit)).ToLowerInvariant();
        foreach (var b in Before) if (bare.Length > b.Length && bare.StartsWith(b, StringComparison.Ordinal)) { bare = bare[b.Length..]; break; }
        return bare;
    }

    /// <summary>A face that is moved by the shapes of a file, as far as their names say what they are.</summary>
    public static FigureFaces Named(IEnumerable<string> shapes)
    {
        var all = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var name in shapes) { string bare = Bare(name); if (!all.TryGetValue(bare, out var same)) all[bare] = same = new(); same.Add(name); }
        var made = new Dictionary<string, IReadOnlyList<(string, double)>>(StringComparer.Ordinal);
        foreach (var (does, ways) in Files)
            foreach (var way in ways)
            {
                var words = way.Split(' ');
                if (!words.All(all.ContainsKey)) continue;
                // A mouth that is made of two halves takes both; an inner brow that both sides share is taken half by each.
                made[does] = words.SelectMany(w => all[w].Select(n => (n, w == "browinnerup" && does.StartsWith("brow", StringComparison.Ordinal) ? 0.5 : 1.0))).ToList();
                break;
            }
        // A shape for both eyes at once is taken half by each of them.
        foreach (var pair in new[] { "blink", "wide", "browUp", "browDown" })
            if (made.TryGetValue(pair + "L", out var l) && made.TryGetValue(pair + "R", out var r) && l.Count == r.Count && l.Zip(r).All(x => x.First.Item1 == x.Second.Item1))
                made[pair + "L"] = made[pair + "R"] = l.Select(x => (x.Item1, 0.5)).ToList();
        return new FigureFaces { Shapes = made };
    }
}
