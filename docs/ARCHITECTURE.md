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
  (UI Automation `LabeledBy`) is used (`TargetNamePolicy`).
* **Java programs** (`JavaNames`, `JavaAccess`). To UI Automation a window made with Java's own toolkits is one empty pane; its controls
  are told only by Java's Access Bridge. That library comes with Java, is loaded into the one who asks and waits for the other program.
  So ClickTrail starts itself once more as a helper without a window (`ClickTrail java-names`), which loads the library and answers one
  question in each line. When it fails or stands still, only the helper is stopped, and the recording goes on. The helper gets ready
  when a recording begins and a Java window is open, ends after ten minutes without a question, and rests for five minutes after three
  failures. With an administrator's rights it loads only a library from the folders of Windows and of installed programs.
* **Business programs that answer scripts** (`ScriptedNames`, off unless turned on). The clients of some business systems draw their
  screens themselves, but put an object for scripts into the system's list of running objects. ClickTrail calls it by the names of its
  members, so it needs no library of the maker's. A client that waits for its server blocks every call, so it is asked on a thread of
  its own: first whether it is busy, then what is at the point. A step waits 0.7 seconds at most, and while a question is open no other
  is asked. The member with a field's contents is not among those that are called. What was found counts only when the screen is still
  the same afterwards: a click can bring the next screen, where another control has the same id. The object is taken when a recording
  begins and let go when it ends.
* **Kept texts (off unless turned on).** Values are requested only while *What you type into fields* or *What terminals
  and code editors show* is on, and never from a password field, a field whose name says that it holds a secret, a field to
  black out, or a program that is blacked out or not recorded. `TypingNotes` (Core, pure) hears from the observer that something
  is typed, but not which letters, asks `IShownTextReader` for the field's text once typing rests, and hands the finished text
  over when the field is left. `TextGrid` puts words read from a picture back into lines and columns for terminals that are
  only drawn. `KeptText.Of` is the only way for a text from outside into a step: it bounds and cleans it.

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
| Antivirus, indexer, backup or sync client holding a file for a moment | `ResilientIO`: sharing/lock violations and transient access denials are retried with exponential back-off (15 ms … 500 ms, 6 attempts); permanent errors (disk full, bad path) fail at once. Used for session snapshots, the step journal, screenshot replacement, settings, kept video pieces and the exporter's final rename. A finished video that gets captions, sound tracks or details is tried for about four seconds (12 attempts), as looking through a large file takes a scanner longer; so is a downloaded voice that is removed or replaced. |
| A text that keeps a pattern busy, or a computer so busy that the time for it runs out | `PatternTime`: a pattern has ten seconds and a second try (it is real time, so it also passes while the program waits for the processor). In the privacy search, a text that still cannot be looked through counts as private as a whole; in a video, a text that may hold a secret is replaced by dots. Texts over 200,000 characters are looked through in parts. A person's own `/pattern/` runs in the way that never looks back (`RegexOptions.NonBacktracking`) when it can. `PatternTimeTests` tries long texts of every kind. |
| Crash or power loss while saving | What somebody made (recordings, compositions, drawings, takes of a voice, looks, settings, guides) is written atomically: temp file, flush to disk, rename (`ResilientIO.WriteAtomic` and `WriteText`; a test finds every other way of writing a file). Each step is appended to `steps.jsonl` with a flush as it is recorded, after its screenshot was flushed. The video editor's drafts are written on the side (`DraftStore.KeepAsync`), so nobody who writes waits for a busy disk. |
| A file that is kept to save time lost its end in a power cut: it has its length, but zeros where the end should be | It is looked at before it is used, and made again: a piece of video by the last page of the file with pictures in it (`Mp4Pieces.HasItsEnd`), what was worked out from a picture or a clip by a seal at its end (`WorkedOut`). Speech that is kept is flushed to disk before it gets its name. |
| A damaged video file | `Mp4Pieces` compares every number in its lists with the size of the file before it makes room for anything. So the file is refused, and does not ask for gigabytes of memory. |
| The computer is busy while a shader file is tried out | Each drawing then waits for its turn, a small one as long as a large one. `OwnShaders.Whole` takes that wait off, as a single row shows it. What looks too slow all the same is measured again when somebody asks later (`Finding`), so no file is called too slow for good because of one moment. |
| Crash, power loss or a full disk while a screen video, sound or camera is recorded | A video is written in fragments, each with a list of its own pictures (`RecordedFile`), and a sound with a length that is put right as it grows. So each file can be used up to its last moments, whatever stopped it. `Mp4Pieces.Finish` makes an ordinary MP4 of the fragments in the same file: only a list goes to its end, so it takes a moment however long the video is, can be interrupted at any point, and makes room for the list when the disk is full. `TrackFiles.Recover` does the same at the next start. The screen recorder takes only as many pictures as the computer has time for, and a camera gives none while the computer sleeps. An encoder gets them one right after another, as some would fill each gap with the picture after it. When one came later is written down beside the video (`PictureTimes`), and `Finish` gives them these times. `ClipReader` keeps them: the system's reader would spread the pictures evenly (`Mp4Pieces.MomentsOf`). |
| A device or an encoder that does not answer any more | Everything is asked to open and to close without holding up the rest (`TrackRecorder`, 10 s), and the encoder is waited for only while it asks for pictures (`RecordedFile.EndsAsync`, 20 s). After that it is left to itself: **Stop** always ends, what was written is kept, and the message says what is missing. |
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

