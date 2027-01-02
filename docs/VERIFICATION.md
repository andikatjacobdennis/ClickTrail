# Verification

For developers and testers: what was tested, when, and on what computer; newest first. Using ClickTrail? Start with the [tutorial](TUTORIAL.md) and the [user guide](USER-GUIDE.md).

Environment for all executed checks: Windows 11 Pro 10.0.26200 / 10.0.26300 (x64), .NET SDK 10.0.401 and, since December 2026,
11.0.101, **one monitor** 1920×1080 at 96 DPI (100 %), en-GB, interactive unlocked desktop, standard (non-elevated) user token.

## ClickTrail 2.2.3 (2027-01-02)

Seven faults are repaired: the three older ones that the notes of 2.2.2 name below, and four that were seen on the way. In all but the third,
things in one corner of the picture lay on each other.

* The name of the channel was written over a presenter that is a picture, and the camera's round picture lay on it.
* The sign with the name of the chapter covered the head of a presenter at the top left.
* A card with points and a `countdown` showed two rings, and a question in the picture layout showed none.
* Captions at the top covered a part of a presenter there, in square and upright videos.
* A name and a logo in the same corner were drawn on each other.
* The chapter's sign hid most of the tag of a clip ("Coming up", or the chapter's name in a teaser).
* A logo lay on keys, countdowns, other signs and the edge of captions in its corner. The chapter's sign covered a name or a logo at the top
  left, and the name was written over the camera's picture.

| Part | Result | Not tried |
|---|---|---|
| All of `tests/ClickTrail.Tests` | **5,922 passed.** 5,916 of them did in one large run on a busy computer, and five that have limits of time did when they were run again alone. The last one measures how fast the real screen is read: it failed while the screen was locked and off, with the code of 2.2.2 too, and passed three times with the screen on. After that only texts and the number of the version changed. Then 2,201 tests (texts, windows, the user guide, the setup and the presenter) ran once more and passed, two with limits of time alone again | `tests/ClickTrail.IntegrationTests` was built but not run: it uses the real mouse and keyboard |
| The repairs | 82 new tests, in wide, square and upright videos. They look for dots that two things share, also while the presenter hops and leans. 76 of them fail with the code of 2.2.2; the others say what must stay as it was | |
| Small videos that show these places | 52 of them, drawn with the code before and after, and looked at side by side | |
| Each moment in 269 video files at which a countdown, keys, a key term, a score, or a scene's own line or source shows | 1,075 pictures, nearly all of them with a countdown: each is the same as with 2.2.2 | Two more files: what they need is gone |
| Moments from all over 70 of these files | 560 pictures: 544 are the same as with 2.2.2. The other 16 are two early trials in which the presenter stood on the name of the channel; it stands above the name now | |

Seen on the way and not changed: now and then, a few pictures come out differently in two runs of the same program. In 14 runs over these files
it happened three times, with 2.2.2 and with the new code: 27, 18 and 3 pictures. Each later run drew them as before, so what was different in
them is not known, nor why.

## ClickTrail 2.2.2 (2027-01-02)

The 3D pen stands at the right of a video when its file says so, and points to the left from there. Nothing else is different, except for two
small things that are so at the left as well: captions keep clear of a very large pen, and in a top corner the confetti comes from the pen.

| Part | Result | Not tried |
|---|---|---|
| All of `tests/ClickTrail.Tests` | **5,840 passed.** 5,837 of them did in one large run on a busy computer, and the other three when they were run again alone: one has a limit of time, and two are about recordings. After that only texts and the number of the version changed. Then 2,200 tests (texts, windows, the user guide, the setup and the pen) ran once more and passed, the one with a limit of time alone again | `tests/ClickTrail.IntegrationTests` was built but not run: it uses the real mouse and keyboard |
| The pen in each corner, in wide, square and upright videos | 40 new tests: where it stands, where it points, what it does when a scene says so itself, and that captions, the name, the logo, a countdown and keys keep clear of it. Nine mistakes were put into a copy of the code on purpose: each made a test fail | |
| Files that name no corner | 480 pictures of 60 video files with the pen at the left: the same as with 2.2.1 | |
| A small video made with the program itself | 37 seconds with a name, code, a diagram, a question with a countdown, and gestures that the file asks for: looked at second by second | |

