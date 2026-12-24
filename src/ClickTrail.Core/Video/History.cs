using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Core.Video;

public sealed partial class Scene
{
    /// <summary>A history scene: version control as its commands are run, or one of its everyday screens.</summary>
    public History? History { get; set; }
}

/// <summary>What a history scene shows.</summary>
public enum HistoryView
{
    /// <summary>The commits as a graph, the files' three places and the remote copy, as commands are run.</summary>
    Graph,
    /// <summary>A file with a merge conflict, then the lines that were chosen.</summary>
    Conflict,
    /// <summary>One file at each of its commits.</summary>
    File,
    /// <summary>A pull request: the change, the comments, the checks, the merge.</summary>
    Request,
    /// <summary>A commit message being written.</summary>
    Message,
    /// <summary>A folder with the files that are ignored, and by which rule.</summary>
    Ignored,
}

public enum HistoryPart { Graph, Places, Remote, Commands }

public enum HistoryDirection { Right, Up }

/// <summary>How a file is when the scene starts: as in the last commit, changed since, changed and staged, or new.</summary>
public enum HistoryFileState { Committed, Changed, Staged, New }

public sealed class History
{
    public HistoryView? View { get; set; }

    // ------------------------------------------------------------------ the graph

    /// <summary>Commands run before the scene: what they leave is there from the beginning.</summary>
    [JsonConverter(typeof(NamesConverter))] public List<string> Start { get; set; } = new();
    /// <summary>The files that are followed through the three places: names, or { name, state }.</summary>
    [JsonConverter(typeof(FilesConverter<HistoryFile>))] public List<HistoryFile> Files { get; set; } = new();
    public List<HistoryStep> Steps { get; set; } = new();
    /// <summary>What is drawn; worked out from the commands without it.</summary>
    public List<HistoryPart> Show { get; set; } = new();
    /// <summary>The way the history grows: to the right, or up (one commit in a row, with more room for its message).</summary>
    public HistoryDirection? Direction { get; set; }
    /// <summary>The messages of the commits the remote copy has before the scene: what a clone brings.</summary>
    [JsonConverter(typeof(NamesConverter))] public List<string> Remote { get; set; } = new();
    /// <summary>Commits are called by this letter and a number ("C": C1, C2) instead of ids worked out from what is in them.</summary>
    public string? Ids { get; set; }
    /// <summary>A real repository's folder: its history is read (and never changed).</summary>
    public string? Repository { get; set; }
    /// <summary>How many of its last commits are read (at most 40); as many as fit without it.</summary>
    public int? Commits { get; set; }

    // ------------------------------------------------------------------ the other views

    public HistoryConflict? Conflict { get; set; }
    public HistoryVersions? File { get; set; }
    public HistoryRequest? Request { get; set; }
    public HistoryMessage? Message { get; set; }
    public HistoryIgnored? Ignored { get; set; }
}

/// <summary>Something in a list that can be written as its name alone.</summary>
public interface INamed { string Name { get; set; } }

public sealed class HistoryFile : INamed
{
    public string Name { get; set; } = "";
    /// <summary>"committed", "changed", "staged" or "new"; without it, committed when there is a commit at the start, else new.</summary>
    public HistoryFileState? State { get; set; }
}

/// <summary>One step: a command, files that are changed, or a commit someone else sends to the remote copy.</summary>
public sealed class HistoryStep
{
    public Moment? At { get; set; }
    /// <summary>"git commit -m \"Add a menu\"". {words of a message} stand for that commit's id.</summary>
    public string? Command { get; set; }
    /// <summary>These files are changed in the working folder (made, when they are not there).</summary>
    [JsonConverter(typeof(NamesConverter))] public List<string>? Edit { get; set; }
    [JsonConverter(typeof(NamesConverter))] public List<string>? Delete { get; set; }
    /// <summary>Someone else's commit, with this message, reaches the remote copy (with "edit": the files it changes).</summary>
    public string? Other { get; set; }
    /// <summary>The branch of someone else's commit; main without it.</summary>
    public string? Branch { get; set; }
    /// <summary>Who sent it, said on the note.</summary>
    public string? By { get; set; }
    /// <summary>What the commit it makes is called; worked out without it.</summary>
    public string? Id { get; set; }
    /// <summary>The files that both sides changed in the same place: a merge, a rebase or a pull stops there.</summary>
    [JsonConverter(typeof(NamesConverter))] public List<string>? Conflict { get; set; }
    /// <summary>The command is meant to be refused: why is shown, instead of being a mistake of the scene.</summary>
    public bool Fails { get; set; }
    public string? Note { get; set; }
}

