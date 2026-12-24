using System.Globalization;
using System.Text;

namespace ClickTrail.Core.Video;

public sealed partial class HistoryFamily
{
    private static IEnumerable<string> GraphProblems(History h)
    {
        if (h.Steps.Count == 0 && h.Start.Count == 0 && string.IsNullOrWhiteSpace(h.Repository) && h.Remote.Count == 0)
        {
            yield return "it needs \"steps\": [{ \"command\": \"git init\" }, { \"command\": \"git commit -m \\\"First page\\\"\" }] (or \"repository\": a folder whose history is read).";
            yield break;
        }
        if (h.Ids is { Length: > 0 } ids && !(ids.Length <= 2 && ids.All(char.IsAsciiLetter))) yield return "\"ids\" is a letter that commits are called by with a number (\"C\": C1, C2), or leave it out.";
        if (h.Commits is < 1 or > RealRepository.MostCommits) yield return $"\"commits\" is how many of the last commits are read: 1 to {RealRepository.MostCommits}.";
        if (h.Commits is not null && string.IsNullOrWhiteSpace(h.Repository)) yield return "\"commits\" goes with \"repository\" (how many of its last commits are read).";
        foreach (var f in h.Files.Where(f => string.IsNullOrWhiteSpace(f.Name))) { yield return "each of \"files\" needs its \"name\"."; break; }
        if (h.Files.GroupBy(f => f.Name).FirstOrDefault(g => g.Key.Length > 0 && g.Count() > 1) is { } twice) yield return $"\"files\" names {twice.Key} twice.";
        if (h.Files.Count > 7) yield return $"\"files\" has {h.Files.Count} files: keep to 7, so that they can be followed.";
        if (h.Files.FirstOrDefault(f => f.Name.Length > 34) is { } wide) yield return $"\"files\": the name {Cut(wide.Name, 50)} is too long to be read: at most 34 letters.";
        bool wrong = false;
        for (int k = 0; k < h.Steps.Count; k++)
        {
            var s = h.Steps[k];
            int things = (s.Command is null ? 0 : 1) + (s.Other is null ? 0 : 1) + (s.Delete is null ? 0 : 1) + (s.Edit is null || s.Other is not null ? 0 : 1);
            string? said = things > 1 || things == 0 && s.Note is null ? $"step {k + 1} does one thing: \"command\", \"edit\" (files that change), \"delete\" or \"other\" (someone else's commit)."
                : s.Edit is { Count: 0 } || s.Delete is { Count: 0 } ? $"step {k + 1} names no file."
                : s.Command is { Length: > 110 } ? $"step {k + 1}'s command has {s.Command.Length} letters: at most 110 can be read."
                : s.Conflict is not null && s.Command is null ? $"step {k + 1}: \"conflict\" goes with a command that joins two sides (a merge, a rebase, a pull, a cherry-pick)."
                : s.Fails && s.Command is null ? $"step {k + 1}: \"fails\" goes with a \"command\" that is refused." : null;
            if (said is null) continue;
            wrong = true;
            yield return said;
        }
        if (wrong || h.Repository is { Length: > 0 } folder && !Path.IsPathFullyQualified(folder)) yield break;

        var story = HistoryStory.Of(h);
        if (story.Fault is { } fault) { yield return fault + "."; yield break; }
        int told = 0;
        for (int k = 0; k < story.Moves.Count && told < 3; k++)
        {
            if (story.Moves[k] is not { } move) continue;
            var step = h.Steps[k];
            string which = $"step {k + 1}" + (step.Command is { } c ? $" ({Cut(c, 60)})" : "");
            if (move.Fault is { } why && !move.Rejected && !step.Fails) { told++; yield return $"{which} cannot be run: {why}."; }
            else if (move.Fault is null && step.Fails) { told++; yield return $"{which} is marked \"fails\", but it works: leave \"fails\" out."; }
            else if (move.Fault is null && step.Conflict is { Count: > 0 } && move.After.Conflicts.Count == 0) { told++; yield return $"{which}: nothing can conflict there, so leave \"conflict\" out."; }
        }
        if (told > 0) yield break;
        if (h.Show.Contains(HistoryPart.Remote) && HistoryDrawing.States(story).All(s => s.Away.Count == 0)) yield return "\"show\" asks for the remote copy, but nothing is ever in it: push to it, or give it commits (\"remote\": [\"First page\"]).";
        if (h.Show.Contains(HistoryPart.Places) && !story.Files) yield return "\"show\" asks for the three places, but no file is named: \"files\": [{ \"name\": \"app.js\" }].";
        if (h.Show is [HistoryPart.Commands]) yield return "\"show\" has only the commands: add \"graph\" or \"places\", or use a terminal scene.";
        if (HistoryDrawing.States(story).Max(s => Math.Max(s.Branches.Count, s.RemoteBranches.Count)) is > 7 and var branches && string.IsNullOrWhiteSpace(h.Repository)) yield return $"it has {branches} branches at once: keep to 7, so that they can be told apart.";
        if (HistoryDrawing.States(story).All(s => s.Here.Count == 0 && s.Away.Count == 0) && !story.Files) yield return "no commit is ever made, so there is nothing to draw: add a \"git commit\", or \"files\" to follow.";
    }

