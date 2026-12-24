using System.Globalization;
using System.Text;
using ClickTrail.Core.Model;
using static ClickTrail.Core.Text.AppWords;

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
        var programs = gaps.GroupBy(g => g.Step.ApplicationName ?? g.Step.ProcessName ?? T("(unknown program)"))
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
        ActionKind.TypeText => "typed texts",
        ActionKind.Comment => "comments",
        _ => "other",
    };

    public static string Time(TimeSpan t) => t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture)
        : t.TotalMinutes >= 1 ? T($"{(int)t.TotalMinutes} min {t.Seconds} s") : T($"{t.TotalSeconds:0.#} s");

    /// <summary>"1 click", "3 clicks": a number of one of the kinds above.</summary>
    private static string Counted(string kind, int count) => kind switch
    {
        "clicks" => T(count, "1 click", $"{count} clicks"),
        "double-clicks" => T(count, "1 double-click", $"{count} double-clicks"),
        "drags" => T(count, "1 drag", $"{count} drags"),
        "scrolls" => T(count, "1 scroll", $"{count} scrolls"),
        "keyboard shortcuts" => T(count, "1 keyboard shortcut", $"{count} keyboard shortcuts"),
        "typed texts" => T(count, "1 typed text", $"{count} typed texts"),
        "comments" => T(count, "1 comment", $"{count} comments"),
        _ => T(count, "1 other action", $"{count} other actions"),
    };

    internal static string StepsText(int steps) => T(steps, "1 step", $"{steps} steps");

    public string Report()
    {
        var sb = new StringBuilder();
        sb.Append(Notes > 0 ? T($"{StepsText(Steps)} and {T(Notes, "1 note", $"{Notes} notes")} in {Time(Duration)}.") : T($"{StepsText(Steps)} in {Time(Duration)}.")).Append('\n');
        if (Steps > 0)
        {
            sb.Append(T($"Average time per step: {Time(AverageStep)}. Longest: step {LongestStepNumber} ({Time(LongestStep)}).")).Append('\n');
            sb.Append(Hidden > 0 ? T(Hidden, $"Screenshots: {Screenshots}, with 1 hidden area.", $"Screenshots: {Screenshots}, with {Hidden} hidden areas.") : T($"Screenshots: {Screenshots}.")).Append('\n');
            sb.Append(T($"Actions: {string.Join(", ", Kinds.Select(k => Counted(k.Kind, k.Count)))}.")).Append("\n\n");
            sb.Append(T("Time by program:")).Append('\n');
            foreach (var (program, steps, time) in Programs) sb.Append($"  {program}: {StepsText(steps)}, {Time(time)}\n");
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
            s.Action == ActionKind.KeyPress ? s.KeyChord : s.Action == ActionKind.TypeText ? s.Kept?.Text : "", s.IsNote ? s.Description.Trim().ToLowerInvariant() : "");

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
            .Split(new[] { ' ', '\u00A0', '-', '_', '.', ',', '(', ')', '“', '”', '„', '«', '»', '"' }, StringSplitOptions.RemoveEmptyEntries)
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
        sb.Append(T($"Comparing \"{before.DisplayTitle}\" ({GuideStats.StepsText(before.Steps.Count)}) with \"{after.DisplayTitle}\" ({GuideStats.StepsText(after.Steps.Count)}).")).Append('\n');
        if (added + removed + changed == 0) return sb.Append(T("The steps are the same.")).ToString();
        sb.Append(T($"{changed} changed, {added} added, {removed} removed.")).Append("\n\n");
        foreach (var c in changes)
            sb.Append(c.Kind switch
            {
                ChangeKind.Same => $"  = {c.After!.Number}. {StepText.Heading(c.After)}",
                ChangeKind.Added => $"  + {c.After!.Number}. {StepText.Heading(c.After)}   " + T("(new)"),
                ChangeKind.Removed => $"  - {StepText.Heading(c.Before!)}   " + T($"(was step {c.Before!.Number}, no longer done)"),
                _ => $"  ~ {c.After!.Number}. {StepText.Heading(c.After)}   " + T($"(was: {StepText.Heading(c.Before!)})"),
            }).Append('\n');
        return sb.ToString().TrimEnd();
    }
}
