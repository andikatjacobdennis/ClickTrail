# ClickTrail user guide

Everything ClickTrail does, in detail.

**New here?** Follow the [tutorial](TUTORIAL.md): one real task, recorded once, shared as a PDF guide and as a
narrated video, with a picture of every step. The [README](../README.md) shows what ClickTrail makes.

> ClickTrail is an independent project. It does not launch or embed any other program; all recording, capture and
> export code is in this repository. The icon and all artwork are original.

## Contents

* [Common tasks](#common-tasks)
* [Install](#install)
* Guides: [Recording](#using-it) · [Click highlights](#click-highlights-added-feature) · [Appearance](#appearance) ·
  [Editing before sharing](#editing-before-sharing)
* Videos: [Videos made from the steps](#videos-made-from-the-steps) ·
  [Tutorial videos and playlists](#professional-tutorial-videos-and-playlists)
* [More ways in and out](#more-ways-in-and-out) · [Any application](#any-application) ·
  [Fits into how you work](#fits-into-how-you-work) · [Easy to find, easy to set up](#easy-to-find-easy-to-set-up)
* [Use with AI assistants](#use-with-ai-assistants) · [Command line](#command-line)
* [For organisations and support](#for-organisations-and-support)
* Privacy and safety: [Automatic privacy checks](#automatic-privacy-checks-offline) · [Reliability](#reliability) ·
  [What is recorded](#what-is-recorded--privacy)
* [For developers](#for-developers): build, run and test

## Common tasks

| I want to… | Do this |
|---|---|
| Record a task | **Start Record** (Alt+A), do the task, **Stop Record** (Alt+O). From any program: Ctrl+Alt+F9 and Ctrl+Alt+F11. |
| Add a comment while recording | **Add Comment** (Alt+C), drag over the area, type the comment. |
| Change a step's words or add a note | In the review, **Edit...** next to the step. |
| Hide a password, key or name | **Redact...** next to the step, drag over it, **Apply**. Or **Tools → Check for private information** to find them all. |
| Leave a step out | Untick the box next to its title. |
| Save a guide | **Save**, then PDF, DOCX, web page, Markdown, plain text or a project. |
| Make a video from the steps | **Save** → **Video made from the steps (\*.mp4)**. For narration and a presenter: **? → Settings... → Video → Tutorial**. See the [tutorial, part 4](TUTORIAL.md#part-4-turn-the-steps-into-a-video). |
| Change a video and make it again | Edit the `.video.json` saved beside it, then `ClickTrail video check` and `ClickTrail video render`. See the [tutorial, part 5](TUTORIAL.md#part-5-make-the-video-better). |
| Make a video from screenshots I already have | An `image` scene with a pointer. See the [tutorial, part 6](TUTORIAL.md#part-6-make-a-video-from-a-screenshot-you-already-have). |
| Make a video with code, diagrams or charts | Write one video file. See the [README](../README.md#make-a-video-from-one-file) and `ClickTrail video guide`. |
| Make a vertical short | `ClickTrail video render my.video.json --out short.mp4 --preset short` |
| Open an old recording | **Open** (Ctrl+O). Also opens recordings from the old step recorder that came with Windows. |
| Get back a recording after a crash | Start ClickTrail again: it offers the unsaved recording. |
| Let an AI assistant read my guides | Add ClickTrail's MCP server to the assistant. See [Use with AI assistants](#use-with-ai-assistants). |
| Uninstall | **Settings › Apps** in Windows. Your recordings and settings are kept (the setup also offers a box to delete them). |

## Install

Download the setup from the [latest release](https://github.com/andikatjacobdennis/ClickTrail/releases/latest) and run
it. It installs ClickTrail for the current user (no administrator rights),
adds it to the Start menu (and, if you like, the desktop), and lists it in **Settings › Apps › Installed apps**, where
**Uninstall** removes it again. Updating is the same: run a newer setup; your settings and recordings are kept.
ClickTrail brings its own runtime, so nothing else needs to be installed.

The release also has an MSI package, `ClickTrail-<version>-x64.msi`, with the same program. It installs in the same
folder, for the current user, without administrator rights, and its last page offers **Open ClickTrail now**. Opening the
package again offers **Repair** and **Remove**, and a newer package replaces the installed one. Uninstalling it keeps your
settings and recordings. Use the setup or the MSI package, not both: the MSI package asks you to remove a copy installed
by the setup first.

For IT departments:

```bash
ClickTrail-Setup-2.0.1-x64.exe --silent --dir "D:\Apps\ClickTrail" --no-desktop-shortcut
```

```bash
"%LOCALAPPDATA%\Programs\ClickTrail\Uninstall ClickTrail.exe" --uninstall --silent
```

Exit codes: 0 success, 1 cancelled, 2 failed, 3 ClickTrail is running. Setup writes a log to `%TEMP%\ClickTrail-Setup.log`.
Uninstall removes only the files setup installed (listed in `install-manifest.txt`) and never touches your recordings
unless you tick *Also delete my settings and unsaved recordings*.

The MSI package, for the user who runs it:

```bash
msiexec /i ClickTrail-2.0.1-x64.msi /qn /l*v install.log
```

```bash
msiexec /x ClickTrail-2.0.1-x64.msi /qn
```

`msiexec` returns 0 on success and 1603 when the package stops; the log says why.

The setup is not signed yet, so Windows may say that it does not know the publisher: choose **More info**, then
**Run anyway**. To build it yourself, see [For developers](#for-developers).

## Using it

| Action | Toolbar | Keys |
|---|---|---|
| Start recording | **Start Record** | Alt+A |
| Pause / resume | **Pause Record** / **Resume Record** | Alt+U / Alt+S |
| Highlight an area and comment | **Add Comment** | Alt+C |
| Stop and review | **Stop Record** | Alt+O |
| Help, About, Settings | **?** drop-down | — |
| Undo / redo an edit in the review | **Undo** / **Redo** | Ctrl+Z / Ctrl+Y |
| Find steps in the review | Find box | Ctrl+F (Esc clears) |
| Save | **Save** | Ctrl+S |
| Start or resume / pause / stop, from any program | — | Ctrl+Alt+F9 / F10 / F11 |
| Comment / screenshot now, from any program | tray menu, **Pill** | Ctrl+Alt+F12 / F8 |

While recording, a tray icon shows the state (red recording, amber paused) and has a menu; **Pill** shrinks the
recorder to a floating bar that is left out of screenshots. Settings → **Recording** chooses what to record (everything,
one program, an area or one screen; screenshots are cropped to match), a 3-2-1 countdown, step and time limits that
stop by themselves, programs that are never recorded, programs blacked out in every screenshot, global shortcuts and
pausing when the computer is locked. The toolbar position and the last save folder and type are remembered.

After **Stop Record** the window becomes the review: each step with its time, description, comment and
screenshot (click a screenshot to enlarge it; Left/Right move between steps). **Save** offers:

| File type | Result |
|---|---|
| ZIP File with web archive (*.zip) | `name.zip` containing `name.mht`, an MHTML (RFC 2557) web archive |
| Markdown with screenshots folder (*.md) | `name/name.md` + `name/screenshots/step-0001.png` … |
| Markdown in ZIP File (*.zip) | the same Markdown folder inside `name.zip`, relative paths preserved |
| DOCX document (*.docx) | a word-processing document with every screenshot embedded and scaled to the page |
| PDF document (*.pdf) | an A4 PDF with screenshots, page breaks that never split an image, and page numbers |
| Web page, single file (*.html) | one self-contained page (screenshots embedded) that works offline in any browser, light or dark |
| Web page with screenshots folder in ZIP File (*.zip) | `name/name.html` + `name/screenshots/…` with relative links |
| Plain text (*.txt) | the steps and their details as UTF-8 text, for knowledge bases, tickets and chat |
| ClickTrail project, to edit later (*.ctrail) | a ZIP with `project.json` and the screenshots; **Open** (Ctrl+O) brings it back into the review |

After saving, **Open file** and **Show in folder** appear on the toolbar, and the file joins the **Open** menu of
recent files. **Copy** (Ctrl+Shift+C) puts the whole guide on the clipboard as rich text with screenshots plus plain
text; the **Copy** link on a step copies its screenshot and text. Opening a project validates it first (format,
version, sizes, file names, text), so a damaged or hostile file is refused or loses only the bad parts.

Every format puts each step's **additional details directly under its screenshot**, and every format is free and
unlimited. All of them are written to a hidden temporary file first and only appear at the destination once
complete, so a cancelled or failed save never leaves a half-written file. PDFs in Western European languages use the
standard PDF fonts (nothing embedded); for any other script — Cyrillic, Greek, Chinese, Japanese, Korean and more — the
installed fonts that have those letters are embedded (only the letters used), and the text stays searchable and
copyable. Scripts that need letter shaping or right-to-left ordering (Arabic, Hebrew, Indic) show each letter but not
joined or reordered; use DOCX or HTML for those.

The Markdown is UTF-8 (no BOM), deterministic, uses only relative forward-slash links, embeds no Base64 and
needs no HTML. Steps without an image say why (screen capture off, older screenshot not kept, capture
failed, recorder busy) instead of linking to a missing file. See `docs/sample/` for a real recording made
by the end-to-end harness.

## Click highlights (added feature)

While recording, each click shows a short, restrained yellow ripple at the pointer (one ring for a click, two
for a double-click, a lettered "R"/"M" badge for right and middle clicks, an arrow for drags), and saved screenshots
carry a matching static marker on top of the green target rectangle — in the review, Markdown and MHTML alike. An
optional soft halo can follow the pointer. Live effects, the halo and saved markers are switched on and off
independently in **? → Settings... → Click highlights**, with size, colour, opacity, animation duration, a preview
and **Restore Defaults**. The live overlay never takes focus or intercepts clicks, is hidden while paused,
stopped or commenting, and is excluded from screen capture so it never appears in screenshots (this also hides it
from other screen recorders and screen sharing).

## Appearance

**? → Settings... → Appearance**: *Modern* (Windows 11-style controls) in *System* (follows the Windows light/dark
setting while running), *Light* or *Dark*, or *Classic* (the compact Windows 10-style toolbar). All settings are saved
in `%LOCALAPPDATA%\ClickTrail\settings.json`; an unreadable file is set aside as `settings.json.bad` and the defaults
are used.

## Editing before sharing

* **Title and details...** sets the guide's title, author and introduction, used by the review and every export.
* **Edit...** changes a step's description (which then also becomes its heading in exports) and its note.
* **Thumbnails** down the left: click to jump to a step, drag to reorder.
* The checkbox by each step's title leaves it out of every export (it stays in the review and in projects).
* **More...** per step: move up/down, add a note, **merge** with the next step, **split** into two, replace the
  screenshot with a picture file or a clipboard picture, revert the last image change.
* **Edit image...** opens the screenshot editor: arrow, box, ellipse, highlight, numbered circles, text callouts,
  crop, and a 2× close-up (of a chosen area or of the click). Marks scale with the screenshot size. Changes are
  previewed until **Apply**; **Revert image** restores the previous version (up to 10).
* **Find** (Ctrl+F) shows only the steps that contain a word.
* Every edit, including **Remove**, can be undone with **Undo** (Ctrl+Z) and redone (Ctrl+Y) until you leave the
  review. A removed step's screenshot stays in the local working folder until you save, so undo can bring it back;
  it is never exported.

Each step also has **Redact...** and **Remove** links. **Remove** removes the step (after confirmation) and
renumbers the remaining steps. **Redact...** opens the screenshot with three ways to hide: **Hide** (solid black,
the safe default), **Pixelate** and **Blur** (both labelled as weaker; blur is for faces and backgrounds, never for
secrets). Hiding is applied before drawing, close-ups and crops, so a close-up can never show a hidden area. It is
permanent: it asks first, deletes every earlier version of that screenshot and clears the undo history. Redacted
screenshots are labelled in the review, Markdown and MHTML. Edits mark the recording as unsaved; they are
unavailable while recording or saving.

If ClickTrail closes unexpectedly, the next start offers to recover the unsaved recording.

## Videos made from the steps

Step by step, with pictures: [tutorial, parts 4 and 5](TUTORIAL.md#part-4-turn-the-steps-into-a-video).

Save as **Video made from the steps (\*.mp4)** or **Animated GIF** (also `ClickTrail export … --format mp4|gif`).
While it is made, the title bar shows the frames done, how many there are, and about how long is left.
Each step is shown for a few seconds; the camera eases in towards the click and back out, a ripple marks the click,
the step title appears in a bar along the bottom, keyboard shortcuts appear as a badge, and steps cross-fade. Notes
become title cards. Sizes: VGA 640×480, XGA 1024×768, WXGA 1280×800, SXGA 1280×1024, HD 1280×720, Full HD,
QHD, 4K UHD and 8K UHD (8K needs the HEVC encoder); 15, 24, 30 or 60 frames per second. Screenshots are letterboxed,
never stretched. Next to an MP4: chapters (`.chapters.vtt`), captions (`.srt`) and chapter times for a video
description (`.chapters.txt`). The captions are also inside the MP4 as a subtitle track viewers can turn on, off or
resize in their player (off at first when captions are already drawn into the picture). GIFs are kept to 960 px and 10 fps and merge identical frames, so they stay small.
Encoding uses the encoder built into Windows; nothing extra is installed. Settings → **Video** has the options.

**Screen video while recording**: tick *Also record a screen video* (Settings → Video) and ClickTrail records a real
MP4 of the screen alongside the steps — the area or screen chosen on the Recording page, otherwise the screen with the
pointer — with the pointer drawn in, at the chosen size (up to 4K live) and frame rate. Pauses leave no gap.
ClickTrail's own windows are kept out of the video. In the review, **Save video** saves it with chapters, captions
and chapter times placed at the moment each step happened.

**Sound**: tick *Read each step aloud* and a voice reads each step's title and comment (shortcut names spoken in full);
a step lasts until its narration has finished, and the chapters and captions follow. *Click sounds* adds a soft
click with each ripple. Save as **Narration sound track (\*.wav)** for the sound alone. Voices: the ones installed
with Windows, or **natural voices** — a neural voice model with 31 American, British and Indian English voices that
is downloaded once (about 330 MB, Settings → Video → Download) and then speaks on this computer with no connection.

## Professional tutorial videos and playlists

ClickTrail can make finished tutorial videos ready for any video site — from a recording, from scratch, or a whole playlist —
and any AI assistant can write them for it. To start, follow the [tutorial](TUTORIAL.md) (a video from a recording,
and from a screenshot) and the [README](../README.md#make-a-video-from-one-file) (a video from one file); this
section lists everything a video can do.

* **Tutorial style** (Settings → Video → *Tutorial*): a presenter's video drafted from the recording — a title card,
  the screen framed on a background with rounded corners and a shadow, the pointer gliding to each click, a ripple
  and click sound, a smooth zoom in and out, a caption for each step, narration in a **persona**'s words, and a
  closing card. The composition is saved beside the video (`.video.json`) to change and make again.
* **Layers**: every video is a composition (schema [`clicktrail.video.v1`](schema/clicktrail.video.v1.json))
  of scenes, each with a voice-over and timed layers:
  * scene kinds: recorded **step** (screenshot), **image**, title **card**, **code** (syntax colours, line
    numbers, highlighted lines, typed in line by line with key sounds and a caret) and animated **diagram** (class,
    interface, abstract, object and note boxes appearing one by one, with inherits, implements, uses, creates,
    contains and calls arrows drawing themselves — ideal for design patterns);
  * camera **zooms** to the click or any region, eased in and out;
  * overlays: box, highlight, arrow (drawn on), spotlight, blur, text banner, call-out, click ripple, animated
    pointer, key caps (each key goes down in turn with a key sound; symbols on the caps for a PC or command-key
    keyboard; key sequences with "then"; the command's name under the keys; beside the pointer, in a corner or at
    the bottom; recent shortcuts stack up, and a check names shortcuts that come too fast to read);
  * transitions: fade, cut, slide, zoom, wipe, focus (the old scene goes soft, the new one comes into focus);
    caption bar, pill or minimal captions; a progress bar;
  * **marked titles**: `*word*` is the accent (a slanted serif in the accent colour) and `==words==` get a
    highlighter stroke that wipes in; a **stage** backdrop (a faint grid under a soft pool of light) that can drift;
  * brand: accent colour, logo, watermark; background **music** (your own file, or calm or bright music made in
    the app) that is lowered automatically under the voice;
  * **pictures** (PNG, JPEG, or **SVG** drawn sharp at the video's size, so each video can carry pictures made for
    it) that pop in and float, beside cards, diagrams and code;
  * **picture cards** (`"layout": "picture"`): a small heading, the title and its **points**, which appear one at a
    time in step with the narration (the latest bright, earlier ones dimmed), beside the scene's picture;
  * a **presenter**: your own picture, or the built-in 3D pen (`"style": "mascot"`) with arms and legs that walks
    between spots, with 40 emotions and 30 actions (waving, pointing, thinking, writing, celebrating with confetti…)
    chosen from the scene and the words, or cued scene by scene. With `"appears": "key-moments"` it pops in only
    for the welcome, the problem, reviews, a quiz and the goodbye, and stays calm (or choose per scene with
    `"showPresenter"`);
  * **UML class diagrams**: attribute and operation compartments, abstract members in italics, «interface»,
    underlined objects, notes, multiplicities, aggregation, composition and dependency, arrows to the class itself
    and side-by-side arrows;
  * **diagrams laid out for you**, written as short lines (`Order -> Payment: pays`, `Dog --|> Animal`,
    `Order: + total: decimal`): boxes placed in layers with the fewest crossings, arrows routed at right angles
    round the boxes, labels kept clear of each other, and the whole drawn as a tutor draws it: each outline traced
    by the pen and its words written in as its name is said, then each arrow drawn from end to end;
  * **sequence diagrams** from short lines (`User -> Shop: order(items)`, `Shop --> User: receipt`): participants and
    stick-figure actors with their lifelines, each message drawn across with its sentence, replies dashed, messages to
    itself, busy bars that grow with the messages, notes, and loop, alt/else, opt and par frames;
  * **state machines** (`[*] -> Idle`, `Idle -> Playing: play`): the start dot, the end ring, states with what they
    do, and a walk through them: each time the narration says a state again it lights up, and a dot runs along the
    arrow that led there;
  * **flowcharts and activity diagrams** in **swim lanes** (`lane Shop`, `In stock? -> Pack: yes`): decisions as
    diamonds, forks and joins as bars with straight lines to every branch, each lane a column with its name at the
    top;
  * **use case diagrams** (`actor Customer`, `Customer -- Place order`, `Pay ..> Check card: include`): stick-figure
    actors, ovals inside the system box, who starts a use case on the left and who answers on the right;
  * **database tables** (`Customer: id int PK`, `Customer ||--o{ Order: places`): each table's name in a band, its
    columns with PK, FK and UK badges and their types, and crow's feet for one, none or one, one or many, and none
    or many;
  * **architecture diagrams** with built-in line pictures (`database Db`, `server Web`, `queue Jobs`: user, browser,
    phone, server, service, function, database, queue, cache, storage, cloud, load balancer, gateway), and **data on
    the move**: a request and its reply run along the arrows as dots carrying their words, and each box glows as
    they reach it;
  * **zones and packages** round boxes (`zone Cloud: Web, Api`, `zone Private in Cloud: Db`,
    `package Billing: Invoice, Payment`): dashed boundaries with their names on tabs, or folders, nested, each laid
    out so that its boxes stay together and no other box comes inside;
  * **component diagrams**: components with their mark and ports, interfaces they provide (a ball on a stalk) and
    require (a socket that cups the ball), the sockets of one interface joined in one line;
  * **zoom into a box** and back out (`"inside": "Api"`, `"outOf": "Api"`): the system, then its parts, then one
    part's insides, the picture zooming into the box until it fills the frame; and **a diagram that changes**
    (`"changes": true`): the boxes glide to their places in the new version, what is gone fades away, and what is
    new is drawn;
  * a **plain editor** look for code (light page, menu, status bar) beside the dark one;
  * for people who find reading or focusing hard: **captions** of the narration burned into the picture (kept clear
    of the presenter), a **signpost** ("3 of 12 · Problem" with progress dots) and a **readable font**.
* **Voice**: the narration is spoken phrase by phrase with natural pauses (`[pause]` adds thinking time, and they add
  up), at a pace you choose, with every scene brought to the same loudness. Words can be given a spoken form
  (`"pronounce": { "UML": "U M L" }`) while captions keep the written one. **Your own voice**: record each scene
  (`scene-01.m4a`… or `narrationFile`) and it replaces the computer voice; `ClickTrail video script` lists what to
  read, and `ClickTrail video match-voice my-voice.m4a` suggests the natural voices closest to yours.
* **Templates** are reusable designs: background, colours, title layout (centred, left, split) and animation (rise,
  zoom, wipe, typewriter), caption style, transitions, and **opening, closing and section cards** with placeholders
  ({title}, {series}, {part}, {next}, {channel}…). Built in: Midnight, Studio light, Neon code, Corporate,
  Classroom, Shorts (vertical 1080 × 1920). **Make your own**: save any video you like as a template
  (`ClickTrail video template-save my-video.video.json --out my-brand`), write one as JSON, or let an assistant
  create one; they live in `%APPDATA%\ClickTrail\Templates`.
* **Personas** set how the narration is written: *Friendly teacher (Indian English)* (warm, analogies, the problem
  before the solution, real code), *Clear professional*, *Patient guide for beginners*, *Senior engineer deep dive*,
  *Quick tips*. Add your own as JSON in `%APPDATA%\ClickTrail\Personas`.
* **Formats and delivery**: one composition, made for where it is going. Presets: `long` (1920 × 1080),
  `short` (vertical 1080 × 1920), `square`, `portrait` (4:5) and `master` (4K, HEVC). On square, portrait and
  vertical frames the text and captions are larger, screens are cut to the frame around the click, and on vertical
  ones titles, captions, the watermark and the presenter stay clear of the bands and buttons video sites draw over
  them. A **short** is cut from a chapter, a run of scenes or a stretch of time, with word-by-word captions and a
  closing card pointing to the full lesson. Coding: H.264 or **HEVC** (`encoding.codec`), to a **quality**
  (`encoding.quality`, 90 unless set), so still frames stay still: no shimmer on text and window borders.
* **Ready to publish**: beside each MP4 come up to three **thumbnails** (big outlined words beside the cropped
  screen) and a sheet comparing them at list sizes, the **description** to paste (opening, links, chapters, credits,
  hashtags), and `name.publish.txt` with **checks** against video sites' limits (title length, key words in the
  first lines, chapters, hashtags), the **card and end-screen times** to copy and the **credits**. The title,
  description, key words, chapters and cover picture are also written **inside the MP4**.
* **Captions and languages**: caption **looks** (box, outline, shadow, highlighter band, bold capitals; your
  colours and size), placed at the **bottom, top or automatically** clear of what each scene points at, **emoji in
  colour**, **speaker names** when two voices speak (each in its own voice), and **sound cues** (`[music]`,
  `[click]`) for viewers who cannot hear. The narration in **other languages** becomes extra sound tracks inside the
  MP4, read by voices on this computer (natural voices for Spanish, French, Italian, Brazilian Portuguese and Hindi),
  and an **audio description** track says what is on the screen. Beside the MP4: `.srt`, styled `.vtt`, `.ttml`, a
  plain `.transcript.txt`, and each language's `.m4a` with its captions. Captions that go by **too fast to read**
  are flagged.
* **Cutting and pacing**: **J-cuts and L-cuts** (a voice starting over the picture before, or carrying on over the
  next), **freeze frames** with a call-out while the words explain, **speed-ups** that ease in and out with a small
  badge, **punch-ins** that hide a jump in the same shot, and **cuts on the beat** of the music (found by listening
  when it is your own). A **cold open** shows the best moment first, a **recap card** lists the chapters, and a
  **teaser** is cut from the chapters. Before rendering, a **check** points out pictures that stay still too long, a
  long intro, silences, stretches with nothing new, narration far from your **words-a-minute** target, long sentences,
  words with a plainer form and idioms. A **rough cut** is made from a written script, and narration you record
  yourself can be done **a sentence at a time with retakes**, keeping the clearest take.
* **Teaching code**: a **terminal** scene types each command with key sounds and prints what it printed, a few lines
  at a time, scrolling like a real console, in time with the sentences; lines in focus are marked and brought
  closer (dark or light). On a **code** scene, lines in **focus** are marked one part after another and the camera
  moves in on them, then straight on to the next part, as a person leans in to read. A **memory diagram** shows the stack and heap after each line of code, with arrows that
  leave by the side of their frame and cross no other value, null as a crossed box, and what changed flashing with an
  outline; it grows to fill the frame as code does, with the code beside it or above it, whichever is larger.
  **Static fields** get a box of their own above the stack, so a list a static field holds is seen to outlive the
  method that filled it. A
  **change to code** strikes the old lines through in orange and types the new ones in blue, marked with ✗ and ✓ so
  it never rests on colour alone. A **countdown** ring can sit on any scene while viewers think, with its own words.
  **Key terms** show with their meaning the first time they are said, and a `.glossary.txt` comes beside the video.
  On code, console, memory and diagram scenes the window makes room for a corner countdown and for key-term labels,
  so neither covers its title or its text.
* **Teaching maths**: a **maths scene** typesets formulae from the usual backslash notation (fractions, powers, roots,
  sums, integrals, limits, matrices, Greek letters, set and logic symbols) as sharp shapes, one line of working under
  another with the equals signs lined up, each line with its sentence. What a step changed is lit; a named part keeps
  its colour and its own underline on every line, moves from one line to the next, and is lit or circled as it is
  said. Proofs number their lines with their reasons. Lines can fade in, be **typed** symbol by symbol with key
  sounds, or be **written by hand** with a marker, chalk, a brush or a crayon, the tool shown in the hand, on the
  stage or on a **chalkboard** or **whiteboard**. A **duster** wipes chosen lines or the whole board (leaving faint
  smudges, chalk dust and a rubbing sound), or wipes one scene away to show the next; **smoke** drifts over the stage
  or rises as a plume from a part of it.
* **Charts**: a **chart scene** draws columns, bars, lines, areas, pies, donuts, scatter plots and histograms from
  figures in the composition or a CSV file. Bars rise in turn, lines draw themselves from left to right, slices grow
  one after another; then each value called out comes with its sentence, the rest step back and a slice pulls out.
  Series can stand side by side or stacked (with each stack's total), a trend line can be drawn in, and columns, pies
  and scatter plots can be drawn **in depth**, the camera moving slowly round them. The colours are chosen to be told
  apart by people with colour blindness too, and the checks before rendering warn of too many slices, labels that
  will not fit and colours that look alike. A chart can be **drawn by hand** (`"style": "sketch"`): its shapes are
  filled with pencil strokes over a light wash, outlined twice with a wobbly line, and its lines wobble a little; the
  strokes stay still as a bar grows, and words and call-outs stay as they are.
* **Sources**: any scene can say where its figures or its picture come from (`"source"`): one line of small print
  at the bottom ("Source: …"), with room kept for it under charts, diagrams and code, and on a dark band over a
  screenshot or a backdrop.
* **Data structures**: a **structure scene** shows an array, stack, queue or linked list, each step with its
  sentence: cells compared and lit, swaps that arc across, named arrows (low, high, i, j) that slide, items pushed,
  popped, put in and taken out, and a list reversed one arrow at a time. An array can sort itself (bubble,
  selection, insertion or quick sort), every comparison and swap shown with their counts and each item shaded once
  it is in its place; its values can be drawn as bars too. A **hash table** works out each key's hash and puts the
  key in its bucket, collisions chained or probed; a **heap** shows its tree and its array together, kept in step as
  items sift up and down; a **search tree** shows each walk down from the root, nodes gliding to their places as it
  grows, shrinks and turns, and can keep itself balanced. Each move has its working written above it. A **table**
  fills cell by cell with arrows from the cells each value comes from, and can solve the longest common subsequence,
  edit distance, Fibonacci or factorial by itself, lighting the answer's path; a **call tree** grows as calls are made,
  with the call stack beside it and each answer passed back up (remembered calls drawn dashed); **set diagrams** light
  regions such as A ∩ B; a **map** shows keys and values as pairs are put, looked up and taken out. A **graph** has its
  nodes laid out evenly (or placed), its edges directed or not, with weights; it can walk itself breadth-first or
  depth-first, find shortest paths or build a spanning tree, each step with its working, the edge being followed lit,
  distances updated in place, the queue, stack or list beside it, and the way found drawn thick at the end.
* **Plots** (`"kind": "plot"`): axes with ticks and a faint grid, or a number line, drawn on as the sentences come.
  Formulas are written as people write them (`x^2 - 3x + 2`, `2(x + 1)`, `n log2(n)`, `|x|`) and traced from left to
  right with the pen's tip showing; points pop in with their coordinates (and dashed guides to the axes); tangents grow
  out with their slope; areas fill with their size; segments and arrows draw in. On a number line, jumps arc from one
  number to another (+5) and intervals light up with open or closed ends (−1 ≤ x < 4). Growth curves (n, n log n,
  n²) can be drawn one after another to compare them.
* **Games** (`"kind": "game"`): a level built from tiles, a row of letters a line (`#` ground), that scrolls side-on
  as the view follows a sprite, with background layers that move more slowly the further back they are. Sprites are
  cut from sprite sheets into named moves (stand, walk, run, jump, fall, celebrate, hurt), each with its speed, its
  holds and whether it loops, and are directed in time with the words: walk or run to a column, jump (it comes down
  on what is there), wait, turn round, play a move, take a hit. Jumps follow gravity, a run speeds up, pickups spin
  and fly up as they are taken, a score counts up, hearts blink as they go, and steps, jumps, landings, pickups and
  hits are heard. Pixel art is grown by whole steps and placed on whole pixels, so it stays sharp. ClickTrail comes
  with sample art of its own (a runner, a blob, a gem, a heart, tiles, hills, mountains and clouds); use those or
  your own art, never another game's. A map can also be seen from above at an angle (`"view": "above"`): cells are
  diamonds drawn from the back to the front, units walk the shortest way to a cell round water, trees and rocks,
  turning to face each of eight directions, trees stand in front of the units behind them, and a building rises out
  of the ground in a puff of dust at its "build" step. Steps run in the order written; `"together": true` starts one
  with the step before it, so two sprites move at once.
* **Characters** (`"kind": "stage"`): drawn characters on a backdrop (a room, a park, or your picture), made of
  parts joined at their pivots: ClickTrail's own kid and grown-up, and two caricatures (`sample:pal` and
  `sample:boss`: a big egg-shaped head, a bean-shaped body, thin dark arms and legs, calm heavy-lidded eyes, ink lines
  thicker on the shadow side and light from one side), drawn from the front, three-quarter, side and back, or your
  own art from pictures or a layered picture file. They walk and run with each foot staying where it
  lands, turn through their views a drawing at a time, jump with a dip first and a squash as they land, reach and
  point (the elbow bends on its own), pick things up (bending down for one on the floor), pass them on and shake
  hands. They talk with mouth shapes worked out from the sounds of the words (the lips close for m, b and p), look
  at whoever is speaking, react to questions and surprises, blink, wink, raise a brow, and mix feelings; small hand
  movements land on the stressed words; a body leans on as it stops and a tie swings after it. Saved poses can be
  mirrored and used again, and clothes can change colour mid-scene. The 3D presenter's mouth takes the same shapes.
* **Flows** (`"kind": "flow"`): a small factory seen from above at an angle, for pipelines, queues and
  throughput. Items come out of the first station every few seconds, ride belts whose rollers turn, wait in a line
  in front of a busy machine (piling up when the line fills its belt), and are stacked on a pallet at the end. Each
  machine takes its own time and can have more than one worker, shown as lights that fill as they work; its tag
  gives how many it gets through. The simulation works out every item's journey: the step that cannot keep up is
  marked as the bottleneck once its queue gives it away, and a card counts what is done and how fast. A change at a
  word (another worker, a faster machine) shows the queue drain and the rate rise.
* **Layers** (`"kind": "layers"`): a thing taken apart into flat layers, seen from above at an angle: a phone under
  its glass, the layers of a program, a network's layers. It starts together in the middle, lifts apart while it
  glides aside, and points out each layer in turn (as its word is said, if you give one) with a numbered mark and a
  line to its name and a note. Layers are solid slabs with rounded corners, their sides shaded by which way they
  face, in four looks: plain (its name written on it), glass with a shine, a dark glossy screen, or a circuit board
  with its lines; blocks can stand on a layer, such as chips on a board or the parts of a layer of a program.
* **Compilations** (schema [`clicktrail.compile.v1`](schema/clicktrail.compile.v1.json)): one long video from
  chapters or scenes of other videos (a whole course, or every lesson's recap), with a title card for each part and
  chapters named with each part's id.
* **Playlists** (schema [`clicktrail.playlist.v1`](schema/clicktrail.playlist.v1.json)): many videos sharing
  a template, voice and brand. Rendering one writes `01 - Title.mp4` and so on, each with chapters, subtitles of
  the narration (`.srt`), a 1280 × 720 thumbnail, a description ready to paste with chapter times and hashtags,
  and `playlist.md`. While one video is drawn, the voice already reads the next ones. What the natural voices have read is
  kept for 30 days, so words that did not change are not read again, even after ClickTrail is updated.

Ask an AI assistant connected to ClickTrail (below) for, say, *"a playlist on design patterns in C#"*: it reads the
authoring guide, plans the videos, writes the scripts in the chosen persona with code, diagrams and recaps, and
ClickTrail renders them.

## More ways in and out

* **Open** also reads recordings saved by the old step recorder that came with Windows (`.zip` or `.mht`): steps,
  times, programs and screenshots come in as a new recording to edit and save in any format.
* **More... → Retake the screenshot** hides ClickTrail, counts down 3 seconds and captures the screen again.
* Settings → General → **Saved documents**: a PNG **logo** above the title of DOCX, PDF, web pages and Markdown, and
  **shrink screenshots wider than** a width you choose (smaller files; projects keep the originals).
* Step texts name **menu paths** ("File › Export › PDF"), the **list or tab** an item is in, and a **check box's
  state** when it was clicked; the details list them too.

## Any application

* **Web pages**: with Settings → Recording → *Note web page addresses*, each step in a web browser notes the page
  address (in the details and the JSON). The part after `?` and `#` is removed unless you choose to keep it.
* **Older desktop programs**: when a control has no accessible name, a button's or label's own caption is used (text
  boxes are never read, as their text is what you typed).
* **Remote desktops, terminal screens and drawn interfaces**: when nothing has a name, the words under the pointer are
  read from the screenshot on this computer and used as the step's name, marked "name read from the screen".

## Fits into how you work

* **Tools → Guide statistics**: duration, average and longest time per step, actions, and time spent in each program.
* **Tools → Compare with another recording**: what changed since an earlier recording of the same process — steps
  added, removed or changed (a renamed button, another choice), matched by action, element and program.
* **E-mail** (after saving) opens a new message in your mail program with the guide attached; you send it.
* Settings → **Saving**: Markdown **front matter** (YAML) and notes as `> [!NOTE]` call-outs or `!!! note` blocks for
  documentation sites and wikis; **copy every saved guide to a folder** (shared or synced); **run a command after
  saving** with `{file}` replaced by the saved file, to publish or upload with your own scripts.

## Easy to find, easy to set up

* **Ctrl+K command palette**: type part of any command's name; only commands that can run now are shown.
* **Quick tour** on first start (and in the **?** menu), a contextual **tip** above the review (dismiss for good),
  and helpful empty states.
* **Settings** has a *Find a setting* box, four short pages, and **presets** — built in (step-by-step guide, bug
  report, coding tutorial, training material, privacy first) or your own, exported and imported as `.ctpreset` files.
* **Global shortcut keys** are configurable (Settings → Recording).

## Use with AI assistants

* **Copy for AI** (review toolbar) copies a prompt-ready block: instructions from a prompt pack (write an SOP, test
  cases, a bug report, a how-to, an automation script draft, a translation — or none), the steps as text, and the
  same steps as JSON. Private information the detectors find is replaced by `[hidden]`.
* **Save as JSON** (`*.json`) and every Markdown export (`name.steps.json` next to `name.md`) write the steps in the
  documented schema [`clicktrail.steps.v1`](schema/clicktrail.steps.v1.json): kind, heading, description, note,
  times, application, window, element name/type/bounds, keys, pointer, screenshot file and what was hidden.
* **MCP server** for assistants that support the Model Context Protocol. Add this to the assistant's MCP settings:

  ```json
  { "mcpServers": { "clicktrail": { "command": "%LOCALAPPDATA%\\Programs\\ClickTrail\\ClickTrail.exe", "args": ["mcp"] } } }
  ```

  Tools: `list_recordings` (recent projects, or a folder), `get_recording` (JSON or Markdown), `search_steps`,
  `get_step_screenshot` and `read_screen_text` (the text in a screenshot, such as code). For videos:
  `get_video_guide` (the workflow, format, recipes, personas, templates and voices — read first), `list_personas`,
  `list_templates`, `save_template`, `list_voices`, `draft_video`, `check_video` (before rendering: problems, length, pace, the
  opening, plain language, spelling, private details, colours, moments when too much moves, code that cannot be
  right or does not build, and how the text reads on a phone, measured on drawn frames; `page` writes it all to one
  HTML page with a still of each moment), `rough_cut` (a first composition from a written script), `render_video`,
  `compile_video` (one video from parts of others) and `render_playlist`. Recordings
  are only read; videos are written only where the assistant asks, as .mp4 or .wav, never over a file unless told. Texts are always masked, and a screenshot is only sent after its text was
  read on this computer and nothing private was found (otherwise the assistant is told to hide it first; start with
  `--allow-unchecked-screenshots` to send screenshots on computers without text recognition).
* **Let an assistant operate the computer** (off unless you allow it): add `--allow-ui-control` to the server's
  arguments (`"args": ["mcp", "--allow-ui-control"]`). The assistant can then list windows, find interface elements
  by name, click, type, press keys, scroll, take privacy-checked screenshots, open programs, and start and stop
  ClickTrail's recorder — so it can record a demo itself and turn it into a narrated video. A red banner shows at the
  top of the screen while it is in control (it is kept out of screenshots and recordings); **move the pointer to the
  top-left corner of the screen to stop it** for the rest of the session. It never types into password fields.
* `ClickTrail index <folder>` writes an `llms.txt` listing the guides in a folder (projects, Markdown and JSON
  exports) so an assistant can find the right one.

## Command line

```
ClickTrail export <project.ctrail> [--format md|mdzip|docx|pdf|html|htmlzip|mht|txt|json|mp4|gif|wav] [--out <path>] [--overwrite]
ClickTrail video guide|personas|templates|voices
ClickTrail video draft <project.ctrail> [--persona <id>] [--voice <name>] [--out <file.json>]
ClickTrail video check <composition.json> [--out <checks.html>] [--build]
ClickTrail video render <composition.json> --out <file.mp4|file.wav> [--preset long|short|square|portrait|master]
       [--shape wide|square|portrait|vertical] [--chapter <name> | --scenes <first>-<last> | --from <time> --to <time>] [--overwrite]
ClickTrail video compile <compilation.json> --out <file.mp4> [--overwrite]
ClickTrail video playlist <playlist.json> --out <folder> [--overwrite]
ClickTrail video sheet <composition.json> --out <file.pdf> [--overwrite]
ClickTrail video practice <composition.json> --out <folder> [--overwrite]
ClickTrail video glossary <playlist.json|composition.json> --out <glossary.md> [--overwrite]
ClickTrail video template-save <composition-or-template.json> [--out <id>] [--overwrite]
ClickTrail index <folder>
ClickTrail mcp [--allow-unchecked-screenshots] [--allow-ui-control]
ClickTrail help | --version
```

Exit codes: 0 done, 1 wrong usage, 2 failed. No window opens for these commands.

A composed video is made in pieces of about 6 seconds. While it renders, `<name>.so-far.mp4` beside it holds every
finished piece with its sound and can be watched; it is removed when the video is done. Finished pieces are kept in
`%LOCALAPPDATA%\ClickTrail\Cache\Video` (tidied after 30 days or past 8 GB), so rendering again after a small change,
or after a render was stopped, draws only what is new. Every video is read back before it is saved: all its frames
there, the picture the right length, the sound as long as it was made.

Only one ClickTrail runs per user. Launching it again hands the arguments to the running copy:

```
ClickTrail <project.ctrail>                       open a project (also what a double-click does; setup registers .ctrail)
ClickTrail /start [/sc 0|1] [/maxsc <n>] [/gui 0]  start recording (screenshots on/off, how many kept, window hidden)
ClickTrail /stop [/output <file>]                  stop; save to the file (.zip = web archive in a ZIP, .md, .pdf, .docx...)
```

These are the options of the old step recorder that came with Windows, so existing scripts keep working. After a
hidden (`/gui 0`) recording is saved with `/stop /output`, ClickTrail exits, as before.

## For organisations and support

* **Policy**: registry rules under `Software\Policies\ClickTrail` can force the privacy check, add words to find,
  limit save types, turn off AI features and more — see [docs/POLICY.md](POLICY.md). Settings shows what is managed.
* **Bug-report mode** (Settings → Recording → *Program versions*) notes the version of the program each step
  happened in; the Windows build is always in the details.
* **? → Save diagnostics for support** writes a ZIP with versions, settings without personal values and the error
  logs (exception types only) — no recordings, texts, window titles or file names.
* **High contrast**: when a high-contrast theme is on, ClickTrail uses the system colours.
* **? → What's new** lists the changes in this version (shown once after an update).

## Automatic privacy checks (offline)

**Tools → Check for private information** scans the step texts and, using the text recognition built into Windows,
the words in every screenshot. It reports e-mail addresses, phone numbers, IPv4/IPv6 addresses, GUIDs, bank account
numbers (mod-97 checked) and card numbers (Luhn checked), API keys and personal access tokens, JWTs, connection-string
passwords, signed URLs, and your own words or `/patterns/`. Each finding shows a masked hint only; ticked findings
are hidden with a black box (screenshots) or `[hidden]` (texts). The same check runs before saving unless turned off,
clicked password fields are blacked out while recording, and **Replace my user name, computer name and user folder**
swaps them for placeholders. Steps record *what kind* of thing was hidden (shown in their details), never the content.
Nothing leaves the computer.

## Reliability

ClickTrail is built to keep your steps even when the computer is struggling:

* **Low memory or a nearly full disk:** recording continues; screenshots pause (and the title bar says so) because
  steps are tiny and screenshots are large. Each affected step says why it has no screenshot.
* **Overloaded machine:** if Windows drops the input hooks (it does this silently when they respond too slowly),
  a watchdog notices within seconds and reinstalls them.
* **Crashes and power loss:** every step is written to disk as it is recorded; a damaged summary file is rebuilt
  from the step log, and the next start offers the recording back.
* **Files briefly locked** by antivirus, indexing or sync tools are retried instead of failing.
* **Repeated errors** never flood you with dialogs; if they keep coming, recording stops and your steps are kept.

Details: [docs/ARCHITECTURE.md](ARCHITECTURE.md#fault-tolerance-and-resource-pressure).

## What is recorded — privacy

* Left/right/middle clicks, double-clicks (one step, not two), drags, scrolling (grouped), keyboard
  **shortcuts** (Ctrl/Alt/Win chords) and navigation/command keys (Enter, Tab, Esc, arrows, F-keys, Delete…),
  grouped when repeated, and your comments.
* **Not recorded:** typed text, passwords, clipboard contents, raw keystroke streams, values of text boxes, and
  the accessible names of password and text fields (some applications put typed text there).
  The keyboard hook reads only virtual-key codes; anything that is typing is discarded immediately.
* **Screenshots show whatever is on the screen**, including text you typed into other applications and
  other private information. Review a recording before sharing it, or set *Enable screen capture* to *No*.
* Everything stays on this computer. There is no telemetry, background recording or automatic start, and nothing
  goes over the network (the optional natural voices are downloaded once, only when you ask). Working data lives in
  `%LOCALAPPDATA%\ClickTrail\Sessions` and is deleted after a verified save when you leave the review, or when
  you discard a recording. The error log (`%LOCALAPPDATA%\ClickTrail\Logs`) contains only exception types and codes.
* Windows security boundaries are respected: windows running as administrator, UAC prompts and the lock
  screen cannot be observed or captured; such steps are missing or shown without a screenshot, with the reason.

## For developers

### Build and run

Requirements: Windows 10 1809+ or Windows 11 (x64), .NET SDK 10.0 (10.0.100 or later feature band; `global.json` rolls forward).

```bash
dotnet build ClickTrail.sln -c Release
```

```bash
dotnet run --project src/ClickTrail.App -c Release
```

The executable is `src/ClickTrail.App/bin/Release/net10.0-windows10.0.19041.0/ClickTrail.exe`. No administrator
rights are needed. A self-contained build can be produced with:

```bash
dotnet publish src/ClickTrail.App -c Release -r win-x64 --self-contained true -o artifacts/publish
```

The setup and the MSI package, written to `artifacts/installer` (the MSI needs devenv with the Installer Projects
extension; add `-NoMsi` to leave it out):

```bash
pwsh -File installer/build-installer.ps1
```

### Tests

```bash
dotnet test tests/ClickTrail.Tests
```

```bash
dotnet test tests/ClickTrail.IntegrationTests
```

Last unit run (2026-12-20, Windows 11 Pro 10.0.26300): **1,298/1,298** passed. The **Windows integration** tests last
ran on 2026-11-27 (1 monitor, 1920×1080 at 100%), when **17/17** passed. The end-to-end harness `tools/Run-EndToEndDemo.ps1` (which drives the
real mouse and keyboard) last completed before the rename to ClickTrail. Details and the
checks that remain pending are in [docs/VERIFICATION.md](VERIFICATION.md).

### Documentation

* [docs/TUTORIAL.md](TUTORIAL.md) — one task from recording to a guide and a video, with pictures
* [docs/POLICY.md](POLICY.md) — rules administrators can set for everyone
* [docs/ARCHITECTURE.md](ARCHITECTURE.md) — layers, recording pipeline, state machine, coordinate spaces, persistence
* [docs/VERIFICATION.md](VERIFICATION.md) — test results, manual checklist, known limitations
* [docs/DEPENDENCIES.md](DEPENDENCIES.md) — pinned packages and licences
* [docs/ROADMAP.md](ROADMAP.md) — every planned feature and how far each has come
