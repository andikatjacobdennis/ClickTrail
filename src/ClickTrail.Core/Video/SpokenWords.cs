using System.Text;
using ClickTrail.Core.Text;

namespace ClickTrail.Core.Video;

/// <summary>Something large that is downloaded once, on request, and then works on this computer without a connection.</summary>
public interface IDownloadedModel
{
    bool IsInstalled { get; }
    /// <summary>The download's size for people ("330 MB").</summary>
    string SizeText { get; }
    /// <summary>Downloads and unpacks the model (progress 0 to 1). Nothing is kept unless it completes.</summary>
    Task DownloadAsync(IProgress<double>? progress, CancellationToken ct);
    void Remove();
}

/// <summary>Writes down what is said in a recording, on this computer.</summary>
public interface ISpeechReader : IDownloadedModel
{
    /// <summary>True when it can be used now.</summary>
    bool IsAvailable { get; }
    /// <summary>Whether it understands a language ("de", "en-IN").</summary>
    bool Understands(string language);
    /// <summary>The words of a piece of sound of at most <see cref="SpokenWords.Longest"/> seconds, with when each is said in it.</summary>
    IReadOnlyList<TimedWord> Read(PcmAudio sound, CancellationToken ct);
    /// <summary>Lets go of the memory it works with, until it is needed again.</summary>
    void Rest();
}

/// <summary>What is said in a recording, as words with their times: read from the sound part by part, and made into sentences, captions and text.</summary>
public static class SpokenWords
{
    /// <summary>The longest piece of sound that is read at once, in seconds: enough for whole sentences, and soon done when somebody stops it.</summary>
    public const double Longest = 24;
    /// <summary>This much of the quiet beside the voice is read with it.</summary>
    private const double Around = 0.25;
    /// <summary>A pause this long is never inside a piece.</summary>
    private const double Apart = 3;

    /// <summary>The words that are said in a sound, in order.</summary>
    /// <param name="progress">Is told how much is done, 0 to 1.</param>
    /// <param name="within">Only these stretches of the sound are read (seconds); null for all of it.</param>
    public static IReadOnlyList<TimedWord> Read(PcmAudio sound, ISpeechReader reader, IProgress<double>? progress = null, CancellationToken ct = default, IReadOnlyList<(double Start, double End)>? within = null)
    {
        var words = new List<TimedWord>();
        var parts = Parts(sound, within);
        double all = parts.Sum(p => p.End - p.Start), done = 0;
        foreach (var (start, end) in parts)
        {
            ct.ThrowIfCancellationRequested();
            double length = end - start;
            var part = new PcmAudio(sound.SampleRate, sound.Part((long)(start * sound.SampleRate), (int)Math.Ceiling(length * sound.SampleRate)));
            foreach (var w in reader.Read(part, ct))
                if (Clean(w.Text) is { Length: > 0 } text) words.Add(new TimedWord(text, start + Math.Clamp(w.Start, 0, length), start + Math.Clamp(w.End, 0, length)));
            done += length;
            progress?.Report(done / all);
        }
        return InOrder(words);
    }

    /// <summary>A word from the engine as a word of a narration: signs that mean something there (stress, code, a pause) become plain ones.</summary>
    private static string? Clean(string word) => UntrustedText.SingleLine(word, 80)?.Replace(" ", "").Replace("*", "").Replace('`', '\'').Replace('[', '(').Replace(']', ')');

    /// <summary>No word begins before the one before it, and none lasts into the next.</summary>
    private static List<TimedWord> InOrder(List<TimedWord> words)
    {
        for (int i = 1; i < words.Count; i++) if (words[i].Start < words[i - 1].Start) words[i] = words[i] with { Start = words[i - 1].Start };
        for (int i = 0; i < words.Count; i++)
        {
            double end = Math.Max(words[i].End, words[i].Start + 0.02);
            words[i] = words[i] with { End = i + 1 < words.Count ? Math.Max(words[i].Start, Math.Min(end, words[i + 1].Start)) : end };
        }
        return words;
    }

