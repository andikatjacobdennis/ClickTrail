namespace ClickTrail.Core.Video;

/// <summary>
/// How each relationship and each kind of box is drawn, as UML 2.5.1 gives it, in one place for everything that draws
/// diagrams: the line's pattern, the mark at its end and which end that is, the keyword shown, the outline of a box, and
/// the clause each comes from. docs/uml/notation.md is the same table in words, with the project's own styling.
/// The tests do not read this table: they check drawings against their own reading of the standard, so that a mistake
/// here cannot pass its own test.
/// </summary>
public static class UmlNotation
{
    /// <summary>
    /// A relationship's notation: dashed or solid, the mark drawn (none for a plain line) and whether it is at the
    /// target end (the second box named) or the source, the keyword shown when the line has no words of its own, and the
    /// clause of UML 2.5.1 that prescribes it.
    /// </summary>
    public sealed record Line(EdgeStyle Style, string Meaning, bool Dashed, MarkerKind? Mark, bool MarkAtTarget, string? Keyword, string Clause);

    /// <summary>A kind of box: its outline, the keyword above its name (if any), how its name is set, and the clause.</summary>
    public sealed record Shape(NodeKind Kind, string Meaning, ShapeOutline Outline, string? Keyword, bool Italic, bool Underlined, string Clause);

    public static IReadOnlyList<Line> Lines { get; } = new Line[]
    {
        new(EdgeStyle.Uses, "association, navigable at the target", false, MarkerKind.OpenArrow, true, null, "11.5.4"),
        new(EdgeStyle.Line, "association with no navigability shown, or a link", false, null, true, null, "11.5.4, 9.8.4"),
        new(EdgeStyle.Inherits, "generalization", false, MarkerKind.HollowTriangle, true, null, "9.2.4"),
        new(EdgeStyle.Implements, "realization (interface realization)", true, MarkerKind.HollowTriangle, true, null, "7.7.4, 10.4.4"),
        new(EdgeStyle.Depends, "dependency (client to supplier)", true, MarkerKind.OpenArrow, true, null, "7.7.4"),
        new(EdgeStyle.Creates, "usage dependency «create»", true, MarkerKind.OpenArrow, true, "«create»", "7.7.4"),
        new(EdgeStyle.Calls, "usage dependency (a call)", true, MarkerKind.OpenArrow, true, null, "7.7.4"),
        new(EdgeStyle.Contains, "composite aggregation (the whole is the source)", false, MarkerKind.FilledDiamond, false, null, "11.5.4"),
        new(EdgeStyle.Aggregates, "shared aggregation (the whole is the source)", false, MarkerKind.HollowDiamond, false, null, "11.5.4"),
        new(EdgeStyle.Requires, "usage of a required interface (socket)", false, MarkerKind.Socket, true, null, "10.4.4"),
    };

    public static IReadOnlyList<Shape> Shapes { get; } = new Shape[]
    {
        new(NodeKind.Class, "class", ShapeOutline.Rectangle, null, false, false, "9.2.4, 11.4.4"),
        new(NodeKind.Abstract, "abstract class (name in italics)", ShapeOutline.Rectangle, null, true, false, "9.2.4"),
        new(NodeKind.Interface, "interface", ShapeOutline.Rectangle, "«interface»", false, false, "10.4.4"),
        new(NodeKind.Object, "instance specification (name : Classifier, underlined)", ShapeOutline.Rectangle, null, false, true, "9.8.4"),
        new(NodeKind.Note, "comment (note symbol, corner bent)", ShapeOutline.Note, null, false, false, "7.2.4"),
        new(NodeKind.Package, "package (folder with a tab)", ShapeOutline.Folder, null, false, false, "12.2.4"),
        new(NodeKind.Component, "component (the component icon in its corner, so the keyword may be hidden)", ShapeOutline.Component, null, false, false, "11.6.4"),
        new(NodeKind.Provided, "provided interface (ball)", ShapeOutline.Ball, null, false, false, "10.4.4"),
        new(NodeKind.State, "state (rounded rectangle)", ShapeOutline.Rounded, null, false, false, "14.2.4"),
        new(NodeKind.Box, "action (rounded rectangle), or a plain box outside UML", ShapeOutline.Rounded, null, false, false, "16.2.4"),
        new(NodeKind.Start, "initial node or initial pseudostate (filled circle)", ShapeOutline.Dot, null, false, false, "15.3.4, 14.2.4"),
        new(NodeKind.End, "activity final or final state (circle in a circle)", ShapeOutline.BullsEye, null, false, false, "15.3.4, 14.2.4"),
        new(NodeKind.Decision, "decision or merge node (diamond)", ShapeOutline.Diamond, null, false, false, "15.3.4"),
        new(NodeKind.Bar, "fork or join node (bar)", ShapeOutline.Bar, null, false, false, "15.3.4"),
        new(NodeKind.UseCase, "use case (ellipse)", ShapeOutline.Ellipse, null, false, false, "18.1.4"),
        new(NodeKind.Actor, "actor (stick figure)", ShapeOutline.Figure, null, false, false, "18.1.4"),
        new(NodeKind.Table, "database table (not UML)", ShapeOutline.Table, null, false, false, "-"),
    };

    private static readonly Dictionary<EdgeStyle, Line> ByStyle = Lines.ToDictionary(l => l.Style);
    private static readonly Dictionary<NodeKind, Shape> ByKind = Shapes.ToDictionary(s => s.Kind);

    /// <summary>The notation of a relationship. A line to or from a note is dashed with no mark, whatever its style (7.2.4).</summary>
    public static Line For(EdgeStyle style, bool toNote = false) =>
        toNote ? new Line(style, "comment's link to the element it annotates", true, null, true, null, "7.2.4") : ByStyle[style];

    /// <summary>The notation of a kind of box.</summary>
    public static Shape For(NodeKind kind) => ByKind[kind];
}
