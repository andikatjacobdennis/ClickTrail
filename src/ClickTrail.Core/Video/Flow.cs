namespace ClickTrail.Core.Video;

/// <summary>
/// A flow scene: a small factory seen from above at an angle. Items come in at the first station, ride belts from
/// machine to machine, wait in a queue in front of a busy one, and are stacked at the end. Each machine takes its own
/// time and can work on more than one item at once. The simulation works out every item's journey, finds the step that
/// cannot keep up (the bottleneck) once a queue builds in front of it, and changes at a moment (another worker, a
/// faster machine) show the queue drain.
/// </summary>
public sealed class Flow
{
    /// <summary>The first station is where items come from ("every"); each one after it is a step they go through ("seconds").</summary>
    public List<FlowStation> Stations { get; set; } = new();
    /// <summary>How many items come in. Without it, enough to come in until near the end of the narration (16 without one).</summary>
    public int? Items { get; set; }
    /// <summary>What one second of the video stands for, for the rates shown: "second" (the default), "minute" or "hour".</summary>
    public string? Clock { get; set; }
    /// <summary>What an item is called, for the rates shown ("orders": "12 orders a minute").</summary>
    public string? Unit { get; set; }
    /// <summary>The items' colour.</summary>
    public string? Colour { get; set; }
    /// <summary>Changes at a moment: another worker at a station, a faster machine, or items coming in faster.</summary>
    public List<FlowChange> Changes { get; set; } = new();
}

public sealed class FlowStation
{
    public string? Name { get; set; }
    /// <summary>The first station: a new item every this many seconds.</summary>
    public double? Every { get; set; }
    /// <summary>Every other station: how many seconds each item takes there.</summary>
    public double? Seconds { get; set; }
    /// <summary>How many items it works on at once (1 by default).</summary>
    public int? Workers { get; set; }
    /// <summary>Its colour; without it, one of ClickTrail's own in turn.</summary>
    public string? Colour { get; set; }
}

public sealed class FlowChange
{
    /// <summary>When: seconds or a word of the narration.</summary>
    public Moment? At { get; set; }
    /// <summary>The station it changes, by its name.</summary>
    public string? Station { get; set; }
    public int? Workers { get; set; }
    public double? Seconds { get; set; }
    /// <summary>The first station only: a new item every this many seconds from now on.</summary>
    public double? Every { get; set; }
}

/// <summary>One item's journey: when it is made, and at each station when it arrives, starts, is finished, and which worker took it.</summary>
public sealed record FlowItem(double Made, double[] Arrive, double[] Start, double[] Finish, int[] Worker)
{
    /// <summary>When it reaches the stack at the end.</summary>
    public double Done => Finish[^1] + FlowPlan.Travel;
}

/// <summary>A station that could not keep up, from when its queue gave it away until a change set it right or the scene ended.</summary>
public sealed record FlowBottleneck(int Station, double From, double To);

public sealed class FlowPlan
{
    /// <summary>How long an item takes along the belt from one station to the next.</summary>
    public const double Travel = 1.0;
    /// <summary>When the first item is made.</summary>
    public const double FirstAt = 0.6;
    /// <summary>A queue this long in front of the slowest station gives it away as the bottleneck.</summary>
    public const int Telling = 3;

    public required IReadOnlyList<FlowItem> Items { get; init; }
    public required int Stations { get; init; }
    /// <summary>For each station, its workers and seconds (or, for the first, its every) from each moment on.</summary>
    public required IReadOnlyList<IReadOnlyList<(double At, int Workers, double Seconds)>> Settings { get; init; }
    public required IReadOnlyList<FlowBottleneck> Bottlenecks { get; init; }
    /// <summary>The rates' unit: how many of the video's seconds make one of the clock's next unit up, and its name ("a minute").</summary>
    public required (double Seconds, string Name) Per { get; init; }
    public required double End { get; init; }

    public (int Workers, double Seconds) SettingAt(int station, double t)
    {
        var list = Settings[station];
        var now = list[0];
        foreach (var s in list) if (s.At <= t) now = s;
        return (now.Workers, now.Seconds);
    }

