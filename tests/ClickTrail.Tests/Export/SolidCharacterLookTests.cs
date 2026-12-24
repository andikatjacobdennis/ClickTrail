using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Video;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests;

/// <summary>Pictures of our own figure to look at: only run by hand (CT_FIGURE names the folder they are written to).</summary>
public class SolidCharacterLookTests
{
    private static readonly FigureInks White = new("#FFFFFF", "#2563EB", true);

    internal static List<SolidPart> Parts(SolidFigure f, FigurePose pose, double scale, IReadOnlyDictionary<string, double>? shapes = null, Action<FigurePlaces, Placing[]>? more = null)
    {
        var at = f.Bones.Place(pose, scale);
        var joints = f.Bones.Joints(at);
        // Open eyes.
        foreach (var (name, turn) in new[] { ("lidUpL", -35.0), ("lidUpR", -35.0), ("lidLowL", 21.0), ("lidLowR", 21.0) })
            if (f.Faces.Joints.TryGetValue(name, out int j)) joints[j] = joints[j].After(Placing.Turned(V3.Right, turn));
        more?.Invoke(at, joints);
        var meshes = f.Posed(joints, shapes);
        return meshes.Select((m, k) => { string c = f.Colours.GetValueOrDefault(f.Parts[k].Slot, "#FFFFFF"); return new SolidPart(m, Placing.Same) { Color = (c, c, 1), Material = f.Parts[k].Material, Lines = 0 }; }).ToList();
    }

