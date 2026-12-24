using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Video;
using PointerLooks = ClickTrail.Core.Video.PointerShape;

namespace ClickTrail.Windows;

/// <summary>
/// Recorded screens: a stretch of a video in a screen's place, the pointer drawn on it from where it was recorded, places that are
/// covered, and a magnifier.
/// </summary>
public sealed partial class CompositionRenderer
{
    /// <summary>The recording's picture at a moment: its own pixels (a stand-in while a frame is only described), its size as the scene counts it, and what it is called.</summary>
    private readonly record struct FootageNow(FootagePlan Plan, BitmapSource Picture, string Name)
    {
        public int Width => Plan.Width;
        public int Height => Plan.Height;
    }

    /// <summary>When the moment being drawn is seen, in seconds of its scene (the action may run on a clock of its own).</summary>
    private double _seenNow;

    /// <summary>The picture of its recording that a footage scene shows at a moment of its action; null when the clip cannot be read.</summary>
    private FootageNow? FootageAt(int index, double local)
    {
        if (_timeline.Footage(index) is not { } plan) return null;
        string path = plan.Shown.Recording.Clip;
        if (Clips.Facts(path) is not { } facts) return null;
        int width = FootageWidth(index, plan), number = plan.NumberAt(local, facts.Rate);
        string name = string.Create(CultureInfo.InvariantCulture, $"clip|{FileName(path)}|{width}|{number}|0|{_drawingFix?.Signature}");
        if (_describing)
        {
            _standIn = true;
            return new(plan, PictureFingerprint.StandIn(name), name);
        }
        if (Clips.Get(path, number, width) is not { } picture) return null;
        if (_drawingFix is { Any: true } fix) picture = Fixed(picture, fix, () => ClipMatch(path, facts, width, fix));
        return new(plan, picture, name);
    }

    private readonly Dictionary<int, int> _footageWidths = new();

    /// <summary>
    /// How wide a clip's pictures are read: as they are, unless the clip is large and is never shown at much more than half its size.
    /// </summary>
    private int FootageWidth(int index, FootagePlan plan)
    {
        if (plan.Width <= 2000) return plan.Width;
        if (_footageWidths.TryGetValue(index, out int known)) return known;
        double widest = 0, length = _timeline.Lengths[index];
        int looks = (int)Math.Clamp(length * 4, 8, 1200);
        for (int i = 0; i <= looks; i++)
        {
            double seen = length * i / looks;
            var (_, view, scale) = FootageView(index, plan.Width, plan.Height, _timeline.ActionTime(index, seen), seen);
            widest = Math.Max(widest, plan.Width * scale);
        }
        widest *= C.Scenes[index].Overlays.Where(o => o.Type == OverlayType.Magnifier).Select(o => o.Size ?? Magnified).DefaultIfEmpty(1).Max();
        return _footageWidths[index] = widest < plan.Width * 0.62 ? (int)Math.Min(plan.Width, Math.Ceiling(widest / 64) * 64) : plan.Width;
    }

    /// <summary>Where a screen is on the frame at a moment, which part of the picture it shows, and how many of the frame's pixels one of the picture's is.</summary>
    private (Rect Screen, ViewRect View, double Scale) FootageView(int index, int width, int height, double local, double seen)
    {
        var room = RoomBeside(index, seen);
        var screen = ScreenRect(width, height, room, recorded: true);
        double? shape = CutShape(width, height, room) is null ? null : screen.Width / screen.Height;
        var view = _timeline.Camera(index, local, width, height, null, shape);
        return (screen, view, screen.Width / view.Width);
    }

    /// <summary>The size of the screen a scene shows, if it shows one: a screenshot's, a picture's or a recording's.</summary>
    private (int Width, int Height)? ScreenSize(int index)
    {
        var s = C.Scenes[index];
        if (s.Kind == SceneKind.Footage) return _timeline.Footage(index) is { } plan && Clips.Facts(plan.Shown.Recording.Clip) is not null ? (plan.Width, plan.Height) : null;
        return ScreenImage(s) is { } image ? (image.PixelWidth, image.PixelHeight) : null;
    }

