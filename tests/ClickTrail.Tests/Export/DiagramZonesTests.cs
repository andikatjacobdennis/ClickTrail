using System.Windows;
using ClickTrail.Core.Video;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>Zones and packages round boxes (nested), components, and the interfaces they provide and require.</summary>
public sealed class DiagramZonesTests
{
    [Fact]
    public void Zone_lines_put_boxes_in_zones_inside_zones()
    {
        var (nodes, edges, problems) = Diagrams.Parse(new[]
        {
            "zone Cloud: Lb, Api, Db", "zone \"Private network\" in Cloud: Db, Cache", "zone Internet: Phone",
            "Phone -> Lb", "Lb -> Api", "Api -> Db", "Api -> Cache", "package Model: Order",
        });
        Assert.Empty(problems);
        string? Zone(string id) => nodes.Single(n => n.Id == id).Zone;
        Assert.Equal("Cloud", Zone("Lb"));
        Assert.Equal("Cloud/Private network", Zone("Db"));                  // the inner zone wins
        Assert.Equal("Cloud/Private network", Zone("Cache"));
        Assert.Equal("Internet", Zone("Phone"));
        Assert.Equal("Model", Zone("Order"));
        Assert.Equal(4, edges.Count);
        // Boxes in zones stay plain boxes; what a package holds is a class, as in UML.
        Assert.All(nodes.Where(n => n.Id != "Order"), n => Assert.Equal(NodeKind.Box, n.Kind));
        Assert.Equal(NodeKind.Class, nodes.Single(n => n.Id == "Order").Kind);
        Assert.Equal("Cloud/Private", Diagrams.ZonePath(" Cloud / /Private "));
        Assert.Equal("", Diagrams.ZonePath(null));

        // A box can be in one zone (and those round it).
        Assert.Contains(Diagrams.Parse(new[] { "zone A: X", "zone B: X" }).Problems, p => p.Contains("\"X\" is already in \"A\""));
        // Packages are drawn as folders; "zones" can say so too, and give a colour.
        var scene = new Scene
        {
            Kind = SceneKind.Diagram, Seconds = 5,
            Diagram = new DiagramOptions { Text = new() { "package Model: Order", "zone Cloud: Api" }, Zones = new() { new DiagramZone { Name = "Cloud", Color = "#22C55E" } } },
        };
        var styles = Diagrams.ZonesOf(scene);
        Assert.Equal(ZoneKind.Package, styles["Model"].Kind);
        Assert.Equal(("#22C55E", ZoneKind.Zone), (styles["Cloud"].Color, styles["Cloud"].Kind));
    }

    [Fact]
    public void Components_provide_and_require_interfaces()
    {
        var (nodes, edges, problems) = Diagrams.Parse(new[] { "component Orders", "Orders provides IOrders", "Billing requires IOrders", "package Shared", "Note" });
        Assert.Empty(problems);
        NodeKind Kind(string id) => nodes.Single(n => n.Id == id).Kind;
        Assert.Equal(NodeKind.Component, Kind("Orders"));
        Assert.Equal(NodeKind.Component, Kind("Billing"));                 // what provides or requires is a component
        Assert.Equal(NodeKind.Provided, Kind("IOrders"));
        Assert.Equal(NodeKind.Package, Kind("Shared"));
        Assert.Equal(NodeKind.Box, Kind("Note"));                          // components do not make the rest classes
        Assert.Equal(new[] { ("Orders", "IOrders", EdgeStyle.Line), ("Billing", "IOrders", EdgeStyle.Requires) }, edges.Select(e => (e.From, e.To, e.Style)));
    }

