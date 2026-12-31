using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using ClickTrail.Core.Studio;

namespace ClickTrail.Presentation.Studio;

/// <summary>
/// The video editor as it is seen: the storyboard, words, checks and lists at the left, the picture in the middle, the
/// scene's settings at the right and the tracks below. It turns the mouse and the keys into what
/// <see cref="StudioViewModel"/> does; nothing is decided here.
/// </summary>
public sealed partial class StudioView : UserControl
{
    private readonly StudioViewModel _vm;
    private readonly Stopwatch _clock = new();
    private TextBox? _typed;
    private bool _scrolling, _running;

    public StudioView(StudioViewModel vm)
    {
        _vm = vm;
        DataContext = vm;
        InitializeComponent();
        BuildMenus();
        Timeline.Vm = Preview.Vm = Movement.Vm = vm;
        SymbolGroups.ItemsSource = SymbolList.All.GroupBy(s => s.Group).ToList();
        vm.SymbolsRequested += (_, _) => ShowSymbols();
        vm.PropertyChanged += OnChanged;
        vm.Moved += (_, _) => RunClock();
        AddHandler(Keyboard.LostKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((_, e) => { if (e.OldFocus is TextBox box) Commit(box); }), true);
        AddHandler(Keyboard.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((_, e) => { if (e.NewFocus is TextBox box && TakesSymbols(box)) _typed = box; }), true);
        Loaded += (_, _) => RunClock();
        Unloaded += (_, _) => StopClock();
    }

    public StudioViewModel Vm => _vm;

    // ------------------------------------------------------------------ the clock

    /// <summary>Pictures are asked for only while something runs: a video that stands still costs nothing.</summary>
    private void RunClock()
    {
        bool run = IsLoaded && (_vm.IsPlaying || _vm.IsRecordingTake);
        if (run == _running) return;
        _running = run;
        if (run) { _clock.Restart(); CompositionTarget.Rendering += OnFrame; } else CompositionTarget.Rendering -= OnFrame;
    }

    private void StopClock() { if (_running) CompositionTarget.Rendering -= OnFrame; _running = false; }

    private void OnFrame(object? sender, EventArgs e)
    {
        double seconds = _clock.Elapsed.TotalSeconds;
        if (seconds < 0.004) return;                    // the same picture is announced twice at times
        _clock.Restart();
        Preview.Rest();
        _vm.Tick(Math.Min(seconds, 0.25));
        RunClock();
    }

