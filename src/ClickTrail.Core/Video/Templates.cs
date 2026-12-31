using System.Text.Json;
using System.Text.Json.Nodes;
using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Core.Video;

/// <summary>
/// How a title card is laid out. Picture: the title and its points on the left, appearing one by one, beside the
/// scene's picture (its "image") on the right. EndScreen: for the closing card only: the title at the top and room for
/// a video site's end-screen links (two videos and a subscribe button) with their labels from the card's points; it
/// lasts at least <see cref="CompositionTimeline.EndScreenSeconds"/> seconds, as end-screen links need. Chapter: the
/// card that opens a chapter, with its number large and its place in the video (3 of 7).
/// </summary>
public enum CardLayout { Centered, Left, Split, Picture, EndScreen, Chapter, Behind }

/// <summary>How a card's text arrives. Words: word by word, each rising into place from behind a line.</summary>
public enum CardAnimation { Rise, Zoom, Wipe, Typewriter, Words }

/// <summary>How a scene's caption looks.</summary>
public enum CaptionStyle { Bar, Pill, Minimal }

/// <summary>An opening, closing or section card of a template. Text may use {title}, {description}, {series}, {part}, {next} and {channel}.</summary>
public sealed class TemplateCard
{
    public string Title { get; set; } = "{title}";
    public string? Subtitle { get; set; }
    public string? Narration { get; set; }
    public double Seconds { get; set; } = 3;
    public CardLayout? Layout { get; set; }
    public CardAnimation? Animation { get; set; }
}

/// <summary>
/// A video design that can be reused and shared as a file: the canvas look, brand colours, card layout and animation,
/// caption style, transitions, and the opening, closing and section cards. A composition names it with
/// <c>"template": "id"</c>; the composition's own settings always win over the template's.
/// </summary>
public sealed class VideoTemplate
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    /// <summary>Its name and description in the language of the windows. A template of the user's own says what they wrote.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public string Title => IsOurs ? T(Name) : Name;
    [System.Text.Json.Serialization.JsonIgnore] public string About => IsOurs ? T(Description) : Description;
    private bool IsOurs => VideoTemplates.BuiltIn.Any(t => ReferenceEquals(t, this));
    public CanvasLayer Canvas { get; set; } = new();
    public BrandLayer Brand { get; set; } = new();
    /// <summary>Sound settings the design comes with (such as its sound effects); the composition's own win.</summary>
    public VoiceLayer? Voice { get; set; }
    /// <summary>Played before the first scene (unless the video already opens with an intro).</summary>
    public TemplateCard? Intro { get; set; }
    /// <summary>Played after the last scene (unless the video already ends with an outro).</summary>
    public TemplateCard? Outro { get; set; }
    /// <summary>The look of section dividers (scenes with "role": "section").</summary>
    public TemplateCard? Section { get; set; }
    /// <summary>The transition between scenes that do not choose one.</summary>
    public TransitionKind Transition { get; set; } = TransitionKind.Fade;
}

/// <summary>Where a video sits, for the {series}, {part} and {next} placeholders of a template's cards.</summary>
public sealed record TemplateContext(string? Series = null, int? Part = null, string? Next = null);

