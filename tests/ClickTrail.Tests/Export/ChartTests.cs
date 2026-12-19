using System.Windows.Media;
using ClickTrail.Core.Model;
using ClickTrail.Core.Video;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>
/// Chart scenes: their checks, figures from a table, histograms' bins, round axes and short values, the trend line,
/// when the parts come, how they are drawn (building in, stepping back for a callout, light and dark colours, depth
/// and the turning camera), and the notes before rendering.
/// </summary>
public sealed class ChartTests : IDisposable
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

    private static VideoComposition Video(params Scene[] scenes) => new()
    {
        Title = "Charts",
        Canvas = { Resolution = "HD", Fps = 15, ProgressBar = false, Captions = false },
        Scenes = scenes.ToList(),
    };

    private static Scene ChartScene(Chart chart, double seconds = 6, string? narration = null) =>
        new() { Kind = SceneKind.Chart, Title = "Sales", Seconds = seconds, Narration = narration, Chart = chart };

    private static Chart Columns() => new()
    {
        Labels = { "A", "B", "C", "D" },
        Series = { new ChartSeries { Name = "Shop", Values = { 4, 6, 8, 5 } }, new ChartSeries { Name = "Online", Values = { 3, 5, 7, 9 } } },
    };

    private static ChartSeries Spending() => new() { Name = "Spending", Values = { 18000, 9000, 4000, 3500, 6500 } };

    private static Chart Pie(bool depth = false) => new() { Type = ChartKind.Pie, Depth = depth, Labels = { "Rent", "Food", "Travel", "Bills", "Savings" }, Series = { Spending() } };

    /// <summary>Frames of a video at the given times (1280 × 720, BGRA).</summary>
    private static List<byte[]> Frames(VideoComposition c, params double[] times) => Sta(() =>
    {
        var t = new CompositionTimeline(c);
        using var r = new CompositionRenderer(t, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>()) { ReuseRepeats = false, GridPictures = false };
        return times.Select(r.Render).ToList();
    });

    /// <summary>How many pixels are (nearly) the colour <paramref name="hex"/>, in columns from <paramref name="from"/> to <paramref name="to"/>.</summary>
    private static int Count(byte[] f, string hex, int from = 0, int to = 1280, int near = 6, int top = 0, int bottom = 720)
    {
        var c = (Color)ColorConverter.ConvertFromString(hex);
        int n = 0;
        for (int y = top; y < bottom; y++)
            for (int x = from; x < to; x++)
            {
                int i = (y * 1280 + x) * 4;
                if (Math.Abs(f[i] - c.B) <= near && Math.Abs(f[i + 1] - c.G) <= near && Math.Abs(f[i + 2] - c.R) <= near) n++;
            }
        return n;
    }

    // ------------------------------------------------------------------ checks

    [Fact]
    public void A_chart_scene_is_checked_before_rendering()
    {
        string Problems(Scene s) => string.Join("\n", Video(s).Validate());
        Assert.Empty(Video(ChartScene(Columns())).Validate());
        Assert.Contains("a chart scene needs \"chart\"", Problems(new Scene { Kind = SceneKind.Chart, Seconds = 3 }));
        Assert.Contains("\"chart\" belongs to chart scenes", Problems(new Scene { Kind = SceneKind.Card, Title = "x", Chart = Columns() }));
        Assert.Contains("series \"s\" has 2 values for 3 labels",
            Problems(ChartScene(new Chart { Labels = { "a", "b", "c" }, Series = { new ChartSeries { Name = "s", Values = { 1, 2 } } } })));
        var two = Pie();
        two.Series.Add(Spending());
        Assert.Contains("a pie or donut shows one series", Problems(ChartScene(two)));
        var wrong = Columns();
        wrong.Callouts.Add(new ChartCallout { Label = "Z" });
        Assert.Contains("the callout \"Z\" names a label the chart does not have", Problems(ChartScene(wrong)));
        var stackedLine = Columns();
        stackedLine.Type = ChartKind.Line;
        stackedLine.Stacked = true;
        Assert.Contains("\"stacked\" is for column, bar and area charts", Problems(ChartScene(stackedLine)));
        var many = new Chart { Labels = { "a" } };
        for (int k = 0; k < 9; k++) many.Series.Add(new ChartSeries { Name = $"s{k}", Values = { k } });
        Assert.Contains("up to 8 series", Problems(ChartScene(many)));
        var trend = Columns();
        trend.Trend = true;
        Assert.Contains("\"trend\" is for scatter and line charts", Problems(ChartScene(trend)));
        var dots = new Chart { Type = ChartKind.Scatter, Series = { new ChartSeries { Name = "p", Points = new() { new() { 1, 2 }, new() { 3 } } } } };
        Assert.Contains("each point is [x, y] or [x, y, z]", Problems(ChartScene(dots)));
        var far = new Chart { Type = ChartKind.Scatter, Series = { new ChartSeries { Name = "p", Points = new() { new() { 1, 2 } } } }, Callouts = { new ChartCallout { Point = 2 } } };
        Assert.Contains("a scatter callout needs \"point\": 1 to 1", Problems(ChartScene(far)));
        var nothing = new Chart { Type = ChartKind.Donut, Labels = { "a", "b", "c" }, Series = { new ChartSeries { Name = "s", Values = { 0, 0, null } } } };
        Assert.Contains("a pie's slices add up to nothing", Problems(ChartScene(nothing)));
    }

    // ------------------------------------------------------------------ figures

    [Fact]
    public void Figures_come_from_a_table_with_quoted_labels_and_gaps()
    {
        var csv = Path.Combine(_dir.Path, "sales.csv");
        File.WriteAllText(csv, "Year,Shop,\"Online, app\"\r\n2021,42,18\r\n\"20\"\"22\",45,\r\n\n2023,47.5,39\n");
        var chart = new Chart { Table = csv };
        Assert.Empty(Charts.Problems(chart, "Scene 1"));
        var f = Charts.Figures(chart);
        Assert.Equal(new[] { "2021", "20\"22", "2023" }, f.Labels);
        Assert.Equal(new[] { "Shop", "Online, app" }, f.Series.Select(s => s.Name));
        Assert.Equal(new double?[] { 42, 45, 47.5 }, f.Series[0].Values);
        Assert.Equal(new double?[] { 18, null, 39 }, f.Series[1].Values);

        // A cell that is not a number is named by its row and column; a missing table, and figures given twice, are found.
        var bad = Path.Combine(_dir.Path, "bad.csv");
        File.WriteAllText(bad, "Year,Shop\n2021,\"4,2\"\n");
        Assert.Contains("row 2, column 2: \"4,2\" is not a number", string.Join("\n", Charts.Problems(new Chart { Table = bad }, "Scene 1")));
        Assert.Contains("was not found", string.Join("\n", Charts.Problems(new Chart { Table = Path.Combine(_dir.Path, "none.csv") }, "Scene 1")));
        Assert.Contains("not both", string.Join("\n", Charts.Problems(new Chart { Table = csv, Labels = { "x" } }, "Scene 1")));

        // A scatter's table: x in the first column, a series of y in each other column; empty cells are left out.
        var xy = Path.Combine(_dir.Path, "flats.csv");
        File.WriteAllText(xy, "Size,City,Town\n450,38,22\n520,41,\n");
        var s = Charts.Figures(new Chart { Type = ChartKind.Scatter, Table = xy });
        Assert.Equal(new[] { (450.0, 38.0, 0.0), (520.0, 41.0, 0.0) }, s.Series[0].Points);
        Assert.Single(s.Series[1].Points);
    }

    [Fact]
    public void Figures_read_again_when_the_table_moves()
    {
        // Checked before its path was made whole, a table is not found; once the path is whole its figures are read.
        var csv = Path.Combine(_dir.Path, "sales.csv");
        File.WriteAllText(csv, "Year,Shop\n2021,42\n2022,45\n");
        var chart = new Chart { Table = "sales.csv" };
        Assert.Empty(Charts.Figures(chart).Series);
        chart.Table = csv;
        Assert.Equal(new double?[] { 42, 45 }, Charts.Figures(chart).Series[0].Values);
    }

    [Fact]
    public void A_histogram_counts_values_into_round_bins()
    {
        Chart Of(int count, int? bins = null) => new()
        {
            Type = ChartKind.Histogram, Bins = bins,
            Series = { new ChartSeries { Name = "n", Values = Enumerable.Range(0, count).Select(v => (double?)v).ToList() } },
        };
        // 100 values: Sturges' rule asks for 8 bins, made 5 of a round width of 20.
        var f = Charts.Figures(Of(100));
        Assert.Equal(new[] { "0–20", "20–40", "40–60", "60–80", "80–100" }, f.Labels);
        Assert.All(f.Series[0].Values, v => Assert.Equal(20, v));
        var four = Charts.Figures(Of(100, 4));
        Assert.Equal(new[] { "0–25", "25–50", "50–75", "75–100" }, four.Labels);
        Assert.All(four.Series[0].Values, v => Assert.Equal(25, v));
        // The largest value, on the last bin's end, is counted in that bin rather than one of its own.
        var edge = Charts.Figures(Of(101));
        Assert.Equal(5, edge.Labels.Count);
        Assert.Equal(21, edge.Series[0].Values[^1]);
        Assert.Equal(101, edge.Series[0].Values.Sum());
    }

    [Fact]
    public void Axes_are_round_and_values_are_written_short()
    {
        Assert.Equal((0.0, 80.0, 20.0), Charts.Axis(0, 63, zero: true));
        Assert.Equal((5000.0, 35000.0, 5000.0), Charts.Axis(9800, 31000, zero: false));
        Assert.Equal((0.0, 1000.0, 200.0), Charts.Axis(260, 880, zero: true));
        Assert.Equal(0.5, Charts.Nice(0.3), 9);
        Assert.Equal(2.5, Charts.Nice(2.2), 9);
        Assert.Equal(10, Charts.Nice(7), 9);
        Assert.Equal("31K", Charts.Format(31000, new Chart(), compact: true));
        Assert.Equal("12.5K", Charts.Format(12500, new Chart(), compact: true));
        Assert.Equal("150K", Charts.Format(150000, new Chart(), compact: true));
        Assert.Equal("2.5B", Charts.Format(2.5e9, new Chart(), compact: true));
        Assert.Equal("1,234.5", Charts.Format(1234.5, new Chart()));
        Assert.Equal("₹1,234.50", Charts.Format(1234.5, new Chart { Prefix = "₹", Decimals = 2 }));
        Assert.Equal("-₹5", Charts.Format(-5, new Chart { Prefix = "₹" }));
        Assert.Equal("880 ms", Charts.Format(880, new Chart { Suffix = " ms" }));
    }

    [Fact]
    public void The_trend_line_is_the_line_of_best_fit()
    {
        var (slope, intercept) = Charts.Fit(new[] { (0.0, 1.0), (1.0, 3.0), (2.0, 5.0) })!.Value;
        Assert.Equal(2, slope, 9);
        Assert.Equal(1, intercept, 9);
        Assert.Null(Charts.Fit(new[] { (1.0, 1.0), (1.0, 3.0) }));
        Assert.Null(Charts.Fit(new[] { (1.0, 1.0) }));
    }

    // ------------------------------------------------------------------ timing

    [Fact]
    public void A_chart_builds_part_by_part_then_calls_out_with_its_sentences()
    {
        const string said = "Here is where the money goes. Rent is the largest part. Food comes next.";
        var plain = Pie();
        plain.Callouts.Add(new ChartCallout { Label = "Rent" });
        plain.Callouts.Add(new ChartCallout { Label = "Food" });
        var t = new CompositionTimeline(Video(ChartScene(plain, seconds: 2, narration: said)));
        var times = t.Lesson(0)!.Chart!;
        Assert.True(times.BuildStart >= 0.3);
        Assert.Equal(2, times.Callouts.Count);
        Assert.True(times.Callouts[0].Start > times.BuildStart);
        Assert.True(times.Callouts[1].Start >= times.Callouts[0].Start + 0.6);
        Assert.Equal(times.Callouts[1].Start, times.Callouts[0].End);
        Assert.True(double.IsPositiveInfinity(times.Callouts[1].End));
        // The scene lasts until all has come, though it asked for 2 seconds.
        Assert.True(t.Lengths[0] >= Charts.Last(times) + 1.2);

        // Callout N comes with sentence N + 1: the same moments as naming the sentences' first words.
        var named = Pie();
        named.Callouts.Add(new ChartCallout { Label = "Rent", At = new Moment { Word = "Rent" } });
        named.Callouts.Add(new ChartCallout { Label = "Food", At = new Moment { Word = "Food" } });
        var byWords = new CompositionTimeline(Video(ChartScene(named, seconds: 2, narration: said))).Lesson(0)!.Chart!;
        Assert.Equal(byWords.Callouts[0].Start, times.Callouts[0].Start, 3);
        Assert.Equal(byWords.Callouts[1].Start, times.Callouts[1].Start, 3);

        // The parts grow one after another: the last starts as the first has grown in, and is in by the build's end.
        Assert.Equal(0, times.Grown(4, 5, times.BuildStart));
        Assert.Equal(1, times.Grown(0, 5, times.BuildStart + ChartTimes.PartSeconds), 3);
        Assert.Equal(1, times.Grown(4, 5, times.BuildEnd), 3);
    }

    [Fact]
    public void A_chart_that_builds_keeps_the_opening_alive()
    {
        var t = new CompositionTimeline(Video(ChartScene(Columns(), seconds: 12)));
        Assert.DoesNotContain(ContentChecks.Opening(t), n => n.Text.StartsWith("Nothing new shows", StringComparison.Ordinal));
    }

    // ------------------------------------------------------------------ drawing

    [Fact]
    public void Columns_rise_in_turn_in_their_series_colours()
    {
        var c = Video(ChartScene(Columns()));
        var times = new CompositionTimeline(c).Lesson(0)!.Chart!;
        var f = Frames(c, times.BuildStart + 0.01, (times.BuildStart + times.BuildEnd) / 2, times.BuildEnd + 0.3);
        int Blue(byte[] x) => Count(x, "#338CED");
        int Orange(byte[] x) => Count(x, "#E76624");
        Assert.True(Blue(f[0]) < 600, $"before: only the legend's square {Blue(f[0])}");
        Assert.True(Blue(f[1]) > Blue(f[0]) + 500, $"half built {Blue(f[1])}");
        Assert.True(Blue(f[2]) > Blue(f[1]) + 1000, $"built {Blue(f[2])}");
        Assert.True(Orange(f[2]) > 2000, $"the second series {Orange(f[2])}");
    }

    [Fact]
    public void A_callout_steps_the_other_bars_back()
    {
        var chart = Columns();
        chart.Callouts.Add(new ChartCallout { Label = "D", Series = "Online", At = new Moment { Seconds = 3 } });
        var f = Frames(Video(ChartScene(chart)), 2.9, 3.6);
        int Blue(byte[] x) => Count(x, "#338CED");
        int Orange(byte[] x) => Count(x, "#E76624");
        Assert.True(Blue(f[1]) * 5 < Blue(f[0]), $"the other series steps back {Blue(f[0])} → {Blue(f[1])}");
        Assert.True(Orange(f[1]) > 1000 && Orange(f[1]) < Orange(f[0]) * 0.6, $"only the bar called out keeps its colour {Orange(f[0])} → {Orange(f[1])}");
    }

    [Fact]
    public void On_a_light_background_the_colours_are_stepped_for_it()
    {
        var c = Video(ChartScene(Columns()));
        c.Canvas.Background = "#FFFFFF";
        var f = Frames(c, 4)[0];
        Assert.True(Count(f, "#257DE0") > 1000, $"the light step of blue {Count(f, "#257DE0")}");
        Assert.True(Count(f, "#338CED") < 50, $"not the dark step {Count(f, "#338CED")}");
    }

    [Fact]
    public void A_pie_shows_every_slice_and_in_depth_its_edge()
    {
        var flat = Frames(Video(ChartScene(Pie())), 4)[0];
        foreach (var hex in Charts.Palette.Take(5))
            Assert.True(Count(flat, hex) > 300, $"slice {hex}: {Count(flat, hex)}");
        var deep = Frames(Video(ChartScene(Pie(depth: true))), 4)[0];
        // The edge facing the viewer, in a darker shade of its slice.
        Assert.True(Count(deep, "#215B9A", near: 3) + Count(deep, "#964217", near: 3) > 200,
            $"the pie's edge {Count(deep, "#215B9A", near: 3)} {Count(deep, "#964217", near: 3)}");
    }

    [Fact]
    public void A_chart_in_depth_turns_unless_asked_not_to()
    {
        static bool Same(byte[] a, byte[] b) => a.AsSpan().SequenceEqual(b);
        var turning = Columns();
        turning.Depth = true;
        var f = Frames(Video(ChartScene(turning, seconds: 8)), 3, 6);
        Assert.False(Same(f[0], f[1]), "the camera moves round the chart");
        var still = Columns();
        still.Depth = true;
        still.Turn = false;
        var g = Frames(Video(ChartScene(still, seconds: 8)), 3, 6);
        Assert.True(Same(g[0], g[1]), "turn: false keeps the camera still");
    }

    [Fact]
    public void A_line_draws_itself_from_left_to_right()
    {
        var chart = new Chart
        {
            Type = ChartKind.Line, Labels = { "1", "2", "3", "4", "5", "6", "7", "8" },
            Series = { new ChartSeries { Name = "Users", Values = { 10, 12, 15, 14, 18, 21, 22, 26 } } },
        };
        var c = Video(ChartScene(chart));
        var times = new CompositionTimeline(c).Lesson(0)!.Chart!;
        var f = Frames(c, (times.BuildStart + times.BuildEnd) / 2, times.BuildEnd + 0.3);
        Assert.True(Count(f[0], "#338CED", 0, 640) > 100, "the left half is drawn");
        Assert.Equal(0, Count(f[0], "#338CED", 1000, 1280));
        Assert.True(Count(f[1], "#338CED", 1000, 1280) > 50, "then the right");
    }

    [Fact]
    public void Bars_cut_short_by_min_stay_inside_the_plot()
    {
        // From 3 the bars would start below the axis, over the labels: they are cut at the axis.
        var chart = Columns();
        chart.Min = 3;
        var f = Frames(Video(ChartScene(chart)), 4)[0];
        Assert.Equal(0, Count(f, "#338CED", top: 650) + Count(f, "#E76624", top: 650));
        Assert.True(Count(f, "#338CED", bottom: 650) > 1000, "the bars above the axis");
    }

    // ------------------------------------------------------------------ notes

    [Fact]
    public void Charts_that_read_badly_are_noted_before_rendering()
    {
        string Notes(Chart chart) => string.Join("\n", ContentChecks.ChartNotes(Video(ChartScene(chart))).Select(n => n.Text));
        Assert.Equal("", Notes(Columns()));
        var slices = new Chart { Type = ChartKind.Pie, Series = { new ChartSeries { Name = "s" } } };
        for (int k = 0; k < 8; k++) { slices.Labels.Add($"p{k}"); slices.Series[0].Values.Add(k + 1); }
        Assert.Contains("a pie of 8 slices is hard to read", Notes(slices));
        Assert.Contains("a pie of 2 slices says one number", Notes(new Chart { Type = ChartKind.Pie, Labels = { "Yes", "No" }, Series = { new ChartSeries { Name = "s", Values = { 62, 38 } } } }));
        var raised = Columns();
        raised.Min = 2;
        Assert.Contains("starts at 2, not zero", Notes(raised));
        var alike = Columns();
        alike.Series[0].Color = "#338CED";
        alike.Series[1].Color = "#3A8FEF";
        Assert.Contains("look alike", Notes(alike));
        var crowded = new Chart { Series = { new ChartSeries { Name = "s" } } };
        for (int k = 0; k < 12; k++) { crowded.Labels.Add($"A long product name {k}"); crowded.Series[0].Values.Add(k); }
        Assert.Contains("do not fit side by side", Notes(crowded));
        var deep = Columns();
        deep.Depth = true;
        Assert.Contains("harder to compare by eye", Notes(deep));
    }
}
