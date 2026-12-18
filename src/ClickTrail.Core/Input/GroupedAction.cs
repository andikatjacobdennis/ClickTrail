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
public sealed record GroupedAction(
    ActionKind Kind,
    long OriginEventId,
    long Timestamp,
    PixelPoint? Point = null,
    PixelPoint? EndPoint = null,
    string? KeyChord = null,
    int RepeatCount = 1,
    bool WheelDown = false,
    IReadOnlyList<PathPoint>? Path = null);

public readonly record struct GroupingResult(InputDisposition Disposition, IReadOnlyList<GroupedAction> Emitted)
{
    public static readonly IReadOnlyList<GroupedAction> None = Array.Empty<GroupedAction>();
}
