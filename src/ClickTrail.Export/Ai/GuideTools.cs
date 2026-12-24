using System.Text;
using ClickTrail.Core.Editing;
using ClickTrail.Core.Model;
using ClickTrail.Core.Settings;
using ClickTrail.Core.Storage;
using ClickTrail.Core.Text;
using ClickTrail.Core.Video;

namespace ClickTrail.Export.Ai;

/// <summary>
/// What can be done with the words of a recorded guide from the command line (<c>ClickTrail guide …</c>): put them into
/// another language, by hand or with the text helper, and have its steps and introduction written. The project named is
/// never changed: each makes a new one.
/// </summary>
public sealed class GuideTools
{
    public const string Help = """
          ClickTrail guide words <project.ctrail> --to <language> --out <words.json> [--fill] [--overwrite]
              The guide's words in one file, to be put into another language; --fill has the text helper do it.
          ClickTrail guide translate <project.ctrail> <words.json> --out <new.ctrail> [--overwrite]
              The guide in that language, as a project of its own, to look through and save in any format.
          ClickTrail guide rewrite <project.ctrail> --out <new.ctrail> [--all] [--overwrite]
              The steps written as clear instructions by the text helper (--all: also the ones you wrote yourself).
          ClickTrail guide intro <project.ctrail> --out <new.ctrail> [--overwrite]
              A title and a short introduction, written by the text helper.
          ClickTrail guide library [--library <folder>]
              The steps that are kept in the step library, to be used in many guides.
          ClickTrail guide keep <project.ctrail> --steps <numbers> --name <name> [--library <folder>] [--overwrite]
              Keeps steps, such as 2-5, in the step library under a name, with their screenshots.
          ClickTrail guide insert <project.ctrail> <name> --out <new.ctrail> [--after <step>] [--library <folder>] [--overwrite]
              The guide with kept steps put in after a step (0: at the start; without --after: at the end).
              Instead of a name, another project can be given: all its steps are put in.
          ClickTrail guide names <project.ctrail> --out <new.ctrail> [--names <file.names.json>] [--overwrite]
              The guide with what its shortcuts do and with your own names for controls (Tools > Names for programs).
        """;

    private const int Usage = 1, Failed = 2;

    /// <summary>The text helper, made when it is first needed (it says why when it cannot be used); null where there is none.</summary>
    public Func<ITextHelper>? Helper { get; init; }

    /// <summary>Tells how far the text helper is.</summary>
    public Action<string>? Tell { get; init; }

    /// <summary>The folder of the step library when none is given; null for ClickTrail's own.</summary>
    public Func<string?>? Library { get; init; }

    /// <summary>The names of programs' shortcuts and controls when no file is given; null for the well-known ones alone.</summary>
    public Func<StepNaming>? Names { get; init; }

    /// <summary>Whether files of a kind ("ctrail", "json") may be saved here: an organisation can keep it to some kinds.</summary>
    public Func<string, bool> Allows { get; init; } = _ => true;

    public (string Text, int Code) Run(string[] args, CancellationToken ct = default)
    {
        try { return Do(args, ct); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ExportException or ArgumentException or TextHelperException or System.Text.Json.JsonException)
        {
            return (ex.Message, Failed);
        }
    }

    private (string Text, int Code) Do(string[] args, CancellationToken ct)
    {
        var files = new List<string>();
        string? to = null, output = null, steps = null, name = null, library = null, after = null, names = null;
        bool fill = false, all = false, overwrite = false;
        for (int i = 1; i < args.Length; i++)
        {
            switch (args[i].ToLowerInvariant())
            {
                case "--to" when i + 1 < args.Length: to = args[++i]; break;
                case "--out" or "-o" when i + 1 < args.Length: output = args[++i]; break;
                case "--steps" when i + 1 < args.Length: steps = args[++i]; break;
                case "--name" when i + 1 < args.Length: name = args[++i]; break;
                case "--library" when i + 1 < args.Length: library = args[++i]; break;
                case "--names" when i + 1 < args.Length: names = args[++i]; break;
                case "--after" when i + 1 < args.Length: after = args[++i]; break;
                case "--fill": fill = true; break;
                case "--all": all = true; break;
                case "--overwrite": overwrite = true; break;
                default:
                    if (args[i].StartsWith('-')) return ("Unknown option, or one without its value: " + args[i] + "\n\n" + Help, Usage);
                    files.Add(args[i]);
                    break;
            }
        }
        string command = args.Length > 0 ? args[0].ToLowerInvariant() : "";
        if (command is not ("words" or "translate" or "rewrite" or "intro" or "library" or "keep" or "insert" or "names")) return (Help, Usage);
        if (command == "library") return ListLibrary(new StepLibrary(library ?? Library?.Invoke()));
        if (files.Count == 0) return ("Name the project (.ctrail).\n\n" + Help, Usage);
        if (!File.Exists(files[0])) return ("The project does not exist: " + files[0], Failed);
        if (command == "keep")
        {
            if (!Allows("ctrail")) return ("Your organisation does not allow saving this type.", Failed);
            return Keep(files[0], steps, name, new StepLibrary(library ?? Library?.Invoke()), overwrite);
        }
        if (output is null) return (command == "words" ? "Add --out <words.json>." : "Add --out <new.ctrail>: the project it is made from stays as it is.", Usage);
        if (!Allows(command == "words" ? "json" : "ctrail")) return ("Your organisation does not allow saving this type.", Failed);
        return command switch
        {
            "words" => Words(files[0], to, Path.GetFullPath(output), fill, overwrite, ct),
            "translate" => Translate(files, output, overwrite, ct),
            "insert" => Insert(files, after, output, new StepLibrary(library ?? Library?.Invoke()), overwrite, ct),
            "names" => Name(files[0], names, output, overwrite, ct),
            "rewrite" => Rewrite(files[0], output, all, overwrite, ct),
            _ => Introduce(files[0], output, overwrite, ct),
        };
    }

