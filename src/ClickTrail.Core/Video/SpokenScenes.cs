using System.Text.Json.Nodes;

namespace ClickTrail.Core.Video;

/// <summary>What was heard in a scene with a recorded voice: its words, timed from when the scene's voice starts.</summary>
/// <param name="Scene">The scene, from 1.</param>
/// <param name="Seconds">How long its voice is.</param>
/// <param name="Voiced">Where in it somebody speaks.</param>
public sealed record HeardScene(int Scene, IReadOnlyList<TimedWord> Words, double Seconds, IReadOnlyList<(double Start, double End)> Voiced)
{
    /// <summary>The words as a narration.</summary>
    public string Text => string.Join(' ', Words.Select(w => w.Text));

    /// <summary>The voice was recorded with a screen, and the scene shows a stretch of the recording: it can show more or less of it later.</summary>
    public bool OfScreen { get; init; }
}

/// <summary>What goes into a scene from what was heard in it.</summary>
/// <param name="Scene">The scene, from 1.</param>
/// <param name="Narration">Its new text; null when it keeps the one it has.</param>
/// <param name="Times">The words whose time has to be set so that all are where they are said.</param>
/// <param name="Share">How much of the text it keeps was heard, 0 to 1. With less than half, its words get no times: something else was said.</param>
public sealed record WrittenDown(int Scene, string? Narration, IReadOnlyList<WordTime> Times, double Share = 1)
{
    /// <summary>The recording says something else than the text of its scene.</summary>
    public bool Differs => Narration is null && Share < SpokenScenes.Enough;
}

/// <summary>
/// Puts what is said in recordings into the scenes of a video: as the text of a scene that has none, and as the times at which the words of its
/// text are said, so that captions, and everything timed to a word, follow the voice.
/// </summary>
public static class SpokenScenes
{
    /// <summary>A word this near to when it is said needs no time of its own; and where its time is only a guess from the text.</summary>
    private const double Close = 0.15, Rough = 0.3;
    /// <summary>So much of a text must be heard for it to be what was said.</summary>
    internal const double Enough = 0.5;

    /// <summary>Whether a scene's voice is a recorded one: your own recording, or the voice that was recorded with its screen.</summary>
    public static bool Speaks(VideoComposition c, int scene) => c.RecordingParts(scene).Count > 0 || Footages.Speaks(c, scene);

    /// <summary>The words of your own recording of a scene, at the times they have once the recording is edited as the scene asks for it.</summary>
    /// <param name="scene">The scene, from 1.</param>
    /// <param name="words">The words of the recording as it was made.</param>
    public static HeardScene InRecording(int scene, IReadOnlyList<TimedWord> words, PcmAudio recording, Scene s, VoiceLayer voice)
    {
        double pace = voice.RecordingPace ?? 1;
        var (sound, edited) = RecordingEdits.Apply(recording, s, voice);
        var map = edited.Paced(pace);
        var kept = new List<TimedWord>();
        foreach (var w in words)
        {
            double middle = (w.Start + w.End) / 2;
            if (Math.Abs(map.ToRecording(map.ToKept(middle)) - middle) > 0.01) continue;   // it was cut out
            double start = map.ToKept(w.Start);
            kept.Add(w with { Start = start, End = Math.Max(start, map.ToKept(w.End)) });
        }
        return new HeardScene(scene, kept, sound.Seconds / pace, SpeechTiming.Voiced(sound).Select(v => (v.Start / pace, v.End / pace)).ToList());
    }

