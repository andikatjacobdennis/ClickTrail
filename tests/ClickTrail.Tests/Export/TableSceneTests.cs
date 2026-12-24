using ClickTrail.Core.Video;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>
/// Table scenes: rows as they are added, changed, taken out and sorted; files read, data cleaned, a wide table split, an index
/// looked up, a plan and its costs. What each comes to was worked out by hand first.
/// </summary>
public sealed partial class TableSceneTests
{
    private static string Scene(string part) => $$"""{ "kind": "table", "title": "Tables", "table": {{part}} }""";
    private static TableScene Of(string part) => VideoComposition.FromJson($$"""{ "schema": "clicktrail.video.v1", "scenes": [ {{Scene(part)}} ] }""").Scenes[0].Table!;
    private static string Rows(DataTable t) => string.Join("; ", t.Rows.Select(r => string.Join(" ", r.Select(c => c.Kind == DatumKind.Text && c.Text.Length == 0 ? "''" : c.ToString()))));

    private const string Shop = """
        "columns": ["id: int key", "name", "city", "spent"], "rows": [[1, "Asha", "Pune", 350], [2, "Ravi", "Delhi", 0], [3, "Meera", "", 120], [4, "Kiran", null, null]]
        """;

    // ------------------------------------------------------------------ rows as they change

    [Fact]
    public void What_a_cell_holds_is_kept_apart_and_written_back_the_same()
    {
        var t = Of($$"""{ "name": "customers", {{Shop}}, "steps": [ { "change": 2, "set": { "city": null, "spent": 12.50 } } ] }""");
        Assert.Equal("1 Asha Pune 350; 2 Ravi Delhi 0; 3 Meera '' 120; 4 Kiran NULL NULL", Rows(t.All[0]));
        Assert.Equal(new[] { DatumKind.Text, DatumKind.Missing }, new[] { t.Rows[2][2].Kind, t.Rows[3][2].Kind });
        Assert.Equal("12.50", t.Steps[0].Set!["spent"].ToString());
        Assert.True(t.Steps[0].Set!["city"].IsNull);
        Assert.NotEqual(Datum.Of(""), Datum.Null);
        Assert.NotEqual(Datum.Of(0m), Datum.Null);
        // A column's short form says its type, that it is the key, and what it points at.
        var c = DataColumn.Read("customer_id: int key -> customers.id");
        Assert.Equal(("customer_id", "int", true, "customers.id"), (c.Name, c.Type, c.Key, c.Links));
        Assert.Equal(("Order date", null, false, null), (DataColumn.Read("Order date").Name, DataColumn.Read("Order date").Type, DataColumn.Read("Order date").Key, DataColumn.Read("Order date").Links));
        Assert.Equal(("id", null, true), (DataColumn.Read("id key").Name, DataColumn.Read("id key").Type, DataColumn.Read("id key").Key));
        Assert.Null(new DataColumn { Name = "a: b" }.Written);
    }

    private static string After(TableStory s, int step, int table = 0) => string.Join("; ", s.Steps[step].After[table].Select(l => string.Join(" ", l.Cells.Select(c => c.ToString()))));