/// <summary>One name, or a list of names.</summary>
public sealed class NamesConverter : JsonConverter<List<string>>
{
    public override List<string>? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null) return null;
        if (reader.TokenType == JsonTokenType.String) return new List<string> { reader.GetString()! };
        if (reader.TokenType != JsonTokenType.StartArray) throw new JsonException("It is a text, or a list of texts.");
        var names = new List<string>();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            if (reader.TokenType == JsonTokenType.Null) continue;
            names.Add(reader.TokenType == JsonTokenType.String ? reader.GetString()! : throw new JsonException("Each one in the list is a text."));
        }
        return names;
    }

    public override void Write(Utf8JsonWriter writer, List<string> value, JsonSerializerOptions options)
    {
        if (value.Count == 1) { writer.WriteStringValue(value[0]); return; }
        writer.WriteStartArray();
        foreach (var v in value) writer.WriteStringValue(v);
        writer.WriteEndArray();
    }
}

/// <summary>A list of files, each its name alone or an object with more about it.</summary>
public sealed class FilesConverter<T> : JsonConverter<List<T>> where T : class, INamed, new()
{
    public override List<T>? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var node = JsonNode.Parse(ref reader);
        if (node is null) return null;
        var made = new List<T>();
        foreach (var one in node is JsonArray list ? list.ToList() : new List<JsonNode?> { node })
        {
            if (one is null) continue;
            if (one is JsonValue value && value.TryGetValue(out string? name)) { made.Add(new T { Name = name }); continue; }
            if (one is not JsonObject) throw new JsonException("Each of \"files\" is a name, or { \"name\": \"app.js\", … }.");
            // Names that mean nothing are not looked for behind a reader of its own, so they are told here.
            if (UnknownNames.Find(one, typeof(T)) is [var wrong, ..]) throw new JsonException("\"files\": " + wrong);
            made.Add(one.Deserialize<T>(options)!);
        }
        return made;
    }

    public override void Write(Utf8JsonWriter writer, List<T> value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        foreach (var v in value) JsonSerializer.Serialize(writer, v, options);
        writer.WriteEndArray();
    }
}

/// <summary>History scenes: version control, drawn from what its commands really do.</summary>
public sealed partial class HistoryFamily : SceneFamily<History>
{
    public override SceneKind Kind => SceneKind.History;
    public override string Summary => N("version control: commits, branches, merges and the remote copy as commands are run; conflicts, a file's versions, pull requests, commit messages, ignored files");
    public override string Example => """{ "steps": [{ "command": "git init" }, { "command": "git commit -m \"First page\"" }] }""";
    public override string Guide => """
        history { steps [{ at, command | edit, note }], start, files, show, direction, … }: the commands are really worked out, so write them as
        they are typed and never say what comes of them; what cannot be run (an unknown branch, nothing staged) is told. Step N comes with
        sentence N + 1; the command is typed, then its commits, labels and files move. "note": a line of your own under the command
        (without it, what the command came to is said).
        - Commands: git init, clone, add, commit (-m, -am, --amend), branch (-d, -m), switch and checkout (-c, -b, a branch, a commit), merge (--no-ff,
          --ff-only, --squash, --abort), rebase (--onto, --continue, --abort), cherry-pick, revert, reset (--soft, --mixed, --hard), restore (--staged),
          rm, mv, clean -f, stash (pop, apply, drop), tag, remote add, fetch, pull (--rebase, --no-rebase), push (-u, --force, --tags, --delete), log, reflog,
          status, config. main~2, HEAD^, HEAD@{1} and origin/main work. {Fix the footer} in a command stands for the id of that commit.
        - "edit": ["app.cs"] changes files in the working folder, "delete" removes them. "other": "Fix the footer" (with "by", "branch", "edit"): someone else's
          commit reaches the remote copy, so that a push is rejected or a fetch brings it. "conflict": ["app.cs"] on a merge, a rebase, a pull or a
          cherry-pick: both sides changed that file in the same place, and it stops there (then edit, git add, git commit). "fails": true: the
          command is meant to be refused. "id": what its commit is called.
        - "start": commands nobody sees typed, e.g. ["git init", "git commit -m \"First page\"", "git switch -c menu"]. "files": names, or { name, state:
          committed, changed, staged or new }: with files the three places are drawn, and a commit needs something staged. "remote": ["First page"]:
          the commits the remote copy has before (for a clone). "ids": "C" calls the commits C1, C2 instead of ids like 3f2a9c1.
        - "show": any of graph, places, remote, commands (worked out without it). "direction": right, or up (one commit a row, with room for its message);
          without it, the one that is easier to read. Keep to about 9 commits, 3 branches and 5 files.
        - "repository": "C:\\work\\shop" reads the history of a real one (never changes it): "commits": how many (at most 40). Steps then show what would happen.
        Other views (say "view", or only give their part); without moments of your own their parts come with the sentences:
        - conflict { file, language, firstLineNumber, before, ours, theirs, after (lines), oursName, theirsName, result: "ours", "theirs", "both" or lines of
          your own, oursAt, theirsAt, resultAt }: the file with its markers, both sides named, then the result in their place.
        - file { name, language, versions [{ at, commit, message, by, when, lines }] }: the file at each commit, what changed marked; with "repository" the
          versions are read. A long file is seen about 18 lines at a time: its start first, then where it changes.
        - request { title, number, by, from, to, files (names, or { name, added, removed }), change { file, language, firstLineNumber, lines ("+ …", "- …",
          "  …") }, comments [{ at, by, line, text, answer, answerBy, answerAt }], checks [{ name, result: pass or fail, seconds }], merge: false when it stays
          open, filesAt, changeAt, checksAt, mergeAt }: the lines of the change are counted; a file it does not show needs its counts.
        - message { template, first (a first line that is too long, then put right), lines, limit (50), most (72), firstAt, rightAt, restAt }: typed, with a
          count of its letters and the checks.
        - ignored { files, rules, at (a moment for each rule) }: a folder tree; the rules (*, **, ?, [a-z], !, a / at the end or the start) are worked out one
          by one, and each file says which rule ignores it.
        """;

