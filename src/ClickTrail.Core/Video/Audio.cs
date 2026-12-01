namespace ClickTrail.Core.Video;

/// <summary>Mono 16-bit sound.</summary>
public sealed record PcmAudio(int SampleRate, short[] Samples)
{
    public double Seconds => Samples.Length / (double)SampleRate;

    /// <summary>The loudest sample (0 to 32768).</summary>
    public int Peak => Samples.Length == 0 ? 0 : Samples.Max(s => Math.Abs((int)s));

    /// <summary>
    /// The same sound made louder or softer so its loudest moment is <paramref name="peak"/>, so every step's
    /// narration plays at the same level. Silence stays silence; very quiet sound is raised at most 8 times.
    /// </summary>
    public PcmAudio Normalize(int peak = 23_000)
    {
        int now = Peak;
        if (now < 64) return this;
        double gain = Math.Min(8.0, peak / (double)now);
        return this with { Samples = Samples.Select(s => (short)Math.Clamp(Math.Round(s * gain), short.MinValue, short.MaxValue)).ToArray() };
    }

    /// <summary>The same sound at another sample rate (linear interpolation; plenty for speech).</summary>
    public PcmAudio Resample(int rate)
    {
        if (rate == SampleRate || Samples.Length == 0) return this with { SampleRate = rate, Samples = rate == SampleRate ? Samples : Array.Empty<short>() };
        int length = (int)((long)Samples.Length * rate / SampleRate);
        var output = new short[length];
        double step = SampleRate / (double)rate;
        for (int i = 0; i < length; i++)
        {
            double pos = i * step;
            int a = (int)pos;
            int b = Math.Min(a + 1, Samples.Length - 1);
            double f = pos - a;
            output[i] = (short)Math.Round(Samples[a] * (1 - f) + Samples[b] * f);
        }
        return new PcmAudio(rate, output);
    }

    /// <summary>Reads mono or stereo 16-bit PCM from a WAV file's bytes (stereo is mixed down).</summary>
    public static PcmAudio FromWav(byte[] wav)
    {
        if (wav.Length < 44 || wav[0] != 'R' || wav[1] != 'I' || wav[8] != 'W') throw new InvalidDataException("Not a WAV file.");
        int pos = 12, channels = 1, rate = 16000, bits = 16;
        while (pos + 8 <= wav.Length)
        {
            string id = System.Text.Encoding.ASCII.GetString(wav, pos, 4);
            int size = BitConverter.ToInt32(wav, pos + 4);
            int body = pos + 8;
            if (size < 0 || body + size > wav.Length) size = wav.Length - body;
            if (id == "fmt ")
            {
                channels = BitConverter.ToInt16(wav, body + 2);
                rate = BitConverter.ToInt32(wav, body + 4);
                bits = BitConverter.ToInt16(wav, body + 14);
            }
            else if (id == "data")
            {
                if (bits != 16) throw new InvalidDataException("Only 16-bit sound is supported.");
                int frames = size / (2 * Math.Max(1, channels));
                var samples = new short[frames];
                for (int i = 0; i < frames; i++)
                {
                    int sum = 0;
                    for (int c = 0; c < channels; c++) sum += BitConverter.ToInt16(wav, body + (i * channels + c) * 2);
                    samples[i] = (short)(sum / Math.Max(1, channels));
                }
                return new PcmAudio(rate, samples);
            }
            pos = body + size + (size & 1);
        }
        throw new InvalidDataException("The WAV file has no sound data.");
    }

    /// <summary>A WAV file (mono, 16-bit) for these samples.</summary>
    public byte[] ToWav()
    {
        var data = new byte[Samples.Length * 2];
        Buffer.BlockCopy(Samples, 0, data, 0, data.Length);
        using var ms = new MemoryStream(44 + data.Length);
        using var w = new BinaryWriter(ms);
        w.Write("RIFF"u8); w.Write(36 + data.Length); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(SampleRate); w.Write(SampleRate * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8); w.Write(data.Length); w.Write(data);
        w.Flush();
        return ms.ToArray();
    }
}

/// <summary>Speaks text on this computer (the voices installed with Windows).</summary>
public interface INarrator
{
    bool IsAvailable { get; }
    IReadOnlyList<string> Voices { get; }
    /// <summary>The spoken text as sound; null when it could not be spoken.</summary>
    Task<PcmAudio?> SpeakAsync(string text, string? voice, CancellationToken ct = default);
}

