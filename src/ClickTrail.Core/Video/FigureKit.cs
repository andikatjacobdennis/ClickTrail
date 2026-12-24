namespace ClickTrail.Core.Video;

/// <summary>Groups of figures that several kinds of scene are built from: a window of code, a table, a line where commands are typed.</summary>
public static class FigureKit
{
    /// <summary>How wide a letter of the code font is, as a share of its size.</summary>
    public const double CodeLetter = 0.586;
    /// <summary>About how wide a letter of ordinary words is.</summary>
    public const double Letter = 0.52;
    public const double CodeLine = 1.45;

    /// <summary>About how wide words are, for placing things beside them (they are fitted when they are painted).</summary>
    public static double WidthOf(string text, double size, bool code = false) => (code ? text : MathInText.Shown(text)).Length * size * (code ? CodeLetter : Letter);

    /// <summary>A dark window with lines of code (or of any text), all in one size that fits it.</summary>
    /// <param name="most">The most lines it has to show at once, when lines come later; the lines given without it.</param>
    public static CodePanel CodeWindow(this FigureSheet sheet, double left, double top, double w, double h, IReadOnlyList<string> lines, string? language,
        string? title = null, double size = 26, bool numbers = true, int? most = null, int longest = 0)
    {
        double bar = title is null ? 0 : 42, pad = 20;
        int count = Math.Max(1, most ?? lines.Count), wide = Math.Max(longest, lines.Select(l => l.Length).DefaultIfEmpty(1).Max());
        double digits = numbers ? count.ToString(System.Globalization.CultureInfo.InvariantCulture).Length + 1.6 : 0;
        double fit = Math.Min(size, Math.Min((w - pad * 2) / ((wide + digits) * CodeLetter), (h - bar - pad * 1.4) / (count * CodeLine)));
        fit = Math.Max(8, fit);
        var window = sheet.Area(left, top, w, h, "", "window", "line");
        (window.Corner, window.Shadow, window.Clips, window.Name) = (14, true, true, "window");
        Figure? heading = null;
        if (title is not null)
        {
            var band = sheet.Area(left, top, w, bar, "", "#1E293B", "none").On(window);
            band.Corner = 0;
            heading = sheet.Label(left + pad, top + bar / 2, w - pad * 2 - 60, title, 20, "#CBD5E1", "left", "semibold").On(window);
            for (int i = 0; i < 3; i++)
            {
                var dot = sheet.Box(left + w - 24 - i * 22, top + bar / 2, 11, 11, "", "#475569", "none").On(window);
                dot.Shape = "circle";
            }
        }
        var panel = new CodePanel(sheet, window, heading, left + pad + digits * fit * CodeLetter, top + bar + pad * 0.7, w - pad * 2 - digits * fit * CodeLetter, fit, language, numbers, left + pad);
        for (int i = 0; i < lines.Count; i++) panel.Add(lines[i]);
        return panel;
    }

    /// <summary>A table: a band of headings, then rows; each row is a figure of its own that its cells stand on.</summary>
    /// <param name="widths">Each column's share of the width; even without them.</param>
    public static TablePanel Table(this FigureSheet sheet, double left, double top, double w, IReadOnlyList<string> columns, IReadOnlyList<IReadOnlyList<string>> rows,
        double rowHeight = 52, double size = 24, IReadOnlyList<double>? widths = null, string? title = null)
    {
        double all = widths?.Sum() ?? columns.Count;
        var spans = new List<(double Left, double Width)>();
        double x = left;
        for (int c = 0; c < columns.Count; c++)
        {
            double one = w * (widths is null ? 1 : widths[c]) / all;
            spans.Add((x, one));
            x += one;
        }
        Figure? name = null;
        if (title is not null)
        {
            name = sheet.Label(left, top + size * 0.8, w, title, size * 1.05, "ink", "left", "bold");
            top += size * 1.9;
        }
        var head = sheet.Area(left, top, w, rowHeight, "", "head", "none");
        head.Corner = 8;
        var made = new TablePanel(sheet, head, name, left, top, w, rowHeight, size, spans);
        for (int c = 0; c < columns.Count; c++)
        {
            var label = sheet.Area(spans[c].Left, top, spans[c].Width, rowHeight, columns[c], "none", "none", "ink", size * 0.92).On(head);
            (label.Shape, label.Font) = ("none", "semibold");
            made.Headings.Add(label);
        }
        foreach (var row in rows) made.Add(row);
        return made;
    }

