using ClickTrail.Core.Model;

namespace ClickTrail.Core.Text;

/// <summary>
/// Produces the friendly step sentence and the short heading for a step, in the language the step was recorded in. A sentence begins as a whole
/// one, and where it happened, how often and what for are put around it, so that each language can have them in its own order.
/// </summary>
public static class StepText
{
    /// <summary>The application context used in sentences: friendly app name, else window title, else process name.</summary>
    public static string? Context(RecordedStep s) => s.ApplicationName ?? s.WindowTitle ?? s.ProcessName;

    public static string Describe(RecordedStep s)
    {
        var w = LanguageWords.Of(s.Language);
        string? target = s.TargetName is null ? null
            // A menu or tree path names the whole way there ("File › Save As"); a list or tab is added after the name.
            : s.TargetPath is { Length: > 0 } path && path.Contains('›') ? Quoted(path, w)
            : s.TargetPath is not { Length: > 0 } where ? Quoted(s.TargetName, w)
            : Around(where) is { } around ? In(Quoted(s.TargetName, w), Quoted(around, w), w) : Quoted(s.TargetName, w) + " " + where;

        string said = s.Action switch
        {
            ActionKind.LeftClick => target is null ? w.T("User left-clicked") : w.T($"User left-clicked {target}"),
            ActionKind.RightClick => target is null ? w.T("User right-clicked") : w.T($"User right-clicked {target}"),
            ActionKind.MiddleClick => target is null ? w.T("User middle-clicked") : w.T($"User middle-clicked {target}"),
            ActionKind.DoubleClick => target is null ? w.T("User double-clicked") : w.T($"User double-clicked {target}"),
            ActionKind.Drag => (target, s.DropTargetName is { } drop ? Quoted(drop, w) : null) switch
            {
                (null, null) => w.T("User dragged the mouse"),
                ({ } from, null) => w.T($"User dragged from {from}"),
                (null, { } to) => w.T($"User dragged to {to}"),
                ({ } thing, { } to) => w.T($"User dragged {thing} to {to}"),
            },
            ActionKind.MouseWheel => Often(s.ScrolledDown ? w.T("User scrolled down") : w.T("User scrolled up"), s, w),
            ActionKind.KeyPress => Doing(Often(w.T($"User pressed {KeyPrints.Chord(s.KeyChord ?? "", w)}"), s, w), s, w),
            ActionKind.TypeText => In(s.Kept is not { } typed ? IsSecret(s) ? w.T("User typed a password") : w.T("User typed text")
                : typed.IsBlock ? w.T("User typed this text") : w.T($"User typed {Quoted(typed.Text, w)}"), target, w),
            ActionKind.Comment => w.T("User comment"),
            ActionKind.Note => w.T("Note"),
            _ => w.T("User action"),
        };
        if (target is not null && s.TargetState is { Length: > 0 } state && s.Action is ActionKind.LeftClick or ActionKind.RightClick or ActionKind.MiddleClick or ActionKind.DoubleClick)
            said = w.T($"{said} (it was {w.T(state)})");
        return s.Action is ActionKind.Comment or ActionKind.Note ? said : In(said, Context(s), w);
    }

    public static string Heading(RecordedStep s)
    {
        if (!string.IsNullOrWhiteSpace(s.Heading)) return s.Heading.Trim();
        if ((s.DescriptionEdited || s.IsNote) && !string.IsNullOrWhiteSpace(s.Description))
            return FirstLine(s.Description).TrimEnd('.');
        var w = LanguageWords.Of(s.Language);
        string? target = s.TargetName is { } name ? Quoted(name, w) : null, app = Context(s);
        return s.Action switch
        {
            ActionKind.LeftClick => target is null ? In(w.T("Click"), app, w) : w.T($"Click {target}"),
            ActionKind.RightClick => target is null ? In(w.T("Right-click"), app, w) : w.T($"Right-click {target}"),
            ActionKind.MiddleClick => target is null ? In(w.T("Middle-click"), app, w) : w.T($"Middle-click {target}"),
            ActionKind.DoubleClick => target is null ? In(w.T("Double-click"), app, w) : w.T($"Double-click {target}"),
            ActionKind.Drag => target is null ? In(w.T("Drag"), app, w) : w.T($"Drag {target}"),
            ActionKind.MouseWheel => In(s.ScrolledDown ? w.T("Scroll down") : w.T("Scroll up"), app, w),
            ActionKind.KeyPress => Doing(w.T($"Press {KeyPrints.Chord(s.KeyChord ?? "", w)}"), s, w),
            ActionKind.TypeText => In(s.Kept is not { } typed ? IsSecret(s) ? w.T("Type your password") : w.T("Type text")
                : typed.IsBlock ? w.T("Type this text") : w.T($"Type {Quoted(typed.Text, w)}"), target ?? app, w),
            ActionKind.Comment => w.T("Add comment"),
            ActionKind.Note => w.T("Note"),
            _ => w.T("Action"),
        };
    }

