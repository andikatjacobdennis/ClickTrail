using System.Diagnostics;
using ClickTrail.Core.Model;
using ClickTrail.Core.Storage;
using ClickTrail.Core.Video;
using ClickTrail.Export;
using ClickTrail.Windows;
using Xunit;
using Xunit.Abstractions;

namespace ClickTrail.Tests.Export;

/// <summary>
/// The sound of a composed video, finished as an editor would: voice EQ, compressor and true-peak limiter, de-esser,
/// fewer breaths and clicks, noise gate with room tone, more effects and effects placed by hand, effects heard from
/// where they happen, music that ends on time, music per scene, separate parts (stems) and a loudness report. Every
/// voice step is off unless asked for.
/// </summary>
public sealed class SoundFinishingTests : IDisposable
{
    private const int Rate = 48_000;
    private readonly TempDir _dir = new();
    private readonly FileRecordingStore _store;
    private readonly RecordingSession _session;
    private readonly ITestOutputHelper _output;

    public SoundFinishingTests(ITestOutputHelper output)
    {
        _output = output;
        _store = new FileRecordingStore(Path.Combine(_dir.Path, "store"));
        _session = SampleSessions.ThreeSteps();
        _session.Id = Guid.NewGuid();
        _store.Create(_session);
    }

    public void Dispose() => _dir.Dispose();

    private sealed class ToneNarrator : INarrator
    {
        public bool IsAvailable => true;
        public IReadOnlyList<string> Voices => new[] { "Test voice" };
        public Task<PcmAudio?> SpeakAsync(string text, string? voice, CancellationToken ct = default)
        {
            int n = 22050 * Math.Max(1, text.Length / 10);
            var s = new short[n];
            for (int i = 0; i < n; i++) s[i] = (short)(4000 * Math.Sin(2 * Math.PI * 440 * i / 22050.0));
            return Task.FromResult<PcmAudio?>(new PcmAudio(22050, s));
        }
    }

    private static float[] Sine(double hz, double seconds, double amplitude, double phase = 0) =>
        Enumerable.Range(0, (int)Math.Round(seconds * Rate)).Select(i => (float)(amplitude * Math.Sin(2 * Math.PI * hz * i / Rate + phase))).ToArray();

    private static float[] Noise(double seconds, double rms, Random random, Biquad? shape = null)
    {
        var filter = shape;
        var s = new float[(int)Math.Round(seconds * Rate)];
        for (int i = 0; i < s.Length; i++)
        {
            double v = random.NextDouble() * 2 - 1;
            if (filter is { } f) { v = f.Next(v); filter = f; }
            s[i] = (float)v;
        }
        double now = Math.Sqrt(s.Average(x => (double)x * x));
        for (int i = 0; i < s.Length; i++) s[i] = (float)(s[i] / now * rms);
        return s;
    }

    private static short[] Shorts(IEnumerable<float> s) => s.Select(x => (short)Math.Clamp(Math.Round(x), short.MinValue, short.MaxValue)).ToArray();

    private static double Rms(float[] s, double from, double to)
    {
        int a = (int)(from * Rate), b = Math.Min(s.Length, (int)(to * Rate));
        double sum = 0;
        for (int i = a; i < b; i++) sum += s[i] * (double)s[i];
        return Math.Sqrt(sum / Math.Max(1, b - a));
    }

    private static double Rms(SoundSamples s, double from, double to, int channels = 1, int channel = 0)
    {
        int a = (int)(from * Rate), b = Math.Min(s.Length / channels, (int)(to * Rate));
        double sum = 0;
        for (int i = a; i < b; i++) sum += s[i * channels + channel] * (double)s[i * channels + channel];
        return Math.Sqrt(sum / Math.Max(1, b - a));
    }

    private static double Db(double ratio) => 20 * Math.Log10(ratio);

    /// <summary>How much of a tone at <paramref name="hz"/> there is (Goertzel).</summary>
    private static double Tone(float[] s, double hz, double from = 0, double to = double.MaxValue)
    {
        int a = (int)(from * Rate), b = (int)Math.Min(s.Length, to * Rate);
        double w = 2 * Math.PI * hz / Rate, k = 2 * Math.Cos(w), s1 = 0, s2 = 0;
        for (int i = a; i < b; i++)
        {
            double s0 = s[i] + k * s1 - s2;
            s2 = s1;
            s1 = s0;
        }
        return Math.Sqrt(s1 * s1 + s2 * s2 - k * s1 * s2) / Math.Max(1, b - a);
    }

    private static float[] Floats(short[] s) => s.Select(x => (float)x).ToArray();

    // ---- Voice finishing ----

    [Fact]
    public void Every_voice_step_is_off_by_default_and_the_voice_is_used_exactly_as_it_came()
    {
        var v = new VoiceLayer();
        Assert.False(v.Eq || v.Compressor || v.DeEsser || v.QuietBreaths || v.Gate || v.PanEffects || v.Stems);
        var parsed = VideoComposition.FromJson("""{ "schema": "clicktrail.video.v1", "scenes": [ { "kind": "card", "title": "x" } ] }""");
        Assert.False(parsed.Voice.Polished || parsed.Voice.QuietBreaths || parsed.Voice.Gate || parsed.Voice.PanEffects || parsed.Voice.Stems);

        // A finished recording kept at its own level comes out sample for sample as it went in.
        var c = new VideoComposition
        {
            Voice = new VoiceLayer { Loudness = false, ClickSounds = false },
            Scenes = { new Scene { Kind = SceneKind.Card, Title = "A", Seconds = 3 } },
        };
        var t = new CompositionTimeline(c, new Dictionary<int, double> { [0] = 1 });
        var speech = new PcmAudio(Rate, Shorts(Sine(220, 1, 9000)));
        var mixed = CompositionSound.Mix(t, new Dictionary<int, PcmAudio> { [0] = speech }, null, new HashSet<int> { 0 });
        int at = (int)Math.Floor(c.Scenes[0].NarrationStart * Rate);
        Assert.Equal(speech.Samples, mixed.Skip(at).Take(speech.Samples.Length));
        Assert.All(mixed.Take(at), s => Assert.Equal(0, s));
        Assert.Same(speech, VideoWriter.Cleaned(speech, c.Voice));    // and no clean-up runs on it
    }

