using System.Text.Json.Nodes;
using Prism.Mvvm;
using ClickTrail.Core.Studio;
using ClickTrail.Core.Video;

namespace ClickTrail.Presentation.Studio;

/// <summary>One take of a scene's words.</summary>
public sealed record TakeRow(string File, string Name, string About, bool IsUsed);

/// <summary>One line of the movement view.</summary>
public sealed record MovementRow(KeyRow Row, IReadOnlyList<MotionValue> Changing)
{
    public string Name => Row.Name;
    /// <summary>What a screen reader says.</summary>
    public string Told => $"{Row.Name}: {(Row.Keys.Count == 0 ? T("no moves") : string.Join("; ", Row.Keys.Select(k => T($"at {k.Start:0.0} s {k.Values}"))))}";
}

public sealed partial class StudioViewModel
{
    // ------------------------------------------------------------------ recording the scene's words

    private TakeRecorder? _recorder;
    private int _recordedScene;
    private string? _microphone;

    /// <summary>What stands in the list for the microphone that the computer uses by itself.</summary>
    public static string UsualMicrophone => T("The computer's microphone");
    public IReadOnlyList<string> Microphones { get; private set; } = new[] { UsualMicrophone };
    public string Microphone { get => _microphone ?? UsualMicrophone; set { if (value is not null) SetProperty(ref _microphone, value == UsualMicrophone ? null : value); } }

    public bool IsRecordingTake => _recorder is { IsRecording: true };
    /// <summary>The words to read aloud, without the marks.</summary>
    public string WordsToRead { get; private set; } = "";
    public double TakeLevel => _recorder?.Level ?? 0;
    public string TakeTime => _recorder is null ? "" : Clock(_recorder.Seconds, true);
    public bool TakeTooLoud => _recorder?.TooLoud == true;
    public IReadOnlyList<TakeRow> Takes { get; private set; } = Array.Empty<TakeRow>();
    public bool HasTakes => Takes.Count > 0;

    /// <summary>The folder of the video's own recordings, or null before the video is saved.</summary>
    private string? TakesFolder => _doc is { Path: { } path, Composition: { } c } ? TakeFiles.FolderOf(c, path) : null;

    /// <summary>The number in the names of a scene's recordings.</summary>
    private int TakeNumber(int scene) => _doc?.Composition is { } c && c.SceneInFile(scene) is >= 0 and var i ? c.Scenes[i].RecordedAs ?? i + 1 : scene;

    private void ReadTakes()
    {
        Takes = Array.Empty<TakeRow>();
        if (TakesFolder is { } folder && _doc?.Composition?.Voice.Recordings is not null)
            try
            {
                var all = TakeFiles.All(folder, TakeNumber(_scene));
                Takes = all.Select(t => new TakeRow(t.Take.Path, t.Sentence > 0 ? T($"Sentence {t.Sentence}, take {t.Take.Number}") : T($"Take {t.Take.Number}"),
                    File.GetLastWriteTime(t.Take.Path).ToString("g", System.Globalization.CultureInfo.CurrentCulture), t.Take.Best || all.Count(o => o.Sentence == t.Sentence) == 1)).ToList();
            }
            catch (Exception ex) when (Usual(ex)) { }
        RaisePropertyChanged(nameof(Takes));
        RaisePropertyChanged(nameof(HasTakes));
        _actions["nextTake"].RaiseCanExecuteChanged();
    }

    /// <summary>R: starts reading the scene's words aloud, or ends the take and keeps it.</summary>
    private void RecordOrStop()
    {
        if (IsRecordingTake) { StopTake(true); return; }
        if (_doc is null || SceneWords.Trim().Length == 0) return;
        // Takes are kept beside the video, so it needs a place first.
        if (_doc.Path is null && !SaveAs()) return;
        _shuttle.Stop();
        Sound();
        AfterMove();
        var recorder = new TakeRecorder(_s.Microphone);
        try { recorder.Start(_microphone); }
        catch (Exception ex) when (Usual(ex)) { Say(ex.Message, true); _s.Messages.ShowError(ex.Message); return; }
        (_recorder, _recordedScene) = (recorder, _scene);
        WordsToRead = VoiceMarks.Words(SceneWords);
        RaiseTake();
        Say(T("Read the words aloud. R ends the take, Esc throws it away."));
    }

