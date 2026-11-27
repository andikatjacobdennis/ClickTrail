# Roadmap — from Steps Recorder to a professional guide + video tool

**Goal:** the best free, local Windows tool for step-by-step guides **and** coding / software video tutorials.
One recording produces a written guide (Markdown, HTML, PDF, Word), a video (MP4/WebM/GIF) and video chapters —
with no account, no cloud, no watermark and no export paywall.

Status: ✅ done · 🔨 in progress · ⬜ planned. Features are built in tested batches; each batch ends with the
unit tests green and the app checked on screen.

## Why users would switch (positioning, from the Nov 2026 market scan)

| Pain with today's tools | Our answer |
|---|---|
| Exports are paywalled (Scribe/Tango free: no PDF/HTML/MD; StepShot: 10 steps; Guidde: no MP4) | Every format free and unlimited, no watermark |
| Free tiers are browser-only; desktop capture costs extra | Native desktop capture of any Windows app via UI Automation |
| Cloud upload of screens that contain customer data; auto-redaction is "Enterprise only" | Everything local; offline OCR + secret-pattern + UI Automation redaction for everyone |
| Subscriptions keep rising; free tiers shrink | Free, open, no account |
| psr.exe is deprecated and its replacements (Snipping Tool, Clipchamp) lost the step log | psr-style steps, a psr-compatible command line, and a modern UI |
| Video tools (Screen Studio, Cursorful, FocuSee) are Mac-only, paid or non-commercial | Element-aware auto-zoom, shortcut overlay and chapters on Windows, free |

Closest competitor: Wombat (Windows UIA labels, typed steps, offline HTML). Our edge: free export to every format,
automatic redaction, CLI + enterprise policy, and video + guide from one recording.

## Batch 1 — Professional foundation ✅

1. ✅ Settings saved between runs (`settings.json`, atomic write, corrupt-file fallback)
2. ✅ Modern Windows 11 (Fluent) look
3. ✅ Dark theme
4. ✅ Follow the Windows light/dark setting live
5. ✅ Classic Windows 10 look kept as an option
6. ✅ Dark title bars on every window

## Batch 2 — Review editing

7. ⬜ Edit a step's description inline
8. ⬜ Add / edit / delete a step's note (comment)
9. ⬜ Reorder steps (move up / down, drag)
10. ⬜ Insert a manual text-only step (tip, warning, heading)
11. ⬜ Merge two steps · split a step
12. ⬜ Undo / redo for every edit
13. ⬜ Search and filter steps
14. ⬜ Rename the recording (title, author, description)
15. ⬜ Crop a screenshot
16. ⬜ Annotate: arrow, rectangle, ellipse, text callout, numbered badge
17. ⬜ Blur / pixelate as well as black-box redaction (blur clearly labelled as weaker)
18. ⬜ Replace or re-take a screenshot
19. ⬜ Zoomed close-up image of the clicked element (crop around the target)
20. ⬜ Keyboard shortcuts in the review (Del, Ctrl+Z/Y, Ctrl+F, Alt+Up/Down)
21. ⬜ Step thumbnails sidebar for fast navigation

## Batch 3 — Export & sharing (all free)

22. ⬜ Single-file HTML (images embedded, works offline in any browser)
23. ⬜ PDF
24. ⬜ Word (.docx)
25. ⬜ Copy the whole guide to the clipboard as rich text with images (paste into Outlook, Teams, Jira, Confluence)
26. ⬜ Copy one step (image + text)
27. ⬜ Title page: title, author, date, logo, summary
28. ⬜ Export templates / brand colours
29. ⬜ Markdown presets: GitHub, Azure DevOps wiki, MkDocs, Docusaurus (front-matter, admonitions)
30. ⬜ Plain text / HTML for knowledge bases
31. ⬜ Open the result or its folder after saving
32. ⬜ Recent recordings list (reopen, export again)
33. ⬜ Save / open a project file (`.srproj`) to keep editing later
34. ⬜ Import legacy psr.exe `.mht`/`.zip` recordings
35. ⬜ Choose which steps to export (selection)
36. ⬜ Image format and quality (PNG / JPEG / WebP, max width)

## Batch 4 — Recording power

37. ⬜ Global hotkeys (start, pause, stop, comment, marker) that work when the recorder is not focused
38. ⬜ System-tray icon with menu and recording indicator
39. ⬜ Start countdown (3-2-1)
40. ⬜ Record one window only
41. ⬜ Record a screen region only
42. ⬜ Record a chosen monitor only
43. ⬜ Auto-pause when the screen locks or a UAC prompt appears
44. ⬜ Optional typed-text steps ("Type 'Contoso' in Name"), never for password fields — off by default
45. ⬜ Manual "capture now" step (hotkey)
46. ⬜ Step and time limits with auto-stop
47. ⬜ Minimise to a small floating recording pill
48. ⬜ Ignore list: apps whose input is never recorded
49. ⬜ Exclude-from-capture list: windows blacked out automatically (password managers, mail, chat)
50. ⬜ Richer step text from UI Automation: menu paths, tab names, list item text, checkbox state
51. ⬜ Remember toolbar position, size and last folder

