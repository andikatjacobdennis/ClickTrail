using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Model;
using ClickTrail.Core.Video;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>The corner the presenter stands in: its place, the side it shows to, and what keeps clear of it there.</summary>
public sealed class PresenterCornerTests : IDisposable
{
    private const int Fps = 10;
    private readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    private static Scene Code(Action<Scene>? more = null) => With(new Scene { Kind = SceneKind.Code, Title = "A.cs", Language = "csharp", Code = "class A\n{\n}", Seconds = 3 }, more);
    private static Scene Card(Action<Scene>? more = null) => With(new Scene { Kind = SceneKind.Card, Title = "A card", Seconds = 3 }, more);
    private static Scene With(Scene s, Action<Scene>? more) { more?.Invoke(s); return s; }

    /// <summary>A scene in which it makes one gesture, from the start.</summary>
    private static Action<Scene> Does(PresenterAction action, double? x = null) => s => s.PresenterCues = new() { new PresenterCue { Start = 0, X = x, Action = action, Emotion = Emotion.Happy } };

    /// <summary>A small video with the 3D presenter.</summary>
    private static VideoComposition Video(Corner? corner, bool upright, double size, params Scene[] scenes) => new()
    {
        Canvas = new CanvasLayer { Width = upright ? 360 : 640, Height = upright ? 640 : 360, Fps = Fps, ProgressBar = false },
        Presenter = new PresenterLayer { Style = "mascot", Corner = corner, Size = size, OnCards = true },
        Scenes = scenes.ToList(),
    };

    private string? _sheet;

    /// <summary>The same video with a presenter who is a picture: a plain sheet, which ends where the picture ends.</summary>
    private VideoComposition WithPicture(VideoComposition c)
    {
        c.Presenter = new PresenterLayer { Image = _sheet ??= Png("me.png", 90, 120), Corner = c.Presenter!.Corner, Size = c.Presenter.Size, OnCards = true };
        return c;
    }

    private static CompositionRenderer Drawer(VideoComposition c, float loud = 0)
    {
        var spoken = c.Scenes.Select((s, i) => (s.Narration, i)).Where(x => x.Narration is { Length: > 0 }).ToDictionary(x => x.i, _ => 5.0);
        var t = new CompositionTimeline(c, spoken);
        return new CompositionRenderer(t, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>(), speech: Enumerable.Repeat(loud, t.FrameCount + 1).ToArray());
    }

    private static async Task<byte[]> Draw(VideoComposition c, double time)
    {
        using var r = Drawer(c);
        return await r.RenderAsync((int)(time * Fps));
    }

    /// <summary>What is in one picture and not in the other, pixel by pixel.</summary>
    private sealed class Part
    {
        private readonly bool[] _on;
        private readonly int _width;

        /// <param name="from">Only from this row of the picture on.</param>
        /// <param name="to">Only the rows before this one.</param>
        public Part(byte[] with, byte[] without, int width, int from = 0, int? to = null)
        {
            _width = width;
            _on = new bool[with.Length / 4];
            for (int i = from * width; i < (to * width ?? _on.Length); i++) _on[i] = Enumerable.Range(4 * i, 3).Any(k => Math.Abs(with[k] - without[k]) > 24);
            for (int i = 0; i < _on.Length; i++) if (_on[i]) Box.Union(new Rect(i % width, i / width, 1, 1));
        }

        /// <summary>The smallest box round all of it (empty when the two pictures are the same).</summary>
        public Rect Box = Rect.Empty;

        /// <summary>The middle across: as much of it to the left as to the right.</summary>
        public double Middle
        {
            get
            {
                var xs = Enumerable.Range(0, _on.Length).Where(i => _on[i]).Select(i => i % _width).Order().ToList();
                return xs[xs.Count / 2];
            }
        }

        /// <summary>
        /// How much higher what sticks out at the left is than what sticks out at the right, as a share of the height: a
        /// hand that points is up, one at rest hangs down.
        /// </summary>
        public double LeftIsUp
        {
            get
            {
                double Level(Func<int, bool> at) => Enumerable.Range(0, _on.Length).Where(i => _on[i] && at(i % _width)).Average(i => i / _width);
                return (Level(x => x >= Box.Right - 4) - Level(x => x < Box.Left + 4)) / Box.Height;
            }
        }

        public int Shared(Part other) => _on.Zip(other._on).Count(p => p.First && p.Second);
    }

    /// <summary>The same video without the presenter, everything else in its place.</summary>
    private static VideoComposition Alone(VideoComposition c, Action<VideoComposition>? more = null)
    {
        var copy = DeliveryPresets.Copy(c);
        foreach (var s in copy.Scenes) s.ShowPresenter = false;
        more?.Invoke(copy);
        return copy;
    }

    private static async Task<Part> Pen(VideoComposition c, double time) => new(await Draw(c, time), await Draw(Alone(c), time), c.Canvas.Width!.Value);