    [Fact]
    public void Voice_eq_cuts_rumble_and_lifts_the_consonants()
    {
        double Change(double hz)
        {
            var tone = Sine(hz, 1, 8000);
            var shaped = (float[])tone.Clone();
            VoicePolish.Eq(shaped, Rate);
            return Db(Rms(shaped, 0.5, 1) / Rms(tone, 0.5, 1));
        }
        Assert.InRange(Change(40), -14, -10);     // rumble and boom
        Assert.InRange(Change(1000), -0.5, 1);    // the body of the voice
        Assert.InRange(Change(3500), 2.5, 3.5);   // where consonants sit
        Assert.InRange(Change(10_000), -0.5, 1);
    }

    [Fact]
    public void The_compressor_brings_loud_and_quiet_phrases_closer_without_squashing_them()
    {
        var phrases = Sine(300, 1, 12_000).Concat(Sine(300, 1, 2_400)).Concat(Sine(300, 1, 12_000)).Concat(Sine(300, 1, 2_400)).ToArray();
        double before = Db(Rms(phrases, 2.3, 2.9) / Rms(phrases, 3.3, 3.9));
        var even = (float[])phrases.Clone();
        VoicePolish.Compress(even, Rate);
        double after = Db(Rms(even, 2.3, 2.9) / Rms(even, 3.3, 3.9));
        _output.WriteLine($"loud against quiet: {before:0.0} dB before, {after:0.0} dB after");
        Assert.Equal(14, before, 0);
        Assert.InRange(after, 9, 11);                                                    // about 4 dB closer
        Assert.InRange(Db(Rms(even, 2.3, 2.9) / Rms(phrases, 2.3, 2.9)), -0.5, 0.5);    // loud phrases keep their level
    }

    [Fact]
    public void The_limiter_keeps_the_true_peak_under_the_ceiling_where_the_samples_alone_would_miss_it()
    {
        // 12 kHz at 45°: every sample sits at 71% of the wave's real peak, which falls between the samples.
        var hot = Sine(12_000, 0.5, 30_000, Math.PI / 4);
        int ease = Rate / 100;
        for (int i = 0; i < ease; i++)
        {
            double e = Math.Sin(i / (double)ease * Math.PI / 2);
            hot[i] *= (float)e;
            hot[^(i + 1)] *= (float)e;
        }
        var later = Sine(1000, 2, 3000);
        var sound = hot.Concat(new float[Rate]).Concat(later).ToArray();
        Assert.True(hot.Max(Math.Abs) < 21_300);                                             // the samples: about −3.8 dBFS
        double before = TruePeak.Decibels(TruePeak.Measure(sound));
        Assert.InRange(before, -0.9, -0.6);                                                  // really −0.77 dBTP
        Assert.Equal(TruePeak.Decibels(10_000), TruePeak.Decibels(TruePeak.Measure(Sine(1000, 1, 10_000))), 1);   // a low tone: its sample peak

        Assert.True(TruePeak.Limit(sound, Rate) > 0);
        double after = TruePeak.Decibels(TruePeak.Measure(sound));
        _output.WriteLine($"true peak {before:0.00} dBTP before, {after:0.00} dBTP after");
        Assert.InRange(after, -1.3, -1.0);
        Assert.Equal(later, sound[^later.Length..]);                                         // what follows is untouched
        Assert.Equal(0, TruePeak.Limit(Sine(1000, 1, 8000), Rate));                         // nothing near the ceiling: nothing changes
    }

    [Fact]
    public void The_de_esser_softens_sharp_s_sounds_and_leaves_the_rest_exactly_as_it_was()
    {
        var voiced = Sine(200, 0.6, 8000);
        var s = Noise(0.25, 5500, new Random(5), Biquad.BandPass(Rate, 7000, 2));
        var sound = voiced.Concat(s).Concat(voiced).ToArray();
        var softer = (float[])sound.Clone();
        VoicePolish.DeEss(softer, Rate);
        double cut = Db(Rms(softer, 0.65, 0.8) / Rms(sound, 0.65, 0.8));
        _output.WriteLine($"the \"s\": {cut:0.0} dB");
        Assert.InRange(cut, -12.5, -4);                                                     // about 10 dB at most (a little more just over 5 kHz)
        Assert.Equal(sound[..(int)(0.6 * Rate)], softer[..(int)(0.6 * Rate)]);            // the voice before it: exactly as it was
        Assert.Equal(sound[^(Rate / 4)..], softer[^(Rate / 4)..]);
    }

