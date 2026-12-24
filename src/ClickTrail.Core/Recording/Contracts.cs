using System.Diagnostics;
using System.Threading.Channels;
using ClickTrail.Core.Imaging;
using ClickTrail.Core.Input;
using ClickTrail.Core.Model;

namespace ClickTrail.Core.Recording;

public interface IClock
{
    DateTimeOffset Now { get; }
    /// <summary>Monotonic high-resolution timestamp (Stopwatch ticks).</summary>
    long Timestamp { get; }
    long Frequency { get; }
}

public sealed class SystemClock : IClock
{
    public DateTimeOffset Now => DateTimeOffset.Now;
    public long Timestamp => Stopwatch.GetTimestamp();
    public long Frequency => Stopwatch.Frequency;
}

/// <summary>Global input observation (low-level hooks). Each <see cref="Start"/> begins a new run.</summary>
public interface IInputObservationService
{
    /// <summary>Installs observation. Throws <see cref="InvalidOperationException"/> when hooks cannot be installed.</summary>
    IInputObservationRun Start();
}

public interface IInputObservationRun : IDisposable
{
    /// <summary>Events in arrival order. Completed when the run stops.</summary>
    ChannelReader<RawInputEvent> Events { get; }
    /// <summary>Events discarded because the queue was full (reported, never silently ignored).</summary>
    int DroppedEvents { get; }
    /// <summary>Removes the hooks and completes <see cref="Events"/>. Idempotent.</summary>
    void Stop();
}

/// <summary>A cheap identification of the top-level window under the pointer or in the foreground.</summary>
public sealed record WindowTarget(long Handle, int ProcessId, bool IsRecorderOwned, PixelRect? Bounds)
{
    /// <summary>The system's own window for programs that only read and write text: a terminal, whatever program runs in it.</summary>
    public bool IsConsole { get; init; }
}

/// <summary>Descriptive information about a window; text is untrusted.</summary>
public sealed record WindowContext(string? WindowTitle, string? ProcessName, string? ApplicationName, string? ProgramVersion = null);

public interface IWindowInfoService
{
    WindowTarget? TargetAt(PixelPoint point);
    WindowTarget? ForegroundTarget();
    /// <summary>May query other processes (with timeouts). Never throws.</summary>
    WindowContext Describe(WindowTarget target);
    /// <summary>Visible top-level windows with their programs (for blacking out chosen programs).</summary>
    IReadOnlyList<VisibleWindow> VisibleWindows() => Array.Empty<VisibleWindow>();
    GroupingOptions GetGroupingOptions(long ticksPerMillisecond);
    /// <summary>Modifier keys (left/right Ctrl, Alt, Shift, Win virtual-key codes) physically held right now.</summary>
    IReadOnlyCollection<int> GetHeldModifierKeys();
}

/// <summary>UI Automation details for an action target. <see cref="Note"/> explains fallbacks.</summary>
/// <param name="Path">Where the element sits: a menu or tree path ("File › Save As") or its list or tab ("in “Files”").</param>
/// <param name="State">A check box's or toggle's state when it was clicked ("checked", "not checked").</param>
/// <param name="Address">The page address when the click was in a web browser (only when that option is on).</param>
/// <param name="Id">The control's id inside its program, which its maker gave it.</param>
/// <param name="Kind">The control's kind inside its program (the class of its window).</param>
/// <param name="Cell">The place of the cell, when the element is one of a table that can be asked.</param>
/// <param name="Transaction">The transaction of a business program that ran in the window (only when that option is on).</param>
public sealed record UiElementInfo(string? Name, string? ControlType, PixelRect? Bounds, string? Note = null, bool IsPassword = false,
    string? Path = null, string? State = null, string? Address = null, string? Id = null, string? Kind = null, Text.TableCell? Cell = null, string? Transaction = null)
{
    public static UiElementInfo Unavailable(string note) => new(null, null, null, note);
}

public interface IUiElementInspectionService
{
    /// <summary>Also read the browser's address for clicks in web browsers (opt-in); <c>full</c> keeps query strings.</summary>
    void ConfigureAddresses(bool read, bool full) { }
    /// <summary>
    /// Also ask business programs that answer scripts for the names of their controls and their transaction (opt-in). Said when a recording begins,
    /// and with false when it has ended.
    /// </summary>
    void AskBusinessPrograms(bool ask) { }
    /// <summary>Inspects the element at a physical screen point. Never throws; returns a fallback with a note.</summary>
    Task<UiElementInfo> InspectAtAsync(PixelPoint point, CancellationToken cancellationToken = default);
}

public sealed record CaptureResult(CapturedFrame? Frame, string? FailureReason)
{
    public static CaptureResult Failed(string reason) => new(null, reason);
}

public interface IScreenCaptureService
{
    /// <summary>Captures the monitor containing <paramref name="point"/> (nearest monitor when outside all monitors).</summary>
    CaptureResult CaptureMonitorAt(PixelPoint point);
    /// <summary>Captures every monitor separately (for the comment overlay). Each result has its own bounds.</summary>
    IReadOnlyList<CaptureResult> CaptureAllMonitors();
    IReadOnlyList<PixelRect> GetMonitorBounds();
    /// <summary>Where the mouse pointer is, in screen pixels (for "capture now").</summary>
    PixelPoint? GetCursorPosition() => null;
}

/// <summary>What is printed on the keys of the keyboard in use: signs stand in other places in other countries.</summary>
public interface IKeySigns
{
    /// <summary>The sign on a key for the window in front, "Ü" for example; null where it is the one a US keyboard has there.</summary>
    string? On(int virtualKey);
}

public interface IImageEncoder
{
    /// <summary>Encodes the frame as PNG.</summary>
    void EncodePng(CapturedFrame frame, Stream destination);
}
