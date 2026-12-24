using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ClickTrail.Core.Video;

namespace ClickTrail.Core.Studio;

/// <summary>
/// Edits a video by its words: words deleted from a scene's narration are no longer said. With the computer's voice the
/// sentence is spoken anew; in your own recording the same words are cut out, and the recording itself stays as it is.
/// </summary>
public static class TranscriptEdit
{
    /// <summary>
    /// The narration without <paramref name="count"/> of its words from <paramref name="first"/> (from 0) on: a full stop
    /// goes to the word before, a sentence keeps its capital, and marks that would hold nothing go too.
    /// </summary>
    public static string Without(string narration, int first, int count)
    {
        var words = VoiceMarks.Places(narration);
        if (count <= 0 || first < 0 || first >= words.Count) return narration;
        int last = Math.Min(words.Count, first + count) - 1;
        string before = narration[..words[first].From], after = narration[words[last].To..], gone = words[last].Text;
        bool opens = first == 0 || Ends(words[first - 1].Text), closes = Ends(gone);
        // The end of the sentence stays with the words that are left of it.
        if (closes && !opens)
        {
            string stop = Regex.Match(gone, @"[.!?…]+[""'”’)\]]*$").Value;
            before = new Regex(@"[,;:–—-]*(?<marks>[*`]?)\s*$").Replace(before, m => m.Groups["marks"].Value + stop + (after.Length > 0 ? " " : ""), 1);
        }
        string made = before + after;
        made = Regex.Replace(made, @"\*\s*\*|`\s*`", "");
        // The two sides meet with one space; none before a comma or a full stop.
        made = Regex.Replace(made, @"[ \t]{2,}", " ");
        made = Regex.Replace(made, @"[ \t]+([,.;:!?…])", "$1").Trim();
        if (opens && !closes && last + 1 < words.Count)
        {
            var next = VoiceMarks.Places(made);
            if (first < next.Count && !next[first].Code && char.IsLower(made[next[first].From]))
                made = made[..next[first].From] + char.ToUpper(made[next[first].From], System.Globalization.CultureInfo.CurrentCulture) + made[(next[first].From + 1)..];
        }
        return made;
    }

    private static bool Ends(string word) => Regex.IsMatch(word, @"[.!?…][""'”’)\]]*$");

    /// <summary>
    /// The part of a recording that says some of its words: from where the first starts to where the word after them does,
    /// so that the pause before them stays as it was.
    /// </summary>
    /// <param name="words">When each word is said in the sound as it is heard now.</param>
    /// <param name="map">Which part of the recording each moment of that sound is.</param>
    public static double[] Cut(IReadOnlyList<TimedWord> words, int first, int count, RecordingMap map)
    {
        int next = first + count;
        // The last words go with the pause before them instead.
        double from = next < words.Count || first == 0 ? words[first].Start : words[first - 1].End, to = next < words.Count ? words[next].Start : words[^1].End;
        return new[] { Round(map.ToRecording(from)), Round(Math.Max(map.ToRecording(Math.Max(from, to - 0.001)) + 0.001, map.ToRecording(from) + 0.01)) };
    }

    private static double Round(double t) => Math.Round(t, 3);

    /// <summary>
    /// Deletes words of a scene (from 1): from its narration, and from your recording of it when there is one. Times set by
    /// hand for later words move up by what was cut.
    /// </summary>
    /// <param name="heard">For a scene with a recording: its words, timed from when the voice starts, and the recording's map.</param>
    public static void Delete(JsonObject composition, int scene, int first, int count, (IReadOnlyList<TimedWord> Words, RecordingMap Map)? heard = null)
    {
        if (composition["scenes"] is not JsonArray scenes || scene < 1 || scene > scenes.Count || scenes[scene - 1] is not JsonObject s) throw new ArgumentException($"There is no scene {scene}.");
        string narration = Narration(s);
        var places = VoiceMarks.Places(narration);
        if (first < 0 || count < 1 || first + count > places.Count) throw new ArgumentException("Those words are not in the scene.");
        double gone = 0, from = 0;
        if (heard is { } h && h.Words.Count >= first + count)
        {
            var cut = Cut(h.Words, first, count, h.Map);
            (from, gone) = (h.Map.ToKept(cut[0]), h.Map.ToKept(cut[1]) - h.Map.ToKept(cut[0]));
            if (s["voiceCuts"] is not JsonArray cuts) s["voiceCuts"] = cuts = new JsonArray();
            cuts.Add(new JsonArray(cut[0], cut[1]));
        }
        if (s["wordTimes"] is JsonArray set)
        {
            var deleted = places.Skip(first).Take(count).Select(w => Plain(w.Text)).ToHashSet();
            foreach (var w in set.OfType<JsonObject>().ToList())
            {
                string word = w["word"] is JsonValue wv && wv.TryGetValue<string>(out var said) ? said : "";
                int which = w["occurrence"] is JsonValue ov && ov.TryGetValue<int>(out int n) ? n : 1;
                int at = Enumerable.Range(0, places.Count).Where(k => Plain(places[k].Text) == Plain(word)).Skip(which - 1).DefaultIfEmpty(-1).First();
                if (at >= first && at < first + count) { set.Remove(w); continue; }
                if (at >= first + count && w["at"] is JsonValue av && av.TryGetValue<double>(out double t)) w["at"] = Round(Math.Max(0, t - gone));
                // One said more than once keeps its place among those that are left.
                int earlier = Enumerable.Range(first, count).Count(k => Plain(places[k].Text) == Plain(word));
                if (at >= first + count && earlier > 0) { if (which - earlier > 1) w["occurrence"] = which - earlier; else w.Remove("occurrence"); }
            }
            if (set.Count == 0) s.Remove("wordTimes");
        }
        string left = Without(narration, first, count);
        if (left.Length > 0) s["narration"] = left;
        else s.Remove("narration");
    }

