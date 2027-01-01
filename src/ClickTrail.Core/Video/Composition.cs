using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using ClickTrail.Core.Model;

namespace ClickTrail.Core.Video;

/// <summary>
/// A video described in layers, the way a video editor holds it: a canvas, then scenes in order. Each scene shows a
/// recorded step's screenshot, an image, a title card or a code card, with a voice-over, camera zooms, timed overlays
/// (boxes, arrows, highlights, spotlights, blur, text call-outs, click ripples, an animated pointer, key badges) and a
/// transition into it; the brand (accent colour, logo, watermark) and background music lie on top and below.
/// <para>It is plain JSON (schema <see cref="SchemaId"/>), so any program or AI assistant can write one and ClickTrail
/// renders it. Times are seconds from the start of the scene; positions are screenshot pixels for step scenes.</para>
/// </summary>
public sealed partial class VideoComposition
{
    public const string SchemaId = "clicktrail.video.v1";

    /// <summary>
    /// How the video changes into a scene: its own transition, or a cut when it is a diagram that follows on from the
    /// diagram before (zooming into or out of a box, or a new version), whose first moment carries on from that one.
    /// </summary>
    public TransitionKind TransitionInto(int scene) =>
        scene > 0 && scene < Scenes.Count && Diagrams.FollowsOn(Scenes[scene], Scenes[scene - 1]) ? TransitionKind.Cut
        : Boards.GoesOn(this, scene) && Scenes[scene].Transition != TransitionKind.Cut ? TransitionKind.Fade   // the board stands still
        : Scenes[scene].Transition;

