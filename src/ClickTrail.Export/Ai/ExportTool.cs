using ClickTrail.Core.Settings;
using ClickTrail.Core.Storage;
using ClickTrail.Core.Studio;

namespace ClickTrail.Export.Ai;

/// <summary>
/// Saves guides from the command line (<c>ClickTrail export …</c>): one guide as one file, or many guides, each as every
/// kind of file that is named. The guides themselves are never changed.
/// </summary>
/// <param name="settings">How guides are saved, as in the app.</param>
/// <param name="templates">The folder with the person's own templates of documents.</param>
public sealed class ExportTool(GuideSaver saver, RecorderSettings settings, OrganizationPolicy policy, string templates)
{
    public const string Help = """
          ClickTrail export <project.ctrail> [--format md|mdzip|docx|pdf|html|htmlzip|mht|txt|json|wiki|ps1|mp4|gif|wav|m4a] [--out <path>] [--overwrite]
                 [--template <name or file>] [--wiki equals|numbered] [--hide]
              Saves a project in another format without opening the window (default: md next to the project).
              --template: how DOCX, PDF and web pages look: Plain, Work instruction, Handout, Checklist, Report, or
              your own (a .look.json file). --wiki: headings as == Heading == or as h2. Heading.
              ps1 is a draft of a script that does the steps by itself; it does nothing until it is told to.
              --hide: what looks private (addresses, keys, ids, names of accounts, your own words) is blacked out in the
              screenshots and replaced in the texts of what is saved; the project itself stays as it is.
          ClickTrail export <project or folder>... --format <several, as docx,pdf,mp4> [--folder <folder>] [--overwrite] [--low-priority]
              Saves many projects, each in every format named, one after another: a folder means all projects in it, and
              names can have * in them (*.ctrail). Without --folder, each file goes next to its project. One that cannot be
              saved is told at the end; the others are saved all the same. --low-priority: other programs go first.
        """;

    private const int Usage = 1, Failed = 2;

    /// <summary>Tells how far it is.</summary>
    public Action<string>? Tell { get; init; }

