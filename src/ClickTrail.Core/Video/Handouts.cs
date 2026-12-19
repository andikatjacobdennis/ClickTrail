using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace ClickTrail.Core.Video;

/// <summary>A part of a handout: a heading and its items.</summary>
public sealed record SheetSection(string Heading, IReadOnlyList<SheetItem> Items);

/// <summary>One item of a handout: a small heading, some words and some code, each optional.</summary>
public sealed record SheetItem(string? Label, string? Text, string? Code = null);

/// <summary>A file of the practice folder: its path inside the folder (with forward slashes) and its text.</summary>
public sealed record PracticeFile(string Path, string Text);

/// <summary>A key term of a playlist: what it means, the video it is first explained in and when (null when never said).</summary>
public sealed record GlossaryEntry(string Term, string Meaning, int Video, string VideoTitle, double? At, IReadOnlyList<string> AlsoIn);

/// <summary>
/// What a video gives viewers to keep beside it: a cheat sheet of its goals, key terms, code and questions; a folder of
/// practice files (a start and a solution for each exercise); and, for a playlist, one glossary of every key term.
/// </summary>
public static class Handouts
{
    // ------------------------------------------------------------------------------------------------ cheat sheet

    /// <summary>The cheat sheet's sections, in the order a viewer would look for them; empty ones are left out.</summary>
    public static IReadOnlyList<SheetSection> CheatSheet(VideoComposition c)
    {
        var sections = new List<SheetSection>();
        var goals = c.Goals?.Items is { Count: > 0 } items ? items : null;
        if (goals is not null)
            sections.Add(new(c.Goals!.Title, goals.Select(g => new SheetItem(null, "• " + g.Trim())).ToList()));
        var chapters = Restructure.ChapterNames(c);
        if (chapters.Count > 0)
            sections.Add(new("What it covers", chapters.Select((x, k) => new SheetItem(null, $"{k + 1}. {x}")).ToList()));
        if (c.Terms is { Count: > 0 } terms)
            sections.Add(new("Key terms", terms.Where(t => t.Term.Length > 0)
                .Select(t => new SheetItem(t.Term, t.Meaning.Length > 0 ? t.Meaning : null)).ToList()));

        // Code: each piece once, with what it was called; code that a later scene only adds to is shown in its last form.
        var code = new List<SheetItem>();
        var shown = new List<string>();
        var scenes = c.Scenes.Where(s => s.Kind == SceneKind.Code && !string.IsNullOrWhiteSpace(s.Code)).ToList();
        // Each code scene's chapter (its own, or the one it falls in), to tell apart pieces with one file name.
        var chapterOf = new Dictionary<Scene, string?>();
        string? current = null;
        foreach (var s in c.Scenes)
        {
            if (s.Chapter is { Length: > 0 } name && s.Role is not ("intro" or "outro")) current = name.Trim();
            chapterOf[s] = current;
        }
        for (int k = 0; k < scenes.Count; k++)
        {
            var s = scenes[k];
            string text = Clean(s.Code!);
            bool grown = scenes.Skip(k + 1).Any(later => Clean(later.Code!) is var next && next.Length > text.Length && next.Contains(text, StringComparison.Ordinal));
            if (grown || shown.Contains(text)) continue;
            shown.Add(text);
            string name = (s.Title is { Length: > 0 } t ? TitleMarks.Plain(t) : "Code") + (chapterOf[s] is { } chapter ? " · " + chapter : "");
            if (s.Wrong is { Length: > 0 } wrong)
            {
                code.Add(new SheetItem(name + ": avoid this", null, Clean(wrong)));
                code.Add(new SheetItem(name + ": do this", null, text));
            }
            else code.Add(new SheetItem(name, null, text));
        }
        if (code.Count > 0) sections.Add(new("Code", code));

        var commands = c.Scenes.Where(s => s.Kind == SceneKind.Terminal)
            .SelectMany(s => s.Steps.Where(x => !string.IsNullOrWhiteSpace(x.Command)).Select(x => (s.Prompt ?? "> ") + x.Command!.Trim()))
            .Distinct(StringComparer.Ordinal).ToList();
        if (commands.Count > 0) sections.Add(new("Commands", new[] { new SheetItem(null, null, string.Join("\n", commands)) }));

        var questions = new List<SheetItem>();
        foreach (var s in c.Scenes)
        {
            if (s.Choices is { Count: > 0 } choices && s.Answer is { } right && right >= 1 && right <= choices.Count)
                questions.Add(new SheetItem(TitleMarks.Plain(s.Title ?? "Question"),
                    string.Join("   ", choices.Select((x, k) => $"{(char)('A' + k)}) {x}")) + $"\nAnswer: {(char)('A' + right - 1)}) {choices[right - 1]}"
                    + (s.AnswerNote is { Length: > 0 } note ? " — " + note : "")));
            else if (s.Try && s.Title is { Length: > 0 } task)
                questions.Add(new SheetItem("Try it: " + TitleMarks.Plain(task), s.Points.Count > 0 ? string.Join("\n", s.Points.Select(p => "• " + p.Text)) : null));
        }
        if (questions.Count > 0) sections.Add(new("Questions and practice", questions));
        return sections;
    }

