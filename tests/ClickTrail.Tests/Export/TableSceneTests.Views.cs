using ClickTrail.Core.Video;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>Every view of a table scene: what it shows at each step, what is told when it cannot be, and that it can be read in wide and upright frames.</summary>
public sealed partial class TableSceneTests
{
    private const string Two = """
        "tables": [ { "name": "customers", "columns": ["id: int key", "name", "city"], "rows": [[1, "Asha", "Pune"], [2, "Ravi", "Delhi"], [3, "Meera", null]] },
          { "name": "orders", "columns": ["id: int key", "customer_id: int -> customers.id", "total: int"], "rows": [[1, 1, 250], [2, 1, 100], [3, 2, 400], [4, 2, 90], [5, 3, 60]] } ]
        """;
    private const string People = """
        "name": "people", "columns": ["id: int key", "name", "city"], "rows": [[7, "Asha", "Pune"], [3, "Ravi", "Delhi"], [12, "Meera", "Agra"], [9, "Kiran", "Pune"], [1, "Tara", "Surat"], [15, "Dev", "Delhi"], [5, "Nila", "Agra"], [11, "Om", "Pune"]]
        """;
    private const string Documents = """
        { "name": "orders", "documents": [ { "id": 1, "customer": { "name": "Asha", "city": "Pune" }, "total": 190, "items": [ { "product": "Pen", "quantity": 2 }, { "product": "Book", "quantity": 1 } ], "tags": ["gift"] },
          { "id": 2, "customer": { "name": "Ravi" }, "total": 100, "items": [ { "product": "Pen", "quantity": 5 } ] } ] }
        """;
    private const string Costs = """
        { "costs": { "operations": ["Look up", "Search", "Add"], "of": { "Array": ["1", "n", "n"], "Hash table": ["1", "1", "1"], "Balanced tree": ["log n", "log n", "log n"], "Every pair": ["n^2", "2^n", "n log n"] } },
          "steps": [ { "mark": "Search", "note": "One column" }, { "mark": ["#Array", "#Balanced tree.Add"] }, { "n": 1000 } ] }
        """;
    private const string Dirty = """
        { "columns": ["id", "name", "city", "paid"], "rows": [[1, " Asha ", "pune", "₹1,200"], [2, "Ravi", null, "950"], [2, "Ravi", null, "950"], [3, "meera", "Bombay", "80"]],
          "clean": [ { "do": "trim" }, { "do": "case", "columns": ["name", "city"], "to": "title" }, { "do": "doubles" }, { "do": "fill", "columns": "city", "with": "unknown" }, { "do": "number", "columns": "paid" } ] }
        """;

