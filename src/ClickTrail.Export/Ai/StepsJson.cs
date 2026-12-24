using System.Globalization;
using System.Text;
using System.Text.Json;
using ClickTrail.Core.Model;
using ClickTrail.Core.Privacy;
using ClickTrail.Core.Text;
using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Export.Ai;

/// <summary>
/// The recording as JSON for AI assistants and scripts, schema <c>clicktrail.steps.v1</c>
/// (docs/schema/clicktrail.steps.v1.json). Output is deterministic: same recording, same bytes.
/// </summary>
public static class StepsJson
{
    public const string Schema = "clicktrail.steps.v1";

    /// <param name="screenshotPath">Relative path of a step's screenshot in the export, or null when not included.</param>
    /// <param name="maskPrivate">Replace private information found in texts with "[hidden]" (always on for assistants).</param>
    public static string Write(RecordingSession session, Func<RecordedStep, string?>? screenshotPath = null, bool maskPrivate = false,
        IReadOnlyList<string>? customTerms = null)
    {
        string? T(string? s) => s is null ? null : maskPrivate ? Mask(s, customTerms) : s;
        var inv = CultureInfo.InvariantCulture;
        using var buffer = new MemoryStream();
        using (var w = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            w.WriteStartObject();
            w.WriteString("schema", Schema);
            w.WriteString("title", T(session.DisplayTitle));
            WriteOptional(w, "language", session.Language);
            WriteOptional(w, "author", T(session.Author));
            WriteOptional(w, "introduction", T(session.Summary));
            w.WriteString("startedAt", session.StartedAt.ToString("o", inv));
            if (session.EndedAt is { } end) w.WriteString("endedAt", end.ToString("o", inv));
            WriteOptional(w, "operatingSystem", session.OperatingSystem);
            w.WriteNumber("stepCount", session.Steps.Count);
            w.WriteStartArray("steps");
            foreach (var s in session.Steps)
            {
                w.WriteStartObject();
                w.WriteNumber("number", s.Number);
                w.WriteString("kind", KindName(s.Action));
                w.WriteString("heading", T(StepText.Heading(s)));
                w.WriteString("description", T(s.Description));
                WriteOptional(w, "note", T(s.IsNote ? null : s.Comment));
                if (s.Kept is { } kept)
                {
                    w.WriteStartObject("text");
                    w.WriteString("kind", kept.Kind switch { KeptTextKind.Code => "code", KeptTextKind.Terminal => "terminal", _ => "typed" });
                    WriteOptional(w, "language", kept.Language);
                    w.WriteString("content", T(kept.Text));
                    w.WriteEndObject();
                }
                w.WriteNumber("elapsedSeconds", Math.Round(s.Elapsed.TotalSeconds, 3));
                if (!s.IsNote) w.WriteString("time", s.Timestamp.ToString("o", inv));
                WriteOptional(w, "application", s.ApplicationName);
                WriteOptional(w, "process", s.ProcessName);
                WriteOptional(w, "programVersion", s.ProgramVersion);
                WriteOptional(w, "pageAddress", T(s.PageAddress));
                WriteOptional(w, "transaction", T(s.Transaction));
                WriteOptional(w, "window", T(s.WindowTitle));
                if (s.TargetName is not null || s.TargetControlType is not null || s.TargetBounds is not null || s.TargetPath is not null)
                {
                    w.WriteStartObject("element");
                    WriteOptional(w, "name", T(s.TargetName));
                    WriteOptional(w, "type", s.TargetControlType);
                    WriteOptional(w, "id", s.TargetId);
                    if (s.TargetBounds is { } b) WriteRect(w, "bounds", b);
                    WriteOptional(w, "path", T(s.TargetPath));
                    WriteOptional(w, "state", s.TargetState);
                    w.WriteEndObject();
                }
                WriteOptional(w, "keys", s.KeyChord);
                WriteOptional(w, "command", s.Command);
                if (s.RepeatCount > 1) w.WriteNumber("repeat", s.RepeatCount);
                if (s.Pointer is { } p) WritePoint(w, "pointer", p);
                if (s.DragEndPoint is { } d) WritePoint(w, "dragTo", d);
                WriteOptional(w, "dropTarget", T(s.DropTargetName));
                if (!s.IsNote)
                {
                    w.WriteStartObject("screenshot");
                    var path = s.HasScreenshot ? screenshotPath?.Invoke(s) : null;
                    w.WriteBoolean("available", s.HasScreenshot);
                    if (path is not null) w.WriteString("file", path);
                    else w.WriteString("reason", s.HasScreenshot ? "not included in this export" : StepText.ScreenshotUnavailableReason(s));
                    if (s.ScreenshotBounds is { } sb) WriteRect(w, "screenBounds", sb);
                    if (s.RedactedAreas > 0)
                    {
                        w.WriteNumber("hiddenAreas", s.RedactedAreas);
                        WriteOptional(w, "hiddenKinds", s.HiddenWhat);
                    }
                    w.WriteEndObject();
                }
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    /// <summary>Replaces anything the privacy detectors find with "[hidden]".</summary>
    public static string Mask(string text, IReadOnlyList<string>? customTerms = null)
    {
        var findings = SensitiveText.Find(text, customTerms);
        if (findings.Count == 0) return text;
        var sb = new StringBuilder(text.Length);
        int at = 0;
        foreach (var f in findings)
        {
            sb.Append(text, at, f.Start - at).Append("[hidden]");
            at = f.Start + f.Length;
        }
        return sb.Append(text, at, text.Length - at).ToString();
    }

    public static string KindName(ActionKind kind) => kind switch
    {
        ActionKind.LeftClick => "click",
        ActionKind.RightClick => "rightClick",
        ActionKind.MiddleClick => "middleClick",
        ActionKind.DoubleClick => "doubleClick",
        ActionKind.Drag => "drag",
        ActionKind.MouseWheel => "scroll",
        ActionKind.KeyPress => "keys",
        ActionKind.TypeText => "type",
        ActionKind.Comment => "comment",
        ActionKind.Note => "note",
        _ => "other",
    };

    private static void WriteOptional(Utf8JsonWriter w, string name, string? value)
    {
        if (!string.IsNullOrEmpty(value)) w.WriteString(name, value);
    }

    private static void WritePoint(Utf8JsonWriter w, string name, PixelPoint p)
    {
        w.WriteStartObject(name);
        w.WriteNumber("x", p.X);
        w.WriteNumber("y", p.Y);
        w.WriteEndObject();
    }

    private static void WriteRect(Utf8JsonWriter w, string name, PixelRect r)
    {
        w.WriteStartObject(name);
        w.WriteNumber("x", r.X);
        w.WriteNumber("y", r.Y);
        w.WriteNumber("width", r.Width);
        w.WriteNumber("height", r.Height);
        w.WriteEndObject();
    }
}

/// <summary>Ready-made instructions to put in front of a guide when handing it to an AI assistant.</summary>
public static class PromptPacks
{
    public sealed record Pack(string Name, string Prompt)
    {
        /// <summary>Its name in the language of the windows; the request itself is English.</summary>
        public string Title => T(Name);
    }

    public static IReadOnlyList<Pack> All { get; } = new[]
    {
        new Pack(N("Steps only"), ""),
        new Pack(N("Write a standard operating procedure"),
            "Turn the recorded steps below into a clear standard operating procedure: a purpose, prerequisites, numbered steps in " +
            "plain language (merge clicks that belong together), expected results, and common problems. Keep names of buttons and " +
            "menus exactly as recorded. Do not invent steps; mark anything unclear as a question."),
        new Pack(N("Write test cases"),
            "Write manual test cases for the process recorded below: for each case a title, preconditions, numbered steps, test data " +
            "and the expected result. Include the main path, important variations and at least two negative cases."),
        new Pack(N("Write a bug report"),
            "Write a bug report from the recorded steps below: a short title, environment, exact steps to reproduce, expected result, " +
            "actual result (from the notes), and severity. Keep it factual and concise."),
        new Pack(N("Write release notes or a how-to"),
            "Write a short how-to article for end users based on the recorded steps below, with a one-sentence summary at the top " +
            "and a numbered list of steps."),
        new Pack(N("Draft an automation script"),
            "Draft an automation script that performs the recorded steps below. For web pages use a browser automation library; for " +
            "desktop programs use the UI Automation element names and types given in each step. Prefer stable selectors (names, " +
            "automation ids) over coordinates, add waits where screens change, and mark every guess with a TODO comment."),
        new Pack(N("Translate"),
            "Translate the title, step texts and notes below into [language]. Keep names of buttons, menus and keys exactly as they are, " +
            "keep the numbering, and return the result in the same structure."),
    };

    /// <summary>The prompt, the steps as text and as JSON in one block, ready to paste into an assistant.</summary>
    public static string Build(Pack pack, RecordingSession session, IReadOnlyList<string>? customTerms = null)
    {
        var sb = new StringBuilder();
        if (pack.Prompt.Length > 0) sb.Append(pack.Prompt).Append("\n\n");
        sb.Append("Recorded with ClickTrail. Private information found by the privacy check is shown as [hidden]. ")
          .Append("Screenshots are not included.\n\n");
        sb.Append(StepsJson.Mask(PlainTextDocumentWriter.Write(session), customTerms).TrimEnd()).Append("\n\n");
        sb.Append("Structured data (schema ").Append(StepsJson.Schema).Append("):\n\n```json\n")
          .Append(StepsJson.Write(session, null, maskPrivate: true, customTerms)).Append("\n```\n");
        return sb.ToString();
    }
}