    /// <summary>How many items a station gets through in the rates' unit at a moment (for the first, how many come in).</summary>
    public double Capacity(int station, double t)
    {
        var (workers, seconds) = SettingAt(station, t);
        return station == 0 ? Per.Seconds / seconds : Per.Seconds * workers / seconds;
    }

    /// <summary>Items waiting in front of a station at a moment (arrived and not yet started).</summary>
    public int Waiting(int station, double t) => Items.Count(i => i.Arrive[station] <= t && t < i.Start[station]);

    /// <summary>Items being worked on at a station at a moment.</summary>
    public int Busy(int station, double t) => Items.Count(i => i.Start[station] <= t && t < i.Finish[station]);

    /// <summary>Items stacked at the end by a moment.</summary>
    public int Done(double t) => Items.Count(i => i.Done <= t);

    /// <summary>
    /// How many items reach the end in the rates' unit, measured over the last 15 seconds (or since the first was done);
    /// null until three are done.
    /// </summary>
    public double? Rate(double t)
    {
        var done = Items.Select(i => i.Done).Where(d => d <= t).OrderBy(d => d).ToList();
        if (done.Count < 3) return null;
        double from = Math.Max(done[0], t - 15);
        double window = t - from;
        if (window < 2) return null;
        int count = done.Count(d => d > from);
        return count / window * Per.Seconds;
    }

    /// <summary>The station shown as the bottleneck at a moment, and how far its mark has come in (0 to 1), or -1.</summary>
    public (int Station, double Amount) BottleneckAt(double t)
    {
        foreach (var b in Bottlenecks)
            if (t >= b.From && t < b.To + 0.5)
                return (b.Station, Math.Clamp((t - b.From) / 0.5, 0, 1) * Math.Clamp((b.To + 0.5 - t) / 0.5, 0, 1));
        return (-1, 0);
    }
}

public static class Flows
{
    public static readonly string[] Clocks = { "second", "minute", "hour" };

    /// <summary>ClickTrail's own colours for stations without one, in turn.</summary>
    public static readonly string[] Colours = { "#5B8DEF", "#2FB38E", "#8E6FD8", "#E0605E", "#3FB6D3", "#C7824A", "#7A8794" };

    private static (double Seconds, string Name) PerOf(string? clock) => (clock ?? "second").ToLowerInvariant() switch
    {
        "minute" => (60, "an hour"),
        "hour" => (24, "a day"),
        _ => (60, "a minute"),
    };

