using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using ClickTrail.Core.Privacy;
using ClickTrail.Core.Text;

namespace ClickTrail.Export.Ai;

/// <summary>
/// A Model Context Protocol server over standard input and output (one JSON-RPC message per line), started with
/// <c>ClickTrail.exe mcp</c>. AI assistants can list, read and search saved ClickTrail projects and fetch screenshots, and (when a video studio is
/// given) write narrated videos and whole playlists for ClickTrail to render. Recordings are only read. Private
/// information is enforced away before anything reaches the assistant: texts are masked, and a screenshot is only handed
/// out after its text was read on this computer and nothing private was found. Videos are only written where the
/// assistant asks, as .mp4 or .wav, and never over an existing file unless it says so.
/// </summary>
public sealed class McpServer
{
    public const string ProtocolVersion = "2025-06-18";
    private readonly ITextRecognizer? _ocr;
    private readonly Func<IEnumerable<string>> _knownProjects;
    private readonly IReadOnlyList<string> _customTerms;
    private readonly bool _allowUncheckedScreenshots;
    private readonly string _version;
    private readonly VideoStudio? _studio;
    private readonly Func<IReadOnlyList<Core.Video.Persona>> _personas;
    private readonly string? _templateFolder;
    private readonly Func<IReadOnlyList<Core.Video.VideoTemplate>> _templates;

    /// <param name="knownProjects">Projects the user worked with recently (the Open menu's list).</param>
    /// <param name="allowUncheckedScreenshots">Hand out screenshots even when their text cannot be read on this computer.</param>
    public McpServer(ITextRecognizer? ocr, Func<IEnumerable<string>> knownProjects, IReadOnlyList<string>? customTerms = null,
        bool allowUncheckedScreenshots = false, string version = "2.0.0", VideoStudio? studio = null,
        Func<IReadOnlyList<Core.Video.Persona>>? personas = null, string? templateFolder = null)
    {
        _studio = studio;
        _templateFolder = templateFolder;
        _templates = () => Core.Video.VideoTemplates.BuiltIn.Concat(_templateFolder is null ? Array.Empty<Core.Video.VideoTemplate>()
            : Core.Video.VideoTemplates.Load(_templateFolder)).ToList();
        _personas = personas ?? (() => Core.Video.Personas.BuiltIn);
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
                           "for the steps (JSON, schema " + StepsJson.Schema + "). Private information is shown as [hidden]. " +
                           "To make narrated tutorial videos or a whole playlist, read get_video_guide first, then render_video or render_playlist.",
    };

