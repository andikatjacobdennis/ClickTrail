using ClickTrail.Core.Imaging;
using ClickTrail.Core.Model;
using ClickTrail.Core.Recording;
using ClickTrail.Core.Settings;
using ClickTrail.Core.State;
using ClickTrail.Core.Storage;
using ClickTrail.Presentation.Services;
using ClickTrail.Presentation.ViewModels;
using ClickTrail.Tests.Presentation;
using ClickTrail.Windows;
using Xunit;

namespace ClickTrail.Tests.Core;

/// <summary>What to record (scope, ignore and black-out lists), the rules behind them, and their settings.</summary>
public sealed class RecordingScopeTests
{
    private static readonly IReadOnlyList<PixelRect> TwoScreens = new[] { new PixelRect(0, 0, 1920, 1080), new PixelRect(1920, 0, 1280, 1024) };

    [Theory]
    [InlineData("Orders.exe", "orders")]
    [InlineData("  \"C:\\Tools\\Mail.EXE\" ", "mail")]
    [InlineData("chat", "chat")]
    [InlineData("", "")]
    public void Program_names_compare_without_path_case_or_exe(string typed, string expected) =>
        Assert.Equal(expected, ProgramNames.Normalize(typed));

    [Fact]
    public void Program_lists_split_on_commas_and_lines_without_duplicates()
    {
        Assert.Equal(new[] { "mail", "chat", "vault" }, ProgramNames.ParseList("Mail.exe, chat;\nvault, MAIL"));
        Assert.True(ProgramNames.Contains(new[] { "mail" }, "MAIL.EXE"));
        Assert.False(ProgramNames.Contains(new[] { "mail" }, null));
    }

    [Fact]
    public void Ignored_programs_and_one_program_scope_filter_input()
    {
        var ignore = new RecordingOptions { IgnoredApps = new[] { "vault" } };
        Assert.False(RecordingScope.Accepts(ignore, "Vault.exe", new PixelPoint(5, 5), null, TwoScreens));
        Assert.True(RecordingScope.Accepts(ignore, "editor.exe", new PixelPoint(5, 5), null, TwoScreens));

        var one = new RecordingOptions { Scope = RecordScope.OneApp, ScopeApp = "editor" };
        Assert.True(RecordingScope.Accepts(one, "Editor.exe", null, null, TwoScreens));
        Assert.False(RecordingScope.Accepts(one, "browser.exe", new PixelPoint(5, 5), null, TwoScreens));
        Assert.False(RecordingScope.Accepts(one, null, new PixelPoint(5, 5), null, TwoScreens));
        Assert.True(RecordingScope.Filters(one));
        Assert.False(RecordingScope.Filters(RecordingOptions.Defaults));
    }

    [Fact]
    public void Region_and_screen_scope_use_the_click_point_or_the_window_for_keys()
    {
        var region = new RecordingOptions { Scope = RecordScope.Region, ScopeRegion = new PixelRect(100, 100, 400, 300) };
        Assert.True(RecordingScope.Accepts(region, "a", new PixelPoint(150, 150), null, TwoScreens));
        Assert.False(RecordingScope.Accepts(region, "a", new PixelPoint(50, 150), null, TwoScreens));
        Assert.True(RecordingScope.Accepts(region, "a", null, new PixelRect(0, 0, 200, 200), TwoScreens));   // keys: window overlaps
        Assert.False(RecordingScope.Accepts(region, "a", null, new PixelRect(900, 900, 50, 50), TwoScreens));

        var screen2 = new RecordingOptions { Scope = RecordScope.Monitor, ScopeMonitor = 1 };
        Assert.True(RecordingScope.Accepts(screen2, "a", new PixelPoint(2000, 10), null, TwoScreens));
        Assert.False(RecordingScope.Accepts(screen2, "a", new PixelPoint(10, 10), null, TwoScreens));
        Assert.True(RecordingScope.Accepts(screen2, "a", new PixelPoint(10, 10), null, TwoScreens.Take(1).ToList())); // screen gone: keep input
    }