    [JsonPropertyName("schema")] public string Schema { get; set; } = SchemaId;
    public string? Title { get; set; }
    /// <summary>The title without its accent and highlight marks (see <see cref="TitleMarks"/>): for everything outside the picture.</summary>
    [JsonIgnore] public string? PlainTitle => Title is null ? null : TitleMarks.Plain(Title);
    /// <summary>The design applied (a template id); its settings fill in what the composition does not set.</summary>
    public string? Template { get; set; }
    /// <summary>The video's description (for the video site); chapter times are added to it when saved.</summary>
    public string? Description { get; set; }
    public List<string>? Tags { get; set; }
    /// <summary>The recording the step scenes come from (a .ctrail path), when rendered on its own.</summary>
    public string? Recording { get; set; }
    public CanvasLayer Canvas { get; set; } = new();
    public VoiceLayer Voice { get; set; } = new();
    public BrandLayer Brand { get; set; } = new();
    public MusicLayer? Music { get; set; }
    /// <summary>A presenter character in a corner who moves with the voice while it speaks.</summary>
    public PresenterLayer? Presenter { get; set; }
    /// <summary>The colour and finish of the whole video (a scene can have its own instead). Off unless given.</summary>
    public LookLayer? Look { get; set; }
    /// <summary>Fixes for every scene's screenshot or picture (a scene can have its own instead). Off unless given.</summary>
    public PictureFix? Fix { get; set; }
    /// <summary>How the video is coded (H.264 or HEVC, a bit rate or a quality). Off unless given.</summary>
    public EncodingLayer? Encoding { get; set; }
    /// <summary>Links for the description (each a "text" and a "url").</summary>
    public List<VideoLink>? Links { get; set; }
    /// <summary>When to show the video site's cards (links to other videos or pages): their times are written out to copy.</summary>
    public List<CardCue>? Cards { get; set; }
    /// <summary>Credits for the description beyond those given with the music, pictures and sounds, one line each.</summary>
    public List<string>? Credits { get; set; }
    /// <summary>Up to three thumbnails to make and compare; the first is the video's cover picture.</summary>
    public List<ThumbnailSpec>? Thumbnails { get; set; }
    /// <summary>The language the narration is written in ("en" unless given): for the caption files and the sound track's label.</summary>
    public string? Language { get; set; }
    /// <summary>The feel of the whole video: "calm", "lively" or "plain" (see <see cref="VideoStyles"/>). What the composition sets itself wins.</summary>
    public string? Style { get; set; }
    /// <summary>The voices of a video with more than one: each scene's "speaker" names one; captions name who speaks.</summary>
    public List<SpeakerLayer>? Speakers { get; set; }
    /// <summary>Other languages the narration is spoken in, each as its own sound track (the words from each scene's "translations").</summary>
    public List<LanguageLayer>? Languages { get; set; }
    /// <summary>The best moment shown first as a hook, then the intro.</summary>
    public ColdOpen? ColdOpen { get; set; }
    /// <summary>A recap card before the closing card, made from the chapter titles.</summary>
    public RecapCard? Recap { get; set; }
    /// <summary>Key terms: each shown in a small label the first time it is said, and listed in name.glossary.txt.</summary>
    public List<KeyTerm>? Terms { get; set; }
    /// <summary>Who the video is for ("Beginner"): shown on the opening card with the video's length.</summary>
    public string? Level { get; set; }
    /// <summary>What to know first ("variables", "if statements"): listed on the opening card under the level.</summary>
    public List<string>? Needs { get; set; }
    /// <summary>A card after the intro with what the viewer will be able to do, ticked off one by one before the closing card.</summary>
    public GoalsCard? Goals { get; set; }
    /// <summary>Also a cheat sheet beside the video (name.cheatsheet.pdf): its goals, key terms, code, commands and questions.</summary>
    public bool CheatSheet { get; set; }
    /// <summary>Also practice files beside the video (the name.practice folder): a start and a solution for each gap, bug and task.</summary>
    public bool Practice { get; set; }
    /// <summary>Also a small copy of the video beside it (name.review.mp4), for a quick look on a phone.</summary>
    public bool ReviewCopy { get; set; }
    /// <summary>Also one picture with a frame of every scene (name.contact.png), to see the look of the whole video at a glance.</summary>
    public bool ContactSheet { get; set; }
    /// <summary>Secrets of the whole video: names, or names with their values. Only the names are ever shown (see <see cref="Secret"/>).</summary>
    [JsonConverter(typeof(SecretListConverter))] public List<Secret>? Secrets { get; set; }
    public List<Scene> Scenes { get; set; } = new();
    /// <summary>Names in the JSON it was read from that mean nothing here (a spelling slip, say), a sentence each.</summary>
    [JsonIgnore] public IReadOnlyList<string> Unknown { get; private set; } = Array.Empty<string>();

    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.KebabCaseLower) },
    };

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    private static System.Text.Json.Nodes.JsonNode? Named(System.Text.Json.Nodes.JsonNode? node, string name) =>
        (node as System.Text.Json.Nodes.JsonObject)?.FirstOrDefault(p => p.Key.Equals(name, StringComparison.OrdinalIgnoreCase)).Value;

    /// <summary>
    /// Reads a composition and applies its template (built-in, or saved in the user's template folder; see
    /// <see cref="VideoTemplates"/>). Throws <see cref="InvalidDataException"/> with a readable reason when it is not one.
    /// </summary>
    public static VideoComposition FromJson(string json, TemplateContext? context = null, IEnumerable<VideoTemplate>? templates = null)
    {
        VideoComposition? c;
        string written = json;
        var node = JsonFault.Nodes(json, "The video composition");
        try
        {
            // Before the template: what the composition says wins, then its style, then its template.
            if (node is System.Text.Json.Nodes.JsonObject styled && styled["style"] is { } feel)
            {
                VideoStyles.Apply(styled, feel is System.Text.Json.Nodes.JsonValue fv && fv.TryGetValue<string>(out var word) ? word : throw new InvalidDataException("\"style\" must be a word: " + string.Join(", ", VideoStyles.Names) + "."));
                json = styled.ToJsonString();
            }
            if (node is System.Text.Json.Nodes.JsonObject obj && obj["template"] is { } named
                && (named is System.Text.Json.Nodes.JsonValue v && v.TryGetValue<string>(out var id) ? id : throw new InvalidDataException("\"template\" must be a template id (text).")) is { Length: > 0 })
            {
                var template = VideoTemplates.Find(id, templates ?? VideoTemplates.Load(VideoTemplates.DefaultFolder))
                               ?? throw new InvalidDataException($"There is no video template \"{id}\". Templates: " +
                                   string.Join(", ", VideoTemplates.BuiltIn.Select(t => t.Id)) + " and any saved in " + VideoTemplates.DefaultFolder + ".");
                VideoTemplates.Apply(obj, template, context);
                json = obj.ToJsonString();
            }
            c = JsonSerializer.Deserialize<VideoComposition>(json, Json);
            if (c is not null) c.Unknown = UnknownNames.Find(node, typeof(VideoComposition));
            // A light background given alone goes to a slightly darker shade of itself, never to the usual dark one.
            if (c is { Canvas.Background: { Length: > 0 } paper } && Colour.Parse(paper) is not null && Named(node, "canvas") is System.Text.Json.Nodes.JsonObject canvas
                && canvas.Any(p => p.Key.Equals("background", StringComparison.OrdinalIgnoreCase)) && !canvas.Any(p => p.Key.Equals("background2", StringComparison.OrdinalIgnoreCase))
                && FigureInks.Contrast(paper, "#000000") > FigureInks.Contrast(paper, "#FFFFFF"))
                c.Canvas.Background2 = FigureInks.Mix(paper, "#000000", 0.06);
        }
        catch (JsonException ex) { throw JsonFault.Of("The video composition", ex, written, ReferenceEquals(json, written) ? null : typeof(VideoComposition)); }
        // A value of the wrong kind where a template reads it ("title": 3): a readable reason, not a crash.
        catch (InvalidOperationException ex) { throw new InvalidDataException("The video composition has a value of the wrong kind: " + ex.Message, ex); }
        if (c is null) throw new InvalidDataException("The video composition is empty.");
        // JSON may say null (or leave a null in a list) where a value is expected: such gaps get the defaults, so
        // nothing further on has to guard against them and no frame fails to draw.
        c.Schema ??= "";
        c.Canvas ??= new();
        c.Canvas.Resolution ??= "Full HD";
        c.Canvas.Background ??= "#1E293B";
        c.Voice ??= new();
        c.Brand ??= new();
        c.Brand.Accent ??= "#F5C23D";
        if (c.Music is not null) c.Music.File ??= "";
        if (c.Presenter is not null) c.Presenter.Image ??= "";
        if (c.Voice.Pronounce is { } said)
            foreach (var key in said.Where(p => p.Value is null).Select(p => p.Key).ToList()) said.Remove(key);
        c.Terms?.RemoveAll(t => t is null);
        foreach (var term in c.Terms ?? new()) { term.Term ??= ""; term.Meaning ??= ""; }
        // The same for the video's own lists: tags, credits, links, cards, thumbnails, speakers and languages.
        c.Tags?.RemoveAll(t => t is null);
        c.Credits?.RemoveAll(t => t is null);
        c.Links?.RemoveAll(l => l is null);
        foreach (var l in c.Links ?? new()) { l.Text ??= ""; l.Url ??= ""; }
        c.Cards?.RemoveAll(k => k is null);
        foreach (var k in c.Cards ?? new()) k.Text ??= "";
        c.Thumbnails?.RemoveAll(t => t is null);
        c.Speakers?.RemoveAll(s => s is null);
        foreach (var s in c.Speakers ?? new()) s.Name ??= "";
        c.Languages?.RemoveAll(l => l is null);
        foreach (var l in c.Languages ?? new()) l.Code ??= "";
        c.Scenes ??= new();
        c.Scenes.RemoveAll(s => s is null);
        Courses.Clean(c);
        AccessCopies.Clean(c);
        Boards.Clean(c);
        Footages.Clean(c);
        foreach (var s in c.Scenes) { s.VoiceCuts?.RemoveAll(x => x is null); s.WordTimes?.RemoveAll(x => x is null); }
        foreach (var s in c.Scenes) { s.Hotspots?.RemoveAll(h => h is null); foreach (var h in s.Hotspots ?? new()) h.Text ??= ""; }
        var formulae = SpokenChemistry.ShownIn(c);
        foreach (var s in c.Scenes)
        {
            SceneFamilies.Clean(s);
            // A formula between dollar signs is said in words, and its caption reads right ("a² + b²").
            s.Narration = SpokenMath.InNarration(s.Narration, c.Voice);
            if (formulae is not null) s.Narration = SpokenChemistry.InNarration(s.Narration, formulae);
            s.Zooms ??= new();
            s.Overlays ??= new();
            s.Nodes ??= new();
            s.Edges ??= new();
            s.Points ??= new();
            s.Sounds ??= new();
            s.Sounds.RemoveAll(x => x is null);
            s.Freezes ??= new();
            s.Freezes.RemoveAll(x => x is null);
            s.SpeedUps ??= new();
            s.SpeedUps.RemoveAll(x => x is null);
            s.Steps ??= new();
            s.Steps.RemoveAll(x => x is null);
            foreach (var step in s.Steps)
            {
                step.Output?.RemoveAll(l => l is null);
                step.Stack?.RemoveAll(f => f is null);
                step.Heap?.RemoveAll(o => o is null);
                step.Statics?.RemoveAll(v => v is null);
                foreach (var v in step.Statics ?? new()) v.Name ??= "";
                foreach (var f in step.Stack ?? new())
                {
                    f.Name ??= "";
                    f.Variables ??= new();
                    f.Variables.RemoveAll(v => v is null);
                    foreach (var v in f.Variables) v.Name ??= "";
                }
                foreach (var o in step.Heap ?? new())
                {
                    o.Id ??= "";
                    o.Type ??= "";
                    o.Fields ??= new();
                    o.Fields.RemoveAll(v => v is null);
                    foreach (var v in o.Fields) v.Name ??= "";
                }
            }
            s.Focus ??= new();
            s.Focus.RemoveAll(x => x is null);
            s.Zooms.RemoveAll(z => z is null);
            s.Overlays.RemoveAll(o => o is null);
            s.Nodes.RemoveAll(n => n is null);
            s.Edges.RemoveAll(e => e is null);
            s.Points.RemoveAll(p => p is null);
            foreach (var p in s.Points) p.Text ??= "";
            foreach (var n in s.Nodes)
            {
                n.Id ??= "";
                n.Title ??= "";
                n.Lines ??= new();
                n.Lines.RemoveAll(l => l is null);
                n.Highlights ??= new();
                n.Highlights.RemoveAll(h => h is null);
            }
            foreach (var e in s.Edges)
            {
                e.From ??= "";
                e.To ??= "";
            }
            s.Elements?.RemoveAll(e => e is null);
            foreach (var e in s.Elements ?? new())
            {
                e.Items?.RemoveAll(x => x is null);
                e.Labels?.RemoveAll(x => x is null);
                e.Moves?.RemoveAll(x => x is null);
                e.Follow?.RemoveAll(x => x is null);
                e.Phrases?.RemoveAll(x => x is null);
            }
            s.Markers?.RemoveAll(m => m is null);
            s.HitStops?.RemoveAll(h => h is null);
            s.Camera?.Moves?.RemoveAll(m => m is null);
            s.Camera?.Jolts?.RemoveAll(j => j is null);
            if (s.Shot is { } shot)
            {
                shot.Name ??= "";
                shot.Items?.RemoveAll(x => x is null);
                shot.Items2?.RemoveAll(x => x is null);
                shot.Labels?.RemoveAll(x => x is null);
            }
        }
        SecretText.Hide(c);
        return c;
    }

    /// <summary>Everything wrong with the composition, in words a person (or an assistant) can act on.</summary>
    public IEnumerable<string> Validate(Func<int, bool>? stepHasScreenshot = null)
    {
        if (Schema != SchemaId) yield return $"\"schema\" must be \"{SchemaId}\".";
        foreach (var problem in SecretText.Problems(this)) yield return problem;
        if (Canvas.Width is not null || Canvas.Height is not null)
        {
            if (!Canvas.ForPreview && (Canvas.Width is not (>= 320 and <= 7680) || Canvas.Height is not (>= 240 and <= 4320)))
                yield return "A custom canvas needs \"width\" 320 to 7680 and \"height\" 240 to 4320.";
            else if (Canvas.Width % 2 != 0 || Canvas.Height % 2 != 0)
                yield return "The canvas width and height must be even numbers.";
        }
        else if (!VideoResolution.Presets.Any(p => string.Equals(p.Name, Canvas.Resolution, StringComparison.OrdinalIgnoreCase)))
            yield return "\"canvas.resolution\" must be one of: " + string.Join(", ", VideoResolution.Presets.Select(p => p.Name)) + ".";
        if (!VideoOptions.FrameRates.Contains(Canvas.Fps)) yield return "\"canvas.fps\" must be 15, 24, 30 or 60.";
        if (Encoding?.Quality is < 1 or > 100) yield return "\"encoding.quality\" must be 1 to 100.";
        if (Encoding?.Megabytes is { } megabytes && !(megabytes is >= SizeLimit.Least and <= SizeLimit.Most))
            yield return "\"encoding.megabytes\" is the most the video's file may take, in megabytes: 0.5 or more, such as 25.";
        if (Thumbnails is { Count: > 3 }) yield return "Give at most three \"thumbnails\" to compare.";
        foreach (var (thumb, n) in (Thumbnails ?? new List<ThumbnailSpec>()).Select((x, i) => (x, i + 1)))
        {
            if (thumb.Scene is { } ts && (ts < 1 || ts > Scenes.Count)) yield return $"Thumbnail {n}: \"scene\" must be 1 to {Scenes.Count}.";
            if (thumb.Crop is { } crop && (crop.Width <= 0 || crop.Height <= 0)) yield return $"Thumbnail {n}: \"crop\" needs a width and height above 0.";
        }
        foreach (var (card, n) in (Cards ?? new List<CardCue>()).Select((x, i) => (x, i + 1)))
        {
            if (card.Scene is { } cs && (cs < 1 || cs > Scenes.Count)) yield return $"Card {n}: \"scene\" must be 1 to {Scenes.Count}.";
            if (card.At < 0) yield return $"Card {n}: \"at\" must be 0 or more seconds.";
            if (string.IsNullOrWhiteSpace(card.Text)) yield return $"Card {n} needs a \"text\" saying what it is for.";
        }
        foreach (var link in Links ?? new List<VideoLink>())
            if (string.IsNullOrWhiteSpace(link.Url)) yield return "Every link needs a \"url\".";
        if (Canvas.Padding is < 0 or > 0.3) yield return "\"canvas.padding\" must be between 0 and 0.3.";
        if (Canvas.TransitionSeconds is < 0.1 or > 3) yield return "\"canvas.transitionSeconds\" must be between 0.1 and 3.";
        foreach (var colour in new[] { ("canvas.background", Canvas.Background), ("canvas.background2", Canvas.Background2), ("brand.accent", Brand.Accent) })
            if (colour.Item2 is { } v && Colour.Parse(v) is null) yield return $"\"{colour.Item1}\" must be a colour like \"#1E293B\".";
        if (Music is { } m && (m.Volume is < 0 or > 1)) yield return "\"music.volume\" must be between 0 and 1.";
        if (Music is { } mc && (mc.Crossfade is < 0 or > 10)) yield return "\"music.crossfade\" must be 0 to 10 seconds.";
        if (Music is { } ms && ms.File.Length == 0 && !MusicBed.Styles.Contains(ms.Style ?? "", StringComparer.OrdinalIgnoreCase))
            yield return "\"music\" needs a \"file\" (a WAV) or a \"style\": " + string.Join(" or ", MusicBed.Styles) + ".";
        if (Voice.Pace is < 0.5 or > 2) yield return "\"voice.pace\" must be between 0.5 and 2.";
        foreach (var problem in CaptionProblems()) yield return problem;
        foreach (var problem in CuttingProblems()) yield return problem;
        foreach (var problem in Courses.Problems(this)) yield return problem;
        foreach (var problem in PlayerPage.Problems(this)) yield return problem;
        foreach (var problem in AccessCopies.Problems(this)) yield return problem;
        foreach (var problem in Boards.Problems(this)) yield return problem;
        foreach (var problem in Footages.Problems(this)) yield return problem;
        foreach (var problem in RecordingEdits.Problems(this)) yield return problem;
        foreach (var problem in LessonProblems()) yield return problem;
        for (int i = 0; i < Scenes.Count; i++)
            foreach (var problem in Elements.Problems(this, Scenes[i], $"Scene {i + 1}", stepHasScreenshot)) yield return problem;
        foreach (var problem in MarkerProblems()) yield return problem;
        if (Canvas.Light is < 0 or > 180) yield return "\"canvas.light\" must be 0 to 180 degrees: the way shadows fall (90 is straight down).";
        foreach (var (name, file) in Canvas.Fonts ?? new())
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(file) || Path.GetExtension(file).ToLowerInvariant() is not (".ttf" or ".otf" or ".ttc"))
                yield return $"\"canvas.fonts\": \"{name}\" needs a font file (TTF or OTF), not \"{file}\".";
        if (NumberStyle.Read(Canvas.Numbers) is null) yield return $"\"canvas.numbers\" must be one of: {string.Join(", ", NumberStyle.Names)}.";
        if (Scenes.Sum(s => s.HitStops?.Count ?? 0) > HitStops.Most) yield return $"A hit-stop is for the strongest moments: use at most {HitStops.Most} in a video.";
        if (Voice.Pause is < 0 or > 10) yield return "\"voice.pause\" must be 0 to 10 seconds.";
        if (Voice.CodePace is < 0.75 or > 1) yield return "\"voice.codePace\" must be between 0.75 and 1.";
        foreach (var problem in ChapterMusic.Problems(this)) yield return problem;
        if (Voice.ClickVolume is < 0 or > 1) yield return "\"voice.clickVolume\" must be between 0 and 1.";
        if (Canvas.CornerRadius is < 0 or > 60) yield return "\"canvas.cornerRadius\" must be 0 to 60 pixels.";
        if (Canvas.CardLayout == CardLayout.EndScreen)
            yield return "\"canvas.cardLayout\" cannot be \"end-screen\": give \"layout\": \"end-screen\" to the closing card only.";
        foreach (var problem in PictureWork.Problems(this)) yield return problem;
        if (Canvas.CardLayout == CardLayout.Behind) yield return "\"canvas.cardLayout\" cannot be \"behind\": give \"layout\": \"behind\" to the card whose title stands in a picture.";
        if (Canvas.CardLayout == CardLayout.Chapter) yield return "\"canvas.cardLayout\" cannot be \"chapter\": give \"layout\": \"chapter\" to the card that opens each chapter.";
        if (Canvas.Ease?.Problem() is { } easing) yield return "\"canvas.ease\": " + easing + ".";
        if (Canvas.AccentGlow is not (>= 0 and <= 1)) yield return "\"canvas.accentGlow\" must be 0 to 1.";
        for (int i = 0; i < Scenes.Count; i++) if (Scenes[i].AccentGlow is not (null or (>= 0 and <= 1))) yield return $"Scene {i + 1}: \"accentGlow\" must be 0 to 1.";
        foreach (var (where, two) in Scenes.Select((s, i) => ($"Scene {i + 1}: \"titleColors\"", s.TitleColors)).Prepend(("\"canvas.titleColors\"", Canvas.TitleColors)))
            if (two is not null && (two.Count != 2 || two.Any(x => Colour.Parse(x) is null))) yield return $"{where} must be two colours like [\"#38BDF8\", \"#EC4899\"].";
        if (Presenter is { IsMascot: false } pr && string.IsNullOrWhiteSpace(pr.Image))
            yield return "\"presenter\" needs \"style\": \"mascot\" (the built-in 3D character) or an \"image\" (a PNG).";
        if (Presenter?.Shirt is { } shirt && Colour.Parse(shirt) is null) yield return "\"presenter.shirt\" must be a colour like \"#2563EB\".";
        foreach (var problem in LookProblems("look", Look)) yield return problem;
        foreach (var problem in FixProblems("fix", Fix)) yield return problem;
        foreach (var problem in FixProblems("presenter.fix", Presenter?.Fix)) yield return problem;
        foreach (var (s, i) in Scenes.Select((s, i) => (s, i)))
            if (s.Pace is < 0.5 or > 2) yield return $"Scene {i + 1}: \"pace\" must be between 0.5 and 2.";
        if (Scenes.Count == 0) yield return "Add at least one scene.";
        for (int i = 0; i < Scenes.Count; i++)
        {
            var s = Scenes[i];
            string at = $"Scene {i + 1}";
            if (s.Seconds is < 0.5 or > 600) yield return $"{at}: \"seconds\" must be 0.5 to 600.";
            foreach (var problem in SceneChanges.Problems(s)) yield return $"{at}: {problem}";
            foreach (var problem in VoiceMarks.Problems(s.Narration)) yield return $"{at}: narration: {problem}";
            foreach (var problem in SpokenMath.Problems(s.Narration)) yield return $"{at}: {problem}";
            foreach (var problem in MathInText.Problems(s)) yield return $"{at}: {problem}.";
            foreach (var problem in SceneExtras.Problems(s, at)) yield return problem;
            foreach (var problem in PictureWork.Problems(this, s, at)) yield return problem;
            // Times inside a scene: none before its start, none past the longest a scene may last.
            if (s.NarrationStart is < 0 or > 60) yield return $"{at}: \"narrationStart\" must be 0 to 60 seconds.";
            if (s.PauseAfter is < 0 or > 30) yield return $"{at}: \"pauseAfter\" must be 0 to 30 seconds.";
            if (s.Countdown is < 0 or > MaxSceneSeconds) yield return $"{at}: \"countdown\" must be 0 to 600 seconds.";
            if (s.TypingSeconds is < 0 or > MaxSceneSeconds) yield return $"{at}: \"typingSeconds\" must be 0 to 600 seconds.";
            if (s.Points.Any(p => p.Start is < 0 or > MaxSceneSeconds)) yield return $"{at}: a point's \"start\" must be 0 to 600 seconds.";
            if (s.Nodes.Any(n => n.Appear is < 0 or > MaxSceneSeconds) || s.Edges.Any(e => e.Appear is < 0 or > MaxSceneSeconds))
                yield return $"{at}: \"appear\" must be 0 to 600 seconds.";
            // A zoom may start before its scene (say -2): the camera is then already in on the first frame, a close-up
            // carried on from the scene before.
            if (s.Zooms.Any(z => z.Start is < -MaxSceneSeconds or > MaxSceneSeconds || z.End is > MaxSceneSeconds || z.Ease is < 0 or > 10))
                yield return $"{at}: a zoom's times must be -600 to 600 seconds (below 0: already in on the first frame), and \"ease\" 0 to 10.";
            if (s.Overlays.Any(o => o.Start > MaxSceneSeconds || o.End is > MaxSceneSeconds)) yield return $"{at}: an overlay's times must be 0 to 600 seconds.";
            foreach (var problem in LookProblems("look", s.Look)) yield return $"{at}: {problem}";
            foreach (var problem in FixProblems("fix", s.Fix)) yield return $"{at}: {problem}";
            if (s.Music is { } choice && !MusicLayer.IsNone(choice) && !MusicBed.Styles.Contains(choice, StringComparer.OrdinalIgnoreCase))
                yield return $"{at}: \"music\" must be \"none\" or a style: " + string.Join(", ", MusicBed.Styles) + ".";
            foreach (var sound in s.Sounds)
            {
                bool effect = !string.IsNullOrWhiteSpace(sound.Effect), file = !string.IsNullOrWhiteSpace(sound.File);
                if (effect == file) yield return $"{at}: a sound needs either \"effect\" (" + string.Join(", ", SoundEffects.Names) + ") or \"file\" (a sound file), not both.";
                else if (effect && !SoundEffects.Names.Contains(sound.Effect!, StringComparer.OrdinalIgnoreCase))
                    yield return $"{at}: \"{sound.Effect}\" is not a sound effect; use one of " + string.Join(", ", SoundEffects.Names) + ".";
                if (sound.At is < 0 or > MaxSceneSeconds) yield return $"{at}: a sound's \"at\" must be 0 to 600 seconds.";
                if (sound.Volume is < 0 or > 2) yield return $"{at}: a sound's \"volume\" must be 0 to 2 (1 is its normal level).";
                if (sound.Pan is < -1 or > 1) yield return $"{at}: a sound's \"pan\" must be -1 (left) to 1 (right).";
            }
            foreach (var problem in SceneFamilies.Problems(s, at)) yield return problem;
            switch (s.Kind)
            {
                case SceneKind.Step when s.Step is null:
                    yield return $"{at}: a step scene needs \"step\" (the step number).";
                    break;
                case SceneKind.Step when stepHasScreenshot is not null && !stepHasScreenshot(s.Step!.Value):
                    yield return $"{at}: step {s.Step} has no screenshot (use a card scene instead).";
                    break;
                case SceneKind.Footage: break;   // see Footages.Problems
                case SceneKind.Image when string.IsNullOrWhiteSpace(s.Image):
                    yield return $"{at}: an image scene needs \"image\" (a PNG or JPEG path).";
                    break;
                case SceneKind.Code when string.IsNullOrWhiteSpace(s.Code):
                    yield return $"{at}: a code scene needs \"code\".";
                    break;
                case SceneKind.Card when string.IsNullOrWhiteSpace(s.Title):
                    if (Video.Elements.Of(s).Count == 0) yield return $"{at}: a card scene needs \"title\" (or \"elements\" of its own).";
                    break;
                case SceneKind.Diagram when s.Nodes.Count == 0 && s.Diagram?.Text is not { Count: > 0 } && s.Diagram?.Type != DiagramType.Sequence:
                    yield return $"{at}: a diagram scene needs \"nodes\", or its lines in \"diagram\": {{ \"text\": [\"Order -> Payment: pays\"] }}.";
                    break;
                case SceneKind.Terminal or SceneKind.Memory when s.Steps.Count == 0:
                    yield return $"{at}: a {s.Kind.ToString().ToLowerInvariant()} scene needs \"steps\".";
                    break;
                case SceneKind.Structure when s.Structure is null:
                    yield return $"{at}: a structure scene needs \"structure\": its type, items and steps ({{ \"type\": \"array\", \"items\": [5, 2, 9], \"steps\": [{{ \"compare\": [0, 1] }}] }}).";
                    break;
                case SceneKind.Flow when s.Flow is null:
                    yield return $"{at}: a flow scene needs \"flow\": where items come from and the steps they go through ({{ \"stations\": [{{ \"name\": \"Orders\", \"every\": 2 }}, {{ \"name\": \"Packing\", \"seconds\": 3 }}] }}).";
                    break;
                case SceneKind.Layers when s.Layers is null:
                    yield return $"{at}: a layers scene needs \"layers\": its layers, the top one first ({{ \"items\": [{{ \"name\": \"Glass\" }}, {{ \"name\": \"Screen\" }}, {{ \"name\": \"Battery\" }}] }}).";
                    break;
                case SceneKind.Stage when s.Stage is null:
                    yield return $"{at}: a stage scene needs \"stage\": its characters and steps ({{ \"characters\": {{ \"ana\": {{ \"rig\": \"sample:kid\", \"x\": 0.3 }} }}, \"steps\": [{{ \"do\": \"wave\" }}] }}).";
                    break;
                case SceneKind.Game when s.Game is null:
                    yield return $"{at}: a game scene needs \"game\": its map and sprites ({{ \"map\": [\"   \", \"###\"], \"sprites\": {{ \"hero\": {{ \"sheet\": \"sample:runner\", \"at\": [0, 0] }} }} }}).";
                    break;
                case SceneKind.Plot when s.Plot is null:
                    yield return $"{at}: a plot scene needs \"plot\": its axes and steps ({{ \"x\": [-3, 3], \"steps\": [{{ \"curve\": \"x^2\" }}] }}).";
                    break;
                case SceneKind.Chart when s.Chart is null:
                    yield return $"{at}: a chart scene needs \"chart\": its type and figures ({{ \"type\": \"column\", \"labels\": [\"2023\", \"2024\"], \"series\": [{{ \"name\": \"Sales\", \"values\": [4, 7] }}] }}).";
                    break;
                case SceneKind.Math when s.Math is not { Count: > 0 }:
                    yield return $"{at}: a maths scene needs \"math\": its formulae, one line each ({{ \"tex\": \"a^2 + b^2 = c^2\" }}).";
                    break;
            }
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var n in s.Nodes)
            {
                if (string.IsNullOrWhiteSpace(n.Id) || !ids.Add(n.Id)) yield return $"{at}: every diagram node needs its own \"id\".";
                if (n.X is < 0 or > 1 || n.Y is < 0 or > 1) yield return $"{at}: node \"{n.Id}\" needs x and y between 0 and 1 (shares of the frame).";
                if (MomentProblem(n.At, $"{at}: node \"{n.Id}\"'s \"at\"") is { } nodeMoment) yield return nodeMoment;
            }
            if (s.Diagram is not null && s.Kind != SceneKind.Diagram) yield return $"{at}: \"diagram\" belongs to diagram scenes (\"kind\": \"diagram\").";
            if (s.Diagram?.Type == DiagramType.Sequence)
            {
                if (s.Diagram.Text is not { Count: > 0 }) yield return $"{at}: a sequence diagram is written in \"text\" ([\"User -> Shop: order\", \"Shop --> User: receipt\"]).";
                if (s.Nodes.Count > 0 || s.Edges.Count > 0) yield return $"{at}: a sequence diagram is written in \"text\"; its \"nodes\" and \"edges\" are not used. Write \"participant Shop\" and \"User -> Shop: order\" instead.";
            }
            var (allNodes, allEdges, textProblems) = Diagrams.Expand(s);
            foreach (var problem in textProblems) yield return $"{at}: {problem}";
            foreach (var n in allNodes) ids.Add(n.Id);
            if (allNodes.Count > Diagrams.MostBoxes) yield return $"{at}: a diagram shows up to {Diagrams.MostBoxes} boxes, so that each can be read; it has {allNodes.Count}. Split it over two scenes.";
            foreach (var n in allNodes)
                if (n.Icon is { } icon && !Diagrams.Icons.Contains(icon))
                    yield return $"{at}: node \"{n.Id}\" has the picture \"{icon}\", which it does not know. Use {string.Join(", ", Diagrams.Icons)}.";
            if (s.Diagram?.Type is DiagramType.State or DiagramType.Flow or DiagramType.UseCase && allNodes.Any(n => Diagrams.ZonePath(n.Zone).Length > 0))
                yield return $"{at}: zones and packages belong to box and table diagrams{(s.Diagram.Type == DiagramType.Flow ? "; a flow has swim lanes (\"lane\")" : "")}.";
            // A diagram that follows on from the one before: into one of its boxes, out of one of its own, or a new version.
            if (s.Diagram is { } follows && (follows.Inside is { Length: > 0 } || follows.OutOf is { Length: > 0 } || follows.Changes))
            {
                var previous = i > 0 ? Scenes[i - 1] : null;
                int ways = (follows.Inside is { Length: > 0 } ? 1 : 0) + (follows.OutOf is { Length: > 0 } ? 1 : 0) + (follows.Changes ? 1 : 0);
                if (ways > 1) yield return $"{at}: a diagram follows on from the one before in one way: \"inside\", \"outOf\" or \"changes\".";
                if (follows.Type == DiagramType.Sequence || !Diagrams.FollowsOn(s, previous))
                    yield return $"{at}: \"inside\", \"outOf\" and \"changes\" follow on from a diagram in the scene just before (not a sequence diagram).";
                else if (follows.Inside is { Length: > 0 } inside && !Diagrams.Expand(previous!).Nodes.Any(n => n.Id == inside))
                    yield return $"{at}: \"inside\": \"{inside}\" is not a box of the diagram before.";
                if (follows.OutOf is { Length: > 0 } outOf && !allNodes.Any(n => n.Id == outOf))
                    yield return $"{at}: \"outOf\": \"{outOf}\" is not a box of this diagram.";
            }
            foreach (var z in s.Diagram?.Zones ?? new List<DiagramZone>())
                if (string.IsNullOrWhiteSpace(z.Name)) yield return $"{at}: a zone in \"zones\" needs a \"name\": the zone it styles, as written in the boxes' \"zone\".";
            if (s.Diagram?.Moves is { Count: > 0 })
                foreach (var problem in Diagrams.Moves(s, allNodes, allEdges, 0, Array.Empty<TimedWord>()).Problems) yield return $"{at}: {problem}";
            foreach (var e in allEdges)
            {
                if (!ids.Contains(e.From) || !ids.Contains(e.To)) yield return $"{at}: the arrow from \"{e.From}\" to \"{e.To}\" names a node that does not exist.";
                if (MomentProblem(e.At, $"{at}: the arrow from \"{e.From}\" to \"{e.To}\"'s \"at\"") is { } edgeMoment) yield return edgeMoment;
            }
            foreach (var z in s.Zooms)
            {
                if (z.End is { } e && (e <= z.Start || e <= -z.Ease)) yield return $"{at}: a zoom must end after it starts.";
                if (z.Target != ZoomTarget.Click && (z.Width is not > 0 || z.Height is not > 0))
                    yield return $"{at}: a zoom needs \"target\": \"click\" or a region (x, y, width, height).";
                if (z.Scale is < 1 or > 6) yield return $"{at}: a zoom's \"scale\" must be 1 to 6.";
            }
            foreach (var o in s.Overlays)
            {
                if (o.Start < 0 || (o.End is { } e && e <= o.Start)) yield return $"{at}: an overlay must start at 0 or later and end after it starts.";
                if (o.Type is OverlayType.Text or OverlayType.Callout && string.IsNullOrWhiteSpace(o.Text))
                    yield return $"{at}: a {o.Type.ToString().ToLowerInvariant()} overlay needs \"text\".";
                if (o.Place == TextPlace.Pointer && o.Type != OverlayType.Keys)
                    yield return $"{at}: \"place\": \"pointer\" is for keys overlays.";
                if (o.Type == OverlayType.Keys)
                {
                    if (KeyStrokes.Problem(o.Text) is { } keysProblem) yield return $"{at}: a keys overlay {keysProblem}.";
                    if (o.Command is { Length: > 40 }) yield return $"{at}: a keys overlay's \"command\" must be up to 40 characters.";
                    if (o.Program is { Length: > 60 }) yield return $"{at}: a keys overlay's \"program\" must be up to 60 characters: a kind of program ({string.Join(", ", Text.ShortcutNames.Named.Keys)}) or a program's file name.";
                    if (o.Theme is { } keysTheme && keysTheme is not ("light" or "dark")) yield return $"{at}: a keys overlay's \"theme\" must be \"light\" or \"dark\".";
                    if (o.Size is not (null or (>= 0.5 and <= 2))) yield return $"{at}: a keys overlay's \"size\" must be 0.5 to 2 (1 is the usual size).";
                }
                if (MomentProblem(o.At, $"{at}: an overlay's \"at\"") is { } overlayMoment) yield return overlayMoment;
                if (o.Type is OverlayType.Box or OverlayType.Highlight or OverlayType.Spotlight or OverlayType.Blur or OverlayType.Cover && (o.Width is not > 0 || o.Height is not > 0))
                    yield return $"{at}: a {o.Type.ToString().ToLowerInvariant()} overlay needs x, y, width and height.";
                foreach (var problem in ScreenMarks.Problems(o)) yield return $"{at}: {problem}";
                if (o.Type == OverlayType.Arrow && (o.ToX is null || o.ToY is null)) yield return $"{at}: an arrow needs x, y (its tail) and toX, toY (its point).";
                if (o.Type == OverlayType.Typing && (o.Width is not > 0 || o.Height is not > 0 || string.IsNullOrEmpty(o.Text) || o.End is null))
                    yield return $"{at}: a typing overlay needs x, y, width, height, the \"text\" typed and an \"end\".";
                if (o.Type == OverlayType.Smoke && (o.Size is not (null or (> 0 and <= 1)) || o.Width is not (null or (> 0 and <= 1)) || o.Height is not (null or (> 0 and <= 1))))
                    yield return $"{at}: smoke's \"size\" (how thick, 0 to 1), \"width\" and \"height\" (shares of the frame) must be above 0 and up to 1.";
                if (o.Type == OverlayType.Image && (string.IsNullOrWhiteSpace(o.Image) || o.Width is not (> 0 and <= 1)))
                    yield return $"{at}: an image overlay needs \"image\" (a PNG or JPEG) and \"width\" as a share of the frame (0 to 1).";
                if (o.Color is { } c && Colour.Parse(c) is null) yield return $"{at}: \"{c}\" is not a colour like \"#F5C23D\".";
                if (o.Type == OverlayType.Pointer && o.ToX is null && o.X is null) yield return $"{at}: a pointer needs toX, toY (where it goes) or x, y.";
                if (o.Type == OverlayType.Pointer && o.Click is null && (o.Step is not null || !string.IsNullOrWhiteSpace(o.Image)))
                    yield return $"{at}: a pointer's \"step\" or \"image\" is the screen after its click: give \"click\" too.";
                if (o.Type == OverlayType.Pointer && o.Step is { } clicked && stepHasScreenshot is not null && !stepHasScreenshot(clicked))
                    yield return $"{at}: a pointer's step {clicked} has no screenshot.";
                if (o.Type == OverlayType.Draw)
                {
                    if (o.Points is not { Count: >= 2 and <= 20_000 } || o.Points.Any(p => p is null || p.Length is not (2 or 3)))
                        yield return $"{at}: a draw overlay needs \"points\": 2 to 20000 [x, y] pairs (or [x, y, seconds]).";
                    else if (o.Points.All(p => p.Length == 3) && o.Points.Zip(o.Points.Skip(1)).Any(p => p.Second[2] < p.First[2]))
                        yield return $"{at}: a draw overlay's times (the third numbers) must not go backwards.";
                    if (o.Size is { } size && size is < 1 or > 400) yield return $"{at}: a draw overlay's \"size\" must be 1 to 400 pixels.";
                    if (o.Reveal is RevealKind.Stroke or RevealKind.Stretch && o.Step is null && string.IsNullOrWhiteSpace(o.Image))
                        yield return $"{at}: a \"{o.Reveal.ToString()!.ToLowerInvariant()}\" drawing needs the finished picture: \"step\" or \"image\".";
                    if (o.Step is { } after && stepHasScreenshot is not null && !stepHasScreenshot(after))
                        yield return $"{at}: a draw overlay's step {after} has no screenshot.";
                }
            }
        }
    }

    /// <summary>J-cuts and L-cuts, punch-ins, freeze frames and speed-ups.</summary>
    private IEnumerable<string> CuttingProblems()
    {
        if (ColdOpen is { } open)
        {
            if (open.Scene < 1 || open.Scene > Scenes.Count) yield return $"\"coldOpen.scene\" must be one of the scenes, 1 to {Scenes.Count}.";
            if (open.From is < 0 or > MaxSceneSeconds) yield return "\"coldOpen.from\" must be 0 to 600 seconds.";
            if (open.Seconds is < 1 or > 30) yield return "\"coldOpen.seconds\" must be 1 to 30.";
            if (open.Narration && open.From > 0) yield return "\"coldOpen.narration\" can only be kept when the hook starts at the scene's beginning (\"from\": 0).";
        }
        if (Recap is { } recap)
        {
            if (recap.PointSeconds is < 0.4 or > 5) yield return "\"recap.pointSeconds\" must be 0.4 to 5.";
            if (string.IsNullOrWhiteSpace(recap.Title)) yield return "\"recap.title\" needs some words.";
            if (recap.Chapters && string.IsNullOrWhiteSpace(recap.ChapterTitle)) yield return "\"recap.chapterTitle\" needs some words.";
            if (recap.Chapters && Terms is not { Count: > 0 }) yield return "\"recap.chapters\" lists each chapter's key terms: give the video \"terms\".";
            if (Scenes.Where(s => s.Chapter is { Length: > 0 }).Select(s => s.Chapter!.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() < 2)
                yield return "\"recap\" is made from the chapter names: give at least two scenes a \"chapter\".";
        }
        if (Level is { } level && (level.Trim().Length == 0 || level.Length > 30)) yield return "\"level\" must be 1 to 30 characters (\"Beginner\").";
        if (Needs is { } needs && (needs.Count > 5 || needs.Any(x => string.IsNullOrWhiteSpace(x) || x.Length > 60)))
            yield return "\"needs\" lists up to 5 things to know first, each up to 60 characters.";
        if (Goals is { } goals)
        {
            if (string.IsNullOrWhiteSpace(goals.Title) || goals.Title.Length > 80) yield return "\"goals.title\" must be 1 to 80 characters.";
            if (goals.Items is { } items)
            {
                if (items.Count is < 1 or > 6 || items.Any(x => string.IsNullOrWhiteSpace(x) || x.Length > 100))
                    yield return "\"goals.items\" lists 1 to 6 goals, each up to 100 characters.";
            }
            else if (Restructure.ChapterNames(this).Count < 2)
                yield return "\"goals\" are made from the chapter names when no \"items\" are given: give \"items\", or at least two scenes a \"chapter\".";
        }
        if (Voice.WordsPerMinute is < 80 or > 250) yield return "\"voice.wordsPerMinute\" must be 80 to 250 (150 is a calm teaching pace).";
        if (Canvas.CutsOnBeat && Music is null && Scenes.All(s => string.IsNullOrWhiteSpace(s.Music) || MusicLayer.IsNone(s.Music)))
            yield return "\"canvas.cutsOnBeat\" needs music to follow: add \"music\".";
        for (int i = 0; i < Scenes.Count; i++)
        {
            var s = Scenes[i];
            string at = $"Scene {i + 1}";
            bool speaks = !string.IsNullOrWhiteSpace(s.Narration);
            if (s.VoiceEarly is { } early)
            {
                if (early is < 0 or > 5) yield return $"{at}: \"voiceEarly\" must be 0 to 5 seconds.";
                else if (i == 0) yield return $"{at}: the first scene has no scene before it for \"voiceEarly\" to start over.";
                else if (!speaks) yield return $"{at}: \"voiceEarly\" needs narration to start early.";
                else if (Scenes[i - 1].VoiceCarry is > 0) yield return $"{at}: the scene before carries its voice over this one, so this voice cannot start early as well.";
            }
            if (s.VoiceCarry is { } carry)
            {
                if (carry is < 0 or > 5) yield return $"{at}: \"voiceCarry\" must be 0 to 5 seconds.";
                else if (i == Scenes.Count - 1) yield return $"{at}: the last scene has no scene after it for \"voiceCarry\" to carry over.";
                else if (!speaks) yield return $"{at}: \"voiceCarry\" needs narration to carry on.";
            }
            if (s.PunchIn is { } punch)
            {
                if (punch.Scale is < 1.02 or > 2) yield return $"{at}: a punch-in's \"scale\" must be 1.02 to 2 (1.15 is 15 % closer).";
                if (punch.At is < 0 or > MaxSceneSeconds) yield return $"{at}: a punch-in's \"at\" must be 0 to 600 seconds.";
            }
            foreach (var f in s.Freezes)
            {
                if (f.At is < 0 or > MaxSceneSeconds) yield return $"{at}: a freeze's \"at\" must be 0 to 600 seconds.";
                if (f.Seconds is < 0.3 or > 30) yield return $"{at}: a freeze's \"seconds\" must be 0.3 to 30.";
                if (f.Text is { Length: > 160 }) yield return $"{at}: a freeze's \"text\" is too long for a call-out (160 characters at most).";
                if (s.SpeedUps.Any(u => f.At > u.Start && f.At < u.End)) yield return $"{at}: a freeze at {f.At:0.##} s falls inside a speed-up.";
            }
            if (s.Freezes.GroupBy(f => f.At).Any(g => g.Count() > 1)) yield return $"{at}: two freezes are at the same moment.";
            var ups = s.SpeedUps.OrderBy(u => u.Start).ToList();
            for (int k = 0; k < ups.Count; k++)
            {
                var u = ups[k];
                if (u.Start < 0 || u.End > MaxSceneSeconds || u.End <= u.Start) yield return $"{at}: a speed-up needs \"start\" before \"end\", 0 to 600 seconds.";
                if (u.Rate is < 1.1 or > 16) yield return $"{at}: a speed-up's \"rate\" must be 1.1 to 16 (4 is four times faster).";
                if (u.Ramp is < 0 or > 3) yield return $"{at}: a speed-up's \"ramp\" must be 0 to 3 seconds.";
                if (k > 0 && u.Start < ups[k - 1].End) yield return $"{at}: two speed-ups overlap.";
            }
        }
    }

    /// <summary>What is wrong with a moment (seconds, or a word of the narration), or null.</summary>
    internal static string? MomentProblem(Moment? m, string what) => m switch
    {
        null => null,
        { Word: { } w } when string.IsNullOrWhiteSpace(w) => $"{what}: its \"word\" is empty.",
        { Occurrence: < 1 } => $"{what}: \"occurrence\" must be 1 or more.",
        { Seconds: { } sec } when !double.IsFinite(sec) || sec < 0 || sec > MaxSceneSeconds => $"{what} must be 0 to 600 seconds.",
        { After: { } after } when !double.IsFinite(after) || Math.Abs(after) > MaxSceneSeconds => $"{what}: \"after\" must be up to 600 seconds.",
        { Snap: not (null or "beat") } => $"{what}: \"snap\" can only be \"beat\".",
        { Word: null, Seconds: null, Marker: null } => $"{what} needs seconds, a word or a marker.",
        _ => null,
    };

    /// <summary>Moments set from a marker the scene does not have.</summary>
    private IEnumerable<string> MarkerProblems()
    {
        for (int i = 0; i < Scenes.Count; i++)
        {
            var known = new HashSet<string>((Scenes[i].Markers ?? new()).Select(m => (m.Name ?? "").Trim()), StringComparer.OrdinalIgnoreCase);
            foreach (var used in Moments.Of(Scenes[i]).Select(m => m.Marker?.Trim()).OfType<string>().Where(n => n.Length > 0 && !known.Contains(n)).Distinct())
                yield return $"Scene {i + 1}: a moment is set from the marker \"{used}\", which is not one of the scene's \"markers\".";
        }
    }

    /// <summary>Terminal and memory scenes, code changes, countdowns and key terms.</summary>
    private IEnumerable<string> LessonProblems()
    {
        var terms = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in Terms ?? new())
        {
            if (string.IsNullOrWhiteSpace(t.Term)) { yield return "Every key term needs \"term\"."; continue; }
            if (!terms.Add(t.Term.Trim())) yield return $"The key term \"{t.Term}\" is listed twice.";
            if (string.IsNullOrWhiteSpace(t.Meaning) || t.Meaning.Length > 80) yield return $"The key term \"{t.Term}\" needs a short \"meaning\" (up to 80 characters).";
            if (t.Term.Length > 40) yield return $"The key term \"{t.Term}\" is too long for its label (up to 40 characters).";
        }
        for (int i = 0; i < Scenes.Count; i++)
        {
            var s = Scenes[i];
            string at = $"Scene {i + 1}";
            if (s.CountdownLabel is { Length: > 60 }) yield return $"{at}: \"countdownLabel\" must be up to 60 characters.";
            if (s.Choices is { } choices)
            {
                if (s.Kind != SceneKind.Card) yield return $"{at}: \"choices\" go on a card.";
                if (choices.Count is < 2 or > 6) yield return $"{at}: give 2 to 6 \"choices\".";
                if (choices.Any(x => string.IsNullOrWhiteSpace(x) || x.Length > 120)) yield return $"{at}: each choice must have words, up to 120 characters.";
                if (s.Answer is not { } right || right < 1 || right > choices.Count) yield return $"{at}: \"answer\" must say which choice is right (1 to {choices.Count}).";
                if (s.AnswerNote is { Length: > 140 }) yield return $"{at}: \"answerNote\" must be up to 140 characters.";
            }
            else if (s.Answer is not null || s.AnswerNote is not null) yield return $"{at}: \"answer\" and \"answerNote\" go with \"choices\".";
            if (s.Gap is { } gap)
            {
                var lines = CompositionTimeline.CodeLines(s);
                if (s.Kind != SceneKind.Code) yield return $"{at}: \"gap\" goes on a code scene.";
                else if (gap.Line < 1 || gap.Line > lines.Length) yield return $"{at}: the gap's \"line\" must be 1 to {lines.Length}.";
                else if (string.IsNullOrWhiteSpace(gap.Text) || !lines[gap.Line - 1].Contains(gap.Text, StringComparison.Ordinal))
                    yield return $"{at}: the gap's \"text\" must be written on line {gap.Line} of the code.";
                if (s.Before is not null) yield return $"{at}: a code scene has a \"gap\" or a \"before\", not both.";
            }
            if (s.Bug && (s.Kind != SceneKind.Code || s.Before is null)) yield return $"{at}: \"bug\" goes on a code scene with \"before\" (the code with the bug).";
            if (s.Try && s.Kind != SceneKind.Card) yield return $"{at}: \"try\" goes on a card (the task is its title).";
            if (s.Asked is { } asker && (s.Kind != SceneKind.Card || asker.Length > 40 || string.IsNullOrWhiteSpace(s.Title)))
                yield return $"{at}: \"asked\" goes on a card whose title is the question, with a name of up to 40 characters (\"\" for a viewer).";
            if (s.Wrong is not null)
            {
                if (s.Kind != SceneKind.Code) yield return $"{at}: \"wrong\" goes on a code scene, beside its code.";
                else if (s.Before is not null || s.Gap is not null || s.Image is not null)
                    yield return $"{at}: \"wrong\" shows two windows side by side: leave out \"before\", \"gap\" and \"image\".";
                if (string.IsNullOrWhiteSpace(s.Wrong)) yield return $"{at}: \"wrong\" needs the code written the wrong way.";
            }
            if (s.Rule is { } rule && (s.Kind != SceneKind.Code || s.Wrong is null)) yield return $"{at}: \"rule\" goes on a code scene with \"wrong\" (the same thing done the wrong way), as a heading over both.";
            else if (s.Rule is { Length: > 110 }) yield return $"{at}: \"rule\" is one short sentence (110 characters at most).";
            if (s.CodeGlow is not null && s.Kind != SceneKind.Code) yield return $"{at}: \"codeGlow\" goes on a code scene: a soft light around its marked lines.";
            if (s.FadeUnused && s.Kind != SceneKind.Memory) yield return $"{at}: \"fadeUnused\" goes on a memory scene: objects that nothing points to any more fade by themselves.";
            foreach (var o in s.Overlays.Where(o => o.Type == OverlayType.Countdown))
            {
                if (o.Seconds is not (>= 1 and <= 60)) yield return $"{at}: a countdown overlay needs \"seconds\": 1 to 60.";
                if (o.Text is { Length: > 60 }) yield return $"{at}: a countdown's \"text\" (the words under it) must be up to 60 characters.";
            }
            if (s.Steps.Count > 0 && s.Kind is not (SceneKind.Terminal or SceneKind.Memory))
                yield return $"{at}: \"steps\" belong to terminal and memory scenes.";
            if ((s.Math is not null || s.Parts is not null || s.Numbered || s.Wipes is not null) && s.Kind != SceneKind.Math)
                yield return $"{at}: \"math\", \"parts\", \"numbered\" and \"wipes\" belong to maths scenes (\"kind\": \"math\").";
            foreach (var problem in HandProblems(s)) yield return $"{at}: {problem}";
            if (s.Write is { } write && write is not ("type" or "pen" or "chalk" or "brush" or "crayon"))
                yield return $"{at}: \"write\" must be \"type\", \"pen\", \"chalk\", \"brush\" or \"crayon\".";
            if (s.Board is { } board && board is not ("chalkboard" or "whiteboard"))
                yield return $"{at}: \"board\" must be \"chalkboard\" or \"whiteboard\".";
            if (s.Kind == SceneKind.Math && s.Math is { Count: > 0 } formulae)
            {
                if (formulae.Count > (s.Wipes is { Count: > 0 } ? 24 : 12))
                    yield return $"{at}: a maths scene shows up to 12 lines (24 when the board is wiped between them): split the working over two scenes.";
                for (int w = 0; w < (s.Wipes?.Count ?? 0); w++)
                {
                    var wipe = s.Wipes![w];
                    if (wipe.At is null) yield return $"{at}: wipe {w + 1} needs \"at\": when the duster wipes the board.";
                    else if (MomentProblem(wipe.At, $"{at}: wipe {w + 1}'s \"at\"") is { } wipeProblem) yield return wipeProblem;
                    foreach (int line in wipe.Lines ?? new List<int>())
                        if (line < 1 || line > formulae.Count) yield return $"{at}: wipe {w + 1}: line {line} is not one of the scene's lines (1 to {formulae.Count}).";
                }
                var named = new HashSet<string>(StringComparer.Ordinal);
                for (int k = 0; k < formulae.Count; k++)
                {
                    string which = $"{at}: maths line {k + 1}";
                    if (MathNotation.Problem(formulae[k].Tex) is { } problem) yield return $"{which}: {problem}";
                    else foreach (var name in MathNotation.Names(MathNotation.Parse(formulae[k].Tex))) named.Add(name);
                    if (MomentProblem(formulae[k].At, which + "'s \"at\"") is { } lineProblem) yield return lineProblem;
                    if (formulae[k].Note is { Length: > 120 }) yield return $"{which}: the \"note\" must be up to 120 characters.";
                }
                foreach (var part in s.Parts ?? new List<MathPart>())
                {
                    if (!named.Contains(part.Name))
                        yield return $"{at}: the part \"{part.Name}\" is not named in the formulae: write \\class{{{part.Name}}}{{…}} around it.";
                    foreach (var (moment, field) in new[] { (part.Show, "show"), (part.Mark, "mark"), (part.MarkEnd, "markEnd") })
                        if (MomentProblem(moment, $"{at}: part \"{part.Name}\"'s \"{field}\"") is { } partProblem) yield return partProblem;
                }
            }
            if (s.Chart is not null && s.Kind != SceneKind.Chart) yield return $"{at}: \"chart\" belongs to chart scenes (\"kind\": \"chart\").";
            if (s.Structure is not null && s.Kind != SceneKind.Structure) yield return $"{at}: \"structure\" belongs to structure scenes (\"kind\": \"structure\").";
            if (s.Plot is not null && s.Kind != SceneKind.Plot) yield return $"{at}: \"plot\" belongs to plot scenes (\"kind\": \"plot\").";
            if (s.Game is not null && s.Kind != SceneKind.Game) yield return $"{at}: \"game\" belongs to game scenes (\"kind\": \"game\").";
            if (s.Stage is not null && s.Kind != SceneKind.Stage) yield return $"{at}: \"stage\" belongs to stage scenes (\"kind\": \"stage\").";
            if (s.Layers is not null && s.Kind != SceneKind.Layers) yield return $"{at}: \"layers\" belongs to layers scenes (\"kind\": \"layers\").";
            if (s.Source is { } source && (string.IsNullOrWhiteSpace(source) || source.Length > 160))
                yield return $"{at}: \"source\" is one short line (160 characters at most): where the figures or the picture come from.";
            if (s.Flow is not null && s.Kind != SceneKind.Flow) yield return $"{at}: \"flow\" belongs to flow scenes (\"kind\": \"flow\").";
            if (s.Kind == SceneKind.Flow && s.Flow is { } flow)
                foreach (var problem in Flows.Problems(flow)) yield return $"{at}: {problem}";
            if (s.Kind == SceneKind.Layers && s.Layers is { } layers)
                foreach (var problem in Layered.Problems(layers)) yield return $"{at}: {problem}";
            if (s.Kind == SceneKind.Stage && s.Stage is { } stage)
            {
                foreach (var problem in Characters.Problems(stage)) yield return $"{at}: {problem}";
                foreach (var (step, k) in stage.Steps.Select((x, k) => (x, k)))
                {
                    if (MomentProblem(step.At, $"{at}: stage step {k + 1}'s \"at\"") is { } stageMoment) yield return stageMoment;
                    if (MomentProblem(step.Until, $"{at}: stage step {k + 1}'s \"until\"") is { } untilMoment) yield return untilMoment;
                }
            }
            if (s.Kind == SceneKind.Game && s.Game is { } game)
            {
                foreach (var problem in Games.Problems(game, at)) yield return problem;
                foreach (var (step, k) in game.Steps.Select((x, k) => (x, k)))
                    if (MomentProblem(step.At, $"{at}: step {k + 1}'s \"at\"") is { } gameMoment) yield return gameMoment;
            }
            if (s.Kind == SceneKind.Plot && s.Plot is { } plot)
            {
                foreach (var problem in Plots.Problems(plot, at)) yield return problem;
                foreach (var (step, k) in plot.Steps.Select((x, k) => (x, k)))
                    if (MomentProblem(step.At, $"{at}: step {k + 1}'s \"at\"") is { } plotMoment) yield return plotMoment;
            }
            if (s.Kind == SceneKind.Structure && s.Structure is { } structure)
            {
                foreach (var problem in Structures.Problems(structure, at)) yield return problem;
                foreach (var (step, k) in structure.Steps.Select((x, k) => (x, k)))
                    if (MomentProblem(step.At, $"{at}: step {k + 1}'s \"at\"") is { } stepMoment) yield return stepMoment;
                if (MomentProblem(structure.SortAt, $"{at}: the structure's \"sortAt\"") is { } sortMoment) yield return sortMoment;
                if (MomentProblem(structure.SolveAt, $"{at}: the structure's \"solveAt\"") is { } solveMoment) yield return solveMoment;
            }
            if (s.Kind == SceneKind.Chart && s.Chart is { } chart)
            {
                foreach (var problem in Charts.Problems(chart, at)) yield return problem;
                foreach (var (callout, k) in chart.Callouts.Select((x, k) => (x, k)))
                    if (MomentProblem(callout.At, $"{at}: callout {k + 1}'s \"at\"") is { } calloutMoment) yield return calloutMoment;
                if (MomentProblem(chart.TrendAt, $"{at}: the chart's \"trendAt\"") is { } trendMoment) yield return trendMoment;
                foreach (var series in chart.Series)
                    if (series.Color is { } own && Colour.Parse(own) is null) yield return $"{at}: series \"{series.Name}\": \"{own}\" is not a colour (#RRGGBB).";
            }
            if (s.Focus.Count > 0 && s.Kind is not (SceneKind.Terminal or SceneKind.Code)) yield return $"{at}: \"focus\" belongs to terminal and code scenes.";
            if (s.Focus.Count > 0 && s.Kind == SceneKind.Code)
            {
                int count = CompositionTimeline.CodeLines(s).Length;
                if (s.Before is not null) yield return $"{at}: \"focus\" and \"before\" cannot be used together: the change marks its own lines.";
                foreach (var f in s.Focus)
                {
                    if (string.IsNullOrWhiteSpace(f.Lines) || f.Range(count) is not var (from, to) || from < 1 || to > count)
                        yield return $"{at}: a focus's \"lines\" must be like \"4\" or \"4-6\", within the code's {count} lines.";
                    if (MomentProblem(f.At, $"{at}: a focus's \"at\"") is { } codeFocusProblem) yield return codeFocusProblem;
                    if (f.End is { } end && end is < 0 or > MaxSceneSeconds) yield return $"{at}: a focus's \"end\" must be 0 to 600 seconds.";
                }
            }
            if (s.Theme is { } theme && theme is not ("dark" or "light")) yield return $"{at}: \"theme\" must be \"dark\" or \"light\".";
            if (s.Before is not null && s.Kind != SceneKind.Code) yield return $"{at}: \"before\" belongs to code scenes.";
            if (s.Before is not null && s.Reveal) yield return $"{at}: \"before\" and \"reveal\" cannot be used together: the change types the new lines in.";
            if (s.ChangeAt is not null && s.Before is null) yield return $"{at}: \"changeAt\" needs \"before\" (the code before the change).";
            if (MomentProblem(s.ChangeAt, $"{at}: \"changeAt\"") is { } changeProblem) yield return changeProblem;
            for (int k = 0; k < s.Steps.Count; k++)
            {
                var step = s.Steps[k];
                string which = $"{at}: step {k + 1}";
                if (MomentProblem(step.At, which + "'s \"at\"") is { } stepProblem) yield return stepProblem;
                if (s.Kind == SceneKind.Terminal)
                {
                    if (string.IsNullOrEmpty(step.Command) && step.Output is null && string.IsNullOrWhiteSpace(step.OutputFile) && step.Filter is null)
                        yield return $"{which} needs a \"command\", \"output\" or \"outputFile\" (or a \"filter\").";
                    foreach (var problem in SceneStep.LineProblems(s, k)) yield return $"{which}: {problem}";
                    if (step.Output is not null && !string.IsNullOrWhiteSpace(step.OutputFile))
                        yield return $"{which}: give \"output\" or \"outputFile\", not both.";
                    if (step.OutputFile is { Length: > 0 } file && !System.IO.File.Exists(file))
                        yield return $"{which}: \"outputFile\" was not found: {file}";
                    else if (step.OutputLines().Count > 2000) yield return $"{which} prints more than 2000 lines: show the part that matters.";
                    if (step.Command is { Length: > 400 }) yield return $"{which}: the command is too long to type (up to 400 characters).";
                }
            }
            if (s.Kind == SceneKind.Terminal)
                foreach (var f in s.Focus)
                {
                    if (f.Step < 1 || f.Step > s.Steps.Count) { yield return $"{at}: a focus's \"step\" must be 1 to {s.Steps.Count}."; continue; }
                    if (s.Steps[f.Step - 1].Filter is not null) { yield return $"{at}: a focus is on lines that a program printed: its \"step\" is the one that printed them, not the filter."; continue; }
                    int printed = s.Steps[f.Step - 1].OutputLines().Count;
                    if (f.Range(printed) is not var (from, to) || from < 0 || to > printed || (from == 0 && string.IsNullOrEmpty(s.Steps[f.Step - 1].Command)))
                        yield return $"{at}: a focus's \"lines\" must be like \"2\" or \"1-3\", within step {f.Step}'s {printed} lines (0 is the command).";
                    else if (s.Steps[f.Step - 1].HiddenFrom(from, to) is { } hidden) yield return $"{at}: {hidden}";
                    if (MomentProblem(f.At, $"{at}: a focus's \"at\"") is { } focusProblem) yield return focusProblem;
                    if (f.End is { } end && end is < 0 or > MaxSceneSeconds) yield return $"{at}: a focus's \"end\" must be 0 to 600 seconds.";
                }
            if (s.Kind == SceneKind.Memory && s.Steps.Count > 0)
            {
                var states = MemoryState.Of(s);
                if (states[0].Stack.Count == 0 && states[0].Heap.Count == 0 && states[0].Statics.Count == 0)
                    yield return $"{at}: step 1 needs a \"stack\", a \"heap\" or \"statics\".";
                int codeLines = string.IsNullOrWhiteSpace(s.Code) ? 0 : CompositionTimeline.CodeLines(s).Length;
                for (int k = 0; k < states.Count; k++)
                {
                    string which = $"{at}: step {k + 1}";
                    var ids = new HashSet<string>(StringComparer.Ordinal);
                    foreach (var o in states[k].Heap)
                        if (string.IsNullOrWhiteSpace(o.Id) || !ids.Add(o.Id)) yield return $"{which}: every heap object needs its own \"id\".";
                    var cells = states[k].Statics.Concat(states[k].Stack.SelectMany(f => f.Variables)).Concat(states[k].Heap.SelectMany(o => o.Fields));
                    foreach (var cell in cells.Where(x => x.IsReference && !x.IsNull && !ids.Contains(x.Ref!)))
                        yield return $"{which}: \"{cell.Name}\" refers to \"{cell.Ref}\", which is not on the heap in this step{MemoryLife.WhyGone(s, states, k, cell.Ref!)}.";
                    if (states[k].Stack.Sum(f => f.Variables.Count + 1) > 16) yield return $"{which}: the stack holds too much to read (up to 16 rows, frames included).";
                    if (states[k].Statics.Count > 6) yield return $"{which}: up to 6 static fields can be shown.";
                    if (states[k].Heap.Count > 12) yield return $"{which}: the heap holds too many objects to read (up to 12).";
                    if (s.Steps[k].CodeLine is { } line && (line < 1 || line > codeLines))
                        yield return codeLines == 0 ? $"{which}: \"codeLine\" needs the scene's \"code\"." : $"{which}: \"codeLine\" must be 1 to {codeLines}.";
                    if (s.Steps[k].Note is { Length: > 120 }) yield return $"{which}: the \"note\" must be up to 120 characters.";
                }
                // Every object keeps its own place for the whole scene, in one column (two past four objects), each
                // place as tall as the tallest object: past about 24 lines the text would be too small to read.
                int places = MemoryState.Places(states).Count;
                int slots = (places + (places > 4 ? 1 : 0)) / (places > 4 ? 2 : 1);
                int tallest = states.SelectMany(x => x.Heap).Select(o => Math.Max(1, o.Fields.Count + (o.Value is null ? 0 : 1)) + 1).DefaultIfEmpty(0).Max();
                if (slots * tallest > MaxHeapLines)
                    yield return $"{at}: the heap needs {slots * tallest} lines to show its {places} objects, too many to read (up to {MaxHeapLines}). Show fewer objects or fields, or split the scene.";
            }
        }
    }

    /// <summary>What is wrong with the captions' look, the speakers, the languages and the descriptions.</summary>
    private IEnumerable<string> CaptionProblems()
    {
        if (Canvas.CaptionLook is { } look)
        {
            if (look.Size is < 0.7 or > 1.6) yield return "\"canvas.captionLook.size\" must be 0.7 to 1.6.";
            foreach (var (name, value) in new[] { ("color", look.Color), ("highlight", look.Highlight), ("background", look.Background) })
                if (value is not null && Colour.Parse(value) is null) yield return $"\"canvas.captionLook.{name}\" must be a colour like \"#FFD400\".";
        }
        if (Language is { } main && LanguageCodes.Culture(main) is null) yield return $"\"language\" \"{main}\" is not a language code (such as \"en\" or \"fr\").";
        foreach (var lost in OwnPhrases.Problems(this)) yield return lost;
        var speakers = Speakers ?? new List<SpeakerLayer>();
        foreach (var s in speakers)
        {
            if (string.IsNullOrWhiteSpace(s.Name)) yield return "Every speaker needs a \"name\".";
            if (s.Pace is < 0.5 or > 2) yield return $"Speaker \"{s.Name}\": \"pace\" must be between 0.5 and 2.";
            if (s.Color is not null && Colour.Parse(s.Color) is null) yield return $"Speaker \"{s.Name}\": \"color\" must be a colour like \"#FFD400\".";
        }
        foreach (var twice in speakers.GroupBy(s => s.Name.Trim(), StringComparer.OrdinalIgnoreCase).Where(g => g.Key.Length > 0 && g.Count() > 1))
            yield return $"Two speakers are called \"{twice.Key}\".";
        var languages = Languages ?? new List<LanguageLayer>();
        foreach (var l in languages)
        {
            if (LanguageCodes.Culture(l.Code) is null) yield return $"\"languages\": \"{l.Code}\" is not a language code (such as \"fr\" or \"es\").";
            else if (LanguageCodes.Same(l.Code, Language ?? "en")) yield return $"\"languages\": \"{l.Code}\" is the narration's own language.";
            if (l.Pace is < 0.5 or > 2) yield return $"Language \"{l.Code}\": \"pace\" must be between 0.5 and 2.";
        }
        // "fr" and "fr-FR" are the same; "fr-FR" and "fr-CA" may both be wanted.
        for (int i = 0; i < languages.Count; i++)
            for (int j = 0; j < i; j++)
                if (LanguageCodes.Culture(languages[i].Code) is { } a && LanguageCodes.Culture(languages[j].Code) is { } b && LanguageCodes.Same(a.Name, b.Name)
                    && (a.IsNeutralCulture || b.IsNeutralCulture || a.Name == b.Name))
                {
                    yield return $"The language \"{languages[i].Code}\" is listed twice.";
                    break;
                }
        for (int i = 0; i < Scenes.Count; i++)
        {
            var s = Scenes[i];
            if (s.Speaker is { } who && !speakers.Any(x => string.Equals(x.Name.Trim(), who.Trim(), StringComparison.OrdinalIgnoreCase)))
                yield return $"Scene {i + 1}: the speaker \"{who}\" is not one of the video's \"speakers\".";
            foreach (var code in (s.Translations ?? new Dictionary<string, string>()).Keys)
                if (!languages.Any(l => string.Equals(l.Code, code, StringComparison.OrdinalIgnoreCase)))
                    yield return $"Scene {i + 1}: the translation \"{code}\" is not one of the video's \"languages\".";
            if (s.Description is { Length: > 600 }) yield return $"Scene {i + 1}: the \"description\" is too long to speak in a pause (600 characters at most).";
        }
    }

    /// <summary>The longest a scene may last, and the latest any time inside one may be.</summary>
    public const double MaxSceneSeconds = 600;

    /// <summary>The most lines a memory diagram's heap may need (objects in their places, each as tall as the tallest) and still be read.</summary>
    public const int MaxHeapLines = 24;

    private static IEnumerable<string> LookProblems(string name, LookLayer? look)
    {
        if (look is null) yield break;
        if (look.Preset is { } p && !Looks.Presets.Contains(p, StringComparer.OrdinalIgnoreCase))
            yield return $"\"{name}.preset\" must be one of: " + string.Join(", ", Looks.Presets) + ".";
        if (look.Exposure is < -2 or > 2) yield return $"\"{name}.exposure\" must be -2 to 2 (stops).";
        foreach (var (what, value) in new[] { ("contrast", look.Contrast), ("saturation", look.Saturation), ("temperature", look.Temperature), ("tint", look.Tint), ("highlights", look.Highlights), ("shadows", look.Shadows) })
            if (value is < -1 or > 1) yield return $"\"{name}.{what}\" must be -1 to 1.";
        foreach (var (what, value) in new[] { ("cubeStrength", look.CubeStrength), ("grain", look.Grain), ("vignette", look.Vignette), ("lightLeaks", look.LightLeaks) })
            if (value is < 0 or > 1) yield return $"\"{name}.{what}\" must be 0 to 1.";
        if (look.Cube is { Length: > 0 } cube && !cube.EndsWith(".cube", StringComparison.OrdinalIgnoreCase))
            yield return $"\"{name}.cube\" must be a look file ending in .cube.";
        foreach (var wrong in look.Curves?.Problems(name + ".curves") ?? Array.Empty<string>()) yield return wrong;
        for (int i = 0; i < (look.Change?.Count ?? 0); i++)
            foreach (var wrong in look.Change![i]?.Problems($"{name}.change {i + 1}") ?? Array.Empty<string>()) yield return wrong;
        foreach (var wrong in look.Grey?.Problems(name + ".grey") ?? Array.Empty<string>()) yield return wrong;
    }

    internal static IEnumerable<string> FixProblems(string name, PictureFix? fix)
    {
        if (fix is null) yield break;
        if (fix.Sharpen is < 0 or > 1) yield return $"\"{name}.sharpen\" must be 0 to 1.";
        if (fix.Denoise is < 0 or > 1) yield return $"\"{name}.denoise\" must be 0 to 1.";
        if (fix.Key is { Length: > 0 } key && PictureFixer.KeyChannel(key) is null && !PictureFixer.KeysLight(key))
            yield return $"\"{name}.key\" must be \"green\", \"blue\", a strong red, green or blue colour like \"#00B140\", or \"dark\" or \"bright\" for the dark or bright parts.";
        if (fix.KeyFrom is not (null or (>= 0 and <= 0.95))) yield return $"\"{name}.keyFrom\" must be 0 to 0.95.";
        if (fix.KeySoft is not (null or (> 0 and <= 1))) yield return $"\"{name}.keySoft\" must be above 0 and up to 1.";
        if ((fix.KeyFrom is not null || fix.KeySoft is not null) && !PictureFixer.KeysLight(fix.Key))
            yield return $"\"{name}\": \"keyFrom\" and \"keySoft\" are for the key \"dark\" or \"bright\".";
        if (fix.MatchStrength is not (>= 0 and <= 1)) yield return $"\"{name}.matchStrength\" must be 0 to 1.";
        if (fix.Straighten is < -45 or > 45) yield return $"\"{name}.straighten\" must be -45 to 45 degrees.";
        if (fix.Corners is { } corners)
        {
            if (corners.Count != 4 || corners.Any(c => c is not { Length: 2 })) yield return $"\"{name}.corners\" must be four [x, y] points in the picture's pixels: top left, top right, bottom right, bottom left.";
            else if (Enumerable.Range(0, 4).Any(i => { var (a, b, c) = (corners[i], corners[(i + 1) % 4], corners[(i + 2) % 4]); return (b[0] - a[0]) * (c[1] - b[1]) - (b[1] - a[1]) * (c[0] - b[0]) <= 0; }))
                yield return $"\"{name}.corners\" must go round the part in order: top left, top right, bottom right, bottom left.";
            if (fix.Straighten != 0) yield return $"\"{name}\": use \"corners\" or \"straighten\", not both.";
        }
    }

    /// <summary>Reads a composition file: its paths are made whole and the blocks it uses are put in their places.</summary>
    public static VideoComposition FromFile(string path)
    {
        var c = FromJson(System.IO.File.ReadAllText(path));
        c.ResolvePaths(Path.GetDirectoryName(Path.GetFullPath(path))!);
        return c;
    }

    /// <summary>Reads a composition given as text, whose blocks are named by their full paths.</summary>
    public static VideoComposition FromText(string json)
    {
        var c = FromJson(json);
        SceneBlocks.Open(c, null);
        return c;
    }

    /// <summary>The same, with the files it names looked for from a folder, as if the text were a file in it.</summary>
    public static VideoComposition FromText(string json, string folder)
    {
        var c = FromJson(json);
        c.ResolvePaths(Path.GetFullPath(folder));
        return c;
    }

    /// <summary>
    /// Puts the blocks the composition uses in their places, and makes the paths of the files it names (pictures,
    /// recordings, music, look files) whole: relative ones start at <paramref name="folder"/>.
    /// </summary>
    public void ResolvePaths(string folder)
    {
        SceneBlocks.Open(this, folder);
        CompositionFiles.MakeWhole(this, folder);
        SecretText.Hide(this);
    }

    /// <summary>Which scene of its file a scene (0-based) is, from 1; null for one that comes from another file ("use").</summary>
    public int? PlaceInFile(int index) => Scenes[index].InFile is not { } own ? index + 1 : own > 0 ? own : null;

    /// <summary>The scene (0-based) that is the n-th in the file, from 1; -1 when there is none, or when scenes of another file stand there.</summary>
    public int SceneInFile(int number)
    {
        for (int i = 0; i < Scenes.Count; i++) if (PlaceInFile(i) == number) return i;
        return -1;
    }

    /// <summary>Your own recording for scene <paramref name="index"/> (0-based): its narrationFile, or scene-NN.wav in the recordings folder.</summary>
    public string? RecordingFor(int index) => RecordingParts(index) is { Count: 1 } one && one[0].Takes.Count == 1 ? one[0].Takes[0].Path : null;

    /// <summary>
    /// Your own recording of scene <paramref name="index"/> (0-based), as the files to join in order: its
    /// narrationFile; or from the recordings folder scene-NN.wav, or one file a sentence: scene-NN-1.wav,
    /// scene-NN-2.wav… Several takes of one (scene-NN-2-take2.wav) are compared and the best kept, unless one is
    /// marked -best. Empty when there is none.
    /// </summary>
    public IReadOnlyList<RecordedPart> RecordingParts(int index)
    {
        var s = Scenes[index];
        if (s.NoRecording) return Array.Empty<RecordedPart>();
        if (s.NarrationFile is { Length: > 0 } f && System.IO.File.Exists(f)) return new[] { new RecordedPart(0, new[] { new Take(f, 1, true) }) };
        if (Voice.Recordings is not { Length: > 0 } folder || !Directory.Exists(folder)) return Array.Empty<RecordedPart>();
        return Retakes.Find(folder, s.RecordedAs ?? s.Number ?? index + 1);
    }

    /// <summary>What to read for each recording when you narrate the video yourself.</summary>
    public string RecordingScript()
    {
        var sb = new System.Text.StringBuilder();
        sb.Append("# Narration script: ").Append(Title ?? "video").Append("\n\n")
          .Append("Record each part as its own file (.m4a from the sound recorder, .wav or .mp3), named as shown, in one folder; then set \"voice\": { \"recordings\": \"that folder\" }.\n")
          .Append("Pause briefly where you see [pause]. Scenes you do not record are spoken by the computer's voice.\n")
          .Append("Or record a sentence at a time: scene-02-1.wav, scene-02-2.wav and so on (the numbers below). Record a sentence\n")
          .Append("again as scene-02-1-take2.wav: the clearest take is kept (not clipped, not too quiet, the right length), or the\n")
          .Append("one you name with -best (scene-02-1-take2-best.wav). The sentences are joined with a short natural gap.\n\n");
        for (int i = 0; i < Scenes.Count; i++)
        {
            if (string.IsNullOrWhiteSpace(Scenes[i].Narration)) continue;
            var number = (Scenes[i].RecordedAs ?? i + 1).ToString("00", System.Globalization.CultureInfo.InvariantCulture);
            sb.Append("## scene-").Append(number).Append(".wav");
            if ((Scenes[i].Chapter ?? Scenes[i].Title) is { Length: > 0 } t) sb.Append(" — ").Append(t);
            sb.Append("\n\n").Append(Scenes[i].Narration!.Trim()).Append("\n\n");
            var sentences = Retakes.Sentences(Scenes[i].Narration);
            if (sentences.Count > 1)
                for (int k = 0; k < sentences.Count; k++)
                    sb.Append("- scene-").Append(number).Append("-").Append(k + 1).Append(".wav: ").Append(sentences[k]).Append("\n");
            if (sentences.Count > 1) sb.Append("\n");
        }
        return sb.ToString();
    }

    public (int Width, int Height) Size =>
        Canvas.Width is { } w && Canvas.Height is { } h ? (w, h) : VideoResolution.Find(Canvas.Resolution) is var r ? (r.Width, r.Height) : (1920, 1080);
}