Seen on the way and not changed in 2.2.2. All three are so in 2.2.1 too, and are repaired in 2.2.3:

* A presenter that is a picture stands where the name of the channel is, when no corner is named, and the name is written over it.
* The sign with the name of the chapter covers the head of a pen at the top left.
* A card with points and a `countdown` shows two rings, unless it says `"layout": "picture"`.

## ClickTrail 2.2.1 (2027-01-01)

With a natural voice, captions, typed commands, marks and the presenter's gestures now come when the voice says them, also after numbers,
addresses and signs. There is a pause before a sentence that begins with a command in small letters. And the hands of the 3D pen can be seen
in its gestures. Measured on 16 finished videos of a course for the command line, which are full of numbers, signs and commands: 541 scenes,
16,510 words. Times that were set by hand there were left out.

| Part | Result | Not tried |
|---|---|---|
| All of `tests/ClickTrail.Tests` | **5,797 passed.** 5,793 of them did in one large run on a busy computer, and the other four when they were run again without the rest. One of these has a limit of time, and one films a drawn face while it moves. One did not wait long enough for the recorder, and in one the system's own reader of video details gave up: these two wait now | `tests/ClickTrail.IntegrationTests` was built but not run: it uses the real mouse and keyboard |
| Each thought of the voice (one or more sentences that it says in one go) | All 1,593 in 525 scenes begin on the screen within 0.1 seconds of the voice, and with the right word. What is said in the other 16 scenes was worded anew in the meantime | |
| Each sentence and caption after the first of its scene | 1,448 of them. In 2.2.0, 341 were more than 0.3 seconds too early or too late, 185 more than one second, and the worst 3.7 seconds. Now three in four begin a thought. For 62 of the 279 sentences inside a thought (the 20 most doubtful ones and 42 taken by chance) the voice was asked to say what comes before alone: all 62 were right. When a caption begins in the middle of a long sentence, its time can only be worked out. Of 62 such captions, checked in the same way, half were within 0.1 seconds, 17 were more than 0.3 seconds off, and the worst came 1.1 seconds too early | |
| The pause before a sentence that begins with a small letter | 89 scenes have such a sentence, and the voice said them again. Before it there were 0.5 to 0.9 seconds of quiet when it begins a thought, and 0.25 to 0.5 seconds inside one; in 2.2.0 it was about 0.14 seconds. Of 4,932 narrations of earlier videos, only the 240 with such a place are said anew | Other languages, by ear |
| Three small videos made with the program itself: a natural voice, captions, commands, key signs and the 3D pen | In the finished files, 0.15 seconds before a thought is heard nothing of it is there. 0.15 seconds after, the caption has changed, the command is being typed, the key sign is coming in and the pen has begun its gesture | |
| The 3D pen | Looked at in 16 moments of each of its 30 movements: both hands can be seen, except now and then when it walks or turns round, and nothing is cut off. In 2.2.0 a hand was hidden in ten of the movements, and the jump was cut off at the top | |
| Speech that was kept by 2.2.0 | Used again for every narration that is said as before. When each thought begins was found from the pauses in the clip | Voices that speak other languages, by ear |
| Made-up mistakes in a narration (words, marks and signs put in, left out or changed places) | 47,184 texts: each was read without an error, in at most 0.1 seconds, and each gesture of the presenter began with a word. A list of 1,500 things in one sentence takes 0.1 seconds | |
| The sound | The same to the last bit as before, where no sentence begins with a small letter. A kept clip also has the beginnings of the thoughts as marks of the WAV file | Opening such a clip in a sound editor |

Not changed: recordings and other voices.

## ClickTrail 2.2.0 (2026-12-31)

What was built after 2.1.0: recordings that are kept when something fails on the way, filming your face in the video editor, and
voices that are found by a short name. On the same computer, with material made by code.

