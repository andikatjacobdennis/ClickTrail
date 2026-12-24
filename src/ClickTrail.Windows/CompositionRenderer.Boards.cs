using System.Windows;
using System.Windows.Media;
using ClickTrail.Core.Video;

namespace ClickTrail.Windows;

/// <summary>
/// What stands beside the working of a maths scene (its title, numbers and notes, printed or in the hand that writes), and
/// boards that several scenes fill one after another.
/// </summary>
public sealed partial class CompositionRenderer
{
    // ------------------------------------------------------------------ words beside the working

    /// <summary>Words beside the working: printed, or in handwriting.</summary>
    private sealed record SideWords(double Width, double Height, double Baseline, LaidWords? Hand, FormattedText? Print);

    private static string ToolOf(Scene s) => ByHand.Is(s.Write) ? s.Write! : "pen";

    /// <summary>Where a title begins on a board: under its frame, also on an upright picture.</summary>
    private double UnderFrame => Math.Max(60 * U, _height * 0.045 + 10 * U);

    private SideWords Side(Scene s, string text, double size, Color ink, double room, int lines, int seed)
    {
        if (Boards.InHand(s) && !PrintHands)
        {
            var laid = HandWords(text, size * 1.12, room, lines, ink, ToolOf(s), seed, "left");
            double row = laid.Rows.Count > 0 ? laid.Rows[0].Height : size * 1.6;
            return new(laid.Width, laid.Height, row * 0.72 + (laid.Height - row) / 2, laid, null);   // two lines stand on both sides of the line they belong to
        }
        var t = Text(text, size, Frozen(new SolidColorBrush(Color.FromArgb(0xC0, ink.R, ink.G, ink.B))), Regular, room, lines);
        return new(t.Width, t.Height, t.Baseline + (t.Height > size * 2 ? t.Height / 4 : 0), null, t);
    }

    /// <summary>Draws them with their first line standing at a height, as far as they have come.</summary>
    private static void DrawSide(DrawingContext dc, SideWords w, double left, double baseline, double share = 1)
    {
        if (share <= 0) return;
        dc.PushOpacity(w.Print is null ? 0.85 : Math.Min(1, share));
        if (w.Print is { } t) Put(dc, t, new Point(left, baseline - w.Baseline));
        else
        {
            dc.PushTransform(new TranslateTransform(left, baseline - w.Baseline));
            DrawWordsSoFar(dc, w.Hand!, share);
            dc.Pop();
        }
        dc.Pop();
    }

    /// <summary>Where the tool's point is when a share of the words is written: from letter to letter, up and down.</summary>
    private static Point SideTip(SideWords w, double left, double baseline, double share)
    {
        var tip = WordsTip(w.Hand!, share);
        return new Point(left + tip.X, baseline - w.Baseline + tip.Y);
    }

    /// <summary>The numbers and the notes of a maths scene's lines; on a board that goes on, the numbers go on too.</summary>
    private (List<SideWords>? Numbers, List<SideWords?> Notes) MathSides(int index, Scene s, MathScene m, Color ink, double room)
    {
        int first = s.Numbered ? Boards.Shared(C, index).TakeWhile(i => i != index).Where(i => C.Scenes[i].Numbered).Sum(i => C.Scenes[i].Math?.Count ?? 0) : 0;
        return (s.Numbered ? m.Lines.Select((_, k) => Side(s, $"{first + k + 1}.", 0.5 * m.Em, ink, m.Em * 4, 1, 40 + first + k)).ToList() : null,
            (s.Math ?? new List<MathLine>()).Select((l, k) => l.Note is { Length: > 0 } note ? Side(s, note, 0.42 * m.Em, ink, room, 2, ByHand.Seed(note) + k) : null).ToList());
    }

    private static Color BoardInk(string? board, Brush words) => board switch
    {
        "chalkboard" => ChalkInk, "whiteboard" => Color.FromRgb(0x1E, 0x29, 0x3B), _ => ((SolidColorBrush)words).Color,
    };

    /// <summary>
    /// The title over the working, in its hand; on a board that goes on, the title before it stays when the scene has none.
    /// Returns where the room under it begins (0 without a title). Nothing is drawn without a <paramref name="dc"/>.
    /// </summary>
    private double MathTitle(DrawingContext? dc, int index, Scene s, Color ink)
    {
        string? heading = s.Title is { Length: > 0 } own ? own
            : s.SameBoard ? Boards.Shared(C, index).TakeWhile(i => i != index).Select(i => C.Scenes[i].Title).LastOrDefault(t => t is { Length: > 0 }) : null;
        if (heading is null) return 0;
        double down = s.Board is null ? 40 * U : UnderFrame, high;
        if (Boards.InHand(s) && !PrintHands)
        {
            var t = HandWords(TitleWords(heading), 42 * U, _width * 0.8, 1, ink, ToolOf(s), 5);
            if (dc is not null) DrawAt(dc, t, new Point((_width - t.Width) / 2, down));
            high = t.Height;
        }
        else
        {
            var t = Text(TitleWords(heading), 40 * U, Frozen(new SolidColorBrush(ink)), Bold, _width * 0.8, 1);
            if (dc is not null) Put(dc, t, new Point((_width - t.Width) / 2, down));
            high = t.Height;
        }
        return down + high + 30 * U;
    }

