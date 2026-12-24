using System.Text.Json;
using System.Text.Json.Nodes;
using ClickTrail.Core.Video;

namespace ClickTrail.Core.Studio;

/// <summary>
/// The text of a scene that plays the voice recorded with its screen, each word with the moment of the recording at which it is said. After an edit that
/// changes what the scene shows of the recording, the text follows: words that are no longer heard leave it, and the others keep their moments.
/// </summary>
internal sealed class SpokenText
{
    /// <summary>A word, its times in seconds of the recording.</summary>
    /// <param name="Was">When it began, in seconds of the scene it was in before the edit.</param>
    /// <param name="Left">How long that scene went on from then.</param>
    /// <param name="Heard">It could be heard before the edit.</param>
    /// <param name="Set">The time that is set for it in the file, and the words it is set for.</param>
    private sealed record Word(string Text, double Start, double Middle, double Was, double Left, bool Heard, (string Named, double At)? Set);

    /// <summary>What a scene plays of its recording, as its file says.</summary>
    private sealed class Played
    {
        private readonly double _from;
        private readonly SceneClock? _clock;
        private readonly IReadOnlyList<(double Seen, double At, double Seconds)> _heard;

        /// <param name="end">Where the recording ends, for a scene that shows it to its end.</param>
        public Played(JsonObject scene, double end)
        {
            var footage = scene["footage"] as JsonObject;
            _from = Number(footage?["from"]) ?? 0;
            var own = new JsonObject();
            foreach (var name in new[] { "cuts", "speedUps", "freezes", "timeCurve" }) if (scene[name] is { } set) own[name] = set.DeepClone();
            _clock = SceneClock.For(own.Deserialize<Scene>(VideoComposition.Json)!);
            var shown = new ShownFootage(new ScreenRecording(), _from, Math.Max(_from, Number(footage?["to"]) ?? end), Math.Max(0, Number(footage?["hold"]) ?? 0));
            (_heard, Lasts) = (FootageSound.Heard(shown, _clock), shown.Lasts(_clock));
        }

        /// <summary>How long the scene is.</summary>
        public double Lasts { get; }

        public bool Hears(double at) => _heard.Any(h => at >= h.At - 1e-6 && at < h.At + h.Seconds);
        public double Seen(double at) => Math.Max(0, _clock?.Seen(at - _from) ?? at - _from);

        /// <summary>The moment of the recording that is seen at a time. Where a part is cut out, that is what comes after it: a word that begins there was not cut away.</summary>
        public double At(double seen)
        {
            const double just = 0.002;
            return _from + (_clock?.Action(seen + just) - just ?? seen);
        }
    }

    private readonly JsonObject _scene;
    private readonly string _clip;
    private readonly double _end;
    private readonly List<Word> _words;

    /// <param name="looked">Where in the voice somebody speaks is known, so that the ends of the words are right too.</param>
    private SpokenText(JsonObject scene, string clip, double end, IReadOnlyList<TimedWord> words, bool looked)
    {
        (_scene, _clip, _end) = (scene, clip, end);
        var played = new Played(scene, end);
        var set = new Dictionary<int, (string, double)>();
        var said = new SaidWords(words.Select(w => w.Text));
        foreach (var w in (scene["wordTimes"] as JsonArray)?.OfType<JsonObject>() ?? Array.Empty<JsonObject>())
            if (w["word"]?.ToString() is { Length: > 0 } word && Number(w["at"]) is { } at && said.Place(word, (int)(Number(w["occurrence"]) ?? 1)) is { } which)
                set[which] = (word, played.At(at));
        _words = words.Select((w, k) => (Word: w, Middle: played.At((w.Start + SpeechTiming.Ends(w, looked)) / 2), Set: set.TryGetValue(k, out var own) ? own : ((string, double)?)null))
            .Select(w => new Word(w.Word.Text, played.At(w.Word.Start), w.Middle, w.Word.Start, played.Lasts - w.Word.Start, played.Hears(w.Middle), w.Set)).ToList();
    }

    private static double? Number(JsonNode? node) => node is JsonValue v && v.TryGetValue<double>(out double x) ? x : null;
    private static string Narration(JsonObject scene) => scene["narration"] is JsonValue v && v.TryGetValue<string>(out var text) ? text : "";
    private static JsonObject Scene(JsonObject c, int number) => (JsonObject)((JsonArray)c["scenes"]!)[number - 1]!;

