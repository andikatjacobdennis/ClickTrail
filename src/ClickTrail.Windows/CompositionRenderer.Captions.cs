using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Model;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>
/// The narration's captions in the picture: in the look the video asks for (a box, an outline, a shadow, a highlighter
/// band or bold capitals), at the bottom or the top of each scene (kept clear of what the scene points at), with the
/// speaker's name when more than one voice speaks, and emoji in colour.
/// </summary>
public sealed partial class CompositionRenderer
{
    private static readonly CaptionLook PlainLook = new();
    private CaptionLook Look => _look ??= C.Canvas.EasyCaptions ? EasyLook(C.Canvas.CaptionLook ?? PlainLook) : C.Canvas.CaptionLook ?? PlainLook;
    private CaptionLook? _look;

    /// <summary>The caption look with what makes captions easy to read: always on a solid box, never in capitals.</summary>
    private static CaptionLook EasyLook(CaptionLook own) => new()
    {
        Preset = CaptionPreset.Box, Capitals = false, Size = own.Size, Color = own.Color ?? "#FFFFFF",
        Highlight = own.Highlight, Background = own.Preset == CaptionPreset.Box && own.Background is { } given ? given : "#10131A",
    };

    /// <summary>The colour of the band in the highlight look and of the word being said.</summary>
    private Color CaptionMark(CaptionLook look) => ColourOf(look.Highlight, Accent);

    /// <summary>The captions' text colour: on the highlighter's band, whatever reads on it unless a colour is given.</summary>
    private Color CaptionInk(CaptionLook look) => look.Preset == CaptionPreset.Highlight && look.Color is null
        ? ((SolidColorBrush)ContrastOn(CaptionMark(look))).Color
        : ColourOf(look.Color, Color.FromRgb(0xFA, 0xF7, 0xEE));

    private string Cased(string text, CaptionLook look) =>
        look.AllCapitals ? text.ToUpper(LanguageCodes.Culture(C.Language) ?? CultureInfo.CurrentUICulture) : text;

    /// <summary>Where captions at the top start: below the chapter sign, if there is one, and the band a vertical video's site covers.</summary>
    private double CaptionTopY => SafeTop + (C.Canvas.ShowsSign ? 90 * U : 26 * U);

    /// <summary>A caption's left edge, kept so the whole caption is on the frame.</summary>
    internal double Fit(double x, double w) => Math.Clamp(x, 0, Math.Max(0, _width - w));

    /// <summary>The room across the frame for a caption, clear of the watermark, a logo and the presenter.</summary>
    /// <param name="presenter">Where the presenter stands, when it is at the same edge of the frame as the caption.</param>
    internal (double Left, double Right) CaptionAcross((double Left, double Right)? presenter, bool top)
    {
        double left = 26 * U, right = SafeRight - 26 * U;
        var corner = WatermarkCorner;
        bool clash = top ? corner is Corner.TopLeft or Corner.TopRight : corner is Corner.BottomLeft or Corner.BottomRight;
        if (C.Brand.Watermark is { Length: > 0 } mark && clash)
        {
            double mw = Text(mark, 24 * U, Brushes.White, SemiBold, _width * 0.4, 1).Width + 30 * U;
            if (corner is Corner.BottomRight or Corner.TopRight) right -= mw; else left += mw;
        }
        // Under the chapter's sign, captions at the top begin where a logo ends.
        if ((C.Brand.LogoCorner is Corner.TopLeft or Corner.TopRight) == top && Logo() is { } logo && !(top && CaptionTopY > logo.At.Bottom - 8 * U))
        {
            if (C.Brand.LogoCorner is Corner.BottomRight or Corner.TopRight) right = Math.Min(right, logo.At.Left - 30 * U);
            else left = Math.Max(left, logo.At.Right + 30 * U);
        }
        if (presenter is { } span)
        {
            // Beside the presenter, on the side with more room; over it when a presenter walking across leaves room
            // for a caption on neither side.
            double leftRoom = Math.Min(right, span.Left - 16 * U) - left, rightRoom = right - Math.Max(left, span.Right + 16 * U);
            if (Math.Max(leftRoom, rightRoom) >= _width * 0.3)
            {
                if (rightRoom >= leftRoom) left = Math.Max(left, span.Right + 16 * U);
                else right = Math.Min(right, span.Left - 16 * U);
            }
        }
        return (left, right);
    }

