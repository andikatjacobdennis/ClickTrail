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

    /// <summary>
    /// The same sound, except where it stops dead: loud, then silent within a few milliseconds, which is heard as a
    /// click. Some voice recordings end a word like that, before their closing silence or at the very end of the file.
    /// The <paramref name="seconds"/> before each such stop are faded down to the silence (and a file that starts in
    /// the middle of a sound is faded in). Everything else, including every sound that dies away by itself, is left
    /// exactly as it is.
    /// </summary>
    public PcmAudio SoftCuts(double seconds = 0.02)
    {
        const double silent = 60, loud = 600; // on average: near silence; about −35 dBFS
        int n = Samples.Length, w = Math.Max(1, SampleRate * 3 / 1000), run = Math.Max(w, SampleRate / 100);
        int fade = Math.Min(n / 2, (int)(seconds * SampleRate));
        if (fade < 2 || n < w * 2) return this;
        // A sample's size; past the end of the file counts as silence (a file can end a moment after a cut).
        int Size(int k) => k < n ? Math.Abs((int)Samples[k]) : 0;
        long Sum(int from, int length)
        {
            long total = 0;
            for (int k = Math.Max(0, from); k < from + length; k++) total += Size(k);
            return total;
        }
        // The level of a stretch.
        double Level(int from, int length) => Sum(from, length) / (double)length;
        static double Curve(int k, int fade) => 0.5 - 0.5 * Math.Cos(Math.PI * k / fade); // smoothly from 0 up to 1
        short[]? s = null;

        if (Level(0, w) > loud)
        {
            s = (short[])Samples.Clone();
            for (int k = 0; k < fade; k++) s[k] = (short)Math.Round(s[k] * Curve(k, fade));
        }
        // A stop: 3 ms of sound, then 3 ms of near silence, and no more than a faint noise for 10 ms (or until the end
        // of the file). The fade reaches silence at the last clearly sounding sample; the faint rest of the cut after
        // it (a few milliseconds below about −40 dBFS) is made silent too.
        // The three stretches looked at around each sample slide along one sample at a time (no table of sums the
        // length of the recording: that took 8 bytes a sample); after a jump they are added up afresh.
        long before = 0, after = 0, ahead = 0;
        for (int i = w, last = -1; i < n; i++)
        {
            if (i == last + 1)
            {
                before += Size(i - 1) - Size(i - 1 - w);
                after += Size(i - 1 + w) - Size(i - 1);
                ahead += Size(i - 1 + run) - Size(i - 1);
            }
            else (before, after, ahead) = (Sum(i - w, w), Sum(i, w), Sum(i, run));
            last = i;
            if (before / (double)w <= loud || after / (double)w >= silent || ahead / (double)run >= silent * 2) continue;
            int cut = i, end = i;
            for (int k = i - w; k < Math.Min(n, i + w); k++)
            {
                int a = Math.Abs((int)Samples[k]);
                if (a >= loud / 2) cut = k + 1;
                if (k >= i && a >= silent) end = k + 1;
            }
            end = Math.Max(end, cut);
            s ??= (short[])Samples.Clone();
            for (int k = 0; k < fade && cut - 1 - k >= 0; k++) s[cut - 1 - k] = (short)Math.Round(s[cut - 1 - k] * Curve(k, fade));
            Array.Clear(s, cut, end - cut);
            i = end + run;
        }
        if (Level(n - w, w) > loud)
        {
            s ??= (short[])Samples.Clone();
            for (int k = 0; k < fade; k++) s[n - 1 - k] = (short)Math.Round(s[n - 1 - k] * Curve(k, fade));
        }
        return s is null ? this : this with { Samples = s };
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
            // A chunk said to run past the end of the file (or of any size that does not fit) is cut at the end.
            if (size < 0 || (long)body + size > wav.Length) size = wav.Length - body;
            if (id == "fmt ")
            {
                if (size < 16) throw new InvalidDataException("The WAV file's format description is too short.");
                channels = BitConverter.ToInt16(wav, body + 2);
                rate = BitConverter.ToInt32(wav, body + 4);
                bits = BitConverter.ToInt16(wav, body + 14);
                if (channels is < 1 or > 16 || rate is < 1000 or > 768_000)
                    throw new InvalidDataException($"The WAV file's format is not one that can be read ({channels} channels at {rate} Hz).");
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

    /// <summary>The same, at a pace (1 = natural, 0.85 slower, 1.1 faster) where the voice supports it.</summary>
    Task<PcmAudio?> SpeakAsync(string text, string? voice, double pace, CancellationToken ct) => SpeakAsync(text, voice, ct);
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

    /// <summary>
    /// A soft mouse-click sound: the press and the release, two short decaying tones (made here, no sound files). At
    /// <paramref name="volume"/> 1 it peaks near 2,400, about as loud as a typed key and well under the voice (speech
    /// peaks near 23,000), and its tones are low enough not to sound sharp.
    /// </summary>
    public static float[] Click(double volume = 1)
    {
        int n = SampleRate * 45 / 1000;
        var s = new float[n];
        double level = 2400 * Math.Clamp(volume, 0, 1);
        for (int i = 0; i < n; i++)
        {
            double t = i / (double)SampleRate;
            double env = Math.Exp(-t * 180);
            double second = i > SampleRate * 18 / 1000 ? Math.Exp(-(t - 0.018) * 220) : 0;
            s[i] = (float)(level * (env * Math.Sin(2 * Math.PI * 1300 * t) + 0.6 * second * Math.Sin(2 * Math.PI * 950 * t)));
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
    /// <param name="asRecorded">
    /// Scenes whose speech is used at the level it was recorded, not brought to one peak level: voice recordings that
    /// are already finished, when the composition's "loudness" is off.
    /// </param>
    public static short[] Mix(CompositionTimeline timeline, IReadOnlyDictionary<int, PcmAudio> narrations, PcmAudio? music,
        IReadOnlySet<int>? asRecorded = null)
    {
        int rate = SoundTrack.SampleRate;
        var c = timeline.Composition;
        long samples = (long)Math.Ceiling(timeline.Duration * rate) + rate / 10;
        if (samples > int.MaxValue / 2)
            throw new InvalidDataException($"The video would last {timeline.Duration / 3600:0.#} hours: too long for one sound track. Shorten its scenes or split it into a playlist.");
        int length = (int)samples;
        var voice = new float[length];
        var speaking = new bool[length];
        // Adds a sound at a time in seconds; whatever falls before the start or after the end is left out.
        (int From, int To, long At) Span(int count, double seconds)
        {
            long at = (long)Math.Floor(seconds * rate);
            return ((int)Math.Clamp(-at, 0, count), (int)Math.Clamp(length - at, 0, count), at);
        }
        void Add(float[] sound, double seconds)
        {
            var (from, to, at) = Span(sound.Length, seconds);
            for (int k = from; k < to; k++) voice[at + k] += sound[k];
        }
        void AddSpeech(short[] sound, double seconds)
        {
            var (from, to, at) = Span(sound.Length, seconds);
            for (int k = from; k < to; k++)
            {
                voice[at + k] += sound[k];
                speaking[at + k] = true;
            }
        }
        // Made once each: the same tick, chime, whoosh, pop and click every time they sound.
        var made = new Dictionary<string, float[]>();
        float[] Made(string name, Func<float[]> make) => made.TryGetValue(name, out var s) ? s : made[name] = make();
        for (int i = 0; i < c.Scenes.Count; i++)
        {
            double start = timeline.Starts[i];
            if (narrations.TryGetValue(i, out var speech))
                AddSpeech((asRecorded?.Contains(i) == true ? speech : speech.Normalize()).Resample(rate).Samples, start + c.Scenes[i].NarrationStart);
            int keyIndex = 0;
            foreach (var at0 in timeline.KeyTimes(i)) Add(SoundTrack.Key(keyIndex++), start + at0);
            // A countdown ticks once a second, like a clock, and a soft chime says time is up.
            if (c.Scenes[i].Countdown is > 0 and var count)
            {
                double from = start + timeline.CountdownStart(i);
                for (int second = 0; second < (int)Math.Ceiling(count); second++)
                    Add(second % 2 == 0 ? Made("tick", () => Tick(rate, true)) : Made("tock", () => Tick(rate, false)), from + second);
                Add(Made("chime", () => Chime(rate)), from + count);
            }
            if (c.Voice.Effects)
                foreach (var (when, effect) in EffectTimes(timeline, i))
                    Add(effect == SoundEffect.Whoosh ? Made("whoosh", () => Whoosh(rate)) : Made("pop", () => Pop(rate)), Math.Max(0, start + when));
            if (!c.Voice.ClickSounds) continue;
            foreach (var when in timeline.ClickTimes(i)) Add(Made("click", () => SoundTrack.Click(c.Voice.ClickVolume)), start + when);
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
        if (c.Voice.Loudness) Loudness.Even(voice, speaking);
        var output = new short[length];
        for (int k = 0; k < length; k++) output[k] = (short)Math.Clamp(Math.Round(voice[k]), short.MinValue, short.MaxValue);
        return output;
    }

    public enum SoundEffect { Whoosh, Pop }

    /// <summary>
    /// When a scene's sound effects play (seconds into the scene): a whoosh whose loudest moment meets the middle of a
    /// slide, zoom or wipe into the scene, and a pop as each call-out, text, key caps or picture overlay appears.
    /// </summary>
    public static IEnumerable<(double At, SoundEffect Effect)> EffectTimes(CompositionTimeline timeline, int scene)
    {
        var c = timeline.Composition;
        var s = c.Scenes[scene];
        if (scene > 0 && s.Transition is TransitionKind.Slide or TransitionKind.Zoom or TransitionKind.Wipe)
            yield return (c.Canvas.TransitionSeconds / 2 - WhooshPeak, SoundEffect.Whoosh);
        foreach (var o in s.Overlays.Where(o => o.Type is OverlayType.Callout or OverlayType.Text or OverlayType.Keys or OverlayType.Image).OrderBy(o => o.Start))
            yield return (o.Start, SoundEffect.Pop);
    }

    private const double WhooshPeak = 0.18;

    /// <summary>A soft whoosh: breathy noise that swells and fades over about half a second, its pitch rising then falling.</summary>
    public static float[] Whoosh(int rate)
    {
        int n = (int)(rate * 0.5);
        var samples = new float[n];
        var random = new Random(23);
        double low = 0, band = 0;
        for (int k = 0; k < n; k++)
        {
            double t = k / (double)rate;
            // Up to its loudest at WhooshPeak, then dying away.
            double envelope = t < WhooshPeak ? Math.Pow(t / WhooshPeak, 2) : Math.Exp(-(t - WhooshPeak) * 9);
            // A band of noise whose centre sweeps up and back down (a simple two-stage low-pass, minus the slower one).
            double centre = 500 + 1700 * Math.Sin(Math.PI * Math.Min(1, t / 0.45));
            double a = 1 - Math.Exp(-2 * Math.PI * centre / rate), b = 1 - Math.Exp(-2 * Math.PI * centre * 0.35 / rate);
            double noise = random.NextDouble() * 2 - 1;
            low += a * (noise - low);
            band += b * (low - band);
            samples[k] = (float)((low - band) * envelope * 9000);   // about 10 dB under the voice
        }
        return samples;
    }

    /// <summary>A light pop: a short rounded knock that drops in pitch and is gone in about 80 ms.</summary>
    public static float[] Pop(int rate)
    {
        int n = (int)(rate * 0.09);
        var samples = new float[n];
        double phase = 0;
        for (int k = 0; k < n; k++)
        {
            double t = k / (double)rate;
            double pitch = 380 + 520 * Math.Exp(-t * 60);
            phase += 2 * Math.PI * pitch / rate;
            double attack = Math.Min(1, t / 0.003), decay = Math.Exp(-t * 48);
            samples[k] = (float)(Math.Sin(phase) * attack * decay * 3800);
        }
        return samples;
    }

    /// <summary>A clock's tick (higher) or tock (lower): a short woody knock that dies away in about 40 ms.</summary>
    public static float[] Tick(int rate, bool high)
    {
        int n = (int)(rate * 0.06);
        var samples = new float[n];
        double pitch = high ? 2600 : 1900;
        var random = new Random(high ? 11 : 17);
        for (int k = 0; k < n; k++)
        {
            double t = k / (double)rate, decay = Math.Exp(-t * 110);
            double knock = Math.Sin(2 * Math.PI * pitch * t) * 0.7 + Math.Sin(2 * Math.PI * pitch * 2.3 * t) * 0.2 + (random.NextDouble() - 0.5) * 0.3 * Math.Exp(-t * 400);
            samples[k] = (float)(knock * decay * 5200);
        }
        return samples;
    }

    /// <summary>A soft two-note chime (a rising fifth) that says the thinking time is over.</summary>
    public static float[] Chime(int rate)
    {
        int n = (int)(rate * 0.9);
        var samples = new float[n];
        foreach (var (pitch, delay) in new[] { (880.0, 0.0), (1318.5, 0.12) })
        {
            for (int k = (int)(delay * rate); k < n; k++)
            {
                double t = k / (double)rate - delay;
                double attack = Math.Min(1, t / 0.008), decay = Math.Exp(-t * 4.5);
                samples[k] += (float)((Math.Sin(2 * Math.PI * pitch * t) + 0.25 * Math.Sin(2 * Math.PI * pitch * 2 * t)) * attack * decay * 3200);
            }
        }
        return samples;
    }

    /// <summary>True when the voice speaks near this sample (within a tenth of a second ahead), so ducking starts before the first word.</summary>
    private static bool Speaking(bool[] speaking, int k, int rate)
    {
        int ahead = Math.Min(speaking.Length - 1, k + rate / 10);
        return speaking[k] || speaking[ahead];
    }
}

/// <summary>
/// How narration is phrased: <see cref="Thoughts"/> is what the voice is given (one complete thought at a time, with
/// pauses chosen by what is said); <see cref="Phrases"/> splits it into phrases at sentence ends and colons, for
/// timing things to the moment each phrase is said (the presenter's gestures). The silence at each piece's edges is
/// trimmed so the pauses are what is heard.
/// </summary>
public static class SpeechPhrasing
{
    public const double SentencePause = 0.38, QuestionPause = 0.55, ColonPause = 0.3;

    // A phrase ends at . ! ? : ; followed by a space (so "2.5" and "C#.NET" stay whole), or at a spaced dash ( — / – ).
    private static readonly System.Text.RegularExpressions.Regex Boundary =
        new(@"(?<=[.!?:;])\s+|\s+[—–]\s+", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>A deliberate pause written into narration as [pause] (to let a point land).</summary>
    public const double MarkedPause = 0.8;

    public static IReadOnlyList<(string Text, double PauseAfter)> Phrases(string text)
    {
        var list = new List<(string, double)>();
        var parts = System.Text.RegularExpressions.Regex.Split(text.Trim(), @"\s*\[pause\]\s*", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        int markersSincePhrase = 0;
        for (int p = 0; p < parts.Length; p++)
        {
            foreach (var raw in Boundary.Split(parts[p].Trim()))
            {
                var phrase = raw.Trim();
                if (phrase.Length == 0) continue;
                double pause = phrase[^1] switch { '?' => QuestionPause, '.' or '!' => SentencePause, _ => ColonPause };
                list.Add((phrase, pause));
                markersSincePhrase = 0;
            }
            if (p < parts.Length - 1 && list.Count > 0)
            {
                // One [pause] lengthens the phrase's own pause to a deliberate one; each further [pause] adds another,
                // so "[pause] [pause]" gives real thinking time.
                var (phrase, pause) = list[^1];
                list[^1] = (phrase, markersSincePhrase == 0 ? Math.Max(pause, MarkedPause) : pause + MarkedPause);
                markersSincePhrase++;
            }
        }
        return list;
    }

    /// <summary>Quiet after a finished thought, when the next one carries on with the same subject.</summary>
    public const double ThoughtPause = 0.45;
    /// <summary>Quiet after a question the speaker asks, so it lands before the answer.</summary>
    public const double AskedPause = 0.7;
    /// <summary>Quiet before the speaker moves on to something new ("So…", "Now…", "First…", "Here's…").</summary>
    public const double TopicPause = 0.8;
    /// <summary>A [pause] mark: a beat for the viewer to look or think; each further mark adds a second.</summary>
    public const double BeatPause = 0.95, ExtraBeat = 1.0;

    /// <summary>The most text spoken in one go.</summary>
    public const int MaxThoughtLength = 400;

    // Words that start a sentence finishing the thought before it, so the two are spoken together.
    private static readonly System.Text.RegularExpressions.Regex Continues =
        new(@"^(And|But|Or|Because|Not|Then|Which|Otherwise|Instead|Even|Only|Too|Also|That's why|So that)\b", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    // Words that start something new: the speaker turns to a fresh point.
    private static readonly System.Text.RegularExpressions.Regex Turns =
        new(@"^(So|Now|Here's|Here is|Let's|First|Second|Third|Finally|Next|One last|One more|One warning|Question|Hi|Today|Think|Remember|In \.NET|To be honest|Notice)\b", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>
    /// Narration as the voice speaks it, paced like someone explaining in conversation. Each complete thought is
    /// spoken in one go, so the voice carries its pitch and emphasis through to the important word: a sentence is
    /// never split at a colon or a dash, a very short sentence ("Three reasons.") leads straight into the next, and a
    /// sentence that finishes the same idea ("And…", "But…", "Because…") joins the one before. The quiet between
    /// thoughts follows what is said: short when the next thought carries on, longer after a question or before a new
    /// point, and a real beat at each [pause] mark.
    /// </summary>
    public static IReadOnlyList<(string Text, double PauseAfter)> Thoughts(string text)
    {
        var list = new List<(string Text, double PauseAfter)>();
        var parts = System.Text.RegularExpressions.Regex.Split(text.Trim(), @"\s*\[pause\]\s*", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        // Each stretch of text with the number of [pause] marks after it.
        var segments = new List<(string Text, int Beats)>();
        for (int p = 0; p < parts.Length; p++)
        {
            int marks = p < parts.Length - 1 ? 1 : 0;
            if (parts[p].Trim().Length > 0) segments.Add((parts[p].Trim(), marks));
            else if (segments.Count > 0) segments[^1] = (segments[^1].Text, segments[^1].Beats + marks);
        }

        for (int s = 0; s < segments.Count; s++)
        {
            var sentences = System.Text.RegularExpressions.Regex.Split(segments[s].Text, @"(?<=[.!?])\s+(?=[\p{Lu}""'(\d])")
                .Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
            var thoughts = new List<string>();
            foreach (var sentence in sentences)
            {
                if (thoughts.Count > 0)
                {
                    var last = thoughts[^1];
                    bool shortLead = Words(LastSentence(last)) <= 4 && !last.EndsWith('?') && !Turns.IsMatch(sentence);
                    bool carriesOn = Continues.IsMatch(sentence) && !last.EndsWith('?');
                    if ((shortLead || carriesOn) && last.Length + 1 + sentence.Length <= MaxThoughtLength)
                    {
                        thoughts[^1] = last + " " + sentence;
                        continue;
                    }
                }
                thoughts.Add(sentence);
            }
            for (int k = 0; k < thoughts.Count; k++)
            {
                string? next = k + 1 < thoughts.Count ? thoughts[k + 1]
                    : s + 1 < segments.Count ? segments[s + 1].Text : null;
                double pause;
                if (k + 1 < thoughts.Count) pause = Gap(thoughts[k], next!);
                else if (next is null) pause = 0;
                else
                {
                    // A [pause] mark: longer still when it closes a question or comes before a new point.
                    int beats = Math.Max(1, segments[s].Beats);
                    pause = Math.Max(BeatPause, Gap(thoughts[k], next)) + (beats - 1) * ExtraBeat;
                }
                list.Add((thoughts[k], pause));
            }
        }
        return list;
    }

    private static double Gap(string said, string next) =>
        Turns.IsMatch(next) ? TopicPause : said.EndsWith('?') ? AskedPause : ThoughtPause;

    private static string LastSentence(string thought)
    {
        var all = System.Text.RegularExpressions.Regex.Split(thought, @"(?<=[.!?])\s+");
        return all[^1];
    }

    private static int Words(string sentence) => sentence.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;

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
/// <summary>
/// Makes a finished sound track as loud as video sites expect: the speech (where the voice talks) brought to about
/// −16 dBFS RMS — close to the −14 LUFS sites play at — and peaks rounded off softly below −1 dBFS so nothing clips.
/// </summary>
public static class Loudness
{
    public const double TargetSpeechRms = 0.158 * 32767; // −16 dBFS
    public const double Ceiling = 0.89 * 32767;          // −1 dBFS

    /// <param name="samples">The mixed sound (16-bit range, as floats), changed in place.</param>
    /// <param name="speaking">Where the voice talks; null to measure everything above near-silence.</param>
    public static void Even(float[] samples, bool[]? speaking)
    {
        double sum = 0;
        long count = 0;
        for (int i = 0; i < samples.Length; i++)
        {
            bool counted = speaking is null ? Math.Abs(samples[i]) > 300 : speaking[i];
            if (!counted) continue;
            sum += (double)samples[i] * samples[i];
            count++;
        }
        if (count < 1000) return;
        double rms = Math.Sqrt(sum / count);
        if (rms < 1) return;
        double gain = Math.Clamp(TargetSpeechRms / rms, 0.25, 6);
        double knee = Ceiling * 0.85, room = Ceiling - knee;
        for (int i = 0; i < samples.Length; i++)
        {
            double v = samples[i] * gain, a = Math.Abs(v);
            if (a > knee) v = Math.Sign(v) * (knee + room * Math.Tanh((a - knee) / room));
            samples[i] = (float)v;
        }
    }
}

/// <summary>
/// Background music made by ClickTrail itself (no files, nothing to license): a warm four-chord progression with a
/// soft bass, and for "bright" a light arpeggio on top. It repeats seamlessly and sits under the voice.
/// </summary>
public static class MusicBed
{
    public static readonly string[] Styles = { "calm", "bright" };

    // C – G – Am – F, one chord every 3 seconds (80 beats a minute, four beats a chord).
    private static readonly double[][] Chords =
    {
        new[] { 261.63, 329.63, 392.00 },
        new[] { 246.94, 293.66, 392.00 },
        new[] { 220.00, 261.63, 329.63 },
        new[] { 220.00, 261.63, 349.23 },
    };
    private static readonly double[] Bass = { 65.41, 98.00, 110.00, 87.31 };
    private const double ChordSeconds = 3.0;

    public static PcmAudio Generate(string style, double seconds, int rate = 48_000)
    {
        bool bright = string.Equals(style, "bright", StringComparison.OrdinalIgnoreCase);
        int n = (int)Math.Ceiling(Math.Max(1, seconds) * rate);
        var mix = new float[n];
        for (int i = 0; i < n; i++)
        {
            double t = i / (double)rate;
            int number = (int)(t / ChordSeconds), chord = number % Chords.Length;
            double within = t - number * ChordSeconds;
            // Each chord swells in while the one before fades out over the same 0.6 s, so a change has no step in it
            // (a step in the sound is heard as a click).
            double fadeIn = Math.Min(1, within / 0.6);
            double v = fadeIn * ChordSound(chord, t);
            if (number > 0 && fadeIn < 1) v += (1 - fadeIn) * ChordSound((number - 1) % Chords.Length, t);
            if (bright)
            {
                // Eighth notes (0.375 s) up and down the chord, an octave higher, each one plucked and fading.
                int step = (int)(within / 0.375);
                double since = within - step * 0.375;
                var notes = Chords[chord];
                double f = notes[Arpeggio[step % 4]] * 2;
                v += 0.16 * Math.Exp(-since * 7) * Math.Sin(2 * Math.PI * f * t);
            }
            mix[i] = (float)v;
        }
        // Gentle low-pass for warmth.
        float prev = 0;
        for (int i = 0; i < n; i++) prev = mix[i] = prev + 0.35f * (mix[i] - prev);
        float peak = mix.Max(x => Math.Abs(x));
        var samples = new short[n];
        for (int i = 0; i < n; i++) samples[i] = (short)(mix[i] / Math.Max(1e-6f, peak) * 14000);
        return new PcmAudio(rate, samples);
    }

    /// <summary>The order the bright style plays a chord's notes in: up and back down.</summary>
    private static readonly int[] Arpeggio = { 0, 1, 2, 1 };

    /// <summary>One chord at full level at time <paramref name="t"/>: its notes, each a little detuned, and its bass.</summary>
    private static double ChordSound(int chord, double t)
    {
        double v = 0;
        foreach (var f in Chords[chord])
            v += Math.Sin(2 * Math.PI * f * t) * 0.6 + Math.Sin(2 * Math.PI * f * 1.003 * t) * 0.4 + 0.12 * Math.Sin(4 * Math.PI * f * t);
        return v * 0.18 + 0.32 * Math.Sin(2 * Math.PI * Bass[chord] * t);
    }
}
/// <summary>Measures a voice: how high it sits (its typical pitch), to find the built-in voice closest to someone's own.</summary>
public static class VoiceAnalysis
{
    /// <summary>
    /// The median pitch in hertz of the voiced parts (autocorrelation over 40 ms frames, 70–400 Hz), or null when
    /// too little of the sound is voice.
    /// </summary>
    public static double? MedianPitch(PcmAudio audio)
    {
        var a = audio.Resample(16_000).Samples;
        int rate = 16_000, frame = rate * 40 / 1000, hop = frame / 2;
        int minLag = rate / 400, maxLag = rate / 70;
        double level = a.Length == 0 ? 0 : Math.Sqrt(a.Average(s => (double)s * s));
        var pitches = new List<double>();
        for (int start = 0; start + frame + maxLag < a.Length; start += hop)
        {
            double energy = 0;
            for (int i = 0; i < frame; i++) energy += (double)a[start + i] * a[start + i];
            if (Math.Sqrt(energy / frame) < level * 0.6) continue; // quiet: not speech
            double best = 0;
            int bestLag = 0;
            for (int lag = minLag; lag <= maxLag; lag++)
            {
                double sum = 0, e1 = 0, e2 = 0;
                for (int i = 0; i < frame; i++)
                {
                    double x = a[start + i], y = a[start + i + lag];
                    sum += x * y;
                    e1 += x * x;
                    e2 += y * y;
                }
                double r = sum / Math.Sqrt(e1 * e2 + 1e-9);
                if (r > best) { best = r; bestLag = lag; }
            }
            if (best > 0.55 && bestLag > 0) pitches.Add(rate / (double)bestLag);
        }
        if (pitches.Count < 10) return null;
        pitches.Sort();
        return pitches[pitches.Count / 2];
    }

    /// <summary>How far apart two pitches sound (in semitones).</summary>
    public static double Semitones(double a, double b) => Math.Abs(12 * Math.Log2(a / b));
}