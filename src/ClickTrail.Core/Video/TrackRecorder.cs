using ClickTrail.Core.Model;
using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Core.Video;

/// <summary>What to record beside a screen video.</summary>
/// <param name="Folder">The recording's folder.</param>
/// <param name="Pointer">The pointer is not in the picture: keep it beside.</param>
/// <param name="Area">The size of the recorded area in pixels.</param>
/// <param name="Place">Where a place of the screen is in that area.</param>
/// <param name="Program">The recorded program's name, for its sound alone; null when the recording is not of one program.</param>
public sealed record TrackPlan(string Folder, VideoSources Sources, bool Pointer, (int Width, int Height) Area, Func<PixelPoint, AreaPlace?> Place, string? Program = null);

/// <summary>A source could not be started, or stopped on the way; the others go on.</summary>
public sealed record TrackProblem(TrackKind Kind, string Message);

/// <summary>One source while it is recorded, as the recording bar shows it.</summary>
/// <param name="Level">How loud it is, 0 to 1.</param>
/// <param name="Quiet">Nothing has been heard from a microphone for a while.</param>
/// <param name="Waiting">It is not there yet: a device is being opened, the program has not been started.</param>
public sealed record TrackState(TrackKind Kind, string Name, double Level = 0, bool Quiet = false, bool Waiting = false);

/// <summary>
/// Records what belongs to a screen video beside it, each source in a file of its own: the pointer, a microphone, the computer's
/// sound or one program's, a camera. All of them start, pause and end with the video and share its time (see
/// <see cref="TrackClock"/>). A source that fails is told about and left; the others and the video go on.
/// </summary>
public sealed class TrackRecorder : IDisposable
{
    /// <summary>After so many seconds without a sound from a microphone, that is said: it may be muted.</summary>
    public const double QuietSeconds = 8;

    private sealed class Sound(TrackKind kind)
    {
        public TrackKind Kind { get; } = kind;
        public ISoundSource? Source { get; set; }
        public SoundTrackFile? File { get; set; }
        public SoundMeter Meter { get; } = new();
        public string Name { get; set; } = "";
        public int Stretch { get; set; } = -1;
        public Task Opening { get; set; } = Task.CompletedTask;
        public volatile bool Ended;
        public object Gate { get; } = new();
    }

    private readonly ISoundDevices? _devices;
    private readonly ICameraRecorder? _cameras;
    private readonly IPointerReader? _pointers;
    private readonly List<Sound> _sounds = new();
    private TrackClock _clock = new();
    private PointerRecorder? _pointer;
    private Task<string?>? _camera;
    private string _cameraName = "";
    private volatile bool _cameraFailed;
    private string _folder = "";
    private long _began;
    /// <summary>Counts starts and stops: what a camera of an earlier one still says is of no interest.</summary>
    private int _turn;

    /// <summary>How long a device may take to open or to close when everything is stopped. After that it is left to itself.</summary>
    internal TimeSpan Patience { get; init; } = TimeSpan.FromSeconds(10);

    public TrackRecorder(ISoundDevices? sounds = null, ICameraRecorder? cameras = null, IPointerReader? pointers = null) => (_devices, _cameras, _pointers) = (sounds, cameras, pointers);

    public bool IsRecording { get; private set; }

    /// <summary>A source could not be started or stopped by itself. Raised on a worker thread.</summary>
    public event EventHandler<TrackProblem>? Failed;
    /// <summary>A source has begun. Raised on a worker thread.</summary>
    public event EventHandler? Changed;

