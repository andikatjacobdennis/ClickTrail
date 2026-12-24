using System.Runtime.InteropServices.WindowsRuntime;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Model;
using ClickTrail.Core.Video;
using Windows.Media.Editing;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Windows.Storage;

namespace ClickTrail.Windows;

/// <summary>
/// Looks into a finished video: single frames read back from it (to compare with what was drawn), and a small copy of
/// it for a quick look on a phone.
/// </summary>
internal static class VideoFrames
{
    /// <summary>The longest side of a review copy.</summary>
    public const int ReviewSide = 854;

    /// <summary>
    /// The frames shown at <paramref name="times"/> (seconds), as premultiplied BGRA of the given size; null for one
    /// that cannot be read. The whole answer is null when this computer cannot open the video.
    /// </summary>
    public static async Task<IReadOnlyList<byte[]?>?> ReadAsync(string mp4, IReadOnlyList<double> times, int width, int height, CancellationToken ct)
    {
        try
        {
            var file = await StorageFile.GetFileFromPathAsync(Path.GetFullPath(mp4)).AsTask(ct).ConfigureAwait(false);
            var clip = await MediaClip.CreateFromFileAsync(file).AsTask(ct).ConfigureAwait(false);
            var edit = new MediaComposition();
            edit.Clips.Add(clip);
            var frames = new List<byte[]?>();
            foreach (var t in times)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    using var shown = await edit.GetThumbnailAsync(TimeSpan.FromSeconds(t), width, height, VideoFramePrecision.NearestFrame).AsTask(ct).ConfigureAwait(false);
                    var decoder = await global::Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(shown).AsTask(ct).ConfigureAwait(false);
                    var data = await decoder.GetPixelDataAsync(global::Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8, global::Windows.Graphics.Imaging.BitmapAlphaMode.Premultiplied,
                        new global::Windows.Graphics.Imaging.BitmapTransform { ScaledWidth = (uint)width, ScaledHeight = (uint)height },
                        global::Windows.Graphics.Imaging.ExifOrientationMode.IgnoreExifOrientation, global::Windows.Graphics.Imaging.ColorManagementMode.DoNotColorManage).AsTask(ct).ConfigureAwait(false);
                    frames.Add(data.DetachPixelData());
                }
                catch (Exception ex) when (ex is not OperationCanceledException) { frames.Add(null); }
            }
            return frames;
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException)) { return null; }
    }

    /// <summary>
    /// Compares a frame of each chapter (and the last frame) of the finished file with the same frame drawn again, and
    /// says where one is another picture; null when all are right, or when the file cannot be read back here.
    /// </summary>
    /// <param name="draw">Draws a frame: premultiplied BGRA of the video's own size.</param>
    public static string? Problem(string mp4, CompositionTimeline timeline, Func<int, byte[]> draw, CancellationToken ct)
    {
        int fps = timeline.Composition.Canvas.Fps;
        if (timeline.FrameCount < 3) return null;
        var (w, h) = timeline.Composition.Size;
        var picks = new SortedDictionary<int, string>();
        foreach (var chapter in timeline.ChapterList())
        {
            // In the first scene of the chapter, once it is on the screen; not in the middle of a scene change.
            int scene = Enumerable.Range(0, timeline.Starts.Count).Last(i => timeline.Starts[i] <= chapter.Start + 0.01);
            double at = timeline.Starts[scene] + Math.Min(timeline.Lengths[scene] * 0.6, timeline.TransitionLength(scene) + 1.5);
            picks[Math.Clamp((int)(at * fps), 0, timeline.FrameCount - 2)] = chapter.Label;
        }
        picks[timeline.FrameCount - 2] = "the end";
        var wanted = picks.Count <= 24 ? picks.ToList() : picks.Where((_, i) => i % (picks.Count / 24 + 1) == 0).ToList();
        int tw = 64, th = Math.Max(2, (int)Math.Round(64.0 * h / w));
        var read = ReadAsync(mp4, wanted.Select(p => (p.Key + 0.5) / fps).ToList(), tw * 4, th * 4, ct).GetAwaiter().GetResult();
        if (read is null || read.All(f => f is null)) return null;
        var wrong = new List<string>();
        for (int k = 0; k < wanted.Count; k++)
        {
            ct.ThrowIfCancellationRequested();
            if (read[k] is not { } seen) continue;
            if (Distance(Small(seen, tw * 4, th * 4, tw, th), Small(draw(wanted[k].Key), w, h, tw, th)) > MostDifference)
            {
                double t = wanted[k].Key / (double)fps;
                wrong.Add(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{(int)(t / 60)}:{(int)(t % 60):00} ({wanted[k].Value})"));
            }
        }
        return wrong.Count == 0 ? null
            : $"Look at the video at {string.Join(", ", wrong)}: read back from the file, the picture there is not the one that was drawn.";
    }

    /// <summary>
    /// How far two small pictures may differ, on average, in brightness (of 255): coding and colour rounding stay well
    /// under it, another scene's picture is over it.
    /// </summary>
    internal const double MostDifference = 9;

    /// <summary>The picture's brightness averaged into <paramref name="tw"/> × <paramref name="th"/> cells.</summary>
    internal static double[] Small(byte[] pixels, int w, int h, int tw, int th)
    {
        var sum = new double[tw * th];
        var count = new int[tw * th];
        int step = Math.Max(1, w / tw / 6);
        for (int y = 0; y < h; y += step)
            for (int x = 0; x < w; x += step)
            {
                int i = (y * w + x) * 4, cell = Math.Min(th - 1, y * th / h) * tw + Math.Min(tw - 1, x * tw / w);
                sum[cell] += 0.0722 * pixels[i] + 0.7152 * pixels[i + 1] + 0.2126 * pixels[i + 2];
                count[cell]++;
            }
        for (int c = 0; c < sum.Length; c++) sum[c] /= Math.Max(1, count[c]);
        return sum;
    }

    internal static double Distance(double[] a, double[] b)
    {
        double sum = 0;
        for (int i = 0; i < a.Length; i++) sum += Math.Abs(a[i] - b[i]);
        return sum / Math.Max(1, a.Length);
    }

    /// <summary>
    /// A small copy of a finished video (854 pixels on its longest side, about a megabyte for ten seconds at most), to
    /// look at on a phone before the full one is shared. False when this computer cannot make it.
    /// </summary>
    public static async Task<bool> ReviewCopyAsync(string mp4, string copy, int width, int height, int fps, CancellationToken ct)
    {
        try
        {
            double scale = Math.Min(1, ReviewSide / (double)Math.Max(width, height));
            int w = Math.Max(2, (int)Math.Round(width * scale / 2) * 2), h = Math.Max(2, (int)Math.Round(height * scale / 2) * 2);
            var source = await StorageFile.GetFileFromPathAsync(Path.GetFullPath(mp4)).AsTask(ct).ConfigureAwait(false);
            var folder = await StorageFolder.GetFolderFromPathAsync(Path.GetDirectoryName(Path.GetFullPath(copy))!).AsTask(ct).ConfigureAwait(false);
            var target = await folder.CreateFileAsync(Path.GetFileName(copy), CreationCollisionOption.ReplaceExisting).AsTask(ct).ConfigureAwait(false);
            var profile = MediaEncodingProfile.CreateMp4(VideoEncodingQuality.HD720p);
            profile.Video.Width = (uint)w;
            profile.Video.Height = (uint)h;
            profile.Video.FrameRate.Numerator = (uint)Math.Min(30, fps);
            profile.Video.FrameRate.Denominator = 1;
            profile.Video.Bitrate = (uint)Math.Clamp((long)w * h * 2, 300_000, 900_000);
            if (profile.Audio is { } audio) audio.Bitrate = 96_000;
            var transcoder = new MediaTranscoder { HardwareAccelerationEnabled = true };
            var prepared = await transcoder.PrepareFileTranscodeAsync(source, target, profile).AsTask(ct).ConfigureAwait(false);
            if (!prepared.CanTranscode) return false;
            await prepared.TranscodeAsync().AsTask(ct).ConfigureAwait(false);
            return new FileInfo(copy).Length > 0;
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException)) { return false; }
    }
}
