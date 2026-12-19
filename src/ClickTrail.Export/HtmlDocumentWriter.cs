using System.Net;
using System.Text;
using ClickTrail.Core.Model;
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
    public static string Write(RecordingSession session, IReadOnlyDictionary<int, string> imageSources,
        IReadOnlyDictionary<int, string>? missingNotes = null)
    {
        static string H(string? s) => WebUtility.HtmlEncode(s ?? "");
        var sb = new StringBuilder();
        sb.Append("<!DOCTYPE html>\n<html lang=\"en\">\n<head>\n<meta charset=\"utf-8\">\n")
          .Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\n")
          .Append("<meta name=\"generator\" content=\"ClickTrail\">\n")
          .Append($"<title>{H(session.DisplayTitle)}</title>\n<style>\n").Append(Css).Append("</style>\n</head>\n<body>\n<main>\n");

        if (imageSources.TryGetValue(0, out var logo)) sb.Append($"<p class=\"logo\"><img src=\"{H(logo)}\" alt=\"Logo\"></p>\n");
        sb.Append($"<h1>{H(session.DisplayTitle)}</h1>\n");
        if (session.Author is { Length: > 0 }) sb.Append($"<p class=\"byline\">By {H(session.Author)}</p>\n");
        if (session.Summary is { Length: > 0 }) sb.Append($"<p class=\"intro\">{H(session.Summary)}</p>\n");
        sb.Append("<ul class=\"facts\">\n");
        foreach (var (label, value) in StepDetails.ForRecording(session)) sb.Append($"<li><span>{H(label)}</span> {H(value)}</li>\n");
        sb.Append($"<li><span>Steps</span> {session.Steps.Count}</li>\n</ul>\n");

        if (session.Steps.Count > 1)
        {
            sb.Append("<nav aria-label=\"Steps\"><ol class=\"toc\">\n");
            foreach (var s in session.Steps.OrderBy(s => s.Number))
                sb.Append($"<li><a href=\"#step-{s.Number}\">{H(StepText.Heading(s))}</a></li>\n");
            sb.Append("</ol></nav>\n");
        }

        foreach (var s in session.Steps.OrderBy(s => s.Number))
        {
            sb.Append($"<section class=\"step{(s.IsNote ? " note-step" : "")}\" id=\"step-{s.Number}\">\n")
              .Append($"<h2><span class=\"num\">{s.Number}</span> {H(StepText.Heading(s))}</h2>\n");
            if (s.IsNote)
            {
                sb.Append($"<div class=\"note\">{H(s.Description)}</div>\n</section>\n");
                continue;
            }
            if (s.Action != ActionKind.Comment) sb.Append($"<p class=\"action\">{H(EnsurePeriod(s.Description))}</p>\n");
            if (s.Comment is { Length: > 0 }) sb.Append($"<div class=\"note\">{H(s.Comment)}</div>\n");

            if (imageSources.TryGetValue(s.Number, out var src))
            {
                // A picture inside the page (single-file HTML) is written once: as a link too, it would double the
                // file's size, and browsers do not open such links anyway.
                var img = $"<img src=\"{H(src)}\" alt=\"Screenshot for step {s.Number}\" loading=\"lazy\">";
                sb.Append(src.StartsWith("data:", StringComparison.OrdinalIgnoreCase) ? "<figure>" + img : $"<figure><a href=\"{H(src)}\">{img}</a>");
                if (s.RedactedAreas > 0) sb.Append("<figcaption>Parts of this screenshot were redacted.</figcaption>");
                sb.Append("</figure>\n");
            }
            else
            {
                var reason = missingNotes is not null && missingNotes.TryGetValue(s.Number, out var n) ? n : StepText.ScreenshotUnavailableReason(s);
                sb.Append($"<p class=\"missing\">No screenshot is available for this step. {H(reason)}</p>\n");
            }

            var details = StepDetails.For(s, session.StartedAt);
            if (details.Count > 0)
            {
                sb.Append("<details open><summary>Additional details</summary>\n<table>\n");
                foreach (var (label, value) in details) sb.Append($"<tr><th scope=\"row\">{H(label)}</th><td>{H(value)}</td></tr>\n");
                sb.Append("</table>\n</details>\n");
            }
            sb.Append("</section>\n");
        }
        sb.Append("<footer>Made with ClickTrail. Screenshots show what was on the screen; review before sharing.</footer>\n")
          .Append("</main>\n</body>\n</html>\n");
        return sb.ToString();
    }

    private static string EnsurePeriod(string s) => s.EndsWith('.') || s.EndsWith('…') ? s : s + ".";

    private const string Css = """
        :root{--bg:#fff;--fg:#1a1a1a;--muted:#5c5c5c;--accent:#005fb8;--card:#f5f7fa;--line:#e1e4e8}
        @media (prefers-color-scheme:dark){:root{--bg:#1c1c1c;--fg:#f0f0f0;--muted:#a6a6a6;--accent:#60cdff;--card:#262626;--line:#3a3a3a}}
        *{box-sizing:border-box}body{margin:0;background:var(--bg);color:var(--fg);font:15px/1.55 "Segoe UI",system-ui,sans-serif}
        main{max-width:960px;margin:0 auto;padding:32px 24px 48px}
        h1{font-size:2rem;margin:0 0 4px;color:var(--accent)}.byline{color:var(--muted);margin:0 0 8px}.intro{white-space:pre-wrap}
        .facts{list-style:none;padding:0;margin:12px 0 20px;display:flex;flex-wrap:wrap;gap:6px 18px;color:var(--muted);font-size:.9rem}
        .facts span{font-weight:600}
        .toc{columns:2;gap:32px;padding-left:22px;margin:0 0 28px}.toc a{color:var(--accent);text-decoration:none}
        .step{border-top:1px solid var(--line);padding:22px 0 8px}
        h2{font-size:1.2rem;margin:0 0 8px;display:flex;gap:10px;align-items:baseline}
        .num{background:var(--accent);color:var(--bg);border-radius:999px;min-width:1.8em;padding:0 .5em;text-align:center;font-size:.9rem}
        .action{margin:0 0 8px}.note{border-left:3px solid var(--accent);background:var(--card);padding:8px 12px;margin:8px 0;white-space:pre-wrap}
        figure{margin:10px 0}img{max-width:100%;border:1px solid var(--line);border-radius:6px}figcaption,.missing{color:var(--muted);font-style:italic}
        details{background:var(--card);border-radius:6px;padding:6px 12px;margin:8px 0 6px;font-size:.88rem}summary{cursor:pointer;color:var(--muted)}
        table{border-collapse:collapse;margin-top:4px}th{text-align:left;font-weight:500;color:var(--muted);padding:2px 16px 2px 0;vertical-align:top;white-space:nowrap}td{padding:2px 0}
        footer{margin-top:36px;color:var(--muted);font-size:.85rem}
        @media print{.toc{columns:1}details{background:none}a{color:inherit}.step{break-inside:avoid}}

        """;
}
