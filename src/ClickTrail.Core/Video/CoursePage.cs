using System.Globalization;
using System.Net;
using System.Text;

namespace ClickTrail.Core.Video;

/// <summary>
/// One video of a course as its files know it: the composition, how it is laid out and timed, where it is watched (a web
/// address or a file beside the page), its thumbnail and its practice files, both as paths beside the page.
/// </summary>
public sealed record CourseVideo(VideoComposition Composition, CompositionTimeline Timeline, string? Watch = null, string? Thumbnail = null, IReadOnlyList<string>? Practice = null)
{
    public string Title(int number) => Composition.PlainTitle is { Length: > 0 } title ? title.Trim() : $"Video {number}";
}

/// <summary>What a course's videos hold together: a test, the common mistakes, the glossary and one page for all of it.</summary>
public static class CoursePage
{
    /// <summary>A question of the course's test, with the video that answers it (from 0) and when.</summary>
    /// <param name="At">When it is answered (seconds); null when the video neither says nor shows the words.</param>
    public sealed record TestQuestion(string Question, IReadOnlyList<string> Choices, int Right, string? Note, int Video, double? At)
    {
        public string Answer => $"{(char)('A' + Right)}) {Choices[Right].TrimEnd('.')}";
    }



    /// <summary>
    /// The test: every question the videos ask themselves, and for a video that asks fewer than <paramref name="each"/>,
    /// questions about its key terms. A question about a term is answered where the term is explained.
    /// </summary>
    public static IReadOnlyList<TestQuestion> Test(IReadOnlyList<CourseVideo> videos, int each = 2)
    {
        var made = new List<TestQuestion>();
        var asked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var everyMeaning = videos.SelectMany(v => v.Composition.Terms ?? new()).Select(t => t.Meaning).Where(m => !string.IsNullOrWhiteSpace(m)).ToList();
        for (int v = 0; v < videos.Count; v++)
        {
            var (c, t) = (videos[v].Composition, videos[v].Timeline);
            int here = 0;
            // Questions the author wrote; those made from terms (this video's or an earlier one's) are made again below.
            foreach (var q in Courses.Questions(t).Where(q => !t.Composition.Scenes[q.Scene].NoRecording))
                if (asked.Add(q.Question)) { made.Add(new TestQuestion(q.Question, q.Choices, q.Right, q.Note, v, q.At)); here++; }
            foreach (var term in c.Terms ?? new())
            {
                if (here >= each) break;
                string question = $"What does \"{term.Term.Trim()}\" mean?";
                if (term.Term.Trim().Length == 0 || !asked.Add(question)) continue;
                var others = c.Terms!.Where(o => o != term).Select(o => o.Meaning).Concat(everyMeaning);
                if (Courses.QuestionScene(c, term.Term, null, term.Meaning, others, 3, 4, false, null) is not { Choices: { } choices, Answer: { } right }) continue;
                made.Add(new TestQuestion(question, choices, right - 1, null, v, Handouts.Explains(t, term)));
                here++;
            }
        }
        return made;
    }

    /// <summary>The test as text for a description or a post: the questions first, then the answers, each with its video and time.</summary>
    public static string TestText(string? course, IReadOnlyList<CourseVideo> videos, IReadOnlyList<TestQuestion> test, int first = 1)
    {
        var sb = new StringBuilder();
        sb.Append(course is { Length: > 0 } ? TitleMarks.Plain(course) + ": test yourself" : "Test yourself").Append($" ({test.Count} questions)\n");
        for (int i = 0; i < test.Count; i++)
        {
            sb.Append('\n').Append(i + 1).Append(". ").Append(test[i].Question).Append('\n');
            for (int k = 0; k < test[i].Choices.Count; k++) sb.Append("   ").Append((char)('A' + k)).Append(") ").Append(test[i].Choices[k]).Append('\n');
        }
        sb.Append("\nAnswers\n");
        for (int i = 0; i < test.Count; i++)
        {
            var q = test[i];
            var video = videos[q.Video];
            sb.Append(i + 1).Append(". ").Append(q.Answer).Append(q.Note is { Length: > 0 } note ? ". " + note.TrimEnd('.') : "").Append(". Video ").Append(first + q.Video);
            if (q.At is { } at) sb.Append(" at ").Append(PublishSheet.Clock(at));
            if (video.Composition.Url is { Length: > 0 } url) sb.Append(": ").Append(Courses.LinkAt(url, q.At ?? 0));
            sb.Append('\n');
        }
        return sb.ToString();
    }