    /// <summary>A bar where commands are typed, one at a time, with a prompt.</summary>
    public static CommandLine Commands(this FigureSheet sheet, double left, double top, double w, double h = 62, string prompt = "$", double size = 28) => new(sheet, left, top, w, h, prompt, size);
}

/// <summary>A window with lines of code; each line can be lit, stepped back, changed or opened up for a new one.</summary>
public sealed class CodePanel
{
    private readonly FigureSheet _sheet;
    private readonly string? _language;
    private readonly bool _numbers;
    private readonly double _numberLeft;

    internal CodePanel(FigureSheet sheet, Figure window, Figure? title, double left, double top, double w, double size, string? language, bool numbers, double numberLeft) =>
        (_sheet, Window, Title, Left, Top, Width, Size, _language, _numbers, _numberLeft) = (sheet, window, title, left, top, w, size, language, numbers, numberLeft);

    public Figure Window { get; }
    public Figure? Title { get; }
    /// <summary>Where the code starts, and how wide it may be.</summary>
    public double Left { get; }
    public double Top { get; }
    public double Width { get; }
    public double Size { get; }
    public double LineHeight => Size * FigureKit.CodeLine;
    public double Letter => Size * FigureKit.CodeLetter;
    public List<Figure> Lines { get; } = new();
    public List<Figure> Numbers { get; } = new();

    /// <summary>The middle of a line (from 0) up and down, and of a letter in it.</summary>
    public double Y(int line) => Top + (line + 0.5) * LineHeight;
    public double X(int letter) => Left + letter * Letter;

    public Figure Add(string text)
    {
        int k = Lines.Count;
        var f = _sheet.Code(Left, Y(k), Width, text, _language, Size).On(Window);
        (f.Ink, f.Layer, f.H) = ("#E2E8F0", 2, LineHeight);
        f.Name = "line " + (k + 1);
        Lines.Add(f);
        if (_numbers)
        {
            var n = _sheet.Label(_numberLeft, Y(k), Left - _numberLeft - Size * 0.8, (k + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), Size * 0.82, "#8492A6", "left", "code").On(Window);
            (n.Align, n.Layer) = ("right", 2);
            Numbers.Add(n);
        }
        return f;
    }

    /// <summary>
    /// A band of light behind lines (from 0) for a while. Lines that are <paramref name="tinted"/> already get a line
    /// around them instead: a second tint would make their words hard to read.
    /// </summary>
    public Figure Mark(int from, int to, double at, double? until = null, string colour = "accent", bool tinted = false)
    {
        double top = Y(from) - LineHeight / 2, high = (to - from + 1) * LineHeight;
        var band = _sheet.Area(Window.X - Window.W / 2, top, Window.W, high, "", colour).On(Window);
        // Light enough that every colour of the code still reads on it.
        (band.Corner, band.Edge, band.Opacity, band.Layer, band.Name) = (0, "none", 0.16, 1, $"mark {from + 1}-{to + 1}");
        if (tinted) (band.Fill, band.Edge, band.Thick, band.Opacity) = ("none", colour, 2, 0.9);
        band.Show(at, "fade", 0.3);
        var bar = _sheet.Area(Window.X - Window.W / 2, top, 6, high, "", colour, "none").On(Window);
        (bar.Corner, bar.Layer) = (0, 1);
        bar.Show(at, "fade", 0.3);
        if (until is { } end) { band.Hide(end); bar.Hide(end); }
        return band;
    }
}

/// <summary>A table whose rows can move, come, go and be marked.</summary>
public sealed class TablePanel
{
    private readonly FigureSheet _sheet;
    private readonly double _size;

