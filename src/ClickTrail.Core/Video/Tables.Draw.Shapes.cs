using System.Globalization;

namespace ClickTrail.Core.Video;

public sealed partial class TableFamily
{
    private const double SmallestLetters = 19;
    private static string N(int i) => i.ToString(CultureInfo.InvariantCulture);
    private static string Joined(IEnumerable<string> names) => names.ToList() switch { { Count: 0 } => "", { Count: 1 } one => one[0], var all => string.Join(", ", all.Take(all.Count - 1)) + " and " + all[^1] };
    private static IReadOnlyList<Datum> CellsOf(DataTable t, int row) => Enumerable.Range(0, t.Columns.Count).Select(c => t.At(row, c)).ToList();
    private static List<IReadOnlyList<Datum>> CellsOf(DataTable t) => Enumerable.Range(0, t.Rows.Count).Select(r => CellsOf(t, r)).ToList();

    /// <summary>Buttons in a row (or two, where one is too narrow), one for each step or kind.</summary>
    private static (List<Figure> Chips, double Bottom) Chips(FigureSheet sheet, IReadOnlyList<string> texts, double w, double top, double widest = 250, double narrowest = 200)
    {
        int across = Math.Min(texts.Count, Math.Max(1, (int)((w + 14) / (narrowest + 14))));
        int rows = (texts.Count + across - 1) / across;
        across = (texts.Count + rows - 1) / rows;
        double one = Math.Min(widest, (w - (across - 1) * 14) / across);
        var made = new List<Figure>();
        for (int i = 0; i < texts.Count; i++)
        {
            int row = i / across, inRow = Math.Min(across, texts.Count - row * across);
            double x0 = (w - inRow * one - (inRow - 1) * 14) / 2 + one / 2;
            var f = sheet.Box(x0 + i % across * (one + 14), top + 23 + row * 56, one, 46, texts[i], "panel", "line", "soft", 22);
            (f.Shape, f.Font, f.Pad, f.Name) = ("pill", "semibold", 8, "stage " + texts[i]);
            made.Add(f);
        }
        return (made, top + rows * 56 - 10);
    }

    // ------------------------------------------------------------------ a wide table split up

    /// <summary>Where the tables of one state stand, or null when they do not fit with letters of this size.</summary>
    private static List<(double X, double Y, GridFit Fit)>? Shelves(SplitStory story, IReadOnlyList<SplitPiece> pieces, double size, double w, double top, double bottom)
    {
        const double gap = 64, under = 26;
        var t = story.Table;
        var fits = pieces.Select(p => GridFit.One(PieceHeads(t, p, pieces), p.Rows.Select(r => (IReadOnlyList<Datum>)p.Columns.Select(c => t.At(r, c)).ToList()), p.Rows.Count, 99999, 99999, size, w < 1000 ? 1.0 : 1.2)).ToList();
        var shelves = new List<List<int>>();
        double x = 0;
        for (int i = 0; i < pieces.Count; i++)
        {
            double wide = fits[i].Width;
            if (wide > w) return null;
            if (shelves.Count == 0 || x + gap + wide > w) { shelves.Add(new() { i }); x = wide; } else { shelves[^1].Add(i); x += gap + wide; }
        }
        double High(int i) => fits[i].High(pieces[i].Rows.Count) + GridFit.Title(size);
        double all = shelves.Sum(s => s.Max(High)) + (shelves.Count - 1) * under;
        if (all > bottom - top) return null;
        var places = new (double, double, GridFit)[pieces.Count];
        double loose = shelves.Count > 1 ? Math.Min(28, (bottom - top - all) / (shelves.Count + 1)) : 0;
        double y = top + Math.Min(70, (bottom - top - all - loose * (shelves.Count - 1)) / 2);
        foreach (var shelf in shelves)
        {
            double wide = shelf.Sum(i => fits[i].Width) + (shelf.Count - 1) * gap, left = (w - wide) / 2;
            foreach (int i in shelf) { places[i] = (left, y, fits[i]); left += fits[i].Width + gap; }
            y += shelf.Max(High) + under + loose;
        }
        return places.ToList();
    }

    private static List<GridHead> PieceHeads(DataTable t, SplitPiece p, IReadOnlyList<SplitPiece> all) => p.Columns.Select(c => new GridHead(t.Columns[c].Name, null, p.Key.Contains(c),
        !p.Key.Contains(c) && all.Any(o => o != p && o.Key.Count == 1 && o.Key[0] == c), t.Numbers(c))).ToList();

    /// <summary>The letters of the wide table, and those of all the tables after it: they keep one size while they are split further.</summary>
    private static (double First, double After) SplitSizes(SplitStory story, bool tall)
    {
        var (_, w, h) = Board(PlanInput.Silent with { Aspect = tall ? 9.0 / 16 : 16.0 / 9 });
        double Largest(IEnumerable<IReadOnlyList<SplitPiece>> states)
        {
            var all = states.ToList();
            for (double size = 29; size >= SmallestLetters; size -= 0.5) if (all.All(s => Shelves(story, s, size, w, 52, h - 92) is not null)) return size;
            return 0;
        }
        double first = Largest(new[] { new[] { story.Start } }), rest = Largest(story.Steps.Select(s => s.After));
        return (first, first > 0 && rest > 0 ? Math.Min(rest, first * 1.3) : 0);
    }