    private static string? DescribeGraph(History h)
    {
        var story = HistoryStory.Of(h);
        if (story.Fault is not null) return null;
        var end = HistoryDrawing.States(story)[^1];
        var said = new StringBuilder(h.Repository is null ? "A history of commits, drawn as commands are run." : "The history of a repository.");
        var commands = h.Steps.Where(s => s.Command is not null).Select(s => s.Command!).ToList();
        if (commands.Count > 0) said.Append(" The commands: ").Append(string.Join("; ", commands.Take(12))).Append('.');
        if (end.Head is { } head)
        {
            said.Append($" At the end you are on {(end.Branch is { } b ? "the branch " + b : "a commit of its own")}, at “{FirstLine(story.Repo[head].Message)}”");
            var others = end.Branches.Where(x => x.Key != end.Branch).Select(x => $"{x.Key} is at “{FirstLine(story.Repo[x.Value].Message)}”").Take(4).ToList();
            if (others.Count > 0) said.Append("; ").Append(And(others));
            said.Append('.');
        }
        return said.ToString();
    }

    private static ScenePlan PlanGraph(History h, PlanInput input)
    {
        var story = HistoryStory.Of(h, input.Tall ? 9 : 12);
        if (story.Fault is null) return new HistoryDrawing(h, story, input).Draw();
        // It is told by the check; a preview still has to show something.
        var sheet = new FigureSheet(input.Tall ? 900 : 1400, 300);
        sheet.Label(sheet.Width / 2, 150, sheet.Width - 60, char.ToUpperInvariant(story.Fault[0]) + story.Fault[1..], 32, "bad", "center", "regular", 4).Name = "fault";
        return new FigurePlan(sheet) { End = 0.5, Notes = new[] { story.Fault } };
    }
}

/// <summary>Draws a history scene's graph, its three places and its remote copy as its commands are run.</summary>
internal sealed partial class HistoryDrawing
{
    /// <summary>How long a commit travels from one copy to the other, a copy flies to its new place, and labels take to move.</summary>
    private const double Travel = 0.75, Flight = 0.7, Labels = 0.6;

    private readonly History _h;
    private readonly HistoryStory _story;
    private readonly HistoryRepo _repo;
    private readonly PlanInput _in;
    private readonly IReadOnlyList<HistoryState> _states;
    private readonly bool _inside, _graph, _places, _remote, _commands;
    private bool _up;
    /// <summary>
    /// The commits that stand where the one they replace stood. A commit that was amended after it had been pushed is
    /// not one of them: the remote branch still leads to the old one, so both are there.
    /// </summary>
    private readonly HashSet<string> _instead = new();
    /// <summary>Each commit's place along the way, the same in both copies.</summary>
    private readonly Dictionary<string, int> _along = new();
    private readonly Dictionary<string, string> _colours = new();
    private readonly Copy _mine, _theirs;
    private int _columns = 1;
    private FigureSheet _sheet = new();
    private readonly List<double> _keys = new();
    private readonly List<(double, KeyKind)> _otherKeys = new();
    private readonly List<(double, string)> _sounds = new();

