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
public sealed record GlossaryEntry(string Term, string Meaning, int Video, string VideoTitle, double? At, IReadOnlyList<string> AlsoIn)
{
    /// <summary>How the term is said, when that is not how it is written.</summary>
    public string? Say { get; init; }
}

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
                if (s.Rule is { Length: > 0 } rule) name = TitleMarks.Plain(rule.Trim().TrimEnd('.'));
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
                questions.Add(new SheetItem("Try it: " + TitleMarks.Plain(task), s.Points.Count > 0 ? string.Join("\n", s.Points.Select(p => "• " + MathInText.Shown(p.Text))) : null));
        }
        if (questions.Count > 0) sections.Add(new("Questions and practice", questions));
        // Exercises, easiest first: the first is worked through, the others keep their solutions for the practice files.
        var graded = Courses.Graded(c);
        if (graded.Count > 0)
            sections.Add(new("Exercises", graded.SelectMany((e, k) => ExerciseItems(e, k)).ToList()));
        var mistakes = Mistakes(c);
        if (mistakes.Count > 0) sections.Add(new("Common mistakes", mistakes.Select(m => new SheetItem(m.What, m.Instead, m.Right)).ToList()));
        return sections;
    }

    /// <summary>"2. Swap two values (medium)", its task, and for the first the way it is worked through with its solution.</summary>
    private static IEnumerable<SheetItem> ExerciseItems(Exercise e, int index)
    {
        string level = e.Level is { Length: > 0 } l ? $" ({l.Trim().ToLowerInvariant()})" : "";
        bool worked = index == 0 && (e.Steps is { Count: > 0 } || e.Solution is { Length: > 0 });
        yield return new SheetItem($"{index + 1}. {TitleMarks.Plain(e.Title)}{level}{(worked ? ", worked through" : "")}",
            string.Join("\n", new[] { e.Task?.Trim(), e.Hint is { Length: > 0 } hint ? "Hint: " + hint.Trim() : null }.Where(x => x is { Length: > 0 })), e.Start is { } start ? Clean(start) : null);
        if (!worked) yield break;
        yield return new SheetItem(null, e.Steps is { Count: > 0 } steps ? string.Join("\n", steps.Select((s, n) => $"Step {n + 1}: {s.Trim()}")) : "The solution:", e.Solution is { } solution ? Clean(solution) : null);
    }

    /// <summary>A common mistake a video teaches about: what it is, what to do instead, the wrong code and the right code, and its scene (from 0).</summary>
    public sealed record CommonMistake(string What, string? Instead, string? Wrong, string? Right, int Scene);

    /// <summary>
    /// The common mistakes of a video: scenes that name one ("mistake"), code shown the wrong way and the right way, and
    /// bugs that were found and fixed.
    /// </summary>
    public static IReadOnlyList<CommonMistake> Mistakes(VideoComposition c)
    {
        var made = new List<CommonMistake>();
        for (int i = 0; i < c.Scenes.Count; i++)
        {
            var s = c.Scenes[i];
            bool code = s.Kind == SceneKind.Code && !string.IsNullOrWhiteSpace(s.Code);
            string? wrong = code && s.Wrong is { Length: > 0 } w ? Clean(w) : code && s.Bug && s.Before is { } before ? Clean(before) : null;
            if (s.Mistake is not { Length: > 0 } && wrong is null) continue;
            string what = s.Mistake is { Length: > 0 } named ? named.Trim()
                : s.Caption is { Length: > 0 } caption ? TitleMarks.Plain(caption) : s.Title is { Length: > 0 } title ? TitleMarks.Plain(title) : "A mistake to avoid";
            made.Add(new CommonMistake(what, s.AnswerNote ?? (s.Mistake is not null && s.Points.Count > 0 ? string.Join("\n", s.Points.Select(p => "• " + MathInText.Shown(p.Text))) : null), wrong, wrong is null ? null : Clean(s.Code!), i));
        }
        return made;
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
                task = TitleMarks.Plain(words) + (s.Points.Count > 0 ? "\n" + string.Join("\n", s.Points.Select(p => "   • " + MathInText.Shown(p.Text))) : "");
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
        // Exercises of their own, easiest first: the first comes worked through.
        var graded = Courses.Graded(c);
        for (int k = 0; k < graded.Count; k++)
        {
            var e = graded[k];
            number++;
            string folder = $"{number:00}-{Slug(e.Title)}";
            string file = e.FileName is { Length: > 0 } name ? name.Trim() : "Program" + (e.Language is { } l && Extensions.TryGetValue(l.Trim(), out var ext) ? ext : ".txt");
            bool worked = k == 0 && e.Steps is { Count: > 0 };
            readme.Append($"{number}. {folder}{(e.Level is { Length: > 0 } level ? $" ({level.Trim().ToLowerInvariant()})" : "")}\n   {TitleMarks.Plain(e.Title)}\n");
            if (e.Task is { Length: > 0 } todo) readme.Append("   ").Append(todo.Trim().Replace("\n", "\n   ")).Append('\n');
            if (e.Hint is { Length: > 0 } hint) readme.Append("   Hint: ").Append(hint.Trim()).Append('\n');
            if (worked) for (int n = 0; n < e.Steps!.Count; n++) readme.Append($"   Step {n + 1}: {e.Steps[n].Trim()}\n");
            readme.Append('\n');
            if (e.Start is { Length: > 0 } start) files.Add(new($"{folder}/start/{file}", Clean(start) + "\n"));
            if (e.Solution is { Length: > 0 } solution) files.Add(new($"{folder}/solution/{file}", Clean(solution) + "\n"));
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
        if (number == 0 && questions.Count == 0) return files;   // nothing to practise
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

    /// <summary>When a video explains a term: where its words first say it, else the first scene that shows it; null when it does neither.</summary>
    internal static double? Explains(CompositionTimeline t, KeyTerm term)
    {
        string name = term.Term.Trim();
        if (name.Length == 0) return null;
        if (t.TermTimes().Where(x => x.Term.Term.Trim().Equals(name, StringComparison.OrdinalIgnoreCase)).Select(x => x.At).FirstOrDefault() is { } said) return said;
        var word = new Regex(@"(?<!\w)" + Regex.Escape(name) + @"(?!\w)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        for (int i = 0; i < t.Composition.Scenes.Count; i++)
        {
            var s = t.Composition.Scenes[i];
            if (s.NoRecording || s.Role is "intro" or "outro") continue;   // cards made for the video, and its way in and out
            if (new[] { s.Title, s.Chapter, s.Caption, s.Code, SceneWords.For(s) }.Any(x => x is { Length: > 0 } && word.IsMatch(TitleMarks.Plain(x)))) return t.Starts[i];
        }
        return null;
    }

    /// <summary>
    /// Every key term of every video, each with the video and time it is first explained (videos in playlist order,
    /// each timed from its words), and the other videos that explain it too. In A to Z order.
    /// </summary>
    /// <param name="timelines">The videos as they are laid out and timed with their narration, when that is known: the times are then exact.</param>
    public static IReadOnlyList<GlossaryEntry> Glossary(IReadOnlyList<VideoComposition> videos, IReadOnlyList<CompositionTimeline>? timelines = null)
    {
        var found = new Dictionary<string, (KeyTerm Term, int Video, string Title, double? At, List<string> Also)>(StringComparer.OrdinalIgnoreCase);
        for (int v = 0; v < videos.Count; v++)
        {
            var c = videos[v];
            if (c.Terms is not { Count: > 0 }) continue;
            string title = c.Title is { Length: > 0 } t ? TitleMarks.Plain(t) : $"Video {v + 1}";
            CompositionTimeline? timeline = timelines is not null && v < timelines.Count ? timelines[v] : null;
            try
            {
                if (timeline is null)
                {
                    var made = Restructure.Apply(c);
                    timeline = new CompositionTimeline(made, Pacing.EstimatedNarration(made));
                }
            }
            catch (InvalidDataException) { }
            foreach (var term in c.Terms)
            {
                double? at = timeline is null ? null : Explains(timeline, term);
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
            .Select(x => new GlossaryEntry(x.Term.Term.Trim(), x.Term.Meaning.Trim(), x.Video + 1, x.Title, x.At, x.Also) { Say = HowToSay(x.Term, videos[x.Video]) })
            .OrderBy(x => x.Term, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>How a term is said, when that is not how it is written: as the narration says it, or as the voice's own list of words has it.</summary>
    private static string? HowToSay(KeyTerm term, VideoComposition c)
    {
        string written = term.Term.Trim();
        if (term.Say is { Length: > 0 } say && !say.Trim().Equals(written, StringComparison.OrdinalIgnoreCase)) return say.Trim();
        return c.Voice.Pronounce?.FirstOrDefault(p => p.Key.Trim().Equals(written, StringComparison.OrdinalIgnoreCase)).Value is { Length: > 0 } heard
            && !heard.Trim().Equals(written, StringComparison.OrdinalIgnoreCase) ? heard.Trim() : null;
    }

    /// <summary>The glossary as a Markdown table, for a playlist's notes or a repository.</summary>
    public static string GlossaryMarkdown(string? title, IReadOnlyList<GlossaryEntry> entries)
    {
        var sb = new StringBuilder();
        sb.Append("# ").Append(title is { Length: > 0 } ? Escape(title) + ": glossary" : "Glossary").Append("\n\n");
        // How to say it has a column of its own, when any term needs one.
        bool said = entries.Any(e => e.Say is not null);
        sb.Append(said ? "| Term | How to say it | What it means | Explained in |\n|---|---|---|---|\n" : "| Term | What it means | Explained in |\n|---|---|---|\n");
        foreach (var e in entries)
            sb.Append("| ").Append(Escape(e.Term)).Append(" | ").Append(said ? Escape(e.Say ?? "") + " | " : "").Append(Escape(e.Meaning)).Append(" | ").Append(Escape(Where(e))).Append(" |\n");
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