## Batch 5 — Privacy & automatic redaction (offline)

52. ⬜ On-device OCR of screenshots (Windows OCR)
53. ⬜ Detect and suggest redactions: e-mail, phone, IP, GUID, IBAN/card numbers
54. ⬜ Detect secrets: API keys (`sk-`, `ghp_`, AKIA…), JWTs, connection strings, SAS tokens
55. ⬜ Custom words / regex to always redact (names, customer IDs)
56. ⬜ Auto-box password fields and chosen UI elements by type or name
57. ⬜ Review panel: accept / reject each suggestion before export
58. ⬜ "Safe to share" check before saving (unreviewed suggestions warning)
59. ⬜ Strip metadata (computer name, user name, paths) from step text on request
60. ⬜ Redaction audit list in the export (what was hidden, not the content)

## Batch 6 — Video & coding tutorials

61. ⬜ Screen video recording (Windows.Graphics.Capture, hardware H.264/HEVC encode)
62. ⬜ Output resolution presets: VGA 640×480, XGA 1024×768, SXGA 1280×1024, WXGA 1280×800,
       Full HD 1920×1080, QHD 2560×1440, 4K UHD 3840×2160, 8K UHD 7680×4320 — plus Native and Custom;
       aspect-ratio mismatches are letterboxed, never stretched
63. ⬜ Frame rate 15 / 24 / 30 / 60 fps and quality / bitrate presets
64. ⬜ Export MP4, WebM and animated GIF (with GIF size optimisation)
65. ⬜ Steps become video chapters (WebVTT, YouTube timestamps, MP4 chapter markers)
66. ⬜ One recording → video + matching Markdown guide
67. ⬜ Auto-zoom to the clicked element's bounds (UI Automation), smooth pan
68. ⬜ Keystroke / shortcut overlay (from the existing chord detection), rendered at export so it can be turned off
69. ⬜ Shortcut command names for VS Code / Visual Studio (`Ctrl+K Ctrl+C → Comment selection`)
70. ⬜ Click ripples and cursor highlight rendered into the video (optional)
71. ⬜ Cursor smoothing
72. ⬜ Microphone narration
73. ⬜ System audio
74. ⬜ Webcam bubble (position, size, shape)
75. ⬜ Captions (SRT/VTT) from step text, and offline speech-to-text of narration
76. ⬜ Trim start/end and cut sections
77. ⬜ Speed up long typing / idle stretches automatically
78. ⬜ Re-take one step and splice it into the video and guide
79. ⬜ Pause/resume without gaps in the final video
80. ⬜ Redaction applied to video frames too (same OCR/secret rules)
81. ⬜ Opt-in terminal/editor code capture into fenced code blocks (UIA TextPattern), clearly flagged

## Batch 7 — Professional distribution & automation

82. ⬜ Command line compatible with psr.exe (`/start /stop /output /sc /maxsc /gui 0`)
83. ⬜ Headless export: `StepsRecorder export <project> --format pdf|md|docx|html|mp4`
84. ⬜ Installer (MSIX + per-user setup) and portable ZIP; winget manifest
85. ⬜ Single-instance app with file associations (`.srproj`)
86. ⬜ Enterprise policy (registry/ADMX): force redaction rules, allowed export formats, storage path
87. ⬜ Bug-report mode: OS build, app version and file version of the clicked process (opt-in)
88. ⬜ Crash recovery for edited (not only recorded) sessions
89. ⬜ Accessible: full keyboard use, screen-reader names, high-contrast theme
90. ⬜ Localisation-ready strings (English first)
91. ⬜ In-app "What's new" and help pages
92. ⬜ Diagnostics export (logs without content) for support

## Batch 8 — Integrations & optional local AI

93. ⬜ Optional AI: rewrite step text and write a summary — local models (Windows AI / Ollama) or your own key; off by default; redaction runs first
94. ⬜ Translate a guide (local model or own key)
95. ⬜ Export to Notion / Confluence-ready formats
96. ⬜ "Send to" e-mail with the ZIP attached (opens the mail client; nothing is uploaded by the app)
97. ⬜ Watch-folder / scripting hooks after save
98. ⬜ Step library: reuse common steps across guides
99. ⬜ Compare two recordings (what changed in a process)
100. ⬜ Guide statistics: duration, steps per app, time per step
