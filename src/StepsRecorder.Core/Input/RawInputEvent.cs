using StepsRecorder.Core.Model;

namespace StepsRecorder.Core.Input;

public enum RawInputKind { MouseDown, MouseUp, MouseWheel, KeyDown, KeyUp }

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
