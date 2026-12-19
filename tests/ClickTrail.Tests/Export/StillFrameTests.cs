using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Model;
using ClickTrail.Core.Video;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>
/// Still frames are copied rather than drawn again, whatever the scene shows (many pictures, a blurred area, code),
/// and big frames get only as many drawers as memory allows.
/// </summary>
public sealed class StillFrameTests : IDisposable
{
    private readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    private static async Task<(int Reused, byte[] First, byte[] Last)> StillFrames(VideoComposition c, double from, int count, Func<int, (int, int)?>? sizes = null)
    {
        var t = new CompositionTimeline(c, null, sizes);
        using var r = new CompositionRenderer(t, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>());
        int first = (int)(from * c.Canvas.Fps);
        byte[] a = await r.RenderAsync(first), b = a;
        for (int f = first + 1; f < first + count; f++) b = await r.RenderAsync(f);
        return (r.Reused, a, b);
    }

    private string Svg(int i)
    {
        var path = Path.Combine(_dir.Path, $"icon{i}.svg");
        File.WriteAllText(path, $"""<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 10 10"><circle cx="5" cy="5" r="{1 + i % 4}" fill="#{(i * 40) % 255:X2}8040"/></svg>""");
        return path;
    }

    [Fact]
    public async Task A_still_diagram_with_more_pictures_than_were_kept_is_copied_not_drawn_again()
    {
        var c = new VideoComposition
        {
            Canvas = { Resolution = "HD", Fps = 10, ProgressBar = false },
            Brand = { Logo = Svg(99) },
            Scenes = { new Scene { Kind = SceneKind.Diagram, Seconds = 6 } },
        };
        for (int i = 0; i < 12; i++)
            c.Scenes[0].Nodes.Add(new DiagramNode { Id = "n" + i, Title = "Node " + i, X = 0.1 + 0.27 * (i % 4), Y = 0.2 + 0.3 * (i / 4), Image = Svg(i) });
        var (reused, first, last) = await StillFrames(c, 4, 10);
        Assert.True(reused >= 8, $"{reused} of 9 still frames copied");
        Assert.Equal(first, last);
    }

    [Fact]
    public async Task A_still_blurred_area_is_copied_not_drawn_again()
    {
        var png = Path.Combine(_dir.Path, "screen.png");
        var px = new byte[400 * 300 * 4];
        new Random(3).NextBytes(px);
        for (int i = 3; i < px.Length; i += 4) px[i] = 255;
        using (var fs = File.Create(png))
        {
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(BitmapSource.Create(400, 300, 96, 96, PixelFormats.Bgra32, null, px, 400 * 4)));
            enc.Save(fs);
        }
        var c = new VideoComposition
        {
            Canvas = { Resolution = "HD", Fps = 10, ProgressBar = false },
            Scenes =
            {
                new Scene
                {
                    Kind = SceneKind.Image, Image = png, Seconds = 4, Transition = TransitionKind.Cut,
                    Overlays = { new Overlay { Type = OverlayType.Blur, X = 50, Y = 50, Width = 120, Height = 60, Start = 0 } },
                },
            },
        };
        var (reused, first, last) = await StillFrames(c, 2, 10, _ => (400, 300));
        Assert.True(reused >= 8, $"{reused} of 9 still frames copied");
        Assert.Equal(first, last);
    }

    [Fact]
    public async Task Finished_code_is_copied_frame_to_frame_and_looks_the_same()
    {
        var code = string.Join("\n", Enumerable.Range(1, 30).Select(i => $"var total{i} = Add(values[{i}], \"text {i}\"); // note {i}"));
        var c = new VideoComposition
        {
            Canvas = { Resolution = "HD", Fps = 10, ProgressBar = false },
            Scenes = { new Scene { Kind = SceneKind.Code, Code = code, Language = "csharp", Seconds = 5, Reveal = true, TypingSeconds = 1 } },
        };
        var (reused, first, last) = await StillFrames(c, 3, 10);
        Assert.True(reused >= 4, $"{reused} of 9 still frames copied");   // the caret blinks: half the frames change
        // Typed frames still show the line being typed, a prefix at a time.
        var t = new CompositionTimeline(c);
        using var r = new CompositionRenderer(t, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>());
        Assert.NotEqual(await r.RenderAsync(6), await r.RenderAsync(7));
    }

    [Fact]
    public void Big_frames_get_fewer_drawers_so_memory_lasts()
    {
        long sixteen = 16L << 30;
        Assert.Equal(6, FrameWorkers.For(1920, 1080, 6, sixteen));                   // Full HD: as many as asked for
        Assert.Equal(FrameWorkers.ForThisComputer, FrameWorkers.For(1920, 1080, null, sixteen));
        Assert.InRange(FrameWorkers.For(3840, 2160, 6, sixteen), 1, 4);
        Assert.Equal(1, FrameWorkers.For(7680, 4320, 6, sixteen));
        Assert.Equal(1, FrameWorkers.For(7680, 4320, 6, 1L << 30));   // never none
    }
}
