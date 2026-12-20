using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using ClickTrail.Core.Model;
using ClickTrail.Core.Video;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>Plot scenes: formulas read as people write them, ranges and ticks, checks, timing and drawing.</summary>
public sealed class PlotTests
{
    private static double At(string text, double x) => Formula.TryParse(text, out var f, out var problem) ? f!.At(x) : throw new ArgumentException(problem);

    private static string? Problem(string text) => Formula.TryParse(text, out _, out var problem) ? null : problem;

    private static string One(Plot p) => string.Join("\n", Plots.Problems(p, "Scene 1"));

    // ------------------------------------------------------------------ formulas

    [Fact]
    public void Formulas_are_read_as_people_write_them()
    {
        Assert.Equal(0, At("x^2 - 3x + 2", 1), 9);
        Assert.Equal(6, At("x^2 - 3x + 2", 4), 9);
        Assert.Equal(4, At("2(x + 1)", 1), 9);
        Assert.Equal(2 / Math.PI, At("sin(x)/x", Math.PI / 2), 9);
        Assert.Equal(24, At("n log2(n)", 8), 9);
        Assert.Equal(24, At("n lg n", 8), 9);
        Assert.Equal(2, At("log n", 100), 9);
        Assert.Equal(1, At("ln(e)", 0), 9);
        Assert.Equal(2, At("|x - 2|", 0), 9);
        Assert.Equal(9, At("x²", 3), 9);
        Assert.Equal(-4, At("-x^2", 2), 9);
        Assert.Equal(512, At("2^3^2", 0), 9);                       // powers are worked from the right
        Assert.Equal(0.5, At("2^-1", 0), 9);
        Assert.Equal(6, At("3x", 2), 9);
        Assert.Equal(6, At("2 × 3", 0), 9);
        Assert.Equal(-1, At("2 − 3", 0), 9);
        Assert.Equal(2 * Math.PI, At("2π", 0), 9);
        Assert.Equal(Math.E, At("e^t", 1), 9);
        Assert.Equal(3, At("sqrt(x) + 1", 4), 9);
        Assert.True(double.IsNaN(At("sqrt(x)", -1)));
        Assert.True(Formula.TryParse("n^2", out var f, out _) && f!.Variable == 'n');

        Assert.Contains("it ends too soon", Problem("x +"));
        Assert.Contains("a bracket is not closed", Problem("(x + 1"));
        Assert.Contains("\"xy\" is not a name it knows", Problem("xy"));
        Assert.Contains("it uses both x and n", Problem("x + n"));
        Assert.Contains("the formula is empty", Problem(" "));
        Assert.Contains("\"$ 3\" could not be read", Problem("2 $ 3"));
    }

    [Fact]
    public void Slopes_and_areas_are_worked_out()
    {
        Formula.TryParse("x^2", out var f, out _);
        Assert.Equal(6, f!.Slope(3), 4);
        Assert.Equal(9, f.Area(0, 3), 6);
        Formula.TryParse("sin(x)", out var wave, out _);
        Assert.Equal(2, wave!.Area(0, Math.PI), 6);
        Assert.Equal(1, wave.Slope(0), 6);
    }

    // ------------------------------------------------------------------ ranges and checks

    [Fact]
    public void Ranges_come_from_what_is_drawn_with_ticks_that_read_well()
    {
        var parabola = new Plot { X = new() { -1, 4 }, Steps = { new PlotStep { Curve = "x^2 - 3x + 2" } } };
        var (x, y, xStep, yStep) = Plots.Ranges(parabola);
        Assert.Equal((-1.0, 4.0), x);
        Assert.Equal((-1.0, 7.0), y);
        Assert.Equal(1, xStep);
        Assert.Equal(1, yStep);
        // A curve that runs off to infinity does not squash the rest.
        var (_, oneOver, _, _) = Plots.Ranges(new Plot { X = new() { -4, 4 }, Steps = { new PlotStep { Curve = "1/x" } } });
        Assert.True(oneOver.Max - oneOver.Min < 100, $"1/x shows {oneOver}");
        var (_, empty, _, _) = Plots.Ranges(new Plot());
        Assert.Equal((-5.0, 5.0), empty);
        Assert.Equal(new[] { 0.5, 1, 1.5, 2 }, Plots.Ticks(0.3, 2.2, 0.5));
        Assert.Equal(2, Plots.Nice(2.4));
        Assert.Equal(5, Plots.Nice(4));
        Assert.Equal(0.1, Plots.Nice(0.12), 9);
        Assert.Equal("−0.5", Plots.Show(-0.5));
        Assert.Equal("2.25", Plots.Show(2.25));
    }

