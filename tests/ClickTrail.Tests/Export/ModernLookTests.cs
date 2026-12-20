using System.Windows.Media;
using ClickTrail.Core.Model;
using ClickTrail.Core.Video;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>
/// The modern look: words timed to the voice itself, captions a few words at a time with the spoken word lit up,
/// titles that arrive word by word, glowing and dotted backdrops, an end screen, quiet sound effects and the blur of
/// a moving pointer.
/// </summary>
public sealed class ModernLookTests
{
    // ------------------------------------------------------------------ the voice's own timing

    /// <summary>A voice-like test sound: a buzz (with a little wobble) where speech is, silence elsewhere.</summary>
    private static PcmAudio Speech(params (double Start, double End)[] spoken)
    {
        const int rate = 16_000;
        double length = spoken.Max(s => s.End) + 0.3;
        var samples = new short[(int)(length * rate)];
        foreach (var (start, end) in spoken)
            for (int k = (int)(start * rate); k < (int)(end * rate); k++)
            {
                double t = k / (double)rate;
                samples[k] = (short)(9000 * Math.Sin(2 * Math.PI * 180 * t) * (0.6 + 0.4 * Math.Sin(2 * Math.PI * 4 * t)));
            }
        return new PcmAudio(rate, samples);
    }

    [Fact]
    public void The_voice_is_found_where_it_is_heard_and_short_dips_inside_it_are_ignored()
    {
        var spans = SpeechTiming.Voiced(Speech((0.3, 0.7), (0.76, 1.1), (1.6, 2.2)));
        Assert.Equal(2, spans.Count);                                     // the 60 ms dip is inside a word
        Assert.Equal(0.3, spans[0].Start, 1);
        Assert.Equal(1.1, spans[0].End, 1);
        Assert.Equal(1.6, spans[1].Start, 1);
        Assert.Equal(2.2, spans[1].End, 1);
        Assert.Empty(SpeechTiming.Voiced(new PcmAudio(16_000, new short[16_000])));
    }

    [Fact]
    public void Words_fall_where_the_voice_is_and_pauses_fall_between_them()
    {
        var voiced = new List<(double, double)> { (0.2, 1.0), (1.5, 2.3) };
        var words = SpeechTiming.Words("One two. Three four.", 2.5, voiced);
        Assert.Equal(new[] { "One", "two.", "Three", "four." }, words.Select(w => w.Text));
        Assert.Equal(0.2, words[0].Start, 6);
        Assert.Equal(1.0, words[1].End, 6);                               // the first sentence ends as the voice stops
        Assert.Equal(1.5, words[2].Start, 6);                             // and the second starts when it starts again
        Assert.Equal(2.3, words[3].End, 6);
        Assert.All(words.Zip(words.Skip(1)), p => Assert.True(p.Second.Start >= p.First.End - 1e-9));

        // Without the voice's timing, words share the whole time, longer words and pauses after full stops taking more.
        var even = SpeechTiming.Words("Go. Remember everything", 3);
        Assert.Equal(0, even[0].Start, 6);
        Assert.Equal(3, even[^1].End, 6);
        Assert.True(even[2].End - even[2].Start > even[0].End - even[0].Start);
    }

    [Theory]
    [InlineData("make", 1)]
    [InlineData("code", 1)]
    [InlineData("the", 1)]
    [InlineData("little", 2)]
    [InlineData("example", 3)]
    [InlineData("brush", 1)]
    [InlineData("2026", 4)]
    [InlineData("Paint,", 1)]
    public void Syllables_are_counted_from_the_written_word(string word, int syllables) =>
        Assert.Equal(syllables, SpeechTiming.Syllables(word));

    private static VideoComposition Spoken(string narration, CanvasLayer? canvas = null) => new()
    {
        Canvas = canvas ?? new CanvasLayer(),
        Scenes = { new Scene { Kind = SceneKind.Card, Title = "Words", Seconds = 1, Narration = narration, NarrationStart = 0.5 } },
    };