    private JsonArray Tools()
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
        var tools = new JsonArray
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
            new JsonObject
            {
                ["name"] = "read_screen_text",
                ["description"] = "Returns the text visible in one step's screenshot (read on this computer; private information shown as [hidden]), " +
                                  "for example the code in an editor, so it can be explained in a video.",
                ["inputSchema"] = Schema(("path", "string", "Path of the .ctrail project.", true), ("step", "integer", "Step number (1 = first).", true)),
            },
            new JsonObject
            {
                ["name"] = "get_video_guide",
                ["description"] = "How to write videos and playlists for ClickTrail: the workflow, the JSON format (clicktrail.video.v1 and " +
                                  "clicktrail.playlist.v1), scene recipes, presenter personas, the voices on this computer and an example. Read it first.",
                ["inputSchema"] = Schema(("persona", "string", "Optional persona id to mark as chosen.", false)),
            },
            new JsonObject
            {
                ["name"] = "list_personas",
                ["description"] = "Lists the presenter personas (id, name, summary, voice) for narration.",
                ["inputSchema"] = Schema(),
            },
            new JsonObject
            {
                ["name"] = "list_templates",
                ["description"] = "Lists the video templates (designs: background, colours, card layout and animation, captions, transitions, " +
                                  "opening, closing and section cards). Name one in a composition with \"template\": \"id\".",
                ["inputSchema"] = Schema(),
            },
            new JsonObject
            {
                ["name"] = "save_template",
                ["description"] = "Saves a new video template for the user (JSON: id, name, description, canvas, brand, intro, outro, section, " +
                                  "transition). Card text may use {title}, {description}, {series}, {part}, {next} and {channel}.",
                ["inputSchema"] = Schema(("template", "string", "The template as JSON.", true), ("overwrite", "boolean", "Replace a template with the same id.", false)),
            },
            new JsonObject
            {
                ["name"] = "list_voices",
                ["description"] = "Lists the voices that can speak narration on this computer.",
                ["inputSchema"] = Schema(),
            },
            new JsonObject
            {
                ["name"] = "draft_video",
                ["description"] = "Returns a ready-to-render video composition (clicktrail.video.v1) for a recording, in a persona's words: " +
                                  "title card, each step with zoom, pointer, ripple and caption, closing card. Improve its narration and add scenes.",
                ["inputSchema"] = Schema(("path", "string", "Path of the .ctrail project.", true), ("persona", "string", "Persona id (list_personas).", false),
                    ("voice", "string", "Voice name (list_voices).", false)),
            },
            new JsonObject
            {
                ["name"] = "render_video",
                ["description"] = "Renders a video composition (clicktrail.video.v1) to an .mp4 (with chapters, subtitles, description times and the " +
                                  "composition beside it) or its sound to a .wav. Returns the files, or the problems to fix.",
                ["inputSchema"] = Schema(("composition", "string", "The composition as JSON.", true), ("output", "string", "Full path of the .mp4 or .wav to write.", true),
                    ("overwrite", "boolean", "Replace an existing file.", false)),
            },
            new JsonObject
            {
                ["name"] = "render_playlist",
                ["description"] = "Renders every video of a playlist (clicktrail.playlist.v1) into a folder: numbered MP4s with chapters and subtitles, " +
                                  "thumbnails, descriptions ready to paste, and playlist.md. Long playlists take a while.",
                ["inputSchema"] = Schema(("playlist", "string", "The playlist as JSON.", true), ("folder", "string", "Full path of the folder to save into.", true),
                    ("overwrite", "boolean", "Replace existing files.", false)),
            },
        };
        // Video tools only when this server can make videos.
        if (_studio is null)
            foreach (var t in tools.Where(t => t!["name"]!.GetValue<string>() is not ("list_recordings" or "get_recording" or "search_steps"
                                                   or "get_step_screenshot" or "read_screen_text")).ToList())
                tools.Remove(t);
        return tools;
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
                "read_screen_text" => await ReadScreenTextAsync(Required(args, "path"), RequiredInt(args, "step"), ct).ConfigureAwait(false),
                "get_video_guide" => Text(VideoAuthoring.Guide(_personas(), _studio?.Voices ?? Array.Empty<string>(),
                    Core.Video.Personas.Find(Optional(args, "persona"), _personas()), _templates())),
                "list_personas" => Text(JsonSerializer.Serialize(_personas().Select(p => new { p.Id, p.Name, p.Summary, p.Voice }), Indented)),
                "list_voices" => Text(JsonSerializer.Serialize(_studio?.Voices ?? Array.Empty<string>(), Indented)),
                "list_templates" => Text(JsonSerializer.Serialize(_templates().Select(t => new { t.Id, t.Name, t.Description }), Indented)),
                "save_template" => SaveTemplate(JsonArgument(args, "template"), Flag(args, "overwrite")),
                "draft_video" => DraftVideo(Required(args, "path"), Optional(args, "persona"), Optional(args, "voice")),
                "render_video" => await RenderVideoAsync(JsonArgument(args, "composition"), Required(args, "output"), Flag(args, "overwrite"), ct).ConfigureAwait(false),
                "render_playlist" => await RenderPlaylistAsync(JsonArgument(args, "playlist"), Required(args, "folder"), Flag(args, "overwrite"), ct).ConfigureAwait(false),
                _ => throw new ArgumentException("Unknown tool: " + name),
            };
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or ExportException)
        {
            return ToolError(ex.Message);
        }
    }

    /// <summary>A JSON argument given either as a JSON object or as a string holding JSON.</summary>
    private static string JsonArgument(JsonObject args, string name) => args[name] switch
    {
        JsonObject o => o.ToJsonString(),
        JsonValue v when v.TryGetValue<string>(out var s) && s.Length > 0 => s,
        _ => throw new ArgumentException($"\"{name}\" is required (a JSON object)."),
    };

    private static bool Flag(JsonObject args, string name) => args[name] is JsonValue v && v.TryGetValue<bool>(out var b) && b;

    private VideoStudio Studio => _studio ?? throw new ArgumentException("Videos cannot be made by this server.");

    private JsonObject SaveTemplate(string json, bool overwrite)
    {
        if (_studio is null || _templateFolder is null) throw new ArgumentException("Templates cannot be saved by this server.");
        var template = JsonSerializer.Deserialize<Core.Video.VideoTemplate>(json, Core.Video.VideoComposition.Json)
                       ?? throw new ArgumentException("The template is empty.");
        if (string.IsNullOrWhiteSpace(template.Name)) template.Name = template.Id;
        return Text("Saved " + Core.Video.VideoTemplates.Save(template, _templateFolder, overwrite) +
                    ". Use it with \"template\": \"" + template.Id + "\".");
    }

    private JsonObject DraftVideo(string path, string? persona, string? voice)
    {
        using var doc = ProjectFile.Open(CheckedProject(path));
        var session = doc.Session.ForExport();
        var chosen = Core.Video.Personas.Find(persona, _personas()) ?? (persona is null ? Core.Video.Personas.Default
            : throw new ArgumentException("Unknown persona: " + persona + ". Use list_personas."));
        var composition = Core.Video.Composer.Draft(session, s => doc.ScreenshotSize(s.Number), chosen, null,
            voice ?? (chosen.Voice is { } v && (_studio?.Voices.Contains(v) ?? false) ? v : null));
        composition.Recording = Path.GetFullPath(path);
        composition.Title = StepsJson.Mask(composition.Title ?? "", _customTerms);
        foreach (var s in composition.Scenes)
        {
            if (s.Narration is { } n) s.Narration = StepsJson.Mask(n, _customTerms);
            if (s.Caption is { } c) s.Caption = StepsJson.Mask(c, _customTerms);
            if (s.Title is { } t) s.Title = StepsJson.Mask(t, _customTerms);
            if (s.Subtitle is { } st) s.Subtitle = StepsJson.Mask(st, _customTerms);
            foreach (var o in s.Overlays) if (o.Text is { } ot) o.Text = StepsJson.Mask(ot, _customTerms);
        }
        return Text(composition.ToJson());
    }

    private async Task<JsonObject> RenderVideoAsync(string json, string output, bool overwrite, CancellationToken ct)
    {
        var composition = Core.Video.VideoComposition.FromJson(json);
        var problems = composition.Validate().ToList();
        if (problems.Count > 0) return ToolError("Fix these and render again:\n• " + string.Join("\n• ", problems));
        var result = await Studio.RenderVideoAsync(composition, CheckedOutput(output), overwrite, null, ct).ConfigureAwait(false);
        var stem = Path.Combine(Path.GetDirectoryName(result.OutputPath)!, Path.GetFileNameWithoutExtension(result.OutputPath));
        var extras = new[] { ".chapters.vtt", ".srt", ".chapters.txt", ".video.json" }.Select(e => stem + e).Where(File.Exists);
        return Text("Saved " + result.OutputPath + string.Concat(extras.Select(e => "\n" + e)));
    }

    private async Task<JsonObject> RenderPlaylistAsync(string json, string folder, bool overwrite, CancellationToken ct)
    {
        var playlist = Core.Video.VideoPlaylist.FromJson(json);
        var problems = playlist.Validate().ToList();
        if (problems.Count > 0) return ToolError("Fix these and render again:\n• " + string.Join("\n• ", problems));
        if (!Path.IsPathFullyQualified(folder)) throw new ArgumentException("\"folder\" must be a full path.");
        var made = await Studio.RenderPlaylistAsync(playlist, folder, overwrite, null, ct).ConfigureAwait(false);
        return Text($"Saved {made.Count} videos in {Path.GetFullPath(folder)}:\n" +
                    string.Join("\n", made.Select(v => $"{v.Number}. {v.Title}: {v.Video}")) + "\n" + Path.Combine(Path.GetFullPath(folder), "playlist.md"));
    }

    private static string CheckedOutput(string output)
    {
        if (!Path.IsPathFullyQualified(output)) throw new ArgumentException("\"output\" must be a full path.");
        var ext = Path.GetExtension(output).ToLowerInvariant();
        if (ext is not (".mp4" or ".wav")) throw new ArgumentException("\"output\" must end in .mp4 or .wav.");
        if (Path.GetDirectoryName(output) is not { } dir || !Directory.Exists(dir)) throw new ArgumentException("The folder for \"output\" does not exist.");
        return output;
    }

    private async Task<JsonObject> ReadScreenTextAsync(string path, int step, CancellationToken ct)
    {
        if (_ocr is not { IsAvailable: true }) return ToolError("Text cannot be read from screenshots on this computer.");
        byte[]? png;
        using (var doc = ProjectFile.Open(CheckedProject(path)))
        {
            if (step < 1 || step > doc.Session.Steps.Count) return ToolError($"Step {step} does not exist; the recording has {doc.Session.Steps.Count} steps.");
            png = doc.ReadScreenshot(step);
        }
        if (png is null) return ToolError($"Step {step} has no screenshot.");
        var temp = Path.Combine(Path.GetTempPath(), "ClickTrail-mcp-" + Guid.NewGuid().ToString("N") + ".png");
        try
        {
            await File.WriteAllBytesAsync(temp, png, ct).ConfigureAwait(false);
            var lines = await _ocr.RecognizeAsync(temp, ct).ConfigureAwait(false);
            var text = string.Join("\n", lines.Select(l => string.Join(" ", l.Words.Select(w => w.Text))));
            return Text(StepsJson.Mask(text, _customTerms));
        }
        finally
        {
            try { File.Delete(temp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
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
