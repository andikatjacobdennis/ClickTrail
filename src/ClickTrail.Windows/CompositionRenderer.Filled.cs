using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>Letters filled with a picture or a clip, seen through them as through a window; and a clip's picture at a moment.</summary>
public sealed partial class CompositionRenderer
{
    private Typeface? _heavy;
    /// <summary>The heaviest letters, which show the most of what fills them; the video's own title font when it has one.</summary>
    private Typeface HeavyFace => _fonts?.For(Bold) is { } own && !ReferenceEquals(own, Bold) ? Bold : _heavy ??= new(Ui, FontStyles.Normal, FontWeights.Black, FontStretches.Normal);

    /// <summary>What fills a card's title: its own picture or clip, or the one that all titles have. Not on the panel of a split card.</summary>
    private TextFill? TitleFillOf(Scene s) =>
        s.Kind != SceneKind.Card || (s.Layout ?? C.Canvas.CardLayout) == CardLayout.Split ? null : s.TitleFill ?? (s.TitleColors is null ? C.Canvas.TitleFill : null);

    private readonly Dictionary<string, double> _filledSizes = new(StringComparer.Ordinal);

    /// <summary>The size of a filled title: as large as its words allow, on one line, or on two or three where that makes them larger.</summary>
    private double FilledSize(string text, IReadOnlyList<TitleMarks.Span> marks, double room, double tallest, double usual)
    {
        string key = string.Create(CultureInfo.InvariantCulture, $"{text}|{room:R}|{tallest:R}|{string.Join(',', marks.Select(m => m.Start + "+" + m.Length))}");
        if (_filledSizes.TryGetValue(key, out double known)) return known;
        double largest = usual;
        for (int lines = 1; lines <= 3; lines++)
        {
            double size = LargestIn(text, marks, room, lines, tallest, HeavyFace);
            if (size > largest * 1.15) largest = size;
        }
        if (_filledSizes.Count > 60) _filledSizes.Clear();
        return _filledSizes[key] = largest;
    }

    /// <summary>How long a scene shows, in seconds.</summary>
    private double LengthOf(Scene s) => C.Scenes.FindIndex(x => ReferenceEquals(x, s)) is >= 0 and var i ? _timeline.Lengths[i] : 6;

    /// <summary>
    /// Puts the picture or clip of a card's title into its letters, when it has one: the title as it stands at
    /// <paramref name="at"/>. Returns the letters' ink, for a title drawn word by word.
    /// </summary>
    /// <param name="measure">The whole title, laid out as it will stand.</param>
    /// <param name="floor">On a picture: how light every part of its letters has to be, 0 to 1.</param>
    private Brush? FillTitle(Scene s, FormattedText measure, Point at, double size, double local, FormattedText? title, IReadOnlyList<TitleMarks.Span> marks, Brush accent, double? floor = null)
    {
        if (TitleFillOf(s) is not { } fill) return null;
        var ink = floor is null ? ((SolidColorBrush)CardText).Color : Colors.White;
        if (WindowOf(fill, InkRoom(measure, at), local, LengthOf(s), size, ink, Paper, floor) is not { } window) return null;
        if (title is not null) Dress(title, window, marks, accent);
        return window;
    }

    /// <summary>How light every part of a filled title is that stands in a picture, and the grey that is as light.</summary>
    private const double TitleFloor = 0.36;
    private static readonly Color TitleGrey = Color.FromRgb(163, 163, 163);

    /// <summary>The letters of a text element: heavy when a picture is seen through them.</summary>
    private Typeface FaceOfText(Element e) =>
        FaceOf(e.Font, e.TextFill is not null ? HeavyFace : e.Style == "big" || e.Style is null && e.Behind.Of is not null ? Bold : SemiBold);

    /// <summary>What fills a text element's letters, for the room they take, and its name while it stays the same; none for letters in a colour.</summary>
    private (Func<Rect, Brush?>? Window, string? Name) WindowOf(ElementNow n, double size, Color ink, Color ground)
    {
        if (n.E.TextFill is not { } fill) return (null, null);
        double end = double.IsInfinity(n.P.End) ? _timeline.Lengths[n.Scene.Index] : n.P.End;
        string? name = fill.Clip is not null || fill.Drift != 0 || fill.Image is null ? null
            : string.Create(CultureInfo.InvariantCulture, $"{FileName(fill.Image)}|{fill.X:R}|{fill.Y:R}|{fill.Zoom:R}|{fill.Readable}|{fill.Fix?.Signature}|{ground}");
        return (room => WindowOf(fill, room, n.Age, end - n.P.Start, size, ink, ground), name);
    }

