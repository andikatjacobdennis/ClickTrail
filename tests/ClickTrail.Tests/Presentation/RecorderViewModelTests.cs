using Prism.Services.Dialogs;
using ClickTrail.Core.Model;
using ClickTrail.Core.Recording;
using ClickTrail.Core.Settings;
using ClickTrail.Core.State;
using ClickTrail.Core.Storage;
using ClickTrail.Export;
using ClickTrail.Presentation.Services;
using ClickTrail.Presentation.ViewModels;
using Xunit;

namespace ClickTrail.Tests.Presentation;

internal sealed class FakeRecordingService : IRecordingService
{
    public RecordingSession? Session { get; private set; }
    public bool IsObserving { get; private set; }
    public int Starts, Pauses, Resumes, Stops;
    public List<CommentInput> Comments { get; } = new();
    public bool MayKeepTexts { get; set; } = true;
    public bool? ClosedWithDelete;
    public TaskCompletionSource? StartGate;
    public Exception? StartError;

    public event EventHandler<RecordedStep>? StepRecorded;
    public event EventHandler<Exception>? PipelineFaulted;
    public event EventHandler<Exception>? ObservationFailed;
    public event EventHandler<ClickTrail.Core.Imaging.LiveClick>? ClickObserved;
    public RecordingSession? Reviewed;
    public void OpenForReview(RecordingSession session) { Reviewed = session; Session = session; }
    public void RaiseObservationFailed() => ObservationFailed?.Invoke(this, new InvalidOperationException("hook thread died"));
    public void RaiseClick(ClickTrail.Core.Imaging.LiveClick c) => ClickObserved?.Invoke(this, c);

    public async Task StartAsync()
    {
        Starts++;
        if (StartGate is not null) await StartGate.Task;
        if (StartError is not null) throw StartError;
        Session = new RecordingSession { StartedAt = DateTimeOffset.Now };
        IsObserving = true;
    }

    public Task PauseAsync() { Pauses++; IsObserving = false; return Task.CompletedTask; }
    public Task ResumeAsync() { Resumes++; IsObserving = true; return Task.CompletedTask; }

    public Task<RecordingSession> StopAsync()
    {
        Stops++;
        IsObserving = false;
        Session!.EndedAt = DateTimeOffset.Now;
        Session.Steps.Add(new RecordedStep { Number = 1, Description = "User left-clicked", ScreenshotStatus = ScreenshotStatus.Disabled });
        StepRecorded?.Invoke(this, Session.Steps[0]);
        return Task.FromResult(Session);
    }

    public Task AddCommentAsync(CommentInput comment) { Comments.Add(comment); return Task.CompletedTask; }

    public void CloseSession(bool deleteData)
    {
        ClosedWithDelete = deleteData;
        Session = null;
    }

    public Task ShutdownAsync() => Task.CompletedTask;
    public void RaiseFault() => PipelineFaulted?.Invoke(this, new IOException("x"));
    public void RaiseStep() => StepRecorded?.Invoke(this, new RecordedStep { Number = 1, Description = "User left-clicked" });
}

internal sealed class FakeExporter : IExportService
{
    public List<ExportRequest> Requests { get; } = new();
    public Exception? Error;
    public TaskCompletionSource? Gate;
    public Action<IProgress<int>>? Working;

    public async Task<ExportResult> ExportAsync(ExportRequest request, IProgress<int>? progress = null, CancellationToken cancellationToken = default)
    {
        Requests.Add(request);
        if (progress is not null) Working?.Invoke(progress);
        if (Gate is not null) await Gate.Task.WaitAsync(cancellationToken);
        if (Error is not null) throw Error;
        return new ExportResult(request.DestinationPath, 0, 0);
    }
}

