# Architecture

For developers: how ClickTrail is built, from recording to saving. Using ClickTrail? Start with the [tutorial](TUTORIAL.md) and the [user guide](USER-GUIDE.md).

## Projects

| Project | Target | Responsibility |
|---|---|---|
| `ClickTrail.Core` | net10.0 | Models (`RecordingSession`, `RecordedStep`), state machine, input grouping, step text, settings and validation, screenshot retention, session store, and the recording pipeline (`RecordingService`). No Windows APIs, so it is fully unit-testable. |
| `ClickTrail.Windows` | net10.0-windows10.0.19041.0 | Low-level hooks, window/process metadata, UI Automation inspection, GDI capture, display/DPI information, WIC PNG encoding. |
| `ClickTrail.Export` | net10.0 | Markdown document writer and escaping, safe naming, staged export to folder/ZIP, MHTML writer. |
| `ClickTrail.Presentation` | net10.0-windows10.0.19041.0 (WPF) | Views, view models, theme resource dictionaries (all measured values in `Themes/Metrics.xaml`), dialogs, comment overlay, DI registrations. |
| `ClickTrail.App` | net10.0-windows10.0.19041.0 (WinExe) | Prism bootstrapper, manifest (PerMonitorV2, asInvoker), help page, error log. |
| `tests/ClickTrail.Tests` | xUnit | Unit tests for Core, Export and Presentation (view models, theme rendering, view loading). |
| `tests/ClickTrail.IntegrationTests` | xUnit | Real hooks, capture, UI Automation against a separate process, end-to-end pipeline. |

Prism is used for `DelegateCommand`, `BindableBase`, DryIoc dependency injection and `IDialogService`
(Settings, About). Regions and modules are intentionally not used: the app is one window.
Code-behind is limited to view concerns: switching the window between toolbar and review layout, opening
the help drop-down, in-document scrolling, deferring `Closing` to the view model, and the comment overlay's
mouse handling.

## Recording pipeline

```
 hook thread (WH_MOUSE_LL / WH_KEYBOARD_LL)          observer task (one per run)                committer task (one per session)
 ─────────────────────────────────────────           ─────────────────────────────              ─────────────────────────────────
 copy 6 integers → bounded channel (4096)  ──►  InputGrouper (double-click, drag, chords,  ──►  await UIA (≤2 s, else fallback)
 TryWrite; overflow counted                      repeats, typing discarded)                     annotate highlight, encode PNG
 returns immediately                             on StartsAction: 1) capture monitor             write img/NNNN.png, apply retention
                                                 2) start UIA lookup  3) window/process info    save session.json, raise StepRecorded
```

* **Callbacks return immediately.** The hooks never call UI Automation, capture, encode or touch disk.
* **Ordering.** Actions are emitted by the grouper in the order they started; the draft channel is FIFO with a
  single committer, so step numbers always follow input order even when UI Automation answers out of order
  (tested: `Slow_ui_automation_does_not_reorder_steps`).
* **Screenshot timing.** The screen is captured by the observer as soon as the event that *starts* an action
  is dequeued (mouse button press, first key press, first wheel notch) — typically a few milliseconds after the
  input and before the target application has reacted. Each image therefore shows the **action target**, not
  the result. A double-click uses the first press's image; later events never receive an earlier action's
  image because images are bound to the originating event id.
* **Backpressure.** At most `MaxFramesInFlight` (4) uncompressed frames exist. When exceeded, the step is still
  recorded with screenshot status *Dropped* (reported in review and export) instead of blocking input.
  UI Automation uses a single worker with a queue of 4; extra requests return "busy" immediately.
* **Exclusion.** Input over windows owned by the recorder process (by top-level window PID) is ignored, and
  observation is stopped while commenting, so toolbar clicks, the overlay and the comment box are never steps.
* **Failures.** Capture failures (secure desktop, BitBlt errors), encode/disk errors and UIA timeouts are
  recorded on the step with an explanation; nothing is fabricated.

### Grouping rules (`InputGrouper`)

