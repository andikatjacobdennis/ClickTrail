using System.Globalization;

namespace ClickTrail.Core.Video;

/// <summary>A line of a file. It keeps its id while others come and go round it.</summary>
/// <param name="Folds">How many lines under it are folded away behind its "…".</param>
/// <param name="Hidden">Folded away itself.</param>
public sealed record EditorRow(int Id, string Text, int Folds = 0, bool Hidden = false);

/// <summary>A variable as the watch panel has it; <paramref name="Was"/> is what it was before this step changed it.</summary>
public sealed record EditorValue(string Name, string Value, string? Was = null);

/// <summary>A method that is running: its name, the line it is on (a row's id) and its variables.</summary>
public sealed record EditorFrame(string Method, int File, int? Row, IReadOnlyList<EditorValue> Values);

/// <summary>A wavy line under letters of a line, and what is wrong with them.</summary>
public sealed record EditorMistake(int Row, int Letter, int Length, string Message);

/// <summary>A comment of a review, by its number, and its answer once there is one.</summary>
public sealed record EditorRemark(int Number, int Row, string? By, string Text, EditorAnswer? Answer = null);

/// <summary>The editor after a step: every file as it stands, where the arrow is, what is on the call stack, what was printed.</summary>
public sealed record EditorState
{
    /// <summary>The file in front.</summary>
    public int Front { get; init; }
    public IReadOnlyList<IReadOnlyList<EditorRow>> Files { get; init; } = Array.Empty<IReadOnlyList<EditorRow>>();
    /// <summary>The rows that are lit, and the one the debugger's arrow stands on.</summary>
    public IReadOnlyList<int> Lit { get; init; } = Array.Empty<int>();
    public int? Arrow { get; init; }
    public IReadOnlyList<int> Stops { get; init; } = Array.Empty<int>();
    /// <summary>What runs, the one that was called last at the end.</summary>
    public IReadOnlyList<EditorFrame> Stack { get; init; } = Array.Empty<EditorFrame>();
    /// <summary>What stands behind the rows that have run ("total = 5").</summary>
    public IReadOnlyDictionary<int, string> Ran { get; init; } = new Dictionary<int, string>();
    public IReadOnlyList<string> Output { get; init; } = Array.Empty<string>();
    public EditorMistake? Mistake { get; init; }
    public IReadOnlyList<EditorRemark> Remarks { get; init; } = Array.Empty<EditorRemark>();
    /// <summary>How often the tests have run.</summary>
    public int Runs { get; init; }
    /// <summary>The error no handler took: the program has stopped.</summary>
    public string? Stopped { get; init; }
    /// <summary>Whose uses of other classes are shown: a class's name, "true" for all, or null.</summary>
    public string? Uses { get; init; }
    /// <summary>Which reading of the code belongs to it (<see cref="EditorWalk.Readers"/>).</summary>
    public int Version { get; init; }

    /// <summary>A row's file and number (from 1); null when it is gone.</summary>
    public (int File, int Number)? Place(int row)
    {
        for (int f = 0; f < Files.Count; f++)
            for (int i = 0; i < Files[f].Count; i++)
                if (Files[f][i].Id == row) return (f, i + 1);
        return null;
    }

    public EditorRow? Row(int id) => Place(id) is var (f, n) ? Files[f][n - 1] : null;
    /// <summary>The number of the line the arrow stands on.</summary>
    public int? ArrowLine => Arrow is { } a ? Place(a)?.Number : null;
    /// <summary>The variables of the method that runs.</summary>
    public IReadOnlyList<EditorValue> Watch => Stack.Count > 0 ? Stack[^1].Values : Array.Empty<EditorValue>();
}

public enum EditKind { Insert, Change, Remove }

/// <summary>A line that is typed, changed or taken out. The letters at its start and its end that stay are not typed again.</summary>
public sealed record EditorEdit(EditKind Kind, int Row, string Before, string After)
{
    public int Keep { get; init; }
    public int KeepEnd { get; init; }
}

/// <summary>An item taken from a list of suggestions: it takes the place of the letters typed so far.</summary>
public sealed record EditorPick(int Row, int From, string Typed, IReadOnlyList<string> Items, int Pick, string Then);

/// <summary>What one step does, worked out.</summary>
public sealed class EditorMove
{
    public EditorStep Step { get; init; } = new();
    public List<EditorEdit> Edits { get; } = new();
    public EditorPick? Pick { get; set; }
    /// <summary>A call: the row it is made on, the row it goes to, and the method's name.</summary>
    public (int From, int To, string Method)? Called { get; set; }
    /// <summary>A return: the row it leaves, the row of the call, and the value that comes back.</summary>
    public (int From, int To, string? Value)? Returned { get; set; }
    /// <summary>An error: the row it is raised on, what it says, the calls it went through without a handler (the last called first), and the handler's row.</summary>
    public (int From, string Error, IReadOnlyList<EditorFrame> Passed, int? Caught)? Thrown { get; set; }
    /// <summary>The number of a comment made, or answered.</summary>
    public int? Remark { get; set; }
    public int? Answered { get; set; }
}

/// <summary>A lesson worked out step by step. The first state is before the first step.</summary>
public sealed record EditorWalk(IReadOnlyList<EditorFile> Files, IReadOnlyList<EditorStep> Steps, IReadOnlyList<EditorState> States, IReadOnlyList<EditorMove> Moves,
    IReadOnlyList<CodeReader> Readers, IReadOnlyList<string> Problems)
{
    public CodeReader ReaderOf(EditorState s) => Readers[s.Version];
}

/// <summary>What an editor scene holds, worked out from what is written.</summary>
public static class Editors
{
    public static readonly IReadOnlyList<string> PanelNames = new[] { "watch", "output", "stack", "tests", "map", "blame", "coverage", "classes", "resources" };
    public const int MostFiles = 6, MostLines = 400, MostTests = 9, MostPrinted = 40;

    /// <summary>The files as they are at the start.</summary>
    public static IReadOnlyList<EditorFile> Files(Editor e)
    {
        var given = e.Files.Count > 0 ? e.Files : e.Code is { Count: > 0 } code ? new List<EditorFile> { new() { Name = e.Name ?? "", Code = code, Language = e.Language } } : new List<EditorFile>();
        return given.Select((f, i) => new EditorFile
        {
            Name = f.Name.Trim(), Code = Tidy(f.Code), Language = CodeReader.LanguageOf(f.Name, f.Language ?? e.Language),
            Folded = f.Folded ?? (i == 0 ? e.Folded : null), Covered = f.Covered ?? (i == 0 ? e.Covered : null), Authors = f.Authors.Count > 0 || i > 0 ? f.Authors : e.Authors,
        }).ToList();
    }

