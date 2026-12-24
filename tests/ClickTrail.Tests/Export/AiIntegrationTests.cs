using System.Text.Json;
using System.Text.Json.Nodes;
using ClickTrail.Core.Imaging;
using ClickTrail.Core.Model;
using ClickTrail.Core.Privacy;
using ClickTrail.Core.Storage;
using ClickTrail.Export;
using ClickTrail.Export.Ai;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>JSON for assistants, the MCP server, the folder index and prompt packs.</summary>
public sealed class AiIntegrationTests : IDisposable
{
    private sealed class FakeOcr : ITextRecognizer
    {
        public bool IsAvailable { get; set; } = true;
        public string Text = "Settings";
        public Task<IReadOnlyList<OcrLine>> RecognizeAsync(string imagePath, CancellationToken cancellationToken = default)
        {
            Assert.True(File.Exists(imagePath));
            IReadOnlyList<OcrLine> lines = new[] { new OcrLine(new[] { new OcrWord(Text, new PixelRect(1, 1, 50, 10)) }) };
            return Task.FromResult(lines);
        }
    }

    private readonly TempDir _dir = new();
    private readonly FileRecordingStore _store;
    private readonly RecordingSession _session;
    private readonly string _guides;

    public AiIntegrationTests()
    {
        _store = new FileRecordingStore(Path.Combine(_dir.Path, "store"));
        _session = SampleSessions.ThreeSteps();
        _session.Id = Guid.NewGuid();
        _session.Title = "Reset a password";
        _session.Steps[1].Comment = "Ask someone@example.com if it fails.";
        _store.Create(_session);
        using (var frame = CapturedFrame.Allocate(new PixelRect(0, 0, 40, 30)))
        {
            Array.Fill(frame.Pixels, (byte)200);
            using var s = _store.CreateScreenshot(_session.Id, 1, out var rel);
            new WicPngEncoder().EncodePng(frame, s);
            _session.Steps[0].ScreenshotFile = rel;
        }
        _session.Steps[1].ScreenshotStatus = ScreenshotStatus.Disabled;
        _session.Steps[1].ScreenshotFile = null;
        _store.Save(_session);
        _guides = Path.Combine(_dir.Path, "guides");
        Directory.CreateDirectory(_guides);
    }

    public void Dispose() => _dir.Dispose();

    private async Task<string> SaveProject(string name = "Reset.ctrail")
    {
        var path = Path.Combine(_guides, name);
        await new RecordingExporter(_store).ExportAsync(new ExportRequest(_session, path, ExportFormat.Project));
        return path;
    }

    [Fact]
    public void Steps_json_follows_the_schema_and_is_deterministic()
    {
        var a = StepsJson.Write(_session, s => "screenshots/x.png");
        Assert.Equal(a, StepsJson.Write(_session, s => "screenshots/x.png"));
        using var doc = JsonDocument.Parse(a);
        var root = doc.RootElement;
        Assert.Equal("clicktrail.steps.v1", root.GetProperty("schema").GetString());
        Assert.Equal("Reset a password", root.GetProperty("title").GetString());
        Assert.Equal(3, root.GetProperty("stepCount").GetInt32());
        var steps = root.GetProperty("steps");
        Assert.Equal("click", steps[0].GetProperty("kind").GetString());
        Assert.Equal("Click “File”", steps[0].GetProperty("heading").GetString());
        Assert.Equal("menu item", steps[0].GetProperty("element").GetProperty("type").GetString());
        Assert.Equal("screenshots/x.png", steps[0].GetProperty("screenshot").GetProperty("file").GetString());
        Assert.False(steps[1].GetProperty("screenshot").GetProperty("available").GetBoolean());
        Assert.Equal("Ctrl+S", steps[2].GetProperty("keys").GetString());
        Assert.Contains("someone@example.com", a); // unmasked unless asked

        // Every required property of the published schema is present.
        using var schema = JsonDocument.Parse(File.ReadAllText(FindRepoFile("docs/schema/clicktrail.steps.v1.json")));
        foreach (var name in schema.RootElement.GetProperty("required").EnumerateArray()) Assert.True(root.TryGetProperty(name.GetString()!, out _));
        foreach (var step in steps.EnumerateArray())
            foreach (var name in schema.RootElement.GetProperty("$defs").GetProperty("step").GetProperty("required").EnumerateArray())
                Assert.True(step.TryGetProperty(name.GetString()!, out _), name.GetString());

        var masked = StepsJson.Write(_session, maskPrivate: true);
        Assert.DoesNotContain("someone@example.com", masked);
        Assert.Contains("Ask [hidden] if it fails.", masked);
    }

