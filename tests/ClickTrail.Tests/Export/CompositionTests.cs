using System.Windows.Media.Imaging;
using ClickTrail.Core.Model;
using ClickTrail.Core.Video;
using ClickTrail.Export;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>Composed videos: the JSON format, its checks, the timeline, the automatic draft, the frames and the finished MP4.</summary>
public sealed partial class VideoTests
{
    private const string GenericsCode =
        "// One class for every type: T is decided by the caller\n" +
        "public class Repository<T> where T : IEntity\n" +
        "{\n" +
        "    private readonly Dictionary<int, T> _items = new();\n" +
        "\n" +
        "    public void Add(T item) => _items[item.Id] = item;\n" +
        "\n" +
        "    public T? Find(int id) => _items.GetValueOrDefault(id);\n" +
        "}\n" +
        "\n" +
        "var customers = new Repository<Customer>();\n" +
        "customers.Add(new Customer(1, \"Asha\"));";

    private VideoComposition Lesson() => new()
    {
        Title = "Generics in C#",
        Canvas = new CanvasLayer { Resolution = "HD", Fps = 15 },
        Voice = new VoiceLayer { Persona = "friendly-teacher" },
        Brand = new BrandLayer { Watermark = "Learn with ClickTrail" },
        Scenes =
        {
            new Scene { Kind = SceneKind.Card, Title = "Generics in C#", Subtitle = "Write it once, use it for every type", Seconds = 2,
                        Narration = "Hello friends! Today we learn generics in C#." },
            new Scene { Kind = SceneKind.Code, Title = "Repository.cs", Language = "csharp", Code = GenericsCode, HighlightLines = new() { 2 },
                        Reveal = true, Seconds = 3, Narration = "See this class. Repository<T> works for any type.", Transition = TransitionKind.Slide },
            new Scene
            {
                Kind = SceneKind.Step, Step = 1, Caption = "Click File", Seconds = 3, Transition = TransitionKind.Zoom,
                Zooms = { new Zoom { Target = ZoomTarget.Click, Start = 0.4, End = 2.2, Scale = 2 } },
                Overlays =
                {
                    new Overlay { Type = OverlayType.Pointer, Start = 0, End = 1.2, X = 100, Y = 250, ToX = 300, ToY = 200 },
                    new Overlay { Type = OverlayType.Ripple, Start = 1.0, End = 1.8, X = 300, Y = 200 },
                    new Overlay { Type = OverlayType.Box, Start = 1.2, X = 260, Y = 170, Width = 90, Height = 60 },
                    new Overlay { Type = OverlayType.Arrow, Start = 1.2, X = 80, Y = 60, ToX = 250, ToY = 175 },
                    new Overlay { Type = OverlayType.Callout, Start = 1.4, X = 300, Y = 200, Text = "The File menu" },
                    new Overlay { Type = OverlayType.Blur, Start = 0, X = 0, Y = 0, Width = 120, Height = 40 },
                    new Overlay { Type = OverlayType.Keys, Start = 0.5, End = 1.5, Text = "Ctrl+S" },
                },
            },
            new Scene { Kind = SceneKind.Step, Step = 2, Caption = "Read the note", Seconds = 2,
                        Overlays = { new Overlay { Type = OverlayType.Spotlight, Start = 0.2, X = 0, Y = 150, Width = 400, Height = 150 },
                                     new Overlay { Type = OverlayType.Text, Start = 0.2, Text = "Only the lower half matters", Place = TextPlace.Center } } },
        },
    };

