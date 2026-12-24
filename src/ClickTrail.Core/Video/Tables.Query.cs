using System.Globalization;
using System.Text;

namespace ClickTrail.Core.Video;

/// <summary>Why a query cannot be read or worked out, in words for its author.</summary>
internal sealed class SqlProblem : Exception
{
    public SqlProblem(string says) : base(says) { }
}

/// <summary>What the databases do differently, as the author says it is in this lesson; null: a query that depends on it is told as a problem.</summary>
internal sealed record SqlHabits(bool? IgnoreCase = null, bool? NullsFirst = null)
{
    public static readonly SqlHabits None = new();
}

// ---------------------------------------------------------------------------------------------- what a query says

internal enum SqlKind { Value, Column, Work, Minus, Compare, And, Or, Not, Null, Like, In, Between, Call }

/// <summary>A part of a query that has a value: a number, a column, a comparison, a total.</summary>
internal sealed class SqlExpr
{
    public required SqlKind Kind { get; init; }
    /// <summary>A column's or a function's name, or the sign (=, +, ||).</summary>
    public string Name { get; init; } = "";
    /// <summary>The table's name in front of a column's.</summary>
    public string? Table { get; init; }
    public Datum Value { get; init; }
    /// <summary>NOT LIKE, NOT IN, NOT BETWEEN, IS NOT NULL.</summary>
    public bool Not { get; init; }
    public bool Distinct { get; init; }
    /// <summary>COUNT(*).</summary>
    public bool Star { get; init; }
    public IReadOnlyList<SqlExpr> Of { get; init; } = Array.Empty<SqlExpr>();
    /// <summary>Where it is written in the query.</summary>
    public int From { get; init; }
    public int To { get; init; }
    /// <summary>A column's place among the columns of all the tables; worked out when the query runs.</summary>
    public int Index { get; set; } = -1;

    public static readonly IReadOnlyList<string> Totals = new[] { "COUNT", "SUM", "AVG", "MIN", "MAX" };
    public bool IsTotal => Kind == SqlKind.Call && Totals.Contains(Name);
    /// <summary>It, and everything in it.</summary>
    public IEnumerable<SqlExpr> All => Of.SelectMany(o => o.All).Prepend(this);

    /// <summary>The same for two that mean the same: SUM(total) in SELECT and in HAVING.</summary>
    public string Same => Kind switch
    {
        SqlKind.Value => $"{Value.Kind}:{Value}",
        SqlKind.Column => Index >= 0 ? "#" + Index.ToString(CultureInfo.InvariantCulture) : $"{Table}.{Name}".ToLowerInvariant(),
        _ => $"{(Not ? "not " : "")}{Kind} {Name}{(Distinct ? " distinct" : "")}{(Star ? " *" : "")}({string.Join(",", Of.Select(o => o.Same))})",
    };
}

internal sealed record SqlSource(string Table, string Alias);
internal sealed record SqlJoin(JoinKind Kind, SqlSource Source, SqlExpr? On, string? Using);
/// <summary>One thing that is selected: a value (with its alias), or every column (of one table).</summary>
internal sealed record SqlItem(SqlExpr? Value, string? Alias, string? AllOf, string Written);
internal sealed record SqlOrder(SqlExpr Value, bool Down, bool? NullsFirst);
/// <summary>A clause and where it is written.</summary>
internal sealed record SqlClause(string Name, int From, int To);

internal sealed class SqlQuery
{
    public string Text { get; init; } = "";
    public bool Distinct { get; set; }
    public List<SqlItem> Items { get; } = new();
    public SqlSource From { get; set; } = new("", "");
    public List<SqlJoin> Joins { get; } = new();
    public SqlExpr? Where { get; set; }
    public List<SqlExpr> GroupBy { get; } = new();
    public SqlExpr? Having { get; set; }
    public List<SqlOrder> OrderBy { get; } = new();
    public int? Limit { get; set; }
    public int Offset { get; set; }
    /// <summary>The clauses as they are written, SELECT first.</summary>
    public List<SqlClause> Clauses { get; } = new();

