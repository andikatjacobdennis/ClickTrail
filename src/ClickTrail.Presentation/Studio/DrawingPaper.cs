using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using System.Windows.Media;
using ClickTrail.Core.Studio;
using ClickTrail.Core.Video;
using ClickTrail.Windows;

namespace ClickTrail.Presentation.Studio;

/// <summary>
/// The paper of the drawing board: the scene behind it, the faint drawings before and after, the one that is worked on, and
/// the line that is being drawn. It hands on where the mouse or the pen is, with how hard the pen is pressed.
/// </summary>
public sealed class DrawingPaper : FrameworkElement
{
    /// <summary>The faint drawings: warm before this one, cool after it, so that they are told apart by everyone.</summary>
    internal static readonly Color Before = Color.FromRgb(0xF9, 0x73, 0x16), After = Color.FromRgb(0x3B, 0x82, 0xF6);

    private readonly DrawingVisual _back = new(), _page = new(), _live = new();
    private DrawingViewModel? _vm;
    private double _zoom = 1;
    private Vector _pan;
    private Point _panFrom;
    private Point? _over;
    private bool _panning, _pen;

    public DrawingPaper()
    {
        AddVisualChild(_back);
        AddVisualChild(_page);
        AddVisualChild(_live);
        ClipToBounds = true;
        Focusable = true;
        FocusVisualStyle = null;
        Cursor = Cursors.Cross;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        // A pen that rests must not open a menu, and a quick stroke is a stroke.
        Stylus.SetIsPressAndHoldEnabled(this, false);
        Stylus.SetIsFlicksEnabled(this, false);
        Stylus.SetIsTapFeedbackEnabled(this, false);
        Stylus.SetIsTouchFeedbackEnabled(this, false);
    }

    protected override int VisualChildrenCount => 3;
    protected override Visual GetVisualChild(int index) => index switch { 0 => _back, 1 => _page, _ => _live };

    public DrawingViewModel? Vm
    {
        get => _vm;
        set
        {
            if (_vm is not null) { _vm.Board.Changed -= OnBoard; _vm.LookChanged -= OnLook; _vm.PropertyChanged -= OnChanged; _vm.ZoomWanted -= OnZoom; }
            (_vm, _zoom, _pan, _over) = (value, 1, default, null);
            if (_vm is not null) { _vm.Board.Changed += OnBoard; _vm.LookChanged += OnLook; _vm.PropertyChanged += OnChanged; _vm.ZoomWanted += OnZoom; }
            DrawAll();
        }
    }

