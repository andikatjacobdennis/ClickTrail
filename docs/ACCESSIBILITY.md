# Accessibility

ClickTrail is made to be used with a screen reader, without a mouse, with large text and in a contrast theme. This page
says what works, how it is checked, and what nobody has tried yet.

## What works

| You need | What ClickTrail does |
|---|---|
| **To work without a mouse** | Tab reaches everything that can be used, in the order in which it is read. Alt with an underlined letter goes straight to a button or box, and no letter stands twice in a window or menu. `Ctrl+K` finds any command by its name. `Ctrl+Tab` goes from page to page in Settings. Every key can be changed. |
| **To draw an area without a mouse** | The screenshot editor, the area to record and the area of a comment are drawn with the arrow keys: they move a cross (10 points; with Ctrl 100, with Shift 1), Home, End, Page Up and Page Down go to the edges, Enter or Space begins the area and ends it, Esc gives it up. In the comment window, F6 goes to the screen. |
| **To hear what is on the screen** | Every button, box, list and picture has a name. Headings are marked as headings. Messages that change by themselves (what is being saved, what was found, what went wrong) are read out when they change. The command chosen in `Ctrl+K` and the pages of the quick tour are read out too. |
| **Larger text** | Every window, menu and tip follows the text size of the system (Windows Settings, Accessibility, Text size), from 100 to 225 %, also when it is changed while ClickTrail runs. A window never becomes larger than the screen: what has no room scrolls, and rows of buttons take a second line. The video editor shows many things at once, so it grows only as far as they all fit. |
| **More contrast** | With a contrast theme ClickTrail uses only the colours of that theme, and changes with it at once. The video editor's stage stays black, as a video needs it. |
| **Videos that everybody can follow** | Captions, a voice for the pictures, slower narration and a high-contrast copy: see [the user guide](USER-GUIDE.md#professional-tutorial-videos-and-playlists). |

## How it is checked

The tests draw every window in every look: classic, modern light, modern dark and a contrast theme (most of them in a dark
and in a light one). Each picture is then looked through as somebody would meet it who cannot see it well or cannot use a
mouse. A test fails when it finds one of these:

* something that can be used has no name, or its name is the name of a class or a letter with a mark
* a picture has no words for those who do not see it
* the keyboard cannot reach something, one does not see where the keyboard is, or a page that is too long cannot be moved with keys
* one Alt letter belongs to two things in the same window
* text stands out less than **4.5 : 1** from what is behind it (3 : 1 for large text and for signs without words)
* something to click is smaller than **24 by 24** and too close to the next one
* words are cut off, hidden or shortened without a way to read the rest

These are the numbers of the Web Content Accessibility Guidelines 2.2, level AA. The same is done once more with every window
in the room that is left on a small screen (1366 by 768) with text of twice the size.

## What nobody has tried yet

* ClickTrail was never used with a real screen reader. The names and messages that one would read are checked, but not how they sound.
* The contrast themes in the tests are made-up sets of colours. The system itself was not switched to a contrast theme, and
  its text size was not changed.
* Drawing freehand on the drawing board needs a mouse or a pen. A drawing is a text file, so shapes, arrows and words can
  also be written into it.
* **Film your face** in the video editor needs a camera that sees your face. What a character does can also be written as steps
  of its scene: looking, nodding, waving, feelings.
* Guides saved as PDF have bookmarks, but no hidden structure for screen readers. Web pages and DOCX documents have headings and
  words for every picture, so choose those for somebody who has a guide read out.

If something is hard to use, please [report it](https://github.com/andikatjacobdennis/ClickTrail/issues).

## For developers: a new window

A window is looked through as soon as a test draws it with `ReviewRenderingTests.Snapshot`. These parts make it right:

* `TextSize.Grow` (a window made in code) or `LayoutTransform="{DynamicResource TextScale}"` (a page in XAML): the text size of the system
* `LongPage.Name` on a `ScrollViewer`: the page can be moved with the keyboard while it is longer than its place
* `BesideOrBelow`: two things next to each other, or one below the other when there is no room
* `LiveTexts` and `ReadOut`: messages that a screen reader reads out
* `DragSurface`: an area that can be drawn with the mouse and with the arrow keys
* colours only from the dictionaries in `Themes`, so that a contrast theme can change all of them