public sealed partial class CanvasLayer
{
    /// <summary>A size preset ("Full HD", "4K UHD", …); ignored when width and height are given (e.g. 1080 × 1920 for vertical video).</summary>
    public string Resolution { get; set; } = "Full HD";
    /// <summary>Set for the small pictures of the editor, which may be smaller than any video.</summary>
    [JsonIgnore] public bool ForPreview { get; set; }
    public int? Width { get; set; }
    public int? Height { get; set; }
    public int Fps { get; set; } = 30;
    /// <summary>The background behind the screen (a colour, or the top of a gradient).</summary>
    public string Background { get; set; } = "#1E293B";
    /// <summary>The bottom of the background gradient; null for a plain colour. (Written even when it is null: left out, it has a colour.)</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public string? Background2 { get; set; } = "#0F172A";
    /// <summary>
    /// No background at all: frames saved as pictures (<c>video frames</c>) are clear where nothing is drawn, to lay over
    /// another video. An MP4 cannot be clear, so its background is then black.
    /// </summary>
    public bool Transparent { get; set; }
    /// <summary>How code windows look: "dark" (an editor with line numbers and colours) or "plain" (the light plain-text editor look).</summary>
    public CodeWindow CodeWindow { get; set; } = CodeWindow.Dark;
    /// <summary>The plain editor's menu and status bars; off gives their room to larger code.</summary>
    public bool CodeMenus { get; set; } = true;
    /// <summary>How title, section and closing cards are laid out.</summary>
    public CardLayout CardLayout { get; set; } = CardLayout.Centered;
    /// <summary>How a card's text arrives.</summary>
    public CardAnimation CardAnimation { get; set; } = CardAnimation.Rise;
    public CaptionStyle CaptionStyle { get; set; } = CaptionStyle.Bar;
    /// <summary>
    /// The keyboard shortcuts are named for: "pc" (Ctrl, Alt) or "command" (⌘, ⌥ Option). "Mod" in a keys overlay
    /// is Ctrl on the one and ⌘ on the other.
    /// </summary>
    public KeyboardKind Keyboard { get; set; } = KeyboardKind.Pc;
    /// <summary>How long transitions between scenes take.</summary>
    public double TransitionSeconds { get; set; } = UsualTransitionSeconds;
    internal const double UsualTransitionSeconds = 0.5;
    /// <summary>Space around the screen as a share of the frame (0 = edge to edge, 0.06 = a framed, "floating" screen).</summary>
    public double Padding { get; set; } = 0.06;
    /// <summary>
    /// Rounded corners of the screen (pixels at 1080 lines). Kept small: a deeper curve cuts off what sits in a window's
    /// corners, such as its icon and its close button.
    /// </summary>
    public double CornerRadius { get; set; } = 6;
    public bool Shadow { get; set; } = true;
    /// <summary>
    /// A thin progress bar along the bottom showing how far the video is: from the end of its opening (cards with the role
    /// "intro") to the start of its closing (cards with the role "outro", an end screen).
    /// </summary>
    public bool ProgressBar { get; set; } = true;
    /// <summary>
    /// The narration as captions in the picture, timed to the voice: large, plain, widely spaced text on a calm band,
    /// two short lines at most. Helps viewers with dyslexia, viewers watching without sound, and everyone else.
    /// </summary>
    public bool Captions { get; set; }
    /// <summary>Each cut lands on a beat of the music: scenes are made a little longer (less than a beat) where needed.</summary>
    public bool CutsOnBeat { get; set; }
    /// <summary>A small "you are here" sign at the top: the chapter and how far through the lecture it is.</summary>
    public bool Signpost { get; set; }
    /// <summary>How the narration's captions look (box, outline, shadow, highlight or bold; colours, capitals, size). Left out: the box.</summary>
    public CaptionLook? CaptionLook { get; set; }
    /// <summary>Where the narration's captions sit: at the bottom, the top, or "auto" (the top when they would cover what a scene points at). Scenes can choose their own.</summary>
    public CaptionPlace CaptionPlace { get; set; } = CaptionPlace.Bottom;
    /// <summary>The sounds that matter in the caption files and caption track ("[music]", "[click]", "[typing]"), for viewers who cannot hear.</summary>
    public bool SoundCues { get; set; }
    /// <summary>A plain, open typeface for captions, banners and signs (easier to read with dyslexia).</summary>
    public bool ReadableFont { get; set; }
    /// <summary>
    /// Your own font files (TTF or OTF) by name: "text", "title" and "code" are used for the whole video, and any other
    /// name can be given as an element's "font". { "title": "fonts/Brand-Bold.ttf" }
    /// </summary>
    public Dictionary<string, string>? Fonts { get; set; }
    /// <summary>
    /// How numbers are written for the viewers, in charts, counters, plots, lesson scenes and formulae: "comma" (1,234.5), "indian"
    /// (12,34,567.8), "dot" (1.234,5), "space" (1 234,5) or "none". The way of the video's "language" unless given, else "comma".
    /// </summary>
    public string? Numbers { get; set; }
    /// <summary>
    /// The one light of the video: the way shadows fall, in degrees (90 is straight down, the usual; 60 down and to the
    /// right, 120 down and to the left). Every window, card and element then casts its shadow that way.
    /// </summary>
    public double? Light { get; set; }
    /// <summary>
    /// A person's hand on the mouse: the pointer stays on the screen and carries on from where it was, scene after
    /// scene; it glides on gentle curves at a human pace, presses when it clicks and draws strokes. Off: each pointer
    /// overlay appears, moves in a straight line and disappears at its end.
    /// </summary>
    public bool Hand { get; set; } = true;
    /// <summary>
    /// What lies behind the screen and the cards: "gradient" (the background colours from top to bottom), "mesh" (soft
    /// glows of the accent colour drifting into the background, as in modern app and product videos), "dots" (a faint
    /// dot grid, darker towards the edges) or "stage" (a faint grid of lines under a soft pool of light, like a studio
    /// backdrop: strongest on a saturated colour).
    /// </summary>
    public Backdrop Backdrop { get; set; } = Backdrop.Gradient;
    /// <summary>
    /// The backdrop's grid or dots drift slowly, so the picture never sits quite still. Off by default: a drifting
    /// backdrop changes every frame, so still moments are drawn again rather than copied, and renders take longer.
    /// </summary>
    public bool Drift { get; set; }
    /// <summary>
    /// With <see cref="Captions"/>: a few words at a time in bold, the word being said lit up in the accent colour, timed
    /// to the voice itself. Off: whole phrases on a calm band.
    /// </summary>
    public bool CaptionWords { get; set; }
    /// <summary>The pointer leaves a short soft blur behind it when it moves fast, as a camera sees a moving hand.</summary>
    public bool MotionBlur { get; set; } = true;
    /// <summary>
    /// For a check render: guides on every frame (the title-safe area 5% in from each edge and, on vertical videos, the
    /// parts video sites cover with their own buttons and text), and a list of the text that crosses them beside the
    /// video. Turn it off again for the finished video.
    /// </summary>
    public bool SafeAreas { get; set; }
    /// <summary>
    /// Screens cut to the frame's shape around what is clicked or pointed at, so they fill a square or upright frame
    /// instead of sitting small in the middle of it. Null: on for every shape but wide.
    /// </summary>
    public bool? Reframe { get; set; }
}

