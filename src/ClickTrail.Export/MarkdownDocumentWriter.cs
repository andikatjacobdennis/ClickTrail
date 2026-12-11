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
    /// <param name="imagePaths">Relative path of each screenshot (by step number) when it is not the default
    /// "screenshots/step-NNNN.png", for example a JPEG.</param>
    public static string Write(RecordingSession session, IReadOnlySet<int> availableScreenshots,
        IReadOnlyDictionary<int, string>? missingNotes = null, Core.Settings.MarkdownOptions? options = null,
        IReadOnlyDictionary<int, string>? imagePaths = null)
    {
        string Rel(int number) => imagePaths is not null && imagePaths.TryGetValue(number, out var p) ? p : ExportNaming.ScreenshotRelativePath(number);
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        void Line(string s = "") => sb.Append(s).Append('\n');
        var style = options ?? Core.Settings.MarkdownOptions.Defaults;

        if (style.FrontMatter)
        {
            static string Yaml(string s) => "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", " ") + "\"";
            Line("---");
            Line("title: " + Yaml(session.DisplayTitle));
            if (session.Author is { Length: > 0 } a) Line("author: " + Yaml(a));
            if (session.Summary is { Length: > 0 } d) Line("description: " + Yaml(d.Length > 300 ? d[..300] : d));
            Line("date: " + session.StartedAt.ToString("yyyy-MM-dd", inv));
            Line("steps: " + session.Steps.Count.ToString(inv));
            Line("generator: ClickTrail");
            Line("---");
            Line();
        }

        if (availableScreenshots.Contains(0))
        {
            Line($"![Logo]({Rel(0)})");
            Line();
        }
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
        if (!string.IsNullOrWhiteSpace(session.OperatingSystem))
            Line("- Operating system: " + MarkdownText.Inline(session.OperatingSystem));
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
                switch (style.Notes)
                {
                    case Core.Settings.MarkdownNotes.Alert:
                        Line("> [!NOTE]");
                        foreach (var l in noteLines) Line(l.Length == 0 ? ">" : "> " + l);
                        break;
                    case Core.Settings.MarkdownNotes.Admonition:
                        Line("!!! note");
                        Line();
                        foreach (var l in noteLines) Line(l.Length == 0 ? "" : "    " + l);
                        break;
                    default:
                        for (int i = 0; i < noteLines.Count; i++)
                        {
                            var l = noteLines[i];
                            Line(i == 0 ? "> **Note:** " + l : l.Length == 0 ? ">" : "> " + l);
                        }
                        break;
                }
                continue;
            }

            // Above the image: what to do (the action) and the note. Technical facts go under the image.
            var fields = new List<string>();
            if (step.Action != ActionKind.Comment)
                fields.Add($"**Action:** {MarkdownText.Inline(EnsurePeriod(step.Description))}");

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
                var rel = Rel(step.Number);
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

            // Additional details, directly under the screenshot of the step they describe.
            var details = StepDetails.For(step, session.StartedAt);
            if (details.Count > 0)
            {
                Line();
                Line("**Additional details**");
                Line();
                foreach (var (label, value) in details) Line($"- {label}: {MarkdownText.Inline(value)}");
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
    public static string FormatTime(DateTimeOffset t, DateTimeOffset start) => StepDetails.FormatTime(t, start);

    private static string EnsurePeriod(string s) => s.EndsWith('.') || s.EndsWith('…') ? s : s + ".";
}
