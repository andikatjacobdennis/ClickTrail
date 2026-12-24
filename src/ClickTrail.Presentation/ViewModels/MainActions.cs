using ClickTrail.Presentation.Services;

namespace ClickTrail.Presentation.ViewModels;

/// <summary>Everything the main window can do, with its usual keys. Its keys, the command palette, the Keyboard shortcuts page and the user guide all follow this one list.</summary>
public static class MainActions
{
    public static IReadOnlyList<WindowAction> All => new WindowAction[]
    {
        new("start", T("Recording"), T("Start recording"), "Alt+A", T("Each click and shortcut in any program becomes a step.")),
        new("pause", T("Recording"), T("Pause recording"), "Alt+U", T("Stop adding steps for a moment.")),
        new("resume", T("Recording"), T("Resume recording"), "Alt+S", T("Carry on adding steps to the same recording.")),
        new("stop", T("Recording"), T("Stop recording and review"), "Alt+O", ""),
        new("comment", T("Recording"), T("Highlight an area and add a comment"), "Alt+C", T("Drag over a part of the screen, then type a note. With the keyboard, F6 goes to the screen: the arrow keys move the cross, and Enter begins and ends the area.")),
        new("shot", T("Recording"), T("Add a step with a screenshot now"), "", T("The screen as it is now, without clicking anything.")),

        new("save", T("Review"), T("Save as..."), "Ctrl+S", T("As a document, a web page, a video, a project and more.")),
        new("copy", T("Review"), T("Copy the whole guide"), "Ctrl+Shift+C", ""),
        new("undo", T("Review"), T("Undo the last edit"), "Ctrl+Z", "", Stays: true),
        new("redo", T("Review"), T("Redo"), "Ctrl+Y or Ctrl+Shift+Z", "", Stays: true),
        new("find", T("Review"), T("Find steps"), "Ctrl+F", ""),
        new("saveVideo", T("Review"), T("Save the screen video"), "", ""),
        new("editVideo", T("Review"), T("Edit the screen video"), "", T("Makes a video with a scene for each step and opens it in the video editor.")),
        new("saveTracks", T("Review"), T("Save the recorded sound and camera"), "", ""),
        new("statistics", T("Review"), T("Guide statistics"), "", ""),
        new("compare", T("Review"), T("Compare with another recording"), "", ""),
        new("email", T("Review"), T("E-mail the saved file"), "", ""),
        new("privacy", T("Review"), T("Check for private information"), "", ""),
        new("identity", T("Review"), T("Replace my user name, computer name and user folder"), "", ""),
        new("rewrite", T("Review"), T("Write the steps as instructions"), "", ""),
        new("introduction", T("Review"), T("Write a title and an introduction"), "", ""),
        new("translate", T("Review"), T("Put the guide into another language"), "", ""),
        new("details", T("Review"), T("Edit title and details"), "", ""),
        new("note", T("Review"), T("Add a note at the start"), "", ""),
        new("insertSteps", T("Review"), T("Put in steps from the step library"), "", ""),
        new("keepSteps", T("Review"), T("Keep steps in the step library"), "", ""),
        new("openSaved", T("Review"), T("Open the saved file"), "", ""),
        new("showSaved", T("Review"), T("Show the saved file in its folder"), "", ""),
        new("newRecording", T("Review"), T("New recording"), "", ""),

        new("open", T("Anywhere"), T("Open a project"), "Ctrl+O", ""),
        new("videos", T("Anywhere"), T("Video editor"), "Ctrl+E", T($"It has keys of its own: press {KeyText.Shown("Ctrl+OemQuestion")} there.")),
        new("several", T("Anywhere"), T("Save several guides"), "", ""),
        new("palette", T("Anywhere"), T("Find any command by name"), "Ctrl+K", ""),
        new("settings", T("Anywhere"), T("Settings"), "Ctrl+OemComma", ""),
        new("names", T("Anywhere"), T("Names for programs"), "", ""),
        new("shortcuts", T("Anywhere"), T("Keyboard shortcuts"), "Ctrl+OemQuestion", ""),
        new("help", T("Anywhere"), T("Help"), "F1", ""),
        new("tour", T("Anywhere"), T("Quick tour"), "", ""),
        new("about", T("Anywhere"), T("About ClickTrail"), "", ""),
        new("whatsNew", T("Anywhere"), T("What's new"), "", ""),
        new("updates", T("Anywhere"), T("Check for a new version"), "", ""),
        new("diagnostics", T("Anywhere"), T("Save diagnostics for support"), "", ""),
    };
}