    /// <summary>A copy of the repository as it is drawn: this one, or the remote one.</summary>
    private sealed class Copy
    {
        public bool Away;
        public List<string> Commits = new();
        /// <summary>From which state on each commit is there, and from which on nothing leads to it any more.</summary>
        public Dictionary<string, int> Since = new(), Until = new(), Lane = new();
        /// <summary>Each commit's place along the way in this copy, how many there are, and how many are seen at once.</summary>
        public Dictionary<string, int> Place = new();
        public int Places = 1, Seen = 1;
        public int Lanes = 1;
        public double[] Across = Array.Empty<double>();
        public double Left, Top, Width, Height;
        /// <summary>From one commit to the next; and, with one a row: where its words, its message and its labels start, and whether the labels are on the same line.</summary>
        public double Step, WordsLeft, MessageLeft, MessageWide, FlagsLeft;
        public bool SameLine;
        public Figure? Window, Track;
        public readonly Dictionary<string, List<Figure>> Parts = new();
        public readonly Dictionary<string, Figure> Dots = new(), Rings = new();
        public readonly Dictionary<string, List<Figure>> Lines = new();
        public readonly Dictionary<string, (Figure Flag, Figure? Stem)> Flags = new();
        public readonly HashSet<string> Gone = new();
        public IReadOnlySet<string> Has(HistoryState s) => Away ? s.Away : s.Here;
    }

    /// <summary>A label at a commit: a branch, a tag, a remote branch as last seen, or where you are.</summary>
    private sealed record Flag(string Key, string Text, string Commit, string Fill, string Edge, string Ink, string? Icon, bool Bold)
    {
        public double Width, High;
        public double X, Y;
        /// <summary>How many places it takes in a stack: "you are here" stands in two lines.</summary>
        public int Places = 1;
    }

    public HistoryDrawing(History h, HistoryStory story, PlanInput input)
    {
        (_h, _story, _repo, _in, _states) = (h, story, story.Repo, input, States(story));
        bool Any(Func<HistoryState, bool> of) => _states.Any(of);
        bool commits = Any(s => s.Here.Count > 0);
        // Without a word about it: what the commands have to do with.
        bool travels = Any(s => s.Away.Count > 0) && string.IsNullOrWhiteSpace(h.Repository);
        var show = h.Show.Count > 0 ? h.Show.ToHashSet() : null;
        _commands = show?.Contains(HistoryPart.Commands) ?? h.Steps.Any(s => s.Command is not null);
        _remote = (show?.Contains(HistoryPart.Remote) ?? travels) && Any(s => s.Away.Count > 0);
        _graph = (show?.Contains(HistoryPart.Graph) ?? true) && (commits || _remote);
        _places = (show?.Contains(HistoryPart.Places) ?? story.Files && !_remote) && story.Files;
        if (_remote) _graph = true;
        _mine = new Copy();
        _theirs = new Copy { Away = true };
        _inside = _repo.Commits.Count > 0 && _repo.Commits.All(c => c.Id.Length <= 3);
        _up = h.Direction is { } way ? way == HistoryDirection.Up : input.Tall || !string.IsNullOrWhiteSpace(h.Repository);
        if (!_graph) return;
        Gather(_mine);
        if (_remote) Gather(_theirs);
        foreach (var c in _repo.Commits)
            if (c is { Replaces: true, CopyOf: { } old } && new[] { _mine, _theirs }.All(o => !o.Since.TryGetValue(c.Id, out int from) || !Kept(o, _states[from]).Contains(old))) _instead.Add(c.Id);
        int next = 0;
        foreach (var c in _repo.Commits.Where(c => _mine.Since.ContainsKey(c.Id) || _theirs.Since.ContainsKey(c.Id)))
            _along[c.Id] = _instead.Contains(c.Id) && _along.TryGetValue(c.CopyOf!, out int same) ? same : next++;
        _columns = Math.Max(1, next);
        Colours();
        foreach (var c in Shown) Lanes(c);
        foreach (var c in Shown)
        {
            // Side by side, or one along the other, a commit stands at the same place in both; one over another each has its own rows.
            int row = 0;
            foreach (var id in c.Commits) c.Place[id] = !Over ? _along[id] : _instead.Contains(id) && c.Place.TryGetValue(_repo[id].CopyOf!, out int same) ? same : row++;
            c.Places = Over ? Math.Max(1, row) : _columns;
        }
        if (h.Direction is null && !_up) Turn();
    }

    /// <summary>
    /// In a wide frame a history goes to the right. Lanes, labels and a second copy one under another take much of its
    /// height, though: where that makes the words small, or not everything is seen at once, one commit a row is easier to read.
    /// </summary>
    private void Turn()
    {
        const double enough = 20.9;
        var right = Seen();
        if (right.All && right.Words >= enough) return;
        _up = true;
        var up = Seen();
        _up = up.All && !right.All || up.All == right.All && right.Words < enough && up.Words > right.Words + 0.5;

        (bool All, double Words) Seen()
        {
            Measure();
            return (_mine.Seen >= _mine.Places, _size * FigureChecks.Scale(new FigureSheet(_width, _height)));
        }
    }

