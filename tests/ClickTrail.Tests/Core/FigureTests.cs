using ClickTrail.Core.Video;
using Xunit;

namespace ClickTrail.Tests.Core;

/// <summary>Figures on a sheet: how they come in, move, change and leave, the ways of links, and what is said about a bad layout.</summary>
public sealed class FigureTests
{
    private static FigureSheet Sheet() => new(1000, 600);

    [Fact]
    public void A_figure_comes_in_moves_changes_and_leaves_at_its_times()
    {
        var f = Sheet().Box(100, 100, 80, 40, "one").Show(1, "fade", 0.4).Move(2, x: 300, seconds: 1).Say(3, "two").Paint(3, fill: "good").Hide(5);
        Assert.False(f.At(0.9).Seen);
        Assert.InRange(f.At(1.1).Opacity, 0.05, 0.99);
        Assert.Equal((1, 100, 100), (f.At(1.6).Opacity, f.At(1.6).X, f.At(1.6).Y));
        Assert.InRange(f.At(2.5).X, 150, 250);
        Assert.Equal(300, f.At(3).X);
        Assert.Equal(("one", "two"), (f.At(3.1).Text.From, f.At(3.1).Text.To));
        Assert.Equal(("two", "two", "good"), (f.At(4).Text.From, f.At(4).Text.To, f.At(4).Fill.To));
        Assert.False(f.At(5.4).Seen);
        Assert.Equal((300, "two"), (f.LastX, f.LastText));
    }

    [Fact]
    public void A_figure_seen_faintly_comes_in_as_faint_as_it_was_made()
    {
        var f = Sheet().Box(0, 0, 10, 10);
        f.Opacity = 0.24;
        f.Show(1, "fade", 0.3);
        Assert.Equal(0, f.At(0.5).Opacity);
        Assert.Equal(0.24, f.At(2).Opacity, 3);
    }

    [Fact]
    public void A_change_that_starts_before_the_last_is_done_carries_on_without_a_jump()
    {
        var f = Sheet().Box(0, 0, 10, 10).Move(0, x: 100, seconds: 1, ease: Ease.Line).Move(0.5, x: 0, seconds: 1, ease: Ease.Line);
        double before = f.At(0.499).X, after = f.At(0.501).X;
        Assert.InRange(Math.Abs(before - after), 0, 1);
        Assert.Equal(0, f.At(2).X, 6);
    }

    [Fact]
    public void What_stands_on_a_figure_goes_with_it_grows_with_it_and_is_seen_only_with_it()
    {
        var sheet = Sheet();
        var card = sheet.Box(200, 200, 200, 100).Show(1).Move(2, x: 400, y: 300, seconds: 0.5).Grow(3, 2, 0.5);
        var dot = sheet.Box(250, 220, 10, 10).On(card);
        Assert.False(dot.At(0.5).Seen);
        Assert.Equal((250, 220), (dot.At(1.9).X, dot.At(1.9).Y));
        Assert.Equal((450, 320), (dot.At(2.6).X, dot.At(2.6).Y));
        Assert.Equal((500, 340, 2), (dot.At(4).X, dot.At(4).Y, dot.At(4).Scale));
        Assert.Throws<InvalidOperationException>(() => card.On(dot));
    }

    [Fact]
    public void A_link_goes_from_edge_to_edge_and_follows_what_it_joins()
    {
        var sheet = Sheet();
        var a = sheet.Box(100, 100, 100, 60);
        var b = sheet.Box(500, 100, 100, 60).Move(1, y: 400, seconds: 0.5);
        var link = sheet.Link(a, b);
        var way = link.Points(0);
        Assert.Equal((154, 100), (way[0].X, way[0].Y));
        Assert.Equal((446, 100), (way[^1].X, way[^1].Y));
        Assert.True(link.Points(2)[^1].Y > 330);
        var elbow = sheet.Link(a, b, "elbow").Points(2);
        Assert.All(elbow.Zip(elbow.Skip(1)), p => Assert.True(Math.Abs(p.First.X - p.Second.X) < 0.01 || Math.Abs(p.First.Y - p.Second.Y) < 0.01));
        Assert.True(sheet.Link(a, a).Points(0).Min(p => p.Y) < 60);   // a loop over it
    }

    [Fact]
    public void A_message_travels_along_a_link_and_a_label_stays_on_it()
    {
        var sheet = Sheet();
        var a = sheet.Box(100, 100, 100, 60);
        var b = sheet.Box(500, 100, 100, 60);
        var link = sheet.Link(a, b);
        var label = sheet.On(link, "GET /", up: 20);
        var dot = sheet.Box(0, 0, 14, 14).Ride(link, 1, 1).Ride(link, 3, 1, back: true);
        Assert.Equal((300, 80), (label.At(0).X, label.At(0).Y));
        Assert.Equal(154, dot.At(0.5).X, 3);
        Assert.Equal(446, dot.At(2.5).X, 3);
        Assert.InRange(dot.At(3.5).X, 250, 350);
        Assert.Equal(154, dot.At(4.5).X, 3);
        Assert.Throws<InvalidOperationException>(() => dot.Ride(a, 0, 1));
    }

