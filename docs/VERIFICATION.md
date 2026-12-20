# Verification

For developers and testers: what was tested, when, and on what computer; newest first. Using ClickTrail? Start with the [tutorial](TUTORIAL.md) and the [user guide](USER-GUIDE.md).

Environment for all executed checks: Windows 11 Pro 10.0.26200 / 10.0.26300 (x64), .NET SDK 10.0.401, **one monitor**
1920×1080 at 96 DPI (100 %), en-GB, interactive unlocked desktop, standard (non-elevated) user token.

## Fault tolerance (2026-11-27)

| Check | Result | Covers |
|---|---|---|
| `tests/ClickTrail.Tests` | **326 passed, 0 failed** (3 consecutive runs, `--blame-hang`) | Adds 25 fault-injection tests: transient file locks retried with back-off (including a **real exclusive lock** released after 120 ms), disk-full not retried, retry limit; **damaged summary rebuilt from the step journal**, fallback to a complete `.tmp` snapshot, unreadable empty session skipped; resource levels and frames-in-flight per level; **recording on a nearly full disk keeps the steps, pauses screenshots, explains why and resumes** when space returns; a throwing resource sensor never stops screenshots; the real system monitor; **lost-hook detection** (latency tolerance, too-recent, idle user, tick wrap-around); error throttling and storm detection; bounded LRU image cache (eviction order, rewritten files decoded again, missing files never decoded). |
| `tests/ClickTrail.IntegrationTests` | **17 passed** normally and **17 passed with all 8 CPU cores at 100 %** (a busy-loop process per core) | Real hooks (now at high priority with the watchdog timer), capture, UI Automation, overlay and the end-to-end pipeline under full CPU saturation. |

