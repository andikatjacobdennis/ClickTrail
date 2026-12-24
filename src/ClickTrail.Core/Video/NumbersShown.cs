using System.Globalization;
using System.Text.RegularExpressions;

namespace ClickTrail.Core.Video;

public sealed partial class VideoComposition
{
    /// <summary>
    /// How numbers are written for this video's viewers: as "canvas.numbers" says, else the way of the video's
    /// language ("de" gives 1.234,5 and "en-IN" 12,34,567), else 1,234.5.
    /// </summary>
    public NumberStyle NumbersShown() =>
        string.IsNullOrWhiteSpace(Canvas.Numbers) ? NumbersWritten.Of(Language) ?? NumberStyle.Plain : NumberStyle.Read(Canvas.Numbers) ?? NumberStyle.Plain;
}

/// <summary>Numbers in texts: written the viewer's way, and found when a video writes them in two ways.</summary>
public static partial class NumbersWritten
{
    /// <summary>The way of a language; null for none, or one this computer does not know.</summary>
    public static NumberStyle? Of(string? language)
    {
        if (LanguageCodes.Culture(language) is not { } culture) return null;
        var f = culture.NumberFormat;
        string group = f.NumberGroupSeparator, mark = f.NumberDecimalSeparator;
        if (string.IsNullOrWhiteSpace(group)) group = group.Length == 0 ? "" : "\u00A0";
        // Digits of other scripts (٫ and ٬) go with their own digits; numbers here are written with 0 to 9.
        if (mark is not ("." or ",") || group is not ("" or "." or "," or "\u00A0" or "'" or "’") || group == mark) return NumberStyle.Plain;
        return new(group, mark, f.NumberGroupSizes is [3, 2, ..]);
    }

    /// <summary>The numbers a sentence of ClickTrail's own has the plain way ("1,234.5"), written this way.</summary>
    public static string Restyled(this NumberStyle style, string text) =>
        style == NumberStyle.Plain || text.Length == 0 ? text : Plainly().Replace(text, m =>
        {
            string number = m.Value.Replace(",", "", StringComparison.Ordinal);
            int point = number.IndexOf('.');
            // Only what was grouped is grouped: a year or a port stays as it is.
            if (!m.Value.Contains(',')) return point < 0 ? number : number[..point] + style.Decimal + number[(point + 1)..];
            return double.TryParse(number, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double value) ? style.Write(value, point < 0 ? 0 : number.Length - point - 1) : m.Value;
        });

    [GeneratedRegex(@"(?<![\d.,\p{L}_])(?:\d{1,3}(?:,\d{3})+|\d+)(?:\.\d+)?(?![.,]?\d)(?!\.\d)", RegexOptions.CultureInvariant, Text.PatternTime.Limit)]
    private static partial Regex Plainly();

    /// <summary>
    /// The numbers of a formula written this way: 3.14 as 3,14, and whole numbers of five digits and more in groups. Short
    /// whole numbers stay as they are, as style guides advise.
    /// </summary>
    public static MathRow In(MathRow formula, NumberStyle style)
    {
        MathNode? Of(MathNode? n) => n is null ? null : On(n);
        MathNode On(MathNode n) => n switch
        {
            MathSymbol { Italic: false, Function: false } s when s.Text.Length > 1 && s.Text.All(ch => char.IsAsciiDigit(ch) || ch == '.') && s.Text.Count(ch => ch == '.') <= 1 => s with { Text = Digits(s.Text, style) },
            MathRow r => new MathRow(r.Items.Select(On).ToList()),
            MathScripts s => new MathScripts(On(s.Base), Of(s.Sup), Of(s.Sub)),
            MathFraction f => f with { Top = On(f.Top), Bottom = On(f.Bottom) },
            MathRoot r => new MathRoot(On(r.Body), Of(r.Index)),
            MathBigOperator b => b with { Over = Of(b.Over), Under = Of(b.Under) },
            MathFenced f => f with { Body = On(f.Body) },
            MathMatrix m => m with { Rows = m.Rows.Select(row => (IReadOnlyList<MathNode>)row.Select(On).ToList()).ToList() },
            MathAccent a => a with { Body = On(a.Body), Note = Of(a.Note) },
            MathStyled s => s with { Body = On(s.Body) },
            _ => n,
        };
        return style == NumberStyle.Plain ? formula : new MathRow(formula.Items.Select(On).ToList());
    }

    private static string Digits(string digits, NumberStyle style)
    {
        int point = digits.IndexOf('.');
        string whole = point < 0 ? digits : digits[..point], rest = point < 0 ? "" : style.Decimal + digits[(point + 1)..];
        return (whole.Length < 5 || whole[0] == '0' || !double.TryParse(whole, NumberStyles.None, CultureInfo.InvariantCulture, out double value) || value >= 1e15 ? whole : style.Write(value, 0)) + rest;
    }