    public IEnumerable<SqlSource> Sources => Joins.Select(j => j.Source).Prepend(From);
    /// <summary>An expression as the query writes it; a column that * stands for by its own name.</summary>
    public string Written(SqlExpr e) => e.To == 0 ? $"{e.Table}.{e.Name}" : string.Join(' ', Text[e.From..e.To].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>The clauses in the order they are worked out: FROM and its joins, WHERE, GROUP BY, HAVING, SELECT, ORDER BY, LIMIT.</summary>
    public IReadOnlyList<int> Working
    {
        get
        {
            static int Turn(string name) => name switch { "FROM" => 0, "WHERE" => 2, "GROUP BY" => 3, "HAVING" => 4, "SELECT" => 5, "ORDER BY" => 6, "LIMIT" => 7, _ => 1 };
            return Enumerable.Range(0, Clauses.Count).OrderBy(i => Turn(Clauses[i].Name)).ThenBy(i => i).ToList();
        }
    }

    /// <summary>
    /// The query as it is shown: every clause on a line of its own, a long one broken after a comma or before AND and OR
    /// (what goes on is set in by two); with each line's clause. The author's own line breaks are kept.
    /// </summary>
    public IReadOnlyList<(string Text, int Clause)> Lines(int most)
    {
        var made = new List<(string, int)>();
        for (int c = 0; c < Clauses.Count; c++)
        {
            int to = c + 1 < Clauses.Count ? Clauses[c + 1].From : Text.Length;
            bool first = true;
            foreach (var raw in Text[Clauses[c].From..to].Replace("\r", "").Split('\n'))
            {
                string line = string.Join(' ', raw.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
                if (line.Length == 0) continue;
                while (line.Length > 0)
                {
                    int room = most - (first ? 0 : 2);
                    int cut = line.Length <= room ? line.Length : Break(line, room);
                    made.Add(((first ? "" : "  ") + line[..cut].TrimEnd(), c));
                    line = line[cut..].TrimStart();
                    first = false;
                }
            }
        }
        return made;
    }

    /// <summary>Where a line that is too long is best broken: before ON, AND or OR, after a comma, else at a space; never inside a text.</summary>
    private static int Break(string line, int room)
    {
        int comma = -1, word = -1, space = -1;
        bool quoted = false;
        for (int i = 0; i < line.Length && i <= room; i++)
        {
            if (line[i] == '\'') quoted = !quoted;
            if (quoted || i == 0) continue;
            if (line[i] == ' ')
            {
                space = i;
                if (line[i - 1] == ',') comma = i;
                // Before ON only when all that follows it then fits: else it would take a line more.
                foreach (var before in new[] { "ON ", "AND ", "OR " })
                    if (line.AsSpan(i + 1).StartsWith(before, StringComparison.OrdinalIgnoreCase) && (before != "ON " || line.Length - i - 1 <= room - 2)) word = i;
            }
        }
        return word > 0 ? word : comma > 0 ? comma : space > 0 ? space : line.IndexOf(' ', Math.Min(room, line.Length - 1)) is > 0 and var next ? next : line.Length;
    }
}

/// <summary>A statement that changes a table: INSERT, UPDATE or DELETE.</summary>
internal sealed class SqlChange
{
    public required string Kind { get; init; }
    public string Text { get; init; } = "";
    public string Table { get; set; } = "";
    public List<string>? Columns { get; set; }
    public List<List<SqlExpr>> Rows { get; } = new();
    public List<(string Column, SqlExpr Value)> Set { get; } = new();
    public SqlExpr? Where { get; set; }
}

// ---------------------------------------------------------------------------------------------- reading it

/// <summary>Reads a query: the part of the language that lessons need. What it does not know it says; it never guesses.</summary>
internal sealed class SqlReader
{
    private enum Token { Word, Quoted, Number, Text, Sign, End }
    private readonly record struct Piece(Token Kind, string Text, int At, int End)
    {
        public bool Is(string word) => Kind == Token.Word && Text.Equals(word, StringComparison.OrdinalIgnoreCase);
        public bool IsSign(string sign) => Kind == Token.Sign && Text == sign;
    }

    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "SELECT", "DISTINCT", "ALL", "FROM", "WHERE", "GROUP", "BY", "HAVING", "ORDER", "LIMIT", "OFFSET", "JOIN", "INNER", "LEFT", "RIGHT", "FULL", "OUTER", "CROSS", "NATURAL", "ON", "USING", "AS",
        "AND", "OR", "NOT", "NULL", "IS", "LIKE", "IN", "BETWEEN", "ASC", "DESC", "TRUE", "FALSE", "UNION", "EXCEPT", "INTERSECT", "WITH", "CASE", "WHEN", "THEN", "ELSE", "END", "OVER", "TOP", "FETCH", "EXISTS",
        "INSERT", "INTO", "VALUES", "UPDATE", "SET", "DELETE",
    };
    private static readonly string[] Order = { "SELECT", "FROM", "WHERE", "GROUP", "HAVING", "ORDER", "LIMIT" };
    private static readonly string[] Functions = { "UPPER", "LOWER", "TRIM", "LENGTH", "ROUND", "ABS", "COALESCE" };

    private readonly string _text;
    private readonly List<Piece> _pieces;
    private int _i;

    private SqlReader(string text) => (_text, _pieces) = (text, Cut(text));

    private Piece Now => _pieces[_i];
    private Piece Next => _pieces[Math.Min(_i + 1, _pieces.Count - 1)];
    private int Done => _i == 0 ? 0 : _pieces[_i - 1].End;

    private bool Take(string word) { if (!Now.Is(word)) return false; _i++; return true; }
    private bool TakeSign(string sign) { if (!Now.IsSign(sign)) return false; _i++; return true; }
    private void Need(string word, string when) { if (!Take(word)) throw new SqlProblem($"{when} comes {word}, and not {Here}."); }
    private void NeedSign(string sign, string when) { if (!TakeSign(sign)) throw new SqlProblem($"{when} comes \"{sign}\", and not {Here}."); }
    private string Here => Now.Kind == Token.End ? "the end" : Now.Kind == Token.Text ? $"'{Now.Text}'" : $"\"{Now.Text}\"";

    private static List<Piece> Cut(string text)
    {
        var made = new List<Piece>();
        int i = 0;
        while (i < text.Length)
        {
            char c = text[i];
            int at = i;
            if (char.IsWhiteSpace(c)) { i++; continue; }
            if (c == '-' && i + 1 < text.Length && text[i + 1] == '-') { while (i < text.Length && text[i] != '\n') i++; continue; }
            if (c == '/' && i + 1 < text.Length && text[i + 1] == '*') { int end = text.IndexOf("*/", i + 2, StringComparison.Ordinal); i = end < 0 ? text.Length : end + 2; continue; }
            if (char.IsLetter(c) || c == '_')
            {
                while (i < text.Length && (char.IsLetterOrDigit(text[i]) || text[i] == '_' || char.GetUnicodeCategory(text[i]) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark)) i++;
                made.Add(new(Token.Word, text[at..i], at, i));
            }
            else if (char.IsAsciiDigit(c) || c == '.' && i + 1 < text.Length && char.IsAsciiDigit(text[i + 1]))
            {
                while (i < text.Length && (char.IsAsciiDigit(text[i]) || text[i] == '.')) i++;
                made.Add(new(Token.Number, text[at..i], at, i));
            }
            else if (c == '\'')
            {
                var said = new StringBuilder();
                for (i++; ; i++)
                {
                    if (i >= text.Length) throw new SqlProblem($"the text that starts with {Short(text[at..])} has no ' at its end.");
                    if (text[i] != '\'') { said.Append(text[i]); continue; }
                    if (i + 1 < text.Length && text[i + 1] == '\'') { said.Append('\''); i++; continue; }
                    i++;
                    break;
                }
                made.Add(new(Token.Text, said.ToString(), at, i));
            }
            else if (c is '"' or '`' or '[')
            {
                int end = text.IndexOf(c == '[' ? ']' : c, i + 1);
                if (end < 0) throw new SqlProblem($"the name that starts with {Short(text[at..])} does not end.");
                i = end + 1;
                made.Add(new(Token.Quoted, text[(at + 1)..end], at, i));
            }
            else
            {
                string two = i + 1 < text.Length ? text.Substring(i, 2) : "";
                string sign = two is "<=" or ">=" or "<>" or "!=" or "||" or "==" ? two : c.ToString();
                if (sign.Length == 1 && !"=<>+-*/%(),.;".Contains(c)) throw new SqlProblem($"\"{c}\" is not known here.");
                i += sign.Length;
                made.Add(new(Token.Sign, sign, at, i));
            }
        }
        made.Add(new(Token.End, "", text.Length, text.Length));
        return made;
    }

    private static string Short(string text) => text.Length <= 24 ? text : text[..23] + "…";

    // ------------------------------------------------------------------ a query

    public static SqlQuery Query(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) throw new SqlProblem("it is empty (\"SELECT name FROM customers\").");
        return new SqlReader(text).Query();
    }

    private SqlQuery Query()
    {
        var q = new SqlQuery { Text = _text };
        if (Now.Is("WITH")) throw new SqlProblem("WITH is not known here: write the query with JOIN, or show its parts one after another.");
        if (!Now.Is("SELECT")) throw new SqlProblem($"a query starts with SELECT, and not {Here}.");
        int at = Now.At;
        _i++;
        if (Now.Is("TOP")) throw new SqlProblem("TOP is not known here: write LIMIT and the number at the end.");
        q.Distinct = Take("DISTINCT");
        if (!q.Distinct) Take("ALL");
        do q.Items.Add(Item()); while (TakeSign(","));
        q.Clauses.Add(new("SELECT", at, Done));

        at = Now.At;
        if (!Take("FROM")) throw Unexpected("SELECT", "after what is selected comes FROM and the table");
        q.From = Source("FROM");
        q.Clauses.Add(new("FROM", at, Done));
        if (Now.IsSign(",")) throw new SqlProblem("write JOIN … ON between two tables, not a comma.");
        while (true)
        {
            at = Now.At;
            if (Now.Is("NATURAL")) throw new SqlProblem("NATURAL JOIN is not known here: write JOIN … ON.");
            JoinKind kind;
            if (Take("INNER")) { Need("JOIN", "after INNER"); kind = JoinKind.Inner; }
            else if (Take("CROSS")) { Need("JOIN", "after CROSS"); kind = JoinKind.Cross; }
            else if (Now.Is("LEFT") || Now.Is("RIGHT") || Now.Is("FULL"))
            {
                kind = Now.Is("LEFT") ? JoinKind.Left : Now.Is("RIGHT") ? JoinKind.Right : JoinKind.Full;
                string side = Now.Text.ToUpperInvariant();
                _i++;
                if (Take("OUTER")) side += " OUTER";
                Need("JOIN", "after " + side);
            }
            else if (Take("JOIN")) kind = JoinKind.Inner;
            else break;
            string name = kind == JoinKind.Inner ? "JOIN" : kind.ToString().ToUpperInvariant() + " JOIN";
            var source = Source(name);
            SqlExpr? on = null;
            string? same = null;
            if (kind == JoinKind.Cross)
            {
                if (Now.Is("ON") || Now.Is("USING")) throw new SqlProblem("CROSS JOIN puts every row with every row, so it has no ON.");
            }
            else if (Take("ON")) on = Or();
            else if (Take("USING"))
            {
                NeedSign("(", "after USING");
                same = Name("in USING ( … )");
                NeedSign(")", "after the column of USING");
            }
            else throw new SqlProblem($"{name} {source.Table} needs ON and what has to match (ON orders.customer_id = customers.id).");
            q.Joins.Add(new(kind, source, on, same));
            q.Clauses.Add(new(name, at, Done));
        }

        at = Now.At;
        if (Take("WHERE")) { q.Where = Or(); q.Clauses.Add(new("WHERE", at, Done)); }
        at = Now.At;
        if (Take("GROUP"))
        {
            Need("BY", "after GROUP");
            do q.GroupBy.Add(Sum()); while (TakeSign(","));
            q.Clauses.Add(new("GROUP BY", at, Done));
        }
        at = Now.At;
        if (Take("HAVING")) { q.Having = Or(); q.Clauses.Add(new("HAVING", at, Done)); }
        at = Now.At;
        if (Take("ORDER"))
        {
            Need("BY", "after ORDER");
            do
            {
                var value = Or();
                bool down = Take("DESC");
                if (!down) Take("ASC");
                bool? first = null;
                if (Take("NULLS"))
                {
                    if (Take("FIRST")) first = true;
                    else if (Take("LAST")) first = false;
                    else throw new SqlProblem("after NULLS comes FIRST or LAST.");
                }
                q.OrderBy.Add(new(value, down, first));
            }
            while (TakeSign(","));
            q.Clauses.Add(new("ORDER BY", at, Done));
        }
        at = Now.At;
        if (Now.Is("FETCH") || Now.Is("OFFSET")) throw new SqlProblem($"{Now.Text.ToUpperInvariant()} is not known here: write LIMIT 3, or LIMIT 3 OFFSET 6.");
        if (Take("LIMIT"))
        {
            q.Limit = Whole("LIMIT");
            if (Take("OFFSET")) q.Offset = Whole("OFFSET");
            q.Clauses.Add(new("LIMIT", at, Done));
        }
        TakeSign(";");
        if (Now.Kind != Token.End) throw Unexpected(q.Clauses[^1].Name.Split(' ')[^1] == "JOIN" ? "FROM" : q.Clauses[^1].Name.Split(' ')[0], null);
        return q;
    }

