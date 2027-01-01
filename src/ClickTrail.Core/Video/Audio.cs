namespace ClickTrail.Core.Video;

/// <summary>Mono 16-bit sound.</summary>
public sealed record PcmAudio(int SampleRate, short[] Samples)
{
    private readonly short[]? _here = Samples;
    private readonly SoundRoom.Rested? _rested;

    private PcmAudio(int rate, SoundRoom.Rested rested) : this(rate, Array.Empty<short>()) => (_here, _rested) = (null, rested);

    /// <summary>A sound that lies on the disk until it is listened to (see <see cref="SoundRoom.Rest"/>).</summary>
    internal static PcmAudio Resting(PcmAudio audio, SoundRoom.Rested rested) => new(audio.SampleRate, rested) { Thoughts = audio.Thoughts, Reading = audio.Reading };

    /// <summary>
    /// What a voice said in it, one thought after the other, and when each begins. Known of speech that was made here thought by thought; null for
    /// every other sound, such as a recording. It stays with the sound when that is made louder, kept for later or laid on the disk.
    /// </summary>
    public IReadOnlyList<SpokenThought>? Thoughts { get; init; }

    /// <summary>How the words of a written narration are said in it, when that is known.</summary>
    internal Reading? Reading { get; init; }

    /// <summary>The samples. Of sound that rests on the disk they are read when asked for: take them once, not once a sample.</summary>
    public short[] Samples
    {
        get => _here ?? _rested!.Samples;
        init => (_here, _rested) = (value, null);
    }

    /// <summary>How many samples there are, known without reading them.</summary>
    public int Length => _here?.Length ?? _rested!.Length;

    /// <summary>A stretch of the samples, quiet where it reaches past the sound; of sound that rests on the disk only this is read.</summary>
    public short[] Part(long from, int count)
    {
        var part = new short[Math.Max(0, count)];
        long first = Math.Max(0, from), last = Math.Min(Length, from + part.Length);
        if (last <= first) return part;
        var into = part.AsSpan((int)(first - from), (int)(last - first));
        if (_here is not null) _here.AsSpan((int)first, into.Length).CopyTo(into);
        else _rested!.Read((int)first, into);
        return part;
    }

    public double Seconds => Length / (double)SampleRate;

