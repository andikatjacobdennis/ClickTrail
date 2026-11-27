using StepsRecorder.Core.Imaging;
using StepsRecorder.Core.Input;
using StepsRecorder.Core.Model;
using StepsRecorder.Core.Recording;
using StepsRecorder.Core.Settings;
using StepsRecorder.Core.Storage;
using StepsRecorder.Windows;
using Xunit;

namespace StepsRecorder.Tests.Core;

public class ClickAnnotationPlannerTests
{
    private static readonly ClickVisualizationSettings S = ClickVisualizationSettings.Defaults;
    private static readonly PixelRect LeftMonitor = new(-1920, -200, 1920, 1080);

    [Fact]
    public void Marker_is_centred_on_the_click_in_image_pixels_with_negative_monitor_origin()
    {
        var plan = ClickAnnotationPlanner.Plan(ActionKind.LeftClick, new PixelPoint(-1000, 300), null, LeftMonitor, 1.0, S)!;
        var m = Assert.Single(plan.Markers);
        Assert.Equal(ClickMarkerKind.Left, m.Kind);
        Assert.Equal(920.5, m.X);   // -1000 - (-1920) + 0.5
        Assert.Equal(500.5, m.Y);   // 300 - (-200) + 0.5
        Assert.Equal(16, m.Radius); // 32 DIP diameter at 100 %
        Assert.Null(plan.Arrow);
    }

    [Theory]
    [InlineData(1.0, 16)]
    [InlineData(1.5, 24)]
    [InlineData(2.0, 32)]
    public void Marker_size_follows_the_captured_monitor_dpi(double scale, double radius)
    {
        var plan = ClickAnnotationPlanner.Plan(ActionKind.LeftClick, new PixelPoint(10, 10), null, new PixelRect(0, 0, 100, 100), scale, S)!;
        Assert.Equal(radius, plan.Markers[0].Radius);
    }

    [Theory]
    [InlineData(ActionKind.DoubleClick, ClickMarkerKind.Double, null)]
    [InlineData(ActionKind.RightClick, ClickMarkerKind.Right, "R")]
    [InlineData(ActionKind.MiddleClick, ClickMarkerKind.Middle, "M")]
    public void Each_click_kind_has_a_distinct_marker(ActionKind kind, ClickMarkerKind marker, string? label)
    {
        var m = ClickAnnotationPlanner.Plan(kind, new PixelPoint(10, 10), null, new PixelRect(0, 0, 100, 100), 1, S)!.Markers[0];
        Assert.Equal(marker, m.Kind);
        Assert.Equal(label, m.Label);
    }

    [Theory]
    [InlineData(ActionKind.KeyPress)]
    [InlineData(ActionKind.Comment)]
    [InlineData(ActionKind.MouseWheel)]
    public void Non_click_steps_get_no_marker(ActionKind kind) =>
        Assert.Null(ClickAnnotationPlanner.Plan(kind, new PixelPoint(10, 10), null, new PixelRect(0, 0, 100, 100), 1, S));

    [Fact]
    public void Disabled_annotations_or_point_outside_the_frame_give_no_plan()
    {
        Assert.Null(ClickAnnotationPlanner.Plan(ActionKind.LeftClick, new PixelPoint(10, 10), null, new PixelRect(0, 0, 100, 100), 1,
            S with { AnnotateScreenshots = false }));
        Assert.Null(ClickAnnotationPlanner.Plan(ActionKind.LeftClick, new PixelPoint(500, 10), null, new PixelRect(0, 0, 100, 100), 1, S));
    }

    [Fact]
    public void Drag_has_two_endpoints_and_an_arrow_between_the_circle_edges()
    {
        var plan = ClickAnnotationPlanner.Plan(ActionKind.Drag, new PixelPoint(100, 100), new PixelPoint(400, 100), new PixelRect(0, 0, 800, 600), 1, S)!;
        Assert.Equal(new[] { ClickMarkerKind.DragStart, ClickMarkerKind.DragEnd }, plan.Markers.Select(m => m.Kind));
        var a = plan.Arrow!;
        Assert.Equal(100.5 + 16, a.X1, 3);
        Assert.Equal(400.5 - 16, a.X2, 3);
        Assert.Equal(100.5, a.Y1, 3);
    }

    [Fact]
    public void Drag_ending_on_another_monitor_keeps_start_and_clips_the_arrow()
    {
        var frame = new PixelRect(0, 0, 1000, 800);
        var plan = ClickAnnotationPlanner.Plan(ActionKind.Drag, new PixelPoint(900, 400), new PixelPoint(1500, 400), frame, 1, S)!;
        var m = Assert.Single(plan.Markers);
        Assert.Equal(ClickMarkerKind.DragStart, m.Kind);
        Assert.Equal(1000, plan.Arrow!.X2, 3); // clipped at the right edge
    }

    [Fact]
    public void Plan_bounds_stay_inside_the_image()
    {
        var plan = ClickAnnotationPlanner.Plan(ActionKind.RightClick, new PixelPoint(2, 2), null, new PixelRect(0, 0, 50, 40), 1, S)!;
        var b = plan.Bounds(50, 40);
        Assert.True(b.X >= 0 && b.Y >= 0 && b.Right <= 50 && b.Bottom <= 40);
        Assert.False(b.IsEmpty);
    }
}

