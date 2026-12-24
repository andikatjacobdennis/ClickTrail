using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ClickTrail.Core.Video;

/// <summary>
/// Changes to the scenes of a composition as its author wrote it (its JSON): copied, moved, taken out, joined, or split
/// where a sentence ends, with everything timed to the narration going to the half it belongs to.
/// </summary>
public static class SceneEdits
{
    /// <summary>The kinds of scene whose parts build on one another, so half of them alone would show the wrong thing.</summary>
    private static readonly HashSet<SceneKind> Whole = new()
        { SceneKind.Structure, SceneKind.Game, SceneKind.Stage, SceneKind.Memory, SceneKind.Flow, SceneKind.Plot, SceneKind.Chart, SceneKind.Layers, SceneKind.Math };

    /// <summary>A composition's JSON as nodes, comments left out.</summary>
    public static JsonObject Read(string json)
    {
        var node = JsonFault.Nodes(json, "The composition") as JsonObject;
        return node?["scenes"] is JsonArray ? node : throw new InvalidDataException("The file is not a composition: it has no \"scenes\".");
    }

    public static string Write(JsonObject composition) =>
        composition.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

    private static JsonArray Scenes(JsonObject c) => (JsonArray)c["scenes"]!;

    private static void Check(JsonObject c, params int[] scenes)
    {
        int count = Scenes(c).Count;
        foreach (var s in scenes)
            if (s < 1 || s > count) throw new ArgumentException($"There is no scene {s.ToString(CultureInfo.InvariantCulture)}: the video has {count.ToString(CultureInfo.InvariantCulture)}.");
    }

    /// <summary>A copy of a scene, right after it.</summary>
    public static void Copy(JsonObject c, int scene)
    {
        Check(c, scene);
        var copy = Scenes(c)[scene - 1]!.DeepClone();
        (copy as JsonObject)?.Remove("chapter");   // it goes on in the same chapter
        Scenes(c).Insert(scene, copy);
        Shift(c, n => n > scene ? n + 1 : n);
    }

    /// <summary>Puts a new scene in, so that it becomes scene number <paramref name="place"/>.</summary>
    public static void Insert(JsonObject c, JsonObject scene, int place)
    {
        place = Math.Clamp(place, 1, Scenes(c).Count + 1);
        Scenes(c).Insert(place - 1, scene);
        Shift(c, n => n >= place ? n + 1 : n);
    }

    /// <summary>Takes a scene out.</summary>
    public static void Remove(JsonObject c, int scene)
    {
        Check(c, scene);
        if (Scenes(c).Count == 1) throw new ArgumentException("A video needs at least one scene.");
        Scenes(c).RemoveAt(scene - 1);
        Shift(c, n => n == scene ? null : n > scene ? n - 1 : n);
    }

    /// <summary>Moves a scene so it becomes scene number <paramref name="to"/>.</summary>
    public static void Move(JsonObject c, int from, int to)
    {
        Check(c, from, to);
        var list = Scenes(c);
        var node = list[from - 1]!;
        list.RemoveAt(from - 1);
        list.Insert(to - 1, node);
        Shift(c, n => n == from ? to : from < to ? n > from && n <= to ? n - 1 : n : n >= to && n < from ? n + 1 : n);
    }