    /// <summary>Starts everything in the plan. Devices are opened in the background: a sound that begins a little later has silence before it.</summary>
    /// <param name="video">Where the screen video is now, in seconds.</param>
    public void Start(TrackPlan plan, double video)
    {
        if (IsRecording) throw new InvalidOperationException(T("The sound and the pointer are being recorded already."));
        _clock = new TrackClock();
        _clock.Go(_began = TrackClock.Now, video);
        (_folder, _cameraFailed, _camera, _cameraName) = (plan.Folder, false, null, "");
        _sounds.Clear();
        IsRecording = true;
        if (plan.Pointer && _pointers is not null)
        {
            _pointer = new PointerRecorder(_pointers, _clock, Path.Combine(plan.Folder, TrackFiles.Pointer), plan.Area, plan.Place);
            _pointer.Start();
        }
        var s = plan.Sources;
        int turn = Interlocked.Increment(ref _turn);
        if (_devices is not null)
        {
            if (s.Microphone) Open(TrackKind.Microphone, () => _devices.Microphone(s.MicrophoneName));
            if (s.Sound == ComputerSound.Everything) Open(TrackKind.System, _devices.Computer);
            else if (s.Sound == ComputerSound.OneProgram)
            {
                if (plan.Program is { Length: > 0 } program) Open(TrackKind.App, () => _devices.Program(program));
                else Tell(TrackKind.App, T("The sound of one program is recorded only when the recording is of one program. Choose one program on the Recording page of Settings, or \"Everything it plays\" on the Screen video page."));
            }
        }
        if (s.Camera && _cameras is not null)
            _camera = Task.Run(async () =>
            {
                try
                {
                    _cameraName = await _cameras.StartAsync(Path.Combine(plan.Folder, TrackFiles.Camera), s.CameraName, VideoResolution.Find(s.CameraSize), _clock, ex => CameraFailed(turn, T($"The camera stopped; everything else is still being recorded.\n\n{ex.Message}"))).ConfigureAwait(false);
                    Changed?.Invoke(this, EventArgs.Empty);
                    _ = TellBeginAsync(turn);
                    return _cameraName;
                }
                catch (Exception ex) when (ex is not OutOfMemoryException) { CameraFailed(turn, T($"The camera could not be started; everything else is still being recorded.\n\n{ex.Message}")); return null; }
            });
    }

    private void CameraFailed(int turn, string message)
    {
        if (turn != Volatile.Read(ref _turn)) return;
        _cameraFailed = true;
        Tell(TrackKind.Camera, message);
    }

