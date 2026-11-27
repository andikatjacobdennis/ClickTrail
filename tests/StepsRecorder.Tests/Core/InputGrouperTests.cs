using StepsRecorder.Core.Input;
using StepsRecorder.Core.Model;
using Xunit;
using static StepsRecorder.Core.Input.KeyNames;

namespace StepsRecorder.Tests.Core;

public class InputGrouperTests
{
    // 1 tick == 1 ms in these tests.
    private static readonly GroupingOptions Options = new() { TicksPerMillisecond = 1 };
    private readonly InputGrouper _g = new(Options);
    private readonly List<GroupedAction> _emitted = new();
    private long _id;

    private InputDisposition Feed(RawInputKind kind, long t, MouseButton b = MouseButton.None, int x = 100, int y = 100,
        int vk = 0, int wheel = 0, bool excluded = false)
    {
        var r = _g.Process(new RawInputEvent(++_id, kind, t, b, new PixelPoint(x, y), wheel, vk), excluded);
        _emitted.AddRange(r.Emitted);
        return r.Disposition;
    }

    private void Click(long t, MouseButton b = MouseButton.Left, int x = 100, int y = 100, bool excluded = false)
    {
        Feed(RawInputKind.MouseDown, t, b, x, y, excluded: excluded);
        Feed(RawInputKind.MouseUp, t + 60, b, x, y);
    }

    private void Key(long t, int vk)
    {
        Feed(RawInputKind.KeyDown, t, vk: vk);
        Feed(RawInputKind.KeyUp, t + 30, vk: vk);
    }

    private void Flush() => _emitted.AddRange(_g.FlushAll());

    [Fact]
    public void Left_click_is_held_for_the_double_click_time_then_emitted()
    {
        Assert.Equal(InputDisposition.StartsAction, Feed(RawInputKind.MouseDown, 0, MouseButton.Left));
        Feed(RawInputKind.MouseUp, 50, MouseButton.Left);
        Assert.Empty(_emitted);
        Assert.Equal(500, _g.NextDeadline);
        Assert.Empty(_g.FlushDue(499));
        var a = Assert.Single(_g.FlushDue(500));
        Assert.Equal(ActionKind.LeftClick, a.Kind);
        Assert.Equal(new PixelPoint(100, 100), a.Point);
    }

    [Fact]
    public void Double_click_is_one_step_not_two()
    {
        Click(0);
        Assert.Equal(InputDisposition.ContinuesAction, Feed(RawInputKind.MouseDown, 200, MouseButton.Left, 101, 101));
        Feed(RawInputKind.MouseUp, 260, MouseButton.Left, 101, 101);
        Flush();
        var a = Assert.Single(_emitted);
        Assert.Equal(ActionKind.DoubleClick, a.Kind);
        Assert.Equal(1, a.OriginEventId); // the first press owns the screenshot
    }

    [Fact]
    public void Two_slow_clicks_are_two_steps()
    {
        Click(0);
        Assert.Equal(InputDisposition.StartsAction, Feed(RawInputKind.MouseDown, 800, MouseButton.Left));
        Feed(RawInputKind.MouseUp, 850, MouseButton.Left);
        Flush();
        Assert.Equal(new[] { ActionKind.LeftClick, ActionKind.LeftClick }, _emitted.Select(e => e.Kind));
    }

    [Fact]
    public void Two_fast_clicks_far_apart_are_two_steps()
    {
        Click(0);
        Click(100, x: 300);
        Flush();
        Assert.Equal(2, _emitted.Count);
        Assert.All(_emitted, e => Assert.Equal(ActionKind.LeftClick, e.Kind));
    }

    [Fact]
    public void Triple_click_is_a_double_click_followed_by_a_click()
    {
        Click(0);
        Click(150);
        Click(300);
        Flush();
        Assert.Equal(new[] { ActionKind.DoubleClick, ActionKind.LeftClick }, _emitted.Select(e => e.Kind));
    }

    [Fact]
    public void Drag_is_detected_on_release()
    {
        Feed(RawInputKind.MouseDown, 0, MouseButton.Left, 100, 100);
        Feed(RawInputKind.MouseUp, 400, MouseButton.Left, 180, 140);
        var a = Assert.Single(_emitted);
        Assert.Equal(ActionKind.Drag, a.Kind);
        Assert.Equal(new PixelPoint(180, 140), a.EndPoint);
    }

    [Fact]
    public void Right_click_is_emitted_on_release()
    {
        Feed(RawInputKind.MouseDown, 0, MouseButton.Right);
        Assert.Empty(_emitted);
        Feed(RawInputKind.MouseUp, 50, MouseButton.Right);
        Assert.Equal(ActionKind.RightClick, Assert.Single(_emitted).Kind);
    }

