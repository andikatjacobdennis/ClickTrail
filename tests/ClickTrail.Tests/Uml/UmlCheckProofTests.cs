using ClickTrail.Core.Video;
using Xunit;

namespace ClickTrail.Tests.Uml;

/// <summary>
/// The checks are themselves checked: a correct drawing passes, and each fault put in on purpose (a triangle turned
/// round, a hollow diamond filled, multiplicities swapped, a guard moved to its sibling branch, a dash taken away, a line
/// pulled off its box, a line drawn on top of another, a small step in a line) is caught, for the reason it was put in.
/// </summary>
public sealed class UmlCheckProofTests
{
    private static readonly Lazy<DrawnDiagram> Classes = new(() => UmlHarness.Draw(UmlHarness.Scene(
        "abstract Payment", "CardPayment --|> Payment", "CashPayment --|> Payment",
        "interface Notifier", "EmailSender ..|> Notifier", "Reminder ..> Notifier",
        "Order *-- OrderLine", "Playlist o-- Track", "Library \"1\" -> \"0..*\" Book: holds")));

    private static readonly Lazy<DrawnDiagram> Flow = new(() => UmlHarness.Draw(UmlHarness.Scene(DiagramType.Flow,
        "start -> Paid?", "Paid? -> Ship: yes", "Paid? -> Ask again: no", "Ship -> end", "Ask again -> end")));

    private static DiagramRecord With(DiagramRecord r, Func<RecordedMarker, RecordedMarker>? marker = null, Func<RecordedLine, RecordedLine>? line = null,
        Func<RecordedLabel, RecordedLabel>? label = null)
    {
        var copy = new DiagramRecord();
        copy.Shapes.AddRange(r.Shapes);
        copy.Lines.AddRange(r.Lines.Select(line ?? (l => l)));
        copy.Markers.AddRange(r.Markers.Select(marker ?? (m => m)));
        copy.Labels.AddRange(r.Labels.Select(label ?? (t => t)));
        return copy;
    }

    private static int EdgeOf(DrawnDiagram d, string from, string to) => d.Edges.FindIndex(e => e.From == from && e.To == to);

    [Fact]
    public void A_correct_class_diagram_passes_every_rule_and_its_pixels_agree()
    {
        var d = Classes.Value;
        Assert.Empty(UmlRules.Check(d));
        Assert.Empty(UmlPixels.Check(d));
        Assert.Equal(2, d.Record.Markers.Count(m => m.Kind == MarkerKind.HollowTriangle && m.Owner == "Payment"));
        Assert.Single(d.Record.Markers, m => m.Kind == MarkerKind.FilledDiamond && m.Owner == "Order");
        Assert.Single(d.Record.Markers, m => m.Kind == MarkerKind.HollowDiamond && m.Owner == "Playlist");
    }

    [Fact]
    public void A_triangle_turned_round_is_caught()
    {
        var d = Classes.Value;
        int k = EdgeOf(d, "CardPayment", "Payment");
        var line = d.Record.Lines.Single(l => l.Edge == k);
        var bad = With(d.Record, marker: m => m.Edge == k
            ? m with { Owner = "CardPayment", AtTarget = false, Tip = line.Points[0], Toward = (-m.Toward.X, -m.Toward.Y) }
            : m);
        Assert.Contains(UmlRules.Check(d.Nodes, d.Edges, bad), p => p.StartsWith("marker-end") && p.Contains("CardPayment"));
    }

    [Fact]
    public void A_hollow_diamond_filled_is_caught_in_the_record_and_in_the_pixels()
    {
        var d = Classes.Value;
        var bad = With(d.Record, marker: m => m.Kind == MarkerKind.HollowDiamond ? m with { Kind = MarkerKind.FilledDiamond } : m);
        Assert.Contains(UmlRules.Check(d.Nodes, d.Edges, bad), p => p.StartsWith("marker-kind") && p.Contains("Playlist"));
        // The record now says filled, but the picture shows it hollow.
        Assert.Contains(UmlPixels.Check(d with { Record = bad }), p => p.StartsWith("marker-fill"));
    }

    [Fact]
    public void Multiplicities_swapped_are_caught()
    {
        var d = Classes.Value;
        int k = EdgeOf(d, "Library", "Book");
        var ends = d.Record.Labels.Where(l => l.Edge == k && l.Role == LabelRole.Multiplicity).ToList();
        Assert.Equal(2, ends.Count);
        var (one, many) = (ends.Single(l => l.Text == "1"), ends.Single(l => l.Text == "0..*"));
        Assert.False(one.AtTarget);
        var bad = With(d.Record, label: l => l == one ? l with { X = many.X, Y = many.Y } : l == many ? l with { X = one.X, Y = one.Y } : l);
        Assert.Contains(UmlRules.Check(d.Nodes, d.Edges, bad), p => p.StartsWith("multiplicity-end"));
    }

