using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>Windows into 3D scenes: the picture is painted by <see cref="SolidPainter"/> exactly as large as it is shown, so it is not scaled again.</summary>
public sealed partial class CompositionRenderer
{
    /// <summary>From the sheet that is being painted to the frame.</summary>
    private Matrix _sheetPlace = Matrix.Identity;

    private readonly List<(string Name, BitmapSource Picture)> _spaces = new();

    private void DrawSpaceFigure(DrawingContext dc, Figure f, FigureNow n, double t, FigureInks inks)
    {
        if (f.World is not { } world || n.W < 2 || n.H < 2) return;
        var to = PlaceOf(n).Value * _sheetPlace;
        var box = Rect.Transform(new Rect(-n.W / 2, -n.H / 2, n.W, n.H), to);
        // Whole points of the frame; a picture that is saved on its own is made of twice as many.
        int x = (int)Math.Round(box.X), y = (int)Math.Round(box.Y), w = Math.Max(2, (int)Math.Round(box.Right) - x), h = Math.Max(2, (int)Math.Round(box.Bottom) - y);
        int fine = KeepDrawing && !GridPictures ? 2 : 1;
        var (sx, sy, sw, sh) = (x, y, w, h);
        double soft = 34 * U;
        var fade = (Left: soft, Top: soft, Right: soft, Bottom: soft);
        if (fine == 1 && _offGrid == 0 && w > _width * 0.7)
        {
            // It fills the frame's width: then it goes on to the frame's sides, so that what comes near is not cut off inside the frame.
            if (h > _height * 0.35 && y + h > _height * 0.72) { h = _height - y; fade.Bottom = 0; }
            (x, w, fade.Left, fade.Right) = (0, _width, 0, 0);
        }
        var window = new SolidWindow((sx - x) * fine, (sy - y) * fine, sw * fine, sh * fine, fade.Left * fine, fade.Top * fine, fade.Right * fine, fade.Bottom * fine);
        var frame = world.At(t);
        string name = FormattableString.Invariant($"solid|1|{frame.Signature()}|{x},{y} {w}x{h}x{fine}|{window}|{U:R}|{inks.Back}{inks.Accent}{inks.Light}");
        BitmapSource picture;
        if (_describing)
        {
            _standIn = true;
            picture = PictureFingerprint.StandIn(name);
        }
        else
        {
            int known = _spaces.FindIndex(s => s.Name == name);
            if (known < 0)
            {
                var pixels = SolidPainter.Picture(frame, w * fine, h * fine, inks, U * fine, window) ?? SolidPlain.Picture(frame, w * fine, h * fine, inks, U * fine, window);
                picture = BitmapSource.Create(w * fine, h * fine, 96, 96, PixelFormats.Pbgra32, null, pixels, w * fine * 4);
                picture.Freeze();
                PictureFingerprint.NameAs(picture, name);
                _spaces.Insert(known = 0, (name, picture));
                if (_spaces.Count > 2) _spaces.RemoveAt(2);
            }
            picture = _spaces[known].Picture;
        }
        var back = _sheetPlace;
        back.Invert();
        var group = new DrawingGroup();
        RenderOptions.SetBitmapScalingMode(group, _offGrid > 0 || fine > 1 ? BitmapScalingMode.HighQuality : BitmapScalingMode.NearestNeighbor);
        using (var g = group.Open())
        {
            g.PushTransform(new MatrixTransform(back));
            g.DrawImage(picture, new Rect(x, y, w, h));
            g.Pop();
        }
        if (n.Opacity < 1) dc.PushOpacity(n.Opacity);
        dc.DrawDrawing(group);
        if (n.Opacity < 1) dc.Pop();
    }
}