    [Fact]
    public void A_composition_round_trips_as_json_and_explains_its_mistakes()
    {
        var json = Lesson().ToJson();
        Assert.Contains("\"schema\": \"clicktrail.video.v1\"", json);
        Assert.Contains("\"type\": \"callout\"", json);
        Assert.Contains("\"target\": \"click\"", json);
        var back = VideoComposition.FromJson(json);
        Assert.Equal(4, back.Scenes.Count);
        Assert.Equal(TransitionKind.Slide, back.Scenes[1].Transition);
        Assert.Empty(back.Validate(n => n is 1 or 2));

        var bad = VideoComposition.FromJson("""
            { "schema": "clicktrail.video.v1", "canvas": { "fps": 25, "background": "blue" },
              "scenes": [ { "kind": "step" }, { "kind": "code" }, { "kind": "step", "step": 3 },
                          { "kind": "card", "title": "x", "overlays": [ { "type": "arrow", "x": 1, "y": 2 }, { "type": "box", "start": 2, "end": 1 } ] } ] }
            """);
        var problems = bad.Validate(n => n is 1 or 2).ToList();
        Assert.Contains(problems, p => p.Contains("fps"));
        Assert.Contains(problems, p => p.Contains("canvas.background"));
        Assert.Contains(problems, p => p.StartsWith("Scene 1") && p.Contains("\"step\""));
        Assert.Contains(problems, p => p.StartsWith("Scene 2") && p.Contains("\"code\""));
        Assert.Contains(problems, p => p.StartsWith("Scene 3") && p.Contains("no screenshot"));
        Assert.Contains(problems, p => p.Contains("toX"));
        Assert.Contains(problems, p => p.Contains("end after it starts"));
        Assert.Throws<InvalidDataException>(() => VideoComposition.FromJson("{ not json"));
        Assert.Contains(VideoComposition.FromJson("""{ "schema": "other", "scenes": [] }""").Validate(), p => p.Contains("Add at least one scene"));
    }

    [Fact]
    public void The_timeline_waits_for_narration_zooms_ease_and_subtitles_follow_the_voice()
    {
        var c = Lesson();
        var t = new CompositionTimeline(c, new Dictionary<int, double> { [0] = 4.0, [1] = 1.0 });
        Assert.Equal(t.From(0.35 + 4 + 0.6), t.Lengths[0], 3);   // longer than its 2 seconds
        Assert.Equal(3, t.Lengths[1], 3);                // narration fits already
        Assert.Equal(t.Lengths[0], t.Starts[1], 3);
        Assert.Equal(t.Starts[3] + t.Lengths[3], t.Duration, 3);
        Assert.Equal((2, 0.5), (t.At(t.Starts[2] + 0.5).Scene, Math.Round(t.At(t.Starts[2] + 0.5).Local, 3)));

        var click = new PixelPoint(300, 200);
        Assert.Equal(new ViewRect(0, 0, 400, 300), t.Camera(2, 0.2, 400, 300, click));    // before the zoom
        var close = t.Camera(2, 1.5, 400, 300, click);                                     // fully in
        Assert.Equal(200, close.Width, 3);
        Assert.InRange(300, close.X, close.X + close.Width);
        Assert.Equal(new ViewRect(0, 0, 400, 300), t.Camera(2, 2.9, 400, 300, click));    // back out
        Assert.Equal(new ViewRect(0, 0, 400, 300), t.Camera(2, 1.5, 400, 300, null));     // no click: nothing to zoom to

        var keys = c.Scenes[2].Overlays.Single(o => o.Type == OverlayType.Keys);
        Assert.Equal(0, t.OverlayOpacity(2, keys, 0.4));
        Assert.Equal(1, t.OverlayOpacity(2, keys, 1.0), 3);
        Assert.Equal(0, t.OverlayOpacity(2, keys, 1.6));

        var srt = t.Subtitles(new Dictionary<int, double> { [0] = 4.0, [1] = 1.0 });
        Assert.StartsWith("1\n00:00:00,350 --> ", srt);
        Assert.Contains("Hello friends!", srt);
        Assert.Contains("Today we learn generics in C#.", srt);
        Assert.Contains("Chapter 1\n00:00:00.000 --> ", t.Chapters());
        Assert.StartsWith("0:00 Generics in C#\n", t.Timestamps());
        Assert.All(CompositionTimeline.CaptionPieces(string.Join(" ", Enumerable.Repeat("word", 60))), p => Assert.True(p.Length <= 84));
    }

    [Fact]
    public void Chapters_follow_named_chapters_and_merge_repeats()
    {
        var named = new VideoComposition
        {
            Scenes =
            {
                new Scene { Kind = SceneKind.Card, Title = "Intro", Seconds = 2, Chapter = "Welcome" },
                new Scene { Kind = SceneKind.Code, Title = "A.cs", Code = "x", Seconds = 3, Chapter = "Step 1" },
                new Scene { Kind = SceneKind.Code, Title = "A.cs", Code = "x", Seconds = 2 },   // same chapter
                new Scene { Kind = SceneKind.Code, Title = "B.cs", Code = "x", Seconds = 2, Chapter = "Step 2" },
            },
        };
        var t = new CompositionTimeline(named);
        Assert.Equal(new[] { ("Welcome", 0.0, 2.0), ("Step 1", 2.0, 7.0), ("Step 2", 7.0, 9.0) },
            t.ChapterList().Select(c => (c.Label, c.Start, c.End)).ToArray());
        Assert.Equal("0:00 Welcome\n0:02 Step 1\n0:07 Step 2\n", t.Timestamps());

        // Without named chapters, repeated titles (the same file shown twice) are one chapter.
        foreach (var s in named.Scenes) s.Chapter = null;
        Assert.Equal(new[] { "Intro", "A.cs", "B.cs" }, new CompositionTimeline(named).ChapterList().Select(c => c.Label).ToArray());
    }