    [Fact]
    public void Crop_keeps_the_window_or_area_and_maps_scaled_frames()
    {
        Assert.Equal(new PixelRect(10, 10, 300, 200),
            RecordingScope.CropFor(new RecordingOptions { Scope = RecordScope.OneApp, ScopeApp = "x" }, new PixelRect(10, 10, 300, 200)));
        Assert.Null(RecordingScope.CropFor(RecordingOptions.Defaults, new PixelRect(10, 10, 300, 200)));

        // A 400x200 screen stored at half size (200x100): cropping screen (100,50)-(300,150) keeps image (50,25)-(150,75).
        using var frame = CapturedFrame.Allocate(new PixelRect(0, 0, 200, 100));
        var scaled = new CapturedFrame(new PixelRect(0, 0, 400, 200), 200, 100, frame.Stride, frame.Pixels);
        using var cropped = RecordingScope.Crop(scaled, new PixelRect(100, 50, 200, 100));
        Assert.Equal((100, 50), (cropped!.Width, cropped.Height));
        Assert.Same(scaled, RecordingScope.Crop(scaled, new PixelRect(0, 0, 400, 200))); // nothing to cut
        // None of the area on this screen: nothing is kept (not the whole screen).
        Assert.Null(RecordingScope.Crop(scaled, new PixelRect(500, 0, 100, 100)));
        // An edge that rounding takes past the frame is kept inside it.
        var odd = new CapturedFrame(new PixelRect(0, 0, 301, 201), 200, 100, frame.Stride, frame.Pixels);
        using var edge = RecordingScope.Crop(odd, new PixelRect(150, 100, 151, 101));
        Assert.Equal((101, 51), (edge!.Width, edge.Height));   // to the frame's right and bottom edges, not past them
    }

    [Fact]
    public void Masked_programs_are_blacked_out_where_their_windows_are()
    {
        using var frame = CapturedFrame.Allocate(new PixelRect(1000, 0, 100, 100));
        Array.Fill(frame.Pixels, (byte)255);
        var options = new RecordingOptions { MaskedApps = new[] { "mail" } };
        var windows = new[]
        {
            new VisibleWindow(new PixelRect(1010, 10, 20, 20), "Mail.exe"),
            new VisibleWindow(new PixelRect(1050, 50, 20, 20), "editor.exe"),
            new VisibleWindow(new PixelRect(0, 0, 50, 50), "mail.exe"), // on another screen
        };
        Assert.Equal(1, RecordingScope.Mask(frame, options, windows));
        Assert.Equal(0, frame.Pixels[(15 * frame.Stride) + 15 * 4]);
        Assert.Equal(255, frame.Pixels[(55 * frame.Stride) + 55 * 4]);
        Assert.Equal(0, RecordingScope.Mask(frame, RecordingOptions.Defaults, windows));
    }

    [Fact]
    public void Options_are_validated()
    {
        Assert.Empty(RecordingOptions.Defaults.Validate());
        Assert.NotEmpty(new RecordingOptions { Scope = RecordScope.OneApp }.Validate());
        Assert.NotEmpty(new RecordingOptions { Scope = RecordScope.Region, ScopeRegion = new PixelRect(0, 0, 10, 10) }.Validate());
        Assert.NotEmpty(new RecordingOptions { CountdownSeconds = 11 }.Validate());
        Assert.NotEmpty(new RecordingOptions { MaxSteps = -1 }.Validate());
        Assert.NotEmpty(new RecordingOptions { MaxMinutes = 2000 }.Validate());
        Assert.NotEmpty(new InMemorySettingsService().TryUpdate(new RecorderSettings { Recording = new RecordingOptions { CountdownSeconds = -1 } }));
    }