    private readonly List<(BitmapSource From, GridPicture Grid)> _footageGrids = new();
    private readonly List<(string Name, (BitmapSource Picture, Int32Rect At)? Drawn)> _footageDrawn = new();

    /// <summary>Draws the recording's picture with its whole area at <paramref name="placed"/>, cut to <paramref name="within"/>, on the frame's own pixel grid.</summary>
    private void DrawFootage(DrawingContext dc, FootageNow f, Rect placed, Rect within)
    {
        if (!GridPictures || _offGrid > 0)
        {
            dc.DrawImage(_describing ? f.Picture : PictureFingerprint.Named(f.Picture, f.Name), placed);
            return;
        }
        within.Intersect(new Rect(0, 0, _width, _height));
        var show = Rect.Intersect(placed, within);
        if (show.IsEmpty || show.Width <= 0 || show.Height <= 0) return;
        string name = string.Create(CultureInfo.InvariantCulture, $"{f.Name}|{placed.X:R},{placed.Y:R},{placed.Width:R},{placed.Height:R}|{within.X:R},{within.Y:R},{within.Width:R},{within.Height:R}");
        if (_describing)
        {
            // The pixels of the frame that the picture will cover (see GridPicture.Draw).
            int x = (int)Math.Floor(show.Left), y = (int)Math.Floor(show.Top);
            var at = new Int32Rect(x, y, (int)Math.Ceiling(show.Right) - x, (int)Math.Ceiling(show.Bottom) - y);
            if (at.Width > 0 && at.Height > 0) DrawExact(dc, PictureFingerprint.StandIn(name), at);
            return;
        }
        int known = _footageDrawn.FindIndex(d => d.Name == name);
        (BitmapSource Picture, Int32Rect At)? drawn;
        if (known >= 0) drawn = _footageDrawn[known].Drawn;
        else
        {
            int g = _footageGrids.FindIndex(e => ReferenceEquals(e.From, f.Picture));
            GridPicture grid;
            if (g >= 0) grid = _footageGrids[g].Grid;
            else
            {
                _footageGrids.Insert(0, (f.Picture, grid = new GridPicture(f.Picture)));
                if (_footageGrids.Count > 2) _footageGrids.RemoveAt(2);
            }
            drawn = grid.Draw(placed, within) is { } made ? (PictureFingerprint.Named(made.Picture, name), made.At) : null;
            _footageDrawn.Insert(0, (name, drawn));
            if (_footageDrawn.Count > 3) _footageDrawn.RemoveAt(3);
        }
        if (drawn is { } p) DrawExact(dc, p.Picture, p.At);
    }

    /// <summary>A blurred (pixelated) part of the recording's picture.</summary>
    private BitmapSource? PixelatedFootage(FootageNow f, double x, double y, double w, double h)
    {
        double left = Math.Max(0, x), top = Math.Max(0, y);
        w = Math.Min(f.Width - left, w); h = Math.Min(f.Height - top, h);
        if (w < 2 || h < 2) return null;
        string name = string.Create(CultureInfo.InvariantCulture, $"{f.Name}|blurred|{left:0.##},{top:0.##},{w:0.##},{h:0.##}");
        if (_describing) return PictureFingerprint.StandIn(name);
        double k = f.Picture.PixelWidth / (double)f.Width;
        var r = new Int32Rect((int)(left * k), (int)(top * k), 0, 0);
        r.Width = Math.Max(1, (int)Math.Min(f.Picture.PixelWidth - r.X, w * k));
        r.Height = Math.Max(1, (int)Math.Min(f.Picture.PixelHeight - r.Y, h * k));
        double block = Math.Max(1.0 / Math.Max(r.Width, r.Height), 1.0 / (14 * k)); // blocks of about 14 of the screen's pixels
        var small = new TransformedBitmap(new CroppedBitmap(f.Picture, r), new ScaleTransform(Math.Min(1, Math.Max(block, 2.0 / r.Width)), Math.Min(1, Math.Max(block, 2.0 / r.Height))));
        var made = new WriteableBitmap(small);
        made.Freeze();
        return PictureFingerprint.Named(made, name);
    }