    public void ReadMicrophones()
    {
        IReadOnlyList<string> found;
        try { found = _s.Microphone.Microphones; }
        catch (Exception ex) when (Usual(ex)) { found = Array.Empty<string>(); }
        if (_microphone is not null && !found.Contains(_microphone)) _microphone = null;      // it was unplugged
        Microphones = new[] { UsualMicrophone }.Concat(found.Distinct()).ToList();
        RaisePropertyChanged(nameof(Microphones));
        RaisePropertyChanged(nameof(Microphone));
    }

    /// <summary>Ends the take; with <paramref name="keep"/> it is saved and becomes the scene's voice.</summary>
    internal void StopTake(bool keep)
    {
        if (_recorder is not { } recorder) return;
        PcmAudio? take = null;
        try { take = recorder.Stop(); }
        catch (Exception ex) when (Usual(ex)) { Say(ex.Message, true); }
        bool loud = recorder.TooLoud;
        _recorder = null;
        RaiseTake();
        if (!keep) { if (!_over && _doc is not null) Say(T("The take was not kept.")); return; }
        if (take is null) { Say(T("Nothing was heard, so nothing was kept. Is the right microphone chosen?"), true); return; }
        if (TakesFolder is not { } folder || _doc?.Path is not { } path) return;
        try
        {
            TakeFiles.Save(folder, TakeNumber(_recordedScene), take);
            if (_doc.Composition!.Voice.Recordings is null)
            {
                // The video is told where its recordings are, from its own folder so both can be moved.
                string own = Path.GetRelativePath(Path.GetDirectoryName(path)!, folder).Replace('\\', '/');
                Edit(T("Use your own voice"), c => { if (c["voice"] is not JsonObject voice) c["voice"] = voice = new JsonObject(); voice["recordings"] = own; });
            }
            ReadTakes();
            Heard();
            Say(T($"Take {Takes.Count} of scene {_recordedScene}: {Clock(take.Seconds, true)}.") + (loud ? T(" Part of it is too loud and may crackle: a little further from the microphone is better.") : ""), loud);
        }
        catch (Exception ex) when (Usual(ex)) { Say(ex.Message, true); _s.Messages.ShowError(T("The take could not be saved.\n\n") + ex.Message); }
    }

    /// <summary>The files of the voice changed, though the video's text did not: the preview is made again.</summary>
    private void Heard() { (_spokenText, _laidText) = (null, null); Remake(); }

    private void RaiseTake()
    {
        foreach (var name in new[] { nameof(IsRecordingTake), nameof(IsCovered), nameof(WordsToRead), nameof(TakeLevel), nameof(TakeTime), nameof(TakeTooLoud) }) RaisePropertyChanged(name);
        Refresh();
    }

    private void ShowLevel() { foreach (var name in new[] { nameof(TakeLevel), nameof(TakeTime), nameof(TakeTooLoud) }) RaisePropertyChanged(name); }

    /// <summary>Uses a take instead of the one that is used now.</summary>
    public void UseTake(TakeRow take)
    {
        if (take.IsUsed || TakesFolder is not { } folder) return;
        try { TakeFiles.Use(folder, TakeNumber(_scene), take.File); ReadTakes(); Heard(); Say(T($"{take.Name} is used.")); }
        catch (Exception ex) when (Usual(ex)) { Say(ex.Message, true); }
    }

    private void NextTake()
    {
        int now = Takes.ToList().FindIndex(t => t.IsUsed);
        UseTake(Takes[(now + 1) % Takes.Count]);
    }

    // ------------------------------------------------------------------ movement

    public IReadOnlyList<MovementRow> KeyRows { get; private set; } = Array.Empty<MovementRow>();
    public bool HasKeyRows => KeyRows.Count > 0;
    private MovementRow? _keyRow;
    private MotionValue? _graphed;

    /// <summary>The line whose values are drawn as a graph, and that is dragged in the picture.</summary>
    public MovementRow? KeyRow { get => _keyRow; set { if (SetProperty(ref _keyRow, value)) { _graphed = null; ReadGraph(); if (value is not null && Tracks?.Items.FirstOrDefault(x => x.Path == value.Row.Path && x.Track is StudioTrack.Elements or StudioTrack.Overlays) is { } item) Select(item); } } }
    /// <summary>The values of the chosen line that change.</summary>
    public IReadOnlyList<MotionValue> Changing => _keyRow?.Changing ?? Array.Empty<MotionValue>();
    public MotionValue? Graphed { get => _graphed ?? (Changing.Count > 0 ? Changing[0] : null); set { if (value is not null && value != _graphed) { _graphed = value; ReadGraph(); } } }
    public ValueGraph? Graph { get; private set; }
    /// <summary>The place and length of the scene that the movement view shows (seconds of the scene's action).</summary>
    public double SceneAction { get; private set; }