internal sealed class FakeMessages : IMessageService
{
    public List<string> Errors { get; } = new();
    public Queue<PromptResult> Answers { get; } = new();
    public bool YesNoAnswer = true;
    public int Prompts;
    public void ShowError(string message) => Errors.Add(message);
    public List<string> Told { get; } = new();
    public void ShowInformation(string message) => Told.Add(message);
    public PromptResult AskYesNoCancel(string message) { Prompts++; Questions.Add(message); return Answers.Count > 0 ? Answers.Dequeue() : PromptResult.Cancel; }
    public List<string> Questions { get; } = new();
    public bool AskYesNo(string message) { Prompts++; Questions.Add(message); return YesNoAnswer; }
}

internal sealed class FakeFiles : IFileDialogService
{
    public SaveChoice? Choice = new("C:\\out\\Rec.md", ExportFormat.Markdown, false);
    public int Shown;
    public string? LastInitialPath;
    public SaveChoice? ShowSaveDialog(string defaultFileName, string? initialPath) { Shown++; LastInitialPath = initialPath; return Choice; }
    public string? BrowseOutputLocation(string? current) => null;
    public string? OpenPath;
    public string? ShowOpenDialog(string filter) => OpenPath;
    public string[]? OpenPaths;
    public IReadOnlyList<string> ShowOpenSeveral(string filter) => OpenPaths ?? Array.Empty<string>();
    public string? SaveFilePath;
    public string? ShowSaveFileDialog(string filter, string defaultFileName) => SaveFilePath;
    public string? FolderPath;
    public string? ShowFolderDialog(string title, string? initial) => FolderPath;
}

internal sealed class FakeCommentUi : ICommentUi
{
    public CommentOutcome? Outcome = new("Note", new PixelRect(10, 10, 20, 20), new PixelPoint(0, 0));
    public Func<Task>? DuringComment;
    public async Task<CommentOutcome?> RunAsync()
    {
        if (DuringComment is not null) await DuringComment();
        return Outcome;
    }
}

internal sealed class FakeDialogs : IDialogService
{
    public List<string> Shown { get; } = new();
    public void Show(string name, IDialogParameters parameters, Action<IDialogResult> callback) => Shown.Add(name);
    public void Show(string name, IDialogParameters parameters, Action<IDialogResult> callback, string windowName) => Shown.Add(name);
    /// <summary>What is done while a window is open; it is closed afterwards.</summary>
    public Action? WhileShown { get; set; }
    public void ShowDialog(string name, IDialogParameters parameters, Action<IDialogResult> callback)
    {
        Shown.Add(name);
        if (WhileShown is null) return;
        WhileShown();
        callback(new DialogResult());
    }
    public void ShowDialog(string name, IDialogParameters parameters, Action<IDialogResult> callback, string windowName) => Shown.Add(name);
}

internal sealed class FakeOverlay : ILiveClickOverlay
{
    public bool IsCaptureExclusionSupported => true;
    public bool IsActive { get; private set; }
    public int Activations, Deactivations;
    public List<ClickTrail.Core.Imaging.LiveClick> Shown { get; } = new();
    public void Activate(ClickTrail.Core.Settings.ClickVisualizationSettings settings) { Activations++; IsActive = settings.ShowLiveIndicators || settings.ShowCursorHalo; }
    public void Deactivate() { Deactivations++; IsActive = false; }
    public void Show(ClickTrail.Core.Imaging.LiveClick click) { if (IsActive) Shown.Add(click); }
    public void Dispose() { IsActive = false; }
}

internal sealed class FakeEditor : ClickTrail.Core.Editing.ISessionEditor
{
    public List<int> Removed { get; } = new();
    public List<(int Step, IReadOnlyList<PixelRect> Rects)> Redactions { get; } = new();
    public bool RemoveStep(RecordingSession session, int stepNumber)
    {
        Removed.Add(stepNumber);
        session.Steps.RemoveAll(s => s.Number == stepNumber);
        for (int i = 0; i < session.Steps.Count; i++) session.Steps[i].Number = i + 1;
        session.IsSaved = false;
        return true;
    }
    public bool Redact(RecordingSession session, int stepNumber, IReadOnlyList<PixelRect> imageRects)
    {
        Redactions.Add((stepNumber, imageRects));
        session.Steps.First(s => s.Number == stepNumber).RedactedAreas += imageRects.Count;
        session.IsSaved = false;
        return true;
    }
}