    protected override History? In(Scene s) => s.History;

    /// <summary>The view asked for, else the one whose part is there, else the graph.</summary>
    internal static HistoryView ViewOf(History h) => h.View
        ?? (h.Conflict is not null ? HistoryView.Conflict : h.File is not null ? HistoryView.File : h.Request is not null ? HistoryView.Request
            : h.Message is not null ? HistoryView.Message : h.Ignored is not null ? HistoryView.Ignored : HistoryView.Graph);

    private static readonly (HistoryView View, Func<History, object?> Part, string Example)[] Parts =
    {
        (HistoryView.Conflict, h => h.Conflict, """{ "file": "app.js", "ours": ["let limit = 10"], "theirs": ["let limit = 20"], "result": "ours" }"""),
        (HistoryView.File, h => h.File, """{ "name": "app.js", "versions": [{ "message": "First page", "lines": ["let a = 1"] }] }"""),
        (HistoryView.Request, h => h.Request, """{ "title": "Add a menu", "from": "menu", "to": "main", "files": [{ "name": "menu.js", "added": 12 }] }"""),
        (HistoryView.Message, h => h.Message, """{ "lines": ["Add a menu to every page"] }"""),
        (HistoryView.Ignored, h => h.Ignored, """{ "files": ["src/app.js", "app.log"], "rules": ["*.log"] }"""),
    };

    private static string NameOf(HistoryView v) => v.ToString().ToLowerInvariant();

