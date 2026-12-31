using System.Globalization;
using System.Windows.Input;
using Prism.Commands;
using Prism.Mvvm;
using ClickTrail.Core.Storage;
using ClickTrail.Core.Studio;
using ClickTrail.Core.Video;

namespace ClickTrail.Presentation.Studio;

/// <summary>Somebody in a scene who can do what a face before the camera does.</summary>
/// <param name="Name">The character's name in the file; null for the presenter.</param>
/// <param name="Told">What it is called.</param>
/// <param name="Parts">What of it can follow a face: the eyes and brows of the author's own art cannot.</param>
/// <param name="Film">The film it follows already, if there is one: how much it follows stays as it is.</param>
public sealed record FaceFollower(string? Name, string Told, IReadOnlyList<string> Parts, FaceFilm? Film)
{
    public override string ToString() => Told;

    /// <summary>What follows the face, written as in the file.</summary>
    internal FaceFilm What(bool mouth)
    {
        var parts = Parts.Where(p => p == "mouth" ? mouth : Film?.Follows(p) ?? true).ToList();
        if (parts.Count == 0) parts = Parts.Where(p => p != "mouth").ToList();
        return new FaceFilm { Strength = Film?.Strength ?? 1, Only = parts.Count == Parts.Count ? null : parts };
    }
}

/// <summary>How far filming one's face is.</summary>
public enum FilmingState
{
    /// <summary>The camera is being opened.</summary>
    Opening,
    /// <summary>The camera could not be opened, or cannot go on.</summary>
    Failed,
    /// <summary>The camera is on, and the character does what the face does.</summary>
    Ready,
    /// <summary>Three, two, one: the film runs already.</summary>
    Counting,
    /// <summary>The scene plays, and the face is filmed to it.</summary>
    Filming,
    /// <summary>The film is being finished.</summary>
    Ending,
    /// <summary>There is a film, to be watched, made again, or put into the video.</summary>
    Filmed,
    /// <summary>The film is being put into the video.</summary>
    Saving,
}

/// <summary>
/// Filming one's face in the video editor. A drawn character of the scene, or the presenter, does at once what the face before the
/// camera does. Then the scene plays while the face is filmed, and the film goes into the video: there it is read as a whole, which
/// is more exact than following it could be. Nothing leaves the computer.
/// </summary>
public sealed class FilmingViewModel : BindableBase
{
    /// <summary>A film, and what is known of it.</summary>
    private sealed class Reel(string file)
    {
        public readonly string File = file;
        /// <summary>Its time runs from the first number that is counted.</summary>
        public readonly TrackClock Clock = new();
        /// <summary>What was seen while it was made, and once it is over all of that, in order.</summary>
        public readonly List<(double At, FaceMove Move)> Looks = new();
        public (double At, FaceMove Move)[] Seen = Array.Empty<(double, FaceMove)>();
        /// <summary>When the scene began, on the film's clock: as each of its pictures said it.</summary>
        public readonly List<double> Said = new();
        /// <summary>When the scene and the film began, on the film's clock.</summary>
        public double SceneAt, FilmAt;
        /// <summary>What was found when it was read as a whole; null until then.</summary>
        public volatile FilmedFace? Read;
        /// <summary>The part of it that was read, as long as the scene is, or the video for the presenter.</summary>
        public double Length;
        /// <summary>The face cannot be followed in it.</summary>
        public bool IsBad;
        /// <summary>It is in the video, and is not to be deleted.</summary>
        public bool IsKept;
    }

    /// <summary>In seconds: how long a face is looked for before it is said what helps.</summary>
    private const double Long = 5;
    /// <summary>In seconds: how much longer than the scene the film is, so that it ends softly, and the last pictures still come.</summary>
    private const double Tail = 0.3;
    /// <summary>In seconds: a shorter film is of no use.</summary>
    private const double Least = 0.5;