/// <summary>
/// The sound track of a video made from the steps: each step's narration starts shortly after its step begins, and a
/// soft click plays where each click happens. Sounds never overlap the next step (steps are made long enough).
/// </summary>
public static class SoundTrack
{
    public const int SampleRate = 48_000;
    public const double NarrationDelay = 0.35;

    /// <summary>How long each step must last so its narration fits (narration plus a short pause).</summary>
    public static double MinimumSeconds(PcmAudio? narration) => narration is null ? 0 : NarrationDelay + narration.Seconds + 0.6;

    public static short[] Mix(VideoPlan plan, IReadOnlyDictionary<int, PcmAudio> narrations, bool clicks)
    {
        var track = new float[(int)Math.Ceiling(plan.Duration * SampleRate) + SampleRate / 10];
        foreach (var seg in plan.Segments)
        {
            if (narrations.TryGetValue(seg.StepNumber, out var speech))
            {
                var s = speech.Normalize().Resample(SampleRate).Samples;
                int at = (int)((seg.Start + NarrationDelay) * SampleRate);
                for (int i = 0; i < s.Length && at + i < track.Length; i++) track[at + i] += s[i];
            }
            if (clicks && seg.Click is not null && !seg.IsCard)
            {
                // The click sounds when the ripple starts (35% into the step, see VideoPlan.Frame).
                int at = (int)((seg.Start + seg.Duration * 0.35) * SampleRate);
                var tick = Click();
                for (int i = 0; i < tick.Length && at + i < track.Length; i++) track[at + i] += tick[i];
            }
        }
        var output = new short[track.Length];
        for (int i = 0; i < track.Length; i++) output[i] = (short)Math.Clamp(Math.Round(track[i]), short.MinValue, short.MaxValue);
        return output;
    }

    /// <summary>
    /// A soft keyboard key sound (made here, no sound files): a short filtered noise burst with a low thump, a little
    /// different each time (<paramref name="variant"/>) so typing does not sound mechanical.
    /// </summary>
    public static float[] Key(int variant)
    {
        int n = SampleRate * 30 / 1000;
        var s = new float[n];
        var random = new Random(9173 + variant * 31);
        double pitch = 150 + random.NextDouble() * 60, level = 2600 + random.NextDouble() * 1200, prev = 0;
        for (int i = 0; i < n; i++)
        {
            double t = i / (double)SampleRate;
            double noise = random.NextDouble() * 2 - 1;
            prev = prev * 0.55 + noise * 0.45; // softened clicks, less hiss
            s[i] = (float)(level * (Math.Exp(-t * 260) * prev + 0.6 * Math.Exp(-t * 120) * Math.Sin(2 * Math.PI * pitch * t)));
        }
        return s;
    }

    /// <summary>A soft mouse-click sound: two short decaying tones (made here, no sound files).</summary>
    public static float[] Click()
    {
        int n = SampleRate * 45 / 1000;
        var s = new float[n];
        for (int i = 0; i < n; i++)
        {
            double t = i / (double)SampleRate;
            double env = Math.Exp(-t * 160);
            double second = i > SampleRate * 18 / 1000 ? Math.Exp(-(t - 0.018) * 200) : 0;
            s[i] = (float)(9000 * (env * Math.Sin(2 * Math.PI * 2100 * t) + 0.7 * second * Math.Sin(2 * Math.PI * 1500 * t)));
        }
        return s;
    }
}

/// <summary>A voice model that is downloaded once and then speaks on this computer.</summary>
public interface IVoiceModel
{
    bool IsInstalled { get; }
    /// <summary>The download's size for people ("330 MB").</summary>
    string SizeText { get; }
    /// <summary>Downloads and unpacks the model (progress 0 to 1). Nothing is kept unless it completes.</summary>
    Task DownloadAsync(IProgress<double>? progress, CancellationToken ct);
    void Remove();
}

