using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Prism.Commands;
using Prism.Mvvm;
using ClickTrail.Core.Studio;
using ClickTrail.Core.Video;

namespace ClickTrail.Presentation.Studio;

/// <summary>A colour to draw with.</summary>
/// <param name="Value">As it is written in the file; null for the colour of the video's text.</param>
public sealed record InkRow(string? Value, string Name, Color Shown);

/// <summary>What is chosen from a short list: its value, and what it is called.</summary>
public sealed record DrawChoice<T>(T Value, string Name);

/// <summary>One drawing in the strip under the paper.</summary>
public sealed class DrawnRow : BindableBase
{
    private DrawnFrame? _picture;
    private int _hold, _shown;
    private bool _own;

    public DrawnRow(int number) => Number = number;

    public int Number { get; }
    public DrawnFrame? Picture { get => _picture; private set => SetProperty(ref _picture, value); }
    /// <summary>How many pictures it stays for, written on its picture.</summary>
    public string Hold => "×" + _hold.ToString(CultureInfo.InvariantCulture);
    /// <summary>It stays for another time than the others.</summary>
    public bool IsOwn => _own;
    /// <summary>The same drawing is shown somewhere else too.</summary>
    public bool IsShared => _shown > 1;
    /// <summary>What a screen reader says, and the tip.</summary>
    public string Told => T(_hold, $"Drawing {Number}: stays for {_hold} picture of the video", $"Drawing {Number}: stays for {_hold} pictures of the video") + (_shown > 1 ? T($", shown {_shown} times") : "") + (Picture?.Strokes is { Count: > 0 } ? "" : T(", empty"));
    public override string ToString() => Told;

    internal void Set(DrawnFrame picture, int hold, bool own, int shown)
    {
        bool same = _hold == hold && _own == own && _shown == shown && ReferenceEquals(picture, _picture);
        Picture = picture;
        if (same) return;
        (_hold, _own, _shown) = (hold, own, shown);
        foreach (var name in new[] { nameof(Hold), nameof(IsOwn), nameof(IsShared), nameof(Told) }) RaisePropertyChanged(name);
    }
}

/// <summary>
/// The drawing board as the video editor shows it: the film on it, the tools in the hand with their settings, the scene behind
/// the paper, and playing. What drawing means is in <see cref="DrawingBoard"/>; how it ends is asked of the editor.
/// </summary>
public sealed class DrawingViewModel : BindableBase
{
    public const double ShownZoomMost = 8;

    private readonly Dictionary<string, DelegateCommand> _actions = new(StringComparer.Ordinal);
    private readonly string _playedAtFirst;
    private double _started;
    private bool _playing, _pressure = true;
    private int _played, _behindHow = 1;
    private string _plays;