    /// <summary>An upright frame: the two copies stand one over the other, each with rows of its own.</summary>
    private bool Over => _in.Tall && _up && _remote;

    /// <summary>How everything stands at the start and after each step.</summary>
    public static IReadOnlyList<HistoryState> States(HistoryStory story)
    {
        var made = new List<HistoryState> { story.Opening };
        foreach (var m in story.Moves) made.Add(m?.After ?? made[^1]);
        return made;
    }

    // ------------------------------------------------------------------ which commits, on which line

    private HashSet<string> Kept(Copy c, HistoryState s) => c.Away ? _repo.KeptAway(s) : _repo.Kept(s);

    private void Gather(Copy c)
    {
        for (int i = 0; i < _states.Count; i++)
        {
            var kept = Kept(c, _states[i]);
            foreach (var id in kept)
            {
                c.Since.TryAdd(id, i);
                c.Until[id] = int.MaxValue;
            }
            foreach (var id in c.Since.Keys) if (!kept.Contains(id) && c.Until[id] == int.MaxValue) c.Until[id] = i;
        }
        // A commit that is only passed by (made and left behind in one command) is not drawn.
        c.Commits = _repo.Commits.Select(x => x.Id).Where(c.Since.ContainsKey).ToList();
    }

    private string LineOf(string id) => _repo[id].Branch;

    private void Colours()
    {
        void Take(string name) { if (name.Length > 0 && !_colours.ContainsKey(name)) _colours[name] = "c" + (_colours.Count % 8 + 1).ToString(CultureInfo.InvariantCulture); }
        Take(MainLine);
        foreach (var id in _along.Keys) Take(LineOf(id));
        foreach (var s in _states) { foreach (var b in s.Branches.Keys) Take(b); foreach (var b in s.RemoteBranches.Keys) Take(b); }
    }

    private string MainLine => _along.Keys.Select(LineOf).FirstOrDefault(b => b is "main" or "master") ?? _along.Keys.Select(LineOf).FirstOrDefault(b => b.Length > 0) ?? "main";
    private string Colour(string line) => _colours.GetValueOrDefault(line, "soft");
    private string? First(Copy c, string id) => _repo[id].After.FirstOrDefault(c.Since.ContainsKey);

    /// <summary>No commit that is still there stands on a lane between two places.</summary>
    private bool Free(Copy c, int lane, int from, int to, string coming) =>
        !c.Commits.Any(x => c.Lane.TryGetValue(x, out int on) && on == lane && _along[x] > from && _along[x] < to && x != coming && c.Until[x] >= c.Since[coming]);

    /// <summary>
    /// Each branch keeps to a lane of its own, the main one to the first. When two lines of one branch part (yours and the
    /// remote one's), what came from the other copy gets a lane beside it, until a merge brings both together; a lane is
    /// used again once the branch on it has been joined.
    /// </summary>
    private void Lanes(Copy c)
    {
        var there = c.Away ? _mine : _theirs;
        bool Foreign(string id) => _remote && there.Since.TryGetValue(id, out int first) && first < c.Since[id];
        var lines = new Dictionary<string, string>();
        foreach (var id in c.Commits)
        {
            string line = LineOf(id), beside = line + "′";
            bool aside = First(c, id) is { } before && Foreign(id) && _repo[id].After.Skip(1).All(o => lines.GetValueOrDefault(o) != line)
                && (lines[before] == beside || c.Commits.Any(n => n != id && LineOf(n) == line && !Foreign(n) && First(c, n) == before));
            lines[id] = aside ? beside : line;
        }
        var goes = new Dictionary<string, int>();
        void Extend(string line, int to) => goes[line] = Math.Max(goes.GetValueOrDefault(line, 0), to);
        foreach (var id in c.Commits)
        {
            Extend(lines[id], _along[id]);
            foreach (var other in _repo[id].After.Skip(1).Where(c.Since.ContainsKey)) Extend(lines[other], _along[id]);
        }
        string main = MainLine;
        var last = new Dictionary<string, (int Lane, string Id)>();
        var taken = new List<List<(double From, double To)>> { new() };
        foreach (var id in c.Commits)
        {
            var commit = _repo[id];
            string line = lines[id];
            int at = _along[id], lane;
            string? p = First(c, id);
            if (_instead.Contains(id) && c.Lane.TryGetValue(commit.CopyOf!, out int same)) lane = same;
            else if (last.TryGetValue(line, out var run) && (p is null || commit.After.Contains(run.Id) || _along[p] >= _along[run.Id] || Free(c, run.Lane, _along[p], at, id) || c.Lane[p] != run.Lane && Free(c, c.Lane[p], _along[p], at, id))) lane = run.Lane;
            else if (p is not null && LineOf(p).Length == 0 && !c.Commits.Any(x => c.Lane.TryGetValue(x, out int on) && on == c.Lane[p] && _along[x] > _along[p])) lane = c.Lane[p];
            else if (line == main && !last.ContainsKey(line)) lane = 0;
            else
            {
                double from = p is null ? at : _along[p] + 0.2, to = Math.Max(at, goes[line]);
                lane = 1;
                while (lane < taken.Count && taken[lane].Any(x => x.From < to && x.To > from)) lane++;
                while (taken.Count <= lane) taken.Add(new());
                taken[lane].Add((from, to));
            }
            c.Lane[id] = lane;
            last[line] = (lane, id);
        }
        c.Lanes = c.Lane.Count == 0 ? 1 : c.Lane.Values.Max() + 1;
    }

