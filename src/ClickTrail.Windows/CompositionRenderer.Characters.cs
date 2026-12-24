using System.IO;
using System.IO.Compression;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>
/// Stage scenes: a backdrop, and drawn characters made of parts joined at their pivots, each part turned as the plan
/// says and drawn in order (a far arm behind the body, a near one in front), with a face whose eyes, brows and mouth
/// shapes follow the plan; props lying about or held in a hand; and a soft shadow under each.
/// </summary>
public sealed partial class CompositionRenderer
{
    private readonly Dictionary<RigShape, Geometry> _rigShapes = new();
    private readonly Dictionary<string, BitmapSource?> _layerImages = new();
    private static readonly Color RigInk = Color.FromRgb(0x2A, 0x22, 0x30);
    private static readonly Pen RigOutline = FrozenPen(new Pen(new SolidColorBrush(RigInk), 1.4) { LineJoin = PenLineJoin.Round });
    private static readonly Pen ToonOutline = FrozenPen(new Pen(new SolidColorBrush(RigInk), 0.75) { LineJoin = PenLineJoin.Round });

    private static Pen FrozenPen(Pen pen)
    {
        pen.Freeze();
        return pen;
    }
    private static readonly Brush RigDark = Frozen(new SolidColorBrush(RigInk));
    private static readonly Brush Tongue = Frozen(new SolidColorBrush(Color.FromRgb(0xD9, 0x5C, 0x6A)));

    private void DrawStage(DrawingContext dc, int index, Scene s, double local)
    {
        if (s.Stage is not { } stage || _timeline.Lesson(index)?.Stage is not { } plan) return;
        double t = _poster ? Math.Max(local, plan.Last - 0.6) : local;
        DrawBackdrop(dc, stage);
        var props = stage.Props ?? new Dictionary<string, StageProp>();
        foreach (var (name, prop) in props)
            if (plan.PropAt(name, t).Holder < 0 && prop.At is { Count: 2 } at)
                DrawProp(dc, prop, new Point(at[0] * _width, at[1] * _height), prop.Size * _height);

        var poses = Enumerable.Range(0, plan.Names.Count).Select(i => Faced(plan.Pose(i, t), stage.Characters.Values.ElementAt(i).Face, t, _timeline.Lengths[index])).ToList();
        var shadow = new SolidColorBrush(Color.FromArgb(0x30, 0x10, 0x10, 0x18));
        foreach (var pose in poses)
        {
            double h = pose.Size * _height, up = Math.Max(0, -pose.Move.Y / pose.Rig.Height);
            dc.DrawEllipse(shadow, null, new Point(pose.X * _width, stage.Floor * _height), h * 0.17 * (1 - 0.6 * Math.Min(1, up * 3)), h * 0.025);
        }
        for (int i = 0; i < poses.Count; i++)
            DrawCharacter(dc, stage, plan, i, poses[i], t, props);

        if (s.Title is { Length: > 0 } title && !_poster)
        {
            double a = Math.Clamp(t / 0.3, 0, 1) * Math.Clamp((3.2 - t) / 0.4, 0, 1);
            if (a > 0)
            {
                var words = Text(TitleWords(title), 46 * U, Brushes.White, Bold, _width * 0.7, 2);
                dc.PushOpacity(a);
                HudText(dc, words, new Point((_width - words.Width) / 2, 30 * U + 30 * U));
                dc.Pop();
            }
        }
    }