    /// <summary>What a change to a video adds to its picture.</summary>
    private static async Task<Part> Added(VideoComposition c, double time, Action<VideoComposition> by, int from = 0, int? to = null)
    {
        var copy = DeliveryPresets.Copy(c);
        by(copy);
        return new(await Draw(copy, time), await Draw(c, time), c.Canvas.Width!.Value, from, to);
    }

    // ------------------------------------------------------------------ its place

    [Theory]
    [InlineData(null, false, false, false)]   // a file that names no corner has it at the left
    [InlineData(Corner.BottomLeft, false, false, false)]
    [InlineData(Corner.TopLeft, false, false, true)]
    [InlineData(Corner.BottomRight, false, true, false)]
    [InlineData(Corner.TopRight, false, true, true)]
    [InlineData(null, true, false, false)]
    [InlineData(Corner.BottomLeft, true, false, false)]
    [InlineData(Corner.TopLeft, true, false, true)]
    [InlineData(Corner.BottomRight, true, false, false)]   // there, video sites put their buttons at the bottom right
    [InlineData(Corner.TopRight, true, true, true)]
    public async Task It_stands_in_its_corner_and_points_to_what_is_shown(Corner? corner, bool upright, bool right, bool top)
    {
        var c = Video(corner, upright, 0.3, Code(), Card());
        double w = c.Canvas.Width!.Value, h = c.Canvas.Height!.Value;
        double FromItsSide(double x) => right ? 1 - x / w : x / w;

        var atCode = await Pen(c, 1.5);
        Assert.False(atCode.Box.IsEmpty);
        Assert.InRange(FromItsSide(atCode.Middle), 0.04, 0.2);
        Assert.Equal(top, atCode.Box.Y + atCode.Box.Height / 2 < h / 2);
        Assert.True(atCode.Box is { X: >= 1, Y: >= 1 } && atCode.Box.Right <= w - 1 && atCode.Box.Bottom <= h - 1, $"all of it is in the picture: {atCode.Box}");
        // The hand on the side of the code, in the middle of the frame, is up.
        Assert.True(right ? atCode.LeftIsUp > 0.1 : atCode.LeftIsUp < -0.1, $"its left is up by {atCode.LeftIsUp:0.00}");

        // On a card it walks out a little, from the same side and at the same height.
        var onCard = await Pen(c, 5.5);
        Assert.InRange(FromItsSide(onCard.Middle), 0.15, 0.26);
        Assert.Equal(atCode.Box.Bottom, onCard.Box.Bottom, 8.0);
    }

    [Fact]
    public void Its_gestures_at_the_right_are_those_at_the_left_the_other_way_round()
    {
        var words = SpeechTiming.Words("First, look at this line. That breaks it! Remember the rule. What now? One more. And one more. Great! Subscribe!", 20);
        int pointing = 0;
        foreach (var kind in Enum.GetValues<SceneKind>())
            foreach (bool typed in new[] { false, true })
                for (int index = 0; index < 2; index++)
                {
                    var scene = new Scene { Kind = kind, Title = "A title", Reveal = typed };
                    var left = PresenterDirector.Auto(scene, index, words);
                    var right = PresenterDirector.Auto(scene, index, words, right: true);
                    Assert.DoesNotContain(left, q => q.Action == PresenterAction.PointLeft);
                    Assert.DoesNotContain(right, q => q.Action == PresenterAction.PointRight);
                    Assert.Equal(left.Select(q => (q.Start, q.X is { } x ? 1 - x : (double?)null, q.Action == PresenterAction.PointRight ? PresenterAction.PointLeft : q.Action, q.Emotion)),
                        right.Select(q => (q.Start, q.X, q.Action, q.Emotion)));
                    pointing += right.Count(q => q.Action == PresenterAction.PointLeft);
                }
        Assert.True(pointing > 40, $"it points in {pointing} scenes");
    }

    [Fact]
    public void A_file_that_names_no_corner_is_left_as_it_is()
    {
        var c = Video(null, false, 0.2, Code());
        foreach (var file in new[] { c, DeliveryPresets.Copy(c), DeliveryPresets.Reshape(c, VideoShape.Vertical) })
        {
            Assert.Null(file.Presenter!.Corner);
            Assert.Null(JsonNode.Parse(file.ToJson())!["presenter"]!["corner"]);
        }
        c.Presenter!.Corner = Corner.BottomRight;
        Assert.Equal("bottom-right", (string?)JsonNode.Parse(DeliveryPresets.Copy(c).ToJson())!["presenter"]!["corner"]);
        // A picture stands at the bottom right, as it always did; only an upright video has it at the left.
        var picture = new PresenterLayer { Image = "me.png" };
        Assert.Equal((Corner.BottomRight, Corner.BottomLeft), (picture.StandsIn(vertical: false), picture.StandsIn(vertical: true)));
    }

    [Theory]
    [InlineData(null, 0.25, false)]
    [InlineData(null, 0.3, true)]
    [InlineData(Corner.BottomLeft, 0.25, false)]
    [InlineData(Corner.BottomRight, 0.2, false)]
    [InlineData(Corner.BottomRight, 0.25, true)]   // it stands on the name there, so it reaches the links sooner
    [InlineData(Corner.TopRight, 0.3, false)]
    public async Task The_check_before_publishing_says_when_it_covers_the_links_at_the_end(Corner? corner, double size, bool covers)
    {
        await CoversTheLinks(Video(corner, false, size, Closing()), name: true, covers);
    }

