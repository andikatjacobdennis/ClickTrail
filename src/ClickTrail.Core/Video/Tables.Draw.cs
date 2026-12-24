namespace ClickTrail.Core.Video;

/// <summary>A column's heading: its name, a small line under it (its type, or the table it is from), and whether it is a key, points at another table, or is sorted by.</summary>
internal sealed record GridHead(string Name, string? Under = null, bool Key = false, bool Link = false, bool Right = false, bool Sorted = false);

/// <summary>The sizes a table is drawn in, so that all of it fits the place it has.</summary>
internal sealed record GridFit(double Size, double Row, double Head, IReadOnlyList<double> Widths)
{
    private const double RowShare = 1.86;
    public double Width => Widths.Sum();
    /// <summary>How high it is with so many rows, its title left out.</summary>
    public double High(double rows) => Head + 4 + rows * Row;
    /// <summary>The room for the signs beside the rows.</summary>
    public double Signs => SignsOf(Size);
    public static double SignsOf(double size) => size * 1.6;
    /// <summary>The room a title takes over the headings.</summary>
    public static double Title(double size) => size * 1.75;
    public double Small => Math.Max(18, Size * 0.84);

    /// <summary>How wide a text is, in its letters' size: an "m" takes three times the room of an "i".</summary>
    public static double Wide(string text) => text.Sum(c => c switch
    {
        'i' or 'l' or 'j' or 'I' or '.' or ',' or ':' or ';' or '\'' or '|' or '!' => 0.26,
        't' or 'f' or 'r' or '(' or ')' or '[' or ']' or '-' or ' ' or '/' or '"' => 0.37,
        'm' or 'w' or 'M' or 'W' or '@' or '%' => 0.9,
        _ => char.IsUpper(c) ? 0.68 : Long(c.ToString()) * 0.555,
    });

    /// <summary>About how many letters wide a text is; those of Chinese, Japanese and Korean are twice as wide.</summary>
    public static double Long(string text) => text.Sum(c => c is >= '\u2E80' and <= '\uD7FF' or >= '\uF900' and <= '\uFAFF' or >= '\uFF00' and <= '\uFF60' ? 1.9 : char.IsLowSurrogate(c) ? 0.9 : 1.0);

    private static double Shown(Datum v) => v.Kind == DatumKind.Missing ? 5.0 : v.Kind == DatumKind.Text && v.Text.Length == 0 ? 2.4 : Long(v.ToString());

    /// <summary>How wide each column wants to be, in letters' sizes.</summary>
    private static double[] Natural(IReadOnlyList<GridHead> heads, IEnumerable<IReadOnlyList<Datum>> rows)
    {
        var all = rows.ToList();
        return heads.Select((h, c) => Math.Max(2.6, 1.25 + Math.Max(Math.Max(Long(h.Name) * 0.52 + (h.Key || h.Link ? 1.2 : 0) + (h.Sorted ? 1.1 : 0), h.Under is { } u ? Long(u) * 0.45 : 0), all.Select(r => c < r.Count ? Shown(r[c]) : 0).DefaultIfEmpty(0).Max() * 0.53))).ToArray();
    }

    /// <summary>Sizes for tables that stand beside each other in <paramref name="room"/> (their gaps and signs left out), all with letters of one size.</summary>
    public static IReadOnlyList<GridFit> Share(IReadOnlyList<(IReadOnlyList<GridHead> Heads, IReadOnlyList<IReadOnlyList<Datum>> Rows, double Most)> tables, double room, double high, double most = 28, double loose = 1.3)
    {
        var natural = tables.Select(t => Natural(t.Heads, t.Rows)).ToList();
        double all = natural.Sum(n => n.Sum());
        double head = tables.Any(t => t.Heads.Any(h => h.Under is not null)) ? 2.7 : 1.95;
        double size = Math.Min(most, Math.Min(room / all, high / (head + tables.Max(t => t.Most) * RowShare)));
        double wider = Math.Clamp(room / (all * size), 1, loose);
        return natural.Select(n => new GridFit(size, size * RowShare, size * head, n.Select(w => w * size * wider).ToList())).ToList();
    }