While Windows has a contrast theme on, `ThemeService` uses a palette made of the system's own colours (`Contrast.xaml`). The text size of
Windows is followed by every window (`TextSize`): its content grows, wraps or scrolls, and no window gets larger than the screen.
[ACCESSIBILITY.md](ACCESSIBILITY.md) says what is checked, and how.

## Words of the windows

The program is written in English, and the English text itself is the key to its translation: `T("Open file")` in code,
`{ctl:T 'Open file'}` in XAML (both lead to `AppWords.T` in Core). A text with numbers or names is written as an interpolated string,
`T($"{done} of {all} steps")`: the key is then `{0} of {1} steps`, so a translation can put them in another order. `T(n, "1 step", $"{n} steps")`
chooses between one and more, and a translation gives a text for each form that its language has (`WordForms`). `N("…")` marks a
text that is kept as data, such as a scene's name, and is translated where it is shown.

* **The list.** `src/ClickTrail.Core/Words/en.json` holds every English text by the place where it is met. It is made from the built
  program, not by hand. A test (`WordListTests`) reads the compiled windows and methods and fails when a text is missing from
  the list, or is put together so that nobody could translate it. To write the list again after changing texts, run that test with
  `CT_WORDS_DIR` set to the folder `Words`, then build again.
* **Translations** lie beside it (`de.json`, `es.json`, …; format `clicktrail.words.v1`, read by `WordFile`). A person's own files in
  `%APPDATA%\ClickTrail\Languages` come first, then those of the program, then English. The language is chosen once, before the first
  window (`AppWords.Use`), and only by the program with windows: the command line, the MCP server and what assistants read stay English.
* **Guides.** The sentences of steps are written once, in the guide's language (`RecordingSession.Language`, from
  `RecorderSettings.LanguageOfGuides`), and stay as they are. Headings, details and the recorder's own notes are kept in English and
  put into words when they are shown or saved: `GuideWords` takes those a guide brings along, else ClickTrail's own in its language.
  A guide without a language is English, as all older ones are. `GuideTexts` knows which texts ClickTrail wrote itself, so that putting a guide
  into one of its languages leaves only people's own words to translate.
* **Keys.** Settings and code keep the names of keys in English (`KeyText.Of`); `KeyText.Shown` and `KeyPrints` give the names that are
  printed on the user's keyboard, in the windows and in guides. `TakenKeys` holds the global keys that another program had first.
  Signs stand on other keys in other countries: a recorded step has them as they are printed (`KeyChord`, from `KeySigns`, which asks
  for the keyboard of the window in front), and in `UsKeys` as a US keyboard has them, where that differs. The second form finds the
  names of shortcuts that go by a key's place, and presses the right key in an automation draft.
