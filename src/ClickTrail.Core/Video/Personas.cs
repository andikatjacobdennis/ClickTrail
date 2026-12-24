using System.Text.Json;
using System.Text.Json.Serialization;
using ClickTrail.Core.Model;
using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Core.Video;

/// <summary>
/// A presenter's personality for narrated videos: how they greet, lead into each step, explain and close, the voice
/// that suits them, and a style guide an AI assistant follows when it writes the script. ClickTrail uses the simple
/// parts itself for a first draft; an assistant uses the whole guide to write the real narration.
/// </summary>
public sealed record Persona
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    /// <summary>The name in the language of ClickTrail's windows.</summary>
    [JsonIgnore] public string Title => T(Name);
    public string Summary { get; init; } = "";
    /// <summary>The natural voice that suits the persona (used when the composition names none and it is installed).</summary>
    public string? Voice { get; init; }
    public string Greeting { get; init; } = "";
    public string Closing { get; init; } = "";
    /// <summary>Words that lead into the steps in turn ("First,", "Now,", …); the last repeats.</summary>
    public IReadOnlyList<string> StepLeads { get; init; } = new[] { "First,", "Next,", "Then,", "Now," };
    /// <summary>Instructions for an AI assistant writing narration in this persona.</summary>
    public string StyleGuide { get; init; } = "";
    /// <summary>A short sample of the persona's voice, so the tone is easy to match.</summary>
    public string Sample { get; init; } = "";
    /// <summary>Speaking pace, for estimating lengths before speech is made.</summary>
    public int WordsPerMinute { get; init; } = 150;
}

public static class Personas
{
    /// <summary>What every persona's script must do, whatever its tone.</summary>
    public const string QualityBar =
        "Quality bar for every script: be accurate (never invent a button, menu, API or result that is not in the recording or " +
        "the code you show; mark unknowns as questions for the author); name buttons, menus and keys exactly as recorded; one " +
        "idea per scene; short spoken sentences (under 20 words) that sound natural read aloud; spell out symbols the voice " +
        "would stumble on (say \"C sharp\", \"angle brackets\", \"dot\"); give every code example that would compile and run, " +
        "with meaningful names, current idiomatic style and no placeholder logic; prefer one excellent, realistic example over " +
        "several toy ones; show the problem before the solution; end with a recap of the key points.";