    [Fact]
    public void Captions_show_a_few_words_at_a_time_and_know_which_word_is_being_said()
    {
        var c = Spoken("Click the brush tool. Then draw a big round circle for the face, slowly.");
        var voiced = new Dictionary<int, IReadOnlyList<(double Start, double End)>> { [0] = new List<(double, double)> { (0.1, 1.3), (1.8, 4.6) } };
        var t = new CompositionTimeline(c, new Dictionary<int, double> { [0] = 4.8 }, null, voiced);
        var words = t.NarrationWords(0);
        Assert.Equal(0.6, words[0].Start, 6);                             // the narration starts 0.5 s into the scene

        var first = t.CaptionWordsAt(0.65)!.Value;
        Assert.Equal(new[] { "Click", "the", "brush", "tool." }, first.Words.Select(w => w.Text));   // a sentence ends a line
        Assert.Equal(0, first.Spoken);
        Assert.Equal(3, t.CaptionWordsAt(1.75)!.Value.Spoken);           // still there in the short pause after it
        var second = t.CaptionWordsAt(2.4)!.Value;
        Assert.Equal("Then", second.Words[0].Text);
        Assert.True(second.Words.Count <= 7 && second.Words.Sum(w => w.Text.Length + 1) <= 39 + 10);
        Assert.Null(t.CaptionWordsAt(0.2));                               // nothing before the voice starts
        Assert.Null(t.CaptionWordsAt(t.Duration - 0.01 + 10));            // nor after it is over

        // The subtitles file follows the same timing: the second sentence starts when the voice starts again.
        var srt = t.Subtitles(t.NarrationSeconds);
        Assert.Contains("00:00:02,300 --> ", srt);
    }

    [Fact]
    public void A_caption_line_does_not_end_on_a_small_word_that_leads_into_the_next()
    {
        var c = Spoken("Then drag from one corner to the other corner, and let go of the button there.");
        var t = new CompositionTimeline(c, new Dictionary<int, double> { [0] = 6 });
        var lines = new List<string>();
        for (double time = 0; time < t.Duration; time += 0.02)
            if (t.CaptionWordsAt(time) is { } words && string.Join(' ', words.Words.Select(w => w.Text)) is var line && (lines.Count == 0 || lines[^1] != line))
                lines.Add(line);
        Assert.Equal(new[] { "Then drag from one corner", "to the other corner,", "and let go of the button there." }, lines);
    }

    [Fact]
    public void Without_the_voice_timing_captions_and_subtitles_keep_their_old_timing()
    {
        var c = Spoken("One sentence here. Another one there.");
        var t = new CompositionTimeline(c, new Dictionary<int, double> { [0] = 4 });
        var srt = t.Subtitles(new Dictionary<int, double> { [0] = 4 });
        Assert.StartsWith("1\n00:00:00,500 --> 00:00:02,500\nOne sentence here.", srt);
        Assert.Equal("Another one there.", t.CaptionAt(3));
    }

    // ------------------------------------------------------------------ end screen, templates, sound

    [Fact]
    public void An_end_screen_lasts_long_enough_for_end_screen_links_and_is_only_for_one_card()
    {
        var c = new VideoComposition { Scenes = { new Scene { Kind = SceneKind.Card, Title = "Thanks", Seconds = 3, Layout = CardLayout.EndScreen } } };
        Assert.Equal(CompositionTimeline.EndScreenSeconds, new CompositionTimeline(c).Lengths[0], 6);
        Assert.Empty(c.Validate());
        c.Canvas.CardLayout = CardLayout.EndScreen;
        Assert.Contains(c.Validate(), p => p.Contains("closing card only"));
    }

