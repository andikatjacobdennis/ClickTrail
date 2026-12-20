namespace ClickTrail.Core.Video;

/// <summary>
/// What a diagram frame shows, part by part, where it is on the frame: each box with its outline, each line with the two
/// boxes it joins, each mark at a line's end (and which end it is at), and each piece of text with what it belongs to.
/// Kept by the renderer as it draws, so that checks can compare the drawing with the model it was drawn from.
/// </summary>
public sealed class DiagramRecord
{
    public List<RecordedShape> Shapes { get; } = new();
    public List<RecordedLine> Lines { get; } = new();
    public List<RecordedMarker> Markers { get; } = new();
    public List<RecordedLabel> Labels { get; } = new();

    /// <summary>The same record with every point moved by <paramref name="map"/> (from the diagram's own space to the frame).</summary>
    public DiagramRecord Mapped(Func<(double X, double Y), (double X, double Y)> map)
    {
        var r = new DiagramRecord();
        (double X, double Y, double W, double H) Box(double x, double y, double w, double h)
        {
            var a = map((x, y));
            var b = map((x + w, y + h));
            return (Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(b.X - a.X), Math.Abs(b.Y - a.Y));
        }
        foreach (var s in Shapes)
        {
            var (x, y, w, h) = Box(s.X, s.Y, s.W, s.H);
            r.Shapes.Add(s with { X = x, Y = y, W = w, H = h });
        }
        foreach (var l in Lines) r.Lines.Add(l with { Points = l.Points.Select(map).ToList() });
        foreach (var m in Markers)
        {
            var tip = map(m.Tip);
            var ahead = map((m.Tip.X + m.Toward.X, m.Tip.Y + m.Toward.Y));
            double dx = ahead.X - tip.X, dy = ahead.Y - tip.Y, len = Math.Max(1e-9, Math.Sqrt(dx * dx + dy * dy));
            var back = map((m.Tip.X - m.Toward.X * m.Length, m.Tip.Y - m.Toward.Y * m.Length));
            double length = Math.Sqrt((back.X - tip.X) * (back.X - tip.X) + (back.Y - tip.Y) * (back.Y - tip.Y));
            r.Markers.Add(m with { Tip = tip, Toward = (dx / len, dy / len), Length = length, Width = m.Width * length / Math.Max(1e-9, m.Length) });
        }
        foreach (var t in Labels)
        {
            var (x, y, w, h) = Box(t.X, t.Y, t.W, t.H);
            r.Labels.Add(t with { X = x, Y = y, W = w, H = h });
        }
        return r;
    }
}

/// <summary>The outline a box is drawn with.</summary>
public enum ShapeOutline { Rectangle, Rounded, Note, Folder, Diamond, Dot, BullsEye, Bar, Ellipse, Figure, Ball, Table, Component }

/// <summary>A box as drawn: its id, kind and outline, its name, and whether the name is underlined or in italics.</summary>
public sealed record RecordedShape(string Id, NodeKind Kind, ShapeOutline Outline, string Title, double X, double Y, double W, double H)
{
    public bool Underlined { get; init; }
    public bool Italic { get; init; }
    /// <summary>The keyword shown above the name («interface», say), if any.</summary>
    public string? Keyword { get; init; }
    /// <summary>How many compartments are drawn under the name.</summary>
    public int Compartments { get; init; }
}

/// <summary>
/// A line as drawn, from the outline of <see cref="From"/> to the outline of <see cref="To"/> (the model's ends, whatever
/// way the layout ran it), with its pattern.
/// </summary>
public sealed record RecordedLine(int Edge, string From, string To, EdgeStyle Style, bool Dashed, IReadOnlyList<(double X, double Y)> Points);

/// <summary>The marks drawn at the end of a line.</summary>
public enum MarkerKind { OpenArrow, HollowTriangle, FilledTriangle, HollowDiamond, FilledDiamond, Socket, Cross }

/// <summary>
/// A mark at one end of a line: its kind, the box it touches (<see cref="Owner"/>), whether that is the line's target
/// end, where its point is, the way it points (a unit vector, towards the box), and its size.
/// </summary>
public sealed record RecordedMarker(int Edge, MarkerKind Kind, string Owner, bool AtTarget, (double X, double Y) Tip, (double X, double Y) Toward,
    double Length, double Width);

/// <summary>What a piece of text on a diagram is.</summary>
public enum LabelRole { Title, Name, Guard, Keyword, Multiplicity, Role, Member }

/// <summary>
/// A piece of text as drawn: what it says, its role, and what it belongs to: a box (<see cref="Owner"/>) or a line
/// (<see cref="Edge"/>, and for a multiplicity or a role name, which end).
/// </summary>
public sealed record RecordedLabel(string Text, LabelRole Role, string? Owner, int Edge, bool? AtTarget, double X, double Y, double W, double H);
