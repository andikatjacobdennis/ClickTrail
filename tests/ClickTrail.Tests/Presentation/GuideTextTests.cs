using System.IO;
using System.Windows;
using ClickTrail.Core.Model;
using ClickTrail.Core.Settings;
using ClickTrail.Core.Storage;
using ClickTrail.Core.Text;
using ClickTrail.Core.Video;
using ClickTrail.Export;
using ClickTrail.Export.Ai;
using ClickTrail.Presentation.Services;
using ClickTrail.Presentation.ViewModels;
using ClickTrail.Presentation.Views;
using Prism.Services.Dialogs;
using Xunit;

namespace ClickTrail.Tests.Presentation;

/// <summary>The text helper in the app: its settings page, and the window where texts are written anew. No model is ever asked: made-up answers stand in for one.</summary>
public sealed class GuideTextTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly InMemorySettingsService _settings = new();
    private readonly KeptKey _key = new();
    private readonly FakeMessages _messages = new();
    private readonly FakeFiles _files = new();
    private readonly PageDialogs _dialogs = new();
    private readonly FakeExporter _exporter = new();
    private readonly FakeRecordingService _rec = new();
    private readonly List<(TextHelperOptions Options, string? Key)> _made = new();
    private Func<HelperText, string?> _answer = t => t.Text;
    private Exception? _failure;
    private TaskCompletionSource? _gate;

    public void Dispose() => _dir.Dispose();

    private sealed class KeptKey : ITextHelperKey
    {
        public (string Key, string Host)? Kept;
        public string? Read(Uri? address) => Kept is { } k && k.Host == address?.Authority ? k.Key : null;
        public void Save(string? key, Uri? address) => Kept = key is null || address is null ? null : (key, address.Authority);
    }

    private sealed class PageDialogs : IDialogService
    {
        public List<(string Name, int? Page)> Shown { get; } = new();
        public Action? During;
        private void Note(string name, IDialogParameters p) { Shown.Add((name, p.TryGetValue<int>("page", out var page) ? page : null)); During?.Invoke(); }
        public void Show(string name, IDialogParameters parameters, Action<IDialogResult> callback) => Note(name, parameters);
        public void Show(string name, IDialogParameters parameters, Action<IDialogResult> callback, string windowName) => Note(name, parameters);
        public void ShowDialog(string name, IDialogParameters parameters, Action<IDialogResult> callback) => Note(name, parameters);
        public void ShowDialog(string name, IDialogParameters parameters, Action<IDialogResult> callback, string windowName) => Note(name, parameters);
    }

    private sealed class Answers(GuideTextTests of) : ITextHelper
    {
        public bool OnThisComputer => true;
        public async Task<HelperAnswers> EachAsync(string task, IReadOnlyList<HelperText> texts, IProgress<int>? done = null, Func<int, int>? longest = null, CancellationToken ct = default)
        {
            if (of._gate is { } gate) await gate.Task.WaitAsync(ct);
            if (of._failure is { } stop) throw stop;
            var given = texts.Select(t => (t.Id, Text: of._answer(t))).Where(t => t.Text is not null).ToDictionary(t => t.Id, t => t.Text!);
            return new HelperAnswers(given, texts.Where(t => !given.ContainsKey(t.Id)).Select(t => $"{t.Where}: no answer came").ToList());
        }
    }

    /// <summary>The window, used by a made-up person.</summary>
    private sealed class Person : IGuideTextUi
    {
        public Func<GuideTextViewModel, GuideTextUse> Does = _ => GuideTextUse.None;
        public int Shown;
        public GuideTextUse Show(GuideTextViewModel texts) { Shown++; return Does(texts); }
    }

    private TextHelpers Helpers(OrganizationPolicy? policy = null) => new(_settings, _key, policy) { Make = (o, k) => { _made.Add((o, k)); return new Answers(this); } };

    private void TurnOn() => _settings.TryUpdate(_settings.Current with { TextHelper = new() { On = true, Address = "http://localhost:8080/v1/chat/completions", Model = "small" } });

    private SettingsViewModel Page(TextHelpers? helpers = null) => new(_settings, _files, _messages, presets: new PresetStore(Path.Combine(_dir.Path, "presets")), helpers: helpers ?? Helpers());

    // ------------------------------------------------------------------ settings

    [Fact]
    public void The_page_keeps_the_address_and_the_model_and_the_key_apart_from_them()
    {
        var page = Page();
        Assert.True(page.HelperAllowed);
        Assert.False(page.HelperOn);
        Assert.Equal("", page.HelperWhere);
        page.HelperOn = true;
        Assert.Contains("needs the address of a model", string.Join(" ", page.Apply()));
        page.HelperAddress = " https://models.example/v1/messages ";
        page.HelperModel = "large ";
        page.HelperKey = "k-123";
        Assert.Contains("models.example", page.HelperWhere);
        Assert.False(page.HasHelperKey);
        Assert.Empty(page.Apply());
        Assert.Equal(new TextHelperOptions { On = true, Address = "https://models.example/v1/messages", Model = "large" }, _settings.Current.TextHelper);
        Assert.Equal(("k-123", "models.example"), _key.Kept);

        // Opened again the key is there, and never shown.
        var again = Page();
        Assert.True(again.HasHelperKey);
        Assert.Equal("", again.HelperKey);
        Assert.Contains("A key is kept", again.HelperKeyText);
        // It is for that address only.
        again.HelperAddress = "https://other.example/v1/messages";
        Assert.False(again.HasHelperKey);
        again.HelperAddress = "https://models.example/v1/chat/completions";
        Assert.True(again.HasHelperKey);
        Assert.Empty(again.Apply());
        Assert.NotNull(_key.Kept);
        // Forgotten only with OK.
        again.ForgetHelperKeyCommand.Execute();
        Assert.False(again.HasHelperKey);
        Assert.NotNull(_key.Kept);
        Assert.Empty(again.Apply());
        Assert.Null(_key.Kept);
        again.HelperAddress = "http://localhost:1234/v1/chat/completions";
        Assert.Contains("this computer", again.HelperWhere);
    }

    [Fact]
    public async Task Trying_it_sends_a_made_up_sentence_and_says_what_came_back()
    {
        TurnOn();
        _key.Kept = ("kept", "localhost:8080");
        var page = Page();
        string? sent = null;
        _answer = t => { sent = t.Text; return "Click “Save”."; };
        await page.TryHelperAsync();
        Assert.Equal(SettingsViewModel.TryText, sent);
        Assert.Equal("It works. The model wrote: Click “Save”.", page.HelperStatus);
        Assert.Equal("kept", _made[^1].Key);
        // A new key is used before it is kept.
        page.HelperKey = "new";
        _failure = new TextHelperException("The key was not accepted.");
        await page.TryHelperAsync();
        Assert.Equal("new", _made[^1].Key);
        Assert.Equal("The key was not accepted.", page.HelperStatus);
        Assert.Equal("kept", _key.Kept?.Key);
        page.HelperModel = "";
        await page.TryHelperAsync();
        Assert.Contains("name of the model", page.HelperStatus);
        Assert.Equal(2, _made.Count);
    }

    [Fact]
    public void An_organisation_can_turn_it_off_and_presets_never_touch_it()
    {
        TurnOn();
        var off = new OrganizationPolicy { DisableAiFeatures = true };
        var page = Page(Helpers(off));
        Assert.False(page.HelperAllowed);
        Assert.True(page.HelperNotAllowed);
        Assert.False(page.TryHelperCommand.CanExecute());
        Assert.Throws<TextHelperException>(() => Helpers(off).Create());

        var own = Page();
        own.HelperModel = "typed, not saved yet";
        own.HelperKey = "typed";
        own.SelectedPreset = own.Presets[0];
        own.ApplyPresetCommand.Execute();
        Assert.True(own.HelperOn);
        Assert.Equal("typed, not saved yet", own.HelperModel);
        Assert.Equal("typed", own.HelperKey);
        own.FindText = "translate";
        Assert.Equal(SettingsViewModel.TextHelperPage, own.SelectedPage);
        Assert.Contains("Text helper page", own.FindResult);
    }

    // ------------------------------------------------------------------ the window

    private RecorderViewModel Review(Person person, TextHelpers? helpers = null)
    {
        var store = new FileRecordingStore(_dir.Path);
        return new RecorderViewModel(_rec, _settings, _exporter, store, new FakeCapture(), new FakeCommentUi(), _messages, _files, _dialogs, new NullShell(), new FakeClock(),
            new FakeOverlay(), new FakeEditor(), new FakeEditUi(), new ClickTrail.Core.Editing.ReviewEditor(), guideTexts: person, helpers: helpers ?? Helpers());
    }

    private async Task<RecordingSession> RecordedAsync(RecorderViewModel vm)
    {
        await vm.StartAsync();
        await vm.StopAsync();
        var s = _rec.Session!;
        s.Steps[0].Description = "User left-clicked “Start” in Settings";
        s.Steps.Add(new RecordedStep { Number = 2, Description = "User left-clicked “Save” in Settings", ScreenshotStatus = ScreenshotStatus.Disabled });
        s.Steps.Add(new RecordedStep { Number = 3, Description = "My own words", DescriptionEdited = true, ScreenshotStatus = ScreenshotStatus.Disabled });
        return s;
    }

    [Fact]
    public async Task Steps_are_written_anew_and_only_the_ticked_ones_are_used()
    {
        TurnOn();
        var person = new Person();
        var vm = Review(person);
        var s = await RecordedAsync(vm);
        _answer = t => t.Text.Contains("Start") ? "Click “Start”." : t.Text.Contains("Save") ? "Click “Save” to keep it." : "Do it.";
        person.Does = w =>
        {
            Assert.False(w.UseHereCommand.CanExecute());
            Assert.Contains("this computer", w.About);
            w.AskAsync().Wait();
            Assert.Equal(new[] { "Step 1", "Step 2" }, w.Rows.Select(r => r.Where));
            Assert.Equal("User left-clicked “Start” in Settings", w.Rows[0].Before);
            // One is changed by hand, the other not wanted.
            w.Rows[0].After = "Open the Start page.";
            w.Rows[1].Use = false;
            w.UseHereCommand.Execute();
            return w.Decision;
        };
        Assert.True(await vm.WriteTextsAsync(GuideTextTask.Steps));
        Assert.Equal(new[] { "Open the Start page.", "User left-clicked “Save” in Settings", "My own words" }, s.Steps.Select(x => x.Description));
        Assert.True(vm.Undo());
        Assert.Equal("User left-clicked “Start” in Settings", s.Steps[0].Description);

        // The person's own steps only when that is ticked, and closing the window changes nothing.
        person.Does = w => { w.AlsoMine = true; w.AskAsync().Wait(); Assert.Equal(3, w.Rows.Count); return GuideTextUse.None; };
        Assert.False(await vm.WriteTextsAsync(GuideTextTask.Steps));
        Assert.Equal("My own words", s.Steps[2].Description);
        // An emptied text is never used.
        person.Does = w => { w.AskAsync().Wait(); foreach (var r in w.Rows) { r.After = " "; r.Use = true; } Assert.False(w.UseHereCommand.CanExecute()); return GuideTextUse.Here; };
        Assert.False(await vm.WriteTextsAsync(GuideTextTask.Steps));
    }

    [Fact]
    public async Task A_title_and_an_introduction_are_offered_and_an_own_title_stays()
    {
        TurnOn();
        var person = new Person();
        var vm = Review(person);
        var s = await RecordedAsync(vm);
        _answer = _ => "Change a setting\n\nThis guide shows how to change a setting. You need nothing.";
        person.Does = w => { w.AskAsync().Wait(); Assert.All(w.Rows, r => Assert.True(r.Use)); w.UseHereCommand.Execute(); return w.Decision; };
        Assert.True(await vm.WriteTextsAsync(GuideTextTask.Introduction));
        Assert.Equal("Change a setting", s.Title);
        Assert.StartsWith("This guide shows", s.Summary);
        s.Title = "My title";
        _answer = _ => "Another title\n\nAnother introduction.";
        person.Does = w => { w.AskAsync().Wait(); Assert.False(w.Rows[0].Use); Assert.True(w.Rows[1].Use); w.UseHereCommand.Execute(); return w.Decision; };
        Assert.True(await vm.WriteTextsAsync(GuideTextTask.Introduction));
        Assert.Equal("My title", s.Title);
        Assert.Equal("Another introduction.", s.Summary);
    }

    [Fact]
    public async Task A_guide_is_put_into_another_language_by_hand_without_a_helper()
    {
        var person = new Person();
        var vm = Review(person);
        var s = await RecordedAsync(vm);
        string file = Path.Combine(_dir.Path, "words.sv.json");
        person.Does = w =>
        {
            Assert.False(w.CanAsk);
            Assert.Contains("turn it on in Settings", w.About);
            Assert.DoesNotContain(w.Languages, l => l.Code == "en");
            // In a language that ClickTrail does not speak, everything waits for a person.
            w.Language = w.Languages.Single(l => l.Code == "sv");
            Assert.Equal("Swedish - svenska", w.Language.Name);
            Row(w, "User left-clicked “Start” in Settings").After = "Klicka på ”Start”.";
            // The words go to a translator and come back filled in.
            _files.SaveFilePath = file;
            w.SaveWordsCommand.Execute();
            var words = WordsFile.FromFile(file);
            Assert.Equal("sv", words.To);
            words.Texts.Single(t => t.Text == "My own words").Translation = "Mina egna ord";
            File.WriteAllText(file, words.ToJson());
            Row(w, "User left-clicked “Save” in Settings").After = "Klicka på ”Save”.";
            _files.OpenPath = file;
            w.ReadWordsCommand.Execute();
            Assert.Equal("Mina egna ord", Row(w, "My own words").After);
            Assert.Equal("Klicka på ”Save”.", Row(w, "User left-clicked “Save” in Settings").After);
            Assert.StartsWith("3 of ", w.Status);
            w.UseHereCommand.Execute();
            return w.Decision;
        };
        Assert.True(await vm.WriteTextsAsync(GuideTextTask.Language));
        Assert.Equal(new[] { "Klicka på ”Start”.", "Klicka på ”Save”.", "Mina egna ord" }, s.Steps.Select(x => x.Description));
        Assert.Equal("sv", s.Language);
        Assert.True(vm.Undo());
        Assert.Null(s.Language);
        Assert.Equal("My own words", s.Steps[2].Description);

        static GuideTextRow Row(GuideTextViewModel w, string text) => w.Rows.Single(r => r.Before == text);
    }

    [Fact]
    public async Task A_translated_guide_can_be_saved_as_one_of_its_own()
    {
        TurnOn();
        var person = new Person();
        var vm = Review(person);
        var s = await RecordedAsync(vm);
        _answer = t => t.Text.Contains("My own") ? null : "[de] " + t.Text;
        person.Does = w =>
        {
            w.Language = w.Languages.Single(l => l.Code == "de");
            Row0(w).After = "Von Hand";
            Assert.True(w.AskCommand.CanExecute());
            w.AskAsync().Wait();
            Assert.Equal("Von Hand", Row0(w).After);
            Assert.Contains("no answer came", w.Status);
            Assert.True(w.AskCommand.CanExecute());                            // one is still open
            w.UseCopyCommand.Execute();
            return w.Decision;
        };
        _files.SaveFilePath = Path.Combine(_dir.Path, "guide.de.ctrail");
        Assert.True(await vm.WriteTextsAsync(GuideTextTask.Language));
        var saved = Assert.Single(_exporter.Requests);
        Assert.Equal(ExportFormat.Project, saved.Format);
        Assert.Equal("de", saved.Session.Language);
        Assert.Equal("[de] User left-clicked “Start” in Settings", saved.Session.Steps[0].Description);
        Assert.Equal("My own words", saved.Session.Steps[2].Description);
        // The open guide is as it was.
        Assert.Null(s.Language);
        Assert.Equal("User left-clicked “Start” in Settings", s.Steps[0].Description);

        static GuideTextRow Row0(GuideTextViewModel w) => w.Rows[0];
    }

    private const string Video = """
        {
          "schema": "clicktrail.video.v1",
          "title": "Save your work", // my own remark
          "canvas": { "resolution": "VGA", "fps": 15 },
          "scenes": [
            { "kind": "card", "title": "Welcome", "narration": "Welcome to this video.", "chapter": "Start" },
            { "kind": "image", "image": "pictures/screen.png", "narration": "Click the button to save.", "caption": "Save it" }
          ]
        }
        """;

    private static void Picture(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var frame = ClickTrail.Core.Imaging.CapturedFrame.Allocate(new PixelRect(0, 0, 64, 48));
        using var file = File.Create(path);
        new ClickTrail.Windows.WicPngEncoder().EncodePng(frame, file);
    }

    [Fact]
    public void A_video_gets_another_sound_track_or_becomes_one_of_its_own_in_the_editor() => StudioDesk.Run(async d =>
    {
        TurnOn();
        var person = new Person();
        Picture(d.At("pictures/screen.png"));
        await d.OpenAsync(Video);
        Assert.False(d.Vm.Actions["translate"].CanExecute());                        // no window for it here
        var vm = new ClickTrail.Presentation.Studio.StudioViewModel(new ClickTrail.Presentation.Studio.StudioServices(new ClickTrail.Windows.VideoWriter(new ToneNarrator()),
            new ClickTrail.Windows.VideoWriter(new ToneNarrator()), d.Messages, d.Files, d.Shell, () => d.Player, d.Microphone, d.At("other data")) { Texts = person, Helpers = Helpers() });
        try
        {
            Assert.True(vm.OpenFile(d.At("lesson.video.json")));
            _answer = t => "FR " + t.Text;
            person.Does = w =>
            {
                Assert.Contains("One more sound track", w.UseHereTip);
                w.Language = w.Languages.Single(l => l.Code == "fr");
                Assert.False(w.UseHereCommand.CanExecute());                         // nothing is written yet
                Wait(w.AskAsync());
                w.UseHereCommand.Execute();
                return w.Decision;
            };
            Assert.True(vm.Translate());
            Assert.Equal("FR Welcome to this video.", vm.Document!.Composition!.Scenes[0].Translations!["fr"]);
            Assert.Equal("Welcome to this video.", vm.Document.Composition.Scenes[0].Narration);
            Assert.Contains("// my own remark", vm.Document.Text);
            Assert.Contains("one more sound track", vm.Status);
            vm.Actions["undo"].Execute();
            Assert.Null(vm.Document.Composition!.Languages);
            Assert.Equal("Undone: Sound track in Français", vm.Status);

            // One of its own, in another folder: its picture is still found, and this one is as it was.
            Directory.CreateDirectory(d.At("french"));
            d.Files.SaveFilePath = d.At("french/lesson.fr.video.json");
            person.Does = w => { w.Language = w.Languages.Single(l => l.Code == "fr"); Wait(w.AskAsync()); w.UseCopyCommand.Execute(); return w.Decision; };
            d.Messages.YesNoAnswer = true;
            Assert.True(vm.Translate());
            Assert.Equal(Path.GetFullPath(d.At("french/lesson.fr.video.json")), vm.Document.Path, ignoreCase: true);
            Assert.Equal("fr", vm.Document.Composition!.Language);
            Assert.Equal("FR Welcome", vm.Document.Composition.Scenes[0].Title);
            Assert.True(File.Exists(vm.Document.Composition.Scenes[1].Image), vm.Document.Composition.Scenes[1].Image);
            Assert.Equal(Video, File.ReadAllText(d.At("lesson.video.json")));
            // The name of the one it is made from is refused.
            Assert.True(vm.OpenFile(d.At("lesson.video.json")));
            d.Files.SaveFilePath = d.At("lesson.video.json");
            Assert.False(vm.Translate());
            Assert.Contains(d.Messages.Errors, e => e.Contains("another name"));
            Assert.Equal(Video, File.ReadAllText(d.At("lesson.video.json")));
        }
        finally { vm.Dispose(); }
    });

    [Fact]
    public async Task When_it_is_off_settings_are_offered_and_when_it_fails_the_reason_is_told()
    {
        var person = new Person();
        var vm = Review(person);
        await RecordedAsync(vm);
        _messages.YesNoAnswer = false;
        Assert.False(await vm.WriteTextsAsync(GuideTextTask.Steps));
        Assert.Empty(_dialogs.Shown);
        _messages.YesNoAnswer = true;
        Assert.False(await vm.WriteTextsAsync(GuideTextTask.Steps));
        Assert.Equal(("Settings", (int?)SettingsViewModel.TextHelperPage), Assert.Single(_dialogs.Shown));
        Assert.Equal(0, person.Shown);
        // Turned on there, it goes on at once.
        _dialogs.During = TurnOn;
        _failure = new TextHelperException("No model answers at http://localhost:8080. Start it first, then try again.");
        person.Does = w => { w.AskAsync().Wait(); Assert.True(w.HasFailed); Assert.Contains("Start it first", w.Status); Assert.False(w.HasRows); return GuideTextUse.None; };
        Assert.False(await vm.WriteTextsAsync(GuideTextTask.Steps));
        Assert.Equal(1, person.Shown);
        // Stopped by the person.
        _failure = null;
        _gate = new TaskCompletionSource();
        person.Does = w => { var asking = w.AskAsync(); Assert.True(w.IsAsking); Assert.True(w.StopCommand.CanExecute()); w.StopCommand.Execute(); asking.Wait(); Assert.Equal("Stopped.", w.Status); return GuideTextUse.None; };
        Assert.False(await vm.WriteTextsAsync(GuideTextTask.Steps));
        // Turned off by the organisation: only translating by hand is left.
        var closed = Review(person, Helpers(new OrganizationPolicy { DisableAiFeatures = true }));
        await RecordedAsync(closed);
        Assert.False(closed.RewriteStepsCommand.CanExecute());
        Assert.True(closed.TranslateGuideCommand.CanExecute());
    }

    [Theory]
    [InlineData(ThemeVariant.ModernLight)]
    [InlineData(ThemeVariant.ModernDark)]
    [InlineData(ThemeVariant.Contrast)]
    [InlineData(ThemeVariant.Classic)]
    public void The_window_and_the_settings_page_are_drawn(ThemeVariant variant)
    {
        TurnOn();
        var s = new RecordingSession { StartedAt = new DateTimeOffset(2026, 3, 4, 10, 0, 0, TimeSpan.Zero), Title = "Change your e-mail address" };
        s.Steps.Add(new RecordedStep { Number = 1, Description = "User left-clicked “Profile” in Team Tasks" });
        s.Steps.Add(new RecordedStep { Number = 2, Description = "User left-clicked the edit field “E-mail address” in Team Tasks" });
        s.Steps.Add(new RecordedStep { Number = 3, Description = "User pressed Ctrl+S in Team Tasks" });
        _answer = t => t.Text.Contains("Profile") ? "Open your “Profile”." : t.Text.Contains("E-mail") ? "Click in the box “E-mail address”." : "Press Ctrl+S to save the new address.";
        StaTest.Run(() =>
        {
            if (Application.Current!.Resources.MergedDictionaries.Count == 0)
                Application.Current.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri(ThemeService.ControlsUri) });
            using var steps = GuideTextViewModel.ForSteps(s, Helpers());
            Wait(steps.AskAsync());
            steps.Rows[1].Use = false;
            ReviewRenderingTests.Snapshot(variant, "texts-steps", 820, 590, new GuideTextView { DataContext = steps });
            using var words = GuideTextViewModel.ForLanguage(null, (to, before) => GuideTexts.Collect(s, to, before), Helpers(), _files, ClickTrail.Core.Text.AppWords.T("_Put into this guide"), ClickTrail.Core.Text.AppWords.T("Save as a _guide of its own..."));
            words.Language = words.Languages.Single(l => l.Code == "es");
            words.Rows[0].After = "Cambiar su dirección de correo";
            ReviewRenderingTests.Snapshot(variant, "texts-language", 820, 590, new GuideTextView { DataContext = words });
            var page = Page();
            page.SelectedPage = SettingsViewModel.TextHelperPage;
            ReviewRenderingTests.Snapshot(variant, "settings-text-helper", 660, 640, new SettingsView { DataContext = page });
        });
    }

    /// <summary>Waits for a task on the drawing thread, which has to go on working meanwhile.</summary>
    private static void Wait(Task task)
    {
        var frame = new System.Windows.Threading.DispatcherFrame();
        task.ContinueWith(_ => frame.Continue = false, TaskScheduler.Default);
        if (!task.IsCompleted) System.Windows.Threading.Dispatcher.PushFrame(frame);
        task.GetAwaiter().GetResult();
    }
}
