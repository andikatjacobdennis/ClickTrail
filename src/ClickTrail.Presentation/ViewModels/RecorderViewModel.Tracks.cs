using System.Diagnostics;
using System.IO;
using ClickTrail.Core.Model;
using ClickTrail.Core.Settings;
using ClickTrail.Core.State;
using ClickTrail.Core.Storage;
using ClickTrail.Core.Video;
using ClickTrail.Export;
using Prism.Mvvm;

namespace ClickTrail.Presentation.ViewModels;

/// <summary>One thing that is recorded beside the steps, as the recording bar and the pill show it: a symbol, how loud it is, and what is wrong.</summary>
public sealed class TrackLight : BindableBase
{
    private double _level;
    private bool _quiet, _waiting, _paused;
    private string _name;
    private long _since = Environment.TickCount64;

    public TrackLight(TrackState state, bool paused = false) => (Kind, _name, _level, _quiet, _waiting, _paused) = (state.Kind, state.Name, paused ? 0 : state.Level, state.Quiet, state.Waiting, paused);

    public TrackKind Kind { get; }
    public bool IsSound => Kind is TrackKind.Microphone or TrackKind.System or TrackKind.App;
    /// <summary>0 to 1.</summary>
    public double Level => _level;
    /// <summary>Something needs a look: nothing is heard from the microphone, or the source is not there yet.</summary>
    public bool NeedsLook => (_quiet || _waiting) && !_paused;
    /// <summary>It is worth a line of its own: nothing is heard, or it has not been there for some seconds.</summary>
    public bool IsWorrying => !_paused && (_quiet || _waiting && Environment.TickCount64 - _since > 3000);
    /// <summary>The recording is paused: nothing of it is kept.</summary>
    public bool IsPaused => _paused;

    /// <summary>What it is and how it is, in words.</summary>
    public string Words => Kind switch
    {
        _ when _paused => T($"{Capital(Kind == TrackKind.Screen ? T("the screen video") : TrackFiles.Words(Kind))} is paused with the recording: nothing of it is kept."),
        TrackKind.Screen => _name.Length > 0 ? T($"The windows of {_name} are being recorded.") : T("The screen is being recorded."),
        TrackKind.Microphone when _quiet => T($"Nothing is heard from the microphone{Named}. Is it muted?"),
        TrackKind.App when _waiting => _name.Length > 0 ? T($"Waiting for {_name}: its sound is recorded as soon as it runs.") : T("Waiting for the program: its sound is recorded as soon as it runs."),
        _ when _waiting => T($"Waiting for {TrackFiles.Words(Kind)}{Named}."),
        TrackKind.App => T($"The sound of {_name} is being recorded."),
        TrackKind.System => T("Everything the computer plays is being recorded."),
        _ => T($"{Capital(TrackFiles.Words(Kind))} is being recorded{Named}."),
    };

    private string Named => _name.Length > 0 ? $" ({_name})" : "";
    private static string Capital(string words) => char.ToUpperInvariant(words[0]) + words[1..];

    public void Take(TrackState state, bool paused)
    {
        SetProperty(ref _level, paused ? 0 : state.Level, nameof(Level));
        if ((_name, _quiet, _waiting, _paused) == (state.Name, state.Quiet, state.Waiting, paused)) return;
        if (state.Waiting && !_waiting) _since = Environment.TickCount64;
        (_name, _quiet, _waiting, _paused) = (state.Name, state.Quiet, state.Waiting, paused);
        RaisePropertyChanged(nameof(NeedsLook));
        RaisePropertyChanged(nameof(IsPaused));
        RaisePropertyChanged(nameof(Words));
    }
}

/// <summary>The screen video and what is recorded beside it: they start, pause and stop together, with the steps.</summary>
public sealed partial class RecorderViewModel
{
    private readonly TrackRecorder? _tracks;
    private string? _videoFolder;
    /// <summary>When the steps and the tracks began, on the clock of the steps.</summary>
    private long _stepsStartTimestamp, _tracksStartTimestamp;
    private Timer? _lights;
    private string? _videoNote, _videoProgram;
    /// <summary>The screen video stopped on the way, which was said; what else is recorded goes on.</summary>
    private bool _videoFailed;
    private string _lightsText = "";

    /// <summary>What is being recorded beside the steps right now: the screen, a microphone, the computer's sound, a camera.</summary>
    public IReadOnlyList<TrackLight> TrackLights { get; private set; } = Array.Empty<TrackLight>();
    public bool HasTrackLights => TrackLights.Count > 0;
    /// <summary>The same in words, for a screen reader.</summary>
    public string TrackLightsText { get => _lightsText; private set => SetProperty(ref _lightsText, value); }

