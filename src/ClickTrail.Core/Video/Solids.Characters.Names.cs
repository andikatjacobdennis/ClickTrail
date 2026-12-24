using System.Text;

namespace ClickTrail.Core.Video;

/// <summary>
/// The bones of a figure that is built like a human being. Left and right are its own: a figure that looks at the viewer has
/// its left hand on the viewer's right.
/// </summary>
internal enum FigureBone
{
    Hips, Spine, Neck, Head, Jaw, EyeL, EyeR,
    ShoulderL, UpperArmL, ForearmL, HandL, ThighL, ShinL, FootL, ToesL,
    ShoulderR, UpperArmR, ForearmR, HandR, ThighR, ShinR, FootR, ToesR,
}

/// <summary>Which joint of a skeleton is which bone, told from its name in any of the usual spellings ("LeftForeArm", "forearm.L", "Bone_L_LowerArm").</summary>
internal static class FigureNames
{
    public static readonly IReadOnlyList<string> Fingers = new[] { "thumb", "index", "middle", "ring", "little" };
    /// <summary>The bones a figure cannot do without.</summary>
    public static readonly IReadOnlyList<FigureBone> Needed = new[]
    {
        FigureBone.Head, FigureBone.UpperArmL, FigureBone.ForearmL, FigureBone.HandL, FigureBone.UpperArmR, FigureBone.ForearmR, FigureBone.HandR,
        FigureBone.ThighL, FigureBone.ShinL, FigureBone.FootL, FigureBone.ThighR, FigureBone.ShinR, FigureBone.FootR,
    };

    /// <summary>How a bone is written in a video's file: "upperArmL".</summary>
    public static string Word(FigureBone b) => b.ToString() is var s ? char.ToLowerInvariant(s[0]) + s[1..] : "";
    /// <summary>The words of all bones, with a finger's: "indexL".</summary>
    public static IReadOnlyList<string> Words { get; } = Enum.GetValues<FigureBone>().Select(Word).Concat(Fingers.SelectMany(f => new[] { f + "L", f + "R" })).ToList();

    /// <summary>A bone by its word; "torso" is the spine, as for flat characters.</summary>
    public static FigureBone? Named(string word) => word.Trim() is var w && w.Equals("torso", StringComparison.OrdinalIgnoreCase) ? FigureBone.Spine
        : w.Length > 0 && !char.IsAsciiDigit(w[0]) && Enum.TryParse<FigureBone>(w, true, out var b) ? b : null;

    private static readonly HashSet<string> Helpers = new("twist roll end nub tip effector ik fk pole target ctrl control helper offset adjust attach prop weapon socket correct corrective muscle bulge null site locator".Split(' '), StringComparer.Ordinal);
    private static readonly HashSet<string> Noise = new("bip bone bones jnt joint def deform rig cc base j jt bn b c f m sk skin char character body bend main anim proximal intermediate distal metacarpal".Split(' '), StringComparer.Ordinal);
    private static readonly Dictionary<string, string> Parts = new(StringComparer.Ordinal);

    static FigureNames()
    {
        foreach (var (part, words) in new (string, string)[]
        {
            ("upperArm", "upperarm uparm armupper arm shldr bicep humerus armup"), ("forearm", "forearm lowerarm lowarm loarm armlower elbow ulna armlow"), ("hand", "hand wrist palm"), ("collar", "clavicle collar collarbone clav"), ("shoulder", "shoulder"),
            ("thigh", "thigh upleg upperleg legupper femur hip hipjoint legup"), ("shin", "shin calf lowerleg lowleg loleg leglower knee tibia leglow"), ("leg", "leg"), ("foot", "foot ankle feet"), ("toes", "toe toes ball football foottoe toefoot"),
            ("head", "head skull"), ("neck", "neck"), ("jaw", "jaw lowerjaw mandible jawlower"), ("eye", "eye eyeball"), ("hips", "hips hip pelvis cog"),
            ("thumb", "thumb handthumb fingerthumb"), ("index", "index handindex fingerindex indexfinger forefinger pointer"), ("middle", "middle handmiddle fingermiddle middlefinger mid fingermid handmid"), ("ring", "ring handring fingerring ringfinger"),
            ("little", "little pinky pinkie handpinky fingerpinky pinkyfinger littlefinger handlittle fingerlittle handpinkie"),
        }) foreach (var w in words.Split(' ')) Parts.TryAdd(w, part);
    }

    /// <summary>The words a joint's name is made of, in small letters: "LeftUpLeg" is left, up and leg.</summary>
    public static IReadOnlyList<string> Split(string name)
    {
        name = name[(Math.Max(name.LastIndexOf(':'), name.LastIndexOf('|')) + 1)..];
        var words = new List<string>();
        var now = new StringBuilder();
        void Close() { if (now.Length > 0) words.Add(now.ToString().ToLowerInvariant()); now.Clear(); }
        for (int k = 0; k < name.Length; k++)
        {
            char c = name[k];
            if (!char.IsLetterOrDigit(c)) { Close(); continue; }
            if (now.Length > 0)
            {
                char before = now[^1];
                bool capital = char.IsUpper(c) && (char.IsLower(before) || k + 1 < name.Length && char.IsLower(name[k + 1]) && char.IsUpper(before));
                if (capital || char.IsDigit(c) != char.IsDigit(before)) Close();
            }
            now.Append(c);
        }
        Close();
        return words;
    }