    /// <summary>One of every view.</summary>
    public static readonly (string Name, string Part)[] Views =
    {
        ("rows", $$"""{ "name": "customers", {{Shop}}, "nulls": "last", "arrive": "one-by-one", "steps": [ { "add": [5, "Tara", "Agra", 80] }, { "change": 2, "set": { "city": "Pune" } }, { "delete": 1 }, { "sort": "spent desc" }, { "mark": ["spent", "#3", "#5.city"], "note": "A column, a row and a cell" }, { "mark": ["missing", "empty", "zero"] } ] }"""),
        ("statements", $$"""{ {{Two}}, "steps": [ { "run": "UPDATE orders SET total = total + 50 WHERE total < 100" }, { "run": "INSERT INTO orders VALUES (6, 3, 20)" }, { "run": "DELETE FROM orders WHERE customer_id = 1" } ] }"""),
        ("result", """{ "name": "customers", "columns": ["id: int key", "name", "city"], "rows": [[1, "Asha", "Pune"], [2, "Ravi", "Delhi"], [3, "Meera", null], [4, "Kiran", "Pune"]], "query": "SELECT name FROM customers WHERE city = 'Pune'" }"""),
        ("grouped result", $$"""{ {{Two}}, "query": "SELECT c.name, SUM(o.total) AS total FROM customers c JOIN orders o ON c.id = o.customer_id GROUP BY c.name ORDER BY total DESC" }"""),
        ("clauses", $$"""{ {{Two}}, "explain": "clauses", "query": "SELECT c.name, SUM(o.total) AS total FROM customers c JOIN orders o ON c.id = o.customer_id WHERE o.total >= 90 GROUP BY c.name HAVING COUNT(*) > 1 ORDER BY total DESC LIMIT 1" }"""),
        ("distinct", $$"""{ {{People}}, "explain": "clauses", "query": "SELECT DISTINCT city FROM people WHERE id > 3 ORDER BY city" }"""),
        ("all added up", $$"""{ {{Two}}, "explain": "clauses", "query": "SELECT COUNT(*) AS orders, SUM(total) AS total FROM orders WHERE customer_id = 2" }"""),
        ("joins", $$"""{ {{Two.Replace(" -> customers.id", "").Replace("[5, 3, 60]", "[5, 9, 60]")}}, "join": "customers.id = orders.customer_id", "kinds": ["inner", "left", "right", "full", "cross"] }"""),
        ("index", $$"""{ {{People}}, "index": { "column": "id", "find": 11, "scale": { "rows": 1000000 } } }"""),
        ("index of texts", $$"""{ {{People}}, "index": { "column": "city", "find": "Agra", "to": "Delhi", "keys": 2 } }"""),
        ("plan", $$"""{ {{Two}}, "explain": "plan", "query": "SELECT c.name, SUM(o.total) AS total FROM customers c JOIN orders o ON c.id = o.customer_id WHERE c.city = 'Pune' GROUP BY c.name ORDER BY total DESC" }"""),
        ("own plan", """{ "plan": { "step": "Sort", "detail": "by date", "rows": 1200, "cost": 14500, "from": [ { "step": "Join", "rows": 1200, "cost": 61200, "from": [ { "step": "Read orders", "detail": "keep this month", "rows": 1200, "cost": 1000000 }, { "step": "Read customers", "rows": 60000, "cost": 60000 } ] } ] } }"""),
        ("split", $$"""{ {{Lines}}, "split": { "depends": ["order_id -> customer_id", "customer_id -> customer, city", "product_id -> product, price"], "names": { "order_id": "orders", "product_id": "products", "customer_id": "customers" } } }"""),
        ("documents", Documents),
        ("by key", """{ "documents": { "cart:7": { "items": 3, "total": 270 }, "cart:8": { "items": 1, "total": 20 }, "visits": 12 } }"""),
        ("file", """{ "file": { "name": "people.csv", "text": ["id,name,city,joined,phone", "1,\"Rao, Asha\",Pune,2026-01-05,0091", "2,Ravi,,2026-02-10,0448", "3,Meera,Agra,2026-03-01,0771"] } }"""),
        ("list file", """{ "file": { "name": "people.json", "text": ["[", "  { \"id\": 1, \"name\": \"Asha\", \"score\": 8.5 },", "  { \"id\": 2, \"name\": \"Ravi\", \"city\": \"Pune\" },", "  { \"id\": 3, \"name\": null, \"score\": 9 }", "]"] } }"""),
        ("clean", Dirty),
        ("clean a file", """{ "file": { "name": "a.csv", "text": ["id,name", "1, asha", "2,RAVI"] }, "clean": [ { "do": "trim" }, { "do": "case", "to": "title", "note": "All names alike" } ] }"""),
        ("costs", Costs),
    };

    [Fact]
    public Task Every_view_can_be_read_in_wide_and_upright_frames() => FamilyCheck.AllAsync(Views.Select(v => Scene(v.Part)).ToList(), uprightToo: true);

    // ------------------------------------------------------------------ what is shown

    private static FigurePlan Drawn(string part, bool tall = false) => FamilyCheck.Plan(Scene(part), tall);
    private static string View(string name) => Views.First(v => v.Name == name).Part;
    /// <summary>The figures seen at a moment, those on others with what they stand on.</summary>
    private static List<Figure> Shown(FigurePlan plan, double t) => plan.Sheet.Figures.Where(f => f.Name.Length > 0 && f.At(t).Opacity > 0.5).ToList();

