using System.Globalization;

namespace ClickTrail.Core.Video;

/// <summary>
/// Tables of data: rows that come, change, sort and go; a query and its rows, clause by clause; joins; an index; a plan; a wide
/// table split up; documents; data files; cleaning; and what operations cost. What is shown is worked out from the given rows.
/// </summary>
public sealed partial class TableFamily : SceneFamily<TableScene>
{
    internal enum View { Rows, Result, Clauses, Plan, Joins, Index, Split, Documents, File, Clean, Costs }

    private const int MostTables = 3, MostFileLines = 14, MostCleanSteps = 8, MostPlanDepth = 7, MostCosts = 9;

    public override SceneKind Kind => SceneKind.Table;
    public override string Summary => Text.AppWords.N("tables of data: rows added, changed and sorted; a query with its result, clause by clause or as a plan; joins, an index, a wide table split up, documents, data files, cleaning, and what operations cost");
    public override string Example => """{ "name": "customers", "columns": ["id: int key", "name", "city"], "rows": [[1, "Asha", "Pune"], [2, "Ravi", "Delhi"], [3, "Meera", null]], "query": "SELECT name FROM customers WHERE city = 'Pune'" }""";
    public override string Guide => """
        table { name: "customers", columns ["id: int key", "name", "city_id: int -> cities.id"], rows [[1, "Asha", null], …] }, or tables [{ name, columns, rows }, …] for more than one. Up to 8 rows each. null is missing (NULL), "" an empty text.
        What it shows follows from what is given; everything is worked out from the rows:
        - Rows that change: steps [{ at, table, add [4, "Kiran", "Agra"] | change: 2 (the key; the row's number without one), set { "city": "Pune" } | delete: 3 | sort: "city, spent desc" |
          mark ["city" (a column), "#3" (a row), "#3.city" (a cell), "missing", "empty", "zero"] | run: "UPDATE customers SET …" (also INSERT, DELETE), note }]. arrive: "one-by-one" or "sentences" lets the rows come in turn.
        - query: "SELECT …" with JOIN, WHERE, GROUP BY, HAVING, ORDER BY, LIMIT, COUNT/SUM/AVG/MIN/MAX: the rows it uses light up and the result fills in. explain: "clauses" shows each clause at work, in the order a database works them out;
          explain: "plan" the steps a database could take, with rows and costs (indexes ["orders.customer_id"] lets it use an index). Where databases differ it asks: nulls: "first" | "last", ignoreCase: true | false.
        - join: "customers.id = orders.customer_id", kinds ["inner", "left", "right", "full", "cross"], show: "customers.name, orders.total": lines between the rows that match, and the rows of each kind.
        - index { column: "id", find: 5, to: 8 (from … to), keys: 3 (in a node), scale { rows: 1000000, keys: 200 } }: every row read, against the way down the index.
        - plan { step: "Join", detail, rows: 40, cost: 120, from [{ step … }] }: a plan with your own numbers.
        - split { depends ["customer_id -> customer, city"], names { "customer_id": "customers" } }: a wide table split up from what decides what; every key column is marked "key".
        - documents [{ "id": 1, "items": [{ … }] }] or data by its key { "cart:7": { … } }: nested boxes beside the same data as tables (name: "orders").
        - file { name: "people.csv", text [lines] or path, format: "csv" | "json", separator: ";" }: a data file opened as a table, with the kind of each column.
        - clean [{ do: "trim" | "case" (to: "upper" | "lower" | "title") | "fill" (with) | "replace" (set { "Bombay": "Mumbai" }) | "doubles" | "drop" | "number" | "date" (from: "dd/MM/yyyy"), columns, at, note }]: before and after, for the rows given or the file.
        - costs { operations ["Look up", "Add"], of { "Array": ["1", "n"], "Balanced tree": ["log n", "log n"] } }; steps [{ mark: "Look up" | "#Array" | "#Array.Add", n: 1000 (how many steps), note }].
        In the views that are worked out, steps give only at and note, one for each stage in turn (a clause, a kind of join, a document …); note: "" leaves its own words out.
        """;

    protected override TableScene? In(Scene s) => s.Table;

