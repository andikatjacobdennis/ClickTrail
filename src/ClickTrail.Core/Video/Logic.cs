using System.Globalization;
using System.Text.Json.Serialization;
using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Core.Video;

public sealed partial class Scene
{
    /// <summary>A logic scene: a truth table filled row by row, and the same expression as gates.</summary>
    public Logic? Logic { get; set; }
}

public sealed class Logic
{
    /// <summary>What is worked out: "A and (B or not C)", or with signs ("A ∧ (B ∨ ¬C)", "A &amp;&amp; (B || !C)", "A(B + C')").</summary>
    public string Expression { get; set; } = "";
    /// <summary>A second one, compared with the first: are they equal, and in which rows not.</summary>
    public string? With { get; set; }
    /// <summary>"both" (the table and the gates), "table" or "gates". Two expressions are compared in a table when nothing is said.</summary>
    public string? Show { get; set; }
    /// <summary>"digits" (0 and 1), or "letters" (T and F; the rows then start with T, as is usual).</summary>
    public string Values { get; set; } = "digits";
    /// <summary>How the parts are written: as the expression is, or "words", "logic", "code" or "algebra".</summary>
    public string? Signs { get; set; }
    /// <summary>Every part of the expression has a column of its own; false: only what it comes to.</summary>
    public bool Parts { get; set; } = true;
    /// <summary>What happens, in order. Without it, everything is worked through to the end.</summary>
    public List<LogicStep> Steps { get; set; } = new();
}

/// <summary>One thing that happens.</summary>
public sealed class LogicStep
{
    /// <summary>When it happens: seconds into the scene, or a word that is said.</summary>
    public Moment? At { get; set; }
    /// <summary>"next" (one row more), "row 3" (up to that row, or back to it) or "end" (every row, and what it comes to).</summary>
    [JsonConverter(typeof(TextConverter))] public string? Run { get; set; }
    /// <summary>A part of the expression whose column and gate are lit: "not C".</summary>
    public string? Light { get; set; }
    /// <summary>The words shown with this step.</summary>
    public string? Note { get; set; }
}

/// <summary>Logic scenes: true and false, worked out part by part and row by row.</summary>
public sealed partial class LogicFamily : SceneFamily<Logic>
{
    public override SceneKind Kind => SceneKind.Logic;
    public override string Summary => N("a truth table filled row by row from an expression, the same expression as gates with wires that light, and two expressions compared");
    public override string Example => """{ "expression": "A and (B or not C)" }""";
    public override string Guide => """
        logic { expression: "A and (B or not C)" } works out the truth table and draws the same expression as gates. Nothing is asked of you: the columns, the values and the result are worked out.
        Words: and, or, not, nand, nor, xor, xnor, implies, iff. Signs too: "A ∧ (B ∨ ¬C)", "A && (B || !C)", "A(B + C')". Names are letters or words (rain, key1); at most 4 different ones.
        "not" holds most, then and, xor, or, implies, iff; the parts are written the way you wrote them (signs: "words", "logic", "code" or "algebra" writes them in another way).
        Each part has a column of its own, in the order it is worked out; parts: false shows only the result. show: "table" or "gates" shows only that. values: "letters" writes T and F and starts with T.
        with: "not A or not B" compares it with a second one: both are worked out, and the last column says whether they are the same in each row.
        steps [{ run: "next" }, { run: "row 3", note }, { run: "end" }, { light: "not C", note }]: "next" works out one row more, slowly, with its values going through the gates; "row 3" goes on to
        that row (or back to it); "end" fills the rest and says what it comes to; light shows one part's column and gate. Without steps the first two rows are slow and then the rest follows.
        """;

    public override bool DrawnByHand => true;
    protected override Logic? In(Scene s) => s.Logic;
    protected override IEnumerable<string?> Words(Logic l) => l.Steps.Select(s => s.Note);

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim().ToLowerInvariant();
    private static bool HasTable(Logic l) => Clean(l.Show) is null or "both" or "table";
    private static bool HasGates(Logic l) => Clean(l.Show) is "both" or "gates" || Clean(l.Show) is null && l.With is null;
    private static bool Letters(Logic l) => Clean(l.Values) == "letters";
    private static string Value(Logic l, bool on) => Letters(l) ? on ? "T" : "F" : on ? "1" : "0";

    private static LogicTable TableOf(Logic l) => new(LogicText.Read(l.Expression).Part!, l.With is null ? null : LogicText.Read(l.With).Part!, Letters(l));
    private static string StyleOf(Logic l) => Clean(l.Signs) ?? LogicText.Read(l.Expression).Style;

    /// <summary>The parts that have a column: all, or only what the expressions come to.</summary>
    private static List<LogicPart> ColumnsOf(Logic l, LogicTable table)
    {
        var made = table.Parts.Where(p => l.Parts || p.Key == table.First.Key || p.Key == table.Second?.Key).ToList();
        // An expression that is only a name has nothing to work out, but still a column for what it comes to.
        if (made.Count == 0) made.Add(table.First);
        return made;
    }

    protected override IEnumerable<string> Problems(Logic l, Scene s) => Wrong(l).Select(w => "\"logic\": " + w);

