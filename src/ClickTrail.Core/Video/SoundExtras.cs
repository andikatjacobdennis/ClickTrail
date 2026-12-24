using System.Globalization;
using System.Text.RegularExpressions;

namespace ClickTrail.Core.Video;

public sealed partial class VoiceLayer
{
    /// <summary>How fast code between backticks is read against the rest (0.75 to 1): a little slower is easier to follow.</summary>
    public double? CodePace { get; set; }
    /// <summary>Code between backticks is read the way people say it ("x equals x plus one"). Off: the symbols are left to the voice.</summary>
    public bool ReadCode { get; set; } = true;
    /// <summary>A very quiet sound of a room under a computer voice, so its pauses are never dead silence.</summary>
    public bool RoomTone { get; set; }
    /// <summary>
    /// A sound for each kind of movement: a soft whoosh as the camera moves inside a scene, a pop as a label, a bubble or
    /// a badge comes in, a light tick at each step of a lesson.
    /// </summary>
    public bool MovementSounds { get; set; }
}

public sealed partial class MusicLayer
{
    /// <summary>Music for a chapter by its name: { "Practice": "bright" }, or "none" for quiet. A scene's own "music" wins.</summary>
    public Dictionary<string, string>? Chapters { get; set; }
    /// <summary>The music is chosen by the kind of chapter: the video's own for ideas, a lighter one for practice and questions.</summary>
    public bool ByChapter { get; set; }
    /// <summary>The music to both sides and the voice in the middle. Makes the sound track stereo; on one speaker nothing is lost.</summary>
    public bool Wide { get; set; }
}

/// <summary>What key is heard.</summary>
public enum KeyKind { Letter, Space, Enter }

/// <summary>Sounds made here, beside those of <see cref="SoundTrack"/> and <see cref="CompositionSound"/>.</summary>
public static class SoundExtras
{
    /// <summary>The space bar: a longer, lower key than a letter. Enter: a firm key, down and up.</summary>
    public static float[] Key(int variant, KeyKind kind)
    {
        if (kind == KeyKind.Letter) return SoundTrack.Key(variant);
        int rate = SoundTrack.SampleRate, n = rate * (kind == KeyKind.Space ? 48 : 85) / 1000;
        var s = new float[n];
        var random = new Random(4021 + variant * 17);
        double pitch = (kind == KeyKind.Space ? 92 : 112) + random.NextDouble() * 14, level = 3000 + random.NextDouble() * 500, soft = 0;
        for (int i = 0; i < n; i++)
        {
            double t = i / (double)rate, noise = random.NextDouble() * 2 - 1;
            soft = soft * 0.72 + noise * 0.28;
            double v = Math.Exp(-t * 170) * soft * 0.8 + 0.75 * Math.Exp(-t * 75) * Math.Sin(2 * Math.PI * pitch * t);
            // Enter comes up again a moment later, lighter.
            if (kind == KeyKind.Enter && t > 0.045) v += 0.45 * Math.Exp(-(t - 0.045) * 240) * soft * 1.6;
            s[i] = (float)(level * (kind == KeyKind.Enter ? 1.12 : 0.85) * v);
        }
        return s;
    }

    /// <summary>A light tick for a step: a very short wooden tap.</summary>
    public static float[] Tap(int rate)
    {
        int n = rate * 26 / 1000;
        var s = new float[n];
        for (int i = 0; i < n; i++)
        {
            double t = i / (double)rate;
            s[i] = (float)(1500 * Math.Exp(-t * 330) * (Math.Sin(2 * Math.PI * 1850 * t) + 0.5 * Math.Sin(2 * Math.PI * 920 * t)));
        }
        return s;
    }

    /// <summary>How loud room tone is, in dB under full scale: heard as "not silent", not as noise.</summary>
    public const double RoomToneLevel = -66;

    /// <summary>A few seconds of a quiet room, made to repeat without a join being heard: soft low noise.</summary>
    public static float[] RoomTone(int rate, double seconds = 7)
    {
        int n = (int)(rate * seconds), over = rate;
        var random = new Random(771);
        var raw = new double[n + over];
        double low = 0, lower = 0, high = 0;
        for (int i = 0; i < raw.Length; i++)
        {
            double noise = random.NextDouble() * 2 - 1;
            low += 0.06 * (noise - low);          // mostly under 500 Hz
            lower += 0.012 * (low - lower);
            high += 0.002 * (low - high);         // without the rumble
            raw[i] = low * 0.7 + lower * 1.4 - high * 1.2;
        }
        // The end fades into what comes before the start, so the loop joins itself.
        var loop = new double[n];
        for (int i = 0; i < n; i++)
        {
            double k = i < over ? i / (double)over : 1;
            loop[i] = raw[i] * Math.Sqrt(k) + (i < over ? raw[n + i] * Math.Sqrt(1 - k) : 0);
        }
        double rms = Math.Sqrt(loop.Sum(v => v * v) / n), gain = 32768 * Math.Pow(10, RoomToneLevel / 20) / Math.Max(1e-9, rms);
        return loop.Select(v => (float)(v * gain)).ToArray();
    }

