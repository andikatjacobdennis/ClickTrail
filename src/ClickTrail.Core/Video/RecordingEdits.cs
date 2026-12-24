using System.Globalization;
using System.Text.RegularExpressions;

namespace ClickTrail.Core.Video;

/// <summary>
/// A word's time set by hand, for a voice that says it earlier or later than was worked out: captions, and everything
/// timed to the word, follow.
/// </summary>
public sealed class WordTime
{
    /// <summary>A word of the scene's narration.</summary>
    public string Word { get; set; } = "";
    /// <summary>Which time it is said, when it is said more than once (1 = the first).</summary>
    public int Occurrence { get; set; } = 1;
    /// <summary>When it starts to be said, in seconds from when the scene's voice starts.</summary>
    public double At { get; set; }

    /// <summary>
    /// The words of a text that have a time of their own, in order: which (from 0), and when it is said. One that is not said, or whose time would put words out of
    /// order, changes nothing.
    /// </summary>
    /// <param name="seconds">How long the voice is.</param>
    internal static List<(int Word, double At)> Known(IReadOnlyList<(string Text, bool Code)> said, IReadOnlyList<WordTime>? set, double seconds)
    {
        var known = new List<(int Word, double At)>();
        if (set is not { Count: > 0 }) return known;
        var words = new SaidWords(said.Select(w => w.Text));
        foreach (var (word, at) in set.Select(w => (Word: words.Place(w.Word, w.Occurrence), w.At)).Where(w => w.Word is not null).Select(w => (w.Word!.Value, w.At)).OrderBy(w => w.Item1))
        {
            // The first word moves the start itself.
            bool can = known.Count == 0 ? word == 0 ? at >= 0 : at > 0.02 : word > known[^1].Word && at > known[^1].At + 0.02;
            if (can && at < seconds) known.Add((word, at));
        }
        return known;
    }

    /// <summary>Times that are set for words of your own recording, as they are once it is edited in another way.</summary>
    /// <param name="from">The recording as it was played when the times were set.</param>
    internal static List<WordTime>? Moved(IReadOnlyList<WordTime>? set, RecordingMap from, RecordingMap to) =>
        set?.Select(w => new WordTime { Word = w.Word, Occurrence = w.Occurrence, At = to.ToKept(from.ToRecording(w.At)) }).ToList();
}

/// <summary>The words of a text, to be found by what is written: a word, or some that follow each other, and the how manieth time they are said.</summary>
internal sealed class SaidWords
{
    private readonly string[] _words;
    private readonly ILookup<string, int> _places;

    public SaidWords(IEnumerable<string> words)
    {
        _words = words.Select(LessonSchedule.Plain).ToArray();
        _places = Enumerable.Range(0, _words.Length).Where(k => _words[k].Length > 0).ToLookup(k => _words[k]);
    }

    /// <summary>At which word of the text they are said (from 0); null when they are not said so often.</summary>
    public int? Place(string words, int occurrence) => Places(words).Skip(Math.Max(1, occurrence) - 1).Select(k => (int?)k).FirstOrDefault();

    /// <summary>The how manieth time they are said at a word of the text; 0 when they are not said there.</summary>
    public int Which(string words, int place) => Places(words).TakeWhile(k => k <= place).ToList() is { Count: > 0 } before && before[^1] == place ? before.Count : 0;

    private IEnumerable<int> Places(string words)
    {
        var wanted = words.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(LessonSchedule.Plain).Where(w => w.Length > 0).ToArray();
        return wanted.Length == 0 ? Enumerable.Empty<int>() : _places[wanted[0]].Where(k => _words.AsSpan(k).StartsWith(wanted));
    }
}

public sealed partial class Scene
{
    /// <summary>Words whose time was set by hand, where the voice says them earlier or later than was worked out.</summary>
    public List<WordTime>? WordTimes { get; set; }
    /// <summary>Your own recording: parts left out, each [from, to] in seconds of the recording as it was made.</summary>
    public List<double[]>? VoiceCuts { get; set; }
}