    private void OnBoard(object? sender, EventArgs e)
    {
        // While a line is drawn, only the line is drawn again: a hand is quick, and a drawing can have hundreds of lines.
        bool busy = _vm!.Board.IsBusy;
        if (!busy) DrawBack();
        if (!busy || _vm.Board.InHand is null) DrawPage();
        DrawLive();
    }
    private void OnLook(object? sender, EventArgs e) => DrawAll();
    private void OnChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(DrawingViewModel.IsPlaying)) DrawAll();
        else if (e.PropertyName is nameof(DrawingViewModel.At) && _vm!.IsPlaying) DrawPage();
    }
    private void OnZoom(object? sender, int way)
    {
        if (way == 0) { (_zoom, _pan) = (1, default); DrawAll(); } else Zoom(way > 0 ? 1.25 : 0.8, new Point(ActualWidth / 2, ActualHeight / 2));
    }

    // ------------------------------------------------------------------ where the paper is

    private const double Edge = 14;

    /// <summary>The paper on the screen.</summary>
    internal Rect Sheet
    {
        get
        {
            if (_vm is null || ActualWidth < 40 || ActualHeight < 40) return Rect.Empty;
            double k = Math.Min((ActualWidth - 2 * Edge) / _vm.Board.Width, (ActualHeight - 2 * Edge) / _vm.Board.Height) * _zoom, w = _vm.Board.Width * k, h = _vm.Board.Height * k;
            return new Rect((ActualWidth - w) / 2 + _pan.X, (ActualHeight - h) / 2 + _pan.Y, w, h);
        }
    }

    internal Point Screen(double x, double y) { var s = Sheet; return new Point(s.X + x * s.Width / _vm!.Board.Width, s.Y + y * s.Height / _vm.Board.Height); }

    private PenPoint OnPaper(Point p, double press = 1)
    {
        var s = Sheet;
        double k = _vm!.Board.Width / s.Width;
        return new PenPoint((p.X - s.X) * k, (p.Y - s.Y) * k, press);
    }

    private void Zoom(double by, Point at)
    {
        if (_vm is null || Sheet is not { IsEmpty: false } s) return;
        double to = Math.Clamp(_zoom * by, 1, DrawingViewModel.ShownZoomMost), k = to / _zoom;
        // What is under the pointer stays under it.
        var middle = new Point(s.X + s.Width / 2, s.Y + s.Height / 2);
        var moved = at + (middle - at) * k;
        _zoom = to;
        _pan = to <= 1.001 ? default : _pan + (moved - middle);
        Keep();
        DrawAll();
    }

    /// <summary>The paper never leaves the view.</summary>
    private void Keep()
    {
        if (Sheet is not { IsEmpty: false } s) return;
        double x = Math.Max(0, (s.Width - ActualWidth) / 2 + Edge), y = Math.Max(0, (s.Height - ActualHeight) / 2 + Edge);
        _pan = new Vector(Math.Clamp(_pan.X, -x, x), Math.Clamp(_pan.Y, -y, y));
    }

    // ------------------------------------------------------------------ drawing it

    protected override void OnRender(DrawingContext dc) => dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
    protected override void OnRenderSizeChanged(SizeChangedInfo info) { base.OnRenderSizeChanged(info); Keep(); DrawAll(); }

    private void DrawAll()
    {
        if (_vm is not null && Sheet is { IsEmpty: false } s) _vm.Board.Unit = _vm.Board.Width / s.Width;
        DrawBack();
        DrawPage();
        DrawLive();
    }

    private MatrixTransform OnScreen(Rect s) => new(s.Width / _vm!.Board.Width, 0, 0, s.Height / _vm.Board.Height, s.X, s.Y);

    private void DrawBack()
    {
        using var dc = _back.RenderOpen();
        if (_vm is null || Sheet is not { IsEmpty: false } s) return;
        dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(40, 0, 0, 0)), null, new Rect(s.X + 2, s.Y + 3, s.Width, s.Height));
        dc.DrawRectangle(new SolidColorBrush(_vm.Paper), new Pen(new SolidColorBrush(Color.FromArgb(120, 128, 128, 128)), 1), s);
        dc.PushClip(new RectangleGeometry(s));
        dc.PushTransform(OnScreen(s));
        if (_vm.Behind is { } scene && _vm.BehindHow.Value > 0)
        {
            dc.PushOpacity(_vm.BehindHow.Value);
            dc.DrawImage(scene, _vm.BehindPlace);
            dc.Pop();
        }
        if (_vm.IsPlaying) return;
        foreach (var (picture, away) in _vm.Board.Faint())
        {
            var tint = away < 0 ? Before : After;
            dc.DrawDrawing(DrawnPainter.Faint(picture, Color.FromArgb(Math.Abs(away) switch { 1 => 170, 2 => 105, _ => 60 }, tint.R, tint.G, tint.B)));
        }
    }

    private void DrawPage()
    {
        using var dc = _page.RenderOpen();
        if (_vm is null || Sheet is not { IsEmpty: false } s) return;
        dc.PushClip(new RectangleGeometry(s));
        dc.PushTransform(OnScreen(s));
        dc.DrawDrawing(DrawnPainter.Of(_vm.IsPlaying ? _vm.Board.Pages[Math.Min(_vm.At, _vm.Board.Pages.Count - 1)].Picture : _vm.Board.Working, _vm.Ink));
    }

    private static readonly Pen RingDark = Frozen(Color.FromArgb(170, 0, 0, 0)), RingLight = Frozen(Color.FromArgb(230, 255, 255, 255));
    private static Pen Frozen(Color c) { var pen = new Pen(new SolidColorBrush(c), 1); pen.Freeze(); return pen; }

    private void DrawLive()
    {
        using var dc = _live.RenderOpen();
        if (_vm is null || _vm.IsPlaying || Sheet is not { IsEmpty: false } s) return;
        if (_vm.Board.InHand is { } line)
        {
            dc.PushClip(new RectangleGeometry(s));
            dc.PushTransform(OnScreen(s));
            DrawnPainter.Paint(dc, line, _vm.Ink);
            dc.Pop();
            dc.Pop();
        }
        // How wide the line will be, or what the eraser takes.
        if (_over is not { } at || _vm.Tool is not (DrawTool.Pen or DrawTool.Eraser)) return;
        double r = (_vm.Tool == DrawTool.Eraser ? _vm.Board.EraserWidth : _vm.Board.PenWidth) / _vm.Board.Unit / 2;
        if (r < 3) return;
        dc.DrawEllipse(null, RingDark, at, r + 1, r + 1);
        dc.DrawEllipse(null, RingLight, at, r, r);
    }

    // ------------------------------------------------------------------ the hand

    /// <summary>The mouse or the pen was pressed here.</summary>
    /// <param name="press">How hard the pen is pressed: 1 is usual.</param>
    internal void PenDown(Point p, double press = 1, DrawTool? with = null, bool shift = false)
    {
        if (_vm is null || Sheet.IsEmpty) return;
        if (_vm.IsPlaying) { _vm.IsPlaying = false; return; }
        _over = p;
        _vm.Board.Down(OnPaper(p, press), with, shift);
    }

    internal void PenTo(Point p, double press = 1)
    {
        _over = p;
        if (_vm?.Board.IsBusy == true) _vm.Board.To(OnPaper(p, press)); else DrawLive();
    }

    internal void PenUp() { if (_vm?.Board.IsBusy == true) _vm.Board.Up(); }

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        if (e.StylusDevice is not null) return;                        // a pen tells more about itself, below
        e.Handled = true;
        if (e.ChangedButton == MouseButton.Middle) { (_panning, _panFrom, Cursor) = (true, e.GetPosition(this), Cursors.ScrollAll); CaptureMouse(); return; }
        if (e.ChangedButton is not (MouseButton.Left or MouseButton.Right) || _vm?.Board.IsBusy == true) return;
        var held = Keyboard.Modifiers;
        CaptureMouse();
        PenDown(e.GetPosition(this), 1, e.ChangedButton == MouseButton.Right ? DrawTool.Eraser : held.HasFlag(ModifierKeys.Alt) ? DrawTool.Picker : null, held.HasFlag(ModifierKeys.Shift));
    }

    private readonly Point[] _between = new Point[64];

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (e.StylusDevice is not null) return;
        var p = e.GetPosition(this);
        if (_panning) { _pan += p - _panFrom; _panFrom = p; Keep(); DrawAll(); return; }
        // A quick hand is faster than the pictures on the screen: the places in between count too.
        if (_vm?.Board.IsBusy == true && Mouse.GetIntermediatePoints(this, _between) is var n and > 1)
            for (int i = n - 1; i > 0; i--) _vm.Board.To(OnPaper(_between[i]));
        PenTo(p);
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.StylusDevice is not null) return;
        if (_panning && e.ChangedButton == MouseButton.Middle) (_panning, Cursor) = (false, Cursors.Cross); else if (!_panning) PenUp();
        if (IsMouseCaptured) ReleaseMouseCapture();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (_panning) (_panning, Cursor) = (false, Cursors.Cross);
        if (!_pen) PenUp();
    }

    protected override void OnMouseLeave(MouseEventArgs e) { base.OnMouseLeave(e); _over = null; DrawLive(); }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        e.Handled = true;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) { Zoom(Math.Pow(1.2, e.Delta / 120.0), e.GetPosition(this)); return; }
        double by = e.Delta / 120.0 * 60;
        _pan += Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? new Vector(by, 0) : new Vector(0, by);
        Keep();
        DrawAll();
    }

    // ------------------------------------------------------------------ a pen

    /// <summary>How wide a line is where the pen is pressed so hard (0 to 1): as wide as with the mouse at half of it.</summary>
    internal static double Press(double factor) => Math.Round(0.25 + 1.5 * Math.Clamp(factor, 0, 1), 2);

    private double Press(StylusPoint p, StylusEventArgs e) =>
        _vm?.UsesPressure == true && e.StylusDevice.TabletDevice?.Type == TabletDeviceType.Stylus && p.HasProperty(StylusPointProperties.NormalPressure) ? Press(p.PressureFactor) : 1;

    protected override void OnStylusDown(StylusDownEventArgs e)
    {
        base.OnStylusDown(e);
        if (_vm?.Board.IsBusy == true) return;                         // a second finger
        var points = e.GetStylusPoints(this);
        if (points.Count == 0) return;
        Focus();
        _pen = CaptureStylus();
        // The other end of a pen is an eraser.
        PenDown(points[0].ToPoint(), Press(points[0], e), e.Inverted ? DrawTool.Eraser : null, Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
        e.Handled = true;
    }

    protected override void OnStylusMove(StylusEventArgs e)
    {
        base.OnStylusMove(e);
        foreach (var p in e.GetStylusPoints(this)) PenTo(p.ToPoint(), Press(p, e));
        e.Handled = true;
    }

    protected override void OnStylusUp(StylusEventArgs e)
    {
        base.OnStylusUp(e);
        PenUp();
        _pen = false;
        if (IsStylusCaptured) ReleaseStylusCapture();
        e.Handled = true;
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed class Peer(DrawingPaper paper) : FrameworkElementAutomationPeer(paper)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Document;
        protected override string GetClassNameCore() => nameof(DrawingPaper);
        protected override string GetNameCore() => paper._vm is { } vm ? T($"Paper: {vm.Where}. {vm.Board.Page.Picture.Strokes!.Count} lines and patches of colour on this one.") : T("Paper");
    }
}

