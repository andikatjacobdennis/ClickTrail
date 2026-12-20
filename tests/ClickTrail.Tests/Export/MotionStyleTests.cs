using System.Diagnostics;
using ClickTrail.Core.Model;
using ClickTrail.Core.Video;
using ClickTrail.Windows;
using Xunit;
using Xunit.Abstractions;

namespace ClickTrail.Tests.Export;

/// <summary>
/// The motion style: accent and highlighted words in titles, the stage backdrop and its drift, and the focus pull
/// between scenes, with the blur it is made from.
/// </summary>
public sealed class MotionStyleTests
{
    private readonly ITestOutputHelper _output;
    public MotionStyleTests(ITestOutputHelper output) => _output = output;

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

    // ------------------------------------------------------------------ title marks

    [Theory]
    [InlineData("Learn *loops* fast", "Learn loops fast", 6, 5, false)]
    [InlineData("*Loops* first", "Loops first", 0, 5, false)]
    [InlineData("Press ==Save== now", "Press Save now", 6, 4, true)]
    [InlineData("Why *this one* works", "Why this one works", 4, 8, false)]
    [InlineData("(*really*)", "(really)", 1, 6, false)]
    [InlineData("Click*Trail*", "ClickTrail", 5, 5, false)]
    [InlineData("Re*think* it", "Rethink it", 2, 5, false)]
    public void Marked_words_are_found_and_the_marks_taken_out(string title, string plain, int start, int length, bool highlight)
    {
        var (text, spans) = TitleMarks.Parse(title);
        Assert.Equal(plain, text);
        var span = Assert.Single(spans);
        Assert.Equal(new TitleMarks.Span(start, length, highlight), span);
        Assert.Equal(plain, TitleMarks.Plain(title));
    }

    [Theory]
    [InlineData("3 * 4 = 12")]
    [InlineData("2*3*4 = 24")]
    [InlineData("x * y*z")]
    [InlineData("if a == b")]
    [InlineData("a *b")]
    [InlineData("*not closed")]
    [InlineData("**")]
    [InlineData("== ==")]
    [InlineData("")]
    public void Stars_and_equals_signs_that_mark_nothing_are_left_as_they_are(string title)
    {
        var (text, spans) = TitleMarks.Parse(title);
        Assert.Equal(title, text);
        Assert.Empty(spans);
    }

    [Fact]
    public void A_backslash_keeps_a_star_or_equals_sign_plain()
    {
        Assert.Equal("*star* and ==", TitleMarks.Plain(@"\*star\* and \=\="));
        Assert.Empty(TitleMarks.Parse(@"\*star\*").Spans);
        Assert.Equal("Two marks", TitleMarks.Plain("*Two* ==marks=="));
        Assert.Equal(2, TitleMarks.Parse("*Two* ==marks==").Spans.Count);
    }

    [Fact]
    public void Marks_never_reach_chapters_files_or_the_description()
    {
        var c = new VideoComposition
        {
            Title = "Learn *loops* in ==ten== minutes",
            Canvas = { Resolution = "HD", Fps = 15 },
            Scenes =
            {
                new Scene { Kind = SceneKind.Card, Title = "Learn *loops* in ==ten== minutes", Seconds = 2 },
                new Scene { Kind = SceneKind.Card, Title = "The *for* loop", Seconds = 2 },
            },
        };
        var t = new CompositionTimeline(c, new Dictionary<int, double>());
        var chapters = t.ChapterList();
        Assert.Contains(chapters, ch => ch.Label == "The for loop");
        Assert.DoesNotContain(chapters, ch => ch.Label.Contains('*') || ch.Label.Contains("=="));
        Assert.Equal("Learn loops in ten minutes", c.PlainTitle);
        var description = PublishSheet.Description(c, t);
        Assert.DoesNotContain("*", description);
        Assert.DoesNotContain("==", description);
        Assert.Contains("Learn *loops*", c.ToJson());                   // the saved video keeps its marks
    }

    [Fact]
    public void A_marked_card_draws_and_its_highlighter_stroke_wipes_in()
    {
        var c = new VideoComposition
        {
            Title = "Marks",
            Canvas = { Resolution = "HD", Fps = 15, ProgressBar = false },
            Scenes = { new Scene { Kind = SceneKind.Card, Title = "Press ==Save== now", Seconds = 3, Animation = CardAnimation.Rise } },
        };
        var plain = new VideoComposition
        {
            Title = "Marks",
            Canvas = { Resolution = "HD", Fps = 15, ProgressBar = false },
            Scenes = { new Scene { Kind = SceneKind.Card, Title = "Press Save now", Seconds = 3, Animation = CardAnimation.Rise } },
        };
        var (early, late, none) = Sta(() =>
        {
            using var r = new CompositionRenderer(new CompositionTimeline(c, new Dictionary<int, double>()), new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>());
            using var p = new CompositionRenderer(new CompositionTimeline(plain, new Dictionary<int, double>()), new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>());
            return (r.Render(0.6), r.Render(2.5), p.Render(2.5));
        });
        // Before the stroke has wiped in the marked card looks like the plain one; after, it differs (the stroke).
        double Diff(byte[] a, byte[] b) => a.Zip(b, (x, y) => Math.Abs(x - y)).Average();
        var plainEarly = Sta(() =>
        {
            using var p = new CompositionRenderer(new CompositionTimeline(plain, new Dictionary<int, double>()), new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>());
            return p.Render(0.6);
        });
        _output.WriteLine($"early difference {Diff(early, plainEarly):0.000}, late difference {Diff(late, none):0.000}");
        Assert.True(Diff(early, plainEarly) < 0.01);
        Assert.True(Diff(late, none) > 0.05);
    }

