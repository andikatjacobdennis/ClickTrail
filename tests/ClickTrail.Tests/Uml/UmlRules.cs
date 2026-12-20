using ClickTrail.Core.Video;

namespace ClickTrail.Tests.Uml;

/// <summary>
/// Checks a drawn diagram against the model it was drawn from and the UML 2.5.1 notation rules (the clause numbers
/// below are listed, with how far each is checked, in docs/uml/matrix.md). Each problem starts with a code naming the
/// rule it breaks, so that a test can tell why a drawing fails:
/// <list type="bullet">
/// <item>line-missing, line-end: every relationship is drawn, from the outline of its first box to the outline of its second;</item>
/// <item>line-dash: dashed for realization, dependency, «create» and a note's link (clauses 7.2.4, 7.7.4, 10.4.4), solid otherwise;</item>
/// <item>marker-kind, marker-end, marker-count: the right mark at the right end (generalization and realization: a hollow
/// triangle at the general end, 9.2.4, 10.4.4; composite and shared aggregation: a filled or hollow diamond at the whole,
/// 11.5.4; a dependency or a navigable end: an open arrowhead, 7.7.4, 11.5.4), and no other marks;</item>
/// <item>marker-touch: the mark's point touches its box and points into it;</item>
/// <item>multiplicity-end: a multiplicity lies nearer its own end of the line than the other end (11.5.4);</item>
/// <item>guard-branch: a guard lies nearest its own branch (15.2.4);</item>
/// <item>guard-tail: in an activity, a guard lies near the tail of its line, in the half by the decision (15.2.4);</item>
/// <item>label-overlap, label-on-box, label-on-line: words never lie over each other, over a box, or (multiplicities) over a line;</item>
/// <item>line-through-box: no line passes through a box that is not one of its ends;</item>
/// <item>line-along: no two lines run along each other the opposite ways, or at all unless they share a box at the same
/// end (a trunk into or out of one box is drawn once for all its lines);</item>
/// <item>line-step: no line steps aside by less than <see cref="MinStep"/> and goes on the same way, which reads as a slip
/// of the pen, not a planned bend.</item>
/// </list>
/// </summary>
internal static class UmlRules
{
    /// <summary>How far (in frame pixels) a point may be from where the rule puts it.</summary>
    public const double Slack = 4;

    /// <summary>The smallest step aside a line may take between two runs the same way, in frame pixels.</summary>
    public const double MinStep = 8;

    public static List<string> Check(DrawnDiagram d) => Check(d.Nodes, d.Edges, d.Record, d.Type == DiagramType.Flow);

