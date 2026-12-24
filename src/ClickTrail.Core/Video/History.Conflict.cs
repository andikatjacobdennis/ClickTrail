using System.Text.Json.Serialization;

namespace ClickTrail.Core.Video;

/// <summary>A file in which both sides of a merge changed the same lines, and what was made of them.</summary>
public sealed class HistoryConflict
{
    public string File { get; set; } = "";
    public string? Language { get; set; }
    /// <summary>The lines over the conflict, and those under it.</summary>
    [JsonConverter(typeof(LinesConverter))] public List<string> Before { get; set; } = new();
    [JsonConverter(typeof(LinesConverter))] public List<string> After { get; set; } = new();
    [JsonConverter(typeof(LinesConverter))] public List<string> Ours { get; set; } = new();
    [JsonConverter(typeof(LinesConverter))] public List<string> Theirs { get; set; } = new();
    /// <summary>The two branches' names: the one you are on, and the one that is merged.</summary>
    public string OursName { get; set; } = "main";
    public string TheirsName { get; set; } = "feature";
    /// <summary>"ours", "theirs", "both" (yours first), or lines of your own that take the place of both.</summary>
    [JsonConverter(typeof(LinesConverter))] public List<string> Result { get; set; } = new();
    /// <summary>The number of the first of the lines, when they are not from the top of the file.</summary>
    public int? FirstLineNumber { get; set; }
    public Moment? OursAt { get; set; }
    public Moment? TheirsAt { get; set; }
    public Moment? ResultAt { get; set; }
}

public sealed partial class HistoryFamily
{
    private const int MostConflictLines = 20;

    /// <summary>Which side is kept, or null for lines of its own.</summary>
    private static string? Chosen(HistoryConflict c) => c.Result is [var one] && one.Trim().ToLowerInvariant() is "ours" or "theirs" or "both" ? c.Result[0].Trim().ToLowerInvariant() : null;

    /// <summary>The lines that are left where the conflict was.</summary>
    internal static IReadOnlyList<string> Resolved(HistoryConflict c) => Chosen(c) switch
    {
        "ours" => c.Ours, "theirs" => c.Theirs, "both" => c.Ours.Concat(c.Theirs).ToList(), _ => c.Result,
    };

    private static IEnumerable<string> ConflictProblems(HistoryConflict c)
    {
        if (c.Ours.Count == 0 && c.Theirs.Count == 0) { yield return "\"conflict\" needs the lines of both sides: \"ours\": [\"let limit = 10\"], \"theirs\": [\"let limit = 20\"] (one of them may be empty, when that side deleted them)."; yield break; }
        if (string.IsNullOrWhiteSpace(c.File)) yield return "\"conflict\" needs \"file\", the name of the file.";
        if (c.Ours.SequenceEqual(c.Theirs)) yield return "\"conflict\": both sides have the same lines, so there is no conflict.";
        if (c.Result.Count == 0) yield return "\"conflict\" needs \"result\": \"ours\", \"theirs\", \"both\", or the lines that take their place.";
        int lines = c.Before.Count + c.Ours.Count + c.Theirs.Count + c.After.Count + 3, after = c.Before.Count + Resolved(c).Count + c.After.Count;
        if (Math.Max(lines, after) > MostConflictLines) yield return $"\"conflict\" has {Math.Max(lines, after)} lines with its markers: keep to {MostConflictLines} (fewer lines before and after).";
        int longest = c.Before.Concat(c.Ours).Concat(c.Theirs).Concat(c.After).Concat(Resolved(c)).Select(l => l.Length).DefaultIfEmpty(0).Max();
        if (longest > 74) yield return $"\"conflict\" has a line of {longest} letters: at most 74 can be read.";
        if (c.FirstLineNumber is < 1 or > 99000) yield return "\"conflict\": \"firstLineNumber\" is the number of the first line shown, from 1.";
    }

    private static string DescribeConflict(HistoryConflict c) =>
        $"The file {c.File} with a merge conflict: {c.OursName} has “{string.Join(" / ", c.Ours.Select(l => l.Trim()))}”, {c.TheirsName} has “{string.Join(" / ", c.Theirs.Select(l => l.Trim()))}”. "
        + (Chosen(c) switch { "ours" => $"The lines of {c.OursName} are kept.", "theirs" => $"The lines of {c.TheirsName} are kept.", "both" => "Both are kept, one after the other.", _ => $"In their place comes “{string.Join(" / ", c.Result.Select(l => l.Trim()))}”." });

