using System.IO;
using ClickTrail.Core.Video;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests;

/// <summary>How long a picture of a figure takes, piece by piece: only run by hand (CT_FIGURE_SPEED names the file the times are written to).</summary>
public class SolidCharacterSpeedTests
{
    [Fact]
    public void How_long_a_figure_takes()
    {
        if (Environment.GetEnvironmentVariable("CT_FIGURE_SPEED") is not { Length: > 0 } file) return;
        SolidPainter.Quick = false;
        var inks = new FigureInks("#FFFFFF", "#2563EB", true);
        var lines = new List<string>();
        void Say(string line) { lines.Add(line); File.WriteAllLines(file, lines); }
        static double Ms(long from) => System.Diagnostics.Stopwatch.GetElapsedTime(from).TotalMilliseconds;
        var f = FigureOwn.Of(FigureBuild.Grown);
        Say($"triangles: {string.Join(", ", f.Parts.Select(p => $"{p.Slot} {p.Mesh.Faces.Length / 3}"))}, in all {f.Parts.Sum(p => p.Mesh.Faces.Length / 3)}");
        double turn = 0;
        List<SolidPart> Now(int figures)
        {
            var all = new List<SolidPart>();
            for (int k = 0; k < figures; k++)
            {
                var pose = new FigurePose { Hips = new(k * 0.9 - (figures - 1) * 0.45, 0, f.Bones.HipsHigh) };
                pose[FigureBone.UpperArmL] = SolidTurn.About(V3.Away, -(turn += 0.7) % 60);
                all.AddRange(SolidCharacterLookTests.Parts(f, pose, 1));
            }
            return all;
        }
        foreach (int figures in new[] { 1, 2 })
            foreach (var (software, w, h) in new[] { (false, 1920, 1080), (false, 1280, 720), (true, 640, 360), (true, 1920, 1080) })
            {
                SolidPainter.SoftwareOnly = software;
                double posed = double.MaxValue, bent = double.MaxValue, whole = double.MaxValue, inside = double.MaxValue;
                for (int k = 0; k < (software ? 2 : 14); k++)
                {
                    long from = System.Diagnostics.Stopwatch.GetTimestamp();
                    var parts = Now(figures);
                    double one = Ms(from);
                    from = System.Diagnostics.Stopwatch.GetTimestamp();
                    foreach (var p in parts) _ = p.Mesh.Points.Length;
                    double two = Ms(from);
                    var frame = SolidCharacterLookTests.Frame(parts, new(0, 0, 0.85), 20, 6, 6);
                    from = System.Diagnostics.Stopwatch.GetTimestamp();
                    SolidPainter.Picture(frame, w, h, inks, h / 1080.0);
                    double three = Ms(from);
                    if (k == 0) continue;
                    (posed, bent, whole, inside) = (Math.Min(posed, one), Math.Min(bent, two), Math.Min(whole, three), Math.Min(inside, SolidPainter.Last.Seconds * 1000));
                }
                Say($"{figures} figure(s), {(SolidPainter.Last.Software ? "software" : "graphics")} {w}x{h}: posed {posed:0.0} ms, bent {bent:0.0} ms, painted {whole:0} ms (of it {inside:0} inside)");
            }
        SolidPainter.SoftwareOnly = false;
        // Whole scenes: what is worked out before the first picture, and then thirty pictures in a row.
        foreach (var (name, scene, start) in new[]
        {
            ("a walk", """{ "characters": { "ann": { "at": [-1, 0] } }, "steps": [{ "do": "walk", "to": [1, 0] }] }""", 1.5),
            ("a run in a cape", """{ "characters": { "ann": { "at": [-1.5, 0], "wears": ["cape"] } }, "steps": [{ "do": "run", "to": [1.5, 0] }] }""", 1.5),
            ("a walk with the dog, ponytail and scarf", """{ "characters": { "ann": { "at": [-1.5, 0.4], "hair": "ponytail", "wears": ["scarf"] }, "rex": { "rig": "sample:dog", "at": [-1.2, -0.5], "facing": "right" } }, "steps": [{ "do": "walk", "to": [0.3, 0.4] }, { "together": true, "who": "rex", "do": "walk", "to": [0.7, -0.5] }] }""", 1.5),
            ("two dance, ponytail and skirt", """{ "characters": { "ben": { "at": [-0.9, 0] }, "ann": { "at": [0.5, 0], "hair": "ponytail", "wears": ["skirt"] } }, "steps": [{ "do": "dance", "target": "ann", "seconds": 8 }] }""", 5),
            ("a fall", """{ "characters": { "ann": { } }, "steps": [{ "do": "fall" }, { "do": "stand" }] }""", 2),
            ("a soft cube and a soft ball", """{ "shapes": [{ "shape": "cube", "size": 1, "soft": 0.8, "name": "a", "at": [-1, 0] }, { "shape": "sphere", "size": 0.5, "soft": 0.6, "at": [1, 0] }], "steps": [{ "move": { "a": [-0.4, 0] } }] }""", 1.5),
        })
        {
            long from = System.Diagnostics.Stopwatch.GetTimestamp();
            var stage = SolidCharacterDoingTests.Play(scene, null, 12).Stage;
            double plan = Ms(from);
            var world = stage.Sheet.Figures.Select(f => f.World).First(w => w is not null)!;
            from = System.Diagnostics.Stopwatch.GetTimestamp();
            _ = world.At(start).Signature();
            double first = Ms(from), told = 0, drawn = 0;
            for (int k = 0; k < 30; k++)
            {
                from = System.Diagnostics.Stopwatch.GetTimestamp();
                var frame = world.At(start + 0.01 + k / 30.0);
                _ = frame.Signature();
                told += Ms(from);
                from = System.Diagnostics.Stopwatch.GetTimestamp();
                SolidPainter.Picture(frame, 1920, 1080, inks, 1);
                if (k > 0) drawn += Ms(from);
            }
            if (Environment.GetEnvironmentVariable("CT_FIGURE_PARTS") is { Length: > 0 })
            {
                // What each part costs: the picture without it.
                double Costs(Func<SolidPart, int, bool> stays, int run)
                {
                    double all = 0;
                    for (int k = 0; k < 8; k++)
                    {
                        var frame = world.At(start + 0.001 * run + 0.0071 + k / 30.0);
                        var other = typeof(object).GetMethod("MemberwiseClone", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(frame, null)!;
                        typeof(SolidFrame).GetProperty(nameof(SolidFrame.Parts))!.SetValue(other, frame.Parts.Where(stays).ToList());
                        frame = (SolidFrame)other;
                        from = System.Diagnostics.Stopwatch.GetTimestamp();
                        SolidPainter.Picture(frame, 1920, 1080, inks, 1);
                        if (k > 1) all += Ms(from);
                    }
                    return all / 6;
                }
                var parts = world.At(start).Parts;
                Say($"   all {Costs((_, _) => true, 0):0} ms, none {Costs((_, _) => false, 1):0} ms; alone: {string.Join(", ", Enumerable.Range(0, parts.Count).Select(k => $"{parts[k].Mesh.Key.Split(' ')[0]} {parts[k].Mesh.Faces.Length / 3} {Costs((_, i) => i == k, 2 + k):0}"))}");
            }
            Say($"{name}: planned {plan:0} ms, first moment {first:0} ms, then each described {told / 30:0.0} ms and painted 1920x1080 {drawn / 29:0} ms ({(SolidPainter.Last.Software ? "software" : "graphics")})");
        }
    }
}
