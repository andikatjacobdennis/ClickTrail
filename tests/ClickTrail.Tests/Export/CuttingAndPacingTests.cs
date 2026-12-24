using System.Diagnostics;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Model;
using ClickTrail.Core.Storage;
using ClickTrail.Core.Video;
using ClickTrail.Export;
using ClickTrail.Export.Ai;
using ClickTrail.Windows;
using Xunit;
using Xunit.Abstractions;

namespace ClickTrail.Tests.Export;

/// <summary>
/// Cutting and pacing: J-cuts and L-cuts, freeze frames, speed-ups, punch-ins, cuts on the beat, the cold open,
/// teaser and recap, the pacing and plain-language checks, rough cuts from a script, and retakes by sentence.
/// </summary>
public sealed class CuttingAndPacingTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly ITestOutputHelper _output;
    public CuttingAndPacingTests(ITestOutputHelper output) => _output = output;
    public void Dispose() => _dir.Dispose();

    /// <summary>"Speaks" a tone, a second per ten characters; each scene's voice at a pitch of its own.</summary>
    private sealed class ToneVoice : INarrator
    {
        public bool IsAvailable => true;
        IReadOnlyList<string> INarrator.Voices => new[] { "Test voice" };
        public Task<PcmAudio?> SpeakAsync(string text, string? voice, CancellationToken ct = default) => SpeakAsync(text, voice, 1, ct);
        public Task<PcmAudio?> SpeakAsync(string text, string? voice, double pace, CancellationToken ct) =>
            Task.FromResult<PcmAudio?>(Tone(Math.Max(1, text.Length / 10), 300 + text.Length * 7));
    }

    private static PcmAudio Tone(double seconds, double pitch, int rate = 22050, double level = 4000)
    {
        var s = new short[(int)(rate * seconds)];
        for (int i = 0; i < s.Length; i++) s[i] = (short)(level * Math.Sin(2 * Math.PI * pitch * i / rate));
        return new PcmAudio(rate, s);
    }

    private static VideoComposition Talk(params string[] narration) => new()
    {
        Title = "Cutting",
        Canvas = { Resolution = "VGA", Fps = 15, ProgressBar = false, Captions = true },
        Scenes = narration.Select(n => new Scene { Kind = SceneKind.Card, Title = "Part", Seconds = 0.5, Narration = n }).ToList(),
    };

    private static double Loudness(SoundSamples mix, int channels, double from, double to)
    {
        int rate = SoundTrack.SampleRate;
        int a = (int)(from * rate) * channels, b = Math.Min(mix.Length, (int)(to * rate) * channels);
        double sum = 0;
        for (int k = a; k < b; k++) sum += (double)mix[k] * mix[k];
        return Math.Sqrt(sum / Math.Max(1, b - a));
    }

    // ------------------------------------------------------------------ J-cuts and L-cuts

    [Fact]
    public void A_j_cut_starts_the_next_voice_over_the_picture_before_and_its_captions_follow()
    {
        var c = Talk("First words here.", "Second words here.");
        c.Scenes[1].VoiceEarly = 1;
        Assert.Empty(c.Validate());
        var spoken = new Dictionary<int, double> { [0] = 2, [1] = 2 };
        var t = new CompositionTimeline(c, spoken);
        Assert.Equal(-1, t.VoiceStart(1), 6);
        // The first picture stays on while its own voice ends, pauses, and the next voice begins.
        Assert.Equal(t.From(0.35 + 2 + c.Voice.Pause + 1), t.Lengths[0], 6);
        double early = t.Starts[1] - 0.5;
        Assert.Equal(0, t.At(early).Scene);
        Assert.Equal(("Second words here.", 1), t.CaptionPieceAt(early));
        Assert.Equal("First words here.", t.CaptionAt(1));
        // The second voice is heard before the second picture.
        var mix = CompositionSound.MixAll(t, new Dictionary<int, PcmAudio> { [0] = Tone(2, 300), [1] = Tone(2, 500) }, null, stems: true);
        Assert.True(Loudness(mix.Voice!, 1, early - 0.2, early + 0.2) > 500);
        Assert.True(Loudness(mix.Voice!, 1, t.Starts[1] - 1.5, t.Starts[1] - 1.1) < 50, "the pause between the voices stays quiet");
        // The cues in the caption files keep the second voice's time and speaker scene.
        var cue = CaptionFiles.Cues(t).Single(q => q.Text == "Second words here.");
        Assert.Equal(t.Starts[1] - 1, cue.Start, 3);
        Assert.Equal(1, cue.Scene);
    }

    [Fact]
    public void An_l_cut_carries_the_voice_over_the_next_picture_and_the_next_voice_waits()
    {
        var c = Talk("First words here.", "Second words here.");
        c.Scenes[0].VoiceCarry = 1;
        Assert.Empty(c.Validate());
        var t = new CompositionTimeline(c, new Dictionary<int, double> { [0] = 2, [1] = 2 });
        Assert.Equal(t.From(0.35 + 2 - 1), t.Lengths[0], 6);
        Assert.Equal(0.35 + 2 - t.Lengths[0] + c.Voice.Pause, t.VoiceStart(1), 6);
        Assert.Equal(("First words here.", 0), t.CaptionPieceAt(t.Starts[1] + 0.5));
        Assert.Equal(1, t.At(t.Starts[1] + 0.5).Scene);
        var mix = CompositionSound.MixAll(t, new Dictionary<int, PcmAudio> { [0] = Tone(2, 300), [1] = Tone(2, 500) }, null, stems: true);
        Assert.True(Loudness(mix.Voice!, 1, t.Starts[1] + 0.3, t.Starts[1] + 0.7) > 500, "the first voice carries on over the second picture");
        // Word-by-word captions follow the carried voice too.
        c.Canvas.CaptionWords = true;
        var words = new CompositionTimeline(c, new Dictionary<int, double> { [0] = 2, [1] = 2 }).CaptionWordsAndSceneAt(t.Starts[1] + 0.5);
        Assert.Equal(0, words!.Value.Scene);
    }

    [Fact]
    public void J_and_l_cuts_that_cannot_work_are_found_before_rendering()
    {
        var c = Talk("One.", "Two.", "Three.");
        c.Scenes[0].VoiceEarly = 1;
        c.Scenes[2].VoiceCarry = 1;
        c.Scenes[1].VoiceCarry = 1;
        c.Scenes[2].VoiceEarly = 9;
        c.Scenes.Add(new Scene { Kind = SceneKind.Card, Title = "Quiet", VoiceEarly = 1 });
        var problems = string.Join("\n", c.Validate());
        _output.WriteLine(problems);
        Assert.Contains("Scene 1: the first scene has no scene before it", problems);
        Assert.Contains("Scene 3: \"voiceEarly\" must be 0 to 5 seconds.", problems);
        Assert.Contains("Scene 4: \"voiceEarly\" needs narration", problems);
        c.Scenes[2].VoiceEarly = 1;
        Assert.Contains("Scene 3: the scene before carries its voice over this one", string.Join("\n", c.Validate()));
        c.Scenes.RemoveAt(3);
        Assert.Contains("Scene 3: the last scene has no scene after it", string.Join("\n", c.Validate()));
    }

    // ------------------------------------------------------------------ the scene's clock

    [Fact]
    public void A_freeze_stops_the_action_and_everything_after_it_comes_later()
    {
        var s = new Scene { Freezes = { new FreezeFrame { At = 2, Seconds = 3, Text = "This is the menu." } } };
        var clock = SceneClock.For(s)!;
        Assert.Equal(1, clock.Action(1), 9);
        Assert.Equal(2, clock.Action(2.5), 9);
        Assert.Equal(2, clock.Action(4.9), 9);
        Assert.Equal(3, clock.Action(6), 9);
        Assert.Equal(2, clock.Seen(2), 9);              // the freeze starts at its moment
        Assert.Equal(8, clock.Seen(5), 9);
        Assert.Equal(0, clock.Rate(3), 9);
        Assert.Equal(1, clock.Rate(6), 9);
        Assert.Equal(0.5, clock.FrozenAt(2.5)!.Value.Since, 9);
        Assert.Null(clock.FrozenAt(5.5));
        // The scene waits for an overlay after the freeze, and for the whole freeze.
        var c = new VideoComposition { Scenes = { s } };
        s.Kind = SceneKind.Card;
        s.Title = "Frozen";
        s.Seconds = 1;
        s.Overlays.Add(new Overlay { Type = OverlayType.Text, Text = "Later", Start = 4, End = 5 });
        Assert.Empty(c.Validate());
        var t = new CompositionTimeline(c);
        Assert.Equal(8, t.Lengths[0], 6);
        Assert.Equal(3, t.ActionTime(0, 6), 9);
        Assert.Equal(7, t.SeenTime(0, 4), 9);
    }

    [Fact]
    public void A_speed_up_eases_in_and_out_and_saves_time()
    {
        var up = new SpeedUp { Start = 2, End = 10, Rate = 4 };
        var clock = SceneClock.For(new Scene { SpeedUps = { up } })!;
        double seenEnd = clock.Seen(10);
        _output.WriteLine($"8 s of action at 4× with 1 s ramps takes {seenEnd - 2:0.000} s to watch");
        Assert.InRange(seenEnd - 2, 2.3, 2.7);                     // 6 s at 4× plus two eased ramps
        Assert.Equal(4, clock.Rate(clock.Seen(6)), 6);
        // The speed changes smoothly: no jump bigger than a small step from frame to frame.
        double last = clock.Rate(0), worst = 0;
        for (double x = 0; x < seenEnd + 1; x += 1 / 30.0) { double r = clock.Rate(x); worst = Math.Max(worst, Math.Abs(r - last)); last = r; }
        Assert.True(worst < 0.6, $"the speed jumped by {worst:0.00} in one frame");
        for (double a = 0; a < 14; a += 0.37) Assert.Equal(a, clock.Action(clock.Seen(a)), 6);
        // Without a ramp it jumps straight to speed.
        var sudden = SceneClock.For(new Scene { SpeedUps = { new SpeedUp { Start = 2, End = 10, Rate = 4, Ramp = 0 } } })!;
        Assert.Equal(4, sudden.Rate(2.01), 6);
        Assert.Equal(4, sudden.Seen(10), 6);
        // A clip shown from part way in starts its action there.
        var clip = SceneClock.For(new Scene { ActionFrom = 3 })!;
        Assert.Equal(3, clip.Action(0), 9);
        Assert.Equal(0, clip.Seen(3), 9);
    }

    [Fact]
    public void Clicks_and_keys_are_heard_when_they_are_seen()
    {
        var c = new VideoComposition
        {
            Canvas = { Resolution = "VGA", Fps = 15 },
            Scenes =
            {
                new Scene
                {
                    Kind = SceneKind.Card, Title = "Click", Seconds = 10,
                    Overlays = { new Overlay { Type = OverlayType.Ripple, Start = 5, X = 10, Y = 10 } },
                    Freezes = { new FreezeFrame { At = 2, Seconds = 3 } },
                },
            },
        };
        var t = new CompositionTimeline(c);
        var mix = CompositionSound.MixAll(t, new Dictionary<int, PcmAudio>(), null, stems: true);
        Assert.True(Loudness(mix.Effects!, mix.Channels, 7.95, 8.1) > 30, "the click is heard 3 s later, after the freeze");
        Assert.True(Loudness(mix.Effects!, mix.Channels, 4.95, 5.1) < 5);
        var cues = CaptionFiles.Cues(t, soundCues: true);
        Assert.Equal(8, cues.Single(q => q.Text == "[click]").Start, 3);
    }

    private string Screen()
    {
        var png = Path.Combine(_dir.Path, "screen.png");
        if (File.Exists(png)) return png;
        int w = 800, h = 450;
        var px = new int[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                px[y * w + x] = (x / 40 + y / 40) % 2 == 0 ? unchecked((int)0xFFEEEEEE) : unchecked((int)0xFF3355AA);
        var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4);
        using var fs = File.Create(png);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        enc.Save(fs);
        return png;
    }

    [Fact]
    public async Task Frozen_frames_hold_still_with_a_call_out_and_a_speed_up_shows_its_badge()
    {
        var c = new VideoComposition
        {
            Canvas = { Resolution = "VGA", Fps = 15, ProgressBar = false },
            Scenes =
            {
                new Scene
                {
                    Kind = SceneKind.Image, Image = Screen(), Seconds = 2,
                    Overlays = { new Overlay { Type = OverlayType.Pointer, Start = 0, End = 4, X = 100, Y = 100, ToX = 600, ToY = 300 } },
                    Freezes = { new FreezeFrame { At = 1, Seconds = 2, Text = "Here is the button.", X = 400, Y = 200 } },
                    SpeedUps = { new SpeedUp { Start = 2, End = 4, Rate = 4 } },
                },
            },
        };
        Assert.Empty(c.Validate());
        var t = new CompositionTimeline(c);
        using var r = new CompositionRenderer(t, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>());
        // During the freeze (seen 1 to 3 s) the frames are the same once the flash has passed.
        var a = await r.RenderAsync(23);
        var b = await r.RenderAsync(40);
        Assert.Equal(a, b);
        var moving = await r.RenderAsync(10);
        Assert.NotEqual(a, moving);
        // The badge sits at the top right during the speed-up, in the accent colour, and not before.
        bool Accent(byte rr, byte g, byte bb) => rr > 200 && g > 150 && bb < 90;
        int Top(byte[] f) { int n = 0; for (int y = 10; y < 90; y++) for (int x = 480; x < 640; x++) { int i = (y * 640 + x) * 4; if (Accent(f[i + 2], f[i + 1], f[i])) n++; } return n; }
        double fast = t.SeenTime(0, 3);
        Assert.True(Top(await r.RenderAsync((int)(fast * 15))) > 20, "the 4× badge");
        Assert.Equal(0, Top(moving));
    }

    [Fact]
    public void A_punch_in_jumps_closer_on_its_moment_and_keeps_the_focus_in_view()
    {
        var c = new VideoComposition
        {
            Scenes = { new Scene { Kind = SceneKind.Image, Image = "x.png", PunchIn = new PunchIn { Scale = 1.25, At = 1, X = 700, Y = 100 } } },
        };
        var t = new CompositionTimeline(c);
        var before = t.Camera(0, 0.9, 800, 450, null);
        var after = t.Camera(0, 1.0, 800, 450, null);
        Assert.Equal(new ViewRect(0, 0, 800, 450), before);
        Assert.Equal(640, after.Width, 6);
        Assert.Equal(360, after.Height, 6);
        Assert.Equal(160, after.X, 6);                 // as far right as it goes, round x = 700
        Assert.Equal(0, after.Y, 6);
        c.Scenes[0].PunchIn!.Scale = 3;
        Assert.Contains("a punch-in's \"scale\" must be 1.02 to 2", string.Join("\n", c.Validate()));
    }

    // ------------------------------------------------------------------ cuts on the beat

    [Fact]
    public void Cuts_land_on_the_beat_of_the_music()
    {
        var c = Talk("A first line of words.", "Then the second line.", "And a third one here.");
        c.Music = new MusicLayer { Style = "calm" };
        c.Canvas.CutsOnBeat = true;
        Assert.Empty(c.Validate());
        var spoken = new Dictionary<int, double> { [0] = 2.1, [1] = 1.7, [2] = 2.3 };
        var off = DeliveryPresets.Copy(c);
        off.Canvas.CutsOnBeat = false;
        var plain = new CompositionTimeline(off, spoken);
        var t = new CompositionTimeline(c, spoken);
        for (int i = 1; i < 3; i++)
        {
            // On the picture nearest to the beat, and never before the scene is done.
            Assert.InRange(Math.Abs(t.Starts[i] - 0.75 * Math.Round(t.Starts[i] / 0.75)), 0, 0.5 / 15 + 1e-6);
            Assert.Equal(Math.Round(t.Starts[i] * 15), t.Starts[i] * 15, 6);
            Assert.InRange(t.Lengths[i - 1] - plain.Lengths[i - 1], 0, 0.75 + 0.5 / 15);
        }
        // A scene's own style counts from where its run of scenes begins.
        c.Scenes[1].Music = "upbeat";
        c.Scenes[2].Music = "upbeat";
        var own = new CompositionTimeline(c, spoken);
        double run = own.Starts[2] - own.Starts[1];
        Assert.InRange(Math.Abs(run - 0.5 * Math.Round(run / 0.5)), 0, 0.5 / 15 + 1e-6);
        // With no music to follow it is a problem.
        c.Music = null;
        c.Scenes[1].Music = c.Scenes[2].Music = null;
        Assert.Contains("\"canvas.cutsOnBeat\" needs music", string.Join("\n", c.Validate()));
    }

    [Fact]
    public void The_beat_of_recorded_music_is_found()
    {
        // A soft hum with a knock every 0.6 s (100 beats a minute), the first at 0.25 s.
        int rate = 22050;
        var s = new short[rate * 30];
        for (int i = 0; i < s.Length; i++) s[i] = (short)(400 * Math.Sin(2 * Math.PI * 220 * i / (double)rate));
        for (double at = 0.25; at < 30; at += 0.6)
            for (int k = 0; k < rate / 20; k++)
            {
                int i = (int)(at * rate) + k;
                if (i < s.Length) s[i] += (short)(12000 * Math.Exp(-k / (rate / 100.0)) * Math.Sin(2 * Math.PI * 90 * k / rate));
            }
        var watch = Stopwatch.StartNew();
        var beat = Beats.Find(new PcmAudio(rate, s));
        _output.WriteLine($"found {beat} in {watch.ElapsedMilliseconds} ms");
        Assert.NotNull(beat);
        Assert.Equal(0.6, beat!.Value.Seconds, 2);
        Assert.InRange(beat.Value.Origin % beat.Value.Seconds, 0.23, 0.28);
        Assert.True(watch.ElapsedMilliseconds < 1500);
        // Steady noise has no beat.
        var random = new Random(3);
        Assert.Null(Beats.Find(new PcmAudio(rate, Enumerable.Range(0, rate * 20).Select(_ => (short)random.Next(-3000, 3000)).ToArray())));
        Assert.Equal(0.75, Beats.OfStyle("calm"));
        Assert.Equal(0.5, Beats.OfStyle("Upbeat"));
        Assert.Null(Beats.OfStyle("none"));
        Assert.Equal(3, Beats.Next(2.6, 0, 0.75), 9);
        Assert.Equal(2.25, Beats.Next(2.25, 0, 0.75), 9);
    }

    // ------------------------------------------------------------------ cold open, recap, teaser

    private static VideoComposition Lesson() => new()
    {
        Title = "Saving files",
        Canvas = { Resolution = "VGA", Fps = 15, ProgressBar = false },
        Scenes =
        {
            new Scene { Kind = SceneKind.Card, Role = "intro", Title = "Saving files", Seconds = 2 },
            new Scene { Kind = SceneKind.Card, Title = "Open the menu", Chapter = "The menu", Seconds = 2, Narration = "Open the menu." },
            new Scene { Kind = SceneKind.Card, Title = "Pick Save", Seconds = 4, Narration = "Pick Save.", Overlays = { new Overlay { Type = OverlayType.Text, Text = "Save", Start = 2.5 } } },
            new Scene { Kind = SceneKind.Card, Title = "Name it", Chapter = "Naming", Seconds = 2, Narration = "Give it a name." },
            new Scene { Kind = SceneKind.Card, Role = "outro", Title = "Thanks", Seconds = 2 },
        },
    };

    [Fact]
    public void A_cold_open_shows_the_best_moment_first_and_scenes_keep_their_numbers()
    {
        var c = Lesson();
        c.ColdOpen = new ColdOpen { Scene = 3, From = 2, Seconds = 3 };
        c.Recap = new RecapCard();
        Assert.Empty(c.Validate());
        var notes = new List<string>();
        var made = Restructure.Apply(c, notes);
        Assert.Equal(7, made.Scenes.Count);
        var hook = made.Scenes[0];
        Assert.Equal(3, hook.Number);
        Assert.Equal(2, hook.ActionFrom);
        Assert.Null(hook.Narration);
        Assert.True(hook.NoRecording);
        Assert.Equal("Coming up", hook.Label);
        Assert.Equal("Coming up", hook.Chapter);
        Assert.Equal(TransitionKind.Fade, made.Scenes[1].Transition);
        Assert.Equal(new[] { 1, 2, 3, 4 }, made.Scenes.Skip(1).Take(4).Select(s => s.Number!.Value));
        // The recap: before the outro, the chapters one at a time.
        var recap = made.Scenes[5];
        Assert.Equal("What you learned", recap.Title);
        Assert.Equal(new[] { "The menu", "Naming" }, recap.Points.Select(p => p.Text));
        Assert.Equal("outro", made.Scenes[6].Role);
        Assert.Contains("The video opens on 3 s of scene 3 as a hook.", notes);
        // The hook is cut at its length, and shows the scene from its moment: the text overlay at 2.5 s is there at 0.5 s.
        var t = new CompositionTimeline(made, new Dictionary<int, double> { [2] = 1, [3] = 1, [4] = 1 });
        Assert.Equal(3, t.Lengths[0], 6);
        Assert.Equal(2.5, t.ActionTime(0, 0.5), 9);
        Assert.True(t.OverlayOpacity(0, made.Scenes[0].Overlays[0], t.ActionTime(0, 0.7)) > 0);
        // The original is left as it was.
        Assert.Equal(5, c.Scenes.Count);
        Assert.NotNull(c.ColdOpen);
        // Problems.
        c.ColdOpen = new ColdOpen { Scene = 9, Narration = true, From = 1 };
        var problems = string.Join("\n", c.Validate());
        Assert.Contains("\"coldOpen.scene\" must be one of the scenes, 1 to 5.", problems);
        Assert.Contains("\"coldOpen.narration\" can only be kept", problems);
        c.ColdOpen = null;
        c.Scenes[3].Chapter = null;
        Assert.Contains("\"recap\" is made from the chapter names", string.Join("\n", c.Validate()));
    }

    [Fact]
    public void Each_chapter_can_end_with_its_own_key_terms()
    {
        var c = Lesson();
        c.Scenes[1].Narration = "Open the menu. The menu bar holds every command.";
        c.Scenes[2].Narration = "Pick Save. A shortcut is quicker.";
        c.Scenes[3].Narration = "Give it a name. The menu bar again, and a file name.";
        c.Terms = new()
        {
            new KeyTerm { Term = "file name", Meaning = "what the file is called" },
            new KeyTerm { Term = "menu bar", Meaning = "the row of menus at the top" },
            new KeyTerm { Term = "shortcut", Meaning = "keys that do it at once" },
            new KeyTerm { Term = "never said", Meaning = "not in the words" },
        };
        c.Recap = new RecapCard { Chapters = true };
        Assert.Empty(c.Validate());
        var notes = new List<string>();
        var made = Restructure.Apply(c, notes);
        // intro, The menu (2 scenes), its key terms, Naming, its key terms, the video's recap, the outro.
        Assert.Equal(new[] { "Saving files", "Open the menu", "Pick Save", "Key terms", "Name it", "Key terms", "What you learned", "Thanks" },
            made.Scenes.Select(s => s.Title));
        var first = made.Scenes[3];
        Assert.Equal("The menu", first.Subtitle);
        Assert.Null(first.Chapter);   // part of its chapter, not a chapter of its own
        Assert.True(first.NoRecording);
        // In the order first said; a term said again in a later chapter is not listed again there.
        Assert.Equal(new[] { "menu bar: the row of menus at the top", "shortcut: keys that do it at once" }, first.Points.Select(p => p.Text));
        Assert.Equal(new[] { "file name: what the file is called" }, made.Scenes[5].Points.Select(p => p.Text));
        Assert.Contains("A card with the key terms ends 2 chapters.", notes);

        // Said aloud, the card has words of its own and its points follow them.
        c.Recap.Say = true;
        var said = Restructure.Apply(c).Scenes[3];
        Assert.Equal("The key terms in The menu: menu bar and shortcut.", said.Narration);
        Assert.All(said.Points, p => Assert.Null(p.Start));

        c.Terms = null;
        Assert.Contains("\"recap.chapters\" lists each chapter's key terms", string.Join("\n", c.Validate()));
    }

    [Fact]
    public void Your_recordings_still_find_their_scenes_after_a_cold_open()
    {
        var folder = Path.Combine(_dir.Path, "voice");
        Directory.CreateDirectory(folder);
        using (var fs = File.Create(Path.Combine(folder, "scene-02.wav"))) PcmAudio.WriteWav(fs, Tone(3, 440).Samples, 22050, 1);
        var c = Lesson();
        c.Voice.Recordings = folder;
        c.ColdOpen = new ColdOpen { Scene = 2, Seconds = 2, Narration = true };
        var made = Restructure.Apply(c);
        Assert.Equal(made.Scenes[0].Number, 2);
        Assert.Equal(Path.Combine(folder, "scene-02.wav"), made.RecordingFor(0));   // the hook keeps the words of scene 2
        Assert.Equal(Path.Combine(folder, "scene-02.wav"), made.RecordingFor(2));   // and scene 2 itself, now third
        Assert.Null(made.RecordingFor(1));
        c.ColdOpen.Narration = false;
        Assert.Null(Restructure.Apply(c).RecordingFor(0));
    }

    [Fact]
    public void A_teaser_is_cut_from_the_chapters()
    {
        var c = Lesson();
        var notes = new List<string>();
        var teaser = Teaser.Cut(c, 2.5, notes);
        Assert.Equal(new[] { "Saving files", "Open the menu", "Name it", "Watch the full lesson" }, teaser.Scenes.Select(s => s.Title));
        Assert.Equal(new[] { "The menu", "Naming" }, teaser.Scenes.Skip(1).Take(2).Select(s => s.Label));
        Assert.All(teaser.Scenes, s => Assert.Null(s.Narration));
        Assert.False(teaser.Canvas.Captions);
        Assert.Equal("upbeat", teaser.Music!.Style);
        Assert.Contains("A teaser of 2 chapters, 2.5 s each.", notes);
        var t = new CompositionTimeline(teaser);
        Assert.Equal(t.From(2.5), t.Lengths[1], 6);
        Assert.InRange(t.Duration, 9, 10);
        c.Scenes.ForEach(s => s.Chapter = null);
        Assert.Throws<InvalidDataException>(() => Teaser.Cut(c));
    }

    [Fact]
    public async Task A_video_with_a_cold_open_recap_and_freeze_renders_whole()
    {
        var store = new FileRecordingStore(Path.Combine(_dir.Path, "store"));
        var session = new RecordingSession { Id = Guid.NewGuid(), StartedAt = DateTimeOffset.Now, Title = "Lesson" };
        store.Create(session);
        var c = Lesson();
        c.ColdOpen = new ColdOpen { Scene = 3, From = 2, Seconds = 2 };
        c.Recap = new RecapCard { PointSeconds = 0.6 };
        c.Scenes[2].Freezes.Add(new FreezeFrame { At = 1, Seconds = 1, Text = "Look here." });
        c.Scenes[3].VoiceEarly = 0.5;
        var result = await new RecordingExporter(store, new VideoWriter(new ToneVoice()) { CacheFolder = null })
            .ExportAsync(new ExportRequest(session, Path.Combine(_dir.Path, "Lesson.mp4"), ExportFormat.Mp4, false,
                new VideoOptions { Resolution = "VGA", FramesPerSecond = 15 }, Composition: c));
        _output.WriteLine(result.Note ?? "");
        Assert.Contains("The video opens on 2 s of scene 3 as a hook.", result.Note);
        var tracks = Mp4Pieces.Read(result.OutputPath);
        double video = tracks.Single(x => x.Handler == "vide").Seconds;
        Assert.InRange(tracks.Single(x => x.Handler == "soun").Seconds, video - 0.3, video + 0.3);
        Assert.Contains("Coming up", File.ReadAllText(Path.ChangeExtension(result.OutputPath, ".chapters.txt")));
    }

    // ------------------------------------------------------------------ checks

    [Fact]
    public void The_pacing_check_finds_still_pictures_a_long_intro_silences_and_places_for_a_break()
    {
        var c = new VideoComposition
        {
            Voice = { WordsPerMinute = 150 },
            Scenes =
            {
                new Scene { Kind = SceneKind.Card, Role = "intro", Title = "Hello", Seconds = 25 },
                new Scene { Kind = SceneKind.Card, Title = "Long", Chapter = "Part", Seconds = 50, Narration = "Words here. More words." },
                new Scene { Kind = SceneKind.Card, Title = "Next", Seconds = 3, Narration = "One two three four five six seven eight nine ten." },
            },
        };
        var t = new CompositionTimeline(c, new Dictionary<int, double> { [1] = 2, [2] = 1.5 });
        var notes = Pacing.Check(t);
        foreach (var n in notes) _output.WriteLine($"{n.Kind}: {n.Text}");
        Assert.Contains(notes, n => n.Kind == "intro" && n.Text.Contains("starts 25 s in"));
        Assert.Contains(notes, n => n.Kind == "still" && n.Scene == 1);
        Assert.Contains(notes, n => n.Kind == "silence" && n.Text.Contains("Nobody speaks for"));
        Assert.Contains(notes, n => n.Kind == "break" && n.Text.Contains("Nothing new appears for"));
        // Without a target nothing is said about the pace; with one, scenes far from it are.
        Assert.DoesNotContain(notes, n => n.Kind == "pace" && n.Scene == 1);
        c.Scenes[1].Narration = string.Join(' ', Enumerable.Repeat("word", 20));
        var paced = Pacing.Check(new CompositionTimeline(c, new Dictionary<int, double> { [1] = 4, [2] = 4 }));
        Assert.Contains(paced, n => n.Kind == "pace" && n.Text.Contains("300 words a minute") && n.Text.Contains("\"pace\": 0.50"));
        // A countdown is quiet on purpose.
        c.Scenes[1].Countdown = 10;
        Assert.DoesNotContain(Pacing.Check(new CompositionTimeline(c, new Dictionary<int, double> { [1] = 2, [2] = 1.5 })), n => n.Kind == "silence");
        Assert.Equal(4, Pacing.ReadingSeconds(string.Join(' ', Enumerable.Repeat("w", 10)), 150), 6);
    }

    [Fact]
    public void Plain_language_flags_long_sentences_hard_words_and_idioms()
    {
        var notes = PlainLanguage.Check("We will utilize the menu. It is a piece of cake under the hood. " +
            "This sentence just keeps on going and going with far too many words for anybody to follow it when they hear it only once.").ToList();
        foreach (var n in notes) _output.WriteLine($"{n.Kind}: {n.Text}");
        Assert.Contains(notes, n => n.Kind == "word" && n.Text.StartsWith("\"utilize\": \"use\""));
        Assert.Contains(notes, n => n.Kind == "idiom" && n.Text.Contains("piece of cake"));
        Assert.Contains(notes, n => n.Kind == "idiom" && n.Text.Contains("under the hood"));
        Assert.Contains(notes, n => n.Kind == "long" && n.Text.Contains("a sentence of 24 words"));
        Assert.Empty(PlainLanguage.Check("Click Save. Then type a name and press Enter."));
        var c = Talk("Fine words.", "Let us utilize it.");
        Assert.Equal("Scene 2: \"utilize\": \"use\" is plainer.", Assert.Single(PlainLanguage.Check(c)).Text);
    }

    [Fact]
    public void A_rough_cut_is_made_from_a_written_script()
    {
        var script = "# Saving your work\n\nToday you will learn to save a file. It takes a minute.\n\n## The menu\n\n" +
                     "Open the File menu at the top left.\nThen choose Save.\n\n## Naming\n\nType a name and press Enter.";
        var c = RoughCut.FromScript(script, wordsPerMinute: 120);
        Assert.Empty(c.Validate());
        Assert.Equal("Saving your work", c.Title);
        Assert.Equal(new[] { "Saving your work", "Today you will learn to save a file", "The menu", "Open the File menu at the top left", "Naming", "Type a name and press Enter", "Thanks for watching" },
            c.Scenes.Select(s => s.Title));
        Assert.Equal("Open the File menu at the top left. Then choose Save.", c.Scenes[3].Narration);
        Assert.Equal(new string?[] { null, null, "The menu", null, "Naming", null, null }, c.Scenes.Select(s => s.Chapter));
        // Timed by reading speed: 10 words at 120 a minute is 5 s, and a moment more.
        Assert.Equal(6.3, c.Scenes[3].Seconds, 6);                // 11 words
        Assert.Equal(120, c.Voice.WordsPerMinute);
        Assert.Throws<InvalidDataException>(() => RoughCut.FromScript("  "));
        Assert.Throws<InvalidDataException>(() => RoughCut.FromScript("# Only a heading"));
    }

    [Fact]
    public void The_check_tool_reports_problems_length_pace_and_plain_language()
    {
        var studio = new VideoStudio(new VideoWriter(new ToneVoice()) { CacheFolder = null });
        var c = Lesson();
        c.Scenes[1].Narration = "Let us utilize the menu.";
        c.Recap = new RecapCard();
        var report = studio.Check(c, measure: false);
        _output.WriteLine(report);
        Assert.StartsWith("Length: about 0 min", report);
        Assert.Contains("Plain language:\n• Scene 2: \"utilize\"", report);
        Assert.Contains("Pace: nothing to change.", report);
        c.Scenes[1].VoiceCarry = 9;
        Assert.StartsWith("Problems to fix:\n• Scene 2: \"voiceCarry\" must be 0 to 5 seconds.", studio.Check(c, measure: true));
    }

    [Fact]
    public void The_check_tool_writes_every_finding_with_a_still_to_one_page()
    {
        var studio = new VideoStudio(new VideoWriter(new ToneVoice()) { CacheFolder = null });
        var c = Lesson();
        c.Scenes.Insert(2, new Scene { Kind = SceneKind.Code, Title = "Mail.cs", Language = "csharp", Seconds = 3, Narration = "Send it.",
            Code = "var to = \"priya.sharma@gmail.com\";\nSend(to;" });
        var folder = Path.Combine(Path.GetTempPath(), "ClickTrail-checkpage-" + Guid.NewGuid().ToString("N"));
        try
        {
            var page = Path.Combine(folder, "checks.html");
            var report = studio.Check(c, measure: false, page: page);
            _output.WriteLine(report);
            Assert.Contains("\nPrivate details:\n• Scene 3, code: an e-mail address (priya.…) is shown.", report);
            Assert.Contains("\nCode:\n• Scene 3, code, line 2: a \"(\" is never closed: a \")\" is missing.", report);
            Assert.EndsWith("All checks, with a still for each, are on " + page + "\n", report);
            var html = File.ReadAllText(page);
            Assert.StartsWith("<!DOCTYPE html>", html);
            Assert.Contains("<h1>Checks before rendering</h1>", html);
            Assert.Contains("<a href=\"#s0\" class=\"ok\">Pace <b>✓</b></a>", html);
            // Each finding of scene 3 has a still of that scene, and the page loads nothing from elsewhere.
            Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(html, "<img src=\"data:image/jpeg;base64,[A-Za-z0-9+/=]{200,}\" alt=\"The video at 0:0\\d · scene 3\">").Count);
            Assert.DoesNotContain("http", html);
            Assert.Contains("priya.…", html);
            Assert.DoesNotContain("sharma@", html);
            Assert.Throws<ArgumentException>(() => studio.Check(c, measure: false, page: Path.Combine(folder, "checks.txt")));
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }

    // ------------------------------------------------------------------ retakes

    private string Wav(string folder, string name, PcmAudio audio)
    {
        var path = Path.Combine(folder, name);
        using var fs = File.Create(path);
        PcmAudio.WriteWav(fs, audio.Samples, audio.SampleRate, 1);
        return path;
    }

    [Fact]
    public void The_best_take_of_each_sentence_is_kept_and_the_sentences_joined()
    {
        var folder = Path.Combine(_dir.Path, "takes");
        Directory.CreateDirectory(folder);
        var silence = new short[2205];
        PcmAudio Padded(PcmAudio a) => new(a.SampleRate, silence.Concat(a.Samples).Concat(silence).ToArray());
        Wav(folder, "scene-02-1.wav", Padded(Tone(1.2, 300, level: 32767)));              // clipped
        Wav(folder, "scene-02-1-take2.wav", Padded(Tone(1.2, 300)));                       // clean
        Wav(folder, "scene-02-2.wav", Padded(Tone(0.8, 400)));
        Wav(folder, "scene-03.wav", Tone(1, 300));
        var parts = Retakes.Find(folder, 2);
        Assert.Equal(new[] { 1, 2 }, parts.Select(p => p.Sentence));
        Assert.Equal(2, parts[0].Takes.Count);
        var notes = new List<string>();
        var kept = Retakes.Choose(parts, "Open the menu. Pick Save.", path => PcmAudio.FromWav(File.ReadAllBytes(path)), 2, notes);
        Assert.Equal("Scene 2: take 2 of sentence 1 kept from 2 takes.", Assert.Single(notes));
        Assert.True(kept[0].Samples.Max() < 5000, "the clean take");
        var joined = Retakes.Join(kept);
        _output.WriteLine($"joined: {joined.Seconds:0.000} s");
        Assert.InRange(joined.Seconds, 1.2 + 0.8 + 0.35, 1.2 + 0.8 + 0.35 + 0.2);
        // A take marked -best is kept whatever it sounds like.
        Wav(folder, "scene-02-1-take3-best.wav", Padded(Tone(1.2, 300, level: 32767)));
        var marked = Retakes.Choose(Retakes.Find(folder, 2), null, path => PcmAudio.FromWav(File.ReadAllBytes(path)), 2);
        Assert.True(marked[0].Samples.Max() > 30000);
        // Whole-scene takes made later than the sentences are used instead.
        Wav(folder, "scene-02-take2.wav", Tone(2, 300));
        File.SetLastWriteTimeUtc(Path.Combine(folder, "scene-02-take2.wav"), DateTime.UtcNow.AddMinutes(5));
        var whole = Retakes.Find(folder, 2);
        Assert.Equal(0, Assert.Single(whole).Sentence);
        Assert.Single(Retakes.Find(folder, 3));
        Assert.Empty(Retakes.Find(folder, 4));
    }

    [Fact]
    public void A_video_reads_its_narration_sentence_by_sentence_from_your_takes()
    {
        var folder = Path.Combine(_dir.Path, "voice");
        Directory.CreateDirectory(folder);
        Wav(folder, "scene-01-1.wav", Tone(1.5, 300, level: 32767));
        Wav(folder, "scene-01-1-take2.wav", Tone(1.5, 300));
        Wav(folder, "scene-01-2.wav", Tone(1, 400));
        var c = Talk("Open the menu. Pick Save.");
        c.Voice.Recordings = folder;
        var writer = new VideoWriter(new ToneVoice()) { CacheFolder = null };
        var seconds = writer.NarrationSeconds(c, CancellationToken.None)!;
        Assert.InRange(seconds[0], 1.5 + 1 + 0.3, 1.5 + 1 + 0.6);
        using var mp4 = new MemoryStream();
        var made = writer.WriteComposition(mp4, c, null, new Dictionary<int, string>(), soundOnly: true, null, CancellationToken.None);
        Assert.Contains("Scene 1: take 2 of sentence 1 kept from 2 takes.", made.Note);
        Assert.Null(c.RecordingFor(0));
        Assert.Equal(2, c.RecordingParts(0).Count);
        // The script to read from lists the sentence files.
        var script = c.RecordingScript();
        Assert.Contains("- scene-01-1.wav: Open the menu.\n- scene-01-2.wav: Pick Save.\n", script);
        Assert.Contains("-best", script);
    }

    // ------------------------------------------------------------------ speed and reliability

    [Fact]
    public void Clocks_checks_and_rough_cuts_stay_quick_on_long_videos()
    {
        var c = new VideoComposition { Canvas = { CaptionWords = true } };
        for (int i = 0; i < 600; i++)
            c.Scenes.Add(new Scene
            {
                Kind = SceneKind.Card, Title = "Scene", Seconds = 5, Narration = "Click the button and then check the result carefully.",
                Chapter = i % 20 == 0 ? $"Part {i / 20}" : null, VoiceEarly = i % 3 == 1 ? 0.5 : null,
                Freezes = i % 5 == 0 ? new List<FreezeFrame> { new() { At = 1, Seconds = 1 }, new() { At = 3, Seconds = 1 } } : new(),
                SpeedUps = i % 7 == 0 ? new List<SpeedUp> { new() { Start = 4, End = 9 } } : new(),
            });
        Assert.Empty(c.Validate());
        var watch = Stopwatch.StartNew();
        var t = new CompositionTimeline(c, Enumerable.Range(0, 600).ToDictionary(i => i, _ => 3.0));
        double built = watch.Elapsed.TotalMilliseconds;
        for (double x = 0; x < t.Duration; x += 0.5) { t.CaptionAt(x); t.CaptionWordsAt(x); }
        double captions = watch.Elapsed.TotalMilliseconds - built;
        var notes = Pacing.Check(t);
        double checkedMs = watch.Elapsed.TotalMilliseconds - built - captions;
        var script = string.Join("\n\n", Enumerable.Range(0, 2000).Select(i => (i % 50 == 0 ? $"## Part {i}\n\n" : "") + "A paragraph of a few short words for the rough cut."));
        var rough = RoughCut.FromScript(script);
        _output.WriteLine($"600 scenes: timeline {built:0} ms, {t.Duration / 0.5:0} caption lookups {captions:0} ms, pacing {checkedMs:0} ms ({notes.Count} notes); rough cut of 2000 paragraphs {watch.Elapsed.TotalMilliseconds - built - captions - checkedMs:0} ms");
        Assert.True(watch.ElapsedMilliseconds < 4000, $"{watch.ElapsedMilliseconds} ms");
        Assert.True(rough.Scenes.Count > 2000);
    }
}
