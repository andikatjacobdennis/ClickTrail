using ClickTrail.Core.Model;
using ClickTrail.Core.Video;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>A duster that wipes the board (within a maths scene, or into the next scene) and smoke over the stage.</summary>
public sealed class BoardTests
{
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

    private static int Count(byte[] px, Func<byte, byte, byte, bool> colour)
    {
        int n = 0;
        for (int i = 0; i < px.Length; i += 4) if (colour(px[i + 2], px[i + 1], px[i])) n++;
        return n;
    }

    private static bool Light(byte red, byte green, byte blue) => red > 200 && green > 200 && blue > 190;

    private static VideoComposition Wiping(List<BoardWipe> wipes) => new()
    {
        Title = "Board",
        Canvas = { Resolution = "HD", Fps = 15, ProgressBar = false, Captions = false },
        Scenes =
        {
            new Scene
            {
                Kind = SceneKind.Math, Board = "chalkboard", Wipes = wipes,
                Narration = "Two x is eight. So x is four. Now a new one. Three y is twelve.",
                Math = new()
                {
                    new MathLine { Tex = "2x = 8" }, new MathLine { Tex = "x = 4" }, new MathLine { Tex = "3y = 12" },
                },
            },
        },
    };

    [Fact]
    public void Wipes_are_checked_before_rendering()
    {
        var c = new VideoComposition
        {
            Scenes =
            {
                new Scene { Kind = SceneKind.Math, Math = new() { new MathLine { Tex = "x" } }, Wipes = new() { new BoardWipe(), new BoardWipe { At = new Moment { Seconds = 1 }, Lines = new() { 2 } } } },
                new Scene { Kind = SceneKind.Card, Title = "Hi", Wipes = new() { new BoardWipe { At = new Moment { Seconds = 1 } } } },
                new Scene { Kind = SceneKind.Card, Title = "Hi", Overlays = { new Overlay { Type = OverlayType.Smoke, Size = 2 } } },
            },
        };
        var problems = c.Validate().ToList();
        Assert.Contains("Scene 1: wipe 1 needs \"at\": when the duster wipes the board.", problems);
        Assert.Contains("Scene 1: wipe 2: line 2 is not one of the scene's lines (1 to 1).", problems);
        Assert.Contains(problems, p => p.StartsWith("Scene 2: \"math\", \"parts\", \"numbered\", \"write\", \"board\" and \"wipes\" belong to maths scenes"));
        Assert.Contains(problems, p => p.StartsWith("Scene 3: smoke's \"size\""));
    }

    [Fact]
    public void After_the_board_is_wiped_the_next_line_is_written_at_the_top() => Sta(() =>
    {
        var c = Wiping(new() { new BoardWipe { At = new Moment { Word = "Now" } } });
        Assert.Empty(c.Validate());
        var t = new CompositionTimeline(c, new Dictionary<int, double> { [0] = 6.0 });
        var lesson = t.Lesson(0)!;
        var (at, lines) = lesson.Wipes.Single();
        Assert.Null(lines);
        // No line is written while the duster is on the board, and the scene lasts until it is done.
        Assert.True(lesson.Steps[2] >= at + CompositionTimeline.WipeSeconds, $"{lesson.Steps[2]} < {at + CompositionTimeline.WipeSeconds}");
        Assert.True(lesson.End >= at + CompositionTimeline.WipeSeconds);
        Assert.Contains(CompositionSound.EffectTimes(t, 0), e => e.Effect == CompositionSound.SoundEffect.Rub && Math.Abs(e.At - at) < 1e-9);

        using var r = new CompositionRenderer(t, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>()) { ReuseRepeats = false };
        var before = r.Render(at - 0.1);
        var wiped = r.Render(at + CompositionTimeline.WipeSeconds + 0.1);
        var again = r.Render(lesson.Steps[2] + 1.0);
        int written = Count(before, Light), left = Count(wiped, Light);
        Assert.True(written > 400 && left < written / 4, $"{written}, {left}");
        // The new line is written where the first line was, at the top.
        static int Top(byte[] px, int w) { for (int i = 0; i < px.Length; i += 4) if (Light(px[i + 2], px[i + 1], px[i])) return i / 4 / w; return -1; }
        int first = Top(before, r.Width), next = Top(again, r.Width);
        Assert.True(Math.Abs(first - next) < 12, $"{first}, {next}");
        return 0;
    });