    /// <summary>
    /// The same music spread to both sides: what is added on the left is taken away on the right, so the two together are
    /// the music as it was, and one speaker loses none of it.
    /// </summary>
    public sealed class Echo(int rate)
    {
        // Two short echoes of different length, without the lowest notes (which belong in the middle).
        private readonly int _a = (int)(rate * 0.0113), _b = (int)(rate * 0.0197);
        private readonly double _cut = 1 - Math.Exp(-2 * Math.PI * 180 / rate);
        private double _low;

        /// <summary>What to add on the left and take away on the right at sample <paramref name="k"/> of the music, asked for one after another.</summary>
        public float Next(ReadOnlySpan<float> tune, int k)
        {
            double v = (k >= _a ? tune[k - _a] : 0) * 0.62 - (k >= _b ? tune[k - _b] : 0) * 0.5;
            _low += _cut * (v - _low);
            return (float)((v - _low) * 0.95);
        }
    }

    /// <summary>What the finished stereo sound is like: the voice in the middle, and what one speaker would lose. Null for one channel.</summary>
    /// <param name="speaking">Where the voice is heard, for each sample; empty when nobody speaks.</param>
    public static StereoFacts? Stereo(ReadOnlySpan<short> mix, int channels, ReadOnlySpan<bool> speaking)
    {
        if (channels != 2 || mix.Length < 2) return null;
        double left = 0, right = 0, together = 0, apart = 0;
        for (int k = 0; k + 1 < mix.Length; k += 2)
        {
            double l = mix[k], r = mix[k + 1], m = (l + r) / 2;
            apart += (l * l + r * r) / 2;
            together += m * m;
            if (speaking.IsEmpty || speaking[Math.Min(speaking.Length - 1, k / 2)]) { left += l * l; right += r * r; }
        }
        double lean = left > 0 && right > 0 ? 10 * Math.Log10(left / right) : 0;
        double lost = together > 0 && apart > 0 ? Math.Max(0, 10 * Math.Log10(apart / together)) : 0;
        return new StereoFacts(Math.Round(lean, 1), Math.Round(lost, 1));
    }
}

/// <summary>Lean: how much louder the left is than the right while the voice speaks, in dB. Lost: how much quieter the whole is on one speaker.</summary>
public sealed record StereoFacts(double Lean, double Lost)
{
    public bool Fine => Math.Abs(Lean) <= 1.5 && Lost <= 4.5;

    public string Text => string.Create(CultureInfo.InvariantCulture, $"Stereo: the voice is {(Math.Abs(Lean) <= 1.5 ? "in the middle" : Lean > 0 ? "more on the left" : "more on the right")} ({Math.Abs(Lean):0.#} dB between the sides); on one speaker the sound is {Lost:0.#} dB quieter{(Lost <= 4.5 ? "" : ", which loses part of it: turn \"music.wide\" or the pans down")}.");
}