    [Fact]
    public void Breaths_are_turned_down_and_mouth_clicks_smoothed_away_but_words_are_kept()
    {
        var random = new Random(9);
        var word = Sine(200, 0.6, 8000);
        var breath = Noise(0.35, 300, random, Biquad.BandPass(Rate, 1500, 0.7));   // soft, airy, 25 dB under the words
        var hum = Sine(200, 0.3, 300 * Math.Sqrt(2));                               // a voiced "mm" just as soft
        var quiet = new float[(int)(0.3 * Rate)];
        var parts = new[] { new float[Rate / 2], word, breath, word, hum, word, quiet, word, new float[Rate / 2] };
        var sound = parts.SelectMany(p => p).ToArray();
        var hiss = Noise(sound.Length / (double)Rate, 8, random);
        for (int i = 0; i < sound.Length; i++) sound[i] += hiss[i];
        // A mouth click in the quiet stretch.
        int click = (int)((0.5 + 0.6 + 0.35 + 0.6 + 0.3 + 0.6 + 0.15) * Rate);
        sound[click] += 4000; sound[click + 1] -= 3000; sound[click + 2] += 2000;
        var clean = (float[])sound.Clone();
        VoicePolish.QuietBreaths(clean, Rate);

        Assert.InRange(Db(Rms(clean, 1.15, 1.4) / Rms(sound, 1.15, 1.4)), -12.5, -11);    // the breath
        double Peak(float[] s) => s.Skip(click - Rate / 500).Take(Rate / 250).Max(Math.Abs);
        _output.WriteLine($"click peak {Peak(sound):0} before, {Peak(clean):0} after");
        Assert.True(Peak(clean) < 100);                                                     // the click is gone
        int hm = (int)((0.5 + 0.6 + 0.35 + 0.6) * Rate);
        Assert.Equal(sound[hm..(hm + (int)(0.3 * Rate))], clean[hm..(hm + (int)(0.3 * Rate))]);   // the "mm" is speech
        int second = (int)((0.5 + 0.6 + 0.35) * Rate);
        Assert.Equal(sound[(second + Rate / 20)..(second + Rate / 2)], clean[(second + Rate / 20)..(second + Rate / 2)]);   // and the words
    }

    [Fact]
    public void The_gate_turns_down_noise_between_phrases_and_fills_the_gaps_with_room_tone()
    {
        var random = new Random(21);
        var word = Sine(200, 0.8, 8000);
        var parts = new[] { new float[Rate], word, new float[(int)(1.5 * Rate)], word, new float[Rate] };
        var sound = parts.SelectMany(p => p).ToArray();
        var hiss = Noise(sound.Length / (double)Rate, 60, random);
        for (int i = 0; i < sound.Length; i++) sound[i] += hiss[i];
        // A distant hum between the phrases (120 Hz, 36 dB under the voice: under the gate's threshold).
        int humFrom = (int)(2.1 * Rate), humTo = (int)(3.0 * Rate);
        for (int i = humFrom; i < humTo; i++) sound[i] += (float)(90 * Math.Sqrt(2) * Math.Sin(2 * Math.PI * 120 * i / Rate));
        var gated = (float[])sound.Clone();
        VoicePolish.Gate(gated, Rate);

        double humCut = Db(Rms(gated, 2.2, 2.9) / Rms(sound, 2.2, 2.9));
        double room = Rms(gated, 0.2, 0.8);
        _output.WriteLine($"hum {humCut:0.0} dB; room tone {room:0.0} against hiss 60");
        Assert.True(humCut < -10);
        Assert.InRange(room, 10, 36);                                                       // calm, not dead
        Assert.InRange(Db(Rms(gated, 1.2, 1.6) / Rms(sound, 1.2, 1.6)), -0.1, 0.1);        // the words keep their level
        Assert.InRange(Db(Rms(gated, 1.0, 1.02) / Rms(sound, 1.0, 1.02)), -1, 0.5);         // and their first sound
        Assert.InRange(Db(Rms(gated, 3.3, 3.32) / Rms(sound, 3.3, 3.32)), -1, 0.5);
    }

    // ---- Effects ----

    [Fact]
    public void New_sound_effects_are_made_here_end_cleanly_and_each_sounds_like_itself()
    {
        foreach (var name in SoundEffects.Names)
        {
            var s = SoundEffects.Make(name, Rate)!;
            float peak = s.Max(Math.Abs);
            Assert.InRange(peak, 1000, 20_000);
            Assert.True(s.Skip(s.Length - Rate / 1000).All(x => Math.Abs(x) < peak * 0.05) && Math.Abs(s[^1]) < peak * 0.01, $"{name} ends cleanly");
            Assert.True(Math.Abs(s.Average()) < peak * 0.02, $"{name} has no offset");
        }
        Assert.Null(SoundEffects.Make("trumpet", Rate));
        var riser = SoundEffects.Riser(Rate);
        Assert.True(Rms(riser, 1.1, 1.45) > 4 * Rms(riser, 0, 0.35));                    // it builds up
        var ding = SoundEffects.Ding(Rate);
        Assert.True(Tone(ding, 1318.5, 0, 0.5) > 5 * Tone(ding, 1000, 0, 0.5));           // a clear note
        var hit = SoundEffects.Hit(Rate);
        var low = (float[])hit.Clone();
        var a = Biquad.LowPass(Rate, 200);
        var b = Biquad.LowPass(Rate, 200);
        for (int i = 0; i < low.Length; i++) low[i] = (float)b.Next(a.Next(low[i]));
        Assert.True(Rms(low, 0, 0.5) > 0.7 * Rms(hit, 0, 0.5));                            // deep
        Assert.True(SoundEffects.Swish(Rate).Length < CompositionSound.Whoosh(Rate).Length);
    }

