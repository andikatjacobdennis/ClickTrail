using System.Text.Json;
using System.Text.Json.Nodes;
using ClickTrail.Core.Video;
using Xunit;

namespace ClickTrail.Tests.Core;

/// <summary>Edits change only what is different in a file: comments, order and layout stay as the author wrote them.</summary>
public sealed class JsonPatchTests
{
    private const string File = """
        // My lesson.
        {
          "schema": "clicktrail.video.v1",   // keep this first
          "title": "Tips", // the title
          "canvas": { "resolution": "HD", "fps": 30 },
          /* the scenes,
             in order */
          "scenes": [ // three of them
            // opening
            { "kind": "card", "title": "Start", "seconds": 3 },

            // the code
            { "kind": "code", "code": "int a = 1; // one, two",
              "seconds": 6 }, // long enough to read
            { "kind": "card", "title": "End" } // the last
          ]
        }
        """;

    private static JsonObject Node(string json) => (JsonObject)JsonNode.Parse(json, documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true })!;

    /// <summary>Changes the file by its nodes, and checks that the text says exactly that.</summary>
    private static string Change(string json, Action<JsonObject> change)
    {
        var target = Node(json);
        change(target);
        var made = JsonPatch.Toward(json, target).ReplaceLineEndings("\n");
        Assert.True(JsonNode.DeepEquals(target, Node(made)), made);
        return made;
    }

    private static JsonArray Scenes(JsonObject o) => (JsonArray)o["scenes"]!;

    [Fact]
    public void Nothing_changed_leaves_the_file_as_it_is() => Assert.Equal(File, JsonPatch.Toward(File, Node(File)));

    [Fact]
    public void One_value_is_changed_in_its_place()
    {
        var made = Change(File, o => Scenes(o)[1]!["seconds"] = 7.5);
        Assert.Equal(File.ReplaceLineEndings("\n").Replace("\"seconds\": 6", "\"seconds\": 7.5"), made);
    }

    [Fact]
    public void A_scene_that_moves_takes_its_comments_along()
    {
        var made = Change(File, o => SceneEdits.Move(o, 2, 1));
        Assert.True(made.IndexOf("// the code", StringComparison.Ordinal) < made.IndexOf("// opening", StringComparison.Ordinal), made);
        Assert.Contains("\"seconds\": 6 }, // long enough to read", made, StringComparison.Ordinal);
        Assert.Contains("[ // three of them", made, StringComparison.Ordinal);
        // To the end: the comma goes, its comment stays; the one that was last gets a comma before its comment.
        made = Change(File, o => SceneEdits.Move(o, 2, 3));
        Assert.Contains("{ \"kind\": \"card\", \"title\": \"End\" }, // the last", made, StringComparison.Ordinal);
        Assert.Contains("\"seconds\": 6 } // long enough to read", made, StringComparison.Ordinal);
    }

    [Fact]
    public void A_scene_taken_out_goes_with_its_own_comments_only()
    {
        var made = Change(File, o => SceneEdits.Remove(o, 2));
        Assert.DoesNotContain("the code", made, StringComparison.Ordinal);
        Assert.DoesNotContain("long enough", made, StringComparison.Ordinal);
        Assert.Contains("// opening", made, StringComparison.Ordinal);
        Assert.Contains("// the last", made, StringComparison.Ordinal);
        made = Change(File, o => SceneEdits.Remove(o, 3));
        Assert.Contains("// long enough to read\n  ]", made, StringComparison.Ordinal);
    }

    [Fact]
    public void New_things_are_laid_out_like_their_neighbours()
    {
        var made = Change(File, o =>
        {
            Scenes(o).Insert(1, new JsonObject { ["kind"] = "card", ["title"] = "Why ₹5 & \"five\"?" });
            o["voice"] = new JsonObject { ["name"] = "Asha" };
            ((JsonObject)o["canvas"]!)["captions"] = true;
        });
        Assert.Contains("\n    { \"kind\": \"card\", \"title\": \"Why ₹5 & \\\"five\\\"?\" },\n", made, StringComparison.Ordinal);
        Assert.Contains("\"canvas\": { \"resolution\": \"HD\", \"fps\": 30, \"captions\": true },", made, StringComparison.Ordinal);
        Assert.Contains("\n  \"voice\": { \"name\": \"Asha\" }\n}", made, StringComparison.Ordinal);
        // A long one goes over several lines, set in like the rest.
        made = Change(File, o => Scenes(o).Add(new JsonObject { ["kind"] = "card", ["title"] = new string('x', 90), ["narration"] = "A sentence that is said." }));
        Assert.Contains("\n    {\n      \"kind\": \"card\",\n", made, StringComparison.Ordinal);
        Assert.Contains("// the last\n    {", made, StringComparison.Ordinal);
    }

    [Fact]
    public void Everything_on_one_line_stays_on_one_line()
    {
        const string line = """{ "title": "A", "scenes": [{ "kind": "card" }, { "kind": "code", "code": "x" }] }""";
        Assert.Equal("""{ "title": "A", "scenes": [{ "kind": "code", "code": "x" }, { "kind": "card" }] }""", Change(line, o => SceneEdits.Move(o, 1, 2)));
        Assert.Equal("""{ "title": "A", "scenes": [{ "kind": "code", "code": "x" }] }""", Change(line, o => SceneEdits.Remove(o, 1)));
        Assert.Equal("""{ "scenes": [{ "kind": "card" }, { "kind": "code", "code": "x" }], "level": "Beginner" }""", Change(line, o => { o.Remove("title"); o["level"] = "Beginner"; }));
        Assert.Equal("""{"a":1,"b": 2}""", Change("""{"a":1}""", o => o["b"] = 2).Replace(", ", ",", StringComparison.Ordinal));
    }

    [Fact]
    public void Emptied_and_filled_again()
    {
        Assert.Equal("{ \"a\": [] }", Change("{ \"a\": [ 1, 2 ] }", o => o["a"] = new JsonArray()));
        Assert.Equal("{ \"a\": [1, 2] }", Change("{ \"a\": [] }", o => o["a"] = new JsonArray(1, 2)));
        Assert.Equal("{ \"a\": { \"b\": 1 } }", Change("{ \"a\": {} }", o => o["a"] = new JsonObject { ["b"] = 1 }));
        Assert.Equal("{ \"a\": \"now a text\" }", Change("{ \"a\": { \"b\": 1 } }", o => o["a"] = "now a text"));
    }

    [Theory]
    [InlineData("{ \"scenes\": [ { \"kind\": \"card\" }, ], }")]
    [InlineData("{ \"scenes\": [\n  { \"kind\": \"card\" }, // a, b\n  // nothing more\n], }")]
    [InlineData("{\r\n  \"scenes\": [\r\n    { \"kind\": \"card\" } /* one */ , // two\r\n    { \"kind\": \"code\", \"code\": \"//\" }\r\n  ]\r\n}")]
    [InlineData("{ // here\n \"Scenes\": [ { \"Kind\": \"card\" } ] }")]
    [InlineData("{ \"scenes\": [ { \"kind\": \"card\" } ] // end\n}")]
    public void However_it_was_written_the_result_says_what_was_asked(string json)
    {
        void Each(Action<JsonArray> change) => Change(json, o => change((JsonArray)o.First(p => p.Key.Equals("scenes", StringComparison.OrdinalIgnoreCase)).Value!));
        Each(s => s.Add(new JsonObject { ["kind"] = "card", ["title"] = "New" }));
        Each(s => s.Insert(0, new JsonObject { ["kind"] = "card", ["title"] = "New" }));
        Each(s => s[0]!["title"] = "Named");
        Each(s => s.RemoveAt(0));
        Each(s => { var first = s[0]!; s.RemoveAt(0); s.Add(first); s[0]!["seconds"] = 4; });
        Change(json, o => { o["title"] = "T"; o["brand"] = new JsonObject { ["accent"] = "#112233" }; });
        Change(json, o => o.Clear());
    }

    [Fact]
    public void Any_mix_of_edits_ends_with_what_was_asked()
    {
        var random = new Random(7);
        string text = File;
        for (int round = 0; round < 400; round++)
        {
            var o = Node(text);
            var s = Scenes(o);
            for (int k = random.Next(1, 4); k > 0; k--)
                switch (random.Next(7))
                {
                    case 0: s.Insert(random.Next(s.Count + 1), new JsonObject { ["kind"] = "card", ["title"] = "n" + round, ["list"] = new JsonArray(1, 2, round) }); break;
                    case 1 when s.Count > 1: s.RemoveAt(random.Next(s.Count)); break;
                    case 2 when s.Count > 1: { int from = random.Next(s.Count); var node = s[from]!; s.RemoveAt(from); s.Insert(random.Next(s.Count + 1), node); break; }
                    case 3: s[random.Next(s.Count)]!["seconds"] = round / 4.0; break;
                    case 4: ((JsonObject)s[random.Next(s.Count)]!).Remove("title"); break;
                    case 5: s[random.Next(s.Count)]!["deep"] = new JsonObject { ["x"] = new JsonArray(new JsonObject { ["at"] = round }, new JsonObject { ["at"] = "word" }) }; break;
                    default: o["title"] = "T " + round; break;
                }
            text = JsonPatch.Toward(text, o);
            Assert.True(JsonNode.DeepEquals(o, Node(text)), $"Round {round}:\n{text}");
        }
        Assert.Contains("// keep this first", text, StringComparison.Ordinal);
    }

    [Fact]
    public void One_scene_is_read_and_written_as_text()
    {
        Assert.Equal("{ \"kind\": \"card\", \"title\": \"Start\", \"seconds\": 3 }", JsonPatch.TextAt(File, "scenes[0]"));
        Assert.Null(JsonPatch.TextAt(File, "scenes[9]"));
        Assert.Equal(13, JsonPatch.LineOf(File, "scenes[1]"));
        var made = JsonPatch.PutText(File, "scenes[0]", "{ \"kind\": \"card\", // mine\n \"title\": \"Begin\" }");
        Assert.Contains("// mine", made, StringComparison.Ordinal);
        Assert.Equal("Begin", (string)Scenes(Node(made))[0]!["title"]!);
        Assert.Throws<InvalidDataException>(() => JsonPatch.PutText(File, "scenes[0]", "{ \"kind\": "));
        Assert.Throws<InvalidDataException>(() => JsonPatch.PutText(File, "scenes[0]", "{} {}"));
        Assert.Throws<InvalidDataException>(() => JsonPatch.PutText(File, "scenes[9]", "{}"));
    }
}