public sealed partial class VoiceLayer
{
    /// <summary>Your own recordings: the longest pause kept, in seconds (0.2 to 5); longer ones are shortened to it.</summary>
    public double? LongestPause { get; set; }
    /// <summary>Your own recordings: how much of a steady noise (a fan, hiss, hum) is taken from under the voice, 0 to 1 (0.6 is a good start).</summary>
    public double? Denoise { get; set; }
}

/// <summary>Which part of a recording each moment of the edited sound comes from.</summary>
public sealed class RecordingMap
{
    private readonly List<(double Kept, double Made, double Length)> _parts;

    internal RecordingMap(IEnumerable<(double Kept, double Made, double Length)> parts) => _parts = parts.Where(p => p.Length > 0).ToList();

    private double _pace = 1;

    /// <summary>The same for the edited sound played at a pace (1.1: a tenth faster).</summary>
    public RecordingMap Paced(double pace) => new(_parts) { _pace = pace };

    /// <summary>How long the edited sound is.</summary>
    public double Seconds => _parts.Count == 0 ? 0 : (_parts[^1].Kept + _parts[^1].Length) / _pace;

    /// <summary>The second of the recording that is heard at <paramref name="kept"/> seconds of the edited sound.</summary>
    public double ToRecording(double kept)
    {
        kept *= _pace;
        foreach (var p in _parts) if (kept < p.Kept + p.Length) return p.Made + Math.Max(0, kept - p.Kept);
        return _parts.Count == 0 ? kept : _parts[^1].Made + _parts[^1].Length;
    }

    /// <summary>Where a second of the recording is heard in the edited sound (for one that was cut: where the cut is).</summary>
    public double ToKept(double made)
    {
        foreach (var p in _parts) if (made < p.Made + p.Length) return (p.Kept + Math.Max(0, made - p.Made)) / _pace;
        return Seconds;
    }

    /// <summary>The parts that <paramref name="next"/>, made from this one's sound, takes from the recording.</summary>
    internal RecordingMap Then(RecordingMap next)
    {
        var parts = new List<(double, double, double)>();
        foreach (var n in next._parts)
            foreach (var p in _parts)
            {
                double from = Math.Max(n.Made, p.Kept), to = Math.Min(n.Made + n.Length, p.Kept + p.Length);
                if (to > from) parts.Add((n.Kept + from - n.Made, p.Made + from - p.Kept, to - from));
            }
        return new RecordingMap(parts);
    }
}

/// <summary>A sound in a recording that may be a filler ("um"), or a pause that is long: where, in seconds of the recording as it was made.</summary>
public sealed record RecordingFinding(string Kind, double From, double To);

/// <summary>
/// Edits of your own recordings that leave the files as they are: parts cut out, long pauses shortened, and a steady
/// noise taken from under the voice.
/// </summary>
public static class RecordingEdits
{
    /// <summary>
    /// Sounds that say nothing, by language; they are taken out of the text and of the recording together. Only what is no word of its
    /// language stands here: in German "er" is "he", and "um" is "around".
    /// </summary>
    private static readonly Dictionary<string, IReadOnlySet<string>> Fillers = new(StringComparer.Ordinal)
    {
        ["en"] = Sounds("um umm uh uhh uhm er err erm hmm mhm ah eh"), ["de"] = Sounds("äh ähh ähm öh öhh öhm hm hmm mhm"), ["fr"] = Sounds("euh euhh heu hum hmm mhm"),
        ["es"] = Sounds("eh ehh ehm em emm mmm hmm mhm"), ["pt"] = Sounds("hã ãh ahn ãhn hum humm hmm mhm"), ["hi"] = Sounds("हम्म उम्म अम्म उह ऊँ अँ hmm"),
    };
    private static readonly IReadOnlySet<string> InAnyLanguage = Sounds("hmm mhm uhm uhh umm");

    private static HashSet<string> Sounds(string words) => new(words.Split(' '), StringComparer.OrdinalIgnoreCase);

