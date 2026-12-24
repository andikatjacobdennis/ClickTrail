using System.Globalization;
using System.Net;
using System.Text;
using ClickTrail.Core.Model;
using ClickTrail.Core.Text;

namespace ClickTrail.Export;

/// <summary>
/// Writes a genuine MHTML document (RFC 2557, multipart/related) containing an HTML review page and the PNG
/// screenshots as base64 MIME parts referenced by Content-ID. This mirrors the reference output (a ZIP holding
/// an .mht file) in structure; it is not a byte-for-byte copy of the original application's document.
/// </summary>
public static class MhtmlDocumentWriter
{
    private const string Crlf = "\r\n";

    public static void Write(Stream output, RecordingSession session, IReadOnlyDictionary<int, string> screenshotFiles,
        CancellationToken cancellationToken, IProgress<int>? progress = null)
    {
        string boundary = "----=_ClickTrail_" + session.Id.ToString("N");
        using var w = new StreamWriter(output, new UTF8Encoding(false), 65536, leaveOpen: true) { NewLine = Crlf };
        var inv = CultureInfo.InvariantCulture;

        w.WriteLine("From: <Saved by ClickTrail>");
        // The recording's own name in the header would need encoding; readers show the page's title.
        w.WriteLine("Subject: Recorded Steps");
        w.WriteLine("Date: " + session.StartedAt.ToString("ddd, dd MMM yyyy HH:mm:ss ", inv) + session.StartedAt.ToString("zzz", inv).Replace(":", ""));
        w.WriteLine("MIME-Version: 1.0");
        w.WriteLine($"Content-Type: multipart/related; type=\"text/html\"; boundary=\"{boundary}\"");
        w.WriteLine();
        w.WriteLine("This is a multi-part message in MIME format.");
        w.WriteLine();

        w.WriteLine("--" + boundary);
        w.WriteLine("Content-Type: text/html; charset=\"utf-8\"");
        w.WriteLine("Content-Transfer-Encoding: base64");
        w.WriteLine("Content-Location: recording.htm");
        w.WriteLine();
        WriteBase64(w, Encoding.UTF8.GetBytes(BuildHtml(session, screenshotFiles)));

        int written = 0;
        foreach (var (number, path) in screenshotFiles.OrderBy(p => p.Key))
        {
            cancellationToken.ThrowIfCancellationRequested();
            w.WriteLine("--" + boundary);
            w.WriteLine("Content-Type: " + ExportImages.MimeType(path));
            w.WriteLine("Content-Transfer-Encoding: base64");
            w.WriteLine($"Content-ID: <{ContentId(number)}>");
            w.WriteLine($"Content-Location: {ExportNaming.ScreenshotFileName(number, ExportImages.Extension(path))}");
            w.WriteLine();
            WriteBase64(w, File.ReadAllBytes(path));
            progress?.Report(++written);
        }
        w.WriteLine("--" + boundary + "--");
        w.Flush();
    }

    private static string ContentId(int number) => $"step-{number:D4}.png@clicktrail.local";

    private static void WriteBase64(StreamWriter w, byte[] data)
    {
        var b64 = Convert.ToBase64String(data);
        for (int i = 0; i < b64.Length; i += 76)
            w.WriteLine(b64.AsSpan(i, Math.Min(76, b64.Length - i)));
        w.WriteLine();
    }

