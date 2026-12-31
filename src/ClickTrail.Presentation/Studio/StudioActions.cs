using ClickTrail.Presentation.Services;

namespace ClickTrail.Presentation.Studio;

/// <summary>Everything the video editor can do. The menus, the keys, the command palette and the list of shortcuts are all made from this one list.</summary>
public static class StudioActions
{
    public static IReadOnlyList<WindowAction> All => new WindowAction[]
    {
        new("new", T("File"), T("New video"), "Ctrl+N", T("Start a new video with one title card.")),
        new("open", T("File"), T("Open a video..."), "Ctrl+O", T("Open a composition (.json).")),
        new("save", T("File"), T("Save"), "Ctrl+S", T("Save the composition. The version before it is kept in the history.")),
        new("saveAs", T("File"), T("Save as..."), "Ctrl+Shift+S", T("Save the composition as another file.")),
        new("script", T("File"), T("From a script..."), "", T("Make a first draft from a text file: a scene for each paragraph, a chapter for each line that starts with #.")),
        new("fromVideo", T("File"), T("From a video..."), "", T("Make a video from an .mp4 that exists, or from the screen video of a recording: scenes where the picture changes or the voice pauses, with its own sound.")),
        new("template", T("File"), T("Save as a template..."), "", T("Keep the look of this video (size, colours, voice, cards) as a template for others.")),
        new("translate", T("File"), T("In another language..."), "", T("All words of the video in one list, to write in another language: as a video of its own, or as one more sound track with captions.")),
        new("folder", T("File"), T("Show in folder"), "", T("Open the folder of the composition.")),
        new("start", T("File"), T("Close the video"), "Ctrl+W", T("Go back to the start page.")),

        new("undo", T("Edit"), T("Undo"), "Ctrl+Z", T("Undo the last change."), Stays: true),
        new("redo", T("Edit"), T("Redo"), "Ctrl+Y or Ctrl+Shift+Z", T("Make the change again."), Stays: true),
        new("delete", T("Edit"), T("Delete what is selected"), "Delete", T("Take out the selected words, thing or scene.")),
        new("ripple", T("Edit"), T("Delete the marked part and close the gap"), "Shift+Delete", T("Take out all that is between the in and out marks; what comes after moves up.")),
        new("addScene", T("Edit"), T("New scene after this one"), "Ctrl+Enter", T("Put an empty card after the selected scene.")),
        new("copyScene", T("Edit"), T("Copy the scene"), "Ctrl+D", T("Put a copy of the selected scene after it.")),
        new("split", T("Edit"), T("Split the scene here"), "S", T("Make two scenes of one, where the playhead is.")),
        new("join", T("Edit"), T("Join with the next scene"), "Ctrl+J", T("Make one scene of this one and the next.")),
        new("up", T("Edit"), T("Move the scene up"), "Alt+Up", T("Put the scene before the one before it.")),
        new("down", T("Edit"), T("Move the scene down"), "Alt+Down", T("Put the scene after the one after it.")),
        new("earlier", T("Edit"), T("Move what is selected a frame earlier"), "Alt+Left", T("Nudge the selected thing to the left.")),
        new("later", T("Edit"), T("Move what is selected a frame later"), "Alt+Right", T("Nudge the selected thing to the right.")),
        new("marker", T("Edit"), T("Put a marker here"), "M", T("Note this moment with a name. Things can be tied to it.")),
        new("draw", T("Edit"), T("Draw an animation..."), "Ctrl+Shift+D", T("Draw by hand over the scene, one drawing after another, with the ones before and after seen faintly. With a drawing selected, go on with it.")),
        new("filmFace", T("Edit"), T("Film your face..."), "Ctrl+Shift+F", T("Film yourself with the camera: a drawn character of the scene, or the 3D presenter, does at once what your face does, and does it in the video too.")),
        new("symbol", T("Edit"), T("Insert a symbol..."), "Ctrl+E", T("Greek letters, arrows, operators and other signs for formulae.")),
        new("tidy", T("Edit"), T("Look for filler words and long pauses"), "Ctrl+T", T("Find \"um\", \"uh\" and long pauses in the narration, to take them out.")),
        new("retake", T("Edit"), T("Put a new recording in the scene..."), "", T("Replace the recorded screen of the selected scene with another recording (.mp4); the rest of the video stays as it is.")),
        new("tighten", T("Edit"), T("Work out zooms and cuts for the scene"), "", T("For a recorded screen: zoom to what is pressed, leave waiting out, and play long typing faster.")),
        new("hidePlaces", T("Edit"), T("Cover private places in recorded screens"), "", T("Read the text of the recorded screens and cover e-mail addresses, passwords, keys and the like. Look the video through afterwards.")),

        new("play", T("Play"), T("Play or pause"), "Space", T("Play from here, or stop.")),
        new("back", T("Play"), T("Play backwards"), "J", T("Again: faster.")),
        new("stop", T("Play"), T("Stop"), "K", T("Stop where it is.")),
        new("forward", T("Play"), T("Play forwards"), "L", T("Again: faster.")),
        new("slowBack", T("Play"), T("Play slowly backwards"), "Shift+J", T("A quarter of the speed.")),
        new("slow", T("Play"), T("Play slowly"), "Shift+L", T("A quarter of the speed.")),
        new("frameBack", T("Play"), T("One frame back"), "Left", ""),
        new("frame", T("Play"), T("One frame on"), "Right", ""),
        new("secondBack", T("Play"), T("One second back"), "Shift+Left", ""),
        new("second", T("Play"), T("One second on"), "Shift+Right", ""),
        new("previous", T("Play"), T("The scene before"), "PageUp or Up", ""),
        new("next", T("Play"), T("The next scene"), "PageDown or Down", ""),
        new("previousThing", T("Play"), T("Select the thing before"), "OemComma", T("Go through steps, elements, overlays, sounds and markers without the mouse.")),
        new("nextThing", T("Play"), T("Select the next thing"), "OemPeriod", T("Go through steps, elements, overlays, sounds and markers without the mouse.")),
        new("first", T("Play"), T("To the start"), "Home", ""),
        new("last", T("Play"), T("To the end"), "End", ""),
        new("in", T("Play"), T("Mark the in point"), "I", T("Playing, looping and deleting start here.")),
        new("out", T("Play"), T("Mark the out point"), "O", T("Playing, looping and deleting end here.")),
        new("clearMarks", T("Play"), T("Clear the marks"), "Alt+X", ""),
        new("loop", T("Play"), T("Play over and over"), "Ctrl+L", T("Start again at the in point when the end is reached.")),

        new("select", T("Trim"), T("Move things"), "V", T("Drag things on the timeline; drag an end to make it longer or shorter.")),
        new("rippleTool", T("Trim"), T("Ripple: longer or shorter"), "B", T("Drag the end of a scene: all that comes after moves along.")),
        new("rollTool", T("Trim"), T("Roll: move the cut"), "N", T("Drag the cut between two scenes: one gets longer, the other shorter, and no word moves.")),
        new("slipTool", T("Trim"), T("Slip: another part of the clip"), "Y", T("Drag a clip: it stays where it is and shows another part of its film.")),
        new("slideTool", T("Trim"), T("Slide: between its neighbours"), "U", T("Drag a scene: the ones beside it give way.")),
        new("snap", T("Trim"), T("Snap to other things"), "Ctrl+Shift+N", T("What is dragged jumps to words, cuts, markers and the playhead when it is near.")),
        new("zoomIn", T("Trim"), T("Zoom the timeline in"), "Ctrl+Plus", ""),
        new("zoomOut", T("Trim"), T("Zoom the timeline out"), "Ctrl+Minus", ""),
        new("zoomAll", T("Trim"), T("The whole video on the timeline"), "Ctrl+0", ""),

        new("scenes", T("View"), T("Scenes"), "Ctrl+1", T("The storyboard: a picture of every scene.")),
        new("words", T("View"), T("Words"), "Ctrl+2", T("The whole narration: edit the video by its words.")),
        new("checks", T("View"), T("Checks"), "Ctrl+3", T("What to look at before the video is made.")),
        new("gallery", T("View"), T("Ready-made scenes"), "Ctrl+4", T("Scenes to start from.")),
        new("history", T("View"), T("History"), "Ctrl+5", T("Every change since the video was opened, and the versions saved before.")),
        new("renders", T("View"), T("Videos being made"), "Ctrl+6", T("The list of videos that are made one after another.")),
        new("movement", T("View"), T("Movement of the scene's elements"), "Ctrl+7", T("Every key of the scene, and how each value and its speed change.")),
        new("asText", T("View"), T("The scene as text"), "Ctrl+8", T("Edit the scene the way it is written in the file.")),
        new("settings", T("View"), T("Every setting"), "Ctrl+9", T("Every setting of the scene, of what is selected, and of the whole video, each with what it does.")),
        new("voice", T("View"), T("With the voice"), "Ctrl+Shift+V", T("Read the narration for the preview: exact times and sound, a little slower.")),
        new("sharper", T("View"), T("Sharper or quicker preview"), "Ctrl+Shift+P", T("Quick, sharp, or as sharp as the video.")),

        new("record", T("Voice"), T("Record the scene's words"), "R", T("Read the scene's narration aloud; the take becomes its voice.")),
        new("cancelTake", T("Voice"), T("Throw the take away"), "Escape", T("Stop recording and keep nothing."), Stays: true),
        new("nextTake", T("Voice"), T("Use another take"), "Ctrl+R", T("Go through the takes of the scene.")),
        new("writeDown", T("Voice"), T("Write down what is said"), "", T("Put what your recorded voice says into the scenes as their text, and give each word the time at which it is said. Done on this computer.")),
        new("moveRecord", T("Voice"), T("Record a movement by hand"), "Shift+R", T("Play, and drag an element in the picture: its way becomes its movement.")),

        new("check", T("Video"), T("Check the video"), "F7", T("Pace, reading time, colours, spelling, private details and more, with a click to each place.")),
        new("make", T("Video"), T("Make the video..."), "Ctrl+M", T("Choose a file; the video is made while you go on working.")),
        new("pauseRenders", T("Video"), T("Pause or resume making videos"), "Ctrl+Shift+M", ""),

        new("palette", T("Help"), T("Find a command"), "Ctrl+K", T("Type a few letters to find any command.")),
        new("shortcuts", T("Help"), T("Keyboard shortcuts"), "Ctrl+OemQuestion", T("Every key of the video editor.")),
        new("report", T("Help"), T("Save a problem report..."), "", T("A ZIP to send to whoever helps you: this video with made-up words and blank pictures, versions, and the kinds of errors. Nothing in it says what the video is about.")),
        new("help", T("Help"), T("User guide"), "F1", ""),
    };

    public static WindowAction Of(string id) => All.First(a => a.Id == id);

    /// <summary>Keys that a text box needs itself while it is typed in: all without Ctrl or Alt, except function keys, and the ones that edit text.</summary>
    public static bool BelongsToText(System.Windows.Input.Key key, System.Windows.Input.ModifierKeys held)
    {
        if (key is >= System.Windows.Input.Key.F1 and <= System.Windows.Input.Key.F24 or System.Windows.Input.Key.Escape) return false;
        if ((held & (System.Windows.Input.ModifierKeys.Control | System.Windows.Input.ModifierKeys.Alt)) == 0) return true;
        return held == System.Windows.Input.ModifierKeys.Control && key is System.Windows.Input.Key.Z or System.Windows.Input.Key.Y or System.Windows.Input.Key.Left or System.Windows.Input.Key.Right or System.Windows.Input.Key.Home or System.Windows.Input.Key.End
            or System.Windows.Input.Key.Delete or System.Windows.Input.Key.Back;
    }
}
