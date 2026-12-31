using System.Globalization;
using System.Text;
using ClickTrail.Core.Storage;
using ClickTrail.Core.Studio;
using ClickTrail.Core.Video;

namespace ClickTrail.Export.Ai;

/// <summary>
/// What can be done with compositions themselves (look at one, compare, tidy, search and edit), for the command line
/// (<c>ClickTrail video …</c>) and for AI assistants (the <c>video_files</c> tool): the same commands with the same options.
/// </summary>
public sealed partial class VideoTools
{
    private readonly Func<VideoStudio> _studio;
    private readonly VersionHistory _history;

    public VideoTools(Func<VideoStudio> studio, VersionHistory? history = null)
    {
        _studio = studio;
        _history = history ?? new VersionHistory(VersionHistory.DefaultFolder);
    }

    /// <summary>What a command says, and how it ended (0 done, 1 wrongly asked, 2 could not be done).</summary>
    public readonly record struct Outcome(string Text, int Code = 0);

    private const int Usage = 1, Failed = 2;

    private static Outcome Say(string text, int code = 0) => new(text, code);

    /// <summary>The commands, with what each does.</summary>
    public const string Help = """
          ClickTrail video contact <composition.json> --out <sheet.png> [--overwrite]
              One picture with a frame of every scene, to see the look of the whole video at a glance.
          ClickTrail video effects --out <sheet.png> [--overwrite]
              Every effect, change of scene and thing in the air on one sample scene, each with its name and settings.
          ClickTrail video model <model.obj|.stl|.ply|.gltf|.glb> [--up y|z]
              What is in a file with a 3D model: its parts by name, their sizes, triangles and pictures.
          ClickTrail video frames <composition.json> --out <folder> [--from <time>] [--to <time>] [--every <n>]
              Saves frames as numbered pictures (clear where nothing is drawn, when canvas.transparent is on).
          ClickTrail video compare <before.json> <after.json>  |  compare <composition.json> [--version <n>|last]
              What changed between two compositions, scene by scene, or since an earlier version kept of one.
          ClickTrail video versions <composition.json>  |  restore <composition.json> --version <n> [--out <file.json>]
              The versions kept each time it was checked or rendered after a change; goes back to one.
          ClickTrail video collect <composition.json> --out <folder> [--overwrite]
              Copies the composition and every picture, sound and recording it names into one folder.
          ClickTrail video relink <composition.json> --in <folder> [--out <file.json>]
              Finds files that are not where the composition says, by name, and points to them again.
          ClickTrail video find "<words>" --in <folder>
              The videos (compositions and playlists) in a folder that say, show or explain the words, and when.
          ClickTrail video replace <composition.json> --find "<words>" --with "<words>" [--whole-words] [--match-case] [--out <file.json>]
              Finds and replaces across every scene's text and code; comments and layout of the file stay.
          ClickTrail video scenes <composition.json> --copy <n> | --remove <n> | --move <n> --to <m> | --join <n> | --split <n> --after <sentence>
              Copies, removes, moves, joins (with the next) or splits a scene; what is timed to words goes along.
          ClickTrail video accent <composition.json> [--out <file.json>]
              Sets the brand's accent colour from its logo, strong enough to be read on the video's background.
          ClickTrail video titles <composition.json>
              Titles and opening lines to choose from, within video sites' lengths, the searched words first.
          ClickTrail video shorts <composition.json> [--count <n>] [--out <folder>]
              Stretches that would make good short clips (a mistake and its fix, a question, an idea drawn), with when
              each is; with --out, a composition for each, cut to a vertical short.
          ClickTrail video revise <composition.json> --out <file.json>
              A short copy for revision: each chapter's key scenes and the recap.
          ClickTrail video article <composition.json> --out <folder> [--overwrite]
              The video as an article (article.html and article.md): its chapters, words, code, stills and questions.
          ClickTrail video slides <composition.json> --out <slides.pdf> [--notes] [--overwrite]
              Its cards, code and drawings as slides, one a scene; with --notes, each with the words said over it.
          ClickTrail video picture <composition.json> --scene <n> --out <file.svg|file.png|file.gif> [--at <seconds>] [--loop <seconds>] [--background <#RRGGBB>|none]
              One scene's drawing on its own, sharp at any size (.svg) or clear at twice the video's size (.png).
              With --loop 6, a 3D scene goes round once in 6 seconds, again and again (.png or .gif).
          ClickTrail video player <composition.json> --out <file.html> [--video <file.mp4>] [--overwrite]
              The page that plays the finished video: chapters, a transcript to search, its questions, places to press.
          ClickTrail video course <playlist.json> --out <folder> [--overwrite]
              A playlist's course files: its page (course.html), map, flashcards, test, common mistakes, glossary and
              a page to print when it is finished.
          ClickTrail video links <composition.json|playlist.json>
              Opens every link the video or playlist names, and says which do not work.
          ClickTrail video tidy <composition.json> [--pause <seconds>] [--take] [--out <file.json>] [--overwrite]
              What could be tidied in the narration: words such as "um", and in your own recordings long pauses and sounds
              that may be an "um", each with where it is. With --take they are left out; the recordings stay as they are.
          ClickTrail video words <composition.json|playlist.json> --to <language> --out <words.json> [--track] [--fill]
              Everything viewers read or hear, in one file to translate. Made again after the video changed, it keeps the
              translations it has. With --track, only what a second language of the same video needs; --fill has the
              text helper of Settings translate what is still open.
          ClickTrail video translate <composition.json|playlist.json> <words.json> --out <file.json> [--track] [--overwrite]
              The video in the other language; with --track, the same video with that language as one more sound track,
              with its captions, title, description and chapters.
          ClickTrail video report <composition.json|playlist.json> --out <report.zip> [--overwrite]
              A file to send when a video does not come out right: the video with every text made up and blank pictures
              of the same size, versions, and the kinds of errors. Nothing in it says what the video is about.
          ClickTrail video from-recording <recording>|last --out <file.json> [--upright] [--voice recorded|computer|none]
                  [--zooms yes|no] [--idle cut|faster|keep] [--typing faster|cut|keep] [--trim yes|no] [--titles yes|no]
                  [--camera bubble|card|side|full|off] [--hide yes|no] [--words "<a>,<b>"] [--blur] [--write-down yes|no]
                  [--resolution <name>] [--overwrite]
              A video made from a recording with a screen video: a scene for each step, with zooms to what was pressed,
              waiting cut out, typing made faster, chapters, and your voice or the steps read by the computer's voice.
              E-mail addresses, keys and the like are covered (and the words you name). Its files are copied beside it.
              What your voice says is written down as the text of the scenes when speech to text is on this computer.
          ClickTrail video import <video.mp4> --out <file.json> [--text <words.txt|captions.srt>] [--title "<title>"]
                  [--voice yes|no] [--pointer <pointer.json>] [--hide yes|no] [--write-down yes|no] [--overwrite]
              Brings in a video you have: scenes where the picture changes or the voice pauses, chapters, its own sound,
              and captions from the text you give, or from what is said in it. Anything can then be added to it.
          ClickTrail video transcribe <recording>|last|<sound or video file> [--out <file.srt|.vtt|.txt|.json>] [--overwrite]
              Writes down what is said, on this computer, with the time of each word (Settings > Video > Speech to text).
          ClickTrail video transcribe <composition.json> [--scenes 2-5] [--again] [--out <file.json>] [--overwrite]
              The same for scenes with a recorded voice: those without a text get it, and the words of the others get the
              times at which they are said. With --again the text that is there is replaced by what is said.
          ClickTrail video tighten <composition.json> [--scenes 2-5] [--zooms yes|no] [--idle cut|faster|keep]
                  [--typing faster|cut|keep] [--again] [--out <file.json>] [--overwrite]
              Works out zooms, cuts and faster parts for scenes that show a recorded screen. Scenes that have some keep
              theirs; with --again all are worked out anew.
          ClickTrail video hide <composition.json> [--words "<a>,<b>"] [--blur] [--out <file.json>] [--overwrite]
              Reads the text on recorded screens, finds e-mail addresses, keys, card numbers and the words you name, and
              covers them for as long as they are seen, also while they scroll. Look through the video before you publish it.
          ClickTrail video retake <composition.json> --scene <n> --with <recording>|<video.mp4>|last [--from <s>] [--to <s>]
                  [--guide <guide.ctrail> --step <n> --guide-out <new.ctrail>] [--hide yes|no] [--out <file.json>] [--overwrite]
              Puts a part you recorded again in the place of one scene's, and its steps into a saved guide.
        """;