    private static FigurePlan PlanSplit(TableScene v, PlanInput input)
    {
        var story = SplitStory.Of(v.All[0], v.Split!).Story!;
        var t = story.Table;
        var (sheet, w, h) = Board(input);
        var (first, rest) = SplitSizes(story, input.Tall);
        double top = 52, bottom = h - 92;
        string Names(IEnumerable<int> columns) => Joined(columns.Select(c => t.Columns[c].Name));
        int Cells(IEnumerable<SplitPiece> pieces) => pieces.Sum(p => p.Columns.Count * p.Rows.Count);
        // Which form it is in: the second when nothing hangs on a part of the key, the third when nothing hangs on a column that is no key.
        string Form(int done) => story.Steps.Skip(done).Any(s => s.Partial) ? "First normal form" : done < story.Steps.Count ? "Second normal form" : "Third normal form";
        var form = sheet.Label(0, 24, w * 0.5, Form(0), 28, "ink", "left", "bold");
        form.Name = "form";
        int before = Cells(new[] { story.Start });
        var cells = sheet.Label(w, 24, w * 0.48, $"{before} cells", 26, "soft", "right", "semibold");
        cells.Name = "cells";
        var note = NoteLine(sheet, w, h - 40);

        Dictionary<string, (Grid Grid, SplitPiece Piece, double X, double Y)> now = new();
        void Put(IReadOnlyList<SplitPiece> pieces, double at, IReadOnlyList<SplitPiece> was)
        {
            var places = Shelves(story, pieces, was.Count == 0 ? first : rest, w, top, bottom)!;
            for (int i = 0; i < pieces.Count; i++)
            {
                var p = pieces[i];
                var (x, y, fit) = places[i];
                var heads = PieceHeads(t, p, pieces);
                if (now.TryGetValue(p.Name, out var there))
                {
                    if (there.Piece.Columns.SequenceEqual(p.Columns) && there.Grid.Heads.SequenceEqual(heads))
                    {
                        there.Grid.Shift(at, x - there.X, y - there.Y);
                        now[p.Name] = (there.Grid, p, x, y);
                        continue;
                    }
                    there.Grid.Leave(at);
                }
                var g = new Grid(sheet, p.Name, x, y, fit, heads, p.Name);
                for (int r = 0; r < p.Rows.Count; r++) g.Row(N(p.Rows[r]), p.Columns.Select(c => t.At(p.Rows[r], c)).ToList(), r);
                g.Come(at <= 0 ? 0 : at + (i < was.Count ? 0.15 : 0.35), i < was.Count ? "fade" : "rise");
                now[p.Name] = (g, p, x, y);
            }
        }
        Put(new[] { story.Start }, 0, Array.Empty<SplitPiece>());
        var takes = story.Steps.SelectMany(_ => new[] { 1.4, 1.4 }).ToList();
        var times = Stages(v, input, takes);
        IReadOnlyList<SplitPiece> state = new[] { story.Start };
        for (int s = 0; s < story.Steps.Count; s++)
        {
            var step = story.Steps[s];
            double see = times[s * 2], move = times[s * 2 + 1];
            var (grid, piece, _, _) = now[state[step.Of].Name];
            // What decides, what it decides, and the cells that say it again.
            foreach (int c in step.By) grid.Column(piece.Columns.ToList().IndexOf(c), piece.Rows.Count, see, move, "accent");
            foreach (int c in step.Moved) grid.Light(piece.Columns.ToList().IndexOf(c), see + 0.3, move, "info");
            foreach (var (row, c) in step.Repeats)
            {
                var again = grid.Rows[N(row)].Mark(piece.Columns.ToList().IndexOf(c), see + 0.7, move, "bad");
                (again.Dashed, again.Thick) = (true, 2);
            }
            string by = Names(step.By), moved = Names(step.Moved), it = step.Moved.Count == 1 ? "it" : "they";
            string twice = step.Repeats.Count == 0 ? "With more rows, it would be said again and again." : $"{step.Repeats.Count} cell{(step.Repeats.Count == 1 ? " says" : "s say")} it again.";
            note.Say(see, NoteOf(v, s * 2, (step.Partial ? $"{by}, only a part of the key, decides {moved}. " : $"{by} is no key here, and it decides {moved}. ") + twice));
            note.Say(move, NoteOf(v, s * 2 + 1, $"So {it} move{(step.Moved.Count == 1 ? "s" : "")} to {step.After[^1].Name}, once each. {by} stays, as the link."));
            foreach (int c in step.Moved)
            {
                int k = piece.Columns.ToList().IndexOf(c);
                grid.Names[k].Fade(move, 0.2, 0.25);
                foreach (var row in grid.Rows.Values) row.Cells[k].Fade(move, 0.2, 0.25);
            }
            Put(step.After, move + 0.35, state);
            state = step.After;
            if (Form(s + 1) != form.LastText) form.Say(move + 0.7, Form(s + 1)).Pulse(move + 0.7);
            cells.Say(move + 0.7, $"{Cells(state)} cells, {before} before");
        }
        return new FigurePlan(sheet) { Steps = times, End = times[^1] + 1.6 };
    }

    // ------------------------------------------------------------------ documents as nested boxes

    /// <summary>A document as boxes in boxes: a name at the left of each value, a box for an object, one box for each thing in a list.</summary>
    private sealed class DocumentBoxes
    {
        private readonly FigureSheet? _sheet;
        private readonly double _s;
        private readonly Figure? _on;

        public DocumentBoxes(double size, FigureSheet? sheet = null, Figure? on = null) => (_s, _sheet, _on) = (size, sheet, on);

        private static bool Flat(DataNode n) => n.Fields is { Count: > 0 } f && f.All(x => x.IsValue);
        private static double Letters(DataNode n) => GridFit.Wide(n.Name ?? "");
        private static string Shown(Datum d) => d.IsNull ? "NULL" : d.Kind == DatumKind.Text && d.Text.Length == 0 ? "''" : d.ToString();
        /// <summary>A name and its value beside each other, with the room after them.</summary>
        private double Pair(DataNode f) => (Letters(f) + 0.55 + (f.Datum.IsNull ? 2.5 : GridFit.Wide(Shown(f.Datum)) * 1.08) + 0.9) * _s;

        private void Words(double left, double y, double w, string text, string ink, string font = "regular")
        {
            if (_sheet is null) return;
            var f = _sheet.Box(left + w / 2, y, w, _s * 1.5, text, "none", "none", ink, _s).On(_on!);
            (f.Shape, f.Align, f.Pad, f.Font, f.Layer, f.Name) = ("none", "left", 0, font, 7, "document word " + text);
        }

        private void Value(double left, double y, double w, Datum d)
        {
            if (_sheet is null) return;
            if (!d.IsNull) { Words(left, y, w, Shown(d), d.Kind == DatumKind.Text && d.Text.Length == 0 ? "soft" : "ink", "semibold"); return; }
            var f = _sheet.Box(left + _s * 1.25, y, _s * 2.5, _s * 1.3, "NULL", "none", "soft", "ink", Math.Max(18, _s * 0.72)).On(_on!);
            (f.Shape, f.Dashed, f.Thick, f.Pad, f.Font, f.Layer) = ("pill", true, 1.6, 0, "semibold", 7);
        }

