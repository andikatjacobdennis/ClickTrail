using System.Text;
using ClickTrail.Core.Privacy;

namespace ClickTrail.Core.Recording;

/// <summary>
/// Puts words that were read from the picture of a terminal screen back into its rows and columns. All letters are
/// equally wide there, so the place of a word says in which column it begins.
/// </summary>
public static class TextGrid
{
    private const int MostColumns = 400, MostRows = 200;

    /// <summary>The text with its columns; empty when there are no words.</summary>
    public static string Of(IEnumerable<OcrLine> lines)
    {
        var words = lines.SelectMany(l => l.Words).Where(w => w.Text.Trim().Length > 0 && w.Bounds is { Width: > 0, Height: > 0 }).ToList();
        if (words.Count == 0) return "";
        var rows = RowsOf(words);
        double left = words.Min(w => w.Bounds.X), wide = LetterWidth(words, left);
        var text = new StringBuilder();
        int at = 0;
        foreach (var (row, inRow) in rows)
        {
            for (; at < row && at < MostRows; at++) text.Append('\n');
            if (at >= MostRows) break;
            int column = 0;
            foreach (var word in inRow.OrderBy(w => w.Bounds.X))
            {
                int begins = (int)Math.Clamp(Math.Round((word.Bounds.X - left) / wide), 0, MostColumns);
                if (column > 0) begins = Math.Max(begins, column + 1);   // two words never run into each other
                text.Append(' ', begins - column).Append(word.Text);
                column = begins + word.Text.Length;
            }
        }
        return text.ToString();
    }

    /// <summary>Words whose middles are at about the same height stand in one row; an empty row leaves a gap.</summary>
    private static List<(int Row, List<OcrWord> Words)> RowsOf(List<OcrWord> words)
    {
        static double Middle(OcrWord w) => w.Bounds.Y + w.Bounds.Height / 2.0;
        double tall = Median(words.Select(w => (double)w.Bounds.Height));
        var rows = new List<(double Middle, List<OcrWord> Words)>();
        foreach (var word in words.OrderBy(Middle))
        {
            // A dot or a dash is small and may sit high or low; it belongs to the row it is in.
            if (rows.Count > 0 && Middle(word) - rows[^1].Middle < tall * 0.6)
            {
                rows[^1].Words.Add(word);
                rows[^1] = (rows[^1].Words.Average(Middle), rows[^1].Words);
            }
            else rows.Add((Middle(word), new List<OcrWord> { word }));
        }
        var steps = rows.Zip(rows.Skip(1), (a, b) => b.Middle - a.Middle).ToList();
        // The distance of two rows with nothing between them: the usual one of the small ones.
        double pitch = steps.Count == 0 ? tall : Median(steps.Where(s => s < steps.Min() * 1.5));
        var placed = new List<(int, List<OcrWord>)>();
        int row = 0;
        for (int i = 0; i < rows.Count; i++)
        {
            if (i > 0) row += Math.Max(1, (int)Math.Round((rows[i].Middle - rows[i - 1].Middle) / pitch));
            placed.Add((row, rows[i].Words));
        }
        return placed;
    }

    /// <summary>How wide a letter is: first from the words' own widths, then so that the words begin at whole columns.</summary>
    private static double LetterWidth(List<OcrWord> words, double left)
    {
        var longer = words.Where(w => w.Text.Length >= 3).ToList();
        double about = Math.Max(1, Median((longer.Count > 0 ? longer : words).Select(w => w.Bounds.Width / (w.Text.Length - 0.15))));
        var begins = words.Select(w => w.Bounds.X - left).Where(x => x > about / 2).ToList();
        if (begins.Count < 4) return about;
        double best = about, least = double.MaxValue;
        for (double wide = about * 0.93; wide <= about * 1.07; wide += about * 0.0005)
        {
            double off = begins.Sum(x => { double c = x / wide, d = c - Math.Round(c); return d * d; });
            if (off < least) (best, least) = (wide, off);
        }
        return best;
    }

    private static double Median(IEnumerable<double> values)
    {
        var sorted = values.Order().ToList();
        return sorted.Count == 0 ? 1 : sorted[sorted.Count / 2];
    }
}