    [Theory]
    [InlineData(0.15, true, false, false)]
    [InlineData(0.22, true, false, true)]   // on the name it reaches the links...
    [InlineData(0.22, false, false, false)]   // ...and without one it does not
    [InlineData(0.3, false, false, true)]
    [InlineData(0.15, false, true, false)]
    [InlineData(0.17, false, true, true)]
    [InlineData(0.17, true, true, true)]   // on a logo and the name above it
    public Task The_check_before_publishing_knows_what_a_picture_stands_on(double size, bool name, bool logo, bool covers)
    {
        var c = WithPicture(Video(null, false, size, Closing()));
        if (logo) c.Brand = new BrandLayer { Logo = Png("logo.png", 160, 80), LogoCorner = Corner.BottomRight };
        return CoversTheLinks(c, name, covers);
    }

    private static Scene Closing() => new() { Kind = SceneKind.Card, Layout = CardLayout.EndScreen, Title = "Thanks", Seconds = 8 };

    private static async Task CoversTheLinks(VideoComposition c, bool name, bool covers)
    {
        if (name) c.Brand.Watermark = "A name";
        Assert.Equal(covers, PublishSheet.OverEndLinks(new CompositionTimeline(c)).Contains("the presenter"));
        // And so it is in the picture.
        var pen = (await Pen(c, 6)).Box;
        bool over = PublishSheet.EndLinks.Any(k => pen.IntersectsWith(new Rect(new Point(k.Left * 640, k.Top * 360), new Point(k.Right * 640, k.Bottom * 360))));
        Assert.True(covers == over, $"{c.Presenter!.Corner}, size {c.Presenter.Size}: {pen}");
    }

    // ------------------------------------------------------------------ gestures

    /// <summary>Draws the pen on a thread of its own and says what is wrong.</summary>
    private static void OnItsThread(Action<List<string>> look)
    {
        var wrong = new List<string>();
        Exception? failed = null;
        var thread = new Thread(() => { try { look(wrong); } catch (Exception ex) { failed = ex; } });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.True(failed is null, failed?.ToString());
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    }

    private static PresenterPose Pose(PresenterAction action, double t, bool mirrored) =>
        new() { Action = action, ActionTime = t, WalkPhase = 2 * t, Facing = 1, Face = Face.For(Emotion.Happy), Mirrored = mirrored };

    [Fact]
    public void A_gesture_at_the_right_is_the_mirror_image_and_one_that_names_its_side_stays() => OnItsThread(wrong =>
    {
        const int size = 160;
        var pen = new Mascot3D(Colors.Gold, Colors.Orange, null, (Colors.Lime, Colors.Blue));
        byte[] Seen(PresenterAction action, double t, bool mirrored)
        {
            var px = new byte[size * size * 4];
            pen.Render(size, 1 + t, 0.6, 0, Pose(action, t, mirrored)).CopyPixels(px, size * 4, 0);
            return px;
        }
        bool Body(byte[] p, int x, int y) => p[4 * (y * size + x) + 3] > 128;
        bool Green(byte[] p, int x, int y) { int i = 4 * (y * size + x); return p[i + 1] > 60 && p[i + 1] > 2 * Math.Max(p[i], p[i + 2]); }
        bool Blue(byte[] p, int x, int y) { int i = 4 * (y * size + x); return p[i] > 60 && p[i] > 2 * Math.Max(p[i + 1], p[i + 2]); }
        foreach (var action in Enum.GetValues<PresenterAction>())
            foreach (double t in new[] { 0.15, 0.5, 0.95, 1.6 })
            {
                var (usual, turned) = (Seen(action, t, false), Seen(action, t, true));
                if (action is PresenterAction.PointLeft or PresenterAction.PointRight or PresenterAction.Walk)
                {
                    if (!usual.SequenceEqual(turned)) wrong.Add($"{action} at {t} s is not the same");
                    continue;
                }
                int body = 0, off = 0, hands = 0, lost = 0;
                for (int y = 0; y < size; y++)
                    for (int x = 0; x < size; x++)
                    {
                        int other = size - 1 - x;
                        if (Body(usual, x, y)) body++;
                        if (Body(usual, x, y) != Body(turned, other, y)) off++;
                        // What one hand did, the other does now.
                        if (Green(usual, x, y)) { hands++; if (!Near(turned, other, y, Blue)) lost++; }
                        if (Blue(usual, x, y)) { hands++; if (!Near(turned, other, y, Green)) lost++; }
                    }
                if (off > body * 0.04 || lost > hands * 0.1) wrong.Add($"{action} at {t} s: {off} of {body} pixels and {lost} of {hands} of the hands are elsewhere");
            }

        static bool Near(byte[] p, int x, int y, Func<byte[], int, int, bool> what)
        {
            for (int dy = -2; dy <= 2; dy++)
                for (int dx = -2; dx <= 2; dx++)
                    if (x + dx is >= 0 and < size && y + dy is >= 0 and < size && what(p, x + dx, y + dy)) return true;
            return false;
        }
    });

