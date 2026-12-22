using System.Collections.ObjectModel;
using Prism.Commands;
using Prism.Mvvm;
using Prism.Services.Dialogs;
using ClickTrail.Core.Editing;
using ClickTrail.Core.Imaging;
using ClickTrail.Core.Model;
using ClickTrail.Core.Recording;
using ClickTrail.Core.Settings;
using ClickTrail.Core.State;
using ClickTrail.Core.Storage;
using ClickTrail.Core.Text;
using ClickTrail.Export;
using ClickTrail.Presentation.Services;

namespace ClickTrail.Presentation.ViewModels;

public enum PrimaryAction { Start, Pause, Resume }

/// <summary>
/// The recorder shell: toolbar commands, review document and the save flow. All state changes go through
/// <see cref="RecorderStateMachine"/>; commands are disabled while an asynchronous operation is in progress so
/// rapid repeated clicks cannot start duplicate operations.
/// </summary>
public sealed class RecorderViewModel : BindableBase
{
    public const string AppTitle = "ClickTrail";

    private readonly IRecordingService _recording;
    private readonly ISettingsService _settings;
    private readonly IExportService _exporter;
    private readonly IRecordingStore _store;
    private readonly IScreenCaptureService _capture;
    private readonly ICommentUi _commentUi;
    private readonly IMessageService _messages;
    private readonly IFileDialogService _files;
    private readonly IDialogService _dialogs;
    private readonly IShellService _shell;
    private readonly IClock _clock;
    private readonly ILiveClickOverlay _overlay;
    private readonly ISessionEditor _editor;
    private readonly IReviewEditor _review;
    private readonly IStepEditUi _editUi;
    private readonly IClipboardService? _clipboard;
    private readonly ICountdownUi? _countdown;
    private readonly OrganizationPolicy _policy;
    private readonly ClickTrail.Core.Video.IScreenVideoRecorder? _screenVideo;
    private long _videoStartTimestamp;
    private long _videoPausedAt;
    private readonly List<ClickTrail.Core.Video.VideoPause> _videoPauses = new();
    private string? _videoPath;

    /// <summary>A screen video is being recorded with the steps.</summary>
    public bool IsRecordingVideo => _screenVideo?.IsRecording == true;

    /// <summary>The review's recording has a screen video that can be saved.</summary>
    public bool HasScreenVideo => _recording.Session is { ScreenVideoFile: { } f } s && _store.FolderOf(s.Id) is { } folder
                                  && File.Exists(Path.Combine(folder, f));

    private double SecondsSince(long timestamp) => (_clock.Timestamp - timestamp) / (double)_clock.Frequency;

    /// <summary>Starts the screen video when Settings asks for one; failures never stop the step recording.</summary>
    private void StartScreenVideo()
    {
        var options = _settings.Current.Video ?? ClickTrail.Core.Video.VideoOptions.Defaults;
        if (_screenVideo is null || !options.RecordScreen || _recording.Session is not { } session || _store.FolderOf(session.Id) is not { } folder) return;
        try
        {
            var area = VideoArea();
            _videoPath = Path.Combine(folder, "screen.mp4");
            _videoPauses.Clear();
            _videoStartTimestamp = _clock.Timestamp;
            _screenVideo.Start(_videoPath, area, options);
            RaisePropertyChanged(nameof(IsRecordingVideo));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException
                                       or System.Runtime.InteropServices.COMException)
        {
            _videoPath = null;
            _messages.ShowError("The screen video could not be started; the steps are recorded as usual.\n\n" + ex.Message);
        }
    }

    /// <summary>The area chosen on the Recording page, else the screen the pointer is on.</summary>
    private PixelRect VideoArea()
    {
        var r = _settings.Current.Recording ?? RecordingOptions.Defaults;
        var monitors = _capture.GetMonitorBounds();
        if (r.Scope == RecordScope.Region && r.ScopeRegion is { } region) return region;
        if (r.Scope == RecordScope.Monitor && r.ScopeMonitor < monitors.Count) return monitors[r.ScopeMonitor];
        var cursor = _capture.GetCursorPosition() ?? default;
        return monitors.FirstOrDefault(m => m.Contains(cursor), monitors.FirstOrDefault());
    }

    private async Task StopScreenVideoAsync(RecordingSession? session)
    {
        if (_screenVideo is not { IsRecording: true } || _videoPath is null) return;
        double seconds;
        try { seconds = await _screenVideo.StopAsync(); }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            _messages.ShowError("The screen video could not be finished.\n\n" + ex.Message);
            return;
        }
        finally
        {
            RaisePropertyChanged(nameof(IsRecordingVideo));
        }
        if (session is null || !File.Exists(_videoPath) || new FileInfo(_videoPath).Length == 0) return;
        session.ScreenVideoFile = Path.GetFileName(_videoPath);
        session.ScreenVideoSeconds = seconds;
        session.VideoPauses = _videoPauses.ToList();
        try { _store.Save(session); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        RaisePropertyChanged(nameof(HasScreenVideo));
    }

    /// <summary>Saves the screen video with chapters and captions placed where each step happened.</summary>
    /// <remarks>The video can be gigabytes: it is copied away from the window's thread, which stays responsive.</remarks>
    public async Task<bool> SaveScreenVideoAsync()
    {
        var session = _recording.Session;
        if (session?.ScreenVideoFile is not { } file || _store.FolderOf(session.Id) is not { } folder) return false;
        var source = Path.Combine(folder, file);
        if (!File.Exists(source)) return false;
        if (!_policy.AllowsFormat("mp4"))
        {
            _messages.ShowError("Your organisation does not allow saving videos.");
            return false;
        }
        var target = _files.ShowSaveFileDialog("MP4 video (*.mp4)|*.mp4", ExportNaming.DefaultRecordingName(session.StartedAt) + " - screen.mp4");
        if (target is null) return false;
        try
        {
            SetBusy(true);
            await Task.Run(() => ResilientIO.CopyAtomic(source, target));
            var plan = ClickTrail.Core.Video.VideoTimeline.Plan(session, session.ScreenVideoSeconds, session.VideoPauses);
            var stem = Path.Combine(Path.GetDirectoryName(target)!, Path.GetFileNameWithoutExtension(target));
            File.WriteAllText(stem + ".chapters.vtt", ClickTrail.Core.Video.VideoText.Chapters(plan));
            File.WriteAllText(stem + ".srt", ClickTrail.Core.Video.VideoText.Captions(plan));
            File.WriteAllText(stem + ".chapters.txt", ClickTrail.Core.Video.VideoText.Timestamps(plan));
            LastSavedPath = target;
            _recent?.Add(target);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _messages.ShowError("The video could not be saved.\n\n" + ex.Message);
            return false;
        }
        finally
        {
            SetBusy(false);
        }
    }

    /// <summary>The organisation's rules (none for most users).</summary>
    public OrganizationPolicy Policy => _policy;
    private readonly ClickTrail.Core.Privacy.ITextRecognizer? _ocr;
    private readonly IPrivacyUi? _privacyUi;
    private bool _privacyChecked; // the current review passed a check and was not edited since
    private string? _busyNote;
    private readonly UiState? _uiState;
    private int _recordingGeneration;
    private bool _autoStopping;
    private readonly RecentFiles? _recent;
    private string? _lastSavedPath;
    private string _searchText = "";
    private Guid _reviewSessionId;
    private Guid _cachedImagesFor;
    private readonly SynchronizationContext? _ui;
    private readonly RecorderStateMachine _machine = new();

    private bool _busy;
    private int _recordedStepCount;
    private bool _pipelineErrorShown;
    private bool _observationFailureHandled;
    private string? _saveProgress;
    private CancellationTokenSource? _exportCts;
    private Task<bool>? _exportTask;

