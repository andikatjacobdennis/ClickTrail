using System.Globalization;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ClickTrail.Core.Studio;
using ClickTrail.Core.Video;

namespace ClickTrail.Presentation.Studio;

/// <summary>
/// The video on its tracks. It draws them, and turns the mouse into moves, lengths and trims: while something is dragged
/// only its shadow moves, and the video changes when it is let go.
/// </summary>
public sealed class TimelineView : FrameworkElement
{
    private const double Head = 96, Ruler = 26, ChapterHeight = 16, Gap = 3, Near = 7, Threshold = 4;

    public static readonly DependencyProperty InkProperty = Themed(nameof(Ink));
    public static readonly DependencyProperty PaperProperty = Themed(nameof(Paper));
    public static readonly DependencyProperty HeaderProperty = Themed(nameof(Header));
    public static readonly DependencyProperty MutedProperty = Themed(nameof(Muted));
    public static readonly DependencyProperty LineProperty = Themed(nameof(Line));
    public static readonly DependencyProperty AccentProperty = Themed(nameof(Accent));

    private static DependencyProperty Themed(string name) => DependencyProperty.Register(name, typeof(Brush), typeof(TimelineView), new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((TimelineView)d).DrawHead()));

    public Brush Ink { get => (Brush)GetValue(InkProperty); set => SetValue(InkProperty, value); }
    public Brush Paper { get => (Brush)GetValue(PaperProperty); set => SetValue(PaperProperty, value); }
    public Brush Header { get => (Brush)GetValue(HeaderProperty); set => SetValue(HeaderProperty, value); }
    public Brush Muted { get => (Brush)GetValue(MutedProperty); set => SetValue(MutedProperty, value); }
    public Brush Line { get => (Brush)GetValue(LineProperty); set => SetValue(LineProperty, value); }
    public Brush Accent { get => (Brush)GetValue(AccentProperty); set => SetValue(AccentProperty, value); }

    /// <summary>A track's colour. Its name stands beside it, so the colour tells nothing alone.</summary>
    internal static Color ColourOf(StudioTrack track) => track switch
    {
        StudioTrack.Scenes => Color.FromRgb(0x3B, 0x82, 0xD6),
        StudioTrack.Words => Color.FromRgb(0x7D, 0x8A, 0x99),
        StudioTrack.Happens => Color.FromRgb(0x1F, 0x9E, 0x94),
        StudioTrack.Elements => Color.FromRgb(0x8E, 0x6B, 0xD8),
        StudioTrack.Overlays => Color.FromRgb(0xD2, 0x7D, 0x22),
        StudioTrack.Sounds => Color.FromRgb(0x5B, 0xA0, 0x3C),
        StudioTrack.Music => Color.FromRgb(0xC2, 0x5A, 0x93),
        _ => Color.FromRgb(0xC9, 0x9A, 0x1E),
    };

    internal static string NameOf(StudioTrack track) => track switch
    {
        StudioTrack.Scenes => T("Scenes"), StudioTrack.Words => T("Words"), StudioTrack.Happens => T("Steps"), StudioTrack.Elements => T("Elements"),
        StudioTrack.Overlays => T("Overlays"), StudioTrack.Sounds => T("Sounds"), StudioTrack.Music => T("Music"), _ => T("Markers"),
    };

    /// <summary>One track as it is laid out: where it starts and how tall each of its lines is.</summary>
    private readonly record struct Lane(StudioTrack? Track, double Y, double Row, int Rows, string Name)
    {
        public double Height => Row * Rows;
    }

    private enum Grip { None, Scrub, Move, Stretch, Trim }

    private readonly DrawingVisual _head = new();
    private readonly List<Lane> _lanes = new();
    private readonly Dictionary<PcmAudio, float[]> _peaks = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<(string, bool, bool), FormattedText> _texts = new();
    private readonly ToolTip _tip = new() { Placement = PlacementMode.Mouse };
    private readonly DispatcherTimer _hover;
    private StudioViewModel? _vm;
    private double _scale = 40, _left, _top, _total;
    private bool _all = true;
    private Grip _grip;
    private StudioItem? _held, _over;
    private Point _from;
    private double _by, _snapped = double.NaN;
    private bool _moving;

    public TimelineView()
    {
        AddVisualChild(_head);
        Focusable = true;
        ClipToBounds = true;
        FocusVisualStyle = null;
        _hover = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(450) };
        _hover.Tick += (_, _) => { _hover.Stop(); if (_over is not null && _grip == Grip.None && IsMouseOver) { _tip.Content = Told(_over); _tip.IsOpen = true; } };
    }

    protected override int VisualChildrenCount => 1;
    protected override Visual GetVisualChild(int index) => _head;

    /// <summary>The part that is seen changed: the scroll bars follow.</summary>
    public event EventHandler? ViewChanged;

    public StudioViewModel? Vm
    {
        get => _vm;
        set
        {
            if (_vm is not null) { _vm.LaidOut -= OnLaidOut; _vm.Moved -= OnMoved; _vm.ZoomRequested -= OnZoom; _vm.PropertyChanged -= OnChanged; _vm.Pictured -= OnPictured; }
            _vm = value;
            if (_vm is not null) { _vm.LaidOut += OnLaidOut; _vm.Moved += OnMoved; _vm.ZoomRequested += OnZoom; _vm.PropertyChanged += OnChanged; _vm.Pictured += OnPictured; }
            OnLaidOut(this, EventArgs.Empty);
        }
    }

    private void OnChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(StudioViewModel.Selected) or nameof(StudioViewModel.Scene_) or nameof(StudioViewModel.Tool)) { Cursor = null; InvalidateVisual(); }
    }

    private void OnPictured(object? sender, EventArgs e) => InvalidateVisual();

    private void OnLaidOut(object? sender, EventArgs e)
    {
        Arrange();
        if (_all) Fit();
        Keep();
        // Voices that are not used any more are forgotten.
        if (_vm is not null) foreach (var old in _peaks.Keys.Except(_vm.Voices.Values).ToList()) _peaks.Remove(old);
        InvalidateVisual();
        DrawHead();
    }

    private void OnMoved(object? sender, EventArgs e)
    {
        // While it plays the view follows, a page at a time, so that the tracks stand still to be read.
        if (_vm is { } vm && _grip != Grip.Scrub)
        {
            double x = X(vm.Shuttle.At);
            if (vm.IsPlaying ? x > ActualWidth - 24 || x < Head : x < Head || x > ActualWidth) { _left = Math.Max(0, vm.Shuttle.At - (vm.IsPlaying ? 0.08 : 0.4) * Seen); Keep(); InvalidateVisual(); }
        }
        DrawHead();
    }

    private void OnZoom(object? sender, int way)
    {
        if (way == 0) { _all = true; Fit(); Keep(); InvalidateVisual(); DrawHead(); return; }
        double at = _vm?.Shuttle.At ?? 0, x = X(at);
        if (x < Head || x > ActualWidth) { x = (Head + ActualWidth) / 2; at = Time(x); }
        Zoom(way > 0 ? 1.5 : 1 / 1.5, at, x);
    }

    private void Zoom(double by, double at, double x)
    {
        _all = false;
        double least = Math.Min(40, Math.Max(1, ActualWidth - Head - 12) / Math.Max(1, _vm?.Shuttle.Duration ?? 1));
        _scale = Math.Clamp(_scale * by, least, 600);
        _left = at - (x - Head) / _scale;
        Keep();
        InvalidateVisual();
        DrawHead();
    }

    private void Fit() { _scale = Math.Clamp(Math.Max(1, ActualWidth - Head - 12) / Math.Max(1, _vm?.Shuttle.Duration ?? 1), 0.2, 600); _left = 0; }

    // ------------------------------------------------------------------ what is seen

    /// <summary>How many seconds fit in the view.</summary>
    public double Seen => Math.Max(1, ActualWidth - Head) / _scale;
    public double Left { get => _left; set { _left = value; Keep(); InvalidateVisual(); DrawHead(); } }
    public double LeftMost => Math.Max(0, (_vm?.Shuttle.Duration ?? 0) + 12 / _scale - Seen);
    public double Top { get => _top; set { _top = value; Keep(); InvalidateVisual(); DrawHead(); } }
    public double TopMost => Math.Max(0, _total - ActualHeight);
    /// <summary>How tall all its tracks are together.</summary>
    public double Total => _total;

    private void Keep()
    {
        _left = Math.Clamp(_left, 0, LeftMost);
        _top = Math.Clamp(_top, 0, TopMost);
        ViewChanged?.Invoke(this, EventArgs.Empty);
    }

    private double X(double time) => Head + (time - _left) * _scale;
    private double Time(double x) => _left + (x - Head) / _scale;

    /// <summary>Where a thing is drawn, for the tests: a point near its start, its middle or its end.</summary>
    internal Point PlaceOf(StudioItem item, double share = 0.5)
    {
        var lane = _lanes.First(l => l.Track == item.Track);
        return new Point(X(item.Start + (item.End - item.Start) * share), lane.Y - _top + (item.Row + 0.5) * lane.Row);
    }

    private void Arrange()
    {
        _lanes.Clear();
        double y = Ruler + Gap;
        void Lay(StudioTrack? track, double row, int rows, string name) { _lanes.Add(new Lane(track, y, row, rows, name)); y += row * rows + Gap; }
        if (_vm?.Tracks is { } t)
        {
            if (t.Chapters.Count > 1) Lay(null, ChapterHeight, 1, T("Chapters"));
            foreach (var track in Enum.GetValues<StudioTrack>())
            {
                var items = t.Items.Where(x => x.Track == track).ToList();
                if (items.Count == 0 && track != StudioTrack.Scenes) continue;
                if (track == StudioTrack.Markers) continue;                    // they are flags on the ruler
                Lay(track, track switch { StudioTrack.Scenes => 44, StudioTrack.Words => 22, StudioTrack.Sounds => 14, StudioTrack.Music => 18, _ => 21 }, items.Count == 0 ? 1 : items.Max(x => x.Row) + 1, NameOf(track));
                if (track == StudioTrack.Words && _vm.Voices.Count > 0) Lay(null, 34, 1, T("Voice"));
            }
        }
        _total = y + 4;
    }

    protected override Size MeasureOverride(Size available) => new(double.IsInfinity(available.Width) ? 800 : available.Width, double.IsInfinity(available.Height) ? Math.Max(120, _total) : available.Height);

    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        if (_all) Fit();
        Keep();
        InvalidateVisual();
        DrawHead();
    }

    // ------------------------------------------------------------------ drawing

    private static Typeface Plain => new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    private static Typeface Bold => new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    private FormattedText Text(string text, bool muted = false, bool bold = false)
    {
        if (text.Length > 120) text = text[..120];
        if (_texts.TryGetValue((text, muted, bold), out var known)) return known;
        if (_texts.Count > 3000) _texts.Clear();
        return _texts[(text, muted, bold)] = new FormattedText(text.ReplaceLineEndings(" "), CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, bold ? Bold : Plain, 11.5, muted ? Muted : Ink, VisualTreeHelper.GetDpi(this).PixelsPerDip) { MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
    }

    private void Write(DrawingContext dc, string text, double x, double y, double height, double width, bool muted = false, bool bold = false)
    {
        if (width < 12 || text.Length == 0) return;
        var t = Text(text, muted, bold);
        t.MaxTextWidth = Math.Max(8, Math.Min(width, 2000));
        dc.DrawText(t, new Point(Math.Round(x), Math.Round(y + (height - t.Height) / 2)));
    }

    private static Brush Tint(Color c, byte alpha) { var b = new SolidColorBrush(Color.FromArgb(alpha, c.R, c.G, c.B)); b.Freeze(); return b; }

    protected override void OnRender(DrawingContext dc)
    {
        _texts.Clear();                                                       // the theme may have changed
        double w = ActualWidth, h = ActualHeight;
        dc.DrawRectangle(Paper, null, new Rect(0, 0, w, h));
        if (_vm?.Tracks is not { } tracks) return;
        var line = new Pen(Line, 1);
        if (line.CanFreeze) line.Freeze();                                    // the colours of a contrast theme can change at any time
        double from = Time(Head) - 1, to = Time(w) + 1;

        dc.PushClip(new RectangleGeometry(new Rect(Head, Ruler, Math.Max(0, w - Head), Math.Max(0, h - Ruler))));
        // The scenes' borders go through all tracks: what belongs together is seen to.
        foreach (var x in tracks.Items) if (x.Track == StudioTrack.Scenes && x.Start >= from && x.Start <= to) dc.DrawLine(line, new Point(Math.Round(X(x.Start)) + 0.5, Ruler), new Point(Math.Round(X(x.Start)) + 0.5, h));
        foreach (var lane in _lanes)
        {
            double y = lane.Y - _top;
            if (y > h || y + lane.Height < Ruler) continue;
            if (lane.Track is { } track) { foreach (var item in tracks.Items) if (item.Track == track && item.End >= from && item.Start <= to) Draw(dc, item, y + item.Row * lane.Row, lane.Row); }
            else if (lane.Name == "Voice") DrawVoices(dc, y, lane.Row, from, to);
            else
                foreach (var (start, end, label) in tracks.Chapters)
                    if (end >= from && start <= to)
                    {
                        double x = Math.Max(Head, X(start) + 1);
                        dc.DrawRectangle(Tint(ColourOf(StudioTrack.Markers), 46), null, new Rect(X(start) + 1, y, Math.Max(1, (end - start) * _scale - 2), lane.Row));
                        Write(dc, label, x + 5, y, lane.Row, X(end) - x - 8);
                    }
        }
        dc.Pop();

        // The names of the tracks, over what scrolls under them.
        dc.DrawRectangle(Header, null, new Rect(0, 0, Head - 1, h));
        dc.PushClip(new RectangleGeometry(new Rect(0, Ruler, Head, Math.Max(0, h - Ruler))));
        foreach (var lane in _lanes) Write(dc, lane.Name, 10, lane.Y - _top, Math.Min(lane.Height, 44), Head - 16, muted: true);
        dc.Pop();
        dc.DrawLine(line, new Point(Head - 0.5, 0), new Point(Head - 0.5, h));
        DrawRuler(dc, tracks, line, w);
    }

    private void DrawRuler(DrawingContext dc, StudioTimeline tracks, Pen line, double w)
    {
        dc.DrawRectangle(Header, null, new Rect(Head, 0, Math.Max(0, w - Head), Ruler));
        dc.DrawLine(line, new Point(0, Ruler - 0.5), new Point(w, Ruler - 0.5));
        double fps = _vm!.Shuttle.Fps;
        // Steps that leave room for the times: frames when it is zoomed in far, minutes when far out.
        double step = new[] { 1 / fps, 5 / fps, 0.5, 1, 2, 5, 10, 15, 30, 60, 120, 300, 600, 1800 }.FirstOrDefault(s => s * _scale >= 62, 3600);
        int parts = step >= 60 ? 6 : step is 1 or 2 or 10 ? 2 : 5;
        dc.PushClip(new RectangleGeometry(new Rect(Head, 0, Math.Max(0, w - Head), Ruler)));
        for (long k = (long)Math.Floor(_left / step); k * step <= Time(w); k++)
        {
            double x = Math.Round(X(k * step)) + 0.5;
            dc.DrawLine(line, new Point(x, Ruler - 9), new Point(x, Ruler));
            Write(dc, step < 0.45 ? StudioViewModel.Clock(k * step, false) + "+" + Math.Round(k * step % 1 * fps).ToString(CultureInfo.InvariantCulture) : StudioViewModel.Clock(k * step, step < 1), x + 3, 1, 16, 70, muted: true);
            for (int p = 1; p < parts; p++) { double at = Math.Round(X((k + p / (double)parts) * step)) + 0.5; dc.DrawLine(line, new Point(at, Ruler - 4), new Point(at, Ruler)); }
        }
        foreach (var m in tracks.Items.Where(x => x.Track == StudioTrack.Markers))
        {
            double x = Math.Round(X(m.Start));
            var flag = new StreamGeometry();
            using (var g = flag.Open()) { g.BeginFigure(new Point(x, 3), true, true); g.LineTo(new Point(x + 9, 7), true, false); g.LineTo(new Point(x, 11), true, false); }
            flag.Freeze();
            bool chosen = Same(m, _vm.Selected);
            dc.DrawGeometry(Tint(ColourOf(StudioTrack.Markers), 255), chosen ? new Pen(Ink, 1.5) : null, flag);
            dc.DrawLine(new Pen(Tint(ColourOf(StudioTrack.Markers), 255), 1), new Point(x + 0.5, 3), new Point(x + 0.5, Ruler));
        }
        dc.Pop();
    }

    private void Draw(DrawingContext dc, StudioItem item, double y, double height)
    {
        var colour = ColourOf(item.Track);
        double x = X(item.Start), wide = Math.Max(2, (item.End - item.Start) * _scale);
        bool chosen = item.Track == StudioTrack.Scenes ? item.Scene > 0 && item.Scene == _vm!.Scene_ : Same(item, _vm!.Selected);
        if (item.Track == StudioTrack.Words)
        {
            // Words stand as text when there is room, and as small bars when not.
            var box = new Rect(x + 0.5, y + 1, Math.Max(1, wide - 1), height - 2);
            dc.DrawRoundedRectangle(chosen ? Tint(((SolidColorBrush)Accent).Color, 90) : Tint(colour, 34), chosen ? new Pen(Accent, 1.5) : null, box, 3, 3);
            var text = Text(item.Text);
            text.MaxTextWidth = 0;
            if (text.Width <= wide - 3 || wide > 30) Write(dc, item.Text, x + 3, y, height, wide - 4);
            return;
        }
        // A moment in time is a mark with its name beside it.
        bool moment = wide < 7 && item.Track is not StudioTrack.Scenes;
        var rect = moment ? new Rect(x, y + 1.5, Math.Max(4, wide), height - 3) : new Rect(x + 1, y + 1.5, Math.Max(1.5, wide - 2), height - 3);
        dc.DrawRoundedRectangle(Tint(colour, chosen ? (byte)110 : (byte)62), new Pen(chosen ? Accent : Tint(colour, 210), chosen ? 2 : 1), rect, 4, 4);
        double left = Math.Max(rect.Left, Head) + 5, room = rect.Right - left - 4;
        if (item.Track == StudioTrack.Scenes)
        {
            // A small picture of the scene at its start.
            var card = _vm!.Cards.FirstOrDefault(c => c.Place == item.Place);
            if (card?.Picture is { } picture && rect.Width > 74)
            {
                double ph = rect.Height - 6, pw = ph * picture.Width / Math.Max(1, picture.Height);
                dc.DrawImage(picture, new Rect(rect.Left + 3, rect.Top + 3, pw, ph));
                left = Math.Max(rect.Left + pw + 9, Head + 5);
                room = rect.Right - left - 4;
            }
            Write(dc, item.Scene > 0 ? $"{item.Scene}. {item.Text}" : item.Text, left, rect.Top + 3, 17, room, bold: true);
            Write(dc, StudioViewModel.Clock(item.End - item.Start, true), left, rect.Top + 20, 16, room, muted: true);
            return;
        }
        if (moment) { if (_scale > 14) Write(dc, item.Text, rect.Right + 3, y, height, Math.Min(140, Free(item) - 6), muted: true); }
        else Write(dc, item.Text, left, y, height, room);
    }

    /// <summary>How many pixels are free after a short thing, up to the next on its line.</summary>
    private double Free(StudioItem item)
    {
        double next = double.MaxValue;
        foreach (var o in _vm!.Tracks!.Items) if (o.Track == item.Track && o.Row == item.Row && o.Start > item.Start && o.Start < next) next = o.Start;
        return next == double.MaxValue ? 160 : (next - item.End) * _scale;
    }

    private static bool Same(StudioItem a, StudioItem? b) => b is not null && a.Track == b.Track && a.Path == b.Path && a.Word == b.Word && Math.Abs(a.Start - b.Start) < 1e-6;

    private const double PeakSeconds = 0.01;

    /// <summary>The loudest sample of every hundredth of a second.</summary>
    private float[] Peaks(PcmAudio voice)
    {
        if (_peaks.TryGetValue(voice, out var known)) return known;
        int step = Math.Max(1, (int)(voice.SampleRate * PeakSeconds));
        var samples = voice.Samples;   // taken once: a long sound lies in a file
        var made = new float[samples.Length / step + 1];
        for (int k = 0; k < samples.Length; k++) { float v = Math.Abs((int)samples[k]) / 32768f; if (v > made[k / step]) made[k / step] = v; }
        return _peaks[voice] = made;
    }

    private void DrawVoices(DrawingContext dc, double y, double height, double from, double to)
    {
        if (_vm?.Laid is not { } t) return;
        var fill = Tint(((SolidColorBrush)Accent).Color, 165);
        double middle = y + height / 2;
        foreach (var (place, voice) in _vm.Voices)
        {
            if (place >= t.Starts.Count) continue;
            double start = t.Starts[place] + t.VoiceStart(place), seconds = voice.Seconds;
            if (start > to || start + seconds < from) continue;
            var peaks = Peaks(voice);
            double x0 = Math.Max(Head, X(start)), x1 = Math.Min(ActualWidth, X(start + seconds));
            var shape = new StreamGeometry();
            using (var g = shape.Open())
            {
                var under = new List<Point>();
                g.BeginFigure(new Point(x0, middle), true, true);
                for (double x = x0; x <= x1; x += 1)
                {
                    int a = Math.Clamp((int)((Time(x) - start) / PeakSeconds), 0, peaks.Length - 1), b = Math.Clamp((int)((Time(x + 1) - start) / PeakSeconds), a, peaks.Length - 1);
                    float loud = 0;
                    for (int k = a; k <= b; k++) if (peaks[k] > loud) loud = peaks[k];
                    double tall = Math.Max(0.5, Math.Sqrt(loud) * (height / 2 - 2));
                    g.LineTo(new Point(x, middle - tall), true, false);
                    under.Add(new Point(x, middle + tall));
                }
                under.Reverse();
                g.PolyLineTo(under, true, false);
            }
            shape.Freeze();
            dc.DrawGeometry(fill, null, shape);
        }
    }

    /// <summary>The playhead, the marks, and the shadow of what is dragged: drawn apart, as they move all the time.</summary>
    private void DrawHead()
    {
        using var dc = _head.RenderOpen();
        if (_vm is not { Tracks: not null } vm) return;
        double w = ActualWidth, h = ActualHeight;
        dc.PushClip(new RectangleGeometry(new Rect(Head, 0, Math.Max(0, w - Head), h)));
        var s = vm.Shuttle;
        if (s.HasMarks)
        {
            var (from, to) = s.Marked;
            var shade = new SolidColorBrush(Color.FromArgb(70, 0, 0, 0));
            if (X(from) > Head) dc.DrawRectangle(shade, null, new Rect(Head, Ruler, X(from) - Head, Math.Max(0, h - Ruler)));
            if (X(to) < w) dc.DrawRectangle(shade, null, new Rect(Math.Max(Head, X(to)), Ruler, Math.Max(0, w - Math.Max(Head, X(to))), Math.Max(0, h - Ruler)));
            dc.DrawRectangle(Accent, null, new Rect(Math.Max(Head, X(from)), Ruler - 4, Math.Max(0, Math.Min(w, X(to)) - Math.Max(Head, X(from))), 4));
        }
        if (_moving && _held is { } item) DrawShadow(dc, item, h);
        double x = Math.Round(X(s.At)) + 0.5;
        var red = new SolidColorBrush(Color.FromRgb(0xE8, 0x4B, 0x3C));
        dc.DrawLine(new Pen(red, 1.5), new Point(x, 0), new Point(x, h));
        var tip = new StreamGeometry();
        using (var g = tip.Open()) { g.BeginFigure(new Point(x - 6, 0), true, true); g.LineTo(new Point(x + 6, 0), true, false); g.LineTo(new Point(x + 6, 8), true, false); g.LineTo(new Point(x, 14), true, false); g.LineTo(new Point(x - 6, 8), true, false); }
        dc.DrawGeometry(red, null, tip);
        dc.Pop();
    }

    private void DrawShadow(DrawingContext dc, StudioItem item, double h)
    {
        var lane = _lanes.FirstOrDefault(l => l.Track == item.Track);
        double y = item.Track == StudioTrack.Markers ? 0 : lane.Y - _top + item.Row * lane.Row, tall = item.Track == StudioTrack.Markers ? Ruler : lane.Row;
        double from = item.Start, to = item.End;
        if (_grip == Grip.Move || _grip == Grip.Trim && _vm!.Tool is TrimTool.Slide) (from, to) = (from + _by, to + _by);
        else if (_grip is Grip.Stretch or Grip.Trim && _vm!.Tool is not TrimTool.Slip) to += _by;
        var box = new Rect(X(from), y + 1, Math.Max(3, (to - from) * _scale), Math.Max(3, tall - 2));
        dc.DrawRoundedRectangle(Tint(((SolidColorBrush)Accent).Color, 80), new Pen(Accent, 1.5) { DashStyle = DashStyles.Dash }, box, 4, 4);
        if (!double.IsNaN(_snapped)) dc.DrawLine(new Pen(Accent, 1), new Point(Math.Round(X(_snapped)) + 0.5, Ruler), new Point(Math.Round(X(_snapped)) + 0.5, h));
        string told = _grip == Grip.Move ? StudioViewModel.Clock(from, true) : _grip == Grip.Stretch ? T($"{to - from:0.00} s") : T($"{_by:+0.00;-0.00} s");
        var text = Text(told, bold: true);
        text.MaxTextWidth = 200;
        double tx = Math.Clamp(_grip == Grip.Move ? box.Left : box.Right - text.Width, Head + 2, Math.Max(Head + 2, ActualWidth - text.Width - 10)), ty = Math.Max(Ruler + 1, box.Top - 20);
        dc.DrawRoundedRectangle(Header, new Pen(Accent, 1), new Rect(tx - 4, ty, text.Width + 8, 18), 3, 3);
        dc.DrawText(text, new Point(tx, ty + 1));
    }

    // ------------------------------------------------------------------ the mouse

    /// <summary>What is at a point: the smallest thing there, so that a mark on a long bar can be reached.</summary>
    internal StudioItem? At(Point p)
    {
        if (_vm?.Tracks is not { } t || p.X < Head) return null;
        if (p.Y < Ruler) return t.Items.LastOrDefault(m => m.Track == StudioTrack.Markers && p.X >= X(m.Start) - 3 && p.X <= X(m.Start) + 10);
        var lane = _lanes.FirstOrDefault(l => l.Track is not null && p.Y + _top >= l.Y && p.Y + _top < l.Y + l.Height);
        if (lane.Track is null) return null;
        int row = (int)((p.Y + _top - lane.Y) / lane.Row);
        double at = Time(p.X), slack = 3 / _scale;
        return t.Items.Where(x => x.Track == lane.Track && x.Row == row && at >= x.Start - slack && at <= Math.Max(x.End, x.Start + 6 / _scale) + slack).OrderBy(x => x.End - x.Start).FirstOrDefault();
    }

    private static string Told(StudioItem x) =>
        (x.Track switch
        {
            StudioTrack.Scenes when x.Scene > 0 => T($"Scene {x.Scene}: {x.Text}"),
            StudioTrack.Words or StudioTrack.Scenes => x.Text,
            StudioTrack.Happens => T($"Step: {x.Text}"),
            StudioTrack.Elements => T($"Element: {x.Text}"),
            StudioTrack.Overlays => T($"Overlay: {x.Text}"),
            StudioTrack.Sounds => T($"Sound: {x.Text}"),
            StudioTrack.Music => T($"Music: {x.Text}"),
            _ => T($"Marker: {x.Text}"),
        }) + "\n" +
        StudioViewModel.Clock(x.Start, true) + (x.End > x.Start + 0.05 ? T($" to {StudioViewModel.Clock(x.End, true)} ({x.End - x.Start:0.0} s)") : "") + (x.Follows is { } f ? "\n" + f : "") +
        (x.Track == StudioTrack.Scenes && x.Scene == 0 ? T("\nClickTrail adds this card by itself.") : "");

    /// <summary>What a drag that starts here would do.</summary>
    private Grip GripAt(Point p, out StudioItem? item)
    {
        item = At(p);
        if (_vm is null || p.X < Head) return Grip.None;
        if (item is null) return Grip.Scrub;
        bool end = X(item.End) - p.X < Near && item.End > item.Start + 8 / _scale;
        switch (_vm.Tool)
        {
            case TrimTool.Ripple when item is { Track: StudioTrack.Scenes, Scene: > 0 }: return Grip.Trim;
            case TrimTool.Slide when item is { Track: StudioTrack.Scenes, Scene: > 0 }: return Grip.Trim;
            case TrimTool.Slip when item is { Track: StudioTrack.Elements, Path: not null }: return Grip.Trim;
            case TrimTool.Roll when item.Track == StudioTrack.Scenes:
                // The cut that is nearer: the scene before it is the one that is held.
                int before = item.Place - 1;
                if (p.X - X(item.Start) < X(item.End) - p.X) item = _vm.Tracks!.Items.FirstOrDefault(x => x.Track == StudioTrack.Scenes && x.Place == before);
                return item is { Scene: > 0 } ? Grip.Trim : Grip.None;
        }
        return end && item.CanStretch ? Grip.Stretch : item.CanMove ? Grip.Move : Grip.None;
    }

    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); Over(e.GetPosition(this)); }

    /// <summary>The mouse is here: shows what it could take hold of, or moves the shadow of what it holds.</summary>
    internal void Over(Point p)
    {
        if (_grip == Grip.None)
        {
            var over = At(p);
            var grip = GripAt(p, out _);
            Cursor = grip switch { Grip.Stretch => Cursors.SizeWE, Grip.Trim => _vm!.Tool == TrimTool.Slide ? Cursors.SizeAll : Cursors.SizeWE, Grip.Move => Cursors.Hand, _ => Cursors.Arrow };
            if (over != _over) { _over = over; _tip.IsOpen = false; _hover.Stop(); if (over is not null) _hover.Start(); }
            return;
        }
        if (_vm is null) return;
        if (_grip == Grip.Scrub) { _vm.JumpTo(Math.Max(0, Time(p.X))); if (p.X > ActualWidth - 8) Left += 0.02 * Seen; else if (p.X < Head + 8) Left -= 0.02 * Seen; return; }
        if (!_moving && Math.Abs(p.X - _from.X) < Threshold) return;
        _moving = true;
        double by = (p.X - _from.X) / _scale;
        _snapped = double.NaN;
        // Held with Shift nothing snaps.
        if (_held is { } item && _vm.Snaps && !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) && !(_grip == Grip.Move && item.Track == StudioTrack.Scenes) && _vm.Tool != TrimTool.Slip)
        {
            double moved = _grip == Grip.Move ? item.Start : item.End;
            double to = Snap.To(moved + by, _vm.Tracks!.Snaps(item, _vm.Shuttle.At), 8 / _scale, _vm.Shuttle.Fps, out bool on);
            if (on) _snapped = to;
            by = to - moved;
        }
        if (_grip == Grip.Move && _held is { } h) by = Math.Max(by, -h.Start);
        if (_grip is Grip.Stretch && _held is { } s) by = Math.Max(by, s.Start - s.End + 0.05);
        _by = by;
        DrawHead();
    }

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        if (e.ChangedButton is not (MouseButton.Left or MouseButton.Right)) return;
        Down(e.GetPosition(this), e.ChangedButton == MouseButton.Right, e.ClickCount);
        e.Handled = e.ChangedButton == MouseButton.Left;
    }

    /// <summary>The mouse was pressed here: what is there is selected and taken hold of; beside everything the playhead comes.</summary>
    internal void Down(Point p, bool right = false, int clicks = 1)
    {
        _tip.IsOpen = false;
        _hover.Stop();
        if (_vm is null || p.X < Head) return;
        var grip = GripAt(p, out var item);
        // The trim tools hold the scene whose end moves; what is under the mouse is what is selected.
        var under = At(p);
        if (right) { if (under is not null) _vm.Select(under); return; }
        if (under is null) _vm.Select(null);
        else if (under.Track == StudioTrack.Scenes) _vm.SelectScene(under.Scene, false);
        else _vm.Select(under);
        if (clicks == 2 && under is not null)
        {
            _vm.JumpInto(under.Start);
            // What was drawn by hand opens where it is drawn.
            if (_vm.HasDrawing && _vm.Actions["draw"].CanExecute()) _vm.Actions["draw"].Execute();
            return;
        }
        (_grip, _held, _from, _by, _moving, _snapped) = (grip, item, p, 0, false, double.NaN);
        if (_grip == Grip.None) return;
        CaptureMouse();
        if (_grip == Grip.Scrub) _vm.JumpTo(Math.Max(0, Time(p.X)));
    }

    protected override void OnMouseUp(MouseButtonEventArgs e) { base.OnMouseUp(e); if (e.ChangedButton == MouseButton.Left) Up(e.GetPosition(this)); }

    /// <summary>The mouse was let go: now the video changes.</summary>
    internal void Up(Point p)
    {
        if (_grip == Grip.None) return;
        var (grip, item, by, moved) = (_grip, _held, _by, _moving);
        Cancel();
        if (_vm is null || !moved || item is null || Math.Abs(by) < 0.0005) return;
        switch (grip)
        {
            case Grip.Move: _vm.MoveItem(item, item.Track == StudioTrack.Scenes ? Time(p.X) : item.Start + by); break;
            case Grip.Stretch: _vm.StretchItem(item, item.End + by); break;
            case Grip.Trim: _vm.Trim(_vm.Tool, item, by); break;
        }
    }

    /// <summary>True while something is dragged; Esc puts it back.</summary>
    public bool IsDragging => _grip is not (Grip.None or Grip.Scrub) && _moving;

    public void Cancel()
    {
        (_grip, _held, _moving, _by, _snapped) = (Grip.None, null, false, 0, double.NaN);
        if (IsMouseCaptured) ReleaseMouseCapture();
        DrawHead();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e) { base.OnLostMouseCapture(e); if (_grip != Grip.None) Cancel(); }

    protected override void OnMouseLeave(MouseEventArgs e) { base.OnMouseLeave(e); _over = null; _hover.Stop(); _tip.IsOpen = false; }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        e.Handled = true;
        _tip.IsOpen = false;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) { var p = e.GetPosition(this); double x = Math.Max(Head, p.X); Zoom(Math.Pow(1.2, e.Delta / 120.0), Time(x), x); }
        else if (TopMost > 0 && !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) Top -= e.Delta / 120.0 * 22;
        else Left -= e.Delta / 120.0 * 0.12 * Seen;
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed class Peer(TimelineView view) : FrameworkElementAutomationPeer(view)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Custom;
        protected override string GetLocalizedControlTypeCore() => T("timeline");
        protected override string GetClassNameCore() => nameof(TimelineView);
        protected override string GetNameCore() => view._vm is not { } vm ? T("Timeline") : vm.HasSelected ? T($"Timeline. Selected: {vm.SelectedText}") : T($"Timeline. {vm.SceneHeading}");
        protected override bool IsKeyboardFocusableCore() => true;
    }
}
