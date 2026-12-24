namespace ClickTrail.Core.Video;

public sealed partial class Scene
{
    /// <summary>
    /// How the scene's action plays against the time the viewer sees: [[seen, action], …] in seconds. The speed changes
    /// smoothly between the points; two points with the same action hold it, and one that goes back plays it backward.
    /// After the last point it plays on as usual.
    /// </summary>
    public List<double[]>? TimeCurve { get; set; }

    /// <summary>Another video's composition whose scenes stand here ("blocks/intro.json", beside this one).</summary>
    public string? Use { get; set; }
    /// <summary>Which of them: "1-3", "2,4", or a chapter's name; all of them without it.</summary>
    public string? Part { get; set; }

    /// <summary>A small celebration as the program runs right: "tick" (a green tick) or "sparkles". Off unless asked for; it stays special when it is rare.</summary>
    public string? Celebrate { get; set; }
    /// <summary>When (seconds or a word); in a terminal, once the last command has printed its result.</summary>
    public Moment? CelebrateAt { get; set; }
}

/// <summary>An element that goes with something moving in a clip: where that is at first; its way is then followed picture by picture.</summary>
public sealed partial class ElementTrack
{
    /// <summary>The id of the element with the clip.</summary>
    public string On { get; set; } = "";
    /// <summary>The middle of what is followed, in shares of the clip's own picture, at <see cref="At"/>.</summary>
    public double X { get; set; } = 0.5;
    public double Y { get; set; } = 0.5;
    /// <summary>How large the part looked for is, as a share of the clip's width.</summary>
    public double Size { get; set; } = 0.08;
    /// <summary>The second of the clip at which it is there (where the clip starts to play, without one).</summary>
    public double? At { get; set; }

    internal IEnumerable<string> Problems(IReadOnlyCollection<Element> all)
    {
        if (string.IsNullOrWhiteSpace(On)) yield return "\"track\" needs \"on\": the id of an element with a \"clip\".";
        else if (all.FirstOrDefault(e => e.Id == On) is not { Clip: { Length: > 0 } }) yield return $"\"track\" is on \"{On}\", but no element with a \"clip\" has that \"id\".";
        if (X is < 0 or > 1 || Y is < 0 or > 1) yield return "\"track\": x and y are shares of the clip's picture, 0 to 1.";
        if (Size is < 0.02 or > 0.5) yield return "\"track\": \"size\" must be 0.02 to 0.5 of the clip's width.";
        if (At is < 0 or > 36_000) yield return "\"track\": \"at\" is a second of the clip.";
        foreach (var p in SurfaceProblems()) yield return p;
    }
}

/// <summary>Checks of a scene's small extras: its time curve and its celebration.</summary>
internal static class SceneExtras
{
    public static readonly IReadOnlyList<string> Celebrations = new[] { "tick", "sparkles" };

    public static IEnumerable<string> Problems(Scene s, string at)
    {
        if (s.TimeCurve is { } curve)
        {
            if (curve.Count < 2 || curve.Count > 60 || curve.Any(p => p is not { Length: 2 } || !double.IsFinite(p[0]) || !double.IsFinite(p[1])))
                yield return $"{at}: \"timeCurve\" needs 2 to 60 points, each [seconds seen, seconds of the action].";
            else
            {
                if (curve.Any(p => p[0] is < 0 or > 600 || p[1] is < 0 or > 600)) yield return $"{at}: \"timeCurve\" runs from 0 to 600 seconds.";
                if (curve.Zip(curve.Skip(1)).Any(p => p.Second[0] - p.First[0] < 0.05)) yield return $"{at}: the points of \"timeCurve\" must go forward in the time that is seen (its first numbers).";
            }
            if (s.Freezes.Count > 0 || s.SpeedUps.Count > 0) yield return $"{at}: give \"timeCurve\", or \"freezes\" and \"speedUps\", not both.";
        }
        if (s.Celebrate is { } how && !Celebrations.Contains(how, StringComparer.OrdinalIgnoreCase)) yield return $"{at}: \"celebrate\" is \"tick\" or \"sparkles\", not \"{how}\".";
        if (s.CelebrateAt is { } when && VideoComposition.MomentProblem(when, $"{at}: \"celebrateAt\"") is { } wrong) yield return wrong;
        if (s.Use is { Length: > 0 } block) yield return $"{at}: the block \"{block}\" was not opened: save the composition as a file and name the block beside it, or give its whole path.";
        else if (s.Part is not null) yield return $"{at}: \"part\" goes with \"use\" (the composition its scenes come from).";
    }

    /// <summary>The elements a celebration is made of.</summary>
    public static IEnumerable<Element> Celebrate(Scene s, double at)
    {
        if (s.Celebrate?.ToLowerInvariant() is not { Length: > 0 } how) yield break;
        var when = new Moment { Seconds = at };
        if (how == "sparkles") yield return new Element { Type = ElementType.Particles, X = 0.5, Y = 0.55, Width = 0.34, At = when, Until = new Moment { Seconds = at + 1.2 }, Particles = new ParticleSettings { Kind = "sparkles", Burst = 34 } };
        else yield return new Element
        {
            Type = ElementType.Badge, Icon = "tick", X = 0.5, Y = 0.78, Size = 1.15, Fill = "#16A34A", Color = "#FFFFFF", Glow = 0.5, Fixed = true,
            At = when, Until = new Moment { Seconds = at + 1.8 }, Exit = new Entrance { Kind = "fade", Seconds = 0.3 },
        };
    }
}

/// <summary>
/// Groups of scenes used in several videos: a scene that says <c>{ "use": "blocks/intro.json", "part": "1-3" }</c> gives
/// its place to scenes of that composition, which keep their own pictures and recordings and take this video's look and voice.
/// </summary>
public static class SceneBlocks
{
    private const int Deepest = 5, MostScenes = 1000;