    /// <summary>
    /// The text of a scene before it is edited; null when its voice is another one than its recording's, or when nobody knows at which moments its words are
    /// said: they are not written down with their times, and the voice was not looked at yet.
    /// </summary>
    /// <param name="number">The scene's number in the file.</param>
    /// <param name="place">Its place in the video that is laid out.</param>
    public static SpokenText? Of(JsonObject c, int number, CompositionTimeline t, int place)
    {
        if (!Footages.Speaks(t.Composition, place) || t.FootageOf(place) is not { } shown) return null;
        bool looked = t.VoicedIn(place) is not null;
        // A scene without a text has no words whose moments could be unknown: words of the scene beside it can come into it.
        return looked || t.Composition.Scenes[place] is { WordTimes.Count: > 0 } or { Narration: null or "" } ? Of(Scene(c, number), shown.Recording.Clip, shown.To, t.NarrationWords(place), looked) : null;
    }

    /// <summary>The same for a scene that is not laid out, when its words have times.</summary>
    /// <param name="end">Where the scene ends in the recording.</param>
    public static SpokenText? Of(JsonObject scene, Scene read, double end)
    {
        if (read.WordTimes is not { Count: > 0 } || string.IsNullOrWhiteSpace(read.Narration)) return null;
        return Of(scene, "", end, Words(read, end), looked: false);
    }

    /// <summary>When the words of a scene are said, in seconds of the scene, as far as its text and the times of its words tell.</summary>
    public static IReadOnlyList<TimedWord> Words(Scene read, double end) => string.IsNullOrWhiteSpace(read.Narration) || read.Footage is not { } f ? Array.Empty<TimedWord>()
        : SpeechTiming.Words(read.Narration, new ShownFootage(new ScreenRecording(), f.From, Math.Max(f.From, f.To ?? end), Math.Max(0, f.Hold)).Lasts(SceneClock.For(read)), null, read.WordTimes);

    private static SpokenText? Of(JsonObject scene, string clip, double end, IReadOnlyList<TimedWord> words, bool looked) =>
        VoiceMarks.Places(Narration(scene)).Count == words.Count ? new SpokenText(scene, clip, end, words, looked) : null;

    // ------------------------------------------------------------------ after an edit

    /// <summary>After an edit of its scene: words that are not heard any more leave the text. Returns how many.</summary>
    /// <param name="also">Words (from 0) that leave in any case.</param>
    public int Follow(Func<int, bool>? also = null)
    {
        var words = _words.Select((w, k) => also?.Invoke(k) == true ? w with { Heard = true, Middle = double.NegativeInfinity } : w).ToList();
        return Leave(_scene, Narration(_scene), words, new Played(_scene, _end));
    }

    /// <summary>
    /// The stretch of a scene in which some of its words are said, to be cut out of its recorded screen: the words with a breath after them. What is done on
    /// the screen in a longer pause stays.
    /// </summary>
    /// <param name="looked">Where in the voice somebody speaks is known. Otherwise a little more is taken, so that a word that is said slowly is gone too.</param>
    public static (double From, double To) Stretch(IReadOnlyList<TimedWord> said, int first, int count, bool looked)
    {
        double breath = looked ? 0.2 : 0.4;
        int next = first + count;
        double Ends(int word) => SpeechTiming.Ends(said[word], looked);
        return (next < said.Count || first == 0 ? said[first].Start : Math.Max(Ends(first - 1), said[first].Start - 0.2),
            next < said.Count ? Math.Min(said[next].Start, Ends(next - 1) + breath) : said[^1].End);
    }

    /// <summary>After an edit of its scene that took nothing out that is said: only the times follow.</summary>
    public void Stay() => Write(_scene, Narration(_scene), _words, new Played(_scene, _end));

    /// <summary>After the cut between two scenes was moved: when both show one recording, the words that went over the cut are in the other's text.</summary>
    public static void Follow(SpokenText? a, SpokenText? b)
    {
        if (a is null || b is null || !string.Equals(a._clip, b._clip, StringComparison.OrdinalIgnoreCase)) { a?.Follow(); b?.Follow(); return; }
        var (first, second) = (new Played(a._scene, a._end), new Played(b._scene, b._end));
        var (x, y) = (a._words.ToList(), b._words.ToList());
        string left = Narration(a._scene), right = Narration(b._scene);
        int over = x.AsEnumerable().Reverse().TakeWhile(w => !first.Hears(w.Middle) && second.Hears(w.Middle)).Count();
        if (over > 0)
        {
            var moved = x.GetRange(x.Count - over, over);
            left = left[..VoiceMarks.Places(left)[x.Count - over].From];
            right = Said(moved) + " " + right;
            x.RemoveRange(x.Count - over, over);
            y.InsertRange(0, moved);
        }
        int back = y.TakeWhile(w => !second.Hears(w.Middle) && first.Hears(w.Middle)).Count();
        if (back > 0)
        {
            var moved = y.GetRange(0, back);
            left = left + " " + Said(moved);
            right = back < y.Count ? right[VoiceMarks.Places(right)[back].From..] : "";
            y.RemoveRange(0, back);
            x.AddRange(moved);
        }
        Leave(a._scene, Closed(left), x, first);
        Leave(b._scene, Closed(right), y, second);
    }

