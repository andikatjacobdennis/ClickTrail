using System.IO;
using ClickTrail.Core.Video;

namespace ClickTrail.Tests;

/// <summary>
/// A voice made of tones: each different word has a pitch of its own, so that <see cref="ToneListener"/> can tell from nothing but the sound which word is said
/// and when. Sound that is cut at the wrong place, moved or mixed up is heard as such.
/// </summary>
internal sealed class MadeSpeech
{
    public const int Rate = 16_000;
    private readonly List<string> _known = new();

    /// <summary>Words said one after the other, with a pause after each sentence.</summary>
    public static List<TimedWord> Timed(string text, double start = 0.5, double word = 0.22, double gap = 0.06, double pause = 0.6)
    {
        var said = new List<TimedWord>();
        foreach (var w in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            said.Add(new TimedWord(w, Math.Round(start, 3), Math.Round(start + word, 3)));
            start += word + (SpokenWords.EndsSentence(w) ? pause : gap);
        }
        return said;
    }

    /// <summary>So many different words, in sentences of five.</summary>
    public static string Words(int count, int first = 0) => string.Join(' ', Enumerable.Range(first, count)
        .Select(k => ((k - first) % 5, Word(k)) switch { (0, var w) => char.ToUpperInvariant(w[0]) + w[1..], (4, var w) => w + ".", var (_, w) => w }));

    /// <summary>A made-up word that no other number has: "bafo", "balu".</summary>
    private static string Word(int k)
    {
        const string first = "bdfgklmnprst", second = "aeiou";
        string text = "";
        for (int n = k + 60; n > 0; n /= 60) text = $"{first[n % 60 / 5]}{second[n % 60 % 5]}" + text;
        return text;
    }

    private double Pitch(string word)
    {
        int at = _known.IndexOf(word);
        if (at < 0) { at = _known.Count; _known.Add(word); }
        return 220 + at * 22;
    }

    /// <summary>The word with a pitch; empty for a sound that is none of them.</summary>
    internal string Named(double pitch) => (int)Math.Round((pitch - 220) / 22) is var at && at >= 0 && at < _known.Count && Math.Abs(pitch - 220 - at * 22) < 8 ? _known[at] : "";

    public PcmAudio Sound(double seconds, IReadOnlyList<TimedWord> words, int rate = Rate)
    {
        var samples = new short[(int)Math.Round(seconds * rate)];
        foreach (var w in words)
        {
            double pitch = Pitch(w.Text);
            int from = (int)Math.Round(w.Start * rate), count = (int)Math.Round((w.End - w.Start) * rate), soft = rate / 200;
            for (int k = 0; k < count && from + k < samples.Length; k++)
                samples[from + k] = (short)(9000 * Math.Min(1, Math.Min(k, count - 1 - k) / (double)soft) * Math.Sin(k * pitch * Math.Tau / rate));
        }
        return new PcmAudio(rate, samples);
    }

    public void Save(string path, double seconds, IReadOnlyList<TimedWord> words, int rate = Rate) => File.WriteAllBytes(path, Sound(seconds, words, rate).ToWav());
}

/// <summary>Hears a <see cref="MadeSpeech"/>.</summary>
internal sealed class ToneListener(MadeSpeech speech) : ISpeechReader
{
    public int Reads, Rests;
    /// <summary>The longest piece of sound it was given, in seconds.</summary>
    public double Longest;
    public double Heard;
    public Action? Before;
    public Func<string, bool> Knows = _ => true;
    /// <summary>What it hears instead of a word.</summary>
    public Func<string, string>? Says;

    public bool IsInstalled { get; set; } = true;
    public bool IsAvailable => IsInstalled;
    public string SizeText => "466 MB";
    public bool Understands(string language) => Knows(language);
    public Task DownloadAsync(IProgress<double>? progress, CancellationToken ct) { IsInstalled = true; return Task.CompletedTask; }
    public void Remove() => IsInstalled = false;
    public void Rest() => Rests++;

    public IReadOnlyList<TimedWord> Read(PcmAudio sound, CancellationToken ct)
    {
        Before?.Invoke();
        ct.ThrowIfCancellationRequested();
        Reads++;
        Longest = Math.Max(Longest, sound.Seconds);
        Heard += sound.Seconds;
        var words = new List<TimedWord>();
        int rate = sound.SampleRate, w = rate / 200, windows = sound.Samples.Length / w;
        int? from = null;
        for (int i = 0; i <= windows; i++)
        {
            bool loud = i < windows && Loud(sound.Samples, i * w, w);
            if (loud) { from ??= i; continue; }
            if (from is not { } first) continue;
            from = null;
            if ((i - first) * w < rate * 0.04) continue;
            string word = speech.Named(Pitch(sound.Samples, first * w, (i - first) * w, rate));
            if (Says is not null) word = Says(word);
            if (word.Length > 0) words.Add(new TimedWord(word, first * w / (double)rate, i * w / (double)rate));
        }
        return words;
    }

    private static bool Loud(short[] samples, int from, int count)
    {
        double sum = 0;
        for (int k = from; k < from + count; k++) sum += (double)samples[k] * samples[k];
        return Math.Sqrt(sum / count) > 700;
    }

    /// <summary>How often the sound goes up through zero in a second.</summary>
    private static double Pitch(short[] samples, int from, int count, int rate)
    {
        double first = -1, last = -1;
        int times = 0;
        for (int k = from + 1; k < from + count; k++)
        {
            if (samples[k - 1] >= 0 || samples[k] < 0) continue;
            double at = k - samples[k] / (double)(samples[k] - samples[k - 1]);
            if (first < 0) first = at; else times++;
            last = at;
        }
        return times == 0 ? 0 : times * (double)rate / (last - first);
    }
}
