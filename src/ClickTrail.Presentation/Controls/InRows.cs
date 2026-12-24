using System.Windows;
using System.Windows.Controls;

namespace ClickTrail.Presentation.Controls;

/// <summary>
/// Things next to each other, each in the middle of its row. What has no room goes into the next row, so that nothing is cut off with the
/// longer words of another language, in a narrow window or with large text. Words that are wider than all of it wrap.
/// </summary>
public sealed class InRows : Panel
{
    /// <summary>Between two rows.</summary>
    private const double Gap = 6;

    /// <summary>Whether the last thing takes all the room that is left of its row, as a box does at the end of a form's row.</summary>
    public bool LastFills { get; set; }

    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (UIElement child in InternalChildren) child.Measure(new Size(availableSize.Width, double.PositiveInfinity));
        double wide = 0, high = 0;
        foreach (var (_, _, y, row) in Places(availableSize.Width, x => wide = Math.Max(wide, x))) high = Math.Max(high, y + row);
        return new Size(wide, high);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        int n = 0;
        foreach (var (child, x, y, row) in Places(finalSize.Width, null))
            child.Arrange(new Rect(x, y, LastFills && ++n == InternalChildren.Count ? Math.Max(child.DesiredSize.Width, finalSize.Width - x) : child.DesiredSize.Width, row));
        return finalSize;
    }

    /// <summary>Where each thing stands, and how high its row is.</summary>
    private IEnumerable<(UIElement Child, double X, double Y, double Row)> Places(double width, Action<double>? ends)
    {
        double y = 0;
        for (int i = 0; i < InternalChildren.Count;)
        {
            var row = new List<(UIElement Child, double X)>();
            double x = 0, high = 0;
            for (; i < InternalChildren.Count; i++)
            {
                var child = InternalChildren[i];
                var size = child.DesiredSize;
                // The space before a thing is meant for the one at its left: at the start of a new row it is left out.
                double at = row.Count == 0 && y > 0 && child is FrameworkElement f ? x - f.Margin.Left : x;
                if (row.Any(r => r.Child.DesiredSize.Width > 0) && at + size.Width > width + 0.5) break;
                row.Add((child, at));
                x = at + size.Width;
                high = Math.Max(high, size.Height);
            }
            ends?.Invoke(x);
            foreach (var (child, at) in row) yield return (child, at, y, high);
            if (high > 0) y += high + Gap;
        }
    }
}
