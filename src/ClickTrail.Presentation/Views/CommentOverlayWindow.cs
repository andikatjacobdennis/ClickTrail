using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using Path = System.Windows.Shapes.Path;
using ClickTrail.Core.Model;
using ClickTrail.Presentation.Controls;
using ClickTrail.Windows;

namespace ClickTrail.Presentation.Views;

/// <summary>
/// Translucent "fog" covering one monitor while the user highlights a region for a comment. One overlay is
/// created per monitor and placed with physical coordinates, so mixed-DPI layouts and negative coordinates work.
/// The selection is reported in physical virtual-desktop pixels. It is made with the mouse, or with the keyboard once the
/// window has it (<see cref="TakeKeys"/>).
/// </summary>
public sealed class CommentOverlayWindow : Window
{
    private readonly MonitorInfo _monitor;
    private readonly Path _fog;
    private readonly Rectangle _border;
    private readonly RectangleGeometry _hole = new();
    private readonly DragSurface _surface;
    private Point? _dragStart;

    /// <param name="hint">What to do, in the middle of the upper edge.</param>
    public CommentOverlayWindow(MonitorInfo monitor, string? hint = null)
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
        Title = T("Highlight Problem");
        // Initial placement in DIPs relative to the primary monitor; corrected in physical pixels on SourceInitialized.
        Left = monitor.Bounds.X;
        Top = monitor.Bounds.Y;
        Width = Math.Max(1, monitor.Bounds.Width / monitor.Scale);
        Height = Math.Max(1, monitor.Bounds.Height / monitor.Scale);

        var full = new RectangleGeometry(new Rect(0, 0, 100000, 100000));
        _fog = new Path { Data = new CombinedGeometry(GeometryCombineMode.Exclude, full, _hole) };
        _fog.SetResourceReference(Shape.FillProperty, "OverlayFogBrush");
        _border = new Rectangle
        {
            StrokeThickness = 2,
            Visibility = Visibility.Collapsed,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            IsHitTestVisible = false,
        };
        _border.SetResourceReference(Shape.StrokeProperty, "OverlaySelectionBrush");
        _surface = new DragSurface { Background = Brushes.Transparent, Focusable = true };
        _surface.Children.Add(_fog);
        _surface.Children.Add(_border);
        _surface.Began += Begin;
        _surface.Moved += Update;
        _surface.Ended += End;
        _surface.GivenUp += ClearSelection;
        AutomationPropertiesHelper.SetName(_surface, hint ?? T("The screen, to highlight an area. The arrow keys move the cross, Enter begins and ends, Esc cancels."));
        AutomationPropertiesHelper.SetName(this, T("Highlight area overlay"));
        if (hint is null) Content = _surface;
        else
            Content = new Grid
            {
                Children =
                {
                    _surface,
                    new Border
                    {
                        Background = new SolidColorBrush(Color.FromArgb(0xE6, 0x1F, 0x1F, 0x1F)), CornerRadius = new CornerRadius(10), Padding = new Thickness(16, 9, 16, 10), Margin = new Thickness(24),
                        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false,
                        Child = new TextBlock { Text = hint, Foreground = Brushes.White, FontSize = 14, TextWrapping = TextWrapping.Wrap, MaxWidth = 560, TextAlignment = TextAlignment.Center },
                    }.Grows(),
                },
            };
    }

    /// <summary>The keyboard goes to this screen: a cross shows where it is.</summary>
    public void TakeKeys()
    {
        Activate();
        _surface.Focus();
    }

    public MonitorInfo Monitor => _monitor;

    /// <summary>Raised when the user starts a new selection on this monitor.</summary>
    public event EventHandler? SelectionStarted;
    /// <summary>Raised with the final selection (null when it was too small to be a highlight).</summary>
    public event EventHandler<PixelRect?>? SelectionCompleted;
    /// <summary>Raised when the user presses Escape.</summary>
    public event EventHandler? CancelRequested;
    /// <summary>Raised when the keyboard is to go on to the next screen, or back to the comment (F6 or Tab).</summary>
    public event EventHandler? NextRequested;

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
        CaptureMouse();
        Begin(e.GetPosition(this));
    }

    private void Begin(Point at)
    {
        _dragStart = at;
        SelectionStarted?.Invoke(this, EventArgs.Empty);
        Update(at);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_dragStart is not null && e.LeftButton == MouseButtonState.Pressed) Update(e.GetPosition(this));
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_dragStart is null) return;
        ReleaseMouseCapture();
        End(e.GetPosition(this));
    }

    private void End(Point end)
    {
        if (_dragStart is not { } start) return;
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
        if (e.Key is Key.F6 or Key.Tab)
        {
            e.Handled = true;
            NextRequested?.Invoke(this, EventArgs.Empty);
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
