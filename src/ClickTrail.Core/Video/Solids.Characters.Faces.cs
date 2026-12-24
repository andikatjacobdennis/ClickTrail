namespace ClickTrail.Core.Video;

/// <summary>What a face does at one moment.</summary>
internal sealed class FigureFace
{
    /// <summary>The brows of both sides: how high (−1 to 1), and how they lean (−1 angry, 1 worried).</summary>
    public double BrowL, BrowR, BrowTilt;
    /// <summary>How far each eye is open: 0 closed, 1 as usual, 1.4 wide.</summary>
    public double EyeL = 1, EyeR = 1;
    /// <summary>Where each eye looks: degrees to its left, and up.</summary>
    public (double Aside, double Up) LookL, LookR;
    /// <summary>How much of each shape of the mouth is mixed in: open, wide, round, smile, sad, press, tuck, tongue.</summary>
    public readonly Dictionary<string, double> Mouth = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>What a mouth here can be mixed from.</summary>
    public static readonly IReadOnlyList<string> Shapes = new[] { "open", "wide", "round", "smile", "sad", "press", "tuck", "tongue" };

    /// <summary>A mood as this face shows it.</summary>
    public static FigureFace Of(Face f)
    {
        var made = new FigureFace { BrowL = f.BrowY, BrowR = f.BrowY, BrowTilt = f.BrowTilt, EyeL = f.EyeOpen, EyeR = f.Wink ? 0 : f.EyeOpen };
        if (f.Smile > 0) made.Mouth["smile"] = Math.Min(1, f.Smile * 1.05);
        if (f.Smile < 0) made.Mouth["sad"] = Math.Min(1, -f.Smile);
        // A laughing mouth is wide open, an astonished one round.
        double glad = Math.Clamp(f.Smile, 0, 1);
        if (f.MouthO > 0) (made.Mouth["open"], made.Mouth["round"]) = (f.MouthO * (0.45 + 0.2 * glad), f.MouthO * 0.7 * (1 - glad));
        return made;
    }

    /// <summary>What the mouth does for a sound, as the flat characters' mouths are called: rest, mbp, a, e, o, u, fv, l.</summary>
    public static IReadOnlyDictionary<string, double> Sound(string shape) => Sounds.GetValueOrDefault(shape.Trim().ToLowerInvariant()) ?? Sounds["rest"];

    private static readonly Dictionary<string, Dictionary<string, double>> Sounds = new()
    {
        ["rest"] = new(), ["mbp"] = new() { ["press"] = 1 }, ["a"] = new() { ["open"] = 0.8, ["wide"] = 0.15 }, ["e"] = new() { ["open"] = 0.36, ["wide"] = 0.6 }, ["o"] = new() { ["open"] = 0.6, ["round"] = 0.75 }, ["u"] = new() { ["open"] = 0.24, ["round"] = 1 },
        ["fv"] = new() { ["tuck"] = 1, ["open"] = 0.12 }, ["l"] = new() { ["open"] = 0.42, ["tongue"] = 0.9, ["wide"] = 0.2 },
    };

    /// <summary>The mouth goes part of the way to another shape.</summary>
    public static Dictionary<string, double> Mixed(IReadOnlyDictionary<string, double> a, IReadOnlyDictionary<string, double> b, double share)
    {
        var made = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, much) in a) if (much * (1 - share) is var v && v != 0) made[name] = v;
        foreach (var (name, much) in b) if (much * share != 0) made[name] = made.GetValueOrDefault(name) + much * share;
        return made;
    }
}

/// <summary>How the face of a figure is moved: joints for the eyes, lids and brows, and shapes of its meshes.</summary>
internal sealed partial class FigureFaces
{
    /// <summary>The joints of its lids and brows: "lidUpL", "lidLowL", "browL"…; none for a figure from a file.</summary>
    public IReadOnlyDictionary<string, int> Joints { get; init; } = new Dictionary<string, int>();
    /// <summary>For each thing a face can do the shapes of the meshes that do it, with how much of them.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<(string Shape, double Share)>> Shapes { get; init; } = new Dictionary<string, IReadOnlyList<(string, double)>>();
    /// <summary>How far up a brow goes, in the figure's own measure.</summary>
    public double Brow { get; init; }
    /// <summary>How far the lids are turned open as usual, the upper and the lower one.</summary>
    public (double Up, double Low) Open { get; init; } = (-37, 23);
    /// <summary>How far an eye turns: to a side, up and down.</summary>
    public const double Aside = 34, Upward = 24;