    public RecorderViewModel(
        IRecordingService recording,
        ISettingsService settings,
        IExportService exporter,
        IRecordingStore store,
        IScreenCaptureService capture,
        ICommentUi commentUi,
        IMessageService messages,
        IFileDialogService files,
        IDialogService dialogs,
        IShellService shell,
        IClock clock,
        ILiveClickOverlay overlay,
        ISessionEditor editor,
        IStepEditUi? editUi = null,
        IReviewEditor? review = null,
        IClipboardService? clipboard = null,
        RecentFiles? recent = null,
        ICountdownUi? countdown = null,
        UiState? uiState = null,
        ClickTrail.Core.Privacy.ITextRecognizer? textRecognizer = null,
        IPrivacyUi? privacyUi = null,
        OrganizationPolicy? policy = null,
        ClickTrail.Core.Video.IScreenVideoRecorder? screenVideo = null)
    {
        _screenVideo = screenVideo;
        if (_screenVideo is not null)
            _screenVideo.Failed += (_, ex) => Post(() => messages.ShowError("The screen video stopped recording; the steps are still being recorded.\n\n" + ex.Message));
        _policy = policy ?? (settings as PolicySettingsService)?.Policy ?? OrganizationPolicy.None;
        _ocr = textRecognizer;
        _privacyUi = privacyUi;
        _countdown = countdown;
        _uiState = uiState;
        _clipboard = clipboard;
        _recent = recent;
        if (_recent is not null) _recent.Changed += (_, _) => Post(RefreshRecent);
        _review = review ?? new ReviewEditor(store);
        _editUi = editUi ?? NullStepEditUi.Instance;
        _overlay = overlay;
        _editor = editor;
        _recording = recording;
        _settings = settings;
        _exporter = exporter;
        _store = store;
        _capture = capture;
        _commentUi = commentUi;
        _messages = messages;
        _files = files;
        _dialogs = dialogs;
        _shell = shell;
        _clock = clock;
        _ui = SynchronizationContext.Current;

        _machine.StateChanged += (_, _) =>
        {
            UpdateOverlay();
            RaiseStateProperties();
        };
        _recording.StepRecorded += (_, _) => Post(() => { RecordedStepCount++; CheckStepLimit(); });
        if (_recording is IResourceAwareRecording resourceAware)
        {
            resourceAware.ResourceLevelChanged += (_, level) => Post(() =>
            {
                _resourceNotice = ResourcePolicy.Notice(level);
                RaisePropertyChanged(nameof(ResourceNotice));
                RaisePropertyChanged(nameof(Title));
            });
        }
        _recording.PipelineFaulted += (_, ex) => Post(() => OnPipelineFault(ex));
        _recording.ObservationFailed += (_, ex) => Post(() => _ = OnObservationFailedAsync(ex));
        _recording.ClickObserved += (_, click) => Post(() =>
        {
            // Dropped when the state changed in the meantime (paused, stopped, commenting).
            if (State == RecorderState.Recording && _settings.Current.Clicks.ShowLiveIndicators) _overlay.Show(click);
        });

        PrimaryCommand = new DelegateCommand(() => _ = RunPrimaryAsync(), () => CanPrimary);
        StartCommand = new DelegateCommand(() => _ = StartAsync(), () => CanFire(RecorderTrigger.Start));
        PauseCommand = new DelegateCommand(() => _ = PauseAsync(), () => CanFire(RecorderTrigger.Pause));
        ResumeCommand = new DelegateCommand(() => _ = ResumeAsync(), () => CanFire(RecorderTrigger.Resume));
        StopCommand = new DelegateCommand(() => _ = StopAsync(), () => CanFire(RecorderTrigger.Stop));
        AddCommentCommand = new DelegateCommand(() => _ = AddCommentAsync(), () => CanFire(RecorderTrigger.BeginComment));
        NewRecordingCommand = new DelegateCommand(() => _ = NewRecordingAsync(), () => !_busy && State == RecorderState.Review);
        SaveCommand = new DelegateCommand(() => _ = SaveAsync(), () => CanFire(RecorderTrigger.BeginExport));
        SettingsCommand = new DelegateCommand(ShowSettings, () => !_busy && State is RecorderState.Idle or RecorderState.Review);
        HelpCommand = new DelegateCommand(OpenHelp);
        AboutCommand = new DelegateCommand(() => _dialogs.ShowDialog(DialogNames.About, new DialogParameters(), _ => { }));
        ShortcutsCommand = new DelegateCommand(() => _dialogs.ShowDialog(DialogNames.Shortcuts, new DialogParameters(), _ => { }));
        // Typed as object: the review list recycles item containers, so during a container swap the bound
        // CommandParameter can briefly be another review item (header/details). A DelegateCommand<StepViewModel>
        // would throw InvalidCastException in CanExecute at that moment.
        ShowScreenshotCommand = new DelegateCommand<object>(
            p => { if (p is StepViewModel s && s.HasScreenshot) ScreenshotRequested?.Invoke(this, new ScreenshotRequest(s, Redact: false)); },
            p => p is StepViewModel { HasScreenshot: true });
        RedactCommand = new DelegateCommand<object>(
            p => { if (p is StepViewModel s && CanEdit && s.HasScreenshot) ScreenshotRequested?.Invoke(this, new ScreenshotRequest(s, Redact: true)); },
            p => CanEdit && p is StepViewModel { HasScreenshot: true });
        EditImageCommand = new DelegateCommand<object>(
            p => { if (p is StepViewModel s && CanEdit && s.HasScreenshot) ScreenshotRequested?.Invoke(this, new ScreenshotRequest(s, Redact: false, Tool: EditTool.Arrow)); },
            p => CanEdit && p is StepViewModel { HasScreenshot: true });
        ReplaceScreenshotCommand = new DelegateCommand<object>(p => { if (p is StepViewModel s) Post(() => ReplaceScreenshotFromFile(s)); },
            p => CanEdit && p is StepViewModel { IsNote: false });
        RetakeScreenshotCommand = new DelegateCommand<object>(p => { if (p is StepViewModel s) _ = RetakeScreenshotAsync(s); },
            p => CanEdit && p is StepViewModel { IsNote: false });
        PasteScreenshotCommand = new DelegateCommand<object>(p => { if (p is StepViewModel s) PasteScreenshot(s); },
            p => CanEdit && p is StepViewModel { IsNote: false });
        RevertImageCommand = new DelegateCommand<object>(p => { if (p is StepViewModel s) _ = RevertImageAsync(s); },
            p => CanEdit && p is StepViewModel s && CanRevertImage(s));
        MergeWithNextCommand = new DelegateCommand<object>(p => { if (p is StepViewModel s) MergeWithNext(s); },
            p => CanEdit && p is StepViewModel s && s.Number < (_recording.Session?.Steps.Count ?? 0));
        SplitStepCommand = new DelegateCommand<object>(p => { if (p is StepViewModel s) SplitStep(s); }, p => CanEdit && p is StepViewModel);
        ToggleIncludeCommand = new DelegateCommand<object>(p => { if (p is StepViewModel s) SetIncluded(s, !s.IsIncluded); }, p => CanEdit && p is StepViewModel);
        // Posted, not run inline: a Hyperlink's UI Automation Invoke is synchronous, so showing the modal confirmation
        // inside it would block screen readers and other automation clients until the dialog closes.
        RemoveStepCommand = new DelegateCommand<object>(p => { if (p is StepViewModel s) Post(() => RemoveStep(s)); }, p => CanEdit && p is StepViewModel);

        EditStepCommand = new DelegateCommand<object>(p => { if (p is StepViewModel s) Post(() => EditStep(s)); }, p => CanEdit && p is StepViewModel);
        MoveUpCommand = new DelegateCommand<object>(p => { if (p is StepViewModel s) MoveStep(s, -1); },
            p => CanEdit && p is StepViewModel { Number: > 1 });
        MoveDownCommand = new DelegateCommand<object>(p => { if (p is StepViewModel s) MoveStep(s, +1); },
            p => CanEdit && p is StepViewModel s && s.Number < (_recording.Session?.Steps.Count ?? 0));
        AddNoteCommand = new DelegateCommand<object>(p => Post(() => AddNote(p as StepViewModel)), _ => CanEdit);
        EditDetailsCommand = new DelegateCommand(() => Post(() => EditDetails()), () => CanEdit);
        CopyGuideCommand = new DelegateCommand(() => CopyGuide(), () => State == RecorderState.Review && _recording.Session is not null);
        CopyStepCommand = new DelegateCommand<object>(p => { if (p is StepViewModel s) CopyStep(s); }, p => p is StepViewModel);
        OpenSavedCommand = new DelegateCommand(() => { if (_lastSavedPath is { } p) _shell.OpenFile(p); }, () => _lastSavedPath is not null);
        ShowSavedInFolderCommand = new DelegateCommand(() => { if (_lastSavedPath is { } p) _shell.ShowInFolder(p); }, () => _lastSavedPath is not null);
        OpenProjectCommand = new DelegateCommand(() => _ = BrowseAndOpenProjectAsync(), () => CanOpenProject);
        OpenRecentCommand = new DelegateCommand<object>(p => { if (p is string path) _ = OpenProjectAsync(path); }, _ => CanOpenProject);
        RefreshRecent();
        CaptureNowCommand = new DelegateCommand(() => _ = CaptureNowAsync(), () => State == RecorderState.Recording);
        PaletteCommand = new DelegateCommand(() => PaletteRequested?.Invoke(this, EventArgs.Empty), () => !_busy);
        TourCommand = new DelegateCommand(() => TourRequested?.Invoke(this, EventArgs.Empty));
        DismissTipCommand = new DelegateCommand(DismissTip, () => Tip is not null);
        CheckPrivacyCommand = new DelegateCommand(() => _ = CheckPrivacyAsync(beforeSave: false), () => CanEdit && _privacyUi is not null);
        RemoveIdentityCommand = new DelegateCommand(() => RemoveIdentity(), () => CanEdit);
        CopyForAiCommand = new DelegateCommand<object>(p => CopyForAi(p as ClickTrail.Export.Ai.PromptPacks.Pack ?? ClickTrail.Export.Ai.PromptPacks.All[0]),
            _ => State == RecorderState.Review && _recording.Session is not null && !_policy.DisableAiFeatures);
        DiagnosticsCommand = new DelegateCommand(() => SaveDiagnostics(), () => !_busy);
        StatisticsCommand = new DelegateCommand(ShowStatistics, () => State == RecorderState.Review && _recording.Session is not null);
        CompareCommand = new DelegateCommand(() => _ = CompareWithAsync(null), () => State == RecorderState.Review && _recording.Session is not null);
        EmailCommand = new DelegateCommand(() => _ = EmailAsync(), () => State == RecorderState.Review && _recording.Session is not null && !_mailOpen);
        SaveScreenVideoCommand = new DelegateCommand(() => _ = SaveScreenVideoAsync(), () => CanEdit && HasScreenVideo);
        WhatsNewCommand = new DelegateCommand(() => WhatsNewRequested?.Invoke(this, EventArgs.Empty));
        _settings.Changed += (_, _) => Post(() => RaisePropertyChanged(nameof(GlobalHotkeysEnabled)));
        UndoCommand = new DelegateCommand(() => Undo(), () => CanUndo);
        RedoCommand = new DelegateCommand(() => Redo(), () => CanRedo);
    }

    // ------------------------------------------------------------------ bindable state

    public RecorderState State => _machine.State;
    public RecorderStateMachine Machine => _machine;
    public bool IsBusy => _busy;

    private string? _resourceNotice;

    /// <summary>"screenshots paused: low memory" etc. while recording under resource pressure; shown in the title.</summary>
    public string? ResourceNotice => _resourceNotice;

    public string Title => State switch
    {
        RecorderState.Recording => AppTitle + " - Recording Now" + (_resourceNotice is null ? "" : " (" + _resourceNotice + ")"),
        RecorderState.Paused => AppTitle + " - Recording Paused",
        RecorderState.Commenting => _machine.StateBeforeComment == RecorderState.Paused
            ? AppTitle + " - Recording Paused"
            : AppTitle + " - Recording Now",
        RecorderState.Finalizing => AppTitle + " - Preparing Recording",
        RecorderState.Exporting => AppTitle + " - Saving" + (_saveProgress is null ? "" : " (" + _saveProgress + ")"),
        _ => AppTitle + (_busyNote is null ? "" : " - " + _busyNote),
    };

    /// <summary>Live indicators are shown only while actively recording; any other state hides them immediately.</summary>
    private void UpdateOverlay()
    {
        try
        {
            if (State == RecorderState.Recording) _overlay.Activate(_settings.Current.Clicks);
            else _overlay.Deactivate();
        }
        catch (Exception ex)
        {
            // Visual feedback is optional; recording must continue without it.
            System.Diagnostics.Debug.WriteLine("Click overlay unavailable: " + ex.Message);
        }
    }

    public bool IsReviewMode => State is RecorderState.Review or RecorderState.Exporting;

    public PrimaryAction PrimaryAction => State switch
    {
        RecorderState.Recording => PrimaryAction.Pause,
        RecorderState.Paused => PrimaryAction.Resume,
        RecorderState.Commenting when _machine.StateBeforeComment == RecorderState.Paused => PrimaryAction.Resume,
        RecorderState.Commenting => PrimaryAction.Pause,
        _ => PrimaryAction.Start,
    };

    public string PrimaryText => PrimaryAction switch
    {
        PrimaryAction.Pause => "Pause Record",
        PrimaryAction.Resume => "Resume Record",
        _ => "Start Record",
    };

    /// <summary>The main button's tooltip: title, keys and what it does.</summary>
    public string PrimaryTipTitle => PrimaryAction switch
    {
        PrimaryAction.Pause => "Pause recording",
        PrimaryAction.Resume => "Resume recording",
        _ => "Start recording",
    };

    public string PrimaryShortcut => PrimaryAction switch
    {
        PrimaryAction.Pause => "Alt+U",
        PrimaryAction.Resume => "Alt+S",
        _ => "Alt+A",
    };

    public string PrimaryToolTip => PrimaryAction switch
    {
        PrimaryAction.Pause => "Stop adding steps for a moment, for example while you type a password. Resume carries on in the same recording.",
        PrimaryAction.Resume => "Carry on adding steps to the same recording.",
        _ => "Each click becomes a step with a screenshot. Select Stop Record when you are done to review the steps.",
    };

    public int RecordedStepCount
    {
        get => _recordedStepCount;
        private set { if (SetProperty(ref _recordedStepCount, value)) RaisePropertyChanged(nameof(StatusLine)); }
    }

    public ObservableCollection<object> ReviewItems { get; } = new();

    public bool HasUnsavedRecording => _recording.Session is { IsSaved: false }
                                       && State is not RecorderState.Idle;

    // ------------------------------------------------------------------ commands

    public DelegateCommand PrimaryCommand { get; }
    public DelegateCommand StartCommand { get; }
    public DelegateCommand PauseCommand { get; }
    public DelegateCommand ResumeCommand { get; }
    public DelegateCommand StopCommand { get; }
    public DelegateCommand AddCommentCommand { get; }
    public DelegateCommand NewRecordingCommand { get; }
    public DelegateCommand SaveCommand { get; }
    public DelegateCommand SettingsCommand { get; }
    public DelegateCommand HelpCommand { get; }
    public DelegateCommand AboutCommand { get; }
    /// <summary>Opens the Keyboard shortcuts page (toolbar, Help menu, Settings, Ctrl+/).</summary>
    public DelegateCommand ShortcutsCommand { get; }
    public DelegateCommand<object> ShowScreenshotCommand { get; }
    public DelegateCommand<object> RedactCommand { get; }
    public DelegateCommand<object> RemoveStepCommand { get; }
    public DelegateCommand<object> EditImageCommand { get; }
    public DelegateCommand CaptureNowCommand { get; }
    public DelegateCommand CheckPrivacyCommand { get; }
    public DelegateCommand PaletteCommand { get; }
    public DelegateCommand TourCommand { get; }
    public DelegateCommand DismissTipCommand { get; }
    public event EventHandler? PaletteRequested;
    public event EventHandler? TourRequested;