        /// <summary>The fields of an object under each other; gives back how high they are.</summary>
        public double Fields(DataNode n, double left, double top, double w, int depth)
        {
            double names = (n.Fields!.Max(Letters) + 0.8) * _s, y = top;
            foreach (var f in n.Fields!)
            {
                double high = _s * 1.5;
                if (f.IsValue) Value(left + names, y + high / 2, w - names, f.Datum);
                else high = Nested(f, left + names, y, w - names, depth);
                Words(left, y + Math.Min(high, _s * 1.75) / 2, names, f.Name ?? "", "soft");
                y += high + _s * 0.16;
            }
            return y - top - _s * 0.16;
        }

        private Figure? Frame(double left, double top, double w, double h, int depth, string fill = "back")
        {
            if (_sheet is null) return null;
            var f = _sheet.Area(left, top, w, h, "", fill, "line").On(_on!);
            (f.Corner, f.Layer, f.Thick) = (8, depth, 2);
            return f;
        }

        /// <summary>An object or a list where a value stands.</summary>
        private double Nested(DataNode f, double left, double top, double w, int depth)
        {
            double pad = _s * 0.42;
            if (f.Items is { } items)
            {
                if (items.Count == 0) { Words(left, top + _s * 0.75, w, "none", "soft"); return _s * 1.5; }
                double y = top;
                if (items.All(i => i.IsValue))
                {
                    double x = left;
                    foreach (var i in items)
                    {
                        double one = (GridFit.Wide(Shown(i.Datum)) * 1.08 + 1.15) * _s;
                        if (x > left && x + one > left + w) { x = left; y += _s * 1.75; }
                        if (Frame(x, y + _s * 0.08, one, _s * 1.5, depth, "head") is { } chip) { chip.Shape = "pill"; Words(x + _s * 0.55, y + _s * 0.83, one - _s, Shown(i.Datum), "ink", "semibold"); }
                        x += one + _s * 0.4;
                    }
                    return y + _s * 1.66 - top;
                }
                foreach (var i in items) y += (i.IsValue ? One(i, left, y, w) : Nested(i, left, y, w, depth)) + _s * 0.28;
                return y - top - _s * 0.28;
            }
            if (f.Fields!.Count == 0) { Words(left, top + _s * 0.75, w, "empty", "soft"); return _s * 1.5; }
            if (Flat(f) && f.Fields.Sum(Pair) + pad <= w)
            {
                double x = left + pad, high = _s * 1.75;
                Frame(left, top, f.Fields.Sum(Pair) + pad, high, depth);
                foreach (var p in f.Fields)
                {
                    double name = (Letters(p) + 0.55) * _s;
                    Words(x, top + high / 2, name, p.Name ?? "", "soft");
                    Value(x + name, top + high / 2, Pair(p) - name, p.Datum);
                    x += Pair(p);
                }
                return high;
            }
            double all = new DocumentBoxes(_s).Fields(f, left + pad, top + pad, w - pad * 2, depth + 1) + pad * 2;
            Frame(left, top, w, all, depth);
            Fields(f, left + pad, top + pad, w - pad * 2, depth + 1);
            return all;
        }

        private double One(DataNode i, double left, double y, double w) { Value(left, y + _s * 0.75, w, i.Datum); return _s * 1.5; }

        /// <summary>The whole of a document in its box: with its key on top when it is kept by one.</summary>
        public double Whole(DataNode d, double left, double top, double w, bool byKey)
        {
            double pad = _s * 0.6, y = top + pad;
            if (byKey)
            {
                if (_sheet is not null)
                {
                    var key = _sheet.Box(left + w / 2, y + _s * 0.75, w - pad * 2, _s * 1.5, d.Name ?? "", "none", "none", "ink", _s * 1.04).On(_on!);
                    (key.Shape, key.Align, key.Pad, key.Font, key.Icon, key.IconSize, key.Layer) = ("none", "left", 0, "bold", "key", _s * 0.9, 7);
                }
                y += _s * 1.6;
            }
            if (d.Fields is { Count: > 0 }) y += Fields(d, left + pad, y, w - pad * 2, 2);
            else { Value(left + pad, y + _s * 0.75, w - pad * 2, d.Datum); y += _s * 1.5; }
            return y + pad - top;
        }
    }

    /// <summary>The largest letters with which documents and their tables fit beside (or under) each other, and the room the documents get.</summary>
    private static (double Size, double Room, IReadOnlyList<GridFit> Fits) DocumentSizes(DocumentTables made, bool tall)
    {
        var (_, w, h) = Board(PlanInput.Silent with { Aspect = tall ? 9.0 / 16 : 16.0 / 9 });
        double bottom = h - 92;
        var asked = made.Tables.Select(t => (Heads: HeadsOf(t, t.Numbers, types: false), Rows: (IReadOnlyList<IReadOnlyList<Datum>>)CellsOf(t), Most: (double)t.Rows.Count)).ToList();
        double Docs(double size, double wide, double high)
        {
            for (; size >= SmallestLetters; size -= 0.5) if (DocumentPlaces(made, size, wide, 0, tall).Bottom <= high) return size;
            return 0;
        }
        // The tables stand under each other: each as wide as it may be, all of them as high as the room.
        double Tables(double size, double wide, double high)
        {
            for (; size >= SmallestLetters; size -= 0.5)
            {
                var fits = asked.Select(a => GridFit.One(a.Heads, a.Rows, a.Most, wide - 8, 99999, size, 1.2)).ToList();
                if (fits.Min(f => f.Size) > size - 0.01 && fits.Select((f, i) => f.High(asked[i].Most) + GridFit.Title(size)).Sum() + (fits.Count - 1) * 24 <= high) return size;
            }
            return 0;
        }
        (double Size, double Room) best = (0, 0);
        foreach (double share in tall ? new[] { 0.35, 0.4, 0.45, 0.5, 0.55, 0.6 } : new[] { 0.3, 0.34, 0.38, 0.42, 0.46, 0.5 })
        {
            double size = tall ? Docs(26, w, (bottom - 8) * share) : Docs(26, w * share, bottom - 8);
            if (size > 0) size = tall ? Tables(size, w, (bottom - 8) * (1 - share) - 30) : Tables(size, w * (1 - share) - 80, bottom - 8);
            if (size > best.Size + 0.4) best = (size, share);
        }
        if (best.Size <= 0) return (0, 0, Array.Empty<GridFit>());
        double room = tall ? w : w * (1 - best.Room) - 80;
        return (best.Size, best.Room, asked.Select(a => GridFit.One(a.Heads, a.Rows, a.Most, room - 8, 99999, best.Size, 1.2)).ToList());
    }

