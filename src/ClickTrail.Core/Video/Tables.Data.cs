using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ClickTrail.Core.Video;

// ---------------------------------------------------------------------------------------------- the rows after each step

/// <summary>Tables as their rows are added, changed, taken out and sorted, followed step by step before anything is drawn.</summary>
internal sealed class TableStory
{
    /// <summary>A row with a number of its own that it keeps for the whole scene.</summary>
    internal sealed record Line(int Id, Datum[] Cells);

    internal sealed class Change
    {
        public int Table { get; init; }
        public List<int> Added { get; } = new();
        public List<(int Id, int Column, Datum Was, Datum Now)> Changed { get; } = new();
        public List<int> Deleted { get; } = new();
        /// <summary>What is marked: a row, a column, or a cell of both.</summary>
        public List<(int? Id, int? Column)> Marks { get; } = new();
        /// <summary>The column the rows are sorted by first, and whether the largest comes first.</summary>
        public (int Column, bool Down)? Sorted { get; set; }
        /// <summary>The rows of every table after it.</summary>
        public IReadOnlyList<IReadOnlyList<Line>> After { get; set; } = Array.Empty<IReadOnlyList<Line>>();
        /// <summary>What a database answers to a statement: "2 rows changed".</summary>
        public string? Answer { get; set; }
    }

    public IReadOnlyList<DataTable> Tables { get; private init; } = Array.Empty<DataTable>();
    public IReadOnlyList<IReadOnlyList<Line>> Start { get; private init; } = Array.Empty<IReadOnlyList<Line>>();
    public List<Change> Steps { get; } = new();
    public List<string> Problems { get; } = new();
    /// <summary>Every value a column holds at any time: what its width has to be for.</summary>
    public IEnumerable<Datum[]> Ever(int table) => Steps.SelectMany(s => s.After[table]).Concat(Start[table]).Select(l => l.Cells);
    public int Most(int table) => Steps.Select(s => s.After[table].Count + (s.Table == table ? s.Deleted.Count : 0)).Append(Start[table].Count).Max();

    public static TableStory Follow(TableScene v)
    {
        var tables = v.All;
        int next = 0;
        var now = tables.Select(t => t.Rows.Select((_, r) => new Line(next++, Enumerable.Range(0, t.Columns.Count).Select(c => t.At(r, c)).ToArray())).ToList()).ToList();
        var story = new TableStory { Tables = tables, Start = now.Select(t => (IReadOnlyList<Line>)t.ToList()).ToList() };
        for (int k = 0; k < v.Steps.Count; k++)
        {
            var s = v.Steps[k];
            string which = $"step {k + 1}";
            int at = 0;
            SqlChange? statement = null;
            // One statement can be wrong for many rows in the same way: that is said once.
            void Wrong(string what) { if (!story.Problems.Contains($"{which}: {what}")) story.Problems.Add($"{which}: {what}"); }
            if (s.Run is { } run)
            {
                try { statement = SqlReader.Change(run); }
                catch (SqlProblem p) { Wrong($"\"run\": {p.Message}"); continue; }
            }
            if ((s.Table ?? statement?.Table) is { } name)
            {
                at = Enumerable.Range(0, tables.Count).FirstOrDefault(i => tables[i].Name.Equals(name, StringComparison.OrdinalIgnoreCase), -1);
                if (at < 0) { Wrong($"there is no table \"{name}\" (there {(tables.Count == 1 ? "is" : "are")} {string.Join(", ", tables.Select(t => t.Name))})."); continue; }
            }
            var table = tables[at];
            var rows = now[at];
            var made = new Change { Table = at };
            var key = table.Key;
            int Row(Datum by, string what)
            {
                if (key.Count > 1) { Wrong($"{what} finds a row by its key, and the key of {Called(table)} has {key.Count} columns: use \"run\" ({what switch { "\"delete\"" => "DELETE FROM", _ => "UPDATE" }} …)."); return -1; }
                int found = key.Count == 1 ? rows.FindIndex(r => r.Cells[key[0]].Equals(by)) : by.Kind == DatumKind.Number && by.Number == Math.Floor(by.Number) && by.Number >= 1 && by.Number <= rows.Count ? (int)by.Number - 1 : -1;
                if (found < 0) Wrong(key.Count == 1 ? $"{what}: no row of {Called(table)} has the key {by}." : $"{what}: {Called(table)} has the rows 1 to {rows.Count}, and no row {by}.");
                return found;
            }
            int Column(string wanted, string what)
            {
                int c = table.Find(wanted);
                if (c < 0) Wrong($"{what}: {Called(table)} has no column \"{wanted}\" (it has {string.Join(", ", table.Columns.Select(x => x.Name))}).");
                return c;
            }
            void Put(Datum[] cells)
            {
                foreach (int c in key.Where(c => cells[c].IsNull)) { Wrong($"a new row of {Called(table)} needs its key, {table.Columns[c].Name}."); return; }
                if (key.Count > 0 && rows.Any(r => key.All(c => r.Cells[c].Equals(cells[c])))) { Wrong($"{Called(table)} has a row with {Keyed(table, cells)} already, and a key is there once."); return; }
                var line = new Line(next++, cells);
                rows.Add(line);
                made.Added.Add(line.Id);
            }
            void Become(int row, int column, Datum value)
            {
                var was = rows[row].Cells[column];
                if (was.Equals(value)) return;
                var cells = (Datum[])rows[row].Cells.Clone();
                cells[column] = value;
                if (key.Contains(column) && (value.IsNull || rows.Where((_, i) => i != row).Any(r => key.All(c => r.Cells[c].Equals(cells[c]))))) { Wrong(value.IsNull ? $"{table.Columns[column].Name} is the key of {Called(table)}, and a key is never NULL." : $"{Called(table)} has a row with {Keyed(table, cells)} already, and a key is there once."); return; }
                made.Changed.Add((rows[row].Id, column, was, value));
                rows[row] = rows[row] with { Cells = cells };
            }
            if (statement is not null)
            {
                try
                {
                    var asRows = new DataTable { Name = table.Name, Columns = table.Columns, Rows = rows.Select(r => r.Cells.ToList()).ToList() };
                    var does = SqlRun.Change(statement, asRows, tables, v.Habits);
                    foreach (var row in does.Added) Put(row);
                    foreach (var (row, column, value) in does.Changed) Become(row, column, value);
                    foreach (int row in does.Deleted.OrderDescending()) { made.Deleted.Add(rows[row].Id); rows.RemoveAt(row); }
                    int hit = statement.Kind == "UPDATE" ? does.Changed.Select(c => c.Row).Distinct().Count() : statement.Kind == "INSERT" ? does.Added.Count : does.Deleted.Count;
                    made.Answer = $"{hit} row{(hit == 1 ? "" : "s")} {(statement.Kind switch { "INSERT" => "added", "UPDATE" => "changed", _ => "deleted" })}";
                }
                catch (SqlProblem p) { Wrong($"\"run\": {p.Message}"); }
            }
            if (s.Add is { } add)
            {
                if (add.Count != table.Columns.Count) Wrong($"\"add\" has {add.Count} value{(add.Count == 1 ? "" : "s")}, and {Called(table)} has {table.Columns.Count} columns.");
                else Put(add.ToArray());
            }
            if (s.Change is { } change && s.Set is { } set && Row(change, "\"change\"") is >= 0 and var row1)
                foreach (var (wanted, value) in set)
                    if (Column(wanted, "\"set\"") is >= 0 and var c) Become(row1, c, value);
            if (s.Delete is { } delete && Row(delete, "\"delete\"") is >= 0 and var row2) { made.Deleted.Add(rows[row2].Id); rows.RemoveAt(row2); }
            if (s.Sort is { } sort)
            {
                var by = new List<(int Column, bool Down)>();
                foreach (var part in sort.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    bool down = part.EndsWith(" desc", StringComparison.OrdinalIgnoreCase);
                    string wanted = down ? part[..^5].Trim() : part.EndsWith(" asc", StringComparison.OrdinalIgnoreCase) ? part[..^4].Trim() : part;
                    if (Column(wanted, "\"sort\"") is >= 0 and var c) by.Add((c, down));
                }
                foreach (var (c, _) in by)
                {
                    if (v.Nulls is null && rows.Count > 1 && rows.Any(r => r.Cells[c].IsNull)) { Wrong($"\"sort\": {table.Columns[c].Name} has something missing, and databases differ in where a sort puts it: add \"nulls\": \"first\" or \"last\"."); by.Clear(); break; }
                    if (rows.Select(r => r.Cells[c].Kind).Where(x => x != DatumKind.Missing).Distinct().Count() > 1) { Wrong($"\"sort\": {table.Columns[c].Name} has texts and numbers, which have no order together."); by.Clear(); break; }
                }
                if (by.Count > 0)
                {
                    int Way(Line a, Line b)
                    {
                        foreach (var (c, down) in by)
                        {
                            var (x, y) = (a.Cells[c], b.Cells[c]);
                            if (x.IsNull != y.IsNull) return x.IsNull == (v.Nulls == "first") ? -1 : 1;
                            int way = x.IsNull ? 0 : Datum.Order(x, y);
                            if (way != 0) return down ? -way : way;
                        }
                        return 0;
                    }
                    var sorted = rows.Select((r, i) => (r, i)).ToList();
                    sorted.Sort((a, b) => Way(a.r, b.r) is not 0 and var way ? way : a.i.CompareTo(b.i));
                    now[at] = sorted.Select(x => x.r).ToList();
                    made.Sorted = by[0];
                }
            }
            foreach (var mark in s.Mark ?? new())
            {
                rows = now[at];
                string m = mark.Trim();
                Func<Datum, bool>? kind = m.ToLowerInvariant() switch { "missing" or "null" => x => x.IsNull, "empty" or "''" => x => x.Kind == DatumKind.Text && x.Text.Length == 0, "zero" => x => x.Kind == DatumKind.Number && x.Number == 0, _ => null };
                if (kind is not null && table.Find(m) < 0)
                {
                    int before = made.Marks.Count;
                    foreach (var r in rows) for (int c = 0; c < r.Cells.Length; c++) if (kind(r.Cells[c])) made.Marks.Add((r.Id, c));
                    if (made.Marks.Count == before) Wrong($"\"mark\": \"{m}\" is in no cell of {Called(table)}.");
                }
                else if (m.StartsWith('#'))
                {
                    int dot = m.IndexOf('.');
                    string by = dot < 0 ? m[1..] : m[1..dot];
                    // As a number when the key is one, else as it is written.
                    var value = decimal.TryParse(by, NumberStyles.Number, CultureInfo.InvariantCulture, out var n) && (key.Count != 1 || rows.Any(r => r.Cells[key[0]].Kind == DatumKind.Number)) ? Datum.Of(n) : Datum.Of(by);
                    int r = Row(value, "\"mark\""), c = dot < 0 ? 0 : Column(m[(dot + 1)..], "\"mark\"");
                    if (r >= 0 && c >= 0) made.Marks.Add((rows[r].Id, dot < 0 ? null : c));
                }
                else if (Column(m, "\"mark\"") is >= 0 and var c) made.Marks.Add((null, c));
            }
            made.After = now.Select(t => (IReadOnlyList<Line>)t.ToList()).ToList();
            story.Steps.Add(made);
        }
        return story;
    }

    internal static string Called(DataTable t) => t.Name.Length > 0 ? t.Name : "the table";
    internal static string Keyed(DataTable t, IReadOnlyList<Datum> cells) => string.Join(" and ", t.Key.Select(c => $"{t.Columns[c].Name} {cells[c]}"));
}