    [Fact]
    public void Sounds_placed_by_hand_play_at_their_time_and_volume()
    {
        var c = new VideoComposition
        {
            Voice = new VoiceLayer { Loudness = false, ClickSounds = false },
            Scenes =
            {
                new Scene { Kind = SceneKind.Card, Title = "A", Seconds = 2 },
                new Scene
                {
                    Kind = SceneKind.Card, Title = "B", Seconds = 3,
                    Sounds = { new SceneSound { Effect = "ding", At = 0.5, Volume = 0.5 }, new SceneSound { File = "boom.wav", At = 2.5, Volume = 2 } },
                },
            },
        };
        Assert.Empty(c.Validate());
        var boom = new PcmAudio(16_000, Enumerable.Range(0, 1600).Select(i => (short)(3000 * Math.Sin(2 * Math.PI * 100 * i / 16_000.0))).ToArray());
        var mixed = CompositionSound.Mix(new CompositionTimeline(c), new Dictionary<int, PcmAudio>(), null, null,
            new Dictionary<string, PcmAudio> { ["boom.wav"] = boom });
        int ding = (int)(2.5 * Rate);
        Assert.All(mixed.Take(ding), s => Assert.Equal(0, s));                              // nothing before it
        var expected = SoundEffects.Ding(Rate);
        for (int k = 0; k < 4000; k++) Assert.Equal((short)Math.Round(expected[k] * 0.5), mixed[ding + k]);
        // The file is brought to the track's rate and played twice as loud.
        var up = boom.Resample(Rate).Samples;
        int at = (int)(4.5 * Rate);
        for (int k = 0; k < 2000; k++) Assert.Equal((short)Math.Clamp(up[k] * 2, short.MinValue, short.MaxValue), mixed[at + k]);

        var bad = new VideoComposition
        {
            Scenes =
            {
                new Scene
                {
                    Kind = SceneKind.Card, Title = "x", Music = "loud",
                    Sounds = { new SceneSound { Effect = "trumpet" }, new SceneSound { Effect = "ding", File = "a.wav" }, new SceneSound { Effect = "pop", Volume = 3, Pan = 2, At = -1 } },
                },
            },
        };
        var problems = bad.Validate().ToList();
        Assert.Contains(problems, p => p.Contains("\"trumpet\" is not a sound effect"));
        Assert.Contains(problems, p => p.Contains("not both"));
        Assert.Contains(problems, p => p.Contains("\"volume\""));
        Assert.Contains(problems, p => p.Contains("\"pan\""));
        Assert.Contains(problems, p => p.Contains("\"at\""));
        Assert.Contains(problems, p => p.Contains("\"music\" must be"));

        var json = VideoComposition.FromJson("""
            { "schema": "clicktrail.video.v1", "music": { "style": "upbeat", "endOnTime": false, "crossfade": 3 },
              "voice": { "eq": true, "panEffects": true, "stems": true },
              "scenes": [ { "kind": "card", "title": "x", "music": "none", "sounds": [ { "effect": "riser", "at": 1, "volume": 0.8, "pan": -0.5 } ] } ] }
            """);
        Assert.Empty(json.Validate());
        Assert.Equal("riser", json.Scenes[0].Sounds[0].Effect);
        Assert.Equal(-0.5, json.Scenes[0].Sounds[0].Pan);
        Assert.Equal("none", json.Scenes[0].Music);
        Assert.False(json.Music!.EndOnTime);
        Assert.Equal(3, json.Music.Crossfade);
        Assert.True(json.Voice.Eq && json.Voice.PanEffects && json.Voice.Stems);
        Assert.Contains("\"sounds\"", json.ToJson());
    }

    [Fact]
    public void Effects_are_heard_from_where_they_happen_and_the_voice_stays_in_the_middle()
    {
        var c = new VideoComposition
        {
            Voice = new VoiceLayer { Loudness = false, PanEffects = true },
            Scenes =
            {
                new Scene
                {
                    Kind = SceneKind.Card, Title = "A", Seconds = 4,
                    Overlays =
                    {
                        new Overlay { Type = OverlayType.Ripple, Start = 1, End = 1.5, X = 100, Y = 300 },
                        new Overlay { Type = OverlayType.Ripple, Start = 2.5, End = 3, X = 900, Y = 300 },
                    },
                },
            },
        };
        Assert.Equal(2, CompositionSound.ChannelsFor(c));
        Assert.Equal(1, CompositionSound.ChannelsFor(new VideoComposition { Scenes = { new Scene() } }));
        Assert.Equal(2, CompositionSound.ChannelsFor(new VideoComposition { Scenes = { new Scene { Sounds = { new SceneSound { Effect = "pop", Pan = 0.3 } } } } }));
        var t = new CompositionTimeline(c, new Dictionary<int, double> { [0] = 0.5 }, _ => (1000, 600));
        var speech = new PcmAudio(Rate, Shorts(Sine(220, 0.5, 6000)));
        var mix = CompositionSound.MixAll(t, new Dictionary<int, PcmAudio> { [0] = speech }, null);
        Assert.Equal(2, mix.Channels);
        var s = mix.Mix;
        double left = Rms(s, 1, 1.1, 2, 0), right = Rms(s, 1, 1.1, 2, 1);
        _output.WriteLine($"click on the left: left {left:0} right {right:0}");
        Assert.True(left > 2 * right);                                                    // a click on the left is heard on the left
        Assert.True(Rms(s, 2.5, 2.6, 2, 1) > 2 * Rms(s, 2.5, 2.6, 2, 0));                 // and one on the right from the right
        for (int k = (int)(0.4 * Rate); k < (int)(0.8 * Rate); k++) Assert.Equal(s[2 * k], s[2 * k + 1]);   // the voice: in the middle
    }

