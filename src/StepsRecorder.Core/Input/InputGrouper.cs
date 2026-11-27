using StepsRecorder.Core.Model;
using static StepsRecorder.Core.Input.KeyNames;

namespace StepsRecorder.Core.Input;

/// <summary>
/// Turns raw low-level input into meaningful steps. Pure logic, single-threaded, fully unit-tested.
/// <para>Rules:</para>
/// <list type="bullet">
/// <item>A left click is held pending for the double-click time; a second press inside the system
/// double-click rectangle turns it into one <see cref="ActionKind.DoubleClick"/> (never two steps).</item>
/// <item>A press and release further apart than the drag threshold is a <see cref="ActionKind.Drag"/>.</item>
/// <item>Right and middle clicks are emitted on release.</item>
/// <item>Modifier keys never create steps on their own (except the Windows key pressed and released alone).</item>
/// <item>Keys pressed with Ctrl, Alt or Win form a shortcut chord. Navigation, function and command keys are
/// recorded on their own. Everything else (letters, digits, punctuation, space, backspace, AltGr characters)
/// is typing and is discarded without being stored.</item>
/// <item>Identical consecutive chords within <see cref="GroupingOptions.KeyGroupWindowMs"/> (including
/// auto-repeat) are one step with a repeat count; wheel notches in one direction likewise.</item>
/// <item>Emission order always equals the order in which actions started.</item>
/// </list>
/// </summary>
public sealed class InputGrouper
{
    private readonly GroupingOptions _o;
    private Pending? _pending;
    private readonly HashSet<int> _keysDown = new();
    private readonly HashSet<MouseButton> _excludedButtons = new();
    private readonly HashSet<MouseButton> _swallowUp = new();
    private bool _winAlone;

    public InputGrouper(GroupingOptions options) => _o = options;

    private sealed class Pending
    {
        public ActionKind Kind;
        public long Origin;
        public long Start;
        public long Last;
        public PixelPoint Point;
        public PixelPoint? EndPoint;
        public MouseButton Button;
        public bool ButtonUp;
        public string? Chord;
        public int Count = 1;
        public bool WheelDown;

        public GroupedAction ToAction() => new(Kind, Origin, Start,
            Kind is ActionKind.KeyPress ? null : Point, EndPoint, Chord, Count, WheelDown);
    }

    /// <summary>When something is pending, the Stopwatch timestamp at which it must be emitted.</summary>
    public long? NextDeadline => _pending switch
    {
        null => null,
        { Kind: ActionKind.LeftClick, ButtonUp: true } p => p.Start + _o.Ms(_o.DoubleClickTimeMs),
        { Kind: ActionKind.LeftClick } => null, // button still held: wait for release
        { Kind: ActionKind.KeyPress } p => p.Last + _o.Ms(_o.KeyGroupWindowMs),
        { Kind: ActionKind.MouseWheel } p => p.Last + _o.Ms(_o.WheelGroupWindowMs),
        _ => null,
    };

    public bool HasPending => _pending is not null;

    /// <summary>Processes one event. <paramref name="excluded"/> marks input aimed at the recorder's own windows.</summary>
    public GroupingResult Process(in RawInputEvent e, bool excluded = false)
    {
        return e.Kind switch
        {
            RawInputKind.MouseDown => MouseDown(e, excluded),
            RawInputKind.MouseUp => MouseUp(e),
            RawInputKind.MouseWheel => Wheel(e, excluded),
            RawInputKind.KeyDown => KeyDown(e, excluded),
            RawInputKind.KeyUp => KeyUp(e, excluded),
            _ => new GroupingResult(InputDisposition.Ignore, GroupingResult.None),
        };
    }

    /// <summary>Emits pending actions whose grouping window has elapsed.</summary>
    public IReadOnlyList<GroupedAction> FlushDue(long now)
    {
        var deadline = NextDeadline;
        if (deadline is null || now < deadline.Value) return GroupingResult.None;
        return TakePending();
    }

    /// <summary>Emits everything pending (pause, stop, comment). Also forgets key/button state.</summary>
    public IReadOnlyList<GroupedAction> FlushAll()
    {
        var r = TakePending();
        _keysDown.Clear();
        _excludedButtons.Clear();
        _swallowUp.Clear();
        _winAlone = false;
        return r;
    }

