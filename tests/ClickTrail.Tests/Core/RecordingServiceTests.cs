using ClickTrail.Core.Input;
using ClickTrail.Core.Model;
using ClickTrail.Core.Recording;
using ClickTrail.Core.Settings;
using ClickTrail.Core.Storage;
using Xunit;
using static ClickTrail.Core.Input.KeyNames;

namespace ClickTrail.Tests.Core;

public sealed class RecordingServiceTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly FakeInputService _input = new();
    private readonly FakeWindows _windows = new();
    private readonly FakeInspector _inspector = new();
    private readonly FakeCapture _capture = new();
    private readonly FakeEncoder _encoder = new();
    private readonly InMemorySettingsService _settings = new();
    private readonly FileRecordingStore _store;
    private readonly RecordingService _service;
    private readonly SemaphoreSlim _stepSignal = new(0);

    public RecordingServiceTests()
    {
        _store = new FileRecordingStore(_dir.Path);
        _service = Create();
    }

    private RecordingService Create(int maxFrames = 4, TimeSpan? inspectionTimeout = null)
    {
        var s = new RecordingService(_input, _windows, _inspector, _capture, _encoder, _store, _settings, new FakeClock())
        {
            MaxFramesInFlight = maxFrames,
            InspectionTimeout = inspectionTimeout ?? TimeSpan.FromSeconds(2),
        };
        s.StepRecorded += (_, _) => _stepSignal.Release();
        return s;
    }

    public void Dispose()
    {
        _service.ShutdownAsync().Wait(5000);
        _dir.Dispose();
    }

    private async Task WaitForSteps(int count)
    {
        for (int i = 0; i < count; i++)
            Assert.True(await _stepSignal.WaitAsync(TimeSpan.FromSeconds(10)), $"Timed out waiting for step {i + 1} of {count}");
    }

    [Fact]
    public async Task Click_produces_a_described_step_with_a_screenshot_file()
    {
        await _service.StartAsync();
        _input.Current.RightClick();
        await WaitForSteps(1);
        var session = await _service.StopAsync();

        var step = Assert.Single(session.Steps);
        Assert.Equal(1, step.Number);
        Assert.Equal(ActionKind.RightClick, step.Action);
        Assert.Equal("User right-clicked “Save” in Example Editor", step.Description);
        Assert.Equal("button", step.TargetControlType);
        Assert.Equal("Untitled - Example Editor", step.WindowTitle);
        Assert.Equal(4242, step.ProcessId);
        Assert.Equal(ScreenshotStatus.Captured, step.ScreenshotStatus);
        Assert.Equal("img/0001.png", step.ScreenshotFile);
        Assert.NotNull(_store.ResolveScreenshot(session.Id, step.ScreenshotFile));
        Assert.Equal(session.StartedAt.Offset, step.Timestamp.Offset);
        Assert.True(step.Elapsed >= TimeSpan.Zero);
    }

    [Fact]
    public async Task Stop_flushes_a_pending_left_click()
    {
        await _service.StartAsync();
        _input.Current.LeftClick();
        var session = await _service.StopAsync();
        Assert.Equal(ActionKind.LeftClick, Assert.Single(session.Steps).Action);
    }

    [Fact]
    public async Task Pending_left_click_is_emitted_after_the_double_click_time()
    {
        await _service.StartAsync();
        _input.Current.LeftClick();
        await WaitForSteps(1); // emitted by the observer's deadline, not by Stop
        Assert.Single(_service.Session!.Steps);
    }

    [Fact]
    public async Task Clicks_on_recorder_windows_are_excluded()
    {
        await _service.StartAsync();
        _input.Current.RightClick(x: 20_000);
        _input.Current.LeftClick(x: 20_000);
        _input.Current.RightClick(x: 50);
        await WaitForSteps(1);
        var session = await _service.StopAsync();
        Assert.Single(session.Steps);
        Assert.Equal(new PixelPoint(50, 100), session.Steps[0].Pointer);
    }

    [Fact]
    public async Task Typed_text_is_not_stored_anywhere()
    {
        await _service.StartAsync();
        foreach (var c in "SECRETPW")
        {
            _input.Current.Send(RawInputKind.KeyDown, vk: c);
            _input.Current.Send(RawInputKind.KeyUp, vk: c);
        }
        _input.Current.Send(RawInputKind.KeyDown, vk: VK_LCONTROL);
        _input.Current.Send(RawInputKind.KeyDown, vk: 'S');
        _input.Current.Send(RawInputKind.KeyUp, vk: 'S');
        _input.Current.Send(RawInputKind.KeyUp, vk: VK_LCONTROL);
        var session = await _service.StopAsync();

        var step = Assert.Single(session.Steps);
        Assert.Equal("Ctrl+S", step.KeyChord);
        var json = await File.ReadAllTextAsync(Path.Combine(_store.SessionFolder(session.Id), FileRecordingStore.MetadataFile));
        Assert.DoesNotContain("SECRET", json);
        Assert.DoesNotContain("\"PW", json);
    }

    [Fact]
    public async Task Pause_stops_collection_and_resume_continues_the_same_session()
    {
        await _service.StartAsync();
        var firstRun = _input.Current;
        firstRun.RightClick();
        await WaitForSteps(1);
        await _service.PauseAsync();
        Assert.True(firstRun.Stopped);
        Assert.False(_service.IsObserving);
        firstRun.RightClick(); // ignored: the run is stopped

        var id = _service.Session!.Id;
        await _service.ResumeAsync();
        Assert.Equal(2, _input.Runs.Count);
        _input.Current.RightClick(x: 300);
        await WaitForSteps(1);
        var session = await _service.StopAsync();

        Assert.Equal(id, session.Id);
        Assert.Equal(new[] { 1, 2 }, session.Steps.Select(s => s.Number));
        Assert.Equal(300, session.Steps[1].Pointer!.Value.X);
    }

    [Fact]
    public async Task Slow_ui_automation_does_not_reorder_steps()
    {
        var slow = new TaskCompletionSource<UiElementInfo>();
        int calls = 0;
        _inspector.Handler = p => Interlocked.Increment(ref calls) == 1
            ? slow.Task
            : Task.FromResult(new UiElementInfo("Second", "button", null));
        await _service.StartAsync();
        _input.Current.RightClick(x: 10);
        _input.Current.RightClick(x: 20);
        await Task.Delay(200);
        slow.SetResult(new UiElementInfo("First", "button", null));
        await WaitForSteps(2);
        var session = await _service.StopAsync();
        Assert.Equal(new[] { "First", "Second" }, session.Steps.Select(s => s.TargetName));
        Assert.Equal(new[] { 10, 20 }, session.Steps.Select(s => s.Pointer!.Value.X));
    }

    [Fact]
    public async Task Hung_ui_automation_falls_back_without_dropping_the_step()
    {
        var service = Create(inspectionTimeout: TimeSpan.FromMilliseconds(150));
        _inspector.Handler = _ => new TaskCompletionSource<UiElementInfo>().Task; // never completes
        await service.StartAsync();
        _input.Current.RightClick();
        var session = await service.StopAsync();
        var step = Assert.Single(session.Steps);
        Assert.Null(step.TargetName);
        Assert.Equal("User right-clicked in Example Editor", step.Description);
        Assert.Contains("did not respond", step.InspectionNote);
        service.CloseSession(deleteData: true);
    }

    [Fact]
    public async Task Capture_failure_is_reported_not_fabricated()
    {
        _capture.Handler = _ => CaptureResult.Failed("a secure desktop was active");
        await _service.StartAsync();
        _input.Current.RightClick();
        var session = await _service.StopAsync();
        var step = Assert.Single(session.Steps);
        Assert.Equal(ScreenshotStatus.Failed, step.ScreenshotStatus);
        Assert.Equal("a secure desktop was active", step.ScreenshotNote);
        Assert.Null(step.ScreenshotFile);
        Assert.Equal(1, session.FailedCaptures);
    }

    [Fact]
    public async Task Encoding_failure_is_reported_and_partial_file_removed()
    {
        _encoder.FailWith = new IOException("disk", unchecked((int)0x80070070));
        await _service.StartAsync();
        _input.Current.RightClick();
        var session = await _service.StopAsync();
        var step = Assert.Single(session.Steps);
        Assert.Equal(ScreenshotStatus.Failed, step.ScreenshotStatus);
        Assert.Equal("the disk is full", step.ScreenshotNote);
        Assert.Empty(Directory.GetFiles(Path.Combine(_store.SessionFolder(session.Id), "img")));
    }

    [Fact]
    public async Task Disabled_capture_records_steps_without_capturing()
    {
        _settings.TryUpdate(new RecorderSettings { EnableScreenCapture = false });
        await _service.StartAsync();
        _input.Current.RightClick();
        var session = await _service.StopAsync();
        Assert.Equal(ScreenshotStatus.Disabled, Assert.Single(session.Steps).ScreenshotStatus);
        Assert.Equal(0, _capture.Captures);
    }

    [Fact]
    public async Task Frames_in_flight_are_bounded_and_overflow_is_reported_as_dropped()
    {
        var gate = new ManualResetEventSlim(false);
        _encoder.Gate = gate;
        var service = Create(maxFrames: 1);
        await service.StartAsync();
        _input.Current.RightClick(x: 1);
        // Wait for the real condition instead of a fixed delay: the first frame is blocked in the encoder ...
        Assert.True(_encoder.Entered.Wait(TimeSpan.FromSeconds(10)), "the first frame never reached the encoder");
        _input.Current.RightClick(x: 2);
        _input.Current.RightClick(x: 3);
        // ... and the recorder has taken the next two clicks off the input queue.
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (_input.Current.Pending > 0 && DateTime.UtcNow < deadline) await Task.Delay(10);
        await Task.Delay(100); // let the last dequeued click finish its capture decision
        gate.Set();
        var session = await service.StopAsync();
        Assert.Equal(new[] { ScreenshotStatus.Captured, ScreenshotStatus.Dropped, ScreenshotStatus.Dropped },
            session.Steps.Select(s => s.ScreenshotStatus));
        Assert.Equal(2, session.FailedCaptures);
        Assert.Equal(0, service.FramesInFlight);
        service.CloseSession(deleteData: true);
    }

    [Fact]
    public async Task Retention_deletes_old_screenshot_files_but_keeps_steps()
    {
        _settings.TryUpdate(new RecorderSettings { RecentScreenCaptureCount = 2 });
        await _service.StartAsync();
        for (int i = 0; i < 4; i++) _input.Current.RightClick(x: i);
        var session = await _service.StopAsync();
        Assert.Equal(4, session.Steps.Count);
        Assert.Equal(new[] { ScreenshotStatus.Expired, ScreenshotStatus.Expired, ScreenshotStatus.Captured, ScreenshotStatus.Captured },
            session.Steps.Select(s => s.ScreenshotStatus));
        var files = Directory.GetFiles(Path.Combine(_store.SessionFolder(session.Id), "img")).Select(Path.GetFileName).OrderBy(f => f);
        Assert.Equal(new[] { "0003.png", "0004.png" }, files);
    }

    [Fact]
    public async Task Comments_are_ordered_after_earlier_actions()
    {
        await _service.StartAsync();
        _input.Current.LeftClick(); // pending until flushed by pause
        await _service.PauseAsync();
        await _service.AddCommentAsync(new CommentInput("The option is missing.\nSecond line", new PixelRect(5, 5, 20, 10),
            FakeCapture.NewFrame(), null, System.Diagnostics.Stopwatch.GetTimestamp()));
        await _service.ResumeAsync();
        _input.Current.RightClick();
        var session = await _service.StopAsync();
        Assert.Equal(new[] { ActionKind.LeftClick, ActionKind.Comment, ActionKind.RightClick }, session.Steps.Select(s => s.Action));
        var comment = session.Steps[1];
        Assert.Equal("The option is missing.\nSecond line", comment.Comment);
        Assert.Equal(new PixelRect(5, 5, 20, 10), comment.CommentRegion);
        Assert.Equal(ScreenshotStatus.Captured, comment.ScreenshotStatus);
    }

    [Fact]
    public async Task Session_survives_reload_from_the_store()
    {
        await _service.StartAsync();
        _input.Current.RightClick();
        var session = await _service.StopAsync();
        var loaded = _store.Load(session.Id)!;
        Assert.Equal(session.Steps.Count, loaded.Steps.Count);
        Assert.Equal(session.Steps[0].Description, loaded.Steps[0].Description);
        Assert.Equal(RecordingSession.CurrentSchemaVersion, loaded.SchemaVersion);
        Assert.NotNull(loaded.EndedAt);
    }

    [Fact]
    public async Task Start_failure_leaves_no_session_behind()
    {
        _input.FailWith = new InvalidOperationException("hooks unavailable");
        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.StartAsync());
        Assert.Null(_service.Session);
        Assert.Empty(_store.ListSessions());
    }

    [Fact]
    public async Task Starting_twice_is_rejected()
    {
        await _service.StartAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.StartAsync());
    }

    [Fact]
    public async Task Closing_a_session_deletes_data_only_when_asked()
    {
        await _service.StartAsync();
        _input.Current.RightClick();
        var session = await _service.StopAsync();
        _service.CloseSession(deleteData: false);
        Assert.Contains(session.Id, _store.ListSessions());
        _store.Delete(session.Id);
        Assert.Empty(_store.ListSessions());
    }

    [Fact]
    public async Task Close_session_while_recording_is_refused()
    {
        await _service.StartAsync();
        Assert.Throws<InvalidOperationException>(() => _service.CloseSession(deleteData: true));
    }

    [Fact]
    public async Task Dropped_input_events_are_counted()
    {
        await _service.StartAsync();
        _input.Current.DroppedEvents = 3;
        var session = await _service.StopAsync();
        Assert.Equal(3, session.DroppedInputEvents);
    }
}

