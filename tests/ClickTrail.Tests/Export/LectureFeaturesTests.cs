using System.Windows.Media.Imaging;
using ClickTrail.Core.Video;
using ClickTrail.Export;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>Lecture features: pictures, the presenter, UML compartments, the plain editor, your own narration, loudness, music and voice matching.</summary>
public sealed class LectureFeaturesTests : IDisposable
{
    private readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    private string Png(string name, byte r, byte g, byte b)
    {
        var px = new byte[64 * 64 * 4];
        for (int i = 0; i < px.Length; i += 4) { px[i] = b; px[i + 1] = g; px[i + 2] = r; px[i + 3] = 255; }
        var path = Path.Combine(_dir.Path, name);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(BitmapSource.Create(64, 64, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, px, 64 * 4)));
        using var fs = File.Create(path);
        enc.Save(fs);
        return path;
    }

    private static (int B, int G, int R) Px(byte[] p, int x, int y) { int i = (y * 1280 + x) * 4; return (p[i], p[i + 1], p[i + 2]); }

    [Fact]
    public async Task Pictures_the_presenter_and_uml_compartments_are_drawn()
    {
        var red = Png("red.png", 230, 20, 20);
        var green = Png("green.png", 20, 200, 20);
        var c = new VideoComposition
        {
            Canvas = new CanvasLayer { Resolution = "HD", Fps = 15, ProgressBar = false },
            Presenter = new PresenterLayer { Image = green, Corner = Corner.BottomLeft, Size = 0.2, OnCards = true },
            Scenes =
            {
                new Scene { Kind = SceneKind.Card, Title = "Pictures", Seconds = 2,
                            Overlays = { new Overlay { Type = OverlayType.Image, Image = red, X = 0.5, Y = 0.2, Width = 0.1, Start = 0 } } },
                new Scene
                {
                    Kind = SceneKind.Diagram, Seconds = 2,
                    Nodes =
                    {
                        new DiagramNode { Id = "f", Title = "IThemeFactory", Kind = NodeKind.Interface, X = 0.5, Y = 0.3, Image = red,
                                          Attributes = new(), Operations = new() { "+ CreateButton(): IButton {abstract}" } },
                        new DiagramNode { Id = "n", Title = "A note", Kind = NodeKind.Note, X = 0.5, Y = 0.75 },
                    },
                    Edges = { new DiagramEdge { From = "f", To = "n", Style = EdgeStyle.Creates, ToMultiplicity = "*" } },
                },
            },
        };
        Assert.Equal(Array.Empty<string>(), c.Validate().ToArray());
        var t = new CompositionTimeline(c);
        var speech = Enumerable.Repeat(1f, t.FrameCount + 1).ToArray();
        using var r = new CompositionRenderer(t, new Dictionary<int, string>(), new Dictionary<int, ClickTrail.Core.Model.PixelPoint?>(), speech: speech);
        var card = await r.RenderAsync(15);
        var pic = Px(card, 640, 144);
        Assert.True(pic.R > 200 && pic.G < 60, $"picture {pic}");                 // the red picture at the top centre
        var presenter = Px(card, 26 + 70, 720 - 26 - 12 - 60);
        Assert.True(presenter.G > 150 && presenter.R < 80, $"presenter {presenter}"); // the green presenter bottom left
        var diagram = await r.RenderAsync(35);
        if (Environment.GetEnvironmentVariable("CT_SNAPSHOT_DIR") is { Length: > 0 } dir)
        {
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(BitmapSource.Create(1280, 720, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, diagram, 1280 * 4)));
            using var fs = File.Create(Path.Combine(dir, "lecture-uml.png"));
            enc.Save(fs);
        }
        Assert.Contains(VideoComposition.FromJson("""{ "scenes": [ { "kind": "card", "title": "x", "overlays": [ { "type": "image" } ] } ] }""").Validate(),
            p => p.Contains("image overlay needs"));
    }

    [Fact]
    public async Task The_built_in_3d_presenter_moves_and_talks()
    {
        var c = new VideoComposition
        {
            Canvas = new CanvasLayer { Resolution = "HD", Fps = 15, ProgressBar = false },
            Presenter = new PresenterLayer { Style = "mascot", Corner = Corner.BottomLeft, Size = 0.3, OnCards = true },
            Scenes = { new Scene { Kind = SceneKind.Card, Title = "Mascot", Seconds = 6 } },
        };
        Assert.Empty(c.Validate());
        Assert.Contains(new VideoComposition { Presenter = new PresenterLayer(), Scenes = { new Scene { Kind = SceneKind.Card, Title = "x" } } }.Validate(),
            p => p.Contains("\"mascot\""));
        var t = new CompositionTimeline(c);
        var speech = new float[t.FrameCount + 1];
        for (int i = 30; i < 60; i++) speech[i] = 1;   // talking from 2 to 4 seconds
        using var r = new CompositionRenderer(t, new Dictionary<int, string>(), new Dictionary<int, ClickTrail.Core.Model.PixelPoint?>(), speech: speech);
        var listening = await r.RenderAsync(15);
        var talking = await r.RenderAsync(40);
        // The character is drawn (not just background) in the lower left, and it moves between frames.
        int changed = 0;
        for (int y = 720 - 220; y < 720 - 20; y += 4)
        for (int x = 0; x < 640; x += 4)   // the character walks between spots in the lower left
        {
            int i = (y * 1280 + x) * 4;
            if (Math.Abs(listening[i] - talking[i]) + Math.Abs(listening[i + 2] - talking[i + 2]) > 30) changed++;
        }
        Assert.True(changed > 50, $"{changed} pixels changed");
        if (Environment.GetEnvironmentVariable("CT_SNAPSHOT_DIR") is { Length: > 0 } dir)
            foreach (var (name, px) in new[] { ("mascot-listening.png", listening), ("mascot-talking.png", talking) })
            {
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(BitmapSource.Create(1280, 720, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, px, 1280 * 4)));
                using var fs = File.Create(Path.Combine(dir, name));
                enc.Save(fs);
            }
    }

    [Fact]
    public async Task The_pen_walks_acts_and_feels_with_the_scene_and_the_words()
    {
        var c = new VideoComposition
        {
            Canvas = new CanvasLayer { Resolution = "HD", Fps = 15, Captions = true, Signpost = true, ReadableFont = true },
            Presenter = new PresenterLayer { Style = "mascot", Size = 0.2, OnCards = true },
            Scenes =
            {
                new Scene { Kind = SceneKind.Card, Role = "intro", Title = "Welcome", Chapter = "Welcome", Seconds = 4, Narration = "Hello everyone, and welcome!" },
                new Scene { Kind = SceneKind.Code, Title = "A.cs", Code = "class A { }", Reveal = true, Seconds = 4, Chapter = "Step 1", Narration = "Let's write the code." },
                new Scene { Kind = SceneKind.Card, Title = "Quick quiz", Chapter = "Quiz", Seconds = 8, Narration = "What do you think happens? Pause the video, and think about it. The answer is: nothing breaks!" },
                new Scene { Kind = SceneKind.Code, Title = "Terminal", Language = "console", Code = "> dotnet run\nDone", Chapter = "Output", Seconds = 4, Narration = "It works!" },
            },
        };
        var spoken = new Dictionary<int, double> { [0] = 2, [1] = 1.5, [2] = 6, [3] = 1 };
        var t = new CompositionTimeline(c, spoken);
        var director = new PresenterDirector(t, spoken);
        Assert.Equal(PresenterAction.Wave, director.At(1.0).Action);
        Assert.Equal(Emotion.Excited, director.At(1.0).Emotion);
        Assert.Equal(PresenterAction.Write, director.At(t.Starts[1] + 1.5).Action);
        Assert.Equal(PresenterAction.Think, director.At(t.Starts[2] + 1).Action);
        Assert.Contains(director.Cues, q => q.Cue.Action == PresenterAction.Jump);         // "The answer is" → a jump of joy
        Assert.Equal(PresenterAction.Celebrate, director.At(t.Starts[3] + 0.8).Action);
        Assert.True(director.At(t.Starts[1] + 0.2).Walking);                                 // walks to its next spot
        Assert.Equal(40, Enum.GetValues<Emotion>().Length);
        Assert.Equal(30, Enum.GetValues<PresenterAction>().Length);
        Assert.Equal("Hello everyone, and welcome!", t.CaptionAt(1.0));
        Assert.Equal(("Quiz", 3, 4), t.ChapterAt(t.Starts[2] + 1));

        var speech = new float[t.FrameCount + 1];
        for (int i = 0; i < speech.Length; i++) speech[i] = (float)Math.Abs(Math.Sin(i / 3.0));
        using var r = new CompositionRenderer(t, new Dictionary<int, string>(), new Dictionary<int, ClickTrail.Core.Model.PixelPoint?>(), speech: speech);
        var frames = new List<(string, byte[])>();
        foreach (var (name, at) in new[] { ("wave", 1.0), ("walk", t.Starts[1] + 0.2), ("write", t.Starts[1] + 1.5), ("think", t.Starts[2] + 1),
                                           ("celebrate", t.Starts[3] + 0.8) })
            frames.Add(($"pen-{name}.png", await r.RenderAsync((int)(at * 15))));
        Assert.False(frames[0].Item2.AsSpan().SequenceEqual(frames[3].Item2));
        if (Environment.GetEnvironmentVariable("CT_SNAPSHOT_DIR") is { Length: > 0 } dir)
            foreach (var (name, px) in frames)
            {
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(BitmapSource.Create(1280, 720, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, px, 1280 * 4)));
                using var fs = File.Create(Path.Combine(dir, name));
                enc.Save(fs);
            }
    }

    [Fact]
    public async Task Captions_keep_clear_of_the_presenter()
    {
        var green = Png("green.png", 20, 200, 20);
        var c = new VideoComposition
        {
            Canvas = new CanvasLayer { Resolution = "HD", Fps = 15, Captions = true, ProgressBar = false },
            Presenter = new PresenterLayer { Image = green, Corner = Corner.BottomLeft, Size = 0.4, OnCards = true },
            Scenes =
            {
                new Scene { Kind = SceneKind.Card, Title = "Captions", Seconds = 4,
                            Narration = "A long sentence that fills two whole lines of captions, so it would reach far across the bottom of the picture if it could." },
            },
        };
        var t = new CompositionTimeline(c, new Dictionary<int, double> { [0] = 4 });
        using var r = new CompositionRenderer(t, new Dictionary<int, string>(), new Dictionary<int, ClickTrail.Core.Model.PixelPoint?>(),
            speech: new float[t.FrameCount + 1]);
        var frame = await r.RenderAsync(30);
        var presenter = Px(frame, 250, 690);
        Assert.True(presenter.G > 150 && presenter.R < 80, $"presenter {presenter}");   // not hidden behind the caption band
        var band = Px(frame, 335, 700);
        Assert.True(band.B < 45, $"caption band {band}");                               // the band starts just right of it
    }

    [Fact]
    public async Task Arrows_to_itself_loop_and_arrows_between_the_same_classes_sit_side_by_side()
    {
        var c = new VideoComposition
        {
            Canvas = new CanvasLayer { Resolution = "HD", Fps = 15, ProgressBar = false },
            Scenes =
            {
                new Scene
                {
                    Kind = SceneKind.Diagram, Seconds = 2,
                    Nodes =
                    {
                        new DiagramNode { Id = "graphic", Title = "Graphic", Kind = NodeKind.Abstract, X = 0.5, Y = 0.2 },
                        new DiagramNode { Id = "composite", Title = "CompositeGraphic", X = 0.5, Y = 0.7 },
                        new DiagramNode { Id = "handler", Title = "Handler", Kind = NodeKind.Abstract, X = 0.2, Y = 0.45 },
                    },
                    Edges =
                    {
                        new DiagramEdge { From = "composite", To = "graphic", Style = EdgeStyle.Inherits },
                        new DiagramEdge { From = "composite", To = "graphic", Style = EdgeStyle.Aggregates, Label = "children", ToMultiplicity = "*" },
                        new DiagramEdge { From = "handler", To = "handler", Style = EdgeStyle.Uses, Label = "next", ToMultiplicity = "0..1" },
                    },
                },
            },
        };
        Assert.Empty(c.Validate());
        using var r = new CompositionRenderer(new CompositionTimeline(c), new Dictionary<int, string>(), new Dictionary<int, ClickTrail.Core.Model.PixelPoint?>());
        var px = await r.RenderAsync(25);
        // Two separate vertical lines between the boxes (one either side of the centre line), and a loop right of Handler.
        int Light(int x, int y) { int i = (y * 1280 + x) * 4; return px[i] + px[i + 1] + px[i + 2]; }
        int lines = 0;
        bool inLine = false;
        for (int x = 560; x < 720; x++)
        {
            bool bright = Light(x, 260) > 450;   // above the "children" label
            if (bright && !inLine) lines++;
            inLine = bright;
        }
        if (Environment.GetEnvironmentVariable("CT_SNAPSHOT_DIR") is { Length: > 0 } dir)
        {
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(BitmapSource.Create(1280, 720, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, px, 1280 * 4)));
            using var fs = File.Create(Path.Combine(dir, "uml-arrows.png"));
            enc.Save(fs);
        }
        Assert.True(lines >= 2, $"{lines} lines between the boxes");
    }

    [Fact]
    public async Task The_plain_editor_is_light_with_a_status_bar_and_no_colours()
    {
        var c = new VideoComposition
        {
            Canvas = new CanvasLayer { Resolution = "HD", Fps = 15, CodeWindow = CodeWindow.Plain, ProgressBar = false },
            Scenes = { new Scene { Kind = SceneKind.Code, Title = "UI.cs", Language = "csharp", Code = "public class UI\n{\n}", Seconds = 2 } },
        };
        var t = new CompositionTimeline(c);
        using var r = new CompositionRenderer(t, new Dictionary<int, string>(), new Dictionary<int, ClickTrail.Core.Model.PixelPoint?>());
        var px = await r.RenderAsync(15);
        // Somewhere inside the editor page, away from the text: white.
        int white = 0;
        for (int x = 300; x < 980; x += 20) if (Px(px, x, 330) == (255, 255, 255)) white++;
        Assert.True(white > 10, $"{white} white samples");
        Assert.True(CompositionRenderer.IsPrompt(@"C:\Projects\AbstractFactory> dotnet run"));
        Assert.True(CompositionRenderer.IsPrompt(@"PS C:\Work> dotnet test"));
        Assert.False(CompositionRenderer.IsPrompt("Rendering Dark Button"));
    }

    [Fact]
    public async Task Your_own_recordings_replace_the_computer_voice_and_the_script_lists_them()
    {
        var folder = Path.Combine(_dir.Path, "takes");
        Directory.CreateDirectory(folder);
        var take = new PcmAudio(24_000, Enumerable.Range(0, 24_000 * 2).Select(i => (short)(8000 * Math.Sin(i / 10.0))).ToArray());
        File.WriteAllBytes(Path.Combine(folder, "scene-01.wav"), take.ToWav());
        var c = new VideoComposition
        {
            Title = "Mine",
            Canvas = new CanvasLayer { Resolution = "VGA", Fps = 15 },
            Voice = new VoiceLayer { Recordings = "takes" },
            Scenes =
            {
                new Scene { Kind = SceneKind.Card, Title = "One", Seconds = 1, Narration = "Recorded by me." },
                new Scene { Kind = SceneKind.Card, Title = "Two", Seconds = 1, Narration = "Spoken by the computer [pause] after a pause." },
            },
        };
        c.ResolvePaths(_dir.Path);
        Assert.Equal(Path.Combine(folder, "scene-01.wav"), c.RecordingFor(0));
        Assert.Null(c.RecordingFor(1));
        var script = c.RecordingScript();
        Assert.Contains("## scene-01.wav — One", script);
        Assert.Contains("Spoken by the computer [pause] after a pause.", script);

        var narrator = new VideoTests_Tone();
        var store = new ClickTrail.Core.Storage.FileRecordingStore(Path.Combine(_dir.Path, "store"));
        var session = new ClickTrail.Core.Model.RecordingSession { Id = Guid.NewGuid(), StartedAt = DateTimeOffset.Now };
        store.Create(session);
        var exporter = new RecordingExporter(store, new VideoWriter(narrator));
        await exporter.ExportAsync(new ExportRequest(session, Path.Combine(_dir.Path, "Mine.mp4"), ExportFormat.Mp4, false, Composition: c));
        Assert.Equal(new[] { "Spoken by the computer [pause] after a pause." }, narrator.Spoken);   // scene 1 used the recording
        Assert.DoesNotContain("[pause]", File.ReadAllText(Path.Combine(_dir.Path, "Mine.srt")));
    }

    private sealed class VideoTests_Tone : INarrator
    {
        public readonly List<string> Spoken = new();
        public bool IsAvailable => true;
        public IReadOnlyList<string> Voices => new[] { "Test" };
        public Task<PcmAudio?> SpeakAsync(string text, string? voice, CancellationToken ct = default)
        {
            Spoken.Add(text);
            return Task.FromResult<PcmAudio?>(new PcmAudio(24_000, Enumerable.Range(0, 24_000).Select(i => (short)(6000 * Math.Sin(i / 9.0))).ToArray()));
        }
    }

    [Fact]
    public void Loudness_is_evened_and_peaks_are_kept_below_clipping()
    {
        var quiet = Enumerable.Range(0, 48_000).Select(i => (float)(2000 * Math.Sin(i / 7.0))).ToArray();
        var speaking = Enumerable.Repeat(true, quiet.Length).ToArray();
        Loudness.Even(quiet, speaking);
        double rms = Math.Sqrt(quiet.Average(v => (double)v * v));
        Assert.InRange(rms, Loudness.TargetSpeechRms * 0.9, Loudness.TargetSpeechRms * 1.1);
        var loud = Enumerable.Range(0, 48_000).Select(i => (float)(30000 * Math.Sign(Math.Sin(i / 7.0)))).ToArray();
        Loudness.Even(loud, null);
        Assert.All(loud, v => Assert.True(Math.Abs(v) <= Loudness.Ceiling + 1));
    }

    [Fact]
    public void Music_is_made_in_the_app_and_validated()
    {
        var calm = MusicBed.Generate("calm", 4);
        var bright = MusicBed.Generate("bright", 4);
        Assert.Equal(4 * 48_000, calm.Samples.Length);
        Assert.InRange(calm.Peak, 12_000, 14_500);
        Assert.False(calm.Samples.SequenceEqual(bright.Samples));
        Assert.Contains(new VideoComposition { Music = new MusicLayer(), Scenes = { new Scene { Kind = SceneKind.Card, Title = "x" } } }.Validate(),
            p => p.Contains("\"style\""));
    }

    [Fact]
    public void A_voice_s_pitch_is_measured()
    {
        PcmAudio Tone(double hz) => new(16_000, Enumerable.Range(0, 16_000 * 2).Select(i => (short)(8000 * Math.Sin(2 * Math.PI * hz * i / 16_000.0))).ToArray());
        Assert.InRange(VoiceAnalysis.MedianPitch(Tone(120))!.Value, 115, 125);
        Assert.InRange(VoiceAnalysis.MedianPitch(Tone(210))!.Value, 200, 220);
        Assert.Null(VoiceAnalysis.MedianPitch(new PcmAudio(16_000, new short[16_000])));
        Assert.Equal(12, VoiceAnalysis.Semitones(100, 200), 3);
    }
}
