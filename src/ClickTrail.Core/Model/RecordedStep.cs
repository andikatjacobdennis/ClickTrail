namespace ClickTrail.Core.Model;

/// <summary>
/// One recorded step. Captured application text (window titles, element names) is untrusted
/// and is sanitised by <see cref="Text.UntrustedText"/> before it is stored.
/// </summary>
public sealed class RecordedStep
{
    public int Number { get; set; }
    public DateTimeOffset Timestamp { get; set; }
    public TimeSpan Elapsed { get; set; }
    public ActionKind Action { get; set; }
    /// <summary>Friendly sentence, e.g. "User left-clicked “Save” in Example Editor".</summary>
    public string Description { get; set; } = "";
    /// <summary>True when the description was written or changed in the review; it then also becomes the heading.</summary>
    public bool DescriptionEdited { get; set; }
    /// <summary>Key chord such as "Ctrl+S" for keyboard steps; never typed text.</summary>
    public string? KeyChord { get; set; }
    /// <summary>Number of grouped repetitions (key repeats, wheel notches). 1 for a single action.</summary>
    public int RepeatCount { get; set; } = 1;
    /// <summary>For mouse-wheel steps: true when scrolling down (towards the user).</summary>
    public bool ScrolledDown { get; set; }
    public string? ApplicationName { get; set; }
    public string? ProcessName { get; set; }
    public int? ProcessId { get; set; }
    public string? WindowTitle { get; set; }
    public string? TargetName { get; set; }
    public string? TargetControlType { get; set; }
    public PixelRect? TargetBounds { get; set; }
    /// <summary>Menu or tree path to the clicked element ("File › Save As"), or the list or tab it is in.</summary>
    public string? TargetPath { get; set; }
    /// <summary>A check box's or toggle's state when it was clicked.</summary>
    public string? TargetState { get; set; }
    public PixelPoint? Pointer { get; set; }
    /// <summary>For drags: where the button was released (physical virtual-desktop pixels).</summary>
    public PixelPoint? DragEndPoint { get; set; }
    /// <summary>
    /// For drags: the way the pointer went while the button was held, from the press to the release (physical
    /// virtual-desktop pixels, a few pixels apart), so a video can draw the stroke as it was made.
    /// </summary>
    public List<PathPoint>? DragPath { get; set; }
    /// <summary>For drags: accessible name of the element under the release point (same privacy policy as targets).</summary>
    public string? DropTargetName { get; set; }
    /// <summary>Screenshot file name relative to the session folder (e.g. "img/0001.png").</summary>
    public string? ScreenshotFile { get; set; }
    /// <summary>Virtual-desktop area covered by the screenshot, in physical pixels.</summary>
    public PixelRect? ScreenshotBounds { get; set; }
    public ScreenshotStatus ScreenshotStatus { get; set; }
    /// <summary>Human-readable explanation when no screenshot is available.</summary>
    public string? ScreenshotNote { get; set; }
    /// <summary>Number of areas permanently blacked out in the screenshot after recording.</summary>
    public int RedactedAreas { get; set; }
    public string? Comment { get; set; }
    public PixelRect? CommentRegion { get; set; }
    /// <summary>Non-fatal diagnostics, e.g. "UI Automation timed out".</summary>
    public string? InspectionNote { get; set; }

    /// <summary>The web page's address when the step happened in a browser (opt-in).</summary>
    public string? PageAddress { get; set; }
    /// <summary>Version of the program the step happened in (bug-report mode only).</summary>
    public string? ProgramVersion { get; set; }

    /// <summary>What kinds of things were hidden ("e-mail address, password field"), never the hidden content.</summary>
    public string? HiddenWhat { get; set; }

    /// <summary>Adds kinds to <see cref="HiddenWhat"/> without repeating any.</summary>
    public void NoteHidden(IEnumerable<string> kinds)
    {
        var all = (HiddenWhat ?? "").Split(", ", StringSplitOptions.RemoveEmptyEntries).Concat(kinds)
            .Where(k => !string.IsNullOrWhiteSpace(k)).Distinct(StringComparer.Ordinal).ToList();
        HiddenWhat = all.Count == 0 ? null : string.Join(", ", all);
    }

    /// <summary>Left out of every export (kept in the review and in projects).</summary>
    public bool ExcludeFromExport { get; set; }
    public bool HasScreenshot => ScreenshotStatus == ScreenshotStatus.Captured && ScreenshotFile is not null;
    public bool IsNote => Action == ActionKind.Note;

    /// <summary>Shallow copy (all members are immutable values or strings), used for undo snapshots.</summary>
    public RecordedStep Clone() => (RecordedStep)MemberwiseClone();
}
