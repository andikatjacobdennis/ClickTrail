using StepsRecorder.Core.Input;
using StepsRecorder.Core.Model;
using StepsRecorder.Core.Recording;
using StepsRecorder.Core.Settings;
using StepsRecorder.Core.Storage;
using StepsRecorder.Core.Text;
using StepsRecorder.Export;
using Xunit;
using static StepsRecorder.Core.Input.KeyNames;

namespace StepsRecorder.Tests.Core;

/// <summary>Privacy filtering of UI Automation names.</summary>
public class TargetNamePolicyTests
{
    [Fact]
    public void Password_fields_never_use_their_own_name()
    {
        var (name, note) = TargetNamePolicy.Choose("hunter2", TargetKind.Password, labelName: null);
        Assert.Null(name);
        Assert.Equal(TargetNamePolicy.PasswordNote, note);
        Assert.Equal("Password:", TargetNamePolicy.Choose("hunter2", TargetKind.Password, "Password:").Name);
    }

    [Theory]
    [InlineData("hi")]           // short typed text exposed as the name
    [InlineData("my secret")]
    [InlineData("4111 1111 1111 1111")]
    public void Editable_fields_drop_their_own_name_even_when_short(string exposedText)
    {
        var (name, note) = TargetNamePolicy.Choose(exposedText, TargetKind.Editable, labelName: null);
        Assert.Null(name);
        Assert.Equal(TargetNamePolicy.EditableNote, note);
    }

    [Fact]
    public void Editable_fields_may_use_a_separate_label()
    {
        Assert.Equal("Search", TargetNamePolicy.Choose("typed text", TargetKind.Editable, "Search").Name);
    }

    [Fact]
    public void Other_controls_keep_their_caption()
    {
        Assert.Equal(("Save", null), TargetNamePolicy.Choose("Save", TargetKind.Other, null));
        Assert.Equal(TargetNamePolicy.NoNameNote, TargetNamePolicy.Choose("  ", TargetKind.Other, null).Note);
    }
}

public sealed class ReviewFixesServiceTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly FakeInputService _input = new();
    private readonly FakeWindows _windows = new();
    private readonly FakeInspector _inspector = new();
    private readonly FakeCapture _capture = new();
    private readonly InMemorySettingsService _settings = new();
    private readonly FileRecordingStore _store;
    private readonly RecordingService _service;

    public ReviewFixesServiceTests()
    {
        _store = new FileRecordingStore(_dir.Path);
        _service = new RecordingService(_input, _windows, _inspector, _capture, new FakeEncoder(), _store, _settings, new FakeClock());
    }

    public void Dispose()
    {
        _service.ShutdownAsync().Wait(5000);
        try { _service.CloseSession(deleteData: true); } catch (InvalidOperationException) { }
        _dir.Dispose();
    }

    [Fact]
    public async Task Observer_failure_is_reported_as_fatal_and_pending_steps_are_kept()
    {
        var failed = new TaskCompletionSource<Exception>();
        bool recoverableRaised = false;
        _service.ObservationFailed += (_, ex) => failed.TrySetResult(ex);
        _service.PipelineFaulted += (_, _) => recoverableRaised = true;
        await _service.StartAsync();
        _input.Current.LeftClick(); // pending until flushed
        _input.Current.Fault(new InvalidOperationException("hook thread died"));
        var ex = await failed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("hook thread died", ex.Message);
        Assert.False(recoverableRaised);
        var session = await _service.StopAsync();
        Assert.Equal(ActionKind.LeftClick, Assert.Single(session.Steps).Action);
    }

    [Fact]
    public async Task Drag_end_and_drop_target_are_stored_described_and_exported()
    {
        _inspector.Handler = p => Task.FromResult(p.X < 200
            ? new UiElementInfo("report.txt", "list item", null)
            : new UiElementInfo("Archive", "list item", null));
        await _service.StartAsync();
        _input.Current.Drag(100, 100, 400, 260);
        var session = await _service.StopAsync();

        var step = Assert.Single(session.Steps);
        Assert.Equal(ActionKind.Drag, step.Action);
        Assert.Equal(new PixelPoint(100, 100), step.Pointer);
        Assert.Equal(new PixelPoint(400, 260), step.DragEndPoint);
        Assert.Equal("Archive", step.DropTargetName);
        Assert.Equal("User dragged “report.txt” to “Archive” in Example Editor", step.Description);

        var reloaded = _store.Load(session.Id)!;
        Assert.Equal(new PixelPoint(400, 260), reloaded.Steps[0].DragEndPoint);

        var md = MarkdownDocumentWriter.Write(reloaded, new HashSet<int>());
        Assert.Contains("**Drag:** from 100, 100 to 400, 260 (onto “Archive”)", md);
    }

    [Fact]
    public async Task Lost_ctrl_release_does_not_turn_typing_into_shortcuts()
    {
        await _service.StartAsync();
        var run = _input.Current;
        run.Send(RawInputKind.KeyDown, vk: VK_LCONTROL);
        run.SkipIds(1);              // the Ctrl release was dropped by the full queue
        _windows.HeldModifiers = Array.Empty<int>(); // Ctrl is not physically held any more
        foreach (var c in "SECRET")
        {
            run.Send(RawInputKind.KeyDown, vk: c);
            run.Send(RawInputKind.KeyUp, vk: c);
        }
        var session = await _service.StopAsync();
        Assert.Empty(session.Steps);
    }

    [Fact]
    public async Task Resync_keeps_modifiers_that_are_really_still_held()
    {
        await _service.StartAsync();
        var run = _input.Current;
        run.Send(RawInputKind.KeyDown, vk: VK_LCONTROL);
        run.SkipIds(3);
        _windows.HeldModifiers = new[] { VK_LCONTROL };
        run.Send(RawInputKind.KeyDown, vk: 'S');
        run.Send(RawInputKind.KeyUp, vk: 'S');
        var session = await _service.StopAsync();
        Assert.Equal("Ctrl+S", Assert.Single(session.Steps).KeyChord);
    }

    [Fact]
    public async Task Steps_are_journalled_without_rewriting_the_snapshot()
    {
        await _service.StartAsync();
        var snapshot = Path.Combine(_store.SessionFolder(_service.Session!.Id), FileRecordingStore.MetadataFile);
        long sizeBefore = new FileInfo(snapshot).Length;
        for (int i = 0; i < 30; i++) _input.Current.RightClick(x: i);
        var journal = Path.Combine(_store.SessionFolder(_service.Session!.Id), FileRecordingStore.JournalFile);
        // A step joins the in-memory session just before its journal line is written; wait for the file itself.
        await WaitUntil(() => FileRecordingStore.ReadJournalLines(journal).Length == 30);

        Assert.Equal(sizeBefore, new FileInfo(snapshot).Length); // snapshot untouched while recording
        Assert.Equal(30, _store.Load(_service.Session!.Id)!.Steps.Count);

        var session = await _service.StopAsync();
        Assert.False(File.Exists(journal)); // compacted into the snapshot at stop
        Assert.Equal(30, _store.Load(session.Id)!.Steps.Count);
    }

    [Fact]
    public async Task Session_is_locked_while_owned_and_released_on_close()
    {
        await _service.StartAsync();
        var id = _service.Session!.Id;
        Assert.True(_store.IsLocked(id));
        await _service.StopAsync();
        Assert.True(_store.IsLocked(id));
        _service.CloseSession(deleteData: false);
        Assert.False(_store.IsLocked(id));
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (!condition())
        {
            if (sw.Elapsed > TimeSpan.FromSeconds(10)) throw new TimeoutException();
            await Task.Delay(20);
        }
    }
}

