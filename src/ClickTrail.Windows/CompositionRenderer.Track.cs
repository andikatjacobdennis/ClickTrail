using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>
/// Elements that lie on flat surfaces in filmed clips (see <see cref="ElementTrack.OnSurface"/>). Such an element is drawn
/// flat first, in a frame of its own with the surface's shape, and that picture is then laid onto the surface's four corners
/// as part of the clip's picture: so whatever happens to the clip (moved, tilted, faded, seen by the scene's camera) happens
/// to it too.
/// </summary>
public sealed partial class CompositionRenderer
{
    /// <summary>Above 0 while what lies on a surface is drawn: the surface is the frame then.</summary>
    private int _onSurface;
    /// <summary>The surface's own colour while something on it is drawn: letters have to read on it.</summary>
    private Color? _surface;
    /// <summary>For the page of checks: of a clip and what lies in it, only this element is drawn.</summary>
    private PlannedElement? _onlyInClip;

    private static bool LiesOn(Element e) => e.Track is { OnSurface: true };

    /// <summary>How large the letters of a text on a surface were drawn, in pixels of the frame, at the last picture made: for the checks.</summary>
    internal Dictionary<PlannedElement, double> LettersSeen { get; } = new(ReferenceEqualityComparer.Instance);

    /// <summary>The accent as it reads on the surface.</summary>
    private Color AccentOnSurface(Color surface)
    {
        var ink = ((SolidColorBrush)ContrastOn(surface)).Color;
        var c = Accent;
        for (double k = 0.1; LookCheck.Contrast(c, surface) < 3 && k <= 1.001; k += 0.1) c = Mix(Accent, ink, k);
        return c;
    }

    // ------------------------------------------------------------------ where it is

    /// <summary>
    /// Where the four corners of a surface are in the clip's picture as it is shown at a moment (from its middle, in widths),
    /// and how well what lies on it is seen; null when it is not.
    /// </summary>
    /// <param name="age">Seconds since the clip's element came in.</param>
    private ((double X, double Y)[] Corners, double Seen, SurfaceWay Way)? OnFilm(SceneNow now, PlannedElement film, double age, ElementTrack track)
    {
        if (Clips.Facts(film.Element.Clip!) is not { } facts || WayOfSurface(now.Length, film, track) is not { } way) return null;
        var (number, between) = (film.Element.Play ?? new ClipPlay()).At(age, facts.Seconds, facts.Rate);
        if (between <= 0.01) between = 0;
        double seen = way.Seen(number);
        if (between > 0) { double next = way.Seen(number + 1); seen = seen > 0 && next > 0 ? seen + (next - seen) * between : 0; }
        if (seen <= 0) return null;
        var steady = ShotOf(now.Length, film, facts) is { } shot ? Clips.Repairs.Of(shot)?.Steady : null;
        var corners = On(number);
        if (between > 0) corners = corners.Zip(On(number + 1), (a, b) => (a.X + (b.X - a.X) * between, a.Y + (b.Y - a.Y) * between)).ToArray();
        return (corners, seen, way);

        (double X, double Y)[] On(int n) => steady is null ? way.Corners(n) : way.Corners(n).Select(c => steady.Shown(n, c.X, c.Y)).ToArray();
    }

    /// <summary>The way of a surface through all that is shown of a clip; null when the clip cannot be read.</summary>
    internal SurfaceWay? WayOfSurface(double sceneLength, PlannedElement film, ElementTrack track)
    {
        if (film.Element.Clip is not { Length: > 0 } clip || Clips.Facts(clip) is not { } facts) return null;
        var (from, to) = Played(film.Element.Play ?? new ClipPlay(), Math.Round((double.IsInfinity(film.End) ? sceneLength : film.End) - film.Start, 3), facts.Seconds);
        return Clips.Repairs.Surface(clip, track, from, to);
    }

    /// <summary>The middle of what an element lies on, in the frame, for the page of checks.</summary>
    private Point? MiddleOnSurface(SceneNow now, PlannedElement p, double t)
    {
        if (p.Element.Track is not { } track || now.Plan.Find(track.On) is not { Element.Clip: { Length: > 0 } clip } film || Clips.Facts(clip) is not { } facts || OnFilm(now, film, Math.Max(0, t - film.Start), track) is not { } there) return null;
        var f = StateOf(now, film, t);
        var (w, _) = PictureSize(film.Element, f, facts.Width, facts.Height);
        double k = w * f.Scale, x = there.Corners.Average(c => c.X) * k * f.ScaleX, y = there.Corners.Average(c => c.Y) * k * f.ScaleY, a = f.Rotation * Math.PI / 180;
        return new Point(f.X * _width + x * Math.Cos(a) - y * Math.Sin(a), f.Y * _height + x * Math.Sin(a) + y * Math.Cos(a));
    }

