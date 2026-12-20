using ClickTrail.Core.Video;
using Xunit;

namespace ClickTrail.Tests.Uml;

/// <summary>
/// The UML fixtures in docs/uml/fixtures, one composition per kind of diagram, drawn through the renderer as a video is:
/// each scene must follow every notation rule <see cref="UmlRules"/> checks, and its pixels must show what was recorded.
/// Set CT_UML_GALLERY to a folder to also save a picture of each scene there (the gallery).
/// </summary>
public sealed class UmlFixtureTests
{
    internal static string Folder()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "docs", "uml", "fixtures");
            if (Directory.Exists(candidate)) return candidate;
        }
        throw new DirectoryNotFoundException("docs/uml/fixtures");
    }

    internal static VideoComposition Load(string name) => VideoComposition.FromJson(File.ReadAllText(Path.Combine(Folder(), name + ".json")));

    public static TheoryData<string, int> Scenes()
    {
        var data = new TheoryData<string, int>();
        foreach (var file in Directory.GetFiles(Folder(), "*.json").Order(StringComparer.Ordinal))
        {
            var name = Path.GetFileNameWithoutExtension(file);
            var c = Load(name);
            for (int i = 0; i < c.Scenes.Count; i++)
                if (c.Scenes[i].Diagram?.Type != DiagramType.Sequence) data.Add(name, i);
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(Scenes))]
    public void Every_fixture_scene_follows_the_notation_rules(string fixture, int scene)
    {
        var s = Load(fixture).Scenes[scene];
        var d = UmlHarness.Draw(s);
        Assert.Empty(UmlRules.Check(d));
        Assert.Empty(UmlPixels.Check(d));
        // Every box the model has is drawn, and every relationship between two of them.
        foreach (var n in d.Nodes) Assert.Contains(d.Record.Shapes, r => r.Id == n.Id);
        Assert.Equal(d.Edges.Count(e => e.From != e.To), d.Record.Lines.Count);
        if (Environment.GetEnvironmentVariable("CT_UML_GALLERY") is { Length: > 0 } gallery)
        {
            Directory.CreateDirectory(gallery);
            UmlHarness.SavePng(d, Path.Combine(gallery, $"{fixture}-{scene + 1}.png"));
        }
    }

    public static TheoryData<DiagramDirection> Directions() => new(Enum.GetValues<DiagramDirection>());

    /// <summary>
    /// An order is composed of order lines: whichever way the layers run, the filled diamond is at the order and points
    /// into it, "1" is at the order's end and "1..*" at the order line's end, and the order line is on the side the
    /// direction puts it.
    /// </summary>
    [Theory]
    [MemberData(nameof(Directions))]
    public void An_order_composed_of_order_lines_keeps_its_meaning_in_every_direction(DiagramDirection direction)
    {
        var s = UmlHarness.Scene("Order: - total: decimal", "OrderLine: - quantity: int", "Order \"1\" *-- \"1..*\" OrderLine");
        s.Diagram!.Direction = direction;
        var d = UmlHarness.Draw(s);
        Assert.Empty(UmlRules.Check(d));
        Assert.Empty(UmlPixels.Check(d));

        var diamond = Assert.Single(d.Record.Markers);
        Assert.Equal(MarkerKind.FilledDiamond, diamond.Kind);
        Assert.Equal("Order", diamond.Owner);
        Assert.False(diamond.AtTarget);
        var (order, part) = (d.Shape("Order"), d.Shape("OrderLine"));
        (double X, double Y) Centre(RecordedShape r) => (r.X + r.W / 2, r.Y + r.H / 2);
        var (oc, pc) = (Centre(order), Centre(part));
        // The way into the order, from the part.
        var expected = direction switch
        {
            DiagramDirection.Down => (0.0, -1.0), DiagramDirection.Up => (0.0, 1.0),
            DiagramDirection.Right => (-1.0, 0.0), _ => (1.0, 0.0),
        };
        Assert.True(diamond.Toward.X * expected.Item1 + diamond.Toward.Y * expected.Item2 > 0.99, $"the diamond points {diamond.Toward}");
        switch (direction)
        {
            case DiagramDirection.Down: Assert.True(part.Y > order.Y + order.H); break;
            case DiagramDirection.Up: Assert.True(part.Y + part.H < order.Y); break;
            case DiagramDirection.Right: Assert.True(part.X > order.X + order.W); break;
            case DiagramDirection.Left: Assert.True(part.X + part.W < order.X); break;
        }
        var one = d.Record.Labels.Single(l => l.Role == LabelRole.Multiplicity && l.Text == "1");
        var many = d.Record.Labels.Single(l => l.Role == LabelRole.Multiplicity && l.Text == "1..*");
        Assert.Equal("Order", one.Owner);
        Assert.Equal("OrderLine", many.Owner);
        double Near(RecordedLabel l, (double X, double Y) c) => UmlRules.Distance((l.X + l.W / 2, l.Y + l.H / 2), c);
        Assert.True(Near(one, oc) < Near(one, pc));
        Assert.True(Near(many, pc) < Near(many, oc));
    }

    [Fact]
    public void Drawing_the_same_diagram_twice_gives_the_same_picture()
    {
        var s = Load("class").Scenes[0];
        var a = UmlHarness.Draw(s);
        var b = UmlHarness.Draw(s);
        Assert.Equal(a.Pixels, b.Pixels);
        Assert.Equal(a.Record.Lines.Select(l => l.Points), b.Record.Lines.Select(l => l.Points), new PointsComparer());
    }

    private sealed class PointsComparer : IEqualityComparer<IReadOnlyList<(double X, double Y)>>
    {
        public bool Equals(IReadOnlyList<(double X, double Y)>? x, IReadOnlyList<(double X, double Y)>? y) => x!.SequenceEqual(y!);
        public int GetHashCode(IReadOnlyList<(double X, double Y)> obj) => obj.Count;
    }
}
