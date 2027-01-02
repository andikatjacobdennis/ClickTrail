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
* Videos: [Videos made from the steps](#videos-made-from-the-steps) · [The video editor](#the-video-editor) ·
  [Tutorial videos and playlists](#professional-tutorial-videos-and-playlists)
* [More ways in and out](#more-ways-in-and-out) · [Any application](#any-application) ·
  [Fits into how you work](#fits-into-how-you-work) · [Easy to find, easy to set up](#easy-to-find-easy-to-set-up) ·
  [Keyboard, screen reader and large text](#keyboard-screen-reader-and-large-text) ·
  [The language of the windows](#the-language-of-the-windows)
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
| Save many guides, or one in several formats | **Tools → Save several guides**: add them, tick the formats, **Save**. Or `ClickTrail export guides --format docx,pdf --folder out`. |
| Make a video from the steps | **Save** → **Video made from the steps (\*.mp4)**. For narration and a presenter: **? → Settings... → Video → Tutorial**. See the [tutorial, part 4](TUTORIAL.md#part-4-turn-the-steps-into-a-video). |
| Change a video and make it again | **Videos** (Ctrl+E), then open the `.video.json` saved beside it. See [the video editor](#the-video-editor). Or edit the file by hand: [tutorial, part 5](TUTORIAL.md#part-5-make-the-video-better). |
| Start a new video | **Videos** (Ctrl+E), then a look, a ready-made scene, or a script you wrote. |
| Make a video from screenshots I already have | An `image` scene with a pointer. See the [tutorial, part 6](TUTORIAL.md#part-6-make-a-video-from-a-screenshot-you-already-have). |
| Make a video with code, diagrams or charts | Write one video file. See the [README](../README.md#make-a-video-from-one-file) and `ClickTrail video guide`. |
| Make a vertical short | `ClickTrail video render my.video.json --out short.mp4 --preset short` |
| Keep a video under a size, to send it | **Settings → Video → Largest file**, or `ClickTrail video render my.video.json --out small.mp4 --megabytes 25` |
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

**Without installing.** `ClickTrail-Portable-<version>-x64.zip` holds the same program to unpack anywhere, also on a
stick. Settings, recordings, drafts, templates and voices then stay in the folder `Data` beside `ClickTrail.exe`, and
nothing is kept in your Windows profile. The file `portable.txt` beside the program makes the difference. To update,
close ClickTrail and unpack the new version over the old one. A portable copy can run beside an installed one. The text
helper's key belongs to one Windows user on one computer, so enter it again on another. In a folder that cannot be
written to, ClickTrail says so and uses your profile.

ClickTrail is free and open source, under the MIT licence. Its text is in `LICENSE.txt` in the program folder, and
`THIRD-PARTY-NOTICES.txt` beside it names the parts that others made, with their licences.

For IT departments:

```bash
ClickTrail-Setup-2.2.3-x64.exe --silent --dir "D:\Apps\ClickTrail" --no-desktop-shortcut
```

```bash
"%LOCALAPPDATA%\Programs\ClickTrail\Uninstall ClickTrail.exe" --uninstall --silent
```

Exit codes: 0 success, 1 cancelled, 2 failed, 3 ClickTrail is running. Setup writes a log to `%TEMP%\ClickTrail-Setup.log`.
Uninstall removes only the files setup installed (listed in `install-manifest.txt`) and never touches your recordings
unless you tick *Also delete my settings and unsaved recordings*.

The MSI package, for the user who runs it:

```bash
msiexec /i ClickTrail-2.2.3-x64.msi /qn /l*v install.log
```

```bash
msiexec /x ClickTrail-2.2.3-x64.msi /qn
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
| Video editor | **Videos** | Ctrl+E |
| Start or resume / pause / stop, from any program | — | Ctrl+Alt+F9 / F10 / F11 |
| Comment / screenshot now, from any program | tray menu, **Pill** | Ctrl+Alt+F12 / F8 |
| All keys, and changing them | **Help** → **Keyboard shortcuts** | Ctrl+/ |

These are the usual keys. To change one, open the list with Ctrl+/, select the key and press the new one: Esc leaves it,
Backspace takes it away, and a key that another command has is taken from there when you press it once more. Any command can
get a key, also one that has none. The video editor has a list of its own (Ctrl+/ there), where a letter alone can be a key.
Keys are kept in your settings; presets never carry them.

While recording, a tray icon shows the state (red recording, amber paused) and has a menu; **Pill** shrinks the
recorder to a floating bar that is left out of screenshots. Settings → **Recording** chooses what to record (everything,
one program, an area or one screen; screenshots are cropped to match), a 3-2-1 countdown, step and time limits that
stop by themselves, programs that are never recorded, programs blacked out in every picture, global shortcuts and
pausing when the computer is locked or asks for permission. The toolbar position and the last save folder and type are
remembered.

No program can record the system's permission prompt ("Do you want to allow this app to make changes?"), the lock screen
or a protected password entry. While one of them is shown, recording waits. It goes on by itself afterwards, and after a
permission prompt a step says that one was answered, so that readers of the guide expect it. After you locked the
computer, recording stays paused until you select **Resume Record**.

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
| Wiki text with its pictures in a folder (*.wiki) | `name/name.wiki` and the pictures it names, to paste and upload into a wiki page |
| Automation draft (*.ps1) | a PowerShell script that does the steps by itself, for you or an assistant to finish |
| ClickTrail project, to edit later (*.ctrail) | a ZIP with `project.json` and the screenshots; **Open** (Ctrl+O) brings it back into the review |

After saving, **Open file** and **Show in folder** appear on the toolbar, and the file joins the **Open** menu of
recent files. **Copy** (Ctrl+Shift+C) puts the whole guide on the clipboard as rich text with screenshots plus plain
text; the **Copy** link on a step copies its screenshot and text. Opening a project validates it first (format,
version, sizes, file names, text), so a damaged or hostile file is refused or loses only the bad parts.

**How documents look.** Settings → **Saving** → **Document template** chooses the look of DOCX, PDF and web pages:

| Template | What it gives |
|---|---|
| Plain | the title, when and where it was recorded, and each step with its picture and details |
| Work instruction | a cover page, a list of the steps with page numbers, the title on top of each page, and author, date and page number at the bottom |
| Handout | each picture beside its words, for fewer pages |
| Checklist | a box to tick before each step, with small pictures, for work done with the paper in hand |
| Report | letters with serifs, a cover page, a list of the steps, and all details |

Every choice can be changed on that page, and your brand's colours added: one for titles and marks, one for headings (a
colour that is too light to read on paper gets a darker shade for words). In the lines at the top and bottom of each
page, `{title}`, `{author}`, `{date}`, `{page}` and `{pages}` are filled in, and `|` parts what stands left, in the
middle and right. **Keep as...** saves your choices as a template of your own, a small file ending in `.look.json` that
colleagues add with **Add...**. In a web page these lines appear when it is printed, in browsers that can do that.
In a PDF a step always stands on one page with its picture; pictures become up to a fifth smaller where one step more
fits on the page that way.

**Wiki text** is for wikis that have no import of their own. Paste the text into a new page and upload the pictures:
their names begin with the guide's name, because many wikis keep all files in one place. Settings → Saving says which
kind of text your wiki reads: headings written `== Heading ==`, or `h2. Heading`. Names from the recorded programs are
written so that the wiki shows them as they are, and never as a link, a template or a table.

An **automation draft** says what each step would do, and does nothing until it is started with `-Run`. Steps in programs find
windows and elements by their recorded names, through the accessibility interface of Windows. Steps in web pages (when page addresses were recorded) go to a WebDriver
server, the program that drives a browser for tests; start it first. What was typed is in the draft when you
[chose to keep it](#keep-what-you-type-and-what-terminals-show); otherwise each text field has a line marked `TODO`, and a
password always has one. It is a draft: read every step, and try it on test data first.

Every format puts each step's **additional details directly under its screenshot**, and every format is free and
unlimited. All of them are written to a hidden temporary file first and only appear at the destination once
complete, so a cancelled or failed save never leaves a half-written file. PDFs in Western European languages use the
standard PDF fonts (nothing embedded); for any other script — Cyrillic, Greek, Chinese, Japanese, Korean and more — the
installed fonts that have those letters are embedded (only the letters used), and the text stays searchable and
copyable. Letters that join or change with their neighbours (Arabic, the scripts of India, Khmer, Burmese and others)
look as they do on the screen. A guide [put into a language](#rewrite-and-translate-with-a-language-model-optional) that
is written from right to left has its pages mirrored; in any other guide a paragraph in Arabic or Hebrew stands on the
right by itself, in PDFs, web pages and DOCX documents. A step's sentence ends with the full stop of its script, such
as "。".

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
* **Steps you need again and again**, such as signing in, are kept once in the **step library**. **More... → Keep in the
  step library** under a step asks for a name and which steps (such as `2-5`), and keeps them with their screenshots as
  they are then. **More... → Put in steps from the library** (also in the **Tools** menu) shows what is kept: tick the
  steps you need, choose where they go, and put them in. Ctrl+Z takes them out again. Steps can also come from any other
  guide. The library is a folder of ordinary projects, so each can be opened and changed; **Other folder...** uses a folder
  that a team shares. What is changed in the library later does not change guides made before.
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

* **Another image editor**: **More… → Open the screenshot in another program** opens a copy in your own image editor
  (Settings → General → *Image editor*; empty means the one your system uses). When you save it there, the review takes
  the new picture over at once; *Revert image* puts the one before back. Hiding something in ClickTrail ends this for
  that screenshot, because the other program's copy still shows it.
* **A new picture with the old marks**: when you replace, paste or retake a screenshot, ClickTrail asks whether the marks,
  hidden areas, crop, close-up and the place of the click go onto the new picture too. It can do that for a picture of
  the same shape, in any size.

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

**A file that must not be too large** (Settings → Video → *Largest file*): write how many megabytes the video may take, such
as 25 for a mail. A video that would be larger is made once more, as well as fits, and ClickTrail says what it came to.
Leave the box empty for no limit.

**Screen video while recording**: tick *Also record a screen video while recording steps* (Settings → **Screen video**)
and ClickTrail records a real MP4 beside the steps: the screen with the pointer, or the screen, the area or the program
chosen on the Recording page. Pauses, and the time in which you write a comment, leave no gap. ClickTrail's own windows
are kept out of it. In the review, **Save video** saves it with chapters, captions and chapter times placed at the moment
each step happened.

* **One program only**: when *One program only* is chosen on the Recording page, the video holds that program's windows
  alone, with its menus and dialogs, also when other windows lie over them. A window that is moved is followed. One that
  changes its size is fitted into the size it had at the start. While it is minimised or closed, the video keeps its last
  picture, and the recording bar says so. Older systems that cannot do this record the window's place on the screen
  instead, and say so too.
* **The mouse pointer** (Settings → Screen video) is *In the picture*, *Kept apart, to change it afterwards*, or *Not
  shown*. Kept apart, its way, its looks, its presses and the shortcuts of the steps are written beside the video (never
  typed text), and the video has the size of what is recorded, dot for dot, without bars (up to 4096 × 2304).
* In the review, **Edit video** makes a video from the recording that you can change in the video editor (see
  [Professional tutorial videos](#professional-tutorial-videos-and-playlists)).
* **Your microphone and the computer's sound**: each is recorded in a file of its own while the screen video runs, and
  pauses with it. The sound can be everything the computer plays, or only what the recorded program plays. They stay in
  step with the video, also over hours. The settings say what an hour takes on the disk. All of it is off until you tick
  it. When you record a call, tell the others first.
* **A camera** can be recorded beside the screen, in a video of its own, in VGA, HD or Full HD. It stays on, with its
  light, until the recording ends; nothing is kept from a pause.
* **What is being recorded is always shown**: the recording bar and the small bar have a symbol for the screen, the
  microphone, the sound and the camera, with how loud it is. When nothing is heard from the microphone for some seconds,
  they say so: it may be muted. A hidden recording (`/gui 0`) records neither sound nor a camera.
* **Save sound** in the review saves the sounds and the camera's video, each as a file of its own.
* **Quality** (Settings → Video) is *Small file*, *Balanced* or *Sharp text, larger file*, for videos made from the steps
  and for the screen video. The page tells about what a minute takes with the size and frame rate you chose.
* **After a crash**, all that was recorded until then can still be used: the steps, the screen video, the sounds and the
  camera. ClickTrail offers the recording the next time it starts. The last seconds are missing: about one, up to three
  when the computer was busy, and some more when the power failed. A video is there from its first 3 to 5 seconds on.
* **When something fails on the way**, such as a full disk, a camera that is unplugged or a video encoder that does not answer
  any more, ClickTrail says so and keeps what was recorded until then. The steps are still recorded, and **Stop** always
  ends the recording.

**Sound**: tick *Read each step aloud* and a voice reads each step's title and comment (shortcut names spoken in full);
a step lasts until its narration has finished, and the chapters and captions follow. *Click sounds* adds a soft
click with each ripple. Save as **Narration sound track (\*.wav)** for the sound alone. Voices: the ones installed
with Windows, or **natural voices** — a neural voice model with 31 American, British and Indian English voices that
is downloaded once (about 330 MB, Settings → Video → Download) and then speaks on this computer with no connection.
What you say yourself while you record can be [written down](#speech-to-text) as text and captions.

## The video editor

**Videos** on the toolbar (Ctrl+E, or `ClickTrail /edit lesson.video.json`) opens the editor in a window of its own.
It works on the same `.video.json` file that this guide describes below, so you can use the editor, a text editor and
an assistant on one video, in any order. Your comments and the layout of the file stay as they are.

* **Start page.** A new video, a video you had open, a look to start with (seven, plus your own templates), or a
  ready-made scene. **From a script...** makes a first draft from a text file: a line that starts with `#` opens a
  chapter, and each paragraph becomes a scene. You can also drop a file on the window.
* **Scenes** (Ctrl+1). A picture of every scene. Drag one to another place. A double-click opens its fields: title,
  what is said, length, chapter, and a note for yourself. **S** splits the scene where the playhead is, at the end of
  a sentence; **Ctrl+J** joins it with the next one.
* **Words** (Ctrl+2). Everything that is said, as text. Click a word to go there. Drag over words and press Delete:
  they go from the text and from your own recording, and the video gets shorter. **Find filler words** (Ctrl+T) lists
  every "um", "you know" and long pause; untick what you want to keep. **Write down** puts what your recorded voice says
  here as text ([speech to text](#speech-to-text)).
* **Checks** (Ctrl+3, F7). Everything `video check` looks for: pace, time to read, colours, spelling, private details
  and more. Click a line to go to its scene and moment.
* **Gallery** (Ctrl+4). Ready-made scenes: opening, code walk, quiz, class diagram, sorting, chart and many more. A
  click puts one after the selected scene.
* **History** (Ctrl+5). Every change since you opened the video: click one to go back to it, or forward again. Below
  it are the versions you saved before.
* **Videos** (Ctrl+6). **Make video** (Ctrl+M) puts the video on a list, and you go on working. Videos are made one
  after another, each as it was when you put it there. You can pause the list and change its order. When ClickTrail
  closes before the end, what was waiting goes on the next time you open the editor.
* **Timeline.** Scenes, words, the sound wave of the voice, steps, elements, overlays, sounds, music and markers, each
  on a track. Drag a thing to move it and its end to change its length. What you drag jumps to words, cuts, markers
  and the playhead when it is near (hold Shift to stop that). When it lands on a word it stays tied to that word, also
  after you change the text. Drag a word of your own recording to where you hear it, and what waits for the word moves
  too. Four more tools trim the way film editors do: ripple (B), roll (N), slip (Y) and slide (U). **M** puts a named
  marker at the playhead.
* **Movement** (Ctrl+7). Every key of the scene's elements in rows, with a graph of a value and of its speed. Drag a
  key, or its end. In the picture, drag an element to put it somewhere else; it stops at the middle of the frame and
  beside other elements. **Shift+R** records your hand: drag the element while the video plays, and its way becomes
  its movement.
* **Draw an animation** (Ctrl+Shift+D). Draw by hand over the scene, one drawing after another, with a mouse or a pen. The
  drawings before and after are seen faintly, in orange and blue, to draw against (**O** turns them off). **D** makes a copy
  to change a little, **N** an empty one, and **A** shows a drawing once more at the end, for a blink or the way back.
  Each drawing stays for two pictures of the video, or three for a calmer look; **+** and **−** hold one longer or
  shorter. **P** is the pen, **E** the eraser (also the right mouse button), **F** fills an area with colour, even when its
  lines do not quite meet, **I** takes a colour, and **M** moves what is drawn. Space plays the film. **Put it into the
  video** (Ctrl+Enter) saves it in a folder beside the video, "lesson drawings", and shows it from the moment where you
  were. To go on with a drawing, double-click it on the timeline. It is then saved as a new file, so undo in the video
  brings the old one back; delete files that no video uses yourself.
* **Film your face** (Ctrl+Shift+F). A drawn character on a stage, or the 3D presenter, does what your face does: its head
  turns, tilts and nods, its eyes shut, its brows rise and its mouth opens. Choose the scene, then look into the camera for
  a moment, with your eyes open and your mouth closed, so that ClickTrail learns your face. From then on the character
  follows you at once. **R** counts from three, plays the scene and films you, with the words of the scene to read along.
  The film ends with the scene (for the presenter, with the video) or when you press **R** again; Esc throws it away. Watch
  it with Space, and film it again as often as you like. **Put it into the video** (Ctrl+Enter) saves the film in a folder
  beside the video, "lesson faces", and the character follows it from then on.
  * Untick **The mouth follows too** when a voice speaks that is not yours: the mouth then moves with that voice.
  * When the character does not move as you do, sit nearer, put more light on your face, and press **L** to have your face
    learnt again.
  * The camera is on, with its light, as long as this page is open. What it sees stays on this computer, and a film that you
    do not put into the video is deleted.
  * So far it has been tried with drawn faces only, so make a short film first.
* **Settings** (Ctrl+9). Every setting of the scene, of what you selected, and of the whole video, each with one line
  about what it does. **As text** (Ctrl+8) shows the scene as it is written in the file.
* **Your own voice.** **R** shows the scene's words in large letters and records you. The bar tells whether you are
  too loud. Each take is kept beside the video; the last one is used, and Ctrl+R goes to another.
* **Tidy what you recorded.** The recording itself is never changed: the video only leaves parts out.
  * In **Words** (Ctrl+2), choose words and press Delete to take them out.
  * **Edit → Look for filler words and long pauses** (Ctrl+T) finds "um", "you know" and long pauses. `ClickTrail video tidy` does the same.
  * A steady noise, such as a fan, goes with `voice.denoise` (0 to 1), and `voice.gate` makes the pauses between words quiet. Both are
    in Settings (Ctrl+9), under the whole video.
  * When a word lights up at the wrong moment, `wordTimes` of the scene sets when it is said:
    `"wordTimes": [{ "word": "crash", "at": 3.4 }]`. Captions, and everything that waits for that word, follow. The time
    goes with its word: also when you put its spelling right, take other words out, split or join scenes, or move a cut.
    The checks name every word that something waits for and that the narration does not say.
  * Recordings are numbered like the scenes (`scene-03.m4a`). When you move a scene in the editor, its recording goes with it: the scene then
    notes the old number as `recordedAs`, and no file is renamed.
* **Preview.** Space plays. J, K and L play backwards, stop and play forwards, faster with each press; with Shift,
  slowly. The arrow keys go picture by picture. I and O mark a part to play, repeat (Ctrl+L) or take out
  (Shift+Delete). The preview is small and quick; choose **Sharp** or **As the video** to look closely.
* **Symbols** (Ctrl+E in the editor). Greek letters, arrows, operators and logic signs, found by name.
* **Another language** (File → In another language). Every text of the video in one list, to write in another language
  [by hand or with the text helper](#rewrite-and-translate-with-a-language-model-optional).
* **Nothing gets lost.** What you type is kept every few seconds. If ClickTrail or the computer stops, the start page
  offers it again. When another program changes the file, the editor takes the change over, or asks when you changed
  something too.
* **Files written by hand.** When a video, playlist, drawing or words file cannot be read, ClickTrail names the line, the
  setting and what is expected there, for example `Line 6: "seconds" (scene 2) must be a number, not "four"`. A setting that
  is there twice is named too.
* **Keys.** Everything can be done without the mouse. Ctrl+/ shows all keys, and Ctrl+K finds any command by name.

### Speech to text

ClickTrail can write down what is said in your recordings: a screen that you talked over, your own voice for a scene, a
video you have, or any sound file. The words become the text of the scenes and their captions, each word at the moment at
which it is said.

* **Get it once.** Settings → Video → *Speech to text* → **Download** (466 MB). After that it works on this computer without
  a connection, and no sound leaves it. It needs about 1.5 GB of free memory while it works. **Remove** on the same page
  frees the disk space again.
* **Languages.** English, German, French, Spanish, Portuguese, Italian, Dutch, Polish, Czech, Slovak, Slovenian, Croatian,
  Bulgarian, Ukrainian, Russian, Romanian, Hungarian, Greek, Danish, Swedish, Finnish, Estonian, Latvian, Lithuanian and
  Maltese. It finds out by itself which one is spoken. Hindi is not among them.
* **New videos** made with **Edit video** or **From a video...** get what you said as their text, and their scenes end where a
  sentence ends. When you give a text of your own (`video import --text`), it stays, and its words get the times at which
  they are said.
* **In the editor**, *Voice → Write down what is said* does the same for the scenes that are there. A scene without a text gets
  one. A scene with a text keeps it, its words get their times, and a sentence that is said but missing is put in. When
  something else is said than the text, ClickTrail asks before it takes the text away. Afterwards one undo brings all of it back.
* **Read it through.** Names and rare words are often heard wrongly. Correct them in the text: the words keep their times.
* **The text and the picture go together.** When you delete words of a recorded screen in **Words**, that moment goes from the
  picture and the sound too. When you cut a part of the recording away, its words leave the text. After you made a scene
  longer, *Write down what is said* adds the words that are new.
* **A part recorded again** keeps its text when the same is said again. Otherwise it is written down anew.
* **As a file.** `ClickTrail video transcribe talk.m4a --out talk.srt` saves what is said as captions (.srt or .vtt), as text
  (.txt) or with the time of each word (.json). Without `--out` it is shown.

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
    keyboard; key sequences with "then"; the command's name under the keys, written by you (`"command"`) or known from
    the kind of program (`"program": "code-editor"`); beside the pointer, in a corner or at the bottom; recent shortcuts
    stack up, and a check names shortcuts that come too fast to read);
  * transitions: fade, cut, slide, zoom, wipe, focus (the old scene goes soft, the new one comes into focus), dissolve (one
    scene goes into the other in patches), page (it turns over like the page of a book), ripple (a ring runs out from the last
    click) and more;
    caption bar, pill or minimal captions; a progress bar;
  * **marked titles**: `*word*` is the accent (a slanted serif in the accent colour) and `==words==` get a
    highlighter stroke that wipes in; a **stage** backdrop (a faint grid under a soft pool of light) that can drift;
  * brand: accent colour, logo and watermark. Both keep their place: when they are in one corner, the watermark stands
    above the logo, or under it at the top, and keys, countdowns, key terms, captions, the chapter's name and the
    camera's picture stand beside, above or under them; background **music** (your own file, or calm or bright music
    made in the app) that is lowered automatically under the voice;
  * **pictures** (PNG, JPEG, or **SVG** drawn sharp at the video's size, so each video can carry pictures made for
    it) that pop in and float, beside cards, diagrams and code;
  * **picture cards** (`"layout": "picture"`): a small heading, the title and its **points**, which appear one at a
    time in step with the narration (the latest bright, earlier ones dimmed), beside the scene's picture;
  * a **presenter**: your own picture, or the built-in 3D pen (`"style": "mascot"`) with arms and legs that walks
    between spots, with 40 emotions and 30 actions (waving, pointing, thinking, writing, celebrating with confetti…)
    chosen from the scene and from each sentence as it is heard, or cued scene by scene. It stands in the corner you
    choose, such as `"corner": "bottom-right"`; at the right, the pen points to the left. If you choose none, the pen
    stands at the bottom left and a picture at the bottom right. A name or a logo in the same corner keeps its place:
    the presenter stands above or below it. At the top left it stands under the sign with the chapter's name. In an
    upright video `bottom-right` becomes `bottom-left`, because video sites put their buttons there. What a scene
    asks for itself, such as `"action": "point-right"` or `"x": 0.3`, is done as it is written. With
    `"appears": "key-moments"` the presenter pops in only for the welcome, the problem, reviews, a quiz and the
    goodbye, and stays calm (or choose per scene with `"showPresenter"`);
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
  up; `[pause 1.5]` lasts 1.5 seconds, with every voice), at a pace you choose, with every scene brought to the same
  loudness. A sentence can begin with a command in small letters ("ren gives a file a new name."): there is a pause before it
  as before every other one. A voice can be named short: `"Heart"` is enough for `"Heart (natural, American, female)"`. When a voice you
  name is not on your computer, the check and the render say so and say what reads instead. Words can be given a spoken form
  (`"pronounce": { "UML": "U M L" }`) while captions keep the written one. With a natural voice, captions, typed commands
  and everything that waits for a word come when the voice says it, also where a number, an address or a sign
  (`10.20.56.38`, `2>&1`) takes much longer to say than to write. **Your own voice**: record each scene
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
  `short` (vertical 1080 × 1920), `square`, `portrait` (4:5), `master` (4K, HEVC) and `email` (at most 720 on the short
  side and 18 MB). On square, portrait and
  vertical frames the text and captions are larger, screens are cut to the frame around the click, and on vertical
  ones titles, captions, the watermark and the presenter stay clear of the bands and buttons video sites draw over
  them. A **short** is cut from a chapter, a run of scenes or a stretch of time, with word-by-word captions and a
  closing card pointing to the full lesson. Coding: H.264 or **HEVC** (`encoding.codec`), to a **quality**
  (`encoding.quality`, 90 unless set), so still frames stay still: no shimmer on text and window borders. The graphics
  card's own video encoder is used where there is one: the picture is as good as the system's encoder makes it, in a
  smaller file. Should a graphics card's videos show faults, `"encoder": "software"` leaves it out.
* **A file of a wanted size** (`"encoding": { "megabytes": 25 }`, `--megabytes 25`, or *Largest file* in Settings → Video). The
  video is made at its usual quality first. When that fits, nothing changes. When it is too large, a few parts are tried
  at lower qualities, and every part is coded once more with the quality that lets the whole fit. This takes about two to
  two and a half times as long. The result says what the video came to ("17.4 MB of the 18 MB allowed"). The quality is
  never put so low that small text smears; when even that does not fit, the video is saved all the same and the result
  says how large it is and what would help: a smaller picture, fewer frames a second, or a shorter video. In a playlist,
  put it in `"defaults"` for every lesson.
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
  On a card, `"countdown": 5` shows one large ring beside the points, or a small one in the corner of a question.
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
* **Elements** (`"elements"` on any scene): labels, speech bubbles, badges, chips, frosted panels, about 90 icons, numbers
  that count up, clocks, meters, shapes and paths that draw themselves, pictures in a browser, laptop or phone, two
  pictures compared with a line that slides over them, a name at the bottom, stickers and your logo. Each comes in and
  leaves at a word of the narration. One can stay with another, follow what moves in a clip, move with the voice or the
  music, repeat in a row, a ring or a grid, and leave a trail. *Ready-made shots* (`"shot"`) make a title reveal, a
  feature list, a big number, a quote, a checklist or two things side by side from a few words.
* **Movement**: 17 ways to come in (whole, by line, by word or by letter), moves with eases and springs, a camera for the
  scene (moves, a slow push, depth, a hand-held feel, jolts), named moments to time things by, a short hold on a strong
  word, and scene changes from any side and in seven shapes. `"style": "calm"`, `"lively"` or `"plain"` sets a whole
  video's feel in one word.
* **Effects**: 33 effects on what is beneath (blurs, a lens that can follow the pointer, dimming, black and white, frosted
  glass, heat, ripples, grain, old film with dust and scratches, an old tape and television, glitches, light flares and
  streaks, a pencil drawing and more). Most have settings, and every setting can move; a mask keeps an effect to a part. Also
  letters and blocks that fall and come to rest on each other, ropes and flags in the wind, masks in any shape or in the shape
  of another element, and nine ways to blend. `video effects --out sheet.png` draws them all on one scene, with their settings.
* **Weather, sparks and fire** (an element of type `particles`): rain, snow, fog, dust, sparks, embers, a fire, bubbles,
  sparkles and confetti, with their size, amount, direction and speed. `"of": "title"` lets embers rise from the letters of a
  title, or sparks fly off a word or a shape. The amount can go up and down, so rain can begin and stop. They are the same on
  every render, and darker on a light page, where white snow would not be seen.
* **Colour**: a `look` can bring up the shadows, bring down bright parts, tint, follow curves for brightness, red, green and
  blue, change one colour and leave the rest (a blue made teal), or turn black and white with a choice of how bright each
  colour becomes, and a brown or blue tint. `"fix": { "match": "other.png" }` gives a picture the colours of another, so
  screenshots from two machines sit well together. `"key": "dark"` makes black clear, so sparks filmed on black lie over a
  scene; `"bright"` does the same with white paper.
* **Light on words**: `"accentGlow": 1` on a scene, or on `canvas` for the whole video, puts a soft light round the accent
  words of its title; `"how": "glow"` lights a phrase while it is said.
* **Clips**: a video clip can play inside a scene, in slow motion with the pictures between made up, backward, in a loop or
  back and forth, over the whole frame, with its own sound. A label can follow something that moves in it. A tilted photo
  or a screen photographed at an angle is set straight by its corners.
* **Sound**: marks in the narration say a word with weight, slower, faster, softer or after a pause; code in it is read as a
  person reads code; a quiet room tone keeps silences from being dead; camera moves, labels and steps can be heard softly;
  each chapter can have its own style of music, in stereo.
* **Bits** (`"kind": "bits"`): a number in binary, hexadecimal and decimal as its bits flip, shift and are worked out with
  AND, OR and XOR a column at a time, also with a sign (two's complement); or letters in any script with their numbers, their
  UTF-8 bytes and their bits.
* **Working on a video's file**: a copy of the composition is kept each time it is checked or rendered after a change, so
  two versions can be compared scene by scene and an earlier one brought back. Words can be found across a folder of videos
  and replaced in one; scenes copied, moved, joined and split; a video collected in one folder with all its files, and
  files that moved found again. A contact sheet shows every scene on one picture; frames can be saved as pictures, clear
  where nothing is drawn. Scenes kept in one file can be used in many videos. A render checks that the disk has room and
  that no drawing went wrong, and says which scene took longest.
* **Pipelines** (`"kind": "pipeline"`): stages and their jobs as boxes that fill while they run, with the time each took and
  a clock for the whole. You say how long each job takes and which one fails; what runs side by side, what waits, what is
  skipped and the total are worked out. A gate opens when someone says yes, and a failed job can be put right and run again.
  With only the pipeline's file, its stages and jobs are read from it and each block is lit as its stage runs; what cannot be
  read or decided (a condition, a part kept in another file) is told. **Releases** go through test, staging and live as lanes,
  wait at each gate, and when a problem shows the earlier release comes back.
* **Services** (`"kind": "services"`): the parts of a system as boxes with icons, laid out from the links between them, each
  with a dot and a word for its health that change as the story goes. A request can be followed through every service it
  touches while a bar for each call grows below: solid while it works itself, pale while it waits, and the slowest is named
  at the end. A service that is down sends an error back. With costs, the sum of what is running stands beside the boxes and
  follows each box and copy that is added or taken away.
* **Containers and copies** (also `"services"`): an image built layer by layer from the lines of its file, with sizes and
  times, then started as running boxes with their ports. After a change to a line only the layers from there on are built
  again, and a port that is taken keeps a container from starting. Or copies of a service come and go as the load on a small
  chart rises and falls: how many run is worked out from the load and what one copy can carry, and the chart shows where
  they are too few.
* **Dashboards** (`"kind": "dashboard"`): tiles (a number, how much it has changed, a small line) and line, bar and ring charts
  made from your numbers and laid out for you. Steps let the lines go on, change numbers, call a value out (the highest, the
  lowest, the last or any other) or keep one thing bright. A limit is a dashed line with its name; where a line passes it,
  when the alert comes and when all is well again are worked out from the numbers.
* **Secrets** (`"secrets": ["DB_PASSWORD"]`, on a video or a scene): passwords, keys and tokens show their name and dots in code,
  consoles, tables, settings and labels, also inside an address or encoded. Give the value too (`{ "DB_PASSWORD": "…" }`) and
  it is found wherever it stands; the voice says its name instead. Nothing made from the video holds the value; the video's
  own file does if you write it there. What stands in a screenshot is blurred as before.
* **Code in an editor** (`"kind": "editor"`): a code window that works as a real one does. Files are **tabs**, the
  one being talked about in front; a long file scrolls to the line in focus, with a small **map** of where you are in
  it, and parts not being taught **fold** to one "…" line. Lines are typed in (with a planned slip, if you ask for
  one), changed line by line, or picked from a **list of suggestions**. A mistake gets a red wavy line and its
  message, and the fix is typed over it. A name in the code is **underlined** when the narration says it.
* **A debugger's view** of the same window (`"debug": true`): breakpoints, an arrow on the line that runs, each value
  shown at the end of its line, and panels with the **values**, the **output** and the **calls** that are open. An
  arrow jumps from a call to the method it runs, in any file, and back with what it returns; an **error travels up the
  calls** until something catches it. What simple lines give is worked out from the code, so a value, an output or a
  handler that does not fit it is told before rendering.
* **Classes beside their code**: the class diagram next to the window, in short lines or read from the code itself (C#,
  Java, TypeScript and languages like them), each class lit while its code is shown, and changing with it in a
  **refactoring**. Arrows over the code show **which class uses which**, thicker the more often, before and after a
  change. **One call, two classes** puts the same call before two classes, and their two results side by side.
* **Tests and reviews** in the editor: a **list of tests** that fills with ticks and crosses, **test first** in three
  marked steps (failing, passing, tidied up), a bar beside the **lines the tests ran** and a mark on those they never
  did, **review comments** beside their lines, answered one at a time, and **who last changed each line**, with the
  date.
* **Infrastructure written as code** in the editor: each resource appears beside the file as its block is read, with
  arrows to what it needs. Blocks and needs are read from the file, or written in the scene.
* **A design rule as a heading** (`"rule": "A class has one job"`) over the wrong and the right way of a code scene,
  and on the cheat sheet; and a **soft light** around the marked lines of code (`"codeGlow": true`, for one scene or
  the whole video; the lively style brings it).
* **Objects that nothing uses** go by themselves in a memory scene (`"fadeUnused": true`): which ones is worked out
  from what points to what, so two that only point to each other go too, and one a static field holds stays. Each is
  marked "unused" for a moment, then fades.
* **A request through the layers** of a program (`"request"` in a layers scene): what is asked goes down beside the
  stack, each layer lit as it stops there, to the layer that answers (a cache in the middle, say), and the answer
  comes back up the same way.
* **Beside each video**: a description to paste (chapters, what viewers need, links for each chapter, a test with the time of
  each answer), a **comment to pin**, and a sheet of what to check before it is public: thumbnail size, title length,
  captions, chapters from 0:00. On request: **titles** and first lines within the video sites' lengths, the stretches that
  would make good **short clips** (and the clips), a **short copy for revision**, and what changed since the last
  render, scene by scene.
* **An article, slides and pictures** from a video: `video article` writes a web page and Markdown with headings from the
  chapters, the code, stills at the key moments and the key terms; `video slides` a PDF with a slide for each scene, with
  what is said under it if you like; `video picture` one diagram, formula or drawing as SVG or PNG, sharp at any size.
* **A page that plays the video** (`"player": true`): chapters, a transcript to search and click, captions, the video's
  questions as buttons, and **places to press** on the picture. It asks nothing of any web site, so it works from a folder;
  `"scorm": true` packs it for a learning system, which is told the score.
* **A playlist as a course** (`"course"`): a card in each video says where it sits ("Video 4 of 12") and what you know so far;
  terms of earlier videos are asked again after 1, 3, 7 and 15 videos; chapters can end with a question and say how
  hard they are; exercises get harder step by step, the first one worked through. The playlist gets a **course page**, a
  **map** of what builds on what, **flashcards** to print, a **test**, the common mistakes gathered, a glossary with how to
  say each term, and a page to print when it is finished.
* **Other languages**: `video words` gathers everything viewers read or hear in one file, `video translate` puts the
  translations in, as a video of its own or as one more sound track with captions, title, description and chapters. What
  is timed to a word follows the translated one. The words ClickTrail adds itself ("By the end you can") are among
  them, and translations are kept when the video changes.
* **For viewers who cannot see, hear or follow so easily**: a **signer** beside the picture, never over it; drawings and
  formulas **said in words** on a sound track of their own; a sound track with the **voice slower**, for people learning the language;
  **captions that are easy to read** (`"easyCaptions"`), with maths and code written so that they read right; and copies in
  **high contrast** (without grain, light flares and other effects that only dress the picture) or with a slower voice, made
  with the same render (`"copies"`).
* **Length and pace for a lesson's level**: with `"level": "Beginner"`, the check says when a lesson is long for its viewers
  and where it is best split, when the voice goes too fast for them, and when too many new terms come at once.
* **History** (`"kind": "history"`): version control, drawn from what its commands really do. Write them as they are
  typed (`git switch -c menu`, `git merge menu`); each is typed on a line, then the commits, the branches' lanes, the
  tags and "you are here" move. Commit, branch, merge, rebase, cherry-pick, revert, reset, stash and tag are worked
  out, conflicts and refusals too, and a command that cannot be run is told before rendering. With **files** the three
  places are seen (working files, staged, committed), a card for each file moving from one to the next.
* **Your copy and the remote one** stand side by side in a history scene: a push, a fetch or a pull carries the commits
  across, `"other"` is a commit someone else sends, and a push that is behind is rejected, as it would be. Commits have
  short ids that stay the same, or names of your own (`"ids": "C"`: C1, C2). `"repository": "C:\\work\\shop"` draws the
  history of a **real one** (up to 40 commits, read and never changed), and steps then show what a command would do.
* **Everyday screens of version control**, each a view of a history scene: a **merge conflict**, both sides tinted and
  named, then the result in their place; **one file at each of its commits**, the changed lines marked with + and −
  (written by you, or read from a repository); a **pull request** with its change, comments, answers, checks and merge;
  a **commit message** typed over its template, its letters counted; and a folder tree with the **ignored files**
  greyed out, each with the rule that ignores it.
* **Tables of data** (`"kind": "table"`): give the columns (`"id: int key"`, `"customer_id: int -> customers.id"`) and up to
  8 rows. `steps` add, change and delete rows in colour with a sign beside each, sort them (each row moves to its place), and
  mark columns, rows and cells; or type an `INSERT`, `UPDATE` or `DELETE` that does its work. Missing (`null`), empty (`""`)
  and zero look different. Cells under a name in `secrets` are dots, and nothing is worked out from them.
* **Queries** (`"query": "SELECT …"` in a table scene): ClickTrail works the query out from your rows, with `JOIN`, `WHERE`,
  `GROUP BY`, `HAVING`, `ORDER BY` and `LIMIT`. The rows it uses light up and the result fills in; `"explain": "clauses"`
  lights each clause as it is said while the rows change, and `"explain": "plan"` shows the steps with their rows and costs.
  What it does not know, or what databases do differently, it says instead of guessing.
* **Joins, indexes and normal forms**: `"join"` draws lines between matching rows and compares each kind of join; `"index"`
  walks down the tree beside the table and counts what is read, against reading every row; `"split"` takes a wide table apart
  from what decides what, with the repeated cells marked.
* **Documents, data files and cleaning**: `"documents"` shows nested boxes beside the same data as tables; `"file"` opens
  comma-separated or JSON data as a table with the kind of each column; `"clean"` shows each step before and after, with the
  changed cells marked and counted. `"costs"` is a table of operations in Big-O notation, coloured by how fast each grows.
* **Long outputs and logs in a terminal scene**: `"keep": ["1-2", "state", "-1"]` on a step (line numbers, or words that are
  in a line) folds its output to the lines that matter once it is printed, with "… 40 lines" for the others. A step
  `{ "filter": "error" }` types the word into a bar: it is marked in the lines that have it, the others go, and the bar counts
  them ("3 of 48 lines"). The next command, or `{ "filter": "" }`, brings all the lines back.
* **Computers and networks** (`"kind": "network"`): a message goes from computer to computer along the fastest way,
  which is worked out from the delays of the links. Opened, it shows its headers as nested boxes with their real sizes;
  at every router the link addresses are new and the hop count is one less, and the answer comes back the same way.
  With `"layers": true` the same message is wrapped on its way down through the layers and unwrapped on the way up.
* **Web requests** (`"network": { "requests": [...] }`): requests and answers as cards with their method, address,
  headers and body. You give the number of the status; its name, its colour and its meaning in plain words are known,
  a number that does not exist is a mistake, and so is a body where there can be none, or a length that is not right.
* **What a connection costs** (`"network": { "connection": {...} }`): opening it, making it secure and asking on a ladder,
  with the round trips added up; or several requests over a new connection each, over one that is kept, or all at once.
  `lookup` looks a name up step by step, with what is kept for next time and until when. `lost` loses packets or their
  answers: the sender waits, sends them again, and the time that costs is worked out.
* **Threads, locks and deadlocks** (`"kind": "lanes"`): threads as lanes on a timeline, each with its steps ("read count",
  "add 1", "write count", "lock key"). Who gets a lock and who waits is worked out, and so is the moment two threads
  clash: the change that is written over is shown in the value itself. Threads that wait for each other for ever are found
  and drawn as a circle. With `"fixed": true` the mended threads run next: a lock round the value, or one order for all.
* **Code that waits** (`"lanes": { "code": [...], "takes": {...} }`): the calls as lanes beside the code, each `await`
  marked with how long it waits. The code itself is read: what starts at once, what only starts when it is waited for.
  `then` holds the same code written another way, and the two are compared: 5 s one after another, 3 s together.
* **Taking turns** (`"lanes": { "processes": [...] }`): processes on one or more cores, first come first served, shortest
  first, shortest rest first, in turns with a time slice, or by priority; waiting and turnaround times and their averages
  in a table, and several rules compared. `queue` shows producers and consumers with a queue of a given size between
  them, which fills and empties, and who has to wait for room or for something to do.
* **Transactions** (`"lanes": { "transactions": {...} }`): two or three users on one table at the same time, each with
  their steps in a box that is kept or undone as a whole. From the isolation level it is worked out what everyone reads,
  who waits and who is refused; dirty reads, reads that change, phantoms and lost updates are pointed out as they happen.
* **Memory pages** (`"kind": "cache"`, `"cache": { "frames": 3, "asks": [7, 0, 1, 2, 0] }`): the page table, memory with
  its frames, and the disk. A page that is missing is brought in, and when memory is full it is worked out which one goes:
  first in first out, least recently used, or the best possible. Give several rules to compare how often each one misses.
  With `"size": 4096` the asks are addresses, and each is taken apart into its page and the place in it.
* **Caches** (`"cache": { "lines": 4, "block": 4, "asks": [0, 1, 4, 16, 0] }`): each address with the block and the set it
  belongs to, found or fetched, with the time that takes, the time in all and the average. `ways` says in how many lines
  a block may stand. With a `grid` and `"walk": ["rows", "columns"]` a table of values is read both ways through the
  same cache: row by row 26 ns on average, column by column 101 ns.
* **Chemistry** (`"kind": "chemistry"`): one picture in each scene, from the notation you would type. **Formulae**
  (`"formula": "CuSO4.5H2O"`, `[Cu(NH3)4]^2+`) are shown part by part, with the molar mass worked out if you ask
  (`"mass": true`). **Reactions** (`"equation": "CH4 + O2 -> CO2 + H2O"`; `<=>` goes both ways, `^` a gas, `v` a solid,
  `->[Fe][450 °C]` conditions) are balanced one number at a time with `"balance": true`, atoms and charges counted on
  both sides in a table. An element that does not exist, a charge written wrongly or a reaction that does not balance is
  told before anything is drawn, with the balanced one. In any maths, write `\ce{H2SO4}`.
* **Atoms and electrons** in a chemistry scene: `"atom": "Na"` fills the shells electron by electron, `"bond": "NaCl"` or
  `"H2O"` draws the dot-and-cross diagram (electrons that go over, or are shared), `"orbitals": "Fe"` fills the boxes in
  order with arrows up and down (chromium, copper and the other exceptions are right), and `"table": true` is the
  **periodic table**: light `"group 17"`, `"period 3"` or `"noble gas"`, or open an element's card with its number, mass
  and electrons.
* **Molecules** in a chemistry scene: `"structure": "ethanol"`, or on one line, `"CC(=O)O"`. Hydrogens are added, rings
  are regular, and nothing lies on anything else; `^` and `_` make wedges and dashed bonds. `"groups": ["hydroxyl"]` (or
  `"all"`) lights and names the groups. For a **mechanism** write each arrow from where the electrons are to where they go
  (`"O1 -> C1"`, `"C1-Br1 -> Br1"`): curly arrows are drawn as by a pen, and what comes of them, with its charges, is
  worked out and drawn beside them.
* **In the lab** (a chemistry scene): `"lab": "distillation"` builds a set-up piece by piece with its names and shows it at
  work; also reflux, titration, gas over water, gas syringe, heating and filtration. `"contents"` says what the vessels
  hold. Or put up to six pieces side by side (`"lab": "beaker, burette, condenser"`).
* **Amounts and energy** in a chemistry scene: `"amounts": { "given": ["2.4 g Mg"], "find": "g MgO", "equation": "2Mg + O2
  -> 2MgO" }` works from grams, volumes or concentrations to the answer, line by line with the units, and finds which
  substance runs out. `"energy"` draws the curve of a reaction to scale: the activation energy, the energy given out or
  taken in, and the lower peak with a catalyst.
* **The voice says formulae as chemists do**: "H two O", "sulfate two minus", "two H two plus O two gives two H two O".
  It does so in the narration of videos with chemistry scenes, in maths and between backticks; `"pronounce"` under
  `"voice"` changes how one is said.
* **Truth tables and logic gates** (`"kind": "logic"`): write an expression, "A and (B or not C)", in words or in signs, and
  nothing else. The truth table is filled row by row, with a column for each part of the expression, and the same expression
  is drawn as gates whose wires light as the values of the row go through them. `with` compares it with a second one: are the
  two the same, and in which rows are they not? A step goes one row on, to a row you name or to the end.
* **Geometry** (`"kind": "geometry"`): points, lines, angles, circles and polygons, a line of text for each step: "A (0, 0);
  B (6, 0); C (2, 4); triangle A B C", then "M = midpoint of A B". You only place the first points. Midpoints, perpendiculars,
  bisectors, tangents, crossings and every length, angle, area and radius are worked out, with marks for right angles and
  equal lengths. What cannot be, such as two circles that do not meet, is said before the video is made.
* **Automata** (`"kind": "automaton"`): a machine of states that reads an input one symbol at a time. Write its moves ("even
  -1-> odd"), the states that accept, and the input. The state it is in and the way it takes are lit, and at the end it
  accepts or refuses. A machine with choices is in several states at once, and a symbol without a way is refused. The states
  find their own places.
* **Drawn by hand**: `"write": "chalk"` (or `"pen"`, `"brush"`, `"crayon"`), with `"board": "chalkboard"` or `"whiteboard"` if
  you like, also draws diagrams, geometry, automata and truth tables: lines that are not quite straight, words in handwriting
  with each letter a little different, the tool where it works, and dust that falls from the chalk. The same `write` on an
  arrow, a box, a highlight, a text, a callout or a draw overlay draws that one by hand over a picture. With the voice's
  `effects` on, you hear the tap and scratch of the chalk or the marker.
* **Drawings that move** (`"type": "drawing"` on the elements layer): a film drawn by hand, frame by frame, over any scene. Draw
  it in [the video editor](#the-video-editor), or write simple ones as lines of points or SVG paths. `hold` says how many
  pictures of the video each drawing stays for, `play` whether the film goes once, round and round or to and fro, and `enter`
  "draw" draws the first one line by line before it starts to move. Lines follow how hard a pen was pressed. Drawings can
  be moved, turned, shaded and hidden like every other element.
* **Text behind a subject**: a card with `"layout": "behind"`, a picture and a box round what stands in front in it
  (`"subject": [0.3, 0.15, 0.4, 0.85]`) puts the title between the two; its place is found so that every word can still be
  read. `"behind": "subject"` does it for any text element, `"behind": "photo"` with a picture element that has a subject.
  `keep` and `drop` name places that were cut wrongly, `soft` is for hair and fur, `shadow` lets it throw one, and `mask`
  takes a black and white picture instead. The cut is made on this computer, and `video check` says when it is doubtful.
* **Letters filled with a picture or a clip**: `"titleFill": "waves.mp4"` on a card (or on the canvas, for every card) and
  `"textFill": "sunset.jpg"` on a text element show it through the letters, with every way of coming in. `play` says which
  part of a clip, `x`, `y` and `zoom` which part of the picture, and `drift` moves it slowly. Where it is as dark or as light as
  what is behind the letters, it is made just light or dark enough to be read.
* **Filmed clips put right**: `"repair": "steady clean even"` on a clip makes a shaky shot calm (`stand`: as still as on a
  stand), takes out grain without smearing what moves, and evens light that jumps. `"lens"` makes lines straight that a wide
  lens has bent, from a number or from lines you say are straight. The check says how much is cut off at the edges, and what
  changes nothing. All is worked out once for each clip and kept; the first look takes about as long as the clip.
* **Something painted out, another sky**: `"remove": [0.42, 0.5, 0.12, 0.2]` in `"repair"` takes a thing out of a clip and
  follows it as it moves; what is behind it comes from the moments at which that is seen, and is filled in where it never
  is. `"sky": "sunset.jpg"` (or a clip, or colours from top to bottom) puts another sky in: it moves as the camera turns, and
  the rest takes on some of its light. `keep` and `drop` put right what was taken wrongly for sky, or not.
* **Text on a wall, a sign or a screen in a clip**: mark the surface once with its four corners,
  `"track": { "on": "street", "at": 1.5, "corners": [[0.41, 0.2], [0.63, 0.24], [0.63, 0.47], [0.41, 0.45]] }`, and a text, a shape,
  a picture or another clip lies flat on it as the camera moves: turned, tilted, nearer and farther. It is hidden while the
  surface is covered or outside the picture, and the check says when, and where it was last seen.
* **A drawn character moved by your own face**: `"face": "me.mp4"` on a character of a stage or on the 3D presenter lets it do
  what you do in a film of yourself, such as the camera's film saved from a recording: its head moves, turns, tilts and nods,
  its eyes shut, its brows rise and its mouth opens. `only` names what follows (`["head", "eyes"]`), `strength` makes it more
  or less, and `from` and `start` say which part and when. All of it is worked out on this computer; nothing is sent away. Try
  it with a short film first: so far it has been tested with drawn faces only. **Film your face** in the
  [video editor](#the-video-editor) makes such a film, and shows the character while you move.
* **A board that fills up**: `"sameBoard": true` on a maths scene leaves the working of the scene before on the board, a little
  quieter, and goes on under it, in columns when there is much of it, until a wipe clears the board. Notes, numbers and the
  title are in the same handwriting (`"handwriting": false` prints them). The check says when the working has become too small.
* **Formulae in any words**: `$x^2$` in a title, a point, a caption, the label of a diagram, a chart or an element, or a comment
  of code is set as a formula in its line; a price such as $5 stays a price. Caption files, transcripts and the voice have it in
  plain words, "x squared". You can change those words: `say` on a line of maths, `\say{…}` inside a formula, or
  `voice.pronounce` for a sign or a whole formula.
* **Numbers the way your viewers write them**: digit groups, the decimal mark and units after a narrow space follow the video's
  language, or `canvas.numbers`, everywhere ClickTrail writes or works out a number. The check says when a video mixes two ways.
* **Nothing over anything else**: the check also finds boxes of a diagram that overlap, labels on labels or on boxes, lines that
  run through a box, and words on other words in every drawn scene, and says what to do about each.
* **3D scenes** (`"kind": "solid"`): shapes in soft light on a ground that fades into the background: cube, box, sphere,
  half-ball, cylinder, cone, prism, pyramid, torus, tube, plane, arrow and the regular solids, each with its size, colour,
  place, turn and label. Everything is fitted into the picture by itself. In steps they `turn`, `move`, `shift`, `scale`,
  come and go, change colour or are `lit`, and the camera goes round (`"circle": 40`), up (`"rise"`) or nearer
  (`"push": 1.5`), all with the words. Labels point at places on a shape (`"place": "top front"`), stay readable and keep
  apart as it turns.
* **Measures on 3D shapes**: a label with `"of": "height"` (or `width`, `radius`, `slant`…) draws the line it measures and
  works out its length; `"hidden": true` shows the edges at the back, dashed. On a round shape these lines stay at the side,
  where they are seen best, while the camera goes round.
* **Cut open and unfolded**: `"cut": "quarter"` (or `front`, `right`, `left`, `top`) opens a shape, with the cut as a flat
  face and its layers from `"inside": [{ "size": 0.6, "label": "mantle" }]`; one layer can be `lit`. `"unfold": "cube"` opens
  a box, prism, pyramid, regular solid, cylinder or cone into its flat net, and `"fold"` closes it again.
* **Surfaces** (`"surface": { "f": "x^2 - y^2" }`): the graph of z = f(x, y) with its grid, coloured by height with a scale
  beside it, or in one colour and half clear. `"slice": { "x": 1 }` cuts it at x, y or z and draws the curve there; a new
  number slides the cut along. Points on it need only their x and y.
* **Vectors, lines and planes** (`"axes"`): vectors from the origin or from any place (with `"parts": true` the steps along
  the axes), points, lines, and planes written as `"x + 2y - z = 1"`, by a place and a direction, or through three places.
  `"meet": ["E", "F"]` works out where two planes, a line and a plane, or two lines meet, draws it and writes it down.
* **Volumes of revolution** (`"revolve": { "f": "sqrt(x)", "from": 0, "to": 4 }`): a curve is turned round the x or y axis
  (`"sweep": 360`) into a solid, cut into discs (`"discs": 8`, with their volume), and `"volume": true` works out the exact
  volume with its integral: 8π ≈ 25.13.
* **Crystals** (`"lattice": { "cell": "salt", "cells": 2 }`): simple, body- and face-centred, diamond, salt, cesium and
  hexagonal cells, with small balls and bonds or balls that touch; `"layers": 2` builds them up layer by layer.
* **Molecules in 3D** (`"molecule": { "of": "water" }`): about 25 known ones with their measured angles and lengths, or your
  own atoms and bonds, whose shape is worked out. As balls and sticks or `"style": "filled"`, in the usual colours, turning
  slowly; `"angle": ["H1", "O", "H2"]` measures an angle, two atoms their distance.
* **Systems in 3D**: `server`, `rack`, `disk`, `cloud` and `building` are blocks like other shapes; `links` join them, with
  arrows and names, and `"send": "web-data"` lets something run along a link.
* **Looks, materials and light in 3D**: `"look"` is drawing, realistic, flat, clay, blueprint or sketch; `"material"` metal,
  glass, water, plastic, rubber, wood, stone, paper or cloth, with its own `shine` and `rough`. Metal mirrors what is round
  it, and glass and water bend what is behind them. The `light` has a side, colour, strength and size (0: hard shadows) and
  can change in a step, with up to three more `lights`; `"ground"` is shadow, mirror, grid or none. The camera's `lens` is
  wide or close, and `focus` with `blur` keeps one thing sharp. Labels are drawn on top and always stay sharp.
* **People in 3D scenes** (`"characters": { "ann": { }, "tom": { "rig": "sample:kid" } }` in a scene of the kind `solid`):
  a grown person and a child of ClickTrail's own, with `hair`, `colours`, `size` and a `label`, or a model of yours with a
  skeleton and a skin (.glb, .gltf), whose joints are known by their usual names or named by hand (`joints`). The steps say
  what they do: `{ "who": "tom", "do": "walk", "to": "door" }`, run, turn, jump, sit, stand, nod, wave, clap, point, hold,
  give, put, say and more; poses by name (`"do": "pose", "pose": "think"`) and your own. The guide's page `characters-3d`
  has them all.
* **Hands and feet that find their place in 3D**: `"do": "reach"` with a `point` or the name of a shape, a `hand` or a
  `foot`: the whole body helps, bends its knees or goes on its toes, and its weight stays over its feet; `"elbow": "down"`
  and `"knee": "out"` point them. Fingers curl round what is held (`"do": "hold", "prop": "cup"`), and a hand laid on a rail
  stays there while the body moves. What is too far, too high or too large to hold is told before the video is made.
* **Walks that fit the scene in 3D**: a walk or a run takes as many steps as the way and the time need, through places
  (`through`), into a stop, and the feet stand still on the ground. What is said, nodded, waved or looked at goes on top of
  the walk (`"together": true`). A step that would be too fast is told, with how long it takes.
* **Faces in 3D**: feelings (`"do": "feel", "feel": "happy"`, or mixed: `"mix": { "happy": 0.6, "surprised": 0.4 }`), eyes
  that meet on a point, lids that follow them, brows, and a mouth with lips, teeth and a tongue that moves with the voice
  (`"do": "say"`) or by hand (`"mouth": "o"`, `"shapes": { "smile": 0.7 }`).
* **Recorded movements** (`"do": "motion", "file": "dance.bvh"`): a .bvh file, or a movement inside a .glb, is put on a
  character of other proportions, made calm where the recording trembles, and its feet stay where they stand. `to`,
  `seconds` and `speed` fit it to the scene, and `"sample:dance"` needs no file. `ClickTrail video model person.glb` lists
  the joints and the movements of a model.
* **Cloth, hair, wings and a dog in 3D**: `"wears": ["cape"]` (scarf, skirt, wings) and a `ponytail` or `pigtails` hang by
  their weight and swing with what one does; `"swings"` does so with the joints of your own model. `"rig": "sample:dog"`
  walks, trots, sits, lies down and wags its tail. `"do": "fall"` is worked out by weight; then one rolls over, sits up and
  stands. `"soft": 0.6` makes a cube, a ball or a ring give like jelly: it swings on when it stops, and flattens where it
  lands.
* **Two people together in 3D**: `"do": "shake-hands"`, `"dance"` (a slow waltz; with a child hand in hand) and `"lift"` (a
  grown one lifts a child and sets it down), each with a `target`. They go to each other first, and their hands meet.
* **Pictures of 3D scenes**: `video picture` saves one as PNG with a clear background, or lets it go round for ever in a short
  loop: `--loop 6 --out water.png` (a PNG that moves) or `water.gif`. Graphs go a little to and fro, so that their numbers
  stay readable.
* **3D models from files** (`"shape": "model", "file": "house.gltf"`): .gltf, .glb, .obj (with its .mtl), .stl and .ply. A
  model is put on the ground, as large as its `size` says, with its own colours and pictures. Its parts keep their names: a
  step lights, moves, paints or hides the `"roof"`, a label points at it, and `"explode": { "house": 1 }` takes the parts
  apart. `ClickTrail video model house.gltf` lists the parts, sizes, triangles and pictures (`--up y` or `--up z` says which
  way is up in the file). A model whose triangles are compressed is refused with a message: save it without compression.
* **Pictures and patterns on 3D shapes**: `"texture": "wall.jpg"` wraps a PNG or JPEG round a shape; `"tile": [4, 2]` or
  `"size": 0.5` repeats it. `"texture": "wood"` (marble, noise, stripes, checks, brick or grid) is worked out by the
  computer, with your own `colors`, `size`, `turn` and `soft`. `"bump": "heights.png"` or `"normal": "ways.png"` gives a
  flat face grain, scratches or tiles that catch the light, as strong as `strength` says.
* **Light from all round in 3D**: `"around": "studio"`, `"window"` or `"evening"`, or a wide picture of a room or the sky of
  your own (.hdr, .png, .jpg; with `turn` and `strength`), lights the shapes from all sides, and shiny ones mirror it. It is
  only light: the picture itself is not shown behind the scene.
* **More looks for 3D**: `"look": "cartoon"` draws few shades and dark outlines. `"glow": 1` lets a shape shine, with a soft
  glow round it; `"material": "frosted"` is glass that blurs what is behind it; `"ripples": 1` moves the top of water;
  `"material": "hologram"` is seen through, with lines that go up slowly. `"build": "house"` lets a bright line run up and
  build a shape, and `"set": { "ball": { "glow": 2 } }` changes such a number in a step.
* **Titles with depth** (`"shape": "text", "text": "Binary Search"`): words as a 3D shape from any font on the computer,
  with their depth (`"size": [1, 0.3]`), edges (`bevel`), material, light and shadow. `"letters": "one by one"` lets them
  come one after another; a step can light one word (`"word 2"`), turn the title or take its letters apart.
* **Your own shader files** (.hlsl): on a 3D shape (`"shader": "lava.hlsl"`), over the whole picture (an element of type
  `adjust` with the effect `shader`), or as the change to the next scene (`"transition": "shader"` with
  `"transitionShader"`). The values at the top of the file are set in the composition, and steps and motions change them.
  Each file is tried before rendering: a mistake is told with its line and in plain words, a loop that never ends is stopped
  and named, and one that is too slow says how slow. The guide's page `shaders` has a file that works, to begin with.
* **3D without special graphics**: the computer's own graphics draw 3D scenes. Where they cannot, the processor draws nearly
  the same picture, only slower; when even that fails, the scenes are drawn plainly, without shadows, and the render notes
  say so.
* **Recorded screens** (scenes of kind `footage`): a scene shows a stretch of a recorded video where a step or image scene
  shows a still picture. Zooms, boxes, arrows, spotlights, blurs, call-outs, keys, frames, backgrounds, freezes, faster parts,
  captions and transitions all work on it. `screenRecordings` names the recording once: the screen's video, the pointer's way,
  the microphone, the computer's sound, one program's sound and the camera, each in a file of its own. All of them stay in
  step with the picture. `cuts` leaves parts out. A scene can be split, joined and shortened in the editor like any other.
* **A video from a recording in one step**: **Edit video** in the review (or `ClickTrail video from-recording`) makes a video
  with a scene for each step, or one for steps that lie close together: titles and chapters from the steps, your recorded
  voice with [what you said as captions](#speech-to-text) (or the steps read aloud), zooms, waiting left out, typing made faster,
  private text covered. It opens in the video editor, where all of it can be changed. The files are copied beside the video,
  so the recording can be deleted; you are told how large they are.
* **Save video draws what was kept apart**: when the pointer, the sounds or the camera were recorded in files of their own,
  **Save video** in the review draws and mixes them in, and shows how far it is. A plain screen video is copied, as before.
* **The pointer afterwards** (`pointer`, when it was recorded apart): its size (a little larger than on the screen), its look (as
  recorded, arrow, hand, cross, beam or pen), its colour, a soft disc behind it, rings at presses that tell left, right, double
  and held presses apart; hidden always, while it rests, or while text is typed. Its way is smoothed and small tremble is taken
  out, but at each press it is exactly where it was, and it is never late.
* **Zooms from the presses**: the picture moves in on what was pressed, with room round it. Things that are large already get no
  zoom, near presses share one, and there is never more movement than is calm. They are plain `zooms` you can change. In an
  upright or square video the picture goes along with the pointer, slowly, and rests at each press. *Work out zooms and cuts for
  the scene* in the editor (`ClickTrail video tighten`) makes them for scenes that have none.
* **Waiting left out, typing made faster**: idle stretches at the start, at the end and in between are found from the pointer, the
  keys, the steps and the picture itself (nothing changes on the screen), and cut; long typing plays faster, with a small badge.
  Never while the recorded voice speaks. They are plain `cuts` and `speedUps`. While the picture plays faster nothing that was
  recorded is heard.
* **Private text covered in moving pictures** (`ClickTrail video hide`, *Cover private places in recorded screens* in the
  editor): the text is read each time the picture changes. E-mail addresses, keys, card numbers, password boxes and words you
  name are covered from a little before they show until a little after, also while they scroll. The covers are overlays you can
  change; they stay on the text when scenes are split or cut anew. ClickTrail says what it found, which moments it could not
  read, and, in the check, which scenes show a part that was not looked through. It can miss something: look through the whole
  video before you publish it.
* **The camera's picture** (`webcam`): a round bubble or a card in a corner, beside the screen, over the whole frame, or off; it can
  change from scene to scene and within one. A bubble goes to another corner before the pointer or a press comes under it. It
  usually stands at the bottom right; when a presenter stands there, it goes to the bottom left, unless you choose its corner. Its
  background can be blurred or taken out by comparing with a picture of the empty room (or some seconds of the video with nobody
  in it). For that the camera must stand still and the light must stay the same.
* **A magnifier** (`magnifier` overlay) shows a place of the screen larger, over the place or beside it, or follows the pointer. It
  works on step, image and footage scenes.
* **A part recorded again** (`ClickTrail video retake`, *Put a new recording in the scene...* in the editor): a new recording or
  .mp4 takes the place of one scene's, with its own pointer, sound, zooms and covers. With `--guide` the guide's step changes
  too.
* **A video you have already** (`ClickTrail video import`, *From a video...* in the editor): it is parted where the picture
  changes or the voice pauses, with chapters, its own sound, and captions from [what is said in it](#speech-to-text) or from a
  text you give (a line that starts with `# ` names a chapter, which begins a scene of its own). Anything can then be added to it.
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
* Settings → **Saving**: a PNG **logo** above the title of DOCX, PDF, web pages and Markdown.
* **Smaller files**, on the same page. Projects always keep the original pictures.
  * Pictures **no wider than** a width you choose.
  * Pictures as **JPEG**, with a quality: smaller, but letters and thin lines get a little less sharp.
  * Pictures as **WebP** in web pages, web archives, Markdown and wiki pages: every point stays exactly as it was, and the
    picture takes well under half the room (ten real screenshots together took 38 % of their size as PNG). Every current web
    browser shows them. DOCX and PDF keep PNG, or JPEG when you chose that too.
* Step texts name **menu paths** ("File › Export › PDF"), the **list or tab** an item is in, and a **check box's
  state** when it was clicked; the details list them too.

## Any application

* **Web pages**: with Settings → Recording → *Note web page addresses*, each step in a web browser notes the page
  address (in the details and the JSON). The part after `?` and `#` is removed unless you choose to keep it.
* **Older desktop programs**: when a control has no accessible name, a button's or label's own caption is used (a text
  box's own text is never taken for its name, as it is what you typed).
* **Java programs**: many business programs draw their windows with Java's own toolkits. They tell what their buttons,
  menus, lists, trees and table cells are called only through the *Java Access Bridge*, which comes with Java and is off at
  first. Turn it on once with `jabswitch -enable` (the file is in Java's `bin` folder) and start the program again. From then
  on its controls are named like those of other programs. While the bridge is off, the details of a step in such a program say
  so. Of a text field only the label is read, never what stands in it.
* **Business programs that answer scripts**: the desktop clients of some large business systems draw their screens
  themselves, and tell only a script what is on them. Turn on Settings → Recording → *Ask business programs for names*,
  and a step names the button, check box, tab or field as it is called on the screen, gives the row and column in a table,
  and notes the **transaction** with its program and screen in the details and the JSON. Scripts must be allowed in the
  client's own settings and by its server; when they are not, the details of a step say so. The client may show a notice
  that a script wants to use it: that comes when a recording begins. ClickTrail only reads. It never asks for what stands
  in a field, and it does not wait for a client that is busy with its server: such a step is named in the usual way.
* **What shortcuts do**: a step says "Ctrl+S to save", not only "Ctrl+S". ClickTrail knows the usual shortcuts and those
  of well-known browsers, code editors and office programs. Keys that belong together, such as `Ctrl+K, Ctrl+C`, become
  one step. A key with a sign has the one that is printed on your keyboard: `Ctrl+#` on a German one where a US one has
  `Ctrl+/`. Settings → Recording → *Say what shortcuts do* turns this off.
* **Your own names** (Tools → *Names for programs*, or the link on the Recording page of Settings): say what the
  shortcuts of a program do (`F6 = book the order`) and what its controls are called (`Text1 = Customer number`). When
  you do not know a control's id, tick *Write each control's id into the step's details* and record a few clicks.
  Recordings use the names from then on, and so can the open guide (Undo takes them out again). *Into a file* and
  *From a file* share them with your team.
* **Tables**: *Name the cells of tables by row and column* in the same window writes "row 3, column Amount" and leaves
  out what stands in the cell. When an old program does not say where its cells are, the rows and headings are found on
  the screenshot; if that goes wrong, give their measures in pixels.
* **Remote desktops, terminal screens and drawn interfaces**: when nothing has a name, the words under the pointer are
  read from the screenshot on this computer and used as the step's name, marked "name read from the screen".

### Keep what you type, and what terminals show

A guide can say "Type 'Contoso' in Name", and can hold the code or the terminal screen as text that readers copy.
Both are **off** until you tick them: Settings → Recording → *Keep as text in the steps*.

* **What you type into fields**: when you leave a field, press Enter or click elsewhere, a step says what was typed into it.
  A short text stands in the step's sentence; a longer one, or one of several lines, stands below it. ClickTrail reads the
  field itself through the accessibility interface of Windows, never the keys you press, so corrections are left out.
  When a field cannot be read, the step says that something was typed, and not what.
* **What terminals and code editors show**: a step in one of these programs also holds the text that was on the screen, with
  its lines and columns, up to 400 lines. It is saved as a block of code in every format (in Markdown between fences, with the name
  of the language when it is known). ClickTrail knows the usual terminals, terminal programs for large computers and code
  editors; write other programs into *These programs too*. A program that does not give its text, such as a screen of a
  large computer that is only drawn, is read from the screenshot on this computer: check such a text, as single letters can be wrong.
* **Never kept**: password fields and fields whose names say that they hold a secret (ClickTrail does not even ask for their text),
  fields to black out, programs that are blacked out or never recorded, and anything in a recording that runs without a window.
* **You can see it.** While one of the two is on, the status line and the toolbar say "text is kept". In the review each text
  stands under its step: **Edit** changes it or takes it out. The privacy check reads these texts too, and hiding a word
  takes it out of them. **Read them before you share a guide.**
* A preset never turns this on, and *Privacy first* turns it off. An organisation can switch it off for everybody
  ([`DisableTextRecording`](POLICY.md)).

## Fits into how you work

* **Tools → Save several guides**: add saved projects (or drop their files, or a folder), and the guide that is open; tick
  every kind of file you want; choose the folder. The files are made one after another in the background, with your
  template and settings, while you go on working. A guide in which something private is found waits until you have looked:
  open it to hide the places, or select **Save anyway**. The work rests while you record. What is not finished when
  ClickTrail closes stays on the list and is made the next time. Videos of the video editor are on the same list.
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
* **Settings** has a *Find a setting* box, a page for each subject, and **presets** — built in (step-by-step guide, bug
  report, coding tutorial, training material, privacy first) or your own, exported and imported as `.ctpreset` files.
  A preset never carries folders, a command to run after saving, the text helper, or whether typed text is kept: one from
  somebody else cannot start a program, keep what you type or send your texts anywhere.
* **Every key can be changed**, also the global ones that work while another program is in front (Ctrl+/, or *Their keys...* on
  the Recording page of Settings). Keys are shown with the names on your own keyboard. When another program already uses one
  of the global keys, the list says so below the command: choose another key there. Until then menus and tips leave that key out.

## Keyboard, screen reader and large text

ClickTrail can be used without a mouse, with a screen reader, with large text and in a contrast theme.
[docs/ACCESSIBILITY.md](ACCESSIBILITY.md) says how that is checked and what was not tried yet.

* **Everywhere**: Tab goes to the next thing, Alt with an underlined letter goes straight to it, and Ctrl+K finds any
  command by its name. In Settings, Ctrl+Tab goes to the next page.
* **Areas**: in the screenshot editor, for the area to record and for a comment, the arrow keys move a cross. Ctrl makes it
  go far, Shift one point at a time, and Home, End, Page Up and Page Down go to the edges. Enter or Space begins the area, and
  the same key ends it. Esc gives it up. While you write a comment, F6 goes to the screen.
* **Private information**: in the list of what was found, the arrow keys go from row to row and the space bar ticks one.
* **The video editor**: in the narration list the arrow keys go from word to word, with Shift they choose several, and
  Delete takes them out of the recording. Ctrl+/ there lists all its keys.
* **Screen reader**: messages that change by themselves are read out, for example how far a video is or what went wrong.
* **Large text**: ClickTrail follows *Text size* of the Accessibility settings of Windows, up to 225 %, also when you change it while
  ClickTrail runs. When something has no room any more, it scrolls or takes a second line.
* **Contrast themes**: while one is on, ClickTrail uses only its colours.

## The language of the windows

The windows, menus, tips and messages of ClickTrail come in English, German, Spanish, French, Portuguese (Brazil) and
Hindi. ClickTrail takes the language of Windows. To choose another one, open **? → Settings... → General → Language**. The new
language is there from the next start of ClickTrail. Keys are named as they are printed on the keyboards of that language.

* **New guides** are written in the same language: the sentences of the steps ("Der Benutzer klickte auf „Speichern“…"), the headings,
  the details and the names of keys. To write them in another language than the windows, choose it under **New guides** on the same
  page. A video made from a guide is told in the guide's language, by a voice that speaks it when your computer has one.
* **Guides and videos that you have already keep their language.** To put one into another language, see
  [Rewrite and translate with a language model](#rewrite-and-translate-with-a-language-model-optional). For the five languages
  above, the sentences that ClickTrail wrote itself are filled in at once, without a language model; only what people wrote
  waits for a translation.
* **What stays English**: this guide and the help page, the command line, what `video check` finds, the explanations under
  *Every setting* in the video editor, the names of the voices, and the details of some faults.
* **A computer translated the words.** Rules were checked (numbers, names, letters for Alt, what has room), but nobody who grew up with
  these languages has read them yet. When a word is wrong, change it yourself as shown below, and please tell us.

### Change words, or add a language

All texts of the windows and the fixed words of guides, about 2,800, are in one file. This writes it for a language, here Dutch (`nl`),
with what is translated already:

```
ClickTrail language words nl --out nl.json
```

Write each translation between the empty quotation marks after its text. A text that you leave empty stays English, so you can begin
with the ones you see most. Then:

```
ClickTrail language check nl.json      what is still open, and what would look wrong in the windows
ClickTrail language add nl.json        keeps the file for ClickTrail; choose the language in Settings, General
```

* **Keep in each text**: the numbers in braces such as `{0}`, one `_` before the letter for the Alt key, three dots at the end, and `\n` for
  a new line. `check` tells you when one is missing.
* **Texts with a number** can have a form for each kind of number that your language has:
  `"{0} steps": { "one": "{0} krok", "few": "{0} kroki", "many": "{0} kroków" }`.
* **To change words of a language that comes with ClickTrail**, do the same with its code (`de`, `es`, `fr`, `pt-BR`, `hi`). Your words
  are used before those that come with ClickTrail, also after an update.
* Your files are in `%APPDATA%\ClickTrail\Languages`, or in `Data\Languages` beside a portable copy. `ClickTrail language list` shows
  every language and how much of it is translated.

## Use with AI assistants

* **Copy for AI** (review toolbar) copies a prompt-ready block: instructions from a prompt pack (write an SOP, test
  cases, a bug report, a how-to, an automation script draft, a translation — or none), the steps as text, and the
  same steps as JSON. Private information the detectors find is replaced by `[hidden]`.
* **Save as JSON** (`*.json`) and every Markdown export (`name.steps.json` next to `name.md`) write the steps in the
  documented schema [`clicktrail.steps.v1`](schema/clicktrail.steps.v1.json): kind, heading, description, note,
  times, application, window, element name/type/bounds, keys, pointer, screenshot file and what was hidden, and for the whole
  guide its title, author and language.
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

### Rewrite and translate with a language model (optional)

The **text helper** is off unless you turn it on. It can write a guide's steps more clearly, write its title and
introduction, and put a guide or a video into another language. You choose the model: one that runs **on this computer**,
or an **address with your own key**. The key is kept encrypted for your Windows account, and is sent only to the address
it was given for.

* **Turn it on** in **Settings → Text helper**: the address, the name of the model and, when the address needs one, your
  key. **Try it** sends one made-up sentence and shows the answer. Presets never carry these settings.
* **In the review**, open **Tools**: **Write the steps as instructions**, **Write a title and an introduction** and **Put
  the guide into another language**. A window shows each text before and after. Change what you like, untick what you do
  not want, then use the rest. Ctrl+Z brings the old texts back. A guide in another language can also become a guide of
  its own, so that you have both.
* **In the video editor**, **File → In another language** does the same for a video: as a video of its own, or as one more
  sound track with captions.
* **What is sent:** the texts of the guide or video you ask about, and nothing else: no screenshots, and nothing in the
  background. Private details that the detectors find, and your own private words, are taken out first and put back
  in the answer on this computer.
* **You see it first:** nothing replaces your words before you have seen both. A rewritten step keeps its commands, names and
  keys; an answer that lost one is not used, and you are told which.
* **Without a model** the language window works too: write the texts there yourself, or choose **Words to a file** for a
  translator and **Read a file** when it comes back. `ClickTrail guide words` and `ClickTrail video words` make the same
  file. The words ClickTrail adds itself ("Step 3", "Additional details") are in it too.

## Command line

```
ClickTrail export <project.ctrail> [--format md|mdzip|docx|pdf|html|htmlzip|mht|txt|json|wiki|ps1|mp4|gif|wav|m4a] [--out <path>] [--overwrite]
       [--template <name or file>] [--wiki equals|numbered] [--hide]
ClickTrail export <project or folder>... --format <several, as docx,pdf,mp4> [--folder <folder>] [--overwrite] [--low-priority] [--hide]
ClickTrail guide words <project.ctrail> --to <language> --out <words.json> [--fill] [--overwrite]
ClickTrail guide translate <project.ctrail> <words.json> --out <new.ctrail> [--overwrite]
ClickTrail guide rewrite <project.ctrail> --out <new.ctrail> [--all] [--overwrite]
ClickTrail guide intro <project.ctrail> --out <new.ctrail> [--overwrite]
ClickTrail guide library [--library <folder>]
ClickTrail guide keep <project.ctrail> --steps <numbers> --name <name> [--library <folder>] [--overwrite]
ClickTrail guide insert <project.ctrail> <name or project.ctrail> --out <new.ctrail> [--after <step>] [--library <folder>] [--overwrite]
ClickTrail guide names <project.ctrail> --out <new.ctrail> [--names <file.names.json>] [--overwrite]
ClickTrail video guide [--topic <page>] | personas | templates | voices
ClickTrail video draft <project.ctrail> [--persona <id>] [--voice <name>] [--out <file.json>]
ClickTrail video check <composition.json> [--out <checks.html>] [--build]
ClickTrail video render <composition.json> --out <file.mp4|file.m4a|file.wav> [--preset long|short|square|portrait|master|high-contrast|slower|email]
       [--shape wide|square|portrait|vertical] [--chapter <name> | --scenes <first>-<last> | --from <time> --to <time>] [--megabytes <n>] [--overwrite]
ClickTrail video compile <compilation.json> --out <file.mp4> [--overwrite]
ClickTrail video playlist <playlist.json> --out <folder> [--overwrite]
ClickTrail video sheet <composition.json> --out <file.pdf> [--overwrite]
ClickTrail video practice <composition.json> --out <folder> [--overwrite]
ClickTrail video glossary <playlist.json|composition.json> --out <glossary.md> [--overwrite]
ClickTrail video template-save <composition-or-template.json> [--out <id>] [--overwrite]
ClickTrail video contact <composition.json> --out <sheet.png> [--overwrite]
ClickTrail video frames <composition.json> --out <folder> [--from <time>] [--to <time>] [--every <n>]
ClickTrail video versions <composition.json>
ClickTrail video compare <before.json> <after.json> | compare <composition.json> [--version <n>|last]
ClickTrail video restore <composition.json> --version <n> [--out <file.json>]
ClickTrail video find "<words>" --in <folder>
ClickTrail video replace <composition.json> --find "<words>" --with "<words>" [--whole-words] [--match-case] [--out <file.json>]
ClickTrail video scenes <composition.json> --copy <n> | --remove <n> | --move <n> --to <m> | --join <n> | --split <n> --after <sentence>
ClickTrail video collect <composition.json> --out <folder> [--overwrite]
ClickTrail video relink <composition.json> --in <folder> [--out <file.json>]
ClickTrail video accent <composition.json> [--out <file.json>]
ClickTrail video titles <composition.json>
ClickTrail video shorts <composition.json> [--count <n>] [--out <folder>]
ClickTrail video revise <composition.json> --out <file.json>
ClickTrail video article <composition.json> --out <folder> [--overwrite]
ClickTrail video slides <composition.json> --out <slides.pdf> [--notes] [--overwrite]
ClickTrail video picture <composition.json> --scene <n> --out <file.svg|file.png|file.gif> [--at <seconds>] [--loop <seconds>] [--background <#RRGGBB>|none]
ClickTrail video player <composition.json> --out <file.html> [--video <file.mp4>] [--overwrite]
ClickTrail video course <playlist.json> --out <folder> [--overwrite]
ClickTrail video links <composition.json|playlist.json>
ClickTrail video effects --out <sheet.png> [--overwrite]
ClickTrail video model <model.gltf|glb|obj|stl|ply> [--up y|z]
ClickTrail video from-recording <recording>|last --out <file.json> [--upright] [--resolution <name>] [--voice recorded|computer|none] [--titles yes|no] [--zooms yes|no] [--trim yes|no] [--idle cut|faster|keep] [--typing faster|cut|keep] [--camera bubble|card|side|full|off] [--hide yes|no] [--words "<a>,<b>"] [--blur] [--write-down yes|no] [--overwrite]
ClickTrail video import <video.mp4> --out <file.json> [--text <words.txt|captions.srt>] [--title "<title>"] [--voice yes|no] [--pointer <pointer.json>] [--hide yes|no] [--words "<a>,<b>"] [--write-down yes|no] [--overwrite]
ClickTrail video transcribe <recording>|last|<sound or video file> [--out <file.srt|.vtt|.txt|.json>] [--overwrite]
ClickTrail video transcribe <composition.json> [--scenes 2-5] [--again] [--out <file.json>] [--overwrite]
ClickTrail video tighten <composition.json> [--scenes 2-5] [--zooms yes|no] [--idle cut|faster|keep] [--typing faster|cut|keep] [--again] [--out <file.json>] [--overwrite]
ClickTrail video hide <composition.json> [--words "<a>,<b>"] [--blur] [--out <file.json>] [--overwrite]
ClickTrail video retake <composition.json> --scene <n> --with <recording>|<video.mp4>|last [--from <s>] [--to <s>] [--hide yes|no] [--words "<a>,<b>"] [--guide <guide.ctrail> --step <n> --guide-out <new.ctrail>] [--out <file.json>] [--overwrite]
ClickTrail video tidy <composition.json> [--pause <seconds>] [--take] [--out <file.json>] [--overwrite]
ClickTrail video words <composition.json|playlist.json> --to <language> --out <words.json> [--track] [--fill]
ClickTrail video translate <composition.json|playlist.json> <words.json> --out <file.json> [--track] [--overwrite]
ClickTrail video report <composition.json|playlist.json> --out <report.zip> [--overwrite]
ClickTrail video script <composition.json> [--out <file.md>]
ClickTrail video match-voice <your-recording.m4a>
ClickTrail language list
ClickTrail language words <language> --out <words.json> [--overwrite]
ClickTrail language check <words.json>
ClickTrail language add <words.json> [--overwrite]
ClickTrail index <folder>
ClickTrail mcp [--allow-unchecked-screenshots] [--allow-ui-control]
ClickTrail help | --version
```

Exit codes: 0 done, 1 wrong usage, 2 failed. No window opens for these commands. `export` with several projects, a folder or
`*.ctrail` saves each in every format named, goes on when one cannot be saved, and ends with 2 when one was not. `video guide` lists the guide's pages
(elements, movement, effects, clips, shots, sound, files, and one for each newer kind of scene); `--topic elements` prints
one.

A composed video is made in pieces of up to about 12 seconds, each scene in pieces of its own. While it renders, `<name>.so-far.mp4` beside it holds every
finished piece with its sound and can be watched; it is removed when the video is done. Finished pieces are kept in
`%LOCALAPPDATA%\ClickTrail\Cache\Video` (tidied after 30 days or past 8 GB), so rendering again after a small change,
or after a render was stopped, draws only what is new. Every video is read back before it is saved: all its frames
there, the picture the right length, the sound as long as it was made.

The videos of a playlist share pieces too. Give the opening card `"role": "intro"` and the closing card `"role": "outro"`:
when they are the same in every part, they are drawn once and used in all of them. (The progress bar stays empty during
the opening and is full during the closing, so it does not differ between parts. A closing with a presenter, a backdrop
that drifts or light leaks is still drawn for each video.)

Long videos take no more memory than short ones. For a video of more than ten minutes the sound is mixed in temporary
files: about 1.2 GB of disk space for each hour, or 3 GB with wide (stereo) music. They go when the video is done.

Only one ClickTrail runs per user. Launching it again hands the arguments to the running copy:

```
ClickTrail <project.ctrail>                       open a project (also what a double-click does; setup registers .ctrail)
ClickTrail /start [/sc 0|1] [/maxsc <n>] [/gui 0]  start recording (screenshots on/off, how many kept, window hidden)
ClickTrail /stop [/output <file>]                  stop; save to the file (.zip = web archive in a ZIP, .md, .pdf, .docx...)
ClickTrail /edit [<file>]                          open the video editor, with a composition (.json) or a script (.txt, .md)
```

All but `/edit` are the options of the old step recorder that came with Windows, so existing scripts keep working. After a
hidden (`/gui 0`) recording is saved with `/stop /output`, ClickTrail exits, as before.

## For organisations and support

* **Policy**: registry rules under `Software\Policies\ClickTrail` can force the privacy check, add words to find,
  limit save types, turn off AI features, turn off recording sound or a camera, set the folders ClickTrail uses and
  more — see [docs/POLICY.md](POLICY.md), which also has the template for Group Policy. Settings shows what is managed.
* **Bug-report mode** (Settings → Recording → *Program versions*) notes the version of the program each step
  happened in; the Windows build is always in the details.
* **? → Save diagnostics for support** writes a ZIP with versions, settings without personal values and the error
  logs (exception types only) — no recordings, texts, window titles or file names.
* **A video that does not come out right**: in the video editor, **Help → Save a problem report** (or `ClickTrail
  video report`) writes the same ZIP with a copy of the video in it. Every text of the copy is changed into made-up
  words of the same length, and blank pictures stand in the place of yours, so it breaks where your video breaks but
  says nothing about it. Its times, sizes, colours and other numbers are the real ones. Look through it before you
  send it.
* **Accessibility**: keyboard, screen reader, large text and contrast themes: see
  [above](#keyboard-screen-reader-and-large-text) and [docs/ACCESSIBILITY.md](ACCESSIBILITY.md).
* **? → What's new** lists the changes in this version (shown once after an update).
* **? → Check for a new version...** asks the project's page for the newest version, says what is new in it, and offers
  to open its page. ClickTrail never looks by itself, and it downloads and installs nothing.

## Automatic privacy checks (offline)

**Tools → Check for private information** scans the step texts (also the names and paths of elements, where things
were dropped, and web page addresses) and, using the text recognition built into Windows, the words in every screenshot. It reports e-mail addresses, phone numbers, IPv4/IPv6 addresses, GUIDs, bank account
numbers (mod-97 checked) and card numbers (Luhn checked), API keys and personal access tokens, JWTs, connection-string
passwords, signed URLs, names of accounts, and your own words or `/patterns/`. Each finding shows a masked hint only; ticked findings
are hidden with a black box (screenshots) or `[hidden]` (texts). The same check runs before saving unless turned off,
and **Replace my user name, computer name and user folder** swaps them for placeholders. Steps record *what kind* of
thing was hidden (shown in their details), never the content. Nothing leaves the computer.

When the words in a screenshot cannot be read, ClickTrail names the step and does not call the guide clean. Before saving it
then asks whether to save anyway; with *Hide what is found without asking me*, it says so after the save. `ClickTrail export …
--hide` says it as well.

**Names of accounts.** A name has no shape of its own, so ClickTrail looks at the words around it:

* what stands after words such as *Signed in as*, *Subscription*, *Account name*, *Tenant* or *Directory*, in the same
  line, in the next column or on the line below;
* the name above an e-mail address, as in the corner of many web pages, and the name of the organisation under it;
* the user name, full name and computer name of the computer ClickTrail runs on, wherever they stand alone.

A name that stands somewhere else is not found: put it into your list of words. **Settings → Privacy → Look for names of
accounts too** turns this off.

**Hiding without a question.** With **Settings → Privacy → Hide what is found without asking me**, saving does not show the
list: everything that is found is hidden at once, and a line above the steps says what it was ("Hidden before saving:
e-mail address (steps 2 and 5)"). A guide in which something could not be hidden is not saved. The black boxes in the
screenshots stay; **Undo** brings the texts back. **Save several guides** works the same way, but hides only in the
files it makes: the projects stay as they are. So does `ClickTrail export … --hide`, whatever the setting says.

The check looks at texts and screenshots, not at a screen video: **Edit video** has *Cover private places in recorded
screens* for that. It can also miss something, so look through a guide before you share it.

**Blacked out while recording.** These places are black before a screenshot is written to disk:

* **Password fields**: every one that can be seen on the screen, not only the one that is clicked.
* **Fields from your list** (Settings → **Privacy** → **Fields to black out in screenshots**, one per line). Write the
  name that stands beside or above the field, as you read it:

  | Line | What is blacked out |
  |---|---|
  | `Card number` | the field called Card number, in every program |
  | `orders: Card number` | the same, only in the program `orders.exe` |
  | `Account *` | every field whose name begins with Account; a star stands for anything |
  | `*: Account: main` | a name that has a colon of its own |

  Capital letters, a colon at the end and the star of a field that must be filled in make no difference. The id that a
  program gives a field works too. The names of your fields stay readable; only what stands in the fields is hidden.
* **Programs from your list** (Settings → **Recording** → **Black out**): their windows, in screenshots and in the screen
  video. Only the parts you can see are blacked out, so a window in front of them stays as it is.

ClickTrail asks each window which fields it has. When a window does not answer in time, or its program runs with more
rights than ClickTrail, ClickTrail cannot know where the field is. It then blacks out **the whole window**, and the step says so.
Naming the program in the line keeps other windows out of this. Password fields are looked for more quickly, so
that recording stays fast; a window that does not answer in time is then left as it is.

Good to know: a notification, a picture in the taskbar or a preview while you switch windows is not part of a program's
window, so it is not blacked out. In the screen video, fields from your list are not covered while it is being recorded.
**Edit video** in the review and `ClickTrail video hide` cover them afterwards. Look through a guide before you share it.

## Reliability

ClickTrail is built to keep your steps even when the computer is struggling:

* **Low memory or a nearly full disk:** recording continues; screenshots pause (and the title bar says so) because
  steps are tiny and screenshots are large. Each affected step says why it has no screenshot.
* **Overloaded machine:** if Windows drops the input hooks (it does this silently when they respond too slowly),
  a watchdog notices within seconds and reinstalls them.
* **Crashes and power loss:** every step is written to disk as it is recorded, with its screenshot; a damaged summary
  file is rebuilt from the step log, and the next start offers the recording back. What you save is safely on the disk
  before it takes the place of the old file.
* **Files briefly locked** by antivirus, indexing or sync tools are retried instead of failing.
* **Repeated errors** never flood you with dialogs; if they keep coming, recording stops and your steps are kept.

Details: [docs/ARCHITECTURE.md](ARCHITECTURE.md#fault-tolerance-and-resource-pressure).

## What is recorded — privacy

* Left/right/middle clicks, double-clicks (one step, not two), drags, scrolling (grouped), keyboard
  **shortcuts** (Ctrl/Alt/Win chords) and navigation/command keys (Enter, Tab, Esc, arrows, F-keys, Delete…),
  grouped when repeated, and your comments.
* **Not recorded:** passwords, clipboard contents, raw keystroke streams, and the accessible names of password and text
  fields (some applications put typed text there). The keyboard hook reads only virtual-key codes; anything that is
  typing is discarded immediately.
* **Typed text and the text of terminals and code editors are kept only when you turn it on**
  ([more](#keep-what-you-type-and-what-terminals-show)), never from password fields, and never in a hidden recording. The
  status line and the toolbar say so while it is on.
* **Screenshots show whatever is on the screen**, including text you typed into other applications and
  other private information. Review a recording before sharing it, or set *Enable screen capture* to *No*.
* **A microphone, the computer's sound and a camera are recorded only when you turn them on**, only while a screen video
  is recorded, and never in a hidden recording. The recording bar shows each of them. Their files lie in the recording's
  own folder on this computer and are deleted with it. A preset never turns them on, a project file you save or send
  does not hold them, and neither do the diagnostics. The video editor uses the microphone only while you record your voice
  there, and the camera only while **Film your face** is open.
* Everything stays on this computer. There is no telemetry, background recording or automatic start, and nothing
  goes over the network, with four exceptions, each only when you ask: the natural voices and speech to text are each
  downloaded once; the [text helper](#rewrite-and-translate-with-a-language-model-optional), off unless you turn it on,
  sends texts to the address you give it; `ClickTrail video links` opens a video's links to see that they work; and
  **Check for a new version** reads the project's page of versions, without sending anything about you. Working data
  lives in `%LOCALAPPDATA%\ClickTrail\Sessions` and is deleted after a verified save when you leave the review, or when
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
