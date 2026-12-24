namespace ClickTrail.Core.Video;

/// <summary>A pipeline's file as it was read: its stages, the lines each stands on, what could not be read, and what was left out of account.</summary>
internal sealed record PipelineReading(IReadOnlyList<PipelineStage> Stages, IReadOnlyList<IReadOnlyList<(int From, int To)>> Blocks, IReadOnlyList<string> Problems, IReadOnlyList<string> Notes);

/// <summary>
/// Reads the stages and jobs out of a pipeline's own file. Three common ways of writing one are known: a list of stages that
/// hold their jobs; jobs by their names that say what they need; and a list of the stages' names with jobs that say which
/// one they belong to. A file with only steps is one job. What another file adds, and what only a real run can decide, is
/// not guessed: it is said.
/// </summary>
internal sealed class PipelineReader
{
    /// <summary>The most boxes one stage shows.</summary>
    public const int MostBoxes = 6;

    private readonly List<PipelineStage> _stages = new();
    private readonly List<IReadOnlyList<(int, int)>> _blocks = new();
    private readonly List<string> _problems = new(), _notes = new();

    public static PipelineReading Read(IReadOnlyList<string> lines)
    {
        var r = new PipelineReader();
        var (root, wrong) = IndentedText.Read(lines);
        r._problems.AddRange(wrong);
        if (wrong.Count == 0) r.Take(root);
        foreach (var s in r._stages.Where(s => s.Jobs.Count > MostBoxes))
            r._problems.Add($"\"{s.Name}\" has {s.Jobs.Count} parts, and a stage shows up to {MostBoxes}: write the ones that matter in \"stages\" (the file still stands beside them)");
        if (r._problems.Count == 0 && r._stages.Count == 0) r._problems.Add("no stages, jobs or steps were found in it: write them in \"stages\"");
        return new PipelineReading(r._stages, r._blocks, r._problems, r._notes);
    }

    private void Take(IndentedNode root)
    {
        if (root["extends"] is { } whole) _notes.Add($"line {whole.From} takes the pipeline from another file, which is not read");
        if (root["include"] is { } more) _notes.Add($"line {more.From} takes in other files: what they add is not shown");
        if (root["stages"] is { } stages)
        {
            if (stages.Items is { Count: > 0 } items && items.All(i => i.Text is { Length: > 0 })) Listed(root, items.Select(i => i.Text!).ToList());
            else foreach (var s in stages.Items ?? new()) Stage(s);
        }
        else if (root["jobs"] is { Items: { } list }) foreach (var j in list) Alone(j, IdOf(j, "job", "deployment"));
        else if (root["jobs"] is { Pairs: { } named }) foreach (var (id, job) in named) Alone(job, id);
        else if (root["steps"] is { Items.Count: > 0 } steps) Add(new PipelineStage { Name = root["name"]?.Text is { Length: > 0 } name ? name : "Pipeline", Jobs = Steps(steps) }, (steps.From, steps.To));
    }

    private void Add(PipelineStage stage, params (int, int)[] block) { _stages.Add(stage); _blocks.Add(block); }

    private static string? IdOf(IndentedNode node, params string[] keys) => keys.Select(k => node[k]?.Text).FirstOrDefault(t => t is not null);

    private static string NameOf(IndentedNode node, string id) => (node["displayName"] ?? node["name"])?.Text is { Length: > 0 } name && !name.Contains("${{", StringComparison.Ordinal) ? name : id;

    /// <summary>"template" and parts chosen by a condition come from somewhere else, or not at all: they cannot be known from this file.</summary>
    private bool Elsewhere(IndentedNode node, string what)
    {
        if (node["template"] is { } other) { _problems.Add($"line {other.From} takes {what} from another file (\"{other.Text}\"), which is not read: write the stages in \"stages\""); return true; }
        if (node.Pairs?.FirstOrDefault(p => p.Key.StartsWith("${{", StringComparison.Ordinal)) is { Key: not null } chosen) { _problems.Add($"line {chosen.Value.From}: {what} chosen by a condition cannot be read (\"{IndentedText.Short(chosen.Key)}\"): write the stages in \"stages\""); return true; }
        return false;
    }

    /// <summary>A stage of a list of stages: "- stage: Build", with its jobs.</summary>
    private void Stage(IndentedNode s)
    {
        if (Elsewhere(s, "a stage")) return;
        if (IdOf(s, "stage") is not { } id) { _problems.Add($"line {s.From}: a stage without a name (\"- stage: Build\")"); return; }
        var made = new PipelineStage { Id = id, Name = NameOf(s, id), When = When(s, "condition", id), Needs = s["dependsOn"]?.Words.ToList(), Approval = s["trigger"]?.Text == "manual" ? "true" : null };
        foreach (var j in s["jobs"]?.Items ?? new())
        {
            if (Elsewhere(j, "a job")) continue;
            if (IdOf(j, "job", "deployment") is not { } job) { _problems.Add($"line {j.From}: a job without a name (\"- job: Compile\")"); continue; }
            Copies(j, job);
            made.Jobs.Add(new PipelineJob { Id = job, Name = NameOf(j, job), Needs = j["dependsOn"]?.Words.ToList(), When = OwnWhen(j, "condition", job), MayFail = j["continueOnError"]?.Text == "true" });
        }
        // A stage may leave out its one job and list the steps.
        if (made.Jobs.Count == 0 && s["steps"] is { Items.Count: > 0 } steps) made.Jobs.AddRange(Steps(steps));
        Add(made, (s.From, s.To));
    }