    // ------------------------------------------------------------------ where captions sit

    private readonly ConcurrentDictionary<int, bool> _captionOnTop = new();

    /// <summary>Whether every scene's captions are placed at the top: the screens then leave room for them there, not at the bottom.</summary>
    private bool CaptionsAllOnTop => _allOnTop ??= C.Canvas.Captions && C.Scenes.Count > 0 &&
        C.Scenes.All(s => (s.CaptionPlace ?? C.Canvas.CaptionPlace) == CaptionPlace.Top);
    private bool? _allOnTop;

    /// <summary>
    /// Captions placed "auto" for the whole video: screens keep no room for them and fill the frame as they would
    /// without captions; each scene's captions then sit over its bottom or its top, whichever covers less of what the
    /// scene points at.
    /// </summary>
    private bool CaptionsFloat => C.Canvas.Captions && C.Canvas.CaptionPlace == CaptionPlace.Auto;

    /// <summary>Whether scene <paramref name="index"/>'s captions sit at the top (chosen once per scene, so they never jump about).</summary>
    public bool CaptionOnTop(int index) => index >= 0 && index < C.Scenes.Count && _captionOnTop.GetOrAdd(index, i =>
        (C.Scenes[i].CaptionPlace ?? C.Canvas.CaptionPlace) switch
        {
            CaptionPlace.Top => true,
            CaptionPlace.Auto => BottomIsBusy(i),
            _ => false,
        });

    /// <summary>
    /// Whether captions at the bottom of a scene would cover more of what it points at (boxes, arrows, call-outs, the
    /// clicks and the hand's way) than captions at the top would, following the camera as it moves.
    /// </summary>
    private bool BottomIsBusy(int index)
    {
        var s = C.Scenes[index];
        if (ScreenSize(index) is not { } size) return false;
        var points = PointsOfInterest(index, s);
        if (points.Count == 0) return false;
        var screen = ScreenRect(size.Width, size.Height, ContentArea(), C.Scenes[index].Kind == SceneKind.Footage);
        PixelPoint? click = s.Step is { } n && _clicks.TryGetValue(n, out var c) ? c : null;
        double? shape = CutShape(size.Width, size.Height, ContentArea()) is null ? null : screen.Width / screen.Height;
        double band = 2 * 34 * U * CaptionScale * Look.Scale * 1.5 + 24 * U + 36 * U;
        double bottomFrom = SafeBottom - band, topTo = CaptionTopY + band;
        double from = _width * 0.12, to = _width * 0.88;
        int below = 0, above = 0;
        foreach (var (x, y, at) in points)
        {
            var view = _timeline.Camera(index, Math.Clamp(at, 0, _timeline.ActionEnd(index)), size.Width, size.Height, click, shape);
            double scale = screen.Width / view.Width;
            var p = new Point(screen.X + (x - view.X) * scale, screen.Y + (y - view.Y) * scale);
            if (!screen.Contains(p) || p.X < from || p.X > to) continue;
            if (p.Y >= bottomFrom && p.Y <= SafeBottom) below++;
            if (p.Y >= CaptionTopY && p.Y <= topTo) above++;
        }
        return below > above;
    }

