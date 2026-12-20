using System.Diagnostics;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Model;
using ClickTrail.Core.Video;
using ClickTrail.Windows;
using Xunit;
using Xunit.Abstractions;

namespace ClickTrail.Tests.Export;

/// <summary>
/// How fast colour and finish are on Full HD frames. These run alone, after the other tests: grading and grain work on
/// every core, so with the whole suite running beside them they slowed several times more than a frame drawn as it is,
/// and the limits failed on a fast computer.
/// </summary>
[Collection(nameof(ColourSpeedTests))]
public sealed class ColourSpeedTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly ITestOutputHelper _output;

    public ColourSpeedTests(ITestOutputHelper output) => _output = output;

    public void Dispose() => _dir.Dispose();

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

    private static byte[] Pixels(int w, int h, Func<int, int, (int R, int G, int B, int A)> at) => ColourFinishTests.Pixels(w, h, at);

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

/// <summary>The speed tests run on their own, with no other test beside them.</summary>
[CollectionDefinition(nameof(ColourSpeedTests), DisableParallelization = true)]
public sealed class ColourSpeedTestsAlone;