    /// <summary>The common mistakes of every video in one list, each with the wrong and the right way and where it is shown.</summary>
    public static string MistakesMarkdown(string? course, IReadOnlyList<CourseVideo> videos, int first = 1)
    {
        var sb = new StringBuilder();
        sb.Append("# ").Append(course is { Length: > 0 } ? TitleMarks.Plain(course) + ": common mistakes" : "Common mistakes").Append("\n\n");
        for (int v = 0; v < videos.Count; v++)
        {
            var found = Handouts.Mistakes(videos[v].Composition);
            if (found.Count == 0) continue;
            sb.Append("## ").Append(first + v).Append(". ").Append(videos[v].Title(first + v)).Append("\n\n");
            string? language = videos[v].Composition.Scenes.Select(s => s.Language).FirstOrDefault(l => l is { Length: > 0 });
            foreach (var m in found)
            {
                sb.Append("### ").Append(m.What.Trim()).Append("\n\n");
                if (Start(videos[v].Timeline, m.Scene) is { } at)
                    sb.Append(Courses.LinkAt(videos[v].Watch, at) is { } link ? $"[Video {first + v} at {PublishSheet.Clock(at)}]({link})" : $"Video {first + v} at {PublishSheet.Clock(at)}").Append("\n\n");
                if (m.Instead is { Length: > 0 } instead) sb.Append(instead.Trim()).Append("\n\n");
                if (m.Wrong is { Length: > 0 } wrong) sb.Append("Avoid this:\n\n```").Append(language).Append('\n').Append(wrong.TrimEnd()).Append("\n```\n\n");
                if (m.Right is { Length: > 0 } right) sb.Append("Do this:\n\n```").Append(language).Append('\n').Append(right.TrimEnd()).Append("\n```\n\n");
            }
        }
        return sb.ToString().TrimEnd() + "\n";
    }

    /// <summary>When a scene of the composition as written (from 0) starts in the finished video, where cards may stand before it.</summary>
    private static double? Start(CompositionTimeline t, int scene)
    {
        int i = t.Composition.Scenes.FindIndex(s => s.Number == scene + 1 && s.CutAt is null);
        if (i < 0 && t.Composition.Scenes.All(s => s.Number is null)) i = scene;
        return i >= 0 && i < t.Starts.Count ? t.Starts[i] : null;
    }

