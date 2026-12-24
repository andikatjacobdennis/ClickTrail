using System.Numerics;

namespace ClickTrail.Core.Video;

/// <summary>
/// A second-order filter, the usual building block of an audio EQ (the well-known "audio EQ cookbook" formulas). It
/// keeps its own state, so one filter runs over one stretch of sound from its start to its end.
/// </summary>
public struct Biquad
{
    private readonly double _b0, _b1, _b2, _a1, _a2;
    private double _z1, _z2;

    /// <summary>A filter from its coefficients, already divided by a0.</summary>
    public Biquad(double b0, double b1, double b2, double a1, double a2)
    {
        _b0 = b0; _b1 = b1; _b2 = b2; _a1 = a1; _a2 = a2;
        _z1 = _z2 = 0;
    }

    public readonly (double B0, double B1, double B2, double A1, double A2) Coefficients => (_b0, _b1, _b2, _a1, _a2);

    private static Biquad Divided(double b0, double b1, double b2, double a0, double a1, double a2) =>
        new(b0 / a0, b1 / a0, b2 / a0, a1 / a0, a2 / a0);

    private static (double Cos, double Alpha) Angle(int rate, double hz, double q)
    {
        double w = 2 * Math.PI * Math.Clamp(hz, 1, rate * 0.49) / rate;
        return (Math.Cos(w), Math.Sin(w) / (2 * q));
    }

    /// <summary>Lets through what is above <paramref name="hz"/> and cuts what is below (12 dB an octave).</summary>
    public static Biquad HighPass(int rate, double hz, double q = 0.7071)
    {
        var (cos, alpha) = Angle(rate, hz, q);
        return Divided((1 + cos) / 2, -(1 + cos), (1 + cos) / 2, 1 + alpha, -2 * cos, 1 - alpha);
    }

    /// <summary>Lets through what is below <paramref name="hz"/> and cuts what is above (12 dB an octave).</summary>
    public static Biquad LowPass(int rate, double hz, double q = 0.7071)
    {
        var (cos, alpha) = Angle(rate, hz, q);
        return Divided((1 - cos) / 2, 1 - cos, (1 - cos) / 2, 1 + alpha, -2 * cos, 1 - alpha);
    }

    /// <summary>A band around <paramref name="hz"/>, its middle at full level.</summary>
    public static Biquad BandPass(int rate, double hz, double q)
    {
        var (cos, alpha) = Angle(rate, hz, q);
        return Divided(alpha, 0, -alpha, 1 + alpha, -2 * cos, 1 - alpha);
    }

    /// <summary>A bell: <paramref name="db"/> louder (or, below 0, softer) around <paramref name="hz"/>.</summary>
    public static Biquad Peak(int rate, double hz, double q, double db)
    {
        var (cos, alpha) = Angle(rate, hz, q);
        double a = Math.Pow(10, db / 40);
        return Divided(1 + alpha * a, -2 * cos, 1 - alpha * a, 1 + alpha / a, -2 * cos, 1 - alpha / a);
    }

    /// <summary>These coefficients, carrying on from the state of <paramref name="state"/>: a filter that sweeps moves without a click.</summary>
    public readonly Biquad KeepingStateOf(Biquad state) => this with { _z1 = state._z1, _z2 = state._z2 };

    public double Next(double x)
    {
        double y = _b0 * x + _z1;
        _z1 = _b1 * x - _a1 * y + _z2;
        _z2 = _b2 * x - _a2 * y;
        // In silence the state dies away into numbers so tiny the processor handles them many times more slowly
        // (measured: seven times slower over speech with silent gaps). Far below anything heard, they are made zero.
        if (Math.Abs(_z1) < 1e-30) _z1 = 0;
        if (Math.Abs(_z2) < 1e-30) _z2 = 0;
        return y;
    }

    /// <summary>How much louder, in dB, the filter makes a steady tone at <paramref name="hz"/>.</summary>
    public readonly double GainDb(int rate, double hz)
    {
        var z = Complex.FromPolarCoordinates(1, -2 * Math.PI * hz / rate);
        var h = (_b0 + _b1 * z + _b2 * z * z) / (1 + _a1 * z + _a2 * z * z);
        return 20 * Math.Log10(h.Magnitude);
    }
}

/// <summary>
/// Finishing for a voice. Each step is chosen in the composition and every one is off unless asked for: a gentle EQ, a
/// compressor, a de-esser, and, for your own recordings, fewer breaths and mouth clicks and a noise gate that fills the
/// pauses with the room's own quiet sound. Sound is in the 16-bit range, as floats, and is changed in place.
/// </summary>
public static class VoicePolish
{
    /// <summary>
    /// A gentle low cut (rumble, desk knocks and the boom of a close microphone, below 80 Hz) and a small lift of 3 dB
    /// around 3.5 kHz, where the consonants that make speech clear sit.
    /// </summary>
    public static void Eq(float[] samples, int rate)
    {
        var low = Biquad.HighPass(rate, 80);
        var presence = Biquad.Peak(rate, 3500, 0.9, 3);
        for (int i = 0; i < samples.Length; i++) samples[i] = (float)presence.Next(low.Next(samples[i]));
    }

    /// <summary>
    /// Evens the voice out: where it is louder than its usual level, it is turned down (3 : 1 above a point 6 dB under
    /// that level, with a soft knee), measured over 10 ms, quick to act (5 ms) and slow to let go (150 ms). The whole
    /// is then brought back to the level it had, so loud words no longer jump out and quiet ones are easier to hear.
    /// </summary>
    public static void Compress(float[] samples, int rate, double ratio = 3)
    {
        double level = SpeechLevel(samples, rate);
        if (level < 1) return;
        double threshold = 20 * Math.Log10(level) - 6, knee = 6, slope = 1 / ratio - 1;
        double below = Math.Pow(10, (threshold - knee / 2) / 10);       // the power under which nothing is turned down
        double window = 1 - Math.Exp(-1 / (0.01 * rate));
        double attack = 1 - Math.Exp(-1 / (0.005 * rate)), release = 1 - Math.Exp(-1 / (0.15 * rate));
        double power = 0, cut = 0, lastCut = 0, gain = 1;
        for (int i = 0; i < samples.Length; i++)
        {
            double x = samples[i];
            power += window * (x * x - power);
            if (power < 1e-20) power = 0;                              // see Biquad.Next: no tiny numbers in silence
            double target = 0;
            if (power > below)
            {
                double over = 10 * Math.Log10(power) - threshold;
                target = over < knee / 2 ? slope * (over + knee / 2) * (over + knee / 2) / (2 * knee) : slope * over;
            }
            cut += (target < cut ? attack : release) * (target - cut);
            if (cut > -1e-4) continue;
            // The gain changes slowly: worked out again only when the cut has moved by a hundredth of a dB.
            if (Math.Abs(cut - lastCut) > 0.01) { lastCut = cut; gain = Math.Pow(10, cut / 20); }
            samples[i] = (float)(x * gain);
        }
        double after = SpeechLevel(samples, rate);
        if (after < 1) return;
        double makeUp = Math.Min(4, level / after);
        for (int i = 0; i < samples.Length; i++) samples[i] = (float)(samples[i] * makeUp);
    }

