using System.Diagnostics;
using System.Globalization;
using ClickTrail.Core.Video;
using Xunit;

namespace ClickTrail.Tests.Uml;

/// <summary>
/// The layout benchmark: the fixtures and seeded random layered graphs of 10 to 30 boxes (the most a diagram scene
/// shows) are drawn through the renderer and measured (crossings, bends, line length, frame filled, notation problems,
/// time), and none may break a rule. Layouts of 200 and 800 boxes are timed in <see cref="UmlLayoutSpeedTests"/>. Set CT_UML_BENCH to a file to write
/// the table there (docs/uml/layout.md shows how).
/// </summary>
public sealed class UmlLayoutBenchmarkTests
{
    private static readonly string? Output = Environment.GetEnvironmentVariable("CT_UML_BENCH");

    internal static void Write(string row)
    {
        if (Output is { Length: > 0 }) File.AppendAllText(Output, row + Environment.NewLine);
    }

    /// <summary>The rules a drawing breaks, each with how many times: "line-step 2, label-overlap 1".</summary>
    private static string Broken(DrawnDiagram d) =>
        string.Join(", ", UmlRules.Check(d).GroupBy(p => p.Split(':')[0]).Select(g => $"{g.Key} {g.Count()}"));

    public static TheoryData<int, int> Graphs()
    {
        var data = new TheoryData<int, int>();
        foreach (int boxes in new[] { 10, 20, 30 })
            for (int seed = 1; seed <= 6; seed++)
                data.Add(boxes, seed);
        return data;
    }

    [Theory]
    [MemberData(nameof(Graphs))]
    public void Random_layered_graphs_are_drawn_and_measured(int boxes, int seed)
    {
        var text = UmlQuality.RandomGraph(boxes, seed);
        var clock = Stopwatch.StartNew();
        var d = UmlHarness.Draw(UmlHarness.Scene(text.ToArray()));
        double ms = clock.Elapsed.TotalMilliseconds;
        var m = UmlQuality.Of(d);
        Write(string.Create(CultureInfo.InvariantCulture,
            $"random {boxes}/{seed}\t{d.Edges.Count}\t{m.Crossings}\t{m.Bends}\t{m.Length:0.0}\t{m.Fill:0.00}\t{m.Problems}\t{ms:0}\t{Broken(d)}"));
        Assert.Equal(d.Nodes.Count, d.Record.Shapes.Count);
        Assert.True(m.Problems == 0, string.Join("; ", UmlRules.Check(d)));
        if (Environment.GetEnvironmentVariable("CT_UML_GALLERY") is { Length: > 0 } gallery)
        {
            Directory.CreateDirectory(gallery);
            UmlHarness.SavePng(d, Path.Combine(gallery, $"random-{boxes}-{seed}.png"));
        }
    }

    public static TheoryData<int, int> PartGraphs() => new() { { 2, 8 }, { 3, 6 }, { 4, 5 }, { 6, 1 }, { 8, 1 }, { 12, 1 } };

    [Theory]
    [MemberData(nameof(PartGraphs))]
    public void Diagrams_in_parts_are_packed_and_measured(int parts, int boxes)
    {
        var text = UmlQuality.RandomParts(parts, boxes, 1);
        var clock = Stopwatch.StartNew();
        var d = UmlHarness.Draw(UmlHarness.Scene(text.ToArray()));
        double ms = clock.Elapsed.TotalMilliseconds;
        var m = UmlQuality.Of(d);
        Write(string.Create(CultureInfo.InvariantCulture,
            $"parts {parts}x{boxes}\t{d.Edges.Count}\t{m.Crossings}\t{m.Bends}\t{m.Length:0.0}\t{m.Fill:0.00}\t{m.Problems}\t{ms:0}\t{Broken(d)}"));
        Assert.Equal(parts * boxes, d.Record.Shapes.Count);
        Assert.True(m.Problems == 0, string.Join("; ", UmlRules.Check(d)));
        var shapes = d.Record.Shapes;
        for (int i = 0; i < shapes.Count; i++)
            for (int j = i + 1; j < shapes.Count; j++)
                Assert.False(shapes[i].X < shapes[j].X + shapes[j].W - 1 && shapes[j].X < shapes[i].X + shapes[i].W - 1
                    && shapes[i].Y < shapes[j].Y + shapes[j].H - 1 && shapes[j].Y < shapes[i].Y + shapes[i].H - 1,
                    $"{shapes[i].Id} and {shapes[j].Id} overlap");
        if (Environment.GetEnvironmentVariable("CT_UML_GALLERY") is { Length: > 0 } gallery)
        {
            Directory.CreateDirectory(gallery);
            UmlHarness.SavePng(d, Path.Combine(gallery, $"parts-{parts}x{boxes}.png"));
        }
    }