    /// <summary>When the picture that is on the screen was taken: a cover that moves with what it hides is where that picture has it, not a little further on.</summary>
    private double OnPicture(Overlay o, FootageNow? moving, double local) =>
        moving is { } f && o.Points is { Count: >= 2 } && o.Type is OverlayType.Cover or OverlayType.Blur && Clips.Facts(f.Plan.Shown.Recording.Clip) is { } facts
            ? f.Plan.NumberAt(local, facts.Rate) / facts.Rate - f.Plan.Shown.From : local;

    /// <summary>A place of the screen that is covered: nothing of it is seen.</summary>
    private void DrawCover(DrawingContext dc, Overlay o, Rect rect)
    {
        var paper = ColourOf(o.Color, Color.FromRgb(0x33, 0x41, 0x55));
        var fill = new SolidColorBrush(Color.FromRgb(paper.R, paper.G, paper.B));
        dc.DrawRoundedRectangle(fill, null, rect, Math.Min(4 * U, rect.Height / 4), Math.Min(4 * U, rect.Height / 4));
    }

    /// <summary>The places a scene hides at a moment, drawn with another map (inside a magnifier): what is covered on the screen is covered in it too.</summary>
    private void DrawHiddenPlaces(DrawingContext dc, int index, Scene s, FootageNow? moving, BitmapSource image, Func<double, double, Point> map, double local)
    {
        foreach (var given in s.Overlays)
        {
            if (given.Type is not (OverlayType.Blur or OverlayType.Cover)) continue;
            var (o, _) = _timeline.Moved(given, OnPicture(given, moving, local));
            if (_timeline.OverlayOpacity(index, o, local) <= 0) continue;
            double x = o.X ?? 0, y = o.Y ?? 0, w = o.Width ?? 0, h = o.Height ?? 0;
            var rect = new Rect(map(x, y), map(x + w, y + h));
            if (o.Type == OverlayType.Cover) DrawCover(dc, o, rect);
            else if ((moving is { } f ? PixelatedFootage(f, x, y, w, h) : Pixelated(image, x, y, w, h)) is { } pix)
            {
                var group = new DrawingGroup();
                RenderOptions.SetBitmapScalingMode(group, BitmapScalingMode.NearestNeighbor);
                using (var g = group.Open()) g.DrawImage(pix, rect);
                dc.DrawDrawing(group);
            }
        }
    }

    // ------------------------------------------------------------------ the magnifier

    /// <summary>How much larger a magnifier shows a place, unless its author says so.</summary>
    private const double Magnified = 2;

