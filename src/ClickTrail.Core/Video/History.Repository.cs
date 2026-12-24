using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace ClickTrail.Core.Video;

/// <summary>A file of a real repository as one of its commits keeps it.</summary>
internal sealed record RealVersion(string Commit, string Message, string By, string Date, IReadOnlyList<string> Lines);

/// <summary>
/// The history of a real repository, read by the version control program that is installed. It is only read: nothing is
/// changed, no network is used, and nothing the repository's own settings name (a pager, a filter, a hook) is started.
/// </summary>
internal sealed class RealRepository
{
    /// <summary>The most commits that are read, and the longest the program may take.</summary>
    public const int MostCommits = 40;
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(15);
    /// <summary>What was read is kept this long after it was last asked for, so that every frame of a video shows the same.</summary>
    private static readonly TimeSpan Kept = TimeSpan.FromMinutes(2);

    /// <summary>The oldest first, each with the line it is drawn on ("main", "menu", "line 3f2a9c1").</summary>
    public IReadOnlyList<HistoryCommit> Commits { get; private set; } = Array.Empty<HistoryCommit>();
    public Dictionary<string, string> Branches { get; } = new();
    public Dictionary<string, string> Tags { get; } = new();
    public Dictionary<string, string> Seen { get; } = new();
    public string? Remote { get; private set; }
    public string? Branch { get; private set; }
    public string? Head { get; private set; }
    /// <summary>Why it cannot be read; null when all is well.</summary>
    public string? Fault { get; private init; }

    private sealed class Memory<T> { public required T Value; public DateTime Asked; }
    private static readonly ConcurrentDictionary<string, Memory<RealRepository>> Histories = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, Memory<(IReadOnlyList<RealVersion>, string?)>> Files = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Forgets what was read, so that it is read again.</summary>
    internal static void Forget() { Histories.Clear(); Files.Clear(); }

    private static T Remembered<T>(ConcurrentDictionary<string, Memory<T>> kept, string key, Func<T> read)
    {
        var now = DateTime.UtcNow;
        if (kept.TryGetValue(key, out var known) && now - known.Asked < Kept) { known.Asked = now; return known.Value; }
        lock (kept)
        {
            if (kept.TryGetValue(key, out known) && now - known.Asked < Kept) { known.Asked = now; return known.Value; }
            if (kept.Count > 60) kept.Clear();
            var made = new Memory<T> { Value = read(), Asked = DateTime.UtcNow };
            kept[key] = made;
            return made.Value;
        }
    }

    /// <summary>The last commits of a repository, with its branches and tags.</summary>
    public static RealRepository Read(string folder, int most)
    {
        most = Math.Clamp(most, 1, MostCommits);
        return Remembered(Histories, $"{folder}|{most}", () => ReadNow(folder, most));
    }

    /// <summary>A file at each of the last commits that changed it, the oldest first.</summary>
    public static (IReadOnlyList<RealVersion> Versions, string? Fault) ReadFile(string folder, string path, int most)
    {
        most = Math.Clamp(most, 1, 12);
        return Remembered(Files, $"{folder}|{path}|{most}", () => ReadFileNow(folder, path, most));
    }

    // ------------------------------------------------------------------ the program

    /// <summary>Where the program is: looked for in PATH only, never in the folder that is read or the one ClickTrail runs in.</summary>
    internal static string? Program()
    {
        string name = OperatingSystem.IsWindows() ? "git.exe" : "git";
        foreach (var place in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string folder = place.Trim('"');
            try { if (Path.IsPathFullyQualified(folder) && File.Exists(Path.Combine(folder, name))) return Path.Combine(folder, name); }
            catch (ArgumentException) { }
        }
        return null;
    }

    private static (string Text, string Error, int Code) Ask(string program, string folder, params string[] words)
    {
        var start = new ProcessStartInfo(program)
        {
            WorkingDirectory = folder, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
            StandardOutputEncoding = new UTF8Encoding(false), StandardErrorEncoding = new UTF8Encoding(false),
        };
        // A repository can name programs in its settings; none of them is started for what is asked here.
        foreach (var w in new[] { "--no-pager", "--no-optional-locks", "-c", "core.fsmonitor=false", "-c", "log.showSignature=false", "-c", "core.quotepath=false", "-c", "color.ui=false" }.Concat(words)) start.ArgumentList.Add(w);
        start.Environment["GIT_TERMINAL_PROMPT"] = "0";
        start.Environment["GIT_NO_LAZY_FETCH"] = "1";
        start.Environment["GIT_OPTIONAL_LOCKS"] = "0";
        start.Environment["LC_ALL"] = "C";
        foreach (var name in new[] { "GIT_DIR", "GIT_WORK_TREE", "GIT_INDEX_FILE", "GIT_EXTERNAL_DIFF", "GIT_CONFIG_PARAMETERS" }) start.Environment.Remove(name);
        using var p = Process.Start(start) ?? throw new InvalidOperationException("it did not start");
        p.StandardInput.Close();
        var text = p.StandardOutput.ReadToEndAsync();
        var error = p.StandardError.ReadToEndAsync();
        if (!p.WaitForExit(Patience)) { p.Kill(entireProcessTree: true); throw new TimeoutException($"it took more than {Patience.TotalSeconds.ToString("0", CultureInfo.InvariantCulture)} seconds"); }
        return (text.GetAwaiter().GetResult(), error.GetAwaiter().GetResult(), p.ExitCode);
    }