// ---------------------------------------------------------------------------------------------- data files

internal enum DataKind { Empty, Whole, Number, Date, DateTime, Truth, Text, Object, List, Mixed }

/// <summary>A data file read as a table: where each row stands in it, and the texts in quotes that a separator is in.</summary>
internal sealed record DataRead(DataTable Table, IReadOnlyList<DataKind> Kinds, IReadOnlyList<(int From, int To)> Lines, int? Head, IReadOnlyList<(int Line, int From, int To)> Quoted, DataFormat Format, char Separator)
{
    /// <summary>What a column's kind is called, in words everyone knows.</summary>
    public static string Called(DataKind kind) => kind switch
    {
        DataKind.Whole => "whole number", DataKind.Number => "number", DataKind.Date => "date", DataKind.DateTime => "date and time", DataKind.Truth => "true / false", DataKind.Object => "object", DataKind.List => "list", DataKind.Mixed => "mixed", DataKind.Empty => "empty", _ => "text",
    };

    public static (DataRead? Read, string? Problem) Of(DataFile f)
    {
        var lines = f.Lines();
        if (lines.Count == 0) return (null, "it has no lines: give \"text\" (its lines), or \"path\" (a file).");
        var (name, format, separator) = Seen(f, lines);
        try { return format == DataFormat.Json ? (Json(lines, name), null) : (Csv(lines, name, separator), null); }
        catch (FormatException e) { return (null, e.Message); }
    }

    /// <summary>What a file is, from its settings, its name and its first letter.</summary>
    private static (string Name, DataFormat Format, char Separator) Seen(DataFile f, IReadOnlyList<string> lines)
    {
        string name = f.Name ?? (f.Path is { } p ? Path.GetFileName(p) : "");
        char first = string.Concat(lines).TrimStart('\uFEFF', ' ', '\t') is { Length: > 0 } all ? all[0] : ' ';
        var format = f.Format ?? (name.EndsWith(".json", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase) ? DataFormat.Json
            : name.EndsWith(".csv", StringComparison.OrdinalIgnoreCase) ? DataFormat.Csv : first is '[' or '{' ? DataFormat.Json : DataFormat.Csv);
        return (name, format, f.Separator switch { null or "" => ',', "tab" or "\\t" => '\t', var s => s[0] });
    }