    [Fact]
    public void The_fixtures_are_measured()
    {
        foreach (var file in Directory.GetFiles(UmlFixtureTests.Folder(), "*.json").Order(StringComparer.Ordinal))
        {
            var name = Path.GetFileNameWithoutExtension(file);
            var c = UmlFixtureTests.Load(name);
            for (int i = 0; i < c.Scenes.Count; i++)
            {
                if (c.Scenes[i].Diagram?.Type == DiagramType.Sequence) continue;
                var clock = Stopwatch.StartNew();
                var d = UmlHarness.Draw(c.Scenes[i]);
                double ms = clock.Elapsed.TotalMilliseconds;
                var m = UmlQuality.Of(d);
                Write(string.Create(CultureInfo.InvariantCulture,
                    $"{name} {i + 1}\t{d.Edges.Count}\t{m.Crossings}\t{m.Bends}\t{m.Length:0.0}\t{m.Fill:0.00}\t{m.Problems}\t{ms:0}\t{Broken(d)}"));
                Assert.True(m.Problems == 0, $"{name} {i + 1}: {string.Join("; ", UmlRules.Check(d))}");
            }
        }
    }
}

/// <summary>
/// Layouts of 200 and 800 boxes, timed. They run on their own, with no other test beside them: with the whole
/// suite running in parallel, a layout of 200 boxes that takes 1 to 2 s alone once took 13 s.
/// </summary>
[Collection(nameof(UmlLayoutSpeedTests))]
public sealed class UmlLayoutSpeedTests
{
    private static void Write(string row) => UmlLayoutBenchmarkTests.Write(row);

    [Fact]
    public void Layouts_of_two_hundred_boxes_take_little_time()
    {
        foreach (int seed in new[] { 1, 2, 3 })
        {
            var text = UmlQuality.RandomGraph(200, seed);
            var links = text.Select(t => t.Split(" -> ")).Select(p => (int.Parse(p[0][1..]), int.Parse(p[1][1..]))).ToList();
            var sizes = Enumerable.Range(0, 200).Select(_ => (160.0, 60.0)).ToList();
            var clock = Stopwatch.StartNew();
            var laid = DiagramLayout.Layered(sizes, links, false, 110, 70, null, null);
            double ms = clock.Elapsed.TotalMilliseconds;
            Write(string.Create(CultureInfo.InvariantCulture, $"layout 200/{seed}\t{links.Count}\t\t\t\t\t\t{ms:0}"));
            Assert.Equal(200, laid.Centres.Count);
            Assert.True(ms < 10_000, $"{ms:0} ms");
        }
    }

    [Fact]
    public void A_layout_of_eight_hundred_boxes_takes_seconds_not_minutes()
    {
        var text = UmlQuality.RandomGraph(800, 1);
        var links = text.Select(t => t.Split(" -> ")).Select(p => (int.Parse(p[0][1..]), int.Parse(p[1][1..]))).ToList();
        var sizes = Enumerable.Range(0, 800).Select(_ => (160.0, 60.0)).ToList();
        var clock = Stopwatch.StartNew();
        var laid = DiagramLayout.Layered(sizes, links, false, 110, 70, null, null);
        double ms = clock.Elapsed.TotalMilliseconds;
        Write(string.Create(CultureInfo.InvariantCulture, $"layout 800/1\t{links.Count}\t\t\t\t\t\t{ms:0}"));
        Assert.Equal(800, laid.Centres.Count);
        Assert.True(ms < 30_000, $"{ms:0} ms");
    }
}

/// <summary>The speed tests run on their own, with no other test beside them.</summary>
[CollectionDefinition(nameof(UmlLayoutSpeedTests), DisableParallelization = true)]
public sealed class UmlLayoutSpeedTestsAlone;
