<p align="center">
  <img src="docs/readme/hero.jpg" width="100%"
       alt="ClickTrail: Record once. Share a guide and a video. A review of recorded steps beside a class diagram from a ClickTrail video.">
</p>

<h1 align="center">ClickTrail</h1>

<p align="center">
  <b>Do a task on screen once. Get a step-by-step guide and a finished tutorial video.</b><br>
  Free · Works offline · Your recordings stay on your computer · Windows 10 and 11
</p>

<p align="center">
  <a href="https://github.com/andikatjacobdennis/ClickTrail/releases/latest"><b>Download</b></a> ·
  <a href="#get-started-in-three-steps">Get started</a> ·
  <a href="#make-a-video-from-one-file">Make a video</a> ·
  <a href="#the-video-editor">Video editor</a> ·
  <a href="#what-a-video-can-show">Gallery</a> ·
  <a href="docs/TUTORIAL.md">Tutorial</a> ·
  <a href="docs/USER-GUIDE.md">User guide</a> ·
  <a href="docs/ROADMAP.md">Roadmap</a>
</p>

---

## What ClickTrail does

<table>
<tr>
<td width="50%" valign="top">

### A guide from every recording

Click through a task once. ClickTrail turns each click and shortcut into a step: a short sentence, such as
*User left-clicked “Save” in Team Tasks*, and a screenshot with the clicked control marked in green.

Then change the words, hide private parts and save the guide as **PDF**, **DOCX**, a **web page**,
**Markdown**, **plain text** or a **video**.

</td>
<td width="50%" valign="top">

### A video from one file

Write one short file, or ask an AI assistant to write it. ClickTrail draws a finished tutorial video from it:
code typed line by line, diagrams that lay themselves out, charts, maths on a board, data structures that move,
music and captions.

Before drawing, ClickTrail checks the video: its pace, spelling, private details, colours, and how its
text reads on a phone.

</td>
</tr>
</table>

## Get started in three steps

### 1. Install

