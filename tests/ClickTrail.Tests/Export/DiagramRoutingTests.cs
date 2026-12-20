using ClickTrail.Core.Video;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>
/// Lines drawn layer by layer: each in its own place on a box, in the order of the other ends; straight when the boxes
/// line up; a track of its own between layers; a straight run before every arrowhead; lines into one parent sharing a
/// trunk; a line back up going round the outside; and the layouts that put boxes where their lines run straight.
/// </summary>
public sealed class DiagramRoutingTests
{
    private const double Spacing = 18, EndRoom = 30;

    private static List<PortStyle> Spread(int n) => Enumerable.Repeat(PortStyle.Spread, n).ToList();

    private static bool Crosses((double X, double Y) a, (double X, double Y) b, (double X, double Y) c, (double X, double Y) d)
    {
        // Upright against level only: the routes are right-angled.
        bool abUpright = Math.Abs(a.X - b.X) < 0.01, cdUpright = Math.Abs(c.X - d.X) < 0.01;
        if (abUpright == cdUpright) return false;
        var (u0, u1, l0, l1) = abUpright ? (a, b, c, d) : (c, d, a, b);
        return u0.X > Math.Min(l0.X, l1.X) + 0.01 && u0.X < Math.Max(l0.X, l1.X) - 0.01
            && l0.Y > Math.Min(u0.Y, u1.Y) + 0.01 && l0.Y < Math.Max(u0.Y, u1.Y) - 0.01;
    }

    private static int Crossings(IEnumerable<List<(double X, double Y)>> routes)
    {
        var list = routes.ToList();
        int count = 0;
        for (int i = 0; i < list.Count; i++)
            for (int j = i + 1; j < list.Count; j++)
                for (int p = 1; p < list[i].Count; p++)
                    for (int q = 1; q < list[j].Count; q++)
                        if (Crosses(list[i][p - 1], list[i][p], list[j][q - 1], list[j][q])) count++;
        return count;
    }

    [Fact]
    public void Lines_leave_a_box_in_the_order_of_their_other_ends_and_run_straight_when_they_can()
    {
        // One box above three: the lines leave its bottom in places of their own, left to right as their boxes are, and
        // the one to the box straight below runs straight down.
        var boxes = new List<DiagramBox> { new(150, 0, 200, 60), new(-100, 200, 120, 60), new(190, 200, 120, 60), new(480, 200, 120, 60) };
        var router = new ChannelRouter(boxes, new[] { 0, 1, 1, 1 }, Spread(4), false, Spacing, EndRoom);
        var lines = new List<ChannelLine> { new(0, 3), new(0, 1), new(0, 2) };
        var routes = router.Route(lines, new Dictionary<(int, int), List<double>>());
        Assert.Equal(3, routes.Count);
        double Leaves(int line) => routes[line][0].X;
        Assert.True(Leaves(1) < Leaves(2) && Leaves(2) < Leaves(0), "in the order of the boxes below");
        Assert.All(routes.Values, r => Assert.Equal(60, r[0].Y, 6));                  // all from its bottom
        Assert.Equal(2, routes[2].Count);                                              // straight down: no bends
        Assert.Equal(routes[2][0].X, routes[2][1].X, 6);
        Assert.Equal(0, Crossings(routes.Values));
        foreach (var r in routes.Values)
        {
            Assert.True(r.Count <= 4, "at most two bends");
            for (int i = 1; i < r.Count; i++)
                Assert.True(Math.Abs(r[i].X - r[i - 1].X) < 0.01 || Math.Abs(r[i].Y - r[i - 1].Y) < 0.01, "right-angled");
            if (r.Count > 2) Assert.True(Math.Abs(r[^1].Y - r[^2].Y) >= EndRoom - 1e-6, "a straight run before the arrowhead");
        }
    }

    [Fact]
    public void Steps_across_between_layers_get_tracks_of_their_own_and_lines_into_one_parent_share_a_trunk()
    {
        // Two lines stepping the same way, overlapping: each on a track of its own, the order chosen so that they do not cross.
        var boxes = new List<DiagramBox> { new(0, 0, 100, 50), new(150, 0, 100, 50), new(300, 200, 100, 50), new(450, 200, 100, 50) };
        var router = new ChannelRouter(boxes, new[] { 0, 0, 1, 1 }, Spread(4), false, Spacing, EndRoom);
        var routes = router.Route(new List<ChannelLine> { new(0, 2), new(1, 3) }, new Dictionary<(int, int), List<double>>());
        Assert.Equal(0, Crossings(routes.Values));
        Assert.Equal(4, routes[0].Count);
        Assert.Equal(4, routes[1].Count);
        Assert.True(routes[1][1].Y < routes[0][1].Y, "the line that starts further on steps across first");

        // Two children of one parent (one group): one place on the parent, one trunk, one arrowhead.
        var tree = new List<DiagramBox> { new(150, 0, 100, 50), new(0, 200, 100, 50), new(300, 200, 100, 50) };
        var shared = new ChannelRouter(tree, new[] { 0, 1, 1 }, Spread(3), false, Spacing, EndRoom)
            .Route(new List<ChannelLine> { new(1, 0, 0), new(2, 0, 0) }, new Dictionary<(int, int), List<double>>());
        Assert.Equal(shared[0][^1], shared[1][^1]);
        Assert.Equal(shared[0][^2], shared[1][^2]);
        Assert.Equal(200, shared[0][^1].X, 6);                                         // the middle of the parent
    }