    // ------------------------------------------------------------------ labels

    private const int MostFlags = 4;

    /// <summary>The labels of a copy at one state, those nearest to their commit first.</summary>
    private List<Flag> FlagsAt(Copy c, HistoryState s)
    {
        var made = new List<Flag>();
        bool real = !string.IsNullOrWhiteSpace(_h.Repository);
        void Add(string key, string text, string commit, string colour, string? icon, bool bold = false)
        {
            if (c.Since.ContainsKey(commit)) made.Add(new Flag(key, HistoryFamily.Cut(text, 26), commit, colour + "-soft", colour, "ink", icon, bold));
        }
        if (c.Away)
        {
            foreach (var (t, at) in s.RemoteTags) Add("tag " + t, t, at, "warn", "tag");
            foreach (var (b, at) in s.RemoteBranches) Add("branch " + b, b, at, Colour(b), "branch", true);
        }
        else
        {
            foreach (var (t, at) in s.Tags) Add("tag " + t, t, at, "warn", "tag");
            // A real repository's remote branches are only said where they are not simply beside the branch here.
            foreach (var (b, at) in s.Seen) if (!real || s.Branches.GetValueOrDefault(b) != at) Add("seen " + b, s.Remote + "/" + b, at, Colour(b), "cloud");
            foreach (var (b, at) in s.Branches.Where(b => b.Key != s.Branch)) Add("branch " + b, b, at, Colour(b), "branch", true);
            if (s.Branch is { } on && s.Branches.TryGetValue(on, out var mine)) Add("branch " + on, on, mine, Colour(on), "branch", true);
            if (s.Head is { } head && c.Since.ContainsKey(head))
            {
                // Where the commits stand close it takes two lines, so that it keeps clear of the lines beside it.
                string where = s.Branch is null ? "on no branch" : "you are here";
                made.Add(new Flag("head", _headLines == 1 ? "HEAD: " + where : "HEAD\n" + where, head, s.Branch is null ? "warn" : "accent", "none", s.Branch is null ? "on-warn" : "on-accent", _headLines == 1 ? "pin" : null, true) { Places = _headLines });
            }
        }
        foreach (var g in made.GroupBy(f => f.Commit).Where(g => g.Count() > MostFlags).ToList())
        {
            var keep = g.Reverse().Take(MostFlags - 1).ToHashSet();
            made.RemoveAll(f => f.Commit == g.Key && !keep.Contains(f));
            made.Insert(0, new Flag("more " + g.Key, $"+{g.Count() - keep.Count} more", g.Key, "head", "line", "ink", null, false));
        }
        foreach (var f in made) (f.Width, f.High) = (WideAs(f.Text, f.Icon is not null), f.Places == 1 ? _flagHigh : _size * 2.72 + 10);
        return made;
    }

    private double WideAs(string text, bool icon) => Math.Ceiling(text.Split('\n').Max(l => FigureKit.WidthOf(l, _size)) * 1.06 + (icon ? _size * 1.7 : 0) + 24);