    public static GridFit One(IReadOnlyList<GridHead> heads, IEnumerable<IReadOnlyList<Datum>> rows, double most, double room, double high, double size = 28, double loose = 1.3) =>
        Share(new[] { (heads, (IReadOnlyList<IReadOnlyList<Datum>>)rows.ToList(), most) }, room, high, size, loose)[0];
}

/// <summary>A table on a sheet whose rows come, move, change, are marked and go.</summary>
internal sealed class Grid
{
    private readonly FigureSheet _sheet;
    private readonly string _name;
    private readonly bool _signsRight;
    private readonly List<Figure> _parts = new();

    public Grid(FigureSheet sheet, string name, double left, double top, GridFit fit, IReadOnlyList<GridHead> heads, string? title = null, bool signsRight = false)
    {
        (_sheet, _name, _signsRight, Left, Fit, Heads) = (sheet, name, signsRight, left, fit, heads);
        double size = fit.Size;
        if (title is { Length: > 0 })
        {
            Title = sheet.Label(left, top + size * 0.75, Math.Max(fit.Width, GridFit.Long(title) * size * 0.62), title, size * 1.04, "ink", "left", "bold");
            Title.Name = name + " title";
            _parts.Add(Title);
            top += GridFit.Title(size);
        }
        Top = top;
        Band = sheet.Area(left, top, fit.Width, fit.Head, "", "head", "none");
        (Band.Corner, Band.Name) = (8, name + " head");
        _parts.Add(Band);
        bool two = heads.Any(h => h.Under is not null);
        for (int c = 0; c < heads.Count; c++)
        {
            var h = heads[c];
            var label = sheet.Box(X(c), two ? top + fit.Head * 0.36 : top + fit.Head / 2, fit.Widths[c], size * 1.5, h.Name, "none", "none", "ink", size * 0.94).On(Band);
            (label.Shape, label.Font, label.Align, label.Pad, label.Layer, label.Name) = ("none", "semibold", h.Right ? "right" : "left", size * 0.5, 2, $"{name} heading {h.Name}");
            if (h.Key || h.Link) (label.Icon, label.IconSize) = (h.Key ? "key" : "link", size * 0.8);
            Names.Add(label);
            if (h.Under is { Length: > 0 } under)
            {
                var small = sheet.Box(X(c), top + fit.Head * 0.75, fit.Widths[c], fit.Small * 1.4, under, "none", "none", "ink", fit.Small).On(Band);
                (small.Shape, small.Align, small.Pad, small.Layer, small.Name) = ("none", h.Right ? "right" : "left", size * 0.5, 2, $"{name} under {h.Name}");
                Unders.Add(small);
            }
            else Unders.Add(null);
        }
    }

    /// <summary>Its left side, and the top of its headings: where it stands after its last move.</summary>
    public double Left { get; private set; }
    public double Top { get; private set; }
    public GridFit Fit { get; }
    public IReadOnlyList<GridHead> Heads { get; }
    public Figure Band { get; }
    public Figure? Title { get; }
    public List<Figure> Names { get; } = new();
    public List<Figure?> Unders { get; } = new();
    public Dictionary<string, GridRow> Rows { get; } = new();
    public double Right => Left + Fit.Width;
    /// <summary>The middle of a row's place (from 0), up and down; and of a column.</summary>
    public double Y(double place) => Top + Fit.Head + 4 + (place + 0.5) * Fit.Row;
    public double X(int column) => Left + Across(column);
    /// <summary>How far a column's middle is from the left side.</summary>
    internal double Across(int column) => Fit.Widths.Take(column).Sum() + Fit.Widths[column] / 2;
    public double Bottom(double rows) => Top + Fit.Head + 4 + rows * Fit.Row;

    public GridRow Row(string id, IReadOnlyList<Datum> cells, double place)
    {
        double y = Y(place);
        var body = _sheet.Box(Left + Fit.Width / 2, y, Fit.Width, Fit.Row - 4, "", "none", "none");
        (body.Corner, body.Name) = (7, $"{_name} row {id}");
        var line = _sheet.Line(Left, y + Fit.Row / 2, Right, y + Fit.Row / 2, "line", 1).On(body);
        line.Opacity = 0.5;
        var row = new GridRow(this, body, cells.ToArray()) { Id = id, Place = place };
        for (int c = 0; c < Heads.Count; c++) row.Cells.Add(Cell(row, c, c < cells.Count ? cells[c] : Datum.Null));
        Rows[id] = row;
        _parts.Add(body);
        return row;
    }