    private static readonly HashSet<string> Commands = new(StringComparer.OrdinalIgnoreCase)
    {
        "contact", "frames", "compare", "versions", "restore", "collect", "relink", "find", "replace", "scenes", "accent",
        "titles", "shorts", "revise", "article", "slides", "picture", "player", "course", "links", "words", "translate", "tidy", "report", "effects", "model",
        "from-recording", "import", "tighten", "hide", "retake", "transcribe",
    };

    /// <summary>What a problem report says about the program.</summary>
    public Func<SupportFacts> Facts { get; init; } = () => SupportFacts.Basic();

    /// <summary>Whether files of a kind ("pdf", "html") may be saved here: an organisation can keep it to some kinds.</summary>
    public Func<string, bool> Allows { get; init; } = _ => true;

    /// <summary>The commands' names, for an answer to one that is not here.</summary>
    public static string CommandNames => string.Join(", ", Commands);

    /// <summary>
    /// The command an assistant cannot use: it asks for web pages named in a file, and what an assistant writes must not be
    /// able to send anything out of this computer.
    /// </summary>
    private const string OnlyByHand = "links";

    /// <summary>The commands' names for an assistant.</summary>
    public static string AssistantCommandNames => string.Join(", ", Commands.Where(c => c != OnlyByHand));

