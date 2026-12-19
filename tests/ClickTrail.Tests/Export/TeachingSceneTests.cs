using ClickTrail.Core.Model;
using ClickTrail.Core.Video;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>Scenes that ask the viewer to take part: a question with choices, a gap in code, a bug to spot.</summary>
public sealed class TeachingSceneTests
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

    private static VideoComposition Video(params Scene[] scenes) => new()
    {
        Title = "Teach",
        Canvas = { Resolution = "Full HD", Fps = 15, ProgressBar = false, Captions = false },
        Scenes = scenes.ToList(),
    };

    private static CompositionTimeline Timeline(VideoComposition c) =>
        new(c, c.Scenes.Select((_, i) => i).ToDictionary(i => i, _ => 4.0));

    /// <summary>The words on the frame drawn at each time (seconds into the video), one line of text each.</summary>
    private static List<List<string>> Words(VideoComposition c, params double[] times) => Sta(() =>
    {
        var t = Timeline(c);
        using var r = new CompositionRenderer(t, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>())
            { KeepDrawing = true, ReuseRepeats = false, GridPictures = false };   // words kept as words, as the look check reads them
        var all = new List<List<string>>();
        foreach (var time in times)
        {
            var pixels = r.Render(time);
            var (_, texts) = LookCheck.Read(r.LastDrawing!, pixels, r.Width, r.Height);
            all.Add(texts.Select(x => x.Text).ToList());
        }
        return all;
    });

    /// <summary>A moment in scene <paramref name="k"/> once its last point has come in, before the next scene starts to come in.</summary>
    private static double Settled(CompositionTimeline t, int k) =>
        t.Starts[k] + (t.Composition.Scenes[k].Points.Count > 0 ? t.PointStart(k, t.Composition.Scenes[k].Points.Count - 1) + 0.7 : 1);

    private const string Fixed = "decimal bill = 400;\ndecimal tipPercent = 10;\n\ndecimal tip = bill * tipPercent / 100;\nConsole.WriteLine(bill + tip);";
    private const string Buggy = "decimal bill = 400;\ndecimal tipPercent = 10;\n\ndecimal tip = bill * tipPercent;\nConsole.WriteLine(bill + tip);";

    private static Scene Question() => new()
    {
        Kind = SceneKind.Card, Title = "Which type keeps money exact?", Narration = "Which type should hold money?", Countdown = 5,
        Choices = new() { "double", "decimal", "float", "int" }, Answer = 2, AnswerNote = "decimal keeps every paisa exact.",
    };

    [Fact]
    public void Questions_gaps_and_bugs_are_checked_before_rendering()
    {
        var c = Video(
            new Scene { Kind = SceneKind.Code, Code = Fixed, Choices = new() { "a" }, Answer = 3 },
            new Scene { Kind = SceneKind.Card, Title = "Q", Choices = new() { "yes", "no" } },
            new Scene { Kind = SceneKind.Card, Title = "Q", Answer = 1 },
            new Scene { Kind = SceneKind.Code, Code = Fixed, Gap = new CodeGap { Line = 4, Text = "tipPercent / 1000" } },
            new Scene { Kind = SceneKind.Code, Code = Fixed, Gap = new CodeGap { Line = 9, Text = "x" } },
            new Scene { Kind = SceneKind.Code, Code = Fixed, Bug = true },
            new Scene { Kind = SceneKind.Card, Title = "Q", Gap = new CodeGap { Line = 1, Text = "Q" } });
        var problems = c.Validate().ToList();
        Assert.Contains(problems, p => p.StartsWith("Scene 1: \"choices\" go on a card"));
        Assert.Contains(problems, p => p.StartsWith("Scene 1: give 2 to 6 \"choices\""));
        Assert.Contains(problems, p => p.StartsWith("Scene 1: \"answer\" must say which choice is right (1 to 1)"));
        Assert.Contains(problems, p => p.StartsWith("Scene 2: \"answer\" must say which choice is right (1 to 2)"));
        Assert.Contains(problems, p => p.StartsWith("Scene 3: \"answer\" and \"answerNote\" go with \"choices\""));
        Assert.Contains(problems, p => p.StartsWith("Scene 4: the gap's \"text\" must be written on line 4"));
        Assert.Contains(problems, p => p.StartsWith("Scene 5: the gap's \"line\" must be 1 to 5"));
        Assert.Contains(problems, p => p.StartsWith("Scene 6: \"bug\" goes on a code scene with \"before\""));
        Assert.Contains(problems, p => p.StartsWith("Scene 7: \"gap\" goes on a code scene"));

        var good = Video(Question(),
            new Scene { Kind = SceneKind.Code, Code = Fixed, Gap = new CodeGap { Line = 4, Text = "tipPercent / 100" } },
            new Scene { Kind = SceneKind.Code, Code = Fixed, Before = Buggy, Bug = true });
        Assert.Empty(good.Validate());
    }

    [Fact]
    public void A_question_marks_its_answer_after_the_time_to_think()
    {
        var c = Video(new Scene { Kind = SceneKind.Card, Title = "Start", Seconds = 2 }, Question());
        var t = Timeline(c);
        double reveal = t.RevealAt(1)!.Value;
        // The narration (4 s), then the countdown (5 s); the answer then stays on for a moment before the scene ends.
        Assert.InRange(reveal, 8.5, 10.5);
        Assert.True(t.Lengths[1] >= reveal + 2.4, $"The scene ends {t.Lengths[1] - reveal:0.0} s after the answer.");
        Assert.Null(t.RevealAt(0));

        var frames = Words(c, t.Starts[1] + 3, t.Starts[1] + reveal + 1.5);
        var before = frames[0];
        var after = frames[1];
        Assert.Contains("Which type keeps money exact?", before);
        Assert.Contains("decimal", before);
        Assert.Contains("A", before);
        Assert.Contains("D", before);
        Assert.DoesNotContain("✓", before);
        Assert.DoesNotContain("decimal keeps every paisa exact.", before);
        Assert.Contains("✓", after);
        Assert.True(after.Count(x => x == "✗") == 3, string.Join(" | ", after));
        Assert.Contains("decimal keeps every paisa exact.", after);
        Assert.DoesNotContain("Answer next", after);   // the ring has gone once the answer shows
    }

    [Fact]
    public void A_gap_in_code_hides_its_text_until_the_answer()
    {
        var c = Video(new Scene
        {
            Kind = SceneKind.Code, Title = "Program.cs", Language = "csharp", Code = Fixed, Countdown = 4,
            Narration = "Fill the gap.", Gap = new CodeGap { Line = 4, Text = "tipPercent / 100" },
        });
        var t = Timeline(c);
        double reveal = t.RevealAt(0)!.Value;
        Assert.True(t.Lengths[0] >= reveal + 2.4);
        var frames = Words(c, 2, reveal + 2);
        string hidden = string.Join("\n", frames[0]), shown = string.Join("\n", frames[1]);
        Assert.Contains("decimal tip = bill *", hidden);
        Assert.Contains("?", frames[0]);
        Assert.DoesNotContain("tipPercent / 100", hidden);
        Assert.Contains("tipPercent / 100", shown);
        Assert.DoesNotContain("?", frames[1]);
    }

    [Fact]
    public void A_recap_card_shows_its_points_on_every_layout()
    {
        var c = Video(
            new Scene { Kind = SceneKind.Card, Title = "Start", Chapter = "Money", Seconds = 2 },
            new Scene { Kind = SceneKind.Card, Title = "Totals", Chapter = "Totals", Seconds = 2 },
            new Scene { Kind = SceneKind.Card, Role = "outro", Title = "Thanks", Seconds = 2 });
        c.Recap = new RecapCard();
        var made = Restructure.Apply(c);
        var t = Timeline(made);
        Assert.Equal("What you learned", made.Scenes[2].Title);
        var words = Words(made, Settled(t, 2))[0];
        Assert.Contains("What you learned", words);
        Assert.Contains("Money", words);
        Assert.Contains("Totals", words);
        foreach (var layout in new[] { CardLayout.Centered, CardLayout.Split, CardLayout.Left })
        {
            var card = Video(new Scene { Kind = SceneKind.Card, Layout = layout, Title = "Remember", Seconds = 3,
                Points = { new CardPoint { Text = "decimal for money", Start = 0.2 } } });
            Assert.Contains("decimal for money", Words(card, 2.5)[0]);
        }
    }

    private static VideoComposition Chapters() => Video(
        new Scene { Kind = SceneKind.Card, Role = "intro", Title = "Money in C#", Seconds = 3 },
        new Scene { Kind = SceneKind.Card, Title = "Decimal", Chapter = "Store money", Seconds = 2 },
        new Scene { Kind = SceneKind.Card, Title = "Totals", Chapter = "Add a tip", Seconds = 2 },
        new Scene { Kind = SceneKind.Card, Role = "outro", Title = "Thanks", Seconds = 2 });

    [Fact]
    public void Goals_come_after_the_intro_and_are_ticked_off_before_the_end()
    {
        var c = Chapters();
        c.Goals = new GoalsCard();
        Assert.Empty(c.Validate());
        var made = Restructure.Apply(c);
        Assert.Equal(new[] { "Money in C#", "By the end you can", "Decimal", "Totals", "By the end you can", "Thanks" }, made.Scenes.Select(s => s.Title));
        // Made from the chapter names when no goals are given.
        Assert.Equal(new[] { "Store money", "Add a tip" }, made.Scenes[1].Points.Select(p => p.Text));
        Assert.False(made.Scenes[1].Ticks);
        Assert.True(made.Scenes[4].Ticks);
        Assert.Null(made.Goals);

        var t = Timeline(made);
        var frames = Words(made, t.Starts[1] + 1.2, Settled(t, 1), Settled(t, 4));
        Assert.Contains("By the end you can", frames[0]);
        Assert.DoesNotContain("Add a tip", frames[0]);      // one at a time
        Assert.Contains("Add a tip", frames[1]);
        Assert.Contains("1", frames[1]);
        Assert.DoesNotContain("✓", frames[1]);
        Assert.Equal(2, frames[2].Count(x => x == "✓"));     // every goal ticked off at the end

        c.Goals = new GoalsCard { Items = new() { "store money exactly" }, End = false, Say = true };
        made = Restructure.Apply(c);
        Assert.Equal(5, made.Scenes.Count);
        Assert.Equal("By the end of this video, you can store money exactly.", made.Scenes[1].Narration);

        c.Goals = new GoalsCard { Items = new() };
        Assert.Contains("\"goals.items\" lists 1 to 6 goals", string.Join("\n", c.Validate()));
        var one = Video(new Scene { Kind = SceneKind.Card, Title = "Only", Chapter = "One", Seconds = 2 });
        one.Goals = new GoalsCard();
        Assert.Contains("\"goals\" are made from the chapter names", string.Join("\n", one.Validate()));
    }

    [Fact]
    public void The_opening_card_shows_the_level_the_length_and_what_to_know_first()
    {
        Assert.Equal("45 s", CompositionRenderer.LengthText(44.6));
        Assert.Equal("1 min", CompositionRenderer.LengthText(61));
        Assert.Equal("12 min", CompositionRenderer.LengthText(725));
        var c = Chapters();
        c.Level = "Beginner";
        c.Needs = new() { "variables", "if statements" };
        Assert.Empty(c.Validate());
        var frames = Words(c, 2, Settled(Timeline(c), 1));
        Assert.Contains("Beginner", frames[0]);
        Assert.Contains(CompositionRenderer.LengthText(Timeline(c).Duration), frames[0]);
        Assert.Contains("Before this: variables, if statements", frames[0]);
        Assert.DoesNotContain("Beginner", frames[1]);        // on the opening card only
        c.Level = new string('x', 31);
        c.Needs = Enumerable.Repeat("a", 6).ToList();
        var problems = string.Join("\n", c.Validate());
        Assert.Contains("\"level\" must be 1 to 30 characters", problems);
        Assert.Contains("\"needs\" lists up to 5 things", problems);
    }

    [Fact]
    public void The_wrong_way_and_the_right_way_show_side_by_side_at_one_size()
    {
        var scene = new Scene
        {
            Kind = SceneKind.Code, Title = "Program.cs", Language = "csharp", Seconds = 4,
            Wrong = "double bill = 400.10;\nConsole.WriteLine(bill * 3);", Code = "decimal bill = 400.10m;\nConsole.WriteLine(bill * 3);",
        };
        var c = Video(scene);
        Assert.Empty(c.Validate());
        var words = Words(c, 3)[0];
        Assert.Contains("✗ Avoid this", words);
        Assert.Contains("✓ Do this", words);
        Assert.Contains(words, x => x.Contains("double bill = 400.10;"));
        Assert.Contains(words, x => x.Contains("decimal bill = 400.10m;"));
        // Both windows use one text size: the same lines read at the same height.
        var sizes = Sta(() =>
        {
            var t = Timeline(c);
            using var r = new CompositionRenderer(t, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>())
                { KeepDrawing = true, ReuseRepeats = false, GridPictures = false };
            var pixels = r.Render(3);
            return LookCheck.Read(r.LastDrawing!, pixels, r.Width, r.Height).Texts.Where(x => x.Text.Contains("bill")).Select(x => Math.Round(x.Em, 1)).Distinct().ToList();
        });
        Assert.Single(sizes);
        // Only the right way shows at first; it comes in a moment later.
        Assert.DoesNotContain("✓ Do this", Words(c, 0.3)[0]);

        c.Scenes[0].Before = "x";
        Assert.Contains("\"wrong\" shows two windows side by side", string.Join("\n", c.Validate()));
        var card = Video(new Scene { Kind = SceneKind.Card, Title = "T", Wrong = "x" });
        Assert.Contains("\"wrong\" goes on a code scene", string.Join("\n", card.Validate()));
    }

    [Fact]
    public void Pause_and_try_holds_the_task_with_the_time_left_and_a_chapter_of_its_own()
    {
        var c = Video(
            new Scene { Kind = SceneKind.Card, Title = "Totals", Chapter = "Totals", Seconds = 2 },
            new Scene { Kind = SceneKind.Card, Title = "Add a 5% service charge to the bill", Try = true, Seconds = 12,
                Points = { new CardPoint { Text = "Use decimal", Start = 1 }, new CardPoint { Text = "Print the total", Start = 2 } } });
        Assert.Empty(c.Validate());
        var made = Restructure.Apply(c);
        Assert.Equal("Try it", made.Scenes[1].Chapter);
        Assert.Null(c.Scenes[1].Chapter);
        var t = Timeline(made);
        var early = Words(made, t.Starts[1] + 3)[0];
        var late = Words(made, t.Starts[1] + 9)[0];
        Assert.Contains("PAUSE AND TRY", early);
        Assert.Contains("Add a 5% service charge to the bill", early);
        Assert.Contains("• Print the total", early);
        // The seconds left count down.
        int Left(List<string> w) => int.Parse(w.Single(x => x.EndsWith(" s")).Replace(" s", ""));
        Assert.True(Left(early) > Left(late), $"{Left(early)} then {Left(late)}");
        Assert.Contains("\"try\" goes on a card", string.Join("\n", Video(new Scene { Kind = SceneKind.Code, Code = "x", Try = true }).Validate()));
    }

    [Fact]
    public void A_viewer_question_shows_who_asked_and_starts_its_own_chapter()
    {
        var c = Video(
            new Scene { Kind = SceneKind.Card, Title = "Totals", Chapter = "Totals", Seconds = 2 },
            new Scene { Kind = SceneKind.Card, Title = "Why not use double for money?", Asked = "priya", Seconds = 4 },
            new Scene { Kind = SceneKind.Card, Title = "Can I round to rupees?", Asked = "", Seconds = 4 });
        Assert.Empty(c.Validate());
        var made = Restructure.Apply(c);
        Assert.Equal("Your questions", made.Scenes[1].Chapter);
        Assert.Null(made.Scenes[2].Chapter);   // one chapter for a row of questions
        var t = Timeline(made);
        var words = Words(made, t.Starts[1] + 2, t.Starts[2] + 2);
        Assert.Contains("Why not use double for money?", words[0]);
        Assert.Contains("priya asked", words[0]);
        Assert.Contains("P", words[0]);
        Assert.Contains("A viewer asked", words[1]);
        var bad = Video(new Scene { Kind = SceneKind.Code, Code = "x", Asked = "Sam" });
        Assert.Contains("\"asked\" goes on a card", string.Join("\n", bad.Validate()));
    }

    [Fact]
    public void A_bug_waits_for_the_viewer_before_it_is_fixed()
    {
        var bug = new Scene
        {
            Kind = SceneKind.Code, Title = "Program.cs", Language = "csharp", Code = Fixed, Before = Buggy, Bug = true, Countdown = 5,
            Narration = "This prints 4400. Can you spot the bug? Look at the tip.",
        };
        var plain = new Scene
        {
            Kind = SceneKind.Code, Title = "Program.cs", Language = "csharp", Code = Fixed, Before = Buggy,
            Narration = "This prints 4400. Can you spot the bug? Look at the tip.",
        };
        var t = Timeline(Video(bug));
        double change = t.Lesson(0)!.Diff!.ChangeAt;
        // After the words (4 s) and the five seconds to think, not part-way through the words as a change usually is.
        Assert.InRange(change, 8.8, 10);
        Assert.True(Timeline(Video(plain)).Lesson(0)!.Diff!.ChangeAt < 4);
        Assert.True(t.Lengths[0] > change + 1);

        var frames = Words(Video(bug), 3, t.Lengths[0] - 0.2);
        Assert.Contains("Spot the bug", frames[0]);
        Assert.Contains("✓ Fixed", frames[1]);
        Assert.Contains(frames[1], x => x.Contains("tipPercent / 100"));
    }
}

