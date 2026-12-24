using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ClickTrail.Core.Video;

// What a terminal does with many lines: a long output is folded to the lines that matter, with "… 40 lines" between
// them, and a filter is typed that leaves only the lines of a log that have its words.

public sealed partial class SceneStep
{
    /// <summary>
    /// Terminal: words typed into a filter, as a step of its own: of the lines printed since the last command only those
    /// with these words stay (capital and small letters are the same). "" takes the filter away; so does the next command.
    /// </summary>
    public string? Filter { get; set; }

    /// <summary>
    /// Terminal: the lines of the output that matter: "7", "12-14", "-1" (the last), or words that are in them. Once it is
    /// printed, the others fold to "… 40 lines".
    /// </summary>
    [JsonConverter(typeof(KeepConverter))]
    public List<string>? Keep { get; set; }

    /// <summary>For each line of the output whether it stays; what of <see cref="Keep"/> means no line is told.</summary>
    internal bool[] Kept(IReadOnlyList<string> lines, List<string>? problems = null)
    {
        var stays = new bool[lines.Count];
        if (Keep is null) { Array.Fill(stays, true); return stays; }
        foreach (var item in Keep)
        {
            string said = (item ?? "").Trim();
            if (said.Length == 0) { problems?.Add("one of \"keep\" is empty: write the number of a line (\"7\"), some lines (\"12-14\"), or words that are in a line."); continue; }
            if (Numbers(said) is var (from, to))
            {
                // Counted from the end: -1 is the last line.
                if (from < 0) (from, to) = (lines.Count + 1 + from, lines.Count + 1 + to);
                if (from < 1 || to > lines.Count || to < from)
                {
                    problems?.Add($"\"keep\": \"{said}\" is not in the output, which has {TerminalText.Lines(lines.Count)}." + (from == to ? " For a number that is in a line, write more of the line." : ""));
                    continue;
                }
                for (int i = from; i <= to; i++) stays[i - 1] = true;
                continue;
            }
            bool found = false;
            for (int i = 0; i < lines.Count; i++) if (lines[i].Contains(said, StringComparison.OrdinalIgnoreCase)) stays[i] = found = true;
            if (!found) problems?.Add($"\"keep\": no line of the output has \"{said}\" in it.");
        }
        return stays;
    }

    /// <summary>What is wrong with a focus on these lines when all of them are folded away; null when some stay.</summary>
    internal string? HiddenFrom(int from, int to)
    {
        var lines = OutputLines();
        if (Keep is null || from == 0 || lines.Count == 0) return null;
        var rows = new List<TerminalRow>();
        new LessonSchedule.Folding(rows).Print(this, 0, lines, _ => 0);
        return rows.Any(r => r.Printed && !r.Folded && r.Line >= from && r.Line <= to) ? null
            : $"a focus is on {(from == to ? $"line {from}, which is" : $"lines {from} to {to}, which are")} folded away: add {(from == to ? "it" : "them")} to \"keep\".";
    }

    /// <summary>"7", "12-14" or "-1" as line numbers; null for words.</summary>
    private static (int From, int To)? Numbers(string said)
    {
        bool end = said[0] == '-';
        var ends = (end ? said[1..] : said).Split('-', 2, StringSplitOptions.TrimEntries);
        if (!int.TryParse(ends[0], NumberStyles.None, CultureInfo.InvariantCulture, out int a)) return null;
        int b = a;
        if (ends.Length > 1 && (end || !int.TryParse(ends[1], NumberStyles.None, CultureInfo.InvariantCulture, out b))) return null;
        return end ? (-a, -b) : (a, b);
    }

    /// <summary>What is wrong with the filter and the folding of step <paramref name="k"/> of a scene.</summary>
    internal static IEnumerable<string> LineProblems(Scene s, int k)
    {
        var step = s.Steps[k];
        if (step.Filter is not null)
        {
            if (!string.IsNullOrEmpty(step.Command) || step.Output is not null || !string.IsNullOrWhiteSpace(step.OutputFile) || step.Keep is not null)
                yield return "\"filter\" is a step of its own: give the command and what it prints in a step before it.";
            else if (!s.Steps.Take(k).Any(x => x.OutputLines().Count > 0)) yield return "there is nothing to filter yet: a step before it has to print something.";
            if (step.Filter.Contains('\n')) yield return "\"filter\" is one line of words.";
            else if (step.Filter.Length > 60) yield return "\"filter\" is too long to be typed there (up to 60 letters).";
            yield break;
        }
        if (step.Keep is null) yield break;
        var lines = step.OutputLines();
        if (lines.Count == 0) { yield return "\"keep\" says which lines of the \"output\" (or \"outputFile\") stay, and there are none."; yield break; }
        var wrong = new List<string>();
        step.Kept(lines, wrong);
        foreach (var w in wrong) yield return w;
    }
}