    /// <summary>
    /// Recovers after input events were lost (queue overflow): emits anything pending, forgets button state and
    /// replaces the key state with the keys that are actually held now, so a lost Ctrl release cannot turn later
    /// typing into "shortcuts" and a lost button release cannot leave a click pending forever.
    /// </summary>
    public IReadOnlyList<GroupedAction> Resync(IEnumerable<int> keysHeldNow)
    {
        var r = TakePending();
        _keysDown.Clear();
        foreach (var k in keysHeldNow) _keysDown.Add(k);
        _excludedButtons.Clear();
        _swallowUp.Clear();
        _winAlone = false;
        return r;
    }

    private IReadOnlyList<GroupedAction> TakePending()
    {
        if (_pending is null) return GroupingResult.None;
        var a = _pending.ToAction();
        _pending = null;
        return new[] { a };
    }

    private static GroupingResult Result(InputDisposition d, IReadOnlyList<GroupedAction> a) => new(d, a);

    // ---------------------------------------------------------------- mouse

    private GroupingResult MouseDown(in RawInputEvent e, bool excluded)
    {
        _winAlone = false;
        if (e.Button is MouseButton.X1 or MouseButton.X2 or MouseButton.None)
            return Result(InputDisposition.Ignore, GroupingResult.None);
        if (excluded)
        {
            _excludedButtons.Add(e.Button);
            return Result(InputDisposition.Ignore, GroupingResult.None);
        }

        if (e.Button == MouseButton.Left && _pending is { Kind: ActionKind.LeftClick, ButtonUp: true } p
            && e.Timestamp - p.Start <= _o.Ms(_o.DoubleClickTimeMs)
            && Math.Abs(e.Point.X - p.Point.X) <= _o.DoubleClickWidth / 2
            && Math.Abs(e.Point.Y - p.Point.Y) <= _o.DoubleClickHeight / 2)
        {
            p.Kind = ActionKind.DoubleClick;
            p.Last = e.Timestamp;
            _swallowUp.Add(MouseButton.Left);
            return Result(InputDisposition.ContinuesAction, TakePending());
        }

        var flushed = TakePending();
        _pending = new Pending
        {
            Kind = e.Button switch
            {
                MouseButton.Right => ActionKind.RightClick,
                MouseButton.Middle => ActionKind.MiddleClick,
                _ => ActionKind.LeftClick,
            },
            Origin = e.Id, Start = e.Timestamp, Last = e.Timestamp, Point = e.Point, Button = e.Button,
        };
        _swallowUp.Remove(e.Button);
        return Result(InputDisposition.StartsAction, flushed);
    }

    private GroupingResult MouseUp(in RawInputEvent e)
    {
        if (_excludedButtons.Remove(e.Button) || _swallowUp.Remove(e.Button))
            return Result(InputDisposition.Ignore, GroupingResult.None);

        if (_pending is not { ButtonUp: false } p || p.Button != e.Button
            || p.Kind is not (ActionKind.LeftClick or ActionKind.RightClick or ActionKind.MiddleClick))
            return Result(InputDisposition.Ignore, GroupingResult.None);

        p.ButtonUp = true;
        p.Last = e.Timestamp;
        bool dragged = Math.Abs(e.Point.X - p.Point.X) > _o.DragWidth || Math.Abs(e.Point.Y - p.Point.Y) > _o.DragHeight;
        if (dragged)
        {
            p.Kind = ActionKind.Drag;
            p.EndPoint = e.Point;
            return Result(InputDisposition.Ignore, TakePending());
        }
        if (p.Button != MouseButton.Left)
            return Result(InputDisposition.Ignore, TakePending());
        return Result(InputDisposition.Ignore, GroupingResult.None); // wait for a possible double-click
    }

    private GroupingResult Wheel(in RawInputEvent e, bool excluded)
    {
        _winAlone = false;
        if (excluded || e.WheelDelta == 0) return Result(InputDisposition.Ignore, GroupingResult.None);
        bool down = e.WheelDelta < 0;
        if (_pending is { Kind: ActionKind.MouseWheel } p && p.WheelDown == down
            && e.Timestamp - p.Last <= _o.Ms(_o.WheelGroupWindowMs))
        {
            p.Count++;
            p.Last = e.Timestamp;
            return Result(InputDisposition.ContinuesAction, GroupingResult.None);
        }
        var flushed = TakePending();
        _pending = new Pending
        {
            Kind = ActionKind.MouseWheel, Origin = e.Id, Start = e.Timestamp, Last = e.Timestamp,
            Point = e.Point, WheelDown = down,
        };
        return Result(InputDisposition.StartsAction, flushed);
    }