    [Fact]
    public void Excluded_click_and_its_release_are_ignored()
    {
        Assert.Equal(InputDisposition.Ignore, Feed(RawInputKind.MouseDown, 0, MouseButton.Left, excluded: true));
        Assert.Equal(InputDisposition.Ignore, Feed(RawInputKind.MouseUp, 50, MouseButton.Left));
        Flush();
        Assert.Empty(_emitted);
    }

    [Fact]
    public void Excluded_click_does_not_merge_into_double_click()
    {
        Click(0);
        Feed(RawInputKind.MouseDown, 100, MouseButton.Left, excluded: true);
        Feed(RawInputKind.MouseUp, 150, MouseButton.Left);
        Flush();
        Assert.Equal(ActionKind.LeftClick, Assert.Single(_emitted).Kind);
    }

    [Fact]
    public void Ctrl_S_is_one_shortcut_step_and_modifiers_alone_create_nothing()
    {
        Assert.Equal(InputDisposition.Ignore, Feed(RawInputKind.KeyDown, 0, vk: VK_LCONTROL));
        Assert.Equal(InputDisposition.StartsAction, Feed(RawInputKind.KeyDown, 20, vk: 'S'));
        Feed(RawInputKind.KeyUp, 50, vk: 'S');
        Feed(RawInputKind.KeyUp, 60, vk: VK_LCONTROL);
        Key(100, VK_LSHIFT);
        Key(200, VK_LMENU);
        Flush();
        var a = Assert.Single(_emitted);
        Assert.Equal("Ctrl+S", a.KeyChord);
        Assert.Null(a.Point);
    }

    [Fact]
    public void Typing_is_never_recorded()
    {
        foreach (var vk in "HELLO WORLD123".Select(c => c == ' ' ? VK_SPACE : (int)c))
            Assert.Equal(InputDisposition.Ignore, Feed(RawInputKind.KeyDown, 0, vk: vk));
        Feed(RawInputKind.KeyDown, 0, vk: VK_LSHIFT);
        Assert.Equal(InputDisposition.Ignore, Feed(RawInputKind.KeyDown, 0, vk: 'A'));
        Assert.Equal(InputDisposition.Ignore, Feed(RawInputKind.KeyDown, 0, vk: 0xBF)); // Shift+/ = "?"
        Feed(RawInputKind.KeyUp, 0, vk: VK_LSHIFT);
        Assert.Equal(InputDisposition.Ignore, Feed(RawInputKind.KeyDown, 0, vk: VK_BACK));
        Assert.Equal(InputDisposition.Ignore, Feed(RawInputKind.KeyDown, 0, vk: 0x65)); // numpad 5
        Flush();
        Assert.Empty(_emitted);
    }

    [Fact]
    public void AltGr_characters_are_typing()
    {
        Feed(RawInputKind.KeyDown, 0, vk: VK_LCONTROL); // synthesised by Windows for AltGr
        Feed(RawInputKind.KeyDown, 0, vk: VK_RMENU);
        Assert.Equal(InputDisposition.Ignore, Feed(RawInputKind.KeyDown, 5, vk: 'Q')); // "@" on German layouts
        Assert.Equal(InputDisposition.Ignore, Feed(RawInputKind.KeyDown, 5, vk: 'E')); // euro sign
        Flush();
        Assert.Empty(_emitted);
    }

    [Theory]
    [InlineData(VK_RETURN, "Enter")]
    [InlineData(VK_TAB, "Tab")]
    [InlineData(VK_ESCAPE, "Esc")]
    [InlineData(VK_F1 + 4, "F5")]
    [InlineData(VK_DELETE, "Delete")]
    [InlineData(VK_DOWN, "Down")]
    public void Navigation_and_command_keys_are_recorded(int vk, string chord)
    {
        Key(0, vk);
        Flush();
        Assert.Equal(chord, Assert.Single(_emitted).KeyChord);
    }

    [Fact]
    public void Shift_tab_is_a_chord()
    {
        Feed(RawInputKind.KeyDown, 0, vk: VK_LSHIFT);
        Key(10, VK_TAB);
        Flush();
        Assert.Equal("Shift+Tab", Assert.Single(_emitted).KeyChord);
    }

    [Fact]
    public void Repeated_presses_of_the_same_key_are_grouped()
    {
        Key(0, VK_DOWN);
        Key(200, VK_DOWN);
        Key(400, VK_DOWN);
        Flush();
        var a = Assert.Single(_emitted);
        Assert.Equal(3, a.RepeatCount);
    }

