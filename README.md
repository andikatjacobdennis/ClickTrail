# ClickTrail

**Turn what you do on screen into step-by-step guides — free, local and private.**

ClickTrail records your clicks and shortcuts in any Windows app, takes a screenshot of each step with the
clicked control highlighted, writes a description from UI Automation ("Click 'Save' button in Notepad") and
lets you review, redact and export the result as Markdown or a ZIP. It has a modern Windows 11 look with
light and dark themes; the compact classic toolbar is still available as an option.
Where it is heading — PDF/Word/HTML export, automatic redaction, video and coding tutorials — is in
[docs/ROADMAP.md](docs/ROADMAP.md).

> ClickTrail is an independent alternative to Microsoft's deprecated Steps Recorder (`psr.exe`). It is not made,
> endorsed or supported by Microsoft, and it does not launch or embed `psr.exe`; all recording, capture and
> export code is in this repository. The icon and all artwork are original.
>
> "ClickTrail" was chosen after a web search found no existing product of that name; run a formal trademark search
> (for example USPTO / EUIPO) before publishing it commercially.

![Recorder toolbar](docs/screenshots/implementation/01-toolbar-idle.png)

## Build and run

Requirements: Windows 10 1809+ or Windows 11 (x64), [.NET SDK 10.0](https://dotnet.microsoft.com/) (10.0.100 or later feature band; `global.json` rolls forward).

```bash
dotnet build ClickTrail.sln -c Release
```

```bash
dotnet run --project src/ClickTrail.App -c Release
```

The executable is `src/ClickTrail.App/bin/Release/net10.0-windows/ClickTrail.exe`. No administrator
rights are needed. A self-contained build can be produced with:

```bash
dotnet publish src/ClickTrail.App -c Release -r win-x64 --self-contained true -o artifacts/publish
```

## Using it

| Action | Toolbar | Keys |
|---|---|---|
| Start recording | **Start Record** | Alt+A |
| Pause / resume | **Pause Record** / **Resume Record** | Alt+U / Alt+S |
| Highlight an area and comment | **Add Comment** | Alt+C |
| Stop and review | **Stop Record** | Alt+O |
| Help, About, Settings | **?** drop-down | — |

After **Stop Record** the window becomes the review: each step with its time, description, comment and
screenshot (click a screenshot to enlarge it; Left/Right move between steps). **Save** offers:

| File type | Result |
|---|---|
| ZIP File (*.zip) | `name.zip` containing `name.mht`, a genuine MHTML (RFC 2557) document — the reference format |
| Markdown with screenshots folder (*.md) | `name/name.md` + `name/screenshots/step-0001.png` … (the addition) |
| Markdown in ZIP File (*.zip) | the same Markdown folder inside `name.zip`, relative paths preserved |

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

## Editing before sharing (added feature)

In the review, each step has **Redact...** and **Remove** links. **Remove** deletes the step and its screenshot
(after confirmation) and renumbers the remaining steps. **Redact...** opens the screenshot: drag over areas to hide,
then **Apply Redaction**; the covered pixels are permanently replaced with solid black in the recording and in
everything saved from it (no blur, which can leak text). Redacted screenshots are labelled in the review, Markdown
and MHTML. Edits mark the recording as unsaved; they are unavailable while recording or saving.

If Steps Recorder closes unexpectedly, the next start offers to recover the unsaved recording.

## What is recorded — privacy

* Left/right/middle clicks, double-clicks (one step, not two), drags, scrolling (grouped), keyboard
  **shortcuts** (Ctrl/Alt/Win chords) and navigation/command keys (Enter, Tab, Esc, arrows, F-keys, Delete…),
  grouped when repeated, and your comments.
* **Not recorded:** typed text, passwords, clipboard contents, raw keystroke streams, values of text boxes, and
  the accessible names of password and text fields (some applications put typed text there).
  The keyboard hook reads only virtual-key codes; anything that is typing is discarded immediately.
* **Screenshots show whatever is on the screen**, including text you typed into other applications and
  other private information. Review a recording before sharing it, or set *Enable screen capture* to *No*.
* Everything stays on this computer. There is no telemetry, network access, background recording or
  automatic start. Working data lives in `%LOCALAPPDATA%\ClickTrail\Sessions` and is deleted after a
  verified save when you leave the review, or when you discard a recording. The error log
  (`%LOCALAPPDATA%\ClickTrail\Logs`) contains only exception types and codes.
* Windows security boundaries are respected: windows running as administrator, UAC prompts and the lock
  screen cannot be observed or captured; such steps are missing or shown without a screenshot, with the reason.

## Tests

```bash
dotnet test tests/ClickTrail.Tests
```

```bash
dotnet test tests/ClickTrail.IntegrationTests
```

Last run (Windows 11 Pro 10.0.26200, 1 monitor, 1920×1080 at 100%): **254/254 unit** and **17/17 Windows
integration** tests passed; the end-to-end harness `tools/Run-EndToEndDemo.ps1` completed. Details and the
checks that remain pending are in [docs/VERIFICATION.md](docs/VERIFICATION.md).

## Documentation

* [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) — layers, recording pipeline, state machine, coordinate spaces, persistence
* [docs/REFERENCE_SPEC.md](docs/REFERENCE_SPEC.md) — visual reference baseline, measured vs. assumed values
* [docs/VERIFICATION.md](docs/VERIFICATION.md) — test results, manual checklist, known limitations
* [docs/DEPENDENCIES.md](docs/DEPENDENCIES.md) — pinned packages and licences