    public static IEnumerable<string> Problems(VideoComposition c)
    {
        if (c.Voice.LongestPause is { } p && !(p is >= 0.2 and <= 5)) yield return "\"voice.longestPause\" must be 0.2 to 5 seconds.";
        if (c.Voice.Denoise is { } d && !(d is >= 0 and <= 1)) yield return "\"voice.denoise\" must be 0 to 1 (0.6 is a good start).";
        for (int i = 0; i < c.Scenes.Count; i++)
        {
            var s = c.Scenes[i];
            foreach (var cut in s.VoiceCuts ?? new())
                if (cut is not { Length: 2 } || !(cut[0] >= 0 && cut[1] > cut[0] && cut[1] <= 36_000)) { yield return $"Scene {i + 1}: each of \"voiceCuts\" must be [from, to] in seconds of the recording, such as [3.2, 3.9]."; break; }
            foreach (var w in s.WordTimes ?? new())
                if (w is null || string.IsNullOrWhiteSpace(w.Word) || !(w.At is >= 0 and <= VideoComposition.MaxSceneSeconds) || w.Occurrence < 1)
                { yield return $"Scene {i + 1}: each of \"wordTimes\" needs a \"word\" of the narration and \"at\", in seconds from when the voice starts."; break; }
        }
    }

    /// <summary>A recording as its scene and voice settings ask for it, and which part of the recording each moment is.</summary>
    public static (PcmAudio Sound, RecordingMap Map) Apply(PcmAudio recording, Scene scene, VoiceLayer voice)
    {
        var (sound, map) = Cut(recording, scene.VoiceCuts);
        if (voice.Denoise is > 0 and var much) sound = NoiseReduction.Apply(sound, much);
        if (voice.LongestPause is not { } longest) return (sound, map);
        var (shorter, then) = Shorten(sound, longest);
        return (shorter, map.Then(then));
    }

    /// <summary>Which part of a recording is heard at each moment of the scene's voice, with its cuts, its shortened pauses and its pace.</summary>
    internal static RecordingMap Played(PcmAudio recording, Scene scene, VoiceLayer voice) => Apply(recording, scene, voice).Map.Paced(voice.RecordingPace ?? 1);

    /// <summary>The recording without the parts named; where two parts meet, a very short cross-fade keeps it from clicking.</summary>
    public static (PcmAudio Sound, RecordingMap Map) Cut(PcmAudio recording, IReadOnlyList<double[]>? cuts)
    {
        int rate = recording.SampleRate, all = recording.Length;
        var gone = new List<(int From, int To)>();
        foreach (var (from, to) in (cuts ?? Array.Empty<double[]>()).Where(c => c is { Length: 2 } && c[1] > c[0])
                     .Select(c => ((int)Math.Clamp(c[0] * rate, 0, all), (int)Math.Clamp(c[1] * rate, 0, all))).Where(c => c.Item2 > c.Item1).OrderBy(c => c.Item1))
        {
            if (gone.Count > 0 && from <= gone[^1].To) gone[^1] = (gone[^1].From, Math.Max(gone[^1].To, to));
            else gone.Add((from, to));
        }
        if (gone.Count == 0) return (recording, new RecordingMap(new[] { (0.0, 0.0, recording.Seconds) }));
        var kept = new List<(int From, int To)>();
        int at = 0;
        foreach (var (from, to) in gone) { if (from > at) kept.Add((at, from)); at = to; }
        if (at < all) kept.Add((at, all));
        var samples = new short[kept.Sum(k => k.To - k.From)];
        var heard = recording.Samples;   // taken once: a long sound lies in a file
        var parts = new List<(double, double, double)>();
        int put = 0, fade = Math.Max(1, rate / 80);   // 12 ms
        foreach (var (from, to) in kept)
        {
            Array.Copy(heard, from, samples, put, to - from);
            parts.Add((put / (double)rate, from / (double)rate, (to - from) / (double)rate));
            // The end of the part before goes on, fading, under the start of this one.
            if (put > 0)
            {
                int before = kept[parts.Count - 2].To, over = Math.Min(Math.Min(fade, to - from), all - before);
                for (int k = 0; k < over; k++)
                {
                    double share = (k + 1.0) / (over + 1);
                    samples[put + k] = (short)Math.Round(samples[put + k] * share + heard[before + k] * (1 - share));
                }
            }
            put += to - from;
        }
        return (recording with { Samples = samples }, new RecordingMap(parts));
    }

