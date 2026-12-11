using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Model;
using ClickTrail.Core.Video;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>
/// Quicker drawing that makes the same pictures: pictures placed straight on the frame's pixel grid, the background
/// and shadow drawn once, fades and slides made from whole scenes, several drawers at once, and SVG shapes made
/// fainter instead of given a layer of their own.
/// </summary>
public sealed class FastDrawingTests : IDisposable
{
    private readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    private static T Sta<T>(Func<T> work)
    {
        T result = default!;
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try { result = work(); }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error is not null) throw error;
        return result;
    }

    /// <summary>An opaque picture with a different colour in every pixel.</summary>
    private static BitmapSource Pattern(int w, int h)
    {
        var px = new int[w * h];
        for (int i = 0; i < px.Length; i++) px[i] = unchecked((int)0xFF000000) | (i * 37 % 256) | (i * 91 % 256) << 8 | (i * 13 % 256) << 16;
        var b = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, px, w * 4);
        b.Freeze();
        return b;
    }

    private static int[] Pixels(BitmapSource b)
    {
        var px = new int[b.PixelWidth * b.PixelHeight];
        b.CopyPixels(px, b.PixelWidth * 4, 0);
        return px;
    }

    private static int Channel(int pixel, int shift) => (pixel >>> shift) & 0xFF;

    [Fact]
    public void A_picture_placed_at_its_own_size_on_whole_pixels_is_copied_exactly()
    {
        var (source, drawn, at) = Sta(() =>
        {
            var p = Pattern(7, 5);
            var d = new GridPicture(p).Draw(new Rect(10, 4, 7, 5), new Rect(0, 0, 100, 100))!.Value;
            return (Pixels(p), Pixels(d.Picture), d.At);
        });
        Assert.Equal(new Int32Rect(10, 4, 7, 5), at);
        Assert.Equal(source, drawn);
    }

    [Fact]
    public void Placed_twice_as_large_each_pixel_becomes_a_hard_edged_block()
    {
        var (source, drawn) = Sta(() =>
        {
            var p = Pattern(4, 3);
            return (Pixels(p), Pixels(new GridPicture(p).Draw(new Rect(0, 0, 8, 6), new Rect(0, 0, 8, 6))!.Value.Picture));
        });
        for (int y = 0; y < 6; y++)
            for (int x = 0; x < 8; x++)
                Assert.Equal(source[y / 2 * 4 + x / 2], drawn[y * 8 + x]);
    }

    [Fact]
    public void Placed_half_as_large_each_frame_pixel_is_the_average_of_the_four_under_it()
    {
        var (source, drawn) = Sta(() =>
        {
            var p = Pattern(6, 4);
            return (Pixels(p), Pixels(new GridPicture(p).Draw(new Rect(0, 0, 3, 2), new Rect(0, 0, 3, 2))!.Value.Picture));
        });
        for (int y = 0; y < 2; y++)
            for (int x = 0; x < 3; x++)
                foreach (int shift in new[] { 0, 8, 16 })
                {
                    double mean = new[] { (0, 0), (1, 0), (0, 1), (1, 1) }.Average(d => Channel(source[(2 * y + d.Item2) * 6 + 2 * x + d.Item1], shift));
                    Assert.InRange(Channel(drawn[y * 3 + x], shift), Math.Floor(mean), Math.Ceiling(mean));
                }
    }

    [Fact]
    public void A_pixel_the_picture_half_covers_is_half_see_through()
    {
        var drawn = Sta(() =>
        {
            var white = BitmapSource.Create(2, 2, 96, 96, PixelFormats.Pbgra32, null, Enumerable.Repeat(-1, 4).ToArray(), 8);
            var d = new GridPicture(white).Draw(new Rect(0.5, 0, 2, 2), new Rect(0, 0, 10, 10))!.Value;
            return (Pixels(d.Picture), d.At);
        });
        Assert.Equal(new Int32Rect(0, 0, 3, 2), drawn.At);
        Assert.InRange(Channel(drawn.Item1[0], 24), 127, 128);  // half covered
        Assert.Equal(255, Channel(drawn.Item1[1], 24));          // covered
        Assert.InRange(Channel(drawn.Item1[2], 24), 127, 128);
    }

    [Fact]
    public void Flipping_a_frame_for_the_encoder_leaves_the_frame_as_it_was()
    {
        var frame = Enumerable.Range(0, 12).Select(i => (byte)i).ToArray(); // three rows of four bytes
        var before = (byte[])frame.Clone();
        var flipped = VideoWriter.Flipped(frame, 4);
        Assert.Equal(before, frame);
        Assert.Equal(new byte[] { 8, 9, 10, 11, 4, 5, 6, 7, 0, 1, 2, 3 }, flipped);
    }

    /// <summary>
    /// A screenshot of a console the size of the video's frame, as real screenshots are: lines of light letters of
    /// different lengths, with empty lines between commands, on a dark background.
    /// </summary>
    private string Console(string name)
    {
        var path = Path.Combine(_dir.Path, name);
        Sta(() =>
        {
            const int w = 640, h = 360;
            var px = new int[w * h];
            var rnd = new Random(name.Length);
            Array.Fill(px, unchecked((int)0xFF0C0C0C));
            for (int line = 0; line < h / 18; line++)
            {
                if (line % 3 == 2) continue;
                int letters = rnd.Next(10, 60);
                for (int l = 0; l < letters; l++)
                {
                    if (rnd.Next(6) == 0) continue;   // a space between words
                    // A letter: a few strokes in a 6 x 11 cell.
                    for (int stroke = 0; stroke < 3; stroke++)
                    {
                        bool across = rnd.Next(2) == 0;
                        int at = rnd.Next(across ? 11 : 6);
                        for (int k = 0; k < (across ? 6 : 11); k++)
                        {
                            int x = 4 + l * 9 + (across ? k : at), y = 3 + line * 18 + (across ? at : k);
                            if (x < w && y < h) px[y * w + x] = unchecked((int)0xFFCCCCCC);
                        }
                    }
                }
            }
            var e = new PngBitmapEncoder();
            e.Frames.Add(BitmapFrame.Create(BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4)));
            using var s = File.Create(path);
            e.Save(s);
            return 0;
        });
        return path;
    }

    private VideoComposition Lesson() => new()
    {
        Canvas = new CanvasLayer { Width = 640, Height = 360, Fps = 10, TransitionSeconds = 0.5, ProgressBar = false },   // no bar: still frames repeat
        Scenes =
        {
            new Scene { Kind = SceneKind.Image, Image = Console("a.png"), Seconds = 2,
                        Zooms = { new Zoom { Start = 0.3, End = 1.4, X = 100, Y = 80, Width = 300, Height = 120, Ease = 0.4 } },
                        Overlays = { new Overlay { Type = OverlayType.Highlight, X = 120, Y = 90, Width = 200, Height = 20, Start = 0.5 } } },
            new Scene { Kind = SceneKind.Image, Image = Console("bb.png"), Seconds = 1.5, Transition = TransitionKind.Fade },
            new Scene { Kind = SceneKind.Card, Title = "A card", Subtitle = "points", Seconds = 2, Transition = TransitionKind.Slide,
                        Points = { new CardPoint { Text = "First" }, new CardPoint { Text = "Second" } } },
        },
    };

    [Fact]
    public async Task Several_drawers_make_the_same_frames_as_one()
    {
        var t = new CompositionTimeline(Lesson());
        var none = new Dictionary<int, PixelPoint?>();
        using var one = new FrameWorkers(1, () => new CompositionRenderer(t, new Dictionary<int, string>(), none));
        using var three = new FrameWorkers(3, () => new CompositionRenderer(t, new Dictionary<int, string>(), none));
        for (int f = 0; f < t.FrameCount; f++)
        {
            var a = await one.RenderAsync(f);
            var b = await three.RenderAsync(f);
            Assert.True(a.AsSpan().SequenceEqual(b), $"frame {f} differs");
        }
    }

    [Fact]
    public async Task Drawing_on_the_pixel_grid_looks_the_same_as_the_old_way()
    {
        var c = Lesson();
        var t = new CompositionTimeline(c);
        var none = new Dictionary<int, PixelPoint?>();
        using var grid = new CompositionRenderer(t, new Dictionary<int, string>(), none);
        using var old = new CompositionRenderer(t, new Dictionary<int, string>(), none) { GridPictures = false };
        for (int f = 0; f < t.FrameCount; f++)
        {
            var a = await grid.RenderAsync(f);
            var b = await old.RenderAsync(f);
            var (scene, local) = t.At(f / (double)c.Canvas.Fps);
            bool changing = scene > 0 && local < c.Canvas.TransitionSeconds;
            double mean = 0;
            for (int i = 0; i < a.Length; i++) if (i % 4 != 3) mean += Math.Abs(a[i] - b[i]);
            mean /= a.Length * 0.75;
            // Fades keep one steady shadow, and slides move whole pixels, so they may differ a little more.
            Assert.True(mean < (changing ? 3 : 1), $"frame {f}: mean difference {mean:0.00}");
        }
        Assert.True(grid.Reused > 0, $"still frames are still copied (grid {grid.Reused}, old {old.Reused} of {t.FrameCount})");
    }

    [Fact]
    public void An_svg_shape_made_fainter_looks_the_same_as_one_in_a_see_through_group()
    {
        static string Svg(string body) => $"<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 100 60'><rect width='100' height='60' fill='#203040'/>{body}</svg>";
        var (own, group) = Sta(() =>
        {
            var a = SvgPicture.Render(Svg("<circle cx='30' cy='30' r='20' fill='#FFCC00' opacity='0.5'/><rect x='55' y='10' width='30' height='40' fill='none' stroke='#33AAFF' stroke-width='4' opacity='0.3'/>"), 200);
            var b = SvgPicture.Render(Svg("<g opacity='0.5'><circle cx='30' cy='30' r='20' fill='#FFCC00'/></g><g opacity='0.3'><rect x='55' y='10' width='30' height='40' fill='none' stroke='#33AAFF' stroke-width='4'/></g>"), 200);
            return (Pixels(a), Pixels(b));
        });
        int worst = 0;
        for (int i = 0; i < own.Length; i++)
            foreach (int shift in new[] { 0, 8, 16, 24 })
                worst = Math.Max(worst, Math.Abs(Channel(own[i], shift) - Channel(group[i], shift)));
        Assert.True(worst <= 2, $"differs by up to {worst}");
    }
}