    private readonly StudioViewModel _editor;
    private readonly IFaceCamera _camera;
    private readonly TimeSpan _step;
    private readonly SynchronizationContext? _ui = SynchronizationContext.Current;
    private readonly Dictionary<string, DelegateCommand> _actions = new(StringComparer.Ordinal);
    private readonly CancellationTokenSource _over = new();
    private readonly int _scene;
    /// <summary>Counts how often a camera was opened, and how often the film was wanted in the video: an answer to an earlier time is of no interest.</summary>
    private int _opened, _wanted;
    private int _posted, _count;
    private Task _opening = Task.CompletedTask, _reading = Task.CompletedTask;
    private CancellationTokenSource? _reads;
    private volatile FaceSight? _sight;
    private volatile Reel? _reel;
    /// <summary>The film whose moves are shown; null while the character does what the face does now.</summary>
    private volatile Reel? _shown;
    private LiveFaceState _face;
    private double _since = double.NaN;
    private bool _known, _mouth, _closed;
    private string? _cameraName;
    private string _state = "", _trouble = "", _notice = "";
    private FaceFollower _follower;

    /// <param name="scene">The number of the scene in the file, from 1.</param>
    /// <param name="followers">Who can follow; the first one does.</param>
    /// <param name="cameraName">The camera to begin with; null for the first one.</param>
    /// <param name="mouth">Whether the mouth follows; null: as the film says that is there, or it does.</param>
    /// <param name="step">How long each number of the count stays.</param>
    internal FilmingViewModel(StudioViewModel editor, IFaceCamera camera, int scene, IReadOnlyList<FaceFollower> followers, string? cameraName, bool? mouth, TimeSpan step)
    {
        (_editor, _camera, _scene, Followers, _cameraName, _step) = (editor, camera, scene, followers, cameraName, step);
        _follower = followers[0];
        _mouth = mouth ?? _follower.Film?.Follows("mouth") ?? true;
        Do("film", FilmOrStop, () => State is FilmingState.Counting or FilmingState.Filming || CanFilm);
        Do("drop", Drop, () => IsFilming);
        Do("watch", Watch, () => State == FilmingState.Filmed);
        Do("done", () => _ = PutAsync(), () => State == FilmingState.Filmed && _reel is { IsBad: false });
        Do("cancel", Leave);
        Do("again", LearnAgain, () => State == FilmingState.Ready && _known);
        Do("retry", () => Open(_cameraName), () => IsFailed && CanChoose);
        editor.LaidOut += OnLaid;
        editor.Drawn += OnDrawn;
        editor.PropertyChanged += OnEditor;
        Move();
        Tell();
    }

    private void Do(string id, Action run, Func<bool>? can = null) => _actions[id] = new DelegateCommand(run, () => !_closed && (can is null || can()));

    /// <summary>What the buttons do: {Binding Actions[film]}.</summary>
    public IReadOnlyDictionary<string, DelegateCommand> Actions => _actions;

    /// <summary>The layer is to be left as it is.</summary>
    internal event EventHandler? Left;
    /// <summary>The newest look at the person before the camera.</summary>
    public event Action<FaceSight>? Pictured;
    /// <summary>A picture of the scene was drawn: its pixels (premultiplied, 4 bytes each), width and height.</summary>
    public event Action<byte[], int, int>? Drawn;

    // ------------------------------------------------------------------ what is shown

    /// <summary>Which scene it is. The presenter is filmed past its end: then it is the scene that plays.</summary>
    public string Where => _editor.SceneHeading;
    /// <summary>What is said in the scene, to act to it or to say it along.</summary>
    public string Words => VoiceMarks.Words(_editor.SceneWords);

    public FilmingState State { get; private set; } = FilmingState.Opening;
    /// <summary>How far it is, and what to do next.</summary>
    public string StateText { get => _state; private set => SetProperty(ref _state, value); }
    /// <summary>The camera cannot be used. What was filmed with it before is still there.</summary>
    public bool IsFailed => _trouble.Length > 0;
    /// <summary>The film runs.</summary>
    public bool IsFilming => State is FilmingState.Counting or FilmingState.Filming;
    /// <summary>The film that was made plays.</summary>
    public bool IsWatching => State == FilmingState.Filmed && _editor.IsPlaying;
    /// <summary>Who follows and the camera can be chosen: not while a film is made.</summary>
    public bool CanChoose => CanChooseVoice || State == FilmingState.Filmed;
    /// <summary>With the voice, and without it, a scene has other times: a film goes with those it was made to.</summary>
    public bool CanChooseVoice => State is FilmingState.Opening or FilmingState.Failed or FilmingState.Ready;
    /// <summary>The number that is counted; empty when none is.</summary>
    public string CountText => State == FilmingState.Counting ? _count.ToString(CultureInfo.CurrentCulture) : "";
    public string FilmText => IsFilming ? T("Stop") : State is FilmingState.Filmed or FilmingState.Saving ? T("Film again") : T("Film");
    public string WatchText => IsWatching ? T("Stop") : T("Watch it");
    /// <summary>Where the scene is, and how long it goes on ("0:03.2 / 0:08").</summary>
    public string TimeText => _editor.SpanOf(_scene) is { } s ? $"{StudioViewModel.Clock(Math.Max(0, _editor.Shuttle.At - s.Start), true)} / {StudioViewModel.Clock(End(s) - s.Start, false)}" : "";

