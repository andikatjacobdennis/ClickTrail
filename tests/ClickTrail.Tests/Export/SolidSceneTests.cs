using System.Buffers.Binary;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Video;
using ClickTrail.Export;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests;

/// <summary>3D scenes: what is worked out for them against values worked out by hand, their problems, and every view drawn.</summary>
public class SolidSceneTests
{
    /// <summary>The tests draw with the processor, and with fewer passes: the same picture on every computer.</summary>
    [ModuleInitializer]
    internal static void Start() => (SolidPainter.SoftwareOnly, SolidPainter.Quick) = (true, true);

    private static void Near(V3 expected, V3 is_, double by = 1e-9) => Assert.True((expected - is_).Length < by, $"Expected {expected}, but it is {is_}.");

    // ------------------------------------------------------------------ shapes

    [Fact]
    public void Shapes_hold_what_they_should()
    {
        void Is(double volume, SolidMesh mesh, double share = 0.004) => Assert.InRange(mesh.Volume, volume * (1 - share), volume * (1 + share));
        Is(24, SolidShapes.Box(2, 3, 4));
        Assert.Equal(52, SolidShapes.Box(2, 3, 4).Surface, 6);
        Is(2 * Math.PI, SolidShapes.Cylinder(1, 2));
        Is(Math.PI, SolidShapes.Cone(1, 3));
        Is(4 * Math.PI / 3, SolidShapes.Ball());
        Is(2 * Math.PI / 3, SolidShapes.HalfBall(1));
        Is(2 * Math.PI * Math.PI * 2 * 0.25, SolidShapes.Torus(2, 0.5));
        Is(9 * Math.PI, SolidShapes.Tube(2, 1, 3));
        Is(12, SolidShapes.Pyramid(4, 3, 4));
        Is(5 * Math.Sqrt(3), SolidShapes.Prism(3, 2, 5));
        Is(8 / (6 * Math.Sqrt(2)), SolidShapes.Regular("tetrahedron", 2));
        Is(8 * Math.Sqrt(2) / 3, SolidShapes.Regular("octahedron", 2));
        Is((15 + 7 * Math.Sqrt(5)) / 4, SolidShapes.Regular("dodecahedron", 1));
        Is(5 * (3 + Math.Sqrt(5)) / 12, SolidShapes.Regular("icosahedron", 1));
    }

    [Theory]
    [InlineData("cube", 6)]
    [InlineData("pyramid", 5)]
    [InlineData("prism", 5)]
    [InlineData("tetrahedron", 4)]
    [InlineData("octahedron", 8)]
    [InlineData("dodecahedron", 12)]
    [InlineData("icosahedron", 20)]
    public void A_net_lies_flat_and_its_faces_are_beside_each_other(string shape, int faces)
    {
        var body = shape switch { "cube" => SolidBody.Box(2, 2, 2), "pyramid" => SolidBody.Pyramid(4, 2, 1.8), "prism" => SolidBody.Prism(3, 2, 3), _ => SolidBody.Regular(shape, 1.5)! };
        foreach (bool tall in new[] { false, true })
        {
            var net = new SolidNet(body, tall);
            Assert.Equal(faces, body.Faces.Count);
            var flat = Enumerable.Range(0, faces).Select(f => body.Faces[f].Select(c => net.Of(f, 1).Of(body.Corners[c])).ToList()).ToList();
            double ground = flat[0][0].Z;
            Assert.All(flat.SelectMany(f => f), p => Assert.Equal(ground, p.Z, 9));
            // Folded, every face is where it was.
            for (int f = 0; f < faces; f++) foreach (int c in body.Faces[f]) Near(body.Corners[c], net.Of(f, 0).Of(body.Corners[c]));
            // Half open, a face still hangs on the one it folds from: they share two corners.
            for (int f = 0; f < faces; f++)
                if (net.Parent(f) is >= 0 and var on)
                    Assert.Equal(2, body.Faces[f].Intersect(body.Faces[on]).Count(c => (net.Of(f, 0.5).Of(body.Corners[c]) - net.Of(on, 0.5).Of(body.Corners[c])).Length < 1e-9));
            // No point of one face lies in another.
            bool In(List<V3> face, V3 p) { int side = 0; for (int k = 0; k < face.Count; k++) { V3 a = face[k], b = face[(k + 1) % face.Count]; double turn = (b.X - a.X) * (p.Y - a.Y) - (b.Y - a.Y) * (p.X - a.X); if (Math.Abs(turn) < 1e-9 || side != 0 && Math.Sign(turn) != side) return false; side = Math.Sign(turn); } return true; }
            for (int f = 0; f < faces; f++)
            {
                V3 middle = flat[f].Aggregate(V3.Zero, (s, p) => s + p) / flat[f].Count;
                foreach (var p in flat[f].Select(c => middle + (c - middle) * 0.98).Append(middle))
                    for (int g = 0; g < faces; g++) if (g != f) Assert.False(In(flat[g], p), $"Faces {f} and {g} of the net of a {shape} lie over each other.");
            }
        }
    }

