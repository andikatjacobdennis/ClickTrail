using System.IO.Compression;
using System.Xml.Linq;

namespace ClickTrail.Core.Video;

/// <summary>A stage scene: drawn characters on a backdrop, directed in time with the words.</summary>
public sealed class Stage
{
    /// <summary>"sample:room" (the default), "sample:park", "sample:plain", or a picture.</summary>
    public string? Backdrop { get; set; }
    /// <summary>Where the characters' feet stand, as a share of the frame's height from the top.</summary>
    public double Floor { get; set; } = 0.9;
    /// <summary>The characters, by name.</summary>
    public Dictionary<string, StageCharacter> Characters { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Things that are held, picked up and passed, by name.</summary>
    public Dictionary<string, StageProp>? Props { get; set; }
    /// <summary>What the characters do, in order.</summary>
    public List<StageStep> Steps { get; set; } = new();
    /// <summary>Small hand movements land on the stressed words of whoever is speaking, when its hands are free.</summary>
    public bool Gestures { get; set; } = true;
    /// <summary>Footsteps, jumps, landings, claps and things picked up are heard.</summary>
    public bool Sounds { get; set; } = true;
}

/// <summary>A drawn character: one of ClickTrail's own, or the author's art in parts.</summary>
public sealed class StageCharacter
{
    /// <summary>"sample:kid" (the default), "sample:grown", or the caricatures "sample:pal" and "sample:boss".</summary>
    public string? Rig { get; set; }
    /// <summary>The author's layered picture (.ora): each layer a part, named as the part.</summary>
    public string? Art { get; set; }
    /// <summary>The author's parts: pictures joined at their pivots.</summary>
    public List<StagePart>? Parts { get; set; }
    /// <summary>The author's art: where the soles of the feet are, and the top of the head (y in the art's pixels).</summary>
    public double? Ground { get; set; }
    public double? Top { get; set; }
    /// <summary>The author's mouth pictures by shape (rest, mbp, a, e, o, u, fv, l), drawn on the head at <see cref="Mouth"/>.</summary>
    public Dictionary<string, string>? Mouths { get; set; }
    public List<double>? Mouth { get; set; }
    /// <summary>Where it stands, as a share of the frame's width.</summary>
    public double X { get; set; } = 0.5;
    /// <summary>How tall it is, as a share of the frame's height.</summary>
    public double Size { get; set; } = 0.56;
    /// <summary>"front" (the default), "three-quarter", "side" or "back".</summary>
    public string? View { get; set; }
    /// <summary>It faces left (seen from the side or three-quarter).</summary>
    public bool Left { get; set; }
    /// <summary>"left" or "right" at the start, said as a turn step says it ("left": true says the same).</summary>
    public string? Facing { get; set; }
    internal bool FacesLeft => Left || string.Equals(Facing, "left", StringComparison.OrdinalIgnoreCase);
    /// <summary>Its colours by slot: skin, hair, shirt, trousers, shoes, hat.</summary>
    public Dictionary<string, string>? Colours { get; set; }
    /// <summary>Poses of its own by name: each part's turn in degrees ({ "upperArmR": -120, "forearmR": -40 }).</summary>
    public Dictionary<string, Dictionary<string, double>>? Poses { get; set; }
    /// <summary>How it feels at the start (an emotion: "happy", "curious" …).</summary>
    public string? Feel { get; set; }
    /// <summary>A prop it holds from the start, in its right hand.</summary>
    public string? Holding { get; set; }
    /// <summary>A film of a person's face that moves this character's: "me.mp4", or { "clip": "me.mp4", "from": 12 }.</summary>
    public FaceFilm? Face { get; set; }
}

/// <summary>A part of the author's character: a picture (or a layer of <see cref="StageCharacter.Art"/>) turning about its pivot.</summary>
public sealed class StagePart
{
    public string Name { get; set; } = "";
    /// <summary>Its picture; when not given, the layer of the same name.</summary>
    public string? Image { get; set; }
    /// <summary>The point it turns about, where it joins its parent: [x, y] in the art's pixels, the same for all parts.</summary>
    public List<double>? Pivot { get; set; }
    /// <summary>The part it hangs from (by name: the hand from the forearm, the forearm from the upper arm …).</summary>
    public string? Parent { get; set; }
    /// <summary>Where its picture's top left is in the art ([0, 0] when not given, or the layer's place).</summary>
    public List<double>? Offset { get; set; }
    /// <summary>Its drawing order: higher is in front (the layer order when not given).</summary>
    public double? Z { get; set; }
    /// <summary>Other drawings of it by name ("fist", "point", "side" …).</summary>
    public Dictionary<string, string>? Swaps { get; set; }
    /// <summary>It swings after the body moves and settles (hair, a tail, a sleeve).</summary>
    public bool Soft { get; set; }
}

/// <summary>A thing on the stage: one of ClickTrail's (book, cup, ball, letter, key, apple) or a picture.</summary>
public sealed class StageProp
{
    public string? Sample { get; set; }
    public string? Image { get; set; }
    /// <summary>How tall it is, as a share of the frame's height.</summary>
    public double Size { get; set; } = 0.07;
    /// <summary>Where it lies when no one holds it: [x, y], shares of the frame's width and height.</summary>
    public List<double>? At { get; set; }
}

/// <summary>Something a character does.</summary>
public sealed class StageStep
{
    /// <summary>When it starts: seconds, or a word of the narration. Without it, when the step before it is over.</summary>
    public Moment? At { get; set; }
    /// <summary>It starts with the step before it: two things at once (arms that wave as the legs walk).</summary>
    public bool Together { get; set; }
    /// <summary>Say: the word the line ends on (or seconds).</summary>
    public Moment? Until { get; set; }
    /// <summary>Which character (the first when not given).</summary>
    public string? Who { get; set; }
    /// <summary>What it does (see <see cref="Characters.Actions"/>).</summary>
    public string? Do { get; set; }
    /// <summary>Walk or run to here, a share of the frame's width.</summary>
    public double? X { get; set; }
    /// <summary>Turn: "front", "three-quarter", "side" or "back"; walk: the view it walks in.</summary>
    public string? View { get; set; }
    /// <summary>Turn or walk facing "left" or "right".</summary>
    public string? Facing { get; set; }
    /// <summary>Look, point, reach, say, give, shake: another character or a prop.</summary>
    public string? Target { get; set; }
    /// <summary>Look, point or reach: a place, [x, y] as shares of the frame.</summary>
    public List<double>? Point { get; set; }
    /// <summary>Feel: an emotion ("happy"), or several mixed ({ "happy": 0.6, "surprised": 0.4 }).</summary>
    public string? Feel { get; set; }
    public Dictionary<string, double>? Mix { get; set; }
    /// <summary>Which hand or eye: "left" or "right" (of the drawing).</summary>
    public string? Hand { get; set; }
    /// <summary>Brows: how far each goes up (1) or down (−1), [left, right].</summary>
    public List<double>? Brows { get; set; }
    /// <summary>Pose: a pose of the character's own or "rest", "hips", "cross", "think"; mirrored left for right.</summary>
    public string? Pose { get; set; }
    public bool Mirror { get; set; }
    /// <summary>Hold or give: the prop.</summary>
    public string? Prop { get; set; }
    /// <summary>Colours: new colours by slot, faded in.</summary>
    public Dictionary<string, string>? Colours { get; set; }
    /// <summary>How long it lasts or is held.</summary>
    public double? Seconds { get; set; }
    /// <summary>Mouth: a mouth shape by hand (rest, mbp, a, e, o, u, fv, l).</summary>
    public string? Mouth { get; set; }
    /// <summary>Swap: the part, the drawing it changes to, or "front" or "behind" to draw it in front of the body or behind it.</summary>
    public string? Part { get; set; }
    public string? Drawing { get; set; }
    public string? Layer { get; set; }
    /// <summary>Jump: how high, as a share of the character's height (0.3).</summary>
    public double? Height { get; set; }
}

/// <summary>Drawn characters on a stage: their rigs, the checks of a stage scene, and its plan.</summary>
public static partial class Characters
{
    public static readonly string[] Actions =
    {
        "walk", "run", "turn", "jump", "look", "feel", "blink", "wink", "brows", "nod", "shake-head", "say", "mouth",
        "reach", "point", "wave", "shrug", "open", "beat", "think", "thumbs", "clap", "pose", "hold", "give", "shake",
        "colours", "swap", "wait",
    };
    public static readonly string[] Mouths = { "rest", "mbp", "a", "e", "o", "u", "fv", "l" };
    public static readonly string[] BuiltInPoses = { "rest", "hips", "cross", "think" };

