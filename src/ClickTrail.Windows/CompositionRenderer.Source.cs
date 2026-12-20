using System.Windows;
using System.Windows.Media;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>
/// A scene's source: one line of small print at the bottom left ("Source: National survey of homes, 2024"). Drawn
/// content (code, diagrams, charts and the like) keeps a band free for it underneath; over a screenshot, a picture or a
/// backdrop it sits on a dark pill so it reads on anything.
/// </summary>
public sealed partial class CompositionRenderer
{
    /// <summary>Scenes whose drawn content makes room under it for the source line.</summary>
    private static bool KeepsSourceRoom(Scene s) => s.Kind is SceneKind.Code or SceneKind.Diagram or SceneKind.Terminal or SceneKind.Memory
        or SceneKind.Math or SceneKind.Chart or SceneKind.Structure or SceneKind.Plot or SceneKind.Layers or SceneKind.Flow;

    private double SourceRoom(Scene s) => s.Source is { Length: > 0 } && KeepsSourceRoom(s) ? 44 * U : 0;

    /// <summary>The room for a scene's content: the whole content area, less the band its source line needs.</summary>
    private Rect ContentAreaFor(Scene s)
    {
        var area = ContentArea();
        double room = SourceRoom(s);
        if (room > 0) area.Height = Math.Max(area.Height * 0.6, area.Height - room);
        return area;
    }

    /// <summary>The words shown: "Source: " and the source, without a "Source:" the author already wrote.</summary>
    internal static string SourceWords(string source)
    {
        var text = source.Trim();
        if (text.StartsWith("source:", StringComparison.OrdinalIgnoreCase)) text = text[7..].Trim();
        return "Source: " + text;
    }

    private void DrawSource(DrawingContext dc, int index, Scene s, string source, double seen)
    {
        double length = _timeline.Lengths[index];
        double a = _poster ? 1 : Math.Clamp((seen - 0.2) / 0.4, 0, 1) * Math.Clamp((length - seen) / 0.3, 0, 1);
        if (a <= 0) return;
        var whole = ContentArea();
        bool onPicture = s.Kind is SceneKind.Step or SceneKind.Image or SceneKind.Stage or SceneKind.Game;
        var back = ColourOf(C.Canvas.Background, Color.FromRgb(0x1E, 0x29, 0x3B));
        var textColour = CardText is SolidColorBrush b ? b.Color : Colors.White;
        Brush ink = onPicture ? Brushes.White : Frozen(new SolidColorBrush(Mix(textColour, back, 0.3)));
        var t = Text(SourceWords(source), 22 * U, ink, Regular, whole.Width * 0.9, 1);
        double y = KeepsSourceRoom(s) ? ContentAreaFor(s).Bottom + (SourceRoom(s) - t.Height) / 2 : whole.Bottom - t.Height - 14 * U;
        var at = new Point(whole.X + 12 * U, y);
        dc.PushOpacity(a);
        if (onPicture)
        {
            var box = new Rect(at.X - 14 * U, at.Y - 6 * U, t.Width + 28 * U, t.Height + 12 * U);
            dc.DrawRoundedRectangle(Frozen(new SolidColorBrush(Color.FromArgb(0xD0, 0x0B, 0x11, 0x1C))), null, box, box.Height / 2, box.Height / 2);
        }
        dc.DrawText(t, at);
        dc.Pop();
    }
}
