using System.Text;
using ClickTrail.Core.Model;
using ClickTrail.Core.Text;

namespace ClickTrail.Export;

/// <summary>
/// The guide as plain text — for tickets, chat and e-mail where formatting is lost anyway: title, facts, then numbered
/// steps with their notes and the additional details indented under each step.
/// </summary>
public static class PlainTextDocumentWriter
{
    public static string Write(RecordingSession session)
    {
        var sb = new StringBuilder();
        var words = GuideWords.Of(session);
        void Line(string s = "") => sb.Append(s).Append("\r\n");

        Line(session.DisplayTitle);
        Line(new string('=', Math.Min(78, Math.Max(3, session.DisplayTitle.Length))));
        if (session.Author is { Length: > 0 } a) Line(words.With("By {0}", a));
        if (session.Summary is { Length: > 0 } summary) { Line(); foreach (var l in summary.Split('\n')) Line(l); }
        Line();
        foreach (var (label, value) in StepDetails.ForRecording(session, words)) Line($"{label}: {value}");
        Line($"{words["Steps"]}: {session.Steps.Count}");

        foreach (var s in session.Steps.OrderBy(s => s.Number))
        {
            Line();
            Line($"{s.Number}. {StepText.Heading(s)}");
            if (s.IsNote)
            {
                foreach (var l in s.Description.Split('\n')) Line("   " + l);
                continue;
            }
            if (s.Action != ActionKind.Comment) Line("   " + s.Description);
            if (s.Kept is { IsBlock: true } kept)
            {
                Line($"   {words[kept.Title]}:");
                foreach (var l in kept.Lines()) Line(l.Length == 0 ? "" : "      " + l);
            }
            if (s.Comment is { Length: > 0 } c) foreach (var l in c.Split('\n')) Line($"   {words["Note"]}: " + l);
            if (!s.HasScreenshot) Line("   " + words.With("(No screenshot: {0})", StepText.ScreenshotUnavailableReason(s, words).TrimEnd('.') + "."));
            foreach (var (label, value) in StepDetails.For(s, session.StartedAt, words)) Line($"   - {label}: {value}");
        }
        return sb.ToString();
    }
}