    // ---- Music ----

    [Fact]
    public void Music_made_here_comes_home_and_ends_with_the_video()
    {
        foreach (var style in MusicBed.Styles)
        {
            double seconds = 20.3, span = style switch { "upbeat" => 2, "focused" => 4, _ => 3 };
            var music = MusicBed.Generate(style, seconds, Rate, ending: true).Samples;
            Assert.Equal((int)Math.Ceiling(seconds * Rate), music.Length);
            Assert.True(music.Skip(music.Length - Rate / 20).All(x => Math.Abs((int)x) < 200), $"{style} has died away at the very end");
            // The last chord is the home chord: its bass note, not another chord's.
            double home = span * Math.Floor((music.Length / (double)Rate - 2.5) / span);
            var f = Floats(music);
            double homeBass = style == "focused" ? 110 : 65.41;
            double ours = Tone(f, homeBass, home + 0.7, home + 1.7);
            foreach (var other in new[] { 65.41, 87.31, 98.00, 110.00 }.Where(b => b != homeBass))
                Assert.True(ours > 3 * Tone(f, other, home + 0.7, home + 1.7), $"{style}: home bass {homeBass} against {other}");
        }
        // Without an ending the same moment is simply the next chord in turn (calm: G, its bass 98 Hz).
        var plain = Floats(MusicBed.Generate("calm", 20.3, Rate).Samples);
        Assert.True(Tone(plain, 98, 15.7, 16.7) > 3 * Tone(plain, 65.41, 15.7, 16.7));
        Assert.Equal(4, MusicBed.Styles.Length);
    }

    /// <summary>A knock every half second, louder each fourth (a 2 s bar), and, with an ending, a long last note.</summary>
    private static short[] BeatTrack(double seconds, bool ending)
    {
        int n = (int)(seconds * Rate), last = ending ? n - 3 * Rate : n;
        var s = new short[n];
        for (int beat = 0; beat * (Rate / 2) < last; beat++)
        {
            int at = beat * (Rate / 2);
            double level = beat % 4 == 0 ? 12_000 : 5_000;
            for (int k = 0; k < Rate / 25 && at + k < last; k++)
                s[at + k] = (short)(level * Math.Exp(-k / (Rate * 0.01)) * Math.Sin(2 * Math.PI * 1000 * k / Rate));
        }
        for (int k = last; k < n; k++)
        {
            double t = (k - last) / (double)Rate;
            s[k] = (short)(9000 * Math.Exp(-t * 1.2) * Math.Sin(2 * Math.PI * 440 * t));
        }
        return s;
    }

    /// <summary>Where each knock starts (seconds), and how loud it gets.</summary>
    private static List<(double At, double Peak)> Knocks(float[] s, int upTo)
    {
        var found = new List<(double, double)>();
        int quietSince = 0;
        for (int i = 0; i < upTo; i++)
        {
            if (Math.Abs(s[i]) < 1500) continue;
            if (i - quietSince > Rate / 5) found.Add((i / (double)Rate, s.Skip(i).Take(Rate / 25).Max(Math.Abs)));
            quietSince = i;
        }
        return found;
    }

    [Fact]
    public void A_music_file_is_fitted_so_its_own_ending_plays_as_the_video_ends_and_the_beat_carries_on()
    {
        var file = BeatTrack(37, ending: true);
        var beat = MusicFit.BeatPeriod(file, Rate);
        Assert.NotNull(beat);
        Assert.True(Math.Abs(beat!.Value - Rate / 2) <= Rate / 100 || Math.Abs(beat.Value - Rate) <= Rate / 100, $"beat {beat}");

        int length = (int)(25.3 * Rate);
        var fitted = MusicFit.Fit(file, Rate, length);
        var music = MusicFit.ToLength(file, Rate, length);
        Assert.Equal(length, music.Length);
        Assert.NotNull(fitted.Join);
        _output.WriteLine($"starts {fitted.Lead / (double)Rate:0.000} s in, leaves out {fitted.Jump / (double)Rate:0.000} s at {fitted.Join / (double)Rate:0.000} s");
        for (int k = 1; k <= 3 * Rate; k++) Assert.Equal(file[^k], music[^k]);           // its own ending, to the last sample
        double bars = fitted.Jump / (2.0 * Rate);
        Assert.InRange(Math.Abs(bars - Math.Round(bars)) * 2.0, 0, 0.006);                // whole bars, give or take 5 ms
        var knocks = Knocks(music, length - 3 * Rate);
        Assert.True(knocks.Count > 40);
        foreach (var (a, b) in knocks.Zip(knocks.Skip(1))) Assert.InRange(b.At - a.At, 0.49, 0.51);   // the beat carries on across the join
        var strong = knocks.Where(k => k.Peak > 9000).ToList();
        foreach (var (a, b) in strong.Zip(strong.Skip(1))) Assert.InRange(b.At - a.At, 1.99, 2.01);   // and so do the bars

        // Shorter music is repeated: when what is left over is under a bar, it comes off the start and nothing is joined.
        var shortFile = BeatTrack(7, ending: false);
        int longer = (int)(20.15 * Rate);
        var repeated = MusicFit.Fit(shortFile, Rate, longer);
        Assert.Null(repeated.Join);
        Assert.Equal(3 * shortFile.Length - longer, repeated.Lead);
        for (int k = 0; k < longer; k += 997) Assert.Equal(shortFile[(k + repeated.Lead) % shortFile.Length], repeated.At(k));
        var looped = MusicFit.Looped(shortFile);
        Assert.Equal(shortFile[123], looped.At(2L * shortFile.Length + 123));
    }