    /// <summary>Something stands where it cannot: a clause too late, another query, a word too many.</summary>
    private SqlProblem Unexpected(string after, string? wanted)
    {
        if (Now.Is("UNION") || Now.Is("EXCEPT") || Now.Is("INTERSECT")) return new($"{Now.Text.ToUpperInvariant()} is not known here: show one SELECT at a time.");
        int mine = Array.FindIndex(Order, o => Now.Is(o)), last = Array.IndexOf(Order, after);
        static string Full(string word) => word is "GROUP" or "ORDER" ? word + " BY" : word;
        if (mine >= 0 && mine < last) return new($"{Full(Order[mine])} comes before {Full(after)}: SELECT, FROM, WHERE, GROUP BY, HAVING, ORDER BY, LIMIT.");
        if (mine >= 0 && mine == last) return new($"{Full(after)} is there twice.");
        if (Now.Is("AND") || Now.Is("OR")) return new($"{Now.Text.ToUpperInvariant()} joins two conditions, and there is none before it.");
        return new(wanted is null ? $"{Here} is not expected after {Full(after)}{(Now.Kind == Token.Word ? ": is a comma or a sign missing before it?" : ".")}" : $"{wanted}, and not {Here}.");
    }

    private int Whole(string after)
    {
        if (Now.Kind == Token.Number && int.TryParse(Now.Text, NumberStyles.None, CultureInfo.InvariantCulture, out int n)) { _i++; return n; }
        throw new SqlProblem($"after {after} comes a whole number, and not {Here}.");
    }

    private string Name(string where)
    {
        if (Now.Kind == Token.Quoted || Now.Kind == Token.Word && !Reserved.Contains(Now.Text)) return _pieces[_i++].Text;
        if (Now.Kind == Token.Word) throw new SqlProblem($"{Now.Text.ToUpperInvariant()} is a word of the language: {where} comes a name. A name like that is written in double quotes.");
        throw new SqlProblem($"{where} comes a name, and not {Here}.");
    }

    private SqlSource Source(string after)
    {
        if (Now.IsSign("(")) throw Inner();
        string table = Name("after " + after);
        if (Now.IsSign(".")) throw new SqlProblem($"write the table's own name after {after}, without what stands before the dot.");
        string alias = table;
        if (Take("AS")) alias = Name("after AS");
        else if (Now.Kind == Token.Quoted || Now.Kind == Token.Word && !Reserved.Contains(Now.Text)) alias = _pieces[_i++].Text;
        return new(table, alias);
    }

    private static SqlProblem Inner() => new("a query inside a query is not known here: write it with JOIN, or show its parts one after another.");

