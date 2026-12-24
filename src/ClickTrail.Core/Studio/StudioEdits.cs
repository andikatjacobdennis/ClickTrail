using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ClickTrail.Core.Video;
using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Core.Studio;

/// <summary>What dragging, trimming and deleting on the timeline writes into the composition's file.</summary>
public static class StudioEdits
{
    /// <summary>The shortest a scene can be made.</summary>
    public const double Shortest = 0.5;

    /// <summary>A time or a place as it is written into the file.</summary>
    public static double Round(double t, int digits = 2) => Math.Round(t, digits);

    /// <summary>A length as it is written into the file, never longer than it is: a scene lasts whole pictures, and a hundredth too much would make it one longer.</summary>
    public static double Under(double t) => Math.Floor(t * 100 + 1e-6) / 100;

    /// <summary>A scene's length as it is written into the file: the nearest number of whole pictures.</summary>
    public static double Pictures(double t, int fps) => Under(Math.Round(t * fps) / fps);

    // ------------------------------------------------------------------ places in the file

    /// <summary>The part of a composition at a path such as "scenes[2].table.steps[0]"; null when there is none.</summary>
    public static JsonNode? Find(JsonNode? root, string path)
    {
        foreach (Match m in Regex.Matches(path, @"[^.\[\]]+|\[(\d+)\]"))
            root = m.Groups[1].Success ? root is JsonArray list && int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) is var k && k < list.Count ? list[k] : null
                : root is JsonObject o ? o[m.Value] : null;
        return root;
    }

    /// <summary>The object at a path; a point or a line written as its text alone becomes an object with that text.</summary>
    private static JsonObject Object(JsonObject c, string path)
    {
        var node = Find(c, path);
        if (node is JsonObject o) return o;
        if (node is JsonValue v && v.TryGetValue<string>(out var text) && node.Parent is JsonArray list)
        {
            var made = new JsonObject { [path.Contains(".math[", StringComparison.Ordinal) ? "tex" : "text"] = text };
            list[list.IndexOf(node)] = made;
            return made;
        }
        throw new ArgumentException($"There is nothing at {path}.");
    }

    private static JsonObject Scene(JsonObject c, int scene) =>
        c["scenes"] is JsonArray scenes && scene >= 1 && scene <= scenes.Count && scenes[scene - 1] is JsonObject s ? s : throw new ArgumentException($"There is no scene {scene}.");

    // ------------------------------------------------------------------ moments

    /// <summary>
    /// How a moment is written that was dragged to <paramref name="action"/> (seconds of the scene's action): with the word
    /// it was put on; as before with its word or marker, so many seconds after it; else in seconds.
    /// </summary>
    public static JsonNode Moment(JsonNode? before, double action, HeardWords words, double near = 0.02)
    {
        action = Math.Max(0, action);
        for (int k = 0; k < words.Count; k++)
            if (Math.Abs(words[k].Start - action) <= near && LessonSchedule.Plain(words[k].Text) is { Length: > 0 } plain)
            {
                int which = words.Take(k + 1).Count(w => LessonSchedule.Plain(w.Text) == plain);
                var word = new JsonObject { ["word"] = plain };
                if (which > 1) word["occurrence"] = which;
                return word;
            }
        if (StudioTimeline.Read(before) is { } m && (m.Word is not null || m.Marker is not null))
        {
            var bare = new Moment { Word = m.Word, Marker = m.Marker, Occurrence = m.Occurrence };
            if (LessonSchedule.Time(bare, words) is { } from)
            {
                var made = before as JsonObject is { } old ? (JsonObject)old.DeepClone() : new JsonObject { ["word"] = m.Word };
                made.Remove("snap");
                made.Remove("after");
                if (Round(action - from) is not 0 and var after) made["after"] = after;
                return made;
            }
        }
        return JsonValue.Create(Round(action));
    }

    /// <summary>Puts something on the timeline at another time (seconds of the video), with its end when it has one of its own.</summary>
    public static void Move(JsonObject c, StudioItem item, double to, CompositionTimeline t)
    {
        if (item.Word is { } word)
        {
            TranscriptEdit.SetTime(c, item.Scene, word, Math.Max(0, to - t.Starts[item.Place] - t.VoiceStart(item.Place)));
            return;
        }
        if (item.Path is null || item.StartKey is null) throw new ArgumentException("This cannot be moved.");
        var text = Spoken(c, item, t);
        var o = Object(c, item.Path);
        double local = Math.Clamp(to - t.Starts[item.Place], 0, t.Lengths[item.Place]), by = to - item.Start;
        double action = item.Track == StudioTrack.Sounds ? local : t.ActionTime(item.Place, local);
        // Times that are plain numbers stay numbers; others may follow a word.
        o[item.StartKey] = item.StartKey == "at" && item.Track is not StudioTrack.Sounds && !item.Path.Contains(".freezes[", StringComparison.Ordinal) || item.StartKey is not ("at" or "start")
            ? Moment(o[item.StartKey], action, t.Heard(item.Place)) : Round(action);
        foreach (var name in new[] { "end", "until" })
            if (o[name] is { } end && item.StartKey is "at" or "start" && o[name] is JsonValue v && v.TryGetValue<double>(out double was)) o[name] = Round(Math.Max(0, was + by));
        text?.Follow();
    }

    /// <summary>The text of a recorded screen that has to follow when a part that is played faster or stopped is changed; null for anything else.</summary>
    private static SpokenText? Spoken(JsonObject c, StudioItem item, CompositionTimeline? t) =>
        t is not null && item.Path is { } path && new[] { ".speedUps[", ".freezes[" }.Any(list => path.Contains(list, StringComparison.Ordinal)) ? SpokenText.Of(c, item.Scene, t, item.Place) : null;

    /// <summary>Makes something on the timeline end at another time (seconds of the video).</summary>
    public static void Stretch(JsonObject c, StudioItem item, double to, CompositionTimeline t)
    {
        if (item.Path is null || item.EndKey is null) throw new ArgumentException("The end of this cannot be moved.");
        to = Math.Max(item.Start + 0.05, to);
        if (item.Track == StudioTrack.Scenes) { Trims.Ripple(c, item.Scene, to - item.Start, t); return; }
        var text = Spoken(c, item, t);
        var o = Object(c, item.Path);
        double local = to - t.Starts[item.Place];
        if (item.EndKey == "seconds") o["seconds"] = Round(to - item.Start);
        // To the end of its scene and past it: it stays until the scene is over.
        else if (local >= t.Lengths[item.Place] - 0.01) o.Remove(item.EndKey);
        else o[item.EndKey] = item.EndKey == "until" ? Moment(o["until"], t.ActionTime(item.Place, local), t.Heard(item.Place)) : Round(t.ActionTime(item.Place, local));
        text?.Follow();
    }

    // ------------------------------------------------------------------ markers

    /// <summary>A marker at a time of the video; its name is free in its scene. Returns the name.</summary>
    public static string AddMarker(JsonObject c, double at, CompositionTimeline t, string? note = null, string? name = null)
    {
        var (place, local) = t.At(at);
        if (t.NumberOf(place) is not { } number) throw new ArgumentException("This card is made by ClickTrail and cannot hold a marker.");
        var s = Scene(c, number);
        if (s["markers"] is not JsonArray markers) s["markers"] = markers = new JsonArray();
        var taken = markers.OfType<JsonObject>().Select(m => ((string?)m["name"])?.ToLowerInvariant()).ToHashSet();
        name ??= Enumerable.Range(1, 10_000).Select(k => T($"marker {k}")).First(n => !taken.Contains(n));
        var made = new JsonObject { ["name"] = name, ["at"] = Moment(null, t.ActionTime(place, local), t.Heard(place)) };
        if (!string.IsNullOrWhiteSpace(note)) made["note"] = note.Trim();
        markers.Add(made);
        return name;
    }

    // ------------------------------------------------------------------ splitting and joining

    /// <summary>
    /// Splits the scene at a time of the video in two: after the sentence that ends nearest to it, so that no word is cut;
    /// a silent scene just there. The second half follows with a hard cut, so nothing is seen of it until one of the two is
    /// changed. Of your own recording each half says its part. Returns where it was split, in seconds of the video.
    /// </summary>
    /// <param name="recordings">Which part of your own recording each moment of a scene's voice is, by the scene's place.</param>
    /// <param name="after">Only after this sentence (from 1) of the scene that is there; null for the one that ends nearest.</param>
    public static double SplitAt(JsonObject c, double at, CompositionTimeline t, IReadOnlyDictionary<int, RecordingMap>? recordings = null, int? after = null)
    {
        var (place, local) = t.At(at);
        if (t.NumberOf(place) is not { } number) throw new ArgumentException("This card is made by ClickTrail and cannot be split.");
        var s = Scene(c, number);
        var words = t.NarrationWords(place);
        var sentences = Retakes.Sentences(s["narration"] is JsonValue v && v.TryGetValue<string>(out var text) ? text : null);
        var map = recordings?.GetValueOrDefault(place);
        // A voice recorded with the screen is parted with its picture, in the pause.
        bool recorded = Footages.Speaks(t.Composition, place), looked = !recorded || t.VoicedIn(place) is not null;
        int sentence = 0;
        double cut = local, begins = local, far = double.MaxValue;
        for (int k = 1, said = 0; k < sentences.Count; k++)
        {
            said += VoiceMarks.Places(sentences[k - 1]).Count;
            if (said < 1 || said >= words.Count || after is { } asked && k != asked) continue;
            // Between the last word of one sentence and the first of the next.
            double between = (SpeechTiming.Ends(words[said - 1], looked) + words[said].Start) / 2;
            if (Math.Abs(between - local) < far) (far, sentence, cut, begins) = (Math.Abs(between - local), k, between, map is null ? words[said].Start : between);
        }
        if (sentences.Count == 0 && (local < 0.2 || local > t.Lengths[place] - 0.2)) throw new ArgumentException("That is too near to the scene's start or end to split it. Move the playhead into the scene.");
        var spoken = SpokenText.Of(c, number, t, place);
        SceneEdits.Split(c, number, after ?? sentence, t.ActionTime(place, recorded ? cut : begins), recorded);
        spoken?.Split(s, Scene(c, number + 1));
        Scene(c, number + 1)["transition"] = "cut";
        if (map is not null) CutRecording(c, number, map.ToRecording(cut - t.VoiceStart(place)));
        return t.Starts[place] + cut;
    }

    /// <summary>After a scene with your own recording was split: the first half says it up to a second of the recording, the other from there.</summary>
    public static void CutRecording(JsonObject c, int scene, double at)
    {
        void Leave(JsonObject half, double from, double to)
        {
            if (half["voiceCuts"] is not JsonArray cuts) half["voiceCuts"] = cuts = new JsonArray();
            cuts.Add(new JsonArray(Round(from, 3), Round(to, 3)));
        }
        Leave(Scene(c, scene), at, 36_000);
        Leave(Scene(c, scene + 1), 0, at);
        if (Scene(c, scene)["recordedAs"] is null && Scene(c, scene)["narrationFile"] is null) Scene(c, scene + 1)["recordedAs"] = scene;
    }

    /// <summary>
    /// Joins a scene with the one after it. Two halves of one recording are one again; two scenes with recordings of their
    /// own cannot be joined, as a scene has one.
    /// </summary>
    public static void JoinNext(JsonObject c, int scene, CompositionTimeline t)
    {
        int i = Enumerable.Range(0, t.Composition.Scenes.Count).FirstOrDefault(k => t.NumberOf(k) == scene, -1);
        if (i < 0 || i + 1 >= t.Composition.Scenes.Count || t.NumberOf(i + 1) != scene + 1) throw new ArgumentException("There is no scene of yours after this one to join it with.");
        var (a, b) = (Scene(c, scene), Scene(c, scene + 1));
        var (first, second) = (t.Composition.RecordingParts(i), t.Composition.RecordingParts(i + 1));
        JsonArray? cuts = null;
        if (first.Count + second.Count > 0)
        {
            bool one = first.Count == second.Count && first.SelectMany(p => p.Takes).Select(x => x.Path).SequenceEqual(second.SelectMany(p => p.Takes).Select(x => x.Path), StringComparer.OrdinalIgnoreCase);
            if (!one) throw new ArgumentException($"Scenes {scene} and {scene + 1} have recordings of their own, and a scene has one. Join them by recording the words of both anew in one of them, and take the other out.");
            // What neither of them says stays out.
            cuts = new JsonArray(Both(t.Composition.Scenes[i].VoiceCuts, t.Composition.Scenes[i + 1].VoiceCuts).Select(x => (JsonNode)new JsonArray(Round(x.From, 3), Round(x.To, 3))).ToArray());
        }
        bool Speaks(int k) => !string.IsNullOrWhiteSpace(t.Composition.Scenes[k].Narration);
        double length = t.ActionTime(i, t.Lengths[i]), over = length;
        // The second's words follow the first's at once, not after its pause.
        if (Speaks(i) && Speaks(i + 1) && t.NarrationWords(i) is { Count: > 0 } said) over = t.ActionTime(i, said[^1].End + 0.2) - t.VoiceStart(i + 1);
        else if (Speaks(i + 1) && !Footages.Speaks(t.Composition, i)) a["narrationStart"] = Round(t.Lengths[i] + t.VoiceStart(i + 1));
        var (mine, next) = (SpokenText.Of(c, scene, t, i), SpokenText.Of(c, scene + 1, t, i + 1));
        SceneEdits.Join(c, scene, Math.Max(0, over), first.Count > 0 && t.NarrationSeconds.TryGetValue(i, out double voice) ? voice : null);
        SpokenText.Join(a, mine, next);
        if (first.Count == 0) return;
        if (cuts is { Count: > 0 }) a["voiceCuts"] = cuts; else a.Remove("voiceCuts");
    }

    /// <summary>The stretches that are in both lists.</summary>
    private static IEnumerable<(double From, double To)> Both(IReadOnlyList<double[]>? a, IReadOnlyList<double[]>? b)
    {
        foreach (var x in a ?? Array.Empty<double[]>())
            foreach (var y in b ?? Array.Empty<double[]>())
                if (Math.Max(x[0], y[0]) is var from && Math.Min(x[1], y[1]) is var to && to > from + 0.005) yield return (from, to);
    }

    // ------------------------------------------------------------------ taking out

    /// <summary>
    /// Takes words out of a scene: out of its text, and out of the recorded voice that says them. Your own recording loses the words; a recorded screen, whose sound
    /// and picture belong together, the moment in which they are said.
    /// </summary>
    /// <param name="first">The first of the words, from 0.</param>
    /// <param name="recordings">Which part of your own recording each moment of a scene's voice is, by the scene's place.</param>
    public static void DeleteWords(JsonObject c, int scene, int first, int count, CompositionTimeline t, IReadOnlyDictionary<int, RecordingMap>? recordings = null)
    {
        int i = Enumerable.Range(0, t.Composition.Scenes.Count).FirstOrDefault(k => t.NumberOf(k) == scene, -1);
        var said = i < 0 ? Array.Empty<TimedWord>() : t.NarrationWords(i);
        if (i >= 0 && first >= 0 && count > 0 && first + count <= said.Count && SpokenText.Of(c, scene, t, i) is { } text)
        {
            var (from, to) = SpokenText.Stretch(said, first, count, t.VoicedIn(i) is not null);
            FootageEdits.CutOut(Scene(c, scene), t.ActionTime(i, Math.Max(0, from)), t.ActionTime(i, to));
            text.Follow(k => k >= first && k < first + count);
            return;
        }
        double voice = i < 0 ? 0 : t.VoiceStart(i);
        TranscriptEdit.Delete(c, scene, first, count, i >= 0 && recordings?.GetValueOrDefault(i) is { } map ? (said.Select(w => w with { Start = w.Start - voice, End = w.End - voice }).ToList(), map) : null);
    }

    /// <summary>Takes something out of the file: an overlay, a sound, a marker, an element, a step. An empty list goes with it.</summary>
    public static void Remove(JsonObject c, StudioItem item, CompositionTimeline? t = null)
    {
        if (item.Track == StudioTrack.Scenes) { SceneEdits.Remove(c, item.Scene); return; }
        if (item.Word is { } word) { if (t is null) TranscriptEdit.Delete(c, item.Scene, word, 1); else DeleteWords(c, item.Scene, word, 1, t); return; }
        if (item.Path is null || Find(c, item.Path) is not { } node) throw new ArgumentException("This cannot be taken out.");
        var spoken = Spoken(c, item, t);
        if (node.Parent is JsonArray list)
        {
            list.Remove(node);
            if (list.Count == 0 && list.Parent is JsonObject holder) holder.Remove(list.GetPropertyName());
        }
        else if (node is JsonObject o && item.StartKey is { } key) o.Remove(key);
        spoken?.Follow();
    }

    /// <summary>
    /// Ripple delete: takes a stretch of the video out and closes the gap. Whole scenes in it go; of a scene that is only
    /// partly in it, the words said there go (from your own recording too). Returns what was done, in words.
    /// </summary>
    /// <param name="recordings">Which part of your own recording each moment of a scene's voice is, by the scene's place.</param>
    public static string DeleteRange(JsonObject c, double from, double to, CompositionTimeline t, IReadOnlyDictionary<int, RecordingMap>? recordings = null)
    {
        if (to <= from) throw new ArgumentException("Nothing is marked.");
        int scenes = 0, words = 0, parts = 0;
        // From the last to the first, so the numbers of the ones before stay right.
        for (int i = t.Composition.Scenes.Count - 1; i >= 0; i--)
        {
            double start = t.Starts[i], end = start + t.Lengths[i];
            if (t.NumberOf(i) is not { } number || end <= from + 0.01 || start >= to - 0.01) continue;
            if (from <= start + 0.05 && to >= end - 0.05)
            {
                if (((JsonArray)c["scenes"]!).Count == 1) throw new ArgumentException("A video needs at least one scene.");
                SceneEdits.Remove(c, number);
                scenes++;
                continue;
            }
            // Words whose middle is in the stretch.
            var said = t.NarrationWords(i);
            var gone = Enumerable.Range(0, said.Count).Where(k => (said[k].Start + said[k].End) / 2 is var middle && middle >= from - start && middle < to - start).ToList();
            var spoken = SpokenText.Of(c, number, t, i);
            if (gone.Count > 0 && spoken is null)
            {
                double voice = t.VoiceStart(i);
                var heard = recordings?.GetValueOrDefault(i) is { } map ? (said.Select(w => w with { Start = w.Start - voice, End = w.End - voice }).ToList(), map) : ((IReadOnlyList<TimedWord>, RecordingMap)?)null;
                TranscriptEdit.Delete(c, number, gone[0], gone.Count, heard);
                words += gone.Count;
            }
            if (t.FootageOf(i) is not null)
            {
                // A recorded screen loses the stretch itself: picture, pointer and sound.
                FootageEdits.CutOut(Scene(c, number), t.ActionTime(i, Math.Max(0, from - start)), t.ActionTime(i, Math.Min(to, end) - start));
                words += spoken?.Follow() ?? 0;
                parts++;
            }
            else if (said.Count == 0)
            {
                // A silent scene is made shorter by what is marked of it.
                double less = Math.Min(to, end) - Math.Max(from, start);
                Trims.Ripple(c, number, Math.Max(Shortest, t.Lengths[i] - less), t);
            }
        }
        return (scenes, words) switch
        {
            (0, 0) => parts > 0 ? T("Cut out") : T("Made shorter"),
            (_, 0) => T(scenes, "1 scene deleted", $"{scenes} scenes deleted"),
            (0, _) => T(words, "1 word deleted", $"{words} words deleted"),
            _ => T($"{T(scenes, "1 scene", $"{scenes} scenes")} and {T(words, "1 word", $"{words} words")} deleted"),
        };
    }
}