    [Fact]
    public async Task Pronunciations_change_the_speech_but_not_the_subtitles()
    {
        var voice = new VoiceLayer { Pronounce = new() { ["Ajdcode"] = "A J D code", ["SQL"] = "sequel" } };
        Assert.Equal("Welcome to A J D code! We use sequel, not SQLite.", voice.Spoken("Welcome to Ajdcode! We use SQL, not SQLite."));
        Assert.Equal("ajdcode stays", new VoiceLayer().Spoken("ajdcode stays"));

        var narrator = new ToneNarrator();
        var exporter = new RecordingExporter(_store, new VideoWriter(narrator));
        var c = new VideoComposition
        {
            Canvas = new CanvasLayer { Resolution = "VGA", Fps = 15 }, Voice = voice,
            Scenes = { new Scene { Kind = SceneKind.Card, Title = "Hi", Seconds = 1, Narration = "Welcome to Ajdcode!" } },
        };
        await exporter.ExportAsync(new ExportRequest(_session, Path.Combine(_dir.Path, "Said.mp4"), ExportFormat.Mp4, false, Small, Composition: c));
        Assert.Equal("Welcome to A J D code!", Assert.Single(narrator.Spoken));
        Assert.Contains("Welcome to Ajdcode!", File.ReadAllText(Path.Combine(_dir.Path, "Said.srt")));
    }

    [Fact]
    public void Spoken_text_spells_out_symbols()
    {
        Assert.Equal("Generics in C sharp make List of T and Dictionary of TKey and TValue type safe, for example on dot net.",
            VideoText.ForSpeech("Generics in `C#` make List<T> and Dictionary<TKey, TValue> **type safe**, e.g. on .NET."));
    }

    [Fact]
    public void The_draft_is_a_finished_looking_tutorial_in_the_persona_s_words()
    {
        var persona = Personas.Find("friendly-teacher")!;
        var c = Composer.Draft(_session, s => s.HasScreenshot ? (400, 300) : null, persona);
        Assert.Equal(SceneKind.Card, c.Scenes[0].Kind);
        Assert.Equal(persona.Greeting, c.Scenes[0].Narration);
        Assert.Equal(SceneKind.Card, c.Scenes[^1].Kind);
        Assert.Equal(persona.Closing, c.Scenes[^1].Narration);
        var first = c.Scenes[1];
        Assert.Equal(1, first.Step);
        Assert.Equal("First of all, click File", first.Narration);
        Assert.Contains(first.Zooms, z => z.Target == ZoomTarget.Click);
        Assert.Contains(first.Overlays, o => o.Type == OverlayType.Pointer && o.Click == PointerClick.Left);   // it clicks: press, ripple, sound
        Assert.Equal("Now see, the expected option is missing.", c.Scenes[2].Narration);
        Assert.Equal(SceneKind.Card, c.Scenes[3].Kind);   // step 3 has no screenshot
        Assert.Equal("friendly-teacher", c.Voice.Persona);
        Assert.Empty(c.Validate(n => n is 1 or 2));
        Assert.Equal("Friendly teacher (Indian English)", Personas.Find("Friendly teacher (Indian English)")?.Name);
        Assert.All(Personas.BuiltIn, p => Assert.False(string.IsNullOrWhiteSpace(p.StyleGuide)));
    }