    public static FlowPlan Plan(Flow f, IReadOnlyList<TimedWord> words)
    {
        int n = f.Stations.Count;
        // Each station's settings over time: what it starts with, then each change in the order they come.
        var settings = Enumerable.Range(0, n).Select(k =>
        {
            var s = f.Stations[k];
            var list = new List<(double At, int Workers, double Seconds)>
                { (0, k == 0 ? 1 : Math.Clamp(s.Workers ?? 1, 1, 6), Math.Max(0.1, k == 0 ? s.Every ?? 2 : s.Seconds ?? 2)) };
            return list;
        }).ToList();
        foreach (var c in f.Changes.Select(c => (c, at: LessonSchedule.Time(c.At, words))).Where(x => x.at is not null).OrderBy(x => x.at))
        {
            int k = f.Stations.FindIndex(s => string.Equals(s.Name, c.c.Station, StringComparison.OrdinalIgnoreCase));
            if (k < 0) continue;
            var last = settings[k][^1];
            settings[k].Add((c.at!.Value, k == 0 ? 1 : Math.Clamp(c.c.Workers ?? last.Workers, 1, 6),
                Math.Max(0.1, k == 0 ? c.c.Every ?? last.Seconds : c.c.Seconds ?? last.Seconds)));
        }
        (int Workers, double Seconds) At(int k, double t)
        {
            var now = settings[k][0];
            foreach (var s in settings[k]) if (s.At <= t) now = s;
            return (now.Workers, now.Seconds);
        }

        // How many come in: as many as asked, or enough to keep coming until near the end of the narration.
        double said = words.Count > 0 ? words[^1].End : 0;
        int count = f.Items ?? 0;
        if (count <= 0)
        {
            if (said <= 0) count = 16;
            else
            {
                count = 0;
                for (double t = FlowPlan.FirstAt; t <= Math.Max(FlowPlan.FirstAt, said - 3) && count < 60; t += At(0, t).Seconds) count++;
                count = Math.Max(6, count);
            }
        }
        count = Math.Clamp(count, 1, 200);

        var made = new double[count];
        made[0] = FlowPlan.FirstAt;
        for (int i = 1; i < count; i++) made[i] = made[i - 1] + At(0, made[i - 1]).Seconds;
        var arrive = new double[count][];
        var start = new double[count][];
        var finish = new double[count][];
        var worker = new int[count][];
        for (int i = 0; i < count; i++)
        {
            arrive[i] = new double[n]; start[i] = new double[n]; finish[i] = new double[n]; worker[i] = new int[n];
            arrive[i][0] = start[i][0] = finish[i][0] = made[i];
        }

        for (int k = 1; k < n; k++)
        {
            for (int i = 0; i < count; i++) arrive[i][k] = finish[i][k - 1] + FlowPlan.Travel;
            var free = new double[6];
            var changesHere = settings[k].Select(s => s.At).Where(a => a > 0).OrderBy(a => a).ToList();
            // First come, first served.
            foreach (int i in Enumerable.Range(0, count).OrderBy(i => arrive[i][k]).ThenBy(i => i))
            {
                double t = arrive[i][k];
                while (true)
                {
                    int workers = At(k, t).Workers;
                    int best = 0;
                    for (int w = 1; w < workers; w++) if (free[w] < free[best]) best = w;
                    if (free[best] <= t + 1e-9) { start[i][k] = t; worker[i][k] = best; break; }
                    // Wait for a worker to be free, or for a change that may bring another one.
                    double next = free[best];
                    foreach (double c in changesHere) if (c > t + 1e-9 && c < next) { next = c; break; }
                    t = next;
                }
                finish[i][k] = start[i][k] + At(k, start[i][k]).Seconds;
                free[worker[i][k]] = finish[i][k];
            }
        }
        var items = Enumerable.Range(0, count).Select(i => new FlowItem(made[i], arrive[i], start[i], finish[i], worker[i])).ToList();
        double end = Math.Max(items.Max(i => i.Done) + 1.0, said + 0.6);

        // The bottleneck: between changes, the slowest station when it is slower than items come in, shown once its
        // queue grows to give it away.
        var bottlenecks = new List<FlowBottleneck>();
        var per = PerOf(f.Clock);
        var cuts = settings.SelectMany(s => s.Select(x => x.At)).Append(0).Append(end).Distinct().OrderBy(x => x).ToList();
        var temp = new FlowPlan { Items = items, Stations = n, Settings = settings, Bottlenecks = Array.Empty<FlowBottleneck>(), Per = per, End = end };
        for (int c = 0; c + 1 < cuts.Count; c++)
        {
            double from = cuts[c], to = cuts[c + 1];
            double coming = temp.Capacity(0, from);
            int slowest = -1;
            for (int k = 1; k < n; k++)
                if (temp.Capacity(k, from) < coming * 0.999 && (slowest < 0 || temp.Capacity(k, from) < temp.Capacity(slowest, from) - 1e-9)) slowest = k;
            if (slowest < 0) continue;
            // When its queue first reaches the telling length in this stretch.
            var moments = items.Select(i => i.Arrive[slowest]).Where(a => a >= from && a < to).Prepend(from).OrderBy(a => a);
            double? found = moments.Cast<double?>().FirstOrDefault(a => temp.Waiting(slowest, a!.Value + 1e-6) >= FlowPlan.Telling);
            if (found is not { } seen) continue;
            if (bottlenecks.Count > 0 && bottlenecks[^1].Station == slowest && bottlenecks[^1].To >= from - 1e-6)
                bottlenecks[^1] = bottlenecks[^1] with { To = to };
            else bottlenecks.Add(new FlowBottleneck(slowest, seen, to));
        }
        return new FlowPlan { Items = items, Stations = n, Settings = settings, Bottlenecks = bottlenecks, Per = per, End = end };
    }