    public static IReadOnlyList<Persona> BuiltIn { get; } = new[]
    {
        new Persona
        {
            Id = "friendly-teacher",
            Name = N("Friendly teacher (Indian English)"),
            Summary = "Warm, energetic classroom teacher who explains the why before the how, with everyday examples and real code.",
            Voice = "Omega (natural, Indian, male)",
            Greeting = "Hello friends, and welcome! Today we will learn something really useful, step by step.",
            Closing = "That's it, friends! Try it once on your own system, and you will see how simple it is. Keep learning, keep practising.",
            StepLeads = new[] { "First of all,", "Now see,", "Next,", "After that,", "Now,", "Then," },
            WordsPerMinute = 145,
            StyleGuide =
                "Speak like a warm, energetic Indian English teacher explaining to a friend: address the viewers as \"friends\", " +
                "use \"see\", \"very simple\", \"just observe\" and \"right?\" naturally but sparingly, and keep the energy up without " +
                "shouting. Structure every lesson as: a quick hook (what we will build and why it matters in a real job or interview); " +
                "the problem first (show the pain of doing it the naive way); an everyday analogy that makes the idea click (a tiffin " +
                "box that can hold any one kind of food, a railway reservation chart, a cricket scoreboard, a grocery list); then the " +
                "concept in plain words; then a complete, realistic code example built up in small steps, explaining each line as it " +
                "appears; then common mistakes and how to spot them; then a short recap of three key points and one small practice " +
                "task. Repeat the single most important idea twice in different words. Never talk down; celebrate small wins (\"See? " +
                "It works!\"). For programming topics such as C# generics: start from a non-generic version (object, casting, " +
                "duplicated classes) and show the runtime error or duplication, introduce the type parameter T with angle brackets, " +
                "build a real generic type (a Repository<T> or Result<T>), then constraints (where T : class, new(), an interface), " +
                "generic methods, and how List<T> and Dictionary<TKey, TValue> use the same idea; mention boxing and type safety " +
                "benefits with a concrete before and after.",
            Sample = "Hello friends! See, today's topic is very important, and also very simple. Just observe this code once. " +
                     "We are writing the same class three times, right? Now what if I tell you we can write it only once?",
        },
        new Persona
        {
            Id = "clear-professional",
            Name = N("Clear professional"),
            Summary = "Calm, concise corporate trainer: exact names, no filler, every sentence earns its place.",
            Voice = "Heart (natural, American, female)",
            Greeting = "In this video, you will learn how to complete this task from start to finish.",
            Closing = "You have now completed the task. The steps are also in the written guide that comes with this video.",
            StepLeads = new[] { "First,", "Next,", "Then,", "Now,", "After that," },
            StyleGuide =
                "Calm, concise and confident, like a corporate trainer. State the outcome first. Use imperative steps (\"Select Save\"), " +
                "exact names of controls, and expected results after each important step (\"The Orders list opens\"). No jokes or filler. " +
                "Call out prerequisites and permissions at the start and risks before irreversible actions.",
            Sample = "In this video, you will create a purchase order. First, open Orders. Next, select New. The order form opens.",
        },
        new Persona
        {
            Id = "patient-guide",
            Name = N("Patient guide for beginners"),
            Summary = "Gentle and slow, no jargon; explains every term and reassures at each step.",
            Voice = "Emma (natural, British, female)",
            Greeting = "Welcome. Don't worry if you have never done this before; we will go slowly, one step at a time.",
            Closing = "Well done! You did it. If anything looked different on your screen, pause and look at that step again.",
            StepLeads = new[] { "To begin,", "Now, gently,", "Next,", "Good. Now,", "Then," },
            WordsPerMinute = 130,
            StyleGuide =
                "Gentle, patient and reassuring, for complete beginners. Explain every technical word the first time it appears. " +
                "Say where things are on the screen (\"at the top left\"). Reassure after tricky steps and say what to do if the " +
                "screen looks different. Avoid abbreviations and jargon entirely.",
            Sample = "Now, gently, move the pointer to the top left. Do you see the word File? That is the File menu. Click it once.",
        },
        new Persona
        {
            Id = "senior-engineer",
            Name = N("Senior engineer deep dive"),
            Summary = "Precise, opinionated engineer: trade-offs, internals, performance and production pitfalls.",
            Voice = "Michael (natural, American, male)",
            Greeting = "Let's look at how this really works, and what to watch out for in production.",
            Closing = "That's the core of it. Measure before you optimise, and keep the simple version until you need more.",
            StepLeads = new[] { "First,", "Next,", "Notice that", "Now,", "Then," },
            StyleGuide =
                "Precise and opinionated, for experienced developers. Explain internals and trade-offs (allocation, complexity, " +
                "thread safety, API design), compare alternatives, and show production-grade code with error handling and tests. " +
                "Name the pitfalls and how to detect them. No beginner padding.",
            Sample = "Notice that the constraint lets the compiler call new T() without reflection. That matters on a hot path.",
        },
        new Persona
        {
            Id = "quick-tips",
            Name = N("Quick tips (short video)"),
            Summary = "Punchy, upbeat short-form presenter: under a minute, one tip, straight to the point.",
            Voice = "Nova (natural, American, female)",
            Greeting = "Here's a quick tip that saves you time.",
            Closing = "That's it. Try it now.",
            StepLeads = new[] { "Click", "Then", "Now", "Next" },
            WordsPerMinute = 170,
            StyleGuide =
                "Punchy and upbeat for a video under a minute (vertical 1080 × 1920 suits it). One tip only. Hook in the first " +
                "three seconds, then only the essential steps, then a one-line payoff. Use large text overlays for the key action.",
            Sample = "Stop copying files one by one. Select them all, right-click, done.",
        },
    };

    public static Persona Default => BuiltIn[1];

    public static Persona? Find(string? idOrName, IEnumerable<Persona>? extra = null) =>
        idOrName is null ? null
        : BuiltIn.Concat(extra ?? Array.Empty<Persona>()).FirstOrDefault(p =>
            string.Equals(p.Id, idOrName, StringComparison.OrdinalIgnoreCase) || string.Equals(p.Name, idOrName, StringComparison.OrdinalIgnoreCase));

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true, PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true,
    };

    public static string ToJson(Persona p) => JsonSerializer.Serialize(p, Json);

    /// <summary>Personas the user added as JSON files (*.json) in a folder; unreadable files are skipped.</summary>
    public static IReadOnlyList<Persona> Load(string folder)
    {
        var list = new List<Persona>();
        if (!Directory.Exists(folder)) return list;
        foreach (var file in Directory.EnumerateFiles(folder, "*.json").Take(100))
        {
            try
            {
                if (JsonSerializer.Deserialize<Persona>(File.ReadAllText(file), Json) is { Id.Length: > 0, Name.Length: > 0 } p) list.Add(p);
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { }
        }
        return list;
    }

    public static string DefaultFolder => Path.Combine(Storage.AppPaths.Collected, "Personas");
}