    // ------------------------------------------------------------------ a board that several scenes fill

    /// <summary>Where a line of the working is on the board, and on which filling of it (the duster begins a new one).</summary>
    private readonly record struct BoardSpot(double From, double Wide, double X, double Base, double Top, double Bottom, double NumberAt, double NoteAt, int Page);

    /// <param name="FirstPage">For each scene, the filling its first line is written on.</param>
    /// <param name="LastPage">For each scene, the filling that is there when it ends.</param>
    private sealed record BoardPlan(IReadOnlyList<int> Scenes, double Scale, Rect Area, IReadOnlyDictionary<(int Scene, int Line), BoardSpot> Spots,
        IReadOnlyDictionary<int, int> FirstPage, IReadOnlyDictionary<int, int> LastPage)
    {
        /// <summary>The place of what is on the board when a scene begins.</summary>
        public Rect Kept(int scene, double em)
        {
            var r = Rect.Empty;
            foreach (int j in Scenes.TakeWhile(j => j != scene))
                foreach (var spot in Spots.Where(p => p.Key.Scene == j && p.Value.Page == FirstPage[scene]).Select(p => p.Value))
                    r.Union(new Rect(spot.From - 0.3 * em, spot.Top - 0.25 * em, spot.Wide + 0.6 * em, spot.Bottom - spot.Top + 0.5 * em));
            return r;
        }
    }

    private readonly Dictionary<int, BoardPlan> _boardPlans = new();
    private readonly Dictionary<int, double> _mathSizes = new();
    private readonly Dictionary<(int Scene, bool Kept), List<Rect>> _linesAt = new();

    /// <summary>For the tests: where the lines of a maths scene were last drawn on the frame, by itself or as what stays from an earlier scene.</summary>
    internal IReadOnlyList<Rect> LinesAt(int scene, bool kept) => _linesAt[(scene, kept)];

    /// <summary>How large the letters of a maths scene are drawn, in pixels; null before it is drawn.</summary>
    internal double? FormulaSize(int scene) => _mathSizes.TryGetValue(scene, out double size) ? size : null;

