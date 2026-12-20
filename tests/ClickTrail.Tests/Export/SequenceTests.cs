using System.Windows;
using ClickTrail.Core.Video;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>Sequence diagrams: written as lines, read into participants, messages, frames and busy bars, timed to the words and drawn in turn.</summary>
public sealed class SequenceTests
{
    private static readonly string[] Shop =
    {
        "actor User", "participant Shop as \"Web shop\"", "participant Bank",
        "User -> Shop: order(items)", "Shop -> Shop: check()", "Shop -> Bank: charge(total)",
        "loop each item", "Shop -> Stock: reserve(item)", "Stock --> Shop: ok", "end",
        "alt paid", "Bank --> Shop: approved", "Shop --> User: receipt", "else declined", "Bank --> Shop: declined", "Shop --> User: error", "end",
        "note over Shop, Bank: charged once", "note left of User: waits", "Shop ->> Stock: save(order)",
    };

    [Fact]
    public void Lines_become_participants_messages_and_frames()
    {
        var plan = Sequences.Parse(Shop);
        Assert.Empty(plan.Problems);
        // Declared ones first, in their order, then the others as they are first named.
        Assert.Equal(new[] { "User", "Shop", "Bank", "Stock" }, plan.Participants.Select(p => p.Id));
        Assert.Equal("Web shop", plan.Participants[1].Title);
        Assert.Equal(new[] { true, false, false, false }, plan.Participants.Select(p => p.Actor));

        var kinds = plan.Rows.Select(r => r.Kind).ToList();
        Assert.Equal(new[]
        {
            SequenceRowKind.Call, SequenceRowKind.Call, SequenceRowKind.Call,
            SequenceRowKind.Open, SequenceRowKind.Call, SequenceRowKind.Reply, SequenceRowKind.Close,
            SequenceRowKind.Open, SequenceRowKind.Reply, SequenceRowKind.Reply, SequenceRowKind.Else, SequenceRowKind.Reply, SequenceRowKind.Reply, SequenceRowKind.Close,
            SequenceRowKind.Note, SequenceRowKind.Note, SequenceRowKind.Async,
        }, kinds);
        Assert.Equal((0, 1, "order(items)"), (plan.Rows[0].From, plan.Rows[0].To, plan.Rows[0].Text));
        Assert.Equal((1, 1), (plan.Rows[1].From, plan.Rows[1].To));                      // to itself
        Assert.Equal((1, 2, 0), (plan.Rows[14].From, plan.Rows[14].To, plan.Rows[14].Side));   // over Shop and Bank
        Assert.Equal((0, 0, -1), (plan.Rows[15].From, plan.Rows[15].To, plan.Rows[15].Side));  // left of User

        var loop = Assert.Single(plan.Frames, f => f.Kind == "loop");
        Assert.Equal(("each item", 3, 6, 0), (loop.Guard, loop.First, loop.Last, loop.Depth));
        var alt = Assert.Single(plan.Frames, f => f.Kind == "alt");
        Assert.Equal(("paid", 7, 13), (alt.Guard, alt.First, alt.Last));
        Assert.Equal(new[] { 10 }, alt.Elses);
        Assert.Equal("declined", plan.Rows[10].Text);
    }

    [Fact]
    public void A_participant_is_busy_from_a_call_until_it_replies()
    {
        var plan = Sequences.Parse(Shop);
        var bars = plan.Activations.Select(a => (a.Participant, a.First, a.Last, a.Depth)).ToHashSet();
        Assert.Contains((1, 0, 9, 0), bars);      // the shop, from the order to the receipt
        Assert.Contains((1, 1, 1, 1), bars);      // its call to itself, one deeper
        Assert.Contains((2, 2, 8, 0), bars);      // the bank, from the charge to "approved"
        Assert.Contains((3, 4, 5, 0), bars);      // the stock, inside the loop
        // In the "else" branch the shop and the bank are busy again, from the "else" line to their replies.
        Assert.Contains((2, 10, 11, 0), bars);
        Assert.Contains((1, 10, 12, 0), bars);
        Assert.Equal(6, bars.Count);

        // "activate" and "deactivate" by hand; whoever is still busy stays so to the end.
        var byHand = Sequences.Parse(new[] { "A -> B: go", "activate C", "B ->> C: tell", "deactivate C", "C ->> A: done" });
        Assert.Contains(byHand.Activations, a => byHand.Participants[a.Participant].Id == "C" && a.First == 1 && a.Last == 1);
        Assert.Contains(byHand.Activations, a => byHand.Participants[a.Participant].Id == "B" && a.First == 0 && a.Last == 2);
    }

