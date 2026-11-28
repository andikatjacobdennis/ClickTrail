using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using ClickTrail.Core.Privacy;
using ClickTrail.Core.Text;

namespace ClickTrail.Export.Ai;

/// <summary>
/// A Model Context Protocol server over standard input and output (one JSON-RPC message per line), started with
/// <c>ClickTrail.exe mcp</c>. AI assistants can list, read and search saved ClickTrail projects and fetch screenshots.
/// It only reads files. Private information is enforced away before anything reaches the assistant: texts are masked,
/// and a screenshot is only handed out after its text was read on this computer and nothing private was found.
/// </summary>
public sealed class McpServer
{
    public const string ProtocolVersion = "2025-06-18";
    private readonly ITextRecognizer? _ocr;
    private readonly Func<IEnumerable<string>> _knownProjects;
    private readonly IReadOnlyList<string> _customTerms;
    private readonly bool _allowUncheckedScreenshots;
    private readonly string _version;

    /// <param name="knownProjects">Projects the user worked with recently (the Open menu's list).</param>
    /// <param name="allowUncheckedScreenshots">Hand out screenshots even when their text cannot be read on this computer.</param>
    public McpServer(ITextRecognizer? ocr, Func<IEnumerable<string>> knownProjects, IReadOnlyList<string>? customTerms = null,
        bool allowUncheckedScreenshots = false, string version = "2.0.0")
    {
        _ocr = ocr;
        _knownProjects = knownProjects;
        _customTerms = customTerms ?? Array.Empty<string>();
        _allowUncheckedScreenshots = allowUncheckedScreenshots;
        _version = version;
    }