    [Fact]
    public void The_modern_template_brings_its_look_its_sound_effects_and_an_end_screen_and_the_video_s_own_settings_win()
    {
        var json = "{\"schema\":\"clicktrail.video.v1\",\"title\":\"Paint basics\",\"template\":\"modern\",\"voice\":{\"pace\":0.9}," +
                   "\"scenes\":[{\"kind\":\"card\",\"title\":\"Hello\"}]}";
        var c = VideoComposition.FromJson(json, null, Array.Empty<VideoTemplate>());
        Assert.Equal((Backdrop.Mesh, true, true, CardAnimation.Words), (c.Canvas.Backdrop, c.Canvas.Captions, c.Canvas.CaptionWords, c.Canvas.CardAnimation));
        Assert.True(c.Voice.Effects);
        Assert.Equal(0.9, c.Voice.Pace, 6);
        Assert.Equal(CardLayout.EndScreen, c.Scenes[^1].Layout);
        Assert.Empty(c.Validate());

        var quiet = VideoComposition.FromJson(json.Replace("\"pace\":0.9", "\"effects\":false"), null, Array.Empty<VideoTemplate>());
        Assert.False(quiet.Voice.Effects);
    }

    [Fact]
    public void Sound_effects_whoosh_with_moving_transitions_and_pop_with_call_outs_and_only_when_asked_for()
    {
        var c = new VideoComposition
        {
            Canvas = { TransitionSeconds = 0.6 },
            Voice = { Effects = true, ClickSounds = false, Loudness = false },
            Scenes =
            {
                new Scene { Kind = SceneKind.Card, Title = "A", Seconds = 2 },
                new Scene { Kind = SceneKind.Card, Title = "B", Seconds = 2, Transition = TransitionKind.Slide,
                            Overlays = { new Overlay { Type = OverlayType.Callout, Start = 1.2, Text = "Here" } } },
                new Scene { Kind = SceneKind.Card, Title = "C", Seconds = 2, Transition = TransitionKind.Fade },
            },
        };
        var t = new CompositionTimeline(c);
        Assert.Empty(CompositionSound.EffectTimes(t, 0));
        Assert.Equal(new[] { CompositionSound.SoundEffect.Whoosh, CompositionSound.SoundEffect.Pop }, CompositionSound.EffectTimes(t, 1).Select(e => e.Effect));
        Assert.Empty(CompositionSound.EffectTimes(t, 2));                // a fade is quiet

        int rate = SoundTrack.SampleRate;
        foreach (var effect in new[] { CompositionSound.Whoosh(rate), CompositionSound.Pop(rate) })
            Assert.InRange(effect.Max(Math.Abs), 1200, 6000);             // heard, but well under the voice

        var with = CompositionSound.Mix(t, new Dictionary<int, PcmAudio>(), null);
        // The whoosh is loudest at the middle of the slide (2.3 s); the pop comes with the call-out (3.2 s).
        int Peak(short[] s, double from, double to) => s.Skip((int)(from * rate)).Take((int)((to - from) * rate)).Max(x => Math.Abs((int)x));
        Assert.True(Peak(with, 2.0, 2.6) > 800);
        Assert.True(Peak(with, 3.2, 3.3) > 800);
        Assert.Equal(0, Peak(with, 0, 1.9));
        c.Voice.Effects = false;
        Assert.Equal(0, CompositionSound.Mix(new CompositionTimeline(c), new Dictionary<int, PcmAudio>(), null).Max(x => Math.Abs((int)x)));
    }

    // ------------------------------------------------------------------ frames

    private static CanvasLayer FullHd() => new() { Resolution = "Full HD", Fps = 10, ProgressBar = false };

    private static async Task<byte[]> Frame(VideoComposition c, int index, CompositionTimeline? timeline = null)
    {
        using var r = new CompositionRenderer(timeline ?? new CompositionTimeline(c), new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>());
        return await r.RenderAsync(index);
    }

    private static (int B, int G, int R) Pixel(byte[] f, int x, int y) { int i = (y * 1920 + x) * 4; return (f[i], f[i + 1], f[i + 2]); }