    [Fact]
    public void Rows_are_added_changed_taken_out_and_sorted_step_by_step()
    {
        var s = TableStory.Follow(Of($$"""
            { "name": "customers", {{Shop}}, "nulls": "last", "steps": [ { "add": [5, "Tara", "Agra", 80] }, { "change": 2, "set": { "city": "Pune", "name": "Ravi" } }, { "delete": 1 }, { "sort": "spent desc" }, { "sort": "city, name desc" },
              { "mark": ["spent", "#3", "#5.city"] }, { "mark": "missing" }, { "mark": ["empty", "zero"] } ] }
            """));
        Assert.Empty(s.Problems);
        Assert.Equal("1 Asha Pune 350; 2 Ravi Delhi 0; 3 Meera  120; 4 Kiran NULL NULL; 5 Tara Agra 80", After(s, 0));
        Assert.Equal(new[] { 4 }, s.Steps[0].Added);
        // The name was Ravi already: only the city changes.
        Assert.Equal("(1, 2, Delhi, Pune)", Assert.Single(s.Steps[1].Changed).ToString());
        Assert.Equal("2 Ravi Pune 0; 3 Meera  120; 4 Kiran NULL NULL; 5 Tara Agra 80", After(s, 2));
        Assert.Equal(new[] { 0 }, s.Steps[2].Deleted);
        Assert.Equal("3 Meera  120; 5 Tara Agra 80; 2 Ravi Pune 0; 4 Kiran NULL NULL", After(s, 3));
        Assert.Equal((3, true), s.Steps[3].Sorted);
        Assert.Equal("3 Meera  120; 5 Tara Agra 80; 2 Ravi Pune 0; 4 Kiran NULL NULL", After(s, 4));
        Assert.Equal(new (int?, int?)[] { (null, 3), (2, null), (4, 2) }, s.Steps[5].Marks);
        Assert.Equal(new (int?, int?)[] { (3, 2), (3, 3) }, s.Steps[6].Marks);
        Assert.Equal(new (int?, int?)[] { (2, 2), (1, 3) }, s.Steps[7].Marks);
        // A row that is taken out stands there until it leaves.
        Assert.Equal(5, s.Most(0));
    }

    [Fact]
    public void Statements_change_the_tables_they_name()
    {
        var s = TableStory.Follow(Of($$"""
            { "tables": [ { "name": "customers", {{Shop}} }, { "name": "log", "columns": ["what"], "rows": [["start"]] } ],
              "steps": [ { "run": "UPDATE customers SET spent = spent + 50 WHERE spent < 200" }, { "run": "DELETE FROM customers WHERE city = 'Pune' OR city = 'Delhi'" }, { "run": "INSERT INTO log VALUES ('done')" }, { "delete": 1, "table": "log" } ] }
            """));
        Assert.Empty(s.Problems);
        Assert.Equal("1 Asha Pune 350; 2 Ravi Delhi 50; 3 Meera  170; 4 Kiran NULL NULL", After(s, 0));
        Assert.Equal(new[] { "2 rows changed", "2 rows deleted", "1 row added", null }, s.Steps.Select(x => x.Answer));
        Assert.Equal("3 Meera  170; 4 Kiran NULL NULL", After(s, 3));
        Assert.Equal("done", After(s, 3, 1));
        Assert.Equal((0, 0, 1, 1), (s.Steps[0].Table, s.Steps[1].Table, s.Steps[2].Table, s.Steps[3].Table));
    }

    [Theory]
    [InlineData("""{ "delete": 9 }""", "no row of customers has the key 9")]
    [InlineData("""{ "add": [5, "Tara"] }""", "\"add\" has 2 values, and customers has 4 columns")]
    [InlineData("""{ "add": [3, "Tara", "Agra", 1] }""", "customers has a row with id 3 already, and a key is there once")]
    [InlineData("""{ "add": [null, "Tara", "Agra", 1] }""", "a new row of customers needs its key, id")]
    [InlineData("""{ "change": 2, "set": { "town": "Agra" } }""", "customers has no column \"town\"")]
    [InlineData("""{ "change": 2, "set": { "id": 3 } }""", "customers has a row with id 3 already")]
    [InlineData("""{ "sort": "city" }""", "city has something missing, and databases differ in where a sort puts it")]
    [InlineData("""{ "run": "UPDATE customers SET id = 1" }""", "customers has a row with id 1 already")]
    [InlineData("""{ "run": "DELETE FROM shops" }""", "there is no table \"shops\"")]
    [InlineData("""{ "mark": "#8" }""", "\"mark\": no row of customers has the key 8")]
    [InlineData("""{ "mark": "price" }""", "customers has no column \"price\"")]
    public void A_step_that_cannot_be_is_told(string step, string says) =>
        Assert.Contains(says, Assert.Single(TableStory.Follow(Of($$"""{ "name": "customers", {{Shop}}, "steps": [ {{step}} ] }""")).Problems));

