using System.Globalization;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClickTrail.Core.Studio;
using ClickTrail.Core.Video;
using ClickTrail.Export.Ai;

namespace ClickTrail.Presentation.Studio;

public sealed partial class StudioViewModel
{
    private readonly Shuttle _shuttle = new();
    private IVideoPreview? _preview;
    private string? _laidText, _spokenText;
    private bool _making, _again, _voice = true, _drawing, _snaps = true, _loop;
    private double? _wanted;
    private int _quality;
    private Task _remaking = Task.CompletedTask;
    private readonly CancellationTokenSource _closing = new();

    /// <summary>The video on its tracks, as last laid out; null before it is.</summary>
    public StudioTimeline? Tracks { get; private set; }
    /// <summary>When everything happens.</summary>
    public CompositionTimeline? Laid => _preview?.Timeline;
    /// <summary>Each scene's voice, by its place, for the sound wave.</summary>
    public IReadOnlyDictionary<int, PcmAudio> Voices => _preview?.Voices ?? new Dictionary<int, PcmAudio>();
    public Shuttle Shuttle => _shuttle;

    /// <summary>A new layout is there: the timeline and the lists are drawn again.</summary>
    public event EventHandler? LaidOut;
    /// <summary>A picture was drawn: its pixels (premultiplied, 4 bytes each), width and height.</summary>
    public event Action<byte[], int, int>? Drawn;
    /// <summary>The playhead moved.</summary>
    public event EventHandler? Moved;
    /// <summary>A small picture of a scene is there.</summary>
    public event EventHandler? Pictured;

    /// <summary>How sharp the preview is: the quicker, the smoother it plays.</summary>
    public IReadOnlyList<string> Qualities { get; } = new[] { T("Quick"), T("Sharp"), T("As the video") };
    private static readonly int[] Lines = { 360, 720, 4320 };
    public int Quality { get => _quality; set { if (value >= 0 && SetProperty(ref _quality, value)) Remake(); } }

    /// <summary>With the voice, times are exact and the sound is heard; without, the preview is there sooner.</summary>
    public bool Voice { get => _voice; set { if (SetProperty(ref _voice, value)) { _spokenText = null; Remake(); } } }

    /// <summary>The preview is being made.</summary>
    public bool IsMaking { get; private set; }

    /// <summary>What there is to know about the preview: why it could not be made, or notes about files.</summary>
    public string? PreviewNote { get; private set; }

    /// <summary>Finished when the preview is made of all that was changed so far.</summary>
    internal Task Settled => _remaking;

    private void DropPreview()
    {
        _sound.Load(null);
        var old = _preview;
        (_preview, _laidText, _spokenText, Tracks) = (null, null, null, null);
        old?.Dispose();
        ShowLaid();
    }

    /// <summary>Makes the preview again once nothing changes for a moment: at first without the voice, then with it.</summary>
    private void Remake()
    {
        _again = true;
        if (!_making && !_over) _remaking = RemakeAsync();
    }

    private async Task RemakeAsync()
    {
        _making = true;
        try
        {
            while (_again && !_over)
            {
                _again = false;
                await Task.Delay(_s.Rest);
                if (_again || _doc is null) continue;
                var (text, composition) = (_doc.Text, _doc.Composition);
                if (composition is null || Problem is not null) { Note(null); continue; }
                Busy(true);
                try
                {
                    if (await LayAsync(composition, text, false) is false) continue;
                    if (!_voice || _spokenText == text && _preview?.Spoken == true) continue;
                    await Task.Delay(_s.VoiceRest);
                    if (_again || _doc?.Text != text) continue;
                    await LayAsync(composition, text, true);
                }
                catch (OperationCanceledException) { }
                catch (Exception ex) when (Usual(ex)) { Note(ex.Message); }
            }
        }
        finally { _making = false; Busy(false); }
    }

