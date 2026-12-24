using System.Globalization;
using System.Windows;
using System.Windows.Media;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>Text elements: laid out once, drawn whole or by the letter, word or line, with phrases drawn out as they are talked about.</summary>
public sealed partial class CompositionRenderer
{
    // ------------------------------------------------------------------ fonts of the video's own

    /// <summary>The video's own fonts, used on its drawer's thread in place of the usual ones.</summary>
    [ThreadStatic] private static VideoFonts? _fonts;
    /// <summary>How this video writes numbers, for what is drawn on this thread.</summary>
    [ThreadStatic] private static NumberStyle? _numbersNow;
    /// <summary>A number of a chart, written the viewer's way.</summary>
    private static string ChartNumber(double v, Chart c, bool compact = false) => InViewersWay(Charts.Format(v, c, compact));
    /// <summary>A number of a plot, written the viewer's way.</summary>
    private static string PlotNumber(double v) => InViewersWay(Plots.Show(v));
    /// <summary>A text of ClickTrail's own whose numbers are written the plain way ("1,234.5"), for this video's viewers.</summary>
    private static string InViewersWay(string text) => (_numbersNow ?? NumberStyle.Plain).Restyled(text);

    /// <summary>Font files named in "canvas.fonts", ready to use.</summary>
    private sealed class VideoFonts
    {
        private readonly Dictionary<string, Typeface> _named = new(StringComparer.OrdinalIgnoreCase);

        public static VideoFonts? Load(IReadOnlyDictionary<string, string>? files)
        {
            if (files is not { Count: > 0 }) return null;
            var made = new VideoFonts();
            foreach (var (name, file) in files)
                if (FaceFrom(file) is { } face) made._named[name] = face;
            return made._named.Count == 0 ? null : made;
        }

        public Typeface? Named(string name) => _named.GetValueOrDefault(name);

        /// <summary>The face to use where the video asks for one of the usual ones.</summary>
        public Typeface For(Typeface face)
        {
            string wanted = ReferenceEquals(face, Code) || ReferenceEquals(face, PlainCode) ? "code" : ReferenceEquals(face, Bold) || ReferenceEquals(face, SemiBold) ? "title" : ReferenceEquals(face, Regular) ? "text" : "";
            if (wanted.Length == 0) return face;
            var own = Named(wanted) ?? (wanted == "title" ? Named("text") : null);
            // A bold title in the text's own font is that font made bold.
            return own is null ? face : wanted == "title" && Named("title") is null ? new Typeface(own.FontFamily, own.Style, face.Weight, own.Stretch) : own;
        }

        private static Typeface? FaceFrom(string file)
        {
            try
            {
                var glyphs = new GlyphTypeface(new Uri(Path.GetFullPath(file)));
                string family = glyphs.FamilyNames.Values.First();
                return new Typeface(new FontFamily(new Uri(Path.GetDirectoryName(Path.GetFullPath(file)) + Path.DirectorySeparatorChar), "./" + Path.GetFileName(file) + "#" + family), glyphs.Style, glyphs.Weight, glyphs.Stretch);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or FileFormatException or ArgumentException or UriFormatException or InvalidOperationException) { return null; }
        }
    }

