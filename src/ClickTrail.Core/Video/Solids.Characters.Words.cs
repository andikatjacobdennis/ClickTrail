namespace ClickTrail.Core.Video;

/// <summary>What the characters of a 3D scene can do, and the places on them, by their names.</summary>
internal static class FigureWords
{
    /// <summary>Everything a character can do in a step.</summary>
    public static readonly IReadOnlyList<string> Acts = new[]
    {
        "walk", "run", "turn", "jump", "sit", "lie", "stand", "fall", "look", "feel", "blink", "wink", "brows", "nod", "shake-head", "say", "mouth", "face",
        "reach", "point", "wave", "shrug", "open", "beat", "think", "thumbs", "clap", "pose", "motion", "hold", "put", "give", "let-go", "shake-hands", "dance", "lift", "flap", "wag", "colours", "wait",
    };

    /// <summary>Places on a character, for labels, looks and hands.</summary>
    public static readonly IReadOnlyList<string> Places = new[]
    {
        "head", "eyes", "mouth", "neck", "chest", "back", "hips", "left hand", "right hand", "left elbow", "right elbow", "left shoulder", "right shoulder", "left knee", "right knee", "left foot", "right foot", "top", "middle", "bottom",
    };

    /// <summary>The samples that can be used without a file.</summary>
    public static readonly IReadOnlyList<string> Rigs = new[] { "sample:grown", "sample:kid", "sample:dog" };

    public static readonly IReadOnlyList<string> Views = new[] { "front", "three-quarter", "side", "back" };

    public static string Act(SolidStep s) => (s.Do ?? "").Trim().ToLowerInvariant().Replace(' ', '-') switch { "colors" => "colours", "play" or "movement" => "motion", "get-up" or "stand-up" => "stand", "release" => "let-go", "put-down" => "put", "take" => "hold", "touch" => "reach", "handshake" => "shake-hands", "waltz" => "dance", var a => a };

    /// <summary>The first word that is no place on a character, or null.</summary>
    public static string? Unknown(string words)
    {
        string w = Tidy(words);
        return w.Length == 0 || Places.Contains(w) || w is "face" or "chin" or "over" or "feet" or "left" or "right" or "front" ? null : words.Trim();
    }

    public static string Tidy(string words) => string.Join(' ', words.ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Where(w => w is not ("the" or "of" or "her" or "his" or "their" or "its")));

    /// <summary>Where a place of its body is in the scene; null for a word that is none.</summary>
    public static V3? Place(FigureMoment now, string words)
    {
        if (now.B.Beast is { } beast) return beast.Place(now.Actor, now.T, words);
        var at = now.Places;
        double tall = now.Actor.Tall;
        V3 On(FigureBone b, int side) => at.Of(FigurePose.On(b, side));
        string w = Tidy(words);
        int s = w.StartsWith("right") ? 1 : 0;
        return w switch
        {
            "" or "top" or "over" => at.On(FigureBone.Head, V3.Up * (now.B.Crown * now.K)),
            "head" or "face" => at.On(FigureBone.Head, V3.Up * (now.B.Crown * now.K * 0.45)),
            "eyes" => now.Eyes,
            "mouth" or "chin" => now.Chin.To(now.Eyes, 0.3),
            "neck" => at.Of(FigureBone.Neck) is var n && n != V3.Zero ? n : at.Chest,
            "chest" or "front" => at.Chest + now.Level(0, 0, 0.065, -0.03) * tall,
            "back" => at.Chest + now.Level(0, 0, -0.075, -0.05) * tall,
            "hips" => at.Of(FigureBone.Hips),
            "middle" => at.Of(FigureBone.Hips).To(at.Chest, 0.5),
            "bottom" or "feet" => now.Carried.At,
            "left hand" or "right hand" => at.Palm(s),
            "left elbow" or "right elbow" => On(FigureBone.ForearmL, s),
            "left shoulder" or "right shoulder" or "left" or "right" => On(FigureBone.UpperArmL, s) + V3.Up * (0.025 * tall),
            "left knee" or "right knee" => On(FigureBone.ShinL, s),
            "left foot" or "right foot" => On(FigureBone.FootL, s),
            _ => null,
        };
    }
}