    /// <summary>The lines of a file of values between commas without what stands under some of its names; null when there is nothing to take out.</summary>
    internal static IReadOnlyList<string>? Without(DataFile f, IReadOnlyList<string> lines, Func<string?, bool> named, string dots, HashSet<string> taken)
    {
        var (_, format, separator) = Seen(f, lines);
        if (format != DataFormat.Csv) return null;
        try
        {
            var rows = Records(lines, separator, new());
            var secret = rows.Count == 0 ? new() : Enumerable.Range(0, rows[0].Cells.Count).Where(c => named(rows[0].Cells[c].Text.TrimStart('\uFEFF'))).ToList();
            if (secret.Count == 0) return null;
            foreach (int c in secret) taken.Add(rows[0].Cells[c].Text.Trim());
            return rows.SelectMany((r, k) => string.Join(separator, r.Cells.Select((cell, c) =>
            {
                string text = k > 0 && cell.Text.Length > 0 && secret.Contains(c) ? dots : cell.Text;
                return cell.Quoted ? $"\"{text.Replace("\"", "\"\"")}\"" : text;
            })).Split('\n')).ToList();
        }
        // It cannot be read, so it is not shown either.
        catch (FormatException) { return null; }
    }

    private static string Table_(string name) => Path.GetFileNameWithoutExtension(name);

    // ------------------------------------------------------------------ values between commas

    /// <summary>The values of each row with its lines; where a value in quotes holds what would else end it is added to <paramref name="marks"/>.</summary>
    private static List<(List<(string Text, bool Quoted)> Cells, int From, int To)> Records(IReadOnlyList<string> lines, char separator, List<(int, int, int)> marks)
    {
        var rows = new List<(List<(string Text, bool Quoted)> Cells, int From, int To)>();
        int line = 0, i = 0;
        while (line < lines.Count)
        {
            // An empty line between two rows is no row.
            if (lines[line].Length == 0) { line++; continue; }
            var cells = new List<(string, bool)>();
            int from = line;
            i = 0;
            while (true)
            {
                if (i < lines[line].Length && lines[line][i] == '"')
                {
                    var said = new StringBuilder();
                    int start = i, on = line;
                    bool holds = false;
                    for (i++; ; i++)
                    {
                        if (i >= lines[line].Length)
                        {
                            // A line break inside quotes belongs to the value.
                            if (line + 1 >= lines.Count) throw new FormatException($"line {on + 1}: a text in quotes does not end.");
                            said.Append('\n');
                            line++;
                            i = -1;
                            continue;
                        }
                        char c = lines[line][i];
                        if (c != '"') { said.Append(c); holds |= c == separator; continue; }
                        if (i + 1 < lines[line].Length && lines[line][i + 1] == '"') { said.Append('"'); holds = true; i++; continue; }
                        i++;
                        break;
                    }
                    if (i < lines[line].Length && lines[line][i] != separator) throw new FormatException($"line {line + 1}: after a text in quotes comes a \"{separator}\", and not \"{lines[line][i]}\".");
                    if (holds && on == line) marks.Add((line, start, i));
                    cells.Add((said.ToString(), true));
                }
                else
                {
                    int end = lines[line].IndexOf(separator, Math.Min(i, lines[line].Length));
                    if (end < 0) end = lines[line].Length;
                    string raw = lines[line][Math.Min(i, end)..end];
                    if (raw.Contains('"')) throw new FormatException($"line {line + 1}: \"{raw.Trim()}\" has a quote in the middle: a text with quotes in it is put in quotes, and each one in it written twice.");
                    cells.Add((raw, false));
                    i = end;
                }
                if (i >= lines[line].Length) break;
                i++;   // the separator
            }
            rows.Add((cells, from, line));
            line++;
        }
        return rows;
    }

    private static DataRead Csv(IReadOnlyList<string> lines, string name, char separator)
    {
        var marks = new List<(int, int, int)>();
        var rows = Records(lines, separator, marks);
        if (rows.Count < 2) throw new FormatException("it needs a line with the columns' names, and rows under it.");
        var head = rows[0].Cells.Select(c => c.Text.Trim()).ToList();
        if (head.FindIndex(h => h.Length == 0) is >= 0 and var empty) throw new FormatException($"column {empty + 1} has no name in line {rows[0].From + 1}.");
        if (head.GroupBy(h => h, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1) is { } twice) throw new FormatException($"two columns are called \"{twice.Key}\".");
        foreach (var r in rows.Skip(1))
            if (r.Cells.Count != head.Count) throw new FormatException($"line {r.From + 1} has {r.Cells.Count} value{(r.Cells.Count == 1 ? "" : "s")}, and there are {head.Count} columns{(r.Cells.Count > head.Count ? $": a value with a \"{separator}\" in it goes in quotes" : "")}.");
        var kinds = new List<DataKind>();
        for (int c = 0; c < head.Count; c++) kinds.Add(Kind(rows.Skip(1).Select(r => r.Cells[c]).Where(v => v.Text.Length > 0).Select(v => v.Text).ToList()));
        var table = new DataTable { Name = Table_(name), Columns = head.Select(h => new DataColumn { Name = h }).ToList() };
        foreach (var r in rows.Skip(1)) table.Rows.Add(r.Cells.Select((v, c) => v.Text.Length == 0 ? v.Quoted ? Datum.Of("") : Datum.Null : As(v.Text, kinds[c])).ToList());
        return new(table, kinds, rows.Skip(1).Select(r => (r.From, r.To)).ToList(), rows[0].From, marks, DataFormat.Csv, separator);
    }

    /// <summary>What all the values of a column are: the narrowest kind that fits every one of them.</summary>
    internal static DataKind Kind(IReadOnlyList<string> values)
    {
        if (values.Count == 0) return DataKind.Empty;
        // 007 and +91… are texts: as numbers they would lose what makes them what they are.
        if (values.All(v => Regex.IsMatch(v, @"^-?(0|[1-9][0-9]{0,17})$"))) return DataKind.Whole;
        if (values.All(v => Regex.IsMatch(v, @"^-?(0|[1-9][0-9]{0,17})(\.[0-9]{1,9})?$"))) return DataKind.Number;
        if (values.All(v => v.Length == 10 && DateOnly.TryParseExact(v, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))) return DataKind.Date;
        if (values.All(v => Regex.IsMatch(v, @"^\d{4}-\d\d-\d\d[T ]\d\d:\d\d(:\d\d(\.\d+)?)?(Z|[+-]\d\d:?\d\d)?$") && DateTime.TryParse(v, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out _))) return DataKind.DateTime;
        if (values.All(v => v is "true" or "false" or "TRUE" or "FALSE" or "True" or "False")) return DataKind.Truth;
        return DataKind.Text;
    }

    private static Datum As(string text, DataKind kind) => kind switch
    {
        DataKind.Whole or DataKind.Number => Datum.Of(decimal.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture)),
        DataKind.Truth => Datum.Of(text[0] is 't' or 'T'),
        _ => Datum.Of(text),
    };

    // ------------------------------------------------------------------ JSON

    private static DataRead Json(IReadOnlyList<string> lines, string name)
    {
        // A list of objects, or an object on each line.
        string text = string.Join("\n", lines);
        bool each = text.TrimStart().StartsWith('{');
        var bytes = Encoding.UTF8.GetBytes(text);
        var starts = new List<int> { 0 };
        for (int b = 0; b < bytes.Length; b++) if (bytes[b] == '\n') starts.Add(b + 1);
        int LineOf(long at) { int k = starts.BinarySearch((int)at); return k >= 0 ? k : ~k - 1; }
        var objects = new List<(JsonElement Value, int From, int To)>();
        try
        {
            var reader = new Utf8JsonReader(bytes, new JsonReaderOptions { AllowMultipleValues = each, CommentHandling = JsonCommentHandling.Skip });
            while (reader.Read())
            {
                if (reader.TokenType is JsonTokenType.StartArray && !each && reader.CurrentDepth == 0) continue;
                if (reader.TokenType is JsonTokenType.EndArray && !each && reader.CurrentDepth == 0) continue;
                if (reader.TokenType != JsonTokenType.StartObject) throw new FormatException($"line {LineOf(reader.TokenStartIndex) + 1}: every item of the list has to be an object ({{ \"id\": 1 }}).");
                int from = LineOf(reader.TokenStartIndex);
                using var one = JsonDocument.ParseValue(ref reader);
                objects.Add((one.RootElement.Clone(), from, LineOf(reader.BytesConsumed - 1)));
            }
        }
        catch (JsonException e) { throw new FormatException($"line {(e.LineNumber ?? 0) + 1} is not JSON: {e.Message.Split(" LineNumber")[0].TrimEnd('.', ' ')}."); }
        if (objects.Count == 0) throw new FormatException("it needs a list of objects: [ { \"id\": 1 }, … ].");
        var columns = objects.SelectMany(o => o.Value.EnumerateObject().Select(p => p.Name)).Distinct().ToList();
        if (columns.Count == 0) throw new FormatException("its objects are empty.");
        var table = new DataTable { Name = Table_(name), Columns = columns.Select(c => new DataColumn { Name = c }).ToList() };
        var kinds = new List<DataKind>();
        foreach (var c in columns)
        {
            var values = objects.Select(o => o.Value.TryGetProperty(c, out var v) ? v : default).Where(v => v.ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Null)).ToList();
            var seen = values.Select(v => v.ValueKind switch { JsonValueKind.Number => DataKind.Number, JsonValueKind.True or JsonValueKind.False => DataKind.Truth, JsonValueKind.Object => DataKind.Object, JsonValueKind.Array => DataKind.List, _ => DataKind.Text }).Distinct().ToList();
            kinds.Add(seen.Count == 0 ? DataKind.Empty : seen.Count > 1 ? DataKind.Mixed
                : seen[0] == DataKind.Number ? values.All(v => v.TryGetInt64(out _)) ? DataKind.Whole : DataKind.Number
                : seen[0] == DataKind.Text && Kind(values.Select(v => v.GetString()!).ToList()) is DataKind.Date or DataKind.DateTime && values.All(v => v.GetString()!.Length > 0) ? Kind(values.Select(v => v.GetString()!).ToList()) : seen[0]);
        }
        foreach (var o in objects)
            table.Rows.Add(columns.Select(c => !o.Value.TryGetProperty(c, out var v) ? Datum.Null : v.ValueKind switch
            {
                JsonValueKind.Null => Datum.Null, JsonValueKind.True => Datum.Of(true), JsonValueKind.False => Datum.Of(false), JsonValueKind.Object => Datum.Of("{…}"), JsonValueKind.Array => Datum.Of("[…]"),
                JsonValueKind.Number => v.TryGetDecimal(out var n) ? Datum.Of(n) : Datum.Of(v.GetRawText()), _ => Datum.Of(v.GetString()!),
            }).ToList());
        return new(table, kinds, objects.Select(o => (o.From, o.To)).ToList(), null, Array.Empty<(int, int, int)>(), DataFormat.Json, ',');
    }
}