    // ------------------------------------------------------------------ measures

    private double _size = 20, _step, _dot, _flagHigh, _idHigh, _wordsHigh, _laneGap, _messageWide, _idWide, _firstLeft;
    private int _wordLines, _headLines = 1;
    private double _placesTop, _width, _height;
    /// <summary>How high a sheet 900 wide may be in an upright frame: what is left between the bands that video sites cover, under a title.</summary>
    private const double Tallest = 1060;
    /// <summary>The names of the two copies: over them, or beside them where there is room.</summary>
    private double _titleHigh, _titleWide;
    private const double Bar = 62, Margin = 26;
    private double NoteHigh => _in.Tall ? 92 : 52;

    private string MessageOf(string id)
    {
        string m = _repo[id].Message;
        int cut = m.IndexOf('\n');
        return (cut < 0 ? m : m[..cut]).Trim();
    }

    /// <summary>How many lines words take in a room, by the usual width of letters.</summary>
    private static int LinesIn(string text, double room, double size)
    {
        int lines = 1;
        double x = 0;
        foreach (var word in text.Split(' '))
        {
            double one = word.Length * 0.53 * size, space = 0.28 * size;
            if (x > 0 && x + space + one > room) { lines++; x = one; } else x += (x > 0 ? space : 0) + one;
        }
        return lines;
    }

    private static string Fitting(string text, double room, double size, int lines)
    {
        if (LinesIn(text, room, size) <= lines) return text;
        for (int n = text.Length - 1; n > 4; n--) if (LinesIn(HistoryFamily.Cut(text, n), room, size) <= lines) return HistoryFamily.Cut(text, n);
        return HistoryFamily.Cut(text, 4);
    }

    /// <summary>How high the stack of labels over a lane gets, at any time.</summary>
    private int Stack(Copy c, int lane) => _states.Max(s => { var f = FlagsAt(c, s); Levels(c, f); return f.Where(x => c.Lane[x.Commit] == lane).Select(x => (int)x.Y + x.Places).DefaultIfEmpty(0).Max(); });

    /// <summary>
    /// Labels over their commit, one on another; a stack that would run into its neighbour's starts higher. The level is left in Y.
    /// </summary>
    private void Levels(Copy c, List<Flag> flags)
    {
        var placed = new List<Flag>();
        foreach (var g in flags.GroupBy(f => f.Commit).OrderBy(g => _along[g.Key]))
        {
            var stack = g.ToList();
            double x = _along[g.Key] * _step;
            int level = 0;
            bool Hits(int from) => stack.Select((f, k) => (f, k)).Any(s => placed.Any(o => c.Lane[o.Commit] == c.Lane[g.Key] && (int)o.Y < from + s.k + s.f.Places && from + s.k < (int)o.Y + o.Places
                && Math.Abs(o.X - x) < (o.Width + s.f.Width) / 2 + 6));
            while (Hits(level)) level++;
            for (int k = 0; k < stack.Count; k++) { stack[k].X = x; stack[k].Y = level + k; placed.Add(stack[k]); }
        }
    }

    private void Measure()
    {
        _size = 20;
        // Words get larger in the sheet's units when the sheet has to be seen smaller, so that they stay as easy to read.
        for (int round = 0; round < 4; round++)
        {
            if (_up) MeasureUp(); else MeasureRight();
            double needed = 17.6 / (_in.Tall ? 960 / 900.0 * Math.Min(1, Tallest / _height) : FigureChecks.Scale(new FigureSheet(_width, _height)));
            if (needed <= _size + 0.05) break;
            _size = needed;
        }
    }

    private double Top => (_commands ? Bar + 8 : 0) + NoteHigh;

