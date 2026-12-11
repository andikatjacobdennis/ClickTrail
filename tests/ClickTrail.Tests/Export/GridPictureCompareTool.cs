using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Model;
using ClickTrail.Core.Video;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>
/// With CT_COMPARE_JSON set to a composition and CT_COMPARE_DIR to a folder, draws frames from across the video with
/// pictures made on the frame's pixel grid and the old way, writes how much they differ to compare.txt, and saves
/// close-ups of both, three times larger, side by side, for the frames that differ most.
/// </summary>
public sealed class GridPictureCompareTool
{
    [Fact]
    public async Task Pictures_on_the_pixel_grid_against_the_old_way_on_a_real_video()
    {
        if (Environment.GetEnvironmentVariable("CT_COMPARE_JSON") is not { Length: > 0 } json || !File.Exists(json)) return;
        if (Environment.GetEnvironmentVariable("CT_COMPARE_DIR") is not { Length: > 0 } dir) return;
        Directory.CreateDirectory(dir);
        int count = int.TryParse(Environment.GetEnvironmentVariable("CT_COMPARE_FRAMES"), out var n) ? n : 120;
        var video = VideoComposition.FromJson(File.ReadAllText(json));
        video.ResolvePaths(Path.GetDirectoryName(Path.GetFullPath(json))!);
        var spoken = new Dictionary<int, double>();
        for (int i = 0; i < video.Scenes.Count; i++)
            if (video.Scenes[i].Narration is { Length: > 0 } text) spoken[i] = text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length / 2.3;
        var t = new CompositionTimeline(video, spoken);
        var speech = new float[t.FrameCount + 1];
        int w = video.Size.Width, h = video.Size.Height;
        using var grid = new CompositionRenderer(t, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>(), speech: speech) { ReuseRepeats = false };
        using var old = new CompositionRenderer(t, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>(), speech: speech) { ReuseRepeats = false, GridPictures = false };
        var results = new List<(int Frame, string Kind, double Mean, int Max, double Over16)>();
        for (int k = 0; k < count; k++)
        {
            int f = (int)((long)(t.FrameCount - 1) * k / count) + 7;
            var (scene, local) = t.At(f / (double)video.Canvas.Fps);
            var a = await grid.RenderAsync(f);
            var b = await old.RenderAsync(f);
            long sum = 0; int max = 0, over = 0;
            for (int i = 0; i < a.Length; i++)
            {
                if (i % 4 == 3) continue;
                int d = Math.Abs(a[i] - b[i]);
                sum += d; if (d > max) max = d; if (d > 16) over++;
            }
            results.Add((f, $"{video.Scenes[scene].Kind} {scene} {local:0.0}s", sum / (w * h * 3.0), max, over * 100.0 / (w * h * 3)));
        }
        var report = new List<string> { "frame   scene                 mean  max  % over 16" };
        report.AddRange(results.Select(r => $"{r.Frame,7} {r.Kind,-22} {r.Mean,5:0.00} {r.Max,4} {r.Over16,7:0.000}"));
        report.Add($"average mean difference {results.Average(r => r.Mean):0.000}, worst {results.Max(r => r.Mean):0.000}");
        File.WriteAllLines(Path.Combine(dir, "compare.txt"), report);

        // Close-ups of the frames that differ most: grid on the left, old on the right, each 3x larger.
        var at = Environment.GetEnvironmentVariable("CT_COMPARE_AT") is { Length: > 0 } list ? list.Split(',').Select(int.Parse).ToHashSet() : null;
        var crop = Environment.GetEnvironmentVariable("CT_COMPARE_CROP") is { Length: > 0 } xy ? xy.Split(',').Select(int.Parse).ToArray() : new[] { w / 2 - 160, h / 2 - 90 };
        foreach (var r in at is null ? results.OrderByDescending(r => r.Mean).Take(6) : at.Select(f => (Frame: f, Kind: "", Mean: 0.0, Max: 0, Over16: 0.0)))
        {
            var a = await grid.RenderAsync(r.Frame);
            var b = await old.RenderAsync(r.Frame);
            int cx = crop[0], cy = crop[1];
            var pair = new DrawingVisual();
            RenderOptions.SetBitmapScalingMode(pair, BitmapScalingMode.NearestNeighbor);
            using (var dc = pair.RenderOpen())
            {
                var group = new DrawingGroup();
                RenderOptions.SetBitmapScalingMode(group, BitmapScalingMode.NearestNeighbor);
                using (var g = group.Open())
                {
                    g.DrawImage(new CroppedBitmap(Frame(a, w, h), new Int32Rect(cx, cy, 320, 180)), new Rect(0, 0, 960, 540));
                    g.DrawImage(new CroppedBitmap(Frame(b, w, h), new Int32Rect(cx, cy, 320, 180)), new Rect(970, 0, 960, 540));
                }
                dc.DrawDrawing(group);
            }
            var rtb = new RenderTargetBitmap(1930, 540, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(pair);
            Save(rtb, Path.Combine(dir, $"closeup-{r.Frame}.png"));
            Save(Frame(a, w, h), Path.Combine(dir, $"grid-{r.Frame}.png"));
            Save(Frame(b, w, h), Path.Combine(dir, $"old-{r.Frame}.png"));
        }
    }

    private static BitmapSource Frame(byte[] px, int w, int h) => BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, px, w * 4);

    private static void Save(BitmapSource image, string path)
    {
        var e = new PngBitmapEncoder();
        e.Frames.Add(BitmapFrame.Create(image));
        using var s = File.Create(path);
        e.Save(s);
    }
}