// ---------------------------------------------------------------------------------------------- cleaning

/// <summary>One step of cleaning worked out: the table before and after it, and what it did.</summary>
/// <param name="From">For each row after it, its row before.</param>
/// <param name="Changed">The cells it changed, by their row before.</param>
/// <param name="Gone">The rows it took out (by their place before).</param>
internal sealed record CleanDone(DataTable Before, DataTable After, IReadOnlyList<int> From, IReadOnlyList<(int Row, int Column)> Changed, IReadOnlyList<int> Gone)
{
    /// <summary>"3 cells changed", "1 row gone".</summary>
    public string Count => string.Join(", ", new[] { (Changed.Count, "cell", "changed"), (Gone.Count, "row", "gone") }.Where(x => x.Item1 > 0).Select(x => $"{x.Item1} {x.Item2}{(x.Item1 == 1 ? "" : "s")} {x.Item3}").DefaultIfEmpty("nothing changed"));

    public static (IReadOnlyList<CleanDone> Done, IReadOnlyList<string> Problems) Follow(DataTable table, IReadOnlyList<CleanStep> steps)
    {
        var done = new List<CleanDone>();
        var problems = new List<string>();
        var now = table;
        for (int k = 0; k < steps.Count; k++)
        {
            var s = steps[k];
            void Wrong(string what) => problems.Add($"step {k + 1} of \"clean\": {what}");
            if (s.Do is not { } what) { Wrong("say what it does: \"do\": \"trim\", \"case\", \"fill\", \"replace\", \"doubles\", \"drop\", \"number\" or \"date\"."); continue; }
            var columns = new List<int>();
            bool known = true;
            foreach (var name in s.Columns ?? now.Columns.Select(c => c.Name).ToList())
                if (now.Find(name) is >= 0 and var c) columns.Add(c); else { Wrong($"there is no column \"{name}\" (there are {string.Join(", ", now.Columns.Select(x => x.Name))})."); known = false; }
            if (!known) continue;
            var after = new DataTable { Name = now.Name, Columns = now.Columns };
            var from = new List<int>();
            var changed = new List<(int, int)>();
            var gone = new List<int>();
            var odd = new List<string>();
            for (int r = 0; r < now.Rows.Count; r++)
            {
                var row = Enumerable.Range(0, now.Columns.Count).Select(c => now.At(r, c)).ToList();
                if (what == CleanKind.Doubles && after.Rows.Any(a => columns.All(c => a[c].Equals(row[c]))) || what == CleanKind.Drop && columns.Any(c => row[c].IsNull)) { gone.Add(r); continue; }
                foreach (int c in columns)
                {
                    var (is1, made) = One(s, what, row[c], out var wrong);
                    if (wrong is not null) { odd.Add($"{now.Columns[c].Name} of row {r + 1}: {wrong}"); continue; }
                    if (is1 && !(row[c].Equals(made) && row[c].Kind == made.Kind)) { row[c] = made; changed.Add((r, c)); }
                }
                after.Rows.Add(row);
                from.Add(r);
            }
            if (odd.Count > 0 && !(what == CleanKind.Date && string.IsNullOrWhiteSpace(s.From))) Wrong(odd[0] + (odd.Count > 1 ? $" There {(odd.Count == 2 ? "is" : "are")} {odd.Count - 1} more like it." : ""));
            if (what == CleanKind.Case && s.To is not ("upper" or "lower" or "title")) Wrong("\"case\" needs \"to\": \"upper\", \"lower\" or \"title\".");
            if (what == CleanKind.Fill && s.With is null) Wrong("\"fill\" needs \"with\": the value that is put in.");
            if (what == CleanKind.Replace && s.Set is not { Count: > 0 }) Wrong("\"replace\" needs \"set\": { \"Bombay\": \"Mumbai\" }.");
            if (what == CleanKind.Date && string.IsNullOrWhiteSpace(s.From)) Wrong("\"date\" needs \"from\": how the dates are written now (\"dd/MM/yyyy\").");
            done.Add(new(now, after, from, changed, gone));
            now = after;
        }
        return (done, problems);
    }

    /// <summary>What a step makes of one cell.</summary>
    private static (bool, Datum) One(CleanStep s, CleanKind what, Datum v, out string? wrong)
    {
        wrong = null;
        if (what == CleanKind.Fill) return (v.IsNull && s.With is not null, s.With ?? v);
        if (what == CleanKind.Replace && s.Set is { } set) return set.TryGetValue(v.ToString(), out var other) && !v.IsNull ? (true, other) : (false, v);
        if (v.Kind != DatumKind.Text) return (false, v);
        string t = v.Text;
        switch (what)
        {
            case CleanKind.Trim: return (true, Datum.Of(t.Trim()));
            case CleanKind.Case:
                return (true, Datum.Of(s.To switch { "upper" => t.ToUpperInvariant(), "lower" => t.ToLowerInvariant(), "title" => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(t.ToLowerInvariant()), _ => t }));
            case CleanKind.Number:
            {
                string plain = new(t.Where(ch => !char.IsWhiteSpace(ch) && char.GetUnicodeCategory(ch) != UnicodeCategory.CurrencySymbol).ToArray());
                if (Regex.IsMatch(plain, @"^-?\d{1,3}(,\d{2,3})*,\d{3}(\.\d+)?$")) plain = plain.Replace(",", "");
                if (Regex.IsMatch(plain, @"^-?\d{1,20}(\.\d{1,9})?$")) return (true, Datum.Of(decimal.Parse(plain, NumberStyles.Float, CultureInfo.InvariantCulture)));
                wrong = $"\"{t}\" is no number: \"replace\" it first (with null when it is not known).";
                return (false, v);
            }
            case CleanKind.Date:
            {
                if (DateOnly.TryParseExact(t, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)) return (false, v);
                try { if (DateOnly.TryParseExact(t.Trim(), s.From ?? "", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) return (true, Datum.Of(d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))); }
                catch (FormatException) { }
                wrong = $"\"{t}\" is no date written as \"{s.From}\".";
                return (false, v);
            }
            default: return (false, v);
        }
    }
}