    /// <summary>Documents under each other, in an upright frame two beside each other.</summary>
    private static (List<(double X, double Y, double W, double H)> Boxes, double Bottom) DocumentPlaces(DocumentTables made, double size, double w, double top, bool tall)
    {
        int across = tall && made.Documents.Count > 1 ? 2 : 1;
        double gap = 22, one = (w - (across - 1) * gap) / across, y = top + GridFit.Title(size), high = 0;
        var boxes = new List<(double, double, double, double)>();
        for (int d = 0; d < made.Documents.Count; d++)
        {
            if (d > 0 && d % across == 0) { y += high + size * 0.6; high = 0; }
            double mine = new DocumentBoxes(size).Whole(made.Documents[d], 0, 0, one, made.ByKey);
            boxes.Add((d % across * (one + gap), y, one, mine));
            high = Math.Max(high, mine);
        }
        return (boxes, y + high);
    }

    private static FigurePlan PlanDocuments(TableScene v, PlanInput input)
    {
        var made = DocumentTables.Of(v.Documents!, v.Name).Made!;
        var (sheet, w, h) = Board(input);
        var (size, share, fits) = DocumentSizes(made, input.Tall);
        double bottom = h - 92, docs = input.Tall ? w : w * share, top = 8;
        var (_, end0) = DocumentPlaces(made, size, docs, 0, input.Tall);
        if (!input.Tall) top += Math.Max(0, Math.Min(60, (bottom - top - end0) / 2));
        var (boxes, end) = DocumentPlaces(made, size, docs, top, input.Tall);
        var title = sheet.Label(0, top + size * 0.75, docs, made.ByKey ? "Data by its key" : "Documents", size * 1.04, "ink", "left", "bold");
        title.Name = "documents";
        var shown = new List<Figure>();
        for (int d = 0; d < boxes.Count; d++)
        {
            var (x, y, bw, bh) = boxes[d];
            var box = sheet.Area(x, y, bw, bh, "", "panel", "line");
            (box.Corner, box.Name, box.Thick) = (12, "document " + (d + 1), 2);
            new DocumentBoxes(size, sheet, box).Whole(made.Documents[d], x, y, bw, made.ByKey);
            shown.Add(box);
        }

        // The same data as tables: a list in a document is a table of its own.
        double tablesHigh = fits.Select((f, i) => f.High(made.Tables[i].Rows.Count) + GridFit.Title(size)).Sum(), room = input.Tall ? w : w - docs - 80, left0 = input.Tall ? 0 : docs + 80;
        double from = input.Tall ? end + 30 : 8, space = Math.Min(60, Math.Max(24, (bottom - from - tablesHigh) / (fits.Count + 1)));
        double ty = from + Math.Max(0, (bottom - from - tablesHigh - space * (fits.Count - 1)) / 2);
        if (!input.Tall && fits.Count == 1) ty = Math.Min(ty, top + 40);
        var grids = new List<Grid>();
        for (int i = 0; i < made.Tables.Count; i++)
        {
            var t = made.Tables[i];
            var g = new Grid(sheet, t.Name.Length > 0 ? t.Name : "table", left0 + (room - fits[i].Width) / 2, ty, fits[i], HeadsOf(t, t.Numbers, types: false), t.Name.Length > 0 ? t.Name : made.ByKey ? "The same as a table" : null);
            for (int r = 0; r < t.Rows.Count; r++) g.Row(N(r), CellsOf(t, r), r);
            grids.Add(g);
            ty = g.Bottom(t.Rows.Count) + space;
        }
        bool linked = made.Tables.Count > 1;
        var takes = made.Documents.Select((_, d) => 1.0 + made.DocumentOf.Sum(o => o.Count(x => x == d)) * 0.15).ToList();
        if (linked) takes.Add(1.2);
        var times = Stages(v, input, takes);
        var note = NoteLine(sheet, w, h - 40);
        for (int d = 0; d < made.Documents.Count; d++)
        {
            double t = times[d], at = t + 0.45;
            double? until = d + 1 < times.Length ? times[d + 1] : null;
            for (int o = 0; o < shown.Count; o++) shown[o].Fade(t, o == d ? 1 : 0.5, 0.35);
            shown[d].Paint(t, edge: "accent", thick: 4);
            if (until is { } done) shown[d].Paint(done, edge: "line", thick: 2);
            var parts = new List<string>();
            for (int i = 0; i < grids.Count; i++)
            {
                var mine = Enumerable.Range(0, made.DocumentOf[i].Count).Where(r => made.DocumentOf[i][r] == d).ToList();
                foreach (int r in mine)
                {
                    var row = grids[i].Rows[N(r)];
                    row.Body.Show(at, input.Tall ? "drop" : "left", 0.4);
                    row.Tint(at, "accent", 0.01);
                    if (until is { } later) row.Tint(later, null);
                    at += 0.15;
                }
                if (mine.Count > 0) parts.Add(linked ? $"{Rows(mine.Count)} in {(grids[i].Title?.Text is { Length: > 0 } called ? called : "the table")}" : Rows(mine.Count));
            }
            string name = made.ByKey ? made.Documents[d].Name ?? "" : $"Document {d + 1}";
            note.Say(t, NoteOf(v, d, $"{name}: {Joined(parts)}."));
        }
        double last = times[^1];
        if (linked)
        {
            foreach (var box in shown) box.Fade(last, 1);
            for (int i = 0; i < grids.Count; i++) grids[i].Column(0, made.Tables[i].Rows.Count, last, null);
            note.Say(last, NoteOf(v, made.Documents.Count, $"A document keeps everything together. The tables find it again by {made.Tables[0].Columns[0].Name}."));
        }
        else foreach (var box in shown) box.Fade(last + takes[^1], 1);
        return new FigurePlan(sheet) { Steps = times, End = Math.Max(sheet.Last, last + takes[^1]) };
    }