    /// <summary>
    /// Softens sharp "s" and "sh" sounds: the sound above 5 kHz is turned down, by up to about 10 dB (a little more just
    /// above 5 kHz, where the two bands overlap), only while it is much louder than usual for this voice. Everything
    /// else passes exactly as it was.
    /// </summary>
    public static void DeEss(float[] samples, int rate)
    {
        if (rate < 16_000 || samples.Length == 0) return;
        double level = SpeechLevel(samples, rate);
        if (level < 1) return;
        var low = Lows(samples, rate);
        // The usual level of the high band while the voice speaks: its median over 10 ms frames with speech in them.
        int size = Math.Max(1, rate / 100);
        var usual = new List<double>();
        for (int from = 0; from + size <= samples.Length; from += size)
        {
            double all = 0, high = 0;
            for (int i = from; i < from + size; i++)
            {
                all += samples[i] * (double)samples[i];
                double h = samples[i] - low[i];
                high += h * h;
            }
            if (Math.Sqrt(all / size) > level * 0.1) usual.Add(Math.Sqrt(high / size));
        }
        if (usual.Count == 0) return;
        usual.Sort();
        double threshold = Math.Max(usual[usual.Count / 2] * 2.5, level * 0.18), floor = Math.Pow(10, -10 / 20.0);
        double attack = 1 - Math.Exp(-1 / (0.001 * rate)), release = 1 - Math.Exp(-1 / (0.06 * rate));
        double power = 0;
        for (int i = 0; i < samples.Length; i++)
        {
            double high = samples[i] - low[i], p = high * high;
            power += (p > power ? attack : release) * (p - power);
            if (power < 1e-20) power = 0;
            double envelope = Math.Sqrt(power);
            if (envelope <= threshold) continue;
            double gain = Math.Max(floor, Math.Pow(threshold / envelope, 0.75));   // 4 : 1 over the threshold
            samples[i] = (float)(low[i] + high * gain);
        }
    }

    /// <summary>The sound under 5 kHz (two low-pass stages, 24 dB an octave).</summary>
    private static float[] Lows(float[] samples, int rate)
    {
        var a = Biquad.LowPass(rate, 5000);
        var b = Biquad.LowPass(rate, 5000);
        var low = new float[samples.Length];
        for (int i = 0; i < samples.Length; i++) low[i] = (float)b.Next(a.Next(samples[i]));
        return low;
    }

    /// <summary>
    /// For your own recordings: mouth clicks in the quiet parts are smoothed away, and breaths between phrases are
    /// turned down by 12 dB. Speech is left as it was.
    /// </summary>
    public static void QuietBreaths(float[] samples, int rate)
    {
        RemoveClicks(samples, rate);
        LowerBreaths(samples, rate);
    }

    /// <summary>
    /// Mouth clicks: a sharp spike, a few samples wide, far sharper than the sound around it, where the voice is quiet.
    /// Each is replaced by a straight line between the samples either side. Plosives such as "t" and "k", which come
    /// inside words, are left alone.
    /// </summary>
    internal static int RemoveClicks(float[] samples, int rate)
    {
        int n = samples.Length;
        if (n < 8) return 0;
        double level = SpeechLevel(samples, rate);
        if (level < 1) return 0;
        // How sharp the sound is at each sample: how far it is from the middle of its neighbours.
        var sharp = new float[n];
        for (int i = 1; i < n - 1; i++) sharp[i] = Math.Abs(samples[i] - 0.5f * (samples[i - 1] + samples[i + 1]));
        int frame = Math.Max(4, rate / 500);                       // 2 ms
        int frames = n / frame;
        var usual = new float[frames];
        for (int f = 0; f < frames; f++)
        {
            double sum = 0;
            for (int i = f * frame; i < (f + 1) * frame; i++) sum += sharp[i];
            usual[f] = (float)(sum / frame);
        }
        var loudness = FrameLevels(samples, rate, 0.02);
        int loudSize = Math.Max(1, (int)(rate * 0.02));
        int half = Math.Max(1, rate / 6000), widest = Math.Max(3, rate * 3 / 1000), repaired = 0;
        // The usual sharpness around each 2 ms frame: the median of the frames within 20 ms either side.
        var typicalNear = new float[frames];
        var nearby = new float[20];
        for (int f = 0; f < frames; f++)
        {
            int count = 0;
            for (int g = Math.Max(0, f - 10); g < Math.Min(frames, f + 10); g++) if (g != f) nearby[count++] = usual[g];
            if (count == 0) { typicalNear[f] = float.MaxValue; continue; }
            Array.Sort(nearby, 0, count);
            typicalNear[f] = nearby[count / 2];
        }
        for (int i = 2; i < n - 2; i++)
        {
            if (sharp[i] < 200) continue;
            int f = i / frame;
            if (f >= frames) break;
            double typical = typicalNear[f];
            if (sharp[i] < Math.Max(200, typical * 10)) continue;
            if (loudness[Math.Min(loudness.Length - 1, i / loudSize)] > level * 0.1) continue;   // inside speech
            int from = Math.Max(1, i - half), to = Math.Min(n - 2, i + half);
            while (to + 1 < n - 1 && to - from < widest && sharp[to + 1] >= Math.Max(200, typical * 10)) to++;
            if (to - from > widest) { i = to; continue; }
            float a = samples[from - 1], b = samples[to + 1];
            for (int k = from; k <= to; k++) samples[k] = a + (b - a) * (k - from + 1) / (to - from + 2);
            for (int k = Math.Max(1, from - 1); k <= Math.Min(n - 2, to + 1); k++)
                sharp[k] = Math.Abs(samples[k] - 0.5f * (samples[k - 1] + samples[k + 1]));
            repaired++;
            i = to + 1;
        }
        return repaired;
    }

    /// <summary>
    /// Breaths: 150 ms to a second of soft, airy sound (well under the speech, above the room's background, and noisy
    /// rather than voiced) between phrases. Each is turned down by 12 dB, eased in and out over 15 ms.
    /// </summary>
    internal static int LowerBreaths(float[] samples, int rate)
    {
        double level = SpeechLevel(samples, rate);
        if (level < 1) return 0;
        int size = Math.Max(1, rate / 100);                        // 10 ms frames
        var levels = FrameLevels(samples, rate, 0.01);
        double floor = Percentile(levels, 0.1);
        var airy = new bool[levels.Length];
        for (int f = 0; f < levels.Length; f++)
        {
            if (levels[f] > level * 0.1 || levels[f] < Math.Max(floor * 2, level * 0.003)) continue;
            int crossings = 0, from = f * size, to = Math.Min(samples.Length, from + size);
            for (int i = from + 1; i < to; i++) if ((samples[i] >= 0) != (samples[i - 1] >= 0)) crossings++;
            // Breath is noise spread over the whole range: well over a thousand sign changes a second, where voiced sound has a few hundred.
            airy[f] = crossings * (double)rate / Math.Max(1, to - from) > 2000;
        }
        int lowered = 0, ease = Math.Max(1, (int)(rate * 0.015));
        double down = Math.Pow(10, -12 / 20.0);
        for (int f = 0; f < airy.Length;)
        {
            if (!airy[f]) { f++; continue; }
            int end = f;
            while (end < airy.Length && airy[end]) end++;
            double seconds = (end - f) * size / (double)rate;
            if (seconds is >= 0.15 and <= 1.0)
            {
                int from = f * size, to = Math.Min(samples.Length, end * size);
                for (int i = from; i < to; i++)
                {
                    double edge = Math.Min(1, Math.Min((i - from) / (double)ease, (to - 1 - i) / (double)ease));
                    samples[i] = (float)(samples[i] * (1 - (1 - down) * Math.Clamp(edge, 0, 1)));
                }
                lowered++;
            }
            f = end;
        }
        return lowered;
    }