    /// <summary>What a scene points at, in its screenshot's pixels, with when (seconds into the scene).</summary>
    private List<(double X, double Y, double At)> PointsOfInterest(int index, Scene s)
    {
        var points = new List<(double, double, double)>();
        foreach (var o in s.Overlays)
        {
            if (o.Type is OverlayType.Text or OverlayType.Keys or OverlayType.Image) continue;
            double at = (o.Start + (o.End ?? o.Start + 2)) / 2;
            if (o.Type == OverlayType.Draw && o.Points is { Count: > 0 } drawn)
            {
                int every = Math.Max(1, drawn.Count / 24);
                for (int k = 0; k < drawn.Count; k += every)
                    if (drawn[k] is { Length: >= 2 } p) points.Add((p[0], p[1], p.Length > 2 ? o.Start + p[2] : at));
                continue;
            }
            if (o.X is not { } x || o.Y is not { } y) continue;
            if (o.Width is { } w && o.Height is { } h)
            {
                points.Add((x + w / 2, y, at));
                points.Add((x + w / 2, y + h / 2, at));
                points.Add((x + w / 2, y + h, at));
            }
            else points.Add((x, y, at));
            if (o.ToX is { } tx && o.ToY is { } ty) points.Add((tx, ty, at));
        }
        if (s.Step is { } n && _clicks.TryGetValue(n, out var click) && click is { } cp)
            foreach (var at in _timeline.ClickTimes(index).DefaultIfEmpty(_timeline.Lengths[index] / 2)) points.Add((cp.X, cp.Y, at));
        if (_timeline.Footage(index) is { } film)
            foreach (var p in film.Presses) { var (px, py) = film.OnClip(p.X, p.Y); points.Add((px, py, Math.Max(0, p.At - film.Shown.From))); }
        if (_timeline.Hands.Count > index && _timeline.Hands[index] is { } hand)
        {
            double length = _timeline.ActionEnd(index), step = Math.Max(0.5, length / 40);
            for (double at = 0; at < length; at += step)
                if (hand.At(at) is { Opacity: > 0.5 } state) points.Add((state.X, state.Y, at));
        }
        return points;
    }

    // ------------------------------------------------------------------ phrase captions

    /// <summary>
    /// The narration as a caption in the picture: large, plain, widely spaced text, at most two short lines, centred,
    /// in the video's caption look, at the bottom (above the progress bar) or the top.
    /// </summary>
    /// <param name="scene">The scene showing: where its captions go.</param>
    /// <param name="voice">The scene whose voice says the words (a neighbour's with J-cuts and L-cuts): who speaks.</param>
    private void DrawSubtitle(DrawingContext dc, string caption, (double Left, double Right)? presenter, int scene, int voice) =>
        DrawCached(dc, ref _phraseDrawn, (caption, scene, voice, presenter), g => DrawSubtitleNow(g, caption, presenter, scene, voice));

    /// <summary>
    /// A caption stays the same for many frames: it is drawn once, kept, and the same drawing is put in each frame
    /// (the outline and shadow looks are slow to build). Frames are drawn on several threads, so the kept drawing is
    /// frozen and swapped whole.
    /// </summary>
    private sealed record DrawnCaption(object Key, Drawing Drawing);
    private DrawnCaption? _phraseDrawn, _wordsDrawn;

    private static void DrawCached(DrawingContext dc, ref DrawnCaption? slot, object key, Action<DrawingContext> draw)
    {
        var known = Volatile.Read(ref slot);
        if (known is not null && known.Key.Equals(key)) { dc.DrawDrawing(known.Drawing); return; }
        var group = new DrawingGroup();
        using (var g = group.Open()) draw(g);
        group.Freeze();
        Volatile.Write(ref slot, new DrawnCaption(key, group));
        dc.DrawDrawing(group);
    }

