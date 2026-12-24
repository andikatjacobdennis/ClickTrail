using System.Globalization;
using ClickTrail.Core.Model;
using ClickTrail.Core.Privacy;
using ClickTrail.Core.Settings;

namespace ClickTrail.Core.Text;

/// <summary>The place of a cell in a table: row and column from 1 (row 0 is the line with the headings), and the column's heading.</summary>
public sealed record TableCell(int Row, int Column, string? Heading)
{
    /// <summary>"row 3, column Amount", or "row 3, column 2" when the column has no heading.</summary>
    public string Words => In(LanguageWords.English);

    public string In(LanguageWords words)
    {
        string column = UntrustedText.SingleLine(Heading, 60) is { Length: > 0 } heading ? heading : Column.ToString(CultureInfo.InvariantCulture);
        return Row <= 0 ? words.T($"the heading of column {column}") : words.T($"row {Row}, column {column}");
    }
}

/// <summary>
/// Finds the row and the column of a click in a table that says nothing about itself, from what is on the screen: where
/// its lines of words stand, or the measures its user has given. Rows are counted from the first one that shows.
/// </summary>
public static class TableReader
{
    /// <summary>
    /// The cell under a click; null when the table's words do not show where its rows are. All places are in the
    /// screenshot's pixels.
    /// </summary>
    /// <param name="scale">Screenshot pixels for each screen pixel: the user's measures are in screen pixels.</param>
    public static TableCell? CellAt(PixelRect table, PixelPoint click, TableNaming naming, IReadOnlyList<OcrLine> words, double scale = 1)
    {
        if (table.IsEmpty || !table.Contains(click)) return null;
        var lines = Lines(words, table);
        double headings = naming.Headings * scale, row = naming.Rows * scale;

        // The headings are the first line of words, unless the user has said how high their line is.
        var top = lines.Count > 0 && (headings <= 0 || lines[0].Middle < table.Y + headings) ? lines[0] : null;
        var rows = top is null ? lines : lines.Skip(1).ToList();
        if (row <= 0) row = Apart(rows.Count > 1 ? rows : lines) ?? 0;
        if (row <= 0) return null;
        if (headings <= 0) headings = top is null ? 0 : rows.Count > 0 && rows[0].Middle - top.Middle < 1.8 * row ? rows[0].Middle - row / 2 - table.Y : top.Middle + row / 2 - table.Y;

        double down = click.Y - table.Y - headings;
        int number = down < 0 ? 0 : (int)Math.Floor(down / row) + 1;
        return Column(table, click, naming, scale, top, rows) is var (column, heading) ? new TableCell(number, column, heading) : null;
    }

    /// <summary>How much of the table has to be read for a click: from its top to a little below the click, over its whole width.</summary>
    public static PixelRect AreaFor(PixelRect table, PixelPoint click) =>
        new(table.X, table.Y, table.Width, Math.Min(table.Height, Math.Max(click.Y - table.Y + 80, 200)));

    private static (int Number, string? Heading)? Column(PixelRect table, PixelPoint click, TableNaming naming, double scale, TextLine? top, IReadOnlyList<TextLine> rows)
    {
        if (naming.Columns.Count > 0)
        {
            double left = table.X;
            for (int i = 0; i < naming.Columns.Count; i++)
            {
                left += naming.Columns[i].Width * scale;
                if (click.X < left) return (i + 1, naming.Columns[i].Name);
            }
            return (naming.Columns.Count + 1, null);
        }
        if (top is null || top.Parts.Count == 0) return (1, null);
        // What stands in the column says more about where it is than the click: numbers stand under the right end of their heading.
        double from = click.X, to = click.X;
        foreach (var part in rows.SelectMany(r => r.Parts).Where(p => click.X >= p.Left - 2 && click.X <= p.Right + 2)) (from, to) = (Math.Min(from, part.Left), Math.Max(to, part.Right));
        int best = 0;
        double closest = double.MaxValue;
        for (int i = 0; i < top.Parts.Count; i++)
        {
            var part = top.Parts[i];
            double over = Math.Min(to, part.Right) - Math.Max(from, part.Left), gap = over >= 0 ? -over : Math.Max(part.Left - to, from - part.Right);
            // Right over or under the click wins, whatever else the words of the column reach.
            if (click.X >= part.Left && click.X <= part.Right) gap = double.MinValue;
            if (gap < closest) (closest, best) = (gap, i);
        }
        return (best + 1, top.Parts[best].Text);
    }

    /// <summary>Words that stand together: the text of one cell or one heading.</summary>
    private sealed record Part(double Left, double Right, string Text);

    private sealed record TextLine(double Middle, IReadOnlyList<Part> Parts);

    /// <summary>The words of a table by the line they stand in, from the top. A recogniser may cut a table's line into several.</summary>
    private static List<TextLine> Lines(IReadOnlyList<OcrLine> words, PixelRect table)
    {
        var all = words.SelectMany(l => l.Words).Where(w => !w.Bounds.Intersect(table).IsEmpty && !string.IsNullOrWhiteSpace(w.Text)).ToList();
        if (all.Count == 0) return new List<TextLine>();
        double height = Median(all.Select(w => (double)w.Bounds.Height));
        var lines = new List<(double Middle, List<OcrWord> Words)>();
        foreach (var word in all.OrderBy(w => w.Bounds.Y + w.Bounds.Height / 2.0))
        {
            double middle = word.Bounds.Y + word.Bounds.Height / 2.0;
            if (lines.Count > 0 && middle - lines[^1].Middle < 0.6 * height) lines[^1].Words.Add(word);
            else lines.Add((middle, new List<OcrWord> { word }));
        }
        return lines.Select(l => new TextLine(Median(l.Words.Select(w => w.Bounds.Y + w.Bounds.Height / 2.0)), Parts(l.Words, height))).ToList();
    }

    private static List<Part> Parts(IEnumerable<OcrWord> words, double height)
    {
        var parts = new List<Part>();
        foreach (var word in words.OrderBy(w => w.Bounds.X))
        {
            if (parts.Count > 0 && word.Bounds.X - parts[^1].Right <= 0.8 * height) parts[^1] = new Part(parts[^1].Left, Math.Max(parts[^1].Right, word.Bounds.Right), parts[^1].Text + " " + word.Text);
            else parts.Add(new Part(word.Bounds.X, word.Bounds.Right, word.Text));
        }
        return parts;
    }

    /// <summary>How far the lines are apart: the usual distance, where an empty row between two of them counts as two.</summary>
    private static double? Apart(IReadOnlyList<TextLine> lines)
    {
        if (lines.Count < 2) return null;
        var gaps = lines.Zip(lines.Skip(1), (a, b) => b.Middle - a.Middle).OrderBy(g => g).ToList();
        // Empty rows make some gaps larger, never smaller: the smaller half of the gaps is the distance of two rows.
        double one = Median(gaps.Take((gaps.Count + 1) / 2));
        // Then each gap is so many rows, which gives the distance more exactly.
        double rows = gaps.Sum(g => Math.Max(1, Math.Round(g / one)));
        return gaps.Sum() / rows;
    }

    private static double Median(IEnumerable<double> values)
    {
        var sorted = values.OrderBy(v => v).ToList();
        return sorted.Count == 0 ? 0 : sorted.Count % 2 == 1 ? sorted[sorted.Count / 2] : (sorted[sorted.Count / 2 - 1] + sorted[sorted.Count / 2]) / 2;
    }
}
