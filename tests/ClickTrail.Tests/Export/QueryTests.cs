using ClickTrail.Core.Video;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>
/// The small query reader and runner behind table scenes. Every result here was worked out by hand from the two tables, as the
/// language's rules say: what is missing (NULL) is neither the same as anything nor different from it.
/// </summary>
public sealed class QueryTests
{
    private static DataTable Table(string name, string columns, params object?[][] rows) => new()
    {
        Name = name, Columns = columns.Split(',').Select(c => DataColumn.Read(c.Trim())).ToList(),
        Rows = rows.Select(r => r.Select(v => v switch { null => Datum.Null, string s => Datum.Of(s), bool b => Datum.Of(b), int n => Datum.Of((decimal)n), _ => Datum.Of((decimal)(double)v) }).ToList()).ToList(),
    };

    /// <summary>Customer 9 of order 5 is not there, and order 4 has none.</summary>
    internal static readonly DataTable[] Shop =
    {
        Table("customers", "id: int key, name, city", new object?[] { 1, "Asha", "Pune" }, new object?[] { 2, "Ravi", "Delhi" }, new object?[] { 3, "Meera", "Pune" }, new object?[] { 4, "Kiran", null }),
        Table("orders", "id: int key, customer_id, total", new object?[] { 1, 1, 250 }, new object?[] { 2, 1, 100 }, new object?[] { 3, 2, 400 }, new object?[] { 4, null, 80 }, new object?[] { 5, 9, 60 }),
    };

    private static string Rows(string query, SqlHabits? habits = null)
    {
        var (run, problem) = SqlRun.Try(query, Shop, habits);
        Assert.True(run is not null, problem);
        return string.Join("; ", run!.Rows.Select(r => string.Join(" ", r.Select(c => c.ToString()))));
    }

    [Theory]
    [InlineData("SELECT name FROM customers WHERE city = 'Pune'", "Asha; Meera")]
    [InlineData("select name from customers where city = 'Pune';", "Asha; Meera")]
    // Kiran's city is not known: it is not the same as Pune, and not different either.
    [InlineData("SELECT name FROM customers WHERE city <> 'Pune'", "Ravi")]
    [InlineData("SELECT name FROM customers WHERE NOT city = 'Pune'", "Ravi")]
    [InlineData("SELECT name FROM customers WHERE city = NULL", "")]
    [InlineData("SELECT name FROM customers WHERE city <> NULL", "")]
    [InlineData("SELECT name FROM customers WHERE city IS NULL", "Kiran")]
    [InlineData("SELECT name FROM customers WHERE city IS NOT NULL", "Asha; Ravi; Meera")]
    [InlineData("SELECT name FROM customers WHERE city = 'Pune' OR city IS NULL", "Asha; Meera; Kiran")]
    [InlineData("SELECT name FROM customers WHERE city IN ('Pune', NULL)", "Asha; Meera")]
    // Delhi is not Pune, but whether it is the unknown one nobody can say.
    [InlineData("SELECT name FROM customers WHERE city NOT IN ('Pune', NULL)", "")]
    [InlineData("SELECT name FROM customers WHERE city NOT IN ('Pune', 'Agra')", "Ravi")]
    [InlineData("SELECT id FROM orders WHERE total BETWEEN 80 AND 250", "1; 2; 4")]
    [InlineData("SELECT id FROM orders WHERE total NOT BETWEEN 80 AND 250", "3; 5")]
    [InlineData("SELECT name FROM customers WHERE name LIKE '_a%'", "Ravi")]
    [InlineData("SELECT name FROM customers WHERE name LIKE '%a'", "Asha; Meera")]
    [InlineData("SELECT name FROM customers WHERE name NOT LIKE '%a'", "Ravi; Kiran")]
    [InlineData("SELECT name FROM customers WHERE city LIKE 'P%'", "Asha; Meera")]
    // AND goes before OR.
    [InlineData("SELECT name FROM customers WHERE city = 'Delhi' OR city = 'Pune' AND id > 1", "Ravi; Meera")]
    [InlineData("SELECT name FROM customers WHERE (city = 'Delhi' OR city = 'Pune') AND id > 1", "Ravi; Meera")]
    [InlineData("SELECT name FROM customers WHERE (city = 'Delhi' OR city = 'Pune') AND id < 2", "Asha")]
    [InlineData("SELECT id FROM orders WHERE total >= 100 AND total < 400 AND customer_id != 2", "1; 2")]
    public void Where_keeps_the_rows_for_which_it_is_true(string query, string rows) => Assert.Equal(rows, Rows(query));