    /// <summary>Lines of code as they are shown: tabs as four spaces, nothing at their ends.</summary>
    internal static List<string> Tidy(IEnumerable<string> lines) => lines.SelectMany(l => l.Replace("\r", "").Split('\n')).Select(l => l.Replace("\t", "    ").TrimEnd()).ToList();

    public static IReadOnlyList<CodeResource> Resources(Editor e, CodeReader reader) => e.Resources.Count == 0 ? reader.Infrastructure
        : e.Resources.Select(r => { var l = CodeReader.Lines(r.Lines); return new CodeResource(r.Name, r.Kind ?? "", 0, l?[0] ?? 1, l?[^1] ?? 1, r.Needs); }).ToList();

    /// <summary>Whether something is shown beside the code: as "panels" has it, or as what is there asks for it.</summary>
    public static bool Shows(Editor e, string panel, bool used) => e.Panels is { } given ? given.Any(p => p.Trim().Equals(panel, StringComparison.OrdinalIgnoreCase)) : used;

    /// <summary>The steps; without any, a file's resources or classes are gone through one by one.</summary>
    internal static IReadOnlyList<EditorStep> Steps(Editor e, IReadOnlyList<EditorFile> files, CodeReader reader)
    {
        if (e.Steps.Count > 0) return e.Steps;
        EditorStep Of(int file, int from, int to) => new() { File = files.Count > 1 ? files[file].Name : null, Lines = from == to ? $"{from}" : $"{from}-{to}" };
        var resources = Resources(e, reader);
        if (resources.Count > 0 && Shows(e, "resources", true)) return resources.Select(r => Of(r.File, r.From, r.To)).ToList();
        if (Shows(e, "classes", e.Classes is not null) && reader.Classes.Count > 1) return reader.Classes.Select(c => Of(c.File, c.From, c.To)).ToList();
        return Array.Empty<EditorStep>();
    }

    public static EditorWalk Walk(Editor e) => new EditorRun(e).Walk();

    // ------------------------------------------------------------------ problems

    private static readonly string[] Results = { "pass", "fail", "skip" };