    /// <summary>
    /// For your own recordings: between phrases the background (hum, hiss, a distant noise) is turned down by 18 dB,
    /// and a little of the room's own quiet sound, taken from the quietest half second of the recording, fills the
    /// gaps, so the pauses sound calm rather than dead. The gate opens 20 ms before the voice and stays open 160 ms
    /// after it, so no word is clipped.
    /// </summary>
    public static void Gate(float[] samples, int rate)
    {
        int size = Math.Max(1, rate / 50);                         // 20 ms frames: steady enough for a low hum
        var levels = FrameLevels(samples, rate, 0.02);
        if (levels.Length < 30) return;
        double level = SpeechLevel(samples, rate), floor = Percentile(levels, 0.1);
        if (level < 1 || level < floor * 4) return;                // no clear speech over the background
        double threshold = Math.Max(floor * 2.5, level * 0.03);
        // Open frames, held open 160 ms after the voice and opened 20 ms before it.
        var open = new bool[levels.Length];
        int hold = 8, lastLoud = -1000;
        for (int f = 0; f < levels.Length; f++)
        {
            if (levels[f] > threshold) lastLoud = f;
            open[f] = f - lastLoud <= hold;
        }
        for (int f = 0; f + 1 < levels.Length; f++) if (levels[f + 1] > threshold) open[f] = true;
        // The room's own sound: the quietest half second, played back and forth so it never jumps.
        int span = Math.Min(25, levels.Length), best = 0;
        double sum = 0, least = double.MaxValue;
        for (int f = 0; f < levels.Length; f++)
        {
            sum += levels[f];
            if (f >= span) sum -= levels[f - span];
            if (f >= span - 1 && sum < least) { least = sum; best = f - span + 1; }
        }
        var room = samples.AsSpan(best * size, Math.Min(span * size, samples.Length - best * size)).ToArray();
        const double closed = 0.125;                               // −18 dB
        double attack = 1 - Math.Exp(-1 / (0.003 * rate)), release = 1 - Math.Exp(-1 / (0.12 * rate));
        double gain = open[0] ? 1 : closed;
        int period = Math.Max(1, 2 * room.Length - 2);
        for (int i = 0; i < samples.Length; i++)
        {
            double target = open[Math.Min(open.Length - 1, i / size)] ? 1 : closed;
            gain += (target > gain ? attack : release) * (target - gain);
            int p = i % period, at = p < room.Length ? p : period - p;
            double fill = (1 - gain) / (1 - closed) * 0.3;
            samples[i] = (float)(samples[i] * gain + room[Math.Min(room.Length - 1, at)] * fill);
        }
    }

    /// <summary>The level of the speech: the RMS of the louder half of the 20 ms frames above near-silence; 0 for silence.</summary>
    internal static double SpeechLevel(float[] samples, int rate)
    {
        var levels = FrameLevels(samples, rate, 0.02).Where(l => l > 30).ToArray();
        if (levels.Length == 0) return 0;
        Array.Sort(levels);
        double sum = 0;
        int count = 0;
        for (int i = levels.Length / 2; i < levels.Length; i++) { sum += levels[i] * (double)levels[i]; count++; }
        return Math.Sqrt(sum / count);
    }

    /// <summary>The RMS of each frame of <paramref name="seconds"/>.</summary>
    internal static float[] FrameLevels(float[] samples, int rate, double seconds)
    {
        int size = Math.Max(1, (int)(rate * seconds));
        var levels = new float[(samples.Length + size - 1) / size];
        for (int f = 0; f < levels.Length; f++)
        {
            int from = f * size, to = Math.Min(samples.Length, from + size);
            double sum = 0;
            for (int i = from; i < to; i++) sum += samples[i] * (double)samples[i];
            levels[f] = (float)Math.Sqrt(sum / Math.Max(1, to - from));
        }
        return levels;
    }

    private static double Percentile(float[] values, double share)
    {
        if (values.Length == 0) return 0;
        var sorted = (float[])values.Clone();
        Array.Sort(sorted);
        return sorted[Math.Clamp((int)(share * sorted.Length), 0, sorted.Length - 1)];
    }
}

/// <summary>
/// The true peak: the highest level a sound reaches, between its samples too, found by looking at it four times as
/// finely (as the loudness standard used by broadcasters and video sites describes). A sound whose samples stay under
/// full scale can still go over it between them, and then distorts once it is encoded.
/// </summary>
public static class TruePeak
{
    private const int Taps = 16;
    /// <summary>Filters that give the sound a quarter, a half and three quarters of the way to the next sample.</summary>
    private static readonly double[][] Phases = Build();

    private static double[][] Build()
    {
        var phases = new double[3][];
        for (int p = 0; p < 3; p++)
        {
            double fraction = (p + 1) / 4.0, sum = 0;
            var taps = new double[Taps];
            for (int t = 0; t < Taps; t++)
            {
                double x = t - (Taps / 2 - 1) - fraction, u = x / (Taps / 2 + 0.5);
                double sinc = Math.Abs(x) < 1e-12 ? 1 : Math.Sin(Math.PI * x) / (Math.PI * x);
                double window = 0.42 + 0.5 * Math.Cos(Math.PI * u) + 0.08 * Math.Cos(2 * Math.PI * u);
                sum += taps[t] = sinc * window;
            }
            for (int t = 0; t < Taps; t++) taps[t] /= sum;
            phases[p] = taps;
        }
        return phases;
    }

    /// <summary>
    /// The true peak (on the 16-bit scale: 32768 is full scale) of frames [<paramref name="from"/>, <paramref name="to"/>)
    /// of sound with <paramref name="channels"/> channels (interleaved), over all channels.
    /// </summary>
    public static double Measure<T>(ReadOnlySpan<T> samples, int channels = 1, int from = 0, int to = -1) where T : struct, INumber<T>
    {
        int frames = samples.Length / channels;
        if (to < 0 || to > frames) to = frames;
        double peak = 0;
        for (int c = 0; c < channels; c++)
            for (int i = from; i < to; i++) peak = Math.Max(peak, Math.Abs(double.CreateTruncating(samples[i * channels + c])));
        if (peak == 0) return 0;
        // Between two samples the sound only rises a few dB over them, and only where it turns: look closely only at
        // pairs near the top that are not plainly on the way up or down.
        double near = peak / 2.2, top = peak;
        static double At(ReadOnlySpan<T> samples, int channels, int frames, int i, int c) => i < 0 || i >= frames ? 0 : Math.Abs(double.CreateTruncating(samples[i * channels + c]));
        for (int c = 0; c < channels; c++)
            for (int i = from; i < to - 1; i++)
            {
                double a = At(samples, channels, frames, i, c), b = At(samples, channels, frames, i + 1, c);
                if (Math.Max(a, b) < near || Steady(At(samples, channels, frames, i - 1, c), a, b, At(samples, channels, frames, i + 2, c))) continue;
                top = Math.Max(top, Between(samples, channels, c, i, frames));
            }
        return top;
    }

