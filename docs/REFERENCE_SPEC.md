| Review edits (added on request) | Redact... and Remove links on each step; redaction mode in the screenshot viewer | Not in the reference: added at the owner's explicit request, overriding the original "no editing tools" rule |
| Review | Same window grows# Visual reference specification

## Chosen reference

**Classic Windows 10 Steps Recorder** (`psr.exe`, Win32 toolbar and review window), light theme, 100 %
scaling, English (United States) — the default named in the brief. No reference screenshots were supplied.

## What could and could not be inspected

The development machine runs **Windows 11 Pro 10.0.26200** (en-GB UI, one 1920×1080 monitor at 96 DPI).
Its `psr.exe` (10.0.26100.8875) is the **redesigned** Steps Recorder, not the classic one:

![Windows 11 Steps Recorder](screenshots/reference/win11-24h2-psr-toolbar.png)

Measured from that build (physical pixels, 100 %):

| Item | Value |
|---|---|
| Window rect | 415 × 104 (DWM frame 401 × 97) |
| Client area | 399 × 65 |
| Window class / content | `UARWnd` hosting a XAML island (`DesktopWindowXamlSource`) |
| Content | Phase-out banner; buttons "Start Record", "Stop and Review", "Settings" |

Because this is a different version (different controls, labels and layout), it is **not** used as the
visual reference, and these measurements are recorded only to document why. **No pixel measurement of the
classic Windows 10 interface has been verified.**

## Implemented specification (status per item)

"Assumed" means implemented from knowledge of the classic application and Windows 10 conventions, not
measured. All numeric values live in `src/ClickTrail.Presentation/Themes/Metrics.xaml` and
`Colors.xaml`, so they can be corrected in one place.

| Area | Implemented | Status |
|---|---|---|
| Window title | "ClickTrail"; "ClickTrail - Recording Now"; "ClickTrail - Recording Paused" (the reference used "Steps Recorder") | Assumed (titles while finalizing/saving are additions: "- Preparing Recording", "- Saving") |
| Window chrome | Native caption (icon, minimise, close; maximise disabled in toolbar mode); not resizable as a toolbar; resizable review | Native rendering — follows the running OS (Windows 11 here, Windows 10 elsewhere) |
| Toolbar order | Start/Pause/Resume Record · Stop Record · Add Comment · (gap) · Help **?** with drop-down arrow | Assumed |
| Toolbar labels and access keys | Start Record (Alt+A), Pause Record (Alt+U), Resume Record (Alt+S), Stop Record (Alt+O), Add Comment (Alt+C); tooltips include the keys | Assumed |
| Toolbar metrics | Button height 30, padding 7/8, icon 16, icon–text gap 6, toolbar padding 4, help gap 24 | Assumed |
| Typography | Segoe UI 9 pt (12 px), GDI-like "Display" text formatting | Windows 10 system font; size assumed |
| Button states | Transparent; hot `#E5F3FF`/`#CCE8FF`; pressed `#CCE8FF`/`#99D1FF`; disabled = GrayText + icon 35 % opacity; dotted focus rectangle | Windows 10 toolbar convention; not measured against psr |
| Icons | Original vector icons (red dot, pause bars, blue stop square, speech bubble, blue help circle) | Original artwork; deliberately not copied |
| Help drop-down | ClickTrail Help · About ClickTrail · — · Settings... | Item set and order assumed |
| Settings dialog | "ClickTrail Settings": Output Location + Browse..., Enable screen capture Yes/No, Number of recent screen captures to store (25), OK/Cancel | Fields from the reference; layout assumed |
| Settings lifetime | Current application run only | Matches the reference behaviour as remembered; assumed |
| Comment | Full-screen white fog on every monitor, drag to highlight (green outline), "Highlight Problem and Comment" box with OK/Cancel | Title from the reference; visuals assumed |
| Review | Same window grows to 860 × 640; toolbar becomes New Recording · Save · ?; document: "Recorded Steps", introduction, links (steps / slide show / additional details), "Step N: (time) description" bars with Previous/Next, screenshot, Additional Details | Structure modelled on the reference document; wording is original |
| Enlargement | Click a screenshot → viewer window with Previous/Next (also the slide show) | Assumed |
| Save | Common Save dialog; "ZIP File (*.zip)" first; Markdown types added after it | ZIP/MHT from the reference; Markdown types are the intended addition |
| New Recording | Prompts if unsaved, then starts recording immediately | Assumed |

## Implementation captures (classic style, captured before the rename to ClickTrail)

| State | File |
|---|---|
| Idle toolbar | `screenshots/implementation/01-toolbar-idle.png` |
| Settings dialog | `screenshots/implementation/03-settings-dialog.png` |
| Recording toolbar | `screenshots/implementation/04-toolbar-recording.png` |
| Paused toolbar | `screenshots/implementation/05-toolbar-paused.png` |
| Comment highlight and box | `screenshots/implementation/06-comment-overlay.png` |
| Review | `screenshots/implementation/07-review.png`, `10-review-after-save.png` |
| Screenshot enlargement | `screenshots/implementation/08-screenshot-viewer.png` |
| Save dialog (cropped) | `screenshots/implementation/09-save-dialog.png` |

Not yet captured: help drop-down open, hovered/pressed/focused toolbar buttons, unsaved-recording prompt.

## Needed to verify fidelity

To claim pixel fidelity, the following are required from a **Windows 10** machine (state the build, theme,
scaling and language) at 100 % scaling, each as a PNG of the window including its frame:

1. Idle toolbar; recording; paused (with the pointer away from the toolbar).
2. One toolbar button hovered, one pressed, one keyboard-focused; the disabled Stop/Add Comment buttons.
3. Help drop-down open.
4. Settings dialog.
5. Add Comment: full screen while highlighting, and the comment box.
6. Review window after stopping (top of the document and one step), and an enlarged screenshot if available.
7. Save As dialog; the prompt shown when starting a new recording without saving.

With these, update `Metrics.xaml`/`Colors.xaml`, then run a side-by-side diff (same OS build, theme and
DPI), masking only nondeterministic regions such as timestamps in step headings and the contents of recorded
screenshots. Running this app on Windows 11 will always differ in the caption, frame, shadow and corner
rounding, because those are drawn by the operating system.