    /// <summary>A cell's words. What is missing is a dashed NULL, an empty text its two quotes: neither looks like a zero.</summary>
    internal Figure Cell(GridRow row, int c, Datum v)
    {
        double size = Fit.Size, y = row.Body.Y;
        // What stands on a row is placed by where the row first was: it moves with it.
        bool right = Heads[c].Right;
        double cx = row.CellX(c);
        Figure f;
        if (v.IsNull)
        {
            double w = size * 2.5;
            double x = right ? cx + Fit.Widths[c] / 2 - size * 0.4 - w / 2 : cx - Fit.Widths[c] / 2 + size * 0.4 + w / 2;
            f = _sheet.Box(x, y, w, size * 1.3, "NULL", "none", "soft", "ink", Math.Max(18, size * 0.72)).On(row.Body);
            (f.Shape, f.Dashed, f.Thick, f.Pad, f.Font) = ("pill", true, 1.6, 0, "semibold");
        }
        else
        {
            bool empty = v.Kind == DatumKind.Text && v.Text.Length == 0;
            f = _sheet.Box(cx, y, Fit.Widths[c], Fit.Row - 6, empty ? "''" : Spaces(v.ToString()), "none", "none", "ink", size).On(row.Body);
            (f.Shape, f.Align, f.Pad) = ("none", right ? "right" : "left", size * 0.5);
            if (empty) f.Font = "code";
        }
        (f.Layer, f.Name) = (2, $"{_name} cell {row.Id ?? row.Body.Name[(_name.Length + 5)..]},{Heads[c].Name}");
        return f;
    }

    /// <summary>Spaces before and after a text cannot be seen: a dot stands for each.</summary>
    private static string Spaces(string text)
    {
        if (text.Length == 0 || !char.IsWhiteSpace(text[0]) && !char.IsWhiteSpace(text[^1])) return text.Replace('\n', ' ');
        int from = text.Length - text.TrimStart().Length, to = text.TrimEnd().Length;
        return from >= to ? new string('·', text.Length) : new string('·', from) + text[from..to].Replace('\n', ' ') + new string('·', text.Length - to);
    }

    /// <summary>"… 5 more" where rows are left out.</summary>
    public Figure More(int hidden, double place, string what = "row")
    {
        var f = _sheet.Box(Left + Fit.Width / 2, Y(place), Fit.Width, Fit.Row - 6, $"… {hidden} more {what}{(hidden == 1 ? "" : "s")}", "none", "none", "soft", Fit.Size * 0.92);
        (f.Shape, f.Align, f.Pad, f.Layer, f.Name) = ("none", "left", Fit.Size * 0.5, 2, _name + " more");
        _parts.Add(f);
        return f;
    }

    /// <summary>A column is marked from its heading down over <paramref name="rows"/> rows.</summary>
    public Figure Column(int c, double rows, double at, double? until, string tone = "accent")
    {
        double top = Top + 3, bottom = Bottom(rows) - 2;
        var f = _sheet.Box(X(c), (top + bottom) / 2, Fit.Widths[c] - 4, bottom - top, "", tone + "-soft", tone);
        (f.Corner, f.Layer, f.Name, f.Thick) = (7, 1, $"{_name} column {Heads[c].Name}", 2.5);
        f.Show(at, "fade", 0.3);
        if (until is { } end) f.Hide(end);
        _parts.Add(f);
        return f;
    }

    /// <summary>A heading is lit for a while.</summary>
    public void Light(int c, double at, double? until, string tone = "accent")
    {
        var f = _sheet.Box(Band.X - Band.W / 2 + Across(c), Band.Y, Fit.Widths[c] - 6, Fit.Head - 6, "", tone + "-soft", tone).On(Band);
        (f.Corner, f.Layer, f.Name) = (6, 1, $"{_name} lit {Heads[c].Name}");
        f.Show(at, "fade", 0.25);
        if (until is { } end) f.Hide(end);
    }