    private async Task<bool> LayAsync(VideoComposition composition, string text, bool speak)
    {
        // Read with the voice already: only the sharpness changed.
        speak |= _spokenText == text && _voice;
        var made = await _previewer.MakeAsync(composition, Lines[_quality], speak, _closing.Token);
        if (_over || _doc is null || _doc.Text != text && _again) { made.Dispose(); return false; }
        var old = _preview;
        _preview = made;
        made.Live = Live;
        (_laidText, _spokenText) = (text, made.Spoken ? text : _spokenText);
        Tracks = new StudioTimeline(text, made.Timeline);
        bool playing = _shuttle.Playing;
        (_shuttle.Fps, _shuttle.Duration) = (made.Timeline.Composition.Canvas.Fps, made.Timeline.Duration);
        old?.Dispose();
        if (made.Spoken) { var sound = await Task.Run(made.Sound); if (_preview == made && !_over) _sound.Load(sound); else sound.Dispose(); }
        else if (!playing) _sound.Load(null);
        if (_preview != made) return true;
        Note(made.Notes.Count > 0 ? string.Join("  ", made.Notes) : null);
        ShowLaid();
        Show();
        if (playing) Sound();
        return true;
    }

    private void Busy(bool busy) { IsMaking = busy; RaisePropertyChanged(nameof(IsMaking)); }
    private void Note(string? text) { PreviewNote = text; RaisePropertyChanged(nameof(PreviewNote)); }

    /// <summary>The layout is the one of the text there is now, so places in the file can be trusted.</summary>
    private bool IsLaid => _doc is not null && _laidText == _doc.Text && Tracks is not null;

    private void ShowLaid()
    {
        if (_selected is not null) _selected = Tracks?.Items.FirstOrDefault(x => x.Track == _selected.Track && x.Path == _selected.Path && x.Word == _selected.Word && x.Path is not null);
        ReadCards();
        ReadTranscript();
        ReadMovement();
        foreach (var name in new[] { nameof(Tracks), nameof(Laid), nameof(Selected), nameof(SelectedText), nameof(HasSelected), nameof(TimeText) }) RaisePropertyChanged(name);
        Refresh();
        SelectDrawn();
        LaidOut?.Invoke(this, EventArgs.Empty);
    }

    // ------------------------------------------------------------------ playing

    public bool IsPlaying => _shuttle.Playing;
    public bool Loop { get => _loop; set { if (SetProperty(ref _loop, value)) _shuttle.Loop = value; } }
    public bool Snaps { get => _snaps; set => SetProperty(ref _snaps, value); }