    [Theory]
    [InlineData("LIMIT 1", "LIMIT: keep only the first row.")]
    [InlineData("LIMIT 2", "LIMIT: keep the first 2 rows.")]
    [InlineData("LIMIT 5", "LIMIT: at most 5 rows, so all 3 stay.")]
    [InlineData("LIMIT 1 OFFSET 1", "LIMIT: leave out the first 1, and keep the next 1.")]
    [InlineData("WHERE a > 2 LIMIT 5", "LIMIT: at most 5 rows, so it stays.")]
    [InlineData("WHERE a > 9 LIMIT 1", "LIMIT: at most 1 row, and there are none.")]
    public void What_a_limit_does_is_said_as_it_is(string clauses, string says)
    {
        var plan = Drawn($$"""{ "name": "t", "columns": ["a: int key"], "rows": [[1], [2], [3]], "query": "SELECT a FROM t {{clauses}}", "explain": "clauses" }""", false);
        Assert.Equal(says, FamilyCheck.Says(plan, "note", plan.End + 1));
    }

    [Fact]
    public void Rows_move_to_their_places_and_signs_stand_beside_them()
    {
        var plan = Drawn(View("rows"));
        double Y(string row, double t) => plan.Find("customers row " + row)!.At(t).Y;
        double[] s = plan.Steps.ToArray();
        Assert.True(Y("1", s[0]) < Y("2", s[0]) && Y("2", s[0]) < Y("3", s[0]));
        // The new row has its plus while it is new, and only then.
        Assert.Contains(Shown(plan, s[1] - 0.05), f => f.Name == "sign plus customers row 4");
        Assert.DoesNotContain(Shown(plan, s[2]), f => f.Name.StartsWith("sign plus", StringComparison.Ordinal));
        // Row 1 goes, those under it close up.
        double first = Y("0", 0), second = Y("1", 0);
        Assert.DoesNotContain(Shown(plan, s[3] - 0.05), f => f.Name == "customers row 0");
        Assert.Equal(first, Y("1", s[3] - 0.05), 1);
        // The largest first: Meera 120, Tara 80, Ravi 0, Kiran without.
        double end = s[4] - 0.05;
        Assert.Equal(new[] { "2", "4", "1", "3" }, new[] { "1", "2", "3", "4" }.OrderBy(r => Y(r, end)));
        Assert.Equal(second - first, Y("4", end) - Y("2", end), 1);
    }

    [Fact]
    public void A_query_lights_the_rows_it_uses_and_fills_in_its_result()
    {
        var plan = Drawn(View("result"));
        double before = plan.Steps[1] - 0.02, after = plan.Steps[2] - 0.02, end = plan.End + 1;
        Assert.Equal(1, plan.Find("customers row 1")!.At(before).Opacity, 2);
        Assert.True(plan.Find("customers row 1")!.At(after).Opacity < 0.5 && plan.Find("customers row 2")!.At(after).Opacity < 0.5);
        Assert.Equal(1, plan.Find("customers row 0")!.At(after).Opacity, 2);
        Assert.Equal("2 of 4 rows match.", FamilyCheck.Says(plan, "note", after));
        Assert.Equal(new[] { "Asha", "Kiran" }, Shown(plan, end).Where(f => f.Name.StartsWith("result cell", StringComparison.Ordinal)).Select(f => f.LastText));
        Assert.DoesNotContain(Shown(plan, after), f => f.Name.StartsWith("result", StringComparison.Ordinal));
    }

    [Fact]
    public void Each_clause_leaves_the_rows_it_makes()
    {
        var plan = Drawn(View("clauses"));
        // FROM 3, JOIN 5 (Meera has one order), WHERE 4 (60 goes), GROUP BY 2, HAVING 2, SELECT 2, ORDER BY 2, LIMIT 1.
        string[] said = { "After FROM: 3 rows", "After JOIN: 5 rows", "After WHERE: 4 rows", "After GROUP BY: 2 rows", "After HAVING: 2 rows", "After SELECT: 2 rows", "After ORDER BY: 2 rows", "After LIMIT: 1 row" };
        Assert.Equal(said.Length, plan.Steps.Count);
        double Until(int k) => k + 1 < plan.Steps.Count ? plan.Steps[k + 1] - 0.02 : plan.End + 1;
        for (int k = 0; k < said.Length; k++)
        {
            Assert.Equal(said[k], FamilyCheck.Says(plan, "state", Until(k)));
            int rows = int.Parse(said[k].Split(' ')[^2]);
            Assert.Equal(rows, Shown(plan, Until(k)).Count(f => System.Text.RegularExpressions.Regex.IsMatch(f.Name, @"^table\d row ") && f.At(Until(k)).Opacity > 0.5));
        }
        // Asha 350, Ravi 490: the larger total is what is left.
        Assert.Equal(new[] { "Ravi", "490" }, Shown(plan, plan.End + 1).Where(f => f.Name.StartsWith("table", StringComparison.Ordinal) && f.Name.Contains(" cell ")).Select(f => f.LastText));
        // Without GROUP BY everything folds into one row.
        plan = Drawn(View("all added up"));
        Assert.Equal(new[] { "2", "490" }, Shown(plan, plan.End + 1).Where(f => f.Name.Contains(" cell ")).Select(f => f.LastText));
        // DISTINCT: of Pune, Agra, Pune, Delhi, Agra and Pune (id over 3) three are left, in order.
        plan = Drawn(View("distinct"));
        Assert.Equal(new[] { "Agra", "Delhi", "Pune" }, Shown(plan, plan.End + 1).Where(f => f.Name.Contains(" cell ")).OrderBy(f => f.At(plan.End + 1).Y).Select(f => f.LastText));
    }