    private static readonly Typeface Hand = new(new FontFamily("Segoe Print, Ink Free, Comic Sans MS"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

    private static Typeface FaceOf(string? font, Typeface usual) => font?.ToLowerInvariant() switch
    {
        null or "" => usual, "regular" => Regular, "semibold" => SemiBold, "bold" => Bold, "code" => Code, "hand" => Hand, _ => _fonts?.Named(font) ?? usual,
    };

    // ------------------------------------------------------------------ laid out once

    /// <summary>A letter, word or line of a text: where it is, and its drawing at that place.</summary>
    private sealed record TextPiece(int Start, int Length, Rect Box, Drawing Drawing, int Line);

    /// <summary>A text laid out round its middle.</summary>
    private sealed class LaidText
    {
        public required FormattedText Whole { get; init; }
        public required string Plain { get; init; }
        public required IReadOnlyList<TitleMarks.Span> Marks { get; init; }
        /// <summary>Where the whole is drawn so that its middle is at (0, 0).</summary>
        public required Point At { get; init; }
        /// <summary>The room its letters take.</summary>
        public required Rect Ink { get; init; }
        /// <summary>The room it was given.</summary>
        public required Rect Box { get; init; }
        public required double Size { get; init; }
        public required Drawing Drawn { get; init; }
        public required Func<int, int, Point, Drawing> Part { get; init; }
        public required IReadOnlyList<double> Baselines { get; init; }

        private readonly Dictionary<PieceBy, IReadOnlyList<TextPiece>> _pieces = new();
        private Geometry? _outline;

        public double LineHeight => Ink.Height / Math.Max(1, Baselines.Count);

        /// <summary>The letters as one shape.</summary>
        public Geometry Outline
        {
            get
            {
                if (_outline is null) { _outline = Whole.BuildGeometry(At); _outline.Freeze(); }
                return _outline;
            }
        }

        public IReadOnlyList<TextPiece> Pieces(PieceBy by)
        {
            if (_pieces.TryGetValue(by, out var known)) return known;
            var list = new List<TextPiece>();
            if (by == PieceBy.Line)
            {
                foreach (var line in Pieces(PieceBy.Word).GroupBy(w => w.Line))
                {
                    var words = line.ToList();
                    var group = new DrawingGroup();
                    using (var d = group.Open()) foreach (var w in words) d.DrawDrawing(w.Drawing);
                    group.Freeze();
                    list.Add(new TextPiece(words[0].Start, words[^1].Start + words[^1].Length - words[0].Start, words.Select(w => w.Box).Aggregate(Rect.Union), group, line.Key));
                }
            }
            else
                foreach (var (start, length) in Spans(by))
                {
                    if (Whole.BuildHighlightGeometry(At, start, length) is not { } area || area.Bounds.IsEmpty) continue;   // cut off at the end
                    var box = area.Bounds;
                    int line = 0;
                    double best = double.MaxValue;
                    for (int i = 0; i < Baselines.Count; i++)
                    {
                        double b = Baselines[i] + At.Y, off = b < box.Top ? box.Top - b : b > box.Bottom ? b - box.Bottom : 0;
                        if (off < best - 0.01) (best, line) = (off, i);
                    }
                    list.Add(new TextPiece(start, length, box, Part(start, length, new Point(box.X, Baselines[line] + At.Y)), line));
                }
            return _pieces[by] = list;
        }

        private IEnumerable<(int, int)> Spans(PieceBy by)
        {
            if (by == PieceBy.Word)
            {
                for (int i = 0; i < Plain.Length;)
                {
                    if (char.IsWhiteSpace(Plain[i])) { i++; continue; }
                    int from = i;
                    while (i < Plain.Length && !char.IsWhiteSpace(Plain[i])) i++;
                    yield return (from, i - from);
                }
                yield break;
            }
            // A letter with its accents and signs is one piece, and so is an emoji of several parts.
            var letters = StringInfo.GetTextElementEnumerator(Plain);
            while (letters.MoveNext())
                if (letters.GetTextElement() is var letter && !string.IsNullOrWhiteSpace(letter)) yield return (letters.ElementIndex, letter.Length);
        }
    }

    private readonly Dictionary<string, LaidText> _laidTexts = new(StringComparer.Ordinal);

    /// <param name="ink">The letters' colour; with <paramref name="ink2"/>, the colour they start from, from left to right.</param>
    /// <param name="style">"outline" or "shadow" for letters that read on any picture.</param>
    /// <param name="filled">The box is as wide as the room given, not as the letters.</param>
    /// <param name="window">What fills the letters in place of a colour, for the room they take; <paramref name="windowName"/> when it stays as it is while they show.</param>
    private LaidText Lay(string text, double size, double width, Typeface face, string? align, Color ink, Color? ink2 = null, Color? accent = null, string? style = null, bool filled = false, int lines = 14, bool even = true, Func<Rect, Brush?>? window = null, string? windowName = null)
    {
        size = Math.Max(6, size);
        string name = string.Create(CultureInfo.InvariantCulture, $"{text}\u0001{size:R}|{width:R}|{face.FontFamily}|{face.Weight}|{face.Style}|{align}|{ink}|{ink2}|{accent}|{style}|{filled}|{lines}|{even}|{windowName}");
        if ((window is null || windowName is not null) && _laidTexts.TryGetValue(name, out var known)) return known;
        var (plain, marks) = MarkedTitle(text);
        var accentBrush = Frozen(new SolidColorBrush(accent ?? Accent));
        Brush brush = Frozen(new SolidColorBrush(ink));
        FormattedText Make(string part, int offset, Brush with, double room, int most)
        {
            var t = Text(part, size, with, face, room, most);
            Marked(t, marks, accentBrush, offset);
            return t;
        }
        var whole = Make(plain, 0, brush, width, lines);
        // A word wider than its room makes all of the letters smaller: cut short, it could not be read.
        if (whole.MinWidth > width + 0.5 && width >= 50)
        {
            size = Math.Max(6, size * width / whole.MinWidth * 0.995);
            whole = Make(plain, 0, brush, width, lines);
        }
        // Lines of about the same length read better than a full line and one word.
        if (even && !filled && align is null or "center" && whole.Height > size * 2 && whole.Height < size * 7)
        {
            double tall = whole.Height, low = width * 0.45, high = width;
            for (int i = 0; i < 9; i++)
            {
                double middle = (low + high) / 2;
                whole.MaxTextWidth = Math.Max(50, middle);
                if (whole.Height > tall + 0.5) low = middle; else high = middle;
            }
            whole.MaxTextWidth = Math.Max(50, Math.Ceiling(high));
        }
        whole.TextAlignment = align switch { "left" => TextAlignment.Left, "right" => TextAlignment.Right, _ => TextAlignment.Center };
        var spots = Emojify(whole, plain);
        var room = whole.BuildHighlightGeometry(new Point())?.Bounds ?? Rect.Empty;
        if (room.IsEmpty) room = new Rect(0, 0, Math.Max(1, whole.Width), Math.Max(1, whole.Height));
        double wide = filled ? width : room.Width, left = filled ? 0 : room.X;
        var at = new Point(-left - wide / 2, -room.Y - room.Height / 2);
        if (ink2 is { } second)
        {
            brush = Frozen(new LinearGradientBrush(ink, second, new Point(at.X + room.X, 0), new Point(at.X + room.Right, room.Height * 0.3)) { MappingMode = BrushMappingMode.Absolute });
            whole.SetForegroundBrush(brush);
            InkFormulae(whole, brush);
            Marked(whole, marks, accentBrush);
            spots = Emojify(whole, plain);
        }
        if (window?.Invoke(InkRoom(whole, at)) is { } seen)
        {
            Dress(whole, brush = seen, marks, accentBrush);
            spots = Emojify(whole, plain);
        }
        Drawing Draw(FormattedText t, Point origin, List<EmojiSpot>? emoji)
        {
            var g = new DrawingGroup();
            using (var d = g.Open())
            {
                if (style is "outline" or "shadow")
                {
                    var shape = t.BuildGeometry(origin);
                    var dark = LookCheck.Contrast(ink, Colors.Black) >= LookCheck.Contrast(ink, Colors.White) ? Color.FromRgb(0x0B, 0x11, 0x1C) : Colors.White;
                    if (style == "outline") d.DrawGeometry(null, FrozenPen(new Pen(Frozen(new SolidColorBrush(dark)), size * 0.17) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }), shape);
                    else
                        for (int k = 3; k >= 1; k--)
                        {
                            d.PushTransform(new TranslateTransform(size * 0.012 * k, size * 0.03 * k));
                            d.DrawGeometry(Frozen(new SolidColorBrush(Color.FromArgb(0x58, dark.R, dark.G, dark.B))), FrozenPen(new Pen(Frozen(new SolidColorBrush(Color.FromArgb(0x24, dark.R, dark.G, dark.B))), size * 0.03 * k) { LineJoin = PenLineJoin.Round }), shape);
                            d.Pop();
                        }
                }
                Put(d, t, origin);
                DrawEmoji(d, t, origin, emoji, size, ink);
            }
            g.Freeze();
            return g;
        }
        var bare = new DrawingGroup();
        using (var d = bare.Open()) d.DrawText(whole, new Point());
        var made = new LaidText
        {
            Whole = whole, Plain = plain, Marks = marks, At = at, Size = size,
            Ink = new Rect(at.X + room.X, at.Y + room.Y, room.Width, room.Height), Box = new Rect(-wide / 2, -room.Height / 2, wide, room.Height),
            Drawn = Draw(whole, at, spots), Baselines = Baselines(bare, room, size),
            Part = (start, length, foot) =>
            {
                (start, length) = MathInText.Whole(plain, start, length);
                var t = Make(plain.Substring(start, length), start, brush, 100_000, 1);
                var emoji = Emojify(t, plain.Substring(start, length));
                return Draw(t, new Point(foot.X, foot.Y - t.Baseline), emoji);
            },
        };
        if (window is not null && windowName is null) return made;
        if (_laidTexts.Count > 160) _laidTexts.Clear();
        return _laidTexts[name] = made;
    }

    /// <summary>Where each line's letters stand.</summary>
    private static IReadOnlyList<double> Baselines(DrawingGroup drawn, Rect room, double size)
    {
        var found = new List<double>();
        void Walk(Drawing d)
        {
            if (d is DrawingGroup g) foreach (var child in g.Children) Walk(child);
            else if (d is GlyphRunDrawing { GlyphRun: { } run }) found.Add(run.BaselineOrigin.Y);
        }
        Walk(drawn);
        var lines = new List<double>();
        foreach (var y in found.OrderBy(y => y)) if (lines.Count == 0 || y - lines[^1] > size * 0.4) lines.Add(y);
        if (lines.Count == 0) lines.Add(room.Y + room.Height * 0.8);
        return lines;
    }

    // ------------------------------------------------------------------ drawn as it comes in

    /// <summary>True when what the scene shows is a picture, so text on it needs a ground of its own to be read.</summary>
    private bool OnPicture(ElementNow n) => _surface is null && n.Scene.Scene.Kind is SceneKind.Step or SceneKind.Image or SceneKind.Game or SceneKind.Stage;

    /// <summary>The element's own colour, on its way to another if it is moving to one.</summary>
    private static Color Tone(ElementNow n, Color usual) =>
        n.S.Colour is { } c ? Color.FromArgb((byte)Math.Round(Math.Clamp(c.A, 0, 255)), (byte)Math.Round(Math.Clamp(c.R, 0, 255)), (byte)Math.Round(Math.Clamp(c.G, 0, 255)), (byte)Math.Round(Math.Clamp(c.B, 0, 255))) : ColourOf(n.E.Color, usual);

    private Color Paper => _surface ?? ColourOf(C.Canvas.Background, Colors.Black);
    private Color InkOnPaper => _surface is { } on ? ((SolidColorBrush)ContrastOn(on)).Color : ((SolidColorBrush)CardText).Color;
    /// <summary>The accent as it reads on what the element is drawn on.</summary>
    private Color AccentFor(ElementNow n) => _surface is { } on ? AccentOnSurface(on) : OnPicture(n) ? Accent : ((SolidColorBrush)AccentOn()).Color;

    private Rect DrawTextElement(DrawingContext dc, ElementNow n)
    {
        var e = n.E;
        // Behind the subject of a picture it stands in the picture itself: light letters with a soft shadow, without a ground.
        bool behind = e.Behind.Of is not null && e.Style is null or "big";
        bool big = e.Style == "big", panel = e.Style == "panel" || e.Style is null && e.Fill is null && OnPicture(n) && !behind || e.Fill is not null and not "none";
        double size = 48 * U * n.S.Size * (big ? 1.6 : 1), width = (double.IsFinite(n.S.Width) ? n.S.Width : big ? 0.84 : 0.8) * _width;
        if (LiesOn(e)) (size, width) = LettersOn(n, panel);
        var back = ColourOf(e.Fill, Color.FromArgb(0xD8, 0x0B, 0x11, 0x1C));
        var ink = Tone(n, panel ? ((SolidColorBrush)ContrastOn(back)).Color : behind ? Colors.White : InkOnPaper);
        Color? second = e.Color2 is { } two ? ColourOf(two, ink) : null;
        string? edge = e.Style is "outline" or "shadow" ? e.Style : behind && !panel ? e.TextFill is null ? "shadow" : "outline" : null;
        var (window, windowName) = WindowOf(n, size, ink, panel ? back : edge is not null ? EdgeOf(ink) : Paper);
        var laid = Lay(e.Text!, size, width, FaceOfText(e), e.Align, ink, second, panel || behind ? Accent : AccentFor(n), edge, filled: double.IsFinite(n.S.Width) && e.Align is "left" or "right", window: window, windowName: windowName);
        var box = laid.Box;
        if (panel)
        {
            box = Rect.Inflate(laid.Ink, size * 0.55, size * 0.3);
            double r = Math.Min(box.Height / 2, (e.Radius ?? 18) * U);
            double shown = n.ByPieces ? VideoPlan.Ease(Math.Clamp(n.Age / 0.3, 0, 1)) : 1;
            if (shown < 1) dc.PushOpacity(shown);
            dc.DrawRoundedRectangle(new SolidColorBrush(back), null, box, r, r);
            if (shown < 1) dc.Pop();
        }
        DrawLaid(dc, n, laid, ink);
        return box;
    }

    /// <summary>A laid-out text as it is at this moment: its pieces on their way in or out, its phrases, its sweep of light.</summary>
    private void DrawLaid(DrawingContext dc, ElementNow n, LaidText laid, Color ink)
    {
        var e = n.E;
        var enter = e.Enter ?? Elements.Usual(e.Type);
        var exit = e.Exit ?? new Entrance { Kind = "fade" };
        var by = e.Spoken ? PieceBy.Word : enter.By;
        bool typed = enter.Kind == "type";
        if (typed) by = PieceBy.Letter;
        bool leaves = exit.By != PieceBy.Whole && n.Out > 0;
        if (leaves && by == PieceBy.Whole) by = exit.By;
        var phrases = n.P.Phrases.Where(p => n.T >= p.From).Select(p => (p.Phrase, K: VideoPlan.Ease(Math.Clamp((n.T - p.From) / 0.28, 0, 1)) * (1 - VideoPlan.Ease(Math.Clamp((n.T - p.To) / 0.28, 0, 1))))).Where(p => p.K > 0).ToList();
        if (phrases.Count > 0 && by is PieceBy.Whole or PieceBy.Line) by = PieceBy.Word;

        // Marked stretches: the highlighter goes over them once the words are in.
        double landed = n.P.EnterSeconds + (by == PieceBy.Whole ? 0 : e.Spoken && n.P.ItemTimes.Count > 0 ? n.P.ItemTimes[^1] - n.P.Start : n.P.Gap * laid.Pieces(by).Count);
        double shines = Math.Clamp(n.Scene.Scene.AccentGlow ?? C.Canvas.AccentGlow, 0, 1);
        if (shines > 0 && n.Out <= 0 && laid.Marks.Any(m => !m.Highlight) && LettersOf(laid.Drawn, accent: true) is { } accents)
            DrawLight(dc, accents, AccentFor(n), laid.Size, shines * VideoPlan.Ease(Math.Clamp((n.Age - landed) / 0.6, 0, 1)), FormattableString.Invariant($"{ItemName(n.Scene, n.P)}/{n.Copy}"));
        if (laid.Marks.Any(m => m.Highlight) && n.Out <= 0)
            DrawHighlights(dc, laid.Whole, laid.At, laid.Marks, VideoPlan.Ease(Math.Clamp((n.Age - landed) / 0.45, 0, 1)));
        if (by == PieceBy.Whole)
        {
            dc.DrawDrawing(laid.Drawn);
            DrawSweep(dc, n, laid);
            return;
        }
        var pieces = laid.Pieces(by);
        int shown = typed ? (int)Math.Floor(pieces.Count * n.In + 1e-6) : pieces.Count;
        double line = laid.LineHeight, unit = by == PieceBy.Line ? line * 0.9 : line * 0.6;
        var lit = new Dictionary<Color, IReadOnlyList<TextPiece>>();
        var (starts, ends) = (new Dictionary<TextPhrase, int>(), new Dictionary<TextPhrase, int>());
        foreach (var (p, _) in phrases)
        {
            int at = laid.Plain.IndexOf(p.Text, StringComparison.OrdinalIgnoreCase);
            (starts[p], ends[p]) = (at, at + p.Text.Length);
        }
        bool Inside(TextPhrase p, TextPiece x) => starts[p] >= 0 && x.Start < ends[p] && x.Start + x.Length > starts[p];
        double alone = phrases.Where(p => p.Phrase.How == "alone").Select(p => p.K).DefaultIfEmpty(0).Max();
        // Boxes, lines and light go behind the words.
        foreach (var (p, k) in phrases)
        {
            if (p.How is not ("box" or "underline" or "glow")) continue;
            var c = ColourOf(p.Color, AccentFor(n));
            if (p.How == "glow")
            {
                var letters = new GeometryGroup { FillRule = FillRule.Nonzero };
                foreach (var x in pieces.Where(x => Inside(p, x))) if (LettersOf(x.Drawing, accent: false) is { } some) letters.Children.Add(some);
                if (letters.Children.Count > 0) DrawLight(dc, letters, c, laid.Size, k, FormattableString.Invariant($"{ItemName(n.Scene, n.P)}/{n.Copy}/{starts[p]}"));
                continue;
            }
            foreach (var row in Lines(pieces.Where(x => Inside(p, x)).Select(x => x.Box)))
            {
                if (p.How == "box")
                {
                    var frame = Rect.Inflate(row, laid.Size * 0.16, laid.Size * 0.02);
                    dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb((byte)(0x30 * k), c.R, c.G, c.B)), new Pen(new SolidColorBrush(Color.FromArgb((byte)(255 * k), c.R, c.G, c.B)), 3.5 * U), frame, 10 * U, 10 * U);
                }
                else
                {
                    double y = row.Bottom - row.Height * 0.06;
                    dc.DrawLine(new Pen(new SolidColorBrush(c), Math.Max(3 * U, laid.Size * 0.075)) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, new Point(row.X, y), new Point(row.X + row.Width * k, y));
                }
            }
        }
        for (int i = 0; i < shown; i++)
        {
            var piece = pieces[i];
            double from = e.Spoken ? i < n.P.ItemTimes.Count ? n.P.ItemTimes[i] : n.P.Start : n.P.Start + i * n.P.Gap;
            double p = typed || !n.ByPieces ? 1 : n.P.EnterSeconds <= 0 ? n.T >= from ? 1 : 0 : (n.T - from) / n.P.EnterSeconds;
            if (p <= 0) continue;
            var pose = Arriving(enter, typed || !n.ByPieces ? 1 : p, unit);
            if (leaves)
            {
                const double spread = 0.6;
                var gone = Leaving(exit, Math.Clamp((n.Out - spread * i / Math.Max(1, pieces.Count)) / (1 - spread), 0, 1), unit);
                pose.Dx += gone.Dx; pose.Dy += gone.Dy; pose.Scale *= gone.Scale; pose.Rotation += gone.Rotation; pose.Opacity *= gone.Opacity; pose.Blur += gone.Blur;
            }
            Color? light = null;
            double much = 0;
            bool kept = alone <= 0;
            foreach (var (ph, k) in phrases)
            {
                if (!Inside(ph, piece)) continue;
                if (ph.How is null or "light") { light = ColourOf(ph.Color, AccentFor(n)); much = k; }
                else if (ph.How == "lift") { pose.Dy -= line * 0.07 * k; pose.Scale *= 1 + 0.09 * k; }
                else if (ph.How == "alone") kept = true;
            }
            double opacity = pose.Opacity * (kept ? 1 : 1 - 0.7 * alone);
            if (opacity <= 0.003 || pose.Scale <= 0.003) continue;
            bool moved = pose.Dx != 0 || pose.Dy != 0 || pose.Scale != 1 || pose.Rotation != 0;
            if (moved)
            {
                double cx = piece.Box.X + piece.Box.Width / 2, cy = pose.FromTop ? piece.Box.Y : piece.Box.Y + piece.Box.Height / 2;
                var m = Matrix.Identity;
                m.ScaleAt(pose.Scale, pose.Scale, cx, cy);
                m.RotateAt(pose.Rotation, cx, cy);
                m.Translate(pose.Dx, pose.Dy);
                dc.PushTransform(new MatrixTransform(m));
            }
            if (opacity < 0.998) dc.PushOpacity(opacity);
            if (pose.Blur * U >= 0.8 && piece.Drawing is DrawingGroup sharp) DrawSoft(dc, sharp, Matrix.Identity, Math.Round(pose.Blur * U, 1), FormattableString.Invariant($"{ItemName(n.Scene, n.P)}/{n.Copy}/{by}{i}"));
            else if (light is { } c && much > 0)
            {
                if (!lit.TryGetValue(c, out var same)) lit[c] = same = Lay(e.Text!, laid.Size, laid.Box.Width > laid.Ink.Width + 1 ? laid.Box.Width : laid.Whole.MaxTextWidth, FaceOfText(e), e.Align, c, null, c, e.Style is "outline" or "shadow" ? e.Style : null, laid.Box.Width > laid.Ink.Width + 1, even: false).Pieces(by);
                if (much < 0.998) { dc.PushOpacity(1 - much); dc.DrawDrawing(piece.Drawing); dc.Pop(); dc.PushOpacity(much); }
                dc.DrawDrawing(i < same.Count ? same[i].Drawing : piece.Drawing);
                if (much < 0.998) dc.Pop();
            }
            else dc.DrawDrawing(piece.Drawing);
            if (opacity < 0.998) dc.Pop();
            if (moved) dc.Pop();
        }
        if (typed && (n.In < 1 || n.Age - n.P.EnterSeconds < 1.6) && (n.In < 1 || (int)((n.Age - n.P.EnterSeconds) * 2.5) % 2 == 0))
        {
            // The cursor, after the last letter typed.
            var after = shown > 0 ? pieces[shown - 1].Box : pieces.Count > 0 ? new Rect(pieces[0].Box.X, pieces[0].Box.Y, 0, pieces[0].Box.Height) : laid.Ink;
            dc.DrawRectangle(new SolidColorBrush(AccentFor(n)), null, new Rect(after.Right + laid.Size * 0.05, after.Y + after.Height * 0.14, Math.Max(2, laid.Size * 0.06), after.Height * 0.72));
        }
        DrawSweep(dc, n, laid);
    }

    /// <summary>A band of light passing over the letters once they have landed.</summary>
    private void DrawSweep(DrawingContext dc, ElementNow n, LaidText laid)
    {
        if (!n.E.Sweep) return;
        int pieces = n.ByPieces ? laid.Pieces(n.E.Spoken ? PieceBy.Word : n.E.Enter?.By ?? PieceBy.Letter).Count : 0;
        double since = n.Age - n.P.EnterSeconds * 0.8 - n.P.Gap * pieces, p = since / 0.95;
        if (p is <= 0 or >= 1) return;
        DrawLight(dc, laid.Outline, laid.Ink, p);
    }
}
