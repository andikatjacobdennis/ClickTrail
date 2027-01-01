using System.IO;
using System.Windows.Threading;
using ClickTrail.Core.Editing;
using ClickTrail.Core.Model;
using ClickTrail.Core.Settings;
using ClickTrail.Core.State;
using ClickTrail.Core.Storage;
using ClickTrail.Core.Studio;
using ClickTrail.Export;
using ClickTrail.Presentation.Services;
using ClickTrail.Presentation.Studio;
using ClickTrail.Presentation.ViewModels;
using ClickTrail.Presentation.Views;
using ClickTrail.Tests.Export;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Presentation;

/// <summary>Many guides in many forms: the window, the work in the background, and what recording and closing do with it.</summary>
public sealed class SaveSeveralTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly InMemorySettingsService _settings = new();
    private readonly FakeMessages _messages = new();
    private readonly FakeFiles _files = new();
    private readonly NullShell _shell = new();
    private readonly BackgroundWork _work;

    public SaveSeveralTests() => _work = Work();
    public void Dispose() => _dir.Dispose();

    private string At(params string[] names) => Path.Combine([_dir.Path, .. names]);
    private BackgroundWork Work() => StudioServices.WorkIn(At("data"), new ClickTrail.Export.Ai.VideoStudio(new VideoWriter(new ToneNarrator())), new GuideSaver(GuideFiles.Open), _settings);

    private sealed class Open(string? name, bool looked = false) : IOpenGuide
    {
        public string? OpenGuideName => name;
        public bool OpenGuideLooked => looked;
        public string Text { get; set; } = "Open the page";
        public async Task<bool> CopyOpenGuideAsync(string path) { await GuideSaverTests.Project(path, Text); return true; }
    }

    private SaveSeveralViewModel Window(IOpenGuide? open = null, OrganizationPolicy? policy = null, UiState? state = null)
    {
        var context = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(null); // the list is read at once, from any thread
        try { return new SaveSeveralViewModel(_work, _files, _messages, _shell, policy, state, open) { Folder = At("out") }; }
        finally { SynchronizationContext.SetSynchronizationContext(context); }
    }

    private static void Tick(SaveSeveralViewModel vm, params ExportFormat[] forms) { foreach (var f in vm.Forms) f.IsChosen = forms.Contains(f.Format); }

    private async Task Done(Func<bool> what)
    {
        for (int i = 0; i < 400 && !what(); i++) await Task.Delay(25);
        Assert.True(what(), string.Join("; ", _work.Queue.Jobs.Select(j => $"{j.Name} {j.Form} {j.State} {j.Message}")));
    }

    private Task Finished() => Done(() => !_work.Queue.Working && _work.Queue.Jobs.All(j => j.State is not (RenderState.Waiting or RenderState.Rendering)));

    [Fact]
    public async Task Every_guide_is_saved_in_every_ticked_form()
    {
        await GuideSaverTests.Project(At("a", "Order.ctrail"), "Open the page", "Choose Save");
        await GuideSaverTests.Project(At("b", "Order.ctrail"), "Open the list");
        var state = new UiState(At("ui.json"));
        using var vm = Window(new Open("The open one"), state: state);
        Assert.Equal(new[] { ExportFormat.Docx }, vm.Forms.Where(f => f.IsChosen).Select(f => f.Format)); // the first time
        Assert.False(await vm.SaveAsync());
        Assert.Contains("Add a guide", vm.Problem);

        _files.OpenPaths = new[] { At("a", "Order.ctrail"), At("a", "Order.ctrail") };
        vm.AddCommand.Execute();
        vm.Add(new[] { At("b") });                                   // a folder: the guides in it
        vm.AddOpenCommand.Execute();
        Assert.False(vm.AddOpenCommand.CanExecute());                // once is enough
        Assert.Equal(3, vm.Guides.Count);
        await File.WriteAllTextAsync(At("notes.txt"), "no guide");
        vm.Add(new[] { At("notes.txt") });
        Assert.Contains("notes.txt", vm.Problem);
        Tick(vm);
        Assert.False(await vm.SaveAsync());
        Assert.Contains("Tick", vm.Problem);
        Tick(vm, ExportFormat.Text, ExportFormat.Docx);
        Assert.Equal("_Save 6 files", vm.SaveText);
        vm.Folder = "somewhere";
        Assert.False(await vm.SaveAsync());
        Assert.Contains("folder", vm.Problem);
        vm.Folder = At("out");

        Assert.True(await vm.SaveAsync(), vm.Problem);
        Assert.Empty(vm.Guides);
        await Finished();
        Assert.Equal(new[] { "Order (2).docx", "Order (2).txt", "Order.docx", "Order.txt", "The open one.docx", "The open one.txt" }, Directory.GetFiles(At("out")).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.Contains("Open the list", await File.ReadAllTextAsync(At("out", "Order (2).txt")));
        Assert.All(vm.Files.Items, r => Assert.StartsWith("Done", r.State));
        Assert.Equal("Everything on the list is done", vm.Files.Text);
        Assert.Empty(Directory.GetFiles(At("data", "To make")));     // the open guide's copy is gone again
        vm.Files.Open(vm.Files.Items[0]);
        vm.Files.Show(vm.Files.Items[0]);
        Assert.Equal((vm.Files.Items[0].Job.Output, vm.Files.Items[0].Job.Output), (_shell.Opened.Single(), _shell.Revealed.Single()));
        vm.Files.Clear();
        Assert.False(vm.Files.Any);

        // The window remembers what was ticked, and where the files went.
        Assert.Equal(("docx,txt", At("out")), (state.Current.SeveralForms, state.Current.SeveralFolder));
        using var next = Window(state: new UiState(At("ui.json")));
        Assert.Equal(new[] { ExportFormat.Docx, ExportFormat.Text }, next.Forms.Where(f => f.IsChosen).Select(f => f.Format));
    }

    [Fact]
    public async Task Files_that_are_there_are_asked_about_once()
    {
        var guide = await GuideSaverTests.Project(At("Order.ctrail"), "Open the page");
        Directory.CreateDirectory(At("out"));
        await File.WriteAllTextAsync(At("out", "Order.txt"), "old");
        using var vm = Window();
        Tick(vm, ExportFormat.Text);
        vm.Add(new[] { guide });
        Assert.False(await vm.SaveAsync());                          // cancelled: all stays, the guide too
        Assert.Contains("Order.txt", Assert.Single(_messages.Questions));
        Assert.Single(vm.Guides);
        Assert.Empty(_work.Queue.Jobs);

        _messages.Answers.Enqueue(PromptResult.No);
        Assert.True(await vm.SaveAsync());
        await Finished();
        Assert.Equal("old", await File.ReadAllTextAsync(At("out", "Order.txt")));
        Assert.True(File.Exists(At("out", "Order (2).txt")));

        vm.Add(new[] { guide });
        _messages.Answers.Enqueue(PromptResult.Yes);
        Assert.True(await vm.SaveAsync());
        await Finished();
        Assert.Contains("Open the page", await File.ReadAllTextAsync(At("out", "Order.txt")));
    }

    [Fact]
    public async Task A_guide_with_private_places_is_held_for_the_person_to_look()
    {
        var guide = await GuideSaverTests.Project(At("Mail.ctrail"), "Write to kim.lee@example.com");
        var plain = await GuideSaverTests.Project(At("Plain.ctrail"), "Open the page");
        using var vm = Window(new Open("Seen", looked: true) { Text = "Write to jo.kay@example.com" });
        Tick(vm, ExportFormat.Text, ExportFormat.Json);
        vm.Add(new[] { guide, plain });
        vm.AddOpenCommand.Execute();
        Assert.True(await vm.SaveAsync());
        await Finished();
        var held = vm.Files.Items.Where(r => r.IsHeld).ToList();
        Assert.Equal(new[] { "Mail.txt", "Mail.json" }.Order(), held.Select(r => r.Name).Order());   // the open one was looked at before
        Assert.All(held, r => Assert.StartsWith("Not saved yet. 2 places look private", r.State));
        Assert.Equal("2 files wait for you to look", vm.Files.Text);
        Assert.False(File.Exists(At("out", "Mail.txt")));
        vm.Files.SaveAnyway(held[0]);                                // for the guide, in all its forms
        await Finished();
        Assert.DoesNotContain(vm.Files.Items, r => r.IsHeld);
        Assert.Equal(6, Directory.GetFiles(At("out")).Length);

        // Without the check, nothing is held.
        Assert.Empty(_settings.TryUpdate(_settings.Current with { Privacy = PrivacyOptions.Defaults with { CheckBeforeSaving = false } }));
        vm.Add(new[] { guide });
        Tick(vm, ExportFormat.Wiki);
        Assert.True(await vm.SaveAsync());
        await Finished();
        var made = vm.Files.Items.Single(r => r.Job.Form == "wiki");
        Assert.True(made.IsDone, made.State);
        vm.Files.Open(made);                                         // a form that makes a folder: the text in it
        Assert.True(File.Exists(_shell.Opened.Single()), _shell.Opened.Single());
    }

    [Fact]
    public async Task What_the_organisation_does_not_allow_cannot_be_ticked()
    {
        var policy = new OrganizationPolicy { AllowedFormats = new[] { "docx", "pdf" }, SaveFolder = At("shared") };
        using var vm = new SaveSeveralViewModel(_work, _files, _messages, _shell, policy);
        Assert.Equal(At("shared"), vm.Folder);
        Tick(vm, ExportFormat.Pdf, ExportFormat.Text);
        Assert.Equal(new[] { ExportFormat.Pdf }, vm.Forms.Where(f => f.IsChosen).Select(f => f.Format));
        Assert.Contains("organisation", vm.Forms.Single(f => f.Format == ExportFormat.Text).Tip);
        Assert.Equal(Enum.GetValues<ExportFormat>().Order(), vm.Forms.Select(f => f.Format).Order());
        await Task.CompletedTask;
    }

    [Fact]
    public async Task Pausing_going_on_failing_and_trying_again()
    {
        var guide = await GuideSaverTests.Project(At("Order.ctrail"), "Open the page");
        using var vm = Window();
        Tick(vm, ExportFormat.Text, ExportFormat.Json);
        vm.Files.PauseOrGoOn();
        Assert.True(vm.Files.Paused);
        vm.Add(new[] { guide });
        Assert.True(await vm.SaveAsync());
        Assert.All(vm.Files.Items, r => Assert.Equal("Waits: paused", r.State));
        vm.Files.Sooner(vm.Files.Items[1]);
        Assert.Equal(new[] { "Order.json", "Order.txt" }, vm.Files.Items.Select(r => r.Name));
        File.Move(guide, At("Away.ctrail"));
        vm.Files.PauseOrGoOn();
        await Finished();
        Assert.All(vm.Files.Items, r => { Assert.True(r.CanAgain); Assert.Contains("not there any more", r.State); });
        File.Move(At("Away.ctrail"), guide);
        foreach (var row in vm.Files.Items.ToList()) vm.Files.Again(row);
        await Finished();
        Assert.All(vm.Files.Items, r => Assert.True(r.IsDone, r.State));
        Assert.Equal(2, Directory.GetFiles(At("out")).Length);
        vm.Files.Stop(vm.Files.Items[0]);                            // taken off the list; the file stays
        Assert.Single(vm.Files.Items);
        Assert.Equal(2, Directory.GetFiles(At("out")).Length);
    }

    [Fact]
    public async Task What_waits_is_there_after_a_restart_and_copies_no_list_needs_go()
    {
        var saved = new List<string>();
        _work.Saved = path => { saved.Add(Path.GetFileName(path)); return Task.CompletedTask; };
        _work.Queue.Pause();
        var copy = _work.NewCopy(".ctrail");
        await GuideSaverTests.Project(copy, "Open the page");
        _work.Queue.Add(At("Mine.ctrail"), At("Mine.txt"), null, copy, "txt");
        _work.Start();
        var stray = _work.NewCopy(".ctrail");
        await File.WriteAllTextAsync(stray, "another ClickTrail's");
        _work.Tidy();
        Assert.True(File.Exists(stray) && File.Exists(copy));
        File.SetLastWriteTimeUtc(stray, DateTime.UtcNow.AddDays(-4));
        _work.Tidy();
        Assert.False(File.Exists(stray));
        await _work.EndAsync().WaitAsync(TimeSpan.FromSeconds(10));   // ClickTrail closes
        Assert.False(_work.Queue.Working);
        Assert.Equal(RenderState.Waiting, Assert.Single(_work.Queue.Jobs).State);

        var next = Work();
        next.Saved = _work.Saved;
        next.Start();
        for (int i = 0; i < 400 && (next.Queue.Working || next.Queue.Jobs[0].State != RenderState.Done); i++) await Task.Delay(25);
        Assert.Equal((RenderState.Done, "1 step"), (next.Queue.Jobs[0].State, next.Queue.Jobs[0].Message));
        Assert.Contains("Open the page", await File.ReadAllTextAsync(At("Mine.txt")));
        Assert.Equal(new[] { "Mine.txt" }, saved);
        for (int i = 0; i < 100 && File.Exists(copy); i++) await Task.Delay(25);
        Assert.False(File.Exists(copy));
    }

    [Fact]
    public void Recording_comes_first()
    {
        _work.Rest(true);
        Assert.True(_work.Queue.Paused);
        _work.Rest(true);
        _work.Rest(false);
        Assert.False(_work.Queue.Paused);
        // What the person has paused stays paused.
        _work.Queue.Pause();
        _work.Rest(true);
        _work.Rest(false);
        Assert.True(_work.Queue.Paused);
    }

    // ------------------------------------------------------------------ in the recorder

    private sealed class Ui : ISaveSeveralUi
    {
        public SaveSeveralViewModel? Shown;
        public void Show(Func<SaveSeveralViewModel> make) => Shown ??= make();
    }

    private (RecorderViewModel Vm, FakeRecordingService Rec, FileRecordingStore Store) App(ISaveSeveralUi ui)
    {
        var (rec, store) = (new FakeRecordingService(), new FileRecordingStore(At("sessions")));
        var context = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(null);
        var vm = new RecorderViewModel(rec, _settings, new RecordingExporter(store), store, new FakeCapture(), new FakeCommentUi(), _messages, _files, new FakeDialogs(), _shell,
            new FakeClock(), new FakeOverlay(), new FakeEditor(), new FakeEditUi(), new ReviewEditor(store), work: _work, several: ui);
        SynchronizationContext.SetSynchronizationContext(context);
        return (vm, rec, store);
    }

    [Fact]
    public async Task The_open_guide_goes_along_as_it_is_now()
    {
        var ui = new Ui();
        var (vm, rec, store) = App(ui);
        Assert.Null(vm.OpenGuideName);
        await vm.StartAsync();
        Assert.True(_work.Queue.Paused);                             // recording comes first
        Assert.False(vm.SaveSeveralCommand.CanExecute());
        await vm.StopAsync();
        Assert.False(_work.Queue.Paused);
        var (session, made) = (rec.Session!, StepLibraryTests.Recording(store, 120, "Open the page", "Choose Save"));
        store.Create(session);
        session.Title = "Orders of the week";
        session.Steps.Clear();
        foreach (var s in made.Steps)
        {
            using var target = store.CreateScreenshot(session.Id, s.Number, out var rel);
            target.Write(File.ReadAllBytes(store.ResolveScreenshot(made.Id, s.ScreenshotFile)!));
            s.ScreenshotFile = rel;
            session.Steps.Add(s);
        }
        Assert.Contains(vm.PaletteEntries(), e => e.Title == "Save several guides");
        Assert.Empty(_settings.TryUpdate(_settings.Current with { AfterSaveCopyFolder = At("copies") }));
        vm.SaveSeveralCommand.Execute();
        using var window = ui.Shown!;
        window.Folder = At("out");
        window.AddOpenCommand.Execute();
        Assert.Equal("Orders of the week", Assert.Single(window.Guides).Name);
        Tick(window, ExportFormat.Text, ExportFormat.Docx);
        Assert.True(await window.SaveAsync(), window.Problem);
        await Finished();
        Assert.Contains("Choose Save", await File.ReadAllTextAsync(At("out", "Orders of the week.txt")));
        Assert.Equal(new[] { "Orders of the week.docx", "Orders of the week.txt" }, Directory.GetFiles(At("copies")).Select(Path.GetFileName).Order());
        Assert.Empty(_messages.Errors);
        Assert.Equal(RecorderState.Review, vm.State);
        Assert.False(vm.IsWorking);
    }

    [Fact]
    public async Task Closing_asks_while_files_are_still_made()
    {
        var (vm, _, _) = App(new Ui());
        _work.Queue.Pause();
        var guide = await GuideSaverTests.Project(At("Order.ctrail"), "Open the page");
        _work.Queue.Add(guide, At("Order.txt"), form: "txt");
        _work.Start();
        await Done(() => vm.IsWorking);
        _messages.YesNoAnswer = false;
        Assert.False(await vm.RequestCloseAsync());
        Assert.Contains("still being made", Assert.Single(_messages.Questions));
        Assert.True(vm.IsWorking);
        _messages.YesNoAnswer = true;
        Assert.True(await vm.RequestCloseAsync());
        Assert.False(vm.IsWorking);
        Assert.Equal(RenderState.Waiting, Assert.Single(_work.Queue.Jobs).State);
    }

    [Theory]
    [InlineData(ThemeVariant.ModernLight), InlineData(ThemeVariant.ModernDark), InlineData(ThemeVariant.Classic), InlineData(ThemeVariant.Contrast)]
    public void The_window_is_drawn(ThemeVariant variant) => StaTest.Run(() =>
    {
        _work.Queue.Pause();
        foreach (var (name, form) in new[] { ("Order", "docx"), ("Order", "pdf"), ("Invoice", "mp4"), ("Mail", "txt") }) _work.Queue.Add(At(name + ".ctrail"), At("out", name + "." + form), form: form);
        int n = 0;
        var ready = new ManualResetEventSlim();
        _work.Queue.Resume();
        var stop = new CancellationTokenSource();
        var work = Task.Run(() => _work.Queue.WorkAsync(async (job, progress, ct) =>
        {
            if (++n == 1) return "3 steps";
            if (job.Name == "Mail.ctrail") throw new LookFirstException("2 places look private: e-mail address (steps 2 and 3)");
            if (n == 2) throw new IOException("The file is open in another program.");
            progress.Report(0.42);
            _work.Queue.Move(_work.Queue.Jobs[3].Id, 0);
            ready.Set();
            await Task.Delay(Timeout.Infinite, ct);
            return null;
        }, stop.Token));
        Assert.True(ready.Wait(TimeSpan.FromMinutes(3)), "the work did not get that far in three minutes");
        var vm = Window(new Open("Orders of the week"));
        Tick(vm, ExportFormat.Docx, ExportFormat.Pdf);
        File.WriteAllText(At("Order.ctrail"), "");
        File.WriteAllText(At("Invoice.ctrail"), "");
        vm.Add(new[] { At("Order.ctrail"), At("Invoice.ctrail") });
        vm.AddOpenCommand.Execute();
        var view = new SaveSeveralView { DataContext = vm };
        ReviewRenderingTests.Snapshot(variant, "save-several", 880, 680, view);
        view.DataContext = null;
        vm.Dispose();
        stop.Cancel();
        _ = work.ContinueWith(_ => { }, TaskScheduler.Default);
    });
}
