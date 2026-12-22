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
        using var ms = new MemoryStream(44 + Samples.Length * 2);
        WriteWav(ms, Samples, SampleRate, 1);
        return ms.ToArray();
    }

    /// <summary>Writes 16-bit sound with <paramref name="channels"/> interleaved channels as a WAV file, straight from the samples.</summary>
    public static void WriteWav(Stream destination, short[] samples, int rate, int channels)
    {
        int bytes = checked(samples.Length * 2);
        using var w = new BinaryWriter(destination, System.Text.Encoding.UTF8, leaveOpen: true);
        w.Write("RIFF"u8); w.Write(checked(36 + bytes)); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)channels); w.Write(rate); w.Write(rate * 2 * channels); w.Write((short)(2 * channels)); w.Write((short)16);
        w.Write("data"u8); w.Write(bytes);
        w.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(samples.AsSpan()));
        w.Flush();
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

    /// <summary>The voices that speak <paramref name="language"/> ("fr", "es", …), best first; none when not known.</summary>
    IReadOnlyList<string> VoicesFor(string language) => Array.Empty<string>();

    /// <summary>
    /// Everything the sound of these words is made from, written out: while it stays the same, words spoken before can
    /// be used again, even by a newer build of ClickTrail. Null when the narrator cannot say, and then they are kept
    /// for the same build only.
    /// </summary>
    string? Recipe(string text, string? voice, double pace) => null;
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
    /// <param name="music">A music file, or null; music in a style is made by the mix itself.</param>
    /// <param name="asRecorded">
    /// Scenes whose speech is used at the level it was recorded, not brought to one peak level: voice recordings that
    /// are already finished, when the composition's "loudness" is off.
    /// </param>
    /// <param name="soundFiles">The sound files scenes place by hand, already read, by path.</param>
    public static short[] Mix(CompositionTimeline timeline, IReadOnlyDictionary<int, PcmAudio> narrations, PcmAudio? music,
        IReadOnlySet<int>? asRecorded = null, IReadOnlyDictionary<string, PcmAudio>? soundFiles = null) =>
        MixAll(timeline, narrations, music, asRecorded, soundFiles, stems: false).Mix;

    /// <summary>
    /// A finished sound track: <see cref="Mix"/> with <see cref="Channels"/> channels (interleaved), and, when they were
    /// asked for, the voice, the music and the effects on their own at the levels used in the mix (the voice and the
    /// music in one channel, the effects with the mix's channels).
    /// </summary>
    public sealed record SoundMix(short[] Mix, int Channels, short[]? Voice = null, short[]? Music = null, short[]? Effects = null);

    /// <summary>Two channels when effects follow the screen or a sound is placed left or right by hand; otherwise one.</summary>
    public static int ChannelsFor(VideoComposition c) =>
        c.Voice.PanEffects || c.Scenes.Any(s => s.Sounds.Any(x => x.Pan is { } p && p != 0)) ? 2 : 1;

    /// <inheritdoc cref="Mix"/>
    /// <param name="stems">Keep the voice, music and effects apart as well (null: as the composition says).</param>
    /// <param name="descriptions">
    /// Each scene's audio description, said after its narration (see <see cref="CompositionTimeline.DescriptionStart"/>),
    /// the music ducking under it as under the narration: for the audio-description sound track.
    /// </param>
    public static SoundMix MixAll(CompositionTimeline timeline, IReadOnlyDictionary<int, PcmAudio> narrations, PcmAudio? music,
        IReadOnlySet<int>? asRecorded = null, IReadOnlyDictionary<string, PcmAudio>? soundFiles = null, bool? stems = null,
        IReadOnlyDictionary<int, PcmAudio>? descriptions = null)
    {
        int rate = SoundTrack.SampleRate;
        var c = timeline.Composition;
        bool apart = stems ?? c.Voice.Stems;
        int channels = ChannelsFor(c);
        long samples = (long)Math.Ceiling(timeline.Duration * rate) + rate / 10;
        if (samples * channels > int.MaxValue / 2)
            throw new InvalidDataException($"The video would last {timeline.Duration / 3600:0.#} hours: too long for one sound track. Shorten its scenes or split it into a playlist.");
        int length = (int)samples;
        // The voice has its own buffer. The effects and the music are added straight into it unless they are wanted
        // apart (stems) or the effects are placed left and right (stereo), so a long video takes no more memory than it must.
        var voice = new float[length];
        var speaking = new bool[length];
        var effects = apart || channels == 2 ? new float[length * channels] : voice;
        var tune = apart ? new float[length] : voice;
        // Adds a sound at a time in seconds; whatever falls before the start or after the end is left out.
        (int From, int To, long At) Span(int count, double seconds)
        {
            long at = (long)Math.Floor(seconds * rate);
            return ((int)Math.Clamp(-at, 0, count), (int)Math.Clamp(length - at, 0, count), at);
        }
        void Add(float[] sound, double seconds, double pan = 0, double volume = 1)
        {
            var (from, to, at) = Span(sound.Length, seconds);
            if (channels == 1)
            {
                for (int k = from; k < to; k++) effects[at + k] += (float)(sound[k] * volume);
                return;
            }
            // As loud wherever it is placed: in the middle, each side gets the sound at its own level.
            double angle = (Math.Clamp(pan, -1, 1) + 1) * Math.PI / 4;
            float left = (float)(Math.Cos(angle) * Math.Sqrt(2) * volume), right = (float)(Math.Sin(angle) * Math.Sqrt(2) * volume);
            for (int k = from; k < to; k++)
            {
                effects[2 * (at + k)] += sound[k] * left;
                effects[2 * (at + k) + 1] += sound[k] * right;
            }
        }
        // Speech, stopped (with a quick fade) at a clip's cut when it would run on past it.
        void AddSpeech(float[] sound, double seconds, double? until = null)
        {
            var (from, to, at) = Span(sound.Length, seconds);
            int fade = 0;
            if (until is { } cut && (long)Math.Floor(cut * rate) - at is var stop && stop < to)
            {
                to = (int)Math.Max(from, stop);
                fade = Math.Min(rate * 3 / 20, to - from);
            }
            for (int k = from; k < to; k++)
            {
                float gain = fade > 0 && k >= to - fade ? (to - k) / (float)fade : 1;
                voice[at + k] += sound[k] * gain;
                speaking[at + k] = true;
            }
        }
        // Made once each: the same tick, chime, whoosh, pop, click and placed sound every time they sound.
        var made = new Dictionary<string, float[]>();
        float[] Made(string name, Func<float[]> make) => made.TryGetValue(name, out var s) ? s : made[name] = make();
        bool follow = c.Voice.PanEffects;
        for (int i = 0; i < c.Scenes.Count; i++)
        {
            var scene = c.Scenes[i];
            double start = timeline.Starts[i], end = start + timeline.Lengths[i];
            // A clip of a scene (a cold open, a teaser) is heard only while it shows: sounds of the action before its
            // first moment or after its cut are left out, and its voice stops at the cut.
            bool clip = scene.CutAt is not null || scene.ActionFrom is not null;
            bool Heard(double at) => !clip || (at >= start - 0.001 && at < end);
            if (narrations.TryGetValue(i, out var speech))
                AddSpeech(Voiced(asRecorded?.Contains(i) == true ? speech : speech.Normalize(), c.Voice, rate), start + timeline.VoiceStart(i),
                    scene.CutAt is not null ? end : null);
            if (descriptions?.TryGetValue(i, out var description) == true)
                AddSpeech(Voiced(description.Normalize(), c.Voice, rate), start + timeline.DescriptionStart(i));
            int keyIndex = 0;
            double keys = follow ? KeysPan(timeline, i) : 0;
            // Sounds of the action are heard when it is seen: later after a freeze, closer together when sped up.
            double Seen(double action) => start + timeline.SeenTime(i, action);
            foreach (var at0 in timeline.KeyTimes(i))
            {
                var key = SoundTrack.Key(keyIndex++);
                if (Heard(Seen(at0))) Add(key, Seen(at0), keys);
            }
            // Each key of a shortcut, as it goes down.
            foreach (var at0 in timeline.ShortcutTimes(i))
            {
                var key = SoundTrack.Key(keyIndex++);
                if (Heard(Seen(at0))) Add(key, Seen(at0), keys);
            }
            // A countdown ticks once a second, like a clock, and a soft chime says time is up.
            foreach (var mark in timeline.Countdowns(i))
            {
                double from = start + mark.Start;
                for (int second = 0; second < (int)Math.Ceiling(mark.Seconds); second++)
                    if (Heard(from + second)) Add(second % 2 == 0 ? Made("tick", () => Tick(rate, true)) : Made("tock", () => Tick(rate, false)), from + second);
                if (Heard(from + mark.Seconds)) Add(Made("chime", () => Chime(rate)), from + mark.Seconds);
            }
            if (c.Voice.Effects)
                foreach (var (when, effect, pan) in EffectPlaces(timeline, i))
                {
                    // The whoosh goes with the transition, as seen; a pop goes with its overlay, in the action.
                    if (effect == SoundEffect.Whoosh) Add(Made("whoosh", () => Whoosh(rate)), Math.Max(0, start + when));
                    else if (effect == SoundEffect.RubIn)
                        Add(Made("rub:" + timeline.TransitionLength(i), () => Rub(rate, timeline.TransitionLength(i))), start);
                    else if (effect == SoundEffect.Rub)
                    {
                        if (Heard(Seen(when))) Add(Made("rub:" + CompositionTimeline.WipeSeconds, () => Rub(rate, CompositionTimeline.WipeSeconds)), Math.Max(0, Seen(when)));
                    }
                    else if (Heard(Seen(when))) Add(Made("pop", () => Pop(rate)), Math.Max(0, Seen(when)), follow ? pan : 0);
                }
            // A game's own sounds: steps, jumps, landings, pickups and hits.
            var played = (timeline.Lesson(i)?.Game?.Sounds ?? Array.Empty<(double, string)>()).Concat(timeline.Lesson(i)?.Stage?.Sounds ?? Array.Empty<(double, string)>());
            foreach (var (when, name) in played)
                    if (Heard(Seen(when))) Add(Made("effect:" + name, () => SoundEffects.Make(name, rate) ?? Array.Empty<float>()), Math.Max(0, Seen(when)));
            foreach (var placed in scene.Sounds)
            {
                float[]? sound = placed.Effect is { Length: > 0 } name
                    ? Made("effect:" + name.ToLowerInvariant(), () => SoundEffects.Make(name, rate) ?? Array.Empty<float>())
                    : placed.File is { Length: > 0 } file && soundFiles?.TryGetValue(file, out var recorded) == true
                        ? Made("file:" + file, () => ToFloat(recorded.Resample(rate).Samples))
                        : null;
                if (sound is { Length: > 0 } && Heard(Seen(placed.At))) Add(sound, Seen(placed.At), placed.Pan ?? 0, placed.Volume);
            }
            if (!c.Voice.ClickSounds) continue;
            // The mouse is heard at each ripple and each press of the hand (as ClickTimes lists them), from where it is.
            var click = Made("click", () => SoundTrack.Click(c.Voice.ClickVolume));
            foreach (var o in scene.Overlays.Where(o => o.Type == OverlayType.Ripple))
                if (Heard(Seen(o.Start))) Add(click, Seen(o.Start), follow ? timeline.PanOf(i, o.X) : 0);
            if (timeline.Hands[i] is { Visible: true } hand)
                foreach (var press in hand.Presses)
                    if (Heard(Seen(press))) Add(click, Seen(press), follow ? timeline.PanOf(i, hand.At(press)?.X) : 0);
        }
        var layer = c.Music ?? new MusicLayer();
        bool musicPlays = false;
        if (MusicPlan(timeline, music, rate, length) is { } bed)
        {
            musicPlays = true;
            double gain = Math.Clamp(layer.Volume, 0, 1);
            // The duck level follows the voice smoothly (a quarter second down, half a second back up).
            double duck = 1, down = 1.0 / (0.25 * rate), up = 1.0 / (0.5 * rate);
            int end = bed.End, fadeIn = rate, fadeOut = layer.EndOnTime ? rate * 3 / 10 : rate;
            for (int k = 0; k < end; k++)
            {
                double target = layer.Duck && Speaking(speaking, k, rate) ? 0.3 : 1;
                duck = duck > target ? Math.Max(target, duck - down) : Math.Min(target, duck + up);
                double edge = Math.Min(1, Math.Min(k / (double)fadeIn, (end - k) / (double)fadeOut));
                tune[k] += (float)(bed.At(k) * gain * duck * edge);
            }
        }
        // The mix: the voice's own buffer when everything went into it; otherwise voice, music and effects added up.
        float[] mix = voice;
        if (!ReferenceEquals(effects, voice) || !ReferenceEquals(tune, voice))
        {
            mix = new float[length * channels];
            bool musicApart = !ReferenceEquals(tune, voice), effectsApart = !ReferenceEquals(effects, voice);
            for (int k = 0; k < length; k++)
            {
                float centre = voice[k] + (musicApart ? tune[k] : 0);
                for (int ch = 0; ch < channels; ch++)
                    mix[k * channels + ch] = centre + (effectsApart ? effects[k * channels + ch] : 0);
            }
        }
        double level = 1;
        // Levelled on the speech. A video where no one speaks but music plays is levelled on all its sound, so the music
        // is not left far under what video sites play; with neither, a few clicks alone are not pushed up.
        bool[]? measured = Array.IndexOf(speaking, true) >= 0 || !musicPlays ? speaking : null;
        if (c.Voice.Loudness && Loudness.Gain(mix, measured, channels) is { } g)
        {
            level = g;
            Loudness.Round(mix, g);
        }
        // Music brought up has dense peaks, some between the samples: it is held under −1 dBTP as a compressed voice is.
        if (c.Voice.Compressor || measured is null && level > 1) TruePeak.Limit(mix, rate, channels, -1);
        return new SoundMix(ToShorts(mix, 1), channels,
            apart ? ToShorts(voice, level) : null, apart ? ToShorts(tune, level) : null, apart ? ToShorts(effects, level) : null);
    }

    private static short[] ToShorts(float[] samples, double gain)
    {
        var output = new short[samples.Length];
        for (int k = 0; k < samples.Length; k++) output[k] = (short)Math.Clamp(Math.Round(samples[k] * gain), short.MinValue, short.MaxValue);
        return output;
    }

    internal static float[] ToFloat(short[] samples)
    {
        var output = new float[samples.Length];
        for (int k = 0; k < samples.Length; k++) output[k] = samples[k];
        return output;
    }

    /// <summary>A scene's speech at the mix's rate, with the voice's finishing steps applied (each off unless asked for).</summary>
    private static float[] Voiced(PcmAudio speech, VoiceLayer v, int rate)
    {
        var s = ToFloat(speech.Resample(rate).Samples);
        if (v.Eq) VoicePolish.Eq(s, rate);
        if (v.DeEsser) VoicePolish.DeEss(s, rate);
        if (v.Compressor) VoicePolish.Compress(s, rate);
        return s;
    }

    /// <summary>Where typing is heard: the middle of the first typing box in the scene, or the middle of the screen.</summary>
    private static double KeysPan(CompositionTimeline timeline, int scene) =>
        timeline.Composition.Scenes[scene].Overlays.FirstOrDefault(o => o.Type == OverlayType.Typing && o.X is not null) is { } box
            ? timeline.PanOf(scene, box.X + (box.Width ?? 0) / 2) : 0;

    /// <summary>The music before its volume and ducking: a sample at each moment up to <see cref="End"/>.</summary>
    private sealed class MusicBedPlan(int end, Func<int, double> at)
    {
        public int End { get; } = end;
        public double At(int k) => at(k);
    }

    /// <summary>
    /// The music, moment by moment: the video's own music (a file fitted to the video, or music made here in its
    /// style), and in scenes that name other music that instead (or quiet), each change faded across. Neighbouring
    /// scenes with the same choice share one piece. Null when there is no music at all.
    /// </summary>
    private static MusicBedPlan? MusicPlan(CompositionTimeline timeline, PcmAudio? file, int rate, int length)
    {
        var c = timeline.Composition;
        if (c.Music is null && c.Scenes.All(s => string.IsNullOrWhiteSpace(s.Music))) return null;
        var layer = c.Music ?? new MusicLayer();
        int end = (int)Math.Min(length, Math.Round(timeline.Duration * rate));
        if (end <= 0) return null;
        // The stretches of scenes that share a choice (null: the video's own music; "none": quiet).
        var stretches = new List<(int From, int To, string? Choice)>();
        for (int i = 0; i < c.Scenes.Count; i++)
        {
            string? choice = c.Scenes[i].Music is { } m && !string.IsNullOrWhiteSpace(m) ? (MusicLayer.IsNone(m) ? "none" : m.Trim().ToLowerInvariant()) : null;
            int from = (int)Math.Clamp(Math.Round(timeline.Starts[i] * rate), 0, end);
            if (stretches.Count > 0 && stretches[^1].Choice == choice) continue;
            if (stretches.Count > 0) stretches[^1] = stretches[^1] with { To = from };
            stretches.Add((from, end, choice));
        }
        stretches.RemoveAll(s => s.To <= s.From);
        if (stretches.Count == 0) return null;
        // The video's own music, fitted to the whole video so that its ending, if heard, lands on the video's end.
        MusicFit.Fitted? main = null;
        if (stretches.Any(s => s.Choice is null))
        {
            if (file is { Samples.Length: > 0 } f)
            {
                var samples = f.Resample(rate).Samples;
                main = layer.EndOnTime ? MusicFit.Fit(samples, rate, end) : MusicFit.Looped(samples);
            }
            else if (layer.Style is { Length: > 0 } style)
                main = MusicFit.Whole(MusicBed.Generate(style, end / (double)rate, rate, ending: layer.EndOnTime).Samples);
        }
        if (stretches.Count == 1)
            return stretches[0].Choice is null && main is not null ? new MusicBedPlan(end, k => main.At(k)) : null;
        // Each change fades across over the crossfade (never longer than the shortest stretch).
        int half = (int)Math.Min(layer.Crossfade * rate, stretches.Min(s => s.To - s.From)) / 2;
        var pieces = new (int From, int To, MusicFit.Fitted? Source, int Offset)[stretches.Count];
        for (int s = 0; s < stretches.Count; s++)
        {
            var (from, to, choice) = stretches[s];
            int a = s == 0 ? from : Math.Max(0, from - half), b = s == stretches.Count - 1 ? to : Math.Min(end, to + half);
            // A style's piece starts a whole number of beats before its first scene, so its beats fall on that
            // scene's start (and cuts on the beat line up with them).
            int offset = a;
            if (choice is not (null or "none") && Beats.OfStyle(choice) is { } beat)
                offset = from - (int)(Math.Ceiling((from - a) / (beat * rate) - 1e-9) * beat * rate);
            var source = choice switch
            {
                null => main,
                "none" => null,
                _ => MusicFit.Whole(MusicBed.Generate(choice, (b - offset) / (double)rate, rate, ending: layer.EndOnTime).Samples),
            };
            pieces[s] = (a, b, source, choice is null ? 0 : offset);
        }
        double Weight(int s, int k)
        {
            var (from, to, _) = stretches[s];
            if (s > 0 && half > 0 && k < from + half) return Math.Sin((k - (from - half)) / (2.0 * half) * Math.PI / 2);
            if (s < stretches.Count - 1 && half > 0 && k >= to - half) return Math.Cos((k - (to - half)) / (2.0 * half) * Math.PI / 2);
            return 1;
        }
        int current = 0;
        return new MusicBedPlan(end, k =>
        {
            while (current < pieces.Length - 1 && pieces[current].To <= k) current++;
            while (current > 0 && pieces[current].From > k) current--;
            double v = 0;
            for (int s = Math.Max(0, current - 1); s <= Math.Min(pieces.Length - 1, current + 1); s++)
            {
                var p = pieces[s];
                if (p.Source is null || k < p.From || k >= p.To) continue;
                v += p.Source.At(k - p.Offset) * Weight(s, k);
            }
            return v;
        });
    }

    /// <summary>Rub: a duster wiping lines of a maths scene; RubIn: a duster wiping the board as the scene comes in.</summary>
    public enum SoundEffect { Whoosh, Pop, Rub, RubIn }

    /// <summary>
    /// When a scene's sound effects play (seconds into the scene): a whoosh whose loudest moment meets the middle of a
    /// slide, zoom or wipe into the scene, and a pop as each call-out, text, key caps or picture overlay appears.
    /// </summary>
    public static IEnumerable<(double At, SoundEffect Effect)> EffectTimes(CompositionTimeline timeline, int scene) =>
        EffectPlaces(timeline, scene).Select(e => (e.At, e.Effect));

    /// <summary>The same, with where each is heard (−0.8 left to 0.8 right): a pop from where its overlay appears.</summary>
    private static IEnumerable<(double At, SoundEffect Effect, double Pan)> EffectPlaces(CompositionTimeline timeline, int scene)
    {
        var c = timeline.Composition;
        var s = c.Scenes[scene];
        var into = c.TransitionInto(scene);
        if (scene > 0 && into is TransitionKind.Slide or TransitionKind.Zoom or TransitionKind.Wipe)
            yield return (c.Canvas.TransitionSeconds / 2 - WhooshPeak, SoundEffect.Whoosh, 0);
        // A duster rubs the board: as the scene comes in, and at each wipe of a maths scene.
        if (scene > 0 && into == TransitionKind.Duster) yield return (0, SoundEffect.RubIn, 0);
        if (timeline.Lesson(scene) is { } lesson)
            foreach (var wipe in lesson.Wipes) yield return (wipe.At, SoundEffect.Rub, 0);
        // (A shortcut's keys are heard as key presses instead.)
        foreach (var o in s.Overlays.Where(o => o.Type is OverlayType.Callout or OverlayType.Text or OverlayType.Image).OrderBy(o => o.Start))
            yield return (o.Start, SoundEffect.Pop, o.Type == OverlayType.Image ? timeline.PanOf(scene, o.X, share: true) : timeline.PanOf(scene, o.X + (o.Width ?? 0) / 2));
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

    /// <summary>
    /// A duster rubbing a board for <paramref name="seconds"/>: a soft scrub of noise that rises and falls with each
    /// stroke of the arm, easing in and out so it starts and ends without a click.
    /// </summary>
    public static float[] Rub(int rate, double seconds)
    {
        int n = (int)(rate * seconds);
        var samples = new float[n];
        var random = new Random(29);
        double low = 0, band = 0;
        double a = 1 - Math.Exp(-2 * Math.PI * 2600.0 / rate), b = 1 - Math.Exp(-2 * Math.PI * 700.0 / rate);
        for (int k = 0; k < n; k++)
        {
            double t = k / (double)rate;
            double edge = Math.Min(1, Math.Min(t / 0.08, (seconds - t) / 0.15));
            // About three strokes a second, each a little different.
            double strokes = 0.55 + 0.45 * Math.Abs(Math.Sin(Math.PI * t * 3.1 + 0.4 * Math.Sin(t * 7.3)));
            double noise = random.NextDouble() * 2 - 1;
            low += a * (noise - low);
            band += b * (low - band);
            samples[k] = (float)((low - band) * Math.Max(0, edge) * strokes * 5200);
        }
        return samples;
    }

    /// <summary>A light pop: a short rounded knock that drops in pitch and is gone in about 80 ms (its last 5 ms eased to silence, so it ends without a click).</summary>
    public static float[] Pop(int rate)
    {
        int n = (int)(rate * 0.09), ease = Math.Max(1, rate / 200);
        var samples = new float[n];
        double phase = 0;
        for (int k = 0; k < n; k++)
        {
            double t = k / (double)rate;
            double pitch = 380 + 520 * Math.Exp(-t * 60);
            phase += 2 * Math.PI * pitch / rate;
            double attack = Math.Min(1, t / 0.003), decay = Math.Exp(-t * 48), end = Math.Min(1, (n - 1 - k) / (double)ease);
            samples[k] = (float)(Math.Sin(phase) * attack * decay * end * 3800);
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
        if (Gain(samples, speaking) is { } gain) Round(samples, gain);
    }

    /// <summary>
    /// The gain that brings the speech to the target level, measured where the voice talks (with two channels,
    /// interleaved, on their average); null when there is too little sound to measure.
    /// </summary>
    public static double? Gain(float[] samples, bool[]? speaking, int channels = 1)
    {
        double sum = 0;
        long count = 0;
        int frames = samples.Length / channels;
        for (int i = 0; i < frames; i++)
        {
            double v = channels == 1 ? samples[i] : (samples[2 * i] + samples[2 * i + 1]) / 2.0;
            bool counted = speaking is null ? Math.Abs(v) > 300 : i < speaking.Length && speaking[i];
            if (!counted) continue;
            sum += v * v;
            count++;
        }
        if (count < 1000) return null;
        double rms = Math.Sqrt(sum / count);
        if (rms < 1) return null;
        return Math.Clamp(TargetSpeechRms / rms, 0.25, 6);
    }

    /// <summary>Applies <paramref name="gain"/> and rounds the peaks off softly below −1 dBFS.</summary>
    public static void Round(float[] samples, double gain)
    {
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
/// Background music made by ClickTrail itself (no files, nothing to license), in a mood: "calm" (soft chords),
/// "bright" (the same with a light arpeggio), "upbeat" (quicker chords, a plucked arpeggio and a soft beat) and
/// "focused" (slow, darker chords with a quiet steady pulse, to think along to). It repeats seamlessly and sits under
/// the voice; with an ending, it comes home to its first chord and rings out as the video ends.
/// </summary>
public static class MusicBed
{
    public static readonly string[] Styles = { "calm", "bright", "upbeat", "focused" };

    private static readonly double[] C = { 261.63, 329.63, 392.00 }, G = { 246.94, 293.66, 392.00 }, Am = { 220.00, 261.63, 329.63 }, F = { 220.00, 261.63, 349.23 };

    /// <summary>
    /// A mood: its chords in order (the first is home) with the bass under each, how long each chord lasts, the gap
    /// between arpeggio notes (0: none), the gap between soft beats (0: none), the gap between quiet pulse notes (0:
    /// none), and how warm (dark) the sound is.
    /// </summary>
    private sealed record Mood(double[][] Chords, double[] Bass, double ChordSeconds, double Arpeggio, double Beat, double Pulse, float Warmth);

    // C – G – Am – F, one chord every 3 seconds (80 beats a minute, four beats a chord).
    private static readonly Mood Calm = new(new[] { C, G, Am, F }, new[] { 65.41, 98.00, 110.00, 87.31 }, 3.0, 0, 0, 0, 0.35f);
    private static readonly Mood Bright = Calm with { Arpeggio = 0.375 };
    // C – Am – F – G at 120 beats a minute: a chord every 2 seconds, eighth notes and a soft beat on every beat.
    private static readonly Mood Upbeat = new(new[] { C, Am, F, G }, new[] { 65.41, 110.00, 87.31, 98.00 }, 2.0, 0.25, 0.5, 0, 0.4f);
    // Am – F – C – G, a chord every 4 seconds (60 beats a minute), a quiet note on every beat.
    private static readonly Mood Focused = new(new[] { Am, F, C, G }, new[] { 110.00, 87.31, 65.41, 98.00 }, 4.0, 0, 0, 1.0, 0.25f);

    private static Mood MoodOf(string style) => style.Trim().ToLowerInvariant() switch
    {
        "bright" => Bright,
        "upbeat" => Upbeat,
        "focused" => Focused,
        _ => Calm,
    };

    /// <param name="ending">
    /// End on time: the home chord starts on a chord change at least 2.5 s before the end and rings out to silence at
    /// the very end. Off: the music simply stops (the mix fades it).
    /// </param>
    public static PcmAudio Generate(string style, double seconds, int rate = 48_000, bool ending = false)
    {
        var mood = MoodOf(style);
        int n = (int)Math.Ceiling(Math.Max(1, seconds) * rate);
        double total = n / (double)rate, span = mood.ChordSeconds;
        double home = ending ? span * Math.Floor(Math.Max(0, total - 2.5) / span) : double.PositiveInfinity;
        int beforeHome = ending && home > 0 ? ((int)Math.Round(home / span) - 1) % mood.Chords.Length : -1;
        var mix = new float[n];
        for (int i = 0; i < n; i++)
        {
            double t = i / (double)rate;
            bool last = t >= home;
            int number = (int)(t / span);
            double within = last ? t - home : t - number * span;
            int chord = last ? 0 : number % mood.Chords.Length;
            int before = last ? beforeHome : number > 0 ? (number - 1) % mood.Chords.Length : -1;
            // Each chord swells in while the one before fades out over the same 0.6 s, so a change has no step in it
            // (a step in the sound is heard as a click).
            double fadeIn = Math.Min(1, within / 0.6);
            double v = fadeIn * ChordSound(mood, chord, t);
            if (before >= 0 && fadeIn < 1) v += (1 - fadeIn) * ChordSound(mood, before, t);
            if (!last)
            {
                var notes = mood.Chords[chord];
                if (mood.Arpeggio > 0)
                {
                    // Up and down the chord an octave higher, each note plucked and fading.
                    int step = (int)(within / mood.Arpeggio);
                    double since = within - step * mood.Arpeggio;
                    v += 0.16 * Math.Exp(-since * 7) * Math.Sin(2 * Math.PI * notes[ArpeggioOrder[step % 4]] * 2 * t);
                }
                if (mood.Beat > 0)
                {
                    // A soft, low beat: a short thump that drops in pitch.
                    double since = within % mood.Beat;
                    v += 0.45 * Math.Sin(2 * Math.PI * (50 * since + 2.0 * (1 - Math.Exp(-since * 30)))) * Math.Exp(-since * 14);
                }
                if (mood.Pulse > 0)
                {
                    double since = within % mood.Pulse;
                    v += 0.1 * Math.Min(1, since / 0.01) * Math.Exp(-since * 4) * Math.Sin(2 * Math.PI * notes[0] * t);
                }
            }
            else
            {
                // Home: the chord rings out, dying away to silence at the very end.
                double u = Math.Clamp((t - home) / Math.Max(0.1, total - home), 0, 1), c = Math.Cos(u * Math.PI / 2);
                v *= c * c;
            }
            mix[i] = (float)v;
        }
        // Gentle low-pass for warmth.
        float prev = 0;
        for (int i = 0; i < n; i++) prev = mix[i] = prev + mood.Warmth * (mix[i] - prev);
        float peak = 0;
        for (int i = 0; i < n; i++) peak = Math.Max(peak, Math.Abs(mix[i]));
        var samples = new short[n];
        for (int i = 0; i < n; i++) samples[i] = (short)(mix[i] / Math.Max(1e-6f, peak) * 14000);
        return new PcmAudio(rate, samples);
    }

    /// <summary>The order an arpeggio plays a chord's notes in: up and back down.</summary>
    private static readonly int[] ArpeggioOrder = { 0, 1, 2, 1 };

    /// <summary>One chord at full level at time <paramref name="t"/>: its notes, each a little detuned, and its bass.</summary>
    private static double ChordSound(Mood mood, int chord, double t)
    {
        double v = 0;
        foreach (var f in mood.Chords[chord])
            v += Math.Sin(2 * Math.PI * f * t) * 0.6 + Math.Sin(2 * Math.PI * f * 1.003 * t) * 0.4 + 0.12 * Math.Sin(4 * Math.PI * f * t);
        return v * 0.18 + 0.32 * Math.Sin(2 * Math.PI * mood.Bass[chord] * t);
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