    // ------------------------------------------------------------------ data files

    private static DataRead Read(string text, string more = "")
    {
        var (read, problem) = DataRead.Of(new DataFile { Text = text.Replace("\r", "").Split('\n').ToList(), Name = more.Length > 0 ? more : null });
        Assert.True(read is not null, problem);
        return read!;
    }

    [Fact]
    public void Values_between_commas_become_a_table_with_the_kind_of_each_column()
    {
        var read = Read("""
            id,name,city,joined,active,phone,balance
            1,"Rao, Asha",Pune,2026-01-05,true,0091,12.50
            2,"Ravi ""RK"" Kumar",,2026-02-10,false,0448,7
            3,Meera,"",2026-03-01,true,0771,
            """, "people.csv");
        Assert.Equal("1 Rao, Asha Pune 2026-01-05 true 0091 12.50; 2 Ravi \"RK\" Kumar NULL 2026-02-10 false 0448 7; 3 Meera '' 2026-03-01 true 0771 NULL", Rows(read.Table));
        Assert.Equal(new[] { DataKind.Whole, DataKind.Text, DataKind.Text, DataKind.Date, DataKind.Truth, DataKind.Text, DataKind.Number }, read.Kinds);
        Assert.Equal("people", read.Table.Name);
        // The texts in quotes that hold a comma or a quote, where they stand.
        Assert.Equal(new[] { (1, 2, 13), (2, 2, 21) }, read.Quoted);
        Assert.Equal(new[] { (1, 1), (2, 2), (3, 3) }, read.Lines);
        // A line break inside quotes belongs to the value.
        Assert.Equal("1 two\nlines; 2 one", Rows(Read("id,note\n1,\"two\nlines\"\n2,one").Table));
        Assert.Equal(new[] { (1, 2), (3, 3) }, Read("id,note\n1,\"two\nlines\"\n2,one").Lines);
    }

    [Theory]
    [InlineData("1|2|30", DataKind.Whole)]
    [InlineData("-1|0", DataKind.Whole)]
    [InlineData("1|2.5", DataKind.Number)]
    [InlineData("01|2", DataKind.Text)]
    [InlineData("+91 98|12", DataKind.Text)]
    [InlineData("1,200|5", DataKind.Text)]
    [InlineData("2026-12-23|2026-02-28", DataKind.Date)]
    [InlineData("2026-02-30|2026-02-28", DataKind.Text)]
    [InlineData("05/01/2026", DataKind.Text)]
    [InlineData("2026-12-23T10:30:00Z|2026-12-23 10:30", DataKind.DateTime)]
    [InlineData("true|FALSE", DataKind.Truth)]
    [InlineData("yes|no", DataKind.Text)]
    [InlineData("", DataKind.Empty)]
    public void The_kind_of_a_column_is_the_narrowest_that_fits_all_its_values(string values, object kind) =>
        Assert.Equal((DataKind)kind, DataRead.Kind(values.Split('|', StringSplitOptions.RemoveEmptyEntries)));

    [Fact]
    public void A_list_of_objects_becomes_a_table()
    {
        var read = Read("""
            [
              { "id": 1, "name": "Asha", "born": "2001-05-30", "tags": ["new"] },
              { "id": 2, "name": "Ravi", "score": 7.5,
                "home": { "city": "Pune" } },
              { "id": 3, "name": null, "score": 9 }
            ]
            """);
        Assert.Equal(new[] { "id", "name", "born", "tags", "score", "home" }, read.Table.Columns.Select(c => c.Name));
        Assert.Equal("1 Asha 2001-05-30 […] NULL NULL; 2 Ravi NULL NULL 7.5 {…}; 3 NULL NULL NULL 9 NULL", Rows(read.Table));
        Assert.Equal(new[] { DataKind.Whole, DataKind.Text, DataKind.Date, DataKind.List, DataKind.Number, DataKind.Object }, read.Kinds);
        Assert.Equal(new[] { (1, 1), (2, 3), (4, 4) }, read.Lines);
        Assert.Equal(new[] { (0, 0), (1, 1) }, Read("{ \"a\": 1 }\n{ \"a\": \"x\" }", "log.jsonl").Lines);
        Assert.Equal(DataKind.Mixed, Read("{ \"a\": 1 }\n{ \"a\": \"x\" }").Kinds[0]);
    }