    private void DrawSubtitleNow(DrawingContext dc, string caption, (double Left, double Right)? presenter, int scene, int voice)
    {
        var look = Look;
        caption = Units.Spaced(Cased(WithFormulae(caption, scene), look));
        bool top = CaptionOnTop(scene);
        if (C.Canvas.EasyCaptions && DrawEasyCaption(dc, caption, presenter, top, voice)) return;
        double padX = 26 * U, padY = 12 * U, size = 34 * U * CaptionScale * look.Scale;
        var (left, right) = CaptionAcross(presenter, top);
        double widest = Math.Max(_width * 0.3, Math.Min(_width * (Shape == VideoShape.Wide ? 0.66 : 0.8), right - left - padX * 2));
        var weight = look.Preset == CaptionPreset.Bold ? FontWeights.Black : look.Preset is CaptionPreset.Outline or CaptionPreset.Shadow ? FontWeights.SemiBold : FontWeights.Normal;
        var face = new Typeface(C.Canvas.ReadableFont || C.Canvas.EasyCaptions ? new FontFamily("Verdana") : Regular.FontFamily, FontStyles.Normal, weight, FontStretches.Normal);
        var ink = CaptionInk(look);
        var inkBrush = new SolidColorBrush(ink);
        FormattedText Caption(double width, int lines)
        {
            var t = Lettered(caption, size, face, inkBrush);
            (t.MaxTextWidth, t.MaxLineCount, t.Trimming, t.TextAlignment, t.LineHeight) = (width, lines, TextTrimming.WordEllipsis, TextAlignment.Center, size * 1.5);
            Emojify(t, caption);
            return t;
        }
        // Large capitals can need a third line: the text is made a little smaller (to three quarters at most) so
        // that two lines hold it all, and only then is a third line used, so nothing is ever cut off.
        int most = 2;
        for (int k = 0; k < 4 && Caption(widest, int.MaxValue).Height > size * 1.5 * 2 + 1; k++)
        {
            if (k == 3) { most = 3; break; }
            size *= 0.91;
        }
        var t = Caption(widest, most);
        // Two lines of about the same length read better than a full line and a lonely word: narrow the caption until
        // just before a third line would be needed.
        double single = Caption(100_000, 1).Width;
        if (single > widest)
        {
            for (double width = Math.Max(_width * 0.25, single * 0.52); width < widest; width += 12 * U)
            {
                var tryIt = Caption(width, int.MaxValue);
                if (tryIt.Height <= size * 1.5 * most + 1) { t = Caption(width, most); break; }
            }
        }
        var emoji = Emojify(t, caption);
        double w = t.Width + padX * 2, h = t.Height + padY * 2;
        double x = Fit(Math.Max(left, Math.Min((_width - w) / 2, right - w)), w);
        var box = new Rect(x, top ? CaptionTopY : SafeBottom - h - 26 * U, w, h);
        var origin = new Point(box.X + padX - (t.MaxTextWidth - t.Width) / 2, box.Y + padY);
        if (look.Preset == CaptionPreset.Box)
            dc.DrawRoundedRectangle(new SolidColorBrush(ColourOf(look.Background, Color.FromArgb(0xD9, 0x14, 0x17, 0x1F))), null, box, 12 * U, 12 * U);
        else if (look.Preset == CaptionPreset.Highlight)
            DrawHighlighterBands(dc, t, origin, size, new SolidColorBrush(CaptionMark(look)));
        DrawSpeaker(dc, voice, box, top);
        DrawCaptionText(dc, t, origin, emoji, look, size, ink);
    }

    /// <summary>A band of colour behind each line, as a highlighter marks it.</summary>
    private static void DrawHighlighterBands(DrawingContext dc, FormattedText t, Point origin, double size, Brush mark)
    {
        var area = t.BuildHighlightGeometry(origin);
        if (area is null) return;
        double line = t.LineHeight > 0 ? t.LineHeight : size * 1.3;
        int lines = Math.Max(1, (int)Math.Round(t.Height / line));
        for (int k = 0; k < lines; k++)
        {
            var strip = new RectangleGeometry(new Rect(area.Bounds.X - 1, origin.Y + k * line, area.Bounds.Width + 2, line));
            var bounds = Geometry.Combine(area, strip, GeometryCombineMode.Intersect, null).Bounds;
            if (bounds.IsEmpty || bounds.Width < 1) continue;
            dc.DrawRoundedRectangle(mark, null, Band(bounds.X, bounds.Width, origin.Y + k * line + t.Baseline, size), size * 0.18, size * 0.18);
        }
    }

    /// <summary>A highlighter's band for a line of text: from above its capitals to below its descenders, measured from the baseline.</summary>
    private static Rect Band(double x, double width, double baseline, double size) =>
        new(x - size * 0.28, baseline - size * 0.98, width + size * 0.56, size * 1.3);

