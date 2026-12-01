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