internal sealed class NullShell : IShellService
{
    public bool OpenHelp() { HelpOpened++; return HelpWorks; }
    public int HelpOpened { get; private set; }
    public bool HelpWorks { get; set; } = true;
    public List<string> Opened { get; } = new();
    public List<string> Revealed { get; } = new();
    public void OpenFile(string path) => Opened.Add(path);
    public void ShowInFolder(string path) => Revealed.Add(path);
    public List<(string Program, string Arguments)> Runs { get; } = new();
    public List<(string Subject, string Attachment)> Mails { get; } = new();
    public bool Run(string program, string arguments) { Runs.Add((program, arguments)); return true; }
    public List<(string Path, string? Program)> Pictures { get; } = new();
    public bool PicturesOpen { get; set; } = true;
    public bool EditPicture(string path, string? program) { Pictures.Add((path, program)); return PicturesOpen; }
    /// <summary>Set to keep the message "open" until the test completes it.</summary>
    public TaskCompletionSource<bool>? MailWindow { get; set; }
    public Task<bool> ComposeMailAsync(string subject, string body, string attachment)
    {
        Mails.Add((subject, attachment));
        return MailWindow?.Task ?? Task.FromResult(true);
    }
}

public class RecorderViewModelTests
{
    private readonly FakeRecordingService _rec = new();
    private readonly FakeExporter _exporter = new();
    private readonly FakeMessages _messages = new();
    private readonly FakeFiles _files = new();
    private readonly FakeCommentUi _comments = new();
    private readonly FakeDialogs _dialogs = new();
    private readonly FakeOverlay _overlay = new();
    private readonly FakeEditor _editor = new();
    private readonly TempDir _dir = new();
    private readonly FileRecordingStore _store;
    private readonly InMemorySettingsService _settings = new();
    private readonly RecorderViewModel _vm;

    public RecorderViewModelTests()
    {
        _store = new FileRecordingStore(_dir.Path);
        _vm = new RecorderViewModel(_rec, _settings, _exporter, _store,
            new FakeCapture(), _comments, _messages, _files, _dialogs, new NullShell(), new FakeClock(), _overlay, _editor);
    }

    private async Task ToReview()
    {
        await _vm.StartAsync();
        await _vm.StopAsync();
        Assert.Equal(RecorderState.Review, _vm.State);
    }

    [Fact]
    public void Idle_command_availability()
    {
        Assert.True(_vm.PrimaryCommand.CanExecute());
        Assert.Equal("Start Record", _vm.PrimaryText);
        Assert.False(_vm.StopCommand.CanExecute());
        Assert.False(_vm.AddCommentCommand.CanExecute());
        Assert.False(_vm.SaveCommand.CanExecute());
        Assert.True(_vm.SettingsCommand.CanExecute());
        Assert.Equal("ClickTrail", _vm.Title);
        Assert.False(_vm.IsReviewMode);
    }

    [Fact]
    public async Task Recording_and_paused_availability_and_titles()
    {
        await _vm.StartAsync();
        Assert.Equal("ClickTrail - Recording Now", _vm.Title);
        Assert.Equal("Pause Record", _vm.PrimaryText);
        Assert.Equal(PrimaryAction.Pause, _vm.PrimaryAction);
        Assert.True(_vm.StopCommand.CanExecute());
        Assert.True(_vm.AddCommentCommand.CanExecute());
        Assert.False(_vm.SettingsCommand.CanExecute());

        await _vm.RunPrimaryAsync();
        Assert.Equal(RecorderState.Paused, _vm.State);
        Assert.Equal("Resume Record", _vm.PrimaryText);
        Assert.Equal("ClickTrail - Recording Paused", _vm.Title);
        Assert.Equal(1, _rec.Pauses);

        await _vm.RunPrimaryAsync();
        Assert.Equal(RecorderState.Recording, _vm.State);
        Assert.Equal(1, _rec.Resumes);
    }