    /// <summary>
    /// True when the sound plainly keeps rising (or falling) through four samples, so it does not peak between the
    /// middle two. Samples within a thousandth of each other are not taken as rising or falling.
    /// </summary>
    private static bool Steady(double p, double a, double b, double q) =>
        p < a * 0.999 && a < b * 0.999 && b < q * 0.999 || p * 0.999 > a && a * 0.999 > b && b * 0.999 > q;

    /// <summary>The highest of the three in-between values after frame <paramref name="i"/> of one channel.</summary>
    private static double Between<T>(ReadOnlySpan<T> samples, int channels, int channel, int i, int frames) where T : struct, INumber<T>
    {
        int first = i - (Taps / 2 - 1);
        // The samples the filters look at, read once (zero beyond either end).
        Span<double> near = stackalloc double[Taps];
        for (int t = 0; t < Taps; t++)
        {
            int k = first + t;
            near[t] = k >= 0 && k < frames ? double.CreateTruncating(samples[k * channels + channel]) : 0;
        }
        double top = 0;
        foreach (var taps in Phases)
        {
            double v = 0;
            for (int t = 0; t < Taps; t++) v += taps[t] * near[t];
            top = Math.Max(top, Math.Abs(v));
        }
        return top;
    }

    /// <summary>
    /// The most the sound can rise between samples over the highest sample the filters look at: no stretch whose
    /// samples, and their neighbours, are all under <c>best / MostBetween</c> can hold a peak over <c>best</c>.
    /// </summary>
    public static readonly double MostBetween = Phases.Max(taps => taps.Sum(Math.Abs));

    /// <summary>
    /// The true peaks of stretches of one sound, worked out only as far as needed: each 100 ms is measured exactly
    /// only when its samples could still hold a higher peak than the stretch's highest found so far.
    /// </summary>
    public sealed class Finder<T> where T : struct, INumber<T>
    {
        private readonly ReadOnlyMemory<T> _samples;
        private readonly int _channels, _frames, _size;
        private readonly double[] _top, _exact;

        public Finder(ReadOnlyMemory<T> sound, int rate, int channels = 1)
        {
            _samples = sound;
            var samples = sound.Span;
            _channels = channels;
            _frames = samples.Length / channels;
            _size = Math.Max(1, rate / 10);
            int count = (_frames + _size - 1) / _size;
            _top = new double[count];
            _exact = new double[count];
            Array.Fill(_exact, double.NaN);
            for (int i = 0; i < _frames; i++)
                for (int c = 0; c < channels; c++)
                {
                    double a = Math.Abs(double.CreateTruncating(samples[i * channels + c]));
                    if (a > _top[i / _size]) _top[i / _size] = a;
                }
        }

        /// <summary>The true peak of the stretch from <paramref name="start"/> to <paramref name="end"/> seconds (to the tenth of a second).</summary>
        public double Peak(double start, double end)
        {
            int from = (int)Math.Clamp(Math.Floor(start * 10), 0, _top.Length), to = (int)Math.Clamp(Math.Ceiling(end * 10), from, _top.Length);
            double Bound(int s) => MostBetween * Math.Max(_top[s], Math.Max(s > 0 ? _top[s - 1] : 0, s + 1 < _top.Length ? _top[s + 1] : 0));
            double best = 0;
            foreach (int s in Enumerable.Range(from, to - from).OrderByDescending(s => _top[s]))
            {
                if (Bound(s) <= best) continue;
                if (double.IsNaN(_exact[s])) _exact[s] = Measure(_samples.Span, _channels, s * _size, Math.Min(_frames, (s + 1) * _size + 1));
                best = Math.Max(best, _exact[s]);
            }
            return best;
        }
    }

    public static double Decibels(double peak) => peak <= 0 ? double.NegativeInfinity : 20 * Math.Log10(peak / 32768);

    /// <summary>
    /// Keeps the true peak at or under <paramref name="ceilingDb"/> dBTP: just before a peak that would go over, the
    /// level dips smoothly (within 5 ms) and comes back over about 80 ms, so nothing is clipped and nothing pumps.
    /// Channels share one gain, so a sound stays where it was placed. Returns how many peaks were held down.
    /// </summary>
    public static int Limit(Span<float> samples, int rate, int channels = 1, double ceilingDb = -1)
    {
        int frames = samples.Length / channels;
        double ceiling = 32768 * Math.Pow(10, (ceilingDb - 0.1) / 20);
        // Where the sound would go over, and how far each such frame has to come down.
        var over = new List<(int Frame, double Need)>();
        for (int i = 0; i < frames; i++)
        {
            double highest = 0;
            for (int c = 0; c < channels; c++)
            {
                double a = Math.Abs(samples[i * channels + c]);
                highest = Math.Max(highest, a);
                if (i + 1 >= frames) continue;
                double b = Math.Abs(samples[(i + 1) * channels + c]);
                // As in Measure: only pairs near the top that are not plainly on the way up or down.
                if (Math.Max(a, b) < ceiling / 2.2) continue;
                double p = i > 0 ? Math.Abs(samples[(i - 1) * channels + c]) : 0, q = i + 2 < frames ? Math.Abs(samples[(i + 2) * channels + c]) : 0;
                if (!Steady(p, a, b, q)) highest = Math.Max(highest, Between<float>(samples, channels, c, i, frames));
            }
            if (highest > ceiling) over.Add((i, ceiling / highest));
        }
        if (over.Count == 0) return 0;
        int ahead = Math.Max(1, (int)(rate * 0.005)), after = rate;
        double back = 1 - Math.Exp(-1 / (0.08 * rate));
        int held = 0;
        for (int start = 0; start < over.Count;)
        {
            // Peaks close enough to share one dip are handled together.
            int end = start;
            while (end + 1 < over.Count && over[end + 1].Frame - ahead <= over[end].Frame + after) end++;
            int from = Math.Max(0, over[start].Frame - ahead), to = Math.Min(frames, over[end].Frame + after);
            var gain = new double[to - from];
            Array.Fill(gain, 1.0);
            for (int k = start; k <= end; k++) gain[over[k].Frame - from] = Math.Min(gain[over[k].Frame - from], over[k].Need);
            // Down in a straight line within the 5 ms before each peak...
            for (int i = gain.Length - 2; i >= 0; i--) gain[i] = Math.Min(gain[i], gain[i + 1] + 1.0 / ahead);
            // ...and back up gently after it.
            double g = 1;
            for (int i = 0; i < gain.Length; i++)
            {
                g = Math.Min(gain[i], g + (1 - g) * back);
                for (int c = 0; c < channels; c++) samples[(from + i) * channels + c] = (float)(samples[(from + i) * channels + c] * g);
            }
            held += end - start + 1;
            start = end + 1;
        }
        return held;
    }
}

