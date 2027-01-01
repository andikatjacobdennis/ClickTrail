# ClickTrail roadmap

**Goal:** the best free, local Windows tool for **software documentation** — step-by-step guides **and** coding /
software video tutorials — for **any** application: web apps, modern desktop apps and legacy software.
One recording produces a written guide (Markdown, HTML, PDF, DOCX), a video (MP4/WebM/GIF) and video chapters —
with no account, no cloud, no watermark and no export paywall.

### Design principles: extremely intuitive, highly configurable

* **Works with zero setup.** Press Record, do the task, press Stop: the defaults produce a good guide.
* **One-click presets** instead of option hunting: *SOP guide*, *Bug report*, *Coding video*, *Training video*,
  *Privacy-first* — each a saved profile users can copy and adjust.
* **Progressive disclosure.** Common options first, advanced ones behind "More options"; a tabbed, **searchable**
  Settings window; every option has a plain-language description.
* **Everything is undoable** in the review; destructive actions say exactly what will happen.
* **Keyboard first:** every command has a shortcut, shown in tooltips and in a Ctrl+K command palette.
* **Discoverable:** first-run tour (skippable), empty states that explain the next step, contextual tips.
* **Accessible:** screen-reader names, full keyboard use, high contrast, 200 % text scaling.

### Works with web, desktop and legacy software

Step names come from the richest source each application offers, falling back automatically:

