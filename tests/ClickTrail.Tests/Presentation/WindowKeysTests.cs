using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ClickTrail.Core.Settings;
using ClickTrail.Core.Storage;
using ClickTrail.Presentation.Services;
using ClickTrail.Presentation.Studio;
using ClickTrail.Presentation.ViewModels;
using ClickTrail.Presentation.Views;
using Xunit;

namespace ClickTrail.Tests.Presentation;

/// <summary>Keys inside ClickTrail's windows: one list of commands for each window, and keys the user can change.</summary>
public class WindowKeysTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly InMemorySettingsService _settings = new();

    public void Dispose() => _dir.Dispose();

    private RecorderViewModel Recorder(FakeRecordingService? recording = null, FakeDialogs? dialogs = null) => new(recording ?? new FakeRecordingService(), _settings, new FakeExporter(),
        new FileRecordingStore(_dir.Path), new FakeCapture(), new FakeCommentUi(), new FakeMessages(), new FakeFiles(), dialogs ?? new FakeDialogs(), new NullShell(), new FakeClock(), new FakeOverlay(), new FakeEditor());

    private static Dictionary<string, string> Chosen(params (string Command, string Keys)[] keys) => keys.ToDictionary(k => k.Command, k => k.Keys);
    private static KeyMap MainKeys(params (string, string)[] own) => new(KeyMap.Main, MainActions.All, Chosen(own));

    [Fact]
    public void Pressed_keys_are_written_one_way()
    {
        const ModifierKeys ctrl = ModifierKeys.Control, alt = ModifierKeys.Alt, shift = ModifierKeys.Shift, none = ModifierKeys.None;
        Assert.Equal("Ctrl+Shift+S", KeyText.Of(Key.S, shift | ctrl));
        Assert.Equal("Ctrl+Alt+Shift+F5", KeyText.Of(Key.F5, shift | alt | ctrl));
        Assert.Equal("PageUp", KeyText.Of(Key.PageUp, none));
        Assert.Equal("Enter", KeyText.Of(Key.Enter, none));
        Assert.Equal("Ctrl+3", KeyText.Of(Key.NumPad3, ctrl));
        Assert.Equal("Ctrl+Plus", KeyText.Of(Key.Add, ctrl));
        Assert.Equal("Ctrl+OemQuestion", KeyText.Of(Key.Oem2, ctrl));
        Assert.Equal("Win+E", KeyText.Of(Key.E, ModifierKeys.Windows));
        Assert.Null(KeyText.Of(Key.LeftCtrl, ctrl));
        Assert.Null(KeyText.Of(Key.LWin, ModifierKeys.Windows));
        // What the settings file can hold.
        Assert.Equal("Ctrl+Shift+OemQuestion", KeyText.Normal(" shift + ctrl + / "));
        Assert.Equal("Ctrl+Plus", KeyText.Normal("Ctrl++"));
        Assert.Equal("Ctrl+Minus", KeyText.Normal("control+-"));
        Assert.Equal("Alt+PageDown", KeyText.Normal("alt+page down"));
        Assert.Equal("Ctrl+7", KeyText.Normal("Ctrl+7"));
        Assert.Equal("F2", KeyText.Normal("f2"));
        foreach (var no in new[] { "", "Ctrl", "Ctrl+", "Ctrl+A+B", "Ctrl+Nonsense", "Ctrl+65", "+", null }) Assert.Null(KeyText.Normal(no));
        // Every usual key is written the way it is read.
        foreach (var action in MainActions.All.Concat(StudioActions.All)) foreach (var way in action.Ways) Assert.Equal(way, KeyText.Normal(way));
    }

    [Fact]
    public void Keys_are_shown_with_the_signs_people_know()
    {
        Assert.Equal("Ctrl+/", KeyText.Shown("Ctrl+OemQuestion", here: false));
        Assert.Equal("Ctrl+,", KeyText.Shown("Ctrl+OemComma", here: false));
        Assert.Equal(", (comma) or . (full stop)", KeyText.Shown("OemComma or OemPeriod", here: false));
        Assert.Equal("Ctrl++ or Ctrl+-", KeyText.Shown("Ctrl+Plus or Ctrl+Minus"));
        Assert.Equal("Alt+Page Down", KeyText.Shown("Alt+PageDown"));
        Assert.Equal("Esc", KeyText.Shown("Escape"));
        Assert.Equal("", KeyText.Shown(""));
        // On this keyboard, whichever it is, every one of these keys has something to show.
        Assert.DoesNotContain("Oem", KeyText.Shown("Ctrl+OemQuestion or Ctrl+OemComma or Ctrl+OemTilde or OemPipe or OemQuotes"), StringComparison.Ordinal);
    }

    [Fact]
    public void Keys_that_are_needed_elsewhere_are_refused_with_the_reason()
    {
        foreach (var no in new[] { "Win+E", "Escape", "Ctrl+Tab", "Enter", "Shift+Back", "Alt+F4", "Alt+Space", "F10", "Ctrl+C", "Ctrl+V", "Ctrl+X", "Ctrl+A" })
            foreach (var letters in new[] { true, false }) Assert.False(string.IsNullOrEmpty(KeyText.Problem(no, letters)), no);
        foreach (var yes in new[] { "Ctrl+B", "Alt+Q", "F2", "Shift+F3", "Ctrl+Enter", "Ctrl+Shift+C", "Ctrl+Back" })
            foreach (var letters in new[] { true, false }) Assert.Null(KeyText.Problem(yes, letters));
        // In the video editor letters are keys of their own outside the text boxes; in the main window they are typed.
        Assert.Null(KeyText.Problem("B", letters: true));
        Assert.Contains("Hold Ctrl or Alt", KeyText.Problem("B", letters: false), StringComparison.Ordinal);
        // No usual key breaks the rules, except those that stay as they are.
        Assert.All(MainActions.All.Where(a => !a.Stays), a => Assert.All(a.Ways, w => Assert.Null(KeyText.Problem(w, false))));
        Assert.All(StudioActions.All.Where(a => !a.Stays), a => Assert.All(a.Ways, w => Assert.Null(KeyText.Problem(w, true))));
    }

    [Fact]
    public void Chosen_keys_take_the_place_of_the_usual_ones_and_never_mean_two_things()
    {
        var map = MainKeys(("main.save", "ctrl+b"), ("main.find", ""), ("main.tour", "F2 or Ctrl+Alt+T"), ("editor.save", "Ctrl+J"));
        Assert.Equal("save", map.For(Key.B, ModifierKeys.Control)!.Id);
        Assert.Null(map.For(Key.S, ModifierKeys.Control));
        Assert.Null(map.For(Key.F, ModifierKeys.Control));
        Assert.Equal("tour", map.For(Key.F2, ModifierKeys.None)!.Id);
        Assert.Equal("tour", map.For(Key.T, ModifierKeys.Control | ModifierKeys.Alt)!.Id);
        Assert.Equal(("Ctrl+B", "", "F2 or Ctrl+Alt+T", "Ctrl+O"), (map["save"], map["find"], map["tour"], map["open"]));
        Assert.True(map.IsOwn("save") && map.IsOwn("find") && !map.IsOwn("open"));
        // The keys of another command: its usual ones give way. The same keys twice: the first command gets them.
        var taken = MainKeys(("main.names", "Ctrl+O"), ("main.about", "Ctrl+O"));
        Assert.Equal("names", taken.For(Key.O, ModifierKeys.Control)!.Id);
        Assert.Equal("", taken["open"] + taken["about"]);
        // Undo stays, nonsense is passed over, and so are keys that cannot be used.
        var odd = MainKeys(("main.undo", "Ctrl+J"), ("main.save", "Ctrl+Z"), ("main.copy", "no keys at all"), ("main.open", "Ctrl+C"), ("main.nothing", "F4"));
        Assert.Equal("undo", odd.For(Key.Z, ModifierKeys.Control)!.Id);
        Assert.Null(odd.For(Key.J, ModifierKeys.Control));
        Assert.Equal(("", "Ctrl+Shift+C", "Ctrl+O"), (odd["save"], odd["copy"], odd["open"]));
        Assert.Null(odd.For(Key.F4, ModifierKeys.None));
        Assert.Equal("Ctrl+S", new KeyMap(KeyMap.Main, MainActions.All)["save"]);
    }

    [Fact]
    public void Only_what_differs_from_the_usual_keys_is_kept()
    {
        var own = MainKeys(("editor.split", "X")).With("save", "Ctrl+B");
        Assert.Equal(Chosen(("editor.split", "X"), ("main.save", "Ctrl+B")), own);
        // Back to the usual keys: nothing is left of it, and the other window's keys stay.
        var map = new KeyMap(KeyMap.Main, MainActions.All, own);
        Assert.Equal(Chosen(("editor.split", "X")), map.With("save", "Ctrl+S"));
        Assert.Equal(Chosen(("editor.split", "X")), map.Usual("save"));
        Assert.Equal(Chosen(("editor.split", "X")), map.AllUsual());
        // Keys of another command are taken from it.
        own = MainKeys().With("names", "Ctrl+O");
        Assert.Equal(Chosen(("main.names", "Ctrl+O"), ("main.open", "")), own);
        // The usual keys come back to the command they belong to, and the other one, which usually has none, is as before.
        Assert.Empty(new KeyMap(KeyMap.Main, MainActions.All, own).Usual("open"));
        Assert.True(KeyMap.Same(null, Chosen()));
        Assert.True(KeyMap.Same(Chosen(("a", "b")), Chosen(("a", "b"))));
        Assert.False(KeyMap.Same(Chosen(("a", "b")), Chosen(("a", "c"))));
    }

    [Fact]
    public void The_main_window_follows_the_chosen_keys_at_once()
    {
        var before = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(null);
        try
        {
            var dialogs = new FakeDialogs();
            var vm = Recorder(dialogs: dialogs);
            int asked = 0;
            var raised = new List<string?>();
            vm.PaletteRequested += (_, _) => asked++;
            vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
            Assert.True(vm.Press(Key.K, ModifierKeys.Control));
            Assert.Equal(1, asked);
            // Keys of a command that cannot run now go on to the window, as do keys that mean nothing.
            Assert.False(vm.Press(Key.S, ModifierKeys.Control));
            Assert.False(vm.Press(Key.B, ModifierKeys.Control));

            Assert.Empty(_settings.TryUpdate(_settings.Current with { Keys = Chosen(("main.palette", "Ctrl+B"), ("main.start", "F2")) }));
            Assert.Contains("Keys", raised);
            Assert.Contains("PrimaryShortcut", raised);
            Assert.Equal(("Ctrl+B", "F2"), (vm.Keys["palette"], vm.PrimaryShortcut));
            Assert.False(vm.Press(Key.K, ModifierKeys.Control));
            Assert.True(vm.Press(Key.B, ModifierKeys.Control));
            Assert.Equal(2, asked);
            Assert.Equal("F2", vm.PaletteEntries().Single(e => e.Title == "Start recording").Keys);
            Assert.Contains("Press Ctrl+B any time", Tour.With(vm.Keys)[^1].Text, StringComparison.Ordinal);
            Assert.Contains("(F2)", Tour.With(vm.Keys)[1].Text, StringComparison.Ordinal);
            // Other settings do not make the keys again.
            raised.Clear();
            Assert.Empty(_settings.TryUpdate(_settings.Current with { JpegQuality = 80 }));
            Assert.DoesNotContain("Keys", raised);
        }
        finally { SynchronizationContext.SetSynchronizationContext(before); }
    }

    [Fact]
    public void A_command_gets_new_keys_by_pressing_them()
    {
        using var page = new KeysViewModel(_settings, KeyMap.Main, columns: 2);
        KeyRow Row(string id) => page.Rows.First(r => r.Id == id);
        // Without a command that waits, keys are the window's.
        Assert.False(page.Press(Key.B, ModifierKeys.Control));
        Row("save").ChangeCommand.Execute();
        Assert.True(page.IsListening && Row("save").IsListening);
        Assert.Equal("Press the keys…", Row("save").Shown);
        Assert.True(page.Press(Key.LeftCtrl, ModifierKeys.Control));
        Assert.True(page.IsListening);
        // Keys that cannot be used: it says why and goes on waiting.
        Assert.True(page.Press(Key.B, ModifierKeys.None));
        Assert.Contains("Hold Ctrl or Alt", page.Said, StringComparison.Ordinal);
        Assert.True(page.Press(Key.Z, ModifierKeys.Control));
        Assert.Contains("always means", page.Said, StringComparison.Ordinal);
        Assert.True(page.IsListening);
        Assert.True(page.Press(Key.B, ModifierKeys.Control));
        Assert.False(page.IsListening);
        Assert.Equal("Save as: Ctrl+B.", page.Said);
        Assert.Equal(("Ctrl+B", true), (Row("save").Keys, Row("save").IsOwn));
        Assert.Equal("Ctrl+B", _settings.Current.Keys["main.save"]);
        Assert.True(page.HasOwn);

        // Keys of another command have to be pressed twice.
        Row("save").ChangeCommand.Execute();
        Assert.True(page.Press(Key.O, ModifierKeys.Control));
        Assert.Contains("Open a project", page.Said, StringComparison.Ordinal);
        Assert.Equal("Ctrl+B", Row("save").Keys);
        Assert.True(page.Press(Key.O, ModifierKeys.Control));
        Assert.Equal(("Ctrl+O", ""), (Row("save").Keys, Row("open").Keys));
        Assert.Equal("none", Row("open").Shown);
        Assert.Contains("has no keys now", page.Said, StringComparison.Ordinal);

        // Esc and a click somewhere else leave them; Backspace takes them away.
        Row("save").ChangeCommand.Execute();
        Assert.True(page.Press(Key.Escape, ModifierKeys.None));
        Assert.Equal(("Ctrl+O", false), (Row("save").Keys, page.IsListening));
        Row("save").ChangeCommand.Execute();
        page.StopListening();
        Assert.False(Row("save").IsListening);
        Row("find").ChangeCommand.Execute();
        Assert.True(page.Press(Key.Back, ModifierKeys.None));
        Assert.Equal(("", ""), (Row("find").Keys, _settings.Current.Keys["main.find"]));
        // A command whose keys were taken away stays in the list, so that it can get them back.
        Assert.Contains(page.Columns.SelectMany(c => c).SelectMany(g => g.Rows), r => r.Id == "find" && r.IsOwn && r.IsEmpty);

        // One command, then all of them, back to the usual keys.
        Row("open").UsualCommand.Execute();
        Assert.Equal(("", "Ctrl+O"), (Row("save").Keys, Row("open").Keys));
        page.AllUsualCommand.Execute();
        Assert.Empty(_settings.Current.Keys);
        Assert.Equal(("Ctrl+S", "Ctrl+F", false), (Row("save").Keys, Row("find").Keys, page.HasOwn));
        // What belongs to every program cannot be changed.
        Row("undo").ChangeCommand.Execute();
        Assert.False(page.IsListening);
    }

    [Fact]
    public void Keys_that_work_from_any_program_are_changed_on_the_same_page()
    {
        using var page = new KeysViewModel(_settings, KeyMap.Main, columns: 2);
        KeyRow Row(string id) => page.Rows.First(r => r.Id == id && r.FromAnyProgram);
        Assert.Equal(new[] { "Ctrl+Alt+Num 5", "Ctrl+Print Screen", "Alt+Page Up" }, new[] { "Ctrl+Alt+NumPad5", "Ctrl+PrintScreen", "Alt+PageUp" }.Select(k => KeyText.Shown(k)));
        Assert.Equal("Ctrl+Alt+F9", Row("startOrResume").Keys);
        Assert.False(Row("startOrResume").IsTaken);
        Row("startOrResume").ChangeCommand.Execute();
        Assert.True(page.Press(Key.R, ModifierKeys.None));
        Assert.Contains("other programs need the rest", page.Said, StringComparison.Ordinal);
        Assert.True(page.Press(Key.F10, ModifierKeys.Control | ModifierKeys.Alt));
        Assert.Contains("is used for “Pause”", page.Said, StringComparison.Ordinal);
        Assert.True(page.Press(Key.Back, ModifierKeys.None));
        Assert.Contains("Settings, Recording", page.Said, StringComparison.Ordinal);
        // Keys every program uses for something else need a second press.
        Assert.True(page.Press(Key.C, ModifierKeys.Control));
        Assert.Contains("once more", page.Said, StringComparison.Ordinal);
        Assert.True(page.IsListening);
        Assert.True(page.Press(Key.R, ModifierKeys.Control | ModifierKeys.Shift));
        Assert.Equal("Ctrl+Shift+R", _settings.Current.Recording!.Shortcuts.StartOrResume);
        Assert.Equal(("Ctrl+Shift+R", true), (Row("startOrResume").Keys, Row("startOrResume").IsOwn));
        Row("startOrResume").UsualCommand.Execute();
        Assert.Equal(GlobalShortcuts.Defaults, _settings.Current.Recording!.Shortcuts);
        // The page starts with the user's own keys, not with the usual ones.
        Assert.Empty(_settings.TryUpdate(_settings.Current with { Recording = _settings.Current.Recording! with { Shortcuts = GlobalShortcuts.Defaults with { Stop = "Ctrl+Alt+Q" } } }));
        using var again = new KeysViewModel(_settings, KeyMap.Main, columns: 2);
        Assert.Contains(again.Columns.SelectMany(c => c).Single(g => g.Name == "From any program").Rows, r => r.Keys == "Ctrl+Alt+Q" && r.IsOwn);
        again.AllUsualCommand.Execute();
        Assert.Equal(GlobalShortcuts.Defaults, _settings.Current.Recording!.Shortcuts);
    }

    [Fact]
    public void Keys_that_another_program_has_already_are_told()
    {
        var container = new Prism.DryIoc.DryIocContainerExtension();
        ClickTrail.Presentation.PresentationRegistrations.Register(container, Path.Combine(_dir.Path, "sessions"), Path.Combine(_dir.Path, "settings.json"));
        // The window that asks the system for the keys and the page that shows them share one list.
        var taken = (TakenKeys)container.Resolve(typeof(TakenKeys));
        using var page = ((ShortcutsViewModel)container.Resolve(typeof(ShortcutsViewModel))).Keys;
        KeyRow Row(string id) => page.Rows.First(r => r.Id == id && r.FromAnyProgram);
        Assert.DoesNotContain(page.Rows, r => r.IsTaken);
        taken.Set(new[] { "Ctrl+Alt+F10" });
        Assert.Equal(new[] { "pause" }, page.Rows.Where(r => r.IsTaken).Select(r => r.Id));
        Assert.Equal("Pause: Ctrl+Alt+F10. Another program uses these keys. Change", Row("pause").Spoken);
        // Other keys are chosen, and the system gives them.
        Row("pause").ChangeCommand.Execute();
        Assert.True(page.Press(Key.F7, ModifierKeys.Control | ModifierKeys.Alt));
        Assert.Equal(("Ctrl+Alt+F7", false), (Row("pause").Keys, Row("pause").IsTaken));
        taken.Set(Array.Empty<string>());
        Assert.DoesNotContain(page.Rows, r => r.IsTaken);
    }

    [Fact]
    public void Menus_and_tips_leave_out_a_key_that_another_program_has()
    {
        var taken = new TakenKeys();
        var vm = new RecorderViewModel(new FakeRecordingService(), _settings, new FakeExporter(), new FileRecordingStore(_dir.Path), new FakeCapture(), new FakeCommentUi(), new FakeMessages(), new FakeFiles(),
            new FakeDialogs(), new NullShell(), new FakeClock(), new FakeOverlay(), new FakeEditor(), taken: taken);
        Assert.Equal(GlobalShortcuts.Defaults, vm.WorkingShortcuts);
        taken.Set(new[] { "Ctrl+Alt+F10", "Ctrl+Alt+F8" });
        Assert.Equal(GlobalShortcuts.Defaults with { Pause = "", CaptureNow = "" }, vm.WorkingShortcuts);
        Assert.Equal("", vm.PaletteEntries().First(e => e.Title == MainActions.All.First(a => a.Id == "shot").Title).Keys);
        Assert.Empty(_settings.TryUpdate(_settings.Current with { Recording = RecordingOptions.Defaults with { GlobalHotkeys = false } }));
        Assert.Null(vm.WorkingShortcuts);
    }

    [Fact]
    public void The_page_finds_commands_and_shows_those_without_keys_when_asked()
    {
        using var page = new KeysViewModel(_settings, KeyMap.Main, columns: 2);
        IReadOnlyList<KeyRow> Shown() => page.Columns.SelectMany(c => c).SelectMany(g => g.Rows).ToList();
        Assert.Equal(2, page.Columns.Count);
        Assert.DoesNotContain(Shown(), r => r.Title == "Guide statistics");
        Assert.Contains(Shown(), r => r.Title == "Apply the changes" && r.IsFixed);
        page.ShowsAll = true;
        Assert.Contains(Shown(), r => r.Title == "Guide statistics" && r.IsEmpty);
        page.ShowsAll = false;
        page.Find = "guide stat";
        Assert.Equal("Guide statistics", Assert.Single(Shown()).Title);
        page.Find = "ctrl+shift+c";
        Assert.Equal("Copy the whole guide", Assert.Single(Shown()).Title);
        page.Find = "nothing like this";
        Assert.False(page.HasFound);
        page.Find = "statistics";
        Shown()[0].ChangeCommand.Execute();
        Assert.True(page.Press(Key.F3, ModifierKeys.None));
        page.Find = "";
        // It has keys now, so it is in the list.
        Assert.Contains(Shown(), r => r.Title == "Guide statistics" && r.Keys == "F3");
        // Each heading once, none empty.
        var groups = page.Columns.SelectMany(c => c).ToList();
        Assert.Equal(groups.Count, groups.Select(g => g.Name).Distinct().Count());
        Assert.All(groups, g => Assert.NotEmpty(g.Rows));
    }

    [Fact]
    public void The_editor_has_its_own_keys_and_single_letters_are_allowed_there() => StudioDesk.Run(async d =>
    {
        await d.OpenAsync(StudioViewModelTests.Lesson);
        using var page = new KeysViewModel(_settings, KeyMap.Editor, columns: 3);
        page.Rows.First(r => r.Id == "split").ChangeCommand.Execute();
        Assert.True(page.Press(Key.X, ModifierKeys.None));
        Assert.Equal("X", _settings.Current.Keys["editor.split"]);
        var map = new KeyMap(KeyMap.Editor, StudioActions.All, _settings.Current.Keys);
        Assert.Equal("split", map.For(Key.X, ModifierKeys.None)!.Id);
        Assert.Null(map.For(Key.S, ModifierKeys.None));
        // The main window has no part in it.
        Assert.Equal("Ctrl+S", new KeyMap(KeyMap.Main, MainActions.All, _settings.Current.Keys)["save"]);
    });

    [Fact]
    public void Chosen_keys_are_kept_in_the_settings_file_and_stay_with_the_person()
    {
        string file = Path.Combine(_dir.Path, "settings.json");
        var service = new JsonFileSettingsService(file);
        Assert.Empty(service.TryUpdate(service.Current with { Keys = Chosen(("main.save", "Ctrl+B"), ("editor.split", "")) }));
        var read = new JsonFileSettingsService(file).Current;
        Assert.True(KeyMap.Same(Chosen(("main.save", "Ctrl+B"), ("editor.split", "")), read.Keys));
        // A file without them, or with nothing there, keeps the usual keys.
        File.WriteAllText(file, File.ReadAllText(file).Replace("\"Keys\": {", "\"Keys\": null, \"Other\": {", StringComparison.Ordinal).Replace("\"keys\": {", "\"keys\": null, \"other\": {", StringComparison.Ordinal));
        Assert.Equal("Ctrl+S", new KeyMap(KeyMap.Main, MainActions.All, new JsonFileSettingsService(file).Current.Keys)["save"]);
        // Too many, or far too long: something is wrong with the file.
        Assert.NotEmpty(service.TryUpdate(service.Current with { Keys = Chosen(("main.save", new string('x', 300))) }));
        // Settings given to somebody else leave a person's keys out, and taking such settings over keeps one's own.
        var presets = new PresetStore(Path.Combine(_dir.Path, "presets"));
        var preset = PresetStore.TryRead(presets.Save("Mine", "", read))!;
        Assert.Empty(preset.Settings.Keys);
        Assert.Equal("Ctrl+B", PresetStore.Apply(read, preset).Keys["main.save"]);
    }

    [Theory]
    [InlineData(ThemeVariant.ModernLight)]
    [InlineData(ThemeVariant.ModernDark)]
    [InlineData(ThemeVariant.Contrast)]
    [InlineData(ThemeVariant.Classic)]
    public void The_editors_page_is_drawn_in_every_theme(ThemeVariant variant) => StaTest.Run(() =>
    {
        if (Application.Current!.Resources.MergedDictionaries.Count == 0)
            Application.Current.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri(ThemeService.ControlsUri) });
        Assert.Empty(_settings.TryUpdate(_settings.Current with { Keys = Chosen(("editor.split", "X"), ("editor.save", "")) }));
        using var page = new KeysViewModel(_settings, KeyMap.Editor, columns: 3) { ShowsAll = variant == ThemeVariant.ModernDark };
        page.Rows.First(r => r.Id == "check").ChangeCommand.Execute();
        ReviewRenderingTests.Snapshot(variant, "editor-keys", 1200, 780, StudioKeysWindow.Page(page));
    });

    [Fact]
    public void The_page_takes_every_key_while_a_command_waits_and_none_otherwise() => StaTest.Run(() =>
    {
        if (Application.Current!.Resources.MergedDictionaries.Count == 0)
            Application.Current.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri(ThemeService.ControlsUri) });
        using var page = new KeysViewModel(_settings, KeyMap.Main, columns: 2);
        var view = new KeysView { DataContext = page };
        view.Measure(new Size(860, 700));
        view.Arrange(new Rect(0, 0, 860, 700));
        view.UpdateLayout();
        Assert.False(view.Press(Key.Tab, ModifierKeys.None, false));
        Assert.False(view.Press(Key.Escape, ModifierKeys.None, false));
        var save = page.Rows.First(r => r.Id == "save");
        // Each row that can be changed has a button with a name that says what it is and what it does.
        var buttons = Below(view).OfType<Button>().Where(b => b.DataContext is KeyRow { CanChange: true }).ToList();
        var button = buttons.Single(b => b.DataContext == save);
        Assert.Equal("Save as: Ctrl+S. Change", System.Windows.Automation.AutomationProperties.GetName(button));
        Assert.All(buttons, b => Assert.True(b.ActualHeight >= 18, b.ActualHeight + " " + ((KeyRow)b.DataContext).Title));
        Assert.Same(save.ChangeCommand, button.Command);
        save.ChangeCommand.Execute();
        Assert.True(view.Press(Key.Enter, ModifierKeys.None, true));     // still held from selecting it
        Assert.True(page.IsListening);
        Assert.True(view.Press(Key.Tab, ModifierKeys.None, false));
        Assert.Contains("Choose other keys", page.Said, StringComparison.Ordinal);
        Assert.True(view.Press(Key.F2, ModifierKeys.None, false));
        Assert.Equal("F2", save.Keys);
        Assert.False(view.Press(Key.F2, ModifierKeys.None, false));
    });

    private static IEnumerable<DependencyObject> Below(DependencyObject at)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(at); i++)
        {
            var child = VisualTreeHelper.GetChild(at, i);
            yield return child;
            foreach (var d in Below(child)) yield return d;
        }
    }
}
