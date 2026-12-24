using System.Globalization;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using ClickTrail.Core.Studio;
using ClickTrail.Core.Video;

namespace ClickTrail.Presentation.Studio;

/// <summary>
/// Every key of the scene on one page: a line for each thing that moves, and under them the graph of one value and of its
/// speed. Keys are dragged to other times and made longer; they snap to whole frames, to markers and to other keys.
/// </summary>
public sealed class MovementView : FrameworkElement
{
    private const double Head = 190, Ruler = 22, RowHeight = 24, Near = 6;

    public static readonly DependencyProperty InkProperty = Themed(nameof(Ink));
    public static readonly DependencyProperty PaperProperty = Themed(nameof(Paper));
    public static readonly DependencyProperty HeaderProperty = Themed(nameof(Header));
    public static readonly DependencyProperty MutedProperty = Themed(nameof(Muted));
    public static readonly DependencyProperty LineProperty = Themed(nameof(Line));
    public static readonly DependencyProperty AccentProperty = Themed(nameof(Accent));

    private static DependencyProperty Themed(string name) => DependencyProperty.Register(name, typeof(Brush), typeof(MovementView), new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));

    public Brush Ink { get => (Brush)GetValue(InkProperty); set => SetValue(InkProperty, value); }
    public Brush Paper { get => (Brush)GetValue(PaperProperty); set => SetValue(PaperProperty, value); }
    public Brush Header { get => (Brush)GetValue(HeaderProperty); set => SetValue(HeaderProperty, value); }
    public Brush Muted { get => (Brush)GetValue(MutedProperty); set => SetValue(MutedProperty, value); }
    public Brush Line { get => (Brush)GetValue(LineProperty); set => SetValue(LineProperty, value); }
    public Brush Accent { get => (Brush)GetValue(AccentProperty); set => SetValue(AccentProperty, value); }

    private readonly DrawingVisual _head = new();
    private StudioViewModel? _vm;
    private MoveKey? _key, _held;
    private bool _end, _moving, _scrub;
    private Point _from;
    private double _by, _top, _snapped = double.NaN;

    public MovementView()
    {
        AddVisualChild(_head);
        Focusable = true;
        FocusVisualStyle = null;
        ClipToBounds = true;
        ToolTipService.SetInitialShowDelay(this, 400);
        ToolTip = new ToolTip { Placement = PlacementMode.Mouse };
    }

    protected override int VisualChildrenCount => 1;
    protected override Visual GetVisualChild(int index) => _head;

    public StudioViewModel? Vm
    {
        get => _vm;
        set
        {
            if (_vm is not null) { _vm.PropertyChanged -= OnChanged; _vm.Moved -= OnMoved; }
            _vm = value;
            if (_vm is not null) { _vm.PropertyChanged += OnChanged; _vm.Moved += OnMoved; }
            InvalidateVisual();
        }
    }

    private void OnMoved(object? sender, EventArgs e) => DrawHead();
    private void OnChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(StudioViewModel.KeyRows) or nameof(StudioViewModel.KeyRow) or nameof(StudioViewModel.Graph) or nameof(StudioViewModel.SceneAction))) return;
        // The key that was chosen stays chosen after it is moved.
        if (_key is { } k) _key = _vm!.KeyRows.SelectMany(r => r.Row.Keys).FirstOrDefault(x => x.Path == k.Path);
        InvalidateVisual();
        DrawHead();
    }

    private double Action => Math.Max(0.5, _vm?.SceneAction ?? 1);
    private double Scale => Math.Max(1, ActualWidth - Head - 14) / Action;
    private double X(double at) => Head + at * Scale;
    private double Time(double x) => Math.Clamp((x - Head) / Scale, 0, Action);
    private double RowsHeight => Math.Min((_vm?.KeyRows.Count ?? 0) * RowHeight, Math.Max(RowHeight, (ActualHeight - Ruler) * 0.55));
    private double GraphTop => Ruler + RowsHeight + 8;
    /// <summary>How far down the lines can be moved.</summary>
    private double TopMost => Math.Max(0, (_vm?.KeyRows.Count ?? 0) * RowHeight - RowsHeight);

    private FormattedText Text(string text, Brush ink, double width, bool bold = false) =>
        new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, bold ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal), 11.5, ink, VisualTreeHelper.GetDpi(this).PixelsPerDip)
        { MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis, MaxTextWidth = Math.Max(8, width) };

    private static Brush Tint(Color c, byte alpha) { var b = new SolidColorBrush(Color.FromArgb(alpha, c.R, c.G, c.B)); b.Freeze(); return b; }
    private Color Main => (Accent as SolidColorBrush)?.Color ?? Colors.Gray;

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        dc.DrawRectangle(Paper, null, new Rect(0, 0, w, h));
        dc.DrawRectangle(Header, null, new Rect(0, 0, w, Ruler));
        if (_vm is not { } vm) return;
        var line = new Pen(Line, 1);
        if (line.CanFreeze) line.Freeze();                                    // the colours of a contrast theme can change at any time
        if (vm.KeyRows.Count == 0)
        {
            dc.DrawText(Text(vm.Laid is null ? T("The movement is shown when the preview is ready.") : T("Nothing in this scene can move yet. Add an element (a text, a shape, an icon or a picture) and its keys are shown here."), Muted, w - 40), new Point(20, Ruler + 16));
            return;
        }
        double step = new[] { 0.1, 0.25, 0.5, 1, 2, 5, 10, 30, 60 }.FirstOrDefault(s => s * Scale >= 48, 120);
        for (int k = 0; k * step <= Action + 1e-6; k++)
        {
            double x = Math.Round(X(k * step)) + 0.5;
            dc.DrawLine(line, new Point(x, Ruler - 5), new Point(x, h));
            var time = Text(T($"{k * step:0.##} s"), Muted, 60);
            if (x + 3 + time.Width <= w) dc.DrawText(time, new Point(x + 3, 2));
        }

        _top = Math.Clamp(_top, 0, TopMost);
        dc.PushClip(new RectangleGeometry(new Rect(0, Ruler, w, RowsHeight)));
        for (int r = 0; r < vm.KeyRows.Count; r++)
        {
            var row = vm.KeyRows[r];
            double y = Ruler + r * RowHeight - _top;
            if (y > Ruler + RowsHeight || y + RowHeight < Ruler) continue;
            bool chosen = row.Row.Path == vm.KeyRow?.Row.Path;
            if (chosen) dc.DrawRectangle(Tint(Main, 36), null, new Rect(0, y, w, RowHeight));
            dc.DrawText(Text(row.Name, Ink, Head - 20, chosen), new Point(10, y + 4));
            dc.DrawRoundedRectangle(Tint(TimelineView.ColourOf(StudioTrack.Elements), 34), null, new Rect(X(row.Row.From), y + 5, Math.Max(2, (row.Row.To - row.Row.From) * Scale), RowHeight - 10), 3, 3);
            foreach (var key in row.Row.Keys) DrawKey(dc, key, y, key == _key ? Accent : null);
        }
        dc.Pop();
        dc.DrawLine(line, new Point(0, GraphTop - 4.5), new Point(w, GraphTop - 4.5));
        DrawGraph(dc, vm, w, h);
        dc.DrawLine(line, new Point(Head - 0.5, 0), new Point(Head - 0.5, h));
    }

    private void DrawKey(DrawingContext dc, MoveKey key, double y, Brush? chosen, double by = 0, bool shadow = false)
    {
        var colour = TimelineView.ColourOf(StudioTrack.Elements);
        double a = X(key.Start + (_end && shadow ? 0 : by)), b = X(key.End + by), middle = y + RowHeight / 2;
        dc.DrawRoundedRectangle(shadow ? Tint(Main, 90) : Tint(colour, 130), null, new Rect(a, middle - 3, Math.Max(2, b - a), 6), 3, 3);
        var diamond = new StreamGeometry();
        using (var g = diamond.Open()) { g.BeginFigure(new Point(a, middle - 7), true, true); g.LineTo(new Point(a + 7, middle), true, false); g.LineTo(new Point(a, middle + 7), true, false); g.LineTo(new Point(a - 7, middle), true, false); }
        dc.DrawGeometry(chosen ?? Tint(colour, 255), new Pen(shadow || chosen is not null ? Ink : Paper, 1), diamond);
        dc.DrawEllipse(chosen ?? Tint(colour, 255), null, new Point(b, middle), 3.5, 3.5);
    }

    private void DrawGraph(DrawingContext dc, StudioViewModel vm, double w, double h)
    {
        double top = GraphTop + 4, tall = h - top - 10;
        if (tall < 24) return;
        if (vm.Graph is not { Values.Length: > 1 } graph)
        {
            dc.DrawText(Text(vm.KeyRow is null ? "" : T("Nothing of it changes. Drag it in the picture at another time, or record its way by hand (Shift+R)."), Muted, w - Head - 30), new Point(Head + 10, top + 4));
            return;
        }
        string Shown(double v) => Math.Abs(v) >= 100 ? v.ToString("0", CultureInfo.CurrentCulture) : v.ToString("0.###", CultureInfo.CurrentCulture);
        double fastest = graph.Speeds.Length == 0 ? 0 : graph.Speeds.Max(Math.Abs), low = graph.Least, high = graph.Most;
        if (high - low < 1e-9) (low, high) = (low - 0.5, high + 0.5);
        Point At(double[] values, int k, double from, double to) => new(X(graph.From + (graph.To - graph.From) * k / (values.Length - 1)), top + tall - (values[k] - from) / (to - from) * tall);
        void Curve(double[] values, double from, double to, Pen pen)
        {
            var shape = new StreamGeometry();
            using (var g = shape.Open()) { g.BeginFigure(At(values, 0, from, to), false, false); g.PolyLineTo(Enumerable.Range(1, values.Length - 1).Select(k => At(values, k, from, to)).ToList(), true, true); }
            shape.Freeze();
            dc.DrawGeometry(null, pen, shape);
        }
        // The speed is the size of the change, whichever way it goes.
        if (fastest > 1e-9) Curve(graph.Speeds.Select(Math.Abs).ToArray(), 0, fastest * 1.05, new Pen(Tint(TimelineView.ColourOf(StudioTrack.Overlays), 230), 1.5) { DashStyle = DashStyles.Dash });
        Curve(graph.Values, low, high, new Pen(Accent, 2.2));
        dc.DrawText(Text(Shown(high), Muted, 60), new Point(Head - 64 + 8, top - 4));
        dc.DrawText(Text(Shown(low), Muted, 60), new Point(Head - 64 + 8, top + tall - 12));
        dc.DrawLine(new Pen(Accent, 2.2), new Point(12, top + 8), new Point(32, top + 8));
        dc.DrawText(Text(Motion.Name(graph.Value), Ink, 90), new Point(38, top));
        if (fastest <= 1e-9) return;
        dc.DrawLine(new Pen(Tint(TimelineView.ColourOf(StudioTrack.Overlays), 230), 1.5) { DashStyle = DashStyles.Dash }, new Point(12, top + 26), new Point(32, top + 26));
        dc.DrawText(Text(T($"speed, up to {Shown(fastest)}/s"), Ink, Head - 46), new Point(38, top + 18));
    }

    private void DrawHead()
    {
        using var dc = _head.RenderOpen();
        if (_vm is not { KeyRows.Count: > 0 } vm) return;
        if (_moving && _held is { } key)
        {
            int r = vm.KeyRows.ToList().FindIndex(x => x.Row.Keys.Contains(key));
            double y = Ruler + r * RowHeight - _top;
            DrawKey(dc, key, y, Accent, _by, true);
            if (!double.IsNaN(_snapped)) dc.DrawLine(new Pen(Accent, 1), new Point(Math.Round(X(_snapped)) + 0.5, Ruler), new Point(Math.Round(X(_snapped)) + 0.5, ActualHeight));
            var told = Text(_end ? T($"{key.End + _by - key.Start:0.00} s long") : T($"{key.Start + _by:0.00} s"), Ink, 90, true);
            double x = Math.Min(X(_end ? key.End + _by : key.Start + _by) + 10, ActualWidth - told.Width - 12);
            dc.DrawRoundedRectangle(Header, new Pen(Accent, 1), new Rect(x - 4, y + 2, told.Width + 8, 19), 3, 3);
            dc.DrawText(told, new Point(x, y + 3));
        }
        double at = Math.Round(X(vm.ActionAt)) + 0.5;
        dc.DrawLine(new Pen(new SolidColorBrush(Color.FromRgb(0xE8, 0x4B, 0x3C)), 1.5), new Point(at, 0), new Point(at, ActualHeight));
    }

    // ------------------------------------------------------------------ the mouse and the keys

    private MovementRow? RowAt(Point p) => _vm is null || p.Y < Ruler || p.Y >= Ruler + RowsHeight ? null : _vm.KeyRows.ElementAtOrDefault((int)((p.Y - Ruler + _top) / RowHeight));

    private MoveKey? KeyAt(Point p, out bool end)
    {
        end = false;
        if (RowAt(p) is not { } row) return null;
        // The start is a larger mark than the end, and wins when both are near.
        if (row.Row.Keys.LastOrDefault(k => Math.Abs(X(k.Start) - p.X) <= Near + 2) is { } start) return start;
        if (row.Row.Keys.LastOrDefault(k => Math.Abs(X(k.End) - p.X) <= Near) is { } last) { end = true; return last; }
        return row.Row.Keys.LastOrDefault(k => p.X >= X(k.Start) && p.X <= X(k.End));
    }

    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); Over(e.GetPosition(this)); }

    /// <summary>The mouse is here: tells what is under it, or moves the shadow of the key it holds.</summary>
    internal void Over(Point p)
    {
        if (_vm is null) return;
        if (_scrub) { _vm.JumpToAction(Time(p.X)); return; }
        if (_held is not { } key)
        {
            var over = KeyAt(p, out bool end);
            Cursor = over is null ? null : end ? Cursors.SizeWE : Cursors.Hand;
            ((ToolTip)ToolTip).Content = over is not null ? T($"{over.Values}\nat {over.Start:0.00} s, for {over.End - over.Start:0.00} s") : RowAt(p)?.Told ?? T("The graph: how the value changes, and how fast.");
            return;
        }
        if (!_moving && Math.Abs(p.X - _from.X) < 3) return;
        _moving = true;
        double by = (p.X - _from.X) / Scale, now = _end ? key.End : key.Start;
        _snapped = double.NaN;
        if (_vm.Snaps && !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        {
            double to = Snap.To(now + by, _vm.KeySnaps(key), 7 / Scale, _vm.Shuttle.Fps, out bool on);
            if (on) _snapped = to;
            by = to - now;
        }
        _by = _end ? Math.Max(by, key.Start - key.End + 0.05) : Math.Max(by, -key.Start);
        DrawHead();
    }

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        if (e.ChangedButton != MouseButton.Left) return;
        Down(e.GetPosition(this), e.ClickCount);
        e.Handled = true;
    }

    /// <summary>The mouse was pressed here: a key is taken hold of; beside the keys the playhead comes.</summary>
    internal void Down(Point p, int clicks = 1)
    {
        if (_vm is null) return;
        if (RowAt(p) is { } row) _vm.KeyRow = row;
        _key = KeyAt(p, out _end);
        InvalidateVisual();
        if (clicks == 2 && _key is { } twice) { _vm.JumpToAction(twice.Start); return; }
        if (_key is null && p.X >= Head) { _scrub = true; CaptureMouse(); _vm.JumpToAction(Time(p.X)); return; }
        if (_key is null) return;
        (_held, _from, _moving, _by, _snapped) = (_key, p, false, 0, double.NaN);
        CaptureMouse();
    }

    protected override void OnMouseUp(MouseButtonEventArgs e) { base.OnMouseUp(e); if (e.ChangedButton == MouseButton.Left) Up(); }

    /// <summary>Where a key is drawn, for the tests: its start or its end.</summary>
    internal Point PlaceOf(MoveKey key, bool end) => new(X(end ? key.End : key.Start), Ruler - _top + (_vm!.KeyRows.ToList().FindIndex(r => r.Row.Keys.Any(k => k.Path == key.Path)) + 0.5) * RowHeight);

    /// <summary>The mouse was let go: now the key moves, or the move becomes longer or shorter.</summary>
    internal void Up()
    {
        var (key, end, by, moved) = (_held, _end, _by, _moving);
        Cancel();
        if (key is null || !moved || _vm is null || Math.Abs(by) < 0.0005) return;
        if (end) _vm.StretchKey(key, key.End + by - key.Start); else _vm.MoveKey(key, key.Start + by);
    }

    /// <summary>What a key does here: Delete takes the chosen key out, the arrows go from key to key. False for any other.</summary>
    public bool Press(Key pressed, ModifierKeys held)
    {
        if (_vm is null || held != ModifierKeys.None) return false;
        var keys = _vm.KeyRow?.Row.Keys ?? Array.Empty<MoveKey>();
        switch (pressed)
        {
            case Key.Delete when _key is { } key: _key = null; _vm.RemoveKey(key); return true;
            case Key.Tab or Key.Escape: return false;
            case Key.Left or Key.Right when keys.Count > 0:
                int now = _key is null ? -1 : keys.ToList().IndexOf(_key);
                int next = now < 0 ? 0 : Math.Clamp(now + (pressed == Key.Right ? 1 : -1), 0, keys.Count - 1);
                _key = keys[next];
                _vm.JumpToAction(_key.Start);
                InvalidateVisual();
                return true;
            case Key.Up or Key.Down when _vm.KeyRows.Count > 0:
                int row = _vm.KeyRows.ToList().FindIndex(r => r.Row.Path == _vm.KeyRow?.Row.Path);
                _key = null;
                _vm.KeyRow = _vm.KeyRows[Math.Clamp(row + (pressed == Key.Down ? 1 : -1), 0, _vm.KeyRows.Count - 1)];
                return true;
            default: return false;
        }
    }

    public bool IsDragging => _held is not null && _moving;

    public void Cancel()
    {
        (_held, _moving, _scrub, _by, _snapped) = (null, false, false, 0, double.NaN);
        if (IsMouseCaptured) ReleaseMouseCapture();
        DrawHead();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e) { base.OnLostMouseCapture(e); if (_held is not null || _scrub) Cancel(); }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if (TopMost <= 0) return;
        _top = Math.Clamp(_top - e.Delta / 120.0 * RowHeight, 0, TopMost);
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo info) { base.OnRenderSizeChanged(info); InvalidateVisual(); DrawHead(); }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed class Peer(MovementView view) : FrameworkElementAutomationPeer(view)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Custom;
        protected override string GetLocalizedControlTypeCore() => T("movement");
        protected override string GetClassNameCore() => nameof(MovementView);
        protected override string GetNameCore() =>
            view._key is { } key ? T($"Movement. Key at {key.Start:0.0} s: {key.Values}") : view._vm?.KeyRow is { } row ? T($"Movement. {row.Told}") : T("Movement");
        protected override bool IsKeyboardFocusableCore() => true;
    }
}