    internal static IEnumerable<string> Problems(Editor e)
    {
        const string who = "\"editor\": ";
        if (e.Files.Count > 0 && e.Code is { Count: > 0 }) { yield return who + "give \"files\" or \"code\", not both."; yield break; }
        var files = Files(e);
        if (files.Count == 0 || files.All(f => f.Code.All(string.IsNullOrWhiteSpace))) { yield return who + "it needs code: \"code\" (text, or a list of lines) with a \"name\", or \"files\" [{ name, code }]."; yield break; }
        if (files.Count > MostFiles) { yield return who + $"at most {MostFiles} files, so that their tabs can be read."; yield break; }
        for (int i = 0; i < files.Count; i++)
        {
            string which = files[i].Name.Length > 0 ? files[i].Name : files.Count == 1 ? "the code" : $"file {i + 1}";
            if (files.Count > 1 && files[i].Name.Length == 0) yield return who + $"file {i + 1} needs a \"name\" for its tab.";
            if (files.Take(i).Any(f => f.Name.Equals(files[i].Name, StringComparison.OrdinalIgnoreCase))) yield return who + $"two files are named \"{files[i].Name}\".";
            if (files[i].Code.Count > MostLines) { yield return who + $"{which} has {files[i].Code.Count} lines: give the part that is taught ({MostLines} at most)."; yield break; }
            int count = files[i].Code.Count;
            if (files[i].Folded is { } folded && (CodeReader.Lines(folded) is not { } away || away[^1] > count)) yield return who + $"\"folded\" \"{folded}\" are not lines of {which}: write \"3-9\" or \"1-4,7\" (it has {count}).";
            foreach (var a in files[i].Authors)
            {
                if (CodeReader.Lines(a.Lines) is not { } lines || lines[^1] > count) yield return who + $"an author's \"lines\" \"{a.Lines}\" are not lines of {which}: write \"3-9\" or \"1-4,7\" (it has {count}).";
                if (string.IsNullOrWhiteSpace(a.By)) yield return who + "each of \"authors\" says who it was (\"by\").";
            }
        }
        foreach (var p in e.Panels ?? new())
            if (!PanelNames.Contains(p.Trim().ToLowerInvariant())) yield return who + $"there is no panel \"{p}\": they are {string.Join(", ", PanelNames)}.";
        if (e.Tests.Count > MostTests) yield return who + $"at most {MostTests} tests, so that they can be read.";
        for (int i = 0; i < e.Tests.Count; i++)
        {
            if (string.IsNullOrWhiteSpace(e.Tests[i].Name)) yield return who + $"test {i + 1} needs a \"name\".";
            foreach (var r in e.Tests[i].Result) if (!Results.Contains(r.Trim().ToLowerInvariant())) yield return who + $"test {i + 1}'s \"result\" \"{r}\" is pass, fail or skip.";
            if (e.Tests[i].Seconds is < 0) yield return who + $"test {i + 1}'s \"seconds\" cannot be below 0.";
        }
        foreach (var r in e.Resources)
        {
            if (string.IsNullOrWhiteSpace(r.Name)) yield return who + "each of \"resources\" needs a \"name\".";
            if (CodeReader.Lines(r.Lines) is not { } lines || lines[^1] > files[0].Code.Count) yield return who + $"resource \"{r.Name}\" needs the \"lines\" that make it (\"3-9\").";
            foreach (var need in r.Needs) if (e.Resources.All(o => o.Name != need)) yield return who + $"resource \"{r.Name}\" needs \"{need}\", which is not one of the resources.";
            if (r.Icon is { } icon && !Icons.Has(icon)) yield return who + $"there is no icon \"{icon}\"{(Icons.Near(icon) is { } near ? $": did you mean \"{near}\"?" : ".")}";
        }
        if (e.Classes is { Count: > 0 } drawn)
            foreach (var problem in Diagrams.Parse(drawn).Problems) yield return who + "\"classes\": " + problem.Replace(" of \"text\"", "", StringComparison.Ordinal);
        var walk = Walk(e);
        foreach (var problem in walk.Problems) yield return who + problem;
        for (int i = 0; i < files.Count; i++)
        {
            // The lines the tests ran are those of the code as it is when they run for the last time.
            int now = walk.States.First(s => s.Runs == walk.States[^1].Runs).Files[i].Count;
            if (files[i].Covered is { } covered && (CodeReader.Lines(covered) is not { } lines || lines[^1] > now))
                yield return who + $"\"covered\" \"{covered}\" are not lines of {(files[i].Name.Length > 0 ? files[i].Name : "the code")}: write \"3-9\" or \"1-4,7\" (it has {now} when the tests run for the last time).";
        }
        if (e.TestFirst)
        {
            // Failing, passing, tidied up: what the runs say has to be that.
            bool Fails(int run) => e.Tests.Any(t => t.In(run) == "fail");
            int runs = walk.States[^1].Runs;
            if (runs < 2) yield return who + "\"testFirst\" needs the tests to run twice or three times (\"run\": true): failing, then passing, then after the tidy-up.";
            else if (!Fails(1)) yield return who + "test first starts with a test that fails: give it \"result\": [\"fail\", \"pass\"].";
            else if (Enumerable.Range(2, runs - 1).Any(Fails)) yield return who + "with \"testFirst\" every test passes from the second run on.";
        }
        if (e.Panels?.Any(p => p.Trim().Equals("classes", StringComparison.OrdinalIgnoreCase)) == true && e.Classes is null && walk.Readers.All(r => r.Classes.Count == 0))
            yield return who + "no class was found in the code: give \"classes\" as lines (\"Order --> Discount\").";
        if (e.Panels?.Any(p => p.Trim().Equals("resources", StringComparison.OrdinalIgnoreCase)) == true && walk.Readers.All(r => Resources(e, r).Count == 0))
            yield return who + "no resource was found in the file: give \"resources\" [{ name, kind, lines }].";
    }

    // ------------------------------------------------------------------ said in words

    private static string List(IReadOnlyList<string> items) => items.Count <= 1 ? items.FirstOrDefault() ?? "" : string.Join(", ", items.Take(items.Count - 1)) + " and " + items[^1];

    internal static string Describe(Editor e)
    {
        var walk = Walk(e);
        var last = walk.States[^1];
        var said = new List<string>();
        var names = walk.Files.Select(f => f.Name).Where(n => n.Length > 0).ToList();
        said.Add(names.Count > 0 ? $"A code editor shows {List(names)}." : "A code editor shows a few lines of code.");
        var ran = walk.States.Where(s => s.Arrow is not null).Select(s => s.ArrowLine).Where(n => n is not null).Distinct().Select(n => n!.Value.ToString(CultureInfo.InvariantCulture)).ToList();
        if (ran.Count > 1) said.Add($"A debugger runs lines {List(ran)}.");
        foreach (var call in walk.Moves.Where(m => m.Called is not null).Select(m => m.Called!.Value.Method).Distinct().Take(3)) said.Add($"{call} is called.");
        if (walk.Moves.FirstOrDefault(m => m.Thrown is not null)?.Thrown is { } thrown)
            said.Add(thrown.Caught is null ? $"An error, {thrown.Error}, is caught by nothing and stops the program." : $"An error, {thrown.Error}, goes up {thrown.Passed.Count} {(thrown.Passed.Count == 1 ? "call" : "calls")} until a handler takes it.");
        if (last.Watch.Count > 0) said.Add($"At the end {List(last.Watch.Take(4).Select(v => $"{v.Name} is {v.Value}").ToList())}.");
        if (last.Output.Count > 0) said.Add($"It prints: {string.Join("; ", last.Output.Take(4))}.");
        if (last.Runs > 0) said.Add($"Of the tests, {e.Tests.Count(t => t.In(last.Runs) == "pass")} pass and {e.Tests.Count(t => t.In(last.Runs) == "fail")} fail.");
        int changes = walk.Moves.Sum(m => m.Edits.Count + (m.Pick is null ? 0 : 1));
        if (changes > 0) said.Add(changes == 1 ? "One line is changed." : $"{changes} lines are changed.");
        return string.Join(" ", said);
    }
}

/// <summary>Goes through the steps of an editor scene and keeps what each leaves.</summary>
internal sealed class EditorRun
{
    private readonly Editor _e;
    private readonly IReadOnlyList<EditorFile> _given;
    private readonly IReadOnlyList<EditorStep> _steps;
    private readonly List<List<EditorRow>> _files = new();
    private readonly List<(int Head, HashSet<int> Rows)> _folds = new();
    private readonly List<CodeReader> _readers = new();
    private readonly List<string> _problems = new();
    private readonly List<int> _stops = new();
    private readonly List<EditorFrame> _stack = new();
    private readonly List<(int Depth, int Row, string Text)> _ran = new();
    private readonly List<string> _output = new();
    private readonly List<EditorRemark> _remarks = new();
    private readonly bool _runs, _calls;
    private List<int> _lit = new();
    private int _ids, _front, _tested;
    private int? _arrow, _current;
    private EditorMistake? _mistake;
    private string? _stopped, _uses, _left;

    public EditorRun(Editor e)
    {
        _e = e;
        _given = Editors.Files(e);
        foreach (var f in _given) _files.Add(f.Code.Select(l => new EditorRow(_ids++, l)).ToList());
        Read();
        _steps = Editors.Steps(e, _given, _readers[0]);
        _calls = _steps.Any(s => s.Call is not null || s.Return is not null || s.Throw is not null);
        _runs = e.Debug || _calls;
    }

    private void Read() => _readers.Add(new CodeReader(_files.Select((rows, i) => new CodeText(_given[i].Name, _given[i].Language, rows.Select(r => r.Text).ToList())).ToList()));
    private CodeReader Reader => _readers[^1];

    public EditorWalk Walk()
    {
        for (int f = 0; f < _files.Count; f++)
            if (CodeReader.Lines(_given[f].Folded) is { } folded)
                foreach (var (from, to) in Runs(folded)) if (to <= _files[f].Count && to > from) _folds.Add((_files[f][from - 1].Id, _files[f].Skip(from).Take(to - from).Select(r => r.Id).ToHashSet()));
        var states = new List<EditorState> { Now() };
        var moves = new List<EditorMove>();
        for (int k = 0; k < _steps.Count; k++)
        {
            var move = new EditorMove { Step = _steps[k] };
            if (_files.Count > 0) Take(_steps[k], $"step {k + 1}", move);
            moves.Add(move);
            states.Add(Now());
        }
        return new EditorWalk(_given, _steps, states, moves, _readers, _problems);
    }