    [Fact]
    public void A_plot_is_checked()
    {
        Assert.Contains("\"x\" is a range, [from, to]", One(new Plot { X = new() { 3, 1 } }));
        Assert.Contains("a number line has no y", One(new Plot { Type = PlotKind.Line, Y = new() { 0, 1 } }));
        Assert.Contains("step 1: one thing at a time", One(new Plot { Steps = { new PlotStep { Curve = "x", Point = new() { 1, 1 } } } }));
        Assert.Contains("step 1: it draws nothing", One(new Plot { Steps = { new PlotStep() } }));
        Assert.Contains("\"jump\" is for a number line", One(new Plot { Steps = { new PlotStep { Jump = new() { 1, 2 } } } }));
        Assert.Contains("\"curve\" is for axes", One(new Plot { Type = PlotKind.Line, Steps = { new PlotStep { Curve = "x" } } }));
        Assert.Contains("it belongs to a curve: draw the curve in an earlier step", One(new Plot { Steps = { new PlotStep { Tangent = 1 } } }));
        Assert.Contains("\"of\" names curve 2, but the curves drawn before it are 1 to 1",
            One(new Plot { Steps = { new PlotStep { Curve = "x" }, new PlotStep { Tangent = 1, Of = 2 } } }));
        Assert.Contains("\"x +\": it ends too soon", One(new Plot { Steps = { new PlotStep { Curve = "x +" } } }));
        Assert.Contains("the point is outside the plot", One(new Plot { Steps = { new PlotStep { Point = new() { 9, 0 } } } }));
        Assert.Contains("\"area\" is [from, to] along x", One(new Plot { Steps = { new PlotStep { Curve = "x" }, new PlotStep { Area = new() { 2, 1 } } } }));
        Assert.Contains("\"interval\" is [from, to] on the line", One(new Plot { Type = PlotKind.Line, Steps = { new PlotStep { Interval = new() { null, null } } } }));
        Assert.Contains("\"open\" is [left, right] for an interval", One(new Plot { Type = PlotKind.Line, Steps = { new PlotStep { Point = new() { 1 }, Open = new() { true, false } } } }));
        Assert.Contains("\"arrow\" is for a segment", One(new Plot { Steps = { new PlotStep { Point = new() { 1, 1 }, Arrow = true } } }));
        Assert.Contains("\"xStep\" is a number above 0", One(new Plot { XStep = 0.01 }));
        Assert.Contains("a plot draws up to 6 curves", One(new Plot { Steps = Enumerable.Range(0, 7).Select(k => new PlotStep { Curve = $"x + {k}" }).ToList() }));
        Assert.Empty(One(new Plot { Type = PlotKind.Line, Steps = { new PlotStep { Point = new() { -2 } }, new PlotStep { Jump = new() { -2, 3 } }, new PlotStep { Interval = new() { 2, null }, Open = new() { true, false } } } }));

        var scene = new VideoComposition { Title = "x", Scenes = { new Scene { Kind = SceneKind.Plot, Seconds = 3 } } };
        Assert.Contains(scene.Validate(), v => v.Contains("a plot scene needs \"plot\""));
        var card = new VideoComposition { Title = "x", Scenes = { new Scene { Kind = SceneKind.Card, Seconds = 3, Plot = new Plot() } } };
        Assert.Contains(card.Validate(), v => v.Contains("\"plot\" belongs to plot scenes"));
    }

    [Fact]
    public void Plots_are_read_from_json()
    {
        const string json = """
            { "type": "line", "x": [-5, 5], "steps": [ { "point": -2 }, { "jump": [-2, 3], "label": "+5" }, { "interval": [2, null], "open": [true, false] } ] }
            """;
        var p = JsonSerializer.Deserialize<Plot>(json, VideoComposition.Json)!;
        Assert.Equal(PlotKind.Line, p.Type);
        Assert.Equal(new[] { -2.0 }, p.Steps[0].Point);
        Assert.Equal(new double?[] { 2, null }, p.Steps[2].Interval);
        Assert.Empty(One(p));
    }

    [Fact]
    public void Curves_cut_off_or_on_top_of_each_other_are_noted()
    {
        VideoComposition Video(Plot p) => new() { Title = "x", Scenes = { new Scene { Kind = SceneKind.Plot, Seconds = 5, Plot = p } } };
        var cut = ContentChecks.PlotNotes(Video(new Plot { X = new() { 0, 20 }, Y = new() { 0, 10 }, Steps = { new PlotStep { Curve = "x" }, new PlotStep { Curve = "x^2" } } }));
        var note = Assert.Single(cut);
        Assert.Contains("curve 2 is on the plot for only 16% of its width", note.Text);
        var twice = ContentChecks.PlotNotes(Video(new Plot { Steps = { new PlotStep { Curve = "2(x + 1)" }, new PlotStep { Curve = "2x + 2" } } }));
        Assert.Contains("curves 1 and 2 lie on top of each other", Assert.Single(twice).Text);
        Assert.Empty(ContentChecks.PlotNotes(Video(new Plot { X = new() { 1, 20 }, Y = new() { 0, 100 }, Steps = { new PlotStep { Curve = "n" }, new PlotStep { Curve = "n log2(n)" }, new PlotStep { Curve = "n^2" } } })));
    }

    // ------------------------------------------------------------------ timing