    [Fact]
    public async Task A_mesh_backdrop_glows_in_the_accent_colour_and_dots_make_a_faint_grid()
    {
        VideoComposition Make(Backdrop b) => new VideoComposition
        {
            Canvas = FullHd(),
            Brand = { Accent = "#FF0000" },
            Scenes = { new Scene { Kind = SceneKind.Card, Title = " ", Seconds = 1 } },
        }.Also(c => c.Canvas.Backdrop = b);
        var plain = await Frame(Make(Backdrop.Gradient), 5);
        var mesh = await Frame(Make(Backdrop.Mesh), 5);
        var (_, _, redPlain) = Pixel(plain, 120, 80);
        var (_, _, redMesh) = Pixel(mesh, 120, 80);
        Assert.True(redMesh > redPlain + 40, $"a red glow in the top left: {redPlain} then {redMesh}");
        var dots = await Frame(Make(Backdrop.Dots), 5);
        // Along a row through the dots' centres, brightness rises and falls every 30 pixels.
        var row = Enumerable.Range(900, 120).Select(x => Pixel(dots, x, 525).G).ToList();
        Assert.True(row.Max() - row.Min() >= 8, "dots stand out from the background");
        Assert.Equal(Color.FromRgb(0, 255, 0), CompositionRenderer.HueShift(Color.FromRgb(255, 0, 0), 120));
    }

    [Fact]
    public async Task A_title_in_words_is_empty_at_first_and_complete_once_every_word_has_risen()
    {
        var c = new VideoComposition
        {
            Canvas = FullHd(),
            Scenes = { new Scene { Kind = SceneKind.Card, Title = "Draw a smiley face", Seconds = 3, Animation = CardAnimation.Words } },
        };
        long Bright(byte[] f) { long n = 0; for (int i = 0; i < f.Length; i += 4) if (f[i] > 200 && f[i + 1] > 200 && f[i + 2] > 200) n++; return n; }
        long early = Bright(await Frame(c, 1)), middle = Bright(await Frame(c, 7)), done = Bright(await Frame(c, 20));
        Assert.Equal(0, early);                                           // 0.1 s: no word yet
        Assert.InRange(middle, 1, done - 1);                              // 0.7 s: the first words, not the last
        Assert.True(done > 10_000);
        c.Scenes[0].Animation = CardAnimation.Rise;
        Assert.InRange(Bright(await Frame(c, 20)), done * 0.9, done * 1.1); // the same words in the end
    }

    [Fact]
    public async Task A_title_in_words_keeps_its_line_breaks_and_every_word()
    {
        var c = new VideoComposition
        {
            Canvas = FullHd(),
            Scenes = { new Scene { Kind = SceneKind.Card, Title = "Record once.\nShare a guide\nand a video.", Seconds = 3, Animation = CardAnimation.Words } },
        };
        static (long Count, int Top, int Bottom) Bright(byte[] f)
        {
            long n = 0;
            int top = int.MaxValue, bottom = -1;
            for (int i = 0; i < f.Length; i += 4)
                if (f[i] > 200 && f[i + 1] > 200 && f[i + 2] > 200)
                {
                    n++;
                    int row = i / 4 / 1920;
                    top = Math.Min(top, row);
                    bottom = Math.Max(bottom, row);
                }
            return (n, top, bottom);
        }
        var words = Bright(await Frame(c, 20));
        c.Scenes[0].Animation = CardAnimation.Rise;
        var whole = Bright(await Frame(c, 20));
        Assert.InRange(words.Count, whole.Count * 0.9, whole.Count * 1.1);                       // "Share" and "and" are there
        Assert.InRange(words.Bottom - words.Top, (whole.Bottom - whole.Top) * 0.9, (whole.Bottom - whole.Top) * 1.1); // on three lines
    }

    [Fact]
    public async Task Word_captions_light_up_the_word_being_said_in_the_accent_colour()
    {
        var c = Spoken("Click the brush tool.", FullHd());
        c.Canvas.Captions = true;
        c.Canvas.CaptionWords = true;
        c.Brand.Accent = "#00C853";
        var voiced = new Dictionary<int, IReadOnlyList<(double Start, double End)>> { [0] = new List<(double, double)> { (0, 2) } };
        var t = new CompositionTimeline(c, new Dictionary<int, double> { [0] = 2 }, null, voiced);
        // Counted in the caption strip at the bottom (the card's own accent line is higher up).
        static int Green(byte[] f) { int n = 0; for (int i = 1920 * 800 * 4; i < f.Length; i += 4) if (f[i + 1] > 170 && f[i + 2] < 60 && f[i] < 120) n++; return n; }
        var before = await Frame(c, 2, t);                                // 0.2 s: the voice has not started
        var during = await Frame(c, 8, t);                                // 0.8 s: "Click" is being said
        Assert.Equal(0, Green(before));
        Assert.True(Green(during) > 1500, "an accent pill behind the word");

    }

