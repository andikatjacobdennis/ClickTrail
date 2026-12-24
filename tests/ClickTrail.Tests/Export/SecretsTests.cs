using System.Text;
using ClickTrail.Core.Video;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>Secrets: their names are shown and their values never: not in code, consoles, tables or settings, not in what is said, and not in anything that is written.</summary>
public sealed class SecretsTests
{
    private const string Dots = "••••••••";

    private static string Hidden(string text, params string[] names) => new SecretText.Rules(Array.Empty<Secret>(), names).Text(text, "Code");

    [Theory]
    // Consoles and files of settings.
    [InlineData("DB_PASSWORD=apple7pie", "DB_PASSWORD=••••••••")]
    [InlineData("export DB_PASSWORD='apple 7 pie' && node shop.js", "export DB_PASSWORD='••••••••' && node shop.js")]
    [InlineData("DB_PASSWORD=apple7pie node shop.js", "DB_PASSWORD=•••••••• node shop.js")]
    [InlineData("DB_PASSWORD: apple7pie", "DB_PASSWORD: ••••••••")]
    [InlineData("  DB_PASSWORD: correct horse battery staple  # change it", "  DB_PASSWORD: ••••••••  # change it")]
    [InlineData("  - DB_PASSWORD=apple7pie\n  - PORT=80", "  - DB_PASSWORD=••••••••\n  - PORT=80")]
    [InlineData("- name: DB_PASSWORD\n  value: apple7pie\n- name: PORT\n  value: 80", "- name: DB_PASSWORD\n  value: ••••••••\n- name: PORT\n  value: 80")]
    [InlineData("$env:DB_PASSWORD = \"apple7pie\"", "$env:DB_PASSWORD = \"••••••••\"")]
    [InlineData("setx DB_PASSWORD apple7pie", "setx DB_PASSWORD ••••••••")]
    [InlineData("secret set DB_PASSWORD --body apple7pie", "secret set DB_PASSWORD --body ••••••••")]
    [InlineData("PORT           80\nDB_PASSWORD    apple7pie", "PORT           80\nDB_PASSWORD    ••••••••")]
    // Code.
    [InlineData("""{ "DB_PASSWORD": "apple7pie", "PORT": 80 }""", """{ "DB_PASSWORD": "••••••••", "PORT": 80 }""")]
    [InlineData("""{ "name": "DB_PASSWORD", "value": "apple7pie" }""", """{ "name": "DB_PASSWORD", "value": "••••••••" }""")]
    [InlineData("""<add key="DB_PASSWORD" value="apple7pie" />""", """<add key="DB_PASSWORD" value="••••••••" />""")]
    [InlineData("<DB_PASSWORD>apple7pie</DB_PASSWORD>", "<DB_PASSWORD>••••••••</DB_PASSWORD>")]
    [InlineData("settings[\"DB_PASSWORD\"] = \"apple7pie\";", "settings[\"DB_PASSWORD\"] = \"••••••••\";")]
    [InlineData("Set(\"DB_PASSWORD\", \"apple7pie\");", "Set(\"DB_PASSWORD\", \"••••••••\");")]
    [InlineData("string db_password = @\"apple7pie\";", "string db_password = @\"••••••••\";")]
    [InlineData("DB_PASSWORD: str = f'apple7pie'", "DB_PASSWORD: str = f'••••••••'")]
    [InlineData("var p = settings[\"DB_PASSWORD\"] ?? \"apple7pie\";", "var p = settings[\"DB_PASSWORD\"] ?? \"••••••••\";")]
    [InlineData("\"{\\\"DB_PASSWORD\\\": \\\"apple7pie\\\"}\"", "\"{\\\"DB_PASSWORD\\\": \\\"••••••••\\\"}\"")]
    public void What_follows_a_name_is_hidden(string text, string safe) => Assert.Equal(safe, Hidden(text, "DB_PASSWORD"));