    [Fact]
    public void A_step_s_own_words_take_the_place_of_the_scene_s()
    {
        var plan = Drawn(View("clauses").Replace("\"explain\"", "\"steps\": [ { \"note\": \"Here are our customers\" }, { \"note\": \"\" } ], \"explain\""));
        Assert.Equal("Here are our customers", FamilyCheck.Says(plan, "note", plan.Steps[1] - 0.05));
        Assert.Equal("", FamilyCheck.Says(plan, "note", plan.Steps[2] - 0.05) ?? "");
        Assert.StartsWith("WHERE: keep the rows", FamilyCheck.Says(plan, "note", plan.Steps[3] - 0.05));
    }

    [Fact]
    public void Each_kind_of_join_has_its_rows()
    {
        // Asha has 2 orders, Ravi 2, Meera none; one order has no customer: 4, 5, 5, 6 rows, and 3 × 5 with cross.
        var plan = Drawn(View("joins"));
        var chips = new[] { ("inner", "INNER: 4 rows"), ("left", "LEFT: 5 rows"), ("right", "RIGHT: 5 rows"), ("full", "FULL: 6 rows"), ("cross", "CROSS: 15 rows") };
        foreach (var (kind, says) in chips) Assert.Equal(says, FamilyCheck.Says(plan, "kind " + kind, plan.End + 1));
        int[] rows = { 4, 5, 5, 6, 7 };
        for (int k = 0; k < rows.Length; k++)
        {
            double t = k + 1 < rows.Length ? plan.Steps[k + 1] - 0.02 : plan.End + 1;
            Assert.Equal(rows[k], Shown(plan, t).Count(f => f.Name.StartsWith("result row", StringComparison.Ordinal)));
        }
        // More than 8 rows are not all shown.
        Assert.Equal("… 8 more rows", FamilyCheck.Says(plan, "result more", plan.End + 1));
        // The lines between matching rows stay.
        Assert.Equal(4, plan.Sheet.Figures.Count(f => f.Name.StartsWith("match ", StringComparison.Ordinal)));
    }

    [Fact]
    public void A_lookup_reads_less_than_every_row_and_says_how_much()
    {
        var plan = Drawn(View("index"));
        Assert.Equal("Every row: 8 rows read", FamilyCheck.Says(plan, "every row", plan.Steps[1] - 0.05));
        Assert.Equal("With the index: 2 nodes and 1 row read", FamilyCheck.Says(plan, "with the index", plan.Steps[3] - 0.05));
        Assert.Equal("Every row: 1,000,000 rows read", FamilyCheck.Says(plan, "every row", plan.End + 1));
        Assert.Equal("With the index: 3 nodes and 1 row read", FamilyCheck.Says(plan, "with the index", plan.End + 1));
        Assert.Contains(Shown(plan, plan.End), f => f.Name == "less with the index");
        // Agra (2) and Delhi (2) with 2 keys in a node: 3 levels, one more leaf, 4 rows: 8 against 8.
        var texts = Drawn(View("index of texts"));
        Assert.Equal("With the index: 4 nodes and 4 rows read", FamilyCheck.Says(texts, "with the index", texts.End + 1));
        Assert.DoesNotContain(Shown(texts, texts.End + 1), f => f.Name.StartsWith("less ", StringComparison.Ordinal));
        // What is not there is said.
        var none = Drawn(View("index").Replace("\"find\": 11", "\"find\": 10").Replace(", \"scale\": { \"rows\": 1000000 }", ""));
        Assert.Equal("10 is not here", FamilyCheck.Says(none, "not here", none.End + 1));
        Assert.Equal("With the index: 2 nodes read", FamilyCheck.Says(none, "with the index", none.End + 1));
    }