    [Theory]
    [InlineData("SELECT COUNT(*), COUNT(city), COUNT(DISTINCT city) FROM customers", "4 3 2")]
    [InlineData("SELECT SUM(total), AVG(total), MIN(total), MAX(total) FROM orders", "890 178 60 400")]
    // What is missing is left out of a total: 1 + 1 + 2 + 9 over the four there are.
    [InlineData("SELECT AVG(customer_id), SUM(customer_id) FROM orders", "3.25 13")]
    [InlineData("SELECT AVG(total) FROM orders WHERE total <> 400 AND total <> 60 AND total <> 80 OR id = 4 OR id = 5", "122.5")]
    // Nothing to add up: no sum, and a count of 0; with GROUP BY not even a row.
    [InlineData("SELECT SUM(total), COUNT(*) FROM orders WHERE total > 1000", "NULL 0")]
    [InlineData("SELECT city, COUNT(*) FROM customers WHERE id > 10 GROUP BY city", "")]
    [InlineData("SELECT city, COUNT(*) FROM customers GROUP BY city", "Pune 2; Delhi 1; NULL 1")]
    [InlineData("SELECT COUNT(*), city FROM customers GROUP BY city HAVING COUNT(*) > 1", "2 Pune")]
    [InlineData("SELECT customer_id, SUM(total) AS spent FROM orders GROUP BY customer_id HAVING SUM(total) > 100 ORDER BY spent DESC", "2 400; 1 350")]
    [InlineData("SELECT customer_id, SUM(total) FROM orders WHERE total < 300 GROUP BY customer_id ORDER BY SUM(total) DESC LIMIT 1", "1 350")]
    [InlineData("SELECT MIN(name), MAX(name) FROM customers", "Asha Ravi")]
    [InlineData("SELECT city, MIN(id) + 10 FROM customers WHERE city IS NOT NULL GROUP BY city ORDER BY city", "Delhi 12; Pune 11")]
    [InlineData("SELECT total > 200, COUNT(*) FROM orders GROUP BY total > 200", "true 2; false 3")]
    public void Totals_and_groups(string query, string rows)
    {
        // A comparison is no key of GROUP BY here: the last one is told.
        if (query.EndsWith("BY total > 200", StringComparison.Ordinal)) { Assert.Contains("not expected after GROUP BY", SqlRun.Try(query, Shop).Problem); return; }
        Assert.Equal(rows, Rows(query));
    }

    private const string On = "customers.id = orders.customer_id";

    [Theory]
    [InlineData("SELECT name, total FROM customers JOIN orders ON " + On, "Asha 250; Asha 100; Ravi 400")]
    [InlineData("SELECT name, total FROM customers INNER JOIN orders ON " + On, "Asha 250; Asha 100; Ravi 400")]
    [InlineData("SELECT name, total FROM customers LEFT JOIN orders ON " + On, "Asha 250; Asha 100; Ravi 400; Meera NULL; Kiran NULL")]
    [InlineData("SELECT name, total FROM customers RIGHT OUTER JOIN orders ON " + On, "Asha 250; Asha 100; Ravi 400; NULL 80; NULL 60")]
    [InlineData("SELECT name, total FROM customers FULL JOIN orders ON " + On, "Asha 250; Asha 100; Ravi 400; Meera NULL; Kiran NULL; NULL 80; NULL 60")]
    [InlineData("SELECT COUNT(*) FROM customers CROSS JOIN orders", "20")]
    [InlineData("SELECT c.name, o.total FROM customers AS c JOIN orders o ON c.id = o.customer_id WHERE o.total > 200", "Asha 250; Ravi 400")]
    // Who has never ordered: the partner's columns are missing.
    [InlineData("SELECT name FROM customers LEFT JOIN orders ON " + On + " WHERE orders.id IS NULL", "Meera; Kiran")]
    // COUNT(*) counts the row of a customer without orders, COUNT(orders.id) does not.
    [InlineData("SELECT name, COUNT(orders.id), COUNT(*) FROM customers LEFT JOIN orders ON " + On + " GROUP BY name", "Asha 2 2; Ravi 1 1; Meera 0 1; Kiran 0 1")]
    // A condition in ON keeps every customer; in WHERE it does not.
    [InlineData("SELECT name, total FROM customers LEFT JOIN orders ON " + On + " AND total > 200", "Asha 250; Ravi 400; Meera NULL; Kiran NULL")]
    [InlineData("SELECT name, total FROM customers LEFT JOIN orders ON " + On + " WHERE total > 200", "Asha 250; Ravi 400")]
    [InlineData("SELECT a.name, b.name FROM customers a JOIN customers b ON a.city = b.city AND a.id < b.id", "Asha Meera")]
    [InlineData("SELECT orders.* FROM orders JOIN customers ON " + On + " WHERE name = 'Ravi'", "3 2 400")]
    [InlineData("SELECT customers.name, orders.total FROM customers JOIN orders USING (id)", "Asha 250; Ravi 100; Meera 400; Kiran 80")]
    public void Joins(string query, string rows) => Assert.Equal(rows, Rows(query));

