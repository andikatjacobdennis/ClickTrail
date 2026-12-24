using System.Globalization;
using System.Windows;
using System.Windows.Media;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>
/// Paints a sheet of figures (<see cref="FigureSheet"/>): the boxes, words, links, paths and formulae that the kinds of
/// scene in <see cref="SceneFamilies"/> are made of. Every kind looks alike because all of them are painted here.
/// </summary>
public sealed partial class CompositionRenderer
{
    /// <summary>A scene of one of the kinds kept in one place: its title, then what its plan holds.</summary>
    private void DrawFamily(DrawingContext dc, int index, Scene s, double local)
    {
        if (_timeline.Lesson(index)?.Family is not { } plan) return;
        if (ByHand.Is(s.Write) && plan is FigurePlan drawn) { DrawFamilyByHand(dc, index, s, drawn, _poster ? plan.Poster : local); return; }
        var area = LessonArea(index);
        if (s.Title is { Length: > 0 } heading)
        {
            var t = Text(TitleWords(heading), 40 * U, CardText, Bold, area.Width, 1);
            Put(dc, t, new Point(area.X + (area.Width - t.Width) / 2, area.Y));
            area = new Rect(area.X, area.Y + t.Height + 20 * U, area.Width, Math.Max(40 * U, area.Height - t.Height - 20 * U));
        }
        double at = _poster ? plan.Poster : local;
        switch (plan)
        {
            case FigurePlan figures: DrawSheet(dc, area, figures.Sheet, at); break;
        }
    }