public static class VideoTemplates
{
    public static IReadOnlyList<VideoTemplate> BuiltIn { get; } = new[]
    {
        new VideoTemplate
        {
            Id = "midnight", Name = N("Midnight"), Description = N("Dark slate with gold: calm and premium. Centred titles that rise in, soft fades."),
            Canvas = new CanvasLayer { Background = "#1E293B", Background2 = "#0F172A", CardLayout = CardLayout.Centered, CardAnimation = CardAnimation.Rise },
            Brand = new BrandLayer { Accent = "#F5C23D" },
            Intro = new TemplateCard { Title = "{title}", Subtitle = "{series}", Seconds = 3 },
            Outro = new TemplateCard { Title = "Thanks for watching", Subtitle = "Next: {next}", Seconds = 4 },
            Section = new TemplateCard { Seconds = 2.5, Animation = CardAnimation.Wipe },
        },
        new VideoTemplate
        {
            Id = "studio-light", Name = N("Studio light"), Description = N("Bright, clean and friendly for business and how-to videos. Left-aligned titles, slides."),
            Canvas = new CanvasLayer { Background = "#F8FAFC", Background2 = "#E2E8F0", CardLayout = CardLayout.Left, CardAnimation = CardAnimation.Rise, CaptionStyle = CaptionStyle.Pill },
            Brand = new BrandLayer { Accent = "#2563EB" },
            Transition = TransitionKind.Slide,
            Intro = new TemplateCard { Title = "{title}", Subtitle = "{description}", Seconds = 3.5 },
            Outro = new TemplateCard { Title = "You are ready", Subtitle = "{channel}", Seconds = 3.5 },
            Section = new TemplateCard { Seconds = 2.5 },
        },
        new VideoTemplate
        {
            Id = "neon-code", Name = N("Neon code"), Description = N("Deep purple with cyan glow for programming channels. Typed titles, zoom transitions."),
            Canvas = new CanvasLayer { Background = "#1A0B2E", Background2 = "#0B0F19", CardLayout = CardLayout.Left, CardAnimation = CardAnimation.Typewriter, CaptionStyle = CaptionStyle.Minimal },
            Brand = new BrandLayer { Accent = "#22D3EE" },
            Transition = TransitionKind.Zoom,
            Intro = new TemplateCard { Title = "{title}", Subtitle = "{series} · Part {part}", Seconds = 3.5 },
            Outro = new TemplateCard { Title = "Keep coding", Subtitle = "Next: {next}", Seconds = 4 },
            Section = new TemplateCard { Seconds = 2.5, Animation = CardAnimation.Zoom },
        },
        new VideoTemplate
        {
            Id = "corporate", Name = N("Corporate"), Description = N("Navy and steel for training and onboarding. Split title cards, wipes, minimal captions."),
            Canvas = new CanvasLayer { Background = "#13315C", Background2 = "#0B2545", CardLayout = CardLayout.Split, CardAnimation = CardAnimation.Wipe, CaptionStyle = CaptionStyle.Bar, Padding = 0.05 },
            Brand = new BrandLayer { Accent = "#8DA9C4" },
            Transition = TransitionKind.Wipe,
            Intro = new TemplateCard { Title = "{title}", Subtitle = "{channel}", Seconds = 3.5 },
            Outro = new TemplateCard { Title = "Training complete", Subtitle = "{title}", Seconds = 3.5 },
            Section = new TemplateCard { Seconds = 2.5 },
        },
        new VideoTemplate
        {
            Id = "classroom", Name = N("Classroom"), Description = N("Warm charcoal and orange for teaching. Typed titles, slides; suits the friendly teacher."),
            Canvas = new CanvasLayer { Background = "#1F2937", Background2 = "#111827", CardLayout = CardLayout.Centered, CardAnimation = CardAnimation.Typewriter, CaptionStyle = CaptionStyle.Pill },
            Brand = new BrandLayer { Accent = "#F97316" },
            Transition = TransitionKind.Slide,
            Intro = new TemplateCard { Title = "{title}", Subtitle = "{series}", Seconds = 3.5 },
            Outro = new TemplateCard { Title = "Now try it yourself", Subtitle = "Next class: {next}", Seconds = 4 },
            Section = new TemplateCard { Seconds = 2.5, Animation = CardAnimation.Zoom },
        },
        new VideoTemplate
        {
            Id = "shorts", Name = N("Shorts (vertical)"), Description = N("1080 × 1920 for short vertical videos: big zooming titles, quick cuts, bold pink accent."),
            Canvas = new CanvasLayer { Width = 1080, Height = 1920, Background = "#111111", Background2 = "#000000", Padding = 0.03, CardLayout = CardLayout.Centered,
                                       CardAnimation = CardAnimation.Zoom, CaptionStyle = CaptionStyle.Pill, TransitionSeconds = 0.3 },
            Brand = new BrandLayer { Accent = "#FF3D71" },
            Transition = TransitionKind.Zoom,
            Intro = new TemplateCard { Title = "{title}", Seconds = 1.5 },
            Outro = new TemplateCard { Title = "Follow for more", Seconds = 2 },
        },
        new VideoTemplate
        {
            Id = "modern", Name = N("Modern"),
            Description = N("Deep navy with soft violet glows. Titles arrive word by word, captions light up each word as it is said, quiet whooshes, and an end screen with room for end-screen links."),
            Canvas = new CanvasLayer { Background = "#0B1020", Background2 = "#060912", Backdrop = Backdrop.Mesh, CardLayout = CardLayout.Left, CardAnimation = CardAnimation.Words,
                                       CaptionStyle = CaptionStyle.Pill, Captions = true, CaptionWords = true, TransitionSeconds = 0.6 },
            Brand = new BrandLayer { Accent = "#8B7CFF" },
            Voice = new VoiceLayer { Effects = true },
            Intro = new TemplateCard { Title = "{title}", Subtitle = "{series}", Seconds = 3 },
            Outro = new TemplateCard { Title = "Thanks for watching", Subtitle = "{channel}", Seconds = 10, Layout = CardLayout.EndScreen },
            Section = new TemplateCard { Seconds = 2.5 },
        },
    };