    [Fact]
    public void A_line_back_up_goes_round_the_outside_and_the_main_line_stays_straight()
    {
        var size = (W: 100.0, H: 50.0);
        // A chain of four with a line from the last back to the first.
        var laid = DiagramLayout.Layered(Enumerable.Repeat(size, 4).ToList(), new[] { (0, 1), (1, 2), (2, 3), (3, 0) }, false, 80, 40, null, null);
        Assert.Contains((3, 0), laid.Loops);
        Assert.Single(laid.Centres.Select(c => Math.Round(c.X, 6)).Distinct());      // one straight line
        var boxes = laid.Centres.Select(c => new DiagramBox(c.X - 50, c.Y - 25, 100, 50)).ToList();
        var router = new ChannelRouter(boxes, laid.LayerOf, Spread(4), false, Spacing, EndRoom);
        var routes = router.Route(new List<ChannelLine> { new(0, 1), new(1, 2), new(2, 3), new(3, 0) }, laid.Passes);
        Assert.Equal(4, routes.Count);
        var back = routes[3];
        Assert.Equal(4, back.Count);
        double outer = back[1].X;
        Assert.True(outer < boxes.Min(b => b.X) - EndRoom + 1e-6 || outer > boxes.Max(b => b.Right) + EndRoom - 1e-6, "outside every box");
        Assert.Equal(boxes[3].CY, back[0].Y, 6);                                       // from the side of the last box
        Assert.Equal(boxes[0].CY, back[^1].Y, 6);                                      // into the side of the first
        Assert.All(routes.Take(3).Select(r => r.Value), r => Assert.Equal(2, r.Count)); // the main line has no bends
    }

    [Fact]
    public void A_box_with_two_lines_to_one_other_sits_straight_with_it()
    {
        var size = (W: 100.0, H: 50.0);
        // A start above Idle; Idle to Playing both ways (two lines) and to an end beside Playing: Idle sits where every
        // one of its lines runs straight, the two to Playing included.
        var laid = DiagramLayout.Layered(Enumerable.Repeat(size, 4).ToList(), new[] { (0, 1), (1, 2), (2, 1), (1, 3) }, false, 80, 40, null, null);
        var boxes = laid.Centres.Select(c => new DiagramBox(c.X - 50, c.Y - 25, 100, 50)).ToList();
        var routes = new ChannelRouter(boxes, laid.LayerOf, Spread(4), false, Spacing, EndRoom)
            .Route(new List<ChannelLine> { new(0, 1), new(1, 2), new(2, 1), new(1, 3) }, laid.Passes);
        Assert.All(routes.Values, r => Assert.Equal(2, r.Count));
        Assert.True(Math.Abs(laid.Centres[1].X - laid.Centres[2].X) < Math.Abs(laid.Centres[1].X - laid.Centres[3].X), "nearer Playing (two lines) than the end (one)");
        // A long line runs straight down through the layer it passes.
        var skip = DiagramLayout.Layered(Enumerable.Repeat(size, 5).ToList(), new[] { (0, 1), (0, 2), (1, 3), (2, 3), (0, 3) }, false, 80, 40, null, null);
        Assert.Single(skip.Passes[(0, 3)]);
    }

