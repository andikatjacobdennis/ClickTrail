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
/// llms.txt index of a folder of guides) and <c>help</c>.
/// </summary>
internal static class CommandLine
{
    public const int Ok = 0, Usage = 1, Failed = 2;

    private static readonly string[] Commands = { "mcp", "export", "index", "help", "--help", "-h", "/?", "--version" };

    public static bool IsCommand(string[] args) =>
        args.Length > 0 && Commands.Contains(args[0], StringComparer.OrdinalIgnoreCase);

    public static int Run(string[] args)
    {
        var command = args[0].ToLowerInvariant();
        if (command == "mcp") return RunMcp(args.Skip(1).ToArray());
        AttachToParentConsole();
        try
        {
            return command switch
            {
                "export" => Export(args.Skip(1).ToArray()),
                "index" => Index(args.Skip(1).ToArray()),
                "--version" => Print(Version()),
                _ => Print(HelpText),
            };
        }
        finally
        {
            Console.Out.Flush();
        }
    }

    private static string Version() => typeof(CommandLine).Assembly.GetName().Version?.ToString(3) ?? "2.0.0";

    private static int Print(string text, int code = Ok)
    {
        (code == Ok ? Console.Out : Console.Error).WriteLine(text);
        return code;
    }

    internal const string HelpText = """
        ClickTrail command line

          ClickTrail mcp [--allow-unchecked-screenshots]
              Serves recordings to AI assistants over standard input/output (Model Context Protocol).
              Tools: list_recordings, get_recording, search_steps, get_step_screenshot.
              Private information is masked; screenshots are only sent after a privacy check on this computer.

          ClickTrail export <project.ctrail> [--format md|mdzip|docx|pdf|html|htmlzip|mht|txt|json|mp4|gif|wav] [--out <path>] [--overwrite]
              Saves a project in another format without opening the window (default: md next to the project).

          ClickTrail index <folder>
              Writes llms.txt in the folder: a list of the guides in it, for AI assistants.

          ClickTrail <project.ctrail>
              Opens the project in ClickTrail (in the running copy if there is one).

          ClickTrail /start | /stop [/output <file>] [/sc 0|1] [/maxsc <n>] [/gui 0|1]
              Options of the old step recorder that came with Windows: start or stop recording in the running copy,
              save on /stop to a file (its extension picks the type), screenshots on or off, how many to keep, and
              whether the window is shown.

          ClickTrail help | --version
        """;

    // ------------------------------------------------------------------ mcp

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
        var settings = new JsonFileSettingsService();
        var recent = new RecentFiles();
        var server = new McpServer(new Windows.SystemTextRecognizer(), () => recent.Items,
            (settings.Current.Privacy ?? PrivacyOptions.Defaults).CustomTerms, allowUnchecked, Version());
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

    private static readonly Dictionary<string, (ExportFormat Format, string Extension)> Formats = new(StringComparer.OrdinalIgnoreCase)
    {
        ["md"] = (ExportFormat.Markdown, ".md"),
        ["markdown"] = (ExportFormat.Markdown, ".md"),
        ["mdzip"] = (ExportFormat.MarkdownZip, ".zip"),
        ["docx"] = (ExportFormat.Docx, ".docx"),
        ["pdf"] = (ExportFormat.Pdf, ".pdf"),
        ["html"] = (ExportFormat.Html, ".html"),
        ["htmlzip"] = (ExportFormat.HtmlZip, ".zip"),
        ["mht"] = (ExportFormat.MhtmlZip, ".zip"),
        ["zip"] = (ExportFormat.MhtmlZip, ".zip"),
        ["txt"] = (ExportFormat.Text, ".txt"),
        ["text"] = (ExportFormat.Text, ".txt"),
        ["json"] = (ExportFormat.Json, ".json"),
        ["mp4"] = (ExportFormat.Mp4, ".mp4"),
        ["gif"] = (ExportFormat.Gif, ".gif"),
        ["wav"] = (ExportFormat.Wav, ".wav"),
    };

    internal static int Export(string[] args)
    {
        string? project = null, format = "md", output = null;
        bool overwrite = false;
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i].ToLowerInvariant())
            {
                case "--format" or "-f" when i + 1 < args.Length: format = args[++i]; break;
                case "--out" or "-o" when i + 1 < args.Length: output = args[++i]; break;
                case "--overwrite": overwrite = true; break;
                default:
                    if (project is null && !args[i].StartsWith('-')) project = args[i];
                    else return Print("Unknown option: " + args[i] + "\n\n" + HelpText, Usage);
                    break;
            }
        }
        if (project is null) return Print("Name the project to export.\n\n" + HelpText, Usage);
        if (!Formats.TryGetValue(format, out var f)) return Print($"Unknown format \"{format}\". Use one of: {string.Join(", ", Formats.Keys)}.", Usage);
        var policy = Windows.PolicyReader.Read();
        if (!policy.AllowsFormat(ExportFormats.Name(f.Format)))
            return Print($"Your organisation does not allow saving as {ExportFormats.Name(f.Format)}. Allowed: {string.Join(", ", policy.AllowedFormats)}.", Failed);
        if (!File.Exists(project)) return Print("The project does not exist: " + project, Failed);

        output ??= Path.Combine(Path.GetDirectoryName(Path.GetFullPath(project))!, Path.GetFileNameWithoutExtension(project) + f.Extension);
        if (File.Exists(output) && !overwrite && f.Format != ExportFormat.Markdown)
            return Print($"\"{output}\" already exists. Add --overwrite to replace it.", Failed);

        // The project is imported into a private working folder that is removed afterwards.
        var work = Path.Combine(Path.GetTempPath(), "ClickTrail-export-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new FileRecordingStore(work);
            var session = ProjectFile.Import(project, store);
            var userSettings = new JsonFileSettingsService().Current;
            var result = new RecordingExporter(store, new Windows.VideoWriter(new Windows.ComputerVoices(new Windows.NaturalVoices(), new Windows.SystemNarrator())), new Windows.ImageResizer(), new Windows.SystemPdfFonts())
                .ExportAsync(new ExportRequest(session, output, f.Format, overwrite, userSettings.Video ?? Core.Video.VideoOptions.Defaults,
                    userSettings.LogoPath, userSettings.MaxImageWidth)).GetAwaiter().GetResult();
            return Print($"Saved {result.OutputPath} ({session.Steps.Count} steps, {result.ScreenshotsWritten} screenshots).");
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ExportException
                                       or System.Text.Json.JsonException or NotSupportedException)
        {
            return Print("The export failed: " + ex.Message, Failed);
        }
        finally
        {
            try { if (Directory.Exists(work)) Directory.Delete(work, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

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