    private static ScenePlan PlanConflict(HistoryConflict c, PlanInput input)
    {
        bool tall = input.Tall;
        var left = Resolved(c);
        string? chosen = Chosen(c);
        // The markers are as the program writes them: HEAD is the branch you are on.
        List<(string Text, string Side)> rows = c.Before.Select(l => (l, "")).Append(("<<<<<<< HEAD", "mark")).Concat(c.Ours.Select(l => (l, "ours"))).Append(("=======", "mark"))
            .Concat(c.Theirs.Select(l => (l, "theirs"))).Append((">>>>>>> " + c.TheirsName, "mark")).Concat(c.After.Select(l => (l, ""))).ToList();
        int after = c.Before.Count + left.Count + c.After.Count, most = Math.Max(rows.Count, after), longest = Math.Max(rows.Max(r => r.Text.Length), left.Select(l => l.Length).DefaultIfEmpty(0).Max());
        double noteHigh = tall ? 104 : 76;
        int number = c.FirstLineNumber ?? 1;
        double before = Listing.Before(number + most - 1, false), tags = tall ? 78 : 0;
        // In a wide frame the names of the sides stand beside their lines, so the code keeps clear of them; in an upright one over the window.
        string yours = $"yours: {Cut(c.OursName, 32)}", other = $"theirs: {Cut(c.TheirsName, 32)}";
        string says = chosen switch { "ours" => $"kept: {Cut(c.OursName, 32)}", "theirs" => $"kept: {Cut(c.TheirsName, 32)}", "both" => "kept: both", _ => "written by hand" };
        double tagW = tall ? 430 : Math.Clamp(new[] { FigureKit.WidthOf(yours, 23), FigureKit.WidthOf(other, 23), FigureKit.WidthOf(says, 23) + 34 }.Max() * 1.06 + 32, 300, 460);
        double w = tall ? 900 : Math.Clamp((longest + before) * 28 * FigureKit.CodeLetter + 60 + tagW + 30, 1150, 1600);
        double size = tall ? Math.Min(Listing.Fit(w, 34, longest, before), (1060 - tags - noteHigh - 76) / (most * FigureKit.CodeLine)) : Listing.Fit(w - tagW - 20, 28, longest, before);
        double room = most * size * FigureKit.CodeLine + 42 + 34;
        var sheet = new FigureSheet(w, tags + room + noteHigh);
        var panel = new Listing(sheet, 0, tags, w, room, c.Language, c.File, size, most, longest, before, false);
        var lines = new List<Figure>();
        for (int k = 0; k < rows.Count; k++)
        {
            var f = panel.Line(k, rows[k].Text, rows[k].Side == "" ? $"line {k + 1}" : $"{rows[k].Side} {rows.Take(k + 1).Count(r => r.Side == rows[k].Side)}");
            if (rows[k].Side == "mark") (f.Language, f.Ink) = ("", "#FBBF24");
            lines.Add(f);
        }
        var numbers = Enumerable.Range(0, most).Select(k => panel.Number(k, number + k)).ToList();
        int first = c.Before.Count, oursFrom = first + 1, middle = oursFrom + c.Ours.Count, theirsFrom = middle + 1, last = theirsFrom + c.Theirs.Count;
        double L(int row) => panel.Y(row);

        // Each side has a tint, a bar at its left and its name.
        (Figure Band, Figure Bar, Figure Tag) Side(string which, string words, int from, int count, string colour, double tagX)
        {
            // A side that has no lines is a thin line of its colour.
            double top = L(from) - panel.High / 2, high = count == 0 ? 4 : count * panel.High;
            var band = panel.Tint(from, count == 0 ? 4 / panel.High : count, colour, 0.08, which + " tint");
            var bar = sheet.Area(0, top, 8, high, "", colour, "none").On(panel.Window);
            (bar.Corner, bar.Layer) = (0, 1);
            var tag = tall ? sheet.Box(tagX, tags / 2 - 6, tagW, 54, words, colour + "-soft", colour, "ink", 28) : sheet.Box(w - 20 - tagW / 2, top + Math.Max(high, panel.High) / 2, tagW, 40, words, colour, "none", "on-" + colour, 23);
            (tag.Shape, tag.Font, tag.Layer, tag.Name, tag.Pad) = ("pill", "semibold", 4, which + " name", 14);
            if (!tall) tag.On(panel.Window);
            return (band, bar, tag);
        }
        var ours = Side("ours", yours, oursFrom, c.Ours.Count, "info", 225);
        var theirs = Side("theirs", other, theirsFrom, c.Theirs.Count, "violet", w - 225);
        var note = sheet.Label(w / 2, tags + room + noteHigh / 2 + 6, w - 30, "", 30, "soft", "center", "regular", tall ? 2 : 1);
        note.Name = "note";

        var steps = input.Steps(new[] { c.OursAt, c.TheirsAt, c.ResultAt }, new[] { 1.0, 1.0, 2.6 }, start: 1.0, gap: 1.6);
        void Lit((Figure Band, Figure Bar, Figure Tag) side, IEnumerable<int> dim, double from, double until)
        {
            side.Band.Fade(from, 0.17, 0.3).Fade(until, 0.08, 0.3);
            side.Tag.Pulse(from, 1.08);
            foreach (int k in dim) lines[k].Fade(from, 0.62, 0.3).Fade(until, 1, 0.3);
        }
        void Note(double at, string says) { if (note.LastText.Length > 0) note.Say(at - 0.2, "", 0.18); note.Say(at, says, 0.25); }
        Lit(ours, Enumerable.Range(theirsFrom, c.Theirs.Count), steps[0], steps[1] - 0.3);
        Note(steps[0], $"Over the line: what {Cut(c.OursName, 32)}, the branch you are on, has");
        Lit(theirs, Enumerable.Range(oursFrom, c.Ours.Count), steps[1], steps[2] - 0.3);
        Note(steps[1], $"Under it: what {Cut(c.TheirsName, 32)}, the branch that comes in, has");

        // The markers and what is not kept go; what is kept closes up; lines of one's own are typed in their place.
        double t = steps[2], close = t + 0.55, end = close + 0.6;
        var (kept, dropped) = (new List<int>(), new List<int> { first, middle, last });
        (chosen is "ours" or "both" ? kept : dropped).AddRange(Enumerable.Range(oursFrom, c.Ours.Count));
        (chosen is "theirs" or "both" ? kept : dropped).AddRange(Enumerable.Range(theirsFrom, c.Theirs.Count));
        foreach (int k in dropped) lines[k].Hide(t, 0.35);
        foreach (var side in new[] { ours, theirs }) { side.Band.Hide(t, 0.35); side.Bar.Hide(t, 0.35); side.Tag.Hide(t, 0.35); }
        for (int k = 0; k < kept.Count; k++) lines[kept[k]].Move(close, y: L(first + k), seconds: 0.45);
        for (int k = 0; k < c.After.Count; k++) lines[last + 1 + k].Move(close, y: L(first + left.Count + k), seconds: 0.45);
        for (int k = after; k < rows.Count; k++) numbers[k].Hide(close, 0.3);
        for (int k = rows.Count; k < after; k++) numbers[k].Show(close);
        var keys = new List<double>();
        if (chosen is null)
        {
            double at = close + 0.5;
            for (int k = 0; k < c.Result.Count; k++)
            {
                string text = c.Result[k];
                double takes = Math.Clamp(text.Trim().Length * 0.05, 0.15, 1.6);
                panel.Line(first + k, text, $"own {k + 1}").Show(at, "type", takes);
                for (int n = 0; n < text.Trim().Length; n++) keys.Add(at + takes * n / Math.Max(1, text.Trim().Length));
                at += takes + 0.12;
            }
            end = at + 0.3;
        }
        if (left.Count > 0) panel.Tint(first, left.Count, "good", 0.17, "result tint").Show(close + 0.35);
        double y = tall ? tags / 2 - 6 : L(first) + Math.Max(0, left.Count - 1) * panel.High / 2;
        var result = tall ? sheet.Box(w / 2, y, 430, 54, says, "good-soft", "good", "ink", 28) : sheet.Box(w - 20 - tagW / 2, y, tagW, 40, says, "good", "none", "on-good", 23).On(panel.Window);
        (result.Shape, result.Font, result.Layer, result.Name, result.Icon, result.IconSize) = ("pill", "semibold", 4, "result name", "tick", tall ? 28 : 24);
        result.Show(close + 0.4, "pop");
        Note(steps[2], "One version is left, without the markers: then git add, and git commit");
        return new FigurePlan(sheet) { Steps = steps, Keys = keys, End = end + 0.4, Sounds = new[] { (close + 0.4, "ding") } };
    }
}