    /// <summary>
    /// The pieces a sound is read in: where somebody speaks, parted where the voice pauses longest. A voice that never pauses, or that cannot
    /// be told from a noise, is parted where it is quietest.
    /// </summary>
    internal static IReadOnlyList<(double Start, double End)> Parts(PcmAudio sound, IReadOnlyList<(double Start, double End)>? within = null)
    {
        IEnumerable<(double Start, double End)> voiced = SpeechTiming.Voiced(sound);
        if (within is not null) voiced = voiced.SelectMany(v => within.Select(w => (Start: Math.Max(v.Start, w.Start), End: Math.Min(v.End, w.End)))).Where(v => v.End - v.Start > 0.03).Distinct().OrderBy(v => v.Start);
        var said = voiced.SelectMany(v => Short(sound, v.Start, v.End)).ToList();
        var parts = new List<(double Start, double End)>();
        for (int first = 0; first < said.Count;)
        {
            double Pause(int k) => said[k + 1].Start - said[k].End;
            int last = first;
            while (last + 1 < said.Count && said[last + 1].End - said[first].Start <= Longest && Pause(last) < Apart) last++;
            if (last + 1 < said.Count && Pause(last) < Apart)
            {
                // What comes next no longer fits: back to the longest pause, where most likely a sentence ends.
                for (int k = last - 1; k >= first && said[k].End - said[first].Start >= Longest * 0.4; k--) if (Pause(k) > Pause(last)) last = k;
            }
            double before = first == 0 ? 0 : said[first - 1].End, after = last + 1 < said.Count ? said[last + 1].Start : sound.Seconds;
            parts.Add((Math.Max(said[first].Start - Around, (before + said[first].Start) / 2), Math.Min(said[last].End + Around, (said[last].End + after) / 2)));
            first = last + 1;
        }
        return parts;
    }

    /// <summary>A stretch of voice in pieces that are not too long, each ending where it is quietest.</summary>
    private static IEnumerable<(double Start, double End)> Short(PcmAudio sound, double start, double end)
    {
        const double step = 0.06;
        int rate = sound.SampleRate, count = (int)(step * rate);
        while (end - start > Longest)
        {
            double least = double.MaxValue, best = start + Longest;
            for (double at = start + Longest * 0.6; at + step <= start + Longest; at += step)
            {
                double sum = 0;
                foreach (short v in sound.Part((long)(at * rate), count)) sum += (double)v * v;
                if (sum < least) (least, best) = (sum, at + step / 2);
            }
            yield return (start, best);
            start = best;
        }
        yield return (start, end);
    }

    /// <summary>The pieces of words an engine gives, with when each begins, as words. A space (or its sign, ▁) before a piece begins a new word.</summary>
    /// <param name="lasts">How long each piece lasts, where that is known.</param>
    /// <param name="seconds">How long the sound is.</param>
    public static IReadOnlyList<TimedWord> FromPieces(IReadOnlyList<string>? pieces, IReadOnlyList<float>? starts, IReadOnlyList<float>? lasts, double seconds)
    {
        const double usual = 0.16;
        var words = new List<TimedWord>();
        if (pieces is null || starts is null || starts.Count < pieces.Count) return words;
        var word = new StringBuilder();
        double start = 0, end = 0;
        void Close(double next)
        {
            if (word.ToString().Trim() is { Length: > 0 } text) words.Add(new TimedWord(text, start, Math.Max(start + 0.02, Math.Min(end, next))));
            word.Clear();
        }
        for (int i = 0; i < pieces.Count; i++)
        {
            string piece = pieces[i].Replace('▁', ' ');
            double at = Math.Clamp(starts[i], 0, Math.Max(0, seconds));
            if (word.Length == 0 || piece.StartsWith(' ')) { Close(at); start = end = at; }
            word.Append(piece);
            // A full stop is not heard: the word is over before it.
            if (piece.Any(char.IsLetterOrDigit)) end = at + (lasts is not null && i < lasts.Count && lasts[i] > 0 ? lasts[i] : usual);
        }
        Close(Math.Max(seconds, start));
        return words;
    }

    /// <summary>Whether a sentence ends with a word.</summary>
    public static bool EndsSentence(string word) => word.TrimEnd('"', '\'', '”', '’', '»', ')') is { Length: > 0 } bare && ".!?…।؟。".Contains(bare[^1]);

    /// <summary>The words as whole sentences, each with when it is said. A long pause, and a sentence without an end, part them too.</summary>
    public static IReadOnlyList<TimedWord> Sentences(IReadOnlyList<TimedWord> words)
    {
        var made = new List<TimedWord>();
        int first = 0;
        for (int i = 0; i < words.Count; i++)
        {
            bool over = i == words.Count - 1 || EndsSentence(words[i].Text) || words[i + 1].Start - words[i].End > 2.5 || i - first >= 60;
            if (!over) continue;
            made.Add(new TimedWord(string.Join(' ', words.Skip(first).Take(i - first + 1).Select(w => w.Text)), words[first].Start, words[i].End));
            first = i + 1;
        }
        return made;
    }

    /// <summary>
    /// The stretches of a voice, joined where a sentence goes on over a pause: what is parted between them is parted between sentences. A pause
    /// of three seconds and more parts them in any case.
    /// </summary>
    public static IReadOnlyList<(double Start, double End)> BySentence(IReadOnlyList<(double Start, double End)> voiced, IReadOnlyList<TimedWord> words)
    {
        var joined = new List<(double Start, double End)>();
        int w = 0;
        foreach (var v in voiced)
        {
            while (w < words.Count && (words[w].Start + words[w].End) / 2 < v.Start) w++;
            if (joined.Count > 0 && v.Start - joined[^1].End < Apart && w > 0 && w < words.Count && !EndsSentence(words[w - 1].Text)) joined[^1] = (joined[^1].Start, v.End);
            else joined.Add(v);
        }
        return joined;
    }