    [Fact]
    public void The_word_on_the_barrel_is_read_from_the_left_and_a_filmed_face_turns_its_own_way() => OnItsThread(wrong =>
    {
        const int size = 300;
        byte[] Seen(Mascot3D pen, PresenterAction action, bool mirrored, FaceMove? filmed = null)
        {
            var px = new byte[size * size * 4];
            pen.Render(size, 1, 0, 0, Pose(action, 0.5, mirrored), filmed: filmed, film: filmed is null ? null : new FaceFilm { Clip = "me.mp4" }).CopyPixels(px, size * 4, 0);
            return px;
        }
        // An L: most of it is at its left.
        var (plain, lettered) = (new Mascot3D(Colors.Gold, Colors.Orange), new Mascot3D(Colors.Gold, Colors.Orange, "L"));
        foreach (var action in new[] { PresenterAction.Idle, PresenterAction.Present, PresenterAction.Think, PresenterAction.Wave })
            foreach (bool mirrored in new[] { false, true })
            {
                var (without, with) = (Seen(plain, action, mirrored), Seen(lettered, action, mirrored));
                var xs = Enumerable.Range(0, size * size).Where(i => Math.Abs(with[4 * i] - without[4 * i]) > 60).Select(i => i % size).Order().ToList();
                if (xs.Count < 20) { wrong.Add($"{action}, mirrored {mirrored}: only {xs.Count} pixels of the letter"); continue; }
                double share = (xs[xs.Count / 2] - xs[0]) / Math.Max(1.0, xs[^1] - xs[0]);
                if (share > 0.42) wrong.Add($"{action}, mirrored {mirrored}: the middle of the letter is at {share:0.00} of its width");
            }

        // A face that looks to one side takes the pen with it, to the same side wherever the pen stands.
        double Eyes(bool mirrored, double turn)
        {
            var p = Seen(plain, PresenterAction.Idle, mirrored, new FaceMove(1, 0, 0, 1, 0, turn, 0, 1, 1, 0, 0, 0));
            return Enumerable.Range(0, size * size).Where(i => p[4 * i] > 225 && p[4 * i + 1] > 225 && p[4 * i + 2] > 225 && i / size < size / 2).Average(i => i % size);
        }
        foreach (bool mirrored in new[] { false, true })
        {
            double left = Eyes(mirrored, -30), right = Eyes(mirrored, 30);
            if (Math.Abs(left - right) < 8 || left < right != Eyes(false, -30) < Eyes(false, 30)) wrong.Add($"mirrored {mirrored}: the eyes are at {left:0} and {right:0}");
        }
    });

    [Fact]
    public async Task What_a_scene_asks_for_itself_is_done_as_it_is_written()
    {
        var c = Video(Corner.BottomRight, false, 0.3,
            Code(Does(PresenterAction.PointRight, 0.3)), Code(Does(PresenterAction.PointRight, 0.7)), Code(Does(PresenterAction.Present, 0.3)), Code(Does(PresenterAction.Present, 0.7)), Code());
        var director = new PresenterDirector(new CompositionTimeline(c));
        PresenterPose At(int scene) => director.At(3 * scene + 2.9);
        Assert.Equal((0.3, PresenterAction.PointRight, false), (At(0).X, At(0).Action, At(0).Mirrored));
        Assert.Equal((0.7, PresenterAction.PointRight), (At(1).X, At(1).Action));
        // In the left half what it shows is at its usual side, in the right half at the other one.
        Assert.Equal((0.3, PresenterAction.Present, false), (At(2).X, At(2).Action, At(2).Mirrored));
        Assert.Equal((0.7, PresenterAction.Present, true), (At(3).X, At(3).Action, At(3).Mirrored));
        // A scene without gestures of its own has it back in its corner.
        Assert.Equal((1 - PresenterDirector.Home, PresenterAction.PointLeft), (At(4).X, At(4).Action));

        // Pointing to the right is drawn so, and "x": 0 is the left edge, in every file.
        var right = await Pen(c, 5.5);
        Assert.Equal(0.7, right.Middle / 640, 0.03);
        Assert.True(right.LeftIsUp < -0.1, $"its left is up by {right.LeftIsUp:0.00}");
        var edge = await Pen(Video(Corner.BottomRight, false, 0.3, Code(Does(PresenterAction.Idle, 0)), Code(Does(PresenterAction.Idle, 0))), 5.5);
        Assert.InRange(edge.Middle, 40, 90);

        // At a place that it has in a file with a left corner too, a gesture is another picture.
        byte[]?[] prints = new byte[2][];
        var drawn = new byte[2][];
        for (int k = 0; k < 2; k++)
        {
            using var r = Drawer(Video(k == 0 ? Corner.BottomLeft : Corner.BottomRight, false, 0.3, Code(Does(PresenterAction.Idle, 0.7)), Code(Does(PresenterAction.Present, 0.7))));
            prints[k] = await r.DescribeAsync(50);
            drawn[k] = await r.RenderAsync(50);
        }
        Assert.True(prints[0] is not null && prints[1] is not null && !prints[0]!.SequenceEqual(prints[1]!));
        Assert.False(drawn[0].SequenceEqual(drawn[1]));
    }