/// <summary>The kinds of chapter music is chosen for.</summary>
public static partial class ChapterMusic
{
    [GeneratedRegex(@"\b(practi[cs]e|exercises?|try|quiz|questions?|your turn|challenge|check)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Practice();

    /// <summary>The music of each scene (null: the video's own), from its own choice, its chapter's, or the kind of its chapter.</summary>
    public static string?[] Choices(VideoComposition c)
    {
        var choices = new string?[c.Scenes.Count];
        var chapter = new string?[c.Scenes.Count];
        string? now = null;
        for (int i = 0; i < c.Scenes.Count; i++) chapter[i] = now = string.IsNullOrWhiteSpace(c.Scenes[i].Chapter) ? now : c.Scenes[i].Chapter!.Trim();
        string light = c.Music?.Style?.Trim().ToLowerInvariant() is "bright" or "upbeat" ? "upbeat" : "bright";
        for (int i = 0; i < c.Scenes.Count; i++)
        {
            var s = c.Scenes[i];
            if (s.Music is { } own && !string.IsNullOrWhiteSpace(own)) { choices[i] = own; continue; }
            if (chapter[i] is not { } name) continue;
            if (c.Music?.Chapters?.FirstOrDefault(p => p.Key.Trim().Equals(name, StringComparison.OrdinalIgnoreCase)) is { Key: not null } set) { choices[i] = set.Value; continue; }
            if (c.Music?.ByChapter == true && IsPractice(c, chapter, name)) choices[i] = light;
        }
        return choices;
    }

    private static bool IsPractice(VideoComposition c, string?[] chapter, string name)
    {
        if (Practice().IsMatch(name)) return true;
        var mine = Enumerable.Range(0, c.Scenes.Count).Where(i => chapter[i] == name).Select(i => c.Scenes[i]).ToList();
        int asked = mine.Count(s => s.Try || s.Asked is not null || s.Choices is { Count: > 0 });
        return asked > 0 && asked * 2 >= mine.Count;
    }

    internal static IEnumerable<string> Problems(VideoComposition c)
    {
        if (c.Music?.Chapters is not { } chapters) yield break;
        var names = c.Scenes.Select(s => s.Chapter?.Trim()).Where(n => !string.IsNullOrEmpty(n)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, choice) in chapters)
        {
            if (!names.Contains(name.Trim())) yield return $"\"music.chapters\": there is no chapter \"{name}\".";
            if (string.IsNullOrWhiteSpace(choice) || !MusicLayer.IsNone(choice) && !MusicBed.Styles.Contains(choice.Trim(), StringComparer.OrdinalIgnoreCase))
                yield return $"\"music.chapters\": \"{name}\" must be {string.Join(", ", MusicBed.Styles)} or none, not \"{choice}\".";
        }
    }
}

/// <summary>
/// The beat of music from its low drum alone, checked before it is used: the strong low sounds are found, an even grid is
/// laid over them, and only a grid that most of them fall on is a beat.
/// </summary>
public static class DrumBeat
{
    /// <summary>A grid of beats and how well the music keeps it.</summary>
    /// <param name="Kept">The share of the beats that a strong low sound falls on.</param>
    /// <param name="Off">How far those are from the grid, in seconds, in the middle of them all.</param>
    public sealed record Grid(double Origin, double Seconds, double Kept, double Off, int Drums)
    {
        public bool Good => Kept >= 0.6 && Off <= 0.022;
    }

    /// <summary>How far from a beat a drum may be and still be on it.</summary>
    private const double Near = 0.05;

    public static Grid? Find(PcmAudio music, double seconds = 90)
    {
        var hits = Hits(music, seconds);
        if (hits.Count < 8) return null;
        double length = Math.Min(seconds, music.Seconds);
        Grid? best = null;
        double bestScore = 0;
        // Each distance between a drum and one of the next few is tried as the beat (or 2, 3 or 4 beats).
        var tried = new HashSet<int>();
        for (int i = 0; i < hits.Count; i++)
            for (int j = i + 1; j < Math.Min(hits.Count, i + 5); j++)
                foreach (int parts in new[] { 1, 2, 3, 4 })
                {
                    double beat = (hits[j].At - hits[i].At) / parts;
                    if (beat is < 0.33 or > 1.5 || !tried.Add((int)Math.Round(beat * 250))) continue;
                    if (Fit(hits, beat, length) is not { } g) continue;
                    // A grid twice as fine catches every drum too, but leaves half its beats empty.
                    double score = g.Kept * g.Drums / hits.Count * (1 - g.Off / Near * 0.5);
                    if (score > bestScore * 1.001) (bestScore, best) = (score, g);
                }
        return best;
    }

    private static Grid? Fit(IReadOnlyList<(double At, double Strength)> hits, double beat, double length)
    {
        // Where the grid starts: the place on the beat where the strongest drums gather.
        double origin = 0, top = -1;
        foreach (var (at, _) in hits)
        {
            double o = at % beat, sum = 0;
            foreach (var h in hits)
            {
                double off = Math.Abs(h.At - o - Math.Round((h.At - o) / beat) * beat);
                if (off < Near) sum += h.Strength * (1 - off / Near);
            }
            if (sum > top) (top, origin) = (sum, o);
        }
        // The line through the drums on the grid gives its exact beat and start; twice, as the first is a little off.
        for (int pass = 0; pass < 3; pass++)
        {
            double n = 0, sk = 0, st = 0, skk = 0, skt = 0;
            foreach (var h in hits)
            {
                double k = Math.Round((h.At - origin) / beat);
                if (Math.Abs(h.At - origin - k * beat) > Near) continue;
                n += h.Strength; sk += h.Strength * k; st += h.Strength * h.At; skk += h.Strength * k * k; skt += h.Strength * k * h.At;
            }
            double d = n * skk - sk * sk;
            if (n <= 0 || d <= 1e-9) return null;
            beat = (n * skt - sk * st) / d;
            origin = (st - beat * sk) / n;
            if (beat is < 0.3 or > 1.6) return null;
        }
        var offs = new List<double>();
        var on = new HashSet<int>();
        foreach (var h in hits)
        {
            int k = (int)Math.Round((h.At - origin) / beat);
            double off = Math.Abs(h.At - origin - k * beat);
            if (off > Near) continue;
            offs.Add(off);
            on.Add(k);
        }
        if (on.Count < 6) return null;
        int first = on.Min(), last = on.Max();
        offs.Sort();
        // The share is of the beats between the first and the last drum: a quiet opening is not held against it.
        return new Grid(origin - Math.Floor(origin / beat + 1e-9) * beat, beat, on.Count / (double)(last - first + 1), offs[offs.Count / 2], on.Count);
    }