    [Fact]
    public void Auto_repeat_is_grouped_with_the_first_press()
    {
        Assert.Equal(InputDisposition.StartsAction, Feed(RawInputKind.KeyDown, 0, vk: VK_DOWN));
        for (int i = 1; i <= 5; i++) Assert.Equal(InputDisposition.ContinuesAction, Feed(RawInputKind.KeyDown, 500 + i * 33, vk: VK_DOWN));
        Feed(RawInputKind.KeyUp, 800, vk: VK_DOWN);
        Flush();
        Assert.Equal(6, Assert.Single(_emitted).RepeatCount);
    }

    [Fact]
    public void Alt_tab_repeated_while_alt_is_held_is_one_step()
    {
        Feed(RawInputKind.KeyDown, 0, vk: VK_LMENU);
        Key(10, VK_TAB);
        Key(200, VK_TAB);
        Feed(RawInputKind.KeyUp, 300, vk: VK_LMENU);
        Flush();
        var a = Assert.Single(_emitted);
        Assert.Equal("Alt+Tab", a.KeyChord);
        Assert.Equal(2, a.RepeatCount);
    }

    [Fact]
    public void Key_group_window_expiry_starts_a_new_step()
    {
        Key(0, VK_DOWN);
        Assert.Equal(1000, _g.NextDeadline);
        _emitted.AddRange(_g.FlushDue(1000));
        Key(1500, VK_DOWN);
        Flush();
        Assert.Equal(2, _emitted.Count);
    }

    [Fact]
    public void Typing_breaks_a_key_group()
    {
        Key(0, VK_DOWN);
        Key(100, 'A');
        Key(200, VK_DOWN);
        Flush();
        Assert.Equal(2, _emitted.Count);
    }

    [Fact]
    public void Windows_key_alone_is_a_step_but_not_when_used_as_modifier()
    {
        Feed(RawInputKind.KeyDown, 0, vk: VK_LWIN);
        Assert.Equal(InputDisposition.StartsAction, Feed(RawInputKind.KeyUp, 100, vk: VK_LWIN));
        Assert.Equal("Windows", Assert.Single(_emitted).KeyChord);

        _emitted.Clear();
        Feed(RawInputKind.KeyDown, 200, vk: VK_LWIN);
        Key(210, 'E');
        Assert.Equal(InputDisposition.Ignore, Feed(RawInputKind.KeyUp, 300, vk: VK_LWIN));
        Flush();
        Assert.Equal("Win+E", Assert.Single(_emitted).KeyChord);
    }

    [Fact]
    public void Wheel_notches_in_one_direction_are_grouped()
    {
        Assert.Equal(InputDisposition.StartsAction, Feed(RawInputKind.MouseWheel, 0, wheel: -120));
        Assert.Equal(InputDisposition.ContinuesAction, Feed(RawInputKind.MouseWheel, 50, wheel: -120));
        Assert.Equal(InputDisposition.StartsAction, Feed(RawInputKind.MouseWheel, 100, wheel: 120));
        Flush();
        Assert.Equal(2, _emitted.Count);
        Assert.True(_emitted[0].WheelDown);
        Assert.Equal(2, _emitted[0].RepeatCount);
        Assert.False(_emitted[1].WheelDown);
    }

    [Fact]
    public void Emission_order_follows_action_start_order()
    {
        Click(0);                 // pending left click
        Key(100, VK_RETURN);      // must flush the click first
        Feed(RawInputKind.MouseDown, 200, MouseButton.Right);
        Feed(RawInputKind.MouseUp, 250, MouseButton.Right);
        Flush();
        Assert.Equal(new[] { ActionKind.LeftClick, ActionKind.KeyPress, ActionKind.RightClick }, _emitted.Select(e => e.Kind));
        Assert.True(_emitted.Select(e => e.OriginEventId).SequenceEqual(_emitted.Select(e => e.OriginEventId).OrderBy(x => x)));
    }

    [Fact]
    public void Lock_keys_are_ignored()
    {
        Key(0, VK_CAPITAL);
        Key(10, VK_NUMLOCK);
        Flush();
        Assert.Empty(_emitted);
    }

    [Fact]
    public void Key_names_are_readable()
    {
        Assert.Equal("Page Down", KeyNames.Name(VK_NEXT));
        Assert.Equal("F12", KeyNames.Name(VK_F1 + 11));
        Assert.Equal("Num 7", KeyNames.Name(0x67));
        Assert.Equal("=", KeyNames.Name(0xBB));
    }
}
