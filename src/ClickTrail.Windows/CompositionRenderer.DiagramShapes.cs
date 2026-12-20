using System.Windows;
using System.Windows.Media;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>
/// The shapes of state machines, flows and use cases: the start dot and the end ring, decisions (diamonds), fork and
/// join bars, use cases (ovals) and actors (stick figures); swim lanes and the system box; and the use-case layout.
/// </summary>
public sealed partial class CompositionRenderer
{
    /// <summary>Kinds drawn as a shape of their own rather than a box with compartments.</summary>
    private static bool Shaped(NodeKind kind) => kind is NodeKind.Start or NodeKind.End or NodeKind.Bar or NodeKind.Decision or NodeKind.UseCase or NodeKind.Actor or NodeKind.Provided;

    /// <summary>The outline of a shape: a diamond, an oval or a circle, or the box itself.</summary>
    private static Geometry Outline(NodeKind kind, Rect box, double U)
    {
        switch (kind)
        {
            case NodeKind.Decision:
                var g = new StreamGeometry();
                using (var c = g.Open())
                {
                    c.BeginFigure(new Point(box.X + box.Width / 2, box.Y), true, true);
                    c.LineTo(new Point(box.Right, box.Y + box.Height / 2), true, true);
                    c.LineTo(new Point(box.X + box.Width / 2, box.Bottom), true, true);
                    c.LineTo(new Point(box.X, box.Y + box.Height / 2), true, true);
                }
                return g;
            case NodeKind.UseCase or NodeKind.Start or NodeKind.End or NodeKind.Provided:
                return new EllipseGeometry(box);
            case NodeKind.Bar:
                return new RectangleGeometry(box, 4 * U, 4 * U);
            default:
                return new RectangleGeometry(box);
        }
    }

    /// <summary>
    /// Where a line that leaves a box square to one of its sides meets the shape inside: the end moved along the line
    /// to the diamond''s or the oval''s edge.
    /// </summary>
    private static Point MeetShape(Point end, Point next, Rect box, NodeKind kind)
    {
        if (kind is not (NodeKind.Decision or NodeKind.UseCase or NodeKind.Start or NodeKind.End or NodeKind.Provided)) return end;
        double cx = box.X + box.Width / 2, cy = box.Y + box.Height / 2, a = box.Width / 2, b = box.Height / 2;
        double Reach(double share) => kind == NodeKind.Decision ? 1 - Math.Abs(share) : Math.Sqrt(Math.Max(0, 1 - share * share));
        if (Math.Abs(next.X - end.X) < Math.Abs(next.Y - end.Y))
        {
            double share = Math.Clamp((end.X - cx) / a, -1, 1);
            double side = next.Y >= cy ? 1 : -1;
            return new Point(end.X, cy + side * b * Reach(share));
        }
        else
        {
            double share = Math.Clamp((end.Y - cy) / b, -1, 1);
            double side = next.X >= cx ? 1 : -1;
            return new Point(cx + side * a * Reach(share), end.Y);
        }
    }

    /// <summary>Where a straight line from a shape''s centre towards a point leaves the shape.</summary>
    private static Point LeaveShape(Rect box, NodeKind kind, Point toward)
    {
        var from = new Point(box.X + box.Width / 2, box.Y + box.Height / 2);
        var d = toward - from;
        if (d.Length < 1e-6) return from;
        double a = box.Width / 2, b = box.Height / 2;
        double t = kind switch
        {
            NodeKind.UseCase or NodeKind.Start or NodeKind.End or NodeKind.Provided => 1 / Math.Sqrt(d.X * d.X / (a * a) + d.Y * d.Y / (b * b)),
            NodeKind.Decision => 1 / (Math.Abs(d.X) / a + Math.Abs(d.Y) / b),
            _ => Math.Min(d.X == 0 ? double.MaxValue : a / Math.Abs(d.X), d.Y == 0 ? double.MaxValue : b / Math.Abs(d.Y)),
        };
        return from + d * Math.Min(1, t);
    }

