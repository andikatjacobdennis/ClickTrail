using System.Windows.Input;
using ClickTrail.Core.Model;

namespace ClickTrail.Presentation.ViewModels;

/// <summary>One command in the Ctrl+K palette.</summary>
public sealed record PaletteEntry(string Group, string Title, string Keys, ICommand Command, object? Parameter = null)
{
    public bool CanRun => Command.CanExecute(Parameter);
    public string Text => Group + ": " + Title;

    /// <summary>True when every word of the query appears in the title, the group or the keys.</summary>
    public bool Matches(string query)
    {
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var haystack = Group + " " + Title + " " + Keys;
        return words.All(w => haystack.Contains(w, StringComparison.CurrentCultureIgnoreCase));
    }
}

/// <summary>A short tip shown above the review, chosen from what the recording looks like.</summary>
public sealed record ReviewTip(string Id, string Text);

/// <summary>Picks the most useful tip for a recording; the user can dismiss each tip for good.</summary>
public static class ReviewTips
{
    public static ReviewTip? Choose(RecordingSession session, bool privacyChecked, bool checkBeforeSaving, IReadOnlyCollection<string> dismissed)
    {
        IEnumerable<ReviewTip> Candidates()
        {
            if (session.Steps.Count == 0)
                yield return new ReviewTip("empty", "Nothing was recorded. Select New Recording, then click and type in other programs; each action becomes a step.");
            if (!privacyChecked && !checkBeforeSaving)
                yield return new ReviewTip("privacy", "Privacy → Check for private information looks for e-mail addresses, numbers and keys in the texts and screenshots before you share.");
            if (session.Steps.Count > 25)
                yield return new ReviewTip("long", "Long guide? Untick steps you do not need, or merge steps that belong together with More... next to a step.");
            if (session.Steps.Any(s => s.HasScreenshot) && !session.Steps.Any(s => s.RedactedAreas > 0))
                yield return new ReviewTip("annotate", "Edit image... next to a step adds arrows, numbers, text and a close-up of the click.");
            yield return new ReviewTip("ai", "Copy for AI turns this guide into an SOP, test cases or a bug report with an AI assistant.");
            yield return new ReviewTip("palette", "Press Ctrl+K to find any command by name.");
        }
        return Candidates().FirstOrDefault(t => !dismissed.Contains(t.Id));
    }
}

/// <summary>What changed in this version, shown once after an update.</summary>
public static class WhatsNew
{
    public const string Version = "2.0";

    public static IReadOnlyList<string> Items { get; } = new[]
    {
        "Save as DOCX, PDF, a web page, plain text, JSON or a project you can open and edit later.",
        "Edit screenshots: arrows, boxes, numbers, text, highlights, crop, close-ups, pixelate and blur.",
        "Merge, split, reorder by dragging thumbnails, and untick steps to leave them out.",
        "Privacy check: finds e-mail addresses, numbers, keys and your own words in texts and screenshots.",
        "Record one program, an area or one screen; countdown, limits, tray icon, floating pill and global shortcuts.",
        "Copy for AI with prompt packs, JSON with a published schema, and an assistant server (ClickTrail.exe mcp).",
        "Ctrl+K finds any command; presets set everything up for a kind of work.",
        "Double-click a .ctrail project to open it; scripts can use /start, /stop and /output.",
    };
}

/// <summary>The pages of the first-run tour.</summary>
public static class Tour
{
    public sealed record Page(string Title, string Text);

    public static IReadOnlyList<Page> Pages { get; } = new[]
    {
        new Page("Welcome to ClickTrail",
            "ClickTrail turns what you do on screen into a step-by-step guide with screenshots. Everything stays on this computer."),
        new Page("Record",
            "Select Start Record (Alt+A) and do the task in any program. Each click and keyboard shortcut becomes a step. " +
            "Add Comment highlights an area and adds a note. From another program use Ctrl+Alt+F9 to F12, or make the recorder a small pill."),
        new Page("Review and edit",
            "After Stop Record you see every step. Edit the text, add notes, move, merge or split steps, and draw arrows, numbers and " +
            "close-ups on screenshots. Undo (Ctrl+Z) works for every text and order change."),
        new Page("Hide private information",
            "Tools → Check for private information finds e-mail addresses, phone and card numbers, keys and your own words, in the texts " +
            "and in the screenshots, and hides what you tick. It also runs before you save, unless you turn that off in Settings."),
        new Page("Save and share",
            "Save as a PDF or DOCX document, a web page, Markdown, text, a video or a project to edit later. Copy puts the guide on the clipboard, and " +
            "Copy for AI prepares it for an AI assistant. Press Ctrl+K any time to find a command, and F1 for the user guide."),
    };
}