    /// <summary>How much of the scene that is seen has played, from 0 to 1.</summary>
    internal double Played => _editor.SpanOf(_editor.Scene_) is { Length: > 0 } s ? Math.Clamp((_editor.Shuttle.At - s.Start) / s.Length, 0, 1) : 0;

    public IReadOnlyList<FaceFollower> Followers { get; }
    public bool HasSeveral => Followers.Count > 1;
    public bool IsPresenter => _follower.Name is null;
    public FaceFollower Follower
    {
        get => _follower;
        set
        {
            if (value is null || !CanChoose || !SetProperty(ref _follower, value)) return;
            Move();
            _editor.RestAt(_scene, _follower.Name);
            // Its time is another one: the video's for the presenter, the scene's for the others.
            if (_reel is { } reel && State == FilmingState.Filmed) Read(reel);
            RaisePropertyChanged(nameof(IsPresenter));
            Tell();
        }
    }

    /// <summary>The mouth follows the face; else it moves with the voice, as it does without a film.</summary>
    public bool Mouth { get => _mouth; set { if (SetProperty(ref _mouth, value)) Move(); } }

    /// <summary>The scene is heard while it plays.</summary>
    public bool WithVoice { get => _editor.Voice; set { if (CanChooseVoice) _editor.Voice = value; } }

    public IReadOnlyList<string> Cameras { get; private set; } = Array.Empty<string>();
    public string? Camera { get => _cameraName; set { if (value is not null && value != _cameraName && CanChoose) Open(value); } }

    /// <summary>The scene is laid out as it is written, its voice was read if it is wanted, and the face is known: it can be filmed.</summary>
    private bool CanFilm => State is FilmingState.Ready or FilmingState.Filmed && _known && _editor.IsSceneReady && _editor.SpanOf(_scene) is not null;

    /// <summary>The second of the video at which a film made now ends: with the scene; for the presenter, with the video.</summary>
    private double End((int Place, double Start, double Length, double Duration) span) => _follower.Name is null ? span.Duration : span.Start + span.Length;

    private void Set(FilmingState state)
    {
        State = state;
        Tell();
    }

    /// <summary>Says how far it is, and asks every button whether it can be pressed.</summary>
    private void Tell()
    {
        StateText = Told();
        foreach (var name in new[] { nameof(State), nameof(IsFailed), nameof(IsFilming), nameof(IsWatching), nameof(CanChoose), nameof(CanChooseVoice), nameof(CountText), nameof(FilmText), nameof(WatchText), nameof(TimeText) }) RaisePropertyChanged(name);
        foreach (var a in _actions.Values) a.RaiseCanExecuteChanged();
    }

    private string Told() => State switch
    {
        FilmingState.Opening => T("The camera is being opened..."),
        FilmingState.Failed => _trouble,
        FilmingState.Counting => T("Get ready..."),
        FilmingState.Filming => _follower.Name is null ? T("You are being filmed. The film ends with the video, or when you press R.") : T("You are being filmed. The film ends with the scene, or when you press R."),
        FilmingState.Ending => T("The film is being finished..."),
        FilmingState.Saving => T("The film is being read exactly, and is then put into the video..."),
        FilmingState.Filmed when IsFailed => _trouble + " " + T("What you filmed is still here."),
        FilmingState.Filmed when _reel is { IsBad: true } => T("Your face cannot be followed in this film. Film it again, nearer to the camera and with more light on your face."),
        FilmingState.Filmed when _reel is { Read: null } => T("You can watch it already. The film is still being read exactly, which takes a moment."),
        FilmingState.Filmed => T("This is how it will be in the video. Watch it, film it again, or put it into the video."),
        _ when _notice.Length > 0 => _notice,
        _ => _face switch
        {
            LiveFaceState.Looking when _sight is { } s && TrackClock.Seconds(s.Picture.At) - _since > Long => T("No face is found. Sit in front of the camera, with light on your face."),
            LiveFaceState.Looking => T("Looking for your face..."),
            LiveFaceState.Learning => T("Look into the camera for a moment, with your eyes open and your mouth closed."),
            LiveFaceState.Lost => T("Your face is not seen. Look into the camera."),
            _ when !_editor.IsSceneReady => T($"{_follower.Told} follows you. The scene is still being made ready..."),
            _ => T($"{_follower.Told} follows you. Press R to film."),
        },
    };

