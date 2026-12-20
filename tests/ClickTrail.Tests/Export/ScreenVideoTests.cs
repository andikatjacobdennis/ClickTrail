using ClickTrail.Core.Model;
using ClickTrail.Core.Settings;
using ClickTrail.Core.State;
using ClickTrail.Core.Storage;
using ClickTrail.Core.Video;
using ClickTrail.Presentation.ViewModels;
using ClickTrail.Tests.Presentation;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Export;

/// <summary>A real screen video recorded with the steps: timeline across pauses, the recorder, and saving.</summary>
public sealed class ScreenVideoTests : IDisposable
{
    private readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    [Fact]
    public void Pauses_are_cut_out_of_the_video_timeline()
    {
        var pauses = new[] { new VideoPause(10, 5), new VideoPause(20, 2) };
        Assert.Equal(8, VideoTimeline.ToVideoTime(8, pauses));
        Assert.Equal(10, VideoTimeline.ToVideoTime(12, pauses));   // during the first pause: where the video stopped
        Assert.Equal(12, VideoTimeline.ToVideoTime(17, pauses));
        Assert.Equal(16, VideoTimeline.ToVideoTime(23, pauses));
        Assert.Equal(3, VideoTimeline.ToVideoTime(3, Array.Empty<VideoPause>()));

        var session = new RecordingSession();
        session.Steps.Add(new RecordedStep { Number = 1, Action = ActionKind.LeftClick, Description = "a", Elapsed = TimeSpan.FromSeconds(2) });
        session.Steps.Add(new RecordedStep { Number = 2, Action = ActionKind.Note, Description = "note" });
        session.Steps.Add(new RecordedStep { Number = 3, Action = ActionKind.KeyPress, KeyChord = "Ctrl+S", Description = "b", Elapsed = TimeSpan.FromSeconds(17) });
        var plan = VideoTimeline.Plan(session, 30, pauses);
        Assert.Equal(new[] { 1, 3 }, plan.Segments.Select(s => s.StepNumber)); // notes are not moments in the video
        Assert.Equal(2, plan.Segments[0].Start);
        Assert.Equal(12, plan.Segments[1].Start);
        Assert.Equal(18, plan.Segments[1].Duration);
        Assert.Contains("00:00:12.000 --> 00:00:30.000", VideoText.Chapters(plan));
    }

    [Fact]
    public async Task The_recorder_makes_an_mp4_of_the_screen_without_the_paused_time()
    {
        var recorder = new ScreenVideoRecorder();
        var path = Path.Combine(_dir.Path, "screen.mp4");
        var area = DisplayInfo.GetMonitors()[0].Bounds;
        var wall = System.Diagnostics.Stopwatch.StartNew();
        recorder.Start(path, area, VideoOptions.Defaults with { Resolution = "VGA", FramesPerSecond = 15 });
        Assert.True(recorder.IsRecording);
        await Task.Delay(300);
        // The screen as it is now, for the uprightness check below: taken a moment after the video's first frame,
        // which it is compared with, so whatever else changes on the screen while tests run changes neither.
        byte[] now;
        using (var grabber = new ScreenVideoRecorder.GdiFrameGrabber(area, 640, 480, cursor: false)) now = grabber.Grab();
        await Task.Delay(1200);
        recorder.Pause();
        await Task.Delay(1500);
        recorder.Resume();
        await Task.Delay(1000);
        double seconds = await recorder.StopAsync();
        Assert.False(recorder.IsRecording);
        // About 2.5 s recorded: the 1.5 s paused is not in it. Measured against the time that really passed, as a
        // busy computer stretches every wait.
        Assert.InRange(seconds, 2.2, wall.Elapsed.TotalSeconds - 1.3);

        var bytes = File.ReadAllBytes(path);
        Assert.Equal("ftyp", System.Text.Encoding.ASCII.GetString(bytes, 4, 4));
        var file = await global::Windows.Storage.StorageFile.GetFileFromPathAsync(path);
        var clip = await global::Windows.Media.Editing.MediaClip.CreateFromFileAsync(file);
        // About 2.5 s: the 1.5 s pause is not in the video. As long as the recorder says it recorded (which is checked
        // against the time that really passed above), as a busy computer stretches the waits.
        Assert.InRange(clip.OriginalDuration.TotalSeconds, 1.8, Math.Max(3.4, seconds + 0.5));

        // Upright: the brightness of horizontal bands in the video matches a fresh capture of the screen top to bottom.
        var composition = new global::Windows.Media.Editing.MediaComposition();
        composition.Clips.Add(clip);
        // The first frame: a key frame, so it is always found. (Asked for exactly, a frame after a pause is sometimes
        // refused as a bad parameter, though the video plays through.)
        using var thumb = await composition.GetThumbnailAsync(TimeSpan.Zero, 640, 480, global::Windows.Media.Editing.VideoFramePrecision.NearestKeyFrame);
        using var stream = System.IO.WindowsRuntimeStreamExtensions.AsStreamForRead(thumb);
        var image = new System.Windows.Media.Imaging.FormatConvertedBitmap(
            System.Windows.Media.Imaging.BitmapDecoder.Create(stream, System.Windows.Media.Imaging.BitmapCreateOptions.None,
                System.Windows.Media.Imaging.BitmapCacheOption.OnLoad).Frames[0], System.Windows.Media.PixelFormats.Bgra32, null, 0);
        var video = new byte[image.PixelWidth * image.PixelHeight * 4];
        image.CopyPixels(video, image.PixelWidth * 4, 0);
        // The grabber's rows run bottom first; flip its profile to read top first like the decoded thumbnail.
        var live = Bands(now, 640, 480).Reverse().ToArray();
        var shot = Bands(video, image.PixelWidth, image.PixelHeight);
        Assert.True(Correlation(shot, live) > Correlation(shot, live.Reverse().ToArray()),
            $"video bands {string.Join(",", shot.Select(v => (int)v))} vs screen {string.Join(",", live.Select(v => (int)v))}");
    }