    private ReviewTip? _tip;

    /// <summary>The tip shown above the review (null: none).</summary>
    public ReviewTip? Tip
    {
        get => _tip;
        private set
        {
            if (!SetProperty(ref _tip, value)) return;
            RaisePropertyChanged(nameof(HasTip));
            DismissTipCommand?.RaiseCanExecuteChanged();
        }
    }

    public bool HasTip => _tip is not null;

    private void RefreshTip()
    {
        var session = _recording.Session;
        Tip = session is null || State != RecorderState.Review ? null
            : ReviewTips.Choose(session, _privacyChecked, _settings.Current.Privacy?.CheckBeforeSaving ?? true,
                (_uiState?.Current.DismissedTips ?? Array.Empty<string>()).ToHashSet(StringComparer.Ordinal));
    }

    /// <summary>Hides the current tip for good and shows the next useful one, if any.</summary>
    private void DismissTip()
    {
        if (_tip is not { } tip) return;
        if (_uiState is null)
        {
            Tip = null;
            return;
        }
        _uiState.Update(s => s with { DismissedTips = s.DismissedTips.Append(tip.Id).Distinct().ToList() });
        RefreshTip();
    }

    /// <summary>Every command for the Ctrl+K palette (the palette shows only those that can run now).</summary>
    public IReadOnlyList<PaletteEntry> PaletteEntries()
    {
        var list = new List<PaletteEntry>
        {
            new("Recording", PrimaryText, "Alt+A / Alt+U / Alt+S", PrimaryCommand),
            new("Recording", "Stop recording and review", "Alt+O", StopCommand),
            new("Recording", "Highlight an area and add a comment", "Alt+C", AddCommentCommand),
            new("Recording", "Add a step with a screenshot now", GlobalShortcuts.CaptureNow, CaptureNowCommand),
            new("Review", "Save as...", "Ctrl+S", SaveCommand),
            new("Review", "Copy the whole guide", "Ctrl+Shift+C", CopyGuideCommand),
            new("Review", "Save the screen video", "", SaveScreenVideoCommand),
            new("Review", "Guide statistics", "", StatisticsCommand),
            new("Review", "Compare with another recording", "", CompareCommand),
            new("Review", "E-mail the saved file", "", EmailCommand),
            new("Review", "Check for private information", "", CheckPrivacyCommand),
            new("Review", "Replace my user name, computer name and user folder", "", RemoveIdentityCommand),
            new("Review", "Edit title and details", "", EditDetailsCommand),
            new("Review", "Add a note at the start", "", AddNoteCommand),
            new("Review", "Undo", "Ctrl+Z", UndoCommand),
            new("Review", "Redo", "Ctrl+Y", RedoCommand),
            new("Review", "Open the saved file", "", OpenSavedCommand),
            new("Review", "Show the saved file in its folder", "", ShowSavedInFolderCommand),
            new("Review", "New recording", "", NewRecordingCommand),
            new("Anywhere", "Open a project", "Ctrl+O", OpenProjectCommand),
            new("Anywhere", "Settings", "Ctrl+,", SettingsCommand),
            new("Anywhere", "Keyboard shortcuts", "Ctrl+/", ShortcutsCommand),
            new("Anywhere", "Help", "F1", HelpCommand),
            new("Anywhere", "Quick tour", "", TourCommand),
            new("Anywhere", "About ClickTrail", "", AboutCommand),
            new("Anywhere", "What's new", "", WhatsNewCommand),
            new("Anywhere", "Save diagnostics for support", "", DiagnosticsCommand),
        };
        foreach (var pack in ClickTrail.Export.Ai.PromptPacks.All)
            list.Add(new("Copy for AI", pack.Name, "", CopyForAiCommand, pack));
        foreach (var path in RecentFiles)
            list.Add(new("Open recent", Path.GetFileName(path), "", OpenRecentCommand, path));
        return list;
    }
    public DelegateCommand RemoveIdentityCommand { get; }
    public DelegateCommand<object> CopyForAiCommand { get; }
    public DelegateCommand DiagnosticsCommand { get; }
    public DelegateCommand StatisticsCommand { get; }
    public DelegateCommand CompareCommand { get; }
    public DelegateCommand EmailCommand { get; }

    /// <summary>A text report for the window to show (statistics, comparison): title and text.</summary>
    public event EventHandler<(string Title, string Text)>? ReportRequested;

    private void ShowStatistics()
    {
        if (_recording.Session is { } s)
            ReportRequested?.Invoke(this, ("Guide statistics", ClickTrail.Core.Text.GuideStats.Of(s.ForExport()).Report()));
    }

    /// <summary>Compares this recording with another one (a project or an old recording): what was added, removed or changed.</summary>
    public async Task<string?> CompareWithAsync(string? otherPath)
    {
        var current = _recording.Session;
        if (current is null) return null;
        otherPath ??= _files.ShowOpenDialog(Win32FileDialogService.OpenFilter);
        if (otherPath is null) return null;
        RecordingSession other;
        try
        {
            other = await Task.Run(() =>
            {
                if (OldRecorderImport.CanRead(otherPath)) return OldRecorderImport.Read(otherPath).Session;
                using var doc = ProjectFile.Open(otherPath);
                return doc.Session;
            });
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException or TimeoutException)
        {
            _messages.ShowError("That recording could not be read.\n\n" + ex.Message);
            return null;
        }
        var report = ClickTrail.Core.Text.GuideCompare.Report(other, current.ForExport());
        ReportRequested?.Invoke(this, ("Compare recordings", report));
        return report;
    }

    /// <summary>Help (F1): the user guide in the web browser, or a clear message when it cannot be opened.</summary>
    private void OpenHelp()
    {
        if (_shell.OpenHelp()) return;
        _messages.ShowError("The user guide could not be opened. It is the file Help\\ClickTrailHelp.html in the folder where " +
                            "ClickTrail is installed; open it with your web browser. If the file is missing, repair or reinstall ClickTrail.");
    }

    private bool _mailOpen;