    [Fact]
    public void A_zone_keeps_its_boxes_together_and_others_out()
    {
        // Two zones, one inside the other, and boxes outside both.
        var sizes = Enumerable.Repeat((W: 100.0, H: 60.0), 7).ToList();
        string?[] zones = { null, "Cloud", "Cloud", "Cloud/Private", "Cloud/Private", null, "Edge" };
        var links = new List<(int, int)> { (0, 1), (1, 2), (2, 3), (2, 4), (0, 5), (5, 6), (6, 2) };
        foreach (bool across in new[] { false, true })
        {
            var (centres, width, height, boxes) = DiagramLayout.Nested(sizes, links, zones, across, 80, 40, 20, 30, z => z == "Edge" ? 400 : 0);
            Assert.Equal(new[] { "Cloud", "Edge", "Cloud/Private" }, boxes.Select(b => b.Path));
            Assert.Equal(new[] { 1, 1, 2 }, boxes.Select(b => b.Depth));
            Assert.Equal("Private", boxes[2].Title);
            Rect Box(int i) => new(centres[i].X - 50, centres[i].Y - 30, 100, 60);
            Rect Zone(string p) { var z = boxes.Single(b => b.Path == p); return new Rect(z.X, z.Y, z.W, z.H); }
            for (int i = 0; i < 7; i++)
                foreach (var z in boxes)
                {
                    bool member = zones[i] is { } p && (p == z.Path || p.StartsWith(z.Path + "/"));
                    if (member) Assert.True(Zone(z.Path).Contains(Box(i)), $"box {i} inside {z.Path} ({(across ? "across" : "down")})");
                    else Assert.False(Zone(z.Path).IntersectsWith(Box(i)), $"box {i} outside {z.Path} ({(across ? "across" : "down")})");
                }
            Assert.True(Zone("Cloud").Contains(Zone("Cloud/Private")));
            Assert.False(Zone("Cloud").IntersectsWith(Zone("Edge")));
            Assert.True(Zone("Edge").Width >= 420 - 1e-6, "wide enough for its title");
            // The title band at the top: no box in it.
            Assert.All(boxes, z => Assert.True(Enumerable.Range(0, 7).All(i => !Box(i).IntersectsWith(new Rect(z.X, z.Y, z.W, 30)))));
            Assert.True(boxes.All(z => z.X >= -1e-6 && z.Y >= -1e-6 && z.X + z.W <= width + 1e-6 && z.Y + z.H <= height + 1e-6), "the zones are in the drawing");
        }
        // Zones round boxes placed by hand.
        var placed = new List<DiagramBox> { new(0, 100, 100, 60), new(200, 100, 100, 60), new(400, 100, 100, 60) };
        var round = DiagramLayout.Round(placed, new[] { "A", "A/B", null }, 20, 30);
        Assert.Equal(new[] { "A", "A/B" }, round.Select(z => z.Path));
        Assert.Equal((180.0, 50.0, 140.0, 130.0), (round[1].X, round[1].Y, round[1].W, round[1].H));
        Assert.Equal((-20.0, 0.0, 360.0, 200.0), (round[0].X, round[0].Y, round[0].W, round[0].H));
    }

    [Fact]
    public void Zones_belong_to_box_and_table_diagrams()
    {
        Assert.Contains(Diagrams.Parse(new[] { "lane Shop: Pay", "zone Cloud: Pay", "Pay -> Ship" }, DiagramType.Flow).Problems,
            p => p.Contains("zones and packages belong to box and table diagrams; a flow has swim lanes"));
        var (tables, _, problems) = Diagrams.Parse(new[] { "Customer: id int PK", "zone Sales: Customer, Order", "Customer ||--o{ Order" }, DiagramType.Er);
        Assert.Empty(problems);
        Assert.All(tables, t => Assert.Equal("Sales", t.Zone));
        var flow = new Scene { Kind = SceneKind.Diagram, Seconds = 3, Diagram = new DiagramOptions { Type = DiagramType.State }, Nodes = { new DiagramNode { Id = "a", Zone = "X" } } };
        Assert.Contains(new VideoComposition { Title = "x", Scenes = { flow } }.Validate(), p => p.Contains("zones and packages belong to box and table diagrams"));
    }

    [Fact]
    public void Zones_and_interfaces_are_drawn()
    {
        var scene = new Scene
        {
            Kind = SceneKind.Diagram, Seconds = 12,
            Diagram = new DiagramOptions
            {
                Direction = DiagramDirection.Right,
                Text = new() { "zone Cloud: Orders, Billing, IOrders", "component Orders", "Orders provides IOrders", "Billing requires IOrders", "Phone -> Orders" },
            },
        };
        var shown = DiagramLayoutTests.Drawn(scene, 11);
        Rect Where(string v) => shown.First(x => x.Text == v).Box;
        Assert.True(Where("Cloud").Bottom < Where("Orders").Top && Where("Cloud").Left < Where("Orders").Left, "the zone's title at its top left");
        Assert.True(Where("Phone").Right < Where("Cloud").Left, "a box outside the zone is outside it");
        Assert.True(Where("Orders").Right < Where("IOrders").Left && Where("IOrders").Right < Where("Billing").Left + 1, "the interface between its two components");
    }
}