    /// <summary>
    /// A magnifying glass over the screen: over the place itself (or the pointer), or beside it with a line to the place it shows.
    /// </summary>
    private void DrawMagnifier(DrawingContext dc, int index, Scene s, Overlay o, FootageNow? moving, BitmapSource image, Rect placed, Rect screen, Func<double, double, Point> map, double scale, double local, double a)
    {
        int width = moving?.Width ?? image.PixelWidth;
        double larger = Math.Clamp(o.Size ?? Magnified, 1.2, 8);
        Point? place = o is { X: { } x, Y: { } y } ? map(x, y) : moving?.Plan.At(local) is { } at ? map(at.X, at.Y) : _pointerTip;
        if (place is not { } about) return;
        // How large the glass is: the place it shows, as much larger; never more than half the frame.
        double w = Math.Min((o.Width ?? width * 0.1) * scale * larger, _width * 0.5), h = o.Height is > 0 and { } tall ? Math.Min(tall * scale * larger, _height * 0.5) : w = Math.Min(w, Math.Min(_width, _height) * 0.6);
        var middle = o is { ToX: { } tx, ToY: { } ty } ? map(tx, ty) : about;
        // It stays on the frame.
        double edge = 8 * U;
        middle = new Point(Math.Clamp(middle.X, edge + w / 2, Math.Max(edge + w / 2, _width - edge - w / 2)), Math.Clamp(middle.Y, SafeTop + edge + h / 2, Math.Max(SafeTop + edge + h / 2, SafeBottom - edge - h / 2)));
        var glass = new Rect(middle.X - w / 2, middle.Y - h / 2, w, h);
        double round = o.Height is > 0 ? 14 * U : w / 2;
        Point Map(double px, double py) { var p = map(px, py); return new Point(middle.X + (p.X - about.X) * larger, middle.Y + (p.Y - about.Y) * larger); }

        dc.PushOpacity(a);
        bool beside = (middle - about).Length > Math.Max(w, h) * 0.55;
        var white = Frozen(new SolidColorBrush(Colors.White));
        var ink = Frozen(new SolidColorBrush(Color.FromRgb(0x11, 0x18, 0x27)));
        if (beside)
        {
            // What it shows is framed on the screen, and a line leads from there to the glass.
            var frame = new Rect(about.X - w / larger / 2, about.Y - h / larger / 2, w / larger, h / larger);
            double small = o.Height is > 0 ? 6 * U : frame.Width / 2;
            var way = middle - about;
            way.Normalize();
            double Reach(Rect r) => o.Height is > 0 ? Math.Min(r.Width / 2 / Math.Max(1e-6, Math.Abs(way.X)), r.Height / 2 / Math.Max(1e-6, Math.Abs(way.Y))) : r.Width / 2;
            var (from, to) = (about + way * Reach(frame), middle - way * Reach(glass));
            dc.DrawLine(new Pen(ink, 6 * U), from, to);
            dc.DrawLine(new Pen(white, 3 * U), from, to);
            dc.DrawRoundedRectangle(null, new Pen(ink, 6 * U), frame, small, small);
            dc.DrawRoundedRectangle(null, new Pen(white, 3 * U), frame, small, small);
        }
        var shade = glass;
        shade.Offset(0, 6 * U);
        shade.Inflate(4 * U, 4 * U);
        dc.DrawRoundedRectangle(Frozen(new SolidColorBrush(Color.FromArgb(0x40, 0, 0, 0))), null, shade, round + 4 * U, round + 4 * U);
        dc.PushClip(new RectangleGeometry(glass, round, round));
        dc.DrawRectangle(ink, null, glass);
        var enlarged = new Rect(middle.X + (placed.X - about.X) * larger, middle.Y + (placed.Y - about.Y) * larger, placed.Width * larger, placed.Height * larger);
        // Of the screen only what is on it: past its edge the glass is dark.
        var inside = Rect.Intersect(glass, enlarged);
        if (!inside.IsEmpty)
        {
            if (moving is { } f) DrawFootage(dc, f, enlarged, inside);
            else DrawScreenPicture(dc, image, enlarged, inside, scale * larger);
        }
        DrawHiddenPlaces(dc, index, s, moving, image, Map, local);
        if (moving is { } film) DrawRecordedPointer(dc, film.Plan, Map, scale * larger, local, rings: false);
        dc.Pop();
        dc.DrawRoundedRectangle(null, new Pen(ink, 8 * U), glass, round, round);
        dc.DrawRoundedRectangle(null, new Pen(white, 5 * U), glass, round, round);
        dc.Pop();
    }

    // ------------------------------------------------------------------ the recorded pointer

    /// <summary>A pointer on a screen of 1080 lines is 19 pixels high; the shapes below are drawn 29.5 high.</summary>
    private const double PointerUnit = 19 / 29.5;

    /// <summary>How long the ring of a press opens, in seconds.</summary>
    internal const double RingSeconds = 0.55;

