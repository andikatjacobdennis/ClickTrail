using System.Globalization;
using System.Text.Json.Serialization;

namespace ClickTrail.Core.Video;

/// <summary>A pull request: a branch someone asks to merge, looked over by others and by checks.</summary>
public sealed class HistoryRequest
{
    public string Title { get; set; } = "";
    [JsonConverter(typeof(TextConverter))] public string? Number { get; set; }
    public string? By { get; set; }
    public string From { get; set; } = "feature";
    public string To { get; set; } = "main";
    [JsonConverter(typeof(FilesConverter<HistoryChangedFile>))] public List<HistoryChangedFile> Files { get; set; } = new();
    /// <summary>The part of the change that is looked at.</summary>
    public HistoryChange? Change { get; set; }
    public List<HistoryComment> Comments { get; set; } = new();
    public List<HistoryCheck> Checks { get; set; } = new();
    /// <summary>It is merged when every check passes; false leaves it open.</summary>
    public bool? Merge { get; set; }
    public Moment? FilesAt { get; set; }
    public Moment? ChangeAt { get; set; }
    public Moment? ChecksAt { get; set; }
    public Moment? MergeAt { get; set; }
}

public sealed class HistoryChangedFile : INamed
{
    public string Name { get; set; } = "";
    /// <summary>How many lines were added and taken out; counted from the change when it shows this file.</summary>
    public int? Added { get; set; }
    public int? Removed { get; set; }
}

public sealed class HistoryChange
{
    /// <summary>The file it is in; the first of the files without it.</summary>
    public string? File { get; set; }
    public string? Language { get; set; }
    /// <summary>Each line starts with "+ " (added), "- " (taken out) or two spaces (as it was).</summary>
    [JsonConverter(typeof(LinesConverter))] public List<string> Lines { get; set; } = new();
    /// <summary>The number of the first of them in the file as it becomes, when they are not from its top.</summary>
    public int? FirstLineNumber { get; set; }
}

public sealed class HistoryComment
{
    public Moment? At { get; set; }
    public string By { get; set; } = "Reviewer";
    /// <summary>The line of the change it is about, from 1; the last one that was added without it.</summary>
    public int? Line { get; set; }
    public string Text { get; set; } = "";
    public string? Answer { get; set; }
    public string? AnswerBy { get; set; }
    public Moment? AnswerAt { get; set; }
}

public sealed class HistoryCheck
{
    public string Name { get; set; } = "";
    /// <summary>"pass" or "fail".</summary>
    public string Result { get; set; } = "pass";
    /// <summary>How long it runs in the picture.</summary>
    public double? Seconds { get; set; }
    [JsonIgnore] internal bool Passes => !Result.Trim().StartsWith("fail", StringComparison.OrdinalIgnoreCase);
}

public sealed partial class HistoryFamily
{
    private static (char Sign, string Text) Changed(string line) => line.Length == 0 ? (' ', "") : line[0] is '+' or '-' ? (line[0], line.Length > 1 && line[1] == ' ' ? line[2..] : line[1..]) : (' ', line.StartsWith("  ", StringComparison.Ordinal) ? line[2..] : line);

    /// <summary>The files with their counts: those of the file that is shown are counted when they are not given.</summary>
    internal static IReadOnlyList<(string Name, int Added, int Removed)> Counted(HistoryRequest r)
    {
        var made = new List<(string, int, int)>();
        string? shown = r.Change?.File ?? r.Files.FirstOrDefault()?.Name;
        int plus = r.Change?.Lines.Count(l => l.StartsWith('+')) ?? 0, minus = r.Change?.Lines.Count(l => l.StartsWith('-')) ?? 0;
        foreach (var f in r.Files) made.Add((f.Name, f.Added ?? (f.Name == shown ? plus : 0), f.Removed ?? (f.Name == shown ? minus : 0)));
        if (r.Change is not null && shown is not null && r.Files.All(f => f.Name != shown)) made.Insert(0, (shown, plus, minus));
        return made;
    }

