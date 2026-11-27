using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Channels;
using System.Windows.Media.Imaging;
using StepsRecorder.Core.Imaging;
using StepsRecorder.Core.Input;
using StepsRecorder.Core.Model;
using StepsRecorder.Core.Recording;
using StepsRecorder.Core.Settings;
using StepsRecorder.Core.Storage;
using StepsRecorder.Windows;
using Xunit;

namespace StepsRecorder.IntegrationTests;

/// <summary>
/// Windows integration tests. They need an interactive, unlocked desktop session. They inject only the F24 key
/// (which has no effect in normal applications) and never click on the desktop.
/// </summary>
[Collection("Desktop")]
[Trait("Category", "WindowsIntegration")]
public class WindowsIntegrationTests
{
    // ------------------------------------------------------------------ hooks

    [StructLayout(LayoutKind.Explicit, Size = 40)] // sizeof(INPUT) on x64 (union sized by MOUSEINPUT)
    private struct INPUT { [FieldOffset(0)] public uint type; [FieldOffset(8)] public KEYBDINPUT ki; }
    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT { public ushort wVk; public ushort wScan; public uint dwFlags; public uint time; public IntPtr dwExtraInfo; }
    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint n, INPUT[] inputs, int size);

    private const ushort VK_F24 = 0x87;

    private static void TapF24()
    {
        var inputs = new[]
        {
            new INPUT { type = 1, ki = new KEYBDINPUT { wVk = VK_F24 } },
            new INPUT { type = 1, ki = new KEYBDINPUT { wVk = VK_F24, dwFlags = 2 } },
        };
        Assert.Equal(2u, SendInput(2, inputs, Marshal.SizeOf<INPUT>()));
    }

    private static async Task<List<RawInputEvent>> ReadFor(ChannelReader<RawInputEvent> reader, TimeSpan time)
    {
        var list = new List<RawInputEvent>();
        using var cts = new CancellationTokenSource(time);
        try
        {
            while (await reader.WaitToReadAsync(cts.Token))
                while (reader.TryRead(out var e)) list.Add(e);
        }
        catch (OperationCanceledException) { }
        return list;
    }

    [Fact]
    public async Task Hooks_observe_global_keyboard_input_and_stop_cleanly()
    {
        var service = new LowLevelInputObservationService();
        using var run = (LowLevelInputObservationService.HookRun)service.Start();
        Assert.True(run.HooksInstalled);
        TapF24();
        var events = await ReadFor(run.Events, TimeSpan.FromSeconds(2));
        Assert.Contains(events, e => e.Kind == RawInputKind.KeyDown && e.VirtualKey == VK_F24);
        Assert.Contains(events, e => e.Kind == RawInputKind.KeyUp && e.VirtualKey == VK_F24);
        Assert.True(events.Select(e => e.Id).SequenceEqual(events.Select(e => e.Id).OrderBy(i => i)));

        run.Stop();
        Assert.False(run.HooksInstalled);
        await run.Events.Completion.WaitAsync(TimeSpan.FromSeconds(2));
        TapF24();
        Assert.False(run.Events.TryRead(out _));
    }

    [Fact]
    public void Hooks_can_be_started_and_stopped_repeatedly_without_leaking_threads()
    {
        var service = new LowLevelInputObservationService();
        int before = Process.GetCurrentProcess().Threads.Count;
        for (int i = 0; i < 25; i++)
        {
            using var run = service.Start();
            run.Stop();
        }
        Thread.Sleep(200);
        int after = Process.GetCurrentProcess().Threads.Count;
        Assert.InRange(after - before, -50, 5);
    }

    // ------------------------------------------------------------------ capture and displays

    [Fact]
    public void Displays_are_reported_in_physical_pixels_with_dpi()
    {
        var monitors = DisplayInfo.GetMonitors();
        Assert.NotEmpty(monitors);
        Assert.Single(monitors, m => m.IsPrimary);
        Assert.All(monitors, m => Assert.InRange(m.Dpi, 96, 480));
        Assert.All(monitors, m => Assert.False(m.Bounds.IsEmpty));
    }

    [Fact]
    public void Monitor_capture_matches_monitor_bounds_and_contains_real_pixels()
    {
        var capture = new GdiScreenCaptureService();
        var primary = DisplayInfo.GetMonitors().Single(m => m.IsPrimary);
        var center = new PixelPoint(primary.Bounds.X + primary.Bounds.Width / 2, primary.Bounds.Y + primary.Bounds.Height / 2);
        var r = capture.CaptureMonitorAt(center);
        Assert.Null(r.FailureReason);
        using var frame = r.Frame!;
        Assert.Equal(primary.Bounds, frame.Bounds);
        Assert.Equal(primary.Bounds.Width, frame.Width);
        var distinct = new HashSet<int>();
        for (int i = 0; i < frame.Stride * frame.Height; i += 4 * 997)
            distinct.Add(BitConverter.ToInt32(frame.Pixels, i) & 0xFFFFFF);
        Assert.True(distinct.Count > 3, "The capture looks blank.");
    }

    [Fact]
    public void All_monitors_are_captured_separately()
    {
        var capture = new GdiScreenCaptureService();
        var results = capture.CaptureAllMonitors();
        Assert.Equal(DisplayInfo.GetMonitors().Count, results.Count);
        foreach (var r in results) r.Frame?.Dispose();
    }

    [Fact]
    public void Point_outside_every_monitor_uses_the_nearest_monitor()
    {
        var capture = new GdiScreenCaptureService();
        var r = capture.CaptureMonitorAt(new PixelPoint(-100_000, -100_000));
        using var frame = r.Frame!;
        Assert.Contains(DisplayInfo.GetMonitors(), m => m.Bounds == frame.Bounds);
    }

    [Fact]
    public void Png_encoding_round_trips()
    {
        using var frame = CapturedFrame.Allocate(new PixelRect(-50, 10, 33, 17));
        for (int i = 0; i < frame.Stride * frame.Height; i += 4)
        {
            frame.Pixels[i] = 10; frame.Pixels[i + 1] = 200; frame.Pixels[i + 2] = 30; frame.Pixels[i + 3] = 255;
        }
        FrameAnnotator.DrawRectangle(frame, new PixelRect(-48, 12, 10, 10));
        using var ms = new MemoryStream();
        new WicPngEncoder().EncodePng(frame, ms);
        var bytes = ms.ToArray();
        using var ms2 = new MemoryStream();
        new WicPngEncoder().EncodePng(frame, ms2);
        Assert.Equal(bytes, ms2.ToArray()); // deterministic

        ms.Position = 0;
        var decoded = BitmapDecoder.Create(ms, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
        Assert.Equal(33, decoded.PixelWidth);
        Assert.Equal(17, decoded.PixelHeight);
        var px = new byte[4];
        decoded.CopyPixels(new System.Windows.Int32Rect(2, 2, 1, 1), px, 4, 0); // on the highlight border
        Assert.Equal(FrameAnnotator.HighlightColor.G, px[1]);
    }

    // ------------------------------------------------------------------ window info and UI Automation

    [Fact]
    public async Task Ui_automation_identifies_a_button_in_another_process()
    {
        using var target = TargetApp.Start();
        var r = target.Button.Current.BoundingRectangle;
        var center = new PixelPoint((int)(r.X + r.Width / 2), (int)(r.Y + r.Height / 2));

        using var inspector = new UiAutomationInspectionService();
        var info = await inspector.InspectAtAsync(center).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(TargetApp.ButtonText, info.Name);
        Assert.Equal("button", info.ControlType);
        Assert.True(info.Bounds!.Value.Contains(center));

        var windows = new Win32WindowInfoService();
        var w = windows.TargetAt(center)!;
        Assert.Equal(target.ProcessId, w.ProcessId);
        Assert.False(w.IsRecorderOwned);
        var ctx = windows.Describe(w);
        Assert.Equal(TargetApp.WindowTitle, ctx.WindowTitle);
        Assert.NotNull(ctx.ProcessName);
    }

    [Fact]
    public async Task Ui_automation_never_records_text_from_password_or_editable_fields()
    {
        using var target = TargetApp.Start();
        using var inspector = new UiAutomationInspectionService();
        foreach (var (id, secret) in new[] { ("PasswordBox", "hunter2"), ("LeakyBox", "typed secret") })
        {
            var box = target.Window.FindFirst(System.Windows.Automation.TreeScope.Descendants,
                new System.Windows.Automation.PropertyCondition(System.Windows.Automation.AutomationElement.AutomationIdProperty, id));
            Assert.NotNull(box);
            var r = box.Current.BoundingRectangle;
            var info = await inspector.InspectAtAsync(new PixelPoint((int)(r.X + r.Width / 2), (int)(r.Y + r.Height / 2)))
                .WaitAsync(TimeSpan.FromSeconds(10));
            Assert.NotEqual(secret, info.Name);
            Assert.DoesNotContain(secret, info.Name ?? "");
            Assert.NotNull(info.Note); // the omission is explained
        }
    }

    [Fact]
    public async Task Ui_automation_is_bounded_when_flooded()
    {
        using var inspector = new UiAutomationInspectionService();
        var tasks = Enumerable.Range(0, 30).Select(i => inspector.InspectAtAsync(new PixelPoint(i, i))).ToList();
        var all = await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Contains(all, i => i.Note == "UI Automation was busy");
    }

    [Fact]
    public void Own_windows_are_identified_as_recorder_owned()
    {
        StaRun(() =>
        {
            var w = new System.Windows.Window { Width = 300, Height = 200, Left = 50, Top = 50, Topmost = true, ShowActivated = false, Title = "Recorder-owned" };
            w.Show();
            var hwnd = new System.Windows.Interop.WindowInteropHelper(w).Handle;
            var b = DisplayInfo.GetWindowBounds(hwnd)!.Value;
            var target = new Win32WindowInfoService().TargetAt(new PixelPoint(b.X + b.Width / 2, b.Y + b.Height / 2))!;
            w.Close();
            Assert.True(target.IsRecorderOwned);
        });
    }

    // ------------------------------------------------------------------ end to end (real services, synthetic input)

    private sealed class ScriptedRun : IInputObservationRun
    {
        private readonly Channel<RawInputEvent> _c = Channel.CreateUnbounded<RawInputEvent>();
        public ChannelReader<RawInputEvent> Events => _c.Reader;
        public int DroppedEvents => 0;
        public void Send(RawInputEvent e) => _c.Writer.TryWrite(e);
        public void Stop() => _c.Writer.TryComplete();
        public void Dispose() => Stop();
    }

    private sealed class ScriptedInput : IInputObservationService
    {
        public ScriptedRun Run { get; private set; } = null!;
        public IInputObservationRun Start() => Run = new ScriptedRun();
    }

    [Fact]
    public async Task Pipeline_records_a_real_target_with_screenshot_and_metadata()
    {
        using var target = TargetApp.Start();
        var r = target.Button.Current.BoundingRectangle;
        var point = new PixelPoint((int)(r.X + r.Width / 2), (int)(r.Y + r.Height / 2));
        var root = Path.Combine(Path.GetTempPath(), "StepsRecorderIntegration", Guid.NewGuid().ToString("N"));
        var store = new FileRecordingStore(root);
        var input = new ScriptedInput();
        using var inspector = new UiAutomationInspectionService();
        var service = new RecordingService(input, new Win32WindowInfoService(), inspector, new GdiScreenCaptureService(),
            new WicPngEncoder(), store, new InMemorySettingsService(), new SystemClock());
        try
        {
            await service.StartAsync();
            input.Run.Send(new RawInputEvent(1, RawInputKind.MouseDown, Stopwatch.GetTimestamp(), MouseButton.Right, point));
            input.Run.Send(new RawInputEvent(2, RawInputKind.MouseUp, Stopwatch.GetTimestamp(), MouseButton.Right, point));
            await Task.Delay(500);
            var session = await service.StopAsync();

            var step = Assert.Single(session.Steps);
            Assert.Equal(TargetApp.ButtonText, step.TargetName);
            Assert.Contains("right-clicked “Integration Save”", step.Description);
            Assert.Equal(TargetApp.WindowTitle, step.WindowTitle);
            Assert.Equal(ScreenshotStatus.Captured, step.ScreenshotStatus);
            var file = store.ResolveScreenshot(session.Id, step.ScreenshotFile)!;
            using var fs = File.OpenRead(file);
            var png = BitmapDecoder.Create(fs, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
            Assert.Equal(step.ScreenshotBounds!.Value.Width, png.PixelWidth);
            Assert.True(step.ScreenshotBounds.Value.Contains(point));
        }
        finally
        {
            service.CloseSession(deleteData: true);
            try { Directory.Delete(root, true); } catch { }
        }
    }

    private static void StaRun(Action a)
    {
        Exception? error = null;
        var t = new Thread(() => { try { a(); } catch (Exception ex) { error = ex; } });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        if (error is not null) throw new Xunit.Sdk.XunitException(error.ToString());
    }
}

[CollectionDefinition("Desktop", DisableParallelization = true)]
public class DesktopCollection { }