    /// <summary>
    /// The recorded pointer: a disc behind it when it is highlighted, a ring for each press (at the very place that was pressed), and
    /// the pointer in the look it had.
    /// </summary>
    private void DrawRecordedPointer(DrawingContext dc, FootagePlan plan, Func<double, double, Point> map, double scale, double local, bool rings = true)
    {
        if (plan.Track is not { } track || plan.At(local) is not { } at) return;
        double now = plan.RecordingAt(local), k = PointerUnit * Math.Max(1, track.Height / 1080.0) * plan.Scale * scale * (plan.Style.Size ?? PointerStyle.UsualSize), v = Math.Max(k, 0.7 * U);
        var tip = map(at.X, at.Y);
        double shown = plan.ShownAt(local);
        var look = plan.Style.Look switch
        {
            PointerSkin.Arrow => PointerLooks.Arrow, PointerSkin.Hand => PointerLooks.Hand, PointerSkin.Cross => PointerLooks.Cross, PointerSkin.Beam => PointerLooks.Beam, PointerSkin.Pen => PointerLooks.Pen,
            _ => plan.ShapeAt(local),
        };
        if (look == PointerLooks.Hidden) shown = 0;
        if (plan.Style.Highlight is { Length: > 0 } disc && shown > 0)
        {
            var colour = disc.Equals("accent", StringComparison.OrdinalIgnoreCase) ? Accent : ColourOf(disc, Accent);
            dc.PushOpacity(shown);
            dc.DrawEllipse(Frozen(new SolidColorBrush(Color.FromArgb(0x59, colour.R, colour.G, colour.B))), new Pen(Frozen(new SolidColorBrush(Color.FromArgb(0xB0, colour.R, colour.G, colour.B))), 1.6 * v), tip, 27 * v, 27 * v);
            dc.Pop();
        }
        double press = 0;
        bool ringed = rings && plan.Style.Rings != false;
        foreach (var p in plan.Presses)
        {
            double since = now - p.At, until = p.Until ?? p.At;
            bool held = until - p.At > 0.25;
            if (since < -1e-6 || now > until + 1.2) continue;
            press = Math.Max(press, now <= until ? 1 : 1 - Math.Clamp((now - Math.Max(until, p.At + 0.12)) / 0.12, 0, 1));
            if (!ringed) continue;
            var (px, py) = plan.OnClip(p.X, p.Y);
            var place = map(px, py);
            if (held && now <= until + RingSeconds)
            {
                // As long as the button is held a ring stays round the pointer; it opens where the button is let go.
                double open = Math.Clamp((now - until) / RingSeconds, 0, 1);
                DrawRing(dc, now <= until ? tip : LetGo(p), (14 + 30 * VideoPlan.Ease(open)) * v, 1 - open, v, dot: false);
            }
            for (int ring = 0; ring < Math.Clamp(p.Times, 1, 3); ring++)
            {
                double open = (since - ring * 0.16) / RingSeconds;
                if (open is < 0 or >= 1) continue;
                DrawRing(dc, place, (9 + 34 * (1 - Math.Pow(1 - open, 2))) * v, 1 - open * open, v, dot: ring == 0);
            }
            if (p.Button != "left" && since < 1) DrawMouseButton(dc, new Point(place.X + 30 * v, place.Y - 26 * v), p.Button, v, Math.Clamp((1 - since) / 0.3, 0, 1));
        }
        if (shown <= 0) return;
        if (rings) _pointerTip = tip;
        dc.PushOpacity(shown);
        DrawPointerShape(dc, look, tip, k * (1 - 0.12 * press), ColourOf(plan.Style.Color, Colors.White), now);
        dc.Pop();

        Point LetGo(PointerPress p)
        {
            var where = plan.Path!.At(p.Until ?? p.At) ?? (p.X, p.Y);
            var (x, y) = plan.OnClip(where.Item1, where.Item2);
            return map(x, y);
        }
    }

    /// <summary>A ring of the accent colour with a dark and a light edge, so that it shows on any screen.</summary>
    private void DrawRing(DrawingContext dc, Point at, double radius, double show, double v, bool dot)
    {
        dc.PushOpacity(show);
        dc.DrawEllipse(null, new Pen(Frozen(new SolidColorBrush(Color.FromArgb(0xA0, 0xFF, 0xFF, 0xFF))), 7 * v), at, radius, radius);
        dc.DrawEllipse(null, new Pen(Frozen(new SolidColorBrush(Accent)), 4 * v), at, radius, radius);
        if (dot) dc.DrawEllipse(Frozen(new SolidColorBrush(Color.FromArgb(0x80, Accent.R, Accent.G, Accent.B))), null, at, 7 * v, 7 * v);
        dc.Pop();
    }