| Input | Result |
|---|---|
| Left press+release, no second press within the system double-click time/rectangle | 1 × Left click (emitted after the double-click time) |
| Two presses within double-click time and rectangle | 1 × Double-click (third press starts a new click) |
| Press and release further apart than the system drag threshold | 1 × Drag |
| Right / middle press+release | 1 × Right/Middle click (emitted on release) |
| Modifier keys alone | nothing (except the Windows key pressed and released alone) |
| Ctrl/Alt/Win + key | 1 × shortcut, e.g. `Ctrl+S`, `Win+E`, `Alt+Tab` |
| Enter, Tab, Esc, arrows, Home/End, PgUp/PgDn, Insert, Delete, F1–F24, Menu, Print Screen, Pause (+Shift) | 1 × key step |
| Letters, digits, punctuation, Space, Backspace, numpad digits, Shift+character, AltGr+character | discarded (typing) |
| Same chord again within 1 s, or auto-repeat | merged, `RepeatCount` incremented |
| Wheel notches in one direction within 1 s | merged |

### Failures, dropped input and privacy of element names

* **Recoverable vs fatal.** `PipelineFaulted` reports a problem with one step or one write; recording continues.
  `ObservationFailed` means the observer itself stopped (for example the input channel faulted): the view model
  stops the recording safely and opens the review with the steps captured so far.
* **Dropped input.** Event ids are consecutive per run, including events the hook had to drop. A gap makes the
  observer call `InputGrouper.Resync`, which emits pending actions, forgets button state and replaces key state
  with the modifiers actually held (`GetAsyncKeyState`), so a lost Ctrl release cannot turn typing into shortcuts.
* **Element names.** For password fields and editable controls (Edit, Document) the element's own name is never
  recorded, because some applications expose typed text there; only the name of a separate label element
  (UI Automation `LabeledBy`) is used (`TargetNamePolicy`). Values are never requested.

## Click visualization

```
observer (after capture) ──ClickObserved──► RecorderViewModel ──(Recording only)──► ClickOverlayService ──► one overlay window per monitor
committer ──ClickAnnotationPlanner (Core, pure) ──► IClickAnnotationRenderer (WPF, own STA thread) ──► PNG
```

* **One drawing routine** (`ClickMarkerDrawing`) serves saved screenshots, the Settings preview and the live overlay.
  Shapes carry the meaning, not colour: left = one ring, double = two rings, right/middle = ring with an "R"/"M"
  badge, drag = dashed start ring, filled end ring and an arrow. A centre dot marks the exact click point, the fill
  is translucent so the control stays readable, and a thin white under-stroke keeps markers visible on dark content.
* **Saved annotations** are drawn after the green target rectangle, before PNG encoding, so every place that shows
  the screenshot (review, viewer, Markdown, MHTML) shows the same marker. Placement is computed in image pixels
  from physical coordinates (`ClickAnnotationPlanner`), sized by the captured monitor's DPI (`CapturedFrame.Scale`),
  and clipped when a drag ends on another monitor. Only the small marker area is rendered and blended.
* **Live effects** are raised by the observer only after the action's screenshot was taken, never for recorder
  windows, and dropped by the view model unless the state is still *Recording*. The overlay is shown only while
  recording and cleared immediately on pause, stop, comment, failure or exit.
* **Overlay windows** cover one monitor each, placed with `SetWindowPos` in physical pixels; local positions use
  that window's DPI (`OverlayCoordinates`), so mixed-DPI layouts and negative coordinates work. Each window is
  `WS_EX_TRANSPARENT | WS_EX_LAYERED | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW`, disabled, shown without activation
  (never takes focus, never intercepts input, invisible to `WindowFromPoint` and UI Automation hit tests) and
  excluded from capture with `SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE)`, so effects cannot appear in
  recorded screenshots. If exclusion is unsupported (Windows 10 before 2004), live effects are not shown at all.
* **Cursor halo** polls the cursor once per rendered frame while enabled; no mouse-move hook is added.
* The overlay is rebuilt when the display layout changes (`SystemEvents.DisplaySettingsChanged`).

## Review editing

`SessionEditor` (Core) edits a finished session in the store: **RemoveStep** removes the step, renumbers the
remaining steps 1..n (stored image names are kept; exports name images by the new number) and writes a snapshot. The
screenshot file stays in the session folder so the removal can be undone; `PurgeRemovedScreenshots` deletes files no
step refers to after a verified save (the whole folder is deleted when the review closes anyway). **Redact** decodes the stored PNG, fills the given image-pixel rectangles with opaque black
(`Redaction.Apply`; deliberately not blur or pixelation), and replaces the file atomically (temp file + move); the
step records how many areas were redacted so the review and exports can say so. The viewer converts rectangles drawn
over the displayed image to image pixels with `RedactionGeometry` (rounded outwards, clipped). Both operations ask
for confirmation, mark the session unsaved, and are only enabled in the Review state. The Remove command is posted
asynchronously so UI Automation clients that invoke the link (screen readers) are never blocked by the modal
confirmation.