    // ------------------------------------------------------------------ the camera

    /// <summary>Opens a camera; one that is open is closed first.</summary>
    internal void Open(string? name) => _opening = OpenAsync(name, _opening);

    private async Task OpenAsync(string? name, Task before)
    {
        int turn = ++_opened;
        (_notice, _trouble, _sight, _known, _face, _since) = ("", "", null, false, LiveFaceState.Looking, double.NaN);
        // What was filmed stays until something else is filmed, with whatever camera.
        Set(State == FilmingState.Filmed ? State : FilmingState.Opening);
        try
        {
            await _camera.CloseAsync();
            await before;
            if (turn != _opened) return;
            await ReadCamerasAsync();
            if (turn != _opened) return;
            string given = await _camera.OpenAsync(name, Seen, ex => Post(() => { if (turn == _opened) Fail(ex.Message); }));
            if (turn != _opened) return;
            _cameraName = given;
            RaisePropertyChanged(nameof(Camera));
            Set(State == FilmingState.Opening ? FilmingState.Ready : State);
        }
        catch (Exception ex) when (StudioViewModel.Usual(ex)) { if (turn == _opened) Fail(ex.Message); }
    }

    /// <summary>Asks which cameras there are: one may have been plugged in.</summary>
    internal async Task ReadCamerasAsync()
    {
        var all = await _camera.CamerasAsync();
        if (all.SequenceEqual(Cameras)) return;
        Cameras = all;
        RaisePropertyChanged(nameof(Cameras));
        RaisePropertyChanged(nameof(Camera));
    }

    private void Fail(string why)
    {
        if (_closed) return;
        (_trouble, _known, _sight) = (why, false, null);
        if (State is FilmingState.Filmed or FilmingState.Saving) Tell();
        else
        {
            _editor.Halt();
            ThrowAway();
            Set(FilmingState.Failed);
        }
        _ = _camera.CloseAsync();
    }

    private void LearnAgain()
    {
        _notice = "";
        _camera.StartOver();
    }

    private void Post(Action run)
    {
        if (_ui is null) run(); else _ui.Post(_ => run(), null);
    }

    /// <summary>What the camera sees, on a thread of its own: the newest is shown when the window gets to it.</summary>
    private void Seen(FaceSight sight)
    {
        _sight = sight;
        if (_reel is { } reel && reel.Clock.During(sight.Picture.At) is { } at) lock (reel.Looks) reel.Looks.Add((at, sight.Move));
        if (Interlocked.Exchange(ref _posted, 1) == 0) Post(Follow);
    }

    private void Follow()
    {
        Volatile.Write(ref _posted, 0);
        if (_closed || _sight is not { } sight) return;
        double now = TrackClock.Seconds(sight.Picture.At);
        if (sight.State != _face || double.IsNaN(_since))
        {
            (_face, _since) = (sight.State, now);
            // One that is not seen for a moment is still known; one that is looked for anew is not.
            (_known, _notice) = (_face is LiveFaceState.Following or LiveFaceState.Lost, "");
            Tell();
        }
        else if (State == FilmingState.Ready && _face == LiveFaceState.Looking && now - _since > Long) StateText = Told();
        Pictured?.Invoke(sight);
        // The scene stands still, and its character does not.
        if (State is FilmingState.Ready or FilmingState.Counting) _editor.ShowNow();
    }

    // ------------------------------------------------------------------ the character

