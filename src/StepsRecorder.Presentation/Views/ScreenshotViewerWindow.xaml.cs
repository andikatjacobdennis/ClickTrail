using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using StepsRecorder.Core.Editing;
using StepsRecorder.Presentation.ViewModels;

namespace StepsRecorder.Presentation.Views;

/// <summary>
/// Enlarged screenshot and slide show. Code-behind only handles drawing the redaction rubber band and the pending
/// areas; the areas themselves live in the view model in image pixels.
/// </summary>
public partial class ScreenshotViewerWindow : Window
{
    private readonly ScreenshotViewerViewModel _vm;
    private Point? _dragStart;
    private Rectangle? _rubberBand;

    public ScreenshotViewerWindow(ScreenshotViewerViewModel viewModel)
    {
        InitializeComponent();
        _vm = viewModel;
        DataContext = viewModel;
        viewModel.PendingRedactions.CollectionChanged += (_, _) => DrawPending();
        RedactionCanvas.SizeChanged += (_, _) => DrawPending();
    }

    internal ScreenshotViewerViewModel ViewModel => _vm;

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (_vm.IsRedacting) _vm.IsRedacting = false;
            else Close();
            e.Handled = true;
            return;
        }
        base.OnKeyDown(e);
    }

    private void Redaction_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (!_vm.IsRedacting) return;
        _dragStart = e.GetPosition(RedactionCanvas);
        RedactionCanvas.CaptureMouse();
        _rubberBand = new Rectangle
        {
            Stroke = Brushes.Red,
            StrokeThickness = 1,
            StrokeDashArray = new DoubleCollection { 3, 2 },
            Fill = new SolidColorBrush(Color.FromArgb(90, 0, 0, 0)),
            IsHitTestVisible = false,
        };
        RedactionCanvas.Children.Add(_rubberBand);
        UpdateRubberBand(_dragStart.Value);
        e.Handled = true;
    }

    private void Redaction_MouseMove(object sender, MouseEventArgs e)
    {
        if (_dragStart is not null && e.LeftButton == MouseButtonState.Pressed) UpdateRubberBand(e.GetPosition(RedactionCanvas));
    }

    private void Redaction_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_dragStart is not { } start) return;
        RedactionCanvas.ReleaseMouseCapture();
        var end = e.GetPosition(RedactionCanvas);
        _dragStart = null;
        if (_rubberBand is not null) RedactionCanvas.Children.Remove(_rubberBand);
        _rubberBand = null;
        AddRedaction(start, end);
        e.Handled = true;
    }

    /// <summary>Adds an area given in canvas (displayed image) coordinates. Also used by tests.</summary>
    internal void AddRedaction(Point a, Point b) =>
        _vm.AddRedaction(a.X, a.Y, b.X, b.Y, RedactionCanvas.ActualWidth, RedactionCanvas.ActualHeight);

    private void UpdateRubberBand(Point current)
    {
        if (_dragStart is not { } s || _rubberBand is null) return;
        var r = new Rect(s, current);
        Canvas.SetLeft(_rubberBand, r.X);
        Canvas.SetTop(_rubberBand, r.Y);
        _rubberBand.Width = r.Width;
        _rubberBand.Height = r.Height;
    }

    private void DrawPending()
    {
        foreach (var old in RedactionCanvas.Children.OfType<Rectangle>().Where(r => r.Tag is "pending").ToList())
            RedactionCanvas.Children.Remove(old);
        double w = RedactionCanvas.ActualWidth, h = RedactionCanvas.ActualHeight;
        if (w <= 0 || h <= 0 || _vm.ImagePixelWidth == 0) return;
        foreach (var p in _vm.PendingRedactions)
        {
            var (x, y, rw, rh) = RedactionGeometry.ImageToView(p, w, h, _vm.ImagePixelWidth, _vm.ImagePixelHeight);
            var rect = new Rectangle
            {
                Tag = "pending",
                Width = rw,
                Height = rh,
                Fill = new SolidColorBrush(Color.FromArgb(200, 0, 0, 0)),
                Stroke = Brushes.Red,
                StrokeThickness = 1,
                IsHitTestVisible = false,
            };
            Canvas.SetLeft(rect, x);
            Canvas.SetTop(rect, y);
            RedactionCanvas.Children.Add(rect);
        }
    }
}