    /// <param name="title">What is drawn over ("Scene 3").</param>
    /// <param name="ink">The colour of the video's text, which lines have without one of their own.</param>
    /// <param name="paper">The video's background.</param>
    /// <param name="accent">The video's own strong colour.</param>
    /// <param name="plays">How the film plays in the video: "once", "loop" or "back-and-forth".</param>
    /// <param name="before">The board that was open before: the tools stay as they were.</param>
    public DrawingViewModel(DrawingBoard board, string title, Color ink, Color paper, string accent, string plays = "once", DrawingViewModel? before = null)
    {
        (Board, Title, Ink, Paper, _plays, _playedAtFirst) = (board, title, ink, paper, plays, plays);
        Board.GoesRound = plays != "once";
        Inks = new[] { new InkRow(null, T("Colour of the text"), ink), new InkRow(accent, T("Colour of the video"), Shade(accent) ?? Colors.Gold) }.Concat(Palette).ToList();
        if (before is not null) Hand(before);
        Do("done", () => Ended?.Invoke(this, true));
        Do("cancel", () => Ended?.Invoke(this, false));
        Do("undo", Board.Undo, () => Board.CanUndo || Board.IsBusy);
        Do("redo", Board.Redo, () => Board.CanRedo);
        Do("add", () => Board.Add());
        Do("copy", Board.Copy);
        Do("again", Board.Again);
        Do("separate", Board.Separate, () => Board.Shown > 1);
        Do("delete", Board.Delete, () => Board.Pages.Count > 1 || Board.Page.Picture.Strokes is { Count: > 0 });
        Do("clear", Board.Clear, () => Board.Page.Picture.Strokes is { Count: > 0 });
        Do("sooner", () => Board.Shift(Board.At - 1), () => Board.At > 0);
        Do("later", () => Board.Shift(Board.At + 1), () => Board.At < Board.Pages.Count - 1);
        Do("longer", () => Board.Stay(Board.HoldOf(Board.At) + 1));
        Do("shorter", () => Board.Stay(Board.HoldOf(Board.At) - 1), () => Board.HoldOf(Board.At) > 1);
        Do("previous", () => Go(Board.At - 1));
        Do("next", () => Go(Board.At + 1));
        Do("play", () => IsPlaying = !IsPlaying);
        Do("whole", () => ZoomWanted?.Invoke(this, 0));
        Do("closer", () => ZoomWanted?.Invoke(this, 1));
        Do("farther", () => ZoomWanted?.Invoke(this, -1));
        Board.Changed += (_, _) => Follow();
        Follow();
    }

    private void Do(string id, Action run, Func<bool>? can = null) => _actions[id] = new DelegateCommand(() => { if (id is not ("play" or "whole" or "closer" or "farther")) IsPlaying = false; run(); }, () => can is null || can());

    /// <summary>What the buttons do: {Binding Actions[add]}.</summary>
    public IReadOnlyDictionary<string, DelegateCommand> Actions => _actions;

    /// <summary>The board is to be left: with true what was drawn goes into the video.</summary>
    public event EventHandler<bool>? Ended;
    /// <summary>The paper is wanted nearer (1), farther (−1) or whole (0).</summary>
    public event EventHandler<int>? ZoomWanted;

    public DrawingBoard Board { get; }
    public string Title { get; }
    public Color Ink { get; }
    public Color Paper { get; }

    // ------------------------------------------------------------------ the drawings

    /// <summary>The drawings, for the strip; rows stay the same as long as they can, so that the list does not jump.</summary>
    public ObservableCollection<DrawnRow> Rows { get; } = new();

    /// <summary>The place of the drawing that is worked on (or, while the film plays, of the one that is seen).</summary>
    public int At { get => IsPlaying ? _played : Board.At; set { if (value >= 0 && value != At) Go(value); } }

    private void Go(int page) { IsPlaying = false; Board.Go(page); }