    /// <summary>True for a command that belongs here.</summary>
    public static bool Has(string command) => Commands.Contains(command);

    /// <summary>True for a command an assistant may use.</summary>
    public static bool HasForAssistants(string command) => Has(command) && !command.Equals(OnlyByHand, StringComparison.OrdinalIgnoreCase);

    /// <summary>The commands' help for an assistant.</summary>
    public static string AssistantHelp { get; } = System.Text.RegularExpressions.Regex.Replace(Help.Replace("\r\n", "\n"), $@"^ *ClickTrail video {OnlyByHand} .*\n(?: {{6,}}.*\n?)*", "", System.Text.RegularExpressions.RegexOptions.Multiline).Replace("ClickTrail video ", "", StringComparison.Ordinal);

    /// <summary>Keeps the composition as it is now, so a later change can be compared with it or taken back.</summary>
    public void KeepVersion(string composition) => _history.Keep(composition);
    /// <summary>What was typed after the command: its files and its options.</summary>
    private sealed class Options
    {
        public List<string> Files { get; } = new();
        private readonly Dictionary<string, string> _values = new(StringComparer.OrdinalIgnoreCase);
        public string? this[string name] => _values.GetValueOrDefault(name);
        public bool Has(string name) => _values.ContainsKey(name);

        public static Options Read(string[] args, string[] withValue, string[] flags)
        {
            var o = new Options();
            for (int i = 0; i < args.Length; i++)
            {
                var a = args[i] == "-o" ? "--out" : args[i];
                if (withValue.Contains(a, StringComparer.OrdinalIgnoreCase))
                    o._values[a] = i + 1 < args.Length ? args[++i] : throw new ArgumentException($"{a} needs a value.");
                else if (flags.Contains(a, StringComparer.OrdinalIgnoreCase)) o._values[a] = "";
                else if (a.StartsWith("--", StringComparison.Ordinal)) throw new ArgumentException("Unknown option: " + a);
                else o.Files.Add(a);
            }
            return o;
        }

        public int Number(string name) => int.TryParse(this[name], NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n > 0
            ? n : throw new ArgumentException($"Give {name} as a number from 1.");
    }