/// <summary>
/// Loudness as broadcasters and video sites measure it (ITU-R BS.1770): the sound weighted as the ear hears it, in
/// 400 ms blocks, with the quiet blocks gated out, in LUFS. Mono sound is measured as one channel.
/// </summary>
public static class LoudnessMeter
{
    /// <summary>The standard's two-stage weighting filter for a sample rate (at 48 kHz, the standard's own table).</summary>
    public static (Biquad Shelf, Biquad HighPass) Weighting(int rate)
    {
        double f0 = 1681.974450955533, g = 3.999843853973347, q = 0.7071752369554196;
        double k = Math.Tan(Math.PI * f0 / rate), vh = Math.Pow(10, g / 20), vb = Math.Pow(vh, 0.4996667741545416);
        double a0 = 1 + k / q + k * k;
        var shelf = new Biquad((vh + vb * k / q + k * k) / a0, 2 * (k * k - vh) / a0, (vh - vb * k / q + k * k) / a0, 2 * (k * k - 1) / a0, (1 - k / q + k * k) / a0);
        f0 = 38.13547087602444;
        q = 0.5003270373238773;
        k = Math.Tan(Math.PI * f0 / rate);
        double d = 1 + k / q + k * k;
        var high = new Biquad(1, -2, 1, 2 * (k * k - 1) / d, (1 - k / q + k * k) / d);
        return (shelf, high);
    }

    /// <summary>The weighted mean square of each 100 ms of the sound, summed over its channels (full scale = 1).</summary>
    public static double[] Segments<T>(ReadOnlySpan<T> samples, int rate, int channels = 1) where T : struct, INumber<T>
    {
        int frames = samples.Length / channels, size = rate / 10;
        var segments = new double[frames / size];
        for (int c = 0; c < channels; c++)
        {
            var (shelf, high) = Weighting(rate);
            for (int s = 0; s < segments.Length; s++)
            {
                double sum = 0;
                for (int i = s * size; i < (s + 1) * size; i++)
                {
                    double y = high.Next(shelf.Next(double.CreateTruncating(samples[i * channels + c]) / 32768));
                    sum += y * y;
                }
                segments[s] += sum / size;
            }
        }
        return segments;
    }

    /// <summary>
    /// The integrated loudness, in LUFS, of 100 ms segments [<paramref name="from"/>, <paramref name="to"/>): 400 ms
    /// blocks overlapping by three quarters, gated at −70 LUFS and then at 10 LU under the level of what is left.
    /// Null when it is shorter than one block or all near-silence.
    /// </summary>
    public static double? Integrated(double[] segments, int from = 0, int to = -1)
    {
        if (to < 0 || to > segments.Length) to = segments.Length;
        var blocks = new List<double>();
        for (int j = from; j + 4 <= to; j++) blocks.Add((segments[j] + segments[j + 1] + segments[j + 2] + segments[j + 3]) / 4);
        static double Lufs(double z) => -0.691 + 10 * Math.Log10(z);
        var heard = blocks.Where(z => z > 0 && Lufs(z) > -70).ToList();
        if (heard.Count == 0) return null;
        double relative = Lufs(heard.Average()) - 10;
        var kept = heard.Where(z => Lufs(z) > relative).ToList();
        return kept.Count == 0 ? null : Lufs(kept.Average());
    }

    public static double? Integrated<T>(ReadOnlySpan<T> samples, int rate, int channels = 1) where T : struct, INumber<T> =>
        Integrated(Segments(samples, rate, channels));

    /// <summary>
    /// A short report on a finished sound track: the whole video's loudness and true peak, then each chapter's, with a
    /// note where a chapter is much quieter or louder than the rest, or where a peak is high enough to distort once a
    /// video site encodes it again.
    /// </summary>
    public static string Report(SoundSamples sound, int rate, int channels, IReadOnlyList<(double Start, double End, string Label)> sections, string? title,
        CancellationToken ct = default)
    {
        var segments = Segments(sound.Span, rate, channels);
        ct.ThrowIfCancellationRequested();
        var sb = new System.Text.StringBuilder();
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        sb.Append("Loudness").Append(title is { Length: > 0 } ? ": " + title : "").Append('\n')
          .Append("Loudness in LUFS (as video sites measure it) and the true peak in dBTP, ")
          .Append(channels == 2 ? "stereo" : "measured as one channel (mono)").Append(".\n")
          .Append("Video sites play speech at about -14 LUFS; a true peak over -1 dBTP may distort once a site encodes the video again.\n\n");
        string Level(double? lufs) => lufs is { } l ? l.ToString("0.0", inv) + " LUFS" : "silent";
        string Peak(double peak) => peak <= 0 ? "" : "peak " + TruePeak.Decibels(peak).ToString("0.0", inv) + " dBTP";
        double? whole = Integrated(segments);
        var peaks = new TruePeak.Finder<short>(sound.Memory, rate, channels);
        double PeakOf(double start, double end) => peaks.Peak(start, end);
        double wholePeak = PeakOf(0, sound.Length / (double)channels / rate + 1);
        var rows = new List<(string Name, string Level, string Peak, string Note)> { ("Whole video", Level(whole), Peak(wholePeak), Note(null, wholePeak)) };
        foreach (var (start, end, label) in sections)
        {
            ct.ThrowIfCancellationRequested();
            int from = (int)Math.Floor(start * 10), to = (int)Math.Ceiling(end * 10);
            double? lufs = Integrated(segments, from, to);
            double peak = PeakOf(start, end);
            var time = TimeSpan.FromSeconds(Math.Floor(start));
            string at = time.TotalHours >= 1 ? time.ToString(@"h\:mm\:ss", inv) : time.ToString(@"m\:ss", inv);
            rows.Add((at + "  " + label, Level(lufs), Peak(peak), Note(lufs, peak)));
        }
        string Note(double? lufs, double peak)
        {
            var notes = new List<string>();
            if (lufs is { } l && whole is { } w && Math.Abs(l - w) >= 3)
                notes.Add((l < w ? "quieter" : "louder") + " than the rest by " + Math.Abs(l - w).ToString("0.0", inv) + " LU");
            if (TruePeak.Decibels(peak) > -1) notes.Add("a peak this high may distort");
            return string.Join("; ", notes);
        }
        int width = Math.Min(60, rows.Max(r => r.Name.Length));
        foreach (var (name, level, peak, note) in rows)
        {
            string shown = name.Length > width ? name[..(width - 1)] + "…" : name;
            sb.Append(shown.PadRight(width + 2)).Append(level.PadLeft(12)).Append("   ").Append(peak.PadRight(16));
            if (note.Length > 0) sb.Append("  ").Append(note);
            sb.Append('\n');
        }
        return sb.ToString();
    }
}

/// <summary>Sound effects made on this computer, by name: nothing to download and nothing to license.</summary>
public static class SoundEffects
{
    public static readonly string[] Names = { "click", "pop", "whoosh", "swish", "riser", "hit", "ding", "chime", "tick", "tock", "step", "jump", "land", "pickup", "hurt", "build", "chalk", "scratch", "marker", "glitch", "page" };