    // ------------------------------------------------------------------ a data file opened

    private static (double Code, GridFit Fit, double Window) FileSizes(DataRead read, IReadOnlyList<string> lines, bool tall)
    {
        var (_, w, h) = Board(PlanInput.Silent with { Aspect = tall ? 9.0 / 16 : 16.0 / 9 });
        var heads = FileHeads(read);
        var rows = CellsOf(read.Table);
        double longest = lines.Max(l => l.Length) * FigureKit.CodeLetter, bottom = h - 92;
        if (tall)
        {
            double code = Math.Min(25, Math.Min((w - 96) / longest, 470 / (lines.Count * FigureKit.CodeLine)));
            double window = lines.Count * code * FigureKit.CodeLine + 84;
            return (code, GridFit.One(heads, rows, rows.Count, w - 10, bottom - 8 - window - 66, 27), window);
        }
        // Both are read: the room is shared so that the smaller letters are as large as they can be.
        (double Code, GridFit Fit, double Window) best = default;
        for (double share = 0.3; share <= 0.62; share += 0.02)
        {
            double window = w * share, code = Math.Min(24, Math.Min((window - 96) / longest, (bottom - 100) / (lines.Count * FigureKit.CodeLine)));
            var fit = GridFit.One(heads, rows, rows.Count, w - window - 100, bottom - 60 - GridFit.Title(27), 27);
            if (best.Fit is null || Math.Min(code, fit.Size) > Math.Min(best.Code, best.Fit.Size) + 0.2) best = (code, fit, window);
        }
        return best;
    }

    private static List<GridHead> FileHeads(DataRead read) => read.Table.Columns.Select((c, i) => new GridHead(c.Name, DataRead.Called(read.Kinds[i]), Right: read.Table.Numbers(i))).ToList();

    private static FigurePlan PlanFile(TableScene v, PlanInput input)
    {
        var file = v.File!;
        var read = DataRead.Of(file).Read!;
        var lines = file.Lines();
        var (sheet, w, h) = Board(input);
        var (code, fit, window) = FileSizes(read, lines, input.Tall);
        double bottom = h - 92, high = lines.Count * code * FigureKit.CodeLine + 84;
        double windowTop = input.Tall ? 6 : 8 + Math.Max(0, Math.Min(70, (bottom - 8 - high) / 2));
        string name = file.Name ?? (file.Path is { } path ? Path.GetFileName(path) : read.Format == DataFormat.Json ? "data.json" : "data.csv");
        var panel = sheet.CodeWindow(0, windowTop, input.Tall ? w : window, high, lines.ToList(), read.Format == DataFormat.Json ? "json" : null, name, code, numbers: true);
        double tableHigh = fit.High(read.Table.Rows.Count) + GridFit.Title(fit.Size), left = input.Tall ? (w - fit.Width) / 2 : window + 90 + Math.Max(0, (w - window - 90 - fit.Width) / 2);
        double y = input.Tall ? windowTop + high + 56 : 8 + Math.Max(0, Math.Min(110, (bottom - 8 - tableHigh) / 2));
        var grid = new Grid(sheet, "table", left, y, fit, FileHeads(read), read.Table.Name.Length > 0 ? read.Table.Name : "The same as a table");
        for (int r = 0; r < read.Table.Rows.Count; r++) grid.Row(N(r), CellsOf(read.Table, r), r);

        int rows = read.Table.Rows.Count, columns = read.Table.Columns.Count;
        var takes = new List<double> { 1.2, 0.8 + rows * 0.45, 0.6 + columns * 0.25 };
        var times = Stages(v, input, takes);
        var note = NoteLine(sheet, w, h - 40);
        // Where the names stand, and what quotes keep together.
        double t = times[0];
        if (read.Head is { } head) panel.Mark(head, head, t, times[1]);
        foreach (var (line, from, to) in read.Quoted)
        {
            double wide = (to - from) * panel.Letter;
            var mark = sheet.Box(panel.X(from) + wide / 2, panel.Y(line), wide + 6, panel.LineHeight * 0.92, "", "warn", "warn").On(panel.Window);
            (mark.Corner, mark.Layer, mark.Opacity, mark.Name, mark.Thick) = (5, 1, 0.36, $"quoted {line + 1}", 2);
            mark.Show(t + 0.4, "fade");
        }
        string separator = read.Separator switch { ',' => "A comma", ';' => "A semicolon", '\t' => "A tab", _ => "The separator" };
        bool parted = read.Quoted.Count > 0 && read.Quoted.Any(q => lines[q.Line][q.From..Math.Min(q.To, lines[q.Line].Length)].Contains(read.Separator));
        note.Say(t, NoteOf(v, 0, read.Format == DataFormat.Json ? "A list of objects: each one is a row, and its names are the columns." : "The first line names the columns." + (parted ? $" {separator} inside quotes belongs to the value." : read.Quoted.Count > 0 ? " Quotes hold a value together." : "")));
        t = times[1];
        // Each row comes with its line, not with the table.
        grid.Come(t, rows: false);
        for (int r = 0; r < rows; r++)
        {
            double at = t + 0.35 + r * 0.45;
            panel.Mark(read.Lines[r].From, read.Lines[r].To, at, r + 1 < rows ? at + 0.45 : at + 0.8);
            grid.Rows[N(r)].Body.Show(at + 0.1, input.Tall ? "drop" : "left", 0.35);
            grid.Rows[N(r)].Tint(at + 0.1, "accent", 0.05);
            grid.Rows[N(r)].Tint(at + 0.7, null);
        }
        note.Say(t, NoteOf(v, 1, read.Format == DataFormat.Json ? "Each object becomes a row. What it does not have is missing." : $"Each line becomes a row: {rows} of them."));
        t = times[2];
        for (int c = 0; c < columns; c++)
        {
            grid.Unders[c]!.Show(t + 0.1 + c * 0.25, "rise");
            grid.Light(c, t + 0.1 + c * 0.25, t + 0.5 + c * 0.25);
        }
        // A number that starts with a zero is a text: that surprises everyone once.
        int zero = Enumerable.Range(0, columns).FirstOrDefault(c => read.Kinds[c] == DataKind.Text && Enumerable.Range(0, rows).Select(r => read.Table.At(r, c)).Where(d => !d.IsNull).ToList() is { Count: > 0 } all && all.All(d => d.Text.Length > 0 && d.Text.All(char.IsDigit)), -1);
        note.Say(t, NoteOf(v, 2, "Each column has one kind, which all its values fit." + (zero >= 0 ? $" {read.Table.Columns[zero].Name} stays text: a number would lose the zeros in front." : "")));
        return new FigurePlan(sheet) { Steps = times, End = times[2] + takes[2] };
    }