    protected override IEnumerable<string> Problems(History h, Scene s)
    {
        var given = Parts.Where(p => p.Part(h) is not null).ToList();
        var view = ViewOf(h);
        if (h.View is null && given.Count > 1)
        {
            yield return $"\"history\": it has {string.Join(" and ", given.Select(g => $"\"{NameOf(g.View)}\""))}: keep one, or say which to show (\"view\": \"{NameOf(given[0].View)}\").";
            yield break;
        }
        if (view != HistoryView.Graph && !given.Any(g => g.View == view))
        {
            yield return $"\"history\": the {NameOf(view)} view needs \"{NameOf(view)}\": {Parts.First(p => p.View == view).Example}.";
            yield break;
        }
        foreach (var other in given.Where(g => g.View != view)) yield return $"\"history\": \"{NameOf(other.View)}\" is not shown in the {NameOf(view)} view: leave it out, or put it in a scene of its own.";
        if (view != HistoryView.Graph && h.Steps.Count > 0) yield return $"\"history\": \"steps\" are commands for the graph: the {NameOf(view)} view has moments of its own (see the guide of history scenes).";
        var own = view switch
        {
            HistoryView.Conflict => ConflictProblems(h.Conflict!),
            HistoryView.File => FileProblems(h),
            HistoryView.Request => RequestProblems(h.Request!),
            HistoryView.Message => MessageProblems(h.Message!),
            HistoryView.Ignored => IgnoredProblems(h.Ignored!),
            _ => GraphProblems(h),
        };
        foreach (var problem in own) yield return "\"history\": " + problem;
    }

    protected override ScenePlan Plan(History h, Scene s, PlanInput input) => ViewOf(h) switch
    {
        HistoryView.Conflict when h.Conflict is { } part => PlanConflict(part, input),
        HistoryView.File when h.File is not null => PlanFile(h, input),
        HistoryView.Request when h.Request is { } part => PlanRequest(part, input),
        HistoryView.Message when h.Message is { } part => PlanMessage(part, input),
        HistoryView.Ignored when h.Ignored is { } part => PlanIgnored(part, input),
        _ => PlanGraph(h, input),
    };

    protected override IEnumerable<string?> Words(History h)
    {
        var words = new List<string?>(h.Steps.Select(s => s.Note));
        if (h.File is { } f) words.AddRange(f.Versions.Select(v => v.Message));
        if (h.Request is { } r) { words.Add(r.Title); foreach (var c in r.Comments) { words.Add(c.Text); words.Add(c.Answer); } }
        if (h.Message is { } m) words.AddRange(m.Lines);
        return words;
    }

    protected override void Files(History h, NameFile name) => name(NamedFileKind.Repository, "the repository", h.Repository, p => h.Repository = p);

    protected override string? Describe(History h, Scene s) => ViewOf(h) switch
    {
        HistoryView.Conflict => h.Conflict is { } c ? DescribeConflict(c) : null,
        HistoryView.File => DescribeFile(h),
        HistoryView.Request => h.Request is { } r ? DescribeRequest(r) : null,
        HistoryView.Message => h.Message is { } m ? DescribeMessage(m) : null,
        HistoryView.Ignored => h.Ignored is { } i ? DescribeIgnored(i) : null,
        _ => DescribeGraph(h),
    };

    // ------------------------------------------------------------------ what the views share

    /// <summary>Text cut to so many letters, with … when something is left out.</summary>
    internal static string Cut(string text, int most) => text.Length <= most ? text : text[..Math.Max(1, most - 1)].TrimEnd() + "…";

    /// <summary>A file's name cut in its middle, so that its end still tells what kind of file it is.</summary>
    internal static string ShortName(string name, int most)
    {
        if (name.Length <= most) return name;
        int dot = name.LastIndexOf('.'), end = Math.Min(most / 2, 5 + (dot > 0 ? name.Length - dot : 0));
        return name[..Math.Max(1, most - end - 1)] + "…" + name[^end..];
    }

    /// <summary>A path that goes into so many letters: the folders in the middle are left out first ("src/…/prices.js"), then the middle of the name.</summary>
    internal static string ShortPath(string path, int most)
    {
        int first = path.IndexOf('/'), last = path.LastIndexOf('/');
        if (path.Length <= most || last < 0) return ShortName(path, most);
        string name = path[(last + 1)..];
        return first < last && first + 3 + name.Length <= most ? path[..(first + 1)] + "…/" + name : "…/" + ShortName(name, Math.Max(4, most - 2));
    }

    /// <summary>Words as long as a room allows (they may be drawn a little smaller for it), cut in the way that is given.</summary>
    private static string Fitted(string text, double room, double size, Func<string, int, string> cut)
    {
        int most = text.Length;
        while (most > 6 && FigureKit.WidthOf(cut(text, most), size) * 0.9 > room) most--;
        return cut(text, most);
    }

    private static string FirstLine(string text) { int cut = text.IndexOf('\n'); return (cut < 0 ? text : text[..cut]).TrimEnd(); }
    private static string Count(int n, string one, string? many = null) => $"{n.ToString(System.Globalization.CultureInfo.InvariantCulture)} {(n == 1 ? one : many ?? one + "s")}";

    /// <summary>"a, b and c".</summary>
    private static string And(IReadOnlyList<string> names) => names.Count switch { 0 => "", 1 => names[0], _ => string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1] };
}