    /// <summary>The words that were recorded with a screen, as a scene that shows a stretch of it plays them.</summary>
    /// <param name="scene">The scene, from 1.</param>
    /// <param name="words">The words, in seconds of the screen's video.</param>
    /// <param name="voiced">Where somebody speaks, in the same seconds.</param>
    public static HeardScene OnScreen(int scene, IReadOnlyList<TimedWord> words, IReadOnlyList<(double Start, double End)> voiced, ShownFootage shown, SceneClock? clock)
    {
        var said = new List<TimedWord>();
        var spoken = new List<(double Start, double End)>();
        foreach (var (seen, at, seconds) in FootageSound.Heard(shown, clock))
        {
            double In(double t) => seen + Math.Clamp(t - at, 0, seconds);
            said.AddRange(words.Where(w => (w.Start + w.End) / 2 >= at && (w.Start + w.End) / 2 < at + seconds).Select(w => w with { Start = In(w.Start), End = In(w.End) }));
            spoken.AddRange(voiced.Where(v => v.End > at && v.Start < at + seconds).Select(v => (In(v.Start), In(v.End))));
        }
        return new HeardScene(scene, said, shown.Lasts(clock), spoken) { OfScreen = true };
    }

    /// <summary>
    /// Where somebody speaks in a scene and its text has no words for it: the scene shows more of its recording than was written down. That is between two words whose
    /// times are set, before the first or after the last: an edit sets the times of the words beside what it changes.
    /// </summary>
    /// <param name="voiced">Where somebody speaks, in seconds of the scene's voice.</param>
    /// <returns>After how many words of the text, from when to when.</returns>
    public static IReadOnlyList<(int After, double From, double To)> Unwritten(Scene s, double seconds, IReadOnlyList<(double Start, double End)> voiced) =>
        Unwritten(s.Narration, s.WordTimes, seconds, voiced);

    private static List<(int After, double From, double To)> Unwritten(string? text, IReadOnlyList<WordTime>? set, double seconds, IReadOnlyList<(double Start, double End)> voiced)
    {
        const double least = 1;   // so long must somebody speak
        var found = new List<(int, double, double)>();
        if (set is not { Count: > 0 } || string.IsNullOrWhiteSpace(text)) return found;
        var words = SpeechTiming.Words(text, seconds, voiced, set);
        var known = WordTime.Known(VoiceMarks.WordList(text), set, seconds).Select(w => w.Word).ToHashSet();
        for (int k = 0; k <= words.Count; k++)
        {
            if (k > 0 && !known.Contains(k - 1) || k < words.Count && !known.Contains(k)) continue;
            double from = k > 0 ? SpeechTiming.Ends(words[k - 1], looked: false) : 0, to = k < words.Count ? words[k].Start : seconds;
            if (voiced.Sum(v => Math.Max(0, Math.Min(v.End, to) - Math.Max(v.Start, from))) >= least) found.Add((k, from, to));
        }
        return found;
    }

    /// <summary>Puts the words that are heard where the text of a scene has none between the others, which stay as they are.</summary>
    /// <param name="times">The times that are set for words of the text.</param>
    private static WrittenDown? Completed(HeardScene heard, string text, IReadOnlyList<WordTime> times)
    {
        var places = VoiceMarks.Places(text);
        var before = WordTime.Known(VoiceMarks.WordList(text), times, heard.Seconds).ToDictionary(w => w.Word, w => w.At);
        var all = Enumerable.Range(0, places.Count).Select(k => (Heard: (double?)null, Set: before.TryGetValue(k, out double at) ? at : (double?)null)).ToList();
        bool more = false;
        foreach (var (after, from, to) in Unwritten(text, times, heard.Seconds, heard.Voiced).AsEnumerable().Reverse())
        {
            // The words beside it are there already: one that begins where the next one does is that one.
            var said = heard.Words.Where(w => (w.Start + w.End) / 2 > from && w.Start >= from - 0.1 && (after == places.Count || w.Start < to - 0.1)).ToList();
            if (said.Count == 0) continue;
            string put = string.Join(' ', said.Select(w => w.Text));
            text = after == places.Count ? text.TrimEnd() + " " + put : text[..places[after].From] + put + " " + text[places[after].From..];
            all.InsertRange(after, said.Select((w, k) => ((double?)w.Start, k == 0 || k == said.Count - 1 ? w.Start : (double?)null)));
            more = true;
        }
        if (!more) return null;
        var set = new SortedDictionary<int, double>(all.Select((w, k) => (k, w.Set)).Where(w => w.Set is not null).ToDictionary(w => w.k, w => w.Set!.Value));
        return new WrittenDown(heard.Scene, text, Times(text, heard.Seconds, heard.Voiced, i => i < all.Count ? all[i].Heard : null, set));
    }

