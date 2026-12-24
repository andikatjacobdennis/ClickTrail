using static ClickTrail.Core.Text.AppWords;

namespace ClickTrail.Core.Recording;

/// <summary>A cheap snapshot of the machine's spare capacity.</summary>
/// <param name="AvailableMemoryBytes">Physical memory still available to programs.</param>
/// <param name="MemoryLoadPercent">Windows' memory load (0–100).</param>
/// <param name="FreeDiskBytes">Free space on the drive that holds the working data.</param>
public readonly record struct ResourceState(long AvailableMemoryBytes, int MemoryLoadPercent, long FreeDiskBytes)
{
    public static ResourceState Plenty { get; } = new(long.MaxValue, 0, long.MaxValue);
}

public interface IResourceMonitor
{
    /// <summary>The current state; implementations cache it briefly so calling this per action is cheap.</summary>
    ResourceState Current { get; }
}

/// <summary>How recording should behave under the current resource pressure.</summary>
public enum ResourceLevel
{
    /// <summary>Normal: screenshots on, the usual number of frames may wait for encoding.</summary>
    Normal,
    /// <summary>Memory is tight: only one frame may wait for encoding at a time.</summary>
    Constrained,
    /// <summary>Memory is nearly exhausted: steps are still recorded, screenshots are paused.</summary>
    LowMemory,
    /// <summary>The disk is nearly full: steps are still recorded (they are tiny), screenshots are paused.</summary>
    LowDisk,
}

/// <summary>
/// Pure decision rules, so recording degrades gracefully instead of failing: under pressure it keeps the steps
/// (a few hundred bytes each) and gives up screenshots first, which are the large, optional part.
/// </summary>
public static class ResourcePolicy
{
    public const long MB = 1024 * 1024;
    /// <summary>Below this much free disk space, screenshots pause (a 4K screenshot can take several MB).</summary>
    public const long MinFreeDiskForScreenshots = 300 * MB;
    /// <summary>Below this much available memory, screenshots pause (a 4K frame is about 33 MB uncompressed).</summary>
    public const long MinMemoryForScreenshots = 200 * MB;
    /// <summary>Below this much available memory (or above <see cref="ConstrainedLoadPercent"/>), only one frame is kept in flight.</summary>
    public const long ConstrainedMemory = 800 * MB;
    public const int ConstrainedLoadPercent = 90;

    public static ResourceLevel Evaluate(ResourceState s)
    {
        if (s.FreeDiskBytes < MinFreeDiskForScreenshots) return ResourceLevel.LowDisk;
        if (s.AvailableMemoryBytes < MinMemoryForScreenshots) return ResourceLevel.LowMemory;
        if (s.AvailableMemoryBytes < ConstrainedMemory || s.MemoryLoadPercent >= ConstrainedLoadPercent) return ResourceLevel.Constrained;
        return ResourceLevel.Normal;
    }

    /// <summary>Frames allowed to wait for encoding at this level.</summary>
    public static int MaxFramesInFlight(ResourceLevel level, int normal) => level switch
    {
        ResourceLevel.Normal => normal,
        ResourceLevel.Constrained => Math.Min(1, normal),
        _ => 0,
    };

    /// <summary>The explanation stored on a step whose screenshot was skipped, or null when screenshots are allowed.</summary>
    public static string? PausedReason(ResourceLevel level) => level switch
    {
        ResourceLevel.LowDisk => "screenshots were paused because the disk is almost full",
        ResourceLevel.LowMemory => "screenshots were paused because the computer is low on memory",
        _ => null,
    };

    /// <summary>A short notice for the title bar while recording, or null when everything is normal.</summary>
    public static string? Notice(ResourceLevel level) => level switch
    {
        ResourceLevel.LowDisk => T("screenshots paused: disk almost full"),
        ResourceLevel.LowMemory => T("screenshots paused: low memory"),
        _ => null,
    };
}
