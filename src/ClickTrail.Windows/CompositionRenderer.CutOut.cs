using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>Text between the background of a picture and what stands in front in it: the subject is cut out and drawn again over the text.</summary>
public sealed partial class CompositionRenderer
{
    /// <summary>The subject of a picture file, cut out of it as it is shown here; null when the picture cannot be read.</summary>
    internal CutPicture? CutOf(string? path, PictureSubject s, PictureFix? fix)
    {
        if (string.IsNullOrWhiteSpace(path) || s.Box is null && s.Mask is null || Image(path, fix: fix, standIn: false) is not { } picture) return null;
        string? mask = s.Mask is { Length: > 0 } m ? WorkedOut.Stamp(m) ?? "none" : null;
        return PictureCuts.Of(picture, (WorkedOut.Stamp(path) ?? path) + "|" + fix?.Signature, s, mask, () => Image(s.Mask, standIn: false));
    }

    /// <summary>The subject of the scene's own picture; null when it has none.</summary>
    private CutPicture? CutOf(Scene s) => s.Subject is not { } subject ? null
        : CutOf(s.Kind == SceneKind.Step ? s.Step is { } n && _screenshots.TryGetValue(n, out var path) ? path : null : s.Image, subject, FixOf(s));

    /// <summary>While a picture element is drawn again over the text behind its subject: only its subject.</summary>
    private bool _onlySubject;

    /// <summary>The parts of a scene whose own picture has text behind its subject: 0 all at once, 1 only what is behind that text, 2 only what is in front of it.</summary>
    private int _part;
    /// <summary>Where the scene's own picture was drawn in the part behind (before the scene's camera), and what it is cut to.</summary>
    private (Rect Placed, Rect Room, double Radius)? _partAt;

    private static bool IsSeen(PlannedElement p, double t) => t >= p.Start && t < p.End + (p.Element.Repeat?.Delay ?? 0) * ((p.Element.Repeat?.Count ?? 1) - 1);

    /// <summary>The elements that stand behind a subject at this moment, as they are drawn; null when there are none.</summary>
    private DrawingGroup? Between(SceneNow now, string of)
    {
        var those = now.Plan.Items.Where(p => p.Element.Behind.Of == of && IsSeen(p, now.T)).ToList();
        if (those.Count == 0) return null;
        var words = new DrawingGroup();
        using (var d = words.Open())
        {
            var into = d;
            foreach (var p in those) DrawElement(ref into, null, now, p);
        }
        return words.Children.Count == 0 ? null : words;
    }

    /// <summary>What stands behind the subject of a picture element, then that subject again.</summary>
    private void DrawBehindSubject(ref DrawingContext dc, Sheet? sheet, SceneNow now, PlannedElement picture)
    {
        if (picture.Element is not { Id: { } id, Subject: { } subject } || Between(now, id) is not { } words) return;
        dc.DrawDrawing(words);
        _onlySubject = true;
        try
        {
            if (subject.Shadow > 0 && Stand(now, picture, now.T, 0) is { } stands) DrawSubjectShadow(dc, words, stands.Drawing, subject.Shadow * stands.Opacity, Matrix.Identity, ItemName(now, picture));
            DrawElement(ref dc, null, now, picture);
        }
        finally { _onlySubject = false; }
    }

    /// <summary>The scene's own picture with what stands behind its subject.</summary>
    /// <returns>False when nothing stands there at this moment: the scene is drawn as any other.</returns>
    private bool DrawInParts(DrawingContext dc, SceneNow now, Matrix moved, Action<DrawingContext> content)
    {
        if (now.Scene.Subject is not { } subject || Between(now, ElementBehind.Own) is not { } words || CutOf(now.Scene) is not { } cut) return false;
        _partAt = null;
        void Part(int which)
        {
            _part = which;
            if (!moved.IsIdentity) { _offGrid++; dc.PushTransform(new MatrixTransform(moved)); }
            content(dc);
            if (!moved.IsIdentity) { dc.Pop(); _offGrid--; }
            _part = 0;
        }
        Part(1);
        dc.DrawDrawing(words);
        if (_partAt is not { } at) return true;
        if (subject.Shadow > 0)
        {
            var own = new DrawingGroup();
            using (var d = own.Open()) DrawCut(d, cut, at.Placed);
            DrawSubjectShadow(dc, words, own, subject.Shadow, moved, "scene");
        }
        Part(2);
        return true;
    }