    /// <summary>A small mouse that shows which button was pressed, when it is not the usual one.</summary>
    private void DrawMouseButton(DrawingContext dc, Point at, string button, double v, double show)
    {
        double w = 17 * v, h = 25 * v;
        var body = new Rect(at.X - w / 2, at.Y - h / 2, w, h);
        var ink = Frozen(new SolidColorBrush(Color.FromRgb(0x11, 0x18, 0x27)));
        var shape = new RectangleGeometry(body, w / 2, w / 2);
        dc.PushOpacity(show);
        dc.DrawGeometry(Brushes.White, new Pen(ink, 2 * v), shape);
        dc.PushClip(shape);
        var pressed = button == "right" ? new Rect(at.X, body.Y, w / 2, h * 0.42) : new Rect(at.X - w * 0.14, body.Y + h * 0.08, w * 0.28, h * 0.3);
        dc.DrawRectangle(ink, null, pressed);
        dc.Pop();
        dc.DrawLine(new Pen(ink, 1.4 * v), new Point(body.X, body.Y + h * 0.42), new Point(body.Right, body.Y + h * 0.42));
        dc.DrawLine(new Pen(ink, 1.4 * v), new Point(at.X, body.Y), new Point(at.X, body.Y + h * 0.42));
        dc.Pop();
    }

    // The looks of a pointer, each with the place it points at on 0,0; an arrow is 29.5 high.
    private static readonly Geometry ArrowPointer = Outline("M0,0 L0,25 6,19.5 10.5,29.5 14.5,27.7 10.2,18 18,18 Z");
    private static readonly Geometry HandPointer = Joined(
        new RectangleGeometry(new Rect(-3.2, -1, 6.4, 22), 3.2, 3.2), new RectangleGeometry(new Rect(2.2, 8.5, 6.2, 14), 3, 3), new RectangleGeometry(new Rect(7.6, 9.8, 6.0, 14), 3, 3),
        new RectangleGeometry(new Rect(12.8, 11.6, 5.6, 13), 2.8, 2.8), new RectangleGeometry(new Rect(-3.2, 16, 21.6, 14), 6, 6), Outline("M-3,24 L-10.2,16.4 C-11.8,14.4 -9.6,11.6 -7.2,13.2 L-1,18.6 Z"));
    private static readonly Geometry HandFingers = Outline("M2.6,13 L2.6,19.5 M8,14 L8,20 M13.2,15.4 L13.2,20.6");
    private static readonly Geometry BeamPointer = Outline("M-5,-14.5 C-2.5,-14.5 0,-13.6 0,-11.5 C0,-13.6 2.5,-14.5 5,-14.5 M0,-11.5 L0,11.5 M-5,14.5 C-2.5,14.5 0,13.6 0,11.5 C0,13.6 2.5,14.5 5,14.5");
    private static readonly Geometry CrossPointer = Outline("M-14,0 L-3.5,0 M3.5,0 L14,0 M0,-14 L0,-3.5 M0,3.5 L0,14 M-0.4,0 L0.4,0");
    private static readonly Geometry WidePointer = Outline("M-16,0 L-8,-7.5 -8,-2.4 8,-2.4 8,-7.5 16,0 8,7.5 8,2.4 -8,2.4 -8,7.5 Z");
    private static readonly Geometry MovePointer = Joined(WidePointer, TurnedBy(WidePointer, 90));
    private static readonly Geometry UpPointer = Outline("M0,0 L8,9.5 2.6,9.5 2.6,27 -2.6,27 -2.6,9.5 -8,9.5 Z");
    private static readonly Geometry PenPointer = Outline("M0,0 L2.2,-7.6 17.4,-26.6 C19,-28.4 24.4,-24.2 23,-22.2 L7.8,-3.2 Z");
    private static readonly Geometry QuestionPointer = Outline("M17,4.5 C17,-1.2 26,-1.2 26,4.2 C26,7.6 21.5,7.4 21.5,11.6 M21.5,15.4 L21.5,15.8");

