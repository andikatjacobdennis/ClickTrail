# Samples

Files to open, read and try. Each one was made with ClickTrail. The commands use the alias from the
[README](../../README.md#make-a-video-from-one-file); run them in the sample's folder.

| Folder | What it is | Try |
|---|---|---|
| [change-email](change-email) | The recording from the [tutorial](../TUTORIAL.md) (three clicks, the access key hidden), the video made from it, and the video's file. | Open `change-email.ctrail` in ClickTrail, or run `ClickTrail video render change-email.video.json --out my.mp4` |
| [from-screenshots](from-screenshots) | A video made from one screenshot: a pointer clicks as each word is said. [Tutorial, part 6](../TUTORIAL.md#part-6-make-a-video-from-a-screenshot-you-already-have). | `ClickTrail video render from-screenshots.video.json --out my.mp4` |
| [first-video](first-video) | The first video from the [README](../../README.md#make-a-video-from-one-file): a title, code, a sequence diagram and a chart. | `ClickTrail video render first.video.json --out my.mp4` |
| [showcase](showcase) | The five-minute tour of everything a video can show, in 33 scenes. The README's gallery comes from it. | `ClickTrail video check showcase.video.json` |
| [Sample Recording](Sample%20Recording) | A guide saved as Markdown with its screenshots folder, from an early recording. The two ZIP files beside it are the same guide as a web archive and as Markdown. | Open `Sample Recording.md` |

## Watch the change-email video

Made from `change-email.ctrail` and `change-email.video.json` (16 seconds, with sound):

https://github.com/user-attachments/assets/7bd3a9cd-a6c8-48a6-b337-99d0ad1adcd5

Check any video file before you make it: `ClickTrail video check <file> --out checks.html` writes a page of the checks.