    private void OnChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(StudioViewModel.IsRecordingTake):
                RunClock();
                if (_vm.IsRecordingTake) Dispatcher.BeginInvoke(() => { if (_vm.IsRecordingTake) TakeKeep.Focus(); });
                break;
            case nameof(StudioViewModel.IsDrawing):
                Dispatcher.BeginInvoke(() => { if (_vm.IsDrawing) DrawLayer.Sheet.Focus(); else if (_vm.IsOpen) Timeline.Focus(); });
                break;
            case nameof(StudioViewModel.IsFilmingFace):
                Dispatcher.BeginInvoke(() => { if (_vm.IsFilmingFace) FilmLayer.Rest(); else if (_vm.IsOpen) Timeline.Focus(); });
                break;
            case nameof(StudioViewModel.Scene_): Follow(); break;
            case nameof(StudioViewModel.IsOpen) when _vm.IsOpen && IsLoaded: Dispatcher.BeginInvoke(() => { if (_vm.IsOpen && Keyboard.FocusedElement is not TextBox) Timeline.Focus(); }); break;
        }
    }

    /// <summary>The lists show the scene that is played or was chosen.</summary>
    private void Follow()
    {
        if (_vm.Tab == StudioTab.Scenes && _vm.Cards.FirstOrDefault(c => c.IsChosen) is { } card) Storyboard.ScrollIntoView(card);
        if (_vm.Tab == StudioTab.Words && !_selecting && _vm.Transcript.FirstOrDefault(t => t.Number == _vm.Scene_) is { } said) Transcript.ScrollIntoView(said);
    }

    // ------------------------------------------------------------------ menus

    private static readonly HashSet<string> After = new(StringComparer.Ordinal) { "script", "start", "delete", "addScene", "up", "earlier", "marker", "frameBack", "first", "in", "snap", "zoomIn", "movement", "voice", "moveRecord", "pauseRenders", "shortcuts" };

    private void BuildMenus()
    {
        // The menus with their letters for Alt.
        var names = new (string Group, string Menu)[]
        {
            (T("File"), T("_File")), (T("Edit"), T("_Edit")), (T("Play"), T("_Play")), (T("Trim"), T("_Trim")),
            (T("View"), T("_View")), (T("Voice"), T("V_oice")), (T("Video"), T("Vi_deo")), (T("Help"), T("_Help")),
        };
        foreach (var group in StudioActions.All.GroupBy(a => a.Group))
        {
            var menu = new MenuItem { Header = names.First(n => n.Group == group.Key).Menu };
            foreach (var action in group)
            {
                if (After.Contains(action.Id) && menu.Items.Count > 0) menu.Items.Add(new Separator());
                var item = new MenuItem { Header = action.Title, Tag = action.Id };
                Does.SetAction(item, action.Id);
                menu.Items.Add(item);
            }
            menu.SubmenuOpened += (_, e) =>
            {
                if (e.OriginalSource != menu) return;
                foreach (var item in menu.Items.OfType<MenuItem>()) item.IsChecked = IsOn((string)item.Tag);
            };
            Menus.Items.Add(menu);
        }
    }

    /// <summary>Whether an entry of a menu has a tick.</summary>
    internal bool IsOn(string id) => id switch
    {
        "loop" => _vm.Loop,
        "snap" => _vm.Snaps,
        "voice" => _vm.Voice,
        "movement" => _vm.ShowMovement,
        "asText" => _vm.AsText,
        "settings" => _vm.Side == StudioSide.Settings,
        "pauseRenders" => _vm.RendersPaused,
        "select" => _vm.Tool == TrimTool.Select,
        "rippleTool" => _vm.Tool == TrimTool.Ripple,
        "rollTool" => _vm.Tool == TrimTool.Roll,
        "slipTool" => _vm.Tool == TrimTool.Slip,
        "slideTool" => _vm.Tool == TrimTool.Slide,
        _ => Enum.TryParse<StudioTab>(id, true, out var tab) && _vm.IsOpen && _vm.Tab == tab,
    };

    // ------------------------------------------------------------------ keys

    /// <summary>Takes over what was typed in a box, as leaving it would.</summary>
    private static void Commit(TextBox? box) => box?.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();

    /// <summary>Takes over what is being typed, before the video is saved, left or closed.</summary>
    public void Commit() => Commit(Keyboard.FocusedElement as TextBox);

    /// <summary>
    /// What a key does, wherever the focus is. True when it was used: then nothing else gets it. A box that is typed in, a
    /// list and a button keep the keys they need themselves.
    /// </summary>
    internal bool Press(Key key, ModifierKeys held, object? focused)
    {
        var box = focused as TextBox;
        bool typing = focused is TextBoxBase { IsReadOnly: false } or ComboBox { IsEditable: true };
        if (_vm.IsRecordingTake)
        {
            // While a take is read only its own keys work, and the buttons in front.
            if (key is Key.Space or Key.Enter or Key.Tab) return false;
            if (_vm.Keys.For(key, held)?.Id is "record" or "cancelTake") _vm.Press(key, held, false);
            return true;
        }
        if (_vm.IsDrawing) return DrawLayer.Press(key, held, focused);
        if (_vm.IsFilmingFace) return FilmLayer.Press(key, held, focused);
        if (key == Key.Escape && held == ModifierKeys.None && Escape(box, typing)) return true;
        if (typing && key == Key.Enter && held == ModifierKeys.None && box is { AcceptsReturn: false } && box != SymbolFind) { Commit(box); box.SelectAll(); return true; }
        if (focused == Movement && Movement.Press(key, held)) return true;
        if (focused == Transcript && _vm.PressWord(key, held)) { ShowWord(); return true; }
        if (!typing && Keeps(focused, key, held)) return false;
        // Undo belongs to the box while there is something typed to undo; then it is the video's.
        bool own = typing && !(held == ModifierKeys.Control && (key == Key.Z && box is { CanUndo: false } || key == Key.Y && box is { CanRedo: false }));
        if (!own || !StudioActions.BelongsToText(key, held)) Commit(box);
        return _vm.Press(key, held, own);
    }

    private bool Escape(TextBox? box, bool typing)
    {
        if (Symbols.IsOpen) { Symbols.IsOpen = false; return true; }
        if (_card is not null && _cardMoved) { DropCard(false); return true; }
        if (Timeline.IsDragging) { Timeline.Cancel(); return true; }
        if (Preview.IsDragging) { Preview.Cancel(); return true; }
        if (Movement.IsDragging) { Movement.Cancel(); return true; }
        if (typing) { Commit(box); Timeline.Focus(); return true; }
        if (_vm.SelectedWords is not null) { _vm.ClearWords(); return true; }
        if (_vm.HasSelected) { _vm.Select(null); return true; }
        return false;
    }

    /// <summary>Keys that a control uses itself: the arrows in a list, Space on a button, everything in a menu.</summary>
    private static bool Keeps(object? focused, Key key, ModifierKeys held) => focused switch
    {
        MenuBase or MenuItem => true,
        ComboBox or ComboBoxItem => (held & ModifierKeys.Control) == 0 && key is not (>= Key.F1 and <= Key.F24),
        ListBoxItem or ListBox => (held & (ModifierKeys.Control | ModifierKeys.Alt)) == 0 && key is Key.Up or Key.Down or Key.Left or Key.Right or Key.Home or Key.End or Key.Prior or Key.Next,
        RadioButton => held == ModifierKeys.None && key is Key.Up or Key.Down or Key.Left or Key.Right or Key.Space,
        ButtonBase => held == ModifierKeys.None && key is Key.Space or Key.Enter,
        _ => false,
    };

    // ------------------------------------------------------------------ the storyboard

    private SceneCard? _card;
    private Point _cardFrom;
    private bool _cardMoved;
    private int _cardTo;

    private static T? Of<T>(object? source) where T : class
    {
        for (var at = source as DependencyObject; at is not null; at = at is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at))
            if (at is FrameworkElement { DataContext: T found }) return found;
        return null;
    }

    private void Storyboard_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // From the keys and from a screen reader; the mouse is taken care of below.
        if (Storyboard.SelectedItem is SceneCard { Number: > 0 } card && card.Number != _vm.Scene_ && !card.IsChosen) _vm.SelectScene(card.Number);
    }

    private void Storyboard_Down(object sender, MouseButtonEventArgs e)
    {
        if (Of<SceneCard>(e.OriginalSource) is not { } card) return;
        e.Handled = true;
        (Storyboard.ItemContainerGenerator.ContainerFromItem(card) as ListBoxItem)?.Focus();
        if (card.Number > 0) _vm.SelectScene(card.Number); else if (_vm.Laid is { } t && card.Place < t.Starts.Count) _vm.JumpInto(t.Starts[card.Place]);
        if (e.ClickCount == 2) { OpenCard(card); return; }
        if (card.Number == 0) return;
        (_card, _cardFrom, _cardMoved) = (card, e.GetPosition(Storyboard), false);
        Storyboard.CaptureMouse();
    }

    /// <summary>A double-click opens a scene: its own fields, ready to be typed in.</summary>
    private void OpenCard(SceneCard card)
    {
        if (card.Number == 0) return;
        _vm.Side = StudioSide.Scene;
        Dispatcher.BeginInvoke(() => { TitleBox.Focus(); TitleBox.SelectAll(); });
    }

    private void Storyboard_Move(object sender, MouseEventArgs e)
    {
        if (_card is null) return;
        var at = e.GetPosition(Storyboard);
        if (!_cardMoved && (at - _cardFrom).Length < 6) return;
        ShowDrop(at);
    }

    /// <summary>Shows where the scene would go if it were let go here.</summary>
    internal void ShowDrop(Point at)
    {
        _cardMoved = true;
        var places = new List<Rect>();
        for (int i = 0; i < Storyboard.Items.Count; i++)
            if (Storyboard.ItemContainerGenerator.ContainerFromIndex(i) is FrameworkElement card) places.Add(card.TransformToAncestor(Storyboard).TransformBounds(new Rect(card.RenderSize)));
        var (place, line) = Storyboards.Drop(places, at);
        _cardTo = place;
        Canvas.SetLeft(DropLine, line.Left);
        Canvas.SetTop(DropLine, line.Top);
        (DropLine.Width, DropLine.Height, DropLine.Visibility) = (line.Width, line.Height, Visibility.Visible);
        Cursor = Cursors.SizeAll;
    }

    private void Storyboard_Up(object sender, MouseButtonEventArgs e) => DropCard(true);
    private void Storyboard_Lost(object sender, MouseEventArgs e) { if (_card is not null) DropCard(false); }

    internal void TakeCard(SceneCard card) => _card = card;

    /// <summary>Lets the dragged scene go: with <paramref name="move"/> it is put where the line is.</summary>
    internal void DropCard(bool move)
    {
        var (card, moved, to) = (_card, _cardMoved, _cardTo);
        (_card, _cardMoved, Cursor) = (null, false, null);
        DropLine.Visibility = Visibility.Collapsed;
        if (Storyboard.IsMouseCaptured) Storyboard.ReleaseMouseCapture();
        if (!move || !moved || card is null) return;
        // The place among all cards becomes a number of the file: cards that ClickTrail adds have none.
        int before = _vm.Cards.Take(to).Count(c => c.Number > 0 && c != card);
        _vm.MoveScene(card.Number, before + 1);
    }

    // ------------------------------------------------------------------ the words

    private TranscriptWord? _wordFrom;
    private bool _selecting, _wordMoved;

    private TranscriptWord? WordAt(Point at) => Of<TranscriptWord>(Transcript.InputHitTest(at));

    private void Words_Down(object sender, MouseButtonEventArgs e)
    {
        if (WordAt(e.GetPosition(Transcript)) is not { } word) { if (Of<TranscriptScene>(e.OriginalSource) is not null) _vm.ClearWords(); return; }
        e.Handled = true;
        Transcript.Focus();
        // With Shift the selection goes on to here.
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) && _vm.SelectedWords is { } now && now.Scene == word.Scene && _vm.Transcript.FirstOrDefault(t => t.Number == now.Scene)?.Words.ElementAtOrDefault(now.First) is { } first) { _vm.SelectWords(first, word); return; }
        (_wordFrom, _wordMoved, _selecting) = (word, false, true);
        Transcript.CaptureMouse();
    }

    private void Words_Move(object sender, MouseEventArgs e)
    {
        if (_wordFrom is not { } from || WordAt(e.GetPosition(Transcript)) is not { } word || word == from && !_wordMoved) return;
        _wordMoved = true;
        _vm.SelectWords(from, word);
    }

    private void Words_Up(object sender, MouseButtonEventArgs e)
    {
        if (_wordFrom is not { } from) return;
        bool moved = _wordMoved;
        Transcript.ReleaseMouseCapture();
        if (moved) return;
        _vm.SelectWords(from, from);
        _vm.JumpInto(from.Start);
    }

    private void Words_Lost(object sender, MouseEventArgs e) => (_wordFrom, _wordMoved, _selecting) = (null, false, false);

    /// <summary>The keyboard comes to the words: it begins at the one that is heard now. A click chooses its own.</summary>
    private void Words_Focus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (e.NewFocus != Transcript || Mouse.LeftButton == MouseButtonState.Pressed) return;
        _vm.StartWords();
        ShowWord();
    }

    /// <summary>Moves the list to the word the keys are on.</summary>
    private void ShowWord()
    {
        if (_vm.WordScene is not { } scene || _vm.SelectedWords is not { } words) return;
        Transcript.ScrollIntoView(scene);
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () =>
        {
            if (Transcript.ItemContainerGenerator.ContainerFromItem(scene) is FrameworkElement row && Below(row, scene.Words.ElementAtOrDefault(words.First)) is { } word) word.BringIntoView();
        });
    }

    private static FrameworkElement? Below(DependencyObject o, object? data)
    {
        if (data is null) return null;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++)
        {
            var child = VisualTreeHelper.GetChild(o, i);
            if (child is FrameworkElement f && f.DataContext == data) return f;
            if (Below(child, data) is { } found) return found;
        }
        return null;
    }

    private void TidyTake_Click(object sender, RoutedEventArgs e) => _vm.TakeTidied();
    private void TidyClose_Click(object sender, RoutedEventArgs e) => _vm.ForgetTidied();

    // ------------------------------------------------------------------ rows of the lists

    private static T Row<T>(object sender) where T : class => (T)((FrameworkElement)sender).DataContext;

    private void Finding_Click(object sender, RoutedEventArgs e) => _vm.GoTo(Row<StudioFinding>(sender));
    private void Edit_Click(object sender, RoutedEventArgs e) => _vm.GoToEdit(Row<HistoryRow>(sender));
    private void Version_Click(object sender, RoutedEventArgs e) => _vm.BringBack(Row<VersionRow>(sender));
    private void RenderPlay_Click(object sender, RoutedEventArgs e) => _vm.PlayRender(Row<RenderRow>(sender));
    private void RenderShow_Click(object sender, RoutedEventArgs e) => _vm.ShowRender(Row<RenderRow>(sender));
    private void RenderAgain_Click(object sender, RoutedEventArgs e) => _vm.RenderAgain(Row<RenderRow>(sender));
    private void RenderAnyway_Click(object sender, RoutedEventArgs e) => _vm.SaveAnyway(Row<RenderRow>(sender));
    private void RenderSooner_Click(object sender, RoutedEventArgs e) => _vm.RenderSooner(Row<RenderRow>(sender));
    private void RenderStop_Click(object sender, RoutedEventArgs e) => _vm.StopRender(Row<RenderRow>(sender));
    private void ClearRenders_Click(object sender, RoutedEventArgs e) => _vm.ClearRenders();
    private void ShowRenders_Click(object sender, RoutedEventArgs e) => _vm.Tab = StudioTab.Renders;
    private void Take_Click(object sender, RoutedEventArgs e) => _vm.UseTake(Row<TakeRow>(sender));
    private void SettingClear_Click(object sender, RoutedEventArgs e) => Row<SettingRow>(sender).Clear();
    private void SettingBrowse_Click(object sender, RoutedEventArgs e) => Row<SettingRow>(sender).Browse();
    private void KeepMine_Click(object sender, RoutedEventArgs e) => _vm.Settle(true);
    private void TakeOther_Click(object sender, RoutedEventArgs e) => _vm.Settle(false);
    private void Entry_Click(object sender, RoutedEventArgs e) => _vm.OpenEntry(Row<StartEntry>(sender));
    private void Forget_Click(object sender, RoutedEventArgs e) => _vm.ForgetEntry(Row<StartEntry>(sender));
    private void Template_Click(object sender, RoutedEventArgs e) => _vm.NewFrom(Row<ClickTrail.Core.Video.VideoTemplate>(sender));
    private void Microphone_Opened(object? sender, EventArgs e) => _vm.ReadMicrophones();

    /// <summary>
    /// What was chosen in a box whose entries change while it is shown. Its binding only shows: written both ways, the box
    /// would say "nothing" each time its entries are replaced, and stay blank.
    /// </summary>
    private void Choice_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (sender == PartBox && PartBox.SelectedItem is SettingsPart part) _vm.Part = part;
        else if (sender == GraphBox && GraphBox.SelectedItem is ClickTrail.Core.Video.MotionValue value) _vm.Graphed = value;
        else if (sender == MicrophoneBox && MicrophoneBox.SelectedItem is string name) _vm.Microphone = name;
    }

    private void Gallery_Click(object sender, RoutedEventArgs e)
    {
        var scene = Row<GalleryScene>(sender);
        // On the start page it begins a new video.
        if (_vm.IsOpen || _vm.New()) _vm.AddScene(scene);
    }

    /// <summary>A toggle shows what is true, also when a click changed nothing (the tool that was chosen already).</summary>
    private void Toggle_Click(object sender, RoutedEventArgs e) => BindingOperations.GetBindingExpression((DependencyObject)sender, ToggleButton.IsCheckedProperty)?.UpdateTarget();

    // ------------------------------------------------------------------ the scroll bars of the timeline

    private void Timeline_ViewChanged(object? sender, EventArgs e)
    {
        if (TimelineAlong is null || TimelineDown is null) return;
        _scrolling = true;
        (TimelineAlong.Maximum, TimelineAlong.ViewportSize, TimelineAlong.LargeChange, TimelineAlong.SmallChange) = (Timeline.LeftMost, Timeline.Seen, Timeline.Seen * 0.9, Timeline.Seen * 0.1);
        TimelineAlong.Value = Timeline.Left;
        TimelineAlong.IsEnabled = Timeline.LeftMost > 0;
        (TimelineDown.Maximum, TimelineDown.ViewportSize, TimelineDown.LargeChange, TimelineDown.SmallChange) = (Timeline.TopMost, Math.Max(1, Timeline.ActualHeight), Math.Max(20, Timeline.ActualHeight * 0.8), 22);
        TimelineDown.Value = Timeline.Top;
        TimelineDown.Visibility = Timeline.TopMost > 0 ? Visibility.Visible : Visibility.Collapsed;
        _scrolling = false;
    }

    private void TimelineAlong_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e) { if (!_scrolling) Timeline.Left = e.NewValue; }
    private void TimelineDown_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e) { if (!_scrolling) Timeline.Top = e.NewValue; }

    // ------------------------------------------------------------------ signs

    private static bool IsFormula(TextBox box) => box.DataContext is SettingRow { Name: "tex" or "formula" or "math" };
    private bool TakesSymbols(TextBox box) => box == TitleBox || box == WordsBox || box == ChapterBox || box == NoteBox || box == TextBoxOfScene || box.DataContext is SettingRow;

    /// <summary>The box a sign goes into: the one that was typed in last, when it is still there.</summary>
    private TextBox SymbolBox => _typed is { IsVisible: true } box ? box : _vm.Side == StudioSide.Text ? TextBoxOfScene : WordsBox;

    internal void ShowSymbols()
    {
        if (_vm.Side == StudioSide.Settings && _typed is not { IsVisible: true }) _vm.Side = StudioSide.Scene;
        var box = SymbolBox;
        Symbols.PlacementTarget = box;
        SymbolAsFormula.IsChecked = IsFormula(box) || box == TextBoxOfScene && _vm.SceneKind == ClickTrail.Core.Video.SceneKind.Math;
        SymbolFind.Text = "";
        Symbols.IsOpen = true;
        Dispatcher.BeginInvoke(() => SymbolFind.Focus());
    }

    private void SymbolFind_TextChanged(object sender, TextChangedEventArgs e) => SymbolGroups.ItemsSource = SymbolList.Find(SymbolFind.Text).GroupBy(s => s.Group).ToList();

    private void SymbolFind_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || SymbolList.Find(SymbolFind.Text).FirstOrDefault() is not { } first) return;
        PutSymbol(first);
        Symbols.IsOpen = false;
        e.Handled = true;
    }

    private void Symbol_Click(object sender, RoutedEventArgs e) => PutSymbol(Row<PickedSymbol>(sender));
    private void Symbols_Closed(object? sender, EventArgs e) => SymbolBox.Focus();

    /// <summary>Puts a sign where the cursor is, in place of what is selected there.</summary>
    internal void PutSymbol(PickedSymbol symbol)
    {
        var box = SymbolBox;
        bool formula = SymbolAsFormula.IsChecked == true;
        // In the file's own text a backslash is written twice.
        if (formula && box == TextBoxOfScene) symbol = symbol with { Name = "\\" + symbol.Name };
        int at = box.SelectionStart;
        string rest = box.Text.Remove(at, box.SelectionLength), made = StudioViewModel.InsertSymbol(rest, at, symbol, formula);
        box.Text = made;
        box.CaretIndex = at + made.Length - rest.Length;
        Commit(box);
    }

    // ------------------------------------------------------------------ files dropped on it

    private static string? Dropped(DragEventArgs e) => e.Data.GetData(DataFormats.FileDrop) is string[] { Length: 1 } files && Path.GetExtension(files[0]).ToLowerInvariant() is ".json" or ".txt" or ".md" or ".mp4" ? files[0] : null;

    protected override void OnDragOver(DragEventArgs e)
    {
        base.OnDragOver(e);
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        e.Effects = Dropped(e) is null ? DragDropEffects.None : DragDropEffects.Copy;
        e.Handled = true;
    }

    protected override void OnDrop(DragEventArgs e)
    {
        base.OnDrop(e);
        if (Dropped(e) is { } file) { Open(file); e.Handled = true; }
    }

    /// <summary>Opens a composition, or makes a first draft from a script or a video.</summary>
    public void Open(string file)
    {
        Commit();
        if (Path.GetExtension(file).Equals(".json", StringComparison.OrdinalIgnoreCase)) _vm.OpenFile(file);
        else if (Path.GetExtension(file).Equals(".mp4", StringComparison.OrdinalIgnoreCase)) _vm.OpenVideo(file);
        else _vm.FromScript(file);
    }
}
