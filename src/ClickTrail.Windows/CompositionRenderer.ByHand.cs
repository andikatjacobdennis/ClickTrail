using System.Windows;
using System.Windows.Media;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>
/// Sheets of figures put on a board by hand: lines in the grain of chalk or crayon, words in handwriting with no two letters
/// quite alike, the tool in the hand where the line is being drawn, and dust that falls from a stick of chalk.
/// </summary>
public sealed partial class CompositionRenderer
{
    /// <summary>What a scene is drawn with while it is painted by hand; null: printed, as usual.</summary>
    private HandLook? _hand;

    /// <param name="How">"pen", "chalk", "brush" or "crayon".</param>
    /// <param name="Wobble">How far a line strays from a ruler's (0: a ruler is used).</param>
    private sealed record HandLook(string How, double Wobble, double Em)
    {
        public string Look => How is "pen" ? "plain" : How;
    }

    private sealed class HandSheet
    {
        public required IReadOnlyList<HandStroke> Strokes { get; init; }
        public required Dictionary<Figure, HandStroke> Entrances { get; init; }
        /// <summary>The way each stroke goes, on the sheet, with how far along each point is.</summary>
        public Dictionary<HandStroke, (List<Point> Points, List<double> Far)> Ways { get; } = new();
    }

    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<FigureSheet, HandSheet> _handSheets = new();

    private static HandSheet HandSheetOf(FigureSheet sheet)
    {
        var strokes = ByHand.Strokes(sheet);
        return new HandSheet { Strokes = strokes, Entrances = strokes.Where(s => s.Comes).ToDictionary(s => s.Figure) };
    }

    /// <summary>The strokes of the sheet that is being painted by hand.</summary>
    private HandSheet? _handSheet;

    private static readonly Color ChalkInk = Color.FromRgb(0xF4, 0xF1, 0xE6);

    /// <summary>A scene of figures drawn by hand: its board, its title in the same hand, then the sheet with the tool over it.</summary>
    private void DrawFamilyByHand(DrawingContext dc, int index, Scene s, FigurePlan plan, double at)
    {
        var area = LessonArea(index);
        Color? surface = s.Board switch { "chalkboard" => ChalkboardSurface, "whiteboard" => WhiteboardSurface, _ => null };
        if (s.Board is not null) DrawBoard(dc, s.Board);
        var paper = surface ?? Color.FromRgb(Paper.R, Paper.G, Paper.B);
        var ink = s.Board switch { "chalkboard" => ChalkInk, "whiteboard" => Color.FromRgb(0x1E, 0x29, 0x3B), _ => ((SolidColorBrush)CardText).Color };
        var inks = new FigureInks(HexOf(paper), HexOf(Readable(Accent, 3, surface, ink)), IsLight(paper));
        // A figure whose lines have to be straight is drawn with a ruler, everything else freely.
        _hand = new HandLook(s.Write!, s.Kind is SceneKind.Geometry ? 0 : 1.5, 46);
        try
        {
            if (s.Title is { Length: > 0 } heading)
            {
                var t = HandWords(TitleWords(heading), 40 * U, area.Width, 1, ink, s.Write!, 5);
                double top = Math.Max(area.Y, s.Board is null ? 0 : UnderFrame);
                DrawAt(dc, t, new Point(area.X + (area.Width - t.Width) / 2, top));
                area = new Rect(area.X, top + t.Height + 14 * U, area.Width, Math.Max(40 * U, area.Bottom - top - t.Height - 14 * U));
            }
            DrawSheet(dc, area, plan.Sheet, at, inks);
        }
        finally { _hand = null; }
    }

    private static void DrawAt(DrawingContext dc, LaidWords words, Point at)
    {
        dc.PushTransform(new TranslateTransform(at.X, at.Y));
        dc.DrawDrawing(words.Drawing);
        dc.Pop();
    }

    /// <summary>Words in handwriting, laid out in a width; smaller when they need more lines than they may have.</summary>
    private LaidWords HandWords(string text, double size, double room, int lines, Color ink, string how, int seed, string align = "center")
    {
        var key = new WordsKey(text, size, "hand", align, Math.Max(1, room), size * 1.5 * lines, lines, false, null, null, "left", 0, ink, Accent, -1, how == "pen" ? "plain" : how, seed);
        if (_figureWords.TryGetValue(key, out var laid)) return laid;
        if (_figureWords.Count > 6000) _figureWords.Clear();
        return _figureWords[key] = LayWords(key);
    }

