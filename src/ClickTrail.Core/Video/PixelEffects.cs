namespace ClickTrail.Core.Video;

/// <summary>A setting of an effect: its name, what it is without one, and what it does.</summary>
public sealed record EffectSetting(string Name, double Usual, string What);

/// <summary>An effect on everything beneath an element, or on the way from one scene to the next.</summary>
public sealed record EffectInfo(string Name, string What, params EffectSetting[] Settings);

/// <summary>
/// The effects an "adjust" element can put on what is beneath it. "value" (0 to 1) says how much; the rest are settings by
/// name. All of them can move. They are the same on every render: what moves by chance moves by the time and a seed.
/// </summary>
public static class PixelEffects
{
    private static readonly EffectSetting Seed = new("seed", 1, "chooses another chance pattern");

    public static readonly IReadOnlyList<EffectInfo> All = new EffectInfo[]
    {
        new("shader", "what a shader file of your own does (\"shader\": \"waves.hlsl\"); its values are its settings"),
        new("blur", "softens everything", new EffectSetting("size", 24, "pixels at full HD when value is 1")),
        new("motion-blur", "blurs along one direction", new("size", 60, "how far, in pixels"), new EffectSetting("angle", 0, "degrees; 0 is sideways, 90 up and down")),
        new("spin-blur", "blurs round a point", new("angle", 12, "how far round, in degrees"), new("x", 0.5, "the point, in shares of the frame"), new EffectSetting("y", 0.5, "")),
        new("rush", "blurs toward a point, as when rushing at it", new("size", 0.25, "how far, as a share of the way"), new("x", 0.5, "the point"), new EffectSetting("y", 0.5, "")),
        new("tilt-shift", "keeps a band sharp and blurs above and below, so a wide view looks like a model", new("y", 0.55, "the middle of the band"), new("band", 0.22, "its height"), new("size", 18, "how soft the rest is"), new EffectSetting("angle", 0, "the band's slope")),
        new("zoom", "brings a place closer", new("scale", 1.6, "how close when value is 1"), new("x", 0.5, "the place"), new EffectSetting("y", 0.5, "")),
        new("lens", "a round magnifying glass", new("scale", 1.8, "how much larger"), new("x", 0.5, "its middle"), new("y", 0.5, ""), new EffectSetting("size", 0.2, "its radius, as a share of the frame's height")),
        new("dim", "darkens", new EffectSetting("to", 0.25, "how much light is left when value is 1")),
        new("look", "a colour look of its own (give \"look\")"),
        new("grey", "black and white", new("red", 0.3, "how bright red turns"), new("green", 0.59, "green"), new EffectSetting("blue", 0.11, "blue")),
        new("sepia", "warm brown, as an old photo"),
        new("warm", "warmer light"),
        new("cool", "cooler light"),
        new("negative", "every colour turned to its opposite"),
        new("posterize", "only a few levels of each colour", new EffectSetting("levels", 5, "how many, 2 to 64")),
        new("pixelate", "large square blocks", new EffectSetting("size", 24, "of a block, in pixels")),
        new("glow", "a soft light round the bright parts", new("from", 0.6, "how bright counts as bright (0 to 1)"), new EffectSetting("size", 30, "how far the light reaches")),
        new("ripple", "rings running out from a point", new("x", 0.5, "the point"), new("y", 0.5, ""), new("size", 14, "how far things move, in pixels"), new EffectSetting("speed", 1, "")),
        new("heat", "the shimmer of hot air", new("size", 5, "how far things move, in pixels"), new EffectSetting("speed", 1, "")),
        new("frost", "frosted glass", new("size", 16, "how soft"), new EffectSetting("grain", 0.35, "how rough the glass is")),
        new("fisheye", "bulges as through a round lens", new("x", 0.5, "its middle"), new EffectSetting("y", 0.5, "")),
        new("mirror", "one half shown again in the other", new EffectSetting("angle", 0, "0: the left half on the right; 90: the top half below")),
        new("kaleidoscope", "one slice repeated round the middle", new("parts", 6, "how many slices"), new EffectSetting("angle", 0, "which slice")),
        new("split", "the colours pulled apart", new("size", 12, "how far, in pixels"), new EffectSetting("angle", 0, "")),
        new("glitch", "short bursts of shifted strips and split colours, the first at once (heard with voice.effects)", new("size", 40, "how far strips move, in pixels"), new("split", 1, "how far the colours part (0: not at all)"), new("speed", 3, "bursts a second"), Seed),
        new("film", "old film", new("dust", 1, "specks and hairs, 0 to 3"), new("scratches", 1, "0 to 3"), new("flicker", 1, "0 to 3"), new("wobble", 1, "how unsteady it runs, 0 to 5"), new("grain", 1, "0 to 3"), new("glow", 0.6, "a warm light round bright edges, 0 to 2"), new("brown", 1, "how brown it has turned, 0 to 1"), Seed),
        new("tape", "an old video tape", new("bleed", 1, "how far colours run, 0 to 4"), new("soft", 1, "how soft the detail is, 0 to 4"), new("noise", 1, "the noisy band that creeps up, 0 to 3"), Seed),
        new("tv", "an old television", new("lines", 1, "the dark lines across, 0 to 2"), new("curve", 1, "how round the screen is, 0 to 3"), new EffectSetting("glow", 1, "how much bright parts glow, 0 to 3")),
        new("grain", "the fine grain of film, a new one for every picture", new("size", 1.6, "of a grain, in pixels"), new("color", 0, "0: grey grain; 1: grain in all colours"), Seed),
        new("vignette", "darker corners"),
        new("sketch", "only the edges, as a pencil drawing"),
        new("flare", "a lens flare at a light, moving with it (\"color\" tints it)", new("x", 0.7, "the light"), new EffectSetting("y", 0.25, "")),
        new("streaks", "long thin rays through a light, moving with it (\"color\" tints them)", new("x", 0.7, "the light"), new("y", 0.25, ""), new("count", 2, "how many lines cross in it, 1 to 8"), new("size", 0.3, "how far they reach, as a share of the frame's width"), new EffectSetting("angle", 0, "of the first, in degrees")),
    };