/// <summary>The trims an editor knows: ripple, roll, slip and slide.</summary>
public static class Trims
{
    private static JsonObject Scene(JsonObject c, int scene) => (JsonObject)((JsonArray)c["scenes"]!)[scene - 1]!;

    private static int Place(CompositionTimeline t, int scene) =>
        Enumerable.Range(0, t.Composition.Scenes.Count).Where(i => t.NumberOf(i) == scene).DefaultIfEmpty(-1).First() is >= 0 and var i ? i : throw new ArgumentException($"There is no scene {scene}.");

    /// <summary>When a scene's voice has ended, in seconds into it (0 for a scene without one).</summary>
    private static double VoiceEnd(CompositionTimeline t, int i) => t.NarrationSeconds.TryGetValue(i, out double said) && !string.IsNullOrWhiteSpace(t.Composition.Scenes[i].Narration) ? t.VoiceStart(i) + said : 0;

    /// <summary>
    /// Ripple: a scene becomes longer or shorter and all that comes after moves along. Shorter than its voice and the pause
    /// after it, the pause gives way; no scene is shorter than its voice or its steps.
    /// </summary>
    public static void Ripple(JsonObject c, int scene, double length, CompositionTimeline t)
    {
        int i = Place(t, scene);
        var s = Scene(c, scene);
        length = Math.Clamp(length, StudioEdits.Shortest, VideoComposition.MaxSceneSeconds);
        if (t.FootageOf(i) is { } shown)
        {
            var spoken = SpokenText.Of(c, scene, t, i);
            FootageEdits.End(s, shown, t.ActionTime(i, Math.Min(length, t.Lengths[i])), Math.Max(0, length - t.Lengths[i]));
            spoken?.Follow();
            return;
        }
        double voice = VoiceEnd(t, i), pause = t.Composition.Scenes[i].PauseAfter ?? t.Composition.Voice.Pause;
        s["seconds"] = StudioEdits.Pictures(length, t.Composition.Canvas.Fps);
        if (voice > 0 && length < voice + pause) s["pauseAfter"] = StudioEdits.Under(Math.Max(0, length - voice));
    }

