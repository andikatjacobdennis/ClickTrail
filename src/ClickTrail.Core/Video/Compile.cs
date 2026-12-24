using System.Globalization;
using System.Text.Json;

namespace ClickTrail.Core.Video;

/// <summary>
/// A long video joined from parts of other videos (schema clicktrail.compile.v1): a whole course from its lessons, or
/// each lesson's recap or interview chapter in one video.
/// </summary>
public sealed class CompileList
{
    public string? Schema { get; set; }
    /// <summary>The joined video's title.</summary>
    public string? Title { get; set; }
    /// <summary>A title card before each source's part, with its id and title (default true).</summary>
    public bool TitleCards { get; set; } = true;
    public List<CompileSource> Sources { get; set; } = new();

    public static CompileList FromJson(string json)
    {
        CompileList? list;
        try
        {
            list = JsonSerializer.Deserialize<CompileList>(json, new JsonSerializerOptions(VideoComposition.Json)
            {
                ReadCommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true,
            });
        }
        catch (JsonException ex) { throw JsonFault.Of("The compilation", ex, json); }
        catch (InvalidOperationException ex) { throw new InvalidDataException("The compilation has a value of the wrong kind: " + ex.Message, ex); }
        if (list is null) throw new InvalidDataException("The compilation is empty.");
        list.Sources ??= new();
        list.Sources.RemoveAll(s => s is null);
        return list;
    }
}

/// <summary>One video to take from, and which of it: chapters by name, a run of scenes, or all of it.</summary>
public sealed class CompileSource
{
    /// <summary>The video's composition (a .json), found next to the compilation when the path is relative.</summary>
    public string Video { get; set; } = "";
    /// <summary>The chapters to take, by name, in the order given.</summary>
    public List<string>? Chapters { get; set; }
    /// <summary>The scenes to take: "3-7", or "1,3,5-6" (counted from 1).</summary>
    public string? Scenes { get; set; }
    /// <summary>A short name put before its chapter names and on its title card ("START-010").</summary>
    public string? Id { get; set; }
    /// <summary>The title on its card; the video's own title when not given.</summary>
    public string? Title { get; set; }
}