    private static Geometry Outline(string path) { var g = Geometry.Parse(path); g.Freeze(); return g; }
    private static Geometry TurnedBy(Geometry g, double angle) { var t = Geometry.Combine(g, g, GeometryCombineMode.Union, new RotateTransform(angle)); t.Freeze(); return t; }
    private static Geometry Joined(params Geometry[] parts)
    {
        var whole = parts[0];
        foreach (var p in parts.Skip(1)) whole = Geometry.Combine(whole, p, GeometryCombineMode.Union, null, 0.05, ToleranceType.Absolute);
        whole.Freeze();
        return whole;
    }

    /// <summary>Draws a pointer: filled with its colour, with an edge that shows on light and dark screens, and a small shadow.</summary>
    /// <param name="k">How many of the frame's pixels a unit of the shapes is.</param>
    /// <param name="now">The recording's second, for the ones that turn.</param>
    private void DrawPointerShape(DrawingContext dc, PointerLooks look, Point tip, double k, Color fill, double now)
    {
        var ink = fill.R * 0.3 + fill.G * 0.59 + fill.B * 0.11 > 110 ? Color.FromRgb(0x11, 0x11, 0x11) : Colors.White;
        Brush body = Frozen(new SolidColorBrush(fill))!;
        Brush edge = Frozen(new SolidColorBrush(ink))!;
        Pen Line(Brush b, double w) => new(b, w) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        dc.PushTransform(new MatrixTransform(k, 0, 0, k, tip.X, tip.Y));
        void Filled(Geometry g)
        {
            dc.PushTransform(new TranslateTransform(1.2, 1.9));
            dc.DrawGeometry(CursorShadow, null, g);
            dc.Pop();
            dc.DrawGeometry(body, Line(edge, 1.9), g);
        }
        // Thin looks (a beam, a cross) are lines of the dark colour inside a wide light one.
        void Lined(Geometry g, double w = 2.4)
        {
            dc.DrawGeometry(null, Line(body, w + 3), g);
            dc.DrawGeometry(null, Line(edge, w), g);
        }
        void Ring(double x, double y, double r)
        {
            double from = now * 300 % 360 * Math.PI / 180;
            var arc = new StreamGeometry();
            using (var g = arc.Open())
            {
                g.BeginFigure(new Point(x + r * Math.Cos(from), y + r * Math.Sin(from)), false, false);
                g.ArcTo(new Point(x + r * Math.Cos(from + 4.2), y + r * Math.Sin(from + 4.2)), new Size(r, r), 0, true, SweepDirection.Clockwise, true, false);
            }
            dc.DrawEllipse(null, new Pen(body, 6), new Point(x, y), r, r);
            dc.DrawGeometry(null, Line(edge, 3), arc);
        }
        switch (look)
        {
            case PointerLooks.Hand:
                Filled(HandPointer);
                dc.DrawGeometry(null, Line(edge, 1.3), HandFingers);
                break;
            case PointerLooks.Beam: Lined(BeamPointer, 2); break;
            case PointerLooks.Cross: Lined(CrossPointer); break;
            case PointerLooks.SizeWide: Filled(WidePointer); break;
            case PointerLooks.SizeTall: Filled(TurnedBy(WidePointer, 90)); break;
            case PointerLooks.SizeFalling: Filled(TurnedBy(WidePointer, 45)); break;
            case PointerLooks.SizeRising: Filled(TurnedBy(WidePointer, -45)); break;
            case PointerLooks.Move: Filled(MovePointer); break;
            case PointerLooks.Up: Filled(UpPointer); break;
            case PointerLooks.Pen: Filled(PenPointer); break;
            case PointerLooks.Wait: Ring(0, 0, 11); break;
            case PointerLooks.Busy:
                Filled(ArrowPointer);
                Ring(24, 6, 6.5);
                break;
            case PointerLooks.Help:
                Filled(ArrowPointer);
                Lined(QuestionPointer, 2.8);
                break;
            case PointerLooks.Forbidden:
                dc.DrawEllipse(null, new Pen(body, 8), new Point(0, 0), 11, 11);
                dc.DrawEllipse(null, new Pen(edge, 4), new Point(0, 0), 11, 11);
                dc.DrawLine(new Pen(edge, 4), new Point(-7.8, -7.8), new Point(7.8, 7.8));
                break;
            default: Filled(ArrowPointer); break;
        }
        dc.Pop();
    }
}