    [Fact]
    public async Task An_end_screen_leaves_room_for_two_videos_and_a_subscribe_button()
    {
        var c = new VideoComposition
        {
            Canvas = FullHd(),
            Brand = { Accent = "#FF0000" },
            Scenes = { new Scene { Kind = SceneKind.Card, Title = "Thanks for watching", Layout = CardLayout.EndScreen } },
        };
        var f = await Frame(c, 30);
        var background = Pixel(f, 20, 1000);
        // The middle of the round frame is tinted red; the two video frames are lighter than the background.
        double slotW = 1920 * 0.30, round = 1920 * 0.13, gap = 1920 * 0.05, left = 1920 * 0.085, middleY = 1080 * 0.58;
        var circle = Pixel(f, (int)(left + slotW + gap + round / 2), (int)middleY);
        Assert.True(circle.R > background.R + 30, "the subscribe frame is tinted");
        var video = Pixel(f, (int)(left + slotW * 0.2), (int)middleY);
        Assert.True(video.G > background.G, "the video frame is lighter than the background");
        var video2 = Pixel(f, (int)(left + slotW + gap + round + gap + slotW * 0.8), (int)middleY);
        Assert.True(video2.G > background.G);
    }

    [Fact]
    public async Task A_fast_moving_pointer_leaves_a_soft_blur_and_a_still_one_none()
    {
        VideoComposition Make(bool blur) => new()
        {
            Canvas = FullHd().Also(k => k.MotionBlur = blur),
            Scenes =
            {
                new Scene
                {
                    Kind = SceneKind.Card, Title = " ", Seconds = 3,
                },
            },
        };
        // A screen is needed for the pointer: an image scene on a plain picture.
        var dir = new TempDir();
        try
        {
            var png = System.IO.Path.Combine(dir.Path, "screen.png");
            var px = Enumerable.Repeat(unchecked((int)0xFFF0F0F0), 400 * 200).ToArray();
            var bmp = System.Windows.Media.Imaging.BitmapSource.Create(400, 200, 96, 96, PixelFormats.Bgra32, null, px, 400 * 4);
            using (var fs = File.Create(png))
            {
                var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
                enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
                enc.Save(fs);
            }
            VideoComposition Screen(bool blur)
            {
                var c = Make(blur);
                c.Scenes[0] = new Scene
                {
                    Kind = SceneKind.Image, Image = png, Seconds = 3, Transition = TransitionKind.Cut,
                    Overlays = { new Overlay { Type = OverlayType.Pointer, Start = 0.5, End = 0.9, X = 20, Y = 100, ToX = 380, ToY = 100 } },
                };
                return c;
            }
            static int Differ(byte[] a, byte[] b) { int n = 0; for (int i = 0; i < a.Length; i += 4) if (Math.Abs(a[i] - b[i]) > 6) n++; return n; }
            var withBlur = Screen(true);
            var without = Screen(false);
            var size = (Func<int, (int, int)?>)(_ => (400, 200));
            var moving1 = await Frame(withBlur, 7, new CompositionTimeline(withBlur, null, size));
            var moving0 = await Frame(without, 7, new CompositionTimeline(without, null, size));
            Assert.True(Differ(moving1, moving0) > 300, $"a blur behind the moving pointer: {Differ(moving1, moving0)} pixels");
            var still1 = await Frame(withBlur, 20, new CompositionTimeline(withBlur, null, size));
            var still0 = await Frame(without, 20, new CompositionTimeline(without, null, size));
            Assert.Equal(still0, still1);                                 // at rest the pointer is sharp
        }
        finally { dir.Dispose(); }
    }
}

internal static class TestExtensions
{
    public static T Also<T>(this T value, Action<T> change) { change(value); return value; }
}
