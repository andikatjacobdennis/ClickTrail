using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>
/// Maths scenes: formulae drawn as sharp shapes, one line of working under another with their equals signs lined up,
/// each line coming in with its sentence: faded in, typed symbol by symbol, or written by hand with a pen, chalk, a
/// brush or a crayon, on the stage or on a board. What changed from the line before is marked; a named part keeps one
/// colour and its own underline on every line, moves from its place on one line to its place on the next, and can be
/// shown, lit or circled as the words reach it.
/// </summary>
public sealed partial class CompositionRenderer
{
    private readonly Dictionary<int, MathScene> _mathScenes = new();
    private readonly Dictionary<(string, Color, double), Brush> _textures = new();

    private sealed record MathScene(IReadOnlyList<MathPicture> Lines, double Em, IReadOnlyList<IReadOnlyList<Rect>> Changed,
        IReadOnlyDictionary<string, int> Order);

    // Colours for named parts, told apart by their underline too (solid, dashed, dotted, double) for viewers who see
    // colours differently.
    private static readonly Color[] PartColours =
    {
        Color.FromRgb(0x60, 0xA5, 0xFA), Color.FromRgb(0xFB, 0x92, 0x3C), Color.FromRgb(0x4A, 0xDE, 0x80),
        Color.FromRgb(0xF4, 0x72, 0xB6), Color.FromRgb(0xC0, 0x84, 0xFC), Color.FromRgb(0x2D, 0xD4, 0xBF),
    };

    private static readonly Color ChalkboardSurface = Color.FromRgb(0x29, 0x42, 0x37);
    private static readonly Color WhiteboardSurface = Color.FromRgb(0xF6, 0xF8, 0xFA);

