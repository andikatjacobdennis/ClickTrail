using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using StepsRecorder.Core.Imaging;
using StepsRecorder.Core.Model;
using StepsRecorder.Core.Settings;
using StepsRecorder.Presentation.Controls;
using StepsRecorder.Windows;

namespace StepsRecorder.Presentation.Views;

/// <summary>
/// Transparent, click-through, non-activating, top-most window covering one monitor. It is excluded from screen
/// capture, so live effects never appear in recorded screenshots, and it is skipped by hit testing, so it never
/// receives input or changes which window a click is attributed to.
/// </summary>
public sealed class ClickOverlayWindow : Window
{
    private readonly Canvas _surface = new() { IsHitTestVisible = false };
    private Ellipse? _halo;

    public ClickOverlayWindow(MonitorInfo monitor)
    {
        Monitor = monitor;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Focusable = false;
        IsHitTestVisible = false;
        Title = "Steps Recorder click overlay";
        Left = monitor.Bounds.X;
        Top = monitor.Bounds.Y;
        Width = Math.Max(1, monitor.Bounds.Width / monitor.Scale);
        Height = Math.Max(1, monitor.Bounds.Height / monitor.Scale);
        Content = _surface;
    }

    public MonitorInfo Monitor { get; }
    public IntPtr Handle { get; private set; }
    /// <summary>True when Windows excluded this window from screen capture.</summary>
    public bool CaptureExcluded { get; private set; }
    internal int ActiveEffects => _surface.Children.Count - (_halo is null ? 0 : 1);

    /// <summary>Creates the native window (without showing it) and applies the overlay window styles.</summary>
    public void Prepare()
    {
        if (Handle != IntPtr.Zero) return;
        Handle = new WindowInteropHelper(this).EnsureHandle();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        OverlayInterop.MakeClickThrough(hwnd);
        CaptureExcluded = OverlayInterop.ExcludeFromCapture(hwnd);
        DisplayInfo.PlaceWindow(hwnd, Monitor.Bounds);
    }

    /// <summary>The overlay's DPI scale (physical pixels per DIP) for this monitor.</summary>
    private double Scale => Handle == IntPtr.Zero ? Monitor.Scale : OverlayInterop.GetScale(Handle);

    public Point ToLocal(PixelPoint p)
    {
        var (x, y) = OverlayCoordinates.PhysicalToLocalDip(p, Monitor.Bounds, Scale);
        return new Point(x, y);
    }

    public void Play(LiveClick click, ClickVisualizationSettings settings)
    {
        Point? from = click.From is { } f ? ToLocal(f) : null;
        ClickEffects.Play(_surface, click.Kind, ToLocal(click.Point), from, settings);
    }

    public void SetHalo(PixelPoint? cursor, ClickVisualizationSettings settings)
    {
        if (cursor is not { } p || !Monitor.Bounds.Contains(p))
        {
            if (_halo is not null) _halo.Visibility = Visibility.Collapsed;
            return;
        }
        if (_halo is null)
        {
            _halo = ClickEffects.CreateHalo(settings);
            _surface.Children.Insert(0, _halo);
        }
        var local = ToLocal(p);
        Canvas.SetLeft(_halo, local.X - _halo.Width / 2);
        Canvas.SetTop(_halo, local.Y - _halo.Height / 2);
        _halo.Visibility = Visibility.Visible;
    }

    /// <summary>Removes every effect and the halo immediately (no stale highlights).</summary>
    public void Clear()
    {
        foreach (UIElement child in _surface.Children)
        {
            child.BeginAnimation(OpacityProperty, null);
        }
        _surface.Children.Clear();
        _halo = null;
    }
}