    // ------------------------------------------------------------------ one moment of a figure

    /// <summary>A figure as it is while the hand draws it: in its place, its outline first and then its words, as far as the hand has come.</summary>
    private FigureNow HandNow(Figure f, FigureNow n, double t)
    {
        // On a board there are no panels: only what is tinted has a ground, and every line is chalk or ink, none is faint.
        n = n with { Fill = (Bare(n.Fill.From), Bare(n.Fill.To), n.Fill.Share), Edge = (n.Edge.From == "line" ? "soft" : n.Edge.From, n.Edge.To == "line" ? "soft" : n.Edge.To, n.Edge.Share) };
        if (_handSheet?.Entrances.TryGetValue(f, out var come) != true || t < come!.Start || t >= come.End) return n;
        double share = (t - come.Start) / come.Seconds;
        var there = f.At(come.End);
        return n with
        {
            X = there.X, Y = there.Y, Scale = there.Scale, Turn = there.Turn, Opacity = there.Opacity,
            Drawn = come.Boxed ? Math.Min(n.Drawn, Math.Min(1, share / 0.6)) : n.Drawn,
            Typed = Math.Min(n.Typed, come.Boxed ? Math.Clamp((share - 0.5) / 0.5, 0, 1) : share),
        };
    }

    private static string Bare(string fill) => fill is "panel" or "window" or "back" ? "none" : fill;

    /// <summary>A line as the tool leaves it.</summary>
    private void DrawLineOf(DrawingContext dc, Pen pen, Geometry shape, Figure f)
    {
        if (_hand is not { } hand) { dc.DrawGeometry(null, pen, shape); return; }
        PutMark(dc, hand.Look, hand.Wobble > 0 ? Freely(shape, hand.Wobble, f.Id) : shape, pen.Thickness, ((SolidColorBrush)pen.Brush).Color, hand.Em, pen.DashStyle);
    }

    /// <summary>
    /// One mark in the grain of what it is made with: a stroke of a width, or a filled shape (a letter) when the width is 0.
    /// </summary>
    private void PutMark(DrawingContext dc, string look, Geometry shape, double width, Color colour, double em, DashStyle? dashes = null)
    {
        Pen Round(Brush brush, double wide)
        {
            var pen = new Pen(brush, wide) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, DashCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
            if (dashes is { Dashes.Count: > 0 }) pen.DashStyle = dashes;
            return pen;
        }
        var paint = new SolidColorBrush(colour);
        switch (look)
        {
            case "chalk" or "crayon":
            {
                var grain = Texture(look, colour, 1.6 * em);
                double edge = look == "chalk" ? 0.05 * em : 0.025 * em;
                if (width > 0)
                {
                    dc.PushOpacity(look == "chalk" ? 0.3 : 0.45);
                    dc.DrawGeometry(null, Round(grain, width * 1.3 + edge), shape);
                    dc.Pop();
                    dc.DrawGeometry(null, Round(grain, width * 1.15), shape);
                }
                else
                {
                    // Dusty edges: a soft, grainy rim round each letter.
                    dc.PushOpacity(look == "chalk" ? 0.35 : 0.5);
                    dc.DrawGeometry(null, new Pen(grain, edge) { LineJoin = PenLineJoin.Round }, shape);
                    dc.Pop();
                    dc.DrawGeometry(grain, null, shape);
                }
                break;
            }
            case "brush" when width > 0 && dashes is not { Dashes.Count: > 0 }:
            {
                // Ink that has soaked a little into the paper, then the stroke with its bristles.
                dc.PushOpacity(0.22);
                dc.DrawGeometry(paint, null, Tapered(shape, width * 1.7));
                dc.Pop();
                dc.DrawGeometry(Texture("brush", colour, 1.6 * em), null, Tapered(shape, width * 1.5));
                break;
            }
            case "brush" when width <= 0:
                dc.DrawGeometry(Texture("brush", colour, 1.6 * em), null, shape);
                dc.PushOpacity(0.75);
                dc.DrawGeometry(null, new Pen(paint, 0.02 * em) { LineJoin = PenLineJoin.Round }, shape);
                dc.Pop();
                break;
            default: dc.DrawGeometry(width > 0 ? null : paint, width > 0 ? Round(paint, width) : null, shape); break;
        }
    }

    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<Geometry, Geometry> _freely = new();

