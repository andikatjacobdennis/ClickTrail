using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace ClickTrail.Core.Video;

public enum ArticlePart { Heading, Words, List, Code, Picture, Question, Table }

/// <summary>
/// One part of an article. Words may hold <c>`code`</c> and <c>*stress*</c>. A heading has a level and may link to its
/// moment in the video; a picture is the video at <see cref="At"/>, described in words; a question keeps its answer.
/// </summary>
public sealed record ArticleBlock(ArticlePart Part, string Text)
{
    public int Level { get; init; } = 2;
    public IReadOnlyList<string> Items { get; init; } = Array.Empty<string>();
    public IReadOnlyList<IReadOnlyList<string>> Rows { get; init; } = Array.Empty<IReadOnlyList<string>>();
    public string? Language { get; init; }
    /// <summary>A picture's moment, or the moment a heading's chapter starts (seconds).</summary>
    public double? At { get; init; }
    /// <summary>A picture's file, inside the article's folder.</summary>
    public string? File { get; init; }
    /// <summary>A code block's name ("Program.cs"), or a question's answer.</summary>
    public string? Note { get; init; }
}

/// <summary>
/// An article from a video: its chapters as headings, its words as paragraphs, its code and commands as blocks, a still
/// of each drawing, its questions with their answers folded away, and its key terms at the end.
/// </summary>
public static partial class Article
{
    public const string PictureFolder = "pictures";

