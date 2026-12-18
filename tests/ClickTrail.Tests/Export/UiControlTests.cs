using System.Text.Json.Nodes;
using ClickTrail.Export.Ai;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>
/// The tools that let an assistant operate the computer: only offered when allowed, guarded, and refusing what they
/// must refuse. A fake controller stands in for the real one, so tests never move the real mouse or type.
/// </summary>
public sealed class UiControlTests : IDisposable
{
    private readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    private sealed class FakeUi : IUiControl
    {
        public readonly List<string> Actions = new();
        public bool Stopped { get; set; }
        public bool PasswordFocused;
        private void Check() { if (Stopped) throw new UiControlStoppedException(); }
        public IReadOnlyList<UiWindow> Windows() { Check(); return new[] { new UiWindow("Report - Editor", "editor", 0, 0, 800, 600) }; }
        public IReadOnlyList<UiElementFound> Find(string? window, string? name, string? type, int max)
        {
            Check();
            Actions.Add($"find {window}|{name}|{type}|{max}");
            var all = new[]
            {
                new UiElementFound("Save", "button", "save", 100, 200, 80, 30, true),
                new UiElementFound("Save as", "button", "saveas", 200, 200, 80, 30, false),
            };
            return all.Where(e => name is null || e.Name!.Contains(name, StringComparison.OrdinalIgnoreCase)).Take(max).ToList();
        }
        public bool Focus(string window) { Check(); Actions.Add("focus " + window); return window == "Report"; }
        public void Click(int x, int y, string button, bool twice) { Check(); Actions.Add($"click {x},{y} {button} {twice}"); }
        public void Move(int x, int y) { Check(); Actions.Add($"move {x},{y}"); }
        public void Drag(IReadOnlyList<(int X, int Y)> points, string button, bool smooth, double? seconds)
        {
            Check();
            Actions.Add($"drag {string.Join(" ", points.Select(p => $"{p.X},{p.Y}"))} {button} {smooth} {seconds?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "-"}");
        }
        public void Type(string text)
        {
            Check();
            if (PasswordFocused) throw new InvalidOperationException("The focused field is a password field.");
            Actions.Add("type " + text);
        }
        public void Keys(string keys) { Check(); Actions.Add("keys " + keys); }
        public void Scroll(int x, int y, int notches) { Check(); Actions.Add($"scroll {notches}"); }
        public byte[] Screenshot(string? window) { Check(); return new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G' }; }
        public void Launch(string target, string? arguments) { Check(); Actions.Add("launch " + target); }
    }

    private static async Task<JsonObject> Call(McpServer server, string tool, JsonObject args)
    {
        var request = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = "tools/call", ["params"] = new JsonObject { ["name"] = tool, ["arguments"] = args } };
        var response = (await server.HandleLineAsync(request.ToJsonString()))!;
        return (response["result"] ?? response["error"])!.AsObject();
    }

    private static string TextOf(JsonObject r) => r["content"]?[0]?["text"]?.GetValue<string>() ?? r["message"]!.GetValue<string>();

    private static async Task<List<string>> ToolNames(McpServer server) =>
        (await server.HandleLineAsync("""{"jsonrpc":"2.0","id":1,"method":"tools/list"}"""))!["result"]!["tools"]!.AsArray()
            .Select(t => t!["name"]!.GetValue<string>()).ToList();

    [Fact]
    public async Task Control_tools_exist_only_when_the_user_allowed_them()
    {
        var plain = new McpServer(null, Array.Empty<string>);
        Assert.DoesNotContain(await ToolNames(plain), n => n.StartsWith("ui_", StringComparison.Ordinal));
        Assert.Contains("--allow-ui-control", TextOf(await Call(plain, "ui_click", new JsonObject { ["x"] = 5, ["y"] = 5 })));

        var allowed = new McpServer(null, Array.Empty<string>, ui: new FakeUi());
        var names = await ToolNames(allowed);
        foreach (var n in new[] { "ui_list_windows", "ui_find", "ui_focus", "ui_click", "ui_type", "ui_keys", "ui_scroll", "ui_screenshot", "ui_launch", "ui_wait" })
            Assert.Contains(n, names);
        Assert.DoesNotContain("start_recording", names);   // only when the recorder can be reached
        var withRecorder = new McpServer(null, Array.Empty<string>, ui: new FakeUi(), runRecorder: (_, _) => Task.FromResult(0));
        Assert.Contains("stop_recording", await ToolNames(withRecorder));
    }

    [Fact]
    public async Task Elements_are_found_and_clicked_by_name()
    {
        var ui = new FakeUi();
        var server = new McpServer(null, Array.Empty<string>, ui: ui);
        var found = JsonNode.Parse(TextOf(await Call(server, "ui_find", new JsonObject { ["name"] = "save", ["type"] = "button" })))!.AsArray();
        Assert.Equal(2, found.Count);
        Assert.Equal(140, found[0]!["x"]!.GetValue<int>());   // the middle of the element
        Assert.Equal(215, found[0]!["y"]!.GetValue<int>());

        var clicked = TextOf(await Call(server, "ui_click", new JsonObject { ["name"] = "Save", ["window"] = "Report" }));
        Assert.Contains("Clicked \"Save\"", clicked);
        Assert.Contains("click 140,215 left False", ui.Actions);   // the enabled one, not the disabled "Save as"

        await Call(server, "ui_click", new JsonObject { ["x"] = 300, ["y"] = 400, ["button"] = "right", ["double"] = true });
        Assert.Contains("click 300,400 right True", ui.Actions);
        await Call(server, "ui_type", new JsonObject { ["text"] = "Quarterly report" });
        await Call(server, "ui_keys", new JsonObject { ["keys"] = "Ctrl+S" });
        Assert.Contains("type Quarterly report", ui.Actions);
        Assert.Contains("keys Ctrl+S", ui.Actions);
        Assert.Contains("No window", TextOf(await Call(server, "ui_focus", new JsonObject { ["window"] = "Missing" })));
        Assert.Contains("ui_find", TextOf(await Call(server, "ui_click", new JsonObject { ["name"] = "Nothing like this" })));
    }

