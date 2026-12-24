using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace ClickTrail.Core.Video;

/// <summary>A commit of a history scene: its short id, its message, the commits it comes after, and the files as it keeps them.</summary>
public sealed record HistoryCommit(string Id, string Message, IReadOnlyList<string> After, IReadOnlyDictionary<string, string> Files)
{
    /// <summary>The branch it was made on; empty when it was made on none.</summary>
    public string Branch { get; init; } = "";
    /// <summary>The commit it is a copy of (a rebase, a cherry-pick), or that it takes the place of (an amend).</summary>
    public string? CopyOf { get; init; }
    public bool Replaces { get; init; }
    public string By { get; init; } = "";
    public string Date { get; init; } = "";
    /// <summary>What came before it is not shown: it is the first of the part of a longer history that was read.</summary>
    public bool Cut { get; init; }
}

/// <summary>Where a merge, a rebase, a cherry-pick or a revert stands that stopped at a conflict.</summary>
public sealed record HistoryHalt(string Kind, string Back, string? Branch, string Message, string? Other, string? Copying, IReadOnlyList<string> Rest);

/// <summary>Changes put aside: the files in the working folder and those staged, and what they were made on.</summary>
/// <param name="Gone">The files that were deleted.</param>
public sealed record HistoryStash(IReadOnlyDictionary<string, string> Work, IReadOnlyDictionary<string, string> Index, IReadOnlyDictionary<string, string> On, IReadOnlyList<string> Gone, string Message);

/// <summary>Everything a version control program keeps, at one moment: this copy's, and the remote copy's.</summary>
public sealed class HistoryState
{
    /// <summary>There is a repository (after init or clone).</summary>
    public bool There { get; set; }
    /// <summary>The branch you are on; null when you are on a commit itself.</summary>
    public string? Branch { get; set; } = "main";
    /// <summary>The commit you are on; null while there is none.</summary>
    public string? Head { get; set; }
    public Dictionary<string, string> Branches { get; private set; } = new();
    public Dictionary<string, string> Tags { get; private set; } = new();
    /// <summary>The remote copy's name, once this copy knows of it.</summary>
    public string? Remote { get; set; }
    public Dictionary<string, string> RemoteBranches { get; private set; } = new();
    public Dictionary<string, string> RemoteTags { get; private set; } = new();
    /// <summary>The remote copy's branches as this copy last saw them.</summary>
    public Dictionary<string, string> Seen { get; private set; } = new();
    /// <summary>The remote branch each branch follows.</summary>
    public Dictionary<string, string> Follows { get; private set; } = new();
    /// <summary>The commits each copy holds.</summary>
    public HashSet<string> Here { get; private set; } = new();
    public HashSet<string> Away { get; private set; } = new();
    public Dictionary<string, string> Work { get; private set; } = new();
    public Dictionary<string, string> Index { get; private set; } = new();
    public HashSet<string> Conflicts { get; private set; } = new();
    public HistoryHalt? Halt { get; set; }
    public List<HistoryStash> Stash { get; private set; } = new();
    /// <summary>Where you were, the latest first.</summary>
    public List<string> Was { get; private set; } = new();
    public string? Before { get; set; }
    /// <summary>What you were on before the last switch: a branch's name, or a commit; what "-" stands for.</summary>
    public string? Last { get; set; }
    /// <summary>How a pull joins the two copies when both have new commits: "merge", "rebase" or "only" (never); null while nobody has said.</summary>
    public string? Joins { get; set; }

    public HistoryState Clone() => new()
    {
        There = There, Branch = Branch, Head = Head, Branches = new(Branches), Tags = new(Tags), Remote = Remote, RemoteBranches = new(RemoteBranches),
        RemoteTags = new(RemoteTags), Seen = new(Seen), Follows = new(Follows), Here = new(Here), Away = new(Away), Work = new(Work), Index = new(Index),
        Conflicts = new(Conflicts), Halt = Halt, Stash = new(Stash), Was = new(Was), Before = Before, Last = Last, Joins = Joins,
    };
}

/// <summary>One command (or a file changed, or a commit someone else sent), with what was before and after it.</summary>
/// <param name="Step">Which step it is (from 0); null for one of the start.</param>
/// <param name="Result">What it came to, in a few words ("fast-forward"); null when there is nothing to say.</param>
/// <param name="Fault">Why it cannot be run; then nothing has changed.</param>
/// <param name="Lit">Commits it only looks at (log), in order.</param>
public sealed record HistoryMove(int? Step, string? Command, HistoryState Before, HistoryState After, string? Result, string? Fault, IReadOnlyList<string> Lit)
{
    /// <summary>The remote copy said no: that is what really happens, and is shown, not a mistake of the scene.</summary>
    public bool Rejected { get; init; }
    /// <summary>It stopped at a conflict.</summary>
    public bool Stopped => After.Halt is not null && After.Conflicts.Count > 0 && Before.Conflicts.Count == 0;
}

/// <summary>
/// A small version control program: it runs the commands of a history scene on commits, branches and files as the real one
/// does, so that what is drawn is what would happen. A file's content is only a mark that changes with each edit.
/// </summary>
public sealed class HistoryRepo
{
    /// <summary>A command that stops. It leaves nothing changed, but for what it had done by then (<paramref name="done"/>: a pull that has fetched).</summary>
    private sealed class Fault(string message, bool rejected = false, HistoryState? done = null) : Exception(message)
    {
        public bool Rejected { get; } = rejected;
        public HistoryState? Done { get; } = done;
    }

    /// <summary>The name of a file nobody named: what a commit changes when the scene is only about commits.</summary>
    private const char Unnamed = '\u00B7';
    public static bool IsNamed(string path) => path.Length > 0 && path[0] != Unnamed;

    private readonly Dictionary<string, HistoryCommit> _commits = new();
    private readonly List<string> _order = new();
    private readonly Dictionary<string, int> _place = new();
    private readonly bool _files;
    private readonly string? _letters;
    private int _version, _named;

    /// <param name="files">The scene names files: then a commit needs something staged, as it really does.</param>
    /// <param name="letters">Commits are called this and a number (C1, C2); null for ids worked out from their content.</param>
    public HistoryRepo(bool files, string? letters = null) => (_files, _letters) = (files, letters);

    /// <summary>
    /// While the start is set up: a commit with nothing staged takes the files that are there, so a scene's history can be
    /// written without the steps nobody sees.
    /// </summary>
    public bool SettingUp { get; set; }

    public HistoryState Now { get; private set; } = new();
    public IReadOnlyList<HistoryCommit> Commits => _order.Select(id => _commits[id]).ToList();
    public HistoryCommit this[string id] => _commits[id];
    public bool Has(string id) => _commits.ContainsKey(id);

    // ------------------------------------------------------------------ setting up

    /// <summary>A repository is there from the start (without an init or a clone).</summary>
    public void Open() => Now.There = true;

    /// <summary>Commits read from a real repository, the oldest first, with where its branches, tags and you are.</summary>
    /// <param name="files">Files the scene follows: they are taken to be in every one of them.</param>
    public void Load(IReadOnlyList<HistoryCommit> commits, IReadOnlyDictionary<string, string> branches, IReadOnlyDictionary<string, string> tags,
        IReadOnlyDictionary<string, string> seen, string? remote, string? branch, string? head, IReadOnlyList<string>? files = null)
    {
        Now.There = true;
        var kept = (files ?? Array.Empty<string>()).ToDictionary(f => f, _ => Version());
        foreach (var (path, version) in kept) { Now.Work[path] = version; Now.Index[path] = version; }
        foreach (var c in commits) { Register(c with { Files = kept }); Now.Here.Add(c.Id); }
        foreach (var (k, v) in branches) if (Has(v)) Now.Branches[k] = v;
        foreach (var (k, v) in tags) if (Has(v)) Now.Tags[k] = v;
        foreach (var (k, v) in seen) if (Has(v)) { Now.Seen[k] = v; Now.RemoteBranches[k] = v; foreach (var c in Reach(v)) Now.Away.Add(c); }
        foreach (var name in Now.Branches.Keys) if (Now.Seen.ContainsKey(name)) Now.Follows[name] = name;
        (Now.Remote, Now.Branch, Now.Head) = (remote, branch, head is not null && Has(head) ? head : null);
    }

    private string Version() => (++_version).ToString(CultureInfo.InvariantCulture);

    // ------------------------------------------------------------------ running

    /// <summary>Files are changed (made when they are not there) in the working folder.</summary>
    public HistoryMove Edit(int? step, IReadOnlyList<string> paths)
    {
        var before = Now;
        var s = before.Clone();
        foreach (var p in paths) s.Work[p] = Version();
        Now = s;
        return new HistoryMove(step, null, before, s, null, null, Array.Empty<string>());
    }

    /// <summary>A file is deleted from the working folder.</summary>
    public HistoryMove Delete(int? step, IReadOnlyList<string> paths)
    {
        var before = Now;
        var s = before.Clone();
        foreach (var p in paths)
            if (!s.Work.Remove(p)) return new HistoryMove(step, null, before, before, null, $"there is no file {p}", Array.Empty<string>());
        Now = s;
        return new HistoryMove(step, null, before, s, null, null, Array.Empty<string>());
    }

    /// <summary>Someone else's commit reaches the remote copy.</summary>
    public HistoryMove Elsewhere(int? step, string message, IReadOnlyList<string>? paths, string? branch, string? id, string? by)
    {
        var before = Now;
        var s = before.Clone();
        branch ??= OwnOf(s);
        string? tip = s.RemoteBranches.GetValueOrDefault(branch) ?? s.RemoteBranches.Values.FirstOrDefault();
        var files = tip is null ? new Dictionary<string, string>() : new Dictionary<string, string>(_commits[tip].Files);
        if (paths is { Count: > 0 }) foreach (var p in paths) files[p] = Version(); else files[Unnamed + "r" + Version()] = Version();
        var c = Make(s, message, tip is null ? Array.Empty<string>() : new[] { tip }, files, branch, null, id, away: true) with { By = by ?? "" };
        _commits[c.Id] = c;
        s.RemoteBranches[branch] = c.Id;
        Now = s;
        return new HistoryMove(step, null, before, s, null, null, Array.Empty<string>());
    }

