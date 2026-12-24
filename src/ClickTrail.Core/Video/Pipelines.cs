using System.Text.Json.Serialization;
using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Core.Video;

public sealed partial class Scene
{
    /// <summary>A pipeline scene: stages and jobs that run, the pipeline's file beside them, or releases that go through environments.</summary>
    public Pipeline? Pipeline { get; set; }
}

public sealed class Pipeline
{
    /// <summary>The pipeline's own file, shown beside it: the block of each stage is lit while it runs. Without "stages" they are read from it.</summary>
    public PipelineFile? File { get; set; }
    public List<PipelineStage> Stages { get; set; } = new();
    /// <summary>How many jobs can run at the same time; with fewer machines than jobs, some wait for one. As many as want to without it.</summary>
    public int? Machines { get; set; }
    /// <summary>Stages read from the file: how long each job takes, in seconds, by its name.</summary>
    public Dictionary<string, double>? Times { get; set; }
    /// <summary>Stages read from the file: the jobs that fail, by their names.</summary>
    [JsonConverter(typeof(LinesConverter))] public List<string>? Fails { get; set; }
    /// <summary>The places a release goes through, in order, each a lane (instead of stages).</summary>
    public List<PipelinePlace> Environments { get; set; } = new();
    public List<PipelineStep> Steps { get; set; } = new();
}

/// <summary>A pipeline's own file.</summary>
public sealed class PipelineFile
{
    /// <summary>Its name, over the code.</summary>
    public string? Name { get; set; }
    /// <summary>What is in it: a text with line breaks, or a list of lines.</summary>
    [JsonConverter(typeof(LinesConverter))] public List<string> Code { get; set; } = new();
}

/// <summary>When a stage or a job runs, once all it waits for is done: when that passed, whatever happened, or only after a failure.</summary>
public enum StageWhen { Passed, Always, Failure }

public enum JobResult { Passes, Fails }

/// <summary>A stage: jobs that belong together. Without jobs it is one box.</summary>
public sealed class PipelineStage
{
    internal string? Id { get; set; }
    public string Name { get; set; } = "";
    public List<PipelineJob> Jobs { get; set; } = new();
    /// <summary>How long it takes, when it has no jobs or their times are not known.</summary>
    public double? Seconds { get; set; }
    /// <summary>A stage without jobs: how it goes.</summary>
    public JobResult Result { get; set; }
    /// <summary>The stages it waits for; the one before it without this, none when it is empty.</summary>
    [JsonConverter(typeof(LinesConverter))] public List<string>? Needs { get; set; }
    /// <summary>It starts only when someone allows it: who ("the release manager"), or "true".</summary>
    [JsonConverter(typeof(TextConverter))] public string? Approval { get; set; }
    public StageWhen When { get; set; }
}

public sealed class PipelineJob
{
    internal string? Id { get; set; }
    /// <summary>What it needs stands in place of the order of the stages.</summary>
    internal bool Free { get; set; }
    public string Name { get; set; } = "";
    public double? Seconds { get; set; }
    public JobResult Result { get; set; }
    /// <summary>Jobs of its stage it waits for; one of another stage makes it start as soon as that is done.</summary>
    [JsonConverter(typeof(LinesConverter))] public List<string>? Needs { get; set; }
    public StageWhen? When { get; set; }
    /// <summary>When it fails, the rest goes on.</summary>
    public bool MayFail { get; set; }
}

/// <summary>A place releases run in: test, staging, live.</summary>
public sealed class PipelinePlace
{
    public string Name { get; set; } = "";
    public string? Icon { get; set; }
    /// <summary>The release that runs there at first.</summary>
    [JsonConverter(typeof(TextConverter))] public string? Version { get; set; }
    /// <summary>A release goes in only when someone allows it: who, or "true".</summary>
    [JsonConverter(typeof(TextConverter))] public string? Approval { get; set; }
}