    private FigureInks InksOf(Color back) => new(HexOf(Color.FromRgb(back.R, back.G, back.B)), HexOf(Accent), IsLight(back));
    private static string HexOf(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    /// <summary>The figures that stand on each window (those that are cut off at its edges), in the order they are painted; null: the sheet itself.</summary>
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<FigureSheet, Dictionary<int, List<Figure>>> _figureSheets = new();

    private static Dictionary<int, List<Figure>> Order(FigureSheet sheet)
    {
        var made = new Dictionary<int, List<Figure>>();
        foreach (var f in sheet.Figures)
        {
            var window = f.Parent;
            while (window is { Clips: false }) window = window.Parent;
            int key = window?.Id ?? -1;
            if (!made.TryGetValue(key, out var list)) made[key] = list = new();
            list.Add(f);
        }
        foreach (var list in made.Values) list.Sort((a, b) => a.Layer != b.Layer ? a.Layer.CompareTo(b.Layer) : a.Id.CompareTo(b.Id));
        return made;
    }

    /// <summary>Paints a sheet at a moment, fitted into an area and centred in it.</summary>
    internal void DrawSheet(DrawingContext dc, Rect area, FigureSheet sheet, double t, FigureInks? inks = null)
    {
        double k = Math.Min(area.Width / sheet.Width, area.Height / sheet.Height);
        inks ??= InksOf(Paper);
        dc.PushTransform(new MatrixTransform(k, 0, 0, k, area.X + (area.Width - sheet.Width * k) / 2, area.Y + (area.Height - sheet.Height * k) / 2));
        _handSheet = _hand is null ? null : _handSheets.GetValue(sheet, HandSheetOf);
        _sheetPlace = new Matrix(k, 0, 0, k, area.X + (area.Width - sheet.Width * k) / 2, area.Y + (area.Height - sheet.Height * k) / 2);
        DrawGroup(dc, _figureSheets.GetValue(sheet, Order), -1, t, inks);
        if (_hand is not null) DrawHandOver(dc, sheet, t, inks);
        dc.Pop();
    }

    private void DrawGroup(DrawingContext dc, Dictionary<int, List<Figure>> order, int window, double t, FigureInks inks)
    {
        if (!order.TryGetValue(window, out var figures)) return;
        foreach (var f in figures)
        {
            var n = f.At(t);
            if (_hand is not null) n = HandNow(f, n, t);
            if (!n.Seen) continue;
            if (f.Kind == FigureKind.Link) DrawLinkFigure(dc, f, n, t, inks);
            else if (f.Kind == FigureKind.Space) DrawSpaceFigure(dc, f, n, t, inks);
            else DrawFigure(dc, f, n, inks);
            if (!f.Clips) continue;
            var clip = FigureShape(f, new Rect(-n.W / 2, -n.H / 2, n.W, n.H)).Clone();
            clip.Transform = PlaceOf(n);
            clip.Freeze();
            dc.PushClip(clip);
            DrawGroup(dc, order, f.Id, t, inks);
            dc.Pop();
        }
    }

    private static MatrixTransform PlaceOf(FigureNow n)
    {
        var m = Matrix.Identity;
        if (n.Scale != 1) m.Scale(n.Scale, n.Scale);
        if (n.Turn != 0) m.Rotate(n.Turn);
        m.Translate(n.X, n.Y);
        return new MatrixTransform(m);
    }

    /// <summary>A colour on its way from one name to another; null when there is none.</summary>
    private static Color? Tone((string From, string To, double Share) c, FigureInks inks)
    {
        static Color Of(string name, FigureInks inks) => ColourOf(inks.Hex(name), Colors.Gray);
        if (c.From == "none" && c.To == "none") return null;
        if (c.From == c.To || c.Share >= 1) return c.To == "none" ? null : Of(c.To, inks);
        if (c.From == "none") return Faint(Of(c.To, inks), c.Share);
        if (c.To == "none") return Faint(Of(c.From, inks), 1 - c.Share);
        return Mix(Of(c.From, inks), Of(c.To, inks), c.Share);
    }

    private readonly Dictionary<(string Shape, double W, double H, double Corner), Geometry> _figureShapes = new();

    /// <summary>The outline of a figure's shape round its middle.</summary>
    private Geometry FigureShape(Figure f, Rect r)
    {
        var key = (f.Shape, r.Width, r.Height, f.Corner);
        if (_figureShapes.TryGetValue(key, out var known)) return known;
        if (_figureShapes.Count > 4000) _figureShapes.Clear();   // sizes that change each frame are not worth keeping
        Point P(double x, double y) => new(r.X + r.Width * x, r.Y + r.Height * y);
        Geometry Lines(params Point[] points)
        {
            var g = new StreamGeometry();
            using (var c = g.Open()) { c.BeginFigure(points[0], true, true); c.PolyLineTo(points.Skip(1).ToList(), true, true); }
            return g;
        }
        double corner = Math.Min(f.Corner, Math.Min(r.Width, r.Height) / 2), low = Math.Min(r.Height * 0.16, 26);
        Geometry made = f.Shape switch
        {
            "pill" => new RectangleGeometry(r, r.Height / 2, r.Height / 2),
            "circle" => new EllipseGeometry(P(0.5, 0.5), r.Width / 2, r.Height / 2),
            "diamond" => Lines(P(0.5, 0), P(1, 0.5), P(0.5, 1), P(0, 0.5)),
            "hexagon" => Lines(P(0.16, 0), P(0.84, 0), P(1, 0.5), P(0.84, 1), P(0.16, 1), P(0, 0.5)),
            "triangle" => Lines(P(0.5, 0), P(1, 1), P(0, 1)),
            "cylinder" => Cylinder(r, low),
            "note" => Lines(r.TopLeft, new Point(r.Right - Math.Min(24, r.Height * 0.35), r.Y), new Point(r.Right, r.Y + Math.Min(24, r.Height * 0.35)), r.BottomRight, r.BottomLeft),
            "page" => Lines(r.TopLeft, new Point(r.Right - Math.Min(30, r.Width * 0.25), r.Y), new Point(r.Right, r.Y + Math.Min(30, r.Width * 0.25)), r.BottomRight, r.BottomLeft),
            "tab" => Tab(r, corner),
            "cloud" => Cloud(r),
            _ => new RectangleGeometry(r, corner, corner),
        };
        made.Freeze();
        return _figureShapes[key] = made;
    }

    private static Geometry Cylinder(Rect r, double low)
    {
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            var lid = new Size(r.Width / 2, low);
            c.BeginFigure(new Point(r.X, r.Y + low), true, true);
            c.ArcTo(new Point(r.Right, r.Y + low), lid, 0, false, SweepDirection.Clockwise, true, true);
            c.LineTo(new Point(r.Right, r.Bottom - low), true, true);
            c.ArcTo(new Point(r.X, r.Bottom - low), lid, 0, false, SweepDirection.Clockwise, true, true);
            c.BeginFigure(new Point(r.X, r.Y + low), false, false);
            c.ArcTo(new Point(r.Right, r.Y + low), lid, 0, false, SweepDirection.Counterclockwise, true, true);
        }
        return g;
    }

