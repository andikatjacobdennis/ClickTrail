using System.Diagnostics;
using System.Threading.Channels;
using ClickTrail.Core.Imaging;
using ClickTrail.Core.Input;
using ClickTrail.Core.Model;
using ClickTrail.Core.Recording;

namespace ClickTrail.Tests;

internal sealed class FakeInputRun : IInputObservationRun
{
    private readonly Channel<RawInputEvent> _channel = Channel.CreateUnbounded<RawInputEvent>();
    private long _id;
    public ChannelReader<RawInputEvent> Events => _channel.Reader;
    /// <summary>Events written but not yet read by the recorder.</summary>
    public int Pending => _channel.Reader.Count;
    public int DroppedEvents { get; set; }
    public bool Stopped { get; private set; }

    public void Send(RawInputKind kind, MouseButton button = MouseButton.None, int x = 100, int y = 100, int vk = 0, int wheel = 0, long? timestamp = null) =>
        _channel.Writer.TryWrite(new RawInputEvent(Interlocked.Increment(ref _id), kind, timestamp ?? Stopwatch.GetTimestamp(), button, new PixelPoint(x, y), wheel, vk));

    /// <summary>Simulates events lost by the hook queue: ids keep counting, so the observer sees a gap.</summary>
    public void SkipIds(int count) => Interlocked.Add(ref _id, count);

    /// <summary>Simulates the observation channel failing.</summary>
    public void Fault(Exception ex) => _channel.Writer.TryComplete(ex);

    public void Drag(int x1, int y1, int x2, int y2)
    {
        Send(RawInputKind.MouseDown, MouseButton.Left, x1, y1);
        Send(RawInputKind.MouseUp, MouseButton.Left, x2, y2);
    }

    public void RightClick(int x = 100, int y = 100)
    {
        Send(RawInputKind.MouseDown, MouseButton.Right, x, y);
        Send(RawInputKind.MouseUp, MouseButton.Right, x, y);
    }

    public void LeftClick(int x = 100, int y = 100)
    {
        Send(RawInputKind.MouseDown, MouseButton.Left, x, y);
        Send(RawInputKind.MouseUp, MouseButton.Left, x, y);
    }

    public void Stop()
    {
        Stopped = true;
        _channel.Writer.TryComplete();
    }

    public void Dispose() => Stop();
}

internal sealed class FakeInputService : IInputObservationService
{
    public List<FakeInputRun> Runs { get; } = new();
    public Exception? FailWith { get; set; }
    public FakeInputRun Current => Runs[^1];

    public IInputObservationRun Start()
    {
        if (FailWith is not null) throw FailWith;
        var run = new FakeInputRun();
        Runs.Add(run);
        return run;
    }
}

internal sealed class FakeWindows : IWindowInfoService
{
    /// <summary>Points with X &gt;= this value belong to the recorder's own window.</summary>
    public int RecorderWindowX { get; set; } = 10_000;
    public WindowContext Context { get; set; } = new("Untitled - Example Editor", "editor.exe", "Example Editor");

    public WindowTarget? TargetAt(PixelPoint point) =>
        new(1, point.X >= RecorderWindowX ? Environment.ProcessId : 4242, point.X >= RecorderWindowX, new PixelRect(0, 0, 800, 600));

    /// <summary>The window in front.</summary>
    public WindowTarget? Front { get; set; } = new(1, 4242, false, new PixelRect(0, 0, 800, 600));
    public WindowTarget? ForegroundTarget() => Front;
    public WindowContext Describe(WindowTarget target) => Context;
    public GroupingOptions GetGroupingOptions(long ticksPerMillisecond) => new() { TicksPerMillisecond = ticksPerMillisecond, DoubleClickTimeMs = 200 };
    public int[] HeldModifiers { get; set; } = Array.Empty<int>();
    public IReadOnlyCollection<int> GetHeldModifierKeys() => HeldModifiers;
    public List<VisibleWindow> Visible { get; } = new();
    public IReadOnlyList<VisibleWindow> VisibleWindows() => Visible.ToList();
}

internal sealed class FakeInspector : IUiElementInspectionService
{
    public Func<PixelPoint, Task<UiElementInfo>> Handler { get; set; } =
        p => Task.FromResult(new UiElementInfo("Save", "button", new PixelRect(p.X - 10, p.Y - 5, 40, 20)));

    public Task<UiElementInfo> InspectAtAsync(PixelPoint point, CancellationToken cancellationToken = default) => Handler(point);
}

internal sealed class FakeCapture : IScreenCaptureService
{
    public static readonly PixelRect Screen = new(0, 0, 64, 48);
    public int Captures;
    public Func<PixelPoint, CaptureResult>? Handler { get; set; }

    public CaptureResult CaptureMonitorAt(PixelPoint point)
    {
        Interlocked.Increment(ref Captures);
        return Handler?.Invoke(point) ?? new CaptureResult(NewFrame(), null);
    }

    public static CapturedFrame NewFrame(PixelRect? bounds = null)
    {
        var f = CapturedFrame.Allocate(bounds ?? Screen);
        Array.Fill(f.Pixels, (byte)0x80);
        return f;
    }

    public IReadOnlyList<CaptureResult> CaptureAllMonitors() => new[] { new CaptureResult(NewFrame(), null) };
    public IReadOnlyList<PixelRect> GetMonitorBounds() => new[] { Screen };
}

internal sealed class FakeEncoder : IImageEncoder
{
    public ManualResetEventSlim? Gate { get; set; }
    public Exception? FailWith { get; set; }
    /// <summary>Set when an encode starts (and is about to wait on <see cref="Gate"/>).</summary>
    public ManualResetEventSlim Entered { get; } = new(false);

    public void EncodePng(CapturedFrame frame, Stream destination)
    {
        Entered.Set();
        Gate?.Wait(TimeSpan.FromSeconds(10));
        if (FailWith is not null) throw FailWith;
        var header = System.Text.Encoding.ASCII.GetBytes($"FAKEPNG {frame.Width}x{frame.Height} ");
        destination.Write(header);
        destination.Write(frame.Pixels, 0, Math.Min(64, frame.Stride * frame.Height));
    }
}

internal sealed class FakeClock : IClock
{
    public DateTimeOffset Start { get; } = new(2026, 1, 15, 10, 30, 0, TimeSpan.FromHours(5.5));
    private readonly long _origin = Stopwatch.GetTimestamp();
    public DateTimeOffset Now => Start + TimeSpan.FromSeconds((Stopwatch.GetTimestamp() - _origin) / (double)Stopwatch.Frequency);
    public long Timestamp => Stopwatch.GetTimestamp();
    public long Frequency => Stopwatch.Frequency;
}

internal sealed class TempDir : IDisposable
{
    public TempDir()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ClickTrailTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public void Dispose()
    {
        try { Directory.Delete(Path, recursive: true); } catch { /* best effort */ }
    }
}
