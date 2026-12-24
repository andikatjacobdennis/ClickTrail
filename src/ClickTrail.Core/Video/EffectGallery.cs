using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ClickTrail.Core.Video;

/// <summary>One thing on the sheet of effects: what it is, and the moment at which it is best seen.</summary>
/// <param name="Group">Which part of the sheet it is on.</param>
/// <param name="Name">Its name, as it is written in a composition.</param>
/// <param name="Settings">The settings it is shown with, as they are written.</param>
/// <param name="Scene">Its scene in the video the sheet is made from.</param>
/// <param name="At">Seconds from the start of that scene.</param>
public sealed record EffectSample(string Group, string Name, string Settings, int Scene, double At);

/// <summary>
/// Every effect, every change of scene and every kind of thing in the air on one and the same sample scene, so they can be
/// seen side by side and chosen.
/// </summary>
public static class EffectGallery
{
    public const string Effects = "Effects on what is beneath (an element of type \"adjust\")", Changes = "From one scene to the next (\"transition\")", Air = "Things in the air (an element of type \"particles\")";

    /// <summary>Settings that show an effect at its best on the sample: at its sun, its boat or its shore.</summary>
    private static readonly Dictionary<string, (string Name, double Value)[]> Shown = new(StringComparer.Ordinal)
    {
        ["flare"] = new[] { ("x", 0.7), ("y", 0.27) }, ["streaks"] = new[] { ("x", 0.7), ("y", 0.27) }, ["spin-blur"] = new[] { ("x", 0.7), ("y", 0.27) },
        ["rush"] = new[] { ("x", 0.52), ("y", 0.64) }, ["zoom"] = new[] { ("x", 0.52), ("y", 0.64) }, ["lens"] = new[] { ("x", 0.52), ("y", 0.63) },
        ["ripple"] = new[] { ("x", 0.52), ("y", 0.64) }, ["tilt-shift"] = new[] { ("y", 0.65) },
    };