    private static Geometry Tab(Rect r, double corner)
    {
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            var round = new Size(corner, corner);
            c.BeginFigure(r.BottomLeft, true, true);
            c.LineTo(new Point(r.X, r.Y + corner), true, true);
            c.ArcTo(new Point(r.X + corner, r.Y), round, 0, false, SweepDirection.Clockwise, true, true);
            c.LineTo(new Point(r.Right - corner, r.Y), true, true);
            c.ArcTo(new Point(r.Right, r.Y + corner), round, 0, false, SweepDirection.Clockwise, true, true);
            c.LineTo(r.BottomRight, true, true);
        }
        return g;
    }

    private static Geometry Cloud(Rect r)
    {
        var shape = Geometry.Parse("M24,84 A20,20 0 0 1 20,45 A26,26 0 0 1 66,26 A22,22 0 0 1 104,38 A24,24 0 0 1 102,84 Z").Clone();
        shape.Transform = new MatrixTransform(r.Width / 124, 0, 0, r.Height / 78, r.X - 2 * r.Width / 124, r.Y - 12 * r.Height / 78);
        return shape;
    }

    private void DrawFigure(DrawingContext dc, Figure f, FigureNow n, FigureInks inks)
    {
        if (n.Opacity < 1) dc.PushOpacity(n.Opacity);
        dc.PushTransform(PlaceOf(n));
        var box = new Rect(-n.W / 2, -n.H / 2, Math.Max(0, n.W), Math.Max(0, n.H));
        switch (f.Kind)
        {
            case FigureKind.Path: DrawPathFigure(dc, f, n, box, inks); break;
            case FigureKind.Formula: DrawFormulaFigure(dc, f, n, box, inks); break;
            case FigureKind.Picture: DrawPictureFigure(dc, f, box); break;
            default: DrawBoxFigure(dc, f, n, box, inks); break;
        }
        dc.Pop();
        if (n.Opacity < 1) dc.Pop();
    }

    /// <summary>Lines of light round a shape, fainter the further out.</summary>
    private static void DrawHalo(DrawingContext dc, Geometry shape, double strength, Color colour)
    {
        for (int i = 4; i >= 1; i--)
            dc.DrawGeometry(null, new Pen(new SolidColorBrush(Faint(colour, 0.13 * strength)), i * 7) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, shape);
    }

    private static Pen? EdgePen(Figure f, FigureNow n, FigureInks inks)
    {
        if (n.Thick <= 0 || Tone(n.Edge, inks) is not { } c) return null;
        var pen = new Pen(new SolidColorBrush(c), n.Thick) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, DashCap = PenLineCap.Round };
        if (f.Dashed) pen.DashStyle = new DashStyle(new[] { 1.6, 2.8 }, 0);
        if (f.Flat) (pen.StartLineCap, pen.EndLineCap) = (PenLineCap.Flat, PenLineCap.Flat);
        return pen;
    }

    private void DrawBoxFigure(DrawingContext dc, Figure f, FigureNow n, Rect box, FigureInks inks)
    {
        var words = WordsOf(f, n, box, inks);
        if (f.Shape != "none" && box is { Width: > 0, Height: > 0 })
        {
            if (f.Shape == "snug")
            {
                double w = words.Select(x => x.Laid.Width).DefaultIfEmpty(0).Max() + f.Pad * 2;
                box = new Rect(f.Align == "left" ? box.X : f.Align == "right" ? box.Right - w : -w / 2, box.Y, w, box.Height);
            }
            var shape = FigureShape(f, box);
            if (f.Shadow)
                for (int i = 5; i >= 1; i--)
                    dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(14, 0, 0, 0)), null, new Rect(box.X - i * 2, box.Y - i * 2 + 5, box.Width + i * 4, box.Height + i * 4), f.Corner + i * 2, f.Corner + i * 2);
            if (n.Glow > 0 && _hand is null) DrawHalo(dc, shape, n.Glow, ColourOf(inks.Hex("accent"), Accent));
            var fill = Tone(n.Fill, inks) is { } c ? new SolidColorBrush(n.Drawn < 1 ? Faint(c, n.Drawn) : c) : null;
            var pen = EdgePen(f, n, inks);
            if (n.Drawn >= 1 && _hand is null) dc.DrawGeometry(fill, pen, shape);
            else
            {
                if (fill is not null) dc.DrawGeometry(fill, null, shape);
                if (pen is not null) DrawLineOf(dc, pen, n.Drawn >= 1 ? shape : Trimmed(shape, 0, n.Drawn, _hand is not null), f);
            }
            if (f.Shape is "note" or "page" && pen is not null)
            {
                double fold = f.Shape == "note" ? Math.Min(24, box.Height * 0.35) : Math.Min(30, box.Width * 0.25);
                var corner = new StreamGeometry();
                using (var g = corner.Open())
                {
                    g.BeginFigure(new Point(box.Right - fold, box.Y), false, false);
                    g.LineTo(new Point(box.Right - fold, box.Y + fold), true, true);
                    g.LineTo(new Point(box.Right, box.Y + fold), true, true);
                }
                DrawLineOf(dc, pen, corner, f);
            }
        }
        DrawWordsOf(dc, words, n);
    }

    private void DrawWordsOf(DrawingContext dc, List<(LaidWords Laid, double Opacity, Point At)> words, FigureNow n)
    {
        foreach (var (laid, opacity, at) in words)
        {
            if (opacity < 1) dc.PushOpacity(opacity);
            dc.PushTransform(new TranslateTransform(at.X, at.Y));
            DrawWordsSoFar(dc, laid, _hand is null ? 1 : n.Typed);
            dc.Pop();
            if (opacity < 1) dc.Pop();
        }
    }

    // ------------------------------------------------------------------ words

    /// <param name="Rows">Where each line of the words is, for a hand that writes them one after another.</param>
    private sealed record LaidWords(Drawing Drawing, double Width, double Height, IReadOnlyList<Rect> Rows);

    /// <param name="Look">In handwriting with this look ("plain", "chalk", "crayon", "brush"), its letters varied by the seed; null: printed.</param>
    private readonly record struct WordsKey(string Text, double Size, string Font, string Align, double Width, double Height, int Lines, bool Marks, string? Language, string? Icon, string IconAt, double IconSize,
        Color Ink, Color Accent, int Typed, string? Look = null, int Seed = 0);

    private readonly Dictionary<WordsKey, LaidWords> _figureWords = new();

    /// <summary>A figure's icon and words, each with how strongly it is seen and where it goes.</summary>
    private List<(LaidWords Laid, double Opacity, Point At)> WordsOf(Figure f, FigureNow n, Rect box, FigureInks inks)
    {
        var made = new List<(LaidWords, double, Point)>();
        if (Tone(n.Ink, inks) is not { } ink) return made;
        void One(string text, double opacity)
        {
            if (text.Length == 0 && f.Icon is null || opacity <= 0.003) return;
            double w = Math.Max(1, box.Width - f.Pad * 2), h = Math.Max(1, box.Height - Math.Min(f.Pad, box.Height * 0.12) * 2);
            bool written = _hand is not null && f.Language is null;
            int typed = n.Typed >= 1 || _hand is not null ? -1 : (int)Math.Round(text.Length * n.Typed);
            var key = new WordsKey(text, f.TextSize, written ? "hand" : f.Font, f.Align, w, h, f.Lines, f.Marks, f.Language, f.Icon, f.IconAt, f.IconSize, ink, ColourOf(inks.Hex("accent"), Accent), typed,
                written ? _hand!.Look : null, written ? f.Id + 1 : 0);
            if (!_figureWords.TryGetValue(key, out var laid))
            {
                if (_figureWords.Count > 6000) _figureWords.Clear();
                _figureWords[key] = laid = LayWords(key);
            }
            double x = f.Align switch { "left" => box.X + f.Pad, "right" => box.Right - f.Pad - laid.Width, _ => -laid.Width / 2 };
            double y = f.Rise switch { "top" => box.Y + Math.Min(f.Pad, box.Height * 0.12), "bottom" => box.Bottom - Math.Min(f.Pad, box.Height * 0.12) - laid.Height, _ => -laid.Height / 2 };
            made.Add((laid, opacity, new Point(x, y)));
        }
        if (n.Text.From == n.Text.To || n.Text.Share >= 1) One(n.Text.To, 1);
        else if (MostlySame(n.Text.From, n.Text.To)) { One(n.Text.From, 1 - n.Text.Share); One(n.Text.To, n.Text.Share); }
        // Two different texts never lie on each other: one goes, then the other comes.
        else if (n.Text.Share < 0.5) One(n.Text.From, 1 - n.Text.Share * 2);
        else One(n.Text.To, n.Text.Share * 2 - 1);
        return made;
    }

    private static bool MostlySame(string a, string b)
    {
        int least = Math.Min(a.Length, b.Length), start = 0, end = 0;
        while (start < least && a[start] == b[start]) start++;
        while (end < least - start && a[^(end + 1)] == b[^(end + 1)]) end++;
        return a.Length == b.Length && start + end >= a.Length * 0.6;
    }

    /// <summary>A stretch of words that look alike.</summary>
    private readonly record struct Run(string Text, bool Accent, bool Code, int Shift);

    /// <summary>Lays out an icon and words in a place, smaller if they do not fit it.</summary>
    private LaidWords LayWords(WordsKey k)
    {
        var face = k.Font switch
        {
            "semibold" => SemiBold, "bold" => Bold, "code" => Code, "hand" => Hand,
            "formula" => new Typeface(new FontFamily("Cambria Math, Times New Roman"), FontStyles.Italic, FontWeights.Normal, FontStretches.Normal), _ => Regular,
        };
        if (k.Language is not null) face = Code;
        for (double size = k.Size; ; size *= 0.94)
        {
            bool last = size * 0.94 < Math.Max(9, k.Size * 0.42);
            double side = k.Icon is null ? 0 : k.IconSize > 0 ? k.IconSize : k.IconAt == "top" ? size * 1.9 : size * 1.25;
            double gap = k.Icon is null || k.Text.Length == 0 ? 0 : k.IconAt == "top" ? size * 0.35 : size * 0.45;
            bool beside = k.Icon is not null && k.IconAt == "left";
            double room = Math.Max(1, k.Width - (beside ? side + gap : 0)), tall = Math.Max(1, k.Height - (k.Icon is not null && k.IconAt == "top" ? side + gap : 0));
            IReadOnlyList<Rect>? rows = null;
            (Drawing Drawing, double Width, double Height, int Lines)? words;
            if (k.Text.Length == 0 || k.IconAt == "only") words = null;
            else if (k.Look is not null) { var hand = LayHand(k, face, size, room); (words, rows) = ((hand.Drawing, hand.Width, hand.Height, hand.Lines), hand.Rows); }
            else words = k.Language is not null ? LayCode(k, face, size) : LayPieces(k, face, size, room);
            if (!last && words is { } w && (w.Width > room + 0.5 || w.Height > tall + 0.5 || w.Lines > k.Lines)) continue;

            var group = new DrawingGroup();
            double width = words?.Width ?? 0, height = words?.Height ?? 0;
            using (var d = group.Open())
            {
                if (k.Icon is not null)
                {
                    double all = beside ? side + gap + width : Math.Max(side, width), high = k.IconAt == "top" ? side + gap + height : Math.Max(side, height);
                    var at = k.IconAt switch
                    {
                        "top" => new Rect(k.Align == "left" ? 0 : (all - side) / 2, 0, side, side),
                        "left" => new Rect(0, (high - side) / 2, side, side),
                        _ => new Rect(0, 0, side, side),
                    };
                    DrawLineIcon(d, k.Icon, at, k.Ink);
                    if (words is { } beneath)
                    {
                        d.PushTransform(k.IconAt == "top" ? new TranslateTransform((all - width) / 2, side + gap) : new TranslateTransform(side + gap, (high - height) / 2));
                        d.DrawDrawing(beneath.Drawing);
                        d.Pop();
                    }
                    (width, height) = (all, high);
                }
                else if (words is { } only) d.DrawDrawing(only.Drawing);
            }
            group.Freeze();
            return new LaidWords(group, width, height, k.Icon is null && rows is not null ? rows : new[] { new Rect(0, 0, width, height) });
        }
    }

    /// <summary>Code: each line in the language's colours, one under another, never broken.</summary>
    private static (Drawing Drawing, double Width, double Height, int Lines) LayCode(WordsKey k, Typeface face, double size)
    {
        var lines = k.Text.Split('\n');
        double high = size * 1.45, widest = 0;
        int left = k.Typed < 0 ? int.MaxValue : k.Typed;
        var words = k.Language is { Length: > 0 } language ? Keywords(language) : null;
        var group = new DrawingGroup();
        using (var d = group.Open())
            for (int i = 0; i < lines.Length; i++)
            {
                double x = 0, y = i * high;
                string line = lines[i].Replace("\t", "    ");
                if (words is not null) line = WithMathsInComment(line, words);
                widest = Math.Max(widest, Plainly(line, size, face, Brushes.Black).WidthIncludingTrailingWhitespace);
                foreach (var (text, colour) in words is null ? new[] { (line, k.Ink) } : Tokens(line, words).Select(t => (t.Text, t.Colour == CodeText ? k.Ink : OnInk(t.Colour, k.Ink))))
                {
                    if (left <= 0) break;
                    string shown = text.Length <= left ? text : text[..left];
                    left -= text.Length;
                    var t = Plainly(shown, size, face, new SolidColorBrush(colour));
                    Put(d, t, new Point(x, y + (high - t.Height) / 2));
                    x += t.WidthIncludingTrailingWhitespace;
                }
                left--;   // the line's end
                if (k.Typed >= 0 && left < 0) { d.DrawRectangle(new SolidColorBrush(k.Accent), null, new Rect(x + 1, y + high * 0.16, Math.Max(2, size * 0.09), high * 0.68)); break; }
            }
        group.Freeze();
        return (group, widest, high * lines.Length, 1);
    }

    /// <summary>A colour of code as it reads on this page: the usual ones are for a dark window, so on light paper they are darkened.</summary>
    private static Color OnInk(Color c, Color ink) => IsLight(ink) ? c : Mix(c, Colors.Black, 0.52);

    private static FormattedText Plainly(string text, double size, Typeface face, Brush brush) => Lettered(text, Math.Max(2, size), face, brush);

    /// <summary>Words, broken into lines where they must be, each line set to its side.</summary>
    private static (Drawing Drawing, double Width, double Height, int Lines) LayPieces(WordsKey k, Typeface face, double size, double room)
    {
        // Each word is made of stretches that look alike ("H~2~O" is three).
        double line = size * (k.Font == "hand" ? 1.62 : 1.36), space = Plainly(" ", size, face, Brushes.Black).WidthIncludingTrailingWhitespace;
        var lines = new List<(List<(FormattedText Text, double X, double Shift, List<EmojiSpot>? Emoji, double Size)> Pieces, double Width)>();
        int from = 0;
        foreach (string paragraph in (k.Font == "code" ? k.Text : Units.Spaced(MathInText.Held(k.Text))).Split('\n'))
        {
            var pieces = new List<(FormattedText, double, double, List<EmojiSpot>?, double)>();
            double x = 0;
            foreach (var word in Broken(paragraph, k.Marks))
            {
                var laid = new List<(FormattedText Text, double Shift, List<EmojiSpot>? Emoji, double Size)>();
                double wide = 0;
                foreach (var run in word)
                {
                    double own = run.Shift != 0 ? size * 0.68 : run.Code ? size * 0.94 : size;
                    var t = Plainly(run.Text, own, run.Code ? Code : face, new SolidColorBrush(run.Accent ? k.Accent : k.Ink));
                    // Typed so far: what is still to come keeps its place, unseen.
                    var emoji = k.Typed < 0 ? Emojify(t, run.Text) : null;
                    if (k.Typed >= 0 && from + run.Text.Length > k.Typed) t.SetForegroundBrush(Brushes.Transparent, Math.Clamp(k.Typed - from, 0, run.Text.Length), run.Text.Length - Math.Clamp(k.Typed - from, 0, run.Text.Length));
                    from += run.Text.Length;
                    // A baseline for the whole line: small letters stand lower or higher on it.
                    double shift = line * 0.74 - t.Baseline + (run.Shift < 0 ? size * 0.2 : run.Shift > 0 ? -size * 0.36 : 0);
                    laid.Add((t, shift, emoji, own));
                    wide += t.WidthIncludingTrailingWhitespace;
                }
                from++;   // the space after it
                if (pieces.Count > 0 && x + space + wide > room) { lines.Add((pieces, x)); pieces = new(); x = 0; }
                else if (pieces.Count > 0) x += space;
                foreach (var (t, shift, emoji, own) in laid) { pieces.Add((t, x, shift, emoji, own)); x += t.WidthIncludingTrailingWhitespace; }
            }
            lines.Add((pieces, x));
        }
        double widest = lines.Max(l => l.Width);
        var group = new DrawingGroup();
        using (var d = group.Open())
            for (int i = 0; i < lines.Count; i++)
            {
                double left = k.Align switch { "left" => 0, "right" => widest - lines[i].Width, _ => (widest - lines[i].Width) / 2 };
                foreach (var (t, x, shift, emoji, own) in lines[i].Pieces)
                {
                    var at = new Point(left + x, i * line + shift);
                    Put(d, t, at);
                    DrawEmoji(d, t, at, emoji, own, k.Ink);
                }
            }
        group.Freeze();
        return (group, widest, lines.Count * line, lines.Count);
    }

    /// <summary>A line of words as the words it can be broken between, each in stretches that look alike.</summary>
    private static List<List<Run>> Broken(string text, bool marks)
    {
        var words = new List<List<Run>>();
        if (!marks)
        {
            foreach (var word in text.Split(' ')) words.Add(new() { new Run(word, false, false, 0) });
            return words;
        }
        var word_ = new List<Run>();
        var run = new System.Text.StringBuilder();
        bool accent = false, code = false;
        int shift = 0;
        void End() { if (run.Length > 0) word_.Add(new Run(run.ToString(), accent, code, shift)); run.Clear(); }
        for (int i = 0; i < text.Length; i++)
        {
            char ch = text[i];
            if (ch == '\\' && i + 1 < text.Length && text[i + 1] is '*' or '`' or '~' or '^' or '\\') { run.Append(text[++i]); continue; }
            if (code && ch != '`' && ch != ' ') { run.Append(ch); continue; }
            switch (ch)
            {
                case ' ': End(); words.Add(word_); word_ = new(); break;
                case '*' when accent || text.IndexOf('*', i + 1) > 0: End(); accent = !accent; break;
                case '`' when code || text.IndexOf('`', i + 1) > 0: End(); code = !code; break;
                case '~' when shift == -1 || text.IndexOf('~', i + 1) > 0: End(); shift = shift == -1 ? 0 : -1; break;
                case '^' when shift == 1 || text.IndexOf('^', i + 1) > 0: End(); shift = shift == 1 ? 0 : 1; break;
                default: run.Append(ch); break;
            }
        }
        End();
        words.Add(word_);
        return words;
    }

    // ------------------------------------------------------------------ paths, formulae and pictures

    private readonly Dictionary<(string Data, double X, double Y, double W, double H), Geometry> _figurePaths = new();

    /// <summary>A path stretched from its own grid over a place (its line keeps its width).</summary>
    private Geometry PathFor(Figure f, Rect box)
    {
        double sx = box.Width / Math.Max(1e-6, f.GridW), sy = box.Height / Math.Max(1e-6, f.GridH);
        var key = (f.Data, sx, sy, box.Width, box.Height);
        if (_figurePaths.TryGetValue(key, out var known)) return known;
        if (_figurePaths.Count > 3000) _figurePaths.Clear();
        Geometry shape;
        try { shape = Geometry.Parse(f.Data).Clone(); }
        catch (FormatException) { shape = Geometry.Empty.Clone(); }
        shape.Transform = new MatrixTransform(sx, 0, 0, sy, -box.Width / 2, -box.Height / 2);
        shape.Freeze();
        return _figurePaths[key] = shape;
    }

    private void DrawPathFigure(DrawingContext dc, Figure f, FigureNow n, Rect box, FigureInks inks)
    {
        var shape = PathFor(f, box);
        if (shape.IsEmpty()) return;
        var part = n.Drawn < 1 ? Trimmed(shape, 0, n.Drawn, _hand is not null) : shape;
        if (n.Glow > 0 && _hand is null) DrawHalo(dc, part, n.Glow, ColourOf(inks.Hex("accent"), Accent));
        if (f.Filled && Tone(n.Fill, inks) is { } fill) dc.DrawGeometry(new SolidColorBrush(Faint(fill, n.Drawn)), null, shape);
        if (EdgePen(f, n, inks) is { } pen) DrawLineOf(dc, pen, part, f);
        DrawWordsOf(dc, WordsOf(f, n, box, inks), n);
    }

    private readonly Dictionary<(string Tex, double Em), MathPicture> _figureFormulae = new();

    private void DrawFormulaFigure(DrawingContext dc, Figure f, FigureNow n, Rect box, FigureInks inks)
    {
        if (Tone(n.Ink, inks) is not { } ink || f.Data.Length == 0) return;
        if (!_figureFormulae.TryGetValue((f.Data, f.TextSize), out var picture))
            _figureFormulae[(f.Data, f.TextSize)] = picture = MathLayout.Build(NumbersWritten.In(MathNotation.Parse(f.Data), Numbers), f.TextSize);
        double high = picture.Ascent + picture.Descent, fit = Math.Min(1, Math.Min(box.Width / Math.Max(1, picture.Width), box.Height / Math.Max(1, high)));
        double x = f.Align switch { "left" => box.X, "right" => box.Right - picture.Width * fit, _ => -picture.Width * fit / 2 };
        dc.PushTransform(new MatrixTransform(fit, 0, 0, fit, x, -high * fit / 2 + picture.Ascent * fit));
        int seen = n.Drawn >= 1 ? int.MaxValue : (int)Math.Ceiling(picture.Items.Count * n.Drawn);
        foreach (var one in picture.Ink)
        {
            if (one.Item >= seen) continue;
            var brush = new SolidColorBrush(one.Colour ?? (one.Names.Length > 0 ? ColourOf(inks.Hex("accent"), Accent) : ink));
            dc.DrawGeometry(one.Stroke ? null : brush, one.Stroke ? new Pen(brush, one.Thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round } : null, one.Shape);
        }
        dc.Pop();
    }

    private void DrawPictureFigure(DrawingContext dc, Figure f, Rect box)
    {
        if (Image(f.Data, Math.Max(box.Width, box.Height) * 2 * U) is not { } picture) return;
        double k = Math.Min(box.Width / picture.PixelWidth, box.Height / picture.PixelHeight);
        dc.DrawImage(picture, new Rect(-picture.PixelWidth * k / 2, -picture.PixelHeight * k / 2, picture.PixelWidth * k, picture.PixelHeight * k));
    }

    // ------------------------------------------------------------------ links

    private void DrawLinkFigure(DrawingContext dc, Figure f, FigureNow n, double t, FigureInks inks)
    {
        // A link is there only as much as what it joins.
        double joined = Math.Min(Math.Min(1, f.From!.At(t).Opacity * 1.6), Math.Min(1, f.To!.At(t).Opacity * 1.6)), opacity = n.Opacity * joined;
        if (opacity <= 0.004 || n.Drawn <= 0 || EdgePen(f, n, inks) is not { } pen || f.Points(t) is not { Count: > 1 } way) return;
        var points = Part(way.Select(p => new Point(p.X, p.Y)).ToList(), n.Drawn);
        if (points.Count < 2) return;
        double size = 9 + n.Thick * 2.4;
        var colour = ((SolidColorBrush)pen.Brush).Color;
        // The line stops where a hollow or a filled head begins.
        double front = f.Head switch { "arrow" => size * 0.7, "triangle" => size * 1.25, "diamond" or "hollow" => size * 1.7, _ => 0 };
        double back = f.Tail switch { "arrow" => size * 0.7, "triangle" => size * 1.25, "diamond" or "hollow" => size * 1.7, _ => 0 };
        var line = Shortened(points, back, front);
        if (opacity < 1) dc.PushOpacity(opacity);
        var shape = Rounded(line, f.Route == "elbow" ? 14 : 0);
        if (n.Glow > 0 && _hand is null) DrawHalo(dc, shape, n.Glow, ColourOf(inks.Hex("accent"), Accent));
        DrawLineOf(dc, pen, shape, f);
        var grain = _hand is { Look: not "plain" } hand ? Texture(hand.Look, colour, 1.6 * hand.Em) : null;
        var solid = new Pen(grain ?? pen.Brush, n.Thick) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        DrawHead(dc, f.Head, points[^1], Direction(points, true), size, colour, solid, inks, grain);
        DrawHead(dc, f.Tail, points[0], Direction(points, false), size, colour, solid, inks, grain);
        if (opacity < 1) dc.Pop();
    }

    /// <summary>The first share of a way.</summary>
    private static List<Point> Part(List<Point> way, double share)
    {
        if (share >= 1) return way;
        double left = Enumerable.Range(1, way.Count - 1).Sum(i => (way[i] - way[i - 1]).Length) * share;
        var made = new List<Point> { way[0] };
        for (int i = 1; i < way.Count; i++)
        {
            double one = (way[i] - way[i - 1]).Length;
            if (left < one) { if (left > 0.01) made.Add(way[i - 1] + (way[i] - way[i - 1]) * (left / one)); break; }
            made.Add(way[i]);
            left -= one;
        }
        return made;
    }

    /// <summary>The way a line goes at its end (or comes from at its start), over its last few units, so a curve's head looks along it.</summary>
    private static Vector Direction(List<Point> way, bool end)
    {
        var tip = end ? way[^1] : way[0];
        for (int i = 1; i < way.Count; i++)
        {
            var from = end ? way[^(i + 1)] : way[i];
            if ((tip - from).Length >= 9 || i == way.Count - 1) { var v = tip - from; if (v.Length > 1e-6) v.Normalize(); return v; }
        }
        return new Vector(1, 0);
    }

    private static List<Point> Shortened(List<Point> way, double atStart, double atEnd)
    {
        static List<Point> FromEnd(List<Point> p, double by)
        {
            var made = new List<Point>(p);
            while (by > 0 && made.Count > 1)
            {
                double one = (made[^1] - made[^2]).Length;
                if (one > by) { made[^1] += (made[^2] - made[^1]) * (by / one); break; }
                if (made.Count == 2) break;
                by -= one;
                made.RemoveAt(made.Count - 1);
            }
            return made;
        }
        var end = FromEnd(way, atEnd);
        if (atStart <= 0) return end;
        end.Reverse();
        end = FromEnd(end, atStart);
        end.Reverse();
        return end;
    }

    /// <summary>A line through points, its corners rounded.</summary>
    private static Geometry Rounded(List<Point> p, double corner)
    {
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            // Counted as filled (nothing fills it), so that a hand can take it apart again.
            c.BeginFigure(p[0], true, false);
            for (int i = 1; i < p.Count; i++)
            {
                if (corner <= 0 || i == p.Count - 1) { c.LineTo(p[i], true, true); continue; }
                Vector a = p[i - 1] - p[i], b = p[i + 1] - p[i];
                double r = Math.Min(corner, Math.Min(a.Length, b.Length) / 2);
                if (r < 0.5) { c.LineTo(p[i], true, true); continue; }
                a.Normalize();
                b.Normalize();
                c.LineTo(p[i] + a * r, true, true);
                c.QuadraticBezierTo(p[i], p[i] + b * r, true, true);
            }
        }
        g.Freeze();
        return g;
    }

    private static void DrawHead(DrawingContext dc, string head, Point tip, Vector along, double size, Color colour, Pen pen, FigureInks inks, Brush? grain = null)
    {
        if (head == "none") return;
        var across = new Vector(-along.Y, along.X);
        var solid = grain ?? new SolidColorBrush(colour);
        StreamGeometry Shape(bool closed, params Point[] points)
        {
            var g = new StreamGeometry();
            using (var c = g.Open()) { c.BeginFigure(points[0], closed, closed); c.PolyLineTo(points.Skip(1).ToList(), true, true); }
            g.Freeze();
            return g;
        }
        switch (head)
        {
            case "open": dc.DrawGeometry(null, pen, Shape(false, tip - along * size + across * size * 0.55, tip, tip - along * size - across * size * 0.55)); break;
            case "triangle": dc.DrawGeometry(new SolidColorBrush(ColourOf(inks.Back, Colors.Black)), pen, Shape(true, tip, tip - along * size * 1.3 + across * size * 0.75, tip - along * size * 1.3 - across * size * 0.75)); break;
            case "diamond" or "hollow":
                dc.DrawGeometry(head == "diamond" ? solid : new SolidColorBrush(ColourOf(inks.Back, Colors.Black)), pen, Shape(true, tip, tip - along * size * 0.88 + across * size * 0.5, tip - along * size * 1.76, tip - along * size * 0.88 - across * size * 0.5));
                break;
            case "dot": dc.DrawEllipse(solid, null, tip, size * 0.42, size * 0.42); break;
            case "bar": dc.DrawLine(pen, tip + across * size * 0.7, tip - across * size * 0.7); break;
            case "cross":
                dc.DrawLine(pen, tip - along * size * 0.5 + across * size * 0.5, tip + along * size * 0.5 - across * size * 0.5);
                dc.DrawLine(pen, tip - along * size * 0.5 - across * size * 0.5, tip + along * size * 0.5 + across * size * 0.5);
                break;
            default: dc.DrawGeometry(solid, null, Shape(true, tip, tip - along * size * 1.1 + across * size * 0.56, tip - along * size * 0.82, tip - along * size * 1.1 - across * size * 0.56)); break;
        }
    }
}