    /// <summary>The words as captions: a sentence, or a part of a long one, at a time, for as long as it is said.</summary>
    public static IReadOnlyList<CaptionCue> Captions(IReadOnlyList<TimedWord> words)
    {
        const double stays = 0.6, pause = 1.5;
        var cues = new List<CaptionCue>();
        for (int first = 0; first < words.Count;)
        {
            // A caption does not stand over a long pause.
            int last = first;
            while (last + 1 < words.Count && words[last + 1].Start - words[last].End < pause) last++;
            int at = first;
            foreach (var piece in CompositionTimeline.CaptionPieces(string.Join(' ', words.Skip(first).Take(last - first + 1).Select(w => w.Text))))
            {
                int end = Math.Min(last, at + piece.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length - 1);
                double over = end + 1 < words.Count ? words[end + 1].Start : double.MaxValue;
                cues.Add(new CaptionCue(words[at].Start, Math.Min(over, words[end].End + stays), piece));
                at = end + 1;
            }
            first = last + 1;
        }
        return cues;
    }

    /// <summary>The words as text to read: a new paragraph after a longer pause.</summary>
    public static string Text(IReadOnlyList<TimedWord> words)
    {
        var text = new StringBuilder();
        TimedWord? before = null;
        foreach (var s in Sentences(words))
        {
            if (before is { } b) text.Append(s.Start - b.End > 2 ? "\n\n" : " ");
            text.Append(s.Text);
            before = s;
        }
        return text.ToString();
    }


    /// <summary>
    /// The words of a text that was read aloud, at the times at which they were heard; those that were not heard as they are written share the time
    /// between their neighbours. When less than half of them were heard, something else was said, and they are timed by the pauses of the voice alone.
    /// </summary>
    /// <param name="seconds">How long the voice is.</param>
    /// <param name="voiced">Where in it somebody speaks, when that is known.</param>
    public static IReadOnlyList<TimedWord> At(string text, double seconds, IReadOnlyList<(double Start, double End)>? voiced, IReadOnlyList<TimedWord> heard)
    {
        var which = Align(VoiceMarks.WordList(text).Select(w => w.Text).ToList(), heard.Select(w => w.Text).ToList());
        return SpeechTiming.Words(text, seconds, voiced, which.Count(k => k >= 0) < which.Length * SpokenScenes.Enough ? null
            : SpokenScenes.Times(text, seconds, voiced, i => which[i] >= 0 ? heard[which[i]].Start : null));
    }

    /// <summary>For each word of a text, which of the heard words it is; −1 for one that was not heard as it is written.</summary>
    internal static int[] Align(IReadOnlyList<string> text, IReadOnlyList<string> heard)
    {
        // A changed word costs more than one that is left out or added, and less than both: of two ways that change as much, the one that finds more words again is taken.
        const int far = int.MaxValue / 2, gap = 3, other = 4;
        int n = text.Count, m = heard.Count;
        var which = new int[n];
        Array.Fill(which, -1);
        if (n == 0 || m == 0) return which;
        var a = text.Select(LessonSchedule.Plain).ToArray();
        var b = heard.Select(LessonSchedule.Plain).ToArray();
        // The fewest words left out, added or changed; how each place was reached is kept, a byte for each. The two go along with each other, so
        // in a long text only places near the straight way through both are looked at.
        int wide = Math.Max(800, Math.Abs(n - m) + 400);
        var (how, from) = (new byte[n + 1][], new int[n + 1]);
        var (before, now) = (new int[m + 1], new int[m + 1]);
        for (int i = 0; i <= n; i++)
        {
            int straight = (int)((long)i * m / n), first = from[i] = Math.Max(0, straight - wide), last = Math.Min(m, straight + wide);
            var row = how[i] = new byte[last - first + 1];
            Array.Fill(now, far);
            for (int j = first; j <= last; j++)
            {
                if (i == 0) { (now[j], row[j - first]) = (j * gap, 2); continue; }
                bool same = j > 0 && a[i - 1].Length > 0 && a[i - 1] == b[j - 1];
                var (least, step) = j > 0 ? (before[j - 1] + (same ? 0 : other), same ? (byte)4 : (byte)3) : (far, (byte)0);
                if (before[j] + gap < least) (least, step) = (before[j] + gap, 1);
                if (j > first && now[j - 1] + gap < least) (least, step) = (now[j - 1] + gap, 2);
                (now[j], row[j - first]) = (least, step);
            }
            (before, now) = (now, before);
        }
        for (int i = n, j = m; i > 0 || j > 0;)
        {
            switch (how[i][j - from[i]])
            {
                case 4: which[--i] = --j; break;
                case 3: i--; j--; break;
                case 1: i--; break;
                default: j--; break;
            }
        }
        return which;
    }
}