    internal static View ViewOf(TableScene v) =>
        v.Costs is not null ? View.Costs : v.Documents is not null ? View.Documents : v.Split is not null ? View.Split : v.Index is not null ? View.Index
        : v.Plan is not null || v.Query is not null && v.Explain == QueryView.Plan ? View.Plan : v.Query is not null ? v.Explain == QueryView.Clauses ? View.Clauses : View.Result
        : v.Join is not null || v.Kinds is { Count: > 0 } ? View.Joins : v.Clean is { Count: > 0 } ? View.Clean : v.File is not null ? View.File : View.Rows;

    /// <summary>The table that is cleaned: of the file when there is one.</summary>
    private static DataTable? CleanFrom(TableScene v) => v.File is { } file ? DataRead.Of(file).Read?.Table : v.All.FirstOrDefault();

    protected override ScenePlan Plan(TableScene v, Scene s, PlanInput input) => Draw(v, input);

    private static FigurePlan Draw(TableScene v, PlanInput input) => ViewOf(v) switch
    {
        View.Costs => PlanCosts(v, input), View.Documents => PlanDocuments(v, input), View.Split => PlanSplit(v, input), View.Index => PlanIndex(v, input), View.Plan => PlanSteps(v, input), View.Result => PlanResult(v, input),
        View.Clauses => PlanClauses(v, input), View.Joins => PlanJoins(v, input), View.Clean => PlanClean(v, input), View.File => PlanFile(v, input), _ => PlanRows(v, input),
    };

    protected override IEnumerable<string?> Words(TableScene v) => v.Steps.Select(s => s.Note).Concat((v.Clean ?? new()).Select(c => c.Note)).Concat(v.Costs is { } c ? c.Operations.Concat(c.Of.Keys) : Array.Empty<string>())
        .Concat(v.Plan is { } plan ? PlanNode.Given(plan).All.SelectMany(p => new[] { p.Step, p.Detail }) : Array.Empty<string>());

    protected override void Files(TableScene v, NameFile name) { if (v.File is { } file) name(NamedFileKind.Text, "the data file", file.Path, p => file.Path = p); }

    // ------------------------------------------------------------------ what is wrong

    protected override IEnumerable<string> Problems(TableScene v, Scene s) => Wrong(v).Select(p => "\"table\": " + p);

    private static string Many(int n, string one) => n == 1 ? $"1 {one}" : $"{n} {one}s";