    [Fact]
    public void Steps_json_says_the_guides_language()
    {
        string? Language()
        {
            using var doc = JsonDocument.Parse(StepsJson.Write(_session));
            return doc.RootElement.TryGetProperty("language", out var language) ? language.GetString() : null;
        }
        Assert.Null(Language());
        _session.Language = "de";
        Assert.Equal("de", Language());
    }

    private static string FindRepoFile(string relative)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, relative);
            if (File.Exists(candidate)) return candidate;
        }
        throw new FileNotFoundException(relative);
    }

    [Fact]
    public async Task Markdown_export_has_steps_json_with_working_screenshot_paths_and_json_is_a_save_type()
    {
        var exporter = new RecordingExporter(_store);
        var md = await exporter.ExportAsync(new ExportRequest(_session, Path.Combine(_guides, "Guide.md"), ExportFormat.Markdown));
        var folder = Path.GetDirectoryName(md.OutputPath)!;
        var jsonPath = Path.Combine(folder, "Guide.steps.json");
        using var doc = JsonDocument.Parse(File.ReadAllText(jsonPath));
        var file = doc.RootElement.GetProperty("steps")[0].GetProperty("screenshot").GetProperty("file").GetString()!;
        Assert.True(File.Exists(Path.Combine(folder, file)));

        var json = await exporter.ExportAsync(new ExportRequest(_session, Path.Combine(_guides, "Steps.json"), ExportFormat.Json));
        using var single = JsonDocument.Parse(File.ReadAllText(json.OutputPath));
        Assert.Equal("not included in this export", single.RootElement.GetProperty("steps")[0].GetProperty("screenshot").GetProperty("reason").GetString());
    }

    [Fact]
    public void Prompt_packs_put_instructions_text_and_masked_json_together()
    {
        var sop = PromptPacks.All.Single(p => p.Name.Contains("operating procedure"));
        var text = PromptPacks.Build(sop, _session);
        Assert.StartsWith(sop.Prompt, text);
        Assert.Contains("```json", text);
        Assert.Contains("\"schema\": \"clicktrail.steps.v1\"", text);
        Assert.DoesNotContain("someone@example.com", text);
        Assert.Equal(PromptPacks.All.Count, PromptPacks.All.Select(p => p.Name).Distinct().Count());
    }

    [Fact]
    public async Task Index_lists_projects_and_exports_in_a_folder()
    {
        await SaveProject();
        await new RecordingExporter(_store).ExportAsync(new ExportRequest(_session, Path.Combine(_guides, "Guide.md"), ExportFormat.Markdown));
        File.WriteAllText(Path.Combine(_guides, "notes.json"), "{\"other\": true}");
        File.WriteAllText(Path.Combine(_guides, "broken.ctrail"), "not a zip");

        var guides = GuideIndex.Find(_guides);
        Assert.Equal(2, guides.Count); // the project and Guide.steps.json; the .md has a JSON twin, the rest is not a guide
        Assert.All(guides, g => Assert.Equal("Reset a password", g.Title));
        var index = GuideIndex.Write(_guides, guides);
        Assert.StartsWith("# guides — step-by-step guides", index);
        Assert.Contains("](Reset.ctrail): 3 steps, recorded 2026-01-15", index);
        Assert.Contains("](Guide/Guide.steps.json)", index);
    }

    private async Task<JsonObject> Call(McpServer server, string method, JsonObject? @params = null, int id = 1)
    {
        var request = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = method };
        if (@params is not null) request["params"] = @params;
        var response = await server.HandleLineAsync(request.ToJsonString());
        Assert.NotNull(response);
        return response!;
    }

    private static JsonObject Tool(string name, JsonObject args) => new() { ["name"] = name, ["arguments"] = args };

    [Fact]
    public async Task Mcp_server_handshakes_lists_tools_and_reads_recordings_with_private_text_masked()
    {
        var project = await SaveProject();
        var server = new McpServer(new FakeOcr(), () => new[] { project, Path.Combine(_guides, "gone.ctrail") });

        var init = await Call(server, "initialize", new JsonObject { ["protocolVersion"] = "2025-06-18", ["capabilities"] = new JsonObject() });
        Assert.Equal("clicktrail", init["result"]!["serverInfo"]!["name"]!.GetValue<string>());
        Assert.Null(await server.HandleLineAsync("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}"));

        var tools = (await Call(server, "tools/list"))["result"]!["tools"]!.AsArray().Select(t => t!["name"]!.GetValue<string>()).ToList();
        Assert.Equal(new[] { "list_recordings", "get_recording", "search_steps", "get_step_screenshot", "read_screen_text" }, tools);

        var list = await Call(server, "tools/call", Tool("list_recordings", new JsonObject()));
        var entries = JsonDocument.Parse(list["result"]!["content"]![0]!["text"]!.GetValue<string>()).RootElement;
        Assert.Equal(1, entries.GetArrayLength()); // the missing file is left out
        Assert.Equal(3, entries[0].GetProperty("steps").GetInt32());

        var rec = await Call(server, "tools/call", Tool("get_recording", new JsonObject { ["path"] = project }));
        var json = rec["result"]!["content"]![0]!["text"]!.GetValue<string>();
        Assert.Contains("clicktrail.steps.v1", json);
        Assert.DoesNotContain("someone@example.com", json);

        var md = await Call(server, "tools/call", Tool("get_recording", new JsonObject { ["path"] = project, ["format"] = "markdown" }));
        Assert.Contains("Reset a password", md["result"]!["content"]![0]!["text"]!.GetValue<string>());

        var search = await Call(server, "tools/call", Tool("search_steps", new JsonObject { ["query"] = "ctrl+s" }));
        Assert.Contains("\"step\": 3", search["result"]!["content"]![0]!["text"]!.GetValue<string>());
    }

    [Fact]
    public async Task Mcp_screenshots_are_sent_only_after_a_clean_privacy_check()
    {
        var project = await SaveProject();
        var ocr = new FakeOcr();
        var server = new McpServer(ocr, () => new[] { project });
        JsonObject Args(int step) => new() { ["path"] = project, ["step"] = step };

        var ok = (await Call(server, "tools/call", Tool("get_step_screenshot", Args(1))))["result"]!;
        Assert.Equal("image", ok["content"]![0]!["type"]!.GetValue<string>());
        Assert.Equal("image/png", ok["content"]![0]!["mimeType"]!.GetValue<string>());
        Assert.NotEmpty(Convert.FromBase64String(ok["content"]![0]!["data"]!.GetValue<string>()));

        ocr.Text = "someone@example.com";
        var blocked = (await Call(server, "tools/call", Tool("get_step_screenshot", Args(1))))["result"]!;
        Assert.True(blocked["isError"]!.GetValue<bool>());
        Assert.Contains("e-mail address", blocked["content"]![0]!["text"]!.GetValue<string>());

        ocr.IsAvailable = false;
        Assert.True((await Call(server, "tools/call", Tool("get_step_screenshot", Args(1))))["result"]!["isError"]!.GetValue<bool>());
        var allowed = new McpServer(ocr, () => new[] { project }, allowUncheckedScreenshots: true);
        Assert.Equal("image", (await Call(allowed, "tools/call", Tool("get_step_screenshot", Args(1))))["result"]!["content"]![0]!["type"]!.GetValue<string>());

        var none = (await Call(server, "tools/call", Tool("get_step_screenshot", Args(2))))["result"]!;
        Assert.Contains("no screenshot", none["content"]![0]!["text"]!.GetValue<string>());
    }

    [Fact]
    public async Task Mcp_reports_protocol_and_argument_errors()
    {
        var server = new McpServer(null, Array.Empty<string>);
        Assert.Equal(-32700, (await server.HandleLineAsync("{not json"))!["error"]!["code"]!.GetValue<int>());
        Assert.Equal(-32601, (await Call(server, "resources/list"))["error"]!["code"]!.GetValue<int>());
        Assert.Equal(-32602, (await Call(server, "tools/call", Tool("get_recording", new JsonObject())))["error"]!["code"]!.GetValue<int>());
        var notProject = await Call(server, "tools/call", Tool("get_recording", new JsonObject { ["path"] = Path.Combine(_dir.Path, "x.txt") }));
        Assert.Equal(-32602, notProject["error"]!["code"]!.GetValue<int>());

        // The stdio loop answers one line per request and nothing for notifications.
        var input = new StringReader("{\"jsonrpc\":\"2.0\",\"id\":7,\"method\":\"ping\"}\n{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}\n");
        var output = new StringWriter();
        await server.RunAsync(input, output);
        var lines = output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(7, JsonNode.Parse(Assert.Single(lines))!["id"]!.GetValue<int>());
    }
}
