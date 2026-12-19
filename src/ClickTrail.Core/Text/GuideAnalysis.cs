using System.Globalization;
using System.Text;
using ClickTrail.Core.Model;

namespace ClickTrail.Core.Text;

/// <summary>Numbers about a guide: how long it took, the time between steps, and which programs were used.</summary>
public sealed record GuideStats(int Steps, int Notes, int Screenshots, int Hidden, TimeSpan Duration, TimeSpan AverageStep, TimeSpan LongestStep,
    int LongestStepNumber, IReadOnlyList<(string Program, int Steps, TimeSpan Time)> Programs, IReadOnlyList<(string Kind, int Count)> Kinds)
{
    public static GuideStats Of(RecordingSession session)
    {
        var actions = session.Steps.Where(s => !s.IsNote).OrderBy(s => s.Elapsed).ToList();
        var gaps = new List<(RecordedStep Step, TimeSpan Time)>();
        for (int i = 0; i < actions.Count; i++)
        {
            var next = i + 1 < actions.Count ? actions[i + 1].Elapsed : (session.EndedAt is { } end ? end - session.StartedAt : actions[i].Elapsed);
            var gap = next - actions[i].Elapsed;
            gaps.Add((actions[i], gap < TimeSpan.Zero ? TimeSpan.Zero : gap));
        }
        var duration = session.EndedAt is { } e && e > session.StartedAt ? e - session.StartedAt
            : actions.Count > 0 ? actions[^1].Elapsed : TimeSpan.Zero;
        var longest = gaps.OrderByDescending(g => g.Time).FirstOrDefault();
        var programs = gaps.GroupBy(g => g.Step.ApplicationName ?? g.Step.ProcessName ?? "(unknown program)")
            .Select(g => (g.Key, g.Count(), TimeSpan.FromTicks(g.Sum(x => x.Time.Ticks))))
            .OrderByDescending(p => p.Item3).ThenByDescending(p => p.Item2).ToList();
        var kinds = actions.GroupBy(s => Kind(s.Action)).Select(g => (g.Key, g.Count())).OrderByDescending(k => k.Item2).ToList();
        return new GuideStats(actions.Count, session.Steps.Count - actions.Count, session.Steps.Count(s => s.HasScreenshot),
            session.Steps.Sum(s => s.RedactedAreas), duration,
            gaps.Count == 0 ? TimeSpan.Zero : TimeSpan.FromTicks((long)gaps.Average(g => g.Time.Ticks)),
            longest.Time, longest.Step?.Number ?? 0, programs, kinds);
    }

    private static string Kind(ActionKind k) => k switch
    {
        ActionKind.LeftClick or ActionKind.RightClick or ActionKind.MiddleClick => "clicks",
        ActionKind.DoubleClick => "double-clicks",
        ActionKind.Drag => "drags",
        ActionKind.MouseWheel => "scrolls",
        ActionKind.KeyPress => "keyboard shortcuts",
        ActionKind.Comment => "comments",
        _ => "other",
    };

    public static string Time(TimeSpan t) => t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture)
        : t.TotalMinutes >= 1 ? $"{(int)t.TotalMinutes} min {t.Seconds} s" : $"{t.TotalSeconds:0.#} s";

    public string Report()
    {
        var sb = new StringBuilder();
        sb.Append(Steps).Append(Steps == 1 ? " step" : " steps");
        if (Notes > 0) sb.Append(" and ").Append(Notes).Append(Notes == 1 ? " note" : " notes");
        sb.Append(" in ").Append(Time(Duration)).Append(".\n");
        if (Steps > 0)
        {
            sb.Append("Average time per step: ").Append(Time(AverageStep)).Append(". Longest: step ").Append(LongestStepNumber)
              .Append(" (").Append(Time(LongestStep)).Append(").\n");
            sb.Append("Screenshots: ").Append(Screenshots).Append(Hidden > 0 ? $", with {Hidden} hidden areas" : "").Append(".\n");
            sb.Append("Actions: ").Append(string.Join(", ", Kinds.Select(k => $"{k.Count} {k.Kind}"))).Append(".\n\n");
            sb.Append("Time by program:\n");
            foreach (var (program, steps, time) in Programs)
                sb.Append("  ").Append(program).Append(": ").Append(steps).Append(steps == 1 ? " step, " : " steps, ").Append(Time(time)).Append('\n');
        }
        return sb.ToString().TrimEnd();
    }
}

/// <summary>
/// What changed between two recordings of the same process: steps matched by what was done (action, element,
/// program), using the longest common sequence, so inserted, removed and changed steps stand out.
/// </summary>
public static class GuideCompare
{
    public enum ChangeKind { Same, Added, Removed, Changed }

    public sealed record Change(ChangeKind Kind, RecordedStep? Before, RecordedStep? After);

    private static string Key(RecordedStep s) =>
        string.Join("|", s.Action, (s.TargetName ?? "").Trim().ToLowerInvariant(), (s.ApplicationName ?? s.ProcessName ?? "").Trim().ToLowerInvariant(),
            s.Action == ActionKind.KeyPress ? s.KeyChord : "", s.IsNote ? s.Description.Trim().ToLowerInvariant() : "");