    internal TablePanel(FigureSheet sheet, Figure head, Figure? title, double left, double top, double w, double rowHeight, double size, List<(double Left, double Width)> columns) =>
        (_sheet, Head, Title, Left, Top, Width, RowHeight, _size, Columns) = (sheet, head, title, left, top, w, rowHeight, size, columns);

    public Figure Head { get; }
    public Figure? Title { get; }
    public double Left { get; }
    public double Top { get; }
    public double Width { get; }
    public double RowHeight { get; }
    public IReadOnlyList<(double Left, double Width)> Columns { get; }
    public List<Figure> Headings { get; } = new();
    public List<Figure> Rows { get; } = new();
    public List<List<Figure>> Cells { get; } = new();
    public double Bottom => Top + RowHeight * (Rows.Count + 1);

    /// <summary>The middle of row <paramref name="k"/>'s place (from 0) up and down.</summary>
    public double Y(int k) => Top + RowHeight * (k + 1.5);

    /// <summary>A row at the end (or at a place of its own).</summary>
    public Figure Add(IReadOnlyList<string> cells, int? place = null)
    {
        double y = Y(place ?? Rows.Count);
        var row = _sheet.Box(Left + Width / 2, y, Width, RowHeight, "", "none", "none");
        (row.Corner, row.Name) = (4, "row " + (Rows.Count + 1));
        var line = _sheet.Line(Left, y + RowHeight / 2, Left + Width, y + RowHeight / 2, "line", 1).On(row);
        line.Opacity = 0.55;
        var made = new List<Figure>();
        for (int c = 0; c < Columns.Count; c++)
        {
            string text = c < cells.Count ? cells[c] : "";
            var cell = _sheet.Box(Columns[c].Left + Columns[c].Width / 2, y, Columns[c].Width - 6, RowHeight - 6, text, "none", "none", "ink", _size).On(row);
            (cell.Corner, cell.Name, cell.Layer) = (6, $"cell {Rows.Count + 1},{c + 1}", 1);
            made.Add(cell);
        }
        Rows.Add(row);
        Cells.Add(made);
        return row;
    }
}

/// <summary>A bar where commands are typed: each takes the place of the one before.</summary>
public sealed class CommandLine
{
    private readonly FigureSheet _sheet;
    private readonly double _left, _y, _w, _size;
    private Figure? _now;

    internal CommandLine(FigureSheet sheet, double left, double top, double w, double h, string prompt, double size)
    {
        (_sheet, _size, _y) = (sheet, size, top + h / 2);
        Bar = sheet.Area(left, top, w, h, "", "window", "line");
        (Bar.Corner, Bar.Shadow, Bar.Name) = (12, true, "commands");
        var sign = sheet.Label(left + 22, _y, size * 1.2, prompt, size, "#4ADE80", "left", "code").On(Bar);
        sign.Layer = 1;
        _left = left + 22 + size * (0.9 + 0.586 * Math.Max(0, prompt.Length - 1));
        _w = left + w - 16 - _left;
    }

    public Figure Bar { get; }
    public List<double> Keys { get; } = new();
    public List<(double At, KeyKind Kind)> OtherKeys { get; } = new();

    /// <summary>Types a command and says when it is done (Enter pressed).</summary>
    public double Type(double at, string command, double perLetter = 0.045)
    {
        double seconds = Math.Clamp(command.Length * perLetter, 0.3, 2.4);
        _now?.Hide(at - 0.05, 0.15);
        double size = Math.Min(_size, _w / Math.Max(1, (command.Length + 1) * FigureKit.CodeLetter));
        _now = _sheet.Code(_left, _y, _w, command, "", size).On(Bar);
        (_now.Ink, _now.Layer, _now.Name) = ("#E2E8F0", 1, "command " + command);
        _now.Show(at, "type", seconds);
        for (int k = 0; k < command.Length; k++)
        {
            double when = at + seconds * k / command.Length;
            if (command[k] == ' ') OtherKeys.Add((when, KeyKind.Space)); else Keys.Add(when);
        }
        OtherKeys.Add((at + seconds + 0.12, KeyKind.Enter));
        return at + seconds + 0.2;
    }
}