    /// <summary>One of ClickTrail's backdrops (a room, a park, a plain wall), or the author's picture filling the frame.</summary>
    private void DrawBackdrop(DrawingContext dc, Stage stage)
    {
        var all = new Rect(0, 0, _width, _height);
        double floor = stage.Floor * _height;
        string name = stage.Backdrop is { } b && b.StartsWith("sample:", StringComparison.OrdinalIgnoreCase) ? b[7..].Trim().ToLowerInvariant() : stage.Backdrop is null ? "room" : "";
        if (name.Length == 0 && Image(stage.Backdrop) is { } picture)
        {
            double k = Math.Max(_width / picture.Width, _height / picture.Height);
            dc.PushClip(new RectangleGeometry(all));
            dc.DrawImage(picture, new Rect((_width - picture.Width * k) / 2, (_height - picture.Height * k) / 2, picture.Width * k, picture.Height * k));
            dc.Pop();
            return;
        }
        Brush Solid(uint rgb) => new SolidColorBrush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
        double back = floor - 0.05 * _height;
        switch (name)
        {
            case "park":
                dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0xB9, 0xE0, 0xF5), Color.FromRgb(0xEA, 0xF6, 0xFB), 90), null, all);
                var hills = new StreamGeometry();
                using (var g = hills.Open())
                {
                    g.BeginFigure(new Point(0, back), true, true);
                    for (int k = 0; k <= 24; k++)
                    {
                        double x = _width * k / 24.0;
                        g.LineTo(new Point(x, back - _height * (0.1 + 0.05 * Math.Sin(k * 0.9) + 0.03 * Math.Sin(k * 2.3))), true, false);
                    }
                    g.LineTo(new Point(_width, back), true, false);
                }
                dc.DrawGeometry(Solid(0xA9D6A0), null, hills);
                dc.DrawRectangle(Solid(0x86C46F), null, new Rect(0, back, _width, _height - back));
                foreach (double tx in new[] { 0.08, 0.9 })
                {
                    double x = tx * _width, r = 0.09 * _height;
                    dc.DrawRectangle(Solid(0x7A5434), null, new Rect(x - 0.012 * _height, back - 0.2 * _height, 0.024 * _height, 0.2 * _height));
                    dc.DrawEllipse(Solid(0x4E9A47), null, new Point(x, back - 0.25 * _height), r, r * 1.1);
                    dc.DrawEllipse(Solid(0x5DAE54), null, new Point(x - r * 0.3, back - 0.29 * _height), r * 0.6, r * 0.55);
                }
                break;
            case "plain":
                dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0xF6, 0xF7, 0xFA), Color.FromRgb(0xE3, 0xE8, 0xF0), 90), null, all);
                dc.DrawRectangle(Solid(0xD9DFE8), null, new Rect(0, back, _width, _height - back));
                break;
            default:
                // A room: a warm wall with a window and a board, a skirting line and a wooden floor.
                dc.DrawRectangle(Solid(0xF2E8D9), null, all);
                dc.DrawRectangle(Solid(0xC79E78), null, new Rect(0, back, _width, _height - back));
                dc.DrawRectangle(Solid(0xB88E69), null, new Rect(0, back, _width, 0.008 * _height));
                for (int k = 1; k < 8; k++)
                    dc.DrawRectangle(Solid(0xBD936E), null, new Rect(0, back + (_height - back) * k / 8.0, _width, Math.Max(1, 0.002 * _height)));
                dc.DrawRectangle(Solid(0xE6D9C6), null, new Rect(0, back - 0.03 * _height, _width, 0.03 * _height));
                var window = new Rect(0.12 * _width, 0.12 * _height, 0.2 * _width, 0.34 * _height);
                dc.DrawRoundedRectangle(Solid(0xFFFFFF), null, window, 0.01 * _height, 0.01 * _height);
                var glass = new Rect(window.X + 0.012 * _height, window.Y + 0.012 * _height, window.Width - 0.024 * _height, window.Height - 0.024 * _height);
                dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(0xA9, 0xD8, 0xF2), Color.FromRgb(0xDD, 0xF1, 0xFA), 90), null, glass);
                dc.DrawRectangle(Solid(0xFFFFFF), null, new Rect(glass.X + glass.Width / 2 - 0.004 * _height, glass.Y, 0.008 * _height, glass.Height));
                dc.DrawRectangle(Solid(0xFFFFFF), null, new Rect(glass.X, glass.Y + glass.Height / 2 - 0.004 * _height, glass.Width, 0.008 * _height));
                var board = new Rect(0.58 * _width, 0.14 * _height, 0.3 * _width, 0.3 * _height);
                dc.DrawRoundedRectangle(Solid(0x9C7A5B), null, board, 0.008 * _height, 0.008 * _height);
                dc.DrawRectangle(Solid(0x2F4A43), null, new Rect(board.X + 0.012 * _height, board.Y + 0.012 * _height, board.Width - 0.024 * _height, board.Height - 0.024 * _height));
                break;
        }
    }

    private void DrawCharacter(DrawingContext dc, Stage stage, StagePlan plan, int who, StagePose pose, double t, Dictionary<string, StageProp> props)
    {
        var rig = pose.Rig;
        double scale = pose.Size * _height / rig.Height;
        var placed = rig.Place(pose.Angles, pose.Move);
        Matrix Screen(int part)
        {
            var p = placed[part];
            var m = new Matrix(p.A, p.B, p.C, p.D, p.E, p.F);
            m.Translate(-pose.Anchor.X, -pose.Anchor.Y);
            m.Scale(pose.Facing * pose.Squash.X * scale, pose.Squash.Y * scale);
            m.Translate(pose.X * _width, stage.Floor * _height);
            return m;
        }
        var held = props.Keys.Select(p => (Name: p, At: plan.PropAt(p, t))).Where(p => p.At.Holder == who).ToList();
        var order = Enumerable.Range(0, rig.Parts.Count).OrderBy(i => rig.Parts[i].Z + pose.Layers.GetValueOrDefault(i)).ThenBy(i => i);
        var character = stage.Characters.Values.ElementAt(who);
        foreach (int i in order)
        {
            var part = rig.Parts[i];
            var m = Screen(i);
            dc.PushTransform(new MatrixTransform(m));
            if (rig.Sample)
            {
                var shapes = pose.Drawings.TryGetValue(i, out var drawing) && part.ShapeSwaps.TryGetValue(drawing, out var swapped) ? swapped : part.Shapes;
                foreach (var shape in shapes)
                    if (rig.Toon) DrawToonShape(dc, shape, pose, m);
                    else DrawRigShape(dc, shape, pose);
                if (part.Name == "head") DrawTurnedFace(dc, pose);
            }
            else
            {
                string? source = part.Image;
                if (pose.Drawings.TryGetValue(i, out var drawing) && part.ImageSwaps.TryGetValue(drawing, out var other))
                    source = Path.HasExtension(other) || character.Art is null ? other : character.Art + "#" + other;
                if (PartImage(source) is { } bmp) dc.DrawImage(bmp, new Rect(part.Offset.X, part.Offset.Y, bmp.PixelWidth, bmp.PixelHeight));
                if (part.Name.Equals("head", StringComparison.OrdinalIgnoreCase) && character.Mouths is { } mouths
                    && (mouths.GetValueOrDefault(pose.Mouth) ?? mouths.GetValueOrDefault("rest")) is { } mouth && PartImage(mouth) is { } lips)
                    dc.DrawImage(lips, new Rect(rig.MouthAt.X - lips.PixelWidth / 2.0, rig.MouthAt.Y - lips.PixelHeight / 2.0, lips.PixelWidth, lips.PixelHeight));
            }
            dc.Pop();

            // A prop in this hand, upright at the middle of the hand.
            foreach (var (name, (_, hand)) in held)
                if (part.Name.Equals("hand" + hand, StringComparison.OrdinalIgnoreCase) && props.TryGetValue(name, out var prop))
                {
                    var centre = m.Transform(new Point(part.Pivot.X, part.Pivot.Y + 0.03 * rig.Height));
                    DrawProp(dc, prop, centre, prop.Size * _height);
                }
        }
    }

    private void DrawRigShape(DrawingContext dc, RigShape shape, StagePose pose) =>
        dc.DrawGeometry(RigFill(shape.Fill, pose), shape.Outline ? RigOutline : null, RigGeometry(shape));

    /// <summary>
    /// A caricature's shape, inked and lit: an ink copy set a little toward the lower right under it, so its line is
    /// thick on the side away from the light and thin toward it; the fill, with a darker edge on the far side; and a
    /// thin line round it. The light comes from above left on the screen however the part is turned.
    /// </summary>
    private void DrawToonShape(DrawingContext dc, RigShape shape, StagePose pose, Matrix m)
    {
        var geometry = RigGeometry(shape);
        var fill = RigFill(shape.Fill, pose);
        if (!shape.Outline)
        {
            dc.DrawGeometry(fill, null, geometry);
            return;
        }
        var turn = new Matrix(m.M11, m.M12, m.M21, m.M22, 0, 0);
        if (!turn.HasInverse)
        {
            dc.DrawGeometry(fill, ToonOutline, geometry);
            return;
        }
        turn.Invert();
        var away = turn.Transform(new Vector(0.6, 0.8));
        away.Normalize();
        dc.PushTransform(new TranslateTransform(away.X * 0.6, away.Y * 0.6));
        dc.DrawGeometry(RigDark, ToonOutline, geometry);
        dc.Pop();

        var bounds = geometry.Bounds;
        double edge = Math.Min(2.2, 0.16 * Math.Min(bounds.Width, bounds.Height));
        var colour = ((SolidColorBrush)fill).Color;
        var shade = new SolidColorBrush(Color.FromRgb((byte)(colour.R * 0.8), (byte)(colour.G * 0.8), (byte)(colour.B * 0.82)));
        shade.Freeze();
        dc.PushClip(geometry);
        dc.DrawRectangle(shade, null, bounds);
        dc.PushTransform(new TranslateTransform(-away.X * edge, -away.Y * edge));
        dc.DrawGeometry(fill, null, geometry);
        dc.Pop();
        dc.Pop();
        dc.DrawGeometry(null, ToonOutline, geometry);
    }

    private Geometry RigGeometry(RigShape shape)
    {
        if (!_rigShapes.TryGetValue(shape, out var geometry))
        {
            var p = shape.Points;
            geometry = shape.Kind switch
            {
                RigShapeKind.Ellipse => new EllipseGeometry(new Point(p[0], p[1]), p[2], p[3]),
                RigShapeKind.Box => new RectangleGeometry(new Rect(p[0], p[1], p[2], p[3]), shape.Radius, shape.Radius),
                RigShapeKind.Capsule => new LineGeometry(new Point(p[0], p[1]), new Point(p[2], p[3]))
                    .GetWidenedPathGeometry(new Pen(Brushes.Black, 2 * shape.Radius) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }),
                _ => Polygon(p),
            };
            geometry.Freeze();
            if (_rigShapes.Count > 2000) _rigShapes.Clear();
            _rigShapes[shape] = geometry;
        }
        return geometry;
    }

    private static Geometry Polygon(double[] p)
    {
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(new Point(p[0], p[1]), true, true);
            for (int k = 2; k + 1 < p.Length; k += 2) c.LineTo(new Point(p[k], p[k + 1]), true, true);
        }
        return g;
    }

    /// <summary>A fill: a colour slot of the character ("shirt", or "shirt-" a shade darker for a far part), or a colour.</summary>
    private static Brush RigFill(string fill, StagePose pose)
    {
        bool shade = fill.EndsWith('-');
        string slot = shade ? fill[..^1] : fill;
        (byte R, byte G, byte B) rgb = pose.Colours.TryGetValue(slot, out var c) ? c : Characters.Hex(slot) ?? (0x88, 0x88, 0x88);
        double k = shade ? 0.82 : 1;
        var brush = new SolidColorBrush(Color.FromRgb((byte)(rgb.R * k), (byte)(rgb.G * k), (byte)(rgb.B * k)));
        brush.Freeze();
        return brush;
    }

    /// <summary>A sample's face: eyes (open as the face, blinks and winks say, looking where it looks), brows, a mouth shape and blush.</summary>
    private static void DrawFace(DrawingContext dc, StagePose pose)
    {
        var rig = pose.Rig;
        var face = pose.Face;
        double gx = pose.Gaze.X * pose.Facing, gy = pose.Gaze.Y;
        for (int e = 0; e < rig.Eyes.Count; e++)
        {
            var (x, y, wide) = rig.Eyes[e];
            bool left = e == 0;
            double open = Math.Clamp(face.EyeOpen, 0.1, 1.4) * (left ? pose.EyeL : pose.EyeR) * (face.Wink && !left ? 0.05 : 1);
            double rx = 1.75 * wide * Math.Clamp(face.Pupil, 0.7, 1.25), ry = 2.3 * Math.Min(1.15, open);
            var at = new Point(x + gx * 1.1 * wide, y + gy * 0.8);
            if (open < 0.2)
            {
                var lid = new StreamGeometry();
                using (var g = lid.Open())
                {
                    g.BeginFigure(new Point(at.X - rx * 1.1, at.Y), false, false);
                    g.QuadraticBezierTo(new Point(at.X, at.Y + (face.Smile > 0.5 ? -1.6 : 1.2)), new Point(at.X + rx * 1.1, at.Y), true, true);
                }
                dc.DrawGeometry(null, new Pen(RigDark, 1.1) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, lid);
            }
            else if (rig.Toon)
            {
                // A caricature's eye: a small dark eye with a flat lid over its top half, so it looks calm and dry; the
                // lid lifts as the face opens wide (surprise) and falls as the eye closes to blink.
                double prx = 1.65 * wide * Math.Clamp(face.Pupil, 0.7, 1.25), pry = 2.3;
                double cut = Math.Clamp(0.42 - (open - 1) * 1.6, 0, 0.85), lidY = at.Y - pry + 2 * pry * cut;
                dc.PushClip(new RectangleGeometry(new Rect(at.X - 2 * prx, lidY, 4 * prx, 3 * pry)));
                dc.DrawEllipse(RigDark, null, at, prx, pry);
                dc.Pop();
                if (cut > 0.04)
                    dc.DrawLine(new Pen(RigDark, 0.9) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round },
                        new Point(at.X - prx * 1.5, lidY), new Point(at.X + prx * 1.5, lidY));
                else
                    dc.DrawEllipse(Brushes.White, null, new Point(at.X + prx * 0.35, at.Y - pry * 0.4), prx * 0.3, prx * 0.3);
            }
            else
            {
                dc.DrawEllipse(RigDark, null, at, rx, ry);
                dc.DrawEllipse(Brushes.White, null, new Point(at.X + rx * 0.35, at.Y - ry * 0.4), rx * 0.32, rx * 0.32);
            }
            // The brow: raised or lowered by the face and the brows step, its inner end up when worried, down when cross.
            double lift = 4.3 + face.BrowY * 1.5 + (left ? pose.BrowL : pose.BrowR) * 1.6;
            double inner = (rig.Eyes.Count == 1 || x < (rig.Eyes.Count > 1 ? (rig.Eyes[0].X + rig.Eyes[1].X) / 2 : x)) ? 1 : -1;
            double tilt = face.BrowTilt * 1.2;
            var browPen = new Pen(RigDark, rig.Toon ? 1.7 : 1.15) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            double half = (rig.Toon ? 1.9 : 2.2) * wide;
            dc.DrawLine(browPen, new Point(x - inner * half, y - lift + tilt * 0.3), new Point(x + inner * half, y - lift - tilt));
            if (face.Blush > 0.05)
                dc.DrawEllipse(new SolidColorBrush(Color.FromArgb((byte)(face.Blush * 110), 0xF0, 0x80, 0x80)), null, new Point(x - inner * 1.2, y + 4.2), 2.6 * wide, 1.4);
        }
        if (rig.View != "back") DrawMouth(dc, pose);
    }

    private static void DrawMouth(DrawingContext dc, StagePose pose)
    {
        var rig = pose.Rig;
        double w = rig.MouthWidth, smile = pose.Face.Smile;
        var at = new Point(rig.MouthAt.X, rig.MouthAt.Y);
        string shape = pose.Mouth;
        if (shape == "rest" && pose.Face.MouthO > 0.3) shape = pose.Face.MouthO > 0.7 ? "o" : "u";
        var pen = new Pen(RigDark, 1.2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        if (pose.MouthOpen is { } open)
        {
            // As far open as the filmed mouth is.
            if (open >= 0.08) { Open(w * (0.3 + 0.1 * open), 0.55 + 2.75 * open, open < 0.45, open > 0.3, false); return; }
            if (pose.Face.MouthO <= 0.3) shape = "rest";
        }
        void Open(double rx, double ry, bool teeth, bool tongue, bool tongueUp)
        {
            var hole = new EllipseGeometry(at, rx, ry);
            dc.DrawGeometry(RigDark, null, hole);
            dc.PushClip(hole);
            if (teeth) dc.DrawRectangle(Brushes.White, null, new Rect(at.X - rx, at.Y - ry, 2 * rx, ry * 0.75));
            if (tongue) dc.DrawEllipse(Tongue, null, new Point(at.X, tongueUp ? at.Y - ry * 0.35 : at.Y + ry * 0.75), rx * 0.7, ry * 0.6);
            dc.Pop();
        }
        switch (shape)
        {
            case "mbp":
                dc.DrawLine(new Pen(RigDark, 1.6) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, new Point(at.X - w * 0.42, at.Y), new Point(at.X + w * 0.42, at.Y));
                break;
            case "a": Open(w * 0.4, 2.7, false, true, false); break;
            case "e": Open(w * 0.5, 1.7, true, false, false); break;
            case "o": Open(w * 0.27, 2.4, false, true, false); break;
            case "u": Open(w * 0.18, 1.5, false, false, false); break;
            case "fv": Open(w * 0.4, 1.25, true, false, false); break;
            case "l": Open(w * 0.34, 2.0, false, true, true); break;
            default:
            {
                var line = new StreamGeometry();
                using (var g = line.Open())
                {
                    g.BeginFigure(new Point(at.X - w / 2, at.Y - smile * 0.6), false, false);
                    g.QuadraticBezierTo(new Point(at.X, at.Y + smile * 2.6), new Point(at.X + w / 2, at.Y - smile * 0.6), true, true);
                }
                dc.DrawGeometry(null, pen, line);
                break;
            }
        }
    }

    private void DrawProp(DrawingContext dc, StageProp prop, Point centre, double size)
    {
        if (prop.Image is { } path && PartImage(path) is { } bmp)
        {
            double k = size / Math.Max(1, bmp.PixelHeight);
            dc.DrawImage(bmp, new Rect(centre.X - bmp.PixelWidth * k / 2, centre.Y - size / 2, bmp.PixelWidth * k, size));
            return;
        }
        if (prop.Sample is null || CharacterSamples.Prop(prop.Sample) is not { } shapes) return;
        var m = new Matrix();
        m.Scale(size, size);
        m.Translate(centre.X, centre.Y);
        dc.PushTransform(new MatrixTransform(m));
        var outline = new Pen(new SolidColorBrush(RigInk), 0.03) { LineJoin = PenLineJoin.Round };
        foreach (var shape in shapes)
        {
            if (!_rigShapes.TryGetValue(shape, out var geometry))
            {
                var p = shape.Points;
                geometry = shape.Kind switch
                {
                    RigShapeKind.Ellipse => new EllipseGeometry(new Point(p[0], p[1]), p[2], p[3]),
                    RigShapeKind.Box => new RectangleGeometry(new Rect(p[0], p[1], p[2], p[3]), shape.Radius, shape.Radius),
                    RigShapeKind.Capsule => new LineGeometry(new Point(p[0], p[1]), new Point(p[2], p[3]))
                        .GetWidenedPathGeometry(new Pen(Brushes.Black, 2 * shape.Radius) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }),
                    _ => Polygon(p),
                };
                geometry.Freeze();
                _rigShapes[shape] = geometry;
            }
            var rgb = Characters.Hex(shape.Fill) ?? (0x88, 0x88, 0x88);
            dc.DrawGeometry(new SolidColorBrush(Color.FromRgb(rgb.R, rgb.G, rgb.B)), shape.Outline ? outline : null, geometry);
        }
        dc.Pop();
    }

    /// <summary>A part's picture: a file, or a layer of a layered picture ("art.ora#arm"), read once.</summary>
    private BitmapSource? PartImage(string? source)
    {
        if (source is null) return null;
        int hash = source.LastIndexOf('#');
        if (hash < 0) return Image(source);
        if (_layerImages.TryGetValue(source, out var cached)) return cached;
        BitmapSource? bmp = null;
        try
        {
            string file = source[..hash], layer = source[(hash + 1)..];
            if (Characters.LayerSource(file, layer) is { } inside)
            {
                using var zip = ZipFile.OpenRead(file);
                if (zip.GetEntry(inside) is { } entry)
                {
                    using var stream = entry.Open();
                    using var copy = new MemoryStream();
                    stream.CopyTo(copy);
                    copy.Position = 0;
                    var decoder = BitmapDecoder.Create(copy, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
                    bmp = decoder.Frames[0];
                    bmp.Freeze();
                }
            }
        }
        catch (Exception e) when (e is IOException or InvalidDataException or NotSupportedException or UnauthorizedAccessException or FileFormatException)
        {
            bmp = null;
        }
        _layerImages[source] = bmp;
        return bmp;
    }
}