| Part | Result | Not tried |
|---|---|---|
| All of `tests/ClickTrail.Tests` | **5,723 passed.** 5,716 of them did in three large runs on a busy computer, and the other seven when they were run again without the rest: most of these have a limit of time. One of the runs had to be started again, because the driver of the graphics chip crashed while it coded videos and little memory was left. The same had happened on 19 and 20 December | `tests/ClickTrail.IntegrationTests` was built but not run: it uses the real mouse and keyboard |
| A screen video that is cut off | Every 0.3 seconds a running recording was copied (Full HD, 15 to 60 pictures a second). While the computer was busy with other work, up to 2.7 seconds were missing at the end of a copy, and one made in the first 3 to 5 seconds could not be used yet. Made-up files were cut off in about 200 places, had a last part that was never written, or lay on a full disk: all that was whole was kept. Finishing such a file was interrupted at each step, and could always be done again | A computer that loses its power |
| A video file with wrong numbers in it | 3,000 made-up files: each was read or refused, and none asked for more than 8 MB of memory | |
| A file that lost its end, as after a power cut | A kept piece of a video, and what was worked out from pictures and clips, were made again | A computer that loses its power |
| An encoder, a microphone or a camera that fails or does not answer | **Stop** always ended the recording. What was written until then was kept, and what is missing was said | Real devices |
| A character that follows a face at once | Drawn people before a made-up camera: 9 to 12 milliseconds a picture, one or two pictures late, 23 of 23 blinks seen, nobody lost. Compared with what was drawn (1 is the same): turning 0.999, tilting 0.98, nodding 0.97, the mouth 0.84 to 0.96 | Real faces, a real camera. Somebody who talks from the first moment on can be learnt badly; **L** learns the face again |
| From the camera into the video | A drawn person was filmed while a scene played, and the film was put into the video: the character does the same there, within 0.05 seconds and 0.3 degrees. The preview with the film is the picture of the finished video, dot by dot | |
| Voices in a video | With the program itself: "Heart" and "George" found the natural voices of that name, and a name that no voice has was told by the check and when the video was made. A pause marked with 3 seconds lasted about 3 seconds with a natural voice and with two voices of the system | How the voices sound |
| A shader file that is tried out while the computer is busy | With three times as many busy threads as processors, the example of the guide was said to take minutes for one picture; it takes about 0.03 seconds. All 52 tests with shader files pass under that load now | A graphics card that draws: here the processor draws |
| The new page and its words | In every look, also in a small window, nothing is cut off, and all of it can be used with the keyboard. All 2,892 texts are there in the five other languages | Nobody who grew up with these languages has read them |

Found and fixed on the way (all six were also in 2.1.0):

* A damaged video file could ask for all the memory of the computer, because the numbers in it were believed before they were
  checked. They are now compared with the size of the file first. A film with uncompressed sound, as some cameras write it, took
  about 2.8 GB of memory for each hour when it was only looked at. Its sound is no longer listed for this.
* The video editor did not wait until a saved video, a drawing or a take was on the disk. When the computer lost its power a few
  seconds later, an empty file could be where the good one had been. They are now written in the same safe way as recordings.
  A step now also counts only when its screenshot is on the disk.
* After a power cut, a piece of a video that was kept from before could lack its end, and the finished video had a damaged
  stretch. Such a piece is now found and made again.
* A shader file could be called too slow ("takes about 554 seconds for one picture") only because the computer was busy, and that
  was said until ClickTrail was started again. The time that a drawing waits for its turn is now taken off, and what looks too
  slow is measured again later.
* A video that named a voice this computer does not have, or only its short name, was read by the usual voice of the system without
  a word about it. The voice is now found by its short name, and one that is missing is told.
* The voices of the system read a [pause] mark as a comma. The pause now lasts as long as it says.

## ClickTrail 2.1.0 (2026-12-24)