    private SqlItem Item()
    {
        if (TakeSign("*")) return new(null, null, "", "*");
        if (Now.Kind is Token.Word or Token.Quoted && Next.IsSign(".") && _pieces[Math.Min(_i + 2, _pieces.Count - 1)].IsSign("*"))
        {
            string of = Now.Text;
            _i += 3;
            return new(null, null, of, of + ".*");
        }
        if (Now.Is("FROM") || Now.Kind == Token.End) throw new SqlProblem("after SELECT comes what is wanted: columns, or * for all of them.");
        var value = Or();
        string? alias = null;
        if (Take("AS")) alias = Now.Kind == Token.Text ? _pieces[_i++].Text : Name("after AS");
        else if (Now.Kind == Token.Quoted || Now.Kind == Token.Word && !Reserved.Contains(Now.Text)) alias = _pieces[_i++].Text;
        return new(value, alias, null, string.Join(' ', _text[value.From..value.To].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)));
    }

    // ------------------------------------------------------------------ a condition or a value

    /// <summary>A condition alone ("customers.id = orders.customer_id").</summary>
    public static SqlExpr Condition(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) throw new SqlProblem("it is empty (\"id = 3\").");
        var r = new SqlReader(text);
        var made = r.Or();
        if (r.Now.Kind != Token.End) throw new SqlProblem($"{r.Here} is not expected after the condition.");
        return made;
    }

    private SqlExpr Made(SqlKind kind, string name, int from, params SqlExpr[] of) => new() { Kind = kind, Name = name, Of = of, From = from, To = Done };

    private SqlExpr Or()
    {
        var a = And();
        while (Take("OR")) a = Made(SqlKind.Or, "OR", a.From, a, And());
        return a;
    }

    private SqlExpr And()
    {
        var a = Not();
        while (Take("AND")) a = Made(SqlKind.And, "AND", a.From, a, Not());
        return a;
    }

    private SqlExpr Not()
    {
        int at = Now.At;
        return Take("NOT") ? Made(SqlKind.Not, "NOT", at, Not()) : Test();
    }

    private SqlExpr Test()
    {
        var a = Sum();
        if (Take("IS"))
        {
            bool isNot = Take("NOT");
            if (!Take("NULL")) throw new SqlProblem($"after IS comes NULL or NOT NULL, and not {Here}.");
            return new() { Kind = SqlKind.Null, Name = "IS NULL", Not = isNot, Of = new[] { a }, From = a.From, To = Done };
        }
        bool not = false;
        if (Now.Is("NOT") && (Next.Is("LIKE") || Next.Is("IN") || Next.Is("BETWEEN"))) { not = true; _i++; }
        if (Take("LIKE"))
        {
            var pattern = Sum();
            if (Now.Is("ESCAPE")) throw new SqlProblem("ESCAPE is not known here.");
            return new() { Kind = SqlKind.Like, Name = "LIKE", Not = not, Of = new[] { a, pattern }, From = a.From, To = Done };
        }
        if (Take("IN"))
        {
            NeedSign("(", "after IN");
            if (Now.Is("SELECT")) throw Inner();
            var of = new List<SqlExpr> { a };
            do of.Add(Sum()); while (TakeSign(","));
            NeedSign(")", "at the end of the list of IN");
            return new() { Kind = SqlKind.In, Name = "IN", Not = not, Of = of, From = a.From, To = Done };
        }
        if (Take("BETWEEN"))
        {
            var low = Sum();
            Need("AND", "between the two values of BETWEEN");
            var high = Sum();
            return new() { Kind = SqlKind.Between, Name = "BETWEEN", Not = not, Of = new[] { a, low, high }, From = a.From, To = Done };
        }
        if (Now.IsSign("==")) throw new SqlProblem("write one = to compare.");
        if (Now.Kind == Token.Sign && Now.Text is "=" or "<>" or "!=" or "<" or "<=" or ">" or ">=")
        {
            string sign = Now.Text == "!=" ? "<>" : Now.Text;
            _i++;
            return Made(SqlKind.Compare, sign, a.From, a, Sum());
        }
        return a;
    }

    private SqlExpr Sum()
    {
        var a = Product();
        while (Now.Kind == Token.Sign && Now.Text is "+" or "-" or "||") { string sign = _pieces[_i++].Text; a = Made(SqlKind.Work, sign, a.From, a, Product()); }
        return a;
    }

    private SqlExpr Product()
    {
        var a = Single();
        while (Now.Kind == Token.Sign && Now.Text is "*" or "/" or "%") { string sign = _pieces[_i++].Text; a = Made(SqlKind.Work, sign, a.From, a, Single()); }
        return a;
    }

    private SqlExpr Single()
    {
        var p = Now;
        SqlExpr Known(Datum value) { _i++; return new() { Kind = SqlKind.Value, Value = value, From = p.At, To = p.End }; }
        if (p.Kind == Token.Number) return decimal.TryParse(p.Text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var n) ? Known(Datum.Of(n)) : throw new SqlProblem($"\"{p.Text}\" is not a number.");
        if (p.Kind == Token.Text) return Known(Datum.Of(p.Text));
        if (p.Is("NULL")) return Known(Datum.Null);
        if (p.Is("TRUE")) return Known(Datum.Of(true));
        if (p.Is("FALSE")) return Known(Datum.Of(false));
        if (TakeSign("-")) return Made(SqlKind.Minus, "-", p.At, Single());
        if (TakeSign("("))
        {
            if (Now.Is("SELECT")) throw Inner();
            var inside = Or();
            NeedSign(")", $"after \"({Short(_text[inside.From..inside.To])}\"");
            return new() { Kind = inside.Kind, Name = inside.Name, Table = inside.Table, Value = inside.Value, Not = inside.Not, Distinct = inside.Distinct, Star = inside.Star, Of = inside.Of, From = p.At, To = Done };
        }
        if (p.Is("CASE")) throw new SqlProblem("CASE is not known here.");
        if (p.Is("EXISTS")) throw Inner();
        if (p.IsSign("*")) throw new SqlProblem("* stands alone after SELECT, or in COUNT(*).");
        if (p.Kind == Token.Word && Next.IsSign("(") && !Reserved.Contains(p.Text))
        {
            string name = p.Text.ToUpperInvariant();
            if (!SqlExpr.Totals.Contains(name) && !Functions.Contains(name)) throw new SqlProblem($"{name} is not known here (known are {string.Join(", ", SqlExpr.Totals.Concat(Functions))}).");
            _i += 2;
            bool distinct = false, star = false;
            var of = new List<SqlExpr>();
            if (SqlExpr.Totals.Contains(name)) distinct = Take("DISTINCT");
            if (name == "COUNT" && TakeSign("*")) star = true;
            else do of.Add(Or()); while (TakeSign(","));
            NeedSign(")", $"at the end of {name}(");
            if (Now.Is("OVER")) throw new SqlProblem("OVER is not known here: group the rows with GROUP BY.");
            bool fits = star || name switch { "COALESCE" => of.Count >= 2, "ROUND" => of.Count is 1 or 2, _ => of.Count == 1 };
            if (!fits) throw new SqlProblem($"{name} takes {(name switch { "COALESCE" => "two values or more", "ROUND" => "a number, and how many places", _ => "one value" })}.");
            return new() { Kind = SqlKind.Call, Name = name, Distinct = distinct, Star = star, Of = of, From = p.At, To = Done };
        }
        if (p.Kind == Token.Word && Reserved.Contains(p.Text) || p.Kind is Token.Sign or Token.End)
            throw new SqlProblem($"a column or a value is missing before {Here}.");
        _i++;
        if (!TakeSign(".")) return new() { Kind = SqlKind.Column, Name = p.Text, From = p.At, To = p.End };
        var column = Now;
        if (column.Kind is not (Token.Word or Token.Quoted)) throw new SqlProblem($"after {p.Text}. comes a column's name, and not {Here}.");
        _i++;
        return new() { Kind = SqlKind.Column, Table = p.Text, Name = column.Text, From = p.At, To = column.End };
    }

    // ------------------------------------------------------------------ a change

    public static SqlChange Change(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) throw new SqlProblem("it is empty (\"DELETE FROM orders WHERE id = 3\").");
        var r = new SqlReader(text);
        var made = r.Change();
        r.TakeSign(";");
        if (r.Now.Kind != Token.End) throw new SqlProblem($"{r.Here} is not expected there.");
        return made;
    }

    private SqlChange Change()
    {
        if (Take("INSERT"))
        {
            Need("INTO", "after INSERT");
            var c = new SqlChange { Kind = "INSERT", Text = _text, Table = Name("after INSERT INTO") };
            if (TakeSign("("))
            {
                c.Columns = new();
                do c.Columns.Add(Name("in the list of columns")); while (TakeSign(","));
                NeedSign(")", "after the columns");
            }
            if (Now.Is("SELECT")) throw Inner();
            Need("VALUES", "after the table");
            do
            {
                NeedSign("(", "after VALUES");
                var row = new List<SqlExpr>();
                do row.Add(Sum()); while (TakeSign(","));
                NeedSign(")", "after the values");
                c.Rows.Add(row);
            }
            while (TakeSign(","));
            return c;
        }
        if (Take("UPDATE"))
        {
            var c = new SqlChange { Kind = "UPDATE", Text = _text, Table = Name("after UPDATE") };
            Need("SET", "after the table");
            do
            {
                string column = Name("after SET");
                NeedSign("=", $"after {column}");
                c.Set.Add((column, Sum()));
            }
            while (TakeSign(","));
            if (Take("WHERE")) c.Where = Or();
            return c;
        }
        if (Take("DELETE"))
        {
            Need("FROM", "after DELETE");
            var c = new SqlChange { Kind = "DELETE", Text = _text, Table = Name("after DELETE FROM") };
            if (Take("WHERE")) c.Where = Or();
            return c;
        }
        throw new SqlProblem($"a change starts with INSERT INTO, UPDATE or DELETE FROM, and not {Here}.");
    }
}

// ---------------------------------------------------------------------------------------------- working it out

/// <summary>A column of the tables put together.</summary>
internal sealed record SqlField(int Source, string Name, int Column);
/// <summary>A row of the tables put together: its cells, and the row of each table it came from (−1: none, all NULL).</summary>
internal sealed record SqlRow(Datum[] Cells, int[] From)
{
    /// <summary>One name for the same row in every step of the working.</summary>
    public string Id => string.Join(",", From);
}
/// <summary>Rows with the same keys (their places after WHERE), and their totals.</summary>
internal sealed record SqlGroup(Datum[] Keys, int[] Rows, Datum[] Totals);
/// <summary>A row of the result, and the row or the group it was made from.</summary>
internal sealed record SqlMade(Datum[] Cells, int Of);