    private static double[] Bands(byte[] px, int w, int h, int bands = 12)
    {
        var sums = new double[bands];
        for (int y = 0; y < h; y++)
        {
            int b = y * bands / h;
            for (int x = 0; x < w; x += 4) { int i = (y * w + x) * 4; sums[b] += px[i] + px[i + 1] + px[i + 2]; }
        }
        return sums.Select(v => v / (h / (double)bands * (w / 4.0) * 3)).ToArray();
    }

    private static double Correlation(double[] a, double[] b)
    {
        double ma = a.Average(), mb = b.Average(), num = 0, da = 0, db = 0;
        for (int i = 0; i < a.Length; i++) { num += (a[i] - ma) * (b[i] - mb); da += (a[i] - ma) * (a[i] - ma); db += (b[i] - mb) * (b[i] - mb); }
        return da == 0 || db == 0 ? 0 : num / Math.Sqrt(da * db);
    }

    private sealed class FakeVideo : IScreenVideoRecorder
    {
        public bool IsRecording { get; private set; }
        public double Seconds => 4;
        public PixelRect? Area;
        public string? Path;
        public int Pauses, Resumes;
        public event EventHandler<Exception>? Failed;
        public void Start(string path, PixelRect area, VideoOptions options) { Path = path; Area = area; IsRecording = true; File.WriteAllBytes(path, new byte[] { 0, 0, 0, 1 }); }
        public void Pause() => Pauses++;
        public void Resume() => Resumes++;
        public Task<double> StopAsync() { IsRecording = false; return Task.FromResult(4.0); }
        public void Raise() => Failed?.Invoke(this, new IOException("x"));
    }

    [Fact]
    public async Task Recording_with_video_on_keeps_the_video_and_saves_it_with_step_chapters()
    {
        var store = new FileRecordingStore(Path.Combine(_dir.Path, "store"));
        var settings = new InMemorySettingsService();
        Assert.Empty(settings.TryUpdate(new RecorderSettings
        {
            Video = VideoOptions.Defaults with { RecordScreen = true },
            Recording = RecordingOptions.Defaults with { Scope = RecordScope.Region, ScopeRegion = new PixelRect(10, 10, 300, 200) },
        }));
        var rec = new StoreBackedRecording(store);
        var video = new FakeVideo();
        var files = new FakeFiles();
        var vm = new RecorderViewModel(rec, settings, new FakeExporter(), store, new FakeCapture(), new FakeCommentUi(), new FakeMessages(),
            files, new FakeDialogs(), new NullShell(), new FakeClock(), new FakeOverlay(), new FakeEditor(), screenVideo: video);

        await vm.StartAsync();
        Assert.True(vm.IsRecordingVideo);
        Assert.Equal(new PixelRect(10, 10, 300, 200), video.Area);
        await vm.PauseAsync();
        await vm.ResumeAsync();
        Assert.Equal((1, 1), (video.Pauses, video.Resumes));
        await vm.StopAsync();

        Assert.Equal(RecorderState.Review, vm.State);
        Assert.True(vm.HasScreenVideo);
        Assert.Equal("screen.mp4", rec.Session!.ScreenVideoFile);
        Assert.Single(rec.Session.VideoPauses);

        var target = Path.Combine(_dir.Path, "out", "Guide screen.mp4");
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        files.SaveFilePath = target;
        Assert.True(vm.SaveScreenVideoCommand.CanExecute());
        Assert.True(await vm.SaveScreenVideoAsync());
        Assert.True(File.Exists(target));
        Assert.True(File.Exists(Path.Combine(_dir.Path, "out", "Guide screen.chapters.vtt")));
    }

    /// <summary>A fake recording whose session lives in a real store (the video file goes in its folder).</summary>
    private sealed class StoreBackedRecording : ClickTrail.Core.Recording.IRecordingService
    {
        private readonly FileRecordingStore _store;
        public StoreBackedRecording(FileRecordingStore store) => _store = store;
        public RecordingSession? Session { get; private set; }
        public bool IsObserving { get; private set; }
#pragma warning disable CS0067
        public event EventHandler<RecordedStep>? StepRecorded;
        public event EventHandler<Exception>? PipelineFaulted;
        public event EventHandler<Exception>? ObservationFailed;
        public event EventHandler<ClickTrail.Core.Imaging.LiveClick>? ClickObserved;
#pragma warning restore CS0067
        public Task StartAsync()
        {
            Session = new RecordingSession { StartedAt = DateTimeOffset.Now };
            _store.Create(Session);
            IsObserving = true;
            return Task.CompletedTask;
        }
        public Task PauseAsync() => Task.CompletedTask;
        public Task ResumeAsync() => Task.CompletedTask;
        public Task<RecordingSession> StopAsync()
        {
            Session!.Steps.Add(new RecordedStep { Number = 1, Action = ActionKind.LeftClick, Description = "User left-clicked", Elapsed = TimeSpan.FromSeconds(1), ScreenshotStatus = ScreenshotStatus.Disabled });
            return Task.FromResult(Session);
        }
        public Task AddCommentAsync(ClickTrail.Core.Recording.CommentInput comment) => Task.CompletedTask;
        public void OpenForReview(RecordingSession session) => Session = session;
        public void CloseSession(bool deleteData) => Session = null;
        public Task ShutdownAsync() => Task.CompletedTask;
    }
}