    /// <summary>The line under a cheat sheet's title: "Cheat sheet", and the level when the video gives one.</summary>
    public static string SheetLine(VideoComposition c) => "Cheat sheet" + (c.Level is { Length: > 0 } level ? " · " + level.Trim() : "");

    private static string Clean(string code) => code.Replace("\r\n", "\n").Replace("\t", "    ").TrimEnd();

    // ------------------------------------------------------------------------------------------------ practice files

    /// <summary>
    /// The practice folder: for each gap, bug and "try" with code after it, a folder with a start file and a
    /// solution file, and README.txt with every task (and the questions, with their answers at the end).
    /// </summary>
    public static IReadOnlyList<PracticeFile> Practice(VideoComposition c)
    {
        var files = new List<PracticeFile>();
        var readme = new StringBuilder();
        readme.Append(c.Title is { Length: > 0 } title ? TitleMarks.Plain(title) : "Practice").Append("\nPractice\n\n");
        readme.Append("Each folder has a start file to work on and a solution to compare with afterwards.\n\n");
        int number = 0;
        for (int i = 0; i < c.Scenes.Count; i++)
        {
            var s = c.Scenes[i];
            string? task = null, start = null, solution = null;
            Scene? codeScene = s;
            if (s.Kind == SceneKind.Code && s.Gap is { } gap && s.Code is { } full)
            {
                var lines = Clean(full).Split('\n');
                if (gap.Line < 1 || gap.Line > lines.Length || !lines[gap.Line - 1].Contains(gap.Text, StringComparison.Ordinal)) continue;
                int at = lines[gap.Line - 1].IndexOf(gap.Text, StringComparison.Ordinal);
                lines[gap.Line - 1] = lines[gap.Line - 1][..at] + Blank(s.Language) + lines[gap.Line - 1][(at + gap.Text.Length)..];
                task = $"Fill the gap on line {gap.Line}.";
                start = string.Join("\n", lines);
                solution = Clean(full);
            }
            else if (s.Kind == SceneKind.Code && s.Bug && s.Before is { } before && s.Code is { } fixedCode)
            {
                task = "Find the bug and fix it.";
                start = Clean(before);
                solution = Clean(fixedCode);
            }
            else if (s.Try && s.Title is { Length: > 0 } words)
            {
                task = TitleMarks.Plain(words) + (s.Points.Count > 0 ? "\n" + string.Join("\n", s.Points.Select(p => "   • " + p.Text)) : "");
                codeScene = c.Scenes.Skip(i + 1).Take(2).FirstOrDefault(x => x.Kind == SceneKind.Code && !string.IsNullOrWhiteSpace(x.Code));
                solution = codeScene?.Code is { } answer ? Clean(answer) : null;
                // To start from: the code the viewer last saw before the task, in the same file.
                var lastSeen = c.Scenes.Take(i).LastOrDefault(x => x.Kind == SceneKind.Code && !string.IsNullOrWhiteSpace(x.Code)
                    && (codeScene is null || FileName(x) == FileName(codeScene)));
                start = lastSeen?.Code is { } earlier ? Clean(earlier) : null;
                if (codeScene is null && lastSeen is not null) codeScene = lastSeen;
            }
            else continue;
            number++;
            string what = s.Gap is not null ? "fill-the-gap" : s.Bug ? "fix-the-bug" : Slug(s.Title ?? "exercise");
            string folder = $"{number:00}-{what}";
            string file = FileName(codeScene ?? s);
            readme.Append($"{number}. {folder}\n   {task!.Replace("\n", "\n   ")}\n\n");
            if (start is not null) files.Add(new($"{folder}/start/{file}", start + "\n"));
            if (solution is not null) files.Add(new($"{folder}/solution/{file}", solution + "\n"));
        }
        var questions = c.Scenes.Where(s => s.Choices is { Count: > 0 } && s.Answer is >= 1 && s.Answer <= s.Choices!.Count).ToList();
        if (questions.Count > 0)
        {
            readme.Append("Questions\n\n");
            for (int q = 0; q < questions.Count; q++)
            {
                var s = questions[q];
                readme.Append($"{q + 1}. {TitleMarks.Plain(s.Title ?? "")}\n");
                for (int k = 0; k < s.Choices!.Count; k++) readme.Append($"   {(char)('A' + k)}) {s.Choices[k]}\n");
                readme.Append('\n');
            }
            readme.Append("Answers\n\n");
            for (int q = 0; q < questions.Count; q++)
            {
                var s = questions[q];
                readme.Append($"{q + 1}. {(char)('A' + s.Answer!.Value - 1)}) {s.Choices![s.Answer.Value - 1]}{(s.AnswerNote is { Length: > 0 } note ? " — " + note : "")}\n");
            }
        }
        if (number == 0 && questions.Count == 0) return files;
        files.Insert(0, new("README.txt", readme.ToString().TrimEnd() + "\n"));
        return files;
    }