    public static List<string> Check(IReadOnlyList<DiagramNode> nodes, IReadOnlyList<DiagramEdge> edges, DiagramRecord r, bool activity = false)
    {
        var problems = new List<string>();
        var kindOf = nodes.GroupBy(n => n.Id).ToDictionary(g => g.Key, g => g.First().Kind);
        var shapes = r.Shapes.GroupBy(s => s.Id).ToDictionary(g => g.Key, g => g.First());
        for (int k = 0; k < edges.Count; k++)
        {
            var e = edges[k];
            if (e.From == e.To || !shapes.TryGetValue(e.From, out var from) || !shapes.TryGetValue(e.To, out var to)) continue;
            var line = r.Lines.FirstOrDefault(l => l.Edge == k);
            if (line is null) { problems.Add($"line-missing: {e.From} {e.Style} {e.To} is not drawn"); continue; }
            if (line.From != e.From || line.To != e.To) problems.Add($"line-end: line {k} joins {line.From} to {line.To}, not {e.From} to {e.To}");
            if (OffOutline(from, line.Points[0]) > Slack) problems.Add($"line-end: line {k} starts {OffOutline(from, line.Points[0]):0.0} off {e.From}'s outline");
            if (OffOutline(to, line.Points[^1]) > Slack) problems.Add($"line-end: line {k} ends {OffOutline(to, line.Points[^1]):0.0} off {e.To}'s outline");

            bool note = kindOf.GetValueOrDefault(e.From) == NodeKind.Note || kindOf.GetValueOrDefault(e.To) == NodeKind.Note;
            bool dashed = note || e.Style is EdgeStyle.Implements or EdgeStyle.Depends or EdgeStyle.Creates or EdgeStyle.Calls;
            if (line.Dashed != dashed) problems.Add($"line-dash: {e.From} {e.Style} {e.To} is drawn {(line.Dashed ? "dashed" : "solid")}");

            // The marks this relationship has, by the end they belong to.
            var wanted = new List<(MarkerKind Kind, bool AtTarget)>();
            if (!note)
                switch (e.Style)
                {
                    case EdgeStyle.Inherits or EdgeStyle.Implements: wanted.Add((MarkerKind.HollowTriangle, true)); break;
                    case EdgeStyle.Contains: wanted.Add((MarkerKind.FilledDiamond, false)); break;
                    case EdgeStyle.Aggregates: wanted.Add((MarkerKind.HollowDiamond, false)); break;
                    case EdgeStyle.Uses or EdgeStyle.Depends or EdgeStyle.Creates or EdgeStyle.Calls: wanted.Add((MarkerKind.OpenArrow, true)); break;
                    case EdgeStyle.Requires: wanted.Add((MarkerKind.Socket, true)); break;
                }
            var marks = r.Markers.Where(m => m.Edge == k).ToList();
            if (marks.Count != wanted.Count) problems.Add($"marker-count: {e.From} {e.Style} {e.To} has {marks.Count} marks, not {wanted.Count}");
            foreach (var (kind, atTarget) in wanted)
            {
                var m = marks.FirstOrDefault(x => x.Kind == kind);
                if (m is null) { problems.Add($"marker-kind: {e.From} {e.Style} {e.To} has no {kind}"); continue; }
                string owner = atTarget ? e.To : e.From;
                var end = atTarget ? line.Points[^1] : line.Points[0];
                if (m.Owner != owner || m.AtTarget != atTarget || Distance(m.Tip, end) > Slack)
                    problems.Add($"marker-end: the {kind} of {e.From} {e.Style} {e.To} is at {m.Owner}, not {owner}");
                else
                {
                    var box = shapes[owner];
                    var inside = (m.Tip.X + m.Toward.X * 3, m.Tip.Y + m.Toward.Y * 3);
                    if (OffOutline(box, m.Tip) > Slack || !Within(box, inside, 1))
                        problems.Add($"marker-touch: the {kind} of {e.From} {e.Style} {e.To} does not touch {owner} pointing into it");
                }
            }
        }

        // Multiplicities beside their own ends; guards beside their own branches.
        foreach (var label in r.Labels)
        {
            var line = r.Lines.FirstOrDefault(l => l.Edge == label.Edge);
            if (line is null) continue;
            var centre = (label.X + label.W / 2, label.Y + label.H / 2);
            if (label.Role == LabelRole.Multiplicity && label.AtTarget is bool atTarget)
            {
                double own = Distance(centre, atTarget ? line.Points[^1] : line.Points[0]), other = Distance(centre, atTarget ? line.Points[0] : line.Points[^1]);
                if (own >= other) problems.Add($"multiplicity-end: \"{label.Text}\" of line {label.Edge} is nearer the other end");
                foreach (var l in r.Lines)
                    if (Segments(l).Any(s => Crosses(label, s, 1))) problems.Add($"label-on-line: multiplicity \"{label.Text}\" lies over line {l.Edge}");
            }
            if (label.Role == LabelRole.Guard)
            {
                double mine = Segments(line).Min(s => Gap(label, s));
                var nearer = r.Lines.Where(l => l.Edge != label.Edge && Segments(l).Min(s => Gap(label, s)) < mine - 1).Select(l => l.Edge).ToList();
                if (nearer.Count > 0 || mine > 30) problems.Add($"guard-branch: \"{label.Text}\" of line {label.Edge} is nearer line {string.Join(", ", nearer)}");
                else if (activity && Along(line, centre) > 0.5) problems.Add($"guard-tail: \"{label.Text}\" of line {label.Edge} is {Along(line, centre):P0} of the way along, not near its tail");
            }
        }
        for (int i = 0; i < r.Labels.Count; i++)
        {
            for (int j = i + 1; j < r.Labels.Count; j++)
                if (Overlap(r.Labels[i], r.Labels[j], 1)) problems.Add($"label-overlap: \"{r.Labels[i].Text}\" and \"{r.Labels[j].Text}\"");
            foreach (var s in r.Shapes)
                if (Overlap(r.Labels[i], s.X, s.Y, s.W, s.H, 1)) problems.Add($"label-on-box: \"{r.Labels[i].Text}\" lies over {s.Id}");
        }
        foreach (var l in r.Lines)
            foreach (var s in r.Shapes)
            {
                if (s.Id == l.From || s.Id == l.To) continue;
                if (Segments(l).Any(seg => Through(s, seg))) problems.Add($"line-through-box: line {l.Edge} ({l.From} to {l.To}) passes through {s.Id}");
            }
        var simple = r.Lines.Select(l => UmlQuality.Simplified(l.Points)).ToList();
        for (int i = 0; i < r.Lines.Count; i++)
            for (int j = i + 1; j < r.Lines.Count; j++)
            {
                var (a, b) = (r.Lines[i], r.Lines[j]);
                bool trunk = a.From == b.From || a.To == b.To;
                var along = simple[i].Zip(simple[i].Skip(1))
                    .SelectMany(s => simple[j].Zip(simple[j].Skip(1)).Select(t => Shared(s, t)))
                    .Where(x => x.Length > Slack).ToList();
                if (along.Any(x => !x.SameWay)) problems.Add($"line-along: lines {a.Edge} ({a.From} to {a.To}) and {b.Edge} ({b.From} to {b.To}) run along each other the opposite ways");
                else if (along.Count > 0 && !trunk) problems.Add($"line-along: lines {a.Edge} ({a.From} to {a.To}) and {b.Edge} ({b.From} to {b.To}) run on top of each other");
            }
        for (int i = 0; i < r.Lines.Count; i++)
        {
            var p = simple[i];
            for (int k = 1; k + 2 < p.Count; k++)
            {
                (double X, double Y) before = (p[k].X - p[k - 1].X, p[k].Y - p[k - 1].Y), after = (p[k + 2].X - p[k + 1].X, p[k + 2].Y - p[k + 1].Y);
                double step = Distance(p[k], p[k + 1]), turn = before.X * after.Y - before.Y * after.X;
                bool onward = before.X * after.X + before.Y * after.Y > 0 && Math.Abs(turn) <= 1e-3 * Distance(default, before) * Distance(default, after);
                if (onward && step < MinStep) problems.Add($"line-step: line {r.Lines[i].Edge} ({r.Lines[i].From} to {r.Lines[i].To}) steps aside {step:0.0} and goes on");
            }
        }
        return problems;
    }