    private void MeasureRight()
    {
        (_dot, _flagHigh, _idHigh) = (_inside ? _size * 2.8 : _size * 1.9, _size * 1.75, _inside ? 0 : _size * 1.45);
        double least = _inside ? _size * 6.4 : _size * 7.4, most = _size * 13.6;
        (_titleHigh, _titleWide) = !_remote ? (0, 0) : _in.Tall ? (42, 0) : (0, _size * 9.5);
        _width = _in.Tall ? 900 : Math.Clamp(_columns * _size * 9.8 + _titleWide + Margin * 2, 1200, 1600);
        double aspect = _in.Tall ? 0 : 1700.0 / 820;
        for (int round = 0; round < 3; round++)
        {
            // When they do not all fit, half a place is left free after the last one, for its labels.
            double room = _width - _titleWide - Margin * 2;
            bool all = _columns * least <= room;
            _mine.Seen = _theirs.Seen = all ? _columns : Math.Max(1, (int)(room / least - 0.55));
            _step = all ? Math.Min(most, room / _columns) : room / (_mine.Seen + 0.55);
            _firstLeft = _titleWide + (all ? (_width - _titleWide - _columns * _step) / 2 : Margin);
            _headLines = WideAs("HEAD: you are here", true) <= _step - 10 ? 1 : 2;
            (_mine.Step, _theirs.Step, _messageWide) = (_step, _step, _step - 22);
            var said = _mine.Commits.Select(MessageOf).ToList();
            _wordLines = Math.Clamp(said.Select(m => LinesIn(m, _messageWide, _size)).DefaultIfEmpty(1).Max(), 1, _in.Tall || _mine.Lanes < 3 ? 3 : 2);
            _wordsHigh = _wordLines * _size * 1.36;
            double y = Top;
            if (_graph)
            {
                foreach (var c in _remote ? new[] { _theirs, _mine } : new[] { _mine })
                {
                    (c.Left, c.Width, c.Top) = (0, _width, y);
                    double at = y + _titleHigh;
                    c.Across = new double[c.Lanes];
                    for (int lane = 0; lane < c.Lanes; lane++)
                    {
                        at += Stack(c, lane) * (_flagHigh + 4) + 14 + _dot / 2;
                        c.Across[lane] = at;
                        at += _dot / 2 + 8 + _idHigh + (c.Away ? 0 : _wordsHigh) + (lane + 1 < c.Lanes ? 14 : 8);
                    }
                    c.Height = at - y;
                    y = at + 16;
                }
            }
            _placesTop = y;
            if (_places) y += PlacesHigh(_width) + 4;
            _height = y - 4;
            if (_width >= _height * aspect - 1) break;
            _width = _height * aspect;
        }
    }

    private void MeasureUp()
    {
        (_titleWide, _headLines) = (0, 1);
        if (!_in.Tall) { LayUp(); return; }
        // An upright frame has height to spare: the largest words with which everything is still seen at once.
        foreach (double size in new[] { 30, 28, 26, 24, 22.5, 21 }) { _size = size; if (LayUp()) return; }
    }

