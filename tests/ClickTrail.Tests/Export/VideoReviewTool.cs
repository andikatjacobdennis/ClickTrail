using System.Windows.Media.Imaging;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>
/// A review helper, not a check: with CT_REVIEW_VIDEO set to an MP4 and CT_SNAPSHOT_DIR to a folder, it saves frames at
/// the seconds listed in CT_REVIEW_TIMES (comma separated), so a rendered video can be looked at frame by frame.
/// </summary>
public sealed class VideoReviewTool
{
    [Fact]
    public async Task Frames_of_a_rendered_video_for_review()
    {
        var video = Environment.GetEnvironmentVariable("CT_REVIEW_VIDEO");
        var dir = Environment.GetEnvironmentVariable("CT_SNAPSHOT_DIR");
        if (string.IsNullOrEmpty(video) || string.IsNullOrEmpty(dir) || !File.Exists(video)) return;
        var times = (Environment.GetEnvironmentVariable("CT_REVIEW_TIMES") ?? "1")
            .Split(',', StringSplitOptions.RemoveEmptyEntries).Select(t => double.Parse(t, System.Globalization.CultureInfo.InvariantCulture));
        var file = await global::Windows.Storage.StorageFile.GetFileFromPathAsync(Path.GetFullPath(video));
        var clip = await global::Windows.Media.Editing.MediaClip.CreateFromFileAsync(file);
        var composition = new global::Windows.Media.Editing.MediaComposition();
        composition.Clips.Add(clip);
        File.WriteAllText(Path.Combine(dir, "review-duration.txt"), clip.OriginalDuration.TotalSeconds.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture));
        foreach (var t in times)
        {
            using var thumb = await composition.GetThumbnailAsync(TimeSpan.FromSeconds(t), 1280, 720, global::Windows.Media.Editing.VideoFramePrecision.NearestFrame);
            using var stream = System.IO.WindowsRuntimeStreamExtensions.AsStreamForRead(thumb);
            var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(frame));
            using var fs = File.Create(Path.Combine(dir, $"review-{t:000.0}.png"));
            enc.Save(fs);
        }
    }
}