    internal static void Save(string file, SolidFrame frame, int w, int h, double unit)
    {
        var pixels = SolidPainter.Picture(frame, w, h, White, unit) ?? throw new InvalidOperationException("no picture");
        var bitmap = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, pixels, w * 4);
        var flat = new FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0);
        int stride = w * 4;
        var data = new byte[stride * h];
        flat.CopyPixels(data, stride, 0);
        for (int k = 0; k < data.Length; k += 4) { int a = data[k + 3]; for (int c = 0; c < 3; c++) data[k + c] = (byte)((data[k + c] * a + 246 * (255 - a)) / 255); data[k + 3] = 255; }
        var done = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, data, stride);
        var png = new PngBitmapEncoder { Frames = { BitmapFrame.Create(done) } };
        using var to = File.Create(file);
        png.Save(to);
    }

    internal static SolidFrame Frame(IReadOnlyList<SolidPart> parts, V3 look, double around, double above, double far, double lens = 18, SolidLook style = SolidLook.Drawing)
    {
        V3 eye = look + SolidEye.Way(around, above) * far;
        return new SolidFrame
        {
            Look = style, Camera = new SolidCameraNow(eye, look, lens, far, 0), Parts = parts, Room = (new(0, 0, 0.85), 1.15), Ground = new SolidGround(0, V3.Zero, 2.8),
            Lamps = new[] { new SolidLamp(new V3(0, 0, 0.85) + SolidEye.Way(around - 52, 50), new(0, 0, 0.85), ("#FFFFFF", "#FFFFFF", 1)) },
        };
    }

    /// <summary>An actor at one moment, as parts to be painted.</summary>
    internal static List<SolidPart> Shown(FigureActor a, double t)
    {
        var f = a.Figure;
        var now = a.At(t);
        var joints = f.Bones.Joints(now.Places);
        var shapes = f.Faces.Put(now.Face, joints);
        return f.Posed(joints, shapes).Select((m, k) => { string c = f.Colours.GetValueOrDefault(f.Parts[k].Slot, "#FFFFFF"); return new SolidPart(m, Placing.Same) { Color = (c, c, 1), Material = f.Parts[k].Material, Lines = 0 }; }).ToList();
    }

    /// <summary>Several moments side by side in one picture.</summary>
    internal static void Strip(string file, IReadOnlyList<(string Name, SolidFrame Frame)> cells, int columns, int w, int h, double unit)
    {
        int rows = (cells.Count + columns - 1) / columns, wide = columns * w, high = rows * h;
        var all = new byte[wide * high * 4];
        Array.Fill(all, (byte)255);
        for (int c = 0; c < cells.Count; c++)
        {
            var pixels = SolidPainter.Picture(cells[c].Frame, w, h, White, unit) ?? throw new InvalidOperationException("no picture");
            int left = c % columns * w, top = c / columns * h;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int from = (y * w + x) * 4, to = ((top + y) * wide + left + x) * 4, alpha = pixels[from + 3];
                    // Premultiplied, over a light page; a thin line between the pictures.
                    for (int k = 0; k < 3; k++) all[to + k] = x == 0 || y == 0 ? (byte)210 : (byte)Math.Min(255, pixels[from + k] + 246 * (255 - alpha) / 255);
                    all[to + 3] = 255;
                }
        }
        var png = new PngBitmapEncoder { Frames = { BitmapFrame.Create(BitmapSource.Create(wide, high, 96, 96, PixelFormats.Bgra32, null, all, wide * 4)) } };
        using var to2 = File.Create(file);
        png.Save(to2);
    }

    [Fact]
    public void Our_own_figure_moves()
    {
        if (Environment.GetEnvironmentVariable("CT_FIGURE") is not { Length: > 0 } folder || Environment.GetEnvironmentVariable("CT_FIGURE_MOVES") is not { Length: > 0 } moves) return;
        Directory.CreateDirectory(folder);
        SolidPainter.Quick = false;
        foreach (string move in moves.Split('|', StringSplitOptions.RemoveEmptyEntries))
        {
            var build = move.Contains("kid") ? FigureBuild.Kid : FigureBuild.Grown;
            var a = SolidCharacterMoveTests.Actor(build, move.Contains("front") ? 0 : 90);
            if (move.StartsWith("near "))
            {
                // One pose from near, from four sides.
                string pose = move.Split(' ')[1];
                var b = SolidCharacterMoveTests.Actor(build);
                b.Gestures.AddRange(FigureActs.Held(pose, 1, 0.2, double.PositiveInfinity));
                b.Sways.Add(FigureActs.Swayed(FigureActs.Body(pose, 1), 0.2, double.PositiveInfinity));
                Strip(Path.Combine(folder, $"near-{pose}.png"), new[] { 0.0, 40.0, 90.0, 180.0 }.Select(side => (pose, Frame(Shown(b, 1.45), new V3(0, 0, b.Tall * 0.78), side, 5, 3.1 * b.Tall / 1.7))).ToList(), 4, 480, 480, 0.7);
                continue;
            }
            if (move.StartsWith("poses"))
            {
                var cells2 = new List<(string, SolidFrame)>();
                foreach (double side in new[] { 0.0, 38.0 })
                    foreach (string pose in FigureActs.Poses.Where(p => p is not ("rest" or "sit")))
                    {
                        var b = SolidCharacterMoveTests.Actor(build);
                        b.Gestures.AddRange(FigureActs.Held(pose, 1, 0.2, double.PositiveInfinity));
                        b.Sways.Add(FigureActs.Swayed(FigureActs.Body(pose, 1), 0.2, double.PositiveInfinity));
                        cells2.Add((pose, Frame(Shown(b, 1.45), new V3(0, 0, b.Tall * 0.62), side, 5, 5.4 * b.Tall / 1.7)));
                    }
                Strip(Path.Combine(folder, $"{move.Replace(' ', '-')}.png"), cells2, 12, 240, 330, 0.5);
                continue;
            }
            double from = 0.3, to = 0, around = move.Contains("aslant") ? 30 : 0;
            bool goes = true;
            if (move.StartsWith("walk")) a.Legs.Add(a.Gait.Walk(from, a.First, new[] { move.Contains("front") ? new V3(0, -2.4, 0) : new V3(2.4, 0, 0) }, null, null));
            if (move.StartsWith("run")) a.Legs.Add(a.Gait.Run(from, a.First, new[] { move.Contains("front") ? new V3(0, -5, 0) : new V3(5, 0, 0) }, null, null));
            if (move.StartsWith("turn")) { a.Legs.Add(a.Gait.Turn(from, a.First, move.Contains("back") ? -90 : 0, null)); goes = false; }
            if (move.StartsWith("jump")) { a.Legs.Add(a.Gait.Jump(from, a.First, move.Contains("far") ? new V3(0.9, 0, 0) : null, 0.3)); goes = false; }
            if (move.StartsWith("sit")) { a.Legs.Add(a.Gait.Sit(from, a.First, move.Contains("ground") ? 0 : 0.45, null)); a.Legs.Add(a.Gait.Rise(a.Legs[0].End + 0.6, a.Last, null)); goes = false; }
            to = a.Legs[^1].End + 0.1;
            int cells = 20;
            var made = new List<(string, SolidFrame)>();
            double tall = a.Tall;
            for (int k = 0; k < cells; k++)
            {
                double t = from + (to - from) * k / (cells - 1);
                var now = a.At(t);
                V3 look = goes ? now.Carried.At with { Z = tall * 0.5 } : new V3(0, 0, tall * 0.55);
                made.Add(($"{t:0.00}", Frame(Shown(a, t), look, around, 5, 6.4 * tall / 1.7)));
            }
            Strip(Path.Combine(folder, $"move-{move.Replace(' ', '-')}.png"), made, 10, 240, 400, 0.5);
        }
    }

    [Fact]
    public void Our_own_figure()
    {
        if (Environment.GetEnvironmentVariable("CT_FIGURE") is not { Length: > 0 } folder) return;
        Directory.CreateDirectory(folder);
        string of = Environment.GetEnvironmentVariable("CT_FIGURE_OF") ?? "body|face|hand|mouth";
        SolidPainter.Quick = false;
        var lines = new List<string>();
        foreach (var (build, hair) in new[] { (FigureBuild.Grown, "short"), (FigureBuild.Kid, "short") })
        {
            long from = System.Diagnostics.Stopwatch.GetTimestamp();
            var f = FigureOwn.Of(build, hair);
            lines.Add($"{build.Name}: made in {System.Diagnostics.Stopwatch.GetElapsedTime(from).TotalMilliseconds:0} ms, {string.Join(", ", f.Parts.Select(p => $"{p.Slot} {p.Mesh.Faces.Length / 3}"))}, in all {f.Parts.Sum(p => p.Mesh.Faces.Length / 3)}");
            lines.Add($"{build.Name}: tall {f.Bones.Tall:0.000}, hips {f.Bones.HipsHigh:0.000}, foot {f.Bones.Foot}, side {f.Bones.Side:0.000}");
            var pose = new FigurePose { Hips = new(0, 0, f.Bones.HipsHigh) };
            double middle = f.Bones.Tall / 2, k = f.Bones.Tall / 1.705;
            var parts = Parts(f, pose, 1, new Dictionary<string, double> { ["smile"] = 0.35 });
            if (of.Contains("body")) foreach (var (name, around) in new[] { ("front", 0.0), ("aslant", 35.0), ("side", 90.0), ("back", 180.0) }) Save(Path.Combine(folder, $"{build.Name}-body-{name}.png"), Frame(parts, new(0, 0, middle), around, 6, 6.6 * k), 560, 960, 0.8);
            double skull = build.Skull;
            if (of.Contains("face")) foreach (var (name, around) in new[] { ("front", 0.0), ("aslant", 35.0), ("side", 90.0) }) Save(Path.Combine(folder, $"{build.Name}-face-{name}.png"), Frame(parts, new(0, 0, skull - 0.02), around, 2, 1.5 * build.HeadSize), 760, 760, 0.8);
            if (of.Contains("hand"))
            {
                pose.Curl[1] = 0; pose.Curl[2] = pose.Curl[3] = pose.Curl[4] = 0.9; pose.Curl[0] = 0.6;
                for (int c = 5; c < 10; c++) pose.Curl[c] = 0.12;
                var two = Parts(f, pose, 1);
                var at = f.Bones.Place(pose, 1);
                Save(Path.Combine(folder, $"{build.Name}-hand-left.png"), Frame(two, at.Palm(0), -70, 5, 1.0 * k), 620, 620, 0.8);
                Save(Path.Combine(folder, $"{build.Name}-hand-right.png"), Frame(two, at.Palm(1), 20, 10, 1.0 * k), 620, 620, 0.8);
                Save(Path.Combine(folder, $"{build.Name}-hand-palm.png"), Frame(two, at.Palm(1), 90, 5, 1.0 * k), 620, 620, 0.8);
            }
            if (of.Contains("inside")) Save(Path.Combine(folder, $"{build.Name}-inside.png"), Frame(Parts(f, new FigurePose { Hips = pose.Hips }, 1, new Dictionary<string, double> { ["open"] = 1 }), new(0, -0.1, skull - 0.095 * build.HeadSize), 20, 2, 0.32 * build.HeadSize), 900, 700, 0.8);
            if (of.Contains("mouth"))
                foreach (var (name, mix) in new (string, Dictionary<string, double>)[]
                {
                    ("a", new() { ["open"] = 1 }), ("e", new() { ["open"] = 0.45, ["wide"] = 0.7 }), ("o", new() { ["open"] = 0.7, ["round"] = 0.8 }), ("u", new() { ["open"] = 0.25, ["round"] = 1 }),
                    ("fv", new() { ["tuck"] = 1, ["open"] = 0.15 }), ("l", new() { ["open"] = 0.5, ["tongue"] = 1 }), ("mbp", new() { ["press"] = 1 }), ("smile", new() { ["smile"] = 1 }), ("sad", new() { ["sad"] = 1 }), ("happy", new() { ["smile"] = 1, ["open"] = 0.6 }),
                })
                    Save(Path.Combine(folder, $"{build.Name}-mouth-{name}.png"), Frame(Parts(f, new FigurePose { Hips = pose.Hips }, 1, mix), new(0, 0, skull - 0.05), 20, 2, 1.05 * build.HeadSize), 420, 420, 0.8);
        }
        File.WriteAllLines(Path.Combine(folder, "told.txt"), lines);
    }
}
