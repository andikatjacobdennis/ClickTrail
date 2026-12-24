using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ClickTrail.Core.Studio;

namespace ClickTrail.Core.Video;

/// <summary>Something that could be tidied in the narration: a long "pause", a "filler" sound, or a filler "word" of the text.</summary>
/// <param name="Scene">The scene, from 1.</param>
/// <param name="From">Where in your recording, in seconds (0 without one).</param>
/// <param name="Word">For a word: which of the narration's words (from 0).</param>
/// <param name="Until">For a word said in the recording of a screen, which is taken out with the picture: where the scene ends in the recording.</param>
public sealed record TidyFinding(int Scene, string Kind, double From, double To, string? Text = null, int? Word = null, double? Until = null);

/// <summary>Looks through narration for long pauses and for words and sounds that say nothing, and takes them out.</summary>
public static class RecordingTidy
{
    /// <summary>What could be tidied, scene by scene.</summary>
    /// <param name="recordings">Your own recording of each scene that has one (by its place, from 0), as it was made.</param>
    public static IReadOnlyList<TidyFinding> Look(VideoComposition c, IReadOnlyDictionary<int, PcmAudio> recordings, double pause = 0.8)
    {
        var found = new List<TidyFinding>();
        var sounds = RecordingEdits.FillersOf(c.Language);
        for (int i = 0; i < c.Scenes.Count; i++)
        {
            if (c.PlaceInFile(i) is not { } number) continue;   // what comes from another file is tidied there
            var words = VoiceMarks.Places(c.Scenes[i].Narration ?? "");
            var fillers = Enumerable.Range(0, words.Count).Where(k => !words[k].Code && RecordingEdits.IsFiller(words[k].Text, sounds)).ToList();
            if (!recordings.TryGetValue(i, out var recording))
            {
                // Sound and picture of a recorded screen belong together: a word leaves with its moment, when that is known.
                var spoken = fillers.Count > 0 && c.Scenes[i].WordTimes is { Count: > 0 } && Footages.Speaks(c, i) && Footages.Of(c, c.Scenes[i]) is { } screen
                    ? (Shown: screen, Clock: SceneClock.For(c.Scenes[i]), Words: SpokenText.Words(c.Scenes[i], screen.To)) : ((ShownFootage Shown, SceneClock? Clock, IReadOnlyList<TimedWord> Words)?)null;
                foreach (int k in fillers)
                {
                    if (spoken is not { } s || s.Words.Count != words.Count) { found.Add(new TidyFinding(number, "word", 0, 0, words[k].Text, k)); continue; }
                    var (from, to) = SpokenText.Stretch(s.Words, k, 1, looked: false);
                    double In(double seen) => Math.Round(s.Shown.From + (s.Clock?.Action(seen) ?? seen), 3);
                    found.Add(new TidyFinding(number, "word", In(from), In(to), words[k].Text, k, s.Shown.To));
                }
                continue;
            }
            var (heard, sound, map) = Heard(c.Scenes[i], recording, c.Voice);
            var said = fillers.Where(k => k < heard.Count).Select(k => { var cut = TranscriptEdit.Cut(heard, k, 1, map); return new TidyFinding(number, "word", cut[0], cut[1], words[k].Text, k); }).ToList();
            found.AddRange(said.Concat(RecordingEdits.Find(sound, pause)
                .Select(f => new TidyFinding(number, f.Kind, Math.Round(map.ToRecording(f.From), 3), Math.Round(map.ToRecording(f.To), 3)))
                .Where(f => !said.Any(w => f.From < w.To && f.To > w.From))).OrderBy(f => f.From));
        }
        return found;
    }

    /// <summary>A recorded scene's words, with when each is heard in its recording without the parts that are cut out of it.</summary>
    private static (IReadOnlyList<TimedWord> Words, PcmAudio Sound, RecordingMap Map) Heard(Scene s, PcmAudio recording, VoiceLayer voice)
    {
        var (sound, map) = RecordingEdits.Cut(recording, s.VoiceCuts);
        if (string.IsNullOrWhiteSpace(s.Narration)) return (Array.Empty<TimedWord>(), sound, map);
        var set = s.WordTimes is { Count: > 0 } times ? WordTime.Moved(times, RecordingEdits.Played(recording, s, voice), map) : null;
        return (SpeechTiming.Words(s.Narration, sound.Seconds, SpeechTiming.Voiced(sound), set), sound, map);
    }

    /// <summary>The second of a recording that lies between a sentence (its number, from 1) and the one after it; null when it cannot be told.</summary>
    public static double? After(Scene s, PcmAudio recording, int sentence, VoiceLayer voice)
    {
        var (words, _, map) = Heard(s, recording, voice);
        int said = Retakes.Sentences(s.Narration).Take(sentence).Sum(x => VoiceMarks.Places(x).Count);
        return said < 1 || said >= words.Count ? null : map.ToRecording((words[said - 1].End + words[said].Start) / 2);
    }

