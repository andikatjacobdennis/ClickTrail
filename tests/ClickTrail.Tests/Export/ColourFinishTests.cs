using System.Diagnostics;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Model;
using ClickTrail.Core.Storage;
using ClickTrail.Core.Video;
using ClickTrail.Export;
using ClickTrail.Windows;
using Xunit;
using Xunit.Abstractions;

namespace ClickTrail.Tests.Export;

/// <summary>
/// Colour and finish: the everyday adjustments, look files, ready-made looks, grain, vignette and light leaks, picture
/// fixes (sharpen, less noise, green and blue screens, automatic exposure and white balance) and safe-area guides.
/// Everything is off unless the composition asks for it.
/// </summary>
public sealed class ColourFinishTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly ITestOutputHelper _output;

    public ColourFinishTests(ITestOutputHelper output) => _output = output;

    public void Dispose() => _dir.Dispose();

    // ------------------------------------------------------------------ helpers

    private string Png(string name, int w, int h, Func<int, int, (int R, int G, int B, int A)> at)
    {
        var px = Pixels(w, h, at);
        var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bmp));
        var path = Path.Combine(_dir.Path, name);
        using (var fs = File.Create(path)) encoder.Save(fs);
        return path;
    }

    /// <summary>Straight BGRA pixels from a function of (x, y).</summary>
    private static byte[] Pixels(int w, int h, Func<int, int, (int R, int G, int B, int A)> at)
    {
        var px = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                var (r, g, b, a) = at(x, y);
                int i = (y * w + x) * 4;
                px[i] = (byte)Math.Clamp(b, 0, 255);
                px[i + 1] = (byte)Math.Clamp(g, 0, 255);
                px[i + 2] = (byte)Math.Clamp(r, 0, 255);
                px[i + 3] = (byte)Math.Clamp(a, 0, 255);
            }
        return px;
    }

    /// <summary>Saves a frame for a check by eye when CT_SNAPSHOT_DIR is set.</summary>
    private static void Keep(string name, byte[] frame, int w, int h)
    {
        var dir = Environment.GetEnvironmentVariable("CT_SNAPSHOT_DIR");
        if (string.IsNullOrEmpty(dir)) return;
        Directory.CreateDirectory(dir);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, frame, w * 4)));
        using var fs = File.Create(Path.Combine(dir, name + ".png"));
        encoder.Save(fs);
    }

    private static async Task<byte[]> Frame(VideoComposition c, int index, IReadOnlyDictionary<int, string>? shots = null)
    {
        using var r = new CompositionRenderer(new CompositionTimeline(c), shots ?? new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>());
        return await r.RenderAsync(index);
    }

    private static (int R, int G, int B) At(byte[] f, int w, int x, int y) { int i = (y * w + x) * 4; return (f[i + 2], f[i + 1], f[i]); }

    /// <summary>The average colour of a box of a frame.</summary>
    private static (double R, double G, double B) Mean(byte[] f, int w, int x0, int y0, int x1, int y1)
    {
        double r = 0, g = 0, b = 0;
        int n = 0;
        for (int y = y0; y < y1; y++)
            for (int x = x0; x < x1; x++)
            {
                var p = At(f, w, x, y);
                r += p.R; g += p.G; b += p.B; n++;
            }
        return (r / n, g / n, b / n);
    }

    private static VideoComposition PictureVideo(string picture, LookLayer? look = null) => new()
    {
        Canvas = new CanvasLayer { Resolution = "VGA", Fps = 10, ProgressBar = false, Padding = 0, Shadow = false },
        Look = look,
        Scenes = { new Scene { Kind = SceneKind.Image, Image = picture, Seconds = 2 } },
    };

    // ------------------------------------------------------------------ nothing changes unless asked

    [Fact]
    public async Task Without_a_look_or_a_fix_the_frames_are_exactly_as_they_were()
    {
        Assert.Null(Looks.Table(new LookLayer(), null));
        Assert.False(Looks.ChangesColour(new LookLayer { Cube = "film.cube", CubeStrength = 0 }));
        Assert.False(FrameFinish.Wanted(new LookLayer()));
        Assert.False(new PictureFix().Any);
        var random = new Random(1);
        var picture = Png("photo.png", 320, 240, (x, y) => (x % 256, y % 256, random.Next(256), 255));
        var plain = await Frame(PictureVideo(picture), 5);
        var empty = PictureVideo(picture, new LookLayer());
        empty.Fix = new PictureFix();
        Assert.Equal(plain, await Frame(empty, 5));
    }

    // ------------------------------------------------------------------ the four adjustments

    [Fact]
    public void Exposure_works_in_stops_on_the_light_and_rolls_off_into_white_instead_of_clipping()
    {
        (double R, double G, double B) Up(double stops, double v) => Looks.Grade(new Tone(stops, 0, 0, 0), null, 0, v, v, v);
        // One stop doubles the light of a mid-grey (0.5 as seen is 0.214 of the light; 0.428 is 0.686 as seen).
        Assert.Equal(0.686, Up(1, 0.5).R, 3);
        Assert.Equal(0.361, Up(-1, 0.5).R, 3);
        Assert.Equal(0, Up(1, 0).R, 6);
        Assert.Equal(1, Up(1, 1).R, 6);                                          // white stays white
        Assert.Equal(1, Up(0.1, 1).R, 6);                                        // even a small push keeps white white
        double last = -1;
        for (int i = 0; i <= 100; i++)
        {
            double v = Up(2, i / 100.0).R;
            Assert.True(v >= last, "brighter in, brighter out");
            last = v;
        }
        Assert.True(Up(2, 0.9).R < 0.999, "highlights keep some detail two stops up");
    }

    [Fact]
    public void Contrast_saturation_and_temperature_do_what_they_say_and_keep_black_and_white()
    {
        (double R, double G, double B) G(Tone t, double r, double g, double b) => Looks.Grade(t, null, 0, r, g, b);
        var more = new Tone(0, 0.5, 0, 0);
        Assert.True(G(more, 0.25, 0.25, 0.25).R < 0.25);
        Assert.True(G(more, 0.75, 0.75, 0.75).R > 0.75);
        Assert.Equal(0.5, G(more, 0.5, 0.5, 0.5).R, 6);
        Assert.Equal(0, G(more, 0, 0, 0).R, 6);
        Assert.Equal(1, G(more, 1, 1, 1).R, 6);
        Assert.True(G(new Tone(0, -0.5, 0, 0), 0.25, 0.25, 0.25).R > 0.25);

        var grey = G(new Tone(0, 0, -1, 0), 0.8, 0.3, 0.2);
        Assert.Equal(grey.R, grey.G, 6);
        Assert.Equal(grey.G, grey.B, 6);
        var rich = G(new Tone(0, 0, 0.5, 0), 0.6, 0.4, 0.3);
        Assert.Equal(1.5 * (0.6 - 0.3), rich.R - rich.B, 6);

        var warm = G(new Tone(0, 0, 0, 0.5), 0.5, 0.5, 0.5);
        Assert.True(warm.R > warm.G && warm.G > warm.B);
        var cool = G(new Tone(0, 0, 0, -0.5), 0.5, 0.5, 0.5);
        Assert.True(cool.B > cool.G && cool.G > cool.R);
        var white = G(new Tone(0, 0, 0, 0.5), 1, 1, 1);
        Assert.Equal(1, Math.Max(white.R, Math.Max(white.G, white.B)), 6); // white stays as bright
    }

    [Fact]
    public void The_ready_made_looks_each_have_their_own_character_and_add_to_the_adjustments()
    {
        var chart = new List<(double, double, double)>();
        for (int i = 0; i < 5; i++)
            for (int j = 0; j < 5; j++)
                for (int k = 0; k < 5; k++) chart.Add((0.1 + 0.2 * i, 0.1 + 0.2 * j, 0.1 + 0.2 * k));
        (double Warmth, double Colour) Measure(string preset)
        {
            var t = Looks.Table(new LookLayer { Preset = preset }, null)!;
            var after = chart.Select(c => t.Apply(c.Item1, c.Item2, c.Item3)).ToList();
            return (after.Average(c => c.R - c.B), after.Average(c => Math.Max(c.R, Math.Max(c.G, c.B)) - Math.Min(c.R, Math.Min(c.G, c.B))));
        }
        double colourBefore = chart.Average(c => Math.Max(c.Item1, Math.Max(c.Item2, c.Item3)) - Math.Min(c.Item1, Math.Min(c.Item2, c.Item3)));
        var warm = Measure("warm");
        var cool = Measure("cool");
        var cinematic = Measure("cinematic");
        var clean = Measure("clean");
        _output.WriteLine($"warmth: warm {warm.Warmth:0.000}, cool {cool.Warmth:0.000}; colour: before {colourBefore:0.000}, cinematic {cinematic.Colour:0.000}, clean {clean.Colour:0.000}");
        Assert.True(warm.Warmth > 0.03);
        Assert.True(cool.Warmth < -0.03);
        Assert.True(cinematic.Colour < colourBefore);
        Assert.True(clean.Colour > colourBefore);
        // Cinematic: blue-green shadows, warm highlights.
        var film = Looks.Table(new LookLayer { Preset = "cinematic" }, null)!;
        var shadow = film.Apply(0.15, 0.15, 0.15);
        var light = film.Apply(0.85, 0.85, 0.85);
        Assert.True(shadow.B > shadow.R);
        Assert.True(light.R > light.B);
        // Clean: a little more contrast.
        var crisp = Looks.Table(new LookLayer { Preset = "clean" }, null)!;
        Assert.True(crisp.Apply(0.25, 0.25, 0.25).R < 0.25 && crisp.Apply(0.75, 0.75, 0.75).R > 0.75);
        // A preset and the look's own values add up: warm, then cooled back, is neutral again.
        var undone = Looks.Table(new LookLayer { Preset = "warm", Temperature = -0.3 }, null)!.Apply(0.5, 0.5, 0.5);
        Assert.Equal(undone.R, undone.B, 2);
    }

    // ------------------------------------------------------------------ tables and look files

    [Fact]
    public void A_table_is_exact_for_straight_line_looks_and_the_frame_grader_matches_it_pixel_for_pixel()
    {
        var swap = ColourLut.Build(9, (r, g, b) => (g, b * 0.5 + 0.25, r));
        var random = new Random(2);
        for (int i = 0; i < 2000; i++)
        {
            double r = random.NextDouble(), g = random.NextDouble(), b = random.NextDouble();
            var o = swap.Apply(r, g, b);
            Assert.Equal(g, o.R, 5);
            Assert.Equal(b * 0.5 + 0.25, o.G, 5);
            Assert.Equal(r, o.B, 5);
        }
        // Graded frames: a frame of random colours (each worked out) and a screen-like one (few colours, mostly found).
        var curve = Looks.Table(new LookLayer { Preset = "cinematic", Exposure = 0.4 }, null)!;
        int w = 640, h = 240;
        var noisy = Pixels(w, h, (x, y) => (random.Next(256), random.Next(256), random.Next(256), 255));
        var screen = Pixels(w, h, (x, y) => x < 100 ? (30, 41, 59, 255) : y < 40 ? (245, 194, 61, 255) : (x + y) % 37 == 0 ? (20, 20, 20, 255) : (255, 255, 255, 255));
        var grader = new FrameGrader();
        foreach (var (frame, name) in new[] { (noisy, "random"), (screen, "screen") })
        {
            var graded = (byte[])frame.Clone();
            grader.Apply(graded, curve);
            _output.WriteLine($"{name}: {grader.WorkedOut} colours worked out for {w * h} pixels");
            for (int i = 0; i < frame.Length; i += 4)
            {
                var want = curve.Apply(frame[i + 2] / 255.0, frame[i + 1] / 255.0, frame[i] / 255.0);
                Assert.InRange(graded[i + 2], want.R * 255 - 1, want.R * 255 + 1);
                Assert.InRange(graded[i + 1], want.G * 255 - 1, want.G * 255 + 1);
                Assert.InRange(graded[i], want.B * 255 - 1, want.B * 255 + 1);
                Assert.Equal(255, graded[i + 3]);
            }
            if (name == "screen") Assert.True(grader.WorkedOut <= 4);
        }
        // Another table: the colours remembered for the first are forgotten.
        var other = ColourLut.Build(17, (r, g, b) => (1 - r, 1 - g, 1 - b));
        var again = (byte[])screen.Clone();
        grader.Apply(again, other);
        Assert.Equal(255 - 30, again[2]);
        // A blend changed in place is a new table too.
        var blend = other.Blank();
        blend.BlendOf(ColourLut.Identity(17), other, 0);
        var half = (byte[])screen.Clone();
        grader.Apply(half, blend);
        Assert.Equal(30, half[2]);
        blend.BlendOf(ColourLut.Identity(17), other, 1);
        half = (byte[])screen.Clone();
        grader.Apply(half, blend);
        Assert.Equal(225, half[2]);
    }

    [Fact]
    public void A_look_without_a_look_file_takes_the_quick_way_and_it_matches_the_look_exactly()
    {
        var random = new Random(9);
        var grader = new FrameGrader();
        foreach (var look in new[]
                 {
                     new LookLayer { Preset = "cinematic", Exposure = 0.4 }, new LookLayer { Preset = "warm", Saturation = -0.4, Contrast = 0.3 },
                     new LookLayer { Temperature = -0.7, Exposure = -0.5 }, new LookLayer { Saturation = 0.8 },
                 })
        {
            var curves = Looks.Curves(look)!;
            var tone = Looks.ToneOf(look);
            var px = Pixels(300, 200, (x, y) => (random.Next(256), random.Next(256), random.Next(256), 255));
            var graded = (byte[])px.Clone();
            grader.Apply(graded, curves);
            for (int i = 0; i < px.Length; i += 4)
            {
                var want = Looks.Grade(tone, null, 0, px[i + 2] / 255.0, px[i + 1] / 255.0, px[i] / 255.0);
                Assert.InRange(graded[i + 2], want.R * 255 - 1, want.R * 255 + 1);
                Assert.InRange(graded[i + 1], want.G * 255 - 1, want.G * 255 + 1);
                Assert.InRange(graded[i], want.B * 255 - 1, want.B * 255 + 1);
            }
        }
        Assert.Null(Looks.Curves(new LookLayer()));                         // nothing to do
        Assert.Null(Looks.Curves(new LookLayer { Cube = "film.cube" }));      // a look file needs the table
        Assert.NotNull(Looks.Curves(new LookLayer { Cube = "film.cube", CubeStrength = 0, Contrast = 0.2 }));
    }

    [Fact]
    public void See_through_pixels_are_graded_as_the_colour_they_show_and_stay_as_see_through()
    {
        var swap = ColourLut.Build(17, (r, g, b) => (b, g, r));
        // Premultiplied: the colour (200, 100, 50) at half strength.
        var px = new byte[] { 25, 50, 100, 128, 0, 0, 0, 0 };
        new FrameGrader().Apply(px, swap);
        Assert.Equal(128, px[3]);
        Assert.InRange(px[2], 24, 26);              // red now shows what blue showed
        Assert.InRange(px[0], 99, 101);
        Assert.True(px[0] <= px[3] && px[1] <= px[3] && px[2] <= px[3]);
        Assert.Equal(new byte[] { 0, 0, 0, 0 }, px[4..]);
    }

    private static string IdentityCube(int n, Func<double, double, double, (double, double, double)>? f = null)
    {
        var sb = new System.Text.StringBuilder("# made for a test\nTITLE \"Test\"\nLUT_3D_SIZE " + n + "\n");
        for (int b = 0; b < n; b++)
            for (int g = 0; g < n; g++)
                for (int r = 0; r < n; r++)
                {
                    double R = r / (n - 1.0), G = g / (n - 1.0), B = b / (n - 1.0);
                    var (x, y, z) = f?.Invoke(R, G, B) ?? (R, G, B);
                    sb.Append(System.FormattableString.Invariant($"{x:0.######} {y:0.######} {z:0.######}\n"));
                }
        return sb.ToString();
    }

    [Fact]
    public void Look_files_are_read_as_the_format_describes_and_mistakes_are_named_with_their_line()
    {
        var same = CubeLook.Parse(IdentityCube(17));
        Assert.Equal("Test", same.Title);
        Assert.True(same.Is3D);
        var random = new Random(3);
        for (int i = 0; i < 500; i++)
        {
            double r = random.NextDouble(), g = random.NextDouble(), b = random.NextDouble();
            var o = same.Apply(r, g, b);
            Assert.Equal(r, o.R, 5);
            Assert.Equal(g, o.G, 5);
            Assert.Equal(b, o.B, 5);
        }
        var invert = CubeLook.Parse(IdentityCube(2, (r, g, b) => (1 - r, 1 - g, 1 - b)));
        Assert.Equal(0.7, invert.Apply(0.3, 0.6, 0.9).R, 6);
        var oneD = CubeLook.Parse("LUT_1D_SIZE 3\n0 0 0\n0.25 0.5 0.75\n1 1 1\n");
        Assert.False(oneD.Is3D);
        var curve = oneD.Apply(0.5, 0.5, 0.5);
        Assert.Equal((0.25, 0.5, 0.75), (curve.R, curve.G, curve.B));
        var wide = CubeLook.Parse("DOMAIN_MIN 0 0 0\nDOMAIN_MAX 2 2 2\nLUT_1D_SIZE 2\n0 0 0\n1 1 1\n");
        Assert.Equal(0.5, wide.Apply(1, 1, 1).R, 6);
        // Half of the inverting look: every colour half way to its opposite, which is mid-grey.
        var half = Looks.Table(new LookLayer { Cube = "invert.cube", CubeStrength = 0.5 }, invert)!.Apply(0.2, 0.9, 0.4);
        Assert.Equal(0.5, half.R, 3);
        Assert.Equal(0.5, half.G, 3);

        string Why(string text) => Assert.Throws<InvalidDataException>(() => CubeLook.Parse(text, "bad.cube")).Message;
        Assert.Contains("no LUT_3D_SIZE", Why("TITLE \"x\"\n"));
        Assert.Contains("line 1", Why("0 0 0\n"));
        Assert.Contains("3 entries; its size calls for 8", Why("LUT_3D_SIZE 2\n0 0 0\n1 1 1\n0 1 0\n"));
        Assert.Contains("line 3: \"x\" is not a number", Why("LUT_3D_SIZE 2\n0 0 0\n0 x 0\n"));
        Assert.Contains("2 to 129", Why("LUT_3D_SIZE 400\n"));
        Assert.Contains("bad.cube", Why("LUT_3D_SIZE 2\n"));
        var missing = Assert.Throws<InvalidDataException>(() => CubeLook.Load(Path.Combine(_dir.Path, "gone.cube")));
        Assert.Contains("gone.cube", missing.Message);
    }

    [Fact]
    public async Task A_look_file_colours_the_rendered_video_and_one_that_cannot_be_read_stops_it_before_the_voice()
    {
        var cube = Path.Combine(_dir.Path, "invert.cube");
        File.WriteAllText(cube, IdentityCube(5, (r, g, b) => (1 - r, 1 - g, 1 - b)));
        var picture = Png("grey.png", 320, 240, (x, y) => (60, 120, 200, 255));
        var frame = await Frame(PictureVideo(picture, new LookLayer { Cube = cube }), 5);
        var c = Mean(frame, 640, 300, 220, 340, 260);
        _output.WriteLine($"inverted: {c.R:0} {c.G:0} {c.B:0}");
        Assert.InRange(c.R, 193, 197);
        Assert.InRange(c.B, 53, 57);

        var video = PictureVideo(picture, new LookLayer { Cube = Path.Combine(_dir.Path, "missing.cube") });
        video.Canvas.Fps = 15;
        var spoken = new CountingNarrator();
        video.Scenes[0].Narration = "Hello there.";
        var problem = Assert.Throws<ExportException>(() =>
            new VideoWriter(spoken).WriteComposition(new MemoryStream(), video, null, new Dictionary<int, string>(), false, null, CancellationToken.None));
        Assert.Contains("missing.cube", problem.Message);
        Assert.Equal(0, spoken.Calls);
    }

    private sealed class CountingNarrator : INarrator
    {
        public int Calls;
        public bool IsAvailable => true;
        public IReadOnlyList<string> Voices => new[] { "Test voice" };
        public Task<PcmAudio?> SpeakAsync(string text, string? voice, CancellationToken ct = default)
        {
            Calls++;
            return Task.FromResult<PcmAudio?>(new PcmAudio(22050, new short[22050]));
        }
    }

    // ------------------------------------------------------------------ looks in the video

    [Fact]
    public async Task A_scene_look_is_used_instead_of_the_video_look_and_a_fade_goes_from_one_to_the_other()
    {
        var picture = Png("neutral.png", 320, 240, (x, y) => (120, 120, 120, 255));
        var c = new VideoComposition
        {
            Canvas = new CanvasLayer { Resolution = "VGA", Fps = 10, ProgressBar = false, Padding = 0, Shadow = false, TransitionSeconds = 1 },
            Look = new LookLayer { Temperature = 1 },
            Scenes =
            {
                new Scene { Kind = SceneKind.Image, Image = picture, Seconds = 2 },
                new Scene { Kind = SceneKind.Image, Image = picture, Seconds = 3, Look = new LookLayer { Temperature = -1 } },
            },
        };
        var timeline = new CompositionTimeline(c);
        using var r = new CompositionRenderer(timeline, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>());
        double start = timeline.Starts[1];
        var warm = Mean(await r.RenderAsync(10), 640, 300, 220, 340, 260);
        var cool = Mean(await r.RenderAsync((int)Math.Round((start + 2) * 10)), 640, 300, 220, 340, 260);
        var middle = Mean(await r.RenderAsync((int)Math.Round((start + 0.5) * 10)), 640, 300, 220, 340, 260);
        _output.WriteLine($"warm {warm.R:0}/{warm.B:0}, half way {middle.R:0}/{middle.B:0}, cool {cool.R:0}/{cool.B:0}");
        Assert.True(warm.R > warm.B + 20);
        Assert.True(cool.B > cool.R + 20);
        Assert.InRange(middle.R - middle.B, -8, 8);                      // the same picture, half way between the looks
    }

    [Fact]
    public async Task Still_frames_under_a_look_are_still_copied_but_grain_moves_on_every_frame_and_comes_out_the_same_twice()
    {
        var c = new VideoComposition
        {
            Canvas = new CanvasLayer { Resolution = "VGA", Fps = 10, ProgressBar = false },
            Look = new LookLayer { Preset = "warm", Vignette = 0.6 },
            Scenes = { new Scene { Kind = SceneKind.Card, Title = "Still", Seconds = 4 } },
        };
        var timeline = new CompositionTimeline(c);
        using (var r = new CompositionRenderer(timeline, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>()))
        {
            byte[]? last = null;
            for (int f = 25; f < 35; f++) last = await r.RenderAsync(f);
            Assert.True(r.Reused >= 8, $"{r.Reused} of 10 still frames copied");
            Keep("look-warm-vignette", last!, 640, 480);
        }
        c.Look.Grain = 0.4;
        c.Look.LightLeaks = 0.6;
        byte[] a, b, again;
        using (var r = new CompositionRenderer(timeline, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>()))
        {
            a = await r.RenderAsync(30);
            b = await r.RenderAsync(31);
        }
        using (var r = new CompositionRenderer(timeline, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>())) again = await r.RenderAsync(30);
        Assert.NotEqual(a, b);
        Assert.Equal(a, again);
        Keep("look-grain-leaks", a, 640, 480);
    }

    // ------------------------------------------------------------------ finishing touches

    [Fact]
    public void The_vignette_darkens_the_corners_by_about_half_and_leaves_the_middle()
    {
        int w = 400, h = 300;
        var px = Pixels(w, h, (x, y) => (200, 200, 200, 255));
        new FrameFinish(w, h).Vignette(px, 1);
        Assert.Equal(200, At(px, w, w / 2, h / 2).R);
        Assert.InRange(At(px, w, 0, 0).R, 85, 100);
        int last = 256;
        for (int k = 0; k <= 10; k++)
        {
            int v = At(px, w, w / 2 - (w / 2 - 1) * k / 10, h / 2 - (h / 2 - 1) * k / 10).R;
            Assert.True(v <= last);
            last = v;
        }
    }

    [Fact]
    public void Grain_is_fine_noise_strongest_in_the_mid_tones_and_light_leaks_only_ever_brighten()
    {
        int w = 320, h = 240;
        var grey = Pixels(w, h, (x, y) => (128, 128, 128, 255));
        var finish = new FrameFinish(w, h);
        double Sd(byte[] f) { var v = Enumerable.Range(0, w * h).Select(i => (double)f[i * 4 + 2]).ToList(); double m = v.Average(); return Math.Sqrt(v.Average(x => (x - m) * (x - m))); }
        var strong = finish.Moving(grey, 1, 10, 1, 0);
        var light = finish.Moving(grey, 1, 10, 0.2, 0);
        _output.WriteLine($"grain: {Sd(strong):0.0} levels at 1, {Sd(light):0.0} at 0.2");
        Assert.InRange(Sd(strong), 5, 9);
        Assert.InRange(Sd(light), 0.8, 2.2);
        Assert.InRange(Enumerable.Range(0, w * h).Average(i => strong[i * 4 + 2]), 127.5, 128.5);
        Assert.Equal(strong, finish.Moving(grey, 1, 10, 1, 0));
        Assert.NotEqual(strong, finish.Moving(grey, 1.1, 11, 1, 0));
        // The grain is the same on every channel (no coloured speckles).
        Assert.True(Enumerable.Range(0, w * h).All(i => strong[i * 4] == strong[i * 4 + 1] && strong[i * 4 + 1] == strong[i * 4 + 2]));

        var black = Pixels(w, h, (x, y) => (0, 0, 0, 255));
        var glow = finish.Moving(black, 0, 0, 0, 1);
        var left = At(glow, w, 5, h / 3);
        var middle = At(glow, w, w / 2, h / 2);
        _output.WriteLine($"leak at the left {left}, in the middle {middle}");
        Assert.True(left.R > 40 && left.R > left.G && left.G > left.B, "a warm glow at the left edge");
        Assert.True(middle.R < left.R / 2);
        Assert.NotEqual(glow, finish.Moving(black, 3, 30, 0, 1));
        var white = Pixels(w, h, (x, y) => (255, 255, 255, 255));
        Assert.Equal(white, finish.Moving(white, 0, 0, 0, 1));
        var random = new Random(4);
        var any = Pixels(w, h, (x, y) => (random.Next(256), random.Next(256), random.Next(256), 255));
        var lit = finish.Moving(any, 2, 20, 0, 1);
        for (int i = 0; i < any.Length; i++) Assert.True(lit[i] >= any[i]);
    }

    // ------------------------------------------------------------------ picture fixes

    [Fact]
    public void Sharpening_steepens_edges_and_leaves_flat_parts_alone()
    {
        int w = 60, h = 10;
        // A soft edge: dark to light over 6 pixels.
        var px = Pixels(w, h, (x, y) => { int v = (int)(60 + 140 * Math.Clamp((x - 27) / 6.0, 0, 1)); return (v, v, v, 255); });
        var before = (byte[])px.Clone();
        PictureFixer.Sharpen(px, w, h, 1);
        // The edge's dark shoulder gets darker and its light shoulder lighter: a crisper edge.
        int Across(byte[] f) => Enumerable.Range(24, 13).Max(x => At(f, w, x, 5).R) - Enumerable.Range(24, 13).Min(x => At(f, w, x, 5).R);
        _output.WriteLine($"dark shoulder {At(before, w, 27, 5).R} → {At(px, w, 27, 5).R}, light shoulder {At(before, w, 33, 5).R} → {At(px, w, 33, 5).R}");
        Assert.True(At(px, w, 27, 5).R < At(before, w, 27, 5).R - 5);
        Assert.True(At(px, w, 33, 5).R > At(before, w, 33, 5).R + 5);
        Assert.True(Across(px) > Across(before));
        Assert.Equal(At(before, w, 5, 5), At(px, w, 5, 5));
        Assert.Equal(At(before, w, 55, 5), At(px, w, 55, 5));
    }

    [Fact]
    public void Noise_comes_down_by_more_than_half_and_a_hard_edge_stays_hard()
    {
        int w = 200, h = 100;
        var random = new Random(5);
        double Gauss() => Math.Sqrt(-2 * Math.Log(1 - random.NextDouble())) * Math.Cos(2 * Math.PI * random.NextDouble());
        var px = Pixels(w, h, (x, y) => { int v = x < 100 ? 128 + (int)Math.Round(6 * Gauss()) : x < 150 ? 20 : 235; return (v, v, v, 255); });
        double Sd(byte[] f) { var v = new List<double>(); for (int y = 2; y < h - 2; y++) for (int x = 2; x < 97; x++) v.Add(At(f, w, x, y).R); double m = v.Average(); return Math.Sqrt(v.Average(q => (q - m) * (q - m))); }
        double before = Sd(px);
        PictureFixer.Denoise(px, w, h, 0.6);
        _output.WriteLine($"noise {before:0.0} → {Sd(px):0.0} levels");
        Assert.True(Sd(px) < before / 2);
        Assert.Equal(20, At(px, w, 149, 50).R);
        Assert.Equal(235, At(px, w, 150, 50).R);
    }

    /// <summary>A presenter on a green (or other) screen: an orange-skinned disc, a soft rim mixed with the screen colour, a little noise.</summary>
    private static byte[] OnScreen(int w, int h, (int R, int G, int B) screen, int seed = 6)
    {
        var random = new Random(seed);
        return Pixels(w, h, (x, y) =>
        {
            double d = Math.Sqrt((x - w / 2.0) * (x - w / 2.0) + (y - h / 2.0) * (y - h / 2.0)), k = Math.Clamp((d - 58) / 4, 0, 1);
            int n = random.Next(-5, 6);
            return ((int)(230 * (1 - k) + screen.R * k) + n, (int)(150 * (1 - k) + screen.G * k) + n, (int)(100 * (1 - k) + screen.B * k) + n, 255);
        });
    }

    [Theory]
    [InlineData("green", 30, 180, 60)]
    [InlineData("blue", 30, 70, 200)]
    [InlineData("#00B140", 0, 177, 64)]
    public void A_coloured_screen_is_keyed_out_the_subject_stays_solid_and_the_screen_colour_is_taken_out_of_the_edges(string key, int r, int g, int b)
    {
        int w = 200, h = 200;
        var px = OnScreen(w, h, (r, g, b));
        // A yellow badge in the middle of the subject: green is high in yellow, and it must stay.
        for (int y = 90; y < 110; y++)
            for (int x = 90; x < 110; x++)
                (px[(y * w + x) * 4], px[(y * w + x) * 4 + 1], px[(y * w + x) * 4 + 2]) = (40, 215, 240);
        PictureFixer.Key(px, w, h, key);
        int A(int x, int y) => px[(y * w + x) * 4 + 3];
        Assert.True(A(5, 5) <= 5 && A(190, 100) <= 5, "the screen is see-through");
        Assert.Equal(255, A(100, 100));
        Assert.Equal(255, A(100, 60));
        var rim = Enumerable.Range(0, 360).Select(deg => A(100 + (int)Math.Round(60 * Math.Cos(deg * Math.PI / 180)), 100 + (int)Math.Round(60 * Math.Sin(deg * Math.PI / 180)))).ToList();
        _output.WriteLine($"{key}: rim see-through {rim.Min()} to {rim.Max()}");
        Assert.Contains(rim, a => a is > 20 and < 235);                  // a soft edge, not a jagged one
        int main = PictureFixer.KeyChannel(key)!.Value;
        for (int i = 0; i < px.Length; i += 4)
            if (px[i + 3] > 0) Assert.True(px[i + main] <= Math.Max(px[i + (main + 1) % 3], px[i + (main + 2) % 3]), "no screen colour left in what stays");
        // No tinted rim round the orange subject: the screen's colour is no stronger than the average of the other two
        // anywhere, and against green the edge stays orange (red well above green), not yellow-green.
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = (y * w + x) * 4;
                if (px[i + 3] <= 40 || Math.Abs(x - 100) + Math.Abs(y - 100) <= 30) continue;
                string at = $"the edge at ({x}, {y}) is R{px[i + 2]} G{px[i + 1]} B{px[i]}";
                Assert.True(px[i + main] <= (px[i + (main + 1) % 3] + px[i + (main + 2) % 3]) / 2 + 1, at);
                if (main == 1) Assert.True(px[i + 2] > px[i + 1] + 15, at);
            }
        Assert.Equal((40, 215, 240), (px[(100 * w + 100) * 4], px[(100 * w + 100) * 4 + 1], px[(100 * w + 100) * 4 + 2]));
    }

    [Fact]
    public void Automatic_exposure_and_white_balance_fix_a_dark_blue_webcam_picture_and_leave_a_good_one_almost_alone()
    {
        int w = 240, h = 180;
        var random = new Random(7);
        // A room: varied colours and tones that are grey on average (blue runs the other way to red), then made dark
        // with a blue cast.
        var scene = Pixels(w, h, (x, y) => (40 + x * 190 / w + random.Next(-10, 10), 40 + y * 190 / h + random.Next(-10, 10), 230 - x * 190 / w + random.Next(-10, 10), 255));
        var dark = (byte[])scene.Clone();
        for (int i = 0; i < dark.Length; i += 4)
        {
            // Half as bright, and the bluish light of a webcam set for indoor lamps in daylight.
            dark[i] = (byte)Math.Min(255, dark[i] * 0.5 * 1.15);
            dark[i + 1] = (byte)(dark[i + 1] * 0.5);
            dark[i + 2] = (byte)(dark[i + 2] * 0.5 * 0.92);
        }
        (double R, double G, double B, double Median) Measure(byte[] f)
        {
            var l = new List<int>();
            double r = 0, g = 0, b = 0;
            for (int i = 0; i < f.Length; i += 4) { r += f[i + 2]; g += f[i + 1]; b += f[i]; l.Add((54 * f[i + 2] + 183 * f[i + 1] + 19 * f[i]) >> 8); }
            l.Sort();
            int n = f.Length / 4;
            return (r / n, g / n, b / n, l[n / 2] / 255.0);
        }
        var before = Measure(dark);
        PictureFixer.AutoColour(dark, w, h);
        var after = Measure(dark);
        _output.WriteLine($"before R {before.R:0} G {before.G:0} B {before.B:0} middle {before.Median:0.00}; after R {after.R:0} G {after.G:0} B {after.B:0} middle {after.Median:0.00}");
        Assert.True(Math.Abs(after.B / after.R - 1) < Math.Abs(before.B / before.R - 1) / 2, "the blue cast is mostly gone");
        Assert.InRange(after.Median, 0.33, 0.62);

        // Well exposed (true black to true white, the middle in the middle) and grey on average.
        var good = Pixels(w, h, (x, y) => (x * 255 / (w - 1), y * 255 / (h - 1), 255 - x * 255 / (w - 1), 255));
        var kept = (byte[])good.Clone();
        PictureFixer.AutoColour(kept, w, h);
        double change = Enumerable.Range(0, good.Length).Where(i => i % 4 != 3).Average(i => Math.Abs(kept[i] - good[i]));
        _output.WriteLine($"a good picture changes by {change:0.0} levels on average");
        Assert.True(change < 4);
    }

    [Fact]
    public async Task A_green_screen_presenter_is_keyed_out_in_the_video_itself()
    {
        var presenter = Path.Combine(_dir.Path, "presenter.png");
        var px = OnScreen(200, 200, (30, 180, 60));
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(200, 200, 96, 96, PixelFormats.Bgra32, null, px, 800)));
        using (var fs = File.Create(presenter)) encoder.Save(fs);
        VideoComposition Made(PictureFix? fix) => new()
        {
            Canvas = new CanvasLayer { Resolution = "VGA", Fps = 10, ProgressBar = false },
            Presenter = new PresenterLayer { Image = presenter, Size = 0.4, Fix = fix },
            Scenes = { new Scene { Kind = SceneKind.Code, Code = "let x = 1;", Seconds = 3 } },
        };
        int Green(byte[] f) => Enumerable.Range(0, f.Length / 4).Count(i => f[i * 4 + 1] - Math.Max(f[i * 4], f[i * 4 + 2]) > 60);
        var plain = await Frame(Made(null), 20);
        var keyed = await Frame(Made(new PictureFix { Key = "green", Auto = true, Denoise = 0.3 }), 20);
        _output.WriteLine($"green pixels: {Green(plain)} as shot, {Green(keyed)} keyed");
        Assert.True(Green(plain) > 5000);
        Assert.Equal(0, Green(keyed));
        Keep("presenter-keyed", keyed, 640, 480);
    }

    // ------------------------------------------------------------------ settings

    [Fact]
    public void Looks_and_fixes_are_checked_kept_in_the_composition_and_their_files_found_beside_it()
    {
        var c = new VideoComposition
        {
            Look = new LookLayer { Preset = "sepia", Exposure = 3, Contrast = 2, Grain = -1, Cube = "film.png" },
            Fix = new PictureFix { Sharpen = 2, Key = "#808080" },
            Presenter = new PresenterLayer { Style = "mascot", Fix = new PictureFix { Denoise = 1.5 } },
            Scenes = { new Scene { Kind = SceneKind.Card, Title = "x", Look = new LookLayer { LightLeaks = 4 }, Fix = new PictureFix { Key = "purple" } } },
        };
        var problems = c.Validate().ToList();
        foreach (var expected in new[] { "\"look.preset\" must be one of: clean, warm, cool, cinematic", "\"look.exposure\" must be -2 to 2", "\"look.contrast\" must be -1 to 1",
                     "\"look.grain\" must be 0 to 1", "\"look.cube\" must be a look file ending in .cube", "\"fix.sharpen\" must be 0 to 1", "\"fix.key\" must be",
                     "\"presenter.fix.denoise\" must be 0 to 1", "Scene 1: \"look.lightLeaks\" must be 0 to 1", "Scene 1: \"fix.key\" must be" })
            Assert.Contains(problems, p => p.Contains(expected));

        var good = new VideoComposition
        {
            Look = new LookLayer { Preset = "cinematic", Cube = "looks/film.cube", CubeStrength = 0.6, Grain = 0.2 },
            Fix = new PictureFix { Sharpen = 0.3 },
            Canvas = new CanvasLayer { SafeAreas = true },
            Scenes = { new Scene { Kind = SceneKind.Card, Title = "x", Look = new LookLayer { Temperature = 0.4 }, Fix = new PictureFix { Key = "green", Auto = true } } },
        };
        Assert.Empty(good.Validate());
        var back = VideoComposition.FromJson(good.ToJson());
        Assert.Equal("cinematic", back.Look!.Preset);
        Assert.Equal(0.6, back.Look.CubeStrength);
        Assert.Equal(0.3, back.Fix!.Sharpen);
        Assert.True(back.Canvas.SafeAreas);
        Assert.Equal(0.4, back.Scenes[0].Look!.Temperature);
        Assert.True(back.Scenes[0].Fix!.Auto);
        Assert.DoesNotContain("\"any\"", good.ToJson(), StringComparison.OrdinalIgnoreCase);
        back.ResolvePaths(_dir.Path);
        Assert.Equal(Path.Combine(_dir.Path, "looks", "film.cube"), back.Look.Cube);
    }

    // ------------------------------------------------------------------ safe areas

    [Fact]
    public async Task Safe_area_guides_show_on_a_check_render_and_the_text_crossing_them_is_listed()
    {
        var wide = new VideoComposition
        {
            Title = "Guides",
            Canvas = new CanvasLayer { Resolution = "VGA", Fps = 10, ProgressBar = false, SafeAreas = true },
            Brand = new BrandLayer { Watermark = "my channel" },
            Scenes = { new Scene { Kind = SceneKind.Card, Title = "Safely in the middle", Seconds = 2 } },
        };
        var timeline = new CompositionTimeline(wide);
        using (var r = new CompositionRenderer(timeline, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>()))
        {
            var found = SafeAreaCheck.Find(timeline, r);
            foreach (var f in found) _output.WriteLine($"scene {f.Scene + 1} at {f.Time:0.0}: \"{f.Text}\" {f.Why}");
            Assert.Contains(found, f => f.Text == "my channel" && f.Why.Contains("outer 5%"));
            Assert.DoesNotContain(found, f => f.Text.Contains("Safely"));
        }
        // The guide: a dashed yellow line 5% in from the edge (x = 32 on a 640-wide frame).
        var guided = await Frame(wide, 15);
        wide.Canvas.SafeAreas = false;
        var plain = await Frame(wide, 15);
        Assert.Contains(Enumerable.Range(100, 280), y => At(guided, 640, 32, y) != At(plain, 640, 32, y) && At(guided, 640, 32, y).R > 200 && At(guided, 640, 32, y).B < 120);
        Keep("safe-areas-wide", guided, 640, 480);

        var tall = new VideoComposition
        {
            Canvas = new CanvasLayer { Width = 540, Height = 960, Fps = 10, ProgressBar = false, SafeAreas = true, Captions = true },
            Scenes = { new Scene { Kind = SceneKind.Card, Title = "Short", Narration = "Captions sit low on the frame.", Seconds = 3 } },
        };
        var narrated = new CompositionTimeline(tall, new Dictionary<int, double> { [0] = 2.5 });
        using (var r = new CompositionRenderer(narrated, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>()))
        {
            var found = SafeAreaCheck.Find(narrated, r);
            foreach (var f in found) _output.WriteLine($"tall: \"{f.Text}\" {f.Why}");
            // Captions on a vertical video are laid out above the band video sites cover...
            Assert.DoesNotContain(found, f => f.Why.Contains("cover"));
        }
        // ...and text that does reach into it is found.
        Assert.Contains("bottom band", SafeAreas.Problem(60, 960 * 0.85, 200, 30, 540, 960));
        Assert.Contains("buttons on the right", SafeAreas.Problem(470, 600, 50, 30, 540, 960));
        Assert.Null(SafeAreas.Problem(60, 600, 200, 30, 540, 960));
        var tallFrame = await Frame(tall, 15);
        var tintedTop = At(tallFrame, 540, 270, 40);
        tall.Canvas.SafeAreas = false;
        var plainTop = At(await Frame(tall, 15), 540, 270, 40);
        _output.WriteLine($"top band {plainTop} → {tintedTop}");
        Assert.True(tintedTop.R > plainTop.R + 30, "the covered band is tinted red");
        Keep("safe-areas-tall", tallFrame, 540, 960);
    }

    /// <summary>A frame of an MP4, read back by the system's own decoder at full size.</summary>
    private static async Task<byte[]> Decoded(string mp4, double seconds, int w, int h)
    {
        var file = await global::Windows.Storage.StorageFile.GetFileFromPathAsync(mp4);
        var clip = await global::Windows.Media.Editing.MediaClip.CreateFromFileAsync(file);
        var edit = new global::Windows.Media.Editing.MediaComposition();
        edit.Clips.Add(clip);
        using var thumb = await edit.GetThumbnailAsync(TimeSpan.FromSeconds(seconds), w, h, global::Windows.Media.Editing.VideoFramePrecision.NearestFrame);
        using var stream = System.IO.WindowsRuntimeStreamExtensions.AsStreamForRead(thumb);
        var image = new FormatConvertedBitmap(BitmapDecoder.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0], PixelFormats.Bgra32, null, 0);
        var px = new byte[image.PixelWidth * image.PixelHeight * 4];
        image.CopyPixels(px, image.PixelWidth * 4, 0);
        return px;
    }

    /// <summary>How many pixels of two frames differ by more than a few levels in any colour.</summary>
    private static int Changed(byte[] a, byte[] b)
    {
        int n = 0;
        for (int i = 0; i + 2 < Math.Min(a.Length, b.Length); i += 4)
            if (Math.Abs(a[i] - b[i]) > 2 || Math.Abs(a[i + 1] - b[i + 1]) > 2 || Math.Abs(a[i + 2] - b[i + 2]) > 2) n++;
        return n;
    }

    [Fact]
    public async Task A_still_scene_stays_still_once_coded()
    {
        // Window borders, line numbers and code text on a scene where nothing moves: coded at a fixed bit rate, their
        // edges shimmered a few times a second; coded to a quality (the default), frame follows frame unchanged.
        var store = new FileRecordingStore(Path.Combine(_dir.Path, "store"));
        var session = SampleSessions.ThreeSteps();
        session.Id = Guid.NewGuid();
        store.Create(session);
        var exporter = new RecordingExporter(store, new VideoWriter(new CountingNarrator()) { CacheFolder = null });
        var c = new VideoComposition
        {
            Title = "Still",
            Canvas = new CanvasLayer { Resolution = "HD", Fps = 30, ProgressBar = false, Captions = false },
            Scenes =
            {
                new Scene
                {
                    Kind = SceneKind.Code, Title = "Program.cs", Seconds = 3, Language = "csharp",
                    Code = "using System;\n\nclass Program\n{\n    static void Main()\n    {\n        int total = 0;\n        for (int i = 1; i <= 10; i++)\n            total += i;\n        Console.WriteLine(total);\n    }\n}",
                },
            },
        };
        var path = Path.Combine(_dir.Path, "Still.mp4");
        await exporter.ExportAsync(new ExportRequest(session, path, ExportFormat.Mp4, false, Composition: c));
        using var r = new CompositionRenderer(new CompositionTimeline(c), new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>());
        int drawn = 0, coded = 0;
        byte[]? lastDrawn = null, lastCoded = null;
        for (int k = 60; k < 64; k++)
        {
            var d = await r.RenderAsync(k);
            var e = await Decoded(path, (k + 0.5) / 30, 1280, 720);
            if (lastDrawn is not null) { drawn = Math.Max(drawn, Changed(lastDrawn, d)); coded = Math.Max(coded, Changed(lastCoded!, e)); }
            (lastDrawn, lastCoded) = (d, e);
        }
        _output.WriteLine($"most pixels changed from one frame to the next: drawn {drawn}, coded {coded}");
        Assert.True(coded <= drawn + 40, $"drawn {drawn}, coded {coded}");
    }

    [Fact]
    public async Task A_check_render_writes_the_safe_area_list_beside_the_video()
    {
        var store = new FileRecordingStore(Path.Combine(_dir.Path, "store"));
        var session = SampleSessions.ThreeSteps();
        session.Id = Guid.NewGuid();
        store.Create(session);
        var exporter = new RecordingExporter(store, new VideoWriter(new CountingNarrator()));
        var c = new VideoComposition
        {
            Title = "Check",
            Canvas = new CanvasLayer { Resolution = "VGA", Fps = 15, SafeAreas = true },
            Brand = new BrandLayer { Watermark = "corner text" },
            Look = new LookLayer { Preset = "clean" },
            Scenes = { new Scene { Kind = SceneKind.Card, Title = "Hello", Seconds = 1.5 } },
        };
        var path = Path.Combine(_dir.Path, "Check.mp4");
        await exporter.ExportAsync(new ExportRequest(session, path, ExportFormat.Mp4, false, Composition: c));
        var report = File.ReadAllText(Path.Combine(_dir.Path, "Check.safe-areas.txt"));
        _output.WriteLine(report);
        Assert.Contains("\"corner text\" reaches into the outer 5% of the frame", report);
        c.Canvas.SafeAreas = false;
        var final = Path.Combine(_dir.Path, "Final.mp4");
        await exporter.ExportAsync(new ExportRequest(session, final, ExportFormat.Mp4, false, Composition: c));
        Assert.False(File.Exists(Path.Combine(_dir.Path, "Final.safe-areas.txt")));
    }

    // ------------------------------------------------------------------ speed

    [Fact]
    public async Task A_look_adds_little_to_drawing_a_full_hd_frame_that_changes_every_time()
    {
        // The hardest case: a Full HD photo (almost every pixel its own colour) under a slow zoom, so no frame repeats.
        var random = new Random(10);
        var photo = Png("big-photo.png", 1920, 1080, (x, y) => (x * 255 / 1920 + random.Next(-6, 7), y * 255 / 1080 + random.Next(-6, 7), (x + y) * 255 / 3000 + random.Next(-6, 7), 255));
        VideoComposition Made(LookLayer? look) => new()
        {
            Canvas = new CanvasLayer { Resolution = "Full HD", Fps = 30, ProgressBar = false },
            Look = look,
            Scenes = { new Scene { Kind = SceneKind.Image, Image = photo, Seconds = 4, Zooms = { new Zoom { Start = 0.5, Ease = 3, X = 700, Y = 400, Width = 520, Height = 280, Scale = 1.6 } } } },
        };
        // The three are timed frame by frame in turn, so other work on the computer slows each of them alike.
        var looks = new LookLayer?[] { null, new() { Preset = "cinematic", Exposure = 0.2 }, new() { Preset = "cinematic", Vignette = 0.4, Grain = 0.2, LightLeaks = 0.3 } };
        var renderers = looks.Select(l => new CompositionRenderer(new CompositionTimeline(Made(l)), new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>())).ToArray();
        var spent = new double[looks.Length];
        try
        {
            foreach (var r in renderers) await r.RenderAsync(20);
            for (int f = 21; f < 41; f++)
                for (int i = 0; i < renderers.Length; i++)
                {
                    var watch = Stopwatch.StartNew();
                    await renderers[i].RenderAsync(f);
                    spent[i] += watch.Elapsed.TotalMilliseconds;
                }
            Assert.All(renderers, r => Assert.Equal(0, r.Reused));
        }
        finally { foreach (var r in renderers) r.Dispose(); }
        double plain = spent[0] / 20, graded = spent[1] / 20, finished = spent[2] / 20;
        _output.WriteLine($"Full HD frame of a zooming photo: {plain:0} ms drawn as it is, {graded:0} ms with a look (+{graded - plain:0} ms), " +
                          $"{finished:0} ms with a look, vignette, grain and light leaks (+{finished - plain:0} ms)");
        // Generous: this computer runs other work too. The numbers above are the measure.
        Assert.True(graded < plain * 3 + 100, $"{graded:0} ms against {plain:0} ms");
        Assert.True(finished < plain * 4 + 200, $"{finished:0} ms against {plain:0} ms");
    }

    [Fact]
    public void Colour_and_finish_keep_up_with_full_hd_frames()
    {
        int w = 1920, h = 1080;
        var random = new Random(8);
        // A screen: flat panels, a title bar, lines of small text (dark marks with soft edges).
        var screen = Pixels(w, h, (x, y) =>
            y < 60 ? (32, 41, 59, 255) : x < 300 ? (241, 245, 249, 255) : (y / 18 % 2 == 0 && x % 9 < 6 && x < 1500) ? (40 + (x % 9) * 20, 40 + (x % 9) * 20, 50 + (x % 9) * 20, 255) : (255, 255, 255, 255));
        // A photo: smooth colour everywhere with fine noise (almost every pixel its own colour).
        var photo = Pixels(w, h, (x, y) => (x * 255 / w + random.Next(-6, 7), y * 255 / h + random.Next(-6, 7), (x + y) * 255 / (w + h) + random.Next(-6, 7), 255));
        var look = new LookLayer { Preset = "cinematic", Exposure = 0.3 };
        var table = Looks.Table(look, null)!;
        var curves = Looks.Curves(look)!;
        var grader = new FrameGrader();
        var finish = new FrameFinish(w, h);
        double Time(Action work, int rounds = 6)
        {
            work();
            var watch = Stopwatch.StartNew();
            for (int i = 0; i < rounds; i++) work();
            return watch.Elapsed.TotalMilliseconds / rounds;
        }
        var a = (byte[])screen.Clone();
        var b = (byte[])photo.Clone();
        double screenMs = Time(() => { Buffer.BlockCopy(screen, 0, a, 0, a.Length); grader.Apply(a, table); });
        double photoMs = Time(() => { Buffer.BlockCopy(photo, 0, b, 0, b.Length); grader.Apply(b, table); });
        double screenCurvesMs = Time(() => { Buffer.BlockCopy(screen, 0, a, 0, a.Length); grader.Apply(a, curves); });
        double photoCurvesMs = Time(() => { Buffer.BlockCopy(photo, 0, b, 0, b.Length); grader.Apply(b, curves); });
        double vignetteMs = Time(() => finish.Vignette(a, 0.5));
        int frame = 0;
        double movingMs = Time(() => finish.Moving(a, frame / 30.0, frame++, 0.3, 0.5));
        double tableMs = Time(() => Looks.Table(new LookLayer { Preset = "warm", Contrast = 0.1 }, null), 3);
        bool optimised = typeof(FrameGrader).Assembly.GetCustomAttributes(typeof(DebuggableAttribute), false)
            .OfType<DebuggableAttribute>().All(d => !d.IsJITOptimizerDisabled);
        _output.WriteLine($"Full HD frame ({(optimised ? "optimised" : "unoptimised")} build): a look without a look file on a screen {screenCurvesMs:0.0} ms, on a photo {photoCurvesMs:0.0} ms; " +
                          $"through a 3D table (a look file) on a screen {screenMs:0.0} ms, on a photo {photoMs:0.0} ms, " +
                          $"vignette {vignetteMs:0.0} ms, grain and light leaks {movingMs:0.0} ms; a look's table made in {tableMs:0.0} ms");
        double slack = optimised ? 1 : 4;
        // Limits for this kind of computer with room to spare (it runs other work too); the numbers above are the measure.
        // These catch a step that became many times slower; this computer runs other work too, so they leave room.
        Assert.True(screenCurvesMs < 40 * slack, $"screen {screenCurvesMs:0.0} ms");
        Assert.True(photoCurvesMs < 300 * slack, $"photo {photoCurvesMs:0.0} ms");
        Assert.True(screenMs < 40 * slack, $"screen through a table {screenMs:0.0} ms");
        Assert.True(photoMs < 400 * slack, $"photo through a table {photoMs:0.0} ms");
        Assert.True(vignetteMs < 40 * slack, $"vignette {vignetteMs:0.0} ms");
        Assert.True(movingMs < 160 * slack, $"grain and leaks {movingMs:0.0} ms");
    }
}
