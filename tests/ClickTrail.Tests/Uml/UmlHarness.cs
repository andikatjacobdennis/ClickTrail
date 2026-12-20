using ClickTrail.Core.Model;
using ClickTrail.Core.Video;
using ClickTrail.Windows;

namespace ClickTrail.Tests.Uml;

/// <summary>A diagram drawn through the renderer, as a user's video would be: the model it was drawn from, the record of what was drawn, and the frame's pixels.</summary>
internal sealed record DrawnDiagram(List<DiagramNode> Nodes, List<DiagramEdge> Edges, DiagramRecord Record, byte[] Pixels, int Width, int Height)
{
    /// <summary>What kind of diagram it is.</summary>
    public DiagramType Type { get; init; }

    public RecordedShape Shape(string id) => Record.Shapes.Single(s => s.Id == id);

    public RecordedLine Line(string from, string to) => Record.Lines.Single(l => l.From == from && l.To == to);

    /// <summary>The colour at a point of the frame (red, green, blue, 0 to 255).</summary>
    public (byte R, byte G, byte B) At(double x, double y)
    {
        int px = Math.Clamp((int)Math.Round(x), 0, Width - 1), py = Math.Clamp((int)Math.Round(y), 0, Height - 1);
        int i = (py * Width + px) * 4;
        return (Pixels[i + 2], Pixels[i + 1], Pixels[i]);
    }
}

/// <summary>Draws diagram scenes through the public composition and renderer, the way a video is made.</summary>
internal static class UmlHarness
{
    public static Scene Scene(DiagramType type, params string[] lines) =>
        new() { Kind = SceneKind.Diagram, Seconds = 20, Diagram = new DiagramOptions { Type = type, Text = lines.ToList() } };

    public static Scene Scene(params string[] lines) => Scene(DiagramType.Boxes, lines);

    /// <summary>Saves the drawn frame as a PNG picture.</summary>
    public static void SavePng(DrawnDiagram d, string path)
    {
        var source = System.Windows.Media.Imaging.BitmapSource.Create(d.Width, d.Height, 96, 96, System.Windows.Media.PixelFormats.Bgr32, null, d.Pixels, d.Width * 4);
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(source));
        using var file = File.Create(path);
        encoder.Save(file);
    }

    /// <summary>Draws the scene's last moment (everything drawn: the scene grows to fit its drawing) at the given size.</summary>
    public static DrawnDiagram Draw(Scene scene, string resolution = "Full HD")
    {
        var c = new VideoComposition { Title = "UML", Canvas = { Resolution = resolution, Fps = 15, ProgressBar = false, Captions = false }, Scenes = { scene } };
        var problems = c.Validate().ToList();
        if (problems.Count > 0) throw new InvalidOperationException(string.Join("\n", problems));
        DrawnDiagram? result = null;
        Exception? failed = null;
        var thread = new Thread(() =>
        {
            try
            {
                var t = new CompositionTimeline(c);
                using var r = new CompositionRenderer(t, new Dictionary<int, string>(), new Dictionary<int, PixelPoint?>()) { KeepDrawing = true, ReuseRepeats = false, GridPictures = false };
                var px = r.Render(t.Lengths[0] - 0.05);
                var (nodes, edges, _) = Diagrams.Expand(scene);
                (nodes, edges) = Diagrams.WithMerges(scene, nodes, edges, null, false);
                result = new DrawnDiagram(nodes, edges, r.LastDiagram ?? throw new InvalidOperationException("no diagram drawn"), px, r.Width, r.Height)
                    { Type = scene.Diagram?.Type ?? DiagramType.Boxes };
            }
            catch (Exception e) { failed = e; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failed is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failed).Throw();
        return result!;
    }
}
