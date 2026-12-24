using System.Windows;
using System.Windows.Media;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>
/// Layers scenes: a stack of flat layers seen from above at an angle. It lifts apart so every layer shows, each layer
/// is pointed out with a numbered mark and a line to its name, and it can come back together. Each layer is a solid
/// slab with rounded corners, its sides shaded by which way they face, in one of four looks: plain, glass, screen or a
/// circuit board.
/// </summary>
public sealed partial class CompositionRenderer
{
    /// <summary>How the stack is seen: turned 38 degrees, from 32 degrees above.</summary>
    private const double LayerTurn = 38 * Math.PI / 180, LayerTilt = 32 * Math.PI / 180;

    /// <summary>Where a point of the stack (x across, y up, z toward the viewer) is on the screen.</summary>
    private readonly record struct LayerView(double Cx, double Cy, double S)
    {
        public Point P(double x, double y, double z) =>
            new(Cx + S * (x * Math.Cos(LayerTurn) - z * Math.Sin(LayerTurn)),
                Cy + S * ((x * Math.Sin(LayerTurn) + z * Math.Cos(LayerTurn)) * Math.Sin(LayerTilt) - y * Math.Cos(LayerTilt)));
        /// <summary>Where a direction across the floor (x, z) goes on the screen, without the place.</summary>
        public Vector V(double x, double z) => P(x, 0, z) - P(0, 0, 0);
    }

    /// <summary>A layer's outline seen from above: a rectangle with rounded corners, round the right way.</summary>
    private static List<(double X, double Z)> LayerOutline(double w, double d, double round)
    {
        var points = new List<(double, double)>();
        double r = Math.Min(round, Math.Min(w, d) / 2);
        (double cx, double cz, double from)[] corners =
            { (w / 2 - r, -d / 2 + r, -Math.PI / 2), (w / 2 - r, d / 2 - r, 0), (-w / 2 + r, d / 2 - r, Math.PI / 2), (-w / 2 + r, -d / 2 + r, Math.PI) };
        foreach (var (cx, cz, from) in corners)
            for (int k = 0; k <= 6; k++)
            {
                double a = from + Math.PI / 2 * k / 6;
                points.Add((cx + r * Math.Cos(a), cz + r * Math.Sin(a)));
            }
        return points;
    }