    [Fact]
    public void A_dash_taken_away_is_caught_in_the_record_and_in_the_pixels()
    {
        var d = Classes.Value;
        int k = EdgeOf(d, "EmailSender", "Notifier");
        var bad = With(d.Record, line: l => l.Edge == k ? l with { Dashed = false } : l);
        Assert.Contains(UmlRules.Check(d.Nodes, d.Edges, bad), p => p.StartsWith("line-dash") && p.Contains("EmailSender"));
        Assert.Contains(UmlPixels.Check(d with { Record = bad }), p => p.StartsWith("line-pattern") && p.Contains("EmailSender"));
    }

    [Fact]
    public void A_mark_left_out_or_a_line_pulled_off_its_box_is_caught()
    {
        var d = Classes.Value;
        int k = EdgeOf(d, "Reminder", "Notifier");
        var noArrow = new DiagramRecord();
        noArrow.Shapes.AddRange(d.Record.Shapes);
        noArrow.Lines.AddRange(d.Record.Lines);
        noArrow.Markers.AddRange(d.Record.Markers.Where(m => m.Edge != k));
        noArrow.Labels.AddRange(d.Record.Labels);
        Assert.Contains(UmlRules.Check(d.Nodes, d.Edges, noArrow), p => p.StartsWith("marker-count") && p.Contains("Reminder"));
        var off = With(d.Record, line: l => l.Edge == k ? l with { Points = l.Points.Take(l.Points.Count - 1).Append((l.Points[^1].X + 25, l.Points[^1].Y - 25)).ToList() } : l);
        Assert.Contains(UmlRules.Check(d.Nodes, d.Edges, off), p => p.StartsWith("line-end"));
    }

    [Fact]
    public void A_guard_moved_to_its_sibling_branch_is_caught()
    {
        var d = Flow.Value;
        Assert.Empty(UmlRules.Check(d));
        var yes = d.Record.Labels.Single(l => l.Text == "[yes]");
        var no = d.Record.Labels.Single(l => l.Text == "[no]");
        var noLine = d.Record.Lines.Single(l => l.Edge == no.Edge);
        // Onto the middle of the other branch's longest piece.
        var (a, b) = noLine.Points.Zip(noLine.Points.Skip(1)).MaxBy(s => UmlRules.Distance(s.First, s.Second));
        var bad = With(d.Record, label: l => l == yes ? l with { X = (a.X + b.X) / 2 - l.W / 2, Y = (a.Y + b.Y) / 2 - l.H / 2 } : l == no ? l with { X = -500, Y = -500 } : l);
        Assert.Contains(UmlRules.Check(d.Nodes, d.Edges, bad, activity: true), p => p.StartsWith("guard-branch") && p.Contains("[yes]"));
    }

    [Fact]
    public void Two_lines_drawn_on_top_of_each_other_are_caught()
    {
        var d = Flow.Value;
        var first = d.Record.Lines.Single(l => l.From == "[start]");
        var other = d.Record.Lines.Single(l => l.From == "Ship");
        // The other line drawn back along the first, the opposite way; then along it the same way (they share no box).
        var back = With(d.Record, line: l => l == other ? l with { Points = Enumerable.Reverse(first.Points).ToList() } : l);
        Assert.Contains(UmlRules.Check(d.Nodes, d.Edges, back), p => p.StartsWith("line-along") && p.Contains("opposite ways"));
        var along = With(d.Record, line: l => l == other ? l with { Points = first.Points.ToList() } : l);
        Assert.Contains(UmlRules.Check(d.Nodes, d.Edges, along), p => p.StartsWith("line-along") && p.Contains("on top of each other"));
    }

    [Fact]
    public void A_small_step_in_a_line_is_caught()
    {
        var d = Flow.Value;
        var line = d.Record.Lines.Single(l => l.From == "[start]");
        var (a, b) = (line.Points[0], line.Points[^1]);
        Assert.True(Math.Abs(a.X - b.X) < 0.5, "the line from the start runs straight down");
        // Down half way, three pixels aside, and on down.
        double middle = (a.Y + b.Y) / 2;
        var stepped = With(d.Record, line: l => l == line ? l with { Points = [a, (a.X, middle), (a.X + 3, middle), (a.X + 3, b.Y)] } : l);
        Assert.Contains(UmlRules.Check(d.Nodes, d.Edges, stepped), p => p.StartsWith("line-step") && p.Contains("[start]"));
    }

    [Fact]
    public void A_guard_moved_to_the_head_of_its_own_line_is_caught()
    {
        var d = Flow.Value;
        var yes = d.Record.Labels.Single(l => l.Text == "[yes]");
        var line = d.Record.Lines.Single(l => l.Edge == yes.Edge);
        Assert.True(UmlRules.Along(line, (yes.X + yes.W / 2, yes.Y + yes.H / 2)) <= 0.5);
        // Beside the last run, just before the arrowhead.
        var (a, b) = (line.Points[^2], line.Points[^1]);
        var near = (X: a.X + (b.X - a.X) * 0.8, Y: a.Y + (b.Y - a.Y) * 0.8);
        var bad = With(d.Record, label: l => l == yes ? l with { X = near.X - l.W / 2, Y = near.Y - l.H / 2 } : l);
        Assert.Contains(UmlRules.Check(d.Nodes, d.Edges, bad, activity: true), p => p.StartsWith("guard-tail") && p.Contains("[yes]"));
    }
}