    // ------------------------------------------------------------------ two ways in one video

    /// <summary>One way of writing numbers that a text shows for certain.</summary>
    private sealed record Seen(string Way, string Example, int Scene);

    // A number with its groups and its mark; what stands around it may not go on with it (2.0.2, 10.0.0.1, 1,2,3).
    [GeneratedRegex(@"(?<![\p{L}\p{N}_.,/:\\-])(?<n>\d+(?:[.,\u00A0\u202F’']\d+| \d{3}(?=[ \d]*,\d))*)(?<unit> ?%|[ \u00A0\u202F]?(?:[€$£₹]|(?:ms|km|cm|mm|kg|m|s|h|g|l|L|MB|GB|kB)\b))?(?![\p{L}\p{N}_/:\\]|[.,]\d)", RegexOptions.CultureInvariant, Text.PatternTime.Limit)]
    private static partial Regex Written();

    [GeneratedRegex(@"^\d{1,3}(?:,\d{3}){2,}(?:\.\d+)?$|^\d{1,3},\d{3}\.\d+$|^\d{3},\d{3}$")]
    private static partial Regex Comma();
    [GeneratedRegex(@"^\d{1,2}(?:,\d{2})+,\d{3}(?:\.\d+)?$")]
    private static partial Regex Indian();
    [GeneratedRegex(@"^\d{1,3}(?:\.\d{3}){2,}(?:,\d+)?$|^\d{1,3}\.\d{3},\d+$")]
    private static partial Regex Dot();
    [GeneratedRegex(@"^\d{1,3}(?:[ \u00A0\u202F]\d{3})+(?:,\d+)?$")]
    private static partial Regex Space();

    /// <summary>The way a number is written ("comma", "indian", "dot", "space", or only its mark: "point", "mark"); null when it does not say.</summary>
    internal static string? WayOf(string number, bool measured)
    {
        if (Comma().IsMatch(number)) return "comma";
        if (Indian().IsMatch(number)) return "indian";
        if (Dot().IsMatch(number)) return "dot";
        if (Space().IsMatch(number)) return "space";
        // One mark only: 1.234 and 1,234 may be either, 3.5 is a point, and 3,5 is a number only with what it counts (lines 3,5).
        int mark = number.IndexOfAny(new[] { '.', ',' });
        if (mark < 0 || number.LastIndexOfAny(new[] { '.', ',' }) != mark || !number.All(ch => char.IsAsciiDigit(ch) || ch is '.' or ',')) return null;
        int after = number.Length - mark - 1;
        if (after == 3 && mark <= 3 && number[0] != '0') return null;
        return number[mark] == '.' ? "point" : measured && after <= 2 ? "mark" : null;
    }

    /// <summary>Whether two ways can stand in one video: 3.5 goes with 1,234.5 and with 12,34,567, and 3,5 with 1.234,5 and 1 234,5.</summary>
    private static bool Agree(string a, string b)
    {
        if (a == b) return true;
        static string Mark(string way) => way is "dot" or "space" or "mark" ? "," : ".";
        return Mark(a) == Mark(b) && (a is "point" or "mark" || b is "point" or "mark");
    }

    private static string NameOf(NumberStyle style) => style switch
    {
        { Indian: true } => "indian", { Decimal: ",", Group: "." } => "dot", { Decimal: "," } => "space", { Group: "" } => "point", _ => "comma",
    };

    /// <summary>Whether a scene shows numbers ClickTrail writes itself.</summary>
    private static bool Counts(Scene s) => s.Kind is SceneKind.Chart or SceneKind.Plot or SceneKind.Flow || SceneFamilies.Of(s.Kind) is not null
        || Elements.Of(s).Any(e => e.Type is ElementType.Counter or ElementType.Meter);