    [Fact]
    public void Remembered_ui_state_survives_restarts_and_suggests_the_last_folder_and_type()
    {
        using var dir = new TempDir();
        var path = Path.Combine(dir.Path, "ui-state.json");
        var state = new UiState(path);
        Assert.Null(state.SuggestSavePath("Recording"));
        state.Update(s => s with { ToolbarLeft = 120, ToolbarTop = 40, LastSavePath = Path.Combine(dir.Path, "Old guide.pdf") });

        var again = new UiState(path);
        Assert.Equal(120, again.Current.ToolbarLeft);
        Assert.Equal(Path.Combine(dir.Path, "Recording.pdf"), again.SuggestSavePath("Recording"));

        File.WriteAllText(path, "{ \"ToolbarLeft\": 1e300 }");
        Assert.Null(new UiState(path).Current.ToolbarLeft);
        File.WriteAllText(path, "not json");
        Assert.Null(new UiState(path).Current.LastSavePath);
    }
}

/// <summary>The recording service applies scope, ignore list, crop and black-out while recording.</summary>
public sealed class RecordingServiceScopeTests : IDisposable
{
    private readonly FakeInputService _input = new();
    private readonly FakeWindows _windows = new();
    private readonly FakeCapture _capture = new();
    private readonly TempDir _dir = new();
    private readonly InMemorySettingsService _settings = new();
    private readonly RecordingService _service;
    private readonly SemaphoreSlim _steps = new(0);

    public RecordingServiceScopeTests()
    {
        _service = new RecordingService(_input, _windows, new FakeInspector(), _capture, new FakeEncoder(), new FileRecordingStore(_dir.Path), _settings, new FakeClock());
        _service.StepRecorded += (_, _) => _steps.Release();
    }

    public void Dispose()
    {
        _service.ShutdownAsync().Wait(5000);
        _dir.Dispose();
    }

    private void Use(RecordingOptions o) => Assert.Empty(_settings.TryUpdate(new RecorderSettings { Recording = o }));

    [Fact]
    public async Task Input_in_ignored_programs_is_not_recorded()
    {
        Use(new RecordingOptions { IgnoredApps = new[] { "editor" } });
        await _service.StartAsync();
        _input.Current.RightClick();
        _input.Current.RightClick();
        var session = await _service.StopAsync();
        Assert.Empty(session.Steps);
    }

    [Fact]
    public async Task Area_scope_skips_clicks_outside_and_crops_screenshots_to_the_area()
    {
        Use(new RecordingOptions { Scope = RecordScope.Region, ScopeRegion = new PixelRect(0, 0, 40, 40) });
        await _service.StartAsync();
        _input.Current.RightClick(x: 50, y: 30); // outside the area
        _input.Current.RightClick(x: 20, y: 20);
        Assert.True(await _steps.WaitAsync(TimeSpan.FromSeconds(10)));
        var session = await _service.StopAsync();
        var step = Assert.Single(session.Steps);
        Assert.Equal(new PixelPoint(20, 20), step.Pointer);
        Assert.Equal(new PixelRect(0, 0, 40, 40), step.ScreenshotBounds);
    }

    [Fact]
    public async Task Masked_program_windows_are_blacked_out_and_counted_as_hidden()
    {
        Use(new RecordingOptions { MaskedApps = new[] { "mail" } });
        _windows.Visible.Add(new VisibleWindow(new PixelRect(0, 0, 20, 20), "mail.exe"));
        await _service.StartAsync();
        _input.Current.RightClick(x: 30, y: 30);
        Assert.True(await _steps.WaitAsync(TimeSpan.FromSeconds(10)));
        var session = await _service.StopAsync();
        Assert.Equal(1, Assert.Single(session.Steps).RedactedAreas);
    }

    [Fact]
    public async Task A_custom_description_names_a_capture_now_step()
    {
        await _service.StartAsync();
        var shot = _capture.CaptureMonitorAt(new PixelPoint(1, 1));
        await _service.AddCommentAsync(new CommentInput("", null, shot.Frame, null, 0, "Screenshot taken"));
        Assert.True(await _steps.WaitAsync(TimeSpan.FromSeconds(10)));
        var session = await _service.StopAsync();
        var step = Assert.Single(session.Steps);
        Assert.Equal("Screenshot taken", step.Description);
        Assert.Null(step.Comment);
        Assert.Equal("Screenshot taken", ClickTrail.Core.Text.StepText.Heading(step));
        Assert.True(step.HasScreenshot);
    }
}

