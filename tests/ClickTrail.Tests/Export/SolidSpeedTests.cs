using System.IO;
using ClickTrail.Core.Video;
using ClickTrail.Windows;
using Xunit;
using Xunit.Abstractions;

namespace ClickTrail.Tests;

/// <summary>How long a picture takes: only run by hand (CT_SPEED names the file the times are written to, CT_MODELS the folder with the sample files, CT_SPEED_OF words of those to be measured, with | between them).</summary>
public class SolidSpeedTests
{
    [Fact]
    public void How_long_a_picture_takes()
    {
        if (Environment.GetEnvironmentVariable("CT_SPEED") is not { Length: > 0 } file) return;
        SolidPainter.Quick = false;
        var inks = new FigureInks("#FFFFFF", "#2563EB", true);
        var lines = new List<string>();
        var cases = new List<(string Name, string Json)>
        {
            ("four shapes", """{ "shapes": [{ "shape": "cube" }, { "shape": "sphere" }, { "shape": "cone" }, { "shape": "cylinder" }] }"""),
            ("mirror, blur, metal and glass", """{ "ground": "mirror", "camera": { "blur": 0.4 }, "shapes": [{ "shape": "cube", "material": "metal" }, { "shape": "sphere", "material": "glass" }, { "shape": "torus", "clear": 0.4 }] }"""),
        };
        if (Environment.GetEnvironmentVariable("CT_MODELS") is { Length: > 0 } models)
        {
            string In(string name) => Path.Combine(models, name).Replace('\\', '/');
            const string Four = """[{ "shape": "cube" }, { "shape": "sphere" }, { "shape": "cone" }, { "shape": "cylinder" }]""";
            File.WriteAllText(In("speed.hlsl"), ShaderFile.Sample);
            foreach (string big in new[] { "hills-50000.ply", "hills-500000.ply" })
            {
                long from = System.Diagnostics.Stopwatch.GetTimestamp();
                Assert.NotNull(SolidModels.Open(In(big), null, out _));
                lines.Add($"reading {big}: {System.Diagnostics.Stopwatch.GetElapsedTime(from).TotalMilliseconds:0} ms");
            }
            cases.AddRange(new[]
            {
                ("a model of 50,000 triangles", $$"""{ "shapes": [{ "shape": "model", "file": "{{In("hills-50000.ply")}}", "size": 5 }] }"""),
                ("a model of 500,000 triangles", $$"""{ "shapes": [{ "shape": "model", "file": "{{In("hills-500000.ply")}}", "size": 5 }] }"""),
                ("pictures, bumps and patterns", $$"""{ "shapes": [{ "shape": "cube", "texture": "{{In("bricks.png")}}" }, { "shape": "sphere", "texture": { "file": "{{In("bricks.png")}}", "bump": "{{In("bricks-height.png")}}" } }, { "shape": "cone", "texture": "wood" }, { "shape": "cylinder", "texture": "marble" }] }"""),
                ("light from a room", $$"""{ "around": "window", "look": "realistic", "shapes": {{Four}} }"""),
                ("cartoon", $$"""{ "look": "cartoon", "shapes": {{Four}} }"""),
                ("sketch", $$"""{ "look": "sketch", "shapes": {{Four}} }"""),
                ("glow", """{ "shapes": [{ "shape": "cube" }, { "shape": "sphere", "glow": 1 }, { "shape": "cone" }, { "shape": "cylinder" }] }"""),
                ("frosted glass", """{ "shapes": [{ "shape": "cube" }, { "shape": "sphere", "material": "frosted" }, { "shape": "cone" }, { "shape": "cylinder" }] }"""),
                ("water with waves", """{ "shapes": [{ "shape": "box", "material": "water", "ripples": 1, "size": [4, 3, 0.7], "at": [0, 0, 0.35] }, { "shape": "sphere", "at": [0, 0, 0.8] }] }"""),
                ("hologram", """{ "shapes": [{ "shape": "cube" }, { "shape": "sphere", "material": "hologram" }, { "shape": "cone" }, { "shape": "cylinder" }] }"""),
                ("being built", $$"""{ "shapes": {{Four}}, "steps": [{ "at": 0.1, "seconds": 0.8, "build": ["cube", "sphere"] }] }"""),
                ("a shader of one's own", $$"""{ "shapes": [{ "shape": "cube" }, { "shape": "sphere", "shader": "{{In("speed.hlsl")}}" }, { "shape": "cone" }, { "shape": "cylinder" }] }"""),
                ("a title with depth", """{ "look": "realistic", "around": "studio", "shapes": [{ "shape": "text", "text": "Binary Search", "material": "metal" }] }"""),
            });
        }
        if (Environment.GetEnvironmentVariable("CT_SPEED_OF") is { Length: > 0 } only) cases.RemoveAll(c => !only.Split('|').Any(o => c.Name.Contains(o, StringComparison.OrdinalIgnoreCase)));
        foreach (var (name, json) in cases)
        {
            var solid = System.Text.Json.JsonSerializer.Deserialize<Solid>(json, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web) { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter(System.Text.Json.JsonNamingPolicy.KebabCaseLower) } })!;
            long planned = System.Diagnostics.Stopwatch.GetTimestamp();
            var plan = (FigurePlan)new SolidFamily().Plan(new Scene { Kind = SceneKind.Solid, Solid = solid }, PlanInput.Silent);
            if (name.Contains("triangles", StringComparison.Ordinal)) lines.Add($"{name}: planned in {System.Diagnostics.Stopwatch.GetElapsedTime(planned).TotalMilliseconds:0} ms");
            var frame = plan.Sheet.Figures.First(f => f.World is not null).World!.At(0.5);
            foreach (var (software, w, h) in new[] { (false, 1920, 1080), (false, 1280, 720), (true, 640, 360), (true, 1920, 1080) })
            {
                if (software && w > 640 && cases.IndexOf((name, json)) > 4) continue;
                SolidPainter.SoftwareOnly = software;
                for (int k = 0; k < (software ? 1 : 2); k++) SolidPainter.Picture(frame, w, h, inks, h / 1080.0);
                double best = double.MaxValue;
                for (int k = 0; k < (software ? 1 : 12); k++) { SolidPainter.Picture(frame, w, h, inks, h / 1080.0); best = Math.Min(best, SolidPainter.Last.Seconds); }
                lines.Add($"{name}: {(SolidPainter.Last.Software ? "software" : "graphics")} {w}x{h}: {best * 1000:0} ms");
                File.WriteAllLines(file, lines);
            }
        }
        File.WriteAllLines(file, lines);
        SolidPainter.SoftwareOnly = false;
    }
}