/// <summary>
/// The colour and finish of the video or of one scene: a ready-made look, the everyday adjustments, a look file, and
/// finishing touches. Everything is off unless given; a scene's look is used instead of the video's for that scene,
/// and a transition fades from one look to the next.
/// </summary>
public sealed class LookLayer
{
    /// <summary>"clean", "warm", "cool" or "cinematic": a ready-made look, adjusted further by the values below.</summary>
    public string? Preset { get; set; }
    /// <summary>Brighter or darker, in stops (-2 to 2): one stop up doubles the light. Highlights roll off instead of clipping.</summary>
    public double Exposure { get; set; }
    /// <summary>-1 to 1: more (an S-curve through the middle grey) or less contrast. Black and white stay where they are.</summary>
    public double Contrast { get; set; }
    /// <summary>-1 (black and white) to 1 (twice as colourful).</summary>
    public double Saturation { get; set; }
    /// <summary>-1 (cooler, bluer light) to 1 (warmer, more golden light). White stays as bright.</summary>
    public double Temperature { get; set; }
    /// <summary>-1 (greener) to 1 (pinker): what warmer and cooler cannot put right, such as the green of a neon tube. White stays as bright.</summary>
    public double Tint { get; set; }
    /// <summary>The bright parts alone, -1 (brought down, so a pale sky shows its clouds again) to 1 (brighter). White, black and the dark parts stay.</summary>
    public double Highlights { get; set; }
    /// <summary>The dark parts alone, -1 (darker) to 1 (brought up, so what is in the shade can be seen). Black, white and the bright parts stay.</summary>
    public double Shadows { get; set; }
    /// <summary>Curves through points of your own, for the brightness and for red, green and blue.</summary>
    public LookCurves? Curves { get; set; }
    /// <summary>Single colour ranges changed on their own (a blue made teal), the rest left as it is.</summary>
    public List<ColourChange>? Change { get; set; }
    /// <summary>Black and white, with how bright each colour turns, and a tint. {} is plain black and white.</summary>
    public GreyMix? Grey { get; set; }
    /// <summary>A colour look file (.cube, 3D or 1D) put over the adjustments.</summary>
    public string? Cube { get; set; }
    /// <summary>How much of the look file (0 to 1).</summary>
    public double CubeStrength { get; set; } = 1;
    /// <summary>Fine film grain that moves from frame to frame, strongest in the mid-tones (0 to 1; 0.2 is subtle).</summary>
    public double Grain { get; set; }
    /// <summary>Darker edges, to draw the eye to the middle (0 to 1; at 1 the corners are about half as bright).</summary>
    public double Vignette { get; set; }
    /// <summary>Soft warm glows drifting in from the edges, as when light gets into a film camera (0 to 1).</summary>
    public double LightLeaks { get; set; }
}

/// <summary>
/// Fixes for a picture (a scene's screenshot or picture, or the presenter's picture), worked out once when it is
/// loaded. Each is off unless given.
/// </summary>
public sealed class PictureFix
{
    /// <summary>Crisper edges (0 to 1), for a screenshot shown larger or a soft photo.</summary>
    public double Sharpen { get; set; }
    /// <summary>Less noise (0 to 1) in a photo from a webcam or phone; edges are kept.</summary>
    public double Denoise { get; set; }
    /// <summary>
    /// "green", "blue" or a colour like "#00B140": that background (a green or blue screen) becomes see-through. "dark" or
    /// "bright": the dark or the bright parts do, so sparks filmed on black, or ink on white paper, lie over the scene.
    /// </summary>
    public string? Key { get; set; }
    /// <summary>With the key "dark" or "bright": what is clear altogether, from black (or white) to this far (0 to 1; 0.04 without one).</summary>
    public double? KeyFrom { get; set; }
    /// <summary>
    /// With the key "dark" or "bright": how far it is from clear to solid. 1 (without one) keeps every glow as soft as it
    /// was filmed; 0.1 cuts a nearly hard edge and keeps the rest solid.
    /// </summary>
    public double? KeySoft { get; set; }
    /// <summary>
    /// Another picture (a file) whose colours this one is given: its black, white and middle, the colour of its light and how
    /// strong its colours are. For screenshots of two machines that sit side by side.
    /// </summary>
    public string? Match { get; set; }
    /// <summary>How much of "match": 0 to 1.</summary>
    public double MatchStrength { get; set; } = 1;
    /// <summary>Automatic exposure and white balance, for a picture from a webcam or phone.</summary>
    public bool Auto { get; set; }
    /// <summary>A tilted photo set straight: turned this many degrees clockwise (-45 to 45), and cut so no empty corner shows.</summary>
    public double Straighten { get; set; }
    /// <summary>
    /// A slide, a page or a screen photographed at an angle: its four corners in the picture's pixels (top left, top
    /// right, bottom right, bottom left). That part is pulled square and becomes the picture.
    /// </summary>
    public List<double[]>? Corners { get; set; }

    [System.Text.Json.Serialization.JsonIgnore]
    public bool Any => Sharpen > 0 || Denoise > 0 || !string.IsNullOrWhiteSpace(Key) || Auto || Straighten != 0 || Corners is { Count: 4 } || Matches;

    /// <summary>True when it is given the colours of another picture.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Matches => !string.IsNullOrWhiteSpace(Match) && MatchStrength > 0;

    /// <summary>What the fix does, as text: pictures loaded with the same fix are the same picture.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string Signature => string.Create(CultureInfo.InvariantCulture, $"s{Sharpen}d{Denoise}k{Key}a{Auto}")
        + (Straighten == 0 ? "" : string.Create(CultureInfo.InvariantCulture, $"t{Straighten}")) + (Corners is null ? "" : "c" + string.Join(";", Corners.Select(c => string.Join(",", c.Select(n => n.ToString("R", CultureInfo.InvariantCulture))))))
        + (KeyFrom is null && KeySoft is null ? "" : string.Create(CultureInfo.InvariantCulture, $"f{KeyFrom}o{KeySoft}")) + (Matches ? string.Create(CultureInfo.InvariantCulture, $"m{MatchStrength}{Match}|{Changed(Match!)}") : "");

    /// <summary>When a file last changed, so that a picture made with it is made again.</summary>
    private static long Changed(string file)
    {
        try { return System.IO.File.Exists(file) ? System.IO.File.GetLastWriteTimeUtc(file).Ticks : 0; }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return 0; }
    }

    /// <summary>
    /// The corners in a picture of a size (from its top left, round to its bottom left) that become the new picture, and
    /// its size; null when the picture keeps its shape.
    /// </summary>
    public ((double X, double Y)[] Corners, int Width, int Height)? Squared(int width, int height)
    {
        if (Corners is { Count: 4 } c && c.All(p => p is { Length: 2 }))
        {
            double Far(int a, int b) => Math.Sqrt(Math.Pow(c[a][0] - c[b][0], 2) + Math.Pow(c[a][1] - c[b][1], 2));
            return (c.Select(p => (p[0], p[1])).ToArray(), (int)Math.Clamp(Math.Round(Math.Max(Far(0, 1), Far(3, 2))), 2, 8000), (int)Math.Clamp(Math.Round(Math.Max(Far(0, 3), Far(1, 2))), 2, 8000));
        }
        if (Straighten == 0) return null;
        // The largest part of the picture's own shape that fits inside it once it is turned.
        double turn = Straighten * Math.PI / 180, cos = Math.Cos(turn), sin = Math.Abs(Math.Sin(turn));
        double k = Math.Min(width / (width * cos + height * sin), height / (width * sin + height * cos)), w = width * k, h = height * k;
        (double, double) From(double x, double y) => (width / 2.0 + x * cos + y * Math.Sin(turn), height / 2.0 - x * Math.Sin(turn) + y * cos);
        return (new[] { From(-w / 2, -h / 2), From(w / 2, -h / 2), From(w / 2, h / 2), From(-w / 2, h / 2) }, Math.Max(2, (int)Math.Floor(w)), Math.Max(2, (int)Math.Floor(h)));
    }
}

/// <summary>What lies behind the screen and the cards.</summary>
public enum Backdrop { Gradient, Mesh, Dots, Stage }

public sealed partial class VoiceLayer
{
    /// <summary>The voice's name as listed by ClickTrail (list_voices); null for the default voice.</summary>
    public string? Name { get; set; }
    /// <summary>The persona the narration was written in (for the record; the text is what is spoken).</summary>
    public string? Persona { get; set; }
    /// <summary>The voice that reads the scenes' "description"s on the audio-description sound track; null for the narration's voice.</summary>
    public string? Describer { get; set; }
    /// <summary>Seconds of quiet after each scene's narration before the scene ends.</summary>
    public double Pause { get; set; } = 0.6;
    /// <summary>How fast the voice speaks (1 = its natural pace; 0.85 slower, 1.1 faster). Scenes can set their own.</summary>
    public double Pace { get; set; } = 1;
    /// <summary>The narration's target speed in words a minute (150 when not given): scenes far from it are noted, with the pace that would bring them there.</summary>
    public double? WordsPerMinute { get; set; }
    /// <summary>
    /// A folder of your own recordings: scene-01.m4a (or .wav, .mp3), scene-02.m4a, … (numbered by scene). A scene with a recording
    /// uses it instead of the computer's voice; "ClickTrail video script" lists what to read for each file.
    /// </summary>
    public string? Recordings { get; set; }
    /// <summary>
    /// Make the finished sound as loud as video sites expect (speech about −16 dBFS, peaks kept below clipping). Off:
    /// your own recordings are used at the level they were made (for finished voice files that need no more work), and
    /// only the computer's voice is brought to an even level.
    /// </summary>
    public bool Loudness { get; set; } = true;
    /// <summary>A soft click sound with each click ripple.</summary>
    public bool ClickSounds { get; set; } = true;
    /// <summary>How loud the click sound is, from 0 (silent) to 1 (a soft click, well under the voice).</summary>
    public double ClickVolume { get; set; } = 1;
    /// <summary>
    /// Quiet sound effects, as edited videos have: a soft whoosh as a scene slides, zooms or wipes in, and a light pop
    /// as a call-out, text, key caps or a picture appears.
    /// </summary>
    public bool Effects { get; set; }
    /// <summary>
    /// How words are said, when the voice would get them wrong: {"Ajdcode": "A J D code"}. Only the speech changes;
    /// subtitles keep the written words.
    /// </summary>
    public Dictionary<string, string>? Pronounce { get; set; }
    /// <summary>
    /// Voice EQ: a gentle low cut under 80 Hz and a 3 dB lift around 3.5 kHz for clearer speech. Off: the voice is
    /// used exactly as it came. The same goes for each of the voice steps below; all of them are off unless asked for.
    /// </summary>
    public bool Eq { get; set; }
    /// <summary>A compressor that evens out the voice, and a limiter that keeps the whole sound track's true peak under −1 dBTP.</summary>
    public bool Compressor { get; set; }
    /// <summary>Softens sharp "s" and "sh" sounds.</summary>
    public bool DeEsser { get; set; }
    /// <summary>Your own recordings: breaths between phrases turned down and mouth clicks in the pauses smoothed away.</summary>
    public bool QuietBreaths { get; set; }
    /// <summary>Your own recordings: background noise in the pauses turned down, the gaps filled with the room's own quiet sound.</summary>
    public bool Gate { get; set; }
    /// <summary>
    /// Sound effects heard from where they happen: a click on the left of the screen from the left. The voice and the
    /// music stay in the middle. Makes the sound track stereo.
    /// </summary>
    public bool PanEffects { get; set; }
    /// <summary>Also save the voice, the music and the effects each as its own WAV file beside the video, at the levels used in the video.</summary>
    public bool Stems { get; set; }