    /// <summary>Numbers as stretches that follow on: 1, 2, 3, 7 is (1, 3) and (7, 7).</summary>
    internal static IEnumerable<(int From, int To)> Runs(IReadOnlyList<int> numbers)
    {
        for (int i = 0; i < numbers.Count;)
        {
            int j = i;
            while (j + 1 < numbers.Count && numbers[j + 1] == numbers[j] + 1) j++;
            yield return (numbers[i], numbers[j]);
            i = j + 1;
        }
    }

    private EditorState Now()
    {
        var hidden = _folds.SelectMany(f => f.Rows).ToHashSet();
        return new EditorState
        {
            Front = _front,
            Files = _files.Select(rows => (IReadOnlyList<EditorRow>)rows.Select(r => r with
            {
                Hidden = hidden.Contains(r.Id),
                Folds = hidden.Contains(r.Id) ? 0 : _folds.Where(f => f.Head == r.Id).Select(f => f.Rows.Count(id => rows.Any(x => x.Id == id))).DefaultIfEmpty(0).Max(),
            }).ToList()).ToList(),
            Lit = _lit.ToList(), Arrow = _arrow, Stops = _stops.ToList(), Stack = _stack.ToList(), Ran = _ran.GroupBy(r => r.Row).ToDictionary(g => g.Key, g => g.Last().Text),
            Output = _output.ToList(), Mistake = _mistake, Remarks = _remarks.ToList(), Runs = _tested, Stopped = _stopped, Uses = _uses, Version = _readers.Count - 1,
        };
    }

    private void Say(string problem) => _problems.Add(problem);
    private string NameOf(int file) => _given[file].Name.Length > 0 ? _given[file].Name : "the code";
    private EditorRow? At(int file, int number) => number >= 1 && number <= _files[file].Count ? _files[file][number - 1] : null;
    private (int File, int Number)? Place(int row)
    {
        for (int f = 0; f < _files.Count; f++) if (_files[f].FindIndex(r => r.Id == row) is var i and >= 0) return (f, i + 1);
        return null;
    }

    private string TextOf(int row) => Place(row) is var (f, n) ? _files[f][n - 1].Text : "";
    private void SetText(int row, string text) { if (Place(row) is var (f, n)) _files[f][n - 1] = _files[f][n - 1] with { Text = text }; }

    /// <summary>The row of a line of the file in front, or a problem.</summary>
    private int? Wanted(int number, string who, string what)
    {
        if (At(_front, number) is { } row) return row.Id;
        Say($"{who}: {what} {number} is not in {NameOf(_front)}, which has {_files[_front].Count} {(_files[_front].Count == 1 ? "line" : "lines")} then.");
        return null;
    }

    /// <summary>What is folded away is opened when the lesson goes there.</summary>
    private void Reach(int row) => _folds.RemoveAll(f => f.Rows.Contains(row));

    private string MethodName(int file, int number) => Reader.MethodAt(file, number)?.Full ?? (_given[file].Name.Length > 0 ? _given[file].Name : "main program");

