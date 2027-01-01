using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ClickTrail.Core.Imaging;
using ClickTrail.Core.Model;
using ClickTrail.Core.Recording;
using ClickTrail.Core.Settings;
using ClickTrail.Core.State;
using ClickTrail.Core.Storage;
using ClickTrail.Core.Video;
using ClickTrail.Presentation.Services;
using ClickTrail.Presentation.ViewModels;
using ClickTrail.Presentation.Views;
using Xunit;

namespace ClickTrail.Tests.Presentation;

/// <summary>
/// The sound, the camera and the pointer that are recorded beside a screen video, from the settings to the saved recording.
/// No device is opened here: every one of them is made up.
/// </summary>
public class RecordingTracksUiTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly FileRecordingStore _store;
    private readonly InMemorySettingsService _settings = new();
    private readonly Video _video = new();
    private readonly Devices _devices = new();
    private readonly CameraFake _camera = new();
    private readonly Said _said = new();
    private readonly FakeFiles _files = new();
    private readonly FakeCommentUi _comments = new();
    private readonly FakeClock _clock = new();
    private readonly Steps _rec;

    public RecordingTracksUiTests()
    {
        _store = new FileRecordingStore(Path.Combine(_dir.Path, "store"));
        _rec = new Steps(_store, _clock);
    }

    public void Dispose() => _dir.Dispose();

    // ------------------------------------------------------------------ made-up parts

    private sealed class Video : IScreenVideoRecorder
    {
        public bool IsRecording { get; private set; }
        public readonly System.Diagnostics.Stopwatch Time = new();
        public double Seconds => Time.Elapsed.TotalSeconds;
        public string? Program, Path;
        public VideoOptions? Options;
        public int Pauses, Resumes;
        public bool Programs = true;
        public int Slow;
        public Exception? Unfinished;
        public double? EndsEarlyAt { get; set; }
        public string? Notice { get; set; }
        public IReadOnlyList<string> HiddenPrograms { get; set; } = Array.Empty<string>();
        public event EventHandler<Exception>? Failed;
        public void Fail(string why) => Failed?.Invoke(this, new IOException(why));
        private void Begin(string path, VideoOptions options) { (Path, Options, IsRecording) = (path, options, true); File.WriteAllBytes(path, new byte[] { 0, 0, 0, 1 }); Time.Restart(); }
        public void Start(string path, PixelRect area, VideoOptions options) => Begin(path, options);
        public bool TryStartProgram(string path, string program, VideoOptions options)
        {
            if (!Programs) return false;
            Thread.Sleep(Slow);
            Program = program;
            Begin(path, options);
            return true;
        }
        public (int Width, int Height) AreaSize => (400, 300);
        public AreaPlace? PlaceOf(PixelPoint screen) => new(screen.X - 100, screen.Y - 50);
        public void Pause() { Pauses++; Time.Stop(); }
        public void Resume() { Resumes++; Time.Start(); }
        public Task<double> StopAsync()
        {
            IsRecording = false;
            Time.Stop();
            if (Unfinished is null) return Task.FromResult(Seconds);
            File.Delete(Path!);
            return Task.FromException<double>(Unfinished);
        }
    }

    private sealed class Sound(string name, int channels) : ISoundSource
    {
        public int Rate => 48_000;
        public int Channels => channels;
        public string Name => name;
        public bool Ready { get; set; } = true;
        public Action<SoundBlock>? Heard;
        public Action<Exception>? Failed;
        public bool Stopped;
        public Exception? Refuse;
        public void Start(Action<SoundBlock> heard, Action<Exception> failed) { if (Refuse is not null) throw Refuse; (Heard, Failed) = (heard, failed); }
        public void Stop() => Stopped = true;
        public void Dispose() { }
        /// <summary>A tenth of a second, heard just now.</summary>
        public void Say(short value) => Heard!(new(Enumerable.Repeat(value, 4800 * channels).ToArray(), 4800 * channels, TrackClock.Now - System.Diagnostics.Stopwatch.Frequency / 10, false));
    }

    private sealed class Devices : ISoundDevices
    {
        public readonly List<string> Asked = new();
        public readonly Dictionary<TrackKind, Sound> Made = new();
        public Exception? Refuse;
        public int Looks;
        public IReadOnlyList<string> Microphones { get { Looks++; return new[] { "Desk microphone", "Headset" }; } }
        private Sound Make(TrackKind kind, string name, int channels) { lock (Asked) { Asked.Add($"{kind}: {name}"); return Made[kind] = new Sound(name, channels) { Refuse = Refuse }; } }
        public ISoundSource Microphone(string? name) => Make(TrackKind.Microphone, name ?? "Desk microphone", 1);
        public ISoundSource Computer() => Make(TrackKind.System, "Everything", 2);
        public ISoundSource Program(string name) => Make(TrackKind.App, name, 2);
    }

    private sealed class CameraFake : ICameraRecorder
    {
        public string? Asked;
        public int Looks;
        public Task<IReadOnlyList<string>> CamerasAsync() { Looks++; return Task.FromResult<IReadOnlyList<string>>(new[] { "Desk camera", "Other camera" }); }
        public Task<string> StartAsync(string path, string? name, VideoResolution size, TrackClock clock, Action<Exception> failed)
        {
            Asked = $"{name ?? "first"} {size.Name}";
            File.WriteAllBytes(path, new byte[] { 1, 2, 3 });
            return Task.FromResult(name ?? "Desk camera");
        }
        public Task<(double Start, double Seconds)?> StopAsync(double seconds) => Task.FromResult<(double, double)?>((0.1, seconds - 0.1));
    }

    private sealed class PointerFake : IPointerReader
    {
        public PointerReading? Read() => new(new PixelPoint(150, 80), PointerShape.Arrow, false, false);
    }

    private sealed class Said : IMessageService
    {
        public readonly List<string> Errors = new(), Asked = new();
        public PromptResult Answer = PromptResult.Yes;
        public void ShowError(string message) { lock (Errors) Errors.Add(message); }
        public void ShowInformation(string message) { }
        public PromptResult AskYesNoCancel(string message) { Asked.Add(message); return Answer; }
        public bool AskYesNo(string message) => true;
    }

    /// <summary>A recording whose session lives in a real store; its steps are told by the test.</summary>
    private sealed class Steps(FileRecordingStore store, IClock clock) : IRecordingService
    {
        public RecordingSession? Session { get; private set; }
        public bool IsObserving { get; private set; }
        public event EventHandler<RecordedStep>? StepRecorded;
        public event EventHandler<Exception>? ObservationFailed;
#pragma warning disable CS0067
        public event EventHandler<Exception>? PipelineFaulted;
        public event EventHandler<LiveClick>? ClickObserved;
#pragma warning restore CS0067
        private long _began;
        public Task StartAsync()
        {
            Session = new RecordingSession { StartedAt = clock.Now };
            _began = clock.Timestamp;
            store.Create(Session);
            IsObserving = true;
            return Task.CompletedTask;
        }
        public void Click(string name, int x, int y)
        {
            var step = new RecordedStep
            {
                Number = Session!.Steps.Count + 1, Action = ActionKind.LeftClick, Description = $"User left-clicked “{name}”", TargetName = name, TargetBounds = new PixelRect(x - 10, y - 5, 40, 20),
                Pointer = new PixelPoint(x, y), Elapsed = TimeSpan.FromSeconds((clock.Timestamp - _began) / (double)clock.Frequency), ScreenshotStatus = ScreenshotStatus.Disabled,
            };
            Session.Steps.Add(step);
            StepRecorded?.Invoke(this, step);
        }
        public void Fail() => ObservationFailed?.Invoke(this, new InvalidOperationException("The input could not be watched."));
        public Task PauseAsync() => Task.CompletedTask;
        public Task ResumeAsync() => Task.CompletedTask;
        public Task<RecordingSession> StopAsync() { IsObserving = false; return Task.FromResult(Session!); }
        public Task AddCommentAsync(CommentInput comment) => Task.CompletedTask;
        public void OpenForReview(RecordingSession session) => Session = session;
        public void CloseSession(bool deleteData) => Session = null;
        public Task ShutdownAsync() => Task.CompletedTask;
    }

    private static readonly ClickTrail.Windows.WicPngEncoder Png = new();
    private static readonly VideoSources All = new() { Microphone = true, Sound = ComputerSound.OneProgram, Camera = true, CameraName = "Desk camera", CameraSize = "HD" };

    private RecorderViewModel Recorder(VideoSources sources, VideoPointer pointer = VideoPointer.Apart, bool oneProgram = true, OrganizationPolicy? policy = null, bool tracks = true)
    {
        Assert.Empty(_settings.TryUpdate(_settings.Current with
        {
            Video = VideoOptions.Defaults with { RecordScreen = true, Pointer = pointer, Sources = sources },
            Recording = RecordingOptions.Defaults with { Scope = oneProgram ? RecordScope.OneApp : RecordScope.Everything, ScopeApp = oneProgram ? "sample.exe" : null },
        }));
        return new RecorderViewModel(_rec, _settings, new FakeExporter(), _store, new FakeCapture(), _comments, _said, _files, new FakeDialogs(), new NullShell(), _clock, new FakeOverlay(), new ClickTrail.Core.Editing.SessionEditor(_store, Png, Png),
            policy: policy, screenVideo: _video, tracks: tracks ? new TrackRecorder(_devices, _camera, new PointerFake()) : null);
    }

    /// <summary>Waits for something that is done elsewhere: a moment, and up to a minute on a computer that is very busy.</summary>
    private static async Task Until(Func<bool> done, string what)
    {
        var time = System.Diagnostics.Stopwatch.StartNew();
        while (!done() && time.Elapsed.TotalSeconds < 60) await Task.Delay(10);
        Assert.True(done(), what + " did not happen in a minute.");
    }

    /// <summary>The microphone hears something: one that is quiet for eight seconds needs a look, however long everything else takes to begin.</summary>
    private bool Speaking()
    {
        Sound? microphone;
        lock (_devices.Asked) microphone = _devices.Made.GetValueOrDefault(TrackKind.Microphone);
        if (microphone?.Heard is not null) microphone.Say(400);
        return true;
    }

    private string Folder => _store.FolderOf(_rec.Session!.Id)!;

    // ------------------------------------------------------------------ recording

    [Fact]
    public async Task Blacked_out_programs_are_told_to_the_screen_video_and_never_filmed_on_their_own()
    {
        var vm = Recorder(VideoSources.None);
        var recording = _settings.Current.Recording!;
        Assert.Empty(_settings.TryUpdate(_settings.Current with { Recording = recording with { MaskedApps = new[] { "mail" } } }));
        await vm.StartAsync();
        Assert.Equal(new[] { "mail" }, _video.HiddenPrograms);
        Assert.Equal("sample", _video.Program);
        await vm.StopAsync();

        (_video.Program, _video.HiddenPrograms) = (null, Array.Empty<string>());
        _rec.CloseSession(false);
        vm = Recorder(VideoSources.None);
        Assert.Empty(_settings.TryUpdate(_settings.Current with { Recording = recording with { MaskedApps = new[] { "mail", "sample" } } }));
        await vm.StartAsync();
        Assert.True(vm.IsRecordingVideo);
        Assert.Null(_video.Program);                  // the screen with the program's windows black, not the program
        Assert.Equal(new[] { "mail", "sample" }, _video.HiddenPrograms);
        await vm.StopAsync();
    }

    [Fact]
    public async Task What_is_recorded_beside_the_screen_starts_pauses_and_stops_with_it()
    {
        var vm = Recorder(All);
        await vm.StartAsync();
        Assert.Equal("sample", _video.Program);
        Assert.True(vm.IsRecordingVideo);
        await Until(() => Speaking() && vm.TrackLights.Count == 4 && vm.TrackLights.All(l => !l.NeedsLook), "Everything being recorded");
        Assert.Equal(new[] { TrackKind.Screen, TrackKind.Microphone, TrackKind.App, TrackKind.Camera }, vm.TrackLights.Select(l => l.Kind));
        Assert.Equal(new[] { "The windows of sample are being recorded.", "The microphone is being recorded (Desk microphone).", "The sound of sample is being recorded.", "The camera is being recorded (Desk camera)." }, vm.TrackLights.Select(l => l.Words));
        Assert.Equal("Desk camera HD", _camera.Asked);
        lock (_devices.Asked) Assert.Equal(new[] { "App: sample", "Microphone: Desk microphone" }, _devices.Asked.Order());
        // Known before it ends, for after a crash.
        await Until(() => File.Exists(Path.Combine(Folder, TrackFiles.Journal)) && File.ReadAllText(Path.Combine(Folder, TrackFiles.Journal)).Contains("camera.mp4"), "Keeping what is known");

        _devices.Made[TrackKind.Microphone].Say(9000);
        await Until(() => vm.TrackLights[1].Level > 0.2, "The level");
        _rec.Click("Save", 150, 80);

        await vm.PauseAsync();
        Assert.Equal((1, 0), (_video.Pauses, _video.Resumes));
        await Until(() => vm.TrackLights.All(l => l.IsPaused), "Showing the pause");
        Assert.Contains("nothing of it is kept", vm.TrackLights[1].Words);
        double atPause = _video.Seconds;
        await Task.Delay(120);
        _devices.Made[TrackKind.Microphone].Say(9000);   // said in the pause
        await vm.ResumeAsync();
        Assert.Equal((1, 1), (_video.Pauses, _video.Resumes));

        // While a comment is written, the video stands still, as the steps do.
        _comments.DuringComment = () => { Assert.Equal((2, 1), (_video.Pauses, _video.Resumes)); return Task.CompletedTask; };
        await vm.AddCommentAsync();
        Assert.Equal((2, 2), (_video.Pauses, _video.Resumes));

        await vm.StopAsync();
        Assert.Equal(RecorderState.Review, vm.State);
        var session = _rec.Session!;
        Assert.Equal("screen.mp4", session.ScreenVideoFile);
        Assert.Equal(new[] { TrackKind.Pointer, TrackKind.Microphone, TrackKind.App, TrackKind.Camera }, session.Tracks.Select(t => t.Kind));
        Assert.All(session.Tracks, t => Assert.True(File.Exists(Path.Combine(Folder, t.File))));
        Assert.Equal(session.ScreenVideoSeconds, session.Tracks[1].Seconds, 0.001);
        Assert.Equal((0.1, "Desk camera"), (session.Tracks[3].Start, session.Tracks[3].Name));
        Assert.True(_devices.Made[TrackKind.Microphone].Stopped && _devices.Made[TrackKind.App].Stopped);
        Assert.False(File.Exists(Path.Combine(Folder, TrackFiles.Journal)));
        // The pauses: one for the pause, one for the comment.
        Assert.Equal(2, session.VideoPauses.Count(p => p.StartSeconds > 0));
        Assert.InRange(session.VideoPauses.First(p => p.StartSeconds > 0).DurationSeconds, 0.1, 5);
        // The pointer: where it was in the recorded area, and what was pressed, as the step says it.
        var pointer = PointerTrack.Load(Path.Combine(Folder, TrackFiles.Pointer));
        Assert.Equal((400, 300), (pointer.Width, pointer.Height));
        Assert.Equal((50, 30), ((int)pointer.Path[0][1], (int)pointer.Path[0][2]));
        var press = Assert.Single(pointer.Presses);
        Assert.Equal("Save", press.Name);
        Assert.InRange(press.At, 0, atPause + 0.05);
        // It is all in the saved session.
        Assert.Equal(4, _store.Load(session.Id)!.Tracks.Count);
        Assert.Empty(vm.TrackLights);
        Assert.Empty(_said.Errors);

        // The sound and the camera can be saved, each as a file of its own.
        Assert.True(vm.HasRecordedTracks);
        Assert.Equal("Save sound and camera", vm.SaveTracksText);
        Assert.True(vm.SaveTracksCommand.CanExecute());
        var to = Directory.CreateDirectory(Path.Combine(_dir.Path, "out")).FullName;
        _files.SaveFilePath = Path.Combine(to, "Lesson - microphone.wav");
        Assert.True(await vm.SaveTracksAsync());
        Assert.Equal(new[] { "Lesson - camera.mp4", "Lesson - microphone.wav", "Lesson - program.wav" }, Directory.GetFiles(to).Select(Path.GetFileName).Order());

        // A step that is removed takes its name out of the pointer's track as well.
        Assert.True(vm.RemoveStep(vm.ReviewSteps[0]));
        Assert.Null(Assert.Single(PointerTrack.Load(Path.Combine(Folder, TrackFiles.Pointer)).Presses).Name);
    }

    [Fact]
    public async Task Steps_are_at_their_moments_in_a_video_that_began_later_than_they_did()
    {
        // The capture of windows takes a moment to begin; the steps are recorded from the start.
        _video.Slow = 600;
        var vm = Recorder(VideoSources.None);
        await vm.StartAsync();
        await Task.Delay(200);
        double at = _video.Seconds;
        _rec.Click("Save", 150, 80);
        await Task.Delay(100);
        await vm.StopAsync();
        var session = _rec.Session!;
        var first = session.VideoPauses[0];
        Assert.Equal(0, first.StartSeconds);
        Assert.InRange(first.DurationSeconds, 0.55, 5);
        Assert.InRange(session.Steps[0].Elapsed.TotalSeconds, 0.75, 6);
        Assert.Equal(at, VideoTimeline.Plan(session, session.ScreenVideoSeconds, session.VideoPauses).Segments[0].Start, 0.1);
        // And in the pointer's track, which shares the video's time.
        Assert.Equal(at, PointerTrack.Load(Path.Combine(Folder, TrackFiles.Pointer)).Presses[0].At, 0.1);
    }

    [Fact]
    public async Task The_sound_is_kept_when_the_video_could_not_be_finished()
    {
        _video.Unfinished = new IOException("The encoder stopped.");
        var vm = Recorder(new VideoSources { Microphone = true }, VideoPointer.InPicture, oneProgram: false);
        await vm.StartAsync();
        await Until(() => _devices.Made.Count == 1 && _devices.Made[TrackKind.Microphone].Heard is not null, "The microphone");
        _devices.Made[TrackKind.Microphone].Say(5000);
        await Task.Delay(100);
        await vm.StopAsync();
        Assert.Contains("The screen video could not be finished.", Assert.Single(_said.Errors));
        Assert.Null(_rec.Session!.ScreenVideoFile);
        Assert.False(vm.HasScreenVideo);
        Assert.True(vm.HasRecordedTracks);
        Assert.True(Assert.Single(_rec.Session.Tracks).Seconds > 0.05);
        Assert.False(vm.IsRecordingVideo);
    }

    [Fact]
    public async Task An_organisation_that_forbids_sound_or_a_camera_is_obeyed_whatever_the_settings_say()
    {
        var vm = Recorder(All, policy: new OrganizationPolicy { DisableSoundRecording = true, DisableCameraRecording = true });
        await vm.StartAsync();
        await Task.Delay(150);
        await vm.StopAsync();
        Assert.Empty(_devices.Asked);
        Assert.Null(_camera.Asked);
        Assert.Equal(new[] { TrackKind.Pointer }, _rec.Session!.Tracks.Select(t => t.Kind));
        Assert.False(vm.HasRecordedTracks);
        Assert.False(vm.SaveTracksCommand.CanExecute());
    }

    [Fact]
    public async Task A_hidden_recording_records_no_sound_and_no_camera_and_a_window_that_shows_them_stays()
    {
        var vm = Recorder(All);
        var shown = new List<bool>();
        vm.WindowVisibilityRequested += (_, show) => shown.Add(show);
        await vm.HandleArgumentsAsync(new InstanceArguments { ShowWindow = false, Start = true });
        Assert.True(vm.IsRecordingVideo);
        await Task.Delay(150);
        await vm.StopAsync();
        Assert.Empty(_devices.Asked);
        Assert.Null(_camera.Asked);
        Assert.False(vm.HasRecordedTracks);
        Assert.Equal(new[] { false }, shown);

        // Opened from the tray, everything that was chosen is recorded the next time; asked to hide then, the window stays.
        _said.Answer = PromptResult.No;
        vm.WindowIsShown();
        await vm.NewRecordingAsync();
        await Until(() => vm.TrackLights.Count == 4, "Everything being recorded");
        await vm.HandleArgumentsAsync(new InstanceArguments { ShowWindow = false });
        Assert.True(shown[^1]);
        await vm.StopAsync();
    }

    [Fact]
    public async Task A_source_that_cannot_be_recorded_is_told_once_and_everything_else_goes_on()
    {
        _devices.Refuse = new IOException("It is used by another program.");
        var vm = Recorder(new VideoSources { Microphone = true, Camera = true }, VideoPointer.InPicture, oneProgram: false);
        await vm.StartAsync();
        await Until(() => { lock (_said.Errors) return _said.Errors.Count == 1; }, "The message");
        Assert.Contains("The microphone could not be recorded; everything else is still being recorded.", _said.Errors[0]);
        Assert.Contains("used by another program", _said.Errors[0]);
        await Until(() => vm.TrackLights.Count == 2, "The camera's light");
        await vm.StopAsync();
        Assert.Single(_said.Errors);
        Assert.Equal(new[] { TrackKind.Camera }, _rec.Session!.Tracks.Select(t => t.Kind));
        Assert.Equal("Save camera", vm.SaveTracksText);
        Assert.NotNull(_rec.Session.ScreenVideoFile);
    }

    [Fact]
    public async Task What_needs_a_look_is_said_while_recording()
    {
        var vm = Recorder(new VideoSources { Microphone = true, Sound = ComputerSound.OneProgram }, VideoPointer.InPicture);
        await vm.StartAsync();
        await Until(() => vm.TrackLights.Count == 3 && _devices.Made.Count == 2, "Everything being recorded");
        Assert.Null(vm.VideoNote);
        _devices.Made[TrackKind.App].Ready = false;
        await Until(() => vm.TrackLights[2].Words == "Waiting for sample: its sound is recorded as soon as it runs.", "Waiting for the program");
        Assert.True(vm.TrackLights[2].NeedsLook);
        Assert.Contains("Waiting for sample", vm.TrackLightsText);
        _video.Notice = "The recorded window was closed.";
        await Until(() => vm.VideoNote is not null, "The note");
        Assert.Equal(_video.Notice, vm.VideoNote);
        await vm.StopAsync();
        Assert.Null(vm.VideoNote);
    }

    [Fact]
    public async Task A_problem_that_ends_the_recording_keeps_the_sound_and_the_video()
    {
        var vm = Recorder(new VideoSources { Microphone = true }, VideoPointer.InPicture, oneProgram: false);
        await vm.StartAsync();
        await Until(() => vm.TrackLights.Count == 2 && _devices.Made.Count == 1 && _devices.Made[TrackKind.Microphone].Heard is not null, "The microphone");
        _devices.Made[TrackKind.Microphone].Say(5000);
        _rec.Fail();
        await Until(() => vm.State == RecorderState.Review, "The review");
        Assert.False(vm.IsRecordingVideo);
        Assert.Equal("screen.mp4", _rec.Session!.ScreenVideoFile);
        Assert.Equal(TrackKind.Microphone, Assert.Single(_rec.Session.Tracks).Kind);
        Assert.True(_devices.Made[TrackKind.Microphone].Stopped);
    }

    [Fact]
    public async Task A_system_that_cannot_record_windows_by_themselves_records_the_screen()
    {
        _video.Programs = false;
        var vm = Recorder(VideoSources.None, VideoPointer.InPicture);
        await vm.StartAsync();
        Assert.True(vm.IsRecordingVideo);
        Assert.Null(_video.Program);
        Assert.Equal("The screen is being recorded.", Assert.Single(vm.TrackLights).Words);
        await vm.StopAsync();
        Assert.Empty(_rec.Session!.Tracks);
    }

    [Fact]
    public async Task A_screen_video_that_stopped_on_the_way_is_kept_as_far_as_it_goes()
    {
        var vm = Recorder(new VideoSources { Microphone = true });
        await vm.StartAsync();
        await Until(() => vm.TrackLights.Count == 2, "Both being recorded");
        _video.Fail("The disk is full.");
        await Until(() => vm.TrackLights.Count == 1, "The screen's light going out");
        Assert.Equal(TrackKind.Microphone, vm.TrackLights[0].Kind);     // what else is recorded goes on
        Assert.Equal("The screen video stopped recording; the steps are still being recorded. What was recorded of it until now is kept.\n\nThe disk is full.", Assert.Single(_said.Errors));
        await Task.Delay(150);
        _video.EndsEarlyAt = 0.05;
        await vm.StopAsync();
        var session = _rec.Session!;
        Assert.Equal((TrackFiles.Screen, 0.05), (session.ScreenVideoFile, session.ScreenVideoSeconds));
        Assert.InRange(Assert.Single(session.Tracks, t => t.Kind == TrackKind.Microphone).Seconds, 0.14, 60);
        Assert.Single(_said.Errors);     // it was said once

        // An encoder that does not answer at the end: that is known only then.
        _rec.CloseSession(false);
        _said.Errors.Clear();
        _video.EndsEarlyAt = null;
        vm = Recorder(VideoSources.None);
        await vm.StartAsync();
        await Until(() => vm.TrackLights.Count == 1, "The screen being recorded");
        await Task.Delay(150);
        _video.EndsEarlyAt = 0.1;
        await vm.StopAsync();
        Assert.Equal(0.1, _rec.Session!.ScreenVideoSeconds);
        Assert.Equal("The end of the screen video is missing, as the video encoder did not answer any more. What was recorded until then is kept.", Assert.Single(_said.Errors));

        // And one that wrote nothing: there is no video.
        _rec.CloseSession(false);
        _said.Errors.Clear();
        vm = Recorder(VideoSources.None);
        await vm.StartAsync();
        await Until(() => vm.TrackLights.Count == 1, "The screen being recorded");
        await Task.Delay(50);
        _video.EndsEarlyAt = 0;
        await vm.StopAsync();
        Assert.Equal("The screen video could not be finished.\n\nThe video encoder did not answer any more.", Assert.Single(_said.Errors));
        Assert.Null(_rec.Session!.ScreenVideoFile);
        Assert.False(vm.HasScreenVideo);
    }

    [Fact]
    public async Task After_a_crash_the_screen_video_is_offered_with_the_sound()
    {
        var session = new RecordingSession { StartedAt = _clock.Now };
        _store.Create(session);
        var folder = _store.FolderOf(session.Id)!;
        var (fragments, _) = Core.FragmentedVideo.Make(Directory.CreateDirectory(Path.Combine(_dir.Path, "made")).FullName, sound: false);
        File.WriteAllBytes(Path.Combine(folder, TrackFiles.Screen), fragments.AsSpan(0, fragments.Length - 300).ToArray());
        using (var file = new SoundTrackFile(Path.Combine(folder, TrackFiles.Microphone), 48_000, 1)) file.Add(Enumerable.Repeat((short)3000, 48_000).ToArray(), 0, true);
        TrackFiles.Keep(folder, new TrackJournal(new[] { new RecordedTrack(TrackKind.Microphone, TrackFiles.Microphone, Name: "Desk microphone") }, new[] { new VideoPause(1, 2) }));

        var vm = Recorder(VideoSources.None);
        Assert.True(await vm.OfferRecoveryAsync());
        Assert.Contains("What was recorded of the screen and the microphone until then was kept.", _said.Asked.Single());
        Assert.DoesNotContain("not finished", _said.Asked.Single());
        Assert.True(vm.HasScreenVideo);
        var kept = _store.Load(session.Id)!;
        Assert.Equal((TrackFiles.Screen, 1), (kept.ScreenVideoFile, kept.VideoPauses.Count));
        Assert.True(kept.ScreenVideoSeconds > 3, $"{kept.ScreenVideoSeconds}");
    }

    [Fact]
    public async Task After_a_crash_the_sound_that_was_recorded_is_offered_and_kept()
    {
        // A recording without a step yet: its video was not finished, its sound ends in the middle.
        var session = new RecordingSession { StartedAt = _clock.Now };
        _store.Create(session);
        var folder = _store.FolderOf(session.Id)!;
        File.WriteAllBytes(Path.Combine(folder, TrackFiles.Screen), new byte[500]);
        using (var file = new SoundTrackFile(Path.Combine(folder, TrackFiles.Microphone), 48_000, 1)) file.Add(Enumerable.Repeat((short)3000, 48_000).ToArray(), 0, true);
        TrackFiles.Keep(folder, new TrackJournal(new[] { new RecordedTrack(TrackKind.Microphone, TrackFiles.Microphone, Name: "Desk microphone") }, Array.Empty<VideoPause>()));

        var vm = Recorder(VideoSources.None);
        _said.Answer = PromptResult.Cancel;
        Assert.False(await vm.OfferRecoveryAsync());
        Assert.Contains("The screen video was not finished and cannot be played. What was recorded of the microphone until then was kept.", _said.Asked.Single());
        Assert.NotNull(_store.FolderOf(session.Id));   // asked again the next time
        _said.Answer = PromptResult.Yes;
        Assert.True(await vm.OfferRecoveryAsync());
        var track = Assert.Single(_rec.Session!.Tracks);
        Assert.Equal((TrackKind.Microphone, "Desk microphone"), (track.Kind, track.Name));
        Assert.Equal(1.0, track.Seconds, 0.01);
        Assert.True(vm.HasRecordedTracks);
        Assert.Equal(track, Assert.Single(_store.Load(session.Id)!.Tracks));
        Assert.False(File.Exists(Path.Combine(folder, TrackFiles.Journal)));
    }

    // ------------------------------------------------------------------ how it is put together

    private static object? Field(object o, string name) => o.GetType().GetField(name, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(o);

    /// <summary>The program's own parts are made and handed over; no device is asked for.</summary>
    [Fact]
    public void The_program_gives_the_recorder_and_the_settings_their_devices()
    {
        var container = new Prism.DryIoc.DryIocContainerExtension();
        ClickTrail.Presentation.PresentationRegistrations.Register(container, Path.Combine(_dir.Path, "sessions"), Path.Combine(_dir.Path, "settings.json"));
        var tracks = Assert.IsType<TrackRecorder>(container.Resolve(typeof(TrackRecorder)));
        Assert.IsType<ClickTrail.Windows.SoundDevices>(Field(tracks, "_devices"));
        Assert.IsType<ClickTrail.Windows.CameraRecorder>(Field(tracks, "_cameras"));
        Assert.IsType<ClickTrail.Windows.PointerReader>(Field(tracks, "_pointers"));
        var page = container.Resolve(typeof(SettingsViewModel));
        Assert.NotNull(Field(page, "_soundDevices"));
        Assert.NotNull(Field(page, "_cameras"));
        // The order in which the container fills what a recorder may be given is by type: the tracks are among them.
        Assert.Contains(typeof(RecorderViewModel).GetConstructors().Single().GetParameters(), p => p.ParameterType == typeof(TrackRecorder) && container.IsRegistered(p.ParameterType));
    }

    [Fact]
    public void The_organisations_rules_are_read_from_the_registry_and_silence_the_editors_microphone_too()
    {
        var root = @"Software\ClickTrailTests\" + Guid.NewGuid().ToString("N");
        try
        {
            using (var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(root))
            {
                key.SetValue("DisableSoundRecording", 1, Microsoft.Win32.RegistryValueKind.DWord);
                key.SetValue("DisableCameraRecording", 1, Microsoft.Win32.RegistryValueKind.DWord);
            }
            var rules = ClickTrail.Windows.PolicyReader.Read(Microsoft.Win32.Registry.CurrentUser, Microsoft.Win32.Registry.CurrentUser, root);
            Assert.True(rules.IsManaged && rules.DisableSoundRecording && rules.DisableCameraRecording);
            Assert.Equal(new[] { "a microphone and the computer's sound cannot be recorded", "a camera cannot be recorded" }, rules.Describe());
        }
        finally { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(root, throwOnMissingSubKey: false); }
        var none = new ClickTrail.Core.Studio.NoVoiceInput();
        Assert.Empty(none.Microphones);
        Assert.Contains("Your organisation", Assert.Throws<IOException>(() => none.Start(null, _ => { })).Message);
    }

    // ------------------------------------------------------------------ settings

    private SettingsViewModel Page(ISettingsService? settings = null, PresetStore? presets = null) => new(settings ?? _settings, _files, _said, presets: presets, soundDevices: _devices, cameras: _camera);

    [Fact]
    public async Task What_is_chosen_on_the_page_is_what_the_page_shows_the_next_time()
    {
        var page = Page();
        Assert.False(page.RecordScreen || page.RecordMicrophone || page.RecordSound || page.RecordCamera);
        Assert.Equal((VideoPointer.InPicture, VideoQuality.Balanced), (page.PointerInVideo, page.Quality));
        // Devices are looked up when their list is opened, not before.
        Assert.Equal((0, 0), (_devices.Looks, _camera.Looks));
        page.ReadMicrophones();
        await page.ReadCamerasAsync();
        Assert.Equal(new[] { SettingsViewModel.UsualMicrophone, "Desk microphone", "Headset" }, page.Microphones);
        Assert.Equal(new[] { SettingsViewModel.UsualCamera, "Desk camera", "Other camera" }, page.Cameras);

        (page.RecordScreen, page.PointerInVideo, page.Quality) = (true, VideoPointer.Apart, VideoQuality.Sharp);
        (page.RecordMicrophone, page.Microphone) = (true, "Headset");
        (page.RecordSound, page.SoundFrom) = (true, ComputerSound.OneProgram);
        (page.RecordCamera, page.Camera, page.CameraSize) = (true, "Other camera", "VGA");
        Assert.True(page.HasProgramSoundNote);
        Assert.StartsWith("The screen that the pointer is on at the start is recorded.", page.WhatIsRecordedText);
        page.Scope = RecordScope.OneApp;
        page.ScopeApp = "sample";
        Assert.StartsWith("Only the windows of sample are recorded, also when others lie over them.", page.WhatIsRecordedText);
        Assert.False(page.HasProgramSoundNote);
        page.OkCommand.Execute();

        var video = _settings.Current.Video!;
        Assert.Equal((true, VideoPointer.Apart, VideoQuality.Sharp), (video.RecordScreen, video.Pointer, video.Quality));
        Assert.Equal(new VideoSources { Microphone = true, MicrophoneName = "Headset", Sound = ComputerSound.OneProgram, Camera = true, CameraName = "Other camera", CameraSize = "VGA" }, video.Sources);
        var again = Page();
        Assert.Equal((true, "Headset", true, ComputerSound.OneProgram, true, "Other camera", "VGA"), (again.RecordMicrophone, again.Microphone, again.RecordSound, again.SoundFrom, again.RecordCamera, again.Camera, again.CameraSize));
        Assert.Contains("Headset", again.Microphones);   // shown although nobody has looked which there are
        // Turned off: which one was chosen is remembered.
        again.RecordMicrophone = again.RecordSound = again.RecordCamera = false;
        again.OkCommand.Execute();
        Assert.False(_settings.Current.Video!.Sources!.Any);
        Assert.Equal("Headset", Page().Microphone);
    }

    [Fact]
    public void A_preset_never_turns_a_microphone_or_a_camera_on()
    {
        var presets = new PresetStore(Path.Combine(_dir.Path, "presets"));
        var page = Page(presets: presets);
        (page.RecordScreen, page.RecordMicrophone, page.RecordCamera, page.RecordSound) = (true, true, true, true);
        page.OkCommand.Execute();
        presets.Save("With sound", "", _settings.Current);

        // Someone who chose neither: the preset turns the screen video on, and nothing else.
        var other = new InMemorySettingsService();
        var theirs = Page(other, presets);
        theirs.SelectedPreset = theirs.Presets.First(p => p.Name == "With sound");
        theirs.ApplyPresetCommand.Execute();
        Assert.True(theirs.RecordScreen);
        Assert.False(theirs.RecordMicrophone || theirs.RecordCamera || theirs.RecordSound);

        // Someone who had chosen a microphone while no screen video was recorded: turning that on is not a yes to the microphone.
        var chosen = Page(new InMemorySettingsService(), presets);
        chosen.RecordMicrophone = true;
        chosen.SelectedPreset = chosen.Presets.First(p => p.Name == "With sound");
        chosen.ApplyPresetCommand.Execute();
        Assert.True(chosen.RecordScreen);
        Assert.False(chosen.RecordMicrophone);
    }

    [Fact]
    public void An_organisations_rules_are_said_on_the_page()
    {
        var rules = new OrganizationPolicy { DisableSoundRecording = true };
        var page = Page(new PolicySettingsService(_settings, rules));
        Assert.False(page.SoundAllowed);
        Assert.True(page.CameraAllowed && page.SomeForbidden);
        Assert.Equal("Your organisation has turned off recording a microphone and the computer's sound.", page.ForbiddenText);
        Assert.False(Page().SomeForbidden);
    }

    [Fact]
    public void What_a_video_takes_is_told_for_the_size_and_quality_chosen()
    {
        var page = Page();
        (page.VideoSize, page.FramesPerSecond) = (VideoResolution.Find("Full HD"), 30);
        Assert.Equal("About 8 MB a minute while you type and click, and up to 190 MB when most of the screen moves all the time.", page.QualityText);
        page.Quality = VideoQuality.Small;
        Assert.StartsWith("About 5 MB a minute while you type and click, and up to 110 MB", page.QualityText);
        page.Quality = VideoQuality.Sharp;
        Assert.StartsWith("About 11 MB a minute while you type and click, and up to 220 MB", page.QualityText);
        Assert.Contains("Full HD", page.ScreenVideoSizeText);
        page.PointerInVideo = VideoPointer.Apart;
        Assert.Contains("For a screen of 1920 x 1080", page.ScreenVideoSizeText);
        Assert.Contains("never typed text", page.PointerText);
        Assert.Equal(("About 350 MB an hour.", "About 690 MB an hour."), (page.MicrophoneRoom, page.SoundRoom));
        Assert.StartsWith("Up to ", page.CameraRoom);
    }

    [Theory]
    [InlineData("microphone", SettingsViewModel.ScreenVideoPage)]
    [InlineData("webcam", SettingsViewModel.ScreenVideoPage)]
    [InlineData("screen video", SettingsViewModel.ScreenVideoPage)]
    [InlineData("pointer kept apart", SettingsViewModel.ScreenVideoPage)]
    [InlineData("frame rate", 4)]
    [InlineData("quality", 4)]
    public void The_search_finds_the_page(string words, int number)
    {
        var page = Page();
        page.FindText = words;
        Assert.Equal(number, page.SelectedPage);
    }

    // ------------------------------------------------------------------ how it looks

    [Theory]
    [InlineData(ThemeVariant.ModernLight, true, false)]
    [InlineData(ThemeVariant.ModernDark, true, false)]
    [InlineData(ThemeVariant.Classic, true, false)]
    [InlineData(ThemeVariant.ModernLight, false, false)]
    [InlineData(ThemeVariant.ModernLight, true, true)]
    [InlineData(ThemeVariant.ModernDark, true, true)]
    public void The_page_shows_what_is_recorded(ThemeVariant variant, bool on, bool forbidden) => StaTest.Run(() =>
    {
        Styles();
        var rules = new OrganizationPolicy { DisableSoundRecording = forbidden };
        var page = Page(new PolicySettingsService(new InMemorySettingsService(), rules));
        page.SelectedPage = SettingsViewModel.ScreenVideoPage;
        page.RecordScreen = on;
        (page.RecordMicrophone, page.RecordSound, page.SoundFrom, page.RecordCamera) = (on && !forbidden, on && !forbidden, ComputerSound.OneProgram, on);
        page.PointerInVideo = on ? VideoPointer.Apart : VideoPointer.InPicture;
        ReviewRenderingTests.Snapshot(variant, "settings-screen-video" + (on ? "" : "-off") + (forbidden ? "-forbidden" : ""), 660, 640, new SettingsView { DataContext = page });
    });

    [Theory]
    [InlineData(ThemeVariant.ModernLight)]
    [InlineData(ThemeVariant.ModernDark)]
    [InlineData(ThemeVariant.Contrast)]
    public void The_video_page_has_the_quality(ThemeVariant variant) => StaTest.Run(() =>
    {
        Styles();
        var page = Page();
        page.SelectedPage = 4;
        ReviewRenderingTests.Snapshot(variant, "settings-video-quality", 660, 640, new SettingsView { DataContext = page });
    });

    private static void Styles()
    {
        if (Application.Current!.Resources.MergedDictionaries.Count == 0)
            Application.Current.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri(ThemeService.ControlsUri) });
    }

    /// <summary>The recording bar and the pill while everything is recorded and something needs a look.</summary>
    [Theory]
    [InlineData(ThemeVariant.ModernLight)]
    [InlineData(ThemeVariant.ModernDark)]
    [InlineData(ThemeVariant.Contrast)]
    [InlineData(ThemeVariant.Classic)]
    public void The_recording_bar_and_the_pill_show_what_is_recorded(ThemeVariant variant) => StaTest.Run(() =>
    {
        Styles();
        // As in the program: what happens on other threads is told on the windows' own.
        var before = System.Threading.SynchronizationContext.Current;
        System.Threading.SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
        void Pump(Func<bool> done, string what)
        {
            // A moment, and up to three minutes on a computer that is very busy.
            var time = System.Diagnostics.Stopwatch.StartNew();
            while (!done() && time.Elapsed.TotalMinutes < 3)
            {
                var frame = new System.Windows.Threading.DispatcherFrame();
                var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };
                timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
                timer.Start();
                System.Windows.Threading.Dispatcher.PushFrame(frame);
            }
            Assert.True(done(), what + " did not happen in three minutes.");
        }
        void Draw(RecorderViewModel vm, string name)
        {
            foreach (var (window, part, width, height) in new (Window, string, int, int)[] { (new MainWindow(vm), "bar", 900, 130), (new PillWindow(vm), "pill", 620, 90) })
            {
                var content = (FrameworkElement)window.Content;
                window.Content = null;
                foreach (var key in window.Resources.Keys) content.Resources[key] = window.Resources[key];
                content.DataContext = vm;
                content.SetResourceReference(System.Windows.Documents.TextElement.FontFamilyProperty, "UiFontFamily");
                content.VerticalAlignment = VerticalAlignment.Top;
                if (part == "pill") content.HorizontalAlignment = HorizontalAlignment.Left;
                ReviewRenderingTests.Snapshot(variant, $"recording-{part}{name}", width, height, content);
            }
        }
        try
        {
            var vm = Recorder(new VideoSources { Microphone = true, Sound = ComputerSound.Everything, Camera = true }, VideoPointer.InPicture, oneProgram: false);
            // They are heard again and again: a level is shown for a moment, and a microphone that is quiet for long needs a look.
            bool Heard(bool done)
            {
                lock (_devices.Asked)
                    foreach (var (kind, sound) in _devices.Made)
                        if (sound.Heard is not null) sound.Say((short)(kind == TrackKind.Microphone ? 6000 : 1500));
                return done;
            }
            var started = vm.StartAsync();
            Pump(() => Heard(started.IsCompleted && vm.TrackLights.Count == 4 && vm.TrackLights.All(l => !l.NeedsLook)), "Everything being recorded");
            Pump(() => Heard(vm.TrackLights[1].Level > 0 && vm.TrackLights[2].Level > 0), "The levels");
            Draw(vm, "");
            _video.Notice = "The recorded window was closed. The video shows its last picture until sample opens another one.";
            Pump(() => vm.VideoNote is not null, "The note");
            _settings.TryUpdate(_settings.Current with { Recording = _settings.Current.Recording with { KeepTypedText = true } });      // "Text is kept" beside the lights
            Draw(vm, "-note");
            var stopped = vm.StopAsync();
            Pump(() => stopped.IsCompleted, "The end");
            Assert.Equal(3, _rec.Session!.Tracks.Count);
        }
        finally
        {
            System.Threading.SynchronizationContext.SetSynchronizationContext(before);
        }
    });

    /// <summary>The symbols as the recording bar and the pill show them: everything well, something to look at, and a pause.</summary>
    [Theory]
    [InlineData(ThemeVariant.ModernLight)]
    [InlineData(ThemeVariant.ModernDark)]
    [InlineData(ThemeVariant.Contrast)]
    [InlineData(ThemeVariant.Classic)]
    public void The_recording_symbols_can_be_told_apart(ThemeVariant variant) => StaTest.Run(() =>
    {
        Styles();
        TrackState S(TrackKind kind, double level = 0, bool quiet = false, bool waiting = false) => new(kind, "sample", level, quiet, waiting);
        FrameworkElement Row(Brush? ink, params TrackLight[] lights)
        {
            var view = new TrackLightsView { DataContext = new { TrackLights = lights }, Margin = new Thickness(12) };
            if (ink is null) view.SetResourceReference(Control.ForegroundProperty, "ReviewTextBrush"); else view.Foreground = ink;
            return view;
        }
        TrackLight[] Lights(bool paused, bool trouble) => new[]
        {
            new TrackLight(S(TrackKind.Screen), paused), new TrackLight(S(TrackKind.Microphone, trouble ? 0 : 0.7, quiet: trouble), paused), new TrackLight(S(TrackKind.System, 0.35), paused),
            new TrackLight(S(TrackKind.App, 0, waiting: trouble), paused), new TrackLight(S(TrackKind.Camera, waiting: trouble), paused),
        };
        var all = new StackPanel();
        all.Children.Add(Row(null, Lights(false, false)));
        all.Children.Add(Row(null, Lights(false, true)));
        all.Children.Add(Row(null, Lights(true, false)));
        all.Children.Add(new Border { Background = new SolidColorBrush(Color.FromRgb(32, 32, 32)), Child = Row(Brushes.White, Lights(false, false)) });
        all.LayoutTransform = new ScaleTransform(3, 3);   // large enough to look at
        ReviewRenderingTests.Snapshot(variant, "recording-symbols", 720, 620, all, little: false);
    });
}