// ---------------------------------------------------------------------------------------------- splitting a wide table

/// <summary>A table made of some columns of the wide one; its rows by the row of the wide table they come from.</summary>
internal sealed record SplitPiece(string Name, IReadOnlyList<int> Columns, IReadOnlyList<int> Key, IReadOnlyList<int> Rows);

/// <summary>One split: from which piece, what decides (<paramref name="By"/>), what moves with it, and the pieces after it.</summary>
/// <param name="Partial">Only a part of the key decides (the second normal form); else a column that is no key does (the third).</param>
/// <param name="Repeats">The cells that say again what an earlier row has said, by the row of the wide table.</param>
internal sealed record SplitDone(int Of, IReadOnlyList<int> By, IReadOnlyList<int> Moved, bool Partial, IReadOnlyList<(int Row, int Column)> Repeats, IReadOnlyList<SplitPiece> After);

internal sealed class SplitStory
{
    public required DataTable Table { get; init; }
    public required SplitPiece Start { get; init; }
    public List<SplitDone> Steps { get; } = new();

    public static (SplitStory? Story, string? Problem) Of(DataTable t, TableSplit s)
    {
        int n = t.Columns.Count;
        string Names(IEnumerable<int> columns) => string.Join(", ", columns.Select(c => t.Columns[c].Name));
        var key = t.Key;
        if (key.Count == 0) return (null, $"{TableStory.Called(t)} needs its key: \"order_id: int key\" (more than one column can be a part of it).");
        for (int a = 0; a < t.Rows.Count; a++)
            for (int b = a + 1; b < t.Rows.Count; b++)
                if (key.All(c => t.At(a, c).Equals(t.At(b, c)))) return (null, $"rows {a + 1} and {b + 1} have the same key ({Names(key)}): a key is there once.");
        var rules = new List<(List<int> By, List<int> Gives)>();
        foreach (var text in s.Depends)
        {
            var sides = text.Replace("→", "->").Split("->");
            if (sides.Length != 2) return (null, $"\"{text}\" is written as \"customer_id -> customer, city\".");
            var both = new List<List<int>>();
            foreach (var side in sides)
            {
                var found = new List<int>();
                foreach (var name in side.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    if (t.Find(name) is >= 0 and var c) found.Add(c); else return (null, $"\"{text}\": there is no column \"{name}\" (there are {string.Join(", ", t.Columns.Select(x => x.Name))}).");
                if (found.Count == 0) return (null, $"\"{text}\" is written as \"customer_id -> customer, city\".");
                both.Add(found);
            }
            // The rows have to keep to it, or the split would lose something.
            for (int a = 0; a < t.Rows.Count; a++)
                for (int b = a + 1; b < t.Rows.Count; b++)
                    if (both[0].All(c => t.At(a, c).Equals(t.At(b, c))) && both[1].FirstOrDefault(c => !t.At(a, c).Equals(t.At(b, c)), -1) is >= 0 and var broken)
                        return (null, $"\"{text}\" does not hold: rows {a + 1} and {b + 1} have the same {Names(both[0])}, and {t.Columns[broken].Name} is {t.At(a, broken)} in one and {t.At(b, broken)} in the other.");
            rules.Add((both[0], both[1]));
        }
        if (rules.Count == 0) return (null, "\"split\" needs \"depends\": what decides what ([\"customer_id -> customer, city\"]).");
        HashSet<int> Closure(IEnumerable<int> of)
        {
            var known = of.ToHashSet();
            for (bool more = true; more;)
            {
                more = false;
                foreach (var (by, gives) in rules) if (by.All(known.Contains)) foreach (int g in gives) more |= known.Add(g);
                // The key decides the whole row: that is what makes it the key.
                if (known.Count < n && key.All(known.Contains)) { for (int c = 0; c < n; c++) known.Add(c); more = true; }
            }
            return known;
        }
        foreach (int c in key.Count > 1 ? key : Array.Empty<int>())
            if (Closure(key.Where(k => k != c)) is var less && Enumerable.Range(0, n).All(less.Contains)) return (null, $"the key is larger than it has to be: {Names(key.Where(k => k != c))} decides everything already.");

        string Called(IReadOnlyList<int> by)
        {
            foreach (var (names, called) in s.Names)
                if (names.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(t.Find).ToHashSet().SetEquals(by)) return called;
            string first = t.Columns[by[0]].Name;
            foreach (var end in new[] { "_id", " id", "Id", " code", "_code" }) if (first.Length > end.Length && first.EndsWith(end, StringComparison.Ordinal)) return first[..^end.Length];
            return first;
        }
        var pieces = new List<SplitPiece> { new(t.Name, Enumerable.Range(0, n).ToList(), key, Enumerable.Range(0, t.Rows.Count).ToList()) };
        var story = new SplitStory { Table = t, Start = pieces[0] };
        while (true)
        {
            (int Piece, List<int> By, List<int> Moved, bool Partial)? best = null;
            for (int p = 0; p < pieces.Count; p++)
                foreach (var (by, _) in rules)
                {
                    var piece = pieces[p];
                    if (!by.All(piece.Columns.Contains)) continue;
                    var gives = Closure(by);
                    // What decides everything in it is a key of it, whether it is called one or not.
                    if (piece.Columns.All(gives.Contains)) continue;
                    var moved = piece.Columns.Where(c => gives.Contains(c) && !by.Contains(c) && !piece.Key.Contains(c)).ToList();
                    if (moved.Count == 0) continue;
                    bool partial = by.All(piece.Key.Contains);
                    // First what a part of the key decides, then the rest; and of those the one that takes most with it.
                    if (best is not { } b || partial && !b.Partial || partial == b.Partial && moved.Count > b.Moved.Count) best = (p, by, moved, partial);
                }
            if (best is not var (of, decides, moves, part)) break;
            var old = pieces[of];
            var seen = new List<int>();
            var repeats = new List<(int, int)>();
            foreach (int r in old.Rows)
                if (seen.Any(x => decides.All(c => t.At(x, c).Equals(t.At(r, c))))) repeats.AddRange(moves.Select(c => (r, c))); else seen.Add(r);
            pieces[of] = old with { Columns = old.Columns.Where(c => !moves.Contains(c)).ToList() };
            pieces.Add(new(Called(decides), decides.Concat(moves).ToList(), decides, seen));
            story.Steps.Add(new(of, decides, moves, part, repeats, pieces.ToList()));
        }
        if (story.Steps.Count == 0) return (null, "nothing has to be split: only the whole key decides anything.");
        return (story, null);
    }
}

// ---------------------------------------------------------------------------------------------- an index

/// <summary>A node of an index: its keys; the nodes under it, or (at the bottom) the row each key points at.</summary>
internal sealed class IndexNode
{
    public required int Id { get; init; }
    public int Level { get; init; }
    public List<Datum> Keys { get; } = new();
    public List<IndexNode> Under { get; } = new();
    public List<int> Rows { get; } = new();
    public IndexNode? Next { get; set; }
    public bool Leaf => Under.Count == 0;
}

/// <summary>An index as databases keep it: every key at the bottom, in order, with its row; the nodes over them say where to go on.</summary>
internal sealed class IndexTree
{
    public required IndexNode Root { get; init; }
    /// <summary>The nodes level by level, the root first.</summary>
    public required IReadOnlyList<IReadOnlyList<IndexNode>> Levels { get; init; }