    private static IEnumerable<string> RequestProblems(HistoryRequest r)
    {
        if (string.IsNullOrWhiteSpace(r.Title)) yield return "\"request\" needs a \"title\".";
        if (r.Title.Length > 90) yield return $"\"request\": the title has {r.Title.Length} letters: at most 90.";
        if (r.From == r.To) yield return $"\"request\" asks to merge \"{r.From}\" into itself: \"from\" is the branch with the change, \"to\" the one it goes into.";
        var files = Counted(r);
        if (files.Count == 0) yield return "\"request\" needs \"files\": [{ \"name\": \"menu.js\", \"added\": 12, \"removed\": 3 }] (or a \"change\" with its \"file\").";
        if (files.Count > 6) yield return $"\"request\" has {files.Count} files: keep to 6.";
        if (files.Any(f => string.IsNullOrWhiteSpace(f.Name))) yield return "\"request\": each of \"files\" needs its \"name\".";
        if (files.FirstOrDefault(f => f.Added < 0 || f.Removed < 0) is { Name: not null } below) yield return $"\"request\": {below.Name} cannot have fewer than 0 lines added or taken out.";
        // "+0 −0" for a file nobody counted would be made up.
        foreach (var f in files.Where(f => f is { Added: 0, Removed: 0 } && !string.IsNullOrWhiteSpace(f.Name)).Take(2)) yield return $"\"request\": say how many lines changed in {f.Name}: {{ \"name\": \"{f.Name}\", \"added\": 12, \"removed\": 3 }}.";
        if (r.Change is { } change)
        {
            if (change.Lines.Count == 0) yield return "\"request\": \"change\" needs its \"lines\": [\"  let a = 1\", \"- let b = 2\", \"+ let b = 3\"].";
            else if (change.Lines.All(l => Changed(l).Sign == ' ')) yield return "\"request\": \"change\" shows no change: a line that was added starts with \"+ \", one that was taken out with \"- \".";
            if (change.Lines.Count > 14) yield return $"\"request\": \"change\" has {change.Lines.Count} lines: keep to 14.";
            if (change.Lines.FirstOrDefault(l => l.Length > 82) is { } wide) yield return $"\"request\": \"change\" has a line of {wide.Length} letters: at most 82.";
            if (change.FirstLineNumber is < 1 or > 99000) yield return "\"request\": \"firstLineNumber\" is the number of the first line of \"change\", from 1.";
            // What is shown of a file cannot be more than what is said to have changed in it.
            string? name = change.File ?? r.Files.FirstOrDefault()?.Name;
            int plus = change.Lines.Count(l => l.StartsWith('+')), minus = change.Lines.Count(l => l.StartsWith('-'));
            if (files.FirstOrDefault(f => f.Name == name) is { Name: not null } said && (said.Added < plus || said.Removed < minus))
                yield return $"\"request\": {name} is said to have {said.Added} lines added and {said.Removed} taken out, but \"change\" shows {plus} and {minus}.";
        }
        if (r.Comments.Count > 5) yield return $"\"request\" has {r.Comments.Count} comments: keep to 5.";
        for (int k = 0; k < r.Comments.Count; k++)
        {
            var c = r.Comments[k];
            if (string.IsNullOrWhiteSpace(c.Text)) yield return $"\"request\": comment {k + 1} has no \"text\".";
            if (c.Text.Length > 170 || (c.Answer?.Length ?? 0) > 170) yield return $"\"request\": comment {k + 1} is too long to be read: at most 170 letters, and as many for its answer.";
            if (r.Change is null) yield return $"\"request\": comment {k + 1} is about a line, so it needs a \"change\" with the lines.";
            else if (c.Line is { } line && (line < 1 || line > r.Change.Lines.Count)) yield return $"\"request\": comment {k + 1} is about line {line}, but the change has {r.Change.Lines.Count}.";
        }
        if (r.Checks.Count > 5) yield return $"\"request\" has {r.Checks.Count} checks: keep to 5.";
        foreach (var c in r.Checks)
        {
            if (string.IsNullOrWhiteSpace(c.Name)) yield return "\"request\": each of \"checks\" needs its \"name\".";
            if (c.Result.Trim().ToLowerInvariant() is not ("pass" or "passes" or "passed" or "fail" or "fails" or "failed")) yield return $"\"request\": the check \"{c.Name}\" has the \"result\" \"{c.Result}\": write \"pass\" or \"fail\".";
            if (c.Seconds is < 0.2 or > 20) yield return $"\"request\": the check \"{c.Name}\" runs for 0.2 to 20 \"seconds\" in the picture.";
        }
        if (r.Merge == true && r.Checks.FirstOrDefault(c => !c.Passes) is { } failed) yield return $"\"request\": \"{failed.Name}\" fails, so it is not merged: leave \"merge\" out, or let the check pass.";
    }