/// <summary>Countdown, limits, capture now, global shortcuts, lock pause and the Recording settings.</summary>
public sealed class RecordingControlsViewModelTests : IDisposable
{
    private sealed class FakeCountdown : ICountdownUi
    {
        public bool Answer = true;
        public int Runs;
        public Task<bool> RunAsync(int seconds) { Runs++; return Task.FromResult(Answer); }
    }

    private readonly FakeRecordingService _rec = new();
    private readonly InMemorySettingsService _settings = new();
    private readonly FakeMessages _messages = new();
    private readonly FakeFiles _files = new();
    private readonly FakeCountdown _countdown = new();
    private readonly TempDir _dir = new();
    private readonly UiState _ui;
    private readonly RecorderViewModel _vm;

    public RecordingControlsViewModelTests()
    {
        _ui = new UiState(Path.Combine(_dir.Path, "ui.json"));
        _vm = new RecorderViewModel(_rec, _settings, new FakeExporter(), new FileRecordingStore(_dir.Path), new FakeCapture(), new FakeCommentUi(),
            _messages, _files, new FakeDialogs(), new NullShell(), new FakeClock(), new FakeOverlay(), new FakeEditor(),
            countdown: _countdown, uiState: _ui);
    }

    public void Dispose() => _dir.Dispose();

    private void Use(RecordingOptions o) => Assert.Empty(_settings.TryUpdate(_settings.Current with { Recording = o }));

    [Fact]
    public async Task Countdown_runs_first_and_cancelling_it_does_not_start()
    {
        await _vm.StartAsync();
        Assert.Equal(0, _countdown.Runs); // off by default
        await _vm.StopAsync();
        _vm.NewRecordingCommand.Execute();

        Use(new RecordingOptions { CountdownSeconds = 3 });
        var fresh = new RecorderViewModel(new FakeRecordingService(), _settings, new FakeExporter(), new FileRecordingStore(_dir.Path), new FakeCapture(),
            new FakeCommentUi(), _messages, _files, new FakeDialogs(), new NullShell(), new FakeClock(), new FakeOverlay(), new FakeEditor(), countdown: _countdown);
        _countdown.Answer = false;
        await fresh.StartAsync();
        Assert.Equal(RecorderState.Idle, fresh.State);
        _countdown.Answer = true;
        await fresh.StartAsync();
        Assert.Equal(RecorderState.Recording, fresh.State);
        Assert.Equal(2, _countdown.Runs);
    }

    [Fact]
    public async Task Step_limit_stops_the_recording_by_itself()
    {
        Use(new RecordingOptions { MaxSteps = 2 });
        await _vm.StartAsync();
        _rec.RaiseStep();
        Assert.Equal(RecorderState.Recording, _vm.State);
        _rec.RaiseStep();
        for (int i = 0; i < 100 && _vm.State != RecorderState.Review; i++) await Task.Delay(10);
        Assert.Equal(RecorderState.Review, _vm.State);
        Assert.Equal(1, _rec.Stops);
    }

    [Fact]
    public async Task A_time_limit_from_an_earlier_recording_never_stops_a_later_one()
    {
        await _vm.StartAsync();
        await _vm.AutoStopAsync(generation: 999, "a stale limit");
        Assert.Equal(RecorderState.Recording, _vm.State);
    }

    [Fact]
    public async Task Capture_now_adds_a_named_step_only_while_recording()
    {
        Assert.False(await _vm.CaptureNowAsync());
        await _vm.StartAsync();
        Assert.True(_vm.CaptureNowCommand.CanExecute());
        Assert.True(await _vm.CaptureNowAsync());
        var c = Assert.Single(_rec.Comments);
        Assert.Equal("Screenshot taken", c.Description);
        Assert.NotNull(c.Frame);
        await _vm.PauseAsync();
        Assert.False(_vm.CaptureNowCommand.CanExecute());
    }