    public static IndexTree Build(IEnumerable<(Datum Key, int Row)> entries, int most)
    {
        var sorted = entries.ToList();
        sorted.Sort((a, b) => Datum.Order(a.Key, b.Key) is not 0 and var way ? way : a.Row.CompareTo(b.Row));
        int next = 0;
        // Shared out evenly, so that no node is nearly empty.
        static IEnumerable<int> Shares(int things, int most) { int parts = Math.Max(1, (things + most - 1) / most); for (int p = 0; p < parts; p++) yield return things / parts + (p < things % parts ? 1 : 0); }
        var level = new List<IndexNode>();
        int at = 0;
        foreach (int share in Shares(sorted.Count, most))
        {
            var leaf = new IndexNode { Id = next++ };
            foreach (var (key, row) in sorted.Skip(at).Take(share)) { leaf.Keys.Add(key); leaf.Rows.Add(row); }
            at += share;
            if (level.Count > 0) level[^1].Next = leaf;
            level.Add(leaf);
        }
        var levels = new List<IReadOnlyList<IndexNode>> { level };
        while (level.Count > 1)
        {
            var over = new List<IndexNode>();
            at = 0;
            foreach (int share in Shares(level.Count, most + 1))
            {
                var node = new IndexNode { Id = next++, Level = levels.Count };
                node.Under.AddRange(level.Skip(at).Take(share));
                // Between two nodes stands the smallest key of the right one.
                node.Keys.AddRange(node.Under.Skip(1).Select(First));
                at += share;
                over.Add(node);
            }
            levels.Insert(0, over);
            level = over;
        }
        return new() { Root = level[0], Levels = levels };
    }

    private static Datum First(IndexNode n) => n.Leaf ? n.Keys[0] : First(n.Under[0]);

    /// <summary>The way down to the first place where a value can be: each node, and the one under it that is taken (−1 at the bottom).</summary>
    public IReadOnlyList<(IndexNode Node, int Take)> Walk(Datum value)
    {
        var way = new List<(IndexNode, int)>();
        for (var n = Root; ;)
        {
            if (n.Leaf) { way.Add((n, -1)); return way; }
            // To the right of every key that is not larger; the same key can begin in the node before.
            int take = n.Keys.Count(k => Datum.Order(k, value) <= 0);
            while (take > 0 && Datum.Order(n.Keys[take - 1], value) == 0 && Last(n.Under[take - 1]) is var last && Datum.Order(last, value) == 0) take--;
            way.Add((n, take));
            n = n.Under[take];
        }
    }

    private static Datum Last(IndexNode n) => n.Leaf ? n.Keys[^1] : Last(n.Under[^1]);

    /// <summary>What a lookup reads: the nodes on its way, further leaves for more than one key, and the rows it finds.</summary>
    public (IReadOnlyList<(IndexNode Node, int Take)> Way, IReadOnlyList<IndexNode> Leaves, IReadOnlyList<(IndexNode Leaf, int Key)> Found) Look(Datum from, Datum to)
    {
        var way = Walk(from);
        var leaves = new List<IndexNode>();
        var found = new List<(IndexNode, int)>();
        for (var leaf = way[^1].Node; leaf is not null; leaf = leaf.Next)
        {
            leaves.Add(leaf);
            for (int k = 0; k < leaf.Keys.Count; k++) if (Datum.Order(leaf.Keys[k], from) >= 0 && Datum.Order(leaf.Keys[k], to) <= 0) found.Add((leaf, k));
            if (Datum.Order(leaf.Keys[^1], to) > 0 || leaf.Next is not { } more || Datum.Order(more.Keys[0], to) > 0) break;
        }
        return (way, leaves, found);
    }

    /// <summary>How many levels an index of so many rows has, when a node holds so many keys.</summary>
    public static int Height(double rows, double keys)
    {
        int levels = 1;
        for (double nodes = Math.Ceiling(rows / keys); nodes > 1; nodes = Math.Ceiling(nodes / (keys + 1))) levels++;
        return levels;
    }
}

// ---------------------------------------------------------------------------------------------- a query's plan

/// <summary>A step of a plan: what it does, how many rows it gives on, what it costs, and the steps its rows come from.</summary>
internal sealed record PlanNode(string Step, string? Detail, double Rows, double Cost, IReadOnlyList<PlanNode> From)
{
    public IEnumerable<PlanNode> All => From.SelectMany(f => f.All).Append(this);
    public int Depth => 1 + From.Select(f => f.Depth).DefaultIfEmpty(0).Max();

    public static PlanNode Given(PlanStep s) => new(s.Step, s.Detail, s.Rows, s.Cost, s.From.Select(Given).ToList());