/// <summary>A query worked out on the given rows, clause by clause in the order a database does it.</summary>
internal sealed class SqlRun
{
    public required SqlQuery Query { get; init; }
    public required SqlHabits Habits { get; init; }
    public required IReadOnlyList<DataTable> Sources { get; init; }
    public List<SqlField> Fields { get; } = new();
    /// <summary>The rows after FROM, and after each JOIN.</summary>
    public List<IReadOnlyList<SqlRow>> Joined { get; } = new();
    /// <summary>For each row after the last JOIN: true, false, or null when it is not known; null without a WHERE.</summary>
    public IReadOnlyList<bool?>? Where { get; private set; }
    /// <summary>The rows that WHERE let through.</summary>
    public IReadOnlyList<SqlRow> Kept { get; private set; } = Array.Empty<SqlRow>();
    /// <summary>What a group is made by, and the totals the query asks for (each once).</summary>
    public IReadOnlyList<SqlExpr> Keys { get; private set; } = Array.Empty<SqlExpr>();
    public IReadOnlyList<SqlExpr> Totals { get; private set; } = Array.Empty<SqlExpr>();
    public IReadOnlyList<SqlGroup>? Groups { get; private set; }
    public IReadOnlyList<bool?>? Having { get; private set; }
    public IReadOnlyList<string> Columns { get; private set; } = Array.Empty<string>();
    /// <summary>What a result's column is, when it is a column as it stands in a table: its place in <see cref="Fields"/>, else −1.</summary>
    public IReadOnlyList<int> ColumnOf { get; private set; } = Array.Empty<int>();
    public IReadOnlyList<SqlMade> Made { get; private set; } = Array.Empty<SqlMade>();
    /// <summary>Places in <see cref="Made"/>: after DISTINCT, after ORDER BY, and after LIMIT.</summary>
    public IReadOnlyList<int> Distinct { get; private set; } = Array.Empty<int>();
    public IReadOnlyList<int> Ordered { get; private set; } = Array.Empty<int>();
    /// <summary>What ORDER BY goes by: each a place in <see cref="Columns"/>, or −1 when it is not among them.</summary>
    public IReadOnlyList<int> OrderedBy { get; private set; } = Array.Empty<int>();
    public IReadOnlyList<int> Result { get; private set; } = Array.Empty<int>();
    /// <summary>What a database could do differently with these rows, for the author.</summary>
    public List<string> Notes { get; } = new();

    public IEnumerable<Datum[]> Rows => Result.Select(i => Made[i].Cells);

    /// <summary>For each row of a table: does any row of the result come from it?</summary>
    public IReadOnlyList<bool> Used(int source)
    {
        var used = new bool[Sources[source].Rows.Count];
        foreach (int m in Result)
            foreach (var row in Groups is null ? new[] { Kept[Made[m].Of] } : Groups[Made[m].Of].Rows.Select(r => Kept[r]))
                if (row.From[source] >= 0) used[row.From[source]] = true;
        return used;
    }

    /// <summary>The result, or why there is none.</summary>
    public static (SqlRun? Run, string? Problem) Try(string? text, IReadOnlyList<DataTable> tables, SqlHabits? habits = null)
    {
        try { return (Of(SqlReader.Query(text), tables, habits), null); }
        catch (SqlProblem p) { return (null, p.Message); }
    }

    public static SqlRun Of(SqlQuery q, IReadOnlyList<DataTable> tables, SqlHabits? habits = null)
    {
        var sources = q.Sources.Select(s => Find(tables, s.Table)).ToList();
        if (q.Sources.GroupBy(s => s.Alias, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1) is { } twice)
            throw new SqlProblem($"{twice.Key} is used twice: give each its own short name ({twice.Key} AS a).");
        var run = new SqlRun { Query = q, Sources = sources, Habits = habits ?? SqlHabits.None };
        run.Work();
        return run;
    }