    /// <summary>Something to know while the screen video runs: the recorded window was closed, nothing is heard. Null when all is well.</summary>
    public string? VideoNote { get => _videoNote; private set => SetProperty(ref _videoNote, value); }

    /// <summary>The review's recording has sounds or a camera's video beside its steps.</summary>
    public bool HasRecordedTracks => _recording.Session is { } s && s.Tracks.Any(t => t.Kind != TrackKind.Pointer);

    /// <summary>What the button that saves them says.</summary>
    public string SaveTracksText => _recording.Session is not { } s ? T("Save sound")
        : !s.Tracks.Any(t => t.Kind == TrackKind.Camera) ? T("Save sound") : s.Tracks.Any(t => t.Kind is TrackKind.Microphone or TrackKind.System or TrackKind.App) ? T("Save sound and camera") : T("Save camera");

    private void ListenToTracks()
    {
        if (_tracks is null) return;
        _tracks.Failed += (_, problem) => Post(() => _messages.ShowError(problem.Message));
        _tracks.Changed += (_, _) => Post(KeepTrackJournal);
        // On the thread the step was made on: the pointer's track has its presses even when the window is busy.
        _recording.StepRecorded += (_, step) => _tracks.Add(step, step.Elapsed - TimeSpan.FromSeconds((_tracksStartTimestamp - _stepsStartTimestamp) / (double)_clock.Frequency));
    }

    /// <summary>The window can be seen, whoever asked for it: a recording that starts now is not a hidden one.</summary>
    public void WindowIsShown() => _windowHidden = false;

    /// <summary>The program that is recorded, when only one is.</summary>
    private string? OneProgram()
    {
        var r = _settings.Current.Recording ?? RecordingOptions.Defaults;
        return r.Scope == RecordScope.OneApp && !string.IsNullOrWhiteSpace(r.ScopeApp) ? ProgramNames.Normalize(r.ScopeApp) : null;
    }

