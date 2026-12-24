using System.Net;
using System.Text;
using ClickTrail.Core.Model;
using ClickTrail.Core.Settings;
using ClickTrail.Core.Text;

namespace ClickTrail.Export;

/// <summary>
/// A modern, self-describing HTML guide: title, introduction, recording facts, then each step with its action, note,
/// screenshot and the additional details directly under it. Works offline, prints cleanly and follows the reader's
/// light/dark preference. All captured text is HTML-encoded.
/// </summary>
public static class HtmlDocumentWriter
{
    /// <param name="imageSources">Step number → value for the img src (a relative path or a data: URI).</param>
    /// <param name="missingNotes">Explanations for steps whose stored screenshot could not be exported.</param>
    /// <param name="look">The template the page is made with; the plain one when not given.</param>
    public static string Write(RecordingSession session, IReadOnlyDictionary<int, string> imageSources,
        IReadOnlyDictionary<int, string>? missingNotes = null, DocumentLook? look = null)
    {
        static string H(string? s) => WebUtility.HtmlEncode(s ?? "");
        look ??= DocumentLook.Plain;
        var words = GuideWords.Of(session);
        // A text that runs the other way than the page says so itself, so that its brackets and full stops stand on the right side.
        string Way(string? text) => Scripts.Other(text, words.RightToLeft) is { } way ? $" dir=\"{way}\"" : "";
        string Within(string text) => Way(text) is { Length: > 0 } way ? $"<bdi{way}>{H(text)}</bdi>" : H(text);
        bool side = look.Layout == DocumentLayout.Side, ticks = look.Layout == DocumentLayout.Checklist;
        var sb = new StringBuilder();
        sb.Append($"<!DOCTYPE html>\n<html lang=\"{H(words.Code)}\"{(words.RightToLeft ? " dir=\"rtl\"" : "")}>\n<head>\n<meta charset=\"utf-8\">\n")
          .Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\n")
          .Append("<meta name=\"generator\" content=\"ClickTrail\">\n")
          .Append($"<title>{H(session.DisplayTitle)}</title>\n<style>\n").Append(Css).Append(words.RightToLeft ? "main [dir=ltr]{text-align:right}main pre[dir=ltr]{text-align:left}main .note[dir=ltr]{border-left:0;border-right:3px solid var(--accent)}\n" : "")
          .Append(CssOf(look, session)).Append("</style>\n</head>\n<body>\n<main>\n");

        if (look.Cover) sb.Append("<header class=\"cover\">\n");
        if (imageSources.TryGetValue(0, out var logo)) sb.Append($"<p class=\"logo\"><img src=\"{H(logo)}\" alt=\"{H(words["Logo"])}\"></p>\n");
        sb.Append($"<h1{Way(session.DisplayTitle)}>{H(session.DisplayTitle)}</h1>\n");
        if (session.Author is { Length: > 0 }) sb.Append($"<p class=\"byline\">{H(words.With("By {0}", session.Author))}</p>\n");
        if (session.Summary is { Length: > 0 }) sb.Append($"<p class=\"intro\"{Way(session.Summary)}>{H(session.Summary)}</p>\n");
        if (look.Facts)
        {
            sb.Append("<ul class=\"facts\">\n");
            foreach (var (label, value) in StepDetails.ForRecording(session, words)) sb.Append($"<li><span>{H(label)}</span> {Within(value)}</li>\n");
            sb.Append($"<li><span>{H(words["Steps"])}</span> {session.Steps.Count}</li>\n</ul>\n");
        }
        if (look.Cover) sb.Append("</header>\n");

        if (session.Steps.Count > 1)
        {
            sb.Append($"<nav aria-label=\"{H(words["Steps"])}\"><ol class=\"toc\">\n");
            foreach (var s in session.Steps.OrderBy(s => s.Number))
                sb.Append($"<li><a href=\"#step-{s.Number}\">{Within(StepText.Heading(s))}</a></li>\n");
            sb.Append("</ol></nav>\n");
        }

        foreach (var s in session.Steps.OrderBy(s => s.Number))
        {
            var tick = ticks && !s.IsNote ? $"<input type=\"checkbox\" class=\"tick\" aria-label=\"{H(words.With("Step {0} — {1}", s.Number, StepText.Heading(s)))}\"> " : "";
            sb.Append($"<section class=\"step{(s.IsNote ? " note-step" : "")}\" id=\"step-{s.Number}\">\n")
              .Append($"<h2>{tick}<span class=\"num\">{s.Number}</span> {Within(StepText.Heading(s))}</h2>\n");
            if (s.IsNote)
            {
                sb.Append($"<div class=\"note\"{Way(s.Description)}>{H(s.Description)}</div>\n</section>\n");
                continue;
            }
            if (side) sb.Append("<div class=\"says\">\n");
            if (s.Action != ActionKind.Comment) sb.Append($"<p class=\"action\"{Way(s.Description)}>{H(Scripts.Sentence(s.Description))}</p>\n");
            if (s.Kept is { IsBlock: true } kept)
                sb.Append($"<div class=\"kept\"><p id=\"text-{s.Number}\">{H(words[kept.Title])}</p>\n<pre dir=\"ltr\" tabindex=\"0\" role=\"region\" aria-labelledby=\"text-{s.Number}\"><code>{H(kept.Text)}</code></pre></div>\n");
            if (s.Comment is { Length: > 0 }) sb.Append($"<div class=\"note\"{Way(s.Comment)}>{H(s.Comment)}</div>\n");
            if (side) sb.Append("</div>\n");

            if (imageSources.TryGetValue(s.Number, out var src))
            {
                // A picture inside the page (single-file HTML) is written once: as a link too, it would double the
                // file's size, and browsers do not open such links anyway.
                var img = $"<img src=\"{H(src)}\" alt=\"{H(words.With("Screenshot for step {0}", s.Number))}\" loading=\"lazy\">";
                sb.Append(src.StartsWith("data:", StringComparison.OrdinalIgnoreCase) ? "<figure>" + img : $"<figure><a href=\"{H(src)}\">{img}</a>");
                if (s.RedactedAreas > 0) sb.Append($"<figcaption>{H(words["Parts of this screenshot were redacted."])}</figcaption>");
                sb.Append("</figure>\n");
            }
            else
            {
                var reason = missingNotes is not null && missingNotes.TryGetValue(s.Number, out var n) ? n : StepText.ScreenshotUnavailableReason(s, words);
                var said = words["No screenshot is available for this step."] + " " + reason;
                sb.Append($"<p class=\"missing\"{Way(said)}>{H(said)}</p>\n");
            }

            var details = look.Details ? StepDetails.For(s, session.StartedAt, words) : Array.Empty<(string, string)>();
            if (details.Count > 0)
            {
                sb.Append($"<details open><summary>{H(words["Additional details"])}</summary>\n<table>\n");
                foreach (var (label, value) in details) sb.Append($"<tr><th scope=\"row\">{H(label)}</th><td{Way(value)}>{H(value)}</td></tr>\n");
                sb.Append("</table>\n</details>\n");
            }
            sb.Append("</section>\n");
        }
        sb.Append($"<footer>{H(words["Made with ClickTrail. Screenshots show what was on the screen; review before sharing."])}</footer>\n")
          .Append("</main>\n</body>\n</html>\n");
        return sb.ToString();
    }

    /// <summary>What a template changes, after the page's usual rules; nothing for the plain one.</summary>
    private static string CssOf(DocumentLook look, RecordingSession session)
    {
        const string dark = "@media (prefers-color-scheme:dark)";
        var css = new StringBuilder();
        if (look.Accent is not null) css.Append($":root{{--accent:{look.AccentOn("#FFFFFF")}}}{dark}{{:root{{--accent:{look.AccentOn("#1C1C1C")}}}}}\n");
        if (look.Headings is not null) css.Append($"h2{{color:{look.HeadingsOn("#FFFFFF")}}}{dark}{{h2{{color:{look.HeadingsOn("#1C1C1C")}}}}}\n");
        if (look.Letters == DocumentLetters.Serif) css.Append("body{font-family:Georgia,\"Times New Roman\",serif;font-size:16px}\n");
        if (!look.Frame) css.Append("figure img{border:0;border-radius:0}\n");
        if (look.Cover)
            css.Append($".cover{{border-top:10px solid {look.Accent ?? "var(--accent)"};padding:30px 0 14px;margin:0 0 20px}}.cover h1{{font-size:2.7rem;line-height:1.15;margin-bottom:12px}}.cover .byline{{font-size:1.1rem}}\n")
               .Append("@media print{.cover{padding-top:26vh;break-after:page}}\n");
        if (look.Layout == DocumentLayout.Side)
            css.Append("@media (min-width:640px){.step{display:grid;grid-template-columns:minmax(0,2fr) minmax(0,3fr);column-gap:26px}.step>*{grid-column:1/-1}.step>.says{grid-column:1}.step>figure,.step>.missing{grid-column:2;margin-top:2px}}\n");
        if (look.Layout == DocumentLayout.Checklist)
            css.Append(".tick{width:1.15rem;height:1.15rem;margin:0;flex:none;align-self:center;accent-color:var(--accent)}figure img{max-width:min(100%,440px)}\n");
        if (look.Header is { Length: > 0 } || look.Footer is { Length: > 0 })
        {
            css.Append("@page{margin:20mm 16mm}\n@page{").Append(Boxes(look.Header, "top")).Append(Boxes(look.Footer, "bottom")).Append("}\n");
            // The cover stands alone, as in the other documents.
            if (look.Cover) css.Append("@page :first{").Append(string.Concat(new[] { "top", "bottom" }.SelectMany(at => new[] { "left", "center", "right" }.Select(side => $"@{at}-{side}{{content:none}}")))).Append("}\n");
        }
        return css.ToString();

        string Boxes(string? line, string at)
        {
            var (left, middle, right) = DocumentLook.Sides(line);
            return string.Concat(new[] { (left, "left"), (middle, "center"), (right, "right") }.Where(p => p.Item1.Length > 0)
                .Select(p => $"@{at}-{p.Item2}{{content:{Content(p.Item1)};font:9pt \"Segoe UI\",system-ui,sans-serif;color:#5c5c5c}}"));
        }

        // The page's number is known only to the browser, so it stands between the pieces of text.
        string Content(string part)
        {
            var made = new List<string>();
            foreach (var piece in System.Text.RegularExpressions.Regex.Split(part, @"(\{pages?\})", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            {
                if (piece.Length == 0) continue;
                if (piece.Equals("{page}", StringComparison.OrdinalIgnoreCase)) made.Add("counter(page)");
                else if (piece.Equals("{pages}", StringComparison.OrdinalIgnoreCase)) made.Add("counter(pages)");
                else made.Add(CssText(Filled(piece)));
            }
            return made.Count == 0 ? "\"\"" : string.Join(" ", made);
        }

        // Spaces beside a page number are part of the line, so only the words are filled in.
        string Filled(string piece) =>
            (piece.StartsWith(' ') ? " " : "") + DocumentLook.Fill(piece, session.DisplayTitle, session.Author, session.StartedAt) + (piece.EndsWith(' ') && piece.Trim().Length > 0 ? " " : "");
    }

    /// <summary>A text in quotation marks for a style sheet: everything that could end it, or the sheet, is written as a code.</summary>
    internal static string CssText(string text)
    {
        var sb = new StringBuilder("\"");
        foreach (var rune in text.EnumerateRunes())
            sb.Append(rune.Value < 0x20 ? " " : rune.Value is '"' or '\\' or '<' or '>' or '&' ? $"\\{rune.Value:X} " : rune.ToString());
        return sb.Append('"').ToString();
    }

    private const string Css = """
        :root{--bg:#fff;--fg:#1a1a1a;--muted:#5c5c5c;--accent:#005fb8;--card:#f5f7fa;--line:#e1e4e8}
        @media (prefers-color-scheme:dark){:root{--bg:#1c1c1c;--fg:#f0f0f0;--muted:#a6a6a6;--accent:#60cdff;--card:#262626;--line:#3a3a3a}}
        *{box-sizing:border-box}body{margin:0;background:var(--bg);color:var(--fg);font:15px/1.55 "Segoe UI",system-ui,sans-serif}
        main{max-width:960px;margin:0 auto;padding:32px 24px 48px}
        h1{font-size:2rem;margin:0 0 4px;color:var(--accent)}.byline{color:var(--muted);margin:0 0 8px}.intro{white-space:pre-wrap}
        .facts{list-style:none;padding:0;margin:12px 0 20px;display:flex;flex-wrap:wrap;gap:6px 18px;color:var(--muted);font-size:.9rem}
        .facts span{font-weight:600}
        .toc{columns:2;gap:32px;padding-inline-start:22px;margin:0 0 28px}.toc a{color:var(--accent);text-decoration:none}
        .step{border-top:1px solid var(--line);padding:22px 0 8px}
        h2{font-size:1.2rem;margin:0 0 8px;display:flex;gap:10px;align-items:baseline}
        .num{background:var(--accent);color:var(--bg);border-radius:999px;min-width:1.8em;padding:0 .5em;text-align:center;font-size:.9rem}
        .action{margin:0 0 8px}.note{border-inline-start:3px solid var(--accent);background:var(--card);padding:8px 12px;margin:8px 0;white-space:pre-wrap}
        .kept{margin:8px 0 12px}.kept p{margin:0 0 4px;font-size:.88rem;font-weight:600;color:var(--muted)}
        pre{margin:0;max-height:34rem;overflow:auto;background:var(--card);border:1px solid var(--line);border-radius:6px;padding:10px 12px;font:13px/1.5 Consolas,"Cascadia Mono",ui-monospace,monospace;tab-size:4;text-align:left}
        pre code{font:inherit}
        figure{margin:10px 0}img{max-width:100%;border:1px solid var(--line);border-radius:6px}figcaption,.missing{color:var(--muted);font-style:italic}
        .logo img{max-height:64px;border:0;border-radius:0}
        details{background:var(--card);border-radius:6px;padding:6px 12px;margin:8px 0 6px;font-size:.88rem}summary{cursor:pointer;color:var(--muted)}
        table{border-collapse:collapse;margin-top:4px}th{text-align:start;font-weight:500;color:var(--muted);padding:2px 0;padding-inline-end:16px;vertical-align:top;white-space:nowrap}td{padding:2px 0}
        footer{margin-top:36px;color:var(--muted);font-size:.85rem}
        @media print{.toc{columns:1}details{background:none}a{color:inherit}.step{break-inside:avoid}pre{max-height:none;overflow:visible;white-space:pre-wrap;overflow-wrap:anywhere}}

        """;
}