    private static string DescribeRequest(HistoryRequest r)
    {
        var files = Counted(r);
        string said = $"A pull request, “{r.Title}”{(r.By is { } by ? $" by {by}" : "")}: {r.From} into {r.To}, {Count(files.Count, "file")}, {Count(files.Sum(f => f.Added), "line")} added and {files.Sum(f => f.Removed)} taken out.";
        foreach (var c in r.Comments) said += $" {c.By}: “{c.Text}”" + (c.Answer is { } a ? $" {c.AnswerBy ?? r.By ?? "Author"}: “{a}”" : "");
        if (r.Checks.Count > 0) said += $" The checks: {And(r.Checks.Select(c => $"{c.Name} {(c.Passes ? "passes" : "fails")}").ToList())}.";
        return said + (r.Checks.Any(c => !c.Passes) ? " It cannot be merged yet." : r.Merge == false ? "" : " It is merged.");
    }

    private static ScenePlan PlanRequest(HistoryRequest r, PlanInput input)
    {
        bool tall = input.Tall;
        var files = Counted(r);
        var lines = (r.Change?.Lines ?? new()).Select(Changed).ToList();
        bool blocked = r.Checks.Any(c => !c.Passes), merges = r.Merge != false;

        // The steps: the files, the change, each comment and its answer, the checks, the merge.
        var what = new List<(string Kind, int Which)> { ("files", 0) };
        var given = new List<Moment?> { r.FilesAt };
        if (lines.Count > 0) { what.Add(("change", 0)); given.Add(r.ChangeAt); }
        for (int k = 0; k < r.Comments.Count && lines.Count > 0; k++)
        {
            what.Add(("comment", k)); given.Add(r.Comments[k].At);
            if (r.Comments[k].Answer is { Length: > 0 }) { what.Add(("answer", k)); given.Add(r.Comments[k].AnswerAt); }
        }
        if (r.Checks.Count > 0) { what.Add(("checks", 0)); given.Add(r.ChecksAt); }
        if (merges || blocked) { what.Add(("merge", 0)); given.Add(r.MergeAt); }
        double Runs(int k) => 0.5 + r.Checks.Take(k + 1).Select((c, i) => c.Seconds ?? 0.8 + i * 0.5).Last();
        var times = input.Steps(given, what.Select(x => x.Kind switch { "files" => 0.5 + files.Count * 0.15, "change" => 0.9, "comment" => 1.0, "answer" => 0.8, "checks" => Enumerable.Range(0, r.Checks.Count).Max(Runs) + 0.5, _ => 1.0 }).ToList(), start: 1.0);
        double At(string kind, int which = 0) { int k = what.IndexOf((kind, which)); return k < 0 ? double.PositiveInfinity : times[k]; }

        // Where everything goes: beside each other in a wide frame, under each other in an upright one.
        double row = tall ? 52 : 48, title = tall ? 56 : 52, words = tall ? 26 : 23;
        int longest = lines.Select(l => l.Text.Length).DefaultIfEmpty(10).Max();
        // The numbers are those of the file as it becomes, so a line that was taken out has none.
        int number = r.Change?.FirstLineNumber ?? 1;
        double before = Listing.Before(number + Math.Max(0, lines.Count(l => l.Sign != '-') - 1), true);
        double headHigh = tall ? 150 : 124, sideW = tall ? 900 : 470, gap = 26, size = tall ? 28 : 25, talk = tall ? 27 : 24;
        // The change is as wide as its lines need, so that short ones are seen large.
        double codeW = tall ? 900 : Math.Clamp((longest + before) * size * FigureKit.CodeLetter + 60, 860, 1104), w = tall ? 900 : lines.Count > 0 ? sideW + gap + codeW : 1080;
        double filesHigh = title + files.Count * row + 14, checksHigh = r.Checks.Count == 0 ? 0 : title + r.Checks.Count * row + 14, barHigh = 64;
        // The deepest a comment with its answer gets decides how much room is kept under the lines.
        double bubbleW = codeW - (tall ? 60 : 130);
        int LinesOf(string text) => Math.Max(1, (int)Math.Ceiling(text.Length * talk * 0.53 / (bubbleW - 110)));
        double Bubble(string text) => 46 + LinesOf(text) * talk * 1.36 + 8;
        double deepest = r.Comments.Select(c => Bubble(c.Text) + (c.Answer is { Length: > 0 } a ? Bubble(a) + 8 : 0) + 14).DefaultIfEmpty(0).Max();
        size = lines.Count == 0 ? size : Math.Max(17, Listing.Fit(codeW, size, longest, before));
        double codeHigh = lines.Count == 0 ? 0 : 42 + 28 + lines.Count * size * FigureKit.CodeLine + deepest;
        double sideHigh = filesHigh + (checksHigh > 0 ? checksHigh + 20 : 0) + 20 + barHigh;
        if (!tall && lines.Count > 0) codeHigh = Math.Max(codeHigh, sideHigh);
        double bodyTop = headHigh + 20;
        // In an upright frame the window gets shorter when its last comment is folded up, and the checks come where the comments were.
        double shut = tall && codeHigh > 0 && checksHigh > 0 && r.Comments.Count > 0 ? deepest : 0;
        double filesTop = bodyTop, codeTop = tall ? bodyTop + filesHigh + 20 : bodyTop, checksTop = tall ? codeTop + (codeHigh > 0 ? codeHigh - shut + 20 : 0) : filesTop + filesHigh + 20, barTop = checksTop + (checksHigh > 0 ? checksHigh + 20 : 0);
        if (tall && codeHigh > 0) barTop = Math.Max(barTop, codeTop + codeHigh + 20);
        double high = tall ? barTop + barHigh : bodyTop + Math.Max(sideHigh, codeHigh);
        if (!tall && lines.Count == 0) sideW = w;
        var sheet = new FigureSheet(w, high);

        // The head: what it is called, from where to where, and how it stands.
        var sign = sheet.Icon(30, 36, 46, "branch", "accent");
        sign.Name = "sign";
        var state = sheet.Box(w - 100, 36, 200, 52, "Open", "good", "none", "on-good", 26);
        (state.Shape, state.Font, state.Name) = ("pill", "bold", "state");
        var called = sheet.Label(68, 36, w - 68 - 220, r.Title + (r.Number is { Length: > 0 } n ? $" #{n}" : ""), tall ? 32 : 36, "ink", "left", "bold", tall ? 2 : 1);
        called.Name = "title";
        double pillY = tall ? 112 : 94;
        double from = Math.Clamp(FigureKit.WidthOf(r.From, 23, true) + 44, 90, tall ? 330 : 520), to = Math.Clamp(FigureKit.WidthOf(r.To, 23, true) + 44, 90, tall ? 330 : 520);
        var source = sheet.Box(68 + from / 2, pillY, from, 40, r.From, "c2-soft", "c2", "ink", 23);
        var target = sheet.Box(68 + from + 70 + to / 2, pillY, to, 40, r.To, "c1-soft", "c1", "ink", 23);
        foreach (var (f, name) in new[] { (source, "from"), (target, "to") }) (f.Font, f.Name, f.Corner) = ("code", name, 8);
        sheet.Link(source, target, "straight", "soft", 4).Name = "way";
        if (r.By is { Length: > 0 } author) sheet.Label(68 + from + 70 + to + 24, pillY, Math.Max(60, w - (68 + from + 70 + to + 24) - 10), "by " + author, 24, "soft", "left").Name = "by";

        // The files with what was added and taken out.
        var filesPanel = sheet.Area(0, filesTop, sideW, filesHigh, "", "panel", "line");
        filesPanel.Name = "files";
        filesPanel.Show(At("files"));
        double second = sideW - (tall ? 104 : 88);
        Put(filesPanel, sheet.Label(20, filesTop + title / 2 + 2, sideW - 240, Count(files.Count, "changed file"), words + 2, "ink", "left", "semibold"), "files title");
        Put(filesPanel, sheet.Label(second, filesTop + title / 2 + 2, 90, "+" + files.Sum(f => f.Added), words + 1, "good", "right", "semibold"), "added");
        Put(filesPanel, sheet.Label(sideW - 18, filesTop + title / 2 + 2, 70, "−" + files.Sum(f => f.Removed), words + 1, "bad", "right", "semibold"), "removed");
        double nameW = second - 20 - 14 - files.Max(f => FigureKit.WidthOf("+" + f.Added, words - 1));
        for (int k = 0; k < files.Count; k++)
        {
            double y = filesTop + title + (k + 0.5) * row, at = At("files") + 0.25 + k * 0.15;
            var name = sheet.Label(20, y, nameW, Fitted(files[k].Name, nameW - words - 12, words, ShortPath), words, "ink", "left");
            (name.Icon, name.IconSize) = ("file", words + 1);
            Put(filesPanel, name, $"file {k + 1}").Show(at);
            Put(filesPanel, sheet.Label(second, y, 80, "+" + files[k].Added, words - 1, files[k].Added > 0 ? "good" : "soft", "right"), $"added {k + 1}").Show(at);
            Put(filesPanel, sheet.Label(sideW - 18, y, 66, "−" + files[k].Removed, words - 1, files[k].Removed > 0 ? "bad" : "soft", "right"), $"removed {k + 1}").Show(at);
        }
        static Figure Put(Figure on, Figure f, string name) { f.On(on); (f.Layer, f.Name) = (on.Layer + 1, name); return f; }

        double end = At("files") + 0.6 + files.Count * 0.15;
        if (lines.Count > 0) end = Math.Max(end, Talk());
        end = Math.Max(end, Judge());
        return new FigurePlan(sheet) { Steps = times, End = end + 0.3, Sounds = what.Select((x, k) => (times[k], x.Kind switch { "comment" or "answer" => "pop", "merge" => blocked ? "tock" : "ding", _ => "swish" })).ToList() };

        // The change with its comments: a comment opens the lines under the one it is about, and folds up when the next one comes.
        double Talk()
        {
            double codeLeft = tall ? 0 : sideW + gap, shown = At("change");
            string name = r.Change!.File ?? r.Files.FirstOrDefault()?.Name ?? "";
            var panel = new Listing(sheet, codeLeft, codeTop, codeW, codeHigh, r.Change.Language, name, size, (int)Math.Ceiling((codeHigh - 70) / (size * FigureKit.CodeLine) - 0.01), longest, before, true);
            panel.Window.Show(shown);
            // All that belongs to a line, and moves with it.
            var parts = new List<List<Figure>>();
            for (int k = 0, n = number; k < lines.Count; k++)
            {
                var (mark, text) = lines[k];
                var of = new List<Figure> { panel.Line(k, text, $"line {k + 1}") };
                if (mark != '-') of.Add(panel.Number(k, n++));
                if (mark != ' ') { of.Add(panel.Tint(k, 1, mark == '+' ? "good" : "bad", 0.2, $"tint {k + 1}")); of.Add(panel.Sign(k, mark == '+', $"sign {k + 1}")); }
                parts.Add(of);
            }
            double done = shown + 0.7;
            // Everything under a line goes down by so much, or back.
            void Open(int under, double by, double at, double more = 0)
            {
                for (int k = 0; k < lines.Count; k++)
                    foreach (var f in parts[k])
                        if (panel.Y(k) + (k > under ? by : 0) + more is var y && Math.Abs(f.LastY - y) > 0.5) f.Move(at, y: y, seconds: 0.4);
            }
            int About(int k) => k < r.Comments.Count ? r.Comments[k].Line is { } asked ? asked - 1 : Math.Max(0, lines.FindLastIndex(l => l.Sign == '+')) : int.MaxValue;
            double Room(int k) => k < r.Comments.Count ? Bubble(r.Comments[k].Text) + (r.Comments[k].Answer is { Length: > 0 } a ? Bubble(a) + 8 : 0) + 14 : 0;
            for (int k = 0; k < r.Comments.Count; k++)
            {
                var c = r.Comments[k];
                int about = About(k);
                // The last one makes way for the checks.
                double t = At("comment", k), next = k + 1 < r.Comments.Count ? At("comment", k + 1) : Math.Min(At("checks"), At("merge"));
                double first = Bubble(c.Text), second = c.Answer is { Length: > 0 } a ? Bubble(a) : 0, y = panel.Y(about) + panel.High / 2 + 7;
                Open(about, Room(k), t);
                var light = panel.Panel.Mark(about, about, t, next < double.PositiveInfinity ? next - 0.05 : null, tinted: lines[about].Sign is '+' or '-');
                light.Name = $"about {k + 1}";
                Say(c.By, c.Text, y, first, t + 0.3, 0, $"comment {k + 1}");
                done = Math.Max(done, t + 0.9);
                if (second > 0)
                {
                    Say(c.AnswerBy ?? r.By ?? "Author", c.Answer!, y + first + 8, second, At("answer", k), 44, $"answer {k + 1}");
                    done = Math.Max(done, At("answer", k) + 0.6);
                }
                if (next < double.PositiveInfinity)
                {
                    // It folds up to a sign at the end of its line, which stands where the next comment leaves it.
                    int others = Enumerable.Range(0, k).Count(x => About(x) == about);
                    double at = panel.Y(about) + (about > About(k + 1) ? Room(k + 1) : 0);
                    var chip = sheet.Box(codeLeft + codeW - 98 - (others > 0 ? 60 + others * 56 : 0), at, others > 0 ? 50 : 164, panel.High - 2, others > 0 ? "" : second > 0 ? "answered" : "asked", "#1E293B", "#64748B", "#E2E8F0", tall ? 22 : 20.5).On(panel.Window);
                    (chip.Shape, chip.Icon, chip.IconSize, chip.IconAt, chip.Layer, chip.Name, chip.Pad) = ("pill", "chat", 20, others > 0 ? "only" : "left", 3, $"folded {k + 1}", 6);
                    chip.Show(next + 0.2, "fade");
                    parts[about].Add(chip);
                    // Words that would end under the sign are cut before it.
                    int room = (int)((chip.X - chip.W / 2 - 8 - panel.Left) / panel.Panel.Letter);
                    if (parts[about][0].LastText.Length > room) parts[about][0].Say(next + 0.05, Cut(lines[about].Text, room), 0.2);
                    if (k + 1 == r.Comments.Count) Close(next);
                }

                void Say(string by, string text, double at, double tallness, double when, double inset, string id)
                {
                    double left = codeLeft + (tall ? 30 : 76) + inset, wide = bubbleW - inset;
                    var box = sheet.Area(left, at, wide, tallness, "", "#1E293B", "#64748B").On(panel.Window);
                    (box.Corner, box.Layer, box.Name) = (12, 3, id);
                    box.Show(when, "rise", 0.35);
                    if (next < double.PositiveInfinity) box.Hide(next - 0.05, 0.2);
                    var face = sheet.Box(left + 34, at + 30, 38, 38, by.Trim().Length > 0 ? by.Trim()[..1].ToUpperInvariant() : "?", inset > 0 ? "c2" : "c1", "none", inset > 0 ? "on-c2" : "on-c1", 22);
                    (face.Shape, face.Font, face.Pad) = ("circle", "bold", 2);
                    Put(box, face, id + " face");
                    Put(box, sheet.Label(left + 66, at + 26, wide - 90, by, talk - 2, "#CBD5E1", "left", "semibold"), id + " by");
                    var said = sheet.Label(left + 66, at + 46 + (tallness - 54) / 2, wide - 84, text, talk, "#F1F5F9", "left", "regular", LinesOf(text) + 1);
                    said.H = tallness - 50;
                    Put(box, said, id + " text");
                }
            }
            return done;

            // The last comment is folded up, and the window gets as short as its lines where the checks come under it.
            void Close(double at)
            {
                Open(-1, 0, at, shut / 2);
                if (shut <= 0) return;
                panel.Window.Move(at, y: codeTop + (codeHigh - shut) / 2, seconds: 0.4).Resize(at, h: codeHigh - shut, seconds: 0.4);
                // What stands on it goes where its middle goes, so it is moved back as far.
                var moved = parts.SelectMany(p => p).ToHashSet();
                foreach (var f in sheet.Figures.Where(f => f.Parent == panel.Window && !moved.Contains(f)).ToList()) f.Move(at, y: f.LastY + shut / 2, seconds: 0.4);
            }
        }

        // The checks run, each with its sign; then it is merged, or cannot be.
        double Judge()
        {
            double done = 0;
            var bar = sheet.Area(0, barTop, sideW, barHigh, "", "panel", "line");
            (bar.Corner, bar.Name) = (12, "merge");
            var says = sheet.Label(20, barTop + barHigh / 2, sideW - 40, merges && r.Checks.Count > 0 ? "Waits for its checks" : "Not merged yet", words + 2, "soft", "left", "semibold");
            Put(bar, says, "merge says");
            says.Icon = "branch";
            bar.Show(At("files") + 0.2);
            if (r.Checks.Count > 0)
            {
                double t = At("checks");
                var panel = sheet.Area(0, checksTop, sideW, checksHigh, "", "panel", "line");
                panel.Name = "checks";
                panel.Show(t + (shut > 0 ? 0.3 : 0));
                Put(panel, sheet.Label(20, checksTop + title / 2 + 2, sideW - 40, "Checks", words + 2, "ink", "left", "semibold"), "checks title");
                for (int k = 0; k < r.Checks.Count; k++)
                {
                    var c = r.Checks[k];
                    double y = checksTop + title + (k + 0.5) * row, known = t + Runs(k);
                    Put(panel, sheet.Label(66, y, sideW - 66 - 130, c.Name, words, "ink", "left"), $"check {k + 1}");
                    var turning = Put(panel, sheet.Icon(38, y, 28, "refresh", "info"), $"runs {k + 1}");
                    turning.Rotate(t + 0.3, 360 * Math.Max(1, Math.Round(known - t)), known - t - 0.3).Hide(known, 0.12);
                    Put(panel, sheet.Icon(38, y, 30, c.Passes ? "tick" : "cross", c.Passes ? "good" : "bad"), $"sign of {k + 1}").Show(known, "pop");
                    var word = Put(panel, sheet.Label(sideW - 18, y, 110, "runs", words - 1, "soft", "right", "semibold"), $"result {k + 1}");
                    word.Say(known, c.Passes ? "passed" : "failed", 0.15).Paint(known, ink: c.Passes ? "good" : "bad", seconds: 0.15);
                    done = Math.Max(done, known + 0.5);
                }
                says.Say(done - 0.2, blocked ? "A check failed" : "All checks have passed").Paint(done - 0.2, ink: blocked ? "bad" : "good");
                bar.Paint(done - 0.2, edge: blocked ? "bad" : "good");
            }
            if (At("merge") is var end and < double.PositiveInfinity)
            {
                if (blocked)
                {
                    says.Say(end, "It cannot be merged yet");
                    bar.Paint(end, "bad-soft").Pulse(end, 1.03);
                    state.Say(end, "Blocked").Paint(end, "bad", ink: "on-bad").Pulse(end);
                }
                else
                {
                    says.Say(end, $"Merged into {Cut(r.To, 20)}").Paint(end, ink: "ink");
                    bar.Paint(end, "violet-soft", "violet").Pulse(end, 1.03);
                    state.Say(end, "Merged").Paint(end, "violet", ink: "on-violet").Pulse(end);
                    target.Light(end, end + 1.2);
                    sign.Paint(end, ink: "violet");
                }
                done = Math.Max(done, end + 0.9);
            }
            return done;
        }
    }
}