    /// <summary>How far a cut moves: the nearest number of whole pictures between <paramref name="least"/> and <paramref name="most"/>, so that the video stays as long as it is.</summary>
    private static double Step(double by, double least, double most, CompositionTimeline t)
    {
        int fps = t.Composition.Canvas.Fps;
        double pictures = Math.Round(Math.Clamp(by, least, most) * fps);
        if (pictures / fps < least - 1e-6) pictures++;
        if (pictures / fps > most + 1e-6) pictures--;
        return pictures / fps;
    }

    /// <summary>
    /// Roll: the cut between a scene and the next moves; the video stays as long as it is, and every word stays where it is
    /// heard. A voice then starts before its picture, or goes on over the next one. Returns how far the cut could move.
    /// </summary>
    public static double Roll(JsonObject c, int scene, double by, CompositionTimeline t)
    {
        int i = Place(t, scene);
        if (i + 1 >= t.Composition.Scenes.Count || t.NumberOf(i + 1) != scene + 1) throw new ArgumentException("There is no scene of yours after this one, so its end cannot be rolled.");
        var (a, b) = (Scene(c, scene), Scene(c, scene + 1));
        if (t.FootageOf(i) is not null || t.FootageOf(i + 1) is not null)
        {
            var (mine, next) = (SpokenText.Of(c, scene, t, i), SpokenText.Of(c, scene + 1, t, i + 1));
            by = FootageEdits.Roll(a, b, by, t, i);
            SpokenText.Follow(mine, next);
            return by;
        }
        double first = t.Lengths[i], second = t.Lengths[i + 1], endOfA = VoiceEnd(t, i), startOfB = t.VoiceStart(i + 1);
        bool speaks = VoiceEnd(t, i + 1) != 0;
        by = Step(by, Math.Max(StudioEdits.Shortest - first, endOfA > 0 ? endOfA - 5 - first : double.NegativeInfinity), Math.Min(second - StudioEdits.Shortest, speaks ? startOfB + 5 : double.PositiveInfinity), t);
        a["seconds"] = StudioEdits.Pictures(first + by, t.Composition.Canvas.Fps);
        b["seconds"] = StudioEdits.Pictures(second - by, t.Composition.Canvas.Fps);
        if (speaks)
        {
            double start = StudioEdits.Round(startOfB - by);
            b.Remove("voiceEarly");
            if (start < 0) b["voiceEarly"] = -start;
            else b["narrationStart"] = start;
        }
        if (endOfA > 0)
        {
            // Rather a hundredth too much than too little: the scene would have to wait for its voice, a whole picture long.
            double over = Math.Ceiling((endOfA - first - by) * 100 - 1e-6) / 100;
            if (over > 0) a["voiceCarry"] = over; else a.Remove("voiceCarry");
        }
        return by;
    }