    private static IEnumerable<string> Wrong(Logic l)
    {
        bool readable = true;
        foreach (var (text, name) in new[] { (l.Expression, "\"expression\""), (l.With, "\"with\"") })
        {
            if (name == "\"with\"" && text is null) continue;
            if (LogicText.Read(text).Wrong is not { } wrong) continue;
            readable = false;
            yield return $"{name}{(string.IsNullOrWhiteSpace(text) ? "" : $" \"{text.Trim()}\"")} {(wrong.StartsWith("is ", StringComparison.Ordinal) || wrong.StartsWith("has ", StringComparison.Ordinal) ? "" : "cannot be read: ")}{wrong}";
        }
        if (Clean(l.Show) is { } show && show is not ("both" or "table" or "gates")) yield return $"\"show\" is \"both\", \"table\" or \"gates\", not \"{l.Show}\".";
        if (Clean(l.Values) is not (null or "digits" or "letters")) yield return $"\"values\" is \"digits\" (0 and 1) or \"letters\" (T and F), not \"{l.Values}\".";
        if (Clean(l.Signs) is { } signs && !LogicText.Styles.Contains(signs)) yield return $"\"signs\" is {string.Join(", ", LogicText.Styles.SkipLast(1).Select(x => $"\"{x}\""))} or \"{LogicText.Styles[^1]}\", not \"{l.Signs}\".";
        if (!readable) yield break;
        var table = TableOf(l);
        if (table.Names.Count == 0) { yield return "there is no input in the expression: write a name in it, such as A."; yield break; }
        if (table.Names.Count > 4) { yield return $"{table.Names.Count} inputs make {table.Rows} rows, more than can be read: use at most 4 ({string.Join(", ", table.Names)})."; yield break; }
        int columns = ColumnsOf(l, table).Count;
        if (HasTable(l) && columns > (l.With is null ? 7 : 8)) yield return $"it has {columns} parts, more columns than can be read: write \"parts\": false to show only the result, or take a shorter expression.";
        if (HasGates(l) && (table.First.Inside().Count(p => p.Leaf) > 8 || (table.Second?.Inside().Count(p => p.Leaf) ?? 0) > 8)) yield return "it has more than 8 wires going in, more than can be followed: write \"show\": \"table\", or take a shorter expression.";
        int filled = 0;
        for (int k = 0; k < l.Steps.Count; k++)
        {
            var step = l.Steps[k];
            if (step.Run is null && step.Light is null && step.Note is null) yield return $"step {k + 1} says nothing: give it \"run\", \"light\" or a \"note\".";
            if (step.Run is not null && step.Light is not null) yield return $"step {k + 1} does one thing: \"run\" or \"light\".";
            if (step.Light is { } light && PartOf(table, light) is null)
                yield return $"step {k + 1}'s \"light\" \"{light}\" is not a part of the expression: write one of {string.Join(", ", table.Parts.Select(p => $"\"{LogicText.Write(p, StyleOf(l))}\""))}.";
            if (step.Run is not { } run) continue;
            if (Target(run, filled, table.Rows) is not { } target) yield return $"step {k + 1}'s \"run\" \"{run}\" is not known: write \"next\", \"row 3\" or \"end\".";
            else if (target == 0 || target > table.Rows) yield return target == 0 ? $"step {k + 1}'s \"run\" \"{run}\": the rows are 1 to {table.Rows}." : $"step {k + 1}'s \"run\" \"{run}\": there are only {table.Rows} rows.";
            else filled = Math.Max(filled, target);
        }
    }

    private static LogicPart? PartOf(LogicTable table, string text) => LogicText.Read(text).Part is { } part ? table.Parts.FirstOrDefault(p => p.Key == part.Key) : null;

    /// <summary>The row (from 1) a step goes to; null when it is not known, more than there are when there is none left.</summary>
    private static int? Target(string run, int filled, int rows)
    {
        string word = Clean(run) ?? "";
        if (word == "end") return rows;
        if (word == "next") return filled + 1;
        if (word.StartsWith("row", StringComparison.Ordinal)) word = word[3..].Trim();
        return int.TryParse(word, NumberStyles.None, CultureInfo.InvariantCulture, out int row) ? row : null;
    }

    /// <summary>What the table comes to, in words.</summary>
    internal static (string Text, string Colour) Verdict(Logic l)
    {
        var table = TableOf(l);
        string one = Letters(l) ? "T" : "1", zero = Letters(l) ? "F" : "0";
        if (table.Second is not null)
        {
            var differ = table.Differ;
            return differ.Count == 0 ? ("They are equal: the same in every row.", "good")
                : differ.Count == table.Rows ? ("Not equal: they differ in every row.", "bad")
                : ($"Not equal: they differ in row{(differ.Count == 1 ? "" : "s")} {LanesFamily.Listed(differ.Select(r => r.ToString(CultureInfo.InvariantCulture)).ToList())}.", "bad");
        }
        var on = table.True;
        return on.Count == table.Rows ? ($"Always {one}, whatever goes in.", "good") : on.Count == 0 ? ($"Never {one}: always {zero}, whatever goes in.", "bad")
            : ($"{one} in {on.Count} of the {table.Rows} rows.", "good");
    }

    protected override string? Describe(Logic l, Scene s)
    {
        if (Wrong(l).Any()) return null;
        var table = TableOf(l);
        string first = LogicText.Said(table.First), names = LanesFamily.Listed(table.Names);
        if (table.Second is { } second) return $"The truth tables of \"{first}\" and \"{LogicText.Said(second)}\" side by side, for every value of {names}. {Verdict(l).Text}";
        var on = table.True;
        string rows = on.Count == 0 ? "is never true" : on.Count == table.Rows ? "is always true" : "is true when " + string.Join("; or when ", on.Take(4).Select(r => string.Join(", ", table.Names.Select(n => $"{n} is {(table.Input(r - 1, n) ? "true" : "false")}")))) + (on.Count > 4 ? $"; and in {on.Count - 4} more rows" : "");
        return $"{(HasTable(l) ? "The truth table" : "The gates")} of \"{first}\"{(HasTable(l) && HasGates(l) ? ", and the same as gates" : "")}, for every value of {names}. It {rows}.";
    }
}