    private static string Text(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>The video the sheet is made from, with what to show of it.</summary>
    /// <param name="picture">The sample picture, as wide as it is high times sixteen ninths.</param>
    /// <param name="shader">A file with <see cref="ShaderFile.Sample"/>; without it, shader files are left out.</param>
    public static (VideoComposition Video, IReadOnlyList<EffectSample> Samples) Make(string picture, string? shader = null)
    {
        var scenes = new JsonArray();
        var samples = new List<EffectSample>();
        JsonObject Picture(double seconds, params JsonObject[] over)
        {
            var elements = new JsonArray { new JsonObject { ["type"] = "image", ["image"] = picture, ["width"] = 1, ["height"] = 1, ["behind"] = true, ["enter"] = "none" } };
            foreach (var o in over) elements.Add(o);
            return new JsonObject { ["kind"] = "card", ["seconds"] = seconds, ["transition"] = "cut", ["elements"] = elements };
        }
        void Add(string group, string name, string settings, double at, JsonObject scene)
        {
            samples.Add(new(group, name, settings, scenes.Count, at));
            scenes.Add(scene);
        }

        Add(Effects, "no effect", "the sample as it is", 0.5, Picture(1));
        foreach (var e in PixelEffects.All.Where(e => e.Name != "shader" || shader is not null))
        {
            var given = Shown.GetValueOrDefault(e.Name) ?? Array.Empty<(string, double)>();
            var adjust = new JsonObject { ["type"] = "adjust", ["effect"] = e.Name, ["enter"] = "none" };
            if (given.Length > 0) { var settings = new JsonObject(); foreach (var (name, value) in given) settings[name] = value; adjust["settings"] = settings; }
            string says = string.Join(", ", e.Settings.Select(s => $"{s.Name} {Text(given.Where(g => g.Item1 == s.Name).Select(g => (double?)g.Item2).FirstOrDefault() ?? s.Usual)}"));
            if (e.Name == "look") { adjust["look"] = new JsonObject { ["preset"] = "cinematic" }; says = "\"look\": { \"preset\": \"cinematic\" }"; }
            if (e.Name == "shader") { adjust["shader"] = shader; says = "\"shader\": \"own.hlsl\", here as if seen through water"; }
            // A glitch is seen in its first burst.
            Add(Effects, e.Name, says, e.Name == "glitch" ? 0.08 : 0.7, Picture(1, adjust));
        }
        foreach (var kind in Enum.GetValues<TransitionKind>().Where(k => k != TransitionKind.Cut && (k != TransitionKind.Shader || shader is not null)))
        {
            string name = JsonNamingPolicy.KebabCaseLower.ConvertName(kind.ToString());
            double seconds = kind == TransitionKind.Duster ? CompositionTimeline.DusterSeconds : SceneChanges.Usual(kind, CanvasLayer.UsualTransitionSeconds);
            scenes.Add(Picture(1));
            string says = "transitionSeconds " + Text(seconds) + kind switch
            {
                TransitionKind.SoftWipe => ", transitionFrom left, transitionShape line", TransitionKind.Swing or TransitionKind.Page => ", transitionFrom right", TransitionKind.Pass => ", transitionFrom left",
                TransitionKind.Ripple => ", from the last click or transitionAt", TransitionKind.Circle => ", transitionAt 0.5, 0.5", TransitionKind.Duster => ", for a board", TransitionKind.Shader => ", \"transitionShader\": \"own.hlsl\"", _ => "",
            };
            var next = new JsonObject { ["kind"] = "card", ["title"] = "The next *scene*", ["seconds"] = 2, ["transition"] = name };
            if (kind == TransitionKind.Shader) next["transitionShader"] = shader;
            Add(Changes, name, says, seconds * (kind is TransitionKind.Black or TransitionKind.White ? 0.37 : 0.45), next);
        }
        foreach (string kind in ParticleSettings.Kinds)
        {
            var full = ParticleMotion.Full(new ParticleSettings { Kind = kind });
            var element = new JsonObject { ["type"] = "particles", ["enter"] = "none", ["particles"] = new JsonObject { ["kind"] = kind } };
            if (kind is "sparks" or "sparkles" or "confetti") { element["x"] = 0.5; element["y"] = 0.6; if (kind == "sparkles") element["width"] = 0.3; }
            if (kind == "fire") { element["x"] = 0.4; element["y"] = 0.74; }
            Add(Air, kind, Usual(full), kind is "sparkles" or "confetti" ? 0.35 : 0.9, Picture(1.2, element));
        }
        var video = new JsonObject
        {
            ["schema"] = "clicktrail.video.v1", ["title"] = "Effects",
            ["canvas"] = new JsonObject { ["width"] = 1280, ["height"] = 720, ["fps"] = 30, ["progressBar"] = false, ["padding"] = 0, ["transitionSeconds"] = CanvasLayer.UsualTransitionSeconds },
            ["scenes"] = scenes,
        };
        return (VideoComposition.FromJson(video.ToJsonString()), samples);
    }

    /// <summary>What a kind of particles is made of when nothing is said: "rate 40, life 9, size 0.012, speed 0.11, angle 90".</summary>
    /// <param name="full">Settings filled in by <see cref="ParticleMotion.Full"/>.</param>
    public static string Usual(ParticleSettings full)
    {
        var said = new List<string>();
        if (full.Burst is { } burst) said.Add($"burst {burst}");
        if (full.Rate is > 0) said.Add($"rate {Text(full.Rate.Value)}");
        said.Add($"life {Text(full.Life ?? 0)}"); said.Add($"size {Text(full.Size ?? 0)}"); said.Add($"speed {Text(full.Speed ?? 0)}"); said.Add($"angle {Text(full.Angle ?? 0)}"); said.Add($"spread {Text(full.Spread ?? 0)}");
        if (full.Pull is { } pull && pull != 0) said.Add($"pull {Text(pull)}");
        if (full.Swirl is > 0) said.Add($"swirl {Text(full.Swirl.Value)}");
        said.Add("from " + full.From);
        return string.Join(", ", said);
    }
}