| Application kind | Source of step names | Status |
|---|---|---|
| Web apps in any modern browser | UI Automation of the browser's accessibility tree (links, buttons, fields) + page title; page URL per step (opt-in) | ✅ |
| Modern desktop apps (native, managed and cross-platform frameworks, office suites) | UI Automation | ✅ |
| Older native desktop apps (classic Windows API frameworks, 4GL tools) | UI Automation → the older accessibility interface → window class + control text | ✅ (#102) |
| Java desktop apps (many ERP clients) | The Java accessibility bridge | ✅ (#103) |
| ERP desktop clients | The client's own interface for scripts (opt-in) | 🟡 (#104) |
| Remote and virtual desktop sessions, mainframe terminal emulators, games — no accessibility at all | Offline OCR of the text under the pointer (the OCR built into Windows), labelled "read from screen" | ✅ (#105) |

Status: ✅ done · 🔨 in progress · 🟡 partly done · ⬜ planned. Features are built in tested batches; each batch ends
with the unit tests green and the app checked on screen.

## Why users would switch (positioning, from the Nov 2026 market scan)

| Pain with today's tools | Our answer |
|---|---|
| Popular guide tools paywall exports (free plans: no PDF/HTML/Markdown, or only the first steps; no MP4) | Every format free and unlimited, no watermark |
| Free tiers are browser-only; desktop capture costs extra | Native desktop capture of any Windows app via UI Automation |
| Cloud upload of screens that contain customer data; auto-redaction is "Enterprise only" | Everything local; offline OCR + secret-pattern + UI Automation redaction for everyone |
| Subscriptions keep rising; free tiers shrink | Free, open, no account |
| The step recorder that came with Windows is deprecated, and its suggested replacements (screenshot and video tools) dropped the step log | Real steps, a command line compatible with the old recorder's options, and a modern UI |
| The best auto-zoom video tools are Mac-only, paid or non-commercial | Element-aware auto-zoom, shortcut overlay and chapters on Windows, free |

Closest competitor: a new offline Windows guide tool (UI labels, typed steps, HTML only). Our edge: free export to every format,
automatic redaction, CLI + enterprise policy, and video + guide from one recording.

## Batch 1 — Professional foundation ✅

1. ✅ Settings saved between runs (`settings.json`, atomic write, corrupt-file fallback)
2. ✅ Modern Windows 11 (Fluent) look
3. ✅ Dark theme
4. ✅ Follow the Windows light/dark setting live
5. ✅ Classic Windows 10 look kept as an option
6. ✅ Dark title bars on every window

## Reliability ✅ (cross-cutting)

R1. ✅ Hook watchdog: detects and reinstalls input hooks Windows removed silently under load; high-priority hook thread
R2. ✅ Adaptive capture under memory pressure (fewer frames in flight, then screenshots paused, steps kept)
R3. ✅ Screenshots pause on a nearly full disk; steps continue
R4. ✅ Retried, atomic file writes (antivirus / indexer / sync locks)
R5. ✅ Recording rebuilt from the step journal when its summary file is damaged
R6. ✅ Error throttling and storm protection; unobserved task exceptions; emergency snapshot on fatal errors; rotating log
R7. ✅ Bounded image cache for long reviews; GC tuned to conserve memory; ReadyToRun publish

## Batch 2 — Review editing ✅

7. ✅ Edit a step's description (Edit... form; edited text also becomes the export heading)
8. ✅ Add / edit / delete a step's note (comment)
9. ✅ Reorder steps (move up / down, drag and drop in the thumbnails)
10. ✅ Insert a manual text-only step (tip, warning, heading)
11. ✅ Merge two steps · split a step
12. ✅ Undo / redo for every edit
13. ✅ Search and filter steps
14. ✅ Rename the recording (title, author, description)
15. ✅ Crop a screenshot
16. ✅ Annotate: arrow, rectangle, ellipse, highlight, text callout, numbered badge
17. ✅ Blur / pixelate as well as black-box redaction (blur clearly labelled as weaker)
18. ✅ Replace a screenshot (picture file or clipboard), re-take it, and revert image edits
19. ✅ Zoomed close-up of the clicked area (or any chosen area), placed in the opposite corner
20. ✅ Keyboard shortcuts in the review (Ctrl+Z, Ctrl+Y, Ctrl+F, Ctrl+S, Esc clears search)
21. ✅ Step thumbnails sidebar for fast navigation

## Batch 3 — Export & sharing (all free) ✅

22. ✅ Single-file HTML (images embedded, works offline in any browser)
23. ✅ PDF
24. ✅ DOCX document
25. ✅ Copy the whole guide to the clipboard as rich text with images (paste into e-mail, chat, issue trackers and wikis)
26. ✅ Copy one step (image + text)
27. ✅ Title page: title, author, date, logo, summary
28. ✅ Export templates / brand colours: work instruction, handout, checklist and report, with your colours, a cover, a list
    of steps and lines at the top and bottom of each page, for DOCX, PDF and web pages; your own as a file to share
29. ✅ Markdown presets for popular code-hosting sites, wikis and static documentation-site generators (front-matter, admonitions)
30. ✅ Plain text / HTML for knowledge bases
31. ✅ Open the result or its folder after saving
32. ✅ Recent recordings list (reopen, export again)
33. ✅ Save / open a project file (`.ctrail`) to keep editing later
34. ✅ Import recordings made with the old step recorder that came with Windows (`.mht`/`.zip`)
35. ✅ Choose which steps to export (selection)
36. ✅ Smaller screenshots in exports: a maximum width, saved as JPEG with a quality, or as WebP, which keeps every
    pixel and takes well under half the room of PNG. The system cannot write WebP, so ClickTrail has a writer of its
    own for the lossless form (web pages, web archives, Markdown and wiki pages; DOCX and PDF cannot hold it)

## Batch 4 — Recording power ✅

37. ✅ Global hotkeys (start/resume, pause, stop, comment, capture now) that work when the recorder is not focused,
    with keys you choose in Settings
38. ✅ System-tray icon with menu and recording indicator
39. ✅ Start countdown (3-2-1)
40. ✅ Record one program only (screenshots cropped to its window)
41. ✅ Record a screen region only
42. ✅ Record a chosen monitor only
43. ✅ Auto-pause when the screen locks, and while a permission prompt or another protected screen is shown: recording
    then goes on by itself, with a step that says a prompt was answered
44. ✅ Optional typed-text steps ("Type 'Contoso' in Name"), off by default: read from the field when it is left,
    never from the keys and never from password fields; shown in the review and read by the privacy check before a
    guide is shared
45. ✅ Manual "capture now" step (hotkey, tray, pill)
46. ✅ Step and time limits with auto-stop
47. ✅ Minimise to a small floating recording pill
48. ✅ Ignore list: apps whose input is never recorded
49. ✅ Exclude-from-capture list: windows blacked out automatically (password managers, mail, chat)
50. ✅ Richer step text from UI Automation: menu paths, the list or tab an item is in, checkbox state
51. ✅ Remember toolbar position and last save folder and type

## Batch 5 — Privacy & automatic redaction (offline) ✅

52. ✅ On-device OCR of screenshots (the OCR built into Windows)
53. ✅ Detect and suggest redactions: e-mail, phone, IP, GUID, IBAN/card numbers
54. ✅ Detect secrets: API keys (`sk-`, `ghp_`, AKIA…), JWTs, connection strings, SAS tokens
55. ✅ Custom words / regex to always redact (names, customer IDs)
56. ✅ Auto-box password fields and chosen fields by name: every password field that can be seen, and the fields of a
    list, in screenshots; blacked-out programs are black in the screen video too
57. ✅ Review panel: accept / reject each suggestion before export
58. ✅ "Safe to share" check before saving (unreviewed suggestions warning)
59. ✅ Strip metadata (computer name, user name, paths) from step text on request
60. ✅ Redaction audit list in the export (what was hidden, not the content)

## Batch 6 — Video & coding tutorials 🟡

61. ✅ Screen video recording alongside the steps (hardware H.264 encode, pointer drawn in, up to 4K live), of the
    screen, an area, or one program's windows alone, also when others lie over them; a moved window is followed, one
    with a new size is fitted in, a closed one keeps its last picture; older systems record its place on the screen
    and say so
62. ✅ Output resolution presets: VGA 640×480, XGA 1024×768, SXGA 1280×1024, WXGA 1280×800,
       Full HD 1920×1080, QHD 2560×1440, 4K UHD 3840×2160, 8K UHD 7680×4320 — plus Native and Custom;
       aspect-ratio mismatches are letterboxed, never stretched
63. ✅ Frame rate 15 / 24 / 30 / 60 fps (bitrate chosen for sharp text), and a quality for the screen video and videos
    made from steps: small file, balanced, or sharp text; the settings tell about what a minute takes, from measured
    videos
64. 🟡 Export MP4 and animated GIF (with GIF size optimisation) — WebM is not there: the system has no writer for
    such files and no encoder for the sound they need, and only some computers have a picture encoder for them, from
    their graphics driver (looked up on a current system)
65. ✅ Steps become video chapters (WebVTT, video-site chapter timestamps), also inside the MP4
66. ✅ One recording → video + matching Markdown guide (chapters at each step)
67. ✅ Auto-zoom to the clicked element's bounds (UI Automation), smooth pan — in recorded screens the zooms are made
    from the presses, the bounds of what was pressed and long typing, with room round them, none for what is large
    already, near presses share one, and they are plain zooms the author can change; videos made from screenshots
    zoom in on the click point, easing in and out
68. ✅ Keystroke / shortcut overlay (from the existing chord detection), rendered at export so it can be turned off
69. ✅ Shortcut command names for popular code editors and IDEs (`Ctrl+K Ctrl+C → Comment selection`): steps and the
    keys overlay say what well-known shortcuts do, by the kind of program; own names with item 107
70. ✅ Click ripples rendered into the video (optional), and a highlight behind the pointer in recorded screens; there
    the rings tell left, right, double and held presses apart
71. ✅ Cursor smoothing — the pointer drawn in composed and step-made videos moves on smooth, human curves (123); a
    recorded pointer that was kept apart is smoothed too: small tremble is taken out, it never comes late, and at
    each press it is exactly where it was
72. ✅ Microphone narration: record a scene's words in the video editor, take by take, or use your own files for a
    scene or a sentence (181)
73. ✅ Sound while recording, each source in a file of its own that is in step with the video over hours: a
    microphone, and everything the computer plays; a level for each, and a word when nothing is heard; off by
    default, and an organisation can forbid it
74. 🟡 Webcam bubble (position, size, shape) — the camera is recorded in a file of its own beside the screen (device
    and size to choose) and shown as a bubble or a card in a corner, beside the screen, over the whole frame or off,
    changing smoothly between and within scenes, and out of the way of the pointer; it was tried with made-up devices
    and made pictures only, not yet with a real camera
75. ✅ Captions (SRT/VTT) from step text — speech-to-text of narration 🟡: what is said in a recorded screen, in your
    own takes, in a video you have or in a sound file becomes text and captions, each word at its time, on this
    computer, after a model was downloaded once on request (25 languages of Europe); it was tried with a small
    made-up model and made voices only, not yet with the real one
76. ✅ Trim start/end and cut sections — in the video editor and as plain settings ("from", "to", "cuts"); waiting at
    the start and at the end is found and left out by itself
77. ✅ Speed up long typing / idle stretches automatically — found from the pointer, the keys, the steps and the
    picture itself; typing plays faster with a badge, waiting is cut or plays faster, never while the recorded voice
    speaks
78. ✅ Re-take one step and splice it into the video and guide — a step's screenshot can be retaken (18), and a new
    recording or video takes the place of one scene of a video, with its own pointer, sounds, zooms and covers; the
    command puts its steps into the guide too
79. ✅ Pause/resume without gaps in the final video
80. ✅ Redaction applied to video frames too (same OCR/secret rules) — the text is read each time the picture changes,
    followed while it scrolls, and covered from a little before to a little after; what could not be read or was not
    looked through is said; it can miss something, so a video must be looked through before it is published
81. ✅ Code and terminal text kept in the steps (off by default): lines and columns as on the screen, a code block in
    every saved format, "text is kept" shown while recording

## Batch 7 — Professional distribution & automation ✅

82. ✅ Command line compatible with the old Windows step recorder's options (`/start /stop /output /sc /maxsc /gui 0`)
83. ✅ Headless export: `ClickTrail export <project> --format pdf|md|docx|html|txt|json|mp4|gif`
84. ✅ Per-user setup with uninstaller (no admin, silent mode, upgrade in place, manifest-based safe uninstall), the
    same program as an MSI package (repair, upgrade in place, open after install) and as a portable ZIP that keeps
    its data beside itself, and a package-manager manifest made with each build
85. ✅ Single-instance app with file associations (`.ctrail`)
86. ✅ Enterprise policy (registry): forced privacy rules, words to find, allowed export formats, AI features, the
    folders ClickTrail uses — and the same rules as an ADMX template with an explanation for each
87. ✅ Bug-report mode: OS build, app version and file version of the clicked process (opt-in)
88. ✅ Crash recovery for edited (not only recorded) sessions
89. ✅ Accessible: contrast themes and the text size of the system are followed while it runs, everything but drawing freehand
    can be done with the keyboard, names and messages for screen readers, and a check of every window in every look
    ([docs/ACCESSIBILITY.md](ACCESSIBILITY.md))
90. ✅ Localisation: every text of the windows in one list that is made from the program, a translation file for each
    language, and tests that find a missing text, a lost number, two equal Alt letters or words that are cut off
91. ✅ In-app "What's new" and help pages
92. ✅ Diagnostics export (logs without content) for support

## Batch 8 — Integrations & optional local AI ✅

93. ✅ Optional AI: rewrite step text and write a title and an introduction, in the review and on the command line. A
    model on this computer or your own key; off by default; private details are taken out first, and you see each
    text before it is used
94. ✅ Translate a guide: its words in one file to put into another language, by hand or with the text helper (`guide
    words`, `guide translate`), as a guide of its own
95. ✅ Export ready for wikis and documentation sites (front matter, call-outs), and as wiki text in two kinds of markup with
    its pictures
96. ✅ "Send to" e-mail with the ZIP attached (opens the mail client; nothing is uploaded by the app)
97. ✅ Copy-to-folder and scripting hooks after save
98. ✅ Step library: reuse common steps across guides — steps kept under a name with their screenshots, put into any
    guide where they are needed; a shared folder for a team; also from the command line
99. ✅ Compare two recordings (what changed in a process)
100. ✅ Guide statistics: duration, steps per app, time per step

## Batch 9 — Any application: web, desktop, legacy 🟡

101. ✅ Web: page URL and title on each step (opt-in; query strings stripped by default)
102. ✅ Older native apps: the older accessibility interface and window-class / control-text fallback when UI Automation has no name
103. ✅ Java desktop apps via the Java accessibility bridge: buttons, menus, lists, trees, tabs and table cells by
     name, a field by its label. The bridge comes with Java and must be turned on; a step says when it is off
104. 🟡 ERP desktop clients that answer scripts: names of buttons, fields, tabs and table cells, and the transaction with
     its program and screen (opt-in). Tried only with a made-up client in a process of its own: no real one was at hand
105. ✅ Remote and inaccessible apps (remote desktop sessions, terminal emulators): OCR of the text under the pointer, marked "read from screen"
106. ✅ The same for terminal programs of large computers; one that only draws its screen is read from the screenshot
     into rows and columns (tried with made-up screens only)
107. ✅ Per-application naming profiles (e.g. treat a VB6 grid's cells as "row N, column X"): own names for shortcuts
     and controls, cells by row and column, shared as files

## Batch 10 — Built for AI assistants ✅

ClickTrail records *structured* facts — app, window, element name and type, keys, time, screenshot — which is exactly
what an AI assistant needs to write documentation, test cases or bug reports. Everything stays local unless the user
connects an AI tool themselves.

108. ✅ AI-ready JSON export with a published JSON Schema (`clicktrail.steps.v1`): steps, element info, image paths
109. ✅ MCP server (`ClickTrail.exe mcp`, stdio): tools `list_recordings`, `get_recording`, `get_step_screenshot`,
        `start_recording`, `pause`, `stop`, `add_note`, `export` — usable from any AI assistant that supports the
        Model Context Protocol
110. ✅ Redaction enforced before anything reaches an AI tool (unreviewed suggestions block MCP access to screenshots)
111. ✅ "Copy for AI" button: Markdown + JSON in one prompt-ready block, with screenshots optional
112. ✅ Prompt packs: write an SOP, write test cases, write a bug report, write release notes, translate
113. ✅ Export steps as automation drafts (browser-automation scripts for web apps, UI Automation scripts for desktop apps) for
    a person or an AI to refine: a PowerShell script with nothing to install, or a Copy for AI prompt pack
114. ✅ `llms.txt`-style index for a folder of guides so assistants can find the right one

## Batch 11 — Intuitive and configurable ✅

115. ✅ Presets / profiles: SOP guide, Bug report, Coding video, Training video, Privacy-first (copy, edit, import/export)
116. ✅ Tabbed, searchable Settings window with plain-language descriptions
117. ✅ Ctrl+K command palette listing every command and its shortcut
118. ✅ Customisable keyboard shortcuts: the global ones, and every key inside the main window and the video editor
119. ✅ First-run tour and helpful empty states
120. ✅ Contextual tips (e.g. "Redact suggestions found — review before saving")

## Batch 12 — Screen-video editing (parity with the leading paid video editors) ✅

Gathered from the current feature set of the market-leading commercial screen recorder/editor; everything here runs
locally and free. Items already listed in Batch 6 are not repeated.

121. ✅ Cursor recorded as data (place about 60 times a second, shape, presses with what was pressed and how long,
     shortcuts, never typed text) when "Kept apart" is chosen in the settings, while the video is recorded without it
     — drawn at export, so it can be changed afterwards
122. ✅ Replace, enlarge or hide the cursor after recording — a pointer kept apart is shown as recorded or as an
     arrow, hand, cross, beam or pen, in a size and a colour, or hidden always, while it rests or while text is
     typed; in compositions the drawn pointer can be an arrow, cross, pen or beam, and shows only where asked
123. ✅ Smooth cursor path between clicks: a person's hand in composed videos (gently curved reaches at a person's pace, a settle and a press, carried on from scene to scene, the screen changing as the click lands) and recorded drag paths drawn again with their rhythm
124. ✅ Spotlight on any region (composed videos), and a magnifier over a place, beside it, or following the pointer
125. ✅ Optional click sound (made in the app, timed to each click ripple)
126. ✅ **Video made from the recorded steps** — pan and zoom across the screenshots, cursor animated between the clicked
        elements, titles from step text (no live video needed)
127. ✅ Step titles as lower-thirds
128. ✅ Arrows, boxes, text, call-outs, highlights, spotlights, blur and key caps on the video, timed to the second
129. ✅ Freeze or extend a frame while narration explains it (steps last until their narration ends)
130. ✅ Transitions between steps: fade, cut, slide, zoom and wipe, with a chosen length
131. ✅ Edit the video by editing its transcript: in the editor's Words page, delete words to cut them from the text,
     from your recording and from the video
132. ✅ Remove filler words and long pauses: `video tidy`, and **Find filler words** in the editor, where you untick
     what stays
133. ✅ Noise removal for narration (on-device): `voice.denoise` takes a steady noise (a fan, a hum) from under your
     recorded voice, and `voice.gate` turns the background down by 18 dB in its pauses
134. ✅ Loudness normalisation, levelling (every narration brought to the same level) and music ducked under the voice
135. ✅ Narration generated from step text (on-device text-to-speech, choice of voice, shortcut names spoken)
136. ✅ Animated word-by-word captions: a few words at a time, the word being said lit up, timed to the voice itself (its pauses found in the sound), lines never ending on "the" or "to"; the subtitles file follows the same timing
137. ✅ Captions and narration in other languages, translated by hand or with the text helper (`video words --fill`)
138. ✅ Separate files for the screen, the camera, the microphone, the computer's sound and one program's sound, all
     with the video's time, mixed at export with a volume for each; the computer's sound is lowered under the voice,
     and all stay in step after cuts; a part that plays faster has no recorded sound
139. ✅ Record the sound of one application only: the recorded program's, with what the programs it starts play, also
     when it is started later or again
140. ✅ Padded background, gradient, glowing mesh or dotted backdrop, rounded corners and shadow around the screen,
     and camera layouts: bubble, card, beside the screen, full or off
141. ✅ Vertical 9:16 videos (Shorts template, custom canvas sizes, screens cut to the upright frame around each click
     — see 252); in recorded screens the picture follows the pointer as it moves within a scene, with a zone in which
     it rests and a limited speed
142. ✅ Webcam background blur or removal (on-device), by comparing with a picture of the empty room or with seconds
     in which nobody is in it: the camera must stand still and the light must stay the same; tried with made pictures
     only
143. ✅ Interactive web player: chapter list, searchable transcript, click to jump (`player`)
144. ✅ Clickable hotspots in the web player (`hotspots`)
145. ✅ Quizzes in the web player and a training package (SCORM) export (`scorm`)
146. ✅ Brand themes as video templates: colours, card layout and animation, captions, transitions, logo, intro, outro and section cards, shareable as a file; users make their own
147. ✅ Watermark or logo overlay (any corner)
148. ✅ Batch rendering of whole playlists, and one list for every export: many guides, each in several forms, made in
     the background while the person works on; also `ClickTrail export <folder> --format docx,pdf`
149. ✅ Audio-only export (the narration and click sound track as WAV)
150. ✅ Replace one step's image while keeping its edits; open a screenshot in another image editor — marks, hidden
     areas, crop and click go onto a picture of the same shape; what the other program saves comes back by itself
151. ✅ Import existing videos to add captions, chapters and effects — parted where the picture changes or the voice
     pauses, with its own sound, and captions put to time from a text or taken from a captions file
152. ✅ PDF with embedded fonts for all scripts (subset, searchable), also those whose letters join or change (Arabic,
     Hebrew, the scripts of India, Thai, Khmer and more); pages of guides that run from right to left are mirrored

## Batch 12 — Professional videos written by AI ✅

ClickTrail renders; any AI assistant (or a person) writes. Everything is plain JSON with published schemas.

153. ✅ Natural voices on this computer: a downloadable neural voice model, 31 American, British and Indian English voices
154. ✅ Narration from step text, click sounds, typing sounds, and the sound track alone as WAV
155. ✅ Video compositions in layers (schema clicktrail.video.v1): step, image, card, code and diagram scenes
156. ✅ Code scenes: syntax colours, line numbers, highlighted lines, typed in with a caret and key sounds
157. ✅ Animated diagrams: class, interface, abstract, object and note boxes; inherits, implements, uses, creates, contains, calls arrows
158. ✅ Presenter personas (friendly Indian-English teacher, professional, beginner guide, senior engineer, quick tips) and user personas
159. ✅ Tutorial style for recordings: drafted composition with title and closing cards, framed screen, pointer, zooms, narration
160. ✅ Video templates: seven built in (one modern), users save their own from any video or as JSON
161. ✅ Playlists (schema clicktrail.playlist.v1): shared defaults, numbered videos, thumbnails, descriptions with chapters and tags
162. ✅ Subtitles of the narration (SRT) and chapter times for video descriptions
163. ✅ Tools for AI assistants: authoring guide, personas, templates, voices, screen text, draft, render video and playlist
164. ✅ Command line: `ClickTrail video guide|personas|templates|voices|draft|render|playlist|template-save`
165. ✅ AI operates the computer's interface itself (windows, elements, click, type, keys, scroll, screenshots, programs, start/stop recording) to capture demos — opt-in, banner, corner stop, no password typing
165a. ✅ Lectures: pictures, UML 2 class diagrams (compartments, notes, multiplicities, self and side-by-side arrows), plain editor look, review and quiz cards
165b. ✅ Built-in 3D presenter: a pen with arms and legs that walks, 40 emotions, 30 actions, confetti and sparkles, directed by the scene and the words
165c. ✅ Accessible videos: burned-in captions kept clear of the presenter, chapter signpost with progress dots, readable font
165d. ✅ Your own narration (recorded per scene), voice matching, spoken forms of words, cumulative pauses, even loudness
165e. ✅ Drawing in videos: a "draw" overlay moves the hand along a path with the button held while the drawing appears under the pen (brush strokes, shapes dragged out, or a teacher's ink); the AI draws on the real screen point by point (ui_drag) and moves the pointer without clicking (ui_move)
165f. ✅ A modern look ("modern" template): titles that arrive a word at a time, glowing backdrop, word-by-word captions, an end-screen card with room for end-screen links, quiet whooshes and pops, motion blur on the moving pointer
166. ✅ A timeline editor in the app for compositions: drag scenes, words, steps, elements, overlays, sounds and
     markers; trim; preview
167. ✅ Microphone and webcam layers; recorded cursor data — each is a file of the recording, drawn or mixed in when
     the video is made

## Batch 13 — What professional video editors use 🟡

Gathered from the tools and habits of professional editors of tutorial videos for video sites. Items already listed
above are not repeated. They landed in tested batches, each checked frame by frame (sound: measured sample by sample).
All are built but two, whose parts that are missing and the reasons stand with them (254, 264). Every voice step, look and
fix in them is off unless the composition asks for it.

### Cutting and pacing

168. ✅ J-cuts and L-cuts: the next scene's voice starts before its picture, or the voice carries on over the next picture (a scene's "voiceEarly" and "voiceCarry", up to 5 s; captions, speaker names and caption files follow the voice)
169. ✅ Speed ramps: ease into and out of a sped-up stretch instead of a sudden jump in speed (a scene's "speedUps" with rate and ramp, a "4×" badge; clicks, keys, zooms and the hand's blur follow the faster action; the narration keeps its own speed)
170. ✅ Punch-in zoom on a cut, to hide a jump within the same shot (a scene's "punchIn": scale, moment and what to keep in view)
171. ✅ Freeze frame with an explanation: the picture stops, a call-out explains, then it plays on (a scene's "freezes": a short flash, the picture dimmed, a pause mark and a call-out pointing at the place; everything after it comes later)
172. ✅ Pacing check before rendering: scenes that stay still too long, long intros, long silences (check_video, and in the notes of every render; silences with something new on the screen, countdowns, end screens, freezes and speed-ups are not flagged)
173. ✅ Cuts on the beat: scene changes moved to the nearest beat of the music ("canvas.cutsOnBeat"; exact for the music styles; for your own music the beat is found by listening, which suits music with a steady beat and is approximate where the music fits itself to the video's length)
174. ✅ Attention breaks suggested every 20–40 seconds (a zoom, a picture, a new view) (check_video names stretches of 40 s with nothing new)
175. ✅ Cold open: the best moment shown first as a hook, then the intro ("coldOpen": a scene, from where, how long, with or without its words, labelled "Coming up"; your recordings still find their scenes)
176. ✅ A teaser cut made from the chapters (render_video's "teaser": a few seconds of each chapter's first screen, a title, upbeat music and a closing card)
177. ✅ Recap card at the end, made from the chapter titles ("recap": the chapter names one at a time, before the closing card, said aloud if asked)
178. ✅ Rough cut from a written script: one placeholder scene per paragraph, timed by reading speed (the rough_cut tool; headings become chapter cards)
179. ✅ Reading time of each scene and a words-per-minute target for the narration ("voice.wordsPerMinute"; check_video names scenes far from it and the pace that would fix them)
180. ✅ Plain-language check of the narration: long sentences, rare words, idioms (sentences over 22 words, a list of words with a plainer form, and common idioms; a word list, not a full grammar check)
181. ✅ Retakes by sentence: record your narration a scene or a sentence at a time in the video editor, or as files,
     and keep the best take (the clearest is kept, or the one you choose, and they are joined with a natural gap; the
     recording script lists the sentence files)

### Timeline and editing tools

182. ✅ Ripple delete, roll, slip and slide trims in the timeline editor
183. ✅ Markers and notes on the timeline, kept in the composition
184. ✅ Play backwards and forwards with keys, in and out marks, and frame stepping in the preview
185. ✅ Proxy previews: quick low-resolution renders while editing
186. ✅ Keyframes for any overlay or element property (position, size, opacity, rotation, scale, blur, value, colour)
     with easing curves
187. ✅ Curved motion paths for overlays
188. ✅ Adjustment layers: a look, blur, zoom or any of 30 effects applied to everything beneath for a stretch of time
189. ✅ Nested scenes: a group of scenes reused in several videos as one block — a scene with `"use"` takes scenes, or
     a named chapter, from another composition; `video compile` joins chapters or runs of scenes into one video
190. ✅ Shape masks with soft edges, and mattes
191. ✅ Overlay blend modes (screen, multiply, overlay, add, darken, lighten, difference, soft light) and opacity
192. ✅ Version history of a composition, with a compare scene by scene — `video versions`, `video compare` and `video
     restore`
193. ✅ Collect project: copy every picture, sound and recording a video uses into one folder — `video collect`
194. ✅ Find missing media and relink it — `video relink`

### Layouts and scenes

195. ✅ Picture-in-picture: a second screen or clip in a corner window
196. ✅ Split screen: two screens side by side, such as before and after
197. ✅ Before-and-after slider wiping across one picture
198. ✅ Cut-away track: pictures or clips shown over the narration
199. ✅ Device frames around a screen: laptop, monitor, phone, browser window
200. ✅ 3D tilt of the screen (the floating-screen look) with a depth shadow
201. ✅ Depth on cards: layers that move at different speeds
202. ✅ Frosted-glass panels behind text
203. ✅ Code change scenes: added and removed lines animate in green and red between two versions — built as 273, with
     orange and blue instead of red and green
204. ✅ Terminal scenes: commands typed, output appearing line by line — built as 269
205. ✅ Animated charts built from data: bars grow, lines draw — built as the chart scenes (405, 591–597)
206. ✅ Counters that count up to a number
207. ✅ Animated step badges (1, 2, 3) placed on the screen
208. ✅ Motion tracking: a label or blur follows a moving element on the screen

### Text and titles

209. ✅ Text animation presets: letter by letter, blur in, bounce, slide, scale, mask reveal — 17 ways to come in,
     whole or by line, word or letter
210. ✅ Arrows and underlines that draw themselves — arrow overlays grow from tail to tip, an underline is drawn as by
     hand (a `shape`), and the line under a phrase grows while it is said (`phrases`)
211. ✅ Your own font files in a template
212. ✅ Keyword emphasis: words marked in a title are drawn as the accent or highlighted (275); a text element's
     phrases are lit, underlined, boxed or lifted as they are said
213. ✅ Countdown and timer overlays — countdowns (268) and a clock that counts down or up
214. ✅ Animated logo reveal for intros
215. ✅ Progress bar in segments, one per chapter
216. ✅ A small animated like-and-subscribe reminder, timed, off by default
217. ✅ Emoji and sticker overlays from a local library
218. ✅ Lower-third styles (name, role, link) with entrance and exit animations

### Captions and languages

219. ✅ Caption style presets: outline, shadow, box, highlight colour, all capitals ("canvas.captionLook": box, outline, shadow, highlight, bold; text, highlight and box colours, capitals, size). Long bold captions are made a little smaller to fit two lines rather than cut off
220. ✅ Caption position per scene, kept clear of what the scene shows ("captionPlace" on the canvas or a scene: bottom, top, or auto, which picks the side covering less of the boxes, arrows, call-outs, clicks and hand moves, following the camera). Captions at the top in every scene move the screen down to make room
221. ✅ Emoji in captions where the script has them, in colour (drawn layer by layer from the emoji font on this computer; emoji made of several, such as flags, families and skin tones, show in the text colour). Emoji are never read aloud
222. ✅ Narration in other languages with voices on this computer (extra sound tracks): "languages" and each scene's "translations" (the words are written into the composition; nothing is translated for you). Each language is a sound track inside the MP4 with its own caption track, and an .m4a, .srt and .vtt beside it; scenes wait for the longest. The natural voices speak Spanish, French, Italian, Brazilian Portuguese and Hindi; installed voices of the computer cover the languages installed. The natural model's Japanese and Chinese voices are not offered: they need word lists it does not come with. The other-language voices were checked by length and timing, not by ear
223. ✅ Sound cues in captions ([music], [click]) for viewers who cannot hear ("canvas.soundCues": music starting, changing and stopping, typing, effects, a countdown's ticking and chime, and clicks heard while nobody speaks)
224. ✅ Audio description: a second narration that says what is on the screen (each scene's "description", said after its narration in "voice.describer"; the scene waits for it; a separate sound track inside the MP4 and name.described.m4a; also in the transcript)
225. ✅ Speaker names in captions when two voices speak ("speakers" and each scene's "speaker": a name tag in the speaker's colour in the picture, names in the .srt, voice tags in the .vtt and TTML; each speaker's own voice and pace)
226. ✅ Reading-speed check: captions that go by too fast are flagged (over 17 characters a second, or under 0.8 s on screen: in the export's notes and in publish.txt)
227. ✅ More caption formats: styled WebVTT, plain transcript, TTML (name.vtt with the captions' look, name.ttml, name.transcript.txt with chapter times)

### Sound

228. ✅ Voice EQ: a gentle low cut and a presence lift for clearer speech ("voice.eq", off by default)
229. ✅ Compressor and limiter for the voice, with a true-peak ceiling ("voice.compressor": 3 : 1 compressor, limiter at −1 dBTP)
230. ✅ De-esser for sharp "s" sounds ("voice.deEsser")
231. ✅ Fewer breaths and mouth clicks in your own recordings ("voice.quietBreaths")
232. ✅ Noise gate with room tone filling the gaps ("voice.gate")
233. ✅ More sound effects made on this computer: risers, hits, dings, swishes, chimes
234. ✅ Sound effects placed by hand at any time, each with its own volume (scene "sounds": effect or file, at, volume, pan)
235. ✅ Music that ends on time: the music is shortened at a phrase so it ends with the video ("music.endOnTime", on by default; in whole bars when the music has a beat)
236. ✅ Music by mood made on this computer (calm, upbeat, focused), free to use
237. ✅ Crossfades of the sound between scenes (scene "music": another mood or "none", faded across over "music.crossfade")
238. ✅ Effects panned left and right with the pointer's position ("voice.panEffects"; the sound track becomes stereo)
239. ✅ Loudness meter (loudness and true peak) for each section (name.loudness.txt beside every video, per chapter)
240. ✅ Separate sound files: voice, music and effects each as its own WAV ("voice.stems")
241. ✅ Voice marks in the script: stress a word, slower, faster, softer, pause lengths

### Colour and finish

242. ✅ Colour adjustments: exposure, contrast, saturation, temperature ("look": worked out in linear light, highlights roll off instead of clipping)
243. ✅ Colour look files (.cube, 3D or 1D) for the whole video or a stretch of it ("look.cube" on the video or on a scene, with "cubeStrength"; a transition blends one look into the next)
244. ✅ Look presets: clean, warm, cool, cinematic ("look.preset", adjusted further by the values beside it)
245. ✅ Subtle finishing: film grain, vignette, light leaks (off by default; the same frame always gets the same grain)
246. ✅ Sharpen and denoise ("fix"): for screenshots, scene pictures and the presenter's picture, worked out once as each loads (compositions hold pictures, not video clips)
247. ✅ Colour keying for a presenter shot against a green or blue background ("presenter.fix.key"; the screen colour is taken out of the edges too)
248. ✅ Automatic exposure and white balance for a webcam or phone picture ("fix.auto"; a well exposed picture is left almost as it is)
249. ✅ Safe-area guides for titles and for the buttons video sites draw over vertical videos ("canvas.safeAreas": a check render with the guides drawn in, and name.safe-areas.txt listing any text that crosses them)

### Formats and delivery

250. ✅ Short vertical videos cut from a long one: a chapter, a run of scenes or a stretch of time (measured with the
     narration as heard) becomes a 1080 × 1920 short with word-by-word captions, each screen cut to the upright frame
     around its click, and a closing card pointing to the full lesson; a note when it runs past 3 minutes
251. ✅ Square (1:1) and portrait (4:5) versions from the same composition (`--shape` or a preset), the original left
     as it was
252. ✅ Layout changes per shape: larger text and captions on square, portrait and vertical; on vertical, titles,
     captions, the watermark and the presenter kept clear of the bands and buttons video sites draw over it; screens
     cut to the frame's shape around the click, a zoom or what is pointed at (`canvas.reframe`)
253. ✅ Export presets per destination: long video, vertical short, square post, portrait post, 4K master, and one small
     enough for an e-mail
254. 🟡 HEVC export (a smaller file for the same picture; H.264 with a note on a computer without an HEVC encoder).
     AV1 and 10-bit colour are not offered: the system encoders on the computer it was built and tested on cannot write them
255. ✅ A quality target (1 to 100) instead of a set bit rate, so calm scenes take little room, or the most the file may
     take (`encoding.megabytes`, *Largest file* in Settings): the video is made once to see what it takes, some of it is
     tried at lower qualities, and every part is coded once more with the quality that fits. The system encoder's own
     two-pass setting is not used: it does nothing here and gives the same file
256. ✅ Details written into the MP4: title, description, key words, chapters and the cover picture, read back by the
     system's own file properties; large files are changed in place without copying the picture
257. ✅ Thumbnail maker: big words with an outline and shadow, the scene's screen cropped round its click (or a
     picture and crop given), words on either side, and a note when the words are too small to read at list size.
     Thumbnails are set in the composition (`thumbnails`) rather than dragged about in a window
258. ✅ Up to three thumbnails to compare, shown side by side at full and list sizes (`name.thumbnails.png`)
259. ✅ Description helper: the opening, links, chapters, credits and hashtags (`name.description.txt`), with checks for
     title length, key words in the first lines, chapter rules, hashtags, tag length and links (`name.publish.txt`)
260. ✅ Card and end-screen times written out in `name.publish.txt`, ready to copy into the video site, with checks
     (5 cards at most, none in the end screen, an end screen of 5 to 20 s at the very end)
261. ✅ Credits for the music, pictures, sounds and presenter picture used, ready for the description, with a reminder
     beside any file whose credit is not given; music, effects and fonts made or found on this computer need none

### Speed and reliability for long projects

262. ✅ Only changed scenes drawn again: the video is made in pieces of up to 12 seconds, each known by exactly what its
     frames show (the drawing, every picture by its pixels, the look). A piece made before is used again without being
     drawn or coded, so a small change draws only its own pieces (and the next one, when that opens with a transition
     from it). Kept pieces are tidied after 30 days or past 8 GB
263. ✅ Resumable renders: each finished piece is kept as soon as it is made, under a temporary name until it is whole.
     Started again with the same composition, files and voice, a render stopped by a crash, a restart or Cancel carries
     on from where it stopped. A kept piece that is damaged is drawn again; one coded differently (after a system
     update to the encoder) makes the render start again whole
264. ⬜ Frames drawn on the graphics card — not built: frames are drawn by a drawing layer that only uses the processor,
     and moving them to the graphics card means replacing that layer. Coding the video already uses the graphics card
     where there is one
265. ✅ Watch the finished part of a video while the rest is still rendering: `<name>.so-far.mp4` beside the video holds
     every finished piece with its sound, says how long it is so far, and is removed when the video is done
266. ✅ A sound-and-picture sync check after every render: the finished file is read back before it is saved: the frame
     count, the picture's length (within half a frame), a whole picture first, the sound's length and where it starts.
     A file that fails is not saved, and the error says what is wrong
267. ✅ Autosave and crash recovery for compositions in the editor: what is typed is kept every few seconds, apart
     from the file, and offered again on the start page

### Teaching code

Asked for by a series of programming lessons. Each is checked frame by frame at full size.

268. ✅ A countdown on any scene: a ring over code or a picture (top right, bottom right or the middle) with its own
     words, while viewers think; the scene waits for it. Quiet ticks; the last three seconds turn amber with a thicker
     ring and a stronger pulse, so the change is seen without colour. A question card's ring now shows on every card
     layout but the picture one (which has it beside the words), with its own words too. A countdown given its own
     start does not hold the voice back: the scene just grows to fit it
269. ✅ Terminal scenes: each command typed after the prompt with key sounds, its output printed three lines at a time
     (in at most 2 seconds) and scrolled like a real console; step N comes with sentence N, or at a time or a word.
     Output from a saved file loses its colour codes. Lines in focus get a tint, an outline and a bar and are brought
     closer; a focus ends at the next focus or the next command, and the console scrolls back to lines that have gone
     up out of the window. Large enough to read on a phone (lines wrap rather than shrink); dark or light. A line a
     program rewrote (a progress bar) shows as it ended; links and other console codes are taken out. Steps keep
     pace with the voice through freezes and speed-ups
270. ✅ One video from parts of others (schema `clicktrail.compile.v1`, `compile_video`, `video compile`): chapters
     by name or runs of scenes from each video, a title card for each part, chapters named "<id> <chapter>", and one
     set of chapters, captions and description. Spoken narration comes from the cache. Not yet: the drawn pieces of
     each video are not reused (every frame is drawn again), and narration recorded a sentence at a time is not
     carried into a compilation (whole-scene recordings are). A voice that ran past a part's last scene (or began
     before its first) is cut at the part's edge
271. ✅ Memory diagrams: stack frames with their variables and the heap's objects with their fields, arrows from
     references, null as a crossed box, the line of code just run marked beside it. A step may leave out the stack or
     the heap to keep the last one (not a list of single changes). What changed flashes with an outline, new objects
     pop in and objects let go fade out with a dashed edge. A method calling itself keeps each frame's values apart.
     A heap too big to read (over 24 lines) is refused before rendering; one built some other way still draws
272. ✅ Key terms: the first time a term (or how it is said) is spoken, a label with its meaning shows at the top left
     for 2.5 s; `name.glossary.txt` beside the video lists them in the order they are said
273. ✅ A change to code: before and after, compared line by line. Lines taken out are tinted orange, struck through
     from left to right and marked ✗, then close up; new lines open one at a time, type in and stay tinted blue with a
     ✓. Timed by a sentence, a word or seconds. Before and after only (not a list of edits)
274. ✅ Highlights that do not rest on colour alone: every highlight overlay has a darker edge as well as its tint

Found in a trial lesson and fixed:

- A countdown in a corner of a code scene sat on the window's buttons and its words on the first line of code; a
  key-term label covered the window's title. Code, console, memory and diagram scenes now keep room for both for the
  whole scene (the window does not jump), taken from the side that leaves the text largest, and the content is then
  moved back toward the middle as far as the label allows. A corner countdown keeps its words to its own column.
- A memory diagram's arrow ran from the dot up across the values above it. Arrows now leave by the frame's side,
  level with their row, and bend only in the gap between the stack and the heap; one object to another in the same
  column goes out and back round the side.
- A small memory diagram filled only a band across the middle (text 24 high). It is now measured at one size and
  grown to fill the room (up to 1.8 times), with the code beside it or above it, whichever lets it be larger.

### Motion style

275. ✅ Marked titles: `*word*` in a card's title (or the video's title, which the opening card shows) is drawn in a
     slanted serif in the accent colour; `==words==` get a highlighter stroke that wipes in after the words arrive,
     one band for each line. Words that arrive one by one sit on one baseline. Chapters, captions, the description and
     the files get the title without the marks; `\*` is a plain star
276. ✅ A stage backdrop: a faint grid of lines under a soft pool of light, the edges a little darker. `drift` moves the
     grid (or the dots) slowly; it is off by default, as still moments are then drawn again rather than copied
277. ✅ A focus pull between scenes (`"transition": "focus"`): the old scene goes soft, the new one takes over at the
     softest moment and comes into focus. The blur is two box blurs each way, which look like a smooth blur; its time
     does not grow with its size
278. ✅ Named easings for every movement: snap, out, in, line and back (a small overshoot)
279. ✅ Chips that pop in one by one with a small overshoot, timed to the words that name them
280. ✅ Hit-stops: a short hold on a strong moment, at most a few in a video and far apart
281. ✅ Number tiles and corner badges for steps and counts
282. ✅ Dots that flow along a diagram's arrows while it is explained — built as 397: a dot for each message, in order or
     when its words are said
283. ✅ A soft light around highlighted lines of code — for one scene, the whole video, or with the lively style; off
     unless asked
284. ✅ Cutting on the beat, made exact: the beat found from the low drum alone, a grid fitted to it, the fit checked
     against numbers before it is used, and the finished sound checked again after the render
285. ✅ Named motion templates: a shot made from a name (a title reveal, a feature list, a before and after), each
     timed to the narration
286. ✅ A contact sheet: one picture with a frame from every scene, to check the look of a whole video at a glance —
     `video contact`

## Batch 14 — Teaching that looks made by a studio ✅

One hundred more, chosen for programming lessons on video sites: what a viewer needs to follow the code, what makes
a video look finished, and what saves the author time. Items already listed above are not repeated. Each lands in a
tested batch, checked frame by frame at full size; every look in them is off unless the composition asks for it.

### Code and data on the screen

287. ✅ A debugger look for code: a breakpoint dot in the margin and an arrow that steps line by line with the
     narration (`editor` with `debug`)
288. ✅ Inline values: when a line has run, its value shows faintly at the end of the line, as a debugger shows it —
     values that simple lines give are worked out and compared with what is written
289. ✅ A watch panel beside the code: the variables and their values at each step, what changed flashing
290. ✅ Long files scroll smoothly to the line in focus, with a small map of where the window is in the file
     (`editor`)
291. ✅ Folding: parts of a file not being taught fold to one "…" line, and open when the lesson reaches them
292. ✅ Errors in code: a red wavy line under a word and the message in a small tip beside it; the fix types over it
293. ✅ Suggestions while typing: a small list opens, moves to the chosen item and puts it in
294. ✅ Typing with a human touch: a planned slip, a short pause and a backspace (off by default)
295. ✅ An output panel under the code that fills as the lines that print are run — output that simple lines give is
     compared with what is written
296. ✅ A name in the code is underlined when the narration says it (everyday words only between backticks)
297. ✅ Arrays and lists drawn as numbered boxes; swaps, inserts and removals move (for sorting and searching) — built as
     408, 409 and 415
298. ✅ Trees and linked lists drawn from data, placed automatically; visiting a node lights it — built as 404 and 409; a
     tree is a search tree made from its items, and a tree of any other shape is drawn as a graph
299. ✅ Flowcharts from a short outline (start, steps, choices, loops), laid out automatically and drawn step by step —
     built as 391; the outline is written as lines such as `Paid? -> Ship: yes`
300. ✅ Sequence diagrams from text: lifelines and messages drawn one at a time with the narration — built as 389
301. ✅ Table scenes: rows that arrive one at a time, a sort that moves whole rows to their places, marked columns, rows
     and cells (`table` with `arrive` and `steps`); a table's cells are also filled one at a time (414)
302. ✅ Growth charts for running time (n, n log n, n²) drawn as the narration compares them — built as 406: curves such
     as `n log2(n)` drawn one for each sentence

### Teaching and practice

303. ✅ A multiple-choice question: the choices appear, a countdown runs, the right one is marked ✓ and the rest dim
     with ✗ (a card's `choices`, `answer` and `answerNote`; two to a row when short, the ring leaves as the answer
     shows)
304. ✅ Spot the bug: code with a mistake, a countdown, then the line is marked and fixed (`bug: true` with `before`;
     "Spot the bug" turns to "✓ Fixed", the change waits for the thinking time)
305. ✅ Fill the gap: a blank in a line of code, a pause to think, then the answer types in (`gap { line, text }`)
306. ✅ A recap at the end of each chapter, not only the video, with the chapter's key terms (`recap { chapters: true }`)
307. ✅ Practice files beside the video: starter and solution files for each exercise, in a folder ready to share
     (`practice: true`, `video practice`)
308. ✅ A printable cheat sheet (PDF) from the video's code, key terms and recap (`cheatSheet: true`, `video sheet`;
     code stays text in a fixed-width font)
309. ✅ Pause and try: a clear sign with the task, held for a set time, with a chapter of its own (a card's `try`)
310. ✅ Level and length on the opening card (beginner, 12 minutes, what you need to know first) (`level`, `needs`)
311. ✅ Goals card: "By the end you can…", made from the chapters and ticked off at the end (`goals`, a card's `ticks`)
312. ✅ Mistakes to avoid: wrong and right side by side, marked ✗ and ✓ (a code scene's `wrong`; one above the other
     when that gives larger text)
313. ✅ A glossary for a playlist: every key term of every video, with the video and time it was explained
     (glossary.md beside a rendered playlist, `video glossary`)
314. ✅ Viewer questions: a question card answered with code, as its own segment (a card's `asked`)

### Motion and style

315. ✅ Kinetic text: a key sentence of the narration shown large, word by word, in time with the voice
316. ✅ Speech bubbles with a tail that point at a place on the screen and pop in with a small overshoot
317. ✅ Built-in line icons (tick, cross, warning, idea, question, clock, lock, gear and more) for cards and labels,
     drawn as shapes so they stay sharp at any size
318. ✅ A light sweep across a title as it lands
319. ✅ Two-colour gradient titles
320. ✅ A logo sting at the start, made from the brand logo (scale, reveal, glow) in under 2 s
321. ✅ Chapter cards with a large number and the place in the video (3 of 7)
322. ✅ A corner ring that fills as the video plays, with the chapter's name
323. ✅ Highlight boxes that move and reshape from one place to the next instead of fading out and in
324. ✅ Camera moves between points of interest along a gentle curve, easing at both ends — `canvas.curvedMoves`
325. ✅ Depth in a push-in: the backdrop, cards and text move at slightly different speeds
326. ✅ One light for the whole video: every window, card and label casts its shadow the same way
327. ✅ Shape wipes: a circle or a bar in the accent colour carries one scene into the next — `wipe` and `circle`
328. ✅ A short burst of sparkles or a tick when a program runs right (rare, and off by default)
329. ✅ Style presets for a whole video (calm, lively, plain): easings, transitions, backdrop and sound cues together
330. ✅ The accent colour taken from the brand logo, checked for contrast — `video accent`

### Sound

331. ✅ Code read the way people say it ("x equals x plus one", "i less than ten"), with rules for each language
332. ✅ Words the voice may say wrong (names in code, short forms) listed before rendering, each with a way to set it
333. ✅ Sound for each kind of movement: a soft whoosh for a camera move, a pop for a chip, a tick for a step —
     `voice.movementSounds`
334. ✅ Music that changes with the chapter (calm for ideas, lighter for practice), crossfaded at the change —
     `music.chapters` and `music.byChapter`
335. ✅ The voice slows a little on lines of code and returns to its pace for plain talk (within set limits)
336. ✅ Room tone under the narration, so silences never drop to dead quiet — `voice.roomTone`, and `voice.gate` for
     your own recordings
337. ✅ Loudness by chapter, with a warning when one chapter is much louder than the rest — built as 239, with a note
     when a chapter is 3 LU or more louder or quieter than the rest
338. ✅ Key sounds that follow the typing: space and enter sound different, fast typing sounds lighter
339. ✅ Music that ends on its own last beat with the video, not faded at a random point — built as 235
340. ✅ The voice kept in the middle and the music and sounds to the sides, checked after mixing — `music.wide` and
     `voice.panEffects`

### Checks before rendering

341. ✅ Text too small for a phone: frames are drawn at a few moments of every scene (and at every key term, countdown
     and overlay) and their text is measured: under 16 pixels (at 1080 high) is named, and a scene where most text is
     under 26 is listed (`check_video`, `video check`)
342. ✅ Private text: e-mail addresses, keys, tokens, card numbers, addresses and home folders in titles, code,
     consoles, narration and labels, each masked in the report with a fix; example domains, test cards, private network
     addresses and placeholders are left alone. A render also says it in its note
343. ✅ Overlap check: text that something drawn later (a label, a countdown, a caption) covers by a quarter or more
     is listed with what covers it
344. ✅ Contrast check: each line of text against the band round it on the drawn frame; under 4.5 : 1 (3 : 1 for large
     text) is listed. Found by it and fixed: line numbers and the ink on accent colours now always reach it, and a card
     subtitle in the accent colour is darkened or lightened on a background where it would be faint
345. ✅ Spelling check of the words on the screen and the narration, with the system's own spelling checker for the
     video's language; code, console text, the names they use, key terms and names in capitals are left out
346. ✅ One spelling for each term across the video (a term written two ways is listed)
347. ✅ Hook check: the first words come within 3 s and the first change on the screen within 5 s
348. ✅ Code that cannot be right: brackets, quotes and comments that do not pair up, in every common language; with
     `build: true` (`--build`) the C# code of code scenes is built with the computer's C# build tools, with the line
349. ✅ Lines too long for the code window at a readable size, with the place to break them and the size it would give
350. ✅ Colour-blind check: the marks of a scene compared as people with the common kinds of colour blindness see them
351. ✅ A busy score: moments with more than three things moving at once are listed with what moves
352. ✅ All checks on one page (`page`, `--out checks.html`), with a still and a time for each finding

### Publishing and reuse

353. ✅ A blog post from the video: headings from the chapters, code blocks, stills at the key moments, the glossary
354. ✅ Slides (PDF) of the cards, code and diagrams, one a scene, for a class
355. ✅ A sound-only version with chapter marks, for listening (`--out name.m4a`)
356. ✅ A course page (HTML) for a playlist: each video's description, chapters, practice files and glossary
357. ✅ A comment ready to pin: chapters, practice files and a question for viewers
358. ✅ Short clips picked from the video (a reveal, a fix, a question), cut to vertical with captions (`video
     shorts`)
359. ✅ Title and description choices within the video sites' lengths, with the words people search for first
360. ✅ Title, description and chapters in other languages, by hand or with the text helper
361. ✅ End screens planned with the next video of the playlist, checked to sit clear of the content
362. ✅ What changed since the last render, scene by scene, for a re-upload note — `video compare … --version last`
363. ✅ A "what you need" list (tools, versions, files) for the description, from the composition
364. ✅ An upload checklist: thumbnail size, title length, chapters from 0:00, captions present, settings to set
     (`name.publish.txt`)

### Speed and reliability

365. ✅ A render queue in the app: several videos in order, paused and resumed, and kept after a restart
366. ✅ Rendering at low priority so the computer stays usable, with a time it will finish — `--low-priority`; videos
     that an AI assistant starts always let other programs go first
367. ✅ The disk space a render needs, worked out first; a render stops cleanly before the disk is full
368. ✅ Drawing time for each scene in the render notes, so slow scenes are found
369. ✅ A hardware video encoder when the computer has one, compared with the software encoder for quality first — the
     pictures are as good and the files 22 % smaller over a lesson, so it is the usual one (the measurements are in
     VERIFICATION.md). `encoding.encoder: "software"` leaves it out, and one that does not start is left out by itself.
     The system's own encoder now shows each frame at its own time, and still scenes are quick with it too
370. ✅ Pieces shared between the videos of a playlist (the same opening and closing drawn once): each scene has pieces of
     its own and begins with a frame of its own, and the progress bar measures from the end of the opening (cards with the
     role "intro") to the start of the closing (cards with the role "outro", an end screen)
371. ✅ A broken picture or sound names its scene and file; the rest renders with a clear placeholder
372. ✅ Memory use kept flat on long videos, measured on a three-hour render: 1.7 GB at most, against 1.35 GB for ten
     minutes. The sound of a video over ten minutes is mixed in temporary files, and a render can be stopped at any
     moment of it
373. ✅ A check after rendering: the video is opened again and its length, sound and a frame a chapter compared with
     the plan
374. ✅ A small review copy made beside the full video, for a quick look on a phone

### Writing videos in the app

375. ✅ Live preview: the composition file is watched, and the preview updates when another program saves it
376. ✅ A storyboard: one still a scene in a grid; drag to reorder, open a scene with a double-click
377. ✅ A scene gallery (code walk, quiz, recap, opening, closing, pause and try), added with one click
378. ✅ Script import: a plain text or Markdown script whose headings become chapters and its paragraphs scenes, in
     the app (**From a script...**, or drop the file) and with the assistant tool `rough_cut` (178)
379. ✅ Check results in the app, with a click to go to the scene and time
380. ✅ Word timing: the narration's words on its sound wave; drag a word to move what happens with it
381. ✅ Find and replace across every scene's text and code — `video replace`
382. ✅ Notes for the author on each scene, never shown in the video
383. ✅ Copy, move, split and join scenes — `video scenes`
384. ✅ Undo and redo for composition edits, with a history
385. ✅ Your own templates: save a video's look, voice and layout under a name, in the app (**Save as a template...**)
     or with `video template-save`
386. ✅ A keyboard shortcut for every writing action, listed in the command palette

## Batch 15 — Diagrams, data structures and maths ✅

For lessons on software design, algorithms and maths: UML and architecture diagrams, graphs, data structures,
symbols, notation and formulae, each drawn sharp at any size and built up step by step in time with the words, as a
tutor draws on a board. Class diagrams (with UML arrows), stack-and-heap memory scenes and code are already in; these
build on them. Each lands in a tested batch, checked frame by frame at full size.

### UML and software diagrams

387. ✅ Diagrams laid out for you: boxes placed in layers and arrows routed around boxes, with no x and y needed
     (an x and y given still win)
388. ✅ Diagrams drawn as a tutor draws them: each box's outline traced by the pen, its words written, then each arrow
     drawn from end to end, in time with the words
389. ✅ Sequence diagrams: participants with lifelines, messages in order, replies dashed, activation bars, notes, and
     loop, alt and optional frames
390. ✅ State machines: states, the start dot and end ring, transitions with their events, and the current state lit as
     the words walk through it
391. ✅ Activity diagrams and flowcharts: start and end, actions, decisions with yes and no, forks and joins, swim lanes
392. ✅ Use case diagrams: actors, the system box, use cases, include and extend
393. ✅ Entity–relationship diagrams: tables with their keys and columns, relationships marked one, many and optional
     at each end
394. ✅ Component and package diagrams: packages as tabbed folders, components with ports, provided and required
     interfaces
395. ✅ Architecture diagrams: built-in line icons for user, browser, phone, server, service, function, database,
     queue, cache, storage, cloud, load balancer and gateway
396. ✅ Boundaries and zones: dashed groups around boxes (a network, a region, a team), with a title tab, nested
397. ✅ Data on the move: dots travel along the arrows in order, a request and its reply, to show how a call flows
398. ✅ Zoom into a box: a box opens into its own diagram (the system, then its parts, then one part's insides)
399. ✅ A diagram that changes: boxes and arrows added, moved or taken away between two versions, animated
400. ✅ Diagrams from short text: lines such as `Order -> Payment: pays` become boxes and arrows

### Graphs and algorithms

401. ✅ Graph scenes: nodes and edges, directed or not, with weights; laid out evenly for you, or placed
402. ✅ Algorithm walk-throughs: the visit order lit step by step (breadth-first, depth-first, shortest path, spanning
     tree), with the queue or stack shown beside the graph
403. ✅ Distances on the nodes that update as they change, and the path found drawn thick at the end
404. ✅ Trees drawn top-down and evenly; an insert or delete shown as the path walked from the root, then the change
405. ✅ Teaching charts: bar, line and scatter charts that build in, with a value called out as it is said
406. ✅ Function plots: axes with ticks, a curve drawn left to right, points marked, a tangent or an area shaded; growth
     curves (n, n log n, n²) compared
407. ✅ Number lines and coordinate grids for small maths examples

### Data structures

408. ✅ Arrays: cells with their indexes, pointers (i, j, low, high) as arrows that slide, swaps that arc across, the
     sorted part shaded
409. ✅ Linked lists: nodes with next arrows; insert, delete and reverse shown one arrow at a time
410. ✅ Stacks and queues: push, pop, enqueue and dequeue with the item moving in or out; a call stack of frames
411. ✅ Hash tables: each key's hash shown, the key placed in its bucket, collisions chained or probed
412. ✅ Heaps: the array and the tree shown together and kept in step as items move up and down
413. ✅ Search trees and balanced trees, with rotations animated
414. ✅ Tables that fill cell by cell (dynamic programming), with the cells each value comes from marked
415. ✅ Sorting step by step: two items compared (both lit), swapped, then placed, with a count of comparisons
416. ✅ Recursion: the call tree grows as calls are made, and return values flow back up
417. ✅ Sets and maps: set diagrams with regions lit; key and value pairs

### Maths, symbols and notation

418. ✅ Formulae typeset from the usual backslash notation (fractions, powers, indexes, roots, sums, integrals, limits,
     matrices, brackets that grow with their contents), drawn as sharp shapes at any size (`"kind": "math"`, `math`)
419. ✅ Greek letters, operators, arrows, set and logic symbols, with a picker in the app (Ctrl+E in the editor)
420. ✅ Formulae built up part by part in time with the words, and parts lit or circled as they are said (each line
     with its sentence; `\class{name}{…}` parts with `parts` show, mark, markEnd, circle)
421. ✅ Worked steps: each line of working under the last, equals signs lined up, the part that changes marked
422. ✅ Terms that move: a term travels from one line to the next (across the equals sign, cancelled, collected), so
     the viewer sees where it went (a named part moves; `\cancel` crosses one out)
423. ✅ Colour-coded terms that keep their colour (and a mark, for viewers who see colour differently) through every step
     (each named part has its colour and its own underline: solid, dashed, dotted or double)
424. ✅ Formulae inside cards, captions, code comments and diagram labels, not only on their own
425. ✅ Big-O notation with its growth curves (406), and a table of operations and their costs, set as formulae, with how
     many steps each takes for a given n (`table` with `costs`)
426. ✅ Truth tables and logic gates built up row by row
427. ✅ Geometry: points, lines, angles, circles and polygons with their measures, constructions drawn by the pen
428. ✅ Automata: states and transitions, with an input read one symbol at a time and the current state lit (or all of
     them, for a machine with choices)
429. ✅ Proofs: numbered statements with their reasons, each shown as it is said (`numbered`, each line's `note`)
430. ✅ Numbers and units written the viewer's way: digit grouping, the decimal mark, units spaced

### Writing and checking them

431. ✅ A gallery of ready-made scenes to start from: class diagram, sequence, linked-list insert, sort walk-through,
     a worked formula
432. ✅ Checks before rendering: a formula that cannot be read, an arrow to a box that is not there, boxes, labels and
     lines that overlap, labels too small for a phone
433. ✅ A diagram or formula saved as a sharp picture (SVG and PNG) for the description, slides or notes
434. ✅ Formulae and symbols said in plain words for the voice ("x squared over two"), which the author can change

## Batch 16 — Teaching any technical subject ✅

One hundred more, for what tutorial channels teach around the code itself: software design, version control, cloud
and delivery pipelines, databases, networks and systems, and whole courses. Items already listed above are not
repeated. Each lands in a tested batch, checked frame by frame at full size; every look in them is off unless the
composition asks for it.

### Software design and patterns

435. ✅ Design pattern scenes: the pattern's class diagram beside its code, each class lit as its code is shown — the
     diagram in short lines, or read from the code
436. ✅ Refactoring before and after: the problem in the code marked, then the change made line by line, with the
     class diagram changing with it
437. ✅ Principle cards: a design rule as a heading over a small broken example and its fixed version side by side
     (`rule` on a code scene with `wrong`), on the cheat sheet too
438. ✅ Which class uses which, worked out from the code (C#, Java, TypeScript and languages like them) and drawn as
     arrows over it
439. ✅ Call flow: an arrow jumps from a call to the method it runs and back again, across files, with the call stack
     beside it
440. ✅ Several files at once: tabs that switch, the file being talked about in front
441. ✅ Object life: objects appear when made and fade when nothing uses them, beside the code that makes them — which
     ones nothing uses is worked out, rings of objects and static fields too (`fadeUnused` on a memory scene)
442. ✅ One call, two classes: the same call with another class behind it gives another result, side by side — the
     results worked out when the method is one sum
443. ✅ Layers of an application (screens, logic, data), with a request going down, each layer lit as it stops there,
     and the answer coming up; a layer in the middle can answer (`request` in a layers scene)
444. ✅ How tightly classes depend on each other, drawn as thicker or thinner lines, before and after a change —
     counted from the code
445. ✅ Code review scenes: comments beside lines, answered one at a time
446. ✅ Test first: the failing test (red), the least code that passes (green), then the tidy-up, as three marked
     steps
447. ✅ Test results as a list that fills with ticks and crosses as the tests run
448. ✅ Which lines the tests ran, shown as a bar beside each line; lines never run are marked
449. ✅ An error travelling up the call stack, frame by frame, until something catches it — which handler catches it
     is worked out from the code
450. ✅ Pattern quiz: a problem told in words, three patterns to choose from, the answer with its reason — with the quiz
     card (303)

### Version control

451. ✅ Commit history as a graph: commits as dots, branches as coloured lanes, built up as each command is typed — a
     history scene; the commands are really worked out, so the graph is what they would leave
452. ✅ Branch and merge: a new lane splits off, commits land on it, and it joins back — also a merge that only moves
     the branch on, one with --no-ff, and one with --squash
453. ✅ Rebase: commits lift off and land again, one by one, on the new base — as new commits, the old ones left
     behind, faint
454. ✅ The three places a change can be (working files, staged, committed) as boxes, a card for each file moving as
     commands run — with a fourth for what is stashed
455. ✅ Merge conflicts: both sides with their markers, tinted and named, then the result chosen (yours, theirs, both,
     or lines of your own) in their place
456. ✅ Local and remote copies side by side (one over the other in a tall frame), push, fetch and pull moving commits
     across — and a push that is behind is rejected
457. ✅ Branches, tags and "you are here" as labels on the graph: they move with each command, and a tag stays at its
     commit
458. ✅ A file's history: the file at each commit, with the commit's id, message and date, the lines that changed
     marked with + and − — written in the scene, or read from a real repository
459. ✅ Undoing: what each undo command changes (revert, the three kinds of reset, restore, amend, stash), shown on
     the graph and the three places — and how a lost commit is found again
460. ✅ Pull request scenes: the change, the comments with their answers, the checks, then the merge — or why it
     cannot be merged when a check fails
461. ✅ Commit messages typed from a template, with a check of the first line's length (50 and 72, or your own), the
     empty line after it and the other lines
462. ✅ Ignored files greyed out in a folder tree, each with the rule that ignores it — the rules are really worked
     out, one by one
463. ✅ Who last changed each line, beside the code, with the date
464. ✅ The graph read from a real repository folder, so it matches the commands shown — up to 40 commits, read and
     never changed

### Cloud, delivery pipelines and operations

465. ✅ Pipeline scenes: stages and jobs as boxes that light up as they run, with their times and results; what waits,
     what is skipped after a failure and the total time are worked out (`pipeline`)
466. ✅ The pipeline file beside the pipeline, each block lit as its stage runs; the stages and jobs can be read from
     the file alone, and what cannot be read is told
467. ✅ Releases going through environments (test, staging, live) as lanes, approvals as gates that open (`pipeline`
     with `environments`)
468. ✅ Infrastructure written as code: the file on one side, each resource appearing on the other as its block is
     read, with arrows to what it needs — read from the file, or written in the scene
469. ✅ Containers: an image built layer by layer, then started as running boxes with their ports; only the layers
     after a change are built again (`services` with `image`)
470. ✅ Scaling: copies of a service added and taken away as the load on a small chart rises and falls, their number
     worked out from the load (`services` with `scale`)
471. ✅ Logs that scroll with the lines that matter lit (269), and a filter typed to find them: only the lines with its
     words stay (`filter` on a step of a terminal scene)
472. ✅ Dashboards built from given numbers: tiles and line, bar and ring charts laid out by themselves, the value
     that matters called out (`dashboard`)
473. ✅ Alerts: a limit line on a chart, crossed, then the alert arriving; when it is crossed is worked out from the
     numbers
474. ✅ The running cost beside an architecture diagram, for cloud lessons, added up from what is running (`services`
     with `cost`)
475. ✅ Secrets shown only by name, their values always as dots, in code, consoles, tables, settings and labels
     (`secrets`); what stands in a portal's screenshot is blurred as before
476. ✅ One request followed through every service it touches, with the time spent at each as bars that grow
     (`services` with `request`)
477. ✅ Recorded portal screens tidied: account names, ids and keys hidden automatically — found by the words around
     them and by their place on the screen, in screenshots, texts and recorded screens; hidden after a review, or at once
     (*Hide what is found without asking me*, `export --hide`)
478. ✅ Long outputs of cloud commands folded to the lines that matter, with "… 40 lines" between
479. ✅ Health of each service as a dot that turns green or red as the story goes, with a word beside it
480. ✅ Rolling back: a release goes out, the problem shows, and the earlier release comes back (`pipeline` with
     `environments`)

### Databases and data

481. ✅ Tables as grids with their keys; rows added, changed and taken away in colour
482. ✅ A query typed, its result filling in, and the rows it matched lit in the table they came from
483. ✅ Joins: both tables side by side, lines between matching rows; each kind of join compared
484. ✅ Grouping: rows slide into their groups, then each group folds into its total
485. ✅ Indexes: the tree beside the table, a lookup walking down it, compared with reading every row
486. ✅ Transactions: steps in a box that all happen or are all undone, with two or three users at once, at the
     isolation level you give (what each reads, who waits and what goes wrong worked out)
487. ✅ Query plans as a tree of steps with what each costs
488. ✅ Empty, missing and zero values told apart in cells
489. ✅ Normalising: a table split step by step, the repeated data each split removes marked
490. ✅ Documents and key–value data as nested boxes, beside the same data as a table
491. ✅ Data files (comma-separated, JSON) opened as tables with each column's type
492. ✅ Cleaning data: before and after for each step, the cells it changed marked
493. ✅ A query explained clause by clause, each clause lit as it is said — code focus lights a line for each
     sentence, so a query with one clause on each line works; nothing reads the clauses yet

### Networks, systems and running things at once

494. ✅ Messages moving between computers along a path, their headers opened up (the fastest way worked out from the
     delays, real sizes in bytes, what a router changes at each hop)
495. ✅ The layers of a network message wrapping on the way down and unwrapping on the way up
496. ✅ Looking up a name: followed from server to server until the address comes back — with data on the move (397), the
     servers written by hand
497. ✅ Handshakes played step by step (connect, secure, ask, answer) — as a sequence diagram (389), a message for each
     sentence
498. ✅ Web requests and answers as cards with their headers and body, status codes in colour
499. ✅ Threads as lanes on a timeline, with locks, waits, and the moment two threads clash
500. ✅ Waiting code: tasks starting, waiting and finishing on a timeline beside the code, the waiting points marked,
     and two ways to write it compared
501. ✅ Memory pages: mapped, a page missing, and brought in, with the page table beside it and three rules for which
     one goes, compared
502. ✅ Processes taking turns on the cores (five rules), with how long each waits and the averages
503. ✅ Deadlock: two threads each holding what the other wants, the circle drawn, then the fix
504. ✅ A queue between producers and consumers, as lanes, that fills and empties, with who waits when it is full or
     empty
505. ✅ Caches: hits and misses lit, with the time each costs
506. ✅ Numbers in binary, hexadecimal and decimal: bits that flip, shift and mask, with the value shown as it changes
507. ✅ Bitwise operations worked bit by bit
508. ✅ Character codes: a letter, its number and its bytes, for text in any script

### Whole courses and learning

509. ✅ A course map: every video as a box, with what each needs first drawn as arrows
510. ✅ Where a video sits in its course, at its start ("video 4 of 12: what you know so far")
511. ✅ Recaps that bring back terms from earlier videos at growing gaps, so they are remembered
512. ✅ Printable flashcards from a course's key terms
513. ✅ A short quiz at the end of each chapter, made from its key terms, with the answers in a comment ready to pin
514. ✅ A course test in the description, each answer linked to its time in the video
515. ✅ A difficulty mark on each chapter, so viewers can skip what they know
516. ✅ Exercises that get harder step by step, the first one worked through
517. ✅ The common mistakes of each topic, gathered at the end of a course
518. ✅ A course glossary with each term's video and time, and how to say it
519. ✅ A printable page to mark finishing a course
520. ✅ Length and pace suggested for a lesson's level: where to split it, words a minute, new terms at once
521. ✅ Links for each chapter, and a command that opens every link to check it (`video links`)
522. ✅ A short revision copy of a lesson, made from its recap and key scenes (`video revise`)

### Reach and the app

523. ✅ Diagrams and formulae described in words for viewers who cannot see them, as an extra sound track
     (`voice.describe`)
524. ✅ A high-contrast copy of a video, rendered from the same composition
525. ✅ Easy-to-read captions: a clear font, more space, never all capitals (`canvas.easyCaptions`)
526. ✅ Maths and code in captions written so they read right (symbols in words where needed)
527. ✅ A signer's video placed in a corner, kept clear of the content
528. ✅ A slower narration track for viewers learning in a second language (the same video, the voice at 85 %)
529. ✅ The app in other languages, its words in one file to translate: German, Spanish, French, Portuguese (Brazil)
     and Hindi are there, new guides are written in them too, and `ClickTrail language` changes words or adds a
     language (translated by a computer, not yet read by people who grew up with these languages)
530. ✅ Every checked or rendered version of a composition kept: compare two and go back to one
531. ✅ A start page with recent compositions, templates and the scene gallery
532. ✅ Search across the compositions in a folder: find the video that explained a term — `video find`
533. ✅ A check for new versions, only when it is asked for: Help → Check for a new version says what is new and
     offers to open the page. It sends nothing about the user, and never downloads or installs anything
534. ✅ A problem report that gathers the logs and the composition ready to send: in the video editor (Help → Save a
     problem report) or as `video report`. Every text of the video is changed into made-up words of the same length
     and blank pictures stand in the place of its own, so the copy breaks where the video breaks and says nothing
     about it

## Batch 17 — Chemistry and 3D ✅

For science lessons and anything that reads better in three dimensions: chemical formulae and reactions written in a
short notation of their own, structures drawn as chemists draw them, and shapes, plots and molecules that turn in
3D. Drawn sharp at any size and built up step by step in time with the words. (Simple formulae such as H₂O already
work in maths scenes.)

### Chemistry

535. ✅ Chemical formulae in a short notation (`H2O`, `SO4^2-`, `Fe^3+`, `CuSO4.5H2O`, `[Cu(NH3)4]^2+`): numbers
     become subscripts, charges go up, elements stay upright; in chemistry scenes, and in any maths as `\ce{…}`
536. ✅ Reaction equations: reactants, products and arrows (→, ⇌, ↑ for a gas given off, ↓ for a solid formed), with
     state marks (s), (l), (g), (aq) and conditions written over the arrow
537. ✅ Balancing shown step by step: the count of each element (and the charge) on both sides in a small table, the
     numbers in front changed one at a time until the counts match; the numbers are worked out
538. ✅ Checks before rendering: an element that does not exist, a charge written wrongly, an equation that does not
     balance
539. ✅ Structure drawings: atoms and bonds (single, double, triple, wedge and dash), laid out for you from a short
     description, with rings drawn as rings
540. ✅ Common groups ready to use (benzene ring, hydroxyl, carboxyl, amine and twelve more), drawn the usual way, and
     found, lit and named in a molecule
541. ✅ Reaction mechanisms: curly arrows drawn by the pen from a bond or lone pair to where the electrons go; what
     comes of them is worked out, with its charges
542. ✅ Electron shells and dot-and-cross diagrams, built up electron by electron
543. ✅ Orbital boxes filled with up and down arrows in order
544. ✅ A periodic table scene: the whole table, groups and periods lit, an element opened to its card
545. ✅ Lab set-ups from ready-made line drawings (beaker, flask, burette, condenser, burner), joined and labelled
546. ✅ Amounts worked out step by step (moles, mass, concentration) with the units carried through each line
547. ✅ Energy profiles: the curve of a reaction with its peak, the energy change marked, a catalyst's lower peak
     compared
548. ✅ Names said right by the voice: formulae read the way chemists say them ("H two O", "sulfate two minus")

### 3D

549. ✅ 3D scenes drawn by the computer's graphics: a camera, a light, and shapes that cast soft shadows, kept sharp
     at any size
550. ✅ Ready-made shapes (cube, sphere, cylinder, cone, prism, pyramid, torus) with sizes, colours and labels
551. ✅ Turning, moving and scaling in time with the words, with the camera circling or pushing in smoothly
552. ✅ Labels and arrows that point at a place on a 3D shape and stay readable as it turns
553. ✅ 3D graphs of functions as surfaces with a grid, coloured by height, and slices through them
554. ✅ 3D points and lines: vectors from the origin, planes, and where they meet, with axes and ticks
555. ✅ Molecules in 3D from their structure: balls and sticks or space filling, turning slowly, atoms coloured the
     usual way
556. ✅ Crystal lattices and repeating cells built up layer by layer
557. ✅ Cut-away views: a shape opened to show its inside, the cut drawn as a flat face
558. ✅ Unfolding: a box, prism, pyramid, regular solid, cylinder or cone opens into its flat net, and folds back
559. ✅ Volumes of revolution: a curve turned round an axis into a solid, step by step
560. ✅ 3D models from files (.gltf, .glb, .obj, .stl, .ply), lit and turned, with parts named and lit as they are
     said, moved, painted and taken apart
561. ✅ Architecture in 3D: servers, racks and data centres as simple blocks, with connections drawn between them
562. ✅ A still of any 3D scene (PNG with a clear background, or SVG), or a short loop of it that goes round (`--loop
     6`: a PNG that moves, or a GIF), saved as a picture for notes and thumbnails

### Textures and rendering looks

563. ✅ Textured surfaces from picture files (PNG, JPEG), wrapped round shapes and tiled, sharp up close
564. ✅ Materials ready to use: metal, glass, water, plastic, rubber, wood, stone, paper, cloth, each with its shine
     and roughness
565. ✅ Bump and surface-detail maps, so a flat face shows grain, scratches or tiles without more shapes
566. ✅ Realistic lighting: soft shadows, light bouncing off nearby faces, and shaded corners
567. ✅ Reflections and see-through parts (glass, water) that show what is behind and around them
568. ✅ Light from a picture of a room or the sky, for natural light and reflections
569. ✅ Render looks for a whole scene: drawing, realistic, flat colours, clay, blueprint, and pencil sketch
570. ✅ Outlines round shapes and along their edges, for a clean diagram look in 3D
571. ✅ Depth of field and motion blur on camera moves, kept light so text stays readable
572. ✅ A ground that fades into the backdrop, with the shape's soft shadow and reflection on it

### Shaders

573. ✅ Ready-made effects: cartoon shading with outlines, glow round bright parts, frosted glass, water ripples, heat
     haze (over the whole picture), a hologram, a drawing look, and a bright line that builds an object up
574. ✅ Textures made by the computer instead of from pictures (wood, marble, noise, stripes, checks), with their
     settings
575. ✅ Effects on 2D scenes: a ripple, a lens over the pointer, a glow on an accent word, a film grain (worked out on
     the processor, so they are the same on every computer)
576. ✅ Scene changes: a dissolve through noise, a page turn, a ripple out from a click (worked out on the processor,
     so they are the same on every computer)
577. ✅ Your own shader files for 3D shapes, 2D scenes and transitions, with their values set from the composition and
     changed over time
578. ✅ Shaders checked before rendering: one that will not build says the line and why; one too slow for the frame
     rate is named
579. ✅ A fallback when the computer's graphics cannot draw 3D: the processor draws nearly the same picture, and when
     even that fails the scene renders plainly; the render notes say so
580. ✅ A gallery of the effects on one sample scene, each with its settings, to start from

## Batch 18 — Writing on the board, and charts ✅

The way a teacher writes on a board, and charts that build up with the words. Writing comes first: a formula typed in
or written by hand, in chalk, brush or crayon, on a board that a duster wipes clean. Charts come in 2D and 3D and
build on item 405.

### Writing and boards

581. ✅ Typed formulae: each line typed symbol by symbol in reading order, a key sound for each, a caret
     (`write: "type"`)
582. ✅ Formulae written by hand: each symbol traced as the marker moves, the marker shown in the hand
     (`write: "pen"`)
583. ✅ Chalk, brush and crayon: grainy chalk with dusty edges, a brush with bristle lines and ink pooled at the edges,
     waxy crayon in streaks, each with its tool in the hand (`write: "chalk" | "brush" | "crayon"`)
584. ✅ A chalkboard or whiteboard behind the working, in its frame, with the ink chosen to read on it (`board`)
585. ✅ The same writing and looks for diagrams, arrows, labels and the draw overlay, not only for formulae: `write`
     on a diagram, and on an arrow, box, highlight, text, callout or draw overlay
586. ✅ A duster that wipes the board: a cloth (a felt eraser on a whiteboard) sweeps across, the writing in its path
     goes, faint smudges stay and a puff of chalk dust rises; between scenes, or to clear chosen lines
     (`"transition": "duster"`, a maths scene's `wipes`; with a rubbing sound)
587. ✅ Smoke: soft layers that drift over the stage or a part of it, with amount, colour, wind and speed; the same on
     every render (an overlay `"type": "smoke"`: a narrow area makes a plume)
588. ✅ Chalk dust that falls as the stick writes, and the tap and scratch of chalk or a marker on the board
589. ✅ Working that stays on the board from one scene to the next, so a long derivation fills the board as a
     teacher's would, until the duster clears it
590. ✅ Handwriting for the words beside the working too (notes, labels), with each letter a little different

### Charts in 2D and 3D

591. ✅ Pie and donut charts: the slices grow in turn, one pulls out and its value is said and shown
592. ✅ Bar and column charts, grouped and stacked: bars rise in turn, a value is labelled as it is said
593. ✅ Line and area charts: the line draws itself left to right with the words, points marked as they are named
594. ✅ Scatter plots and histograms, with a trend line drawn in
595. ✅ 3D charts: bars with depth on a floor grid, a tilted pie with slices that pull out, a scatter that turns, the
     camera moving round them
596. ✅ Chart figures from a table in the composition or a CSV file: change the figures and the chart follows
597. ✅ Charts checked before rendering: too many slices, labels that overlap, colours that cannot be told apart, a bar
     axis that does not start at zero

## Batch 19 — Effects for pictures, clips and the stage ✅

From a list of 100 effects video editors use. 29 are in already (exposure, contrast, saturation, warmth, colour
tables, grain, vignette, light leaks, sharpening, green-screen keying, crop and reframe, zooms, speed-ups with ramps,
freeze frames, fade, slide, zoom and focus transitions, the pixelating blur, word-by-word captions, typing, drawn
strokes) and 25 are on earlier items (picture in picture 195, split screen 196, kinetic text 315, lower thirds 218,
masks 190, blend modes 191, tracking 208, counters 206, shaders 573–577). These are the rest. The ones for filmed clips
need item 151, video clips in a composition.

598. ✅ Highlights and shadows each brought up or down, and a tint beside the warmth control
599. ✅ Colour curves in the composition (points on a curve for brightness, red, green and blue), not only from a
     colour table file
600. ✅ One colour range changed on its own (a blue made teal) with the rest left as it was
601. ✅ The colours of one picture matched to another, so screenshots from two machines sit well together
602. ✅ Black and white with a choice of how bright each colour turns, and a tint (warm brown, cool blue)
603. ✅ A tilted photo straightened, and a slide or screen photographed at an angle pulled square by its four corners
604. ✅ Camera shake on purpose: a slow handheld drift, or a jolt on an impact, with its strength and length
605. ✅ Time effects for clips: slow motion with frames made in between, reverse, a back-and-forth loop, a stutter, a
     stop-motion look on twos or threes
606. ✅ Motion trails for anything that moves (a card, an arrow, a sprite), not only the pointer
607. ✅ More transitions: through black, through white, a wipe in any direction with a soft or shaped edge, a fast
     sideways swing with motion blur, a wipe behind something passing close to the camera
608. ✅ Blurs for the whole frame or a shape: along a direction, spinning round a point, rushing toward a point, and a
     tilt-shift band that makes a wide view look like a model
609. ✅ Lens flare and light streaks placed at a light in the picture, moving with it (by moves, with another element,
     or with what a clip follows)
610. ✅ Film looks: dust and scratches, flicker, a slight frame wobble, a warm glow round bright edges
611. ✅ Old tape and old television looks: colour bleed, soft detail, tracking noise, scan lines and a curved screen
612. ✅ Glitches: colour channels split apart and strips of the frame shifted in short bursts, with a sound to match
613. ✅ Bending the picture: fisheye, mirror, kaleidoscope, fewer colours (posterize), each changeable over time
614. ✅ A brightness key: dark or bright parts made clear, so sparks shot on black sit over a scene
615. ✅ Text behind a subject: a title or any text placed between the background and a subject cut out of a picture,
     from a box round it or a mask; a soft edge and a shadow on request
616. ✅ 3D titles with depth, light and shadow that turn, with letters that come one after another; text and card
     titles filled with a picture or a moving clip
617. ✅ Weather and air: rain, snow, fog and floating dust, with size, amount, direction and speed, the same on every
     render (smoke is 587)
618. ✅ Sparks and embers from a point, a fire or a title (with 328)
619. ✅ For filmed clips: a shaky shot steadied, noise cleaned across frames, flicker taken out, lens bending
     corrected, an object painted out, a sky replaced
620. ✅ Camera tracking: text, shapes, pictures and clips placed on a surface in a filmed clip stay in place as the
     camera moves, also in perspective

## Batch 20 — Keys on the screen ✅

Keycaps for shortcuts are in already (item 68: a keys overlay shows a chord such as Ctrl + Shift + S in a corner).
These make them show each press as it happens.

621. ✅ Each key of a shortcut pressed in turn: the cap goes down and comes back up with a key sound, timed to the
     step or to a word
622. ✅ Symbols on the caps where they read better (arrows, Enter, Backspace, Tab, the system key, the command and
     option keys), and names for a PC keyboard or a command-key keyboard, chosen in the composition
623. ✅ A key sequence (Ctrl+K, then Ctrl+C) shown as two groups with "then" between them
624. ✅ The command's name under the keys ("Comment selection"), with item 69
625. ✅ Where the keys show (a corner, the bottom centre above the captions, beside the pointer) and their look
     (light, dark, the brand's accent) and size
626. ✅ Keys kept on screen for a set time, and the last few shortcuts stacked up, for a lesson about shortcuts
627. ✅ Keys in terminal and code scenes: a shortcut pressed while code is typed (save, run, comment) shows its caps
628. ✅ Keys from a recording shown on their steps by themselves, and a check that warns when two shortcuts overlap
     (or more than three show at once in one place)

The system key is shown as "Win" only when the author writes it; no logo is drawn on the cap.

## Batch 21 — Movement you control ✅

From a list of 100 tools animators use to make and control movement. In already: word cues as markers, gaps that move
later action along, freeze frames, speed-ups that keep their timing, a draw path that slows at its corners,
templates whose values a composition overrides, fixed entrance times that keep their speed when a scene is held
longer, and rough cuts to hear the pace. On earlier items: keyframes (186), curved paths (187), easings (278),
staggered entrances (279), shapes that change into others (323), nested scenes (189), depth layers (201, 325), the
timeline editor (166), loop preview (184), the render queue (365), the storyboard (376) and the sound wave (380).
These are the rest.

629. ✅ Spring motion on any entrance or move, with its stiffness and how quickly it settles
630. ✅ The point a thing turns and grows from (a door's hinge, a clock's centre, an elbow)
631. ✅ Across and up moved on their own (a ball rolls forward while it bounces), and a thing turned to face the way
     it travels along a path
632. ✅ A scene's action played at another speed by a curve, held, or run backward, not only frozen or sped up
633. ✅ Letters and words animated over a chosen range: a phrase lit, letters that rise in turn, a range that moves
     along the sentence
634. ✅ Copies of a shape in a line, a ring or a grid (ticks on a dial, spokes, a moving pattern)
635. ✅ A value worked out from another (the second gear turns twice as fast as the first), written as a short formula
636. ✅ A gentle random drift for any value, from a seed, so it is the same on every render
637. ✅ Values that follow the sound: a shape that grows on each drum beat, a glow that follows the voice
638. ✅ Markers with notes in the composition (beats, cues, review notes) that moments can be set from and snap to
639. ✅ For 3D scenes: the camera's lens (wide or close), the distance in focus, and lights that move and change
     colour
640. ✅ Things that fall, bounce, roll and stack by their weight (tumbling letters, falling blocks), worked out once
     and the same on every render
641. ✅ Soft things that wobble and settle, a flag or a curtain in the wind, ropes and strands that swing
642. ✅ Particles from a point, a line or a shape (how many, how fast, how long they live) pushed by wind, pull and
     swirl
643. ✅ Follow-through and squash and stretch for cards, icons and labels, not only the presenter
644. ✅ A video with a see-through background, to lay a title or a character over another video
645. ✅ Every frame saved as a numbered picture, to check or change single frames — `video frames`
646. ✅ On the check page: the wide, square and tall frames side by side, the path a moving thing took frame by frame,
     and one layer shown alone
647. ✅ In the timeline editor (with 166): a graph of each value and of its speed, all the keys of a scene in one
     view, keys recorded as things are moved, and snapping to frames, markers and keys

## Batch 22 — Characters and sprites 🟡

Moving characters for stories and games-style lessons. Today the presenter is a 3D pen with arms and legs that has
30 actions and 40 faces, walks to a place, blinks, squashes and stretches, and opens its mouth with the loudness of
the voice; a picture presenter bounces with the voice. Characters and sprites here come from the author's own art or
from packs whose licence allows it. ClickTrail comes with simple sample sprites of its own, not copies of any game's
characters, levels or music.

### Sprites and game-style scenes

648. ✅ Sprite sheets: a grid of frames cut into named moves (stand, walk, run, jump, climb, celebrate), each with its
     speed, its holds and whether it loops
649. ✅ Pixel art kept sharp: grown by whole steps with no blur and moved by whole pixels (the old television look
     comes with 611)
650. ✅ Tile maps: a level built from a tile set on a grid, scrolling side-on with background layers at different
     depths
651. ✅ Maps seen from above at an angle: units that walk in eight directions from their sprite sheets, along paths
     across the grid, buildings that rise
652. ✅ Game-style motion: a jump with gravity, a run that speeds up, pickups that spin, a score that counts up, a
     health bar, a hit that flashes
653. ✅ A sprite directed in the composition: walk to here, jump, wait, turn round, play a move, in time with the words
654. ✅ Sounds for sprite moves (steps, a jump, a pickup) from the sound effects library, made by ClickTrail itself

### 2D characters

655. ✅ Cut-out characters from layered artwork: parts from a layered file or separate pictures, joined at their pivots
     and moved together
656. ✅ Bones inside a 2D character: a hand or foot that reaches a point while the arm or leg bends, and bends for
     tails, sleeves and soft parts
657. ✅ Drawings swapped at a moment: hand shapes, the front, three-quarter, side and back views as the character turns,
     and an arm that goes from behind the body to in front
658. ✅ Mouth shapes from the speech sounds of the voice (closed lips for m, b and p), for the presenter and drawn
     characters, with any shape changed by hand
659. ✅ Eyes aimed at a point or a thing on the screen; blinks, winks and each eyebrow set by a cue; faces mixed and
     blended from one to the next
660. ✅ Gestures that land on the stressed words and pauses of the voice
661. ✅ Walk and run cycles, in place or travelling, with the feet staying on the ground as the body passes over them
662. ✅ Acting: a dip before a jump, parts that settle after the body stops, stretched frames on a fast move, poses
     mirrored, saved and used again
663. ✅ Props held in a hand and passed on; two characters on screen together, talking to each other, shaking hands
664. ✅ A change of clothes or colours in a scene, keeping the poses and timing
665. ✅ Moves layered and blended: the arms wave while the legs walk, a walk eases into a stop, and listening, talking
     and reacting chosen from the voice
   - ✅ Two caricatures of ClickTrail's own ("pal" and "boss"): a big egg-shaped head, a bean-shaped body, thin dark
     arms and legs, calm heavy-lidded eyes, ink lines thicker on the shadow side, and light from above left; a head that
     nods a little while it speaks; a wave that keeps the hand clear of a big head; a note when two big heads overlap
666. ✅ Drawn animation frame by frame in the app, with faint earlier and later frames to draw against, held for two
     or three frames
667. 🟡 A character moved by the author's face, worked out on the computer, nothing sent away — there: from a film or
     the camera's saved recording, and live in front of a webcam in the video editor (**Film your face**: the character
     follows at once, the film goes into the video), for the drawn characters and the 3D presenter; not yet: tried with
     real faces and a real camera (tested with drawn faces and a made-up camera only)

### 3D characters

668. ✅ 3D characters from model files (.gltf, .glb) with their skeleton and skin, posed by their joints in the
     composition, with the movements and face shapes in the file; and a grown person, a child and a dog of
     ClickTrail's own
669. ✅ Hands and feet that reach a point with the whole body helping, elbows and knees pointed, feet that roll from
     heel to toe, fingers that curl round a prop
670. ✅ The body's weight: a bend through the spine, the hips over the foot on the ground, a hand fixed to a rail
     while the body moves
671. ✅ Faces: shapes mixed by amount, eyes that meet on a point, lids that follow the eyes, a jaw, lips, teeth and a
     tongue, moved by the voice and changed by hand
672. ✅ Motion-capture files (.bvh, or the movements of a .glb): a recorded movement put on a character of other
     proportions, cleaned, with feet kept from sliding
673. ✅ Moves joined and layered: a walk into a stop, a nod on top of a walk, the distance travelled and the step
     length fitted to the scene
674. ✅ Cloth, hair, soft bodies, tails, wings and four-legged walks; a fall worked out by physics that blends into a
     move to stand up again
675. ✅ Two characters in contact: a handshake, a slow waltz (with a child hand in hand), and a grown one who lifts a
     child and sets it down

Left out: weight painting, twist bones, corrective shapes and other rigging work belong in a modelling program.
ClickTrail reads characters rigged there (668).

## Found while making lessons ✅

676. ✅ Still frames stay still: videos are coded to a quality (90 unless set) instead of a fixed bit rate, which made
     the edges of text and window borders shimmer a few times a second; a test reads coded frames back to check it
677. ✅ Code reads on marked lines: a lighter amber tint, and brighter line numbers and comments, all 4.5 : 1 or
     better on the tint as well as on the window
678. ✅ Code focus: a code scene's lines are marked one part after another while the camera moves in on them, then
     straight on to the next part
679. ✅ Static fields in memory scenes, in a box of their own above the stack, so what they hold is seen to outlive
     every frame; a long type beside a short name is shown whole
680. ✅ Key-term labels stay on long enough to read their meaning: 2.5 s for a few words, up to 5 s
681. ✅ The chapter sign makes way for a code close-up, which reaches the corners, and comes back when it ends
682. ✅ The phone check measures text during code close-ups apart, and says how large they make the marked lines
683. ✅ A point gone by on a card shows its number on a ring, in the text's colour: a dark number on a dimmed disc
     was too faint to read; the contrast check judges text once it has fully come in
684. ✅ A card's words start below the key-term labels that show over it, when they still fit there
685. ✅ Scenes that show one window share the room their labels need only when it costs the code little (6 %);
     otherwise each takes its own, and the window glides from one place to the next
686. ✅ Memory scenes: each band of heap places is as tall as its own objects, so one long array no longer makes
     the whole drawing small
687. ✅ Layers scenes: a thing taken apart into flat layers seen from above at an angle (glass, screen, circuit board
     or plain slabs, blocks standing on them), which lifts apart while the camera glides aside and points out each
     layer with a numbered mark and a line to its name, in time with the words
688. ✅ The covered-text check tests points on the letters against the real shape over them, so turned text and
     slanted shapes that only share a box are no longer reported
689. ✅ Flow scenes: a small factory whose simulation finds the bottleneck: items ride belts, queue in front of the
     slowest step, and stack at the end; workers, times and arrivals can change at a word, and a card shows the
     count and the rate in the clock the author chooses (a minute, an hour or a day)
690. ✅ Hand-drawn charts ("style": "sketch"): pencil strokes over a light wash, wobbly double outlines and lines
     that stay still from frame to frame; grey panels such as call-outs keep their solid fill so their words read
691. ✅ A source line on any scene: small print at the bottom, with room kept for it under drawn content
692. ✅ A voice can be named short ("Heart"), and one that is not on the computer is told in the check and when the
     video is made; before, the usual voice read the video without a word about it
693. ✅ Pause marks last as long as they say with the voices of the system too, which read them as a comma before
694. ✅ With a natural voice, captions, typed commands and marks come when a sentence is really heard, also after
     numbers, addresses and signs, which are said much longer than they are written; before, they could come up to
     3.7 seconds too early. When each thought begins is kept with the sound
695. ✅ A natural voice pauses before a sentence that begins with a small letter too, such as a command ("ren gives a file
     a new name."); before, it ran on. Not after a shortened word ("approx. five"), also in the other languages
696. ✅ The presenter's gestures begin with the sentence that is heard. Before, they went by how long the text is. And the
     end of a gesture no longer ends the next one, such as the bow at the goodbye or the first gesture of a new scene
697. ✅ The hands of the 3D pen can be seen when it points up, thinks, greets or holds its head; before, they were inside
     the pen. A jump and the hop into a new scene are no longer cut off at the top
698. ✅ The 3D pen stands at the right when a video file says so (`"corner": "bottom-right"` or `"top-right"`), and points
     to the left from there; before, it always stood at the left. Captions, signs, the name and the logo keep clear of
     it. A file that names no corner looks as before
699. ✅ A presenter that is a picture stands above a name or a logo in its corner, or below it at the top, as the 3D pen
     does; before, the name of the channel was written over it. A countdown and keys go above it, and the camera's round
     picture goes to the other side. At the left, the pen keeps clear of a name and a logo now too
700. ✅ A presenter at the top left stands under the sign with the name of the chapter; before, the sign covered its
     head. A key term, a tag and the score of a game go beside it there, or under it where the frame is too narrow
701. ✅ A card shows one countdown in every layout: large beside its points, or small in the corner of a question.
     Before, a card with points showed two, unless its layout was `"picture"`, and a question in that layout showed none
702. ✅ Captions at the top keep clear of a presenter there; before, they covered a part of it in square and upright
     videos
703. ✅ A name and a logo in the same corner stand one above the other; before, they were drawn on each other
704. ✅ The tag of a clip ("Coming up", or the chapter's name in a teaser) stands under the sign at the top left, and is
     left out when the sign says the same; before, the sign hid most of it
705. ✅ Everything else in a corner keeps clear of a name and a logo there: keys, countdowns, the mark of a pause, the
     badge of the speed, hearts and the score, key terms, the chapter's name, captions, a scene's own line and its
     source, and the camera's picture; before, a logo lay on them