    /// <summary>The colour of the edge or the shadow round letters of an ink.</summary>
    private static Color EdgeOf(Color ink) => LookCheck.Contrast(ink, Colors.Black) >= LookCheck.Contrast(ink, Colors.White) ? Color.FromRgb(0x0B, 0x11, 0x1C) : Colors.White;

    /// <summary>The room that a text's letters and formulae take, drawn at a place.</summary>
    private static Rect InkRoom(FormattedText t, Point at)
    {
        var room = t.BuildGeometry(at)?.Bounds ?? Rect.Empty;
        if (MathIn.TryGetValue(t, out var spots))
            foreach (var s in spots) if (t.BuildHighlightGeometry(at, s.Index, s.Length) is { } part) room.Union(part.Bounds);
        return room;
    }

    /// <summary>Letters in a picture; marked words keep the accent colour.</summary>
    private static void Dress(FormattedText t, Brush window, IReadOnlyList<TitleMarks.Span> marks, Brush accent)
    {
        t.SetForegroundBrush(window);
        InkFormulae(t, window);
        Marked(t, marks, accent);
    }

    // ------------------------------------------------------------------ the picture behind the letters

    /// <summary>The least that letters filled with a picture stand out from what they are on: large ones, and small ones.</summary>
    private const double LargeInk = 3.3, SmallInk = 4.9;

    /// <summary>The ink that shows a picture or a clip through letters. Null when its file cannot be read: the letters are then plain.</summary>
    /// <param name="room">Where the letters are.</param>
    /// <param name="age">For how long they have shown, in seconds, of <paramref name="lasts"/>.</param>
    /// <param name="em">The letters' size.</param>
    /// <param name="ink">The letters' own colour: it shows where the picture is clear.</param>
    /// <param name="ground">What they stand on.</param>
    /// <param name="floor">In place of a ground: how light (0 to 1) every part of the letters has to be.</param>
    private Brush? WindowOf(TextFill fill, Rect room, double age, double lasts, double em, Color ink, Color ground, double? floor = null)
    {
        if (room.IsEmpty || room.Width < 1 || room.Height < 1) return null;
        room.Inflate(em * 0.03, em * 0.03);
        var (up, limit) = floor is { } least ? (true, least)
            : PictureInk.On(PictureInk.Light(ground.R, ground.G, ground.B), em * 1080 / Math.Min(_width, _height) >= 32 ? LargeInk : SmallInk);
        string changed = string.Create(CultureInfo.InvariantCulture, $"ink|{ink}|{(fill.Readable ? up ? "up" : "down" : "as it is")}|{(fill.Readable ? limit : 0):0.0000}");
        BitmapSource Made(BitmapSource from)
        {
            var (px, w, h) = StraightPixels(from);
            if (fill.Readable) PictureInk.Keep(px, up, limit, ink.R, ink.G, ink.B); else PictureInk.Under(px, ink.R, ink.G, ink.B);
            var made = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, px, w * 4);
            made.Freeze();
            return made;
        }