    // ------------------------------------------------------------------ the blur

    [Fact]
    public void The_blur_keeps_an_even_colour_even_and_spreads_a_point_evenly()
    {
        const int w = 64, h = 48;
        var even = new byte[w * h * 4];
        for (int i = 0; i < even.Length; i += 4) { even[i] = 40; even[i + 1] = 120; even[i + 2] = 200; even[i + 3] = 255; }
        var soft = PixelBlur.Blur(even, w, h, 6);
        Assert.All(Enumerable.Range(0, w * h), i => Assert.Equal((40, 120, 200, 255), (soft[i * 4], soft[i * 4 + 1], soft[i * 4 + 2], soft[i * 4 + 3])));

        var dot = new byte[w * h * 4];
        int cx = 32, cy = 24;
        dot[(cy * w + cx) * 4 + 3] = 255;
        dot[(cy * w + cx) * 4] = 255;
        var spread = PixelBlur.Blur(dot, w, h, 3);
        byte At(int x, int y) => spread[(y * w + x) * 4 + 3];
        Assert.True(At(cx, cy) < 255 && At(cx, cy) > 0);
        Assert.Equal(At(cx - 2, cy), At(cx + 2, cy));                // as far left as right
        Assert.Equal(At(cx, cy - 2), At(cx, cy + 2));                // as far up as down
        Assert.True(At(cx + 1, cy) > At(cx + 3, cy));                 // fading away from the point
        Assert.Equal(0, At(0, 0));
        Assert.Same(dot, PixelBlur.Blur(dot, w, h, 0.5));            // under a pixel: nothing to do
    }

    [Fact]
    public void A_large_blur_made_at_half_size_keeps_colours_and_softens_an_edge_evenly()
    {
        const int w = 201, h = 121;                                  // odd sizes: the last row and column repeat
        var even = new byte[w * h * 4];
        for (int i = 0; i < even.Length; i += 4) { even[i] = 17; even[i + 1] = 99; even[i + 2] = 230; even[i + 3] = 255; }
        var soft = PixelBlur.Blur(even, w, h, 14);
        Assert.Equal(even, soft);

        // Black on the left, white from column 100: a smooth rise across the edge, centred on it.
        var edge = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            for (int x = 100; x < w; x++)
                for (int c = 0; c < 4; c++) edge[(y * w + x) * 4 + c] = 255;
        var ramp = PixelBlur.Blur(edge, w, h, 14);
        byte At(int x) => ramp[(60 * w + x) * 4 + 1];
        Assert.Equal(0, At(0));
        Assert.Equal(255, At(w - 1));
        for (int x = 1; x < w; x++) Assert.True(At(x) >= At(x - 1), $"the rise goes back at column {x}");
        Assert.InRange(At(100) + At(99), 255 - 40, 255 + 40);        // half way up at the edge
        Assert.InRange(At(80), 1, 60);                                // soft well before it
        Assert.InRange(At(119), 195, 254);
    }

    [Fact]
    public void A_full_hd_frame_blurs_quickly()
    {
        const int w = 1920, h = 1080;
        var px = new byte[w * h * 4];
        new Random(1).NextBytes(px);
        PixelBlur.Blur(px, w, h, 14);                                 // warm up
        long best = long.MaxValue;
        for (int i = 0; i < 3; i++)
        {
            var watch = Stopwatch.StartNew();
            PixelBlur.Blur(px, w, h, 14);
            best = Math.Min(best, watch.ElapsedMilliseconds);
        }
        _output.WriteLine($"blur of a full HD frame: {best} ms");
        // About 70 ms in an optimized build on a busy 8-core machine; a debug build in a full test run is slower. A blur
        // whose time grew with its size would take several times longer.
        Assert.True(best < 500, $"blur took {best} ms");
    }

    // ------------------------------------------------------------------ the focus pull and the stage

    private static VideoComposition Two(string transition, string backdrop = "gradient", bool drift = false) => VideoComposition.FromJson($$"""
        { "schema": "clicktrail.video.v1", "title": "Focus",
          "canvas": { "resolution": "HD", "fps": 15, "progressBar": false, "backdrop": "{{backdrop}}", "drift": {{(drift ? "true" : "false")}}, "transitionSeconds": 0.6 },
          "scenes": [
            { "kind": "card", "title": "First", "seconds": 2, "animation": "rise" },
            { "kind": "card", "title": "Second", "seconds": 2, "transition": "{{transition}}", "animation": "rise" } ] }
        """);

