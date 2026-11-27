using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using StepsRecorder.Core.Imaging;
using StepsRecorder.Core.Settings;

namespace StepsRecorder.Presentation.Controls;

/// <summary>
/// Settings preview: shows the saved-screenshot markers (left, double, right, middle, drag) with the current
/// settings, and plays the live effect where you click inside it (double-click, right and middle click too).
/// </summary>
public sealed class ClickPreview : Border
{
    public static readonly DependencyProperty SettingsProperty = DependencyProperty.Register(
        nameof(Settings), typeof(ClickVisualizationSettings), typeof(ClickPreview),
        new FrameworkPropertyMetadata(ClickVisualizationSettings.Defaults, (d, _) => ((ClickPreview)d).Rebuild()));

    private readonly Canvas _canvas = new() { ClipToBounds = true, Background = Brushes.White };

    public ClickPreview()
    {
        Child = _canvas;
        BorderBrush = SystemColors.ControlDarkBrush;
        BorderThickness = new Thickness(1);
        Height = 96;
        Cursor = Cursors.Hand;
        ToolTip = "Click here to preview the live effect (try double, right and middle clicks).";
        System.Windows.Automation.AutomationProperties.SetName(this, "Click highlight preview");
        SizeChanged += (_, _) => Rebuild();
        _canvas.MouseDown += OnMouseDown;
    }

    public ClickVisualizationSettings Settings
    {
        get => (ClickVisualizationSettings)GetValue(SettingsProperty);
        set => SetValue(SettingsProperty, value);
    }

    private void Rebuild()
    {
        _canvas.Children.Clear();
        double w = Math.Max(_canvas.ActualWidth, 200), h = Math.Max(_canvas.ActualHeight, 80);
        double r = Settings.Size / 2, y = h / 2;
        var style = MarkerStyle.From(Settings);
        var markers = new List<ClickMarker>
        {
            new(ClickMarkerKind.Left, w * 0.10, y, r),
            new(ClickMarkerKind.Double, w * 0.28, y, r),
            new(ClickMarkerKind.Right, w * 0.46, y, r),
            new(ClickMarkerKind.Middle, w * 0.62, y, r),
            new(ClickMarkerKind.DragStart, w * 0.76, y - h * 0.18, r * 0.8),
            new(ClickMarkerKind.DragEnd, w * 0.93, y + h * 0.18, r * 0.8),
        };
        var a = markers[4];
        var b = markers[5];
        double dx = b.X - a.X, dy = b.Y - a.Y, len = Math.Sqrt(dx * dx + dy * dy);
        DragArrow? arrow = len > a.Radius * 2.2
            ? new DragArrow(a.X + dx / len * a.Radius, a.Y + dy / len * a.Radius, b.X - dx / len * b.Radius, b.Y - dy / len * b.Radius)
            : null;
        var element = new MarkerElement { Markers = markers, Arrow = arrow, MarkerStyle = style };
        if (!Settings.AnnotateScreenshots) element.Opacity = 0.35; // shows the saved markers are switched off
        _canvas.Children.Add(element);
    }

    private void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        var p = e.GetPosition(_canvas);
        var kind = e.ChangedButton switch
        {
            MouseButton.Right => LiveClickKind.Right,
            MouseButton.Middle => LiveClickKind.Middle,
            _ => e.ClickCount >= 2 ? LiveClickKind.Double : LiveClickKind.Left,
        };
        ClickEffects.Play(_canvas, kind, p, null, Settings);
        e.Handled = true;
    }
}