    /// <summary>Where the camera's video begins is known with its first picture. That is told too: after a crash, nothing else says it.</summary>
    private async Task TellBeginAsync(int turn)
    {
        for (int k = 0; k < 100 && turn == Volatile.Read(ref _turn) && _cameras!.Begins is null; k++) await Task.Delay(100).ConfigureAwait(false);
        if (turn == Volatile.Read(ref _turn) && _cameras!.Begins is not null) Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Open(TrackKind kind, Func<ISoundSource> source)
    {
        var sound = new Sound(kind);
        string path = Path.Combine(_folder, TrackFiles.NameOf(kind));
        lock (_sounds) _sounds.Add(sound);
        sound.Opening = Task.Run(() =>
        {
            try
            {
                sound.Source = source();
                sound.Name = sound.Source.Name;
                lock (sound.Gate)
                {
                    if (sound.Ended) return;   // everything was stopped before the device answered
                    sound.File = new SoundTrackFile(path, sound.Source.Rate, sound.Source.Channels);
                }
                sound.Source.Start(block => Heard(sound, block), ex => End(sound, ex));
                Changed?.Invoke(this, EventArgs.Empty);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                if (sound.Ended) return;
                sound.Ended = true;
                Tell(kind, T($"{Capital(TrackFiles.Words(kind))} could not be recorded; everything else is still being recorded.\n\n{ex.Message}"));
            }
        });
    }

    private static string Capital(string words) => char.ToUpperInvariant(words[0]) + words[1..];
    private void Tell(TrackKind kind, string message) => Failed?.Invoke(this, new(kind, message));

    /// <summary>A block from a device, on the device's thread: the parts that are in the video go into the file, at their places.</summary>
    private void Heard(Sound sound, SoundBlock block)
    {
        if (sound.Ended || sound.File is not { } file) return;
        int channels = sound.Source!.Channels, rate = sound.Source.Rate, count = block.Count / channels;
        try
        {
            lock (sound.Gate)
            {
                if (count == 0)
                {
                    // A second behind, as something heard just now may still be on its way.
                    if (_clock.At(block.At) - 1 is var until && until > file.Seconds) file.Rest(until);
                    return;
                }
                foreach (var part in _clock.Parts(block.At, count, rate))
                {
                    var samples = block.Samples.AsSpan(part.Skip * channels, part.Take * channels);
                    file.Add(samples, part.At, block.Fresh || part.Stretch != sound.Stretch);
                    sound.Stretch = part.Stretch;
                    sound.Meter.Heard(samples, part.At + part.Take / (double)rate);
                }
            }
            if (file.Full) End(sound, new IOException(T("Its file has reached the largest size such a file can have (about 12 hours of one channel, 6 of two).")));
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException) { End(sound, ex); }
    }

    /// <summary>A sound cannot go on: what there is of it stays.</summary>
    private void End(Sound sound, Exception why)
    {
        lock (sound.Gate)
        {
            if (sound.Ended) return;
            sound.Ended = true;
        }
        Tell(sound.Kind, T($"{Capital(TrackFiles.Words(sound.Kind))} is not recorded any more; everything else is. What was recorded of it until now is kept.\n\n{why.Message}"));
        // Not from here: this may be the device's own thread, which stopping waits for.
        _ = Task.Run(() => { try { sound.Source?.Stop(); } catch (Exception ex) when (ex is IOException or InvalidOperationException) { } });
    }

    private static void Close(ISoundSource? source)
    {
        try { source?.Stop(); source?.Dispose(); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { /* what was heard is in the file */ }
    }

    /// <summary>Whether something ends before the patience does.</summary>
    private async Task<bool> InTimeAsync(Task work) => await Task.WhenAny(work, Task.Delay(Patience)).ConfigureAwait(false) == work;

    private void TellSilent(TrackKind kind) => Tell(kind, T($"{Capital(TrackFiles.Words(kind))} did not answer, so nothing of it was recorded."));

    /// <summary>The video stands still: nothing that is heard or seen from now on is kept.</summary>
    public void Pause() => _clock.Hold(TrackClock.Now);

    /// <summary>The video goes on, and is at <paramref name="video"/> seconds.</summary>
    public void Resume(double video) { if (IsRecording) _clock.Go(TrackClock.Now, video); }

    /// <summary>A step was recorded; for the pointer kept apart.</summary>
    /// <param name="after">How long after <see cref="Start"/> it happened, pauses included.</param>
    public void Add(RecordedStep step, TimeSpan after) => _pointer?.Add(step, _clock.At(_began + (long)(after.TotalSeconds * System.Diagnostics.Stopwatch.Frequency)));

    /// <summary>The sources as they are now, for the recording bar. Asked about ten times a second.</summary>
    public IReadOnlyList<TrackState> States()
    {
        if (!IsRecording) return Array.Empty<TrackState>();
        var states = new List<TrackState>();
        double now = _clock.At(TrackClock.Now);
        Sound[] sounds;
        lock (_sounds) sounds = _sounds.ToArray();
        foreach (var s in sounds)
            if (!s.Ended)
                states.Add(new(s.Kind, s.Name, s.Meter.Read(), s.Kind == TrackKind.Microphone && s.Opening.IsCompleted && s.Meter.QuietFor(now) >= QuietSeconds,
                    !s.Opening.IsCompleted || s.Source is { Ready: false }));
        if (_camera is not null && !_cameraFailed) states.Add(new(TrackKind.Camera, _cameraName, Waiting: !_camera.IsCompleted));
        return states;
    }

    /// <summary>What is being recorded, for after a crash (see <see cref="TrackFiles.Keep"/>).</summary>
    public IReadOnlyList<RecordedTrack> Known()
    {
        var list = new List<RecordedTrack>();
        if (_pointer is not null) list.Add(new(TrackKind.Pointer, TrackFiles.Pointer));
        lock (_sounds) list.AddRange(_sounds.Where(s => s.File is not null).Select(s => new RecordedTrack(s.Kind, TrackFiles.NameOf(s.Kind), Name: Named(s.Name))));
        if (_cameraName.Length > 0) list.Add(new(TrackKind.Camera, TrackFiles.Camera, _cameras?.Begins ?? 0, Name: _cameraName));
        return list;
    }

    private static string? Named(string name) => name.Length == 0 ? null : name;

    /// <summary>Stops everything and finishes the files, each as long as the video. It ends also when a device does not answer.</summary>
    /// <param name="video">The length of the screen video in seconds.</param>
    public async Task<IReadOnlyList<RecordedTrack>> StopAsync(double video)
    {
        if (!IsRecording) return Array.Empty<RecordedTrack>();
        _clock.Hold(TrackClock.Now);
        var tracks = new List<RecordedTrack>();
        try
        {
            if (_pointer is { } pointer)
            {
                try
                {
                    var track = await Task.Run(pointer.Stop).ConfigureAwait(false);
                    if (track.Path.Count > 0 || track.Presses.Count > 0) tracks.Add(new(TrackKind.Pointer, TrackFiles.Pointer, 0, video));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Tell(TrackKind.Pointer, T("The pointer could not be saved.\n\n") + ex.Message); }
            }
            Sound[] sounds;
            lock (_sounds) sounds = _sounds.ToArray();
            tracks.AddRange((await Task.WhenAll(sounds.Select(s => FinishAsync(s, video))).ConfigureAwait(false)).OfType<RecordedTrack>());
            bool silent = _camera is not null && !await InTimeAsync(_camera).ConfigureAwait(false);
            if (silent) TellSilent(TrackKind.Camera);
            Interlocked.Increment(ref _turn);
            if (_camera is not null && (silent ? "" : await _camera.ConfigureAwait(false)) is { } name)
            {
                try
                {
                    if (await _cameras!.StopAsync(video).ConfigureAwait(false) is { } length) tracks.Add(new(TrackKind.Camera, TrackFiles.Camera, length.Start, length.Seconds, Named(name)));
                }
                catch (Exception ex) when (ex is not OutOfMemoryException) { Tell(TrackKind.Camera, T("The camera's video could not be finished.\n\n") + ex.Message); }
            }
        }
        finally
        {
            _pointer?.Dispose();
            (_pointer, _camera, IsRecording) = (null, null, false);
            lock (_sounds) _sounds.Clear();
        }
        return tracks;
    }

    private async Task<RecordedTrack?> FinishAsync(Sound sound, double video)
    {
        if (await InTimeAsync(sound.Opening).ConfigureAwait(false)) await InTimeAsync(Task.Run(() => Close(sound.Source))).ConfigureAwait(false);
        else
        {
            // Nobody waits for it any more: it is closed when it answers after all.
            lock (sound.Gate) sound.Ended = true;
            _ = sound.Opening.ContinueWith(_ => Close(sound.Source), TaskScheduler.Default);
            TellSilent(sound.Kind);
        }
        if (sound.File is not { } file) return null;
        RecordedTrack? track = null;
        try
        {
            lock (sound.Gate)
            {
                // One that failed on the way ends where it failed.
                if (!sound.Ended || file.Seconds > video) file.Finish(video);
                else file.Finish(file.Seconds);
                if (file.Seconds > 0) track = new(sound.Kind, TrackFiles.NameOf(sound.Kind), 0, file.Seconds, Named(sound.Name));
                sound.Ended = true;
            }
        }
        catch (IOException ex) { Tell(sound.Kind, T($"{Capital(TrackFiles.Words(sound.Kind))} could not be saved to its end.\n\n{ex.Message}")); }
        finally { file.Dispose(); }
        if (track is null) Storage.ResilientIO.TryDelete(Path.Combine(_folder, TrackFiles.NameOf(sound.Kind)));
        return track;
    }

    public void Dispose()
    {
        if (IsRecording) StopAsync(_clock.At(TrackClock.Now)).GetAwaiter().GetResult();
    }
}
