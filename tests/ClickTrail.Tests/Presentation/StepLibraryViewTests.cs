using System.IO;
using System.Windows;
using System.Windows.Threading;
using ClickTrail.Core.Editing;
using ClickTrail.Core.Imaging;
using ClickTrail.Core.Model;
using ClickTrail.Core.Settings;
using ClickTrail.Core.Storage;
using ClickTrail.Export;
using ClickTrail.Presentation.Services;
using ClickTrail.Presentation.ViewModels;
using ClickTrail.Presentation.Views;
using ClickTrail.Tests.Export;
using Xunit;

namespace ClickTrail.Tests.Presentation;

/// <summary>The step library in the review: keeping steps, its window, and putting steps in.</summary>
public sealed class StepLibraryViewTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly InMemorySettingsService _settings = new();
    private readonly FakeMessages _messages = new();
    private readonly FakeFiles _files = new();
    private readonly NullShell _shell = new();
    private readonly FakeRecordingService _rec = new();
    private readonly FakeEditUi _ui = new();
    private readonly Person _person = new();

    private string Library => Path.Combine(_dir.Path, "library");

    public StepLibraryViewTests() => Assert.Empty(_settings.TryUpdate(_settings.Current with { StepLibrary = Library }));

    public void Dispose() => _dir.Dispose();

    /// <summary>The window, used by a made-up person.</summary>
    private sealed class Person : IStepLibraryUi
    {
        public Action<StepLibraryViewModel> Does = _ => { };
        public bool Show(StepLibraryViewModel library) { Does(library); return library.Decided; }
    }

    private (RecorderViewModel Vm, FileRecordingStore Store) App(OrganizationPolicy? policy = null)
    {
        var store = new FileRecordingStore(Path.Combine(_dir.Path, "sessions"));
        var vm = new RecorderViewModel(_rec, _settings, new FakeExporter(), store, new FakeCapture(), new FakeCommentUi(), _messages, _files, new FakeDialogs(), _shell,
            new FakeClock(), new FakeOverlay(), new FakeEditor(), _ui, new ReviewEditor(store), policy: policy, stepLibrary: _person);
        return (vm, store);
    }

    /// <summary>Opens a guide with these steps for review.</summary>
    private async Task<RecordingSession> Review(RecorderViewModel vm, FileRecordingStore store, params string[] steps)
    {
        await vm.StartAsync();
        await vm.StopAsync();
        var (session, made) = (_rec.Session!, StepLibraryTests.Recording(store, 120, steps));
        store.Create(session);
        session.Steps.Clear();
        foreach (var s in made.Steps)
        {
            if (s.ScreenshotFile is { } file)
            {
                var bytes = File.ReadAllBytes(store.ResolveScreenshot(made.Id, file)!);
                using var target = store.CreateScreenshot(session.Id, s.Number, out var rel);
                target.Write(bytes);
                s.ScreenshotFile = rel;
            }
            session.Steps.Add(s);
        }
        vm.SearchText = " ";
        vm.SearchText = "";
        return session;
    }

    private static readonly string[] Lesson = { "User opened the page", "User left-clicked “Sign in” in Example Site", "Note: Use your work account", "User typed in “Name” in Example Site", "User left-clicked “Reports” in Example Site" };

    [Fact]
    public async Task Steps_are_kept_from_the_review_and_put_into_another_guide()
    {
        var (vm, store) = App();
        var session = await Review(vm, store, Lesson);
        Assert.True(vm.KeepStepsCommand.CanExecute(vm.ReviewSteps[0]));

        // Answers that do not work are asked again, with what was typed.
        var answers = new Queue<StepsToKeep>(new[] { new StepsToKeep(" ", "2-4"), new StepsToKeep("Sign in", "2-9"), new StepsToKeep("Sign in", "2-4") });
        var asked = new List<StepsToKeep>();
        _ui.Keeps = now => { asked.Add(now); return answers.Dequeue(); };
        Assert.True(vm.KeepSteps(vm.ReviewSteps[1]));
        Assert.Equal(new[] { new StepsToKeep("Name 2", "2"), new(" ", "2-4"), new("Sign in", "2-9") }, asked);
        Assert.Equal(2, _messages.Errors.Count);
        var kept = Assert.Single(new StepLibrary(Library).List());
        Assert.Equal(("Sign in", 3, 2), (kept.Name, kept.Steps, kept.Pictures));

        // The same name again: asked first, and nothing changes on "no".
        answers.Enqueue(new StepsToKeep("sign in", "1"));
        _messages.YesNoAnswer = false;
        _ui.Keeps = _ => answers.Count > 0 ? answers.Dequeue() : null;
        Assert.False(vm.KeepSteps(null));
        Assert.Equal(3, Assert.Single(new StepLibrary(Library).List()).Steps);

        // Put in after step 1, without the note.
        _person.Does = w =>
        {
            Assert.Equal("Sign in", w.Chosen!.Name);
            Assert.Equal(1, w.Place.After);
            Assert.Equal("_Put in 3 steps", w.InsertText);
            w.Steps[1].Use = false;
            Assert.Null(w.All);
            Assert.NotNull(w.Steps[0].Small);
            w.InsertCommand.Execute();
        };
        Assert.True(vm.UseStepLibrary(vm.ReviewSteps[0]));
        Assert.Equal(7, session.Steps.Count);
        Assert.Equal(new[] { Lesson[1], Lesson[3] }, session.Steps.Skip(1).Take(2).Select(s => s.Description));
        Assert.NotNull(store.ResolveScreenshot(session.Id, session.Steps[1].ScreenshotFile));
        Assert.Equal(7, vm.ReviewSteps.Count);
        vm.UndoCommand.Execute();
        Assert.Equal(5, session.Steps.Count);

        // Closed without choosing: nothing happens.
        _person.Does = _ => { };
        Assert.False(vm.UseStepLibrary(null));
        Assert.Equal(5, session.Steps.Count);
    }

    [Fact]
    public async Task The_window_finds_steps_takes_them_from_a_guide_and_moves_to_another_folder()
    {
        var (vm, store) = App();
        await Review(vm, store, Lesson);
        var from = StepLibraryTests.Recording(store, 80, "User opened the menu", "User chose “Print”");
        string? Picture(RecordedStep s) => store.ResolveScreenshot(from.Id, s.ScreenshotFile);
        new StepLibrary(Library).Keep(from, new[] { 1, 2 }, "Print", Picture);
        new StepLibrary(Library).Keep(from, new[] { 1 }, "Open the menu", Picture);
        var team = Path.Combine(_dir.Path, "team");
        _person.Does = w =>
        {
            Assert.Equal(new[] { "Open the menu", "Print" }, w.Kept.Select(k => k.Name));
            Assert.Equal(5, w.Place.After);   // asked from the menu: at the end
            Assert.Equal(6, w.Places.Count);
            w.Search = "chose";
            Assert.Equal("Print", Assert.Single(w.Kept).Name);
            Assert.Equal(2, w.Steps.Count);
            w.Search = "nothing like this";
            Assert.True(w.IsEmpty);
            Assert.False(w.HasChosen);
            Assert.False(w.InsertCommand.CanExecute());
            Assert.Contains("these words", w.EmptyText, StringComparison.Ordinal);
            w.Search = "";
            w.All = false;
            Assert.False(w.InsertCommand.CanExecute());
            w.All = true;

            // From another guide, which stays where it is.
            _files.OpenPath = Path.Combine(_dir.Path, "missing.ctrail");
            w.OtherGuideCommand.Execute();
            Assert.Contains("cannot be read", w.Status, StringComparison.Ordinal);
            var guide = Path.Combine(_dir.Path, "Another guide.ctrail");
            File.Copy(new StepLibrary(Library).FileOf("Print"), guide);
            _files.OpenPath = guide;
            w.OtherGuideCommand.Execute();
            Assert.Equal(("Another guide", 3), (w.Chosen!.Name, w.Kept.Count));
            w.ShowFolderCommand.Execute();
            Assert.Equal(guide, Assert.Single(_shell.Revealed));

            // The folder of a team, and back to one's own.
            Directory.CreateDirectory(team);
            _files.FolderPath = team;
            Assert.True(w.CanChooseFolder);
            w.OtherFolderCommand.Execute();
            Assert.Equal(team, w.Folder);
            Assert.Equal("Another guide", Assert.Single(w.Kept).Name);
            Assert.False(w.IsUsualFolder);
        };
        Assert.False(vm.UseStepLibrary(null));
        Assert.Equal(team, _settings.Current.StepLibrary);
    }

    [Fact]
    public async Task An_organisation_can_give_everybody_one_library()
    {
        var (vm, store) = App(new OrganizationPolicy { StepLibrary = Library });
        await Review(vm, store, Lesson);
        bool? choose = null;
        _person.Does = w => choose = w.CanChooseFolder;
        vm.UseStepLibrary(null);
        Assert.False(choose);
    }

    [Theory]
    [InlineData(ThemeVariant.ModernLight)]
    [InlineData(ThemeVariant.ModernDark)]
    [InlineData(ThemeVariant.Contrast)]
    [InlineData(ThemeVariant.Classic)]
    public void The_window_renders_in_every_theme(ThemeVariant variant) => StaTest.Run(() =>
    {
        if (Application.Current!.Resources.MergedDictionaries.Count == 0)
            Application.Current.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri(ThemeService.ControlsUri) });
        var store = new FileRecordingStore(Path.Combine(_dir.Path, "sessions"));
        var from = StepLibraryTests.Recording(store, 320, Lesson);
        from.Steps[1].Comment = "The button is at the top right.";
        var library = new StepLibrary(Library);
        foreach (var name in new[] { "Sign in", "Sign out", "Open the reports of last month and choose a department" })
            library.Keep(from, name == "Sign out" ? new[] { 5 } : new[] { 2, 3, 4 }, name, s => store.ResolveScreenshot(from.Id, s.ScreenshotFile));
        using var w = new StepLibraryViewModel(library, from, 2, _files, _shell, _ => null);
        w.Chosen = w.Kept[1];
        w.Steps[1].Use = false;
        var view = new StepLibraryView { DataContext = w };
        ReviewRenderingTests.Snapshot(variant, "step-library", 860, 560, view, Pictures);
        Assert.Equal("_Put in 2 steps", w.InsertText);
        view.DataContext = null;
    });

    /// <summary>Lets the small pictures come in: they are read in the background.</summary>
    private static void Pictures()
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(TimeSpan.FromMilliseconds(400), DispatcherPriority.ApplicationIdle, (_, _) => frame.Continue = false, Dispatcher.CurrentDispatcher);
        Dispatcher.PushFrame(frame);
        timer.Stop();
    }
}
