using ClickTrail.Core.Model;

namespace ClickTrail.Core.Video;

/// <summary>A pause in a screen video: when it started (recording time) and how long it lasted.</summary>
public sealed record VideoPause(double StartSeconds, double DurationSeconds);

/// <summary>
/// Maps a moment of the recording (time since Start, pauses included) to the screen video's own time (pauses
/// cut out, so the video has no gaps).
/// </summary>
public static class VideoTimeline
{
    public static double ToVideoTime(double recordingSeconds, IReadOnlyList<VideoPause> pauses)
    {
        double cut = 0;
        foreach (var p in pauses)
        {
            if (p.StartSeconds >= recordingSeconds) break;
            cut += Math.Min(p.DurationSeconds, recordingSeconds - p.StartSeconds);
        }
        return Math.Max(0, recordingSeconds - cut);
    }

    /// <summary>Chapters for a screen video: each step starts where it happened in the video.</summary>
    public static VideoPlan Plan(RecordingSession session, double videoSeconds, IReadOnlyList<VideoPause> pauses)
    {
        var steps = session.Steps.Where(s => !s.ExcludeFromExport && !s.IsNote).ToList();
        var segments = new List<VideoSegment>();
        for (int i = 0; i < steps.Count; i++)
        {
            double start = Math.Min(videoSeconds, ToVideoTime(steps[i].Elapsed.TotalSeconds, pauses));
            double end = i + 1 < steps.Count ? Math.Min(videoSeconds, ToVideoTime(steps[i + 1].Elapsed.TotalSeconds, pauses)) : videoSeconds;
            segments.Add(new VideoSegment(steps[i].Number, i, start, Math.Max(0, end - start), 0, 0, null,
                Text.StepText.Heading(steps[i]), steps[i].Action == ActionKind.KeyPress ? steps[i].KeyChord : null, false));
        }
        return new VideoPlan(segments, VideoOptions.Defaults) { Language = session.Language };
    }
}

/// <summary>Records the screen as a video while steps are recorded.</summary>
public interface IScreenVideoRecorder
{
    bool IsRecording { get; }
    /// <summary>Seconds of video so far (pauses not counted).</summary>
    double Seconds { get; }

    /// <summary>Starts recording <paramref name="area"/> (screen pixels) into an MP4 at <paramref name="path"/>.</summary>
    void Start(string path, PixelRect area, VideoOptions options);
    void Pause();
    void Resume();
    /// <summary>
    /// Stops and finishes the file. Returns how long was recorded, in seconds. It always ends: an encoder that does not answer is
    /// left to itself, and what it wrote until then is kept.
    /// </summary>
    Task<double> StopAsync();

    /// <summary>After the stop, where the video ends when it is shorter than what was recorded, as its encoder failed on the way (0: there is none); null when it is whole.</summary>
    double? EndsEarlyAt => null;

    /// <summary>Raised when recording the video failed (the steps keep recording).</summary>
    event EventHandler<Exception>? Failed;

    /// <summary>
    /// Starts recording the windows of one program, wherever they are and whatever lies over them. Returns false when this
    /// recorder cannot do that: nothing was started then.
    /// </summary>
    /// <param name="program">Its name, as in the settings ("editor").</param>
    bool TryStartProgram(string path, string program, VideoOptions options) => false;

    /// <summary>
    /// Programs whose windows are black in the video, wherever they are; set before the start. A video of one program shows
    /// only that one's windows.
    /// </summary>
    IReadOnlyList<string> HiddenPrograms { get => Array.Empty<string>(); set { } }

    /// <summary>The size in pixels of what is recorded, which the video's pictures are made from.</summary>
    (int Width, int Height) AreaSize => default;

    /// <summary>Where a place of the screen is in the recorded area right now; null when that is not known.</summary>
    AreaPlace? PlaceOf(PixelPoint screen) => null;

    /// <summary>Something to know while it is recorded: the recorded window was closed, or is waited for. Null when all is well.</summary>
    string? Notice => null;
}

/// <summary>The size of a screen video's pictures.</summary>
public static class ScreenVideoSize
{
    /// <summary>The most that is coded while recording: larger pictures are beyond what an encoder does in time.</summary>
    public const int MostWidth = 4096, MostHeight = 2304;

    /// <summary>
    /// The size chosen in the settings. With the pointer kept apart, the recorded area's own size, so that the picture is the
    /// screen's, pixel for pixel, with no bars; even numbers, as the encoder asks for, and smaller for an area that is too large.
    /// </summary>
    public static (int Width, int Height) Of(int width, int height, VideoOptions options)
    {
        if (options.Pointer == VideoPointer.Apart && width > 0 && height > 0)
        {
            double scale = Math.Min(1, Math.Min(MostWidth / (double)width, MostHeight / (double)height));
            if (scale == 1) scale = Math.Max(1, 64.0 / Math.Min(width, height));
            // Without the last column or row of an odd size rather than drawn a little smaller, which would blur all of it.
            return scale == 1 ? (width & ~1, height & ~1) : (Even(width * scale), Even(height * scale));
        }
        var res = VideoResolution.Find(options.Resolution);
        if ((long)res.Width * res.Height > (long)MostWidth * MostHeight) res = VideoResolution.Find("4K UHD");
        return (res.Width, res.Height);

        static int Even(double v) => Math.Max(2, (int)Math.Floor(v / 2) * 2);
    }

    /// <summary>
    /// Where the area is drawn in the picture: in the middle, with bars where the shapes differ. In a picture of its own size
    /// (one pixel less for an odd size) it is copied as it is.
    /// </summary>
    public static (int X, int Y, int Width, int Height) Fit(int width, int height, int videoWidth, int videoHeight)
    {
        if (width - videoWidth is 0 or 1 && height - videoHeight is 0 or 1) return (0, 0, width, height);
        var (x, y, w, h) = VideoPlan.Letterbox(width, height, videoWidth, videoHeight);
        return ((int)Math.Round(x), (int)Math.Round(y), (int)Math.Round(w), (int)Math.Round(h));
    }
}
