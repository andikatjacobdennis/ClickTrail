using System.Windows;
using System.Windows.Media;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>
/// Diagram scenes: boxes (classes, interfaces, objects, notes, plain boxes) and the arrows between them, placed where
/// the author says or laid out in layers with the arrows routed round the boxes, and drawn as a tutor draws them: each
/// box's outline traced by the pen, its words written in, then each arrow drawn from end to end.
/// </summary>
public sealed partial class CompositionRenderer
{
    /// <summary>A laid-out diagram: where each box went, each arrow's route, and the scale that fits it in its area.</summary>
    private sealed record DiagramPlacing(Dictionary<string, Rect> Boxes, Dictionary<int, List<Point>> Routes, Dictionary<int, Point> Labels, double Scale, Point Centre);

    private readonly Dictionary<int, DiagramPlacing> _diagramPlacing = new();

    /// <summary>How long the pen takes over a box's outline, and when its words start being written.</summary>
    private const double OutlineSeconds = 0.55, WordsAfter = 0.45, WordsSeconds = 0.45;

    /// <summary>
    /// A class diagram in UML 2 notation, animated: classes appear one by one (fade and grow), then the relationships
    /// draw themselves. Classes have a name compartment («interface» above interface names, abstract names and
    /// operations in italics, object names underlined) and, when given, attribute and operation compartments. Arrows:
    /// generalization (solid, hollow triangle), realization (dashed, hollow triangle), association (solid, open arrow),
    /// dependency and «create» (dashed, open arrow), composition (filled diamond) and aggregation (hollow diamond) at the
    /// owner, with multiplicities near the ends. Notes have a folded corner. Plain boxes have rounded corners.
    /// </summary>
    private void DrawDiagram(DrawingContext dc, int index, Scene s, double local)
    {
        if (s.Diagram?.Type == DiagramType.Sequence)
        {
            DrawSequence(dc, index, s, local);
            return;
        }
        if (s.Title is { Length: > 0 } heading)
        {
            var t = Text(TitleMarks.Plain(heading), 40 * this.U, CardText, Bold, _width * 0.8, 1);
            dc.DrawText(t, new Point((_width - t.Width) / 2, 40 * this.U));
        }
        // A diagram with few classes can be drawn larger: every size below grows with it.
        double U = this.U * Math.Clamp(s.Scale ?? 1, 0.5, 2);
        var area = LessonArea(index);
        var (nodes, edges, _) = Diagrams.Expand(s);
        var times = _timeline.Lesson(index)?.Diagram;
        bool pen = times?.Pen == true && !_poster;
        double NodeAt(int i) => times is { } t && i < t.Nodes.Count ? t.Nodes[i] : nodes[i].Appear;
        double EdgeAt(int k) => times is { } t && k < t.Edges.Count ? t.Edges[k] : edges[k].Appear;
        var boxes = new Dictionary<string, Rect>(StringComparer.Ordinal);
        var drawn = new List<(DiagramNode Node, Rect Box, FormattedText Title, List<List<FormattedText>> Compartments, Color Colour)>();
        var dark = new SolidColorBrush(Color.FromRgb(0x11, 0x18, 0x27));
        var sizes = new List<(double W, double H)>();
        foreach (var n in nodes)
        {
            var colour = ColourOf(n.Color, n.Kind switch
            {
                NodeKind.Interface => NodeInterface,
                NodeKind.Abstract => NodeAbstract,
                NodeKind.Object => NodeObject,
                NodeKind.Note => NodeNote,
                _ => Accent,
            });
            bool note = n.Kind == NodeKind.Note;
            var titleFace = n.Kind == NodeKind.Abstract ? new Typeface(Ui, FontStyles.Italic, FontWeights.Bold, FontStretches.Normal) : Bold;
            var title = Text(n.Title, 28 * U, note ? dark : Brushes.White, titleFace, _width * 0.3, 2);
            if (n.Kind == NodeKind.Object) title.SetTextDecorations(TextDecorations.Underline);

            FormattedText Member(string text)
            {
                bool isAbstract = text.TrimEnd().EndsWith("{abstract}", StringComparison.OrdinalIgnoreCase);
                var shown = isAbstract ? text.TrimEnd()[..^"{abstract}".Length].TrimEnd() : text;
                var face = note ? Regular : isAbstract ? new Typeface(Mono, FontStyles.Italic, FontWeights.Normal, FontStretches.Normal) : Code;
                return Text(shown, 21 * U, note ? new SolidColorBrush(Color.FromRgb(0x33, 0x33, 0x33)) : new SolidColorBrush(CodeText), face, _width * 0.32, 2);
            }
            var compartments = new List<List<FormattedText>>();
            if (n.Attributes is not null || n.Operations is not null)
            {
                compartments.Add((n.Attributes ?? new List<string>()).Select(Member).ToList());
                compartments.Add((n.Operations ?? new List<string>()).Select(Member).ToList());
            }
            else if (n.Lines.Count > 0) compartments.Add(n.Lines.Select(Member).ToList());

            double pad = 14 * U;
            double stereotype = n.Kind == NodeKind.Interface ? 22 * U : 0;
            double widest = compartments.SelectMany(c => c).Select(l => l.Width).DefaultIfEmpty(0).Max();
            double icon = Image(n.Image, IconSize) is not null ? 46 * U : 0;
            double nameWidth = title.Width + (icon > 0 ? icon + 10 * U : 0);
            double w = Math.Max(n.Kind == NodeKind.Box ? 150 * U : 190 * U, Math.Max(nameWidth, widest) + pad * (n.Kind == NodeKind.Box ? 3 : 2));
            double h = pad + stereotype + Math.Max(title.Height, icon) + pad + compartments.Sum(c => Math.Max(c.Sum(l => l.Height + 3 * U), 10 * U) + pad);
            if (n.Kind == NodeKind.Box) h = Math.Max(h, 76 * U);
            sizes.Add((w, h));
            var box = new Rect(area.X + area.Width * (n.X ?? 0.5) - w / 2, area.Y + area.Height * (n.Y ?? 0.5) - h / 2, w, h);
            drawn.Add((n, box, title, compartments, colour));
        }
        var placing = Diagrams.LaidOut(nodes) ? Place(index, s, nodes, edges, sizes, area, U) : null;
        for (int i = 0; i < drawn.Count; i++)
        {
            if (placing is not null && placing.Boxes.TryGetValue(drawn[i].Node.Id, out var laid)) drawn[i] = drawn[i] with { Box = laid };
            boxes.TryAdd(drawn[i].Node.Id, drawn[i].Box);
        }
        if (placing is not null) dc.PushTransform(new ScaleTransform(placing.Scale, placing.Scale, placing.Centre.X, placing.Centre.Y));

        // Relationships under the classes.
        var line = Color.FromRgb(0xCB, 0xD5, 0xE1);
        // UML connectors, drawn neatly: right-angled lines that meet the boxes squarely. Generalisations and
        // realisations into the same class share one trunk and one hollow triangle; relationships between the same
        // two classes run side by side. (A laid-out diagram has its routes already, round the boxes.)
        var pairs = edges.Where(e => e.From != e.To)
            .GroupBy(e => string.CompareOrdinal(e.From, e.To) < 0 ? (e.From, e.To) : (e.To, e.From))
            .ToDictionary(g => g.Key, g => g.ToList());
        static bool General(DiagramEdge e) => e.Style is EdgeStyle.Inherits or EdgeStyle.Implements;
        var trunks = new Dictionary<string, double>(StringComparer.Ordinal);
        var fans = new Dictionary<string, double>(StringComparer.Ordinal);
        if (placing is null)
        {
            foreach (var g in edges.Where(e => General(e) && e.From != e.To && boxes.ContainsKey(e.From) && boxes.ContainsKey(e.To)).GroupBy(e => e.To))
            {
                var parent = boxes[g.Key];
                var below = g.Select(e => boxes[e.From]).Where(b => b.Top > parent.Bottom + 30 * U).ToList();
                if (below.Count > 0) trunks[g.Key] = parent.Bottom + (below.Min(b => b.Top) - parent.Bottom) / 2;
                // A parent drawn below its children gets its trunk above it.
                var above = g.Select(e => boxes[e.From]).Where(b => b.Bottom < parent.Top - 30 * U).ToList();
                if (below.Count == 0 && above.Count > 0) trunks[g.Key] = parent.Top - (parent.Top - above.Max(b => b.Bottom)) / 2;
            }
            // One box reaching several boxes below it (a subject and its observers, say): the lines share one trunk too.
            foreach (var g in edges.Where(e => !General(e) && e.From != e.To && boxes.ContainsKey(e.From) && boxes.ContainsKey(e.To)).GroupBy(e => e.From))
            {
                var source = boxes[g.Key];
                var targets = g.Select(e => boxes[e.To]).Distinct().ToList();
                if (targets.Count >= 2 && targets.All(b => b.Top > source.Bottom + 30 * U))
                    fans[g.Key] = source.Bottom + (targets.Min(b => b.Top) - source.Bottom) / 2;
            }
        }
        for (int ei = 0; ei < edges.Count; ei++)
        {
            var e = edges[ei];
            if (!boxes.TryGetValue(e.From, out var from) || !boxes.TryGetValue(e.To, out var to)) continue;
            double grow = pen
                ? VideoPlan.Ease(Math.Clamp((local - EdgeAt(ei)) / Diagrams.ArrowSeconds, 0, 1))
                : VideoPlan.Ease(Math.Clamp((local - EdgeAt(ei)) / 0.5, 0, 1));
            if (grow <= 0) continue;
            if (e.From == e.To)
            {
                DrawSelfEdge(dc, e, from, grow, line);
                continue;
            }
            List<Point> path;
            if (placing is not null && placing.Routes.TryGetValue(ei, out var routed)) path = routed;
            else
            {
                var key = string.CompareOrdinal(e.From, e.To) < 0 ? (e.From, e.To) : (e.To, e.From);
                var siblings = pairs[key];
                double slot = siblings.Count > 1 ? siblings.IndexOf(e) - (siblings.Count - 1) / 2.0 : 0;
                double? shared = General(e) ? (trunks.TryGetValue(e.To, out var trunk) ? trunk : null) : (fans.TryGetValue(e.From, out var fan) ? fan : null);
                path = Route(from, to, shared, slot * 30 * U);
            }
            if (path.Count < 2) continue;

            double head = 22 * U;
            bool dashed = e.Style is EdgeStyle.Implements or EdgeStyle.Creates or EdgeStyle.Depends or EdgeStyle.Calls;
            bool triangle = General(e);
            bool diamond = e.Style is EdgeStyle.Contains or EdgeStyle.Aggregates;
            bool plain = e.Style == EdgeStyle.Line;
            var brush = new SolidColorBrush(line);
            var pen2 = new Pen(brush, 2.2 * U)
            {
                DashStyle = dashed ? new DashStyle(new double[] { 3.2, 2.4 }, 0) : DashStyles.Solid,
                LineJoin = PenLineJoin.Miter, StartLineCap = PenLineCap.Flat, EndLineCap = PenLineCap.Flat,
            };
            var a = path[0];
            var b = path[^1];
            var dEnd = b - path[^2]; dEnd.Normalize();
            var dStart = path[1] - a; dStart.Normalize();
            // The line stops where the arrowhead's base starts, and starts after a diamond.
            var trimmed = new List<Point>(path);
            if (triangle) trimmed[^1] = b - dEnd * head;
            if (diamond) trimmed[0] = a + dStart * head * 1.6;
            var shown = Along(trimmed, grow);
            // Drawn from the arrowhead back, so dashes on a shared trunk line up exactly.
            var geometry = new StreamGeometry();
            using (var c = geometry.Open())
            {
                c.BeginFigure(shown[^1], false, false);
                for (int i = shown.Count - 2; i >= 0; i--) c.LineTo(shown[i], true, false);
            }
            if (grow >= 1)
            {
                geometry = new StreamGeometry();
                using var c = geometry.Open();
                c.BeginFigure(trimmed[^1], false, false);
                for (int i = trimmed.Count - 2; i >= 0; i--) c.LineTo(trimmed[i], true, false);
            }
            dc.DrawGeometry(null, pen2, geometry);
            // The pen's tip as it draws the line.
            if (pen && grow < 1) dc.DrawEllipse(brush, null, shown[^1], 4.5 * U, 4.5 * U);

            var solid = new Pen(brush, 2.2 * U) { LineJoin = PenLineJoin.Miter };
            if (diamond)
            {
                var side0 = new Vector(-dStart.Y, dStart.X);
                var g = new StreamGeometry();
                using (var c = g.Open())
                {
                    c.BeginFigure(a, true, true);
                    c.LineTo(a + dStart * head * 0.8 + side0 * head * 0.42, true, true);
                    c.LineTo(a + dStart * head * 1.6, true, true);
                    c.LineTo(a + dStart * head * 0.8 - side0 * head * 0.42, true, true);
                }
                dc.DrawGeometry(e.Style == EdgeStyle.Contains ? brush : new SolidColorBrush(NodeBack), solid, g);
            }
            if (grow < 1) continue;
            var side = new Vector(-dEnd.Y, dEnd.X);
            var arrow = new StreamGeometry();
            using (var c = arrow.Open())
            {
                if (triangle)
                {
                    c.BeginFigure(b, true, true);
                    c.LineTo(b - dEnd * head + side * head * 0.58, true, true);
                    c.LineTo(b - dEnd * head - side * head * 0.58, true, true);
                }
                else if (!diamond && !plain)
                {
                    c.BeginFigure(b - dEnd * head * 0.9 + side * head * 0.5, false, false);
                    c.LineTo(b, true, false);
                    c.LineTo(b - dEnd * head * 0.9 - side * head * 0.5, true, false);
                }
            }
            dc.DrawGeometry(triangle ? new SolidColorBrush(NodeBack) : null, solid, arrow);

            var label = e.Label ?? (e.Style == EdgeStyle.Creates ? "«create»" : null);
            if (label is { Length: > 0 })
            {
                // On the middle of the longest straight run, clear of the corners (a laid-out diagram has its places chosen).
                int longest = 0;
                for (int i = 1; i < path.Count - 1; i++) if ((path[i + 1] - path[i]).Length > (path[longest + 1] - path[longest]).Length) longest = i;
                var mid = placing is not null && placing.Labels.TryGetValue(ei, out var chosen) ? chosen : path[longest] + (path[longest + 1] - path[longest]) * 0.5;
                var t = Text(label, 20 * U, brush, SemiBold, _width * 0.25, 1);
                var tag = new Rect(mid.X - t.Width / 2 - 8 * U, mid.Y - t.Height / 2 - 3 * U, t.Width + 16 * U, t.Height + 6 * U);
                dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0xE6, 0x0B, 0x11, 0x1C)), null, tag, 6 * U, 6 * U);
                dc.DrawText(t, new Point(tag.X + 8 * U, tag.Y + 3 * U));
            }
            void Multiplicity(string? text, Point end, Vector inward)
            {
                if (text is not { Length: > 0 }) return;
                var m = Text(text, 19 * U, brush, SemiBold, 200 * U, 1);
                var across = new Vector(-inward.Y, inward.X);
                var at = end + inward * 22 * U + across * 16 * U;
                dc.DrawText(m, new Point(at.X - m.Width / 2, at.Y - m.Height / 2));
            }
            Multiplicity(e.FromMultiplicity, a, dStart);
            Multiplicity(e.ToMultiplicity, b, -dEnd);
        }

        for (int ni = 0; ni < drawn.Count; ni++)
        {
            var (n, box, title, compartments, colour) = drawn[ni];
            double start = NodeAt(ni);
            // With the pen: the outline is traced, then the words are written in, line by line. Without: the box grows in.
            double appear = 1, outline = 1, words = 1;
            if (pen)
            {
                outline = Math.Clamp((local - start) / OutlineSeconds, 0, 1);
                words = Math.Clamp((local - start - WordsAfter) / WordsSeconds, 0, 1);
                if (outline <= 0) continue;
            }
            else
            {
                appear = VideoPlan.Ease(Math.Clamp((local - start) / 0.45, 0, 1));
                if (appear <= 0) continue;
            }
            // Highlights timed to the words: the whole box glows and grows a little, or some members are marked.
            double Lit(NodeHighlight h) => local < h.Start || (h.End is { } end && local >= end) ? 0 : Math.Clamp((local - h.Start) / 0.3, 0, 1);
            double boxLit = n.Highlights.Where(h => h.Text is null).Select(Lit).DefaultIfEmpty(0).Max();
            var marked = n.Highlights.Where(h => h.Text is { Length: > 0 } && Lit(h) > 0).ToList();
            double k = (pen ? 1 : 0.85 + 0.15 * appear) * (1 + 0.05 * boxLit);
            dc.PushTransform(new ScaleTransform(k, k, box.X + box.Width / 2, box.Y + box.Height / 2));
            dc.PushOpacity(appear);
            if (boxLit > 0)
            {
                for (int i = 1; i <= 6; i++)
                {
                    var g = box;
                    g.Inflate(i * 4 * U, i * 4 * U);
                    dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb((byte)(34 * boxLit), 0xFB, 0xBF, 0x24)), null, g, i * 4 * U, i * 4 * U);
                }
            }
            double filled = pen ? VideoPlan.Ease(outline) : 1;
            bool rounded = n.Kind == NodeKind.Box;
            double corner = rounded ? 16 * U : 0;
            var shadow = box;
            shadow.Offset(0, 6 * U);
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb((byte)(0x55 * filled), 0, 0, 0)), null, shadow, corner, corner);
            bool note = n.Kind == NodeKind.Note;
            var border = new Pen(new SolidColorBrush(colour), 2.5 * U) { LineJoin = PenLineJoin.Miter };
            if (note)
            {
                // A UML note: a rectangle with its top-right corner folded down.
                double fold = 18 * U;
                var g = new StreamGeometry();
                using (var c = g.Open())
                {
                    c.BeginFigure(box.TopLeft, true, true);
                    c.LineTo(new Point(box.Right - fold, box.Top), true, true);
                    c.LineTo(new Point(box.Right, box.Top + fold), true, true);
                    c.LineTo(box.BottomRight, true, true);
                    c.LineTo(box.BottomLeft, true, true);
                }
                dc.DrawGeometry(new SolidColorBrush(Color.FromArgb((byte)(255 * filled), colour.R, colour.G, colour.B)), null, g);
                if (pen) Trace(dc, g, new SolidColorBrush(colour), 2.5 * U, outline);
                var foldGeometry = new StreamGeometry();
                using (var c = foldGeometry.Open())
                {
                    c.BeginFigure(new Point(box.Right - fold, box.Top), true, true);
                    c.LineTo(new Point(box.Right - fold, box.Top + fold), true, true);
                    c.LineTo(new Point(box.Right, box.Top + fold), true, true);
                }
                dc.DrawGeometry(new SolidColorBrush(Color.FromArgb((byte)(0x40 * filled), 0, 0, 0)), null, foldGeometry);
            }
            else if (!pen && !rounded) dc.DrawRectangle(new SolidColorBrush(NodeBack), border, box);
            else
            {
                var shape = new RectangleGeometry(box, corner, corner);
                dc.DrawGeometry(new SolidColorBrush(Color.FromArgb((byte)(255 * filled), NodeBack.R, NodeBack.G, NodeBack.B)), null, shape);
                if (pen) Trace(dc, shape, border.Brush, border.Thickness, outline);
                else dc.DrawGeometry(null, border, shape);
            }

            // The words, written line by line from left to right when the pen draws.
            int lines = (n.Kind == NodeKind.Interface ? 1 : 0) + 1 + compartments.Sum(c => c.Count), written = 0;
            double Share() => pen ? Math.Clamp(words * lines - written++, 0, 1) : 1;
            void Write(FormattedText t, Point at, double share)
            {
                if (share <= 0) return;
                if (share >= 1) { dc.DrawText(t, at); return; }
                dc.PushClip(new RectangleGeometry(new Rect(at.X - 2 * U, at.Y - 6 * U, t.Width * share + 2 * U, t.Height + 12 * U)));
                dc.DrawText(t, at);
                dc.Pop();
            }
            double pad = 14 * U, y = box.Y + pad;
            if (n.Kind == NodeKind.Interface)
            {
                var st = Text("«interface»", 18 * U, new SolidColorBrush(colour), Regular, box.Width, 1);
                Write(st, new Point(box.X + (box.Width - st.Width) / 2, y), Share());
                y += 22 * U;
            }
            bool left = note;
            double centred = rounded && compartments.Count == 0 ? (box.Height - title.Height - 2 * pad) / 2 : 0;
            if (Image(n.Image, IconSize) is { } pic)
            {
                // The picture beside the name, the pair centred: a reminder of the idea at a glance.
                double icon = 46 * U, rowH = Math.Max(title.Height, icon);
                double rowW = icon + 10 * U + title.Width;
                double rx = left ? box.X + pad : box.X + (box.Width - rowW) / 2;
                double share = Share();
                if (share > 0)
                {
                    dc.PushOpacity(Math.Min(1, share * 2));
                    dc.DrawImage(pic, new Rect(rx, y + (rowH - icon) / 2, icon, icon));
                    dc.Pop();
                }
                Write(title, new Point(rx + icon + 10 * U, y + (rowH - title.Height) / 2), share);
                y += rowH + pad;
            }
            else
            {
                Write(title, new Point(left ? box.X + pad : box.X + (box.Width - title.Width) / 2, y + Math.Max(0, centred)), Share());
                y += title.Height + pad;
            }
            var sources = n.Attributes is not null || n.Operations is not null
                ? new List<List<string>> { n.Attributes ?? new(), n.Operations ?? new() }
                : new List<List<string>> { n.Lines };
            for (int ci = 0; ci < compartments.Count; ci++)
            {
                var compartment = compartments[ci];
                if (!note)
                {
                    dc.PushOpacity(pen ? Math.Clamp(words * 3, 0, 1) : 1);
                    dc.DrawLine(new Pen(new SolidColorBrush(colour), 1.5 * U), new Point(box.X, y - pad / 2), new Point(box.Right, y - pad / 2));
                    dc.Pop();
                }
                y += pad / 2 - 2 * U;
                for (int li = 0; li < compartment.Count; li++)
                {
                    var l = compartment[li];
                    string source = ci < sources.Count && li < sources[ci].Count ? sources[ci][li] : "";
                    double mark = marked.Where(h => source.Contains(h.Text!, StringComparison.Ordinal)).Select(Lit).DefaultIfEmpty(0).Max();
                    if (mark > 0)
                    {
                        var band = new Rect(box.X + 4 * U, y - 2 * U, box.Width - 8 * U, l.Height + 4 * U);
                        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb((byte)(0x55 * mark), 0xFB, 0xBF, 0x24)), null, band, 4 * U, 4 * U);
                        dc.DrawRectangle(new SolidColorBrush(Color.FromArgb((byte)(255 * mark), 0xFB, 0xBF, 0x24)), null, new Rect(band.X, band.Y, 4 * U, band.Height));
                    }
                    Write(l, new Point(box.X + pad, y), Share());
                    y += l.Height + 3 * U;
                }
                if (compartment.Count == 0) y += 10 * U;
                y += pad / 2 + 2 * U;
            }
            dc.Pop();
            dc.Pop();
        }
        if (placing is not null) dc.Pop();
    }

    /// <summary>
    /// Where the boxes of a diagram go when they are laid out for you: in layers (parents above their children, each
    /// step above the next), the whole scaled to fit its area, with each arrow routed round the boxes. Worked out once.
    /// </summary>
    private DiagramPlacing Place(int index, Scene s, List<DiagramNode> nodes, List<DiagramEdge> edges, List<(double W, double H)> sizes, Rect area, double U)
    {
        if (_diagramPlacing.TryGetValue(index, out var known)) return known;
        var at = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < nodes.Count; i++) at.TryAdd(nodes[i].Id, i);
        var links = edges.Where(e => e.From != e.To && at.ContainsKey(e.From) && at.ContainsKey(e.To))
            .Select(e => e.Style is EdgeStyle.Inherits or EdgeStyle.Implements ? (at[e.To], at[e.From]) : (at[e.From], at[e.To])).ToList();
        bool across = s.Diagram?.Direction == DiagramDirection.Right;
        // More room between the layers when the arrows have words on them.
        bool worded = edges.Any(e => e.Label is { Length: > 0 } || e.Style == EdgeStyle.Creates);
        var (centres, width, height) = DiagramLayout.Layers(sizes, links, across, (across ? 150 : 110) * U + (worded ? 40 * U : 0), 70 * U);
        // Room for labels round the edge; a small diagram grows a little, a big one shrinks to fit.
        var room = new Rect(area.X + 30 * U, area.Y + 20 * U, Math.Max(10, area.Width - 60 * U), Math.Max(10, area.Height - 40 * U));
        double scale = Math.Min(1.5, Math.Min(room.Width / Math.Max(1, width + 40 * U), room.Height / Math.Max(1, height + 40 * U)));
        var centre = new Point(room.X + room.Width / 2, room.Y + room.Height / 2);
        var boxes = new Dictionary<string, Rect>(StringComparer.Ordinal);
        for (int i = 0; i < nodes.Count; i++)
        {
            var c = new Point(centre.X - width / 2 + centres[i].X, centre.Y - height / 2 + centres[i].Y);
            // A box given a place keeps it: where it is on the frame, before the scale.
            if (!Diagrams.Free(nodes[i]))
            {
                var given = new Point(area.X + area.Width * (nodes[i].X ?? 0.5), area.Y + area.Height * (nodes[i].Y ?? 0.5));
                c = centre + (given - centre) / scale;
            }
            boxes.TryAdd(nodes[i].Id, new Rect(c.X - sizes[i].W / 2, c.Y - sizes[i].H / 2, sizes[i].W, sizes[i].H));
        }
        var list = nodes.Select(n => boxes[n.Id]).Select(r => new DiagramBox(r.X, r.Y, r.Width, r.Height)).ToList();
        var router = new DiagramRouter(list, 16 * U, 50 * U);
        var routes = new Dictionary<int, List<Point>>();
        var groups = new Dictionary<string, int>(StringComparer.Ordinal);
        // The short arrows first: they have the fewest ways to go.
        var order = Enumerable.Range(0, edges.Count).Where(k => edges[k].From != edges[k].To && at.ContainsKey(edges[k].From) && at.ContainsKey(edges[k].To))
            .OrderBy(k =>
            {
                var a = list[at[edges[k].From]];
                var b = list[at[edges[k].To]];
                return Math.Abs(a.CX - b.CX) + Math.Abs(a.CY - b.CY);
            }).ToList();
        foreach (int k in order)
        {
            // Along the layers: out of the side facing the next layer and into the side facing back, as people draw them.
            var a = list[at[edges[k].From]];
            var b = list[at[edges[k].To]];
            var (fromSide, toSide) = across
                ? (b.X > a.Right ? (1, 3) : b.Right < a.X ? (3, 1) : (-1, -1))
                : (b.Y > a.Bottom ? (2, 0) : b.Bottom < a.Y ? (0, 2) : (-1, -1));
            // A parent's children join one trunk into it, and one box's arrows leave it by one trunk, as in a tree.
            var key = edges[k].Style is EdgeStyle.Inherits or EdgeStyle.Implements ? "in " + edges[k].To : "out " + edges[k].From;
            if (!groups.TryGetValue(key, out int group)) groups[key] = group = groups.Count;
            routes[k] = router.Route(at[edges[k].From], at[edges[k].To], fromSide, toSide, group).Select(p => new Point(p.X, p.Y)).ToList();
        }
        // Each label on a part of its line that no other line shares, clear of the boxes and of the labels before it.
        var labels = new Dictionary<int, Point>();
        var placed = new List<Rect>();
        var solid = boxes.Values.Select(b => { b.Inflate(4 * U, 4 * U); return b; }).ToList();
        bool Shared(int k, Point p) => routes.Any(o => o.Key != k && o.Value.Zip(o.Value.Skip(1)).Any(seg => OnSegment(p, seg.First, seg.Second)));
        foreach (int k in order)
        {
            var label = edges[k].Label ?? (edges[k].Style == EdgeStyle.Creates ? "«create»" : null);
            if (label is not { Length: > 0 } || !routes.TryGetValue(k, out var path) || path.Count < 2) continue;
            var t = Text(label, 20 * U, CardText, SemiBold, _width * 0.25, 1);
            double w = t.Width + 16 * U, h = t.Height + 6 * U;
            // On the line first; then beside it (to the side of an upright run, above or below a level one).
            var spots = Enumerable.Range(0, path.Count - 1)
                .SelectMany(i =>
                {
                    var run = path[i + 1] - path[i];
                    bool upright = Math.Abs(run.X) < Math.Abs(run.Y);
                    var aside = upright ? new Vector(w / 2 + 8 * U, 0) : new Vector(0, h / 2 + 6 * U);
                    return new[] { 0.5, 0.35, 0.65 }.SelectMany(f => new[] { (0, f), (1, f), (2, f) }).Select(o =>
                    {
                        var on = path[i] + run * o.f;
                        return (i, on, p: o.Item1 == 0 ? on : o.Item1 == 1 ? on + aside : on - aside, len: run.Length, beside: o.Item1);
                    });
                })
                .OrderBy(x => Shared(k, x.on) ? 1 : 0).ThenBy(x => x.beside > 0 ? 1 : 0).ThenByDescending(x => x.len).ToList();
            Rect Tag(Point p) => new(p.X - w / 2, p.Y - h / 2, w, h);
            var spot = spots.FirstOrDefault(x => !solid.Any(b => b.IntersectsWith(Tag(x.p))) && !placed.Any(b => b.IntersectsWith(Tag(x.p))));
            var chosen = spot.len > 0 ? spot.p : spots[0].p;
            labels[k] = chosen;
            placed.Add(Tag(chosen));
        }
        return _diagramPlacing[index] = new DiagramPlacing(boxes, routes, labels, scale, centre);
    }

    /// <summary>Whether a point is on a straight run between two points (within a pixel).</summary>
    private static bool OnSegment(Point p, Point a, Point b) =>
        p.X >= Math.Min(a.X, b.X) - 1 && p.X <= Math.Max(a.X, b.X) + 1 && p.Y >= Math.Min(a.Y, b.Y) - 1 && p.Y <= Math.Max(a.Y, b.Y) + 1
        && Math.Abs((b.X - a.X) * (p.Y - a.Y) - (b.Y - a.Y) * (p.X - a.X)) <= (b - a).Length + 0.01;

    /// <summary>The first part of a shape's outline, as a pen traces it, with the pen's tip where it has got to.</summary>
    private void Trace(DrawingContext dc, Geometry shape, Brush brush, double thickness, double progress)
    {
        if (progress >= 1)
        {
            dc.DrawGeometry(null, new Pen(brush, thickness) { LineJoin = PenLineJoin.Miter }, shape);
            return;
        }
        var flat = shape.GetFlattenedPathGeometry(0.2, ToleranceType.Absolute);
        double length = 0;
        foreach (var figure in flat.Figures)
        {
            var last = figure.StartPoint;
            foreach (var segment in figure.Segments)
            {
                IEnumerable<Point> points = segment switch
                {
                    PolyLineSegment poly => poly.Points,
                    LineSegment one => new[] { one.Point },
                    _ => Array.Empty<Point>(),
                };
                foreach (var p in points) { length += (p - last).Length; last = p; }
            }
            if (figure.IsClosed) length += (figure.StartPoint - last).Length;
        }
        if (length <= 0) return;
        var dashes = new DashStyle(new[] { length * progress / thickness, length / thickness + 2 }, 0);
        dc.DrawGeometry(null, new Pen(brush, thickness) { DashStyle = dashes, DashCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, shape);
        flat.GetPointAtFractionLength(progress, out var tip, out _);
        dc.DrawEllipse(brush, null, tip, thickness * 1.8, thickness * 1.8);
    }
}