    /// <summary>How sharp a frame is: the mean change between pixels side by side.</summary>
    private static double Sharpness(byte[] px, int w)
    {
        long sum = 0;
        for (int i = 4; i < px.Length; i += 4)
            if ((i / 4) % w != 0) sum += Math.Abs(px[i + 2] - px[i - 2]);
        return sum / (double)(px.Length / 4);
    }

    [Fact]
    public void The_focus_pull_softens_the_picture_halfway_and_ends_sharp()
    {
        var c = Two("focus");
        Assert.Equal(TransitionKind.Focus, c.Scenes[1].Transition);
        var t = new CompositionTimeline(c, new Dictionary<int, double>());
        double start = t.Starts[1];
        var (middle, end, before) = Sta(() =>
        {
            using var r = new CompositionRenderer(t, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>());
            return (r.Render(start + 0.3), r.Render(start + 1.5), r.Render(start - 0.5));
        });
        double m = Sharpness(middle, 1280), e = Sharpness(end, 1280), b = Sharpness(before, 1280);
        _output.WriteLine($"sharpness before {b:0.000}, halfway {m:0.000}, after {e:0.000}");
        Assert.True(m < e * 0.6, "the middle of a focus pull is soft");
        Assert.True(m < b * 0.6);
    }

    [Fact]
    public void The_stage_backdrop_draws_a_grid_and_drifts_only_when_asked()
    {
        var still = Two("cut", "stage");
        var moving = Two("cut", "stage", drift: true);
        Assert.Equal(Backdrop.Stage, still.Canvas.Backdrop);
        Assert.True(moving.Canvas.Drift);
        var (a0, a1, b0, b1) = Sta(() =>
        {
            using var r = new CompositionRenderer(new CompositionTimeline(still, new Dictionary<int, double>()), new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>());
            using var d = new CompositionRenderer(new CompositionTimeline(moving, new Dictionary<int, double>()), new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>());
            return (r.Render(1.0), r.Render(1.9), d.Render(1.0), d.Render(1.9));
        });
        // The top-left corner holds only the backdrop. Still: the same; drifting: the grid has moved.
        bool Same(byte[] x, byte[] y)
        {
            for (int row = 0; row < 100; row++)
                for (int i = row * 1280 * 4; i < (row * 1280 + 200) * 4; i++)
                    if (x[i] != y[i]) return false;
            return true;
        }
        Assert.True(Same(a0, a1));
        Assert.False(Same(b0, b1));
        // A grid: some columns of the corner are lighter than the ones beside them.
        int lines = 0;
        for (int x = 1; x < 199; x++)
        {
            int i = (50 * 1280 + x) * 4;
            if (a0[i + 1] > a0[i - 4 + 1] + 2 && a0[i + 1] > a0[i + 4 + 1] + 2) lines++;
        }
        _output.WriteLine($"grid lines in the corner: {lines}");
        Assert.InRange(lines, 2, 6);
    }

    // ------------------------------------------------------------------ opening and closing cards

    private static VideoComposition Bookends(bool signpost) => VideoComposition.FromJson($$"""
        { "schema": "clicktrail.video.v1", "title": "Bookends",
          "canvas": { "resolution": "HD", "fps": 15, "progressBar": false, "signpost": {{(signpost ? "true" : "false")}} },
          "scenes": [
            { "kind": "card", "role": "intro", "title": "Opening", "seconds": 2, "animation": "rise" },
            { "kind": "card", "title": "Middle", "seconds": 2, "chapter": "Loops", "transition": "cut", "animation": "rise" },
            { "kind": "card", "role": "outro", "title": "Closing", "seconds": 2, "transition": "cut", "animation": "rise" } ] }
        """);

    [Fact]
    public void Opening_and_closing_cards_show_no_chapter_name()
    {
        var (on, off) = Sta(() =>
        {
            using var a = new CompositionRenderer(new CompositionTimeline(Bookends(true), new Dictionary<int, double>()), new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>());
            using var b = new CompositionRenderer(new CompositionTimeline(Bookends(false), new Dictionary<int, double>()), new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>());
            return (new[] { a.Render(1.5), a.Render(3.5), a.Render(5.5) }, new[] { b.Render(1.5), b.Render(3.5), b.Render(5.5) });
        });
        // The chapter starts at 0, so the opening card is inside it, as is the closing card: neither shows its name.
        var t = new CompositionTimeline(Bookends(true), new Dictionary<int, double>());
        Assert.Equal("Loops", t.ChapterAt(1.5)?.Label);
        Assert.Equal("Loops", t.ChapterAt(5.5)?.Label);
        Assert.Equal(off[0], on[0]);
        Assert.Equal(off[2], on[2]);
        Assert.NotEqual(off[1], on[1]);                               // the middle scene does
    }
}