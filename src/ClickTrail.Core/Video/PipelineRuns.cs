using System.Globalization;

namespace ClickTrail.Core.Video;

/// <summary>How a job of a pipeline ended.</summary>
internal enum JobEnd { Passed, Failed, Skipped }

/// <summary>A job as it is worked out: how long it takes, how it goes, and which others it waits for.</summary>
/// <param name="Name">The job's name.</param>
/// <param name="Stage">The stage it is in, by its place in the list.</param>
/// <param name="Seconds">How long it runs.</param>
/// <param name="Fails">It fails, at its end.</param>
/// <param name="MayFail">Its failure does not stop the rest.</param>
/// <param name="When">When it runs, once all it waits for is done.</param>
/// <param name="Waits">The jobs it waits for, by their places in the list.</param>
internal sealed record PlannedJob(string Name, int Stage, double Seconds, bool Fails, bool MayFail, StageWhen When, IReadOnlyList<int> Waits);

/// <summary>When a job started and ended, in seconds of the pipeline's own time. A skipped one: when that was known.</summary>
internal readonly record struct JobTime(double Start, double End, JobEnd State);

/// <summary>A pipeline's run, worked out: when every job and stage starts and ends, how each went, and how long it all took.</summary>
internal sealed record PipelineRun(IReadOnlyList<PlannedJob> Jobs, IReadOnlyList<JobTime> Times, IReadOnlyList<JobTime> Stages, double Total)
{
    /// <summary>Nothing failed that had to pass.</summary>
    public bool Passed => !Jobs.Select((j, i) => Times[i].State == JobEnd.Failed && !j.MayFail).Any(x => x);

    public IEnumerable<PlannedJob> Failed => Jobs.Where((j, i) => Times[i].State == JobEnd.Failed);
}

/// <summary>
/// Works out a pipeline's run from what waits for what: a job starts when all it waits for has passed and a machine is free;
/// when one of them fails it is skipped, and so is all that waits for it.
/// </summary>
internal static class PipelineRuns
{
    /// <param name="machines">How many jobs can run at the same time; as many as want to without it.</param>
    public static PipelineRun Run(IReadOnlyList<PlannedJob> jobs, int stages, int? machines = null)
    {
        int n = jobs.Count, free = Math.Max(1, machines ?? int.MaxValue);
        var times = new JobTime?[n];
        var running = new Dictionary<int, double>();
        var before = Enumerable.Range(0, n).Select(i => Before(jobs, i)).ToList();
        double now = 0;
        bool Done(int k) => times[k] is not null && !running.ContainsKey(k);
        bool Went(int k) => times[k]!.Value.State == JobEnd.Passed || times[k]!.Value.State == JobEnd.Failed && jobs[k].MayFail;
        for (; ; )
        {
            // What will never run is known as soon as what it waits for is done; that may settle others in turn.
            for (bool more = true; more;)
            {
                more = false;
                for (int i = 0; i < n; i++)
                {
                    if (times[i] is not null || !jobs[i].Waits.All(Done)) continue;
                    bool runs = jobs[i].When switch
                    {
                        StageWhen.Always => true,
                        StageWhen.Failure => before[i].Any(k => times[k] is { State: JobEnd.Failed } && !jobs[k].MayFail),
                        _ => jobs[i].Waits.All(Went),
                    };
                    if (runs) continue;
                    times[i] = new JobTime(now, now, JobEnd.Skipped);
                    more = true;
                }
            }
            for (int i = 0; i < n && running.Count < free; i++)
            {
                if (times[i] is not null || !jobs[i].Waits.All(Done)) continue;
                double end = now + Math.Max(0, jobs[i].Seconds);
                times[i] = new JobTime(now, end, jobs[i].Fails ? JobEnd.Failed : JobEnd.Passed);
                running[i] = end;
            }
            if (running.Count == 0) break;   // all done; what is left waits for itself, which the checks have told
            now = running.Values.Min();
            foreach (int k in running.Where(r => r.Value <= now + 1e-9).Select(r => r.Key).ToList()) running.Remove(k);
        }
        var all = times.Select(t => t ?? new JobTime(now, now, JobEnd.Skipped)).ToList();
        var whole = new List<JobTime>();
        for (int s = 0; s < stages; s++)
        {
            var own = Enumerable.Range(0, n).Where(i => jobs[i].Stage == s).ToList();
            var ran = own.Where(i => all[i].State != JobEnd.Skipped).ToList();
            if (own.Count == 0) { whole.Add(new JobTime(0, 0, JobEnd.Passed)); continue; }
            if (ran.Count == 0) { whole.Add(new JobTime(own.Min(i => all[i].Start), own.Max(i => all[i].End), JobEnd.Skipped)); continue; }
            whole.Add(new JobTime(ran.Min(i => all[i].Start), ran.Max(i => all[i].End), ran.Any(i => all[i].State == JobEnd.Failed && !jobs[i].MayFail) ? JobEnd.Failed : JobEnd.Passed));
        }
        return new PipelineRun(jobs, all, whole, all.Where(t => t.State != JobEnd.Skipped).Select(t => t.End).DefaultIfEmpty(0).Max());
    }

    /// <summary>Everything a job waits for, directly and through others.</summary>
    private static HashSet<int> Before(IReadOnlyList<PlannedJob> jobs, int i)
    {
        var seen = new HashSet<int>();
        var waiting = new Stack<int>(jobs[i].Waits);
        while (waiting.Count > 0)
        {
            int k = waiting.Pop();
            if (seen.Add(k)) foreach (int w in jobs[k].Waits) waiting.Push(w);
        }
        return seen;
    }

    /// <summary>Jobs that wait for each other in a ring, in order ("A", "B", "A"); null when there is none.</summary>
    public static IReadOnlyList<int>? Ring(IReadOnlyList<PlannedJob> jobs)
    {
        var state = new int[jobs.Count];
        var path = new List<int>();
        IReadOnlyList<int>? Walk(int i)
        {
            state[i] = 1;
            path.Add(i);
            foreach (int w in jobs[i].Waits)
            {
                if (state[w] == 1) return path.Skip(path.IndexOf(w)).Append(w).ToList();
                if (state[w] == 0 && Walk(w) is { } ring) return ring;
            }
            path.RemoveAt(path.Count - 1);
            state[i] = 2;
            return null;
        }
        for (int i = 0; i < jobs.Count; i++) if (state[i] == 0 && Walk(i) is { } found) return found;
        return null;
    }

    /// <summary>A length of time as it is said: "45 s", "1 min 20 s", "1 h 5 min".</summary>
    public static string Time(double seconds)
    {
        long s = (long)Math.Round(Math.Max(0, seconds), MidpointRounding.AwayFromZero);
        string N(long v, string unit) => v.ToString(CultureInfo.InvariantCulture) + " " + unit;
        if (s < 60) return N(s, "s");
        if (s < 3600) return N(s / 60, "min") + (s % 60 == 0 ? "" : " " + N(s % 60, "s"));
        return N(s / 3600, "h") + (s % 3600 / 60 == 0 ? "" : " " + N(s % 3600 / 60, "min"));
    }
}