    /// <summary>True when any of the voice's finishing steps is on.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Polished => Eq || Compressor || DeEsser;

    /// <summary>
    /// The text with each word in <see cref="Pronounce"/> replaced by how it is said (whole words, any case), and the code
    /// between backticks written as people say it.
    /// </summary>
    /// <param name="code">The language of the code the scene shows.</param>
    public string Spoken(string text, string? code = null)
    {
        if (ReadCode) text = SpokenMath.InSpeech(text, Pronounce);
        text = Said(text);
        return ReadCode ? SpokenCode.InText(text, code) : text;
    }

    /// <summary>A narration as the voice is given it: every word written the way it is said, the pauses still marked.</summary>
    /// <param name="language">The language it is in; null for English.</param>
    public string ForSpeech(string text, string? code, string? language) => VideoText.ForSpeech(Spoken(text, code), language);

    /// <summary>Speech together with how the words of the <paramref name="narration"/> are said in it, where it is known when each of its thoughts begins.</summary>
    public PcmAudio? WithReading(PcmAudio? speech, string narration, string? code, string? language) =>
        speech is { Thoughts: { Count: > 0 } thoughts } ? speech with { Reading = Reading.Of(narration, part => ForSpeech(part, code, language), thoughts) } : speech;

    private string Said(string text)
    {
        if (Pronounce is null) return text;
        foreach (var (word, said) in Pronounce.Where(p => p.Key.Length > 0).OrderByDescending(p => p.Key.Length))
        {
            // Most words of a long list are not in a text; in plain letters that is seen at once.
            if (!text.Contains(word, StringComparison.OrdinalIgnoreCase) && System.Text.Ascii.IsValid(word) && System.Text.Ascii.IsValid(text)) continue;
            text = System.Text.RegularExpressions.Regex.Replace(text, @"(?<!\w)" + System.Text.RegularExpressions.Regex.Escape(word) + @"(?!\w)",
                said.Replace("$", "$$"), System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        }
        return text;
    }
}

public sealed class BrandLayer
{
    /// <summary>The colour of boxes, arrows, the caption bar and the progress bar.</summary>
    public string Accent { get; set; } = "#F5C23D";
    /// <summary>A PNG shown small in a corner throughout.</summary>
    public string? Logo { get; set; }
    public Corner LogoCorner { get; set; } = Corner.TopRight;
    /// <summary>Text shown faintly in a corner throughout (a channel or company name).</summary>
    public string? Watermark { get; set; }
    public Corner WatermarkCorner { get; set; } = Corner.BottomRight;
}

public sealed partial class MusicLayer
{
    /// <summary>A WAV file (16-bit) played under the video, repeated as needed.</summary>
    public string File { get; set; } = "";
    /// <summary>Music made by ClickTrail when there is no file: "calm" (soft chords) or "bright" (chords with a light arpeggio).</summary>
    public string? Style { get; set; }
    /// <summary>Who made the music, and its licence, for the description's credits.</summary>
    public string? Credit { get; set; }
    public double Volume { get; set; } = 0.25;
    /// <summary>Lower the music while the voice speaks.</summary>
    public bool Duck { get; set; } = true;
    /// <summary>
    /// End with the video: music made here ends on its home chord as the video ends; a music file is shortened (or
    /// repeated) at the join heard least, in step with its beat, so its own ending plays as the video ends. Off: the
    /// music repeats from the start and fades out at the end.
    /// </summary>
    public bool EndOnTime { get; set; } = true;
    /// <summary>Seconds over which the music fades from one to the next where a scene changes it.</summary>
    public double Crossfade { get; set; } = 2;

    /// <summary>True for a scene's music choice that means quiet.</summary>
    public static bool IsNone(string choice) =>
        string.Equals(choice, "none", StringComparison.OrdinalIgnoreCase) || string.Equals(choice, "off", StringComparison.OrdinalIgnoreCase);
}

/// <summary>A presenter character (a PNG with a transparent background) that bounces gently in time with the narration.</summary>
public sealed class PresenterLayer
{
    /// <summary>"mascot": ClickTrail's own 3D character (it turns, nods, blinks and talks); otherwise <see cref="Image"/> is used.</summary>
    public string? Style { get; set; }
    /// <summary>The mascot's shirt colour (it defaults to the brand's accent colour).</summary>
    public string? Shirt { get; set; }
    /// <summary>A short word printed down the mascot's barrel, such as the channel's name.</summary>
    public string? Label { get; set; }
    public string Image { get; set; } = "";
    /// <summary>Who made the presenter's picture, for the description's credits.</summary>
    public string? Credit { get; set; }
    /// <summary>The corner it stands in. When none is named, the mascot stands at the bottom left and a picture at the bottom right.</summary>
    public Corner? Corner { get; set; }
    /// <summary>Its height as a share of the frame.</summary>
    public double Size { get; set; } = 0.2;
    /// <summary>Also on title cards (off: the presenter shows on code, diagrams and screens only).</summary>
    public bool OnCards { get; set; }
    /// <summary>
    /// Always, or only at key moments (the welcome, the problem, reviews and summaries, a quiz, the goodbye): it
    /// pops in for those scenes, stays in its corner, reacts only to what matters, and leaves the rest to the content.
    /// </summary>
    public PresenterAppearance Appears { get; set; } = PresenterAppearance.Always;
    /// <summary>Fixes for the presenter's picture: a green or blue screen keyed out, automatic exposure and white balance, less noise.</summary>
    public PictureFix? Fix { get; set; }
    /// <summary>A film of a person's face that moves the mascot's: "me.mp4", or { "clip": "me.mp4", "from": 12 }. It starts with the video.</summary>
    public FaceFilm? Face { get; set; }

    /// <summary>
    /// The corner it stands in: the one its file names, or its usual one. In a vertical video the bottom right is under the
    /// buttons of video sites, so it stands at the bottom left there.
    /// </summary>
    public Corner StandsIn(bool vertical)
    {
        var corner = Corner ?? (IsMascot ? Video.Corner.BottomLeft : Video.Corner.BottomRight);
        return vertical && corner == Video.Corner.BottomRight ? Video.Corner.BottomLeft : corner;
    }

    /// <summary>The built-in 3D presenter, and not a picture.</summary>
    [JsonIgnore] public bool IsMascot => string.Equals(Style, "mascot", StringComparison.OrdinalIgnoreCase);
}

public enum PresenterAppearance { Always, KeyMoments }

/// <summary>One point on a card: its words and, optionally, when it appears (seconds into the scene).</summary>
/// <summary>A gap in a line of code for the viewer to fill: the text on that line (1 = the first) that is hidden at first.</summary>
public sealed class CodeGap
{
    public int Line { get; set; }
    public string Text { get; set; } = "";
}

public sealed class CardPoint
{
    public string Text { get; set; } = "";
    public double? Start { get; set; }
}

public enum Corner { TopLeft, TopRight, BottomLeft, BottomRight }
public enum CodeWindow { Dark, Plain }
public enum SceneKind
{
    Step, Card, Image, Code, Diagram, Terminal, Memory, Math, Chart, Structure, Plot, Game, Stage, Layers, Flow,
    // From here on each kind is kept whole in one place: see SceneFamilies.
    Bits, Pipeline, Services, Dashboard, Editor, History, Table, Network, Lanes, Cache, Chemistry, Logic, Geometry, Automaton, Solid,
    // A stretch of a recorded screen: drawn as step and image scenes are (see Footages).
    Footage,
}
/// <summary>
/// Box: a plain box with rounded corners, for flows and ideas that are not classes. State: a state of a state machine
/// (well rounded). Start: the filled dot where a flow or a state machine starts; End: the ring with a dot where it ends.
/// Decision: a diamond with its question. Bar: a fork or a join (a thick bar). UseCase: an oval. Actor: a stick figure.
/// Table: a database table, its name in a band and a row for each column, keys marked. Component: a box with the
/// component mark in its corner. Package: a folder with a tab. Provided: an interface a component provides, a small
/// ball with its name beside it.
/// </summary>
public enum NodeKind { Class, Interface, Abstract, Object, Note, Box, State, Start, End, Decision, Bar, UseCase, Actor, Table, Component, Package, Provided }
/// <summary>
/// Relationships in UML class-diagram notation: uses (directed association: solid line, open arrow), inherits
/// (generalization: solid line, hollow triangle), implements (realization: dashed line, hollow triangle), creates
/// (dependency labelled «create»), depends (dependency: dashed line, open arrow), contains (composition: filled
/// diamond at the owner), aggregates (aggregation: hollow diamond at the owner), calls (dashed open arrow), line (a
/// plain line with no arrowhead), requires (a line ending in a socket that cups a provided interface's ball).
/// </summary>
public enum EdgeStyle { Uses, Inherits, Implements, Creates, Contains, Calls, Depends, Aggregates, Line, Requires }
/// <summary>
/// How a scene comes in: fade (mixed), cut, slide, zoom, wipe (an accent band), or focus (the old scene goes out of
/// focus and the new one comes into it, like a camera pulling focus).
/// </summary>
/// <summary>
/// How a scene comes in. Duster: the board before is wiped away by a duster, in sweeps, to show the new scene. Black,
/// White: through that colour. SoftWipe: in any direction with a soft or shaped edge. Circle: a disc of the accent colour
/// grows and the new scene grows inside it. Swing: the camera swings fast to the next scene. Pass: behind something dark
/// that passes close to the camera. Dissolve: in patches that appear all over and grow together. Page: the scene before
/// turns over like a page. Ripple: a ring of waves runs out from the last click, with the new scene inside it.
/// </summary>
public enum TransitionKind { Fade, Cut, Slide, Zoom, Wipe, Focus, Duster, Black, White, SoftWipe, Circle, Swing, Pass, Dissolve, Page, Ripple, Shader }
public enum ZoomTarget { Region, Click }
/// <summary>
/// Typing: the text in x, y, width, height is typed in a letter at a time, from start to end, with key sounds. Until
/// then it is covered with the colour (default the console's black); toY also keeps everything under it, down to
/// toY, covered until the typing ends, so a command's output appears only once the command has been typed.
/// <para>Draw: the hand draws along <see cref="Overlay.Points"/> with the button held, and the drawing appears under
/// the pen as it goes (see <see cref="RevealKind"/>).</para>
/// </summary>
public enum OverlayType { Box, Highlight, Arrow, Spotlight, Blur, Text, Callout, Ripple, Pointer, Keys, Image, Typing, Draw, Countdown, Smoke, Cover, Magnifier }

/// <summary>
/// How a drawn stroke appears. Stroke: the finished picture (<see cref="Overlay.Step"/> or <see cref="Overlay.Image"/>)
/// shows through under the pen as it passes, as a brush or pencil draws. Stretch: what changed grows from the first
/// point to the pen, as a line, a shape or a selection does while it is dragged out. Ink: a line in the overlay's
/// colour, as a teacher marks the screen. None: only the hand moves (dragging something); the finished picture, if
/// any, appears as the button is let go.
/// </summary>
public enum RevealKind { Stroke, Stretch, Ink, None }

/// <summary>The pointer's look: the arrow, a thin cross for precise work, a pen for drawing, the text bar for text.</summary>
public enum CursorShape { Arrow, Cross, Pen, Beam }

/// <summary>A click made when the pointer arrives: a press with a ripple and a click sound (two for a double-click).</summary>
public enum PointerClick { Left, Double, Right }
/// <summary>Where a text overlay or a countdown sits: a countdown at the top or bottom sits at the right.</summary>
public enum TextPlace { Top, Center, Bottom, TopRight, BottomRight, Pointer }

public sealed partial class Scene
{
    public SceneKind Kind { get; set; } = SceneKind.Step;
    /// <summary>A note for whoever writes the video ("record this again"): never shown or spoken; listed by the check.</summary>
    public string? AuthorNote { get; set; }
    /// <summary>"intro", "outro" or "section": cards a template styles (and does not add twice).</summary>
    public string? Role { get; set; }
    /// <summary>The presenter's cues for this scene (walk, act, feel); without them it follows the scene and the narration.</summary>
    [JsonPropertyName("presenter")]
    public List<PresenterCue>? PresenterCues { get; set; }
    /// <summary>Show (true) or hide (false) the presenter in this scene, whatever the presenter's own setting.</summary>
    public bool? ShowPresenter { get; set; }
    /// <summary>
    /// A card's points, shown one at a time under its title (the latest bright, earlier ones dimmed). Without a
    /// start, they appear in step with the narration, evenly spread over it.
    /// </summary>
    public List<CardPoint> Points { get; set; } = new();
    /// <summary>The silence after this scene's narration, instead of the voice's: longer to let a point land, shorter when the next scene goes on with the same thought.</summary>
    public double? PauseAfter { get; set; }
    /// <summary>
    /// Thinking time, in seconds, after the narration (a question): a countdown ring ticks down on the card, with a
    /// soft tick each second, before the next scene gives the answer.
    /// </summary>
    public double? Countdown { get; set; }
    /// <summary>The words under the countdown ring, instead of "Get ready to think", "Think it through" and "Answer next".</summary>
    public string? CountdownLabel { get; set; }
    /// <summary>
    /// Cards: a question with choices (2 to 6). The title is the question; the choices show one after another, marked
    /// A, B, C…; after the thinking time ("countdown", or 4 s) the right one ("answer") is marked ✓ and the rest dim
    /// with ✗, so the answer never rests on colour alone.
    /// </summary>
    public List<string>? Choices { get; set; }
    /// <summary>Cards with choices: the right choice (1 = the first).</summary>
    public int? Answer { get; set; }
    /// <summary>Cards with choices: a few words under the choices once the answer shows ("decimal keeps every paisa").</summary>
    public string? AnswerNote { get; set; }
    /// <summary>
    /// Code scenes: a gap to fill. The text on that line shows as a blank box with "?" while the viewer thinks
    /// ("countdown", or 4 s after the words), then the answer types into the box and stays marked.
    /// </summary>
    public CodeGap? Gap { get; set; }
    /// <summary>
    /// Code scenes with "before": spot the bug. The code before the change is the puzzle, marked "Spot the bug"; the
    /// change waits for the thinking time ("countdown", or 4 s after the words), then the wrong lines are struck out
    /// and the fix is typed in, marked "Fixed".
    /// </summary>
    public bool Bug { get; set; }
    /// <summary>
    /// Code scenes: the wrong way, shown beside the code in a window of its own and marked "✗ Avoid this"; the code
    /// (the right way) comes in a moment later, marked "✓ Do this". Both windows use the same text size.
    /// </summary>
    public string? Wrong { get; set; }
    /// <summary>
    /// Cards: pause and try. A clear sign with a pause mark, the task (the title) and its hints (the points), held for
    /// the scene's "seconds" while a bar runs down; it starts a chapter of its own ("Try it") unless it names one.
    /// </summary>
    public bool Try { get; set; }
    /// <summary>
    /// Cards: a viewer's question (the title) in a speech bubble, with who asked ("Priya"; "" for "A viewer"). It
    /// starts a chapter of its own ("Your questions") unless it names one; the scenes after it give the answer.
    /// </summary>
    public string? Asked { get; set; }
    /// <summary>
    /// Maths scenes: formulae in the usual backslash notation ("a^2 + b^2 = c^2", "\\frac{1}{2}"), one line under
    /// another with their equals signs lined up. Without "at", line N comes with sentence N of the narration.
    /// </summary>
    public List<MathLine>? Math { get; set; }
    /// <summary>
    /// Chart scenes: a column, bar, line, area, pie, donut, scatter or histogram chart that builds in, part after part,
    /// with values called out as they are said. In 2D, or in depth.
    /// </summary>
    public Chart? Chart { get; set; }
    /// <summary>
    /// Structure scenes: an array, stack, queue, linked list, hash table, heap, search tree, table, call tree, set
    /// diagram, map or graph whose steps come with the sentences: cells compared and swapped, items pushed, popped, put in and
    /// taken out, named arrows that slide, keys hashed to their buckets, a heap kept in order, a tree walked and turned,
    /// a table filled cell by cell, calls made and returned, regions lit, a graph walked; or an array that sorts itself,
    /// or a table, call tree or graph that solves by itself.
    /// </summary>
    public Structure? Structure { get; set; }
    /// <summary>
    /// Plot scenes: axes with a grid, or a number line, drawn on as the sentences come: curves traced from left to
    /// right, points marked (their coordinates read off the axes), tangents with their slopes, areas shaded with their
    /// size, segments and arrows; on a number line, points, jumps and intervals.
    /// </summary>
    public Plot? Plot { get; set; }
    /// <summary>
    /// Game scenes: a level built from tiles that scrolls side-on with background layers, and sprites cut from sprite
    /// sheets that walk, run, jump, wait, turn and play their moves in time with the words, picking things up for a
    /// score, with a health bar and sounds to match.
    /// </summary>
    public Game? Game { get; set; }
    /// <summary>
    /// Stage scenes: drawn characters on a backdrop that walk, turn, jump, look, feel, gesture, speak the narration with
    /// mouth shapes that follow its words, hold and pass things and shake hands, in time with the words.
    /// </summary>
    public Stage? Stage { get; set; }
    /// <summary>
    /// Layers scenes: a thing seen from above at an angle as a stack of flat layers that lifts apart, points out each
    /// layer in turn with a numbered mark and a line to its name, and comes back together if asked.
    /// </summary>
    public LayerStack? Layers { get; set; }
    /// <summary>
    /// Flow scenes: a small factory seen from above at an angle, items riding belts from machine to machine and
    /// queuing in front of the slowest, which is marked as the bottleneck once its queue gives it away.
    /// </summary>
    public Flow? Flow { get; set; }
    /// <summary>
    /// Diagram scenes: which way boxes laid out for you run, whether the pen draws the diagram as a tutor would, and the
    /// diagram written as short lines ("Order -> Payment: pays").
    /// </summary>
    public DiagramOptions? Diagram { get; set; }
    /// <summary>
    /// Maths scenes: parts named in the formulae (\class{name}{…}) shown, lit or circled as the words reach them. A
    /// named part keeps one colour (and its own underline) on every line, and moves to its place on the next line.
    /// </summary>
    public List<MathPart>? Parts { get; set; }
    /// <summary>Maths scenes: number the lines (1, 2, 3…), as in a proof, with each line's "note" as its reason.</summary>
    public bool Numbered { get; set; }
    /// <summary>
    /// Maths scenes: how each line is written: "type" (symbol by symbol, with key sounds), "pen" (each symbol traced
    /// by hand), or by hand in "chalk", "brush" or "crayon". Without it, each line fades in. Diagrams, geometry and other
    /// scenes that a hand can draw: what they are drawn with ("pen", "chalk", "brush" or "crayon").
    /// </summary>
    public string? Write { get; set; }
    /// <summary>Scenes that are written or drawn by hand: a board behind them: "chalkboard" or "whiteboard".</summary>
    public string? Board { get; set; }
    /// <summary>
    /// Maths scenes: when a duster wipes the board, and which lines (1, 2…); without lines, all the working so far,
    /// and the lines after it are written from the top again.
    /// </summary>
    public List<BoardWipe>? Wipes { get; set; }
    /// <summary>
    /// Terminal scenes: each command and what it printed. Memory scenes: the stack and heap after each line of code.
    /// Without "at", step N comes with sentence N of the narration.
    /// </summary>
    public List<SceneStep> Steps { get; set; } = new();
    /// <summary>Terminal scenes: the prompt before each command ("C:\\work>", "$"); "> " when not given.</summary>
    public string? Prompt { get; set; }
    /// <summary>Terminal scenes: "dark" (light text on black, the usual) or "light" (dark text on white).</summary>
    public string? Theme { get; set; }
    /// <summary>
    /// Terminal scenes: output lines marked, and brought closer, while the voice explains them. Code scenes: lines of
    /// the code ("lines": "4-6"; "step" is not used), marked and brought closer one span after another.
    /// </summary>
    public List<LineFocus> Focus { get; set; } = new();
    /// <summary>Code scenes: the code before a change. It shows first; then the lines taken out are marked and close up, and the new lines are typed in.</summary>
    public string? Before { get; set; }
    /// <summary>Code scenes with "before": when the change happens; with the second sentence of the narration when not given.</summary>
    public Moment? ChangeAt { get; set; }
    /// <summary>Diagrams: text and boxes this much larger (1.3 = 30% larger), for diagrams with few classes.</summary>
    public double? Scale { get; set; }
    /// <summary>This card's layout, instead of the canvas's.</summary>
    public CardLayout? Layout { get; set; }
    /// <summary>This card's animation, instead of the canvas's.</summary>
    public CardAnimation? Animation { get; set; }
    /// <summary>The step whose screenshot is shown (step scenes).</summary>
    public int? Step { get; set; }
    /// <summary>A PNG, JPEG or SVG to show: image scenes; on cards, the picture; on code scenes, a picture beside the code.</summary>
    public string? Image { get; set; }
    /// <summary>Code scenes: seconds into the scene when the picture beside the code pops in (default 0.4).</summary>
    public double? ImageAt { get; set; }
    /// <summary>The card's heading, or the code card's file name / heading.</summary>
    public string? Title { get; set; }
    public string? Subtitle { get; set; }
    /// <summary>Source code shown on a code card (keywords, strings, comments and types are coloured).</summary>
    public string? Code { get; set; }
    /// <summary>The language of the code ("csharp", "javascript", "python", "sql", …), for colouring.</summary>
    public string? Language { get; set; }
    /// <summary>Lines of the code to highlight (1 = first), e.g. while the voice explains them.</summary>
    public List<int>? HighlightLines { get; set; }
    /// <summary>Code scenes: the number shown beside the first line (default 1), when the code is a part of a longer file.</summary>
    public int? FirstLineNumber { get; set; }
    /// <summary>Type the code in line by line over the first part of the scene.</summary>
    public bool Reveal { get; set; }
    /// <summary>Cards with points: each point is ticked off as it shows, a ✓ in place of its number (a goals card at the end).</summary>
    public bool Ticks { get; set; }
    /// <summary>Seconds the typing takes (from 0.3 s in); null for 60% of the scene.</summary>
    public double? TypingSeconds { get; set; }
    /// <summary>Key sounds while the code is typed in.</summary>
    public bool TypingSound { get; set; } = true;
    /// <summary>The boxes of a diagram scene (classes, interfaces, objects, notes).</summary>
    public List<DiagramNode> Nodes { get; set; } = new();
    /// <summary>The arrows between diagram boxes.</summary>
    public List<DiagramEdge> Edges { get; set; } = new();
    /// <summary>The words spoken over this scene. The scene lasts until they have been said.</summary>
    public string? Narration { get; set; }
    /// <summary>Who made the scene's picture, and its licence, for the description's credits.</summary>
    public string? Credit { get; set; }
    /// <summary>Your own recording of this scene's narration (a WAV file); used instead of the computer's voice.</summary>
    public string? NarrationFile { get; set; }
    /// <summary>This scene's speaking pace, instead of the voice's (slower for key points, a little faster for asides).</summary>
    public double? Pace { get; set; }
    /// <summary>Seconds into the scene when the voice starts.</summary>
    public double NarrationStart { get; set; } = 0.35;
    /// <summary>
    /// The chapter this scene starts ("Step 1: The products"). When any scene names one, only those start chapters;
    /// otherwise each scene's caption or title does (repeats merged).
    /// </summary>
    public string? Chapter { get; set; }
    /// <summary>A caption bar along the bottom (the step's title, say); null for none.</summary>
    public string? Caption { get; set; }
    /// <summary>
    /// Where the figures or the picture come from ("National survey of homes, 2024"): a line of small print at the
    /// bottom of the scene, shown as "Source: …", with room kept for it under drawn content.
    /// </summary>
    public string? Source { get; set; }
    /// <summary>Where this scene's narration captions sit, instead of the canvas's choice.</summary>
    public CaptionPlace? CaptionPlace { get; set; }
    /// <summary>Who speaks this scene's narration: one of the video's "speakers".</summary>
    public string? Speaker { get; set; }
    /// <summary>
    /// What is on the screen, for viewers who cannot see it: spoken in a pause after the narration on the video's
    /// audio-description sound track (the scene waits long enough for it).
    /// </summary>
    public string? Description { get; set; }
    /// <summary>The narration in each of the video's other "languages", by language code: {"fr": "Cliquez sur…"}.</summary>
    public Dictionary<string, string>? Translations { get; set; }
    /// <summary>
    /// A J-cut: seconds this scene's voice starts before its picture, heard over the end of the scene before (which
    /// stays on screen long enough for it).
    /// </summary>
    public double? VoiceEarly { get; set; }
    /// <summary>An L-cut: seconds this scene's voice carries on over the next scene's picture (whose own voice waits for it).</summary>
    public double? VoiceCarry { get; set; }
    /// <summary>The picture jumps closer on a cut (see <see cref="Video.PunchIn"/>).</summary>
    public PunchIn? PunchIn { get; set; }
    /// <summary>Moments where the picture stops while a call-out explains, then plays on (the scene lasts longer by each).</summary>
    public List<FreezeFrame> Freezes { get; set; } = new();
    /// <summary>Stretches of the action played faster, easing in and out (the scene is shorter by the time saved).</summary>
    public List<SpeedUp> SpeedUps { get; set; } = new();
    /// <summary>The scene's shortest length; it grows to fit its narration.</summary>
    public double Seconds { get; set; } = 4;
    /// <summary>The scene's number in the composition as written (1 = first), kept when a cold open or recap moves it: your recording scene-NN and thumbnails find it by this.</summary>
    [JsonIgnore] public int? Number { get; set; }
    /// <summary>The scene's place among those of its own file (1 = first), kept when scenes of other files ("use") stand between them; 0 for one of these. Null when there are none.</summary>
    [JsonIgnore] public int? InFile { get; set; }
    /// <summary>Where the scene's action starts (seconds): a cold open or teaser shows a scene from its best moment.</summary>
    [JsonIgnore] public double? ActionFrom { get; set; }
    /// <summary>The scene ends here whatever else it holds (a cold open's or teaser's clip).</summary>
    [JsonIgnore] public double? CutAt { get; set; }
    /// <summary>A copy of a scene shown without its words: your recording is not used for it.</summary>
    [JsonIgnore] public bool NoRecording { get; set; }
    /// <summary>A small tag in the corner while the scene shows ("Coming up", a teaser's chapter).</summary>
    [JsonIgnore] public string? Label { get; set; }
    /// <summary>How this scene appears after the one before.</summary>
    public TransitionKind Transition { get; set; } = TransitionKind.Fade;
    public List<Zoom> Zooms { get; set; } = new();
    public List<Overlay> Overlays { get; set; } = new();
    /// <summary>Sound effects placed by hand: each at its own time in the scene, with its own volume and, if wished, its own place left or right.</summary>
    public List<SceneSound> Sounds { get; set; } = new();
    /// <summary>
    /// This scene's music instead of the video's own: a style ("calm", "bright", "upbeat", "focused"), or "none" for
    /// quiet (a quiz, say). Null keeps the video's own music. Neighbouring scenes with the same choice share one piece,
    /// and each change fades across over "music.crossfade".
    /// </summary>
    public string? Music { get; set; }
    /// <summary>This scene's colour and finish instead of the video's own.</summary>
    public LookLayer? Look { get; set; }
    /// <summary>Fixes for this scene's screenshot or picture instead of the video's own.</summary>
    public PictureFix? Fix { get; set; }
}

/// <summary>A sound effect placed by hand in a scene.</summary>
public sealed class SceneSound
{
    /// <summary>One of the sounds made on this computer: click, pop, whoosh, swish, riser, hit, ding, chime, tick, tock, glitch, page.</summary>
    public string? Effect { get; set; }
    /// <summary>Your own sound file (WAV, M4A or MP3) instead of an effect.</summary>
    public string? File { get; set; }
    /// <summary>Seconds into the scene when it starts (a riser peaks 1.5 s after it starts).</summary>
    public double At { get; set; }
    /// <summary>How loud, from 0 (silent) through 1 (its normal level, well under the voice) to 2.</summary>
    public double Volume { get; set; } = 1;
    /// <summary>Where it is heard, from -1 (left) to 1 (right); 0 is the middle. Any pan makes the sound track stereo.</summary>
    public double? Pan { get; set; }
    /// <summary>Who made the sound, for the description's credits.</summary>
    public string? Credit { get; set; }
}

/// <summary>The camera moves in on a region (or the click) from <see cref="Start"/>, holds, and moves back out at <see cref="End"/>.</summary>
public sealed class Zoom
{
    /// <summary>When the camera starts moving in. Earlier than minus <see cref="Ease"/> (say -2), it is already in on the
    /// first frame: a close-up carried on from the scene before, with no move and no flash of the whole screen.</summary>
    public double Start { get; set; }
    /// <summary>When the camera starts moving back out; null to stay in until the scene ends.</summary>
    public double? End { get; set; }
    public ZoomTarget Target { get; set; } = ZoomTarget.Region;
    public double? X { get; set; }
    public double? Y { get; set; }
    public double? Width { get; set; }
    public double? Height { get; set; }
    /// <summary>How close the camera goes when zooming to the click (2 = twice as large).</summary>
    public double Scale { get; set; } = 1.8;
    /// <summary>Seconds the camera takes to move in or out.</summary>
    public double Ease { get; set; } = 0.6;
}

/// <summary>A timed layer over the scene. Positions are screenshot pixels and follow the camera.</summary>
public sealed class Overlay
{
    public OverlayType Type { get; set; }
    /// <summary>Arrow, box, highlight, text, callout and draw: drawn and written by hand with this: "pen", "chalk", "brush" or "crayon".</summary>
    public string? Write { get; set; }
    public double Start { get; set; }
    /// <summary>When it disappears; null for the end of the scene.</summary>
    public double? End { get; set; }
    public double? X { get; set; }
    public double? Y { get; set; }
    public double? Width { get; set; }
    public double? Height { get; set; }
    /// <summary>The arrow's point (x, y is its tail); the pointer's destination; where a magnifier's glass is (over the place itself when left out).</summary>
    public double? ToX { get; set; }
    public double? ToY { get; set; }
    /// <summary>
    /// The words of a text or callout overlay; the keys of a keys overlay, as "Ctrl+Shift+S", or a sequence of groups
    /// as "Ctrl+K, Ctrl+C" (or "Ctrl+K then Ctrl+C").
    /// </summary>
    public string? Text { get; set; }
    /// <summary>When it starts, as seconds or a word of the narration ({ "word": "save" }): it sets "start".</summary>
    public Moment? At { get; set; }
    /// <summary>Keys: the command's name, shown under the keys ("Comment selection").</summary>
    public string? Command { get; set; }
    /// <summary>
    /// Keys: where they are pressed, so that a known shortcut's name comes under the keys by itself: browser, code-editor,
    /// ide, files, terminal, writing, tables, slides or any, or the program's file name as the task manager shows it.
    /// </summary>
    public string? Program { get; set; }
    /// <summary>Keys: "light" caps (the usual) or "dark" ones.</summary>
    public string? Theme { get; set; }
    /// <summary>
    /// The picture of an "image" overlay (PNG or JPEG). Image overlays are placed in shares of the frame: x and y
    /// are its centre (0.5, 0.5 is the middle) and width its width (0.2 = a fifth of the frame); it pops in and floats gently.
    /// Draw: the finished drawing. Pointer: the screen after the click.
    /// </summary>
    public string? Image { get; set; }
    /// <summary>
    /// Where a text overlay sits when it has no x, y; where a countdown sits (at the top or bottom, the right); where a
    /// keys overlay sits (top-right, the usual; bottom-right; bottom, above the captions; center; or pointer, beside it).
    /// </summary>
    public TextPlace Place { get; set; } = TextPlace.Top;
    /// <summary>Countdown: the thinking time in seconds. It starts at "start", or just after the words when start is 0, and the scene waits for it.</summary>
    public double? Seconds { get; set; }
    /// <summary>Who made an image overlay's picture, for the description's credits.</summary>
    public string? Credit { get; set; }
    /// <summary>Defaults to the brand's accent colour.</summary>
    public string? Color { get; set; }
    /// <summary>
    /// Draw: the way the pen goes, in screenshot pixels: [x, y] pairs, or [x, y, seconds] to keep the rhythm it was
    /// drawn with (a recording's drags have it). Cover and blur: where its corner is at each moment, [x, y, seconds of the scene], so that it goes
    /// with what it hides.
    /// </summary>
    public List<double[]>? Points { get; set; }
    /// <summary>Draw: a smooth curve through the points (a few points make a round shape) instead of straight lines.</summary>
    public bool Smooth { get; set; }
    /// <summary>
    /// Draw: the step whose screenshot shows the finished drawing (usually the next step); or give <see cref="Image"/>.
    /// Pointer: the step whose screenshot shows the screen after the click (usually the next step).
    /// </summary>
    public int? Step { get; set; }
    /// <summary>Draw: how the drawing appears (default "stroke" with a finished picture, "ink" without one).</summary>
    public RevealKind? Reveal { get; set; }
    /// <summary>
    /// Draw: the brush's width in screenshot pixels: how wide a path the finished picture shows through, or the ink's width.
    /// Magnifier: how much larger it shows the place (2 when left out).
    /// </summary>
    public double? Size { get; set; }
    /// <summary>Pointer and draw: the pointer's look from this overlay on.</summary>
    public CursorShape? Cursor { get; set; }
    /// <summary>
    /// Movements to other places, sizes, turns or strengths, in the overlay's own units: a box that moves and reshapes
    /// from one place to the next, a label that follows a curve.
    /// </summary>
    public List<ElementMove>? Moves { get; set; }