    public static string Act(StageStep s) => (s.Do ?? "wait").Trim().ToLowerInvariant();

    /// <summary>The character a step is for: the one named, or the first.</summary>
    public static string? Who(Stage stage, StageStep s) =>
        s.Who is { Length: > 0 } who ? stage.Characters.Keys.FirstOrDefault(k => k.Equals(who.Trim(), StringComparison.OrdinalIgnoreCase)) : stage.Characters.Keys.FirstOrDefault();

    /// <summary>
    /// A character's rig in a view: a sample's own drawing of that view, or the author's parts (the same in every view,
    /// with drawings swapped by name). Null when it cannot be made; <paramref name="problem"/> says why.
    /// </summary>
    public static Rig? RigOf(StageCharacter c, string view, out string? problem)
    {
        problem = null;
        if (c.Parts is not { Count: > 0 } && c.Art is null)
        {
            if (CharacterSamples.NameOf(c.Rig) is not { } name || CharacterSamples.Sample(name, view) is not { } sample)
            {
                problem = $"\"rig\" is one of {string.Join(", ", CharacterSamples.Names.Select(n => "\"sample:" + n + "\""))}, or give the character's own \"parts\".";
                return null;
            }
            return sample;
        }
        var layers = c.Art is { Length: > 0 } art ? Layers(art) : new List<(string Name, double X, double Y)>();
        var specs = c.Parts is { Count: > 0 } given ? given : layers.Select(l => new StagePart { Name = l.Name }).ToList();
        var parts = new List<RigPart>();
        foreach (var (s, k) in specs.Select((s, k) => (s, k)))
        {
            if (string.IsNullOrWhiteSpace(s.Name)) { problem = $"part {k + 1} needs a \"name\"."; return null; }
            if (s.Pivot is not { Count: 2 } pivot) { problem = $"part \"{s.Name}\" needs a \"pivot\": [x, y], the point it turns about."; return null; }
            int layer = layers.FindIndex(l => l.Name.Equals(s.Name, StringComparison.OrdinalIgnoreCase));
            string? image = s.Image ?? (layer >= 0 ? c.Art + "#" + layers[layer].Name : null);
            if (image is null) { problem = $"part \"{s.Name}\" needs an \"image\" (or a layer of that name in \"art\")."; return null; }
            var offset = s.Offset is { Count: 2 } o ? (o[0], o[1]) : layer >= 0 ? (layers[layer].X, layers[layer].Y) : (0.0, 0.0);
            parts.Add(new RigPart
            {
                Name = s.Name.Trim(), Pivot = (pivot[0], pivot[1]), Z = s.Z ?? (layer >= 0 ? layer : k), Soft = s.Soft, Image = image, Offset = offset,
                ImageSwaps = s.Swaps ?? new Dictionary<string, string>(),
            });
        }
        // Parents: as named, or by the usual names (the hand hangs from the forearm …); the rest from the hips or torso.
        var names = parts.Select(p => p.Name).ToList();
        int Find(string n) => names.FindIndex(x => x.Equals(n, StringComparison.OrdinalIgnoreCase));
        var linked = new List<RigPart>();
        for (int i = 0; i < parts.Count; i++)
        {
            var spec = specs[i];
            string n = parts[i].Name;
            string? parent = spec.Parent ?? DefaultParent(n);
            int p = parent is null ? -1 : Find(parent);
            if (spec.Parent is not null && p < 0) { problem = $"part \"{n}\": there is no part \"{spec.Parent}\" to hang from."; return null; }
            if (p < 0 && i != RootIndex(names)) p = RootIndex(names);
            if (p == i) p = -1;
            linked.Add(new RigPart
            {
                Name = n, Parent = p, Pivot = parts[i].Pivot, Z = parts[i].Z, Soft = parts[i].Soft, Image = parts[i].Image, Offset = parts[i].Offset,
                ImageSwaps = parts[i].ImageSwaps,
            });
        }
        for (int i = 0; i < linked.Count; i++)
        {
            int steps = 0;
            for (int j = i; j >= 0 && steps <= linked.Count; j = linked[j].Parent) steps++;
            if (steps > linked.Count) { problem = $"part \"{linked[i].Name}\" hangs from itself, through its parents."; return null; }
        }
        if (c.Ground is not { } ground || c.Top is not { } top || ground <= top)
        {
            problem = "the character's own art needs \"ground\" (the y of the soles of its feet) and \"top\" (the y of the top of its head), ground below top.";
            return null;
        }
        return new Rig
        {
            Parts = linked, Ground = ground, Top = top, View = view, Sample = false,
            MouthAt = c.Mouth is { Count: 2 } m ? (m[0], m[1]) : (0, 0),
        };
    }

    private static int RootIndex(List<string> names)
    {
        int hips = names.FindIndex(n => n.Equals("hips", StringComparison.OrdinalIgnoreCase));
        if (hips >= 0) return hips;
        int torso = names.FindIndex(n => n.Equals("torso", StringComparison.OrdinalIgnoreCase));
        return torso >= 0 ? torso : 0;
    }

    private static string? DefaultParent(string name)
    {
        string n = name.ToLowerInvariant();
        string side = n.EndsWith('l') ? "L" : n.EndsWith('r') ? "R" : "";
        string stem = side.Length > 0 ? n[..^1] : n;
        return stem switch
        {
            "hips" => null,
            "torso" => "hips",
            "head" => "torso",
            "upperarm" => "torso",
            "forearm" => "upperArm" + side,
            "hand" => "forearm" + side,
            "thigh" => "hips",
            "shin" => "thigh" + side,
            "foot" => "shin" + side,
            _ => null,
        };
    }

    /// <summary>The layers of a layered picture (.ora): name and where its top left is, bottom layer first.</summary>
    public static List<(string Name, double X, double Y)> Layers(string path)
    {
        var list = new List<(string, double, double)>();
        try
        {
            using var zip = ZipFile.OpenRead(path);
            if (zip.GetEntry("stack.xml") is not { } entry) return list;
            using var stream = entry.Open();
            var doc = XDocument.Load(stream);
            foreach (var layer in doc.Descendants("layer").Reverse())
            {
                string name = (string?)layer.Attribute("name") ?? "";
                double x = (double?)layer.Attribute("x") ?? 0, y = (double?)layer.Attribute("y") ?? 0;
                if (name.Length > 0) list.Add((name, x, y));
            }
        }
        catch (Exception e) when (e is IOException or InvalidDataException or System.Xml.XmlException or UnauthorizedAccessException or FormatException)
        {
        }
        return list;
    }

    /// <summary>Where the layered picture keeps a layer's picture (its path inside the file).</summary>
    public static string? LayerSource(string path, string layer)
    {
        try
        {
            using var zip = ZipFile.OpenRead(path);
            if (zip.GetEntry("stack.xml") is not { } entry) return null;
            using var stream = entry.Open();
            return XDocument.Load(stream).Descendants("layer")
                .FirstOrDefault(l => string.Equals((string?)l.Attribute("name"), layer, StringComparison.OrdinalIgnoreCase))?.Attribute("src")?.Value;
        }
        catch (Exception e) when (e is IOException or InvalidDataException or System.Xml.XmlException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static Emotion? EmotionNamed(string? name) =>
        name is { Length: > 0 } && Enum.TryParse<Emotion>(name.Replace("-", "").Replace(" ", ""), true, out var e) && Enum.IsDefined(e) ? e : null;

    /// <summary>What is wrong with a stage, each as a sentence.</summary>
    public static IEnumerable<string> Problems(Stage stage)
    {
        if (stage.Characters.Count == 0) { yield return "a stage needs at least one character in \"characters\"."; yield break; }
        if (stage.Floor is < 0.3 or > 1) yield return "\"floor\" is a share of the frame's height, 0.3 to 1.";
        var props = stage.Props ?? new Dictionary<string, StageProp>();
        foreach (var (name, p) in props)
        {
            if (p.Image is null && (p.Sample is null || CharacterSamples.Prop(p.Sample) is null))
                yield return $"prop \"{name}\": \"sample\" is one of {string.Join(", ", CharacterSamples.Props)}, or give an \"image\".";
            if (p.At is { } at && (at.Count != 2 || at.Any(v => v is < 0 or > 1))) yield return $"prop \"{name}\": \"at\" is [x, y], shares of the frame, 0 to 1.";
            if (p.Size is <= 0 or > 1) yield return $"prop \"{name}\": \"size\" is a share of the frame's height.";
        }
        foreach (var (name, c) in stage.Characters)
        {
            string who = $"character \"{name}\"";
            if (RigOf(c, c.View ?? "front", out var problem) is not { } rig) { yield return $"{who}: {problem}"; continue; }
            if (c.View is { } v && !CharacterSamples.Views.Contains(v, StringComparer.OrdinalIgnoreCase)) yield return $"{who}: \"view\" is one of {string.Join(", ", CharacterSamples.Views)}.";
            if (c.Facing is { } f && f.ToLowerInvariant() is not ("left" or "right")) yield return $"{who}: \"facing\" is \"left\" or \"right\".";
            if (c.X is < 0 or > 1) yield return $"{who}: \"x\" is a share of the frame's width, 0 to 1.";
            if (c.Size is < 0.05 or > 1.2) yield return $"{who}: \"size\" is a share of the frame's height, 0.05 to 1.2.";
            if (c.Feel is not null && EmotionNamed(c.Feel) is null) yield return $"{who}: \"feel\" \"{c.Feel}\" is not an emotion ClickTrail knows (happy, curious, surprised …).";
            if (c.Holding is { } held && !props.ContainsKey(held)) yield return $"{who}: there is no prop \"{held}\" to hold.";
            if (c.Colours is { } colours)
                foreach (var (slot, colour) in colours)
                {
                    if (!rig.Sample) { yield return $"{who}: \"colours\" are for the sample characters; change the colours of your own art in its pictures."; break; }
                    if (!CharacterSamples.Slots.Contains(slot, StringComparer.OrdinalIgnoreCase)) yield return $"{who}: there is no colour slot \"{slot}\" ({string.Join(", ", CharacterSamples.Slots)}).";
                    if (Hex(colour) is null) yield return $"{who}: \"{colour}\" is not a colour like \"#E0533D\".";
                }
            if (c.Poses is { } poses)
                foreach (var (pose, angles) in poses)
                    foreach (var part in angles.Keys.Where(p => rig[p] < 0))
                        yield return $"{who}: pose \"{pose}\" turns \"{part}\", which it does not have.";
            if (c.Mouths is { } mouths)
                foreach (var shape in mouths.Keys.Where(m => !Mouths.Contains(m, StringComparer.OrdinalIgnoreCase)))
                    yield return $"{who}: there is no mouth shape \"{shape}\" ({string.Join(", ", Mouths)}).";
        }

        var holders = stage.Characters.Where(p => p.Value.Holding is not null).GroupBy(p => p.Value.Holding!, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1);
        foreach (var g in holders) yield return $"prop \"{g.Key}\" is held by {string.Join(" and ", g.Select(p => p.Key))} at once.";

        foreach (var (step, k) in stage.Steps.Select((s, k) => (s, k)))
        {
            string which = $"stage step {k + 1}";
            string act = Act(step);
            if (!Actions.Contains(act)) { yield return $"{which}: \"do\" is one of {string.Join(", ", Actions)}."; continue; }
            if (step.Who is { } named && Who(stage, step) is null) { yield return $"{which}: there is no character \"{named}\"."; continue; }
            var c = stage.Characters[Who(stage, step)!];
            var rig = RigOf(c, "front", out _);
            if (rig is null) continue;
            bool legs = rig.Has("thighL", "shinL", "footL", "thighR", "shinR", "footR");
            bool arms = rig.Has("upperArmL", "forearmL", "handL", "upperArmR", "forearmR", "handR");
            if (act is "walk" or "run" or "jump" && !legs) yield return $"{which}: to {act}, the character needs thighL, shinL, footL, thighR, shinR and footR parts.";
            if (act is "reach" or "point" or "wave" or "shrug" or "open" or "beat" or "think" or "thumbs" or "clap" or "hold" or "give" or "shake" && !arms)
                yield return $"{which}: to {act}, the character needs upperArmL, forearmL, handL, upperArmR, forearmR and handR parts.";
            if (act is "walk" or "run" && step.X is null && step.Seconds is null) yield return $"{which}: say where to {act}: \"x\", a share of the frame's width (or \"seconds\" to {act} on the spot).";
            if (step.X is { } x && x is < 0 or > 1) yield return $"{which}: \"x\" is a share of the frame's width, 0 to 1.";
            if (step.View is { } view && !CharacterSamples.Views.Contains(view, StringComparer.OrdinalIgnoreCase)) yield return $"{which}: \"view\" is one of {string.Join(", ", CharacterSamples.Views)}.";
            if (step.Facing is { } facing && facing is not ("left" or "right")) yield return $"{which}: \"facing\" is \"left\" or \"right\".";
            if (step.Hand is { } hand && hand is not ("left" or "right")) yield return $"{which}: \"hand\" is \"left\" or \"right\".";
            if (step.Point is { } point && (point.Count != 2 || point.Any(v => v is < -0.5 or > 1.5))) yield return $"{which}: \"point\" is [x, y], shares of the frame.";
            if (step.Target is { } target && !stage.Characters.ContainsKey(target) && !props.ContainsKey(target))
                yield return $"{which}: there is no character or prop \"{target}\".";
            if (act is "look" or "reach" && step.Target is null && step.Point is null) yield return $"{which}: say what to {act} at: \"target\" (a character or prop) or \"point\": [x, y].";
            if (act is "give" or "shake")
            {
                if (step.Target is null || !stage.Characters.ContainsKey(step.Target)) yield return $"{which}: {act} needs \"target\": the other character.";
                else if (step.Target.Equals(Who(stage, step), StringComparison.OrdinalIgnoreCase)) yield return $"{which}: a character cannot {act} with itself.";
            }
            if (act is "give" or "hold" && (step.Prop is null || !props.ContainsKey(step.Prop))) yield return $"{which}: {act} needs \"prop\", one of the stage's props.";
            if (act == "feel" && step.Mix is null && EmotionNamed(step.Feel) is null) yield return $"{which}: \"feel\" is an emotion (happy, curious, surprised …), or give \"mix\".";
            if (step.Mix is { } mix)
                foreach (var e in mix.Keys.Where(e => EmotionNamed(e) is null)) yield return $"{which}: \"{e}\" in \"mix\" is not an emotion.";
            if (act == "brows" && step.Brows is not { Count: 2 }) yield return $"{which}: \"brows\" is [left, right], each −1 (down) to 1 (up).";
            if (act == "mouth" && (step.Mouth is null || !Mouths.Contains(step.Mouth, StringComparer.OrdinalIgnoreCase)))
                yield return $"{which}: \"mouth\" is one of {string.Join(", ", Mouths)}.";
            if (act == "pose" && (step.Pose is null || !BuiltInPoses.Contains(step.Pose, StringComparer.OrdinalIgnoreCase) && c.Poses?.ContainsKey(step.Pose) != true))
                yield return $"{which}: \"pose\" is one of the character's \"poses\" or {string.Join(", ", BuiltInPoses)}.";
            if (act == "colours" && step.Colours is not { Count: > 0 }) yield return $"{which}: \"colours\" gives new colours by slot ({{ \"shirt\": \"#2E7D32\" }}).";
            if (step.Colours is { } colours)
                foreach (var (slot, colour) in colours)
                    if (!CharacterSamples.Slots.Contains(slot, StringComparer.OrdinalIgnoreCase) || Hex(colour) is null)
                        yield return $"{which}: \"{slot}\": \"{colour}\" is not a slot ({string.Join(", ", CharacterSamples.Slots)}) and a colour like \"#2E7D32\".";
            if (act == "swap")
            {
                if (step.Part is null || rig[step.Part] < 0) yield return $"{which}: \"part\" is a part of the character.";
                else if (step.Drawing is null && step.Layer is null) yield return $"{which}: give the \"drawing\" to change to, or \"layer\": \"front\" or \"behind\".";
                if (step.Layer is { } layer && layer is not ("front" or "behind")) yield return $"{which}: \"layer\" is \"front\" or \"behind\".";
            }
            if (step.Seconds is <= 0 or > 120) yield return $"{which}: \"seconds\" is more than 0 and at most 120.";
            if (step.Height is { } h && h is <= 0 or > 2) yield return $"{which}: \"height\" is a share of the character's height, up to 2.";
        }
    }

    /// <summary>A colour like "#2E7D32" (or "#RGB") as red, green and blue, or null.</summary>
    public static (byte R, byte G, byte B)? Hex(string? text)
    {
        if (text is null) return null;
        var t = text.Trim().TrimStart('#');
        if (t.Length == 3) t = string.Concat(t.Select(ch => new string(ch, 2)));
        if (t.Length != 6 || !uint.TryParse(t, System.Globalization.NumberStyles.HexNumber, null, out var v)) return null;
        return ((byte)(v >> 16), (byte)(v >> 8), (byte)v);
    }
}