    /// <summary>The blank left in a gap: one the language still reads as code where it can, so the file opens cleanly.</summary>
    private static string Blank(string? language) => (language ?? "").ToLowerInvariant() switch
    {
        "python" or "py" or "ruby" or "rb" => "...",
        "csharp" or "cs" or "c#" or "java" or "kotlin" or "c" or "cpp" or "c++" or "go" or "rust" or "swift" or "dart"
            or "javascript" or "js" or "typescript" or "ts" or "php" => "/* ? */",
        _ => "____",
    };

    private static readonly Dictionary<string, string> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ["csharp"] = ".cs", ["cs"] = ".cs", ["c#"] = ".cs", ["java"] = ".java", ["kotlin"] = ".kt", ["c"] = ".c", ["cpp"] = ".cpp",
        ["c++"] = ".cpp", ["go"] = ".go", ["rust"] = ".rs", ["swift"] = ".swift", ["dart"] = ".dart", ["javascript"] = ".js",
        ["js"] = ".js", ["typescript"] = ".ts", ["ts"] = ".ts", ["python"] = ".py", ["py"] = ".py", ["ruby"] = ".rb",
        ["php"] = ".php", ["sql"] = ".sql", ["html"] = ".html", ["css"] = ".css", ["json"] = ".json", ["shell"] = ".sh", ["bash"] = ".sh",
        ["powershell"] = ".ps1",
    };

    /// <summary>The scene's title when it is a file name ("Program.cs"), otherwise Program with the language's extension.</summary>
    private static string FileName(Scene s)
    {
        string title = TitleMarks.Plain(s.Title ?? "").Trim();
        if (Regex.IsMatch(title, @"^[\w][\w.\-]*\.[A-Za-z0-9]{1,6}$", RegexOptions.CultureInvariant)) return title;
        return "Program" + (s.Language is { } l && Extensions.TryGetValue(l.Trim(), out var ext) ? ext : ".txt");
    }

    private static string Slug(string title)
    {
        var words = Regex.Matches(TitleMarks.Plain(title).ToLowerInvariant(), @"[\p{L}\p{N}]+").Select(m => m.Value).Take(6).ToList();
        string slug = string.Join("-", words);
        return slug.Length == 0 ? "exercise" : slug.Length > 40 ? slug[..40].TrimEnd('-') : slug;
    }

    // ------------------------------------------------------------------------------------------------ playlist glossary

    /// <summary>
    /// Every key term of every video, each with the video and time it is first explained (videos in playlist order,
    /// each timed from its words), and the other videos that explain it too. In A to Z order.
    /// </summary>
    public static IReadOnlyList<GlossaryEntry> Glossary(IReadOnlyList<VideoComposition> videos)
    {
        var found = new Dictionary<string, (KeyTerm Term, int Video, string Title, double? At, List<string> Also)>(StringComparer.OrdinalIgnoreCase);
        for (int v = 0; v < videos.Count; v++)
        {
            var c = videos[v];
            if (c.Terms is not { Count: > 0 }) continue;
            string title = c.Title is { Length: > 0 } t ? TitleMarks.Plain(t) : $"Video {v + 1}";
            CompositionTimeline? timeline = null;
            try
            {
                var made = Restructure.Apply(c);
                timeline = new CompositionTimeline(made, Pacing.EstimatedNarration(made));
            }
            catch (InvalidDataException) { }
            var times = timeline?.TermTimes() ?? c.Terms.Select(x => (x, (double?)null)).ToList();
            foreach (var (term, at) in times)
            {
                if (term.Term.Trim().Length == 0) continue;
                if (found.TryGetValue(term.Term.Trim(), out var known))
                {
                    if (known.Video != v && !known.Also.Contains(title)) known.Also.Add(title);
                    continue;
                }
                found[term.Term.Trim()] = (term, v, title, at, new List<string>());
            }
        }
        return found.Values
            .Select(x => new GlossaryEntry(x.Term.Term.Trim(), x.Term.Meaning.Trim(), x.Video + 1, x.Title, x.At, x.Also))
            .OrderBy(x => x.Term, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>The glossary as a Markdown table, for a playlist's notes or a repository.</summary>
    public static string GlossaryMarkdown(string? title, IReadOnlyList<GlossaryEntry> entries)
    {
        var sb = new StringBuilder();
        sb.Append("# ").Append(title is { Length: > 0 } ? Escape(title) + ": glossary" : "Glossary").Append("\n\n");
        sb.Append("| Term | What it means | Explained in |\n|---|---|---|\n");
        foreach (var e in entries)
            sb.Append("| ").Append(Escape(e.Term)).Append(" | ").Append(Escape(e.Meaning)).Append(" | ").Append(Escape(Where(e))).Append(" |\n");
        return sb.ToString();

        static string Escape(string s) => s.Replace("|", "\\|").Replace("\r", " ").Replace("\n", " ");
    }

    /// <summary>Where a term is explained: "3. Loops, 2:05", with the other videos that explain it too.</summary>
    public static string Where(GlossaryEntry e) =>
        $"{e.Video}. {e.VideoTitle}" + (e.At is { } at ? ", " + Clock(at) : "")
        + (e.AlsoIn.Count > 0 ? " (also in " + string.Join(", ", e.AlsoIn) + ")" : "");

    private static string Clock(double seconds)
    {
        var t = TimeSpan.FromSeconds(Math.Max(0, Math.Floor(seconds)));
        return t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture) : t.ToString(@"m\:ss", CultureInfo.InvariantCulture);
    }
}