    private static StreamGeometry LayerFace(LayerView v, IReadOnlyList<(double X, double Z)> outline, double y, double dx = 0, double dz = 0)
    {
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(v.P(outline[0].X + dx, y, outline[0].Z + dz), true, true);
            ctx.PolyLineTo(outline.Skip(1).Select(p => v.P(p.X + dx, y, p.Z + dz)).ToList(), true, true);
        }
        g.Freeze();
        return g;
    }

    private sealed record LayerLook(string Look, Color Base, bool Light);

    private LayerLook LookOfLayer(StackLayer l, int k)
    {
        string look = (l.Look ?? "plain").ToLowerInvariant();
        var fallback = look switch
        {
            "glass" => Color.FromRgb(0xCF, 0xE3, 0xF5),
            "screen" => Color.FromRgb(0x1A, 0x20, 0x2B),
            "board" => Color.FromRgb(0x2E, 0x7D, 0x5B),
            _ => ColourOf(Layered.Colours[k % Layered.Colours.Length], Colors.SteelBlue),
        };
        var c = ColourOf(l.Colour, fallback);
        return new LayerLook(look, c, Luminance(c) > 0.55);
    }

    private void DrawLayers(DrawingContext dc, int index, Scene s, double local)
    {
        if (s.Layers is not { } stack || stack.Items.Count == 0 || _timeline.Lesson(index)?.Layers is not { } times) return;
        var area = LessonArea(index);
        if (s.Title is { Length: > 0 } heading)
        {
            var t = Text(TitleWords(heading), 40 * U, CardText, Bold, area.Width, 1);
            Put(dc, t, new Point(area.X + (area.Width - t.Width) / 2, area.Y));
            area = new Rect(area.X, area.Y + t.Height + 20 * U, area.Width, Math.Max(40 * U, area.Height - t.Height - 20 * U));
        }
        var all = area;
        area = UnderRequest(stack, area);
        double now = _poster ? times.Shown.LastOrDefault() + LayerTimes.ShowSeconds : local;
        double open = _poster ? 1 : times.Open(now);
        var (lit, litAmount) = _poster ? (-1, 0.0) : times.Lit(now);
        bool left = string.Equals(stack.Side, "left", StringComparison.OrdinalIgnoreCase);

        var back = ColourOf(C.Canvas.Background, Color.FromRgb(0x1E, 0x29, 0x3B));
        var textColour = CardText is SolidColorBrush sb ? sb.Color : Colors.White;
        var muted = Frozen(new SolidColorBrush(Mix(textColour, back, 0.3)));
        int n = stack.Items.Count;
        var (w, d) = Layered.ShapeOf(stack);
        var outline = LayerOutline(w, d, 0.07 * Math.Min(w, d) + 0.02);
        var thick = stack.Items.Select(Layered.ThicknessOf).ToArray();
        double gap = Math.Clamp(1.5 / n, 0.2, 0.55);
        double BlockTop(StackLayer l) => (l.Blocks ?? new()).Select(b => b.Count == 5 ? b[4] * 0.25 : 0.04).DefaultIfEmpty(0).Max();

        // Heights, the bottom layer first resting at 0: together, and apart.
        double[] Bottoms(double amount)
        {
            var y = new double[n];
            double at = 0;
            for (int k = n - 1; k >= 0; k--) { y[k] = at; at += thick[k] + gap * amount; }
            return y;
        }
        var apart = Bottoms(1);
        double apartTop = apart[0] + thick[0] + BlockTop(stack.Items[0]) + 0.08;

        // The stack's room, beside the names, and the scale that fits it when it is all the way apart.
        double sign = RequestRoom(stack, area), split = area.Width * (RequestAbove(stack) ? 0.62 : 0.56);
        var room = left ? new Rect(area.Right - split, area.Y, split - sign, area.Height) : new Rect(area.X + sign, area.Y, split - sign, area.Height);
        var unit = new LayerView(0, 0, 1);
        var corners = new[] { (-w / 2, -d / 2), (w / 2, -d / 2), (w / 2, d / 2), (-w / 2, d / 2) };
        var spots = corners.SelectMany(c => new[] { unit.P(c.Item1, 0, c.Item2), unit.P(c.Item1, apartTop, c.Item2) }).ToList();
        double minX = spots.Min(p => p.X), maxX = spots.Max(p => p.X), minY = spots.Min(p => p.Y), maxY = spots.Max(p => p.Y) + 0.12;
        double scale = Math.Min(room.Width * 0.9 / (maxX - minX), room.Height * 0.9 / (maxY - minY));
        double cx = room.X + room.Width / 2 - scale * (minX + maxX) / 2;
        double cyApart = room.Y + room.Height / 2 - scale * (minY + maxY) / 2;

        // Together it sits larger in the middle of the whole space; as it lifts apart it glides aside to its room,
        // so the camera seems to follow it.
        (double MinX, double MaxX, double MinY, double MaxY) Bounds(double top)
        {
            var at = corners.SelectMany(c => new[] { unit.P(c.Item1, 0, c.Item2), unit.P(c.Item1, top, c.Item2) }).ToList();
            return (at.Min(p => p.X), at.Max(p => p.X), at.Min(p => p.Y), at.Max(p => p.Y) + 0.12);
        }
        double togetherTop = thick.Sum() + BlockTop(stack.Items[0]) + 0.08;
        var whole = Bounds(togetherTop);
        double scaleTogether = Math.Min(scale * 1.6, Math.Min(area.Width * 0.5 / (whole.MaxX - whole.MinX), area.Height * 0.62 / (whole.MaxY - whole.MinY)));
        var bottoms = Bottoms(open);
        var nowBounds = Bounds(bottoms[0] + thick[0] + BlockTop(stack.Items[0]) + 0.08);
        double sNow = scaleTogether + (scale - scaleTogether) * open;
        double tx = area.X + area.Width / 2 + (room.X + room.Width / 2 - area.X - area.Width / 2) * open;
        double ty = area.Y + area.Height / 2 + (room.Y + room.Height / 2 - area.Y - area.Height / 2) * open;
        var view = new LayerView(tx - sNow * (nowBounds.MinX + nowBounds.MaxX) / 2, ty - sNow * (nowBounds.MinY + nowBounds.MaxY) / 2, sNow);
        bool asked = times.Request is { } request && now >= request.Start;
        if (lit >= 0) bottoms[lit] += (asked ? 0.02 : 0.07) * litAmount;
        // A name written on a lower layer shows only once the layer above has lifted clear of it.
        double written = Math.Clamp((open - 0.85) / 0.15, 0, 1);

        // A soft shadow on the floor under it.
        var floor = view.P(0, -0.06, 0);
        var shade = new RadialGradientBrush(Color.FromArgb(70, 0, 0, 0), Color.FromArgb(0, 0, 0, 0));
        shade.Freeze();
        double spanX = (nowBounds.MaxX - nowBounds.MinX) * sNow * 0.5, spanY = (Math.Abs(view.V(w, 0).Y) + Math.Abs(view.V(0, d).Y)) * 0.75;
        dc.DrawEllipse(shade, null, floor, spanX, Math.Max(spanY, 12 * U));

        // The layers, the bottom one first so each lies over the one under it.
        var anchors = new Point[n];
        for (int k = n - 1; k >= 0; k--)
        {
            var look = LookOfLayer(stack.Items[k], k);
            double dim = lit >= 0 && k != lit && !asked ? 1 - 0.35 * litAmount : 1;
            if (dim < 1) dc.PushOpacity(dim);
            DrawLayerSlab(dc, view, outline, stack.Items[k], look, k, bottoms[k], bottoms[k] + thick[k], w, d, k == lit ? litAmount : 0, k == 0 ? 1 : written);
            if (dim < 1) dc.Pop();
            // Its mark sits near the corner on the names' side, which the layer above never hides once it is apart.
            var (ax, az) = left ? (-w / 2 * 0.86, d / 2 * 0.86) : (w / 2 * 0.86, -d / 2 * 0.86);
            anchors[k] = view.P(ax, bottoms[k] + thick[k], az);
        }

        DrawLayerNames(dc, stack, times, now, area, room, left, anchors, lit, litAmount, muted, new LayerView(cx, cyApart, scale), apart, thick, w, d);
        DrawLayerRequest(dc, stack, times, now, all, left, new LayerView(cx, cyApart, scale), apart, view, bottoms, thick, w, d);
    }

    private void DrawLayerSlab(DrawingContext dc, LayerView v, IReadOnlyList<(double X, double Z)> outline, StackLayer layer,
        LayerLook look, int k, double y0, double y1, double w, double d, double lit, double written = 0)
    {
        bool glass = look.Look == "glass";
        byte sideAlpha = glass ? (byte)130 : (byte)255;
        var edge = Mix(look.Base, Colors.Black, look.Light ? 0.42 : 0.5);
        var edgePen = FrozenPen(new Pen(Frozen(new SolidColorBrush(glass ? Color.FromArgb(220, 255, 255, 255) : edge)), 1.3 * U) { LineJoin = PenLineJoin.Round });

        // The sides that face the viewer, each shaded by which way it faces: lighter toward the left, where the light is.
        int m = outline.Count;
        double ox = outline.Average(p => p.X), oz = outline.Average(p => p.Z);
        for (int i = 0; i < m; i++)
        {
            var a = outline[i]; var b = outline[(i + 1) % m];
            double nx = b.Z - a.Z, nz = -(b.X - a.X), len = Math.Sqrt(nx * nx + nz * nz);
            if (len < 1e-9) continue;
            nx /= len; nz /= len;
            if (nx * ((a.X + b.X) / 2 - ox) + nz * ((a.Z + b.Z) / 2 - oz) < 0) { nx = -nx; nz = -nz; }
            double toward = nx * Math.Sin(LayerTurn) + nz * Math.Cos(LayerTurn);
            if (toward <= 1e-6) continue;
            double across = nx * Math.Cos(LayerTurn) - nz * Math.Sin(LayerTurn);
            var c = Mix(look.Base, Colors.Black, 0.2 + 0.16 * across);
            var brush = Frozen(new SolidColorBrush(Color.FromArgb(sideAlpha, c.R, c.G, c.B)));
            var g = new StreamGeometry();
            using (var ctx = g.Open())
            {
                ctx.BeginFigure(v.P(a.X, y0, a.Z), true, true);
                ctx.PolyLineTo(new[] { v.P(b.X, y0, b.Z), v.P(b.X, y1, b.Z), v.P(a.X, y1, a.Z) }, true, true);
            }
            g.Freeze();
            dc.DrawGeometry(brush, glass ? null : FrozenPen(new Pen(brush, 0.8)), g);
        }

        // The top, lighter at the back where the light falls.
        var top = LayerFace(v, outline, y1);
        var bounds = top.Bounds;
        Color hi = glass ? Color.FromArgb(95, 255, 255, 255) : Mix(look.Base, Colors.White, look.Look == "screen" ? 0.1 : 0.16);
        Color lo = glass ? Color.FromArgb(60, look.Base.R, look.Base.G, look.Base.B) : look.Base;
        var fill = new LinearGradientBrush(hi, lo, new Point(0, 0), new Point(0.7, 1)) { MappingMode = BrushMappingMode.RelativeToBoundingBox };
        fill.Freeze();
        dc.DrawGeometry(fill, null, top);

        dc.PushClip(top);
        switch (look.Look)
        {
            case "glass":
            case "screen":
            {
                // A shine across it: a broad soft band and a thin bright one beside it.
                var sheen = Frozen(new SolidColorBrush(Color.FromArgb(look.Look == "glass" ? (byte)80 : (byte)26, 255, 255, 255)));
                var thin = Frozen(new SolidColorBrush(Color.FromArgb(look.Look == "glass" ? (byte)120 : (byte)40, 255, 255, 255)));
                DrawBand(dc, v, y1, w, d, -0.2, 0.18, sheen);
                DrawBand(dc, v, y1, w, d, 0.08, 0.04, thin);
                if (look.Look == "screen")
                {
                    // The dark glass inside its frame.
                    var inner = LayerFace(v, LayerOutline(w * 0.9, d * 0.93, 0.05 * Math.Min(w, d)), y1);
                    dc.DrawGeometry(null, FrozenPen(new Pen(Frozen(new SolidColorBrush(Color.FromArgb(60, 255, 255, 255))), 0.9 * U)), inner);
                }
                break;
            }
            case "board":
                DrawTraces(dc, v, y1, w, d, k, Mix(look.Base, Colors.White, 0.38));
                break;
        }
        dc.Pop();
        dc.DrawGeometry(null, edgePen, top);
        if (lit > 0)
            dc.DrawGeometry(null, FrozenPen(new Pen(Frozen(new SolidColorBrush(Color.FromArgb((byte)(230 * lit), Accent.R, Accent.G, Accent.B))), 3.2 * U) { LineJoin = PenLineJoin.Round }), top);

        // Blocks standing on it, the far ones first.
        if (layer.Blocks is { Count: > 0 } blocks)
        {
            var chip = look.Look == "board" ? Color.FromRgb(0x23, 0x27, 0x2E) : look.Light ? Mix(look.Base, Colors.Black, 0.3) : Mix(look.Base, Colors.White, 0.35);
            foreach (var b in blocks.Where(b => b.Count is 4 or 5).OrderBy(b => (b[0] + b[2] / 2) * Math.Sin(LayerTurn) + (b[1] + b[3] / 2) * Math.Cos(LayerTurn)))
            {
                double bx = -w / 2 + b[0] * w, bz = -d / 2 + b[1] * d, bw = b[2] * w, bd = b[3] * d, bh = b.Count == 5 ? b[4] * 0.25 : 0.04;
                var shape = LayerOutline(bw, bd, 0.012).Select(p => (p.X + bx + bw / 2, p.Z + bz + bd / 2)).ToList();
                DrawLayerSlab(dc, v, shape, new StackLayer(), new LayerLook("plain", chip, Luminance(chip) > 0.55), k, y1, y1 + bh, bw, bd, 0);
            }
        }
        else if ((layer.Written ?? look.Look == "plain") && written > 0)
        {
            if (written < 1) dc.PushOpacity(written);
            DrawLyingName(dc, v, layer.Name ?? "", y1, w, d, look);
            if (written < 1) dc.Pop();
        }
    }

    /// <summary>A band of light across a layer's top, from its back left toward its front right.</summary>
    private static void DrawBand(DrawingContext dc, LayerView v, double y, double w, double d, double at, double width, Brush brush)
    {
        double big = w + d;
        // The band runs along x - z = constant, so it crosses the layer from corner to corner.
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            double a0 = at * big, a1 = (at + width) * big;
            ctx.BeginFigure(v.P(a0 - big, y, -big), true, true);
            ctx.PolyLineTo(new[] { v.P(a0 + big, y, big), v.P(a1 + big, y, big), v.P(a1 - big, y, -big) }, true, true);
        }
        g.Freeze();
        dc.DrawGeometry(brush, null, g);
    }

    /// <summary>The copper lines of a circuit board: paths with square turns and a pad at each end, the same every frame.</summary>
    private void DrawTraces(DrawingContext dc, LayerView v, double y, double w, double d, int seed, Color colour)
    {
        var pen = FrozenPen(new Pen(Frozen(new SolidColorBrush(Color.FromArgb(170, colour.R, colour.G, colour.B))), 1.4 * U) { LineJoin = PenLineJoin.Round });
        var pad = Frozen(new SolidColorBrush(Color.FromArgb(200, colour.R, colour.G, colour.B)));
        var random = new Random(9173 + seed * 31);
        for (int path = 0; path < 9; path++)
        {
            double x = (random.NextDouble() - 0.5) * w * 0.84, z = (random.NextDouble() - 0.5) * d * 0.84;
            var points = new List<Point> { v.P(x, y, z) };
            for (int turn = 0; turn < 3; turn++)
            {
                if (turn % 2 == 0) x = Math.Clamp(x + (random.NextDouble() - 0.5) * w * 0.7, -w * 0.44, w * 0.44);
                else z = Math.Clamp(z + (random.NextDouble() - 0.5) * d * 0.7, -d * 0.44, d * 0.44);
                points.Add(v.P(x, y, z));
            }
            var g = new StreamGeometry();
            using (var ctx = g.Open())
            {
                ctx.BeginFigure(points[0], false, false);
                ctx.PolyLineTo(points.Skip(1).ToList(), true, true);
            }
            g.Freeze();
            dc.DrawGeometry(null, pen, g);
            dc.DrawEllipse(pad, null, points[0], 2.6 * U, 1.6 * U);
            dc.DrawEllipse(pad, null, points[^1], 2.6 * U, 1.6 * U);
        }
    }

    /// <summary>
    /// A layer's name written on its top, lying flat: along its longer side, read from the left, near its front edge,
    /// the part the layer above leaves in view once the stack is apart.
    /// </summary>
    private void DrawLyingName(DrawingContext dc, LayerView v, string name, double y, double w, double d, LayerLook look)
    {
        if (name.Length == 0) return;
        // Dark or light lettering, whichever stands out more on the layer's colour.
        bool dark = LookCheck.Contrast(look.Base, Ink) >= LookCheck.Contrast(look.Base, Colors.White);
        var ink = dark ? Mix(look.Base, Ink, 0.8) : Mix(look.Base, Colors.White, 0.88);
        var text = Text(name, 60, Frozen(new SolidColorBrush(ink)), Bold, 100000, 1);
        // Along x when the layer is wider than deep; otherwise along it from front to back, so it reads up and to the right.
        bool along = w >= d;
        var (ax, az) = along ? (1.0, 0.0) : (0.0, -1.0);
        var (dx, dz) = along ? (0.0, 1.0) : (1.0, 0.0);
        double length = along ? w : d, across = along ? d : w;
        double f = Math.Min(length * 0.74 / text.Width, across * 0.3 / text.Height);
        var a = v.V(ax, az) * f; var down = v.V(dx, dz) * f;
        // Too small to read at this size: leave it off.
        if (text.Height * Math.Abs(down.Y) < 13 * U) return;
        // Centred along it, and moved toward the front edge across it.
        double toFront = Math.Max(0, across / 2 - text.Height * f / 2 - across * 0.1);
        double ox = -(ax * text.Width + dx * text.Height) * f / 2 + dx * toFront, oz = -(az * text.Width + dz * text.Height) * f / 2 + dz * toFront;
        var origin = v.P(ox, y, oz);
        dc.PushTransform(new MatrixTransform(new Matrix(a.X, a.Y, down.X, down.Y, origin.X, origin.Y)));
        Put(dc, text, new Point(0, 0));
        dc.Pop();
    }

    /// <summary>
    /// The names beside the stack: a numbered mark, the name and its note, with a line from the mark to the layer. Each
    /// row sits level with its layer when it is apart, pushed down only as far as it must be to clear the row above.
    /// </summary>
    private void DrawLayerNames(DrawingContext dc, LayerStack stack, LayerTimes times, double now, Rect area, Rect room, bool left,
        Point[] anchors, int lit, double litAmount, Brush muted, LayerView apartView, double[] apart, double[] thick, double w, double d)
    {
        int n = stack.Items.Count;
        double badge = 17 * U, gapX = 26 * U;
        double colX = left ? area.X : room.Right + gapX;
        double colW = left ? room.X - gapX - area.X : area.Right - colX;
        double textX = left ? colX : colX + badge * 2 + 14 * U, textW = Math.Max(80 * U, colW - badge * 2 - 14 * U);
        var names = stack.Items.Select(l => Text(l.Name ?? "", 30 * U, CardText, Bold, textW, 1)).ToArray();
        var notes = stack.Items.Select(l => l.Note is { Length: > 0 } note ? Text(note, 22 * U, muted, Regular, textW, 2) : null).ToArray();
        var heights = Enumerable.Range(0, n).Select(k => names[k].Height + (notes[k] is { } t ? t.Height + 2 * U : 0)).ToArray();

        // Rows level with each layer's mark when the stack is all the way apart.
        var (ax, az) = left ? (-w / 2 * 0.86, d / 2 * 0.86) : (w / 2 * 0.86, -d / 2 * 0.86);
        var rowsAt = Enumerable.Range(0, n).Select(k => apartView.P(ax, apart[k] + thick[k], az).Y).ToArray();
        // Clear the row above; then, if the last runs off the bottom, move them all up. Many rows stand closer together.
        var tops = new double[n];
        double gapY = Math.Clamp((area.Height - heights.Sum()) / Math.Max(1, n - 1), 2 * U, 16 * U);
        for (int k = 0; k < n; k++)
        {
            double want = rowsAt[k] - names[k].Height / 2;
            tops[k] = k == 0 ? want : Math.Max(want, tops[k - 1] + heights[k - 1] + gapY);
        }
        double over = tops[^1] + heights[^1] - area.Bottom;
        if (over > 0) for (int k = 0; k < n; k++) tops[k] -= over;
        double under = area.Y - tops[0];
        if (under > 0) for (int k = 0; k < n; k++) tops[k] += under;

        for (int k = 0; k < n; k++)
        {
            double came = _poster ? 1 : times.Named(k, now);
            if (came <= 0) continue;
            var look = LookOfLayer(stack.Items[k], k);
            bool isLit = k == lit && litAmount > 0;
            double rowMid = tops[k] + names[k].Height / 2;
            var mark = new Point(left ? colX + colW - badge : colX + badge, rowMid);
            var lineEnd = new Point(mark.X + (left ? badge + 4 * U : -badge - 4 * U), rowMid);

            // The line is drawn first, from the layer out to the row.
            double drawn = Math.Clamp(came / 0.55, 0, 1);
            var from = anchors[k];
            var lineColour = isLit ? Accent : Mix(CardText is SolidColorBrush b ? b.Color : Colors.White, Colors.Transparent, 0.45);
            var pen = FrozenPen(new Pen(Frozen(new SolidColorBrush(lineColour)), (isLit ? 2.6 : 1.8) * U) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round });
            var elbow = new Point(from.X + (lineEnd.X - from.X) * 0.55, from.Y);
            double first = (elbow - from).Length, second = (lineEnd - elbow).Length, total = first + second, upTo = total * VideoPlan.Ease(drawn);
            if (upTo > 0)
            {
                var g = new StreamGeometry();
                using (var ctx = g.Open())
                {
                    ctx.BeginFigure(from, false, false);
                    if (upTo <= first) ctx.LineTo(from + (elbow - from) * (upTo / Math.Max(1e-6, first)), true, true);
                    else
                    {
                        ctx.LineTo(elbow, true, true);
                        ctx.LineTo(elbow + (lineEnd - elbow) * ((upTo - first) / Math.Max(1e-6, second)), true, true);
                    }
                }
                g.Freeze();
                dc.DrawGeometry(null, pen, g);
            }
            dc.DrawEllipse(Frozen(new SolidColorBrush(lineColour)), null, from, 3.6 * U * Math.Min(1, came * 3), 3.6 * U * Math.Min(1, came * 3));

            // Then the numbered mark, which pops in, and the name and note, which slide in beside it.
            double pop = Math.Clamp((came - 0.45) / 0.3, 0, 1);
            if (pop <= 0) continue;
            double size = badge * (pop < 1 ? 0.6 + 0.4 * BackOut(pop) : 1) * (1 + 0.12 * (isLit ? litAmount : 0));
            var badgeColour = look.Look == "glass" ? Mix(look.Base, Colors.Black, 0.25) : look.Base;
            dc.DrawEllipse(Frozen(new SolidColorBrush(badgeColour)), isLit ? FrozenPen(new Pen(Frozen(new SolidColorBrush(Accent)), 3 * U)) : null, mark, size, size);
            var number = Text((k + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), 20 * U, ContrastOn(badgeColour), Bold, 200 * U, 1);
            Put(dc, number, new Point(mark.X - number.Width / 2, mark.Y - number.Height / 2));

            double slide = Math.Clamp((came - 0.6) / 0.4, 0, 1);
            if (slide <= 0) continue;
            double shift = (1 - VideoPlan.Ease(slide)) * 24 * U * (left ? -1 : 1);
            dc.PushOpacity(slide);
            double nx = left ? colX + colW - badge * 2 - 14 * U - names[k].Width : textX;
            Put(dc, names[k], new Point(nx + shift, tops[k]));
            if (notes[k] is { } note)
            {
                if (left) note.TextAlignment = TextAlignment.Right;
                Put(dc, note, new Point((left ? colX + colW - badge * 2 - 14 * U - textW : textX) + shift, tops[k] + names[k].Height + 2 * U));
            }
            dc.Pop();
        }
    }

    /// <summary>An ease that runs a little past the end and settles back: a mark that pops in.</summary>
    private static double BackOut(double t)
    {
        const double c = 1.7;
        t -= 1;
        return 1 + (c + 1) * t * t * t + c * t * t;
    }
}
