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
        or SceneKind.Math or SceneKind.Chart or SceneKind.Structure or SceneKind.Plot or SceneKind.Layers or SceneKind.Flow || SceneFamilies.Of(s.Kind) is not null;

    private double SourceRoom(Scene s) => s.Source is { Length: > 0 } && KeepsSourceRoom(s) ? 44 * U : 0;

    /// <summary>
    /// The room for a scene's content: the whole content area, less the band its source line needs and, on drawn
    /// content, what its caption bar covers (the bar sits low on the frame, where a chart's axis or a plot's labels are).
    /// </summary>
    private Rect ContentAreaFor(Scene s)
    {
        var area = ContentArea();
        if (!KeepsSourceRoom(s)) return area;
        double bottom = area.Bottom;
        if (s.Caption is { Length: > 0 } caption) bottom = Math.Min(bottom, CaptionTop(caption) - 12 * U);
        bottom -= SourceRoom(s);
        if (bottom < area.Bottom) area.Height = Math.Max(area.Height * 0.55, bottom - area.Y);
        return area;
    }

    /// <summary>The words shown: "Source: " and the source, without a "Source:" the author already wrote.</summary>
    internal static string SourceWords(string source, VideoComposition? c = null)
    {
        var text = source.Trim();
        if (text.StartsWith("source:", StringComparison.OrdinalIgnoreCase)) text = text[7..].Trim();
        return c is null ? "Source: " + text : c.Phrase("Source: {0}", text);
    }

    private void DrawSource(DrawingContext dc, int index, Scene s, string source, double seen)
    {
        double length = _timeline.Lengths[index];
        double a = _poster ? 1 : Math.Clamp((seen - 0.2) / 0.4, 0, 1) * Math.Clamp((length - seen) / 0.3, 0, 1);
        if (a <= 0) return;
        var whole = ContentArea();
        bool onPicture = s.Kind is SceneKind.Step or SceneKind.Image or SceneKind.Footage or SceneKind.Stage or SceneKind.Game;
        var back = ColourOf(C.Canvas.Background, Color.FromRgb(0x1E, 0x29, 0x3B));
        var textColour = CardText is SolidColorBrush b ? b.Color : Colors.White;
        Brush ink = onPicture ? Brushes.White : Frozen(new SolidColorBrush(Mix(textColour, back, 0.3)));
        var t = Text(SourceWords(source, C), 22 * U, ink, Regular, whole.Width * 0.9, 1);
        double y = KeepsSourceRoom(s) ? ContentAreaFor(s).Bottom + (SourceRoom(s) - t.Height) / 2 : whole.Bottom - t.Height - 14 * U;
        // Over a picture with a caption bar, the source sits just above the bar.
        if (!KeepsSourceRoom(s) && s.Caption is { Length: > 0 } caption && s.Kind != SceneKind.Card) y = Math.Min(y, CaptionTop(caption) - t.Height - 20 * U);
        double x = whole.X + 12 * U, round = onPicture ? 14 * U : 0;
        // Beside a logo that stands there.
        if (C.Brand.LogoCorner == Corner.BottomLeft && Logo() is { } logo && y + t.Height + 6 * U > logo.At.Top && y - 6 * U < logo.At.Bottom) x = Math.Max(x, logo.At.Right + 16 * U + round);
        var at = new Point(x, y);
        dc.PushOpacity(a);
        if (onPicture)
        {
            var box = new Rect(at.X - 14 * U, at.Y - 6 * U, t.Width + 28 * U, t.Height + 12 * U);
            dc.DrawRoundedRectangle(Frozen(new SolidColorBrush(Color.FromArgb(0xD0, 0x0B, 0x11, 0x1C))), null, box, box.Height / 2, box.Height / 2);
        }
        Put(dc, t, at);
        dc.Pop();
    }
}