    /// <summary>The words in the look's way: plain, or outlined, or over a soft shadow; then any emoji in colour.</summary>
    private void DrawCaptionText(DrawingContext dc, FormattedText t, Point origin, List<EmojiSpot>? emoji, CaptionLook look, double size, Color ink)
    {
        if (look.Preset is CaptionPreset.Outline or CaptionPreset.Bold or CaptionPreset.Shadow)
        {
            var geometry = t.BuildGeometry(origin);
            bool clip = emoji is { Count: > 0 };
            if (clip) dc.PushClip(WithoutEmoji(t, origin, emoji!));
            if (look.Preset == CaptionPreset.Shadow)
            {
                var shade = new SolidColorBrush(Color.FromArgb(0x2C, 0, 0, 0));
                foreach (var (dx, dy) in ShadowOffsets)
                {
                    dc.PushTransform(new TranslateTransform(dx * size / 34, dy * size / 34));
                    dc.DrawGeometry(shade, null, geometry);
                    dc.Pop();
                }
            }
            else
            {
                var pen = new Pen(new SolidColorBrush(Color.FromArgb(0xF2, 0x0B, 0x0D, 0x12)), (look.Preset == CaptionPreset.Bold ? 0.2 : 0.15) * size) { LineJoin = PenLineJoin.Round };
                dc.DrawGeometry(null, pen, geometry);
            }
            dc.DrawGeometry(new SolidColorBrush(ink), null, geometry);
            if (clip) dc.Pop();
            var edge = look.Preset == CaptionPreset.Shadow ? null : new Pen(new SolidColorBrush(Color.FromArgb(0xF2, 0x0B, 0x0D, 0x12)), 0.15 * size) { LineJoin = PenLineJoin.Round };
            PutFormulae(dc, t, origin, (picture, brush) =>
            {
                if (edge is not null) foreach (var one in picture.Ink) dc.DrawGeometry(null, new Pen(edge.Brush, edge.Thickness + (one.Stroke ? one.Thickness : 0)) { LineJoin = PenLineJoin.Round }, one.Shape);
                PutMaths(dc, picture, brush);
            });
        }
        else Put(dc, t, origin);
        DrawEmoji(dc, t, origin, emoji, size, ink);
    }

    /// <summary>A soft shadow below and to the right: copies around a small ring, darkest where they overlap.</summary>
    private static readonly (double X, double Y)[] ShadowOffsets =
        { (2, 3), (0, 3), (4, 3), (2, 1), (2, 5), (0.6, 1.6), (3.4, 4.4), (3.4, 1.6), (0.6, 4.4), (1, 2), (3, 4) };

    /// <summary>The name of who speaks, on a small tag of their colour above the caption (below it at the top), when more than one voice speaks.</summary>
    private void DrawSpeaker(DrawingContext dc, int scene, Rect box, bool top)
    {
        if (!NamesSpeakers || C.Scenes[scene].Speaker is not { Length: > 0 } name) return;
        var colour = ColourOf(CaptionFiles.SpeakerColour(C, name), Accent);
        var t = Text(name, 22 * U * CaptionScale, ContrastOn(colour), Bold, _width * 0.4, 1);
        double padX = 12 * U, padY = 4 * U;
        double h = t.Height + padY * 2;
        var tag = new Rect(box.X + 10 * U, top ? box.Bottom + 6 * U : box.Y - h - 6 * U, t.Width + padX * 2, h);
        dc.DrawRoundedRectangle(new SolidColorBrush(colour), null, tag, h / 2, h / 2);
        Put(dc, t, new Point(tag.X + padX, tag.Y + padY));
    }

    private bool? _namesSpeakers;
    private bool NamesSpeakers => _namesSpeakers ??=
        C.Scenes.Where(s => !string.IsNullOrWhiteSpace(s.Narration)).Select(s => s.Speaker ?? "").Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1;

    // ------------------------------------------------------------------ captions a word at a time

    /// <summary>
    /// The words being said, a few at a time in bold: in the box look on a dark band, the word being said on a pill of
    /// the highlight colour that swells a little as it starts and the words still to come a little dimmer; in the
    /// outline, shadow and bold looks with no band, the word being said in the highlight colour; in the highlight look
    /// on bands of that colour, the word being said on a dark pill.
    /// </summary>
    private void DrawWordCaption(DrawingContext dc, (IReadOnlyList<TimedWord> Words, int Spoken, double SpokenFor) caption, (double Left, double Right)? presenter, int scene, int voice)
    {
        // The spoken word swells for its first 0.2 s; after that the caption stays the same until the next word.
        if (caption.SpokenFor < 0.2) { DrawWordCaptionNow(dc, caption, presenter, scene, voice); return; }
        var key = (string.Join("\u0001", caption.Words.Select(w => w.Text)), caption.Spoken, scene, voice, presenter);
        DrawCached(dc, ref _wordsDrawn, key, g => DrawWordCaptionNow(g, caption, presenter, scene, voice));
    }