    [Fact]
    public void Round_sides_roll_off_without_growing()
    {
        // The side of a cylinder is 2πr wide; a cone's is πr times its slant (3, 4, 5).
        foreach (double open in new[] { 0, 0.4, 1 })
        {
            Assert.InRange(SolidNet.Strip(1, 2, open).Surface, 4 * Math.PI * 0.998, 4 * Math.PI * 1.001);
            Assert.InRange(SolidNet.Fan(3, 4, open).Surface, 15 * Math.PI * 0.997, 15 * Math.PI * 1.001);
        }
        Assert.InRange(SolidNet.Strip(1, 2, 1).High.X - SolidNet.Strip(1, 2, 1).Low.X, 2 * Math.PI - 1e-6, 2 * Math.PI + 1e-6);
    }

    [Fact]
    public void A_cut_shows_a_flat_face_of_the_right_size()
    {
        double Face(SolidMesh mesh, string how)
        {
            var cut = SolidCuts.Planes(how, 1, mesh.Low, mesh.High);
            return Enumerable.Range(0, cut.Length).Sum(k => SolidCuts.Face(mesh, 1, null, cut, k, false, 0, $"test {mesh.Key} {how} {k}").Surface);
        }
        Assert.Equal(4, Face(SolidShapes.Box(2, 2, 2), "front"), 6);
        Assert.InRange(Face(SolidShapes.Ball(), "front"), Math.PI * 0.995, Math.PI * 1.001);
        Assert.InRange(Face(SolidShapes.Ball(), "quarter"), Math.PI * 0.995, Math.PI * 1.001);
        // A tube 3 high whose wall is 1 thick: two strips.
        Assert.InRange(Face(SolidShapes.Tube(2, 1, 3), "front"), 5.98, 6.02);
        // A cone cut through its tip: a triangle, 2 wide and 3 high.
        Assert.InRange(Face(SolidShapes.Cone(1, 3), "right"), 2.98, 3.01);
        // What is left of a cut cube: its back (4) and half of its sides, top and bottom (4 × 2).
        var cube = SolidShapes.Box(2, 2, 2);
        Assert.Equal(12, SolidCuts.Rest(cube, SolidCuts.Planes("front", 1, cube.Low, cube.High), "test half a cube").Surface, 2);
    }

    // ------------------------------------------------------------------ graphs, vectors, planes

    [Fact]
    public void Functions_of_two_letters_are_read()
    {
        double At(string f, double x, double y) => (SolidFunction.Read(f, out var why) ?? throw new InvalidDataException(why)).At(x, y);
        Assert.Equal(-3, At("x^2 - y^2", 1, 2), 9);
        Assert.Equal(6, At("xy", 2, 3), 9);
        Assert.Equal(1, At("sin(x) + y", 0, 1), 9);
        Assert.Equal(Math.Sqrt(2), At("sqrt(4 - x^2 - y^2)", 1, 1), 9);
        Assert.True(double.IsNaN(At("sqrt(4 - x^2 - y^2)", 2, 2)) || !double.IsFinite(At("sqrt(4 - x^2 - y^2)", 2, 2)));
        Assert.Equal("z = x² − y²", SolidFunction.Read("x^2 - y^2", out _)!.Written);
        Assert.Null(SolidFunction.Read("x + q", out var wrong));
        Assert.NotNull(wrong);
    }

    [Fact]
    public void Planes_and_lines_meet_where_they_should()
    {
        var e = SolidPlane.Read("x + 2y - z = 1")!.Value;
        var f = SolidPlane.Read("2x - y + z = 2")!.Value;
        // (1, 0, 0) is on both; (1, 2, −1) × (2, −1, 1) = (1, −3, −5).
        var (at, along) = SolidMeetings.Line(e, f)!.Value;
        Near(new(1, 0, 0), at, 1e-6);
        Near(V3.Zero, along.Unit.Cross(new V3(1, -3, -5).Unit), 1e-9);
        Assert.Equal("(1, −3, −5)", SolidMeetings.Written(SolidMeetings.Small(along)));
        // t (1, 1, 2) from (0, 0, −1) in x + y + z = 4: 4t − 1 = 4.
        Near(new(1.25, 1.25, 1.5), SolidMeetings.Point((new V3(0, 0, -1), new V3(1, 1, 2)), SolidPlane.Read("x + y + z = 4")!.Value)!.Value);
        Near(new(1, 1, 0), SolidMeetings.Point((V3.Zero, new V3(1, 1, 0)), (new V3(2, 0, 0), new V3(-1, 1, 0)))!.Value);
        Assert.Null(SolidMeetings.Point((V3.Zero, new V3(1, 1, 0)), (new V3(2, 0, 1), new V3(-1, 1, 0))));
        Assert.Null(SolidMeetings.Line(e, SolidPlane.Read("2x + 4y - 2z = 7")!.Value));
        Assert.Null(SolidPlane.Read("x + 2"));
        // Through (1, 0, 0), (0, 2, 0) and (0, 0, 3): 6x + 3y + 2z = 6.
        var (n, d) = new SolidPlane { Through = new() { new() { 1, 0, 0 }, new() { 0, 2, 0 }, new() { 0, 0, 3 } } }.Flat()!.Value;
        Near(V3.Zero, n.Unit.Cross(new V3(6, 3, 2).Unit));
        Assert.Equal(6.0 / 7, Math.Abs(d) / n.Length, 9);
    }