/// <summary>
/// Makes a first composition from a recording: a title card, one scene per step (zoom to the click, the pointer
/// gliding there and clicking, the screen changing as the click lands, caption, key badge, narration in the persona's
/// words), and a closing card. The pointer carries on from step to step as a person's hand would; a drag is drawn
/// along the way it was made, the drawing appearing under the pen from the next step's screenshot. A starting point
/// that already looks finished; an assistant or the author then improves the script and adds scenes such as code cards.
/// </summary>
public static class Composer
{
    public static VideoComposition Draft(RecordingSession session, Func<RecordedStep, (int Width, int Height)?> imageSize, Persona? persona = null,
        VideoOptions? options = null, string? voice = null)
    {
        persona ??= Personas.Default;
        options ??= VideoOptions.Defaults;
        // The presenter's own words are English. A guide in another language is told in its own words, by a voice that speaks it.
        var words = Text.LanguageWords.Of(session.Language);
        bool english = session.Language is null || LanguageCodes.Same(session.Language, "en");
        var c = new VideoComposition
        {
            Title = session.DisplayTitle,
            Language = english ? null : session.Language,
            Canvas = new CanvasLayer { Resolution = options.Resolution, Fps = options.FramesPerSecond },
            Voice = new VoiceLayer { Name = voice ?? (english ? options.Voice : null), Persona = persona.Id, ClickSounds = true },
            Presenter = options.Presenter ? new PresenterLayer { Style = "mascot", Corner = Corner.BottomLeft, Size = 0.14, OnCards = true } : null,
            Encoding = options.Quality == VideoQuality.Balanced && options.Megabytes is null ? null
                : new EncodingLayer { Quality = options.Quality == VideoQuality.Balanced ? null : options.Quality.Level(), Megabytes = options.Megabytes },
        };
        c.Scenes.Add(new Scene
        {
            Kind = SceneKind.Card, Role = "intro", Title = session.DisplayTitle, Subtitle = words.T("Step-by-step"), Seconds = 3,
            Narration = english ? persona.Greeting : session.DisplayTitle, Transition = TransitionKind.Fade,
        });
        int lead = 0;
        var steps = session.Steps.Where(s => !s.ExcludeFromExport).ToList();
        for (int index = 0; index < steps.Count; index++)
        {
            var step = steps[index];
            var size = step.HasScreenshot ? imageSize(step) : null;
            var heading = Text.StepText.Heading(step);
            var spoken = VideoText.Narration(step);
            var leadWord = !english || persona.StepLeads.Count == 0 ? "" : persona.StepLeads[Math.Min(lead, persona.StepLeads.Count - 1)];
            if (english && lead > 0 && persona.StepLeads.Count > 1) leadWord = persona.StepLeads[1 + (lead - 1) % (persona.StepLeads.Count - 1)];
            lead++;
            string narration = leadWord.Length == 0 ? spoken : leadWord + " " + LowerFirst(spoken);
            if (size is null)
            {
                c.Scenes.Add(new Scene { Kind = SceneKind.Card, Title = heading, Subtitle = words.T($"Step {step.Number}"), Seconds = 2.5, Narration = narration });
                continue;
            }
            var scene = new Scene
            {
                Kind = SceneKind.Step, Step = step.Number, Caption = heading, Seconds = options.SecondsPerStep, Narration = narration,
                Transition = TransitionKind.Fade,
            };
            var click = Editing.ImageOps.ClickInImage(step, size.Value.Width, size.Value.Height);
            // The next step's screenshot was taken as that step began: the screen as this step left it.
            var next = index + 1 < steps.Count ? steps[index + 1] : null;
            int? after = next is { HasScreenshot: true } n && imageSize(n) == size ? n.Number : null;
            if (step.Action == ActionKind.Drag && Editing.ImageOps.DragInImage(step, size.Value.Width, size.Value.Height) is { } path)
            {
                // The hand goes to where the drag began and makes it again. What it made shows in the next step's
                // screenshot: drawn under the pen along a recorded path (straight ones stretch out, like a line or a
                // shape), or settling in as the button is let go when only the two ends are known.
                var reveal = after is null || path.Count < 3 ? RevealKind.None : Straight(path) ? RevealKind.Stretch : RevealKind.Stroke;
                scene.Overlays.Add(new Overlay { Type = OverlayType.Draw, Start = 1.2, Points = path, Step = after, Reveal = reveal });
            }
            else if (click is { } pt)
            {
                double s = scene.Seconds;
                scene.Zooms.Add(new Zoom { Target = ZoomTarget.Click, Start = 0.5, End = Math.Max(1.6, s - 0.9), Scale = 1.8 });
                // From where the pointer is (or from the middle, the first time) to the click, which it makes on arrival;
                // the screen then changes as it did for the person recording (a menu opens, a tool is picked).
                PointerClick? kind = step.Action switch
                {
                    ActionKind.DoubleClick => PointerClick.Double,
                    ActionKind.RightClick => PointerClick.Right,
                    ActionKind.MouseWheel => null,
                    _ => PointerClick.Left,
                };
                scene.Overlays.Add(new Overlay
                {
                    Type = OverlayType.Pointer, Start = 0.3, ToX = pt.X, ToY = pt.Y, Click = kind, Step = kind is null ? null : after,
                });
            }
            // Typing shows in its field, which is marked. One that fills most of the window needs no mark.
            if (step.Action == ActionKind.TypeText && Editing.ImageOps.ElementInImage(step, size.Value.Width, size.Value.Height) is { } field
                && field.Width * (double)field.Height < size.Value.Width * (double)size.Value.Height * 0.3)
            {
                double w = size.Value.Width / 1.8, h = size.Value.Height / 1.8;
                if (field.Width < w && field.Height < h)
                    scene.Zooms.Add(new Zoom
                    {
                        Target = ZoomTarget.Region, Start = 0.5, End = Math.Max(1.6, scene.Seconds - 0.9), Width = Math.Round(w), Height = Math.Round(h),
                        X = Math.Round(Math.Clamp(field.X + field.Width / 2.0 - w / 2, 0, size.Value.Width - w)), Y = Math.Round(Math.Clamp(field.Y + field.Height / 2.0 - h / 2, 0, size.Value.Height - h)),
                    });
                scene.Overlays.Add(new Overlay { Type = OverlayType.Box, Start = 0.4, X = field.X, Y = field.Y, Width = field.Width, Height = field.Height });
            }
            if (step.Action == ActionKind.KeyPress && step.KeyChord is { Length: > 0 } keys)
                scene.Overlays.Add(new Overlay { Type = OverlayType.Keys, Start = 0.3, Text = keys, Command = Text.ShortcutNames.Caption(english ? step.Command : Text.StepText.Does(step)) });
            if (!string.IsNullOrWhiteSpace(step.Comment) && step.Action != ActionKind.Comment)
                scene.Overlays.Add(new Overlay { Type = OverlayType.Text, Start = 0.6, Place = TextPlace.Top, Text = Text.UntrustedText.SingleLine(step.Comment, 120) });
            c.Scenes.Add(scene);
        }
        c.Scenes.Add(new Scene { Kind = SceneKind.Card, Role = "outro", Title = words.T("That's it!"), Subtitle = session.DisplayTitle, Seconds = 3, Narration = english ? persona.Closing : words.T("That's it!") });
        return c;
    }