    private void DrawWordCaptionNow(DrawingContext dc, (IReadOnlyList<TimedWord> Words, int Spoken, double SpokenFor) caption, (double Left, double Right)? presenter, int scene, int voice)
    {
        var look = Look;
        bool top = CaptionOnTop(scene);
        double padX = 24 * U, padY = 12 * U, size = 42 * U * CaptionScale * look.Scale;
        var (left, right) = CaptionAcross(presenter, top);
        var weight = look.Preset == CaptionPreset.Bold ? FontWeights.Black : FontWeights.Bold;
        var face = new Typeface(C.Canvas.ReadableFont ? new FontFamily("Verdana") : Bold.FontFamily, FontStyles.Normal, weight, FontStretches.Normal);
        var ink = CaptionInk(look);
        var mark = CaptionMark(look);
        var inkBrush = new SolidColorBrush(ink);
        Brush spokenBrush = look.Preset switch
        {
            CaptionPreset.Box => ContrastOn(mark),
            CaptionPreset.Highlight => new SolidColorBrush(mark),
            _ => new SolidColorBrush(mark),
        };
        var words = new List<FormattedText>(caption.Words.Count);
        var spots = new List<List<EmojiSpot>?>(caption.Words.Count);
        for (int i = 0; i < caption.Words.Count; i++)
        {
            string text = Cased(caption.Words[i].Text, look);
            var t = Text(text, size, i == caption.Spoken ? spokenBrush : inkBrush, face, 100_000, 1);
            spots.Add(Emojify(t, text));
            words.Add(t);
        }
        double space = size * 0.4;                                        // room for the pill without touching its neighbours
        double widest = Math.Max(_width * 0.3, Math.Min(_width * (Shape == VideoShape.Wide ? 0.7 : 0.84), right - left - padX * 2));
        var placed = LayOut(words, space, widest, 2, out var widths);
        double lineHeight = words[0].Height, blockWidth = widths.Max(), blockHeight = widths.Count * lineHeight;
        double w = blockWidth + padX * 2, h = blockHeight + padY * 2;
        double bx = Fit(Math.Max(left, Math.Min((_width - w) / 2, right - w)), w);
        var box = new Rect(bx, top ? CaptionTopY : SafeBottom - h - 26 * U, w, h);
        if (look.Preset == CaptionPreset.Box)
            dc.DrawRoundedRectangle(new SolidColorBrush(ColourOf(look.Background, Color.FromArgb(0xC8, 0x10, 0x13, 0x1C))), null, box, 14 * U, 14 * U);
        else if (look.Preset == CaptionPreset.Highlight)
        {
            var band = new SolidColorBrush(mark);
            for (int line = 0; line < widths.Count; line++)
            {
                var r = Band(box.X + padX + (blockWidth - widths[line]) / 2, widths[line], box.Y + padY + line * lineHeight + words[0].Baseline, size);
                dc.DrawRoundedRectangle(band, null, r, size * 0.18, size * 0.18);
            }
        }
        DrawSpeaker(dc, voice, box, top);
        Brush? pill = look.Preset switch
        {
            CaptionPreset.Box => new SolidColorBrush(mark),
            CaptionPreset.Highlight => new SolidColorBrush(Color.FromArgb(0xF0, 0x11, 0x14, 0x1B)),
            _ => null,
        };
        for (int i = 0; i < placed.Count; i++)
        {
            var (word, x, line) = placed[i];
            var at = new Point(box.X + padX + (blockWidth - widths[line]) / 2 + x, box.Y + padY + line * lineHeight);
            var colour = i == caption.Spoken ? ((SolidColorBrush)spokenBrush).Color : ink;
            if (i == caption.Spoken)
            {
                double swell = 1 + 0.07 * Math.Sin(Math.PI * Math.Clamp(caption.SpokenFor / 0.2, 0, 1));
                var r = new Rect(at.X - 6 * U, at.Y + lineHeight * 0.06, word.Width + 12 * U, lineHeight * 0.92);
                dc.PushTransform(new ScaleTransform(swell, swell, r.X + r.Width / 2, r.Y + r.Height / 2));
                if (pill is not null) dc.DrawRoundedRectangle(pill, null, r, 10 * U, 10 * U);
                DrawCaptionText(dc, word, at, spots[i], look.Preset == CaptionPreset.Highlight ? PlainLook : look, size, colour);
                dc.Pop();
            }
            else
            {
                bool later = i > caption.Spoken && look.Preset == CaptionPreset.Box;
                if (later) dc.PushOpacity(0.72);
                DrawCaptionText(dc, word, at, spots[i], look, size, colour);
                if (later) dc.Pop();
            }
        }
    }