    /// <summary>How long a stretch two straight pieces share when they lie on one line across or down the frame, and whether they go the same way along it.</summary>
    private static (double Length, bool SameWay) Shared(((double X, double Y) A, (double X, double Y) B) s, ((double X, double Y) A, (double X, double Y) B) t)
    {
        bool down = Math.Abs(s.A.X - s.B.X) < 0.5 && Math.Abs(t.A.X - t.B.X) < 0.5 && Math.Abs(s.A.X - t.A.X) < 1;
        bool across = Math.Abs(s.A.Y - s.B.Y) < 0.5 && Math.Abs(t.A.Y - t.B.Y) < 0.5 && Math.Abs(s.A.Y - t.A.Y) < 1;
        if (!down && !across) return (0, true);
        double s0 = down ? s.A.Y : s.A.X, s1 = down ? s.B.Y : s.B.X, t0 = down ? t.A.Y : t.A.X, t1 = down ? t.B.Y : t.B.X;
        double length = Math.Min(Math.Max(s0, s1), Math.Max(t0, t1)) - Math.Max(Math.Min(s0, s1), Math.Min(t0, t1));
        return (length, Math.Sign(s1 - s0) == Math.Sign(t1 - t0));
    }

    // ------------------------------------------------------------------ geometry

    /// <summary>How far along a line (0 at its tail, 1 at its head) the point of the line nearest <paramref name="p"/> is.</summary>
    public static double Along(RecordedLine l, (double X, double Y) p)
    {
        double total = 0, best = double.MaxValue, at = 0;
        foreach (var (a, b) in Segments(l))
        {
            double dx = b.X - a.X, dy = b.Y - a.Y, len = Math.Sqrt(dx * dx + dy * dy);
            double t = len < 1e-9 ? 0 : Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / (len * len), 0, 1);
            double gap = Distance(p, (a.X + dx * t, a.Y + dy * t));
            if (gap < best) { best = gap; at = total + len * t; }
            total += len;
        }
        return total < 1e-9 ? 0 : at / total;
    }

    public static double Distance((double X, double Y) a, (double X, double Y) b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    /// <summary>How far a point is from a shape's outline: its box edges, or the diamond, oval or circle drawn in it.</summary>
    public static double OffOutline(RecordedShape s, (double X, double Y) p)
    {
        double cx = s.X + s.W / 2, cy = s.Y + s.H / 2, a = s.W / 2, b = s.H / 2, dx = p.X - cx, dy = p.Y - cy;
        switch (s.Outline)
        {
            case ShapeOutline.Diamond:
                return Math.Abs(Math.Abs(dx) / a + Math.Abs(dy) / b - 1) * Math.Min(a, b);
            case ShapeOutline.Ellipse or ShapeOutline.Dot or ShapeOutline.BullsEye or ShapeOutline.Ball:
                return Math.Abs(Math.Sqrt(dx * dx / (a * a) + dy * dy / (b * b)) - 1) * Math.Min(a, b);
            default:
                double ox = Math.Max(0, Math.Abs(dx) - a), oy = Math.Max(0, Math.Abs(dy) - b);
                if (ox > 0 || oy > 0) return Math.Sqrt(ox * ox + oy * oy);
                return Math.Min(a - Math.Abs(dx), b - Math.Abs(dy));
        }
    }

    private static bool Within(RecordedShape s, (double X, double Y) p, double slack) =>
        p.X >= s.X - slack && p.X <= s.X + s.W + slack && p.Y >= s.Y - slack && p.Y <= s.Y + s.H + slack;

    private static IEnumerable<((double X, double Y) A, (double X, double Y) B)> Segments(RecordedLine l) => l.Points.Zip(l.Points.Skip(1));

    /// <summary>Whether a straight piece of line passes through the inside of a box (not just along or up to its edge).</summary>
    private static bool Through(RecordedShape s, ((double X, double Y) A, (double X, double Y) B) seg)
    {
        double x0 = s.X + 2, y0 = s.Y + 2, x1 = s.X + s.W - 2, y1 = s.Y + s.H - 2;
        if (x1 <= x0 || y1 <= y0) return false;
        return ClipsBox(seg.A, seg.B, x0, y0, x1, y1);
    }

    private static bool Crosses(RecordedLabel t, ((double X, double Y) A, (double X, double Y) B) seg, double shrink) =>
        ClipsBox(seg.A, seg.B, t.X + shrink, t.Y + shrink, t.X + t.W - shrink, t.Y + t.H - shrink);

    /// <summary>Whether the segment from a to b meets the open box (x0, y0)–(x1, y1) (clipping, after Liang and Barsky).</summary>
    private static bool ClipsBox((double X, double Y) a, (double X, double Y) b, double x0, double y0, double x1, double y1)
    {
        double t0 = 0, t1 = 1, dx = b.X - a.X, dy = b.Y - a.Y;
        foreach (var (p, q) in new[] { (-dx, a.X - x0), (dx, x1 - a.X), (-dy, a.Y - y0), (dy, y1 - a.Y) })
        {
            if (Math.Abs(p) < 1e-12) { if (q <= 0) return false; continue; }
            double t = q / p;
            if (p < 0) t0 = Math.Max(t0, t);
            else t1 = Math.Min(t1, t);
            if (t0 >= t1) return false;
        }
        return true;
    }

    /// <summary>The gap between a label's box and a straight piece of line (0 when they touch).</summary>
    private static double Gap(RecordedLabel t, ((double X, double Y) A, (double X, double Y) B) seg)
    {
        double sx0 = Math.Min(seg.A.X, seg.B.X), sx1 = Math.Max(seg.A.X, seg.B.X), sy0 = Math.Min(seg.A.Y, seg.B.Y), sy1 = Math.Max(seg.A.Y, seg.B.Y);
        double gx = Math.Max(0, Math.Max(sx0 - (t.X + t.W), t.X - sx1)), gy = Math.Max(0, Math.Max(sy0 - (t.Y + t.H), t.Y - sy1));
        return Math.Sqrt(gx * gx + gy * gy);
    }

    private static bool Overlap(RecordedLabel a, RecordedLabel b, double shrink) => Overlap(a, b.X, b.Y, b.W, b.H, shrink);

    private static bool Overlap(RecordedLabel a, double x, double y, double w, double h, double shrink) =>
        a.X + shrink < x + w - shrink && x + shrink < a.X + a.W - shrink && a.Y + shrink < y + h - shrink && y + shrink < a.Y + a.H - shrink;
}