    [Fact]
    public void A_scene_can_change_the_music_and_the_change_fades_across()
    {
        var c = new VideoComposition
        {
            Voice = new VoiceLayer { Loudness = false, ClickSounds = false },
            Music = new MusicLayer { Style = "calm", Volume = 1, Duck = false, Crossfade = 2 },
            Scenes =
            {
                new Scene { Kind = SceneKind.Card, Title = "A", Seconds = 6 },
                new Scene { Kind = SceneKind.Card, Title = "Quiz", Seconds = 6, Music = "none" },
                new Scene { Kind = SceneKind.Card, Title = "C", Seconds = 6, Music = "upbeat" },
            },
        };
        Assert.Empty(c.Validate());
        var s = Floats(CompositionSound.Mix(new CompositionTimeline(c), new Dictionary<int, PcmAudio>(), null));
        double Level(double at) => Rms(s, at - 0.05, at + 0.05);
        double full = Rms(s, 3, 4.5);
        _output.WriteLine($"music {full:0}; at the change {Level(6):0}; in the quiz {Level(9):0}; after {Rms(s, 14, 16):0}");
        Assert.True(full > 2000);
        Assert.InRange(Rms(s, 5.95, 6.05) / full, 0.5, 0.9);                               // half way through the fade
        Assert.True(Rms(s, 7.2, 10.8) < 1);                                                // quiet in the quiz
        Assert.True(Rms(s, 14, 16) > 2000);                                                // the new music
        Assert.True(s.Skip(s.Length - Rate / 5).All(x => Math.Abs(x) < 400));              // which ends with the video
        double Steepest(double from, double to)
        {
            double most = 0;
            for (int k = (int)(from * Rate); k < (int)(to * Rate); k++) most = Math.Max(most, Math.Abs(s[k + 1] - s[k]));
            return most;
        }
        Assert.True(Steepest(4.9, 7.1) <= Steepest(2, 4) * 1.2, "the fade has no step in it");
    }

    // ---- Stems and loudness ----

    [Fact]
    public void Music_with_no_voice_is_brought_up_to_what_video_sites_play_and_a_lone_effect_is_left_alone()
    {
        VideoComposition Video(bool music, bool level) => new()
        {
            Voice = new VoiceLayer { Loudness = level },
            Music = music ? new MusicLayer { Style = "upbeat" } : null,
            Scenes =
            {
                new Scene { Kind = SceneKind.Card, Title = "A", Seconds = 10 },
                new Scene { Kind = SceneKind.Card, Title = "B", Seconds = 10, Sounds = { new SceneSound { Effect = "ding", At = 1 } } },
            },
        };
        short[] Mixed(bool music, bool level) => CompositionSound.Mix(new CompositionTimeline(Video(music, level)), new Dictionary<int, PcmAudio>(), null);
        double raw = LoudnessMeter.Integrated(Mixed(true, false), Rate)!.Value, levelled = LoudnessMeter.Integrated(Mixed(true, true), Rate)!.Value;
        _output.WriteLine($"music alone: {raw:0.0} LUFS as made, {levelled:0.0} LUFS levelled");
        Assert.InRange(levelled, -20, -13);
        Assert.True(levelled > raw + 6);
        double peak = TruePeak.Decibels(TruePeak.Measure(Mixed(true, true)));
        _output.WriteLine($"true peak {peak:0.00} dBTP");
        Assert.True(peak <= -1.0);                                                              // and it will not distort
        Assert.Equal(Mixed(false, false), Mixed(false, true));                                 // a ding alone: not pushed up
    }

    [Fact]
    public void The_voice_music_and_effects_can_be_kept_apart_and_add_up_to_the_mix()
    {
        var c = new VideoComposition
        {
            Voice = new VoiceLayer { Stems = true },
            Music = new MusicLayer { Style = "calm" },
            Scenes = { new Scene { Kind = SceneKind.Card, Title = "A", Seconds = 5, Sounds = { new SceneSound { Effect = "ding", At = 3.5 } } } },
        };
        var t = new CompositionTimeline(c, new Dictionary<int, double> { [0] = 2 });
        var narrations = new Dictionary<int, PcmAudio> { [0] = new PcmAudio(Rate, Shorts(Sine(220, 2, 6000))) };
        var mix = CompositionSound.MixAll(t, narrations, null);
        Assert.NotNull(mix.Voice);
        Assert.All(mix.Voice!.Skip((int)(2.5 * Rate)), x => Assert.Equal(0, x));          // the voice part: only the voice
        Assert.True(Rms(mix.Music!, 2.6, 3.4) > 100);
        Assert.All(mix.Effects!.Take((int)(3.5 * Rate)), x => Assert.Equal(0, x));        // the effects part: only the ding
        Assert.True(Rms(mix.Effects!, 3.5, 3.8) > 100);
        int close = 0;
        for (int k = 0; k < mix.Mix.Length; k++)
            if (Math.Abs(mix.Voice[k] + mix.Music![k] + mix.Effects![k] - mix.Mix[k]) <= 2) close++;
        Assert.True(close >= mix.Mix.Length * 0.99, $"{close} of {mix.Mix.Length} samples add up");
        // Without stems none are kept, and the mix is the same either way.
        var plain = CompositionSound.MixAll(t, narrations, null, stems: false);
        Assert.Null(plain.Voice);
        Assert.True(plain.Mix.Zip(mix.Mix).All(p => Math.Abs(p.First - p.Second) <= 1));
    }