    public static IEnumerable<string> Problems(Flow f)
    {
        if (f.Stations.Count < 2)
        {
            yield return "a flow needs \"stations\": where items come from, then each step they go through ([{ \"name\": \"Orders\", \"every\": 2 }, { \"name\": \"Packing\", \"seconds\": 3 }]).";
            yield break;
        }
        if (f.Stations.Count > 7) yield return $"{f.Stations.Count} stations are too many to see clearly: 7 at most (the first is where items come from).";
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (s, k) in f.Stations.Select((s, k) => (s, k)))
        {
            string which = $"station {k + 1}" + (s.Name is { Length: > 0 } n ? $" (\"{n}\")" : "");
            if (string.IsNullOrWhiteSpace(s.Name)) yield return $"{which} needs a \"name\".";
            else if (!names.Add(s.Name)) yield return $"{which}: two stations are called \"{s.Name}\"; changes find a station by its name.";
            if (k == 0)
            {
                if (s.Every is not { } every || every is < 0.2 or > 60) yield return $"{which} is where items come from: \"every\" is the seconds between them, 0.2 to 60.";
                if (s.Seconds is not null || s.Workers is not null) yield return $"{which} is where items come from: it takes \"every\", not \"seconds\" or \"workers\".";
            }
            else
            {
                if (s.Seconds is not { } seconds || seconds is < 0.1 or > 120) yield return $"{which} needs \"seconds\": how long each item takes there, 0.1 to 120.";
                if (s.Every is not null) yield return $"{which}: only the first station takes \"every\".";
                if (s.Workers is { } w && w is < 1 or > 6) yield return $"{which}: \"workers\" is 1 to 6.";
            }
            if (s.Colour is { } colour && Colour.Parse(colour) is null) yield return $"{which}: \"{colour}\" is not a colour like \"#2E7D5B\".";
        }
        if (f.Items is { } items && items is < 1 or > 200) yield return "\"items\" is 1 to 200.";
        if (f.Clock is { } clock && !Clocks.Contains(clock, StringComparer.OrdinalIgnoreCase)) yield return "\"clock\" is what one second of the video stands for: \"second\", \"minute\" or \"hour\".";
        if (f.Colour is { } c && Colour.Parse(c) is null) yield return $"\"colour\": \"{c}\" is not a colour like \"#F2A93B\".";
        foreach (var (ch, j) in f.Changes.Select((ch, j) => (ch, j)))
        {
            string which = $"change {j + 1}";
            int k = f.Stations.FindIndex(s => string.Equals(s.Name, ch.Station, StringComparison.OrdinalIgnoreCase));
            if (ch.At is null) yield return $"{which} needs \"at\": seconds or a word of the narration.";
            if (k < 0) { yield return $"{which}: \"station\" names one of the stations ({string.Join(", ", f.Stations.Select(s => s.Name))})."; continue; }
            if (ch.Workers is null && ch.Seconds is null && ch.Every is null) yield return $"{which} changes nothing: give \"workers\", \"seconds\" or, for the first station, \"every\".";
            if (k == 0 && (ch.Workers is not null || ch.Seconds is not null)) yield return $"{which}: the first station changes only \"every\".";
            if (k > 0 && ch.Every is not null) yield return $"{which}: only the first station takes \"every\".";
            if (ch.Workers is { } w && w is < 1 or > 6) yield return $"{which}: \"workers\" is 1 to 6.";
            if (ch.Seconds is { } sec && sec is < 0.1 or > 120) yield return $"{which}: \"seconds\" is 0.1 to 120.";
            if (ch.Every is { } ev && ev is < 0.2 or > 60) yield return $"{which}: \"every\" is 0.2 to 60.";
        }
    }
}