public sealed class JournalStoreTests : IDisposable
{
    private readonly TempDir _dir = new();
    public void Dispose() => _dir.Dispose();

    private static RecordedStep Step(int n) => new()
    {
        Number = n, Description = "d" + n, Action = ActionKind.LeftClick, Timestamp = DateTimeOffset.Now,
        ScreenshotStatus = ScreenshotStatus.Disabled,
    };

    [Fact]
    public void Torn_last_line_after_a_crash_is_ignored()
    {
        var store = new FileRecordingStore(_dir.Path);
        var s = new RecordingSession { StartedAt = DateTimeOffset.Now };
        store.Create(s);
        store.AppendStep(s.Id, Step(1));
        store.AppendStep(s.Id, Step(2));
        File.AppendAllText(Path.Combine(store.SessionFolder(s.Id), FileRecordingStore.JournalFile), "{\"step\":{\"number\":3,\"desc");
        var loaded = store.Load(s.Id)!;
        Assert.Equal(new[] { 1, 2 }, loaded.Steps.Select(x => x.Number));
        Assert.Null(loaded.EndedAt);
    }

    [Fact]
    public void Expiry_entries_and_duplicate_steps_replay_idempotently()
    {
        var store = new FileRecordingStore(_dir.Path);
        var s = new RecordingSession { StartedAt = DateTimeOffset.Now };
        s.Steps.Add(Step(1));
        store.Create(s);
        store.AppendStep(s.Id, Step(1)); // already in the snapshot (crash between snapshot and journal delete)
        var captured = Step(2);
        captured.ScreenshotStatus = ScreenshotStatus.Captured;
        captured.ScreenshotFile = "img/0002.png";
        using (store.CreateScreenshot(s.Id, 2, out _)) { }
        store.AppendStep(s.Id, captured);
        store.AppendExpired(s.Id, 2);
        var loaded = store.Load(s.Id)!;
        Assert.Equal(new[] { 1, 2 }, loaded.Steps.Select(x => x.Number));
        Assert.Equal(ScreenshotStatus.Expired, loaded.Steps[1].ScreenshotStatus);
        Assert.Null(loaded.Steps[1].ScreenshotFile);
    }

    [Fact]
    public void Stale_lock_left_by_a_crash_is_not_treated_as_owned()
    {
        var store = new FileRecordingStore(_dir.Path);
        var s = new RecordingSession { StartedAt = DateTimeOffset.Now };
        store.Create(s);
        File.WriteAllText(Path.Combine(store.SessionFolder(s.Id), FileRecordingStore.LockFile), "");
        Assert.False(store.IsLocked(s.Id));
        using (store.AcquireLock(s.Id)) Assert.True(store.IsLocked(s.Id));
        Assert.False(store.IsLocked(s.Id));
    }
}

public class InputResyncTests
{
    [Fact]
    public void Resync_emits_pending_and_replaces_key_state()
    {
        var g = new InputGrouper(new GroupingOptions { TicksPerMillisecond = 1 });
        g.Process(new RawInputEvent(1, RawInputKind.KeyDown, 0, VirtualKey: VK_LCONTROL));
        g.Process(new RawInputEvent(2, RawInputKind.MouseDown, 10, MouseButton.Left, new PixelPoint(5, 5)));
        // The button release and Ctrl release were lost.
        var flushed = g.Resync(Array.Empty<int>());
        Assert.Equal(ActionKind.LeftClick, Assert.Single(flushed).Kind);
        Assert.Equal(InputDisposition.Ignore, g.Process(new RawInputEvent(5, RawInputKind.KeyDown, 20, VirtualKey: 'S')).Disposition);
    }
}