    internal static DataTable Find(IReadOnlyList<DataTable> tables, string name) =>
        tables.FirstOrDefault(t => t.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
        ?? throw new SqlProblem($"there is no table \"{name}\" (there {(tables.Count == 1 ? "is" : "are")} {string.Join(", ", tables.Select(t => t.Name))}).");

    // ------------------------------------------------------------------ names

    /// <summary>Finds the place of every column in an expression, among the tables joined so far.</summary>
    private void Know(SqlExpr e, string clause)
    {
        var sources = Query.Sources.ToList();
        int joined = Fields.Count == 0 ? 0 : Fields[^1].Source + 1;
        foreach (var c in e.All.Where(x => x.Kind == SqlKind.Column))
        {
            var fits = Fields.Select((f, i) => (f, i)).Where(x => x.f.Name.Equals(c.Name, StringComparison.OrdinalIgnoreCase)
                && (c.Table is null || sources[x.f.Source].Alias.Equals(c.Table, StringComparison.OrdinalIgnoreCase))).ToList();
            if (fits.Count == 1) { c.Index = fits[0].i; continue; }
            if (fits.Count > 1) throw new SqlProblem($"{c.Name} is in {string.Join(" and in ", fits.Select(x => sources[x.f.Source].Alias))}: write {sources[fits[0].f.Source].Alias}.{c.Name} or {sources[fits[1].f.Source].Alias}.{c.Name}.");
            if (c.Table is { } t && !sources.Take(joined).Any(s => s.Alias.Equals(t, StringComparison.OrdinalIgnoreCase)))
            {
                if (sources.FirstOrDefault(s => s.Table.Equals(t, StringComparison.OrdinalIgnoreCase) && !s.Alias.Equals(t, StringComparison.OrdinalIgnoreCase)) is { } renamed) throw new SqlProblem($"{t} is called {renamed.Alias} in this query: write {renamed.Alias}.{c.Name}.");
                if (sources.Any(s => s.Alias.Equals(t, StringComparison.OrdinalIgnoreCase))) throw new SqlProblem($"{t} is not joined yet where {clause} asks for {t}.{c.Name}.");
                throw new SqlProblem($"{t}.{c.Name}: there is no table {t} in this query.");
            }
            if (Query.Items.Any(i => c.Table is null && c.Name.Equals(i.Alias, StringComparison.OrdinalIgnoreCase)))
                throw new SqlProblem($"{clause} is worked out before SELECT, so it does not know the name {c.Name} yet: write what {c.Name} stands for.");
            throw new SqlProblem($"there is no column {(c.Table is null ? "" : c.Table + ".")}{c.Name} (there are {string.Join(", ", Fields.Where(f => c.Table is null || sources[f.Source].Alias.Equals(c.Table, StringComparison.OrdinalIgnoreCase)).Select(f => f.Name).Distinct())}).{(c.Table is null ? $" A text stands in single quotes: '{c.Name}'." : "")}");
        }
    }

    private void NoTotals(SqlExpr e, string clause)
    {
        if (e.All.FirstOrDefault(x => x.IsTotal) is not { } total) return;
        throw new SqlProblem(clause == "WHERE" ? $"WHERE looks at one row at a time, before there are groups: {Query.Written(total)} goes in HAVING." : $"{Query.Written(total)} cannot stand in {clause}.");
    }

    /// <summary>In a grouped query a value is one of the keys, a total, or made of those.</summary>
    private void Grouped(SqlExpr e, string clause)
    {
        if (Keys.Any(k => k.Same == e.Same)) return;
        if (e.IsTotal)
        {
            if (e.Of.SelectMany(o => o.All).FirstOrDefault(x => x.IsTotal) is { } inner) throw new SqlProblem($"{Query.Written(e)}: a total of totals ({Query.Written(inner)}) is not known here.");
            return;
        }
        if (e.Kind == SqlKind.Column)
            throw new SqlProblem($"{clause}: {Query.Written(e)} is not in GROUP BY, and a group can hold many of them. Put it in GROUP BY, or ask for one with MIN or MAX.");
        foreach (var part in e.Of) Grouped(part, clause);
    }

    // ------------------------------------------------------------------ clause by clause

    private void Work()
    {
        var q = Query;
        // FROM and each JOIN.
        void Add(int source) { for (int c = 0; c < Sources[source].Columns.Count; c++) Fields.Add(new(source, Sources[source].Columns[c].Name, c)); }
        int all = Sources.Count;
        int[] Only(int source, int row) { var from = Enumerable.Repeat(-1, all).ToArray(); from[source] = row; return from; }
        Add(0);
        Joined.Add(Sources[0].Rows.Select((r, i) => new SqlRow(Full(r, Sources[0].Columns.Count), Only(0, i))).ToList());
        for (int j = 0; j < q.Joins.Count; j++)
        {
            var join = q.Joins[j];
            int s = j + 1, before = Fields.Count, wide = Sources[s].Columns.Count;
            string clause = join.Kind == JoinKind.Inner ? "JOIN" : join.Kind.ToString().ToUpperInvariant() + " JOIN";
            Add(s);
            (int A, int B)? same = null;
            if (join.On is { } on) { Know(on, "ON"); NoTotals(on, "ON"); }
            else if (join.Using is { } name)
            {
                int a = Fields.FindIndex(0, before, f => f.Name.Equals(name, StringComparison.OrdinalIgnoreCase)), b = Fields.FindIndex(before, f => f.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
                if (a < 0 || b < 0) throw new SqlProblem($"USING ({name}) needs the column {name} on both sides.");
                same = (a, b);
            }
            var right = Sources[s].Rows.Select(r => Full(r, wide)).ToList();
            var met = new bool[right.Count];
            var made = new List<SqlRow>();
            foreach (var left in Joined[^1])
            {
                bool any = false;
                for (int r = 0; r < right.Count; r++)
                {
                    var cells = left.Cells.Concat(right[r]).ToArray();
                    bool? fits = join.Kind == JoinKind.Cross ? true : same is var (a, b) ? Equal(cells[a], cells[b], null) : Truth(Eval(join.On!, OfRow(cells)), join.On!);
                    if (fits != true) continue;
                    any = met[r] = true;
                    var from = (int[])left.From.Clone();
                    from[s] = r;
                    made.Add(new(cells, from));
                }
                if (!any && join.Kind is JoinKind.Left or JoinKind.Full) made.Add(new(left.Cells.Concat(new Datum[wide]).ToArray(), left.From));
            }
            if (join.Kind is JoinKind.Right or JoinKind.Full)
                for (int r = 0; r < right.Count; r++)
                    if (!met[r]) made.Add(new(new Datum[before].Concat(right[r]).ToArray(), Only(s, r)));
            Joined.Add(made);
        }

        // Everything the query names is looked up before a row is touched: a wrong name is told also when no row is left.
        if (q.Where is { } where) { Know(where, "WHERE"); NoTotals(where, "WHERE"); }
        foreach (var k in q.GroupBy)
        {
            if (k.Kind == SqlKind.Value) throw new SqlProblem("GROUP BY needs a column's name, not a number.");
            Know(k, "GROUP BY");
            NoTotals(k, "GROUP BY");
        }
        if (q.Having is { } have) Know(have, "HAVING");
        var items = new List<(SqlExpr Value, string Name, int Field)>();
        var aliases = q.Sources.Select(s => s.Alias).ToList();
        foreach (var item in q.Items)
        {
            if (item.AllOf is { } of)
            {
                int only = of.Length == 0 ? -1 : aliases.FindIndex(a => a.Equals(of, StringComparison.OrdinalIgnoreCase));
                if (of.Length > 0 && only < 0) throw new SqlProblem($"{of}.*: there is no table {of} in this query.");
                for (int f = 0; f < Fields.Count; f++)
                    if (only < 0 || Fields[f].Source == only)
                        items.Add((new SqlExpr { Kind = SqlKind.Column, Name = Fields[f].Name, Table = aliases[Fields[f].Source], Index = f }, Fields[f].Name, f));
                continue;
            }
            Know(item.Value!, "SELECT");
            items.Add((item.Value!, item.Alias ?? (item.Value!.Kind == SqlKind.Column ? item.Value.Name : item.Written), item.Value!.Kind == SqlKind.Column ? item.Value.Index : -1));
        }
        // ORDER BY knows the names SELECT gave, a column's place (1, 2 …), and, when rows are not folded, every other column.
        var order = new List<(SqlExpr? Value, int Item, SqlOrder By)>();
        bool grouped = q.GroupBy.Count > 0 || q.Having is not null || items.Any(i => i.Value.All.Any(x => x.IsTotal));
        foreach (var by in q.OrderBy)
        {
            int at = -1;
            if (by.Value is { Kind: SqlKind.Value, Value: { Kind: DatumKind.Number } place })
            {
                if (place.Number < 1 || place.Number > items.Count || place.Number != Math.Floor(place.Number)) throw new SqlProblem($"ORDER BY {place}: there is no column {place} in the result (1 to {items.Count}).");
                at = (int)place.Number - 1;
            }
            else if (by.Value is { Kind: SqlKind.Column, Table: null } named) at = items.FindIndex(i => i.Name.Equals(named.Name, StringComparison.OrdinalIgnoreCase));
            if (at < 0)
            {
                Know(by.Value, "ORDER BY");
                at = items.FindIndex(i => i.Value.Same == by.Value.Same);
                if (at < 0 && q.Distinct) throw new SqlProblem($"with DISTINCT the rows can only be put in order by what is selected, and {Query.Written(by.Value)} is not.");
            }
            order.Add((at < 0 ? by.Value : null, at, by));
        }
        if (grouped)
        {
            Keys = q.GroupBy;
            foreach (var i in items) Grouped(i.Value, "SELECT");
            if (q.Having is { } h) Grouped(h, "HAVING");
            foreach (var o in order) if (o.Value is { } v) Grouped(v, "ORDER BY");
            Totals = items.Select(i => i.Value).Concat(q.Having is null ? Array.Empty<SqlExpr>() : new[] { q.Having }).Concat(order.Where(o => o.Value is not null).Select(o => o.Value!))
                .SelectMany(v => v.All).Where(x => x.IsTotal).DistinctBy(x => x.Same).ToList();
        }

        // WHERE: only rows for which it is true stay; not known is not enough.
        var rows = Joined[^1];
        if (q.Where is { } test)
        {
            Where = rows.Select(r => Truth(Eval(test, OfRow(r.Cells)), test)).ToList();
            rows = rows.Where((_, i) => Where[i] == true).ToList();
        }
        Kept = rows;

        if (grouped)
        {
            var groups = new List<(Datum[] Keys, List<int> Rows)>();
            for (int r = 0; r < rows.Count; r++)
            {
                var keys = Keys.Select(k => Eval(k, OfRow(rows[r].Cells))).ToArray();
                var mine = groups.FirstOrDefault(g => g.Keys.Zip(keys, Alike).All(x => x));
                if (mine.Rows is null) groups.Add((keys, new() { r })); else mine.Rows.Add(r);
            }
            // Totals of everything, without GROUP BY, are one row even when there is nothing to add up.
            if (groups.Count == 0 && q.GroupBy.Count == 0) groups.Add((Array.Empty<Datum>(), new()));
            Groups = groups.Select(g => new SqlGroup(g.Keys, g.Rows.ToArray(), Totals.Select(t => Total(t, g.Rows.Select(r => rows[r]).ToList())).ToArray())).ToList();
            if (q.Having is { } keep) Having = Groups.Select(g => Truth(Eval(keep, OfGroup(g)), keep)).ToList();
        }

        // SELECT, with what ORDER BY needs beside it.
        Columns = items.Select(i => i.Name).ToList();
        ColumnOf = items.Select(i => i.Field).ToList();
        var looks = Groups is null ? rows.Select((r, i) => (Look: OfRow(r.Cells), Of: i)).ToList()
            : Groups.Select((g, i) => (Look: OfGroup(g), Of: i)).Where(x => Having is null || Having[x.Of] == true).ToList();
        var made2 = looks.Select(l => new SqlMade(items.Select(i => Eval(i.Value, l.Look)).ToArray(), l.Of)).ToList();
        var orderBy = looks.Select((l, m) => order.Select(o => o.Item >= 0 ? made2[m].Cells[o.Item] : Eval(o.Value!, l.Look)).ToArray()).ToList();
        Made = made2;

        var left2 = new List<int>();
        for (int m = 0; m < made2.Count; m++)
            if (!q.Distinct || !left2.Any(k => made2[k].Cells.Zip(made2[m].Cells, Alike).All(x => x))) left2.Add(m);
        Distinct = left2;

        int Way(int a, int b)
        {
            for (int o = 0; o < order.Count; o++)
            {
                var (x, y) = (orderBy[a][o], orderBy[b][o]);
                if (x.IsNull && y.IsNull) continue;
                if (x.IsNull || y.IsNull)
                {
                    bool first = order[o].By.NullsFirst ?? Habits.NullsFirst ?? throw new SqlProblem($"ORDER BY {Query.Written(order[o].By.Value)} meets a NULL, and databases differ in where they put it: write NULLS FIRST or NULLS LAST after it, or give the scene \"nulls\": \"first\" or \"last\".");
                    return x.IsNull == first ? -1 : 1;
                }
                int way = Compare(x, y, order[o].By.Value);
                if (way != 0) return order[o].By.Down ? -way : way;
            }
            return 0;
        }
        var sorted = left2.ToList();
        if (order.Count > 0)
        {
            // Rows that are the same in what they are sorted by stay as they were.
            for (int i = 1; i < sorted.Count; i++)
                for (int k = i; k > 0 && Way(sorted[k], sorted[k - 1]) < 0; k--) (sorted[k], sorted[k - 1]) = (sorted[k - 1], sorted[k]);
        }
        Ordered = sorted;
        OrderedBy = order.Select(o => o.Item).ToList();
        Result = q.Limit is { } most ? sorted.Skip(q.Offset).Take(most).ToList() : sorted;
        if (q.Limit is { } l2 && order.Count > 0)
            foreach (int cut in new[] { q.Offset, q.Offset + l2 })
                if (cut > 0 && cut < sorted.Count && Way(sorted[cut - 1], sorted[cut]) == 0 && Notes.Count == 0)
                    Notes.Add($"LIMIT cuts between two rows that ORDER BY puts level, so a database may give either: add another column to ORDER BY.");
    }

    private static Datum[] Full(IReadOnlyList<Datum> row, int wide) => Enumerable.Range(0, wide).Select(c => c < row.Count ? row[c] : Datum.Null).ToArray();

    // ------------------------------------------------------------------ values

    private Func<SqlExpr, Datum?> OfRow(Datum[] cells) => e => e.Kind == SqlKind.Column ? cells[e.Index] : null;

    /// <summary>Is a condition true for a row of all the tables together?</summary>
    internal bool Holds(SqlExpr test, Datum[] cells) => Truth(Eval(test, OfRow(cells)), test) == true;

    private Func<SqlExpr, Datum?> OfGroup(SqlGroup g) => e =>
    {
        for (int k = 0; k < Keys.Count; k++) if (Keys[k].Same == e.Same) return g.Keys[k];
        for (int t = 0; t < Totals.Count; t++) if (Totals[t].Same == e.Same) return g.Totals[t];
        return null;
    };

    private Datum Total(SqlExpr e, IReadOnlyList<SqlRow> rows)
    {
        if (e.Star) return Datum.Of(rows.Count);
        // A total leaves out what is missing: COUNT(phone) counts the phones there are.
        var values = rows.Select(r => Eval(e.Of[0], OfRow(r.Cells))).Where(v => !v.IsNull).ToList();
        if (e.Distinct)
        {
            var once = new List<Datum>();
            foreach (var v in values) if (!once.Any(o => Alike(o, v))) once.Add(v);
            values = once;
        }
        if (e.Name == "COUNT") return Datum.Of(values.Count);
        if (values.Count == 0) return Datum.Null;
        if (e.Name is "MIN" or "MAX") return values.Aggregate((a, b) => Compare(b, a, e) is var way && (e.Name == "MIN" ? way < 0 : way > 0) ? b : a);
        if (values.FirstOrDefault(v => v.Kind != DatumKind.Number) is { Kind: not DatumKind.Missing } wrong) throw new SqlProblem($"{Query.Written(e)} adds up numbers, and one of its values is {wrong.Said}.");
        decimal sum = values.Sum(v => v.Number);
        return Datum.Of(e.Name == "SUM" ? sum : sum / values.Count);
    }

    /// <summary>The value of an expression; <paramref name="look"/> knows the columns (and the totals).</summary>
    private Datum Eval(SqlExpr e, Func<SqlExpr, Datum?> look)
    {
        if (look(e) is { } known) return known;
        switch (e.Kind)
        {
            case SqlKind.Value: return e.Value;
            case SqlKind.Minus: return Eval(e.Of[0], look) is var m && m.IsNull ? m : Datum.Of(-Num(m, e));
            case SqlKind.Work:
            {
                var (a, b) = (Eval(e.Of[0], look), Eval(e.Of[1], look));
                // With something missing the answer is missing.
                if (a.IsNull || b.IsNull) return Datum.Null;
                if (e.Name == "||") return Datum.Of(a + b.ToString());
                decimal x = Num(a, e), y = Num(b, e);
                try
                {
                    switch (e.Name)
                    {
                        case "+": return Datum.Of(x + y);
                        case "-": return Datum.Of(x - y);
                        case "*": return Datum.Of(x * y);
                    }
                    if (y == 0) throw new SqlProblem($"{Query.Written(e)} divides by 0.");
                    if (e.Name == "%") return Datum.Of(x % y);
                    if (x.Scale == 0 && y.Scale == 0 && x % y != 0) throw new SqlProblem($"{Query.Written(e)} is {x} / {y}: some databases say {Math.Truncate(x / y)}, others {Datum.Of(x / y)}. Write one of them with a point ({y}.0).");
                    return Datum.Of(x / y);
                }
                catch (OverflowException) { throw new SqlProblem($"{Query.Written(e)} is too large a number."); }
            }
            case SqlKind.Compare: return Datum.Of(Compared(e.Name, Eval(e.Of[0], look), Eval(e.Of[1], look), e));
            case SqlKind.And:
            {
                bool? a = Truth(Eval(e.Of[0], look), e.Of[0]), b = Truth(Eval(e.Of[1], look), e.Of[1]);
                return Datum.Of(a == false || b == false ? false : a is null || b is null ? null : true);
            }
            case SqlKind.Or:
            {
                bool? a = Truth(Eval(e.Of[0], look), e.Of[0]), b = Truth(Eval(e.Of[1], look), e.Of[1]);
                return Datum.Of(a == true || b == true ? true : a is null || b is null ? null : false);
            }
            case SqlKind.Not: return Datum.Of(!Truth(Eval(e.Of[0], look), e.Of[0]));
            case SqlKind.Null: return Datum.Of(Eval(e.Of[0], look).IsNull != e.Not);
            case SqlKind.Between:
            {
                var a = Eval(e.Of[0], look);
                bool? low = Compared(">=", a, Eval(e.Of[1], look), e), high = Compared("<=", a, Eval(e.Of[2], look), e);
                bool? inside = low == false || high == false ? false : low is null || high is null ? null : true;
                return Datum.Of(e.Not ? !inside : inside);
            }
            case SqlKind.In:
            {
                var a = Eval(e.Of[0], look);
                var each = e.Of.Skip(1).Select(o => Compared("=", a, Eval(o, look), e)).ToList();
                bool? any = each.Any(x => x == true) ? true : each.Any(x => x is null) ? null : false;
                return Datum.Of(e.Not ? !any : any);
            }
            case SqlKind.Like:
            {
                var (a, p) = (Eval(e.Of[0], look), Eval(e.Of[1], look));
                if (a.IsNull || p.IsNull) return Datum.Null;
                if (a.Kind != DatumKind.Text || p.Kind != DatumKind.Text) throw new SqlProblem($"{Query.Written(e)}: LIKE compares text, and {(a.Kind != DatumKind.Text ? a : p).Said} is none.");
                bool exact = Like(a.Text, p.Text, false), loose = Like(a.Text, p.Text, true);
                bool fits = exact == loose ? exact : Habits.IgnoreCase is { } ignore ? ignore ? loose : exact : throw Letters(e, a, p);
                return Datum.Of(fits != e.Not);
            }
            case SqlKind.Call when !e.IsTotal: return Function(e, e.Of.Select(o => Eval(o, look)).ToList());
            default: throw new SqlProblem($"{Query.Written(e)} cannot be worked out here.");
        }
    }

    private Datum Function(SqlExpr e, IReadOnlyList<Datum> of)
    {
        if (e.Name == "COALESCE") return of.FirstOrDefault(v => !v.IsNull);
        if (of.Any(v => v.IsNull)) return Datum.Null;
        if (e.Name == "ABS") return Datum.Of(Math.Abs(Num(of[0], e)));
        if (e.Name == "ROUND")
        {
            decimal places = of.Count > 1 ? Num(of[1], e) : 0;
            if (places is < 0 or > 10 || places != Math.Floor(places)) throw new SqlProblem($"{Query.Written(e)}: ROUND keeps 0 to 10 places.");
            return Datum.Of(Math.Round(Num(of[0], e), (int)places, MidpointRounding.AwayFromZero));
        }
        if (of[0].Kind != DatumKind.Text) throw new SqlProblem($"{Query.Written(e)}: {e.Name} takes text, and {of[0].Said} is none.");
        string text = of[0].Text;
        return e.Name switch { "UPPER" => Datum.Of(text.ToUpperInvariant()), "LOWER" => Datum.Of(text.ToLowerInvariant()), "TRIM" => Datum.Of(text.Trim(' ')), _ => Datum.Of(new StringInfo(text).LengthInTextElements) };
    }

    private decimal Num(Datum v, SqlExpr e) => v.Kind == DatumKind.Number ? v.Number : throw new SqlProblem($"{Query.Written(e)} works with numbers, and {v.Said} is none.");

    private bool? Truth(Datum v, SqlExpr e) => v.IsNull ? null : v.Kind == DatumKind.Truth ? v.Truth : throw new SqlProblem($"{Query.Written(e)} is {v.Said}, and not a condition that is true or false.");

    private bool? Compared(string sign, Datum a, Datum b, SqlExpr e)
    {
        // Nothing can be said about what is not known: neither that it is the same, nor that it is not.
        if (a.IsNull || b.IsNull) return null;
        if (sign is "=" or "<>") return Equal(a, b, e) == (sign == "=");
        int way = Compare(a, b, e);
        return sign switch { "<" => way < 0, "<=" => way <= 0, ">" => way > 0, _ => way >= 0 };
    }

    private bool? Equal(Datum a, Datum b, SqlExpr? e)
    {
        if (a.IsNull || b.IsNull) return null;
        if (a.Kind != b.Kind) throw new SqlProblem($"{(e is null ? "USING" : Query.Written(e))} compares {a.Said} with {b.Said}.");
        if (a.Kind != DatumKind.Text || a.Text == b.Text) return a.Equals(b);
        return a.Text.Equals(b.Text, StringComparison.OrdinalIgnoreCase) && (Habits.IgnoreCase ?? throw Letters(e, a, b));
    }

    private static SqlProblem Letters(SqlExpr? e, Datum a, Datum b) =>
        new($"'{a}' and '{b}' differ only in capital letters: some databases take them for the same, others do not. Write them alike, or give the scene \"ignoreCase\": true or false.");

    private int Compare(Datum a, Datum b, SqlExpr e)
    {
        if (a.Kind != b.Kind) throw new SqlProblem($"{Query.Written(e)} compares {a.Said} with {b.Said}.");
        return Datum.Order(a, b);
    }

    /// <summary>Alike in GROUP BY and DISTINCT, where what is missing goes together.</summary>
    private bool Alike(Datum a, Datum b) => a.IsNull || b.IsNull ? a.IsNull && b.IsNull : a.Kind == b.Kind && Equal(a, b, null) == true;

    /// <summary>% stands for any letters, _ for one.</summary>
    internal static bool Like(string text, string pattern, bool ignoreCase)
    {
        if (ignoreCase) (text, pattern) = (text.ToUpperInvariant(), pattern.ToUpperInvariant());
        int t = 0, p = 0, star = -1, from = 0;
        while (t < text.Length)
        {
            if (p < pattern.Length && pattern[p] == '%') { star = p++; from = t; }
            else if (p < pattern.Length && (pattern[p] == '_' || pattern[p] == text[t])) { p++; t++; }
            else if (star >= 0) { p = star + 1; t = ++from; }
            else return false;
        }
        while (p < pattern.Length && pattern[p] == '%') p++;
        return p == pattern.Length;
    }

    // ------------------------------------------------------------------ a change

    /// <summary>What a statement does to a table's rows: rows put in, cells that become something else, rows taken out (by their places before it).</summary>
    internal sealed record Changes(IReadOnlyList<Datum[]> Added, IReadOnlyList<(int Row, int Column, Datum Now)> Changed, IReadOnlyList<int> Deleted);

    public static Changes Change(SqlChange change, DataTable table, IReadOnlyList<DataTable> tables, SqlHabits? habits = null)
    {
        // The rows are looked at as a query on this one table would.
        var run = new SqlRun { Query = new SqlQuery { Text = change.Text, From = new(change.Table, change.Table) }, Sources = new[] { table }, Habits = habits ?? SqlHabits.None };
        for (int c = 0; c < table.Columns.Count; c++) run.Fields.Add(new(0, table.Columns[c].Name, c));
        int Column(string name) => run.Fields.FindIndex(f => f.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is >= 0 and var at ? at
            : throw new SqlProblem($"there is no column {name} in {table.Name} (there are {string.Join(", ", table.Columns.Select(c => c.Name))}).");
        if (change.Where is { } where) { run.Know(where, "WHERE"); run.NoTotals(where, "WHERE"); }
        var hit = table.Rows.Select((r, i) => (Cells: Full(r, table.Columns.Count), i)).Where(x => change.Where is null || run.Truth(run.Eval(change.Where, run.OfRow(x.Cells)), change.Where) == true).ToList();
        switch (change.Kind)
        {
            case "DELETE": return new(Array.Empty<Datum[]>(), Array.Empty<(int, int, Datum)>(), hit.Select(h => h.i).ToList());
            case "UPDATE":
            {
                var set = change.Set.Select(s => (Column: Column(s.Column), s.Value)).ToList();
                foreach (var (_, value) in set) { run.Know(value, "SET"); run.NoTotals(value, "SET"); }
                // Every new value is worked out from the row as it was.
                return new(Array.Empty<Datum[]>(), hit.SelectMany(h => set.Select(s => (h.i, s.Column, run.Eval(s.Value, run.OfRow(h.Cells))))).ToList(), Array.Empty<int>());
            }
            default:
            {
                var into = change.Columns?.Select(Column).ToList() ?? Enumerable.Range(0, table.Columns.Count).ToList();
                var added = new List<Datum[]>();
                foreach (var row in change.Rows)
                {
                    if (row.Count != into.Count) throw new SqlProblem($"INSERT gives {row.Count} value{(row.Count == 1 ? "" : "s")} for {into.Count} column{(into.Count == 1 ? "" : "s")}.");
                    var cells = new Datum[table.Columns.Count];
                    for (int k = 0; k < row.Count; k++)
                    {
                        if (row[k].All.Any(x => x.Kind == SqlKind.Column)) throw new SqlProblem($"{run.Query.Written(row[k])} is a column's name where INSERT needs a value: text stands in single quotes.");
                        cells[into[k]] = run.Eval(row[k], _ => null);
                    }
                    added.Add(cells);
                }
                return new(added, Array.Empty<(int, int, Datum)>(), Array.Empty<int>());
            }
        }
    }
}