    private static VideoComposition ReadComposition(string file) => VideoComposition.FromFile(file);

    /// <summary>Saves a changed composition: over the file it came from (whose earlier version is kept), or in the file named with --out.</summary>
    private string SaveChanged(string input, string? output, string json, bool overwrite)
    {
        var path = Path.GetFullPath(output ?? input);
        if (output is not null && File.Exists(path) && !overwrite) throw new IOException($"\"{path}\" already exists. Add --overwrite to replace it.");
        if (output is null)
        {
            _history.Keep(input);
            ResilientIO.WriteText(path, json);
            _history.Keep(input);
            return "Saved " + path + " (the earlier version is kept: ClickTrail video versions)";
        }
        ResilientIO.WriteText(path, json);
        return "Saved " + path;
    }

    /// <summary>Runs one command; a wrong or impossible request is an outcome, not an exception.</summary>
    public Outcome Run(string command, string[] args, IRenderProgress? progress = null, CancellationToken ct = default)
    {
        try { return Do(command.ToLowerInvariant(), args, progress, ct); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ExportException or ArgumentException or TextHelperException or System.Text.Json.JsonException)
        {
            return Say(ex.Message, Failed);
        }
    }

    private Outcome Do(string command, string[] args, IRenderProgress? progress, CancellationToken ct)
    {
        if (ForFootage.Contains(command)) return Footage(command, args, progress, ct);
        var o = Options.Read(args, new[] { "--out", "--from", "--to", "--every", "--version", "--in", "--find", "--with", "--copy", "--remove", "--move", "--join", "--split", "--after", "--count", "--scene", "--at", "--background", "--loop", "--video", "--pause", "--up" },
            new[] { "--overwrite", "--whole-words", "--match-case", "--notes", "--track", "--fill", "--take" });
        string? input = o.Files.FirstOrDefault(), output = o["--out"];
        bool overwrite = o.Has("--overwrite");
        if (command is not ("find" or "effects" or "model") && (input is null || !File.Exists(input))) return Say(input is null ? "Name an existing composition (.json)." : "The composition does not exist: " + input, Usage);

        switch (command)
        {
            case "contact":
            {
                if (output is null || !output.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) return Say("Add --out <sheet.png>.", Usage);
                var path = Path.GetFullPath(output);
                if (File.Exists(path) && !overwrite) return Say($"\"{path}\" already exists. Add --overwrite to replace it.", Failed);
                var notes = new List<string>();
                var png = _studio().ContactSheetAsync(ReadComposition(input!), notes, progress, ct).GetAwaiter().GetResult();
                ResilientIO.WriteAtomic(path, s => s.Write(png));
                return Say("Saved " + path + string.Concat(notes.Select(n => "\n" + n)));
            }
            case "effects":
            {
                if (input is not null) return Say("The sheet of effects needs no composition: ClickTrail video effects --out <sheet.png>.", Usage);
                if (output is null || !output.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) return Say("Add --out <sheet.png>.", Usage);
                var path = Path.GetFullPath(output);
                if (File.Exists(path) && !overwrite) return Say($"\"{path}\" already exists. Add --overwrite to replace it.", Failed);
                var sheet = _studio().EffectSheetAsync(progress, ct).GetAwaiter().GetResult();
                ResilientIO.WriteAtomic(path, s => s.Write(sheet));
                return Say("Saved " + path);
            }
            case "model":
            {
                if (input is null) return Say("Name a file with a 3D model (" + string.Join(", ", SolidModels.Endings) + "): ClickTrail video model <file>.", Usage);
                return SolidModelTold.Of(Path.GetFullPath(input), o["--up"], out var why) is { } told ? Say(told) : Say(why!, Failed);
            }
            case "accent":
            {
                var (accent, note) = _studio().AccentOf(ReadComposition(input!));
                if (accent is null) return Say(note, Failed);
                return Say(note + "\n" + SaveChanged(input!, output, JsonTextEdit.Set(File.ReadAllText(input!), "brand", "accent", accent), overwrite));
            }
            case "frames":
            {
                if (output is null) return Say("Add --out <folder>.", Usage);
                double? from = null, to = null;
                if (o["--from"] is { } f && (from = Shorts.Time(f)) is null || o["--to"] is { } t && (to = Shorts.Time(t)) is null)
                    return Say("Give --from and --to as seconds (80) or minutes and seconds (1:20).", Usage);
                var folder = Path.GetFullPath(output);
                if (Directory.Exists(folder) && Directory.EnumerateFiles(folder, "frame-*.png").Any() && !overwrite)
                    return Say($"\"{folder}\" already has frames. Add --overwrite to replace them, or name another folder.", Failed);
                var notes = new List<string>();
                int saved = _studio().FramesAsync(ReadComposition(input!), folder, from, to, o.Has("--every") ? o.Number("--every") : 1, notes,
                    progress, ct).GetAwaiter().GetResult();
                return Say($"Saved {saved} frames in {folder}" + string.Concat(notes.Select(n => "\n" + n)));
            }
            case "compare":
            {
                if (o.Files.Count > 1)
                {
                    if (!File.Exists(o.Files[1])) return Say("The composition does not exist: " + o.Files[1], Usage);
                    return Say(CompositionDiff.Of(ReadComposition(input!), ReadComposition(o.Files[1])).Text().TrimEnd());
                }
                var which = o["--version"] ?? "last";
                if (_history.Find(input!, which) is not { } kept)
                    return Say(which == "last" ? "No earlier version of this composition is kept yet, or it has not changed." : $"There is no version {which}. ClickTrail video versions lists them.", Failed);
                var before = VideoComposition.FromJson(File.ReadAllText(kept.File));
                before.ResolvePaths(Path.GetDirectoryName(Path.GetFullPath(input!))!);
                return Say($"Since version {kept.Number} ({kept.When.ToLocalTime():g}):\n\n" + CompositionDiff.Of(before, ReadComposition(input!)).Text().TrimEnd());
            }
            case "versions":
            {
                var all = _history.Of(input!);
                if (all.Count == 0) return Say("No versions are kept yet. One is kept each time the composition is checked or rendered after a change.");
                return Say(string.Join("\n", all.Select(v => $"{v.Number,3}  {v.When.ToLocalTime():g}  {new FileInfo(v.File).Length / 1024.0:0.#} KB")));
            }
            case "restore":
            {
                if (o["--version"] is not { } which) return Say("Add --version <n> (ClickTrail video versions lists them).", Usage);
                if (_history.Find(input!, which) is not { } kept) return Say($"There is no version {which}. ClickTrail video versions lists them.", Failed);
                return Say(SaveChanged(input!, output, File.ReadAllText(kept.File), overwrite));
            }
            case "report":
            {
                if (output is null || !output.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) return Say("Add --out <report.zip>.", Usage);
                var path = Path.GetFullPath(output);
                if (File.Exists(path) && !overwrite) return Say($"\"{path}\" already exists. Add --overwrite to replace it.", Failed);
                string said = ProblemReport.Write(path, File.ReadAllText(input!), Path.GetDirectoryName(Path.GetFullPath(input!))!, _studio(), Facts(), ct);
                return Say("Saved " + path + "\n" + said);
            }
            case "collect":
            {
                if (output is null) return Say("Add --out <folder>.", Usage);
                var folder = Path.GetFullPath(output);
                if (Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any() && !overwrite)
                    return Say($"\"{folder}\" is not empty. Add --overwrite to add to it, or name another folder.", Failed);
                var missing = new List<NamedFile>();
                var made = CompositionFiles.Collect(ReadComposition(input!), folder, Path.GetFileName(input!), missing, ct);
                return Say($"Saved {Path.GetFileName(input!)} and {made.Count} files in {folder}" +
                             (missing.Count == 0 ? "" : "\nNot found, so not copied:\n• " + string.Join("\n• ", missing.Select(m => CompositionFiles.Sentence(m, there: false)))));
            }
            case "relink":
            {
                if (o["--in"] is not { } look || !Directory.Exists(look)) return Say("Add --in <folder to look in>.", Usage);
                var whole = ReadComposition(input!);
                if (CompositionFiles.Missing(whole).Count == 0) return Say("Every file the composition names is where it says.");
                var (found, not) = CompositionFiles.Relink(whole, new[] { look }, ct);
                // Only the paths change in the file; the rest stays as it was written.
                var home = Path.GetDirectoryName(Path.GetFullPath(output ?? input!))!;
                var now = found.ToDictionary(x => Path.GetFullPath(x.File.Path), x => x.Now, StringComparer.OrdinalIgnoreCase);
                var from = Path.GetDirectoryName(Path.GetFullPath(input!))!;
                var (json, _) = JsonTextEdit.Replace(File.ReadAllText(input!), (_, text) =>
                    text.Length is > 2 and < 1024 && text.IndexOfAny(Path.GetInvalidPathChars()) < 0 && now.TryGetValue(Path.GetFullPath(Path.Combine(from, text)), out var place)
                        ? Relative(home, place) : null);
                var sb = new StringBuilder();
                foreach (var (file, place) in found) sb.Append(file.Where).Append(": ").Append(file.What).Append(" is now ").Append(place).Append('\n');
                foreach (var (file, places) in not)
                    sb.Append(file.Where).Append(": ").Append(file.What).Append(places == 0 ? " was not found: " : $" was found in {places} places, so it is left as it was: ").Append(file.Path).Append('\n');
                if (found.Count > 0) sb.Append(SaveChanged(input!, output, json, overwrite));
                return Say(sb.ToString().TrimEnd(), found.Count > 0 ? 0 : Failed);
            }
            case "find":
            {
                var words = o.Files.FirstOrDefault() ?? o["--find"];
                if (words is null) return Say("Give the words to find: ClickTrail video find \"boxing\" --in <folder>.", Usage);
                var folder = o["--in"] ?? Directory.GetCurrentDirectory();
                if (!Directory.Exists(folder)) return Say("The folder does not exist: " + folder, Usage);
                var found = VideoSearch.Find(words, new[] { folder }, ct: ct);
                if (found.Count == 0) return Say($"No video in {Path.GetFullPath(folder)} has \"{words}\".", Failed);
                return Say(string.Join("\n", found.Select(f =>
                    $"{f.Title}{(f.Scene is { } s ? $", scene {s} (about {(int)(f.Time / 60)}:{(int)(f.Time % 60):00})" : "")}, {f.What}: {f.Text}\n    {f.File}")));
            }
            case "replace":
            {
                if (o["--find"] is not { Length: > 0 } find || o["--with"] is not { } with) return Say("Add --find \"<words>\" and --with \"<words>\".", Usage);
                var (json, places) = JsonTextEdit.FindAndReplace(File.ReadAllText(input!), find, with, o.Has("--whole-words"), o.Has("--match-case"));
                if (places.Count == 0) return Say($"\"{find}\" is not in this composition.", Failed);
                json = Core.Studio.TranscriptEdit.Carry(File.ReadAllText(input!), json);   // times that are set for words stay with them
                VideoComposition.FromJson(json);   // still a composition: a word it needs was not changed
                return Say($"Changed in {places.Count} places:\n• " + string.Join("\n• ", places.Take(40)) + (places.Count > 40 ? $"\n… and {places.Count - 40} more" : "") + "\n" +
                             SaveChanged(input!, output, json, overwrite));
            }
            case "scenes":
            {
                var text = File.ReadAllText(input!);
                var c = SceneEdits.Read(text);
                string done;
                // Recordings are found by a scene's number: each scene keeps the ones it had.
                void Change(Action<System.Text.Json.Nodes.JsonObject> change) => RecordingNumbers.Keep(c, RecordingNumbers.Of(c, input), change, input);
                if (o.Has("--copy")) { int n = o.Number("--copy"); Change(x => SceneEdits.Copy(x, n)); done = $"Scene {n} was copied after itself."; }
                else if (o.Has("--remove")) { int n = o.Number("--remove"); Change(x => SceneEdits.Remove(x, n)); done = $"Scene {n} was taken out."; }
                else if (o.Has("--move")) { int n = o.Number("--move"), to = o.Number("--to"); Change(x => SceneEdits.Move(x, n, to)); done = $"Scene {n} is now scene {to}."; }
                else if (o.Has("--join"))
                {
                    int n = o.Number("--join");
                    var whole = ReadComposition(input!);
                    Change(x => StudioEdits.JoinNext(x, n, new CompositionTimeline(whole, Pacing.EstimatedNarration(whole))));
                    done = $"Scenes {n} and {n + 1} are now one.";
                }
                else if (o.Has("--split"))
                {
                    int n = o.Number("--split"), after = o.Number("--after");
                    var whole = ReadComposition(input!);
                    int place = whole.SceneInFile(n);
                    double? recorded = place >= 0 && whole.RecordingParts(place).Count > 0 ? _studio().RecordingAfter(whole, place, after, ct) : null;
                    if (place >= 0 && Footages.Speaks(whole, place) && whole.Scenes[place].Narration is { Length: > 0 })
                    {
                        // The voice was recorded with the screen: both are parted in the pause between the two sentences.
                        var laid = new CompositionTimeline(whole, Pacing.EstimatedNarration(whole));
                        Change(x => StudioEdits.SplitAt(x, laid.Starts[place] + laid.Lengths[place] / 2, laid, null, after));
                    }
                    else Change(x => { SceneEdits.Split(x, n, after, HalfSeconds(text, n, after)); if (recorded is { } at) StudioEdits.CutRecording(x, n, at); });
                    done = $"Scene {n} was split after sentence {after}.";
                }
                else return Say("Say what to do: --copy, --remove, --move … --to, --join, or --split … --after.\n\n" + Help, Usage);
                return Say(done + "\n" + SaveChanged(input!, output, JsonPatch.Toward(text, c), overwrite));
            }
            case "tidy":
            {
                double pause = 0.8;
                if (o["--pause"] is { } asked && (!double.TryParse(asked, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out pause) || pause is < 0.2 or > 5)) return Say("Give --pause as 0.2 to 5 seconds.", Usage);
                var whole = ReadComposition(input!);
                var (found, recordings, timed) = _studio().Tidy(whole, pause, ct);
                string report = RecordingTidy.Report(found, pause, recordings);
                if (!o.Has("--take") || found.Count == 0) return Say(report + (found.Count > 0 ? "\n\nAdd --take to leave these out." : ""));
                return Say(report + "\n\nLeft out.\n" + SaveChanged(input!, output, RecordingTidy.Take(File.ReadAllText(input!), found, pause, timed, whole.Voice), overwrite));
            }
            case "words": return Words(input!, output, o, ct);
            case "translate": return Translated(input!, output, o);
            default:
                if (command switch { "slides" => "pdf", "article" or "player" or "course" => "html", _ => null } is { } kind && !Allows(kind)) return Say("Your organisation does not allow saving this type.", Failed);
                return Publish(command, input!, output, o, progress, ct);
        }
    }

    /// <summary>About how long a scene lasts, or its first sentences, from its words (used to place what is timed in seconds).</summary>
    private static double HalfSeconds(string json, int scene, int? sentences)
    {
        var c = VideoComposition.FromJson(json);
        if (scene < 1 || scene > c.Scenes.Count) return 0;
        var t = new CompositionTimeline(c, Pacing.EstimatedNarration(c));
        if (sentences is not { } n) return t.Lengths[scene - 1];
        var starts = LessonSchedule.SentenceStarts(t.NarrationWords(scene - 1));
        return n < starts.Count ? starts[n] : t.Lengths[scene - 1];
    }

    /// <summary>A path from a folder, when it is inside it; otherwise the whole path.</summary>
    private static string Relative(string folder, string path)
    {
        var relative = Path.GetRelativePath(folder, path);
        return (relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative) ? path : relative).Replace('\\', '/');
    }
}