/// <summary>The sound of a composed video: voice-over per scene, click sounds with each ripple, and music lowered under the voice.</summary>
public static class CompositionSound
{
    /// <param name="narrations">Each scene's speech by scene index.</param>
    /// <param name="music">Background music, or null.</param>
    public static short[] Mix(CompositionTimeline timeline, IReadOnlyDictionary<int, PcmAudio> narrations, PcmAudio? music)
    {
        int rate = SoundTrack.SampleRate;
        var c = timeline.Composition;
        int length = (int)Math.Ceiling(timeline.Duration * rate) + rate / 10;
        var voice = new float[length];
        var speaking = new bool[length];
        for (int i = 0; i < c.Scenes.Count; i++)
        {
            double start = timeline.Starts[i];
            if (narrations.TryGetValue(i, out var speech))
            {
                var s = speech.Normalize().Resample(rate).Samples;
                int at = (int)((start + c.Scenes[i].NarrationStart) * rate);
                for (int k = 0; k < s.Length && at + k < length; k++)
                {
                    voice[at + k] += s[k];
                    speaking[at + k] = true;
                }
            }
            int keyIndex = 0;
            foreach (var at0 in timeline.KeyTimes(i))
            {
                var key = SoundTrack.Key(keyIndex++);
                int at = (int)((start + at0) * rate);
                for (int k = 0; k < key.Length && at + k < length; k++) voice[at + k] += key[k];
            }
            if (!c.Voice.ClickSounds) continue;
            foreach (var o in c.Scenes[i].Overlays.Where(o => o.Type == OverlayType.Ripple))
            {
                var tick = SoundTrack.Click();
                int at = (int)((start + o.Start) * rate);
                for (int k = 0; k < tick.Length && at + k < length; k++) voice[at + k] += tick[k];
            }
        }
        if (music is { Samples.Length: > 0 } m && c.Music is { } layer)
        {
            var tune = m.Resample(rate).Samples;
            double gain = Math.Clamp(layer.Volume, 0, 1);
            // The duck level follows the voice smoothly (a quarter second down, half a second back up).
            double duck = 1, down = 1.0 / (0.25 * rate), up = 1.0 / (0.5 * rate);
            int fade = rate; // one second in and out
            for (int k = 0; k < length; k++)
            {
                double target = layer.Duck && Speaking(speaking, k, rate) ? 0.3 : 1;
                duck = duck > target ? Math.Max(target, duck - down) : Math.Min(target, duck + up);
                double edge = Math.Min(1, Math.Min(k / (double)fade, (length - k) / (double)fade));
                voice[k] += (float)(tune[k % tune.Length] * gain * duck * edge);
            }
        }
        var output = new short[length];
        for (int k = 0; k < length; k++) output[k] = (short)Math.Clamp(Math.Round(voice[k]), short.MinValue, short.MaxValue);
        return output;
    }

    /// <summary>True when the voice speaks near this sample (within a tenth of a second ahead), so ducking starts before the first word.</summary>
    private static bool Speaking(bool[] speaking, int k, int rate)
    {
        int ahead = Math.Min(speaking.Length - 1, k + rate / 10);
        return speaking[k] || speaking[ahead];
    }
}

/// <summary>
/// How narration is phrased when it is spoken: split into phrases at sentence ends and colons, each followed by a
/// pause a person would make, and the silence at a phrase's edges trimmed so the pauses are what is heard.
/// </summary>
public static class SpeechPhrasing
{
    public const double SentencePause = 0.38, QuestionPause = 0.55, ColonPause = 0.3;

    private static readonly System.Text.RegularExpressions.Regex Boundary =
        new(@"(?<=[.!?:])\s+(?=[\p{Lu}\p{N}""'(])", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    public static IReadOnlyList<(string Text, double PauseAfter)> Phrases(string text)
    {
        var list = new List<(string, double)>();
        foreach (var raw in Boundary.Split(text.Trim()))
        {
            var phrase = raw.Trim();
            if (phrase.Length == 0) continue;
            double pause = phrase[^1] switch { '?' => QuestionPause, ':' => ColonPause, _ => SentencePause };
            list.Add((phrase, pause));
        }
        return list;
    }

    /// <summary>The samples without the near-silence at their start and end (a few milliseconds kept, faded, so nothing clicks).</summary>
    public static float[] Trim(float[] samples, int rate)
    {
        if (samples.Length == 0) return samples;
        float peak = 0;
        foreach (var s in samples) peak = Math.Max(peak, Math.Abs(s));
        if (peak <= 0) return Array.Empty<float>();
        float threshold = peak * 0.02f;
        int first = Array.FindIndex(samples, s => Math.Abs(s) > threshold);
        int last = Array.FindLastIndex(samples, s => Math.Abs(s) > threshold);
        int keep = rate * 30 / 1000;
        first = Math.Max(0, first - keep);
        last = Math.Min(samples.Length - 1, last + keep);
        var result = samples[first..(last + 1)];
        int fade = Math.Min(rate * 8 / 1000, result.Length / 2);
        for (int i = 0; i < fade; i++)
        {
            float k = i / (float)fade;
            result[i] *= k;
            result[^(i + 1)] *= k;
        }
        return result;
    }
}