using ClickTrail.Core.Model;
using ClickTrail.Core.Video;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>Lines of a code scene marked one span after another, with the camera moving in on them.</summary>
public sealed class CodeFocusTests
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

    private const string Work =
        "static class Work\n{\n    public static int AddFive(int x)\n    {\n        int five = 5;\n        return x + five;\n    }\n\n"
        + "    public static int Twice(int x)\n    {\n        return x * 2;\n    }\n\n    public static int Zero() => 0;\n}";

    private static VideoComposition Video(params LineFocus[] focus)
    {
        var scene = new Scene
        {
            Kind = SceneKind.Code, Title = "Work.cs", Language = "csharp", Code = Work,
            Narration = "Here is the class. First look at AddFive. Then look at Twice.",
        };
        scene.Focus.AddRange(focus);
        return new VideoComposition
        {
            Title = "Focus",
            Canvas = { Resolution = "HD", Fps = 15, ProgressBar = false, Captions = false },
            Scenes = { scene },
        };
    }

    [Fact]
    public void Code_focus_is_checked_before_rendering()
    {
        var c = Video(new LineFocus { Lines = "3-7" }, new LineFocus { Lines = "14-20" }, new LineFocus());
        c.Scenes.Add(new Scene { Kind = SceneKind.Card, Title = "Hi", Focus = { new LineFocus { Lines = "1" } } });
        c.Scenes.Add(new Scene { Kind = SceneKind.Code, Code = "int a = 1;", Before = "int a = 0;", Focus = { new LineFocus { Lines = "1" } } });
        var problems = c.Validate().ToList();
        Assert.Contains("Scene 1: a focus's \"lines\" must be like \"4\" or \"4-6\", within the code's 15 lines.", problems);
        Assert.Equal(2, problems.Count(p => p.StartsWith("Scene 1: a focus's \"lines\"", StringComparison.Ordinal)));
        Assert.Contains("Scene 2: \"focus\" belongs to terminal and code scenes.", problems);
        Assert.Contains("Scene 3: \"focus\" and \"before\" cannot be used together: the change marks its own lines.", problems);
    }

    [Fact]
    public void Each_focus_comes_with_its_sentence_and_lasts_until_the_next()
    {
        var c = Video(new LineFocus { Lines = "3-7" }, new LineFocus { Lines = "9-12" });
        Assert.Empty(c.Validate());
        var t = new CompositionTimeline(c, new Dictionary<int, double> { [0] = 6.0 });
        var words = t.NarrationWords(0);
        var sentences = LessonSchedule.SentenceStarts(words);
        var focus = t.Lesson(0)!.Focus;
        Assert.Equal(2, focus.Count);
        // The first sentence shows the whole class; focus 1 comes with sentence 2, focus 2 with sentence 3.
        Assert.Equal((2, 6), (focus[0].From, focus[0].To));
        Assert.Equal(sentences[1], focus[0].Start, 6);
        Assert.Equal(sentences[2], focus[1].Start, 6);
        Assert.Equal(focus[1].Start, focus[0].End, 6);
        Assert.True(double.IsPositiveInfinity(focus[1].End));
        // A focus at a word, and one that ends on its own.
        c.Scenes[0].Focus[1].At = new Moment { Word = "Twice" };
        c.Scenes[0].Focus[0].End = 1.0;
        var byWord = new CompositionTimeline(c, new Dictionary<int, double> { [0] = 6.0 });
        Assert.Equal(LessonSchedule.WordTime(byWord.NarrationWords(0), "Twice"), byWord.Lesson(0)!.Focus[1].Start);
        Assert.Equal(1.0, byWord.Lesson(0)!.Focus[0].End);
    }

    [Fact]
    public void The_camera_moves_in_on_the_lines_and_straight_on_to_the_next() => Sta(() =>
    {
        var c = Video(new LineFocus { Lines = "3-7" }, new LineFocus { Lines = "9-12" });
        var t = new CompositionTimeline(c, new Dictionary<int, double> { [0] = 6.0 });
        var focus = t.Lesson(0)!.Focus;
        using var r = new CompositionRenderer(t, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>()) { ReuseRepeats = false };
        // The window's left edge: the leftmost pixel of the editor's own dark colour. Closer, the window grows past it.
        int Left(byte[] px)
        {
            int best = r.Width;
            for (int i = 0; i < px.Length; i += 4)
                if (px[i + 2] == 0x0D && px[i + 1] == 0x11 && px[i] == 0x17) best = Math.Min(best, i / 4 % r.Width);
            return best;
        }
        // The amber bar at the left of a marked line.
        static int Bar(byte[] px)
        {
            int n = 0;
            for (int i = 0; i < px.Length; i += 4) if (px[i + 2] > 240 && px[i + 1] is > 175 and < 205 && px[i] < 60) n++;
            return n;
        }
        var whole = r.Render(Math.Max(0.1, focus[0].Start - 0.5));
        var first = r.Render(focus[0].Start + 0.6);
        var between = r.Render(focus[0].End);
        var second = r.Render(focus[1].Start + 0.6);
        Assert.Equal(0, Bar(whole));
        Assert.True(Bar(first) > 0 && Bar(second) > 0);
        int plain = Left(whole), closer = Left(first), across = Left(between);
        Assert.True(closer < plain - 60, $"{plain} → {closer}");
        // From one span to the next the camera does not pull back to the whole window on the way.
        Assert.True(across < plain - 40, $"{plain}, between {across}");
        // Without zoom, the lines are only marked.
        c.Scenes[0].Focus[0].Zoom = false;
        var still = new CompositionTimeline(c, new Dictionary<int, double> { [0] = 6.0 });
        using var r2 = new CompositionRenderer(still, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>()) { ReuseRepeats = false };
        var marked = r2.Render(still.Lesson(0)!.Focus[0].Start + 0.6);
        Assert.True(Bar(marked) > 0);
        Assert.True(Math.Abs(Left(marked) - plain) <= 2, $"{plain}, {Left(marked)}");
        return 0;
    });
}