    /// <summary>Tells the editor's picture who follows what.</summary>
    private void Move()
    {
        if (_editor.SpanOf(_scene) is not { } span) { _editor.ShowLive(null); return; }
        // The presenter goes by the video's time, everybody else by the scene's.
        double begins = _follower.Name is null ? span.Start : 0;
        _editor.ShowLive(new LiveCharacter(_follower.Name is null ? null : span.Place, _follower.Name, _follower.What(_mouth), time => Now(time, begins)));
    }

    private static readonly Comparer<(double At, FaceMove Move)> InTime = Comparer<(double At, FaceMove Move)>.Create((a, b) => a.At.CompareTo(b.At));

    /// <summary>What the character does: what the face does now, or what it did at that moment of the film. Asked on the drawer's thread.</summary>
    /// <param name="begins">When the scene begins, on the clock of <paramref name="time"/>.</param>
    private FaceMove Now(double time, double begins)
    {
        if (_shown is not { } reel) return _sight?.Move ?? FaceMove.None;
        if (reel.Read is { } read) return read.At(time);
        double at = reel.SceneAt + time - begins;
        var looks = reel.Seen;
        int next = Array.BinarySearch(looks, (at, default), InTime);
        if (next < 0) next = ~next;
        if (next >= looks.Length || next == 0) return next < looks.Length && looks[0].At - at < 0.1 ? looks[0].Move : FaceMove.None;
        var (before, after) = (looks[next - 1], looks[next]);
        return FaceMove.Between(before.Move, after.Move, (at - before.At) / Math.Max(1e-6, after.At - before.At));
    }

    private void OnDrawn(byte[] pixels, int width, int height) => Drawn?.Invoke(pixels, width, height);

    private void OnLaid(object? sender, EventArgs e)
    {
        Move();
        if (State is not (FilmingState.Counting or FilmingState.Filming or FilmingState.Ending) && !_editor.IsPlaying) _editor.RestAt(_scene, _follower.Name);
        if (State == FilmingState.Filmed && _reel is { } reel && Math.Abs(reel.Length - Length) > 1e-3) Read(reel);
        Tell();
    }