    /// <summary>
    /// Opens a new e-mail with the saved file attached (the user sends it from their mail program). ClickTrail keeps
    /// working while the message is open; E-mail is greyed out until it is sent or closed.
    /// </summary>
    public async Task<bool> EmailAsync()
    {
        var session = _recording.Session;
        if (session is null || _mailOpen) return false;
        if (_lastSavedPath is not { } path || !File.Exists(path) || path.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
        {
            _messages.ShowInformation("Save the guide first as a single file (PDF, DOCX, web page, ZIP or project), then select E-mail to attach it.");
            return false;
        }
        var body = session.DisplayTitle + " — " + session.Steps.Count + " steps, recorded " +
                   session.StartedAt.ToString("d", System.Globalization.CultureInfo.CurrentCulture) + ". The guide is attached.";
        _mailOpen = true;
        EmailCommand.RaiseCanExecuteChanged();
        try
        {
            if (await _shell.ComposeMailAsync(session.DisplayTitle, body, path)) return true;
        }
        finally
        {
            _mailOpen = false;
            EmailCommand.RaiseCanExecuteChanged();
        }
        _messages.ShowError("No mail program is set up on this computer. The file is at:\n\n" + path);
        return false;
    }

    /// <summary>After a save: copy to the chosen folder and run the chosen command (both optional).</summary>
    private async Task AfterSaveAsync(string output)
    {
        var s = _settings.Current;
        var source = output.EndsWith(".md", StringComparison.OrdinalIgnoreCase) ? Path.GetDirectoryName(output)! : output; // Markdown: the whole folder
        if (s.AfterSaveCopyFolder is { Length: > 0 } folder)
        {
            try
            {
                // Off the window's thread (a video can be large), and whole or not at all.
                await Task.Run(() =>
                {
                    Directory.CreateDirectory(folder);
                    var target = Path.Combine(folder, Path.GetFileName(source));
                    if (Directory.Exists(source)) CopyFolder(source, target);
                    else ResilientIO.CopyAtomic(source, target);
                });
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _messages.ShowError("The guide was saved, but copying it to " + folder + " failed.\n\n" + ex.Message);
            }
        }
        if (s.AfterSaveCommand is { Length: > 0 } command)
        {
            var (program, arguments) = AfterSaveCommandLine(command, output);
            if (!_shell.Run(program, arguments))
                _messages.ShowError("The guide was saved, but the command to run afterwards could not be started:\n\n" + program);
        }
    }

    private static void CopyFolder(string source, string target)
    {
        foreach (var dir in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(target, Path.GetRelativePath(source, dir)));
        Directory.CreateDirectory(target);
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
            ResilientIO.CopyAtomic(file, Path.Combine(target, Path.GetRelativePath(source, file)));
    }

    /// <summary>Splits "program args" (the program may be quoted) and puts the saved file's path, quoted, for {file}.</summary>
    internal static (string Program, string Arguments) AfterSaveCommandLine(string command, string file)
    {
        command = command.Trim();
        string program, rest;
        if (command.StartsWith('"'))
        {
            int end = command.IndexOf('"', 1);
            program = end < 0 ? command.Trim('"') : command[1..end];
            rest = end < 0 ? "" : command[(end + 1)..].Trim();
        }
        else
        {
            int space = command.IndexOf(' ');
            program = space < 0 ? command : command[..space];
            rest = space < 0 ? "" : command[(space + 1)..].Trim();
        }
        var quoted = "\"" + file.Replace("\"", "") + "\"";
        var arguments = rest.Contains("{file}", StringComparison.OrdinalIgnoreCase)
            ? rest.Replace("\"{file}\"", quoted, StringComparison.OrdinalIgnoreCase).Replace("{file}", quoted, StringComparison.OrdinalIgnoreCase)
            : (rest + " " + quoted).Trim();
        return (program, arguments);
    }
    public DelegateCommand SaveScreenVideoCommand { get; }
    public DelegateCommand WhatsNewCommand { get; }
    public event EventHandler? WhatsNewRequested;
    /// <summary>A launch asked to show (true) or hide (false) the window (/gui 0|1).</summary>
    public event EventHandler<bool>? WindowVisibilityRequested;
    /// <summary>A hidden, scripted recording was saved (/gui 0 then /stop /output): the app can close, like the old recorder.</summary>
    public event EventHandler? ExitRequested;
    private bool _windowHidden;

    /// <summary>Writes a diagnostics ZIP for support (no recordings, texts or file names).</summary>
    public bool SaveDiagnostics()
    {
        var path = _files.ShowSaveFileDialog("ZIP File (*.zip)|*.zip", "ClickTrail diagnostics.zip");
        if (path is null) return false;
        var facts = new Dictionary<string, string>
        {
            ["App version"] = typeof(RecorderViewModel).Assembly.GetName().Version?.ToString(3) ?? "?",
            ["Operating system"] = Environment.OSVersion.VersionString,
            ["64-bit"] = Environment.Is64BitProcess.ToString(),
            [".NET"] = Environment.Version.ToString(),
            ["Culture"] = System.Globalization.CultureInfo.CurrentUICulture.Name,
            ["Text recognition available"] = (_ocr?.IsAvailable == true).ToString(),
            ["Managed by organisation"] = _policy.IsManaged.ToString(),
            ["Screens"] = SafeScreens(),
            ["State"] = State.ToString(),
        };
        try
        {
            ClickTrail.Core.Storage.Diagnostics.Write(path, facts, _settings.Current, AppPaths.Logs, AppPaths.Sessions);
            _shell.ShowInFolder(path);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _messages.ShowError("The diagnostics could not be saved.\n\n" + ex.Message);
            return false;
        }
    }

    private string SafeScreens()
    {
        try { return string.Join("; ", _capture.GetMonitorBounds().Select(b => $"{b.Width}x{b.Height}")); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return "?"; }
    }

    /// <summary>
    /// Acts on what a launch asked for: open a project, or the old step recorder's options
    /// (/start, /stop with /output, /sc, /maxsc, /gui).
    /// </summary>
    public async Task HandleArgumentsAsync(InstanceArguments args)
    {
        if (args.Problems.Count > 0)
            _messages.ShowError("Some of the options could not be used:\n\n" + string.Join("\n", args.Problems));
        if (args.ScreenCapture is not null || args.MaxScreenshots is not null)
        {
            var s = _settings.Current;
            _settings.TryUpdate(s with
            {
                EnableScreenCapture = args.ScreenCapture ?? s.EnableScreenCapture,
                RecentScreenCaptureCount = args.MaxScreenshots ?? s.RecentScreenCaptureCount,
            });
        }
        if (args.ShowWindow is { } show)
        {
            _windowHidden = !show;
            WindowVisibilityRequested?.Invoke(this, show);
        }
        if (args.OpenFile is { } file) await OpenProjectAsync(file);
        if (args.Start && CanFire(RecorderTrigger.Start)) await StartAsync();
        if (args.Stop && IsRecordingOrPaused)
        {
            if (State == RecorderState.Paused) await ResumeAsync();
            await StopAsync();
            if (args.Output is { } output && State == RecorderState.Review)
            {
                bool saved = await SaveToAsync(output);
                if (_windowHidden)
                {
                    if (saved) ExitRequested?.Invoke(this, EventArgs.Empty);
                    else { _windowHidden = false; WindowVisibilityRequested?.Invoke(this, true); } // show what went wrong
                }
            }
            else if (_windowHidden && State == RecorderState.Review)
            {
                _windowHidden = false;
                WindowVisibilityRequested?.Invoke(this, true); // nothing to save to: show the review
            }
        }
    }

    /// <summary>Saves straight to a file whose extension picks the type (/stop /output), replacing an existing file.</summary>
    public async Task<bool> SaveToAsync(string path)
    {
        if (ExportFormats.ForPath(path) is not { } format)
        {
            _messages.ShowError($"\"{Path.GetFileName(path)}\" has a file type ClickTrail cannot save. Use .zip, .md, .docx, .pdf, .html, .txt, .json or .ctrail.");
            return false;
        }
        return await SaveAsync(new SaveChoice(path, format, File.Exists(path)));
    }

    /// <summary>
    /// Copies a prompt-ready block for an AI assistant: the chosen instructions, the steps as text and as JSON.
    /// Private information the detectors find is replaced by [hidden]; screenshots are not included.
    /// </summary>
    public bool CopyForAi(ClickTrail.Export.Ai.PromptPacks.Pack pack)
    {
        var session = _recording.Session?.ForExport();
        if (session is null || _clipboard is null) return false;
        var text = ClickTrail.Export.Ai.PromptPacks.Build(pack, session, (_settings.Current.Privacy ?? PrivacyOptions.Defaults).CustomTerms);
        bool ok = _clipboard.SetText(text);
        if (!ok) _messages.ShowError("The clipboard is in use by another program. Try again in a moment.");
        return ok;
    }

    /// <summary>Global shortcuts are on in Settings (the window registers them with the system).</summary>
    public bool GlobalHotkeysEnabled => _settings.Current.Recording?.GlobalHotkeys ?? true;

    /// <summary>The keys chosen for the global shortcuts.</summary>
    public GlobalShortcuts GlobalShortcuts => _settings.Current.Recording?.Shortcuts ?? GlobalShortcuts.Defaults;

    /// <summary>Remembered window positions and the last save location (null in tests).</summary>
    public UiState? UiState => _uiState;
    public DelegateCommand<object> ReplaceScreenshotCommand { get; }
    public DelegateCommand<object> PasteScreenshotCommand { get; }
    public DelegateCommand<object> RetakeScreenshotCommand { get; }
    public DelegateCommand<object> RevertImageCommand { get; }
    public DelegateCommand<object> MergeWithNextCommand { get; }
    public DelegateCommand<object> SplitStepCommand { get; }
    public DelegateCommand<object> ToggleIncludeCommand { get; }
    public DelegateCommand<object> EditStepCommand { get; }
    public DelegateCommand<object> MoveUpCommand { get; }
    public DelegateCommand<object> MoveDownCommand { get; }
    public DelegateCommand<object> AddNoteCommand { get; }
    public DelegateCommand EditDetailsCommand { get; }
    public DelegateCommand UndoCommand { get; }
    public DelegateCommand RedoCommand { get; }

    public DelegateCommand CopyGuideCommand { get; }
    public DelegateCommand<object> CopyStepCommand { get; }
    public DelegateCommand OpenSavedCommand { get; }
    public DelegateCommand ShowSavedInFolderCommand { get; }
    public DelegateCommand OpenProjectCommand { get; }
    public DelegateCommand<object> OpenRecentCommand { get; }

    /// <summary>Recently saved or opened files, newest first (for the Open menu).</summary>
    public ObservableCollection<string> RecentFiles { get; } = new();
    public bool HasRecentFiles => RecentFiles.Count > 0;

    /// <summary>The file written by the last successful save in this review (for Open / Show in folder).</summary>
    public string? LastSavedPath
    {
        get => _lastSavedPath;
        private set
        {
            if (!SetProperty(ref _lastSavedPath, value)) return;
            RaisePropertyChanged(nameof(HasSavedFile));
            OpenSavedCommand?.RaiseCanExecuteChanged();
            ShowSavedInFolderCommand?.RaiseCanExecuteChanged();
        }
    }

    public bool HasSavedFile => _lastSavedPath is not null;
    private bool CanOpenProject => !_busy && State is RecorderState.Idle or RecorderState.Review;

    private void RefreshRecent()
    {
        RecentFiles.Clear();
        foreach (var f in _recent?.Items ?? Array.Empty<string>()) RecentFiles.Add(f);
        RaisePropertyChanged(nameof(HasRecentFiles));
    }

    public bool CanUndo => CanEdit && _recording.Session is { } s && _review.CanUndo(s);
    public bool CanRedo => CanEdit && _recording.Session is { } s && _review.CanRedo(s);

    /// <summary>Filters the review to steps whose text, note, application or window contains this text.</summary>
    public string SearchText
    {
        get => _searchText;
        set
        {
            if (!SetProperty(ref _searchText, value ?? "")) return;
            if (State != RecorderState.Review || _recording.Session is not { } s) return;
            // Typing in the search box only filters: the steps' items (and their loaded pictures) are kept.
            if (s.Id == _reviewSessionId && ReferenceEquals(_reviewed, s) && ReviewItems.Count > 0
                && _stepItems.Count == s.Steps.Count && _stepItems.Select(x => x.Step).SequenceEqual(s.Steps, ReferenceEqualityComparer.Instance))
                ShowFiltered(s);
            else BuildReview(s);
        }
    }

    /// <summary>Raised after an edit with the step number the view should bring into view.</summary>
    public event EventHandler<int>? StepFocusRequested;

    /// <summary>Review edits are allowed only while the review is shown and nothing else is running.</summary>
    public bool CanEdit => !_busy && State == RecorderState.Review && _recording.Session is not null;

    /// <summary>Raised when the review list was rebuilt (step removed); open viewers hold stale steps and should close.</summary>
    public event EventHandler? ReviewRebuilt;

    /// <summary>Raised when the user asks to enlarge a screenshot; the view opens the viewer window.</summary>
    public event EventHandler<ScreenshotRequest>? ScreenshotRequested;

    private bool CanFire(RecorderTrigger trigger) => !_busy && _machine.CanFire(trigger);

    private bool CanPrimary => PrimaryAction switch
    {
        PrimaryAction.Pause => CanFire(RecorderTrigger.Pause),
        PrimaryAction.Resume => CanFire(RecorderTrigger.Resume),
        _ => CanFire(RecorderTrigger.Start),
    };

    private void RaiseStateProperties()
    {
        RaisePropertyChanged(nameof(State));
        RaisePropertyChanged(nameof(Title));
        RaisePropertyChanged(nameof(IsReviewMode));
        RaisePropertyChanged(nameof(PrimaryAction));
        RaisePropertyChanged(nameof(PrimaryText));
        RaisePropertyChanged(nameof(StatusLine));
        RaisePropertyChanged(nameof(IsRecordingOrPaused));
        RaisePropertyChanged(nameof(PrimaryToolTip));
        RaisePropertyChanged(nameof(PrimaryTipTitle));
        RaisePropertyChanged(nameof(PrimaryShortcut));
        RaisePropertyChanged(nameof(HasUnsavedRecording));
        RaiseCommands();
    }

    private void RaiseCommands()
    {
        PrimaryCommand.RaiseCanExecuteChanged();
        StartCommand.RaiseCanExecuteChanged();
        PauseCommand.RaiseCanExecuteChanged();
        ResumeCommand.RaiseCanExecuteChanged();
        StopCommand.RaiseCanExecuteChanged();
        AddCommentCommand.RaiseCanExecuteChanged();
        NewRecordingCommand.RaiseCanExecuteChanged();
        SaveCommand.RaiseCanExecuteChanged();
        SettingsCommand.RaiseCanExecuteChanged();
        RedactCommand?.RaiseCanExecuteChanged();
        RemoveStepCommand?.RaiseCanExecuteChanged();
        EditImageCommand?.RaiseCanExecuteChanged();
        CaptureNowCommand?.RaiseCanExecuteChanged();
        CheckPrivacyCommand?.RaiseCanExecuteChanged();
        CopyForAiCommand?.RaiseCanExecuteChanged();
        PaletteCommand?.RaiseCanExecuteChanged();
        DiagnosticsCommand?.RaiseCanExecuteChanged();
        StatisticsCommand?.RaiseCanExecuteChanged();
        CompareCommand?.RaiseCanExecuteChanged();
        EmailCommand?.RaiseCanExecuteChanged();
        SaveScreenVideoCommand?.RaiseCanExecuteChanged();
        RaisePropertyChanged(nameof(HasScreenVideo));
        RefreshTip();
        RemoveIdentityCommand?.RaiseCanExecuteChanged();
        ReplaceScreenshotCommand?.RaiseCanExecuteChanged();
        PasteScreenshotCommand?.RaiseCanExecuteChanged();
        RetakeScreenshotCommand?.RaiseCanExecuteChanged();
        RevertImageCommand?.RaiseCanExecuteChanged();
        MergeWithNextCommand?.RaiseCanExecuteChanged();
        SplitStepCommand?.RaiseCanExecuteChanged();
        ToggleIncludeCommand?.RaiseCanExecuteChanged();
        EditStepCommand?.RaiseCanExecuteChanged();
        MoveUpCommand?.RaiseCanExecuteChanged();
        MoveDownCommand?.RaiseCanExecuteChanged();
        AddNoteCommand?.RaiseCanExecuteChanged();
        EditDetailsCommand?.RaiseCanExecuteChanged();
        UndoCommand?.RaiseCanExecuteChanged();
        RedoCommand?.RaiseCanExecuteChanged();
        CopyGuideCommand?.RaiseCanExecuteChanged();
        OpenProjectCommand?.RaiseCanExecuteChanged();
        OpenRecentCommand?.RaiseCanExecuteChanged();
        RaisePropertyChanged(nameof(CanUndo));
        RaisePropertyChanged(nameof(CanRedo));
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        RaisePropertyChanged(nameof(IsBusy));
        RaiseCommands();
    }

    private void Post(Action action)
    {
        if (_ui is null) action();
        else _ui.Post(_ => action(), null);
    }

    // ------------------------------------------------------------------ recording

    public Task RunPrimaryAsync() => PrimaryAction switch
    {
        PrimaryAction.Pause => PauseAsync(),
        PrimaryAction.Resume => ResumeAsync(),
        _ => StartAsync(),
    };

    public async Task StartAsync()
    {
        if (!CanFire(RecorderTrigger.Start)) return;
        int countdown = _settings.Current.Recording?.CountdownSeconds ?? 0;
        if (countdown > 0 && _countdown is not null)
        {
            bool go;
            SetBusy(true); // no second start while counting down
            try { go = await _countdown.RunAsync(countdown); }
            finally { SetBusy(false); }
            if (!go || !CanFire(RecorderTrigger.Start)) return;
        }
        SetBusy(true);
        try
        {
            RecordedStepCount = 0;
            _pipelineErrorShown = false;
            _observationFailureHandled = false;
            _autoStopping = false;
            PausedByLock = false;
            _machine.Fire(RecorderTrigger.Start);
            await _recording.StartAsync();
            StartTimeLimit(++_recordingGeneration);
            StartScreenVideo();
        }
        catch (Exception ex)
        {
            _machine.TryFire(RecorderTrigger.Fail);
            _messages.ShowError("ClickTrail could not start recording.\n\n" + ex.Message);
            _machine.TryFire(RecorderTrigger.RecoverToIdle);
        }
        finally
        {
            SetBusy(false);
        }
    }

    // ------------------------------------------------------------------ limits, capture now, shortcuts, lock

    /// <summary>"Recording · 12 steps" for the floating pill and the tray tooltip.</summary>
    public string StatusLine => State switch
    {
        RecorderState.Recording => $"Recording · {RecordedStepCount} {(RecordedStepCount == 1 ? "step" : "steps")}",
        RecorderState.Paused => $"Paused{(PausedByLock ? " (screen locked)" : "")} · {RecordedStepCount} {(RecordedStepCount == 1 ? "step" : "steps")}",
        _ => "ClickTrail",
    };

    public bool IsRecordingOrPaused => State is RecorderState.Recording or RecorderState.Paused;

    private bool _pausedByLock;

    /// <summary>True when the recording was paused because the computer was locked.</summary>
    public bool PausedByLock
    {
        get => _pausedByLock;
        private set { if (SetProperty(ref _pausedByLock, value)) RaisePropertyChanged(nameof(StatusLine)); }
    }

    private void CheckStepLimit()
    {
        int max = _settings.Current.Recording?.MaxSteps ?? 0;
        if (max > 0 && RecordedStepCount >= max && IsRecordingOrPaused && !_autoStopping)
            _ = AutoStopAsync(_recordingGeneration, $"the limit of {max} steps");
    }

    private void StartTimeLimit(int generation)
    {
        int minutes = _settings.Current.Recording?.MaxMinutes ?? 0;
        if (minutes <= 0) return;
        _ = Task.Delay(TimeSpan.FromMinutes(minutes)).ContinueWith(
            _ => Post(() => _ = AutoStopAsync(generation, $"the time limit of {minutes} {(minutes == 1 ? "minute" : "minutes")}")),
            TaskScheduler.Default);
    }

    /// <summary>Stops by itself at a limit (only the recording the limit belongs to, and only once).</summary>
    internal async Task AutoStopAsync(int generation, string reason)
    {
        if (generation != _recordingGeneration || _autoStopping || !IsRecordingOrPaused) return;
        _autoStopping = true;
        if (State == RecorderState.Paused) await ResumeAsync();
        await StopAsync();
        if (State == RecorderState.Review) _messages.ShowInformation($"Recording stopped by itself: it reached {reason}.");
    }

    /// <summary>Adds a step with a screenshot of the screen under the pointer right now (Ctrl+Alt+F8).</summary>
    public async Task<bool> CaptureNowAsync()
    {
        if (State != RecorderState.Recording || _recording.Session is null) return false;
        long timestamp = _clock.Timestamp;
        ClickTrail.Core.Imaging.CapturedFrame? frame = null;
        string? failure = null;
        if (_settings.Current.EnableScreenCapture)
        {
            try
            {
                var r = _capture.CaptureMonitorAt(_capture.GetCursorPosition() ?? default);
                frame = r.Frame;
                failure = r.FailureReason;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                failure = "unexpected capture error (" + ex.GetType().Name + ")";
            }
        }
        try
        {
            await _recording.AddCommentAsync(new CommentInput("", null, frame, failure, timestamp, "Screenshot taken"));
            return true;
        }
        catch (InvalidOperationException)
        {
            return false; // the recording stopped meanwhile
        }
    }

    /// <summary>A global shortcut was pressed (works while another app is in front).</summary>
    public Task HandleHotkeyAsync(ClickTrail.Windows.HotkeyAction action) => action switch
    {
        ClickTrail.Windows.HotkeyAction.StartOrResume when State == RecorderState.Paused => ResumeAsync(),
        ClickTrail.Windows.HotkeyAction.StartOrResume when CanFire(RecorderTrigger.Start) => StartAsync(),
        ClickTrail.Windows.HotkeyAction.Pause => PauseAsync(),
        ClickTrail.Windows.HotkeyAction.Stop => StopAsync(),
        ClickTrail.Windows.HotkeyAction.Comment => AddCommentAsync(),
        ClickTrail.Windows.HotkeyAction.CaptureNow => CaptureNowAsync(),
        _ => Task.CompletedTask,
    };

    /// <summary>The computer was locked: pause (when that option is on), since nothing on a locked screen can be recorded.</summary>
    public async Task OnSessionLockedAsync()
    {
        if (State != RecorderState.Recording || _settings.Current.Recording?.PauseWhenLocked == false) return;
        await PauseAsync();
        if (State == RecorderState.Paused) PausedByLock = true;
    }

    public async Task PauseAsync()
    {
        if (!CanFire(RecorderTrigger.Pause)) return;
        SetBusy(true);
        try
        {
            _machine.Fire(RecorderTrigger.Pause);
            await _recording.PauseAsync();
            if (IsRecordingVideo)
            {
                _screenVideo!.Pause();
                _videoPausedAt = _clock.Timestamp;
            }
        }
        catch (Exception ex)
        {
            await HandleRecordingFaultAsync(ex);
        }
        finally
        {
            SetBusy(false);
        }
    }

    public async Task ResumeAsync()
    {
        PausedByLock = false;
        if (!CanFire(RecorderTrigger.Resume)) return;
        SetBusy(true);
        try
        {
            _machine.Fire(RecorderTrigger.Resume);
            await _recording.ResumeAsync();
            if (IsRecordingVideo && _videoPausedAt != 0)
            {
                _videoPauses.Add(new ClickTrail.Core.Video.VideoPause((_videoPausedAt - _videoStartTimestamp) / (double)_clock.Frequency, SecondsSince(_videoPausedAt)));
                _videoPausedAt = 0;
                _screenVideo!.Resume();
            }
        }
        catch (Exception ex)
        {
            await HandleRecordingFaultAsync(ex);
        }
        finally
        {
            SetBusy(false);
        }
    }

    public async Task StopAsync()
    {
        if (!CanFire(RecorderTrigger.Stop)) return;
        SetBusy(true);
        try
        {
            await StopCoreAsync();
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task StopCoreAsync()
    {
        _machine.Fire(RecorderTrigger.Stop);
        try
        {
            var session = await _recording.StopAsync();
            if (_videoPausedAt != 0)
            {
                _videoPauses.Add(new ClickTrail.Core.Video.VideoPause((_videoPausedAt - _videoStartTimestamp) / (double)_clock.Frequency, SecondsSince(_videoPausedAt)));
                _videoPausedAt = 0;
            }
            await StopScreenVideoAsync(session);
            BuildReview(session);
            _machine.Fire(RecorderTrigger.Finalized);
        }
        catch (Exception ex)
        {
            await HandleRecordingFaultAsync(ex);
        }
    }

    /// <summary>
    /// Input observation stopped working (the hook pipeline failed). Recording cannot continue, so stop safely and
    /// offer the steps captured so far, instead of pretending that recording goes on.
    /// </summary>
    private async Task OnObservationFailedAsync(Exception ex)
    {
        if (_observationFailureHandled) return;
        if (State is not (RecorderState.Recording or RecorderState.Paused or RecorderState.Commenting)) return;
        _observationFailureHandled = true;
        while (_busy && State is RecorderState.Commenting) await Task.Delay(50); // let the comment box finish first
        SetBusy(true);
        try
        {
            await HandleRecordingFaultAsync(ex,
                "Recording stopped because ClickTrail could no longer observe input. The steps recorded so far are shown for review.");
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task HandleRecordingFaultAsync(Exception ex,
        string message = "A problem occurred while recording. The steps recorded so far have been kept.")
    {
        _machine.TryFire(RecorderTrigger.Fail);
        _messages.ShowError(message + "\n\n" + ex.Message);
        RecordingSession? session = null;
        try
        {
            session = _recording.Session is null ? null : await _recording.StopAsync();
        }
        catch
        {
            session = _recording.Session;
        }
        if (session is { Steps.Count: > 0 })
        {
            BuildReview(session);
            _machine.TryFire(RecorderTrigger.RecoverToReview);
        }
        else
        {
            TryCloseSession(deleteData: true);
            _machine.TryFire(RecorderTrigger.RecoverToIdle);
        }
    }

    private void OnPipelineFault(Exception ex)
    {
        if (_pipelineErrorShown || State is RecorderState.Idle) return;
        _pipelineErrorShown = true;
        _messages.ShowError("Some recording data could not be processed. Recording continues, but some steps or screenshots may be incomplete.\n\n" + ex.Message);
    }

    // ------------------------------------------------------------------ comments

    public async Task AddCommentAsync()
    {
        if (!CanFire(RecorderTrigger.BeginComment)) return;
        SetBusy(true);
        var before = State;
        IReadOnlyList<CaptureResult> captures = Array.Empty<CaptureResult>();
        CapturedFrame? chosen = null;
        try
        {
            _machine.Fire(RecorderTrigger.BeginComment);
            if (before == RecorderState.Recording) await _recording.PauseAsync();
            long timestamp = _clock.Timestamp;
            if (_settings.Current.EnableScreenCapture) captures = _capture.CaptureAllMonitors();

            var outcome = await _commentUi.RunAsync();
            if (outcome is not null)
            {
                string? failure;
                (chosen, failure) = PickCommentFrame(captures, outcome);
                await _recording.AddCommentAsync(new CommentInput(outcome.Text, outcome.Region, chosen, failure, timestamp));
            }
        }
        catch (Exception ex)
        {
            if (!_pipelineErrorShown)
            {
                _pipelineErrorShown = true;
                _messages.ShowError("The comment could not be added.\n\n" + ex.Message);
            }
        }
        finally
        {
            foreach (var c in captures)
            {
                if (!ReferenceEquals(c.Frame, chosen)) c.Frame?.Dispose();
            }
        }

        try
        {
            _machine.Fire(RecorderTrigger.EndComment);
            if (State == RecorderState.Recording) await _recording.ResumeAsync();
        }
        catch (Exception ex)
        {
            await HandleRecordingFaultAsync(ex);
        }
        finally
        {
            SetBusy(false);
        }
    }

    internal static (CapturedFrame? Frame, string? Failure) PickCommentFrame(IReadOnlyList<CaptureResult> captures, CommentOutcome outcome)
    {
        if (captures.Count == 0) return (null, null);
        var point = outcome.Region is { IsEmpty: false } r ? new PixelPoint(r.X + r.Width / 2, r.Y + r.Height / 2) : outcome.Anchor;
        var match = captures.FirstOrDefault(c => c.Frame is { } f && f.Bounds.Contains(point))
                    ?? captures.FirstOrDefault(c => c.Frame is not null)
                    ?? captures[0];
        return (match.Frame, match.Frame is null ? match.FailureReason ?? "the screen could not be captured" : null);
    }

    // ------------------------------------------------------------------ review and save

    private void BuildReview(RecordingSession session)
    {
        if (_reviewed is { } previous && previous.Id != session.Id) LetGo(previous, purge: true);
        _reviewed = session;
        if (session.Id != _reviewSessionId)
        {
            _privacyChecked = false;
            LastSavedPath = null; // a different recording: nothing saved from it yet
            // A different recording: start without a filter.
            _reviewSessionId = session.Id;
            _searchText = "";
            RaisePropertyChanged(nameof(SearchText));
        }
        ReviewItems.Clear();
        if (session.Id != _cachedImagesFor)
        {
            Services.ThumbnailCache.Shared.Clear(); // images of the previous recording are no longer needed
            _cachedImagesFor = session.Id;
        }
        _stepItems = session.Steps
            .Select(s => new StepViewModel(s, () => _store.ResolveScreenshot(session.Id, s.ScreenshotFile), session.StartedAt) { SessionId = session.Id })
            .ToList();
        var query = _searchText.Trim();
        var shown = query.Length == 0 ? _stepItems : _stepItems.Where(s => Matches(s.Step, query)).ToList();
        ReviewItems.Add(new ReviewHeaderViewModel(session, query.Length == 0 ? null : shown.Count));
        foreach (var s in shown) ReviewItems.Add(s);
        MarkNeighbours(shown);
    }

    /// <summary>The first shown step has no Previous and the last no Next: those links are greyed out.</summary>
    internal static void MarkNeighbours(IReadOnlyList<StepViewModel> shown)
    {
        for (int i = 0; i < shown.Count; i++)
        {
            shown[i].HasPrevious = i > 0;
            shown[i].HasNext = i < shown.Count - 1;
        }
    }

    /// <summary>Every step's item for the review shown, filtered or not.</summary>
    private List<StepViewModel> _stepItems = new();

    /// <summary>
    /// Shows the steps that match the search: items that stay are left where they are (only those that go are
    /// removed and those that come back put in), so a long review is not rebuilt for every letter typed.
    /// </summary>
    private void ShowFiltered(RecordingSession session)
    {
        var query = _searchText.Trim();
        var shown = query.Length == 0 ? _stepItems : _stepItems.Where(s => Matches(s.Step, query)).ToList();
        var keep = new HashSet<object>(shown, ReferenceEqualityComparer.Instance);
        ReviewItems[0] = new ReviewHeaderViewModel(session, query.Length == 0 ? null : shown.Count);
        int i = 1;
        foreach (var s in shown)
        {
            // Both lists are in step order, so what is between here and this step is no longer shown.
            while (i < ReviewItems.Count && !ReferenceEquals(ReviewItems[i], s) && !keep.Contains(ReviewItems[i])) ReviewItems.RemoveAt(i);
            if (i < ReviewItems.Count && ReferenceEquals(ReviewItems[i], s)) { i++; continue; }
            ReviewItems.Insert(i++, s);
        }
        while (ReviewItems.Count > i) ReviewItems.RemoveAt(ReviewItems.Count - 1);
        MarkNeighbours(shown);
    }

    internal static bool Matches(RecordedStep s, string query)
    {
        bool In(string? text) => text is not null && text.Contains(query, StringComparison.CurrentCultureIgnoreCase);
        return In(s.Description) || In(s.Comment) || In(s.ApplicationName) || In(s.WindowTitle) || In(s.TargetName) || In(s.KeyChord)
               || In(StepText.Heading(s));
    }

    public IReadOnlyList<StepViewModel> ReviewSteps => ReviewItems.OfType<StepViewModel>().ToList();

    // ------------------------------------------------------------------ review edits

    /// <summary>Removes a step after confirmation; remaining steps are renumbered.</summary>
    public bool RemoveStep(StepViewModel step)
    {
        var session = _recording.Session;
        if (!CanEdit || session is null) return false;
        var question = $"Remove step {step.Number}?\n\n{step.Step.Description}\n\n" +
                       "The step and its screenshot are removed from this recording and the remaining steps are renumbered. " +
                       "You can undo this (Ctrl+Z) until you close the review.";
        if (!_messages.AskYesNo(question)) return false;
        try
        {
            _review.Checkpoint(session);
            if (!_editor.RemoveStep(session, step.Number)) return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _messages.ShowError("The step could not be removed.\n\n" + ex.Message);
            return false;
        }
        AfterEdit(session, Math.Min(step.Number, session.Steps.Count));
        return true;
    }

    // ------------------------------------------------------------------ text and structure edits (undoable)

    private void AfterEdit(RecordingSession session, int? focusStep)
    {
        _privacyChecked = false;
        RefreshTip();
        BuildReview(session);
        RaisePropertyChanged(nameof(HasUnsavedRecording));
        ReviewRebuilt?.Invoke(this, EventArgs.Empty);
        RaiseCommands();
        if (focusStep is > 0 and var n) StepFocusRequested?.Invoke(this, n);
    }

    /// <summary>Edits a step's description and note (or a note's text) in a small form.</summary>
    public bool EditStep(StepViewModel step)
    {
        var session = _recording.Session;
        if (!CanEdit || session is null) return false;
        bool changed;
        if (step.Step.IsNote)
        {
            var text = _editUi.EditNote(step.Number, step.Step.Description);
            changed = text is not null && _review.EditStep(session, step.Number, text, null);
        }
        else
        {
            var edit = _editUi.EditStep(step.Number, step.Step.Description, step.Step.Comment);
            changed = edit is not null && _review.EditStep(session, step.Number, edit.Description, edit.Note);
        }
        if (changed) AfterEdit(session, step.Number);
        return changed;
    }

    /// <summary>Moves a step up (-1) or down (+1).</summary>
    public bool MoveStep(StepViewModel step, int delta)
    {
        var session = _recording.Session;
        if (!CanEdit || session is null) return false;
        int target = step.Number + delta;
        if (!_review.MoveStep(session, step.Number, target)) return false;
        AfterEdit(session, Math.Clamp(target, 1, session.Steps.Count));
        return true;
    }

    /// <summary>Moves a step to a position (drag and drop in the thumbnails).</summary>
    public bool MoveStepTo(StepViewModel step, int position)
    {
        var session = _recording.Session;
        if (!CanEdit || session is null || !_review.MoveStep(session, step.Number, position)) return false;
        AfterEdit(session, Math.Clamp(position, 1, session.Steps.Count));
        return true;
    }

    private bool _showThumbnails = true;

    /// <summary>The thumbnails column of the review (toggled from the toolbar).</summary>
    public bool ShowThumbnails
    {
        get => _showThumbnails;
        set => SetProperty(ref _showThumbnails, value);
    }

    /// <summary>Adds a text-only note after a step (or at the start when <paramref name="after"/> is null).</summary>
    public bool AddNote(StepViewModel? after)
    {
        var session = _recording.Session;
        if (!CanEdit || session is null) return false;
        var text = _editUi.AskNote(after is null ? "Add a note at the start" : $"Add a note after step {after.Number}");
        if (text is null) return false;
        int position = (after?.Number ?? 0) + 1;
        if (_review.InsertNote(session, position, text) is null) return false;
        AfterEdit(session, position);
        return true;
    }

    /// <summary>Edits the document title, author and introduction used by the review and every export.</summary>
    public bool EditDetails()
    {
        var session = _recording.Session;
        if (!CanEdit || session is null) return false;
        var result = _editUi.EditDetails(new RecordingDetails(session.Title, session.Author, session.Summary));
        if (result is null || !_review.EditDetails(session, result.Title, result.Author, result.Summary)) return false;
        AfterEdit(session, null);
        return true;
    }

    public bool Undo()
    {
        var session = _recording.Session;
        if (!CanUndo || session is null || !_review.Undo(session)) return false;
        AfterEdit(session, null);
        return true;
    }

    public bool Redo()
    {
        var session = _recording.Session;
        if (!CanRedo || session is null || !_review.Redo(session)) return false;
        AfterEdit(session, null);
        return true;
    }

    /// <summary>
    /// The open recording, when <paramref name="step"/> is one of its steps. A screenshot window left open from an
    /// earlier recording must not change the step with the same number in this one.
    /// </summary>
    private RecordingSession? SessionOf(StepViewModel step)
    {
        var session = _recording.Session;
        if (session is null) return null;
        if (step.SessionId != Guid.Empty && step.SessionId != session.Id)
        {
            _messages.ShowError("This screenshot belongs to a recording that is no longer open, so it was not changed.");
            return null;
        }
        return session;
    }

    /// <summary>
    /// Permanently blacks out areas of a step's screenshot (image pixels) after confirmation. Used by the viewer.
    /// </summary>
    public Task<bool> RedactAsync(StepViewModel step, IReadOnlyList<PixelRect> imageRects)
    {
        if (!CanEdit || imageRects.Count == 0 || SessionOf(step) is not { } session) return Task.FromResult(false);
        var question = $"Permanently hide {imageRects.Count} {(imageRects.Count == 1 ? "area" : "areas")} of the screenshot for step {step.Number}?\n\n" +
                       "The covered pixels are replaced with black in this recording and in everything you save from it. This cannot be undone.";
        if (!_messages.AskYesNo(question)) return Task.FromResult(false);
        try
        {
            if (!_editor.Redact(session, step.Number, imageRects)) return Task.FromResult(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException
                                       or System.Runtime.InteropServices.COMException or FileFormatException)
        {
            _messages.ShowError("The screenshot could not be redacted.\n\n" + ex.Message);
            return Task.FromResult(false);
        }
        // Pixels are gone for good; older snapshots would no longer match the image, so history starts again.
        _review.ClearHistory(session);
        RaiseCommands();
        step.ReloadScreenshot();
        RaisePropertyChanged(nameof(HasUnsavedRecording));
        return Task.FromResult(true);
    }

    /// <summary>
    /// Applies the image editor's changes to a step's screenshot. Hiding asks first (it cannot be undone); drawing,
    /// cropping and close-ups can be put back with Revert image.
    /// </summary>
    public Task<bool> EditImageAsync(StepViewModel step, ImageEdit edit)
    {
        if (!CanEdit || edit.IsEmpty || SessionOf(step) is not { } session) return Task.FromResult(false);
        int hidden = edit.RedactionCount;
        if (hidden > 0)
        {
            var question = $"Permanently hide {hidden} {(hidden == 1 ? "area" : "areas")} of the screenshot for step {step.Number}?\n\n" +
                           "The hidden pixels are replaced in this recording and in everything you save from it. This cannot be undone, " +
                           "and earlier versions of this screenshot are deleted.";
            if (!_messages.AskYesNo(question)) return Task.FromResult(false);
        }
        try
        {
            if (!_editor.EditImage(session, step.Number, edit)) return Task.FromResult(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or TimeoutException
                                       or System.Runtime.InteropServices.COMException or FileFormatException)
        {
            _messages.ShowError("The screenshot could not be changed.\n\n" + ex.Message);
            return Task.FromResult(false);
        }
        if (hidden > 0) _review.ClearHistory(session);
        AfterImageChange(step);
        return Task.FromResult(true);
    }

    public bool CanRevertImage(StepViewModel step) =>
        _recording.Session is { } s && (step.SessionId == Guid.Empty || step.SessionId == s.Id) && _editor.CanRevertImage(s, step.Number);

    public Task<bool> RevertImageAsync(StepViewModel step)
    {
        if (!CanEdit || SessionOf(step) is not { } session) return Task.FromResult(false);
        try
        {
            if (!_editor.RevertImage(session, step.Number)) return Task.FromResult(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _messages.ShowError("The earlier screenshot could not be restored.\n\n" + ex.Message);
            return Task.FromResult(false);
        }
        AfterImageChange(step);
        return Task.FromResult(true);
    }

    private void AfterImageChange(StepViewModel step)
    {
        _privacyChecked = false;
        step.ReloadScreenshot();
        RaisePropertyChanged(nameof(HasUnsavedRecording));
        RaiseCommands();
    }

    /// <summary>Uses a picture file as the step's screenshot.</summary>
    public bool ReplaceScreenshotFromFile(StepViewModel step)
    {
        if (!CanEdit || _recording.Session is null) return false;
        var path = _files.ShowOpenDialog(ImageImport.OpenFilter);
        if (path is null) return false;
        ClickTrail.Core.Imaging.CapturedFrame frame;
        try
        {
            frame = ImageImport.FromFile(path);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            _messages.ShowError("The picture could not be used.\n\n" + ex.Message);
            return false;
        }
        return ReplaceScreenshot(step, frame);
    }

    /// <summary>Uses the picture on the clipboard (for example a screen clip) as the step's screenshot.</summary>
    public bool PasteScreenshot(StepViewModel step)
    {
        if (!CanEdit || _recording.Session is null) return false;
        var image = _clipboard?.GetImage();
        if (image is null)
        {
            _messages.ShowError("There is no picture on the clipboard. Copy a picture or a screen clip first.");
            return false;
        }
        ClickTrail.Core.Imaging.CapturedFrame frame;
        try
        {
            frame = ImageImport.FromBitmap(image);
        }
        catch (InvalidDataException ex)
        {
            _messages.ShowError("The picture could not be used.\n\n" + ex.Message);
            return false;
        }
        return ReplaceScreenshot(step, frame);
    }

    private bool ReplaceScreenshot(StepViewModel step, ClickTrail.Core.Imaging.CapturedFrame frame)
    {
        var session = _recording.Session!;
        using (frame)
        {
            try
            {
                if (!_editor.ReplaceScreenshot(session, step.Number, frame)) return false;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException
                                           or System.Runtime.InteropServices.COMException)
            {
                _messages.ShowError("The screenshot could not be replaced.\n\n" + ex.Message);
                return false;
            }
        }
        Services.ThumbnailCache.Shared.Clear();
        AfterEdit(session, step.Number);
        return true;
    }

    /// <summary>Joins a step with the next one (undoable).</summary>
    public bool MergeWithNext(StepViewModel step)
    {
        var session = _recording.Session;
        if (!CanEdit || session is null || !_review.MergeWithNext(session, step.Number)) return false;
        AfterEdit(session, step.Number);
        return true;
    }

    /// <summary>Splits a step into two copies to edit separately (undoable).</summary>
    public bool SplitStep(StepViewModel step)
    {
        var session = _recording.Session;
        if (!CanEdit || session is null) return false;
        try
        {
            if (_review.Split(session, step.Number) is null) return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _messages.ShowError("The step could not be split.\n\n" + ex.Message);
            return false;
        }
        AfterEdit(session, step.Number + 1);
        return true;
    }

    /// <summary>Includes the step in exports or leaves it out (undoable; it stays in the review either way).</summary>
    public bool SetIncluded(StepViewModel step, bool included)
    {
        var session = _recording.Session;
        if (!CanEdit || session is null || !_review.SetIncluded(session, step.Number, included)) return false;
        AfterEdit(session, step.Number);
        return true;
    }

    // ------------------------------------------------------------------ privacy

    /// <summary>
    /// Looks for private information in the step texts and (with text recognition) in the screenshots, and lets the
    /// user hide what was found. Returns false only when the user cancelled (so a save stops).
    /// </summary>
    public async Task<bool> CheckPrivacyAsync(bool beforeSave)
    {
        var session = _recording.Session;
        if (session is null || _privacyUi is null || !CanEdit) return true;
        var options = _settings.Current.Privacy ?? PrivacyOptions.Defaults;
        IReadOnlyList<ClickTrail.Core.Privacy.PrivacyFinding> findings;
        bool screenshotsRead = _ocr?.IsAvailable == true;
        SetBusy(true);
        try
        {
            var progress = new Progress<int>(p => { _busyNote = $"Checking for private information ({p}%)"; RaisePropertyChanged(nameof(Title)); });
            findings = await Task.Run(() => ClickTrail.Core.Privacy.PrivacyScanner.ScanAsync(session, _store, screenshotsRead ? _ocr : null, options, progress));
        }
        finally
        {
            _busyNote = null;
            SetBusy(false);
            RaisePropertyChanged(nameof(Title));
        }
        if (findings.Count == 0)
        {
            _privacyChecked = true;
            if (!beforeSave)
                _messages.ShowInformation(screenshotsRead
                    ? "No private information was found in the step texts or the screenshots."
                    : "No private information was found in the step texts. Text inside screenshots could not be read on this computer, so look through them yourself.");
            return true;
        }
        var decision = _privacyUi.Review(findings, beforeSave, screenshotsRead);
        switch (decision.Action)
        {
            case PrivacyAction.Cancel:
                return !beforeSave;
            case PrivacyAction.Continue:
                _privacyChecked = true;
                return true;
        }
        HideFindings(session, decision.Selected);
        _privacyChecked = true;
        return true;
    }

    /// <summary>Hides chosen findings: black boxes in screenshots, "[hidden]" in texts.</summary>
    internal void HideFindings(RecordingSession session, IReadOnlyList<ClickTrail.Core.Privacy.PrivacyFinding> selected)
    {
        if (selected.Count == 0) return;
        bool pixels = false;
        var failures = new List<string>();
        foreach (var group in selected.Where(f => f.Area is not null).GroupBy(f => f.StepNumber))
        {
            var marks = group.Select(f => new ImageMark(MarkKind.Hide, new PixelPoint(f.Area!.Value.X, f.Area.Value.Y),
                new PixelPoint(f.Area.Value.Right, f.Area.Value.Bottom))).ToList();
            try
            {
                if (_editor.EditImage(session, group.Key, new ImageEdit(marks)))
                {
                    pixels = true;
                    session.Steps.FirstOrDefault(s => s.Number == group.Key)?.NoteHidden(group.Select(f => f.KindText));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException
                                           or System.Runtime.InteropServices.COMException or FileFormatException)
            {
                failures.Add($"step {group.Key}: {ex.Message}");
            }
        }
        if (pixels)
        {
            _review.ClearHistory(session);
            _store.Save(session);
        }
        var texts = selected.Where(f => f.Area is null).Select(f => f.Match).Where(m => m.Length > 0).Distinct().OrderByDescending(m => m.Length).ToList();
        if (texts.Count > 0)
            _review.ReplaceText(session, t => t is null ? null : texts.Aggregate(t, (acc, m) => acc.Replace(m, "[hidden]", StringComparison.Ordinal)));
        Services.ThumbnailCache.Shared.Clear();
        AfterEdit(session, null);
        _privacyChecked = true;
        if (failures.Count > 0) _messages.ShowError("Some screenshots could not be changed:\n\n" + string.Join("\n", failures));
    }

    /// <summary>Replaces this computer's user name, computer name and user folder in all texts (undoable).</summary>
    public int RemoveIdentity()
    {
        var session = _recording.Session;
        if (!CanEdit || session is null) return 0;
        string user = Environment.UserName, machine = Environment.MachineName;
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        int changed = _review.ReplaceText(session, t => ClickTrail.Core.Privacy.PrivacyScanner.StripIdentity(t, user, machine, profile));
        if (changed == 0)
        {
            _messages.ShowInformation("Your user name, computer name and user folder do not appear in the step texts.");
            return 0;
        }
        AfterEdit(session, null);
        _messages.ShowInformation($"Replaced in {changed} {(changed == 1 ? "text" : "texts")}: user name → [user], computer name → [computer], user folder → %USERPROFILE%. Undo (Ctrl+Z) puts them back.");
        return changed;
    }

    /// <summary>
    /// A recording from the old step recorder becomes a new, unsaved ClickTrail recording: steps, times and texts as
    /// they were, JPEG screenshots stored as PNG.
    /// </summary>
    private RecordingSession ImportOldRecording(string path)
    {
        var imported = OldRecorderImport.Read(path);
        var session = imported.Session;
        _store.Create(session);
        try
        {
            foreach (var (number, jpeg) in imported.Images)
            {
                ClickTrail.Core.Imaging.CapturedFrame frame;
                try
                {
                    var decoder = System.Windows.Media.Imaging.BitmapDecoder.Create(new MemoryStream(jpeg),
                        System.Windows.Media.Imaging.BitmapCreateOptions.IgnoreColorProfile, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
                    frame = ImageImport.FromBitmap(decoder.Frames[0]);
                }
                catch (Exception ex) when (ex is NotSupportedException or FileFormatException or InvalidDataException or ArgumentException
                                               or System.Runtime.InteropServices.COMException)
                {
                    var step = session.Steps.First(s => s.Number == number);
                    step.ScreenshotStatus = ScreenshotStatus.Failed;
                    step.ScreenshotNote = "the screenshot in the imported file could not be read";
                    continue;
                }
                using (frame)
                {
                    var bounds = session.Steps.First(s => s.Number == number).ScreenshotBounds;
                    _editor.PutScreenshot(session, number, frame); // saved once, below, not once per picture
                    session.Steps.First(s => s.Number == number).ScreenshotBounds = bounds; // keep the click position usable
                }
            }
            session.FailedCaptures = session.Steps.Count(s => s.ScreenshotStatus is ScreenshotStatus.Failed);
            session.IsSaved = false;
            _store.Save(session);
            return session;
        }
        catch
        {
            try { _store.Delete(session.Id); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }

    /// <summary>Takes a new screenshot for a step: ClickTrail hides, counts down 3 seconds, captures the screen with the pointer.</summary>
    public async Task<bool> RetakeScreenshotAsync(StepViewModel step)
    {
        if (!CanEdit || _recording.Session is null || step.Step.IsNote) return false;
        WindowVisibilityRequested?.Invoke(this, false);
        try
        {
            if (_countdown is not null && !await _countdown.RunAsync(3)) return false;
            await Task.Delay(250); // let the windows underneath repaint
            var result = _capture.CaptureMonitorAt(_capture.GetCursorPosition() ?? default);
            if (result.Frame is null)
            {
                _messages.ShowError("The screen could not be captured" + (result.FailureReason is { } r ? ": " + r : "."));
                return false;
            }
            return ReplaceScreenshot(step, result.Frame);
        }
        finally
        {
            WindowVisibilityRequested?.Invoke(this, true);
        }
    }

    /// <summary>Runs the Save flow. Returns true when the recording was saved and verified.</summary>
    public async Task<bool> SaveAsync(SaveChoice? preset = null)
    {
        if (!CanFire(RecorderTrigger.BeginExport)) return false;
        var session = _recording.Session;
        if (session is null) return false;

        if ((_settings.Current.Privacy?.CheckBeforeSaving ?? true) && !_privacyChecked && _privacyUi is not null
            && !await CheckPrivacyAsync(beforeSave: true))
            return false;
        session = _recording.Session ?? session;
        var defaultName = ExportNaming.DefaultRecordingName(session.StartedAt);
        // The saved location only when its folder can be reached now (it may be on a drive that is not connected).
        var saved = _settings.Current.OutputLocation is { } o && Directory.Exists(Path.GetDirectoryName(o)) ? o : null;
        var choice = preset ?? _files.ShowSaveDialog(defaultName, saved ?? _uiState?.SuggestSavePath(defaultName));
        if (choice is null) return false;
        if (!_policy.AllowsFormat(ExportFormats.Name(choice.Format)))
        {
            _messages.ShowError($"Your organisation does not allow saving as {ExportFormats.Name(choice.Format)}. Allowed: {string.Join(", ", _policy.AllowedFormats)}.");
            return false;
        }

        SetBusy(true);
        _machine.Fire(RecorderTrigger.BeginExport);
        _exportCts = new CancellationTokenSource();
        _exportTask = ExportCoreAsync(session, choice, _exportCts.Token);
        try
        {
            return await _exportTask;
        }
        finally
        {
            _exportCts.Dispose();
            _exportCts = null;
            _exportTask = null;
            _saveProgress = null;
            _machine.TryFire(RecorderTrigger.EndExport);
            SetBusy(false);
        }
    }

    private async Task<bool> ExportCoreAsync(RecordingSession session, SaveChoice choice, CancellationToken ct)
    {
        try
        {
            int total = session.Steps.Count(s => s.HasScreenshot);
            // Shown in the title bar; no extra UI is added: "ClickTrail - Saving (3 of 10 screenshots)", or for a video
            // "ClickTrail - Saving (video frame 1,240 of 5,400, 23%, about 2 min left)".
            IProgress<string?> title = new Progress<string?>(text =>
            {
                _saveProgress = text;
                RaisePropertyChanged(nameof(Title));
            });
            IProgress<int> progress = choice.Format is ExportFormat.Mp4 or ExportFormat.Gif or ExportFormat.Wav
                ? new ClickTrail.Core.Video.RenderProgressText(title.Report)
                : new Progress<int>(done => title.Report(total == 0 ? null : $"{Math.Min(done, total)} of {total} screenshots"));
            var result = await _exporter.ExportAsync(new ExportRequest(session, choice.Path, choice.Format, choice.OverwriteConfirmed,
                _settings.Current.Video, _settings.Current.LogoPath, _settings.Current.MaxImageWidth, _settings.Current.Markdown,
                JpegQuality: _settings.Current.JpegQuality), progress, ct);
            session.IsSaved = true;
            LastSavedPath = result.OutputPath;
            _recent?.Add(result.OutputPath);
            _uiState?.Update(s => s with { LastSavePath = result.OutputPath });
            await AfterSaveAsync(result.OutputPath);
            // Screenshots of removed steps go now, except those undo can still bring back (they go with the history).
            _editor.PurgeRemovedScreenshots(session, _review.FilesInHistory(session));
            try { _store.Save(session); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            RaisePropertyChanged(nameof(HasUnsavedRecording));
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (ExportException ex)
        {
            _messages.ShowError(ex.Message);
            return false;
        }
        catch (Exception ex)
        {
            _messages.ShowError("The recording could not be saved.\n\n" + ex.Message);
            return false;
        }
    }

    public async Task NewRecordingAsync()
    {
        if (_busy || State != RecorderState.Review) return;
        if (!await ConfirmDiscardOrSaveAsync("Do you want to save the current recording before starting a new recording?")) return;
        TryCloseSession(deleteData: true);
        ReviewItems.Clear();
        _machine.Fire(RecorderTrigger.Reset);
        await StartAsync();
    }

    /// <summary>
    /// Offers recordings left behind by an unexpected exit (crash, power loss, killed process). Called once at startup.
    /// Sessions owned by another running instance are skipped (lock file). Saved sessions and sessions without steps
    /// contain nothing to recover and are removed. For the newest unsaved one the user chooses:
    /// Yes = open it for review, No = delete it, Cancel = keep it and decide next time.
    /// </summary>
    /// <returns>True when a recovered recording was opened.</returns>
    public async Task<bool> OfferRecoveryAsync()
    {
        if (State != RecorderState.Idle || _busy) return false;
        var candidates = new List<RecordingSession>();
        foreach (var id in _store.ListSessions())
        {
            if (_store.IsLocked(id)) continue;
            RecordingSession? s;
            try { s = _store.Load(id); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException)
            {
                continue; // unreadable: left untouched for manual inspection
            }
            if (s is null) continue;
            if (s.IsSaved || s.Steps.Count == 0)
            {
                TryDelete(id);
                continue;
            }
            candidates.Add(s);
        }

        foreach (var s in candidates.OrderByDescending(c => c.StartedAt))
        {
            string when = s.StartedAt.ToString("f", System.Globalization.CultureInfo.CurrentCulture);
            var answer = _messages.AskYesNoCancel(
                $"A recording started on {when} ({s.Steps.Count} {(s.Steps.Count == 1 ? "step" : "steps")}) was not saved because ClickTrail closed unexpectedly.\n\n" +
                "Yes: open it so you can review and save it.\nNo: delete it, including its screenshots.\nCancel: keep it and ask again next time.");
            if (answer == PromptResult.Cancel) return false;
            if (answer == PromptResult.No)
            {
                TryDelete(s.Id);
                continue;
            }
            try
            {
                _recording.OpenForReview(s);
            }
            catch (IOException)
            {
                continue; // another instance took it in the meantime
            }
            BuildReview(s);
            _machine.Fire(RecorderTrigger.OpenRecovered);
            await Task.CompletedTask;
            return true;
        }
        return false;
    }

    private void TryDelete(Guid id)
    {
        try { _store.Delete(id); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    // ------------------------------------------------------------------ sharing and projects

    /// <summary>Copies the whole guide: rich text with screenshots (word processors, e-mail) and plain text.</summary>
    public bool CopyGuide()
    {
        var session = _recording.Session?.ForExport();
        if (session is null || _clipboard is null) return false;
        var images = session.Steps.Where(s => s.HasScreenshot)
            .Select(s => (s.Number, Path: _store.ResolveScreenshot(session.Id, s.ScreenshotFile)))
            .Where(x => x.Path is not null)
            .ToDictionary(x => x.Number, x => new Uri(x.Path!).AbsoluteUri);
        var html = HtmlDocumentWriter.Write(session, images);
        bool ok = _clipboard.SetGuide(html, PlainTextDocumentWriter.Write(session));
        if (!ok) _messages.ShowError("The clipboard is in use by another program. Try again in a moment.");
        return ok;
    }

    /// <summary>Copies one step: its screenshot as an image plus its text (chat apps and tickets paste the image).</summary>
    public bool CopyStep(StepViewModel step)
    {
        if (_clipboard is null) return false;
        var s = step.Step;
        var text = new System.Text.StringBuilder().Append(s.Number).Append(". ").Append(StepText.Heading(s));
        if (!s.IsNote && s.Action != ActionKind.Comment) text.Append("\r\n").Append(s.Description);
        if (s.IsNote) text.Append("\r\n").Append(s.Description);
        else if (s.Comment is { Length: > 0 } c) text.Append("\r\nNote: ").Append(c);
        var path = step.ScreenshotPath;
        var image = path is null ? null : StepViewModel.LoadImage(path, maxWidth: 0);
        var html = "<p><b>" + System.Net.WebUtility.HtmlEncode(s.Number + ". " + StepText.Heading(s)) + "</b><br>"
                   + System.Net.WebUtility.HtmlEncode(s.Description) + "</p>"
                   + (path is null ? "" : $"<img src=\"{new Uri(path).AbsoluteUri}\" alt=\"Screenshot for step {s.Number}\">");
        bool ok = _clipboard.SetStep(image, html, text.ToString());
        if (!ok) _messages.ShowError("The clipboard is in use by another program. Try again in a moment.");
        return ok;
    }

    private async Task BrowseAndOpenProjectAsync()
    {
        var path = _files.ShowOpenDialog(Win32FileDialogService.OpenFilter);
        if (path is not null) await OpenProjectAsync(path);
    }

    /// <summary>Opens a saved ClickTrail project for review and editing (the current review is closed first).</summary>
    public async Task<bool> OpenProjectAsync(string path)
    {
        if (!CanOpenProject) return false;
        if (!File.Exists(path))
        {
            _recent?.Remove(path);
            _messages.ShowError($"The file \"{path}\" no longer exists.");
            return false;
        }
        bool closeCurrent = State == RecorderState.Review;
        if (closeCurrent && !await ConfirmDiscardOrSaveAsync("Do you want to save the current recording before opening another one?")) return false;
        RecordingSession session;
        try
        {
            SetBusy(true);
            session = OldRecorderImport.CanRead(path)
                ? await Task.Run(() => ImportOldRecording(path))
                : await Task.Run(() => ProjectFile.Import(path, _store));
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or OperationCanceledException))
        {
            // Whatever is wrong with the file, the recording open now stays open.
            _messages.ShowError("The project could not be opened.\n\n" + ex.Message);
            return false;
        }
        finally
        {
            SetBusy(false);
        }
        // Only now that the other recording is ready is the current one closed.
        if (closeCurrent)
        {
            TryCloseSession(deleteData: true);
            ReviewItems.Clear();
            _machine.Fire(RecorderTrigger.Reset);
        }
        _recording.OpenForReview(session);
        BuildReview(session);
        _machine.Fire(RecorderTrigger.OpenRecovered);
        LastSavedPath = path;
        _recent?.Add(path);
        RaiseCommands();
        return true;
    }

    /// <summary>For a finished session: true when it is saved, the user saved it now, or chose not to save.</summary>
    private async Task<bool> ConfirmDiscardOrSaveAsync(string question)
    {
        if (_recording.Session is null or { IsSaved: true }) return true;
        switch (_messages.AskYesNoCancel(question))
        {
            case PromptResult.Yes:
                return await SaveAsync();
            case PromptResult.No:
                return true;
            default:
                return false;
        }
    }

    private void TryCloseSession(bool deleteData)
    {
        var closing = _recording.Session;
        try { _recording.CloseSession(deleteData); }
        catch (InvalidOperationException) { return; /* still active; nothing to close */ }
        if (closing is not null) LetGo(closing, purge: !deleteData);
    }

    /// <summary>The recording the review shows (or showed last).</summary>
    private RecordingSession? _reviewed;

    /// <summary>
    /// The review is done with a recording: its undo history goes, and with it the screenshots of the steps removed
    /// from it, which only that history could have brought back. Earlier versions of edited screenshots go too.
    /// Kept, they would stay in memory (and on disk) for as long as ClickTrail runs.
    /// </summary>
    private void LetGo(RecordingSession session, bool purge)
    {
        _review.ClearHistory(session);
        if (purge) _editor.PurgeRemovedScreenshots(session);
        _editor.Forget(session);
        if (ReferenceEquals(_reviewed, session)) _reviewed = null;
    }

    /// <summary>Called when the window is asked to close. Returns true when closing may proceed.</summary>
    public async Task<bool> RequestCloseAsync()
    {
        if (_busy && State is not RecorderState.Exporting) return false;
        switch (State)
        {
            case RecorderState.Idle:
                return true;
            case RecorderState.Commenting:
            case RecorderState.Finalizing:
            case RecorderState.Faulted:
                return false;
            case RecorderState.Exporting:
                if (!_messages.AskYesNo("The recording is being saved. Do you want to cancel saving and close ClickTrail?")) return false;
                _exportCts?.Cancel();
                if (_exportTask is { } t)
                {
                    try { await t; } catch { /* reported by the save flow */ }
                }
                while (State == RecorderState.Exporting) await Task.Yield();
                return await RequestCloseAsync();
            case RecorderState.Recording:
            case RecorderState.Paused:
            {
                var answer = _messages.AskYesNoCancel("Steps are still being recorded. Do you want to save the recorded steps before closing ClickTrail?");
                if (answer == PromptResult.Cancel) return false;
                SetBusy(true);
                try { await StopCoreAsync(); }
                finally { SetBusy(false); }
                if (State != RecorderState.Review) return State == RecorderState.Idle;
                if (answer == PromptResult.No)
                {
                    TryCloseSession(deleteData: true);
                    return true;
                }
                if (await SaveAsync())
                {
                    TryCloseSession(deleteData: true);
                    return true;
                }
                return false;
            }
            case RecorderState.Review:
                if (!await ConfirmDiscardOrSaveAsync("Do you want to save the recorded steps before closing ClickTrail?")) return false;
                TryCloseSession(deleteData: true);
                return true;
            default:
                return false;
        }
    }

    // ------------------------------------------------------------------ settings

    private void ShowSettings()
    {
        _dialogs.ShowDialog(DialogNames.Settings, new DialogParameters(), _ => { });
    }
}

/// <summary>Request to open the screenshot viewer, optionally straight into redaction mode.</summary>
public sealed record ScreenshotRequest(StepViewModel Step, bool Redact, EditTool? Tool = null);

public static class DialogNames
{
    public const string Settings = "Settings";
    public const string About = "About";
    public const string Shortcuts = "Shortcuts";
}