    public static VideoTemplate? Find(string? id, IEnumerable<VideoTemplate>? extra = null) =>
        id is null ? null : BuiltIn.Concat(extra ?? Array.Empty<VideoTemplate>()).FirstOrDefault(t =>
            string.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase) || string.Equals(t.Name, id, StringComparison.OrdinalIgnoreCase));

    public static string DefaultFolder => Path.Combine(Storage.AppPaths.Collected, "Templates");

    public static string ToJson(VideoTemplate t) => JsonSerializer.Serialize(t, VideoComposition.Json);

    /// <summary>Templates saved as JSON files (*.json) in a folder; unreadable files are skipped.</summary>
    public static IReadOnlyList<VideoTemplate> Load(string folder)
    {
        var list = new List<VideoTemplate>();
        if (!Directory.Exists(folder)) return list;
        foreach (var file in Directory.EnumerateFiles(folder, "*.json").Take(100))
        {
            try
            {
                if (JsonSerializer.Deserialize<VideoTemplate>(File.ReadAllText(file), VideoComposition.Json) is { Id.Length: > 0 } t) list.Add(t);
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { }
        }
        return list;
    }

    /// <summary>
    /// A template made from a composition someone liked: its canvas, brand, most used transition, and its opening,
    /// closing and section cards (their words become the template's, so use placeholders like {title} in them).
    /// </summary>
    public static VideoTemplate FromComposition(VideoComposition c, string id, string? name = null, string? description = null)
    {
        TemplateCard? CardOf(Scene? s) => s is null ? null : new TemplateCard
        {
            Title = s.Title ?? "{title}", Subtitle = s.Subtitle, Narration = s.Narration, Seconds = s.Seconds, Layout = s.Layout, Animation = s.Animation,
        };
        var json = JsonSerializer.Serialize(c.Canvas, VideoComposition.Json);
        var brand = JsonSerializer.Serialize(c.Brand, VideoComposition.Json);
        return new VideoTemplate
        {
            Id = id,
            Name = name ?? id,
            Description = description ?? "Made from \"" + (c.PlainTitle ?? "a video") + "\".",
            Canvas = JsonSerializer.Deserialize<CanvasLayer>(json, VideoComposition.Json)!,
            Brand = JsonSerializer.Deserialize<BrandLayer>(brand, VideoComposition.Json)!,
            Voice = c.Voice.Effects ? new VoiceLayer { Effects = true } : null,
            Transition = c.Scenes.Skip(1).GroupBy(s => s.Transition).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault(),
            Intro = CardOf(c.Scenes.FirstOrDefault(s => s.Role == "intro")),
            Outro = CardOf(c.Scenes.LastOrDefault(s => s.Role == "outro")),
            Section = CardOf(c.Scenes.FirstOrDefault(s => s.Role == "section")),
        };
    }

    /// <summary>Saves a template as a file in <paramref name="folder"/> (named by its id); returns the path.</summary>
    public static string Save(VideoTemplate template, string folder, bool overwrite)
    {
        if (string.IsNullOrWhiteSpace(template.Id) || template.Id.Any(ch => !(char.IsLetterOrDigit(ch) || ch is '-' or '_')))
            throw new ArgumentException("A template id may contain only letters, digits, - and _.");
        if (BuiltIn.Any(t => string.Equals(t.Id, template.Id, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException($"\"{template.Id}\" is a built-in template; choose another id.");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, template.Id + ".json");
        if (File.Exists(path) && !overwrite) throw new IOException(T($"A template named \"{template.Id}\" already exists."));
        Storage.ResilientIO.WriteText(path, ToJson(template));
        return path;
    }

    /// <summary>All templates: the built-in ones and those saved in the user's template folder.</summary>
    public static IReadOnlyList<VideoTemplate> All() => BuiltIn.Concat(Load(DefaultFolder)).ToList();

    /// <summary>
    /// Applies a template to a composition (as JSON, so only what the composition does not set comes from the
    /// template): canvas and brand defaults, the default transition, the opening and closing cards (added, or restyled
    /// when the video already has its own) and the look of section dividers.
    /// </summary>
    public static void Apply(JsonObject composition, VideoTemplate template, TemplateContext? context = null)
    {
        var t = JsonSerializer.SerializeToNode(template, VideoComposition.Json)!.AsObject();
        foreach (var key in new[] { "canvas", "brand", "voice" })
            if (t[key] is JsonObject d) composition[key] = JsonMerge.Merge((JsonObject)d.DeepClone(), composition[key] as JsonObject);

        if (composition["scenes"] is not JsonArray scenes) composition["scenes"] = scenes = new JsonArray();
        var transition = JsonValue.Create(JsonNamingPolicy.KebabCaseLower.ConvertName(template.Transition.ToString()));
        foreach (var s in scenes.OfType<JsonObject>())
        {
            if (!s.ContainsKey("transition")) s["transition"] = transition.DeepClone();
            if (Role(s) == "section" && template.Section is { } section) Style(s, section, composition, context, fillText: false);
        }

        if (template.Intro is { } intro)
        {
            if (scenes.OfType<JsonObject>().FirstOrDefault() is { } first && Role(first) == "intro") Style(first, intro, composition, context, fillText: false);
            else if (Fill(intro.Title, composition, context).Length > 0) scenes.Insert(0, Card(intro, "intro", composition, context));
        }
        if (template.Outro is { } outro)
        {
            if (scenes.OfType<JsonObject>().LastOrDefault() is { } last && Role(last) == "outro") Style(last, outro, composition, context, fillText: false);
            else if (Fill(outro.Title, composition, context).Length > 0) scenes.Add(Card(outro, "outro", composition, context));
        }
        composition["template"] = template.Id;
    }

    private static string? Role(JsonObject scene) => scene["role"]?.GetValue<string>()?.ToLowerInvariant();

    private static JsonObject Card(TemplateCard card, string role, JsonObject composition, TemplateContext? context)
    {
        var scene = new JsonObject { ["kind"] = "card", ["role"] = role };
        Style(scene, card, composition, context, fillText: true);
        return scene;
    }

    /// <summary>Gives a scene the card's look (and, for added cards, its text); a scene's own values are kept.</summary>
    private static void Style(JsonObject scene, TemplateCard card, JsonObject composition, TemplateContext? context, bool fillText)
    {
        scene["kind"] = "card";
        if (fillText || !scene.ContainsKey("title")) scene["title"] = Fill(card.Title, composition, context);
        if ((fillText || !scene.ContainsKey("subtitle")) && card.Subtitle is { } sub && Fill(sub, composition, context) is { Length: > 0 } s) scene["subtitle"] = s;
        if (fillText && card.Narration is { } n && Fill(n, composition, context) is { Length: > 0 } spoken) scene["narration"] = spoken;
        if (!scene.ContainsKey("seconds")) scene["seconds"] = card.Seconds;
        if (card.Layout is { } layout && !scene.ContainsKey("layout")) scene["layout"] = JsonNamingPolicy.KebabCaseLower.ConvertName(layout.ToString());
        if (card.Animation is { } animation && !scene.ContainsKey("animation")) scene["animation"] = JsonNamingPolicy.KebabCaseLower.ConvertName(animation.ToString());
    }

    /// <summary>Fills the placeholders; a line whose placeholder has no value is dropped ("Next: {next}" on the last video).</summary>
    public static string Fill(string text, JsonObject composition, TemplateContext? context)
    {
        string? Get(string key) => key switch
        {
            "title" => composition["title"]?.GetValue<string>(),
            "description" => composition["description"]?.GetValue<string>()?.Split('\n')[0],
            "channel" => (composition["brand"] as JsonObject)?["watermark"]?.GetValue<string>(),
            "series" => context?.Series,
            "part" => context?.Part?.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "next" => context?.Next,
            _ => null,
        };
        bool missing = false;
        var result = System.Text.RegularExpressions.Regex.Replace(text, @"\{(\w+)\}", m =>
        {
            var v = Get(m.Groups[1].Value);
            if (string.IsNullOrWhiteSpace(v)) missing = true;
            return v ?? "";
        });
        return missing ? "" : result.Trim();
    }
}

/// <summary>Merges JSON objects: the second's values win, nested objects are merged.</summary>
public static class JsonMerge
{
    public static JsonObject Merge(JsonObject defaults, JsonObject? own)
    {
        if (own is null) return defaults;
        foreach (var (key, value) in own)
        {
            if (value is JsonObject o && defaults[key] is JsonObject d) defaults[key] = Merge((JsonObject)d.DeepClone(), (JsonObject)o.DeepClone());
            else defaults[key] = value?.DeepClone();
        }
        return defaults;
    }
}