    [Fact]
    public void A_plan_counts_its_steps_and_names_the_one_that_costs_most()
    {
        // 3 customers read, 1 kept; 5 orders; 6 rows for the join, 2 match; they are grouped into 1, and 1 is sorted.
        var plan = Drawn(View("plan"));
        double end = plan.End + 1;
        Assert.Equal(new[] { ("1 row", "cost 3"), ("5 rows", "cost 5"), ("2 rows", "cost 6"), ("1 row", "cost 2"), ("1 row", "cost 1") },
            new[] { "Read all of customers c", "Read all of orders o", "Join with a hash table", "Group", "Sort" }.Select(s => (FamilyCheck.Says(plan, "rows of " + s, end)!, FamilyCheck.Says(plan, "cost of " + s, end)!)));
        Assert.Equal("All the steps together cost 17.", FamilyCheck.Says(plan, "note", end));
        // With an index the orders of the one customer are looked up: 2 levels and 2 rows.
        var looked = Drawn(View("plan").Replace("\"explain\"", "\"indexes\": [\"orders.customer_id\"], \"explain\""));
        Assert.Equal("cost 4", FamilyCheck.Says(looked, "cost of Look up in the index of orders o", looked.End + 1));
        Assert.Equal("All the steps together cost 12. Without the index it would be 17.", FamilyCheck.Says(looked, "note", looked.End + 1));
        var own = Drawn(View("own plan"));
        Assert.Equal("1,200 rows", FamilyCheck.Says(own, "rows of Sort", own.End + 1));
        Assert.Equal("All the steps together cost 1,135,700.", FamilyCheck.Says(own, "note", own.End + 1));
    }

    [Fact]
    public void A_split_names_its_normal_forms_and_marks_what_is_said_again()
    {
        var plan = Drawn(View("split"));
        double[] s = plan.Steps.ToArray();
        Assert.Equal(6, s.Length);
        Assert.Equal("First normal form", FamilyCheck.Says(plan, "form", s[1]));
        Assert.Equal("Second normal form", FamilyCheck.Says(plan, "form", s[4]));
        Assert.Equal("Third normal form", FamilyCheck.Says(plan, "form", plan.End + 1));
        int Marked(double t) => Shown(plan, t).Count(f => f.Name.StartsWith("mark ", StringComparison.Ordinal));
        // Order 1 says its customer twice (3 cells); two products are said again (4); one customer (2).
        Assert.Equal(new[] { 3, 4, 2, 0 }, new[] { Marked(s[1] - 0.05), Marked(s[3] - 0.05), Marked(s[5] - 0.05), Marked(plan.End + 1) });
        Assert.Equal("30 cells, 32 before", FamilyCheck.Says(plan, "cells", plan.End + 1));
        // A table that has moved is marked where it stands now.
        var column = Shown(plan, s[5] - 0.05).Single(f => f.Name == "orders column customer_id");
        var head = Shown(plan, s[5] - 0.05).Single(f => f.Name == "orders heading customer_id");
        Assert.Equal(head.At(s[5] - 0.05).X, column.At(s[5] - 0.05).X, 1);
    }

