using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>Things in the air: weather, dust, sparks, embers and a fire, from a place, a line, or the letters of a word.</summary>
public sealed partial class CompositionRenderer
{
    private Rect DrawParticles(DrawingContext dc, ElementNow n)
    {
        var e = n.E;
        // On a light page snow and dust are darker than the page, and what glows has hardly any light about it.
        bool light = IsLight(Paper) && !OnPicture(n) && n.Scene.Scene.Elements?.Any(x => x.Type == ElementType.Image && x.Width >= 0.9) != true;
        double halo = light ? 0.35 : 1;
        var s = ParticleMotion.Full(e.Particles ?? new ParticleSettings(), light);
        string kind = s.Kind.ToLowerInvariant();
        bool weather = kind is "snow" or "rain" or "dust" or "fog" or "embers" or "bubbles", air = s.From == "air" && s.Of is null, fire = kind == "fire", hot = ParticleMotion.Hot(s);
        double H = _height;
        double w = double.IsFinite(n.S.Width) ? n.S.Width * _width : fire ? 0.24 * H : air ? _width : weather ? _width * 1.1 : 0.05 * _width;
        double h = double.IsFinite(n.S.Height) ? n.S.Height * H : fire ? 0.36 * H : air || weather && s.From == "area" ? H : kind == "sparkles" ? w : 0.02 * H;
        // Embers and bubbles start below the frame unless they are placed; rain and snow placed by their top edge go on down to the frame's.
        double lift = 0;
        if (air && e.Y is not null && e.Height is null) { h = Math.Max(0.1 * H, 1.02 * H - n.S.Y * H); lift = h / 2; }
        else if (!air && s.Of is null && e.Y is null) lift = kind is "embers" or "bubbles" ? 0.54 * H : kind is "snow" or "rain" ? -0.56 * H : 0;
        var colours = e.Color is not null ? new[] { Tone(n, Accent) } : s.Colors!.Select(c => ColourOf(c, Colors.White)).ToArray();
        double until = double.IsInfinity(n.P.End) ? double.PositiveInfinity : Math.Max(0, n.P.End - n.P.Start - Math.Min(1, s.Life!.Value));
        double Much(double t) => Math.Clamp(n.P.Motion.At(n.P.Start + t).Value, 0, 1);
        var box = new Rect(-w / 2, -h / 2 + lift, Math.Max(1, w), Math.Max(1, h));
        Func<double, double, (double X, double Y)?>? start = null;
        if (s.Of is { Length: > 0 } of && (start = StartOn(n, of)) is null) return box;
        if (fire)
        {
            DrawFlames(dc, n, s, colours, box, Much(n.Age), halo);
            (w, lift) = (w * 0.6, lift + h * 0.2);
        }

        var inks = new Dictionary<int, (Brush Solid, Brush Soft, Color Tone)>();
        (Brush Solid, Brush Soft, Color Tone) Ink(Particle p)
        {
            // What is hot goes through its colours as it cools.
            int key = hot && colours.Length > 1 ? 1000 + (int)Math.Round(p.Age * 24) : p.Colour % colours.Length;
            if (inks.TryGetValue(key, out var known)) return known;
            var c = key < 1000 ? colours[key] : Between(colours, (key - 1000) / 24.0);
            return inks[key] = (Fill(c), Frozen(new RadialGradientBrush(c, Faint(c, 0))), c);
        }
        var streaks = new SortedDictionary<(int Colour, int Wide, int Strong), List<(Point From, Point To)>>();
        foreach (var p in ParticleMotion.At(s, n.Age, w / H, h / H, until, start, Much))
        {
            double x = p.X * H, y = p.Y * H + lift, r = p.Size * H * n.S.Size;
            if (p.Opacity <= 0.01) continue;
            if (s.Shape == "line" && !hot)
            {
                // Drops of about the same strength are drawn together.
                double v = Math.Sqrt(p.Dx * p.Dx + p.Dy * p.Dy);
                if (v <= 1e-6) continue;
                var key = (p.Colour % colours.Length, (int)Math.Round((0.8 + 1.9 * p.Near) * 2), (int)Math.Ceiling(p.Opacity * 10));
                if (!streaks.TryGetValue(key, out var lines)) streaks[key] = lines = new();
                lines.Add((new Point(x, y), new Point(x - p.Dx / v * r, y - p.Dy / v * r)));
                continue;
            }
            if (kind == "fog" && s.Shape == "soft") { DrawPuff(dc, p, colours[p.Colour % colours.Length], x, y, r); continue; }
            var (solid, soft, tone) = Ink(p);
            dc.PushOpacity(p.Opacity);
            switch (s.Shape)
            {
                case "soft":
                    if (hot)
                    {
                        dc.PushOpacity(halo);
                        dc.DrawEllipse(Ink(p with { Age = Math.Min(1, p.Age + 0.25) }).Soft, null, new Point(x, y), r * 2.4, r * 2.4);
                        dc.Pop();
                    }
                    dc.DrawEllipse(soft, null, new Point(x, y), r, r);
                    if (hot && light) dc.DrawEllipse(solid, null, new Point(x, y), r * 0.3, r * 0.3);
                    break;
                case "line":
                {
                    double v = Math.Sqrt(p.Dx * p.Dx + p.Dy * p.Dy);
                    if (v <= 1e-6) break;
                    // The faster, the longer: a bright head, a tail that gives out, and a little light about it.
                    double far = r * Math.Clamp(0.5 + v / Math.Max(1e-6, s.Speed!.Value) * 0.9, 0.5, 2.4);
                    Point head = new(x, y), middle = new(x - p.Dx / v * far * 0.5, y - p.Dy / v * far * 0.5), tail = new(x - p.Dx / v * far, y - p.Dy / v * far);
                    if (hot)
                    {
                        dc.PushOpacity(0.3 * halo);
                        dc.DrawEllipse(Ink(p with { Age = Math.Min(1, p.Age + 0.3) }).Soft, null, middle, far * 0.9 + 4 * U, far * 0.9 + 4 * U);
                        dc.Pop();
                    }
                    dc.DrawLine(Line(Faint(tone, 120), Math.Max(1, 1.5 * U)), head, tail);
                    dc.DrawLine(Line(tone, Math.Max(1, 2.6 * U)), head, middle);
                    break;
                }
                case "square":
                    // A paper square turning over as it falls.
                    dc.PushTransform(new MatrixTransform(Tumbled(p.Turn, x, y)));
                    dc.DrawRectangle(solid, null, new Rect(-r / 2, -r * 0.32, r, r * 0.64));
                    dc.Pop();
                    break;
                case "star":
                {
                    var g = new StreamGeometry();
                    using (var c = g.Open())
                    {
                        c.BeginFigure(new Point(x, y - r), true, true);
                        foreach (var (px, py, qx, qy) in new[] { (0.12, -0.12, 1.0, 0.0), (0.12, 0.12, 0.0, 1.0), (-0.12, 0.12, -1.0, 0.0), (-0.12, -0.12, 0.0, -1.0) })
                            c.QuadraticBezierTo(new Point(x + px * r, y + py * r), new Point(x + qx * r, y + qy * r), true, false);
                    }
                    g.Freeze();
                    dc.DrawGeometry(solid, null, g);
                    break;
                }
                default:
                    dc.DrawEllipse(solid, null, new Point(x, y), r / 2, r / 2);
                    if (kind == "bubbles") dc.DrawEllipse(Fill(Color.FromArgb(0xB0, 255, 255, 255)), null, new Point(x - r * 0.16, y - r * 0.16), r * 0.1, r * 0.1);
                    break;
            }
            dc.Pop();
        }
        foreach (var ((colour, wide, strong), lines) in streaks)
        {
            var g = new StreamGeometry();
            using (var c = g.Open())
                foreach (var (from, to) in lines) { c.BeginFigure(from, false, false); c.LineTo(to, true, false); }
            g.Freeze();
            var tone = colours[colour];
            dc.DrawGeometry(null, Line(Faint(tone, (byte)(tone.A * strong / 10)), Math.Max(0.75, wide / 2.0 * U)), g);
        }
        return box;

        static Matrix Tumbled(double turn, double x, double y)
        {
            var m = Matrix.Identity;
            m.Scale(1, Math.Cos(turn * 1.7));
            m.Rotate(turn * 57);
            m.Translate(x, y);
            return m;
        }
    }

