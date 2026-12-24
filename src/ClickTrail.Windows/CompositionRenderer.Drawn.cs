using System.Windows;
using System.Windows.Media;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>Films drawn by hand (<see cref="ElementType.Drawing"/>): the drawing whose turn it is, on its place in the frame.</summary>
public sealed partial class CompositionRenderer
{
    private Rect DrawDrawn(DrawingContext dc, ElementNow n)
    {
        if (n.E.Drawing?.Open(out _) is not { Turns.Count: > 0 } reel) return Rect.Empty;
        // Without a size of its own the paper is as large as the frame allows: what was drawn on it stands where it was drawn.
        double shape = reel.Width / reel.Height;
        double w = double.IsFinite(n.S.Width) ? n.S.Width * _width : double.IsFinite(n.S.Height) ? n.S.Height * _height * shape : Math.Min(_width, _height * shape);
        w *= n.S.Size;
        double h = w / shape, k = w / reel.Width;
        var box = new Rect(-w / 2, -h / 2, w, h);
        // Drawn line by line first, it starts to move when it is there.
        bool drawing = (n.E.Enter ?? Elements.Usual(ElementType.Drawing)).Kind == "draw";
        double age = Math.Max(0, n.Age - (drawing ? n.P.EnterSeconds : 0));
        var frame = reel.Turns[reel.At(age, C.Canvas.Fps, n.E.Play)].Frame;
        var ink = Tone(n, InkOnPaper);
        dc.PushClip(new RectangleGeometry(box));
        dc.PushTransform(new MatrixTransform(k, 0, 0, k, box.X, box.Y));
        if (n.Draw < 1) DrawnPainter.PaintPart(dc, frame, ink, n.Draw, reel.Width); else dc.DrawDrawing(DrawnPainter.Of(frame, ink));
        dc.Pop();
        dc.Pop();
        return box;
    }
}