    [Fact]
    public void Each_document_fills_its_rows_and_each_line_of_a_file_its_row()
    {
        var plan = Drawn(Documents);
        int Rows(double t, FigurePlan p, string table) => Shown(p, t).Count(f => f.Name.StartsWith(table + " row", StringComparison.Ordinal));
        Assert.Equal((0, 0), (Rows(plan.Steps[0], plan, "orders"), Rows(plan.Steps[0], plan, "items")));
        Assert.Equal((1, 2, 1), (Rows(plan.Steps[1] - 0.02, plan, "orders"), Rows(plan.Steps[1] - 0.02, plan, "items"), Rows(plan.Steps[1] - 0.02, plan, "tags")));
        Assert.Equal((2, 3, 1), (Rows(plan.Steps[2] - 0.02, plan, "orders"), Rows(plan.Steps[2] - 0.02, plan, "items"), Rows(plan.Steps[2] - 0.02, plan, "tags")));
        Assert.Equal("Document 1: 1 row in orders, 2 rows in items and 1 row in tags.", FamilyCheck.Says(plan, "note", plan.Steps[1] - 0.05));

        var file = Drawn(View("file"));
        Assert.Equal(0, Rows(file.Steps[1], file, "table"));
        Assert.Equal(1, Rows(file.Steps[1] + 0.75, file, "table"));
        Assert.Equal(3, Rows(file.Steps[2] - 0.02, file, "table"));
        Assert.Equal(new[] { "whole number", "text", "text", "date", "text" }, new[] { "id", "name", "city", "joined", "phone" }.Select(c => FamilyCheck.Says(file, "table under " + c, file.End + 1)));
        Assert.Equal("Each column has one kind, which all its values fit. phone stays text: a number would lose the zeros in front.", FamilyCheck.Says(file, "note", file.End + 1));
        Assert.True(file.Find("quoted 2")!.At(file.Steps[1] - 0.05).Opacity > 0.3);
    }

    [Fact]
    public void Cleaning_counts_what_it_changed_and_costs_count_their_steps()
    {
        var plan = Drawn(Dirty);
        double end = plan.End + 1;
        Assert.Equal(new[] { "Spaces: 1 cell", "Letters: 2 cells", "Doubles: 1 row", "Fill gaps: 1 cell", "Numbers: 1 cell" }.Length, Shown(plan, end).Count(f => f.Name.StartsWith("stage ", StringComparison.Ordinal)));
        Assert.Equal("Spaces: 1 cell", FamilyCheck.Says(plan, "stage Spaces", end));
        Assert.Equal("Letters: 2 cells", FamilyCheck.Says(plan, "stage Letters", end));
        Assert.Equal("Doubles: 1 row", FamilyCheck.Says(plan, "stage Doubles", end));
        Assert.Equal("Numbers: 3 cells", FamilyCheck.Says(plan, "stage Numbers", end));
        Assert.Equal(3, Shown(plan, end).Count(f => f.Name.StartsWith("after row", StringComparison.Ordinal)));
        Assert.Contains(Shown(plan, end), f => f.Name == "after cell 0,name" && f.LastText == "Asha");
        // The spaces that cannot be seen are shown as dots.
        Assert.Contains(Shown(plan, end), f => f.Name == "before cell 0,name" && f.LastText == "·Asha·");

        var costs = Drawn(Costs);
        Assert.Equal("10 steps", FamilyCheck.Says(costs, "steps Balanced tree,Add", costs.End + 1));
        Assert.Equal("10^301^ steps", FamilyCheck.Says(costs, "steps Every pair,Search", costs.End + 1));
        Assert.Equal("1 step", FamilyCheck.Says(costs, "steps Hash table,Search", costs.End + 1));
        Assert.Contains(Shown(costs, costs.Steps[1] - 0.05), f => f.Name == "marked Search");
        Assert.DoesNotContain(Shown(costs, costs.Steps[2] - 0.05), f => f.Name == "marked Search");
    }

    // ------------------------------------------------------------------ what is told