    [Fact]
    public void Volumes_of_turned_curves_are_right()
    {
        double Of(string f, double a, double b, bool y = false) { Assert.True(Formula.TryParse(f, out var g, out _)); return SolidVolumes.Of(g!, a, b, y); }
        // π ∫ x dx from 0 to 4 = 8π; the cone y = x/2: π · 2² · 4 / 3; round y: 2π ∫ x (2 − x²/2) dx from 0 to 2 = 4π.
        Assert.Equal(8 * Math.PI, Of("sqrt(x)", 0, 4), 6);
        Assert.Equal(16 * Math.PI / 3, Of("x/2", 0, 4), 6);
        Assert.Equal(4 * Math.PI, Of("2 - x^2/2", 0, 2, true), 6);
        Assert.StartsWith("8\\pi", SolidVolumes.Written(8 * Math.PI), StringComparison.Ordinal);
        // Discs of √x: π (0.5 + 1.5 + 2.5 + 3.5); of x/2: π (0.25² + 0.75² + 1.25² + 1.75²).
        Formula.TryParse("sqrt(x)", out var root, out _);
        Formula.TryParse("x/2", out var half, out _);
        Assert.Equal(8 * Math.PI, SolidVolumes.Discs(root!, 0, 4, 4), 9);
        Assert.Equal(5.25 * Math.PI, SolidVolumes.Discs(half!, 0, 4, 4), 9);
    }

    // ------------------------------------------------------------------ crystals and molecules

    [Theory]
    [InlineData("simple", 8, 1, 0)]
    [InlineData("body", 9, 2, 0)]
    [InlineData("face", 14, 4, 0)]
    [InlineData("diamond", 18, 8, 0)]
    [InlineData("salt", 27, 4, 4)]
    [InlineData("cesium", 9, 1, 1)]
    [InlineData("hexagonal", 17, 6, 0)]
    public void A_cell_has_its_atoms(string cell, int drawn, double own, double other)
    {
        var atoms = SolidLattices.Atoms(cell, 1, 1, 1);
        Assert.Equal(drawn, atoms.Count);
        Assert.Equal(own, SolidLattices.InCell(cell, 0), 9);
        if (other > 0) Assert.Equal(other, SolidLattices.InCell(cell, 1), 9);
        // The nearest two are as far apart as the balls that touch say.
        double nearest = atoms.SelectMany((a, k) => atoms.Skip(k + 1).Select(b => (a.At - b.At).Length)).Min();
        Assert.Equal(SolidLattices.Near(cell), nearest, 6);
        Assert.Equal(27, SolidLattices.Atoms("simple", 2, 2, 2).Count);
    }

    private static SolidStructure Molecule(string name)
    {
        var wrong = new List<string>();
        var made = SolidStructure.Of(new SolidMolecule { Of = name }, wrong);
        Assert.Empty(wrong);
        return made!;
    }

    [Fact]
    public void Molecules_have_their_measured_shapes()
    {
        void Angle(string molecule, string a, string middle, string b, double degrees) { var m = Molecule(molecule); Assert.InRange(m.Angle(m.Index(a), m.Index(middle), m.Index(b)), degrees - 0.6, degrees + 0.6); }
        Angle("water", "H1", "O", "H2", 104.5);
        Angle("methane", "H1", "C", "H2", 109.5);
        Angle("carbon dioxide", "O1", "C", "O2", 180);
        Angle("ammonia", "H1", "N", "H2", 106.7);
        Angle("benzene", "C1", "C2", "C3", 120);
        Angle("ethanol", "C1", "C2", "O", 107.8);
        var water = Molecule("water");
        Assert.InRange(water.Length(water.Index("O"), water.Index("H1")), 0.95, 0.97);
        Assert.Equal("H₂O", water.Formula);
        Assert.Equal("C₂H₅OH", Molecule("ethanol").Formula);
        // Benzene is flat: no atom is out of the plane of three of its carbons.
        var ring = Molecule("benzene");
        var up = (ring.Places[2] - ring.Places[0]).Cross(ring.Places[4] - ring.Places[0]).Unit;
        Assert.All(ring.Places, p => Assert.InRange(Math.Abs(up.Dot(p - ring.Places[0])), 0, 0.02));
    }

