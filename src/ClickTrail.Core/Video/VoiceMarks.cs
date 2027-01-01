using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace ClickTrail.Core.Video;

/// <summary>How a stretch of the narration is to be said: its first word, how many words, its pace, and how much louder or softer.</summary>
public readonly record struct SpokenMark(int First, int Words, double Pace, double Decibels);

/// <summary>
/// Marks in the narration that say how it is spoken: <c>*word*</c> is stressed, <c>[slow]…[/slow]</c>, <c>[fast]…[/fast]</c>
/// and <c>[soft]…[/soft]</c> set a stretch, <c>[pause]</c> waits a beat and <c>[pause 1.5]</c> that many seconds.
/// <c>`code`</c> is read the way people say it. None of the marks is shown in captions.
/// </summary>
public static partial class VoiceMarks
{
    /// <summary>Stressed: a little slower and louder, as a speaker leans on a word.</summary>
    private const double StressPace = 0.87, StressDecibels = 2.4, SlowPace = 0.84, FastPace = 1.14, SoftPace = 0.97, SoftDecibels = -5;

    [GeneratedRegex(@"\[(?<close>/?)(?<tag>slow|fast|soft|stress)\]|(?<pause>\[pause(?:\s+(?<s>\d+(?:\.\d+)?)\s*s?)?\])|(?<open>(?<![\w*])\*(?=[^\s*]))|(?<end>(?<=[^\s*])\*(?![\w*]))|(?<code>`)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Mark();

    /// <summary>A pause mark, with its seconds when it says them.</summary>
    [GeneratedRegex(@"\s*\[pause(?:\s+(?<s>\d+(?:\.\d+)?)\s*s?)?\]\s*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    internal static partial Regex Pause();

    /// <summary>The narration's words as shown and counted: every mark taken out.</summary>
    public static string Words(string? narration) =>
        string.IsNullOrEmpty(narration) ? "" : narration.IndexOfAny(Signs) < 0 ? narration : Mark().Replace(Paired(narration), m => m.Groups["pause"].Success ? " " : "").Replace(LoneStar, '*');

    private static readonly char[] Signs = { '[', '*', '`' };

    /// <summary>A star without its partner is only a star: such ones are kept out of the reading of marks.</summary>
    private const char LoneStar = '\uE02A';

    private static string Paired(string text)
    {
        if (!text.Contains('*', StringComparison.Ordinal)) return text;
        var sb = new StringBuilder(text);
        int? open = null;
        foreach (Match m in Mark().Matches(text))
        {
            if (m.Groups["open"].Success)
            {
                if (open is { } alone) sb[alone] = LoneStar;
                open = m.Index;
            }
            else if (m.Groups["end"].Success)
            {
                if (open is null) sb[m.Index] = LoneStar; else open = null;
            }
        }
        if (open is { } last) sb[last] = LoneStar;
        return sb.ToString();
    }

    /// <summary>Each word as shown, and whether it is part of code (between backticks).</summary>
    public static IReadOnlyList<(string Text, bool Code)> WordList(string narration) => Places(narration).Select(w => (w.Text, w.Code)).ToList();

    /// <summary>Each word as shown, whether it is part of code, and where it stands in the narration as it is written.</summary>
    public static IReadOnlyList<(string Text, bool Code, int From, int To)> Places(string narration)
    {
        var list = new List<(string, bool, int, int)>();
        bool code = false;
        var word = new StringBuilder();
        int from = 0, to = 0;
        void End(bool isCode)
        {
            if (word.Length > 0) list.Add((word.ToString(), isCode, from, to));
            word.Clear();
        }
        string text = Paired(narration);
        int at = 0;
        bool started = false;
        void Plain(int first, int last)
        {
            for (int i = first; i < last; i++)
            {
                char ch = text[i];
                if (char.IsWhiteSpace(ch)) { End(started); started = code; continue; }
                if (word.Length == 0) (started, from) = (code, i);
                word.Append(ch == LoneStar ? '*' : ch);
                to = i + 1;
            }
        }
        foreach (Match m in Mark().Matches(text))
        {
            Plain(at, m.Index);
            at = m.Index + m.Length;
            if (m.Groups["pause"].Success) End(started);
            else if (m.Groups["code"].Success) { code = !code; if (code && word.Length == 0) started = true; }
        }
        Plain(at, text.Length);
        End(started);
        return list;
    }

    /// <summary>
    /// The narration to be spoken (pauses and code marks stay for the voice, the others are taken out), and what each
    /// marked stretch asks for, by its place among the words.
    /// </summary>
    /// <param name="codePace">The pace of code between backticks (1: as the rest).</param>
    public static (string Text, IReadOnlyList<SpokenMark> Marks) Read(string narration, double codePace = 1)
    {
        var marks = new List<SpokenMark>();
        var text = new StringBuilder();
        var open = new List<(string Tag, int From)>();
        string source = Paired(narration);
        int words = 0, at = 0, codeFrom = -1;
        bool inWord = false;
        void Copy(string piece)
        {
            foreach (char ch in piece)
            {
                bool space = char.IsWhiteSpace(ch);
                if (!space && !inWord) words++;
                inWord = !space;
                text.Append(ch == LoneStar ? '*' : ch);
            }
        }
        // The word a mark opens before is the next one, unless it stands inside a word.
        int Here() => inWord ? words - 1 : words;
        void Close(string tag)
        {
            int k = open.FindLastIndex(o => o.Tag == tag);
            if (k < 0) return;
            int from = open[k].From, count = words - from;
            open.RemoveAt(k);
            if (count <= 0) return;
            marks.Add(tag switch
            {
                "slow" => new SpokenMark(from, count, SlowPace, 0),
                "fast" => new SpokenMark(from, count, FastPace, 0),
                "soft" => new SpokenMark(from, count, SoftPace, SoftDecibels),
                _ => new SpokenMark(from, count, StressPace, StressDecibels),
            });
        }
        foreach (Match m in Mark().Matches(source))
        {
            Copy(source[at..m.Index]);
            at = m.Index + m.Length;
            if (m.Groups["pause"].Success) { text.Append(' ').Append(m.Value).Append(' '); inWord = false; }
            else if (m.Groups["code"].Success)
            {
                text.Append('`');
                if (codeFrom < 0) codeFrom = Here();
                else
                {
                    if (codePace < 0.999 && words > codeFrom) marks.Add(new SpokenMark(codeFrom, words - codeFrom, codePace, 0));
                    codeFrom = -1;
                }
            }
            else if (m.Groups["open"].Success) open.Add(("star", Here()));
            else if (m.Groups["end"].Success) Close("star");
            else if (m.Groups["close"].Length > 0) Close(m.Groups["tag"].Value.ToLowerInvariant());
            else open.Add((m.Groups["tag"].Value.ToLowerInvariant(), Here()));
        }
        Copy(source[at..]);
        foreach (var (tag, _) in open.ToList()) Close(tag);   // one left open lasts to the end
        return (text.ToString(), marks.OrderBy(m => m.First).ToList());
    }

    /// <summary>What is wrong with the marks of a narration.</summary>
    internal static IEnumerable<string> Problems(string? narration)
    {
        if (narration is null || !narration.Contains('[', StringComparison.Ordinal)) yield break;
        var open = new List<string>();
        foreach (Match m in Mark().Matches(narration))
        {
            if (!m.Groups["tag"].Success)
            {
                if (m.Groups["s"].Success && double.TryParse(m.Groups["s"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double wait) && wait > 20) yield return $"\"{m.Value}\" waits too long: at most 20 seconds.";
                continue;
            }
            string tag = m.Groups["tag"].Value.ToLowerInvariant();
            if (m.Groups["close"].Length == 0) open.Add(tag);
            else if (!open.Remove(tag)) yield return $"\"[/{tag}]\" has no \"[{tag}]\" before it.";
        }
        foreach (var tag in open.Distinct()) yield return $"\"[{tag}]\" has no \"[/{tag}]\" after it.";
    }
}

/// <summary>Changes how a stretch of speech is said after it is made: slower or faster at the same pitch, louder or softer.</summary>
public static class VoiceShaping
{
    /// <summary>
    /// The speech with each marked stretch at its own pace and level. The rest is the very same sound.
    /// </summary>
    /// <param name="parts">Stretches in seconds of the speech, with their pace (1 as it is) and decibels.</param>
    public static PcmAudio Apply(PcmAudio audio, IReadOnlyList<(double From, double To, double Pace, double Decibels)> parts)
    {
        if (parts.Count == 0 || audio.Length == 0) return audio;
        var samples = audio.Samples;   // taken once: a long sound lies in a file
        int rate = audio.SampleRate, n = samples.Length;
        // The pace and level at each hundredth of a second, passing softly from one to the next.
        int per = Math.Max(1, rate / 100), steps = n / per + 2;
        var pace = new double[steps];
        var level = new double[steps];
        Array.Fill(pace, 1);
        foreach (var (from, to, p, d) in parts)
            for (int k = Math.Max(0, (int)Math.Round(from * 100)); k < Math.Min(steps, (int)Math.Round(to * 100)); k++)
            {
                pace[k] *= Math.Clamp(p, 0.5, 2);
                level[k] += Math.Clamp(d, -24, 8);
            }
        Soften(pace, 3);
        Soften(level, 4);
        var sound = new float[n];
        for (int i = 0; i < n; i++)
        {
            double at = i / (double)per;
            int k = (int)at;
            double db = level[k] + (level[Math.Min(steps - 1, k + 1)] - level[k]) * (at - k);
            sound[i] = db == 0 ? samples[i] : (float)(samples[i] * Math.Pow(10, db / 20));
        }
        var thoughts = audio.Thoughts;
        if (pace.Any(p => Math.Abs(p - 1) > 0.005))
        {
            // What comes after a slower or faster stretch is heard later or earlier than before.
            var places = new List<(int From, int To)>();
            sound = Stretch(sound, rate, k => pace[Math.Min(steps - 1, k / per)], places);
            thoughts = thoughts?.Select(t => t with { Start = Moved(places, (int)Math.Round(t.Start * rate), sound.Length) / (double)rate }).ToList();
        }
        var made = new short[sound.Length];
        for (int i = 0; i < made.Length; i++) made[i] = (short)Math.Clamp(Math.Round(sound[i]), short.MinValue, short.MaxValue);
        return audio with { Samples = made, Thoughts = thoughts };
    }

    /// <summary>Where a sample of a sound is in the stretched one.</summary>
    private static int Moved(List<(int From, int To)> places, int sample, int length)
    {
        int k = places.FindLastIndex(p => p.From <= sample);
        return Math.Clamp(k < 0 ? sample : places[k].To + sample - places[k].From, 0, length);
    }

    /// <summary>The whole of a speech at another pace (0.85 is slower), at the same pitch.</summary>
    public static PcmAudio Paced(PcmAudio audio, double pace)
    {
        if (audio.Length == 0 || Math.Abs(pace - 1) < 0.003) return audio;
        var sound = Array.ConvertAll(audio.Samples, s => (float)s);
        double at = Math.Clamp(pace, 0.5, 2);
        return new PcmAudio(audio.SampleRate, Array.ConvertAll(Stretch(sound, audio.SampleRate, _ => at), v => (short)Math.Clamp(MathF.Round(v), short.MinValue, short.MaxValue)));
    }

    private static void Soften(double[] v, int reach)
    {
        var from = (double[])v.Clone();
        for (int i = 0; i < v.Length; i++)
        {
            double sum = 0;
            int count = 0;
            for (int k = Math.Max(0, i - reach); k <= Math.Min(v.Length - 1, i + reach); k++) { sum += from[k]; count++; }
            v[i] = sum / count;
        }
    }

    /// <summary>
    /// The sound played at another pace with its pitch kept: short overlapping pieces are laid closer together or further
    /// apart, each taken from where it fits the piece before it best. Where the pace is 1 the sound is copied as it is.
    /// </summary>
    /// <param name="places">Gets the sample at which each piece begins, in the sound and in what is made of it.</param>
    internal static float[] Stretch(float[] x, int rate, Func<int, double> pace, List<(int From, int To)>? places = null)
    {
        int hop = Math.Max(16, (int)(rate * 0.012)), size = 2 * hop, seek = Math.Max(8, (int)(rate * 0.009));
        var window = new float[size];
        for (int i = 0; i < size; i++) window[i] = (float)(0.5 - 0.5 * Math.Cos(2 * Math.PI * (i + 0.5) / size));
        var output = new List<float>(x.Length + rate);
        var tail = new float[hop];
        // The first piece is the start of the sound itself: its first half is copied, its second half waits to be joined.
        places?.Add((0, 0));
        for (int i = 0; i < hop && i < x.Length; i++) output.Add(x[i]);
        for (int i = 0; i < hop; i++) tail[i] = At(x, i + hop) * window[hop + i];
        // "at" is where the last piece was taken from; "wanted" where the next should be.
        int at = 0;
        double wanted = 0;
        while (true)
        {
            double p = pace(Math.Clamp((int)wanted, 0, Math.Max(0, x.Length - 1)));
            wanted += hop * p;
            if (wanted >= x.Length - hop) break;
            int natural = at + hop, near = (int)Math.Round(wanted);
            int best = near;
            if (Math.Abs(p - 1) < 0.003 && Math.Abs(natural - near) <= seek) best = natural;   // carrying straight on
            else
            {
                // The place near the wanted one whose start is most like how the last piece would have carried on.
                double bestScore = double.MinValue;
                for (int s = -seek; s <= seek; s++)
                {
                    int from = near + s;
                    if (from < 0 || from + hop >= x.Length) continue;
                    double dot = 0, power = 1;
                    for (int i = 0; i < hop; i += 2)
                    {
                        double a = At(x, natural + i), b = x[from + i];
                        dot += a * b;
                        power += b * b;
                    }
                    double score = dot / Math.Sqrt(power);
                    if (score > bestScore) (bestScore, best) = (score, from);
                }
            }
            places?.Add((best, output.Count));
            for (int i = 0; i < hop; i++) output.Add(tail[i] + At(x, best + i) * window[i]);
            for (int i = 0; i < hop; i++) tail[i] = At(x, best + hop + i) * window[hop + i];
            at = best;
            if (Math.Abs(p - 1) < 0.003) wanted = best;
        }
        // What is left carries straight on from the last piece.
        for (int i = 0; i < hop; i++) output.Add(tail[i] + At(x, at + hop + i) * window[i]);
        for (int i = at + 2 * hop; i < x.Length; i++) output.Add(x[i]);
        return output.ToArray();
    }

    private static float At(float[] x, int i) => i >= 0 && i < x.Length ? x[i] : 0;
}
