using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using Path = System.Windows.Shapes.Path;
using StepsRecorder.Core.Model;
using StepsRecorder.Windows;

namespace StepsRecorder.Presentation.Views;

/// <summary>
/// Translucent "fog" covering one monitor while the user highlights a region for a comment. One overlay is
/// created per monitor and placed with physical coordinates, so mixed-DPI layouts and negative coordinates work.
/// The selection is reported in physical virtual-desktop pixels.
/// </summary>
public sealed class CommentOverlayWindow : Window
{
    private readonly MonitorInfo _monitor;
    private readonly Path _fog;
    private readonly Rectangle _border;
    private readonly RectangleGeometry _hole = new();
    private Point? _dragStart;

    public CommentOverlayWindow(MonitorInfo monitor)
    {
        _monitor = monitor;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        ShowActivated = false;
        Cursor = Cursors.Cross;
        Title = "Highlight Problem";
        // Initial placement in DIPs relative to the primary monitor; corrected in physical pixels on SourceInitialized.
        Left = monitor.Bounds.X;
        Top = monitor.Bounds.Y;
        Width = Math.Max(1, monitor.Bounds.Width / monitor.Scale);
        Height = Math.Max(1, monitor.Bounds.Height / monitor.Scale);

        var full = new RectangleGeometry(new Rect(0, 0, 100000, 100000));
        _fog = new Path
        {
            Fill = (Brush)Application.Current.FindResource("OverlayFogBrush"),
            Data = new CombinedGeometry(GeometryCombineMode.Exclude, full, _hole),
        };
        _border = new Rectangle
        {
            Stroke = (Brush)Application.Current.FindResource("OverlaySelectionBrush"),
            StrokeThickness = 2,
            Visibility = Visibility.Collapsed,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            IsHitTestVisible = false,
        };
        var canvas = new Canvas { Background = Brushes.Transparent };
        canvas.Children.Add(_fog);
        canvas.Children.Add(_border);
        Content = canvas;
        AutomationPropertiesHelper.SetName(this, "Highlight area overlay");
    }

    public MonitorInfo Monitor => _monitor;

    /// <summary>Raised when the user starts a new selection on this monitor.</summary>
    public event EventHandler? SelectionStarted;
    /// <summary>Raised with the final selection (null when it was too small to be a highlight).</summary>
    public event EventHandler<PixelRect?>? SelectionCompleted;
    /// <summary>Raised when the user presses Escape.</summary>
    public event EventHandler? CancelRequested;

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        DisplayInfo.PlaceWindow(hwnd, _monitor.Bounds);
    }

    public void ClearSelection()
    {
        _hole.Rect = Rect.Empty;
        _border.Visibility = Visibility.Collapsed;
        _dragStart = null;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        _dragStart = e.GetPosition(this);
        CaptureMouse();
        SelectionStarted?.Invoke(this, EventArgs.Empty);
        Update(_dragStart.Value);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_dragStart is not null && e.LeftButton == MouseButtonState.Pressed) Update(e.GetPosition(this));
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_dragStart is not { } start) return;
        ReleaseMouseCapture();
        var end = e.GetPosition(this);
        Update(end);
        _dragStart = null;
        var r = new Rect(start, end);
        if (r.Width < 4 || r.Height < 4)
        {
            ClearSelection();
            SelectionCompleted?.Invoke(this, null);
            return;
        }
        SelectionCompleted?.Invoke(this, ToPhysical(r));
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            CancelRequested?.Invoke(this, EventArgs.Empty);
            return;
        }
        base.OnKeyDown(e);
    }

    private void Update(Point current)
    {
        if (_dragStart is not { } start) return;
        var r = new Rect(start, current);
        _hole.Rect = r;
        Canvas.SetLeft(_border, r.X - 1);
        Canvas.SetTop(_border, r.Y - 1);
        _border.Width = r.Width + 2;
        _border.Height = r.Height + 2;
        _border.Visibility = r.Width >= 1 && r.Height >= 1 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Converts a rectangle in this window's DIPs to physical virtual-desktop pixels.</summary>
    private PixelRect ToPhysical(Rect r)
    {
        var source = PresentationSource.FromVisual(this);
        var m = source?.CompositionTarget?.TransformToDevice ?? Matrix.Identity;
        var p1 = m.Transform(r.TopLeft);
        var p2 = m.Transform(r.BottomRight);
        var phys = new PixelRect(
            _monitor.Bounds.X + (int)Math.Round(p1.X),
            _monitor.Bounds.Y + (int)Math.Round(p1.Y),
            (int)Math.Round(p2.X - p1.X),
            (int)Math.Round(p2.Y - p1.Y));
        return phys.Intersect(_monitor.Bounds);
    }
}

internal static class AutomationPropertiesHelper
{
    public static void SetName(DependencyObject o, string name) => System.Windows.Automation.AutomationProperties.SetName(o, name);
}