    /// <summary>The joints that are there to be turned about their bone ("LeftForeArmTwist", "lowerarm_twist_01_l", "forearmRoll").</summary>
    public static IReadOnlyList<int> Turning(SolidSkeleton skeleton) => Enumerable.Range(0, skeleton.Joints.Count)
        .Where(j => Split(skeleton.Joints[j].Name).Any(w => w is "turn" or "twist" or "roll" || w.EndsWith("twist", StringComparison.Ordinal) || w.EndsWith("roll", StringComparison.Ordinal))).ToList();

    /// <summary>What a joint is, from its name alone: the part, and its side ('L', 'R' or none); null when the name says nothing.</summary>
    public static (string Part, char Side)? Read(string name)
    {
        var words = Split(name).Where(w => !char.IsDigit(w[0])).ToList();
        if (words.Any(Helpers.Contains)) return null;
        char side = ' ';
        var rest = new List<string>();
        foreach (var w in words)
        {
            if (w is "l" or "left" or "lft") side = 'L';
            else if (w is "r" or "right" or "rgt") side = 'R';
            else if (!Noise.Contains(w)) rest.Add(w);
        }
        string all = string.Concat(rest);
        if (Parts.TryGetValue(all, out var part)) return (part, side);
        if (side == ' ' && all.Length > 3)
        {
            // Left and right written into the word itself: "lthigh", "handr".
            if (all[0] is 'l' or 'r' && Parts.TryGetValue(all[1..], out part)) return (part, char.ToUpperInvariant(all[0]));
            if (all[^1] is 'l' or 'r' && Parts.TryGetValue(all[..^1], out part)) return (part, char.ToUpperInvariant(all[^1]));
            foreach (var (word, letter) in new[] { ("left", 'L'), ("right", 'R') })
            {
                if (all.StartsWith(word, StringComparison.Ordinal) && Parts.TryGetValue(all[word.Length..], out part)) return (part, letter);
                if (all.EndsWith(word, StringComparison.Ordinal) && Parts.TryGetValue(all[..^word.Length], out part)) return (part, letter);
            }
        }
        // "Finger" with a number: the thumb first.
        if (rest.Contains("finger") && Split(name).FirstOrDefault(w => char.IsDigit(w[0])) is { } digits && digits[0] - '0' is >= 0 and < 5 and var at) return (Fingers[at], side);
        return null;
    }

    /// <summary>The joints that are the bones of a figure, by the bones; the fingers by "thumbL"….</summary>
    /// <param name="given">What the author names by hand: bone → joint.</param>
    /// <param name="wrong">Why it cannot be a figure, and what to write; null when it can.</param>
    public static Dictionary<string, int> Find(SolidSkeleton skeleton, IReadOnlyDictionary<string, string>? given, out string? wrong)
    {
        wrong = null;
        var found = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var read = skeleton.Joints.Select(j => Read(j.Name)).ToList();
        foreach (var (bone, joint) in given ?? new Dictionary<string, string>())
        {
            int at = skeleton.Of(joint);
            if (at >= 0) found[Words.FirstOrDefault(w => w.Equals(bone.Trim(), StringComparison.OrdinalIgnoreCase)) ?? bone.Trim()] = at;
        }
        foreach (char side in "LR")
        {
            int First(params string[] parts) { for (int k = 0; k < read.Count; k++) if (read[k] is { } r && r.Side == side && parts.Contains(r.Part)) return k; return -1; }
            void Take(string bone, int at) { if (at >= 0) found.TryAdd(bone + side, at); }
            int arm = First("upperArm"), shoulder = First("shoulder"), collar = First("collar"), thigh = First("thigh"), shin = First("shin"), leg = First("leg");
            // A "shoulder" is the collar bone when there is an arm besides, else the upper arm; a "leg" is the one half of it that has no other name.
            Take("upperArm", arm >= 0 ? arm : shoulder);
            Take("shoulder", collar >= 0 ? collar : arm >= 0 ? shoulder : -1);
            Take("forearm", First("forearm"));
            Take("hand", First("hand"));
            Take("thigh", thigh >= 0 ? thigh : shin >= 0 ? leg : -1);
            Take("shin", shin >= 0 ? shin : thigh >= 0 ? leg : -1);
            Take("foot", First("foot"));
            Take("toes", First("toes"));
            Take("eye", First("eye"));
            foreach (var f in Fingers) Take(f, First(f));
        }
        foreach (var one in new[] { "head", "neck", "jaw", "hips" })
            for (int k = 0; k < read.Count; k++) if (read[k] is { } r && r.Part == one && r.Side == ' ') { found.TryAdd(one, k); break; }
        var missing = Needed.Select(Word).Where(w => !found.ContainsKey(w)).ToList();
        if (missing.Count > 0)
        {
            var names = skeleton.Joints.Select(j => j.Name).ToList();
            wrong = $"its joints are not all told from their names: {(missing.Count == 1 ? "one is" : $"{missing.Count} are")} missing ({string.Join(", ", missing.Take(6))}{(missing.Count > 6 ? ", …" : "")}). Name them by hand: \"joints\": {{ \"{missing[0]}\": \"{names.FirstOrDefault(n => n.Length > 0) ?? "…"}\" }}. The file has: {string.Join(", ", names.Take(24).Select(n => $"\"{n}\""))}{(names.Count > 24 ? $" and {names.Count - 24} more" : "")}.";
        }
        return found;
    }
}
