# Tutorial: one task, a guide and a video

This tutorial follows one real task from start to finish. You will record it once, then share it in two ways: as a
written guide and as a short narrated video. At the end, you will also make a video from a screenshot you already have.

It takes about 15 minutes. Every picture below was made by ClickTrail itself.

## The scenario

Asha works on the help desk of a small company. The team uses a program called **Team Tasks**. Every week someone
asks her the same question: *"How do I change my email address?"*

The answer is three clicks: **Profile**, the **Email** box, and **Save**. Asha decides to record it once and send
everyone a link instead of explaining it again. She wants:

| What | For | Made in |
|---|---|---|
| A **PDF guide** with a picture of each step | the help page | Part 3 |
| A **16-second video** with a voice | the team chat | Parts 4 and 5 |
| A **video from one screenshot** | a colleague who sent a picture | Part 6 |

**Before you start:** install ClickTrail from the [latest release](https://github.com/andikatjacobdennis/ClickTrail/releases/latest).
You do not have to record anything to follow along: the files from this tutorial are in
[docs/sample/change-email](sample/change-email) and [docs/sample/from-screenshots](sample/from-screenshots).

---

## Part 1: Record the task

1. Start **ClickTrail** from the Start menu. A small toolbar appears.

   <picture>
     <source media="(prefers-color-scheme: dark)" srcset="screenshots/clicktrail/toolbar-dark.png">
     <img src="screenshots/clicktrail/toolbar-light.png" width="420" alt="The ClickTrail toolbar: Start Record, Stop Record, Add Comment and help.">
   </picture>

2. Select **Start Record**, or press **Alt+A**.
3. Open Team Tasks and do the task as you always do: click **Profile**, click the **Email** box and type the new
   address, then click **Save**.
4. Select **Stop Record**, or press **Alt+O**.

Each click is now a step, with a short sentence and a screenshot. The clicked control is marked in green.

> **What is not recorded:** the text you type (unless you turn that on in the settings), passwords and the clipboard.
> Screenshots show whatever is on the screen, so you check them in the next part.

## Part 2: Check the steps and hide private details

After **Stop Record**, the window becomes the review. It shows every step with its screenshot.

<img src="readme/review-light.png" width="720" alt="The review: the title Change your email address, three steps, each with its screenshot and the clicked control marked in green.">

Make it clear for the reader:

1. Select **Title and details** on the toolbar. Asha types the title *Change your email address* and her team's name.
2. Select **Edit...** next to step 2 and add a note: *Type the new address here.*

Now look at every screenshot for anything private. Asha's screenshots show her **access key**, which must never be
shared. Hide it:

1. Select **Redact...** next to the step. The **Hide** tool is already chosen.
2. Drag a box over the key. A dashed box shows the area.
3. Select **Apply**.

<img src="tutorial/redact.png" width="720" alt="The Redact tool: a dashed box drawn over the access key, with Apply, Undo and Cancel on the toolbar.">

**Hide** replaces the area with solid black, in the recording and in everything you save from it. This cannot be
undone, so ClickTrail asks first. **Pixelate** and **Blur** are there too, but they hide less well. Do the same on
each step that shows the key.

> **Tip:** **Tools → Check for private information** looks for email addresses, phone and card numbers, keys and
> words you choose, in the texts and in the screenshots. You tick what to hide and it hides them all at once.
> Everything runs on your computer.

## Part 3: Save the guide

1. Select **Save**.
2. Choose **PDF document (\*.pdf)** and a name, for example `change-email.pdf`.

The PDF has the title, each step's sentence and note, and each screenshot. Other choices in the same list:
**DOCX**, a **web page**, **Markdown**, **plain text**, and a **ClickTrail project (\*.ctrail)**, which you can open
again later to change.

Asha also saves a project, `change-email.ctrail`, so she can make the video from it later.

## Part 4: Turn the steps into a video

1. Open the **?** menu on the toolbar and select **Settings...**, then the **Video** tab.
2. In the list near the bottom, choose **Tutorial: presenter, narration, title and closing cards**.
3. Tick **Read each step aloud** and choose a voice. *Natural* voices sound best: select **Download** once (about
   330 MB). After that they speak on your computer with no connection.
4. Tick **Click sounds**, then select **OK**.

   <img src="tutorial/settings-video.png" width="560" alt="The Video tab of Settings: Full HD at 30 frames per second, Read each step aloud with a natural voice, Click sounds, and the Tutorial style.">

5. In the review, select **Save** and choose **Video made from the steps (\*.mp4)**. Name it `change-email.mp4`.

ClickTrail writes the video. It speaks each step, moves the pointer to each click, zooms in, and shows the step's
words along the bottom. It adds a title card at the start and a closing card at the end.

| | |
|---|---|
| <img src="tutorial/video-card.jpg" width="400" alt="The title card: Change your email address."> | <img src="tutorial/video-profile.jpg" width="400" alt="The camera zooms in as the pointer reaches Profile."> |
| The title card | The camera zooms in to **Profile** |
| <img src="tutorial/video-email.jpg" width="400" alt="The pointer clicks the Email box, with a ripple and the note at the top."> | <img src="tutorial/video-save.jpg" width="400" alt="The pointer clicks Save; the access key stays hidden."> |
| A ripple marks the click; the note shows at the top | **Save**, with the key still hidden |

Next to the video, ClickTrail saves the files you need to share it:

| File | What it is |
|---|---|
| `change-email.srt` | captions that viewers can turn on |
| `change-email.chapters.txt` | chapter times to paste in a video description |
| `change-email.thumbnail.png` | a picture to show before the video plays |
| `change-email.description.txt` | a description to paste, with the chapters |
| `change-email.publish.txt` | checks against video sites' limits, such as title length |
| `change-email.video.json` | **the video as a file you can change** (Part 5) |

> **From the command line:** the same video, with the default persona and voice. The commands use the alias from the
> [README](../README.md#make-a-video-from-one-file).
>
> ```powershell
> ClickTrail video draft change-email.ctrail --out change-email.video.json
> ```
>
> ```powershell
> ClickTrail video render change-email.video.json --out change-email.mp4
> ```

## Part 5: Make the video better

The video is good, but it starts slowly. ClickTrail can tell you this before you share it.

**1. Check the video.** Run a check on the file that was saved next to the video:

```powershell
ClickTrail video check change-email.video.json
```

Part of what it prints:

```text
Length: about 0 min 25 s, 5 scenes
Pace: nothing to change.
Plain language: nothing to change.
Opening:
• Nothing new shows until 7.0 s: a point, a zoom or the next scene within 5 s keeps the opening alive.
Private details: none found.
How it reads on a phone: nothing to change.
```

Viewers see only the title card for 7 seconds, because its sentence is long. Some may leave before anything happens.

**2. Change the words.** Open `change-email.video.json` in any text editor. Each scene is one part of the video, in
order. Find the first scene, the title card (`"role": "intro"`). Among its settings are these three:

```json
"title": "Change your email address",
"subtitle": "Step-by-step",
"narration": "In this video, you will learn how to complete this task from start to finish.",
```

Make the sentence shorter and the subtitle more useful:

```json
"subtitle": "Team Tasks help",
"narration": "Change your email address in three clicks.",
```

Asha also shortens the last card's sentence to *"That is all. The written guide has the same steps."*

**3. Check again.**

```text
Length: about 0 min 18 s, 5 scenes
Opening: nothing to change.
```

**4. Make the video again.**

```powershell
ClickTrail video render change-email.video.json --out change-email.mp4 --overwrite
```

A short video like this takes a few seconds. Here is the finished video (16 seconds, with sound):

https://github.com/user-attachments/assets/7bd3a9cd-a6c8-48a6-b337-99d0ad1adcd5

The same video is in the samples as a file to download:
[docs/sample/change-email/change-email.mp4](sample/change-email/change-email.mp4).

> **More you can change** in the same file: the words of each step, how long each scene lasts, boxes, arrows, a
> spotlight or a blur on a step, background music, captions drawn into the picture, and the video's size (wide,
> square or a vertical short). `ClickTrail video guide` prints every option with examples.

## Part 6: Make a video from a screenshot you already have

A colleague sends Asha a single screenshot of the Profile page and asks for the same video in another language.
She does not need to record anything: a video can be made from any PNG or JPEG picture.

**1. Put the picture in a folder,** here `settings-window.png`. Hide anything private first: this picture's access
key is already black.

**2. Next to it, make a file** called `from-screenshots.video.json`:

```json
{
  "title": "Change your email address",
  "voice": { "name": "Heart (natural, American, female)" },
  "scenes": [
    { "kind": "card", "role": "intro", "title": "Change your *email* address", "subtitle": "Team Tasks help",
      "narration": "Change your email address in three clicks." },
    { "kind": "image", "image": "settings-window.png", "caption": "Profile, Email, Save",
      "narration": "Open your Profile. Click the Email box and type the new address. Then click Save.",
      "overlays": [
        { "type": "pointer", "x": 800, "y": 600, "toX": 180, "toY": 112, "click": "left", "at": { "word": "Profile" } },
        { "type": "pointer", "toX": 810, "toY": 416, "click": "left", "at": { "word": "Email" } },
        { "type": "text", "text": "Type the new address here.", "place": "top", "at": { "word": "type" } },
        { "type": "pointer", "toX": 1110, "toY": 800, "click": "left", "at": { "word": "Save" } }
      ] },
    { "kind": "card", "role": "outro", "title": "That's it!", "subtitle": "Change your email address",
      "narration": "That is all." }
  ]
}
```

What the parts mean:

| Part | Meaning |
|---|---|
| `"kind": "image"` | a scene that shows a picture file |
| `"type": "pointer"` | a pointer that glides from `x`, `y` to `toX`, `toY` like a person's hand; `"click": "left"` clicks there, with a ripple and a click sound |
| `x`, `y`, `toX`, `toY` | places in the picture, in its own pixels: across from the left edge, then down from the top. Most picture editors show the pointer's position in pixels |
| `"at": { "word": "Save" }` | starts when that word is said, so the click comes with the words |
| `"type": "text"` | a short note on the screen |
| `*email*` in a title | the accent word, drawn in the accent colour |

**3. Check it and make it.**

```powershell
ClickTrail video check from-screenshots.video.json
```

```powershell
ClickTrail video render from-screenshots.video.json --out from-screenshots.mp4
```

The pointer clicks **Profile**, **Email** and **Save** as each word is said:

<img src="tutorial/screenshot-video.jpg" width="720" alt="A video made from one screenshot: the pointer clicks Save, with the note at the top and the caption Profile, Email, Save.">

For a video in another language, change the words and the voice: natural voices speak Spanish, French, Italian,
Brazilian Portuguese and Hindi as well as English. Run `ClickTrail video voices` to list the voices on your computer.

## Part 7: Share it

* Put the **PDF** on the help page.
* Post the **MP4** with its `.srt` captions. Before you put it on a video site, read `change-email.publish.txt`.
* For a chat that does not play videos, save the steps as **Animated GIF made from the steps (\*.gif)**. GIFs are kept
  to 960 pixels wide and 10 frames a second, so they stay small.
* Copy one step into a chat or a ticket with the **Copy** link next to it.

## Where to go next

* [User guide](USER-GUIDE.md): every feature, with a list of common tasks at the top.
* [README: make a video from one file](../README.md#make-a-video-from-one-file): code, diagrams and charts, with no
  recording at all.
* `ClickTrail video guide`: the full video format, with recipes.
* [Use it with an AI assistant](USER-GUIDE.md#use-with-ai-assistants): an assistant can write, check and make videos
  for you.