    /// <param name="c">The composition as written.</param>
    /// <param name="t">The video as it is laid out, timed with its narration.</param>
    public static IReadOnlyList<ArticleBlock> Of(VideoComposition c, CompositionTimeline t)
    {
        var made = new List<ArticleBlock>();
        var words = new List<string>();
        // Every name with a dot or a sign the code of this video has, to write "order dot Amount" as the code does.
        var written = Written(c.Scenes.Select(s => string.Join("\n", new[] { s.Code, s.Before, s.Wrong }.Concat(s.Steps.Select(x => x.Command)).OfType<string>())));
        string? lastCode = null;
        void Flush()
        {
            if (words.Count > 0) made.Add(new ArticleBlock(ArticlePart.Words, string.Join(" ", words)));
            words.Clear();
        }
        void Add(ArticleBlock block) { Flush(); made.Add(block); }

        made.Add(new ArticleBlock(ArticlePart.Heading, (c.PlainTitle ?? "Lesson").Trim()) { Level = 1, At = c.Url is { Length: > 0 } ? 0 : null });
        foreach (var paragraph in About(c.Description)) made.Add(new ArticleBlock(ArticlePart.Words, paragraph));
        if (c.Goals?.Items is { Count: > 0 } goals) made.Add(new ArticleBlock(ArticlePart.List, c.Goals.Title.Trim()) { Items = goals.Select(g => g.Trim()).ToList() });
        if (PublishSheet.Needed(c) is { Count: > 0 } needed) made.Add(new ArticleBlock(ArticlePart.List, "What you need") { Items = needed });

        var scenes = t.Composition.Scenes;
        int pictures = 0;
        for (int i = 0; i < scenes.Count; i++)
        {
            var s = scenes[i];
            // The way in and out, a hook shown twice, and cards made only for the video are left to the video.
            if (s.Role is "intro" or "outro" || s.Layout == CardLayout.EndScreen || s.CutAt is not null) continue;
            bool ours = !s.NoRecording;
            if (s.Chapter is { Length: > 0 } chapter && (ours || s.Choices is { Count: > 0 })) Add(new ArticleBlock(ArticlePart.Heading, TitleMarks.Plain(chapter).Trim()) { Level = 2, At = t.Starts[i] });
            if (!ours && s.Choices is not { Count: > 0 }) continue;
            if (ours && InCode(Inline(s.Narration), written) is { Length: > 0 } said) words.Add(said);

            switch (s.Kind)
            {
                case SceneKind.Card when s.Choices is { Count: > 0 } choices:
                    Add(new ArticleBlock(ArticlePart.Question, TitleMarks.Plain(s.Title ?? "Question").Trim())
                    {
                        Items = choices, Note = s.Answer is { } right && right >= 1 && right <= choices.Count
                            ? $"{(char)('A' + right - 1)}) {choices[right - 1]}" + (s.AnswerNote is { Length: > 0 } why ? ". " + why.Trim() : "") : null,
                    });
                    break;
                case SceneKind.Card when s.Try:
                    Add(new ArticleBlock(ArticlePart.List, "Try it: " + TitleMarks.Plain(s.Title ?? "").Trim()) { Items = s.Points.Select(p => p.Text.Trim()).ToList() });
                    break;
                case SceneKind.Card when s.Points.Count > 0:
                    Add(new ArticleBlock(ArticlePart.List, TitleMarks.Plain(s.Title ?? "").Trim()) { Items = s.Points.Select(p => p.Text.Trim()).ToList() });
                    break;
                case SceneKind.Card: break;   // a title on its own: the words say it
                case SceneKind.Code when s.Code is { } code:
                {
                    if (Grows(scenes, i)) break;   // the next scene shows this code with more in it
                    // The same code talked about again: it is above already.
                    if (s.Wrong is null && !s.Bug && Clean(code) == lastCode) break;
                    lastCode = Clean(code);
                    string? name = s.Title is { Length: > 0 } title ? TitleMarks.Plain(title).Trim() : null;
                    if (s.Wrong is { Length: > 0 } wrong)
                    {
                        Add(new ArticleBlock(ArticlePart.Code, Clean(wrong)) { Language = s.Language, Note = "Avoid this" });
                        Add(new ArticleBlock(ArticlePart.Code, Clean(code)) { Language = s.Language, Note = "Do this" });
                    }
                    else if (s.Bug && s.Before is { } before)
                    {
                        Add(new ArticleBlock(ArticlePart.Code, Clean(before)) { Language = s.Language, Note = "Find the bug" });
                        Add(new ArticleBlock(ArticlePart.Code, Clean(code)) { Language = s.Language, Note = "Fixed" });
                    }
                    else Add(new ArticleBlock(ArticlePart.Code, Clean(code)) { Language = s.Language, Note = name });
                    break;
                }
                case SceneKind.Terminal:
                {
                    var lines = TerminalText.Written(s);
                    if (lines.Count > 0) Add(new ArticleBlock(ArticlePart.Code, string.Join("\n", lines).TrimEnd()) { Language = "text", Note = s.Title is { Length: > 0 } shell ? TitleMarks.Plain(shell).Trim() : null });
                    break;
                }
                default:
                {
                    pictures++;
                    string alt = SceneWords.For(s) ?? (s.Caption is { Length: > 0 } caption ? TitleMarks.Plain(caption) : s.Title is { Length: > 0 } title ? TitleMarks.Plain(title) : "A picture from the video");
                    Add(new ArticleBlock(ArticlePart.Picture, alt) { At = SlideSet.BestMoment(t, i), File = $"{PictureFolder}/{pictures:00}-{Slug(s.Title ?? s.Caption ?? s.Kind.ToString())}.png" });
                    break;
                }
            }
        }
        Flush();
        var graded = Courses.Graded(c);
        if (graded.Count > 0)
        {
            made.Add(new ArticleBlock(ArticlePart.Heading, "Exercises"));
            foreach (var e in graded)
            {
                made.Add(new ArticleBlock(ArticlePart.Heading, TitleMarks.Plain(e.Title).Trim() + (e.Level is { Length: > 0 } level ? $" ({level.Trim().ToLowerInvariant()})" : "")) { Level = 3 });
                if (e.Task is { Length: > 0 } task) made.Add(new ArticleBlock(ArticlePart.Words, task.Trim()));
                if (e.Start is { Length: > 0 } start) made.Add(new ArticleBlock(ArticlePart.Code, Clean(start)) { Language = e.Language, Note = e.FileName });
                if (e.Steps is { Count: > 0 } || e.Solution is { Length: > 0 } || e.Hint is { Length: > 0 })
                    made.Add(new ArticleBlock(ArticlePart.Question, "") { Note = string.Join("\n", new[] { e.Hint is { Length: > 0 } hint ? "Hint: " + hint.Trim() : null }.Concat((e.Steps ?? new()).Select((x, k) => $"{k + 1}. {x.Trim()}")).OfType<string>()), Items = e.Solution is { Length: > 0 } solution ? new[] { Clean(solution) } : Array.Empty<string>(), Language = e.Language ?? "text" });
            }
        }
        if (c.Terms?.Where(x => x.Term.Trim().Length > 0).ToList() is { Count: > 0 } terms)
        {
            made.Add(new ArticleBlock(ArticlePart.Heading, "Key terms"));
            made.Add(new ArticleBlock(ArticlePart.Table, "") { Items = new[] { "Term", "What it means" }, Rows = terms.Select(x => (IReadOnlyList<string>)new[] { x.Term.Trim(), x.Meaning.Trim() }).ToList() });
        }
        if (PublishSheet.Credits(c) is { Count: > 0 } credits) { made.Add(new ArticleBlock(ArticlePart.Heading, "Credits")); made.Add(new ArticleBlock(ArticlePart.List, "") { Items = credits }); }
        return made;
    }