    /// <summary>Where the playhead is and how long the video is ("0:12.4 / 3:05").</summary>
    public string TimeText => Laid is null ? "" : $"{Clock(_shuttle.At, true)} / {Clock(_shuttle.Duration, false)}" + (_shuttle.Speed is not (0 or 1) and var speed ? $"  {speed.ToString("0.##", CultureInfo.CurrentCulture)}×" : "");

    internal static string Clock(double seconds, bool tenths)
    {
        seconds = Math.Max(0, seconds);
        int minutes = (int)(seconds / 60);
        double rest = seconds - minutes * 60;
        return minutes.ToString(CultureInfo.InvariantCulture) + ":" + (tenths ? (Math.Floor(rest * 10) / 10).ToString("00.0", CultureInfo.InvariantCulture) : ((int)rest).ToString("00", CultureInfo.InvariantCulture));
    }

    private void Transport(Action<Shuttle> press)
    {
        press(_shuttle);
        Sound();
        AfterMove();
    }

    /// <summary>The sound follows: from here, as fast as the picture, or silent.</summary>
    private void Sound()
    {
        if (_shuttle.Playing && _shuttle.Speed is > 0 and <= 2) _sound.Play(_shuttle.At, _shuttle.Speed);
        else _sound.Stop();
    }

    /// <summary>Puts the playhead somewhere (a click on the timeline, a finding, a word).</summary>
    public void JumpTo(double time) => JumpTo(time, 0, double.PositiveInfinity);

    /// <summary>Goes to the first picture that shows what begins at a time.</summary>
    public void JumpInto(double start) => JumpTo(start, start, double.PositiveInfinity);

    /// <summary>Goes to a moment of one scene: never to a picture of its neighbours.</summary>
    private void JumpInScene(int place, double local = 0) { if (Laid is { } t) JumpTo(t.Starts[place] + local, t.Starts[place], t.Starts[place] + t.Lengths[place]); }

    private void JumpTo(double time, double from, double until)
    {
        if (Laid is null) return;
        bool playing = _shuttle.Playing;
        _shuttle.JumpTo(time, from, until);
        if (playing) Sound();
        AfterMove();
    }

    private void AfterMove()
    {
        if (Tracks?.At(_shuttle.At) is { } at && Laid?.NumberOf(at.Place) is { } number && number != _scene) { _scene = number; ShowScene(); Refresh(); }
        MarkSaid();
        RaisePropertyChanged(nameof(IsPlaying));
        RaisePropertyChanged(nameof(TimeText));
        foreach (var id in new[] { "clearMarks", "ripple" }) _actions[id].RaiseCanExecuteChanged();
        Moved?.Invoke(this, EventArgs.Empty);
        Show();
    }

    /// <summary>The clock went on by so many seconds: the playhead follows, together with the sound that is heard.</summary>
    public void Tick(double seconds)
    {
        if (IsRecordingTake) ShowLevel();
        if (!_shuttle.Playing || _over) return;
        double before = _shuttle.At;
        // The ear is stricter than the eye: the picture is put right when it leaves the sound.
        if (_sound.At is { } heard && _shuttle.Speed > 0) seconds += Math.Clamp((heard - _shuttle.At) / _shuttle.Speed - seconds, -0.08, 0.08) * 0.5;
        bool on = _shuttle.Tick(Math.Max(0, seconds));
        // A scene that a face is filmed to is played to its own end, and nothing of the next one is seen.
        double? ends = Filming?.Ends(_shuttle.At, on);
        if (ends is { } end) { _shuttle.Stop(); _shuttle.JumpTo(end, 0, end); on = false; }
        if (!on) { _sound.Stop(); EndMove(); }
        else if (_shuttle.Speed > 0 && _shuttle.At < before) Sound();             // started over
        AfterMove();
        if (ends is not null) Filming?.Over();
    }

    /// <summary>Draws the picture of the moment: one at a time, always the newest that is wanted.</summary>
    private void Show()
    {
        _wanted = _shuttle.At;
        if (!_drawing) _ = ShowAsync();
    }

    private async Task ShowAsync()
    {
        _drawing = true;
        try
        {
            while (_wanted is { } at && _preview is { } preview && !_over)
            {
                _wanted = null;
                try
                {
                    var pixels = await preview.FrameAsync(at);
                    if (preview == _preview) Drawn?.Invoke(pixels, preview.Width, preview.Height);
                }
                catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException) { }
                catch (Exception ex) when (Usual(ex)) { Note(ex.Message); break; }
            }
        }
        finally { _drawing = false; }
    }

    // ------------------------------------------------------------------ the storyboard

    private readonly Dictionary<string, ImageSource> _stills = new(StringComparer.Ordinal);
    private int _cardsRound;

    /// <summary>A card for every scene, with a picture of it. Cards that stay the same stay in the list, so it keeps its place.</summary>
    public System.Collections.ObjectModel.ObservableCollection<SceneCard> Cards { get; } = new();

