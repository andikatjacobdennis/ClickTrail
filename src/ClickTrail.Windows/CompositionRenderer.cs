using System.Collections.Concurrent;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Model;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>
/// Draws the frames of a <see cref="VideoComposition"/> layer by layer on its own STA thread: the background, the
/// framed screen with its camera move, image overlays (boxes, highlights, spotlights, blur, arrows, ripples, the
/// pointer), screen overlays (text, call-outs, key badges, the caption bar), title and code cards, transitions, and
/// the brand and progress bar on top. Sizes are designed for 1080 lines and scaled to the canvas.
/// </summary>
public sealed partial class CompositionRenderer : IDisposable
{
    private readonly CompositionTimeline _timeline;
    private readonly IReadOnlyDictionary<int, string> _screenshots;
    private readonly IReadOnlyDictionary<int, PixelPoint?> _clicks;
    private readonly BlockingCollection<Action> _work = new();
    private readonly Thread _thread;
    private readonly Dictionary<string, BitmapSource?> _images = new(StringComparer.OrdinalIgnoreCase);
    private RenderTargetBitmap? _target;
    private readonly bool _poster;
    private readonly int _width, _height;

    private static readonly FontFamily Ui = new("Segoe UI");
    private static readonly FontFamily Mono = new("Cascadia Mono, Consolas, Courier New");
    private static readonly Typeface Regular = new(Ui, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    private static readonly Typeface SemiBold = new(Ui, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private static readonly Typeface Bold = new(Ui, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
    private static readonly Typeface Code = new(Mono, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

    /// <param name="screenshots">Screenshot files by step number.</param>
    /// <param name="clicks">Where each step's click is in its screenshot (for zooms to the click).</param>
    /// <param name="poster">Draw cards larger, for a thumbnail.</param>
    public CompositionRenderer(CompositionTimeline timeline, IReadOnlyDictionary<int, string> screenshots, IReadOnlyDictionary<int, PixelPoint?> clicks,
        bool poster = false)
    {
        _poster = poster;
        _timeline = timeline;
        _screenshots = screenshots;
        _clicks = clicks;
        (_width, _height) = timeline.Composition.Size;
        _thread = new Thread(() => { foreach (var a in _work.GetConsumingEnumerable()) a(); }) { IsBackground = true, Name = "ClickTrail composition renderer" };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
    }

    public int Width => _width;
    public int Height => _height;

    public Task<byte[]> RenderAsync(int frame)
    {
        var tcs = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        _work.Add(() =>
        {
            try { tcs.SetResult(Render(frame / (double)_timeline.Composition.Canvas.Fps)); }
            catch (Exception ex) { tcs.SetException(ex); }
        });
        return tcs.Task;
    }

    public void Dispose()
    {
        _work.CompleteAdding();
        _thread.Join(TimeSpan.FromSeconds(5));
    }

    // ------------------------------------------------------------------ frame

    private VideoComposition C => _timeline.Composition;
    private double U => _height / 1080.0;
    private Color Accent => ColourOf(C.Brand.Accent, Color.FromRgb(0xF5, 0xC2, 0x3D));

    internal byte[] Render(double time)
    {
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        using (var dc = visual.RenderOpen())
        {
            DrawBackground(dc);
            var (scene, local) = _timeline.At(time);
            var s = C.Scenes[scene];
            double t = Math.Min(1, local / Math.Max(0.05, C.Canvas.TransitionSeconds));
            if (scene > 0 && s.Transition != TransitionKind.Cut && t < 1)
            {
                double e = VideoPlan.Ease(t);
                int prev = scene - 1;
                double prevLocal = _timeline.Lengths[prev];
                switch (s.Transition)
                {
                    case TransitionKind.Slide:
                        dc.PushTransform(new TranslateTransform(-_width * e, 0));
                        DrawScene(dc, prev, prevLocal);
                        dc.Pop();
                        dc.PushTransform(new TranslateTransform(_width * (1 - e), 0));
                        DrawScene(dc, scene, local);
                        dc.Pop();
                        break;
                    case TransitionKind.Zoom:
                        dc.PushOpacity(1 - e);
                        DrawScene(dc, prev, prevLocal);
                        dc.Pop();
                        double k = 1.12 - 0.12 * e;
                        dc.PushTransform(new ScaleTransform(k, k, _width / 2.0, _height / 2.0));
                        dc.PushOpacity(e);
                        DrawScene(dc, scene, local);
                        dc.Pop();
                        dc.Pop();
                        break;
                    case TransitionKind.Wipe:
                        // A band of the accent colour sweeps across: the new scene behind it, the old one ahead of it.
                        double band = _width * 0.12;
                        double x = -band + (_width + 2 * band) * e;
                        dc.PushClip(new RectangleGeometry(new Rect(Math.Max(0, x), 0, _width, _height)));
                        DrawScene(dc, prev, prevLocal);
                        dc.Pop();
                        dc.PushClip(new RectangleGeometry(new Rect(0, 0, Math.Max(0, x), _height)));
                        DrawBackground(dc);
                        DrawScene(dc, scene, local);
                        dc.Pop();
                        dc.DrawRectangle(new SolidColorBrush(Accent), null, new Rect(x - band / 2, 0, band / 2, _height));
                        dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(0x80, Accent.R, Accent.G, Accent.B)), null, new Rect(x - band, 0, band / 2, _height));
                        break;
                    default:
                        DrawScene(dc, prev, prevLocal);
                        dc.PushOpacity(e);
                        DrawScene(dc, scene, local);
                        dc.Pop();
                        break;
                }
            }
            else
            {
                DrawScene(dc, scene, local);
            }
            DrawBrand(dc);
            if (C.Canvas.ProgressBar && _timeline.Duration > 0)
            {
                double bar = 6 * U;
                dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)), null, new Rect(0, _height - bar, _width, bar));
                dc.DrawRectangle(new SolidColorBrush(Accent), null, new Rect(0, _height - bar, _width * Math.Clamp(time / _timeline.Duration, 0, 1), bar));
            }
        }
        if (_target is null) _target = new RenderTargetBitmap(_width, _height, 96, 96, PixelFormats.Pbgra32);
        else _target.Clear();
        _target.Render(visual);
        var pixels = new byte[_width * _height * 4];
        _target.CopyPixels(pixels, _width * 4, 0);
        return pixels;
    }

    private void DrawBackground(DrawingContext dc)
    {
        var top = ColourOf(C.Canvas.Background, Color.FromRgb(0x1E, 0x29, 0x3B));
        Brush brush = C.Canvas.Background2 is { } b2 && Colour.Parse(b2) is not null
            ? new LinearGradientBrush(top, ColourOf(b2, top), 90)
            : new SolidColorBrush(top);
        dc.DrawRectangle(brush, null, new Rect(0, 0, _width, _height));
    }

    private void DrawScene(DrawingContext dc, int index, double local)
    {
        var s = C.Scenes[index];
        switch (s.Kind)
        {
            case SceneKind.Card:
                DrawCard(dc, s, local);
                break;
            case SceneKind.Code:
                DrawCode(dc, index, s, local);
                break;
            case SceneKind.Diagram:
                DrawDiagram(dc, s, local);
                break;
            default:
                var image = s.Kind == SceneKind.Step
                    ? (s.Step is { } n && _screenshots.TryGetValue(n, out var path) ? Image(path) : null)
                    : Image(s.Image);
                if (image is null) DrawCard(dc, new Scene { Title = s.Caption ?? s.Title ?? "", Subtitle = s.Subtitle }, local);
                else DrawScreen(dc, index, s, image, local);
                break;
        }
        foreach (var o in s.Overlays.Where(o => o.Type is OverlayType.Text or OverlayType.Keys))
        {
            double a = _timeline.OverlayOpacity(index, o, local);
            if (a <= 0) continue;
            dc.PushOpacity(a);
            if (o.Type == OverlayType.Keys) DrawKeys(dc, o.Text ?? "");
            else DrawBanner(dc, o, null);
            dc.Pop();
        }
        if (s.Caption is { Length: > 0 } caption && s.Kind != SceneKind.Card)
        {
            double a = Math.Clamp(local / 0.3, 0, 1) * Math.Clamp((_timeline.Lengths[index] - local) / 0.3, 0, 1);
            dc.PushOpacity(a);
            DrawCaption(dc, caption);
            dc.Pop();
        }
    }

    // ------------------------------------------------------------------ the framed screen

    private Rect ContentArea()
    {
        double pad = Math.Clamp(C.Canvas.Padding, 0, 0.3);
        return new Rect(_width * pad, _height * pad, _width * (1 - 2 * pad), _height * (1 - 2 * pad));
    }

    private void DrawScreen(DrawingContext dc, int index, Scene s, BitmapSource image, double local)
    {
        var area = ContentArea();
        var (x, y, w, h) = VideoPlan.Letterbox(image.PixelWidth, image.PixelHeight, (int)area.Width, (int)area.Height);
        var screen = new Rect(area.X + x, area.Y + y, w, h);
        double radius = C.Canvas.Padding > 0 ? C.Canvas.CornerRadius * U : 0;
        if (C.Canvas.Shadow && C.Canvas.Padding > 0)
        {
            for (int i = 1; i <= 8; i++)
            {
                var r = screen;
                r.Inflate(i * 3 * U, i * 3 * U);
                r.Offset(0, i * 1.5 * U);
                dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(12, 0, 0, 0)), null, r, radius + i * 3 * U, radius + i * 3 * U);
            }
        }
        PixelPoint? click = s.Step is { } n && _clicks.TryGetValue(n, out var c) ? c : null;
        var view = _timeline.Camera(index, local, image.PixelWidth, image.PixelHeight, click);
        double scale = screen.Width / view.Width;
        Point Map(double px, double py) => new(screen.X + (px - view.X) * scale, screen.Y + (py - view.Y) * scale);

        dc.PushClip(new RectangleGeometry(screen, radius, radius));
        dc.DrawImage(image, new Rect(screen.X - view.X * scale, screen.Y - view.Y * scale, image.PixelWidth * scale, image.PixelHeight * scale));

        // Image overlays, in the order given, following the camera.
        foreach (var o in s.Overlays)
        {
            double a = _timeline.OverlayOpacity(index, o, local);
            if (a <= 0) continue;
            var accent = ColourOf(o.Color, Accent);
            double ox = o.X ?? 0, oy = o.Y ?? 0;
            var rect = new Rect(Map(ox, oy), Map(ox + (o.Width ?? 0), oy + (o.Height ?? 0)));
            switch (o.Type)
            {
                case OverlayType.Box:
                    dc.PushOpacity(a);
                    var glow = rect;
                    glow.Inflate(4 * U, 4 * U);
                    dc.DrawRoundedRectangle(null, new Pen(new SolidColorBrush(Color.FromArgb(0x55, accent.R, accent.G, accent.B)), 10 * U), glow, 10 * U, 10 * U);
                    dc.DrawRoundedRectangle(null, new Pen(new SolidColorBrush(accent), 5 * U), rect, 8 * U, 8 * U);
                    dc.Pop();
                    break;
                case OverlayType.Highlight:
                    dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb((byte)(80 * a), accent.R, accent.G, accent.B)), null, rect, 6 * U, 6 * U);
                    break;
                case OverlayType.Spotlight:
                    var hole = rect;
                    hole.Inflate(10 * U, 10 * U);
                    var shade = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(screen), new RectangleGeometry(hole, 14 * U, 14 * U));
                    dc.DrawGeometry(new SolidColorBrush(Color.FromArgb((byte)(150 * a), 0, 0, 0)), null, shade);
                    break;
                case OverlayType.Blur:
                    if (Pixelated(image, ox, oy, o.Width ?? 0, o.Height ?? 0) is { } pix)
                    {
                        var group = new DrawingGroup();
                        RenderOptions.SetBitmapScalingMode(group, BitmapScalingMode.NearestNeighbor);
                        using (var g = group.Open()) g.DrawImage(pix, rect);
                        dc.PushOpacity(a);
                        dc.DrawDrawing(group);
                        dc.Pop();
                    }
                    break;
                case OverlayType.Arrow when o.ToX is { } tx && o.ToY is { } ty:
                    double grow = Math.Clamp((local - o.Start) / 0.35, 0, 1);
                    var tail = Map(ox, oy);
                    var tip = Map(tx, ty);
                    var end = new Point(tail.X + (tip.X - tail.X) * VideoPlan.Ease(grow), tail.Y + (tip.Y - tail.Y) * VideoPlan.Ease(grow));
                    dc.PushOpacity(a);
                    DrawArrow(dc, tail, end, accent);
                    dc.Pop();
                    break;
                case OverlayType.Ripple:
                    double span = Math.Max(0.2, (o.End ?? _timeline.Lengths[index]) - o.Start);
                    double r = Math.Clamp((local - o.Start) / span, 0, 1);
                    if (r is > 0 and < 1)
                    {
                        var at = Map(ox, oy);
                        dc.DrawEllipse(null, new Pen(new SolidColorBrush(Color.FromArgb((byte)(230 * (1 - r)), accent.R, accent.G, accent.B)), 6 * U), at, (14 + 70 * r) * U, (14 + 70 * r) * U);
                        dc.DrawEllipse(new SolidColorBrush(Color.FromArgb((byte)(170 * (1 - r)), accent.R, accent.G, accent.B)), null, at, 11 * U, 11 * U);
                    }
                    break;
            }
        }
        dc.Pop();
        double frame = 1.5 * U;
        if (C.Canvas.Padding > 0)
            dc.DrawRoundedRectangle(null, new Pen(new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)), frame), screen, radius, radius);

        // The pointer and call-outs sit above the screen (call-outs may reach past its edge).
        foreach (var o in s.Overlays.Where(o => o.Type is OverlayType.Pointer or OverlayType.Callout))
        {
            double a = _timeline.OverlayOpacity(index, o, local);
            if (a <= 0) continue;
            if (o.Type == OverlayType.Pointer)
            {
                double moveEnd = Math.Max(o.Start + 0.1, (o.End ?? _timeline.Lengths[index]) - 0.3);
                double p = VideoPlan.Ease(Math.Clamp((local - o.Start) / (moveEnd - o.Start), 0, 1));
                double px = (o.X ?? 0) + ((o.ToX ?? o.X ?? 0) - (o.X ?? 0)) * p;
                double py = (o.Y ?? 0) + ((o.ToY ?? o.Y ?? 0) - (o.Y ?? 0)) * p;
                bool pressed = local > moveEnd && local < moveEnd + 0.15;
                dc.PushOpacity(a);
                DrawPointer(dc, Map(px, py), pressed ? 0.85 : 1);
                dc.Pop();
            }
            else
            {
                dc.PushOpacity(a);
                DrawCallout(dc, Map(o.X ?? 0, o.Y ?? 0), o.Text ?? "", ColourOf(o.Color, Accent));
                dc.Pop();
            }
        }
    }

    private BitmapSource? Pixelated(BitmapSource image, double x, double y, double w, double h)
    {
        var r = new Int32Rect((int)Math.Max(0, x), (int)Math.Max(0, y), 0, 0);
        r.Width = (int)Math.Min(image.PixelWidth - r.X, w);
        r.Height = (int)Math.Min(image.PixelHeight - r.Y, h);
        if (r.Width < 2 || r.Height < 2) return null;
        var crop = new CroppedBitmap(image, r);
        double k = Math.Max(1.0 / Math.Max(r.Width, r.Height), 1.0 / 14); // blocks of about 14 pixels
        var small = new TransformedBitmap(crop, new ScaleTransform(Math.Max(k, 2.0 / r.Width), Math.Max(k, 2.0 / r.Height)));
        small.Freeze();
        return small;
    }

    // ------------------------------------------------------------------ overlays drawn in frame space

    private void DrawArrow(DrawingContext dc, Point tail, Point tip, Color colour)
    {
        var d = tip - tail;
        if (d.Length < 2) return;
        d.Normalize();
        var side = new Vector(-d.Y, d.X);
        double head = 26 * U;
        var basePoint = tip - d * head;
        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            g.BeginFigure(tip, true, true);
            g.LineTo(basePoint + side * head * 0.55, true, true);
            g.LineTo(basePoint - side * head * 0.55, true, true);
        }
        var outline = new Pen(Brushes.White, 12 * U) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        var line = new Pen(new SolidColorBrush(colour), 6 * U) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        dc.DrawLine(outline, tail, basePoint);
        dc.DrawGeometry(Brushes.White, new Pen(Brushes.White, 6 * U) { LineJoin = PenLineJoin.Round }, geometry);
        dc.DrawLine(line, tail, basePoint);
        dc.DrawGeometry(new SolidColorBrush(colour), null, geometry);
    }

    /// <summary>A pointer arrow (white with a dark outline), its tip at <paramref name="tip"/>.</summary>
    private void DrawPointer(DrawingContext dc, Point tip, double scale)
    {
        double k = 1.6 * U * scale;
        var pts = new[] { (0, 0), (0, 25), (6, 19.5), (10.5, 29.5), (14.5, 27.7), (10.2, 18), (18, 18) };
        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            g.BeginFigure(new Point(tip.X, tip.Y), true, true);
            foreach (var (px, py) in pts.Skip(1)) g.LineTo(new Point(tip.X + px * k, tip.Y + py * k), true, true);
        }
        var shadow = geometry.Clone();
        shadow.Transform = new TranslateTransform(2 * U, 3 * U);
        dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(0x50, 0, 0, 0)), null, shadow);
        dc.DrawGeometry(Brushes.White, new Pen(new SolidColorBrush(Color.FromRgb(0x11, 0x11, 0x11)), 1.6 * U) { LineJoin = PenLineJoin.Round }, geometry);
    }

    private void DrawCallout(DrawingContext dc, Point at, string text, Color colour)
    {
        var t = Text(text, 30 * U, Brushes.White, SemiBold, _width * 0.35, 3);
        double pad = 16 * U;
        var box = new Rect(at.X + 36 * U, at.Y - t.Height - pad * 2 - 30 * U, t.Width + pad * 2, t.Height + pad * 1.6);
        if (box.Right > _width - 20 * U) box.X = at.X - 36 * U - box.Width;
        if (box.Top < 20 * U) box.Y = at.Y + 30 * U;
        var anchor = new Point(box.X < at.X ? box.Right : box.X, box.Y + box.Height / 2);
        dc.DrawLine(new Pen(new SolidColorBrush(colour), 3 * U), at, anchor);
        dc.DrawEllipse(new SolidColorBrush(colour), new Pen(Brushes.White, 2.5 * U), at, 8 * U, 8 * U);
        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0xEE, 0x11, 0x18, 0x27)), new Pen(new SolidColorBrush(colour), 2.5 * U), box, 12 * U, 12 * U);
        dc.DrawText(t, new Point(box.X + pad, box.Y + pad * 0.8));
    }

    private void DrawBanner(DrawingContext dc, Overlay o, Point? at)
    {
        var t = Text(o.Text ?? "", 40 * U, Brushes.White, Bold, _width * 0.7, 3);
        double pad = 22 * U;
        double w = t.Width + pad * 2 + 8 * U, h = t.Height + pad * 1.4;
        double x = (_width - w) / 2;
        double y = o.Place switch
        {
            TextPlace.Center => (_height - h) / 2,
            TextPlace.Bottom => _height - h - 140 * U,
            _ => 48 * U,
        };
        if (at is { } p) (x, y) = (p.X, p.Y);
        var box = new Rect(x, y, w, h);
        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0xE6, 0x0B, 0x11, 0x1C)), null, box, 14 * U, 14 * U);
        dc.DrawRectangle(new SolidColorBrush(ColourOf(o.Color, Accent)), null, new Rect(box.X, box.Y + 10 * U, 6 * U, box.Height - 20 * U));
        dc.DrawText(t, new Point(box.X + pad + 8 * U, box.Y + pad * 0.7));
    }

    private void DrawKeys(DrawingContext dc, string chord)
    {
        var keys = chord.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var texts = keys.Select(k => Text(k, 38 * U, new SolidColorBrush(Color.FromRgb(0x11, 0x18, 0x27)), Bold, _width * 0.3, 1)).ToList();
        double pad = 18 * U, gap = 40 * U;
        double total = texts.Sum(t => t.Width + pad * 2) + gap * (texts.Count - 1);
        double x = _width - total - 60 * U, y = 50 * U;
        for (int i = 0; i < texts.Count; i++)
        {
            var t = texts[i];
            var cap = new Rect(x, y, t.Width + pad * 2, t.Height + pad);
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0x60, 0, 0, 0)), null, new Rect(cap.X, cap.Y + 5 * U, cap.Width, cap.Height), 10 * U, 10 * U);
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(0xF8, 0xFA, 0xFC)), new Pen(new SolidColorBrush(Color.FromRgb(0xCB, 0xD5, 0xE1)), 2 * U), cap, 10 * U, 10 * U);
            dc.DrawText(t, new Point(cap.X + pad, cap.Y + pad / 2));
            x += cap.Width + gap;
            if (i < texts.Count - 1)
            {
                var plus = Text("+", 34 * U, Brushes.White, Bold, 100, 1);
                dc.DrawText(plus, new Point(x - gap / 2 - plus.Width / 2, y + (cap.Height - plus.Height) / 2));
            }
        }
    }

    private void DrawCaption(DrawingContext dc, string caption)
    {
        if (C.Canvas.CaptionStyle == CaptionStyle.Pill)
        {
            var p = Text(caption, 32 * U, Brushes.White, SemiBold, _width * 0.8, 2);
            double padX = 30 * U, padY = 14 * U;
            var pill = new Rect((_width - p.Width) / 2 - padX - 12 * U, _height - p.Height - padY * 2 - 50 * U, p.Width + padX * 2 + 24 * U, p.Height + padY * 2);
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0xE6, 0x0B, 0x11, 0x1C)), new Pen(new SolidColorBrush(Accent), 2 * U), pill, pill.Height / 2, pill.Height / 2);
            dc.DrawEllipse(new SolidColorBrush(Accent), null, new Point(pill.X + padX * 0.7, pill.Y + pill.Height / 2), 6 * U, 6 * U);
            dc.DrawText(p, new Point(pill.X + padX + 12 * U, pill.Y + padY));
            return;
        }
        if (C.Canvas.CaptionStyle == CaptionStyle.Minimal)
        {
            var m = Text(caption, 36 * U, Brushes.White, Bold, _width * 0.8, 2);
            var at = new Point(_width * 0.06, _height - m.Height - 64 * U);
            var shade = Text(caption, 36 * U, new SolidColorBrush(Color.FromArgb(0xC0, 0, 0, 0)), Bold, _width * 0.8, 2);
            dc.DrawText(shade, new Point(at.X + 2 * U, at.Y + 3 * U));
            dc.DrawText(m, at);
            dc.DrawRectangle(new SolidColorBrush(Accent), null, new Rect(at.X, at.Y + m.Height + 8 * U, Math.Min(m.Width, 120 * U), 5 * U));
            return;
        }
        var t = Text(caption, 34 * U, Brushes.White, SemiBold, _width * 0.8, 2);
        double pad = 22 * U;
        var bar = new Rect(_width * 0.06, _height - t.Height - pad * 1.4 - 54 * U, Math.Min(_width * 0.88, t.Width + pad * 2 + 10 * U), t.Height + pad * 1.4);
        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0xE0, 0x0B, 0x11, 0x1C)), null, bar, 12 * U, 12 * U);
        dc.DrawRectangle(new SolidColorBrush(Accent), null, new Rect(bar.X, bar.Y, 7 * U, bar.Height));
        dc.DrawText(t, new Point(bar.X + pad + 10 * U, bar.Y + pad * 0.7));
    }

    private void DrawBrand(DrawingContext dc)
    {
        if (Image(C.Brand.Logo) is { } logo)
        {
            double h = 64 * U, w = h * logo.PixelWidth / Math.Max(1, logo.PixelHeight);
            var p = CornerPoint(C.Brand.LogoCorner, w, h, 30 * U);
            dc.PushOpacity(0.9);
            dc.DrawImage(logo, new Rect(p.X, p.Y, w, h));
            dc.Pop();
        }
        if (C.Brand.Watermark is { Length: > 0 } mark)
        {
            var t = Text(mark, 24 * U, new SolidColorBrush(Color.FromArgb(0x90, 0xFF, 0xFF, 0xFF)), SemiBold, _width * 0.4, 1);
            var p = CornerPoint(C.Brand.WatermarkCorner, t.Width, t.Height, 26 * U);
            dc.DrawText(t, p);
        }
    }

    private Point CornerPoint(Corner corner, double w, double h, double margin) => corner switch
    {
        Corner.TopLeft => new Point(margin, margin),
        Corner.BottomLeft => new Point(margin, _height - h - margin - 8 * U),
        Corner.BottomRight => new Point(_width - w - margin, _height - h - margin - 8 * U),
        _ => new Point(_width - w - margin, margin),
    };

    // ------------------------------------------------------------------ cards

    /// <summary>Dark text on light backgrounds, white on dark ones.</summary>
    private Brush CardText
    {
        get
        {
            var b = ColourOf(C.Canvas.Background, Colors.Black);
            double luminance = (0.2126 * b.R + 0.7152 * b.G + 0.0722 * b.B) / 255;
            return luminance > 0.6 ? new SolidColorBrush(Color.FromRgb(0x0F, 0x17, 0x2A)) : Brushes.White;
        }
    }

    /// <summary>Dark text on a light colour, white on a dark one.</summary>
    private static Brush ContrastOn(Color c) =>
        (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255 > 0.55 ? new SolidColorBrush(Color.FromRgb(0x0F, 0x17, 0x2A)) : Brushes.White;

    /// <summary>A title card in the canvas's (or the scene's) layout and animation.</summary>
    private void DrawCard(DrawingContext dc, Scene s, double local)
    {
        var layout = s.Layout ?? C.Canvas.CardLayout;
        var animation = s.Animation ?? C.Canvas.CardAnimation;
        double appear = VideoPlan.Ease(Math.Clamp(local / 0.6, 0, 1));
        var full = s.Title ?? "";
        var shownTitle = animation == CardAnimation.Typewriter && !_poster
            ? full[..(int)Math.Round(full.Length * Math.Clamp((local - 0.15) / Math.Min(1.2, 0.05 * full.Length + 0.3), 0, 1))]
            : full;
        bool split = layout == CardLayout.Split;
        double textWidth = _width * (split ? 0.5 : layout == CardLayout.Left ? 0.72 : _poster ? 0.86 : 0.8);
        var onPanel = ContrastOn(Accent);
        var title = Text(shownTitle.Length == 0 ? " " : shownTitle, (_poster ? 120 : 72) * U, split ? onPanel : CardText, Bold, textWidth, 3);
        var measure = Text(full.Length == 0 ? " " : full, (_poster ? 120 : 72) * U, Brushes.White, Bold, textWidth, 3);
        var subtitle = s.Subtitle is { Length: > 0 } sub ? Text(sub, (_poster ? 44 : 34) * U, split ? onPanel : new SolidColorBrush(Accent), SemiBold, textWidth, 2) : null;
        double gap = 28 * U;
        double total = measure.Height + (subtitle is null ? 0 : subtitle.Height + gap) + 40 * U;

        if (split)
        {
            // An accent panel slides in from the left and holds the text; the rest stays the background.
            double panel = _width * 0.58 * (animation == CardAnimation.Wipe || animation == CardAnimation.Rise ? VideoPlan.Ease(Math.Clamp(local / 0.5, 0, 1)) : 1);
            dc.DrawRectangle(new SolidColorBrush(Accent), null, new Rect(0, 0, panel, _height));
            dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(0x30, 0, 0, 0)), null, new Rect(panel - 10 * U, 0, 10 * U, _height));
        }

        double x0 = layout == CardLayout.Centered ? 0 : _width * 0.08;
        double y = (_height - total) / 2;
        double opacity = appear, dy = 0, scale = 1;
        switch (animation)
        {
            case CardAnimation.Rise: dy = (1 - appear) * 30 * U; break;
            case CardAnimation.Zoom: scale = 0.8 + 0.2 * appear; break;
            case CardAnimation.Wipe: opacity = 1; break;
            case CardAnimation.Typewriter: opacity = 1; break;
        }
        if (_poster) (opacity, dy, scale) = (1, 0, 1);
        double X(FormattedText t) => layout == CardLayout.Centered ? (_width - t.Width) / 2 : x0;

        dc.PushOpacity(opacity);
        dc.PushTransform(new ScaleTransform(scale, scale, _width / 2.0, _height / 2.0));
        if (animation == CardAnimation.Wipe && !_poster)
        {
            double reveal = VideoPlan.Ease(Math.Clamp(local / 0.7, 0, 1));
            dc.PushClip(new RectangleGeometry(new Rect(0, 0, _width * reveal, _height)));
        }
        y += dy;
        if (subtitle is not null)
        {
            dc.DrawText(subtitle, new Point(X(subtitle), y));
            y += subtitle.Height + gap;
        }
        dc.DrawText(title, new Point(X(measure), y));
        if (animation == CardAnimation.Typewriter && shownTitle.Length < full.Length && !_poster && (int)(local * 3) % 2 == 0)
            dc.DrawRectangle(new SolidColorBrush(Accent), null, new Rect(X(measure) + title.WidthIncludingTrailingWhitespace + 4 * U, y + 10 * U, 6 * U, title.Height - 20 * U));
        y += measure.Height + gap;
        double line = 160 * U * (_poster ? 1 : appear);
        double lineX = layout == CardLayout.Centered ? (_width - line) / 2 : x0;
        dc.DrawRoundedRectangle(split ? onPanel : new SolidColorBrush(Accent), null, new Rect(lineX, y, line, 7 * U), 3.5 * U, 3.5 * U);
        if (animation == CardAnimation.Wipe && !_poster) dc.Pop();
        dc.Pop();
        dc.Pop();
    }

    private static readonly Color CodeBack = Color.FromRgb(0x0D, 0x11, 0x17);
    private static readonly Color CodeText = Color.FromRgb(0xE6, 0xED, 0xF3);
    private static readonly Color CodeKeyword = Color.FromRgb(0xFF, 0x7B, 0x72);
    private static readonly Color CodeType = Color.FromRgb(0x79, 0xC0, 0xFF);
    private static readonly Color CodeString = Color.FromRgb(0xA5, 0xD6, 0xFF);
    private static readonly Color CodeComment = Color.FromRgb(0x8B, 0x94, 0x9E);
    private static readonly Color CodeNumber = Color.FromRgb(0xF2, 0xCC, 0x60);
    private static readonly Color CodeMethod = Color.FromRgb(0xD2, 0xA8, 0xFF);

    private void DrawCode(DrawingContext dc, int index, Scene s, double local)
    {
        var lines = CompositionTimeline.CodeLines(s);
        var area = ContentArea();
        double chrome = 52 * U;
        int longest = Math.Max(20, lines.Max(l => l.Length) + 5);
        double size = Math.Min(34 * U, Math.Min((area.Height - chrome - 40 * U) / (lines.Length * 1.5), (area.Width - 60 * U) / (longest * 0.6)));
        size = Math.Max(10 * U, size);
        double lineHeight = size * 1.5;
        double panelW = Math.Min(area.Width, longest * size * 0.6 + 60 * U + 40 * U);
        double panelH = Math.Min(area.Height, chrome + lines.Length * lineHeight + 40 * U);
        var panel = new Rect(area.X + (area.Width - panelW) / 2, area.Y + (area.Height - panelH) / 2, panelW, panelH);

        for (int i = 1; i <= 8; i++)
        {
            var r = panel;
            r.Inflate(i * 3 * U, i * 3 * U);
            r.Offset(0, i * 1.5 * U);
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(12, 0, 0, 0)), null, r, 18 * U + i * 3 * U, 18 * U + i * 3 * U);
        }
        dc.DrawRoundedRectangle(new SolidColorBrush(CodeBack), new Pen(new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)), 1.5 * U), panel, 18 * U, 18 * U);
        // Window bar: three dots and the file name.
        var dots = new[] { Color.FromRgb(0xFF, 0x5F, 0x57), Color.FromRgb(0xFE, 0xBC, 0x2E), Color.FromRgb(0x28, 0xC8, 0x40) };
        for (int i = 0; i < 3; i++) dc.DrawEllipse(new SolidColorBrush(dots[i]), null, new Point(panel.X + 28 * U + i * 24 * U, panel.Y + chrome / 2), 7 * U, 7 * U);
        if (s.Title is { Length: > 0 } name)
        {
            var t = Text(name, 22 * U, new SolidColorBrush(CodeComment), SemiBold, panel.Width * 0.6, 1);
            dc.DrawText(t, new Point(panel.X + (panel.Width - t.Width) / 2, panel.Y + (chrome - t.Height) / 2));
        }
        dc.DrawLine(new Pen(new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)), 1 * U), new Point(panel.X, panel.Y + chrome), new Point(panel.Right, panel.Y + chrome));

        // Typed in line by line when revealing, with a caret at the end of the line being typed.
        double shown = _timeline.CodeShown(index, local);
        double top = panel.Y + chrome + 20 * U;
        double gutter = panel.X + 20 * U;
        double codeX = gutter + size * 0.6 * 4;
        var highlight = s.HighlightLines ?? new List<int>();
        var keywords = Keywords(s.Language);
        dc.PushClip(new RectangleGeometry(panel, 18 * U, 18 * U));
        for (int i = 0; i < lines.Length; i++)
        {
            double y = top + i * lineHeight;
            if (highlight.Contains(i + 1))
            {
                dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(0x38, Accent.R, Accent.G, Accent.B)), null, new Rect(panel.X, y - size * 0.15, panel.Width, lineHeight));
                dc.DrawRectangle(new SolidColorBrush(Accent), null, new Rect(panel.X, y - size * 0.15, 5 * U, lineHeight));
            }
            if (i >= Math.Ceiling(shown)) continue;
            var number = Text((i + 1).ToString(CultureInfo.InvariantCulture), size, new SolidColorBrush(Color.FromArgb(0x70, 0xFF, 0xFF, 0xFF)), Code, 200, 1);
            dc.DrawText(number, new Point(codeX - number.Width - size, y));
            var line = lines[i];
            int visible = i < Math.Floor(shown) ? line.Length : (int)(line.Length * (shown - Math.Floor(shown)));
            double endX = DrawCodeLine(dc, line[..Math.Clamp(visible, 0, line.Length)], new Point(codeX, y), size, keywords);
            bool typing = s.Reveal && shown < lines.Length && i == (int)Math.Floor(shown);
            if (typing && (int)(local * 2.5) % 2 == 0)
                dc.DrawRectangle(new SolidColorBrush(Accent), null, new Rect(endX + 1 * U, y + size * 0.05, 2.5 * U, size * 1.2));
        }
        dc.Pop();
    }

    /// <returns>Where the line ends (for the caret).</returns>
    private double DrawCodeLine(DrawingContext dc, string line, Point at, double size, HashSet<string> keywords)
    {
        double x = at.X;
        // Console output: plain terminal text, the prompt line ("> …" or "$ …") in the accent colour.
        var pieces = ReferenceEquals(keywords, ConsoleWords)
            ? new[] { (line, line.TrimStart().StartsWith('>') || line.TrimStart().StartsWith('$') ? Accent : CodeConsole) }
            : Tokens(line, keywords);
        foreach (var (text, colour) in pieces)
        {
            var t = Text(text, size, new SolidColorBrush(colour), Code, 10000, 1);
            t.Trimming = TextTrimming.None;
            dc.DrawText(t, new Point(x, at.Y));
            x += t.WidthIncludingTrailingWhitespace;
        }
        return x;
    }

    // ------------------------------------------------------------------ diagrams

    private static readonly Color NodeBack = Color.FromRgb(0x0F, 0x17, 0x2A);
    private static readonly Color NodeInterface = Color.FromRgb(0x38, 0xBD, 0xF8);
    private static readonly Color NodeAbstract = Color.FromRgb(0xA7, 0x8B, 0xFA);
    private static readonly Color NodeObject = Color.FromRgb(0x34, 0xD3, 0x99);
    private static readonly Color NodeNote = Color.FromRgb(0xFD, 0xE6, 0x8A);

    /// <summary>
    /// Boxes appear one by one (fade and grow), then arrows draw themselves from box to box in their relationship's
    /// notation: a hollow triangle for inherits (dashed for implements), an open arrow for uses and calls (dashed for
    /// creates), a diamond at the owner for contains.
    /// </summary>
    private void DrawDiagram(DrawingContext dc, Scene s, double local)
    {
        if (s.Title is { Length: > 0 } heading)
        {
            var t = Text(heading, 40 * U, CardText, Bold, _width * 0.8, 1);
            dc.DrawText(t, new Point((_width - t.Width) / 2, 40 * U));
        }
        var area = ContentArea();
        var boxes = new Dictionary<string, Rect>(StringComparer.Ordinal);
        var drawn = new List<(DiagramNode Node, Rect Box, FormattedText Title, List<FormattedText> Lines, Color Colour)>();
        foreach (var n in s.Nodes)
        {
            var colour = ColourOf(n.Color, n.Kind switch
            {
                NodeKind.Interface => NodeInterface,
                NodeKind.Abstract => NodeAbstract,
                NodeKind.Object => NodeObject,
                NodeKind.Note => NodeNote,
                _ => Accent,
            });
            var title = Text(n.Title, 28 * U, n.Kind == NodeKind.Note ? new SolidColorBrush(Color.FromRgb(0x11, 0x18, 0x27)) : Brushes.White,
                n.Kind is NodeKind.Interface or NodeKind.Abstract ? new Typeface(Ui, FontStyles.Italic, FontWeights.Bold, FontStretches.Normal) : Bold,
                _width * 0.3, 2);
            var lines = n.Lines.Select(l => Text(l, 21 * U, n.Kind == NodeKind.Note ? new SolidColorBrush(Color.FromRgb(0x33, 0x33, 0x33)) : new SolidColorBrush(CodeText),
                n.Kind == NodeKind.Note ? Regular : Code, _width * 0.3, 2)).ToList();
            double pad = 16 * U;
            double stereotype = n.Kind is NodeKind.Interface or NodeKind.Abstract ? 22 * U : 0;
            double w = Math.Max(200 * U, Math.Max(title.Width, lines.Count == 0 ? 0 : lines.Max(l => l.Width)) + pad * 2);
            double h = pad + stereotype + title.Height + pad + (lines.Count == 0 ? 0 : 8 * U + lines.Sum(l => l.Height + 4 * U) + pad * 0.6);
            var box = new Rect(area.X + area.Width * n.X - w / 2, area.Y + area.Height * n.Y - h / 2, w, h);
            boxes[n.Id] = box;
            drawn.Add((n, box, title, lines, colour));
        }

        // Arrows under the boxes.
        foreach (var e in s.Edges)
        {
            if (!boxes.TryGetValue(e.From, out var from) || !boxes.TryGetValue(e.To, out var to)) continue;
            double grow = VideoPlan.Ease(Math.Clamp((local - e.Appear) / 0.5, 0, 1));
            if (grow <= 0) continue;
            var a = Edge(from, Centre(to));
            var b = Edge(to, Centre(from));
            var tip = new Point(a.X + (b.X - a.X) * grow, a.Y + (b.Y - a.Y) * grow);
            bool dashed = e.Style is EdgeStyle.Implements or EdgeStyle.Creates;
            var colour = Color.FromRgb(0xCB, 0xD5, 0xE1);
            var pen = new Pen(new SolidColorBrush(colour), 3 * U) { DashStyle = dashed ? new DashStyle(new double[] { 3, 2 }, 0) : DashStyles.Solid };
            var d = b - a;
            if (d.Length < 1) continue;
            d.Normalize();
            var side = new Vector(-d.Y, d.X);
            double head = 20 * U;
            bool triangle = e.Style is EdgeStyle.Inherits or EdgeStyle.Implements;
            var lineEnd = grow >= 1 && triangle ? b - d * head : tip;
            var lineStart = e.Style == EdgeStyle.Contains ? a + d * head * 1.6 : a;
            dc.DrawLine(pen, lineStart, lineEnd);
            if (e.Style == EdgeStyle.Contains)
            {
                var diamond = new StreamGeometry();
                using (var g = diamond.Open())
                {
                    g.BeginFigure(a, true, true);
                    g.LineTo(a + d * head * 0.8 + side * head * 0.45, true, true);
                    g.LineTo(a + d * head * 1.6, true, true);
                    g.LineTo(a + d * head * 0.8 - side * head * 0.45, true, true);
                }
                dc.DrawGeometry(new SolidColorBrush(colour), null, diamond);
            }
            if (grow >= 1)
            {
                var geometry = new StreamGeometry();
                using (var g = geometry.Open())
                {
                    if (triangle)
                    {
                        g.BeginFigure(b, true, true);
                        g.LineTo(b - d * head + side * head * 0.6, true, true);
                        g.LineTo(b - d * head - side * head * 0.6, true, true);
                    }
                    else
                    {
                        g.BeginFigure(b - d * head + side * head * 0.55, false, false);
                        g.LineTo(b, true, true);
                        g.LineTo(b - d * head - side * head * 0.55, true, true);
                    }
                }
                dc.DrawGeometry(triangle ? new SolidColorBrush(NodeBack) : null, new Pen(new SolidColorBrush(colour), 3 * U) { LineJoin = PenLineJoin.Round }, geometry);
                if (e.Label is { Length: > 0 } label)
                {
                    var t = Text(label, 20 * U, new SolidColorBrush(colour), SemiBold, _width * 0.25, 1);
                    var mid = new Point((a.X + b.X) / 2, (a.Y + b.Y) / 2);
                    var tag = new Rect(mid.X - t.Width / 2 - 8 * U, mid.Y - t.Height / 2 - 3 * U, t.Width + 16 * U, t.Height + 6 * U);
                    dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0xE6, 0x0B, 0x11, 0x1C)), null, tag, 6 * U, 6 * U);
                    dc.DrawText(t, new Point(tag.X + 8 * U, tag.Y + 3 * U));
                }
            }
        }

        foreach (var (n, box, title, lines, colour) in drawn)
        {
            double appear = VideoPlan.Ease(Math.Clamp((local - n.Appear) / 0.45, 0, 1));
            if (appear <= 0) continue;
            double k = 0.85 + 0.15 * appear;
            dc.PushTransform(new ScaleTransform(k, k, box.X + box.Width / 2, box.Y + box.Height / 2));
            dc.PushOpacity(appear);
            var shadow = box;
            shadow.Offset(0, 6 * U);
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0x55, 0, 0, 0)), null, shadow, 14 * U, 14 * U);
            bool note = n.Kind == NodeKind.Note;
            dc.DrawRoundedRectangle(new SolidColorBrush(note ? colour : NodeBack), new Pen(new SolidColorBrush(colour), 2.5 * U), box, 14 * U, 14 * U);
            double pad = 16 * U, y = box.Y + pad;
            if (n.Kind is NodeKind.Interface or NodeKind.Abstract)
            {
                var st = Text(n.Kind == NodeKind.Interface ? "«interface»" : "«abstract»", 18 * U, new SolidColorBrush(colour), Regular, box.Width, 1);
                dc.DrawText(st, new Point(box.X + (box.Width - st.Width) / 2, y));
                y += 22 * U;
            }
            dc.DrawText(title, new Point(box.X + (box.Width - title.Width) / 2, y));
            y += title.Height + pad;
            if (lines.Count > 0)
            {
                if (!note) dc.DrawLine(new Pen(new SolidColorBrush(Color.FromArgb(0x80, colour.R, colour.G, colour.B)), 1.5 * U), new Point(box.X, y - pad / 2), new Point(box.Right, y - pad / 2));
                y += 8 * U - pad / 2;
                foreach (var l in lines)
                {
                    dc.DrawText(l, new Point(box.X + pad, y));
                    y += l.Height + 4 * U;
                }
            }
            dc.Pop();
            dc.Pop();
        }
    }

    private static Point Centre(Rect r) => new(r.X + r.Width / 2, r.Y + r.Height / 2);

    /// <summary>Where the line from the box's centre towards <paramref name="toward"/> leaves the box.</summary>
    private Point Edge(Rect box, Point toward)
    {
        var c = Centre(box);
        var d = toward - c;
        if (Math.Abs(d.X) < 1e-6 && Math.Abs(d.Y) < 1e-6) return c;
        double sx = d.X == 0 ? double.MaxValue : (box.Width / 2 + 4 * U) / Math.Abs(d.X);
        double sy = d.Y == 0 ? double.MaxValue : (box.Height / 2 + 4 * U) / Math.Abs(d.Y);
        double s = Math.Min(sx, sy);
        return c + d * s;
    }

    [GeneratedRegex(@"(?<comment>//.*$|#(?![a-z]).*$|--\s.*$)|(?<string>@?""(?:[^""\\]|\\.)*""?|'(?:[^'\\]|\\.)*'?)|(?<number>\b\d+(?:\.\d+)?[fdmlu]?\b)|(?<word>[A-Za-z_][A-Za-z0-9_]*)|(?<space>\s+)|(?<other>.)", RegexOptions.CultureInvariant)]
    private static partial Regex TokenPattern();

    /// <summary>Splits a line into coloured pieces: comments, strings, numbers, keywords, types (capitalised names), method calls.</summary>
    internal static IEnumerable<(string Text, Color Colour)> Tokens(string line, HashSet<string> keywords)
    {
        var matches = TokenPattern().Matches(line);
        for (int i = 0; i < matches.Count; i++)
        {
            var m = matches[i];
            if (m.Groups["comment"].Success) yield return (m.Value, CodeComment);
            else if (m.Groups["string"].Success) yield return (m.Value, CodeString);
            else if (m.Groups["number"].Success) yield return (m.Value, CodeNumber);
            else if (m.Groups["word"].Success)
            {
                bool call = i + 1 < matches.Count && matches[i + 1].Value == "(";
                yield return (m.Value, keywords.Contains(m.Value) ? CodeKeyword
                    : call ? CodeMethod
                    : char.IsUpper(m.Value[0]) ? CodeType
                    : CodeText);
            }
            else yield return (m.Value, CodeText);
        }
    }

    private static readonly HashSet<string> CStyle = new(StringComparer.Ordinal)
    {
        "abstract", "as", "async", "await", "base", "bool", "break", "byte", "case", "catch", "char", "class", "const", "continue",
        "decimal", "default", "delegate", "do", "double", "else", "enum", "event", "explicit", "extends", "false", "final", "finally",
        "float", "for", "foreach", "function", "get", "if", "implements", "implicit", "import", "in", "init", "int", "interface",
        "internal", "is", "let", "long", "namespace", "new", "notnull", "null", "object", "out", "override", "package", "params",
        "private", "protected", "public", "readonly", "record", "ref", "required", "return", "sealed", "set", "short", "static",
        "string", "struct", "switch", "this", "throw", "true", "try", "typeof", "uint", "ulong", "unmanaged", "using", "var",
        "virtual", "void", "where", "while", "yield", "const", "export", "from", "type", "extends", "implements", "fn", "pub",
        "impl", "match", "mut", "self", "use", "mod", "trait", "func", "go", "defer", "chan", "select",
    };

    private static readonly HashSet<string> PythonWords = new(StringComparer.Ordinal)
    {
        "and", "as", "assert", "async", "await", "break", "class", "continue", "def", "del", "elif", "else", "except", "False",
        "finally", "for", "from", "global", "if", "import", "in", "is", "lambda", "None", "nonlocal", "not", "or", "pass", "raise",
        "return", "True", "try", "while", "with", "yield", "self",
    };

    private static readonly HashSet<string> SqlWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "select", "from", "where", "join", "inner", "left", "right", "outer", "on", "group", "by", "order", "having", "insert",
        "into", "values", "update", "set", "delete", "create", "table", "alter", "drop", "index", "and", "or", "not", "null", "as",
        "distinct", "count", "sum", "avg", "min", "max", "limit", "top", "union", "all", "case", "when", "then", "else", "end",
    };

    private static readonly HashSet<string> ConsoleWords = new();
    private static readonly Color CodeConsole = Color.FromRgb(0xC9, 0xF2, 0xC7);

    private static HashSet<string> Keywords(string? language) => language?.ToLowerInvariant() switch
    {
        "console" or "output" or "terminal" or "shell" or "text" => ConsoleWords,
        "python" or "py" => PythonWords,
        "sql" => SqlWords,
        _ => CStyle,
    };

    // ------------------------------------------------------------------ helpers

    private BitmapSource? Image(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        if (_images.TryGetValue(path, out var cached)) return cached;
        BitmapSource? bmp = null;
        try
        {
            if (File.Exists(path))
            {
                var b = new BitmapImage();
                b.BeginInit();
                b.CacheOption = BitmapCacheOption.OnLoad;
                b.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                b.UriSource = new Uri(Path.GetFullPath(path));
                b.EndInit();
                b.Freeze();
                bmp = b;
            }
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or FileFormatException or UnauthorizedAccessException) { }
        if (_images.Count > 8) _images.Clear();
        _images[path] = bmp;
        return bmp;
    }

    private static Color ColourOf(string? value, Color fallback) => Colour.Parse(value) is { } c ? Color.FromArgb(c.A, c.R, c.G, c.B) : fallback;

    private static FormattedText Text(string text, double size, Brush brush, Typeface face, double maxWidth, int lines) =>
        new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, face, Math.Max(6, size), brush, 1.0)
        {
            MaxTextWidth = Math.Max(50, maxWidth), MaxLineCount = lines, Trimming = TextTrimming.CharacterEllipsis,
        };
}