    private static List<string> Wrong(TableScene v)
    {
        var wrong = new List<string>();
        var view = ViewOf(v);
        var shown = new (bool Given, string Name)[] { (v.Query is not null, "query"), (v.Join is not null, "join"), (v.Index is not null, "index"), (v.Plan is not null, "plan"), (v.Split is not null, "split"), (v.Documents is not null, "documents"), (v.Clean is { Count: > 0 } || v.File is not null, v.File is null ? "clean" : "file"), (v.Costs is not null, "costs") }.Where(x => x.Given).Select(x => x.Name).ToList();
        if (shown.Count > 1) { wrong.Add($"it has {string.Join(" and ", shown.Select(x => $"\"{x}\""))}, and a scene shows one thing: make a scene for each."); return wrong; }
        var tables = v.All;
        bool own = view is View.Costs or View.Documents or View.File || view == View.Clean && v.File is not null || v.Plan is not null;
        if (own && tables.Count > 0) wrong.Add($"\"{shown[0]}\" brings its own data: leave out {(v.Tables.Count > 0 ? "\"tables\"" : "\"columns\" and \"rows\"")}.");
        if (!own)
        {
            if (tables.Count == 0) { wrong.Add("it needs its \"columns\" ([\"id: int key\", \"name\"]) and \"rows\" ([[1, \"Asha\"]]); \"tables\" for more than one; or \"documents\", a \"file\", \"costs\" or a \"plan\"."); return wrong; }
            Tables(v, tables, view, wrong);
        }
        // What belongs to another view would do nothing here.
        if (view is not (View.Rows or View.Costs) && v.Arrive != TableArrival.Together) wrong.Add("\"arrive\" is for rows that change and for \"costs\": here they come in their own time.");
        if (v.Explain != QueryView.Result && v.Query is null && v.Plan is null) wrong.Add("\"explain\" goes with a \"query\".");
        if (v.Indexes is { Count: > 0 } && (v.Query is null || v.Explain != QueryView.Plan)) wrong.Add("\"indexes\" goes with a \"query\" and \"explain\": \"plan\".");
        if ((v.Kinds is { Count: > 0 } || v.Show is not null) && view != View.Joins) wrong.Add($"\"{(v.Show is null ? "kinds" : "show")}\" goes with a \"join\" (\"customers.id = orders.customer_id\").");
        if (v.Nulls is { } n && n is not ("first" or "last")) wrong.Add($"\"nulls\" is \"first\" or \"last\": where a sort puts what is missing (not \"{n}\").");
        wrong.AddRange(v.SecretProblems());
        if (wrong.Count > 0) return wrong;

        int stages = 0;
        string stage = "";
        switch (view)
        {
            case View.Rows: wrong.AddRange(TableStory.Follow(v).Problems); break;
            case View.Result: case View.Clauses: Query(v, view, wrong, out stages); stage = view == View.Clauses ? "clause" : "stage"; break;
            case View.Plan: PlanProblems(v, wrong, out stages); stage = "stage"; break;
            case View.Joins: Joins(v, wrong); (stages, stage) = (v.Kinds is { Count: > 0 } k ? k.Count : 4, "kind of join"); break;
            case View.Index: IndexProblems(v, wrong); (stages, stage) = (v.Index!.Scale is null ? 3 : 4, "stage"); break;
            case View.Split:
                if (SplitStory.Of(tables[0], v.Split!) is var (story, problem) && problem is not null) wrong.Add($"\"split\": {problem}");
                else if (SplitSizes(story!, false).After <= 0) wrong.Add("\"split\": all the tables together do not fit with letters that can be read: use fewer rows or columns.");
                else (stages, stage) = (story!.Steps.Count * 2, "stage");
                break;
            case View.Documents:
                if (DocumentTables.Of(v.Documents!, v.Name) is var (made, not) && not is not null) wrong.Add($"\"documents\": {not}");
                else if (made!.Documents.Count > 5) wrong.Add($"\"documents\" has {made.Documents.Count}, and up to 5 can be read at once.");
                else if (made.Tables.FirstOrDefault(t => t.Rows.Count > MostRows) is { } much) wrong.Add($"\"documents\": {TableStory.Called(much)} would have {much.Rows.Count} rows, and up to {MostRows} can be read at once.");
                else if (made.Tables.Count > MostTables) wrong.Add($"\"documents\" has {made.Tables.Count - 1} different lists, and up to {MostTables - 1} can be shown as tables of their own.");
                else if (DocumentSizes(made, false).Size <= 0) wrong.Add("\"documents\" and their tables do not fit with letters that can be read: use fewer or shorter ones.");
                else (stages, stage) = (made.Documents.Count + (made.Tables.Count > 1 ? 1 : 0), "document");
                break;
            case View.File: FileProblems(v, wrong); (stages, stage) = (3, "stage"); break;
            case View.Clean: CleanProblems(v, wrong); break;
            case View.Costs: Costs(v, wrong); break;
        }
        if (wrong.Count > 0) return wrong;
        if (view is not (View.Rows or View.Costs))
        {
            if (v.Steps.FindIndex(s => s.Add is not null || s.Change is not null || s.Set is not null || s.Delete is not null || s.Sort is not null || s.Run is not null || s.Mark is not null || s.N is not null || s.Table is not null) is >= 0 and var step)
                wrong.Add($"step {step + 1} changes or marks something, and what happens here is worked out: its steps give only \"at\" and \"note\", one for each {(stage.Length > 0 ? stage : "stage")}.");
            else if (view == View.Clean && v.Steps.Count > 0) wrong.Add("\"clean\" has steps of its own: write \"at\" and \"note\" in them, not in \"steps\".");
            else if (v.Steps.Count > stages && view != View.Clean) wrong.Add($"it has {Many(v.Steps.Count, "step")}, and here there {(stages == 1 ? "is" : "are")} {Many(stages, stage).Replace("kind of joins", "kinds of join")} to give one to.");
        }
        if (wrong.Count > 0) return wrong;
        // Last: the letters it comes to.
        var plan = Draw(v, PlanInput.Silent);
        double small = plan.Sheet.Figures.Where(f => f.Language is not null || f.Name.Contains(" cell ", StringComparison.Ordinal) && f.Shape != "pill" || f.Name.StartsWith("key ", StringComparison.Ordinal) || f.Name.StartsWith("structure ", StringComparison.Ordinal)).Select(f => f.TextSize).DefaultIfEmpty(99).Min();
        if (small < SmallestLetters - 0.5) wrong.Add("it is too wide for letters that can be read: use fewer columns, shorter texts, or fewer rows.");
        return wrong;
    }

    private static void Tables(TableScene v, IReadOnlyList<DataTable> tables, View view, List<string> wrong)
    {
        int many = view is View.Rows or View.Joins ? view == View.Joins ? 2 : MostTables : view is View.Index or View.Split or View.Clean ? 1 : 5;
        if (tables.Count > many) wrong.Add($"it has {tables.Count} tables, and {(many == 1 ? "this shows one" : $"up to {many} can be read at once")}.");
        if (view == View.Joins && tables.Count == 1) wrong.Add("a join needs two tables (\"tables\": [{ \"name\": \"customers\", … }, { \"name\": \"orders\", … }]).");
        if ((tables.Count > 1 || view is View.Result or View.Clauses or View.Plan or View.Joins or View.Split) && tables.FirstOrDefault(t => t.Name.Trim().Length == 0) is not null) wrong.Add("each table needs its \"name\" (\"customers\").");
        if (tables.Where(t => t.Name.Length > 0).GroupBy(t => t.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1) is { } twice) wrong.Add($"two tables are named \"{twice.Key}\".");
        foreach (var t in tables)
        {
            string name = TableStory.Called(t);
            if (t.Columns.Count == 0) { wrong.Add($"{name} needs its \"columns\" ([\"id: int key\", \"name\"])."); continue; }
            if (t.Columns.FindIndex(c => c.Name.Trim().Length == 0) is >= 0 and var empty) { wrong.Add($"column {empty + 1} of {name} needs a name."); continue; }
            if (t.Columns.GroupBy(c => c.Name.Trim(), StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1) is { } same) { wrong.Add($"{name} has two columns named \"{same.Key}\"."); continue; }
            if (t.Rows.FindIndex(r => r.Count != t.Columns.Count) is >= 0 and var odd) { wrong.Add($"row {odd + 1} of {name} has {Many(t.Rows[odd].Count, "value")}, and there are {Many(t.Columns.Count, "column")} (null where something is missing)."); continue; }
            if (t.Rows.Count > MostRows) wrong.Add($"{name} has {t.Rows.Count} rows, and up to {MostRows} can be read at once.");
            if (t.Rows.Count == 0 && view != View.Rows) wrong.Add($"{name} has no rows ([[1, \"Asha\"]]).");
            var key = t.Key;
            for (int a = 0; a < t.Rows.Count && key.Count > 0; a++)
            {
                if (key.FirstOrDefault(c => t.At(a, c).IsNull, -1) is >= 0 and var none) { wrong.Add($"row {a + 1} of {name} has no {t.Columns[none].Name}, and a key is never missing."); break; }
                if (Enumerable.Range(0, a).FirstOrDefault(b => key.All(c => t.At(a, c).Equals(t.At(b, c))), -1) is >= 0 and var before) { wrong.Add($"rows {before + 1} and {a + 1} of {name} have the same key ({TableStory.Keyed(t, CellsOf(t, a))}), and a key is there once."); break; }
            }
            // A link to a table that is here has to lead somewhere: a database would not take the row.
            for (int c = 0; c < t.Columns.Count; c++)
            {
                if (t.Columns[c].Links is not { } link) continue;
                int dot = link.LastIndexOf('.');
                var to = tables.FirstOrDefault(x => x.Name.Equals(dot < 0 ? link : link[..dot], StringComparison.OrdinalIgnoreCase));
                if (to is null) continue;
                int column = dot < 0 ? to.Key.Count == 1 ? to.Key[0] : -1 : to.Find(link[(dot + 1)..]);
                if (column < 0) { wrong.Add($"{t.Columns[c].Name} of {name} links to \"{link}\", and {TableStory.Called(to)} has no such column{(dot < 0 ? " to tell its rows apart (write \"" + link + ".id\")" : "")}."); continue; }
                int lost = Enumerable.Range(0, t.Rows.Count).FirstOrDefault(r => !t.At(r, c).IsNull && Enumerable.Range(0, to.Rows.Count).All(o => !to.At(o, column).Equals(t.At(r, c))), -1);
                if (lost >= 0) wrong.Add($"row {lost + 1} of {name} links to {to.Columns[column].Name} {t.At(lost, c)} of {to.Name}, which is not there: a database would refuse it. Add the row, or leave out the link (\"-> {link}\").");
            }
        }
    }

    private static void Query(TableScene v, View view, List<string> wrong, out int stages)
    {
        stages = 3;
        var (run, problem) = SqlRun.Try(v.Query ?? "", v.All, v.Habits);
        if (run is null) { wrong.Add($"\"query\": {problem}"); return; }
        var sources = run.Sources.Distinct().Count();
        if (view == View.Result && sources > MostTables) wrong.Add($"the query reads {sources} tables, and up to {MostTables} can be shown beside its result.");
        if (view != View.Clauses) return;
        stages = run.Query.Clauses.Count;
        if (MostWorking(run) is var most && most > MostRows) wrong.Add($"the query works with {most} rows at once, and up to {MostRows} can be followed clause by clause: use fewer rows, or \"explain\": \"result\".");
    }

    private static void PlanProblems(TableScene v, List<string> wrong, out int stages)
    {
        stages = 0;
        if (v.Plan is { } own)
        {
            var all = PlanNode.Given(own).All.ToList();
            if (all.Any(p => string.IsNullOrWhiteSpace(p.Step))) wrong.Add("each step of the \"plan\" needs its name (\"step\": \"Read orders\").");
            if (all.FirstOrDefault(p => !double.IsFinite(p.Rows) || !double.IsFinite(p.Cost) || p.Rows < 0 || p.Cost < 0) is { } less) wrong.Add($"\"rows\" and \"cost\" of the step \"{less.Step}\" are numbers from 0.");
        }
        else if (SqlRun.Try(v.Query ?? "", v.All, v.Habits) is var (run, problem) && run is null) wrong.Add($"\"query\": {problem}");
        if (wrong.Count > 0) return;
        PlanNode root;
        try { root = PlanFor(v); } catch (SqlProblem e) { wrong.Add($"\"query\": {e.Message}"); return; }
        stages = root.All.Count() + 1;
        var (wide, high, _) = PlanBoxes(root, v.Query is null ? 1600 : 946, 680);
        if (root.Depth > MostPlanDepth || high < 58) wrong.Add($"the plan has {root.Depth} steps one after another, and up to {MostPlanDepth} can be read.");
        else if (wide < 270) wrong.Add("the plan is too wide to be read: too many steps stand beside each other.");
    }

    private static void Joins(TableScene v, List<string> wrong)
    {
        var tables = v.All;
        var kinds = v.Kinds is { Count: > 0 } own ? own : new List<JoinKind> { JoinKind.Inner, JoinKind.Left, JoinKind.Right, JoinKind.Full };
        if (kinds.Distinct().Count() < kinds.Count) wrong.Add("a kind of join is there twice in \"kinds\".");
        if (string.IsNullOrWhiteSpace(v.Join)) { wrong.Add($"\"join\" says which rows match (\"{tables[0].Name}.id = {tables[1].Name}.{tables[1].Columns.Select(c => c.Name).FirstOrDefault(c => c.EndsWith("_id", StringComparison.OrdinalIgnoreCase)) ?? "id"}\")."); return; }
        foreach (var kind in kinds)
            if (SqlRun.Try(JoinQuery(v, tables, kind), tables, v.Habits) is (null, var problem)) { wrong.Add($"\"join\": {problem}"); return; }
    }

    private static void IndexProblems(TableScene v, List<string> wrong)
    {
        var x = v.Index!;
        var t = v.All[0];
        int c = t.Find(x.Column);
        if (c < 0) { wrong.Add(x.Column.Trim().Length == 0 ? "\"index\" needs its \"column\" (\"id\")." : $"\"index\": {TableStory.Called(t)} has no column \"{x.Column}\" (there are {string.Join(", ", t.Columns.Select(k => k.Name))})."); return; }
        var values = Enumerable.Range(0, t.Rows.Count).Select(r => t.At(r, c)).Where(d => !d.IsNull).ToList();
        if (x.Keys is < 2 or > 4) wrong.Add("\"keys\" of the index is how many keys a node here holds: 2 to 4 (\"scale\" has its own).");
        else if (values.Count <= x.Keys) wrong.Add($"the index has only one node: with {x.Keys} keys in a node it takes {x.Keys + 1} rows or more to have a way down.");
        if (x.Find is not { IsNull: false } find) { wrong.Add("\"index\" needs \"find\": the value that is looked up (5, or \"Pune\")."); return; }
        if (values.Count > 0 && values.All(d => d.Kind != find.Kind)) wrong.Add($"\"find\" is {find.Said}, and {x.Column} holds {(values[0].Kind == DatumKind.Number ? "numbers" : "texts")}.");
        if (x.To is { IsNull: false } to && (to.Kind != find.Kind || Datum.Order(to, find) < 0)) wrong.Add("\"to\" of the index comes after \"find\": from the one to the other.");
        if (x.Scale is not { } scale) return;
        if (!(scale.Rows >= 1 && scale.Rows <= 1e15) || !(scale.Keys >= 2 && scale.Keys <= 1e6)) wrong.Add("\"scale\" needs \"rows\" (1000000), and \"keys\" in a node from 2 (200 is usual).");
        if (x.To is { IsNull: false }) wrong.Add("\"scale\" goes with one value: how many rows lie between two is not known for a larger table.");
    }

    private static void FileProblems(TableScene v, List<string> wrong)
    {
        var f = v.File!;
        if (f.Text is { Count: > 0 } && !string.IsNullOrWhiteSpace(f.Path)) { wrong.Add("the \"file\" has \"text\" and \"path\": give one of them."); return; }
        if (f.Text is null or { Count: 0 } && f.Path is { Length: > 0 } path && !File.Exists(path)) { wrong.Add($"the data file was not found: {path}"); return; }
        if (f.Separator is { Length: > 0 } sep && sep is not ("tab" or "\\t") && sep.Length != 1) wrong.Add("\"separator\" is one sign (\",\", \";\", or \"tab\").");
        var (read, problem) = DataRead.Of(f);
        if (read is null) { wrong.Add($"the data file: {problem}"); return; }
        if (read.Table.Rows.Count > MostRows) { wrong.Add($"the data file has {read.Table.Rows.Count} rows, and up to {MostRows} can be read at once: use a part of it."); return; }
        if (ViewOf(v) != View.File) return;
        var lines = f.Lines();
        if (lines.Count > MostFileLines) wrong.Add($"the data file has {lines.Count} lines, and up to {MostFileLines} can be read at once: write each object in one line, or use a part of it.");
        else if (FileSizes(read, lines, false) is var (code, fit, _) && Math.Min(code, fit.Size) < SmallestLetters - 0.5) wrong.Add("the data file is too wide for letters that can be read: use fewer columns or shorter lines.");
    }

    private static void CleanProblems(TableScene v, List<string> wrong)
    {
        if (v.File is not null) FileProblems(v, wrong);
        if (wrong.Count > 0 || CleanFrom(v) is not { } table) return;
        if (v.Clean!.Count > MostCleanSteps) wrong.Add($"\"clean\" has {v.Clean.Count} steps, and up to {MostCleanSteps} can be followed.");
        var (done, problems) = CleanDone.Follow(table, v.Clean);
        wrong.AddRange(problems);
        if (problems.Count == 0 && done.All(d => d.Changed.Count + d.Gone.Count == 0)) wrong.Add("\"clean\" changes nothing in these rows.");
    }

    private static void Costs(TableScene v, List<string> wrong)
    {
        var c = v.Costs!;
        if (c.Operations.Count == 0 || c.Of.Count == 0) { wrong.Add("\"costs\" needs \"operations\" ([\"Look up\", \"Add\"]) and \"of\": what each costs for every structure ({ \"Array\": [\"1\", \"n\"] })."); return; }
        if (c.Of.Count > MostCosts || c.Operations.Count > 6) wrong.Add($"\"costs\" has {c.Of.Count} rows and {Many(c.Operations.Count, "operation")}: up to {MostCosts} rows and 6 operations can be read at once.");
        foreach (var (name, costs) in c.Of)
        {
            if (costs.Count != c.Operations.Count) wrong.Add($"\"{name}\" has {Many(costs.Count, "cost")} for {Many(c.Operations.Count, "operation")}: give one for each.");
            foreach (var cost in costs) if (Growth.Read(cost) is null) wrong.Add($"\"{cost}\" is no cost: write \"1\", \"log n\", \"n\", \"n log n\", \"n^2\" or \"2^n\".");
        }
        for (int k = 0; k < v.Steps.Count; k++)
        {
            var s = v.Steps[k];
            if (s.Add is not null || s.Change is not null || s.Set is not null || s.Delete is not null || s.Sort is not null || s.Run is not null || s.Table is not null) wrong.Add($"step {k + 1} changes rows, and in a table of costs a step has \"mark\", \"n\" and \"note\".");
            if (s.N is { } n && !(n >= 1 && n <= 1e12)) wrong.Add($"\"n\" of step {k + 1} is for how many things the steps are counted: 1 or more (1000).");
            foreach (var mark in s.Mark ?? new()) if (CostPlace(c, mark).Problem is { } not) wrong.Add($"\"mark\" of step {k + 1}: {not}");
        }
    }

    // ------------------------------------------------------------------ in words

    protected override string? Describe(TableScene v, Scene s)
    {
        if (Wrong(v).Count > 0) return null;
        static string Row(IEnumerable<Datum> cells) => string.Join(", ", cells.Select(c => c.Kind == DatumKind.Text && c.Text.Length == 0 ? "an empty text" : c.ToString()));
        static string Some(IReadOnlyList<Datum[]> rows) => rows.Count == 0 ? "no rows" : $"{Many(rows.Count, "row")}: {string.Join("; ", rows.Take(5).Select(Row))}{(rows.Count > 5 ? "; …" : "")}";
        switch (ViewOf(v))
        {
            case View.Result: case View.Clauses:
            {
                var run = SqlRun.Of(SqlReader.Query(v.Query), v.All, v.Habits);
                string order = ViewOf(v) == View.Clauses ? $" It is worked out in the order {string.Join(", ", run.Query.Working.Select(c => run.Query.Clauses[c].Name))}." : "";
                return $"The query {string.Join(' ', run.Query.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))} gives {Some(run.Rows.ToList())}.{order}";
            }
            case View.Joins:
            {
                var kinds = v.Kinds is { Count: > 0 } own ? own : new List<JoinKind> { JoinKind.Inner, JoinKind.Left, JoinKind.Right, JoinKind.Full };
                return $"{v.All[0].Name} and {v.All[1].Name} joined where {v.Join}: {string.Join(", ", kinds.Select(k => $"{k.ToString().ToLowerInvariant()} join {Many(SqlRun.Of(SqlReader.Query(JoinQuery(v, v.All, k)), v.All, v.Habits).Kept.Count, "row")}"))}.";
            }
            case View.Index:
            {
                var (way, leaves, found) = TreeOf(v).Look(v.Index!.Find!.Value, v.Index.To is { IsNull: false } to ? to : v.Index.Find.Value);
                return $"An index on {v.Index.Column} beside a table of {v.All[0].Rows.Count} rows. {LookFor(v)[(LookFor(v).IndexOf("WHERE", StringComparison.Ordinal) + 6)..]}: with the index {Many(way.Count + leaves.Count - 1, "node")} and {Many(found.Count, "row")} are read, without it all {v.All[0].Rows.Count} rows.";
            }
            case View.Plan:
            {
                var steps = PlanFor(v).All.ToList();
                return $"A plan of {Many(steps.Count, "step")}: {string.Join("; ", steps.Select(p => $"{p.Step}, {NumberStyle.Plain.Write(p.Rows, 0)} row{(p.Rows == 1 ? "" : "s")}"))}. The step \"{steps.MaxBy(p => p.Cost)!.Step}\" costs most.";
            }
            case View.Split:
            {
                var story = SplitStory.Of(v.All[0], v.Split!).Story!;
                return $"The table {story.Table.Name} is split into {Many(story.Steps[^1].After.Count, "table")}: {string.Join("; ", story.Steps[^1].After.Select(p => $"{p.Name} with {string.Join(", ", p.Columns.Select(c => story.Table.Columns[c].Name))}"))}.";
            }
            case View.Documents:
            {
                var made = DocumentTables.Of(v.Documents!, v.Name).Made!;
                return $"{(made.ByKey ? $"{Many(made.Documents.Count, "value")} kept by a key" : Many(made.Documents.Count, "document"))} beside the same data as {(made.Tables.Count == 1 ? "a table" : "tables")}: {string.Join("; ", made.Tables.Select(t => $"{(t.Name.Length > 0 ? t.Name + " with " : "")}{Many(t.Rows.Count, "row")} ({string.Join(", ", t.Columns.Select(c => c.Name))})"))}.";
            }
            case View.File:
            {
                var read = DataRead.Of(v.File!).Read!;
                return $"The data file {v.File!.Name ?? (v.File.Path is { } p ? Path.GetFileName(p) : "")}".TrimEnd() + $" as a table of {Many(read.Table.Rows.Count, "row")}: {string.Join(", ", read.Table.Columns.Select((c, i) => $"{c.Name} ({DataRead.Called(read.Kinds[i])})"))}.";
            }
            case View.Clean:
            {
                var (done, _) = CleanDone.Follow(CleanFrom(v)!, v.Clean!);
                return $"A table is cleaned. {string.Join(" ", done.Select((d, k) => $"{CleanSaid(v.Clean![k])}: {d.Count}."))} {Many(done[^1].After.Rows.Count, "row")} {(done[^1].After.Rows.Count == 1 ? "is" : "are")} left.";
            }
            case View.Costs:
                return $"What {string.Join(", ", v.Costs!.Operations)} cost: {string.Join("; ", v.Costs.Of.Select(o => $"{o.Key} {string.Join(", ", o.Value.Select(x => Growth.Read(x)!.Tex.Replace(@"\log", "log").Replace(@"\sqrt{n}", "√n")))}"))}.";
            default:
            {
                var story = TableStory.Follow(v);
                string start = string.Join(" ", story.Tables.Select((t, i) => $"{(t.Name.Length > 0 ? $"The table {t.Name}" : "A table")} with {string.Join(", ", t.Columns.Select(c => c.Name))}, and {Some(story.Start[i].Select(l => l.Cells).ToList())}."));
                var said = new List<string>();
                foreach (var c in story.Steps)
                {
                    var t = story.Tables[c.Table];
                    if (c.Added.Count > 0) said.Add($"added: {string.Join("; ", c.Added.Select(id => Row(c.After[c.Table].First(l => l.Id == id).Cells)))}");
                    if (c.Changed.Count > 0) said.Add($"changed: {string.Join("; ", c.Changed.Select(x => $"{t.Columns[x.Column].Name} from {x.Was} to {x.Now}"))}");
                    if (c.Deleted.Count > 0) said.Add($"taken out: {Many(c.Deleted.Count, "row")}");
                    if (c.Sorted is var (by, down)) said.Add($"sorted by {t.Columns[by].Name}{(down ? ", the largest first" : "")}");
                }
                return start + (said.Count == 0 ? "" : $" Then {string.Join(", ", said.Take(6))}.");
            }
        }
    }
}
