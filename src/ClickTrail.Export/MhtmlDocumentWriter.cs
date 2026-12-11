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
        var sb = new StringBuilder();
        sb.Append($"<!DOCTYPE html>\n<html><head><meta charset=\"utf-8\"><title>{H(session.DisplayTitle)}</title>\n");
        sb.Append("<style>body{font-family:'Segoe UI',Tahoma,sans-serif;font-size:10pt;margin:16px;color:#000}")
          .Append("h1{font-size:14pt;color:#1F497D}h2{font-size:12pt;color:#1F497D;margin-top:24px}")
          .Append(".step{margin:12px 0 20px 0}.title{font-weight:bold;background:#E8EEF7;padding:4px 6px}")
          .Append(".comment{border-left:3px solid #4F81BD;padding:4px 8px;margin:6px 0;white-space:pre-wrap}")
          .Append("img{max-width:100%;border:1px solid #A0A0A0;margin-top:6px}.missing{font-style:italic;color:#555}")
          .Append("table{border-collapse:collapse}td{padding:2px 8px 2px 0;vertical-align:top}")
          .Append(".details{margin-top:6px;color:#333;font-size:9pt}.details td:first-child{color:#555;white-space:nowrap}</style></head><body>\n");
        sb.Append($"<h1>{H(session.DisplayTitle)}</h1>\n");
        if (session.Summary is { Length: > 0 }) sb.Append($"<p style=\"white-space:pre-wrap\">{H(session.Summary)}</p>\n");
        if (session.Author is { Length: > 0 }) sb.Append($"<p>Author: {H(session.Author)}</p>\n");
        sb.Append("<p>This document contains the steps recorded on this computer, with screenshots where available. ")
          .Append("Screenshots may show other information that was visible on the screen; review them before sharing.</p>\n");
        sb.Append("<table>\n");
        foreach (var (label, value) in StepDetails.ForRecording(session))
            sb.Append($"<tr><td>{H(label)}</td><td>{H(value)}</td></tr>\n");
        sb.Append("</table>\n");
        sb.Append("<p><a href=\"#steps\">Review the recorded steps</a></p>\n");
        sb.Append("<h2 id=\"steps\">Steps</h2>\n");

        foreach (var s in session.Steps.OrderBy(s => s.Number))
        {
            if (s.IsNote)
            {
                sb.Append($"<div class=\"step\" id=\"step{s.Number}\"><div class=\"title\">Step {s.Number}: Note</div>\n")
                  .Append($"<div class=\"comment\">{H(s.Description)}</div></div>\n");
                continue;
            }
            var time = s.Timestamp.ToString("yyyy-MM-dd HH:mm:ss zzz", inv);
            sb.Append($"<div class=\"step\" id=\"step{s.Number}\"><div class=\"title\">Step {s.Number}: ({H(time)}) {H(s.Description)}</div>\n");
            if (s.Comment is { Length: > 0 }) sb.Append($"<div class=\"comment\">{H(s.Comment)}</div>\n");
            if (screenshotFiles.ContainsKey(s.Number))
                sb.Append($"<img src=\"cid:{ContentId(s.Number)}\" alt=\"Screenshot for step {s.Number}\">\n");
            else
                sb.Append($"<div class=\"missing\">No screenshot is available for this step. {H(StepText.ScreenshotUnavailableReason(s))}</div>\n");
            if (s.RedactedAreas > 0 && screenshotFiles.ContainsKey(s.Number))
                sb.Append("<div class=\"missing\">Parts of this screenshot were redacted.</div>\n");
            var details = StepDetails.For(s, session.StartedAt);
            if (details.Count > 0)
            {
                sb.Append("<table class=\"details\" aria-label=\"Additional details\">\n");
                foreach (var (label, value) in details) sb.Append($"<tr><td>{H(label)}</td><td>{H(value)}</td></tr>\n");
                sb.Append("</table>\n");
            }
            sb.Append("</div>\n");
        }

        sb.Append("</body></html>\n");
        return sb.ToString();
    }
}
