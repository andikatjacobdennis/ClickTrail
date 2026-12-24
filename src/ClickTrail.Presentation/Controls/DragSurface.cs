using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Path = System.Windows.Shapes.Path;

namespace ClickTrail.Presentation.Controls;

/// <summary>
/// A surface on which one drags an area open or puts something in a place, with the keyboard as well as with the mouse. While the
/// keyboard is here, it shows a cross: the arrow keys move it (with Ctrl in large steps, with Shift one point at a time), Home, End,
/// Page Up and Page Down bring it to an edge, and Enter or the space bar begins and ends a drag. What the mouse does is up to the
/// window that has the surface.
/// </summary>
public sealed class DragSurface : Canvas
{
    private const double Step = 10, Far = 100, Arm = 14;

    private readonly Path _light = Cross(Brushes.White, 5), _dark = Cross(Brushes.Black, 2);
    private Point? _at, _from;

    public DragSurface()
    {
        FocusVisualStyle = null; // the cross says where one is
        LostKeyboardFocus += (_, _) => { GiveUp(); Hide(); };
        GotKeyboardFocus += (_, _) => { if (Mouse.LeftButton != MouseButtonState.Pressed) Show(); };
        SizeChanged += (_, _) => { if (_at is not null) Show(); };
        PreviewMouseDown += (_, _) => { GiveUp(); Hide(); };
    }

    /// <summary>What is made has one place only, so that one press of Enter makes it.</summary>
    public bool IsOnePlace { get; set; }

    /// <summary>Where a drag with the keys begins, goes, and ends.</summary>
    public event Action<Point>? Began, Moved, Ended;
    /// <summary>A drag with the keys was given up.</summary>
    public event Action? GivenUp;

    /// <summary>Where the cross is; null while the keyboard is somewhere else.</summary>
    public Point? At => _light.Visibility == Visibility.Visible ? _at : null;
    public bool IsDragging => _from is not null;

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (!e.Handled && Press(e.Key, Keyboard.Modifiers)) e.Handled = true;
        base.OnKeyDown(e);
    }

    /// <summary>A key; false when it does nothing here.</summary>
    internal bool Press(Key key, ModifierKeys held)
    {
        if ((held & (ModifierKeys.Alt | ModifierKeys.Windows)) != 0 || ActualWidth < 1 || ActualHeight < 1) return false;
        double by = held.HasFlag(ModifierKeys.Shift) ? 1 : held.HasFlag(ModifierKeys.Control) ? Far : Step;
        var at = _at ?? Middle;
        switch (key)
        {
            case Key.Left: at.X -= by; break;
            case Key.Right: at.X += by; break;
            case Key.Up: at.Y -= by; break;
            case Key.Down: at.Y += by; break;
            case Key.Home: at.X = 0; break;
            case Key.End: at.X = ActualWidth; break;
            case Key.PageUp: at.Y = 0; break;
            case Key.PageDown: at.Y = ActualHeight; break;
            case Key.Enter or Key.Space when held == ModifierKeys.None:
                Show();
                if (IsOnePlace) { Began?.Invoke(at); Ended?.Invoke(at); }
                else if (_from is null) { _from = at; Began?.Invoke(at); }
                else { _from = null; Ended?.Invoke(at); }
                return true;
            case Key.Escape when _from is not null: GiveUp(); return true;
            default: return false;
        }
        _at = new Point(Math.Clamp(at.X, 0, ActualWidth), Math.Clamp(at.Y, 0, ActualHeight));
        Show();
        if (_from is not null) Moved?.Invoke(_at.Value);
        return true;
    }

    private Point Middle => new(Math.Round(ActualWidth / 2), Math.Round(ActualHeight / 2));

    private void GiveUp()
    {
        if (_from is null) return;
        _from = null;
        GivenUp?.Invoke();
    }

    private void Show()
    {
        if (ActualWidth < 1 || ActualHeight < 1) return;
        var at = _at ?? Middle;
        _at = at = new Point(Math.Min(at.X, ActualWidth), Math.Min(at.Y, ActualHeight));
        foreach (var part in new[] { _light, _dark })
        {
            if (!Children.Contains(part)) Children.Add(part);
            SetLeft(part, at.X);
            SetTop(part, at.Y);
            SetZIndex(part, 1000);
            part.Visibility = Visibility.Visible;
        }
    }

    private void Hide() => _light.Visibility = _dark.Visibility = Visibility.Collapsed;

    /// <summary>Four arms round an open middle, light below and dark above, so that it is seen on every picture.</summary>
    private static Path Cross(Brush ink, double wide)
    {
        var arms = new GeometryGroup();
        foreach (var (x, y) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) }) arms.Children.Add(new LineGeometry(new Point(x * 3, y * 3), new Point(x * Arm, y * Arm)));
        arms.Freeze();
        return new Path { Data = arms, Stroke = ink, StrokeThickness = wide, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    /// <summary>A canvas tells a screen reader nothing by itself: this gives its name when the keyboard comes to it.</summary>
    private sealed class Peer(DragSurface owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Custom;
        protected override string GetLocalizedControlTypeCore() => T("area to draw on");
        protected override string GetClassNameCore() => nameof(DragSurface);
    }
}