    /// <summary>One commit a row, the newest on top; says whether everything has its room.</summary>
    private bool LayUp()
    {
        (_dot, _flagHigh, _laneGap) = (_inside ? _size * 2.2 : _size * 1.35, _size * 1.75, _inside ? _size * 2.9 : _size * 2.2);
        _titleHigh = _remote ? _size * 2.1 : 0;
        const double gap = 20;
        double FlagsOf(Copy c) => _states.Max(s => FlagsAt(c, s).GroupBy(f => f.Commit).Select(g => g.Sum(f => f.Width + 8)).DefaultIfEmpty(0).Max());
        double SaidOf(Copy c) => c.Commits.Select(m => FigureKit.WidthOf(MessageOf(m), _size)).DefaultIfEmpty(100).Max() + 10;
        _idWide = _inside ? 0 : _along.Keys.Select(k => k.Length).DefaultIfEmpty(7).Max() * _size * FigureKit.CodeLetter + _size * 0.8;
        var down = Over ? new[] { _theirs, _mine } : new[] { _mine };
        double lanes = down.Max(c => c.Lanes) * _laneGap, beside = _remote && !Over ? _theirs.Lanes * _laneGap + _idWide + FlagsOf(_theirs) + 56 + gap : 0;
        _width = _in.Tall ? 900 : Math.Clamp(24 + lanes + 14 + _idWide + SaidOf(_mine) + 20 + FlagsOf(_mine) + 24 + beside, 1200, 1600);
        double mine = _width - beside;
        bool roomy = true;
        foreach (var c in down)
        {
            double said = SaidOf(c), flags = FlagsOf(c);
            c.WordsLeft = 24 + lanes + 14;
            c.MessageLeft = c.WordsLeft + _idWide;
            // The labels stand after the words when there is room for both, else under them.
            double rest = mine - c.MessageLeft - 24;
            c.SameLine = said + 20 + flags <= rest || !_in.Tall && rest - flags - 20 > _size * 14;
            c.MessageWide = c.SameLine ? Math.Min(said, rest - flags - 20) : rest;
            c.FlagsLeft = c.SameLine ? c.MessageLeft + c.MessageWide + 20 : flags <= rest ? c.MessageLeft : c.WordsLeft;
            c.Step = c.SameLine ? Math.Max(_dot, _flagHigh) + _size * 0.8 : _flagHigh + _size * 2.3;
            // A very long message may be cut: it does not make everything else small.
            roomy &= flags <= mine - c.WordsLeft - 24 && Math.Min(said, _size * 0.52 * 34) <= rest;
        }

        // How many rows there is room for; two copies one over the other share it.
        double tallest = _in.Tall ? Tallest : 780, places = _places ? PlacesHigh(_width) + gap : 0;
        double room = tallest - Top - places - down.Length * (_titleHigh + 16) - (down.Length - 1) * gap, need = down.Sum(c => c.Places * c.Step);
        bool all = need <= room + 1;
        // Few commits stand further apart, as long as the sheet gets no higher than the frame is.
        double free = room - (_in.Tall ? 0 : tallest - Math.Min(tallest, _width * 820 / 1700));
        if (all && !_places) foreach (var c in down) c.Step *= Math.Clamp(free / need, 1, 1.4);
        double y = Top;
        foreach (var c in down)
        {
            c.Seen = all ? c.Places : Math.Clamp((int)(room * c.Places / need + 0.01), 1, c.Places);
            (c.Left, c.Width, c.Top, c.Height) = (0, mine, y, _graph ? _titleHigh + c.Seen * c.Step + 16 : 0);
            y += c.Height + (_graph ? gap : 0);
        }
        if (beside > 0)
        {
            // Beside yours, row for row: only the ids, since the words stand in yours.
            (_theirs.Left, _theirs.Width, _theirs.Top, _theirs.Height, _theirs.Seen, _theirs.Step, _theirs.SameLine) = (mine + gap, beside - gap, Top, _mine.Height, _mine.Seen, _mine.Step, _mine.SameLine);
            _theirs.WordsLeft = _theirs.Left + 24 + _theirs.Lanes * _laneGap + 14;
            _theirs.FlagsLeft = _theirs.WordsLeft + (_theirs.SameLine ? _idWide : 0);
        }
        foreach (var c in new[] { _mine, _theirs }) c.Across = Enumerable.Range(0, c.Lanes).Select(k => c.Left + 24 + (k + 0.5) * _laneGap).ToArray();
        _placesTop = y;
        _height = _places ? y + places - gap : y - gap;
        return roomy && all && _height <= tallest + 1;
    }

    /// <summary>A commit's middle on its copy's track.</summary>
    private (double X, double Y) PlaceOf(Copy c, string id)
    {
        double across = c.Across[c.Lane[id]];
        // One commit in a row: with labels under its words, the commit stands beside the words.
        if (_up) return (across, c.Top + c.Height - 8 - (c.Place[id] + 0.5) * c.Step - (c.SameLine ? 0 : (_flagHigh + 4) / 2));
        return (_firstLeft + (c.Place[id] + 0.5) * c.Step, across);
    }

    /// <summary>How far a copy's track has moved at a state, so that the last commits (and where you are) are seen.</summary>
    private double ShiftAt(Copy c, HistoryState s)
    {
        if (c.Places <= c.Seen) return 0;
        // Copies whose commits stand at the same places move together.
        var here = (Over ? c.Place : _along).Where(a => Over ? c.Has(s).Contains(a.Key) : s.Here.Contains(a.Key) || _remote && s.Away.Contains(a.Key)).Select(a => a.Value).ToList();
        if (here.Count == 0) return 0;
        int last = here.Max(), from = Math.Max(0, last + 1 - c.Seen);
        if (!(Over && c.Away) && s.Head is { } head && (Over ? c.Place : _along).TryGetValue(head, out int at)) from = Math.Min(from, Math.Max(0, at - 1));
        return from * c.Step;
    }

    /// <summary>
    /// Whether a commit stands outside of what is seen at a state. The window has half a place to spare at its right (for the
    /// labels of the last commit), so when it is moved back it would cut the next commit in two.
    /// </summary>
    private bool Outside(Copy c, HistoryState s, string id)
    {
        if (_up || c.Places <= c.Seen) return false;
        int from = (int)Math.Round(ShiftAt(c, s) / c.Step);
        return c.Place[id] < from || c.Place[id] >= from + c.Seen;
    }
}