    [Fact]
    public void Personas_can_be_added_as_files()
    {
        var folder = Path.Combine(_dir.Path, "personas");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "coach.json"), Personas.ToJson(new Persona { Id = "coach", Name = "Coach", Greeting = "Let's go!" }));
        File.WriteAllText(Path.Combine(folder, "broken.json"), "{ nope");
        var extra = Personas.Load(folder);
        Assert.Equal("Let's go!", Assert.Single(extra).Greeting);
        Assert.Equal("Coach", Personas.Find("coach", extra)?.Name);
    }

    private Dictionary<int, string> Shots()
    {
        var shots = new Dictionary<int, string>();
        foreach (var s in _session.Steps.Where(s => s.HasScreenshot)) shots[s.Number] = _store.ResolveScreenshot(_session.Id, s.ScreenshotFile)!;
        return shots;
    }

    [Fact]
    public async Task Frames_are_drawn_in_layers()
    {
        var c = Lesson();
        var t = new CompositionTimeline(c);
        using var r = new CompositionRenderer(t, Shots(), new Dictionary<int, PixelPoint?> { [1] = new PixelPoint(300, 200) });
        Assert.Equal((1280, 720), (r.Width, r.Height));
        byte[] At(double seconds) => r.RenderAsync((int)(seconds * c.Canvas.Fps)).GetAwaiter().GetResult();
        (int B, int G, int R) Px(byte[] p, int x, int y) { int i = (y * 1280 + x) * 4; return (p[i], p[i + 1], p[i + 2]); }

        var card = At(1.5);
        var corner = Px(card, 5, 5);
        Assert.True(corner.B > corner.R, $"background {corner}");                    // the blue-grey gradient
        var bar = Px(card, 1279 * 1 / 100, 717);
        Assert.True(bar.R > 200 && bar.G > 150, $"progress bar {bar}");              // accent progress bar (started)

        var step = At(t.Starts[2] + 1.6);
        var framed = Px(step, 20, 360);
        Assert.True(framed.R < 80, $"padding {framed}");                             // padding around the framed screen
        var code = At(t.Starts[1] + 2.9);
        Assert.Equal((0x17, 0x11, 0x0D), Px(code, 1080, 560));                     // inside the code panel, right of the text

        if (Environment.GetEnvironmentVariable("CT_SNAPSHOT_DIR") is { Length: > 0 } dir)
        {
            void Save(string name, byte[] px)
            {
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(BitmapSource.Create(1280, 720, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, px, 1280 * 4)));
                using var fs = File.Create(Path.Combine(dir, name));
                enc.Save(fs);
            }
            Save("comp-card.png", card);
            Save("comp-code.png", code);
            Save("comp-code-reveal.png", At(t.Starts[1] + 1.0));
            Save("comp-step.png", step);
            Save("comp-step-pointer.png", At(t.Starts[2] + 0.6));
            Save("comp-slide.png", At(t.Starts[1] + 0.25));
            Save("comp-spotlight.png", At(t.Starts[3] + 1.0));
        }
        await Task.CompletedTask;
    }

    [Fact]
    public async Task A_tutorial_video_is_drafted_narrated_and_saved_with_its_extras()
    {
        var narrator = new ToneNarrator();
        var exporter = new RecordingExporter(_store, new VideoWriter(narrator));
        var options = Small with { Style = VideoStyle.Tutorial, Persona = "clear-professional", Resolution = "VGA" };
        var result = await exporter.ExportAsync(new ExportRequest(_session, Path.Combine(_dir.Path, "Tutorial.mp4"), ExportFormat.Mp4, false, options));
        Assert.Equal(5, narrator.Spoken.Count);   // greeting, three steps, closing
        Assert.StartsWith("In this video", narrator.Spoken[0]);
        var json = File.ReadAllText(Path.Combine(_dir.Path, "Tutorial.video.json"));
        Assert.Equal(5, VideoComposition.FromJson(json).Scenes.Count);
        Assert.Contains("First, click File", File.ReadAllText(Path.Combine(_dir.Path, "Tutorial.srt")));
        Assert.StartsWith("0:00 ", File.ReadAllText(Path.Combine(_dir.Path, "Tutorial.chapters.txt")));
        var file = await global::Windows.Storage.StorageFile.GetFileFromPathAsync(result.OutputPath);
        var clip = await global::Windows.Media.Editing.MediaClip.CreateFromFileAsync(file);
        Assert.Single(clip.EmbeddedAudioTracks);

        // An edited composition (here: from an assistant) is rendered as given.
        var edited = VideoComposition.FromJson(json);
        edited.Scenes.Insert(1, new Scene { Kind = SceneKind.Code, Title = "Example.cs", Code = GenericsCode, Seconds = 2, Narration = "Look at this." });
        var again = await exporter.ExportAsync(new ExportRequest(_session, Path.Combine(_dir.Path, "Edited.mp4"), ExportFormat.Mp4, false, Small, Composition: edited));
        Assert.True(File.Exists(again.OutputPath));
        Assert.Equal(6, VideoComposition.FromJson(File.ReadAllText(Path.Combine(_dir.Path, "Edited.video.json"))).Scenes.Count);

        // A broken composition is refused with its problems listed, and nothing is left behind.
        edited.Scenes.Add(new Scene { Kind = SceneKind.Code });
        var ex = await Assert.ThrowsAsync<ExportException>(() => exporter.ExportAsync(
            new ExportRequest(_session, Path.Combine(_dir.Path, "Broken.mp4"), ExportFormat.Mp4, false, Small, Composition: edited)));
        Assert.Contains("needs \"code\"", ex.Message);
        Assert.False(File.Exists(Path.Combine(_dir.Path, "Broken.mp4")));
    }

    [Fact]
    public async Task Making_a_video_again_replaces_its_chapters_subtitles_and_composition()
    {
        var exporter = new RecordingExporter(_store, new VideoWriter(new ToneNarrator()));
        var path = Path.Combine(_dir.Path, "Again.mp4");
        VideoComposition Made(string chapter) => new()
        {
            Canvas = new CanvasLayer { Resolution = "VGA", Fps = 15 },
            Scenes = { new Scene { Kind = SceneKind.Card, Title = "A", Seconds = 1, Chapter = chapter, Narration = "Say " + chapter } },
        };
        await exporter.ExportAsync(new ExportRequest(_session, path, ExportFormat.Mp4, false, Small, Composition: Made("First")));
        await exporter.ExportAsync(new ExportRequest(_session, path, ExportFormat.Mp4, true, Small, Composition: Made("Second")));
        Assert.Equal("0:00 Second\n", File.ReadAllText(Path.Combine(_dir.Path, "Again.chapters.txt")));
        Assert.Contains("Say Second", File.ReadAllText(Path.Combine(_dir.Path, "Again.srt")));
        Assert.Contains("\"chapter\": \"Second\"", File.ReadAllText(Path.Combine(_dir.Path, "Again.video.json")));
        Assert.Empty(Directory.GetFiles(_dir.Path, "*.tmp"));
    }

    [Fact]
    public void Music_is_lowered_while_the_voice_speaks()
    {
        var c = new VideoComposition
        {
            Music = new MusicLayer { File = "x.wav", Volume = 0.5, Duck = true },
            Voice = new VoiceLayer { ClickSounds = false, Loudness = false },   // measure the ducking alone
            Scenes = { new Scene { Kind = SceneKind.Card, Title = "A", Seconds = 6, Narration = "x" } },
        };
        var t = new CompositionTimeline(c, new Dictionary<int, double> { [0] = 2 });
        var tone = new PcmAudio(48000, Enumerable.Repeat((short)10000, 48000).ToArray());
        var speech = new PcmAudio(48000, new short[48000 * 2]);   // silent "speech" so only the music is heard
        var mixed = CompositionSound.Mix(t, new Dictionary<int, PcmAudio> { [0] = speech }, tone);
        int rate = 48000;
        Assert.InRange(mixed[(int)(1.5 * rate)], 1400, 1600);   // ducked: 10000 × 0.5 × 0.3
        Assert.InRange(mixed[(int)(4.5 * rate)], 4900, 5100);   // after the voice: back up to 10000 × 0.5
        Assert.InRange(mixed[rate / 10], 0, 1000);              // fading in at the start
    }

    /// <summary>A real lesson in a natural voice and the friendly teacher persona, for listening and watching (needs the voice model).</summary>
    [Fact]
    public async Task A_lesson_in_a_natural_voice_renders_when_the_model_is_present()
    {
        var folder = Environment.GetEnvironmentVariable("CT_NATURAL_VOICES");
        var natural = new NaturalVoices(string.IsNullOrEmpty(folder) ? null : folder);
        if (!natural.IsAvailable) return;
        var exporter = new RecordingExporter(_store, new VideoWriter(new ComputerVoices(natural, new SystemNarrator())));
        var lesson = Lesson();
        lesson.Scenes[2].Narration = "Now see, friends. Just observe where I click. The File menu opens, very simple, right?";
        var result = await exporter.ExportAsync(new ExportRequest(_session, Path.Combine(_dir.Path, "Lesson.mp4"), ExportFormat.Mp4, false, Small, Composition: lesson));
        Assert.True(new FileInfo(result.OutputPath).Length > 10_000);
        Keep(result.OutputPath);
        natural.Dispose();
    }
}