    /// <summary>The recording with every pause longer than <paramref name="longest"/> seconds shortened to it, its middle taken out.</summary>
    public static (PcmAudio Sound, RecordingMap Map) Shorten(PcmAudio recording, double longest) => Cut(recording, LongPauses(recording, longest).Select(p => new[] { p.From, p.To }).ToList());

    /// <summary>What is to be taken out of each pause longer than <paramref name="longest"/>.</summary>
    private static IEnumerable<(double From, double To)> LongPauses(PcmAudio recording, double longest)
    {
        var voiced = SpeechTiming.Voiced(recording);
        for (int i = 1; i < voiced.Count; i++)
        {
            double from = voiced[i - 1].End, to = voiced[i].Start;
            // More of it is kept after the words (their last sound fades) than before the next.
            if (to - from > longest + 0.02) yield return (from + longest * 0.6, to - longest * 0.4);
        }
    }

    /// <summary>
    /// What could be tidied in a recording: pauses over <paramref name="longest"/> seconds, and short, level sounds standing
    /// alone between pauses, which are often an "um". Only the ear can tell for certain, so they are listed, not cut.
    /// </summary>
    public static IReadOnlyList<RecordingFinding> Find(PcmAudio recording, double longest = 0.8)
    {
        var found = LongPauses(recording, longest).Select(p => new RecordingFinding("pause", p.From, p.To)).ToList();
        var voiced = SpeechTiming.Voiced(recording);
        for (int i = 0; i < voiced.Count; i++)
        {
            var (from, to) = voiced[i];
            double before = i == 0 ? from : from - voiced[i - 1].End, after = i == voiced.Count - 1 ? 1 : voiced[i + 1].Start - to;
            if (to - from is < 0.14 or > 0.95 || Math.Max(before, after) < 0.18 || !Level(recording, from, to)) continue;
            found.Add(new RecordingFinding("filler", Math.Max(0, from - Math.Min(0.05, before / 3)), to + Math.Min(0.05, after / 3)));
        }
        return found.OrderBy(f => f.From).ToList();
    }

    /// <summary>One held sound, as "um" is: a tone all through, whose pitch and colour hardly change.</summary>
    private static bool Level(PcmAudio a, double from, double to)
    {
        int rate = a.SampleRate, size = (int)(rate * 0.03), step = (int)(rate * 0.015);
        // Its first and last moments rise and fade.
        int first = (int)((from + (to - from) * 0.12) * rate), last = (int)((to - (to - from) * 0.15) * rate) - size;
        var (pitches, colours) = (new List<double>(), new List<double>());
        int frames = 0;
        // Only this stretch is read: a long sound lies in a file.
        var here = a.Part(first, Math.Max(0, Math.Min(last + 2 * size, a.Length) - first));
        for (int s = first; s < last; s += step, frames++)
        {
            if (Tone(here, s - first, size, rate) is not { } tone) continue;
            pitches.Add(12 * Math.Log2(tone.Pitch));
            colours.Add(tone.Colour);
        }
        if (frames < 4 || pitches.Count < frames * 0.85) return false;
        static double Spread(List<double> v) { double m = v.Average(); return Math.Sqrt(v.Average(x => (x - m) * (x - m))); }
        return Spread(pitches) < 1.1 && Spread(colours) / Math.Max(1e-9, colours.Average()) < 0.16;
    }

    /// <summary>The pitch of a short stretch and how bright it sounds; null when it has no tone (an "s", a click).</summary>
    private static (double Pitch, double Colour)? Tone(short[] x, int at, int size, int rate)
    {
        if (at < 0 || at + size * 2 > x.Length) return null;
        double energy = 0, change = 0;
        for (int k = 1; k < size; k++) { double v = x[at + k], d = v - x[at + k - 1]; energy += v * v; change += d * d; }
        if (energy / size < 100 * 100) return null;
        double best = 0;
        int period = 0;
        for (int lag = rate / 400; lag <= rate / 70 && at + size + lag < x.Length; lag++)
        {
            double both = 0, other = 0;
            for (int k = 0; k < size; k += 2) { double v = x[at + k], w = x[at + k + lag]; both += v * w; other += w * w; }
            double match = both / Math.Sqrt(Math.Max(1, energy / 2 * other));
            if (match > best + 0.02) (best, period) = (match, lag);
        }
        return best < 0.75 ? null : (rate / (double)period, Math.Sqrt(change / energy));
    }