    [Fact]
    public async Task The_pointer_can_point_at_things_and_draw_strokes_point_by_point()
    {
        var ui = new FakeUi();
        var server = new McpServer(null, Array.Empty<string>, ui: ui);
        Assert.Contains("ui_drag", await ToolNames(server));
        Assert.Equal("Moved.", TextOf(await Call(server, "ui_move", new JsonObject { ["x"] = 640, ["y"] = 360 })));
        Assert.Contains("move 640,360", ui.Actions);

        // A circle for a painting program: points around it, drawn as a smooth curve in two and a half seconds.
        var circle = new JsonArray();
        for (int i = 0; i <= 24; i++) circle.Add(new JsonArray(500 + Math.Round(100 * Math.Cos(i * Math.PI / 12)), 400 + Math.Round(100 * Math.Sin(i * Math.PI / 12))));
        var done = TextOf(await Call(server, "ui_drag", new JsonObject { ["points"] = circle, ["smooth"] = true, ["seconds"] = 2.5 }));
        Assert.Contains("Dragged through 25 points", done);
        Assert.StartsWith("drag 600,400 597,426 ", ui.Actions[^1]);
        Assert.EndsWith(" 600,400 left True 2.5", ui.Actions[^1]);

        await Call(server, "ui_drag", new JsonObject { ["points"] = new JsonArray(new JsonArray(10, 20), new JsonArray(300, 220)), ["button"] = "right" });
        Assert.Equal("drag 10,20 300,220 right False -", ui.Actions[^1]);

        int before = ui.Actions.Count;
        Assert.Contains("2 to 2000", TextOf(await Call(server, "ui_drag", new JsonObject { ["points"] = new JsonArray(new JsonArray(1, 2)) })));
        Assert.Contains("[x, y]", TextOf(await Call(server, "ui_drag", new JsonObject { ["points"] = new JsonArray(new JsonArray(1, 2), new JsonArray("a", 2)) })));
        Assert.Contains("0.2 to 30", TextOf(await Call(server, "ui_drag", new JsonObject { ["points"] = new JsonArray(new JsonArray(1, 2), new JsonArray(3, 4)), ["seconds"] = 90 })));
        Assert.Equal(before, ui.Actions.Count);
    }

    [Fact]
    public async Task Passwords_private_screens_and_a_user_who_takes_over_are_respected()
    {
        var ui = new FakeUi { PasswordFocused = true };
        var server = new McpServer(null, Array.Empty<string>, ui: ui);
        var typed = await Call(server, "ui_type", new JsonObject { ["text"] = "secret" });
        Assert.True(typed["isError"]!.GetValue<bool>());
        Assert.Contains("password", TextOf(typed));
        Assert.DoesNotContain(ui.Actions, a => a.StartsWith("type", StringComparison.Ordinal));

        // No way to check a screenshot for private information here: it is not sent.
        var shot = await Call(server, "ui_screenshot", new JsonObject());
        Assert.True(shot["isError"]!.GetValue<bool>());
        Assert.Contains("ui_find", TextOf(shot));

        ui.Stopped = true;
        var after = await Call(server, "ui_keys", new JsonObject { ["keys"] = "Enter" });
        Assert.True(after["isError"]!.GetValue<bool>());
        Assert.Contains("top-left corner", TextOf(after));
    }

    [Fact]
    public async Task Recording_is_started_and_stopped_through_clicktrail()
    {
        var calls = new List<string>();
        var output = Path.Combine(_dir.Path, "Demo.ctrail");
        var server = new McpServer(null, Array.Empty<string>, ui: new FakeUi(), runRecorder: (a, _) =>
        {
            calls.Add(string.Join(" ", a));
            if (a[0] == "/stop") File.WriteAllText(a[2], "saved");
            return Task.FromResult(0);
        });
        Assert.Contains("Recording", TextOf(await Call(server, "start_recording", new JsonObject())));
        Assert.Contains("draft_video", TextOf(await Call(server, "stop_recording", new JsonObject { ["output"] = output })));
        Assert.Equal(new[] { "/start /gui 0", "/stop /output " + output }, calls);
        Assert.Contains("already exists", TextOf(await Call(server, "stop_recording", new JsonObject { ["output"] = output })));
        Assert.Contains(".ctrail", TextOf(await Call(server, "stop_recording", new JsonObject { ["output"] = Path.Combine(_dir.Path, "x.mp4") })));
    }

    [Fact]
    public void The_real_controller_lists_windows_without_acting()
    {
        // Read-only: nothing is clicked or typed, and no banner appears.
        using var real = new ClickTrail.Windows.UiController();
        var windows = real.Windows();
        Assert.All(windows, w => Assert.False(string.IsNullOrEmpty(w.Title)));
        Assert.False(real.Stopped);
    }
}