    private static string Why(string folder, string error) =>
        error.Contains("not a git repository", StringComparison.OrdinalIgnoreCase) ? $"{folder} is not a repository: name the folder that git init or git clone made"
        : error.Contains("dubious ownership", StringComparison.OrdinalIgnoreCase) ? $"{folder} belongs to another user of this computer, so it is not read: copy it, or mark it as safe (git config --global --add safe.directory)"
        : error.Contains("does not have any commits", StringComparison.OrdinalIgnoreCase) || error.Contains("bad revision 'HEAD'", StringComparison.OrdinalIgnoreCase) || error.Contains("ambiguous argument 'HEAD'", StringComparison.OrdinalIgnoreCase) || error.Contains("unknown revision", StringComparison.OrdinalIgnoreCase) ? $"{folder} has no commits yet"
        : $"{folder} could not be read ({error.Trim().Split('\n')[0].Trim()})";

    private const char Unit = '\u001f', Record = '\u001e';

    private static RealRepository ReadNow(string folder, int most)
    {
        if (!Directory.Exists(folder)) return new RealRepository { Fault = $"the repository's folder was not found: {folder}" };
        if (Program() is not { } program) return new RealRepository { Fault = "a real repository is read by the version control program, and none is installed here (\"git\" was not found)" };
        try
        {
            // Every branch, tag and remote branch, and where you are; what has been stashed is left out.
            var (text, error, code) = Ask(program, folder, "log", "--branches", "--tags", "--remotes", "HEAD", "--topo-order", "-n", most.ToString(CultureInfo.InvariantCulture), "--no-color", "--decorate=full",
                "--decorate-refs=HEAD", "--decorate-refs=refs/heads/*", "--decorate-refs=refs/tags/*", "--decorate-refs=refs/remotes/*", "--no-patch", "--no-notes",
                "--format=%h" + "%x1f%p%x1f%D%x1f%an%x1f%as%x1f%s%x1e");
            if (code != 0) return new RealRepository { Fault = Why(folder, error) };
            var rows = text.Split(Record, StringSplitOptions.RemoveEmptyEntries).Select(r => r.Trim('\r', '\n').Split(Unit)).Where(r => r.Length >= 6).Reverse().ToList();
            var ids = rows.Select(r => r[0]).ToHashSet();
            var none = new Dictionary<string, string>();
            var commits = rows.Select(r =>
            {
                var after = r[1].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                return new HistoryCommit(r[0], r[5].Length == 0 ? "(no message)" : r[5], after.Where(ids.Contains).ToList(), none) { By = r[3], Date = r[4], Cut = after.Any(a => !ids.Contains(a)) };
            }).ToList();
            var made = new RealRepository { Commits = commits };
            foreach (var r in rows)
                foreach (var part in r[2].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    string name = part;
                    if (name.StartsWith("HEAD", StringComparison.Ordinal))
                    {
                        made.Head = r[0];
                        int to = name.IndexOf("-> ", StringComparison.Ordinal);
                        if (to < 0) continue;
                        name = name[(to + 3)..];
                        if (name.StartsWith("refs/heads/", StringComparison.Ordinal)) made.Branch = name["refs/heads/".Length..];
                    }
                    if (name.StartsWith("tag: ", StringComparison.Ordinal)) name = name[5..];
                    if (name.StartsWith("refs/heads/", StringComparison.Ordinal)) made.Branches[name["refs/heads/".Length..]] = r[0];
                    else if (name.StartsWith("refs/tags/", StringComparison.Ordinal)) made.Tags[name["refs/tags/".Length..]] = r[0];
                    else if (name.StartsWith("refs/remotes/", StringComparison.Ordinal) && !name.EndsWith("/HEAD", StringComparison.Ordinal))
                    {
                        string whole = name["refs/remotes/".Length..];
                        int cut = whole.IndexOf('/');
                        // One remote copy is shown: "origin", or the first there is.
                        if (cut < 0) continue;
                        if (made.Remote is null || whole[..cut] == "origin" && made.Remote != "origin") { made.Remote = whole[..cut]; made.Seen.Clear(); }
                        if (whole[..cut] == made.Remote) made.Seen[whole[(cut + 1)..]] = r[0];
                    }
                }
            made.NameLines();
            return made;
        }
        catch (Exception e) when (e is InvalidOperationException or TimeoutException or System.ComponentModel.Win32Exception or IOException)
        {
            return new RealRepository { Fault = $"{folder} could not be read ({e.Message})" };
        }
    }