/// <summary>One thing that happens: a stage runs, a gate opens, a release moves on, goes wrong or is taken back.</summary>
public sealed class PipelineStep
{
    public Moment? At { get; set; }
    /// <summary>The pipeline runs on until this stage or job is done; "all": to the end.</summary>
    public string? Run { get; set; }
    /// <summary>The gate before this stage or environment opens.</summary>
    public string? Approve { get; set; }
    /// <summary>The job that failed is put right: the pipeline starts again, and this time it passes.</summary>
    public string? Fix { get; set; }
    /// <summary>A release goes to the next environment, or to the one in "to".</summary>
    [JsonConverter(typeof(TextConverter))] public string? Release { get; set; }
    public string? To { get; set; }
    /// <summary>What goes wrong with the release that runs in an environment (the one it reached last, or the one in "on").</summary>
    public string? Fail { get; set; }
    public string? On { get; set; }
    /// <summary>The release before it comes back: its number, or "true".</summary>
    [JsonConverter(typeof(TextConverter))] public string? Back { get; set; }
    public string? Note { get; set; }
}

/// <summary>Pipeline scenes: work that runs by itself after every change, and releases on their way to the people who use them.</summary>
public sealed partial class PipelineFamily : SceneFamily<Pipeline>
{
    public override SceneKind Kind => SceneKind.Pipeline;
    public override string Summary => N("a pipeline's stages and jobs as they run, its file beside it, and releases that go through environments, wait for approval and are rolled back");
    public override string Example => """{ "stages": [{ "name": "Build", "seconds": 80 }, { "name": "Test", "jobs": [{ "name": "Unit tests", "seconds": 45 }, { "name": "Code style", "seconds": 20 }] }, { "name": "Deploy", "seconds": 60 }] }""";
    public override string Guide => """
        pipeline { stages [{ name, jobs [{ name, seconds, result: "passes" or "fails", needs, mayFail: true, when }], seconds and result (a stage
        without jobs), needs (names; the stage before it without this, [] for none), approval ("the release manager" or true), when: "passed",
        "always" or "failure" }], machines (how many jobs run at once), steps [{ at, one of run, approve, fix, and note }] }.
        What runs when, what waits, the total time and what is skipped after a failure are worked out: give only how long each job
        takes and which one fails. { "run": "Test" } lets the pipeline run on until that stage (or job) is done, "all" to its end;
        { "approve": "Deploy" } opens the gate before it (it opens by itself without such a step); { "fix": "Unit tests" } puts a failed job
        right and starts again. Without steps each stage runs with one sentence after the first. Up to 8 stages, 6 jobs in each.
        The file beside it: pipeline { file { name: "pipeline.yml", code (a text or a list of lines) }, times { "Unit tests": 45 }, fails: "Unit tests",
        steps }: the stages and jobs are read from the file, and each block is lit as its stage runs. With "stages" too, those are drawn
        and their blocks are found in the file by name.
        Releases: pipeline { environments [{ name: "Test", icon, version (what runs there at first), approval }], steps [{ at, release: "2.1" (to the
        next environment, or "to": "Live") | approve: "Live" | fail: "Payments fail" (on: "Live") | back: true (the release before it) or "2.0", note }] }.
        A release goes through the environments in order and waits at a gate that has not been opened. Up to 4 environments.
        """;

    protected override Pipeline? In(Scene s) => s.Pipeline;

    protected override IEnumerable<string?> Words(Pipeline p) =>
        p.Steps.SelectMany(s => new[] { s.Note, s.Fail }).Concat(p.Stages.SelectMany(s => s.Jobs.Select(j => j.Name).Prepend(s.Name))).Concat(p.Environments.Select(e => e.Name));

    private static bool Same(string? a, string? b) => a is not null && b is not null && string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
    private static string Quoted(IEnumerable<string> names) => string.Join(", ", names.Select(n => $"\"{n}\""));
    /// <summary>Who allows something: null when no one has to, "" when it is not said who.</summary>
    private static string? Who(string? approval) => string.IsNullOrWhiteSpace(approval) || Same(approval, "false") || Same(approval, "no") ? null : Same(approval, "true") || Same(approval, "yes") ? "" : approval.Trim();

    // ------------------------------------------------------------------ the stages and what waits for what