    // ------------------------------------------------------------------ the clip with what lies in it

    /// <summary>Fills a box with an element's picture, and lays onto it what lies on surfaces in it.</summary>
    private void DrawWithSurfaces(DrawingContext dc, ElementNow n, Shown picture, Rect box)
    {
        if (_onlyInClip is null) DrawCovering(dc, picture, box);
        if (n.E.Clip is not { Length: > 0 } || n.E.Id is not { } id || _onSurface > 2) return;
        foreach (var p in n.Scene.Plan.Items)
            if (p.Element.Track is { OnSurface: true } track && track.On == id && (_onlyInClip is null || ReferenceEquals(p, _onlyInClip)) && OnFilm(n.Scene, n.P, n.Age, track) is { } there)
                LayOn(dc, n, p, there.Corners, there.Seen, there.Way, picture, box);
    }

    /// <summary>
    /// What lies on a surface is drawn with its clip. For the page of checks, which asks for one element alone, the clip is
    /// drawn with nothing but that element in it.
    /// </summary>
    private void DrawInItsClip(ref DrawingContext dc, Sheet? sheet, SceneNow now, PlannedElement p)
    {
        if (!OnlyOne(now.Index) || _onlyInClip is not null || now.Plan.Find(p.Element.Track!.On) is not { } film) return;
        _onlyInClip = p;
        try { DrawElement(ref dc, sheet, now, film); }
        finally { _onlyInClip = null; }
    }

    private readonly Dictionary<string, (BitmapSource Picture, byte[] Pixels)> _flats = new(StringComparer.Ordinal);