Not covered: a real silent hook removal by Windows (cannot be forced on demand; the detection rule is unit-tested
and the reinstall path runs the same code as start-up), and the app under real memory exhaustion (the policy is
unit-tested with injected readings; the system monitor's real readings are checked).

## ClickTrail 2.0 (2026-11-27)

| Suite | Result | Covers |
|---|---|---|
| `tests/ClickTrail.Tests` | **301 passed, 0 failed** (4 consecutive runs, with `--blame-hang`) | Everything below, plus: **settings file** (round trip, enum names, corrupt/out-of-range/unknown values fall back and are set aside, missing folder only drops the output location, atomic write); **theme** choice (Classic/Modern × System/Light/Dark), identical keys in every palette and metrics set, WCAG contrast of the dark palette; **data-folder migration** from `StepsRecorderMd` (move, merge without overwriting, nothing to do); **review editing** (edit text and note as one undo step, notes keep line breaks, move/clamp/renumber, insert note, details sanitised, undo/redo order, bounded history, checkpoint for Remove, removal undoable with screenshot purged on save, redaction clears history, cancelled forms change nothing, search filter); notes and title/author/introduction in Markdown; **off-screen renders of the review and Settings in Classic, Modern Light and Modern Dark** (with the WPF Fluent theme). |
| `tests/ClickTrail.IntegrationTests` | **17 passed, 0 failed** | As below. |
| Built app | **Checked** | Toolbar captured in Modern Light, Modern Dark and Classic (title "ClickTrail", dark title bar in dark mode); a real pre-rename data folder was merged into `%LOCALAPPDATA%\ClickTrail` at start-up. |
| `tools/Run-EndToEndDemo.ps1` | **Not run since the rename** | It drives the real mouse and keyboard for about 30 s; run it when the machine is free. |

Fixed while verifying 2.0:

* The click-marker renderer disposed its wait handle when a render timed out while the render was still queued, so
  a late render would signal a disposed object on the renderer thread; the first render on a cold, busy machine could
  also exceed the 5 s limit and lose the marker. It now uses a completion source and a 15 s limit.
* `Frames_in_flight_are_bounded_and_overflow_is_reported_as_dropped` relied on fixed 300 ms sleeps and failed under
  parallel load; it now waits for the encoder to block and for the input queue to drain.
* Once, a full unit-test run hung for over ten minutes with an idle test host; it did not recur in later runs with
  `--blame-hang`, and the cause is unknown. Run the suite with `--blame-hang --blame-hang-timeout 90s` so a
  recurrence names the test.
* The migration left the old data folder in place whenever the new folder already existed; it now merges.

## Version 1

| Suite | Result | Covers |
|---|---|---|
| `tests/ClickTrail.Tests` | **254 passed, 0 failed** | **Review editing:** step removal (file deleted, renumbered, persisted, export shows the new numbering); redaction with the real PNG codec (only the chosen areas become black, clipped to the image, atomic replace without temp leftovers, persisted count, exported image is the redacted one, Markdown note); no-ops outside the image or without a screenshot; view-to-image geometry (scaled display, reversed corners, outward rounding, clipping); confirmation required for both; edits disabled while recording or saving; the viewer window's redaction mode with a real image (drawn areas map to image pixels, too-small areas ignored, Undo, Apply through the editor). Plus everything below. |
| | |  State machine (incl. recovery transition) and command availability; pause/resume; rapid commands; event ordering; grouping of clicks, double-clicks, drags, shortcuts, repeats, wheel; typing/AltGr/modifier-only input discarded; **resync after dropped events** (lost Ctrl release, lost button release); typed text absent from stored data; **password and editable-field names suppressed**; recorder windows excluded; UIA timeout fallback; capture/encode failures, disabled capture, bounded frames; retention; comment ordering; **step journal** (no snapshot rewrite per step, torn last line, idempotent replay, expiry entries); **session locks** (owned, released, stale lock after a crash); settings validation incl. click settings; **observer failure reported as fatal**, pending steps kept; **drag end + drop target stored, described, reloaded and exported**; Markdown golden output, escaping, links, missing screenshots; staged export, cancellation, failures, portability, ZIP layout, MHTML validity; view-model flows incl. **fatal failure → review**, **crash recovery** (yes / no / cancel, locked and empty sessions), **overlay active only while recording** (hidden during pause, comment, stop), live clicks dropped when not recording; **click annotation placement** (negative monitor origins, DPI scaling, kinds, clipping across monitors, bounds); **overlay coordinate conversion** (100/125/150 %, negative origins); **live click events** per kind, raised after the screenshot, none for recorder controls or while paused; saved annotations independent of live effects; **real WPF rendering** of markers (position, translucency, centre dot, R badge, drag arrow, target rectangle retained); Settings preview, Restore Defaults and apply; views load; icons render. |
| `tests/ClickTrail.IntegrationTests` | **17 passed, 0 failed** | Real hooks, capture, PNG, displays, UI Automation against a separate process, end-to-end pipeline (as before), plus: **password box and a text box exposing its text as its name are never recorded by name**; **live overlay**: one window per monitor at the monitor's physical bounds with that monitor's DPI scale, click-through (`WS_EX_TRANSPARENT`, `WS_EX_NOACTIVATE`, disabled), visible but never foreground and focus unchanged; **effect rendered by the overlay but absent from a real screen capture at the same spot** (`WDA_EXCLUDEFROMCAPTURE`); effects removed after the animation and immediately on deactivate; dispose closes every overlay window; **with the overlay and halo shown over another app, `WindowFromPoint` and UI Automation still resolve the app's button**. |
| `tools/Run-EndToEndDemo.ps1` | **Completed** | Real app and real input as before; screenshots in `docs/sample/` carry click markers (one ring, two rings for the double-click, "R" badge for the right-click) on top of the green target rectangle; Settings dialog with the Click highlights group; **step 2 removed through the real Remove link and confirmation** before saving (sample has 9 renumbered steps; `11-review-after-remove.png`); **the app closes cleanly** after saving (no error logged). |
| Live checks of the built app | **Completed** | A recording left behind by a killed process was **offered at the next start** (prompt text verified), opened for review with **Yes**, a step removed (store showed 9 steps renumbered 1–9), and closing with **No** deleted it. These checks found and fixed two bugs: closing the window when nothing needed saving raised "Cannot … Close … while a Window is closing" (present since the first version), and invoking the Remove link through UI Automation blocked until the confirmation closed (would stall screen readers). |

Release build: 0 warnings, 0 errors.

## Not tested (do not treat as passed)

| Item | Why | How to check |
|---|---|---|
| **Mixed-DPI and multi-monitor live overlay** | Only one 100 % monitor available; changing display scaling is a system setting I did not change | M5–M7, M14 |
| Drawing redaction areas with the real mouse in the viewer | The harness cannot reliably bring the viewer to the front; redaction mode was tested in-process with a real window and image (mapping, Undo, Apply), not by dragging | M17 |
| Live overlay appearance during real recording | Overlays are excluded from capture, so screenshots cannot show them; verified by rendering the overlay content directly, not by eye | M15 |
| Cursor halo smoothness | Visual; covered only by the hit-testing and lifecycle tests | M15 |
| Windows 10 before 2004 (no capture exclusion) | Not available; live effects are designed to switch off there | M16 |
| Elevated target windows, UAC prompt, lock screen | Requires interactive elevation | M8–M9 |
| Long recordings, screen reader pass, opening the `.mht` in a browser | Time / manual | M4, M10, M11 |

## Manual checklist

| # | Steps | Expected |
|---|---|---|
| M1 | Start, click in a text editor and the file manager, double-click a file, right-click, Ctrl+S, Stop | One step per action; markers: ring, two rings, "R" badge; green target rectangle still visible |
| M2 | Type a sentence (and a password in a login box) while recording | No text in review, Markdown, MHT or `session.json`; password/text fields described without their contents |
| M3 | Save as Markdown; move the folder; open in a Markdown viewer | Every screenshot displays; links work; missing ones explained |
| M4 | Save as ZIP; open the `.mht` in a web browser and a word processor | All steps and images shown |
| M5 | Two monitors, secondary left of the primary (negative X) | Screenshots, markers and live ripples appear exactly at the clicked point on both monitors |
| M6 | Monitors at 100 % and 150 % | Live ripple size looks the same physical size relative to UI on both; saved markers scale with each monitor |
| M7 | Change display arrangement during recording | Overlay rebuilt; ripples still positioned correctly |
| M8 | Click in an app run as administrator | Not observed or described without details; no crash |
| M9 | UAC prompt during recording | Capture failure explained for those steps |
| M10 | 30 minutes / 1000+ actions | Memory bounded; `steps.jsonl` grows, `session.json` unchanged until pause/stop |
| M11 | Narrator + keyboard: toolbar, Help menu, Settings incl. Click highlights | All controls reachable and announced |
| M12 | Kill the process (Task Manager) while recording, restart | Recovery prompt; Yes opens the steps; No deletes them; Cancel keeps them |
| M13 | Hover/press/focus toolbar buttons | Clear hot, pressed and focus states in every theme |
| M14 | Drag a file between two monitors | Saved screenshot shows start ring and an arrow clipped at the monitor edge; the step's additional details list both points |
| M15 | Record with click effects and halo on | Restrained ripple (~0.4 s), halo follows the pointer, nothing stays behind after Pause/Stop, clicks reach the app, focus never moves to the recorder |
| M16 | Windows 10 1809/1909 | No live effects (unsupported), saved markers still present |
| M17 | In the review, select Redact... on a step, drag two areas (one partly outside the image), Undo one, Apply, confirm; Save as Markdown | Only the remaining area is black in the review, viewer and exported PNG; "Parts of this screenshot were redacted." shown; recording marked unsaved until saved |
| M18 | Select Remove on a step, answer No, then Yes; Save | No change after No; after Yes the step is gone and steps are renumbered in review and export |

## Known limitations

1. **Window chrome follows the running OS** (caption, frame, shadow and corner rounding are drawn by Windows).
2. **Live click effects are invisible to every screen capture**, by design: the same Windows exclusion that keeps
   them out of recorded screenshots also hides them from other screen recorders and screen sharing apps.
   Saved screenshot markers are unaffected. On Windows 10 before version 2004 the exclusion is unavailable, so live
   effects are switched off there.
3. **Text-field names are not recorded.** Clicks in text boxes are described as "in <application>" unless the field
   has a separate accessible label; this protects typed text exposed as a name, at some cost in description detail.
4. **Saved markers are drawn when the step is recorded.** Changing marker settings later does not change existing
   screenshots.
5. **Elevated applications and secure desktop** cannot be observed or captured from a non-elevated recorder.
6. **Application names** come from the executable description (script-hosted apps report the host, e.g. "PowerShell 7").
7. **Key names** follow a US layout; Ctrl+Right Alt is treated as AltGr.
8. **Comment highlights** cover one monitor.
9. **Screenshot timing:** captured when the observer dequeues the action (normally a few milliseconds after input).
10. **Settings are per run** (as in the reference, assumed), including click highlight settings.
11. **MHT output** is valid MHTML with PNG images, not byte-identical to the original application's file.
12. **Review edits are permanent.** Removed steps and redacted pixels cannot be restored (there is no undo after
    confirming). Redaction is solid black only; it hides pixels but cannot hide information that also appears in
    step descriptions or window titles. Steps are renumbered after a removal, so step numbers in an earlier saved
    copy no longer match.
13. **Review edits are an intentional departure from the reference**, which has no editing tools; they were added at
    the owner's request.