    [Fact]
    public async Task Rapid_start_clicks_start_only_once()
    {
        _rec.StartGate = new TaskCompletionSource();
        var first = _vm.StartAsync();
        Assert.False(_vm.PrimaryCommand.CanExecute());
        var second = _vm.StartAsync();
        var third = _vm.RunPrimaryAsync();
        _rec.StartGate.SetResult();
        await Task.WhenAll(first, second, third);
        Assert.Equal(1, _rec.Starts);
        Assert.Equal(RecorderState.Recording, _vm.State);
    }

    [Fact]
    public async Task Start_failure_returns_to_idle_with_an_error()
    {
        _rec.StartError = new InvalidOperationException("hooks unavailable");
        await _vm.StartAsync();
        Assert.Equal(RecorderState.Idle, _vm.State);
        Assert.Contains("hooks unavailable", Assert.Single(_messages.Errors));
    }

    [Fact]
    public async Task Stop_opens_review_with_steps()
    {
        await ToReview();
        Assert.True(_vm.IsReviewMode);
        Assert.Single(_vm.ReviewSteps);
        Assert.IsType<ReviewHeaderViewModel>(_vm.ReviewItems[0]);
        Assert.IsType<StepViewModel>(_vm.ReviewItems[^1]); // details sit under each step; there is no end section
        Assert.True(_vm.SaveCommand.CanExecute());
        Assert.True(_vm.NewRecordingCommand.CanExecute());
        Assert.Equal(1, _vm.RecordedStepCount);
    }

    [Fact]
    public async Task Screenshot_command_accepts_any_review_item_without_throwing()
    {
        // Recycled list containers can briefly bind the header or details item as the command parameter.
        await ToReview();
        StepViewModel? opened = null;
        _vm.ScreenshotRequested += (_, s) => opened = s.Step;
        foreach (var item in _vm.ReviewItems.Append(null!).Append("unexpected"))
        {
            var ex = Record.Exception(() =>
            {
                Assert.False(_vm.ShowScreenshotCommand.CanExecute(item)); // the fake step has no screenshot
                _vm.ShowScreenshotCommand.Execute(item);
            });
            Assert.Null(ex);
        }
        Assert.Null(opened);
    }

    [Fact]
    public async Task Add_comment_pauses_observation_and_resumes_after()
    {
        await _vm.StartAsync();
        _comments.DuringComment = () =>
        {
            Assert.Equal(RecorderState.Commenting, _vm.State);
            Assert.False(_rec.IsObserving);
            Assert.False(_vm.StopCommand.CanExecute());
            return Task.CompletedTask;
        };
        await _vm.AddCommentAsync();
        Assert.Equal(RecorderState.Recording, _vm.State);
        Assert.True(_rec.IsObserving);
        var c = Assert.Single(_rec.Comments);
        Assert.Equal("Note", c.Text);
        Assert.Equal(new PixelRect(10, 10, 20, 20), c.Region);
        Assert.NotNull(c.Frame);
        c.Frame!.Dispose();
    }

    [Fact]
    public async Task Cancelled_comment_adds_nothing_and_returns_to_paused()
    {
        await _vm.StartAsync();
        await _vm.PauseAsync();
        _comments.Outcome = null;
        await _vm.AddCommentAsync();
        Assert.Empty(_rec.Comments);
        Assert.Equal(RecorderState.Paused, _vm.State);
        Assert.Equal(0, _rec.Resumes);
    }

    [Fact]
    public async Task Comment_with_capture_disabled_has_no_frame()
    {
        _settings.TryUpdate(new RecorderSettings { EnableScreenCapture = false });
        await _vm.StartAsync();
        await _vm.AddCommentAsync();
        Assert.Null(Assert.Single(_rec.Comments).Frame);
    }

