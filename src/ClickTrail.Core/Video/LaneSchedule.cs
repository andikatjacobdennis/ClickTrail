namespace ClickTrail.Core.Video;

/// <summary>A process that wants the processor: when it comes, how long it needs it, how important it is (1 first).</summary>
internal sealed record LaneJob(string Name, double Arrives, double Needs, int Priority);

/// <summary>A process on a core for a while.</summary>
internal sealed record LaneTurn(int Job, int Core, double From, double To);

/// <summary>What the turns come to: for every process how long it waited and when it was done.</summary>
internal sealed record LanePlan(string Rule, IReadOnlyList<LaneTurn> Turns, IReadOnlyList<double> Waits, IReadOnlyList<double> Around, double Total)
{
    public double AverageWait => Waits.Average();
    public double AverageAround => Around.Average();
}

/// <summary>Processes taking turns on the cores, by one of the usual rules.</summary>
internal static class LaneSchedule
{
    public static readonly IReadOnlyList<(string Id, string Name)> Rules = new[]
    {
        ("first", "First come, first served"), ("shortest", "The shortest first"), ("remaining", "The shortest rest first"), ("turns", "In turns"), ("priority", "The most important first"),
    };

    /// <summary>
    /// first: in the order they come. shortest: of those there, the one that needs least, to its end. remaining: the same, but
    /// one that needs less than what is left of the running one takes its place. turns: each gets a slice, then goes to the end
    /// of the line (one that comes at that moment is before it). priority: the lowest number first, to its end.
    /// </summary>
    public static LanePlan Plan(IReadOnlyList<LaneJob> jobs, string rule, double slice, int cores)
    {
        int n = jobs.Count;
        const double Tiny = 1e-9;
        var left = jobs.Select(j => j.Needs).ToArray();
        var done = new double[n];
        var turns = new List<LaneTurn>();
        var waiting = new List<int>();
        var on = Enumerable.Repeat((Job: -1, Since: 0.0, Until: 0.0), cores).ToArray();
        var coming = new Queue<int>(Enumerable.Range(0, n).OrderBy(i => jobs[i].Arrives).ThenBy(i => i));
        double now = 0;

        int Best() => rule switch
        {
            "shortest" or "remaining" => waiting.OrderBy(i => left[i]).ThenBy(i => jobs[i].Arrives).ThenBy(i => i).First(),
            "priority" => waiting.OrderBy(i => jobs[i].Priority).ThenBy(i => jobs[i].Arrives).ThenBy(i => i).First(),
            _ => waiting[0],
        };
        void Stop(int core)
        {
            var (job, since, _) = on[core];
            if (now > since + Tiny)
            {
                // One that goes on where it was stopped has one turn, not two.
                if (turns.FindLastIndex(t => t.Core == core) is >= 0 and var last && turns[last].Job == job && Math.Abs(turns[last].To - since) < Tiny) turns[last] = turns[last] with { To = now };
                else turns.Add(new LaneTurn(job, core, since, now));
            }
            left[job] -= now - since;
            on[core].Job = -1;
        }

        while (coming.Count > 0 || waiting.Count > 0 || on.Any(c => c.Job >= 0))
        {
            // Those that come now, then those whose turn is over.
            while (coming.Count > 0 && jobs[coming.Peek()].Arrives <= now + Tiny) waiting.Add(coming.Dequeue());
            for (int c = 0; c < cores; c++)
            {
                if (on[c].Job < 0 || on[c].Until > now + Tiny) continue;
                int job = on[c].Job;
                Stop(c);
                if (left[job] <= Tiny) done[job] = now; else waiting.Add(job);
            }
            if (rule == "remaining")
                while (waiting.Count > 0 && on.All(c => c.Job >= 0))
                {
                    double Rest(int c) => left[on[c].Job] - (now - on[c].Since);
                    int longest = Enumerable.Range(0, cores).OrderByDescending(Rest).First(), best = Best();
                    if (left[best] >= Rest(longest) - Tiny) break;
                    int put = on[longest].Job;
                    Stop(longest);
                    waiting.Add(put);
                    Start(longest, best);
                }
            for (int c = 0; c < cores && waiting.Count > 0; c++) if (on[c].Job < 0) Start(c, Best());
            double next = on.Where(c => c.Job >= 0).Select(c => c.Until).DefaultIfEmpty(double.PositiveInfinity).Min();
            if (coming.Count > 0) next = Math.Min(next, jobs[coming.Peek()].Arrives);
            if (double.IsInfinity(next)) break;
            now = next;
        }
        var around = jobs.Select((j, i) => done[i] - j.Arrives).ToList();
        return new LanePlan(rule, turns.OrderBy(t => t.From).ThenBy(t => t.Core).ToList(), jobs.Select((j, i) => around[i] - j.Needs).ToList(), around, done.Max());

        void Start(int core, int job)
        {
            waiting.Remove(job);
            on[core] = (job, now, now + (rule == "turns" ? Math.Min(slice, left[job]) : left[job]));
        }
    }
}