    /// <summary>The places of all the working on a board that more than one scene fills; null when the scene has its own.</summary>
    private BoardPlan? BoardFor(int index)
    {
        var scenes = Boards.Shared(C, index);
        if (scenes.Count < 2) return null;
        if (_boardPlans.TryGetValue(scenes[0], out var known)) return known;

        // The room all of them have: under the tallest title, beside whoever presents one of them.
        var area = LessonArea(scenes[0]);
        foreach (int i in scenes) area.Intersect(LessonArea(i));
        double top = Math.Max(area.Top, scenes.Max(i => MathTitle(null, i, C.Scenes[i], BoardInk(C.Scenes[i].Board, CardText))));
        area = new Rect(area.X, top, Math.Max(10, area.Width), Math.Max(10, area.Bottom - top));

        var all = new List<(int Scene, int Line, MathPicture Picture, double Em, double Number, double Note, int Page)>();
        var first = new Dictionary<int, int>();
        var last = new Dictionary<int, int>();
        int page = 0;
        foreach (int i in scenes)
        {
            var s = C.Scenes[i];
            var m = MathFor(i, s);
            var lesson = _timeline.Lesson(i);
            var whole = (lesson?.Wipes ?? Array.Empty<(double At, int[]? Lines)>()).Where(w => w.Lines is null).Select(w => w.At).ToList();
            var (numbers, notes) = MathSides(i, s, m, BoardInk(s.Board, CardText), m.Em * 6);
            double number = numbers is null ? 0 : numbers.Max(n => n.Width) + 0.6 * m.Em;
            first[i] = page;
            for (int k = 0; k < m.Lines.Count; k++)
            {
                double at = lesson is not null && k < lesson.Steps.Count ? lesson.Steps[k] : 0;
                all.Add((i, k, m.Lines[k], m.Em, number, k < notes.Count && notes[k] is { } note ? note.Width + m.Em : 0, page + whole.Count(w => w <= at)));
            }
            last[i] = page += whole.Count;
        }

        // The columns that let the writing be largest; every filling of the board in one size.
        var cuts = new Dictionary<int, (List<(int From, int To)> Columns, List<double> Widths, double Wide, double Tall)>();
        double scale = 1;
        foreach (var filling in all.GroupBy(e => e.Page))
        {
            var list = filling.ToList();
            var high = list.Select(e => e.Picture.Ascent + e.Picture.Descent).ToList();
            var gaps = list.Select((e, i) => i > 0 && list[i - 1].Scene == e.Scene ? 0.6 * e.Em : 1.05 * e.Em).ToList();
            var begins = list.Select((e, i) => i == 0 || list[i - 1].Scene != e.Scene).ToList();
            double best = -1;
            for (int columns = 1; columns <= Math.Min(4, list.Count); columns++)
            {
                var cut = InColumns(high, gaps, begins, columns);
                var widths = cut.Select(c => list.GetRange(c.From, c.To - c.From).GroupBy(e => e.Scene).Max(g => Segment(g.ToList()).Wide)).ToList();
                double wide = widths.Sum() + (cut.Count - 1) * 1.3 * list[0].Em, tall = cut.Max(c => Tall(high, gaps, c.From, c.To));
                double fit = Math.Min(1, Math.Min(area.Width * 0.95 / Math.Max(1, wide), area.Height * 0.94 / Math.Max(1, tall)));
                if (fit <= best + 0.02) continue;
                best = fit;
                cuts[filling.Key] = (cut, widths, wide, tall);
            }
            scale = Math.Min(scale, best);
        }

        var spots = new Dictionary<(int, int), BoardSpot>();
        foreach (var filling in all.GroupBy(e => e.Page))
        {
            var list = filling.ToList();
            var (columns, widths, wide, tall) = cuts[filling.Key];
            double left = Math.Max(0, (area.Width / scale - wide) / 2), from = Math.Min(0.6 * list[0].Em, Math.Max(0, (area.Height / scale - tall) / 2));
            for (int c = 0; c < columns.Count; c++)
            {
                double y = from;
                foreach (var part in list.GetRange(columns[c].From, columns[c].To - columns[c].From).GroupBy(e => e.Scene))
                {
                    var lines = part.ToList();
                    var (number, align, block, all1) = Segment(lines);
                    if (y > from) y += 1.05 * lines[0].Em;
                    for (int i = 0; i < lines.Count; i++)
                    {
                        var e = lines[i];
                        if (i > 0) y += 0.6 * e.Em;
                        double x = left + number + (e.Picture.RelationX is { } r ? align - r : (block - e.Picture.Width) / 2), high = e.Picture.Ascent + e.Picture.Descent;
                        spots[(e.Scene, e.Line)] = new BoardSpot(left, all1, x, y + e.Picture.Ascent, y, y + high, left + number - 0.5 * e.Em, left + number + block + e.Em, e.Page);
                        y += high;
                    }
                }
                left += widths[c] + 1.3 * list[0].Em;
            }
        }
        return _boardPlans[scenes[0]] = new BoardPlan(scenes, scale, area, spots, first, last);

        static (double Number, double Align, double Block, double Wide) Segment(IReadOnlyList<(int Scene, int Line, MathPicture Picture, double Em, double Number, double Note, int Page)> lines)
        {
            var related = lines.Where(l => l.Picture.RelationX is not null).Select(l => l.Picture).ToList();
            double align = related.Select(l => l.RelationX!.Value).DefaultIfEmpty(0).Max(), after = related.Select(l => l.Width - l.RelationX!.Value).DefaultIfEmpty(0).Max();
            double block = Math.Max(align + after, lines.Where(l => l.Picture.RelationX is null).Select(l => l.Picture.Width).DefaultIfEmpty(0).Max()), number = lines.Max(l => l.Number);
            return (number, align, block, number + block + lines.Max(l => l.Note));
        }
    }

    private static double Tall(IReadOnlyList<double> high, IReadOnlyList<double> gaps, int from, int to)
    {
        double sum = high[from];
        for (int k = from + 1; k < to; k++) sum += gaps[k] + high[k];
        return sum;
    }

    /// <summary>
    /// Lines of working in so many columns, no column higher than it has to be, each filled before the next is begun; what
    /// belongs to one scene begins a new column rather than being cut, where there is one.
    /// </summary>
    internal static List<(int From, int To)> InColumns(IReadOnlyList<double> high, IReadOnlyList<double> gaps, IReadOnlyList<bool> begins, int columns)
    {
        double low = high.Max(), most = Tall(high, gaps, 0, high.Count);
        for (int round = 0; round < 40; round++)
        {
            double mid = (low + most) / 2;
            if (Filled(mid, false).Count <= columns) most = mid; else low = mid;
        }
        var whole = Filled(most, true);
        return whole.Count <= columns ? whole : Filled(most, false);

        List<(int From, int To)> Filled(double limit, bool together)
        {
            var made = new List<(int, int)>();
            limit += 1e-6 * (1 + limit);
            int from = 0;
            double y = high[0];
            for (int i = 1; i < high.Count; i++)
            {
                double next = y + gaps[i] + high[i];
                bool cut = next > limit;
                if (!cut && together && begins[i])
                {
                    int end = i + 1;
                    while (end < high.Count && !begins[end]) end++;
                    cut = y + gaps[i] + Tall(high, gaps, i, end) > limit && Tall(high, gaps, i, end) <= limit;
                }
                if (cut) { made.Add((from, i)); from = i; y = high[i]; }
                else y = next;
            }
            made.Add((from, high.Count));
            return made;
        }
    }
}
