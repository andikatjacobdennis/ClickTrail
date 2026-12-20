using System.Windows.Media.Imaging;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>
/// A review helper, not a check: with CT_REVIEW_VIDEO set to an MP4 and CT_SNAPSHOT_DIR to a folder, it saves frames at
/// the seconds listed in CT_REVIEW_TIMES (comma separated), so a rendered video can be looked at frame by frame;
/// CT_REVIEW_SIZE sets their size ("1920x1080" to see a full HD video at full size; 1280x720 when not set).
/// </summary>
public sealed class VideoReviewTool
{
    [Fact]
    public async Task Frames_of_a_rendered_video_for_review()
    {
        var video = Environment.GetEnvironmentVariable("CT_REVIEW_VIDEO");
        var dir = Environment.GetEnvironmentVariable("CT_SNAPSHOT_DIR");
        if (string.IsNullOrEmpty(video) || string.IsNullOrEmpty(dir) || !File.Exists(video)) return;
        var size = (Environment.GetEnvironmentVariable("CT_REVIEW_SIZE") ?? "1280x720").Split('x');
        uint width = uint.Parse(size[0]), height = uint.Parse(size[1]);
        var times = (Environment.GetEnvironmentVariable("CT_REVIEW_TIMES") ?? "1")
            .Split(',', StringSplitOptions.RemoveEmptyEntries).Select(t => double.Parse(t, System.Globalization.CultureInfo.InvariantCulture));
        var file = await global::Windows.Storage.StorageFile.GetFileFromPathAsync(Path.GetFullPath(video));
        var clip = await global::Windows.Media.Editing.MediaClip.CreateFromFileAsync(file);
        var composition = new global::Windows.Media.Editing.MediaComposition();
        composition.Clips.Add(clip);
        File.WriteAllText(Path.Combine(dir, "review-duration.txt"), clip.OriginalDuration.TotalSeconds.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture));
        foreach (var t in times)
        {
            using var thumb = await composition.GetThumbnailAsync(TimeSpan.FromSeconds(t), (int)width, (int)height, global::Windows.Media.Editing.VideoFramePrecision.NearestFrame);
            using var stream = System.IO.WindowsRuntimeStreamExtensions.AsStreamForRead(thumb);
            var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(frame));
            using var fs = File.Create(Path.Combine(dir, $"review-{t:000.0}.png"));
            enc.Save(fs);
        }
    }

    /// <summary>
    /// With CT_PREVIEW_JSON set to a composition and CT_SNAPSHOT_DIR to a folder, saves a frame from the middle and
    /// the end of every scene (narration timed at about 2.3 words a second), before any voice is made, and one a
    /// second into each key term's label and two into each countdown; with CT_PREVIEW_SVG set to a folder, saves each SVG picture in it as a PNG.
    /// </summary>
    [Fact]
    public async Task Frames_of_a_composition_and_pictures_before_rendering()
    {
        var dir = Environment.GetEnvironmentVariable("CT_SNAPSHOT_DIR");
        if (string.IsNullOrEmpty(dir)) return;
        if (Environment.GetEnvironmentVariable("CT_PREVIEW_SVG") is { Length: > 0 } pictures && Directory.Exists(pictures))
            foreach (var svg in Directory.GetFiles(pictures, "*.svg"))
            {
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(ClickTrail.Windows.SvgPicture.Load(svg, 800)));
                using var fs = File.Create(Path.Combine(dir, Path.GetFileNameWithoutExtension(svg) + ".png"));
                enc.Save(fs);
            }
        if (Environment.GetEnvironmentVariable("CT_PREVIEW_JSON") is not { Length: > 0 } json || !File.Exists(json)) return;
        var c = ClickTrail.Core.Video.VideoComposition.FromJson(File.ReadAllText(json));
        c.ResolvePaths(Path.GetDirectoryName(Path.GetFullPath(json))!);
        c = ClickTrail.Core.Video.Restructure.Apply(c);   // the cold open, recaps and goals cards, as a render adds them
        c.Canvas.Resolution = Environment.GetEnvironmentVariable("CT_PREVIEW_RESOLUTION") is { Length: > 0 } size ? size : "HD";
        c.Canvas.Width = null;
        c.Canvas.Height = null;
        var spoken = new Dictionary<int, double>();
        for (int i = 0; i < c.Scenes.Count; i++)
            if (c.Scenes[i].Narration is { Length: > 0 } n)
                spoken[i] = n.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length / 2.3 + 0.8 * System.Text.RegularExpressions.Regex.Matches(n, @"\[pause\]").Count;
        var timeline = new ClickTrail.Core.Video.CompositionTimeline(c, spoken);
        File.WriteAllText(Path.Combine(dir, "preview-duration.txt"), timeline.Duration.ToString("0", System.Globalization.CultureInfo.InvariantCulture));
        // Where each scene starts and how long it lasts, to see which scenes to shorten.
        File.WriteAllLines(Path.Combine(dir, "preview-lengths.txt"), Enumerable.Range(0, c.Scenes.Count).Select(i => string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"{i + 1,3} {TimeSpan.FromSeconds(timeline.Starts[i]):m\\:ss} {timeline.Lengths[i],6:0.0} s  {c.Scenes[i].Kind,-9} {c.Scenes[i].Label ?? c.Scenes[i].Title}")));
        using var r = new ClickTrail.Windows.CompositionRenderer(timeline, new Dictionary<int, string>(), new Dictionary<int, ClickTrail.Core.Model.PixelPoint?>(),
            speech: new float[timeline.FrameCount + 1]);
        var (w, h) = c.Size;
        // CT_PREVIEW_AT: where in each scene to take frames, as parts of its length ("0.2,0.5,0.95"); a and b by default.
        var points = Environment.GetEnvironmentVariable("CT_PREVIEW_AT") is { Length: > 0 } list
            ? list.Split(',').Select((p, k) => (((char)('a' + k)).ToString(), double.Parse(p, System.Globalization.CultureInfo.InvariantCulture))).ToArray()
            : new[] { ("a", 0.5), ("b", 0.95) };
        for (int i = 0; i < c.Scenes.Count; i++)
            foreach (var (name, at) in points)
            {
                double time = timeline.Starts[i] + timeline.Lengths[i] * at;
                var px = await r.RenderAsync((int)(time * c.Canvas.Fps));
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(BitmapSource.Create(w, h, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, px, w * 4)));
                using var fs = File.Create(Path.Combine(dir, $"scene-{i + 1:00}{name}.png"));
                enc.Save(fs);
            }
        int t = 0;
        foreach (var (_, at) in timeline.TermTimes())
        {
            if (at is not { } when) continue;
            var px = await r.RenderAsync((int)((when + 1) * c.Canvas.Fps));
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(BitmapSource.Create(w, h, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, px, w * 4)));
            using var fs = File.Create(Path.Combine(dir, $"term-{++t:00}.png"));
            enc.Save(fs);
        }
        int rings = 0;
        for (int i = 0; i < c.Scenes.Count; i++)
            foreach (var mark in timeline.Countdowns(i))
            {
                var px = await r.RenderAsync((int)((timeline.Starts[i] + mark.Start + 2) * c.Canvas.Fps));
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(BitmapSource.Create(w, h, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, px, w * 4)));
                using var fs = File.Create(Path.Combine(dir, $"countdown-{++rings:00}.png"));
                enc.Save(fs);
            }
        // The checks made before rendering, as check_video gives them.
        var checks = new System.Text.StringBuilder();
        foreach (var n in ClickTrail.Core.Video.ContentChecks.Opening(timeline).Concat(ClickTrail.Core.Video.ContentChecks.Spellings(c))
                     .Concat(ClickTrail.Core.Video.ContentChecks.Busy(timeline)).Concat(ClickTrail.Core.Video.ContentChecks.ColourBlind(c))
                     .Concat(ClickTrail.Core.Video.ContentChecks.Brackets(c))
                     .Concat(ClickTrail.Core.Video.ContentChecks.Misspellings(c, ClickTrail.Windows.SystemSpelling.For(c.Language)))
                     .Concat(ClickTrail.Core.Video.ContentChecks.PrivateDetails(c, timeline)))
            checks.Append(n.Kind).Append(": ").AppendLine(n.Text);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        using (var look = new ClickTrail.Windows.CompositionRenderer(timeline, new Dictionary<int, string>(), new Dictionary<int, ClickTrail.Core.Model.PixelPoint?>()))
            foreach (var p in ClickTrail.Windows.LookCheck.Find(timeline, look))
                checks.Append(p.Kind).Append(": scene ").Append(p.Scene + 1).Append(" at ").Append(p.Time.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)).Append(" s: ").AppendLine(p.Text);
        checks.Append("look check took ").Append(watch.Elapsed.TotalSeconds.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)).AppendLine(" s");
        File.WriteAllText(Path.Combine(dir, "checks.txt"), checks.ToString());
        // The whole check, as check_video gives it, with its page.
        var studio = new ClickTrail.Export.Ai.VideoStudio(new ClickTrail.Windows.VideoWriter() { CacheFolder = null });
        var again = ClickTrail.Core.Video.VideoComposition.FromJson(File.ReadAllText(json));
        again.ResolvePaths(Path.GetDirectoryName(Path.GetFullPath(json))!);
        File.WriteAllText(Path.Combine(dir, "check-report.txt"), studio.Check(again, measure: false, page: Path.Combine(dir, "checks.html")));
    }
}