public class OverlayCoordinateTests
{
    [Theory]
    [InlineData(0, 0, 1920, 1080, 1.0, 960, 540, 960.5, 540.5)]       // primary, 100 %
    [InlineData(-2560, 0, 2560, 1440, 1.5, -1280, 720, 853.67, 480.33)] // left monitor at 150 %, negative X
    [InlineData(1920, -300, 1280, 1024, 1.25, 2560, 212, 512.4, 410)]  // right monitor above the primary at 125 %
    public void Physical_points_map_to_local_dips(int mx, int my, int mw, int mh, double scale, int px, int py, double ex, double ey)
    {
        var (x, y) = OverlayCoordinates.PhysicalToLocalDip(new PixelPoint(px, py), new PixelRect(mx, my, mw, mh), scale);
        Assert.Equal(ex, x, 2);
        Assert.Equal(ey, y, 2);
    }
}

public class ClickSettingsTests
{
    [Fact]
    public void Defaults_are_yellow_restrained_and_independent()
    {
        var d = ClickVisualizationSettings.Defaults;
        Assert.True(d.ShowLiveIndicators);
        Assert.True(d.AnnotateScreenshots);
        Assert.False(d.ShowCursorHalo);
        Assert.Equal("#FFD400", d.Color);
        Assert.Equal(400, d.AnimationMs);
        Assert.InRange(d.Opacity, 0.3, 0.6);
        Assert.Empty(d.Validate());
    }

    [Theory]
    [InlineData(8, "#FFD400", 0.5, 400)]
    [InlineData(32, "yellow", 0.5, 400)]
    [InlineData(32, "#FFD4", 0.5, 400)]
    [InlineData(32, "#FFD400", 0.05, 400)]
    [InlineData(32, "#FFD400", 0.5, 50)]
    [InlineData(32, "#FFD400", 0.5, 5000)]
    public void Invalid_values_are_rejected(double size, string color, double opacity, int ms)
    {
        var s = new ClickVisualizationSettings { Size = size, Color = color, Opacity = opacity, AnimationMs = ms };
        Assert.NotEmpty(s.Validate());
        Assert.NotEmpty(new InMemorySettingsService().TryUpdate(new RecorderSettings { Clicks = s }));
    }

    [Fact]
    public void Colour_parsing_accepts_hash_optional()
    {
        Assert.True(ClickVisualizationSettings.TryParseColor("2f80ed", out var c));
        Assert.Equal(((byte)0x2F, (byte)0x80, (byte)0xED), c);
    }
}

/// <summary>Live click notifications and saved annotations from the recording pipeline.</summary>
public sealed class ClickPipelineTests : IDisposable
{
    private sealed class RecordingRenderer : IClickAnnotationRenderer
    {
        public List<AnnotationPlan> Plans { get; } = new();
        public void Render(CapturedFrame frame, AnnotationPlan plan) => Plans.Add(plan);
    }

    private readonly TempDir _dir = new();
    private readonly FakeInputService _input = new();
    private readonly FakeCapture _capture = new();
    private readonly InMemorySettingsService _settings = new();
    private readonly RecordingRenderer _renderer = new();
    private readonly RecordingService _service;
    private readonly List<(LiveClick Click, int CapturesAtTime)> _clicks = new();

    public ClickPipelineTests()
    {
        _service = new RecordingService(_input, new FakeWindows(), new FakeInspector(), _capture, new FakeEncoder(),
            new FileRecordingStore(_dir.Path), _settings, new FakeClock(), _renderer);
        _service.ClickObserved += (_, c) => { lock (_clicks) _clicks.Add((c, _capture.Captures)); };
    }

    public void Dispose()
    {
        _service.ShutdownAsync().Wait(5000);
        try { _service.CloseSession(deleteData: true); } catch (InvalidOperationException) { }
        _dir.Dispose();
    }

    [Fact]
    public async Task Live_click_events_follow_the_action_kind_and_come_after_the_screenshot()
    {
        await _service.StartAsync();
        var run = _input.Current;
        run.LeftClick(10, 10);
        await Task.Delay(400);                // let the first click become a single click
        run.LeftClick(50, 50);
        run.LeftClick(50, 50);                // double-click
        run.RightClick(80, 80);
        run.Send(RawInputKind.MouseDown, MouseButton.Middle, 90, 90);
        run.Send(RawInputKind.MouseUp, MouseButton.Middle, 90, 90);
        run.Drag(100, 100, 300, 300);
        await _service.StopAsync();

        Assert.Equal(new[]
        {
            LiveClickKind.Left, LiveClickKind.Left, LiveClickKind.Double, LiveClickKind.Right, LiveClickKind.Middle,
            LiveClickKind.Left, LiveClickKind.DragEnd,
        }, _clicks.Select(c => c.Click.Kind));
        var dragEnd = _clicks[^1].Click;
        Assert.Equal(new PixelPoint(300, 300), dragEnd.Point);
        Assert.Equal(new PixelPoint(100, 100), dragEnd.From);
        // Each press's screenshot was taken before its live effect was raised.
        Assert.True(_clicks[0].CapturesAtTime >= 1);
        Assert.True(_clicks[1].CapturesAtTime >= 2);
    }