    /// <summary>The overlay with its corner at another place.</summary>
    internal Overlay Placed(double x, double y)
    {
        var o = (Overlay)MemberwiseClone();
        (o.X, o.Y) = (x, y);
        return o;
    }

    /// <summary>The overlay with the places and sizes of <paramref name="s"/>.</summary>
    internal Overlay Placed(MotionState s)
    {
        var o = (Overlay)MemberwiseClone();
        if (X is { } x) { o.X = s.X; if (ToX is { } tx) o.ToX = tx + s.X - x; }
        if (Y is { } y) { o.Y = s.Y; if (ToY is { } ty) o.ToY = ty + s.Y - y; }
        if (Width is not null) o.Width = Math.Max(1e-6, s.Width);
        if (Height is not null) o.Height = Math.Max(1e-6, s.Height);
        if (s.Colour is { } c) o.Color = string.Create(CultureInfo.InvariantCulture, $"#{(byte)Math.Round(c.A):X2}{(byte)Math.Round(c.R):X2}{(byte)Math.Round(c.G):X2}{(byte)Math.Round(c.B):X2}");
        return o;
    }

    /// <summary>
    /// Pointer: click when it arrives (a press, a ripple and a click sound). With a <see cref="Step"/> or
    /// <see cref="Image"/>, the screen changes to that picture as the button comes up, as a program answers a click.
    /// </summary>
    public PointerClick? Click { get; set; }
}

/// <summary>A line of a maths scene: its formula, when it appears, and a note beside it (the step's reason).</summary>
public sealed class MathLine
{
    public string Tex { get; set; } = "";
    public Moment? At { get; set; }
    public string? Note { get; set; }
    /// <summary>The line in words, for those who cannot see it, when the usual words are not yours.</summary>
    public string? Say { get; set; }
}

/// <summary>A named part of a maths scene's formulae: hidden until "show", lit from "mark" to "markEnd", or circled.</summary>
/// <summary>Maths scenes: a duster wipes the board at a moment: the listed lines (1, 2…), or all the working so far.</summary>
public sealed class BoardWipe
{
    public Moment? At { get; set; }
    public List<int>? Lines { get; set; }
}

public sealed class MathPart
{
    public string Name { get; set; } = "";
    public Moment? Show { get; set; }
    public Moment? Mark { get; set; }
    public Moment? MarkEnd { get; set; }
    /// <summary>Circle the part as the pen would, instead of lighting it.</summary>
    public bool Circle { get; set; }
}

/// <summary>A box in a diagram: positioned by its centre as shares of the frame (0.5, 0.5 is the middle).</summary>
public sealed class DiagramNode
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public NodeKind Kind { get; set; } = NodeKind.Class;
    /// <summary>Members or notes, one per line ("+ Execute(): void"), in one compartment.</summary>
    public List<string> Lines { get; set; } = new();
    /// <summary>UML attribute compartment ("- name: string"). With attributes or operations, the box has UML's three compartments.</summary>
    public List<string>? Attributes { get; set; }
    /// <summary>UML operation compartment ("+ CreateHerbivore(): Herbivore"); one ending in "{abstract}" is drawn in italics.</summary>
    public List<string>? Operations { get; set; }
    /// <summary>Where the box's centre is, as shares of the frame; with neither x nor y, it is laid out for you (one alone means the middle for the other).</summary>
    public double? X { get; set; }
    public double? Y { get; set; }
    /// <summary>Seconds into the scene when the box appears.</summary>
    public double Appear { get; set; }
    /// <summary>When the box is drawn: seconds, or the word that marks it ({ "word": "payment" }); wins over "appear".</summary>
    public Moment? At { get; set; }
    public string? Color { get; set; }
    /// <summary>The swim lane the box is in (a flow diagram): boxes of one lane share a column, its name at the top.</summary>
    public string? Lane { get; set; }
    /// <summary>
    /// A line picture drawn above the name, for architecture diagrams: user, browser, phone, server, service, function,
    /// database, queue, cache, storage, cloud, balancer or gateway.
    /// </summary>
    public string? Icon { get; set; }
    /// <summary>
    /// The zone or package the box is in, as a path from the outside in: "Cloud", or "Cloud/Private network" for a zone
    /// inside a zone. Each part is shown as the title of a dashed group drawn round its boxes.
    /// </summary>
    public string? Zone { get; set; }
    /// <summary>A small picture (PNG) shown beside the name, so viewers recognise the idea at a glance.</summary>
    public string? Image { get; set; }
    /// <summary>
    /// Moments to draw the eye, timed to the words: from "start" the box glows (no "text"), or the members containing
    /// "text" are marked, until "end" if given.
    /// </summary>
    public List<NodeHighlight> Highlights { get; set; } = new();
}

public sealed class NodeHighlight
{
    public double Start { get; set; }
    public double? End { get; set; }
    /// <summary>Mark only the members (lines) that contain this text; without it, the whole box glows.</summary>
    public string? Text { get; set; }
}

/// <summary>An arrow between two diagram boxes, drawn in its relationship's notation.</summary>
public sealed class DiagramEdge
{
    public string From { get; set; } = "";
    public string To { get; set; } = "";
    public EdgeStyle Style { get; set; } = EdgeStyle.Uses;
    /// <summary>The relationship's name; "creates" arrows are labelled «create» when they have none.</summary>
    public string? Label { get; set; }
    /// <summary>Multiplicity at the source and target ends ("1", "0..1", "*").</summary>
    public string? FromMultiplicity { get; set; }
    public string? ToMultiplicity { get; set; }
    public double Appear { get; set; }
    /// <summary>When the arrow is drawn: seconds, or the word that marks it; wins over "appear".</summary>
    public Moment? At { get; set; }
}