    /// <summary>The loudest sample (0 to 32768).</summary>
    public int Peak => Length == 0 ? 0 : Samples.Max(s => Math.Abs((int)s));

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
        var Samples = this.Samples;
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
        var Samples = this.Samples;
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
        return this with { SampleRate = rate, Samples = output };
    }

    /// <summary>Reads mono or stereo 16-bit PCM from a WAV file's bytes (stereo is mixed down).</summary>
    public static PcmAudio FromWav(byte[] wav) => FromWav(new MemoryStream(wav, writable: false));

    /// <summary>The same from an open file, a part at a time, so that hours of sound take no more memory than their samples.</summary>
    public static PcmAudio FromWav(Stream wav)
    {
        long length = wav.Length;
        var head = new byte[16];
        if (length < 44 || wav.ReadAtLeast(head.AsSpan(0, 12), 12, throwOnEndOfStream: false) < 12 || head[0] != 'R' || head[1] != 'I' || head[8] != 'W')
            throw new InvalidDataException("Not a WAV file.");
        int channels = 1, rate = 16000, bits = 16;
        for (long pos = 12; pos + 8 <= length;)
        {
            wav.Position = pos;
            wav.ReadExactly(head, 0, 8);
            string id = System.Text.Encoding.ASCII.GetString(head, 0, 4);
            long body = pos + 8, size = BitConverter.ToUInt32(head, 4);
            // A chunk said to run past the end of the file is cut at the end.
            if (body + size > length) size = length - body;
            if (id == "fmt ")
            {
                if (size < 16) throw new InvalidDataException("The WAV file's format description is too short.");
                wav.ReadExactly(head, 0, 16);
                channels = BitConverter.ToInt16(head, 2);
                rate = BitConverter.ToInt32(head, 4);
                bits = BitConverter.ToInt16(head, 14);
                if (channels is < 1 or > 16 || rate is < 1000 or > 768_000)
                    throw new InvalidDataException($"The WAV file's format is not one that can be read ({channels} channels at {rate} Hz).");
            }
            else if (id == "data")
            {
                if (bits != 16) throw new InvalidDataException("Only 16-bit sound is supported.");
                int frames = (int)Math.Min(Array.MaxLength, size / (2 * channels)), at = 0;
                var samples = new short[frames];
                // About a second of samples at a time.
                var part = new short[1 << 16];
                while (at < frames)
                {
                    int now = Math.Min(part.Length / channels, frames - at);
                    wav.ReadExactly(System.Runtime.InteropServices.MemoryMarshal.AsBytes(part.AsSpan(0, now * channels)));
                    if (channels == 1) part.AsSpan(0, now).CopyTo(samples.AsSpan(at));
                    else
                        for (int i = 0; i < now; i++)
                        {
                            int sum = 0;
                            for (int c = 0; c < channels; c++) sum += part[i * channels + c];
                            samples[at + i] = (short)(sum / channels);
                        }
                    at += now;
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
        using var ms = new MemoryStream(44 + Length * 2);
        WriteWav(ms, Samples, SampleRate, 1);
        return ms.ToArray();
    }

    /// <summary>Writes 16-bit sound with <paramref name="channels"/> interleaved channels as a WAV file, straight from the samples.</summary>
    /// <param name="marks">Places in the sound with a name (chapters), kept as the file's cue marks: sound editors show them.</param>
    public static void WriteWav(Stream destination, ReadOnlySpan<short> samples, int rate, int channels, IReadOnlyList<(double At, string Name)>? marks = null)
    {
        // The sizes in a WAV file go up to four billion bytes (six hours of stereo).
        uint bytes = checked((uint)(samples.Length * 2L));
        using var w = new BinaryWriter(destination, System.Text.Encoding.UTF8, leaveOpen: true);
        byte[] more = marks is { Count: > 0 } ? Marks(marks, rate, samples.Length / Math.Max(1, channels)) : Array.Empty<byte>();
        w.Write("RIFF"u8); w.Write(checked(36 + bytes + (uint)more.Length)); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)channels); w.Write(rate); w.Write(rate * 2 * channels); w.Write((short)(2 * channels)); w.Write((short)16);
        w.Write("data"u8); w.Write(bytes);
        // A part at a time: more than two billion bytes do not go in one.
        for (int at = 0; at < samples.Length; at += 1 << 20)
            w.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(samples.Slice(at, Math.Min(1 << 20, samples.Length - at))));
        w.Write(more);
        w.Flush();
    }

    /// <summary>The marks' places ("cue ") and their names ("LIST adtl"), each part of an even length.</summary>
    private static byte[] Marks(IReadOnlyList<(double At, string Name)> marks, int rate, int frames)
    {
        using var all = new MemoryStream();
        using var w = new BinaryWriter(all);
        w.Write("cue "u8); w.Write(4 + 24 * marks.Count); w.Write(marks.Count);
        for (int i = 0; i < marks.Count; i++)
        {
            int at = (int)Math.Clamp(Math.Round(marks[i].At * rate), 0, Math.Max(0, frames - 1));
            w.Write(i + 1); w.Write(at); w.Write("data"u8); w.Write(0); w.Write(0); w.Write(at);
        }
        using var names = new MemoryStream();
        using (var n = new BinaryWriter(names, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            n.Write("adtl"u8);
            for (int i = 0; i < marks.Count; i++)
            {
                var text = System.Text.Encoding.UTF8.GetBytes(marks[i].Name.Trim() + "\0");
                n.Write("labl"u8); n.Write(4 + text.Length); n.Write(i + 1); n.Write(text);
                if (text.Length % 2 == 1) n.Write((byte)0);
            }
        }
        w.Write("LIST"u8); w.Write((int)names.Length); w.Write(names.ToArray());
        w.Flush();
        return all.ToArray();
    }

    /// <summary>The marks in a WAV file, in order: when each is, and its name. None when it has none, or when they cannot be read.</summary>
    public static IReadOnlyList<(double At, string Name)> MarksOf(byte[] wav)
    {
        var places = new List<(int Id, uint At)>();
        var names = new Dictionary<int, string>();
        int rate = 0;
        // Each part: four letters, its size, and what is in it, filled up to an even length.
        static IEnumerable<(string Id, int From, int Size)> Parts(byte[] all, int from, int to)
        {
            for (long at = from; at + 8 <= to;)
            {
                long size = Math.Min(BitConverter.ToUInt32(all, (int)at + 4), to - at - 8);
                yield return (System.Text.Encoding.ASCII.GetString(all, (int)at, 4), (int)at + 8, (int)size);
                at += 8 + size + (size & 1);
            }
        }
        foreach (var (id, from, size) in Parts(wav, 12, wav.Length))
        {
            if (id == "fmt " && size >= 16) rate = BitConverter.ToInt32(wav, from + 4);
            else if (id == "cue " && size >= 4)
                for (int k = 0, count = BitConverter.ToInt32(wav, from); k < count && 4 + 24 * (k + 1) <= size; k++)
                    places.Add((BitConverter.ToInt32(wav, from + 4 + 24 * k), BitConverter.ToUInt32(wav, from + 4 + 24 * k + 20)));
            else if (id == "LIST" && size >= 4 && wav.AsSpan(from, 4).SequenceEqual("adtl"u8))
                foreach (var (what, at, length) in Parts(wav, from + 4, from + size))
                    if (what == "labl" && length >= 4) names[BitConverter.ToInt32(wav, at)] = System.Text.Encoding.UTF8.GetString(wav, at + 4, length - 4).TrimEnd('\0');
        }
        return rate <= 0 ? Array.Empty<(double, string)>() : places.OrderBy(p => p.At).Select(p => (p.At / (double)rate, names.GetValueOrDefault(p.Id, ""))).ToList();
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

    /// <summary>
    /// Speech of these words that was kept before the start of each thought was kept with it: the same sound with its <see cref="PcmAudio.Thoughts"/>.
    /// Null when they cannot be told for certain, so that the words are spoken again. A narrator that does not speak thought by thought gives it back
    /// as it is.
    /// </summary>
    PcmAudio? WithThoughts(PcmAudio kept, string text, string? voice) => kept;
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
public interface IVoiceModel : IDownloadedModel;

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
        IReadOnlySet<int>? asRecorded = null, IReadOnlyDictionary<string, PcmAudio>? soundFiles = null)
    {
        using var mixed = MixAll(timeline, narrations, music, asRecorded, soundFiles, stems: false);
        return mixed.Mix.ToArray();
    }

    /// <summary>
    /// A finished sound track: <see cref="Mix"/> with <see cref="Channels"/> channels (interleaved), and, when they were
    /// asked for, the voice, the music and the effects on their own at the levels used in the mix (the voice and the
    /// music in one channel, the effects with the mix's channels).
    /// </summary>
    /// <remarks>The sound of a long video lies in files (see <see cref="SoundRoom"/>), which go when the mix is let go.</remarks>
    public sealed record SoundMix(SoundSamples Mix, int Channels, SoundSamples? Voice = null, SoundSamples? Music = null, SoundSamples? Effects = null) : IDisposable
    {
        internal SoundRoom? Room { get; init; }
        public void Dispose() => Room?.Dispose();

        /// <summary>What the finished two-channel sound is like, listened to again; null for one channel.</summary>
        public StereoFacts? Stereo { get; init; }
        /// <summary>How many of the cuts have a low drum on them in the finished sound; null without cuts on the beat.</summary>
        public (int On, int Of, double Off)? OnBeat { get; init; }
    }

    /// <summary>
    /// How loud the music is at each frame, from 0 to 1 (its loudest), as it is laid under the video, for things that move
    /// with it. Null when the video has none.
    /// </summary>
    public static float[]? MusicLevels(CompositionTimeline timeline, PcmAudio? music, int fps, int frames)
    {
        const int rate = SoundTrack.SampleRate;
        int per = rate / fps;
        if (frames <= 0 || MusicPlan(timeline, music, rate, (int)Math.Min(int.MaxValue / 2, (long)frames * per)) is not { } bed) return null;
        var levels = new float[frames + 1];
        for (int f = 0; f < frames; f++)
        {
            double sum = 0;
            int from = f * per, to = Math.Min(bed.End, from + per);
            // Every third sample is enough to know how loud it is.
            for (int k = from; k < to; k += 3) { double v = bed.At(k); sum += v * v; }
            levels[f] = (float)Math.Sqrt(sum / Math.Max(1, (to - from + 2) / 3));
        }
        var sorted = levels.Where(v => v > 1).OrderBy(v => v).ToArray();
        if (sorted.Length == 0) return null;
        float top = Math.Max(1, sorted[(int)(sorted.Length * 0.97)]);
        for (int f = 0; f < levels.Length; f++) levels[f] = Math.Min(1, levels[f] / top);
        // It rises with the music and falls a little more slowly, so a thing that follows it does not flicker.
        float fall = (float)Math.Pow(0.75, 30.0 / fps);
        for (int f = 1; f < levels.Length; f++) levels[f] = Math.Max(levels[f], levels[f - 1] * fall);
        return levels;
    }

    /// <summary>Two channels when effects follow the screen or a sound is placed left or right by hand; otherwise one.</summary>
    public static int ChannelsFor(VideoComposition c) =>
        c.Voice.PanEffects || c.Music?.Wide == true || c.Scenes.Any(s => s.Sounds.Any(x => x.Pan is { } p && p != 0)) ? 2 : 1;

    /// <inheritdoc cref="Mix"/>
    /// <param name="stems">Keep the voice, music and effects apart as well (null: as the composition says).</param>
    /// <param name="descriptions">
    /// Each scene's audio description, said after its narration (see <see cref="CompositionTimeline.DescriptionStart"/>),
    /// the music ducking under it as under the narration: for the audio-description sound track.
    /// </param>
    /// <param name="longSeconds">From this length on, the sound is held in files and not in memory.</param>
    public static SoundMix MixAll(CompositionTimeline timeline, IReadOnlyDictionary<int, PcmAudio> narrations, PcmAudio? music,
        IReadOnlySet<int>? asRecorded = null, IReadOnlyDictionary<string, PcmAudio>? soundFiles = null, bool? stems = null,
        IReadOnlyDictionary<int, PcmAudio>? descriptions = null, double longSeconds = SoundRoom.LongSeconds, CancellationToken ct = default)
    {
        // What is only needed while it is mixed goes at the end; what is finished goes with the mix.
        using var work = new SoundRoom(longSeconds);
        var kept = new SoundRoom(longSeconds);
        try { return MixIn(work, kept, timeline, narrations, music, asRecorded, soundFiles, stems, descriptions, ct) with { Room = kept }; }
        catch { kept.Dispose(); throw; }
    }

    private static SoundMix MixIn(SoundRoom work, SoundRoom kept, CompositionTimeline timeline, IReadOnlyDictionary<int, PcmAudio> narrations, PcmAudio? music,
        IReadOnlySet<int>? asRecorded, IReadOnlyDictionary<string, PcmAudio>? soundFiles, bool? stems, IReadOnlyDictionary<int, PcmAudio>? descriptions, CancellationToken ct)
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
        bool effectsApart = apart || channels == 2, tuneApart = apart || channels == 2 && c.Music?.Wide == true;
        var voiceRoom = work.Take<float>(length);
        var speakingRoom = work.Take<bool>(length);
        var effectsRoom = effectsApart ? work.Take<float>((long)length * channels) : voiceRoom;
        var tuneRoom = tuneApart ? work.Take<float>(length) : voiceRoom;
        // Adds a sound at a time in seconds; whatever falls before the start or after the end is left out.
        (int From, int To, long At) Span(int count, double seconds)
        {
            long at = (long)Math.Floor(seconds * rate);
            return ((int)Math.Clamp(-at, 0, count), (int)Math.Clamp(length - at, 0, count), at);
        }
        void Add(float[] sound, double seconds, double pan = 0, double volume = 1)
        {
            var (from, to, at) = Span(sound.Length, seconds);
            if (to <= from) return;
            // Where the sound's first part that is heard goes.
            var effects = effectsRoom.Span[((int)(at + from) * channels)..];
            if (channels == 1)
            {
                for (int k = from; k < to; k++) effects[k - from] += (float)(sound[k] * volume);
                return;
            }
            // As loud wherever it is placed: in the middle, each side gets the sound at its own level.
            double angle = (Math.Clamp(pan, -1, 1) + 1) * Math.PI / 4;
            float left = (float)(Math.Cos(angle) * Math.Sqrt(2) * volume), right = (float)(Math.Sin(angle) * Math.Sqrt(2) * volume);
            for (int k = from; k < to; k++)
            {
                effects[2 * (k - from)] += sound[k] * left;
                effects[2 * (k - from) + 1] += sound[k] * right;
            }
        }
        // Speech, stopped (with a quick fade) at a clip's cut when it would run on past it.
        void AddSpeech(float[] sound, double seconds, double? until = null, IReadOnlyList<(double Start, double End)>? said = null)
        {
            var (from, to, at) = Span(sound.Length, seconds);
            Span<float> voice = voiceRoom.Span;
            var speaking = speakingRoom.Span;
            int fade = 0;
            if (until is { } cut && (long)Math.Floor(cut * rate) - at is var stop && stop < to)
            {
                to = (int)Math.Max(from, stop);
                fade = Math.Min(rate * 3 / 20, to - from);
            }
            for (int k = from; k < to; k++)
            {
                float gain = fade > 0 && k >= to - fade ? (to - k) / (float)fade : 1;
                voice[(int)(at + k)] += sound[k] * gain;
                speaking[(int)(at + k)] |= said is null;
            }
            // A voice recorded with a screen is there all the time: someone speaks only where it is heard.
            foreach (var (begins, ends) in said ?? Array.Empty<(double, double)>())
                for (long k = Math.Max(0, at + (long)((begins - 0.05) * rate)), last = Math.Min(length, at + (long)((ends + 0.05) * rate)); k < last; k++) speaking[(int)k] = true;
        }
        // Made once each: the same tick, chime, whoosh, pop, click and placed sound every time they sound.
        var made = new Dictionary<string, float[]>();
        float[] Made(string name, Func<float[]> make) => made.TryGetValue(name, out var s) ? s : made[name] = make();
        bool follow = c.Voice.PanEffects;
        for (int i = 0; i < c.Scenes.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var scene = c.Scenes[i];
            double start = timeline.Starts[i], end = start + timeline.Lengths[i];
            // A clip of a scene (a cold open, a teaser) is heard only while it shows: sounds of the action before its
            // first moment or after its cut are left out, and its voice stops at the cut.
            bool clip = scene.CutAt is not null || scene.ActionFrom is not null;
            bool Heard(double at) => !clip || (at >= start - 0.001 && at < end);
            if (narrations.TryGetValue(i, out var speech))
                AddSpeech(Voiced(asRecorded?.Contains(i) == true ? speech : speech.Normalize(), c.Voice, rate), start + timeline.VoiceStart(i),
                    scene.CutAt is not null ? end : null, scene.Kind == SceneKind.Footage && Footages.Speaks(c, i) ? timeline.VoicedIn(i) ?? SpeechTiming.Voiced(speech) : null);
            if (descriptions?.TryGetValue(i, out var description) == true)
                AddSpeech(Voiced(description.Normalize(), c.Voice, rate), start + timeline.DescriptionStart(i));
            int keyIndex = 0;
            double keys = follow ? KeysPan(timeline, i) : 0;
            // Sounds of the action are heard when it is seen: later after a freeze, closer together when sped up.
            double Seen(double action) => start + timeline.SeenTime(i, action);
            foreach (var (at0, kind, gap) in timeline.KeyHits(i))
            {
                // Quick fingers touch the keys more lightly.
                var key = SoundExtras.Key(keyIndex++, kind);
                if (Heard(Seen(at0))) Add(key, Seen(at0), keys, Math.Clamp(0.55 + gap * 3.2, 0.62, 1));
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
                    else if (effect == SoundEffect.Page) Add(Made("page:" + timeline.TransitionLength(i), () => SoundEffects.Page(rate, timeline.TransitionLength(i))), start);
                    else if (effect == SoundEffect.RubIn)
                        Add(Made("rub:" + timeline.TransitionLength(i), () => Rub(rate, timeline.TransitionLength(i))), start);
                    else if (effect == SoundEffect.Rub)
                    {
                        if (Heard(Seen(when))) Add(Made("rub:" + CompositionTimeline.WipeSeconds, () => Rub(rate, CompositionTimeline.WipeSeconds)), Math.Max(0, Seen(when)));
                    }
                    else if (Heard(Seen(when))) Add(Made("pop", () => Pop(rate)), Math.Max(0, Seen(when)), follow ? pan : 0);
                }
            if (c.Voice.MovementSounds)
                foreach (var (when, sound, volume, pan) in MovementTimes(timeline, i))
                    if (Heard(Seen(when)))
                        Add(Made("move:" + sound, () => sound switch { "whoosh" => Whoosh(rate), "pop" => Pop(rate), _ => SoundExtras.Tap(rate) }), Math.Max(0, Seen(when)), follow ? pan : 0, volume);
            // A glitch crackles for as long as each of its bursts is seen.
            if (c.Voice.Effects)
                foreach (var (when, seconds, strength, seed) in GlitchBursts.In(timeline, i))
                    if (Heard(Seen(when)))
                    {
                        double lasts = Math.Round(timeline.SeenTime(i, when + seconds) - timeline.SeenTime(i, when), 3);
                        if (lasts >= 0.02) Add(Made($"glitch:{lasts}:{seed}", () => SoundEffects.Glitch(rate, lasts, seed)), Seen(when), 0, strength);
                    }
            // A small bell as the program runs right.
            if (c.Voice.Effects && timeline.Celebration(i) is { } right && Heard(Seen(right)))
                Add(Made("right", () => SoundEffects.Make("ding", rate)!), Seen(right), 0, 0.7);
            // A clip's own sound, where the clip shows.
            if (timeline.Elements(i) is { } shown)
                foreach (var p in shown.Items)
                    if (p.Element is { Clip: { Length: > 0 } film, Play: { Volume: > 0 } play } && soundFiles?.TryGetValue(film, out var own) == true)
                    {
                        double until = double.IsInfinity(p.End) ? timeline.Lengths[i] : p.End;
                        if (play.Sound(ToFloat(own.Resample(rate).Samples), rate, Math.Max(0, timeline.SeenTime(i, until) - timeline.SeenTime(i, p.Start))) is { Length: > 0 } heard && Heard(Seen(p.Start)))
                            Add(heard, Seen(p.Start), 0, Math.Clamp(play.Volume, 0, 1));
                    }
            // A game's own sounds: steps, jumps, landings, pickups and hits.
            var played = (timeline.Lesson(i)?.Game?.Sounds ?? Array.Empty<(double, string)>()).Concat(timeline.Lesson(i)?.Stage?.Sounds ?? Array.Empty<(double, string)>())
                .Concat(c.Voice.Effects ? timeline.Lesson(i)?.Family?.Sounds ?? Array.Empty<(double, string)>() : Array.Empty<(double, string)>())
                .Concat(c.Voice.Effects ? timeline.Lesson(i)?.HandSounds ?? Array.Empty<(double, string)>() : Array.Empty<(double, string)>())
                .Concat(c.Voice.Effects ? HandOverlays.Sounds(scene, timeline.Hands.Count > i ? timeline.Hands[i] : null) : Array.Empty<(double, string)>());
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
        return Finish(work, kept, timeline, narrations.Count > 0, music, soundFiles, stems, apart, channels, length, voiceRoom, speakingRoom, effectsRoom, tuneRoom, ct);
    }

    /// <summary>The music is laid under the voice, everything is added up, brought to its level and written as 16-bit sound.</summary>
    private static SoundMix Finish(SoundRoom work, SoundRoom kept, CompositionTimeline timeline, bool narrated, PcmAudio? music, IReadOnlyDictionary<string, PcmAudio>? soundFiles,
        bool? stems, bool apart, int channels, int length, Memory<float> voiceRoom, Memory<bool> speakingRoom, Memory<float> effectsRoom, Memory<float> tuneRoom, CancellationToken ct)
    {
        // Asked in the loops too, about every twenty seconds of sound: a video of hours can be stopped at any moment.
        const int Often = (1 << 20) - 1;
        int rate = SoundTrack.SampleRate;
        var c = timeline.Composition;
        bool effectsApart = !effectsRoom.Equals(voiceRoom), tuneApart = !tuneRoom.Equals(voiceRoom);
        Span<float> voice = voiceRoom.Span, effects = effectsRoom.Span, tune = tuneRoom.Span;
        ReadOnlySpan<bool> speaking = speakingRoom.Span;
        // What the computer played while the screen was recorded, lowered while someone speaks.
        if (FootageSound.Others(timeline, soundFiles, rate, work.Take<float>, length, k => Speaking(speakingRoom.Span, k, rate)) is { } recorded)
        {
            var others = recorded.Span;
            for (int k = 0; k < length; k++)
                for (int ch = 0; ch < (effectsApart ? channels : 1); ch++) effects[effectsApart ? k * channels + ch : k] += others[k];
        }
        // The quiet sound of a room under the whole narration, soft at both ends.
        if (c.Voice.RoomTone && narrated)
        {
            var room = SoundExtras.RoomTone(rate);
            for (int k = 0; k < length; k++) voice[k] += (float)(room[k % room.Length] * Math.Min(1, Math.Min(k, length - 1 - k) / (double)rate));
        }
        var layer = c.Music ?? new MusicLayer();
        bool musicPlays = false;
        if (MusicPlan(timeline, music, rate, length, ct) is { } bed)
        {
            musicPlays = true;
            double gain = Math.Clamp(layer.Volume, 0, 1);
            // The duck level follows the voice smoothly (a quarter second down, half a second back up).
            double duck = 1, down = 1.0 / (0.25 * rate), up = 1.0 / (0.5 * rate);
            int end = bed.End, fadeIn = rate, fadeOut = layer.EndOnTime ? rate * 3 / 10 : rate;
            for (int k = 0; k < end; k++)
            {
                if ((k & Often) == 0) ct.ThrowIfCancellationRequested();
                double target = layer.Duck && Speaking(speaking, k, rate) ? 0.3 : 1;
                duck = duck > target ? Math.Max(target, duck - down) : Math.Min(target, duck + up);
                double edge = Math.Min(1, Math.Min(k / (double)fadeIn, (end - k) / (double)fadeOut));
                tune[k] += (float)(bed.At(k) * gain * duck * edge);
            }
        }
        // The mix: the voice's own room when everything went into it; otherwise voice, music and effects added up (into
        // the effects' own room, when they are not wanted apart).
        var mix = voice;
        if (effectsApart || tuneApart)
        {
            if (apart || !effectsApart) mix = work.Take<float>((long)length * channels).Span;
            else mix = effects;
            // (A wide video's parts are also laid out left and right.)
            var echo = channels == 2 && layer.Wide && musicPlays && tuneApart ? new SoundExtras.Echo(rate) : null;
            for (int k = 0; k < length; k++)
            {
                if ((k & Often) == 0) ct.ThrowIfCancellationRequested();
                // Wide: a little less of the music in the middle, and what is put on the left is taken from the right.
                float centre = voice[k] + (tuneApart ? echo is null ? tune[k] : tune[k] * 0.8f : 0), aside = echo?.Next(tune, k) ?? 0;
                for (int ch = 0; ch < channels; ch++)
                    mix[k * channels + ch] = centre + (ch == 0 ? aside : -aside) + (effectsApart ? effects[k * channels + ch] : 0);
            }
            // What was added up is not needed again.
            if (!apart)
            {
                if (tuneApart) work.Release(tuneRoom);
                if (effectsApart) work.Release(voiceRoom);
                voice = tune = default;
            }
        }
        double level = 1;
        bool spoken = speaking.IndexOf(true) >= 0;
        // Levelled on the speech. A video where no one speaks but music plays is levelled on all its sound, so the music
        // is not left far under what video sites play; with neither, a few clicks alone are not pushed up.
        bool everything = !spoken && musicPlays;
        ct.ThrowIfCancellationRequested();
        if (c.Voice.Loudness && Loudness.Gain(mix, speaking, channels, everything) is { } g)
        {
            level = g;
            Loudness.Round(mix, g);
        }
        // Music brought up has dense peaks, some between the samples: it is held under −1 dBTP as a compressed voice is.
        ct.ThrowIfCancellationRequested();
        if (c.Voice.Compressor || everything && level > 1) TruePeak.Limit(mix, rate, channels, -1);
        ct.ThrowIfCancellationRequested();
        var finished = ToShorts(kept, mix, 1);
        ct.ThrowIfCancellationRequested();
        // The main track is listened to again: what is in the middle, and whether the cuts are on the drum.
        bool main = stems is null;
        return new SoundMix(finished, channels,
            apart ? ToShorts(kept, voice, level) : null, apart ? ToShorts(kept, tune, level) : null, apart ? ToShorts(kept, effects, level) : null)
        {
            Stereo = main && channels == 2 ? SoundExtras.Stereo(finished.Span, channels, spoken ? speaking : default) : null,
            OnBeat = main && c.Canvas.CutsOnBeat && musicPlays ? DrumBeat.Check(finished.Span, rate, channels, CutsInTheClear(timeline, speaking, rate)) : null,
        };
    }

    /// <summary>The cuts with no speech close by: there the drum can be heard on its own in the finished sound.</summary>
    private static List<double> CutsInTheClear(CompositionTimeline timeline, ReadOnlySpan<bool> speaking, int rate)
    {
        var clear = new List<double>();
        for (int i = 1; i < timeline.Composition.Scenes.Count; i++)
        {
            if (timeline.Beat(i) is null) continue;
            double at = timeline.Starts[i];
            int from = (int)Math.Clamp((at - 0.12) * rate, 0, speaking.Length), to = (int)Math.Clamp((at + 0.12) * rate, from, speaking.Length);
            if (to > from && speaking[from..to].IndexOf(true) < 0) clear.Add(at);
        }
        return clear;
    }

    private static SoundSamples ToShorts(SoundRoom room, ReadOnlySpan<float> samples, double gain)
    {
        var made = room.Take<short>(samples.Length);
        var output = made.Span;
        for (int k = 0; k < samples.Length; k++) output[k] = (short)Math.Clamp(Math.Round(samples[k] * gain), short.MinValue, short.MaxValue);
        return new SoundSamples(made);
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
    private static MusicBedPlan? MusicPlan(CompositionTimeline timeline, PcmAudio? file, int rate, int length, CancellationToken ct = default)
    {
        var c = timeline.Composition;
        if (c.Music is null && c.Scenes.All(s => string.IsNullOrWhiteSpace(s.Music))) return null;
        var layer = c.Music ?? new MusicLayer();
        var chosen = ChapterMusic.Choices(c);
        int end = (int)Math.Min(length, Math.Round(timeline.Duration * rate));
        if (end <= 0) return null;
        // The stretches of scenes that share a choice (null: the video's own music; "none": quiet).
        var stretches = new List<(int From, int To, string? Choice)>();
        for (int i = 0; i < c.Scenes.Count; i++)
        {
            string? choice = chosen[i] is { } m && !string.IsNullOrWhiteSpace(m) ? (MusicLayer.IsNone(m) ? "none" : m.Trim().ToLowerInvariant()) : null;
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
                main = MusicBed.Laid(style, end / (double)rate, rate, ending: layer.EndOnTime, ct);
        }
        if (stretches.Count == 1 && stretches[0].Choice is null or "none")
            return stretches[0].Choice is null && main is not null ? new MusicBedPlan(end, k => main.At(k)) : null;
        // Each change fades across over the crossfade (never longer than the shortest stretch).
        int half = (int)Math.Min(layer.Crossfade * rate, stretches.Min(s => s.To - s.From)) / 2;
        var pieces = new (int From, int To, Func<MusicFit.Fitted?>? Make, int Offset)[stretches.Count];
        // Each piece is made when it is first heard and let go when it is over, so the many chapters of a long video
        // do not all take memory at once.
        var playing = new MusicFit.Fitted?[stretches.Count];
        for (int s = 0; s < stretches.Count; s++)
        {
            var (from, to, choice) = stretches[s];
            int a = s == 0 ? from : Math.Max(0, from - half), b = s == stretches.Count - 1 ? to : Math.Min(end, to + half);
            // A style's piece starts a whole number of beats before its first scene, so its beats fall on that
            // scene's start (and cuts on the beat line up with them).
            int offset = a;
            if (choice is not (null or "none") && Beats.OfStyle(choice) is { } beat)
                offset = from - (int)(Math.Ceiling((from - a) / (beat * rate) - 1e-9) * beat * rate);
            pieces[s] = (a, b, choice switch
            {
                null => main is null ? null : () => main,
                "none" => null,
                _ => () => MusicBed.Laid(choice, (b - offset) / (double)rate, rate, ending: layer.EndOnTime, ct),
            }, choice is null ? 0 : offset);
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
            while (current < pieces.Length - 1 && pieces[current].To <= k) playing[current++] = null;
            while (current > 0 && pieces[current].From > k) current--;
            double v = 0;
            for (int s = Math.Max(0, current - 1); s <= Math.Min(pieces.Length - 1, current + 1); s++)
            {
                var p = pieces[s];
                if (p.Make is null || k < p.From || k >= p.To) continue;
                v += (playing[s] ??= p.Make())!.At(k - p.Offset) * Weight(s, k);
            }
            return v;
        });
    }

    /// <summary>Rub: a duster wiping lines of a maths scene; RubIn: a duster wiping the board as the scene comes in; Page: a page that turns to show the scene.</summary>
    public enum SoundEffect { Whoosh, Pop, Rub, RubIn, Page }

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
        if (scene > 0 && into is TransitionKind.Slide or TransitionKind.Zoom or TransitionKind.Wipe or TransitionKind.SoftWipe or TransitionKind.Circle or TransitionKind.Swing or TransitionKind.Pass or TransitionKind.Ripple)
            yield return (timeline.TransitionLength(scene) / 2 - WhooshPeak, SoundEffect.Whoosh, 0);
        if (scene > 0 && into == TransitionKind.Page) yield return (0, SoundEffect.Page, 0);
        // A duster rubs the board: as the scene comes in, and at each wipe of a maths scene.
        if (scene > 0 && into == TransitionKind.Duster) yield return (0, SoundEffect.RubIn, 0);
        if (timeline.Lesson(scene) is { } lesson)
            foreach (var wipe in lesson.Wipes) yield return (wipe.At, SoundEffect.Rub, 0);
        // (A shortcut's keys are heard as key presses instead.)
        foreach (var o in s.Overlays.Where(o => o.Type is OverlayType.Callout or OverlayType.Text or OverlayType.Image).OrderBy(o => o.Start))
            yield return (o.Start, SoundEffect.Pop, o.Type == OverlayType.Image ? timeline.PanOf(scene, o.X, share: true) : timeline.PanOf(scene, o.X + (o.Width ?? 0) / 2));
    }

    /// <summary>
    /// The sounds of movement in a scene (seconds into its action): a whoosh for each move of the camera that can be seen,
    /// a pop for each label, bubble and badge, and a tick for each step of a lesson.
    /// </summary>
    public static IEnumerable<(double At, string Sound, double Volume, double Pan)> MovementTimes(CompositionTimeline timeline, int scene)
    {
        var s = timeline.Composition.Scenes[scene];
        double length = timeline.Lengths[scene];
        var moves = new List<double>();
        foreach (var z in s.Zooms.Where(z => z.Ease >= 0.25))
        {
            if (z.Start > 0.1) moves.Add(z.Start + z.Ease / 2);
            if (z.End is { } end && end + z.Ease < timeline.ActionEnd(scene)) moves.Add(end + z.Ease / 2);
        }
        if (timeline.Elements(scene) is { } plan)
        {
            if (plan.Camera is { } camera) moves.AddRange(camera.Spans.Where(m => m.End - m.Start is >= 0.25 and <= 4 && m.Start > 0.1).Select(m => (m.Start + m.End) / 2));
            // In one moment one pop: things that come in together are one sound.
            double last = -1;
            foreach (var (at, x) in plan.Items.Where(p => p.Element.Type is ElementType.Bubble or ElementType.Badge or ElementType.Chips or ElementType.Sticker)
                         .SelectMany(p => (p.ItemTimes.Count > 0 ? p.ItemTimes : new[] { p.Start }).Select(t => (At: t, X: p.Element.X ?? 0.5))).OrderBy(p => p.At))
            {
                if (at - last < 0.12) continue;
                last = at;
                yield return (at, "pop", 0.7, Math.Clamp((x - 0.5) * 1.2, -0.6, 0.6));
            }
        }
        double before = -1;
        foreach (double at in moves.OrderBy(m => m))
        {
            if (at - before < 0.5) continue;
            before = at;
            yield return (Math.Max(0, at - WhooshPeak), "whoosh", 0.5, 0);
        }
        if (timeline.Lesson(scene) is { } lesson && s.Kind is not SceneKind.Terminal)
            foreach (double at in lesson.Steps.Where(t => t > 0.3 && t < length)) yield return (at, "tick", 0.8, 0);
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
    private static bool Speaking(ReadOnlySpan<bool> speaking, int k, int rate)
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
        var (parts, waits) = Pauses(text);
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
                list[^1] = (phrase, waits[p] is { } exact ? markersSincePhrase == 0 ? exact : pause + exact : markersSincePhrase == 0 ? Math.Max(pause, MarkedPause) : pause + MarkedPause);
                markersSincePhrase++;
            }
        }
        return list;
    }

    /// <summary>The text between the pause marks, and the seconds each mark says (null for a plain one).</summary>
    private static (string[] Parts, double?[] Waits) Pauses(string text)
    {
        var parts = new List<string>();
        var waits = new List<double?>();
        text = text.Trim();
        int at = 0;
        foreach (System.Text.RegularExpressions.Match m in VoiceMarks.Pause().Matches(text))
        {
            parts.Add(text[at..m.Index]);
            waits.Add(m.Groups["s"].Success && double.TryParse(m.Groups["s"].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double wait) ? Math.Min(wait, 20) : null);
            at = m.Index + m.Length;
        }
        parts.Add(text[at..]);
        return (parts.ToArray(), waits.ToArray());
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

    // Where a sentence may end: at one of these marks before a space. (The last one is the full stop of Hindi.)
    private static readonly System.Text.RegularExpressions.Regex Ending =
        new(@"(?<=[.!?।])\s+(?=\S)", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    // Shortened words, in the languages a natural voice speaks: "approx. five", "at 5 p.m. we stop", "p. ex. ce fichier".
    private static readonly System.Text.RegularExpressions.Regex Shortened =
        new(@"(?<![\p{L}\p{N}.])(?:(?:\p{L}\.\s?)+(?:\p{L}|ex|ej)|approx|aprox|etc|ecc|vs|uds?|(?:ad|per)\ses)\.(?=\s)",
            System.Text.RegularExpressions.RegexOptions.CultureInvariant | System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>
    /// The sentences of a narration. One can begin with a small letter or a sign as well, as a command does: "ren gives a file a new name." No
    /// sentence ends at a shortened word ("approx. five"), at three dots that go on ("move, resize... everywhere") or at a mark that is part of what
    /// is said ("cd .. goes up", "dir /? lists them").
    /// </summary>
    internal static IReadOnlyList<string> Sentences(string text)
    {
        text = text.Trim();
        var sentences = new List<string>();
        var shortened = Shortened.Matches(text);
        int from = 0;
        foreach (System.Text.RegularExpressions.Match gap in Ending.Matches(text))
        {
            if (!Ends(gap.Index, text[gap.Index + gap.Length])) continue;
            sentences.Add(text[from..gap.Index]);
            from = gap.Index + gap.Length;
        }
        if (from < text.Length) sentences.Add(text[from..]);
        // What says nothing, such as an arrow, stays with the sentence before.
        for (int k = sentences.Count - 1; k > 0; k--)
        {
            if (sentences[k].Any(char.IsLetterOrDigit)) continue;
            sentences[k - 1] += " " + sentences[k];
            sentences.RemoveAt(k);
        }
        return sentences;

        bool Ends(int end, char next)
        {
            if (char.IsUpper(next) || next is '"' or '\'' or '(') return true;
            char mark = text[end - 1], before = end > 1 ? text[end - 2] : ' ';
            if (mark == '.' && shortened.Any(word => word.Index < end && end <= word.Index + word.Length)) return false;
            return char.IsDigit(next) || mark switch
            {
                '.' => !char.IsWhiteSpace(before) && before is not ('.' or '…'),
                '!' or '?' => !char.IsWhiteSpace(before) && !@"/\-*$^([{".Contains(before, StringComparison.Ordinal),
                _ => true,
            };
        }
    }

    /// <summary>A sentence as it is said in one go with the one before: with a capital letter, as the voice makes no pause before a small one.</summary>
    private static string Begun(string sentence) => char.ToUpperInvariant(sentence[0]) + sentence[1..];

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
        var segments = Segments(text);
        for (int s = 0; s < segments.Count; s++)
        {
            var thoughts = new List<string>();
            foreach (var sentence in Sentences(segments[s].Text))
            {
                if (thoughts.Count > 0)
                {
                    var last = thoughts[^1];
                    bool shortLead = Words(Sentences(last)[^1]) <= 4 && !last.EndsWith('?') && !Turns.IsMatch(sentence);
                    bool carriesOn = Continues.IsMatch(sentence) && !last.EndsWith('?');
                    if ((shortLead || carriesOn) && last.Length + 1 + sentence.Length <= MaxThoughtLength)
                    {
                        thoughts[^1] = last + " " + Begun(sentence);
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
                else pause = Beat(segments[s], thoughts[k], next);
                list.Add((thoughts[k], pause));
            }
        }
        return list;
    }

    /// <summary>
    /// Narration cut only where a [pause] mark stands, each stretch with the seconds of quiet after it: for a voice that
    /// finds its own rhythm between sentences and only needs the marked pauses kept.
    /// </summary>
    public static IReadOnlyList<(string Text, double PauseAfter)> Stretches(string text)
    {
        var segments = Segments(text);
        return segments.Select((x, s) => (x.Text, s + 1 < segments.Count ? Beat(x, x.Text, segments[s + 1].Text) : 0)).ToList();
    }

    /// <summary>Each stretch of text with the number of [pause] marks after it, and the seconds of those that say them.</summary>
    private static List<(string Text, int Beats, double? Exact)> Segments(string text)
    {
        var (parts, waits) = Pauses(text);
        var segments = new List<(string Text, int Beats, double? Exact)>();
        for (int p = 0; p < parts.Length; p++)
        {
            double? exact = p < parts.Length - 1 ? waits[p] : null;
            int marks = p < parts.Length - 1 && exact is null ? 1 : 0;
            if (parts[p].Trim().Length > 0) segments.Add((parts[p].Trim(), marks, exact));
            else if (segments.Count > 0) segments[^1] = (segments[^1].Text, segments[^1].Beats + marks, exact is null ? segments[^1].Exact : (segments[^1].Exact ?? 0) + exact);
        }
        return segments;
    }

    /// <summary>The quiet of the [pause] marks after a stretch: longer still when it closes a question or comes before a new point.</summary>
    private static double Beat((string Text, int Beats, double? Exact) segment, string said, string next) =>
        segment.Exact is { } exact ? exact + segment.Beats * ExtraBeat : Math.Max(BeatPause, Gap(said, next)) + (Math.Max(1, segment.Beats) - 1) * ExtraBeat;

    private static double Gap(string said, string next) =>
        Turns.IsMatch(next) ? TopicPause : said.EndsWith('?') ? AskedPause : ThoughtPause;

    private static int Words(string sentence) => sentence.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;

    /// <summary>The samples without the near-silence at their start and end (a few milliseconds kept, faded, so nothing clicks).</summary>
    public static float[] Trim(float[] samples, int rate) => Trim(samples, rate, out _);

    /// <summary>The same, telling how many samples were left out before the first one that is kept.</summary>
    public static float[] Trim(float[] samples, int rate, out int cut)
    {
        cut = 0;
        if (samples.Length == 0) return samples;
        float peak = 0;
        foreach (var s in samples) peak = Math.Max(peak, Math.Abs(s));
        if (peak <= 0) return Array.Empty<float>();
        float threshold = peak * 0.02f;
        int first = Array.FindIndex(samples, s => Math.Abs(s) > threshold);
        int last = Array.FindLastIndex(samples, s => Math.Abs(s) > threshold);
        int keep = rate * 30 / 1000;
        first = cut = Math.Max(0, first - keep);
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
        if (Gain(samples, speaking, 1, speaking is null) is { } gain) Round(samples, gain);
    }

    /// <summary>
    /// The gain that brings the speech to the target level, measured where the voice talks (with two channels,
    /// interleaved, on their average); null when there is too little sound to measure.
    /// </summary>
    /// <param name="everything">Measured on everything above near-silence instead, for sound in which nobody speaks.</param>
    public static double? Gain(ReadOnlySpan<float> samples, ReadOnlySpan<bool> speaking, int channels = 1, bool everything = false)
    {
        double sum = 0;
        long count = 0;
        int frames = samples.Length / channels;
        for (int i = 0; i < frames; i++)
        {
            double v = channels == 1 ? samples[i] : (samples[2 * i] + samples[2 * i + 1]) / 2.0;
            bool counted = everything ? Math.Abs(v) > 300 : i < speaking.Length && speaking[i];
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
    public static void Round(Span<float> samples, double gain)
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
    public static PcmAudio Generate(string style, double seconds, int rate = 48_000, bool ending = false, CancellationToken ct = default)
    {
        var mood = MoodOf(style);
        int n = (int)Math.Ceiling(Math.Max(1, seconds) * rate);
        double total = n / (double)rate, span = mood.ChordSeconds;
        double home = ending ? span * Math.Floor(Math.Max(0, total - 2.5) / span) : double.PositiveInfinity;
        int beforeHome = ending && home > 0 ? ((int)Math.Round(home / span) - 1) % mood.Chords.Length : -1;
        var mix = new float[n];
        Each(mix, i =>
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
            return (float)v;
        }, ct);
        // Gentle low-pass for warmth.
        float prev = 0;
        for (int i = 0; i < n; i++) prev = mix[i] = prev + mood.Warmth * (mix[i] - prev);
        float peak = 0;
        for (int i = 0; i < n; i++) peak = Math.Max(peak, Math.Abs(mix[i]));
        var samples = new short[n];
        for (int i = 0; i < n; i++) samples[i] = (short)(mix[i] / Math.Max(1e-6f, peak) * 14000);
        return new PcmAudio(rate, samples);
    }

    /// <summary>Works a sound out moment by moment, on all processors at once: no moment needs another.</summary>
    private static void Each(float[] into, Func<int, float> at, CancellationToken ct)
    {
        const int Part = 1 << 15;
        Parallel.For(0, (into.Length + Part - 1) / Part, new ParallelOptions { CancellationToken = ct }, p =>
        {
            for (int i = p * Part, end = Math.Min(into.Length, i + Part); i < end; i++) into[i] = at(i);
        });
    }

    /// <summary>How much of the music is made for a long video, in seconds: a whole number of rounds of each mood's chords, and of beats.</summary>
    internal const int RoundSeconds = 576;

    /// <summary>
    /// The music for a video, moment by moment. Up to about ten minutes it is made whole. For a longer video the first ten
    /// minutes are made and played round and round, joined at a change of chord as every change is joined; the ending is
    /// made for the video's end.
    /// </summary>
    internal static MusicFit.Fitted Laid(string style, double seconds, int rate = 48_000, bool ending = false, CancellationToken ct = default)
    {
        if (seconds <= RoundSeconds + 60) return MusicFit.Whole(Generate(style, seconds, rate, ending, ct).Samples);
        var mood = MoodOf(style);
        double span = mood.ChordSeconds;
        long total = (long)Math.Ceiling(seconds * rate), round = RoundSeconds * (long)rate, settle = rate / 100;
        double home = ending ? span * Math.Floor((total / (double)rate - 2.5) / span) : double.PositiveInfinity;
        long homeAt = ending ? (long)Math.Round(home * rate) : long.MaxValue;
        // Warmth: each value leans on the one before, so a stretch begins a hundredth of a second early to settle.
        float[] Made(int count, Func<int, double> at)
        {
            var made = new float[count + (int)settle];
            Each(made, i => (float)at(i - (int)settle), ct);
            float prev = 0;
            for (int i = 0; i < made.Length; i++) made[i] = prev += mood.Warmth * (made[i] - prev);
            return made[(int)settle..];
        }
        // The first round, as it is made for a shorter video.
        var first = Made((int)round, i => i < 0 ? 0 : Moment(mood, i / (double)rate, i / (double)rate, double.NaN));
        // The start of each later round: the last chord of the round before still fades as the first one comes in.
        int change = (int)(0.6 * rate);
        var joint = Made(change, i => i < 0 ? Moment(mood, RoundSeconds + i / (double)rate, RoundSeconds + i / (double)rate, double.NaN)
            : Moment(mood, i / (double)rate, i / (double)rate, RoundSeconds + i / (double)rate));
        float[] close = Array.Empty<float>();
        if (ending)
        {
            // The home chord, with the chord before it fading as it was heard in its round.
            double turns = Math.Floor((home - span / 2) / RoundSeconds) * RoundSeconds, lasts = total / (double)rate - home;
            int before = ((int)Math.Round(home / span) - 1) % mood.Chords.Length;
            close = Made((int)(total - homeAt), i =>
            {
                double t = home - turns + i / (double)rate;
                if (i < 0) return Moment(mood, t, t, double.NaN);
                double within = i / (double)rate, come = Math.Min(1, within / 0.6), fall = Math.Cos(Math.Clamp(within / Math.Max(0.1, lasts), 0, 1) * Math.PI / 2);
                return (come * ChordSound(mood, 0, t) + (come < 1 ? (1 - come) * ChordSound(mood, before, t) : 0)) * fall * fall;
            });
        }
        float peak = Math.Max(1e-6f, Math.Max(Highest(first), Math.Max(Highest(joint), Highest(close))));
        short[] Loud(float[] made) => Array.ConvertAll(made, v => (short)(v / peak * 14000));
        short[] a = Loud(first), b = Loud(joint), c = Loud(close);
        return MusicFit.Played(k => k < 0 || k >= total ? 0 : k >= homeAt ? c[k - homeAt] : k < round ? a[k] : k % round is var at && at < change ? b[at] : a[at]);
    }

    private static float Highest(float[] made)
    {
        float most = 0;
        foreach (float v in made) most = Math.Max(most, Math.Abs(v));
        return most;
    }

    /// <summary>
    /// One moment of the music before its warmth: <paramref name="at"/> seconds into the piece, its waves as they are at
    /// <paramref name="t"/>. As the piece starts again, the chord that fades has its waves at <paramref name="last"/>.
    /// </summary>
    private static double Moment(Mood mood, double at, double t, double last)
    {
        int number = (int)(at / mood.ChordSeconds), chord = number % mood.Chords.Length;
        double within = at - number * mood.ChordSeconds, fadeIn = Math.Min(1, within / 0.6);
        double v = fadeIn * ChordSound(mood, chord, t);
        if (fadeIn < 1 && (number > 0 || !double.IsNaN(last)))
            v += (1 - fadeIn) * ChordSound(mood, (number + mood.Chords.Length - 1) % mood.Chords.Length, number > 0 ? t : last);
        return v + Notes(mood, chord, within, t);
    }

    /// <summary>What is played over a chord: its arpeggio, the soft beat and the quiet pulse.</summary>
    private static double Notes(Mood mood, int chord, double within, double t)
    {
        var notes = mood.Chords[chord];
        double v = 0;
        if (mood.Arpeggio > 0)
        {
            int step = (int)(within / mood.Arpeggio);
            double since = within - step * mood.Arpeggio;
            v += 0.16 * Math.Exp(-since * 7) * Math.Sin(2 * Math.PI * notes[ArpeggioOrder[step % 4]] * 2 * t);
        }
        if (mood.Beat > 0)
        {
            double since = within % mood.Beat;
            v += 0.45 * Math.Sin(2 * Math.PI * (50 * since + 2.0 * (1 - Math.Exp(-since * 30)))) * Math.Exp(-since * 14);
        }
        if (mood.Pulse > 0)
        {
            double since = within % mood.Pulse;
            v += 0.1 * Math.Min(1, since / 0.01) * Math.Exp(-since * 4) * Math.Sin(2 * Math.PI * notes[0] * t);
        }
        return v;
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