    /// <summary>Runs a command. When it cannot be run nothing changes, and the move says why.</summary>
    /// <param name="id">What its commit is called.</param>
    /// <param name="conflict">The files both sides changed in the same place.</param>
    public HistoryMove Run(int? step, string command, string? id = null, IReadOnlyList<string>? conflict = null)
    {
        var before = Now;
        var s = before.Clone();
        int commits = _order.Count, version = _version, named = _named;
        var lit = new List<string>();
        try
        {
            command = Named(s, command);
            string? result = Do(s, command, id, conflict ?? Array.Empty<string>(), lit);
            Now = s;
            return new HistoryMove(step, command, before, s, result, null, lit);
        }
        catch (Fault f)
        {
            while (_order.Count > commits) { _commits.Remove(_order[^1]); _place.Remove(_order[^1]); _order.RemoveAt(_order.Count - 1); }
            (_version, _named) = (version, named);
            Now = f.Done ?? before;
            return new HistoryMove(step, command, before, Now, null, f.Message, Array.Empty<string>()) { Rejected = f.Rejected };
        }
    }

    /// <summary>"git cherry-pick {Fix the footer}": words of a commit's message in place of its id, which is only known once it is made.</summary>
    private string Named(HistoryState s, string command) => System.Text.RegularExpressions.Regex.Replace(command, @"(?<!@)\{([^{}]+)\}", m =>
        _order.AsEnumerable().Reverse().FirstOrDefault(c => (s.Here.Contains(c) || s.Away.Contains(c)) && _commits[c].Message.Contains(m.Groups[1].Value, StringComparison.OrdinalIgnoreCase))
        ?? throw new Fault($"no commit so far says \"{m.Groups[1].Value}\""));

    /// <summary>The commands that are known, for when another one is asked for.</summary>
    internal const string KnownCommands = "init, clone, add, commit, status, log, branch, switch, checkout, merge, rebase, cherry-pick, revert, reset, restore, rm, mv, clean, stash, tag, remote, fetch, pull, push";

    private string? Do(HistoryState s, string command, string? id, IReadOnlyList<string> conflict, List<string> lit)
    {
        var words = Split(command);
        if (words.Count == 0 || words[0] != "git") throw new Fault("a command of a history scene starts with git");
        if (words.Count == 1) throw new Fault("git needs a command after it");
        string name = words[1];
        var rest = words.Skip(2).ToList();
        if (name is "--version" or "version" or "help") return null;
        if (name == "config")
        {
            // How a pull joins the two copies is the one setting that changes what is drawn.
            var set = rest.Where(r => !r.StartsWith('-')).ToList();
            if (set is ["pull.rebase", var how]) s.Joins = how == "false" ? "merge" : "rebase";
            if (set is ["pull.ff", "only"]) s.Joins = "only";
            return null;
        }
        if (!s.There && name is not ("init" or "clone")) throw new Fault("there is no repository yet: git init makes one");
        return name switch
        {
            "init" => Init(s, rest), "clone" => Clone(s, rest), "add" => Add(s, rest), "commit" => Commit(s, rest, id), "branch" => Branch(s, rest),
            "switch" => Switch(s, rest), "checkout" => Checkout(s, rest), "merge" => Merge(s, rest, id, conflict), "rebase" => Rebase(s, rest, id, conflict),
            "cherry-pick" => CherryPick(s, rest, id, conflict), "revert" => Revert(s, rest, id, conflict), "reset" => Reset(s, rest), "restore" => Restore(s, rest),
            "rm" => Remove(s, rest), "mv" => MoveFile(s, rest), "clean" => Clean(s, rest), "stash" => Stash(s, rest), "tag" => Tag(s, rest),
            "remote" => RemoteCopy(s, rest), "fetch" => Fetch(s, rest), "pull" => Pull(s, rest, id, conflict), "push" => Push(s, rest),
            "log" or "show" or "reflog" => Look(s, name, rest, lit), "status" or "diff" => null,
            _ => throw new Fault($"git {name} is not shown here (known: {KnownCommands})"),
        };
    }

    // ------------------------------------------------------------------ reading a command

    /// <summary>A command's words, as a command line splits them: at spaces, but not inside quotes.</summary>
    public static List<string> Split(string command)
    {
        var words = new List<string>();
        var word = new StringBuilder();
        bool any = false;
        char quote = '\0';
        for (int i = 0; i < command.Length; i++)
        {
            char c = command[i];
            if (quote != '\0')
            {
                if (c == '\\' && quote == '"' && i + 1 < command.Length && command[i + 1] is '"' or '\\') word.Append(command[++i]);
                else if (c == quote) quote = '\0';
                else word.Append(c);
                continue;
            }
            // C3' is a commit's name (a copy of C3), not the start of a quotation.
            bool prime = c == '\'' && word.Length > 0 && char.IsLetterOrDigit(word[^1]) && (i + 1 == command.Length || command[i + 1] is ' ' or '~' or '^' or '\'' or '.');
            if (c is '"' or '\'' && !prime) { quote = c; any = true; }
            else if (c == ' ') { if (any || word.Length > 0) words.Add(word.ToString()); word.Clear(); any = false; }
            else word.Append(prime ? '′' : c);
        }
        if (any || word.Length > 0) words.Add(word.ToString());
        return words;
    }

    /// <summary>A command's options, and what stands beside them.</summary>
    private sealed class Given
    {
        private readonly HashSet<string> _flags = new();
        private readonly Dictionary<string, List<string>> _values = new();
        public List<string> Names { get; } = new();
        /// <summary>What stands after "--": files.</summary>
        public List<string>? Files { get; private set; }

        public bool Is(string flag) => _flags.Contains(flag);
        public string? Of(string name) => _values.GetValueOrDefault(name)?[0];

        /// <param name="flags">The options without a value; names that mean the same are joined with "/".</param>
        /// <param name="values">The options with a value.</param>
        public static Given Read(string command, IReadOnlyList<string> words, string flags, string values = "")
        {
            Dictionary<string, string> Names(string list) => list.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .SelectMany(g => g.Split('/').Select(n => (n, g.Split('/')[^1]))).ToDictionary(x => x.n, x => x.Item2);
            var known = Names(flags);
            var valued = Names(values);
            var given = new Given();
            void Value(string name, string value) { if (!given._values.TryGetValue(name, out var list)) given._values[name] = list = new(); list.Add(value); }
            for (int i = 0; i < words.Count; i++)
            {
                string w = words[i];
                if (given.Files is not null) { given.Files.Add(w); continue; }
                if (w == "--") { given.Files = new(); continue; }
                if (w.Length < 2 || w[0] != '-') { given.Names.Add(w); continue; }
                int eq = w.IndexOf('=');
                if (eq > 0 && valued.TryGetValue(w[..eq], out var with)) { Value(with, w[(eq + 1)..]); continue; }
                if (eq > 0 && known.TryGetValue(w[..eq], out var alone)) { given._flags.Add(alone); continue; }
                if (valued.TryGetValue(w, out var long_))
                {
                    if (i + 1 >= words.Count) throw new Fault($"{w} needs a value after it");
                    Value(long_, words[++i]);
                    continue;
                }
                if (known.TryGetValue(w, out var flag)) { given._flags.Add(flag); continue; }
                // Short options written together: -am is -a and -m.
                if (w[1] != '-')
                {
                    bool all = true;
                    for (int k = 1; k < w.Length && all; k++)
                    {
                        string one = "-" + w[k];
                        if (known.TryGetValue(one, out var f)) given._flags.Add(f);
                        else if (valued.TryGetValue(one, out var v) && k == w.Length - 1 && i + 1 < words.Count) Value(v, words[++i]);
                        else all = false;
                    }
                    if (all) continue;
                }
                throw new Fault($"git {command} {w} is not shown here");
            }
            return given;
        }
    }

    /// <summary>The commit a name stands for: HEAD, a branch, a tag, an id, "main~2", "HEAD^", "HEAD@{1}" or ":/words of its message".</summary>
    private string Find(HistoryState s, string name)
    {
        if (TryFind(s, name) is { } found) return found;
        var known = Kept(s).OrderByDescending(c => _place[c]).Take(4).Select(c => $"{c} {_commits[c].Message.Split('\n')[0]}").ToList();
        throw new Fault($"there is no branch, tag or commit \"{name}\"" + (known.Count == 0 ? ": there is no commit yet" : $" (the last commits: {string.Join(", ", known)}; {{words of its message}} stand for a commit's id)"));
    }

    private string? TryFind(HistoryState s, string name)
    {
        if (name.StartsWith(":/", StringComparison.Ordinal))
        {
            string said = name[2..];
            return _order.AsEnumerable().Reverse().FirstOrDefault(c => s.Here.Contains(c) && _commits[c].Message.Contains(said, StringComparison.OrdinalIgnoreCase));
        }
        int cut = name.IndexOfAny(new[] { '~', '^' });
        string stem = cut < 0 ? name : name[..cut];
        string? at = stem is "HEAD" or "@" or "" ? s.Head
            : stem == "ORIG_HEAD" ? s.Before
            : stem.StartsWith("HEAD@{", StringComparison.Ordinal) && stem.EndsWith('}') && int.TryParse(stem[6..^1], NumberStyles.None, CultureInfo.InvariantCulture, out int back) ? back == 0 ? s.Head : s.Was.ElementAtOrDefault(back - 1)
            : s.Branches.GetValueOrDefault(stem) ?? s.Tags.GetValueOrDefault(stem) ?? Followed(s, stem) ?? ById(s, stem);
        if (at is null) return null;
        for (int i = cut; i >= 0 && i < name.Length;)
        {
            char kind = name[i++];
            int from = i;
            while (i < name.Length && char.IsAsciiDigit(name[i])) i++;
            int n = i == from ? 1 : int.Parse(name[from..i], CultureInfo.InvariantCulture);
            if (kind == '~') for (int k = 0; k < n; k++) at = _commits[at].After.FirstOrDefault() ?? throw new Fault($"{name} goes back too far: {stem} has only {k} commit{(k == 1 ? "" : "s")} before it");
            else if (n > 0) at = _commits[at].After.ElementAtOrDefault(n - 1) ?? throw new Fault($"{name}: that commit has only {_commits[at].After.Count} before it");
        }
        return at;
    }

