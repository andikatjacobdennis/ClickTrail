using System.Runtime.InteropServices;
using System.Text;
using ClickTrail.Core.Settings;
using ClickTrail.Core.Storage;
using ClickTrail.Export;
using ClickTrail.Export.Ai;

namespace ClickTrail.App;

/// <summary>
/// Commands that run without the recorder window:
/// <c>mcp</c> (server for AI assistants), <c>export</c> (save a project in another format), <c>index</c> (write an
/// llms.txt index of a folder of guides), <c>guide</c> (a guide's words: another language, clearer steps), <c>video</c>
/// (draft and render narrated videos and playlists), <c>language</c> (the languages of the windows) and <c>help</c>.
/// </summary>
internal static class CommandLine
{
    public const int Ok = 0, Usage = 1, Failed = 2;

    private static readonly string[] Commands = { Windows.JavaNames.Command, Windows.SpeechToText.Command, "mcp", "export", "index", "guide", "video", "language", "help", "--help", "-h", "/?", "--version" };

    public static bool IsCommand(string[] args) =>
        args.Length > 0 && Commands.Contains(args[0], StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// What to do when a part of ClickTrail itself (a library it is built with) is not in its folder, as happens with a
    /// build folder copied in part or left from an older build: an assembly's name carries its version.
    /// </summary>
    internal static string MissingPart(Exception ex) =>
        ((ex as FileNotFoundException)?.FileName ?? (ex as FileLoadException)?.FileName) is { } name && name.Contains("Version=", StringComparison.Ordinal)
            ? " Part of ClickTrail is missing from its folder: build it again into an empty folder, so every file it needs is copied next to it."
            : "";

    public static int Run(string[] args)
    {
        var command = args[0].ToLowerInvariant();
        if (command == "mcp") return RunMcp(args.Skip(1).ToArray());
        // A second ClickTrail that another one starts by itself: it reads names in the windows of Java programs, or writes down what is said.
        if (command == Windows.JavaNames.Command) return Windows.Helpers.Serve(Windows.JavaNames.Serve);
        if (command == Windows.SpeechToText.Command) return Windows.Helpers.Serve(Windows.SpeechToText.Serve);
        AttachToParentConsole();
        try
        {
            try { Console.OutputEncoding = new UTF8Encoding(false); } catch (IOException) { } // names and dashes print as written
            return command switch
            {
                "export" => Export(args.Skip(1).ToArray()),
                "index" => Index(args.Skip(1).ToArray()),
                "guide" => Guide(args.Skip(1).ToArray()),
                "video" => Video(args.Skip(1).ToArray()),
                "language" => new LanguageTools().Run(args.Skip(1).ToArray()) is var (said, code) ? Print(said, code) : Failed,
                "--version" => Print(Version()),
                _ => Print(HelpText),
            };
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Never a silent failure: the terminal says what went wrong.
            return Print($"ClickTrail could not finish \"{command}\": {ex.Message}{MissingPart(ex)}", Failed);
        }
        finally
        {
            Console.Out.Flush();
        }
    }

    private static string Version() => typeof(CommandLine).Assembly.GetName().Version?.ToString(3) ?? "2.0.2";

    private static int Print(string text, int code = Ok)
    {
        (code == Ok ? Console.Out : Console.Error).WriteLine(text);
        return code;
    }

    internal const string HelpText = """
        ClickTrail command line

          ClickTrail mcp [--allow-unchecked-screenshots] [--allow-ui-control]
              Serves recordings to AI assistants over standard input/output (Model Context Protocol).
              Tools: list_recordings, get_recording, search_steps, get_step_screenshot, read_screen_text,
              get_video_guide, list_personas, list_templates, save_template, list_voices, draft_video, rough_cut,
              check_video, render_video, render_playlist, compile_video, video_files.
              Private information is masked; screenshots are only sent after a privacy check on this computer.
              --allow-ui-control also lets the assistant operate this computer (ui_list_windows, ui_find, ui_click,
              ui_type, ui_keys, ui_scroll, ui_screenshot, ui_launch, ui_wait, start_recording, stop_recording) to
              record demos itself. A banner shows while it is in control; move the pointer to the top-left corner
              of the screen to stop it. It never types into password fields.

        """ + "\n" + ExportTool.Help + "\n\n" + """
          ClickTrail index <folder>
              Writes llms.txt in the folder: a list of the guides in it, for AI assistants.

        """ + "\n" + GuideTools.Help + "\n\n" + """
          ClickTrail video guide [--persona <id>] [--topic <page>] | personas | voices | templates
              How to write videos for ClickTrail (format, recipes, personas), the personas, the voices here,
              the video templates (designs with opening, closing, section cards and transitions).
              --topic elements (or movement, effects, clips, shots, sound, files, or a kind of scene): one page on that.
          ClickTrail video script <composition.json> [--out <file.md>]
              What to read for each scene when you narrate the video yourself (scene-01.m4a, scene-02.m4a, …).
          ClickTrail video match-voice <your-recording.m4a>
              The built-in voices closest to your own voice (measured on this computer).
          ClickTrail video template-save <composition-or-template.json> [--out <id>] [--overwrite]
              Saves your own template (from a video you like, or a template file) for every later video.
          ClickTrail video draft <project.ctrail> [--persona <id>] [--voice <name>] [--out <file.json>]
              Writes a narrated video composition for a recording, ready to edit or render.
          ClickTrail video check <composition.json> [--out <checks.html>] [--build]
              Checks a composition before rendering: pace, the opening, plain language, spelling, private details,
              colours, too much at once, how the text reads on a phone (from drawn frames) and the code.
              --out also writes every finding, with a still of its moment, to a page; --build also builds the C#
              code of code scenes with this computer's C# build tools.
          ClickTrail video render <composition.json> --out <file.mp4|file.m4a|file.wav> [--preset <id>] [--shape <shape>] [--overwrite]
                 [--chapter <name> | --scenes <first>-<last> | --from <time> --to <time>] [--megabytes <n>] [--low-priority]
              Renders a composition: MP4 with chapters, subtitles, its details and cover inside, thumbnails, a
              description to paste and a publishing sheet (checks, card times, credits).
              --preset long | short | square | portrait | master: the size, shape and coding for where it goes;
              high-contrast (plain black or white behind everything, bigger captions), slower (the voice at 85 %) and email (at
              most 720 pixels on the short side and 18 MB) can be added to one: --preset square+high-contrast.
              --shape wide | square | portrait | vertical: the same video in another shape.
              --chapter, --scenes, --from/--to: a vertical short cut from that part (times as 80 or 1:20);
              add --shape wide to keep the video's own shape.
              --megabytes: the most the file may take, such as 25. When it would be larger, the picture is coded once more,
              each part as well as fits.
              --low-priority (also for playlist and compile): other programs go first, so the computer stays usable.
          ClickTrail video playlist <playlist.json> --out <folder> [--overwrite]
              Renders every video of a playlist with thumbnails, descriptions, playlist.md and glossary.md.
          ClickTrail video sheet <composition.json> --out <file.pdf> [--overwrite]
              A cheat sheet to share with the video: its goals, chapters, key terms, code, commands and questions.
          ClickTrail video practice <composition.json> --out <folder> [--overwrite]
              Practice files: a start and a solution for each gap, bug and task to try, and a README with the
              questions (answers at the end).
          ClickTrail video glossary <playlist.json|composition.json> --out <glossary.md> [--overwrite]
              Every key term with what it means and the video and time that explains it.
          ClickTrail video compile <compilation.json> --out <file.mp4> [--overwrite]
              Joins chapters or scenes of several videos into one long video (a whole course, every recap),
              each part's chapters named with its id.

        """ + "\n" + VideoTools.Help + "\n\n" + LanguageTools.Help + "\n\n" + """
          ClickTrail <project.ctrail>
              Opens the project in ClickTrail (in the running copy if there is one).

          ClickTrail /start | /stop [/output <file>] [/sc 0|1] [/maxsc <n>] [/gui 0|1]
              Options of the old step recorder that came with Windows: start or stop recording in the running copy,
              save on /stop to a file (its extension picks the type), screenshots on or off, how many to keep, and
              whether the window is shown.

          ClickTrail help | --version
        """;

    // ------------------------------------------------------------------ video

    private static Windows.VideoWriter VideoWriter() =>
        new(new Windows.ComputerVoices(new Windows.NaturalVoices(), new Windows.SystemNarrator()), new Windows.SpeechToText());

    private static VideoStudio Studio() => new(VideoWriter()) { Fonts = new Windows.SystemPdfFonts() };

    private static IReadOnlyList<Core.Video.Persona> AllPersonas() =>
        Core.Video.Personas.BuiltIn.Concat(Core.Video.Personas.Load(Core.Video.Personas.DefaultFolder)).ToList();

    /// <summary>The text helper of Settings; says why when it cannot be used.</summary>
    private static ITextHelper Helper()
    {
        var policy = Windows.PolicyReader.Read();
        if (policy.DisableAiFeatures) throw new TextHelperException("Your organisation has turned off the text helper.");
        var settings = Settings(policy).Current;
        var options = settings.TextHelper ?? TextHelperOptions.Defaults;
        return new TextHelper(options, new Windows.ProtectedTextHelperKey().Read(options.Target), (settings.Privacy ?? PrivacyOptions.Defaults).CustomTerms);
    }

    /// <summary>
    /// The user's settings under the organisation's rules. When their file cannot be read, the usual settings are used, and the terminal says so
    /// once: a guide saved without the chosen look, or without the user's own private words, must not look like the right one.
    /// </summary>
    private static PolicySettingsService Settings(OrganizationPolicy policy)
    {
        var own = JsonFileSettingsService.ForReading();
        if (own.LoadProblem is { } problem && !_toldSettings)
        {
            _toldSettings = true;
            try { Console.Error.WriteLine($"{problem}: {own.FilePath}"); } catch (IOException) { }
        }
        return new PolicySettingsService(own, policy);
    }

    private static bool _toldSettings;

    private static PrivacyOptions? Privacy() => Settings(Windows.PolicyReader.Read()).Current.Privacy;

    private static SupportFacts Facts() => SupportFacts.Basic(Settings(Windows.PolicyReader.Read()).Current, Core.Storage.AppPaths.Logs, Core.Storage.AppPaths.Sessions);

    internal static int Guide(string[] args)
    {
        try
        {
            var policy = Windows.PolicyReader.Read();
            var (text, code) = new GuideTools
            {
                Helper = Helper, Tell = Console.Error.WriteLine, Allows = policy.AllowsFormat,
                Library = () => Settings(policy).Current.StepLibrary,
                Names = () => new Core.Text.StepNaming(new NamingProfiles().All(out _)),
            }.Run(args, StopOnCtrlC());
            return Print(text, code);
        }
        catch (OperationCanceledException) { return Print("Stopped.", Failed); }
    }

    internal static int Video(string[] args)
    {
        if (args.Length == 0) return Print(HelpText, Usage);
        if (VideoTools.Has(args[0]))
        {
            try
            {
                var (text, code) = new VideoTools(() => Studio()) { Helper = Helper, Tell = Console.Error.WriteLine, Allows = Windows.PolicyReader.Read().AllowsFormat, Facts = Facts, Privacy = Privacy }
                    .Run(args[0], args.Skip(1).ToArray(), new Core.Video.RenderProgressWriter(Console.Error.WriteLine), StopOnCtrlC());
                return Print(text, code);
            }
            catch (OperationCanceledException) { return Print("Stopped.", Failed); }
        }
        string? input = null, output = null, persona = null, voice = null, preset = null, shape = null, chapter = null, scenes = null, from = null, to = null, topic = null;
        double? megabytes = null;
        bool overwrite = false, build = false;
        for (int i = 1; i < args.Length; i++)
        {
            switch (args[i].ToLowerInvariant())
            {
                case "--out" or "-o" when i + 1 < args.Length: output = args[++i]; break;
                case "--persona" when i + 1 < args.Length: persona = args[++i]; break;
                case "--topic" when i + 1 < args.Length: topic = args[++i]; break;
                case "--voice" when i + 1 < args.Length: voice = args[++i]; break;
                case "--preset" when i + 1 < args.Length: preset = args[++i]; break;
                case "--shape" when i + 1 < args.Length: shape = args[++i]; break;
                case "--chapter" when i + 1 < args.Length: chapter = args[++i]; break;
                case "--scenes" when i + 1 < args.Length: scenes = args[++i]; break;
                case "--from" when i + 1 < args.Length: from = args[++i]; break;
                case "--to" when i + 1 < args.Length: to = args[++i]; break;
                case "--megabytes" when i + 1 < args.Length:
                    if (!double.TryParse(args[++i], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var most))
                        return Print("Give --megabytes as a number, such as 25 or 7.5.", Usage);
                    megabytes = most;
                    break;
                case "--overwrite": overwrite = true; break;
                case "--build": build = true; break;
                // Other programs go first: the computer stays usable during a long render.
                case "--low-priority": GoLast(); break;
                default:
                    if (input is null && !args[i].StartsWith('-')) input = args[i];
                    else return Print("Unknown option: " + args[i] + "\n\n" + HelpText, Usage);
                    break;
            }
        }
        // The file as it is now is kept, so a later change can be compared with it or taken back.
        if (args[0].ToLowerInvariant() is "check" or "render" && input is not null && File.Exists(input))
            new VideoTools(() => Studio()).KeepVersion(input);
        var personas = AllPersonas();
        var chosen = Core.Video.Personas.Find(persona, personas);
        if (persona is not null && chosen is null) return Print($"Unknown persona \"{persona}\". Use one of: {string.Join(", ", personas.Select(p => p.Id))}.", Usage);
        var policy = Windows.PolicyReader.Read();
        try
        {
            switch (args[0].ToLowerInvariant())
            {
                case "guide" when topic is not null:
                    return Print(GuideTopics.Read(topic), GuideTopics.Find(topic) is null ? Usage : Ok);
                case "guide":
                    return Print(VideoAuthoring.Guide(personas, VideoWriter().Voices, chosen, Core.Video.VideoTemplates.All()));
                case "personas":
                    return Print(string.Join("\n", personas.Select(p => $"{p.Id,-20} {p.Name} — {p.Summary}")));
                case "match-voice":
                {
                    // Which built-in voice sits closest to the user's own (by typical pitch). Nothing leaves the computer.
                    if (input is null || !File.Exists(input)) return Print("Name a recording of your voice (.m4a, .wav or .mp3).", Usage);
                    var mine = Windows.AudioFiles.ReadAsync(input).GetAwaiter().GetResult();
                    if (Core.Video.VoiceAnalysis.MedianPitch(mine) is not { } pitch) return Print("Not enough speech was found in the recording.", Failed);
                    var writer = new Windows.NaturalVoices();
                    if (!writer.IsAvailable) return Print($"Your voice sits around {pitch:0} Hz. Download the natural voices (Settings > Video) to compare.");
                    const string sample = "Hello everyone, and welcome. Today we are going to learn something really useful, step by step.";
                    var ranked = new List<(string Voice, double Hz, double Distance)>();
                    foreach (var v in writer.Voices)
                    {
                        if (writer.SpeakAsync(sample, v).GetAwaiter().GetResult() is { } speech && Core.Video.VoiceAnalysis.MedianPitch(speech) is { } hz)
                            ranked.Add((v, hz, Core.Video.VoiceAnalysis.Semitones(pitch, hz)));
                    }
                    var lines = ranked.OrderBy(r => r.Distance).Take(6).Select(r => $"  {r.Voice,-36} {r.Hz,5:0} Hz   {r.Distance,4:0.0} semitones away");
                    return Print($"Your voice sits around {pitch:0} Hz. Closest built-in voices:\n" + string.Join("\n", lines));
                }
                case "script":
                {
                    if (input is null || !File.Exists(input)) return Print("Name a composition (.json) to write the narration script for.", Usage);
                    var c = Core.Video.VideoComposition.FromFile(input);
                    if (output is null) return Print(c.RecordingScript());
                    File.WriteAllText(output, c.RecordingScript(), new UTF8Encoding(false));
                    return Print("Saved " + Path.GetFullPath(output));
                }
                case "templates":
                    return Print(string.Join("\n", Core.Video.VideoTemplates.All().Select(t => $"{t.Id,-20} {t.Name} — {t.Description}")) +
                                 "\n\nYour own templates: " + Core.Video.VideoTemplates.DefaultFolder);
                case "template-save":
                {
                    // From a composition (its look, cards and transitions), or a template file written by hand.
                    if (input is null || !File.Exists(input)) return Print("Name a composition or template (.json) to save as a template.", Usage);
                    var json = File.ReadAllText(input);
                    var node = Core.Video.JsonFault.Nodes(json, "The file") as System.Text.Json.Nodes.JsonObject;
                    Core.Video.VideoTemplate template;
                    if (node?["scenes"] is not null)
                    {
                        var id = output ?? Path.GetFileNameWithoutExtension(input);
                        template = Core.Video.VideoTemplates.FromComposition(Core.Video.VideoComposition.FromJson(json), id);
                    }
                    else
                    {
                        template = System.Text.Json.JsonSerializer.Deserialize<Core.Video.VideoTemplate>(json, Core.Video.VideoComposition.Json)
                                   ?? throw new InvalidDataException("The template is empty.");
                        if (output is not null) template.Id = output;
                    }
                    return Print("Saved " + Core.Video.VideoTemplates.Save(template, Core.Video.VideoTemplates.DefaultFolder, overwrite));
                }
                case "voices":
                    var voices = VideoWriter().Voices;
                    return Print(voices.Count == 0 ? "No voices. Add natural voices in ClickTrail (Settings > Video)." : string.Join("\n", voices));
                case "draft":
                {
                    if (input is null || !File.Exists(input)) return Print("Name an existing project to draft a video for.", Usage);
                    using var doc = ProjectFile.Open(input);
                    var writer = VideoWriter();
                    var p = chosen ?? Core.Video.Personas.Default;
                    var c = Core.Video.Composer.Draft(doc.Session.ForExport(), s => doc.ScreenshotSize(s.Number), p, null,
                        voice ?? (p.Voice is { } v && writer.Voices.Contains(v) ? v : null));
                    c.Recording = Path.GetFullPath(input);
                    if (output is null) return Print(c.ToJson());
                    if (File.Exists(output) && !overwrite) return Print($"\"{output}\" already exists. Add --overwrite to replace it.", Failed);
                    File.WriteAllText(output, c.ToJson(), new UTF8Encoding(false));
                    return Print("Saved " + Path.GetFullPath(output));
                }
                case "check":
                {
                    if (input is null || !File.Exists(input)) return Print("Name an existing composition (.json) to check.", Usage);
                    if (output is not null && !output.EndsWith(".html", StringComparison.OrdinalIgnoreCase))
                        return Print("Give --out as an .html file for the page of checks.", Usage);
                    var c = Core.Video.VideoComposition.FromFile(input);
                    return Print(Studio().Check(c, measure: false, build: build, page: output is null ? null : Path.GetFullPath(output)).TrimEnd());
                }
                case "sheet":
                {
                    if (input is null || !File.Exists(input)) return Print("Name an existing composition (.json) to make a cheat sheet from.", Usage);
                    if (output is null || !output.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)) return Print("Add --out <file.pdf>.", Usage);
                    if (!policy.AllowsFormat("pdf")) return Print("Your organisation does not allow saving this type.", Failed);
                    var c = Core.Video.VideoComposition.FromFile(input);
                    var path = Path.GetFullPath(output);
                    if (File.Exists(path) && !overwrite) return Print($"\"{path}\" already exists. Add --overwrite to replace it.", Failed);
                    var sections = Core.Video.Handouts.CheatSheet(c);
                    if (sections.Count == 0) return Print("This video has no goals, chapters, key terms, code or questions for a cheat sheet.", Failed);
                    using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None))
                        ClickTrail.Export.PdfDocumentWriter.WriteSheet(fs, c.Title ?? "Cheat sheet", Core.Video.Handouts.SheetLine(c), sections, new Windows.SystemPdfFonts());
                    return Print("Saved " + path);
                }
                case "practice":
                {
                    if (input is null || !File.Exists(input)) return Print("Name an existing composition (.json) to make practice files from.", Usage);
                    if (output is null) return Print("Add --out <folder>.", Usage);
                    var c = Core.Video.VideoComposition.FromFile(input);
                    var files = Core.Video.Handouts.Practice(c);
                    if (files.Count == 0) return Print("This video has no gaps, bugs, tasks to try or questions to practise.", Failed);
                    var folder = Path.GetFullPath(output);
                    var places = files.Select(f => (Path: Path.GetFullPath(Path.Combine(folder, f.Path)), f.Text)).ToList();
                    if (!overwrite && places.FirstOrDefault(p => File.Exists(p.Path)).Path is { } taken)
                        return Print($"\"{taken}\" already exists. Add --overwrite to replace it.", Failed);
                    foreach (var (place, text) in places)
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(place)!);
                        File.WriteAllText(place, text, new System.Text.UTF8Encoding(false));
                    }
                    return Print($"Saved {files.Count} files in {folder}");
                }
                case "glossary":
                {
                    if (input is null || !File.Exists(input)) return Print("Name an existing playlist or composition (.json) to make a glossary from.", Usage);
                    if (output is null || !output.EndsWith(".md", StringComparison.OrdinalIgnoreCase)) return Print("Add --out <glossary.md>.", Usage);
                    var json = File.ReadAllText(input);
                    bool isPlaylist = Core.Video.JsonFault.Nodes(json, "The file") is System.Text.Json.Nodes.JsonObject o && o["videos"] is not null;
                    var playlist = isPlaylist ? Core.Video.VideoPlaylist.FromJson(json) : null;
                    var videos = playlist?.Videos ?? new List<Core.Video.VideoComposition> { Core.Video.VideoComposition.FromJson(json) };
                    foreach (var video in videos) video.ResolvePaths(Path.GetDirectoryName(Path.GetFullPath(input))!);
                    var entries = Core.Video.Handouts.Glossary(videos);
                    if (entries.Count == 0) return Print("No video here has key terms (\"terms\").", Failed);
                    var path = Path.GetFullPath(output);
                    if (File.Exists(path) && !overwrite) return Print($"\"{path}\" already exists. Add --overwrite to replace it.", Failed);
                    File.WriteAllText(path, Core.Video.Handouts.GlossaryMarkdown(playlist?.Title ?? videos[0].Title, entries), new System.Text.UTF8Encoding(false));
                    return Print($"Saved {entries.Count} key terms in {path}");
                }
                case "render":
                {
                    if (input is null || !File.Exists(input)) return Print("Name an existing composition (.json) to render.", Usage);
                    if (output is null) return Print("Add --out <file.mp4> (or .m4a or .wav for its sound).", Usage);
                    if (!policy.AllowsFormat(Path.GetExtension(output).TrimStart('.').ToLowerInvariant()))
                        return Print("Your organisation does not allow saving this type.", Failed);
                    var c = Core.Video.VideoComposition.FromFile(input);
                    var problems = c.Validate().ToList();
                    if (problems.Count > 0) return Print("The composition has problems:\n• " + string.Join("\n• ", problems), Failed);
                    Core.Video.VideoShape? reshape = null;
                    if (shape is not null && (reshape = Core.Video.VideoShapes.Parse(shape)) is null)
                        return Print($"Unknown shape \"{shape}\". Use wide, square, portrait or vertical.", Usage);
                    Core.Video.ShortCut? cut = null;
                    if (chapter is not null || scenes is not null || from is not null || to is not null)
                    {
                        cut = new Core.Video.ShortCut { Chapter = chapter };
                        if (scenes is not null)
                        {
                            var ends = scenes.Split('-', 2, StringSplitOptions.TrimEntries);
                            if (!int.TryParse(ends[0], out var first) || !int.TryParse(ends.Length > 1 ? ends[1] : ends[0], out var last))
                                return Print("Give --scenes as first-last, such as 3-7.", Usage);
                            (cut.FirstScene, cut.LastScene) = (first, last);
                        }
                        if (from is not null) cut.From = Core.Video.Shorts.Time(from) ?? double.NaN;
                        if (to is not null) cut.To = Core.Video.Shorts.Time(to) ?? double.NaN;
                        if (cut.From is double.NaN || cut.To is double.NaN) return Print("Give --from and --to as seconds (80) or minutes and seconds (1:20).", Usage);
                    }
                    if (cut is not null && reshape is null && preset is null)
                        Console.Error.WriteLine("A cut is made as a vertical short (1080 × 1920) with large captions and a closing card. Add --shape wide to keep the video's own shape.");
                    var studio = Studio();
                    var notes = new List<string>();
                    if (preset is not null || reshape is not null || cut is not null || megabytes is not null)
                        c = studio.ForDelivery(c, new DeliveryChoice(preset, reshape, cut, Megabytes: megabytes), out notes);
                    var result = studio.RenderVideoAsync(c, Path.GetFullPath(output), overwrite,
                        new Core.Video.RenderProgressWriter(Console.Error.WriteLine), StopOnCtrlC(), source: Path.GetFullPath(input)).GetAwaiter().GetResult();
                    return Print("Saved " + result.OutputPath + string.Concat(notes.Select(n => "\n" + n)) + (result.Note is { } note ? "\n" + note : ""));
                }
                case "compile":
                {
                    if (input is null || !File.Exists(input)) return Print("Name an existing compilation (.json) to render.", Usage);
                    if (output is null) return Print("Add --out <file.mp4>.", Usage);
                    if (!policy.AllowsFormat(Path.GetExtension(output).TrimStart('.').ToLowerInvariant()))
                        return Print("Your organisation does not allow saving this type.", Failed);
                    var list = Core.Video.CompileList.FromJson(File.ReadAllText(input));
                    var notes = new List<string>();
                    var c = Core.Video.Compiler.Join(list, Path.GetDirectoryName(Path.GetFullPath(input))!, notes);
                    var problems = c.Validate().ToList();
                    if (problems.Count > 0) return Print("The joined video has problems:\n• " + string.Join("\n• ", problems), Failed);
                    var result = Studio().RenderVideoAsync(c, Path.GetFullPath(output), overwrite,
                        new Core.Video.RenderProgressWriter(Console.Error.WriteLine), StopOnCtrlC()).GetAwaiter().GetResult();
                    return Print("Saved " + result.OutputPath + string.Concat(notes.Select(n => "\n" + n)) + (result.Note is { } note ? "\n" + note : ""));
                }
                case "playlist":
                {
                    if (input is null || !File.Exists(input)) return Print("Name an existing playlist (.json) to render.", Usage);
                    if (output is null) return Print("Add --out <folder>.", Usage);
                    if (!policy.AllowsFormat("mp4")) return Print("Your organisation does not allow saving videos.", Failed);
                    var playlist = Core.Video.VideoPlaylist.FromFile(input);
                    var made = Studio().RenderPlaylistAsync(playlist, output, overwrite,
                        new Progress<string>(m => Console.Error.WriteLine(m)), new Core.Video.RenderProgressWriter(Console.Error.WriteLine), StopOnCtrlC()).GetAwaiter().GetResult();
                    return Print($"Saved {made.Count} videos in {Path.GetFullPath(output)}");
                }
                default:
                    return Print("Unknown video command: " + args[0] + "\n\n" + HelpText, Usage);
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ExportException or ArgumentException
                                       or System.Text.Json.JsonException)
        {
            return Print("The video could not be made: " + ex.Message + MissingPart(ex), Failed);
        }
        catch (OperationCanceledException)
        {
            return Print("Stopped. The video was not saved, and nothing half made was left.", Failed);
        }
    }

    /// <summary>
    /// A token Ctrl+C cancels: a render stops cleanly, taking away what it had begun, rather than the program being
    /// ended in the middle of writing. A second Ctrl+C ends it at once.
    /// </summary>
    private static CancellationToken StopOnCtrlC()
    {
        var stop = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            if (stop.IsCancellationRequested) return;
            e.Cancel = true;
            Console.Error.WriteLine("Stopping… (Ctrl+C again to end at once)");
            stop.Cancel();
        };
        return stop.Token;
    }

    // ------------------------------------------------------------------ mcp

    /// <summary>Hands /start or /stop to the recorder (the running copy, or a new hidden one) and waits for the handoff.</summary>
    private static async Task<int> RunRecorderAsync(string[] arguments, CancellationToken ct)
    {
        var exe = Environment.ProcessPath ?? throw new InvalidOperationException("ClickTrail's program file was not found.");
        var start = new System.Diagnostics.ProcessStartInfo(exe) { UseShellExecute = false };
        foreach (var a in arguments) start.ArgumentList.Add(a);
        using var p = System.Diagnostics.Process.Start(start) ?? throw new InvalidOperationException("ClickTrail could not be started.");
        // A new copy keeps running as the recorder; a handoff to a running copy exits at once.
        var done = p.WaitForExitAsync(ct);
        if (await Task.WhenAny(done, Task.Delay(TimeSpan.FromSeconds(4), ct)).ConfigureAwait(false) == done) return p.ExitCode;
        return 0;
    }

    private static int RunMcp(string[] args)
    {
        if (Windows.PolicyReader.Read().DisableAiFeatures)
        {
            Console.Error.WriteLine("The assistant server is turned off by your organisation's policy.");
            return Failed;
        }
        bool allowUnchecked = args.Contains("--allow-unchecked-screenshots", StringComparer.OrdinalIgnoreCase);
        var utf8 = new UTF8Encoding(false);
        using var input = new StreamReader(Console.OpenStandardInput(), utf8);
        using var output = new StreamWriter(Console.OpenStandardOutput(), utf8) { AutoFlush = true, NewLine = "\n" };
        // The organisation's words are hidden too, not only the user's own.
        var settings = Settings(Windows.PolicyReader.Read());
        var recent = new RecentFiles();
        // Operating the computer is never on by default: the user adds --allow-ui-control to the assistant's settings.
        bool allowUi = args.Contains("--allow-ui-control", StringComparer.OrdinalIgnoreCase);
        using var ui = allowUi ? new Windows.UiController() : null;
        var server = new McpServer(new Windows.SystemTextRecognizer(), () => recent.Items,
            (settings.Current.Privacy ?? PrivacyOptions.Defaults).CustomTerms, allowUnchecked, Version(),
            Studio(), AllPersonas, Core.Video.VideoTemplates.DefaultFolder,
            ui, allowUi ? RunRecorderAsync : null, Windows.PolicyReader.Read());
        try
        {
            server.RunAsync(input, output).GetAwaiter().GetResult();
            return Ok;
        }
        catch (IOException)
        {
            return Ok; // the assistant closed the connection
        }
    }

    // ------------------------------------------------------------------ export

    internal static int Export(string[] args)
    {
        // Other programs go first: the computer stays usable while many files are made.
        if (args.Contains("--low-priority", StringComparer.OrdinalIgnoreCase)) GoLast();
        var policy = Windows.PolicyReader.Read();
        var saver = new GuideSaver(Presentation.Services.GuideFiles.Open, new Windows.VideoWriter(new Windows.ComputerVoices(new Windows.NaturalVoices(), new Windows.SystemNarrator())),
            new Windows.ImageResizer(), new Windows.SystemPdfFonts(), new Windows.SystemTextRecognizer(), Presentation.Services.GuideFiles.Editor);
        try
        {
            var (text, code) = new ExportTool(saver, Settings(policy).Current, policy, Core.Video.VideoTemplates.DefaultFolder) { Tell = Console.Error.WriteLine }
                .Run(args.Where(a => !a.Equals("--low-priority", StringComparison.OrdinalIgnoreCase)).ToArray(), StopOnCtrlC());
            return Print(text, code);
        }
        catch (OperationCanceledException) { return Print("Stopped.", Failed); }
    }

    /// <summary>Until this command is done, other programs go first.</summary>
    private static void GoLast() => _ = new Core.Video.LowPriority();

    // ------------------------------------------------------------------ index

    internal static int Index(string[] args)
    {
        if (args.Length != 1) return Print("Name the folder to index.\n\n" + HelpText, Usage);
        var folder = Path.GetFullPath(args[0]);
        if (!Directory.Exists(folder)) return Print("The folder does not exist: " + folder, Failed);
        try
        {
            var guides = GuideIndex.Find(folder);
            var path = Path.Combine(folder, GuideIndex.FileName);
            ResilientIO.WriteAtomic(path, s => s.Write(new UTF8Encoding(false).GetBytes(GuideIndex.Write(folder, guides))));
            return Print($"Wrote {path} ({guides.Count} {(guides.Count == 1 ? "guide" : "guides")}).");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Print("The index could not be written: " + ex.Message, Failed);
        }
    }

    // ------------------------------------------------------------------ console

    /// <summary>The app is a windows program; to print in the terminal it was started from, it joins that console.</summary>
    private static void AttachToParentConsole()
    {
        if (Console.IsOutputRedirected) return;
        if (AttachConsole(-1))
        {
            var stdout = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
            Console.SetOut(stdout);
            Console.SetError(new StreamWriter(Console.OpenStandardError()) { AutoFlush = true });
            Console.WriteLine();
        }
    }

    [DllImport("kernel32.dll")]
    private static extern bool AttachConsole(int processId);
}