    [Fact]
    public async Task Save_exports_and_marks_saved()
    {
        await ToReview();
        Assert.True(await _vm.SaveAsync());
        var req = Assert.Single(_exporter.Requests);
        Assert.Equal(ExportFormat.Markdown, req.Format);
        Assert.True(_rec.Session!.IsSaved);
        Assert.Equal(RecorderState.Review, _vm.State);
    }

    [Fact]
    public async Task Save_dialog_cancel_changes_nothing()
    {
        await ToReview();
        _files.Choice = null;
        Assert.False(await _vm.SaveAsync());
        Assert.Empty(_exporter.Requests);
        Assert.False(_rec.Session!.IsSaved);
    }

    [Fact]
    public async Task Export_failure_is_shown_and_review_remains()
    {
        await ToReview();
        _exporter.Error = new ExportException(ExportError.DestinationExists, "A folder named \"Rec\" already exists.");
        Assert.False(await _vm.SaveAsync());
        Assert.Contains("already exists", Assert.Single(_messages.Errors));
        Assert.Equal(RecorderState.Review, _vm.State);
        Assert.False(_rec.Session!.IsSaved);
    }

    [Fact]
    public async Task New_recording_with_unsaved_session_can_be_cancelled()
    {
        await ToReview();
        _messages.Answers.Enqueue(PromptResult.Cancel);
        await _vm.NewRecordingAsync();
        Assert.Equal(RecorderState.Review, _vm.State);
        Assert.Null(_rec.ClosedWithDelete);
    }

    [Fact]
    public async Task New_recording_discarding_unsaved_session_starts_recording()
    {
        await ToReview();
        _messages.Answers.Enqueue(PromptResult.No);
        await _vm.NewRecordingAsync();
        Assert.True(_rec.ClosedWithDelete);
        Assert.Equal(RecorderState.Recording, _vm.State);
        Assert.Equal(2, _rec.Starts);
        Assert.Empty(_vm.ReviewItems);
    }

    [Fact]
    public async Task New_recording_after_save_does_not_prompt()
    {
        await ToReview();
        await _vm.SaveAsync();
        await _vm.NewRecordingAsync();
        Assert.Equal(0, _messages.Prompts);
        Assert.Equal(RecorderState.Recording, _vm.State);
    }

    [Fact]
    public async Task Close_when_idle_is_allowed() => Assert.True(await _vm.RequestCloseAsync());

    [Fact]
    public async Task Close_while_recording_can_discard()
    {
        await _vm.StartAsync();
        _messages.Answers.Enqueue(PromptResult.No);
        Assert.True(await _vm.RequestCloseAsync());
        Assert.Equal(1, _rec.Stops);
        Assert.True(_rec.ClosedWithDelete);
    }

    [Fact]
    public async Task Close_while_recording_can_be_cancelled_and_recording_continues()
    {
        await _vm.StartAsync();
        _messages.Answers.Enqueue(PromptResult.Cancel);
        Assert.False(await _vm.RequestCloseAsync());
        Assert.Equal(RecorderState.Recording, _vm.State);
        Assert.Equal(0, _rec.Stops);
    }

    [Fact]
    public async Task Close_while_recording_and_saving_closes_only_after_save()
    {
        await _vm.StartAsync();
        _messages.Answers.Enqueue(PromptResult.Yes);
        Assert.True(await _vm.RequestCloseAsync());
        Assert.Single(_exporter.Requests);
        Assert.True(_rec.ClosedWithDelete);
    }

    [Fact]
    public async Task Close_unsaved_review_and_cancel_save_dialog_keeps_window()
    {
        await ToReview();
        _messages.Answers.Enqueue(PromptResult.Yes);
        _files.Choice = null;
        Assert.False(await _vm.RequestCloseAsync());
        Assert.Equal(RecorderState.Review, _vm.State);
        Assert.Null(_rec.ClosedWithDelete);
    }