    /// <summary>The composition with what was found taken out: words from its text, sounds and words from the recordings, pauses shortened.</summary>
    /// <param name="timed">Your own recordings of the scenes whose words have times, by the scene's number: the times go along with what is taken out before them.</param>
    /// <param name="voice">How the recordings are played until now.</param>
    public static string Take(string json, IReadOnlyList<TidyFinding> found, double pause, IReadOnlyDictionary<int, PcmAudio>? timed = null, VoiceLayer? voice = null)
    {
        voice ??= new();
        var c = SceneEdits.Read(json);
        var scenes = (JsonArray)c["scenes"]!;
        foreach (var scene in found.GroupBy(f => f.Scene))
        {
            var s = (JsonObject)scenes[scene.Key - 1]!;
            var screen = scene.Where(f => f.Until is not null).ToList();
            if (screen.Count > 0)
            {
                double begins = s["footage"]?["from"] is JsonValue v && v.TryGetValue<double>(out double from) ? from : 0;
                var text = SpokenText.Of(s, s.Deserialize<Scene>(VideoComposition.Json)!, screen[0].Until!.Value);
                foreach (var f in screen) FootageEdits.CutOut(s, f.From - begins, f.To - begins);
                text?.Follow(k => screen.Any(f => f.Word == k));
                continue;
            }
            // The last word first, so the places of the others stay.
            string narration = (string?)s["narration"] ?? "";
            foreach (var w in scene.Where(f => f.Kind == "word").OrderByDescending(f => f.Word)) narration = TranscriptEdit.Without(narration, w.Word!.Value, 1);
            TranscriptEdit.Retell(s, narration);
            var cuts = scene.Where(f => f.Kind != "pause" && f.To > f.From).OrderBy(f => f.From).ToList();
            if (cuts.Count == 0) continue;
            if (s["voiceCuts"] is not JsonArray list) s["voiceCuts"] = list = new JsonArray();
            foreach (var f in cuts) list.Add(new JsonArray(f.From, f.To));
        }
        bool shorter = found.Any(f => f.Kind == "pause");
        if (shorter)
        {
            if (c["voice"] is not JsonObject own) c["voice"] = own = new JsonObject();
            own["longestPause"] = pause;
        }
        var then = new VoiceLayer { RecordingPace = voice.RecordingPace, Denoise = voice.Denoise, LongestPause = shorter ? pause : voice.LongestPause };
        var before = SceneEdits.Read(json);
        foreach (var (number, recording) in timed ?? new Dictionary<int, PcmAudio>())
        {
            if (scenes[number - 1]!["wordTimes"] is not JsonArray set) continue;
            var (was, now) = (RecordingEdits.Played(recording, before["scenes"]![number - 1].Deserialize<Scene>(VideoComposition.Json)!, voice), RecordingEdits.Played(recording, scenes[number - 1].Deserialize<Scene>(VideoComposition.Json)!, then));
            foreach (var w in set.OfType<JsonObject>())
                if (w["at"] is JsonValue v && v.TryGetValue<double>(out double at) && Math.Round(now.ToKept(was.ToRecording(at)), 3) is var moved && Math.Abs(moved - at) > 0.001) w["at"] = moved;
        }
        return JsonPatch.Toward(json, c);
    }

    /// <summary>What was found, for people.</summary>
    public static string Report(IReadOnlyList<TidyFinding> found, double pause, bool recordings)
    {
        if (found.Count == 0) return recordings ? $"Nothing to tidy: no pause over {S(pause)} s, no filler words, and no sound that seems to be one." : "Nothing to tidy: no filler words in the narration. (Pauses and sounds are looked for in your own recordings; this video has none.)";
        var sb = new StringBuilder();
        foreach (var scene in found.GroupBy(f => f.Scene))
        {
            sb.Append("Scene ").Append(scene.Key.ToString(CultureInfo.InvariantCulture)).Append('\n');
            foreach (var f in scene)
                sb.Append("• ").Append(f.Kind switch
                {
                    "pause" => $"at {S(f.From)} s: {S(f.To - f.From)} s more than the {S(pause)} s a pause may last",
                    "filler" => $"at {S(f.From)} s: a sound of {S(f.To - f.From)} s that may be an \"um\" (listen to it first)",
                    _ => $"the word \"{f.Text}\"" + (f.To > f.From ? $", at {S(f.From)} s" : ""),
                }).Append('\n');
        }
        return sb.ToString().TrimEnd();
        static string S(double t) => t.ToString("0.0#", CultureInfo.InvariantCulture);
    }
}