    [Fact]
    public async Task Global_shortcuts_start_pause_resume_and_stop()
    {
        await _vm.HandleHotkeyAsync(ClickTrail.Windows.HotkeyAction.StartOrResume);
        Assert.Equal(RecorderState.Recording, _vm.State);
        await _vm.HandleHotkeyAsync(ClickTrail.Windows.HotkeyAction.Pause);
        Assert.Equal(RecorderState.Paused, _vm.State);
        await _vm.HandleHotkeyAsync(ClickTrail.Windows.HotkeyAction.StartOrResume);
        Assert.Equal(RecorderState.Recording, _vm.State);
        await _vm.HandleHotkeyAsync(ClickTrail.Windows.HotkeyAction.Stop);
        Assert.Equal(RecorderState.Review, _vm.State);
        await _vm.HandleHotkeyAsync(ClickTrail.Windows.HotkeyAction.StartOrResume); // ignored in review
        Assert.Equal(RecorderState.Review, _vm.State);
    }

    [Fact]
    public async Task Locking_the_computer_pauses_and_says_why()
    {
        await _vm.StartAsync();
        await _vm.OnSessionLockedAsync();
        Assert.Equal(RecorderState.Paused, _vm.State);
        Assert.True(_vm.PausedByLock);
        Assert.Contains("screen locked", _vm.StatusLine);
        await _vm.ResumeAsync();
        Assert.False(_vm.PausedByLock);
        Assert.StartsWith("Recording", _vm.StatusLine);

        Use(new RecordingOptions { PauseWhenLocked = false });
        await _vm.OnSessionLockedAsync();
        Assert.Equal(RecorderState.Recording, _vm.State);
    }

    [Fact]
    public async Task A_permission_prompt_pauses_for_as_long_as_it_is_shown_and_leaves_a_step()
    {
        await _vm.OnScreenChangedAsync(ScreenShows.Prompt);   // not recording: nothing to pause
        Assert.Equal(RecorderState.Idle, _vm.State);
        await _vm.StartAsync();
        // Gone again before the pause is finished: one after the other all the same.
        var shown = _vm.OnScreenChangedAsync(ScreenShows.Prompt);
        var gone = _vm.OnScreenChangedAsync(ScreenShows.Programs);
        await shown;
        await gone;
        Assert.Equal((RecorderState.Recording, null), (_vm.State, _vm.PausedFor));
        var step = Assert.Single(_rec.Comments);
        Assert.Equal((RecorderViewModel.PromptStep, "a permission prompt cannot be recorded"), (step.Description, step.CaptureFailure));

        await _vm.OnScreenChangedAsync(ScreenShows.Prompt);
        Assert.Equal(RecorderState.Paused, _vm.State);
        Assert.Contains("(permission prompt)", _vm.StatusLine);
        await _vm.OnScreenChangedAsync(ScreenShows.Programs);
        Assert.StartsWith("Recording", _vm.StatusLine);

        // Something else than a prompt leaves no step.
        await _vm.OnScreenChangedAsync(ScreenShows.Other);
        Assert.Contains("(another screen is shown)", _vm.StatusLine);
        await _vm.OnScreenChangedAsync(ScreenShows.Programs);
        Assert.Equal((RecorderState.Recording, 2), (_vm.State, _rec.Comments.Count));
    }