    /// <summary>After two scenes were joined into the first of them, whose text is that of both.</summary>
    public static void Join(JsonObject joined, SpokenText? a, SpokenText? b)
    {
        if ((a ?? b) is not { } one) return;
        // When only one of them has times, the joined text has more words than are known: the times of the first stay as they are.
        var words = (a?._words ?? new()).Concat(b?._words ?? new()).ToList();
        if (VoiceMarks.Places(Narration(joined)).Count == words.Count) Write(joined, Narration(joined), words, new Played(joined, Math.Max(one._end, b?._end ?? 0)));
    }

    /// <summary>After its scene was split: the first half has the first words, the second the others.</summary>
    public void Split(JsonObject a, JsonObject b)
    {
        int first = VoiceMarks.Places(Narration(a)).Count;
        Write(a, Narration(a), _words.Take(first).ToList(), new Played(a, _end));
        Write(b, Narration(b), _words.Skip(first).ToList(), new Played(b, _end));
    }

    private static string Said(IEnumerable<Word> words) => string.Join(' ', words.Select(w => w.Text));

    /// <summary>A text that was parted within a mark (*so*) loses the half that is left of it.</summary>
    private static string Closed(string text)
    {
        foreach (char mark in "*`") if (text.Count(ch => ch == mark) % 2 == 1) text = text.Replace(mark.ToString(), "", StringComparison.Ordinal);
        return text.Trim();
    }

    private static int Leave(JsonObject scene, string text, List<Word> words, Played now)
    {
        bool Gone(Word w) => w.Heard && !now.Hears(w.Middle);
        int gone = 0;
        // The last first, so that the places of those before stay.
        for (int last = words.Count - 1; last >= 0; last--)
        {
            if (!Gone(words[last])) continue;
            int first = last;
            while (first > 0 && Gone(words[first - 1])) first--;
            text = TranscriptEdit.Without(text, first, last - first + 1);
            words.RemoveRange(first, last - first + 1);
            gone += last - first + 1;
            last = first;
        }
        Write(scene, text, words, now);
        return gone;
    }

    private static void Write(JsonObject scene, string text, IReadOnlyList<Word> words, Played now)
    {
        if (text.Length > 0) scene["narration"] = text; else scene.Remove("narration");
        var written = VoiceMarks.Places(text).Select(p => p.Text).ToList();
        var said = new SaidWords(written);
        var seen = words.Select(w => now.Seen(w.Start)).ToList();
        // Where the time from one word to the next is another one now, or from the beginning of the scene or to its end, the words there keep their moments. The words between
        // two that do share the time as they did, so that all stay where they are.
        bool Changed(double was, double now) => Math.Abs(was - now) > 0.01;
        bool Held(int k) => Changed(k == 0 ? words[0].Was : words[k].Was - words[k - 1].Was, k == 0 ? seen[0] : seen[k] - seen[k - 1])
            || Changed(k == words.Count - 1 ? words[k].Left : words[k + 1].Was - words[k].Was, k == words.Count - 1 ? now.Lasts - seen[k] : seen[k + 1] - seen[k]);
        var set = new JsonArray();
        double before = -1;
        for (int k = 0; k < words.Count && written.Count == words.Count; k++)
        {
            if ((words[k].Set ?? (Held(k) ? (LessonSchedule.Bare(words[k].Text), words[k].Start) : null)) is not var (word, at)) continue;
            int which = said.Which(word, k);
            if (which == 0) (word, which) = (LessonSchedule.Bare(written[k]), said.Which(written[k], k));
            double when = Math.Round(now.Seen(at), 3);
            if (which == 0 || when <= before + 0.02) continue;
            var one = new JsonObject { ["word"] = word };
            if (which > 1) one["occurrence"] = which;
            one["at"] = before = when;
            set.Add(one);
        }
        if (set.Count > 0) scene["wordTimes"] = set; else scene.Remove("wordTimes");
    }
}
