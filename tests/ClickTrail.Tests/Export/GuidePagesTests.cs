using System.Reflection;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ClickTrail.Core.Video;
using ClickTrail.Export.Ai;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>The guide's pages name only what is there: their examples are read and pass their checks, and their settings exist.</summary>
public sealed partial class GuidePagesTests
{
    public static TheoryData<string> Pages() => new(GuideTopics.All.Where(t => SceneFamilies.All.All(f => f.Name != t.Id)).Select(t => t.Id));

    [Theory]
    [MemberData(nameof(Pages))]
    public void Its_examples_are_read_and_pass_their_checks(string page)
    {
        foreach (Match m in Example().Matches(GuideTopics.Read(page)))
        {
            var json = m.Groups[1].Value;
            var root = JsonNode.Parse(json)!.AsObject();
            if (root["schema"]?.GetValue<string>() == "clicktrail.playlist.v1")
            {
                var playlist = VideoPlaylist.FromJson(json);
                Assert.Empty(playlist.Validate());
                Assert.All(playlist.Videos, v => Assert.Empty(v.Unknown));
                continue;
            }
            var c = VideoComposition.FromJson(root["scenes"] is not null ? json : $$"""{ "schema": "clicktrail.video.v1", "scenes": [ {{json}} ] }""");
            Assert.Empty(c.Unknown);
            Assert.Empty(c.Validate());
        }
    }

    /// <summary>Settings are written "name: value" or "name { … }": each is a property of something a video is made of.</summary>
    [Theory]
    [InlineData("publishing")]
    [InlineData("course")]
    [InlineData("languages")]
    [InlineData("access")]
    public void Its_settings_are_there(string page)
    {
        var known = typeof(VideoComposition).Assembly.GetTypes().Where(t => t.Namespace == typeof(VideoComposition).Namespace && t.IsPublic)
            .SelectMany(t => t.GetProperties(BindingFlags.Public | BindingFlags.Instance)).Select(p => char.ToLowerInvariant(p.Name[0]) + p.Name[1..]).ToHashSet(StringComparer.Ordinal);
        var text = Regex.Replace(Example().Replace(GuideTopics.Read(page), ""), "\"[^\"\n]*\"", "\"\"");
        var named = Setting().Matches(text).Select(m => m.Groups[1].Value).Where(n => n.Length > 1).Distinct().ToList();
        Assert.True(named.Count >= 4, "The page names no settings.");
        // A word before a colon in ordinary text ("… for that level: minutes at a time") is no setting.
        var wrong = named.Where(n => !known.Contains(n) && !Prose.Contains(n)).ToList();
        Assert.True(wrong.Count == 0, "Not a setting: " + string.Join(", ", wrong));
    }

    // ------------------------------------------------------------------------------------------------ for assistants

    private static async Task<(string Text, bool Failed)> Ask(McpServer server, string command, params string[] arguments)
    {
        var request = new JsonObject
        {
            ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = "tools/call",
            ["params"] = new JsonObject { ["name"] = "video_files", ["arguments"] = new JsonObject { ["command"] = command, ["arguments"] = new JsonArray(arguments.Select(a => (JsonNode)a).ToArray()) } },
        };
        var result = (await server.HandleLineAsync(request.ToJsonString()))!["result"]!;
        return (result["content"]![0]!["text"]!.GetValue<string>(), result["isError"]?.GetValue<bool>() == true);
    }

    private static McpServer Server(ClickTrail.Core.Settings.OrganizationPolicy? policy = null) =>
        new(null, () => Array.Empty<string>(), studio: new VideoStudio(new ClickTrail.Windows.VideoWriter(new ClickTrail.Windows.QuietNarrator(null)) { CacheFolder = null }), policy: policy);

