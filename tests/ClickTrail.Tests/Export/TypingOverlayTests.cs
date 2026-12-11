using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Model;
using ClickTrail.Core.Video;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>A command typed in a letter at a time on a screenshot, its output appearing once it is typed.</summary>
public sealed class TypingOverlayTests : IDisposable
{
    private readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    private static Overlay Typing(double start = 0.5, double? end = 1.5) => new()
    {
        Type = OverlayType.Typing, X = 20, Y = 20, Width = 160, Height = 20, ToY = 90, Text = "git status", Start = start, End = end,
    };

    [Fact]
    public void Letters_appear_one_at_a_time_from_start_to_end()
    {
        var o = Typing();
        Assert.Equal(0, CompositionTimeline.TypedLetters(o, 0.2));
        Assert.Equal(0, CompositionTimeline.TypedLetters(o, 0.5));
        Assert.InRange(CompositionTimeline.TypedLetters(o, 1.0), 2, 8);
        Assert.Equal(10, CompositionTimeline.TypedLetters(o, 1.5));
        Assert.Equal(10, CompositionTimeline.TypedLetters(o, 9));
        int before = 0;
        for (double s = 0.5; s <= 1.5; s += 0.01) { int now = CompositionTimeline.TypedLetters(o, s); Assert.True(now >= before); before = now; }
    }

    [Fact]
    public void Typing_has_a_human_rhythm_that_is_the_same_every_time()
    {
        var o = new Overlay { Type = OverlayType.Typing, Text = "git commit -m \"Add receipt note\"", Start = 1, End = 4 };
        var at = CompositionTimeline.TypingTimes(o);
        Assert.Equal(4, at[^1], 6);
        Assert.True(at[0] > 1);
        var gaps = Enumerable.Range(1, at.Length - 1).Select(i => at[i] - at[i - 1]).ToArray();
        Assert.All(gaps, g => Assert.True(g > 0));
        Assert.True(gaps.Max() > 2 * gaps.Min(), "letters are not typed at an even pace");
        // A space takes longer, on average, than a letter inside a word.
        double space = Enumerable.Range(1, at.Length - 1).Where(i => o.Text[i] == ' ').Average(i => gaps[i - 1]);
        double letter = Enumerable.Range(1, at.Length - 1).Where(i => char.IsLower(o.Text[i]) && char.IsLower(o.Text[i - 1])).Average(i => gaps[i - 1]);
        Assert.True(space > letter);
        Assert.Equal(at, CompositionTimeline.TypingTimes(o));
    }

    [Fact]
    public void Each_letter_typed_has_a_key_sound_and_the_scene_lasts_until_the_typing_ends()
    {
        var c = new VideoComposition { Scenes = { new Scene { Kind = SceneKind.Image, Image = "x.png", Seconds = 1, Overlays = { Typing(0.5, 3) } } } };
        var t = new CompositionTimeline(c);
        var keys = t.KeyTimes(0);
        Assert.Equal(9, keys.Count);   // "git status": nine letters, no sound for the space
        Assert.All(keys, k => Assert.InRange(k, 0.5, 3));
        Assert.True(t.Lengths[0] >= 3);

        c.Scenes[0].TypingSound = false;
        Assert.Empty(new CompositionTimeline(c).KeyTimes(0));
    }

    [Fact]
    public void A_typing_overlay_needs_its_box_its_text_and_an_end()
    {
        var c = new VideoComposition { Scenes = { new Scene { Kind = SceneKind.Image, Image = "x.png", Overlays = { Typing(end: null) } } } };
        Assert.Contains(c.Validate(), p => p.Contains("typing overlay"));
        c.Scenes[0].Overlays[0] = Typing();
        Assert.DoesNotContain(c.Validate(), p => p.Contains("typing overlay"));
    }

    [Fact]
    public async Task The_command_is_hidden_then_typed_in_then_its_output_appears()
    {
        // A light "screenshot": everything the overlay covers turns dark, so the frame gets lighter as the letters
        // are typed and lighter again when the output under them appears.
        var png = Path.Combine(_dir.Path, "shot.png");
        var bmp = new WriteableBitmap(200, 100, 96, 96, PixelFormats.Bgra32, null);
        var white = Enumerable.Repeat((byte)0xF0, 200 * 100 * 4).ToArray();
        bmp.WritePixels(new System.Windows.Int32Rect(0, 0, 200, 100), white, 200 * 4, 0);
        using (var fs = File.Create(png)) { var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(bmp)); enc.Save(fs); }

        var c = new VideoComposition
        {
            Canvas = new CanvasLayer { Width = 320, Height = 180, Fps = 10 },
            Scenes = { new Scene { Kind = SceneKind.Image, Image = png, Seconds = 3, Transition = TransitionKind.Cut, Overlays = { Typing(0.5, 1.5) } } },
        };
        var t = new CompositionTimeline(c);
        using var r = new CompositionRenderer(t, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>());
        static long Light(byte[] f) { long sum = 0; for (int i = 0; i < f.Length; i += 4) sum += f[i] + f[i + 1] + f[i + 2]; return sum; }
        long before = Light(await r.RenderAsync(3)), half = Light(await r.RenderAsync(10)), typed = Light(await r.RenderAsync(14)), after = Light(await r.RenderAsync(20));
        Assert.True(before < half, "letters appear while typing");
        Assert.True(half < typed, "more letters later");
        Assert.True(typed < after, "the output appears once the command is typed");
    }

    [Fact]
    public void A_close_up_carried_on_from_the_scene_before_is_there_on_the_first_frame_and_still_moves_out_smoothly()
    {
        var z = new Zoom { Start = -2, Ease = 0.6, End = 1, X = 100, Y = 50, Width = 200, Height = 100 };
        var c = new VideoComposition { Scenes = { new Scene { Kind = SceneKind.Image, Image = "x.png", Seconds = 3, Zooms = { z } } } };
        var t = new CompositionTimeline(c);
        Assert.Equal(new ViewRect(100, 50, 200, 100), t.Camera(0, 0, 800, 400, null));     // no flash of the whole screen
        var moving = t.Camera(0, 1.3, 800, 400, null);
        Assert.InRange(moving.Width, 201, 799);                                             // on its way out
        Assert.Equal(new ViewRect(0, 0, 800, 400), t.Camera(0, 2, 800, 400, null));
    }

    [Fact]
    public void A_zoomed_screenshot_is_drawn_from_a_copy_with_every_pixel_repeated_so_letters_keep_hard_edges()
    {
        var bmp = new WriteableBitmap(2, 1, 96, 96, PixelFormats.Bgra32, null);
        bmp.WritePixels(new System.Windows.Int32Rect(0, 0, 2, 1), new byte[] { 0, 0, 0, 255, 255, 255, 255, 255 }, 8, 0);
        var c = new VideoComposition { Scenes = { new Scene { Kind = SceneKind.Image, Image = "x.png", Seconds = 1 } } };
        using var r = new CompositionRenderer(new CompositionTimeline(c), new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>());
        var big = r.Enlarged(bmp, 3);
        Assert.Equal((6, 3), (big.PixelWidth, big.PixelHeight));
        var px = new byte[6 * 3 * 4];
        big.CopyPixels(px, 6 * 4, 0);
        for (int y = 0; y < 3; y++)
            for (int x = 0; x < 6; x++)
                Assert.Equal(x < 3 ? 0 : 255, px[(y * 6 + x) * 4]);   // a black block, then a white one: no grey between
        Assert.Same(big, r.Enlarged(bmp, 3));
        Assert.Same(bmp, r.Enlarged(bmp, 1));
    }
}