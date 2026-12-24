namespace ClickTrail.Core.Video;

/// <summary>A history scene's commands, run one after another: how it stands at the start, then each step's outcome.</summary>
internal sealed class HistoryStory
{
    private HistoryStory(HistoryRepo repo) => Repo = repo;

    public HistoryRepo Repo { get; }
    /// <summary>How everything stands when the scene starts.</summary>
    public HistoryState Opening { get; private set; } = new();
    /// <summary>What each step does; a step that only says something has none.</summary>
    public IReadOnlyList<HistoryMove?> Moves { get; private set; } = Array.Empty<HistoryMove?>();
    /// <summary>Why the start cannot be set up, or the repository not be read.</summary>
    public string? Fault { get; private set; }
    /// <summary>It names files, so the three places can be shown.</summary>
    public bool Files { get; private init; }
    /// <summary>The state after a step (from 0); the opening for −1.</summary>
    public HistoryState After(int step) => step < 0 ? Opening : Moves.Take(step + 1).LastOrDefault(m => m is not null)?.After ?? Opening;

    private static bool Is(string? command, params string[] names) =>
        command is not null && HistoryRepo.Split(command) is { Count: > 1 } w && w[0] == "git" && names.Contains(w[1]);

    /// <param name="most">How many commits of a real repository are read when the scene does not say.</param>
    public static HistoryStory Of(History h, int most = 12)
    {
        bool files = h.Files.Any(f => f.Name.Length > 0) || h.Steps.Any(s => s.Edit is { Count: > 0 } || s.Delete is { Count: > 0 });
        var repo = new HistoryRepo(files, h.Ids is { Length: > 0 } letters ? letters : null) { SettingUp = true };
        var story = new HistoryStory(repo) { Files = files };
        bool there = h.Repository is { Length: > 0 };
        // Without a start, and without an init or a clone among the steps, a repository is there already, with its files in a first commit.
        string? first = h.Steps.FirstOrDefault(s => s.Command is not null)?.Command;
        bool begins = Is(first, "init", "clone") || h.Start.Any(c => Is(c, "init", "clone"));
        var known = h.Files.Where(f => f.Name.Length > 0).GroupBy(f => f.Name).Select(g => g.First()).ToList();
        bool committed = !begins || h.Start.Any(c => Is(c, "commit")) || h.Remote.Count > 0;
        HistoryFileState StateOf(HistoryFile f) => f.State ?? (committed ? HistoryFileState.Committed : HistoryFileState.New);
        var old = known.Where(f => StateOf(f) != HistoryFileState.New).ToList();
        var names = old.Select(f => f.Name).ToList();
        if (h.Repository is { Length: > 0 } folder)
        {
            var real = RealRepository.Read(folder, h.Commits ?? most);
            if (real.Fault is { } fault) { story.Fault = fault; return story; }
            repo.Load(real.Commits, real.Branches, real.Tags, real.Seen, real.Remote, real.Branch, real.Head, names);
        }
        else
        {
            // What the remote copy has before: its first commit brings the files. This copy is a clone of it, unless the scene makes it.
            for (int k = 0; k < h.Remote.Count; k++) repo.Elsewhere(null, h.Remote[k], k == 0 && names.Count > 0 ? names : null, null, null, null);
            bool cloned = h.Remote.Count > 0 && (!begins || h.Start.Any(c => Is(c, "clone")) || Is(first, "clone"));
            if (!begins && !cloned) repo.Open();
            if (!begins && cloned) repo.Run(null, "git clone origin");
            if (names.Count > 0 && !cloned)
            {
                repo.Edit(null, names);
                if (!begins && !h.Start.Any(c => Is(c, "commit"))) repo.Run(null, "git commit -m \"First version\"");
            }
        }
        foreach (var command in h.Start)
            if (repo.Run(null, command) is { Fault: { } wrong, Rejected: false }) { story.Fault = $"\"start\" cannot be run: {command}: {wrong}"; break; }
        repo.SettingUp = false;

        // Then each file as it is said to be.
        var changed = old.Where(f => StateOf(f) is HistoryFileState.Changed or HistoryFileState.Staged).Select(f => f.Name).ToList();
        if (changed.Count > 0) repo.Edit(null, changed);
        foreach (var f in old.Where(f => StateOf(f) == HistoryFileState.Staged)) repo.Run(null, $"git add \"{f.Name}\"");
        var fresh = known.Where(f => StateOf(f) == HistoryFileState.New).Select(f => f.Name).ToList();
        if (fresh.Count > 0) repo.Edit(null, fresh);
        story.Opening = repo.Now;
        if (story.Fault is null)
            foreach (var f in known.Where(f => f.State is HistoryFileState.Committed or HistoryFileState.Changed or HistoryFileState.Staged))
                if (repo.Now.Head is not { } head || !repo[head].Files.ContainsKey(f.Name)) { story.Fault = $"\"files\": {f.Name} is in no commit at the start, so it cannot be \"{f.State!.Value.ToString().ToLowerInvariant()}\": write \"state\": \"new\", or commit it in \"start\""; break; }

        var moves = new List<HistoryMove?>();
        for (int k = 0; k < h.Steps.Count; k++)
        {
            var step = h.Steps[k];
            moves.Add(step.Command is { } command ? repo.Run(k, command, step.Id, step.Conflict)
                : step.Other is { } other ? repo.Elsewhere(k, other, step.Edit, step.Branch, step.Id, step.By)
                : step.Edit is { Count: > 0 } edited ? repo.Edit(k, edited)
                : step.Delete is { Count: > 0 } deleted ? repo.Delete(k, deleted) : null);
        }
        story.Moves = moves;
        return story;
    }
}