    /// <summary>
    /// Draws a node that is a shape of its own. With the pen: the dot grows, the ring and the outlines are traced, the
    /// figure is drawn head first, and the words are written in after.
    /// </summary>
    private void DrawShaped(DrawingContext dc, DiagramNode n, Rect box, FormattedText title, Color colour, bool pen, double outline, double words, double U, double tint)
    {
        var ink = CardText;
        double grown = pen ? VideoPlan.Ease(outline) : 1;
        var centre = new Point(box.X + box.Width / 2, box.Y + box.Height / 2);
        switch (n.Kind)
        {
            case NodeKind.Start:
                dc.DrawEllipse(ink, null, centre, box.Width / 2 * grown, box.Height / 2 * grown);
                return;
            case NodeKind.Provided:
            {
                // The ball, traced. (Its name is written beside it by the diagram, which knows which way the lines run.)
                var ball = new EllipseGeometry(centre, box.Width / 2, box.Height / 2);
                dc.DrawGeometry(new SolidColorBrush(Color.FromArgb((byte)(255 * grown), NodeBack.R, NodeBack.G, NodeBack.B)), null, ball);
                if (pen) Trace(dc, ball, new SolidColorBrush(colour), 2.6 * U, outline);
                else dc.DrawGeometry(null, new Pen(new SolidColorBrush(colour), 2.6 * U), ball);
                return;
            }
            case NodeKind.End:
                if (pen) Trace(dc, new EllipseGeometry(centre, box.Width / 2 - 1.5 * U, box.Height / 2 - 1.5 * U), ink, 3 * U, outline);
                else dc.DrawEllipse(null, new Pen(ink, 3 * U), centre, box.Width / 2 - 1.5 * U, box.Height / 2 - 1.5 * U);
                double inner = pen ? VideoPlan.Ease(Math.Clamp((outline - 0.5) * 2, 0, 1)) : 1;
                if (inner > 0) dc.DrawEllipse(ink, null, centre, box.Width * 0.3 * inner, box.Height * 0.3 * inner);
                return;
            case NodeKind.Bar:
            {
                // Grown from its middle along its length.
                var bar = box.Width > box.Height
                    ? new Rect(centre.X - box.Width / 2 * grown, box.Y, box.Width * grown, box.Height)
                    : new Rect(box.X, centre.Y - box.Height / 2 * grown, box.Width, box.Height * grown);
                dc.DrawRoundedRectangle(ink, null, bar, 4 * U, 4 * U);
                if (title.Text.Length > 0) Reveal(dc, title, new Point(box.Right + 10 * U, centre.Y - title.Height / 2), pen ? words : 1);
                return;
            }
            case NodeKind.Actor:
            {
                // A stick figure, head first, its name under its feet.
                var line = new Pen(ink, 3.5 * U) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                double r = 14 * U, x = centre.X, top = box.Y + 2 * U, neck = top + 2 * r, hip = neck + 34 * U, feet = hip + 28 * U;
                double Part(double from, double to) => pen ? Math.Clamp((outline - from) / (to - from), 0, 1) : 1;
                if (Part(0, 0.35) is var head and > 0) Trace(dc, new EllipseGeometry(new Point(x, top + r), r, r), ink, 3.5 * U, head);
                if (Part(0.35, 0.55) is var body and > 0) dc.DrawLine(line, new Point(x, neck), new Point(x, neck + (hip - neck) * body));
                if (Part(0.55, 0.75) is var arms and > 0)
                {
                    double ay = neck + 12 * U;
                    dc.DrawLine(line, new Point(x, ay), new Point(x - 24 * U * arms, ay + 4 * U * arms));
                    dc.DrawLine(line, new Point(x, ay), new Point(x + 24 * U * arms, ay + 4 * U * arms));
                }
                if (Part(0.75, 1) is var legs and > 0)
                {
                    dc.DrawLine(line, new Point(x, hip), new Point(x - 20 * U * legs, hip + (feet - hip) * legs));
                    dc.DrawLine(line, new Point(x, hip), new Point(x + 20 * U * legs, hip + (feet - hip) * legs));
                }
                Reveal(dc, title, new Point(x - title.Width / 2, feet + 6 * U), pen ? words : 1);
                return;
            }
            default:
            {
                // A decision (diamond) or a use case (oval): filled, outlined, its words in the middle.
                var shape = Outline(n.Kind, box, U);
                double filled = pen ? VideoPlan.Ease(outline) : 1;
                var shadow = Outline(n.Kind, new Rect(box.X, box.Y + 6 * U, box.Width, box.Height), U);
                dc.DrawGeometry(new SolidColorBrush(Color.FromArgb((byte)(0x55 * filled), 0, 0, 0)), null, shadow);
                var back = Mix(NodeBack, colour, 0.28 * tint);
                dc.DrawGeometry(new SolidColorBrush(Color.FromArgb((byte)(255 * filled), back.R, back.G, back.B)), null, shape);
                if (pen) Trace(dc, shape, new SolidColorBrush(colour), 2.5 * U, outline);
                else dc.DrawGeometry(null, new Pen(new SolidColorBrush(colour), 2.5 * U) { LineJoin = PenLineJoin.Miter }, shape);
                Reveal(dc, title, new Point(centre.X - title.Width / 2, centre.Y - title.Height / 2), pen ? words : 1);
                return;
            }
        }
    }