    [Theory]
    [InlineData("password", "CREATE USER shop WITH PASSWORD 'apple7pie'", "CREATE USER shop WITH PASSWORD '••••••••'")]
    [InlineData("Password", "Server=db;Password=apple7pie;Port=5432", "Server=db;Password=••••••••;Port=5432")]
    [InlineData("--password", "login --user ana --password apple7pie", "login --user ana --password ••••••••")]
    [InlineData("--password", "login --password=apple7pie --user ana", "login --password=•••••••• --user ana")]
    [InlineData("Authorization", "curl -H \"Authorization: Bearer abc.def.ghi\" https://shop.test", "curl -H \"Authorization: Bearer ••••••••\" https://shop.test")]
    [InlineData("apiKey", "const apiKey = `apple7pie`", "const apiKey = `••••••••`")]
    public void Names_of_every_kind_are_known(string name, string text, string safe) => Assert.Equal(safe, Hidden(text, name));

    [Theory]
    // Where the value comes from is no secret.
    [InlineData("DB_PASSWORD=${DB_PASSWORD}")]
    [InlineData("DB_PASSWORD: ${{ secrets.DB_PASSWORD }}")]
    [InlineData("DB_PASSWORD: $(DB_PASSWORD)")]
    [InlineData("DB_PASSWORD=\"$DB_PASSWORD\"")]
    [InlineData("DB_PASSWORD=%DB_PASSWORD%")]
    [InlineData("DB_PASSWORD=<your-password>")]
    [InlineData("DB_PASSWORD_FILE=/run/secrets/db")]
    // Nor are the words of a program.
    [InlineData("password = ReadPassword();")]
    [InlineData("const password = process.env.DB_PASSWORD;")]
    [InlineData("const password = process.env.DB_PASSWORD")]
    [InlineData("function login(user: string, password: string) {")]
    [InlineData("if (password == stored) return true;")]
    [InlineData("if (password != stored) return false;")]
    [InlineData("users.Where(user => user.Password.Length > 8)")]
    [InlineData("password = null")]
    [InlineData("password.Length > 8")]
    [InlineData("var password = Environment.GetEnvironmentVariable(\"DB_PASSWORD\");")]
    [InlineData("password text not null")]
    // A list of names has no values.
    [InlineData("secrets: [\"DB_PASSWORD\", \"MAIL_KEY\"]")]
    [InlineData("needs(\"DB_PASSWORD\", \"MAIL_KEY\")")]
    public void What_is_no_value_stays(string text) => Assert.Equal(text, Hidden(text, "DB_PASSWORD", "MAIL_KEY", "password"));

    [Fact]
    public void In_a_sentence_a_name_before_a_colon_is_no_setting()
    {
        var rules = new SecretText.Rules(Array.Empty<Secret>(), new[] { "Password" });
        Assert.Equal("Password: use a strong one", rules.Text("Password: use a strong one", "Note"));
        Assert.Equal($"Password: {Dots}", rules.Text("Password: apple7pie", "Note"));
        Assert.Equal($"Password: {Dots}", rules.Text("Password: use a strong one", "Code"));
        Assert.Equal("The password: choose it well.", rules.Text("The password: choose it well.", "Narration"));
    }

    // Values that stand somewhere by themselves, in every part of a video.
    private const string Value = "apple7+pie/crumb";

    private const string Video = """
        { "schema": "clicktrail.video.v1", "title": "The key apple7+pie/crumb", "description": "It uses apple7+pie/crumb.",
          "secrets": { "DB_PASSWORD": "apple7+pie/crumb" },
          "scenes": [
            { "kind": "code", "title": "Settings", "language": "json", "code": "{\n  \"url\": \"db://shop:apple7%2Bpie%2Fcrumb@db\"\n}", "narration": "The password is apple7+pie/crumb." },
            { "kind": "terminal", "steps": [ { "command": "login apple7+pie/crumb", "output": [ "Welcome", "used apple7+pie/crumb" ] } ],
              "overlays": [ { "type": "text", "x": 100, "y": 100, "text": "apple7+pie/crumb" } ] },
            { "kind": "services", "services": { "boxes": [ { "name": "Orders", "settings": { "URL": "db?key=apple7+pie/crumb", "MAIL_KEY": "pear" }, "secrets": [ "DB_PASSWORD", "MAIL_KEY" ] } ],
              "steps": [ { "focus": "Orders", "note": "apple7+pie/crumb" } ] } }
          ] }
        """;