* **Checks.** `WordFile.Problems` finds lost numbers, missing Alt letters, dots and line breaks. In the tests, every picture of a window
  also asks for each language whether two things in it have the same Alt letter (`AltLetters`). To see the windows in a language, run
  the window tests with `CT_WORDS` set to its code; `made-up` writes every text a third longer, which shows what would be cut off.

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

Screenshots are kept as PNG. `ExportImages` makes the smaller ones that a person asked for: a largest width, JPEG, or WebP for the
formats that a web browser shows (`RecordingExporter.ShowsWebP`). The system can read WebP but not write it, so `WebPWriter` (Core,
plain C#) is ClickTrail's own writer of its lossless form (RFC 9649): it guesses each pixel from its neighbours, finds repeats, packs
pictures with few colours, and gives frequent values short codes. A test reads its pictures back and compares every pixel.

## Making videos

One JSON file describes a video: the *composition* (`VideoComposition`, format `clicktrail.video.v1`). Core works out everything that
happens in it without drawing, so most of it is tested without a screen. Only the last steps paint and code.

```
 composition ──► CompositionTimeline ──► CompositionRenderer ──► VideoPieces ──► Mp4Pieces.Join ──► checks
 scenes, voice,  when each scene, word,  the picture of one      pieces of up    one MP4 with       every frame there,
 look, sound     step and element        moment (WPF; 3D with    to 12 seconds,  sound tracks,      picture and sound
                 begins                  Direct3D 11)            kept, reused    captions, chapters as long as made
```

* **Timeline.** `CompositionTimeline` takes the length of each narration, finds when each word is said, and gives every scene, step,
  element, camera movement and sound its moment. Scenes begin on whole frames.
* **Where a sentence ends.** `SpeechPhrasing.Sentences` cuts a narration into sentences. One can begin with a command in small letters
  ("ren gives a file a new name."), and none ends after a shortened word ("approx. five"). `Thoughts` puts short sentences together and
  gives every thought its pause. Inside a thought the voice runs on over a full stop before a small letter, so there a sentence is given
  to it with a capital letter.
* **When a word is said.** A natural voice speaks thought by thought, and `NaturalVoices.Joined` puts the thoughts and their pauses
  together, so it knows when each one begins. That stays with the sound (`PcmAudio.Thoughts`; in a kept clip, the marks of the WAV file).
  `Reading` says which said words belong to which written word (as code, `2>&1` is said as "2 greater than and 1") and about how long each
  is said. `SpeechTiming` then only works out the words inside a thought: the longer the voice pauses, the more surely a sentence ends
  there, and what is said between two such pauses lasts about as long as its words ask for. Of recordings and other voices less is known:
  their words are laid over the whole of the sound. A time that a scene sets itself (`wordTimes`) always wins. Captions, steps, marks and
  the presenter's gestures all go by these times (`CompositionTimeline.NarrationWords`).
* **Kinds of scenes.** A kind of scene (`SceneKind`) is a `SceneFamily` in files of its own. It says what is wrong in its settings
  (`Problems`), plans what stands where and when as a sheet of figures (`Plan`), lists the words it shows (`Words`) and describes itself
  for people who cannot see it (`Describe`). One renderer paints all sheets. The checks, the guide pages, the scene gallery, the lists
  of words to translate, the hiding of private words and the tests all go through `SceneFamilies.All`, so a new kind has them from
  the start. `Bits.cs` is a short, complete example.
* **The same moment is always the same picture.** Any frame can be asked for alone, so several drawers (`FrameWorkers`) work side by side.
  Each frame has a fingerprint that is worked out without painting it. A frame with the fingerprint of the one before is neither drawn nor
  coded: `StillFrames` puts it into the finished piece as "the same as before".
* **Pieces.** `VideoPieces` cuts the video where scenes change, at most every 12 seconds, and codes two pieces at once. A finished piece is kept
  under the fingerprint of its frames (`RenderCache`: 8 GB, 30 days), so a small change, a stopped render or a playlist with the same
  opening draws only what is new. `Mp4Pieces.Join` puts the pieces together without coding again.
* **A wanted file size.** The system's encoder has no way to be told a size: it ignores its two-pass setting, and a set bit rate gives still
  text and wild movement the same room. So the video is made at its usual quality first. When its picture is larger than the room that
  the sound and the details leave, `SizeFit` (Core, without any coder, so its tests are quick) chooses a few pieces. Those are read back
  from the finished pieces and coded at lower qualities, only to measure them. The planner then finds one quality for the whole, a step
  up or down for single pieces, and every piece is drawn and coded once more with its own. The largest are made again when the sum is
  still too large. What was measured is noted beside the kept pieces, so the next render of the same video plans at once.
* **Sound.** `CompositionSound` mixes voice, music and effects, and `SoundsKept` codes the mix once. For more than ten minutes the mix lies in
  temporary files instead of in memory, so a long video takes no more memory than a short one (measured in
  [VERIFICATION.md](VERIFICATION.md)). `DiskRoom` says before it starts when the disk has too little room.
* **The voice's library.** The natural voices need a library (`onnxruntime.dll`) of which Windows has an older copy, for its finder of faces.
  The copy that is loaded first serves the whole program, and the voice cannot run with the older one. `VoiceLibrary` therefore loads
  ClickTrail's own before the finder is used (it serves both), and the voice does not start when it finds another one there. Speech to text
  uses the same library.
* **Speech to text.** `SpeechToText` (Windows) runs the model. Its engine needs more than a gigabyte of memory and ends its whole program when
  a file of the model is wrong, so it works in a helper as Java's names do (`ClickTrail speech-to-text`, `Helpers`): a line with a piece of sound
  goes in, a line with words and their times comes out. A recording and an open video go on whatever happens there, and stopping it frees its
  memory at once. Everything else is in Core and is tested without a model. `SpokenWords` parts a sound in its pauses, in pieces of at most 24
  seconds. `SpokenScenes` finds out which words belong to which scene. It compares what is heard with the text that is there: a text stays, its words
  get times, and what is missing is put in. Only the words whose time cannot be worked out from the voice's pauses get a `wordTimes` entry; the
  words between two of them are spread over the voice between them. `SpokenText` keeps a recorded screen's text in step when it is cut, split,
  joined or shortened, and `TranscriptEdit` lets a corrected word keep its time.
* **Fallbacks.** Without a graphics card's encoder the system's own is used, without Direct3D 11 the processor draws 3D scenes, and without that
  they are drawn plainly. A video whose pieces do not fit together is made once more as a whole, without the kept pieces.
* **Checks.** `VideoStudio.Check` looks at a composition before anything is rendered (settings, pace, words, colours, private details, the text
  as a phone shows it). The finished file is read back frame by frame before it takes its name.

The video editor (`Presentation/Studio`) changes the same JSON file as text (`JsonTextEdit`, `SceneEdits`, `StudioEdits`), so comments and the
order of the settings stay, and what a person writes by hand and what the editor does never fight. Its preview asks the same renderer
for a smaller picture. The drawing board is a part of it: a drawing is a file of its own (`clicktrail.drawing.v1`), and a changed drawing goes
into a new numbered file, so nothing drawn is lost.

**Film your face** is a part of the editor too (`FilmingViewModel`, `StudioViewModel.Filming`). `IFaceCamera` (Core) is all that it knows of a
camera, so its tests use a made-up one. `FaceCamera` (Windows) gives each picture two ways: into a file, and to `LiveFace`, which looks for the
head from where it was before (`HeadFollower`) and reads the eyes, brows and mouth against how this person looked while the face was learnt
(`FaceReading`). It takes about 10 ms a picture and always goes on with the newest one, so it does not fall behind. The preview asks a
`LiveCharacter` what a character does at a moment instead of reading a film. While the scene plays, each picture that is drawn notes when the
scene began on the clock of the film, and the middle of these notes says which part of the film belongs to the scene (`from`). Afterwards the
film is read as a whole, as any other is, with what comes before and after each picture: that is what the preview shows then, and it is what the
video will show.