    /// <summary>A pipeline ready to run: its stages (given, or read from the file), its jobs in one list, and what is wrong with it.</summary>
    internal sealed record Shape(IReadOnlyList<PipelineStage> Stages, IReadOnlyList<IReadOnlyList<(int From, int To)>> Blocks, IReadOnlyList<PlannedJob> Jobs,
        IReadOnlyList<int> First, IReadOnlyList<IReadOnlyList<int>> Needs, bool Timed, IReadOnlyList<string> Problems, IReadOnlyList<string> Notes)
    {
        /// <summary>Jobs without a time, when others have one: a total without them would be wrong.</summary>
        public IReadOnlyList<string> Untimed { get; init; } = Array.Empty<string>();
        /// <summary>A stage without jobs is one box.</summary>
        public bool Whole(int stage) => Stages[stage].Jobs.Count == 0;
        public IEnumerable<int> Of(int stage) => Enumerable.Range(First[stage], Math.Max(1, Stages[stage].Jobs.Count));

        /// <summary>The jobs again, with one of them passing.</summary>
        public IReadOnlyList<PlannedJob> Fixed(ISet<int> passing) => Jobs.Select((j, i) => passing.Contains(i) ? j with { Fails = false } : j).ToList();

        /// <summary>A stage or a job by its name: (stage, −1) or (stage, job in the list of all).</summary>
        public (int Stage, int Job)? Find(string? name)
        {
            for (int s = 0; s < Stages.Count; s++) if (Same(Stages[s].Name, name) || Same(Stages[s].Id, name)) return (s, -1);
            for (int s = 0; s < Stages.Count; s++)
                for (int j = 0; j < Stages[s].Jobs.Count; j++) if (Same(Stages[s].Jobs[j].Name, name) || Same(Stages[s].Jobs[j].Id, name)) return (s, First[s] + j);
            return null;
        }
    }