    [Fact]
    public void Loudness_is_measured_as_the_standard_says()
    {
        var (shelf, high) = LoudnessMeter.Weighting(48_000);
        var a = shelf.Coefficients;
        Assert.Equal(1.53512485958697, a.B0, 6);
        Assert.Equal(-2.69169618940638, a.B1, 6);
        Assert.Equal(1.19839281085285, a.B2, 6);
        Assert.Equal(-1.69065929318241, a.A1, 6);
        Assert.Equal(0.73248077421585, a.A2, 6);
        var h = high.Coefficients;
        Assert.Equal(-1.99004745483398, h.A1, 6);
        Assert.Equal(0.99007225036621, h.A2, 6);
        // A full-scale 997 Hz tone in one channel reads −3.01 LUFS; 20 dB softer, −23.01.
        Assert.Equal(-3.01, LoudnessMeter.Integrated(Sine(997, 5, 32_768), Rate)!.Value, 1);
        var soft = Sine(997, 5, 3276.8);
        Assert.Equal(-23.01, LoudnessMeter.Integrated(soft, Rate)!.Value, 1);
        // Quiet stretches are gated out: five seconds of silence after it would lower it by 3 dB if they counted; only
        // the few blocks that straddle the end count (as the standard says), a little over a tenth of a dB.
        Assert.InRange(LoudnessMeter.Integrated(soft.Concat(new float[5 * Rate]).ToArray(), Rate)!.Value, -23.3, -23.0);
        // The same sound in two channels reads 3 dB louder than in one.
        var both = soft.SelectMany(x => new[] { x, x }).ToArray();
        Assert.Equal(-20.0, LoudnessMeter.Integrated(both, Rate, 2)!.Value, 1);
        Assert.Null(LoudnessMeter.Integrated(new float[2 * Rate], Rate));
    }