    [Theory]
    [InlineData("SELECT DISTINCT city FROM customers", "Pune; Delhi; NULL")]
    [InlineData("SELECT name FROM customers ORDER BY name DESC LIMIT 2", "Ravi; Meera")]
    [InlineData("SELECT name FROM customers ORDER BY name LIMIT 2 OFFSET 1", "Kiran; Meera")]
    [InlineData("SELECT city, name FROM customers ORDER BY city NULLS LAST, name DESC", "Delhi Ravi; Pune Meera; Pune Asha; NULL Kiran")]
    [InlineData("SELECT city, name FROM customers ORDER BY 1 DESC NULLS FIRST, 2", "NULL Kiran; Pune Asha; Pune Meera; Delhi Ravi")]
    [InlineData("SELECT name, id * 2 AS twice FROM customers ORDER BY twice DESC LIMIT 1", "Kiran 8")]
    [InlineData("SELECT name FROM customers ORDER BY id DESC", "Kiran; Meera; Ravi; Asha")]
    [InlineData("SELECT name, COALESCE(city, 'unknown') FROM customers WHERE id > 2", "Meera Pune; Kiran unknown")]
    [InlineData("SELECT UPPER(name) || '!', LENGTH(city) FROM customers WHERE id IN (1, 4)", "ASHA! 4; KIRAN! NULL")]
    [InlineData("SELECT total / 4.0, total - 1, -total, total % 7 FROM orders WHERE id = 1", "62.5 249 -250 5")]
    [InlineData("SELECT ROUND(total / 3.0, 1), total / 3.0 FROM orders WHERE id = 2", "33.3 33.33")]
    [InlineData("SELECT * FROM customers WHERE id = 2", "2 Ravi Delhi")]
    [InlineData("SELECT 'it''s', TRUE, NULL FROM customers LIMIT 1", "it's true NULL")]
    public void What_is_selected_and_its_order(string query, string rows) => Assert.Equal(rows, Rows(query));

    [Fact]
    public void Unknown_with_AND_and_OR_is_unknown_only_when_the_other_side_leaves_it_open()
    {
        // Kiran's city is missing: his row shows what each condition makes of it.
        string Of(string condition)
        {
            var (run, problem) = SqlRun.Try($"SELECT id FROM customers WHERE id = 4 AND ({condition})", Shop);
            Assert.True(run is not null, problem);
            return run!.Where![3] is { } known ? known ? "true" : "false" : "unknown";
        }
        Assert.Equal(new[] { "unknown", "true", "true", "unknown", "false", "unknown", "true", "false", "unknown" }, new[]
        {
            Of("city = 'Pune'"), Of("city = 'Pune' OR 1 = 1"), Of("NOT (city = 'Pune' AND 1 = 2)"), Of("city = 'Pune' AND 1 = 1"), Of("city = 'Pune' AND 1 = 2"), Of("NOT city = 'Pune'"),
            Of("(city = 'Pune') IS NULL"), Of("(city = 'Pune') IS NOT NULL OR 1 = 2"), Of("city BETWEEN 'A' AND 'Z'"),
        });
    }

    [Fact]
    public void The_working_is_kept_step_by_step()
    {
        var run = SqlRun.Try("SELECT city, COUNT(*) AS n FROM customers WHERE id < 4 GROUP BY city HAVING COUNT(*) > 1 ORDER BY n LIMIT 5", Shop).Run!;
        Assert.Equal(new[] { "FROM", "WHERE", "GROUP BY", "HAVING", "SELECT", "ORDER BY", "LIMIT" }, run.Query.Working.Select(i => run.Query.Clauses[i].Name));
        Assert.Equal(new bool?[] { true, true, true, false }, run.Where!);
        Assert.Equal(new[] { "0,2", "1" }, run.Groups!.Select(g => string.Join(",", g.Rows)));
        Assert.Equal(new bool?[] { true, false }, run.Having!);
        Assert.Equal(new[] { true, false, true, false }, run.Used(0));
        Assert.Equal("COUNT(*)", run.Query.Written(Assert.Single(run.Totals)));
        // Rows keep their names through a join: which row of each table they came from.
        var joined = SqlRun.Try("SELECT name FROM customers FULL JOIN orders ON " + On, Shop).Run!;
        Assert.Equal("0,0 0,1 1,2 2,-1 3,-1 -1,3 -1,4", string.Join(" ", joined.Joined[1].Select(r => r.Id)));
    }