    [Fact]
    public void A_table_a_window_of_code_and_a_line_of_commands_are_laid_out_in_order()
    {
        var sheet = new FigureSheet(1600, 800);
        var table = sheet.Table(100, 50, 600, new[] { "Id", "Name" }, new[] { new[] { "1", "Asha" }, new[] { "2", "Ravi" } }, widths: new[] { 1.0, 3 });
        Assert.Equal(new[] { 150.0, 450 }, table.Columns.Select(c => c.Width));
        Assert.True(table.Rows[0].Y < table.Rows[1].Y);
        table.Rows[1].Move(1, y: table.Y(0), seconds: 0.5);
        Assert.Equal(table.Y(0), table.Cells[1][1].At(2).Y, 3);
        var code = sheet.CodeWindow(800, 50, 700, 300, new[] { "int a = 1;", "a++;" }, "csharp", "Program.cs");
        Assert.Equal(new[] { "line 1", "line 2" }, code.Lines.Select(l => l.Name));
        Assert.True(code.Size <= 26 && code.X(10) < 1500);
        var line = sheet.Commands(100, 700, 900);
        double done = line.Type(1, "git status");
        Assert.InRange(done, 1.4, 3);
        Assert.Equal("git status".Length - 1, line.Keys.Count);
        Assert.Contains(line.OtherKeys, k => k.Kind == KeyKind.Enter);
        double next = line.Type(done + 1, "git log");
        Assert.False(sheet.Figures.Single(f => f.Name == "command git status").At(next).Seen);
    }

    [Fact]
    public void Bad_layouts_are_told_small_words_words_over_words_and_words_outside()
    {
        var fine = Sheet();
        fine.Box(200, 100, 200, 60, "Order");
        fine.Box(600, 100, 200, 60, "Payment");
        Assert.Empty(FigureChecks.Of(new FigurePlan(fine)));

        var small = Sheet();
        small.Box(200, 100, 90, 30, "A long name that cannot fit in here");
        Assert.Contains("very small", Assert.Single(FigureChecks.Of(new FigurePlan(small))));

        var over = Sheet();
        over.Label(300, 100, 300, "One label", 30);
        over.Label(330, 104, 300, "Another one", 30).Show(1);
        Assert.Contains("lie over each other", Assert.Single(FigureChecks.Of(new FigurePlan(over))));

        var under = Sheet();
        under.Box(300, 100, 200, 60, "Hidden");
        under.Box(330, 110, 200, 60, "");
        Assert.Contains("behind another box", Assert.Single(FigureChecks.Of(new FigurePlan(under))));

        var outside = Sheet();
        outside.Label(960, 100, 400, "This one runs off to the right", 30, align: "left");
        Assert.Contains("runs off", Assert.Single(FigureChecks.Of(new FigurePlan(outside))));

        // While one leaves and the other comes there is no fault, only what is there when all is at rest.
        var turn = Sheet();
        turn.Label(300, 100, 300, "First", 30).Hide(1);
        turn.Label(300, 100, 300, "Then", 30).Show(1.1);
        Assert.Empty(FigureChecks.Of(new FigurePlan(turn)));
    }

    [Fact]
    public void Every_colour_name_can_be_read_on_a_light_and_a_dark_page()
    {
        foreach (var inks in new[] { new FigureInks("#0F172A", "#F5C23D", false), new FigureInks("#FFFFFF", "#F5C23D", true) })
        {
            Assert.True(FigureInks.Contrast(inks.Hex("ink"), inks.Hex("back")) > 10);
            Assert.True(FigureInks.Contrast(inks.Hex("soft"), inks.Hex("back")) > 4.5);
            foreach (var name in new[] { "accent", "good", "bad", "warn", "info", "teal", "violet", "pink", "orange" })
            {
                Assert.True(FigureInks.Contrast(inks.Hex(name), inks.Hex("back")) >= 3, $"{name} on {inks.Back}");
                Assert.True(FigureInks.Contrast(inks.Hex("ink"), inks.Hex(name + "-soft")) > 4.5, $"ink on {name}-soft on {inks.Back}");
                Assert.True(FigureInks.Contrast(inks.Hex("on-" + name), inks.Hex(name)) > 4, $"on-{name} on {inks.Back}");
            }
        }
        Assert.True(FigureInks.Has("good-soft") && FigureInks.Has("#12AB9C") && FigureInks.Has("none") && !FigureInks.Has("sparkly"));
    }
}