    private static string? Followed(HistoryState s, string name) =>
        s.Remote is { } remote && name.StartsWith(remote + "/", StringComparison.Ordinal) ? s.Seen.GetValueOrDefault(name[(remote.Length + 1)..]) : null;

    private string? ById(HistoryState s, string name)
    {
        string wanted = name.Replace('\'', '′');
        if (s.Here.Contains(wanted)) return wanted;
        var near = wanted.Length < 4 ? new List<string>() : s.Here.Where(c => c.StartsWith(wanted, StringComparison.OrdinalIgnoreCase) || wanted.StartsWith(c, StringComparison.OrdinalIgnoreCase) && c.Length >= 6).ToList();
        return near.Count == 1 ? near[0] : null;
    }

    // ------------------------------------------------------------------ commits

    private void Register(HistoryCommit c)
    {
        _commits[c.Id] = c;
        _place[c.Id] = _order.Count;
        _order.Add(c.Id);
    }

    private HistoryCommit Make(HistoryState s, string message, IReadOnlyList<string> after, IReadOnlyDictionary<string, string> files, string branch, string? copyOf, string? id, bool replaces = false, bool away = false)
    {
        string called = id?.Replace('\'', '′') ?? "";
        if (called.Length > 0 && _commits.ContainsKey(called)) throw new Fault($"there is a commit \"{called}\" already");
        if (called.Length == 0 && _letters is { } letters)
        {
            if (copyOf is not null && _commits.ContainsKey(copyOf)) { called = copyOf + "′"; while (_commits.ContainsKey(called)) called += "′"; }
            else do called = letters + (++_named).ToString(CultureInfo.InvariantCulture); while (_commits.ContainsKey(called));
        }
        for (int salt = 0; called.Length == 0 || salt > 0 && _commits.ContainsKey(called); salt++)
        {
            string content = $"{message}\n{string.Join(' ', after)}\n{string.Join('\n', files.OrderBy(f => f.Key, StringComparer.Ordinal).Select(f => f.Key + " " + f.Value))}\n{salt}";
            string hex = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(content))).ToLowerInvariant()[..7];
            called = _commits.ContainsKey(hex) ? "" : hex;
        }
        var made = new HistoryCommit(called, message, after, new Dictionary<string, string>(files)) { Branch = branch, CopyOf = copyOf, Replaces = replaces };
        Register(made);
        (away ? s.Away : s.Here).Add(called);
        return made;
    }

    /// <summary>A commit and every one before it.</summary>
    public HashSet<string> Reach(params string?[] from)
    {
        var seen = new HashSet<string>();
        var waiting = new Stack<string>(from.Where(f => f is not null && _commits.ContainsKey(f))!);
        while (waiting.Count > 0)
        {
            var at = waiting.Pop();
            if (!seen.Add(at)) continue;
            foreach (var p in _commits[at].After) if (_commits.ContainsKey(p)) waiting.Push(p);
        }
        return seen;
    }

    /// <summary>The commits something still points to: a branch, a tag, where you are, or a remote branch as last seen.</summary>
    public HashSet<string> Kept(HistoryState s) =>
        Reach(s.Branches.Values.Concat(s.Tags.Values).Concat(s.Seen.Values).Append(s.Head).ToArray());

    public HashSet<string> KeptAway(HistoryState s) => Reach(s.RemoteBranches.Values.Concat(s.RemoteTags.Values).Cast<string?>().ToArray());

    private bool IsIn(string commit, string? tip) => Reach(tip).Contains(commit);

    /// <summary>The latest commit two have in common.</summary>
    private string? Common(string a, string b)
    {
        var both = Reach(a);
        both.IntersectWith(Reach(b));
        var behind = new HashSet<string>(both.SelectMany(c => _commits[c].After));
        return both.Where(c => !behind.Contains(c)).OrderByDescending(c => _place[c]).FirstOrDefault();
    }

    private static readonly IReadOnlyDictionary<string, string> Nothing = new Dictionary<string, string>();
    private IReadOnlyDictionary<string, string> FilesOf(string? commit) => commit is null ? Nothing : _commits[commit].Files;

    /// <summary>The files a commit changed, against the one before it.</summary>
    public IReadOnlyList<string> Changed(string id)
    {
        var mine = _commits[id].Files;
        var old = FilesOf(_commits[id].After.FirstOrDefault(p => _commits.ContainsKey(p)));
        return mine.Keys.Union(old.Keys).Where(p => IsNamed(p) && mine.GetValueOrDefault(p) != old.GetValueOrDefault(p)).Order(StringComparer.Ordinal).ToList();
    }

    private static bool Same(IReadOnlyDictionary<string, string> a, IReadOnlyDictionary<string, string> b) => a.Count == b.Count && a.All(x => b.TryGetValue(x.Key, out var v) && v == x.Value);

    /// <summary>Where you are moves: the branch you are on goes along.</summary>
    private static void Point(HistoryState s, string commit)
    {
        if (s.Head is not null && s.Head != commit) s.Was.Insert(0, s.Head);
        s.Head = commit;
        if (s.Branch is { } b) s.Branches[b] = commit;
    }

    /// <summary>The working files and what is staged become another commit's, with your own changes left as they are where nothing else changes.</summary>
    private void Bring(HistoryState s, IReadOnlyDictionary<string, string> to, string what)
    {
        var from = FilesOf(s.Head);
        foreach (var path in from.Keys.Union(to.Keys).ToList())
        {
            string? a = from.GetValueOrDefault(path), b = to.GetValueOrDefault(path);
            if (a == b) continue;
            string? work = s.Work.GetValueOrDefault(path), index = s.Index.GetValueOrDefault(path);
            // Staged as it will be there: nothing has to change. Taken out of what is staged, and not there either: your file stays yours.
            if (index == b) { if (b is null || work is not null) continue; }
            // Else it has to be as it was, in both places (a file you only deleted comes back). A new file of yours is not written over.
            bool fresh = index is null && a is null, mine = fresh ? work is not null : index != a || work is not null && work != a;
            if (mine) throw new Fault($"{what} would overwrite {(!IsNamed(path) ? "changes that are in no commit yet" : fresh ? $"{path}, a new file of yours" : "your changes in " + path)}: commit {(fresh ? IsNamed(path) ? "it first, or move it away" : "them first, or put them aside with git stash -u" : "or stash them first")}");
            if (b is null) { s.Work.Remove(path); s.Index.Remove(path); } else { s.Work[path] = b; s.Index[path] = b; }
        }
    }

    /// <summary>The changes from <paramref name="old"/> to <paramref name="theirs"/> put on top of <paramref name="ours"/>, file by file.</summary>
    private Dictionary<string, string> Combine(IReadOnlyDictionary<string, string> old, IReadOnlyDictionary<string, string> ours, IReadOnlyDictionary<string, string> theirs,
        IReadOnlyList<string> conflict, List<string> clashed)
    {
        var made = new Dictionary<string, string>();
        foreach (var path in old.Keys.Union(ours.Keys).Union(theirs.Keys))
        {
            string? o = old.GetValueOrDefault(path), a = ours.GetValueOrDefault(path), b = theirs.GetValueOrDefault(path);
            bool both = a != o && b != o && a != b;
            string? now = a == b || b == o ? a : a == o ? b : a is null || b is null ? a ?? b : a + "+" + b;
            if (both && conflict.Contains(path)) clashed.Add(path);
            if (now is not null) made[path] = now;
        }
        foreach (var path in conflict)
            if (!clashed.Contains(path))
            {
                if (_files && (old.ContainsKey(path) || ours.ContainsKey(path) || theirs.ContainsKey(path))) throw new Fault($"{path} cannot conflict: only one side changed it");
                if (_files) throw new Fault($"{path} cannot conflict: there is no such file on both sides");
                clashed.Add(path);
                made[path] = Version();
            }
        return made;
    }

    /// <summary>Nothing may be staged; for a rebase, nothing changed in the files either.</summary>
    private static void NeedClean(HistoryState s, IReadOnlyDictionary<string, string> head, string what, bool files)
    {
        if (s.Halt is { } halt) throw new Fault($"the {halt.Kind} is not finished yet: git add, then git {halt.Kind} --continue (or --abort)");
        var changed = s.Index.Keys.Union(head.Keys).Where(p => s.Index.GetValueOrDefault(p) != head.GetValueOrDefault(p) || files && s.Work.GetValueOrDefault(p) != s.Index.GetValueOrDefault(p)).ToList();
        if (changed.Count == 0) return;
        var named = changed.Where(IsNamed).ToList();
        throw new Fault($"{what} needs your changes committed or stashed first ({(named.Count > 0 ? string.Join(", ", named) : "what a commit that was taken back has left")})");
    }

    private static string Quote(string name) => "'" + name + "'";

    // ------------------------------------------------------------------ init, clone, files

    private string? Init(HistoryState s, List<string> rest)
    {
        if (s.There) throw new Fault("there is a repository already");
        var g = Given.Read("init", rest, "-q/--quiet --bare", "-b/--initial-branch");
        (s.There, s.Branch) = (true, g.Of("--initial-branch") ?? "main");
        return null;
    }

    private string? Clone(HistoryState s, List<string> rest)
    {
        if (s.There) throw new Fault("there is a repository already");
        var g = Given.Read("clone", rest, "-q/--quiet", "-b/--branch --depth");
        if (g.Names.Count == 0) throw new Fault("git clone needs the address of the remote copy");
        s.There = true;
        s.Remote = "origin";
        Take(s);
        string branch = g.Of("--branch") ?? OwnOf(s);
        s.Branch = branch;
        if (s.RemoteBranches.TryGetValue(branch, out var tip))
        {
            Bring(s, FilesOf(tip), "git clone");
            Point(s, tip);
            s.Follows[branch] = branch;
        }
        else if (g.Of("--branch") is not null) throw new Fault($"the remote copy has no branch \"{branch}\"");
        return null;
    }

    private IReadOnlyList<string> Matching(HistoryState s, IEnumerable<string> asked, bool fromHead = false)
    {
        var known = s.Work.Keys.Union(s.Index.Keys).Union(fromHead ? FilesOf(s.Head).Keys : Array.Empty<string>()).Where(IsNamed).ToList();
        var found = new List<string>();
        foreach (var name in asked)
        {
            string n = name.Replace('\\', '/').TrimStart('.').TrimStart('/').TrimEnd('/');
            if (name is "." or "-A" or "*" or ":/" || n.Length == 0) { found.AddRange(known); continue; }
            var mine = known.Where(k => k == name || k == n || k.StartsWith(n + "/", StringComparison.Ordinal) || n.Contains('*') && IgnoreRules.Glob(n, k)).ToList();
            if (mine.Count == 0) throw new Fault($"there is no file {name}");
            found.AddRange(mine);
        }
        return found.Distinct().ToList();
    }

    private string? Add(HistoryState s, List<string> rest)
    {
        var g = Given.Read("add", rest, "-A/--all -u/--update -v/--verbose -f/--force -p/--patch");
        var asked = g.Names.Concat(g.Files ?? new()).ToList();
        if (g.Is("--patch")) throw new Fault("git add -p is not shown here: a file is staged whole");
        if (asked.Count == 0 && !g.Is("--all") && !g.Is("--update")) throw new Fault("git add needs the files to stage (or . for all)");
        if (!_files)
        {
            // The scene is only about commits: there is nothing to stage but what was in conflict.
            foreach (var p in s.Conflicts.Where(p => g.Is("--all") || asked.Contains(".") || asked.Contains(p)).ToList()) { s.Conflicts.Remove(p); s.Index[p] = s.Work[p]; }
            return null;
        }
        foreach (var p in Matching(s, asked.Count == 0 ? new[] { "." } : asked))
        {
            if (g.Is("--update") && !s.Index.ContainsKey(p)) continue;
            s.Conflicts.Remove(p);
            if (s.Work.TryGetValue(p, out var v)) s.Index[p] = v; else s.Index.Remove(p);
        }
        return null;
    }

    private string? Remove(HistoryState s, List<string> rest)
    {
        var g = Given.Read("rm", rest, "--cached -r -f/--force -q/--quiet");
        var head = FilesOf(s.Head);
        foreach (var p in Matching(s, g.Names.Concat(g.Files ?? new())))
        {
            if (!s.Index.TryGetValue(p, out var kept)) throw new Fault($"{p} is not kept by version control yet");
            if (s.Work.TryGetValue(p, out var work) && !g.Is("--force") && !s.Conflicts.Contains(p))
            {
                // What is in no commit would be lost: it asks first.
                bool changed = work != kept, staged = kept != head.GetValueOrDefault(p);
                if (changed && staged) throw new Fault($"what is staged of {p} is neither in the last commit nor in your file: -f removes it anyway");
                if (!g.Is("--cached") && (changed || staged)) throw new Fault($"{p} has changes that are in no commit: --cached keeps the file, -f deletes it anyway");
            }
            s.Index.Remove(p);
            s.Conflicts.Remove(p);
            if (!g.Is("--cached")) s.Work.Remove(p);
        }
        return null;
    }

    private string? MoveFile(HistoryState s, List<string> rest)
    {
        var g = Given.Read("mv", rest, "-f/--force -v/--verbose");
        if (g.Names.Count != 2) throw new Fault("git mv needs the old and the new name");
        var (from, to) = (g.Names[0], g.Names[1]);
        if (!s.Index.Remove(from, out var v)) throw new Fault($"there is no file {from}");
        s.Index[to] = v;
        if (s.Work.Remove(from, out var w)) s.Work[to] = w;
        return null;
    }

    private string? Clean(HistoryState s, List<string> rest)
    {
        var g = Given.Read("clean", rest, "-f/--force -d -x -X -n/--dry-run");
        if (!g.Is("--force")) throw new Fault("git clean deletes only with -f");
        foreach (var p in s.Work.Keys.Where(p => IsNamed(p) && !s.Index.ContainsKey(p)).ToList()) s.Work.Remove(p);
        return null;
    }

    private string? Restore(HistoryState s, List<string> rest)
    {
        var g = Given.Read("restore", rest, "-S/--staged -W/--worktree", "-s/--source");
        var asked = g.Names.Concat(g.Files ?? new()).ToList();
        if (asked.Count == 0) throw new Fault("git restore needs the files to bring back");
        bool staged = g.Is("--staged"), work = !staged || g.Is("--worktree");
        if (staged && s.Head is null && g.Of("--source") is null) throw new Fault($"there is no commit yet to take it from: git rm --cached {asked[0]} takes it out of what is staged");
        return FromBefore(s, g, asked, staged, work);
    }

    /// <summary>Files come back as they were: in the working folder, in what is staged, or both.</summary>
    private string? FromBefore(HistoryState s, Given g, List<string> asked, bool staged, bool work)
    {
        var from = g.Of("--source") is { } source ? FilesOf(Find(s, source)) : staged ? FilesOf(s.Head) : s.Index;
        foreach (var p in Matching(s, asked, fromHead: true))
        {
            var v = from.GetValueOrDefault(p);
            if (!staged && from == s.Index && s.Conflicts.Contains(p)) throw new Fault(InConflict(p));
            if (staged && v is null && !s.Index.ContainsKey(p) && asked.Contains(p)) throw new Fault($"{p} is not staged");
            if (work && v is null && !s.Index.ContainsKey(p)) { if (asked.Contains(p)) throw new Fault($"{p} is new: there is no earlier version to bring back"); continue; }
            s.Conflicts.Remove(p);
            if (staged) { if (v is null) s.Index.Remove(p); else s.Index[p] = v; }
            if (work) { if (v is null) s.Work.Remove(p); else s.Work[p] = v; }
        }
        return null;
    }

    private static string InConflict(string path) => $"{path} is in conflict: put it right and git add it, or take one side with git checkout --ours or --theirs";

    // ------------------------------------------------------------------ commit

    private string? Commit(HistoryState s, List<string> rest, string? id)
    {
        var g = Given.Read("commit", rest, "-a/--all --amend --no-edit --allow-empty -q/--quiet -v/--verbose -s/--signoff --no-verify", "-m/--message -F/--file --author --date");
        if (g.Names.Count > 0 || g.Files is { Count: > 0 }) throw new Fault("git commit takes what is staged: name the files with git add (or write the message after -m)");
        if (g.Is("--all")) foreach (var p in s.Index.Keys.ToList()) if (s.Work.TryGetValue(p, out var v)) { s.Index[p] = v; s.Conflicts.Remove(p); } else s.Index.Remove(p);
        if (s.Conflicts.Count > 0) throw new Fault($"there is still a conflict in {string.Join(", ", s.Conflicts)}: put it right, then git add");
        if (s.Halt is { Kind: "rebase" } && !g.Is("--amend")) throw new Fault("the rebase goes on with git rebase --continue");
        string? message = g.Of("--message");
        if (g.Is("--amend"))
        {
            if (s.Head is not { } old) throw new Fault("there is no commit yet to change");
            if (_commits[old].After is [var one] && Same(s.Index, FilesOf(one)) && !g.Is("--allow-empty")) throw new Fault("nothing would be left in the commit: git reset HEAD~1 takes it back");
            var c = Make(s, message ?? _commits[old].Message, _commits[old].After, s.Index, s.Branch ?? "", old, id, replaces: true);
            Point(s, c.Id);
            return "the last commit is replaced by a new one";
        }
        if (message is null && s.Halt is null) throw new Fault("a commit needs its message: -m \"…\"");
        if (message is { Length: 0 }) throw new Fault("the message is empty");
        var after = new List<string>();
        if (s.Head is { } head) after.Add(head);
        if (s.Halt is { Kind: "merge", Other: { } other }) after.Add(other);
        if (s.Halt is null && !g.Is("--allow-empty") && Same(s.Index, FilesOf(s.Head)))
        {
            if (SettingUp && _files) foreach (var (p, v) in s.Work.ToList()) if (IsNamed(p)) s.Index[p] = v;
            bool taken = !Same(s.Index, FilesOf(s.Head));
            if (_files && !SettingUp)
            {
                var waiting = s.Work.Keys.Where(p => IsNamed(p) && s.Work[p] != s.Index.GetValueOrDefault(p)).ToList();
                throw new Fault(waiting.Count > 0 ? $"nothing is staged: git add {waiting[0]} first" : "nothing has changed since the last commit");
            }
            if (!taken)
            {
                string v = Version();
                s.Index[Unnamed + v] = v;
                s.Work[Unnamed + v] = v;
            }
        }
        string? copy = s.Halt is { Kind: "cherry-pick" } picked ? picked.Copying : null;
        var made = Make(s, message ?? s.Halt!.Message, after, s.Index, s.Branch ?? "", copy, id);
        string? result = s.Halt is { Kind: "merge" } ? "a merge commit joins both" : null;
        s.Halt = null;
        Point(s, made.Id);
        return result;
    }

    // ------------------------------------------------------------------ branches

    private static void NameProblem(string name)
    {
        if (name.StartsWith('-') || name.Contains("..") || name.EndsWith('/') || name.EndsWith(".lock") || name.Any(c => c is ' ' or '~' or '^' or ':' or '?' or '*' or '[' or '\\')) throw new Fault($"\"{name}\" cannot be a branch's name");
    }

    private string? Branch(HistoryState s, List<string> rest)
    {
        var g = Given.Read("branch", rest, "-d/--delete -D -m/--move -M -a/--all -r/--remotes -v/--verbose -vv --list -f/--force --show-current --merged --no-merged", "-u/--set-upstream-to");
        if (g.Of("--set-upstream-to") is { } follow)
        {
            string of = g.Names.FirstOrDefault() ?? s.Branch ?? throw new Fault("you are on no branch");
            if (Followed(s, follow) is null) throw new Fault($"there is no remote branch \"{follow}\"");
            s.Follows[of] = follow[(s.Remote!.Length + 1)..];
            return null;
        }
        if (g.Is("--delete") || g.Is("-D"))
        {
            if (g.Names.Count == 0) throw new Fault("which branch is to be deleted?");
            foreach (var name in g.Names)
            {
                if (!s.Branches.TryGetValue(name, out var tip)) throw new Fault($"there is no branch \"{name}\"");
                if (name == s.Branch) throw new Fault($"you are on {name}: switch to another branch first");
                bool merged = IsIn(tip, s.Head) || s.Follows.TryGetValue(name, out var f) && s.Seen.TryGetValue(f, out var seen) && IsIn(tip, seen);
                if (!merged && !g.Is("-D") && !g.Is("--force")) throw new Fault($"{name} has commits that are merged nowhere: -D deletes it anyway");
                s.Branches.Remove(name);
                s.Follows.Remove(name);
            }
            return null;
        }
        if (g.Is("--move") || g.Is("-M"))
        {
            string old = g.Names.Count > 1 ? g.Names[0] : s.Branch ?? throw new Fault("you are on no branch"), now = g.Names.LastOrDefault() ?? throw new Fault("what is the new name?");
            NameProblem(now);
            if (s.Branches.ContainsKey(now) && !g.Is("-M")) throw new Fault($"there is a branch \"{now}\" already");
            if (s.Branches.Remove(old, out var tip)) s.Branches[now] = tip; else if (s.Head is not null || old != s.Branch) throw new Fault($"there is no branch \"{old}\"");
            if (s.Branch == old) s.Branch = now;
            return null;
        }
        if (g.Names.Count == 0) return null;
        Create(s, g.Names[0], g.Names.ElementAtOrDefault(1), g.Is("--force"));
        return null;
    }

    private void Create(HistoryState s, string name, string? at, bool again)
    {
        NameProblem(name);
        if (s.Branches.ContainsKey(name) && !again) throw new Fault($"there is a branch \"{name}\" already");
        string start = at is null ? s.Head ?? throw new Fault("there is no commit yet for a branch to point to") : Find(s, at);
        s.Branches[name] = start;
        if (at is not null && Followed(s, at) is not null) s.Follows[name] = at[(s.Remote!.Length + 1)..];
    }

    private string? Switch(HistoryState s, List<string> rest)
    {
        var g = Given.Read("switch", rest, "-d/--detach -q/--quiet --guess -", "-c/--create -C/--force-create");
        string? create = g.Of("--create") ?? g.Of("--force-create");
        if (create is not null) return Start(s, create, g.Names.FirstOrDefault(), g.Of("--force-create") is not null);
        if (g.Names.Count != 1) throw new Fault("git switch needs the branch to go to");
        if (g.Is("--detach")) { Leave(s, Find(s, g.Names[0]), null, "git switch"); return "on a commit, on no branch"; }
        if (GoTo(s, g.Names[0], "git switch")) return null;
        throw new Fault(TryFind(s, g.Names[0]) is not null ? $"git switch goes to branches: git switch --detach {g.Names[0]} goes to a commit" : $"there is no branch \"{g.Names[0]}\": git switch -c {g.Names[0]} makes it");
    }

    /// <summary>A new branch, and you on it.</summary>
    private string? Start(HistoryState s, string name, string? at, bool again)
    {
        NeedNoHalt(s, "switch");
        if (s.Head is null && at is null) { NameProblem(name); s.Branch = name; return null; }   // no commit yet: only the name changes
        Create(s, name, at, again);
        Leave(s, s.Branches[name], name, "git switch");
        return null;
    }

    private static void NeedNoHalt(HistoryState s, string what)
    {
        if (s.Halt is { } halt) throw new Fault($"the {halt.Kind} is not finished yet, so git {what} has to wait");
    }

    private bool GoTo(HistoryState s, string name, string what)
    {
        NeedNoHalt(s, what[4..]);
        if (name == "-")
        {
            name = s.Last ?? throw new Fault("you have been on no other branch yet");
            if (!s.Branches.ContainsKey(name))
            {
                if (!Has(name)) throw new Fault($"{name}, where you were before, is not there any more");
                if (what == "git switch") throw new Fault($"you were on a commit before, on no branch: git switch --detach {name}");
                Leave(s, name, null, what);
                return true;
            }
        }
        if (s.Branches.TryGetValue(name, out var tip)) { Leave(s, tip, name, what); return true; }
        // A branch only the remote copy has: a branch of the same name is made here that follows it.
        if (s.Seen.TryGetValue(name, out var seen)) { s.Branches[name] = seen; s.Follows[name] = name; Leave(s, seen, name, what); return true; }
        return false;
    }

    private void Leave(HistoryState s, string to, string? branch, string what)
    {
        NeedNoHalt(s, what[4..]);
        Bring(s, FilesOf(to), what);
        if (s.Head is not null) s.Last = s.Branch ?? s.Head;
        if (s.Head is not null && s.Head != to) s.Was.Insert(0, s.Head);
        (s.Head, s.Branch) = (to, branch);
    }

    private string? Checkout(HistoryState s, List<string> rest)
    {
        var g = Given.Read("checkout", rest, "--ours --theirs --detach -q/--quiet -f/--force -", "-b -B");
        if ((g.Of("-b") ?? g.Of("-B")) is { } create) return Start(s, create, g.Names.FirstOrDefault(), g.Of("-B") is not null);
        if (g.Is("--ours") || g.Is("--theirs"))
        {
            foreach (var p in g.Names.Concat(g.Files ?? new()))
            {
                if (!s.Conflicts.Contains(p)) throw new Fault($"there is no conflict in {p}");
                s.Work[p] = Version();
            }
            return null;
        }
        if (g.Files is { Count: > 0 } files)
        {
            var from = g.Names.Count > 0 ? FilesOf(Find(s, g.Names[0])) : null;
            foreach (var p in files)
            {
                if (from is null && s.Conflicts.Contains(p)) throw new Fault(InConflict(p));
                if ((from ?? s.Index).GetValueOrDefault(p) is not { } v) throw new Fault($"there is no file {p}" + (from is null ? "" : $" in {g.Names[0]}"));
                s.Work[p] = v;
                if (from is not null) s.Index[p] = v;
            }
            return null;
        }
        if (g.Is("--detach") && g.Names.Count < 2) { Leave(s, Find(s, g.Names.FirstOrDefault() ?? "HEAD"), null, "git checkout"); return "on a commit, on no branch"; }
        if (g.Names.Count != 1) throw new Fault("git checkout needs a branch or a commit");
        if (g.Names[0] is "HEAD" or "@") return null;   // where you are already
        if (GoTo(s, g.Names[0], "git checkout")) return null;
        if (TryFind(s, g.Names[0]) is { } commit) { Leave(s, commit, null, "git checkout"); return "on a commit, on no branch"; }
        if (g.Names[0] == "." || s.Index.ContainsKey(g.Names[0])) return Restore(s, new() { g.Names[0] });
        throw new Fault($"there is no branch or commit \"{g.Names[0]}\": git checkout -b {g.Names[0]} makes a branch");
    }

    // ------------------------------------------------------------------ merge

    private string? Merge(HistoryState s, List<string> rest, string? id, IReadOnlyList<string> conflict)
    {
        var g = Given.Read("merge", rest, "--no-ff --ff-only --ff --squash --no-edit --abort --continue --no-commit --allow-unrelated-histories -q/--quiet", "-m/--message");
        if (g.Is("--abort")) return Abort(s, "merge");
        if (g.Is("--continue")) { if (s.Halt?.Kind != "merge") throw new Fault("there is no merge to finish"); return Commit(s, new(), id); }
        if (g.Names.Count != 1) throw new Fault(g.Names.Count == 0 ? "git merge needs the branch to merge" : "only one branch is merged at a time here");
        string name = g.Names[0], other = Find(s, name);
        return Join(s, other, g.Of("--message") ?? "Merge " + Theirs(s, name) + Into(s), id, conflict, g.Is("--no-ff"), g.Is("--ff-only"), g.Is("--squash"), g.Is("--no-commit"), g.Is("--allow-unrelated-histories"));
    }

    /// <summary>What is merged, as the message of a merge names it: a branch (or the earlier part of one), a tag or a commit.</summary>
    private static string Theirs(HistoryState s, string name)
    {
        if (Followed(s, name) is not null) return "remote-tracking branch " + Quote(name);
        if (s.Branches.ContainsKey(name)) return "branch " + Quote(name);
        if (s.Tags.ContainsKey(name)) return "tag " + Quote(name);
        var back = System.Text.RegularExpressions.Regex.Match(name, @"^(.+?)(\^+|~\d*)$");
        return back.Success && s.Branches.ContainsKey(back.Groups[1].Value) ? $"branch {Quote(back.Groups[1].Value)}{(back.Groups[2].Value == "~0" ? "" : " (early part)")}" : "commit " + Quote(name);
    }

    /// <summary>The end of a merge's message: where it is merged into, unless that is the main branch.</summary>
    private static string Into(HistoryState s) => s.Branch is "main" or "master" ? "" : " into " + (s.Branch ?? "HEAD");

    private string? Join(HistoryState s, string other, string message, string? id, IReadOnlyList<string> conflict, bool always, bool onlyForward, bool squash, bool wait, bool strangers)
    {
        NeedNoHalt(s, "merge");
        if (s.Head is not { } head) { Bring(s, FilesOf(other), "git merge"); Point(s, other); return null; }
        s.Before = head;
        if (IsIn(other, head)) { NoConflict(conflict); return "already up to date"; }
        if (IsIn(head, other) && !always)
        {
            NoConflict(conflict);
            Bring(s, FilesOf(other), "git merge");
            if (squash) return "all its changes are staged, not committed yet";
            Point(s, other);
            return "fast-forward: the branch only moves on";
        }
        if (!IsIn(head, other) && Common(head, other) is null && !strangers) throw new Fault("the two have no commit in common, so they are not one history: --allow-unrelated-histories joins them anyway");
        if (onlyForward) throw new Fault("it cannot go straight ahead: both branches have commits of their own");
        if (!Same(s.Index, FilesOf(head))) throw new Fault("git merge needs what is staged committed first");
        var clashed = new List<string>();
        var both = Combine(FilesOf(Common(head, other)), FilesOf(head), FilesOf(other), conflict, clashed);
        Bring(s, both, "git merge");
        if (clashed.Count > 0)
        {
            foreach (var p in clashed) { s.Conflicts.Add(p); s.Index[p] = FilesOf(head).GetValueOrDefault(p) ?? "0"; s.Work[p] = Version(); }
            s.Halt = new HistoryHalt("merge", head, s.Branch, message, squash ? null : other, null, Array.Empty<string>());
            return "conflict in " + string.Join(", ", clashed);
        }
        if (squash) return "all its changes are staged, not committed yet";
        if (wait) { s.Halt = new HistoryHalt("merge", head, s.Branch, message, other, null, Array.Empty<string>()); return "merged, not committed yet"; }
        var c = Make(s, message, new[] { head, other }, both, s.Branch ?? "", null, id);
        Point(s, c.Id);
        return "a merge commit joins both";
    }

    private static void NoConflict(IReadOnlyList<string> conflict)
    {
        if (conflict.Count > 0) throw new Fault($"{conflict[0]} cannot conflict: only one side has new commits");
    }

    private string? Abort(HistoryState s, string kind)
    {
        if (s.Halt is not { } halt || halt.Kind != kind) throw new Fault($"there is no {kind} to stop");
        s.Halt = null;
        s.Conflicts.Clear();
        (s.Head, s.Branch) = (halt.Back, halt.Branch);
        foreach (var p in s.Work.Keys.Where(p => s.Index.ContainsKey(p)).ToList()) s.Work.Remove(p);
        s.Index.Clear();
        foreach (var (p, v) in FilesOf(halt.Back)) { s.Index[p] = v; s.Work[p] = v; }
        return "back to how it was";
    }

    // ------------------------------------------------------------------ rebase, cherry-pick, revert

    private string? Rebase(HistoryState s, List<string> rest, string? id, IReadOnlyList<string> conflict)
    {
        var g = Given.Read("rebase", rest, "--continue --abort --skip -i/--interactive -q/--quiet --autosquash", "--onto");
        if (g.Is("--abort")) return Abort(s, "rebase");
        if (g.Is("--continue") || g.Is("--skip"))
        {
            if (s.Halt is not { Kind: "rebase" } halt) throw new Fault("there is no rebase to go on with");
            if (s.Conflicts.Count > 0 && !g.Is("--skip")) throw new Fault($"there is still a conflict in {string.Join(", ", s.Conflicts)}: put it right, then git add");
            if (g.Is("--skip")) { foreach (var p in s.Conflicts) { var v = FilesOf(s.Head).GetValueOrDefault(p); if (v is null) { s.Work.Remove(p); s.Index.Remove(p); } else { s.Work[p] = v; s.Index[p] = v; } } s.Conflicts.Clear(); }
            else
            {
                var old = _commits[halt.Copying!];
                var c = Make(s, old.Message, new[] { s.Head! }, s.Index, halt.Branch ?? "", old.Id, id);
                s.Was.Insert(0, s.Head!);
                s.Head = c.Id;
            }
            s.Halt = null;
            return Land(s, halt.Rest, halt.Branch, halt.Back, conflict, null);
        }
        if (g.Is("--interactive")) throw new Fault("git rebase -i is not shown here: git reset --soft and git commit join commits, git rebase moves them");
        if (g.Names.Count == 0) throw new Fault("git rebase needs the branch to put your commits on");
        NeedClean(s, FilesOf(s.Head), "git rebase", true);
        string upstream = Find(s, g.Names[0]), onto = g.Of("--onto") is { } o ? Find(s, o) : upstream;
        if (g.Names.Count > 1 && !GoTo(s, g.Names[1], "git rebase")) throw new Fault($"there is no branch \"{g.Names[1]}\"");
        if (s.Head is not { } head) throw new Fault("there is no commit yet to move");
        var moving = InTurn(head, Reach(upstream));
        if (moving.Count == 0)
        {
            NoConflict(conflict);
            if (onto == head) return "already up to date";
            Bring(s, FilesOf(onto), "git rebase");
            s.Before = head;
            Point(s, onto);
            return "fast-forward: the branch only moves on";
        }
        // Already in a line on top of it: nothing has to move.
        if (_commits[moving[0]].After.Count == 1 && _commits[moving[0]].After[0] == onto && moving.All(c => _commits[c].After.Count < 2) && conflict.Count == 0) return "already up to date";
        moving.RemoveAll(c => _commits[c].After.Count > 1);   // merges are left out, as they usually are
        s.Before = head;
        string? branch = s.Branch;
        Bring(s, FilesOf(onto), "git rebase");
        s.Was.Insert(0, head);
        (s.Head, s.Branch) = (onto, null);
        return Land(s, moving, branch, head, conflict, id);
    }

    /// <summary>The commits up to one, without those of another line, in the order they are made again: where a merge joined two lines, first those of the first line.</summary>
    private List<string> InTurn(string tip, HashSet<string> without)
    {
        // How many of the commits after each one are still to come: it has its turn when there are none.
        var waits = Reach(tip).Where(c => !without.Contains(c)).ToDictionary(c => c, _ => 0);
        foreach (var c in waits.Keys.ToList()) foreach (var p in _commits[c].After) if (waits.TryGetValue(p, out int n)) waits[p] = n + 1;
        var made = new List<string>();
        var next = new Stack<string>();
        if (waits.ContainsKey(tip)) next.Push(tip);
        while (next.TryPop(out var c))
        {
            made.Add(c);
            foreach (var p in _commits[c].After) if (waits.TryGetValue(p, out int n)) { waits[p] = n - 1; if (n == 1) next.Push(p); }
        }
        made.Reverse();
        return made;
    }

    /// <summary>Commits made again, one by one, on where you are; then the branch comes along.</summary>
    private string? Land(HistoryState s, IReadOnlyList<string> moving, string? branch, string back, IReadOnlyList<string> conflict, string? id)
    {
        int count = 0;
        for (int k = 0; k < moving.Count; k++)
        {
            var old = _commits[moving[k]];
            var clashed = new List<string>();
            var asked = conflict.Where(p => !_files || FilesOf(old.After.FirstOrDefault()).GetValueOrDefault(p) != old.Files.GetValueOrDefault(p)).ToList();
            var files = Combine(FilesOf(old.After.FirstOrDefault()), FilesOf(s.Head), old.Files, asked, clashed);
            if (Same(files, FilesOf(s.Head)) && clashed.Count == 0) continue;   // it is in there already
            Bring(s, files, "git rebase");
            if (clashed.Count > 0)
            {
                foreach (var p in clashed) { s.Conflicts.Add(p); s.Index[p] = FilesOf(s.Head).GetValueOrDefault(p) ?? "0"; s.Work[p] = Version(); }
                s.Halt = new HistoryHalt("rebase", back, branch, old.Message, null, old.Id, moving.Skip(k + 1).ToList());
                return "conflict in " + string.Join(", ", clashed);
            }
            var c = Make(s, old.Message, new[] { s.Head! }, files, branch ?? "", old.Id, count == 0 ? id : null);
            s.Was.Insert(0, s.Head!);
            s.Head = c.Id;
            count++;
        }
        if (conflict.Count > 0) throw new Fault($"{conflict[0]} cannot conflict: only one side changed it");
        s.Branch = branch;
        if (branch is not null) s.Branches[branch] = s.Head!;
        return count == 0 ? null : count == 1 ? "one new commit; the old one is left behind" : $"{count} new commits; the old ones are left behind";
    }

    private List<string> Range(HistoryState s, IEnumerable<string> names, string what)
    {
        var made = new List<string>();
        foreach (var n in names)
        {
            int dots = n.IndexOf("..", StringComparison.Ordinal);
            if (dots > 0)
            {
                var kept = Reach(Find(s, n[..dots]));
                made.AddRange(Reach(Find(s, n[(dots + 2)..])).Where(c => !kept.Contains(c)).OrderBy(c => _place[c]));
            }
            else made.Add(Find(s, n));
        }
        if (made.Count == 0) throw new Fault($"git {what} needs a commit");
        return made;
    }

    private string? CherryPick(HistoryState s, List<string> rest, string? id, IReadOnlyList<string> conflict)
    {
        var g = Given.Read("cherry-pick", rest, "--continue --abort -n/--no-commit -x -e/--edit --skip", "-m/--mainline");
        if (g.Is("--abort")) return Abort(s, "cherry-pick");
        if (g.Is("--continue")) { if (s.Halt?.Kind != "cherry-pick") throw new Fault("there is no cherry-pick to finish"); return Commit(s, new(), id); }
        NeedClean(s, FilesOf(s.Head), "git cherry-pick", false);
        if (s.Head is null) throw new Fault("there is no commit yet to put it on");
        foreach (var picked in Range(s, g.Names, "cherry-pick"))
        {
            var old = _commits[picked];
            if (old.After.Count > 1 && g.Of("--mainline") is null) throw new Fault($"{picked} is a merge: git cherry-pick -m 1 {picked}");
            string head = s.Head!;
            var clashed = new List<string>();
            var files = Combine(FilesOf(old.After.FirstOrDefault()), FilesOf(head), old.Files, conflict, clashed);
            if (Same(files, FilesOf(head)) && clashed.Count == 0) throw new Fault($"this branch has the change of {picked} already");
            Bring(s, files, "git cherry-pick");
            if (clashed.Count > 0)
            {
                foreach (var p in clashed) { s.Conflicts.Add(p); s.Index[p] = FilesOf(head).GetValueOrDefault(p) ?? "0"; s.Work[p] = Version(); }
                s.Halt = new HistoryHalt("cherry-pick", head, s.Branch, old.Message, null, picked, Array.Empty<string>());
                return "conflict in " + string.Join(", ", clashed);
            }
            if (g.Is("--no-commit")) continue;
            var c = Make(s, old.Message, new[] { head }, files, s.Branch ?? "", picked, id);
            id = null;
            Point(s, c.Id);
        }
        return g.Is("--no-commit") ? "its change is staged, not committed yet" : null;
    }

    private string? Revert(HistoryState s, List<string> rest, string? id, IReadOnlyList<string> conflict)
    {
        var g = Given.Read("revert", rest, "--continue --abort -n/--no-commit --no-edit -e/--edit", "-m/--mainline");
        if (g.Is("--abort")) return Abort(s, "revert");
        if (g.Is("--continue")) { if (s.Halt?.Kind != "revert") throw new Fault("there is no revert to finish"); return Commit(s, new(), id); }
        NeedClean(s, FilesOf(s.Head), "git revert", false);
        foreach (var undone in Range(s, g.Names, "revert").AsEnumerable().Reverse())
        {
            var old = _commits[undone];
            if (old.After.Count > 1 && g.Of("--mainline") is null) throw new Fault($"{undone} is a merge: git revert -m 1 {undone}");
            if (!IsIn(undone, s.Head)) throw new Fault($"{undone} is not on this branch");
            // The undoing of an undoing brings the change back, and is called so.
            string head = s.Head!, message = old.Message.StartsWith("Revert \"", StringComparison.Ordinal) && !old.Message.StartsWith("Revert \"Revert \"", StringComparison.Ordinal)
                ? "Reapply" + old.Message["Revert".Length..] : $"Revert \"{old.Message}\"";
            var clashed = new List<string>();
            var files = Combine(old.Files, FilesOf(head), FilesOf(old.After.FirstOrDefault()), conflict, clashed);
            if (Same(files, FilesOf(head)) && clashed.Count == 0) throw new Fault($"nothing of {undone} is left to undo");
            Bring(s, files, "git revert");
            if (clashed.Count > 0)
            {
                foreach (var p in clashed) { s.Conflicts.Add(p); s.Index[p] = FilesOf(head).GetValueOrDefault(p) ?? "0"; s.Work[p] = Version(); }
                s.Halt = new HistoryHalt("revert", head, s.Branch, message, null, undone, Array.Empty<string>());
                return "conflict in " + string.Join(", ", clashed);
            }
            if (g.Is("--no-commit")) continue;
            var c = Make(s, message, new[] { head }, files, s.Branch ?? "", null, id);
            id = null;
            Point(s, c.Id);
        }
        return g.Is("--no-commit") ? "the opposite change is staged, not committed yet" : "a new commit undoes it; nothing is lost";
    }

    // ------------------------------------------------------------------ reset, stash, tag, log

    private string? Reset(HistoryState s, List<string> rest)
    {
        var g = Given.Read("reset", rest, "--soft --mixed --hard --keep --merge -q/--quiet");
        var names = g.Names.ToList();
        bool whole = g.Is("--soft") || g.Is("--mixed") || g.Is("--hard") || g.Is("--keep") || g.Is("--merge");
        // With files it only takes them out of what is staged.
        var files = (g.Files ?? new()).Concat(names.Skip(names.Count > 0 && TryFind(s, names[0]) is not null ? 1 : 0)).ToList();
        // What is not staged stays as it is.
        if (files.Count > 0 && !whole) files.RemoveAll(p => s.Work.ContainsKey(p) && !s.Index.ContainsKey(p) && !FilesOf(s.Head).ContainsKey(p));
        else if (files.Count > 0) throw new Fault($"there is no branch, tag or commit \"{files[0]}\"");
        if (files.Count == 0 && (g.Files is { Count: > 0 } || names.Count > 0 && TryFind(s, names[0]) is null)) return null;
        if (files.Count > 0) return FromBefore(s, Given.Read("reset", new List<string>(), ""), files, true, false);
        if (s.Head is not { } head) throw new Fault("there is no commit yet to go back to");
        string to = names.Count == 0 ? head : Find(s, names[0]);
        var target = FilesOf(to);
        // A commit that is not in your line can be gone to as well: back to one that was left behind.
        bool back = IsIn(to, head), tidy = Same(s.Work.Where(w => s.Index.ContainsKey(w.Key)), s.Index) && Same(s.Index, FilesOf(head));
        static bool Same(IEnumerable<KeyValuePair<string, string>> a, IReadOnlyDictionary<string, string> b) { var one = a.ToList(); return one.Count == b.Count && one.All(x => b.GetValueOrDefault(x.Key) == x.Value); }
        if (g.Is("--hard"))
        {
            foreach (var p in s.Work.Keys.Where(p => s.Index.ContainsKey(p) || target.ContainsKey(p)).ToList()) s.Work.Remove(p);
            s.Index.Clear();
            foreach (var (p, v) in target) { s.Index[p] = v; s.Work[p] = v; }
        }
        else if (!g.Is("--soft"))
        {
            s.Index.Clear();
            foreach (var (p, v) in target) s.Index[p] = v;
        }
        s.Conflicts.Clear();
        if (s.Halt is { Kind: not "rebase" }) s.Halt = null;
        s.Before = head;
        Point(s, to);
        string who = s.Branch is { } on ? "the branch " + on : "HEAD";
        if (to == head) return tidy || g.Is("--soft") ? null : g.Is("--hard") ? "your files are as in the last commit again" : "nothing is staged any more; the changes stay in your files";
        if (!back) return g.Is("--hard") ? $"{who} is there now, and your files are as in that commit" : $"{who} is there now; your files have not changed";
        return $"{who} goes back; " + (g.Is("--soft") ? "the changes stay staged" : g.Is("--hard") ? "the changes are gone from your files" : "the changes stay in your files");
    }

    private string? Stash(HistoryState s, List<string> rest)
    {
        string what = rest.Count > 0 && rest[0] is "push" or "save" or "pop" or "apply" or "drop" or "clear" or "list" or "show" ? rest[0] : "push";
        var g = Given.Read("stash", rest.Skip(rest.Count > 0 && rest[0] == what ? 1 : 0).ToList(), "-u/--include-untracked -a/--all -k/--keep-index --index -q/--quiet", "-m/--message");
        if (what is "list" or "show") return null;
        if (what is "push" or "save")
        {
            NeedNoHalt(s, "stash");
            if (s.Head is null) throw new Fault("there is no commit yet that the files could go back to");
            var on = FilesOf(s.Head);
            var moved = s.Work.Keys.Union(s.Index.Keys).Union(on.Keys).Where(p => (s.Index.ContainsKey(p) || on.ContainsKey(p) || g.Is("--include-untracked") || g.Is("--all")) && (s.Work.GetValueOrDefault(p) != on.GetValueOrDefault(p) || s.Index.GetValueOrDefault(p) != on.GetValueOrDefault(p))).ToList();
            if (g.Files is { Count: > 0 } only) moved = moved.Where(only.Contains).ToList();
            if (moved.Count == 0 && _files) throw new Fault("there is nothing to stash" + (s.Work.Keys.Any(p => IsNamed(p) && !s.Index.ContainsKey(p)) ? ": new files are stashed only with -u" : ""));
            s.Stash.Insert(0, new HistoryStash(moved.Where(s.Work.ContainsKey).ToDictionary(p => p, p => s.Work[p]), moved.Where(s.Index.ContainsKey).ToDictionary(p => p, p => s.Index[p]), new Dictionary<string, string>(on), moved.Where(p => !s.Work.ContainsKey(p)).ToList(), g.Of("--message") ?? "WIP"));
            foreach (var p in moved)
            {
                if (on.TryGetValue(p, out var v)) { s.Work[p] = v; s.Index[p] = v; } else { s.Work.Remove(p); s.Index.Remove(p); }
            }
            return null;
        }
        if (what == "clear") { s.Stash.Clear(); return null; }
        int n = 0;
        if (g.Names.Count > 0 && !int.TryParse(g.Names[0].Replace("stash@{", "").TrimEnd('}'), NumberStyles.None, CultureInfo.InvariantCulture, out n)) throw new Fault($"there is no stash \"{g.Names[0]}\"");
        if (n >= s.Stash.Count) throw new Fault(s.Stash.Count == 0 ? "nothing is stashed" : $"there are only {s.Stash.Count} stashes");
        if (what is "pop" or "apply")
        {
            var kept = s.Stash[n];
            foreach (var p in kept.Work.Keys.Concat(kept.Gone))
                if (s.Work.GetValueOrDefault(p) != s.Index.GetValueOrDefault(p) || s.Index.GetValueOrDefault(p) != FilesOf(s.Head).GetValueOrDefault(p)) throw new Fault($"your changes in {p} are in the way: commit them first");
            foreach (var p in kept.Gone) { s.Work.Remove(p); if (g.Is("--index")) s.Index.Remove(p); }
            foreach (var (p, v) in kept.Work)
            {
                s.Work[p] = v;
                // A file that was new and staged comes back staged, as it was in the folder; everything else comes back as a change in the files.
                if (kept.Index.TryGetValue(p, out var i) && (g.Is("--index") || !kept.On.ContainsKey(p))) s.Index[p] = g.Is("--index") ? i : v;
            }
        }
        if (what is "pop" or "drop") s.Stash.RemoveAt(n);
        return null;
    }

    private string? Tag(HistoryState s, List<string> rest)
    {
        var g = Given.Read("tag", rest, "-a/--annotate -d/--delete -l/--list -f/--force -s/--sign -n", "-m/--message");
        if (g.Is("--delete"))
        {
            foreach (var n in g.Names) if (!s.Tags.Remove(n)) throw new Fault($"there is no tag \"{n}\"");
            return null;
        }
        if (g.Names.Count == 0 || g.Is("--list")) return null;
        string name = g.Names[0];
        if (s.Tags.ContainsKey(name) && !g.Is("--force")) throw new Fault($"there is a tag \"{name}\" already");
        s.Tags[name] = Find(s, g.Names.ElementAtOrDefault(1) ?? "HEAD");
        return null;
    }

    private string? Look(HistoryState s, string what, List<string> rest, List<string> lit)
    {
        if (s.Head is null) throw new Fault("there is no commit yet to show");
        if (what == "reflog") { lit.AddRange(s.Was.Prepend(s.Head).Distinct().Where(s.Here.Contains)); return null; }
        var names = rest.Where(r => !r.StartsWith('-')).ToList();
        if (what == "show") { lit.Add(names.Count == 0 ? s.Head : Find(s, names[0])); return null; }
        int most = rest.Select(r => r.Length > 1 && r[0] == '-' && int.TryParse(r[1..], NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? n : 0).Append(0).Max();
        var from = rest.Contains("--all") ? Kept(s) : names.Count > 0 && names[0].Contains("..") ? Range(s, names, "log").ToHashSet() : Reach(names.Count > 0 && TryFind(s, names[0]) is { } at ? at : s.Head);
        var order = from.OrderByDescending(c => _place[c]).ToList();
        lit.AddRange(most > 0 ? order.Take(most) : order);
        return null;
    }

    // ------------------------------------------------------------------ the remote copy

    private static string NeedRemote(HistoryState s) => s.Remote ?? throw new Fault("this copy knows of no remote copy: git remote add origin <address> first");

    private string? RemoteCopy(HistoryState s, List<string> rest)
    {
        if (rest.Count == 0 || rest[0] == "-v") return null;
        if (rest[0] == "add")
        {
            if (rest.Count < 3) throw new Fault("git remote add needs a name and an address");
            if (s.Remote is not null) throw new Fault($"the remote copy \"{s.Remote}\" is there already, and one is shown here");
            s.Remote = rest[1];
            return null;
        }
        if (rest[0] is "remove" or "rm") { NeedRemote(s); s.Remote = null; s.Seen.Clear(); s.Follows.Clear(); return null; }
        throw new Fault($"git remote {rest[0]} is not shown here");
    }

    /// <summary>The branch the remote copy itself is on: what a clone starts with.</summary>
    private static string OwnOf(HistoryState s) => s.RemoteBranches.Count == 0 || s.RemoteBranches.ContainsKey("main") ? "main" : s.RemoteBranches.Keys.First();

    /// <summary>What the remote copy has comes here.</summary>
    private void Take(HistoryState s, string? only = null)
    {
        foreach (var (branch, tip) in s.RemoteBranches)
        {
            if (only is not null && branch != only) continue;
            foreach (var c in Reach(tip).OrderBy(c => _place[c])) s.Here.Add(c);
            s.Seen[branch] = tip;
        }
        // A single branch comes without the tags on it.
        if (only is null) foreach (var (tag, at) in s.RemoteTags) if (s.Here.Contains(at)) s.Tags.TryAdd(tag, at);
    }

    private string? Fetch(HistoryState s, List<string> rest)
    {
        var g = Given.Read("fetch", rest, "-p/--prune --all --tags -q/--quiet");
        string remote = NeedRemote(s);
        if (g.Names.Count > 0 && g.Names[0] != remote) throw new Fault($"there is no remote copy \"{g.Names[0]}\"");
        string? only = g.Names.ElementAtOrDefault(1);
        if (only is not null && !s.RemoteBranches.ContainsKey(only)) throw new Fault($"the remote copy has no branch \"{only}\"");
        int had = s.Here.Count;
        Take(s, only);
        if (g.Is("--prune")) foreach (var gone in s.Seen.Keys.Where(k => !s.RemoteBranches.ContainsKey(k)).ToList()) s.Seen.Remove(gone);
        return s.Here.Count == had ? "nothing new there" : null;
    }

    private string? Pull(HistoryState s, List<string> rest, string? id, IReadOnlyList<string> conflict)
    {
        var g = Given.Read("pull", rest, "-r/--rebase --no-rebase --ff-only --ff --no-ff --allow-unrelated-histories -q/--quiet --no-edit");
        string remote = NeedRemote(s);
        NeedNoHalt(s, "pull");
        if (g.Names.Count > 0 && g.Names[0] != remote) throw new Fault($"there is no remote copy \"{g.Names[0]}\"");
        string? named = g.Names.ElementAtOrDefault(1), branch = named ?? (s.Branch is { } b ? s.Follows.GetValueOrDefault(b) : null);
        if (branch is null)
        {
            // It has fetched by the time it asks what to join.
            Take(s);
            throw new Fault(s.Branch is null ? "you are on no branch" : $"{s.Branch} follows no remote branch yet: git pull {remote} {s.Branch}", done: s);
        }
        if (!s.RemoteBranches.TryGetValue(branch, out var tip)) throw new Fault($"the remote copy has no branch \"{branch}\"");
        Take(s, named);
        var fetched = s.Clone();
        string? how = g.Is("--rebase") ? "rebase" : g.Is("--ff-only") ? "only" : g.Is("--no-rebase") || g.Is("--no-ff") || g.Is("--ff") ? "merge" : s.Joins;
        try
        {
            // Both have commits of their own: it asks how to join them, unless that has been said.
            if (how is null && s.Head is { } head && !IsIn(tip, head) && !IsIn(head, tip))
                throw new Fault("both copies have new commits, so it asks how to join them: git pull --no-rebase merges, git pull --rebase puts yours on top");
            if (how == "rebase") return Rebase(s, new() { remote + "/" + branch }, id, conflict);
            return Join(s, tip, $"Merge branch {Quote(branch)} of {remote}{Into(s)}", id, conflict, g.Is("--no-ff"), how == "only", false, false, g.Is("--allow-unrelated-histories"));
        }
        // What was fetched before it stopped is here all the same.
        catch (Fault f) when (f.Done is null) { throw new Fault(f.Message, f.Rejected, fetched); }
    }

    private string? Push(HistoryState s, List<string> rest)
    {
        var g = Given.Read("push", rest, "-u/--set-upstream -f/--force --force-with-lease --tags -d/--delete --follow-tags -q/--quiet --all");
        string remote = NeedRemote(s);
        if (g.Names.Count > 0 && g.Names[0] != remote) throw new Fault($"there is no remote copy \"{g.Names[0]}\"");
        string? asked = g.Names.ElementAtOrDefault(1);
        if (g.Is("--delete"))
        {
            if (asked is "main" or "master" && asked == OwnOf(s) && s.RemoteBranches.ContainsKey(asked)) throw new Fault($"rejected: {asked} is the branch the remote copy is on, so it is not deleted", rejected: true);
            if (asked is null || !s.RemoteBranches.Remove(asked) && !s.RemoteTags.Remove(asked)) throw new Fault($"the remote copy has no branch \"{asked}\"");
            s.Seen.Remove(asked);
            return null;
        }
        void Send(string tip) { foreach (var c in Reach(tip)) s.Away.Add(c); }
        if (g.Is("--tags") && s.Tags.Count == 0 && asked is null) throw new Fault("there is no tag to push");
        if (g.Is("--tags")) { foreach (var (t, at) in s.Tags) { s.RemoteTags[t] = at; Send(at); } if (asked is null) return null; }
        if (asked is not null && s.Tags.TryGetValue(asked, out var tagged) && !s.Branches.ContainsKey(asked)) { s.RemoteTags[asked] = tagged; Send(tagged); return null; }
        string from = asked is null ? s.Branch ?? throw new Fault("you are on no branch") : asked.Split(':')[0], to;
        if (from == "HEAD") from = s.Branch ?? throw new Fault("you are on no branch");
        if (asked is not null) to = asked.Contains(':') ? asked[(asked.IndexOf(':') + 1)..] : from;
        else if (g.Is("--set-upstream")) to = from;
        else to = s.Follows.GetValueOrDefault(from) ?? throw new Fault($"{from} follows no remote branch yet: git push -u {remote} {from}");
        if (!s.Branches.TryGetValue(from, out var mine)) throw new Fault(s.Head is null ? "there is no commit yet to push" : $"there is no branch \"{from}\"");
        if (s.RemoteBranches.TryGetValue(to, out var theirs))
        {
            if (theirs == mine) { if (g.Is("--set-upstream")) s.Follows[from] = to; s.Seen[to] = mine; return "everything is there already"; }
            if (g.Is("--force-with-lease") && s.Seen.GetValueOrDefault(to) != theirs) throw new Fault("rejected: the remote copy has commits this copy has not seen", rejected: true);
            if (!IsIn(theirs, mine) && !g.Is("--force") && !g.Is("--force-with-lease")) throw new Fault("rejected: the remote copy has commits that are not on this branch", rejected: true);
        }
        Send(mine);
        s.RemoteBranches[to] = mine;
        s.Seen[to] = mine;
        if (g.Is("--set-upstream")) s.Follows[from] = to;
        return null;
    }

    // ------------------------------------------------------------------ the three places

    /// <summary>The files that differ from what is staged, and those staged that differ from the last commit: each with new, changed, deleted or conflict.</summary>
    public (IReadOnlyList<(string Path, string State)> Working, IReadOnlyList<(string Path, string State)> Staged) Places(HistoryState s)
    {
        static string How(string? before, string? now) => before is null ? "new" : now is null ? "deleted" : "changed";
        var working = s.Work.Keys.Union(s.Index.Keys).Where(p => IsNamed(p) && (s.Conflicts.Contains(p) || s.Work.GetValueOrDefault(p) != s.Index.GetValueOrDefault(p)))
            .Order(StringComparer.Ordinal).Select(p => (p, s.Conflicts.Contains(p) ? "conflict" : How(s.Index.GetValueOrDefault(p), s.Work.GetValueOrDefault(p)))).ToList();
        var head = FilesOf(s.Head);
        var staged = s.Index.Keys.Union(head.Keys).Where(p => IsNamed(p) && !s.Conflicts.Contains(p) && s.Index.GetValueOrDefault(p) != head.GetValueOrDefault(p))
            .Order(StringComparer.Ordinal).Select(p => (p, How(head.GetValueOrDefault(p), s.Index.GetValueOrDefault(p)))).ToList();
        return (working, staged);
    }
}