    public (string Text, int Code) Run(string[] args, CancellationToken ct = default)
    {
        string? format = null, output = null, folder = null, template = null, wiki = null;
        bool overwrite = false, hide = false;
        var named = new List<string>();
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i].ToLowerInvariant())
            {
                case "--format" or "-f" when i + 1 < args.Length: format = args[++i]; break;
                case "--out" or "-o" when i + 1 < args.Length: output = args[++i]; break;
                case "--folder" when i + 1 < args.Length: folder = args[++i]; break;
                case "--template" when i + 1 < args.Length: template = args[++i]; break;
                case "--wiki" when i + 1 < args.Length: wiki = args[++i]; break;
                case "--overwrite": overwrite = true; break;
                case "--hide": hide = true; break;
                default:
                    if (args[i].StartsWith('-')) return ("Unknown option, or one without its value: " + args[i] + "\n\n" + Help, Usage);
                    named.Add(args[i]);
                    break;
            }
        }
        if (named.Count == 0) return ("Name the project to export.\n\n" + Help, Usage);
        var forms = new List<ExportFormat>();
        foreach (var name in (format ?? "md").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (ExportFormats.Find(name) is not { } form) return ($"Unknown format \"{name}\". Use one of: {string.Join(", ", Enum.GetValues<ExportFormat>().Select(ExportFormats.Name))}.", Usage);
            if (!policy.AllowsFormat(ExportFormats.Name(form)))
                return ($"Your organisation does not allow saving as {ExportFormats.Name(form)}. Allowed: {string.Join(", ", policy.AllowedFormats)}.", Failed);
            if (!forms.Contains(form)) forms.Add(form);
        }
        if (forms.Count == 0) return ("Name a format after --format.", Usage);
        if (wiki is not null && wiki.ToLowerInvariant() is not ("equals" or "numbered"))
            return ("--wiki is \"equals\" (== Heading ==) or \"numbered\" (h2. Heading).", Usage);
        var with = hide ? settings with { Privacy = (settings.Privacy ?? PrivacyOptions.Defaults) with { CheckBeforeSaving = true, HideWithoutAsking = true } } : settings;
        _hide = hide;
        try { if (template is not null) with = with with { Look = DocumentLook.Find(template, templates).WithColoursOf(settings.Look ?? DocumentLook.Plain) }; }
        catch (InvalidDataException ex) { return (ex.Message, Usage); }
        if (wiki is not null) with = with with { Markdown = (settings.Markdown ?? MarkdownOptions.Defaults) with { Wiki = wiki.Equals("numbered", StringComparison.OrdinalIgnoreCase) ? WikiMarkup.Numbered : WikiMarkup.Equals } };

        var guides = new List<string>();
        foreach (var name in named)
        {
            var files = Files(name);
            if (files.Count == 0) return (Directory.Exists(name) ? $"The folder has no projects (.ctrail): {name}" : "The project does not exist: " + name, Failed);
            guides.AddRange(files.Where(f => !guides.Contains(f, StringComparer.OrdinalIgnoreCase)));
        }
        if (output is not null && folder is not null) return ("Use --out for one file, or --folder for many, not both.", Usage);
        if (output is not null && (guides.Count > 1 || forms.Count > 1)) return ("--out names one file. Use --folder <folder> to save several.", Usage);
        var orders = output is not null ? new[] { new SaveOrder(guides[0], Path.GetFullPath(output), forms[0]) }
            : GuideSaver.Plan(guides.Select(g => (g, Path.GetFileNameWithoutExtension(g))).ToList(), forms, folder is null ? null : Path.GetFullPath(folder));
        return orders.Count == 1 ? One(orders[0], with, overwrite, ct) : Many(orders, with, overwrite, ct);
    }

    private bool _hide;

    /// <summary>The projects a name on the command line means: itself, those in a folder, or those a pattern fits.</summary>
    private static List<string> Files(string name)
    {
        if (Directory.Exists(name)) return Directory.EnumerateFiles(name, "*.ctrail").Order(StringComparer.CurrentCultureIgnoreCase).Select(Path.GetFullPath).ToList();
        if (name.IndexOfAny(['*', '?']) < 0) return File.Exists(name) ? new() { Path.GetFullPath(name) } : new();
        var folder = Path.GetDirectoryName(name) is { Length: > 0 } f ? f : ".";
        return !Directory.Exists(folder) ? new()
            : Directory.EnumerateFiles(folder, Path.GetFileName(name)).Where(GuideSaver.IsGuide).Order(StringComparer.CurrentCultureIgnoreCase).Select(Path.GetFullPath).ToList();
    }

    private (string Text, int Code) One(SaveOrder order, RecorderSettings with, bool overwrite, CancellationToken ct)
    {
        if (IsThere(order) && !overwrite) return ($"\"{order.Output}\" already exists. Add --overwrite to replace it.", Failed);
        var (text, code) = Save(order, with, overwrite, ct);
        return code == 0 ? ("Saved " + text, 0) : ("The export failed: " + text, code);
    }

    private (string Text, int Code) Many(IReadOnlyList<SaveOrder> orders, RecorderSettings with, bool overwrite, CancellationToken ct)
    {
        var (lines, not) = (new List<string>(), new List<string>());
        for (int i = 0; i < orders.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var order = orders[i];
            Tell?.Invoke($"{i + 1} of {orders.Count}: {order.Output}");
            var (text, code) = IsThere(order) && !overwrite ? ("it is there already. Add --overwrite to replace it.", Failed) : Save(order, with, overwrite, ct);
            if (code == 0) lines.Add("Saved " + text); else not.Add($"Not saved: {order.Output}: {text}");
        }
        lines.AddRange(not);
        lines.Add(not.Count == 0 ? $"{orders.Count} files saved." : $"{orders.Count - not.Count} of {orders.Count} files saved.");
        return (string.Join('\n', lines), not.Count == 0 ? 0 : Failed);
    }

    private static bool IsThere(SaveOrder order) => File.Exists(order.Output) && !RecordingExporter.MakesFolder(order.Format);

    private (string Text, int Code) Save(SaveOrder order, RecorderSettings with, bool overwrite, CancellationToken ct)
    {
        try
        {
            if (Path.GetDirectoryName(order.Output) is { } folder) Directory.CreateDirectory(folder);
            // A person who starts a command knows the guide; an organisation's rule holds all the same.
            var (made, steps) = saver.SaveAsync(order, with, overwrite, check: _hide || policy.CheckBeforeSaving == true, ct: ct).GetAwaiter().GetResult();
            // Text has no screenshots in it, though the guide has some.
            string pictures = !GuideSaver.ShowsPictures(order.Format) ? "" : $", {made.ScreenshotsWritten} {(made.ScreenshotsWritten == 1 ? "screenshot" : "screenshots")}";
            return ($"{made.OutputPath} ({steps} {(steps == 1 ? "step" : "steps")}{pictures}).{(!_hide && policy.HideWithoutAsking != true && policy.CheckBeforeSaving != true ? "" : made.Note is { Length: > 0 } note ? "\n" + note : _hide || policy.HideWithoutAsking == true ? "\nNothing private was found." : "")}", 0);
        }
        catch (LookFirstException ex)
        {
            return (ex.Message + (_hide ? ". Open the project in ClickTrail and look at these places." : ". Your organisation has guides checked before they are saved: open the project in ClickTrail, look at these places, and save it there."), Failed);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ExportException or System.Text.Json.JsonException or NotSupportedException)
        {
            return (ex.Message, Failed);
        }
    }
}