    /// <summary>An arrow in the heading of the column the rows are sorted by.</summary>
    public void Sorted(int c, bool down, double at, double? until)
    {
        // Beside the heading's word, on the side where there is room, and never in the next column.
        double y = Names[c].Y, middle = Band.X - Band.W / 2 + Across(c), side = Fit.Widths[c] / 2, most = side - Fit.Size * 0.5;
        double word = (GridFit.Wide(Heads[c].Name) + 1.05 + (Heads[c].Key || Heads[c].Link ? 1.1 : 0)) * Fit.Size;
        double x = Heads[c].Right ? Math.Max(middle - most, middle + side - word) : Math.Min(middle + most, middle - side + word);
        var f = _sheet.Icon(x, y, Fit.Size * 0.85, down ? "arrow-down" : "arrow-up", "accent").On(Band);
        (f.Layer, f.Name) = (3, $"{_name} sorted {Heads[c].Name}");
        f.Show(at, down ? "drop" : "rise", 0.35);
        if (until is { } end) f.Hide(end);
    }

    /// <summary>It comes in: its headings, then its rows one after another (or without them, when they come in their own time).</summary>
    public void Come(double at, string how = "fade", double each = 0.05, bool rows = true)
    {
        if (at <= 0) return;
        Band.Show(at, "fade", 0.35);
        Title?.Show(at, "fade", 0.35);
        if (!rows) return;
        int k = 0;
        foreach (var r in Rows.Values.OrderBy(r => r.Place)) r.Body.Show(at + 0.08 + k++ * each, how, 0.4);
    }

    public void Leave(double at, double seconds = 0.3) { foreach (var p in _parts) p.Hide(at, seconds); }

    /// <summary>All of it goes somewhere else.</summary>
    public void Shift(double at, double dx, double dy, double seconds = 0.7)
    {
        if (Math.Abs(dx) + Math.Abs(dy) < 0.01) return;
        foreach (var p in _parts) p.Move(at, dx == 0 ? null : p.LastX + dx, dy == 0 ? null : p.LastY + dy, seconds);
        (Left, Top) = (Left + dx, Top + dy);
    }

    internal double SignX => _signsRight ? Right + Fit.Signs * 0.55 : Left - Fit.Signs * 0.55;
    internal bool SignsRight => _signsRight;
    internal FigureSheet Sheet => _sheet;
}

/// <summary>A row of a <see cref="Grid"/>.</summary>
internal sealed class GridRow
{
    private readonly Grid _grid;
    private Figure? _sign;

    public GridRow(Grid grid, Figure body, Datum[] values) => (_grid, Body, Values) = (grid, body, values);

    public string? Id { get; init; }
    public Figure Body { get; }
    public Datum[] Values { get; }
    public List<Figure> Cells { get; } = new();
    public double Place { get; set; }
    internal double CellX(int column) => Body.X - Body.W / 2 + _grid.Across(column);

    /// <summary>A sign in a circle beside it: what happens to it is never told by a colour alone.</summary>
    public Figure Sign(double at, double? until, string? icon, string tone, string? text = null)
    {
        double d = _grid.Fit.Size * 1.18, aside = Body.W / 2 + _grid.Fit.Signs * 0.55;
        _sign?.Hide(at, 0.2);
        var f = _grid.Sheet.Box(_grid.SignsRight ? Body.X + aside : Body.X - aside, Body.Y, d, d, text ?? "", tone, "none", "on-" + tone, d * 0.62).On(Body);
        (f.Shape, f.Pad, f.Font, f.Layer, f.Name) = ("circle", 1, "bold", 3, $"sign {icon ?? text} {Body.Name}");
        if (icon is not null) (f.Icon, f.IconAt, f.IconSize) = (icon, "only", d * 0.62);
        f.Show(at, "pop", 0.3);
        if (until is { } end) f.Hide(end, 0.25);
        _sign = f;
        return f;
    }

    public void NoSign(double at) { _sign?.Hide(at, 0.25); _sign = null; }

    /// <summary>All of it is tinted; none: it is plain again.</summary>
    public void Tint(double at, string? tone, double seconds = 0.3) => Body.Paint(at, tone is null ? "none" : tone + "-soft", tone ?? "none", seconds: seconds);