    [Theory]
    [InlineData("id,name\n1,Rao, Asha", "line 2 has 3 values, and there are 2 columns: a value with a \",\" in it goes in quotes")]
    [InlineData("id,name\n1", "line 2 has 1 value, and there are 2 columns")]
    [InlineData("id,name\n1,\"Asha", "a text in quotes does not end")]
    [InlineData("id,name\n1,\"Asha\"x", "after a text in quotes comes a \",\"")]
    [InlineData("id,name\n1,5\" pipe", "has a quote in the middle")]
    [InlineData("id,name", "rows under it")]
    [InlineData("id,,x\n1,2,3", "column 2 has no name in line 1")]
    [InlineData("id,ID\n1,2", "two columns are called")]
    [InlineData("[ { \"id\": 1 }, 5 ]", "every item of the list has to be an object")]
    [InlineData("[\n{ \"id\": 1 },\n{ \"id\" 2 } ]", "line 3 is not JSON")]
    [InlineData("[]", "it needs a list of objects")]
    public void A_file_that_does_not_fit_is_told_with_its_line(string text, string says) => Assert.Contains(says, DataRead.Of(new DataFile { Text = text.Split('\n').ToList() }).Problem);

    // ------------------------------------------------------------------ cleaning

    [Fact]
    public void Each_step_of_cleaning_says_which_cells_it_changed()
    {
        var v = Of("""
            { "columns": ["id", "name", "city", "paid", "day"], "rows": [[1, " Asha ", "pune", "₹1,200", "05/01/2026"], [2, "Ravi", null, "950", "10/02/2026"], [2, "Ravi", null, "950", "10/02/2026"], [3, "meera", "Bombay", "1,20,000.50", "01/03/2026"]],
              "clean": [ { "do": "trim" }, { "do": "case", "columns": ["name", "city"], "to": "title" }, { "do": "replace", "columns": "city", "set": { "Bombay": "Mumbai" } }, { "do": "doubles" },
                { "do": "fill", "columns": "city", "with": "unknown" }, { "do": "number", "columns": "paid" }, { "do": "date", "columns": "day", "from": "dd/MM/yyyy" } ] }
            """);
        var (done, problems) = CleanDone.Follow(v.All[0], v.Clean!);
        Assert.Empty(problems);
        Assert.Equal(new[] { "1 cell changed", "2 cells changed", "1 cell changed", "1 row gone", "1 cell changed", "3 cells changed", "3 cells changed" }, done.Select(d => d.Count));
        Assert.Equal(new[] { (0, 2), (3, 1) }, done[1].Changed);
        Assert.Equal(new[] { 2 }, done[3].Gone);
        Assert.Equal("1 Asha Pune 1200 2026-01-05; 2 Ravi unknown 950 2026-02-10; 3 Meera Mumbai 120000.50 2026-03-01", Rows(done[^1].After));
        Assert.True(done[^1].After.Numbers(3));
        // Rows in which something is missing go only when that is asked for.
        Assert.Equal(new[] { 1, 2 }, CleanDone.Follow(v.All[0], new[] { new CleanStep { Do = CleanKind.Drop } }).Done[0].Gone);
        string Wrong(string step) => Assert.Single(CleanDone.Follow(v.All[0], Of($$"""{ "clean": [ {{step}} ] }""").Clean!).Problems);
        Assert.Contains("name of row 1: \" Asha \" is no number", Wrong("""{ "do": "number", "columns": "name" }""").Replace("step 1 of \"clean\": ", ""));
        Assert.Contains("is no date written as \"yyyy/MM/dd\"", Wrong("""{ "do": "date", "columns": ["paid"], "from": "yyyy/MM/dd" }"""));
        Assert.Contains("there is no column \"town\"", Wrong("""{ "do": "trim", "columns": "town" }"""));
    }