    /// <summary>
    /// Gives a scene another text. The times that are set for its words go along: a word that is only put right keeps its time, one that is gone loses it, and one
    /// that is said more than once is counted anew.
    /// </summary>
    public static void Retell(JsonObject scene, string text)
    {
        string before = Narration(scene);
        if (string.IsNullOrWhiteSpace(text)) scene.Remove("narration"); else scene["narration"] = text;
        Carry(scene, before);
    }

    /// <summary>The same for a whole composition in whose texts words were replaced.</summary>
    /// <param name="before">The file as it was.</param>
    /// <param name="after">The file with the new words; it has the same scenes.</param>
    public static string Carry(string before, string after)
    {
        var (was, now) = (SceneEdits.Read(before), SceneEdits.Read(after));
        bool any = false;
        foreach (var (a, b) in ((was["scenes"] as JsonArray) ?? new()).Zip((now["scenes"] as JsonArray) ?? new()))
        {
            if (a is not JsonObject old || b is not JsonObject scene || old["wordTimes"] is not JsonArray set || Narration(old) == Narration(scene)) continue;
            scene["wordTimes"] = set.DeepClone();
            Carry(scene, Narration(old));
            any = true;
        }
        return any ? JsonPatch.Toward(after, now) : after;
    }

    /// <param name="before">The text the scene had when its times were set.</param>
    private static void Carry(JsonObject scene, string before)
    {
        if (scene["wordTimes"] is not JsonArray set) return;
        List<string> Words(string text) => VoiceMarks.Places(text).Select(w => w.Text).ToList();
        var (was, now) = (Words(before), Words(Narration(scene)));
        var (old, said, became) = (new SaidWords(was), new SaidWords(now), Became(was, now));
        foreach (var w in set.OfType<JsonObject>().ToList())
        {
            string word = w["word"] is JsonValue v && v.TryGetValue<string>(out var named) ? named : "";
            int which = w["occurrence"] is JsonValue o && o.TryGetValue<int>(out int n) ? n : 1;
            if (old.Place(word, which) is not { } place) continue;   // it was not said before either
            int at = became[place], nth = at < 0 ? 0 : said.Which(word, at);
            if (at >= 0 && nth == 0 && (nth = said.Which(now[at], at)) > 0) w["word"] = LessonSchedule.Bare(now[at]);
            if (nth == 0) set.Remove(w);
            else if (nth == 1) w.Remove("occurrence");
            else if (nth != which) w["occurrence"] = nth;
        }
        if (set.Count == 0) scene.Remove("wordTimes");
    }

    /// <summary>Which word of a new text each word of the old one is; −1 for one that is gone. When less than half of the words are found again it is another text.</summary>
    private static int[] Became(IReadOnlyList<string> was, IReadOnlyList<string> now)
    {
        var which = SpokenWords.Align(was, now);
        if (was.Count != now.Count && which.Count(k => k >= 0) < Math.Min(was.Count, now.Count) * SpokenScenes.Enough) { Array.Fill(which, -1); return which; }
        for (int i = 0; i < which.Length; i++)
        {
            if (which[i] >= 0) continue;
            int end = i;
            while (end < which.Length && which[end] < 0) end++;
            int from = i == 0 ? 0 : which[i - 1] + 1, to = end < which.Length ? which[end] : now.Count;
            // As many words stand in their place: each of them was put right. Otherwise the first of them begins where the first of the new ones does.
            for (int k = i; k < end; k++) if (to - from == end - i || k == i && to > from) which[k] = from + k - i;
            i = end;
        }
        return which;
    }

    private static string Narration(JsonObject scene) => scene["narration"] is JsonValue v && v.TryGetValue<string>(out var text) ? text : "";

    /// <summary>A word as it is compared where its time is looked up.</summary>
    private static string Plain(string word) => LessonSchedule.Plain(word);

    /// <summary>
    /// Sets when a word of a scene is said (seconds from when its voice starts): "wordTimes" gets it, or loses it when
    /// <paramref name="at"/> is null.
    /// </summary>
    public static void SetTime(JsonObject composition, int scene, int word, double? at)
    {
        if (composition["scenes"] is not JsonArray scenes || scene < 1 || scene > scenes.Count || scenes[scene - 1] is not JsonObject s) throw new ArgumentException($"There is no scene {scene}.");
        var places = VoiceMarks.Places(Narration(s));
        if (word < 0 || word >= places.Count) throw new ArgumentException("That word is not in the scene.");
        string plain = Plain(places[word].Text);
        int which = Enumerable.Range(0, word + 1).Count(k => Plain(places[k].Text) == plain);
        if (s["wordTimes"] is not JsonArray set) s["wordTimes"] = set = new JsonArray();
        var old = set.OfType<JsonObject>().FirstOrDefault(w => Plain((string?)w["word"] ?? "") == plain && (w["occurrence"] is JsonValue ov && ov.TryGetValue<int>(out int n) ? n : 1) == which);
        if (at is { } t)
        {
            if (old is null)
            {
                old = new JsonObject { ["word"] = LessonSchedule.Bare(places[word].Text) };
                if (which > 1) old["occurrence"] = which;
                set.Add(old);
            }
            old["at"] = Round(t);
        }
        else if (old is not null) set.Remove(old);
        if (set.Count == 0) s.Remove("wordTimes");
    }
}