    /// <summary>One cell is marked with a frame.</summary>
    public Figure Mark(int c, double at, double? until, string tone = "accent")
    {
        var f = _grid.Sheet.Box(CellX(c), Body.Y, _grid.Fit.Widths[c] - 5, _grid.Fit.Row - 8, "", tone + "-soft", tone).On(Body);
        (f.Corner, f.Layer, f.Thick, f.Name) = (6, 1, 2.5, $"mark {Body.Name},{_grid.Heads[c].Name}");
        f.Show(at, "fade", 0.3);
        if (until is { } end) f.Hide(end);
        return f;
    }

    /// <summary>A cell holds something else from then on.</summary>
    public void Become(int c, double at, Datum now)
    {
        Cells[c].Hide(at, 0.25);
        Values[c] = now;
        Cells[c] = _grid.Cell(this, c, now);
        Cells[c].Show(at + 0.15, "pop", 0.35);
    }

    public void Go(double at, double place, double seconds = 0.6, double arc = 0)
    {
        if (Math.Abs(place - Place) < 1e-6) return;
        Body.Move(at, y: _grid.Y(place), seconds: seconds, arc: arc);
        Place = place;
    }
}

/// <summary>Code that is typed, and when its keys are heard.</summary>
internal sealed class TypedKeys
{
    public List<double> Keys { get; } = new();
    public List<(double At, KeyKind Kind)> OtherKeys { get; } = new();

    /// <summary>Types lines one after another in so many seconds, and says when the last letter is there.</summary>
    public double Type(IReadOnlyList<Figure> lines, double at, double seconds)
    {
        double letters = Math.Max(1, lines.Sum(l => l.Text.Trim().Length)), t = at, last = double.MinValue;
        foreach (var line in lines)
        {
            string text = line.Text;
            double takes = seconds * text.Trim().Length / letters;
            line.Show(t, "type", Math.Max(0.05, takes));
            for (int k = 0; k < text.Length; k++)
            {
                double when = t + takes * (k + 1) / text.Length;
                if (when - last < 0.07) continue;
                last = when;
                if (text[k] == ' ') OtherKeys.Add((when, KeyKind.Space)); else Keys.Add(when);
            }
            t += takes;
        }
        OtherKeys.Add((t + 0.12, KeyKind.Enter));
        return t;
    }
}

public sealed partial class TableFamily
{
    /// <summary>The most rows of a table that are read at once.</summary>
    internal const int MostRows = 8;

    private static (FigureSheet Sheet, double W, double H) Board(PlanInput input) => input.Tall ? (new FigureSheet(950, 1120), 950, 1120) : (new FigureSheet(1600, 780), 1600, 780);

    /// <summary>Words under everything, which change with the steps.</summary>
    private static Figure NoteLine(FigureSheet sheet, double w, double y, double size = 28)
    {
        var f = sheet.Label(w / 2, y, w - 40, "", size, "ink", "center", "regular", 2);
        (f.Name, f.Marks) = ("note", false);
        return f;
    }

    /// <summary>When the stages come that a scene works out itself, with the author's moments where they are given.</summary>
    private static double[] Stages(TableScene v, PlanInput input, IReadOnlyList<double> takes, double start = 1.0) =>
        input.Steps(takes.Select((_, k) => k < v.Steps.Count ? v.Steps[k].At : null).ToList(), takes, 1, start);

    private static string NoteOf(TableScene v, int stage, string own) => stage < v.Steps.Count && v.Steps[stage].Note is { } note ? note : own;

    private static string Rows(double n) => $"{NumberStyle.Plain.Write(n, 0)} row{(n == 1 ? "" : "s")}";

    /// <summary>How long a text is typed: it is there before the second sentence starts.</summary>
    private static double TypeFor(PlanInput input, int letters) => Math.Clamp(Math.Min(letters * 0.045, input.Sentences.Count > 1 ? input.Sentences[1] - 0.6 : 4), 0.3, 4);

    private static IReadOnlyList<GridHead> HeadsOf(DataTable t, Func<int, bool> right, ISet<int>? sorted = null, bool types = true) =>
        t.Columns.Select((c, i) => new GridHead(c.Name, types && t.Columns.Any(x => x.Type is not null || x.Links is not null) ? Under(c) : null, c.Key, c.Links is not null && !c.Key, right(i), sorted?.Contains(i) == true)).ToList();