    /// <summary>
    /// Numbers written in two ways in one video ("1,234.5" and "1.234,5"; "12,34,567" and "1,234,567"), a way that is not
    /// the one ClickTrail writes the numbers of charts and counters in, and units with and without a space ("10 ms", "10ms").
    /// </summary>
    public static IReadOnlyList<ContentNote> Mixed(VideoComposition c)
    {
        var seen = new List<Seen>();
        var units = new Dictionary<string, (Seen? Apart, Seen? Close)>(StringComparer.Ordinal);
        foreach (var (scene, text) in Texts(c))
        {
            try
            {
                foreach (Match m in Written().Matches(text))
                {
                    // A pair in brackets, (1,2), is no number.
                    bool pair = m.Index > 0 && text[m.Index - 1] is '(' or '[' or '{' && m.Index + m.Length < text.Length && text[m.Index + m.Length] is ')' or ']' or '}';
                    if (WayOf(m.Groups["n"].Value, m.Groups["unit"].Success || m.Index > 0 && text[m.Index - 1] is '€' or '$' or '£' or '₹' && !pair) is { } way) seen.Add(new(way, m.Groups["n"].Value, scene));
                }
                foreach (Match m in Units.Written().Matches(text))
                {
                    string unit = m.Groups["unit"].Value;
                    var now = units.GetValueOrDefault(unit);
                    var one = new Seen(unit, m.Value, scene);
                    units[unit] = m.Groups["space"].Length > 0 ? (now.Apart ?? one, now.Close) : (now.Apart, now.Close ?? one);
                }
            }
            catch (RegexMatchTimeoutException) { }
        }
        static string Where(int scene) => scene == 0 ? "the title or description" : "scene " + scene.ToString(CultureInfo.InvariantCulture);
        static string Told(Seen s) => $"\"{s.Example}\" ({Where(s.Scene)})";
        var notes = new List<ContentNote>();
        var most = seen.GroupBy(s => s.Way).OrderByDescending(g => g.Count()).ThenBy(g => g.First().Scene).Select(g => g.First()).ToList();
        // The way that says most of itself comes first: a whole number with groups before a mark alone.
        if (most.FirstOrDefault(a => most.Any(b => !Agree(a.Way, b.Way))) is { } first)
        {
            var other = most.Where(b => !Agree(first.Way, b.Way)).ToList();
            notes.Add(new(other[0].Scene > 0 ? other[0].Scene - 1 : null, "numbers", $"Numbers are written two ways: {Told(first)} and {string.Join(" and ", other.Take(2).Select(Told))}. Choose one way for the whole video."));
        }
        else if (most.Count > 0 && c.Scenes.FindIndex(Counts) is >= 0 and var at && NameOf(c.NumbersShown()) is var own && most.FirstOrDefault(s => !Agree(s.Way, own)) is { } differs)
        {
            string way = differs.Way == "mark" ? "dot" : differs.Way == "point" ? "comma" : differs.Way;
            notes.Add(new(at, "numbers", $"Numbers are written two ways: your words have {Told(differs)}, and the numbers ClickTrail writes in scene {(at + 1).ToString(CultureInfo.InvariantCulture)} look like \"{c.NumbersShown().Write(1234.5, 1)}\". Write \"canvas\": {{ \"numbers\": \"{way}\" }} to have both alike."));
        }
        foreach (var (unit, (apart, close)) in units.OrderBy(u => u.Key, StringComparer.Ordinal))
            if (apart is not null && close is not null)
                notes.Add(new(close.Scene > 0 ? close.Scene - 1 : null, "numbers", $"Units are written two ways: {Told(apart)} and {Told(close)}. With the space it is easier to read, and ClickTrail keeps it narrow and on one line."));
        return notes;
    }

    /// <summary>What viewers read, with the number of its scene (0 for the title and the description); never code, and formulae left out.</summary>
    private static IEnumerable<(int Scene, string Text)> Texts(VideoComposition c)
    {
        IEnumerable<(int, string?)> All()
        {
            yield return (0, c.Title);
            yield return (0, c.Description);
            for (int i = 0; i < c.Scenes.Count; i++)
            {
                var s = c.Scenes[i];
                foreach (var text in new[] { s.Title, s.Rule, s.Subtitle, s.Caption, VoiceMarks.Words(s.Narration), s.Chapter }) yield return (i + 1, text);
                foreach (var p in s.Points) yield return (i + 1, p.Text);
                foreach (var o in s.Overlays) yield return (i + 1, o.Text);
                foreach (var step in s.Steps) yield return (i + 1, step.Note);
                foreach (var words in Elements.Words(s)) yield return (i + 1, words);
                foreach (var family in SceneFamilies.All) foreach (var words in family.Words(s)) yield return (i + 1, words);
            }
        }
        foreach (var (scene, text) in All())
            if (!string.IsNullOrWhiteSpace(text)) yield return (scene, Aside().Replace(text, " "));
    }

    /// <summary>Code between backticks, formulae between dollar signs and marks in square brackets.</summary>
    [GeneratedRegex(@"`[^`\n]*`|(?<![\\$\w])\$(?=\S)[^$\n]*[\\^_=+<>/*−-][^$\n]*(?<=\S)\$(?![\w$])|\[[^\]\n]*\]", RegexOptions.CultureInvariant, Text.PatternTime.Limit)]
    private static partial Regex Aside();
}
