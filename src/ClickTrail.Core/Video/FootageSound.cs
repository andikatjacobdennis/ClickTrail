namespace ClickTrail.Core.Video;

/// <summary>
/// The sound recorded with a screen, as it is heard in a footage scene: in step with the picture. It is silent while the picture stands
/// still and where it plays faster, and what is cut out of the picture is cut out of the sound too.
/// </summary>
public static class FootageSound
{
    /// <summary>How quickly a sound that is cut off fades, in seconds: short enough not to be heard, long enough not to click.</summary>
    private const double Fade = 0.012;
    /// <summary>Where one scene goes on from another, their sounds cross over for this long.</summary>
    private const double Over = 0.004;

    /// <summary>
    /// The stretches of the recording that are heard in a scene: when each is heard (seconds into the scene), the recording's own second it
    /// starts at, and how long it is.
    /// </summary>
    public static IReadOnlyList<(double Seen, double At, double Seconds)> Heard(ShownFootage f, SceneClock? clock)
    {
        var heard = new List<(double Seen, double At, double Seconds)>();
        foreach (var (seen, action, lasts, plays) in SceneClock.Pieces(clock, f.Seconds))
        {
            // Only what plays at its own speed: sound that is played faster is not understood, and disturbs.
            if (plays <= 0 || Math.Abs(plays / lasts - 1) > 0.02) continue;
            if (heard.Count > 0 && heard[^1] is var last && Math.Abs(last.Seen + last.Seconds - seen) < 1e-6 && Math.Abs(last.At + last.Seconds - f.From - action) < 1e-6) heard[^1] = last with { Seconds = last.Seconds + lasts };
            else heard.Add((seen, f.From + action, lasts));
        }
        return heard;
    }

    /// <summary>A recorded sound as a scene plays it.</summary>
    /// <param name="sound">The whole sound.</param>
    /// <param name="start">When its file begins, in seconds of the screen's video.</param>
    /// <param name="f">What the scene shows.</param>
    /// <param name="clock">The scene's clock (its cuts, freezes and speed-ups).</param>
    /// <param name="before">The scene before shows the recording up to where this one begins: the sound goes on.</param>
    /// <param name="after">The scene after goes on where this one ends.</param>
    public static PcmAudio Cut(PcmAudio sound, double start, ShownFootage f, SceneClock? clock, bool before = false, bool after = false)
    {
        int rate = sound.SampleRate;
        var heard = Heard(f, clock);
        double length = (clock?.Seen(f.Seconds) ?? f.Seconds) + f.Hold;
        var samples = new short[Math.Max(1, (int)Math.Ceiling((length + (after ? Over : 0)) * rate))];
        for (int i = 0; i < heard.Count; i++)
        {
            var (seen, at, seconds) = heard[i];
            bool runsOn = after && i == heard.Count - 1 && Math.Abs(at + seconds - f.To) < 1e-4, runsIn = before && i == 0 && seen < 1e-6 && Math.Abs(at - f.From) < 1e-4;
            int from = (int)Math.Round(seen * rate), count = (int)Math.Round((seen + seconds + (runsOn ? Over : 0)) * rate) - from;
            // The recording's sample that is heard at the first of these.
            long source = (long)Math.Round((at - start) * rate);
            int fadeIn = Math.Min(count / 2, (int)((runsIn ? Over : Fade) * rate)), fadeOut = Math.Min(count / 2, (int)((runsOn ? Over : Fade) * rate));
            var part = sound.Part(source, Math.Min(count, samples.Length - from));
            for (int k = 0; k < part.Length; k++)
            {
                double gain = 1;
                if (k < fadeIn) gain = (k + 0.5) / fadeIn;
                if (k >= count - fadeOut) gain = Math.Min(gain, (count - k - 0.5) / fadeOut);
                samples[from + k] = (short)Math.Round(part[k] * gain);
            }
        }
        return new PcmAudio(rate, samples);
    }

    /// <summary>
    /// The other recorded sounds of a whole video (the computer's, a program's), each in its place and lowered while someone speaks. Null
    /// when nothing of the kind is heard.
    /// </summary>
    /// <param name="timeline">The video's timeline.</param>
    /// <param name="files">The sounds by file.</param>
    /// <param name="rate">Samples a second.</param>
    /// <param name="length">How many samples the video has.</param>
    /// <param name="speaking">Whether someone speaks at a sample.</param>
    /// <param name="room">Gives the room for a sound as long as the video.</param>
    internal static Memory<float>? Others(CompositionTimeline timeline, IReadOnlyDictionary<string, PcmAudio>? files, int rate, Func<long, Memory<float>> room, int length, Func<int, bool> speaking)
    {
        Memory<float>? made = null;
        var atRate = new Dictionary<string, PcmAudio>(StringComparer.OrdinalIgnoreCase);
        var c = timeline.Composition;
        for (int i = 0; i < c.Scenes.Count; i++)
        {
            if (timeline.FootageOf(i) is not { } f || c.Scenes[i].Footage is not { Volume: > 0 } set) continue;
            foreach (var one in f.Recording.Others)
            {
                if (files?.TryGetValue(one.File, out var sound) != true) continue;
                if (!atRate.TryGetValue(one.File, out var whole)) atRate[one.File] = whole = sound!.SampleRate == rate ? sound : SoundRoom.InFile(sound.Resample(rate));
                var heard = Cut(whole, one.Start, f, timeline.Clocks[i], Footages.GoesOn(c, i - 1), Footages.GoesOn(c, i));
                var into = (made ??= room(length)).Span;
                var samples = heard.Samples;
                int at = (int)Math.Floor(timeline.Starts[i] * rate), most = Math.Min(samples.Length, (int)Math.Ceiling((timeline.Lengths[i] + Over) * rate));
                double volume = Math.Clamp(one.Volume * set.Volume, 0, 4);
                for (int k = 0; k < most && at + k < length; k++) if (at + k >= 0) into[at + k] += (float)(samples[k] * volume);
            }
        }
        if (made is not { } filled) return null;
        var all = filled.Span;
        // It goes down a little before the voice and comes back slowly after it, as music does.
        double duck = 1, down = 1.0 / (0.2 * rate), up = 1.0 / (0.6 * rate);
        for (int k = 0; k < length; k++)
        {
            double target = speaking(k) ? Under : 1;
            duck = duck > target ? Math.Max(target, duck - down) : Math.Min(target, duck + up);
            all[k] *= (float)duck;
        }
        return filled;
    }

    /// <summary>How much of the computer's sound is left under the voice.</summary>
    public const double Under = 0.3;
}