    private static string Under(DataColumn c) => string.Join(" ", new[] { c.Type, c.Links is { } l ? "→ " + (l.Contains('.') ? l[..l.LastIndexOf('.')] : l) : null }.Where(x => x is { Length: > 0 }));

    // ------------------------------------------------------------------ rows that come, change and go

    private static FigurePlan PlanRows(TableScene v, PlanInput input)
    {
        var story = TableStory.Follow(v);
        var (sheet, w, h) = Board(input);
        int n = story.Tables.Count;
        bool runs = v.Steps.Any(s => s.Run is not null), notes = v.Steps.Any(s => s.Note is { Length: > 0 }) || runs;
        double top = runs ? 92 : 6, bottom = h - (notes ? 92 : 0);
        var keys = new TypedKeys();

        // Every table is as large as it ever gets.
        double gap = 84;
        var asked = story.Tables.Select((t, i) =>
        {
            var ever = story.Ever(i).ToList();
            var sorted = story.Steps.Where(s => s.Table == i && s.Sorted is not null).Select(s => s.Sorted!.Value.Column).ToHashSet();
            bool Right(int c) => ever.Select(r => r[c]).Where(x => !x.IsNull).ToList() is { Count: > 0 } all && all.All(x => x.Kind == DatumKind.Number);
            return (Heads: HeadsOf(t, Right, sorted), Rows: (IReadOnlyList<IReadOnlyList<Datum>>)ever, Most: (double)story.Most(i));
        }).ToList();
        bool under = input.Tall && n > 1;
        bool titled = story.Tables.Any(t => t.Name.Length > 0);
        double each = under ? (bottom - top - (n - 1) * 34) / n : bottom - top;
        double Room(double size) => under ? w - GridFit.SignsOf(size) * 2 : w - (n - 1) * gap - n * GridFit.SignsOf(size) - 20;
        double Size(double most) => under ? asked.Min(a => GridFit.One(a.Heads, a.Rows, a.Most, Room(most), each - (titled ? GridFit.Title(most) : 0), most).Size) : GridFit.Share(asked, Room(most), each - (titled ? GridFit.Title(most) : 0), most)[0].Size;
        double largest = n == 1 ? 36 : 32, size = Size(Size(largest));
        var fits = under ? asked.Select(a => GridFit.One(a.Heads, a.Rows, a.Most, Room(size), each, size)).ToList() : GridFit.Share(asked, Room(size), each, size).ToList();
        double wide = under ? 0 : fits.Sum(f => f.Width + f.Signs) + (n - 1) * gap, x = (w - wide) / 2;
        var grids = new List<Grid>();
        double all = under ? 0 : Enumerable.Range(0, n).Max(i => fits[i].Head + 4 + story.Most(i) * fits[i].Row) + (titled ? GridFit.Title(size) : 0), y = under ? top : top + Math.Max(0, Math.Min(90, (bottom - top - all) / 2));
        for (int i = 0; i < n; i++)
        {
            double left = under ? (w - fits[i].Width + fits[i].Signs) / 2 : x + fits[i].Signs;
            grids.Add(new Grid(sheet, story.Tables[i].Name.Length > 0 ? story.Tables[i].Name : "table", left, y, fits[i], asked[i].Heads, story.Tables[i].Name));
            if (under) y = grids[^1].Bottom(story.Most(i)) + 34; else x += fits[i].Width + fits[i].Signs + gap;
        }

        // The rows at the start: together, one after another, or one with each sentence.
        int count = story.Start.Sum(t => t.Count), first = 1, k = 0;
        double[] come = v.Arrive == TableArrival.Sentences ? input.Steps(new Moment?[count], null, 1, 0.6, 0.6) : Enumerable.Range(0, count).Select(i => v.Arrive == TableArrival.OneByOne ? 0.4 + i * 0.4 : 0).ToArray();
        if (v.Arrive == TableArrival.Sentences) first += count;
        for (int i = 0; i < n; i++)
            for (int r = 0; r < story.Start[i].Count; r++, k++)
            {
                var row = grids[i].Row(story.Start[i][r].Id.ToString(System.Globalization.CultureInfo.InvariantCulture), story.Start[i][r].Cells, r);
                if (come[k] > 0) row.Body.Show(come[k], "left", 0.4);
            }
        double ready = count > 0 ? come.Max() + (v.Arrive == TableArrival.Together ? 0 : 0.6) : 0;

        // A statement is typed in a bar over the tables.
        double barSize = input.Tall ? 25 : 28;
        if (runs)
        {
            var bar = sheet.Area(0, 6, w, 62, "", "window", "line");
            (bar.Corner, bar.Shadow, bar.Name) = (12, true, "statement");
        }
        Figure? typed = null;
        var note = notes ? NoteLine(sheet, w, h - 44) : null;
        double Typing(TableStep s) => s.Run is { } text ? Math.Clamp(text.Length * 0.045, 0.6, 3) + 0.3 : 0;
        double Takes(int i)
        {
            var s = story.Steps[i];
            return Typing(v.Steps[i]) + (s.Deleted.Count > 0 ? 1.9 : s.Sorted is not null ? 1.3 : 0.9);
        }
        var times = input.Steps(v.Steps.Select(s => s.At).ToList(), Enumerable.Range(0, v.Steps.Count).Select(Takes).ToList(), first, Math.Max(1.0, ready + 0.6));
        double end = ready;
        for (int i = 0; i < story.Steps.Count; i++)
        {
            var step = v.Steps[i];
            var did = story.Steps[i];
            double t = times[i];
            double? until = i + 1 < times.Length ? times[i + 1] : null;
            var grid = grids[did.Table];
            GridRow Of(int id) => grid.Rows[id.ToString(System.Globalization.CultureInfo.InvariantCulture)];
            if (step.Run is { } text)
            {
                typed?.Hide(t - 0.05, 0.15);
                string line = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
                typed = sheet.Code(26, 37, w - 52, line, "sql", Math.Min(barSize, (w - 52) / (line.Length * FigureKit.CodeLetter)));
                (typed.Ink, typed.Layer, typed.Name) = ("#E2E8F0", 2, "statement " + (i + 1));
                keys.Type(new[] { typed }, t, Typing(step) - 0.3);
                t += Typing(step);
            }
            string said = step.Note ?? did.Answer ?? "";
            if (note is not null && said != note.LastText) note.Say(step.Note is null ? t + 0.3 : times[i], said);
            var after = did.After[did.Table];
            foreach (int id in did.Deleted)
            {
                var row = Of(id);
                row.Tint(t, "bad");
                row.Sign(t, null, "minus", "bad");
                row.Body.Hide(t + 1.1, 0.4);
            }
            double settle = did.Deleted.Count > 0 ? t + 1.35 : t;
            for (int r = 0; r < after.Count; r++)
            {
                var line = after[r];
                if (did.Added.Contains(line.Id))
                {
                    var row = grid.Row(line.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), line.Cells, r);
                    row.Body.Show(t, "left", 0.45);
                    row.Tint(t, "good", 0.01);
                    row.Sign(t + 0.15, until, "plus", "good");
                    if (until is { } done) row.Tint(done, null);
                }
                else Of(line.Id).Go(settle, r, did.Sorted is not null ? 0.9 : 0.5);
            }
            foreach (var (id, column, _, now) in did.Changed)
            {
                var row = Of(id);
                row.Mark(column, t, until, "warn");
                row.Become(column, t + 0.15, now);
            }
            foreach (int id in did.Changed.Select(c => c.Id).Distinct()) Of(id).Sign(t, until, "pencil", "warn");
            if (did.Sorted is var (by, down)) grid.Sorted(by, down, t, until);
            foreach (var (id, column) in did.Marks)
            {
                if (id is { } one && column is { } c) Of(one).Mark(c, t, until);
                else if (column is { } whole) grid.Column(whole, after.Count, t, until);
                else if (id is { } row) { Of(row).Tint(t, "accent"); if (until is { } done) Of(row).Tint(done, null); }
            }
            end = Math.Max(end, times[i] + Takes(i));
        }
        return new FigurePlan(sheet) { Steps = v.Arrive == TableArrival.Sentences ? come.Concat(times).ToList() : times, Keys = keys.Keys, OtherKeys = keys.OtherKeys, End = end };
    }
}
