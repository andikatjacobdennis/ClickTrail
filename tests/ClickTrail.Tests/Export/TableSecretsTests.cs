using ClickTrail.Core.Video;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>Secrets in tables, documents and data files: dots in every cell under their names, and nothing worked out from dots.</summary>
public sealed class TableSecretsTests : IDisposable
{
    private const string Dots = "••••••••";
    private readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    private static VideoComposition Read(string table, string secrets) => VideoComposition.FromJson($$"""
        { "title": "Data", "secrets": [ {{secrets}} ], "scenes": [ { "kind": "table", "title": "Tables", "seconds": 60, "table": {{table}} } ] }
        """);

    private const string Users = """ "name": "users", "columns": [ "id: int key", "name", "password", "pin" ], "rows": [ [1, "asha", "apple7pie", 4829], [2, "ravi", "green9tea", 7731], [3, "meera", null, 1009] ] """;

    private static string[] Column(VideoComposition c, int column, int table = 0) => c.Scenes[0].Table!.All[table].Rows.Select(r => r[column].ToString()).ToArray();

    [Fact]
    public void Every_cell_under_a_secrets_name_is_dots_and_a_missing_one_stays_missing()
    {
        var c = Read($$"""{ {{Users}}, "steps": [ { "add": [4, "dev", "blue5sky", 1234] }, { "change": 2, "set": { "password": "red4rose" } }, { "run": "UPDATE users SET password = 'cold3milk' WHERE id = 1" } ] }""", "\"password\", \"pin\"");
        Assert.Empty(c.Validate());
        Assert.Equal(new[] { Dots, Dots, "NULL" }, Column(c, 2));
        Assert.Equal(new[] { Dots, Dots, Dots }, Column(c, 3));
        Assert.Equal(new[] { "asha", "ravi", "meera" }, Column(c, 1));
        var drawn = (FigurePlan)new CompositionTimeline(c, new Dictionary<int, double>()).Lesson(0)!.Family!;
        string all = c.ToJson() + string.Join("\n", drawn.Sheet.Figures.SelectMany(f => new[] { f.Text, f.LastText })) + SceneFamilies.Of(SceneKind.Table)!.Describe(c.Scenes[0]);
        foreach (var kept in new[] { "apple7pie", "green9tea", "blue5sky", "red4rose", "cold3milk", "4829", "7731", "1009", "1234" }) Assert.DoesNotContain(kept, all);
    }

    [Fact]
    public void A_value_is_found_in_every_cell_and_a_row_of_a_setting_loses_its_value()
    {
        var c = Read("""{ "columns": [ "name", "value", "note" ], "rows": [ [ "DB_PASSWORD", "apple7pie", "ask ops" ], [ "PORT", 5432, "the key is 88112233 now" ], [ "ID", 88112233, "" ] ] }""", """ "DB_PASSWORD", { "name": "KEY", "value": "88112233" } """);
        Assert.Equal(new[] { Dots, "5432", Dots }, Column(c, 1));
        Assert.Equal(new[] { "ask ops", $"the key is {Dots} now", "" }, Column(c, 2));
    }

    [Fact]
    public void What_depends_on_a_secret_is_not_worked_out_and_selecting_it_shows_dots()
    {
        Assert.Empty(Read($$"""{ {{Users}}, "query": "SELECT name, password FROM users WHERE id < 3" }""", "\"password\"").Validate());
        foreach (var (part, given) in new[]
        {
            ("query", "\"query\": \"SELECT name FROM users WHERE password = 'apple7pie'\""),
            ("query", "\"query\": \"SELECT password, COUNT(*) FROM users GROUP BY password\""),
            ("query", "\"query\": \"SELECT name FROM users u ORDER BY u.password\""),
            ("query", "\"query\": \"SELECT DISTINCT password FROM users\""),
            ("query", "\"query\": \"SELECT MAX(password) FROM users\""),
            ("sort", "\"steps\": [ { \"sort\": \"name, password desc\" } ]"),
            ("run", "\"steps\": [ { \"run\": \"DELETE FROM users WHERE password = 'x'\" } ]"),
            ("index", "\"index\": { \"column\": \"password\", \"find\": \"apple7pie\" }"),
        })
        {
            var problem = Assert.Single(Read($$"""{ {{Users}}, {{given}} }""", "\"password\"").Validate());
            Assert.Contains($"\"{part}\" uses \"password\", which is a secret: its values are dots in a video, so what depends on them cannot be worked out.", problem);
        }
    }

    [Fact]
    public void Documents_and_data_files_lose_their_secrets_too()
    {
        var c = Read("""{ "documents": [ { "id": 1, "user": { "name": "asha", "password": "apple7pie" } }, { "id": 2, "user": { "name": "ravi", "password": 772299 } } ] }""", "\"password\"");
        Assert.Empty(c.Validate());
        Assert.DoesNotContain("apple7pie", c.ToJson());
        Assert.DoesNotContain("772299", c.ToJson());
        // Under a name at the top of a file, also inside quotes; the other values stay as they are written.
        c = Read("""{ "file": { "name": "users.csv", "text": [ "id,name,password", "1,\"Rao, Asha\",apple7pie", "2,ravi,\"green,9tea\"", "3,meera," ] } }""", "\"password\"");
        Assert.Empty(c.Validate());
        Assert.Equal(new[] { "id,name,password", $"1,\"Rao, Asha\",{Dots}", $"2,ravi,\"{Dots}\"", "3,meera," }, c.Scenes[0].Table!.File!.Text);
        c = Read("""{ "file": { "name": "users.json", "text": [ "[ { \"id\": 1, \"password\": \"apple7pie\" }, { \"id\": 2, \"password\": \"green9tea\" } ]" ] } }""", "\"password\"");
        Assert.Empty(c.Validate());
        Assert.Equal($"[ {{ \"id\": 1, \"password\": \"{Dots}\" }}, {{ \"id\": 2, \"password\": \"{Dots}\" }} ]", c.Scenes[0].Table!.File!.Text![0]);
    }

    [Fact]
    public void A_data_file_on_the_disk_is_shown_without_them_and_stays_as_it_is()
    {
        string path = Path.Combine(_dir.Path, "users.csv"), text = "id,name,password\r\n1,asha,apple7pie\r\n2,ravi,green9tea\r\n";
        File.WriteAllText(path, text);
        var c = Read($$"""{ "file": { "path": {{System.Text.Json.JsonSerializer.Serialize(path)}} } }""", "\"password\"");
        Assert.Empty(c.Validate());
        Assert.Equal(new[] { "id,name,password", $"1,asha,{Dots}", $"2,ravi,{Dots}" }, c.Scenes[0].Table!.File!.Lines());
        Assert.Equal(text, File.ReadAllText(path));
    }
}