    /// <summary>The effect at its normal level (well under the voice), or null for a name not in <see cref="Names"/>.</summary>
    public static float[]? Make(string name, int rate) => name.ToLowerInvariant() switch
    {
        "click" => SoundTrack.Click(),
        "pop" => CompositionSound.Pop(rate),
        "whoosh" => CompositionSound.Whoosh(rate),
        "swish" => Swish(rate),
        "riser" => Riser(rate),
        "hit" => Hit(rate),
        "ding" => Ding(rate),
        "chime" => CompositionSound.Chime(rate),
        "tick" => CompositionSound.Tick(rate, true),
        "tock" => CompositionSound.Tick(rate, false),
        "step" => Step(rate),
        "jump" => Jump(rate),
        "land" => Land(rate),
        "pickup" => Pickup(rate),
        "hurt" => Hurt(rate),
        "build" => Build(rate),
        "chalk" => HandSounds.Tap(rate),
        "scratch" => HandSounds.Scratch(rate),
        "marker" => HandSounds.Marker(rate),
        "glitch" => Glitch(rate, 0.3, 1),
        "page" => Page(rate, 0.8),
        _ => null,
    };

    /// <summary>
    /// A fault in a signal: short pieces of buzz and of rough noise, one after another with gaps, as long as the burst that is
    /// seen. The same seed is the same sound.
    /// </summary>
    public static float[] Glitch(int rate, double seconds, int seed)
    {
        int n = Math.Max(rate / 50, (int)(rate * Math.Clamp(seconds, 0.05, 3)));
        var samples = new float[n];
        var random = new Random(seed * 31 + 71);
        var low = Biquad.LowPass(rate, 5200);
        var high = Biquad.HighPass(rate, 140);
        for (int at = 0; at < n;)
        {
            int piece = Math.Min(n - at, (int)(rate * (0.012 + 0.034 * random.NextDouble()))), what = random.Next(5);
            double pitch = 90 * Math.Pow(2, random.Next(9) / 2.0), loud = 0.55 + 0.45 * random.NextDouble(), held = 0;
            int hold = Math.Max(1, (int)(rate / (900 + 5200 * random.NextDouble())));
            for (int k = 0; k < piece; k++)
            {
                // A buzz, rough noise that holds each value for a moment, or nothing for as long.
                if (k % hold == 0) held = random.NextDouble() * 2 - 1;
                double v = what switch { 0 or 1 => (k * pitch / rate) % 1 < 0.5 ? 0.6 : -0.6, 2 or 3 => held, _ => 0 };
                double ends = Math.Min(1, Math.Min(k, piece - 1 - k) / (rate * 0.0012));
                samples[at + k] = (float)(v * loud * ends);
            }
            at += piece;
        }
        for (int k = 0; k < n; k++) samples[k] = (float)(high.Next(low.Next(samples[k])) * 3600 * Math.Min(1, Math.Min(k / (rate * 0.002), (n - 1 - k) / (rate * 0.012))));
        return samples;
    }

    /// <summary>A page that is turned: paper rustles as it lifts, and falls softly on the other side, over the time given.</summary>
    public static float[] Page(int rate, double seconds)
    {
        seconds = Math.Clamp(seconds, 0.3, 3);
        int n = (int)(rate * seconds);
        var samples = new float[n];
        var random = new Random(83);
        var band = Biquad.BandPass(rate, 3400, 0.8);
        var body = Biquad.BandPass(rate, 900, 0.9);
        double crackle = 0, flutter = 0;
        for (int k = 0; k < n; k++)
        {
            double t = k / (double)rate, u = t / seconds;
            // It rustles most as it lifts, less as it goes over, and once more as it lies down.
            double lift = Math.Exp(-Math.Pow((u - 0.2) / 0.13, 2)), over = 0.4 * Math.Exp(-Math.Pow((u - 0.5) / 0.2, 2)), lies = 0.75 * Math.Exp(-Math.Pow((u - 0.82) / 0.06, 2));
            if (random.NextDouble() < 260.0 / rate) crackle = 0.6 + random.NextDouble();
            crackle *= Math.Exp(-90.0 / rate * 6);
            flutter += (random.NextDouble() - flutter) * (1 - Math.Exp(-2 * Math.PI * 45 / rate));
            double noise = random.NextDouble() * 2 - 1;
            double ends = Math.Min(1, Math.Min(k / (rate * 0.01), (n - 1 - k) / (rate * 0.03)));
            samples[k] = (float)((band.Next(noise) * (0.35 + 1.1 * crackle + 0.5 * flutter) + 0.8 * body.Next(noise) * lies) * (lift + over + lies) * ends * 3600);
        }
        return samples;
    }

    /// <summary>A soft footstep: a short muffled tap, gone in 60 ms.</summary>
    public static float[] Step(int rate)
    {
        int n = (int)(rate * 0.06);
        var samples = new float[n];
        var random = new Random(61);
        var low = Biquad.LowPass(rate, 1200);
        for (int k = 0; k < n; k++)
        {
            double t = k / (double)rate;
            double envelope = Math.Min(1, t / 0.002) * Math.Exp(-t * 70) * Math.Min(1, (n - k) / (rate * 0.005));
            samples[k] = (float)((low.Next(random.NextDouble() * 2 - 1) * 1.4 + Math.Sin(2 * Math.PI * 140 * t) * 0.5) * envelope * 2400);
        }
        return samples;
    }

    /// <summary>A jump: a quick, bright tone that slides up, over a fifth of a second.</summary>
    public static float[] Jump(int rate)
    {
        int n = (int)(rate * 0.2);
        var samples = new float[n];
        double phase = 0;
        for (int k = 0; k < n; k++)
        {
            double t = k / (double)rate, u = t / 0.2;
            phase += 2 * Math.PI * (320 + 560 * Math.Sqrt(u)) / rate;
            // A tone with a little of its third harmonic: bright, like a small game console, but not harsh.
            double tone = Math.Sin(phase) + 0.22 * Math.Sin(3 * phase);
            double envelope = Math.Min(1, t / 0.004) * (1 - u) * Math.Min(1, (n - k) / (rate * 0.01));
            samples[k] = (float)(tone * envelope * 2600);
        }
        return samples;
    }

    /// <summary>A landing: a low, soft thud, gone in a tenth of a second.</summary>
    public static float[] Land(int rate)
    {
        int n = (int)(rate * 0.12);
        var samples = new float[n];
        var random = new Random(67);
        var low = Biquad.LowPass(rate, 600);
        double phase = 0;
        for (int k = 0; k < n; k++)
        {
            double t = k / (double)rate;
            phase += 2 * Math.PI * (90 + 60 * Math.Exp(-t * 40)) / rate;
            double envelope = Math.Min(1, t / 0.002) * Math.Exp(-t * 32) * Math.Min(1, (n - k) / (rate * 0.01));
            samples[k] = (float)((Math.Sin(phase) * 0.8 + low.Next(random.NextDouble() * 2 - 1)) * envelope * 3200);
        }
        return samples;
    }