    /// <summary>
    /// Use cases: the use cases in columns inside the system box (an included or extending one to the right of the one it
    /// belongs to), the actors who start them to the left, and the others (a bank, a mail service) to the right, each
    /// level with the use cases it is linked to. Returns each centre, the size, and the system box.
    /// </summary>
    private static (List<(double X, double Y)> Centres, double Width, double Height, Rect System) UseCaseLayout(
        List<DiagramNode> nodes, List<DiagramEdge> edges, List<(double W, double H)> sizes, double titleHeight, double U)
    {
        var at = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < nodes.Count; i++) at.TryAdd(nodes[i].Id, i);
        var cases = Enumerable.Range(0, nodes.Count).Where(i => nodes[i].Kind != NodeKind.Actor).ToList();
        var actors = Enumerable.Range(0, nodes.Count).Where(i => nodes[i].Kind == NodeKind.Actor).ToList();
        var inCases = cases.Select((node, k) => (node, k)).ToDictionary(x => x.node, x => x.k);
        var links = edges.Where(e => at.ContainsKey(e.From) && at.ContainsKey(e.To) && inCases.ContainsKey(at[e.From]) && inCases.ContainsKey(at[e.To]) && e.From != e.To)
            .Select(e => e.Label == "«extend»" ? (inCases[at[e.To]], inCases[at[e.From]]) : (inCases[at[e.From]], inCases[at[e.To]])).ToList();
        // Columns far enough apart for «include» or «extend» to sit on the line between them, clear of its arrowhead.
        // Use cases one above the other far enough apart for a line from an actor to pass between them with room.
        var (inner, innerW, innerH) = DiagramLayout.Layers(cases.Select(i => sizes[i]).ToList(), links, true, 230 * U, 60 * U);
        double pad = 44 * U;
        var system = new Rect(0, 0, Math.Max(innerW + 2 * pad, 200 * U), innerH + 2 * pad + titleHeight);
        var centres = new (double X, double Y)[nodes.Count];
        for (int k = 0; k < cases.Count; k++) centres[cases[k]] = (system.Width / 2 - innerW / 2 + inner[k].X, pad + titleHeight + inner[k].Y);

        // Who starts a use case stands on the left; who only answers stands on the right.
        bool Starts(int actor) => edges.Any(e => e.From == nodes[actor].Id && at.TryGetValue(e.To, out int t) && inCases.ContainsKey(t));
        var left = actors.Where(Starts).ToList();
        var right = actors.Where(a => !Starts(a)).ToList();
        double gapToSystem = 120 * U;
        double leftW = left.Select(a => sizes[a].W).DefaultIfEmpty(0).Max(), rightW = right.Select(a => sizes[a].W).DefaultIfEmpty(0).Max();
        void Column(List<int> column, double x)
        {
            if (column.Count == 0) return;
            double Wanted(int a)
            {
                var linked = edges.Where(e => e.From == nodes[a].Id || e.To == nodes[a].Id)
                    .Select(e => e.From == nodes[a].Id ? e.To : e.From).Where(at.ContainsKey).Select(id => at[id]).Where(inCases.ContainsKey).ToList();
                return linked.Count == 0 ? system.Height / 2 : linked.Average(i => centres[i].Y);
            }
            var ordered = column.Select(a => (a, want: Wanted(a))).OrderBy(x => x.want).ToList();
            var offsets = new double[ordered.Count];
            for (int k = 1; k < ordered.Count; k++) offsets[k] = offsets[k - 1] + sizes[ordered[k - 1].a].H / 2 + sizes[ordered[k].a].H / 2 + 30 * U;
            var fit = DiagramLayout.Increasing(ordered.Select((o, k) => o.want - offsets[k]).ToArray(), ordered.Select(_ => 1.0).ToArray());
            for (int k = 0; k < ordered.Count; k++) centres[ordered[k].a] = (x, fit[k] + offsets[k]);
        }
        Column(left, -gapToSystem - leftW / 2);
        Column(right, system.Width + gapToSystem + rightW / 2);