    /// <summary>
    /// Joins a scene with the one after it, when both show the same thing: the words follow on, and the second's steps,
    /// marks and overlays keep their places among its words.
    /// </summary>
    /// <param name="firstSeconds">Where the second's action begins in that of both.</param>
    /// <param name="voice">When the second's voice begins, in seconds of the voice of both, where that is known better.</param>
    public static void Join(JsonObject c, int scene, double firstSeconds, double? voice = null)
    {
        Check(c, scene, scene + 1);
        var a = (JsonObject)Scenes(c)[scene - 1]!;
        var b = (JsonObject)Scenes(c)[scene]!;
        string Kind(JsonObject o) => o["kind"]?.ToString() ?? "step";
        if (Kind(a) != Kind(b)) throw new ArgumentException($"Scene {scene} is a {Kind(a)} scene and scene {scene + 1} a {Kind(b)} scene: only two of one kind can be joined.");
        if (FootageEdits.IsFootage(a) && FootageEdits.IsFootage(b)) firstSeconds = FootageEdits.Joined(a, b, scene);
        if ((a["narrationFile"] ?? b["narrationFile"]) is not null && !JsonNode.DeepEquals(a["narrationFile"], b["narrationFile"]))
            throw new ArgumentException($"Scenes {scene} and {scene + 1} have voice files of their own, and a scene has one. Take \"narrationFile\" out of both, join them, and give the joined scene one file.");
        foreach (var same in new[] { "step", "image", "code", "language", "text", "structure", "chart", "plot", "game", "stage", "flow", "memory", "math", "layers" })
            if (a[same] is not null && b[same] is not null && !JsonNode.DeepEquals(a[same], b[same]) && !(same == "text"))
                throw new ArgumentException($"Scenes {scene} and {scene + 1} show different things (\"{same}\" is not the same), so they cannot be joined.");
        string first = a["narration"]?.ToString() ?? "", second = b["narration"]?.ToString() ?? "";
        // A word named in the second scene may be said in the first too: it is then a later time of it.
        foreach (var moment in Moments(b)) if (moment["word"] is { } word) AddOccurrences(moment, Said(first, word.ToString()));
        foreach (var (list, name) in Timed(b)) foreach (var item in list) Later((JsonObject)item!, name, firstSeconds, first);
        foreach (var name in Lists)
        {
            if (b[name] is not JsonArray more || more.Count == 0) continue;
            if (a[name] is not JsonArray list) a[name] = list = new JsonArray();
            foreach (var item in more.ToList()) { more.Remove(item); list.Add(item); }
        }
        // Times that are set for words go along with the words.
        if (b["wordTimes"] is JsonArray times)
        {
            b.Remove("wordTimes");
            double along = voice ?? firstSeconds + VoiceOf(b) - VoiceOf(a);
            if (a["wordTimes"] is not JsonArray all) a["wordTimes"] = all = new JsonArray();
            foreach (var w in times.OfType<JsonObject>().ToList())
            {
                times.Remove(w);
                AddOccurrences(w, Said(first, w["word"]?.ToString() ?? ""));
                if (w["at"] is JsonValue at && at.TryGetValue<double>(out double when)) w["at"] = Math.Round(Math.Max(0, when + along), 3);
                all.Add(w);
            }
        }
        if (second.Length > 0) a["narration"] = (first.TrimEnd() + " " + second.TrimStart()).Trim();
        if (a["seconds"] is JsonValue sa && b["seconds"] is JsonValue sb && sa.TryGetValue<double>(out var x) && sb.TryGetValue<double>(out var y)) a["seconds"] = x + y;
        foreach (var (key, value) in b.ToList()) if (a[key] is null && value is not null) a[key] = value.DeepClone();
        Scenes(c).RemoveAt(scene);
        Shift(c, n => n > scene ? n - 1 : n);
    }