    // ------------------------------------------------------------------ emoji in colour

    /// <summary>An emoji in a caption that is drawn in colour: where it is in the text, and its glyph.</summary>
    private readonly record struct EmojiSpot(int Index, int Length, ushort Glyph);

    /// <summary>
    /// Sets the text's emoji in the emoji font so they take their own room. Those the font has in colour are left
    /// unseen here and listed, to be drawn layer by layer over the text; emoji made of several (a family, a flag, a
    /// skin tone) are drawn in the text's colour.
    /// </summary>
    private static List<EmojiSpot>? Emojify(FormattedText t, string text)
    {
        if (!EmojiText.HasEmoji(text) || ColourEmoji.Font is not { } font) return null;
        var spots = new List<EmojiSpot>();
        int i = 0;
        while (i < text.Length)
        {
            Rune.DecodeFromUtf16(text.AsSpan(i), out var r, out int used);
            if (!EmojiText.IsEmoji(r)) { i += Math.Max(1, used); continue; }
            int start = i;
            i += used;
            bool joined = false;
            int count = 1;
            while (i < text.Length)
            {
                Rune.DecodeFromUtf16(text.AsSpan(i), out var next, out int n);
                if (next.Value == 0xFE0F) { i += n; continue; }
                if (EmojiText.IsJoiner(next)) { joined = true; i += n; continue; }
                bool flag = r.Value is >= 0x1F1E6 and <= 0x1F1FF && next.Value is >= 0x1F1E6 and <= 0x1F1FF && count == 1;
                if (EmojiText.IsEmoji(next) && (joined || flag)) { i += n; count++; joined = joined || flag; continue; }
                break;
            }
            t.SetFontFamily(font.Family, start, i - start);
            if (!joined && font.Glyph(r.Value) is { } glyph)
            {
                t.SetForegroundBrush(Brushes.Transparent, start, i - start);
                spots.Add(new EmojiSpot(start, i - start, glyph));
            }
        }
        return spots;
    }

    /// <summary>Draws each listed emoji's colour layers where the text keeps its room.</summary>
    private static void DrawEmoji(DrawingContext dc, FormattedText t, Point origin, List<EmojiSpot>? spots, double size, Color ink)
    {
        if (spots is not { Count: > 0 } || ColourEmoji.Font is not { } font) return;
        double line = t.LineHeight > 0 ? t.LineHeight : t.Height;
        foreach (var spot in spots)
        {
            var area = t.BuildHighlightGeometry(origin, spot.Index, spot.Length);
            if (area is null || area.Bounds.IsEmpty) continue;                  // left out where the caption was cut short
            var b = area.Bounds;
            int row = Math.Max(0, (int)Math.Floor((b.Top + b.Height / 2 - origin.Y) / line));
            double baseline = origin.Y + row * line + t.Baseline;
            dc.PushTransform(new TranslateTransform(b.Left, baseline));
            dc.DrawDrawing(font.Layers(spot.Glyph, size, ink));
            dc.Pop();
        }
    }

    /// <summary>The whole frame but the emoji: outlines and shadows are drawn in it, so the emoji's own shapes are not.</summary>
    private Geometry WithoutEmoji(FormattedText t, Point origin, List<EmojiSpot> spots)
    {
        var holes = new GeometryGroup();
        foreach (var spot in spots)
            if (t.BuildHighlightGeometry(origin, spot.Index, spot.Length) is { } area) holes.Children.Add(area);
        return new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(new Rect(0, 0, _width, _height)), holes);
    }
}