/// <summary>Joins parts of videos into one: their scenes in order, their chapters named with each part's id.</summary>
public static class Compiler
{
    /// <summary>
    /// The joined composition. Its look, voice, music and other settings are the first video's; pictures and files
    /// are found next to each video; your own recordings go with their scenes.
    /// </summary>
    /// <param name="folder">Where relative paths of the videos are found (the compilation's folder).</param>
    public static VideoComposition Join(CompileList list, string folder, List<string> notes)
    {
        if (list.Sources.Count == 0) throw new InvalidDataException("A compilation needs \"sources\": the videos to take from.");
        VideoComposition? first = null;
        var scenes = new List<Scene>();
        var terms = new List<KeyTerm>();
        var credits = new List<string>();
        string? recording = null;
        bool stepsSeen = false;
        var screens = new List<ScreenRecording>();
        for (int n = 0; n < list.Sources.Count; n++)
        {
            var src = list.Sources[n];
            string which = $"Source {n + 1}";
            if (string.IsNullOrWhiteSpace(src.Video)) throw new InvalidDataException($"{which} needs \"video\": a video's .json.");
            var path = Path.GetFullPath(Path.Combine(folder, src.Video));
            if (!File.Exists(path)) throw new InvalidDataException($"{which}: {path} was not found.");
            VideoComposition c;
            try { c = VideoComposition.FromJson(File.ReadAllText(path)); }
            catch (InvalidDataException ex) { throw new InvalidDataException($"{which} ({Path.GetFileName(path)}): {ex.Message}", ex); }
            c.ResolvePaths(Path.GetDirectoryName(path)!);
            var problems = c.Validate().ToList();
            if (problems.Count > 0) throw new InvalidDataException($"{which} ({Path.GetFileName(path)}) has problems:\n• " + string.Join("\n• ", problems));
            if (first is null) first = c;
            else
            {
                if (c.Voice.Name != first.Voice.Name) notes.Add($"{which} is read in the first video's voice.");
                if (c.Size != first.Size) notes.Add($"{which} is made at the first video's size.");
            }
            var picked = Pick(c, src, which);
            if (picked.Count == 0) throw new InvalidDataException($"{which}: no scenes were picked; \"scenes\" must name some, like \"3-7\".");
            if (picked.Any(i => c.Scenes[i].Kind == SceneKind.Step))
            {
                // One recording's screenshots for every step scene (a video without one counts as different too).
                if (stepsSeen && !string.Equals(recording, c.Recording, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"{which}: its step scenes come from another recording. A compilation can show the steps of one recording; " +
                                                   "the scenes of other videos can be cards, code, pictures and diagrams.");
                recording = c.Recording;
                stepsSeen = true;
            }
            string id = src.Id is { Length: > 0 } given ? given.Trim() : "";
            string prefix = id.Length > 0 ? id + " " : "";
            string title = src.Title is { Length: > 0 } t ? t : c.Title is { Length: > 0 } own ? own : Path.GetFileNameWithoutExtension(path);
            var part = new List<Scene>();
            bool takesSplit = false;
            foreach (int i in picked)
            {
                var s = Copy(c.Scenes[i]);
                // Your own recordings are found by the scene's number in its own video: named here so they stay with it.
                s.NarrationFile ??= c.RecordingFor(i);
                if (s.NarrationFile is null && c.RecordingParts(i).Count > 1) takesSplit = true;
                if (s.Chapter is { Length: > 0 } chapter) s.Chapter = prefix + chapter;
                part.Add(s);
            }
            Footages.Carry(c, screens, part, prefix);
            // A part is cut from its video: a voice running on past its last scene or starting before its first would
            // run into another video's scenes.
            part[0].VoiceEarly = null;
            part[^1].VoiceCarry = null;
            if (takesSplit) notes.Add($"{which}: narration recorded a sentence at a time is read by the computer's voice here; render the video itself to hear your takes.");
            // The part starts a chapter: the one its first scene belongs to, else the video's title.
            if (part[0].Chapter is null) part[0].Chapter = prefix + (ChapterOf(c, picked[0]) ?? title);
            if (list.TitleCards)
            {
                scenes.Add(new Scene
                {
                    Kind = SceneKind.Card, Role = "section", Title = title, Subtitle = id.Length > 0 ? id : null,
                    Seconds = 2.5, Chapter = part[0].Chapter,
                });
                part[0].Chapter = null;
            }
            scenes.AddRange(part);
            foreach (var term in c.Terms ?? new())
                if (!terms.Any(x => string.Equals(x.Term, term.Term, StringComparison.OrdinalIgnoreCase))) terms.Add(term);
            foreach (var credit in c.Credits ?? new()) if (!credits.Contains(credit)) credits.Add(credit);
        }
        var joined = DeliveryPresets.Copy(first!);
        joined.Title = list.Title is { Length: > 0 } name ? name : first!.Title;
        joined.Scenes = scenes;
        joined.Recording = recording;
        joined.ScreenRecordings = screens.Count > 0 ? screens : null;
        // Recordings were named scene by scene above; scene numbers in the joined video are not theirs.
        joined.Voice.Recordings = null;
        joined.ColdOpen = null;
        joined.Recap = null;
        joined.Cards = null;
        joined.Thumbnails = null;
        joined.Terms = terms.Count > 0 ? terms : null;
        joined.Credits = credits.Count > 0 ? credits : null;
        notes.Add($"Joined {list.Sources.Count} videos: {scenes.Count} scenes.");
        return joined;
    }

    /// <summary>The scenes taken from a video (indexes), in order.</summary>
    internal static List<int> Pick(VideoComposition c, CompileSource src, string which)
    {
        if (src.Chapters is { Count: > 0 } && src.Scenes is { Length: > 0 }) throw new InvalidDataException($"{which}: give \"chapters\" or \"scenes\", not both.");
        if (src.Chapters is { Count: > 0 } names)
        {
            var picked = new List<int>();
            var starts = Enumerable.Range(0, c.Scenes.Count).Where(i => c.Scenes[i].Chapter is { Length: > 0 }).ToList();
            foreach (var name in names)
            {
                int k = starts.FirstOrDefault(i => string.Equals(c.Scenes[i].Chapter!.Trim(), name?.Trim(), StringComparison.OrdinalIgnoreCase), -1);
                if (k < 0)
                    throw new InvalidDataException($"{which} has no chapter \"{name}\". Its chapters: " +
                                                   (starts.Count == 0 ? "none (no scene names one)." : string.Join(", ", starts.Select(i => "\"" + c.Scenes[i].Chapter + "\"")) + "."));
                // A chapter runs to the next one (a scene naming another chapter: scenes naming the same one are part of
                // it), but not into the video's closing card: that belongs to the whole video.
                string own = c.Scenes[k].Chapter!.Trim();
                int end = starts.FirstOrDefault(i => i > k && !string.Equals(c.Scenes[i].Chapter!.Trim(), own, StringComparison.OrdinalIgnoreCase), c.Scenes.Count);
                for (int i = k; i < end; i++)
                {
                    if (i > k && c.Scenes[i] is { Kind: SceneKind.Card } closing && (closing.Role == "outro" || closing.Layout == CardLayout.EndScreen)) break;
                    if (!picked.Contains(i)) picked.Add(i);
                }
            }
            return picked;
        }
        if (src.Scenes is { Length: > 0 } spec)
        {
            var picked = new List<int>();
            foreach (var piece in spec.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                var ends = piece.Split('-', 2, StringSplitOptions.TrimEntries);
                if (!int.TryParse(ends[0], NumberStyles.None, CultureInfo.InvariantCulture, out var a)
                    || !int.TryParse(ends.Length > 1 ? ends[1] : ends[0], NumberStyles.None, CultureInfo.InvariantCulture, out var b)
                    || a < 1 || b < a || b > c.Scenes.Count)
                    throw new InvalidDataException($"{which}: \"scenes\" must be like \"3-7\" or \"1,3,5-6\", within its {c.Scenes.Count} scenes.");
                for (int i = a - 1; i < b; i++) if (!picked.Contains(i)) picked.Add(i);
            }
            return picked;
        }
        return Enumerable.Range(0, c.Scenes.Count).ToList();
    }

    /// <summary>The chapter scene <paramref name="index"/> is in: the nearest chapter named at it or before it.</summary>
    private static string? ChapterOf(VideoComposition c, int index)
    {
        for (int i = index; i >= 0; i--) if (c.Scenes[i].Chapter is { Length: > 0 } chapter) return chapter;
        return null;
    }

    internal static Scene Copy(Scene s) =>
        JsonSerializer.Deserialize<Scene>(JsonSerializer.Serialize(s, VideoComposition.Json), VideoComposition.Json)
        ?? throw new InvalidDataException("A scene could not be copied.");
}