    /// <summary>
    /// Splits a scene in two after its sentence number <paramref name="sentence"/>. Steps, marks and overlays go to the
    /// half where they happen; code and pictures are in both.
    /// </summary>
    /// <param name="firstSeconds">About how long the first half lasts: overlays placed in seconds are parted there.</param>
    /// <param name="recorded">The voice was recorded with the screen the scene shows: it is parted where the picture is.</param>
    public static void Split(JsonObject c, int scene, int sentence, double firstSeconds, bool recorded = false)
    {
        Check(c, scene);
        var a = (JsonObject)Scenes(c)[scene - 1]!;
        var kind = JsonSerializer.Deserialize<SceneKind>(a["kind"] is { } k ? k.ToJsonString() : "\"step\"", VideoComposition.Json);
        if (Whole.Contains(kind) || SceneFamilies.Of(kind) is not null) throw new ArgumentException($"Scene {scene} is {(kind == SceneKind.Editor ? "an" : "a")} {kind.ToString().ToLowerInvariant()} scene, whose parts build on one another, so it cannot be split.");
        var sentences = Retakes.Sentences(a["narration"]?.ToString());
        // A silent scene is simply split at a time.
        bool silent = sentences.Count == 0 && sentence == 0 && firstSeconds > 0;
        if (!silent && (sentence < 1 || sentence >= sentences.Count))
            throw new ArgumentException(sentences.Count < 2 ? $"Scene {scene} has {(sentences.Count == 1 ? "only one sentence" : "no sentences")}: it takes two or more to split it."
                : $"Scene {scene} has {sentences.Count} sentences: split it after one from 1 to {sentences.Count - 1}.");
        string first = string.Join(" ", sentences.Take(sentence)), second = string.Join(" ", sentences.Skip(sentence));
        var b = (JsonObject)a.DeepClone();
        if (!silent) (a["narration"], b["narration"]) = (first, second);
        // Its second half goes on from where the first ends: nothing waits before its voice, and nothing is waited for after the first.
        double voice = VoiceOf(a);
        b.Remove("narrationStart");
        b.Remove("voiceEarly");
        a.Remove("voiceCarry");
        a.Remove("pauseAfter");
        double shift = silent || recorded ? firstSeconds : firstSeconds - VoiceAt;
        var done = FootageEdits.IsFootage(a) ? FootageEdits.Divide(a, b, Math.Max(0.05, shift)) : Array.Empty<string>();
        b.Remove("chapter");
        b.Remove("number");
        b.Remove("translations");
        a.Remove("translations");
        foreach (var name in Lists)
        {
            if (a[name] is not JsonArray list || b[name] is not JsonArray other) continue;
            for (int i = list.Count - 1; i >= 0; i--)
            {
                if (list[i] is not JsonObject item) continue;
                bool later = Belongs(item, name, i, first, sentence, firstSeconds, out bool byWord);
                if (!byWord && done.Contains(name)) continue;
                if (later) list.RemoveAt(i);
                else other.RemoveAt(i);
                if (later && !byWord && other[Math.Min(i, other.Count - 1)] is JsonObject moved) Earlier(moved, Start(name), shift);
            }
            if (list.Count == 0) a.Remove(name);
            if (other.Count == 0) b.Remove(name);
        }
        SplitElements(a, b, first, firstSeconds, shift, scene);
        // Times set by hand for words go with the words.
        if (a["wordTimes"] is JsonArray times && b["wordTimes"] is JsonArray rest)
            for (int i = times.Count - 1; i >= 0; i--)
            {
                if (times[i] is not JsonObject set || rest[i] is not JsonObject same) continue;
                if (Said(first, set["word"]?.ToString() ?? "") >= (set["occurrence"] is JsonValue o && o.TryGetValue<int>(out int nth) ? nth : 1)) { rest.RemoveAt(i); continue; }
                times.RemoveAt(i);
                AddOccurrences(same, -Said(first, same["word"]?.ToString() ?? ""));
                if (same["at"] is JsonValue at && at.TryGetValue<double>(out double when)) same["at"] = Math.Round(Math.Max(0, when - (firstSeconds - voice)), 3);
            }
        foreach (var half in new[] { a, b }) if (half["wordTimes"] is JsonArray { Count: 0 }) half.Remove("wordTimes");
        // A word said in the first half too is an earlier time of it in the second.
        foreach (var moment in Moments(b)) if (moment["word"] is { } word) AddOccurrences(moment, -Said(first, word.ToString()));
        if (a["seconds"] is JsonValue v && v.TryGetValue<double>(out var total))
        {
            // The first half lasts whole pictures; the second is what is left, so both together last as long as before.
            double here = Math.Round(Math.Min(total, firstSeconds), 2), fps = c["canvas"]?["fps"] is JsonValue f && f.TryGetValue<double>(out double given) && given > 0 ? given : 30;
            a["seconds"] = here;
            b["seconds"] = Math.Max(1, Math.Floor((total - Math.Ceiling(here * fps - 1e-6) / fps) * 100 + 1e-6) / 100);
        }
        Scenes(c).Insert(scene, b);
        Shift(c, n => n > scene ? n + 1 : n);
    }