    /// <summary>
    /// What goes into a scene: the words as its text when it has none, and the times of the words that are said earlier or later than is worked
    /// out from the text. A text that is there keeps its words; what is said and is not in it is put between them. Null when nothing was heard, or nothing has to be
    /// changed.
    /// </summary>
    /// <param name="again">The text that is there, and times that were set, are replaced too.</param>
    /// <param name="complete">What the text leaves out is put into it; otherwise it only gets its times.</param>
    public static WrittenDown? Of(HeardScene heard, Scene s, bool again = false, bool complete = true)
    {
        if (heard.Words.Count == 0) return null;
        bool keeps = !again && !string.IsNullOrWhiteSpace(s.Narration);
        if (keeps && s.WordTimes is { Count: > 0 } seen) return complete ? Completed(heard, s.Narration!, seen) : null;   // somebody has seen to it
        string narration = keeps ? s.Narration! : heard.Text;
        var words = VoiceMarks.WordList(narration);
        if (words.Count == 0) return null;
        if (!keeps) return new WrittenDown(heard.Scene, narration, Times(narration, heard.Seconds, heard.Voiced, i => i < heard.Words.Count ? heard.Words[i].Start : null, Ends(i => i)));
        var which = SpokenWords.Align(words.Select(w => w.Text).ToList(), heard.Words.Select(w => w.Text).ToList());
        double share = which.Count(k => k >= 0) / (double)words.Count;
        if (share < Enough) return new WrittenDown(heard.Scene, null, Array.Empty<WordTime>(), share);
        var times = Times(narration, heard.Seconds, heard.Voiced, i => which[i] >= 0 ? heard.Words[which[i]].Start : null, Ends(i => which[i]));
        if (complete && Completed(heard, narration, times) is { } whole) return whole;
        return times.Count == 0 && share > 0.8 ? null : new WrittenDown(heard.Scene, null, times, share);

        // The first and the last word that are heard in a stretch of a recorded screen have their times in any case: when the scene shows more of it later, what is
        // missing then is found before and after them.
        SortedDictionary<int, double> Ends(Func<int, int> which)
        {
            var set = new SortedDictionary<int, double>();
            if (!heard.OfScreen) return set;
            if (which(0) == 0) set[0] = Math.Round(heard.Words[0].Start, 2);
            if (words.Count > 1 && which(words.Count - 1) == heard.Words.Count - 1) set[words.Count - 1] = Math.Round(heard.Words[^1].Start, 2);
            return set;
        }
    }

    /// <summary>The words that need a time of their own so that each is where it was heard, or close to it: as few as will do.</summary>
    /// <param name="seconds">How long the voice is.</param>
    /// <param name="voiced">Where in it somebody speaks, when that is known.</param>
    /// <param name="at">When a word was heard; null for one that was not.</param>
    /// <param name="set">Words that have a time in any case.</param>
    internal static IReadOnlyList<WordTime> Times(string text, double seconds, IReadOnlyList<(double Start, double End)>? voiced, Func<int, double?> at, SortedDictionary<int, double>? set = null)
    {
        var said = VoiceMarks.WordList(text);
        var plain = said.Select(w => LessonSchedule.Plain(w.Text)).ToList();
        double? Heard(int i) => plain[i].Length > 0 ? at(i) : null;
        set ??= new();
        foreach (int i in set.Keys.Where(i => plain[i].Length == 0).ToList()) set.Remove(i);   // a sign alone cannot be named
        if (voiced is not null) Anchors(said, seconds, voiced, Heard, Close, set);
        // As they are timed before anybody has looked at where the voice pauses, too: the editor shows them so at first.
        Anchors(said, seconds, null, Heard, Rough, set);
        if (voiced is not null) Anchors(said, seconds, voiced, Heard, Close, set);
        var times = new Dictionary<string, int>();
        var made = new List<WordTime>();
        for (int i = 0; i < said.Count; i++)
        {
            int nth = times[plain[i]] = times.GetValueOrDefault(plain[i]) + 1;
            if (set.TryGetValue(i, out double time)) made.Add(new WordTime { Word = LessonSchedule.Bare(said[i].Text), Occurrence = nth, At = Math.Round(time, 3) });
        }
        return made;
    }