    private static Color Between(Color[] colours, double share)
    {
        double at = Math.Clamp(share, 0, 1) * (colours.Length - 1);
        int i = Math.Min(colours.Length - 2, (int)at);
        double k = at - i;
        byte Mix(byte a, byte b) => (byte)Math.Round(a + (b - a) * k);
        var (one, two) = (colours[i], colours[i + 1]);
        return Color.FromArgb(Mix(one.A, two.A), Mix(one.R, two.R), Mix(one.G, two.G), Mix(one.B, two.B));
    }

    /// <summary>A bank of fog: a wide, uneven cloud that turns very slowly as it goes by.</summary>
    private void DrawPuff(DrawingContext dc, Particle p, Color colour, double x, double y, double r)
    {
        double strong = p.Opacity * Math.Min(1, colour.A / 255.0 * 3.4);
        if (strong <= 0.004) return;
        dc.PushOpacity(strong);
        dc.PushTransform(new RotateTransform(p.Turn * 9, x, y));
        dc.DrawRectangle(SmokePuff(Color.FromRgb(colour.R, colour.G, colour.B)), null, new Rect(x - r * 1.25, y - r * 0.8, r * 2.5, r * 1.6));
        dc.Pop();
        dc.Pop();
    }

    // ------------------------------------------------------------------ a fire