Download the setup, `ClickTrail-Setup-<version>-x64.exe`, from the
[**latest release**](https://github.com/andikatjacobdennis/ClickTrail/releases/latest) and run it. It installs ClickTrail for
you alone, needs no administrator rights and adds it to the Start menu. ClickTrail brings its own runtime, so nothing else is
needed. You need Windows 10 (1809 or later) or Windows 11 on x64.

If you prefer an MSI package, download `ClickTrail-<version>-x64.msi` instead and open it. It installs the same program in
the same way. Use one or the other, not both.

If you do not want to install anything, unpack `ClickTrail-Portable-<version>-x64.zip` and start `ClickTrail.exe`. This copy
keeps its settings and recordings beside itself.

The setup is not signed yet, so Windows may say that it does not know the publisher. Choose **More info**, then
**Run anyway**. To build the setup yourself, see [Build from source](#build-from-source).

### 2. Record

Press **Start Record** (or Alt+A) and do the task as you always do. Each click and shortcut becomes a step.
Press **Stop Record** (Alt+O) when you are done. You can also start, pause and stop from any program with
Ctrl+Alt+F9, F10 and F11.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/screenshots/clicktrail/toolbar-dark.png">
  <img src="docs/screenshots/clicktrail/toolbar-light.png" alt="The ClickTrail toolbar: Start Record, Stop Record, Add Comment and help.">
</picture>

ClickTrail never records passwords or the clipboard, and the text you type only if you turn that on.

### 3. Review and save

The review shows every step with its screenshot. Change the words, drag steps into a new order, add notes, and
hide private parts with **Redact...**. Then **Save**. Every format is free, with no limits.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/readme/review-dark.png">
  <img src="docs/readme/review-light.png" width="100%"
       alt="The review: three recorded steps down the left; the first step's screenshot with the Profile item marked in green and the access key hidden with a black box.">
</picture>

**Next:** the [tutorial](docs/TUTORIAL.md) follows one task from recording to a PDF guide and a narrated video,
with a picture of every step. It also shows how to make a video from a screenshot you already have.

## Make a video from one file

A video is a list of scenes in one JSON file. This one has a title card, code, a sequence diagram, a chart and a
closing card ([docs/sample/first-video/first.video.json](docs/sample/first-video/first.video.json)):

```json
{
  "title": "My first video",
  "music": { "style": "upbeat" },
  "scenes": [
    { "kind": "card", "role": "intro", "title": "Hello, *ClickTrail*", "subtitle": "My first video", "seconds": 3 },
    { "kind": "code", "title": "Hello.cs", "language": "csharp", "seconds": 5,
      "code": "var name = \"Asha\";\nConsole.WriteLine($\"Hello, {name}!\");" },
    { "kind": "diagram", "title": "How an order is paid", "seconds": 6,
      "diagram": { "type": "sequence", "text": [ "User -> Shop: order", "Shop -> Bank: pay", "Bank --> Shop: approved", "Shop --> User: receipt" ] } },
    { "kind": "chart", "title": "Orders each month", "seconds": 5,
      "chart": { "type": "column", "labels": [ "Jan", "Feb", "Mar" ], "series": [ { "name": "Orders", "values": [ 12, 19, 27 ] } ] } },
    { "kind": "card", "role": "outro", "title": "Thanks for watching", "seconds": 3 }
  ]
}
```

In PowerShell, give ClickTrail a short name once:

```powershell
Set-Alias ClickTrail "$env:LOCALAPPDATA\Programs\ClickTrail\ClickTrail.exe"
```

Check the video, then draw it. Checking takes seconds; `--out` also writes a page with a picture of each problem it finds.

```powershell
ClickTrail video check first.video.json --out checks.html
```

```powershell
ClickTrail video render first.video.json --out first.mp4
```

You get `first.mp4` (24 seconds, Full HD, with music), and beside it its captions, chapters and a loudness report.
To learn the whole format, run `ClickTrail video guide`, or read the schema
[docs/schema/clicktrail.video.v1.json](docs/schema/clicktrail.video.v1.json).

## The video editor

You can also make the video on screen. Select **Videos** on the toolbar (Ctrl+E): scenes and their words on the left, the
picture in the middle, everything on a timeline below.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/readme/editor-dark.png">
  <img src="docs/readme/editor-light.png" width="100%"
       alt="The video editor: six scenes as pictures, the preview of a hash table being filled, the words of the scene, and a timeline with chapters, scenes, words, voice, steps, elements and overlays.">
</picture>

* **Edit by the words.** Take a word out of the text, and it goes from your recording too.
* **Record your voice** scene by scene, or let ClickTrail read the words. What you say while you record can be written
  down as text and captions, on your own computer.
* **Drag anything** on the timeline: it stays tied to the word it lands on.
* **Check** lists what to put right, each with a click to its place.

The editor and the file are the same video. Use the editor, a text editor and an AI assistant in any order. More in
[The video editor](docs/USER-GUIDE.md#the-video-editor).

## What a video can show

Every picture below is a frame of one five-minute video, drawn by ClickTrail from one file:
[docs/sample/showcase/showcase.video.json](docs/sample/showcase/showcase.video.json).

<table>
<tr>
<td width="33%" valign="top"><img src="docs/readme/clicks-and-typing.jpg" alt="A settings screen, zoomed in on the Email box as an address is typed"><br><b>Screens.</b> The pointer glides, clicks ripple, typing appears and the camera zooms in.</td>
<td width="33%" valign="top"><img src="docs/readme/private-details.jpg" alt="The settings screen with the access key blurred, a spotlight on Save and a hand-drawn circle"><br><b>Private details.</b> Keys are blurred, a spotlight finds the button, a pen circles the picture.</td>
<td width="33%" valign="top"><img src="docs/readme/code.jpg" alt="A C# class with two lines highlighted"><br><b>Code.</b> Typed line by line, with highlighted lines and before-and-after changes.</td>
</tr>
<tr>
<td valign="top"><img src="docs/readme/memory.jpg" alt="Three lines of code above the stack and the heap, with the values they set"><br><b>Memory.</b> The stack and the heap, with each value lit as its line runs.</td>
<td valign="top"><img src="docs/readme/uml-classes.jpg" alt="A class diagram: Animal, the interface Pet, Cat, Dog, Owner, Shelter and Tail"><br><b>UML.</b> Class, sequence, state, activity and table diagrams, laid out for you.</td>
<td valign="top"><img src="docs/readme/architecture.jpg" alt="A browser, a gateway, an orders service, a cache and a database inside a cloud zone"><br><b>Architecture.</b> Services in zones, and requests that travel between them.</td>
</tr>
<tr>
<td valign="top"><img src="docs/readme/chart-3d.jpg" alt="Columns in depth comparing shop and online sales by year"><br><b>Charts.</b> Columns, lines, donuts and scatter plots, flat or in depth.</td>
<td valign="top"><img src="docs/readme/maths.jpg" alt="The quadratic formula and a sum, written on a whiteboard"><br><b>Maths.</b> Formulas written by a pen or in chalk, then wiped with a duster.</td>
<td valign="top"><img src="docs/readme/shortest-paths.jpg" alt="A weighted graph with the shortest path from A to F lit"><br><b>Data structures.</b> Sorts, searches, trees, hash tables and graphs that move.</td>
</tr>
<tr>
<td valign="top"><img src="docs/readme/flow.jpg" alt="Orders moving through four stations on a 3D line"><br><b>Flows in depth.</b> Work moving through a 3D line, to show where it piles up.</td>
<td valign="top"><img src="docs/readme/game.jpg" alt="A pixel-art hero on a brick ledge collecting a gem"><br><b>Games.</b> Pixel sprites that run, jump and collect points.</td>
<td valign="top"><img src="docs/readme/characters.jpg" alt="Two people in a classroom; one hands the other a book"><br><b>Characters.</b> People who walk, wave, point, jump and hand things over.</td>
</tr>
</table>

## Use it with an AI assistant

ClickTrail has a built-in MCP server. Add it to your assistant's MCP settings:

```json
{ "mcpServers": { "clicktrail": { "command": "%LOCALAPPDATA%\\Programs\\ClickTrail\\ClickTrail.exe", "args": ["mcp"] } } }
```

The assistant can then read your recordings, search their steps, write a video from a script, check it and draw
it. Texts are always masked, and a screenshot is sent only after its words were read on your computer and nothing
private was found. More in [Use with AI assistants](docs/USER-GUIDE.md#use-with-ai-assistants).

## Private by design

* **Not recorded:** passwords and the clipboard, ever; the text you type and the text in terminals and code editors,
  unless you turn it on in the settings.
* **Stays on your computer:** no account and no telemetry. The only downloads are two optional packs, natural voices and
  speech to text, and only when you ask for them. ClickTrail looks for a new version only when you ask, and sends nothing
  about you when it does. An optional **text helper**, off unless you turn it on, sends the texts you ask about to a
  language model that you choose (one on this computer, or an address with your own key) to write them more clearly or
  in another language; private details are taken out first, and you see every text before it is used.
* **Checked before you share:** keys, tokens, email addresses, card numbers and more are found in the texts, page
  addresses and screenshots, offline.
* **Hidden for good:** a redaction changes the picture itself, and earlier versions of it are deleted.

## For more people

* **In your language:** the windows and the guides you record are in English, German, Spanish, French, Portuguese (Brazil)
  or Hindi, and [any other language can be added](docs/USER-GUIDE.md#the-language-of-the-windows) with one file. A computer
  translated them: corrections are welcome.
* **With keyboard, screen reader or large text:** everything but drawing freehand works without a mouse, and every window
  follows the text size and the contrast theme of Windows. More in [Accessibility](docs/ACCESSIBILITY.md).

## Common commands

| To do this | Run this |
|---|---|
| Save a recording as a PDF | `ClickTrail export guide.ctrail --format pdf` |
| Save every guide of a folder as DOCX and PDF | `ClickTrail export guides --format docx,pdf --folder out` |
| Read the video format and recipes | `ClickTrail video guide` |
| Check a video before drawing it | `ClickTrail video check my.video.json` |
| Draw a video | `ClickTrail video render my.video.json --out my.mp4` |
| Draw a vertical short (1080 × 1920) | `ClickTrail video render my.video.json --out short.mp4 --preset short` |
| Keep a video under 25 MB | `ClickTrail video render my.video.json --out small.mp4 --megabytes 25` |
| Write down what is said in a sound file or video | `ClickTrail video transcribe talk.mp4 --out talk.srt` |
| Start the server for AI assistants | `ClickTrail mcp` |

Every command and option: [Command line](docs/USER-GUIDE.md#command-line).

## Build from source

You need Windows 10 (1809 or later) or Windows 11 on x64, and the .NET 10 SDK.

```powershell
dotnet build ClickTrail.sln -c Release
```

```powershell
dotnet test tests/ClickTrail.Tests
```

```powershell
dotnet run --project src/ClickTrail.App -c Release
```

To build the setup, the MSI package, the portable ZIP and a manifest for the package manager of Windows, which are written
to `artifacts/installer` (the MSI needs devenv with the Installer Projects extension; add `-NoMsi` to leave it out):

```powershell
pwsh -File installer/build-installer.ps1
```

## Learn more

* [Tutorial](docs/TUTORIAL.md): one task, step by step, from recording to a guide and a video.
* [User guide](docs/USER-GUIDE.md): every feature in detail, from recording to playlists of videos.
* [Accessibility](docs/ACCESSIBILITY.md): keyboard, screen reader, large text and contrast themes, and what was not tried yet.
* [Samples](docs/sample/README.md): recordings and video files to open and try.
* [Video format](docs/schema/clicktrail.video.v1.json): every scene kind, overlay and setting.
* [How diagrams are laid out](docs/uml/layout.md): the layout methods, and the papers they come from.
* [Architecture](docs/ARCHITECTURE.md), [Verification](docs/VERIFICATION.md),
  [Dependencies](docs/DEPENDENCIES.md) and the [Roadmap](docs/ROADMAP.md).

## Licence

ClickTrail is free and open source, under the [MIT licence](LICENSE). You may use it, change it and pass it on, also at
work and for money, as long as the copyright line and the licence text stay with it. The packages inside have licences of
their own: see [the notices](THIRD-PARTY-NOTICES.txt).

<sub>ClickTrail is an independent project. It does not launch or embed any other program; all recording, capture
and export code is in this repository. The icon and all artwork are original.</sub>