    internal static Shape Read(Pipeline p)
    {
        var problems = new List<string>();
        var notes = new List<string>();
        IReadOnlyList<PipelineStage> stages = p.Stages;
        var blocks = new List<IReadOnlyList<(int From, int To)>>();
        string file = p.File?.Name is { Length: > 0 } named ? $"\"{named}\"" : "the file";
        if (p.File is { Code.Count: > 0 } source)
        {
            var read = PipelineReader.Read(source.Code);
            if (p.Stages.Count == 0)
            {
                foreach (var wrong in read.Problems) problems.Add($"{file}: {wrong}.");
                foreach (var note in read.Notes) notes.Add($"{file}, {note}.");
                (stages, blocks) = (read.Stages, read.Blocks.ToList());
                Told(p, stages, file, problems);
            }
            else foreach (var s in p.Stages)
            {
                int k = Enumerable.Range(0, read.Stages.Count).FirstOrDefault(i => Same(read.Stages[i].Name, s.Name) || Same(read.Stages[i].Id, s.Name), -1);
                var lines = k >= 0 ? read.Blocks[k] : Found(source.Code, s.Name) is { } found ? new[] { found } : Array.Empty<(int, int)>();
                if (lines.Count == 0 && s.Name.Length > 0)
                    problems.Add($"the stage \"{s.Name}\" was not found in {file}{(read.Stages.Count > 0 ? $" (it has {Quoted(read.Stages.Select(x => x.Name))})" : "")}: name it as the file does, or leave \"stages\" out and they are read from it.");
                blocks.Add(lines);
            }
        }
        while (blocks.Count < stages.Count) blocks.Add(Array.Empty<(int, int)>());

        var first = new List<int>();
        int total = 0;
        foreach (var s in stages) { first.Add(total); total += Math.Max(1, s.Jobs.Count); }
        var needs = new List<IReadOnlyList<int>>();
        for (int s = 0; s < stages.Count; s++)
        {
            if (stages[s].Needs is not { } given) { needs.Add(s == 0 ? Array.Empty<int>() : new[] { s - 1 }); continue; }
            var own = new List<int>();
            foreach (var name in given.Where(n => !string.IsNullOrWhiteSpace(n)))
            {
                int k = Enumerable.Range(0, stages.Count).FirstOrDefault(i => Same(stages[i].Id, name) || Same(stages[i].Name, name), -1);
                if (k < 0) problems.Add($"the stage \"{stages[s].Name}\" needs \"{name}\", which is not a stage ({Quoted(stages.Select(x => x.Name))}).");
                else if (k == s) problems.Add($"the stage \"{stages[s].Name}\" cannot need itself.");
                else if (!own.Contains(k)) own.Add(k);
            }
            needs.Add(own);
        }
        var jobs = new List<PlannedJob>();
        var known = new List<bool>();
        for (int s = 0; s < stages.Count; s++)
        {
            var stage = stages[s];
            var before = needs[s].SelectMany(n => Enumerable.Range(first[n], Math.Max(1, stages[n].Jobs.Count))).ToList();
            if (stage.Jobs.Count == 0)
            {
                known.Add(stage.Seconds is not null);
                jobs.Add(new PlannedJob(stage.Name, s, stage.Seconds ?? 60, stage.Result == JobResult.Fails, false, stage.When, before));
                continue;
            }
            var links = new List<(List<int> Own, bool Free)>();
            for (int j = 0; j < stage.Jobs.Count; j++)
            {
                var own = new List<int>();
                bool free = stage.Jobs[j].Free;
                foreach (var name in stage.Jobs[j].Needs ?? new())
                {
                    if (string.IsNullOrWhiteSpace(name)) continue;
                    int k = stage.Jobs.FindIndex(x => Same(x.Id, name) || Same(x.Name, name));
                    if (k == j) { problems.Add($"the job \"{stage.Jobs[j].Name}\" cannot need itself."); continue; }
                    if (k >= 0) { own.Add(first[s] + k); continue; }
                    var other = Enumerable.Range(0, stages.Count).SelectMany(i => stages[i].Jobs.Select((x, at) => (Job: x, Place: first[i] + at))).FirstOrDefault(x => Same(x.Job.Id, name) || Same(x.Job.Name, name));
                    if (other.Job is null) problems.Add($"the job \"{stage.Jobs[j].Name}\" needs \"{name}\", which is not a job.");
                    else { own.Add(other.Place); free = true; }
                }
                links.Add((own, free));
            }
            // A time given for the whole stage: each step of its longest way takes an equal part.
            int[] deep = new int[stage.Jobs.Count];
            for (int round = 0; round < deep.Length; round++)
                for (int j = 0; j < deep.Length; j++) deep[j] = 1 + links[j].Own.Where(k => k >= first[s] && k < first[s] + deep.Length).Select(k => deep[k - first[s]]).DefaultIfEmpty(0).Max();
            double? share = stage.Seconds / Math.Max(1, deep.Max());
            for (int j = 0; j < stage.Jobs.Count; j++)
            {
                var job = stage.Jobs[j];
                double? seconds = job.Seconds ?? share;
                known.Add(seconds is not null);
                jobs.Add(new PlannedJob(job.Name, s, seconds ?? 60, job.Result == JobResult.Fails, job.MayFail, job.When ?? stage.When, links[j].Free ? links[j].Own : links[j].Own.Concat(before).Distinct().ToList()));
            }
        }
        // Times for all or for none. A job that never runs needs none, unless what stopped it is put right later.
        var untimed = Enumerable.Range(0, jobs.Count).Where(i => !known[i]).ToList();
        if (untimed.Count > 0 && untimed.Count < jobs.Count && !p.Steps.Any(x => x.Fix is not null) && PipelineRuns.Ring(jobs) is null)
        {
            var run = PipelineRuns.Run(jobs, stages.Count, p.Machines);
            untimed.RemoveAll(i => run.Times[i].State == JobEnd.Skipped);
        }
        return new Shape(stages, blocks, jobs, first, needs, untimed.Count == 0 && known.Contains(true), problems, notes)
        {
            Untimed = known.Contains(true) ? untimed.Select(i => jobs[i].Name).ToList() : Array.Empty<string>(),
        };
    }