    // ------------------------------------------------------------------ splitting a wide table

    private const string Lines = """
        "name": "order_lines", "columns": ["order_id key", "product_id key", "customer_id", "customer", "city", "product", "price", "quantity"],
        "rows": [[1, 10, 7, "Asha", "Pune", "Pen", 20, 2], [1, 11, 7, "Asha", "Pune", "Book", 150, 1], [2, 10, 8, "Ravi", "Delhi", "Pen", 20, 5], [3, 11, 7, "Asha", "Pune", "Book", 150, 2]]
        """;

    [Fact]
    public void A_wide_table_is_split_from_what_decides_what()
    {
        var v = Of($$"""{ {{Lines}}, "split": { "depends": ["order_id -> customer_id", "customer_id -> customer, city", "product_id -> product, price"], "names": { "order_id": "orders", "product_id": "products", "customer_id": "customers" } } }""");
        var (story, problem) = SplitStory.Of(v.All[0], v.Split!);
        Assert.True(story is not null, problem);
        string Piece(SplitPiece p) => $"{p.Name}({string.Join(",", p.Columns)}) key {string.Join(",", p.Key)} rows {string.Join(",", p.Rows)}";
        // First what a part of the key decides: the order its customer (with all that the customer decides), the product its name and price.
        Assert.Equal("order_lines(0,1,5,6,7) key 0,1 rows 0,1,2,3|orders(0,2,3,4) key 0 rows 0,2,3", string.Join("|", story!.Steps[0].After.Select(Piece)));
        Assert.Equal(new[] { (1, 2), (1, 3), (1, 4) }, story.Steps[0].Repeats);
        Assert.Equal((0, true, 4), (story.Steps[1].Of, story.Steps[1].Partial, story.Steps[1].Repeats.Count));
        // Then what is decided by a column that is no key: the customer's name and city.
        Assert.Equal((1, false), (story.Steps[2].Of, story.Steps[2].Partial));
        Assert.Equal(new[] { (3, 3), (3, 4) }, story.Steps[2].Repeats);
        Assert.Equal("order_lines(0,1,7) key 0,1 rows 0,1,2,3|orders(0,2) key 0 rows 0,2,3|products(1,5,6) key 1 rows 0,1|customers(2,3,4) key 2 rows 0,2", string.Join("|", story.Steps[2].After.Select(Piece)));
        Assert.Equal(3, story.Steps.Count);
    }

    [Theory]
    [InlineData("\"customer -> price\"", "does not hold: rows 1 and 2 have the same customer, and price is 20 in one and 150 in the other")]
    [InlineData("\"customer_id > customer\"", "is written as")]
    [InlineData("\"client -> city\"", "there is no column \"client\"")]
    [InlineData("\"order_id, product_id -> quantity\"", "nothing has to be split")]
    [InlineData("", "needs \"depends\"")]
    public void What_does_not_hold_in_the_rows_is_no_reason_to_split(string depends, string says)
    {
        var v = Of($$"""{ {{Lines}}, "split": { "depends": [ {{depends}} ] } }""");
        Assert.Contains(says, SplitStory.Of(v.All[0], v.Split!).Problem);
    }

    // ------------------------------------------------------------------ an index

    private static string Tree(IndexTree t) => string.Join(" / ", t.Levels.Select(l => string.Join(" ", l.Select(n => "[" + string.Join(",", n.Keys) + "]"))));