    [Fact]
    public void Layers_read_from_where_the_boxes_are_and_long_lines_pass_beside_the_boxes_between()
    {
        // Three rows, a box in the middle row right under the top one; a line from top to bottom passes beside it.
        var boxes = new List<DiagramBox> { new(0, 0, 100, 50), new(0, 150, 100, 50), new(0, 300, 100, 50) };
        var lines = new List<ChannelLine> { new(0, 1), new(1, 2), new(0, 2) };
        var (layerOf, passes) = ChannelRouter.Derive(boxes, lines, false, Spacing);
        Assert.Equal(new[] { 0, 1, 2 }, layerOf);
        double at = passes[(0, 2)].Single();
        Assert.True(at <= -Spacing + 1e-6 || at >= 100 + Spacing - 1e-6, $"beside the middle box, not through it ({at})");
        var routes = new ChannelRouter(boxes, layerOf, Spread(3), false, Spacing, EndRoom).Route(lines, passes, true);
        Assert.Equal(3, routes.Count);
        var r = routes[2];
        for (int i = 1; i < r.Count; i++)
        {
            double x0 = Math.Min(r[i - 1].X, r[i].X), x1 = Math.Max(r[i - 1].X, r[i].X), y0 = Math.Min(r[i - 1].Y, r[i].Y), y1 = Math.Max(r[i - 1].Y, r[i].Y);
            Assert.False(x1 > 1 && x0 < 99 && y1 > 151 && y0 < 199, "no line through the middle box");
        }
    }

    [Fact]
    public void A_decision_sends_its_ways_out_from_its_corners()
    {
        // A decision with one way to a box down on the left and one down on the right.
        var boxes = new List<DiagramBox> { new(200, 0, 120, 80), new(-100, 220, 120, 60), new(500, 220, 120, 60) };
        var styles = new List<PortStyle> { PortStyle.Corners, PortStyle.Spread, PortStyle.Spread };
        var routes = new ChannelRouter(boxes, new[] { 0, 1, 1 }, styles, false, Spacing, EndRoom)
            .Route(new List<ChannelLine> { new(0, 1), new(0, 2) }, new Dictionary<(int, int), List<double>>());
        Assert.Equal((200.0, 40.0), routes[0][0]);                                     // the left corner
        Assert.Equal((320.0, 40.0), routes[1][0]);                                     // the right corner
        Assert.Equal(3, routes[0].Count);                                              // one bend, then straight down into the box
    }

    [Fact]
    public void Lines_round_boxes_never_bend_right_at_an_arrowhead()
    {
        // From a box to one down and to the right: the last run, into the box, is as long as the reach asked for.
        var boxes = new List<DiagramBox> { new(0, 0, 100, 50), new(300, 200, 100, 50) };
        var route = new DiagramRouter(boxes, 12, 40, 30).Route(0, 1, 2, 0);
        Assert.True(route.Count > 2);
        var (a, b) = (route[^2], route[^1]);
        Assert.True(Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y) >= 30 - 1e-6);
    }

    [Fact]
    public void Boxes_in_zones_change_places_so_that_lines_from_outside_do_not_cross()
    {
        // Billing (Invoice, Payment), Shipping (Parcel) above Model (Order above Customer and Product). Invoice and Parcel
        // lead to Order and Payment to Customer: written so that the lines would cross.
        var sizes = Enumerable.Repeat((W: 120.0, H: 50.0), 6).ToList();
        string?[] zones = { "Billing", "Billing", "Shipping", "Model", "Model", "Model" };
        var links = new[] { (0, 3), (1, 4), (2, 3), (3, 4), (3, 5) };
        var (centres, _, _, _) = DiagramLayout.Nested(sizes, links, zones, false, 80, 40, 20, 30);
        int crossings = 0;
        for (int i = 0; i < links.Length; i++)
            for (int j = i + 1; j < links.Length; j++)
            {
                var (a, b) = links[i];
                var (c, d) = links[j];
                if (a == c || a == d || b == c || b == d) continue;
                static double Turn((double X, double Y) p, (double X, double Y) q, (double X, double Y) r) => (q.X - p.X) * (r.Y - p.Y) - (q.Y - p.Y) * (r.X - p.X);
                double d1 = Turn(centres[c], centres[d], centres[a]), d2 = Turn(centres[c], centres[d], centres[b]);
                double d3 = Turn(centres[a], centres[b], centres[c]), d4 = Turn(centres[a], centres[b], centres[d]);
                if (d1 * d2 < 0 && d3 * d4 < 0) crossings++;
            }
        Assert.Equal(0, crossings);
    }

    [Fact]
    public void Guards_on_the_ways_out_of_a_decision_are_in_brackets()
    {
        var flow = new Scene
        {
            Kind = SceneKind.Diagram, Seconds = 20,
            Diagram = new DiagramOptions { Type = DiagramType.Flow, Text = new() { "start -> Paid?", "Paid? -> Ship: yes", "Paid? -> Ask again: [no]", "Ship -> end" } },
        };
        var shown = DiagramLayoutTests.Drawn(flow, 19);
        Assert.Contains(shown, x => x.Text == "[yes]");                                // a guard, in brackets
        Assert.Contains(shown, x => x.Text == "[no]");                                 // not twice
        Assert.DoesNotContain(shown, x => x.Text == "[[no]]");
    }
}