    /// <summary>"times" and "fails" put on the stages that were read from a file.</summary>
    private static void Told(Pipeline p, IReadOnlyList<PipelineStage> stages, string file, List<string> problems)
    {
        if (stages.Count == 0) return;
        string names = Quoted(stages.SelectMany(s => s.Jobs.Count == 0 ? new[] { s.Name } : s.Jobs.Select(j => j.Name)).Take(12));
        foreach (var (name, seconds) in p.Times ?? new())
        {
            var job = stages.SelectMany(s => s.Jobs).FirstOrDefault(j => Same(j.Name, name) || j.Id is { } id && !id.StartsWith("step ", StringComparison.Ordinal) && Same(id, name));
            var stage = stages.FirstOrDefault(s => Same(s.Name, name) || Same(s.Id, name));
            if (job is not null) job.Seconds = seconds;
            else if (stage is not null) stage.Seconds = seconds;
            else problems.Add($"\"times\" names \"{name}\", which is not in {file} ({names}).");
        }
        foreach (var name in p.Fails ?? new())
        {
            if (string.IsNullOrWhiteSpace(name)) continue;
            var job = stages.SelectMany(s => s.Jobs).FirstOrDefault(j => Same(j.Name, name) || j.Id is { } id && !id.StartsWith("step ", StringComparison.Ordinal) && Same(id, name));
            var stage = stages.FirstOrDefault(s => Same(s.Name, name) || Same(s.Id, name));
            if (job is not null) job.Result = JobResult.Fails;
            else if (stage is { Jobs.Count: <= 1 }) { if (stage.Jobs.Count == 1) stage.Jobs[0].Result = JobResult.Fails; else stage.Result = JobResult.Fails; }
            else problems.Add(stage is null ? $"\"fails\" names \"{name}\", which is not in {file} ({names})." : $"\"fails\": \"{name}\" has {stage.Jobs.Count} parts; name the one that fails ({Quoted(stage.Jobs.Select(j => j.Name))}).");
        }
    }

    /// <summary>The block of a file under the line that names a stage, when the file could not be read as a pipeline.</summary>
    private static (int From, int To)? Found(IReadOnlyList<string> lines, string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        for (int i = 0; i < lines.Count; i++)
        {
            string t = lines[i].Trim().TrimStart('-').Trim();
            if (!Same(t.TrimEnd(':'), name) && !(t.IndexOf(": ", StringComparison.Ordinal) is > 0 and var at && Same(t[(at + 2)..].Trim('"', '\''), name))) continue;
            int inset = lines[i].TakeWhile(char.IsWhiteSpace).Count(), last = i;
            for (int k = i + 1; k < lines.Count && (lines[k].Trim().Length == 0 || lines[k].TakeWhile(char.IsWhiteSpace).Count() > inset); k++) if (lines[k].Trim().Length > 0) last = k;
            return (i + 1, last + 1);
        }
        return null;
    }

    // ------------------------------------------------------------------ the story of the stages

    /// <summary>One step of the story: the pipeline runs from one moment of its own time to another, or a gate opens, or it all starts again.</summary>
    /// <param name="Run">Which run this is part of (a second one starts after a job was put right).</param>
    /// <param name="Stage">The stage it is about, or −1.</param>
    /// <param name="Job">The job it is about, or −1.</param>
    /// <param name="Opens">Gates that open by themselves as it runs on.</param>
    internal sealed record Beat(int Run, double From, double To, int Stage, int Job, IReadOnlyList<int> Opens, bool Approves = false, bool Again = false)
    {
        public static Beat Still(int run, double at) => new(run, at, at, -1, -1, Array.Empty<int>());
    }

    internal sealed record Story(IReadOnlyList<PipelineRun> Runs, IReadOnlyList<Beat> Beats, IReadOnlyList<Moment?> Given, IReadOnlyList<string?> Notes, IReadOnlyList<string> Problems);