    private void OnEditor(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(StudioViewModel.TimeText): RaisePropertyChanged(nameof(TimeText)); break;
            case nameof(StudioViewModel.IsPlaying): RaisePropertyChanged(nameof(IsWatching)); RaisePropertyChanged(nameof(WatchText)); break;
            case nameof(StudioViewModel.SceneHeading): RaisePropertyChanged(nameof(Where)); break;
            case nameof(StudioViewModel.SceneWords): RaisePropertyChanged(nameof(Words)); break;
            case nameof(StudioViewModel.Voice): RaisePropertyChanged(nameof(WithVoice)); Tell(); break;
            case nameof(StudioViewModel.IsMaking): Tell(); break;
        }
    }

    // ------------------------------------------------------------------ the film

    private void FilmOrStop()
    {
        if (State == FilmingState.Counting) Drop();
        else if (State == FilmingState.Filming) _ = EndAsync();
        else _ = FilmAsync();
    }

    private async Task FilmAsync()
    {
        _editor.Halt();
        ThrowAway();
        _notice = "";
        var reel = new Reel(FaceFiles.New());
        try { _camera.Film(reel.File, reel.Clock); }
        catch (Exception ex) when (StudioViewModel.Usual(ex)) { ResilientIO.TryDelete(reel.File); Fail(ex.Message); return; }
        reel.Clock.Go(TrackClock.Now, 0);
        _reel = reel;
        // Time to sit down again after the key was pressed; the film has begun, so nothing of the scene is missed. Until it begins, one still sees oneself in it.
        _editor.RestAt(_scene, _follower.Name);
        for (_count = 3; _count > 0; _count--)
        {
            Set(FilmingState.Counting);
            await Task.Delay(_step);
            if (_reel != reel) return;
        }
        Set(FilmingState.Filming);
        _editor.PlayScene(_scene);
    }

    /// <summary>The scene plays and is at this second of the video. Returns where it has to stop, when it is over.</summary>
    internal double? Ends(double at, bool plays)
    {
        if (_editor.SpanOf(_scene) is not { } span) return at;
        if (State == FilmingState.Filming && plays && _reel is { } reel) reel.Said.Add(reel.Clock.At(TrackClock.Now) - (at - span.Start));
        return plays && at < End(span) - 1e-6 ? null : End(span);
    }

    /// <summary>The scene was played to its end, and stands still there.</summary>
    internal void Over()
    {
        if (State == FilmingState.Filming) _ = EndAsync(); else Tell();
    }

    private async Task EndAsync()
    {
        if (_reel is not { } reel) return;
        Set(FilmingState.Ending);
        _editor.Halt();
        (double Start, double Seconds)? film = null;
        string? wrong = null;
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(Tail));
            long end = TrackClock.Now;
            film = await _camera.CutAsync(reel.Clock.At(end));
            reel.Clock.Hold(end);
        }
        catch (Exception ex) when (StudioViewModel.Usual(ex)) { wrong = ex.Message; }
        if (_reel != reel) { ResilientIO.TryDelete(reel.File); return; }
        double sceneAt = reel.Said.Count > 0 ? Middle(reel.Said) : double.PositiveInfinity;
        if (film is not { } made || made.Start + made.Seconds - sceneAt < Least)
        {
            _notice = wrong ?? (film is null ? T("No picture came from the camera, so nothing was filmed.") : T("That was too short. Press R to film again."));
            ThrowAway();
            _editor.RestAt(_scene, _follower.Name);
            Set(FilmingState.Ready);
            return;
        }
        lock (reel.Looks) reel.Seen = reel.Looks.OrderBy(l => l.At).ToArray();
        (reel.SceneAt, reel.FilmAt) = (sceneAt, made.Start);
        _shown = reel;
        Read(reel);
        _editor.RestAt(_scene, _follower.Name);
        Set(FilmingState.Filmed);
    }

    private static double Middle(List<double> values) => values.Order().ElementAt(values.Count / 2);

    /// <summary>The film as it is written into the video: which part of it goes with the scene.</summary>
    private FaceFilm FilmOf(Reel reel)
    {
        double start = _follower.Name is null && _editor.SpanOf(_scene) is { } span ? span.Start : 0, from = reel.SceneAt - reel.FilmAt;
        // The camera was slower than the scene: the character follows from the first picture on.
        if (from < 0) (start, from) = (start - from, 0);
        var film = _follower.What(_mouth);
        (film.Clip, film.Start, film.From) = (reel.File, StudioEdits.Round(start, 3), StudioEdits.Round(from, 3));
        return film;
    }

    /// <summary>In seconds: how long the one who follows goes on doing so, on the clock it goes by.</summary>
    private double Length => _editor.SpanOf(_scene) is not { } span ? 0 : _follower.Name is null ? span.Duration : span.Length;

    /// <summary>Reads the film as a whole, beside everything else: then the scene shows exactly what the video will.</summary>
    private void Read(Reel reel)
    {
        _reads?.Cancel();
        _reads = CancellationTokenSource.CreateLinkedTokenSource(_over.Token);
        (reel.Read, reel.IsBad, reel.Length) = (null, false, Length);
        _reading = ReadAsync(reel, FilmOf(reel), reel.Length, _reads.Token);
    }

    private async Task ReadAsync(Reel reel, FaceFilm film, double length, CancellationToken ct)
    {
        try
        {
            var read = await _camera.ReadAsync(film, length, ct);
            if (ct.IsCancellationRequested) return;
            (reel.Read, reel.IsBad) = (read, read.Trouble is not null);
        }
        catch (OperationCanceledException) { return; }
        catch (Exception ex) when (StudioViewModel.Usual(ex)) { if (ct.IsCancellationRequested) return; reel.IsBad = true; }
        if (_closed || _reel != reel) return;
        Tell();
        if (!_editor.IsPlaying) _editor.ShowNow();
    }

    /// <summary>Plays the scene with the film that was made, or stops it.</summary>
    private void Watch()
    {
        if (_editor.IsPlaying) _editor.Halt(); else _editor.PlayScene(_scene);
    }

    /// <summary>Ends the film that is being made, and keeps nothing of it.</summary>
    private void Drop()
    {
        _editor.Halt();
        ThrowAway();
        _notice = "";
        _editor.RestAt(_scene, _follower.Name);
        Set(FilmingState.Ready);
    }

    /// <summary>Lets go of the film there is, if there is one: the character does again what the face does now.</summary>
    private void ThrowAway()
    {
        _reads?.Cancel();
        var reel = _reel;
        (_reel, _shown) = (null, null);
        if (reel is null || reel.IsKept) return;
        _ = DeleteAsync(reel, State is FilmingState.Counting or FilmingState.Filming, _reading);
    }

    /// <param name="runs">It is still being made; one that is being finished is deleted there.</param>
    private async Task DeleteAsync(Reel reel, bool runs, Task reading)
    {
        try { if (runs) await _camera.CutAsync(0).ConfigureAwait(false); }
        catch (Exception ex) when (StudioViewModel.Usual(ex)) { }
        await reading.ConfigureAwait(false);
        ResilientIO.TryDelete(reel.File);
    }

    // ------------------------------------------------------------------ into the video, or out of here

    private async Task PutAsync()
    {
        if (_reel is not { } reel) return;
        int wanted = ++_wanted;
        _editor.Halt();
        Set(FilmingState.Saving);
        await _reading;
        if (_closed || wanted != _wanted || _reel != reel) return;
        if (!reel.IsBad)
        {
            // From here on it belongs to the video, unless that does not work.
            reel.IsKept = true;
            if (await _editor.PutFilmAsync(_scene, _follower, FilmOf(reel))) return;
            reel.IsKept = false;
        }
        Set(FilmingState.Filmed);
    }

    private void Leave()
    {
        // While it is still waited for, only the waiting ends.
        if (State == FilmingState.Saving) { _wanted++; Set(FilmingState.Filmed); return; }
        if (IsFilming) { Drop(); return; }
        Left?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The film was read as a whole, so the character does what it will do in the video.</summary>
    internal bool IsRead => State == FilmingState.Filmed && _reel is { Read: not null, IsBad: false };

    /// <summary>There is a film that is not in the video.</summary>
    internal bool HasFilm => _reel is { IsKept: false, IsBad: false } && State is FilmingState.Ending or FilmingState.Filmed or FilmingState.Saving;

    /// <summary>Finished when the camera is off and nothing is left behind.</summary>
    internal Task Closed { get; private set; } = Task.CompletedTask;

    /// <summary>Turns the camera off, and lets go of a film that is not in the video.</summary>
    internal void Close()
    {
        if (_closed) return;
        (_closed, _opened) = (true, _opened + 1);
        _editor.LaidOut -= OnLaid;
        _editor.Drawn -= OnDrawn;
        _editor.PropertyChanged -= OnEditor;
        _over.Cancel();
        var reel = _reel;
        (_reel, _shown) = (null, null);
        Closed = CloseAsync(reel is { IsKept: false } ? reel : null, _opening, _reading);
    }

    private async Task CloseAsync(Reel? reel, Task opening, Task reading)
    {
        try { await _camera.CloseAsync().ConfigureAwait(false); }
        catch (Exception ex) when (StudioViewModel.Usual(ex)) { /* it is closed as far as it can be */ }
        await Task.WhenAll(opening, reading).ConfigureAwait(false);
        _camera.Dispose();
        if (reel is not null) ResilientIO.TryDelete(reel.File);
        _over.Dispose();
    }

    // ------------------------------------------------------------------ keys

    /// <summary>The key of each command, as the tips say it.</summary>
    public static string KeysOf(string id) => Keys.TryGetValue(id, out var keys) ? keys : "";
    private static readonly Dictionary<string, string> Keys = new(StringComparer.Ordinal)
        { ["film"] = "R", ["watch"] = "Space", ["again"] = "L", ["done"] = "Ctrl+Enter", ["cancel"] = "Esc", ["drop"] = "Esc" };

    /// <summary>Does what a key means here. False when it means nothing.</summary>
    public bool Press(Key key, ModifierKeys held)
    {
        string? id = (held, key) switch
        {
            (ModifierKeys.None, Key.Escape) => IsFilming ? "drop" : State == FilmingState.Filmed && _editor.IsPlaying ? "watch" : "cancel",
            (ModifierKeys.Control, Key.Enter) => "done",
            (ModifierKeys.None, Key.R) => "film",
            (ModifierKeys.None, Key.Space) => "watch",
            (ModifierKeys.None, Key.L) => "again",
            _ => null,
        };
        if (id is null) return false;
        if (_actions[id].CanExecute()) _actions[id].Execute();
        return true;
    }
}