    [Fact]
    public void Known_molecules_are_all_worked_out_and_no_atoms_run_into_each_other()
    {
        Assert.True(SolidStructure.Names.Count >= 20);
        foreach (var name in SolidStructure.Names)
        {
            var m = Molecule(name);
            for (int a = 0; a < m.Places.Length; a++) for (int b = a + 1; b < m.Places.Length; b++) Assert.True(m.Length(a, b) > 0.7, $"{name}: {m.Atoms[a].Name} and {m.Atoms[b].Name} are {m.Length(a, b):0.00} apart.");
        }
        // The same again from its own atoms and bonds.
        var wrong = new List<string>();
        var own = SolidStructure.Of(new SolidMolecule { Atoms = new() { "C1", "O1", "O2" }, Bonds = new() { "C1=O1", "C1=O2" } }, wrong)!;
        Assert.Empty(wrong);
        Assert.Equal("CO₂", own.Formula);
        Assert.InRange(own.Angle(1, 0, 2), 179, 180.01);
    }

    // ------------------------------------------------------------------ what is wrong

    [Theory]
    [InlineData("""{ }""", "it shows nothing")]
    [InlineData("""{ "shapes": [{ "shape": "cube" }], "molecule": { "of": "water" } }""", "scene of its own")]
    [InlineData("""{ "shapes": [{ "shape": "cube", "name": "a" }, { "shape": "cone", "name": "a" }] }""", "two shapes are called \"a\"")]
    [InlineData("""{ "shapes": [{ "shape": "box", "size": [1, 2, 3, 4] }] }""", "[width, depth, height]")]
    [InlineData("""{ "shapes": [{ "shape": "tube", "size": [1, 2] }] }""", "inner radius")]
    [InlineData("""{ "shapes": [{ "shape": "cube", "sides": 5 }] }""", "prism or a pyramid")]
    [InlineData("""{ "shapes": [{ "shape": "cube", "color": "bluish" }] }""", "is not a colour")]
    [InlineData("""{ "shapes": [{ "shape": "cube", "material": "metall" }] }""", "did you mean \"metal\"")]
    [InlineData("""{ "shapes": [{ "shape": "cube", "cut": "middle" }] }""", "\"cut\" is front")]
    [InlineData("""{ "shapes": [{ "shape": "sphere", "inside": [{ "size": 0.5 }] }] }""", "only seen when it is cut open")]
    [InlineData("""{ "shapes": [{ "shape": "sphere", "cut": "quarter", "inside": [{ "size": 0.5 }, { "size": 0.7 }] }] }""", "from the outside in")]
    [InlineData("""{ "shapes": [{ "shape": "cube" }], "links": [{ "from": "cube", "to": "ball" }] }""", "ball")]
    [InlineData("""{ "shapes": [{ "shape": "cube" }], "labels": [{ "on": "cube" }] }""", "it needs \"text\"")]
    [InlineData("""{ "shapes": [{ "shape": "cube" }], "camera": { "lens": 200 } }""", "3 to 120")]
    [InlineData("""{ "shapes": [{ "shape": "cube" }], "camera": { "circle": 90 } }""", "write them in a step")]
    [InlineData("""{ "shapes": [{ "shape": "cube" }], "steps": [{ "turn": { "cone": 90 } }] }""", "cone")]
    [InlineData("""{ "shapes": [{ "shape": "cube" }], "steps": [{ "layers": 2 }] }""", "is for a scene with \"lattice\"")]
    [InlineData("""{ "shapes": [{ "shape": "cube" }], "steps": [{ }] }""", "changes nothing")]
    [InlineData("""{ "surface": { "f": "x^2 +" } }""", "the surface")]
    [InlineData("""{ "surface": { "f": "x + y", "x": [2, -2] } }""", "to a larger one")]
    [InlineData("""{ "surface": { "f": "sqrt(0 - 1 - x^2)" } }""", "no height that is shown")]
    [InlineData("""{ "axes": { "vectors": [{ "name": "a" }] } }""", "how far it goes along x, y and z")]
    [InlineData("""{ "axes": { "planes": [{ "is": "x + 2" }] } }""", "write it like")]
    [InlineData("""{ "axes": { "planes": [{ "is": "x = 1" }] }, "steps": [{ "meet": ["E", "F"] }] }""", "F")]
    [InlineData("""{ "lattice": { "cell": "cubic" } }""", "\"cell\" is simple")]
    [InlineData("""{ "lattice": { "cells": 9 } }""", "from 1 to 6")]
    [InlineData("""{ "revolve": { "f": "sqrt(x)", "from": -1, "to": 4 } }""", "has no value")]
    [InlineData("""{ "revolve": { "f": "x", "from": 0, "to": 2, "about": "y" }, "steps": [{ "discs": 6 }] }""", "turned about x")]
    [InlineData("""{ "molecule": { "of": "watter" } }""", "water")]
    [InlineData("""{ "molecule": { "of": "water", "style": "wire" } }""", "sticks or filled")]
    [InlineData("""{ "molecule": { "of": "water" }, "steps": [{ "angle": ["H1", "O", "H3"] }] }""", "H3")]
    public void What_is_wrong_is_said(string solid, string says) => FamilyCheck.Wrong($$"""{ "kind": "solid", "seconds": 4, "solid": {{solid}} }""", says);

    // ------------------------------------------------------------------ the scenes