    /// <summary>A line as a hand draws it without a ruler: it strays a little to one side and the other, always in the same way.</summary>
    private Geometry Freely(Geometry shape, double by, int seed)
    {
        if (_freely.TryGetValue(shape, out var known)) return known;
        var made = new StreamGeometry();
        using (var g = made.Open())
        {
            int part = 0;
            foreach (var run in Runs(shape))
            {
                part++;
                double far = 0, phase = ByHand.Noise(seed, part) * 6.28, other = ByHand.Noise(seed, part + 50) * 6.28;
                var points = new List<Point>();
                for (int i = 1; i < run.Count; i++)
                {
                    var step = run[i] - run[i - 1];
                    double length = step.Length;
                    if (length < 1e-6) continue;
                    var across = new Vector(-step.Y, step.X) / length;
                    int cuts = Math.Max(1, (int)(length / 9));
                    for (int k = points.Count == 0 ? 0 : 1; k <= cuts; k++)
                    {
                        double at = far + length * k / cuts;
                        points.Add(run[i - 1] + step * (k / (double)cuts) + across * (by * (0.7 * Math.Sin(at * 0.021 + phase) + 0.5 * Math.Sin(at * 0.057 + other))));
                    }
                    far += length;
                }
                if (points.Count < 2) continue;
                g.BeginFigure(points[0], true, false);
                g.PolyLineTo(points.Skip(1).ToList(), true, true);
            }
        }
        made.Freeze();
        if (shape.IsFrozen) _freely.AddOrUpdate(shape, made);
        return made;
    }

    /// <summary>The lines of a shape as points close together.</summary>
    private static List<List<Point>> Runs(Geometry shape)
    {
        var made = new List<List<Point>>();
        // Lines that are not filled are left out when a shape is flattened: every line counts here.
        var path = PathGeometry.CreateFromGeometry(shape).Clone();
        foreach (var f in path.Figures) f.IsFilled = true;
        foreach (var f in path.GetFlattenedPathGeometry(0.15, ToleranceType.Absolute).Figures)
        {
            var run = new List<Point> { f.StartPoint };
            foreach (var s in f.Segments)
                if (s is LineSegment l) run.Add(l.Point);
                else if (s is PolyLineSegment p) run.AddRange(p.Points);
            if (f.IsClosed) run.Add(f.StartPoint);
            made.Add(run);
        }
        return made;
    }

    // ------------------------------------------------------------------ words