    /// <summary>The filler words of the language that is spoken; English when it is null.</summary>
    public static IReadOnlySet<string> FillersOf(string? language) =>
        Fillers.GetValueOrDefault(language is null ? "en" : LanguageCodes.Culture(language)?.TwoLetterISOLanguageName ?? "") ?? InAnyLanguage;

    /// <summary>Whether a word says nothing ("um").</summary>
    /// <param name="fillers">The filler words of its language: <see cref="FillersOf"/>.</param>
    public static bool IsFiller(string word, IReadOnlySet<string> fillers)
    {
        word = word.Trim(',', '.', '…', '!', '?', ';', ':', '¿', '¡', '।');
        // "ER" is a name, as in "ER diagram".
        return fillers.Contains(word) && !(word.Length > 1 && word.All(char.IsUpper));
    }
}

/// <summary>
/// Takes a steady noise (a fan, hiss, hum) from under a recorded voice: what the noise is like is learned from the
/// recording's own pauses, then each of its pitches is turned down where it is all there is, and left where the voice is.
/// </summary>
public static class NoiseReduction
{
    private const int Size = 1024, Step = Size / 4;

    /// <summary>The recording with its noise turned down by up to 24 dB at <paramref name="strength"/> 1; a recording without a steady noise comes back as it was.</summary>
    public static PcmAudio Apply(PcmAudio recording, double strength)
    {
        var sound = recording.Samples;
        int n = sound.Length;
        if (strength <= 0 || n < recording.SampleRate / 2) return recording;
        var window = new double[Size];
        for (int k = 0; k < Size; k++) window[k] = Math.Sqrt(0.5 - 0.5 * Math.Cos(2 * Math.PI * k / Size));
        int frames = (n + Size) / Step + 1, bins = Size / 2 + 1;
        // A recording as pitches is 64 times as large as it is: first only how loud each moment is, then the pitches of
        // the few moments the noise is learned from, and then of a few seconds at a time.
        void Take(int f, double[] r)
        {
            int at = f * Step - Size + Step;
            for (int k = 0; k < Size; k++) r[k] = at + k >= 0 && at + k < n ? sound[at + k] * window[k] : 0;
        }
        void Pitches(int f, double[] r, double[] i)
        {
            Take(f, r);
            Array.Clear(i);
            Transform(r, i, false);
        }
        var energy = new double[frames];
        System.Threading.Tasks.Parallel.For(0, frames, () => new double[Size], (f, _, r) =>
        {
            Take(f, r);
            double sum = 0;
            for (int k = 0; k < Size; k++) sum += r[k] * r[k];
            energy[f] = sum;
            return r;
        }, _ => { });
        // The noise is what is left in the quietest part of the recording; digital silence says nothing about it.
        var quiet = Enumerable.Range(0, frames).Where(f => f * Step >= Size && f * Step + Size < n && energy[f] > Size * 4).OrderBy(f => energy[f]).ToList();
        if (quiet.Count < 12) return recording;
        double loud = energy[quiet[(int)(quiet.Count * 0.9)]];
        quiet = quiet.Take(Math.Clamp(quiet.Count / 8, 12, 400)).ToList();
        double floor = energy[quiet[quiet.Count / 2]];
        if (floor * 6 > loud) return recording;   // no pauses to learn it from
        var noise = new double[bins];
        var learned = new double[quiet.Count][];
        System.Threading.Tasks.Parallel.For(0, quiet.Count, q =>
        {
            var (r, i) = (new double[Size], new double[Size]);
            Pitches(quiet[q], r, i);
            var power = new double[bins];
            for (int b = 0; b < bins; b++) power[b] = (r[b] * r[b] + i[b] * i[b]) / quiet.Count;
            learned[q] = power;
        });
        foreach (var power in learned) for (int b = 0; b < bins; b++) noise[b] += power[b];
        // The quietest moments are a little quieter than the noise is on the whole.
        double over = 1 + strength * 0.9, least = Math.Pow(10, -24 * strength / 20);
        for (int b = 0; b < bins; b++) noise[b] = Math.Max(1, noise[b] * over);
        var (last, gains) = (new double[bins], new double[bins]);
        var samples = new short[n];
        const int Block = 512, Kept = Size - Step;
        var (re, im) = (new double[Block][], new double[Block][]);
        for (int k = 0; k < Block; k++) (re[k], im[k]) = (new double[Size], new double[Size]);
        // What the moments of a block add up to; the first of it is this sample.
        var output = new double[Block * Step + Kept];
        int begins = Step - Size;
        for (int first = 0; first < frames; first += Block)
        {
            int from = first, count = Math.Min(Block, frames - first);
            System.Threading.Tasks.Parallel.For(0, count, k => Pitches(from + k, re[k], im[k]));
            for (int f = 0; f < count; f++)
            {
                var (r, i) = (re[f], im[f]);
                for (int b = 0; b < bins; b++)
                {
                    // How far the voice stands over the noise here, carried on a little from the moment before: no twittering.
                    double power = r[b] * r[b] + i[b] * i[b], ratio = Math.Max(0, power / noise[b] - 1), carried = 0.94 * last[b] + 0.06 * ratio;
                    carried = Math.Max(carried, ratio > 30 ? ratio : 0);
                    gains[b] = Math.Max(least, carried / (1 + carried));
                    last[b] = gains[b] * gains[b] * power / noise[b];
                }
                for (int b = 0; b < bins; b++)
                {
                    // A pitch between two that are heard is not cut out alone.
                    double g = b == 0 || b == bins - 1 ? gains[b] : Math.Max(gains[b], Math.Min(gains[b - 1], gains[b + 1]));
                    r[b] *= g; i[b] *= g;
                    if (b > 0 && b < Size / 2) { r[Size - b] *= g; i[Size - b] *= g; }
                }
            }
            System.Threading.Tasks.Parallel.For(0, count, k => Transform(re[k], im[k], true));
            for (int f = 0; f < count; f++)
                for (int k = 0; k < Size; k++) output[f * Step + k] += re[f][k] * window[k] / 2;   // four windows overlap and add up to two
            // No later moment reaches these; what is left goes on in the next block.
            int done = count * Step;
            for (int k = Math.Max(0, -begins); k < done && begins + k < n; k++) samples[begins + k] = (short)Math.Clamp(Math.Round(output[k]), short.MinValue, short.MaxValue);
            Array.Copy(output, done, output, 0, Kept);
            Array.Clear(output, Kept, output.Length - Kept);
            begins += done;
        }
        return recording with { Samples = samples };
    }

    /// <summary>The Fourier transform of a power of two of values, in place; <paramref name="back"/> undoes it.</summary>
    internal static void Transform(double[] re, double[] im, bool back)
    {
        int n = re.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j) { (re[i], re[j]) = (re[j], re[i]); (im[i], im[j]) = (im[j], im[i]); }
        }
        for (int len = 2; len <= n; len <<= 1)
        {
            double angle = 2 * Math.PI / len * (back ? 1 : -1), wr = Math.Cos(angle), wi = Math.Sin(angle);
            for (int i = 0; i < n; i += len)
            {
                double cr = 1, ci = 0;
                for (int k = 0; k < len / 2; k++)
                {
                    int a = i + k, b = a + len / 2;
                    double xr = re[b] * cr - im[b] * ci, xi = re[b] * ci + im[b] * cr;
                    (re[b], im[b]) = (re[a] - xr, im[a] - xi);
                    (re[a], im[a]) = (re[a] + xr, im[a] + xi);
                    (cr, ci) = (cr * wr - ci * wi, cr * wi + ci * wr);
                }
            }
        }
        if (back) for (int i = 0; i < n; i++) { re[i] /= n; im[i] /= n; }
    }
}
