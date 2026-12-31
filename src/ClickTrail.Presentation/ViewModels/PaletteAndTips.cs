using ClickTrail.Presentation.Services;
using System.Windows.Input;
using ClickTrail.Core.Model;
using ClickTrail.Core.Text;

namespace ClickTrail.Presentation.ViewModels;

/// <summary>One command in the palette.</summary>
public sealed record PaletteEntry(string Group, string Title, string Keys, ICommand Command, object? Parameter = null)
{
    public bool CanRun => Command.CanExecute(Parameter);
    public string Text => T($"{Group}: {Title}");
    /// <summary>What a screen reader says.</summary>
    public override string ToString() => Keys.Length > 0 ? Text + ", " + Keys : Text;

    /// <summary>True when every word of the query appears in the title, the group or the keys.</summary>
    public bool Matches(string query) => WordSearch.Has(WordSearch.Words(query), Title, Group, Keys);
}

/// <summary>A short tip shown above the review, chosen from what the recording looks like.</summary>
public sealed record ReviewTip(string Id, string Text);

/// <summary>Picks the most useful tip for a recording; the user can dismiss each tip for good.</summary>
public static class ReviewTips
{
    /// <summary>Tells what was hidden without asking when a guide was saved. It is news, not advice: it is told each time.</summary>
    public const string Hidden = "hidden";

    public static ReviewTip? Choose(RecordingSession session, bool privacyChecked, bool checkBeforeSaving, IReadOnlyCollection<string> dismissed, string paletteKeys = "Ctrl+K")
    {
        IEnumerable<ReviewTip> Candidates()
        {
            if (session.Steps.Count == 0)
                yield return new ReviewTip("empty", T("Nothing was recorded. Select New Recording, then click and type in other programs; each action becomes a step."));
            if (!privacyChecked && !checkBeforeSaving)
                yield return new ReviewTip("privacy", T("Tools → Check for private information looks for e-mail addresses, numbers and keys in the texts and screenshots before you share."));
            if (session.Steps.Count > 25)
                yield return new ReviewTip("long", T("Long guide? Untick steps you do not need, or merge steps that belong together with More... next to a step."));
            if (session.Steps.Any(s => s.HasScreenshot) && !session.Steps.Any(s => s.RedactedAreas > 0))
                yield return new ReviewTip("annotate", T("Edit image... next to a step adds arrows, numbers, text and a close-up of the click."));
            yield return new ReviewTip("ai", T("Copy for AI turns this guide into an SOP, test cases or a bug report with an AI assistant."));
            yield return new ReviewTip("palette", paletteKeys.Length > 0 ? T($"Press {paletteKeys} to find any command by name.") : T("Help → Find a command finds any command by name."));
        }
        return Candidates().FirstOrDefault(t => !dismissed.Contains(t.Id));
    }
}

/// <summary>What changed in this version, shown once after an update.</summary>
public static class WhatsNew
{
    public static string Version => "2.2.0";

    public static IReadOnlyList<string> Items => new[]
    {
        T("A recording is kept when something goes wrong: after a crash, a power failure or a full disk only its last seconds are missing."),
        T("A drawn character can do what your face does while you move: in the video editor, choose Edit → Film your face."),
        T("Videos: a voice can be named short, and you are told when a voice is not on this computer. Marked pauses last as long as they say, with every voice."),
        T("Videos have an editor of their own: change the words, the pictures and the timeline on the screen. Select Videos on the toolbar."),
        T("The screen video can have your microphone, the computer's sound and a camera: Settings → Screen video."),
        T("ClickTrail can write down what you say, as the text and captions of a video. This runs on your computer and needs a download first: Settings → Video."),
        T("Videos can use filmed clips, 3D models and characters, and drawings made by hand."),
        T("Windows and new guides can be in English, German, Spanish, French, Portuguese or Hindi: Settings → General."),
        T("The privacy check also finds names of accounts, and names the screenshots that it could not read."),
        T("Every key can be changed on the Keyboard shortcuts page. The five keys that work from any program are there now too."),
        T("Presets no longer change your keys, folders or commands."),
    };
}

/// <summary>The pages of the first-run tour.</summary>
public static class Tour
{
    public sealed record Page(string Title, string Text);

    public static IReadOnlyList<Page> Pages => With(new KeyMap(KeyMap.Main, MainActions.All));

    /// <summary>The pages with the keys as the user has them.</summary>
    public static IReadOnlyList<Page> With(KeyMap keys)
    {
        string start = keys["start"], palette = keys["palette"], help = keys["help"];
        string find = (palette.Length > 0, help.Length > 0) switch
        {
            (true, true) => T($" Press {palette} any time to find a command, and {help} for the user guide."),
            (true, false) => T($" Press {palette} any time to find a command."),
            (false, true) => T($" Press {help} for the user guide."),
            _ => "",
        };
        return new[]
        {
            new Page(T("Welcome to ClickTrail"),
                T("ClickTrail turns what you do on screen into a step-by-step guide with screenshots. Everything stays on this computer.")),
            new Page(T("Record"),
                T($"Select Start Record{(start.Length > 0 ? " (" + start + ")" : "")} and do the task in any program. Each click and keyboard shortcut becomes a step. ") +
                T("Add Comment highlights an area and adds a note. The keys that work from any program are on the Keyboard shortcuts page, and Pill makes the recorder small.")),
            new Page(T("Review and edit"),
                T("After Stop Record you see every step. Edit the text, add notes, move, merge or split steps, and draw arrows, numbers and " +
                "close-ups on screenshots. Undo (Ctrl+Z) works for every text and order change.")),
            new Page(T("Hide private information"),
                T("Tools → Check for private information finds e-mail addresses, phone and card numbers, keys and your own words, in the texts " +
                "and in the screenshots, and hides what you tick. It also runs before you save, unless you turn that off in Settings.")),
            new Page(T("Save and share"),
                T("Save as a PDF or DOCX document, a web page, Markdown, text, a video or a project to edit later. Copy puts the guide on the clipboard, and " +
                "Copy for AI prepares it for an AI assistant.") + find),
        };
    }
}