    /// <summary>The keys of a step and what they do, when that is known: "Ctrl+S to save".</summary>
    public static string Keys(RecordedStep s) => LanguageWords.Of(s.Language) is var w ? Doing(KeyPrints.Chord(s.KeyChord ?? "", w), s, w) : "";

    /// <summary>What a voice says for the keys of a step: their names spelled out, and what they do.</summary>
    public static string SaidKeys(RecordedStep s) =>
        LanguageWords.Of(s.Language) is var w && w.IsEnglish ? Doing(w.T($"Press {Video.VideoText.SpokenKeys(s.KeyChord ?? "")}"), s, w) : Doing(w.T($"Press {KeyPrints.Say(s.KeyChord ?? "", w)}"), s, w);

    /// <summary>
    /// What the keys of a step do, in words that follow "to", when it is known. In English a name that begins with a capital goes on in small
    /// letters, unless it is one (PDF). In another language, what ClickTrail knows only in English is left out.
    /// </summary>
    public static string? Does(RecordedStep s) => Does(s.Command, LanguageWords.Of(s.Language));

    internal static string? Does(string? command, LanguageWords w)
    {
        if (command?.Trim() is not { Length: > 0 } does) return null;
        if (!w.IsEnglish) return w.Find(does) ?? (ShortcutNames.IsOurs(does) ? null : does);
        bool word = char.IsUpper(does[0]) && (does.Length == 1 || !char.IsUpper(does[1]));
        return word ? char.ToLowerInvariant(does[0]) + does[1..] : does;
    }

    private static string Doing(string said, RecordedStep s, LanguageWords w) => Does(s.Command, w) is { } does ? w.T($"{said} to {does}") : said;
    private static string Often(string said, RecordedStep s, LanguageWords w) => s.RepeatCount > 1 ? w.T($"{said} {s.RepeatCount} times") : said;
    private static string In(string said, string? place, LanguageWords w) => place is null ? said : w.T($"{said} in {place}");

    /// <summary>A name as it stands on the screen, in the quotation marks of the language.</summary>
    internal static string Quoted(string name, LanguageWords w) => w.T($"“{name}”");

    /// <summary>What a control is in, as the recorder notes it: "in “Inbox”"; null for a way through menus.</summary>
    internal static string? Around(string path) =>
        path.StartsWith("in “", StringComparison.Ordinal) && path.EndsWith('”') && path.Length > 5 ? path[4..^1] : null;

    /// <summary>What was typed was a password, so nothing of it was kept.</summary>
    private static bool IsSecret(RecordedStep s) => s.InspectionNote?.Contains(TargetNamePolicy.PasswordNote, StringComparison.Ordinal) == true;

    private static string FirstLine(string text)
    {
        var t = text.Trim();
        int nl = t.IndexOfAny(new[] { '\r', '\n' });
        return nl < 0 ? t : t[..nl].TrimEnd();
    }

    /// <param name="words">The fixed words of the guide's language; English when not given.</param>
    public static string ScreenshotUnavailableReason(RecordedStep s, GuideWords? words = null)
    {
        string T(string english) => words is null ? english : words[english];
        return s.ScreenshotStatus switch
        {
            ScreenshotStatus.Disabled => T("Screen capture was turned off when this step was recorded."),
            ScreenshotStatus.Expired => T("This screenshot was not kept because only the most recent screenshots are stored (see Settings)."),
            ScreenshotStatus.Dropped => T("The screenshot was skipped because the recorder was busy processing earlier steps."),
            ScreenshotStatus.Failed => s.ScreenshotNote is null ? T("The screen could not be captured.")
                : T("The screen could not be captured: {0}.").Replace("{0}", T(s.ScreenshotNote.TrimEnd('.')), StringComparison.Ordinal),
            ScreenshotStatus.NotApplicable => "",
            _ => T("No screenshot is available for this step."),
        };
    }
}