    [Fact]
    public void A_wipe_of_one_line_leaves_the_others() => Sta(() =>
    {
        var c = Wiping(new() { new BoardWipe { At = new Moment { Seconds = 9 }, Lines = new() { 1 } } });
        var t = new CompositionTimeline(c, new Dictionary<int, double> { [0] = 6.0 });
        var lesson = t.Lesson(0)!;
        Assert.Equal(new[] { 0 }, lesson.Wipes.Single().Lines);
        using var r = new CompositionRenderer(t, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>()) { ReuseRepeats = false };
        int before = Count(r.Render(8.9), Light), after = Count(r.Render(9 + CompositionTimeline.WipeSeconds + 0.1), Light);
        Assert.True(after < before * 0.8 && after > before * 0.4, $"{before}, {after}");
        return 0;
    });

    [Fact]
    public void A_duster_wipes_one_scene_away_to_show_the_next() => Sta(() =>
    {
        var c = Wiping(new());
        c.Scenes.Add(new Scene { Kind = SceneKind.Card, Title = "Next", Transition = TransitionKind.Duster, Narration = "The next part." });
        Assert.Empty(c.Validate());
        var t = new CompositionTimeline(c, new Dictionary<int, double> { [0] = 6.0, [1] = 2.0 });
        Assert.Equal(CompositionTimeline.DusterSeconds, t.TransitionLength(1));
        Assert.Equal(c.Canvas.TransitionSeconds, t.TransitionLength(0));
        Assert.Contains(CompositionSound.EffectTimes(t, 1), e => e.Effect == CompositionSound.SoundEffect.RubIn);
        using var r = new CompositionRenderer(t, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>()) { ReuseRepeats = false };
        static bool Slate(byte red, byte green, byte blue) => green > red + 10 && green > blue && green is > 50 and < 110;
        static bool Wood(byte red, byte green, byte blue) => red > 110 && red < 200 && green > 60 && green < 140 && blue < 80 && red > green + 30;
        double start = t.Starts[1];
        int board = Count(r.Render(start - 0.05), Slate), half = Count(r.Render(start + 0.6), Slate), gone = Count(r.Render(start + CompositionTimeline.DusterSeconds + 0.1), Slate);
        Assert.True(half < board * 0.9 && half > board * 0.1 && gone < board * 0.05, $"{board}, {half}, {gone}");
        Assert.True(Count(r.Render(start + 0.6), Wood) > 500);
        return 0;
    });

    [Fact]
    public void Smoke_drifts_and_is_the_same_on_every_render() => Sta(() =>
    {
        var c = new VideoComposition
        {
            Title = "Smoke",
            Canvas = { Resolution = "HD", Fps = 15, ProgressBar = false, Captions = false },
            Scenes = { new Scene { Kind = SceneKind.Card, Title = "Smoke", Narration = "Smoke drifts over the stage for a while.", Overlays = { new Overlay { Type = OverlayType.Smoke, Start = 0, Size = 0.7 } } } },
        };
        Assert.Empty(c.Validate());
        var t = new CompositionTimeline(c, new Dictionary<int, double> { [0] = 4.0 });
        using var r = new CompositionRenderer(t, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>()) { ReuseRepeats = false };
        static bool Grey(byte red, byte green, byte blue) => red > 60 && Math.Abs(red - green) < 20 && Math.Abs(green - blue) < 30;
        var first = r.Render(2.0);
        Assert.Equal(first, r.Render(2.0));
        Assert.True(Count(first, Grey) > Count(r.Render(0.0), Grey) + 2000);
        Assert.NotEqual(first, r.Render(3.0));
        return 0;
    });
}
