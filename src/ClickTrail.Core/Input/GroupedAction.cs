using ClickTrail.Core.Model;

namespace ClickTrail.Core.Input;

public enum InputDisposition
{
    /// <summary>The event does not start a new step (typing, modifier keys, mouse-up, excluded input).</summary>
    Ignore,
    /// <summary>The event starts a new step: capture the screen and inspect the target now.</summary>
    StartsAction,
    /// <summary>The event extends the pending step (second click of a double-click, key repeat, wheel notch).</summary>
    ContinuesAction,
}

/// <summary>A meaningful user action derived from one or more raw events.</summary>
/// <param name="OriginEventId">The raw event that started the action; its capture context belongs to this action.</param>
/// <param name="KeyChord">The keys by their names on a US keyboard.</param>
/// <param name="PrintedKeys">The same keys with the signs that are printed on them here; null when they are the same.</param>
public sealed record GroupedAction(
    ActionKind Kind,
    long OriginEventId,
    long Timestamp,
    PixelPoint? Point = null,
    PixelPoint? EndPoint = null,
    string? KeyChord = null,
    int RepeatCount = 1,
    bool WheelDown = false,
    IReadOnlyList<PathPoint>? Path = null,
    string? PrintedKeys = null);

/// <param name="Typed">The key writes or deletes text. Which one it was is not kept.</param>
public readonly record struct GroupingResult(InputDisposition Disposition, IReadOnlyList<GroupedAction> Emitted, bool Typed = false)
{
    public static readonly IReadOnlyList<GroupedAction> None = Array.Empty<GroupedAction>();
}
