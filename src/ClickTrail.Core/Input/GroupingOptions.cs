namespace ClickTrail.Core.Input;

/// <summary>Thresholds for turning raw input into meaningful steps. Timestamps are Stopwatch ticks.</summary>
public sealed record GroupingOptions
{
    public required long TicksPerMillisecond { get; init; }
    /// <summary>System double-click time (GetDoubleClickTime).</summary>
    public int DoubleClickTimeMs { get; init; } = 500;
    /// <summary>System double-click rectangle (SM_CXDOUBLECLK / SM_CYDOUBLECLK).</summary>
    public int DoubleClickWidth { get; init; } = 4;
    public int DoubleClickHeight { get; init; } = 4;
    /// <summary>System drag threshold (SM_CXDRAG / SM_CYDRAG).</summary>
    public int DragWidth { get; init; } = 4;
    public int DragHeight { get; init; } = 4;
    /// <summary>Identical consecutive key chords within this window are grouped into one step.</summary>
    public int KeyGroupWindowMs { get; init; } = 1000;
    /// <summary>How long the next key of a shortcut of several keys, one after the other, is waited for.</summary>
    public int SequenceWindowMs { get; init; } = 3000;
    /// <summary>Consecutive wheel notches in the same direction within this window are grouped.</summary>
    public int WheelGroupWindowMs { get; init; } = 1000;

    public long Ms(int ms) => ms * TicksPerMillisecond;
}