/// <summary>"#RGB", "#RRGGBB" or "#AARRGGBB" colours.</summary>
public static class Colour
{
    public static (byte A, byte R, byte G, byte B)? Parse(string? value)
    {
        var v = value?.Trim().TrimStart('#');
        if (v is null || v.Any(c => !Uri.IsHexDigit(c))) return null;
        if (v.Length == 3) v = string.Concat(v.Select(c => new string(c, 2)));
        if (v.Length == 6) v = "FF" + v;
        if (v.Length != 8) return null;
        byte At(int i) => byte.Parse(v.AsSpan(i, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return (At(0), At(2), At(4), At(6));
    }
}

/// <summary>When each scene starts and how long it lasts, once the narration lengths are known.</summary>
public sealed partial class CompositionTimeline
{
    public const double TransitionSeconds = 0.5;
    /// <summary>The shortest duster transition: time for a few sweeps across the board.</summary>
    public const double DusterSeconds = 1.4;
    /// <summary>How long a duster takes to wipe lines of a maths scene.</summary>
    public const double WipeSeconds = 1.6;

    /// <summary>How long the change into <paramref name="scene"/> takes: a duster takes longer than the video's other transitions.</summary>
    public double TransitionLength(int scene)
    {
        double asked = Composition.Scenes[scene].TransitionSeconds ?? SceneChanges.Usual(Composition.TransitionInto(scene), Composition.Canvas.TransitionSeconds);
        return Composition.TransitionInto(scene) == TransitionKind.Duster ? Math.Max(DusterSeconds, asked) : asked;
    }
    /// <summary>The shortest end screen: video sites show end-screen links over the last 5 to 20 seconds.</summary>
    public const double EndScreenSeconds = 8;

    /// <param name="screenSize">The size of a scene's screenshot or image (scene index), when known: the pointer's pace and whether it carries on from scene to scene depend on it.</param>
    /// <param name="voiced">Where the voice is heard in each scene's narration (seconds from its start; see <see cref="SpeechTiming.Voiced"/>), when known: captions then follow the voice word by word.</param>
    /// <param name="extra">Speech heard on the other sound tracks (other languages, audio description), which scenes wait for too.</param>
    /// <param name="musicBeat">Where the beats of the video's own recorded music fall, for cuts on the beat.</param>
    public CompositionTimeline(VideoComposition composition, IReadOnlyDictionary<int, double>? narrationSeconds = null,
        Func<int, (int Width, int Height)?>? screenSize = null, IReadOnlyDictionary<int, IReadOnlyList<(double Start, double End)>>? voiced = null,
        ExtraSpeech? extra = null, (double Origin, double Seconds)? musicBeat = null)
    {
        Composition = composition;
        Extra = extra ?? new ExtraSpeech();
        NarrationSeconds = narrationSeconds ?? new Dictionary<int, double>();
        _voiced = voiced;
        _screenSize = screenSize;
        Hands = HandTrack.Build(composition, screenSize);
        var clocks = composition.Scenes.Select(SceneClock.For).ToList();
        Clocks = clocks;
        var starts = new List<double>();
        var lengths = new List<double>();
        var voices = new double[composition.Scenes.Count];
        var lessons = new LessonSchedule?[composition.Scenes.Count];
        var elements = new ElementPlan?[composition.Scenes.Count];
        _heard = new HeardWords[composition.Scenes.Count];
        _right = new double?[composition.Scenes.Count];
        _hits = new IReadOnlyList<(double, double)>?[composition.Scenes.Count];
        _beats = new (double, double)?[composition.Scenes.Count];
        double t = 0, carried = 0;
        int fps = Fps;
        // Cuts on the beat: the music playing in each scene, and where its piece began (a scene's own style starts
        // its piece where the run of scenes sharing it starts; the video's own music starts with the video).
        string? playing = null;
        double pieceStart = 0;
        bool Speaks(int i) => narrationSeconds?.ContainsKey(i) == true && !string.IsNullOrWhiteSpace(composition.Scenes[i].Narration);
        _footage = composition.Scenes.Select(s => Footages.Of(composition, s)).ToArray();
        for (int i = 0; i < composition.Scenes.Count; i++)
        {
            var s = composition.Scenes[i];
            var clock = clocks[i];
            // Times of the action (overlays, zooms, the hand) as the viewer sees them, once frozen or sped up.
            double Seen(double action) => clock?.Seen(action) ?? action;
            double pause = s.PauseAfter ?? composition.Voice.Pause;
            // Where the voice starts: before the picture for a J-cut, and never before the voice carried over from the
            // scene before (an L-cut) has finished and paused.
            double voice = i > 0 && s.VoiceEarly is > 0 and var early && Speaks(i) ? -early : s.NarrationStart;
            if (carried > 0) voice = Math.Max(voice, carried);
            // The voice recorded with a screen stays in step with its picture, and lasts as long as it does.
            var shown = _footage[i];
            bool recorded = shown is not null && Footages.Speaks(composition, i);
            if (recorded) voice = 0;
            voices[i] = voice;
            double nextEarly = i + 1 < composition.Scenes.Count && composition.Scenes[i + 1].VoiceEarly is > 0 and var e1 && Speaks(i + 1) ? e1 : 0;
            double carry = i + 1 < composition.Scenes.Count && s.VoiceCarry is > 0 and var c1 ? c1 : 0;
            double length = shown is not null ? Seen(shown.Seconds) + shown.Hold : s.Seconds, said = 0;
            if (!recorded && narrationSeconds?.TryGetValue(i, out var spoken) == true) said = spoken;
            // The narration in another language may take longer to say.
            if (Extra.Longest?.TryGetValue(i, out var other) == true) said = Math.Max(said, other);
            if (said > 0)
            {
                // An L-cut changes the picture while the voice carries on; a J-cut on the next scene keeps this
                // picture on while the next voice begins; otherwise the scene lasts until its voice ends, then pauses.
                length = Math.Max(length, carry > 0 ? voice + said - carry : voice + said + pause + nextEarly);
            }
            // A scene with nothing to say still waits for the next voice when it starts early (a J-cut).
            else length = Math.Max(length, nextEarly);
            // A description is said after the narration.
            if (Extra.Described?.TryGetValue(i, out var described) == true)
                length = Math.Max(length, DescriptionAt(voice, i, narrationSeconds) + described + pause);
            // Thinking time after the question: the countdown runs after the words, then the scene's pause.
            if (s.Countdown is > 0 and var count)
                length = Math.Max(length, CountdownAt(voice, i, narrationSeconds) + count + pause);
            // Countdowns placed as overlays (on code, a picture, any scene): from their start, or just after the words.
            foreach (var o in s.Overlays)
                if (o.Type == OverlayType.Countdown && o.Seconds is > 0 and var thinking)
                    length = Math.Max(length, (o.Start > 0 ? Seen(o.Start) : CountdownAt(voice, i, narrationSeconds)) + thinking + pause);
            // A question with choices, or a gap in code: the answer shows after the thinking time and stays a moment.
            if (s.Choices is { Count: > 0 } || s.Gap is not null)
                length = Math.Max(length, CountdownAt(voice, i, narrationSeconds) + ThinkingSeconds(s) + 2.5 + pause);
            double told = length;
            // Terminal, memory and code-change scenes: each step with its sentence; the scene waits for the last of it.
            // The words are heard on the viewer's clock; the steps run on the action's (a freeze holds them back too).
            double Act(double seen) => clock?.Action(seen) ?? seen;
            var heard = new HeardWords(narrationSeconds?.TryGetValue(i, out var narrated) == true && !string.IsNullOrWhiteSpace(s.Narration)
                ? SpeechTiming.Words(s.Narration!, narrated, voiced?.GetValueOrDefault(i), s.WordTimes).Select(w => w with { Start = Act(w.Start + voice), End = Act(w.End + voice) })
                : Enumerable.Empty<TimedWord>());
            string style = s.Music is { } sceneMusic && !string.IsNullOrWhiteSpace(sceneMusic) ? (MusicLayer.IsNone(sceneMusic) ? "none" : sceneMusic.Trim().ToLowerInvariant()) : "";
            if (BeatOf(composition, style, i == 0 || style != playing ? t : pieceStart, musicBeat) is var (beatOrigin, beatSeconds)) _beats[i] = heard.Beat = (beatOrigin - t, beatSeconds);
            // Markers first: other moments may be set from them (a marker from one listed before it, too).
            foreach (var m in s.Markers ?? new())
                if (LessonSchedule.Time(m.At, heard) is { } markedAt) heard.Markers[m.Name.Trim()] = markedAt;
            _heard[i] = heard;
            // An overlay given a moment starts then; shortcuts are pressed in full before the scene ends.
            bool handMoved = false;
            foreach (var o in s.Overlays)
                if (o.At is not null && LessonSchedule.Time(o.At, heard) is { } when && Math.Max(0, when) is var start && start != o.Start)
                {
                    o.Start = start;
                    handMoved |= o.Type is OverlayType.Pointer or OverlayType.Draw;
                }
            // The hand was planned before the words were timed: plan it again so it moves on the words it was given.
            if (handMoved) Hands = HandTrack.Build(composition, screenSize);
            foreach (var o in s.Overlays.Where(o => o.Type == OverlayType.Keys))
                length = Math.Max(length, Seen(KeyStrokes.Done(o.Text, o.Start)) + 0.8);
            var (canvasWidth, canvasHeight) = composition.Size;
            var lesson = LessonSchedule.For(s, heard, Act(voice), i > 0 ? composition.Scenes[i - 1] : null, canvasWidth / (double)canvasHeight, composition.NumbersShown());
            lessons[i] = lesson;
            if (lesson is not null) length = Math.Max(length, Seen(lesson.End) + 1.2);
            elements[i] = Video.Elements.Plan(s, heard, canvasWidth / (double)canvasHeight, composition.Canvas.Ease, _right[i] = RanRight(s, lesson, heard, length), composition.Canvas.Fps);
            if (elements[i] is { } drawn) length = Math.Max(length, Seen(drawn.End) + 0.4);
            foreach (var o in s.Overlays)
                if (o.Moves is { Count: > 0 })
                {
                    var moved = Video.Elements.OverlayMotion(o, heard);
                    _overlayMoves[o] = moved;
                    length = Math.Max(length, Seen(moved.End) + 0.4);
                }
            _hits[i] = HitStops.Plan(s, heard, clock);
            // Overlays and zooms that end later keep the scene going too.
            foreach (var o in s.Overlays) if (o.End is { } e) length = Math.Max(length, Seen(e));
            foreach (var z in s.Zooms) if (z.End is { } e) length = Math.Max(length, Seen(e + z.Ease));
            if (s.Reveal && s.TypingSeconds is { } typing) length = Math.Max(length, Seen(0.3 + typing) + 1);
            foreach (var n in s.Nodes) length = Math.Max(length, Seen(n.Appear) + 1.2);
            foreach (var d in s.Edges) length = Math.Max(length, Seen(d.Appear) + 1.2);
            foreach (var p in s.Points) if (p.Start is { } at) length = Math.Max(length, Seen(at) + 1.5);
            // The hand finishes its moves, clicks and drawings, with a moment to see the result.
            if (Hands[i] is { } hand) length = Math.Max(length, Seen(hand.Busy) + (hand.Strokes.Count > 0 ? 1.2 : 0.6));
            // Each freeze plays out whole, with a moment after it.
            if (clock is not null) foreach (var f in clock.Freezes) length = Math.Max(length, Seen(f.At) + f.Seconds + 0.4);
            if (s.TimeCurve is { Count: > 1 } played) length = Math.Max(length, played[^1][0] + 0.3);
            if (s.Kind == SceneKind.Card && s.Layout == CardLayout.EndScreen) length = Math.Max(length, EndScreenSeconds);
            // A recorded screen is as long as its stretch, whatever is laid over it: the next scene may go on from there.
            if (shown is not null) length = told;
            // A clip of a scene (a cold open, a teaser) ends where it is cut.
            if (s.CutAt is > 0 and var cutAt) length = Math.Min(length, cutAt);
            string choice = s.Music is { } own && !string.IsNullOrWhiteSpace(own) ? (MusicLayer.IsNone(own) ? "none" : own.Trim().ToLowerInvariant()) : "";
            if (i == 0 || choice != playing) { playing = choice; pieceStart = t; }
            // The next scene begins with a frame of its own. (Not where it goes on with the same recording: its sound
            // may not wait, not even for part of a frame.) On the beat, that is the frame nearest to it.
            bool goesOn = Footages.GoesOn(composition, i);
            if (composition.Canvas.CutsOnBeat && i + 1 < composition.Scenes.Count && BeatOf(composition, choice, pieceStart, musicBeat) is var (origin, beat))
            {
                double least = length, on = Beats.Next(t + length, origin, beat);
                length = goesOn ? on - t : Exact(Math.Max(NextFrame(t + least, fps), Math.Round(on * fps) / fps) - t, fps);
            }
            else if (!goesOn) length = Exact(NextFrame(t + length, fps) - t, fps);
            // The voice still to come after the picture changes, and its pause: the next voice waits for both. A
            // clip's voice stops at its cut; a voice carried over a scene with nothing to say carries on into the next.
            carried = said > 0 ? (s.CutAt is null ? Math.Max(0, voice + said + pause - length) : 0) : Math.Max(0, carried - length);
            starts.Add(t);
            lengths.Add(length);
            t = Exact(t + length, fps);
        }
        _voices = voices;
        _lessons = lessons;
        _elements = elements;
        Starts = starts;
        Lengths = lengths;
        Duration = t;
        FrameCount = (int)Math.Ceiling(Duration * composition.Canvas.Fps - 1e-6);
    }

    public VideoComposition Composition { get; }
    /// <summary>The pointer and the drawings of each screen scene (null for scenes without them).</summary>
    public IReadOnlyList<HandTrack?> Hands { get; private set; }
    /// <summary>
    /// When the mouse is heard (seconds into the scene): each ripple, and each press of the hand (clicks and the
    /// start of each drawing).
    /// </summary>
    public IEnumerable<double> ClickTimes(int scene) =>
        Composition.Scenes[scene].Overlays.Where(o => o.Type == OverlayType.Ripple).Select(o => o.Start)
            .Concat(Hands[scene] is { Visible: true } hand ? hand.Presses : Enumerable.Empty<double>());
    public IReadOnlyList<double> Starts { get; }
    public IReadOnlyList<double> Lengths { get; }
    public double Duration { get; }
    public int FrameCount { get; }
    /// <summary>How long each scene's narration lasts (by scene index), when known.</summary>
    public IReadOnlyDictionary<int, double> NarrationSeconds { get; }

    /// <summary>Speech heard on the other sound tracks, which the scenes were made long enough for.</summary>
    public ExtraSpeech Extra { get; }

    /// <summary>When a scene's description is said on the audio-description track (seconds into the scene): just after its narration.</summary>
    public double DescriptionStart(int scene) => DescriptionAt(_voices[scene], scene, NarrationSeconds);

    /// <summary>The beat grid of the music in a scene: its own style's from where its piece began; the video's own from the start.</summary>
    private static (double Origin, double Seconds)? BeatOf(VideoComposition c, string choice, double pieceStart, (double Origin, double Seconds)? recorded)
    {
        if (choice == "none") return null;
        if (choice.Length > 0) return Beats.OfStyle(choice) is { } own ? (pieceStart, own) : null;
        if (c.Music is not { } music) return null;
        if (music.File is { Length: > 0 }) return recorded;
        return Beats.OfStyle(music.Style) is { } beat ? (0, beat) : null;
    }

    private static double DescriptionAt(double voice, int index, IReadOnlyDictionary<int, double>? spoken) =>
        spoken?.TryGetValue(index, out var n) == true ? voice + n + 0.4 : Math.Max(0, voice);

    /// <summary>When a scene's countdown starts (seconds into the scene): just after its words end.</summary>
    public double CountdownStart(int scene) => CountdownAt(_voices[scene], scene, NarrationSeconds);

    /// <summary>The time a question, a gap or a bug gives the viewer to think: its countdown, or 4 s.</summary>
    public static double ThinkingSeconds(Scene s) => s.Countdown is > 0 and var think ? think : 4;

    /// <summary>When the answer of a question card or of a gap in code shows (seconds into the scene); null for other scenes.</summary>
    public double? RevealAt(int scene)
    {
        var s = Composition.Scenes[scene];
        return s.Choices is { Count: > 0 } || s.Gap is not null ? CountdownStart(scene) + ThinkingSeconds(s) : null;
    }

    private static double CountdownAt(double voice, int index, IReadOnlyDictionary<int, double>? spoken) =>
        spoken?.TryGetValue(index, out var n) == true ? voice + n + 0.3 : Math.Max(0, voice);

    private readonly double[] _voices;
    private readonly LessonSchedule?[] _lessons;

    /// <summary>When the parts of a terminal, memory or code-change scene happen; null for other scenes.</summary>
    public LessonSchedule? Lesson(int scene) => _lessons[scene];

    private readonly ElementPlan?[] _elements;
    private readonly IReadOnlyList<(double At, double Seconds)>?[] _hits;
    private readonly Dictionary<Overlay, Motion> _overlayMoves = new(ReferenceEqualityComparer.Instance);

    /// <summary>When a scene's elements come, move and go, and its camera's moves; null for a scene without them.</summary>
    public ElementPlan? Elements(int scene) => _elements[scene];

    private readonly double?[] _right;

    /// <summary>When a scene that celebrates does so (seconds into its action); null for others.</summary>
    public double? Celebration(int scene) => _right[scene];

    /// <summary>When the program of a scene has run right: as asked, or once the last command has printed, or the lesson's last step is done.</summary>
    private static double? RanRight(Scene s, LessonSchedule? lesson, IReadOnlyList<TimedWord> heard, double length)
    {
        if (s.Celebrate is not { Length: > 0 }) return null;
        if (s.CelebrateAt is { } asked && LessonSchedule.Time(asked, heard) is { } at) return at;
        if (lesson?.Rows.Where(r => r.Line > 0).Select(r => (double?)r.Appear).Max() is { } printed) return printed + 0.35;
        return lesson is { Steps.Count: > 0 } ? lesson.Steps[^1] + 0.6 : Math.Max(0.5, length - 2.4);
    }

    /// <summary>An overlay as it stands at <paramref name="local"/>: itself, or moved by its "moves".</summary>
    public (Overlay Overlay, MotionState? State) Moved(Overlay o, double local)
    {
        if (!_overlayMoves.TryGetValue(o, out var motion)) return (ScreenMarks.At(o, local), null);
        var s = motion.At(local);
        return (o.Placed(s), s);
    }

    /// <summary>A countdown in a scene: when it starts (seconds into the scene), how long, its words and where it sits; Card for a question card's own ring.</summary>
    public sealed record CountdownMark(double Start, double Seconds, string? Label, TextPlace Place, bool Card);

    /// <summary>The scene's countdowns: a question card's own ring, and countdowns placed as overlays.</summary>
    public IReadOnlyList<CountdownMark> Countdowns(int scene)
    {
        var s = Composition.Scenes[scene];
        var list = new List<CountdownMark>();
        if (s.Countdown is > 0 and var count) list.Add(new(CountdownStart(scene), count, s.CountdownLabel, TextPlace.BottomRight, true));
        foreach (var o in s.Overlays)
            if (o.Type == OverlayType.Countdown && o.Seconds is > 0 and var seconds)
                list.Add(new(o.Start > 0 ? SeenTime(scene, o.Start) : CountdownStart(scene), seconds, o.Text, o.Place, false));
        return list;
    }

    private readonly object _termLock = new();
    private IReadOnlyList<(KeyTerm Term, double? At)>? _terms;

    /// <summary>Each key term with when it is first said (seconds into the video), or null if it is never said.</summary>
    public IReadOnlyList<(KeyTerm Term, double? At)> TermTimes()
    {
        lock (_termLock)
        {
            if (_terms is { } known) return known;
            var list = new List<(KeyTerm, double?)>();
            foreach (var term in Composition.Terms ?? new())
            {
                double? when = null;
                for (int i = 0; i < Composition.Scenes.Count && when is null; i++)
                    if (LessonSchedule.WordTime(NarrationWords(i), term.Say is { Length: > 0 } said ? said : term.Term) is { } at) when = Starts[i] + at;
                list.Add((term, when));
            }
            return _terms = list;
        }
    }

    /// <summary>The key terms whose label shows at <paramref name="time"/>, with how long each has shown.</summary>
    public IEnumerable<(KeyTerm Term, double Since)> TermsAt(double time) =>
        TermTimes().Where(x => x.At is { } at && time >= at && time < at + KeyTerms.Seconds(x.Term)).Select(x => (x.Term, time - x.At!.Value));

    /// <summary>
    /// When a scene's voice starts, in seconds from the scene's start: below 0 for a J-cut (over the scene before),
    /// later than "narrationStart" after an L-cut from the scene before.
    /// </summary>
    public double VoiceStart(int scene) => _voices[scene];

    /// <summary>Each scene's own clock (null where the action plays as it is): freeze frames and speed-ups.</summary>
    public IReadOnlyList<SceneClock?> Clocks { get; }

    /// <summary>The number its author's file gives a scene (from 1); null for a card that ClickTrail adds, and for a scene that comes from another file.</summary>
    public int? NumberOf(int scene) => Composition.Scenes[scene].InFile is { } own ? own > 0 ? own : null
        : Composition.Scenes[scene].Number ?? (Composition.Scenes.Any(s => s.Number is not null) ? null : scene + 1);

    private readonly HeardWords[] _heard;
    /// <summary>The words heard in a scene, on the action's clock, with its markers: what its moments are set from.</summary>
    public HeardWords Heard(int scene) => _heard[scene];
    /// <summary>When a moment of a scene is, in seconds of its action; null when its word is not said there.</summary>
    public double? When(int scene, Moment? moment) => LessonSchedule.Time(moment, _heard[scene]);

    /// <summary>The time of the scene's action (overlays, zooms, the hand) at <paramref name="seen"/> seconds into the scene.</summary>
    public double ActionTime(int scene, double seen)
    {
        if (_hits[scene] is { } hits) seen = HitStops.Held(hits, seen);
        return Clocks[scene]?.Action(seen) ?? seen;
    }

    /// <summary>The beat of a scene's music, on the clock of its action: a beat in seconds into the scene, and the time from one to the next.</summary>
    public (double Origin, double Seconds)? Beat(int scene) => _beats[scene];

    private readonly (double Origin, double Seconds)?[] _beats;

    /// <summary>The short holds of a scene, in the viewer's time.</summary>
    public IReadOnlyList<(double At, double Seconds)> Hits(int scene) => _hits[scene] ?? Array.Empty<(double, double)>();

    /// <summary>When the viewer sees the scene's action at <paramref name="action"/> (seconds into the scene).</summary>
    public double SeenTime(int scene, double action) => Clocks[scene]?.Seen(action) ?? action;

    /// <summary>
    /// The countdown at <paramref name="time"/>: the scene, its whole seconds left and how far through the current
    /// second it is (0 to 1), or null when no countdown is running.
    /// </summary>
    public (int Scene, int Left, double Fraction, double Elapsed)? CountdownAt(double time)
    {
        var (scene, local) = At(time);
        foreach (var mark in Countdowns(scene))
        {
            double elapsed = local - mark.Start;
            if (elapsed < 0 || elapsed >= mark.Seconds) continue;
            return (scene, (int)Math.Ceiling(mark.Seconds - elapsed), elapsed - Math.Floor(elapsed), elapsed);
        }
        return null;
    }

    /// <summary>When a card's point appears: its own start, or in step with the narration, evenly spread over it.</summary>
    public double PointStart(int scene, int point)
    {
        var s = Composition.Scenes[scene];
        if (s.Points[point].Start is { } own) return own;
        double voice = Math.Max(0, _voices[scene]);
        double spoken = NarrationSeconds.TryGetValue(scene, out var n) ? n : Math.Max(1, Lengths[scene] - voice - 1);
        return voice + 0.4 + spoken * point / Math.Max(1, s.Points.Count);
    }

    /// <summary>The caption to show at <paramref name="time"/>: the piece of narration being spoken, or null between them.</summary>
    public string? CaptionAt(double time) => CaptionPieceAt(time)?.Text;

    /// <summary>The caption to show at <paramref name="time"/> and the scene whose voice says it (with J-cuts and L-cuts, a neighbour's).</summary>
    public (string Text, int Scene)? CaptionPieceAt(double time)
    {
        foreach (var (scene, local) in VoicesAround(time))
        {
            List<(string Text, double Start, double End)>? times;
            // Worked out once per scene: this is asked for every frame.
            lock (_captionTimes)
                if (!_captionTimes.TryGetValue(scene, out times)) _captionTimes[scene] = times = CaptionTimes(scene);
            foreach (var (text, start, end) in times)
                if (local >= start && local < end) return (text, scene);
        }
        return null;
    }

    /// <summary>
    /// The scene showing at <paramref name="time"/>, then its neighbours, each with the time into it: a voice can be
    /// heard over the scene before (a J-cut) or after (an L-cut). A neighbour's words only match when its voice
    /// really runs into this scene.
    /// </summary>
    private IEnumerable<(int Scene, double Local)> VoicesAround(double time)
    {
        var (scene, local) = At(time);
        yield return (scene, local);
        if (scene + 1 < Starts.Count) yield return (scene + 1, Exact(time - Starts[scene + 1], Fps));
        if (scene > 0) yield return (scene - 1, Exact(time - Starts[scene - 1], Fps));
    }

    private readonly Dictionary<int, List<(string Text, double Start, double End)>> _captionTimes = new();

    /// <summary>
    /// A scene's caption pieces and when each shows (seconds into the scene). With the voice's own timing, a piece shows
    /// from its first word to the next piece's first word; otherwise each gets its share of the spoken time by length.
    /// </summary>
    public List<(string Text, double Start, double End)> CaptionTimes(int scene, IReadOnlyDictionary<int, double>? narrationSeconds = null)
    {
        var s = Composition.Scenes[scene];
        if (string.IsNullOrWhiteSpace(s.Narration) || !(narrationSeconds ?? NarrationSeconds).TryGetValue(scene, out var spoken))
            return new List<(string, double, double)>();
        // The voice's own timing counts only for the narration it was measured on.
        bool timed = _voiced?.ContainsKey(scene) == true && NarrationSeconds.TryGetValue(scene, out var measured) && measured == spoken;
        return CaptionFiles.PieceTimes(s.Narration, _voices[scene], spoken, timed ? _voiced![scene] : null, timed || narrationSeconds is null ? s.WordTimes : null);
    }

    private readonly IReadOnlyDictionary<int, IReadOnlyList<(double Start, double End)>>? _voiced;
    private readonly Func<int, (int Width, int Height)?>? _screenSize;

    /// <summary>
    /// Where a sound at <paramref name="x"/> in scene <paramref name="scene"/> is heard, from −0.8 (left) to 0.8
    /// (right), never fully to one side: x in screenshot pixels, or with <paramref name="share"/> as a share of the
    /// frame. 0 (the middle) when there is no x or the screen's width is not known.
    /// </summary>
    public double PanOf(int scene, double? x, bool share = false)
    {
        if (x is not { } v) return 0;
        double fraction = share ? v : _screenSize?.Invoke(scene) is { Width: > 0 } size ? v / size.Width : double.NaN;
        return double.IsNaN(fraction) ? 0 : Math.Clamp(fraction * 2 - 1, -1, 1) * 0.8;
    }
    private readonly Dictionary<int, IReadOnlyList<TimedWord>> _words = new();
    private readonly Dictionary<int, List<CaptionChunk>> _chunks = new();

    /// <summary>
    /// The written words of a scene's narration with when each is said (seconds into the scene), following the voice
    /// when its timing is known. Empty when the scene says nothing.
    /// </summary>
    public IReadOnlyList<TimedWord> NarrationWords(int scene)
    {
        lock (_words)
        {
            if (_words.TryGetValue(scene, out var known)) return known;
            var s = Composition.Scenes[scene];
            IReadOnlyList<TimedWord> words = Array.Empty<TimedWord>();
            if (!string.IsNullOrWhiteSpace(s.Narration) && NarrationSeconds.TryGetValue(scene, out var spoken))
                words = SpeechTiming.Words(s.Narration, spoken, _voiced?.GetValueOrDefault(scene), s.WordTimes)
                    .Select(w => w with { Start = w.Start + _voices[scene], End = w.End + _voices[scene] }).ToList();
            return _words[scene] = words;
        }
    }

    /// <summary>
    /// The words captions show at <paramref name="time"/> (a few at a time, broken where the sentence breaks) and which
    /// of them is being said (−1 before the first), or null between them.
    /// </summary>
    public (IReadOnlyList<TimedWord> Words, int Spoken, double SpokenFor)? CaptionWordsAt(double time) =>
        CaptionWordsAndSceneAt(time) is { } w ? (w.Words, w.Spoken, w.SpokenFor) : null;

    /// <summary>As <see cref="CaptionWordsAt"/>, with the scene whose voice says them (with J-cuts and L-cuts, a neighbour's).</summary>
    public (IReadOnlyList<TimedWord> Words, int Spoken, double SpokenFor, int Scene)? CaptionWordsAndSceneAt(double time)
    {
        foreach (var (scene, local) in VoicesAround(time))
        {
            List<CaptionChunk> chunks;
            lock (_chunks)
            {
                if (!_chunks.TryGetValue(scene, out chunks!)) _chunks[scene] = chunks = Chunks(NarrationWords(scene));
            }
            foreach (var c in chunks)
            {
                if (local < c.Show || local >= c.Hide) continue;
                int spoken = -1;
                for (int i = 0; i < c.Words.Count; i++) if (local >= c.Words[i].Start) spoken = i;
                return (c.Words, spoken, spoken < 0 ? 0 : local - c.Words[spoken].Start, scene);
            }
        }
        return null;
    }

    private sealed record CaptionChunk(IReadOnlyList<TimedWord> Words, double Show, double Hide);

    /// <summary>Small words a caption line should not end on ("from one corner to the" reads as unfinished).</summary>
    private static readonly HashSet<string> LeadingWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "a", "an", "the", "to", "of", "in", "on", "at", "for", "and", "or", "but", "with", "from", "by", "into", "onto", "your", "my", "its", "our", "their", "this", "that",
    };

    /// <summary>
    /// Groups words into short caption lines: at most seven words or about 38 letters, ending where a sentence or
    /// clause does, and not on a small word that leads into the next ("the", "to"): that goes on with the next line.
    /// </summary>
    private static List<CaptionChunk> Chunks(IReadOnlyList<TimedWord> words)
    {
        var groups = new List<List<TimedWord>>();
        var current = new List<TimedWord>();
        foreach (var w in words)
        {
            int letters = current.Sum(x => x.Text.Length + 1);
            if (current.Count > 0 && (current.Count >= 7 || letters + w.Text.Length > 38))
            {
                var carried = new List<TimedWord>();
                while (current.Count > 2 && LeadingWords.Contains(current[^1].Text))
                {
                    carried.Insert(0, current[^1]);
                    current.RemoveAt(current.Count - 1);
                }
                groups.Add(current);
                current = carried;
            }
            current.Add(w);
            bool sentence = w.Text.EndsWith('.') || w.Text.EndsWith('?') || w.Text.EndsWith('!');
            bool clause = w.Text.EndsWith(',') || w.Text.EndsWith(';') || w.Text.EndsWith(':');
            if (sentence || clause && current.Count >= 3) { groups.Add(current); current = new(); }
        }
        if (current.Count > 0)
        {
            // A last word or two alone reads badly: it joins the line before when that stays short.
            if (current.Count <= 2 && groups.Count > 0 && groups[^1].Count + current.Count <= 8
                && !groups[^1][^1].Text.EndsWith('.') && !groups[^1][^1].Text.EndsWith('?') && !groups[^1][^1].Text.EndsWith('!'))
                groups[^1].AddRange(current);
            else groups.Add(current);
        }
        var chunks = new List<CaptionChunk>(groups.Count);
        for (int g = 0; g < groups.Count; g++)
        {
            double show = groups[g][0].Start - 0.05;
            double last = groups[g][^1].End, done = last + 0.5;
            // A line stays until the next begins (no blinking between them), but not through a long pause.
            double hide = g + 1 < groups.Count && groups[g + 1][0].Start - last <= 1.2 ? groups[g + 1][0].Start - 0.05 : done;
            chunks.Add(new CaptionChunk(groups[g], show, Math.Max(hide, last)));
        }
        return chunks;
    }

    /// <summary>The chapter showing at <paramref name="time"/> and its number (1-based) of how many.</summary>
    public (string Label, int Number, int Count)? ChapterAt(double time)
    {
        var list = ChapterList();
        for (int i = list.Count - 1; i >= 0; i--)
            if (time >= list[i].Start) return (list[i].Label, i + 1, list.Count);
        return null;
    }

    /// <summary>The scene showing at <paramref name="time"/> and the time inside it.</summary>
    public (int Scene, double Local) At(double time)
    {
        time = Math.Clamp(time, 0, Math.Max(0, Duration - 1e-9));
        // The first scene still showing: found by halving, as this is asked for every frame of long videos. Each
        // entry of the reach is the latest end of any scene up to it, so it only grows.
        var reach = _reach ??= Reach();
        int lo = 0, hi = reach.Length;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (time < reach[mid]) hi = mid; else lo = mid + 1;
        }
        if (lo < Starts.Count) return (lo, Exact(time - Starts[lo], Fps));
        return (Starts.Count - 1, Lengths.Count == 0 ? 0 : Lengths[^1]);
    }

    private double[]? _reach;

    private double[] Reach()
    {
        var reach = new double[Starts.Count];
        double latest = double.NegativeInfinity;
        // Each scene lasts until the next one begins, to the last digit: a frame belongs to exactly one of them.
        for (int i = 0; i < reach.Length; i++) reach[i] = latest = Math.Max(latest, i + 1 < reach.Length ? Starts[i + 1] : Starts[i] + Lengths[i]);
        return reach;
    }

    /// <summary>How many lines of a code scene are shown at <paramref name="local"/> (fractions: the line being typed).</summary>
    public double CodeShown(int scene, double local)
    {
        var s = Composition.Scenes[scene];
        int lines = CodeLines(s).Length;
        if (!s.Reveal || s.Before is not null) return lines;
        double span = Math.Max(0.3, s.TypingSeconds ?? Lengths[scene] * 0.6);
        return lines * Math.Clamp((local - 0.3) / span, 0, 1);
    }

    public static string[] CodeLines(Scene s) => (s.Code ?? "").Replace("\r\n", "\n").Replace("\t", "    ").Split('\n');

    /// <summary>
    /// When the keys sound while code is typed (seconds into the scene): one per visible character, at most about
    /// fourteen a second so fast typing still sounds like typing.
    /// </summary>
    /// <summary>When each key of a scene's shortcuts goes down (seconds into the scene): each is heard as a key press.</summary>
    public IReadOnlyList<double> ShortcutTimes(int scene) =>
        Composition.Scenes[scene].Overlays.Where(o => o.Type == OverlayType.Keys)
            .SelectMany(o => KeyStrokes.Plan(o.Text, o.Start)).Select(k => k.Down).OrderBy(x => x).ToList();

