namespace ClickTrail.Core.Video;

/// <summary>A word of the narration and when it is said (seconds from the start of the narration).</summary>
public readonly record struct TimedWord(string Text, double Start, double End);

/// <summary>
/// When each word of a narration is said, worked out from the sound itself: the stretches where the voice is heard
/// are found from its loudness, and the words are spread over them by how long each takes to say. Pauses then fall
/// between words, where the voice really paused, so captions keep in step even with a voice that speaks unevenly.
/// </summary>
public static class SpeechTiming
{
    private const double Window = 0.01;     // loudness is measured every 10 ms
    private const double ShortestGap = 0.12; // a quieter moment shorter than this is inside a word or between close words
    private const double ShortestSound = 0.05;

    /// <summary>The stretches of <paramref name="audio"/> where someone is speaking (seconds), in order.</summary>
    public static IReadOnlyList<(double Start, double End)> Voiced(PcmAudio audio)
    {
        var spans = new List<(double Start, double End)>();
        int w = Math.Max(1, (int)(audio.SampleRate * Window));
        int windows = audio.Samples.Length / w;
        if (windows == 0) return spans;
        var level = new double[windows];
        for (int i = 0; i < windows; i++)
        {
            double sum = 0;
            for (int k = i * w; k < (i + 1) * w; k++) sum += (double)audio.Samples[k] * audio.Samples[k];
            level[i] = Math.Sqrt(sum / w);
        }
        // Speech is what is within 20 dB of the voice's usual loud level (the 90th percentile), and above a floor for silence.
        var sorted = level.Where(l => l > 30).OrderBy(l => l).ToArray();
        if (sorted.Length == 0) return spans;
        double loud = sorted[(int)(sorted.Length * 0.9)];
        double threshold = Math.Max(60, loud * 0.1);
        int? from = null;
        for (int i = 0; i <= windows; i++)
        {
            bool on = i < windows && level[i] >= threshold;
            if (on && from is null) from = i;
            else if (!on && from is { } f)
            {
                spans.Add((f * Window, i * Window));
                from = null;
            }
        }
        // Join stretches split by a short dip (a stop consonant, a breath between close words); drop clicks.
        var joined = new List<(double Start, double End)>();
        foreach (var s in spans)
        {
            if (joined.Count > 0 && s.Start - joined[^1].End < ShortestGap) joined[^1] = (joined[^1].Start, s.End);
            else joined.Add(s);
        }
        return joined.Where(s => s.End - s.Start >= ShortestSound).ToList();
    }

    /// <summary>
    /// Each word of <paramref name="text"/> with when it is said, over <paramref name="seconds"/> of speech: spread over
    /// the <paramref name="voiced"/> stretches by how long each word takes to say, or over the whole time when the
    /// stretches are not known (with a little extra time after punctuation, where a speaker pauses).
    /// </summary>
    public static IReadOnlyList<TimedWord> Words(string text, double seconds, IReadOnlyList<(double Start, double End)>? voiced = null)
    {
        var words = text.Replace("[pause]", " ", StringComparison.OrdinalIgnoreCase).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0 || seconds <= 0) return Array.Empty<TimedWord>();
        var spans = voiced is { Count: > 0 } ? voiced.Select(v => (Start: Math.Max(0, v.Start), End: Math.Min(seconds, v.End))).Where(v => v.End > v.Start).ToList() : null;
        if (spans is { Count: 0 }) spans = null;
        // Time a word takes: its syllables, and with no sound to go by, the pause after its punctuation too.
        // An emoji is shown, not said: it takes almost no time.
        var weights = words.Select(w => EmojiText.IsEmojiWord(w) ? 0.05 : Syllables(w) + 0.3 + (spans is null ? PauseAfter(w) : 0)).ToArray();
        spans ??= new List<(double Start, double End)> { (0, seconds) };
        // Voice time (seconds of sound, pauses left out) before each pause in the voice.
        var gapAt = new double[spans.Count - 1];
        double speech = 0;
        for (int g = 0; g < spans.Count; g++)
        {
            speech += spans[g].End - spans[g].Start;
            if (g < gapAt.Length) gapAt[g] = speech;
        }

        // Position along the speech (seconds of voice) to the time it is heard; a start exactly at the end of a
        // stretch belongs to the next one.
        double At(double position, bool isEnd)
        {
            foreach (var (start, end) in spans)
            {
                double length = end - start;
                if (position < length - 1e-9 || isEnd && position <= length + 1e-9) return start + Math.Min(position, length);
                position -= length;
            }
            return spans[^1].End;
        }

