using StepsRecorder.Core.Imaging;
using StepsRecorder.Core.Model;
using StepsRecorder.Core.Settings;
using StepsRecorder.Core.State;
using StepsRecorder.Core.Storage;
using StepsRecorder.Presentation.Services;
using StepsRecorder.Presentation.ViewModels;
using Xunit;

namespace StepsRecorder.Tests.Presentation;

public sealed class RecorderViewModelNewTests : IDisposable
{
    private readonly FakeRecordingService _rec = new();
    private readonly FakeMessages _messages = new();
    private readonly FakeOverlay _overlay = new();
    private readonly FakeEditor _editor = new();
    private readonly InMemorySettingsService _settings = new();
    private readonly TempDir _dir = new();
    private readonly FileRecordingStore _store;
    private readonly RecorderViewModel _vm;

    public RecorderViewModelNewTests()
    {
        _store = new FileRecordingStore(_dir.Path);
        _vm = new RecorderViewModel(_rec, _settings, new FakeExporter(), _store, new FakeCapture(), new FakeCommentUi(),
            _messages, new FakeFiles(), new FakeDialogs(), new NullShell(), new FakeClock(), _overlay, _editor);
    }

    public void Dispose() => _dir.Dispose();

    [Fact]
    public async Task Overlay_is_active_only_while_recording()
    {
        Assert.False(_overlay.IsActive);
        await _vm.StartAsync();
        Assert.True(_overlay.IsActive);
        await _vm.PauseAsync();
        Assert.False(_overlay.IsActive);
        await _vm.ResumeAsync();
        Assert.True(_overlay.IsActive);
        await _vm.StopAsync();
        Assert.False(_overlay.IsActive);
    }

    [Fact]
    public async Task Overlay_is_hidden_during_comments_and_restored_after()
    {
        await _vm.StartAsync();
        bool activeDuringComment = true;
        var comments = new FakeCommentUi { DuringComment = () => { activeDuringComment = _overlay.IsActive; return Task.CompletedTask; } };
        var vm = new RecorderViewModel(_rec, _settings, new FakeExporter(), _store, new FakeCapture(), comments,
            _messages, new FakeFiles(), new FakeDialogs(), new NullShell(), new FakeClock(), _overlay, _editor);
        // Use a fresh VM sharing the overlay: start it, then comment.
        _rec.CloseSession(true);
        await vm.StartAsync();
        await vm.AddCommentAsync();
        Assert.False(activeDuringComment);
        Assert.True(_overlay.IsActive);
        _rec.Comments.ForEach(c => c.Frame?.Dispose());
    }

    [Fact]
    public async Task Live_clicks_are_shown_while_recording_and_dropped_otherwise()
    {
        await _vm.StartAsync();
        _rec.RaiseClick(new LiveClick(LiveClickKind.Left, new PixelPoint(1, 1)));
        await _vm.PauseAsync();
        _rec.RaiseClick(new LiveClick(LiveClickKind.Left, new PixelPoint(2, 2)));
        Assert.Single(_overlay.Shown);
    }

    [Fact]
    public async Task Live_clicks_respect_the_setting_but_cursor_halo_alone_still_activates()
    {
        _settings.TryUpdate(new RecorderSettings { Clicks = ClickVisualizationSettings.Defaults with { ShowLiveIndicators = false, ShowCursorHalo = true } });
        await _vm.StartAsync();
        Assert.True(_overlay.IsActive);
        _rec.RaiseClick(new LiveClick(LiveClickKind.Left, new PixelPoint(1, 1)));
        Assert.Empty(_overlay.Shown);
    }

    [Fact]
    public async Task Observation_failure_stops_recording_and_opens_review()
    {
        await _vm.StartAsync();
        _rec.RaiseObservationFailed();
        await WaitUntil(() => _vm.State == RecorderState.Review);
        Assert.Equal(1, _rec.Stops);
        Assert.Contains("could no longer observe input", Assert.Single(_messages.Errors));
        Assert.DoesNotContain("Recording continues", _messages.Errors[0]);
        Assert.False(_overlay.IsActive);
    }

    // ------------------------------------------------------------ crash recovery