    /// <summary>A pickup: two quick rising notes, bell-like, about a quarter of a second in all.</summary>
    public static float[] Pickup(int rate)
    {
        int n = (int)(rate * 0.32);
        var samples = new float[n];
        foreach (var (pitch, delay) in new[] { (987.8, 0.0), (1318.5, 0.07) })
            for (int k = (int)(delay * rate); k < n; k++)
            {
                double t = k / (double)rate - delay;
                double envelope = Math.Min(1, t / 0.003) * Math.Exp(-t * 14) * Math.Min(1, (n - k) / (rate * 0.01));
                samples[k] += (float)((Math.Sin(2 * Math.PI * pitch * t) + 0.3 * Math.Sin(2 * Math.PI * pitch * 2 * t)) * envelope * 2400);
            }
        return samples;
    }

    /// <summary>A hurt: a buzzing tone that falls in pitch over a third of a second.</summary>
    public static float[] Hurt(int rate)
    {
        int n = (int)(rate * 0.32);
        var samples = new float[n];
        double phase = 0;
        var low = Biquad.LowPass(rate, 2000);
        for (int k = 0; k < n; k++)
        {
            double t = k / (double)rate, u = t / 0.32;
            phase += 2 * Math.PI * (420 * Math.Pow(0.3, u)) / rate;
            // A soft sawtooth (its first few harmonics), smoothed.
            double saw = Math.Sin(phase) + Math.Sin(2 * phase) / 2 + Math.Sin(3 * phase) / 3 + Math.Sin(4 * phase) / 4;
            double envelope = Math.Min(1, t / 0.004) * (1 - u * 0.7) * Math.Min(1, (n - k) / (rate * 0.015));
            samples[k] = (float)(low.Next(saw) * envelope * 2600);
        }
        return samples;
    }

    /// <summary>
    /// Something being built: a low rumble of earth for a little over a second, with three soft knocks in it, as a
    /// building rises out of the ground.
    /// </summary>
    public static float[] Build(int rate)
    {
        const double length = 1.25;
        int n = (int)(rate * length);
        var samples = new float[n];
        var random = new Random(71);
        var low = Biquad.LowPass(rate, 220);
        var knock = Biquad.LowPass(rate, 1400);
        double[] knocks = { 0.12, 0.45, 0.8 };
        for (int k = 0; k < n; k++)
        {
            double t = k / (double)rate, u = t / length;
            double rumble = low.Next(random.NextDouble() * 2 - 1) * Math.Min(1, t / 0.08) * (1 - u) * (1 - u) * 5.5;
            double taps = 0;
            foreach (var at in knocks)
                if (t >= at)
                {
                    double s = t - at;
                    taps += Math.Sin(2 * Math.PI * 170 * s) * Math.Exp(-s * 45) * Math.Min(1, s / 0.0015);
                }
            double edge = Math.Min(1, (n - k) / (rate * 0.02));
            samples[k] = (float)((rumble + knock.Next(taps) * 0.9) * edge * 3000);
        }
        return samples;
    }

    /// <summary>A short, quick swish (a quarter of a second): airy noise sweeping up, for a fast cut or a list item flying in.</summary>
    public static float[] Swish(int rate)
    {
        int n = (int)(rate * 0.25);
        var samples = new float[n];
        var random = new Random(31);
        var band = Biquad.BandPass(rate, 1500, 1.2);
        for (int k = 0; k < n; k++)
        {
            double t = k / (double)rate, u = t / 0.25;
            if (k % 32 == 0) band = Retuned(band, rate, 1500 + 4500 * u, 1.2);
            double envelope = Math.Sin(Math.PI * Math.Pow(u, 0.7));
            samples[k] = (float)(band.Next(random.NextDouble() * 2 - 1) * envelope * 16000);
        }
        return samples;
    }

    /// <summary>
    /// A riser: a second and a half of airy noise and a soft tone climbing together, louder towards the end, to build
    /// up to a reveal. It peaks at its very end: start it 1.5 seconds before the moment.
    /// </summary>
    public static float[] Riser(int rate)
    {
        const double length = 1.5;
        int n = (int)(rate * length);
        var samples = new float[n];
        var random = new Random(41);
        var band = Biquad.BandPass(rate, 300, 2);
        double phase = 0;
        int last = (int)(rate * 0.03);
        for (int k = 0; k < n; k++)
        {
            double t = k / (double)rate, u = t / length;
            double centre = 300 * Math.Pow(20, u);                       // 300 Hz to 6 kHz
            if (k % 32 == 0) band = Retuned(band, rate, centre, 2);
            phase += 2 * Math.PI * (200 + 600 * u * u) / rate;
            double envelope = u * u * Math.Min(1, (n - k) / (double)last);
            samples[k] = (float)((band.Next(random.NextDouble() * 2 - 1) * 1.6 + Math.Sin(phase) * 0.25) * envelope * 11000);
        }
        return samples;
    }

    /// <summary>A hit: a deep thump with a short burst on top, for a title landing or a big reveal; gone in under a second.</summary>
    public static float[] Hit(int rate)
    {
        int n = (int)(rate * 0.9);
        var samples = new float[n];
        var random = new Random(53);
        var low = Biquad.LowPass(rate, 900);
        double phase = 0;
        for (int k = 0; k < n; k++)
        {
            double t = k / (double)rate;
            phase += 2 * Math.PI * (48 + 70 * Math.Exp(-t * 25)) / rate;
            double attack = Math.Min(1, t / 0.002);
            double thump = Math.Sin(phase) * Math.Exp(-t * 5) * attack;
            double burst = low.Next(random.NextDouble() * 2 - 1) * Math.Exp(-t * 35) * attack;
            samples[k] = (float)((thump * 0.85 + burst * 0.9) * 9000 * Math.Min(1, (n - k) / (rate * 0.02)));
        }
        return samples;
    }

    /// <summary>A ding: one clear bell note (1.3 kHz with its bell-like overtones) that rings out over about a second.</summary>
    public static float[] Ding(int rate)
    {
        int n = (int)(rate * 1.2);
        var samples = new float[n];
        (double Ratio, double Level, double Decay)[] partials = { (1, 1, 3.2), (2.76, 0.35, 6), (5.4, 0.15, 11), (8.9, 0.06, 18) };
        for (int k = 0; k < n; k++)
        {
            double t = k / (double)rate, attack = Math.Min(1, t / 0.002), v = 0;
            foreach (var (ratio, level, decay) in partials) v += level * Math.Sin(2 * Math.PI * 1318.5 * ratio * t) * Math.Exp(-t * decay);
            samples[k] = (float)(v * attack * 3600 * Math.Min(1, (n - k) / (rate * 0.02)));
        }
        return samples;
    }

    /// <summary>The same band filter moved to a new centre, keeping its state so the sweep has no clicks.</summary>
    private static Biquad Retuned(Biquad old, int rate, double hz, double q) => Biquad.BandPass(rate, hz, q).KeepingStateOf(old);
}

/// <summary>Fits a piece of music to a video's length so it ends with the video, at a join chosen to be heard as little as possible.</summary>
public static class MusicFit
{
    /// <summary>Music laid out to a length: what plays at each moment, worked out as it is asked for rather than copied whole.</summary>
    public sealed class Fitted
    {
        private readonly short[] _tune;
        private readonly long _lead, _join, _jump, _total;
        private readonly int _fade;

        internal Fitted(short[] tune, long lead, long join, long jump, long total, int fade)
        {
            _tune = tune; _lead = lead; _join = join; _jump = jump; _total = total; _fade = Math.Max(2, fade);
        }