    /// <summary>"Drawing 3 of 12, 0.8 seconds".</summary>
    public string Where => T($"Drawing {At + 1} of {Board.Pages.Count}, {Board.Seconds.ToString("0.##", CultureInfo.CurrentCulture)} seconds in all");

    /// <summary>What there is to know: why no colour was poured, or that a drawing is shown twice.</summary>
    public string Notice => Board.Notice ?? "";

    public string HoldText => Board.HoldOf(Board.At).ToString(CultureInfo.CurrentCulture);

    /// <summary>How long each drawing stays, for the list.</summary>
    public IReadOnlyList<DrawChoice<int>> Holds { get; private set; } = Array.Empty<DrawChoice<int>>();
    public DrawChoice<int>? UsualHold { get => Holds.FirstOrDefault(h => h.Value == Board.Hold); set { if (value is not null && value.Value != Board.Hold) { IsPlaying = false; Board.StayUsually(value.Value); } } }

    public bool IsShared => Board.Shown > 1;

    private bool _busy;

    private void Follow()
    {
        // While the pen is on the paper only the paper changes.
        if (Board.IsBusy)
        {
            if (_busy) return;
            _busy = true;
            RaisePropertyChanged(nameof(Notice));
            _actions["undo"].RaiseCanExecuteChanged();
            return;
        }
        _busy = false;
        var pages = Board.Pages;
        while (Rows.Count > pages.Count) Rows.RemoveAt(Rows.Count - 1);
        while (Rows.Count < pages.Count) Rows.Add(new DrawnRow(Rows.Count + 1));
        var times = new Dictionary<DrawnFrame, int>(ReferenceEqualityComparer.Instance);
        foreach (var p in pages) times[p.Picture] = times.GetValueOrDefault(p.Picture) + 1;
        for (int i = 0; i < pages.Count; i++) Rows[i].Set(pages[i].Picture, Board.HoldOf(i), pages[i].Hold is not null, times[pages[i].Picture]);
        if (Holds.All(h => h.Value != Board.Hold))
        {
            Holds = new[] { (1, T("1 picture: smooth")), (2, T("2 pictures: usual")), (3, T("3 pictures: calm")), (4, T("4 pictures: slow")) }.Select(h => new DrawChoice<int>(h.Item1, h.Item2))
                .Concat(Board.Hold > 4 ? new[] { new DrawChoice<int>(Board.Hold, T($"{Board.Hold} pictures: very slow")) } : Array.Empty<DrawChoice<int>>()).ToList();
            RaisePropertyChanged(nameof(Holds));
        }
        foreach (var name in new[] { nameof(At), nameof(Where), nameof(Notice), nameof(HoldText), nameof(UsualHold), nameof(IsShared), nameof(Tool), nameof(ColourText), nameof(ColourName), nameof(Chosen), nameof(WidthStep), nameof(WidthText) }) RaisePropertyChanged(name);
        ReadUsed();
        foreach (var a in _actions.Values) a.RaiseCanExecuteChanged();
    }

    // ------------------------------------------------------------------ colours

    /// <summary>Colours that go together and are easy to tell apart.</summary>
    private static IReadOnlyList<InkRow> Palette => new[]
    {
        ("#111827", T("Black")), ("#6B7280", T("Grey")), ("#FFFFFF", T("White")), ("#E53935", T("Red")), ("#FB8C00", T("Orange")), ("#FDD835", T("Yellow")), ("#43A047", T("Green")),
        ("#26C6DA", T("Turquoise")), ("#1E88E5", T("Blue")), ("#8E24AA", T("Purple")), ("#EC407A", T("Pink")), ("#8D6E63", T("Brown")), ("#F2C9A1", T("Skin")), ("#8D5524", T("Dark skin")),
    }.Select(c => new InkRow(c.Item1, c.Item2, Shade(c.Item1)!.Value)).ToList();

    private static Color? Shade(string? value) => Colour.Parse(value) is { } c ? Color.FromArgb(c.A, c.R, c.G, c.B) : null;

    public IReadOnlyList<InkRow> Inks { get; }
    /// <summary>Other colours that are in the film already.</summary>
    public IReadOnlyList<InkRow> Used { get; private set; } = Array.Empty<InkRow>();

    private void ReadUsed()
    {
        var used = Board.Colours().Where(c => Inks.All(i => !string.Equals(i.Value, c, StringComparison.OrdinalIgnoreCase))).Take(8).ToList();
        if (used.SequenceEqual(Used.Select(u => u.Value))) return;
        Used = used.Select(c => new InkRow(c, c, Shade(c) ?? Colors.Gray)).ToList();
        RaisePropertyChanged(nameof(Used));
        RaisePropertyChanged(nameof(HasUsed));
    }
    public bool HasUsed => Used.Count > 0;

    /// <summary>The colour in the hand, as a row of the list or one of its own.</summary>
    public InkRow Chosen => Inks.Concat(Used).FirstOrDefault(i => string.Equals(i.Value, Board.Colour, StringComparison.OrdinalIgnoreCase)) ?? new InkRow(Board.Colour, Board.Colour!, Shade(Board.Colour) ?? Colors.Gray);
    public string ColourName => Chosen.Name;

    public void Take(InkRow ink)
    {
        Board.Colour = ink.Value;
        // Who chooses a colour wants to put it somewhere.
        if (Board.Tool is DrawTool.Eraser or DrawTool.Picker or DrawTool.Move) Tool = DrawTool.Pen;
        TellHand();
    }

    /// <summary>The colour as text ("#E53935"), to give one of one's own; empty for the colour of the text.</summary>
    public string ColourText
    {
        get => Board.Colour ?? "";
        set
        {
            value = value.Trim();
            if (value.Length > 0 && value[0] != '#' && Shade("#" + value) is not null) value = "#" + value;
            if (value.Length > 0 && Shade(value) is null) { RaisePropertyChanged(); return; }
            Board.Colour = value.Length == 0 ? null : value.ToUpperInvariant();
            TellHand();
        }
    }

    // ------------------------------------------------------------------ tools

    public DrawTool Tool { get => Board.Tool; set { if (Board.Tool == value) return; Board.Tool = value; TellHand(); } }

    private static readonly double[] PenWidths = { 2, 3, 4, 6, 8, 12, 16, 24, 32, 48, 72, 110 }, EraserWidths = { 8, 12, 18, 26, 40, 56, 80, 110, 150, 200, 280, 400 };
    public int MostSteps => PenWidths.Length - 1;
    private bool Erases => Board.Tool == DrawTool.Eraser;

    /// <summary>How wide the pen, or the eraser when it is in the hand, is: a step from thin to wide.</summary>
    public int WidthStep
    {
        get { double w = Erases ? Board.EraserWidth : Board.PenWidth; var all = Erases ? EraserWidths : PenWidths; return Enumerable.Range(0, all.Length).MinBy(i => Math.Abs(all[i] - w)); }
        set
        {
            value = Math.Clamp(value, 0, MostSteps);
            if (value == WidthStep) return;
            if (Erases) Board.EraserWidth = EraserWidths[value]; else Board.PenWidth = PenWidths[value];
            TellHand();
        }
    }
    public string WidthText => (Erases ? T("Eraser: ") : T("Pen: ")) + (Erases ? Board.EraserWidth : Board.PenWidth).ToString("0.#", CultureInfo.CurrentCulture);

    public IReadOnlyList<DrawChoice<double>> Steadier { get; } = new[] { new DrawChoice<double>(0, T("As the hand draws")), new DrawChoice<double>(1, T("Steady")), new DrawChoice<double>(2.5, T("Very steady")) };
    public DrawChoice<double> Steadies { get => Steadier.MinBy(s => Math.Abs(s.Value - Board.Steadies))!; set { if (value is null) return; Board.Steadies = value.Value; TellHand(); } }

    public bool Tapers { get => Board.Tapers; set { Board.Tapers = value; TellHand(); } }

    /// <summary>A pen that feels how hard it is pressed draws wider lines then.</summary>
    public bool UsesPressure { get => _pressure; set => SetProperty(ref _pressure, value); }

    public IReadOnlyList<DrawChoice<double>> Gaps { get; } = new[] { new DrawChoice<double>(0, T("Only closed lines")), new DrawChoice<double>(16, T("Small gaps count as closed")), new DrawChoice<double>(60, T("Large gaps count as closed")) };
    public DrawChoice<double> Gap { get => Gaps.MinBy(g => Math.Abs(g.Value - Board.Gap))!; set { if (value is null) return; Board.Gap = value.Value; TellHand(); } }

    /// <summary>The tools stay as they were at the board that was open before.</summary>
    private void Hand(DrawingViewModel before)
    {
        var b = before.Board;
        (Board.Tool, Board.Colour, Board.PenWidth, Board.EraserWidth, Board.Steadies, Board.Tapers, Board.Gap) = (b.Tool, b.Colour, b.PenWidth, b.EraserWidth, b.Steadies, b.Tapers, b.Gap);
        (Board.ShowsFaint, Board.Earlier, Board.Later, _behindHow, _pressure) = (b.ShowsFaint, b.Earlier, b.Later, before._behindHow, before._pressure);
    }

    private void TellHand()
    {
        foreach (var name in new[] { nameof(Tool), nameof(ColourText), nameof(ColourName), nameof(Chosen), nameof(WidthStep), nameof(WidthText), nameof(Steadies), nameof(Tapers), nameof(Gap), nameof(ShowsFaint), nameof(Earlier), nameof(Later) }) RaisePropertyChanged(name);
        LookChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>What is seen on the paper changed, though not the film.</summary>
    public event EventHandler? LookChanged;

    // ------------------------------------------------------------------ what is seen beside the drawing

    public bool ShowsFaint { get => Board.ShowsFaint; set { Board.ShowsFaint = value; TellHand(); } }
    public IReadOnlyList<int> Counts { get; } = new[] { 0, 1, 2, 3 };
    public int Earlier { get => Board.Earlier; set { Board.Earlier = value; TellHand(); } }
    public int Later { get => Board.Later; set { Board.Later = value; TellHand(); } }

    /// <summary>The scene at this moment, without the drawing; null until it is there.</summary>
    public ImageSource? Behind { get; private set; }
    /// <summary>Where the scene's picture lies, on the paper.</summary>
    public Rect BehindPlace { get; private set; }

    internal void Put(ImageSource behind, Rect place)
    {
        (Behind, BehindPlace) = (behind, place);
        LookChanged?.Invoke(this, EventArgs.Empty);
    }

    public IReadOnlyList<DrawChoice<double>> Behinds { get; } = new[] { new DrawChoice<double>(0, T("Plain paper")), new DrawChoice<double>(0.35, T("The scene, faint")), new DrawChoice<double>(1, T("The scene as it is")) };
    public DrawChoice<double> BehindHow { get => Behinds[_behindHow]; set { if (value is null) return; SetProperty(ref _behindHow, Math.Max(0, Behinds.ToList().IndexOf(value))); LookChanged?.Invoke(this, EventArgs.Empty); } }

    // ------------------------------------------------------------------ playing

    public IReadOnlyList<DrawChoice<string>> Ways { get; } = new[] { new DrawChoice<string>("once", T("Once")), new DrawChoice<string>("loop", T("Again and again")), new DrawChoice<string>("back-and-forth", T("To and fro")) };
    /// <summary>How it plays in the video; null for a way that is not in the list, which stays as it is.</summary>
    public DrawChoice<string>? Plays
    {
        get => Ways.FirstOrDefault(w => w.Value == _plays);
        set
        {
            if (value is null || value.Value == _plays) return;
            _plays = value.Value;
            Board.GoesRound = _plays != "once";
            RaisePropertyChanged();
            LookChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>The way it plays when it was changed here, else null.</summary>
    internal string? PlaysNow => _plays == _playedAtFirst ? null : _plays;

    /// <summary>Something on the board is not in the video yet.</summary>
    public bool IsChanged => Board.IsChanged || PlaysNow is not null;

    public bool IsPlaying
    {
        get => _playing;
        set
        {
            if (value == _playing) return;
            Board.Drop();
            (_playing, _started, _played) = (value, double.NaN, Board.At);
            foreach (var name in new[] { nameof(IsPlaying), nameof(At), nameof(Where) }) RaisePropertyChanged(name);
        }
    }

    /// <summary>The clock went on (seconds of any clock): the drawing whose turn it is is shown.</summary>
    public void Tick(double now)
    {
        if (!_playing) return;
        if (double.IsNaN(_started)) _started = now;
        int page = Board.Playing(now - _started, _plays);
        if (page == _played) return;
        _played = page;
        RaisePropertyChanged(nameof(At));
        RaisePropertyChanged(nameof(Where));
    }

    // ------------------------------------------------------------------ keys

    /// <summary>The key of each tool and command, as the tips say it.</summary>
    public static string KeysOf(string id) => Keys.TryGetValue(id, out var keys) ? keys : "";
    private static readonly Dictionary<string, string> Keys = new(StringComparer.Ordinal)
    {
        ["done"] = "Ctrl+Enter", ["cancel"] = "Esc", ["undo"] = "Ctrl+Z", ["redo"] = "Ctrl+Y", ["add"] = "N", ["copy"] = "D", ["again"] = "A", ["delete"] = "Delete", ["clear"] = "Shift+Delete",
        ["longer"] = "Plus", ["shorter"] = "Minus", ["previous"] = "Left", ["next"] = "Right", ["play"] = "Space", ["whole"] = "0", ["closer"] = "Ctrl+Plus", ["farther"] = "Ctrl+Minus",
        ["sooner"] = "Alt+Left", ["later"] = "Alt+Right", ["Pen"] = "P", ["Eraser"] = "E", ["Fill"] = "F", ["Picker"] = "I", ["Move"] = "M", ["faint"] = "O", ["thinner"] = "[", ["wider"] = "]",
    };

    /// <summary>Does what a key means at the board. False when it means nothing here.</summary>
    /// <param name="typing">A text box has the focus: it keeps the keys that are letters.</param>
    public bool Press(Key key, ModifierKeys held, bool typing)
    {
        if (typing && StudioActions.BelongsToText(key, held)) return false;
        string? id = (held, key) switch
        {
            (ModifierKeys.None, Key.Escape) => Board.IsBusy || IsPlaying ? "" : "cancel",
            (ModifierKeys.Control, Key.Enter) => "done",
            (ModifierKeys.Control, Key.Z) => "undo",
            (ModifierKeys.Control, Key.Y) or (ModifierKeys.Control | ModifierKeys.Shift, Key.Z) => "redo",
            (ModifierKeys.None, Key.N) => "add",
            (ModifierKeys.None, Key.D) or (ModifierKeys.Control, Key.D) => "copy",
            (ModifierKeys.None, Key.A) => "again",
            (ModifierKeys.None, Key.Delete) => "delete",
            (ModifierKeys.Shift, Key.Delete) => "clear",
            (ModifierKeys.None or ModifierKeys.Shift, Key.OemPlus) or (ModifierKeys.None, Key.Add) => "longer",
            (ModifierKeys.None, Key.OemMinus or Key.Subtract) => "shorter",
            (ModifierKeys.None, Key.Left or Key.OemComma) => "previous",
            (ModifierKeys.None, Key.Right or Key.OemPeriod) => "next",
            (ModifierKeys.Alt, Key.Left) => "sooner",
            (ModifierKeys.Alt, Key.Right) => "later",
            (ModifierKeys.None, Key.Space) => "play",
            (ModifierKeys.None, Key.D0 or Key.NumPad0) => "whole",
            (ModifierKeys.Control, Key.OemPlus or Key.Add) => "closer",
            (ModifierKeys.Control, Key.OemMinus or Key.Subtract) => "farther",
            _ => null,
        };
        if (id == "") { if (IsPlaying) IsPlaying = false; else Board.Drop(); return true; }
        if (id is not null) { if (_actions[id].CanExecute()) _actions[id].Execute(); return true; }
        if (held != ModifierKeys.None) return false;
        switch (key)
        {
            case Key.P or Key.B: Tool = DrawTool.Pen; return true;
            case Key.E: Tool = DrawTool.Eraser; return true;
            case Key.F or Key.G: Tool = DrawTool.Fill; return true;
            case Key.I: Tool = DrawTool.Picker; return true;
            case Key.M or Key.V: Tool = DrawTool.Move; return true;
            case Key.O: ShowsFaint = !ShowsFaint; return true;
            case Key.OemOpenBrackets: WidthStep--; return true;
            case Key.OemCloseBrackets: WidthStep++; return true;
            case Key.Home: Go(0); return true;
            case Key.End: Go(Board.Pages.Count - 1); return true;
            default: return false;
        }
    }
}