    /// <summary>Handwriting: each letter by itself, turned and moved a little, in the grain of the tool.</summary>
    private (Drawing Drawing, double Width, double Height, int Lines, IReadOnlyList<Rect> Rows) LayHand(WordsKey k, Typeface face, double size, double room)
    {
        double line = size * 1.42, space = Plainly(" ", size, face, Brushes.Black).WidthIncludingTrailingWhitespace;
        var lines = new List<(List<(FormattedText Text, double X, double Shift, Color Colour, double Size)> Letters, double Width)>();
        foreach (string paragraph in Units.Spaced(MathInText.Held(k.Text)).Split('\n'))
        {
            var letters = new List<(FormattedText, double, double, Color, double)>();
            double x = 0;
            foreach (var word in Broken(paragraph, k.Marks))
            {
                var laid = new List<(FormattedText Text, double X, double Shift, Color Colour, double Size)>();
                double wide = 0;
                foreach (var run in word)
                {
                    double own = run.Shift != 0 ? size * 0.7 : size;
                    var colour = run.Accent ? k.Accent : k.Ink;
                    foreach (var letter in LettersOf(run.Text))
                    {
                        var t = Plainly(letter, own, face, Brushes.Black);
                        laid.Add((t, wide, line * 0.72 - t.Baseline + (run.Shift < 0 ? size * 0.2 : run.Shift > 0 ? -size * 0.36 : 0), colour, own));
                        wide += t.WidthIncludingTrailingWhitespace;
                    }
                }
                if (letters.Count > 0 && x + space + wide > room) { lines.Add((letters, x)); letters = new(); x = 0; }
                else if (letters.Count > 0) x += space;
                foreach (var (t, lx, shift, colour, own) in laid) letters.Add((t, x + lx, shift, colour, own));
                x += wide;
            }
            lines.Add((letters, x));
        }
        double widest = lines.Max(l => l.Width);
        var group = new DrawingGroup();
        var rows = new List<Rect>();
        int count = 0;
        using (var d = group.Open())
            for (int i = 0; i < lines.Count; i++)
            {
                double left = k.Align switch { "left" => 0, "right" => widest - lines[i].Width, _ => (widest - lines[i].Width) / 2 };
                rows.Add(new Rect(left, i * line, lines[i].Width, line));
                foreach (var one in lines[i].Letters.GroupBy(l => l.Colour))
                {
                    var written = new GeometryGroup { FillRule = FillRule.Nonzero };
                    foreach (var (t, x, shift, _, own) in one)
                    {
                        var shape = t.BuildGeometry(new Point(left + x, i * line + shift));
                        PutFormulae(d, t, new Point(left + x, i * line + shift), (picture, _) =>
                        {
                            foreach (var ink in picture.Ink) PutMark(d, k.Look!, ink.Shape, ink.Stroke ? ink.Thickness : 0, ink.Colour ?? one.Key, size);
                        });
                        if (shape.IsEmpty()) { count++; continue; }
                        var (turn, up, side, grow) = ByHand.Letter(k.Seed, count++);
                        var m = Matrix.Identity;
                        double cx = left + x + t.WidthIncludingTrailingWhitespace / 2, cy = i * line + line * 0.55;
                        m.RotateAt(turn, cx, cy);
                        m.ScaleAt(grow, grow, cx, cy);
                        m.Translate(side * own, up * own);
                        written.Children.Add(new GeometryGroup { Children = { shape }, FillRule = FillRule.Nonzero, Transform = new MatrixTransform(m) });
                    }
                    if (written.Children.Count == 0) continue;
                    written.Freeze();
                    PutMark(d, k.Look!, written, 0, one.Key, size);
                }
            }
        group.Freeze();
        return (group, widest, lines.Count * line, lines.Count, rows);
    }

    /// <summary>The letters of a word as the hand writes them, a formula in it as one.</summary>
    private static IEnumerable<string> LettersOf(string text)
    {
        if (!MathInText.Holds(text)) { foreach (var letter in ByHand.Letters(text)) yield return letter; yield break; }
        for (int i = 0, from = 0; i <= text.Length; i++)
        {
            var formula = i < text.Length ? MathInText.At(text, i) : null;
            if (formula is null && i < text.Length) continue;
            foreach (var letter in ByHand.Letters(text[from..i])) yield return letter;
            if (formula is not { } f) yield break;
            yield return text.Substring(i, f.Length);
            i += f.Length - 1;
            from = i + 1;
        }
    }

    /// <summary>Words that are laid out, as far as the hand has written them.</summary>
    private static void DrawWordsSoFar(DrawingContext dc, LaidWords laid, double share)
    {
        if (share >= 1) { dc.DrawDrawing(laid.Drawing); return; }
        if (share <= 0) return;
        double left = laid.Rows.Sum(r => r.Width) * share;
        var seen = new GeometryGroup { FillRule = FillRule.Nonzero };
        foreach (var r in laid.Rows)
        {
            if (left <= 0) break;
            seen.Children.Add(new RectangleGeometry(new Rect(r.X - 6, r.Y - r.Height * 0.3, Math.Min(left, r.Width) + (left >= r.Width ? 12 : 6), r.Height * 1.6)));
            left -= r.Width;
        }
        seen.Freeze();
        dc.PushClip(seen);
        dc.DrawDrawing(laid.Drawing);
        dc.Pop();
    }

    // ------------------------------------------------------------------ the tool in the hand

    /// <summary>The most strokes one hand can seem to make at the same time: with more, things are drawn without it.</summary>
    private const int HandsFull = 2;