    /// <summary>The scene's place in the laid-out video; −1 when it is not there.</summary>
    internal int ScenePlace => Laid is { } t ? Enumerable.Range(0, t.Composition.Scenes.Count).FirstOrDefault(i => t.NumberOf(i) == _scene, -1) : -1;

    private void ReadMovement()
    {
        int place = ScenePlace;
        var rows = place < 0 || Laid is not { } t ? new List<MovementRow>() : MoveKeys.Of(t, place).Select(r => new MovementRow(r, MoveKeys.Changing(r))).ToList();
        SceneAction = place < 0 ? 0 : Laid!.ActionTime(place, Laid.Lengths[place]);
        KeyRows = rows;
        _keyRow = rows.FirstOrDefault(r => r.Row.Path == _keyRow?.Row.Path) ?? rows.FirstOrDefault();
        foreach (var name in new[] { nameof(KeyRows), nameof(HasKeyRows), nameof(KeyRow), nameof(SceneAction) }) RaisePropertyChanged(name);
        ReadGraph();
    }

    private void ReadGraph()
    {
        Graph = _keyRow is { } row && Graphed is { } value ? MoveKeys.Graph(row.Row.Motion, value, 0, Math.Max(0.1, SceneAction)) : null;
        foreach (var name in new[] { nameof(Changing), nameof(Graphed), nameof(Graph) }) RaisePropertyChanged(name);
    }

    /// <summary>The playhead in seconds of the scene's action, for the movement view.</summary>
    public double ActionAt => Laid is { } t && ScenePlace is >= 0 and var place ? t.ActionTime(place, Math.Clamp(_shuttle.At - t.Starts[place], 0, t.Lengths[place])) : 0;

    /// <summary>Goes to a moment of the scene's action.</summary>
    public void JumpToAction(double action)
    {
        if (Laid is { } t && ScenePlace is >= 0 and var place) JumpInScene(place, t.SeenTime(place, Math.Max(0, action)));
    }

    /// <summary>The times that a key can jump to: other keys, markers and the playhead (seconds of the scene's action).</summary>
    public IReadOnlyList<double> KeySnaps(MoveKey but)
    {
        if (Laid is not { } t || ScenePlace is not (>= 0 and var place)) return Array.Empty<double>();
        var keys = KeyRows.SelectMany(r => r.Row.Keys).Where(k => k.Path != but.Path).SelectMany(k => new[] { k.Start, k.End });
        var markers = Tracks!.Items.Where(x => x.Track == StudioTrack.Markers && x.Place == place).Select(x => t.ActionTime(place, x.Start - t.Starts[place]));
        return keys.Concat(markers).Append(ActionAt).Distinct().OrderBy(x => x).ToList();
    }

    public bool MoveKey(MoveKey key, double start) => IsLaid && Laid is { } t && ScenePlace is >= 0 and var place && Edit(T("Move a key"), c => MoveKeys.Shift(c, key, start, t.Heard(place)), "key:" + key.Path);
    public bool StretchKey(MoveKey key, double seconds) => IsLaid && Edit(T("Length of a move"), c => MoveKeys.Stretch(c, key, seconds), "keyend:" + key.Path);
    public bool RemoveKey(MoveKey key) => IsLaid && Edit(T("Delete a move"), c =>
    {
        if (StudioEdits.Find(c, key.Path) is not { Parent: JsonArray moves } move) throw new ArgumentException(T("This move is not in the file any more."));
        moves.Remove(move);
        if (moves.Count == 0 && moves.Parent is JsonObject owner) owner.Remove("moves");
    });

