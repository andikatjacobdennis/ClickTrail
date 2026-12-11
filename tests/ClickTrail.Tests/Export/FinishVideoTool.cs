using System.Text;
using ClickTrail.Core.Video;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>
/// Finishes a render whose pictures and sound are complete but which stopped before its captions were added. With
/// CT_FINISH_JSON (the composition), CT_FINISH_MP4 (the finished but unnamed video) and CT_FINISH_OUT (the name to
/// give it) set, it works out the timing from the scenes' recordings as the render does, adds the caption track,
/// names the video, and writes the chapters, subtitles and timestamps beside it.
/// </summary>
public sealed class FinishVideoTool
{
    [Fact]
    public async Task Finish_a_rendered_video()
    {
        if (Environment.GetEnvironmentVariable("CT_FINISH_JSON") is not { Length: > 0 } json || !File.Exists(json)) return;
        var mp4 = Environment.GetEnvironmentVariable("CT_FINISH_MP4")!;
        var output = Environment.GetEnvironmentVariable("CT_FINISH_OUT")!;
        Assert.True(File.Exists(mp4));

        var c = VideoComposition.FromJson(File.ReadAllText(json));
        c.ResolvePaths(Path.GetDirectoryName(Path.GetFullPath(json))!);
        var seconds = new Dictionary<int, double>();
        for (int i = 0; i < c.Scenes.Count; i++)
            if (c.RecordingFor(i) is { } file) seconds[i] = (await AudioFiles.ReadAsync(file)).Seconds;
        Assert.Equal(c.Scenes.Count(s => !string.IsNullOrWhiteSpace(s.Narration)), seconds.Count);
        var timeline = new CompositionTimeline(c, seconds);

        var report = new StringBuilder();
        report.AppendLine($"Timeline: {TimeSpan.FromSeconds(timeline.Duration)}, {timeline.FrameCount:N0} frames");
        Mp4Captions.Embed(mp4, Mp4Captions.ParseSrt(timeline.Subtitles(seconds)), showByDefault: !c.Canvas.Captions);
        File.Move(mp4, output, overwrite: true);
        var stem = Path.Combine(Path.GetDirectoryName(output)!, Path.GetFileNameWithoutExtension(output));
        File.WriteAllText(stem + ".chapters.vtt", timeline.Chapters(), new UTF8Encoding(false));
        File.WriteAllText(stem + ".srt", timeline.Subtitles(seconds), new UTF8Encoding(false));
        File.WriteAllText(stem + ".chapters.txt", timeline.Timestamps(), new UTF8Encoding(false));
        File.WriteAllText(stem + ".video.json", c.ToJson(), new UTF8Encoding(false));

        // The system's own media stack still opens it, with its sound, at its full length.
        var clip = await global::Windows.Media.Editing.MediaClip.CreateFromFileAsync(await global::Windows.Storage.StorageFile.GetFileFromPathAsync(output));
        report.AppendLine($"Video: {clip.OriginalDuration}, {clip.EmbeddedAudioTracks.Count} sound track(s)");
        File.WriteAllText(stem + ".finish.txt", report.ToString());
        Assert.Single(clip.EmbeddedAudioTracks);
        Assert.True(Math.Abs(clip.OriginalDuration.TotalSeconds - timeline.Duration) < 2);
    }

    /// <summary>
    /// With CT_GAPS_JSON set to a composition, lists every silence inside a scene's recording that is longer than
    /// CT_GAPS_SECONDS (1.2 s if unset), with where it falls in the video and the words around it, to gaps.txt beside it.
    /// </summary>
    [Fact]
    public async Task Long_silences_inside_recordings()
    {
        if (Environment.GetEnvironmentVariable("CT_GAPS_JSON") is not { Length: > 0 } json || !File.Exists(json)) return;
        double longest = double.TryParse(Environment.GetEnvironmentVariable("CT_GAPS_SECONDS"), System.Globalization.CultureInfo.InvariantCulture, out var g) ? g : 1.2;
        var c = VideoComposition.FromJson(File.ReadAllText(json));
        c.ResolvePaths(Path.GetDirectoryName(Path.GetFullPath(json))!);
        var audio = new Dictionary<int, PcmAudio>();
        for (int i = 0; i < c.Scenes.Count; i++)
            if (c.RecordingFor(i) is { } file) audio[i] = await AudioFiles.ReadAsync(file);
        var timeline = new CompositionTimeline(c, audio.ToDictionary(a => a.Key, a => a.Value.Seconds));
        var cues = Mp4Captions.ParseSrt(timeline.Subtitles(timeline.NarrationSeconds));

        var lines = new List<string>();
        foreach (var (i, a) in audio)
        {
            int window = a.SampleRate / 100, quietFrom = -1;
            int windows = a.Samples.Length / window;
            // Silences at the very start or end of a recording are the gaps between scenes, set by the composition.
            int first = -1, last = -1;
            var loud = new bool[windows];
            for (int w = 0; w < windows; w++)
            {
                int peak = 0;
                for (int k = w * window; k < (w + 1) * window; k++) peak = Math.Max(peak, Math.Abs((int)a.Samples[k]));
                loud[w] = peak >= 500;
                if (loud[w]) { if (first < 0) first = w; last = w; }
            }
            for (int w = Math.Max(first, 0); w <= last; w++)
            {
                if (!loud[w]) { if (quietFrom < 0) quietFrom = w; continue; }
                if (quietFrom >= 0 && (w - quietFrom) / 100.0 >= longest)
                {
                    double at = timeline.Starts[i] + quietFrom / 100.0;
                    var after = cues.FirstOrDefault(q => q.End > at + (w - quietFrom) / 100.0);
                    lines.Add($"{TimeSpan.FromSeconds(at):h\\:mm\\:ss}  scene {i + 1,4}  {(w - quietFrom) / 100.0:0.00} s quiet, before: {after.Text?.Replace('\n', ' ')}");
                }
                quietFrom = -1;
            }
        }
        lines.Insert(0, $"{lines.Count} silences of {longest:0.0} s or more inside {audio.Count} recordings");
        File.WriteAllLines(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(json))!, "gaps.txt"), lines);
    }
}