    /// <summary>The tool where it works now, and the dust that falls from it.</summary>
    private void DrawHandOver(DrawingContext dc, FigureSheet sheet, double t, FigureInks inks)
    {
        if (_hand is not { } hand || _handSheet is not { } made || _poster) return;
        if (hand.How == "chalk") DrawFallingDust(dc, u => TipAt(sheet, made, u, inks)?.At, t, ColourOf(inks.Hex("ink"), Colors.White), hand.Em, 7);
        if (TipAt(sheet, made, t, inks) is { } now) { DrawWritingTool(dc, hand.How, now.At, hand.Em, InkOf(now.Stroke, t, inks), 1); return; }
        // Between two strokes the hand goes from the one to the next; after the last it leaves.
        HandStroke? last = null, next = null;
        foreach (var s in made.Strokes)
        {
            if (s.End <= t && (last is null || s.End >= last.End) && Free(made, s.End - 0.01)) last = s;
            if (s.Start > t && (next is null || s.Start < next.Start) && Free(made, s.Start + 0.01)) next = s;
        }
        if (made.Strokes.Any(s => s.Start <= t && s.End > t)) return;
        double gap = last is null || next is null ? double.PositiveInfinity : next.Start - last.End;
        if (gap < 1.1)
        {
            double k = VideoPlan.Ease((t - last!.End) / Math.Max(1e-6, gap));
            Point from = EndOf(sheet, made, last, true, inks), to = EndOf(sheet, made, next!, false, inks);
            var on = from + (to - from) * k;
            DrawWritingTool(dc, hand.How, new Point(on.X, on.Y - Math.Min(26, (to - from).Length * 0.12) * Math.Sin(Math.PI * k)), hand.Em, InkOf(k < 0.5 ? last : next!, t, inks), 1);
        }
        else if (last is not null && t < last.End + 0.4)
        {
            double k = (t - last.End) / 0.4;
            DrawWritingTool(dc, hand.How, EndOf(sheet, made, last, true, inks) + new Vector(34, 26) * k, hand.Em, InkOf(last, t, inks), 1 - k);
        }
        else if (next is not null && t > next.Start - 0.3)
        {
            double k = (next.Start - t) / 0.3;
            DrawWritingTool(dc, hand.How, EndOf(sheet, made, next, false, inks) + new Vector(34, 26) * k, hand.Em, InkOf(next, next.Start, inks), 1 - k);
        }
    }

    private static bool Free(HandSheet made, double t) => made.Strokes.Count(s => s.Start <= t && s.End > t) <= HandsFull;

    private Color InkOf(HandStroke s, double t, FigureInks inks)
    {
        var n = s.Figure.At(Math.Max(t, s.Start));
        return Tone(s.Words || s.Boxed && n.Edge.To == "none" ? n.Ink : n.Edge, inks) ?? ColourOf(inks.Hex("ink"), Colors.White);
    }

    /// <summary>Where the tool's point is at a moment; null when nothing is being drawn, or more than a hand can do.</summary>
    private (Point At, HandStroke Stroke)? TipAt(FigureSheet sheet, HandSheet made, double t, FigureInks inks)
    {
        HandStroke? now = null;
        int many = 0;
        foreach (var s in made.Strokes)
        {
            if (s.Start > t) break;
            if (s.End <= t) continue;
            many++;
            now = s;
        }
        if (now is null || many > HandsFull) return null;
        double share = (t - now.Start) / now.Seconds;
        // A line that is drawn starts and stops softly, as its figure does.
        if (!now.Words && !now.Boxed) share = now.Figure.At(t).Drawn;
        return (OnWay(HandWay(sheet, made, now, inks), share), now);
    }

    private Point EndOf(FigureSheet sheet, HandSheet made, HandStroke s, bool end, FigureInks inks) => OnWay(HandWay(sheet, made, s, inks), end ? 1 : 0);

    private static Point OnWay((List<Point> Points, List<double> Far) way, double share)
    {
        var (points, far) = way;
        double at = far[^1] * Math.Clamp(share, 0, 1);
        int k = far.BinarySearch(at);
        if (k < 0) k = ~k;
        if (k <= 0) return points[0];
        if (k >= points.Count) return points[^1];
        double one = far[k] - far[k - 1];
        return points[k - 1] + (points[k] - points[k - 1]) * (one < 1e-9 ? 1 : (at - far[k - 1]) / one);
    }