    public static IReadOnlyList<string> Names { get; } = All.Select(e => e.Name).ToList();

    public static bool Has(string name) => Names.Contains(name, StringComparer.OrdinalIgnoreCase);

    private static EffectInfo? Find(string? name) => All.FirstOrDefault(e => e.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    /// <summary>True for an effect that has a point: a middle, a light, a place it comes from.</summary>
    public static bool HasPoint(string effect) => Find(effect) is { } e && e.Settings.Any(s => s.Name == "x") && e.Settings.Any(s => s.Name == "y");

    /// <summary>True for an effect that only dresses the picture, and makes text on it a little harder to read: grain, haze, old film, light round things.</summary>
    public static bool Dresses(string? effect) => effect?.ToLowerInvariant() is "film" or "tape" or "tv" or "grain" or "vignette" or "glow" or "flare" or "streaks" or "sepia" or "warm" or "cool" or "look" or "heat" or "glitch";

    /// <summary>True for an effect that runs at a "speed".</summary>
    public static bool HasSpeed(string effect) => Find(effect)?.Settings.Any(s => s.Name == "speed") == true;

    /// <summary>What is wrong with settings given to an effect, or null.</summary>
    internal static string? Problem(string? effect, IReadOnlyDictionary<string, double>? given)
    {
        if (given is null || Find(effect) is not { } e) return null;
        foreach (var (name, value) in given)
        {
            if (!e.Settings.Any(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
                return e.Settings.Length == 0 ? $"the effect \"{e.Name}\" has no settings, so \"{name}\" does nothing" : $"the effect \"{e.Name}\" has no setting \"{name}\"; it has {string.Join(", ", e.Settings.Select(s => s.Name))}";
            if (!double.IsFinite(value) || Math.Abs(value) > 100_000) return $"the setting \"{name}\" must be a number";
        }
        return null;
    }

    /// <summary>A setting's value: as given, or its usual one.</summary>
    public static double Setting(string effect, IReadOnlyDictionary<string, double>? given, string name) =>
        given is not null && given.FirstOrDefault(g => g.Key.Equals(name, StringComparison.OrdinalIgnoreCase)) is { Key: not null } g ? g.Value
        : Find(effect)?.Settings.FirstOrDefault(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase))?.Usual ?? 0;
}
