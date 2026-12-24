using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using ClickTrail.Core.Editing;
using ClickTrail.Presentation.ViewModels;

namespace ClickTrail.Presentation.Views;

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
        Controls.TextSize.Fit(this);
        _vm = viewModel;
        DataContext = viewModel;
        viewModel.PendingChanged += (_, _) => DrawPending();
        RedactionCanvas.SizeChanged += (_, _) => DrawPending();
        RedactionCanvas.Began += Begin;
        RedactionCanvas.Moved += UpdateRubberBand;
        RedactionCanvas.Ended += End;
        RedactionCanvas.GivenUp += DropBand;
        // A number and a text have one place; everything else goes from one to another.
        void Follow() => RedactionCanvas.IsOnePlace = viewModel.Tool is EditTool.Number or EditTool.Text;
        viewModel.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(ScreenshotViewerViewModel.Tool)) Follow(); };
        Follow();
    }

    internal ScreenshotViewerViewModel ViewModel => _vm;

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (_vm.IsEditing) _vm.IsEditing = false;
            else Close();
            e.Handled = true;
            return;
        }
        base.OnKeyDown(e);
    }

    private void Redaction_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (!_vm.IsEditing) return;
        RedactionCanvas.CaptureMouse();
        Begin(e.GetPosition(RedactionCanvas));
        e.Handled = true;
    }

    private void Begin(Point at)
    {
        DropBand();
        _dragStart = at;
        _rubberBand = new Rectangle
        {
            Stroke = Brushes.Red,
            StrokeThickness = 1,
            StrokeDashArray = new DoubleCollection { 3, 2 },
            Fill = new SolidColorBrush(Color.FromArgb(90, 0, 0, 0)),
            IsHitTestVisible = false,
        };
        RedactionCanvas.Children.Add(_rubberBand);
        UpdateRubberBand(at);
    }

    private void End(Point at)
    {
        if (_dragStart is not { } start) return;
        DropBand();
        AddMark(start, at);
    }

    private void DropBand()
    {
        _dragStart = null;
        if (_rubberBand is not null) RedactionCanvas.Children.Remove(_rubberBand);
        _rubberBand = null;
    }

    private void Redaction_MouseMove(object sender, MouseEventArgs e)
    {
        if (_dragStart is not null && e.LeftButton == MouseButtonState.Pressed) UpdateRubberBand(e.GetPosition(RedactionCanvas));
    }

    private void Redaction_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_dragStart is null) return;
        RedactionCanvas.ReleaseMouseCapture();
        End(e.GetPosition(RedactionCanvas));
        e.Handled = true;
    }

    /// <summary>Adds what the current tool makes from a drag, in canvas (displayed image) coordinates. Also used by tests.</summary>
    internal void AddMark(Point a, Point b) =>
        _vm.AddMark(a.X, a.Y, b.X, b.Y, RedactionCanvas.ActualWidth, RedactionCanvas.ActualHeight);

    /// <summary>Adds a black box whatever the tool (redaction tests).</summary>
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

    /// <summary>
    /// Previews what will be applied: drawn marks exactly as they will look (same drawing code, scaled to the view),
    /// hiding as dark boxes labelled by kind, the crop as a dimmed outside, and the close-up.
    /// </summary>
    private void DrawPending()
    {
        foreach (var old in RedactionCanvas.Children.OfType<FrameworkElement>().Where(r => r.Tag is "pending").ToList())
            RedactionCanvas.Children.Remove(old);
        double w = RedactionCanvas.ActualWidth, h = RedactionCanvas.ActualHeight;
        int iw = _vm.ImagePixelWidth, ih = _vm.ImagePixelHeight;
        if (w <= 0 || h <= 0 || iw == 0) return;

        var drawing = new DrawingGroup { Transform = new ScaleTransform(w / iw, h / ih) };
        using (var dc = drawing.Open())
        {
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, iw, ih));
            foreach (var m in _vm.PendingMarks)
            {
                if (m.IsRedaction)
                {
                    var a = m.Area;
                    var fill = m.Kind switch
                    {
                        ClickTrail.Core.Editing.MarkKind.Hide => new SolidColorBrush(Color.FromArgb(220, 0, 0, 0)),
                        ClickTrail.Core.Editing.MarkKind.Pixelate => new SolidColorBrush(Color.FromArgb(150, 60, 60, 90)),
                        _ => new SolidColorBrush(Color.FromArgb(120, 120, 120, 140)),
                    };
                    dc.DrawRectangle(fill, new Pen(Brushes.Red, Math.Max(1, iw / w)), new Rect(a.X, a.Y, a.Width, a.Height));
                }
                else
                {
                    ClickTrail.Windows.ImageMarkDrawing.Draw(dc, m, iw);
                }
            }
            if (_vm.PendingCloseUp is { } c && _vm.Image is { } img) ClickTrail.Windows.ImageMarkDrawing.DrawCloseUp(dc, img, c, iw);
            if (_vm.PendingCrop is { } crop)
            {
                var outside = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(new Rect(0, 0, iw, ih)),
                    new RectangleGeometry(new Rect(crop.X, crop.Y, crop.Width, crop.Height)));
                dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(150, 0, 0, 0)), new Pen(Brushes.White, Math.Max(1, iw / w)) { DashStyle = DashStyles.Dash }, outside);
            }
        }
        var preview = new Image { Tag = "pending", Source = new DrawingImage(drawing), Width = w, Height = h, IsHitTestVisible = false, Stretch = Stretch.Fill };
        System.Windows.Automation.AutomationProperties.SetName(preview, T("Your marks on the screenshot"));
        Canvas.SetLeft(preview, 0);
        Canvas.SetTop(preview, 0);
        RedactionCanvas.Children.Insert(0, preview);
    }
}
