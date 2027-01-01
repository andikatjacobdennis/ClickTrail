using System.Windows.Media;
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
        var director = new PresenterDirector(t);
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
    public void A_gesture_begins_with_the_part_of_the_sentence_that_asks_for_it()
    {
        // Each word half a second after the one before. The dash is not said, and the first two seconds belong to the opening gesture.
        var words = "Here we go now with this: it is the rule — first we look. Is it a mistake? That's it!".Split(' ').Select((w, i) => new TimedWord(w, i * 0.5, i * 0.5 + 0.4)).ToList();
        var cues = PresenterDirector.Auto(new Scene { Kind = SceneKind.Code, Title = "x" }, 0, words).Where(c => c.Start >= 2).ToList();
        Assert.Equal(new[]
        {
            (3.0, PresenterAction.PointUp, Emotion.Serious),      // "it is the rule"
            (5.5, PresenterAction.PointUp, Emotion.Confident),    // "first we look"
            (7.0, PresenterAction.Facepalm, Emotion.Worried),     // "a mistake"
            (9.0, PresenterAction.Jump, Emotion.Proud),           // "That's it"
        }, cues.Where(c => c.Action != PresenterAction.Talk).Select(c => (c.Start, c.Action!.Value, c.Emotion!.Value)));
        // It talks on after 1.6 s, but not when the next gesture has begun by then: 7.1 s would end the one of 7 s at once.
        Assert.Equal(new[] { 4.6, 8.6, 10.6 }, cues.Where(c => c.Action == PresenterAction.Talk).Select(c => Math.Round(c.Start, 6)));
        // A scene that says nothing has only its opening.
        Assert.Equal(2, PresenterDirector.Auto(new Scene { Kind = SceneKind.Code, Title = "x" }, 0, Array.Empty<TimedWord>()).Count);
    }

    [Fact]
    public void The_end_of_a_gesture_does_not_end_the_next_one()
    {
        // At the goodbye it thanks at 2.5 s and bows at 3.5 s, and nothing ends the bow.
        var thanks = "Thank you all!".Split(' ').Select((w, i) => new TimedWord(w, 2.5 + i * 0.5, 2.9 + i * 0.5)).ToList();
        var goodbye = PresenterDirector.Auto(new Scene { Kind = SceneKind.Card, Role = "outro", Title = "x" }, 0, thanks);
        Assert.Equal(new[] { PresenterAction.Wave, PresenterAction.Salute, PresenterAction.Bow }, goodbye.Where(q => q.Action is not null).OrderBy(q => q.Start).Select(q => q.Action!.Value));

        // A scene ends with a short sentence, so the next one begins while the pen still jumps.
        var c = new VideoComposition
        {
            Presenter = new PresenterLayer { Style = "mascot", OnCards = true },
            Scenes =
            {
                new Scene { Kind = SceneKind.Card, Title = "One", Seconds = 1, Narration = "We start the program, we wait, and we look at the page. It works!" },
                new Scene { Kind = SceneKind.Code, Title = "Two", Code = "x", Seconds = 6, Narration = "Here is the code of it." },
            },
        };
        PresenterPose Next(double at)
        {
            var t = new CompositionTimeline(c, new Dictionary<int, double> { [0] = 4, [1] = 2 });
            var director = new PresenterDirector(t);
            Assert.InRange(t.Starts[1] - director.Cues.Single(q => q.Cue.Action == PresenterAction.Jump).At, 0.2, 1.5);
            return director.At(t.Starts[1] + at);
        }
        Assert.Equal((PresenterAction.PointRight, Emotion.Attentive), (Next(3).Action, Next(3).Emotion));
        // The same when that scene has gestures of its own...
        c.Scenes[1].PresenterCues = new() { new PresenterCue { Start = 0, Action = PresenterAction.Wave, Emotion = Emotion.Proud } };
        Assert.Equal((PresenterAction.Wave, Emotion.Proud), (Next(3).Action, Next(3).Emotion));
        // ...but until the first of them it talks, and does not stay in the jump.
        c.Scenes[1].PresenterCues = new() { new PresenterCue { Start = 4, Action = PresenterAction.Wave } };
        Assert.Equal(PresenterAction.Talk, Next(3).Action);
        Assert.Equal(PresenterAction.Wave, Next(5).Action);
    }

    [Fact]
    public void The_hands_of_the_pen_are_seen_in_every_gesture_and_nothing_of_it_is_cut_off()
    {
        const int size = 200;
        var wrong = new List<string>();
        var thread = new Thread(() =>
        {
            // A green and a blue glove tell its hands from the rest of it.
            var pen = new Mascot3D(Colors.Gold, Colors.Orange, null, (Colors.Lime, Colors.Blue));
            var px = new byte[size * size * 4];
            (int Left, int Right, bool Cut) Look(PresenterAction action, double t, double speaking, double hop = 0)
            {
                pen.Render(size, 1 + t, speaking, hop, new PresenterPose { Action = action, ActionTime = t, WalkPhase = 2 * t, Facing = 1, Face = Face.For(Emotion.Excited) }).CopyPixels(px, size * 4, 0);
                int left = 0, right = 0;
                bool cut = false;
                for (int i = 0; i < size * size; i++)
                {
                    int b = px[4 * i], g = px[4 * i + 1], r = px[4 * i + 2];
                    if (g > 60 && g > 2 * Math.Max(r, b)) left++;
                    if (b > 60 && b > 2 * Math.Max(r, g)) right++;
                    cut |= px[4 * i + 3] > 0 && (i % size is 0 or size - 1 || i / size is 0 or size - 1);
                }
                return (left, right, cut);
            }
            var rest = Look(PresenterAction.Idle, 0.5, 0);
            if (rest.Left < 50 || rest.Right < 50) wrong.Add($"at rest {rest}");
            foreach (var action in Enum.GetValues<PresenterAction>())
                for (int k = 0; k < 16; k++)
                {
                    double t = 0.05 + 0.12 * k;
                    var seen = Look(action, t, k % 2 * 0.9);
                    // When it walks or turns round, a hand goes behind it now and then.
                    if (action is not (PresenterAction.Walk or PresenterAction.Spin) && (seen.Left < rest.Left / 2 || seen.Right < rest.Right / 2)) wrong.Add($"{action} at {t:0.00} s: {seen} of {rest}");
                    if (seen.Cut) wrong.Add($"{action} at {t:0.00} s is cut off");
                }
            if (Look(PresenterAction.Talk, 0.3, 0.9, hop: 1).Cut) wrong.Add("the hop of a new scene is cut off");
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    }

    [Fact]
    public async Task At_key_moments_only_the_pen_pops_in_for_the_scenes_that_need_it_and_stays_calm()
    {
        var c = new VideoComposition
        {
            Canvas = new CanvasLayer { Resolution = "HD", Fps = 15, ProgressBar = false, CodeWindow = CodeWindow.Plain },
            Brand = new BrandLayer { Accent = "#6E7FF3" },
            Presenter = new PresenterLayer { Style = "mascot", Corner = Corner.BottomLeft, Size = 0.3, OnCards = true, Appears = PresenterAppearance.KeyMoments },
            Scenes =
            {
                new Scene { Kind = SceneKind.Card, Role = "intro", Title = "Welcome", Seconds = 3 },
                new Scene { Kind = SceneKind.Code, Title = "A.cs", Code = "class A { }", Seconds = 3 },
                new Scene { Kind = SceneKind.Card, Title = "Why it hurts", Seconds = 3, ShowPresenter = true },
                new Scene { Kind = SceneKind.Card, Title = "Quick quiz", Seconds = 3 },
            },
        };
        Assert.True(PresenterDirector.Shows(c, c.Scenes[0]));
        Assert.False(PresenterDirector.Shows(c, c.Scenes[1]));   // the code speaks for itself
        Assert.True(PresenterDirector.Shows(c, c.Scenes[2]));    // the scene asks for it
        Assert.True(PresenterDirector.Shows(c, c.Scenes[3]));
        c.Scenes[3].ShowPresenter = false;
        Assert.False(PresenterDirector.Shows(c, c.Scenes[3]));
        var calm = PresenterDirector.Auto(new Scene { Kind = SceneKind.Card, Title = "x" }, 0, SpeechTiming.Words("One: a thing. Two: another. Three: more. Is it clear? Yes!", 10), calm: true);
        Assert.All(calm.Where(q => q.X is not null), q => Assert.Equal(PresenterDirector.Home, q.X));   // no walking about
        Assert.Equal(2, calm.Count);                                                                   // only the opening gesture

        var t = new CompositionTimeline(c);
        using var r = new CompositionRenderer(t, new Dictionary<int, string>(), new Dictionary<int, ClickTrail.Core.Model.PixelPoint?>(),
            speech: new float[t.FrameCount + 1]);
        bool Drawn(byte[] f)
        {
            for (int y = 720 - 200; y < 720 - 20; y += 3)
            for (int x = 0; x < 260; x += 3)
            {
                var (b, g, rr) = Px(f, x, y);
                if (Math.Abs(b - g) > 40 && b > 120) return true;     // the pen's blue body
            }
            return false;
        }
        Assert.True(Drawn(await r.RenderAsync((int)(1.5 * 15))));
        Assert.False(Drawn(await r.RenderAsync((int)(4.5 * 15))));
    }

    [Fact]
    public async Task A_picture_card_shows_its_points_one_by_one_beside_its_own_drawing()
    {
        var svg = Path.Combine(_dir.Path, "drawing.svg");
        File.WriteAllText(svg, """<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 100 100"><rect x="5" y="5" width="90" height="90" rx="12" fill="#22C55E"/></svg>""");
        var c = new VideoComposition
        {
            Canvas = new CanvasLayer { Resolution = "HD", Fps = 15, ProgressBar = false, Captions = true },
            Brand = new BrandLayer { Accent = "#6E7FF3" },
            Scenes =
            {
                new Scene
                {
                    Kind = SceneKind.Card, Layout = CardLayout.Picture, Image = svg, Subtitle = "Why it hurts", Title = "Every new theme touches every screen",
                    Seconds = 6, Points = { new CardPoint { Text = "Buttons and text boxes must match", Start = 1 }, new CardPoint { Text = "One mix-up and the screen looks broken", Start = 3 } },
                },
            },
        };
        Assert.Empty(c.Validate());
        var t = new CompositionTimeline(c);
        Assert.Equal(3, t.PointStart(0, 1));
        using var r = new CompositionRenderer(t, new Dictionary<int, string>(), new Dictionary<int, ClickTrail.Core.Model.PixelPoint?>(),
            speech: new float[t.FrameCount + 1]);
        var early = await r.RenderAsync((int)(2.0 * 15));
        var late = await r.RenderAsync((int)(5.0 * 15));
        if (Environment.GetEnvironmentVariable("CT_SNAPSHOT_DIR") is { Length: > 0 } dir)
        {
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(BitmapSource.Create(1280, 720, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, late, 1280 * 4)));
            using var fs = File.Create(Path.Combine(dir, "picture-card.png"));
            enc.Save(fs);
        }
        var drawing = Px(late, (int)(1280 * 0.735), 330);
        Assert.True(drawing.G > 150 && drawing.R < 90, $"the drawing on the right {drawing}");

        // The numbered bullets are drawn in the accent colour: one at 2 s, both by 5 s, the first then a ring (a point
        // gone by), the newest a filled disc.
        bool Blue(byte[] f, int x, int y) { var (b, _, rr) = Px(f, x, y); return b - rr > 50 && b > 110; }
        int Bullets(byte[] f, int from, int to) { int n = 0; for (int y = from; y < to; y += 2) for (int x = 85; x < 120; x += 2) if (Blue(f, x, y)) n++; return n; }
        Assert.True(Bullets(early, 150, 620) > 20, $"the first point {Bullets(early, 150, 620)}");
        int firstBottom = Enumerable.Range(150, 470).Where(y => Enumerable.Range(85, 35).Any(x => Blue(early, x, y))).Max();
        Assert.True(Bullets(late, 150, firstBottom + 1) > 5, $"the first point is still there {Bullets(late, 150, firstBottom + 1)}");
        Assert.True(Bullets(late, firstBottom + 10, 620) > 20, $"the second point has appeared {Bullets(late, firstBottom + 10, 620)}");
    }

    [Fact]
    public async Task A_code_scene_shows_its_picture_beside_the_code_once_its_moment_comes()
    {
        var green = Png("screen.png", 20, 200, 20);
        var c = new VideoComposition
        {
            Canvas = new CanvasLayer { Resolution = "HD", Fps = 15, ProgressBar = false, TransitionSeconds = 0 },
            Scenes = { new Scene { Kind = SceneKind.Code, Title = "Program.cs", Code = "var x = 1;\nConsole.WriteLine(x);", Seconds = 4, Image = green, ImageAt = 1.5 } },
        };
        using var r = new CompositionRenderer(new CompositionTimeline(c), new Dictionary<int, string>(), new Dictionary<int, ClickTrail.Core.Model.PixelPoint?>());
        var before = Px(await r.RenderAsync(10), 1000, 360);   // 0.7 s: not yet
        var after = Px(await r.RenderAsync(40), 1000, 360);    // 2.7 s: beside the code
        Assert.False(before.G > 150 && before.R < 80, $"before {before}");
        Assert.True(after.G > 150 && after.R < 80, $"after {after}");
    }

    [Fact]
    public async Task A_diagram_marks_the_members_the_words_point_at_and_can_be_drawn_larger()
    {
        Scene Diagram(double? scale) => new()
        {
            Kind = SceneKind.Diagram, Seconds = 4, Scale = scale,
            Nodes =
            {
                new DiagramNode { Id = "f", Title = "IThemeFactory", Kind = NodeKind.Interface, X = 0.5, Y = 0.5,
                                  Operations = new() { "+ CreateButton(): IButton", "+ CreateTextBox(): ITextBox" },
                                  Highlights = { new NodeHighlight { Start = 2, Text = ": IButton" } } },
            },
        };
        static int Yellow(byte[] p) { int n = 0; for (int i = 0; i < p.Length; i += 4) if (p[i + 2] > 230 && p[i + 1] > 170 && p[i] < 80) n++; return n; }
        var c = new VideoComposition { Canvas = new CanvasLayer { Resolution = "HD", Fps = 15, ProgressBar = false, TransitionSeconds = 0 }, Scenes = { Diagram(null), Diagram(1.5) } };
        using var r = new CompositionRenderer(new CompositionTimeline(c), new Dictionary<int, string>(), new Dictionary<int, ClickTrail.Core.Model.PixelPoint?>());
        var t = new CompositionTimeline(c);
        Assert.Equal(0, Yellow(await r.RenderAsync(15)));                // 1 s: not yet
        var marked = await r.RenderAsync(45);                           // 3 s: the IButton line is marked
        Assert.True(Yellow(marked) > 20, $"marked {Yellow(marked)}");
        static int Width(byte[] p) { int lo = 1280, hi = 0; for (int x = 0; x < 1280; x++) { int i = (360 * 1280 + x) * 4; if (p[i] + p[i + 1] + p[i + 2] > 400) { lo = Math.Min(lo, x); hi = Math.Max(hi, x); } } return hi - lo; }
        int larger = (int)(t.Starts[1] * 15) + 45;
        Assert.True(Width(await r.RenderAsync(larger)) > Width(marked) * 1.3, "scale 1.5 draws a wider box");
    }

    [Fact]
    public void A_scene_can_hold_a_longer_or_shorter_silence_after_its_words()
    {
        var c = new VideoComposition
        {
            Voice = new VoiceLayer { Pause = 0.6 },
            Scenes = { new Scene { Kind = SceneKind.Card, Narration = "One.", Seconds = 1 }, new Scene { Kind = SceneKind.Card, Narration = "Two.", Seconds = 1, PauseAfter = 2.6 } },
        };
        var t = new CompositionTimeline(c, new Dictionary<int, double> { [0] = 3, [1] = 3 });
        Assert.Equal(2.0, t.Lengths[1] - t.Lengths[0], 2);
    }

    [Fact]
    public void Long_captions_break_into_balanced_pieces_without_a_lonely_last_word()
    {
        var pieces = CompositionTimeline.CaptionPieces(
            "It could still return the wrong control by mistake, but that choice now lives in one small class, not in every screen of the app.");
        Assert.True(pieces.Count >= 2);
        Assert.All(pieces, p => Assert.True(p.Split(' ').Length >= 3, $"\"{p}\""));
    }

    [Fact]
    public async Task A_question_gives_thinking_time_with_a_ticking_countdown()
    {
        var c = new VideoComposition
        {
            Canvas = new CanvasLayer { Resolution = "HD", Fps = 10, ProgressBar = false, TransitionSeconds = 0, CardLayout = CardLayout.Picture },
            Voice = new VoiceLayer { Pause = 0.5 },
            Brand = new BrandLayer { Accent = "#6E7FF3" },
            Scenes = { new Scene { Kind = SceneKind.Card, Title = "What does it solve?", Subtitle = "Question 1", Narration = "Question one.", Seconds = 1, Countdown = 5 } },
        };
        var t = new CompositionTimeline(c, new Dictionary<int, double> { [0] = 2 });
        double start = t.CountdownStart(0);
        Assert.Equal(c.Scenes[0].NarrationStart + 2.3, start, 3);
        Assert.Equal(t.From(start + 5 + 0.5), t.Lengths[0], 3);
        Assert.Null(t.CountdownAt(start - 0.1));
        Assert.Equal(5, t.CountdownAt(start + 0.2)!.Value.Left);
        Assert.Equal(1, t.CountdownAt(start + 4.5)!.Value.Left);
        Assert.Null(t.CountdownAt(start + 5.1));

        // A tick each second, and a chime at the end.
        var sound = CompositionSound.Mix(t, new Dictionary<int, PcmAudio>(), null);
        int rate = SoundTrack.SampleRate;
        for (int second = 0; second < 5; second++)
        {
            int at = (int)((start + second) * rate);
            Assert.True(sound.Skip(at).Take(rate / 50).Max(v => Math.Abs((int)v)) > 1500, $"tick {second}");
            Assert.True(sound.Skip(at + rate / 2).Take(rate / 10).Max(v => Math.Abs((int)v)) < 200, $"quiet after tick {second}");
        }
        Assert.True(sound.Skip((int)((start + 5.05) * rate)).Take(rate / 10).Max(v => Math.Abs((int)v)) > 1000, "chime");

        // The ring empties: amber in the last seconds.
        using var r = new CompositionRenderer(t, new Dictionary<int, string>(), new Dictionary<int, ClickTrail.Core.Model.PixelPoint?>());
        static int Amber(byte[] p) { int n = 0; for (int i = 0; i < p.Length; i += 4) if (p[i + 2] > 230 && p[i + 1] > 170 && p[i + 1] < 210 && p[i] < 80) n++; return n; }
        Assert.True(Amber(await r.RenderAsync((int)((start + 3.5) * 10))) > 200, "amber ring near the end");
        var early = await r.RenderAsync((int)((start + 0.5) * 10));
        if (Environment.GetEnvironmentVariable("CT_SNAPSHOT_DIR") is { Length: > 0 } dir)
        {
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(BitmapSource.Create(1280, 720, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, early, 1280 * 4)));
            using var fs = File.Create(Path.Combine(dir, "countdown-early.png"));
            enc.Save(fs);
        }
        Assert.True(Amber(early) < 50, $"accent ring at the start ({Amber(early)})");
    }

    [Fact]
    public async Task The_pen_can_wear_a_label()
    {
        async Task<int> Light(string? label)
        {
            var c = new VideoComposition
            {
                Canvas = new CanvasLayer { Resolution = "HD", Fps = 15, ProgressBar = false },
                Presenter = new PresenterLayer { Style = "mascot", Label = label, Corner = Corner.BottomLeft, Size = 0.6, OnCards = true },
                Scenes = { new Scene { Kind = SceneKind.Card, Title = "", Seconds = 2 } },
            };
            var t = new CompositionTimeline(c);
            using var r = new CompositionRenderer(t, new Dictionary<int, string>(), new Dictionary<int, ClickTrail.Core.Model.PixelPoint?>(), speech: new float[t.FrameCount + 1]);
            var p = await r.RenderAsync(20);
            int n = 0;
            for (int y = 260; y < 700; y++) for (int x = 0; x < 500; x++) { int i = (y * 1280 + x) * 4; if (p[i] > 235 && p[i + 1] > 235 && p[i + 2] > 235) n++; }
            return n;
        }
        Assert.True(await Light("Ajdcode") > await Light(null) + 60);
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
    public void A_finished_recording_is_mixed_as_it_is_when_loudness_is_off()
    {
        var c = new VideoComposition
        {
            Voice = new VoiceLayer { ClickSounds = false, Loudness = false },
            Scenes = { new Scene { Kind = SceneKind.Card, Title = "A", Seconds = 2, Narration = "x" } },
        };
        var t = new CompositionTimeline(c, new Dictionary<int, double> { [0] = 1 });
        var recording = new PcmAudio(48_000, Enumerable.Range(0, 48_000).Select(i => (short)(5000 * Math.Sin(i / 9.0))).ToArray());
        int at = (int)(c.Scenes[0].NarrationStart * 48_000);

        var kept = CompositionSound.Mix(t, new Dictionary<int, PcmAudio> { [0] = recording }, null, new HashSet<int> { 0 });
        for (int i = 0; i < recording.Samples.Length; i += 997) Assert.Equal(recording.Samples[i], kept[at + i]);

        var levelled = CompositionSound.Mix(t, new Dictionary<int, PcmAudio> { [0] = recording }, null);
        Assert.InRange(levelled.Max(s => Math.Abs((int)s)), 22_900, 23_000);   // without it: brought to one peak level
    }

    [Fact]
    public void A_recording_that_stops_dead_is_faded_before_the_stop_and_a_clean_one_is_left_alone()
    {
        static short Tone(int i) => (short)(8000 * Math.Sin(i / 5.0));

        // Silence, a tone that stops dead at 0.20 s, 25 ms of silence, as some voice files end.
        int stop = 9_600;
        var cut = new PcmAudio(48_000, Enumerable.Range(0, stop + 1_200).Select(i => i is >= 2_400 and < 9_600 ? Tone(i) : (short)0).ToArray());
        var soft = cut.SoftCuts();
        Assert.InRange(Math.Abs((int)soft.Samples[stop - 1]), 0, 5);              // faded right down to the silence
        Assert.True(Enumerable.Range(stop - 150, 150).Average(i => Math.Abs((int)soft.Samples[i])) < 300);
        Assert.Equal(cut.Samples[5_000], soft.Samples[5_000]);                    // the rest is untouched
        Assert.Equal(cut.Samples[2_400], soft.Samples[2_400]);                    // a start from silence is not a stop

        // Loud right up to the last sample: the end is faded too.
        var toEnd = new PcmAudio(48_000, Enumerable.Range(0, 4_800).Select(Tone).ToArray());
        Assert.InRange(Math.Abs((int)toEnd.SoftCuts().Samples[^1]), 0, 5);

        // A sound that dies away by itself: the very same sound comes back.
        var clean = new PcmAudio(48_000, Enumerable.Range(0, 9_600).Select(i => (short)(i < 2_400 ? 0 : 8000 * Math.Exp(-(i - 2_400) / 600.0) * Math.Sin(i / 5.0))).ToArray());
        Assert.Same(clean, clean.SoftCuts());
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