    /// <summary>Goes through the steps with the pipeline's own clock: it never goes back, so a stage that ran beside another is told without running twice.</summary>
    internal static Story Tell(Pipeline p, Shape shape)
    {
        var problems = new List<string>();
        var passing = new HashSet<int>();
        var runs = new List<PipelineRun> { PipelineRuns.Run(shape.Jobs, shape.Stages.Count, p.Machines) };
        var beats = new List<Beat>();
        var given = new List<Moment?>();
        var notes = new List<string?>();
        var open = new HashSet<int>();
        double now = 0;
        var gates = Enumerable.Range(0, shape.Stages.Count).Where(s => Who(shape.Stages[s].Approval) is not null).ToList();
        var asked = p.Steps.Select(s => s.Approve is { } a && shape.Find(a) is { } f ? f.Stage : -1).ToList();

        void Go(int k, double until, int stage, int job)
        {
            var run = runs[^1];
            var opens = new List<int>();
            foreach (int g in gates)
            {
                // A stage's gate is on the way when the stage starts in this stretch.
                if (open.Contains(g) || run.Stages[g].State == JobEnd.Skipped || run.Stages[g].Start >= until - 1e-9 && !(g == stage)) continue;
                if (asked.FindIndex(k + 1 > asked.Count ? 0 : k + 1, a => a == g) is >= 0 and var later && k < p.Steps.Count)
                {
                    problems.Add($"step {k + 1} runs \"{shape.Stages[g].Name}\", which is approved only in step {later + 1}: put the \"approve\" step first.");
                    continue;
                }
                open.Add(g);
                opens.Add(g);
            }
            beats.Add(new Beat(runs.Count - 1, now, Math.Max(now, until), stage, job, opens));
            now = Math.Max(now, until);
        }

        if (p.Steps.Count == 0)
        {
            // Each stage with a sentence of its own, in the order they are done.
            foreach (int s in Enumerable.Range(0, shape.Stages.Count).OrderBy(s => runs[0].Stages[s].End).ThenBy(s => s)) { given.Add(null); notes.Add(null); Go(p.Steps.Count, runs[0].Stages[s].End, s, -1); }
            return new Story(runs, beats, given, notes, problems);
        }
        for (int k = 0; k < p.Steps.Count; k++)
        {
            var step = p.Steps[k];
            given.Add(step.At);
            notes.Add(step.Note);
            string which = $"step {k + 1}";
            int things = new[] { step.Run, step.Approve, step.Fix }.Count(x => x is not null);
            if (step.Release is not null || step.To is not null || step.Fail is not null || step.On is not null || step.Back is not null)
                problems.Add($"{which}: \"release\", \"to\", \"fail\", \"on\" and \"back\" go with \"environments\"; stages have \"run\", \"approve\" and \"fix\".");
            else if (things > 1 || things == 0 && step.Note is null) problems.Add($"{which} does one thing: \"run\", \"approve\" or \"fix\" (with a \"note\" if you like).");
            if (step.Run is { } to)
            {
                var run = runs[^1];
                if (Same(to, "all")) Go(k, run.Total, -1, -1);
                else if (shape.Find(to) is not { } found) { problems.Add($"{which} runs \"{to}\", which is not a stage or a job ({Quoted(shape.Stages.Select(s => s.Name))}, or \"all\")."); beats.Add(Beat.Still(runs.Count - 1, now)); }
                else Go(k, found.Job >= 0 ? run.Times[found.Job].End : run.Stages[found.Stage].End, found.Stage, found.Job);
            }
            else if (step.Approve is { } gate)
            {
                int s = asked[k];
                if (s < 0) problems.Add($"{which} approves \"{gate}\", which is not a stage ({Quoted(shape.Stages.Select(x => x.Name))}).");
                else if (!gates.Contains(s)) problems.Add($"{which} approves \"{shape.Stages[s].Name}\", which waits for no one: give that stage \"approval\": \"the release manager\" (or true).");
                else if (!open.Add(s)) problems.Add($"{which} approves \"{shape.Stages[s].Name}\" again.");
                beats.Add(Beat.Still(runs.Count - 1, now) with { Stage = s, Approves = s >= 0 && gates.Contains(s) });
            }
            else if (step.Fix is { } job)
            {
                int j = shape.Find(job) is { } found ? found.Job >= 0 ? found.Job : shape.Whole(found.Stage) || shape.Stages[found.Stage].Jobs.Count == 1 ? shape.First[found.Stage] : -1 : -1;
                if (j < 0 || runs[^1].Times[j].State != JobEnd.Failed) problems.Add($"{which} puts \"{job}\" right, but it is not a job that failed{(runs[^1].Failed.Select(x => x.Name).ToList() is { Count: > 0 } bad ? $" ({Quoted(bad)} did)" : "")}.");
                else if (runs[^1].Times[j].End > now + 1e-9) problems.Add($"{which} puts \"{job}\" right before it has failed: run it first.");
                else
                {
                    passing.Add(j);
                    runs.Add(PipelineRuns.Run(shape.Fixed(passing), shape.Stages.Count, p.Machines));
                    now = 0;
                    open.Clear();
                }
                beats.Add(Beat.Still(runs.Count - 1, now) with { Stage = j < 0 ? -1 : shape.Jobs[j].Stage, Job = j, Again = true });
            }
            else beats.Add(Beat.Still(runs.Count - 1, now));
        }
        if (problems.Count == 0 && beats.All(b => b.Stage < 0 && b.To <= b.From) && shape.Stages.Count > 0)
            problems.Add("no step runs anything: write { \"run\": \"" + shape.Stages[0].Name + "\" }, or leave \"steps\" out and each stage runs with a sentence of its own.");
        return new Story(runs, beats, given, notes, problems);
    }