    // ---------------------------------------------------------------- keyboard

    private bool Down(int vk) => _keysDown.Contains(vk);

    private GroupingResult KeyDown(in RawInputEvent e, bool excluded)
    {
        int vk = e.VirtualKey;
        bool isRepeat = !_keysDown.Add(vk);

        if (IsModifier(vk))
        {
            if (vk is VK_LWIN or VK_RWIN && !isRepeat)
                _winAlone = !excluded;
            return Result(InputDisposition.Ignore, GroupingResult.None);
        }

        _winAlone = false;
        if (excluded || IsLockKey(vk)) return Result(InputDisposition.Ignore, GroupingResult.None);

        string? chord = BuildChord(vk);
        if (chord is null)
        {
            // Typing: nothing is stored, but it ends any key group so grouping never spans text entry.
            var flushedKeys = _pending is { Kind: ActionKind.KeyPress } ? TakePending() : GroupingResult.None;
            return Result(InputDisposition.Ignore, flushedKeys);
        }

        if (_pending is { Kind: ActionKind.KeyPress } p && p.Chord == chord
            && (isRepeat || e.Timestamp - p.Last <= _o.Ms(_o.KeyGroupWindowMs)))
        {
            p.Count++;
            p.Last = e.Timestamp;
            return Result(InputDisposition.ContinuesAction, GroupingResult.None);
        }

        if (isRepeat)
        {
            // Auto-repeat of a key whose first press was not recorded (e.g. pressed before recording started).
            return Result(InputDisposition.Ignore, GroupingResult.None);
        }

        var flushed = TakePending();
        _pending = new Pending
        {
            Kind = ActionKind.KeyPress, Origin = e.Id, Start = e.Timestamp, Last = e.Timestamp, Chord = chord,
        };
        return Result(InputDisposition.StartsAction, flushed);
    }

    private GroupingResult KeyUp(in RawInputEvent e, bool excluded)
    {
        int vk = e.VirtualKey;
        bool wasDown = _keysDown.Remove(vk);
        if (vk is VK_LWIN or VK_RWIN && wasDown && _winAlone && !excluded && !AnyOtherModifierDown())
        {
            _winAlone = false;
            var flushed = TakePending();
            var list = new List<GroupedAction>(flushed)
            {
                new(ActionKind.KeyPress, e.Id, e.Timestamp, KeyChord: "Windows"),
            };
            return Result(InputDisposition.StartsAction, list);
        }
        if (vk is VK_LWIN or VK_RWIN) _winAlone = false;
        return Result(InputDisposition.Ignore, GroupingResult.None);
    }

    private bool AnyOtherModifierDown() =>
        Down(VK_LCONTROL) || Down(VK_RCONTROL) || Down(VK_CONTROL) || Down(VK_LMENU) || Down(VK_RMENU) || Down(VK_MENU)
        || Down(VK_LSHIFT) || Down(VK_RSHIFT) || Down(VK_SHIFT);

    /// <summary>Returns the chord for a non-modifier key, or null when the key press is typing.</summary>
    internal string? BuildChord(int vk)
    {
        bool win = Down(VK_LWIN) || Down(VK_RWIN);
        bool ctrl = Down(VK_LCONTROL) || Down(VK_RCONTROL) || Down(VK_CONTROL);
        bool alt = Down(VK_LMENU) || Down(VK_RMENU) || Down(VK_MENU);
        bool shift = Down(VK_LSHIFT) || Down(VK_RSHIFT) || Down(VK_SHIFT);

        // AltGr is reported as LeftCtrl + RightAlt. Characters typed with AltGr are text, not shortcuts.
        bool altGr = Down(VK_RMENU) && Down(VK_LCONTROL) && !Down(VK_RCONTROL) && !Down(VK_LMENU);
        if (altGr)
        {
            ctrl = false;
            alt = false;
        }

        bool command = IsNavigationOrCommand(vk);
        if (!(win || ctrl || alt) && !command) return null;

        var parts = new List<string>(5);
        if (win) parts.Add("Win");
        if (ctrl) parts.Add("Ctrl");
        if (alt) parts.Add("Alt");
        if (shift) parts.Add("Shift");
        parts.Add(Name(vk));
        return string.Join("+", parts);
    }
}
