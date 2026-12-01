using ClickTrail.Core.Model;
using ClickTrail.Core.Privacy;

namespace ClickTrail.Core.Text;

/// <summary>Helpers for names that come from outside the accessibility tree: web addresses and text read from the screen.</summary>
public static class ScreenText
{
    /// <summary>
    /// A browser address as it is shown, made safe to keep: only web addresses (no search words being typed),
    /// without the query and fragment unless <paramref name="full"/> (they often hold personal data or tokens).
    /// </summary>
    public static string? CleanAddress(string? value, bool full)
    {
        var v = value?.Trim();
        if (string.IsNullOrEmpty(v) || v.Length > 2048 || v.Contains(' ')) return null;
        bool scheme = v.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || v.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
        if (!scheme)
        {
            // Browsers often hide the scheme ("example.com/page"); anything else (a search term) is not an address.
            int slash = v.IndexOf('/');
            var host = slash < 0 ? v : v[..slash];
            if (!host.Contains('.') || host.StartsWith('.') || host.EndsWith('.') || host.Any(c => !(char.IsLetterOrDigit(c) || c is '.' or '-' or ':')))
                return null;
        }
        if (!full)
        {
            int cut = v.IndexOfAny(new[] { '?', '#' });
            if (cut >= 0) v = v[..cut];
        }
        return v;
    }

    /// <summary>
    /// The words under (or nearest to) a click in recognised text: the whole line when it is short (a button caption,
    /// a menu entry), otherwise the nearest word. Null when nothing is within reach.
    /// </summary>
    public static string? NameAt(IReadOnlyList<OcrLine> lines, PixelPoint click, int reach = 40)
    {
        (OcrLine Line, OcrWord Word, double Distance)? best = null;
        foreach (var line in lines)
        foreach (var word in line.Words)
        {
            var b = word.Bounds;
            double dx = click.X < b.X ? b.X - click.X : click.X >= b.Right ? click.X - b.Right + 1 : 0;
            double dy = click.Y < b.Y ? b.Y - click.Y : click.Y >= b.Bottom ? click.Y - b.Bottom + 1 : 0;
            double d = Math.Sqrt(dx * dx + dy * dy);
            if (d <= reach && (best is null || d < best.Value.Distance)) best = (line, word, d);
        }
        if (best is not { } hit) return null;
        // Words of the same line close to the hit word (a caption is a group of nearby words, not the whole row).
        var words = hit.Line.Words.OrderBy(w => w.Bounds.X).ToList();
        int at = words.IndexOf(hit.Word);
        int gap = Math.Max(12, hit.Word.Bounds.Height);
        int from = at, to = at;
        while (from > 0 && words[from].Bounds.X - words[from - 1].Bounds.Right <= gap) from--;
        while (to < words.Count - 1 && words[to + 1].Bounds.X - words[to].Bounds.Right <= gap) to++;
        var phrase = string.Join(" ", words.Skip(from).Take(to - from + 1).Select(w => w.Text)).Trim();
        if (phrase.Length > 40 || to - from + 1 > 5) phrase = hit.Word.Text; // long text is not a caption: just the word
        return UntrustedText.SingleLine(phrase, 60) is { Length: > 0 } name ? name : null;
    }
}