    private MathScene MathFor(int index, Scene s)
    {
        if (_mathScenes.TryGetValue(index, out var known)) return known;
        double em = 64 * U * Math.Clamp(s.Scale ?? 1, 0.5, 2);
        var lines = (s.Math ?? new List<MathLine>()).Select(l => MathLayout.Build(NumbersWritten.In(MathNotation.Parse(l.Tex), Numbers), em)).ToList();
        var changed = new List<IReadOnlyList<Rect>> { Array.Empty<Rect>() };
        for (int k = 1; k < lines.Count; k++) changed.Add(ChangedRuns(lines[k - 1], lines[k]));
        var order = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var line in lines)
            foreach (var name in line.Ink.SelectMany(i => i.Names))
                if (!order.ContainsKey(name)) order[name] = order.Count;
        return _mathScenes[index] = new MathScene(lines, em, changed, order);
    }

    /// <summary>
    /// The terms of <paramref name="now"/> that are not in the line before (by the longest run of terms the two share),
    /// joined into runs: what this step of the working changed.
    /// </summary>
    internal static IReadOnlyList<Rect> ChangedRuns(MathPicture before, MathPicture now)
    {
        var a = before.Items.Select(i => i.Key).ToList();
        var b = now.Items.Select(i => i.Key).ToList();
        var same = new int[a.Count + 1, b.Count + 1];
        for (int i = a.Count - 1; i >= 0; i--)
            for (int j = b.Count - 1; j >= 0; j--)
                same[i, j] = a[i] == b[j] ? same[i + 1, j + 1] + 1 : Math.Max(same[i + 1, j], same[i, j + 1]);
        var kept = new bool[b.Count];
        for (int i = 0, j = 0; i < a.Count && j < b.Count;)
        {
            if (a[i] == b[j]) { kept[j] = true; i++; j++; }
            else if (same[i + 1, j] >= same[i, j + 1]) i++;
            else j++;
        }
        // Only a step of working is marked: a line that keeps most of the one before (lines that share little, as in a
        // list of formulae, are not steps of one another).
        int terms = b.Count(k => !string.IsNullOrWhiteSpace(k)), shared = Enumerable.Range(0, b.Count).Count(j => kept[j] && !string.IsNullOrWhiteSpace(b[j]));
        if (shared < 2 || shared * 2 < terms) return Array.Empty<Rect>();
        var runs = new List<Rect>();
        Rect? run = null;
        for (int j = 0; j < b.Count; j++)
        {
            bool blank = string.IsNullOrWhiteSpace(b[j]);
            if (!kept[j] && !blank) run = run is { } r ? Rect.Union(r, now.Items[j].Box) : now.Items[j].Box;
            else if (!blank && run is { } done) { runs.Add(done); run = null; }
        }
        if (run is { } last) runs.Add(last);
        return runs;
    }

    /// <summary>
    /// A colour of <paramref name="c"/> that reads on the background (or on <paramref name="on"/>): moved toward the
    /// text colour until it does.
    /// </summary>
    private Color Readable(Color c, double need = 3, Color? on = null, Color? text = null)
    {
        var back = on ?? ColourOf(C.Canvas.Background, Colors.Black);
        var other = on ?? (C.Canvas.Background2 is { Length: > 0 } second ? ColourOf(second, back) : back);
        var toward = text ?? ((SolidColorBrush)CardText).Color;
        var start = c;
        double Worst(Color x) => Math.Min(LookCheck.Contrast(x, back), LookCheck.Contrast(x, other));
        for (double k = 0.1; Worst(c) < need && k <= 1.001; k += 0.1)
            c = Color.FromRgb((byte)(start.R + (toward.R - start.R) * k), (byte)(start.G + (toward.G - start.G) * k), (byte)(start.B + (toward.B - start.B) * k));
        return c;
    }

    /// <summary>A chalkboard (slate green in a wooden frame) or a whiteboard (in a metal frame) behind the working.</summary>
    private void DrawBoard(DrawingContext dc, string board)
    {
        var r = new Rect(_width * 0.035, _height * 0.045, _width * 0.93, _height * 0.91);
        double frame = 16 * U;
        var outer = r;
        outer.Inflate(frame, frame);
        bool chalk = board == "chalkboard";
        var wood = new LinearGradientBrush(chalk ? Color.FromRgb(0x8B, 0x5A, 0x2B) : Color.FromRgb(0xC4, 0xCB, 0xD3),
            chalk ? Color.FromRgb(0x6B, 0x41, 0x1E) : Color.FromRgb(0x94, 0x9C, 0xA6), 90);
        wood.Freeze();
        dc.DrawRoundedRectangle(wood, null, outer, 10 * U, 10 * U);
        var surface = chalk ? ChalkboardSurface : WhiteboardSurface;
        var face = new LinearGradientBrush(Lighter(surface, chalk ? 0.06 : 0.02), Darker(surface, chalk ? 0.12 : 0.04), 75);
        face.Freeze();
        dc.DrawRectangle(face, null, r);
        // Old writing wiped away: faint smudges where earlier lessons were.
        var rnd = new Random(7);
        for (int i = 0; i < 7; i++)
        {
            var centre = new Point(r.X + r.Width * (0.1 + 0.8 * rnd.NextDouble()), r.Y + r.Height * (0.15 + 0.7 * rnd.NextDouble()));
            double rx = r.Width * (0.08 + 0.12 * rnd.NextDouble()), ry = r.Height * (0.05 + 0.08 * rnd.NextDouble());
            var smudge = new RadialGradientBrush(chalk ? Color.FromArgb(0x16, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x0C, 0x40, 0x50, 0x60), Color.FromArgb(0, 0, 0, 0));
            smudge.Freeze();
            dc.DrawEllipse(smudge, null, centre, rx, ry);
        }
        // The ledge along the bottom.
        var ledge = new Rect(r.X + r.Width * 0.1, r.Bottom + frame * 0.15, r.Width * 0.8, frame * 0.7);
        dc.DrawRoundedRectangle(Frozen(new SolidColorBrush(Darker(chalk ? Color.FromRgb(0x8B, 0x5A, 0x2B) : Color.FromRgb(0xC4, 0xCB, 0xD3), 0.25))), null, ledge, 3 * U, 3 * U);
    }

    private static Color Lighter(Color c, double k) => Color.FromRgb((byte)(c.R + (255 - c.R) * k), (byte)(c.G + (255 - c.G) * k), (byte)(c.B + (255 - c.B) * k));
    private static Color Darker(Color c, double k) => Color.FromRgb((byte)(c.R * (1 - k)), (byte)(c.G * (1 - k)), (byte)(c.B * (1 - k)));

    /// <summary>
    /// A tiled grain in <paramref name="colour"/>: chalk is dusty with gaps where the board shows through; crayon is
    /// waxy, in streaks, with the paper showing in fine lines. The same every frame, so it never shimmers.
    /// </summary>
    private Brush Texture(string look, Color colour, double tile)
    {
        var key = (look, colour, Math.Round(tile, 1));
        if (_textures.TryGetValue(key, out var known)) return known;
        const int size = 128;
        var pixels = new byte[size * size * 4];
        var rnd = new Random(look switch { "chalk" => 11, "brush" => 31, _ => 23 });
        // A brush: long bristle lines along the stroke, most full of ink, a few dry.
        var rows = new double[size];
        for (int y = 0; y < size; y++) rows[y] = rnd.NextDouble();
        // Grain made at half size and doubled, so the specks are a few pixels across.
        var grain = new double[size / 2, size / 2];
        for (int y = 0; y < size / 2; y++) for (int x = 0; x < size / 2; x++) grain[x, y] = rnd.NextDouble();
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                double n = grain[x / 2, y / 2], fine = rnd.NextDouble();
                double alpha;
                if (look == "chalk") alpha = n < 0.2 ? 0.12 + 0.2 * fine : 0.62 + 0.38 * (0.5 * n + 0.5 * fine);
                else if (look == "brush")
                {
                    double row = rows[y], along = 0.5 + 0.5 * Math.Sin(x * 0.05 + row * 6.28);
                    alpha = row < 0.12 ? 0.35 + 0.35 * along : 0.82 + 0.18 * (0.6 * row + 0.4 * fine);
                }
                else
                {
                    // Streaks across at a slant, as a crayon leaves them.
                    double streak = 0.5 + 0.5 * Math.Sin((x * 0.9 + y * 0.4) * 0.55 + 3 * grain[(x * 7 / 2) % (size / 2), y / 2]);
                    alpha = n < 0.06 + 0.1 * (1 - streak) ? 0.25 : 0.72 + 0.28 * streak * fine;
                }
                int i = (y * size + x) * 4;
                pixels[i] = colour.B;
                pixels[i + 1] = colour.G;
                pixels[i + 2] = colour.R;
                pixels[i + 3] = (byte)Math.Clamp(alpha * 255, 0, 255);
            }
        var bitmap = BitmapSource.Create(size, size, 96, 96, PixelFormats.Bgra32, null, pixels, size * 4);
        bitmap.Freeze();
        var brush = new ImageBrush(bitmap)
        {
            TileMode = TileMode.Tile, Stretch = Stretch.Fill, ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(0, 0, tile, tile),
        };
        brush.Freeze();
        return _textures[key] = brush;
    }

    /// <summary>A stroke drawn with a brush: thin where the brush touches down and lifts off, full in the middle.</summary>
    private static Geometry Tapered(Geometry stroke, double thickness)
    {
        var flat = stroke.GetFlattenedPathGeometry(0.25, ToleranceType.Absolute);
        var result = new StreamGeometry();
        using (var g = result.Open())
            foreach (var figure in flat.Figures)
            {
                var points = new List<Point> { figure.StartPoint };
                foreach (var seg in figure.Segments)
                    switch (seg)
                    {
                        case PolyLineSegment p: points.AddRange(p.Points); break;
                        case LineSegment l: points.Add(l.Point); break;
                    }
                if (points.Count < 2) continue;
                var lengths = new double[points.Count];
                for (int i = 1; i < points.Count; i++) lengths[i] = lengths[i - 1] + (points[i] - points[i - 1]).Length;
                double total = Math.Max(1e-6, lengths[^1]);
                var left = new List<Point>();
                var right = new List<Point>();
                for (int i = 0; i < points.Count; i++)
                {
                    var along = points[Math.Min(i + 1, points.Count - 1)] - points[Math.Max(i - 1, 0)];
                    if (along.Length < 1e-9) along = new Vector(1, 0);
                    along.Normalize();
                    var normal = new Vector(-along.Y, along.X);
                    double t = lengths[i] / total;
                    double half = thickness * (0.25 + 0.95 * Math.Sin(Math.PI * Math.Clamp(t, 0, 1))) / 2;
                    left.Add(points[i] + normal * half);
                    right.Add(points[i] - normal * half);
                }
                right.Reverse();
                g.BeginFigure(left[0], true, true);
                g.PolyLineTo(left.Skip(1).Concat(right).ToList(), true, true);
            }
        result.Freeze();
        return result;
    }

    /// <summary>
    /// The tool in the hand that writes the working, its point at <paramref name="at"/>, leaning up and right: a
    /// marker, a chalk stick, a wax crayon in a paper wrapper, or a brush.
    /// </summary>
    private void DrawWritingTool(DrawingContext dc, string how, Point at, double em, Color ink, double opacity)
    {
        dc.PushOpacity(opacity);
        dc.PushTransform(new TranslateTransform(at.X, at.Y));
        dc.PushTransform(new RotateTransform(-55));
        Brush Solid(Color c) => Frozen(new SolidColorBrush(c));
        var outline = new Pen(Solid(Color.FromArgb(0x60, 0, 0, 0)), Math.Max(1, 0.02 * em));
        outline.Freeze();
        // A soft shadow under the tool, so it reads as held above the surface.
        dc.PushTransform(new TranslateTransform(0.12 * em, 0.18 * em));
        dc.DrawRoundedRectangle(Solid(Color.FromArgb(0x30, 0, 0, 0)), null, new Rect(0.2 * em, -0.17 * em, (how == "chalk" ? 1.1 : 2.4) * em, 0.34 * em), 0.15 * em, 0.15 * em);
        dc.Pop();
        switch (how)
        {
            case "chalk":
            {
                var stick = Color.FromRgb(0xF2, 0xEF, 0xE4);
                var tipShape = Geometry.Parse("M 0,0 L 0.25,-0.15 L 0.25,0.15 Z");
                dc.PushTransform(new ScaleTransform(em, em));
                dc.DrawGeometry(Solid(stick), null, tipShape);
                dc.Pop();
                dc.DrawRoundedRectangle(Solid(stick), outline, new Rect(0.22 * em, -0.15 * em, 0.95 * em, 0.3 * em), 0.06 * em, 0.06 * em);
                dc.DrawRectangle(Texture("chalk", Color.FromRgb(0xC8, 0xC2, 0xB0), 0.8 * em), null, new Rect(0.22 * em, -0.15 * em, 0.95 * em, 0.3 * em));
                break;
            }
            case "crayon":
            {
                var wax = ink;
                var tipShape = Geometry.Parse("M 0,0 L 0.35,-0.16 L 0.35,0.16 Z");
                dc.PushTransform(new ScaleTransform(em, em));
                dc.DrawGeometry(Solid(wax), null, tipShape);
                dc.Pop();
                dc.DrawRectangle(Solid(wax), null, new Rect(0.33 * em, -0.16 * em, 0.3 * em, 0.32 * em));
                var wrapper = Color.FromRgb(0xE9, 0xD8, 0xA6);
                dc.DrawRoundedRectangle(Solid(wrapper), outline, new Rect(0.62 * em, -0.17 * em, 1.7 * em, 0.34 * em), 0.04 * em, 0.04 * em);
                dc.DrawRectangle(Solid(wax), null, new Rect(0.8 * em, -0.17 * em, 0.08 * em, 0.34 * em));
                dc.DrawRectangle(Solid(wax), null, new Rect(2.1 * em, -0.17 * em, 0.08 * em, 0.34 * em));
                break;
            }
            case "brush":
            {
                var tuft = Geometry.Parse("M 0,0 C 0.25,-0.05 0.45,-0.13 0.6,-0.11 L 0.6,0.11 C 0.45,0.13 0.25,0.05 0,0 Z");
                dc.PushTransform(new ScaleTransform(em, em));
                dc.DrawGeometry(Solid(ink), null, tuft);
                dc.Pop();
                dc.DrawRectangle(Solid(Color.FromRgb(0xB8, 0xBE, 0xC6)), outline, new Rect(0.58 * em, -0.12 * em, 0.4 * em, 0.24 * em));
                dc.DrawRoundedRectangle(Solid(Color.FromRgb(0x9A, 0x5B, 0x2E)), outline, new Rect(0.96 * em, -0.08 * em, 2.0 * em, 0.16 * em), 0.08 * em, 0.08 * em);
                break;
            }
            default:
            {
                // A marker: a felt tip in the ink colour, a grey body and a cap end in the accent colour.
                var tipShape = Geometry.Parse("M 0,0 L 0.3,-0.09 L 0.3,0.09 Z");
                dc.PushTransform(new ScaleTransform(em, em));
                dc.DrawGeometry(Solid(ink), null, tipShape);
                dc.Pop();
                dc.DrawRectangle(Solid(Color.FromRgb(0xD1, 0xD5, 0xDB)), outline, new Rect(0.28 * em, -0.13 * em, 0.25 * em, 0.26 * em));
                dc.DrawRoundedRectangle(Solid(Color.FromRgb(0x47, 0x55, 0x69)), outline, new Rect(0.52 * em, -0.17 * em, 1.7 * em, 0.34 * em), 0.07 * em, 0.07 * em);
                dc.DrawRoundedRectangle(Solid(Readable(Accent)), null, new Rect(2.0 * em, -0.17 * em, 0.3 * em, 0.34 * em), 0.07 * em, 0.07 * em);
                break;
            }
        }
        dc.Pop();
        dc.Pop();
        dc.Pop();
    }

    /// <param name="kept">The working of an earlier scene that is still on the board: only its lines, as they were when it ended.</param>
    private void DrawMath(DrawingContext dc, int index, Scene s, double local, bool kept = false)
    {
        var area = LessonArea(index);
        string? board = s.Board;
        string? how = s.Write;
        bool hand = how is "pen" or "chalk" or "brush" or "crayon";
        string look = how is "chalk" or "brush" or "crayon" ? how : "plain";
        Color? surface = board switch { "chalkboard" => ChalkboardSurface, "whiteboard" => WhiteboardSurface, _ => null };
        var ink = board switch
        {
            "chalkboard" => Color.FromRgb(0xF4, 0xF1, 0xE6),
            "whiteboard" => Color.FromRgb(0x1E, 0x29, 0x3B),
            _ => ((SolidColorBrush)CardText).Color,
        };
        if (board is not null && !kept) DrawBoard(dc, board);
        double under = MathTitle(kept ? null : dc, index, s, ink);
        if (area.Top < under) area = new Rect(area.X, under, area.Width, Math.Max(10, area.Bottom - under));
        // A board that several scenes fill: every line has its place on it from the start.
        var shared = BoardFor(index);
        var m = MathFor(index, s);
        if (m.Lines.Count == 0) return;
        var lesson = _timeline.Lesson(index);
        var times = lesson?.Steps ?? Enumerable.Repeat(0.0, m.Lines.Count).ToList();
        var writing = lesson?.Writing ?? Array.Empty<(double Start, double Length)>();
        var noted = lesson?.NoteWriting ?? new Dictionary<int, (double Start, double Length)>();
        var parts = (lesson?.Parts ?? Array.Empty<PartTimes>()).ToDictionary(p => p.Name, StringComparer.Ordinal);
        double em = m.Em;

        // Equals signs in one column; lines with none are centred in the block.
        var related = m.Lines.Where(l => l.RelationX is not null).ToList();
        double align = related.Select(l => l.RelationX!.Value).DefaultIfEmpty(0).Max();
        double rightOf = related.Select(l => l.Width - l.RelationX!.Value).DefaultIfEmpty(0).Max();
        double block = Math.Max(align + rightOf, m.Lines.Where(l => l.RelationX is null).Select(l => l.Width).DefaultIfEmpty(0).Max());
        var (numbers, notes) = MathSides(index, s, m, ink, shared is not null ? em * 6 : Math.Max(em * 4, area.Width * 0.3 / Math.Max(0.3, Math.Min(1, area.Width / Math.Max(1, block)))));
        double numberWidth = numbers is null ? 0 : numbers.Max(n => n.Width) + 0.6 * em;
        double noteWidth = notes.Any(n => n is not null) ? notes.Where(n => n is not null).Max(n => n!.Width) + 1.0 * em : 0;
        double gap = 0.6 * em;
        double width = numberWidth + block + noteWidth;
        // After the duster wipes the whole board, the working starts again from the top: each wipe begins a page.
        var wipes = lesson?.Wipes ?? Array.Empty<(double At, int[]? Lines)>();
        var page = new int[m.Lines.Count];
        for (int k = 0; k < m.Lines.Count; k++) page[k] = wipes.Count(w => w.Lines is null && w.At <= times[k]);
        var xs = new double[m.Lines.Count];
        var bases = new double[m.Lines.Count];
        double height = 0;
        {
            double y = 0;
            for (int k = 0; k < m.Lines.Count; k++)
            {
                if (k > 0 && page[k] != page[k - 1]) y = 0;
                var l = m.Lines[k];
                xs[k] = numberWidth + (l.RelationX is { } r ? align - r : (block - l.Width) / 2);
                bases[k] = y + l.Ascent;
                y += l.Ascent + l.Descent;
                height = Math.Max(height, y);
                y += gap;
            }
        }
        double scale = Math.Min(1, Math.Min(area.Width * 0.94 / Math.Max(1, width), area.Height * 0.92 / Math.Max(1, height)));
        double x0 = area.X + (area.Width - width * scale) / 2, y0 = area.Y + (area.Height - height * scale) / 2;
        var numberAt = Enumerable.Repeat(numberWidth - 0.5 * em, m.Lines.Count).ToArray();
        var noteAt = Enumerable.Repeat(numberWidth + block + 1.0 * em, m.Lines.Count).ToArray();
        var spans = Enumerable.Repeat((From: 0.0, Wide: width), m.Lines.Count).ToArray();
        if (shared is not null)
        {
            (scale, x0, y0) = (shared.Scale, shared.Area.X, shared.Area.Y);
            for (int k = 0; k < m.Lines.Count; k++)
            {
                var spot = shared.Spots[(index, k)];
                (xs[k], bases[k], numberAt[k], noteAt[k], spans[k]) = (spot.X, spot.Base, spot.NumberAt, spot.NoteAt, (spot.From, spot.Wide));
            }
        }
        _mathSizes[index] = em * scale;
        _linesAt[(index, kept)] = m.Lines.Select((l, k) => new Rect(x0 + xs[k] * scale, y0 + (bases[k] - l.Ascent) * scale, l.Width * scale, (l.Ascent + l.Descent) * scale)).ToList();
        dc.PushTransform(new MatrixTransform(scale, 0, 0, scale, x0, y0));
        if (shared is not null && !kept) Stays();

        Color Fit(Color c) => Readable(c, 3, surface, ink);
        var accent = Fit(Accent);
        var crossed = Fit(Removed);
        var partColours = PartColours.Select(Fit).ToArray();
        double Shown(string name) => parts.TryGetValue(name, out var p) && p.Show is { } at ? Math.Clamp((local - at) / 0.35, 0, 1) : 1;
        Color Of(MathInk i) => i.Cancel ? crossed : i.Colour is { } own ? Fit(own) : i.Names.Length > 0 ? partColours[m.Order[i.Names[^1]] % partColours.Length] : ink;
        var brushes = new Dictionary<Color, Brush>();
        Brush BrushOf(Color c) => brushes.TryGetValue(c, out var b) ? b : brushes[c] = Frozen(new SolidColorBrush(c));
        double tile = 1.6 * em;

        // One mark of a formula, faded by opacity and, while it is being written, shown up to "drawn" (0 to 1) as the
        // hand moves across it (down it, for a tall mark).
        void Mark(MathInk mark, double opacity, double drawn = 1)
        {
            if (opacity <= 0.003 || drawn <= 0) return;
            var colour = Of(mark);
            bool clipped = drawn < 0.999;
            // Only a mark being written needs its bounds (to show it up to the hand).
            var bounds = !clipped ? Rect.Empty : mark.Stroke ? mark.Shape.GetRenderBounds(new Pen(Brushes.Black, mark.Thickness)) : mark.Shape.Bounds;
            if (clipped && bounds.IsEmpty) return;
            if (opacity < 0.997) dc.PushOpacity(opacity);
            if (clipped)
            {
                var room = bounds;
                room.Inflate(0.15 * em, 0.15 * em);
                bool down = bounds.Height > bounds.Width * 1.5;
                dc.PushClip(new RectangleGeometry(down
                    ? new Rect(room.X, room.Y, room.Width, room.Height * drawn)
                    : new Rect(room.X, room.Y, room.Width * drawn, room.Height)));
            }
            switch (look)
            {
                case "chalk" or "crayon":
                {
                    var grain = Texture(look, colour, tile);
                    double edge = look == "chalk" ? 0.05 * em : 0.025 * em;
                    if (mark.Stroke)
                    {
                        dc.PushOpacity(look == "chalk" ? 0.3 : 0.45);
                        dc.DrawGeometry(null, new Pen(grain, mark.Thickness * 1.3 + edge) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, mark.Shape);
                        dc.Pop();
                        dc.DrawGeometry(null, new Pen(grain, mark.Thickness * 1.15) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, mark.Shape);
                    }
                    else
                    {
                        // Dusty edges: a soft, grainy rim round each letter.
                        dc.PushOpacity(look == "chalk" ? 0.35 : 0.5);
                        dc.DrawGeometry(null, new Pen(grain, edge) { LineJoin = PenLineJoin.Round }, mark.Shape);
                        dc.Pop();
                        dc.DrawGeometry(grain, null, mark.Shape);
                    }
                    break;
                }
                case "brush":
                {
                    var paint = BrushOf(colour);
                    var bristles = Texture("brush", colour, tile);
                    // Ink that has soaked a little into the paper around the stroke.
                    dc.PushOpacity(0.22);
                    dc.PushTransform(new TranslateTransform(0.012 * em, 0.016 * em));
                    if (mark.Stroke) dc.DrawGeometry(paint, null, Tapered(mark.Shape, mark.Thickness * 1.6));
                    else dc.DrawGeometry(paint, null, mark.Shape);
                    dc.Pop();
                    dc.Pop();
                    if (mark.Stroke) dc.DrawGeometry(bristles, null, Tapered(mark.Shape, mark.Thickness * 1.5));
                    else
                    {
                        // Bristle lines inside, and ink pooled darker along the edge.
                        dc.DrawGeometry(bristles, null, mark.Shape);
                        dc.PushOpacity(0.75);
                        dc.DrawGeometry(null, new Pen(paint, 0.028 * em) { LineJoin = PenLineJoin.Round }, mark.Shape);
                        dc.Pop();
                    }
                    break;
                }
                default:
                    if (mark.Stroke)
                        dc.DrawGeometry(null, new Pen(BrushOf(colour), mark.Thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, mark.Shape);
                    else dc.DrawGeometry(BrushOf(colour), null, mark.Shape);
                    break;
            }
            if (clipped) dc.Pop();
            if (opacity < 0.997) dc.Pop();
        }

        for (int k = 0; k < m.Lines.Count; k++)
        {
            var line = m.Lines[k];
            bool written = how is not null && k < writing.Count;
            double appear = written ? (local >= times[k] ? 1 : 0) : VideoPlan.Ease(Math.Clamp((local - times[k]) / 0.45, 0, 1));
            if (appear <= 0) continue;
            // Wiped by the duster: gone but for a faint smudge, or going now where it has passed.
            var (erased, wiping) = Erasure(k);
            if (erased)
            {
                Smudge(k);
                continue;
            }
            if (wiping is not null) dc.PushClip(wiping);
            double rise = written ? 0 : (1 - appear) * 0.25 * em;
            dc.PushTransform(new TranslateTransform(xs[k], bases[k] + rise));

            // What this step changed: lit for a moment as the line comes in (once written, when it is written).
            double changedFrom = written ? writing[k].Start + writing[k].Length - 0.3 : times[k];
            if (k > 0 && m.Changed[k].Count > 0)
            {
                double since = local - changedFrom;
                double lit = Math.Clamp((since - 0.3) / 0.3, 0, 1) * Math.Clamp((2.6 - since) / 0.6, 0, 1);
                if (lit > 0)
                    foreach (var run in m.Changed[k])
                    {
                        var r = run;
                        r.Inflate(0.12 * em, 0.08 * em);
                        dc.DrawRoundedRectangle(BrushOf(Color.FromArgb((byte)(0x40 * lit), accent.R, accent.G, accent.B)), null, r, 0.14 * em, 0.14 * em);
                    }
            }
            // Named parts lit as the words reach them (on the newest line that has them).
            foreach (var (name, box) in line.Parts)
            {
                if (!parts.TryGetValue(name, out var p) || p.Mark is not { } mark || p.Circle || Newest(name) != k) continue;
                double lit = Math.Clamp((local - mark) / 0.25, 0, 1);
                if (p.MarkEnd is { } end && local >= end) lit = Math.Clamp(1 - (local - end) / 0.35, 0, 1);
                if (lit <= 0) continue;
                var r = box;
                r.Inflate(0.14 * em, 0.1 * em);
                var colour = partColours[m.Order[name] % partColours.Length];
                dc.DrawRoundedRectangle(BrushOf(Color.FromArgb((byte)(0x48 * lit), colour.R, colour.G, colour.B)), null, r, 0.16 * em, 0.16 * em);
            }

            // Parts that came from the line before stay hidden here until they have arrived.
            var moving = k > 0 && page[k] == page[k - 1] && !ErasedAt(k - 1, times[k]) ? Moving(k) : null;
            double travel = k > 0 ? VideoPlan.Ease(Math.Clamp((local - times[k]) / 0.8, 0, 1)) : 1;
            int count = line.Ink.Count;
            Rect? typedTo = null;
            Point? tip = null;
            Rect lastMark = Rect.Empty;
            for (int i = 0; i < count; i++)
            {
                var mark = line.Ink[i];
                double opacity = appear;
                foreach (var name in mark.Names) opacity *= Shown(name);
                if (moving is not null && travel < 1 && mark.Names.Any(moving.Contains)) opacity = 0;
                double drawn = 1;
                if (written)
                {
                    // One mark after another across the line's writing time: a typed mark pops in, a written one is drawn.
                    var (start, length) = writing[k];
                    double step = length / Math.Max(1, count), at = start + i * step;
                    if (local < at) continue;
                    if (how == "type")
                    {
                        opacity *= Math.Clamp((local - at) / 0.05, 0, 1);
                        if (local < start + length + 0.4) typedTo = mark.Shape.Bounds;
                    }
                    else
                    {
                        drawn = Math.Clamp((local - at) / (step * 1.5), 0, 1);
                        var b = mark.Shape.Bounds;
                        if (!b.IsEmpty)
                        {
                            lastMark = b;
                            if (drawn < 1)
                                tip = b.Height > b.Width * 1.5 ? new Point(b.X + b.Width / 2, b.Y + b.Height * drawn) : new Point(b.X + b.Width * drawn, b.Y + b.Height * 0.6);
                        }
                    }
                }
                Mark(mark, opacity, drawn);
            }
            // The writing tool at the point being written, lifted away once the line is done.
            if (hand && written && !lastMark.IsEmpty)
            {
                var (start, length) = writing[k];
                double lift = Math.Clamp((start + length + 0.35 - local) / 0.35, 0, 1);
                var at = tip ?? new Point(lastMark.Right, lastMark.Y + lastMark.Height * 0.6);
                if (lift > 0 && local >= start && !(noted.TryGetValue(k, out var then) && local >= then.Start)) DrawWritingTool(dc, how!, at, em, ink, lift);
            }
            // The typing caret just after the last mark typed, while the line is being typed.
            if (typedTo is { } last && !last.IsEmpty)
            {
                double blink = local - writing[k].Start < writing[k].Length ? 1 : (int)((local - writing[k].Start - writing[k].Length) / 0.25) % 2 == 0 ? 1 : 0;
                dc.PushOpacity(blink);
                dc.DrawRectangle(BrushOf(accent), null, new Rect(last.Right + 0.06 * em, -0.78 * em, Math.Max(1.5, 0.05 * em), 0.98 * em));
                dc.Pop();
            }
            // Each named part's own underline, in its colour.
            foreach (var (name, box) in line.Parts)
            {
                double shown = appear * Shown(name) * (moving is not null && travel < 1 && moving.Contains(name) ? 0 : 1);
                if (written && local < writing[k].Start + writing[k].Length) shown = 0;
                if (shown <= 0) continue;
                int order = m.Order[name];
                var colour = partColours[order % partColours.Length];
                double th = Math.Max(1, 0.035 * em), uy = box.Bottom + 0.08 * em;
                var pen = new Pen(BrushOf(colour), th)
                {
                    DashStyle = (order % 4) switch
                    {
                        1 => new DashStyle(new double[] { 3, 2 }, 0),
                        2 => new DashStyle(new double[] { 0.01, 2 }, 0),
                        _ => DashStyles.Solid,
                    },
                    DashCap = PenLineCap.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round,
                };
                dc.PushOpacity(shown * 0.9);
                dc.DrawLine(pen, new Point(box.Left, uy), new Point(box.Right, uy));
                if (order % 4 == 3) dc.DrawLine(pen, new Point(box.Left, uy + 2.5 * th), new Point(box.Right, uy + 2.5 * th));
                dc.Pop();
            }
            // Circled parts: the pen goes round them.
            foreach (var (name, box) in line.Parts)
            {
                if (!parts.TryGetValue(name, out var p) || p.Mark is not { } mark || !p.Circle || Newest(name) != k) continue;
                double drawnRound = Math.Clamp((local - mark) / 0.6, 0, 1);
                double fade = p.MarkEnd is { } end ? Math.Clamp(1 - (local - end) / 0.35, 0, 1) : 1;
                if (drawnRound <= 0 || fade <= 0) continue;
                double rx = box.Width / 2 + 0.28 * em, ry = box.Height / 2 + 0.22 * em, th = Math.Max(1.5, 0.06 * em);
                double round = Math.PI * (3 * (rx + ry) - Math.Sqrt((3 * rx + ry) * (rx + 3 * ry)));
                var pen = new Pen(look is "chalk" or "crayon" ? Texture(look, crossed, tile) : BrushOf(crossed), th * (look == "plain" ? 1 : 1.4))
                    { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, DashCap = PenLineCap.Round };
                if (drawnRound < 1) pen.DashStyle = new DashStyle(new[] { round * drawnRound / pen.Thickness, round / pen.Thickness + 1 }, 0);
                var centre = new Point(box.X + box.Width / 2, box.Y + box.Height / 2);
                dc.PushOpacity(fade);
                dc.PushTransform(new RotateTransform(-4, centre.X, centre.Y));
                dc.DrawEllipse(null, pen, centre, rx, ry);
                dc.Pop();
                dc.Pop();
            }
            if (numbers is not null) DrawSide(dc, numbers[k], numberAt[k] - xs[k] - numbers[k].Width, 0);
            if (notes[k] is { } noteText)
            {
                bool byHand = noted.TryGetValue(k, out var writes);
                double noteIn = !written ? 1 : byHand ? Math.Clamp((local - writes.Start) / writes.Length, 0, 1) : Math.Clamp((local - writing[k].Start - writing[k].Length) / 0.4, 0, 1);
                DrawSide(dc, noteText, noteAt[k] - xs[k], 0, noteIn);
                double held = byHand && local >= writes.Start ? Math.Clamp((writes.Start + writes.Length + 0.35 - local) / 0.35, 0, 1) : 0;
                if (held > 0 && noteText.Hand is not null) DrawWritingTool(dc, how!, SideTip(noteText, noteAt[k] - xs[k], 0, noteIn), em, ink, held);
            }
            dc.Pop();
            if (wiping is not null) dc.Pop();

            // Named parts travelling from the line before to their place on this one.
            if (moving is not null && travel < 1 && local >= times[k])
            {
                var before = m.Lines[k - 1];
                foreach (var name in moving)
                {
                    var from = before.Parts[name];
                    var to = line.Parts[name];
                    double dx = xs[k] + to.X - (xs[k - 1] + from.X), dy = bases[k] + to.Y - (bases[k - 1] + from.Y);
                    dc.PushTransform(new TranslateTransform(xs[k - 1] + dx * travel, bases[k - 1] + dy * travel));
                    foreach (var mark in before.Ink.Where(i => i.Names.Contains(name))) Mark(mark, 1);
                    dc.Pop();
                }
            }
        }
        if (how == "chalk" && !kept) DrawFallingDust(dc, TipOf, local, ink, em, index * 17 + 3);
        // The duster and its dust over the working while it wipes.
        foreach (var w in wipes)
        {
            double since = local - w.At, span = CompositionTimeline.WipeSeconds * 0.9;
            if (since < -0.2 || since > span + 0.5) continue;
            var wa = WipeArea(w);
            if (wa.IsEmpty) continue;
            double size = DusterSize(wa), done = Math.Clamp(since / span, 0, 1);
            var dust = board == "whiteboard" ? Color.FromRgb(0xB8, 0xBE, 0xC6) : Color.FromRgb(0xF4, 0xF1, 0xE6);
            DrawDust(dc, wa, size, w.At, span, local, dust, index * 13 + (int)(w.At * 10));
            int sweeps = Sweeps(wa, size), sweep = (int)Math.Min(sweeps - 1, done * sweeps);
            double lift = Math.Clamp(since < 0 ? 1 + since / 0.2 : 1 - (since - span) / 0.5, 0, 1);
            DrawDuster(dc, DusterAt(wa, size, done), size, board != "whiteboard", sweep % 2 == 0 ? 6 : -6, lift);
        }
        dc.Pop();

        // A wipe covers the lines written before it: those it lists, or all of them.
        bool Covers((double At, int[]? Lines) w, int k) => times[k] < w.At && (w.Lines is null || w.Lines.Contains(k));
        bool ErasedAt(int k, double when) => wipes.Any(w => Covers(w, k) && when >= w.At + CompositionTimeline.WipeSeconds * 0.9);
        double DusterSize(Rect wa) => Math.Min(1.3 * em, Math.Max(0.8 * em, wa.Height / 1.6));
        Rect WipeArea((double At, int[]? Lines) w)
        {
            var r = Rect.Empty;
            for (int k = 0; k < m.Lines.Count; k++)
                if (Covers(w, k) && !ErasedAt(k, w.At))
                    r.Union(new Rect(spans[k].From - 0.3 * em, bases[k] - m.Lines[k].Ascent - 0.25 * em, spans[k].Wide + 0.6 * em, m.Lines[k].Ascent + m.Lines[k].Descent + 0.5 * em));
            // The first time the whole board is wiped, what stayed from the scenes before goes too.
            if (w.Lines is null && shared is not null && !wipes.Any(o => o.Lines is null && o.At < w.At)) r.Union(shared.Kept(index, em));
            return r;
        }

        // The working of the scenes before, quieter than what is written now, until the duster has been over it.
        void Stays()
        {
            double? cleared = wipes.Where(w => w.Lines is null && local >= w.At).Select(w => (double?)w.At).FirstOrDefault();
            bool gone = cleared is { } at && local - at >= CompositionTimeline.WipeSeconds * 0.9, going = cleared is not null && !gone;
            if (going) dc.PushClip(Unwiped((cleared!.Value, null)));
            dc.PushTransform(new MatrixTransform(1 / scale, 0, 0, 1 / scale, -x0 / scale, -y0 / scale));
            foreach (int j in shared!.Scenes.TakeWhile(j => j != index))
            {
                dc.PushOpacity(gone || shared.LastPage[j] != shared.FirstPage[index] ? 0.05 : 0.66);
                DrawMath(dc, j, C.Scenes[j], 1e6, kept: true);
                dc.Pop();
            }
            dc.Pop();
            if (going) dc.Pop();
        }

        // Everything but what the duster has been over so far.
        Geometry Unwiped((double At, int[]? Lines) w)
        {
            var wa = WipeArea(w);
            var keep = Geometry.Combine(new RectangleGeometry(new Rect(-1e5, -1e5, 2e5, 2e5)), Wiped(wa, DusterSize(wa), (local - w.At) / (CompositionTimeline.WipeSeconds * 0.9)), GeometryCombineMode.Exclude, null);
            keep.Freeze();
            return keep;
        }

        // Where the tool's point is at a moment, on the board; null when it does not write.
        Point? TipOf(double t)
        {
            for (int k = Math.Min(writing.Count, m.Lines.Count) - 1; k >= 0; k--)
            {
                var (start, length) = writing[k];
                if (t < start) continue;
                if (noted.TryGetValue(k, out var n) && notes[k] is { Hand: not null } side && t >= n.Start && t < n.Start + n.Length) return SideTip(side, noteAt[k], bases[k], (t - n.Start) / n.Length);
                if (t >= start + length || m.Lines[k].Ink.Count == 0) return null;
                double step = length / m.Lines[k].Ink.Count;
                int i = Math.Clamp((int)((t - start) / step), 0, m.Lines[k].Ink.Count - 1);
                var b = m.Lines[k].Ink[i].Shape.Bounds;
                if (b.IsEmpty) return null;
                double far = Math.Clamp((t - start - i * step) / (step * 1.5), 0, 1);
                return b.Height > b.Width * 1.5 ? new Point(xs[k] + b.X + b.Width / 2, bases[k] + b.Y + b.Height * far) : new Point(xs[k] + b.X + b.Width * far, bases[k] + b.Y + b.Height * 0.6);
            }
            return null;
        }
        (bool Erased, Geometry? Wiping) Erasure(int k)
        {
            foreach (var w in wipes)
            {
                if (!Covers(w, k) || local < w.At) continue;
                double since = local - w.At, span = CompositionTimeline.WipeSeconds * 0.9;
                if (since >= span) return (true, null);
                return (false, Unwiped(w));
            }
            return (false, null);
        }
        // What a duster leaves: the faintest trace of the writing, smeared sideways.
        void Smudge(int k)
        {
            foreach (var dx in new[] { -0.12 * em, 0.1 * em })
            {
                dc.PushTransform(new TranslateTransform(xs[k] + dx, bases[k]));
                foreach (var mark in m.Lines[k].Ink) Mark(mark, 0.07);
                dc.Pop();
            }
        }

        int Newest(string name)
        {
            int newest = -1;
            for (int j = 0; j < m.Lines.Count; j++)
                if (m.Lines[j].Parts.ContainsKey(name) && local >= times[j]) newest = j;
            return newest;
        }

        HashSet<string>? Moving(int k)
        {
            var names = m.Lines[k].Parts.Keys.Where(m.Lines[k - 1].Parts.ContainsKey).ToHashSet(StringComparer.Ordinal);
            return names.Count == 0 ? null : names;
        }
    }
}
