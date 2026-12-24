using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace ClickTrail.Core.Video;

/// <summary>
/// How far the video is. Bar: a thin bar along the bottom. Chapters: that bar in pieces, one for each chapter. Ring: a
/// small ring at the top left that fills as the video plays, beside the chapter's name.
/// </summary>
public enum ProgressStyle { Bar, Chapters, Ring }

public sealed partial class CanvasLayer
{
    /// <summary>How the progress is shown while "progressBar" is on.</summary>
    public ProgressStyle Progress { get; set; } = ProgressStyle.Bar;
    /// <summary>A band of light passes over a card's title as it lands.</summary>
    public bool TitleSweep { get; set; }
    /// <summary>Two colours that run across a card's title from left to right.</summary>
    public List<string>? TitleColors { get; set; }
    /// <summary>How things arrive and move when they do not say so themselves (an easing: see "ease" of a movement).</summary>
    public Ease? Ease { get; set; }
    /// <summary>The camera goes from one point of interest to the next on a gentle curve instead of a straight line.</summary>
    public bool CurvedMoves { get; set; }

    /// <summary>True when a sign with the chapter's name stands at the top left.</summary>
    [JsonIgnore] public bool ShowsSign => Signpost || ProgressBar && Progress == ProgressStyle.Ring;
}

public sealed partial class Scene
{
    /// <summary>A band of light over this card's title as it lands; left out: "canvas.titleSweep".</summary>
    public bool? TitleSweep { get; set; }
    /// <summary>Two colours across this card's title; left out: "canvas.titleColors".</summary>
    public List<string>? TitleColors { get; set; }
}

/// <summary>
/// The feel of a whole video in one word ("style"): how things move, how scenes change, what lies behind them and which
/// sounds go with them, chosen to fit together. What the composition says itself always wins.
/// </summary>
public static class VideoStyles
{
    public static readonly IReadOnlyList<(string Name, string What)> All = new[]
    {
        ("calm", "slow, soft movements that land gently, long fades, soft glows behind, no sound effects"),
        ("lively", "quick movements that land softly, titles word by word with a light over them, slides and a circle at each chapter, sound effects"),
        ("plain", "little movement, straight cuts, a plain background, no sound effects"),
    };

    public static IEnumerable<string> Names => All.Select(s => s.Name);

    /// <summary>Gives the composition the style's values wherever it has none of its own.</summary>
    public static void Apply(JsonObject root, string style)
    {
        string name = style.Trim().ToLowerInvariant();
        var (canvas, voice, change, chapter) = name switch
        {
            "calm" => ("""{ "transitionSeconds": 0.9, "cardAnimation": "rise", "backdrop": "mesh", "ease": "smooth", "curvedMoves": true }""", """{ "effects": false }""", "fade", "fade"),
            "lively" => ("""{ "transitionSeconds": 0.45, "cardAnimation": "words", "backdrop": "stage", "ease": "snap", "curvedMoves": true, "titleSweep": true, "progress": "chapters", "codeGlow": true }""", """{ "effects": true, "movementSounds": true }""", "slide", "circle"),
            "plain" => ("""{ "transitionSeconds": 0.3, "cardAnimation": "rise", "backdrop": "gradient", "ease": "out" }""", """{ "effects": false }""", "cut", "fade"),
            _ => throw new InvalidDataException($"\"style\" must be {string.Join(", ", Names)}, not \"{style}\"."),
        };
        Fill(root, "canvas", (JsonObject)JsonNode.Parse(canvas)!);
        Fill(root, "voice", (JsonObject)JsonNode.Parse(voice)!);
        string? before = null;
        foreach (var scene in Get(root, "scenes") as JsonArray ?? new JsonArray())
        {
            if (scene is not JsonObject s) continue;
            var named = Get(s, "chapter") is JsonValue v && v.TryGetValue<string>(out var text) && !string.IsNullOrWhiteSpace(text) ? text.Trim() : null;
            bool starts = named is not null && named != before;
            before = named ?? before;
            if (Get(s, "transition") is null) s["transition"] = starts ? chapter : change;
        }
    }

    private static JsonNode? Get(JsonObject o, string name) => o.FirstOrDefault(p => p.Key.Equals(name, StringComparison.OrdinalIgnoreCase)).Value;

    private static void Fill(JsonObject root, string part, JsonObject values)
    {
        if (Get(root, part) is not JsonObject own) root[part] = own = new JsonObject();
        foreach (var (key, value) in values.ToList())
            if (!own.Any(p => p.Key.Equals(key, StringComparison.OrdinalIgnoreCase))) own[key] = value?.DeepClone();
    }
}