    internal static string BuildHtml(RecordingSession session, IReadOnlyDictionary<int, string> screenshotFiles)
    {
        static string H(string? s) => WebUtility.HtmlEncode(s ?? "");
        var inv = CultureInfo.InvariantCulture;
        var words = GuideWords.Of(session);
        string Way(string? text) => Scripts.Other(text, words.RightToLeft) is { } way ? $" dir=\"{way}\"" : "";
        var sb = new StringBuilder();
        sb.Append($"<!DOCTYPE html>\n<html lang=\"{H(words.Code)}\"{(words.RightToLeft ? " dir=\"rtl\"" : "")}><head><meta charset=\"utf-8\"><title>{H(session.DisplayTitle)}</title>\n");
        sb.Append("<style>body{font-family:'Segoe UI',Tahoma,sans-serif;font-size:10pt;margin:16px;color:#000}")
          .Append("h1{font-size:14pt;color:#1F497D}h2{font-size:12pt;color:#1F497D;margin-top:24px}")
          .Append(".step{margin:12px 0 20px 0}.title{font-weight:bold;background:#E8EEF7;padding:4px 6px}")
          .Append(words.RightToLeft ? "body [dir=ltr]{text-align:right}body pre[dir=ltr]{text-align:left}.comment{border-right" : ".comment{border-left").Append(":3px solid #4F81BD;padding:4px 8px;margin:6px 0;white-space:pre-wrap}")
          .Append("img{max-width:100%;border:1px solid #A0A0A0;margin-top:6px}.missing{font-style:italic;color:#555}")
          .Append(".kept{font-weight:bold;color:#333;font-size:9pt;margin-top:8px}pre{font-family:Consolas,'Courier New',monospace;font-size:9pt;background:#F4F5F7;border:1px solid #D9DCE1;padding:6px 8px;margin:4px 0 8px 0;overflow:auto;text-align:left}")
          .Append("table{border-collapse:collapse}td{padding:").Append(words.RightToLeft ? "2px 0 2px 8px" : "2px 8px 2px 0").Append(";vertical-align:top}")
          .Append(".details{margin-top:6px;color:#333;font-size:9pt}.details td:first-child{color:#555;white-space:nowrap}</style></head><body>\n");
        sb.Append($"<h1{Way(session.DisplayTitle)}>{H(session.DisplayTitle)}</h1>\n");
        if (session.Summary is { Length: > 0 }) sb.Append($"<p style=\"white-space:pre-wrap\"{Way(session.Summary)}>{H(session.Summary)}</p>\n");
        if (session.Author is { Length: > 0 }) sb.Append($"<p>{H(words["Author"])}: {H(session.Author)}</p>\n");
        sb.Append("<p>").Append(H(words["This document contains the steps recorded on this computer, with screenshots where available. Screenshots may show other information that was visible on the screen; review them before sharing."])).Append("</p>\n");
        sb.Append("<table>\n");
        foreach (var (label, value) in StepDetails.ForRecording(session, words))
            sb.Append($"<tr><td>{H(label)}</td><td{Way(value)}>{H(value)}</td></tr>\n");
        sb.Append("</table>\n");
        sb.Append($"<p><a href=\"#steps\">{H(words["Review the recorded steps"])}</a></p>\n");
        sb.Append($"<h2 id=\"steps\">{H(words["Steps"])}</h2>\n");

        foreach (var s in session.Steps.OrderBy(s => s.Number))
        {
            if (s.IsNote)
            {
                sb.Append($"<div class=\"step\" id=\"step{s.Number}\"><div class=\"title\">{H(words.With("Step {0}: {1}", s.Number, words["Note"]))}</div>\n")
                  .Append($"<div class=\"comment\"{Way(s.Description)}>{H(s.Description)}</div></div>\n");
                continue;
            }
            var time = s.Timestamp.ToString("yyyy-MM-dd HH:mm:ss zzz", inv);
            sb.Append($"<div class=\"step\" id=\"step{s.Number}\"><div class=\"title\">{H(words.With("Step {0}: {1}", s.Number, $"({time}) {s.Description}"))}</div>\n");
            if (s.Kept is { IsBlock: true } kept) sb.Append($"<div class=\"kept\">{H(words[kept.Title])}</div>\n<pre dir=\"ltr\">{H(kept.Text)}</pre>\n");
            if (s.Comment is { Length: > 0 }) sb.Append($"<div class=\"comment\"{Way(s.Comment)}>{H(s.Comment)}</div>\n");
            if (screenshotFiles.ContainsKey(s.Number))
                sb.Append($"<img src=\"cid:{ContentId(s.Number)}\" alt=\"{H(words.With("Screenshot for step {0}", s.Number))}\">\n");
            else
                sb.Append($"<div class=\"missing\">{H(words["No screenshot is available for this step."])} {H(StepText.ScreenshotUnavailableReason(s, words))}</div>\n");
            if (s.RedactedAreas > 0 && screenshotFiles.ContainsKey(s.Number))
                sb.Append($"<div class=\"missing\">{H(words["Parts of this screenshot were redacted."])}</div>\n");
            var details = StepDetails.For(s, session.StartedAt, words);
            if (details.Count > 0)
            {
                sb.Append($"<table class=\"details\" aria-label=\"{H(words["Additional details"])}\">\n");
                foreach (var (label, value) in details) sb.Append($"<tr><td>{H(label)}</td><td{Way(value)}>{H(value)}</td></tr>\n");
                sb.Append("</table>\n");
            }
            sb.Append("</div>\n");
        }

        sb.Append("</body></html>\n");
        return sb.ToString();
    }
}