/// <summary>"keep": line numbers, some lines ("12-14") or words, one of them or a list.</summary>
public sealed class KeepConverter : JsonConverter<List<string>>
{
    public override List<string>? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null) return null;
        if (reader.TokenType != JsonTokenType.StartArray) return new() { One(ref reader) };
        var all = new List<string>();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray) all.Add(One(ref reader));
        return all;
    }

    private static string One(ref Utf8JsonReader reader) => reader.TokenType switch
    {
        JsonTokenType.String => reader.GetString()!,
        JsonTokenType.Number when reader.TryGetInt32(out int line) => line.ToString(CultureInfo.InvariantCulture),
        _ => throw new JsonException("\"keep\" lists line numbers (7), some lines (\"12-14\") or words that are in a line."),
    };

    public override void Write(Utf8JsonWriter writer, List<string> value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        foreach (var v in value) writer.WriteStringValue(v);
        writer.WriteEndArray();
    }
}

public sealed partial record TerminalRow
{
    /// <summary>How many lines that are folded away this one stands for ("… 40 lines"); 0 for a line of the console's own.</summary>
    public int Stands { get; init; }
    /// <summary>The output is folded to the lines that matter, and this one is not among them.</summary>
    public bool Folded { get; init; }
    /// <summary>When it folds away and when it comes back, in time order. A line is there from the start unless the first says otherwise.</summary>
    public IReadOnlyList<(double At, bool There)> Changes { get; init; } = Array.Empty<(double, bool)>();

    /// <summary>Whether it is there once everything has moved that has started by then.</summary>
    internal bool There => Changes.Count == 0 || Changes[^1].There;
    /// <summary>One that a program printed: not a command, and not "… 40 lines".</summary>
    internal bool Printed => Line > 0 && Stands == 0;

    /// <summary>How much of its height it has at a time (1 = a full line), and how clearly it is seen.</summary>
    public (double High, double Seen) Here(double t)
    {
        double high = 1, seen = 1;
        foreach (var (at, there) in Changes)
        {
            if (t < at) break;
            double f = double.IsNegativeInfinity(at) || double.IsPositiveInfinity(t) ? 1 : Math.Clamp((t - at) / LessonSchedule.FoldSeconds, 0, 1);
            // It goes out first, and then the others close up; coming back, they make room first.
            (high, seen) = there
                ? (VideoPlan.Ease(Math.Clamp(f / 0.65, 0, 1)), Math.Clamp((f - 0.6) / 0.4, 0, 1))
                : (1 - VideoPlan.Ease(Math.Clamp((f - 0.35) / 0.65, 0, 1)), 1 - Math.Clamp(f / 0.4, 0, 1));
        }
        return (high, seen);
    }
}

/// <summary>A filter of a terminal, with its times. The lines it is about are rows <see cref="From"/> to <see cref="To"/>.</summary>
/// <param name="Start">When its bar comes, or when the words of the filter before it are wiped.</param>
/// <param name="Fold">When the lines without the words fold away.</param>
/// <param name="End">When it goes, or the next filter takes its place; infinity for one that stays.</param>
/// <param name="After">Another filter was there before it: the bar stands already.</param>
public sealed record TerminalFilter(string Text, int From, int To, double Start, double TypeStart, double TypeEnd, double Fold, double End, bool After)
{
    /// <summary>Another filter takes its place at its end: the bar stays.</summary>
    public bool Before { get; init; }
    public bool Finds(string line) => line.Contains(Text, StringComparison.OrdinalIgnoreCase);

    /// <summary>Where its words stand in a line.</summary>
    public IEnumerable<(int At, int Length)> Places(string line)
    {
        for (int at = 0; Text.Length > 0 && (at = line.IndexOf(Text, at, StringComparison.OrdinalIgnoreCase)) >= 0; at += Text.Length) yield return (at, Text.Length);
    }
}

/// <summary>A terminal's filter as it stands at a time.</summary>
/// <param name="Bar">How far its bar is there (0 to 1).</param>
/// <param name="Typed">The words typed so far.</param>
/// <param name="Lit">How clearly the words found are marked in the lines (0 to 1).</param>
/// <param name="Count">"48 lines", and once it has narrowed them "3 of 48 lines".</param>
public sealed record FilterNow(TerminalFilter Filter, double Bar, string Typed, bool Typing, double Lit, string Count);

public sealed partial class LessonSchedule
{
    /// <summary>Seconds a terminal's lines take to fold away or to come back.</summary>
    public const double FoldSeconds = 0.7;

    /// <summary>Terminal scenes: the filters typed over the lines, in time order.</summary>
    public IReadOnlyList<TerminalFilter> Filters { get; private init; } = Array.Empty<TerminalFilter>();