    /// <summary>When a scene's voice starts, without a "narrationStart".</summary>
    private const double VoiceAt = 0.35;

    /// <summary>When a scene's voice starts, as its file says.</summary>
    private static double VoiceOf(JsonObject scene)
    {
        static double? Set(JsonNode? node) => node is JsonValue v && v.TryGetValue<double>(out double x) ? x : null;
        return Set(scene["voiceEarly"]) is > 0 and var early ? -early : Set(scene["narrationStart"]) ?? VoiceAt;
    }

    /// <summary>
    /// The elements of a scene that is split: one that comes later goes to the second half, one that has left stays in the
    /// first, and one that is there all along is in both, where it has got to. A move is on the side where it starts.
    /// </summary>
    private static void SplitElements(JsonObject a, JsonObject b, string first, double seconds, double shift, int scene)
    {
        if (a["elements"] is not JsonArray before || b["elements"] is not JsonArray after) return;
        bool Later(JsonNode? at, out bool byWord)
        {
            byWord = false;
            if (at is null) return false;
            return Belongs(new JsonObject { ["at"] = at.DeepClone() }, "elements", 0, first, 0, seconds, out byWord);
        }
        for (int i = before.Count - 1; i >= 0; i--)
        {
            if (before[i] is not JsonObject x || after[i] is not JsonObject y) continue;
            if (Later(x["at"], out bool named))
            {
                before.RemoveAt(i);
                if (!named) Earlier(y, "at", shift);
                Moves(y);
                continue;
            }
            if (x["until"] is { } until && !Later(until, out _)) { after.RemoveAt(i); continue; }
            x.Remove("until");
            x.Remove("exit");
            y.Remove("at");
            y.Remove("enter");
            Earlier(y, "until", shift);
            if (x["moves"] is not JsonArray mine || y["moves"] is not JsonArray yours) continue;
            bool gone = false;   // a move without a time of its own follows the one before it
            int kept = 0;
            for (int k = 0; k < mine.Count; k++)
            {
                if (mine[k] is not JsonObject move) continue;
                if (move["at"] is not null) gone = Later(move["at"], out _);
                if (gone) continue;
                kept = k + 1;
                if (move["by"] is not null || move["path"] is not null || move["back"] is not null)
                    throw new ArgumentException($"Scene {scene}: \"{y["text"] ?? y["id"] ?? y["type"]}\" moves in a way that cannot be cut in two. Split where it has not moved yet, or take that move out.");
                foreach (var (name, value) in move)
                    if (name is not ("at" or "seconds" or "ease" or "times" or "face") && value is not null) y[name] = value.DeepClone();
            }
            for (int k = mine.Count - 1; k >= kept; k--) mine.RemoveAt(k);
            for (int k = kept - 1; k >= 0; k--) yours.RemoveAt(k);
            Moves(y);
            if (mine.Count == 0) x.Remove("moves");
            if (yours.Count == 0) y.Remove("moves");
        }
        if (before.Count == 0) a.Remove("elements");
        if (after.Count == 0) b.Remove("elements");

        void Moves(JsonObject element) { foreach (var m in (element["moves"] as JsonArray ?? new JsonArray()).OfType<JsonObject>()) Earlier(m, "at", shift); }
    }

    /// <summary>The lists of a scene that hold things that happen one after another.</summary>
    private static readonly string[] Lists = { "steps", "focus", "points", "overlays", "sounds", "zooms", "freezes", "speedUps", "markers", "hitStops", "hotspots" };