    /// <summary>The way of a stroke on the sheet: along the line, or from letter to letter, up and down.</summary>
    private (List<Point> Points, List<double> Far) HandWay(FigureSheet sheet, HandSheet made, HandStroke s, FigureInks inks)
    {
        if (made.Ways.TryGetValue(s, out var known)) return known;
        var f = s.Figure;
        var n = f.At(s.End);
        var box = new Rect(-n.W / 2, -n.H / 2, Math.Max(0, n.W), Math.Max(0, n.H));
        var points = new List<Point>();
        if (f.Kind == FigureKind.Link) points.AddRange(f.Points(s.End).Select(p => new Point(p.X, p.Y)));
        else
        {
            var place = PlaceOf(n).Value;
            void Letters()
            {
                foreach (var (laid, _, at) in WordsOf(f, n with { Typed = 1 }, box, inks))
                    foreach (var r in laid.Rows)
                        for (double x = 0; x <= r.Width; x += Math.Max(5, r.Height * 0.16))
                            points.Add(place.Transform(new Point(at.X + r.X + x, at.Y + r.Y + r.Height * (0.6 + 0.17 * Math.Sin(x / Math.Max(1, r.Height) * 9.5)))));
            }
            if (!s.Words)
            {
                var shape = f.Kind == FigureKind.Path ? PathFor(f, box) : FigureShape(f, box);
                foreach (var run in Runs(shape)) points.AddRange(run.Select(place.Transform));
                double outline = Length(points);
                if (s.Boxed) Letters();
                // The words of a box take as long as its outline, however long that is: the hand is quicker along straight lines.
                if (s.Boxed && outline > 0 && Length(points) - outline is > 1 and var written)
                    return made.Ways[s] = (points, FarOf(points, outline, outline / written));
            }
            else if (f.Kind == FigureKind.Formula)
                for (double x = 0; x <= 1; x += 0.02) points.Add(place.Transform(new Point(box.X + box.Width * x, box.Height * 0.2 * Math.Sin(x * box.Width / 11))));
            else Letters();
        }
        if (points.Count == 0) points.Add(new Point(n.X, n.Y));
        return made.Ways[s] = (points, FarOf(points, double.PositiveInfinity, 1));
    }

    private static double Length(List<Point> points) => Enumerable.Range(1, Math.Max(0, points.Count - 1)).Sum(i => (points[i] - points[i - 1]).Length);

    /// <summary>How far each point is from the first; beyond "after" the way counts so many times as much.</summary>
    private static List<double> FarOf(List<Point> points, double after, double times)
    {
        var far = new List<double> { 0 };
        double real = 0;
        for (int i = 1; i < points.Count; i++)
        {
            double one = (points[i] - points[i - 1]).Length;
            real += one;
            far.Add(far[^1] + (real > after ? one * times : one));
        }
        return far;
    }

    // ------------------------------------------------------------------ dust

    /// <summary>
    /// Dust that falls from a stick of chalk: specks that come off where its point was a moment ago, sink faster and faster and
    /// fade. <paramref name="tip"/> says where the point is at any moment (null: it does not write), so every frame can be
    /// worked out by itself.
    /// </summary>
    private void DrawFallingDust(DrawingContext dc, Func<double, Point?> tip, double now, Color colour, double em, int seed)
    {
        const double each = 0.03, longest = 1.15;
        var brush = Frozen(new SolidColorBrush(colour));
        for (int k = (int)Math.Ceiling((now - longest) / each); k * each <= now; k++)
        {
            if (k < 0) continue;
            double born = k * each, age = now - born;
            if (tip(born) is not { } from) continue;
            // More of it where the stick has just touched the board.
            int many = tip(born - 0.06) is null ? 4 : 1;
            for (int i = 0; i < many; i++)
            {
                int own = k * 5 + i;
                double life = 0.55 + 0.6 * ByHand.Noise(seed, own);
                if (age > life) continue;
                double u = age / life, side = (ByHand.Noise(seed + 1, own) - 0.5) * em * (0.35 + 0.5 * u), size = em * (0.018 + 0.03 * ByHand.Noise(seed + 2, own));
                dc.PushOpacity(0.62 * (1 - u * u));
                dc.DrawEllipse(brush, null, new Point(from.X + side, from.Y + em * (0.05 + 0.5 * age + 1.9 * age * age)), size, size);
                dc.Pop();
            }
        }
    }
}
