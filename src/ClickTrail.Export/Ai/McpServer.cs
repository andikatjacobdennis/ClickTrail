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
/// assistant asks, as .mp4, .m4a or .wav, and never over an existing file unless it says so.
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
    private readonly IUiControl? _ui;
    private readonly Func<string[], CancellationToken, Task<int>>? _runRecorder;
    private readonly Func<IReadOnlyList<Core.Video.VideoTemplate>> _templates;

    /// <param name="knownProjects">Projects the user worked with recently (the Open menu's list).</param>
    /// <param name="allowUncheckedScreenshots">Hand out screenshots even when their text cannot be read on this computer.</param>
    public McpServer(ITextRecognizer? ocr, Func<IEnumerable<string>> knownProjects, IReadOnlyList<string>? customTerms = null,
        bool allowUncheckedScreenshots = false, string version = "2.1.0", VideoStudio? studio = null,
        Func<IReadOnlyList<Core.Video.Persona>>? personas = null, string? templateFolder = null,
        IUiControl? ui = null, Func<string[], CancellationToken, Task<int>>? runRecorder = null,
        Core.Settings.OrganizationPolicy? policy = null)
    {
        _policy = policy ?? Core.Settings.OrganizationPolicy.None;
        _ui = ui;
        _runRecorder = runRecorder;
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

    /// <summary>
    /// Serves until the input ends. Requests are answered one at a time, in order (two tools never operate the
    /// computer or render at once), but reading goes on meanwhile: a ping is answered at once, and a request the
    /// assistant cancels (notifications/cancelled) is stopped, or skipped if it has not begun. Requests read before
    /// the input ends are still answered.
    /// </summary>
    public async Task RunAsync(TextReader input, TextWriter output, CancellationToken ct = default)
    {
        using var writing = new SemaphoreSlim(1, 1);
        var calls = new System.Collections.Concurrent.ConcurrentDictionary<string, CancellationTokenSource>();
        var queue = System.Threading.Channels.Channel.CreateUnbounded<(string Line, string? Key, CancellationTokenSource Stop)>();

        async Task Write(JsonObject response)
        {
            await writing.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                await output.WriteLineAsync(response.ToJsonString()).ConfigureAwait(false);
                await output.FlushAsync(ct).ConfigureAwait(false);
            }
            finally { writing.Release(); }
        }

        var worker = Task.Run(async () =>
        {
            await foreach (var (line, key, stop) in queue.Reader.ReadAllAsync(CancellationToken.None).ConfigureAwait(false))
            {
                JsonObject? response = null;
                try
                {
                    if (!stop.IsCancellationRequested) response = await HandleLineAsync(line, stop.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    response = null;   // cancelled by the assistant: the protocol asks for no answer
                }
                finally
                {
                    if (key is not null) calls.TryRemove(key, out _);
                    stop.Dispose();
                }
                if (response is not null) await Write(response).ConfigureAwait(false);
            }
        }, CancellationToken.None);

        try
        {
            while (await input.ReadLineAsync(ct).ConfigureAwait(false) is { } line)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                JsonObject? request = null;
                try { request = JsonNode.Parse(line) as JsonObject; } catch (JsonException) { }
                var method = MethodOf(request);
                if (method == "notifications/cancelled")
                {
                    // "params" may be anything a client sends: only an object names a request to stop.
                    if ((request!["params"] as JsonObject)?["requestId"] is { } cancelled && calls.TryGetValue(cancelled.ToJsonString(), out var running))
                        try { running.Cancel(); } catch (ObjectDisposedException) { /* just finished */ }
                    continue;
                }
                if (method == "ping" && request!.ContainsKey("id"))
                {
                    await Write(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = request["id"]?.DeepClone(), ["result"] = new JsonObject() }).ConfigureAwait(false);
                    continue;
                }
                var key = request is not null && request.ContainsKey("id") ? request["id"]?.ToJsonString() ?? "null" : null;
                var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
                if (key is not null) calls[key] = stop;
                await queue.Writer.WriteAsync((line, key, stop), ct).ConfigureAwait(false);
            }
        }
        finally
        {
            queue.Writer.TryComplete();
            await worker.ConfigureAwait(false);
        }
    }

    /// <summary>The request's method, or null when there is none or it is not text.</summary>
    private static string? MethodOf(JsonObject? request) =>
        request?["method"] is JsonValue m && m.TryGetValue<string>(out var method) ? method : null;

    /// <summary>Handles one message; null for notifications (no reply).</summary>
    public async Task<JsonObject?> HandleLineAsync(string line, CancellationToken ct = default)
    {
        JsonNode? message;
        try { message = JsonNode.Parse(line); }
        catch (JsonException) { return Error(null, -32700, "Parse error"); }
        if (message is not JsonObject request) return Error(null, -32600, "Invalid request");
        var id = request["id"]?.DeepClone();
        var method = MethodOf(request);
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
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Anything else is answered too: one failed request never ends the server.
            return isNotification ? null : Error(id, -32603, "Internal error: " + ex.Message);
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
                                  "clicktrail.playlist.v1), scene recipes, presenter personas, the voices on this computer and an example. Read it first. " +
                                  "It lists more pages, each read with \"topic\".",
                ["inputSchema"] = Schema(("persona", "string", "Optional persona id to mark as chosen.", false),
                    ("topic", "string", "One page instead of the main guide: " + string.Join(", ", GuideTopics.All.Select(t => t.Id)) + ".", false)),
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
                                  "composition beside it), or its sound to an .m4a (for listening, with chapters) or a .wav. Returns the files, or the problems to fix. While an .mp4 " +
                                  "renders, <name>.so-far.mp4 beside it can be watched. Rendering again after a small change, or after a " +
                                  "render was stopped, draws only what changed or was not finished. Beside an .mp4 it also writes thumbnails, a " +
                                  "description to paste and <name>.publish.txt (checks against video sites' limits, card and end-screen times, credits, " +
                                  "captions too fast to read); the captions as .srt, styled .vtt, .ttml and a .transcript.txt; and each other " +
                                  "language's and the audio description's sound as .m4a (also inside the .mp4 as extra sound tracks); " +
                                  "the title, description, chapters and cover go inside the .mp4. A preset, a shape or a part to cut makes the " +
                                  "video for where it is going (a vertical short from a chapter, a square post, a 4K master).",
                ["inputSchema"] = Schema(("composition", "string", "The composition as JSON.", true), ("output", "string", "Full path of the .mp4, .m4a or .wav to write.", true),
                    ("overwrite", "boolean", "Replace an existing file.", false),
                    ("preset", "string", "long, short, square, portrait or master: size, shape and coding for where the video goes. high-contrast (plain black or white behind everything, bigger captions), slower (the voice at 85 %) and email (a short side of 720 at most, 18 MB at most) can be added to one: \"square+high-contrast\".", false),
                    ("megabytes", "number", "The most the file may take, in megabytes, such as 25: the picture is coded once more when it would be larger, as well as fits.", false),
                    ("shape", "string", "wide, square, portrait or vertical: the same video in another shape.", false),
                    ("chapter", "string", "Cut a vertical short from this chapter.", false),
                    ("first_scene", "integer", "Cut a vertical short from this scene (counted from 1)...", false),
                    ("last_scene", "integer", "...to this one.", false),
                    ("from", "number", "Cut a vertical short from this many seconds into the video...", false),
                    ("to", "number", "...to this many seconds.", false),
                    ("teaser", "number", "Make a teaser instead: this many seconds (1.5 to 8) of each chapter, with a title, music and a closing card.", false)),
            },
            new JsonObject
            {
                ["name"] = "compile_video",
                ["description"] = "Joins chapters or runs of scenes from several video compositions into one long video: a whole course from " +
                                  "its lessons, or each lesson's recap or interview chapter. The compilation (schema clicktrail.compile.v1): " +
                                  "{ title, titleCards (a card before each part, default true), sources: [{ video (a composition's .json), " +
                                  "chapters: [names] or scenes: \"3-7\", id (put before its chapter names), title }] }. The first video's look, " +
                                  "voice and music are used; pictures are found next to each video. Writes the .mp4 with its chapters, captions, " +
                                  "description and glossary beside it.",
                ["inputSchema"] = Schema(("compilation", "string", "The compilation as JSON, with each video's full path.", false),
                    ("compilation_file", "string", "Or the path of the compilation's .json (relative video paths are found next to it).", false),
                    ("output", "string", "Where to save the .mp4.", true),
                    ("overwrite", "boolean", "Replace the file if it exists.", false)),
            },
            new JsonObject
            {
                ["name"] = "check_video",
                ["description"] = "Checks a video composition before rendering, without rendering it: the problems to fix, its length, its pace " +
                                  "(pictures that stay still too long, a long intro, long silences, where a zoom or picture would win attention " +
                                  "back, words a minute against voice.wordsPerMinute), the opening (first words within 3 s, a change within 5 s), " +
                                  "plain language (long sentences, words with a plainer form, idioms), words written two ways, private details " +
                                  "(e-mail addresses, keys, card numbers, home folders) and how the text will read on a phone, from a few drawn " +
                                  "frames of each scene (too small, covered by a label or countdown, too faint, code made small by one long line), " +
                                  "code whose brackets or quotes do not pair up, moments when too much moves at once, and marks whose colours look " +
                                  "alike to people with colour blindness. Use it on every composition before render_video.",
                ["inputSchema"] = Schema(("composition", "string", "The composition as JSON.", true),
                    ("measure", "boolean", "Speak the narration to time it exactly (slower); otherwise it is timed from its words.", false),
                    ("build", "boolean", "Also build the C# code of code scenes with this computer's C# build tools (version 10 or newer), to find code that does not build (about 5 s a scene).", false),
                    ("page", "string", "Also write every check to this .html file, with a still and a time for each finding.", false)),
            },
            VideoFilesTool(),
            new JsonObject
            {
                ["name"] = "rough_cut",
                ["description"] = "Makes a first composition from a written script: one placeholder scene per paragraph, read in the video's " +
                                  "voice and timed by reading speed, a title card per heading (# Heading starts a chapter), and opening and " +
                                  "closing cards. Render it to hear the pace, then replace the placeholders with screens.",
                ["inputSchema"] = Schema(("script", "string", "The script: paragraphs separated by blank lines; # for headings.", true),
                    ("title", "string", "The video's title (else the first # heading).", false),
                    ("words_per_minute", "number", "Reading speed for timing the placeholders (150 when not given).", false)),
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
        if (_ui is not null) foreach (var t in UiTools()) tools.Add(t);
        return tools;
    }

    /// <summary>One tool for the commands that work on composition files: the command, then its options as on the command line.</summary>
    private static JsonObject VideoFilesTool()
    {
        var schema = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["command"] = new JsonObject { ["type"] = "string", ["description"] = "One of: " + VideoTools.AssistantCommandNames + "." },
                ["arguments"] = new JsonObject
                {
                    ["type"] = "array",
                    ["items"] = new JsonObject { ["type"] = "string" },
                    ["description"] = "What follows the command, one item each: full paths of files, and options such as \"--out\", \"C:/Videos/sheet.png\".",
                },
            },
            ["required"] = new JsonArray("command"),
        };
        return new JsonObject
        {
            ["name"] = "video_files",
            ["description"] = "Works on composition files (.json) themselves, and makes what goes with a video: titles, short clips, an article, slides, the player page, a course page, " +
                              "a copy in another language (\"words\" writes a file whose empty translations you fill in yourself, \"translate\" puts them in). " +
                              "Look at the contact sheet of a new composition before rendering it.\n" + VideoTools.AssistantHelp,
            ["inputSchema"] = schema,
        };
    }

    private async Task<JsonObject> VideoFilesAsync(JsonObject args, CancellationToken ct)
    {
        var command = Required(args, "command");
        if (!VideoTools.HasForAssistants(command))
            return ToolError(VideoTools.Has(command) ? $"\"{command}\" opens web pages, so it is left to the user: ClickTrail video {command} <file>." : $"Unknown command \"{command}\". Use one of: {VideoTools.AssistantCommandNames}.");
        var words = (args["arguments"] as JsonArray ?? new JsonArray()).Select(a => a?.ToString() ?? "").ToArray();
        // An assistant has no folder of its own to start from: every file and folder is named in full.
        for (int i = 0; i < words.Length; i++)
            if ((words[i].EndsWith(".json", StringComparison.OrdinalIgnoreCase) || i > 0 && words[i - 1] is "--out" or "--in") && !Path.IsPathFullyQualified(words[i]))
                return ToolError($"Give the full path of \"{words[i]}\".");
        var (text, code) = await Task.Run(() => new VideoTools(() => Studio) { Allows = _policy.AllowsFormat, Privacy = () => new Core.Settings.PrivacyOptions { CustomTerms = _customTerms } }.Run(command, words, null, ct), ct).ConfigureAwait(false);
        // What somebody said may hold what an assistant should not learn, like the words of a guide.
        if (command.Equals("transcribe", StringComparison.OrdinalIgnoreCase)) text = StepsJson.Mask(text, _customTerms);
        return code == 0 ? Text(text) : ToolError(text);
    }

    /// <summary>Tools that operate the computer: only when the user started the server with --allow-ui-control.</summary>
    private IEnumerable<JsonObject> UiTools()
    {
        static JsonObject Tool(string name, string description, JsonObject schema) =>
            new() { ["name"] = name, ["description"] = description, ["inputSchema"] = schema };
        static JsonObject Props(params (string Name, string Type, string Description, bool Required)[] props)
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
        const string Note = " The user can stop control at any time by moving the pointer to the top-left corner.";
        yield return Tool("ui_list_windows", "Lists the open windows (title, program, position and size)." + Note, Props());
        yield return Tool("ui_find", "Finds interface elements by name and/or type (button, edit, menuitem, tabitem, checkbox, listitem, hyperlink, " +
                                     "text, …) in a window (default: the one in front). Returns names, types and screen positions to click.",
            Props(("window", "string", "Part of the window's title.", false), ("name", "string", "Part of the element's name.", false),
                  ("type", "string", "Element type, e.g. button.", false), ("max", "integer", "Most results (default 25).", false)));
        yield return Tool("ui_focus", "Brings a window to the front." + Note, Props(("window", "string", "Part of the window's title.", true)));
        yield return Tool("ui_move", "Glides the pointer to a screen position the way a person's hand moves a mouse, without clicking: " +
                                     "to point at something while it is explained in a recorded demo." + Note,
            Props(("x", "integer", "Screen x.", true), ("y", "integer", "Screen y.", true)));
        var drag = Props(("button", "string", "left (default), right or middle.", false),
            ("smooth", "boolean", "Draw a smooth curve through the points (a few points make a circle or a wave) instead of straight lines.", false),
            ("seconds", "number", "How long the stroke takes, 0.2 to 30 (default: a calm hand's pace).", false));
        drag["properties"]!["points"] = new JsonObject
        {
            ["type"] = "array", ["minItems"] = 2, ["maxItems"] = 2000,
            ["description"] = "Screen positions [x, y] the pointer goes through with the button held, first to last.",
            ["items"] = new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "integer" }, ["minItems"] = 2, ["maxItems"] = 2 },
        };
        drag["required"]!.AsArray().Add("points");
        yield return Tool("ui_drag", "Presses the mouse button at the first point, moves through the others at a person's pace and lets go at " +
                                     "the last: draws in painting programs (a shape as many points, or a few points with smooth), drags " +
                                     "items, selects areas, resizes. While recording, the way it went is kept, so the video draws the " +
                                     "stroke as it was made." + Note, drag);
        yield return Tool("ui_click", "Glides to a screen position, or to the first element found by name (and window), and clicks there." + Note,
            Props(("x", "integer", "Screen x.", false), ("y", "integer", "Screen y.", false), ("name", "string", "Element name to click instead of x, y.", false),
                  ("window", "string", "Window title part, with name.", false), ("button", "string", "left (default), right or middle.", false),
                  ("double", "boolean", "Double-click.", false)));
        yield return Tool("ui_type", "Types text into the focused field (never into password fields)." + Note, Props(("text", "string", "The text.", true)));
        yield return Tool("ui_keys", "Presses a key or combination: Enter, Escape, Tab, Ctrl+S, Ctrl+Shift+P, Alt+F4, F5." + Note,
            Props(("keys", "string", "The keys.", true)));
        yield return Tool("ui_scroll", "Scrolls at a screen position (positive notches scroll up)." + Note,
            Props(("x", "integer", "Screen x.", true), ("y", "integer", "Screen y.", true), ("notches", "integer", "How far.", true)));
        yield return Tool("ui_screenshot", "Returns a PNG of the screen (or of a window), after checking it for private information on this computer.",
            Props(("window", "string", "Part of a window's title (default: the screen in front).", false)));
        yield return Tool("ui_launch", "Opens a program, document or web address (as if double-clicked)." + Note,
            Props(("target", "string", "Program name or path, document path, or web address.", true), ("arguments", "string", "Program arguments.", false)));
        yield return Tool("ui_wait", "Waits for the interface to settle (at most 10 seconds).", Props(("seconds", "number", "How long.", true)));
        if (_runRecorder is null) yield break;
        yield return Tool("start_recording", "Starts ClickTrail recording steps (hidden), so what you do next becomes a guide with screenshots, " +
                                             "ready for draft_video.", Props());
        yield return Tool("stop_recording", "Stops recording and saves the steps as a ClickTrail project.",
            Props(("output", "string", "Full path of the .ctrail file to save.", true)));
    }

    private async Task<JsonObject> CallToolAsync(JsonObject? p, CancellationToken ct)
    {
        var name = p?["name"]?.GetValue<string>() ?? throw new ArgumentException("The tool name is missing.");
        var args = p["arguments"] as JsonObject ?? new JsonObject();
        // An assistant makes its videos while someone works at the computer: their programs go first meanwhile.
        using var last = name is "render_video" or "render_playlist" or "compile_video" or "video_files" or "check_video" ? new Core.Video.LowPriority() : null;
        try
        {
            return name switch
            {
                "list_recordings" => Text(JsonSerializer.Serialize(ListRecordings(Optional(args, "folder")), Indented)),
                "get_recording" => GetRecording(Required(args, "path"), Optional(args, "format")),
                "search_steps" => Text(JsonSerializer.Serialize(Search(Required(args, "query"), Optional(args, "folder")), Indented)),
                "get_step_screenshot" => await GetScreenshotAsync(Required(args, "path"), RequiredInt(args, "step"), ct).ConfigureAwait(false),
                "read_screen_text" => await ReadScreenTextAsync(Required(args, "path"), RequiredInt(args, "step"), ct).ConfigureAwait(false),
                "get_video_guide" => Optional(args, "topic") is { } topic ? Text(GuideTopics.Read(topic)) : Text(VideoAuthoring.Guide(_personas(), _studio?.Voices ?? Array.Empty<string>(),
                    Core.Video.Personas.Find(Optional(args, "persona"), _personas()), _templates())),
                "list_personas" => Text(JsonSerializer.Serialize(_personas().Select(p => new { p.Id, p.Name, p.Summary, p.Voice }), Indented)),
                "list_voices" => Text(JsonSerializer.Serialize(_studio?.Voices ?? Array.Empty<string>(), Indented)),
                "list_templates" => Text(JsonSerializer.Serialize(_templates().Select(t => new { t.Id, t.Name, t.Description }), Indented)),
                "save_template" => SaveTemplate(JsonArgument(args, "template"), Flag(args, "overwrite")),
                "ui_list_windows" => Text(JsonSerializer.Serialize(Ui.Windows().Select(w => w with { Title = StepsJson.Mask(w.Title, _customTerms) }), Indented)),
                "ui_find" => Text(JsonSerializer.Serialize(Ui.Find(Optional(args, "window"), Optional(args, "name"), Optional(args, "type"), OptionalInt(args, "max") ?? 25)
                    .Select(e => new { name = e.Name is null ? null : StepsJson.Mask(e.Name, _customTerms), e.Type, e.Id, x = e.CenterX, y = e.CenterY, e.Width, e.Height, e.Enabled }), Indented)),
                "ui_focus" => Text(Ui.Focus(Required(args, "window")) ? "The window is in front." : "No window's title contains that text; see ui_list_windows."),
                "ui_click" => UiClick(args),
                "ui_move" => Done(() => Ui.Move(RequiredInt(args, "x"), RequiredInt(args, "y")), "Moved."),
                "ui_drag" => UiDrag(args),
                "ui_type" => Done(() => Ui.Type(args["text"]?.GetValue<string>() ?? throw new ArgumentException("\"text\" is required.")), "Typed."),
                "ui_keys" => Done(() => Ui.Keys(Required(args, "keys")), "Pressed " + Required(args, "keys") + "."),
                "ui_scroll" => Done(() => Ui.Scroll(RequiredInt(args, "x"), RequiredInt(args, "y"), RequiredInt(args, "notches")), "Scrolled."),
                "ui_screenshot" => await UiScreenshotAsync(Optional(args, "window"), ct).ConfigureAwait(false),
                "ui_launch" => Done(() => Ui.Launch(Required(args, "target"), Optional(args, "arguments")), "Opened " + Required(args, "target") + "."),
                "ui_wait" => await WaitAsync(args, ct).ConfigureAwait(false),
                "start_recording" => await RecorderAsync(new[] { "/start", "/gui", "0" }, null, ct).ConfigureAwait(false),
                "stop_recording" => await RecorderAsync(new[] { "/stop", "/output", CheckedProjectOutput(Required(args, "output")) }, Required(args, "output"), ct).ConfigureAwait(false),
                "draft_video" => DraftVideo(Required(args, "path"), Optional(args, "persona"), Optional(args, "voice")),
                "render_video" => await RenderVideoAsync(JsonArgument(args, "composition"), Required(args, "output"), Flag(args, "overwrite"), Delivery(args), ct).ConfigureAwait(false),
                "compile_video" => await CompileVideoAsync(args, ct).ConfigureAwait(false),
                "video_files" => await VideoFilesAsync(args, ct).ConfigureAwait(false),
                "check_video" => Text(Studio.Check(Core.Video.VideoComposition.FromText(JsonArgument(args, "composition")), Flag(args, "measure"), ct, Flag(args, "build"), Optional(args, "page"))),
                "rough_cut" => Text(Core.Video.RoughCut.FromScript(args["script"]?.GetValue<string>() ?? throw new ArgumentException("\"script\" is required."),
                    Optional(args, "title"), OptionalNumber(args, "words_per_minute") is { } wpm ? Math.Clamp(wpm, 80, 250) : Core.Video.Pacing.UsualWordsPerMinute).ToJson()),
                "render_playlist" => await RenderPlaylistAsync(JsonArgument(args, "playlist"), Required(args, "folder"), Flag(args, "overwrite"), ct).ConfigureAwait(false),
                _ => throw new ArgumentException("Unknown tool: " + name),
            };
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or ExportException
                                       or UiControlStoppedException)
        {
            return ToolError(ex.Message);
        }
        catch (InvalidOperationException ex) when (name.StartsWith("ui_", StringComparison.Ordinal))
        {
            return ToolError(ex.Message); // e.g. a password field: the assistant is told, and can ask the user
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or ArgumentException or InvalidOperationException or FormatException))
        {
            // A program that would not start, a system error, a fault: the assistant is told what went wrong.
            return ToolError(name + " did not work: " + ex.Message);
        }
    }

    private IUiControl Ui => _ui ?? throw new ArgumentException("This server does not operate the computer. The user can allow it by starting it with --allow-ui-control.");

    private static JsonObject Done(Action action, string message)
    {
        action();
        return Text(message);
    }

    /// <summary>
    /// A whole number given as a number or as text ("12"); left out or null, none. Anything else is refused rather
    /// than ignored, so a cut asked for is never quietly dropped for the whole video.
    /// </summary>
    private static int? OptionalInt(JsonObject args, string name) =>
        OptionalNumber(args, name) is not { } n ? null
        : n == Math.Floor(n) && n >= int.MinValue && n <= int.MaxValue ? (int)n
        : throw new ArgumentException($"\"{name}\" must be a whole number.");

    private JsonObject UiClick(JsonObject args)
    {
        bool twice = Flag(args, "double");
        string button = Optional(args, "button") ?? "left";
        if (Optional(args, "name") is { } name)
        {
            var element = Ui.Find(Optional(args, "window"), name, null, 10).FirstOrDefault(e => e.Enabled)
                          ?? throw new ArgumentException($"No enabled element named like \"{name}\" was found; use ui_find to see what is there.");
            Ui.Click(element.CenterX, element.CenterY, button, twice);
            return Text($"Clicked \"{StepsJson.Mask(element.Name ?? name, _customTerms)}\" ({element.Type}) at {element.CenterX}, {element.CenterY}.");
        }
        Ui.Click(RequiredInt(args, "x"), RequiredInt(args, "y"), button, twice);
        return Text("Clicked.");
    }

    private JsonObject UiDrag(JsonObject args)
    {
        if (args["points"] is not JsonArray list || list.Count is < 2 or > 2000)
            throw new ArgumentException("\"points\" must be 2 to 2000 screen positions [x, y].");
        var points = new List<(int X, int Y)>(list.Count);
        foreach (var item in list)
        {
            if (item is not JsonArray { Count: 2 } xy || xy[0] is not JsonValue a || xy[1] is not JsonValue b
                || !a.TryGetValue<double>(out var x) || !b.TryGetValue<double>(out var y) || !double.IsFinite(x) || !double.IsFinite(y))
                throw new ArgumentException("Each point must be [x, y]: two numbers, in screen pixels.");
            points.Add(((int)Math.Round(x), (int)Math.Round(y)));
        }
        double? seconds = args["seconds"] is JsonValue s && s.TryGetValue<double>(out var sec) ? sec : null;
        if (seconds is < 0.2 or > 30) throw new ArgumentException("\"seconds\" must be 0.2 to 30.");
        Ui.Drag(points, Optional(args, "button") ?? "left", Flag(args, "smooth"), seconds);
        return Text($"Dragged through {points.Count} points, from {points[0].X}, {points[0].Y} to {points[^1].X}, {points[^1].Y}.");
    }

    private async Task<JsonObject> UiScreenshotAsync(string? window, CancellationToken ct)
    {
        var png = Ui.Screenshot(window);
        if (await PrivateKindsAsync(png, ct).ConfigureAwait(false) is { } problem) return ToolError(problem.Replace("{what}", "The screenshot"));
        return new JsonObject
        {
            ["content"] = new JsonArray { new JsonObject { ["type"] = "image", ["data"] = Convert.ToBase64String(png), ["mimeType"] = "image/png" } },
        };
    }

    /// <summary>Null when the image may be sent; otherwise why not (with "{what}" for its name).</summary>
    private async Task<string?> PrivateKindsAsync(byte[] png, CancellationToken ct)
    {
        if (_ocr is not { IsAvailable: true })
            return _allowUncheckedScreenshots ? null
                : "{what} was not sent: its text cannot be checked for private information on this computer. Use ui_find to read the screen instead.";
        var temp = Path.Combine(Path.GetTempPath(), "ClickTrail-mcp-" + Guid.NewGuid().ToString("N") + ".png");
        try
        {
            await File.WriteAllBytesAsync(temp, png, ct).ConfigureAwait(false);
            var lines = await _ocr.RecognizeAsync(temp, ct).ConfigureAwait(false);
            var kinds = PrivacyScanner.FindInLines(lines, _customTerms).Select(f => SensitiveText.Describe(f.Kind)).Distinct().ToList();
            return kinds.Count == 0 ? null
                : "{what} was not sent because it shows private information (" + string.Join(", ", kinds) + "). Use ui_find to read the screen instead.";
        }
        finally
        {
            try { File.Delete(temp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    private static async Task<JsonObject> WaitAsync(JsonObject args, CancellationToken ct)
    {
        double seconds = args["seconds"] is JsonValue v && v.TryGetValue<double>(out var s) ? s : 1;
        await Task.Delay(TimeSpan.FromSeconds(Math.Clamp(seconds, 0, 10)), ct).ConfigureAwait(false);
        return Text("Waited.");
    }

    private static string CheckedProjectOutput(string output)
    {
        if (!Path.IsPathFullyQualified(output)) throw new ArgumentException("\"output\" must be a full path.");
        if (!output.EndsWith(ProjectFile.Extension, StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("\"output\" must end in " + ProjectFile.Extension + ".");
        if (Path.GetDirectoryName(output) is not { } dir || !Directory.Exists(dir)) throw new ArgumentException("The folder for \"output\" does not exist.");
        if (File.Exists(output)) throw new ArgumentException("\"output\" already exists; choose a new file name.");
        return output;
    }

    /// <summary>Starts or stops ClickTrail's recorder (hidden); after a stop, waits until the project has been saved.</summary>
    private async Task<JsonObject> RecorderAsync(string[] arguments, string? output, CancellationToken ct)
    {
        if (_runRecorder is null) throw new ArgumentException("Recording cannot be started from this server.");
        if (_ui?.Stopped == true) throw new UiControlStoppedException();
        int code = await _runRecorder(arguments, ct).ConfigureAwait(false);
        if (code != 0) return ToolError("ClickTrail could not " + (output is null ? "start" : "stop") + " recording (code " + code + ").");
        if (output is null) return Text("Recording. Everything you do now is recorded as steps with screenshots; call stop_recording when done.");
        for (int i = 0; i < 120 && !File.Exists(output); i++) await Task.Delay(250, ct).ConfigureAwait(false);
        return File.Exists(output)
            ? Text("Saved " + output + ". Use draft_video with it to make a video.")
            : ToolError("Recording stopped, but the project was not saved within 30 seconds.");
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

    private async Task<JsonObject> RenderVideoAsync(string json, string output, bool overwrite, DeliveryChoice? delivery, CancellationToken ct)
    {
        var composition = Core.Video.VideoComposition.FromText(json);
        var problems = composition.Validate().ToList();
        if (problems.Count > 0) return ToolError("Fix these and render again:\n• " + string.Join("\n• ", problems));
        var notes = new List<string>();
        if (delivery is not null) composition = Studio.ForDelivery(composition, delivery, out notes, ct);
        var result = await Studio.RenderVideoAsync(composition, CheckedOutput(output), overwrite, null, ct).ConfigureAwait(false);
        // The files this render wrote, and no others (not those an earlier render of the name left).
        var extras = result.Files ?? Array.Empty<string>();
        return Text("Saved " + result.OutputPath + string.Concat(extras.Select(e => "\n" + e)) + string.Concat(notes.Select(n => "\n" + n))
                    + (result.Note is { } note ? "\n" + note : ""));
    }

    private async Task<JsonObject> CompileVideoAsync(JsonObject args, CancellationToken ct)
    {
        Core.Video.CompileList list;
        string folder;
        if (Optional(args, "compilation_file") is { Length: > 0 } file)
        {
            if (!Path.IsPathFullyQualified(file)) return ToolError("Give the compilation file's full path.");
            if (!File.Exists(file)) return ToolError("The compilation file was not found: " + file);
            list = Core.Video.CompileList.FromJson(await File.ReadAllTextAsync(file, ct).ConfigureAwait(false));
            folder = Path.GetDirectoryName(file)!;
        }
        else
        {
            if (args["compilation"] is null) throw new ArgumentException("Give \"compilation\" (JSON) or \"compilation_file\" (a path).");
            list = Core.Video.CompileList.FromJson(JsonArgument(args, "compilation"));
            // Without a file there is no folder to find relative paths in: the server's own folder would be a guess.
            if (list.Sources.FirstOrDefault(s => !Path.IsPathFullyQualified(s.Video ?? "")) is { } loose)
                return ToolError($"Give each video's full path (\"{loose.Video}\" is not), or pass the compilation as compilation_file.");
            folder = Environment.CurrentDirectory;
        }
        var notes = new List<string>();
        var composition = Core.Video.Compiler.Join(list, folder, notes);
        var problems = composition.Validate().ToList();
        if (problems.Count > 0) return ToolError("The joined video has problems:\n• " + string.Join("\n• ", problems));
        var result = await Studio.RenderVideoAsync(composition, CheckedOutput(args["output"]?.GetValue<string>() ?? throw new ArgumentException("\"output\" is required.")),
            Flag(args, "overwrite"), null, ct).ConfigureAwait(false);
        return Text("Saved " + result.OutputPath + string.Concat(notes.Select(n => "\n" + n)) + (result.Note is { } note ? "\n" + note : ""));
    }

    /// <summary>The preset, shape and part to cut asked for; null when none is.</summary>
    private static DeliveryChoice? Delivery(JsonObject args)
    {
        string? preset = Optional(args, "preset"), shapeName = Optional(args, "shape"), chapter = Optional(args, "chapter");
        int? first = OptionalInt(args, "first_scene"), last = OptionalInt(args, "last_scene");
        double? from = OptionalNumber(args, "from"), to = OptionalNumber(args, "to");
        Core.Video.VideoShape? shape = null;
        if (shapeName is not null && (shape = Core.Video.VideoShapes.Parse(shapeName)) is null)
            throw new ArgumentException($"Unknown shape \"{shapeName}\". Use wide, square, portrait or vertical.");
        var cut = chapter is not null || first is not null || last is not null || from is not null || to is not null
            ? new Core.Video.ShortCut { Chapter = chapter, FirstScene = first, LastScene = last, From = from, To = to }
            : null;
        double? teaser = OptionalNumber(args, "teaser");
        if (teaser is not null && cut is not null) throw new ArgumentException("Make either a short or a teaser, not both at once.");
        double? most = OptionalNumber(args, "megabytes");
        return preset is null && shape is null && cut is null && teaser is null && most is null ? null : new DeliveryChoice(preset, shape, cut, teaser, most);
    }

    private static double? OptionalNumber(JsonObject args, string name) => args[name] switch
    {
        null => null,
        JsonValue v when v.TryGetValue<double>(out var d) && double.IsFinite(d) => d,
        JsonValue v when v.TryGetValue<string>(out var s) && string.IsNullOrWhiteSpace(s) => null,
        JsonValue v when v.TryGetValue<string>(out var s)
            && double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var parsed) && double.IsFinite(parsed) => parsed,
        _ => throw new ArgumentException($"\"{name}\" must be a number."),
    };

    private async Task<JsonObject> RenderPlaylistAsync(string json, string folder, bool overwrite, CancellationToken ct)
    {
        var playlist = Core.Video.VideoPlaylist.FromJson(json);
        foreach (var video in playlist.Videos) Core.Video.SceneBlocks.Open(video, null);
        var problems = playlist.Validate().ToList();
        if (problems.Count > 0) return ToolError("Fix these and render again:\n• " + string.Join("\n• ", problems));
        if (!Path.IsPathFullyQualified(folder)) throw new ArgumentException("\"folder\" must be a full path.");
        if (!_policy.AllowsFormat("mp4")) throw new ArgumentException("Your organisation does not allow saving videos.");
        var made = await Studio.RenderPlaylistAsync(playlist, folder, overwrite, null, ct: ct).ConfigureAwait(false);
        return Text($"Saved {made.Count} videos in {Path.GetFullPath(folder)}:\n" +
                    string.Join("\n", made.Select(v => $"{v.Number}. {v.Title}: {v.Video}")) + "\n" + Path.Combine(Path.GetFullPath(folder), "playlist.md"));
    }

    /// <summary>The organisation's rules: which kinds of file may be saved.</summary>
    private readonly Core.Settings.OrganizationPolicy _policy;

    private string CheckedOutput(string output)
    {
        if (!Path.IsPathFullyQualified(output)) throw new ArgumentException("\"output\" must be a full path.");
        var ext = Path.GetExtension(output).ToLowerInvariant();
        if (ext is not (".mp4" or ".wav" or ".m4a")) throw new ArgumentException("\"output\" must end in .mp4, .m4a or .wav.");
        if (!_policy.AllowsFormat(ext.TrimStart('.'))) throw new ArgumentException("Your organisation does not allow saving this type of file.");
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
        var words = WordSearch.Words(query);
        var hits = new List<SearchHit>();
        foreach (var path in Projects(folder))
        {
            try
            {
                using var doc = ProjectFile.Open(path);
                foreach (var s in doc.Session.Steps)
                {
                    if (WordSearch.Has(words, StepText.Heading(s), s.Description, s.Comment, s.WindowTitle, s.TargetName, s.ApplicationName, s.Kept?.Text))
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
                                 "Open the recording in ClickTrail, check it (Tools → Check for private information), and start the " +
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
                                     "Hide it in ClickTrail first (Tools → Check for private information), save the project, and ask again.");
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