    // ------------------------------------------------------------------ what keeps clear of it

    [Theory]
    [InlineData(Corner.BottomRight, 0.17, 640, 360)]
    [InlineData(Corner.BottomRight, 0.5, 640, 360)]
    [InlineData(Corner.BottomLeft, 0.17, 640, 360)]
    [InlineData(Corner.BottomLeft, 0.5, 640, 360)]
    [InlineData(Corner.BottomRight, 0.17, 480, 480)]
    [InlineData(Corner.BottomRight, 0.34, 480, 480)]   // captions are widest here, and a large pen stands further in
    [InlineData(Corner.BottomLeft, 0.34, 480, 480)]
    [InlineData(Corner.BottomRight, 0.3, 360, 640)]    // upright: it is at the bottom left
    [InlineData(Corner.TopLeft, 0.5, 640, 360)]        // captions at the top, and it there too
    [InlineData(Corner.TopLeft, 0.2, 480, 480)]
    [InlineData(Corner.TopRight, 0.2, 480, 480)]
    [InlineData(Corner.TopLeft, 0.2, 360, 640)]
    [InlineData(Corner.TopRight, 0.2, 360, 640)]
    public async Task Captions_keep_clear_of_it(Corner corner, double size, int width, int height)
    {
        bool top = corner is Corner.TopLeft or Corner.TopRight, right = corner == Corner.TopRight || corner == Corner.BottomRight && width >= height;
        CaptionPlace? here = top ? CaptionPlace.Top : null, away = top ? null : CaptionPlace.Top;
        foreach (var scene in new[] { Code(Does(PresenterAction.Present)), Card(Does(PresenterAction.Talk, right ? 0.76 : 0.24)) })
        {
            // With the same words at the other end of the frame, only the captions differ: its mouth says the words in both.
            var c = Video(corner, false, size, scene, Card());
            (c.Canvas.Width, c.Canvas.Height, c.Canvas.Captions, scene.Seconds, scene.CaptionPlace) = (width, height, true, 6, away);
            scene.Narration = "It goes up to the top of it and then it is on the way to us as we go in and out of it to see how it is now and if it is as it was.";
            var (pen, band) = ((await Pen(c, 3)).Box, (await Added(c, 3, x => x.Scenes[0].CaptionPlace = here, top ? 0 : height / 2, top ? height / 2 : height)).Box);
            string told = $"{scene.Kind}, size {size}: captions {band}, the pen {pen}";
            Assert.False(pen.IsEmpty || band.IsEmpty, told);
            Assert.True(right ? band.Right <= pen.Left + 1 : band.Left >= pen.Right - 1, told);
            Assert.True(band.Width > width * 0.25, told);   // there is room for them
        }
    }