        // Where a sentence or clause ends and the voice pauses, the two are the same moment: words before it are said
        // before the pause, words after it after. Between such moments, words share the voice by their length.
        var anchors = Anchors(words, weights, gapAt, speech);
        var list = new List<TimedWord>(words.Length);
        int first = 0;
        double from = 0;
        foreach (var (lastWord, voiceAt) in anchors.Append((words.Length - 1, speech)))
        {
            double weight = 0;
            for (int i = first; i <= lastWord; i++) weight += weights[i];
            double done = 0;
            for (int i = first; i <= lastWord; i++)
            {
                double a = from + (voiceAt - from) * done / weight;
                done += weights[i];
                double b = from + (voiceAt - from) * done / weight;
                list.Add(new TimedWord(words[i], At(a, false), At(b, true)));
            }
            first = lastWord + 1;
            from = voiceAt;
        }
        return list;
    }

    /// <summary>
    /// Which punctuated words end at which pause in the voice (word index, voice time of the pause), matched in order
    /// so that each word's place in the text and the pause's place in the voice agree as closely as can be. A long
    /// pause left without a word costs more than a short one; a full stop left without a pause costs more than a comma.
    /// </summary>
    private static List<(int Word, double VoiceAt)> Anchors(string[] words, double[] weights, double[] gapAt, double speech)
    {
        var breaks = new List<(int Word, double Share, double Cost)>();
        double total = weights.Sum(), done = 0;
        for (int i = 0; i < words.Length - 1; i++)
        {
            done += weights[i];
            double strength = PauseAfter(words[i]);
            if (strength > 0) breaks.Add((i, done / total, strength >= 1.5 ? 1.0 : 0.3));
        }
        int n = breaks.Count, m = gapAt.Length;
        var anchors = new List<(int, double)>();
        if (n == 0 || m == 0) return anchors;
        const double Unpaused = 0.8;            // a pause in the voice with no punctuation (a breath)
        var cost = new double[n + 1, m + 1];
        var step = new byte[n + 1, m + 1];       // 1: break left alone, 2: pause left alone, 3: matched
        for (int k = 0; k <= n; k++)
            for (int j = 0; j <= m; j++)
            {
                if (k == 0 && j == 0) continue;
                double best = double.MaxValue;
                byte how = 0;
                if (k > 0 && cost[k - 1, j] + breaks[k - 1].Cost < best) (best, how) = (cost[k - 1, j] + breaks[k - 1].Cost, 1);
                if (j > 0 && cost[k, j - 1] + Unpaused < best) (best, how) = (cost[k, j - 1] + Unpaused, 2);
                if (k > 0 && j > 0)
                {
                    double match = cost[k - 1, j - 1] + 10 * Math.Abs(breaks[k - 1].Share - gapAt[j - 1] / speech);
                    if (match < best) (best, how) = (match, 3);
                }
                (cost[k, j], step[k, j]) = (best, how);
            }
        for (int k = n, j = m; k > 0 || j > 0;)
        {
            switch (step[k, j])
            {
                case 3: anchors.Add((breaks[k - 1].Word, gapAt[j - 1])); k--; j--; break;
                case 1: k--; break;
                default: j--; break;
            }
        }
        anchors.Reverse();
        return anchors;
    }

    /// <summary>About how many syllables a written word has: groups of vowels in its letters, one for each digit.</summary>
    public static int Syllables(string word)
    {
        int count = 0;
        bool vowel = false;
        foreach (char ch in word.ToLowerInvariant())
        {
            if (char.IsDigit(ch)) { count++; vowel = false; continue; }
            bool v = ch is 'a' or 'e' or 'i' or 'o' or 'u' or 'y';
            if (v && !vowel) count++;
            vowel = v;
        }
        // A silent final "e" ("make", "code") is not said, unless it is the only vowel.
        var letters = new string(word.Where(char.IsLetter).ToArray()).ToLowerInvariant();
        if (count > 1 && letters.EndsWith('e') && !letters.EndsWith("le") && !letters.EndsWith("ee")) count--;
        return Math.Max(1, count);
    }

    private static double PauseAfter(string word) =>
        word.EndsWith('.') || word.EndsWith('?') || word.EndsWith('!') ? 1.6
        : word.EndsWith(',') || word.EndsWith(';') || word.EndsWith(':') ? 0.8 : 0;
}