    /// <summary>A terminal's filter at a time, or null when none is there.</summary>
    public FilterNow? FilterAt(double t)
    {
        int k = -1;
        for (int i = 0; i < Filters.Count; i++) if (t >= Filters[i].Start) k = i;
        if (k < 0) return null;
        var f = Filters[k];
        bool last = double.IsPositiveInfinity(t);
        double bar = last || f.After ? 1 : VideoPlan.Ease(Math.Clamp((t - f.Start) / 0.35, 0, 1));
        double lit = last ? 1 : Math.Clamp((t - f.TypeEnd) / 0.25, 0, 1);
        if (t >= f.End && !double.IsPositiveInfinity(f.End))
        {
            bar *= 1 - VideoPlan.Ease(last ? 1 : Math.Clamp((t - f.End) / (FoldSeconds * 0.6), 0, 1));
            lit *= last ? 0 : 1 - Math.Clamp((t - f.End) / 0.2, 0, 1);
        }
        if (bar <= 0.001) return null;
        double typed = last || t >= f.TypeEnd ? 1 : Math.Clamp((t - f.TypeStart) / Math.Max(0.01, f.TypeEnd - f.TypeStart), 0, 1);
        // Counted from the lines that have come: a log can go on while it is filtered.
        var lines = Rows.Skip(f.From).Take(f.To - f.From + 1).Where(r => r.Printed && r.Appear <= t).ToList();
        var counts = t >= f.Fold ? f : f.After ? Filters[k - 1] : null;
        string count = counts is null ? TerminalText.Lines(lines.Count) : $"{lines.Count(r => counts.Finds(r.Text))} of {TerminalText.Lines(lines.Count)}";
        return new(f, bar, f.Text[..(int)Math.Round(f.Text.Length * typed)], typed < 1, lit, count);
    }

    /// <summary>Folds a terminal's rows and filters them while they are laid out in time.</summary>
    internal sealed class Folding
    {
        /// <summary>Seconds a long output stands before it folds: it is seen to be long.</summary>
        private const double Stands = 0.7;
        private readonly List<TerminalRow> _rows;
        private bool _open;
        public Folding(List<TerminalRow> rows) => _rows = rows;
        public List<TerminalFilter> Filters { get; } = new();
        public bool Open => _open;

        /// <summary>Adds a step's lines; those that do not matter fold when they are all there. Returns when all of it stands.</summary>
        public double Print(SceneStep step, int k, IReadOnlyList<string> lines, Func<int, double> comes)
        {
            var stays = step.Kept(lines);
            // One line alone is not folded: "… 1 line" would take the same room.
            for (int i = 0, run; i < lines.Count; i += run)
            {
                run = 1;
                while (i + run < lines.Count && stays[i + run] == stays[i]) run++;
                if (!stays[i] && run == 1) stays[i] = true;
            }
            double done = lines.Count > 0 ? comes(lines.Count - 1) : 0, folds = done + Stands;
            var filter = _open ? Filters[^1] : null;
            for (int i = 0; i < lines.Count; i++)
            {
                if (!stays[i] && (i == 0 || stays[i - 1]))
                {
                    int run = 1;
                    while (i + run < lines.Count && !stays[i + run]) run++;
                    // As far in as the lines it stands for.
                    int deep = lines.Skip(i).Take(run).Where(l => l.Trim().Length > 0).Select(l => l.Length - l.TrimStart().Length).DefaultIfEmpty(0).Min();
                    _rows.Add(new TerminalRow("", $"{new string(' ', deep)}… {TerminalText.Lines(run)}", k, i + 1, comes(i), 0, 0)
                    {
                        Stands = run, Changes = filter is null ? new[] { (double.NegativeInfinity, false), (folds, true) } : new[] { (double.NegativeInfinity, false) },
                    });
                }
                var row = new TerminalRow("", lines[i], k, i + 1, comes(i), 0, 0) { Folded = !stays[i] };
                if (filter is not null) { if (!filter.Finds(lines[i])) row = row with { Changes = new[] { (double.NegativeInfinity, false) } }; }
                else if (!stays[i]) row = row with { Changes = new[] { (folds, false) } };
                _rows.Add(row);
            }
            if (filter is not null) { Filters[^1] = filter with { To = _rows.Count - 1 }; return done; }
            return stays.All(x => x) ? done : folds + FoldSeconds;
        }