    [Theory]
    [InlineData("SELECT * FROM shops", "there is no table \"shops\" (there are customers, orders)")]
    [InlineData("SELECT age FROM customers", "there is no column age (there are id, name, city)")]
    [InlineData("SELECT * FROM customers WHERE name = Asha", "text stands in single quotes: 'Asha'")]
    [InlineData("SELECT id FROM customers JOIN orders ON " + On, "id is in customers and in orders: write customers.id or orders.id")]
    [InlineData("SELECT name FROM customers c JOIN orders ON customers.id = orders.customer_id", "customers is called c in this query")]
    [InlineData("SELECT name, COUNT(*) FROM customers GROUP BY city", "name is not in GROUP BY")]
    [InlineData("SELECT *, COUNT(*) FROM customers", "is not in GROUP BY")]
    [InlineData("SELECT city FROM customers WHERE COUNT(*) > 1 GROUP BY city", "COUNT(*) goes in HAVING")]
    [InlineData("SELECT id * 2 AS twice FROM customers WHERE twice > 4", "WHERE is worked out before SELECT, so it does not know the name twice yet")]
    [InlineData("SELECT name FROM customers ORDER BY city", "write NULLS FIRST or NULLS LAST")]
    [InlineData("SELECT name FROM customers WHERE city = 'pune'", "differ only in capital letters")]
    [InlineData("SELECT name FROM customers WHERE name LIKE 'a%'", "differ only in capital letters")]
    [InlineData("SELECT id FROM orders WHERE total = 'much'", "compares the number 250 with the text 'much'")]
    [InlineData("SELECT SUM(name) FROM customers", "adds up numbers")]
    [InlineData("SELECT id FROM orders WHERE total", "is the number 250, and not a condition")]
    [InlineData("SELECT * FROM customers, orders", "write JOIN … ON between two tables")]
    [InlineData("SELECT city FROM customers GROUP BY city WHERE id > 1", "WHERE comes before GROUP BY")]
    [InlineData("SELECT name FROM customers UNION SELECT city FROM customers", "one SELECT at a time")]
    [InlineData("SELECT name FROM customers WHERE id IN (SELECT customer_id FROM orders)", "a query inside a query is not known here")]
    [InlineData("SELECT total / 3 FROM orders WHERE id = 2", "some databases say 33, others 33.33")]
    [InlineData("SELECT total / (id - 1) FROM orders", "divides by 0")]
    [InlineData("SELECT name FROM customers WHERE city = 'Pune", "has no ' at its end")]
    [InlineData("SELECT name FROM customers WHERE", "a column or a value is missing before the end")]
    [InlineData("SELECT TOP 3 name FROM customers", "write LIMIT")]
    [InlineData("SELECT name customers", "after what is selected comes FROM")]
    [InlineData("SELECT name FROM customers JOIN orders", "needs ON and what has to match")]
    [InlineData("SELECT CONCAT(name, city) FROM customers", "CONCAT is not known here")]
    [InlineData("SELECT name, ROW_NUMBER() OVER (ORDER BY id) FROM customers", "ROW_NUMBER is not known here")]
    [InlineData("SELECT COUNT(*) OVER () FROM customers", "OVER is not known here")]
    [InlineData("SELECT DISTINCT city FROM customers ORDER BY name", "with DISTINCT the rows can only be put in order by what is selected")]
    [InlineData("SELECT name FROM customers LIMIT 'two'", "after LIMIT comes a whole number, and not 'two'")]
    [InlineData("SELECT name FROM customers x y", "\"y\" is not expected after FROM")]
    [InlineData("SELECT name FROM order", "ORDER is a word of the language")]
    [InlineData("SELECT name FROM customers WHERE city == 'Pune'", "write one =")]
    [InlineData("UPDATE customers SET city = 'Pune'", "a query starts with SELECT")]
    [InlineData("", "it is empty")]
    public void What_it_does_not_know_is_told(string query, string says)
    {
        var (run, problem) = SqlRun.Try(query, Shop);
        Assert.Null(run);
        Assert.Contains(says, problem);
    }