    [Fact]
    public void Steps_come_with_the_sentences_or_at_their_moments()
    {
        var p = new Plot { Steps = { new PlotStep { Curve = "x^2" }, new PlotStep { Point = new() { 1 } }, new PlotStep { Tangent = 1, At = new Moment { Seconds = 9 } }, new PlotStep { Curve = "x" }, new PlotStep { Area = new() { 0, 1 }, Of = 1 } } };
        var plan = Plots.Plan(p, Array.Empty<TimedWord>(), new[] { 0.0, 2.0, 4.0, 6.0 });
        Assert.Equal(new[] { 2.0, 4.0, 9.0, 10.5, 12.9 }, plan.Items.Select(i => Math.Round(i.Start, 2)));
        Assert.Equal(Plots.CurveSeconds, plan.Items[0].Seconds);
        Assert.Equal(1, plan.Items[1].Curve!.At(1));                                        // the point is on the curve before it
        Assert.Equal(1, plan.Items[3].Colour);                                              // the second curve takes the second colour
        Assert.Equal(0, plan.Items[4].Colour);                                              // the area belongs to the first curve
        Assert.Equal(plan.Items[^1].End, plan.Last);
    }

    // ------------------------------------------------------------------ drawing

    private static List<(string Text, Rect Box)> Drawn(Plot plot, double at)
    {
        var c = new VideoComposition
        {
            Title = "Plots",
            Canvas = { Resolution = "HD", Fps = 15, ProgressBar = false, Captions = false },
            Scenes = { new Scene { Kind = SceneKind.Plot, Seconds = 20, Plot = plot } },
        };
        Assert.Empty(c.Validate());
        var found = new List<(string, Rect)>();
        var thread = new Thread(() =>
        {
            var t = new CompositionTimeline(c);
            using var r = new CompositionRenderer(t, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>()) { KeepDrawing = true, ReuseRepeats = false, GridPictures = false };
            r.Render(at);
            void Walk(Drawing drawing, Matrix m)
            {
                switch (drawing)
                {
                    case DrawingGroup g:
                        var inner = g.Transform is { } x ? x.Value * m : m;
                        foreach (var child in g.Children) Walk(child, inner);
                        break;
                    case GlyphRunDrawing text when text.GlyphRun?.Characters is { } chars:
                        var box = text.Bounds;
                        box.Transform(m);
                        found.Add((new string(chars.ToArray()).Trim(), box));
                        break;
                }
            }
            Walk(r.LastDrawing!, Matrix.Identity);
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        return found;
    }

    [Fact]
    public void Curves_points_tangents_and_areas_are_drawn_with_their_numbers()
    {
        var plot = new Plot
        {
            X = new() { -1, 4 },
            Steps =
            {
                new PlotStep { Curve = "x^2 - 3x + 2", At = new Moment { Seconds = 1 } }, new PlotStep { Point = new() { 1 }, At = new Moment { Seconds = 3 } },
                new PlotStep { Tangent = 3, At = new Moment { Seconds = 4 } }, new PlotStep { Area = new() { 2, 3.5 }, At = new Moment { Seconds = 5 } },
            },
        };
        var shown = Drawn(plot, 15);
        Rect Where(string v) => shown.First(x => x.Text == v).Box;
        Assert.Contains(shown, x => x.Text == "y = x² − 3x + 2");
        Assert.Contains(shown, x => x.Text == "(1, 0)");
        Assert.Contains(shown, x => x.Text == "slope 3");
        Assert.Contains(shown, x => x.Text == "area ≈ 2.25");
        Assert.True(Where("1").X < Where("2").X && Where("2").X < Where("3").X, "x ticks from left to right");
        Assert.True(Where("7").Y < Where("1").Y, "y goes up");
        // Before a step's moment, it is not drawn.
        Assert.DoesNotContain(Drawn(plot, 2), x => x.Text == "(1, 0)");
    }

    [Fact]
    public void Number_lines_show_points_jumps_and_intervals()
    {
        var plot = new Plot
        {
            Type = PlotKind.Line, X = new() { -5, 5 },
            Steps =
            {
                new PlotStep { Point = new() { -2 }, At = new Moment { Seconds = 1 } }, new PlotStep { Jump = new() { -2, 3 }, At = new Moment { Seconds = 2 } },
                new PlotStep { Interval = new() { -1, 4 }, Open = new() { false, true }, At = new Moment { Seconds = 4 } }, new PlotStep { Interval = new() { 2, null }, Open = new() { true, false }, At = new Moment { Seconds = 6 } },
            },
        };
        var shown = Drawn(plot, 15);
        Assert.Contains(shown, x => x.Text == "+5");
        Assert.Contains(shown, x => x.Text == "−1 ≤ x < 4");
        Assert.Contains(shown, x => x.Text == "x > 2");
        var five = shown.First(x => x.Text == "+5").Box;
        var tickTwo = shown.Where(x => x.Text == "−2").Max(x => x.Box.Y);                 // the tick label, under the line
        Assert.True(five.Bottom < tickTwo, "the jump's size is above the line");
    }
}