`ReviewEditor` (Core) makes the text and structure edits — step description and note (one undo step), move, insert a
text-only **note** step (`ActionKind.Note`, `ScreenshotStatus.NotApplicable`), title/author/introduction — and keeps
a bounded **undo/redo** history per session as snapshots of the step list and document details (`RecordedStep.Clone`).
The view model takes a `Checkpoint` before a `SessionEditor.RemoveStep`, so removal is undoable too; redaction changes
pixels and therefore clears the history. All user text goes through `UntrustedText` like captured text. An edited
description (`DescriptionEdited`) becomes the step's heading in exports. The review's search box filters the step list
in the view model (`Matches`), never the session itself.

## Fault tolerance and resource pressure

Principle: **never lose a recorded step, never crash, degrade the optional parts first.** A step is a few hundred
bytes; its screenshot is megabytes — so under pressure ClickTrail keeps steps and gives up screenshots.

| Threat | Defence |
|---|---|
| Windows silently removes the low-level hooks (callback slower than `LowLevelHooksTimeout` on an overloaded or paging machine) | Hook thread runs at `Highest` priority; callbacks read three integers with `Marshal.ReadInt32` (no marshalling, no allocation) and record the tick of *every* call. A 1 s timer on the hook thread compares that with `GetLastInputInfo`; input that no callback saw for 1.5 s means the hooks are gone → reinstall (at most every 5 s), skip one event id so the observer resynchronises key and button state, and after 5 failed reinstalls complete the channel with an error so recording stops safely (`ObservationFailed`) instead of silently. |
| Low memory | `SystemResourceMonitor` samples `GlobalMemoryStatusEx` (cached 500 ms). `ResourcePolicy`: < 800 MB available or ≥ 90 % load → only 1 uncompressed frame may wait for encoding (normally 4); < 200 MB → screenshots pause, steps continue, each step says why. `OutOfMemoryException` during capture or encoding becomes a step note, never a crash. |
| Disk almost full | Free space on the data drive < 300 MB → screenshots pause (steps continue). Disk-full errors are recognised (`ERROR_DISK_FULL`/`ERROR_HANDLE_DISK_FULL`) and reported per step. |
| Antivirus, indexer, backup or sync client holding a file for a moment | `ResilientIO`: sharing/lock violations and transient access denials are retried with exponential back-off (15 ms … 500 ms, 6 attempts); permanent errors (disk full, bad path) fail at once. Used for session snapshots, the step journal, screenshot replacement, settings and the exporter's final rename. |
| Crash or power loss while saving | Every snapshot is written atomically (temp file, flush to disk, rename). Each step is appended to `steps.jsonl` with a flush as it is recorded. |
| Damaged or missing `session.json` | `Load` uses the snapshot, else a complete `session.json.tmp`, else **rebuilds the recording from the step journal** (`RebuiltFromJournal`, shown in the review). A session that cannot be read at all is skipped, never thrown. |
| Exceptions | UI exceptions are handled and logged; the first is shown, repeats within 30 s are only logged, and 20 within 10 s (an error storm) stop a running recording so its steps go to the review (`ErrorThrottle`). Unobserved task exceptions are observed and logged. A fatal exception triggers a bounded (2 s) emergency snapshot so the next start can offer the recording. `OutOfMemoryException` compacts the heap before anything is shown. The error log rotates at 1 MB (two files at most). |
| Memory growth in long reviews | Review images come from a shared LRU cache of 24 decoded images (`ThumbnailCache`), keyed by path and write time; nothing else keeps pixels alive. |
| Runtime | Workstation GC with background collections, `System.GC.ConserveMemory = 5` (compacts more to keep the heap small), tiered PGO; published builds are ReadyToRun for a faster cold start. |

## Appearance and settings

`JsonFileSettingsService` keeps `RecorderSettings` in `%LOCALAPPDATA%\ClickTrail\settings.json` (schema version 1,
camelCase, enums as names, atomic temp + move; an invalid file is renamed `.bad` and the defaults are used).
`ThemeService` resolves *Modern/Classic* × *System/Light/Dark* to a `ThemeVariant`, sets `Application.ThemeMode`
(the WPF Fluent theme; `None` for Classic), and swaps two merged dictionaries: the metrics (`Metrics.xaml` /
`ModernMetrics.xaml`) and the palette (`Colors.xaml` / `ModernLight.xaml` / `ModernDark.xaml`). Every brush and
metric is referenced with `DynamicResource`, so open windows restyle immediately. With *System* it follows
`AppsUseLightTheme` through `SystemEvents.UserPreferenceChanged`, and it sets the dark title bar with
`DWMWA_USE_IMMERSIVE_DARK_MODE` on every window. `AppPaths.MigrateLegacyData` moves or merges the pre-rename
`%LOCALAPPDATA%\StepsRecorderMd` folder at start-up without overwriting anything.