    /// <param name="files">The course's other files beside the page: its flashcards and the page to print at the end.</param>
    public static string Html(VideoPlaylist playlist, IReadOnlyList<CourseVideo> videos, IReadOnlyList<TestQuestion> test, IReadOnlyList<(string File, string Text)> files, string accent = "#1D4ED8")
    {
        int first = Math.Max(1, playlist.Course?.First ?? 1);
        string title = TitleMarks.Plain(playlist.Title ?? "Course").Trim();
        double seconds = videos.Sum(v => v.Timeline.Duration);
        var glossary = Handouts.Glossary(videos.Select(v => v.Composition).ToList(), videos.Select(v => v.Timeline).ToList());
        var stops = CourseMap.Of(videos.Select(v => v.Composition).ToList());
        var mistakes = videos.Select((v, i) => (Video: i, Found: Handouts.Mistakes(v.Composition))).Where(x => x.Found.Count > 0).ToList();
        string? Link(int v, double at) => Courses.LinkAt(videos[v].Watch, at);
        static string E(string? text) => WebUtility.HtmlEncode(text ?? "");
        string Place(int v, double? at) => at is { } s && Link(v, s) is { } link ? $"<a href=\"{E(link)}\">Video {first + v}, {PublishSheet.Clock(s)}</a>" : $"Video {first + v}" + (at is { } when ? $", {PublishSheet.Clock(when)}" : "");

        var sb = new StringBuilder();
        sb.Append("<!DOCTYPE html>\n<html lang=\"en\">\n<head>\n<meta charset=\"utf-8\">\n<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\n<title>").Append(E(title)).Append("</title>\n<style>\n").Append(Style.Replace("ACCENT", accent, StringComparison.Ordinal)).Append("</style>\n</head>\n<body>\n<header>\n<h1>").Append(E(title)).Append("</h1>\n");
        if (playlist.Description is { Length: > 0 } about) sb.Append("<p>").Append(E(about.Trim()).Replace("\n", "<br>")).Append("</p>\n");
        int minutes = (int)Math.Round(seconds / 60);
        sb.Append("<p class=\"facts\">").Append(videos.Count).Append(videos.Count == 1 ? " video, " : " videos, ").Append(minutes >= 60 ? $"{minutes / 60} h {minutes % 60} min" : $"{Math.Max(1, minutes)} min").Append("</p>\n<nav>");
        var parts = new List<(string Id, string Name)> { ("map", "Map"), ("videos", "Videos") };
        if (glossary.Count > 0) parts.Add(("terms", "Key terms"));
        if (test.Count > 0) parts.Add(("test", "Test yourself"));
        if (mistakes.Count > 0) parts.Add(("mistakes", "Common mistakes"));
        sb.Append(string.Concat(parts.Select(p => $"<a href=\"#{p.Id}\">{p.Name}</a>"))).Append(string.Concat(files.Select(f => $"<a href=\"{E(PlayerPage.Address(f.File))}\">{E(f.Text)}</a>"))).Append("</nav>\n</header>\n<main>\n");

        sb.Append("<section id=\"map\">\n<h2>Map</h2>\n");
        sb.Append(stops.Any(s => s.After.Count > 0) ? "<p class=\"soft\">An arrow goes from what comes first to what builds on it.</p>\n" : "").Append("<div class=\"map\">")
          .Append(CourseMap.Svg(videos.Select(v => v.Composition).ToList(), Enumerable.Range(0, videos.Count).Select(i => (string?)$"#video-{first + i}").ToList(), accent, first)).Append("</div>\n</section>\n");

        sb.Append("<section id=\"videos\">\n<h2>Videos</h2>\n");
        for (int v = 0; v < videos.Count; v++)
        {
            var (c, t) = (videos[v].Composition, videos[v].Timeline);
            string name = videos[v].Title(first + v);
            sb.Append("<article id=\"video-").Append(first + v).Append("\">\n");
            if (videos[v].Thumbnail is { } picture)
                sb.Append(Watch(v) is { } to ? $"<a class=\"picture\" href=\"{E(to)}\">" : "<span class=\"picture\">").Append($"<img src=\"{E(PlayerPage.Address(picture))}\" alt=\"\" loading=\"lazy\">").Append(Watch(v) is not null ? "</a>\n" : "</span>\n");
            sb.Append("<div>\n<h3>").Append(first + v).Append(". ").Append(Watch(v) is { } watch ? $"<a href=\"{E(watch)}\">{E(name)}</a>" : E(name)).Append(" <span class=\"soft\">").Append(PublishSheet.Clock(t.Duration)).Append("</span></h3>\n");
            if (c.Description is { Length: > 0 } text) sb.Append("<p>").Append(E(text.Trim().Split("\n\n")[0]).Replace("\n", " ")).Append("</p>\n");
            if (stops[v].After.Count > 0) sb.Append("<p class=\"soft\">Watch first: ").Append(string.Join(", ", stops[v].After.Select(a => $"<a href=\"#video-{first + a}\">{E(videos[a].Title(first + a))}</a>"))).Append("</p>\n");
            if ((c.Tools ?? new()).Concat(stops[v].Outside).ToList() is { Count: > 0 } need) sb.Append("<p class=\"soft\">You need: ").Append(E(string.Join(", ", need))).Append("</p>\n");
            var chapters = t.ChapterList();
            if (chapters.Count > 1)
                sb.Append("<details><summary>").Append(chapters.Count).Append(" chapters</summary>\n<ul>\n").Append(string.Concat(chapters.Select(x => $"<li>{(Link(v, x.Start) is { } l ? $"<a href=\"{E(l)}\">{PublishSheet.Clock(x.Start)}</a>" : PublishSheet.Clock(x.Start))} {E(x.Label)}</li>\n"))).Append("</ul></details>\n");
            if (videos[v].Practice is { Count: > 0 } practice)
                sb.Append("<details><summary>Practice files</summary>\n<ul>\n").Append(string.Concat(practice.Select(f => $"<li><a href=\"{E(PlayerPage.Address(f))}\">{E(f[(f.IndexOf('/', StringComparison.Ordinal) + 1)..])}</a></li>\n"))).Append("</ul></details>\n");
            sb.Append("</div>\n</article>\n");
        }
        sb.Append("</section>\n");

        if (glossary.Count > 0)
        {
            sb.Append("<section id=\"terms\">\n<h2>Key terms</h2>\n<input type=\"search\" placeholder=\"Find a term\" aria-label=\"Find a term\">\n<table>\n<thead><tr><th>Term</th><th>What it means</th><th>Where</th></tr></thead>\n<tbody>\n");
            foreach (var g in glossary)
                sb.Append("<tr><td><strong>").Append(E(g.Term)).Append("</strong>").Append(g.Say is { Length: > 0 } say ? $"<br><span class=\"soft\">say: {E(say)}</span>" : "").Append("</td><td>").Append(E(g.Meaning)).Append("</td><td>").Append(Place(g.Video - 1, g.At)).Append("</td></tr>\n");
            sb.Append("</tbody>\n</table>\n</section>\n");
        }
        if (test.Count > 0)
        {
            sb.Append("<section id=\"test\">\n<h2>Test yourself</h2>\n<ol class=\"test\">\n");
            foreach (var q in test)
                sb.Append("<li>").Append(E(q.Question)).Append("\n<ol type=\"A\">").Append(string.Concat(q.Choices.Select(x => $"<li>{E(x)}</li>"))).Append("</ol>\n<details><summary>Answer</summary><p>").Append(E(q.Answer)).Append(q.Note is { Length: > 0 } note ? ". " + E(note) : "").Append(" (").Append(Place(q.Video, q.At)).Append(")</p></details></li>\n");
            sb.Append("</ol>\n</section>\n");
        }
        if (mistakes.Count > 0)
        {
            sb.Append("<section id=\"mistakes\">\n<h2>Common mistakes</h2>\n");
            foreach (var (v, found) in mistakes)
                foreach (var m in found)
                {
                    sb.Append("<h3>").Append(E(m.What)).Append(" <span class=\"soft\">").Append(Place(v, Start(videos[v].Timeline, m.Scene))).Append("</span></h3>\n");
                    if (m.Instead is { Length: > 0 } instead) sb.Append("<p>").Append(E(instead).Replace("\n", "<br>")).Append("</p>\n");
                    if (m.Wrong is { Length: > 0 } wrong) sb.Append("<pre class=\"bad\"><code>").Append(E(wrong.TrimEnd())).Append("</code></pre>\n");
                    if (m.Right is { Length: > 0 } right) sb.Append("<pre class=\"good\"><code>").Append(E(right.TrimEnd())).Append("</code></pre>\n");
                }
            sb.Append("</section>\n");
        }
        sb.Append("</main>\n");
        if (glossary.Count > 0)
            sb.Append("<script>\ndocument.querySelector('#terms input').oninput = e => { const q = e.target.value.trim().toLowerCase(); for (const r of document.querySelectorAll('#terms tbody tr')) r.hidden = !!q && !r.textContent.toLowerCase().includes(q); };\n</script>\n");
        return sb.Append("</body>\n</html>\n").ToString();

        string? Watch(int v) => videos[v].Watch is { Length: > 0 } w ? PlayerPage.Address(w) : null;
    }

    private const string Style = """
        :root { color-scheme: light dark; --ink: #1b2430; --soft: #5b6675; --line: #dfe4ea; --panel: #f6f8fa; --page: #ffffff; --accent: ACCENT; }
        @media (prefers-color-scheme: dark) { :root { --ink: #e8ecf2; --soft: #a3adba; --line: #323b47; --panel: #1a212a; --page: #12171e; } }
        * { box-sizing: border-box; } html { scroll-behavior: smooth; }
        body { margin: 0; font: 16.5px/1.6 "Segoe UI", system-ui, sans-serif; color: var(--ink); background: var(--page); }
        header, main { max-width: 1080px; margin: 0 auto; padding: 0 20px; } header { padding-top: 48px; } main { padding-bottom: 96px; }
        h1 { font-size: 2.2rem; line-height: 1.2; margin: 0 0 .4em; } h2 { font-size: 1.5rem; margin: 2.4em 0 .6em; } h3 { font-size: 1.12rem; margin: 0 0 .3em; }
        a { color: var(--accent); } .soft, .facts { color: var(--soft); font-weight: 400; } .soft { font-size: .92em; }
        nav { display: flex; flex-wrap: wrap; gap: 6px 20px; border-bottom: 1px solid var(--line); padding: 4px 0 14px; }
        .map { overflow-x: auto; } .map svg { max-width: 100%; height: auto; min-width: 560px; }
        article { display: grid; grid-template-columns: 240px 1fr; gap: 20px; padding: 20px 0; border-top: 1px solid var(--line); } article > div:only-child { grid-column: 1 / -1; }
        article p { margin: .3em 0; } .picture img { width: 100%; border-radius: 6px; display: block; }
        details { margin: .5em 0; } summary { cursor: pointer; color: var(--accent); } details ul { margin: .3em 0; padding-left: 1.2em; }
        input { width: min(360px, 100%); padding: 8px 10px; margin: 0 0 12px; font: inherit; color: inherit; background: var(--page); border: 1px solid var(--line); border-radius: 6px; }
        table { border-collapse: collapse; width: 100%; } th, td { text-align: left; vertical-align: top; padding: 9px 10px; border-bottom: 1px solid var(--line); } td:last-child { white-space: nowrap; }
        .test > li { margin: 0 0 1.4em; font-weight: 600; } .test ol, .test details { font-weight: 400; } .test ol { margin: .3em 0; }
        pre { margin: .5em 0 1em; padding: 12px 14px; overflow-x: auto; background: var(--panel); border: 1px solid var(--line); border-radius: 6px; font: .92em/1.5 Consolas, "Cascadia Mono", monospace; } .bad { border-left: 4px solid #dc2626; } .good { border-left: 4px solid #16a34a; }
        #mistakes h3 { margin-top: 1.6em; } :target { scroll-margin-top: 16px; }
        @media (max-width: 700px) { article { grid-template-columns: 1fr; } header { padding-top: 24px; } td:last-child { white-space: normal; } }
        @media print { nav, input { display: none; } article, li, tr { break-inside: avoid; } }

        """;
}