    [Fact]
    public async Task What_was_paused_by_hand_or_by_the_lock_stays_paused_after_a_prompt()
    {
        await _vm.StartAsync();
        await _vm.PauseAsync();
        await _vm.OnScreenChangedAsync(ScreenShows.Prompt);
        await _vm.OnScreenChangedAsync(ScreenShows.Programs);
        Assert.Equal(RecorderState.Paused, _vm.State);
        await _vm.OnSessionLockedAsync();
        Assert.False(_vm.PausedByLock);

        // Locking shows another screen too, and the two are told in either order.
        await _vm.ResumeAsync();
        var other = _vm.OnScreenChangedAsync(ScreenShows.Other);
        await _vm.OnSessionLockedAsync();
        await other;
        Assert.Equal((true, null), (_vm.PausedByLock, _vm.PausedFor));
        await _vm.OnScreenChangedAsync(ScreenShows.Programs);
        Assert.Equal(RecorderState.Paused, _vm.State);

        await _vm.ResumeAsync();
        await _vm.OnSessionLockedAsync();
        await _vm.OnScreenChangedAsync(ScreenShows.Other);
        await _vm.OnScreenChangedAsync(ScreenShows.Programs);
        Assert.Equal((RecorderState.Paused, true), (_vm.State, _vm.PausedByLock));
        Assert.Empty(_rec.Comments);

        // Turned off.
        await _vm.ResumeAsync();
        Use(new RecordingOptions { PauseWhenLocked = false });
        await _vm.OnScreenChangedAsync(ScreenShows.Prompt);
        Assert.Equal(RecorderState.Recording, _vm.State);
    }