    /// <summary>A job that stands by itself: a stage of its own, whose steps are its boxes.</summary>
    private void Alone(IndentedNode job, string? id)
    {
        if (id is not null && id.StartsWith("${{", StringComparison.Ordinal)) { _problems.Add($"line {job.From}: a job chosen by a condition cannot be read: write the stages in \"stages\""); return; }
        if (Elsewhere(job, "a job")) return;
        if (id is null) { _problems.Add($"line {job.From}: a job without a name"); return; }
        if (job["uses"] is { } other) _notes.Add($"line {other.From}: what \"{NameOf(job, id)}\" does stands in another file, so only its name is shown");
        Copies(job, id);
        Add(new PipelineStage
        {
            Id = id, Name = NameOf(job, id), When = When(job, job["if"] is null ? "condition" : "if", id), Needs = (job["needs"] ?? job["dependsOn"])?.Words.ToList() ?? new(),
            Jobs = job["steps"] is { Items.Count: > 0 } steps ? Steps(steps) : new(),
        }, (job.From, job.To));
    }

    /// <summary>The steps of a job, one after another.</summary>
    private List<PipelineJob> Steps(IndentedNode steps)
    {
        var made = new List<PipelineJob>();
        foreach (var step in steps.Items!)
        {
            if (Elsewhere(step, "a step")) continue;
            string First(string key) => (step[key]?.Text ?? "").Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? "";
            string name = (step["displayName"] ?? step["name"])?.Text is { Length: > 0 } own ? own
                : new[] { "run", "script", "bash", "pwsh", "powershell", "task" }.Select(First).FirstOrDefault(t => t.Length > 0)
                ?? (First("uses") is { Length: > 0 } uses ? uses.Split('@')[0].Split('/')[^1] : First("checkout") is { Length: > 0 } ? "checkout" : step.Text ?? "step");
            string id = "step " + (made.Count + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
            made.Add(new PipelineJob
            {
                Id = id, Name = IndentedText.Short(name), Needs = made.Count == 0 ? null : new() { made[^1].Id! }, When = OwnWhen(step, step["if"] is null ? "condition" : "if", name),
                MayFail = (step["continue-on-error"] ?? step["continueOnError"])?.Text == "true",
            });
        }
        return made;
    }

    private static readonly HashSet<string> NotJobs = new(StringComparer.Ordinal)
    {
        "stages", "default", "include", "variables", "workflow", "image", "services", "before_script", "after_script", "cache", "spec",
    };

    /// <summary>The stages as a list of names; the jobs stand beside it and say which one they belong to.</summary>
    private void Listed(IndentedNode root, IReadOnlyList<string> names)
    {
        // What a job does not say itself may stand in the one it extends.
        IndentedNode? Of(IndentedNode job, string key, int deep = 0) =>
            job[key] ?? (deep > 5 ? null : (job["extends"]?.Words ?? Array.Empty<string>()).Select(n => root[n]).OfType<IndentedNode>().Select(b => Of(b, key, deep + 1)).LastOrDefault(v => v is not null));
        var jobs = root.Pairs!.Where(p => !NotJobs.Contains(p.Key) && !p.Key.StartsWith('.') && p.Value.Pairs is not null).ToList();
        foreach (var name in names)
        {
            var own = jobs.Where(j => (Of(j.Value, "stage")?.Text ?? "test") == name).ToList();
            if (own.Count == 0) continue;   // a stage without jobs is not run
            var stage = new PipelineStage { Id = name, Name = name };
            foreach (var (id, job) in own)
            {
                string? when = Of(job, "when")?.Text;
                if (when == "manual") { stage.Approval = "true"; if (own.Count > 1) _notes.Add($"line {job.From}: \"{id}\" is started by hand; the gate is drawn before its whole stage"); }
                else if (when is not (null or "on_success" or "always" or "on_failure")) _notes.Add($"line {job.From}: when \"{id}\" runs (\"{when}\") is not taken into account");
                if (Of(job, "rules") is { } rules) _notes.Add($"line {rules.From}: rules decide when \"{id}\" runs; here it runs whenever what it waits for has passed");
                if (Of(job, "parallel") is { } copies) _notes.Add($"line {copies.From}: \"{id}\" runs in several copies; one is shown");
                stage.Jobs.Add(new PipelineJob
                {
                    Id = id, Name = id, When = when switch { "always" => StageWhen.Always, "on_failure" => StageWhen.Failure, _ => null },
                    Needs = Of(job, "needs") is { } needs ? needs.Items?.Select(n => n.Text ?? n["job"]?.Text ?? "").Where(n => n.Length > 0).ToList() ?? needs.Words.ToList() : null,
                    Free = Of(job, "needs") is not null, MayFail = Of(job, "allow_failure")?.Text == "true",
                });
            }
            Add(stage, own.Select(j => (j.Value.From, j.Value.To)).ToArray());
        }
    }

    private void Copies(IndentedNode job, string name)
    {
        if (job["strategy"]?["matrix"] is { } matrix) _notes.Add($"line {matrix.From}: \"{name}\" runs in several copies; one is shown");
    }

    private StageWhen? OwnWhen(IndentedNode node, string key, string name) => node[key] is null ? null : When(node, key, name);

    /// <summary>When a part runs, from its condition: the usual three are known; anything else only a real run can decide.</summary>
    private StageWhen When(IndentedNode node, string key, string name)
    {
        if (node[key] is not { } condition) return StageWhen.Passed;
        string c = (condition.Text ?? "").Replace(" ", "").ToLowerInvariant();
        if (c.Contains("always()") || c.Contains("succeededorfailed()")) return StageWhen.Always;
        if (c.Contains("failed()") || c.Contains("failure()")) return StageWhen.Failure;
        if (c is not ("" or "true" or "succeeded()" or "success()" or "${{success()}}"))
            _notes.Add($"line {condition.From}: a condition decides when \"{name}\" runs; here it runs whenever what it waits for has passed");
        return StageWhen.Passed;
    }
}
