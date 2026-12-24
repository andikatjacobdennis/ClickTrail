using System.Text.RegularExpressions;

namespace ClickTrail.Core.Video;

// Secrets in tables: the cells under a secret's name, in rows, in changes, in documents and in data files. What would
// depend on such a value cannot be worked out any more, and that is said instead of showing something wrong.

public sealed partial class TableScene
{
    /// <summary>The columns whose values are secrets: they are dots here.</summary>
    internal HashSet<string> SecretColumns { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>What is worked out from a column that is only dots.</summary>
    internal IEnumerable<string> SecretProblems()
    {
        if (SecretColumns.Count == 0) yield break;
        string? Secret(IEnumerable<string?> names) => names.OfType<string>().Select(n => n.Trim().Split('.')[^1].Split(' ')[0]).FirstOrDefault(SecretColumns.Contains);
        IEnumerable<string?> In(IEnumerable<SqlExpr?> parts) => parts.OfType<SqlExpr>().SelectMany(e => e.All).Where(e => e.Kind == SqlKind.Column).Select(e => e.Name);
        string Told(string part, string name) => $"\"{part}\" uses \"{name}\", which is a secret: its values are dots in a video, so what depends on them cannot be worked out. Use another column there, or invent the values and leave the name out of \"secrets\".";
        if (Query is { } text && Sql(() => SqlReader.Query(text)) is { } q)
        {
            // Selecting it is fine: its cells are dots there too. Everything else needs its value.
            var used = In(q.Items.Where(i => i.Value is { Kind: not SqlKind.Column } || q.Distinct).Select(i => i.Value).Concat(q.Joins.Select(j => j.On)).Append(q.Where).Concat(q.GroupBy).Append(q.Having).Concat(q.OrderBy.Select(o => o.Value)))
                .Concat(q.Joins.Select(j => j.Using));
            if (Secret(used) is { } name) yield return Told("query", name);
        }
        if (Join is { } on && Secret(on.Split('=')) is { } joined) yield return Told("join", joined);
        if (Index is { } index && Secret(new[] { index.Column }) is { } looked) yield return Told("index", looked);
        if (Split is { } split && Secret(split.Depends.OfType<string>().SelectMany(d => d.Split(new[] { "->", "→", "," }, StringSplitOptions.None))) is { } decides) yield return Told("split", decides);
        foreach (var step in Steps.OfType<TableStep>())
        {
            if (step.Sort is { } sort && Secret(sort.Split(',')) is { } sorted) yield return Told("sort", sorted);
            if (step.Run is { } run && Sql(() => SqlReader.Change(run)) is { Where: { } where } && Secret(In(new[] { where })) is { } asked) yield return Told("run", asked);
        }
        foreach (var c in Clean?.OfType<CleanStep>() ?? Enumerable.Empty<CleanStep>())
            if (c.Do is CleanKind.Number or CleanKind.Date && Secret(c.Columns ?? new()) is { } made) yield return Told("clean", made);
    }

    /// <summary>A statement, or null for one that cannot be read: that is told elsewhere.</summary>
    private static T? Sql<T>(Func<T> read) where T : class
    {
        try { return read(); }
        catch (SqlProblem) { return null; }
    }
}

internal static partial class SecretText
{
    internal sealed partial class Rules
    {
        /// <summary>Hides the cells of a table scene; the walk through its texts comes after.</summary>
        internal void Table(TableScene t)
        {
            foreach (var table in t.All.Where(x => x is not null)) Cells(table, t.SecretColumns);
            foreach (var step in t.Steps.OfType<TableStep>())
            {
                var table = t.All.FirstOrDefault(x => step.Table is null || x.Name.Equals(step.Table, StringComparison.OrdinalIgnoreCase));
                if (step.Add is { } row) Cells(row, table?.Columns, t.SecretColumns);
                Set(step.Set, null);
                (step.Change, step.Delete) = (Safe(step.Change), Safe(step.Delete));
            }
            if (t.Index is { } index) (index.Find, index.To) = (Safe(index.Find, Named(index.Column)), Safe(index.To, Named(index.Column)));
            foreach (var c in t.Clean?.OfType<CleanStep>() ?? Enumerable.Empty<CleanStep>())
            {
                bool secret = c.Columns?.Any(Named) == true;
                c.With = Safe(c.With, secret);
                Set(c.Set, secret);
            }
            if (t.Documents is { } documents) Node(documents);
            if (t.File is { } file) File(file, t.SecretColumns);
        }

        private void Cells(DataTable table, HashSet<string> secret)
        {
            foreach (var row in table.Rows ?? new()) if (row is not null) Cells(row, table.Columns, secret);
            foreach (var c in table.Columns ?? new()) if (c is not null && Named(c.Name)) secret.Add(c.Name);
        }

        /// <summary>A row: every cell under a secret's name, and the cell after one ("DB_PASSWORD", its value).</summary>
        private void Cells(List<Datum> row, List<DataColumn>? columns, HashSet<string> secret)
        {
            for (int i = 0; i < row.Count; i++)
            {
                var was = row[i];
                row[i] = Safe(was, i > 0 && row[i - 1].Kind == DatumKind.Text && Named(row[i - 1].Text) || columns is not null && i < columns.Count && Named(columns[i]?.Name));
                if (!row[i].Equals(was) && columns is not null && i < columns.Count && columns[i] is { Name.Length: > 0 } c) secret.Add(c.Name);
            }
        }

        private void Set(Dictionary<string, Datum>? set, bool? secret)
        {
            foreach (var key in set?.Keys.ToList() ?? new()) set![key] = Safe(set[key], secret ?? Named(key));
        }

        private void Node(DataNode n)
        {
            // Its text is hidden as every other one that has a name; a number has to become a text first.
            if (n.IsValue && n.Value is null && Safe(n.Plain, Named(n.Name)) is { Kind: DatumKind.Text } safe) (n.Value, n.Plain) = (safe.Text, Datum.Null);
            foreach (var part in (n.Fields ?? new()).Concat(n.Items ?? new())) if (part is not null) Node(part);
        }

        private Datum? Safe(Datum? value, bool secret = false) => value is { } v ? Safe(v, secret) : null;

        private Datum Safe(Datum v, bool secret)
        {
            if (v.IsNull) return v;
            string text = v.ToString();
            if (secret) return text.Length == 0 || Reference(text) ? v : Datum.Of(Dots);
            // A value is found wherever it stands, also in a cell that is a number.
            string safe = Text(text, "");
            return safe == text ? v : Datum.Of(safe);
        }

        /// <summary>A data file, by its columns too: what stands under a secret's name goes, line by line.</summary>
        private void File(DataFile file, HashSet<string> secret)
        {
            string Whole(string text)
            {
                var lines = text.Replace("\r\n", "\n").Split('\n').ToList();
                return Text(string.Join("\n", DataRead.Without(file, lines, Named, Dots, secret) ?? lines), "Output");
            }
            file.Hide = Whole;
            if (file.Text is { } own) file.Text = Whole(string.Join("\n", own.Select(l => l ?? ""))).Split('\n').ToList();
            // Which of its columns are secrets is asked for before it is shown: it is read now, when it can be found from here.
            else if (Path.IsPathFullyQualified(file.Path ?? "") && System.IO.File.Exists(file.Path)) file.Lines();
        }
    }
}