        double minX = Enumerable.Range(0, nodes.Count).Select(i => centres[i].X - sizes[i].W / 2).Append(0).Min();
        double minY = Enumerable.Range(0, nodes.Count).Select(i => centres[i].Y - sizes[i].H / 2).Append(0).Min();
        double maxX = Enumerable.Range(0, nodes.Count).Select(i => centres[i].X + sizes[i].W / 2).Append(system.Width).Max();
        double maxY = Enumerable.Range(0, nodes.Count).Select(i => centres[i].Y + sizes[i].H / 2).Append(system.Height).Max();
        var shifted = centres.Select(c => (c.X - minX, c.Y - minY)).ToList();
        system.Offset(-minX, -minY);
        return (shifted, maxX - minX, maxY - minY, system);
    }

    /// <summary>
    /// Swim lanes and the system box, under the boxes: lanes as bands with their names at the top (or on the left when
    /// the flow runs across), every other one lightly shaded; the system box with its name. They come in first.
    /// </summary>
    private void DrawFrames(DrawingContext dc, DiagramPlacing placing, bool across, bool pen, double local, double U)
    {
        bool light = Luminance(ColourOf(C.Canvas.Background, Color.FromRgb(0x1E, 0x29, 0x3B))) > 0.5;
        var edge = new SolidColorBrush(light ? Color.FromRgb(0x94, 0xA3, 0xB8) : Color.FromRgb(0x47, 0x55, 0x69));
        double show = pen ? VideoPlan.Ease(Math.Clamp(local / 0.6, 0, 1)) : 1;
        if (show <= 0) return;
        if (placing.Lanes.Count > 0)
        {
            var all = placing.Lanes.Select(l => l.Band).Aggregate(Rect.Union);
            dc.PushOpacity(show);
            for (int i = 0; i < placing.Lanes.Count; i++)
            {
                var (name, band) = placing.Lanes[i];
                if (i % 2 == 0) dc.DrawRectangle(new SolidColorBrush(light ? Color.FromArgb(0x0C, 0, 0, 0) : Color.FromArgb(0x0C, 0xFF, 0xFF, 0xFF)), null, band);
                var t = Text(name, 26 * U, CardText, Bold, (across ? placing.LaneHeader : band.Width) - 20 * U, 2);
                var head = across ? new Rect(band.X, band.Y, placing.LaneHeader, band.Height) : new Rect(band.X, band.Y, band.Width, placing.LaneHeader);
                dc.DrawRectangle(new SolidColorBrush(light ? Color.FromArgb(0x14, 0, 0, 0) : Color.FromArgb(0x16, 0xFF, 0xFF, 0xFF)), null, head);
                Reveal(dc, t, new Point(head.X + (head.Width - t.Width) / 2, head.Y + (head.Height - t.Height) / 2), show);
                if (i > 0)
                {
                    var from = across ? band.TopLeft : band.TopLeft;
                    var to = across ? band.TopRight : band.BottomLeft;
                    dc.DrawLine(new Pen(edge, 1.5 * U), from, to);
                }
            }
            dc.DrawLine(new Pen(edge, 1.5 * U), across ? new Point(all.X + placing.LaneHeader, all.Y) : new Point(all.X, all.Y + placing.LaneHeader),
                across ? new Point(all.X + placing.LaneHeader, all.Bottom) : new Point(all.Right, all.Y + placing.LaneHeader));
            dc.DrawRectangle(null, new Pen(edge, 2 * U), all);
            dc.Pop();
        }
        if (placing.System is { } system)
        {
            // The subject: a plain rectangle with its name in the top-left corner (UML 2.5.1, 18.1.4).
            var shape = new RectangleGeometry(system);
            dc.DrawGeometry(new SolidColorBrush(Color.FromArgb((byte)(show * (light ? 0x0C : 0x10)), light ? (byte)0 : (byte)0xFF, light ? (byte)0 : (byte)0xFF, light ? (byte)0 : (byte)0xFF)), null, shape);
            if (pen) Trace(dc, shape, edge, 2.5 * U, Math.Clamp(local / 0.8, 0, 1));
            else dc.DrawGeometry(null, new Pen(edge, 2.5 * U), shape);
            if (placing.SystemTitle is { Length: > 0 } name)
            {
                var t = Text(name, 28 * U, CardText, Bold, system.Width - 40 * U, 1);
                Reveal(dc, t, new Point(system.X + 20 * U, system.Y + 16 * U), pen ? Math.Clamp((local - 0.4) / 0.5, 0, 1) : 1);
            }
        }
    }
}