## State machine

`RecorderStateMachine` is table-driven; invalid triggers are rejected without side effects
(`TryFire` absorbs rapid repeated clicks). Commands are additionally disabled while an asynchronous
operation is in progress.

| From | Trigger | To |
|---|---|---|
| Idle | Start | Recording |
| Recording | Pause | Paused |
| Paused | Resume | Recording |
| Recording, Paused | BeginComment | Commenting |
| Commenting | EndComment | the state before commenting |
| Recording, Paused | Stop | Finalizing |
| Finalizing | Finalized | Review |
| Review | BeginExport | Exporting |
| Exporting | EndExport | Review |
| Review | Reset (New Recording / discard) | Idle |
| Idle | OpenRecovered (crash recovery at startup) | Review |
| Idle, Recording, Paused, Commenting, Finalizing | Fail | Faulted |
| Faulted | RecoverToReview / RecoverToIdle | Review / Idle |

Command availability: Start (Idle), Pause (Recording), Resume (Paused), Stop and Add Comment (Recording,
Paused), Save and New Recording (Review), Settings (Idle, Review), Help/About (always).

Closing the window: Idle closes; Recording/Paused asks *save / don't save / cancel* (stops first);
Review with an unsaved recording asks the same; Exporting asks to cancel the save; Commenting and
Finalizing refuse until finished.

## Coordinate spaces

The process is **PerMonitorV2** DPI aware (manifest). Three spaces are kept distinct:

* **Physical virtual-desktop pixels** (`PixelPoint`, `PixelRect`): hook coordinates, monitor rectangles,
  BitBlt sources, UI Automation bounds, comment regions, highlight rectangles. May be negative.
* **Image pixels**: `CapturedFrame.Bounds` records which physical rectangle an image covers; drawing converts
  with `PixelRect.RelativeTo(frame.Bounds)`.
* **WPF device-independent units**: only inside views. The comment overlay converts its DIP selection with the
  window's `TransformToDevice` and the monitor origin; overlay windows are placed with `SetWindowPos` in
  physical pixels so each monitor's DPI is honoured.

Monitor layout is queried on every capture, so display changes and windows moving between monitors need no
special handling. Each screenshot covers the monitor containing the action (keyboard actions: the monitor
containing the foreground window's centre).

## Persistence and resources

* Session folder per recording: `session.json` (schema version 1, atomic snapshot via temp + move),
  `steps.jsonl` (append-only journal: one line per committed step or retention expiry, so per-step metadata
  cost is constant), `session.lock` (held open by the owning process) and `img/NNNN.png`. Snapshots are written
  at start, pause, stop and save, and clear the journal. Loading replays the journal; a torn final line is ignored.
* **Crash recovery:** at startup, unsaved sessions with steps that no running instance owns are offered
  (newest first): open for review, delete, or keep for later. Saved or empty leftovers are removed. Full-resolution frames are released immediately after encoding; review images are decoded
  lazily at ≤1280 px wide in a virtualised list; the viewer decodes one image at a time.
* Retention ("Number of recent screen captures to store", default 25) deletes older screenshot files during
  recording and marks those steps *Expired*; their descriptions are kept.
* Session data is deleted only after a verified save (when leaving the review) or an explicit discard.
* Hooks run on a dedicated thread and are removed on pause, stop, failure and application exit
  (`App.OnExit` → `ShutdownAsync`). The UIA worker is disposed on exit.

## Export

`RecordingExporter` writes to a hidden staging folder (`.name.partial-<guid>`) beside the destination (or
to a temporary file for ZIPs), verifies every written file (existence and byte length), and then commits
with a single rename. Cancellation or any failure removes the staging data, leaving nothing at the
destination. Existing folders are never replaced; existing ZIP files are replaced only after the Save
dialog's overwrite confirmation. Captured text is treated as untrusted: bidirectional overrides and control
characters are stripped (`UntrustedText`) and Markdown metacharacters are escaped (`MarkdownText`); MHTML
content is HTML-encoded.
