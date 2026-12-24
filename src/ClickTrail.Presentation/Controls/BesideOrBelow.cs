using System.Windows;
using System.Windows.Controls;

namespace ClickTrail.Presentation.Controls;

/// <summary>
/// Two things next to each other, the second one at the right edge. Where there is no room for both, the second one stands below the first,
/// so that nothing is cut off in a narrow window or with large text.
/// </summary>
public sealed class BesideOrBelow : Panel
{
    public static readonly DependencyProperty LeastProperty = DependencyProperty.Register(nameof(Least), typeof(double), typeof(BesideOrBelow),
        new FrameworkPropertyMetadata(double.NaN, FrameworkPropertyMetadataOptions.AffectsMeasure));

    /// <summary>How narrow the first one may become beside the second, for words that wrap. Without it, it always has all the width that it wants.</summary>
    public double Least { get => (double)GetValue(LeastProperty); set => SetValue(LeastProperty, value); }

    internal bool IsBelow { get; private set; }

    private UIElement? First => InternalChildren.Count > 0 ? InternalChildren[0] : null;
    private UIElement? Second => InternalChildren.Count > 1 ? InternalChildren[1] : null;

    protected override Size MeasureOverride(Size availableSize)
    {
        if (First is not { } first) return default;
        if (Second is not { } second)
        {
            first.Measure(availableSize);
            return first.DesiredSize;
        }
        second.Measure(new Size(double.PositiveInfinity, availableSize.Height));
        double beside = second.DesiredSize.Width;
        first.Measure(new Size(double.PositiveInfinity, availableSize.Height));
        double wanted = first.DesiredSize.Width;
        IsBelow = beside > 0 && Math.Min(wanted, double.IsNaN(Least) ? wanted : Least) + beside > availableSize.Width + 0.01;
        if (IsBelow) second.Measure(availableSize);
        first.Measure(IsBelow ? availableSize : new Size(Math.Max(0, availableSize.Width - beside), availableSize.Height));
        var (a, b) = (first.DesiredSize, second.DesiredSize);
        return IsBelow ? new Size(Math.Max(a.Width, b.Width), a.Height + b.Height) : new Size(a.Width + b.Width, Math.Max(a.Height, b.Height));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (First is not { } first) return finalSize;
        if (Second is not { } second)
        {
            first.Arrange(new Rect(finalSize));
            return finalSize;
        }
        double height = first.DesiredSize.Height, width = Math.Min(second.DesiredSize.Width, finalSize.Width);
        first.Arrange(IsBelow ? new Rect(0, 0, finalSize.Width, height) : new Rect(0, 0, Math.Max(0, finalSize.Width - width), finalSize.Height));
        second.Arrange(IsBelow ? new Rect(0, height, finalSize.Width, Math.Max(0, finalSize.Height - height)) : new Rect(finalSize.Width - width, 0, width, finalSize.Height));
        return finalSize;
    }
}
