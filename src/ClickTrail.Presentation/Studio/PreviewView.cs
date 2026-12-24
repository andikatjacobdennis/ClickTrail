using System.Globalization;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ClickTrail.Presentation.Studio;

/// <summary>
/// The picture of the video. When it stands still, every thing of the scene that can be placed has a ring that is dragged to
/// put it somewhere else; while a movement is recorded, the thing follows the hand.
/// </summary>
public sealed class PreviewView : FrameworkElement
{
    private readonly DrawingVisual _rings = new();
    private WriteableBitmap? _picture;
    private StudioViewModel? _vm;
    private MovementRow? _held;
    private Point _hand, _from;
    private bool _moved, _recording;
    private double? _guideX, _guideY;

    public PreviewView()
    {
        AddVisualChild(_rings);
        ClipToBounds = true;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
    }

    protected override int VisualChildrenCount => 1;
    protected override Visual GetVisualChild(int index) => _rings;

    public StudioViewModel? Vm
    {
        get => _vm;
        set
        {
            if (_vm is not null) { _vm.Drawn -= OnDrawn; _vm.Moved -= OnMoved; _vm.LaidOut -= OnMoved; _vm.PropertyChanged -= OnChanged; }
            _vm = value;
            if (_vm is not null) { _vm.Drawn += OnDrawn; _vm.Moved += OnMoved; _vm.LaidOut += OnMoved; _vm.PropertyChanged += OnChanged; }
        }
    }