    public static IReadOnlyList<Change> Compare(RecordingSession before, RecordingSession after)
    {
        var a = before.Steps.ToList();
        var b = after.Steps.ToList();
        int n = Math.Min(a.Count, 5000), m = Math.Min(b.Count, 5000);
        // Each step's key made once and numbered, so the table compares numbers, not texts made again each time.
        var ids = new Dictionary<string, int>(StringComparer.Ordinal);
        int Id(RecordedStep s) { var k = Key(s); if (!ids.TryGetValue(k, out var id)) ids[k] = id = ids.Count; return id; }
        var ka = a.Take(n).Select(Id).ToArray();
        var kb = b.Take(m).Select(Id).ToArray();
        // Steps the same at the start and the end are matched directly: two versions of a guide mostly agree, and
        // the table (rows times columns) is then only as large as the part that differs.
        int head = 0;
        while (head < n && head < m && ka[head] == kb[head]) head++;
        int tail = 0;
        while (tail < n - head && tail < m - head && ka[n - 1 - tail] == kb[m - 1 - tail]) tail++;
        int rows = n - head - tail, cols = m - head - tail;
        var lcs = new int[rows + 1, cols + 1];
        for (int i = rows - 1; i >= 0; i--)
        for (int j = cols - 1; j >= 0; j--)
            lcs[i, j] = ka[head + i] == kb[head + j] ? lcs[i + 1, j + 1] + 1 : Math.Max(lcs[i + 1, j], lcs[i, j + 1]);

        var raw = new List<Change>();
        for (int i = 0; i < head; i++) raw.Add(new Change(ChangeKind.Same, a[i], b[i]));
        int x = 0, y = 0;
        while (x < rows && y < cols)
        {
            if (ka[head + x] == kb[head + y]) { raw.Add(new Change(ChangeKind.Same, a[head + x++], b[head + y++])); }
            else if (lcs[x + 1, y] >= lcs[x, y + 1]) raw.Add(new Change(ChangeKind.Removed, a[head + x++], null));
            else raw.Add(new Change(ChangeKind.Added, null, b[head + y++]));
        }
        while (x < rows) raw.Add(new Change(ChangeKind.Removed, a[head + x++], null));
        while (y < cols) raw.Add(new Change(ChangeKind.Added, null, b[head + y++]));
        for (int i = tail; i > 0; i--) raw.Add(new Change(ChangeKind.Same, a[n - i], b[m - i]));

        // Between two matching steps, a removed and an added step that are alike (same action and program, shared
        // words in the element's name) are one changed step: a renamed button, another choice in the same place.
        var result = new List<Change>();
        int k = 0;
        while (k < raw.Count)
        {
            if (raw[k].Kind == ChangeKind.Same) { result.Add(raw[k++]); continue; }
            var removed = new List<RecordedStep>();
            var added = new List<RecordedStep>();
            for (; k < raw.Count && raw[k].Kind != ChangeKind.Same; k++)
            {
                if (raw[k].Kind == ChangeKind.Removed) removed.Add(raw[k].Before!);
                else added.Add(raw[k].After!);
            }
            var pairs = new Dictionary<RecordedStep, RecordedStep>();
            foreach (var add in added)
            {
                var best = removed.Where(r => !pairs.ContainsKey(r) && Alike(r, add))
                    .Select(r => (Step: r, Score: SharedWords(r, add))).OrderByDescending(x => x.Score).FirstOrDefault();
                if (best.Step is not null && (best.Score > 0 || (removed.Count == 1 && added.Count == 1))) pairs[best.Step] = add;
            }
            foreach (var r in removed)
                result.Add(pairs.TryGetValue(r, out var match) ? new Change(ChangeKind.Changed, r, match) : new Change(ChangeKind.Removed, r, null));
            foreach (var add in added.Where(x => !pairs.ContainsValue(x)))
                result.Add(new Change(ChangeKind.Added, null, add));
        }
        return result;
    }

    private static bool Alike(RecordedStep a, RecordedStep b) =>
        a.Action == b.Action && string.Equals(a.ApplicationName ?? a.ProcessName, b.ApplicationName ?? b.ProcessName, StringComparison.OrdinalIgnoreCase);

    private static int SharedWords(RecordedStep a, RecordedStep b)
    {
        static HashSet<string> Words(RecordedStep s) => (s.TargetName ?? s.Description ?? "")
            .Split(new[] { ' ', '-', '_', '.', ',', '(', ')', '“', '”', '"' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(w => w.ToLowerInvariant()).ToHashSet();
        var wa = Words(a);
        wa.IntersectWith(Words(b));
        return wa.Count;
    }

    public static string Report(RecordingSession before, RecordingSession after)
    {
        var changes = Compare(before, after);
        int added = changes.Count(c => c.Kind == ChangeKind.Added), removed = changes.Count(c => c.Kind == ChangeKind.Removed),
            changed = changes.Count(c => c.Kind == ChangeKind.Changed);
        var sb = new StringBuilder();
        sb.Append("Comparing \"").Append(before.DisplayTitle).Append("\" (").Append(before.Steps.Count).Append(" steps) with \"")
          .Append(after.DisplayTitle).Append("\" (").Append(after.Steps.Count).Append(" steps).\n");
        if (added + removed + changed == 0) return sb.Append("The steps are the same.").ToString();
        sb.Append(changed).Append(" changed, ").Append(added).Append(" added, ").Append(removed).Append(" removed.\n\n");
        foreach (var c in changes)
        {
            switch (c.Kind)
            {
                case ChangeKind.Same: sb.Append("  = ").Append(c.After!.Number).Append(". ").Append(StepText.Heading(c.After)).Append('\n'); break;
                case ChangeKind.Added: sb.Append("  + ").Append(c.After!.Number).Append(". ").Append(StepText.Heading(c.After)).Append("   (new)\n"); break;
                case ChangeKind.Removed: sb.Append("  - ").Append(StepText.Heading(c.Before!)).Append("   (was step ").Append(c.Before!.Number).Append(", no longer done)\n"); break;
                default:
                    sb.Append("  ~ ").Append(c.After!.Number).Append(". ").Append(StepText.Heading(c.After)).Append("   (was: ")
                      .Append(StepText.Heading(c.Before!)).Append(")\n");
                    break;
            }
        }
        return sb.ToString().TrimEnd();
    }
}
