using System.IO;
using System.Text;
using ClickTrail.Core.Video;
using Xunit;

namespace ClickTrail.Tests;

/// <summary>3D models from files: read right, against sizes and volumes worked out by hand; broken files say what is wrong with them.</summary>
public sealed class SolidModelTests : IDisposable
{
    [Fact]
    public void A_heavy_shape_has_a_coarser_copy_for_its_soft_shade()
    {
        var hills = SolidModels.Open(ModelSamples.Hills(_folder, 50000), null, out _)!.Parts[0].Pieces[0].Mesh;
        Assert.True(hills.Edges.Count < 80, $"{hills.Edges.Count} edges are drawn: small bends are no edges");
        var coarse = hills.Coarser(48);
        Assert.InRange(coarse.Faces.Length, 3 * 1000, hills.Faces.Length / 5 * 2);
        Assert.Same(coarse, hills.Coarser(48));
        double step = Math.Max(hills.High.X - hills.Low.X, hills.High.Y - hills.Low.Y) / 48;
        Assert.True((coarse.Low - hills.Low).Length < step * 2 && (coarse.High - hills.High).Length < step * 2, "it is as large");
        // A round one keeps what it holds.
        var many = ModelSamples.Turned(Enumerable.Range(0, 121).Select(k => (Math.Sin(k * Math.PI / 120), -Math.Cos(k * Math.PI / 120))).ToList(), 120).ToList();
        string file = Path.Combine(_folder, "ball.obj");
        using (var to = new StreamWriter(file))
            foreach (var (a, b, c) in many)
            {
                foreach (var p in new[] { a, b, c }) to.WriteLine(FormattableString.Invariant($"v {p.X:0.######} {p.Y:0.######} {p.Z:0.######}"));
                to.WriteLine("f -3 -2 -1");
            }
        var ball = SolidModels.Open(file, "z", out _)!.Parts[0].Pieces[0].Mesh;
        Assert.True(ball.Faces.Length > 3 * 12000);
        Assert.InRange(ball.Coarser(48).Volume / ball.Volume, 0.97, 1.01);
        Assert.Same(SolidShapes.Box(1, 1, 1), SolidShapes.Box(1, 1, 1).Coarser(48));
    }

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "ClickTrail.Tests", "models-" + Guid.NewGuid().ToString("N"));
    public SolidModelTests() => Directory.CreateDirectory(_folder);
    public void Dispose() { try { Directory.Delete(_folder, true); } catch (IOException) { } }

    private static void Near(V3 expected, V3 is_, double by = 1e-5) => Assert.True((expected - is_).Length < by, $"Expected {expected}, but it is {is_}.");
    private static SolidModel Open(string path, string? up = null) { var m = SolidModels.Open(path, up, out var wrong); Assert.True(m is not null, wrong); return m!; }
    private static double Volume(SolidModel m) => m.Parts.SelectMany(p => p.Pieces).Sum(p => p.Mesh.Volume);
    private string File_(string name, string text) { string path = Path.Combine(_folder, name); File.WriteAllText(path, text); return path; }

    [Fact]
    public void A_gear_is_read_with_its_parts_and_metals()
    {
        var m = Open(ModelSamples.Gear(_folder));
        Assert.Equal(new[] { "wheel", "hub" }, m.Parts.Select(p => p.Name));
        // Four sides round, two triangles each: 60 corners round the wheel, 48 round the hub.
        Assert.Equal(new[] { 60 * 8, 48 * 8 }, m.Parts.Select(p => p.Triangles));
        Assert.Equal("y", m.Up);
        // Upright: its thickness goes away from the viewer.
        Assert.Equal(0.52, m.Size.Y, 5);
        Assert.InRange(m.Size.X, 1.96, 2.0001);
        Assert.InRange(m.Size.Z, 1.96, 2.0001);
        var (steel, brass) = (m.Parts[0].Pieces.Single().Material, m.Parts[1].Pieces.Single().Material);
        Assert.Equal((1.0, 0.35), (steel.Metal, steel.Rough));
        Assert.Equal((1.0, 0.28), (brass.Metal, brass.Rough));
        Assert.Equal("#C9943D", brass.Color);
        // The hub is a tube of 48 sides: its area is 24·sin(7.5°)·(R² − r²).
        double hub = 24 * Math.Sin(Math.PI / 24) * (0.24 * 0.24 - 0.12 * 0.12) * 0.52;
        Assert.Equal(hub, m.Parts[1].Pieces[0].Mesh.Volume, 6);
        Assert.Contains("gear.mtl", m.Beside.Select(Path.GetFileName));
        Assert.Empty(m.Notes);
    }

    [Fact]
    public void A_chess_piece_is_the_same_in_letters_and_in_bytes()
    {
        var (a, b) = (Open(ModelSamples.Chess(_folder, text: true)), Open(ModelSamples.Chess(_folder)));
        Assert.Equal(a.Triangles, b.Triangles);
        Near(a.Size, b.Size);
        Near(new(1.32, 1.32, 1.70), b.Size);
        // Turned from a curve: each slice is a part of a pyramid with 48 sides.
        double area = 24 * Math.Sin(Math.PI / 24), volume = 0;
        for (int k = 1; k < ModelSamples.Pawn.Count; k++) { var (p, q) = (ModelSamples.Pawn[k - 1], ModelSamples.Pawn[k]); volume += area * (q.Z - p.Z) * (p.R * p.R + p.R * q.R + q.R * q.R) / 3; }
        Assert.Equal(volume, Volume(b), 5);
        Assert.Equal(volume, Volume(a), 4);
        // Its round sides are smooth: a point half way up the ball faces away from the ball's middle.
        var mesh = b.Parts[0].Pieces[0].Mesh;
        double off = 0;
        for (int k = 0; k < mesh.Points.Length; k += SolidMesh.Stride)
        {
            V3 at = new(mesh.Points[k], mesh.Points[k + 1], mesh.Points[k + 2] + 0.85), way = new(mesh.Points[k + 3], mesh.Points[k + 4], mesh.Points[k + 5]);
            if (at.Z is > 1.3 and < 1.6 && (at - new V3(0, 0, 1.4)).Length > 0.29) off = Math.Max(off, 1 - way.Dot((at - new V3(0, 0, 1.4)).Unit));
        }
        Assert.InRange(off, 0, 0.02);
    }

    [Theory]
    [InlineData("ascii")]
    [InlineData("binary_little_endian")]
    [InlineData("binary_big_endian")]
    public void A_cup_keeps_the_colours_of_its_points(string how)
    {
        var m = Open(ModelSamples.Cup(_folder, how));
        Assert.Equal("z", m.Up);
        var mesh = m.Parts.Single().Pieces.Single().Mesh;
        Assert.InRange(m.Size.Z, 1.0199, 1.0201);
        bool band = false, white = false;
        for (int k = 0; k < mesh.Points.Length; k += SolidMesh.Stride)
        {
            Assert.Equal(1, mesh.Points[k + 11]);
            double z = mesh.Points[k + 2] + 0.51, r = mesh.Points[k + 8], b = mesh.Points[k + 10];
            if (Math.Abs(z - 0.42) < 1e-4) { band = true; Assert.Equal(ModelMaker.Light(37 / 255.0), r, 3); Assert.Equal(ModelMaker.Light(200 / 255.0), b, 3); }
            if (Math.Abs(z - 1.02) < 1e-4) { white = true; Assert.Equal(ModelMaker.Light(242 / 255.0), r, 3); }
        }
        Assert.True(band && white);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_house_keeps_the_names_of_its_parts(bool inside)
    {
        var m = Open(ModelSamples.House(_folder, inside));
        Assert.Equal(ModelSamples.HouseParts, m.Parts.Select(p => p.Name));
        Assert.Equal(new[] { 0, 1, 2, 3, 4, 5 }, m.Groups["house"]);
        // y is up in the file and z here; the front of the file faces the viewer.
        Near(new(2 * (1.2 + 0.16), 2 * (0.9 + 0.16), 1.75 + 0.85), m.Size, 1e-4);
        var door = m.Parts[2];
        Assert.InRange(door.Low.Y - m.Low.Y, 0.0999, 0.1001);
        Assert.InRange(door.High.Z - door.Low.Z, 0.8599, 0.8601);
        Assert.Equal(0.48 * 0.86 * 0.06, door.Pieces[0].Mesh.Volume, 6);
        // The walls: four of them, a gable on two, and the floor. The picture lies on them, one for 1.1.
        Assert.Equal(2 * 2.4 * 1.3 + 2 * (1.8 * 1.3 + 1.8 * 0.9 / 2) + 2.4 * 1.8, m.Parts[0].Pieces[0].Mesh.Surface, 4);
        var brick = m.Parts[0].Pieces[0].Material;
        Assert.Equal("PNG", SolidPicture.KindOf(brick.Picture!.Bytes()));
        Assert.Equal("#FFFFFF", brick.Color);
        var points = m.Parts[0].Pieces[0].Mesh.Points;
        Assert.Equal(2.4 / 1.1, Enumerable.Range(0, 4).Max(k => points[k * SolidMesh.Stride + 6]), 4);
        Assert.Equal(1.3 / 1.1, Enumerable.Range(0, 4).Max(k => points[k * SolidMesh.Stride + 7]) - Enumerable.Range(0, 4).Min(k => points[k * SolidMesh.Stride + 7]), 4);
        Assert.Equal("#FFCE81", m.Parts[4].Pieces[0].Material.Glow);
        Assert.Equal(inside ? Array.Empty<string>() : new[] { "bricks.png", "house.bin" }, m.Beside.Select(Path.GetFileName));
    }

    // ------------------------------------------------------------------ the skeleton

    [Fact]
    public void An_arm_bends_at_its_elbow()
    {
        var m = Open(ModelSamples.Arm(_folder));
        var bones = m.Skeleton!;
        Assert.Equal(new[] { "bend", "steps", "curve" }, m.Motions.Select(x => x.Name));
        var mesh = m.Parts.Single().Pieces.Single().Mesh;
        var skin = mesh.Skin!;
        // Where the file has it: x right, y up. Here z is up, and the middle of the arm is in the middle.
        V3 Here(double x, double y, double z) => new(x, -z, y - 1);
        V3 Ring(SolidMesh of, int k) { var sum = V3.Zero; for (int a = 0; a < 16; a++) { int o = (k * 16 + a) * SolidMesh.Stride; sum += new V3(of.Points[o], of.Points[o + 1], of.Points[o + 2]); } return sum / 16; }
        Near(Here(0, 0, 0), Ring(mesh, 0));
        Near(Here(0, 2, 0), Ring(mesh, 16));
        // Not moved, it stands as it was made.
        var still = mesh.Posed(bones.Pose(), "still");
        for (int k = 0; k < mesh.Points.Length; k++) Assert.Equal(mesh.Points[k], still.Points[k], 4);
        // A quarter turn against the clock: the hand goes from above the elbow to its left.
        var bent = mesh.Posed(bones.Pose(m.Motions[0], 1), "bent");
        Near(Here(0, 0.5, 0), Ring(bent, 4));
        Near(Here(-1, 1, 0), Ring(bent, 16), 1e-4);
        // Half way it is an eighth of a turn, and what it faces turns with it.
        var half = mesh.Posed(bones.Pose(m.Motions[0], 0.5), "half");
        double s = Math.Sqrt(0.5);
        Near(Here(-s, 1 + s, 0), Ring(half, 16), 1e-4);
        int right = 16 * 16 * SolidMesh.Stride;
        Near(new(s, 0, s), new(half.Points[right + 3], half.Points[right + 4], half.Points[right + 5]), 1e-4);
        // In the middle of the elbow a point follows both joints alike.
        double y = 1.0;
        Near((Here(0.2, y, 0) + Here(0, 1.2, 0)) / 2, new(bent.Points[8 * 16 * SolidMesh.Stride], bent.Points[8 * 16 * SolidMesh.Stride + 1], bent.Points[8 * 16 * SolidMesh.Stride + 2]), 1e-4);
        Assert.Equal(17 * 16, skin.Points.Length / SolidMesh.Stride);
    }

    [Fact]
    public void Movements_go_in_steps_and_in_curves()
    {
        var m = Open(ModelSamples.Arm(_folder));
        var bones = m.Skeleton!;
        int elbow = bones.Of("Elbow");
        Assert.True(elbow > 0);
        V3 At(int motion, double t) => bones.Pose(m.Motions[motion], t)[elbow].At;
        V3 Way(int motion, double t) => bones.Pose(m.Motions[motion], t)[elbow].Along(new(0, 1, 0));
        // In steps nothing moves until the next moment is reached.
        Near(new(0, 0, 1), Way(1, 0.99));
        Near(new(-1, 0, 0), Way(1, 1));
        // The curve goes from 1 to 2 and is level at both ends: 1 + 3t² − 2t³.
        foreach (double t in new[] { 0, 0.25, 0.5, 0.8, 1 }) Near(new(0, 0, 1 + 3 * t * t - 2 * t * t * t - 1), At(2, t), 1e-5);
        // Before its beginning and after its end it stands still.
        Near(At(2, 0), At(2, -5));
        Near(At(2, 1), At(2, 9));
        // A joint can be turned by hand as well.
        var turned = bones.Pose(null, 0, new Dictionary<string, Placing> { ["shoulder"] = Placing.Turned(new(0, 0, 1), 90) });
        Near(new(-1, 0, -1), turned[elbow].At);
    }

    // ------------------------------------------------------------------ what can be wrong

    [Fact]
    public void Broken_files_say_what_is_wrong()
    {
        void Wrong(string path, string says)
        {
            Assert.Null(SolidModels.Open(path, null, out var wrong));
            Assert.True(wrong!.Contains(says, StringComparison.OrdinalIgnoreCase), $"Expected \"{says}\" in: {wrong}");
        }
        Wrong(Path.Combine(_folder, "none.obj"), "was not found");
        Wrong(File_("shape.fbx", "x"), "use OBJ, STL, PLY, GLTF or GLB");
        Wrong(File_("empty.obj", ""), "it is empty");
        Wrong(File_("points.obj", "v 0 0 0\nv 1 0 0\nv 0 1 0\n"), "points but no faces");
        Wrong(File_("far.obj", "v 0 0 0\nv 1 0 0\nv 0 1 0\nf 1 2 9\n"), "line 4: the face names point 9, but there are only 3");
        Wrong(File_("letters.obj", "v 0 0 zero\n"), "line 1");
        Wrong(File_("flat.obj", "v 1 1 1\nv 1 1 1\nv 1 1 1\nf 1 2 3\n"), "in one place");
        Wrong(File_("bytes.obj", "v 0 0 0\0\0\0"), "no OBJ file");
        Wrong(File_("words.ply", "hello"), "no PLY file");
        Wrong(File_("odd.ply", "ply\nformat ascii 1.0\nelement vertex 3\nproperty float a\nelement face 1\nproperty list uchar int vertex_indices\nend_header\n1\n2\n3\n3 0 1 2\n"), "no x, y and z");
        Wrong(File_("cut.ply", "ply\nformat ascii 1.0\nelement vertex 3\nproperty float x\nproperty float y\nproperty float z\nelement face 1\nproperty list uchar int vertex_indices\nend_header\n0 0 0\n1 0 0\n"), "ends too early");
        Wrong(File_("old.gltf", """{ "asset": { "version": "1.0" }, "nodes": [ {} ], "meshes": [ {} ] }"""), "Save it as glTF 2.0");
        Wrong(File_("packed.gltf", """{ "asset": { "version": "2.0" }, "extensionsRequired": [ "KHR_draco_mesh_compression" ], "nodes": [ {} ], "meshes": [ {} ] }"""), "Save it again without compression");
        Wrong(File_("alone.gltf", """{ "asset": { "version": "2.0" }, "scenes": [ { "nodes": [0] } ], "nodes": [ { "mesh": 0 } ], "meshes": [ { "primitives": [ { "attributes": { "POSITION": 0 } } ] } ], "accessors": [ { "bufferView": 0, "componentType": 5126, "count": 3, "type": "VEC3" } ], "bufferViews": [ { "buffer": 0, "byteLength": 36 } ], "buffers": [ { "uri": "gone.bin", "byteLength": 36 } ] }"""), "gone.bin");
        Wrong(File_("text.gltf", "not at all"), "cannot be read");
        // Numbers of things that are not there: neither room nor time is spent on them.
        string many = File_("many.gltf", $$"""{ "asset": { "version": "2.0" }, "scenes": [ { "nodes": [0] } ], "nodes": [ { "mesh": 0 } ], "meshes": [ { "primitives": [ { "attributes": { "POSITION": 0 } } ] } ], "accessors": [ { "bufferView": 0, "componentType": 5126, "count": 4000000, "type": "VEC3" } ], "bufferViews": [ { "buffer": 0, "byteLength": 36 } ], "buffers": [ { "uri": "data:application/octet-stream;base64,{{Convert.ToBase64String(new byte[36])}}", "byteLength": 36 } ] }""");
        long before = GC.GetAllocatedBytesForCurrentThread();
        Wrong(many, "reach beyond the end");
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 8_000_000);
        using (var file = new BinaryWriter(File.Create(Path.Combine(_folder, "nothing.ply"))))
        {
            file.Write("ply\nformat binary_little_endian 1.0\nelement nothing 900000000000000000\nelement vertex 3\nproperty float x\nproperty float y\nproperty float z\nelement face 1\nproperty list uchar int vertex_indices\nend_header\n"u8);
            foreach (float v in new float[] { 0, 0, 0, 1, 0, 0, 0, 1, 0 }) file.Write(v);
            file.Write((byte)3);
            foreach (int p in new[] { 0, 1, 2 }) file.Write(p);
        }
        Assert.NotNull(SolidModels.Open(Path.Combine(_folder, "nothing.ply"), null, out _));
        // Cut in the middle, and with bytes turned round: never more than a message.
        byte[] house = File.ReadAllBytes(ModelSamples.House(_folder, inside: true)), pawn = File.ReadAllBytes(ModelSamples.Chess(_folder)), cup = File.ReadAllBytes(ModelSamples.Cup(_folder));
        string cut = Path.Combine(_folder, "cut.glb");
        File.WriteAllBytes(cut, house[..(house.Length / 2)]);
        Wrong(cut, "not complete");
        cut = Path.Combine(_folder, "cut.stl");
        File.WriteAllBytes(cut, pawn[..(pawn.Length / 2)]);
        Wrong(cut, "not complete");
        var chance = new Random(5);
        int shown = 0, refused = 0;
        foreach (var (bytes, ending) in new[] { (house, ".glb"), (pawn, ".stl"), (cup, ".ply") })
            for (int k = 0; k < 40; k++)
            {
                var some = (byte[])bytes.Clone();
                for (int n = 0; n < 6; n++) some[chance.Next(Math.Min(some.Length, 3000))] = (byte)chance.Next(256);
                string path = Path.Combine(_folder, $"turned{k}{ending}");
                File.WriteAllBytes(path, some);
                if (SolidModels.Open(path, null, out var wrong) is null) { refused++; Assert.StartsWith($"\"turned{k}{ending}\" cannot be", wrong!); } else shown++;
            }
        Assert.True(shown > 5 && refused > 5, $"{shown} shown, {refused} refused");
    }

    [Fact]
    public void Too_many_triangles_and_too_many_parts_are_told()
    {
        string path = Path.Combine(_folder, "huge.stl");
        using (var file = File.Create(path)) { file.Write(new byte[80]); file.Write(BitConverter.GetBytes(2_000_000)); file.SetLength(84 + 2_000_000L * 50); }
        Assert.Null(SolidModels.Open(path, null, out var wrong));
        Assert.Contains("2,000,000 triangles", wrong);
        var many = new StringBuilder("v 0 0 0\nv 1 0 0\nv 0 1 0\nv 5 5 5\n");
        for (int k = 0; k < 260; k++) many.Append($"o piece{k}\nf 1 2 3\n");
        many.Append("o large\nf 1 2 3\nf 1 2 4\nf 2 3 4\n");
        var m = Open(File_("many.obj", many.ToString()));
        Assert.Equal(SolidModels.MostParts, m.Parts.Count);
        Assert.Contains("large", m.Parts.Select(p => p.Name));
        Assert.Equal(263, m.Triangles);
        Assert.Contains("261 parts", Assert.Single(m.Notes));
        // A picture that is not there is told, and the model is shown without it.
        File_("bare.mtl", "newmtl red\nKd 1 0 0\nmap_Kd C:\\somewhere\\else\\red.png\n");
        var bare = Open(File_("bare.obj", "mtllib bare.mtl\nv 0 0 0\nv 1 0 0\nv 0 1 0\nusemtl red\nf 1 2 3\n"));
        Assert.Contains("red.png", Assert.Single(bare.Notes));
        Assert.Equal("#FF0000", bare.Parts[0].Pieces[0].Material.Color);
    }
}