    /// <summary>The setting that says when an item of a list starts.</summary>
    private static string Start(string list) => list is "overlays" or "zooms" or "points" or "speedUps" ? "start" : "at";

    /// <summary>True when an item of a list happens in the second half of a split scene.</summary>
    private static bool Belongs(JsonObject item, string list, int index, string first, int sentence, double seconds, out bool byWord)
    {
        byWord = false;
        if (item["at"] is { } at)
        {
            if (at is JsonValue v && v.TryGetValue<double>(out var s)) return s >= seconds;
            string? word = at is JsonObject o ? o["word"]?.ToString() : at.ToString();
            int occurrence = at is JsonObject o2 && o2["occurrence"] is JsonValue n && n.TryGetValue<int>(out var times) ? times : 1;
            if (word is { Length: > 0 }) { byWord = true; return Said(first, word) < occurrence; }
        }
        if (item[Start(list)] is JsonValue begins && begins.TryGetValue<double>(out var t)) return t >= seconds;
        // Without a moment of its own, the nth item comes with the nth sentence.
        return list is "steps" or "focus" or "points" && index >= sentence;
    }

    private static int Said(string narration, string phrase)
    {
        var words = narration.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(w => new TimedWord(w, 0, 0)).ToList();
        int n = 0;
        while (LessonSchedule.WordTime(words, phrase, n + 1) is not null) n++;
        return n;
    }

    /// <summary>The moments of a scene written as a word.</summary>
    private static IEnumerable<JsonObject> Moments(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject o:
                foreach (var (key, child) in o.ToList())
                {
                    if (key is "at" or "until" && child is JsonValue v && v.TryGetValue<string>(out var word)) o[key] = new JsonObject { ["word"] = word };
                    if (o[key] is JsonObject m && m["word"] is not null) yield return m;
                    else foreach (var inner in Moments(o[key])) yield return inner;
                }
                break;
            case JsonArray list:
                foreach (var item in list) foreach (var inner in Moments(item)) yield return inner;
                break;
        }
    }

    private static void AddOccurrences(JsonObject moment, int more)
    {
        if (more == 0) return;
        int now = (moment["occurrence"] is JsonValue v && v.TryGetValue<int>(out var n) ? n : 1) + more;
        if (now <= 1) moment.Remove("occurrence");
        else moment["occurrence"] = now;
    }

    private static IEnumerable<(JsonArray List, string Name)> Timed(JsonObject scene) =>
        Lists.Where(n => scene[n] is JsonArray).Select(n => ((JsonArray)scene[n]!, n));

    /// <summary>Moves what an item of a joined second scene says in seconds along by the length of the first.</summary>
    private static void Later(JsonObject item, string list, double by, string first)
    {
        foreach (var key in new[] { "at", Start(list), "end", "until" }.Distinct())
            if (item[key] is JsonValue v && v.TryGetValue<double>(out var t)) item[key] = Math.Round(t + by, 3);
        // Its nth item came with its nth sentence: now that is a later sentence, so its moment is written down.
        if (list is "steps" or "focus" && item["at"] is null) item["at"] = Math.Round(by, 3);
    }

    private static void Earlier(JsonObject item, string start, double by)
    {
        foreach (var key in new[] { start, "end", "until" })
            if (item[key] is JsonValue v && v.TryGetValue<double>(out var t)) item[key] = Math.Round(Math.Max(0, t - by), 3);
    }

    /// <summary>Settings that name a scene by its number follow it to its new number (thumbnails).</summary>
    private static void Shift(JsonObject c, Func<int, int?> to)
    {
        if (c["thumbnails"] is not JsonArray thumbnails) return;
        foreach (var t in thumbnails.OfType<JsonObject>())
            if (t["scene"] is JsonValue v && v.TryGetValue<int>(out var n))
            {
                if (to(n) is { } now) t["scene"] = now;
                else t.Remove("scene");
            }
    }
}