    private void OnChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(StudioViewModel.KeyRow) or nameof(StudioViewModel.IsRecordingMove)) { Cursor = _vm!.IsRecordingMove ? Cursors.Pen : null; DrawRings(); }
    }

    private void OnMoved(object? sender, EventArgs e)
    {
        if (_vm is { IsOpen: false }) { _picture = null; InvalidateVisual(); }
        DrawRings();
    }

    /// <summary>Called for every picture: the hand may rest while a movement is recorded, and that is a part of it too.</summary>
    internal void Rest()
    {
        if (_recording && _vm is { IsRecordingMove: true }) { var (x, y) = Share(_hand); _vm.Hand(x, y); }
    }

    private void OnDrawn(byte[] pixels, int width, int height)
    {
        if (_picture is null || _picture.PixelWidth != width || _picture.PixelHeight != height)
        {
            _picture = new WriteableBitmap(width, height, 96, 96, PixelFormats.Pbgra32, null);
            InvalidateVisual();
        }
        _picture.WritePixels(new Int32Rect(0, 0, width, height), pixels, width * 4, 0);
    }

    /// <summary>Where the picture is in this view: as large as it fits, in the middle.</summary>
    private Rect Frame
    {
        get
        {
            if (_picture is null || ActualWidth < 1 || ActualHeight < 1) return Rect.Empty;
            double scale = Math.Min(ActualWidth / _picture.PixelWidth, ActualHeight / _picture.PixelHeight);
            double w = _picture.PixelWidth * scale, h = _picture.PixelHeight * scale;
            return new Rect((ActualWidth - w) / 2, (ActualHeight - h) / 2, w, h);
        }
    }

    internal Point Place(double x, double y) { var f = Frame; return new Point(f.X + x * f.Width, f.Y + y * f.Height); }
    private (double X, double Y) Share(Point p) { var f = Frame; return f.IsEmpty ? (0, 0) : ((p.X - f.X) / f.Width, (p.Y - f.Y) / f.Height); }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        if (_picture is not null && !Frame.IsEmpty) dc.DrawImage(_picture, Frame);
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo info) { base.OnRenderSizeChanged(info); DrawRings(); }

    // ------------------------------------------------------------------ rings

    private static readonly Pen Dark = Frozen(new Pen(new SolidColorBrush(Color.FromArgb(150, 0, 0, 0)), 4)), Light = Frozen(new Pen(Brushes.White, 1.6)), Chosen = Frozen(new Pen(new SolidColorBrush(Color.FromRgb(0xFF, 0xB9, 0x2E)), 2.6)), Guide = Frozen(new Pen(new SolidColorBrush(Color.FromRgb(0xFF, 0xB9, 0x2E)), 1));
    private static Pen Frozen(Pen pen) { pen.Freeze(); return pen; }

    private void DrawRings()
    {
        using var dc = _rings.RenderOpen();
        if (_vm is null || _picture is null || Frame is not { IsEmpty: false } f) return;
        if (_held is not null && _moved)
        {
            if (_guideX is { } gx) dc.DrawLine(Guide, new Point(f.X + gx * f.Width, f.Top), new Point(f.X + gx * f.Width, f.Bottom));
            if (_guideY is { } gy) dc.DrawLine(Guide, new Point(f.Left, f.Y + gy * f.Height), new Point(f.Right, f.Y + gy * f.Height));
        }
        foreach (var (row, x, y) in _vm.Handles())
        {
            bool held = _held?.Row.Path == row.Row.Path;
            bool chosen = held || _vm.KeyRow?.Row.Path == row.Row.Path && (_vm.ShowMovement || _vm.Selected?.Path == row.Row.Path);
            // Quiet unless the mouse is over the picture or the thing is being worked on.
            if (!chosen && !IsMouseOver && !_vm.ShowMovement) continue;
            var at = held && _moved ? _hand : Place(x, y);
            if (held && _moved) dc.DrawLine(Guide, Place(x, y), at);
            dc.DrawEllipse(null, Dark, at, 9, 9);
            dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(chosen ? (byte)70 : (byte)30, 255, 255, 255)), chosen ? Chosen : Light, at, 9, 9);
            if (!chosen) continue;
            var (sx, sy) = Share(at);
            string told = row.Name.Length > 34 ? row.Name[..33] + "…" : row.Name;
            if (held && _moved) told += FormattableString.Invariant($"   {sx:0.000}, {sy:0.000}");
            var text = new FormattedText(told, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 12, Brushes.White, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            double tx = Math.Clamp(at.X + 14, 2, Math.Max(2, ActualWidth - text.Width - 12)), ty = Math.Clamp(at.Y - 9, 2, Math.Max(2, ActualHeight - 22));
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(200, 20, 20, 20)), null, new Rect(tx - 4, ty - 1, text.Width + 8, 20), 4, 4);
            dc.DrawText(text, new Point(tx, ty));
        }
    }

    /// <summary>The ring at a point; of several, the nearest.</summary>
    internal MovementRow? RingAt(Point p) => _vm is null || _picture is null ? null
        : _vm.Handles().Select(h => (h.Row, Far: (Place(h.X, h.Y) - p).Length)).Where(h => h.Far <= 14).OrderBy(h => h.Far).Select(h => h.Row).FirstOrDefault();

    protected override void OnMouseEnter(MouseEventArgs e) { base.OnMouseEnter(e); DrawRings(); }
    protected override void OnMouseLeave(MouseEventArgs e) { base.OnMouseLeave(e); DrawRings(); }

    protected override void OnMouseDown(MouseButtonEventArgs e) { base.OnMouseDown(e); if (e.ChangedButton == MouseButton.Left) Down(e.GetPosition(this)); }

    /// <summary>The mouse was pressed here: the thing with a ring is taken hold of, or the recording of its way begins.</summary>
    internal void Down(Point p)
    {
        if (_vm is null || _picture is null) return;
        _hand = _from = p;
        if (_vm.IsRecordingMove) { _recording = true; CaptureMouse(); var (x, y) = Share(_hand); _vm.Hand(x, y); return; }
        _held = RingAt(_hand);
        _moved = false;
        if (_held is null) return;
        _vm.KeyRow = _held;
        CaptureMouse();
        DrawRings();
    }

    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); Over(e.GetPosition(this)); }

    internal void Over(Point p)
    {
        if (_recording) { _hand = p; DrawRings(); return; }
        if (_held is null) { if (_vm is { IsRecordingMove: false }) Cursor = RingAt(p) is null ? null : Cursors.SizeAll; return; }
        if (!_moved && (p - _from).Length < 3) return;
        _moved = true;
        // The middle of the frame and what stands beside it are easy to meet; with Shift nothing is snapped to.
        (_guideX, _guideY) = (null, null);
        if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) && Frame is { IsEmpty: false } f)
        {
            var others = _vm!.Handles().Where(h => h.Row.Row.Path != _held.Row.Path).ToList();
            foreach (double x in others.Select(o => o.X).Append(0.5)) if (Math.Abs(f.X + x * f.Width - p.X) < 6) { _guideX = x; p.X = f.X + x * f.Width; break; }
            foreach (double y in others.Select(o => o.Y).Append(0.5)) if (Math.Abs(f.Y + y * f.Height - p.Y) < 6) { _guideY = y; p.Y = f.Y + y * f.Height; break; }
        }
        _hand = p;
        DrawRings();
    }

    protected override void OnMouseUp(MouseButtonEventArgs e) { base.OnMouseUp(e); if (e.ChangedButton == MouseButton.Left) Up(); }

    internal void Up()
    {
        if (_recording) { _recording = false; ReleaseMouseCapture(); _vm?.EndMove(); return; }
        var (row, moved, at) = (_held, _moved, _hand);
        Cancel();
        if (row is not null && moved && _vm is not null) { var (x, y) = Share(at); _vm.DragTo(row, x, y); }
    }

    public bool IsDragging => _held is not null && _moved;

    public void Cancel()
    {
        (_held, _moved, _recording, _guideX, _guideY) = (null, false, false, null, null);
        if (IsMouseCaptured) ReleaseMouseCapture();
        DrawRings();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (_recording) { _recording = false; _vm?.EndMove(); }
        else if (_held is not null) Cancel();
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed class Peer(PreviewView view) : FrameworkElementAutomationPeer(view)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Image;
        protected override string GetNameCore() => T("Picture of the video") + (view._vm is { } vm ? T($" at {vm.TimeText}, {vm.SceneHeading}") : "");
    }
}
