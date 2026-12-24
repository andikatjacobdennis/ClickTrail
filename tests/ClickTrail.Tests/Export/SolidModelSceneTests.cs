using System.IO;
using ClickTrail.Core.Video;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests;

/// <summary>Scenes with models from files, words as shapes, surfaces, looks and shader files: where things are, what steps do to them, their problems, and all of it drawn.</summary>
public sealed class SolidModelSceneTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "ClickTrail.Tests", "models-" + Guid.NewGuid().ToString("N"));
    public SolidModelSceneTests() => Directory.CreateDirectory(_folder);
    public void Dispose() { try { Directory.Delete(_folder, true); } catch (IOException) { } }

    private static string P(string path) => path.Replace('\\', '/');
    private static string Scene(string solid, double seconds = 5, string title = "In space") => $$"""{ "kind": "solid", "title": "{{title}}", "seconds": {{seconds}}, "solid": {{solid}} }""";
    private static SolidWorld World(string solid, double seconds = 8) => FamilyCheck.Plan(Scene(solid, seconds)).Sheet.Figures.Single(f => f.World is not null).World!;

    /// <summary>The corners of a box round a part, as it stands.</summary>
    private static (V3 Low, V3 High) Box(params SolidPart[] parts)
    {
        V3 low = new(1e9, 1e9, 1e9), high = new(-1e9, -1e9, -1e9);
        foreach (var p in parts)
            for (int i = 0; i < p.Mesh.Points.Length; i += SolidMesh.Stride)
            {
                var q = p.At.Of(new V3(p.Mesh.Points[i], p.Mesh.Points[i + 1], p.Mesh.Points[i + 2]));
                (low, high) = (new(Math.Min(low.X, q.X), Math.Min(low.Y, q.Y), Math.Min(low.Z, q.Z)), new(Math.Max(high.X, q.X), Math.Max(high.Y, q.Y), Math.Max(high.Z, q.Z)));
            }
        return (low, high);
    }
    private static V3 Middle(SolidPart p) { var (a, b) = Box(p); return (a + b) / 2; }

    [Fact]
    public void A_model_stands_on_the_ground_as_large_as_it_is_told()
    {
        foreach (var (file, size) in new[] { (ModelSamples.House(_folder), 3.0), (ModelSamples.Chess(_folder), 2.0), (ModelSamples.Cup(_folder), 1.5), (ModelSamples.Gear(_folder), 2.6) })
        {
            var f = World($$"""{ "shapes": [{ "shape": "model", "file": "{{P(file)}}", "size": {{size}} }] }""").At(0.5);
            var (low, high) = Box(f.Parts.ToArray());
            var all = high - low;
            Assert.Equal(size, Math.Max(all.X, Math.Max(all.Y, all.Z)), 3);
            Assert.Equal(f.Ground!.Level, low.Z, 3);
            Assert.True(Math.Abs(low.X + high.X) < 0.01 && Math.Abs(low.Y + high.Y) < 0.01, $"{Path.GetFileName(file)} stands in the middle: {low} to {high}");
        }
        // A pawn stands on its foot: the wide end is below.
        var pawn = World($$"""{ "shapes": [{ "shape": "model", "file": "{{P(ModelSamples.Chess(_folder))}}" }] }""").At(0.5).Parts.Single();
        double Wide(double from, double to) { var (l, h) = (pawn.Mesh.Low.Z, pawn.Mesh.High.Z); double most = 0; for (int i = 0; i < pawn.Mesh.Points.Length; i += SolidMesh.Stride) { double z = (pawn.Mesh.Points[i + 2] - l) / (h - l); if (z >= from && z <= to) most = Math.Max(most, Math.Abs(pawn.Mesh.Points[i])); } return most; }
        Assert.True(Wide(0, 0.2) > Wide(0.8, 1) * 1.3);
    }

    [Fact]
    public void Its_parts_are_lit_painted_moved_hidden_and_taken_apart_by_their_names()
    {
        var file = P(ModelSamples.House(_folder));
        int Of(string name) => ModelSamples.HouseParts.ToList().IndexOf(name);
        var w = World($$"""
            { "shapes": [{ "shape": "model", "file": "{{file}}", "name": "house", "size": 3 }],
              "steps": [{ "at": 1, "lit": ["roof", "window left"] }, { "at": 2, "lit": [], "paint": { "roof": "#FF0000" } }, { "at": 3, "explode": { "house": 1 }, "seconds": 1 }, { "at": 4.5, "explode": { "house": 0 }, "seconds": 0.5 },
                        { "at": 5.2, "shift": { "door": [0, -1, 0] }, "seconds": 0.5 }, { "at": 6, "hide": "chimney", "seconds": 0.5 }] }
            """, 9);
        var first = w.At(0.9);
        Assert.Equal(6, first.Parts.Count);
        Assert.All(first.Parts, p => Assert.True(p.Lit < 1e-6 && p.Quiet < 1e-6));
        var lit = w.At(1.9);
        Assert.Equal(new[] { "roof", "window_left" }, ModelSamples.HouseParts.Where(n => lit.Parts[Of(n)].Lit > 0.9));
        Assert.Equal(4, lit.Parts.Count(p => p.Quiet > 0.9 && p.Lit < 0.1));
        Assert.All(w.At(2.9).Parts, p => Assert.True(p.Lit < 0.01 && p.Quiet < 0.01));
        Assert.Equal(("#FF0000", 1.0), (w.At(2.95).Parts[Of("roof")].Color.To, w.At(2.95).Parts[Of("roof")].Color.Share));
        // Apart: every part is further from the middle of the house, the roof straight above, the door before it.
        var (whole, apart) = (w.At(2.95), w.At(4.3));
        V3 By(string name) => Middle(apart.Parts[Of(name)]) - Middle(whole.Parts[Of(name)]);
        Assert.True(By("roof").Z > 0.3 && Math.Abs(By("roof").X) < 0.05, $"the roof goes up: {By("roof")}");
        Assert.True(By("door").Y < -0.3, $"the door comes to the front: {By("door")}");
        Assert.True(By("window_left").X < By("window_right").X - 0.2, "the windows go apart");
        for (int a = 0; a < 6; a++) for (int b = a + 1; b < 6; b++) Assert.True((Middle(apart.Parts[a]) - Middle(apart.Parts[b])).Length > (Middle(whole.Parts[a]) - Middle(whole.Parts[b])).Length - 1e-6, $"{ModelSamples.HouseParts[a]} and {ModelSamples.HouseParts[b]}");
        for (int k = 0; k < 6; k++) Assert.True((Middle(w.At(5.1).Parts[k]) - Middle(whole.Parts[k])).Length < 1e-6, "together again");
        Assert.Equal(-1, (Middle(w.At(5.9).Parts[Of("door")]) - Middle(whole.Parts[Of("door")])).Y, 3);
        Assert.True(w.At(7).Parts.Count == 5 || w.At(7).Parts[Of("chimney")].Opacity < 0.001, "the chimney is gone");
    }

    [Fact]
    public void A_line_builds_a_shape_and_settings_move()
    {
        var w = World("""{ "shapes": [{ "shape": "cube", "name": "a" }, { "shape": "sphere", "name": "b", "glow": 0.5 }], "steps": [{ "at": 1, "build": "a", "seconds": 2, "ease": "line" }, { "at": 4, "set": { "b": { "glow": 2 } }, "seconds": 1, "ease": "line" }] }""");
        Assert.Single(w.At(0.8).Parts);
        var half = w.At(2).Parts;
        Assert.Equal(2, half.Count);
        var scan = half.Select(p => p.Dress?.Scan).OfType<SolidScan>().Single();
        var (low, high) = Box(half.Single(p => p.Dress?.Scan is not null));
        Assert.InRange((scan.Level - low.Z) / (high.Z - low.Z), 0.35, 0.65);
        Assert.All(w.At(3.6).Parts, p => Assert.Null(p.Dress?.Scan));
        double Glow(double t) => w.At(t).Parts.Max(p => p.Dress?.GlowStrength ?? 0);
        Assert.Equal(0.5, Glow(3.9), 4);
        Assert.Equal(1.25, Glow(4.5), 2);
        Assert.Equal(2, Glow(5.2), 4);
        Assert.True(w.At(1).Glow > 0, "what glows is seen to glow without being told");
        Assert.Equal(0, World("""{ "shapes": [{ "shape": "cube" }] }""").At(1).Glow);
    }

    [Fact]
    public void Words_become_shapes_letter_by_letter()
    {
        // "HI" in bold, plain letters: an I is a box; an O has a hole.
        var w = World("""{ "shapes": [{ "shape": "text", "text": "HI O", "size": [2, 0.5], "bevel": 0 }] }""");
        var parts = w.At(0.5).Parts;
        Assert.Equal(3, parts.Count);
        var boxes = parts.Select(p => Box(p)).ToList();
        Assert.Equal(2, boxes[1].High.Z - boxes[1].Low.Z, 2);
        Assert.Equal(0.5, boxes[1].High.Y - boxes[1].Low.Y, 3);
        Assert.True(boxes[0].High.X < boxes[1].Low.X && boxes[1].High.X < boxes[2].Low.X, "from left to right");
        double Share(int k) { var b = boxes[k].High - boxes[k].Low; return parts[k].Mesh.Volume * Math.Pow(parts[k].At.Of(new V3(1, 0, 0)).To(parts[k].At.Of(V3.Zero), 0).Length > 0 ? (parts[k].At.Of(new V3(1, 0, 0)) - parts[k].At.Of(V3.Zero)).Length : 1, 3) / (b.X * b.Y * b.Z); }
        Assert.Equal(1, Share(1), 2);
        Assert.InRange(Share(2), 0.35, 0.72);
        Assert.InRange(Share(0), 0.35, 0.85);
        // One by one; and a word of several is lit as a whole.
        var one = World("""{ "shapes": [{ "shape": "text", "text": "Binary Search", "name": "title", "letters": "one by one" }], "steps": [{ "at": 4, "lit": "word 2" }] }""");
        double Seen(double t) => one.At(t).Parts.Sum(p => p.Opacity);
        Assert.True(Seen(0.05) < 2 && Seen(0.6) > Seen(0.2) && Seen(3.5) > 11.99, $"{Seen(0.05):0.0}, {Seen(0.6):0.0}, {Seen(3.5):0.0}");
        var lit = one.At(5).Parts;
        Assert.Equal(12, lit.Count);
        Assert.All(lit.Take(6), p => Assert.True(p.Quiet > 0.9));
        Assert.All(lit.Skip(6), p => Assert.True(p.Lit > 0.9));
        // Letters that change with their neighbours stay together as a word.
        var joined = World("""{ "shapes": [{ "shape": "text", "text": "سلام दोस्त" }] }""").At(0.5).Parts;
        Assert.Equal(2, joined.Count);
        Assert.False(SolidLetters.Has("No Such Font 77"));
    }

    [Theory]
    [InlineData("""{ "shapes": [{ "shape": "model" }] }""", "needs its \"file\"")]
    [InlineData("""{ "shapes": [{ "shape": "model", "file": "FOLDER/none.obj" }] }""", "none.obj")]
    [InlineData("""{ "shapes": [{ "shape": "model", "file": "FOLDER/house.gltf", "up": "x" }] }""", "\"up\" is \"y\" or \"z\"")]
    [InlineData("""{ "shapes": [{ "shape": "model", "file": "FOLDER/house.gltf", "cut": "front" }] }""", "cannot be cut open")]
    [InlineData("""{ "shapes": [{ "shape": "model", "file": "FOLDER/house.gltf" }], "steps": [{ "lit": "chimny" }] }""", "chimney")]
    [InlineData("""{ "shapes": [{ "shape": "cube" }], "steps": [{ "explode": { "cube": 1 } }] }""", "cube")]
    [InlineData("""{ "shapes": [{ "shape": "cube", "file": "FOLDER/bricks.png" }] }""", "a picture on a shape is its \"texture\"")]
    [InlineData("""{ "shapes": [{ "shape": "cube", "texture": "bricks" }] }""", "did you mean \"brick\"")]
    [InlineData("""{ "shapes": [{ "shape": "cube", "texture": "FOLDER/none.png" }] }""", "was not found")]
    [InlineData("""{ "shapes": [{ "shape": "cube", "texture": "FOLDER/words.png" }] }""", "is no PNG or JPEG")]
    [InlineData("""{ "shapes": [{ "shape": "cube", "texture": { "pattern": "brick", "tile": 2, "size": 1 } }] }""", "give one of them")]
    [InlineData("""{ "shapes": [{ "shape": "text" }] }""", "\"text\" says which words")]
    [InlineData("""{ "shapes": [{ "shape": "text", "text": "Hello", "bevel": 0.5 }] }""", "0.06 of the height")]
    [InlineData("""{ "shapes": [{ "shape": "text", "text": "Hello", "font": "No Such Font 77" }] }""", "is not on this computer")]
    [InlineData("""{ "shapes": [{ "shape": "cube", "glow": 9 }] }""", "5 is the most")]
    [InlineData("""{ "around": "kitchen", "shapes": [{ "shape": "cube" }] }""", "studio")]
    [InlineData("""{ "around": "studio", "look": "flat", "shapes": [{ "shape": "cube" }] }""", "has no such light")]
    [InlineData("""{ "shapes": [{ "shape": "cube", "shader": "FOLDER/none.hlsl" }] }""", "was not found")]
    [InlineData("""{ "shapes": [{ "shape": "cube", "shader": "FOLDER/ok.hlsl", "texture": "wood" }] }""", "the shader makes the colours itself")]
    [InlineData("""{ "shapes": [{ "shape": "cube", "shader": "FOLDER/bad.hlsl" }] }""", "\"bad.hlsl\", line 3")]
    [InlineData("""{ "shapes": [{ "shape": "cube", "shader": "FOLDER/ok.hlsl" }], "steps": [{ "set": { "cube": { "Sped": 2 } } }] }""", "did you mean \"Speed\"")]
    [InlineData("""{ "shapes": [{ "shape": "cube", "shader": "FOLDER/ok.hlsl" }], "steps": [{ "set": { "cube": { "Speed": 9 } } }] }""", "goes from 0 to 5")]
    [InlineData("""{ "shapes": [{ "shape": "cube" }], "steps": [{ "build": "cone" }] }""", "cone")]
    public void What_is_wrong_is_said(string solid, string says)
    {
        ModelSamples.House(_folder);
        File.WriteAllText(Path.Combine(_folder, "words.png"), "these are words");
        File.WriteAllText(Path.Combine(_folder, "ok.hlsl"), ShaderFile.Sample);
        File.WriteAllText(Path.Combine(_folder, "bad.hlsl"), "float4 Surface(float2 at)\n{\n    return Colour;\n}\n");
        FamilyCheck.Wrong(Scene(solid.Replace("FOLDER", P(_folder), StringComparison.Ordinal), 4), says);
    }

    [Fact]
    public async Task Models_are_drawn() => await FamilyCheck.AllAsync(new[]
    {
        Scene($$"""{ "shapes": [{ "shape": "model", "file": "{{P(ModelSamples.House(_folder))}}", "name": "house", "size": 3 }], "steps": [{ "at": 1, "lit": "roof", "note": "The roof keeps the rain out." }, { "at": 2.2, "explode": { "house": 1 }, "lit": [] }, { "at": 3.8, "paint": { "roof": "#B91C1C" } }] }""", 6, "A small house"),
        Scene($$"""{ "shapes": [{ "shape": "model", "file": "{{P(ModelSamples.Gear(_folder))}}", "label": "Gear" }, { "shape": "model", "file": "{{P(ModelSamples.Chess(_folder))}}", "label": "Pawn" }, { "shape": "model", "file": "{{P(ModelSamples.Cup(_folder))}}", "label": "Cup" }], "steps": [{ "at": 1, "turn": { "gear": [0, 40, 0] } }] }"""),
        Scene($$"""{ "shapes": [{ "shape": "model", "file": "{{P(ModelSamples.House(_folder, inside: true))}}" }], "steps": [{ "at": 0.6, "build": "house", "seconds": 2 }] }"""),
    }, uprightToo: true);

    [Fact]
    public async Task Surfaces_and_looks_are_drawn()
    {
        var (bricks, high) = ModelSamples.Bricks(_folder);
        File.WriteAllText(Path.Combine(_folder, "ok.hlsl"), ShaderFile.Sample);
        await FamilyCheck.AllAsync(new[]
        {
            Scene($$"""{ "shapes": [{ "shape": "cube", "texture": "{{P(bricks)}}" }, { "shape": "cylinder", "texture": { "file": "{{P(bricks)}}", "bump": "{{P(high)}}", "tile": [2, 1] } }, { "shape": "sphere", "texture": { "normal": "{{P(ModelSamples.Bumps(_folder))}}", "tile": 3 } }], "steps": [{ "at": 1, "turn": { "cube": 60 } }] }"""),
            Scene("""{ "shapes": [{ "shape": "cube", "texture": "wood" }, { "shape": "sphere", "texture": "marble" }, { "shape": "cylinder", "texture": { "pattern": "stripes", "colors": ["c2", "#FFFFFF"], "turn": 45 } }], "steps": [{ "at": 1, "lit": "sphere" }] }"""),
            Scene($$"""{ "look": "realistic", "around": { "file": "{{P(ModelSamples.Room(_folder))}}", "turn": 30 }, "shapes": [{ "shape": "sphere", "material": "metal" }, { "shape": "cube" }], "steps": [{ "at": 1, "turn": { "cube": 45 } }] }"""),
            Scene("""{ "look": "cartoon", "shapes": [{ "shape": "torus" }, { "shape": "cone", "color": "c3" }], "steps": [{ "at": 1, "turn": { "torus": [70, 0, 0] } }] }"""),
            Scene("""{ "shapes": [{ "shape": "sphere", "color": "#F5C23D", "glow": 0.4 }, { "shape": "cube" }], "steps": [{ "at": 1, "set": { "sphere": { "glow": 2 } } }] }"""),
            Scene("""{ "shapes": [{ "shape": "box", "size": [3, 0.3, 2], "material": "frosted", "at": [0, -1] }, { "shape": "sphere", "at": [0, 1.5] }], "steps": [{ "at": 1, "move": { "sphere": [1.6, 1.5] } }] }"""),
            Scene("""{ "shapes": [{ "shape": "box", "size": [4, 3, 0.6], "material": "water", "ripples": 0.8 }], "steps": [{ "at": 1, "camera": { "circle": 20 } }] }"""),
            Scene("""{ "shapes": [{ "shape": "server", "material": "hologram", "color": "#38BDF8" }], "steps": [{ "at": 1, "turn": { "server": 60 } }] }"""),
            Scene($$"""{ "shapes": [{ "shape": "sphere", "shader": { "file": "{{P(Path.Combine(_folder, "ok.hlsl"))}}", "values": { "Speed": 2, "Second": "c4" } } }], "steps": [{ "at": 1, "set": { "sphere": { "Speed": 0, "Second": "#00FF00" } } }] }"""),
            Scene("""{ "look": "realistic", "around": "studio", "shapes": [{ "shape": "text", "text": "Binary Search", "material": "metal", "letters": "one by one" }], "steps": [{ "at": 3, "camera": { "circle": 25 } }] }""", 6),
        });
    }

    [Fact]
    public void What_a_scene_shows_is_said_for_those_who_cannot_see_it()
    {
        string Said(string solid) => new SolidFamily().Describe(FamilyCheck.Read(Scene(solid)).Scenes[0]) ?? "";
        var house = Said($$"""{ "shapes": [{ "shape": "model", "file": "{{P(ModelSamples.House(_folder))}}" }] }""");
        Assert.Contains("a model of house with the parts walls, roof, door, chimney, window left and window right", house, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Binary Search", Said("""{ "shapes": [{ "shape": "text", "text": "Binary Search" }] }"""), StringComparison.Ordinal);
        Assert.Contains("wood", Said("""{ "shapes": [{ "shape": "cube", "texture": "wood" }] }"""), StringComparison.Ordinal);
        var told = SolidModelTold.Of(ModelSamples.House(_folder), null, out _)!;
        foreach (var part in ModelSamples.HouseParts) Assert.Contains("\n  " + part, told, StringComparison.Ordinal);
        Assert.Contains("80 triangles", told, StringComparison.Ordinal);
        Assert.Contains("bricks.png", told, StringComparison.Ordinal);
        Assert.Null(SolidModelTold.Of(Path.Combine(_folder, "none.obj"), null, out var wrong));
        Assert.NotNull(wrong);
    }

    [Fact]
    public void A_model_goes_with_its_video_together_with_the_files_beside_it()
    {
        var house = ModelSamples.House(_folder);
        var (bricks, _) = ModelSamples.Bricks(_folder);
        var path = Path.Combine(_folder, "video.json");
        File.WriteAllText(path, $$"""{ "schema": "clicktrail.video.v1", "scenes": [ {{Scene("""{ "shapes": [{ "shape": "model", "file": "house.gltf" }, { "shape": "cube", "texture": "bricks.png" }] }""")}} ] }""");
        var c = VideoComposition.FromFile(path);
        Assert.Equal(new[] { NamedFileKind.Model, NamedFileKind.Picture }, CompositionFiles.Of(c).Select(f => f.Kind));
        var (to, missing) = (Path.Combine(_folder, "collected"), new List<NamedFile>());
        CompositionFiles.Collect(c, to, "video.json", missing);
        Assert.Empty(missing);
        var there = VideoComposition.FromFile(Path.Combine(to, "video.json"));
        Assert.Empty(there.Validate());
        var model = SolidModels.Open(there.Scenes[0].Solid!.Shapes[0].File!, null, out var wrong);
        Assert.True(model is not null, wrong);
        Assert.All(model!.Beside, b => Assert.StartsWith(Path.GetFullPath(to), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase));
        Assert.True(model.Beside.Count >= 2, "its points and its picture");
    }

    [Fact]
    public void Another_file_is_another_picture()
    {
        var file = ModelSamples.Picture(_folder, "one.png", 32, 32, (x, _) => (x, 0, 0));
        string solid = $$"""{ "shapes": [{ "shape": "cube", "texture": "{{P(file)}}" }] }""";
        var first = World(solid).At(1).Signature();
        Assert.Equal(first, World(solid).At(1).Signature());
        ModelSamples.Picture(_folder, "one.png", 32, 32, (x, _) => (0, x, 0));
        File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddSeconds(3));
        Assert.NotEqual(first, World(solid).At(1).Signature());
        var gear = ModelSamples.Gear(_folder);
        string whole = $$"""{ "shapes": [{ "shape": "model", "file": "{{P(gear)}}" }] }""";
        var was = World(whole).At(1).Signature();
        File.AppendAllText(gear, "\nv 0 0 9\nv 1 0 9\nv 0 1 9\nf -1 -2 -3\n");
        File.SetLastWriteTimeUtc(gear, DateTime.UtcNow.AddSeconds(3));
        Assert.NotEqual(was, World(whole).At(1).Signature());
    }
}
