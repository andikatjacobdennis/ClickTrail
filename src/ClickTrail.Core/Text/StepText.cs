using ClickTrail.Core.Model;

namespace ClickTrail.Core.Text;

/// <summary>Produces the friendly step sentence and the short Markdown heading for a step.</summary>
public static class StepText
{
    /// <summary>The application context used in sentences: friendly app name, else window title, else process name.</summary>
    public static string? Context(RecordedStep s) => s.ApplicationName ?? s.WindowTitle ?? s.ProcessName;

    public static string Describe(RecordedStep s)
    {
        string? app = Context(s);
        string inApp = app is null ? "" : " in " + app;
        string? target = s.TargetName is null ? null
            // A menu or tree path names the whole way there ("File › Save As"); a list or tab is added after the name.
            : s.TargetPath is { Length: > 0 } path && path.Contains('›') ? "“" + path + "”"
            : "“" + s.TargetName + "”" + (s.TargetPath is { Length: > 0 } where ? " " + where : "");
        string state = s.TargetState is { Length: > 0 } st ? $" (it was {st})" : "";
        string Verb(string verb) => target is null ? $"User {verb}{inApp}" : $"User {verb} {target}{state}{inApp}";

        return s.Action switch
        {
            ActionKind.LeftClick => Verb("left-clicked"),
            ActionKind.RightClick => Verb("right-clicked"),
            ActionKind.MiddleClick => Verb("middle-clicked"),
            ActionKind.DoubleClick => Verb("double-clicked"),
            ActionKind.Drag => DescribeDrag(s, target, inApp),
            ActionKind.MouseWheel => $"User scrolled {(s.ScrolledDown ? "down" : "up")}{Times(s.RepeatCount)}{inApp}",
            ActionKind.KeyPress => $"User pressed {s.KeyChord}{Times(s.RepeatCount)}{inApp}",
            ActionKind.Comment => "User comment",
            ActionKind.Note => "Note",
            _ => "User action" + inApp,
        };
    }

    private static string DescribeDrag(RecordedStep s, string? target, string inApp)
    {
        string? to = s.DropTargetName is null ? null : "“" + s.DropTargetName + "”";
        return (target, to) switch
        {
            (null, null) => $"User dragged the mouse{inApp}",
            (not null, null) => $"User dragged from {target}{inApp}",
            (null, not null) => $"User dragged to {to}{inApp}",
            _ => $"User dragged {target} to {to}{inApp}",
        };
    }

    public static string Heading(RecordedStep s)
    {
        if ((s.DescriptionEdited || s.IsNote) && !string.IsNullOrWhiteSpace(s.Description))
            return FirstLine(s.Description).TrimEnd('.');
        string? app = Context(s);
        string target = s.TargetName is not null ? "“" + s.TargetName + "”" : app is not null ? "in " + app : "";
        string With(string verb) => target.Length == 0 ? verb : verb + " " + target;
        return s.Action switch
        {
            ActionKind.LeftClick => With("Click"),
            ActionKind.RightClick => With("Right-click"),
            ActionKind.MiddleClick => With("Middle-click"),
            ActionKind.DoubleClick => With("Double-click"),
            ActionKind.Drag => With("Drag"),
            ActionKind.MouseWheel => "Scroll " + (s.ScrolledDown ? "down" : "up") + (app is null ? "" : " in " + app),
            ActionKind.KeyPress => "Press " + s.KeyChord,
            ActionKind.Comment => "Add comment",
            ActionKind.Note => "Note",
            _ => "Action",
        };
    }

    private static string FirstLine(string text)
    {
        var t = text.Trim();
        int nl = t.IndexOfAny(new[] { '\r', '\n' });
        return nl < 0 ? t : t[..nl].TrimEnd();
    }

    private static string Times(int count) => count > 1 ? $" {count} times" : "";

    public static string ScreenshotUnavailableReason(RecordedStep s) => s.ScreenshotStatus switch
    {
        ScreenshotStatus.Disabled => "Screen capture was turned off when this step was recorded.",
        ScreenshotStatus.Expired => "This screenshot was not kept because only the most recent screenshots are stored (see Settings).",
        ScreenshotStatus.Dropped => "The screenshot was skipped because the recorder was busy processing earlier steps.",
        ScreenshotStatus.Failed => "The screen could not be captured" + (s.ScreenshotNote is null ? "." : ": " + s.ScreenshotNote.TrimEnd('.') + "."),
        ScreenshotStatus.NotApplicable => "",
        _ => "No screenshot is available for this step.",
    };
}