    /// <summary>Starts the screen video when Settings asks for one, and what is recorded beside it; failures never stop the step recording.</summary>
    private async Task StartScreenVideoAsync()
    {
        var options = _settings.Current.Video ?? VideoOptions.Defaults;
        if (_screenVideo is not { } video || !options.RecordScreen || _recording.Session is not { } session || _store.FolderOf(session.Id) is not { } folder) return;
        // Nobody would see that a hidden recording listens or watches: it records neither sound nor a camera.
        options = options with { Sources = _windowHidden ? VideoSources.None : _policy.Allowed(options.Sources ?? VideoSources.None) };
        try
        {
            (_videoFolder, _videoPath, _videoPausedAt, _videoFailed) = (folder, Path.Combine(folder, TrackFiles.Screen), 0, false);
            _videoPauses.Clear();
            _stepsStartTimestamp = _clock.Timestamp - (long)(Math.Max(0, (_clock.Now - session.StartedAt).TotalSeconds) * _clock.Frequency);
            var hidden = (_settings.Current.Recording ?? RecordingOptions.Defaults).MaskedApps;
            video.HiddenPrograms = hidden;
            // A program that is to be black is not filmed on its own.
            var program = OneProgram() is { } one && !ProgramNames.Contains(hidden, one) ? one : null;
            // Capturing windows takes a moment to begin: away from the window's thread, which stays responsive.
            _videoProgram = program is not null && await Task.Run(() => video.TryStartProgram(_videoPath, program, options)) ? program : null;
            if (_videoProgram is null) video.Start(_videoPath, VideoArea(), options);
            // What happened between the start of the steps and that of the video is not in it.
            double before = SecondsSince(_stepsStartTimestamp) - video.Seconds;
            if (before > 0.05) _videoPauses.Add(new VideoPause(0, before));
            RaisePropertyChanged(nameof(IsRecordingVideo));   // ClickTrail's own window leaves the picture now
            if (_tracks is not null)
            {
                _tracksStartTimestamp = _clock.Timestamp;
                _tracks.Start(new TrackPlan(folder, options.Sources, options.Pointer == VideoPointer.Apart, video.AreaSize, video.PlaceOf, program), video.Seconds);
                KeepTrackJournal();
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (!video.IsRecording) _videoPath = null;
            _messages.ShowError((video.IsRecording ? T("The sound and the pointer could not be recorded; the screen and the steps are.") : T("The screen video could not be started; the steps are recorded as usual.")) + "\n\n" + ex.Message);
        }
        if (!video.IsRecording) return;
        ShowTrackLights();
        _lights = new Timer(_ => Post(ShowTrackLights), null, 100, 100);
    }

    /// <summary>What there is so far, for after a crash.</summary>
    private void KeepTrackJournal()
    {
        if (_tracks is not { IsRecording: true } || _videoFolder is null) return;
        // One at a time: the last one written is the one that knows most.
        lock (_tracks)
        {
            try { TrackFiles.Keep(_videoFolder, new TrackJournal(_tracks.Known(), _videoPauses.ToList())); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* only a crash would need it */ }
        }
    }

    private void PauseVideo()
    {
        if (!IsRecordingVideo || _videoPausedAt != 0) return;
        _screenVideo!.Pause();
        _tracks?.Pause();
        _videoPausedAt = _clock.Timestamp;
    }

    /// <summary>Stop was selected: what comes after it is not in the video, however long the last steps take to finish.</summary>
    private void HoldVideo()
    {
        if (!IsRecordingVideo || _videoPausedAt != 0) return;
        _screenVideo!.Pause();
        _tracks?.Pause();
    }

    /// <summary>Notes how long the pause was, which is not in the video.</summary>
    private void EndVideoPause()
    {
        if (_videoPausedAt == 0) return;
        _videoPauses.Add(new VideoPause((_videoPausedAt - _stepsStartTimestamp) / (double)_clock.Frequency, SecondsSince(_videoPausedAt)));
        _videoPausedAt = 0;
    }

    private void ResumeVideo()
    {
        if (!IsRecordingVideo || _videoPausedAt == 0) return;
        EndVideoPause();
        _screenVideo!.Resume();
        _tracks?.Resume(_screenVideo.Seconds);
        KeepTrackJournal();
    }

    private async Task StopScreenVideoAsync(RecordingSession? session)
    {
        if (_screenVideo is not { IsRecording: true } || _videoPath is null) return;
        EndVideoPause();
        double seconds = _screenVideo.Seconds;
        bool finished = false;
        try
        {
            _tracks?.Pause();
            seconds = await _screenVideo.StopAsync();
            finished = true;
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            _messages.ShowError(T("The screen video could not be finished.\n\n") + ex.Message);
        }
        IReadOnlyList<RecordedTrack> tracks = Array.Empty<RecordedTrack>();
        try { if (_tracks is not null) tracks = await _tracks.StopAsync(seconds); }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // The video is kept whatever happens to what was recorded beside it.
            _messages.ShowError(T("What was recorded beside the screen video could not be finished.\n\n") + ex.Message);
        }
        _lights?.Dispose();
        _lights = null;
        (TrackLights, VideoNote) = (Array.Empty<TrackLight>(), null);
        RaisePropertyChanged(nameof(TrackLights));
        RaisePropertyChanged(nameof(HasTrackLights));
        RaisePropertyChanged(nameof(IsRecordingVideo));
        double length = _screenVideo.EndsEarlyAt ?? seconds;
        if (finished && length < seconds && !_videoFailed)
            _messages.ShowError(length > 0 ? T("The end of the screen video is missing, as the video encoder did not answer any more. What was recorded until then is kept.")
                : T("The screen video could not be finished.\n\n") + T("The video encoder did not answer any more."));
        if (session is null) return;
        if (finished && length > 0 && File.Exists(_videoPath) && new FileInfo(_videoPath).Length > 0)
            (session.ScreenVideoFile, session.ScreenVideoSeconds, session.VideoPauses) = (Path.GetFileName(_videoPath), length, _videoPauses.ToList());
        session.Tracks = tracks.ToList();
        if (session.ScreenVideoFile is null && session.Tracks.Count == 0) return;
        try
        {
            _store.Save(session);
            if (_videoFolder is not null) TrackFiles.Forget(_videoFolder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        RaisePropertyChanged(nameof(HasScreenVideo));
        RaisePropertyChanged(nameof(HasRecordedTracks));
        RaisePropertyChanged(nameof(SaveTracksText));
    }

    /// <summary>What is recorded now, for the recording bar: about ten times a second.</summary>
    private void ShowTrackLights()
    {
        if (!IsRecordingVideo) return;
        var states = new List<TrackState>();
        if (!_videoFailed) states.Add(new(TrackKind.Screen, _videoProgram ?? ""));
        if (_tracks is not null) states.AddRange(_tracks.States());
        bool paused = _videoPausedAt != 0;
        if (TrackLights.Count == states.Count && TrackLights.Zip(states).All(p => p.First.Kind == p.Second.Kind))
            foreach (var (light, state) in TrackLights.Zip(states)) light.Take(state, paused);
        else
        {
            TrackLights = states.Select(s => new TrackLight(s, paused)).ToList();
            RaisePropertyChanged(nameof(TrackLights));
            RaisePropertyChanged(nameof(HasTrackLights));
        }
        TrackLightsText = string.Join(" ", TrackLights.Select(l => l.Words));
        VideoNote = _screenVideo?.Notice ?? (State == RecorderState.Recording ? TrackLights.FirstOrDefault(l => l.Kind == TrackKind.Microphone && l.IsWorrying)?.Words : null);
    }

    private Prism.Commands.DelegateCommand? _saveTracks;
    /// <summary>Copies the recorded sounds and the camera's video, each as a file of its own.</summary>
    public Prism.Commands.DelegateCommand SaveTracksCommand => _saveTracks ??= new(() => _ = SaveTracksAsync(), () => CanEdit && HasRecordedTracks);

    /// <summary>Copies the sounds and the camera's video beside a name that the user chooses.</summary>
    public async Task<bool> SaveTracksAsync()
    {
        if (_recording.Session is not { } session || _store.FolderOf(session.Id) is not { } folder) return false;
        var tracks = session.Tracks.Where(t => t.Kind != TrackKind.Pointer && t.File == Path.GetFileName(t.File) && File.Exists(Path.Combine(folder, t.File))).ToList();
        if (tracks.Count == 0) return false;
        if (tracks.Any(t => !_policy.AllowsFormat(Path.GetExtension(t.File).TrimStart('.'))))
        {
            _messages.ShowError(T("Your organisation does not allow saving recorded sounds or videos."));
            return false;
        }
        var target = _files.ShowSaveFileDialog(T($"Recorded sound and camera|*{Path.GetExtension(tracks[0].File)}"), ExportNaming.DefaultRecordingName(session.StartedAt) + " - " + Path.GetFileName(tracks[0].File));
        if (target is null) return false;
        try
        {
            SetBusy(true);
            // One name was chosen: the others lie beside it, with what they are in their names.
            var stem = Path.Combine(Path.GetDirectoryName(target)!, Path.GetFileNameWithoutExtension(target));
            var own = " - " + Path.GetFileNameWithoutExtension(tracks[0].File);
            if (stem.EndsWith(own, StringComparison.OrdinalIgnoreCase)) stem = stem[..^own.Length];
            await Task.Run(() =>
            {
                ResilientIO.CopyAtomic(Path.Combine(folder, tracks[0].File), target);
                foreach (var t in tracks.Skip(1)) ResilientIO.CopyAtomic(Path.Combine(folder, t.File), stem + " - " + t.File);
            });
            LastSavedPath = target;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _messages.ShowError(T("The files could not be saved.\n\n") + ex.Message);
            return false;
        }
        finally
        {
            SetBusy(false);
        }
    }

    /// <summary>After names were hidden in the steps: the pointer's track must not go on saying them.</summary>
    private void HideNamesInTracks(RecordingSession session)
    {
        if (_store.FolderOf(session.Id) is not { } folder) return;
        try { TrackFiles.KeepNamesOfSteps(folder, session); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            _messages.ShowError(T("The names of what was pressed could not be hidden in the recorded pointer.\n\n") + ex.Message);
        }
    }

    /// <summary>What was found beside the steps of a recording left behind by a crash belongs to it from now on.</summary>
    private void KeepRecovered(RecordingSession session)
    {
        if (session.Tracks.Count == 0 && session.ScreenVideoFile is null || _store.FolderOf(session.Id) is not { } folder) return;
        try
        {
            _store.Save(session);
            TrackFiles.Forget(folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* it is found again the next time */ }
    }

    /// <summary>What a recording left behind by a crash still has beside its steps, in words for the question about it.</summary>
    private static string RecoveredWords(RecordingSession session, bool lost)
    {
        var kept = session.Tracks.Where(t => t.Kind != TrackKind.Pointer).Select(t => TrackFiles.Words(t.Kind)).ToList();
        if (session.ScreenVideoFile is not null) kept.Insert(0, TrackFiles.Words(TrackKind.Screen));
        string words = lost ? T("The screen video was not finished and cannot be played. ") : "";
        if (kept.Count > 0) words += T($"What was recorded of {(kept.Count == 1 ? kept[0] : T($"{string.Join(", ", kept.SkipLast(1))} and {kept[^1]}"))} until then was kept. ");
        return words.Length == 0 ? "" : words.TrimEnd() + "\n\n";
    }
}