    [Fact]
    public void An_index_is_built_and_walked()
    {
        var three = IndexTree.Build(new[] { 8, 3, 1, 6, 2, 7, 5, 4 }.Select((k, r) => (Datum.Of((decimal)k), r)), 3);
        Assert.Equal("[4,7] / [1,2,3] [4,5,6] [7,8]", Tree(three));
        var two = IndexTree.Build(Enumerable.Range(1, 8).Select(k => (Datum.Of((decimal)k), k - 1)), 2);
        Assert.Equal("[5] / [3] [7] / [1,2] [3,4] [5,6] [7,8]", Tree(two));
        string Way(IndexTree t, int k) => string.Join(" ", t.Walk(Datum.Of((decimal)k)).Select(w => $"[{string.Join(",", w.Node.Keys)}]{(w.Take < 0 ? "" : ":" + w.Take)}"));
        Assert.Equal("[4,7]:1 [4,5,6]", Way(three, 5));
        Assert.Equal("[4,7]:1 [4,5,6]", Way(three, 4));
        Assert.Equal("[5]:1 [7]:0 [5,6]", Way(two, 6));
        // The row a key points at is where it stood in the table.
        var look = three.Look(Datum.Of(6m), Datum.Of(6m));
        Assert.Equal(3, look.Found.Select(f => f.Leaf.Rows[f.Key]).Single());
        // From 3 to 7: three leaves are read, five rows found.
        Assert.Equal((3, 5), (three.Look(Datum.Of(3m), Datum.Of(7m)).Leaves.Count, three.Look(Datum.Of(3m), Datum.Of(7m)).Found.Count));
        Assert.Empty(three.Look(Datum.Of(9m), Datum.Of(9m)).Found);
        // The same value several times: every one of them is found, wherever it begins.
        var cities = IndexTree.Build(new[] { "Pune", "Delhi", "Pune", "Agra", "Delhi", "Pune" }.Select((c, r) => (Datum.Of(c), r)), 2);
        Assert.Equal("[Delhi,Pune] / [Agra,Delhi] [Delhi,Pune] [Pune,Pune]", Tree(cities));
        Assert.Equal(new[] { 1, 4 }, cities.Look(Datum.Of("Delhi"), Datum.Of("Delhi")).Found.Select(f => f.Leaf.Rows[f.Key]));
        Assert.Equal(new[] { 0, 2, 5 }, cities.Look(Datum.Of("Pune"), Datum.Of("Pune")).Found.Select(f => f.Leaf.Rows[f.Key]));
        Assert.Equal(new[] { 2, 3, 3, 1 }, new[] { IndexTree.Height(8, 3), IndexTree.Height(8, 2), IndexTree.Height(1_000_000, 200), IndexTree.Height(3, 3) });
    }

    // ------------------------------------------------------------------ a plan

    private static string Plan(PlanNode p) => string.Join("; ", p.All.Select(n => $"{n.Step} {n.Rows:0}/{n.Cost:0}"));