    /// <summary>Slide: a scene moves between its neighbours; the one before gets longer (or shorter), the one after the other way round.</summary>
    public static double Slide(JsonObject c, int scene, double by, CompositionTimeline t)
    {
        int i = Place(t, scene);
        if (i == 0 || i + 1 >= t.Composition.Scenes.Count || t.NumberOf(i - 1) != scene - 1 || t.NumberOf(i + 1) != scene + 1)
            throw new ArgumentException("A scene slides between two scenes of yours; this one has none before or after it.");
        // Neither neighbour can be shorter than its voice.
        double before = t.Lengths[i - 1], after = t.Lengths[i + 1];
        by = Step(by, Math.Max(StudioEdits.Shortest, VoiceEnd(t, i - 1)) - before, after - Math.Max(StudioEdits.Shortest, VoiceEnd(t, i + 1)), t);
        Ripple(c, scene - 1, before + by, t);
        Ripple(c, scene + 1, after - by, t);
        return by;
    }

    /// <summary>
    /// Slip: another part of a clip is shown in the same place, for as long as before. <paramref name="path"/> is the part
    /// of the file with the clip's "play" (an element). Returns how far it could go.
    /// </summary>
    /// <param name="length">How long the clip's file is, when known.</param>
    public static double Slip(JsonObject c, string path, double by, double? length = null)
    {
        if (StudioEdits.Find(c, path) is not JsonObject o || o["clip"] is null) throw new ArgumentException("Only a video clip can be slipped.");
        if (o["play"] is not JsonObject play) o["play"] = play = new JsonObject();
        double from = play["from"] is JsonValue f && f.TryGetValue<double>(out double x) ? x : 0;
        double? to = play["to"] is JsonValue e && e.TryGetValue<double>(out double y) ? y : null;
        by = Math.Max(-from, by);
        if (length is { } whole) by = Math.Min(by, Math.Max(0, whole - (to ?? from + 0.5)));
        play["from"] = StudioEdits.Round(from + by);
        if (to is { } end) play["to"] = StudioEdits.Round(end + by);
        return by;
    }
}