    private readonly Dictionary<string, (string Recipe, BitmapSource Picture)> _made = new(StringComparer.Ordinal);

    /// <summary>A picture made from numbers alone: known by them, so a frame is the same frame described or painted.</summary>
    private BitmapSource Made(string slot, string recipe, int w, int h, Func<byte[]> make)
    {
        if (_describing)
        {
            _standIn = true;
            return PictureFingerprint.StandIn("made|" + recipe);
        }
        if (_made.TryGetValue(slot, out var kept) && kept.Recipe == recipe) return kept.Picture;
        var picture = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, make(), w * 4);
        picture.Freeze();
        PictureFingerprint.NameAs(picture, "made|" + recipe);
        if (_made.Count > 12) _made.Clear();
        _made[slot] = (recipe, picture);
        return picture;
    }

    private void DrawFlames(DrawingContext dc, ElementNow n, ParticleSettings s, Color[] colours, Rect box, double much, double halo)
    {
        double strong = Math.Clamp((s.Amount ?? 1) * much, 0, 2) * n.S.Size;
        if (strong <= 0.02) return;
        double scale = Math.Min(1, 520 / Math.Max(box.Width, box.Height)), t = Math.Round(n.Age * (0.4 + 0.6 * s.Speed!.Value / 0.3) + 7, 4), lean = Math.Round(s.Wind!.Value * 2.2, 4);
        // As it lights and dies down it is a lower fire, not a fainter one.
        double tall = Math.Round(0.35 + 0.65 * Math.Min(1, strong), 4) + Math.Max(0, strong - 1) * 0.25;
        int w = Math.Max(8, (int)Math.Round(box.Width * scale)), h = Math.Max(8, (int)Math.Round(box.Height * scale));
        var inks = colours.Length > 1 ? colours : new[] { Between(new[] { Colors.White, colours[0] }, 0.3), colours[0], Between(new[] { colours[0], Colors.Black }, 0.45) };
        // Its light on what is round it, never quite still.
        double flicker = 0.85 + 0.1 * Motion.Wander(t * 2.3, 5) + 0.05 * Motion.Wander(t * 7, 6);
        var light = inks[Math.Min(inks.Length - 1, inks.Length / 2)];
        dc.PushOpacity(Math.Clamp(0.3 * halo * flicker * Math.Min(1, strong * 1.4), 0, 1));
        dc.DrawEllipse(Frozen(new RadialGradientBrush(light, Faint(light, 0))), null, new Point(0, box.Y + box.Height * (1 - 0.32 * tall)), box.Width * 1.15, box.Height * 0.8);
        dc.Pop();
        string recipe = FormattableString.Invariant($"flames|{w}|{h}|{t:R}|{tall:R}|{lean:R}|{s.Seed}|{string.Join(",", inks.Select(c => c.ToString(System.Globalization.CultureInfo.InvariantCulture)))}");
        dc.DrawImage(Made("flames " + ItemName(n.Scene, n.P) + "/" + n.Copy, recipe, w, h, () => PixelEffectWork.Flames(w, h, t, tall, lean, s.Seed, inks.Select(c => ((double)c.R, (double)c.G, (double)c.B)).ToArray())), box);
    }

    // ------------------------------------------------------------------ from the letters of a word

    /// <summary>The lines round something, as places along their whole length.</summary>
    private sealed class Edges
    {
        private readonly List<(Point From, Point To, double End)> _lines = new();
        private double _length;

        public void Add(Geometry shape, Matrix at)
        {
            foreach (var figure in shape.GetFlattenedPathGeometry(0.4, ToleranceType.Absolute).Figures)
            {
                Point first = at.Transform(figure.StartPoint), now = first;
                foreach (var segment in figure.Segments)
                    foreach (var p in segment is PolyLineSegment many ? many.Points : segment is LineSegment one ? new PointCollection { one.Point } : new PointCollection())
                        now = To(now, at.Transform(p));
                if (figure.IsClosed) To(now, first);
            }
        }

        private Point To(Point from, Point to)
        {
            double far = (to - from).Length;
            if (far > 1e-9) _lines.Add((from, to, _length += far));
            return to;
        }

        public bool Empty => _lines.Count == 0;

        /// <summary>A place on it: <paramref name="share"/> (0 to 1) of the way along all of it.</summary>
        public Point At(double share)
        {
            double at = Math.Clamp(share, 0, 1) * _length;
            int low = 0, high = _lines.Count - 1;
            while (low < high) { int mid = (low + high) / 2; if (_lines[mid].End < at) low = mid + 1; else high = mid; }
            var (from, to, end) = _lines[low];
            double far = (to - from).Length;
            return to + (from - to) * Math.Clamp((end - at) / Math.Max(1e-9, far), 0, 1);
        }
    }

    /// <summary>The lines of a drawing: round its letters when it has some, else round its shapes, else round its picture. Null when it has none.</summary>
    private static Edges? EdgesOf(Drawing drawing, Matrix then)
    {
        var (letters, shapes) = (new Edges(), new Edges());
        Rect? picture = null;
        Matrix place = then;
        void Walk(Drawing d, Matrix at)
        {
            switch (d)
            {
                case DrawingGroup group:
                    var own = group.Transform is { } t ? t.Value * at : at;
                    foreach (var child in group.Children) Walk(child, own);
                    break;
                case GlyphRunDrawing { GlyphRun: { } run }: letters.Add(run.BuildGeometry(), at); break;
                case GeometryDrawing { Geometry: { } shape }: shapes.Add(shape, at); break;
                case ImageDrawing image: (picture, place) = (image.Rect, at); break;
            }
        }
        Walk(drawing, then);
        if (!letters.Empty) return letters;
        if (!shapes.Empty) return shapes;
        if (picture is not { } r) return null;
        shapes.Add(new RectangleGeometry(r), place);
        return shapes;
    }

    private readonly Dictionary<(int Scene, PlannedElement? Of, int Tenth), Edges?> _edges = new();
    private (FormattedText Title, Point At)? _titleDrawn;

    /// <summary>Where particles start that come off the letters or the outline of something; null when there is no such thing.</summary>
    private Func<double, double, (double X, double Y)?>? StartOn(ElementNow n, string of)
    {
        double ox = n.S.X * _width, oy = n.S.Y * _height, H = _height;
        var now = n.Scene;
        var source = now.Plan.Find(of);
        if (source is null && !of.Equals("title", StringComparison.OrdinalIgnoreCase) || source?.Element.Type is ElementType.Particles or ElementType.Bodies or ElementType.Adjust) return null;
        return (share, born) =>
        {
            // As it stood when this one set off (to a tenth of a second): what is in the air does not go along with it.
            int tenth = source is null ? 0 : (int)Math.Floor((n.P.Start + born) * 10 + 1e-6);
            var key = (now.Index, source, tenth);
            if (!_edges.TryGetValue(key, out var line))
            {
                if (_edges.Count > 400) _edges.Clear();
                _edges[key] = line = source is null ? OfTitle(now) : OfElement(now, source, tenth / 10.0);
            }
            if (line is null || line.Empty) return null;
            var p = line.At(share);
            return ((p.X - ox) / H, (p.Y - oy) / H);
        };
    }

    private Edges? OfElement(SceneNow now, PlannedElement source, double at)
    {
        if (at < source.Start || at >= source.End) return null;
        var then = new SceneNow { Index = now.Index, Scene = now.Scene, Plan = now.Plan, T = at, Seen = at, Length = now.Length };
        if (Stand(then, source, at, 0) is not { } stands) return null;
        var e = source.Element;
        // Back from the frame to the scene: the camera shows both alike afterwards.
        var back = e.Fixed ?? e.Type is ElementType.LowerThird or ElementType.Reminder ? Matrix.Identity : CameraAt(then, 1 + e.Depth * Math.Clamp(now.Scene.Camera?.Depth ?? 0, 0, 1));
        if (back.HasInverse) back.Invert(); else back = Matrix.Identity;
        return EdgesOf(stands.Drawing, back);
    }

    /// <summary>The title of a card, where it stands when it is all there.</summary>
    private Edges? OfTitle(SceneNow now)
    {
        if (now.Scene.Kind != SceneKind.Card) return null;
        var (kept, map) = (_titleDrawn, _screenMap);
        _titleDrawn = null;
        var aside = new DrawingGroup();
        using (var d = aside.Open()) DrawContent(d, now.Index, now.Scene, now.Length);
        var title = _titleDrawn;
        (_titleDrawn, _screenMap) = (kept, map);
        if (title is not { } drawn) return null;
        var letters = new DrawingGroup();
        using (var d = letters.Open()) d.DrawText(drawn.Title, drawn.At);
        return EdgesOf(letters, Matrix.Identity);
    }
}