    // ------------------------------------------------------------------------------------------------ words

    private (string, int) Words(string project, string? to, string path, bool fill, bool overwrite, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(to)) return ("Add --to <language>, such as --to fr.", Usage);
        WordsFile? before = null;
        if (File.Exists(path))
        {
            // Made again: the translations it has are kept. Any other file stays unless told.
            try { before = WordsFile.FromFile(path); } catch (InvalidDataException) { }
            if (before is not null && !LanguageCodes.Same(before.To, to)) return ($"\"{path}\" holds the words in {LanguageCodes.NativeName(before.To)}. Name another file for {LanguageCodes.NativeName(to)}.", Failed);
            if (before is null && !overwrite) return ($"\"{path}\" already exists. Add --overwrite to replace it.", Failed);
        }
        using var doc = ProjectFile.Open(project);
        var words = GuideTexts.Collect(doc.Session, to, before);
        var filled = fill ? Fill(Helper, words, Tell, ct) : default;
        ResilientIO.WriteAtomic(path, s => s.Write(new UTF8Encoding(false).GetBytes(words.ToJson())));
        var said = new StringBuilder("Saved ").Append(path).Append('\n').Append(words.Texts.Count).Append(" texts to put into ").Append(LanguageCodes.NativeName(to));
        if (words.Done > 0) said.Append(", ").Append(words.Done).Append(" of them translated").Append(fill ? "" : " already");
        said.Append('.').Append(filled.Said);
        string next = $"ClickTrail guide translate {Path.GetFileName(project)} {Path.GetFileName(path)} --out {Path.GetFileNameWithoutExtension(project)}.{words.To}.ctrail";
        said.Append(fill ? "\nRead the translations through, then: " : "\nFill in each \"translation\" (leave it empty to keep the text as it is), then: ").Append(next);
        return (said.ToString(), filled.Stopped ? Failed : 0);
    }

    /// <summary>
    /// Has the text helper fill in a words file. What it did is kept when it has to stop, so that the same command goes on
    /// from there.
    /// </summary>
    internal static (string Said, bool Stopped) Fill(Func<ITextHelper>? helper, WordsFile words, Action<string>? tell, CancellationToken ct)
    {
        if (helper is null) throw new TextHelperException("The text helper cannot be used here: fill in each \"translation\" yourself.");
        var h = helper();
        try
        {
            var progress = tell is null ? null : new Relay(p => tell($"{p.Done} of {p.All} texts"));
            var (filled, notes) = TextTasks.FillAsync(h, words, progress, ct).GetAwaiter().GetResult();
            var said = new StringBuilder(filled == 0 ? "" : $"\nThe text helper filled in {filled}{(h.OnThisComputer ? ", on this computer" : "")}.");
            if (notes.Count > 0) said.Append("\nStill to do:\n• ").Append(string.Join("\n• ", notes.Take(20))).Append(notes.Count > 20 ? $"\n… and {notes.Count - 20} more" : "");
            return (said.ToString(), false);
        }
        catch (TextHelperException ex) when (words.Done > 0) { return ("\nThe text helper stopped: " + ex.Message + "\nWhat it did is kept: the same command goes on from there.", true); }
        finally { (h as IDisposable)?.Dispose(); }
    }

    private sealed class Relay(Action<(int Done, int All)> report) : IProgress<(int Done, int All)>
    {
        public void Report((int Done, int All) value) => report(value);
    }

    // ------------------------------------------------------------------------------------------------ new projects

    private (string, int) Translate(List<string> files, string output, bool overwrite, CancellationToken ct)
    {
        if (files.Count < 2 || !File.Exists(files[1])) return (files.Count < 2 ? "Name the words file too (made with \"guide words\")." : "The words file does not exist: " + files[1], Usage);
        var words = WordsFile.FromFile(files[1]);
        if (words.Done == 0) return ("The words file has no translations yet: fill in each \"translation\".", Failed);
        var said = new StringBuilder();
        var saved = Change(files[0], output, overwrite, session =>
        {
            var made = GuideTexts.Translate(session, words);
            if (made.Put == 0 && made.Session.FixedWords is null) throw new InvalidDataException("None of the words file's translated texts is in this guide.");
            said.Append(made.Put).Append(made.Put == 1 ? " text is" : " texts are").Append(" now in ").Append(LanguageCodes.NativeName(words.To)).Append('.');
            if (made.Left.Count > 0) said.Append("\nNot translated yet, so as before:\n• ").Append(string.Join("\n• ", made.Left.Take(20))).Append(made.Left.Count > 20 ? $"\n… and {made.Left.Count - 20} more" : "");
            return made.Session;
        }, ct);
        return (said.Append('\n').Append(saved).ToString(), 0);
    }

    private (string, int) Rewrite(string project, string output, bool all, bool overwrite, CancellationToken ct)
    {
        if (Helper is null) throw new TextHelperException("The text helper cannot be used here.");
        var said = new StringBuilder();
        var helper = Helper();
        try
        {
            var saved = Change(project, output, overwrite, session =>
            {
                var progress = Tell is null ? null : new Relay(p => Tell($"{p.Done} of {p.All} steps"));
                var (steps, notes) = TextTasks.RewriteAsync(helper, session, all, progress, ct).GetAwaiter().GetResult();
                if (steps.Count == 0) throw new TextHelperException(notes.Count > 0 ? "No step was written anew:\n• " + string.Join("\n• ", notes.Take(20)) : all ? "The guide has no steps to write." : "Every step has a text you wrote yourself. Add --all to have those written too.");
                TextTasks.Put(session, steps);
                foreach (var s in steps) said.Append(s.Number).Append(". ").Append(s.Before).Append("\n   → ").Append(s.After).Append('\n');
                foreach (var n in notes) said.Append("• ").Append(n).Append('\n');
                return session;
            }, ct);
            return (said.Append(saved).Append("\nRead the steps through before you share the guide.").ToString(), 0);
        }
        finally { (helper as IDisposable)?.Dispose(); }
    }

    private (string, int) Introduce(string project, string output, bool overwrite, CancellationToken ct)
    {
        if (Helper is null) throw new TextHelperException("The text helper cannot be used here.");
        var said = new StringBuilder();
        var helper = Helper();
        try
        {
            var saved = Change(project, output, overwrite, session =>
            {
                var (title, intro) = TextTasks.IntroductionAsync(helper, session, ct).GetAwaiter().GetResult();
                // A title the user gave stays.
                if (string.IsNullOrWhiteSpace(session.Title)) session.Title = title;
                session.Summary = intro;
                said.Append(session.DisplayTitle).Append("\n\n").Append(intro).Append("\n\n");
                return session;
            }, ct);
            return (said.Append(saved).Append("\nRead it through before you share the guide.").ToString(), 0);
        }
        finally { (helper as IDisposable)?.Dispose(); }
    }

    /// <summary>Gives the steps the names their programs' shortcuts and controls have.</summary>
    private (string, int) Name(string project, string? file, string output, bool overwrite, CancellationToken ct)
    {
        if (file is not null && !File.Exists(file)) return ("The file with names does not exist: " + file, Failed);
        var naming = file is not null ? new StepNaming(new[] { NamingProfiles.Read(file) }) : Names?.Invoke() ?? StepNaming.Known;
        var said = new StringBuilder();
        var saved = Change(project, output, overwrite, session =>
        {
            foreach (var step in session.Steps)
            {
                string before = step.Description;
                if (!naming.Rename(step)) continue;
                said.Append(step.Number).Append(". ").Append(before).Append(step.Description == before ? "" : "\n   → " + step.Description).Append('\n');
            }
            if (said.Length == 0) said.Append("No step has a shortcut or a control with another name.\n");
            return session;
        }, ct);
        return (said.Append(saved).ToString(), 0);
    }

    // ------------------------------------------------------------------------------------------------ the step library

    private static (string, int) ListLibrary(StepLibrary library)
    {
        var kept = library.List(out int unread);
        var said = new StringBuilder(kept.Count == 0 ? "Nothing is kept in " : "Kept in ").Append(library.Folder);
        foreach (var k in kept) said.Append("\n• ").Append(k.Name).Append(" (").Append(k.Size).Append(") ").Append(k.Texts[0].ReplaceLineEndings(" "));
        if (unread > 0) said.Append('\n').Append(unread).Append(unread == 1 ? " file could not be read." : " files could not be read.");
        return (said.ToString(), 0);
    }

    private static (string, int) Keep(string project, string? steps, string? name, StepLibrary library, bool overwrite)
    {
        if (steps is null) return ("Say which steps: --steps 2-5.", Usage);
        if (string.IsNullOrWhiteSpace(name)) return ("Give them a name: --name \"Sign in\".", Usage);
        if (File.Exists(library.FileOf(name)) && !overwrite) return ($"The library already has steps named \"{name}\". Add --overwrite to replace them.", Failed);
        KeptSteps? kept = null;
        string problem = "";
        WithProject(project, (session, store) =>
        {
            if (StepNumbers.TryParse(steps, session.Steps.Count, out var numbers, out problem))
                kept = library.Keep(session, numbers, name, s => store.ResolveScreenshot(session.Id, s.ScreenshotFile), overwrite);
        });
        return kept is null ? (problem, Usage) : ($"Kept \"{kept.Name}\" ({kept.Size}) in {kept.File}", 0);
    }

    private static (string, int) Insert(List<string> files, string? after, string output, StepLibrary library, bool overwrite, CancellationToken ct)
    {
        if (files.Count < 2) return ("Say what to put in: the name of kept steps, or another project.", Usage);
        var kept = library.Find(files[1]) ?? (File.Exists(files[1]) ? StepLibrary.TryRead(files[1]) : null);
        if (kept is null)
        {
            var names = library.List().Select(k => k.Name).ToList();
            return ($"The library has no steps named \"{files[1]}\". " + (names.Count == 0 ? "Nothing is kept in " + library.Folder + "." : "It has: " + string.Join(", ", names) + "."), Failed);
        }
        int? follow = null;
        if (after is not null)
        {
            if (!int.TryParse(after, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int n)) return ("--after needs the number of a step; 0 is the start.", Usage);
            follow = n;
        }
        int put = 0, at = 0;
        var saved = Change(files[0], output, overwrite, (session, store) =>
        {
            at = follow ?? session.Steps.Count;
            if (at > session.Steps.Count) throw new ArgumentException(session.Steps.Count == 1 ? "The guide has only step 1." : $"The guide has {session.Steps.Count} steps.");
            using var from = ProjectFile.Open(kept.File);
            put = new ReviewEditor(store).InsertSteps(session, at + 1, from.Session.Steps, from.ReadScreenshot);
            return session;
        }, ct);
        return ($"Put in {(put == 1 ? "1 step" : put + " steps")} (\"{kept.Name}\") {(at == 0 ? "at the start" : "after step " + at)}.\n{saved}", 0);
    }

    /// <summary>Makes a new project from another, with its pictures.</summary>
    private static string Change(string project, string output, bool overwrite, Func<RecordingSession, RecordingSession> change, CancellationToken ct) =>
        Change(project, output, overwrite, (session, _) => change(session), ct);

    private static string Change(string project, string output, bool overwrite, Func<RecordingSession, IRecordingStore, RecordingSession> change, CancellationToken ct)
    {
        var path = Path.GetFullPath(output);
        if (!path.EndsWith(ProjectFile.Extension, StringComparison.OrdinalIgnoreCase)) throw new ArgumentException($"Give --out as a project ({ProjectFile.Extension}).");
        if (path.Equals(Path.GetFullPath(project), StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("Name a new file with --out: the project it is made from stays as it is.");
        if (File.Exists(path) && !overwrite) throw new IOException($"\"{path}\" already exists. Add --overwrite to replace it.");
        string saved = "";
        WithProject(project, (read, store) =>
        {
            var session = change(read, store);
            var result = new RecordingExporter(store).ExportAsync(new ExportRequest(session, path, ExportFormat.Project, overwrite), cancellationToken: ct).GetAwaiter().GetResult();
            saved = "Saved " + result.OutputPath;
        });
        return saved;
    }

    /// <summary>Opens a project in a private working folder that is removed afterwards.</summary>
    private static void WithProject(string project, Action<RecordingSession, IRecordingStore> use)
    {
        var work = Path.Combine(Path.GetTempPath(), "ClickTrail-guide-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new FileRecordingStore(work);
            use(ProjectFile.Import(project, store), store);
        }
        finally
        {
            try { if (Directory.Exists(work)) Directory.Delete(work, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}