    // ------------------------------------------------------------------ data cleaned

    private static string CleanName(CleanStep s) => s.Do switch
    {
        CleanKind.Trim => "Spaces", CleanKind.Case => "Letters", CleanKind.Fill => "Fill gaps", CleanKind.Replace => "Replace", CleanKind.Doubles => "Doubles", CleanKind.Drop => "Drop gaps", CleanKind.Number => "Numbers", _ => "Dates",
    };

    private static string CleanSaid(CleanStep s) => s.Do switch
    {
        CleanKind.Trim => "Spaces before and after the words go",
        CleanKind.Case => s.To switch { "upper" => "All in capital letters", "lower" => "All in small letters", _ => "Each word starts with a capital letter" },
        CleanKind.Fill => $"What is missing becomes {(s.With ?? Datum.Null) switch { { Kind: DatumKind.Text } t => t.Text.Length == 0 ? "an empty text" : t.Text, var d => d.ToString() }}",
        CleanKind.Replace => Joined((s.Set ?? new()).Select(p => $"{p.Key} becomes {(p.Value.IsNull ? "missing" : p.Value.ToString())}")),
        CleanKind.Doubles => "A row that is there already goes",
        CleanKind.Drop => "Rows in which something is missing go",
        CleanKind.Number => "Texts become numbers",
        _ => "Texts become dates, written the same way everywhere",
    };

    private static (IReadOnlyList<GridHead> Before, IReadOnlyList<GridHead> After, IReadOnlyList<GridFit> Fits, double Top, bool Under) CleanSizes(DataTable table, IReadOnlyList<CleanDone> done, IReadOnlyList<CleanStep> steps, bool tall)
    {
        var (_, w, h) = Board(PlanInput.Silent with { Aspect = tall ? 9.0 / 16 : 16.0 / 9 });
        var before = table.Columns.Select((c, i) => new GridHead(c.Name, Right: table.Numbers(i))).ToList();
        var after = table.Columns.Select((c, i) => new GridHead(c.Name, Right: done[^1].After.Numbers(i))).ToList();
        var ever = done.SelectMany(d => CellsOf(d.After)).Concat(CellsOf(table)).ToList();
        int across = Math.Max(1, (int)((w + 14) / 214));
        double top = 8 + (steps.Count + across - 1) / across * 56 + 14, bottom = h - 92, n = table.Rows.Count;
        var both = new (IReadOnlyList<GridHead>, IReadOnlyList<IReadOnlyList<Datum>>, double)[] { (before, CellsOf(table), n), (after, ever, n) };
        if (tall)
        {
            // Under each other: each as wide as the frame.
            double each = (bottom - top - 50) / 2, size = both.Min(b => GridFit.One(b.Item1, b.Item2, n, w - GridFit.SignsOf(26) * 2, each - GridFit.Title(26), 26).Size);
            return (before, after, both.Select(b => GridFit.One(b.Item1, b.Item2, n, w - GridFit.SignsOf(size) * 2, each, size)).ToList(), top, true);
        }
        double s = 27;
        for (int pass = 0; pass < 3; pass++) s = Math.Min(s, GridFit.Share(both, w - 110 - 2 * GridFit.SignsOf(s), bottom - top - GridFit.Title(s), s)[0].Size);
        return (before, after, GridFit.Share(both, w - 110 - 2 * GridFit.SignsOf(s), 99999, s), top, false);
    }