    /// <summary>Puts the scenes of the blocks a composition uses in their places.</summary>
    /// <param name="folder">Where relative paths are found (the composition's folder); null when it has none.</param>
    public static void Open(VideoComposition c, string? folder)
    {
        bool any = c.Scenes.Any(s => s.Use is { Length: > 0 });
        if (any) for (int i = 0; i < c.Scenes.Count; i++) c.Scenes[i].InFile ??= i + 1;
        Open(c, folder, new List<string>());
        if (any) foreach (var s in c.Scenes) s.InFile ??= 0;
        SecretText.Hide(c);
    }

    /// <summary>How many scenes of the video a scene of its file stands for: one, or as many as its block gives.</summary>
    public static int Stands(System.Text.Json.Nodes.JsonObject scene, string? folder)
    {
        if (scene["use"] is null) return 1;
        try
        {
            var one = VideoComposition.FromJson(new System.Text.Json.Nodes.JsonObject { ["schema"] = VideoComposition.SchemaId, ["scenes"] = new System.Text.Json.Nodes.JsonArray(scene.DeepClone()) }.ToJsonString());
            Open(one, folder);
            return one.Scenes.Count;
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException) { return 1; }
    }

    private static void Open(VideoComposition c, string? folder, List<string> inside)
    {
        for (int i = 0; i < c.Scenes.Count; i++)
        {
            if (c.Scenes[i].Use is not { Length: > 0 } use) continue;
            var place = c.Scenes[i];
            string which = $"Scene {i + 1}: the block \"{use}\"";
            if (folder is null && !Path.IsPathFullyQualified(use)) continue;   // the checks say what to do
            string path;
            try { path = Path.GetFullPath(folder is null ? use : Path.Combine(folder, use)); }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { throw new InvalidDataException($"{which} is not a path that can be used.", ex); }
            if (inside.Contains(path, StringComparer.OrdinalIgnoreCase)) throw new InvalidDataException($"{which} uses itself.");
            if (inside.Count >= Deepest) throw new InvalidDataException($"{which}: blocks inside blocks go {Deepest} deep at most.");
            if (!File.Exists(path)) throw new InvalidDataException($"{which} was not found ({path}).");
            VideoComposition block;
            try { block = VideoComposition.FromJson(File.ReadAllText(path)); }
            catch (InvalidDataException ex) { throw new InvalidDataException($"{which}: {ex.Message}", ex); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { throw new InvalidDataException($"{which} could not be read: {ex.Message}", ex); }
            string own = Path.GetDirectoryName(path)!;
            Open(block, own, inside.Append(path).ToList());
            CompositionFiles.MakeWhole(block, own);
            SecretText.Hide(block);

            var source = new CompileSource { Video = use };
            if (place.Part is { Length: > 0 } part)
            {
                if (part.All(ch => char.IsDigit(ch) || ch is '-' or ',' or ' ')) source.Scenes = part;
                else source.Chapters = new() { part };
            }
            var picked = Compiler.Pick(block, source, which);
            if (picked.Count == 0) throw new InvalidDataException($"{which} has no scenes to use.");
            var scenes = new List<Scene>();
            foreach (int k in picked)
            {
                var s = Compiler.Copy(block.Scenes[k]);
                s.NarrationFile ??= block.RecordingFor(k);   // your own recordings stay with their scenes
                scenes.Add(s);
            }
            if (scenes.Any(s => s.Kind == SceneKind.Footage)) Footages.Carry(block, c.ScreenRecordings ??= new(), scenes, "");
            if (scenes.Any(s => s.Kind == SceneKind.Step) && !string.Equals(block.Recording, c.Recording, StringComparison.OrdinalIgnoreCase))
            {
                if (c.Recording is not null || c.Scenes.Any(s => s.Kind == SceneKind.Step && s.Use is not { Length: > 0 }))
                    throw new InvalidDataException($"{which}: its step scenes come from another recording; a video can show the steps of one.");
                c.Recording = block.Recording;
            }
            // The place in this video says how the block begins, and may make it one chapter.
            if (place.Chapter is { Length: > 0 } chapter)
            {
                foreach (var s in scenes) s.Chapter = null;
                scenes[0].Chapter = chapter;
            }
            if (place.Transition != TransitionKind.Fade) scenes[0].Transition = place.Transition;
            if (place.AuthorNote is { Length: > 0 } note) scenes[0].AuthorNote = note;
            scenes[0].VoiceEarly = null;
            scenes[^1].VoiceCarry = null;
            // Words and names its scenes rely on come along.
            foreach (var term in block.Terms ?? new()) if (c.Terms?.Any(t => t.Term.Equals(term.Term, StringComparison.OrdinalIgnoreCase)) != true) (c.Terms ??= new()).Add(term);
            foreach (var who in block.Speakers ?? new()) if (c.Speakers?.Any(x => x.Name.Equals(who.Name, StringComparison.OrdinalIgnoreCase)) != true) (c.Speakers ??= new()).Add(who);
            foreach (var credit in block.Credits ?? new()) if (c.Credits?.Contains(credit) != true) (c.Credits ??= new()).Add(credit);
            foreach (var (word, said) in block.Voice.Pronounce ?? new()) if (c.Voice.Pronounce?.ContainsKey(word) != true) (c.Voice.Pronounce ??= new())[word] = said;
            c.Scenes.RemoveAt(i);
            c.Scenes.InsertRange(i, scenes);
            if (c.Scenes.Count > MostScenes) throw new InvalidDataException($"With its blocks the video has {c.Scenes.Count} scenes: more than {MostScenes}.");
            i += scenes.Count - 1;
        }
    }
}
