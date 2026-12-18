using ClickTrail.Core.Model;

namespace ClickTrail.Core.Input;

/// <summary>Kinds of input. MouseMove is reported only while a mouse button is held (the way a drag goes).</summary>
public enum RawInputKind { MouseDown, MouseUp, MouseWheel, KeyDown, KeyUp, MouseMove }

public enum MouseButton { None, Left, Right, Middle, X1, X2 }

/// <summary>
/// A minimal, allocation-free record produced inside the low-level hook callback.
/// It deliberately contains no character data: only virtual-key codes, which are
/// classified (and discarded when they represent typing) by <see cref="InputGrouper"/>.
/// </summary>
/// <param name="Id">Monotonic sequence number assigned by the observation service.</param>
/// <param name="Timestamp">Stopwatch ticks (<see cref="System.Diagnostics.Stopwatch.GetTimestamp"/>).</param>
public readonly record struct RawInputEvent(
    long Id,
    RawInputKind Kind,
    long Timestamp,
    MouseButton Button = MouseButton.None,
    PixelPoint Point = default,
    int WheelDelta = 0,
    int VirtualKey = 0);
