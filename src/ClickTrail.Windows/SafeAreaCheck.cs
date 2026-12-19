using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Media;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>
/// Finds the text a composition draws outside the safe areas (see <see cref="SafeAreas"/>): three frames of every
/// scene are drawn (each part as shapes, not as pictures, so every letter can be found) and each line of text is
/// checked where it lands. Text inside screenshots and pictures is not read: only the text ClickTrail draws.
/// </summary>
internal static class SafeAreaCheck
{
    /// <summary>The report, as written beside the video.</summary>
    public static string Report(CompositionTimeline timeline, CompositionRenderer renderer)
    {
        var problems = Find(timeline, renderer);
        var c = timeline.Composition;
        var (w, h) = c.Size;
        var sb = new StringBuilder();
        sb.Append("Safe areas of ").Append(c.PlainTitle is { Length: > 0 } t ? "\"" + t + "\"" : "the video").Append(", ")
          .Append(w).Append(" × ").Append(h).Append('\n')
          .Append("Text is safe 5% in from every edge (the middle 90% of the frame): no screen or player cuts it off there.\n");
        if (h > w)
            sb.Append("On vertical videos, video sites also draw their own text and buttons over the top 12%, the bottom 20% and a column on the right.\n");
        sb.Append('\n');
        foreach (var p in problems)
            sb.Append("Scene ").Append(p.Scene + 1).Append(" at ").Append(Clock(p.Time)).Append(": \"").Append(p.Text).Append("\" ").Append(p.Why).Append(".\n");
        sb.Append(problems.Count == 0 ? "All text is inside the safe areas.\n"
            : problems.Count == 1 ? "\nOne piece of text to move.\n" : $"\n{problems.Count} pieces of text to move.\n");
        return sb.ToString();
    }

    public static List<(int Scene, double Time, string Text, string Why)> Find(CompositionTimeline timeline, CompositionRenderer renderer)
    {
        renderer.GridPictures = false;
        renderer.KeepDrawing = true;
        renderer.ReuseRepeats = false;
        renderer.Guides = false;
        var c = timeline.Composition;
        var (w, h) = c.Size;
        int fps = c.Canvas.Fps;
        var found = new List<(int, double, string, string)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < c.Scenes.Count; i++)
        {
            double start = timeline.Starts[i], length = timeline.Lengths[i];
            // Once the transition is over, in the middle, and at the end (when every point has arrived).
            foreach (double local in new[] { Math.Min(length / 2, timeline.TransitionLength(i) + 0.2), length / 2, Math.Max(0, length - 0.1) })
            {
                int frame = Math.Min(timeline.FrameCount - 1, (int)Math.Floor((start + local) * fps));
                renderer.RenderAsync(frame).GetAwaiter().GetResult();
                if (renderer.LastDrawing is not { } drawing) continue;
                foreach (var (text, box) in Texts(drawing))
                    if (SafeAreas.Problem(box.X, box.Y, box.Width, box.Height, w, h) is { } why && seen.Add(i + "|" + text + "|" + why))
                        found.Add((i, frame / (double)fps, text, why));
            }
        }
        return found;
    }

    /// <summary>Every line of text in a frame's drawing, with the box it covers on the frame.</summary>
    public static List<(string Text, Rect Box)> Texts(Drawing drawing)
    {
        var found = new List<(string, Rect)>();
        Walk(drawing, Matrix.Identity, 1, found);
        return found;
    }

    private static void Walk(Drawing d, Matrix toFrame, double opacity, List<(string, Rect)> found)
    {
        switch (d)
        {
            case DrawingGroup g:
                double seen = opacity * g.Opacity;
                if (seen < 0.05) return;                                    // not visible (yet)
                var m = g.Transform is { } t ? t.Value * toFrame : toFrame;
                foreach (var child in g.Children) Walk(child, m, seen, found);
                break;
            case GlyphRunDrawing text when text.GlyphRun is { } run:
                var box = text.Bounds;
                if (box.IsEmpty) return;
                box.Transform(toFrame);
                string words = run.Characters is { } chars ? new string(chars.ToArray()).Trim() : "";
                if (words.Length == 0) return;
                found.Add((words.Length > 60 ? words[..57] + "…" : words, box));
                break;
        }
    }

    private static string Clock(double seconds) =>
        string.Create(CultureInfo.InvariantCulture, $"{(int)(seconds / 60)}:{seconds % 60:00.0}");
}