    [Theory]
    [InlineData("""{ }""", "it needs its \"columns\"")]
    [InlineData("""{ "columns": ["id key", "name"], "rows": [[1, "Asha"], [1, "Ravi"]] }""", "rows 1 and 2 of the table have the same key (id 1), and a key is there once")]
    [InlineData("""{ "columns": ["id key", "name"], "rows": [[1, "Asha"], [null, "Ravi"]] }""", "row 2 of the table has no id, and a key is never missing")]
    [InlineData("""{ "columns": ["id", "name"], "rows": [[1, "Asha"], [2]] }""", "row 2 of the table has 1 value, and there are 2 columns")]
    [InlineData("""{ "columns": ["id", "ID"], "rows": [[1, 2]] }""", "the table has two columns named \"id\"")]
    [InlineData("""{ "columns": ["n"], "rows": [[1],[2],[3],[4],[5],[6],[7],[8],[9]] }""", "the table has 9 rows, and up to 8 can be read at once")]
    [InlineData("""{ "tables": [ { "name": "a", "columns": ["id key"], "rows": [[1]] }, { "name": "b", "columns": ["a_id -> a.id"], "rows": [[1], [7]] } ] }""", "row 2 of b links to id 7 of a, which is not there")]
    [InlineData("""{ "tables": [ { "name": "a", "columns": ["id key"], "rows": [[1]] }, { "name": "b", "columns": ["a_id -> a.key"], "rows": [[1]] } ] }""", "a_id of b links to \"a.key\", and a has no such column")]
    [InlineData("""{ "tables": [ { "name": "a", "columns": ["id"], "rows": [[1]] }, { "columns": ["id"], "rows": [[1]] } ] }""", "each table needs its \"name\"")]
    [InlineData("""{ "name": "a", "columns": ["id"], "rows": [[1]], "query": "SELECT id FROM a", "index": { "column": "id" } }""", "it has \"query\" and \"index\", and a scene shows one thing")]
    [InlineData("""{ "name": "a", "columns": ["id"], "rows": [[1]], "query": "SELECT id FROM a WINDOW w" }""", "\"query\": ")]
    [InlineData("""{ "name": "a", "columns": ["id"], "rows": [[1]], "query": "SELECT id FROM a", "steps": [{ "delete": 1 }] }""", "step 1 changes or marks something, and what happens here is worked out")]
    [InlineData("""{ "name": "a", "columns": ["id"], "rows": [[1]], "query": "SELECT id FROM a", "explain": "clauses", "steps": [{}, {}, {}] }""", "it has 3 steps, and here there are 2 clauses to give one to")]
    [InlineData("""{ "columns": ["id"], "rows": [[1]], "explain": "plan" }""", "\"explain\" goes with a \"query\"")]
    [InlineData("""{ "columns": ["id"], "rows": [[1]], "kinds": ["left"] }""", "a join needs two tables")]
    [InlineData("""{ "tables": [ { "name": "a", "columns": ["id"], "rows": [[1]] }, { "name": "b", "columns": ["a_id"], "rows": [[1]] } ], "kinds": ["left"] }""", "\"join\" says which rows match (\"a.id = b.a_id\")")]
    [InlineData("""{ "columns": ["id"], "rows": [[1],[2],[3]], "index": { "column": "id", "find": 2 } }""", "the index has only one node: with 3 keys in a node it takes 4 rows or more")]
    [InlineData("""{ "columns": ["id"], "rows": [[1],[2],[3],[4]], "index": { "column": "id", "find": "2" } }""", "\"find\" is the text '2', and id holds numbers")]
    [InlineData("""{ "columns": ["id"], "rows": [[1],[2],[3],[4]], "index": { "column": "id" } }""", "\"index\" needs \"find\"")]
    [InlineData("""{ "file": { "path": "C:/not/there.csv" } }""", "the data file was not found: C:/not/there.csv")]
    [InlineData("""{ "costs": { "operations": ["Add"], "of": { "Array": ["1", "n"] } } }""", "\"Array\" has 2 costs for 1 operation")]
    [InlineData("""{ "costs": { "operations": ["Add"], "of": { "Array": ["fast!?"] } } }""", "\"fast!?\" is no cost")]
    [InlineData("""{ "costs": { "operations": ["Add"], "of": { "Array": ["1"] } }, "steps": [{ "mark": "Remove" }] }""", "there is no operation \"Remove\"")]
    [InlineData("""{ "columns": ["name"], "rows": [["Asha"]], "clean": [{ "do": "trim" }] }""", "\"clean\" changes nothing in these rows")]
    [InlineData("""{ "plan": { "step": "Read", "from": [{ "rows": 3 }] } }""", "each step of the \"plan\" needs its name")]
    [InlineData("""{ "columns": ["a","b"], "rows": [[1,2]], "arrive": "one-by-one", "documents": [{ "id": 1 }] }""", "\"documents\" brings its own data")]
    public void What_cannot_be_is_told_in_plain_words(string part, string says) => FamilyCheck.Wrong(Scene(part), says);

    [Fact]
    public void A_table_that_is_too_wide_to_read_is_told()
    {
        string columns = string.Join(", ", Enumerable.Range(1, 14).Select(k => $"\"a_long_column_name_{k}\"")), row = string.Join(", ", Enumerable.Repeat("\"a long text\"", 14));
        FamilyCheck.Wrong(Scene($$"""{ "columns": [{{columns}}], "rows": [[{{row}}]] }"""), "too wide for letters that can be read");
    }
}