    [Fact]
    public void A_plan_counts_the_rows_each_step_handles()
    {
        const string query = "SELECT name, SUM(total) FROM customers JOIN orders ON customers.id = orders.customer_id WHERE city = 'Pune' GROUP BY name ORDER BY name";
        PlanNode Of(string q, params string[] indexes) => PlanNode.Of(SqlReader.Query(q), QueryTests.Shop, SqlHabits.None, indexes);
        // 2 of 4 customers live in Pune; with the 5 orders that makes 7 rows for the hash table; 2 of them match, both Asha's.
        Assert.Equal("Read all of customers 2/4; Read all of orders 5/5; Join with a hash table 2/7; Group 1/2; Sort 1/1", Plan(Of(query)));
        // With an index: for each of the 2 customers 2 levels, and the 2 orders found.
        Assert.Equal("Read all of customers 2/4; Look up in the index of orders 2/6; Join 2/2; Group 1/2; Sort 1/1", Plan(Of(query, "orders.customer_id")));
        Assert.Equal("Look up in the index of orders 1/3", Plan(Of("SELECT * FROM orders WHERE id = 3", "orders.id")));
        // Five rows sorted: 5 × log2 5 = 11.6 comparisons.
        Assert.Equal("Read all of orders 5/5; Sort 5/12; Keep the first 2 rows 2/2", Plan(Of("SELECT id FROM orders ORDER BY total DESC LIMIT 2")));
        // A condition on the table a left join may leave empty has to wait for the join.
        Assert.Equal("Read all of customers 4/4; Read all of orders 5/5; Left join with a hash table 5/9; Filter 2/5", Plan(Of("SELECT name FROM customers LEFT JOIN orders ON customers.id = orders.customer_id WHERE orders.id IS NULL")));
        // Without a value that has to be the same, every row is compared with every row: 1 is under 2, and all four are under 9.
        Assert.Equal("Read all of customers 4/4; Read all of orders 5/5; Join, row by row 5/20", Plan(Of("SELECT name FROM customers JOIN orders ON customers.id < orders.customer_id")));
    }

    // ------------------------------------------------------------------ documents

    [Fact]
    public void Documents_become_tables_a_list_in_them_one_of_its_own()
    {
        var root = Of("""
            { "documents": [ { "id": 1, "customer": { "name": "Asha", "city": "Pune" }, "total": 270, "items": [ { "product": "Pen", "quantity": 2 }, { "product": "Book", "quantity": 1 } ], "tags": ["gift"] },
              { "id": 2, "customer": { "name": "Ravi" }, "total": 100, "items": [] } ] }
            """).Documents!;
        var (made, problem) = DocumentTables.Of(root, "orders");
        Assert.True(made is not null, problem);
        Assert.Equal(new[] { "orders: id, customer.name, customer.city, total", "items: order_id, product, quantity", "tags: order_id, tag" }, made!.Tables.Select(t => $"{t.Name}: {string.Join(", ", t.Columns.Select(c => c.Name))}"));
        Assert.Equal(new[] { "1 Asha Pune 270; 2 Ravi NULL 100", "1 Pen 2; 1 Book 1", "1 gift" }, made.Tables.Select(Rows));
        Assert.Equal(new[] { 0, 0 }, made.DocumentOf[1]);
        var (pairs, _) = DocumentTables.Of(Of("""{ "documents": { "cart:7": { "items": 3, "total": 270 }, "visits": 12 } }""").Documents!, null);
        Assert.Equal("cart:7 3 270 NULL; visits NULL NULL 12", Rows(Assert.Single(pairs!.Tables)));
        Assert.True(pairs.ByKey);
        Assert.Contains("two documents have the id 1", DocumentTables.Of(Of("""{ "documents": [ { "id": 1 }, { "id": 1 } ] }""").Documents!, null).Problem);
    }

    // ------------------------------------------------------------------ costs

    [Theory]
    [InlineData("1", "O(1)", 0, "1")]
    [InlineData("O(log n)", @"O(\log n)", 1, "10")]
    [InlineData("n", "O(n)", 3, "1,000")]
    [InlineData("n log n", @"O(n \log n)", 4, "9,966")]
    [InlineData("n*log(n)", @"O(n \log n)", 4, "9,966")]
    [InlineData("n²", "O(n^2)", 5, "1,000,000")]
    [InlineData("2^n", "O(2^n)", 6, "10^{301}")]
    [InlineData("k + n", "O(k + n)", -1, null)]
    public void A_cost_is_read_and_counted_for_a_thousand_things(string text, string tex, int rank, string? steps)
    {
        var g = Growth.Read(text)!;
        Assert.Equal((tex, rank, steps), (g.Tex, g.Rank, g.Steps(1000, NumberStyle.Plain)?.Text));
        Assert.Null(Growth.Read("what?"));
    }
}