public sealed class FileRecordingStoreTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    [Fact]
    public void Rejects_unknown_schema_versions()
    {
        var store = new FileRecordingStore(_dir.Path);
        var s = new RecordingSession { StartedAt = DateTimeOffset.Now, SchemaVersion = 99 };
        store.Create(s);
        Assert.Throws<InvalidDataException>(() => store.Load(s.Id));
    }

    [Fact]
    public void Screenshot_references_outside_the_session_are_dropped_on_load()
    {
        var store = new FileRecordingStore(_dir.Path);
        var s = new RecordingSession { StartedAt = DateTimeOffset.Now };
        s.Steps.Add(new RecordedStep { Number = 1, ScreenshotFile = "../../../Windows/win.ini", ScreenshotStatus = ScreenshotStatus.Captured });
        store.Create(s);
        var loaded = store.Load(s.Id)!;
        Assert.Null(loaded.Steps[0].ScreenshotFile);
        Assert.Equal(ScreenshotStatus.Failed, loaded.Steps[0].ScreenshotStatus);
        Assert.Null(store.ResolveScreenshot(s.Id, "..\\..\\x.png"));
        Assert.Null(store.ResolveScreenshot(s.Id, "C:\\Windows\\win.ini"));
    }

    [Fact]
    public void Screenshot_files_are_never_overwritten()
    {
        var store = new FileRecordingStore(_dir.Path);
        var s = new RecordingSession { StartedAt = DateTimeOffset.Now };
        store.Create(s);
        using (store.CreateScreenshot(s.Id, 1, out var name)) Assert.Equal("img/0001.png", name);
        Assert.Throws<IOException>(() => store.CreateScreenshot(s.Id, 1, out _));
    }
}