    /// <summary>Whether the next scene shows this code again with more added: the article shows it once, whole.</summary>
    internal static bool Grows(IReadOnlyList<Scene> scenes, int i) =>
        i + 1 < scenes.Count && scenes[i] is { Kind: SceneKind.Code, Code: { } code, Wrong: null, Bug: false } && scenes[i + 1] is { Kind: SceneKind.Code, Code: { } next, Wrong: null, Bug: false }
        && Clean(next) is var later && later.Length > Clean(code).Length && Clean(code).Split('\n').All(line => later.Contains(line, StringComparison.Ordinal));

    private static string Clean(string code) => code.Replace("\r\n", "\n").Replace("\t", "    ").TrimEnd();

    /// <summary>
    /// What a description says about the video, without what belongs under a video only: links, hashtags, "chapters" and
    /// the places to fill in.
    /// </summary>
    internal static IEnumerable<string> About(string? description)
    {
        foreach (var paragraph in Regex.Split((description ?? "").Trim(), @"\r?\n\s*\r?\n", RegexOptions.CultureInvariant))
        {
            string text = Regex.Replace(paragraph, @"\s+", " ", RegexOptions.CultureInvariant).Trim();
            if (text.Length == 0) continue;
            if (Regex.IsMatch(text, @"https?://|www\.|\{[a-z]+\}", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) continue;
            if (text.Split(' ').All(w => w.StartsWith('#')) || Regex.IsMatch(text, @"^(chapters|links|credits|\d{1,2}:\d{2})\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) continue;
            yield return text;
        }
    }

    /// <summary>The names code has with a dot or a sign in them ("order.Amount", "b++"), by how they are said ("order dot amount").</summary>
    internal static IReadOnlyDictionary<string, string> Written(IEnumerable<string> code)
    {
        var made = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var text in code)
            foreach (Match m in Regex.Matches(text, @"[A-Za-z_]\w*(?:\.[A-Za-z_]\w*)*(?:\+\+|--)?", RegexOptions.CultureInvariant))
            {
                var parts = m.Value.Split('.');
                // Every stretch of a longer name too: "x.Count" of "x.Count.ToString", and "x.Count" of "x.Count++".
                for (int from = 0; from < parts.Length; from++)
                    for (int to = from; to < parts.Length; to++)
                    {
                        string name = string.Join(".", parts[from..(to + 1)]), bare = name.TrimEnd('+', '-');
                        if (name.Length > bare.Length) made.TryAdd(Said(name), name);
                        if (bare.Contains('.')) made.TryAdd(Said(bare), bare);
                    }
            }
        return made;

        static string Said(string name) => name.Replace(".", " dot ", StringComparison.Ordinal).Replace("++", " plus plus", StringComparison.Ordinal).Replace("--", " minus minus", StringComparison.Ordinal);
    }

    /// <summary>Words said as code is read aloud, written as code: "set order dot Amount" is "set `order.Amount`" when the video's code has it.</summary>
    internal static string InCode(string words, IReadOnlyDictionary<string, string> written) =>
        written.Count == 0 ? words : Regex.Replace(words, @"(?<![\w`.])[A-Za-z_]\w*(?:(?: dot [A-Za-z_]\w*)+(?: plus plus| minus minus)?| plus plus| minus minus)(?![\w`])", m =>
            written.TryGetValue(m.Value, out var code) ? $"`{code}`" : m.Value, RegexOptions.CultureInvariant);

    [GeneratedRegex(@"\[/?(?:slow|fast|soft|stress)\]|\s*\[pause(?:\s+\d+(?:\.\d+)?\s*s?)?\]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SpeechMarks();

    /// <summary>A narration as written text: the marks for the voice are gone, code and stressed words keep theirs.</summary>
    internal static string Inline(string? narration) => narration is null ? "" : Regex.Replace(SpeechMarks().Replace(narration, ""), @"\s+", " ", RegexOptions.CultureInvariant).Trim();

    /// <summary>A title as part of a file name or an address: small letters, digits and hyphens.</summary>
    public static string Slug(string title)
    {
        var parts = Regex.Matches(TitleMarks.Plain(title).ToLowerInvariant(), @"[a-z0-9]+", RegexOptions.CultureInvariant).Select(m => m.Value).Take(6);
        string slug = string.Join("-", parts);
        return slug.Length == 0 ? "picture" : slug.Length > 40 ? slug[..40].TrimEnd('-') : slug;
    }

    private static string Clock(double seconds) => PublishSheet.Clock(seconds);

    // ------------------------------------------------------------------------------------------------ Markdown

    public static string Markdown(IReadOnlyList<ArticleBlock> blocks, string? url = null)
    {
        var sb = new StringBuilder();
        foreach (var b in blocks)
        {
            switch (b.Part)
            {
                case ArticlePart.Heading:
                    sb.Append(new string('#', b.Level)).Append(' ').Append(Plain(b.Text)).Append("\n\n");
                    if (b.At is { } at && Courses.LinkAt(url, at) is { } link)
                        sb.Append(b.Level == 1 ? $"[Watch the video]({url!.Trim()})" : $"[In the video at {Clock(at)}]({link})").Append("\n\n");
                    break;
                case ArticlePart.Words: sb.Append(Escaped(b.Text)).Append("\n\n"); break;
                case ArticlePart.List:
                    if (b.Text.Length > 0) sb.Append("**").Append(Plain(b.Text)).Append("**\n\n");
                    foreach (var item in b.Items) sb.Append("- ").Append(Escaped(item)).Append('\n');
                    if (b.Items.Count > 0) sb.Append('\n');
                    break;
                case ArticlePart.Code:
                    if (b.Note is { Length: > 0 } name) sb.Append("**").Append(Plain(name)).Append("**\n\n");
                    Fence(b.Text, b.Language);
                    break;
                case ArticlePart.Picture: sb.Append("![").Append(b.Text.Replace("[", "\\[").Replace("]", "\\]")).Append("](").Append(b.File).Append(")\n\n"); break;
                case ArticlePart.Question:
                    if (b.Text.Length > 0)
                    {
                        sb.Append("**").Append(Plain(b.Text)).Append("**\n\n");
                        for (int k = 0; k < b.Items.Count; k++) sb.Append("- ").Append((char)('A' + k)).Append(") ").Append(Escaped(b.Items[k])).Append('\n');
                        sb.Append('\n');
                        if (b.Note is { Length: > 0 } answer) sb.Append("<details>\n<summary>Answer</summary>\n\n").Append(Escaped(answer)).Append("\n\n</details>\n\n");
                    }
                    else
                    {
                        sb.Append("<details>\n<summary>Help and solution</summary>\n\n");
                        if (b.Note is { Length: > 0 } help) sb.Append(string.Join("  \n", help.Split('\n').Select(Escaped))).Append("\n\n");
                        if (b.Items.Count > 0) Fence(b.Items[0], b.Language);
                        sb.Append("</details>\n\n");
                    }
                    break;
                case ArticlePart.Table:
                    sb.Append("| ").Append(string.Join(" | ", b.Items)).Append(" |\n|").Append(string.Concat(Enumerable.Repeat("---|", b.Items.Count))).Append('\n');
                    foreach (var row in b.Rows) sb.Append("| ").Append(string.Join(" | ", row.Select(x => Escaped(x).Replace("|", "\\|")))).Append(" |\n");
                    sb.Append('\n');
                    break;
            }
        }
        return sb.ToString().TrimEnd() + "\n";

        void Fence(string code, string? language)
        {
            // A fence longer than any run of backticks inside.
            string fence = new('`', Math.Max(3, Regex.Matches(code, "`+").Select(m => m.Length + 1).DefaultIfEmpty(3).Max()));
            sb.Append(fence).Append(language is { Length: > 0 } l ? l.Trim() : "").Append('\n').Append(code).Append('\n').Append(fence).Append("\n\n");
        }
        static string Plain(string text) => text.Replace("<", "&lt;").Replace("\n", " ");
        // Outside code, a "<" would start a tag.
        static string Escaped(string text) => string.Concat(Regex.Split(MathInText.ForMarkdown(text), "(`[^`]+`)").Select(p => p.Length > 1 && p[0] == '`' ? p : p.Replace("<", "&lt;")));
    }

    // ------------------------------------------------------------------------------------------------ a web page

    /// <summary>The article as one web page with its look in it, to publish or to print.</summary>
    public static string Html(IReadOnlyList<ArticleBlock> blocks, string? url = null, string accent = "#1D4ED8")
    {
        var sb = new StringBuilder();
        string title = blocks.FirstOrDefault(b => b is { Part: ArticlePart.Heading, Level: 1 })?.Text ?? "Lesson";
        sb.Append("<!DOCTYPE html>\n<html lang=\"en\">\n<head>\n<meta charset=\"utf-8\">\n<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\n<title>").Append(E(title)).Append("</title>\n<style>\n").Append(Style.Replace("ACCENT", accent)).Append("</style>\n</head>\n<body>\n<article>\n");
        foreach (var b in blocks)
        {
            switch (b.Part)
            {
                case ArticlePart.Heading:
                    sb.Append("<h").Append(b.Level).Append(b.Level == 2 ? $" id=\"{Slug(b.Text)}\"" : "").Append('>').Append(E(b.Text)).Append("</h").Append(b.Level).Append(">\n");
                    if (b.At is { } at && Courses.LinkAt(url, at) is { } link)
                        sb.Append("<p class=\"at\"><a href=\"").Append(E(b.Level == 1 ? url!.Trim() : link)).Append("\">").Append(b.Level == 1 ? "Watch the video" : "In the video at " + Clock(at)).Append("</a></p>\n");
                    break;
                case ArticlePart.Words: sb.Append("<p>").Append(Marked(b.Text)).Append("</p>\n"); break;
                case ArticlePart.List:
                    if (b.Text.Length > 0) sb.Append("<p class=\"lead\">").Append(E(b.Text)).Append("</p>\n");
                    if (b.Items.Count > 0) sb.Append("<ul>\n").Append(string.Concat(b.Items.Select(x => "<li>" + Marked(x) + "</li>\n"))).Append("</ul>\n");
                    break;
                case ArticlePart.Code:
                    sb.Append("<figure class=\"code").Append(b.Note == "Avoid this" ? " bad" : b.Note is "Do this" or "Fixed" ? " good" : "").Append("\">");
                    if (b.Note is { Length: > 0 } name) sb.Append("<figcaption>").Append(E(name)).Append("</figcaption>");
                    sb.Append("<pre><code>").Append(E(b.Text)).Append("</code></pre></figure>\n");
                    break;
                case ArticlePart.Picture: sb.Append("<figure><img src=\"").Append(E(b.File ?? "")).Append("\" alt=\"").Append(E(b.Text)).Append("\" loading=\"lazy\"></figure>\n"); break;
                case ArticlePart.Question:
                    sb.Append("<div class=\"question\">\n");
                    if (b.Text.Length > 0)
                    {
                        sb.Append("<p class=\"lead\">").Append(E(b.Text)).Append("</p>\n<ol type=\"A\">\n").Append(string.Concat(b.Items.Select(x => "<li>" + F(x) + "</li>\n"))).Append("</ol>\n");
                        if (b.Note is { Length: > 0 } answer) sb.Append("<details><summary>Answer</summary><p>").Append(F(answer)).Append("</p></details>\n");
                    }
                    else
                    {
                        sb.Append("<details><summary>Help and solution</summary>");
                        if (b.Note is { Length: > 0 } help) sb.Append("<p>").Append(string.Join("<br>", help.Split('\n').Select(F))).Append("</p>");
                        if (b.Items.Count > 0) sb.Append("<pre><code>").Append(E(b.Items[0])).Append("</code></pre>");
                        sb.Append("</details>\n");
                    }
                    sb.Append("</div>\n");
                    break;
                case ArticlePart.Table:
                    sb.Append("<table>\n<tr>").Append(string.Concat(b.Items.Select(x => "<th>" + E(x) + "</th>"))).Append("</tr>\n");
                    foreach (var row in b.Rows) sb.Append("<tr>").Append(string.Concat(row.Select(x => "<td>" + F(x) + "</td>"))).Append("</tr>\n");
                    sb.Append("</table>\n");
                    break;
            }
        }
        sb.Append("</article>\n</body>\n</html>\n");
        return sb.ToString();
    }

    private static string E(string text) => WebUtility.HtmlEncode(text);
    /// <summary>The same, with formulae written in signs ("πr²").</summary>
    private static string F(string text) => E(MathInText.Shown(text));

    /// <summary>Words with <c>`code`</c>, <c>*stress*</c> and formulae as a page shows them.</summary>
    internal static string Marked(string text) => string.Concat(Regex.Split(MathInText.Shown(text), "(`[^`]+`)").Select(p => p.Length > 1 && p[0] == '`' ? "<code>" + E(p[1..^1]) + "</code>"
        : Regex.Replace(E(p), @"(?<![\w*])\*(?=\S)([^*]+?)(?<=\S)\*(?![\w*])", "<em>$1</em>")));

    private const string Style = """
        :root { color-scheme: light dark; --ink: #1b2430; --soft: #55606e; --line: #dfe4ea; --panel: #f5f7fa; --accent: ACCENT; }
        @media (prefers-color-scheme: dark) { :root { --ink: #e8ecf2; --soft: #a3adba; --line: #323b47; --panel: #1b222c; } body { background: #12171e; } }
        body { margin: 0; font: 17px/1.65 "Segoe UI", system-ui, sans-serif; color: var(--ink); }
        article { max-width: 760px; margin: 0 auto; padding: 48px 20px 96px; }
        h1 { font-size: 2.1em; line-height: 1.2; margin: 0 0 .5em; } h2 { font-size: 1.45em; margin: 2.2em 0 .5em; } h3 { font-size: 1.15em; margin: 1.6em 0 .4em; }
        a { color: var(--accent); } .at { margin: -.2em 0 1em; font-size: .88em; }
        .lead { font-weight: 600; margin-bottom: .3em; } ul, ol { margin-top: .3em; } figure { margin: 1.4em 0; } img { max-width: 100%; height: auto; border-radius: 6px; display: block; }
        code { font: .92em Consolas, "Cascadia Mono", monospace; background: var(--panel); padding: .1em .3em; border-radius: 4px; }
        pre { margin: 0; padding: 14px 16px; overflow-x: auto; background: var(--panel); border: 1px solid var(--line); border-radius: 6px; } pre code { background: none; padding: 0; }
        figcaption { font-size: .85em; color: var(--soft); margin: 0 0 .35em; } .bad pre { border-left: 4px solid #dc2626; } .good pre { border-left: 4px solid #16a34a; }
        .question { border: 1px solid var(--line); border-radius: 6px; padding: 4px 18px 12px; margin: 1.4em 0; } summary { cursor: pointer; color: var(--accent); }
        table { border-collapse: collapse; width: 100%; } th, td { text-align: left; vertical-align: top; padding: 8px 10px; border-bottom: 1px solid var(--line); }
        @media print { article { max-width: none; padding: 0; } details { display: block; } }

        """;
}

/// <summary>One slide: the scene it is from, the moment of the video it shows, its name, and the words said over it.</summary>
public sealed record Slide(int Scene, double At, string Title, string Words);

/// <summary>A video's cards, code and drawings as slides for a class: one a scene, each when everything on it has arrived.</summary>
public static class SlideSet
{
    /// <summary>The moment of a scene that shows it best: the one its kind names, or near its end, before the next scene comes in.</summary>
    public static double BestMoment(CompositionTimeline t, int scene)
    {
        double length = t.Lengths[scene], end = Math.Max(length * 0.5, length - 0.4);
        if (t.Lesson(scene)?.Family is { Poster: > 0 and var poster } && poster < end) return t.Starts[scene] + t.SeenTime(scene, poster);
        return t.Starts[scene] + end;
    }

    public static IReadOnlyList<Slide> Of(CompositionTimeline t)
    {
        var scenes = t.Composition.Scenes;
        var made = new List<Slide>();
        for (int i = 0; i < scenes.Count; i++)
        {
            var s = scenes[i];
            // The video's way out, a hook shown twice, and code the next scene shows with more in it make no slide.
            if (s.Role is "outro" || s.Layout == CardLayout.EndScreen || s.CutAt is not null || Article.Grows(scenes, i)) continue;
            string title = s.Title is { Length: > 0 } name ? TitleMarks.Plain(name).Trim() : s.Caption is { Length: > 0 } caption ? TitleMarks.Plain(caption).Trim() : s.Chapter?.Trim() ?? "";
            string words = Regex.Replace(VoiceMarks.Words(s.Narration), @"\s+", " ", RegexOptions.CultureInvariant).Trim();
            // A question is a slide of its own before the one with its answer.
            if (t.RevealAt(i) is { } reveal && reveal > 0.5) made.Add(new Slide(i, t.Starts[i] + Math.Min(t.Lengths[i] - 0.1, reveal - 0.1), title, words));
            made.Add(new Slide(i, BestMoment(t, i), title, t.RevealAt(i) is null ? words : "The answer."));
        }
        return made;
    }
}