    /// <summary>
    /// A plan a database could take for a query on the given rows. Conditions on one table are used while it is read; an index
    /// is used where one is named and it helps; two tables are joined with a hash table where one value has to be the same.
    /// A step costs the rows it handles: a table its rows, an index its levels and the rows found, a sort its comparisons.
    /// </summary>
    public static PlanNode Of(SqlQuery q, IReadOnlyList<DataTable> tables, SqlHabits habits, IReadOnlyList<string> indexes)
    {
        var whole = SqlRun.Of(q, tables, habits);
        var sources = q.Sources.ToList();
        int n = sources.Count;
        var parts = new List<SqlExpr>();
        void Split(SqlExpr e) { if (e.Kind == SqlKind.And) { Split(e.Of[0]); Split(e.Of[1]); } else parts.Add(e); }
        if (q.Where is { } where) Split(where);
        HashSet<int> Uses(SqlExpr e) => e.All.Where(x => x.Kind == SqlKind.Column).Select(x => whole.Fields[x.Index].Source).ToHashSet();
        // A condition can be used before the join when the join puts no NULLs in that table's place.
        bool Early(int s) => (s == 0 || q.Joins[s - 1].Kind is JoinKind.Inner or JoinKind.Cross or JoinKind.Right) && q.Joins.Skip(s).All(j => j.Kind is JoinKind.Inner or JoinKind.Cross or JoinKind.Left);
        var early = parts.ToLookup(p => Uses(p) is { Count: 1 } one && Early(one.First()) ? one.First() : -1);
        var known = new List<(int Table, int Column)>();
        foreach (var index in indexes)
        {
            int dot = index.LastIndexOf('.');
            var t = SqlRun.Find(tables, dot < 0 ? tables[0].Name : index[..dot]);
            int c = t.Find(index[(dot + 1)..]);
            if (c < 0) throw new SqlProblem($"the index \"{index}\": {TableStory.Called(t)} has no column {index[(dot + 1)..]}.");
            known.Add((tables.ToList().IndexOf(t), c));
        }
        bool Indexed(int source, int column) => known.Any(k => ReferenceEquals(tables[k.Table], whole.Sources[source]) && k.Column == column);
        int Levels(int source) => IndexTree.Height(Math.Max(1, whole.Sources[source].Rows.Count), 3);
        string Shown(int s) => sources[s].Alias == sources[s].Table ? sources[s].Table : $"{sources[s].Table} {sources[s].Alias}";

        // Each table: read whole, or looked up in an index.
        var less = new List<DataTable>();
        var reads = new List<PlanNode>();
        for (int s = 0; s < n; s++)
        {
            var table = whole.Sources[s];
            var tests = early[s].ToList();
            var single = new SqlRun { Query = q, Sources = whole.Sources, Habits = habits };
            single.Fields.AddRange(whole.Fields);
            int first = whole.Fields.FindIndex(f => f.Source == s);
            bool Passes(int row, SqlExpr test) { var cells = new Datum[whole.Fields.Count]; for (int c = 0; c < table.Columns.Count; c++) cells[first + c] = table.At(row, c); return single.Holds(test, cells); }
            var rows = Enumerable.Range(0, table.Rows.Count).ToList();
            int by = tests.FindIndex(t => t.Kind == SqlKind.Compare && t.Name is "=" or "<" or "<=" or ">" or ">=" && t.Of[0].Kind == SqlKind.Column && t.Of[1].All.All(x => x.Kind != SqlKind.Column) && Indexed(s, whole.Fields[t.Of[0].Index].Column)
                || t.Kind == SqlKind.Between && !t.Not && t.Of[0].Kind == SqlKind.Column && Indexed(s, whole.Fields[t.Of[0].Index].Column));
            var kept = rows.Where(r => tests.All(t => Passes(r, t))).ToList();
            int found = by < 0 ? rows.Count : rows.Count(r => Passes(r, tests[by]));
            string Written(IEnumerable<SqlExpr> of) => string.Join(" AND ", of.Select(q.Written));
            if (by >= 0 && Levels(s) + found < rows.Count)
                reads.Add(new($"Look up in the index of {Shown(s)}", Written(tests), kept.Count, Levels(s) + found, Array.Empty<PlanNode>()));
            else reads.Add(new($"Read all of {Shown(s)}", tests.Count > 0 ? "keep " + Written(tests) : null, kept.Count, rows.Count, Array.Empty<PlanNode>()));
            less.Add(new DataTable { Name = $"{s}", Columns = table.Columns, Rows = kept.Select(r => Enumerable.Range(0, table.Columns.Count).Select(c => table.At(r, c)).ToList()).ToList() });
        }

        // The same query on the rows that are left: how many rows each step gives on.
        var rest = early[-1].ToList();
        var again = new SqlQuery { Text = q.Text, Distinct = q.Distinct, From = new("0", sources[0].Alias), Having = q.Having, Limit = q.Limit, Offset = q.Offset, Where = rest.Count == 0 ? null : rest.Aggregate((a, b) => new SqlExpr { Kind = SqlKind.And, Name = "AND", Of = new[] { a, b }, From = a.From, To = b.To }) };
        again.Items.AddRange(q.Items);
        again.Joins.AddRange(q.Joins.Select((j, i) => j with { Source = new($"{i + 1}", sources[i + 1].Alias) }));
        again.GroupBy.AddRange(q.GroupBy);
        again.OrderBy.AddRange(q.OrderBy);
        var run = SqlRun.Of(again, less, habits);
        if (string.Join("\n", run.Rows.Select(r => string.Join("\t", r)).Order(StringComparer.Ordinal)) != string.Join("\n", whole.Rows.Select(r => string.Join("\t", r)).Order(StringComparer.Ordinal)) && q.Limit is null)
            throw new SqlProblem("its plan cannot be worked out here.");

        var plan = reads[0];
        for (int j = 0; j < q.Joins.Count; j++)
        {
            var join = q.Joins[j];
            double left = run.Joined[j].Count, right = less[j + 1].Rows.Count, together = run.Joined[j + 1].Count;
            // One value of the new table that has to be the same as one of those before it.
            int mine = -1;
            if (join.Using is { } name) mine = whole.Sources[j + 1].Find(name);
            else if (join.On is { Kind: SqlKind.Compare, Name: "=" } on && on.Of.All(o => o.Kind == SqlKind.Column))
            {
                var both = on.Of.Select(o => whole.Fields[o.Index]).ToList();
                if (both.Count(f => f.Source == j + 1) == 1) mine = both.First(f => f.Source == j + 1).Column;
            }
            string? match = join.Using is { } u ? $"{u} = {u}" : join.On is { } written ? q.Written(written) : null;
            string kind = join.Kind == JoinKind.Inner ? "Join" : join.Kind.ToString() + " join";
            if (mine < 0) { plan = new($"{kind}, row by row", match, together, left * right, new[] { plan, reads[j + 1] }); continue; }
            double found = 0;
            if (Indexed(j + 1, mine) && join.Kind is JoinKind.Inner or JoinKind.Left)
            {
                int at = whole.Fields.FindIndex(f => f.Source == j + 1) + mine;
                int other = join.On is { } o2 ? o2.Of.First(x => x.Index != at).Index : whole.Fields.FindIndex(f => f.Source <= j && f.Name.Equals(join.Using, StringComparison.OrdinalIgnoreCase));
                foreach (var row in run.Joined[j]) found += whole.Sources[j + 1].Rows.Count(r => mine < r.Count && !r[mine].IsNull && r[mine].Equals(row.Cells[other]));
                double looks = left * Levels(j + 1) + found;
                // Instead of reading the whole table and putting it in a hash table.
                if (looks + together < reads[j + 1].Cost + left + right)
                {
                    double met = run.Joined[j + 1].Count(r => r.From[j + 1] >= 0);
                    var look = new PlanNode($"Look up in the index of {Shown(j + 1)}", early[j + 1].Any() ? "keep " + string.Join(" AND ", early[j + 1].Select(q.Written)) : $"once for each of {left:0} rows", met, looks, Array.Empty<PlanNode>());
                    plan = new(kind, match, together, together, new[] { plan, look });
                    continue;
                }
            }
            plan = new($"{kind} with a hash table", match, together, left + right, new[] { plan, reads[j + 1] });
        }
        double now = run.Joined[^1].Count;
        void Next(string step, string? detail, double rows, double cost) { plan = new(step, detail, rows, cost, new[] { plan }); now = rows; }
        if (rest.Count > 0) Next("Filter", string.Join(" AND ", rest.Select(q.Written)), run.Kept.Count, now);
        if (run.Groups is { } groups) Next(q.GroupBy.Count > 0 ? "Group" : "Add up", q.GroupBy.Count > 0 ? "by " + string.Join(", ", q.GroupBy.Select(q.Written)) : string.Join(", ", run.Totals.Select(q.Written)), groups.Count, now);
        if (q.Having is { } have) Next("Filter the groups", q.Written(have), run.Made.Count, now);
        if (q.Distinct) Next("Remove doubles", null, run.Distinct.Count, now);
        if (q.OrderBy.Count > 0) Next("Sort", "by " + string.Join(", ", q.OrderBy.Select(o => q.Written(o.Value) + (o.Down ? " DESC" : ""))), now, now < 2 ? now : Math.Ceiling(now * Math.Log2(now)));
        if (q.Limit is not null) Next(run.Result.Count == 1 ? "Keep the first row" : $"Keep the first {q.Limit} rows", q.Offset > 0 ? $"after the first {q.Offset}" : null, run.Result.Count, run.Result.Count);
        return plan;
    }
}

// ---------------------------------------------------------------------------------------------- documents as tables

/// <summary>Documents as tables: their single values in one, each list they hold in one of its own, linked by the document's key.</summary>
internal sealed record DocumentTables(IReadOnlyList<DataNode> Documents, bool ByKey, IReadOnlyList<DataTable> Tables, IReadOnlyList<IReadOnlyList<int>> DocumentOf)
{
    public static (DocumentTables? Made, string? Problem) Of(DataNode root, string? name)
    {
        // An object of objects or values: data kept by its key. A list: documents.
        bool byKey = root.Fields is not null;
        var documents = root.Fields ?? root.Items ?? new();
        if (documents.Count == 0) return (null, "it needs a list of documents ([ { \"id\": 1, \"name\": \"Asha\" } ]), or data by key ({ \"cart:7\": { \"items\": 3 } }).");
        if (!byKey && documents.FindIndex(d => d.Fields is not { Count: > 0 }) is >= 0 and var plain) return (null, $"document {plain + 1} has no named fields ({{ \"id\": 1 }}).");
        var main = new DataTable { Name = name ?? (byKey ? "" : "documents") };
        var lists = new List<(string Name, DataTable Table, List<int> Of)>();
        string id = byKey ? "key" : documents[0].Fields!.FirstOrDefault(f => f.IsValue && string.Equals(f.Name, "id", StringComparison.OrdinalIgnoreCase) || f.Name == "_id")?.Name ?? documents[0].Fields!.FirstOrDefault(f => f.IsValue)?.Name ?? "";
        if (id.Length == 0) return (null, "each document needs a value that tells it from the others (\"id\").");
        if (!byKey && documents.FindIndex(d => d.Field(id) is not { IsValue: true }) is >= 0 and var without) return (null, $"document {without + 1} has no \"{id}\", which tells the documents apart.");
        main.Columns.Add(new() { Name = id, Key = true });
        int Column(DataTable t, string wanted) { int c = t.Find(wanted); if (c < 0) { t.Columns.Add(new() { Name = wanted }); c = t.Columns.Count - 1; } return c; }
        static void Put(List<Datum> row, int column, Datum value) { while (row.Count <= column) row.Add(Datum.Null); row[column] = value; }
        for (int d = 0; d < documents.Count; d++)
        {
            var doc = documents[d];
            var key = byKey ? Datum.Of(doc.Name ?? "") : doc.Field(id)!.Datum;
            var row = new List<Datum> { key };
            void Fill(DataNode of, string before, DataTable into, List<Datum> to)
            {
                foreach (var f in of.Fields!)
                {
                    string called = before + f.Name;
                    if (f.IsValue) { if (into != main || byKey || !called.Equals(id, StringComparison.OrdinalIgnoreCase)) Put(to, Column(into, called), f.Datum); }
                    else if (f.Fields is not null) Fill(f, called + ".", into, to);
                    else
                    {
                        // A list goes to a table of its own, each item with the key of its document.
                        var list = lists.FirstOrDefault(l => l.Name == called);
                        if (list.Table is null) { list = (called, new DataTable { Name = called }, new()); list.Table.Columns.Add(new() { Name = byKey ? "key" : (name is { Length: > 0 } n ? One(n) + "_" : "") + id, Links = $"{main.Name}.{id}" }); lists.Add(list); }
                        foreach (var item in f.Items!)
                        {
                            var one = new List<Datum> { key };
                            if (item.IsValue) Put(one, Column(list.Table, One(called)), item.Datum);
                            else if (item.Fields is not null) Fill(item, "", list.Table, one);
                            list.Table.Rows.Add(one);
                            list.Of.Add(d);
                        }
                    }
                }
            }
            if (doc.Fields is not null) Fill(doc, "", main, row);
            else if (doc.IsValue) Put(row, Column(main, "value"), doc.Datum);
            else return (null, $"\"{doc.Name}\" is a list: give it a name inside an object ({{ \"items\": [ … ] }}).");
            main.Rows.Add(row);
        }
        foreach (var t in lists.Select(l => l.Table).Append(main)) foreach (var r in t.Rows) while (r.Count < t.Columns.Count) r.Add(Datum.Null);
        for (int a = 0; a < main.Rows.Count; a++) for (int b = a + 1; b < main.Rows.Count; b++) if (main.Rows[a][0].Equals(main.Rows[b][0])) return (null, $"two documents have the {id} {main.Rows[a][0]}.");
        return (new(documents, byKey, lists.Select(l => l.Table).Prepend(main).ToList(), lists.Select(l => (IReadOnlyList<int>)l.Of).Prepend(Enumerable.Range(0, documents.Count).ToList()).ToList()), null);
    }