    /// <summary>The scene's picture as it is in the part of the scene being drawn: whole, or only its subject again over what stands behind it.</summary>
    /// <returns>True when the rest of the scene is not to be drawn now.</returns>
    private bool DrawPart(DrawingContext dc, Scene s, BitmapSource shown, BitmapSource image, Rect placed, Rect room, double radius)
    {
        if (_part == 1) { _partAt = (placed, room, radius); return true; }
        // After a click that changed the screen the subject of the picture before it is no longer there.
        if (_part == 2 && ReferenceEquals(shown, image) && CutOf(s) is { } cut) DrawCut(dc, cut, placed);
        return false;
    }

    /// <summary>A cut-out where it lies in its picture.</summary>
    private void DrawCut(DrawingContext dc, CutPicture cut, Rect whole)
    {
        var at = new Rect(whole.X + cut.At.X * whole.Width, whole.Y + cut.At.Y * whole.Height, cut.At.Width * whole.Width, cut.At.Height * whole.Height);
        var picture = SizedFor(cut.Picture, at.Width);
        if (!ReferenceEquals(picture, cut.Picture)) PictureCuts.Same(picture, cut);
        dc.DrawImage(picture, at);
    }

    /// <summary>The shadow a subject throws on what stands behind it, and only on that.</summary>
    private void DrawSubjectShadow(DrawingContext dc, DrawingGroup words, DrawingGroup subject, double strength, Matrix moved, string slot)
    {
        double r = 15 * U;
        if (OwnPicture(subject, "subject " + slot, FormattableString.Invariant($"subject|{strength:R}|{r:R}"), 45 * U, 0.5, (px, w, h) => PixelBlur.Blur(PixelEffectWork.Tinted(px, 0, 0, 0, 0.9 * Math.Min(1, strength)), w, h, r * 0.5)) is not { } dark) return;
        PictureCuts.HidesNothing(dark.Picture);
        var whole = new Rect(0, 0, _width, _height);
        dc.PushOpacityMask(new DrawingBrush(words) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = whole, ViewportUnits = BrushMappingMode.Absolute, Viewport = whole, Stretch = Stretch.None });
        dc.DrawRectangle(Brushes.Transparent, null, whole);
        var (dx, dy) = LightFall(14 * U);
        dc.PushTransform(new TranslateTransform(dx, dy));
        if (!moved.IsIdentity) dc.PushTransform(new MatrixTransform(moved));
        dc.DrawImage(dark.Picture, dark.At);
        if (!moved.IsIdentity) dc.Pop();
        dc.Pop();
        dc.Pop();
    }

    /// <summary>An image element's subject alone, just where the whole picture has it.</summary>
    private Rect DrawSubjectOf(DrawingContext dc, ElementNow n, Shown picture)
    {
        var e = n.E;
        if (e.Subject is not { } subject || CutOf(e.Step is { } step ? _screenshots.GetValueOrDefault(step) : e.Image, subject, e.Step is null ? e.Fix : e.Fix ?? C.Fix) is not { } cut) return Rect.Empty;
        void Covering(DrawingContext d, Rect room)
        {
            double k = Math.Max(room.Width / picture.Width, room.Height / picture.Height), w = picture.Width * k, h = picture.Height * k;
            DrawCut(d, cut, new Rect(room.X + (room.Width - w) / 2, room.Y + (room.Height - h) / 2, w, h));
        }
        if (e.Style == "full")
        {
            var all = new Rect(-_width / 2.0, -_height / 2.0, _width, _height);
            dc.PushClip(new RectangleGeometry(all));
            Covering(dc, all);
            dc.Pop();
            return all;
        }
        var (bw, bh) = BoxSize(n.S, picture.Width, picture.Height);
        var box = new Rect(-bw / 2, -bh / 2, bw, bh);
        double r = e.Frame is not null ? 6 * U : (e.Radius ?? (e.Image is not null && HasClearParts(picture.Picture) ? 0 : 14)) * U;
        if (r > 0) dc.PushClip(new RectangleGeometry(box, r, r));
        else dc.PushClip(new RectangleGeometry(box));
        Covering(dc, box);
        dc.Pop();
        if (e.Frame is not { } frame) return box;
        // It turns and grows about the same place as the device it is shown on.
        var scrap = new DrawingGroup();
        using var s = scrap.Open();
        return DrawDevice(s, frame, box, e.Title, IsLight(Paper), _ => { });
    }

    // ------------------------------------------------------------------ a card whose title stands in its picture

    /// <summary>Where a title stands in a picture, and how it is seen there.</summary>
    /// <param name="Size">The size of its letters.</param>
    /// <param name="Room">How wide its lines may be.</param>
    /// <param name="Top">Its upper edge, in pixels of the frame.</param>
    /// <param name="Dim">How much the picture behind it is darkened (or lightened, for dark letters).</param>
    internal readonly record struct TitlePlace(double Size, double Room, double Top, double Height, bool Dark, double Dim, double Hidden, double Worst);

    private readonly Dictionary<string, TitlePlace> _titlePlaces = new(StringComparer.Ordinal);

    /// <summary>Where a picture lies when it fills the frame: what stands in front in it is brought to the middle as far as there is picture.</summary>
    private Rect CoverPlace(BitmapSource picture, CutPicture? cut)
    {
        double k = Math.Max(_width / (double)picture.PixelWidth, _height / (double)picture.PixelHeight), w = picture.PixelWidth * k, h = picture.PixelHeight * k;
        double u = cut is null ? 0.5 : cut.At.X + cut.At.Width / 2, v = cut is null ? 0.5 : cut.At.Y + cut.At.Height / 2;
        return new Rect(Math.Clamp(_width / 2.0 - u * w, _width - w, 0), Math.Clamp(_height / 2.0 - v * h, _height - h, 0), w, h);
    }

    private FormattedText BehindTitle(string text, IReadOnlyList<TitleMarks.Span> marks, double size, double room, Brush ink, Typeface face)
    {
        var t = Marked(Text(text.Length == 0 ? " " : text, size, ink, face, room, 3), marks, Frozen(new SolidColorBrush(Accent)));
        InTheMiddle(t, text);
        return t;
    }

    /// <summary>
    /// Finds the place of a title in its picture: as large as it can be, high up, a little of it behind the subject and no
    /// letter hidden so far that the words cannot be read; white or dark letters, whichever stand out, with the picture behind
    /// them dimmed as much as they need.
    /// </summary>
    internal TitlePlace PlaceTitle(Scene s, BitmapSource picture, CutPicture? cut)
    {
        var (text, marks) = MarkedTitle(s.Title);
        bool filled = TitleFillOf(s) is not null;
        var face = filled ? HeavyFace : Bold;
        string key = $"{text}|{PictureFingerprint.NameOf(cut?.Picture ?? picture)}|{s.Image}|{_width}x{_height}|{s.Subtitle is { Length: > 0 }}|{(s.Fix ?? C.Fix)?.Signature}|{filled}";
        if (_titlePlaces.TryGetValue(key, out var known)) return known;
        var placed = CoverPlace(picture, cut);
        bool tall = _height > _width;
        double wide = _width * (tall ? 0.9 : 0.92), top = Math.Max(SafeTop, 0) + _height * 0.045, low = SafeBottom - _height * (s.Subtitle is { Length: > 0 } ? 0.2 : 0.06);
        TitlePlace? best = null;
        double least = double.MaxValue;
        // As large as its lines allow: one line, or two or three where that makes the letters larger.
        double largest = 0;
        for (int lines = 1; lines <= 3; lines++)
        {
            double size = LargestIn(text, marks, wide, lines, _height * (tall ? 0.34 : 0.62), face);
            if (size > largest * 1.15) largest = size;
        }
        foreach (double part in new[] { 1, 0.88, 0.76, 0.65, 0.55, 0.46 })
        {
            double size = Math.Max(60 * U, largest * part);
            var t = BehindTitle(text, marks, size, wide, Brushes.White, face);
            var ink = InkOf(t, text);
            double left = (_width - wide) / 2 + (wide - (t.TextAlignment == TextAlignment.Center ? t.MaxTextWidth : t.Width)) / 2;
            for (double y = top; y + t.Height * 0.86 <= low || y == top; y += _height * 0.012)
            {
                var (all, letter, word) = HiddenPart(ink, left, y, placed, cut);
                // A little behind the subject shows the depth. A letter that is hidden by more than half is no longer sure,
                // and a word is not when a third of it is gone.
                double cost = Math.Max(0, letter - 0.5) * 9 + Math.Max(0, word - 0.24) * 14 + Math.Abs(all - 0.09) * (all < 0.09 ? 4 : 5) + (1 - part) * 1.7 + (y - top) / _height * 1.1 + (y < top + 1 && t.Height > low - top ? 3 : 0);
                if (cost < least) (least, best) = (cost, new TitlePlace(size, wide, y, t.Height, false, 0, all, word));
            }
            if (size <= 60 * U) break;
        }
        var at = best ?? new TitlePlace(largest, wide, top, largest * 1.3, false, 0, 0, 0);
        // The letters' colour: against the lightest and the darkest of what is behind them.
        var (light, dark) = Lights(picture, placed, cut, new Rect((_width - wide) / 2, at.Top, wide, at.Height));
        // Marked words are in the accent colour, and a title may have two colours of its own: those have to be read as well.
        var own = (s.TitleColors ?? C.Canvas.TitleColors) is { Count: 2 } two ? two.Select(c => ColourOf(c, Colors.White)).ToList() : new List<Color>();
        if (marks.Any(m => !m.Highlight)) own.Add(Accent);
        if (filled) own.Add(TitleGrey);   // the darkest that the picture in the letters is
        double white = own.Append(Colors.White).Max(c => Needed(light, c, false, c == Colors.White ? 3.4 : 3.1)), black = own.Append(Ink).Max(c => Needed(dark, c, true, c == Ink ? 3.4 : 3.1));
        bool darker = !filled && black + 0.12 < white;
        at = at with { Dark = darker, Dim = darker ? black : white };
        if (_titlePlaces.Count > 40) _titlePlaces.Clear();
        return _titlePlaces[key] = at;
    }

    /// <summary>Where the title of a "behind" card stands; for tests.</summary>
    internal TitlePlace? TitlePlaceOf(int scene)
    {
        var s = C.Scenes[scene];
        return Image(s.Image, fix: FixOf(s)) is { } picture ? PlaceTitle(s, picture, CutOf(s)) : null;
    }

    /// <summary>How much black (or white, for dark letters) has to lie over a grey, 0 (dark) to 1, so that letters on it stand out this much.</summary>
    private static double Needed(double grey, Color ink, bool dark, double contrast)
    {
        for (double a = 0; a <= 0.8; a += 0.04)
        {
            double under = dark ? grey * (1 - a) + a : grey * (1 - a);
            byte v = (byte)Math.Round(under * 255);
            if (LookCheck.Contrast(ink, Color.FromRgb(v, v, v)) >= contrast) return a;
        }
        return 0.8;
    }

    private double LargestIn(string text, IReadOnlyList<TitleMarks.Span> marks, double room, int lines, double tallest, Typeface? face = null)
    {
        double low = 40 * U, high = 700 * U;
        face ??= Bold;
        double Lines(FormattedText t, double size) => t.Height / Text("x", size, Brushes.White, face, 100_000, 1).Height;
        for (int i = 0; i < 12; i++)
        {
            double size = (low + high) / 2;
            var t = Marked(Text(text.Length == 0 ? " " : text, size, Brushes.White, face, room, 20), marks, Brushes.White);
            if (t.MinWidth <= room && Lines(t, size) <= lines + 0.3 && t.Height <= tallest) low = size; else high = size;
        }
        return low;
    }

    /// <summary>Points on the letters of a text, from its own corner, each with its letter and its word.</summary>
    private readonly record struct InkPoints(List<(float X, float Y, short Letter, short Word)> Points, int Letters, int Words);

    private InkPoints InkOf(FormattedText t, string text)
    {
        var points = new List<(float, float, short, short)>();
        double width = Math.Max(1, t.TextAlignment == TextAlignment.Center ? t.MaxTextWidth : t.Width), k = Math.Min(1, 420 / width);
        int w = Math.Max(1, (int)Math.Ceiling(width * k)), h = Math.Max(1, (int)Math.Ceiling(t.Height * k));
        var px = Raster(d => d.DrawText(t, new Point(0, 0)), w, h, new Matrix(k, 0, 0, k, 0, 0));
        // Which letter a place belongs to: the room of each letter in its line.
        var of = new short[w * h];
        Array.Fill(of, (short)-1);
        var word = new List<short>();
        short words = 0;
        for (int i = 0; i < text.Length; i++)
        {
            if (char.IsWhiteSpace(text[i])) { if (word.Count > 0 && i > 0 && !char.IsWhiteSpace(text[i - 1])) words++; continue; }
            if (t.BuildHighlightGeometry(new Point(0, 0), i, 1)?.Bounds is not { IsEmpty: false } b) continue;
            short letter = (short)word.Count;
            word.Add(words);
            for (int y = Math.Max(0, (int)(b.Y * k)); y < Math.Min(h, (b.Y + b.Height) * k); y++)
                for (int x = Math.Max(0, (int)(b.X * k)); x < Math.Min(w, (b.X + b.Width) * k); x++) of[y * w + x] = letter;
        }
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                if (px[(y * w + x) * 4 + 3] > 128 && of[y * w + x] is >= 0 and var letter) points.Add(((float)((x + 0.5) / k), (float)((y + 0.5) / k), letter, word[letter]));
        return new InkPoints(points, word.Count, words + 1);
    }

    /// <summary>How much of a text's ink is behind the subject: of all of it, of its most hidden letter, and of its most hidden word.</summary>
    private static (double All, double Letter, double Word) HiddenPart(InkPoints ink, double left, double top, Rect placed, CutPicture? cut)
    {
        if (cut is null || ink.Points.Count == 0) return (0, 0, 0);
        Span<int> letters = stackalloc int[Math.Min(200, ink.Letters) * 2], words = stackalloc int[Math.Min(60, ink.Words) * 2];
        letters.Clear();
        words.Clear();
        int gone = 0;
        foreach (var (x, y, letter, word) in ink.Points)
        {
            int hidden = cut.Solid((left + x - placed.X) / placed.Width, (top + y - placed.Y) / placed.Height) > 0.5 ? 1 : 0;
            gone += hidden;
            if (letter * 2 < letters.Length) { letters[letter * 2]++; letters[letter * 2 + 1] += hidden; }
            if (word * 2 < words.Length) { words[word * 2]++; words[word * 2 + 1] += hidden; }
        }
        double worstLetter = 0, worstWord = 0;
        for (int i = 0; i < letters.Length; i += 2) if (letters[i] > 0) worstLetter = Math.Max(worstLetter, letters[i + 1] / (double)letters[i]);
        for (int i = 0; i < words.Length; i += 2) if (words[i] > 0) worstWord = Math.Max(worstWord, words[i + 1] / (double)words[i]);
        return (gone / (double)ink.Points.Count, worstLetter, worstWord);
    }

    /// <summary>How light the lightest and the darkest tenth of a picture's background are in a place, 0 to 1.</summary>
    private static (double Light, double Dark) Lights(BitmapSource picture, Rect placed, CutPicture? cut, Rect place)
    {
        const int across = 96;
        double k = across / (double)picture.PixelWidth;
        var small = new FormatConvertedBitmap(new TransformedBitmap(picture, new ScaleTransform(k, k)), PixelFormats.Gray8, null, 0);
        int w = small.PixelWidth, h = small.PixelHeight;
        var px = new byte[w * h];
        small.CopyPixels(px, w, 0);
        var seen = new List<byte>();
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                double u = (x + 0.5) / w, v = (y + 0.5) / h;
                if (place.Contains(placed.X + u * placed.Width, placed.Y + v * placed.Height) && (cut is null || cut.Solid(u, v) < 0.5)) seen.Add(px[y * w + x]);
            }
        if (seen.Count == 0) return (0.5, 0.5);
        seen.Sort();
        return (seen[(int)((seen.Count - 1) * 0.9)] / 255.0, seen[(int)((seen.Count - 1) * 0.1)] / 255.0);
    }

    /// <summary>
    /// A card with a picture over the whole frame, its title large between the background and what stands in front in the
    /// picture, and its smaller line at the bottom, in front of all.
    /// </summary>
    private void DrawBehindCard(DrawingContext dc, Scene s, double local)
    {
        if (Image(s.Image, fix: FixOf(s)) is not { } picture) { DrawCard(dc, s, local); return; }
        var whole = new Rect(0, 0, _width, _height);
        var cut = CutOf(s);
        var placed = CoverPlace(picture, cut);
        var at = PlaceTitle(s, picture, cut);
        if (_part != 2)
        {
            dc.PushClip(new RectangleGeometry(whole));
            dc.DrawImage(SizedFor(picture, placed.Width), placed);
            double appear = _poster ? 1 : VideoPlan.Ease(Math.Clamp(local / 0.6, 0, 1));
            if (at.Dim > 0) DrawBandOfShade(dc, at, appear);
            var words = new DrawingGroup();
            using (var d = words.Open()) DrawBehindTitle(d, s, at, local, appear);
            dc.DrawDrawing(words);
            if (s.Subject?.Shadow is > 0 and var strength && cut is not null)
            {
                var own = new DrawingGroup();
                using (var d = own.Open()) DrawCut(d, cut, placed);
                DrawSubjectShadow(dc, words, own, strength, Matrix.Identity, "card");
            }
            dc.Pop();
            if (_part == 1) { _partAt = (placed, whole, 0); return; }
        }
        dc.PushClip(new RectangleGeometry(whole));
        if (cut is not null) DrawCut(dc, cut, placed);
        dc.Pop();
        if (s.Subtitle is not { Length: > 0 } line) return;
        double p = _poster ? 1 : VideoPlan.Ease(Math.Clamp((local - 0.45) / 0.6, 0, 1));
        if (p <= 0) return;
        var under = Text(TitleWords(line), 44 * U, Brushes.White, SemiBold, _width * 0.86, 2);
        InTheMiddle(under, line);
        double y = SafeBottom - (C.Canvas.Captions ? 150 : 64) * U - under.Height, x = (_width - (under.TextAlignment == TextAlignment.Center ? under.MaxTextWidth : under.Width)) / 2;
        dc.PushOpacity(p);
        var shade = new LinearGradientBrush { StartPoint = new Point(0, y - 190 * U), EndPoint = new Point(0, _height), MappingMode = BrushMappingMode.Absolute };
        shade.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0, 0, 0), 0));
        shade.GradientStops.Add(new GradientStop(Color.FromArgb(0xB4, 0, 0, 0), Math.Clamp((y - (y - 190 * U)) / Math.Max(1, _height - (y - 190 * U)), 0.1, 0.9)));
        shade.GradientStops.Add(new GradientStop(Color.FromArgb(0xC8, 0, 0, 0), 1));
        shade.Freeze();
        dc.DrawRectangle(shade, null, new Rect(0, y - 190 * U, _width, _height - (y - 190 * U)));
        Put(dc, under, new Point(x, y + (1 - p) * 14 * U));
        dc.Pop();
    }

    /// <summary>The picture behind the title made darker (or lighter), softly above and below it.</summary>
    private void DrawBandOfShade(DrawingContext dc, TitlePlace at, double appear)
    {
        double fade = _height * 0.2, from = at.Top - fade, to = at.Top + at.Height + fade;
        var c = at.Dark ? Colors.White : Colors.Black;
        Color Of(double a) => Color.FromArgb((byte)Math.Round(255 * a * appear), c.R, c.G, c.B);
        var brush = new LinearGradientBrush { StartPoint = new Point(0, from), EndPoint = new Point(0, to), MappingMode = BrushMappingMode.Absolute };
        double share = fade / (to - from);
        foreach (var (where, much) in new[] { (0.0, 0.0), (share * 0.5, at.Dim * 0.42), (share, at.Dim), (1 - share, at.Dim), (1 - share * 0.5, at.Dim * 0.42), (1.0, 0.0) }) brush.GradientStops.Add(new GradientStop(Of(much), where));
        brush.Freeze();
        dc.DrawRectangle(brush, null, new Rect(0, Math.Max(0, from), _width, Math.Min(_height, to) - Math.Max(0, from)));
    }

    private void DrawBehindTitle(DrawingContext dc, Scene s, TitlePlace at, double local, double appear)
    {
        var (full, marks) = MarkedTitle(s.Title);
        var animation = s.Animation ?? C.Canvas.CardAnimation;
        Brush plain = at.Dark ? InkBrush : Brushes.White;
        double left = (_width - at.Room) / 2;
        var face = TitleFillOf(s) is null ? Bold : HeavyFace;
        var accent = Frozen(new SolidColorBrush(Accent));
        var measure = BehindTitle(full, marks, at.Size, at.Room, plain, face);
        double X(FormattedText t) => left + (at.Room - (t.TextAlignment == TextAlignment.Center ? t.MaxTextWidth : t.Width)) / 2;
        var ink = TitleInk(s, plain, (_width - measure.Width) / 2, measure.Width);
        var title = BehindTitle(full, marks, at.Size, at.Room, ink, face);
        ink = FillTitle(s, measure, new Point(X(measure), at.Top), at.Size, local, title, marks, accent, TitleFloor) ?? ink;
        double y = at.Top;
        int pushed = 0, words = full.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
        bool byWord = animation == CardAnimation.Words && !_poster;
        double landed = byWord ? 0.35 + 0.075 * words : 0.7;
        if (!_poster)
            switch (animation)
            {
                // It comes up from behind the subject.
                case CardAnimation.Rise: dc.PushOpacity(Math.Min(1, appear * 1.4)); pushed++; y += (1 - VideoPlan.Ease(Math.Clamp(local / 0.8, 0, 1))) * at.Size * 0.45; break;
                case CardAnimation.Zoom: dc.PushOpacity(appear); dc.PushTransform(new ScaleTransform(0.86 + 0.14 * appear, 0.86 + 0.14 * appear, _width / 2.0, at.Top + at.Height / 2)); pushed += 2; break;
                case CardAnimation.Wipe: dc.PushClip(new RectangleGeometry(new Rect(0, 0, _width * VideoPlan.Ease(Math.Clamp(local / 0.7, 0, 1)), _height))); pushed++; break;
            }
        DrawTitleLight(dc, s, measure, new Point(X(measure), at.Top), local - landed);
        if (byWord) DrawRisingWords(dc, full, at.Size, ink, face, at.Room, true, left, y, local - 0.15, 3, marks, accent);
        else if (animation == CardAnimation.Typewriter && !_poster && full.Length > 0)
        {
            // The letters stand where they will, and are uncovered one after another.
            int shown = (int)Math.Round(full.Length * Math.Clamp((local - 0.15) / Math.Min(1.2, 0.05 * full.Length + 0.3), 0, 1));
            if (shown > 0 && title.BuildHighlightGeometry(new Point(X(measure), y), 0, shown) is { } room)
            {
                dc.PushClip(room);
                Put(dc, title, new Point(X(measure), y));
                dc.Pop();
            }
        }
        else
        {
            DrawHighlights(dc, title, new Point(X(measure), y), marks, HighlightIn(local, 3));
            Put(dc, title, new Point(X(measure), y));
        }
        for (int i = 0; i < pushed; i++) dc.Pop();
        DrawTitleSweep(dc, s, measure, new Point(X(measure), at.Top), local - landed);
    }

    // ------------------------------------------------------------------ for the checks

    /// <summary>What a drawn cut-out hides: how solid it is at a place of the frame. Null for any other picture.</summary>
    internal static Func<Point, bool>? HidesOf(ImageDrawing picture, Matrix toFrame)
    {
        if (PictureCuts.Of(picture.ImageSource) is not { } cut || !toFrame.HasInverse) return null;
        var back = toFrame;
        back.Invert();
        var at = picture.Rect;
        return p =>
        {
            var q = back.Transform(p);
            return cut.Solid(cut.At.X + (q.X - at.X) / at.Width * cut.At.Width, cut.At.Y + (q.Y - at.Y) / at.Height * cut.At.Height) > 0.5;
        };
    }

    /// <summary>What to say of text that stands behind a subject: nothing while it can be read.</summary>
    /// <param name="box">The text's box in the frame.</param>
    internal static string? TooHidden(string text, Rect box, Func<Point, bool> hides)
    {
        // The letters stand in the middle of their line; looked at letter by letter.
        const int rows = 6;
        int letters = Math.Clamp(text.Length, 1, 60), hidden = 0, gone = 0, solid = 0;
        for (int x = 0; x < letters; x++)
        {
            if (text.Length <= 60 && char.IsWhiteSpace(text[x])) continue;
            int down = 0;
            for (int y = 0; y < rows; y++) if (hides(new Point(box.X + box.Width * (x + 0.5) / letters, box.Y + box.Height * (0.24 + 0.52 * (y + 0.5) / rows)))) down++;
            hidden += down;
            solid += rows;
            if (down >= rows - 1) gone++;
        }
        if (solid == 0) return null;
        double share = hidden / (double)solid;
        string shown = text.Length > 40 ? text[..39] + "…" : text;
        if (share > 0.45) return string.Create(CultureInfo.InvariantCulture, $"\"{shown}\" is mostly behind the subject of the picture ({share * 100:0} % of it): move it up or to a side, or make it larger.");
        if (gone > Math.Max(1, letters / 5)) return $"\"{shown}\": {gone} of its letters are altogether behind the subject of the picture, so it is hard to read: move it, make it larger, or make it longer.";
        return null;
    }
}