    // ------------------------------------------------------------------ checks

    private const int MostStages = 8;

    protected override IEnumerable<string> Problems(Pipeline p, Scene s)
    {
        foreach (var problem in p.Environments.Count > 0 ? LaneProblems(p) : StageProblems(p)) yield return "\"pipeline\": " + problem;
    }

    private static IEnumerable<string> StageProblems(Pipeline p)
    {
        if (p.Stages.Count == 0 && p.File is not { Code.Count: > 0 })
        {
            yield return p.File is not null ? "\"file\" has no \"code\": what is in the pipeline's file." : "it needs \"stages\" ([{ \"name\": \"Build\", \"seconds\": 80 }]), a \"file\", or \"environments\".";
            yield break;
        }
        if (p.Stages.Count > 0 && (p.Times is { Count: > 0 } || p.Fails is { Count: > 0 })) yield return "\"times\" and \"fails\" go with a file alone; with \"stages\" write \"seconds\" and \"result\": \"fails\" on the jobs.";
        if (p.Machines is < 1 or > 20) yield return "\"machines\" must be 1 to 20.";
        if (p.File is { Code.Count: > 120 }) yield return $"the file has {p.File.Code.Count} lines: show at most 120 of them.";
        if (p.Stages.Any(s => string.IsNullOrWhiteSpace(s.Name))) { yield return "every stage needs a \"name\"."; yield break; }
        if (p.Stages.SelectMany(s => s.Jobs).Any(j => string.IsNullOrWhiteSpace(j.Name))) { yield return "every job needs a \"name\"."; yield break; }
        if (p.Stages.GroupBy(s => s.Name.Trim(), StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1) is { } twice) yield return $"two stages are named \"{twice.Key}\": give each its own name.";
        foreach (var s in p.Stages)
        {
            if (s.Jobs.Count > PipelineReader.MostBoxes) yield return $"the stage \"{s.Name}\" has {s.Jobs.Count} jobs: a stage shows up to {PipelineReader.MostBoxes}.";
            if (s.Jobs.Count > 0 && s.Result == JobResult.Fails) yield return $"the stage \"{s.Name}\" has jobs: write \"result\": \"fails\" on the one that fails.";
            if (s.Jobs.Count > 0 && s.Seconds is not null && s.Jobs.Any(j => j.Seconds is not null)) yield return $"the time of \"{s.Name}\" is worked out from its jobs: leave out its own \"seconds\".";
        }
        if (p.Stages.SelectMany(s => s.Jobs.Select(j => (j.Name, j.Seconds)).Append((s.Name, s.Seconds))).Concat((p.Times ?? new()).Select(t => (Name: t.Key, Seconds: (double?)t.Value))).FirstOrDefault(j => j.Seconds is < 0 or > 1_000_000 or double.NaN) is { Name: not null } odd)
            yield return $"the seconds of \"{odd.Name}\" must be 0 or more.";
        var shape = Read(p);
        foreach (var problem in shape.Problems) yield return problem;
        if (shape.Problems.Count > 0) yield break;
        if (shape.Stages.Count > MostStages) { yield return $"it has {shape.Stages.Count} stages, and up to {MostStages} can be read at once: write the ones that matter in \"stages\"."; yield break; }
        if (PipelineRuns.Ring(shape.Jobs) is { } ring)
        {
            yield return $"these wait for each other, so none can start: {string.Join(" → ", ring.Select(i => $"\"{shape.Jobs[i].Name}\""))}.";
            yield break;
        }
        if (shape.Untimed.Count > 0) yield return $"{Quoted(shape.Untimed)} {(shape.Untimed.Count == 1 ? "has" : "have")} no \"seconds\": give every job its time, or none, or the total would be wrong.";
        foreach (var problem in Tell(p, shape).Problems) yield return problem;
    }


    // ------------------------------------------------------------------ in words

    protected override ScenePlan Plan(Pipeline p, Scene s, PlanInput input) => p.Environments.Count > 0 ? PlanLanes(p, input) : PlanStages(p, input);

    protected override string? Describe(Pipeline p, Scene s)
    {
        if (p.Environments.Count > 0) return DescribeLanes(p);
        var shape = Read(p);
        if (shape.Stages.Count == 0 || PipelineRuns.Ring(shape.Jobs) is not null) return null;
        var story = Tell(p, shape);
        var run = story.Runs[0];
        string Stage(int k) => shape.Stages[k].Name + (shape.Whole(k) ? "" : $" ({string.Join(", ", shape.Stages[k].Jobs.Select(j => j.Name))})");
        string said = "A pipeline runs " + string.Join(", then ", Enumerable.Range(0, shape.Stages.Count).GroupBy(k => Rank(shape)[k]).OrderBy(g => g.Key).Select(g => string.Join(" and ", g.Select(Stage)))) + ".";
        var failed = run.Failed.Select(j => j.Name).ToList();
        var skipped = Enumerable.Range(0, shape.Stages.Count).Where(k => run.Stages[k].State == JobEnd.Skipped).Select(k => shape.Stages[k].Name).ToList();
        if (failed.Count > 0) said += $" {string.Join(" and ", failed)} {(failed.Count == 1 ? "fails" : "fail")}" + (skipped.Count > 0 ? $", so {string.Join(" and ", skipped)} {(skipped.Count == 1 ? "is" : "are")} skipped" : "") + ".";
        if (story.Runs.Count > 1) said += story.Runs[^1].Passed ? " It is put right, and the second run passes." : " It is put right and run again.";
        else if (failed.Count == 0) said += " All of it passes.";
        if (shape.Timed) said += $" It takes {PipelineRuns.Time(story.Runs[^1].Total)}.";
        return said;
    }

    /// <summary>
    /// The column of each stage: after all it needs, and as near as can be to what needs it (so that no line has to go past
    /// another stage).
    /// </summary>
    internal static int[] Rank(Shape shape)
    {
        int n = shape.Stages.Count;
        var rank = new int[n];
        for (int round = 0; round < n; round++)
            for (int s = 0; s < n; s++) rank[s] = shape.Needs[s].Select(k => rank[k] + 1).DefaultIfEmpty(0).Max();
        for (int round = 0; round < n; round++)
            for (int s = 0; s < n; s++)
            {
                var after = Enumerable.Range(0, n).Where(k => shape.Needs[k].Contains(s)).Select(k => rank[k] - 1).ToList();
                if (after.Count > 0) rank[s] = Math.Max(rank[s], after.Min());
            }
        return rank;
    }
}
