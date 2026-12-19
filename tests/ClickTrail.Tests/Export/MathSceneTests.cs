using System.Windows;
using System.Windows.Media;
using ClickTrail.Core.Model;
using ClickTrail.Core.Video;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>Formulae read from the usual backslash notation, laid out as printed maths and built up line by line.</summary>
public sealed class MathSceneTests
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

    [Theory]
    [InlineData("a^2 + b^2 = c^2", "a^2 + b^2 = c^2")]
    [InlineData(@"x = \frac{-b \pm \sqrt{b^2 - 4ac}}{2a}", "x = (−b ± √(b^2 − 4ac))/(2a)")]
    [InlineData(@"\sum_{i=1}^{n} i", "∑_(i = 1)^n i")]
    [InlineData(@"\alpha + \Omega \le \infty", "α + Ω ≤ ∞")]
    [InlineData(@"\forall x \in \mathbb{R}", "∀x ∈ ℝ")]
    [InlineData(@"\left( \frac{1}{2} \right)", "(1/2)")]
    [InlineData(@"f'(x)", "f′(x)")]
    [InlineData(@"3.14 \times 10^{-2}", "3.14 × 10^(−2)")]
    public void Formulae_are_read_from_the_usual_notation(string tex, string plain) =>
        Assert.Equal(plain, MathNotation.Plain(MathNotation.Parse(tex)));

    [Theory]
    [InlineData(@"\frac{1}", "\\frac (the bottom) needs something after it (at character 9).")]
    [InlineData("x^", "a power (^) needs something after it (at character 3).")]
    [InlineData(@"\left( x", "a \\left has no \\right (at character 9).")]
    [InlineData(@"\fraq{1}{2}", "\\fraq is not a command ClickTrail knows (at character 1).")]
    [InlineData("{x", "a \"{\" is not closed with \"}\" (at character 3).")]
    [InlineData("x}", "a \"}\" has no \"{\" before it (at character 2).")]
    [InlineData(@"\begin{pmatrix} 1 & 2", "\\begin{pmatrix} has no \\end{pmatrix} (at character 1).")]
    [InlineData(@"\begin{table} 1 \end{table}", "\"table\" is not a layout ClickTrail draws: use matrix, pmatrix, bmatrix, vmatrix, cases or aligned (at character 1).")]
    [InlineData("x^2^3", "two powers (^) in a row: put them in braces, x^{a^b} (at character 4).")]
    [InlineData("", "the formula is empty.")]
    public void A_formula_that_cannot_be_read_says_what_and_where(string tex, string problem) =>
        Assert.Equal(problem, MathNotation.Problem(tex));

    [Fact]
    public void Matrices_cases_and_named_parts_are_read()
    {
        var m = Assert.IsType<MathMatrix>(MathNotation.Parse(@"\begin{bmatrix} 1 & 2 \\ 3 & 4 \end{bmatrix}").Items.Single());
        Assert.Equal(("[", "]", 2, 2), (m.Open, m.Close, m.Rows.Count, m.Rows[0].Count));
        var cases = Assert.IsType<MathMatrix>(MathNotation.Parse(@"\begin{cases} x & x \ge 0 \\ -x & x < 0 \end{cases}").Items.Single());
        Assert.True(cases.Cases);
        Assert.Equal(new[] { "lhs", "two" }, MathNotation.Names(MathNotation.Parse(@"\class{lhs}{2x + \class{two}{3}} = 11")));
        Assert.Equal("1,234,567.5", MathNotation.Number("1234567.5", System.Globalization.CultureInfo.GetCultureInfo("en-US")));
        Assert.Equal("12,34,567", MathNotation.Number("1234567", System.Globalization.CultureInfo.GetCultureInfo("en-IN")));
        Assert.Equal("2024", MathNotation.Number("2024", System.Globalization.CultureInfo.GetCultureInfo("en-US")));
    }

    [Fact]
    public void Maths_scenes_are_checked_before_rendering()
    {
        var c = new VideoComposition
        {
            Scenes =
            {
                new Scene { Kind = SceneKind.Math },
                new Scene { Kind = SceneKind.Math, Math = new() { new MathLine { Tex = @"\fraq{1}{2}" }, new MathLine { Tex = @"\class{x}{2} = 2" } },
                    Parts = new() { new MathPart { Name = "y" } } },
                new Scene { Kind = SceneKind.Card, Title = "Hi", Math = new() { new MathLine { Tex = "x" } } },
                new Scene { Kind = SceneKind.Math, Math = new() { new MathLine { Tex = "x" } }, Write = "ink", Board = "green" },
                new Scene { Kind = SceneKind.Card, Title = "Hi", Write = "chalk" },
            },
        };
        var problems = c.Validate().ToList();
        Assert.Contains(problems, p => p.StartsWith("Scene 1: a maths scene needs \"math\""));
        Assert.Contains("Scene 2: maths line 1: \\fraq is not a command ClickTrail knows (at character 1).", problems);
        Assert.Contains(problems, p => p.StartsWith("Scene 2: the part \"y\" is not named in the formulae"));
        Assert.DoesNotContain(problems, p => p.Contains("part \"x\""));
        Assert.Contains(problems, p => p.StartsWith("Scene 3: \"math\", \"parts\", \"numbered\", \"write\", \"board\" and \"wipes\" belong to maths scenes"));
        Assert.Contains("Scene 4: \"write\" must be \"type\", \"pen\", \"chalk\", \"brush\" or \"crayon\".", problems);
        Assert.Contains("Scene 4: \"board\" must be \"chalkboard\" or \"whiteboard\".", problems);
        Assert.Contains(problems, p => p.StartsWith("Scene 5: \"math\", \"parts\", \"numbered\", \"write\", \"board\" and \"wipes\" belong"));
    }

    [Fact]
    public void Formulae_are_laid_out_as_printed_maths() => Sta(() =>
    {
        var square = MathLayout.Build(MathNotation.Parse("a^2 + b^2 = c^2"), 60);
        Assert.NotNull(square.RelationX);
        Assert.Equal(new[] { "a^2", "+", "b^2", "=", "c^2" }, square.Items.Select(i => i.Key));
        // Powers sit above the baseline, smaller than the letters.
        var a = square.Ink[0].Shape.Bounds;
        var two = square.Ink[1].Shape.Bounds;
        Assert.True(two.Bottom < a.Bottom - 10 && two.Height < a.Height * 1.2, $"a {a}, 2 {two}");
        // A fraction stands on both sides of the baseline, centred on the bar.
        var half = MathLayout.Build(MathNotation.Parse(@"\frac{1}{2}"), 60);
        Assert.True(half.Ascent > 30 && half.Descent > 20, $"{half.Ascent} / {half.Descent}");
        // A closing bracket bulges the other way from an opening one.
        var matrix = MathLayout.Build(MathNotation.Parse(@"\begin{pmatrix} 1 \\ 2 \\ 3 \end{pmatrix}"), 60);
        var brackets = matrix.Ink.Where(i => i.Stroke).ToList();
        Assert.Equal(2, brackets.Count);
        bool Bulges(MathInk ink, bool right)
        {
            var b = ink.Shape.GetRenderBounds(new Pen(Brushes.Black, ink.Thickness));
            var outline = ink.Shape.GetWidenedPathGeometry(new Pen(Brushes.Black, ink.Thickness));
            double mid = b.Top + b.Height / 2;
            return outline.FillContains(new Point(right ? b.Right - ink.Thickness * 0.4 : b.Left + ink.Thickness * 0.4, mid));
        }
        Assert.True(Bulges(brackets[0], right: false));
        Assert.True(Bulges(brackets[1], right: true));
        // Named parts know where they are.
        var named = MathLayout.Build(MathNotation.Parse(@"2x + \class{three}{3} = 11"), 60);
        Assert.True(named.Parts["three"].Left > named.Items[1].Box.Right - 1);
        return 0;
    });

    [Fact]
    public void A_step_of_working_marks_what_changed_and_a_list_of_formulae_does_not() => Sta(() =>
    {
        MathPicture Line(string tex) => MathLayout.Build(MathNotation.Parse(tex), 60);
        var step = CompositionRenderer.ChangedRuns(Line("2x = 11 - 3"), Line("2x = 8"));
        var eight = Line("2x = 8").Items[3].Box;
        Assert.Equal(eight, Assert.Single(step));
        Assert.Empty(CompositionRenderer.ChangedRuns(Line(@"A = \begin{pmatrix} 1 \end{pmatrix}"), Line(@"|x| = \frac{a}{b}")));
        Assert.Empty(CompositionRenderer.ChangedRuns(Line("x = 4"), Line("x = 4")));
        return 0;
    });

    /// <summary>The lowest row with a pixel of the colour, or -1.</summary>
    private static int Lowest(byte[] px, int w, int h, Func<byte, byte, byte, bool> colour)
    {
        for (int y = h - 1; y >= 0; y--)
            for (int x = 0; x < w; x++)
            {
                int i = (y * w + x) * 4;
                if (colour(px[i + 2], px[i + 1], px[i])) return y;
            }
        return -1;
    }

    private static int Count(byte[] px, Func<byte, byte, byte, bool> colour)
    {
        int n = 0;
        for (int i = 0; i < px.Length; i += 4) if (colour(px[i + 2], px[i + 1], px[i])) n++;
        return n;
    }

    [Fact]
    public void Lines_come_in_with_their_sentences_and_a_named_part_moves_to_the_next_line() => Sta(() =>
    {
        var c = new VideoComposition
        {
            Title = "Maths",
            Canvas = { Resolution = "HD", Fps = 15, ProgressBar = false, Captions = false },
            Scenes =
            {
                new Scene
                {
                    Kind = SceneKind.Math, Narration = "Two x plus three is eleven. Take three from both sides. So two x is eight. That is all.",
                    Math = new()
                    {
                        new MathLine { Tex = @"2x + \class{three}{3} = 11" },
                        new MathLine { Tex = @"2x = 11 - \class{three}{3}" },
                        new MathLine { Tex = @"2x = 8" },
                    },
                    Parts = new() { new MathPart { Name = "three", Mark = new Moment { Word = "all" }, Circle = true } },
                },
            },
        };
        Assert.Empty(c.Validate());
        var t = new CompositionTimeline(c, new Dictionary<int, double> { [0] = 8.0 });
        var lines = t.Lesson(0)!.Steps;
        Assert.Equal(3, lines.Count);
        Assert.True(lines[1] > lines[0] + 1 && lines[2] > lines[1] + 1, string.Join(", ", lines));
        var circle = t.Lesson(0)!.Parts.Single();
        Assert.NotNull(circle.Mark);

        using var r = new CompositionRenderer(t, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>()) { ReuseRepeats = false };
        static bool Blue(byte red, byte green, byte blue) => blue > 200 && red < 140 && green > 120 && green < 200;
        static bool White(byte red, byte green, byte blue) => red > 200 && green > 200 && blue > 200;
        static bool Orange(byte red, byte green, byte blue) => red > 200 && green > 80 && green < 160 && blue < 80;
        var first = r.Render(lines[1] - 0.2);
        var moving = r.Render(lines[1] + 0.4);
        var arrived = r.Render(lines[1] + 1.2);
        int top = Lowest(first, r.Width, r.Height, Blue), middle = Lowest(moving, r.Width, r.Height, Blue), bottom = Lowest(arrived, r.Width, r.Height, Blue);
        Assert.True(top > 0 && middle > top + 5 && bottom > middle + 5, $"{top}, {middle}, {bottom}");
        // The third line is not there until its sentence; then more of the formula is drawn.
        Assert.True(Count(r.Render(lines[2] + 1), White) > Count(arrived, White) + 200);
        // The pen circles the part as the words reach it.
        Assert.Equal(0, Count(arrived, Orange));
        Assert.True(Count(r.Render(circle.Mark!.Value + 1.0), Orange) > 100);
        return 0;
    });

    [Theory]
    [InlineData(@"x = \frac{1}{2}", 5)]   // x, =, 1, the bar, 2
    [InlineData("a^2", 2)]
    [InlineData(@"\sqrt{x}", 2)]           // the root sign, x
    [InlineData(@"\left( a \right)", 3)]
    [InlineData(@"\sum_{i=1}^{n} i", 6)]   // the sign, i, =, 1, n, i
    public void A_formula_is_written_in_marks(string tex, int marks) => Assert.Equal(marks, MathNotation.Marks(MathNotation.Parse(tex)));

    private static VideoComposition Written(string how, string? board = null) => new()
    {
        Title = "Maths",
        Canvas = { Resolution = "HD", Fps = 15, ProgressBar = false, Captions = false },
        Scenes =
        {
            new Scene
            {
                Kind = SceneKind.Math, Write = how, Board = board, Narration = "The quadratic formula. That is all for now.",
                Math = new() { new MathLine { Tex = @"x = \frac{-b \pm \sqrt{b^2 - 4ac}}{2a}" } },
            },
        },
    };

    private static bool Light(byte red, byte green, byte blue) => red > 200 && green > 200 && blue > 190;

    [Fact]
    public void A_typed_line_is_written_symbol_by_symbol_with_a_key_for_each() => Sta(() =>
    {
        var c = Written("type");
        Assert.Empty(c.Validate());
        var t = new CompositionTimeline(c, new Dictionary<int, double> { [0] = 4.0 });
        var lesson = t.Lesson(0)!;
        var (start, length) = lesson.Writing.Single();
        int marks = MathNotation.Marks(MathNotation.Parse(c.Scenes[0].Math![0].Tex));
        Assert.Equal(marks, lesson.Keys.Count);
        Assert.Equal(marks * 0.07, length, 3);
        Assert.True(lesson.End >= start + length, $"{lesson.End} < {start + length}");
        using var r = new CompositionRenderer(t, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>()) { ReuseRepeats = false };
        int before = Count(r.Render(start - 0.05), Light), part = Count(r.Render(start + length * 0.3), Light), all = Count(r.Render(start + length + 0.6), Light);
        Assert.Equal(0, before);
        Assert.True(part > 100 && all > part + 300, $"{part}, {all}");
        return 0;
    });

    [Theory]
    [InlineData("pen", null)]
    [InlineData("chalk", "chalkboard")]
    [InlineData("brush", null)]
    [InlineData("crayon", null)]
    public void A_line_written_by_hand_is_drawn_as_the_hand_moves(string how, string? board) => Sta(() =>
    {
        var c = Written(how, board);
        Assert.Empty(c.Validate());
        var t = new CompositionTimeline(c, new Dictionary<int, double> { [0] = 4.0 });
        var (start, length) = t.Lesson(0)!.Writing.Single();
        Assert.Equal(MathNotation.Marks(MathNotation.Parse(c.Scenes[0].Math![0].Tex)) * 0.16, length, 3);
        using var r = new CompositionRenderer(t, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>()) { ReuseRepeats = false };
        var early = r.Render(start + length * 0.15);
        var done = r.Render(start + length + 0.6);
        int part = Count(early, Light), all = Count(done, Light);
        Assert.True(all > part + 300, $"{how}: {part}, {all}");
        if (board == "chalkboard")
        {
            static bool Slate(byte red, byte green, byte blue) => green > red + 10 && green > blue && green is > 50 and < 110;
            Assert.True(Count(done, Slate) > r.Width * r.Height / 3);
        }
        return 0;
    });
}