    /// <summary>
    /// The word that is furthest from where it was heard gets its time, then the words before it and after it are looked at in the same way: between two
    /// that are set, the others are spread over what is said there (see <see cref="SpeechTiming.Words"/>).
    /// </summary>
    /// <param name="near">A word this near to when it was heard needs no time of its own.</param>
    /// <param name="set">The words that have a time; more are added.</param>
    private static void Anchors(IReadOnlyList<(string Text, bool Code)> said, double seconds, IReadOnlyList<(double Start, double End)>? voiced, Func<int, double?> at, double near, SortedDictionary<int, double> set)
    {
        const double apart = 0.035;   // what is nearer to the one before is not taken, and times are rounded
        const int many = 300;         // so many words at a time: which pause belongs to which word takes long to find out for all the words of an hour
        var known = set.ToList();
        var (next, before) = (0, 0.0);
        foreach (var (word, time) in known.Append(new(said.Count, seconds)))
        {
            Between(next, word, before, time);
            (next, before) = (word, time);
        }

        // The words from one that is set (or the first) to before the next that is.
        void Between(int first, int end, double from, double to)
        {
            if (first >= end) return;
            bool begins = set.ContainsKey(first);
            bool Can(int i) => at(i) is { } heard && (i > first ? heard >= from + apart : !begins && heard >= from) && heard <= to - apart;
            int worst = -1;
            if (end - first > many)
            {
                int middle = (first + end) / 2;
                worst = Enumerable.Range(first, end - first).Where(Can).OrderBy(i => Math.Abs(i - middle)).FirstOrDefault(-1);
            }
            if (worst < 0)
            {
                var words = SpeechTiming.Spread(said, first, end, from, to, voiced, begins);
                double most = near;
                for (int i = first; i < end; i++)
                    if (Can(i) && Math.Abs(words[i - first].Start - at(i)!.Value) is var off && off > most) (most, worst) = (off, i);
                if (worst < 0) return;
            }
            double here = set[worst] = Math.Round(at(worst)!.Value, 2);   // as it is written, so that the others are where they will be
            Between(first, worst, from, here);
            Between(worst, end, here, to);
        }
    }

    /// <summary>Puts it into a scene.</summary>
    public static void Put(Scene s, WrittenDown w)
    {
        if (w.Narration is not null) s.Narration = w.Narration;
        if (!w.Differs) s.WordTimes = w.Times.Count > 0 ? w.Times.ToList() : null;
    }

    /// <summary>Puts it into a composition as it is written in its file.</summary>
    public static void Put(JsonObject composition, WrittenDown w)
    {
        if ((composition["scenes"] as JsonArray)?.ElementAtOrDefault(w.Scene - 1) is not JsonObject s) throw new ArgumentException($"There is no scene {w.Scene}.");
        if (w.Differs) return;
        if (w.Narration is not null) s["narration"] = w.Narration;
        if (w.Times.Count == 0) { s.Remove("wordTimes"); return; }
        s["wordTimes"] = new JsonArray(w.Times.Select(t => (JsonNode)(t.Occurrence > 1
            ? new JsonObject { ["word"] = t.Word, ["occurrence"] = t.Occurrence, ["at"] = t.At } : new JsonObject { ["word"] = t.Word, ["at"] = t.At })).ToArray());
    }
}