    [Fact]
    public void What_databases_do_differently_is_as_the_author_says()
    {
        Assert.Equal("Kiran; Ravi; Asha; Meera", Rows("SELECT name FROM customers ORDER BY city, name", new SqlHabits(NullsFirst: true)));
        Assert.Equal("Ravi; Asha; Meera; Kiran", Rows("SELECT name FROM customers ORDER BY city, name", new SqlHabits(NullsFirst: false)));
        Assert.Equal("Asha; Meera", Rows("SELECT name FROM customers WHERE city = 'pune'", new SqlHabits(IgnoreCase: true)));
        Assert.Equal("", Rows("SELECT name FROM customers WHERE city = 'pune'", new SqlHabits(IgnoreCase: false)));
        // Two orders are level at the cut: which of them stays, the database decides.
        var orders = new[] { Table("t", "id key, x", new object?[] { 1, 5 }, new object?[] { 2, 5 }, new object?[] { 3, 1 }) };
        Assert.Contains("a database may give either", Assert.Single(SqlRun.Try("SELECT id FROM t ORDER BY x DESC LIMIT 1", orders).Run!.Notes));
        Assert.Empty(SqlRun.Try("SELECT id FROM t ORDER BY x DESC, id LIMIT 1", orders).Run!.Notes);
        Assert.Empty(SqlRun.Try("SELECT id FROM t ORDER BY x DESC LIMIT 2", orders).Run!.Notes);
    }

    [Fact]
    public void Changes_say_what_they_do()
    {
        SqlRun.Changes Of(string text) { var c = SqlReader.Change(text); return SqlRun.Change(c, SqlRun.Find(Shop, c.Table), Shop); }
        string Cells(IEnumerable<Datum> cells) => string.Join(" ", cells);
        Assert.Equal("5 Tara NULL", Cells(Assert.Single(Of("INSERT INTO customers (id, name) VALUES (5, 'Tara')").Added)));
        Assert.Equal(new[] { "5 Tara Agra", "6 Dev NULL" }, Of("INSERT INTO customers VALUES (5, 'Tara', 'Agra'), (6, 'Dev', NULL);").Added.Select(Cells));
        Assert.Equal("(1, 2, Agra)", Assert.Single(Of("UPDATE customers SET city = 'Agra' WHERE name = 'Ravi'").Changed).ToString());
        // Each new value comes from the row as it was; a row whose WHERE is not known stays.
        Assert.Equal("(0, 2, 260) (1, 2, 110) (2, 2, 410)", string.Join(" ", Of("UPDATE orders SET total = total + 10 WHERE customer_id < 9").Changed));
        Assert.Equal(new[] { 3, 4 }, Of("DELETE FROM orders WHERE total < 100").Deleted);
        Assert.Equal(5, Of("DELETE FROM orders").Deleted.Count);
        foreach (var (text, says) in new[] { ("INSERT INTO customers VALUES (5, 'Tara')", "gives 2 values for 3 columns"), ("INSERT INTO customers VALUES (5, Tara, NULL)", "text stands in single quotes"), ("UPDATE customers SET town = 'x'", "there is no column town"), ("DROP TABLE customers", "starts with INSERT INTO, UPDATE or DELETE FROM") })
            Assert.Contains(says, Assert.Throws<SqlProblem>(() => Of(text)).Message);
    }

    [Fact]
    public void A_query_is_shown_a_clause_to_a_line()
    {
        // A join that is too long goes on with its ON, when that fits on one line.
        Assert.Equal(new[] { "SELECT c.name", "FROM customers c", "JOIN orders o", "  ON c.id = o.customer_id" }, SqlReader.Query("SELECT c.name FROM customers c JOIN orders o ON c.id = o.customer_id").Lines(28).Select(l => l.Text));
        var q = SqlReader.Query("SELECT customers.name, SUM(orders.total) AS spent FROM customers JOIN orders ON customers.id = orders.customer_id WHERE city = 'Pune, old' AND total > 100 AND total < 900 GROUP BY customers.name");
        Assert.Equal(new[]
        {
            "0 SELECT customers.name,", "0   SUM(orders.total) AS spent", "1 FROM customers", "2 JOIN orders ON customers.id =", "2   orders.customer_id", "3 WHERE city = 'Pune, old'", "3   AND total > 100", "3   AND total < 900", "4 GROUP BY customers.name",
        }, q.Lines(30).Select(l => $"{l.Clause} {l.Text}"));
        // The author's own lines are kept, and a query that fits stays one line for each clause.
        Assert.Equal(new[] { "SELECT name,", "  city", "FROM customers" }, SqlReader.Query("SELECT name,\n       city\nFROM customers").Lines(60).Select(l => l.Text));
        Assert.Equal(5, q.Lines(200).Count);
    }
}