    /// <summary>
    /// Which line each commit is on: a repository keeps no such thing, so each branch takes the commits on its first-parent
    /// way back that no branch before it has (the main one first), and what a merge brought in is a line of its own.
    /// </summary>
    private void NameLines()
    {
        var byId = Commits.ToDictionary(c => c.Id);
        var line = new Dictionary<string, string>();
        void Follow(string? at, string name)
        {
            for (; at is not null && byId.TryGetValue(at, out var c) && line.TryAdd(at, name); at = c.After.FirstOrDefault()) { }
        }
        var main = new[] { "main", "master", "trunk", "develop" }.FirstOrDefault(n => Branches.ContainsKey(n) || Seen.ContainsKey(n));
        if (main is not null) Follow(Branches.GetValueOrDefault(main) ?? Seen[main], main);
        if (main is not null && Seen.TryGetValue(main, out var away)) Follow(away, main);
        if (Branch is { } on && Branches.TryGetValue(on, out var tip)) Follow(tip, on);
        foreach (var (name, at) in Branches.OrderByDescending(b => IndexOf(b.Value))) Follow(at, name);
        foreach (var (name, at) in Seen.OrderByDescending(b => IndexOf(b.Value))) Follow(at, name);
        if (Head is not null) Follow(Head, "HEAD");
        // Newest first: what each merge brought in, called by the branch its message names.
        for (int k = Commits.Count - 1; k >= 0; k--)
        {
            var c = Commits[k];
            Follow(c.Id, "line " + c.Id);
            foreach (var other in c.After.Skip(1)) Follow(other, "line " + other);
        }
        Commits = Commits.Select(c => c with { Branch = line[c.Id] }).ToList();
        int IndexOf(string id) { for (int k = 0; k < Commits.Count; k++) if (Commits[k].Id == id) return k; return -1; }
    }

    // ------------------------------------------------------------------ a file

    private static (IReadOnlyList<RealVersion>, string?) ReadFileNow(string folder, string path, int most)
    {
        IReadOnlyList<RealVersion> none = Array.Empty<RealVersion>();
        if (!Directory.Exists(folder)) return (none, $"the repository's folder was not found: {folder}");
        if (Program() is not { } program) return (none, "a real repository is read by the version control program, and none is installed here (\"git\" was not found)");
        path = path.Replace('\\', '/').TrimStart('/');
        try
        {
            // The file is followed through its earlier names.
            var (text, error, code) = Ask(program, folder, "log", "HEAD", "--follow", "-n", most.ToString(CultureInfo.InvariantCulture), "--no-color", "--no-ext-diff", "--no-textconv", "--no-notes", "--name-only", "--diff-filter=AMRC",
                "--format=%x1e%h%x1f%an%x1f%as%x1f%s%x1f", "--", path);
            if (code != 0) return (none, Why(folder, error));
            var made = new List<RealVersion>();
            foreach (var row in text.Split(Record, StringSplitOptions.RemoveEmptyEntries))
            {
                var r = row.Split(Unit);
                if (r.Length < 5) continue;
                string name = r[4].Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? path;
                var (body, wrong, bad) = Ask(program, folder, "cat-file", "blob", $"{r[0]}:{name}");
                if (bad != 0) return (none, $"{name} could not be read at {r[0]} ({wrong.Trim().Split('\n')[0]})");
                if (body.Contains('\0')) return (none, $"{name} is not a text file, so its lines cannot be shown");
                var lines = body.Replace("\r\n", "\n").TrimEnd('\n').Split('\n').Select(l => l.Replace("\t", "    ")).ToList();
                if (lines.Count > 4000) return (none, $"{name} has {lines.Count} lines at {r[0]}: a file of at most 4000 can be shown");
                made.Insert(0, new RealVersion(r[0], r[3], r[1], r[2], lines));
            }
            return made.Count == 0 ? (none, $"no commit of {folder} has a file {path}") : (made, null);
        }
        catch (Exception e) when (e is InvalidOperationException or TimeoutException or System.ComponentModel.Win32Exception or IOException)
        {
            return (none, $"{folder} could not be read ({e.Message})");
        }
    }
}