    /// <summary>Serves until the input ends.</summary>
    public async Task RunAsync(TextReader input, TextWriter output, CancellationToken ct = default)
    {
        while (await input.ReadLineAsync(ct).ConfigureAwait(false) is { } line)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            var response = await HandleLineAsync(line, ct).ConfigureAwait(false);
            if (response is null) continue;
            await output.WriteLineAsync(response.ToJsonString()).ConfigureAwait(false);
            await output.FlushAsync(ct).ConfigureAwait(false);
        }
    }

    /// <summary>Handles one message; null for notifications (no reply).</summary>
    public async Task<JsonObject?> HandleLineAsync(string line, CancellationToken ct = default)
    {
        JsonNode? message;
        try { message = JsonNode.Parse(line); }
        catch (JsonException) { return Error(null, -32700, "Parse error"); }
        if (message is not JsonObject request) return Error(null, -32600, "Invalid request");
        var id = request["id"]?.DeepClone();
        var method = request["method"]?.GetValue<string>();
        bool isNotification = !request.ContainsKey("id");
        if (method is null) return isNotification ? null : Error(id, -32600, "Invalid request");
        try
        {
            JsonNode? result = method switch
            {
                "initialize" => Initialize(request["params"] as JsonObject),
                "ping" => new JsonObject(),
                "tools/list" => new JsonObject { ["tools"] = Tools() },
                "tools/call" => await CallToolAsync(request["params"] as JsonObject, ct).ConfigureAwait(false),
                _ when method.StartsWith("notifications/", StringComparison.Ordinal) => null,
                _ => throw new MethodNotFound(method),
            };
            if (isNotification) return null;
            return new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = result ?? new JsonObject() };
        }
        catch (MethodNotFound)
        {
            return isNotification ? null : Error(id, -32601, "Method not found: " + method);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or FormatException)
        {
            return isNotification ? null : Error(id, -32602, ex.Message);
        }
    }

    private sealed class MethodNotFound(string method) : Exception(method);

    private static JsonObject Error(JsonNode? id, int code, string message) =>
        new() { ["jsonrpc"] = "2.0", ["id"] = id, ["error"] = new JsonObject { ["code"] = code, ["message"] = message } };

    private JsonObject Initialize(JsonObject? p) => new()
    {
        ["protocolVersion"] = p?["protocolVersion"]?.GetValue<string>() ?? ProtocolVersion,
        ["capabilities"] = new JsonObject { ["tools"] = new JsonObject { ["listChanged"] = false } },
        ["serverInfo"] = new JsonObject { ["name"] = "clicktrail", ["version"] = _version },
        ["instructions"] = "ClickTrail step-by-step guides recorded on this computer. Use list_recordings first, then get_recording " +
                           "for the steps (JSON, schema " + StepsJson.Schema + "). Private information is shown as [hidden].",
    };

    private static JsonArray Tools()
    {
        static JsonObject Schema(params (string Name, string Type, string Description, bool Required)[] props)
        {
            var properties = new JsonObject();
            var required = new JsonArray();
            foreach (var (name, type, description, req) in props)
            {
                properties[name] = new JsonObject { ["type"] = type, ["description"] = description };
                if (req) required.Add(name);
            }
            return new JsonObject { ["type"] = "object", ["properties"] = properties, ["required"] = required };
        }
        return new JsonArray
        {
            new JsonObject
            {
                ["name"] = "list_recordings",
                ["description"] = "Lists ClickTrail projects (.ctrail): the recently used ones, plus those in a folder if given.",
                ["inputSchema"] = Schema(("folder", "string", "Optional folder to look in (subfolders included).", false)),
            },
            new JsonObject
            {
                ["name"] = "get_recording",
                ["description"] = "Returns one recording's steps as JSON (schema " + StepsJson.Schema + ") or as Markdown text.",
                ["inputSchema"] = Schema(("path", "string", "Path of the .ctrail project.", true),
                    ("format", "string", "\"json\" (default) or \"markdown\".", false)),
            },
            new JsonObject
            {
                ["name"] = "search_steps",
                ["description"] = "Finds steps whose text contains all the words of a query, across the listed recordings.",
                ["inputSchema"] = Schema(("query", "string", "Words to look for.", true), ("folder", "string", "Optional folder to search too.", false)),
            },
            new JsonObject
            {
                ["name"] = "get_step_screenshot",
                ["description"] = "Returns the screenshot of one step as a PNG image, after checking it for private information.",
                ["inputSchema"] = Schema(("path", "string", "Path of the .ctrail project.", true), ("step", "integer", "Step number (1 = first).", true)),
            },
        };
    }

    private async Task<JsonObject> CallToolAsync(JsonObject? p, CancellationToken ct)
    {
        var name = p?["name"]?.GetValue<string>() ?? throw new ArgumentException("The tool name is missing.");
        var args = p["arguments"] as JsonObject ?? new JsonObject();
        try
        {
            return name switch
            {
                "list_recordings" => Text(JsonSerializer.Serialize(ListRecordings(Optional(args, "folder")), Indented)),
                "get_recording" => GetRecording(Required(args, "path"), Optional(args, "format")),
                "search_steps" => Text(JsonSerializer.Serialize(Search(Required(args, "query"), Optional(args, "folder")), Indented)),
                "get_step_screenshot" => await GetScreenshotAsync(Required(args, "path"), RequiredInt(args, "step"), ct).ConfigureAwait(false),
                _ => throw new ArgumentException("Unknown tool: " + name),
            };
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException)
        {
            return ToolError(ex.Message);
        }
    }

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private static string Required(JsonObject args, string name) =>
        args[name]?.GetValue<string>() is { Length: > 0 } v ? v : throw new ArgumentException($"\"{name}\" is required.");

    private static string? Optional(JsonObject args, string name) => args[name]?.GetValue<string>() is { Length: > 0 } v ? v : null;

    private static int RequiredInt(JsonObject args, string name) => args[name] switch
    {
        JsonValue v when v.TryGetValue<int>(out var i) => i,
        JsonValue v when v.TryGetValue<string>(out var s) && int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var j) => j,
        _ => throw new ArgumentException($"\"{name}\" must be a whole number."),
    };

    private static JsonObject Text(string text) =>
        new() { ["content"] = new JsonArray { new JsonObject { ["type"] = "text", ["text"] = text } } };

    private static JsonObject ToolError(string text) =>
        new() { ["content"] = new JsonArray { new JsonObject { ["type"] = "text", ["text"] = text } }, ["isError"] = true };

    public sealed record RecordingEntry(string Path, string Title, int Steps, string Recorded);
    public sealed record SearchHit(string Path, string Title, int Step, string Heading);

    private IEnumerable<string> Projects(string? folder)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in _knownProjects())
            if (p.EndsWith(ProjectFile.Extension, StringComparison.OrdinalIgnoreCase) && File.Exists(p) && seen.Add(Path.GetFullPath(p)))
                yield return Path.GetFullPath(p);
        if (folder is null) yield break;
        if (!Directory.Exists(folder)) throw new ArgumentException("The folder does not exist: " + folder);
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MaxRecursionDepth = 6 };
        foreach (var p in Directory.EnumerateFiles(folder, "*" + ProjectFile.Extension, options).Take(GuideIndex.MaxGuides))
            if (seen.Add(Path.GetFullPath(p))) yield return Path.GetFullPath(p);
    }

    private List<RecordingEntry> ListRecordings(string? folder)
    {
        var list = new List<RecordingEntry>();
        foreach (var path in Projects(folder))
        {
            try
            {
                using var doc = ProjectFile.Open(path);
                list.Add(new RecordingEntry(path, StepsJson.Mask(doc.Session.DisplayTitle, _customTerms), doc.Session.Steps.Count,
                    doc.Session.StartedAt.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)));
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException) { }
        }
        return list;
    }

    private static string CheckedProject(string path)
    {
        if (!path.EndsWith(ProjectFile.Extension, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Only ClickTrail projects (" + ProjectFile.Extension + ") can be read.");
        if (!File.Exists(path)) throw new ArgumentException("The project does not exist: " + path);
        return path;
    }

    private JsonObject GetRecording(string path, string? format)
    {
        using var doc = ProjectFile.Open(CheckedProject(path));
        var session = doc.Session.ForExport();
        if (string.Equals(format, "markdown", StringComparison.OrdinalIgnoreCase))
            return Text(PromptPacks.Build(PromptPacks.All[0], session, _customTerms));
        return Text(StepsJson.Write(session, s => doc.HasScreenshot(s.Number) ? "get_step_screenshot step " + s.Number.ToString(CultureInfo.InvariantCulture) : null,
            maskPrivate: true, _customTerms));
    }

    private List<SearchHit> Search(string query, string? folder)
    {
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var hits = new List<SearchHit>();
        foreach (var path in Projects(folder))
        {
            try
            {
                using var doc = ProjectFile.Open(path);
                foreach (var s in doc.Session.Steps)
                {
                    var text = string.Join(" ", StepText.Heading(s), s.Description, s.Comment, s.WindowTitle, s.TargetName, s.ApplicationName);
                    if (words.All(w => text.Contains(w, StringComparison.CurrentCultureIgnoreCase)))
                        hits.Add(new SearchHit(path, StepsJson.Mask(doc.Session.DisplayTitle, _customTerms), s.Number, StepsJson.Mask(StepText.Heading(s), _customTerms)));
                    if (hits.Count >= 200) return hits;
                }
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException) { }
        }
        return hits;
    }

    private async Task<JsonObject> GetScreenshotAsync(string path, int step, CancellationToken ct)
    {
        byte[]? png;
        using (var doc = ProjectFile.Open(CheckedProject(path)))
        {
            if (step < 1 || step > doc.Session.Steps.Count) return ToolError($"Step {step} does not exist; the recording has {doc.Session.Steps.Count} steps.");
            png = doc.ReadScreenshot(step);
        }
        if (png is null) return ToolError($"Step {step} has no screenshot.");

        if (_ocr is not { IsAvailable: true })
        {
            if (!_allowUncheckedScreenshots)
                return ToolError("The screenshot was not sent: its text cannot be checked for private information on this computer. " +
                                 "Open the recording in ClickTrail, check it (Privacy → Check for private information), and start the " +
                                 "server with --allow-unchecked-screenshots if you still want screenshots to be sent.");
        }
        else
        {
            var temp = Path.Combine(Path.GetTempPath(), "ClickTrail-mcp-" + Guid.NewGuid().ToString("N") + ".png");
            try
            {
                await File.WriteAllBytesAsync(temp, png, ct).ConfigureAwait(false);
                var lines = await _ocr.RecognizeAsync(temp, ct).ConfigureAwait(false);
                var kinds = PrivacyScanner.FindInLines(lines, _customTerms).Select(f => SensitiveText.Describe(f.Kind)).Distinct().ToList();
                if (kinds.Count > 0)
                    return ToolError($"The screenshot of step {step} was not sent because it shows private information ({string.Join(", ", kinds)}). " +
                                     "Hide it in ClickTrail first (Privacy → Check for private information), save the project, and ask again.");
            }
            finally
            {
                try { File.Delete(temp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }
        return new JsonObject
        {
            ["content"] = new JsonArray { new JsonObject { ["type"] = "image", ["data"] = Convert.ToBase64String(png), ["mimeType"] = "image/png" } },
        };
    }
}
