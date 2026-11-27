using System.Runtime.InteropServices;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using StepsRecorder.Core.Imaging;
using StepsRecorder.Core.Model;
using StepsRecorder.Core.Settings;
using StepsRecorder.Presentation.Services;
using StepsRecorder.Windows;
using Xunit;

namespace StepsRecorder.IntegrationTests;

/// <summary>
/// Live click overlay on the real desktop. Effects are drawn in a transparent, click-through window per monitor;
/// these tests check placement, DPI, focus, capture exclusion, hit testing and cleanup.
/// </summary>
[Collection("Desktop")]
[Trait("Category", "WindowsIntegration")]
public class ClickOverlayIntegrationTests
{
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] private static extern bool IsWindowEnabled(IntPtr h);

    private static readonly ClickVisualizationSettings Vivid = ClickVisualizationSettings.Defaults with
    {
        Color = "#FF00FF", Opacity = 1.0, Size = 96, AnimationMs = 2000,
    };

    /// <summary>Runs on an STA thread with a dispatcher, pumping messages so animations and windows work.</summary>
    private static void OnUiThread(Action<Action<int>> test)
    {
        ExceptionDispatchInfo? error = null;
        var t = new Thread(() =>
        {
            void Pump(int ms)
            {
                var frame = new DispatcherFrame();
                var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
                timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
                timer.Start();
                Dispatcher.PushFrame(frame);
            }
            try { test(Pump); }
            catch (Exception ex) { error = ExceptionDispatchInfo.Capture(ex); }
            finally { Dispatcher.CurrentDispatcher.InvokeShutdown(); }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        error?.Throw();
    }

    private static PixelPoint PrimaryCenter()
    {
        var m = DisplayInfo.GetMonitors().Single(x => x.IsPrimary).Bounds;
        return new PixelPoint(m.X + m.Width / 2, m.Y + m.Height / 2);
    }

    [Fact]
    public void One_overlay_per_monitor_at_physical_bounds_with_the_monitor_dpi_click_through_and_never_focused()
    {
        OnUiThread(pump =>
        {
            var before = GetForegroundWindow();
            using var service = new ClickOverlayService();
            service.Activate(ClickVisualizationSettings.Defaults);
            pump(300);
            var monitors = DisplayInfo.GetMonitors();
            Assert.True(service.IsActive);
            Assert.True(service.IsCaptureExclusionSupported, "SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE) failed");
            Assert.Equal(monitors.Count, service.Windows.Count);
            foreach (var w in service.Windows)
            {
                var m = monitors.Single(x => x.Bounds == w.Monitor.Bounds);
                Assert.Equal(m.Bounds, DisplayInfo.GetWindowBounds(w.Handle));
                Assert.Equal(m.Scale, OverlayInterop.GetScale(w.Handle), 3);
                Assert.True(OverlayInterop.IsClickThrough(w.Handle));
                Assert.False(IsWindowEnabled(w.Handle));
                Assert.True(IsWindowVisible(w.Handle));
                Assert.NotEqual(w.Handle, GetForegroundWindow());
            }
            Assert.Equal(before, GetForegroundWindow()); // focus was not taken

            service.Show(new LiveClick(LiveClickKind.Left, PrimaryCenter()));
            pump(50);
            Assert.True(service.Windows.Sum(w => w.ActiveEffects) > 0);

            service.Deactivate();
            pump(50);
            Assert.All(service.Windows, w => Assert.False(IsWindowVisible(w.Handle)));
            Assert.All(service.Windows, w => Assert.Equal(0, w.ActiveEffects)); // no stale highlight on resume

            service.Show(new LiveClick(LiveClickKind.Left, PrimaryCenter())); // ignored while inactive
            Assert.All(service.Windows, w => Assert.Equal(0, w.ActiveEffects));
        });
    }

    [Fact]
    public void Live_effects_are_rendered_but_never_appear_in_screen_captures()
    {
        OnUiThread(pump =>
        {
            using var service = new ClickOverlayService();
            service.Activate(Vivid);
            pump(200);
            var center = PrimaryCenter();
            service.Show(new LiveClick(LiveClickKind.Right, center));
            pump(120);

            // Control: the overlay really rendered magenta at the click.
            var window = service.Windows.Single(w => w.Monitor.Bounds.Contains(center));
            var content = (FrameworkElement)window.Content;
            var rtb = new RenderTargetBitmap((int)content.ActualWidth, (int)content.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(content);
            var local = window.ToLocal(center);
            Assert.True(CountMagenta(rtb, (int)local.X, (int)local.Y, 30) > 50, "the overlay did not render the effect");

            // The screen capture used for recorded screenshots must not contain it.
            var capture = new GdiScreenCaptureService().CaptureMonitorAt(center);
            using var frame = capture.Frame!;
            int magentaOnScreen = 0;
            for (int y = center.Y - 30; y < center.Y + 30; y++)
                for (int x = center.X - 30; x < center.X + 30; x++)
                {
                    int i = (y - frame.Bounds.Y) * frame.Stride + (x - frame.Bounds.X) * 4;
                    if (frame.Pixels[i + 2] > 200 && frame.Pixels[i] > 200 && frame.Pixels[i + 1] < 80) magentaOnScreen++;
                }
            Assert.Equal(0, magentaOnScreen);
        });
    }

    [Fact]
    public void Effects_fade_out_and_are_removed_after_the_animation()
    {
        OnUiThread(pump =>
        {
            using var service = new ClickOverlayService();
            service.Activate(ClickVisualizationSettings.Defaults with { AnimationMs = 150 });
            pump(150);
            service.Show(new LiveClick(LiveClickKind.Double, PrimaryCenter()));
            service.Show(new LiveClick(LiveClickKind.DragEnd, PrimaryCenter(), new PixelPoint(PrimaryCenter().X - 200, PrimaryCenter().Y)));
            pump(40);
            Assert.True(service.Windows.Sum(w => w.ActiveEffects) > 0);
            pump(900);
            Assert.All(service.Windows, w => Assert.Equal(0, w.ActiveEffects));
        });
    }

    [Fact]
    public void Disposing_closes_every_overlay_window()
    {
        OnUiThread(pump =>
        {
            var service = new ClickOverlayService();
            service.Activate(ClickVisualizationSettings.Defaults with { ShowCursorHalo = true });
            pump(200);
            var handles = service.Windows.Select(w => w.Handle).ToList();
            Assert.NotEmpty(handles);
            service.Dispose();
            pump(100);
            Assert.All(handles, h => Assert.False(IsWindowVisible(h)));
            Assert.Empty(service.Windows);
            Assert.False(service.IsActive);
        });
    }

    [Fact]
    public async Task Overlay_does_not_change_which_window_or_element_a_click_hits()
    {
        using var target = TargetApp.Start();
        var r = target.Button.Current.BoundingRectangle;
        var point = new PixelPoint((int)(r.X + r.Width / 2), (int)(r.Y + r.Height / 2));
        using var overlayReady = new ManualResetEventSlim();
        using var done = new ManualResetEventSlim();
        var ui = new Thread(() =>
        {
            using var service = new ClickOverlayService();
            service.Activate(Vivid with { ShowCursorHalo = true });
            service.Show(new LiveClick(LiveClickKind.Left, point));
            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
            timer.Tick += (_, _) => { overlayReady.Set(); if (done.IsSet) { timer.Stop(); frame.Continue = false; } };
            timer.Start();
            Dispatcher.PushFrame(frame);
            service.Dispose();
        });
        ui.SetApartmentState(ApartmentState.STA);
        ui.Start();
        try
        {
            Assert.True(overlayReady.Wait(TimeSpan.FromSeconds(5)));
            var hit = new Win32WindowInfoService().TargetAt(point)!;
            Assert.Equal(target.ProcessId, hit.ProcessId);
            Assert.False(hit.IsRecorderOwned);
            using var inspector = new UiAutomationInspectionService();
            var info = await inspector.InspectAtAsync(point).WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(TargetApp.ButtonText, info.Name);
        }
        finally
        {
            done.Set();
            ui.Join(TimeSpan.FromSeconds(5));
        }
    }

    private static int CountMagenta(BitmapSource bmp, int cx, int cy, int radius)
    {
        int w = bmp.PixelWidth, h = bmp.PixelHeight;
        var px = new byte[w * h * 4];
        bmp.CopyPixels(px, w * 4, 0);
        int n = 0;
        for (int y = Math.Max(0, cy - radius); y < Math.Min(h, cy + radius); y++)
            for (int x = Math.Max(0, cx - radius); x < Math.Min(w, cx + radius); x++)
            {
                int i = (y * w + x) * 4;
                if (px[i + 3] > 100 && px[i + 2] > 120 && px[i] > 120 && px[i + 1] < 60) n++;
            }
        return n;
    }
}