    [Fact]
    public async Task Close_during_export_cancels_it_after_confirmation()
    {
        await ToReview();
        _exporter.Gate = new TaskCompletionSource();
        var save = _vm.SaveAsync();
        Assert.Equal(RecorderState.Exporting, _vm.State);
        Assert.False(_vm.SaveCommand.CanExecute());
        _messages.YesNoAnswer = true;
        _messages.Answers.Enqueue(PromptResult.No); // then: discard the unsaved recording
        Assert.True(await _vm.RequestCloseAsync());
        Assert.False(await save);
        Assert.True(_rec.ClosedWithDelete);
    }

    [Fact]
    public async Task Saving_a_video_shows_all_its_frames_and_the_time_left_in_the_title()
    {
        await ToReview();
        _files.Choice = new SaveChoice("C:\\out\\Rec.mp4", ExportFormat.Mp4, false);
        _exporter.Gate = new TaskCompletionSource();
        _exporter.Working = p => Assert.IsAssignableFrom<ClickTrail.Core.Video.IRenderProgress>(p).Begin("frames", "frames", 5400);
        var save = _vm.SaveAsync();
        const string expected = "ClickTrail - Saving (video frame 0 of 5,400, 0%, working out the time left)";
        for (int i = 0; i < 100 && _vm.Title != expected; i++) await Task.Delay(20);
        Assert.Equal(expected, _vm.Title);
        _exporter.Gate.SetResult();
        Assert.True(await save);
    }

    [Fact]
    public async Task Pipeline_fault_is_reported_once()
    {
        await _vm.StartAsync();
        _rec.RaiseFault();
        _rec.RaiseFault();
        Assert.Single(_messages.Errors);
    }

    [Fact]
    public void Settings_and_about_open_dialogs()
    {
        _vm.SettingsCommand.Execute();
        _vm.AboutCommand.Execute();
        Assert.Equal(new[] { DialogNames.Settings, DialogNames.About }, _dialogs.Shown);
    }

    [Fact]
    public void Comment_frame_is_chosen_by_region_monitor()
    {
        var left = new CaptureResult(FakeCapture.NewFrame(new PixelRect(-1920, 0, 1920, 1080)), null);
        var right = new CaptureResult(FakeCapture.NewFrame(new PixelRect(0, 0, 2560, 1440)), null);
        var (frame, failure) = RecorderViewModel.PickCommentFrame(new[] { left, right },
            new CommentOutcome("x", new PixelRect(-500, 100, 50, 50), new PixelPoint(100, 100)));
        Assert.Same(left.Frame, frame);
        Assert.Null(failure);
        (frame, _) = RecorderViewModel.PickCommentFrame(new[] { left, right }, new CommentOutcome("x", null, new PixelPoint(100, 100)));
        Assert.Same(right.Frame, frame);
        left.Frame!.Dispose();
        right.Frame!.Dispose();
    }
}

public class SettingsViewModelTests
{
    [Fact]
    public void Invalid_count_is_rejected_and_not_applied()
    {
        var settings = new InMemorySettingsService();
        var vm = new SettingsViewModel(settings, new FakeFiles(), new FakeMessages()) { RecentCaptureCount = "abc" };
        Assert.NotEmpty(vm.Apply());
        vm.RecentCaptureCount = "0";
        Assert.NotEmpty(vm.Apply());
        Assert.Equal(25, settings.Current.RecentScreenCaptureCount);
    }

    [Fact]
    public void Valid_values_are_applied()
    {
        var settings = new InMemorySettingsService();
        var vm = new SettingsViewModel(settings, new FakeFiles(), new FakeMessages())
        {
            RecentCaptureCount = "10",
            DisableScreenCapture = true,
        };
        Assert.Empty(vm.Apply());
        Assert.Equal(10, settings.Current.RecentScreenCaptureCount);
        Assert.False(settings.Current.EnableScreenCapture);
        Assert.Equal("ClickTrail Settings", vm.Title);
    }
}
