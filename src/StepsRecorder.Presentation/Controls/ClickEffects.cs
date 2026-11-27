using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using StepsRecorder.Core.Imaging;
using StepsRecorder.Core.Settings;
using StepsRecorder.Windows;

namespace StepsRecorder.Presentation.Controls;

/// <summary>Draws static click markers (and an optional drag arrow) with the shared <see cref="ClickMarkerDrawing"/>.</summary>
public sealed class MarkerElement : FrameworkElement
{
    public IReadOnlyList<ClickMarker> Markers { get; init; } = Array.Empty<ClickMarker>();
    public DragArrow? Arrow { get; init; }
    public MarkerStyle MarkerStyle { get; init; } = MarkerStyle.From(ClickVisualizationSettings.Defaults);

    public MarkerElement()
    {
        IsHitTestVisible = false;
    }

    protected override void OnRender(DrawingContext dc)
    {
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        if (Arrow is { } a) ClickMarkerDrawing.DrawArrow(dc, a, MarkerStyle, Markers.Count > 0 ? Markers[0].Radius : 12);
        foreach (var m in Markers) ClickMarkerDrawing.DrawMarker(dc, m, MarkerStyle, dpi);
    }
}

/// <summary>
/// Restrained animated click feedback (shared by the live overlay and the Settings preview):
/// left = one expanding ripple, double = two ripples, right/middle = ripple plus a lettered badge,
/// drag = start/end circles joined by an arrow. Everything fades out within the configured duration.
/// </summary>
public static class ClickEffects
{
    public static void Play(Canvas surface, LiveClickKind kind, Point at, Point? from, ClickVisualizationSettings s)
    {
        var style = MarkerStyle.From(s);
        double r = s.Size / 2;
        var duration = TimeSpan.FromMilliseconds(Math.Max(1, s.AnimationMs));
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        ease.Freeze();
        var group = new List<UIElement>();

        // Static marker that fades out.
        MarkerElement marker;
        if (kind == LiveClickKind.DragEnd && from is { } start)
        {
            var arrow = Shorten(start, at, r);
            marker = new MarkerElement
            {
                Markers = new[]
                {
                    new ClickMarker(ClickMarkerKind.DragStart, start.X, start.Y, r),
                    new ClickMarker(ClickMarkerKind.DragEnd, at.X, at.Y, r),
                },
                Arrow = arrow,
                MarkerStyle = style,
            };
        }
        else
        {
            var mk = kind switch
            {
                LiveClickKind.Double => ClickMarkerKind.Double,
                LiveClickKind.Right => ClickMarkerKind.Right,
                LiveClickKind.Middle => ClickMarkerKind.Middle,
                _ => ClickMarkerKind.Left,
            };
            marker = new MarkerElement { Markers = new[] { new ClickMarker(mk, at.X, at.Y, r) }, MarkerStyle = style };
        }
        surface.Children.Add(marker);
        group.Add(marker);
        var fade = new DoubleAnimation(1, 0, new Duration(duration)) { EasingFunction = ease, BeginTime = TimeSpan.FromMilliseconds(s.AnimationMs * 0.25) };

        // Ripple rings: one for a single click, two for a double-click.
        int rings = kind == LiveClickKind.Double ? 2 : 1;
        for (int i = 0; i < rings; i++)
        {
            var ring = Ripple(at, r, style, ease, duration, TimeSpan.FromMilliseconds(i * s.AnimationMs * 0.22));
            surface.Children.Add(ring);
            group.Add(ring);
        }

        fade.Completed += (_, _) =>
        {
            foreach (var e in group) surface.Children.Remove(e);
        };
        marker.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    private static DragArrow? Shorten(Point from, Point to, double r)
    {
        var v = to - from;
        if (v.Length <= r * 2.2) return null;
        v.Normalize();
        return new DragArrow(from.X + v.X * r, from.Y + v.Y * r, to.X - v.X * r, to.Y - v.Y * r);
    }

    private static Ellipse Ripple(Point at, double r, MarkerStyle style, IEasingFunction ease, TimeSpan duration, TimeSpan begin)
    {
        var dark = ClickMarkerDrawing.Dark(style);
        var ring = new Ellipse
        {
            Width = r * 2,
            Height = r * 2,
            Stroke = new SolidColorBrush(Color.FromArgb(220, dark.R, dark.G, dark.B)),
            StrokeThickness = Math.Max(1.5, r * 0.08),
            Fill = null,
            IsHitTestVisible = false,
            RenderTransformOrigin = new Point(0.5, 0.5),
            Opacity = 0,
        };
        var scale = new ScaleTransform(0.7, 0.7);
        ring.RenderTransform = scale;
        Canvas.SetLeft(ring, at.X - r);
        Canvas.SetTop(ring, at.Y - r);
        var grow = new DoubleAnimation(0.7, 1.9, new Duration(duration)) { EasingFunction = ease, BeginTime = begin };
        var fade = new DoubleAnimation(0.9, 0, new Duration(duration)) { EasingFunction = ease, BeginTime = begin };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
        ring.BeginAnimation(UIElement.OpacityProperty, fade);
        return ring;
    }

    /// <summary>A soft halo that follows the cursor (no outline, very low opacity).</summary>
    public static Ellipse CreateHalo(ClickVisualizationSettings s)
    {
        var (r, g, b) = s.Rgb;
        double d = s.Size * 1.8;
        var brush = new RadialGradientBrush(
            new GradientStopCollection
            {
                new GradientStop(Color.FromArgb((byte)(Math.Min(1, s.Opacity) * 150), r, g, b), 0),
                new GradientStop(Color.FromArgb((byte)(Math.Min(1, s.Opacity) * 90), r, g, b), 0.55),
                new GradientStop(Color.FromArgb(0, r, g, b), 1),
            });
        brush.Freeze();
        return new Ellipse { Width = d, Height = d, Fill = brush, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
    }
}