    /// <summary>The strong low sounds: when each begins, and how strong it is (1 the strongest).</summary>
    public static IReadOnlyList<(double At, double Strength)> Hits(PcmAudio music, double seconds = 90)
    {
        var samples = music.Samples;
        int rate = music.SampleRate, n = (int)Math.Min(samples.Length, seconds * rate), per = Math.Max(1, rate / 200);   // 5 ms
        int frames = n / per;
        if (frames < 200) return Array.Empty<(double, double)>();
        // Only what a low drum sounds like is left: under about 120 Hz, twice filtered.
        double a = 1 - Math.Exp(-2 * Math.PI * 120 / rate), one = 0, two = 0, slow = 0, b = 1 - Math.Exp(-2 * Math.PI * 28 / rate);
        // Its loudness as an ear follows it: up at once, down over about 40 ms, so the waves of a low note are not hits.
        double envelope = 0, fall = Math.Exp(-1 / (0.04 * rate));
        var level = new double[frames];
        for (int f = 0; f < frames; f++)
        {
            double sum = 0;
            for (int k = f * per; k < (f + 1) * per; k++)
            {
                one += a * (samples[k] - one);
                two += a * (one - two);
                slow += b * (two - slow);
                envelope = Math.Max(Math.Abs(two - slow), envelope * fall);
                sum += envelope;
            }
            level[f] = sum / per;
        }
        // How much louder than just before: a drum rises at once, a bass note slowly.
        var rise = new double[frames];
        for (int f = 4; f < frames; f++) rise[f] = Math.Max(0, (level[f] + level[f - 1]) / 2 - (level[f - 3] + level[f - 4]) / 2);
        double most = rise.OrderByDescending(v => v).Take(Math.Max(1, frames / 200)).DefaultIfEmpty(0).Average();
        if (most < 30) return Array.Empty<(double, double)>();
        var hits = new List<(double, double)>();
        int wait = 0;
        for (int f = 2; f < frames - 2; f++)
        {
            // A drum stands out from what was there before; a low note that only swells does not.
            if (f < wait || rise[f] < most * 0.35 || rise[f] < level[f] * 0.3 || rise[f] < rise[f - 1] || rise[f] < rise[f + 1] || rise[f] < rise[f + 2] || rise[f] < rise[f - 2]) continue;
            // The moment it starts: back to where the rise was half as steep.
            int start = f;
            while (start > 0 && start > f - 8 && rise[start - 1] > rise[f] * 0.3) start--;
            hits.Add(((start - 1.5) * per / (double)rate, Math.Min(1, rise[f] / most)));
            wait = f + 24;   // a drum is not hit again within 0.12 s
        }
        return hits;
    }

    /// <summary>
    /// The finished sound listened to again: how many of these moments (cuts) have a low drum on them, and how far off it is
    /// in the middle of them all. Null when the sound has no drums to compare with.
    /// </summary>
    public static (int On, int Of, double Off)? Check(ReadOnlySpan<short> mix, int rate, int channels, IReadOnlyList<double> moments)
    {
        if (moments.Count == 0) return null;
        // Ten minutes are listened to at a time, with a little of what comes before, so a long video is not held whole.
        int frames = mix.Length / channels, part = 600 * rate, before = 2 * rate, end = (int)Math.Min(frames, (moments.Max() + 2) * rate);
        var hits = new List<(double At, double Strength)>();
        for (int from = 0; from < end; from += part)
        {
            int start = Math.Max(0, from - before), to = Math.Min(end, from + part + rate);
            var one = new short[to - start];
            for (int k = 0; k < one.Length; k++)
                one[k] = channels == 2 ? (short)((mix[2 * (start + k)] + mix[2 * (start + k) + 1]) / 2) : mix[start + k];
            foreach (var (at, strength) in Hits(new PcmAudio(rate, one), double.MaxValue))
                if (start + at * rate is var place && place >= from && place < from + part) hits.Add((place / rate, strength));
        }
        if (hits.Count < 4) return null;
        var offs = moments.Select(m => hits.Min(h => Math.Abs(h.At - m))).OrderBy(o => o).ToList();
        return (offs.Count(o => o <= Near), offs.Count, offs[offs.Count / 2]);
    }
}