    [Fact]
    public void Each_message_comes_with_its_sentence()
    {
        var plan = Sequences.Parse(Shop);
        // The first sentence introduces the participants; message N comes with sentence N + 1.
        var times = Sequences.Times(plan, new[] { 0.0, 3, 5, 7 });
        Assert.Equal(3, times[0], 6);
        Assert.Equal(5, times[1], 6);
        Assert.Equal(7, times[2], 6);
        Assert.Equal(7 + Sequences.RowSeconds, times[4], 6);                            // no sentence left: one after another
        Assert.Equal(times[4] - 0.3, times[3], 6);                                      // the loop's frame comes just before its first message
        var messages = Enumerable.Range(0, plan.Rows.Count).Where(i => SequencePlan.Event(plan.Rows[i])).Select(i => times[i]).ToList();
        for (int i = 1; i < messages.Count; i++) Assert.True(messages[i] > messages[i - 1], "the messages come in order");
        // Never before every participant is in.
        double first = Sequences.ParticipantAt(plan.Participants.Count - 1) + Sequences.ParticipantSeconds;
        Assert.True(Sequences.Times(plan, new[] { 0.0, 0.1 })[0] >= first);

        // The scene's schedule: participants, then rows, and the drawing's end.
        var scene = new Scene { Kind = SceneKind.Diagram, Diagram = new DiagramOptions { Type = DiagramType.Sequence, Text = Shop.ToList() } };
        var drawn = Diagrams.Times(scene, Array.Empty<ClickTrail.Core.Video.TimedWord>());
        Assert.Equal(4, drawn.Nodes.Count);
        Assert.Equal(plan.Rows.Count, drawn.Rows.Count);
        Assert.True(drawn.End >= drawn.Rows.Max() + Sequences.MessageSeconds);
    }

    [Fact]
    public void A_sequence_diagram_is_checked()
    {
        IReadOnlyList<string> Read(params string[] lines) => Sequences.Parse(lines).Problems;
        Assert.Contains(Read("A -> B: go", "else"), p => p.Contains("\"else\" belongs inside an \"alt\""));
        Assert.Contains(Read("A -> B: go", "end"), p => p.Contains("\"end\" has no frame to close"));
        Assert.Contains(Read("loop forever", "A -> B: go"), p => p.Contains("line 1 of \"text\": the \"loop\" frame has no \"end\""));
        Assert.Contains(Read("A => B"), p => p.Contains("line 1 of \"text\": \"A => B\" could not be read"));
        Assert.Contains(Read(Enumerable.Range(0, 9).Select(i => $"participant P{i}").Append("P0 -> P1: x").ToArray()), p => p.Contains("up to 8 participants"));
        Assert.Contains(Read("participant A"), p => p.Contains("needs messages"));

        IEnumerable<string> Problems(Scene s) => new VideoComposition { Title = "x", Scenes = { s } }.Validate();
        var empty = Problems(new Scene { Kind = SceneKind.Diagram, Seconds = 3, Diagram = new DiagramOptions { Type = DiagramType.Sequence } }).ToList();
        Assert.Contains(empty, p => p.Contains("a sequence diagram is written in \"text\""));
        Assert.DoesNotContain(empty, p => p.Contains("needs \"nodes\""));
        Assert.Contains(Problems(new Scene
        {
            Kind = SceneKind.Diagram, Seconds = 3, Nodes = { new DiagramNode { Id = "a" } },
            Diagram = new DiagramOptions { Type = DiagramType.Sequence, Text = new() { "A -> B: go" } },
        }), p => p.Contains("its \"nodes\" and \"edges\" are not used"));
        Assert.Empty(Problems(new Scene { Kind = SceneKind.Diagram, Seconds = 3, Diagram = new DiagramOptions { Type = DiagramType.Sequence, Text = Shop.ToList() } }));
    }

    [Fact]
    public void A_sequence_diagram_is_drawn_in_order()
    {
        var scene = new Scene { Kind = SceneKind.Diagram, Seconds = 25, Diagram = new DiagramOptions { Type = DiagramType.Sequence, Text = Shop.ToList() } };
        var shown = DiagramLayoutTests.Drawn(scene, 24);
        Rect Where(string v) => shown.First(x => x.Text == v).Box;
        // Participants across the top, left to right in their order.
        Assert.True(Where("User").Left < Where("Web shop").Left && Where("Web shop").Left < Where("Bank").Left && Where("Bank").Left < Where("Stock").Left);
        Assert.True(Where("Web shop").Bottom < Where("order(items)").Top);
        // Messages top to bottom in their order; frames, guards and notes drawn.
        var messages = new[] { "order(items)", "check()", "charge(total)", "reserve(item)", "ok", "approved", "receipt", "declined", "error", "save(order)" };
        for (int i = 1; i < messages.Length; i++)
            Assert.True(Where(messages[i - 1]).Top < Where(messages[i]).Top, $"\"{messages[i - 1]}\" is above \"{messages[i]}\"");
        foreach (var t in new[] { "loop", "[each item]", "alt", "[paid]", "[declined]", "charged once", "waits" }) Where(t);
        // No message's words lie over another's.
        var labels = messages.Select(Where).ToList();
        for (int i = 0; i < labels.Count; i++)
            for (int j = i + 1; j < labels.Count; j++)
                Assert.False(labels[i].IntersectsWith(labels[j]), $"\"{messages[i]}\" and \"{messages[j]}\" overlap");
        // Early on, only the messages whose turn has come are there.
        var early = DiagramLayoutTests.Drawn(scene, 4);
        Assert.Contains(early, x => x.Text == "order(items)");
        Assert.DoesNotContain(early, x => x.Text == "approved");
    }
}