    [Fact]
    public async Task No_live_events_for_recorder_controls_or_while_paused()
    {
        await _service.StartAsync();
        _input.Current.LeftClick(x: 20_000); // recorder-owned window
        await _service.PauseAsync();
        await _service.ResumeAsync();
        await _service.StopAsync();
        Assert.Empty(_clicks);
    }

    [Fact]
    public async Task Saved_annotations_are_planned_per_step_and_independent_of_live_effects()
    {
        _settings.TryUpdate(new RecorderSettings { Clicks = ClickVisualizationSettings.Defaults with { ShowLiveIndicators = false } });
        await _service.StartAsync();
        _input.Current.RightClick(30, 20);
        _input.Current.Drag(5, 5, 60, 40);
        var session = await _service.StopAsync();
        Assert.Equal(2, session.Steps.Count);
        Assert.Equal(2, _renderer.Plans.Count);
        Assert.Equal(ClickMarkerKind.Right, _renderer.Plans[0].Markers[0].Kind);
        Assert.Equal(30.5, _renderer.Plans[0].Markers[0].X);
        Assert.NotNull(_renderer.Plans[1].Arrow);
    }

    [Fact]
    public async Task Annotations_off_means_no_marker_but_the_step_keeps_its_screenshot()
    {
        _settings.TryUpdate(new RecorderSettings { Clicks = ClickVisualizationSettings.Defaults with { AnnotateScreenshots = false } });
        await _service.StartAsync();
        _input.Current.RightClick(30, 20);
        var session = await _service.StopAsync();
        Assert.Empty(_renderer.Plans);
        Assert.Equal(ScreenshotStatus.Captured, session.Steps[0].ScreenshotStatus);
    }
}

/// <summary>Real WPF rendering of the static marker onto a frame (runs on its own STA thread).</summary>
public class ClickAnnotationRenderingTests
{
    private static CapturedFrame GrayFrame(int w, int h)
    {
        var f = CapturedFrame.Allocate(new PixelRect(0, 0, w, h));
        for (int i = 0; i < w * h * 4; i += 4) { f.Pixels[i] = 128; f.Pixels[i + 1] = 128; f.Pixels[i + 2] = 128; f.Pixels[i + 3] = 255; }
        return f;
    }

    private static (byte B, byte G, byte R) Px(CapturedFrame f, int x, int y)
    {
        int i = y * f.Stride + x * 4;
        return (f.Pixels[i], f.Pixels[i + 1], f.Pixels[i + 2]);
    }

    [Fact]
    public void Marker_is_drawn_at_the_click_translucently_and_keeps_the_target_rectangle()
    {
        using var renderer = new WpfClickAnnotationRenderer();
        using var frame = GrayFrame(200, 120);
        FrameAnnotator.DrawRectangle(frame, new PixelRect(20, 20, 160, 80));
        var plan = ClickAnnotationPlanner.Plan(ActionKind.LeftClick, new PixelPoint(100, 60), null, frame.Bounds, 1, ClickVisualizationSettings.Defaults)!;
        renderer.Render(frame, plan);

        var inside = Px(frame, 100 + 9, 60);     // inside the circle, outside the centre dot
        Assert.True(inside.R > inside.B + 40, "expected a yellow tint inside the marker");
        Assert.True(inside.B > 40, "fill must be translucent so the control stays readable");
        var center = Px(frame, 100, 60);          // exact click point: dark centre dot
        Assert.True(center.R < inside.R);
        Assert.Equal((128, 128, 128), Px(frame, 150, 30)); // far away: untouched
        Assert.Equal(FrameAnnotator.HighlightColor.G, Px(frame, 21, 50).G); // target rectangle retained
    }

    [Fact]
    public void Right_click_badge_and_drag_arrow_are_drawn()
    {
        using var renderer = new WpfClickAnnotationRenderer();
        using var frame = GrayFrame(300, 200);
        var right = ClickAnnotationPlanner.Plan(ActionKind.RightClick, new PixelPoint(60, 60), null, frame.Bounds, 1, ClickVisualizationSettings.Defaults)!;
        renderer.Render(frame, right);
        // The badge (dark background, white letter) sits at the lower right of the circle.
        int dark = 0;
        for (int y = 68; y < 83; y++)
            for (int x = 68; x < 83; x++)
            {
                var p = Px(frame, x, y);
                if (p.R < 180 && p.B < 40) dark++;
            }
        Assert.True(dark > 40, "expected the dark badge background");

        var drag = ClickAnnotationPlanner.Plan(ActionKind.Drag, new PixelPoint(120, 150), new PixelPoint(280, 150), frame.Bounds, 1, ClickVisualizationSettings.Defaults)!;
        renderer.Render(frame, drag);
        var shaft = Px(frame, 200, 150);           // middle of the arrow
        Assert.NotEqual((128, 128, 128), shaft);
    }
}