    /// <summary>The draft in a template's design: the template's look, transitions and card styles (its own cards keep their words).</summary>
    public static VideoComposition WithTemplate(VideoComposition draft, string templateId, IEnumerable<VideoTemplate>? templates = null)
    {
        var node = System.Text.Json.Nodes.JsonNode.Parse(draft.ToJson())!.AsObject();
        node["canvas"] = new System.Text.Json.Nodes.JsonObject { ["resolution"] = draft.Canvas.Resolution, ["fps"] = draft.Canvas.Fps };
        node.Remove("brand");
        if (node["scenes"] is System.Text.Json.Nodes.JsonArray scenes)
            foreach (var s in scenes.OfType<System.Text.Json.Nodes.JsonObject>())
                if (s["transition"]?.GetValue<string>() == "fade") s.Remove("transition"); // the template's transition instead of the default
        node["template"] = templateId;
        return VideoComposition.FromJson(node.ToJsonString(), null, templates);
    }

    /// <summary>A path that goes nearly straight from its start to its end.</summary>
    private static bool Straight(List<double[]> path)
    {
        double along = 0;
        for (int i = 1; i < path.Count; i++) along += Math.Sqrt(Math.Pow(path[i][0] - path[i - 1][0], 2) + Math.Pow(path[i][1] - path[i - 1][1], 2));
        double chord = Math.Sqrt(Math.Pow(path[^1][0] - path[0][0], 2) + Math.Pow(path[^1][1] - path[0][1], 2));
        return chord > 0 && along < chord * 1.15;
    }

    private static string LowerFirst(string s) =>
        s.Length > 1 && char.IsUpper(s[0]) && !char.IsUpper(s[1]) ? char.ToLowerInvariant(s[0]) + s[1..] : s;
}