    /// <summary>
    /// Puts a thing of the picture somewhere else (shares of the frame): where it starts from when it has not moved yet,
    /// else as a key at the playhead.
    /// </summary>
    public bool DragTo(MovementRow row, double x, double y)
    {
        if (!IsLaid || row.Row.Path.EndsWith(".camera", StringComparison.Ordinal)) return false;
        double at = ActionAt;
        return Edit(T($"Move \"{row.Name}\""), c =>
        {
            if (StudioEdits.Find(c, row.Row.Path) is not JsonObject o) throw new ArgumentException(T("This is not in the file any more."));
            if (row.Row.Keys.Count == 0 || at <= row.Row.Keys[0].Start + 0.01) { o["x"] = StudioEdits.Round(x, 4); o["y"] = StudioEdits.Round(y, 4); }
            else MoveKeys.Set(c, row.Row, at, new Dictionary<MotionValue, double> { [MotionValue.X] = x, [MotionValue.Y] = y });
        }, $"drag:{row.Row.Path}:{at:0.00}");
    }

    /// <summary>Where the things of the scene are in the picture now (shares of the frame), for the rings to take hold of.</summary>
    public IReadOnlyList<(MovementRow Row, double X, double Y)> Handles()
    {
        if (Laid is null || _shuttle.Playing && !IsRecordingMove) return Array.Empty<(MovementRow, double, double)>();
        double at = ActionAt;
        return KeyRows.Where(r => !r.Row.Path.EndsWith(".camera", StringComparison.Ordinal) && at >= r.Row.From - 0.01 && at <= r.Row.To + 0.01)
            .Select(r => { var m = r.Row.Motion.At(at); return (r, m[MotionValue.X], m[MotionValue.Y]); }).ToList();
    }

    // ------------------------------------------------------------------ a movement recorded by hand

    private List<(double At, double X, double Y)>? _hand;
    private double _handStart;
    /// <summary>The way of the hand is being recorded: the picture waits for a drag, then plays while it goes on.</summary>
    public bool IsRecordingMove => _hand is not null;

    private void RecordMove()
    {
        if (IsRecordingMove) { EndMove(); return; }
        if (KeyRow is null) return;
        ShowMovement = true;
        _shuttle.Stop();
        Sound();
        _hand = new();
        RaisePropertyChanged(nameof(IsRecordingMove));
        AfterMove();
        Say(T($"Drag \"{KeyRow.Name}\" in the picture: the video plays, and it follows your hand until you let go."));
    }

    /// <summary>The hand is here (shares of the frame). The first time, the video starts to play.</summary>
    public void Hand(double x, double y)
    {
        if (_hand is null) return;
        if (_hand.Count == 0) { _handStart = ActionAt; if (!_shuttle.Playing) _shuttle.Toggle(); Sound(); AfterMove(); }
        _hand.Add((ActionAt, Math.Clamp(x, -0.5, 1.5), Math.Clamp(y, -0.5, 1.5)));
    }

    /// <summary>The hand let go, or the scene is over: its way becomes the element's movement.</summary>
    public void EndMove()
    {
        if (_hand is not { } hand) return;
        _hand = null;
        _shuttle.Stop();
        Sound();
        RaisePropertyChanged(nameof(IsRecordingMove));
        if (KeyRow is not { } row || hand.Count < 3) { Say(T("Nothing was recorded.")); AfterMove(); return; }
        double from = _handStart, to = hand[^1].At;
        var made = MoveKeys.Recorded(hand);
        Edit(T($"Record the way of \"{row.Name}\""), c =>
        {
            if (StudioEdits.Find(c, row.Row.Path) is not JsonObject o) throw new ArgumentException(T("This is not in the file any more."));
            if (o["moves"] is not JsonArray moves) o["moves"] = moves = new JsonArray();
            // What moved it from place to place in that time is replaced by the hand's way.
            foreach (var key in row.Row.Keys.Where(k => k.Start < to && k.End > from).OrderByDescending(k => k.Move))
                if (key.Move < moves.Count && moves[key.Move] is JsonObject old && (old["x"] ?? old["y"] ?? old["path"]) is not null) moves.RemoveAt(key.Move);
            if (row.Row.Keys.All(k => k.Start >= from)) { o["x"] = StudioEdits.Round(hand[0].X, 4); o["y"] = StudioEdits.Round(hand[0].Y, 4); }
            int place = row.Row.Keys.Count(k => k.Start < from);
            foreach (var move in made.ToList()) { made.Remove(move); moves.Insert(Math.Min(place++, moves.Count), move); }
        });
        AfterMove();
    }
}