    public IReadOnlyList<double> KeyTimes(int scene)
    {
        var s = Composition.Scenes[scene];
        var times = new List<double>();
        if (s.TypingSound)
            foreach (var o in s.Overlays.Where(o => o.Type == OverlayType.Typing && o.End is not null && !string.IsNullOrEmpty(o.Text)))
            {
                var at = TypingTimes(o);
                double gap = -1;
                for (int c = 0; c < o.Text!.Length; c++)
                {
                    if (char.IsWhiteSpace(o.Text[c]) || at[c] - gap < 0.05) continue;
                    times.Add(at[c]);
                    gap = at[c];
                }
            }
        // Commands typed in a terminal, and the new lines of a code change.
        if (_lessons[scene] is { } lesson) times.AddRange(lesson.Keys);
        times.AddRange(CodeKeys(scene).Where(k => k.Kind == KeyKind.Letter).Select(k => k.At));
        return times;
    }

    /// <summary>
    /// Every key heard while something is typed, in order: letters, the space bar between words and Enter at the end of a
    /// line, with how fast the typing is there (the gap before the key).
    /// </summary>
    public IReadOnlyList<(double At, KeyKind Kind, double Gap)> KeyHits(int scene)
    {
        var s = Composition.Scenes[scene];
        var hits = KeyTimes(scene).Select(t => (At: t, Kind: KeyKind.Letter)).ToList();
        if (s.TypingSound)
            foreach (var o in s.Overlays.Where(o => o.Type == OverlayType.Typing && o.End is not null && !string.IsNullOrEmpty(o.Text)))
            {
                var at = TypingTimes(o);
                for (int c = 0; c < o.Text!.Length; c++)
                    if (o.Text[c] is ' ' or '\n') hits.Add((at[c], o.Text[c] == ' ' ? KeyKind.Space : KeyKind.Enter));
            }
        if (_lessons[scene] is { } lesson) hits.AddRange(lesson.OtherKeys);
        hits.AddRange(CodeKeys(scene).Where(k => k.Kind != KeyKind.Letter));
        var list = new List<(double At, KeyKind Kind, double Gap)>();
        // Two keys at once are one: Enter wins over the space bar, and the space bar over a letter.
        foreach (var (at, kind) in hits.OrderBy(h => h.At))
        {
            double gap = list.Count > 0 ? at - list[^1].At : 1;
            if (gap >= 0.045) list.Add((at, kind, gap));
            else if (kind > list[^1].Kind) list[^1] = (list[^1].At, kind, list[^1].Gap);
        }
        return list;
    }

    private IEnumerable<(double At, KeyKind Kind)> CodeKeys(int scene)
    {
        var s = Composition.Scenes[scene];
        var times = new List<(double At, KeyKind Kind)>();
        if (s.Kind != SceneKind.Code || !s.Reveal || !s.TypingSound || s.Before is not null) return times;
        var lines = CodeLines(s);
        double span = Math.Max(0.3, s.TypingSeconds ?? Lengths[scene] * 0.6);
        double last = -1;
        for (int i = 0; i < lines.Length; i++)
        for (int c = 0; c < lines[i].Length; c++)
        {
            double at = 0.3 + (i + (c + 1.0) / lines[i].Length) / lines.Length * span;
            // Between words the space bar; at the end of a line, Enter. (Spaces at its start come by themselves.)
            if (c == lines[i].Length - 1 && i < lines.Length - 1) times.Add((at + 0.06, KeyKind.Enter));
            if (char.IsWhiteSpace(lines[i][c]))
            {
                if (lines[i][..c].Any(ch => !char.IsWhiteSpace(ch)) && !char.IsWhiteSpace(lines[i][c - 1]) && at - last >= 0.07) times.Add((at, KeyKind.Space));
                continue;
            }
            if (at - last < 0.07) continue;
            times.Add((at, KeyKind.Letter));
            last = at;
        }
        return times;
    }

    /// <summary>How many letters of a typing overlay are shown at <paramref name="local"/> (all of them once it ends).</summary>
    public static int TypedLetters(Overlay o, double local)
    {
        int n = o.Text?.Length ?? 0;
        if (o.End is not { } end || local >= end) return n;
        if (local <= o.Start) return 0;
        var at = TypingTimes(o);
        int shown = 0;
        while (shown < n && at[shown] <= local) shown++;
        return shown;
    }

    /// <summary>
    /// When each letter of a typing overlay appears (seconds into the scene), the last one at its end. A person does
    /// not type evenly: letters inside a word come quickly and unevenly, a space or a symbol takes a little longer,
    /// the first key waits a moment, and now and then a longer command has a short hesitation between words. The
    /// rhythm comes from the text itself, so the same text is always typed the same way.
    /// </summary>
    public static double[] TypingTimes(Overlay o)
    {
        string text = o.Text ?? "";
        int n = text.Length;
        var at = new double[n];
        if (n == 0) return at;
        double start = o.Start, end = o.End ?? o.Start;
        uint seed = 2166136261;
        foreach (char ch in text) seed = (seed ^ ch) * 16777619;
        double Jitter(int i) { uint h = (seed ^ (uint)(i * 2654435761u)) * 2246822519u; h ^= h >> 15; return (h % 1000) / 1000.0; }
        var weight = new double[n];
        int words = 0;
        for (int i = 0; i < n; i++)
        {
            char ch = text[i], prev = i > 0 ? text[i - 1] : ' ';
            double w = 0.6 + 0.8 * Jitter(i);                                   // inside a word: quick, uneven
            if (i == 0) w += 1.2;                                               // finding the first key
            if (char.IsWhiteSpace(ch)) { w = 1.4 + 0.6 * Jitter(i); words++; }  // between words
            else if (!char.IsLetterOrDigit(ch)) w += 0.6;                       // a symbol needs a look at the keyboard
            else if (char.IsUpper(ch) && !char.IsUpper(prev)) w += 0.4;         // the Shift key
            if (char.IsWhiteSpace(prev) && words % 3 == 2 && Jitter(i + n) > 0.6 && n > 14) w += 1.8;   // a short think
            weight[i] = w;
        }
        double total = weight.Sum(), sum = 0;
        for (int i = 0; i < n; i++) { sum += weight[i]; at[i] = start + sum / total * (end - start); }
        return at;
    }

    /// <summary>
    /// How visible an overlay is at <paramref name="local"/>: fades in and out over a fifth of a second. A blur hides
    /// something private, so it never fades: it covers the scene's first frame, and the last one a transition shows.
    /// </summary>
    /// <summary>
    /// When an overlay goes (seconds into the scene): its own end, else the scene's; a shortcut goes
    /// <see cref="KeyStrokes.KeepSeconds"/> after its keys come up.
    /// </summary>
    public double OverlayEnd(int scene, Overlay o) => o.End
        ?? (o.Type == OverlayType.Keys ? Math.Min(ActionEnd(scene), KeyStrokes.Done(o.Text, o.Start) + KeyStrokes.KeepSeconds) : ActionEnd(scene));

    /// <summary>
    /// When the action of a scene is over, for what stays until then: more than the scene's length when parts of it play faster or are cut out.
    /// When the picture stands still at the end it is a little later, so that nothing leaves before the scene does.
    /// </summary>
    public double ActionEnd(int scene)
    {
        double seen = Lengths[scene], end = ActionTime(scene, seen);
        if (end <= seen) return seen;
        return end - ActionTime(scene, Math.Max(0, seen - 0.2)) < 0.15 ? end + 0.2 : end;
    }

    public double OverlayOpacity(int scene, Overlay o, double local)
    {
        double end = OverlayEnd(scene, o);
        if (local < o.Start || local > end) return 0;
        if (o.Type is OverlayType.Blur or OverlayType.Cover) return 1;
        return Math.Clamp((local - o.Start) / 0.2, 0, 1) * Math.Clamp((end - local) / 0.2, 0, 1);
    }

    /// <summary>
    /// The part of an image (width × height) the camera shows at <paramref name="local"/>: the whole image, moving in
    /// smoothly on each zoom's region and back out.
    /// </summary>
    public ViewRect Camera(int scene, double local, int width, int height, PixelPoint? click) => Camera(scene, local, width, height, click, null);

    /// <summary>
    /// The part of the screenshot in view, for a screen of the given shape (<paramref name="aspect"/>, width over
    /// height): a screen cut to a narrower shape shows the part around the scene's focus (see <see cref="Focus"/>),
    /// and zooms keep that shape. Null: the screenshot's own shape.
    /// </summary>
    public ViewRect Camera(int scene, double local, int width, int height, PixelPoint? click, double? aspect)
    {
        var full = new ViewRect(0, 0, Math.Max(1, width), Math.Max(1, height));
        var s = Composition.Scenes[scene];
        var view = aspect is { } a ? Cut(scene, local, full, a, click) : full;
        foreach (var z in s.Zooms)
        {
            if (Region(z, full, click, aspect) is not { } target) continue;
            double end = z.End ?? ActionEnd(scene) + z.Ease;
            double ease = Math.Max(0.05, z.Ease);
            double amount = local < z.Start ? 0
                : local < z.Start + ease ? VideoPlan.Ease((local - z.Start) / ease)
                : local < end ? 1
                : local < end + ease ? VideoPlan.Ease(1 - (local - end) / ease)
                : 0;
            if (amount > 0) view = amount < 1 && Composition.Canvas.CurvedMoves ? Curved(view, target, amount, full) : ViewRect.Lerp(view, target, amount);
        }
        // A punch-in: on its moment the picture jumps closer, around its point (or the scene's focus), and stays there.
        if (s.PunchIn is { Scale: > 1 } punch && local >= punch.At)
        {
            var focus = punch.X is { } px && punch.Y is { } py ? new PixelPoint((int)Math.Round(px), (int)Math.Round(py)) : Focus(scene, full, click);
            double w = view.Width / punch.Scale, h = view.Height / punch.Scale;
            view = new ViewRect(Math.Clamp(focus.X - w / 2, view.X, view.X + view.Width - w), Math.Clamp(focus.Y - h / 2, view.Y, view.Y + view.Height - h), w, h);
        }
        return view;
    }

    /// <summary>Part of the way from one view to another along a gentle curve: the middle of the way lies a little to the side.</summary>
    private static ViewRect Curved(ViewRect from, ViewRect to, double amount, ViewRect full)
    {
        var v = ViewRect.Lerp(from, to, amount);
        double dx = to.X + to.Width / 2 - from.X - from.Width / 2, dy = to.Y + to.Height / 2 - from.Y - from.Height / 2;
        double bow = 0.16 * Math.Sin(Math.PI * amount);
        // Always to the side that is higher up, as a camera on a crane goes over and not under.
        double sx = dy * bow, sy = -dx * bow;
        if (sy > 0) (sx, sy) = (-sx, -sy);
        return new ViewRect(Math.Clamp(v.X + sx, Math.Min(0, v.X), Math.Max(full.Width - v.Width, v.X)), Math.Clamp(v.Y + sy, Math.Min(0, v.Y), Math.Max(full.Height - v.Height, v.Y)), v.Width, v.Height);
    }

    /// <summary>The largest part of the image of the given shape, centred on <paramref name="focus"/> as far as the image allows.</summary>
    public static ViewRect Cropped(ViewRect full, double aspect, PixelPoint focus)
    {
        double w = full.Width, h = full.Height;
        if (w / h > aspect) w = h * aspect; else h = w / aspect;
        return Placed(full, w, h, focus.X, focus.Y);
    }

    /// <summary>A part of the image w × h, centred on (x, y) as far as the image allows.</summary>
    private static ViewRect Placed(ViewRect full, double w, double h, double x, double y) =>
        new(Math.Clamp(x - w / 2, 0, full.Width - w), Math.Clamp(y - h / 2, 0, full.Height - h), w, h);

    /// <summary>How far inside the edge of a cut screen a point of interest is kept: this share of the cut's width or height.</summary>
    public const double CutMargin = 0.1;

    /// <summary>
    /// How fast the camera moves a cut screen on to the next point of interest, on average: this share of the cut a
    /// second (eased, so about three times that at its fastest), taking 0.6 to 1.5 s. It sets off a little before the
    /// hand (<see cref="CutLead"/>), as a camera operator would, so the point is in view by the time the hand gets there.
    /// </summary>
    public const double CutSpeed = 0.4;

    /// <summary>How long before the hand sets off the camera starts to move.</summary>
    public const double CutLead = 0.25;

    /// <summary>
    /// The part of a screen cut to a narrower frame (<paramref name="aspect"/>) at <paramref name="local"/>. With one point
    /// of interest (see <see cref="Interests"/>), the cut is centred on it. When they all fit with room round them
    /// (<see cref="CutMargin"/>), the cut is centred on them all and stays still. When they do not, the cut starts round
    /// the first and, as the hand sets off for each next one, moves across just far enough to keep it inside.
    /// </summary>
    private ViewRect Cut(int scene, double local, ViewRect full, double aspect, PixelPoint? click)
    {
        var first = Cropped(full, aspect, Focus(scene, full, click));
        var points = Interests(scene, click);
        if (points.Count <= 1) return first;
        double w = first.Width, h = first.Height, mx = w * RoomRound(scene), my = h * RoomRound(scene);
        double left = points.Min(p => p.X), right = points.Max(p => p.X), top = points.Min(p => p.Y), bottom = points.Max(p => p.Y);
        if (right - left <= w - 2 * mx && bottom - top <= h - 2 * my)
            return Placed(full, w, h, (left + right) / 2, (top + bottom) / 2);

        // Too far apart for one still cut: each next point moves it only as far as it must.
        static double Keep(double at, double p, double size, double margin, double total) =>
            Math.Clamp(p < at + margin ? p - margin : p > at + size - margin ? p - size + margin : at, 0, Math.Max(0, total - size));
        var view = Placed(full, w, h, points[0].X, points[0].Y);
        var goal = view;
        foreach (var (when, x, y) in points.Skip(1))
        {
            var next = new ViewRect(Keep(goal.X, x, w, mx, full.Width), Keep(goal.Y, y, h, my, full.Height), w, h);
            double seconds = Math.Clamp(Math.Max(Math.Abs(next.X - goal.X) / w, Math.Abs(next.Y - goal.Y) / h) / CutSpeed, 0.6, 1.5);
            double at = when - CutLead;
            goal = next;
            double amount = local <= at ? 0 : local >= at + seconds ? 1 : VideoPlan.Ease((local - at) / seconds);
            if (amount > 0) view = ViewRect.Lerp(view, goal, amount);
        }
        return view;
    }

    /// <summary>
    /// What a scene shows, in screenshot pixels, each with when it starts to matter, in time order: the click; each
    /// zoom's region; each box, highlight, spotlight, typing, arrow tip and ripple; and where the hand goes (each
    /// pointer's target and each stroke's corners, from when the hand sets off), or without a hand each pointer's target.
    /// </summary>
    internal List<(double At, double X, double Y)> Interests(int scene, PixelPoint? click)
    {
        var s = Composition.Scenes[scene];
        var found = new List<(double At, double X, double Y)>();
        if (click is { } c) found.Add((0, c.X, c.Y));
        foreach (var z in s.Zooms)
            if (z.Target == ZoomTarget.Region && z.Width is > 0 && z.Height is > 0)
                found.Add((z.Start, (z.X ?? 0) + z.Width.Value / 2, (z.Y ?? 0) + z.Height.Value / 2));
        var hand = Hands.Count > scene ? Hands[scene] : null;
        bool handMoves = hand is { Visible: true };
        foreach (var o in s.Overlays)
        {
            switch (o.Type)
            {
                case OverlayType.Box or OverlayType.Highlight or OverlayType.Spotlight or OverlayType.Typing when o.X is { } x && o.Y is { } y:
                    found.Add((o.Start, x + (o.Width ?? 0) / 2, y + (o.Height ?? 0) / 2));
                    break;
                case OverlayType.Arrow when o.ToX is { } tx && o.ToY is { } ty:
                    found.Add((o.Start, tx, ty));
                    break;
                case OverlayType.Ripple when o.X is { } x && o.Y is { } y:
                    found.Add((o.Start, x, y));
                    break;
                case OverlayType.Pointer when !handMoves && (o.ToX ?? o.X) is { } px && (o.ToY ?? o.Y) is { } py:
                    found.Add((o.Start, px, py));
                    break;
            }
        }
        // The hand's goals: its pointers' targets when it moves them, and its strokes' corners in any case.
        if (hand is not null) found.AddRange(hand.Goals);
        found.AddRange(FollowedPlaces(scene));
        return found.OrderBy(p => p.At).ToList();
    }

    /// <summary>
    /// What a scene is about, in screenshot pixels: the click; else the first zoom's region; else the first box,
    /// highlight, spotlight, arrow tip, ripple, typing or the place the pointer goes; else the middle.
    /// </summary>
    public PixelPoint Focus(int scene, ViewRect full, PixelPoint? click)
    {
        if (click is { } c) return c;
        var s = Composition.Scenes[scene];
        foreach (var z in s.Zooms)
            if (z.Target == ZoomTarget.Region && z.Width is > 0 && z.Height is > 0)
                return new PixelPoint((int)Math.Round((z.X ?? 0) + z.Width.Value / 2), (int)Math.Round((z.Y ?? 0) + z.Height.Value / 2));
        if (PointerFocus(scene) is { } pressed) return pressed;
        foreach (var o in s.Overlays)
        {
            switch (o.Type)
            {
                case OverlayType.Box or OverlayType.Highlight or OverlayType.Spotlight or OverlayType.Typing when o.X is { } x && o.Y is { } y:
                    return new PixelPoint((int)Math.Round(x + (o.Width ?? 0) / 2), (int)Math.Round(y + (o.Height ?? 0) / 2));
                case OverlayType.Arrow or OverlayType.Pointer when o.ToX is { } tx && o.ToY is { } ty:
                    return new PixelPoint((int)Math.Round(tx), (int)Math.Round(ty));
                case OverlayType.Ripple or OverlayType.Pointer when o.X is { } x && o.Y is { } y:
                    return new PixelPoint((int)Math.Round(x), (int)Math.Round(y));
            }
        }
        return new PixelPoint((int)Math.Round(full.Width / 2), (int)Math.Round(full.Height / 2));
    }

    /// <summary>A zoom's region, widened to the frame's shape and kept inside the image.</summary>
    public ViewRect? Region(Zoom z, ViewRect full, PixelPoint? click) => Region(z, full, click, null);

    /// <summary>A zoom's region, widened to the screen's shape (<paramref name="shape"/>; null: the image's) and kept inside the image.</summary>
    public ViewRect? Region(Zoom z, ViewRect full, PixelPoint? click, double? shape)
    {
        double aspect = shape ?? full.Width / full.Height;
        double w, h, cx, cy;
        if (z.Target == ZoomTarget.Click)
        {
            if (click is not { } c) return null;
            h = full.Height / Math.Max(1, z.Scale);
            w = shape is null ? full.Width / Math.Max(1, z.Scale) : h * aspect;
            (cx, cy) = (c.X, c.Y);
        }
        else
        {
            if (z.Width is not > 0 || z.Height is not > 0) return null;
            (w, h) = (z.Width.Value, z.Height.Value);
            (cx, cy) = ((z.X ?? 0) + w / 2, (z.Y ?? 0) + h / 2);
            // Keep the image's shape so nothing is stretched: grow the short side.
            if (w / h < aspect) w = h * aspect; else h = w / aspect;
        }
        if (shape is null)
        {
            w = Math.Min(w, full.Width);
            h = Math.Min(h, full.Height);
        }
        else
        {
            // Smaller, keeping the shape, when the region in that shape is larger than the image.
            double k = Math.Min(1, Math.Min(full.Width / w, full.Height / h));
            (w, h) = (w * k, h * k);
        }
        return new ViewRect(Math.Clamp(cx - w / 2, 0, full.Width - w), Math.Clamp(cy - h / 2, 0, full.Height - h), w, h);
    }

    /// <summary>Chapters (WebVTT) with one cue per scene that has a caption or title.</summary>
    public string Chapters()
    {
        var sb = new System.Text.StringBuilder("WEBVTT\n\n");
        int n = 1;
        foreach (var (start, end, label) in ChapterList())
            sb.Append("Chapter ").Append(n++).Append('\n').Append(VideoText.Time(start, true)).Append(" --> ")
              .Append(VideoText.Time(end, true)).Append('\n').Append(label.Replace("-->", "->")).Append("\n\n");
        return sb.ToString();
    }

    /// <summary>"0:00 Title" lines for a video description (the first must be 0:00 for chapters to show).</summary>
    public string Timestamps()
    {
        var sb = new System.Text.StringBuilder();
        foreach (var (start, _, label) in ChapterList())
        {
            var t = TimeSpan.FromSeconds(start);
            sb.Append(t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}").Append(' ').Append(label).Append('\n');
        }
        return sb.ToString();
    }

    /// <summary>
    /// Subtitles (SubRip) of what the voice says: each scene's narration in sentences, each shown while it is said
    /// (following the voice when its timing is known, otherwise for its share of the spoken time), at most about two
    /// lines at a time.
    /// </summary>
    /// <remarks>With more than one speaker, a caption where a new speaker begins starts with their name; with the canvas's "soundCues", the sounds that matter are captioned too.</remarks>
    public string Subtitles(IReadOnlyDictionary<int, double> narrationSeconds) => CaptionFiles.Srt(CaptionFiles.Cues(this, narrationSeconds));

    /// <summary>
    /// Splits narration into caption-sized pieces that follow the idea: a sentence each; a long sentence into pieces
    /// of about equal length, broken after a comma, colon or semicolon where one is near, never leaving a word or two
    /// on its own ("box." or "one.").
    /// </summary>
    public static List<string> CaptionPieces(string text)
    {
        const int Max = 84;
        // Split at any white space, as the voice timing does, so the two count the same words.
        var words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var pieces = new List<string>();
        var sentence = new List<string>();
        foreach (var w in words)
        {
            sentence.Add(w);
            if (w.EndsWith('.') || w.EndsWith('?') || w.EndsWith('!'))
            {
                Split(sentence);
                sentence.Clear();
            }
        }
        if (sentence.Count > 0) Split(sentence);
        return pieces;

        void Split(List<string> s)
        {
            int length = s.Sum(w => w.Length) + s.Count - 1;
            if (length <= Max) { pieces.Add(string.Join(' ', s)); return; }
            int parts = (int)Math.Ceiling(length / (double)Max);
            int start = 0;
            for (int p = 1; p < parts && start < s.Count - 1; p++)
            {
                // The ideal break: an equal share of what is left. Prefer a clause end near it.
                int left = s.Skip(start).Sum(w => w.Length + 1);
                double target = left / (double)(parts - p + 1);
                int best = -1;
                double bestScore = double.MaxValue;
                int run = 0;
                for (int i = start; i < s.Count - 1; i++)
                {
                    run += s[i].Length + 1;
                    if (run > Max) break;
                    double score = Math.Abs(run - target);
                    if (s[i].EndsWith(',') || s[i].EndsWith(':') || s[i].EndsWith(';')) score -= 18;
                    if (i + 1 >= s.Count - 2) score += 60;   // keep at least three words for the last piece
                    if (score < bestScore) (bestScore, best) = (score, i);
                }
                if (best < 0) best = start;   // one word longer than a line: it is a piece of its own
                pieces.Add(string.Join(' ', s.Skip(start).Take(best - start + 1)));
                start = best + 1;
            }
            if (start < s.Count) pieces.Add(string.Join(' ', s.Skip(start)));
        }
    }

    /// <summary>
    /// The chapters: scenes that name a chapter start one (or, when none do, each caption or title does); scenes in
    /// between, and repeats of the same label, belong to the chapter before. The first chapter starts at 0.
    /// </summary>
    public IReadOnlyList<(double Start, double End, string Label)> ChapterList() => _chapters ??= BuildChapters();

    private IReadOnlyList<(double Start, double End, string Label)>? _chapters;

    private List<(double Start, double End, string Label)> BuildChapters()
    {
        bool named = Composition.Scenes.Any(s => !string.IsNullOrWhiteSpace(s.Chapter));
        var list = new List<(double Start, double End, string Label)>();
        for (int i = 0; i < Starts.Count; i++)
        {
            var s = Composition.Scenes[i];
            var raw = named ? s.Chapter : s.Caption ?? TitleMarks.Plain(s.Title);
            var label = string.IsNullOrWhiteSpace(raw) ? null : Text.UntrustedText.SingleLine(raw, 100);
            // How hard the chapter is goes with its name wherever chapters are listed, so viewers can skip what they know.
            if (label is not null && named && s.ChapterLevel is { Length: > 0 } hard) label += $" ({Composition.Phrase(hard.Trim().ToLowerInvariant())})";
            double end = Starts[i] + Lengths[i];
            if (label is null || (list.Count > 0 && list[^1].Label == label))
            {
                if (list.Count > 0) list[^1] = (list[^1].Start, end, list[^1].Label);
                continue;
            }
            list.Add((list.Count == 0 ? 0 : Starts[i], end, label));
        }
        return list;
    }
}