        /// <summary>Types a filter; the lines without its words fold away. Returns when all of it stands.</summary>
        public double Type(string text, double start)
        {
            if (text.Trim().Length == 0) return Close(start);
            int last = _rows.FindLastIndex(r => r.Printed);
            if (last < 0) return start;
            int from = _rows.FindLastIndex(last, r => r.Line == 0) + 1;
            double types = start + (_open ? 0.15 : 0.45), typed = types + Math.Clamp(text.Length * KeySeconds, 0.35, 2.8), folds = typed + 0.6;
            if (_open) Filters[^1] = Filters[^1] with { End = start, Before = true };
            var filter = new TerminalFilter(text, from, _rows.Count - 1, start, types, typed, folds, double.PositiveInfinity, _open);
            Filters.Add(filter);
            _open = true;
            bool moved = Change(filter, folds, r => r.Printed && filter.Finds(r.Text));
            return folds + (moved ? FoldSeconds : 0.2);
        }

        /// <summary>Takes the filter away: all the lines come back, as they stood before it. Returns when they do.</summary>
        public double Close(double at)
        {
            if (!_open) return at;
            _open = false;
            Filters[^1] = Filters[^1] with { End = at, To = Math.Max(Filters[^1].To, _rows.Count - 1) };
            Change(Filters[^1], at, r => !r.Folded);
            return at + FoldSeconds;
        }

        private bool Change(TerminalFilter filter, double at, Func<TerminalRow, bool> there)
        {
            bool any = false;
            for (int i = filter.From; i <= filter.To; i++)
            {
                var row = _rows[i];
                bool want = there(row);
                if (row.There == want) continue;
                any = true;
                _rows[i] = row with { Changes = row.Changes.Append((at, want)).ToArray() };
            }
            return any;
        }
    }
}

/// <summary>What a terminal shows, as text to read.</summary>
internal static class TerminalText
{
    public static string Lines(int n) => n == 1 ? "1 line" : $"{n.ToString(CultureInfo.InvariantCulture)} lines";

    /// <summary>The lines of a step's output, folded as they are shown.</summary>
    public static IReadOnlyList<string> Folded(SceneStep step, IReadOnlyList<string> lines)
    {
        if (step.Keep is null) return lines;
        var rows = new List<TerminalRow>();
        new LessonSchedule.Folding(rows).Print(step, 0, lines, _ => 0);
        return rows.Where(r => !r.Folded).Select(r => r.Text).ToList();
    }

    /// <summary>The lines a filter works on, and those it leaves.</summary>
    public static (IReadOnlyList<string> All, IReadOnlyList<string> Left) Filtered(Scene s, int k)
    {
        var all = new List<string>();
        for (int i = k - 1; i >= 0; i--)
        {
            all.InsertRange(0, s.Steps[i].OutputLines());
            if (!string.IsNullOrEmpty(s.Steps[i].Command) && all.Count > 0) break;
        }
        string text = s.Steps[k].Filter ?? "";
        return (all, all.Where(l => l.Contains(text, StringComparison.OrdinalIgnoreCase)).ToList());
    }

    /// <summary>A step in words, for viewers who cannot see it; null when there is nothing to say of it.</summary>
    public static string? Said(Scene s, int k)
    {
        var step = s.Steps[k];
        if (step.Filter is { } text)
        {
            if (text.Trim().Length == 0) return null;
            var (all, left) = Filtered(s, k);
            return $"the filter \"{text}\" leaves {left.Count.ToString(CultureInfo.InvariantCulture)} of {Lines(all.Count)}";
        }
        if (step.Command is not { Length: > 0 } run) return null;
        // Of a long output that is folded, the lines that stay are those that matter.
        var printed = step.Output is not { Count: > 0 } output ? Array.Empty<string>() : step.Keep is null ? (IReadOnlyList<string>)output : step.OutputLines().Where((_, i) => step.Kept(step.OutputLines())[i]).ToList();
        return run.Trim() + (printed.Count > 0 ? $" prints {string.Join(", ", printed.Take(4).Select(l => l.Trim()).Where(l => l.Length > 0))}" : "");
    }

    /// <summary>All of a terminal scene to read: the commands, what they printed, and what each filter leaves of it.</summary>
    public static List<string> Written(Scene s)
    {
        var lines = new List<string>();
        for (int k = 0; k < s.Steps.Count; k++)
        {
            var step = s.Steps[k];
            if (step.Command is { Length: > 0 } run) lines.Add((s.Prompt ?? "> ") + run.Trim());
            if (step.Output is { } output) lines.AddRange(step.Keep is null ? output : Folded(step, step.OutputLines()));
            if (step.Filter is not { } text || text.Trim().Length == 0) continue;
            var (all, left) = Filtered(s, k);
            if (lines.Count > 0) lines.Add("");
            lines.Add($"Filter \"{text}\": {left.Count.ToString(CultureInfo.InvariantCulture)} of {Lines(all.Count)}");
            lines.AddRange(left);
        }
        return lines;
    }
}