    private static FigurePlan PlanClean(TableScene v, PlanInput input)
    {
        var table = CleanFrom(v)!;
        var steps = v.Clean!;
        var (done, _) = CleanDone.Follow(table, steps);
        var (sheet, w, h) = Board(input);
        var (headsB, headsA, fits, top, under) = CleanSizes(table, done, steps, input.Tall);
        double size = fits[0].Size, bottom = h - 92, n = table.Rows.Count;
        var (chips, _) = Chips(sheet, steps.Select(CleanName).ToList(), w, 8);
        double wide = under ? 0 : fits[0].Width + fits[1].Width + 110 + 2 * fits[0].Signs, x = under ? (w - fits[0].Width + fits[0].Signs) / 2 : (w - wide) / 2 + fits[0].Signs;
        double high = fits[0].High(n) + GridFit.Title(size), y = top + (under ? 0 : Math.Max(0, Math.Min(70, (bottom - top - high) / 2)));
        var before = new Grid(sheet, "before", x, y, fits[0], headsB, "Before");
        var after = new Grid(sheet, "after", under ? (w - fits[1].Width + fits[1].Signs) / 2 : x + fits[0].Width + 110 + fits[1].Signs, under ? before.Bottom(n) + 44 : y, fits[1], headsA, "After");
        var arrow = under ? sheet.Icon(w / 2, before.Bottom(n) + 26, 34, "arrow-down", "accent") : sheet.Icon(before.Right + 55 + fits[1].Signs * 0.25, y + high / 2 + GridFit.Title(size) / 2, 46, "arrow-right", "accent");
        arrow.Name = "arrow";
        for (int r = 0; r < table.Rows.Count; r++) { before.Row(N(r), CellsOf(table, r), r); after.Row(N(r), CellsOf(table, r), r); }

        var takes = done.Select(d => 1.2 + (d.Gone.Count > 0 ? 1.2 : 0)).ToList();
        var times = input.Steps(steps.Select(s => s.At).ToList(), takes);
        var note = NoteLine(sheet, w, h - 40);
        // Which row of the first table each row is, however many have gone.
        var ids = Enumerable.Range(0, table.Rows.Count).ToList();
        for (int s = 0; s < done.Count; s++)
        {
            var d = done[s];
            double t = times[s];
            double? until = s + 1 < done.Count ? times[s + 1] : null;
            chips[s].Paint(t, "accent-soft", "accent", "ink", 3);
            if (until is { } over) chips[s].Paint(over, "panel", "good", "ink", 2);
            string count = string.Join(", ", new[] { d.Changed.Count > 0 ? $"{d.Changed.Count} cell{(d.Changed.Count == 1 ? "" : "s")}" : null, d.Gone.Count > 0 ? Rows(d.Gone.Count) : null }.Where(c => c is not null));
            chips[s].Say(t + 0.7, $"{CleanName(steps[s])}: {(count.Length > 0 ? count : "nothing")}");
            var next = d.From.Select(r => ids[r]).ToList();
            foreach (var (row, column) in d.Changed)
            {
                int id = ids[row];
                before.Rows[N(id)].Mark(column, t + 0.1, until, "warn");
                after.Rows[N(id)].Mark(column, t + 0.4, until, "good");
                after.Rows[N(id)].Become(column, t + 0.5, d.After.At(next.IndexOf(id), column));
            }
            foreach (int id in d.Changed.Select(c => ids[c.Row]).Distinct()) after.Rows[N(id)].Sign(t + 0.4, until, "pencil", "good");
            foreach (int row in d.Gone)
            {
                int id = ids[row];
                foreach (var g in new[] { before, after }) { g.Rows[N(id)].Tint(t + 0.1, "bad"); g.Rows[N(id)].Sign(t + 0.2, g == before ? until : null, steps[s].Do == CleanKind.Doubles ? "copy" : "minus", "bad"); }
                if (until is { } later) before.Rows[N(id)].Tint(later, null);
                before.Rows[N(id)].Body.Fade(t + 1.2, 0.45);
                after.Rows[N(id)].Body.Hide(t + 1.2);
                after.Rows.Remove(N(id));
            }
            for (int r = 0; r < next.Count; r++) after.Rows[N(next[r])].Go(t + 1.4, r, 0.5);
            ids = next;
            note.Say(t, steps[s].Note ?? $"{CleanSaid(steps[s])}: {d.Count}.");
        }
        double end = times[^1] + takes[^1];
        chips[^1].Paint(end + 0.1, "panel", "good", thick: 2);
        return new FigurePlan(sheet) { Steps = times, End = end + 0.4 };
    }

    // ------------------------------------------------------------------ operations and what they cost

    /// <summary>How fast a cost grows, as a colour: the letters in the cell say it too.</summary>
    private static string Tone(Growth g) => g.Rank switch { < 0 => "panel", <= 1 => "good-soft", <= 3 => "info-soft", 4 => "warn-soft", _ => "bad-soft" };
    private static string EdgeOf(Growth g) => g.Rank switch { < 0 => "line", <= 1 => "good", <= 3 => "info", 4 => "warn", _ => "bad" };

    private static (double Size, double Names, double Column, double Row) CostSizes(CostTable c, bool counted, bool tall)
    {
        var (_, w, h) = Board(PlanInput.Silent with { Aspect = tall ? 9.0 / 16 : 16.0 / 9 });
        double names = c.Of.Keys.Max(k => GridFit.Long(k)) * 0.54 + 1.2;
        double column = Math.Max(c.Operations.Max(o => GridFit.Long(o)) * 0.55 + 1.1, c.Of.Values.SelectMany(x => x).Select(x => Growth.Read(x)).Max(g => g is null ? 4 : g.Tex.Replace("\\log", "log").Replace("\\sqrt", "").Count(ch => ch is not ('{' or '}' or '^')) * 0.62) + 1.4);
        if (counted) column = Math.Max(column, 8.6);
        double row = counted ? 3.2 : 2.5, size = Math.Min(30, Math.Min((w - 20) / (names + column * c.Operations.Count), (h - 100) / (2.1 + row * c.Of.Count)));
        double wider = Math.Min(1.35, (w - 20) / ((names + column * c.Operations.Count) * size));
        // In an upright frame the rows may be higher than their letters need: there is room.
        return (size, names * size * wider, column * size * wider, Math.Min(row * size * 1.3, (h - 100 - size * 2.1) / c.Of.Count));
    }