/// <summary>A small picture of a drawing, on its paper.</summary>
public sealed class DrawnThumb : FrameworkElement
{
    private static DependencyProperty Of<T>(string name, T usual) => DependencyProperty.Register(name, typeof(T), typeof(DrawnThumb), new FrameworkPropertyMetadata(usual, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty PictureProperty = Of<DrawnFrame?>(nameof(Picture), null), InkProperty = Of(nameof(Ink), Colors.Black), PaperProperty = Of(nameof(Paper), Colors.White), PaperWidthProperty = Of(nameof(PaperWidth), 1600.0);

    public DrawnFrame? Picture { get => (DrawnFrame?)GetValue(PictureProperty); set => SetValue(PictureProperty, value); }
    public Color Ink { get => (Color)GetValue(InkProperty); set => SetValue(InkProperty, value); }
    public Color Paper { get => (Color)GetValue(PaperProperty); set => SetValue(PaperProperty, value); }
    /// <summary>How wide the paper is in the units of its lines.</summary>
    public double PaperWidth { get => (double)GetValue(PaperWidthProperty); set => SetValue(PaperWidthProperty, value); }

    protected override void OnRender(DrawingContext dc)
    {
        var all = new Rect(RenderSize);
        dc.DrawRectangle(new SolidColorBrush(Paper), null, all);
        if (Picture is null || PaperWidth <= 0) return;
        dc.PushClip(new RectangleGeometry(all));
        dc.PushTransform(new ScaleTransform(all.Width / PaperWidth, all.Width / PaperWidth));
        dc.DrawDrawing(DrawnPainter.Of(Picture, Ink));
    }
}