        private readonly Func<long, double>? _played;
        internal Fitted(Func<long, double> played) : this(Array.Empty<short>(), 0, long.MaxValue, 0, 0, 2) => _played = played;

        /// <summary>How far into the music it starts (below 0: a moment of quiet first).</summary>
        public long Lead => _lead;
        /// <summary>How much of the music is left out at the join.</summary>
        public long Jump => _jump;
        /// <summary>Where the join is heard (samples into the output), or null when the music plays straight through.</summary>
        public long? Join => _join == long.MaxValue ? null : _join - _lead;

        public double At(long k)
        {
            if (_played is not null) return _played(k);
            long p = k + _lead;
            if (_join == long.MaxValue || p < _join - _fade / 2) return Source(p);
            if (p >= _join + _fade / 2) return Source(p + _jump);
            double into = Math.Sin((p - (_join - _fade / 2)) / (double)_fade * Math.PI / 2);
            into *= into;
            return Source(p) * (1 - into) + Source(p + _jump) * into;
        }

        private double Source(long i) => i < 0 || i >= _total || _tune.Length == 0 ? 0 : _tune[(int)(i % _tune.Length)];
    }

    /// <summary>The music repeated from its start for as long as it is asked for.</summary>
    public static Fitted Looped(short[] tune) => new(tune, 0, long.MaxValue, 0, long.MaxValue, 2);

    /// <summary>Music that is worked out for each moment.</summary>
    internal static Fitted Played(Func<long, double> at) => new(at);

    /// <summary>The music once, as it is, then quiet.</summary>
    public static Fitted Whole(short[] tune) => new(tune, 0, long.MaxValue, 0, tune.Length, 2);

    /// <summary>The fitted music as samples (for checking it).</summary>
    public static float[] ToLength(short[] tune, int rate, int length)
    {
        var fitted = Fit(tune, rate, length);
        var output = new float[Math.Max(0, length)];
        for (int k = 0; k < output.Length; k++) output[k] = (float)fitted.At(k);
        return output;
    }

    /// <summary>
    /// The music laid out to <paramref name="length"/> samples, ending as the music itself ends (its last bars play as
    /// the video ends). Longer music is shortened in the middle and shorter music is repeated, with one join where the
    /// two sides sound most alike: a whole number of bars apart when the music has a beat, in phase, eased over 0.3 s.
    /// </summary>
    public static Fitted Fit(short[] tune, int rate, int length)
    {
        int m = tune.Length, fade = (int)(rate * 0.3);
        if (m == 0 || length <= 0) return Whole(tune);
        long total = (long)Math.Ceiling(length / (double)m) * m, skip = total - length;
        if (skip == 0) return new Fitted(tune, 0, long.MaxValue, 0, total, fade);
        // A jump of whole bars when the music has a beat, so the rhythm carries on unbroken; what is left over (less
        // than a bar) comes off the start, which fades in anyway.
        long jump = skip;
        if (BeatPeriod(tune, rate) is { } beat) jump = skip / (4L * beat) * (4L * beat);
        long lead = skip - jump;
        long first = lead + Math.Max(fade, rate), last = total - jump - Math.Min(4L * rate, m / 2) - fade;   // the ending is kept whole
        if (jump <= 0 || last <= first) return new Fitted(tune, skip, long.MaxValue, 0, total, fade);
        long join = BestJoin(tune, rate, first, last, jump);
        // Fine-tuned by up to 5 ms so the two sides meet in phase; the start makes up the difference.
        jump += InPhase(tune, join, jump, Math.Max(1, rate / 200), Math.Max(16, rate / 100));
        return new Fitted(tune, skip - jump, join, jump, total, fade);
    }

    /// <summary>The point in [from, to) where the music around it most resembles the music <paramref name="jump"/> later (50 ms loudness, 3 s either side).</summary>
    private static long BestJoin(short[] tune, int rate, long from, long to, long jump)
    {
        int frame = Math.Max(1, rate / 20), m = tune.Length;
        int frames = Math.Max(1, m / frame);
        var loudness = new double[frames];
        for (int f = 0; f < frames; f++)
        {
            double sum = 0;
            for (int i = f * frame; i < Math.Min(m, (f + 1) * frame); i++) sum += tune[i] * (double)tune[i];
            loudness[f] = Math.Sqrt(sum / frame);
        }
        double At(long sample) => loudness[Math.Min(frames - 1, (int)(sample % m / frame))];
        long best = (from + to) / 2;
        double bestScore = double.MaxValue;
        int around = 30;
        for (long at = from; at < to; at += frame)
        {
            double score = 0;
            for (int d = -around; d <= around; d++)
            {
                long a = at + (long)d * frame;
                if (a < 0) continue;
                double diff = At(a) - At(a + jump);
                score += diff * diff;
            }
            if (score < bestScore) { bestScore = score; best = at; }
        }
        return best;
    }

    /// <summary>How much to change the jump (within ±<paramref name="reach"/> samples) so the waveforms either side of the join line up best.</summary>
    private static long InPhase(short[] tune, long at, long jump, int reach, int window)
    {
        int m = tune.Length;
        double Sample(long i) => tune[(int)(((i % m) + m) % m)];
        long best = 0;
        double bestScore = double.MinValue;
        for (int shift = -reach; shift <= reach; shift++)
        {
            double sum = 0, a2 = 0, b2 = 0;
            for (int j = -window; j < window; j++)
            {
                double a = Sample(at + j), b = Sample(at + jump + shift + j);
                sum += a * b; a2 += a * a; b2 += b * b;
            }
            double score = a2 > 0 && b2 > 0 ? sum / Math.Sqrt(a2 * b2) : 0;
            if (score > bestScore) { bestScore = score; best = shift; }
        }
        return best;
    }

    /// <summary>
    /// The music's beat, in samples, when it has a clear one (40 to 200 beats a minute): the lag at which the rises in
    /// its loudness repeat best over its first 30 seconds. Null for music without a steady beat.
    /// </summary>
    public static int? BeatPeriod(short[] tune, int rate)
    {
        int frame = Math.Max(1, rate / 100);                       // 10 ms
        int frames = Math.Min(tune.Length, rate * 30) / frame;
        if (frames < 300) return null;
        var rise = new double[frames];
        double before = 0;
        for (int f = 0; f < frames; f++)
        {
            double sum = 0;
            for (int i = f * frame; i < (f + 1) * frame; i++) sum += tune[i] * (double)tune[i];
            double level = Math.Sqrt(sum / frame);
            rise[f] = Math.Max(0, level - before);
            before = level;
        }
        double mean = rise.Average();
        for (int f = 0; f < frames; f++) rise[f] -= mean;
        double zero = rise.Sum(r => r * r);
        if (zero <= 0) return null;
        int bestLag = 0;
        double best = 0;
        for (int lag = 30; lag <= 150 && lag < frames / 2; lag++)
        {
            double sum = 0;
            for (int f = 0; f + lag < frames; f++) sum += rise[f] * rise[f + lag];
            double score = sum / zero;
            if (score > best) { best = score; bestLag = lag; }
        }
        return best > 0.3 ? bestLag * frame : null;
    }
}