        // As large as covers the letters, and when it moves, all the way it goes.
        double pw, ph, way = fill.Clip is null ? Math.Abs(fill.Drift) * room.Width : 0;
        double Cover() => Math.Max(Math.Max(room.Width / pw, room.Height / ph) * fill.Zoom, (room.Width + way) / pw);
        BitmapSource? picture;
        if (fill.Clip is { } clip)
        {
            if (Clips.Facts(clip) is not { } facts) return null;
            (pw, ph) = (facts.Width, facts.Height);
            int width = (int)Math.Clamp(Math.Ceiling(pw * Cover() / 64) * 64, 64, Math.Min(facts.Width, 3840));
            picture = ClipAt(clip, facts, width, fill.Playing, age, fill.Fix, changed, Made, ShotOf(fill.Repair, clip, fill.Playing, lasts, facts));
        }
        else
        {
            if (Image(fill.Image, fix: fill.Fix, standIn: false) is not { } whole) return null;
            (pw, ph) = (whole.PixelWidth, whole.PixelHeight);
            var sized = SizedFor(whole, pw * Cover());
            string name = string.Create(CultureInfo.InvariantCulture, $"{FileName(fill.Image!)}|{fill.Fix?.Signature}|{sized.PixelWidth}x{sized.PixelHeight}|{changed}");
            int at = _inkPictures.FindIndex(p => p.Name == name);
            if (at < 0)
            {
                _inkPictures.Insert(at = 0, (name, PictureFingerprint.Named(Made(sized), name)));
                if (_inkPictures.Count > 6) _inkPictures.RemoveAt(6);
            }
            picture = _inkPictures[at].Picture;
        }
        if (picture is null) return null;
        double k = Cover(), wide = pw * k, high = ph * k, part = Math.Clamp(age / Math.Max(0.1, lasts), 0, 1);
        // Moving to the right, the picture's left comes into view.
        double left = fill.X * Math.Max(0, wide - room.Width - way) + way * (fill.Drift > 0 ? 1 - part : part), top = fill.Y * Math.Max(0, high - room.Height);
        var brush = new ImageBrush(picture) { ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(room.X - left, room.Y - top, wide, high), Stretch = Stretch.Fill };
        RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.HighQuality);
        brush.Freeze();
        return brush;
    }

    private readonly List<(string Name, BitmapSource Picture)> _inkPictures = new();


    // ------------------------------------------------------------------ for the check of how text reads

    /// <summary>The colour letters have at a place of the frame, when they are filled with a picture; null for letters in a plain ink.</summary>
    internal static Func<Point, Color?>? PictureOfInk(Brush? ink, Matrix toFrame)
    {
        if (ink is not ImageBrush { ImageSource: BitmapSource picture, ViewportUnits: BrushMappingMode.Absolute } brush || !toFrame.HasInverse || picture.PixelWidth < 2) return null;
        var back = (brush.Transform?.Value ?? Matrix.Identity) * toFrame;
        if (!back.HasInverse) return null;
        back.Invert();
        var place = brush.Viewport;
        var pixel = new byte[4];
        var straight = picture.Format == PixelFormats.Bgr32 ? picture : new FormatConvertedBitmap(picture, PixelFormats.Bgr32, null, 0);
        return p =>
        {
            var q = back.Transform(p);
            double u = (q.X - place.X) / place.Width, v = (q.Y - place.Y) / place.Height;
            if (u is < 0 or >= 1 || v is < 0 or >= 1) return null;
            straight.CopyPixels(new Int32Rect((int)(u * straight.PixelWidth), (int)(v * straight.PixelHeight), 1, 1), pixel, 4, 0);
            return Color.FromRgb(pixel[2], pixel[1], pixel[0]);
        };
    }

    // ------------------------------------------------------------------ a clip's picture at a moment

    /// <summary>
    /// The picture a clip shows <paramref name="age"/> seconds after it came in, <paramref name="width"/> pixels wide, its colours
    /// changed. While a frame is only described, a stand-in known by the same name. Null when it cannot be read.
    /// </summary>
    /// <param name="more">What else makes this picture different, for its name.</param>
    /// <param name="then">What is still done to it.</param>
    private BitmapSource? ClipAt(string path, (int Width, int Height, double Seconds, double Rate) facts, int width, ClipPlay play, double age, PictureFix? fix, string? more = null, Func<BitmapSource, BitmapSource>? then = null, ClipRepairer.Shot? shot = null)
    {
        if (shot is { } put) more = more is null ? put.Name : put.Name + "|" + more;
        BitmapSource? Of(int n) => shot is { } s ? Clips.Repairs.Of(s)?.Picture(n, width) : Clips.Get(path, n, width);
        var (number, between) = play.At(age, facts.Seconds, facts.Rate);
        string name = string.Create(CultureInfo.InvariantCulture, $"clip|{FileName(path)}|{width}|{number}|{between:R}|{fix?.Signature}{(more is null ? "" : "|" + more)}");
        if (_describing)
        {
            _standIn = true;
            return PictureFingerprint.StandIn(name);
        }
        int at = _clipShown.FindIndex(c => c.Name == name);
        if (at < 0)
        {
            if (Of(number) is not { } picture) return null;
            if (between > 0 && Of(number + 1) is { } next && !ReferenceEquals(next, picture)) picture = InBetween.Make(picture, next, between);
            if (fix is { Any: true }) picture = Fixed(picture, fix, () => ClipMatch(path, facts, width, fix));
            if (then is not null) picture = then(picture);
            // Known by where it comes from, as its stand-in is.
            _clipShown.Insert(at = 0, (name, PictureFingerprint.Named(picture, name)));
            if (_clipShown.Count > 4) _clipShown.RemoveAt(4);
        }
        return _clipShown[at].Picture;
    }
}