    private static FigurePlan PlanCosts(TableScene v, PlanInput input)
    {
        var c = v.Costs!;
        var (sheet, w, h) = Board(input);
        bool counted = v.Steps.Any(s => s.N is not null);
        var (size, names, column, rowHigh) = CostSizes(c, counted, input.Tall);
        int rows = c.Of.Count, columns = c.Operations.Count;
        double wide = names + column * columns, high = size * 2.1 + rowHigh * rows, left = (w - wide) / 2, top = Math.Max(6, Math.Min(90, (h - 92 - high) / 2));
        var band = sheet.Area(left, top, wide, size * 2.0, "", "head", "none");
        (band.Corner, band.Name) = (10, "operations");
        double X(int k) => left + names + (k + 0.5) * column;
        double Y(int r) => top + size * 2.1 + (r + 0.5) * rowHigh;
        for (int k = 0; k < columns; k++)
        {
            var f = sheet.Box(X(k), top + size, column, size * 1.6, c.Operations[k], "none", "none", "ink", size).On(band);
            (f.Shape, f.Font, f.Pad, f.Layer, f.Name) = ("none", "semibold", 6, 2, "operation " + c.Operations[k]);
        }
        var shown = new List<Figure>();
        var cells = new Dictionary<(int Row, int Column), (Figure Box, Figure Cost, Growth Grows)>();
        int at = 0;
        foreach (var (name, costs) in c.Of)
        {
            var row = sheet.Box(left + wide / 2, Y(at), wide, rowHigh - 4, "", "none", "none");
            (row.Corner, row.Name) = (8, "structure " + name);
            var line = sheet.Line(left, Y(at) + rowHigh / 2, left + wide, Y(at) + rowHigh / 2, "line", 1.5).On(row);
            line.Opacity = 0.6;
            var label = sheet.Box(left + names / 2, Y(at), names, rowHigh - 8, name, "none", "none", "ink", size).On(row);
            (label.Shape, label.Align, label.Font, label.Pad, label.Layer) = ("none", "left", "semibold", size * 0.4, 2);
            for (int k = 0; k < columns; k++)
            {
                var grows = Growth.Read(costs[k])!;
                var box = sheet.Box(X(k), Y(at), column - 12, rowHigh - 14, "", Tone(grows), EdgeOf(grows)).On(row);
                (box.Corner, box.Layer, box.Thick, box.Name) = (9, 1, 2, $"cost {name},{c.Operations[k]}");
                var cost = sheet.Formula(X(k), Y(at), column - 20, rowHigh * (counted ? 0.5 : 0.8), grows.Tex, size * 1.12, "ink").On(row);
                (cost.Layer, cost.Name) = (3, $"formula {name},{c.Operations[k]}");
                cells[(at, k)] = (box, cost, grows);
            }
            shown.Add(row);
            at++;
        }
        // The rows come together, one after another, or one with each sentence.
        int first = 1;
        double[] come = v.Arrive == TableArrival.Sentences ? input.Steps(new Moment?[rows], null, 1, 0.6, 0.6) : Enumerable.Range(0, rows).Select(i => v.Arrive == TableArrival.OneByOne ? 0.5 + i * 0.5 : 0).ToArray();
        if (v.Arrive == TableArrival.Sentences) first += rows;
        for (int r = 0; r < rows; r++) if (come[r] > 0) shown[r].Show(come[r], "left", 0.45);
        double ready = v.Arrive == TableArrival.Together ? 0 : come.Max() + 0.6;
        var times = input.Steps(v.Steps.Select(s => s.At).ToList(), v.Steps.Select(s => s.N is null ? 0.8 : 1.4).ToList(), first, Math.Max(1.0, ready + 0.4));
        var note = v.Steps.Any(s => s.Note is { Length: > 0 } || s.N is not null) ? NoteLine(sheet, w, h - 42) : null;
        var structures = c.Of.Keys.ToList();
        Dictionary<(int, int), Figure> counts = new();
        double end = ready;
        for (int s = 0; s < v.Steps.Count; s++)
        {
            var step = v.Steps[s];
            double t = times[s];
            double? until = s + 1 < times.Length ? times[s + 1] : null;
            if (step.N is { } n)
            {
                foreach (var ((r, k), (_, cost, grows)) in cells)
                {
                    if (grows.Steps(n, input.Numbers) is not var (text, power)) continue;
                    string said = (power ? text.Replace("^{", "^").Replace("}", "^") : text) + (text == "1" ? " step" : power && column < 215 ? "" : " steps");
                    double when = t + 0.1 + (r + k) * 0.06;
                    if (counts.TryGetValue((r, k), out var there)) { there.Say(when, said); continue; }
                    cost.Move(t, y: Y(r) - rowHigh * 0.17, seconds: 0.35);
                    // The number of zeros of a very large one stands high and small: its letters are larger.
                    var f = sheet.Box(X(k), Y(r) + rowHigh * 0.22, column - 18, Math.Max(size * 1.45, power ? 40 : 0), said, "none", "none", "ink", power ? 30 : Math.Max(20, size * 0.84)).On(shown[r]);
                    (f.Shape, f.Pad, f.Layer, f.Marks, f.Name) = ("none", 2, 3, true, $"steps {structures[r]},{c.Operations[k]}");
                    f.Show(when + 0.15, "fade");
                    counts[(r, k)] = f;
                }
            }
            foreach (var what in step.Mark ?? new())
            {
                var (r, k, _) = CostPlace(c, what);
                void Frame(double cx, double cy, double fw, double fh)
                {
                    var f = sheet.Box(cx, cy, fw, fh, "", "none", "accent");
                    (f.Corner, f.Thick, f.Layer, f.Name) = (11, 5, 4, "marked " + what);
                    f.Show(t, "fade", 0.3);
                    if (until is { } over) f.Hide(over);
                }
                if (r is { } row && k is { } col) Frame(X(col), Y(row), column - 4, rowHigh - 6);
                else if (r is { } whole) Frame(left + wide / 2, Y(whole), wide + 8, rowHigh);
                else if (k is { } one) Frame(X(one), top + high / 2, column, high + 6);
            }
            string words = step.Note ?? (step.N is { } things ? $"With n = {input.Numbers.Write(things, 0)}, about so many steps." : "");
            if (note is not null && words != note.LastText) note.Say(t, words);
            end = Math.Max(end, t + (step.N is null ? 0.8 : 1.4));
        }
        return new FigurePlan(sheet) { Steps = v.Arrive == TableArrival.Sentences ? come.Concat(times).ToList() : times, End = end };
    }

    /// <summary>What a mark in a table of costs is about: "Look up" (an operation), "#Array" (a structure), "#Array.Look up" (one cost).</summary>
    private static (int? Row, int? Column, string? Problem) CostPlace(CostTable c, string what)
    {
        var structures = c.Of.Keys.ToList();
        int Find(IReadOnlyList<string> all, string name) => all.ToList().FindIndex(a => a.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase));
        if (!what.StartsWith('#')) return Find(c.Operations, what) is >= 0 and var k ? (null, k, null) : (null, null, $"there is no operation \"{what}\" (a structure is written as \"#{structures.FirstOrDefault() ?? "Array"}\").");
        string rest = what[1..];
        if (Find(structures, rest) is >= 0 and var r) return (r, null, null);
        int dot = rest.LastIndexOf('.');
        if (dot > 0 && Find(structures, rest[..dot]) is >= 0 and var row && Find(c.Operations, rest[(dot + 1)..]) is >= 0 and var column) return (row, column, null);
        return (null, null, $"there is no \"{rest}\" in the table (there are {string.Join(", ", structures)}; one cost is written as \"#{structures.FirstOrDefault() ?? "Array"}.{c.Operations.FirstOrDefault() ?? "Add"}\").");
    }
}