    private void Take(EditorStep s, string who, EditorMove move)
    {
        for (int f = 0; f < _stack.Count; f++) _stack[f] = _stack[f] with { Values = _stack[f].Values.Select(v => v with { Was = null }).ToList() };
        _uses = null;
        bool did = s.Note is not null;
        if (s.File is { } name)
        {
            did = true;
            int f = _given.ToList().FindIndex(x => x.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase));
            if (f < 0) Say($"{who}: there is no file \"{name}\"; the files are {string.Join(", ", _given.Select(x => $"\"{x.Name}\""))}.");
            else if (f != _front) { _front = f; _lit = new(); _current = null; }
        }
        if (s.Fold is { } fold) { did = true; Fold(fold, who); }
        if (s.Open is { } open)
        {
            did = true;
            var rows = CodeReader.Lines(open)?.Select(n => At(_front, n)?.Id).Where(id => id is not null).Select(id => id!.Value).ToHashSet();
            var opened = _folds.Where(f => rows is not null && (rows.Contains(f.Head) || f.Rows.Overlaps(rows))).ToList();
            if (opened.Count == 0) Say($"{who}: nothing is folded at lines \"{open}\".");
            else
            {
                // The lesson has reached these lines: they are what it talks about, unless the step says something else.
                _folds.RemoveAll(opened.Contains);
                var seen = opened.SelectMany(f => f.Rows.Append(f.Head)).ToHashSet();
                _lit = _files[_front].Where(r => seen.Contains(r.Id)).Select(r => r.Id).ToList();
                if (_lit.Count > 0) _current = _lit[^1];
            }
        }
        if (s.Stop is { } stop)
        {
            did = true;
            if (Wanted(stop, who, "\"stop\"") is { } row)
            {
                if (Reader.Empty(_front, stop)) Say($"{who}: a breakpoint on line {stop} would never be reached: the line has no code.");
                if (!_stops.Remove(row)) _stops.Add(row);
            }
        }
        if (s.Line is not null && s.Lines is not null) Say($"{who}: give \"line\" or \"lines\", not both.");
        if (s.Line is { } line) { did = true; Go(line, who); }
        else if (s.Lines is { } lines)
        {
            did = true;
            if (lines.Trim().Equals("all", StringComparison.OrdinalIgnoreCase)) _lit = new();
            else if (CodeReader.Lines(lines) is not { } numbers) Say($"{who}: \"lines\" \"{lines}\" are written \"4-6\", \"2,5\" or \"all\".");
            else
            {
                var rows = numbers.Select(n => Wanted(n, who, "line")).TakeWhile(r => r is not null).Select(r => r!.Value).ToList();
                foreach (int r in rows) Reach(r);
                if (rows.Count > 0) (_lit, _current) = (rows, rows[^1]);
            }
        }
        if (s.Type is { } typing) { did = true; Type(typing, who, move); }
        if (s.Replace is { } replace) { did = true; Replace(replace, who, move); }
        if (s.Fix is { } fix) { did = true; Fix(fix, who, move); }
        if (s.Suggest is { } suggest) { did = true; Suggest(suggest, who, move); }
        if (s.Error is { } error) { did = true; Mistake(error, who); }
        if (new[] { s.Call is not null, s.Return is not null, s.Throw is not null }.Count(x => x) > 1) Say($"{who}: a step has one of \"call\", \"return\" and \"throw\".");
        else if (s.Call is { } call) { did = true; Call(call, who, move); }
        else if (s.Return is { } back) { did = true; Return(back, who, s.Values is { Count: > 0 }, move); }
        else if (s.Throw is { } thrown) { did = true; Throw(thrown, who, move); }
        if (s.Values is { Count: > 0 } values) { did = true; Values(values, who, move); }
        if (s.Print is { Count: > 0 } print)
        {
            did = true;
            _output.AddRange(print);
            if (_output.Count > Editors.MostPrinted) Say($"{who}: at most {Editors.MostPrinted} lines of output.");
            if (print.Count == 1 && move.Called is null && move.Returned is null && (_arrow ?? _current) is { } on && Place(on) is var (pf, pn)
                && EditorTruth.Printed(TextOf(on), n => _stack.Count > 0 ? Known(_stack[^1], n) : null, _given[pf].Language) is { } said && EditorTruth.PrintsElse(print[0], said))
                Say($"{who}: line {pn} prints \"{said}\", not \"{print[0]}\".");
        }
        if (s.Run)
        {
            did = true;
            if (_e.Tests.Count == 0) Say($"{who}: \"run\" runs the tests, and there are none: give \"tests\" [{{ name, result }}].");
            else _tested++;
        }
        if (s.Comment is { } comment)
        {
            did = true;
            if (string.IsNullOrWhiteSpace(comment.Text)) Say($"{who}: a comment needs its \"text\".");
            if ((comment.Line is { } n ? Wanted(n, who, "line") : _current) is { } row)
            {
                Reach(row);
                _remarks.Add(new EditorRemark(_remarks.Count + 1, row, comment.By, comment.Text));
                (_current, move.Remark) = (row, _remarks.Count);
            }
            else if (comment.Line is null) Say($"{who}: a comment needs the \"line\" it is about.");
        }
        if (s.Answer is { } answer)
        {
            did = true;
            int first = _remarks.FindIndex(r => r.Answer is null);
            if (first < 0) Say($"{who}: there is no comment left to answer.");
            else if (string.IsNullOrWhiteSpace(answer.Text)) Say($"{who}: an answer needs its \"text\".");
            else
            {
                _remarks[first] = _remarks[first] with { Answer = answer };
                move.Answered = first + 1;
                if (Place(_remarks[first].Row) is var (f, _)) { _front = f; _current = _remarks[first].Row; }
            }
        }
        if (s.Uses is { } uses)
        {
            did = true;
            bool all = uses.Trim().Equals("true", StringComparison.OrdinalIgnoreCase);
            var here = Reader.Classes.Where(c => c.File == _front).Select(c => c.Name).ToList();
            if (!all && !here.Contains(uses.Trim())) Say($"{who}: there is no class \"{uses}\" in {NameOf(_front)}{(here.Count > 0 ? $"; it has {string.Join(", ", here)}" : "")}.");
            else if (!Reader.Uses.Any(u => here.Contains(u.From) && (all || u.From == uses.Trim()))) Say($"{who}: {(all ? "no class here" : uses.Trim())} uses {(all ? "another" : "no other class")}.");
            else _uses = uses.Trim();
        }
        if (!did) Say($"{who} does nothing: give it a \"line\", \"values\", \"type\", \"call\" or another of the things a step can do.");
    }

    // ------------------------------------------------------------------ where it runs

    private void Go(int number, string who)
    {
        if (Wanted(number, who, "line") is not { } row) return;
        Reach(row);
        _current = row;
        if (!_runs) { _lit = new() { row }; return; }
        if (Reader.Empty(_front, number)) Say($"{who}: line {number} has no code, so nothing runs there.");
        string method = MethodName(_front, number);
        if (_stack.Count == 0) _stack.Add(new EditorFrame(method, _front, row, Array.Empty<EditorValue>()));
        else if (_stack[^1].File != _front || _stack[^1].Method != method)
        {
            if (_calls) Say($"{who}: line {number} is in {method}, but {_stack[^1].Method} is what runs: call it first (\"call\": \"{method}\"), or go back with \"return\": true.");
            _stack[^1] = new EditorFrame(method, _front, row, Array.Empty<EditorValue>());
        }
        else _stack[^1] = _stack[^1] with { Row = row };
        _arrow = row;
        _lit = new();
        _stopped = null;
    }

    private static string? Known(EditorFrame frame, string name) => frame.Values.FirstOrDefault(v => v.Name == name)?.Value;

    private static readonly string[] Loops = { "for", "foreach", "while", "do", "loop", "repeat", "until" };

    /// <summary>A line stands in a loop: what it did the times before may not have been shown.</summary>
    private bool InLoop(int file, int number)
    {
        int least = CodeReader.Depth(_files[file][number - 1].Text), first = Reader.MethodAt(file, number)?.From ?? 1;
        for (int n = number - 1; n >= first && least > 0; n--)
        {
            string text = _files[file][n - 1].Text;
            if (string.IsNullOrWhiteSpace(text) || CodeReader.Depth(text) >= least) continue;
            least = CodeReader.Depth(text);
            if (Loops.Contains(new string(text.TrimStart().TrimStart('}', ' ').TakeWhile(char.IsLetter).ToArray()))) return true;
        }
        return false;
    }

    /// <summary>What a step says the variables are has to be what its line does with them, where that can be worked out.</summary>
    private void Compare(Dictionary<string, string> values, string who, EditorMove move)
    {
        if (move.Called is var (from, to, method) && _stack.Count > 1 && Place(from) is var (cf, cn) && Place(to) is var (mf, mn) && Reader.MethodAt(mf, mn) is { } called)
        {
            var caller = _stack[^2];
            string declaration = called.Whole(_files[mf].Select(r => r.Text).ToList());
            foreach (var (name, value) in EditorTruth.Handed(TextOf(from), called.Name, declaration, n => Known(caller, n), _given[cf].Language))
                if (values.TryGetValue(name, out var shown) && EditorTruth.Contradicts(shown, value)) Say($"{who}: line {cn} gives {method} {name} = {value}, not \"{shown}\".");
            return;
        }
        if ((_arrow ?? _current) is not { } row || Place(row) is not var (f, number)) return;
        if (move.Returned is { } back)
        {
            if (back.Value is { } came && _left is { } left && EditorTruth.Takes(TextOf(row), left, _given[f].Language) is { } taker && values.TryGetValue(taker, out var got) && EditorTruth.Contradicts(got, came))
                Say($"{who}: {left} gives back {came}, and line {number} puts that in {taker}, not \"{got}\".");
            return;
        }
        var top = _stack[^1];
        bool loop = InLoop(f, number);
        // A byte that is full starts again at 0: what small types do is not worked out.
        if (EditorTruth.Small(values.Keys, _files[f].Select(r => r.Text))) return;
        if (EditorTruth.Assigned(TextOf(row), n => loop ? null : Known(top, n), n => values.GetValueOrDefault(n) ?? (loop ? null : Known(top, n)), _given[f].Language) is var (set, made) && values.TryGetValue(set, out var said) && EditorTruth.Contradicts(said, made))
            Say($"{who}: line {number} makes {set} {made}, not \"{said}\".");
    }

    private void Values(Dictionary<string, string> values, string who, EditorMove move)
    {
        if (_stopped is not null) return;
        if (_stack.Count == 0) _stack.Add(new EditorFrame(_current is { } c && Place(c) is var (cf, cn) ? MethodName(cf, cn) : NameOf(_front), _front, _current, Array.Empty<EditorValue>()));
        Compare(values, who, move);
        var top = _stack[^1];
        var kept = top.Values.ToList();
        foreach (var (name, value) in values)
        {
            // "order.Total" and "args[0]" are looked up by their first name.
            string first = new(name.Trim().SkipWhile(ch => !char.IsLetter(ch) && ch != '_').TakeWhile(ch => char.IsLetterOrDigit(ch) || ch == '_').ToArray());
            if (first.Length > 0 && !Reader.Knows(top.File, first)) Say($"{who}: \"{name}\" is not in {NameOf(top.File)}{(UnknownNames.Nearest(first, Reader.Names(top.File)) is { } near ? $": did you mean \"{near}\"?" : ".")}");
            int at = kept.FindIndex(v => v.Name == name);
            if (at < 0) kept.Add(new EditorValue(name, value));
            else kept[at] = new EditorValue(name, value, kept[at].Value == value ? null : kept[at].Value);
        }
        _stack[^1] = top with { Values = kept };
        if ((_arrow ?? _current) is { } row) _ran.Add((_stack.Count, row, string.Join(", ", values.Select(v => $"{v.Key} = {v.Value}"))));
    }

    /// <summary>A method by its name, with its class or without, or by a line of it.</summary>
    private (int File, int Number, string Name, CodeMethod? Method)? Target(string text, string who)
    {
        string t = text.Trim();
        int file = _front, colon = t.LastIndexOf(':');
        string number = t;
        if (colon > 0)
        {
            file = _given.ToList().FindIndex(x => x.Name.Equals(t[..colon].Trim(), StringComparison.OrdinalIgnoreCase));
            if (file < 0) { Say($"{who}: \"call\" \"{text}\": there is no file \"{t[..colon]}\"."); return null; }
            number = t[(colon + 1)..];
        }
        if (int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out int n))
        {
            if (At(file, n) is null) { Say($"{who}: \"call\" \"{text}\": {NameOf(file)} has {_files[file].Count} lines then."); return null; }
            var own = Reader.MethodAt(file, n);
            return (file, n, own?.Full ?? MethodName(file, n), own);
        }
        string name = t.TrimEnd('(', ')', ' ');
        var found = Reader.Methods.Where(m => m.Full == name || m.Name == name || m.Class == name && m.Name is "constructor" or "__init__").ToList();
        if (found.Count > 1 && found.Any(m => m.Full == name)) found = found.Where(m => m.Full == name).ToList();
        if (found.Count > 1 && found.All(m => m.Class is null || m.Class != name) && found.Select(m => m.Full).Distinct().Count() > 1)
        {
            Say($"{who}: \"call\" \"{text}\" can be {string.Join(" or ", found.Select(m => m.Full).Distinct())}: write the class too.");
            return null;
        }
        if (found.Count == 0) { Say($"{who}: \"call\" \"{text}\": no method of that name was found in the code; write \"Order.Total\", or its line (\"Order.cs:12\")."); return null; }
        return (found[0].File, found[0].Named.Line, found[0].Full, found[0]);
    }

    private void Call(string text, string who, EditorMove move)
    {
        if (_stack.Count == 0 || _arrow is not { } from) { Say($"{who}: a call is made from a line: give the step a \"line\" too."); return; }
        if (Target(text, who) is not var (file, number, name, method)) return;
        if (_stack.Count >= 8) { Say($"{who}: at most 8 calls stand on the stack."); return; }
        if (method is not null && Place(from) is var (f, n))
        {
            var words = Reader.NamesOn(f, n).Select(x => x.Name).ToHashSet(StringComparer.Ordinal);
            if (!words.Contains(method.Name) && !(method.Class is { } made && words.Contains(made))) Say($"{who}: line {n} does not call {method.Full}: its name is not on it.");
        }
        int to = At(file, number)!.Id;
        Reach(to);
        move.Called = (from, to, name);
        _stack.Add(new EditorFrame(name, file, to, Array.Empty<EditorValue>()));
        (_front, _arrow, _current) = (file, to, to);
    }

    private void Return(string value, string who, bool values, EditorMove move)
    {
        if (_stack.Count < 2 || _arrow is not { } from) { Say($"{who}: there is nothing to return from: no call was made."); return; }
        var ends = _stack[^1];
        string? given = value.Trim().Equals("true", StringComparison.OrdinalIgnoreCase) ? null : value;
        if (Place(from) is var (f, n) && EditorTruth.Returned(TextOf(from), x => Known(ends, x), _given[f].Language) is { } worked)
        {
            if (given is not null && EditorTruth.Contradicts(given, worked)) Say($"{who}: with the values shown, line {n} gives back {worked}, not \"{given}\".");
            given ??= worked;
        }
        _left = ends.Method[(ends.Method.LastIndexOf('.') + 1)..];
        _stack.RemoveAt(_stack.Count - 1);
        _ran.RemoveAll(r => r.Depth > _stack.Count);
        var back = _stack[^1];
        move.Returned = (from, back.Row ?? from, given);
        (_front, _arrow, _current) = (back.File, back.Row, back.Row);
        if (given is not null && !values && back.Row is { } row) _ran.Add((_stack.Count, row, "returned " + given));
    }

    private void Throw(string error, string who, EditorMove move)
    {
        if (_stack.Count == 0 || _arrow is not { } raised) { Say($"{who}: an error is raised on a line: give the step a \"line\" too."); return; }
        var line = Place(raised) is var (rf, rn) ? EditorTruth.Raised(TextOf(raised), _given[rf].Language) : null;
        if (error.Trim().Equals("true", StringComparison.OrdinalIgnoreCase)) error = line?.Error ?? "";
        if (string.IsNullOrWhiteSpace(error)) { Say($"{who}: \"throw\" says what the error is (\"StockException: none left\"); true is enough when its line has the words."); return; }
        string type = new(error.TakeWhile(c => char.IsLetterOrDigit(c) || c == '_').ToArray());
        if (line is var (own, _) && own != type && (error.Length == type.Length || error[type.Length] == ':')) Say($"{who}: line {Place(raised)!.Value.Number} raises {own}, not {type}.");
        var passed = new List<EditorFrame>();
        int? caught = null;
        while (_stack.Count > 0 && caught is null)
        {
            var frame = _stack[^1];
            if (frame.Row is { } row && Place(row) is var (f, n) && Reader.CatchFor(f, n, error) is { } handler)
            {
                caught = At(f, handler)!.Id;
                Reach(caught.Value);
                _stack[^1] = frame with { Row = caught };
                (_front, _arrow, _current) = (f, caught, caught);
                _ran.RemoveAll(r => r.Depth > _stack.Count);
            }
            else
            {
                passed.Add(frame);
                _stack.RemoveAt(_stack.Count - 1);
            }
        }
        if (caught is null)
        {
            _stopped = error;
            _arrow = null;
            if (passed.Count > 0) _front = passed[^1].File;
        }
        move.Thrown = (raised, error, passed, caught);
    }

    // ------------------------------------------------------------------ what changes in the code

    private void Fold(string text, string who)
    {
        if (CodeReader.Lines(text) is not { } numbers || numbers[^1] > _files[_front].Count) { Say($"{who}: \"fold\" \"{text}\" are lines of {NameOf(_front)}, written \"3-9\"."); return; }
        foreach (var (from, to) in Runs(numbers))
        {
            if (to == from) { Say($"{who}: \"fold\" needs two lines or more: the first stays, the others go behind its \"…\"."); continue; }
            var rows = _files[_front].Skip(from).Take(to - from).Select(r => r.Id).ToHashSet();
            _folds.Add((_files[_front][from - 1].Id, rows));
            _lit.RemoveAll(rows.Contains);
        }
    }

    private void Type(EditorTyping typing, string who, EditorMove move)
    {
        var lines = Editors.Tidy(typing.Text);
        if (lines.Count == 0 || lines.All(string.IsNullOrWhiteSpace)) { Say($"{who}: \"type\" needs its \"text\"."); return; }
        var rows = _files[_front];
        int index = typing.Line is { } n ? n - 1 : _current is { } c && Place(c) is var (f, at) && f == _front ? at : rows.Count;
        if (index < 0 || index > rows.Count) { Say($"{who}: \"type\" cannot start at line {index + 1}: {NameOf(_front)} has {rows.Count} lines then."); return; }
        if (index < rows.Count) Reach(rows[index].Id);
        if (typing.Slip is { } slip && !slip.Trim().Equals("true", StringComparison.OrdinalIgnoreCase) && !slip.Trim().Equals("false", StringComparison.OrdinalIgnoreCase) && EditorKeys.Slip(string.Join('\n', lines), slip) is null)
            Say($"{who}: \"slip\" \"{slip}\" is like no word of the text: write true, or a word of it as it is typed wrongly first.");
        _lit = new();
        foreach (var line in lines)
        {
            var row = new EditorRow(_ids++, line);
            rows.Insert(index++, row);
            move.Edits.Add(new EditorEdit(EditKind.Insert, row.Id, "", line));
            _current = row.Id;
        }
        if (rows.Count > Editors.MostLines) Say($"{who}: at most {Editors.MostLines} lines in a file.");
        Read();
    }

    private void Replace(EditorReplace replace, string who, EditorMove move)
    {
        if (CodeReader.Lines(replace.Lines) is not { } numbers || Runs(numbers).Count() != 1 || numbers[^1] > _files[_front].Count)
        {
            Say($"{who}: \"replace\" needs \"lines\" of {NameOf(_front)} that follow on (\"4-6\"); it has {_files[_front].Count} then.");
            return;
        }
        var rows = _files[_front];
        int from = numbers[0] - 1, count = numbers.Count;
        var old = rows.GetRange(from, count);
        foreach (var r in old) Reach(r.Id);
        var with = Editors.Tidy(replace.With);
        if (with.Count == 1 && with[0].Length == 0) with.Clear();
        var made = new List<EditorRow>();
        foreach (var (o, n) in Aligned(old.Select(r => r.Text).ToList(), with))
        {
            if (o is { } was && n is { } now)
            {
                if (old[was].Text != with[now]) move.Edits.Add(Changed(old[was].Id, old[was].Text, with[now]));
                made.Add(old[was] with { Text = with[now] });
            }
            else if (n is { } added)
            {
                var row = new EditorRow(_ids++, with[added]);
                made.Add(row);
                move.Edits.Add(new EditorEdit(EditKind.Insert, row.Id, "", row.Text));
            }
            else if (o is { } gone)
            {
                move.Edits.Add(new EditorEdit(EditKind.Remove, old[gone].Id, old[gone].Text, ""));
                Forget(old[gone].Id);
            }
        }
        if (move.Edits.Count == 0) Say($"{who}: \"replace\" changes nothing: lines {replace.Lines} are that already.");
        rows.RemoveRange(from, count);
        rows.InsertRange(from, made);
        _lit = new();
        if (move.Edits.LastOrDefault(x => x.Kind != EditKind.Remove) is { } last) _current = last.Row;
        else if (from > 0) _current = rows[from - 1].Id;
        if (_mistake is { } wrong && move.Edits.Any(x => x.Row == wrong.Row)) _mistake = null;
        foreach (var edit in move.Edits) _ran.RemoveAll(r => r.Row == edit.Row);
        Read();
    }

    /// <summary>A row that is gone takes with it what stood on it.</summary>
    private void Forget(int row)
    {
        _stops.Remove(row);
        _lit.Remove(row);
        _remarks.RemoveAll(r => r.Row == row && r.Answer is null);
        if (_arrow == row) _arrow = null;
        if (_current == row) _current = null;
    }

    /// <summary>A line that becomes another: what they share at the start and at the end stays.</summary>
    internal static EditorEdit Changed(int row, string before, string after)
    {
        int keep = 0, most = Math.Min(before.Length, after.Length);
        while (keep < most && before[keep] == after[keep]) keep++;
        // A word that begins alike is typed whole: "Total" to "Tax" does not keep its T.
        while (keep > 0 && keep < most && IsLetter(before[keep - 1]) && (IsLetter(before[keep]) || IsLetter(after[keep]))) keep--;
        int end = 0;
        while (end < most - keep && before[^(end + 1)] == after[^(end + 1)]) end++;
        while (end > 0 && end < before.Length && end < after.Length && IsLetter(before[^end]) && (IsLetter(before[^(end + 1)]) || IsLetter(after[^(end + 1)]))) end--;
        return new EditorEdit(EditKind.Change, row, before, after) { Keep = keep, KeepEnd = end };
    }

    private static bool IsLetter(char c) => char.IsLetterOrDigit(c) || c == '_';

    /// <summary>
    /// Old lines beside new ones: those that are the same stay (as many as can); between them the first of each side are taken
    /// as one line that changes, and what is left over goes or comes.
    /// </summary>
    internal static IReadOnlyList<(int? Old, int? New)> Aligned(IReadOnlyList<string> old, IReadOnlyList<string> now)
    {
        var best = new int[old.Count + 1, now.Count + 1];
        for (int i = old.Count - 1; i >= 0; i--)
            for (int j = now.Count - 1; j >= 0; j--)
                best[i, j] = old[i] == now[j] ? best[i + 1, j + 1] + 1 : Math.Max(best[i + 1, j], best[i, j + 1]);
        var made = new List<(int?, int?)>();
        int a = 0, b = 0;
        var gone = new List<int>();
        var come = new List<int>();
        void Settle()
        {
            int both = Math.Min(gone.Count, come.Count);
            for (int k = 0; k < both; k++) made.Add((gone[k], come[k]));
            for (int k = both; k < gone.Count; k++) made.Add((gone[k], null));
            for (int k = both; k < come.Count; k++) made.Add((null, come[k]));
            gone.Clear();
            come.Clear();
        }
        while (a < old.Count || b < now.Count)
        {
            if (a < old.Count && b < now.Count && old[a] == now[b]) { Settle(); made.Add((a++, b++)); }
            else if (b >= now.Count || a < old.Count && best[a + 1, b] >= best[a, b + 1]) gone.Add(a++);
            else come.Add(b++);
        }
        Settle();
        return made;
    }

    private void Mistake(EditorError error, string who)
    {
        if (string.IsNullOrWhiteSpace(error.Message)) Say($"{who}: an error needs its \"message\".");
        if ((error.Line is { } n ? Wanted(n, who, "line") : _current) is not { } row)
        {
            if (error.Line is null) Say($"{who}: an error needs its \"line\".");
            return;
        }
        Reach(row);
        string text = TextOf(row);
        int letter = text.Length - text.TrimStart().Length, length = text.Trim().Length;
        if (error.Text is { Length: > 0 } part)
        {
            letter = text.IndexOf(part, StringComparison.Ordinal);
            length = part.Length;
            if (letter < 0) { Say($"{who}: line {Place(row)!.Value.Number} has no \"{part}\" in it: it is \"{text.Trim()}\"."); return; }
        }
        _mistake = new EditorMistake(row, letter, Math.Max(1, length), error.Message.Trim());
        _current = row;
    }

    private void Fix(string fix, string who, EditorMove move)
    {
        bool only = fix.Trim().Equals("true", StringComparison.OrdinalIgnoreCase);
        if (_mistake is not { } wrong)
        {
            if (!only || move.Edits.Count == 0) Say($"{who}: there is no error to fix.");
            return;
        }
        if (!only)
        {
            string text = TextOf(wrong.Row), now = text[..Math.Min(text.Length, wrong.Letter)] + fix + text[Math.Min(text.Length, wrong.Letter + wrong.Length)..];
            move.Edits.Add(new EditorEdit(EditKind.Change, wrong.Row, text, now) { Keep = Math.Min(text.Length, wrong.Letter), KeepEnd = Math.Max(0, text.Length - wrong.Letter - wrong.Length) });
            SetText(wrong.Row, now);
            Read();
        }
        _mistake = null;
        _current = wrong.Row;
    }

    private void Suggest(EditorSuggest suggest, string who, EditorMove move)
    {
        if ((_current ?? _files[_front].LastOrDefault()?.Id) is not { } row) { Say($"{who}: \"suggest\" needs a line to type in."); return; }
        if (suggest.Items.Count is < 2 or > 8) { Say($"{who}: \"suggest\" has 2 to 8 \"items\"."); return; }
        int pick = suggest.Items.FindIndex(i => i == suggest.Pick);
        if (pick < 0 && int.TryParse(suggest.Pick, NumberStyles.None, CultureInfo.InvariantCulture, out int number) && number >= 1 && number <= suggest.Items.Count) pick = number - 1;
        if (pick < 0) { Say($"{who}: \"pick\" \"{suggest.Pick}\" is not one of the \"items\"."); return; }
        string text = TextOf(row);
        int from = text.Length;
        while (from > 0 && IsLetter(text[from - 1])) from--;
        // The letters typed so far are the start of the item; otherwise it goes in after them.
        if (!suggest.Items[pick].StartsWith(text[from..], StringComparison.OrdinalIgnoreCase)) from = text.Length;
        string then = suggest.Then ?? "";
        move.Pick = new EditorPick(row, from, text[from..], suggest.Items, pick, then);
        SetText(row, text[..from] + suggest.Items[pick] + then);
        _current = row;
        Read();
    }
}