    private string Png(string name, int w, int h)
    {
        var px = new byte[w * h * 4];
        for (int i = 0; i < px.Length; i += 4) (px[i], px[i + 1], px[i + 2], px[i + 3]) = (40, 40, 230, 255);
        var path = Path.Combine(_dir.Path, name);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4)));
        using var fs = File.Create(path);
        enc.Save(fs);
        return path;
    }

    [Theory]
    [InlineData(Corner.BottomRight, false, "Short", false)]
    [InlineData(Corner.BottomRight, false, "Programming lessons for everybody", false)]
    [InlineData(Corner.BottomRight, false, "Programming lessons for everybody", true)]
    [InlineData(Corner.TopRight, false, "Programming lessons for everybody", false)]
    [InlineData(Corner.TopRight, false, "Short", true)]
    [InlineData(Corner.TopRight, true, "Programming lessons for everybody", true)]
    [InlineData(Corner.BottomLeft, false, "Programming lessons for everybody", false)]
    [InlineData(Corner.BottomLeft, false, "Short", true)]
    [InlineData(Corner.TopLeft, false, "Programming lessons for everybody", true)]
    public async Task It_stands_above_the_name_and_below_the_logo_of_its_corner(Corner corner, bool upright, string name, bool logo)
    {
        var picture = logo ? Png("logo.png", 160, 80) : null;
        foreach (double size in new[] { 0.075, 0.17, 0.34 })
            // These reach out the most.
            foreach (var action in new[] { PresenterAction.Write, PresenterAction.Present, PresenterAction.Dance })
            {
                var c = Video(corner, upright, size, Code(Does(action)));
                c.Brand = new BrandLayer { Watermark = name, WatermarkCorner = corner, Logo = picture, LogoCorner = corner };
                var pen = await Pen(c, 1.5);
                var bare = Alone(c, x => (x.Brand.Watermark, x.Brand.Logo) = ("", null));
                var brand = await Added(bare, 1.5, x => (x.Brand.Watermark, x.Brand.Logo) = (name, picture));
                string told = $"{action}, size {size}: the pen {pen.Box}, the name and the logo {brand.Box}";
                Assert.False(pen.Box.IsEmpty || brand.Box.IsEmpty, told);
                Assert.True(pen.Shared(brand) == 0, told);
                Assert.True(corner is Corner.BottomRight or Corner.BottomLeft ? pen.Box.Bottom <= brand.Box.Top + 1 : pen.Box.Top >= brand.Box.Bottom - 1, told);
                Assert.True(pen.Box.Top >= 1 && pen.Box.Bottom <= c.Canvas.Height!.Value - 1, told);
            }
    }

    [Theory]
    [InlineData(null, false)]   // no corner named: it stands at the bottom right, where the name is
    [InlineData(Corner.BottomLeft, false)]
    [InlineData(Corner.TopLeft, false)]
    [InlineData(Corner.TopRight, false)]
    [InlineData(Corner.BottomLeft, true)]
    [InlineData(Corner.TopRight, true)]
    public async Task A_picture_keeps_clear_of_the_name_and_the_logo_however_it_moves(Corner? named, bool upright)
    {
        var corner = named ?? Corner.BottomRight;
        // It hops when the second scene begins, and bounces and leans while it speaks; at 3.6 s it leans the most.
        var frames = new[] { 30, 31, 32, 33, 35, 36, 38, 40 };
        async Task<List<byte[]>> Moving(VideoComposition c)
        {
            using var r = Drawer(c, loud: 1);
            var drawn = new List<byte[]>();
            foreach (int f in frames) drawn.Add((byte[])(await r.RenderAsync(f)).Clone());
            return drawn;
        }
        foreach (double size in new[] { 0.1, 0.45 })
            foreach (bool logo in new[] { false, true })
            {
                if (upright && !logo && corner == Corner.BottomLeft) continue;   // the name is at the top there
                var c = WithPicture(Video(named, upright, size, Code(), Code()));
                if (logo) c.Brand = new BrandLayer { Logo = Png("logo.png", 160, 80), LogoCorner = corner };
                else c.Brand = new BrandLayer { Watermark = "Programming lessons", WatermarkCorner = corner };
                // The name or the logo alone, on empty cards: the code makes room for a logo in an upright video.
                var empty = Alone(c, x => (x.Brand, x.Scenes) = (new BrandLayer(), new() { Card(s => s.Title = null), Card(s => s.Title = null) }));
                foreach (var s in empty.Scenes) s.ShowPresenter = false;
                var brand = await Added(empty, 3.5, x => x.Brand = c.Brand);
                var (with, without) = (await Moving(c), await Moving(Alone(c)));
                for (int k = 0; k < frames.Length; k++)
                {
                    var me = new Part(with[k], without[k], c.Canvas.Width!.Value);
                    string told = $"size {size}, frame {frames[k]}: the picture {me.Box}, the {(logo ? "logo" : "name")} {brand.Box}";
                    Assert.False(me.Box.IsEmpty || brand.Box.IsEmpty, told);
                    Assert.True(corner is Corner.TopLeft or Corner.TopRight ? me.Box.Top >= brand.Box.Bottom - 1 : me.Box.Bottom <= brand.Box.Top + 1, told);
                }
            }
    }

    [Theory]
    [InlineData(Corner.BottomRight, false)]
    [InlineData(Corner.BottomLeft, false)]
    [InlineData(Corner.TopLeft, false)]
    [InlineData(Corner.TopRight, false)]
    [InlineData(Corner.TopLeft, true)]
    [InlineData(Corner.TopRight, true)]
    public async Task The_name_and_a_logo_in_one_corner_stand_one_above_the_other_and_it_keeps_clear_of_both(Corner corner, bool upright)
    {
        bool top = corner is Corner.TopLeft or Corner.TopRight;
        string file = Png("logo.png", 160, 80);
        var c = Video(corner, upright, 0.2, Card(s => s.Title = null), Card(s => s.Title = null));
        var bare = Alone(c);
        var name = await Added(bare, 1.5, x => x.Brand = new BrandLayer { Watermark = "A name", WatermarkCorner = corner });
        var logo = await Added(bare, 1.5, x => x.Brand = new BrandLayer { Logo = file, LogoCorner = corner });
        var both = new BrandLayer { Logo = file, LogoCorner = corner, Watermark = "A name", WatermarkCorner = corner };
        // What is new when the name joins the logo, and the logo is still where it is alone.
        var (with, only) = (Alone(c, x => x.Brand = both), Alone(c, x => x.Brand = new BrandLayer { Logo = file, LogoCorner = corner }));
        var beside = new Part(await Draw(with, 1.5), await Draw(only, 1.5), c.Canvas.Width!.Value);
        Assert.True(beside.Shared(logo) == 0, $"the name {beside.Box}, the logo {logo.Box}");
        Assert.True(top ? beside.Box.Top >= logo.Box.Bottom : beside.Box.Bottom <= logo.Box.Top, $"the name {beside.Box}, the logo {logo.Box}");
        Assert.True(Math.Abs(beside.Box.Left - name.Box.Left) <= 1 && Math.Abs(beside.Box.Width - name.Box.Width) <= 1, $"the name {beside.Box}, alone {name.Box}");
        // And it stands above or below both.
        c.Brand = both;
        var pen = (await Pen(c, 1.5)).Box;
        Assert.True(top ? pen.Top >= beside.Box.Bottom - 1 : pen.Bottom <= beside.Box.Top + 1, $"the pen {pen}, the name {beside.Box}");
    }

    [Fact]
    public async Task The_name_in_another_corner_does_not_move_it()
    {
        foreach (var corner in new[] { Corner.BottomRight, Corner.TopRight, Corner.BottomLeft, Corner.TopLeft })
        {
            var c = Video(corner, false, 0.3, Code());
            var alone = await Pen(c, 1.5);
            c.Brand = new BrandLayer { Watermark = "A name", WatermarkCorner = corner switch { Corner.BottomRight => Corner.TopRight, Corner.TopRight => Corner.BottomRight, _ => Corner.BottomRight } };
            Assert.Equal(alone.Box, (await Pen(c, 1.5)).Box);
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task A_countdown_and_keys_keep_clear_of_it(bool top, bool picture)
    {
        var corner = top ? Corner.TopRight : Corner.BottomRight;
        var place = top ? TextPlace.TopRight : TextPlace.BottomRight;
        Overlay[] signs =
        {
            new() { Type = OverlayType.Countdown, Start = 0.5, Seconds = 4, Text = "Think", Place = place },
            new() { Type = OverlayType.Keys, Start = 0.5, Text = "Ctrl+Shift+P", Place = place },
        };
        foreach (var sign in signs)
            foreach (double size in new[] { 0.17, 0.3 })
            {
                var c = Video(corner, false, size, Code(s => s.Seconds = 6));
                if (picture) WithPicture(c);
                var with = (VideoComposition x) => x.Scenes[0].Overlays.Add(sign);
                async Task<Rect> Sign(VideoComposition v) => (await Added(Alone(v, x => x.Scenes[0].Code = " "), 2.5, with)).Box;
                var usual = await Sign(c);
                var pen = (await Pen(c, 2.5)).Box;
                // Drawn with the pen in the picture.
                var bare = DeliveryPresets.Copy(c);
                bare.Scenes[0].Code = " ";
                var now = (await Added(bare, 2.5, with)).Box;
                string told = $"{sign.Type}, size {size}: {now}, usually {usual}, the pen {pen}";
                Assert.False(now.IsEmpty || usual.IsEmpty || pen.IsEmpty, told);
                Assert.True(top ? now.Top >= pen.Bottom - 1 : now.Bottom <= pen.Top + 1, told);
                Assert.True(now.Top >= 1 && now.Bottom <= 359, told);
                // With the pen at the left, or not in this scene, the sign is where it always was.
                var left = DeliveryPresets.Copy(bare);
                left.Presenter!.Corner = top ? Corner.TopLeft : Corner.BottomLeft;
                Assert.Equal(usual, (await Added(left, 2.5, with)).Box);
            }
    }

    // ------------------------------------------------------------------ at the top left, where the chapter's sign is

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, true)]
    public async Task At_the_top_left_it_stands_under_the_chapters_sign(bool picture, bool ring, bool upright)
    {
        foreach (double size in new[] { 0.1, 0.2, 0.34 })
        {
            var plain = Video(Corner.TopLeft, upright, size, Code(s => s.Chapter = "First steps"), Code(s => s.Chapter = "Second steps"));
            if (picture) WithPicture(plain);
            var c = DeliveryPresets.Copy(plain);
            if (ring) (c.Canvas.ProgressBar, c.Canvas.Progress) = (true, ProgressStyle.Ring);
            else c.Canvas.Signpost = true;
            // The sign is what is new at the top of the frame, higher than the code.
            int height = c.Canvas.Height!.Value;
            var sign = new Part(await Draw(Alone(c), 1.5), await Draw(Alone(plain), 1.5), c.Canvas.Width!.Value, to: height / 5);
            foreach (double time in new[] { 1.5, 3.2 })   // in the second scene it hops
            {
                var pen = await Pen(c, time);
                string told = $"size {size}, at {time} s: {pen.Box} and the sign {sign.Box}";
                Assert.False(pen.Box.IsEmpty || sign.Box.IsEmpty, told);
                Assert.True(pen.Box.Top >= sign.Box.Bottom - 1, told);
                Assert.True(pen.Box.Top <= sign.Box.Bottom + height * 0.09, told);   // just under it
            }
        }
    }

    [Fact]
    public async Task The_chapters_sign_moves_it_in_no_other_corner_and_not_from_scene_to_scene()
    {
        foreach (var corner in new[] { Corner.TopRight, Corner.BottomLeft, Corner.BottomRight })
        {
            var c = Video(corner, false, 0.3, Code(s => s.Chapter = "First steps"), Code());
            var without = (await Pen(c, 1.5)).Box;
            c.Canvas.Signpost = true;
            Assert.Equal(without, (await Pen(c, 1.5)).Box);
        }
        // The opening card shows no sign, and it stands as high there as in the scenes after it.
        var still = Does(PresenterAction.Idle, 0.15);
        var video = Video(Corner.TopLeft, false, 0.3, Card(still), Code(still), Code(still));
        video.Canvas.Signpost = true;
        var (opening, later) = ((await Pen(video, 1.5)).Box, (await Pen(video, 4.5)).Box);
        Assert.Equal(later.Top, opening.Top, 5.0);
        Assert.True(opening.Top > 22, $"{opening}");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_key_term_a_tag_and_a_score_go_beside_it_at_the_top_left(bool picture)
    {
        var order = new KeyTerm { Term = "order", Meaning = "What a customer buys at one time" };
        var level = Enumerable.Repeat(new string(' ', 40), 8).Concat(Enumerable.Repeat(new string('#', 40), 2)).ToList();
        (string What, Scene In, Action<VideoComposition> With)[] signs =
        {
            ("a key term", Code(s => (s.Code, s.Narration, s.Seconds) = (" ", "An order has a total.", 6)), x => x.Terms = new() { order }),
            ("a tag", Code(s => (s.Code, s.Seconds) = (" ", 6)), x => x.Scenes[0].Label = "Coming up"),
            ("a score", new Scene { Kind = SceneKind.Game, Seconds = 6, Game = new Game { Map = level, Sprites = { ["hero"] = new GameSprite { Sheet = "sample:runner", At = new() { 20, 7 } } } } }, x => x.Scenes[0].Game!.Score = true),
        };
        foreach (var (what, scene, with) in signs)
            foreach (double size in new[] { 0.17, 0.34 })
            {
                var c = Video(Corner.TopLeft, false, size, scene, Code());
                if (picture) WithPicture(c);
                var (usual, now, pen) = ((await Added(Alone(c), 2, with)).Box, (await Added(c, 2, with)).Box, (await Pen(c, 2)).Box);
                string told = $"{what}, size {size}: {now}, usually {usual}, the presenter {pen}";
                Assert.False(now.IsEmpty || usual.IsEmpty || pen.IsEmpty, told);
                Assert.True(usual.IntersectsWith(pen), told);   // it would be on it
                Assert.True(now.Left >= pen.Right - 1 && now.Right <= 639, told);
                Assert.True(Math.Abs(now.Top - usual.Top) <= 1 && Math.Abs(now.Width - usual.Width) <= 1 && Math.Abs(now.Height - usual.Height) <= 1, told);
                // With the presenter in another corner it is where it always was.
                var away = DeliveryPresets.Copy(c);
                away.Presenter!.Corner = Corner.BottomLeft;
                Assert.Equal(usual, (await Added(away, 2, with)).Box);
            }
    }

    [Fact]
    public async Task A_wide_key_term_goes_under_it_in_an_upright_video()
    {
        // On a card that shows nothing: code would move down to make room for the label.
        var c = Video(Corner.TopLeft, true, 0.34, Code(), Card(s => (s.Title, s.Narration, s.Seconds) = (null, "An order has a total.", 6)), Code());
        Action<VideoComposition> with = x => x.Terms = new() { new KeyTerm { Term = "order", Meaning = "What a customer buys at one time, with the price of each thing in it and the total" } };
        var (usual, now, pen) = ((await Added(Alone(c), 5, with)).Box, (await Added(c, 5, with)).Box, (await Pen(c, 5)).Box);
        string told = $"{now}, usually {usual}, the pen {pen}";
        Assert.True(usual.IntersectsWith(pen), told);
        Assert.True(now.Top >= pen.Bottom - 1 && now.Bottom < 640 * 0.6, told);
        // As it usually looks; its soft edge shows a little less on the darker ground there.
        Assert.True(now.Left == usual.Left && Math.Abs(now.Width - usual.Width) <= 8 && Math.Abs(now.Height - usual.Height) <= 2, told);
    }

    [Fact]
    public async Task The_confetti_comes_from_where_it_stands()
    {
        foreach (var (corner, upright) in new[] { (Corner.TopRight, false), (Corner.TopRight, true), (Corner.TopLeft, false), (Corner.BottomRight, false) })
        {
            var c = Video(corner, upright, 0.2, Code(Does(PresenterAction.Idle)), Code(Does(PresenterAction.Celebrate)));
            double w = c.Canvas.Width!.Value, h = c.Canvas.Height!.Value;
            var burst = (await Pen(c, 3.4)).Box;
            var pen = (await Pen(c, 2.5)).Box;
            Assert.True(burst.Width > pen.Width * 1.2, $"{corner}: a burst {burst} about the pen {pen}");
            Assert.True(corner is Corner.TopLeft or Corner.TopRight ? burst.Bottom < h * 0.62 : burst.Top > h * 0.3, $"{corner}: {burst}");
            Assert.True(corner is Corner.TopLeft ? burst.Right < w * 0.6 : burst.Left > w * 0.3, $"{corner}: {burst}");
        }
    }
}