    private void LayOn(DrawingContext dc, ElementNow n, PlannedElement p, (double X, double Y)[] corners, double seen, SurfaceWay way, Shown picture, Rect box)
    {
        // The surface as a flat frame, as large as fits the video's own.
        double shape = Math.Clamp(way.Shape, 0.04, 25);
        int fw = Math.Max(8, (int)Math.Round(Math.Min(_width, _height * shape))), fh = Math.Max(8, (int)Math.Round(Math.Min(_height, _width / shape)));
        // The clip's picture is as large as its box, or larger where the box cuts it.
        double wide = picture.Width * Math.Max(box.Width / picture.Width, box.Height / picture.Height);
        var at = corners.Select(c => (X: box.X + box.Width / 2 + c.X * wide, Y: box.Y + box.Height / 2 + c.Y * wide)).ToArray();
        if (Plane.Of(new[] { (0.0, 0.0), (fw, 0.0), (fw, (double)fh), (0.0, fh) }, at) is not { Real: true } lie) return;

        var flat = new DrawingGroup();
        var (width, height, surface) = (_width, _height, _surface);
        try
        {
            (_width, _height, _surface) = (fw, fh, Color.FromRgb(way.Ground.R, way.Ground.G, way.Ground.B));
            _onSurface++;
            var now = n.T == n.Scene.T ? n.Scene : new SceneNow { Index = n.Scene.Index, Scene = n.Scene.Scene, Plan = n.Scene.Plan, T = n.T, Seen = n.Scene.Seen, Length = n.Scene.Length };
            using var d = flat.Open();
            var into = d;
            // What reaches past the surface goes on in its plane, but not to where that plane meets the camera.
            var room = new Rect(0, 0, fw, fh);
            foreach (double more in new[] { 0.4, 0.15, 0.04 })
            {
                var all = Rect.Inflate(room, more * fw, more * fh);
                if (new[] { all.TopLeft, all.TopRight, all.BottomRight, all.BottomLeft }.All(c => lie.G * c.X + lie.H * c.Y + 1 > 0.2)) { room = all; break; }
            }
            into.PushClip(new RectangleGeometry(room));
            DrawElement(ref into, null, now, p);
            into.Pop();
        }
        finally
        {
            _onSurface--;
            (_width, _height, _surface) = (width, height, surface);
        }
        if (flat.Bounds.IsEmpty) return;

        // Made once, a little larger than it is ever shown, so that its letters stay sharp.
        double zoom = Math.Clamp(Math.Max(0.05, n.S.Scale) * Math.Max(n.S.ScaleX, n.S.ScaleY) * (_onSurface == 0 && n.E.Fixed != true ? ScaleOf(CameraAt(n.Scene, 1)) : 1), 0.1, 6);
        var largest = way.Largest;
        double shown = Math.Max(largest.Across * wide / fw, largest.Down * wide / fh) * zoom;
        double scale = Math.Clamp(Math.Pow(2, Math.Ceiling(Math.Log2(Math.Max(0.02, shown) * 1.45) * 2) / 2), 0.05, 4);
        string slot = "surface " + ItemName(n.Scene, p) + "/" + n.Copy + "/" + _onSurface;
        byte[]? pixels = null;
        if (OwnPicture(flat, slot, "surface", 0, scale, (px, _, _) => pixels = px) is not { } own) return;
        var r = own.At;
        var target = new[] { lie.At(r.Left, r.Top), lie.At(r.Right, r.Top), lie.At(r.Right, r.Bottom), lie.At(r.Left, r.Bottom) };

        // On the frame's own pixels where the clip stands still; finer where it is shown larger.
        double fine = zoom < 1.03 ? 1 : Math.Min(3, Math.Ceiling(zoom * 2 - 0.1) / 2), ax = Part(n.S.X * _width), ay = Part(n.S.Y * _height);
        double left = Math.Max(box.Left, target.Min(c => c.X)), top = Math.Max(box.Top, target.Min(c => c.Y)), right = Math.Min(box.Right, target.Max(c => c.X)), bottom = Math.Min(box.Bottom, target.Max(c => c.Y));
        if (right - left < 1 || bottom - top < 1) return;
        double x0 = Math.Floor(left + ax) - 1 - ax, y0 = Math.Floor(top + ay) - 1 - ay;
        int w = (int)Math.Ceiling((right - x0 + 1) * fine), h = (int)Math.Ceiling((bottom - y0 + 1) * fine);
        var moved = target.Select(c => ((c.X - x0) * fine, (c.Y - y0) * fine)).ToArray();
        var mode = p.Element.Blend;
        // What it blends with is the clip's own picture.
        string? under = mode == ElementBlend.Normal ? "" : PictureFingerprint.NameOf(picture.Picture) is { } film ? FormattableString.Invariant($"|{mode}|{film}|{picture.Width}x{picture.Height}|{box.X:F3},{box.Y:F3},{box.Width:F3},{box.Height:F3}|{seen:F3}") : null;
        string? known = PictureFingerprint.NameOf(own.Picture) is { } from && under is not null ? $"laid|{from}|{string.Join(";", moved.Select(c => FormattableString.Invariant($"{c.Item1:F3},{c.Item2:F3}")))}|{x0:F3},{y0:F3},{w}x{h}{under}" : null;
        BitmapSource laid;
        if (_describing && known is not null)
        {
            _standIn = true;
            laid = PictureFingerprint.StandIn(known);
        }
        else
        {
            int pw = own.Picture.PixelWidth, ph = own.Picture.PixelHeight;
            if (pixels is null)
            {
                if (_flats.TryGetValue(slot, out var kept) && ReferenceEquals(kept.Picture, own.Picture)) pixels = kept.Pixels;
                else own.Picture.CopyPixels(pixels = new byte[pw * ph * 4], pw * 4, 0);
            }
            if (_flats.Count > 12) _flats.Clear();
            _flats[slot] = (own.Picture, pixels);
            var made = PerspectiveWarp.Into(pixels, pw, ph, moved, w, h);
            if (mode != ElementBlend.Normal)
            {
                if (seen < 1) for (int i = 0; i < made.Length; i++) made[i] = (byte)(made[i] * seen + 0.5);
                made = PixelEffectWork.Blended(Raster(d => DrawCovering(d, picture, box), w, h, new Matrix(fine, 0, 0, fine, -x0 * fine, -y0 * fine)), made, mode);
            }
            laid = BitmapSource.Create(w, h, 96, 96, PixelFormats.Pbgra32, null, made, w * 4);
            laid.Freeze();
            if (known is not null) PictureFingerprint.NameAs(laid, known);
        }
        var placed = new DrawingGroup();
        bool still = fine == 1 && Math.Abs(zoom - 1) < 1e-6 && n.S.Rotation == 0 && n.In >= 1 && n.Out <= 0;
        RenderOptions.SetBitmapScalingMode(placed, still ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality);
        using (var g = placed.Open()) g.DrawImage(laid, new Rect(x0, y0, w / fine, h / fine));
        dc.PushClip(new RectangleGeometry(box));
        if (seen < 1 && mode == ElementBlend.Normal) dc.PushOpacity(seen);
        dc.DrawDrawing(placed);
        if (seen < 1 && mode == ElementBlend.Normal) dc.Pop();
        dc.Pop();
        if (p.Element.Type == ElementType.Text && _lettersOn is { } letters)
        {
            // As high as they are in the middle of the surface.
            var (a, b) = (lie.At(fw / 2.0, fh / 2.0 - letters / 2), lie.At(fw / 2.0, fh / 2.0 + letters / 2));
            LettersSeen[p] = Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y)) * zoom;
        }

        static double Part(double v) => v - Math.Floor(v);
    }

    // ------------------------------------------------------------------ how large it is on the surface

    /// <summary>A picture or a plain area without a size of its own covers the surface.</summary>
    private static void LaidOn(Element e, ref MotionState s)
    {
        bool covers = e.Type is ElementType.Image or ElementType.Compare || e.Type == ElementType.Shape && e.Shape is null or "rect" or "round";
        if (covers && !double.IsFinite(s.Width) && !double.IsFinite(s.Height)) (s.Width, s.Height) = (1, 1);
    }

    private readonly Dictionary<(PlannedElement, int, int), double> _fits = new();

    /// <summary>What makes a thing without a width or height of its own as large as fits on the surface: the same all the time it shows.</summary>
    private double FitOn(SceneNow now, PlannedElement p)
    {
        var e = p.Element;
        if (e.Type is ElementType.Text or ElementType.Image or ElementType.Compare || e.Width is not null || e.Height is not null || e.Type == ElementType.Shape && e.Shape is null or "rect" or "round" or "line" or "arrow" or "path") return 1;
        if (_fits.TryGetValue((p, _width, _height), out double known)) return known;
        double w = 0, h = 0, end = double.IsInfinity(p.End) ? Math.Max(now.Length, p.Start + 1) : p.End;
        foreach (double share in new[] { 0.02, 0.5, 0.98 })
        {
            double t = p.Start + (end - p.Start) * share;
            var s = StateOf(now, p, t);
            s.Size = 1;
            var tried = new DrawingGroup();
            using var d = tried.Open();
            var box = DrawKind(d, new ElementNow { Scene = now, P = p, T = t, S = s });
            if (!box.IsEmpty) (w, h) = (Math.Max(w, box.Width), Math.Max(h, box.Height));
        }
        return _fits[(p, _width, _height)] = w < 1 || h < 1 ? 1 : 0.9 * Math.Min(_width / w, _height / h);
    }

    /// <summary>How high the letters of the text drawn last are, in the flat frame.</summary>
    private double? _lettersOn;
    private readonly Dictionary<string, double> _largestLetters = new(StringComparer.Ordinal);

    /// <summary>The letters of a text on a surface: as large as fits, times its own size; and the width its lines may take.</summary>
    private (double Size, double Width) LettersOn(ElementNow n, bool panel)
    {
        var e = n.E;
        double width = (double.IsFinite(n.S.Width) ? n.S.Width : 0.9) * _width, tall = 0.9 * _height;
        string key = string.Create(CultureInfo.InvariantCulture, $"{e.Text}\u0001{width:R}|{_width}x{_height}|{e.Font}|{e.Style}|{e.Align}|{panel}");
        if (!_largestLetters.TryGetValue(key, out double most))
        {
            double low = Math.Max(6, _height * 0.01), high = Math.Max(low * 2, _height);
            for (int i = 0; i < 11; i++)
            {
                double size = Math.Sqrt(low * high), side = panel ? size * 1.1 : 0, over = panel ? size * 0.6 : 0;
                bool fits = width - side > size * 0.3;
                if (fits)
                {
                    var laid = Lay(e.Text!, size, width - side, FaceOfText(e), e.Align, Colors.White, even: false);
                    fits = laid.Size > size * 0.999 && laid.Ink.Width <= width - side + 0.5 && laid.Ink.Height <= tall - over && laid.Baselines.Count < 14;
                }
                if (fits) low = size; else high = size;
            }
            if (_largestLetters.Count > 200) _largestLetters.Clear();
            _largestLetters[key] = most = low;
        }
        double own = most * n.S.Size;
        _lettersOn = own;
        return (own, width - (panel ? own * 1.1 : 0));
    }
}