On the laptop described under [Making videos](#making-videos-2026-12-23). The tests use material made by code: drawn pictures and
film, a voice of tones, made-up programs. The last column says what that leaves open.

| Part | Result | Not tried |
|---|---|---|
| All of `tests/ClickTrail.Tests` | **5,613 passed.** 5,609 of them did in one run of 25 minutes on the final code, and the other four when they were run again without the rest. Three of these need a computer that is not very busy. The fourth was disturbed by another test, and the two now run one after the other | `tests/ClickTrail.IntegrationTests` was built but not run: it uses the real mouse and keyboard |
| Windows and guides in German, Spanish, French, Portuguese and Hindi | Every text has its translation, with the same places for names and numbers. In every window no letter stands for two things with Alt, and no word is cut off | The texts were translated by a computer. Nobody who grew up with these languages has read them |
| Speech to text | Finding the pauses, the times of words, scenes, captions, the editor and the command line, with a tiny made-up model; also with the real program as the helper that does the work. A damaged model ends only the helper | The real model (466 MB) was not downloaded. How well it hears, how fast it is and how much memory it takes are its makers' numbers, not ours |
| Names of controls in Java programs | 20 of 20 checks, with a window written in Java for the test | Real business programs, 32-bit Java |
| Names in business programs that answer scripts | 18 of 18 checks, with a made-up client in a program of its own. Reading a window took 29 questions of 6 ms each; what a field holds was never asked for | A real client and its server |
| Shortcuts with a sign key | German, French, British and Hindi keyboards as tables: the sign that is printed is recorded, and the shortcut is known by it | Real keyboards other than the one of this computer |
| WebP pictures in guides | About 480 made-up pictures came back to the last bit through the system's own reader. Ten real screenshots take 38 % of the space they need as PNG | |
| Filmed clips | Cutting a person out matches the true outline to 98.2 to 99.98 %. Shake went from 3.9 to 0.01 pixels, flicker from 6 to 0.6 %, a bent lens from 22 to 0.5 pixels. A thing is followed to 0.05 to 0.18 pixels on average | Real film |
| A drawn face that follows a filmed one | Five drawn heads: tilt within 2.5°, nod within 1.5°, turning mostly within 4.7° and once 11.6° off; every blink was seen | Real faces, a live camera |
| 3D in Full HD | With the graphics chip 0.10 seconds a picture for 50,000 triangles, 0.19 for 500,000, 0.03 to 0.05 for one or two figures; with blur, mirror, metal and glass together 0.31, which misses the aim of 0.1. With the processor alone 0.8 to 9 seconds a picture | Models and movements from other people's files |
| Recording windows, pointer, sound and camera | A made-up hour with clocks that drift apart stays within 6 ms | A real microphone or camera, the sound of the computer |
| Every window with names, keys, contrast and cut-off words checked | 184 of 184 checks, nothing found | See [Not tested](#not-tested-do-not-treat-as-passed) |
| Mistakes in files written by hand | Eleven broken files given to the real program: every mistake was told with its line and what to write instead | |

Found and fixed on the way:

* The natural voice crashed the program when the system's finder of faces had run before: the system had loaded an older
  library of the same name, which the voice then used. ClickTrail now loads its own by its full path first.
* Ctrl with a sign key was recorded with the sign of an American keyboard, whatever was printed on the key.
* On computers without a graphics encoder every frame was shown one frame late.
* A video whose scenes all choose the same music had none.
* The search for private details had a quarter of a second for each of its patterns. On a very busy computer that could run out, and
  a detail was then missed without a word. It now has ten seconds and a second try, and a text that still cannot be looked through
  counts as private as a whole. One pattern took longer and longer the longer a text was; it is quick now. 100,000 characters of any
  kind take less than a second.
* When a screenshot could not be read, the check said that nothing private was in the texts or the screenshots. It now names the
  steps that it could not look at.
* In eight places the bar of a page that scrolls lay over the ends of its lines, or over a button. Words and buttons now end before
  it, and the check of every window looks for this.
* A recorded window was closed at the moment when the computer changed from one source of power to another, and the system never
  answered that it had stopped capturing it. In a recording, the video would have stood still, and **Stop** would have waited for
  ever. ClickTrail no longer waits for this answer. A test with a system that never answers looks at both.
* A downloaded voice could not be removed while a virus scanner was reading its files. ClickTrail now waits for about four seconds.
* Damage in the last part of a downloaded voice could go unnoticed, because that part's checksum was not looked at. Now it is found
  wherever it is (tried in 17 places of a made-up download).

## Making videos (2026-12-23)

Measured on a laptop with 4 cores and 16 GB of memory, with graphics built into the processor, while other programs were
at work.

**Memory of long videos.** A made-up lesson of half-minute scenes (cards, typed code, a console and pictures in turn, with
a voice, music and sound effects), 640 × 480 at 15 frames a second. "At most" is the memory of the whole program.

| Length | Scenes | Made in | At most, mixing the sound | At most, drawing and coding |
|---|---|---|---|---|
| 10 minutes | 20 | 1.0 minute | 437 MB | 1,353 MB |
| 1 hour | 120 | 6.3 minutes | 532 MB | 1,567 MB |
| 3 hours | 360 | 21.6 minutes | 579 MB | 1,710 MB |

Larger pictures take more, also in a short video. Before the sound of long videos was kept in files, the sound of 40
minutes alone took 1,150 MB. A sound mixed in files is the same to the last bit as one mixed in memory
(`LongSoundTests`). To measure again: `LongRenderTests` with `CT_LONG` set to the lengths in hours ("0.17;1;3").

**The graphics card's encoder against the system's own.** Full HD at 30 frames a second, quality 90. PSNR (in dB) and SSIM
of the brightness say how near the finished video is to the drawn pictures; more is better.

| Picture | Graphics card: size, PSNR, SSIM | The system's own: size, PSNR, SSIM |
|---|---|---|
| A lesson's card | 68 KB, 47.2, 0.9970 | 158 KB, 47.2, 0.9970 |
| A scene full of movement | 200 KB, 42.0, 0.9938 | 270 KB, 42.0, 0.9936 |
| A picture moving slowly | 57 KB, 49.4, 0.9948 | 109 KB, 49.6, 0.9951 |
| Code being typed | 77 KB, 45.4, 0.9951 | 171 KB, 45.1, 0.9951 |
| Strong film grain | 1,471 KB, 44.1, 0.9636 | 1,203 KB, 44.0, 0.9638 |
| A whole lesson of 100 seconds | 4,182 KB in about 30 seconds | 5,377 KB in about 30 seconds |

The pictures are as good, and the graphics card's files are 22 % smaller over a whole lesson, so it is used when there is
one. Tried on one computer only; a graphics card whose encoder does not start was only made up in a test (the system's own
encoder is then used by itself).

**Size against quality.** Three seconds of Full HD at 30 frames a second, coded by the graphics card, in KB. The system's own
encoder behaves alike.

| Picture | Quality 100 | 90 (usual) | 80 | 70 | 60 | 50 | 40 | 30 | 20 |
|---|---|---|---|---|---|---|---|---|---|
| A slow zoom over a screenshot | 8,475 | 2,195 | 115 | 39 | 30 | 24 | 23 | 22 | 34 |
| Code being typed | 141 | 80 | 69 | 63 | 57 | 53 | 50 | 43 | 39 |
| A lesson, from second 1 | 379 | 263 | 208 | 174 | 147 | 116 | 100 | 78 | 63 |
| A lesson, from second 20 | 702 | 462 | 336 | 264 | 225 | 179 | 144 | 117 | 98 |

SSIM is 0.964 to 0.997 at 90, 0.954 to 0.991 at 50, 0.924 to 0.975 at 30 and 0.891 to 0.964 at 20. Seen in full size, small text
is still clean at 30 and smears a little at 20, so no part of a video that must fit a size goes below 25.

**Videos that must fit a size** (`SizeLimitRenderTests`, real files of 640 × 480). A trial reads finished pieces back and codes
them again, which takes about a second for 120 frames. For a lesson it came to 0.86 to 1.19 of the size the drawn piece then
had with the graphics card's encoder (mostly 0.90 to 1.02), and to 0.96 to 1.04 with the system's. A video of 13 seconds and
5.9 MB, made in 6.1 seconds, was allowed 3.56 MB: it came to 3.47 MB at quality 75 after 9.2 seconds in all, and after 1.0
second when it was made again. A stop takes 0.1 seconds, and going on afterwards ends with the same file.

The program itself was tried with a lesson of 37 seconds in Full HD (1,112 frames), which takes 2.40 MB and 39 seconds without a
limit. With 1.6 MB allowed it came to 1.44 MB at quality 67 instead of 90 after 59 more seconds, and after 8 seconds when it was
made again. With HEVC and 1.2 MB allowed it came to 1.05 MB at quality 35 in 48 seconds. Six frames were read back with a small
program of its own: they are 40 to 45 dB from those of the first file, and 37 to 41 dB with HEVC. The words stay sharp; plain dark
areas get slightly blotchy.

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
| Long recordings, opening the `.mht` in a browser | Time / manual | M4, M10 |
| A real screen reader, a real contrast theme, a real change of the system's text size | These are settings of the whole computer that I did not change. The tests check names, keys, contrast and cut-off words in every window ([ACCESSIBILITY.md](ACCESSIBILITY.md)) | M11 |
| `tests/ClickTrail.IntegrationTests` since 2.0 | They use the real mouse and keyboard for a while. They are built with every change | Run them when the machine is free |
| A microphone, a camera, the sound of the computer | Opening them records what is in the room | M19, M21 |
| The scripts made from a guide (web pages and desktop programs) | The part for web pages drove a made-up browser, the part for desktop programs a window of the test itself | M20 |
| Drawing with a pen, and how hard it is pressed | No pen on this computer | Draw on the board with one |
| Opening a screenshot in an image editor, a guide in a word processor | Would take over the user's own programs | M4, and **More… → Open the screenshot in another program** |
| Real models and movements for 3D, real film and faces | Nothing was downloaded for tests | Give a video a file of your own and look at `video check` |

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
| M12 | Kill the process (Task Manager) while recording, with a screen video, restart | Recovery prompt; Yes opens the steps, and the video is there but for its last seconds; No deletes them; Cancel keeps them |
| M13 | Hover/press/focus toolbar buttons | Clear hot, pressed and focus states in every theme |
| M14 | Drag a file between two monitors | Saved screenshot shows start ring and an arrow clipped at the monitor edge; the step's additional details list both points |
| M15 | Record with click effects and halo on | Restrained ripple (~0.4 s), halo follows the pointer, nothing stays behind after Pause/Stop, clicks reach the app, focus never moves to the recorder |
| M16 | Windows 10 1809/1909 | No live effects (unsupported), saved markers still present |
| M17 | In the review, select Redact... on a step, drag two areas (one partly outside the image), Undo one, Apply, confirm; Save as Markdown | Only the remaining area is black in the review, viewer and exported PNG; "Parts of this screenshot were redacted." shown; recording marked unsaved until saved |
| M18 | Select Remove on a step, answer No, then Yes; Save | No change after No; after Yes the step is gone and steps are renumbered in review and export |
| M19 | Settings, Screen video: switch on the microphone, the sound of the computer and the camera; record a minute in which you clap once in view of the camera; Stop, then Edit video | Lights for all three while recording; the clap is seen and heard at the same moment; nothing is recorded after Stop |
| M20 | Record a few clicks on a test web page, with page addresses; save as an automation draft; start a WebDriver server; run the draft with `-Run` | It does the same clicks; what it cannot know is marked `TODO` in it |
| M21 | In the video editor, select a scene with a drawn character, then Edit, Film your face. Look into the camera until the character follows you. Press R, turn, tilt and nod your head, blink and speak. Put the film into the video, and make the video | The character does the same at once, and at the same moments in the finished video. The camera's light is on only while this page is open |

## Known limitations

1. **Window chrome follows the running OS** (caption, frame, shadow and corner rounding are drawn by Windows).
2. **Live click effects are invisible to every screen capture**, by design: the same Windows exclusion that keeps
   them out of recorded screenshots also hides them from other screen recorders and screen sharing apps.
   Saved screenshot markers are unaffected. On Windows 10 before version 2004 the exclusion is unavailable, so live
   effects are switched off there.
3. **Text-field names are not recorded.** Clicks in text boxes are described as "in <application>" unless the field
   has a separate accessible label; this protects typed text exposed as a name, at some cost in description detail.
   (What was typed can be kept as text of its own; that is off unless the user turns it on.)
4. **Saved markers are drawn when the step is recorded.** Changing marker settings later does not change existing
   screenshots.
5. **Elevated applications and secure desktop** cannot be observed or captured from a non-elevated recorder.
6. **Application names** come from the executable description (script-hosted apps report the host, e.g. "PowerShell 7").
7. **Keys:** letters are those of the Latin alphabet, and signs are the ones printed on the keyboard in use (on a keyboard with
   other letters, those of an American one). Ctrl+Right Alt is treated as AltGr.
8. **Comment highlights** cover one monitor.
9. **Screenshot timing:** captured when the observer dequeues the action (normally a few milliseconds after input).
10. **MHT output** is valid MHTML with PNG images, not byte-identical to the original application's file.
11. **Blacking out a part of a screenshot is final:** it asks first, and the earlier versions of the picture are deleted.
    Every other edit can be undone until you leave the review. Blacking out hides what is on the picture; words that also
    stand in descriptions or window titles are found by the privacy check, not by drawing on the picture. Steps are
    renumbered after a removal, so step numbers in an earlier saved copy no longer match.