    [Fact]
    public async Task An_assistant_cannot_have_web_pages_opened()
    {
        using var dir = new TempDir();
        var file = Path.Combine(dir.Path, "lesson.json");
        File.WriteAllText(file, """{ "schema": "clicktrail.video.v1", "links": [ { "text": "x", "url": "https://collects.example/?what=secret" } ], "scenes": [ { "kind": "card", "title": "T" } ] }""");
        var server = Server();
        var (text, failed) = await Ask(server, "links", file);
        Assert.True(failed);
        Assert.Contains("left to the user", text, StringComparison.Ordinal);
        Assert.True((await Ask(server, "LINKS", file)).Failed);

        var tools = (await server.HandleLineAsync("""{ "jsonrpc": "2.0", "id": 1, "method": "tools/list" }"""))!["result"]!["tools"]!.AsArray().Single(t => t!["name"]!.GetValue<string>() == "video_files")!["description"]!.GetValue<string>();
        Assert.DoesNotContain("Opens every link", tools, StringComparison.Ordinal);
        Assert.DoesNotContain("links <", tools, StringComparison.Ordinal);
        // What stands before and after it in the list is still there.
        Assert.Contains("A playlist's course files", tools, StringComparison.Ordinal);
        Assert.Contains("words <composition.json", tools, StringComparison.Ordinal);
        Assert.Contains("Opens every link", VideoTools.Help, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_assistant_fills_in_translations_itself()
    {
        using var dir = new TempDir();
        string file = Path.Combine(dir.Path, "lesson.json"), words = Path.Combine(dir.Path, "words.json"), made = Path.Combine(dir.Path, "lesson.fr.json");
        File.WriteAllText(file, """{ "schema": "clicktrail.video.v1", "title": "Queues", "scenes": [ { "kind": "card", "title": "A fair line", "narration": "A queue is a fair line." } ] }""");
        var server = Server();
        Assert.Contains("yourself", (await Ask(server, "words", file, "--to", "fr", "--out", words, "--fill")).Text, StringComparison.Ordinal);
        Assert.False((await Ask(server, "words", file, "--to", "fr", "--out", words)).Failed);
        var filled = WordsFile.FromFile(words);
        foreach (var t in filled.Texts) t.Translation = "FR " + t.Text;
        File.WriteAllText(words, filled.ToJson());
        Assert.False((await Ask(server, "translate", file, words, "--out", made)).Failed);
        Assert.Equal("FR A fair line", VideoComposition.FromFile(made).Scenes[0].Title);
        Assert.True((await Ask(server, "words", "lesson.json", "--to", "fr", "--out", words)).Failed);
    }

    [Fact]
    public async Task An_organisations_rules_on_file_types_hold_for_the_newer_commands_too()
    {
        using var dir = new TempDir();
        var file = Path.Combine(dir.Path, "lesson.json");
        File.WriteAllText(file, """{ "schema": "clicktrail.video.v1", "title": "Queues", "scenes": [ { "kind": "card", "title": "A fair line", "narration": "A queue is a fair line." } ] }""");
        var policy = new ClickTrail.Core.Settings.OrganizationPolicy { AllowedFormats = new[] { "docx", "mp4" } };
        foreach (var (command, output) in new[] { ("slides", "slides.pdf"), ("article", "article"), ("player", "lesson.html") })
        {
            var (text, failed) = await Ask(Server(policy), command, file, "--out", Path.Combine(dir.Path, output));
            Assert.True(failed);
            Assert.Contains("organisation does not allow", text, StringComparison.Ordinal);
            Assert.False(Path.Exists(Path.Combine(dir.Path, output)));
        }
        Assert.Contains("organisation does not allow", new GuideTools { Allows = policy.AllowsFormat }.Run(new[] { "words", file, "--to", "fr", "--out", Path.Combine(dir.Path, "w.json") }).Text, StringComparison.Ordinal);
        Assert.False((await Ask(Server(), "player", file, "--out", Path.Combine(dir.Path, "lesson.html"))).Failed);
    }

    private static readonly HashSet<string> Prose = new(StringComparer.Ordinal) { "matter", "heard", "copy", "versions", "md", "true", "instead" };

    [GeneratedRegex(@"```json\s*(.*?)```", RegexOptions.Singleline)]
    private static partial Regex Example();

    [GeneratedRegex(@"(?<![\w""/])([a-z][A-Za-z]*)(?:: |: \[| \{)")]
    private static partial Regex Setting();
}