    [Fact]
    public void The_screen_is_watched_only_while_it_is_wanted_and_a_change_is_told_once() => StaTest.Run(() =>
    {
        var shows = ScreenShows.Other;   // as it is when the watch begins: no change
        var told = new List<ScreenShows>();
        using var watch = new DesktopWatch(() => shows, TimeSpan.FromMilliseconds(15));
        watch.Changed += (_, s) => told.Add(s);
        watch.Look();
        Assert.Empty(told);
        watch.IsOn = true;
        Turn(80);
        Assert.Empty(told);
        shows = ScreenShows.Programs;
        Turn(80);
        shows = ScreenShows.Prompt;
        Turn(80);
        shows = ScreenShows.Other;       // the prompt's program ends a moment before its screen goes
        Turn(80);
        shows = ScreenShows.Programs;
        Turn(80);
        Assert.Equal(new[] { ScreenShows.Programs, ScreenShows.Prompt, ScreenShows.Programs }, told);
        watch.IsOn = false;
        shows = ScreenShows.Other;
        Turn(80);
        Assert.Equal(3, told.Count);

        static void Turn(int milliseconds)
        {
            var frame = new System.Windows.Threading.DispatcherFrame();
            var end = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(milliseconds) };
            end.Tick += (_, _) => { end.Stop(); frame.Continue = false; };
            end.Start();
            System.Windows.Threading.Dispatcher.PushFrame(frame);
        }
    });

    [Fact]
    public void What_the_screen_shows_now_can_be_told()
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < 20; i++) Assert.True(Enum.IsDefined(DesktopWatch.Now()));
        Assert.True(clock.ElapsedMilliseconds < 5000, "Looking 20 times took " + clock.ElapsedMilliseconds + " ms.");

        // For a program on another desktop (one that is made here and never shown), the user's is another screen.
        var desktop = CreateDesktop("ClickTrail test " + Guid.NewGuid().ToString("N"), null, IntPtr.Zero, 0, 0x10000000, IntPtr.Zero);
        Assert.NotEqual(IntPtr.Zero, desktop);
        ScreenShows? there = null;
        var thread = new Thread(() => there = SetThreadDesktop(desktop) ? DesktopWatch.Now() : null);
        thread.Start();
        thread.Join();
        CloseDesktop(desktop);
        Assert.True(there is ScreenShows.Other or ScreenShows.Prompt, "It said " + there);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, EntryPoint = "CreateDesktopW")]
    private static extern IntPtr CreateDesktop(string name, string? device, IntPtr mode, int flags, uint access, IntPtr security);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetThreadDesktop(IntPtr desktop);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool CloseDesktop(IntPtr desktop);

    [Fact]
    public async Task Save_offers_the_folder_and_type_used_last_time()
    {
        _files.Choice = new SaveChoice(Path.Combine(_dir.Path, "First.pdf"), ClickTrail.Export.ExportFormat.Pdf, false);
        await _vm.StartAsync();
        await _vm.StopAsync();
        Assert.True(await _vm.SaveAsync());
        Assert.Null(_files.LastInitialPath);
        await _vm.SaveAsync();
        Assert.EndsWith(".pdf", _files.LastInitialPath);
        Assert.Equal(_dir.Path, Path.GetDirectoryName(_files.LastInitialPath));
    }

    [Fact]
    public void Business_programs_are_asked_only_when_that_is_ticked()
    {
        var settings = new InMemorySettingsService();
        var page = new SettingsViewModel(settings, new FakeFiles(), new FakeMessages());
        Assert.False(page.AskBusinessPrograms);
        page.AskBusinessPrograms = true;
        Assert.Empty(page.Apply());
        Assert.True(settings.Current.Recording.AskBusinessPrograms);
        Assert.NotEqual(new RecordingOptions(), settings.Current.Recording);
        var reopened = new SettingsViewModel(settings, new FakeFiles(), new FakeMessages());
        Assert.True(reopened.AskBusinessPrograms);
        reopened.AskBusinessPrograms = false;
        Assert.Empty(reopened.Apply());
        Assert.False(settings.Current.Recording.AskBusinessPrograms);
    }

    [Fact]
    public void Settings_page_reads_and_writes_the_largest_file_of_a_video()
    {
        var before = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("de-DE");
            var settings = new InMemorySettingsService();
            var page = new SettingsViewModel(settings, new FakeFiles(), new FakeMessages());
            Assert.Equal("", page.LargestFile);
            Assert.Empty(page.Apply());
            Assert.Null(settings.Current.Video.Megabytes);
            page.LargestFile = "small";
            Assert.Contains("number of megabytes", Assert.Single(page.Apply()));
            page.LargestFile = "0,1";
            Assert.Equal("The largest file must be 0,5 MB or more.", Assert.Single(page.Apply()));
            Assert.Null(settings.Current.Video.Megabytes);
            page.LargestFile = " 7,5 ";
            Assert.Empty(page.Apply());
            Assert.Equal(7.5, settings.Current.Video.Megabytes);
            var reopened = new SettingsViewModel(settings, new FakeFiles(), new FakeMessages());
            Assert.Equal("7,5", reopened.LargestFile);
            reopened.LargestFile = "";
            Assert.Empty(reopened.Apply());
            Assert.Null(settings.Current.Video.Megabytes);
        }
        finally { System.Globalization.CultureInfo.CurrentCulture = before; }
    }

    [Fact]
    public void Settings_page_reads_and_writes_the_recording_options()
    {
        var settings = new InMemorySettingsService();
        var page = new SettingsViewModel(settings, new FakeFiles(), new FakeMessages())
        {
            Scope = RecordScope.OneApp,
            ScopeApp = "Orders.exe",
            CountdownSeconds = 3,
            MaxSteps = "abc",
            IgnoredApps = "vault, Vault.exe",
            MaskedApps = "mail; chat",
            GlobalHotkeys = false,
        };
        Assert.Contains("step limit", Assert.Single(page.Apply()));
        page.MaxSteps = "50";
        Assert.Empty(page.Apply());
        var r = settings.Current.Recording;
        Assert.Equal(RecordScope.OneApp, r.Scope);
        Assert.Equal("orders", r.ScopeApp);
        Assert.Equal(3, r.CountdownSeconds);
        Assert.Equal(50, r.MaxSteps);
        Assert.Equal(new[] { "vault" }, r.IgnoredApps);
        Assert.Equal(new[] { "mail", "chat" }, r.MaskedApps);
        Assert.False(r.GlobalHotkeys);

        var reopened = new SettingsViewModel(settings, new FakeFiles(), new FakeMessages());
        Assert.True(reopened.IsOneApp);
        Assert.Equal("vault", reopened.IgnoredApps);
    }
}