    /// <summary>"orders" is one "order": only the plain s at the end goes.</summary>
    private static string One(string name) => name.Length > 3 && name.EndsWith('s') && !name.EndsWith("ss", StringComparison.Ordinal) && !name.EndsWith("ies", StringComparison.Ordinal) ? name[..^1] : name;
}

// ---------------------------------------------------------------------------------------------- what operations cost

/// <summary>A cost in Big-O: how it is written, how fast it grows (0 not at all … 7 fastest), and how many steps it is.</summary>
internal sealed record Growth(string Tex, int Rank, Func<double, double>? Log10)
{
    private static double Fact(double n) { double sum = 0; for (int k = 2; k <= Math.Min(n, 1e6); k++) sum += Math.Log10(k); return sum; }

    private static readonly (string Name, string Tex, int Rank, Func<double, double> Log10)[] Known =
    {
        ("1", "1", 0, _ => 0), ("log n", @"\log n", 1, n => Math.Log10(Math.Max(1, Math.Log2(n)))), ("sqrt n", @"\sqrt{n}", 2, n => Math.Log10(n) / 2), ("n", "n", 3, Math.Log10),
        ("n log n", @"n \log n", 4, n => Math.Log10(n) + Math.Log10(Math.Max(1, Math.Log2(n)))), ("n^2", "n^2", 5, n => 2 * Math.Log10(n)), ("n^3", "n^3", 5, n => 3 * Math.Log10(n)), ("2^n", "2^n", 6, n => n * Math.Log10(2)), ("n!", "n!", 7, Fact),
    };

    /// <summary>"log n", "O(n log n)", "n²"; what is not among the known ones is written as it stands, without a number.</summary>
    public static Growth? Read(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        string t = text.Trim();
        if (t.StartsWith("O(", StringComparison.OrdinalIgnoreCase) && t.EndsWith(')')) t = t[2..^1].Trim();
        t = Regex.Replace(t.Replace("²", "^2").Replace("³", "^3").Replace("ⁿ", "^n").Replace("√n", "sqrt n").Replace("sqrt(n)", "sqrt n").Replace("·", " ").Replace("*", " "), @"\s+", " ");
        t = Regex.Replace(t, @"\blog\(?n\)?", "log n");
        if (Known.FirstOrDefault(k => k.Name == t) is { Name: not null } known) return new($"O({known.Tex})", known.Rank, known.Log10);
        if (!Regex.IsMatch(t, @"^[A-Za-z0-9 +^!()/]{1,16}$")) return null;
        return new($"O({Regex.Replace(t, @"\blog\b", @"\log")})", -1, null);
    }

    /// <summary>How many steps for so many things: "1,000", or a power of ten when it is too long to read.</summary>
    public (string Text, bool Power)? Steps(double n, NumberStyle style)
    {
        if (Log10 is null) return null;
        double log = Log10(n);
        return log < 9.0001 ? (style.Write(Math.Round(Math.Pow(10, log)), 0), false) : ($"10^{{{Math.Floor(log).ToString("0", CultureInfo.InvariantCulture)}}}", true);
    }
}