    private void ReadCards()
    {
        if (Laid is not { } t || _preview is not { } preview || _laidText is null) { Cards.Clear(); return; }
        // A scene's picture changes with the scene and with what is set for the whole video.
        var root = SceneEdits.Read(_laidText);
        var scenes = (System.Text.Json.Nodes.JsonArray)root["scenes"]!;
        var texts = scenes.Select(s => s!.ToJsonString()).ToList();
        root.Remove("scenes");
        string whole = root.ToJsonString();
        var cards = new List<SceneCard>();
        for (int i = 0; i < t.Composition.Scenes.Count; i++)
        {
            var s = t.Composition.Scenes[i];
            int number = t.NumberOf(i) ?? 0;
            string key = (number > 0 && number <= texts.Count ? texts[number - 1] : "added " + i) + whole;
            var card = new SceneCard(this, i, number, StudioTimeline.NameOf(s), StudioTimeline.KindOf(s.Kind), Clock(t.Lengths[i], true), s.Chapter, key);
            if (i < Cards.Count && Cards[i].Same(card)) card = Cards[i];
            // Until its new picture is drawn, a scene that was changed shows the one it had.
            else card.Picture = _stills.GetValueOrDefault(key) ?? (i < Cards.Count && Cards[i].Number == number ? Cards[i].Picture : null);
            (card.IsOld, card.IsChosen) = (!_stills.ContainsKey(key), number > 0 && number == _scene);
            cards.Add(card);
        }
        for (int i = 0; i < cards.Count; i++) if (i >= Cards.Count) Cards.Add(cards[i]); else if (!ReferenceEquals(Cards[i], cards[i])) Cards[i] = cards[i];
        while (Cards.Count > cards.Count) Cards.RemoveAt(Cards.Count - 1);
        _ = PictureCardsAsync(preview, cards, ++_cardsRound);
    }

    private async Task PictureCardsAsync(IVideoPreview preview, IReadOnlyList<SceneCard> cards, int round)
    {
        foreach (var card in cards)
        {
            if (!card.IsOld) continue;
            if (round != _cardsRound || _over) return;
            try
            {
                var pixels = await preview.StillAsync(card.Place);
                var picture = Small(pixels, preview.Width, preview.Height, 320);
                if (_stills.Count > 600) _stills.Clear();
                _stills[card.Key] = card.Picture = picture;
                card.IsOld = false;
                Pictured?.Invoke(this, EventArgs.Empty);
            }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException || Usual(ex)) { return; }
        }
    }

    /// <summary>A small picture that can be shown in a list.</summary>
    internal static BitmapSource Small(byte[] pixels, int width, int height, int wide)
    {
        BitmapSource full = BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32, null, pixels, width * 4);
        double scale = wide / (double)Math.Max(width, height);
        var made = new WriteableBitmap(scale < 1 ? new TransformedBitmap(full, new ScaleTransform(scale, scale)) : full);
        made.Freeze();
        return made;
    }
}

/// <summary>A scene on the storyboard.</summary>
public sealed class SceneCard(StudioViewModel owner, int place, int number, string name, string kind, string length, string? chapter, string key) : Prism.Mvvm.BindableBase
{
    private ImageSource? _picture;
    private bool _chosen;

    /// <summary>Its place in the video, from 0.</summary>
    public int Place => place;
    /// <summary>Its number in the file, from 1; 0 for a card that ClickTrail adds.</summary>
    public int Number => number;
    public string Name => name;
    public string Kind => number == 0 ? T("Added by ClickTrail") : kind;
    public string Length => length;
    public string? Chapter => chapter;
    internal string Key => key;
    /// <summary>Its picture is not drawn yet, or is the one from before a change.</summary>
    internal bool IsOld { get; set; } = true;
    internal bool Same(SceneCard o) => o.Key == key && o.Place == place && o.Number == number && o.Length == length && o.Chapter == chapter && o.Name == name;
    public string Heading => number == 0 ? name : $"{number}. {name}";
    /// <summary>What a screen reader says.</summary>
    public string Told => (number, chapter) switch
    {
        (0, null) => T($"Added card: {name}, {kind}, {length}"),
        (0, _) => T($"Added card: {name}, {kind}, {length}, chapter {chapter}"),
        (_, null) => T($"Scene {number}: {name}, {kind}, {length}"),
        _ => T($"Scene {number}: {name}, {kind}, {length}, chapter {chapter}"),
    };
    public ImageSource? Picture { get => _picture; set => SetProperty(ref _picture, value); }
    public bool IsChosen { get => _chosen; set => SetProperty(ref _chosen, value); }
    public StudioViewModel Owner => owner;
}