    private static string Scene(string solid, double seconds = 5) => $$"""{ "kind": "solid", "title": "In space", "seconds": {{seconds}}, "solid": {{solid}} }""";

    [Fact]
    public void What_a_scene_shows_is_said_for_those_who_cannot_see_it()
    {
        string Said(string solid) => new SolidFamily().Describe(FamilyCheck.Read(Scene(solid)).Scenes[0]) ?? "";
        Assert.Contains("a molecule of water in 3D, H₂O", Said("""{ "molecule": { "of": "water" } }"""), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("a volume of about 25.13", Said("""{ "revolve": { "f": "sqrt(x)", "from": 0, "to": 4 }, "steps": [{ "volume": true }] }"""), StringComparison.Ordinal);
        Assert.Contains("z = x² − y²", Said("""{ "surface": { "f": "x^2 - y^2" } }"""), StringComparison.Ordinal);
        Assert.Contains("a cube (a) and a sphere", Said("""{ "shapes": [{ "shape": "cube", "label": "a" }, { "shape": "sphere" }] }"""), StringComparison.Ordinal);
        Assert.Contains("the planes E", Said("""{ "axes": { "planes": [{ "is": "x = 1" }, { "is": "y = 1" }] } }"""), StringComparison.Ordinal);
        Assert.Contains("table salt", Said("""{ "lattice": { "cell": "salt" } }"""), StringComparison.Ordinal);
    }

    [Fact]
    public void Where_things_meet_is_written_on_the_picture()
    {
        var planes = FamilyCheck.Plan(Scene("""{ "axes": { "planes": [{ "is": "x + 2y - z = 1" }, { "is": "2x - y + z = 2" }] }, "steps": [{ "at": 1, "meet": ["E", "F"] }] }"""));
        Assert.Contains(planes.Sheet.Figures, f => f.Text.Contains("(1, 0, 0) + t (1, −3, −5)", StringComparison.Ordinal));
        var angle = FamilyCheck.Plan(Scene("""{ "molecule": { "of": "water" }, "steps": [{ "at": 1, "angle": ["H1", "O", "H2"] }] }"""));
        Assert.Contains(angle.Sheet.Figures, f => f.Text == "104.5°");
    }

    [Fact]
    public void One_layer_of_a_cut_shape_is_lit_and_the_others_step_back()
    {
        var plan = FamilyCheck.Plan(Scene("""{ "shapes": [{ "shape": "sphere", "cut": "front", "inside": [{ "size": 0.7, "label": "mantle" }, { "size": 0.3, "label": "core" }] }], "steps": [{ "at": 1, "lit": "core" }] }"""));
        var world = plan.Sheet.Figures.Single(f => f.World is not null).World!;
        Assert.All(world.At(0.9).Parts, p => Assert.Equal(0, p.Quiet, 9));
        // What is left of the outside, and a face for each of its three parts: only the core's stays as it is.
        Assert.Equal(new double[] { 1, 1, 1, 0 }, world.At(3).Parts.Select(p => Math.Round(p.Quiet, 3)));
    }

    [Fact]
    public void What_measures_a_round_shape_stays_at_its_side_when_the_camera_goes_round()
    {
        var plan = FamilyCheck.Plan(Scene("""{ "shapes": [{ "shape": "cone", "size": [1, 2] }], "labels": [{ "on": "cone", "of": "radius", "text": "r" }], "steps": [{ "at": 1, "camera": { "circle": 90 }, "seconds": 1 }] }"""));
        var world = plan.Sheet.Figures.Single(f => f.World is not null).World!;
        foreach (double t in new[] { 0.9, 1.5, 3 })
        {
            var f = world.At(t);
            var line = f.Lines.Single(l => l.Points.Count == 2 && Math.Abs((l.Points[1] - l.Points[0]).Length - 1) < 1e-6);
            // It goes to the right as it is seen, a little towards the viewer.
            Assert.InRange((line.Points[1] - line.Points[0]).Dot(f.Camera.Across), 0.95, 1);
            Assert.InRange((line.Points[1] - line.Points[0]).Dot(f.Camera.Forward), -0.3, 0);
        }
    }

    [Fact]
    public async Task Shapes_are_drawn() => await FamilyCheck.AllAsync(new[]
    {
        Scene("""{ "shapes": [{ "shape": "cube", "label": "a" }, { "shape": "sphere", "label": "b" }, { "shape": "cone", "label": "c" }], "steps": [{ "at": 1, "turn": { "cube": 90 } }, { "at": 2.5, "lit": "b" }] }"""),
        Scene("""{ "ground": "grid", "shapes": [{ "shape": "cylinder", "hidden": true }], "labels": [{ "on": "cylinder", "of": "height" }, { "on": "cylinder", "of": "radius" }], "steps": [{ "at": 1, "camera": { "circle": 40, "push": 1.2 } }, { "at": 3, "hide": "cylinder" }, { "at": 3.5, "show": "cylinder" }] }"""),
        Scene("""{ "shapes": [{ "shape": "sphere", "size": 1.6, "name": "earth", "color": "c1", "inside": [{ "size": 0.6, "color": "c4", "label": "core" }] }], "steps": [{ "at": 1, "cut": { "earth": "quarter" } }] }"""),
        Scene("""{ "shapes": [{ "shape": "pyramid" }, { "shape": "cylinder", "size": [0.7, 1.4] }], "steps": [{ "at": 1, "unfold": ["pyramid", "cylinder"] }, { "at": 3, "fold": ["pyramid", "cylinder"] }] }"""),
        Scene("""{ "shapes": [{ "shape": "server", "name": "web", "label": "Web", "at": [-3, 0] }, { "shape": "disk", "label": "Data", "at": [3, 0] }], "links": [{ "from": "web", "to": "disk", "label": "reads" }], "steps": [{ "at": 1, "send": "web-disk" }] }"""),
    }, uprightToo: true);

    [Fact]
    public async Task Graphs_are_drawn() => await FamilyCheck.AllAsync(new[]
    {
        Scene("""{ "surface": { "f": "x^2 - y^2" }, "axes": { "points": [{ "name": "S", "at": [0, 0], "label": "saddle" }] }, "steps": [{ "at": 1, "slice": { "x": 1 } }, { "at": 3, "slice": { "x": -1 } }] }"""),
        Scene("""{ "axes": { "vectors": [{ "name": "a", "to": [3, 1, 2], "parts": true }, { "name": "b", "to": [1, 3, 1] }] }, "steps": [{ "at": 1, "show": "b" }] }"""),
        Scene("""{ "axes": { "planes": [{ "is": "x + 2y - z = 1" }, { "is": "2x - y + z = 2" }] }, "steps": [{ "at": 1, "meet": ["E", "F"] }] }"""),
        Scene("""{ "axes": { "planes": [{ "is": "x + y + z = 4" }], "lines": [{ "from": [0, 0, -1], "along": [1, 1, 2] }] }, "steps": [{ "at": 1, "meet": ["E", "g"] }] }"""),
        Scene("""{ "revolve": { "f": "sqrt(x)", "from": 0, "to": 4 }, "steps": [{ "at": 0.8, "sweep": 360, "seconds": 1 }, { "at": 2.2, "discs": 6 }, { "at": 3.4, "volume": true }] }""", 6),
        Scene("""{ "revolve": { "f": "2 - x^2/2", "from": 0, "to": 2, "about": "y" }, "steps": [{ "at": 1, "sweep": 270 }] }"""),
    }, uprightToo: true);

    [Fact]
    public async Task Crystals_and_molecules_are_drawn() => await FamilyCheck.AllAsync(new[]
    {
        Scene("""{ "lattice": { "cell": "salt", "cells": 1, "names": ["Na", "Cl"] }, "steps": [{ "at": 1, "layers": 2 }] }"""),
        Scene("""{ "lattice": { "cell": "hexagonal", "balls": "touching" }, "steps": [{ "at": 1, "camera": { "circle": 30 } }] }"""),
        Scene("""{ "molecule": { "of": "water" }, "steps": [{ "at": 1, "angle": ["H1", "O", "H2"] }, { "at": 3, "style": "filled" }] }"""),
        Scene("""{ "molecule": { "of": "ethanol" }, "steps": [{ "at": 1, "lit": "O" }] }"""),
    }, uprightToo: true);

    [Fact]
    public async Task Looks_and_materials_are_drawn() => await FamilyCheck.AllAsync(new[]
    {
        Scene("""{ "look": "realistic", "ground": "mirror", "shapes": [{ "shape": "sphere", "material": "metal" }, { "shape": "cube", "material": "wood" }, { "shape": "cylinder", "material": "glass" }], "steps": [{ "at": 1, "light": { "from": "right top", "color": "#FFD9A0", "strength": 1.4 } }] }"""),
        Scene("""{ "look": "realistic", "camera": { "lens": 34, "blur": 0.6, "focus": "cube" }, "shapes": [{ "shape": "cube", "at": [0, -3] }, { "shape": "sphere", "at": [2, 5] }], "steps": [{ "at": 1, "camera": { "focus": "sphere" } }] }"""),
        Scene("""{ "look": "blueprint", "shapes": [{ "shape": "prism", "hidden": true }], "steps": [{ "at": 1, "turn": { "prism": 60 } }] }"""),
        Scene("""{ "look": "sketch", "shapes": [{ "shape": "torus" }], "steps": [{ "at": 1, "turn": { "torus": [60, 0, 0] } }] }"""),
        Scene("""{ "look": "clay", "shapes": [{ "shape": "cone" }], "steps": [{ "at": 1, "scale": { "cone": 1.4 } }] }"""),
        Scene("""{ "look": "flat", "shapes": [{ "shape": "octahedron" }], "steps": [{ "at": 1, "paint": { "octahedron": "c4" } }] }"""),
    });

    // ------------------------------------------------------------------ loops for notes

    [Theory]
    [InlineData("""{ "molecule": { "of": "water" }, "steps": [{ "at": 1, "angle": ["H1", "O", "H2"] }] }""", 180)]
    [InlineData("""{ "shapes": [{ "shape": "cube" }], "camera": { "spin": 20 }, "steps": [{ "at": 1, "spin": { "cube": 50 } }] }""", 180)]
    [InlineData("""{ "surface": { "f": "x^2 - y^2" }, "steps": [{ "at": 1, "slice": { "x": 1 } }] }""", SolidLoops.Sway)]
    public void A_loop_ends_where_it_began(string solid, double half)
    {
        var c = FamilyCheck.Read(Scene(solid));
        SolidLoops.Make(c.Scenes[0], 6);
        var plan = Assert.IsType<FigurePlan>(new CompositionTimeline(c, Pacing.EstimatedNarration(c)).Lesson(0)!.Family);
        var world = plan.Sheet.Figures.Single(f => f.World is not null).World!;
        SolidFrame At(double t) => world.At(SolidLoops.Begins + t);
        Near(At(0).Camera.Eye, At(6).Camera.Eye, 1e-6);
        Assert.Equal(At(0).Parts.Select(p => p.At), At(6).Parts.Select(p => p.At));
        V3 a = At(0).Camera.Eye - At(0).Camera.Target, b = At(3).Camera.Eye - At(3).Camera.Target;
        Assert.InRange((a with { Z = 0 }).AngleTo(b with { Z = 0 }), half - 0.5, half + 0.5);
        Assert.Throws<ArgumentException>(() => SolidLoops.Make(new Scene { Kind = SceneKind.Card }, 6));
    }

    [Fact]
    public void A_moving_picture_holds_each_of_its_frames()
    {
        // 6 × 4 points: colours that change from point to point, then one red point, then a half clear green one and one more.
        byte[] Usual(int x, int y) => new[] { (byte)(40 * x), (byte)(50 * y), (byte)(200 - 30 * x), (byte)255 };
        var usual = Enumerable.Range(0, 24).SelectMany(k => Usual(k % 6, k / 6)).ToArray();
        var frames = new[] { (byte[])usual.Clone(), (byte[])usual.Clone(), (byte[])usual.Clone() };
        void Put(int frame, int x, int y, params byte[] point) => point.CopyTo(frames[frame], (y * 6 + x) * 4);
        Put(1, 2, 1, 0, 0, 255, 255);
        Put(2, 2, 1, 0, 0, 255, 255);
        Put(2, 3, 2, 0, 128, 0, 128);
        Put(2, 5, 3, 10, 20, 30, 255);
        using var made = new MemoryStream();
        var png = new MovingPng(made, 6, 4, 3, 15);
        foreach (var f in frames) png.AddFrame(f);
        png.Finish();

        var bytes = made.ToArray();
        var chunks = new List<(string Name, byte[] Data, uint Check)>();
        for (int p = 8; p < bytes.Length;)
        {
            int n = BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(p));
            chunks.Add((System.Text.Encoding.ASCII.GetString(bytes, p + 4, 4), bytes[(p + 8)..(p + 8 + n)], BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(p + 8 + n))));
            p += 12 + n;
        }
        Assert.Equal(new[] { "IHDR", "acTL", "fcTL", "IDAT", "fcTL", "fdAT", "fcTL", "fdAT", "IEND" }, chunks.Select(x => x.Name));
        Assert.Equal(0xAE426082, chunks[^1].Check);
        Assert.Equal(3, BinaryPrimitives.ReadInt32BigEndian(chunks[1].Data));
        // They are numbered through, and each holds only the part that is new.
        Assert.Equal(new[] { 0, 1, 2, 3, 4 }, chunks.Where(x => x.Name is "fcTL" or "fdAT").Select(x => BinaryPrimitives.ReadInt32BigEndian(x.Data)));
        int[] Place(byte[] control) => Enumerable.Range(1, 4).Select(k => BinaryPrimitives.ReadInt32BigEndian(control.AsSpan(k * 4))).ToArray();
        Assert.Equal(new[] { 1, 1, 2, 1 }, Place(chunks[4].Data));
        Assert.Equal(new[] { 3, 2, 3, 2 }, Place(chunks[6].Data));
        made.Position = 0;
        var first = new PngBitmapDecoder(made, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
        Assert.Equal(usual, Points(first, 6, 4));

        // The changed part of the third, taken out as a picture of its own.
        using var part = new MemoryStream(bytes[..8].ToArray().Concat(Chunk("IHDR", new byte[] { 0, 0, 0, 3, 0, 0, 0, 2, 8, 6, 0, 0, 0 })).Concat(Chunk("IDAT", chunks[7].Data[4..])).Concat(Chunk("IEND", Array.Empty<byte>())).ToArray());
        var third = new PngBitmapDecoder(part, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
        Assert.Equal(new[] { new byte[] { 0, 255, 0, 128 }, Usual(4, 2), Usual(5, 2), Usual(3, 3), Usual(4, 3), new byte[] { 10, 20, 30, 255 } }.SelectMany(p => p), Points(third, 3, 2));

        static byte[] Points(BitmapSource picture, int w, int h)
        {
            Assert.Equal((w, h), (picture.PixelWidth, picture.PixelHeight));
            var points = new byte[w * h * 4];
            new FormatConvertedBitmap(picture, System.Windows.Media.PixelFormats.Bgra32, null, 0).CopyPixels(points, w * 4, 0);
            return points;
        }

        static IEnumerable<byte> Chunk(string name, byte[] data)
        {
            var all = System.Text.Encoding.ASCII.GetBytes(name).Concat(data).ToArray();
            uint check = uint.MaxValue;
            foreach (byte b in all) { check ^= b; for (int k = 0; k < 8; k++) check = (check & 1) != 0 ? 0xEDB88320 ^ (check >> 1) : check >> 1; }
            byte[] length = new byte[4], end = new byte[4];
            BinaryPrimitives.WriteInt32BigEndian(length, data.Length);
            BinaryPrimitives.WriteUInt32BigEndian(end, ~check);
            return length.Concat(all).Concat(end);
        }
    }

    // ------------------------------------------------------------------ the painter

    private static readonly FigureInks Inks = new("#FFFFFF", "#2563EB", true);

    private static SolidFrame Cube(V3 at, double size = 2) => new()
    {
        Camera = new SolidCameraNow(new(3, -7, 4), V3.Zero, 26, 8, 0), Lamps = new[] { new SolidLamp(new(-3, -4, 6), V3.Zero, ("#FFFFFF", "#FFFFFF", 1)) },
        Ground = new SolidGround(-1, new(0, 0, -1), 6), Parts = new[] { new SolidPart(SolidShapes.Box(size, size, size), Placing.Moved(at)) }, Room = (V3.Zero, 2),
    };

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_shaders_are_built_and_draw_without_a_fault(bool software)
    {
        var picture = SolidPainter.Picture(Cube(V3.Zero), 320, 180, Inks, 0.17, null, software);
        var failed = (string?[])typeof(SolidPainter).GetField("Failed", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        // A computer without graphics of its own uses the system's; what may not happen is that a shader does not build.
        Assert.NotNull(picture);
        Assert.True(failed[1] is null && (failed[0] is null || !failed[0]!.Contains("shader", StringComparison.OrdinalIgnoreCase)), $"{failed[0]} | {failed[1]}");
    }

    [Fact]
    public void Graphics_and_processor_draw_nearly_the_same()
    {
        var one = SolidPainter.Picture(Cube(V3.Zero), 320, 180, Inks, 0.17, null, false)!;
        var other = SolidPainter.Picture(Cube(V3.Zero), 320, 180, Inks, 0.17, null, true)!;
        Assert.InRange(one.Zip(other).Average(p => Math.Abs(p.First - p.Second)), 0, 1.5);
        // And the same picture is drawn again.
        Assert.Equal(other, SolidPainter.Picture(Cube(V3.Zero), 320, 180, Inks, 0.17, null, true)!);
    }

    [Fact]
    public void A_thing_is_painted_where_the_labels_think_it_is()
    {
        foreach (var at in new[] { new V3(1.2, 0.5, 0.8), new V3(-1, -1, -0.4), new V3(0.3, 1.5, -0.8) })
        {
            var frame = new SolidFrame { Camera = new SolidCameraNow(new(3, -7, 4), V3.Zero, 26, 8, 0), Lamps = Cube(at).Lamps, Parts = new[] { new SolidPart(SolidShapes.Ball(), Placing.Moved(at).After(Placing.Sized(0.12, 0.12, 0.12))) }, Room = (V3.Zero, 2) };
            var picture = SolidPainter.Picture(frame, 320, 180, Inks, 0.17, null, true)!;
            double x = 0, y = 0, all = 0;
            for (int k = 0; k < picture.Length; k += 4) { double solid = picture[k + 3]; if (solid < 100) continue; x += k / 4 % 320 * solid; y += k / 4 / 320 * solid; all += solid; }
            var (sx, sy, _) = frame.Camera.See(at, 320.0 / 180);
            Assert.InRange(x / all + 0.5, sx * 320 - 1.2, sx * 320 + 1.2);
            Assert.InRange(y / all + 0.5, sy * 180 - 1.2, sy * 180 + 1.2);
        }
    }

    [Fact]
    public void Without_graphics_it_is_drawn_plainly()
    {
        var (plain, fine) = (SolidPlain.Picture(Cube(V3.Zero), 320, 180, Inks, 0.17), SolidPainter.Picture(Cube(V3.Zero), 320, 180, Inks, 0.17, null, true)!);
        // The cube is in the same place in both: where one is solid (its shadow is not), the other is.
        int both = 0, one = 0;
        for (int k = 3; k < plain.Length; k += 4) { bool a = plain[k] > 250, b = fine[k] > 250; if (a && b) both++; else if (a || b) one++; }
        Assert.True(both > 3000 && one < both * 0.06, $"{both} points in both, {one} in only one of them");
    }
}
