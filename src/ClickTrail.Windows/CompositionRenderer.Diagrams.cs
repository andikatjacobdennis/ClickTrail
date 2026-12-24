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
    private sealed record DiagramPlacing(Dictionary<string, Rect> Boxes, Dictionary<int, List<Point>> Routes, Dictionary<int, Point> Labels, double Scale, Point Centre)
    {
        /// <summary>Swim lanes: each lane's name and band, and how deep the band of names is.</summary>
        public List<(string Name, Rect Band)> Lanes { get; init; } = new();
        public double LaneHeader { get; init; }
        /// <summary>Where each multiplicity goes: by line, and whether it is at the line's far end.</summary>
        public Dictionary<(int Edge, bool AtTo), Point> Ends { get; init; } = new();
        /// <summary>Use cases: the system box round them, and its name.</summary>
        public Rect? System { get; init; }
        public string? SystemTitle { get; init; }
        /// <summary>Zones and packages round boxes, outer ones first.</summary>
        public List<ZoneBox> Zones { get; init; } = new();
    }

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
        if (!_poster && index > 0 && Diagrams.FollowsOn(s, C.Scenes[index - 1]) && DrawFollowing(dc, index, s, local)) return;
        DrawDiagramCore(dc, index, s, local);
    }

    /// <summary>Where each box of a diagram scene is on the frame, once laid out (worked out by drawing it, if not yet drawn).</summary>
    private readonly Dictionary<int, Dictionary<string, Rect>> _diagramScreen = new();

    /// <summary>A diagram's boxes moving to a new version: where each was on the frame, and how far it has come (0 to 1).</summary>
    private (Dictionary<string, Rect> From, double T)? _glide;

    private Dictionary<string, Rect> ScreenBoxes(int index)
    {
        if (!_diagramScreen.ContainsKey(index))
        {
            var scratch = new DrawingGroup();
            var kept = LastDiagram;
            using (var dc = scratch.Open()) DrawDiagramCore(dc, index, C.Scenes[index], _timeline.Lengths[index]);
            LastDiagram = kept;
        }
        return _diagramScreen.TryGetValue(index, out var found) ? found : new Dictionary<string, Rect>();
    }

    /// <summary>A zoom: at 0 nothing moves; at 1 <paramref name="target"/> fills the frame, in its middle.</summary>
    private Transform ZoomTo(Rect target, double t)
    {
        double most = Math.Min(_width / Math.Max(1, target.Width), _height / Math.Max(1, target.Height));
        double k = Math.Pow(most, t);
        var from = new Point(target.X + target.Width / 2, target.Y + target.Height / 2);
        var to = from + (new Point(_width / 2.0, _height / 2.0) - from) * t;
        return new MatrixTransform(k, 0, 0, k, to.X - k * from.X, to.Y - k * from.Y);
    }

    private static double Between(double x, double from, double to) => VideoPlan.Ease(Math.Clamp((x - from) / (to - from), 0, 1));

    /// <summary>
    /// A diagram that follows on from the one before, in its first moments: zooming into one of its boxes (which
    /// opens into this diagram), out of one of this diagram's boxes (the one before shrinking back into it), or a
    /// new version (the boxes gliding to their new places). False once that is over.
    /// </summary>
    private bool DrawFollowing(DrawingContext dc, int index, Scene s, double local)
    {
        var o = s.Diagram!;
        var before = C.Scenes[index - 1];
        double beforeEnd = _timeline.Lengths[index - 1];
        if (o.Inside is { Length: > 0 } inside)
        {
            if (local >= Diagrams.ZoomSeconds || !ScreenBoxes(index - 1).TryGetValue(inside, out var target)) return false;
            double share = local / Diagrams.ZoomSeconds;
            dc.PushTransform(ZoomTo(target, VideoPlan.Ease(share)));
            dc.PushOpacity(1 - Between(share, 0.55, 1));
            DrawDiagramCore(dc, index - 1, before, beforeEnd);
            dc.Pop();
            dc.Pop();
            dc.PushOpacity(Between(share, 0.6, 1));
            DrawDiagramCore(dc, index, s, local);
            dc.Pop();
            return true;
        }
        if (o.OutOf is { Length: > 0 } outOf)
        {
            if (local >= Diagrams.ZoomSeconds || !ScreenBoxes(index).TryGetValue(outOf, out var home)) return false;
            // The zoom into a box played backwards: the diagram before fades away, the box comes up filling the
            // frame, and the picture pulls back to show the whole of this diagram.
            double share = local / Diagrams.ZoomSeconds;
            dc.PushTransform(ZoomTo(home, 1 - Between(share, 0.3, 1)));
            dc.PushOpacity(Between(share, 0.15, 0.4));
            DrawDiagramCore(dc, index, s, local);
            dc.Pop();
            dc.Pop();
            dc.PushOpacity(1 - Between(share, 0, 0.3));
            DrawDiagramCore(dc, index - 1, before, beforeEnd);
            dc.Pop();
            return true;
        }
        if (local >= Diagrams.ChangeSeconds) return false;
        // A new version: the one before fades (its arrows and the boxes that are gone), then the boxes glide.
        var was = ScreenBoxes(index - 1);
        if (local < 0.3)
        {
            dc.PushOpacity(1 - local / 0.3);
            DrawDiagramCore(dc, index - 1, before, beforeEnd);
            dc.Pop();
        }
        _glide = (was, VideoPlan.Ease(Math.Clamp((local - 0.3) / (Diagrams.ChangeSeconds - 0.3), 0, 1)));
        try { DrawDiagramCore(dc, index, s, local); }
        finally { _glide = null; }
        return true;
    }

    private void DrawDiagramCore(DrawingContext dc, int index, Scene s, double local)
    {
        if (_tips is null && ByHand.Is(s.Write) && !PrintHands) { DrawDiagramByHand(dc, index, s, local); return; }
        if (s.Diagram?.Type == DiagramType.Sequence)
        {
            DrawSequence(dc, index, s, local);
            return;
        }
        if (s.Title is { Length: > 0 } heading)
        {
            var t = Text(TitleWords(heading), 40 * this.U, CardText, Bold, _width * 0.8, 1);
            Put(dc, t, new Point((_width - t.Width) / 2, s.Board is null ? 40 * this.U : UnderFrame));
        }
        // A diagram with few classes can be drawn larger: every size below grows with it.
        double U = this.U * Math.Clamp(s.Scale ?? 1, 0.5, 2);
        var area = LessonArea(index);
        // Handwriting hangs lower than print, and on a board the title begins under the frame.
        if (ByHand.Is(s.Write) && s.Title is { Length: > 0 })
        {
            double lower = 14 * this.U + (s.Board is null ? 0 : UnderFrame - 40 * this.U);
            area = new Rect(area.X, area.Y + lower, area.Width, Math.Max(10, area.Height - lower));
        }
        var (nodes, edges, _) = Diagrams.Expand(s);
        var times = _timeline.Lesson(index)?.Diagram;
        bool pen = times?.Pen == true && !_poster;
        // Two lines into one action of a flow meet first in a merge, as UML draws it.
        (nodes, edges) = Diagrams.WithMerges(s, nodes, edges, times?.Edges, times?.Pen == true);
        // What is drawn, part by part, for checks against the model.
        var record = new DiagramRecord();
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
            bool inside = n.Kind is NodeKind.Decision or NodeKind.UseCase;
            var title = Text(n.Title, (n.Kind is NodeKind.Actor or NodeKind.Provided ? 24 : 28) * U, note ? dark : n.Kind is NodeKind.Actor or NodeKind.Bar or NodeKind.Provided ? CardText : Brushes.White,
                titleFace, inside ? _width * 0.15 : _width * 0.3, inside ? 3 : 2);
            if (n.Kind == NodeKind.Object) title.SetTextDecorations(TextDecorations.Underline);

            FormattedText Member(string text)
            {
                bool isAbstract = text.TrimEnd().EndsWith("{abstract}", StringComparison.OrdinalIgnoreCase);
                var shown = isAbstract ? text.TrimEnd()[..^"{abstract}".Length].TrimEnd() : text;
                var face = note ? Regular : isAbstract ? new Typeface(Mono, FontStyles.Italic, FontWeights.Normal, FontStretches.Normal) : Code;
                return Text(MathInText.Held(shown), 21 * U, note ? new SolidColorBrush(Color.FromRgb(0x33, 0x33, 0x33)) : new SolidColorBrush(CodeText), face, _width * 0.32, 2);
            }
            var compartments = new List<List<FormattedText>>();
            if (n.Attributes is not null || n.Operations is not null)
            {
                compartments.Add((n.Attributes ?? new List<string>()).Select(Member).ToList());
                // An object has its name and its values only: UML gives it no operations.
                if (n.Kind != NodeKind.Object) compartments.Add((n.Operations ?? new List<string>()).Select(Member).ToList());
            }
            else if (n.Lines.Count > 0) compartments.Add(n.Lines.Select(Member).ToList());

            double pad = 14 * U;
            double stereotype = n.Kind == NodeKind.Interface ? 22 * U : 0;
            double widest = compartments.SelectMany(c => c).Select(l => l.Width).DefaultIfEmpty(0).Max();
            double icon = Image(n.Image, IconSize) is not null ? 46 * U : 0;
            double nameWidth = title.Width + (icon > 0 ? icon + 10 * U : 0);
            bool plain = n.Kind is NodeKind.Box or NodeKind.State or NodeKind.Component or NodeKind.Package;
            double w = Math.Max(plain ? 150 * U : 190 * U, Math.Max(nameWidth, widest) + pad * (plain ? 3 : 2));
            double h = pad + stereotype + Math.Max(title.Height, icon) + pad + compartments.Sum(c => Math.Max(c.Sum(l => l.Height + 3 * U), 10 * U) + pad);
            if (plain) h = Math.Max(h, (s.Diagram?.Type == DiagramType.Flow ? 60 : 76) * U);
            // A component has its mark in the top-right corner; a package has its tab on top.
            if (n.Kind == NodeKind.Component) w += 40 * U;
            if (n.Kind == NodeKind.Package) h += FolderTab * U;
            switch (n.Kind)
            {
                case NodeKind.Start: w = h = 34 * U; break;
                case NodeKind.End: w = h = 40 * U; break;
                case NodeKind.Bar: (w, h) = s.Diagram?.Across == true ? (12 * U, 170 * U) : (170 * U, 12 * U); break;
                // A merge (a diamond with no words) is small.
                case NodeKind.Decision when n.Title.Length == 0: w = h = 56 * U; break;
                case NodeKind.Decision: w = Math.Max(150 * U, title.Width * 1.6 + 50 * U); h = Math.Max(100 * U, title.Height * 1.7 + 44 * U); break;
                case NodeKind.UseCase: w = Math.Max(190 * U, title.Width * 1.3 + 56 * U); h = Math.Max(88 * U, title.Height + 50 * U); break;
                case NodeKind.Actor: w = Math.Max(96 * U, title.Width + 12 * U); h = 98 * U + title.Height; break;
                case NodeKind.Table: (w, h) = TableSize(n, U); break;
                // The ball, with room kept round it for its name (above and to the right, whichever way the lines come).
                case NodeKind.Provided: w = Ball * U + 2 * (title.Width + 34 * U); h = Ball * U + 2 * (title.Height + 30 * U); break;
            }
            // A box with a picture: the picture above its name.
            if (n.Icon is { Length: > 0 } && !Shaped(n.Kind) && n.Kind != NodeKind.Table)
            {
                w = Math.Max(w, 160 * U);
                h += (IconSide + 14) * U;
            }
            sizes.Add((w, h));
            var box = new Rect(area.X + area.Width * (n.X ?? 0.5) - w / 2, area.Y + area.Height * (n.Y ?? 0.5) - h / 2, w, h);
            drawn.Add((n, box, title, compartments, colour));
        }
        // A fork or a join is laid out as long as the branches it meets side by side, so that no box is put where it reaches.
        bool barsAcross = s.Diagram?.Across == true;
        for (int i = 0; i < nodes.Count; i++)
        {
            if (nodes[i].Kind != NodeKind.Bar || !Diagrams.Free(nodes[i])) continue;
            double Span(IEnumerable<string> ids)
            {
                var along = ids.Select(id => nodes.FindIndex(n => n.Id == id)).Where(j => j >= 0 && j != i).Select(j => barsAcross ? sizes[j].H : sizes[j].W).ToList();
                return along.Count < 2 ? 0 : along.Sum() - along[0] / 2 - along[^1] / 2 + 70 * U * (along.Count - 1) + 72 * U;
            }
            var id = nodes[i].Id;
            double want = Math.Max(Span(edges.Where(e => e.From == id && e.To != id).Select(e => e.To).Distinct()),
                Span(edges.Where(e => e.To == id && e.From != id).Select(e => e.From).Distinct()));
            if (want <= (barsAcross ? sizes[i].H : sizes[i].W)) continue;
            sizes[i] = barsAcross ? (sizes[i].W, want) : (want, sizes[i].H);
            var b0 = drawn[i].Box;
            drawn[i] = drawn[i] with { Box = new Rect(b0.X + b0.Width / 2 - sizes[i].W / 2, b0.Y + b0.Height / 2 - sizes[i].H / 2, sizes[i].W, sizes[i].H) };
        }
        // A box is made long enough for the lines it meets on its busiest side, each with room for its arrowhead (lines
        // into one parent share one place), and a little more for multiplicities.
        if (s.Diagram?.Type is not (DiagramType.UseCase or DiagramType.Er))
        {
            var indexOf = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < nodes.Count; i++) indexOf.TryAdd(nodes[i].Id, i);
            var down = nodes.Select(_ => new HashSet<string>(StringComparer.Ordinal)).ToList();
            var up = nodes.Select(_ => new HashSet<string>(StringComparer.Ordinal)).ToList();
            var counted = new int[nodes.Count];
            for (int k = 0; k < edges.Count; k++)
            {
                var e = edges[k];
                if (e.From == e.To || !indexOf.TryGetValue(e.From, out int a) || !indexOf.TryGetValue(e.To, out int b)) continue;
                bool general = e.Style is EdgeStyle.Inherits or EdgeStyle.Implements or EdgeStyle.Requires;
                var (upper, lower) = general ? (b, a) : (a, b);
                down[upper].Add(general ? "shared " + e.Style : "line " + k);
                up[lower].Add("line " + k);
                if (e.FromMultiplicity is { Length: > 0 }) counted[a]++;
                if (e.ToMultiplicity is { Length: > 0 }) counted[b]++;
            }
            for (int i = 0; i < nodes.Count; i++)
            {
                if (!Diagrams.Free(nodes[i]) || Shaped(nodes[i].Kind) || nodes[i].Kind is NodeKind.Table or NodeKind.Bar) continue;
                int most = Math.Max(down[i].Count, up[i].Count);
                if (most < 2) continue;
                double need = (most + 1) * 40 * U + counted[i] * 60 * U;
                if (need <= (barsAcross ? sizes[i].H : sizes[i].W)) continue;
                sizes[i] = barsAcross ? (sizes[i].W, need) : (need, sizes[i].H);
                var b0 = drawn[i].Box;
                drawn[i] = drawn[i] with { Box = new Rect(b0.X + b0.Width / 2 - sizes[i].W / 2, b0.Y + b0.Height / 2 - sizes[i].H / 2, sizes[i].W, sizes[i].H) };
            }
        }
        var placing = Diagrams.LaidOut(nodes) ? Place(index, s, nodes, edges, sizes, area, U) : null;
        for (int i = 0; i < drawn.Count; i++)
        {
            if (placing is not null && placing.Boxes.TryGetValue(drawn[i].Node.Id, out var laid)) drawn[i] = drawn[i] with { Box = laid };
            if (drawn[i].Node.Kind == NodeKind.Provided) drawn[i] = drawn[i] with { Box = BallOf(drawn[i].Box, U) };
        }
        // Where the boxes are on the frame: kept for a diagram that follows on from this one.
        var onFrame = placing is not null ? new ScaleTransform(placing.Scale, placing.Scale, placing.Centre.X, placing.Centre.Y).Value : Matrix.Identity;
        if (_glide is null && !_diagramScreen.ContainsKey(index))
        {
            var screen = new Dictionary<string, Rect>(StringComparer.Ordinal);
            foreach (var d in drawn) screen.TryAdd(d.Node.Id, Rect.Transform(d.Box, onFrame));
            _diagramScreen[index] = screen;
        }
        // A new version: each box that was in the one before glides from where it was.
        if (_glide is { } glide && onFrame.HasInverse)
        {
            var back = onFrame;
            back.Invert();
            for (int i = 0; i < drawn.Count; i++)
            {
                if (!glide.From.TryGetValue(drawn[i].Node.Id, out var was)) continue;
                var now = Rect.Transform(drawn[i].Box, onFrame);
                double t = glide.T;
                var between = new Rect(was.X + (now.X - was.X) * t, was.Y + (now.Y - was.Y) * t, was.Width + (now.Width - was.Width) * t, was.Height + (now.Height - was.Height) * t);
                drawn[i] = drawn[i] with { Box = Rect.Transform(between, back) };
            }
        }
        for (int i = 0; i < drawn.Count; i++) boxes.TryAdd(drawn[i].Node.Id, drawn[i].Box);
        if (placing is not null) dc.PushTransform(new ScaleTransform(placing.Scale, placing.Scale, placing.Centre.X, placing.Centre.Y));
        if (placing is not null) DrawFrames(dc, placing, s.Diagram?.Across == true, pen, local, U);
        // Zones and packages round boxes: worked out with the layout, or round boxes placed by hand.
        var zones = placing?.Zones is { Count: > 0 } laidZones ? laidZones
            : nodes.Any(n => Diagrams.ZonePath(n.Zone).Length > 0)
                ? DiagramLayout.Round(drawn.Select(d => new DiagramBox(d.Box.X, d.Box.Y, d.Box.Width, d.Box.Height)).ToList(), nodes.Select(n => n.Zone).ToList(),
                    ZonePad * U, ZoneTab * U, p => ZoneTitleWidth(p, U))
                : new List<ZoneBox>();
        // A new version's zones come once its boxes are in place.
        DrawZones(dc, zones, Diagrams.ZonesOf(s), nodes, NodeAt, pen, local, U, s.Diagram?.Changes == true && index > 0 ? Diagrams.ChangeSeconds : 0);

        // A walk through a state machine or a flow: the box whose name was said last is the current one, and the
        // arrow from the one before is lit, a dot running along it.
        int current = -1, litEdge = -1;
        double currentLit = 0, travel = 1;
        if (!_poster && times?.Walk is { Count: > 0 } walk)
        {
            int wi = -1;
            for (int i = 0; i < walk.Count; i++) if (walk[i].At <= local) wi = i;
            if (wi >= 0 && walk[wi].Node < nodes.Count)
            {
                current = walk[wi].Node;
                currentLit = Math.Clamp((local - walk[wi].At) / 0.3, 0, 1);
                if (wi > 0 && walk[wi - 1].Node != current && walk[wi - 1].Node < nodes.Count)
                {
                    string fromId = nodes[walk[wi - 1].Node].Id, toId = nodes[current].Id;
                    litEdge = edges.FindIndex(e => e.From == fromId && e.To == toId);
                    travel = Math.Clamp((local - walk[wi].At) / 0.6, 0, 1);
                }
            }
        }

        // Relationships under the classes.
        bool lightCanvas = Luminance(ColourOf(C.Canvas.Background, Color.FromRgb(0x1E, 0x29, 0x3B))) > 0.5;
        var line = lightCanvas ? Color.FromRgb(0x47, 0x55, 0x69) : Color.FromRgb(0xCB, 0xD5, 0xE1);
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
        var paths = new Dictionary<int, List<Point>>();
        var kindOf = new Dictionary<string, NodeKind>(StringComparer.Ordinal);
        foreach (var n in nodes) kindOf.TryAdd(n.Id, n.Kind);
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
            // A note is attached by a dashed line with no arrowhead, as UML draws it.
            bool toNote = kindOf.TryGetValue(e.From, out var nf) && nf == NodeKind.Note || kindOf.TryGetValue(e.To, out var nt) && nt == NodeKind.Note;
            var notation = UmlNotation.For(e.Style, toNote);
            bool dashed = notation.Dashed;
            // Between tables: no arrowheads, crow's feet at the ends instead.
            bool er = s.Diagram?.Type == DiagramType.Er;
            bool triangle = notation.Mark == MarkerKind.HollowTriangle && !er;
            bool diamond = notation.Mark is MarkerKind.FilledDiamond or MarkerKind.HollowDiamond && !er;
            // A required interface: a plain line ending in a socket round the ball.
            bool socket = notation.Mark == MarkerKind.Socket;
            bool plain = notation.Mark is null || er || socket;
            bool walked = ei == litEdge;
            var brush = new SolidColorBrush(walked ? Accent : line);
            var pen2 = new Pen(brush, (walked ? 3.4 : 2.2) * U)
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
            if (socket) trimmed[^1] = b - dEnd * 8 * U;
            var shown = Along(trimmed, grow);
            paths[ei] = trimmed;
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
            if (pen && grow < 1 && _tips is { } tipsHere) tipsHere.Add(shown[^1]);
            else if (pen && grow < 1) dc.DrawEllipse(brush, null, shown[^1], 4.5 * U, 4.5 * U);
            // The walk: a dot running along the lit arrow.
            if (walked && travel < 1 && grow >= 1) dc.DrawEllipse(brush, null, Along(trimmed, VideoPlan.Ease(travel))[^1], 7 * U, 7 * U);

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
                dc.DrawGeometry(notation.Mark == MarkerKind.FilledDiamond ? brush : new SolidColorBrush(NodeBack), solid, g);
                record.Markers.Add(new RecordedMarker(ei, notation.Mark!.Value, e.From, false,
                    (a.X, a.Y), (-dStart.X, -dStart.Y), head * 1.6, head * 0.84));
            }
            if (grow < 1) continue;
            if (socket) Socket(dc, new Point(to.X + to.Width / 2, to.Y + to.Height / 2), dEnd, brush, U, 1);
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
            record.Lines.Add(new RecordedLine(ei, e.From, e.To, e.Style, dashed, path.Select(p => (p.X, p.Y)).ToList()));
            if (triangle) record.Markers.Add(new RecordedMarker(ei, MarkerKind.HollowTriangle, e.To, true, (b.X, b.Y), (dEnd.X, dEnd.Y), head, head * 1.16));
            else if (socket) record.Markers.Add(new RecordedMarker(ei, MarkerKind.Socket, e.To, true, (b.X, b.Y), (dEnd.X, dEnd.Y), 8 * U, Ball * U));
            else if (!diamond && !plain) record.Markers.Add(new RecordedMarker(ei, MarkerKind.OpenArrow, e.To, true, (b.X, b.Y), (dEnd.X, dEnd.Y), head * 0.9, head));

            var label = ShownLabel(e, kindOf.GetValueOrDefault(e.From));
            if (label is { Length: > 0 })
            {
                // On the middle of the longest straight run, clear of the corners (a laid-out diagram has its places chosen).
                int longest = 0;
                for (int i = 1; i < path.Count - 1; i++) if ((path[i + 1] - path[i]).Length > (path[longest + 1] - path[longest]).Length) longest = i;
                var mid = placing is not null && placing.Labels.TryGetValue(ei, out var chosen) ? chosen : path[longest] + (path[longest + 1] - path[longest]) * 0.5;
                // A lit label on a light page is a darker accent, so that it can still be read.
                var ink = walked && lightCanvas ? new SolidColorBrush(Mix(Accent, Colors.Black, 0.5)) : brush;
                var t = Text(label, LabelSize(s) * U, ink, SemiBold, _width * 0.25, 1);
                var tag = new Rect(mid.X - t.Width / 2 - 8 * U, mid.Y - t.Height / 2 - 3 * U, t.Width + 16 * U, t.Height + 6 * U);
                dc.DrawRoundedRectangle(new SolidColorBrush(lightCanvas ? Color.FromArgb(0xE6, 0xF8, 0xFA, 0xFC) : Color.FromArgb(0xE6, 0x0B, 0x11, 0x1C)), null, tag, 6 * U, 6 * U);
                Put(dc, t, new Point(tag.X + 8 * U, tag.Y + 3 * U));
                var role = kindOf.GetValueOrDefault(e.From) == NodeKind.Decision ? LabelRole.Guard : label.StartsWith('«') ? LabelRole.Keyword : LabelRole.Name;
                record.Labels.Add(new RecordedLabel(label, role, null, ei, null, tag.X, tag.Y, tag.Width, tag.Height));
            }
            void Multiplicity(string? text, Point end, Vector inward, bool atTo)
            {
                if (text is not { Length: > 0 }) return;
                var m = Text(text, 19 * U, brush, SemiBold, 200 * U, 1);
                // Its place was chosen with the routes: beside the end, clear of the arrowhead and of the lines round it.
                var at = placing is not null && placing.Ends.TryGetValue((ei, atTo), out var chosenEnd) ? chosenEnd : MultiplicityAt(end, inward, m, 1, U);
                Put(dc, m, new Point(at.X - m.Width / 2, at.Y - m.Height / 2));
                record.Labels.Add(new RecordedLabel(text, LabelRole.Multiplicity, atTo ? e.To : e.From, ei, atTo, at.X - m.Width / 2, at.Y - m.Height / 2, m.Width, m.Height));
            }
            if (er)
            {
                var canvas = new SolidColorBrush(ColourOf(C.Canvas.Background, Color.FromRgb(0x1E, 0x29, 0x3B)));
                CrowsFoot(dc, a, -dStart, e.FromMultiplicity, brush, canvas, U);
                CrowsFoot(dc, b, dEnd, e.ToMultiplicity, brush, canvas, U);
                continue;
            }
            Multiplicity(e.FromMultiplicity, a, dStart, false);
            Multiplicity(e.ToMultiplicity, b, -dEnd, true);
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
            double tint = ni == current ? currentLit : 0;
            boxLit = Math.Max(boxLit, tint);
            // Data arriving: the box it reaches glows for a moment.
            foreach (var m in times?.Moves ?? Array.Empty<DiagramMove>())
            {
                double since = local - m.At - Diagrams.MoveSeconds;
                if (m.To == ni && since >= 0 && since < 0.6) boxLit = Math.Max(boxLit, 1 - since / 0.6);
            }
            var marked = n.Highlights.Where(h => h.Text is { Length: > 0 } && Lit(h) > 0).ToList();
            var shapeNotation = UmlNotation.For(n.Kind);
            record.Shapes.Add(new RecordedShape(n.Id, n.Kind, shapeNotation.Outline, n.Title, box.X, box.Y, box.Width, box.Height)
            {
                Underlined = shapeNotation.Underlined, Italic = shapeNotation.Italic, Keyword = shapeNotation.Keyword, Compartments = compartments.Count,
            });
            double k = (pen ? 1 : 0.85 + 0.15 * appear) * (1 + 0.05 * boxLit);
            dc.PushTransform(new ScaleTransform(k, k, box.X + box.Width / 2, box.Y + box.Height / 2));
            dc.PushOpacity(appear);
            if (boxLit > 0)
            {
                for (int i = 1; i <= 6; i++)
                {
                    var g = box;
                    g.Inflate(i * 4 * U, i * 4 * U);
                    var glow = new SolidColorBrush(Color.FromArgb((byte)(34 * boxLit), 0xFB, 0xBF, 0x24));
                    if (Shaped(n.Kind)) dc.DrawGeometry(glow, null, Outline(n.Kind, g, U));
                    else dc.DrawRoundedRectangle(glow, null, g, i * 4 * U, i * 4 * U);
                }
            }
            // An interface that is only required: its name, and the sockets that reach for it.
            // Its name clear of the lines and the sockets: above it to the left when the lines run across, to its right
            // when they run down.
            void InterfaceName()
            {
                double reach = Ball * U / 2 + 14 * U;
                var c = new Point(box.X + box.Width / 2, box.Y + box.Height / 2);
                var at = s.Diagram?.Across == true
                    ? new Point(c.X + Ball * U / 2 - title.Width, c.Y - reach - title.Height)
                    : new Point(c.X + reach + 6 * U, c.Y - title.Height / 2);
                Reveal(dc, title, at, pen ? words : 1);
            }
            if (n.Kind == NodeKind.Provided && !edges.Any(e => e.To == n.Id && e.Style != EdgeStyle.Requires))
            {
                InterfaceName();
                dc.Pop();
                dc.Pop();
                continue;
            }
            if (n.Kind == NodeKind.Table)
            {
                DrawTable(dc, n, box, colour, pen, outline, words, U, tint);
                dc.Pop();
                dc.Pop();
                continue;
            }
            if (Shaped(n.Kind))
            {
                DrawShaped(dc, n, box, title, colour, pen, outline, words, U, tint);
                if (n.Kind == NodeKind.Provided) InterfaceName();
                dc.Pop();
                dc.Pop();
                continue;
            }
            double filled = pen ? VideoPlan.Ease(outline) : 1;
            bool rounded = n.Kind is NodeKind.Box or NodeKind.State;
            double corner = rounded ? (n.Kind == NodeKind.State ? 26 : 16) * U : 0;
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
            else if (!pen && !rounded && n.Kind != NodeKind.Package) dc.DrawRectangle(new SolidColorBrush(NodeBack), border, box);
            else
            {
                var shape = n.Kind == NodeKind.Package ? Folder(box, Math.Max(60 * U, box.Width * 0.4), FolderTab * U) : (Geometry)new RectangleGeometry(box, corner, corner);
                var back = Mix(NodeBack, colour, 0.28 * tint);
                dc.DrawGeometry(new SolidColorBrush(Color.FromArgb((byte)(255 * filled), back.R, back.G, back.B)), null, shape);
                if (pen) Trace(dc, shape, border.Brush, border.Thickness, outline);
                else dc.DrawGeometry(null, border, shape);
            }

            if (n.Kind == NodeKind.Component) ComponentMark(dc, box, colour, U, pen ? outline * 1.5 - 0.5 : 1);
            // The words, written line by line from left to right when the pen draws.
            int lines = (n.Kind == NodeKind.Interface ? 1 : 0) + 1 + compartments.Sum(c => c.Count), written = 0;
            double Share() => pen ? Math.Clamp(words * lines - written++, 0, 1) : 1;
            void Write(FormattedText t, Point at, double share)
            {
                if (share <= 0) return;
                if (share >= 1) { Put(dc, t, at); return; }
                _tips?.Add(new Point(at.X + t.Width * share, at.Y + t.Height * (0.6 + 0.12 * Math.Sin(t.Width * share / (7 * U)))));
                dc.PushClip(new RectangleGeometry(new Rect(at.X - 2 * U, at.Y - 6 * U, t.Width * share + 2 * U, t.Height + 12 * U)));
                Put(dc, t, at);
                dc.Pop();
            }
            double folder = n.Kind == NodeKind.Package ? FolderTab * U : 0;
            double pad = 14 * U, y = box.Y + pad + folder;
            if (n.Kind == NodeKind.Interface)
            {
                var st = Text("«interface»", 18 * U, new SolidColorBrush(colour), Regular, box.Width, 1);
                Write(st, new Point(box.X + (box.Width - st.Width) / 2, y), Share());
                y += 22 * U;
            }
            bool left = note;
            double centred = (rounded || n.Kind is NodeKind.Component or NodeKind.Package) && compartments.Count == 0 ? (box.Height - title.Height - 2 * pad - folder) / 2 : 0;
            if (n.Icon is { Length: > 0 } picture)
            {
                // The picture first (as the outline is traced), the name under it.
                double side = IconSide * U;
                DrawIcon(dc, picture, new Rect(box.X + (box.Width - side) / 2, box.Y + 18 * U, side, side), colour, pen ? outline * 1.3 : 1, U);
                centred = 18 * U + side + 10 * U - pad;
            }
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
                // A component's name is centred in the room left of its mark.
                double room = n.Kind == NodeKind.Component ? box.Width - 34 * U : box.Width;
                Write(title, new Point(left ? box.X + pad : box.X + (room - title.Width) / 2, y + Math.Max(0, centred)), Share());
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
        if (times?.Moves is { Count: > 0 } moves) DrawMoves(dc, moves, paths, local, U);
        if (placing is not null) dc.Pop();
        if (_tips is { } handTips) for (int i = 0; i < handTips.Count; i++) handTips[i] = onFrame.Transform(handTips[i]);
        LastDiagram = record.Mapped(p =>
        {
            var q = onFrame.Transform(new Point(p.X, p.Y));
            return (q.X, q.Y);
        });
    }

    /// <summary>What the last diagram drawn showed, part by part, on the frame.</summary>
    internal DiagramRecord? LastDiagram { get; private set; }



    /// <summary>
    /// The words shown on a line: its label, «create» on a line that creates, and a guard in square brackets on a way out of
    /// a decision, as UML writes it ("[no]").
    /// </summary>
    private static string? ShownLabel(DiagramEdge e, NodeKind from)
    {
        var label = e.Label ?? (e.Style == EdgeStyle.Creates ? "«create»" : null);
        if (from == NodeKind.Decision && label is { Length: > 0 } guard && !guard.TrimStart().StartsWith('[')) return "[" + guard.Trim() + "]";
        return label;
    }

    /// <summary>
    /// Where a multiplicity goes: beside its end of the line, wholly to one side of it (<paramref name="side"/> 1 or -1)
    /// and past the box's edge, so that it never touches the arrowhead or the line.
    /// </summary>
    private static Point MultiplicityAt(Point end, Vector inward, FormattedText m, double side, double U)
    {
        var across = new Vector(-inward.Y, inward.X);
        double along = Math.Abs(inward.X) * m.Width / 2 + Math.Abs(inward.Y) * m.Height / 2;
        double aside = Math.Abs(across.X) * m.Width / 2 + Math.Abs(across.Y) * m.Height / 2;
        return end + inward * (10 * U + along) + across * side * (18 * U + aside);
    }

    /// <summary>How big the words on the arrows are: larger in state machines, flows and use cases, whose labels are short.</summary>
    /// <summary>How lines meet a box of this kind: at the middle of a dot or a ball, by the corners of a decision, anywhere along a bar, else spread along the side.</summary>
    private static PortStyle PortStyleOf(NodeKind kind) => kind switch
    {
        NodeKind.Start or NodeKind.End or NodeKind.Provided => PortStyle.Centre,
        NodeKind.Bar => PortStyle.Bar,
        NodeKind.Decision => PortStyle.Corners,
        _ => PortStyle.Spread,
    };

    private static double LabelSize(Scene s) => s.Diagram?.Type is DiagramType.State or DiagramType.Flow or DiagramType.UseCase ? 26 : 20;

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
            .Select(e => e.Style is EdgeStyle.Inherits or EdgeStyle.Implements or EdgeStyle.Requires ? (at[e.To], at[e.From]) : (at[e.From], at[e.To])).ToList();
        bool across = s.Diagram?.Across == true;
        // More room between the layers when the arrows have words on them.
        bool worded = edges.Any(e => e.Label is { Length: > 0 } || e.Style == EdgeStyle.Creates);
        // Flows have many short steps: closer layers, so that a long one still fits the frame.
        bool flowType = s.Diagram?.Type == DiagramType.Flow;
        double layerGap = flowType ? (across ? 110 : 60) * U + (worded ? 30 * U : 0) : (across ? 150 : 110) * U + (worded ? 40 * U : 0);
        bool usecase = s.Diagram?.Type == DiagramType.UseCase;
        List<(double X, double Y)> centres;
        double width, height, laneHeader = 0;
        var lanes = new List<(string Name, Rect Band)>();
        LayeredLayout? laid = null;
        Rect? system = null;
        string? systemTitle = usecase ? Diagrams.SystemOf(s) : null;
        var laneNames = nodes.Select(n => n.Lane).OfType<string>().Where(l => l.Length > 0).Distinct(StringComparer.Ordinal).ToList();
        var zones = new List<ZoneBox>();
        bool zoned = !usecase && laneNames.Count == 0 && nodes.Any(n => Diagrams.ZonePath(n.Zone).Length > 0);
        if (usecase)
        {
            double titleHeight = systemTitle is { Length: > 0 } ? Text(systemTitle, 28 * U, CardText, Bold, _width, 1).Height + 24 * U : 0;
            (centres, width, height, var box) = UseCaseLayout(nodes, edges, sizes, titleHeight, U);
            system = box;
        }
        else if (laneNames.Count > 0)
        {
            var lane = nodes.Select(n => n.Lane is { Length: > 0 } l ? laneNames.IndexOf(l) : -1).ToArray();
            // A box with no lane (the start dot, say) joins the lane of a box it links to.
            for (int pass = 0; pass < 3; pass++)
                foreach (var (u, v) in links)
                {
                    if (lane[u] < 0 && lane[v] >= 0) lane[u] = lane[v];
                    else if (lane[v] < 0 && lane[u] >= 0) lane[v] = lane[u];
                }
            for (int i = 0; i < lane.Length; i++) if (lane[i] < 0) lane[i] = 0;
            var names = laneNames.Select(l => Text(l, 26 * U, CardText, Bold, _width * 0.25, 2)).ToList();
            laneHeader = across ? names.Max(t => t.Width) + 40 * U : names.Max(t => t.Height) + 28 * U;
            var spans = names.Select(t => across ? t.Height + 40 * U : t.Width + 50 * U).ToList();
            laid = DiagramLayout.Layered(sizes, links, across, layerGap, 70 * U, lane, spans, nodes.Select(n => PortStyleOf(n.Kind)).ToList());
            (centres, width, height) = (laid.Centres, laid.Width, laid.Height);
            var bounds = laid.Lanes;
            // Room for the names before the first layer, and a margin after the last.
            double lead = laneHeader + 34 * U;
            centres = centres.Select(c => across ? (c.X + lead, c.Y) : (c.X, c.Y + lead)).ToList();
            if (across) width += lead + 34 * U; else height += lead + 34 * U;
            double w0 = width, h0 = height;
            lanes = laneNames.Select((name, k) => (name, across
                ? new Rect(0, bounds[k].From, w0, bounds[k].To - bounds[k].From)
                : new Rect(bounds[k].From, 0, bounds[k].To - bounds[k].From, h0))).ToList();
        }
        else if (zoned)
            (centres, width, height, zones) = DiagramLayout.Nested(sizes, links, nodes.Select(n => n.Zone).ToList(), across, layerGap, 70 * U,
                ZonePad * U, ZoneTab * U, p => ZoneTitleWidth(p, U));
        else
        {
            // Parts not joined by lines are packed to fill the room the diagram will have.
            double aspect = Math.Max(10, area.Width - 60 * U) / Math.Max(10, area.Height - 40 * U);
            laid = DiagramLayout.Layered(sizes, links, across, layerGap, 70 * U, null, null, nodes.Select(n => PortStyleOf(n.Kind)).ToList(), aspect);
            (centres, width, height) = (laid.Centres, laid.Width, laid.Height);
        }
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
        var origin = new Vector(centre.X - width / 2, centre.Y - height / 2);
        lanes = lanes.Select(l => (l.Name, Rect.Offset(l.Band, origin))).ToList();
        if (system is { } inLayout) system = Rect.Offset(inLayout, origin);
        zones = zones.Select(z => z with { X = z.X + origin.X, Y = z.Y + origin.Y }).ToList();
        // A provided interface is its ball: the lines meet the ball, and its name sits in the room kept beside it.
        for (int i = 0; i < nodes.Count; i++)
            if (nodes[i].Kind == NodeKind.Provided && boxes.TryGetValue(nodes[i].Id, out var reserved)) boxes[nodes[i].Id] = BallOf(reserved, U);
        // A fork or a join reaches across all its branches, so that each line meets it squarely.
        for (int i = 0; i < nodes.Count; i++)
        {
            if (nodes[i].Kind != NodeKind.Bar || !boxes.TryGetValue(nodes[i].Id, out var bar)) continue;
            var others = edges.Where(e => e.From != e.To && (e.From == nodes[i].Id || e.To == nodes[i].Id))
                .Select(e => e.From == nodes[i].Id ? e.To : e.From).Where(boxes.ContainsKey).Select(id => boxes[id]).ToList();
            if (others.Count < 2) continue;
            double mid = across ? bar.Y + bar.Height / 2 : bar.X + bar.Width / 2;
            double lo = Math.Min(mid - 85 * U, others.Min(o => across ? o.Y + o.Height / 2 : o.X + o.Width / 2) - 36 * U);
            double hi = Math.Max(mid + 85 * U, others.Max(o => across ? o.Y + o.Height / 2 : o.X + o.Width / 2) + 36 * U);
            // Never onto a box beside it in its layer.
            foreach (var (id, o) in boxes)
            {
                if (id == nodes[i].Id || (across ? o.X >= bar.Right || o.Right <= bar.X : o.Y >= bar.Bottom || o.Bottom <= bar.Y)) continue;
                double oLo = across ? o.Y : o.X, oHi = across ? o.Bottom : o.Right;
                if (oHi <= mid) lo = Math.Max(lo, oHi + 30 * U);
                else if (oLo >= mid) hi = Math.Min(hi, oLo - 30 * U);
            }
            boxes[nodes[i].Id] = across ? new Rect(bar.X, lo, bar.Width, Math.Max(12 * U, hi - lo)) : new Rect(lo, bar.Y, Math.Max(12 * U, hi - lo), bar.Height);
        }
        var list = nodes.Select(n => boxes[n.Id]).Select(r => new DiagramBox(r.X, r.Y, r.Width, r.Height)).ToList();
        // Crow's feet need a straight end to each line, so lines between tables leave their sides further out.
        bool tables = s.Diagram?.Type == DiagramType.Er;
        var router = new DiagramRouter(list, (tables ? 38 : 16) * U, 50 * U, 30 * U);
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
        // Laid out in layers with every box free: each line meets its boxes in a place of its own, in the order of the
        // other ends, and steps across between the layers on a track of its own (lines into one parent share a trunk).
        var channelled = new Dictionary<int, List<Point>>();
        if (!usecase)
        {
            var styles = nodes.Select(n => PortStyleOf(n.Kind)).ToList();
            var sharing = new Dictionary<string, int>(StringComparer.Ordinal);
            var lines = order.Select(k =>
            {
                var e = edges[k];
                int group = -1;
                if (e.Style is EdgeStyle.Inherits or EdgeStyle.Implements or EdgeStyle.Requires && !sharing.TryGetValue(e.Style + " " + e.To, out group))
                    sharing[e.Style + " " + e.To] = group = sharing.Count;
                return new ChannelLine(at[e.From], at[e.To], group);
            }).ToList();
            var all = list;
            IReadOnlyList<int> layerOf;
            Dictionary<(int Upper, int Lower), List<double>> passes;
            bool readFromBoxes = false;
            if (laid is not null && nodes.All(Diagrams.Free) && laid.LayerOf.Count == nodes.Count)
            {
                double shift = across ? origin.Y : origin.X;
                layerOf = laid.LayerOf;
                passes = laid.Passes.ToDictionary(p => p.Key, p => p.Value.Select(v => v + shift).ToList());
            }
            else
            {
                // In zones, or with boxes placed by hand: the layers read from where the boxes are, with the zones'
                // titles in the way too, so that no line runs over one.
                all = list.Concat(zones.Select(z => new DiagramBox(z.X, z.Y, Math.Min(z.W, ZoneTitleWidth(z.Path, U)), ZoneTab * U))).ToList();
                (var derived, passes) = ChannelRouter.Derive(all, lines, across, 18 * U);
                layerOf = derived;
                styles.AddRange(zones.Select(_ => PortStyle.Spread));
                readFromBoxes = true;
            }
            // Lines side by side 22 apart; arrowheads side by side far enough apart that two heads never touch.
            var channels = new ChannelRouter(all, layerOf, styles, across, 22 * U, (tables ? 38 : 30) * U, 40 * U);
            foreach (var (li, path) in channels.Route(lines, passes, readFromBoxes)) channelled[order[li]] = path.Select(p => new Point(p.X, p.Y)).ToList();
        }
        foreach (int k in order)
        {
            var fromNode = nodes[at[edges[k].From]];
            var toNode = nodes[at[edges[k].To]];
            var fromBox = boxes[edges[k].From];
            var toBox = boxes[edges[k].To];
            if (usecase)
            {
                // Use cases: straight lines, from shape to shape.
                var ca = new Point(fromBox.X + fromBox.Width / 2, fromBox.Y + fromBox.Height / 2);
                var cb = new Point(toBox.X + toBox.Width / 2, toBox.Y + toBox.Height / 2);
                routes[k] = new List<Point> { LeaveShape(fromBox, fromNode.Kind, cb), LeaveShape(toBox, toNode.Kind, ca) };
                continue;
            }
            if (channelled.TryGetValue(k, out var laidRoute))
            {
                // Lines meet a diamond or an oval at its edge, not at the box round it.
                if (laidRoute.Count >= 2)
                {
                    laidRoute[0] = MeetShape(laidRoute[0], laidRoute[1], fromBox, fromNode.Kind);
                    laidRoute[^1] = MeetShape(laidRoute[^1], laidRoute[^2], toBox, toNode.Kind);
                }
                routes[k] = laidRoute;
                continue;
            }
            // Along the layers: out of the side facing the next layer and into the side facing back, as people draw them.
            var a = list[at[edges[k].From]];
            var b = list[at[edges[k].To]];
            var (fromSide, toSide) = across
                ? (b.X > a.Right ? (1, 3) : b.Right < a.X ? (3, 1) : (-1, -1))
                : (b.Y > a.Bottom ? (2, 0) : b.Bottom < a.Y ? (0, 2) : (-1, -1));
            // To or from a fork or a join: a straight line square to the bar, when nothing is in the way.
            if ((fromNode.Kind == NodeKind.Bar) != (toNode.Kind == NodeKind.Bar) && Straight(fromBox, toBox, fromNode.Kind == NodeKind.Bar) is { } straight)
            {
                routes[k] = straight;
                continue;
            }
            // A decision's ways out leave by its corners, each on its own; so do the ways out of a fork.
            bool branches = fromNode.Kind is NodeKind.Decision or NodeKind.Bar;
            if (fromNode.Kind == NodeKind.Decision) fromSide = -1;
            // A small dot or ring takes its lines from any side, so that two never crowd into one point.
            if (fromNode.Kind is NodeKind.Start or NodeKind.End) fromSide = -1;
            if (toNode.Kind is NodeKind.Start or NodeKind.End) toSide = -1;
            // A parent's children join one trunk into it, and one box's arrows leave it by one trunk, as in a tree.
            // Components that require one interface join one trunk into its socket.
            var key = branches ? $"branch {k}" : edges[k].Style is EdgeStyle.Inherits or EdgeStyle.Implements or EdgeStyle.Requires ? "in " + edges[k].To : "out " + edges[k].From;
            if (!groups.TryGetValue(key, out int group)) groups[key] = group = groups.Count;
            var route = router.Route(at[edges[k].From], at[edges[k].To], fromSide, toSide, group).Select(p => new Point(p.X, p.Y)).ToList();
            if (toNode.Kind == NodeKind.Provided) route = IntoBall(route, fromBox, toBox);
            // Lines meet a diamond or an oval at its edge, not at the box round it.
            if (route.Count >= 2)
            {
                route[0] = MeetShape(route[0], route[1], fromBox, fromNode.Kind);
                route[^1] = MeetShape(route[^1], route[^2], toBox, toNode.Kind);
            }
            routes[k] = route;
        }
        // Each label on a part of its line that no other line shares, clear of the boxes and of the labels before it.
        var labels = new Dictionary<int, Point>();
        var placed = new List<Rect>();
        var solid = boxes.Values.Select(b => { b.Inflate(10 * U, 10 * U); return b; }).ToList();
        // Clear of the zones' titles too.
        solid.AddRange(zones.Select(z => new Rect(z.X, z.Y, Math.Min(z.W, ZoneTitleWidth(z.Path, U)), ZoneTab * U)));
        // And of every arrowhead and diamond: the last stretch of each line, and the first where a diamond starts it.
        foreach (var (k, route) in routes)
        {
            if (route.Count < 2) continue;
            Rect Stretch(Point end, Point toward, double length)
            {
                var d = toward - end;
                d.Normalize();
                var far = end + d * length;
                var r = new Rect(end, far);
                r.Inflate(16 * U, 16 * U);
                return r;
            }
            solid.Add(Stretch(route[^1], route[^2], 26 * U));
            if (edges[k].Style is EdgeStyle.Contains or EdgeStyle.Aggregates) solid.Add(Stretch(route[0], route[1], 36 * U));
        }
        bool Shared(int k, Point p) => routes.Any(o => o.Key != k && o.Value.Zip(o.Value.Skip(1)).Any(seg => OnSegment(p, seg.First, seg.Second)));
        // Whether a label there would lie over another line, or come closer to it than a little room.
        bool Covers(int k, Rect tag)
        {
            tag.Inflate(8 * U, 8 * U);
            return routes.Any(o => o.Key != k && o.Value.Zip(o.Value.Skip(1)).Any(seg => new Rect(seg.First, seg.Second).IntersectsWith(tag)));
        }
        // How far a tag is from the nearest other line (to choose the side with the most room).
        double Clearance(int k, Rect tag) => routes.Where(o => o.Key != k).SelectMany(o => o.Value.Zip(o.Value.Skip(1)))
            .Select(seg =>
            {
                var r = new Rect(seg.First, seg.Second);
                double dx = Math.Max(0, Math.Max(r.Left - tag.Right, tag.Left - r.Right)), dy = Math.Max(0, Math.Max(r.Top - tag.Bottom, tag.Top - r.Bottom));
                return Math.Sqrt(dx * dx + dy * dy);
            }).DefaultIfEmpty(double.MaxValue).Min();
        // Multiplicities first: beside their ends, on the side where no other line, box or multiplicity is.
        var ends = new Dictionary<(int Edge, bool AtTo), Point>();
        if (!tables)
            foreach (int k in order)
            {
                if (!routes.TryGetValue(k, out var path) || path.Count < 2) continue;
                foreach (bool atTo in new[] { false, true })
                {
                    if ((atTo ? edges[k].ToMultiplicity : edges[k].FromMultiplicity) is not { Length: > 0 } text) continue;
                    var m = Text(text, 19 * U, CardText, SemiBold, 200 * U, 1);
                    var end = atTo ? path[^1] : path[0];
                    var inward = atTo ? path[^2] - path[^1] : path[1] - path[0];
                    inward.Normalize();
                    Rect TagAt(Point c) => new(c.X - m.Width / 2 - 4 * U, c.Y - m.Height / 2 - 2 * U, m.Width + 8 * U, m.Height + 4 * U);
                    var best = new[] { 1.0, -1.0 }.Select(side => MultiplicityAt(end, inward, m, side, U))
                        .OrderBy(c => (Covers(k, TagAt(c)) ? 4 : 0) + (placed.Any(b => b.IntersectsWith(TagAt(c))) ? 2 : 0)
                            + (boxes.Values.Any(b => b.IntersectsWith(TagAt(c))) ? 1 : 0))
                        .ThenByDescending(c => Clearance(k, TagAt(c))).First();
                    ends[(k, atTo)] = best;
                    placed.Add(TagAt(best));
                }
            }
        foreach (int k in order)
        {
            var label = ShownLabel(edges[k], nodes[at[edges[k].From]].Kind);
            if (label is not { Length: > 0 } || !routes.TryGetValue(k, out var path) || path.Count < 2) continue;
            var t = Text(label, LabelSize(s) * U, CardText, SemiBold, _width * 0.25, 1);
            double w = t.Width + 16 * U, h = t.Height + 6 * U;
            // A guard of an activity edge goes near the tail of its line, by the decision it leaves (UML 2.5.1, 15.2.4).
            bool guard = flowType && nodes[at[edges[k].From]].Kind == NodeKind.Decision && label.StartsWith('[');
            var startAt = new double[path.Count];
            for (int i = 1; i < path.Count; i++) startAt[i] = startAt[i - 1] + (path[i] - path[i - 1]).Length;
            // On the line first; then beside it (to the side of an upright run, above or below a level one).
            var fractions = guard ? new[] { 0.1, 0.2, 0.3, 0.4, 0.5, 0.6, 0.7, 0.8, 0.9 } : new[] { 0.5, 0.35, 0.65, 0.2, 0.8 };
            var spots = Enumerable.Range(0, path.Count - 1)
                .SelectMany(i =>
                {
                    var run = path[i + 1] - path[i];
                    bool upright = Math.Abs(run.X) < Math.Abs(run.Y);
                    var aside = upright ? new Vector(w / 2 + 8 * U, 0) : new Vector(0, h / 2 + 6 * U);
                    // Nearer the ends too, so that labels on lines side by side can sit one above the other.
                    return fractions.SelectMany(f => new[] { (0, f), (1, f), (2, f) }).Select(o =>
                    {
                        var on = path[i] + run * o.f;
                        return (i, on, p: o.Item1 == 0 ? on : o.Item1 == 1 ? on + aside : on - aside, len: run.Length, beside: o.Item1,
                            along: startAt[i] + run.Length * o.f);
                    });
                })
                .OrderBy(x => Shared(k, x.on) ? 1 : 0).ThenBy(x => Covers(k, Tag(x.p)) ? 1 : 0)
                .ThenBy(x => guard ? x.along : 0).ThenBy(x => x.beside > 0 ? 1 : 0)
                .ThenByDescending(x => x.len).ToList();
            Rect Tag(Point p) => new(p.X - w / 2, p.Y - h / 2, w, h);
            var spot = spots.FirstOrDefault(x => !solid.Any(b => b.IntersectsWith(Tag(x.p))) && !placed.Any(b => b.IntersectsWith(Tag(x.p))));
            // Nowhere free: where it covers the least.
            double Covered(Point p)
            {
                var tag = Tag(p);
                return solid.Concat(placed).Select(b => Rect.Intersect(b, tag)).Where(x => !x.IsEmpty).Sum(x => x.Width * x.Height);
            }
            var chosen = spot.len > 0 ? spot.p : spots.MinBy(x => Covered(x.p)).p;
            labels[k] = chosen;
            placed.Add(Tag(chosen));
        }
        // Lines into a provided interface's ball meet the middle of its side, so that the stalk and the sockets line up:
        // straight from the box when it is level with the ball and nothing is in the way, or else with the last run moved.
        List<Point> IntoBall(List<Point> route, Rect from, Rect ball)
        {
            if (route.Count < 2) return route;
            var c = new Point(ball.X + ball.Width / 2, ball.Y + ball.Height / 2);
            var last = route[^1];
            var prev = route[^2];
            bool upright = Math.Abs(last.X - prev.X) < Math.Abs(last.Y - prev.Y);
            bool leavesUpright = Math.Abs(route[1].X - route[0].X) < Math.Abs(route[1].Y - route[0].Y);
            if (upright == leavesUpright && (upright ? c.X > from.X + 10 * U && c.X < from.Right - 10 * U : c.Y > from.Y + 10 * U && c.Y < from.Bottom - 10 * U))
            {
                var direct = upright
                    ? new List<Point> { new(c.X, route[0].Y), new(c.X, last.Y) }
                    : new List<Point> { new(route[0].X, c.Y), new(last.X, c.Y) };
                var span = new Rect(direct[0], direct[1]);
                span.Inflate(1, 1);
                if (!boxes.Values.Any(b => b != from && b != ball && b.IntersectsWith(span))) return direct;
            }
            var moved = new List<Point>(route);
            if (moved.Count == 2)
            {
                // A straight line beside the middle: a short step across, half way along.
                var mid = route[0] + (last - route[0]) / 2;
                moved = upright
                    ? new List<Point> { route[0], new(route[0].X, mid.Y), new(c.X, mid.Y), new(c.X, last.Y) }
                    : new List<Point> { route[0], new(mid.X, route[0].Y), new(mid.X, c.Y), new(last.X, c.Y) };
                return moved;
            }
            moved[^1] = upright ? new Point(c.X, last.Y) : new Point(last.X, c.Y);
            moved[^2] = upright ? new Point(c.X, prev.Y) : new Point(prev.X, c.Y);
            return moved;
        }
        // A straight line between a bar and a box level with part of it, if it passes no other box.
        List<Point>? Straight(Rect from, Rect to, bool fromBar)
        {
            var bar = fromBar ? from : to;
            var other = fromBar ? to : from;
            List<Point> line;
            if (across)
            {
                double y = other.Y + other.Height / 2;
                if (y < bar.Y + 4 * U || y > bar.Bottom - 4 * U) return null;
                bool barFirst = bar.Right <= other.X;
                var onBar = new Point(barFirst ? bar.Right : bar.X, y);
                var onOther = new Point(barFirst ? other.X : other.Right, y);
                line = fromBar ? new List<Point> { onBar, onOther } : new List<Point> { onOther, onBar };
            }
            else
            {
                double x = other.X + other.Width / 2;
                if (x < bar.X + 4 * U || x > bar.Right - 4 * U) return null;
                bool barFirst = bar.Bottom <= other.Y;
                var onBar = new Point(x, barFirst ? bar.Bottom : bar.Y);
                var onOther = new Point(x, barFirst ? other.Y : other.Bottom);
                line = fromBar ? new List<Point> { onBar, onOther } : new List<Point> { onOther, onBar };
            }
            var span = new Rect(line[0], line[1]);
            span.Inflate(1, 1);
            return boxes.Values.Any(b => b != from && b != to && b.IntersectsWith(span)) ? null : line;
        }
        // Up and left: the whole drawing seen in a mirror across the middle of the layers, the words still upright.
        if (s.Diagram?.Mirrored == true && !usecase && lanes.Count == 0 && zones.Count == 0)
        {
            var all = boxes.Values.Where(b => !b.IsEmpty).ToList();
            if (all.Count > 0)
            {
                double mid = across ? (all.Min(b => b.X) + all.Max(b => b.Right)) / 2 : (all.Min(b => b.Y) + all.Max(b => b.Bottom)) / 2;
                Point Flip(Point p) => across ? new Point(2 * mid - p.X, p.Y) : new Point(p.X, 2 * mid - p.Y);
                Rect FlipBox(Rect b) => across ? new Rect(2 * mid - b.Right, b.Y, b.Width, b.Height) : new Rect(b.X, 2 * mid - b.Bottom, b.Width, b.Height);
                foreach (var id in boxes.Keys.ToList()) boxes[id] = FlipBox(boxes[id]);
                foreach (var k in routes.Keys.ToList()) routes[k] = routes[k].Select(Flip).ToList();
                foreach (var k in labels.Keys.ToList()) labels[k] = Flip(labels[k]);
                foreach (var k in ends.Keys.ToList()) ends[k] = Flip(ends[k]);
            }
        }
        return _diagramPlacing[index] = new DiagramPlacing(boxes, routes, labels, scale, centre)
        {
            Ends = ends, Lanes = lanes, LaneHeader = laneHeader, System = system, SystemTitle = systemTitle, Zones = zones,
        };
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
        if (_tips is not null)
        {
            // For a hand: so much of the outline, and where the hand is.
            dc.DrawGeometry(null, new Pen(brush, thickness), Trimmed(shape, 0, progress));
            flat.GetPointAtFractionLength(progress, out var here, out _);
            _tips.Add(here);
            return;
        }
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