    /// <summary>The eyes and the jaw are bones: they are turned in the pose.</summary>
    public void Pose(FigureFace f, FigurePose pose)
    {
        pose[FigureBone.EyeL] = SolidTurn.About(V3.Up, f.LookL.Aside).After(SolidTurn.About(V3.Right, -f.LookL.Up));
        pose[FigureBone.EyeR] = SolidTurn.About(V3.Up, f.LookR.Aside).After(SolidTurn.About(V3.Right, -f.LookR.Up));
        // Where the mouth has shapes of its own, those open it.
        if (!Shapes.ContainsKey("open")) pose[FigureBone.Jaw] = SolidTurn.About(V3.Right, 15 * Math.Clamp(f.Mouth.GetValueOrDefault("open") + 0.2 * f.Mouth.GetValueOrDefault("round"), 0, 1));
    }

    /// <summary>Puts lids and brows onto the joints of a figure (they are changed), and says which shapes its meshes take up.</summary>
    public Dictionary<string, double> Put(FigureFace f, Placing[] joints)
    {
        var shares = new Dictionary<string, double>(StringComparer.Ordinal);
        void Turn(string name, SolidTurn turn) { if (Joints.TryGetValue(name, out int j)) joints[j] = joints[j].After(turn.Placing); }
        double smile = Math.Clamp(f.Mouth.GetValueOrDefault("smile"), 0, 1);
        for (int s = 0; s < 2; s++)
        {
            string side = "LR"[s].ToString();
            double open = Math.Clamp(s == 0 ? f.EyeL : f.EyeR, 0, 1.45), brow = Math.Clamp(s == 0 ? f.BrowL : f.BrowR, -1.2, 1.2), sign = FigurePose.Sign(s);
            var (aside, up) = s == 0 ? f.LookL : f.LookR;
            // The lids go along with the eye, and a smile lifts the lower one.
            double high = Open.Up * open - up * (up < 0 ? 0.62 : 0.4) * Math.Min(1, open), low = (Open.Low - 5 * smile) * Math.Min(1.1, 0.35 + 0.65 * open) * Math.Min(1, open * 4) - up * (up < 0 ? 0.35 : 0.2) * Math.Min(1, open);
            Turn("lidUp" + side, SolidTurn.About(V3.Right, Math.Min(0.5 * (1 - Math.Min(1, open)), high)));
            Turn("lidLow" + side, SolidTurn.About(V3.Right, Math.Max(0, low)));
            if (Joints.TryGetValue("brow" + side, out int b)) joints[b] = joints[b].After(Placing.Moved(new(0, 0, brow * Brow))).After(SolidTurn.About(V3.Away, sign * 15 * f.BrowTilt).Placing);
            _ = aside;
            if (Shapes.TryGetValue("blink" + side, out var shut)) foreach (var (shape, share) in shut) shares[shape] = shares.GetValueOrDefault(shape) + share * Math.Clamp(1 - open, 0, 1);
            if (Shapes.TryGetValue("wide" + side, out var wide) && open > 1) foreach (var (shape, share) in wide) shares[shape] = shares.GetValueOrDefault(shape) + share * Math.Min(1, (open - 1) / 0.4);
            foreach (var (word, much) in new[] { ("browUp", Math.Max(0, brow)), ("browDown", Math.Max(0, Math.Max(-brow, -f.BrowTilt))), ("browSad", Math.Max(0, f.BrowTilt)) })
                if (Shapes.TryGetValue(word + side, out var lifted)) foreach (var (shape, share) in lifted) shares[shape] = shares.GetValueOrDefault(shape) + share * Math.Min(1, much);
        }
        foreach (var (what, much) in f.Mouth)
            if (Shapes.TryGetValue(what, out var all)) foreach (var (shape, share) in all) shares[shape] = shares.GetValueOrDefault(shape) + share * Math.Clamp(much, 0, 1);
        foreach (var name in shares.Keys.ToList()) shares[name] = Math.Clamp(shares[name], 0, 1);
        return shares;
    }
}