    private RecordingSession Orphan(int steps, bool saved = false, DateTimeOffset? started = null)
    {
        var s = new RecordingSession { StartedAt = started ?? DateTimeOffset.Now, IsSaved = saved };
        _store.Create(s);
        for (int i = 1; i <= steps; i++)
            _store.AppendStep(s.Id, new RecordedStep { Number = i, Description = "d", ScreenshotStatus = ScreenshotStatus.Disabled, Timestamp = s.StartedAt });
        return s;
    }

    [Fact]
    public async Task Recovery_yes_opens_the_newest_unsaved_recording_for_review()
    {
        Orphan(2, started: DateTimeOffset.Now.AddHours(-2));
        var newest = Orphan(3);
        _messages.Answers.Enqueue(PromptResult.Yes);
        Assert.True(await _vm.OfferRecoveryAsync());
        Assert.Equal(RecorderState.Review, _vm.State);
        Assert.Equal(newest.Id, _rec.Reviewed!.Id);
        Assert.Equal(3, _vm.ReviewSteps.Count);
        Assert.Equal(1, _messages.Prompts);
    }

    [Fact]
    public async Task Recovery_no_deletes_and_cancel_keeps()
    {
        var a = Orphan(1, started: DateTimeOffset.Now);
        var b = Orphan(1, started: DateTimeOffset.Now.AddMinutes(-5));
        _messages.Answers.Enqueue(PromptResult.No);     // newest: delete
        _messages.Answers.Enqueue(PromptResult.Cancel); // next: keep for later
        Assert.False(await _vm.OfferRecoveryAsync());
        Assert.DoesNotContain(a.Id, _store.ListSessions());
        Assert.Contains(b.Id, _store.ListSessions());
        Assert.Equal(RecorderState.Idle, _vm.State);
    }

    [Fact]
    public async Task Recovery_skips_locked_sessions_and_silently_removes_empty_or_saved_ones()
    {
        var active = Orphan(4);
        var empty = Orphan(0);
        var saved = Orphan(2, saved: true);
        _store.Save(_store.Load(saved.Id)!); // snapshot with IsSaved = true
        using (_store.AcquireLock(active.Id))
        {
            Assert.False(await _vm.OfferRecoveryAsync());
        }
        Assert.Equal(0, _messages.Prompts);
        Assert.Contains(active.Id, _store.ListSessions());
        Assert.DoesNotContain(empty.Id, _store.ListSessions());
        Assert.DoesNotContain(saved.Id, _store.ListSessions());
    }

    [Fact]
    public void Settings_restore_defaults_and_preview_is_lenient()
    {
        var vm = new SettingsViewModel(_settings, new FakeFiles(), new FakeMessages())
        {
            MarkerSize = 80, MarkerColor = "not a colour", OpacityPercent = 90, AnimationMs = "abc", ShowCursorHalo = true,
        };
        Assert.Equal("#FFD400", vm.PreviewSettings.Color);       // invalid colour previews as default
        Assert.Equal(80, vm.PreviewSettings.Size);
        Assert.NotEmpty(vm.Apply());                              // but cannot be saved
        vm.RestoreClickDefaultsCommand.Execute();
        Assert.Equal(ClickVisualizationSettings.Defaults, vm.PreviewSettings);
        Assert.Empty(vm.Apply());
        Assert.Equal(ClickVisualizationSettings.Defaults, _settings.Current.Clicks);
    }

    [Fact]
    public void Settings_apply_click_values()
    {
        var vm = new SettingsViewModel(_settings, new FakeFiles(), new FakeMessages())
        {
            MarkerSize = 48, MarkerColor = "2f80ed", OpacityPercent = 30, AnimationMs = "250",
            ShowLiveIndicators = false, AnnotateScreenshots = true,
        };
        Assert.Empty(vm.Apply());
        var c = _settings.Current.Clicks;
        Assert.Equal((48.0, "#2F80ED", 0.3, 250, false, true), (c.Size, c.Color, c.Opacity, c.AnimationMs, c.ShowLiveIndicators, c.AnnotateScreenshots));
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (!condition())
        {
            if (sw.Elapsed > TimeSpan.FromSeconds(5)) throw new TimeoutException();
            await Task.Delay(10);
        }
    }
}
