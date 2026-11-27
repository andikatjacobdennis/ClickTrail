using System.Globalization;
using System.Text;
using ClickTrail.Core.Model;
using ClickTrail.Core.Text;

namespace ClickTrail.Export;

/// <summary>
/// Generates the Markdown document. Pure and deterministic: the same session and the same set of available
/// screenshots always produce byte-identical output (LF line endings, invariant culture, no export timestamp).
/// </summary>
public static class MarkdownDocumentWriter
{
    private const string HardBreak = "  ";

    /// <param name="availableScreenshots">Step numbers whose screenshot will exist in the export.</param>
    /// <param name="missingNotes">Explanations for steps whose stored screenshot could not be exported.</param>
    public static string Write(RecordingSession session, IReadOnlySet<int> availableScreenshots,
        IReadOnlyDictionary<int, string>? missingNotes = null)
    {
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        void Line(string s = "") => sb.Append(s).Append('\n');

        Line("# " + MarkdownText.Inline(session.DisplayTitle));
        Line();
        if (session.Summary is { Length: > 0 } summary)
        {
            foreach (var l in MarkdownText.Lines(summary)) Line(l);
            Line();
        }
        if (session.Author is { Length: > 0 } author)
            Line("- Author: " + MarkdownText.Inline(author));
        Line("- Started: " + session.StartedAt.ToString("yyyy-MM-dd'T'HH:mm:sszzz", inv));
        Line("- Duration: " + FormatDuration(session.Duration));
        Line("- Steps: " + session.Steps.Count.ToString(inv));
        int withoutImage = session.Steps.Count(s => !s.IsNote && !availableScreenshots.Contains(s.Number));
        if (withoutImage > 0)
            Line("- Steps without a screenshot: " + withoutImage.ToString(inv));
        if (session.DroppedInputEvents > 0)
            Line("- Input events not recorded because the recorder was overloaded: " + session.DroppedInputEvents.ToString(inv));

        foreach (var step in session.Steps.OrderBy(s => s.Number))
        {
            Line();
            Line($"## Step {step.Number.ToString(inv)} — {MarkdownText.Inline(StepText.Heading(step))}");
            Line();

            if (step.IsNote)
            {
                var noteLines = MarkdownText.Lines(step.Description);
                for (int i = 0; i < noteLines.Count; i++)
                {
                    var l = noteLines[i];
                    Line(i == 0 ? "> **Note:** " + l : l.Length == 0 ? ">" : "> " + l);
                }
                continue;
            }

            var fields = new List<string>
            {
                $"**Time:** {FormatTime(step.Timestamp, session.StartedAt)}",
            };
            if (step.ApplicationName is not null)
                fields.Add($"**Application:** {MarkdownText.Inline(step.ApplicationName)}");
            if (step.WindowTitle is not null && !string.Equals(step.WindowTitle, step.ApplicationName, StringComparison.Ordinal))
                fields.Add($"**Window:** {MarkdownText.Inline(step.WindowTitle)}");
            if (step.Action != ActionKind.Comment)
                fields.Add($"**Action:** {MarkdownText.Inline(EnsurePeriod(step.Description))}");
            if (step.TargetName is not null || step.TargetControlType is not null)
            {
                var target = step.TargetName is null ? "" : "“" + step.TargetName + "”";
                if (step.TargetControlType is not null) target = (target + " (" + step.TargetControlType + ")").Trim();
                fields.Add($"**Target:** {MarkdownText.Inline(target)}");
            }
            if (step.Action == ActionKind.Drag && step.Pointer is { } dragFrom && step.DragEndPoint is { } dragTo)
            {
                var drop = step.DropTargetName is null ? "" : " " + MarkdownText.Inline("(onto “" + step.DropTargetName + "”)");
                fields.Add($"**Drag:** from {dragFrom.X}, {dragFrom.Y} to {dragTo.X}, {dragTo.Y}{drop}");
            }

            var commentLines = step.Comment is null ? Array.Empty<string>() : MarkdownText.Lines(step.Comment);
            bool inlineComment = commentLines.Count == 1;
            if (step.Action == ActionKind.Comment && commentLines.Count == 0)
                fields.Add("**Comment:** *(no comment text)*");
            else if (inlineComment)
                fields.Add($"**Comment:** {commentLines[0]}");

            for (int i = 0; i < fields.Count; i++)
                Line(i < fields.Count - 1 ? fields[i] + HardBreak : fields[i]);

            if (commentLines.Count > 1)
            {
                Line();
                Line("**Comment:**");
                Line();
                foreach (var l in commentLines) Line(l.Length == 0 ? ">" : "> " + l);
            }

            Line();
            if (availableScreenshots.Contains(step.Number))
            {
                var rel = ExportNaming.ScreenshotRelativePath(step.Number);
                Line($"[![Screenshot for step {step.Number.ToString(inv)}]({rel})]({rel})");
                Line();
                Line($"[Open screenshot]({rel})");
                if (step.RedactedAreas > 0)
                {
                    Line();
                    Line("*Parts of this screenshot were redacted.*");
                }
            }
            else
            {
                string reason = missingNotes is not null && missingNotes.TryGetValue(step.Number, out var n)
                    ? n
                    : StepText.ScreenshotUnavailableReason(step);
                Line("*No screenshot is available for this step.* " + MarkdownText.Inline(reason));
            }
        }
        return sb.ToString();
    }

    public static string FormatDuration(TimeSpan d)
    {
        if (d < TimeSpan.Zero) d = TimeSpan.Zero;
        return $"{(int)d.TotalHours:00}:{d.Minutes:00}:{d.Seconds:00}";
    }

    /// <summary>Time of day in the session's offset; the date is added when it differs from the start date.</summary>
    public static string FormatTime(DateTimeOffset t, DateTimeOffset start)
    {
        var local = t.ToOffset(start.Offset);
        var inv = CultureInfo.InvariantCulture;
        return local.Date == start.Date ? local.ToString("HH:mm:ss", inv) : local.ToString("yyyy-MM-dd HH:mm:ss", inv);
    }

    private static string EnsurePeriod(string s) => s.EndsWith('.') || s.EndsWith('…') ? s : s + ".";
}