    [Fact]
    public void The_loudness_report_names_quiet_chapters_and_peaks_that_may_distort()
    {
        var sound = Shorts(Sine(997, 4, 1000).Concat(Sine(997, 4, 31_000)));
        var report = LoudnessMeter.Report(sound, Rate, 1, new[] { (0.0, 4.0, "Quiet part"), (4.0, 8.0, "Loud part") }, "Check");
        _output.WriteLine(report);
        var lines = report.Split('\n');
        string Line(string name) => lines.Single(l => l.Contains(name));
        Assert.Contains("quieter than the rest", Line("Quiet part"));
        Assert.DoesNotContain("than the rest", Line("Loud part"));
        Assert.Contains("may distort", Line("Loud part"));
        Assert.DoesNotContain("may distort", Line("Quiet part"));
        // The quiet part is gated out of the whole: it reads about as the loud part does (−3.5), not 3 dB under it.
        double Lufs(string line) => double.Parse(line.Split("LUFS")[0].Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).Last(), System.Globalization.CultureInfo.InvariantCulture);
        Assert.InRange(Lufs(Line("Whole video")), -4.0, -3.4);
        Assert.InRange(Lufs(Line("Loud part")), -3.6, -3.4);
        Assert.Contains("0:04  Loud part", report);
    }

    [Fact]
    public async Task Stems_and_a_loudness_report_are_saved_beside_the_sound_track()
    {
        var exporter = new RecordingExporter(_store, new VideoWriter(new ToneNarrator()));
        var c = new VideoComposition
        {
            Title = "Sound check",
            Canvas = new CanvasLayer { Resolution = "VGA", Fps = 15 },
            Voice = new VoiceLayer { Stems = true },
            Music = new MusicLayer { Style = "focused" },
            Scenes =
            {
                new Scene { Kind = SceneKind.Card, Title = "One", Chapter = "Welcome", Seconds = 2, Narration = "Hello there friends." },
                new Scene { Kind = SceneKind.Card, Title = "Two", Chapter = "The point", Seconds = 2, Narration = "Here is the point.",
                            Sounds = { new SceneSound { Effect = "hit", At = 0.2, Pan = -0.5 } } },
            },
        };
        var path = Path.Combine(_dir.Path, "Check.wav");
        await exporter.ExportAsync(new ExportRequest(_session, path, ExportFormat.Wav, false, Composition: c));
        static int Channels(byte[] wav) => BitConverter.ToInt16(wav, 22);
        Assert.Equal(2, Channels(File.ReadAllBytes(path)));                                // the pan made it stereo
        Assert.Equal(1, Channels(File.ReadAllBytes(Path.Combine(_dir.Path, "Check.voice.wav"))));
        Assert.Equal(1, Channels(File.ReadAllBytes(Path.Combine(_dir.Path, "Check.music.wav"))));
        Assert.Equal(2, Channels(File.ReadAllBytes(Path.Combine(_dir.Path, "Check.effects.wav"))));
        var report = File.ReadAllText(Path.Combine(_dir.Path, "Check.loudness.txt"));
        _output.WriteLine(report);
        Assert.Contains("Sound check", report);
        Assert.Contains("Welcome", report);
        Assert.Contains("The point", report);
        Assert.Contains("stereo", report);
        Assert.Empty(Directory.GetFiles(_dir.Path, "*.tmp"));
    }

    [Fact]
    public async Task A_video_with_sound_placed_left_and_right_has_a_stereo_sound_track()
    {
        var exporter = new RecordingExporter(_store, new VideoWriter(new ToneNarrator()));
        VideoComposition Made(double? pan) => new()
        {
            Canvas = new CanvasLayer { Resolution = "VGA", Fps = 15 },
            Scenes = { new Scene { Kind = SceneKind.Card, Title = "Hi", Seconds = 1.5, Sounds = { new SceneSound { Effect = "ding", At = 0.2, Pan = pan } } } },
        };
        static int Mp4Channels(byte[] mp4)
        {
            int at = mp4.AsSpan().IndexOf("mp4a"u8);
            Assert.True(at > 0);
            return (mp4[at + 20] << 8) | mp4[at + 21];
        }
        var stereo = Path.Combine(_dir.Path, "Stereo.mp4");
        await exporter.ExportAsync(new ExportRequest(_session, stereo, ExportFormat.Mp4, false, Composition: Made(0.7)));
        Assert.Equal(2, Mp4Channels(File.ReadAllBytes(stereo)));
        var mono = Path.Combine(_dir.Path, "Mono.mp4");
        await exporter.ExportAsync(new ExportRequest(_session, mono, ExportFormat.Mp4, false, Composition: Made(null)));
        Assert.Equal(1, Mp4Channels(File.ReadAllBytes(mono)));
        Assert.True(File.Exists(Path.Combine(_dir.Path, "Mono.loudness.txt")));
    }

    [Fact]
    public void Stereo_sound_is_sent_to_the_encoder_in_tenths_of_a_second()
    {
        var sound = new short[Rate * 2 * 2];   // two seconds, two channels
        int next = 0;
        var first = VideoWriter.SoundPiece(sound, ref next, 2)!;
        Assert.Equal(TimeSpan.Zero, first.Timestamp);
        Assert.Equal(TimeSpan.FromSeconds(0.1), first.Duration);
        var second = VideoWriter.SoundPiece(sound, ref next, 2)!;
        Assert.Equal(TimeSpan.FromSeconds(0.1), second.Timestamp);
        var ended = VideoWriter.CleanEnd(Shorts(Sine(440, 1, 8000).SelectMany(x => new[] { x, x }).Concat(new float[2 * Rate * 2])), Rate, channels: 2);
        Assert.Equal(0, ended.Length % 2);
        Assert.InRange(ended.Length / 2 / (double)Rate, 1.3, 1.5);                          // the quiet after it cut to 0.4 s
    }

    // ---- Speed ----

    [Fact]
    public void Voice_finishing_and_the_loudness_report_keep_up_with_long_videos()
    {
        // Ten minutes of voice-like sound (a voiced tone in syllables with some breath noise).
        var random = new Random(3);
        int n = 10 * 60 * Rate;
        var voice = new float[n];
        for (int i = 0; i < n; i++)
        {
            double t = i / (double)Rate, syllable = Math.Max(0, Math.Sin(2 * Math.PI * 3 * t));
            voice[i] = (float)((Math.Sin(2 * Math.PI * 180 * t) * 6000 + (random.NextDouble() - 0.5) * 800) * syllable);
        }
        var times = new List<(string Step, long Ms)>();
        var clock = Stopwatch.StartNew();
        void Time(string step, Action work)
        {
            clock.Restart();
            work();
            times.Add((step, clock.ElapsedMilliseconds));
        }
        Time("eq", () => VoicePolish.Eq(voice, Rate));
        Time("de-esser", () => VoicePolish.DeEss(voice, Rate));
        Time("compressor", () => VoicePolish.Compress(voice, Rate));
        Time("breaths and clicks", () => VoicePolish.QuietBreaths(voice, Rate));
        Time("gate", () => VoicePolish.Gate(voice, Rate));
        Time("limiter", () => TruePeak.Limit(voice, Rate));
        var shorts = Shorts(voice);
        Time("  of which loudness", () => LoudnessMeter.Segments(shorts, Rate));
        Time("  of which true peak", () => new TruePeak.Finder<short>(shorts, Rate).Peak(0, 600));
        string report = "";
        Time("loudness report", () => report = LoudnessMeter.Report(shorts, Rate, 1, new[] { (0.0, 300.0, "First half"), (300.0, 600.0, "Second half") }, null));
        foreach (var (step, ms) in times) _output.WriteLine($"{step}: {ms} ms for 10 minutes");
        _output.WriteLine(report);
        // Optimised (as the app runs): well under 20 s for ten minutes of sound, all steps on. Unoptimised test builds run far slower.
        bool optimised = typeof(LoudnessMeter).Assembly.GetCustomAttributes(typeof(DebuggableAttribute), false)
            .OfType<DebuggableAttribute>().All(d => !d.IsJITOptimizerDisabled);
        long total = times.Where(x => !x.Step.StartsWith(' ')).Sum(x => x.Ms);
        _output.WriteLine($"total {total} ms ({(optimised ? "optimised" : "unoptimised")} build)");
        Assert.True(total < (optimised ? 20_000 : 120_000), $"{total} ms");
        Assert.True(TruePeak.Decibels(TruePeak.Measure(shorts)) <= -0.95);
    }
}