    private static readonly string Encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(Value));

    [Fact]
    public void A_value_is_hidden_wherever_it_stands_and_never_written_again()
    {
        Assert.EndsWith("==", Encoded);
        var c = VideoComposition.FromJson(Video.Replace("Welcome", $"Welcome {Encoded} {Encoded.TrimEnd('=')}"));
        Assert.Empty(c.Unknown);
        Assert.Empty(c.Validate());
        string json = c.ToJson();
        foreach (var form in new[] { "apple7", "crumb", Encoded.TrimEnd('='), "pear" }) Assert.DoesNotContain(form, json, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("\"DB_PASSWORD\"", json);
        // What is read out names it instead.
        Assert.Equal("The password is DB_PASSWORD.", c.Scenes[0].Narration);
        Assert.Equal("It uses DB_PASSWORD.", c.Description);
        Assert.Equal($"The key {Dots}", c.Title);
        Assert.Contains($"shop:{Dots}@db", c.Scenes[0].Code);
        Assert.Equal(new[] { $"Welcome {Dots} {Dots}", $"used {Dots}" }, c.Scenes[1].Steps[0].OutputLines());
        Assert.Equal($"login {Dots}", c.Scenes[1].Steps[0].Command);
        var settings = c.Scenes[2].Services!.Boxes[0].Settings!;
        Assert.Equal(($"db?key={Dots}", Dots), (settings["URL"], settings["MAIL_KEY"]));
        // Nor is it in what is drawn, written beside it or checked.
        var t = new CompositionTimeline(c);
        var plan = Assert.IsType<FigurePlan>(t.Lesson(2)!.Family);
        Assert.Equal((Dots, Dots), (FamilyCheck.Says(plan, "secret DB_PASSWORD", 1), FamilyCheck.Says(plan, "secret MAIL_KEY", 1)));
        Assert.DoesNotContain(plan.Sheet.Figures, f => f.At(plan.End).Text.To.Contains("apple7") || f.At(plan.End).Text.To.Contains("pear"));
        Assert.DoesNotContain(ContentChecks.PrivateDetails(c, t), n => n.Text.Contains("apple7"));
        // Read again from what was written, it is the same.
        var again = VideoComposition.FromJson(json);
        Assert.Equal(json, again.ToJson());
        Assert.Empty(again.Validate());
    }

    [Fact]
    public void Pipelines_and_dashboards_lose_the_value_and_keep_everything_else()
    {
        var c = VideoComposition.FromJson("""
            { "schema": "clicktrail.video.v1", "secrets": [ { "name": "DEPLOY_KEY", "value": "plum9jam" }, "MAIL_KEY" ], "scenes": [
              { "kind": "pipeline", "pipeline": { "file": { "name": "build.yml", "code": "jobs:\n  build:\n    env:\n      MAIL_KEY: fig7tart\n      SEND_KEY: ${{ secrets.MAIL_KEY }}\n    steps:\n      - run: ./send plum9jam" }, "steps": [ { "run": "build", "note": "The old key was plum9jam" } ] } },
              { "kind": "dashboard", "dashboard": { "tiles": [ { "name": "Orders", "value": 4 } ], "charts": [ { "type": "bar", "name": "Cities", "labels": [ "Pune" ], "values": [ 3 ] } ],
                  "steps": [ { "set": { "Orders": 5, "Cities": { "Pune": 4 } }, "note": "plum9jam is in use" } ] } } ] }
            """);
        Assert.Empty(c.Unknown);
        Assert.Empty(c.Validate());
        foreach (var value in new[] { "plum9jam", "fig7tart" }) Assert.DoesNotContain(value, c.ToJson());
        var p = c.Scenes[0].Pipeline!;
        Assert.Equal(new[] { "jobs:", "  build:", "    env:", $"      MAIL_KEY: {Dots}", "      SEND_KEY: ${{ secrets.MAIL_KEY }}", "    steps:", $"      - run: ./send {Dots}" }, p.File!.Code);
        Assert.Equal($"The old key was {Dots}", p.Steps[0].Note);
        var v = c.Scenes[1].Dashboard!;
        Assert.Equal($"{Dots} is in use", v.Steps[0].Note);
        Assert.Equal(new[] { 4.0, 5.0 }, DashboardStory.Follow(v).States.Select(s => s.Tiles[0].Value));
        Assert.Equal(new[] { 3.0, 4.0 }, DashboardStory.Follow(v).States.Select(s => s.Charts[0][0]));
    }

    [Fact]
    public void A_key_of_several_lines_is_hidden_line_by_line()
    {
        var c = VideoComposition.FromJson("""
            { "schema": "clicktrail.video.v1", "secrets": [ { "name": "SIGN_KEY", "value": "-----BEGIN KEY-----\nQUJDREVGR0hJSktM\nTU5PUFFSU1RVVldY\n-----END KEY-----" } ],
              "scenes": [ { "kind": "code", "code": "cat key.pem\n-----BEGIN KEY-----\nQUJDREVGR0hJSktM\nTU5PUFFSU1RVVldY\n-----END KEY-----" } ] }
            """);
        Assert.Equal($"cat key.pem\n{Dots}", c.Scenes[0].Code);
        // Also where only a part of it is shown.
        var part = VideoComposition.FromJson("""
            { "schema": "clicktrail.video.v1", "secrets": [ { "name": "SIGN_KEY", "value": "QUJDREVGR0hJSktM\nTU5PUFFSU1RVVldY" } ], "scenes": [ { "kind": "code", "code": "head key\nQUJDREVGR0hJSktM" } ] }
            """);
        Assert.Equal($"head key\n{Dots}", part.Scenes[0].Code);
    }

    [Fact]
    public void Names_of_a_scene_count_in_that_scene_and_rows_of_tables_are_looked_through()
    {
        var c = VideoComposition.FromJson("""
            { "schema": "clicktrail.video.v1", "scenes": [
              { "kind": "code", "code": "TOKEN=one1one", "secrets": "TOKEN" }, { "kind": "code", "code": "TOKEN=two2two" },
              { "kind": "structure", "secrets": [ "TOKEN" ], "structure": { "type": "table", "rows": [ "Ana", "Ben" ], "columns": [ "Age", "Token" ], "cells": [ [ "41", "three3" ], [ "42", "four4" ] ] } },
              { "kind": "structure", "secrets": [ "TOKEN" ], "structure": { "type": "table", "rows": [ "TOKEN", "PORT" ], "columns": [ "Value" ], "cells": [ [ "five5" ], [ "80" ] ] } },
              { "kind": "structure", "secrets": [ "TOKEN" ], "structure": { "type": "hash", "buckets": 4, "pairs": [ { "key": "TOKEN", "value": "six6" }, { "key": "PORT", "value": "80" } ] } } ] }
            """);
        Assert.Equal(($"TOKEN={Dots}", "TOKEN=two2two"), (c.Scenes[0].Code, c.Scenes[1].Code));
        Assert.Equal(new[] { "41", Dots, "42", Dots }, c.Scenes[2].Structure!.Cells!.SelectMany(r => r));
        Assert.Equal(new[] { Dots, "80" }, c.Scenes[3].Structure!.Cells!.SelectMany(r => r));
        Assert.Equal(new[] { Dots, "80" }, c.Scenes[4].Structure!.Pairs!.Select(p => p.Value));
    }

    [Fact]
    public void What_a_console_wrote_to_a_file_is_shown_without_the_value()
    {
        string folder = Directory.CreateTempSubdirectory("clicktrail-secrets-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, "run.txt"), "PORT=80\r\nDB_PASSWORD=apple7pie\r\nlogged in with plum9jam\r\n");
            File.WriteAllText(Path.Combine(folder, "plain.txt"), "PORT=80\n");
            var c = VideoComposition.FromJson("""
                { "schema": "clicktrail.video.v1", "secrets": [ "DB_PASSWORD", { "name": "MAIL_KEY", "value": "plum9jam" } ],
                  "scenes": [ { "kind": "terminal", "steps": [ { "command": "printenv", "outputFile": "run.txt" }, { "command": "cat plain.txt", "outputFile": "plain.txt" } ] } ] }
                """);
            c.ResolvePaths(folder);
            string[] safe = { "PORT=80", $"DB_PASSWORD={Dots}", $"logged in with {Dots}" };
            Assert.Equal(safe, c.Scenes[0].Steps[0].OutputLines());
            // A file without a secret stays a file.
            Assert.EndsWith("plain.txt", c.Scenes[0].Steps[1].OutputFile);
            // Copies (of a scene, or for another shape of the video) have lost the value too.
            Assert.Equal(safe, Compiler.Copy(c.Scenes[0]).Steps[0].OutputLines());
            Assert.Equal(safe, DeliveryPresets.Copy(c).Scenes[0].Steps[0].OutputLines());
            Assert.DoesNotContain("apple7pie", c.ToJson());
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void Scenes_of_another_file_lose_their_values_as_well()
    {
        string folder = Directory.CreateTempSubdirectory("clicktrail-secrets-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, "intro.json"), """
                { "schema": "clicktrail.video.v1", "secrets": { "MAIL_KEY": "plum9jam" }, "scenes": [ { "kind": "code", "code": "MAIL_KEY=plum9jam\nDB_PASSWORD=apple7pie\nsend plum9jam" } ] }
                """);
            var c = VideoComposition.FromJson("""{ "schema": "clicktrail.video.v1", "secrets": [ "DB_PASSWORD" ], "scenes": [ { "use": "intro.json" }, { "kind": "code", "code": "x" } ] }""");
            c.ResolvePaths(folder);
            Assert.Equal($"MAIL_KEY={Dots}\nDB_PASSWORD={Dots}\nsend {Dots}", c.Scenes[0].Code);
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void The_guide_says_how_secrets_are_hidden() =>
        Assert.Contains("- secrets, on the video or on one scene: [\"DB_PASSWORD\"]", ClickTrail.Export.Ai.VideoAuthoring.Guide(Array.Empty<Persona>(), Array.Empty<string>()));

    [Fact]
    public void Problems_are_told_without_the_value()
    {
        string Said(string secrets) => string.Join(" | ", VideoComposition.FromJson($$"""{ "schema": "clicktrail.video.v1", "secrets": {{secrets}}, "scenes": [ { "kind": "code", "code": "x" } ] }""").Validate());
        Assert.Equal("", Said("[ \"DB_PASSWORD\" ]"));
        Assert.Equal("", Said("\"DB_PASSWORD\""));
        Assert.Contains("fewer than 4 letters", Said("{ \"PIN\": \"q7\" }"));
        Assert.DoesNotContain("q7", Said("{ \"PIN\": \"q7\" }"));
        Assert.Contains("needs its \"name\"", Said("[ { \"name\": \"\" } ]"));
        var ex = Assert.ThrowsAny<Exception>(() => Said("[ [ \"apple7pie\" ] ]"));
        Assert.DoesNotContain("apple7pie", ex.ToString());
    }

    [Fact]
    public void A_video_without_secrets_is_left_alone()
    {
        const string text = "DB_PASSWORD=apple7pie";
        Assert.Equal(text, VideoComposition.FromJson($$"""{ "schema": "clicktrail.video.v1", "scenes": [ { "kind": "code", "code": "{{text}}" } ] }""").Scenes[0].Code);
    }
}
